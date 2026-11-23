#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — region recompiler (asar source emitter)

Turns one address range of one bank into asar assembly, then proves it
reassembles byte-for-byte against the ROM.

  * recursive descent from explicit entry points (--seed / --auto-seeds),
  * M/X width tracking through REP/SEP, so immediates get the right size,
  * a label on every flow target that is a real instruction start,
  * `db` runs for everything the descent never reached (tables, strings,
    graphics), split so labels land on their own line,
  * `; $ADDR: BYTES` on every line, so the source can be diffed against the
    ROM by eye,
  * `--verify` assembles the emitted source in a temp dir and byte-compares
    it with the ROM; nothing is written to the tree unless it matches.

Read the output; the emitter is byte-exact but not an interpreter. A guessed
width can reassemble perfectly while the operand reads oddly — fix the
annotation, keep the bytes.

Why this exists: tools/disasm65816.py is a linear dumper (no recursion, no
labels, no file output, and it sizes immediates from booleans so 8-bit
immediates come out two bytes long). docs/SETUP.md describes what this tool
does; the banks are recompiled one verified slice at a time.

Usage
  python3 tools/recomp.py --bank 00 --start 8373 --end 8807 \
      --seed 8373:16/16 --auto-seeds --out src/asm/bank00/ppu_dma_render.asm \
      --verify

Seeds: ADDR[:m/x] with m and x in {8,16} (default 16/16). Order matters: the
first path to reach an address fixes its width. `--scan` lists call sites
elsewhere in the ROM, which is where seed candidates come from.
"""

import argparse
import subprocess
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from disasm65816 import OPCODES  # noqa: E402 — single source of truth for opcodes

ROOT = Path(__file__).parent.parent
ROM_PATH = ROOT / "baserom" / "baserom.sfc"

BRANCHES = {"BPL", "BMI", "BVC", "BVS", "BCC", "BCS", "BNE", "BEQ", "BRA", "BRL"}
CALLS = {"JSR", "JSL"}
UNCONDITIONAL = {"JMP", "JML"}
TERMINATORS = {"RTS", "RTL", "RTI", "STP", "WAI"}
FLOW = BRANCHES | CALLS | UNCONDITIONAL
# Opcodes that almost never occur in this game's real code. Hitting one means
# the entry width or the entry address is wrong, so the path stops there.
SUSPECT = {"BRK", "COP", "WDM", "STP", "???"}

LENGTHS = {"i": 1, "A": 1, "imm8": 2, "dp": 2, "dp_x": 2, "dp_y": 2,
           "dpix": 2, "dpiy": 2, "dpi": 2, "dpl": 2, "dpl_y": 2,
           "sr": 2, "sriy": 2, "abs": 3, "abs_x": 3, "abs_y": 3,
           "abl": 4, "abl_x": 4, "ind": 3, "indx": 3, "indl": 3,
           "r": 2, "R": 3, "block": 3}


# ---------------------------------------------------------------------------
# ROM + decode
# ---------------------------------------------------------------------------
def read_rom():
    data = ROM_PATH.read_bytes()
    if len(data) % 1024 == 512:      # strip a 512-byte copier header
        data = data[512:]
    return data


def bank_view(rom, bank):
    """Bytes indexed by CPU address: $0000-$7FFF unused, $8000-$FFFF is ROM."""
    base = (bank & 0x7F) * 0x8000
    return b"\x00" * 0x8000 + rom[base:base + 0x8000]


class Insn:
    __slots__ = ("addr", "opcode", "mnem", "mode", "operand", "m", "x", "length")

    def __init__(self, addr, opcode, mnem, mode, operand, m, x):
        self.addr, self.opcode, self.mnem = addr, opcode, mnem
        self.mode, self.operand, self.m, self.x = mode, operand, m, x
        self.length = 1 + len(operand)

    @property
    def raw(self):
        return bytes([self.opcode]) + self.operand

    def target(self):
        """Flow target: an address, a (bank, address) pair, or None."""
        if self.mode == "r":
            rel = self.operand[0] - 0x100 if self.operand[0] & 0x80 else self.operand[0]
            return (self.addr + 2 + rel) & 0xFFFF
        if self.mode == "R":
            return (self.addr + 3 + int.from_bytes(self.operand, "little", signed=True)) & 0xFFFF
        if self.mode in ("abs", "ind", "indx"):
            return int.from_bytes(self.operand, "little")
        if self.mode in ("abl", "abl_x", "indl"):
            full = int.from_bytes(self.operand, "little")
            return ((full >> 16) & 0xFF, full & 0xFFFF)
        return None


def insn_length(mode, m, x):
    """m and x are bit widths (8 or 16); an 8-bit immediate is one byte short."""
    if mode == "mA":
        return 2 if m == 8 else 3
    if mode == "mX":
        return 2 if x == 8 else 3
    return LENGTHS[mode]


def decode(data, addr, m, x):
    opcode = data[addr]
    mnem, mode, _ = OPCODES.get(opcode, ("???", "i", 1))
    length = insn_length(mode, m, x)
    return Insn(addr, opcode, mnem, mode, data[addr + 1:addr + length], m, x)


def widths_after(insn, m, x):
    if insn.mnem in ("REP", "SEP") and insn.operand:
        bits = insn.operand[0]
        to16 = insn.mnem == "REP"
        if bits & 0x20:
            m = 16 if to16 else 8
        if bits & 0x10:
            x = 16 if to16 else 8
    return m, x


# ---------------------------------------------------------------------------
# recursive descent over one region
# ---------------------------------------------------------------------------
class Region:
    def __init__(self, data, bank, start, end):
        self.data, self.bank = data, bank
        self.start, self.end = start, end
        self.code = {}        # instruction start -> Insn
        self.labels = set()   # every flow target seen
        self.ext = {}         # (bank, addr) -> [sites] outside this region
        self.conflicts = []   # (addr, old, new, from)
        self.overlaps = []    # (addr, owner, from)
        self.suspects = []    # (addr, mnem, from)
        self.indirect = []    # (addr, mnem, table) — jump tables, not code
        self._own = {}        # byte -> instruction start
        self._root = {}       # instruction start -> seed index
        self.blocked = set()  # sources whose flow successors are not followed
        self.leaks = []       # (addr, why) a path ended without a terminator
        self.prefix = "loc"   # asar label prefix (labels are global across a build)
        # addr -> (m, x) widths an emulator log proved. A walk that reaches one
        # of these decodes it with the traced widths, whatever it carried in:
        # the descended REP/SEP chain is an inference, an executed width is not.
        self.known = None
        self._cur = -1
        self._queue = []

    # -- driving -----------------------------------------------------------
    def run(self, seeds):
        if self.known is None:
            self.known = known_widths(self.bank, None)
        for index, (addr, m, x) in enumerate(seeds):
            self._cur = index
            self._push(addr, m, x, ("seed", None))
            while self._queue:
                a, mm, xx, src = self._queue.pop(0)
                self._walk(a, mm, xx, src)
        return self

    def root_culprits(self, n_seeds):
        """Seed indexes whose descent hit an overlap (candidates to drop)."""
        out = set()
        for addr, _owner, _src in self.overlaps:
            owner = self._own.get(addr, addr)
            index = self._root.get(owner)
            if index is not None and index >= n_seeds:
                out.add(index)
        return out

    # -- descent -----------------------------------------------------------
    def _push(self, addr, m, x, src):
        if not (self.start <= addr < self.end):
            return
        if addr in self.code or any(q[0] == addr for q in self._queue):
            return
        self._queue.append((addr, m, x, src))

    def _walk(self, addr, m, x, src):
        while self.start <= addr < self.end:
            owner = self._own.get(addr)
            if owner is not None and owner != addr:
                self.overlaps.append((addr, owner, src))
                return
            existing = self.code.get(addr)
            if existing is not None:
                if (existing.m, existing.x) != (m, x):
                    self.conflicts.append((addr, (existing.m, existing.x), (m, x), src))
                return
            known = self.known.get(addr) if self.known else None
            if known is not None and known != (m, x):
                # The CPU ran this address with these widths (Mesen 2 log).
                m, x = known
            if addr + 4 > self.end:
                self.leaks.append((addr, "no room for an instruction"))
                return
            insn = decode(self.data, addr, m, x)
            self.code[addr] = insn
            self._root[addr] = self._cur
            for byte in range(addr, min(addr + insn.length, self.end)):
                self._own[byte] = addr
            nxt = addr + insn.length
            if nxt > self.end:
                self.leaks.append((addr, "instruction runs past the end"))
                return

            mn, tgt = insn.mnem, insn.target()
            if mn in SUSPECT:
                self.suspects.append((addr, mn, src))
                return
            if mn in FLOW and insn.mode in ("ind", "indx", "indl"):
                # JMP ($1234) / JMP ($1234,X) / JMP [$1234] read a pointer or a
                # jump table: the operand is data, not a code target, and the
                # successors cannot be known without reading the table.
                self.indirect.append((addr, mn, tgt))
                return
            if mn in FLOW and addr in self.blocked:
                # This instruction's successor is the one that produced a
                # suspect opcode or an overlap, so stop following it: the
                # instruction stays, the bad edge does not.
                if mn in UNCONDITIONAL:
                    return
                m, x = widths_after(insn, m, x)
                addr = nxt
                continue
            if mn in FLOW:
                new_m, new_x = widths_after(insn, m, x)
                if isinstance(tgt, tuple):
                    tbank, taddr = tgt
                    if (tbank & 0x7F) == (self.bank & 0x7F) and self.start <= taddr < self.end:
                        self.labels.add(taddr)
                        self._push(taddr, new_m, new_x, ("call", addr))
                    else:
                        self.ext.setdefault(tgt, []).append(addr)
                else:
                    if self.start <= tgt < self.end:
                        self.labels.add(tgt)
                        self._push(tgt, new_m, new_x,
                                   ("branch" if mn in BRANCHES else "call", addr))
                    else:
                        self.ext.setdefault(("????", tgt), []).append(addr)
                if mn in UNCONDITIONAL:
                    return
            if mn in TERMINATORS:
                return
            m, x = widths_after(insn, m, x)
            addr = nxt
        else:
            self.leaks.append((addr, "flow runs past the end"))

    # -- queries -----------------------------------------------------------
    def code_bytes(self):
        return sum(i.length for i in self.code.values())

    def stray_labels(self):
        return sorted(a for a in self.labels if a not in self.code)


# ---------------------------------------------------------------------------
# emission
# ---------------------------------------------------------------------------
def label(addr, prefix="loc"):
    """Label for one instruction start.

    `prefix` matters: asar labels are global, so a bank-$00 `loc_8A1F` and a
    bank-$01 `loc_8A1F` are the same symbol. Files from different banks must
    use different prefixes or the assembler resolves a branch to the wrong
    bank. `emit` takes the prefix from the slice.
    """
    return f"{prefix}_{addr:04X}"


def fmt_operand(insn, labels, bank, prefix="loc"):
    b, mode = insn.operand, insn.mode
    if mode in ("i", "A"):
        return ""
    if mode in ("mA", "mX", "imm8"):
        return f"#${b[0]:02X}" if len(b) == 1 else f"#${int.from_bytes(b, 'little'):04X}"
    if mode in ("r", "R"):
        tgt = insn.target()
        # a target in the middle of an instruction cannot carry a label; the
        # numeric form assembles to the same displacement
        return label(tgt, prefix) if tgt in labels else f"${tgt:04X}"
    if mode == "dp":
        return f"(${b[0]:02X})" if insn.mnem == "PEI" else f"${b[0]:02X}"
    if mode == "dp_x":
        return f"${b[0]:02X},X"
    if mode == "dp_y":
        return f"${b[0]:02X},Y"
    if mode == "dpix":
        return f"(${b[0]:02X},X)"
    if mode == "dpiy":
        return f"(${b[0]:02X}),Y"
    if mode == "dpi":
        return f"(${b[0]:02X})"
    if mode == "dpl":
        return f"[${b[0]:02X}]"
    if mode == "dpl_y":
        return f"[${b[0]:02X}],Y"
    if mode == "sr":
        return f"${b[0]:02X},S"
    if mode == "sriy":
        return f"(${b[0]:02X},S),Y"
    if mode == "abs":
        # 16-bit direct address: a position label is byte-identical
        val = int.from_bytes(b, "little")
        if insn.mnem in (UNCONDITIONAL | CALLS) and val in labels:
            return label(val, prefix)
        return f"${val:04X}"
    if mode == "abs_x":
        return f"${int.from_bytes(b, 'little'):04X},X"
    if mode == "abs_y":
        return f"${int.from_bytes(b, 'little'):04X},Y"
    if mode in ("abl", "abl_x"):
        # Long addresses are emitted numerically: the ROM distinguishes
        # $00xxxx from the FastROM $80xxxx mirror, and a label would lose the
        # bank byte, so `JSL $80FC20` becomes `JSL $00FC20` and the slice
        # stops matching. The comment on the line names the local label.
        val = int.from_bytes(b, "little")
        return f"${val:06X}" + (",X" if mode == "abl_x" else "")
    if mode == "ind":
        return f"(${int.from_bytes(b, 'little'):04X})"
    if mode == "indx":
        val = int.from_bytes(b, "little")
        return f"({label(val, prefix)},X)" if insn.mnem in UNCONDITIONAL and val in labels \
            else f"(${val:04X},X)"
    if mode == "indl":
        return f"[${int.from_bytes(b, 'little'):04X}]"
    if mode == "block":
        return f"${b[0]:02X},${b[1]:02X}"
    return " ".join(f"${v:02X}" for v in b)


class Slice:
    """Everything emit()/verify() need, whether it came from descent or from
    the linear defrag."""

    def __init__(self, data, bank, start, end, code, labels=None, tables=None):
        self.data, self.bank = data, bank
        self.start, self.end = start, end
        self.code = code
        self.labels = labels or set()
        self.tables = tables or {}       # table address -> [entry addresses]
        # asar labels are global, so slices from different banks must not share
        # a namespace. `recomp.py` keeps "loc" for the one-bank slices it has
        # always written; bankmap.py passes "loc_bNN".
        self.prefix = "loc"

    def code_bytes(self):
        return sum(i.length for i in self.code.values())


def emit(region, header):
    labellable = set(region.code) & region.labels | {region.start}
    # Every relative branch needs a label at its target. A numeric branch
    # target is not safe in asar: `BCS $BF44` inside bank $02 quietly assembles
    # a displacement of $44 instead of $02, so the slice stops being
    # byte-exact with no error. Traced instructions added after the descent
    # (bankmap.Bank.assume) bring branch targets with them that no walk ever
    # labelled, which is how that trap was hit.
    for a, insn in region.code.items():
        if insn.mnem in BRANCHES:
            target = insn.target()
            if isinstance(target, int) and target in region.code:
                labellable.add(target)
    # Every relative branch inside the region gets a label at its target, even
    # a target the map no longer calls an instruction. A numeric relative
    # target (`BMI $F3FD`) is not safe: asar computes the displacement against
    # the current bank base, not the org, so the slice silently stops being
    # byte-exact. Targets outside the region are emitted as raw bytes.
    outside_branch = set()
    for addr, insn in region.code.items():
        if insn.mnem in BRANCHES:
            target = insn.target()
            if isinstance(target, int):
                if region.start <= target < region.end:
                    labellable.add(target)
                else:
                    outside_branch.add(addr)
    out = list(header)
    out.append(f"org ${region.bank:02X}{region.start:04X}")
    out.append("")
    addr = region.start
    while addr < region.end:
        insn = region.code.get(addr)
        if insn is not None and addr not in outside_branch:
            if addr in labellable:
                out.append(f"{label(addr, region.prefix)}:")
            text = ("    " + f"{insn.mnem:<4} "
                    + fmt_operand(insn, labellable, region.bank, region.prefix)).rstrip()
            raw = " ".join(f"{v:02X}" for v in insn.raw)
            note = ""
            tgt = insn.target()
            if isinstance(tgt, tuple) and (tgt[0] & 0x7F) == (region.bank & 0x7F) \
                    and tgt[1] in labellable:
                note = f"  -> {label(tgt[1], region.prefix)}"
            out.append(f"{text:<30}; ${addr:04X}: {raw}{note}")
            addr += insn.length
            continue

        run_end = addr
        while run_end < region.end and (run_end not in region.code
                                        or run_end in outside_branch):
            run_end += 1
        pos = addr
        while pos < run_end:
            stop = run_end
            for probe in range(pos + 1, run_end):
                if probe in labellable:
                    stop = probe
                    break
            if pos in labellable:
                out.append(f"{label(pos, region.prefix)}:")
            chunk = min(16, stop - pos)
            values = region.data[pos:pos + chunk]
            out.append(f"    db {','.join('$%02X' % v for v in values):<48}; ${pos:04X}")
            pos += chunk
        addr = run_end

    out.append("")
    # The end label carries bank *and* start: asar labels are global, so two
    # slices included into one build would otherwise share __rc_end_00 and the
    # second assert would compare against the first slice's address.
    end_label = f"__rc_end_{region.bank:02X}_{region.start:04X}"
    out.append(f"{end_label}:")
    out.append(f"assert pc() == {end_label}")
    # The end address is written out in full, not as `base + size`: asar takes
    # `$018000 + 32768` as $018000 plus a *bank* increment and silently asserts
    # the wrong thing.
    # $018000 + 32768 is $020000 in bank terms; for a whole bank the end
    # address is the next bank's base, which asar writes as six digits.
    out.append(f"assert {end_label} == ${(region.bank << 16) + region.end:06X}")
    return "\n".join(out) + "\n"




# ---------------------------------------------------------------------------
# linear defrag: decode every byte range that parses cleanly
# ---------------------------------------------------------------------------
def sweep_block(data, off, end, taken, tables=None, max_insns=4000):
    """Linear decode from `off`.

    Accepts the block only if every instruction is plausible and the block ends
    at a terminator (RTS/RTL/RTI/STP/WAI), at an unconditional jump, or at code
    that is already `taken`. One suspect opcode anywhere rejects the block.

    This is the tool for a bank with no dependable entry points: code and
    tables are interleaved, so descent has nothing to hold on to, but almost no
    real code contains BRK/COP/WDM. Every accepted byte is decoded exactly
    once, so the result is a partition — which is what `emit` needs.
    """
    code = {}
    addr = off
    insns = 0
    tail_jumps = 0
    while off <= addr < end:
        if addr in taken or addr in code:
            break
        if addr + 4 > end:
            return None
        insn = decode(data, addr, 16, 16)
        if insn.mnem in SUSPECT or addr + insn.length > end:
            return None
        code[addr] = insn
        insns += 1
        nxt = addr + insn.length
        if insn.mnem in TERMINATORS:
            return code if insns >= 3 else None
        if insn.mnem in UNCONDITIONAL:
            tgt = insn.target()
            if insn.mode in ("ind", "indx", "indl"):
                # JMP (abs) / JMP (abs,X) / JML [abs]: the successors are in a
                # pointer or a dispatch table, so the block ends here.
                if isinstance(tgt, int) and 0x8000 <= tgt < end and tables is not None:
                    entries = table_entries(data, tgt)
                    if entries:
                        tables[tgt] = entries
                return code if insns >= 3 else None
            if isinstance(tgt, tuple) or not (off <= tgt < end) or tgt <= addr:
                return code if insns >= 3 else None
            tail_jumps += 1
            if tail_jumps > 8:
                return None
        addr = nxt
    return code if insns >= 3 else None


def linear_map(data, bank, start, end):
    """Sweep [start, end): returns (code, blocks, rejected, tables) — `code` is
    a partition, every other byte stays data."""
    taken = {}                                  # byte -> instruction start
    blocks = []
    tables = {}
    rejected = 0
    for off in range(start, end):
        if off in taken:
            continue
        got = sweep_block(data, off, end, taken, tables)
        if not got:
            rejected += 1
            continue
        for addr, insn in got.items():
            for byte in range(addr, addr + insn.length):
                taken[byte] = addr
        blocks.append((off, len(got), sum(i.length for i in got.values())))
    code = {addr: decode(data, addr, 16, 16) for addr in sorted(set(taken.values()))}
    return code, blocks, rejected, tables


def table_entries(data, addr, limit=256):
    """Consecutive in-bank words at `addr`: a JMP (abs,X) dispatch table."""
    out = []
    while len(out) < limit and addr + 2 <= 0x10000:
        word = data[addr] | (data[addr + 1] << 8)
        if not (0x8000 <= word < 0x10000):
            break
        out.append(word)
        addr += 2
    return out


def bounded_table(data, table):
    """(start, entries) of a JMP/JSR (abs,X) table, cut where it must end.

    `start` is the address of the first entry word, which is `table` itself
    unless the naming instruction sits directly before its table: then the
    word at `table` is the instruction's own operand bytes (`JMP ($F54B,X)`
    at $F54A makes the word at $F54B read $F54B) and the entries begin at
    table+2. That operand slot legitimately belongs to the instruction, so
    it is excluded from the span, and a leading self-referential word is
    skipped rather than read as a (zero-terminated) table.

    table_entries() reads words until one leaves $8000-$FFFF, which walks
    straight on into the code after the table. Bank $00's table at $9EEA
    reads 17 words; the 17th, $93B9, is the handler's own bytes at $9F0C
    (`B9 93` read as a word). Two cuts that follow from the layout, not a
    guess:

      * a table cannot extend into code it points at, so it ends at the
        lowest entry above the table start: for $9EEA that is $9F0A, giving
        ($9F0A - $9EEA) / 2 = 16 entries and dropping $93B9;
      * an entry pointing back into the table read so far is a byte pair of
        the next handler, not a pointer.

    The bound is a bound, not a proof: the five repeated $9F3C entries
    inside the 16 survive it and are accepted only because $9F3C is real
    code. (Shared with bankmap.py, and by the auto-seed filter in main().)
    """
    entries = table_entries(data, table)
    start = table
    if entries and entries[0] == table:
        # the naming instruction's own operand slot; entries start after it
        entries = entries[1:]
        start = table + 2
    above = [e for e in entries if e > table]
    limit = (min(above) - table) // 2 if above else len(entries)
    out = []
    for e in entries[:limit]:
        if table <= e < table + 2 * (len(out) + 1):
            break
        out.append(e)
    return start, out


# ---------------------------------------------------------------------------
# verification
# ---------------------------------------------------------------------------
def verify(region, source, rom):
    with tempfile.TemporaryDirectory() as tmp:
        asm_path = Path(tmp) / "region.asm"
        sfc_path = Path(tmp) / "region.sfc"
        asm_path.write_text(source)
        proc = subprocess.run(
            ["asar", "--no-title-check", "--fix-checksum=off", str(asm_path), str(sfc_path)],
            capture_output=True, text=True)
        if proc.returncode != 0:
            return False, (proc.stdout + proc.stderr).strip()
        built = sfc_path.read_bytes()
        base = (region.bank & 0x7F) * 0x8000 + (region.start - 0x8000)
        want = rom[base:base + (region.end - region.start)]
        got = built[-len(want):] if len(built) >= len(want) else \
            b"\x00" * (len(want) - len(built)) + built
        if got == want:
            return True, f"{len(want)} bytes identical"
        for i, (g, e) in enumerate(zip(got, want)):
            if g != e:
                return False, (f"first mismatch at ${region.bank:02X}:"
                               f"{region.start + i:04X}: assembled ${g:02X} "
                               f"!= rom ${e:02X}")
        return False, "length mismatch"


# ---------------------------------------------------------------------------
# CLI
# ---------------------------------------------------------------------------
KNOWN_CACHE = {}


def known_widths(bank, rom=None):
    """M/X widths a Mesen 2 log proves for this bank (data/trace_widths.txt).

    Read through bankmap.load_trace_widths so the file format lives in one
    place. Returns {addr: (m, x)} for this bank only.
    """
    if bank in KNOWN_CACHE:
        return KNOWN_CACHE[bank]
    out = {}
    path = ROOT / "data" / "trace_widths.txt"
    if path.exists():
        for line in path.read_text().splitlines():
            line = line.split(";")[0].strip()
            if not line:
                continue
            where, widths = line.split()
            b, span = where.split(":")
            if int(b, 16) != (bank & 0x7F):
                continue
            lo, _, hi = span.partition("-")
            m, x = widths.split("/")
            first = int(lo, 16)
            for addr in range(first, int(hi, 16) + 1 if hi else first + 1):
                out[addr] = (int(m), int(x))
    KNOWN_CACHE[bank] = out
    return out


DATA_RUNS_CACHE = None


def data_runs(bank):
    """Bytes a Mesen 2 log flagged as data and never as code, for one bank.

    `data/trace_data.txt` is written by tools/tracecheck.py --export-data.
    A byte with the emulator's Data bit set and its Code bit clear was never
    fetched as part of an executed instruction, so a decode that spans it is
    wrong about that stretch of bytes.
    """
    global DATA_RUNS_CACHE
    if DATA_RUNS_CACHE is None:
        out = {}
        path = ROOT / "data" / "trace_data.txt"
        if path.exists():
            for line in path.read_text().splitlines():
                line = line.split(";")[0].strip()
                if not line:
                    continue
                where = line.split()[0]
                b, span = where.split(":")
                lo, _, hi = span.partition("-")
                lo = int(lo, 16)
                hi = int(hi, 16) if hi else lo
                out.setdefault(int(b, 16), set()).update(range(lo, hi + 1))
        DATA_RUNS_CACHE = out
    return out.get(bank & 0x7F, set())


def parse_seed(text):
    addr, _, widths = text.partition(":")
    m = x = 16
    if widths:
        parts = widths.split("/")
        m = int(parts[0])
        x = int(parts[1]) if len(parts) > 1 else m
    return int(addr, 16), m, x


def scan(rom, bank, start, end):
    """Call sites elsewhere in the ROM that target this region (seed hints)."""
    hints = {}
    for off in range(len(rom) - 3):
        op = rom[off]
        src = f"${(off // 0x8000) & 0x7F:02X}:{0x8000 + off % 0x8000:04X}"
        if op in (0x20, 0x4C):
            tgt = rom[off + 1] | (rom[off + 2] << 8)
            if start <= tgt < end and ((off // 0x8000) & 0x7F) == (bank & 0x7F):
                hints.setdefault(tgt, []).append(src)
        elif op in (0x22, 0x5C):
            full = int.from_bytes(rom[off + 1:off + 4], "little")
            if ((full >> 16) & 0x7F) == (bank & 0x7F) and start <= (full & 0xFFFF) < end:
                hints.setdefault(full & 0xFFFF, []).append(src)
    return hints


def build_region(data, bank, start, end, seeds):
    """Descent with explicit seeds; overlapping auto-seeds are dropped."""
    region = Region(data, bank, start, end).run(seeds)
    dropped = []
    for _ in range(8):
        culprits = region.root_culprits(len(seeds))
        if not culprits:
            break
        for index in sorted(culprits, reverse=True):
            dropped.append(seeds[index][0])
            del seeds[index]
        region = Region(data, bank, start, end).run(seeds)
    return region, dropped


def report(region, bank, start, end, seeds, dropped, text):
    print(f"region ${bank:02X}:{start:04X}-${bank:02X}:{end - 1:04X}  "
          f"{end - start} bytes over {len(seeds)} seed(s)")
    print(f"  code   {region.code_bytes()} bytes in {len(region.code)} instructions")
    print(f"  data   {end - start - region.code_bytes()} bytes (not reached)")
    print(f"  labels {len(region.labels)}")
    if dropped:
        print(f"  dropped {len(dropped)} auto-seed(s) that overlapped decoded code: "
              + ", ".join(f"${a:04X}" for a in sorted(set(dropped))[:8]))
    stray = region.stray_labels()
    if stray:
        print(f"  {len(stray)} flow target(s) land inside an instruction, e.g. "
              + ", ".join(f"${a:04X}" for a in stray[:6])
              + " — kept numeric so the bytes stay exact")
    if region.suspects:
        shown = ", ".join(f"${a:04X} {m}" for a, m, _ in region.suspects[:6])
        print(f"  {len(region.suspects)} suspect opcode(s): {shown}")
    for addr, old, new, src in region.conflicts[:6]:
        print(f"  width conflict ${addr:04X}: M{old[0]}/X{old[1]} vs "
              f"M{new[0]}/X{new[1]} from {src[0]} ${src[1]:04X}"
              if src[1] else
              f"  width conflict ${addr:04X}: M{old[0]}/X{old[1]} vs M{new[0]}/X{new[1]}")
    if region.indirect:
        def _fmt(t):
            if isinstance(t, tuple):
                return f"${t[0]:02X}:{t[1]:04X}" if isinstance(t[0], int) else f"${t[1]:04X}"
            return f"${t:04X}"
        tables = sorted({t for _a, _m, t in region.indirect if isinstance(t, int)})
        print(f"  {len(region.indirect)} indirect jump(s) end a path: "
              + ", ".join(f"${a:04X} {m} {_fmt(t)}" for a, m, t in region.indirect[:6]))
        if tables:
            print(f"    jump table(s) at {', '.join(f'${t:04X}' for t in tables[:8])}"
                  " stay data until enumerated")
    if region.ext:
        print(f"  {len(region.ext)} target(s) outside the region")


TRACE_ENTRIES_CACHE = None


def trace_entries():
    """(bank, addr) for every byte the emulator saw a jump land on."""
    global TRACE_ENTRIES_CACHE
    if TRACE_ENTRIES_CACHE is not None:
        return TRACE_ENTRIES_CACHE
    out = set()
    path = ROOT / "data" / "trace_seeds.txt"
    if path.exists():
        for line in path.read_text().splitlines():
            line = line.split(";")[0].strip()
            if line:
                bank, addr = line.split()[0].split(":")
                out.add((int(bank, 16), int(addr, 16)))
    TRACE_ENTRIES_CACHE = out
    return out


def main(argv=None):
    ap = argparse.ArgumentParser(
        description="Recompile one ROM region to byte-exact asar source")
    ap.add_argument("--bank", required=True, help="bank, hex (e.g. 00)")
    ap.add_argument("--start", required=True, help="region start, CPU address hex")
    ap.add_argument("--end", required=True, help="region end, exclusive, hex")
    ap.add_argument("--seed", action="append", default=[],
                    help="entry point ADDR[:m/x]; repeatable, order matters")
    ap.add_argument("--auto-seeds", action="store_true",
                    help="add every call site that targets the region, skipping "
                         "any whose descent would overlap decoded code or that "
                         "lands inside a dispatch table (whose entries are "
                         "offered instead)")
    ap.add_argument("--scan", action="store_true", help="print call-site hints")
    ap.add_argument("--out", help="write the emitted source here")
    ap.add_argument("--print", dest="print_src", action="store_true",
                    help="print the emitted source to stdout")
    ap.add_argument("--verify", action="store_true", help="assemble and byte-compare")
    ap.add_argument("--check", metavar="FILE",
                    help="compare the emitted source with this committed file; "
                         "fail if they differ (the gate `make recomp-check` uses)")
    ap.add_argument("--trace-seeds", action="store_true",
                    help="seed the descent with every entry point the emulator "
                         "executed in this region (data/trace_seeds.txt)")
    ap.add_argument("--traced-runs", action="store_true",
                    help="decode every byte the emulator executed in this region "
                         "but the descent never reached, using the widths it had "
                         "(data/trace_widths.txt). Refuses a run that does not "
                         "tile into whole instructions.")
    args = ap.parse_args(argv)

    bank, start, end = int(args.bank, 16), int(args.start, 16), int(args.end, 16)
    if not (0x8000 <= start < end <= 0x10000):
        ap.error("need $8000 <= start < end <= $10000")

    rom = read_rom()
    data = bank_view(rom, bank)
    hints = scan(rom, bank, start, end)

    if args.scan:
        for tgt, sites in sorted(hints.items()):
            print(f"hint ${tgt:04X} <- {', '.join(sorted(set(sites))[:6])}")
        print()

    seeds = [parse_seed(s) for s in args.seed]
    if args.trace_seeds:
        path = ROOT / "data" / "trace_seeds.txt"
        for line in path.read_text().splitlines() if path.exists() else []:
            line = line.split(";")[0].strip()
            if not line:
                continue
            where, widths = line.split()
            bank_n, addr = where.split(":")
            if int(bank_n, 16) != (bank & 0x7F):
                continue
            addr = int(addr, 16)
            if start <= addr < end:
                m, x = widths.split("/")
                seeds.append((addr, int(m), int(x)))
    if not seeds and not args.auto_seeds:
        ap.error("no seeds; pass --seed or --auto-seeds (see --scan)")

    explicit = len(seeds)
    region = Region(data, bank, start, end).run(seeds)
    if args.auto_seeds:
        pending = [(t, 16, 16) for t in sorted(hints)]
        progress = True
        while progress:
            progress = False
            # Dispatch tables the descent has met: a JMP/JSR (abs,X) operand is
            # where the pointer words live, so no byte of a table can start an
            # instruction, and the table's entries are the real code targets.
            # A scan candidate can be a phantom -- the operand of
            # `ADC #$004C` contains `4C 00 9F`, which reads as `JMP $9F00`
            # and used to seed the middle of the $9EEA table, decoding its
            # five $9F3C entry words as three bogus instructions and
            # mis-splitting the real handler at $9F0A. Candidates inside a
            # table span are dropped; the entries are offered instead,
            # through the same overlap/suspect trial gate as every other
            # candidate. Tables are collected from region.indirect AND from
            # region.code: a trace-inserted JMP (abs,X) never appears in
            # region.indirect, and its table must be protected anyway.
            tbls = {tbl for _a, _m, tbl in region.indirect if isinstance(tbl, int)}
            for insn in region.code.values():
                if insn.mode == "indx" and insn.mnem in FLOW:
                    t = insn.target()
                    if isinstance(t, int):
                        tbls.add(t)
            spans = []   # (entry-span start, entries) — do NOT name the loop
            #            variables `start`/`end`: they would shadow the
            #            region bounds below (a RAM-dispatch JMP ($0008,X)
            #            once rebound `start` to $0008 and the whole region
            #            rebuilt over the wrong span).
            for tbl in sorted(tbls):
                span_start, entries = bounded_table(data, tbl)
                if entries and not any(s[0] == span_start for s in spans):
                    spans.append((span_start, entries))
            for span_start, entries in sorted(spans):
                for e in entries:
                    if e in region.code or e in region._own or \
                            any(c[0] == e for c in pending) or \
                            any(s[0] == e for s in seeds):
                        continue
                    pending.append((e, 16, 16))
            for candidate in list(pending):
                tgt = candidate[0]
                if any(s0 <= tgt < s0 + 2 * len(es) for s0, es in spans):
                    pending.remove(candidate)
                    continue
                if tgt in region.code or tgt in region._own:
                    pending.remove(candidate)
                    continue
                trial = Region(data, bank, start, end)
                trial.code, trial._own = dict(region.code), dict(region._own)
                trial._root = dict(region._root)
                trial.labels = set(region.labels)
                trial._cur = len(seeds)
                trial._push(tgt, candidate[1], candidate[2], ("scan", None))
                while trial._queue:
                    a, mm, xx, src = trial._queue.pop(0)
                    trial._walk(a, mm, xx, src)
                if trial.overlaps or trial.suspects:
                    pending.remove(candidate)
                    continue
                region.code, region._own, region._root = trial.code, trial._own, trial._root
                region.labels |= trial.labels
                region.conflicts += trial.conflicts
                region.indirect.extend(trial.indirect)
                for key, sites in trial.ext.items():
                    region.ext.setdefault(key, []).extend(sites)
                seeds.append(candidate)
                pending.remove(candidate)
                progress = True

    region, dropped = build_region(data, bank, start, end, seeds)

    if args.traced_runs:
        widths = known_widths(bank)
        never_code = data_runs(bank)
        removed = 0
        for a, insn in list(region.code.items()):
            if any(k in never_code for k in range(a, a + insn.length)):
                del region.code[a]
                for k in range(a, a + insn.length):
                    region._own.pop(k, None)
                region._root.pop(a, None)
                removed += 1
        if removed:
            print(f"  data-flagged bytes: {removed} instruction(s) the trace "
                  "never fetched as code, emitted as data")
        runs = []
        addr = start
        while addr < end:
            if addr in widths:
                run_end = addr
                while run_end < end and run_end in widths:
                    run_end += 1
                runs.append((addr, run_end))
                addr = run_end
            else:
                addr += 1
        added = replaced = 0
        seen_entries = trace_entries()
        entries = {a for a in widths
                   if start <= a < end and (bank & 0x7F, a) in seen_entries}
        branch_targets = {insn.target() for insn in region.code.values()
                          if isinstance(insn.target(), int)}
        for lo, hi in runs:
            pos, tiles = lo, []
            while pos < hi:
                m, x = widths[pos]
                insn = decode(data, pos, m, x)
                if insn.mnem in SUSPECT or pos + insn.length > hi:
                    tiles = None
                    break
                tiles.append(insn)
                pos += insn.length
            if tiles is None:
                continue
            for insn in tiles:
                a = insn.addr
                prev = region.code.get(a)
                if prev is not None and prev.length == insn.length:
                    continue
                region.code[a] = insn
                for k in range(a, a + insn.length):
                    region._own[k] = a
                region._root[a] = -2
                region.labels.add(a)
                if prev is not None:
                    replaced += 1
                else:
                    added += 1
        # A byte the emulator saw a branch land on starts an instruction. If
        # the descent put an instruction boundary elsewhere, realign from that
        # byte. Branch targets are never moved: deleting one would emit a
        # numeric branch target, and asar resolves those in the current bank.
        for a in sorted(entries):
            covering = [b for b in region.code
                        if b <= a < b + region.code[b].length]
            if len(covering) == 1 and covering[0] == a:
                continue
            if any(c in branch_targets for c in covering):
                continue
            pos = a
            while pos < end:
                m, x = widths.get(pos, (16, 16))
                insn = decode(data, pos, m, x)
                if insn.mnem in SUSPECT or any(k in never_code
                                              for k in range(pos, pos + insn.length)):
                    break
                region.code[pos] = insn
                for k in range(pos, pos + insn.length):
                    region._own[k] = pos
                region._root[pos] = -2
                region.labels.add(pos)
                added += 1
                pos += insn.length
                if pos >= end or pos in region.code:
                    break
        print(f"  traced runs: {added} instruction(s) inserted, "
              f"{replaced} boundary(s) corrected from executed bytes")

    header = [
        "; ============================================================",
        f"; Bank ${bank:02X} — ${bank:02X}:{start:04X}-${bank:02X}:{end - 1:04X}",
        "; Emitted by tools/recomp.py. Reassembles byte-for-byte; gated by",
        "; `make verify` (SHA-1) and `--verify` (this slice).",
        "; ============================================================",
    ]
    source = emit(region, header)
    report(region, bank, start, end, seeds, dropped, source)

    ok, detail = True, "not requested"
    if args.verify:
        ok, detail = verify(region, source, rom)
        print(("  VERIFIED byte-exact: " if ok else "  VERIFY FAILED: ") + detail)
    if args.check:
        committed = Path(args.check).read_text() if Path(args.check).exists() else ""
        if committed != source:
            print(f"  DRIFT: committed {args.check} is not what the tool emits "
                  "(run the emit command again)")
            ok = False
        else:
            print(f"  committed {args.check} matches the tool's output")

    if args.out:
        if args.verify and not ok:
            print("  not written: the emitted source does not reassemble to the ROM")
            return 1
        Path(args.out).write_text(source)
        print(f"  wrote {args.out}")
    elif args.print_src or not args.verify:
        sys.stdout.write(source)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
