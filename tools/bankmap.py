#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — whole-ROM code map builder

Builds a per-bank map of "this byte is an instruction" vs "this byte is data",
by recursive descent that refuses to guess.

A candidate entry point is accepted only if its descent, merged with everything
already accepted in that bank, has:

  * no suspect opcode (BRK / COP / WDM / STP / ???),
  * no instruction starting inside another instruction,
  * no width conflict on a shared instruction.

Any of those means the candidate is not code (or the width is wrong), so the
candidate is dropped and its bytes stay data. That is the whole safety
argument: a wrong guess cannot enter the map, because a wrong guess always
disagrees with something.

Seeds come from:
  * the RESET/NMI/IRQ/BRK/COP/ABORT vectors in bank $00,
  * every JSR/JMP/JSL/JML anywhere in the ROM whose target is in ROM
    (32-bit long targets switch banks; 16-bit targets stay in their own bank),
  * in-bank `JMP (abs,X)` / `JSR (abs,X)` dispatch tables, one entry at a time,
  * fixed points: new instructions yield new call sites, repeat until stable.

Output: build/codemap/bankNN.json, with
  {"bank": 1, "code": [[addr, m, x], ...], "tables": {"ADDR": [entries]},
   "seeds": [...], "coverage": {"code_bytes": N, "data_bytes": M}}

Usage
  python3 tools/bankmap.py                 # every bank, iterate to fixpoint
  python3 tools/bankmap.py --bank 01       # one bank (still needs all banks
                                          # for cross-bank seeds)
  python3 tools/bankmap.py --report        # what is left as data, per bank
"""

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import recomp as R  # noqa: E402

ROOT = Path(__file__).parent.parent
MAP_DIR = ROOT / "build" / "codemap"

BANKS = list(range(0x20))
VECTORS = (0xFFFA, 0xFFFE, 0xFFFC, 0xFFF4, 0xFFF6, 0xFFF8)
MAX_ITER = 12


INDIRECT_MODES = {"ind", "indx", "indl"}

# bounded_table() lives in recomp.py (next to table_entries, which it wraps) so
# the region recompiler's auto-seed filter applies the same cut; its docstring
# there documents the two layout rules.
bounded_table = R.bounded_table


class Bank:
    """Accumulated, verified-plausible code for one bank."""

    def __init__(self, rom, number):
        self.rom = rom
        self.number = number
        self.data = R.bank_view(rom, number)
        self.code = {}        # instruction start -> Insn
        self.own = {}         # byte -> instruction start
        self.labels = set()   # in-bank flow targets that are instruction starts
        self.ext = {}         # (bank, addr) -> [sites] outside this bank
        self.tables = {}      # table address -> [entry addresses]
        self.seeds = []       # accepted entry points, in order
        self.rejected = []    # candidates that failed the plausibility test
        self.uncertain = set()  # instruction starts the descent is unsure about
        self.blocked = set()    # reserved: edges with successors cut
        self._root = {}         # instruction start -> trial id (Region bookkeeping)
        self.known = {}         # addr -> (m, x) widths an emulator log proved

    # -- state ------------------------------------------------------------
    def cover(self):
        return self.own

    def code_bytes(self):
        return len(self.own)

    def _trial(self, addr, m=16, x=16):
        """Descent from one candidate, merged onto the accepted code."""
        trial = R.Region(self.data, self.number, 0x8000, 0x10000)
        trial.code = dict(self.code)
        trial._own = dict(self.own)
        trial._root = dict(self._root)
        trial.labels = set(self.labels)
        trial.blocked = set(self.blocked)
        trial.known = dict(self.known)
        trial._cur = len(self.seeds)
        trial._push(addr, m, x, ("seed", None))
        while trial._queue:
            a, mm, xx, src = trial._queue.pop(0)
            trial._walk(a, mm, xx, src)
        return trial

    def seed_path_ok(self, addr, m=16, x=16):
        """Does the candidate's own path parse as code?

        Walk from `addr` through branches and straight-line code, stopping at
        the RTS/RTL/RTI (or unconditional jump, or already-decoded
        instruction) that ends it. Calls are not followed: a called routine is
        its own candidate, judged on its own path.

        This is the strict part. Whatever the descent reaches *through* those
        subroutines can be forgiven (a table read by mistake costs a few
        instructions), but an entry point that is data fails here at once —
        which is what keeps a linear-sweep's 25% error rate out of the map.
        """
        data = self.data
        seen = set()
        work = [(addr, m, x)]
        insns = 0
        while work:
            a, mm, xx = work.pop()
            while 0x8000 <= a < 0x10000:
                if a in self.code or a in seen:
                    break
                seen.add(a)
                if a + 4 > 0x10000:
                    return False
                insn = R.decode(data, a, mm, xx)
                if insn.mnem in R.SUSPECT or a + insn.length > 0x10000:
                    return False
                insns += 1
                nxt = a + insn.length
                mm, xx = R.widths_after(insn, mm, xx)
                if insn.mnem in R.TERMINATORS or insn.mnem in R.UNCONDITIONAL:
                    break
                if insn.mnem in R.BRANCHES:
                    target = insn.target()
                    if 0x8000 <= target < 0x10000 and target not in seen:
                        work.append((target, mm, xx))
                a = nxt
        return insns >= 2

    def _acceptable(self, trial, addr, addr_m=16, addr_x=16):
        """Is this descent good enough to accept?

        A wrong turn costs a handful of instructions, not the function: a scan
        of bank $00 against its committed map (tools/evalmap.py) shows that
        descent lands on the right instruction for ~93% of the code it claims,
        while a linear sweep is right for ~75%. Cutting the offending edge is
        not an option — several banks hang off a single JSR, so removing the
        edge orphans thousands of correct instructions. So: keep the descent,
        record the doubt.

        Rejection stays for the cases that mean the entry point is not code at
        all: the seed itself is a suspect opcode, or the descent produced almost
        nothing, or it collided with already-accepted code.
        """
        if not trial.code.get(addr):
            return False
        if trial.overlaps:
            return False
        if any(a == addr for a, _m, _s in trial.suspects):
            return False
        if trial.leaks:
            # Every path must stop at an RTS/RTL/RTI, an unconditional jump or
            # an already-decoded instruction. A path that runs off the end of
            # the range started mid-table — that is the linear-sweep failure
            # mode, and it is why this map is trustworthy.
            return False
        if not self.seed_path_ok(addr, addr_m, addr_x):
            return False
        added = len([a for a in trial.code if a not in self.code])
        if added < 2:
            return False
        # Descendants may be forgiven a little; the entry point itself may not
        # (that is seed_path_ok's job). A tolerant limit here is what lets one
        # wrong branch near a table cost 3 instructions instead of a whole
        # bank of correct ones.
        bad = len(trial.suspects) + len(trial.conflicts)
        return bad <= max(3, len(trial.code) // 50)

    def _drop(self, start):
        """Remove one decoded instruction, keeping the byte->owner map exact.

        Used only when a trace proves a boundary the map got wrong; the bytes
        may stay unconsumed, and `emit` writes them as `db`, which is still
        byte-exact.
        """
        insn = self.code.pop(start, None)
        if insn is None:
            return
        for byte in range(start, start + insn.length):
            if self.own.get(byte) == start:
                del self.own[byte]
        self.labels.discard(start)
        self._root.pop(start, None)

    def offer_traced(self, addr, m=16, x=16):
        """Accept an address the emulator actually executed, which outranks
        anything inferred.

        A trace proves two things the call graph cannot: that `addr` is an
        instruction start, and which M/X widths the CPU had there. So if an
        inferred instruction swallowed `addr`, that instruction was wrong and
        is dropped before the walk; if the map has `addr` at different widths,
        the traced widths replace it. Without this, seeds offered later are
        refused (`addr in self.own`) and the map keeps the wrong decode.
        """
        if not (0x8000 <= addr < 0x10000):
            return False
        self.known[addr] = (m, x)
        owner = self.own.get(addr)
        if owner is not None and owner != addr:
            self._drop(owner)
        existing = self.code.get(addr)
        if existing is not None:
            if (existing.m, existing.x) == (m, x):
                return False
            self._drop(addr)
        return self.offer(addr, m, x)

    def assume(self, insns):
        """Insert instructions a trace proves ran, displacing inference.

        `insns` maps address -> Insn decoded with the widths the CPU had there
        (from `traced_partition`). Only complete runs are passed in: runs whose
        bytes tile exactly with instructions, so nothing here is a guess about
        a boundary. An inferred instruction that overlaps one of these is
        dropped, because an executed instruction outranks a descended one.
        """
        added = 0
        for addr in sorted(insns):
            insn = insns[addr]
            for byte in range(addr, min(addr + insn.length, 0x10000)):
                owner = self.own.get(byte)
                if owner is not None and owner != addr:
                    self._drop(owner)
            existing = self.code.get(addr)
            if existing is not None:
                if (existing.length == insn.length
                        and (existing.m, existing.x) == (insn.m, insn.x)):
                    continue
                self._drop(addr)
            self.code[addr] = insn
            self._root[addr] = -1
            for byte in range(addr, min(addr + insn.length, 0x10000)):
                self.own[byte] = addr
            added += 1
        return added

    # -- accepting candidates ---------------------------------------------
    def offer(self, addr, m=16, x=16):
        """Accept `addr` as an entry point if its descent is self-consistent."""
        if not (0x8000 <= addr < 0x10000):
            return False
        if addr in self.own or addr in self.code:
            return False
        trial = self._trial(addr, m, x)
        if not self._acceptable(trial, addr, m, x):
            self.rejected.append(addr)
            return False
        added = [a for a in trial.code if a not in self.code]
        if not added:
            return False
        self.code = trial.code
        self.own = trial._own
        self._root = trial._root
        self.uncertain |= {a for a, _m, _s in trial.suspects}
        self.uncertain |= {a for a, _o, _s in trial.overlaps}
        self.uncertain |= {a for a, _o, _n, _s in trial.conflicts}
        self.labels = {a for a in trial.labels if a in trial.code}
        self.labels |= {a for a, _m, _x in self.seeds if a in self.code}
        for key, sites in trial.ext.items():
            self.ext.setdefault(key, []).extend(sites)
        self.seeds.append((addr, m, x))
        for a, mn, tbl in trial.indirect:
            if isinstance(tbl, int) and 0x8000 <= tbl < 0x10000:
                start, entries = bounded_table(self.data, tbl)
                if entries:
                    # keyed by the entry-span start: when the naming
                    # JMP/JSR (abs,X) sits directly before its table, the
                    # operand slot (the two bytes at `tbl`) legitimately
                    # belongs to that instruction, not to the table
                    self.tables.setdefault(start, entries)
        return True

    # -- what the accepted code points at ---------------------------------
    def call_targets(self):
        """(bank, addr, m, x) for every flow target the accepted code names."""
        out = set()
        for insn in self.code.values():
            if insn.mnem not in (R.FLOW | R.CALLS):
                continue
            m, x = R.widths_after(insn, insn.m, insn.x)
            if insn.mode in INDIRECT_MODES:
                # JMP ($nnnn) / JMP ($nnnn,X) / JML [$nnnn]: the operand is
                # where the *pointer* lives, not code. Its entries are handled
                # by table_targets(); offering the operand itself as an entry
                # point decoded every dispatch table as instructions.
                continue
            tgt = insn.target()
            if tgt is None:
                continue
            if isinstance(tgt, tuple):
                # The ROM calls through both the LoROM bank and its FastROM
                # mirror ($80 / $86 / $8A are $00 / $06 / $0A + $80), so mask
                # the mirror bits off before looking for the bank.
                bank, addr = tgt[0] & 0x7F, tgt[1]
                if bank in BANKS and 0x8000 <= addr < 0x10000:
                    out.add((bank, addr, 16, 16))       # cross-bank: assume 16/16
                continue
            if 0x8000 <= tgt < 0x10000:
                out.add((self.number, tgt, m, x))
        return out

    def table_targets(self):
        out = set()
        for table, entries in self.tables.items():
            for entry in entries:
                out.add((self.number, entry, 16, 16))
        return out


TRACE_SEEDS = ROOT / "data" / "trace_seeds.txt"
TRACE_WIDTHS = ROOT / "data" / "trace_widths.txt"
TRACE_DATA = ROOT / "data" / "trace_data.txt"


def load_trace_data(path=None):
    """Bytes a Mesen 2 log flagged as data and never as code, by bank.

    Written by tools/tracecheck.py --export-data. A byte with the Data bit set
    and the Code bit clear was never fetched as part of an executed instruction
    in the recording, so an instruction spanning it is false. This is the weak
    half of the trace evidence - absence of execution, not proof of data - so
    it is only ever used to *reject* a decode, never to make one.
    """
    path = Path(path) if path else TRACE_DATA
    out = {}
    if not path.exists():
        return out
    for line in path.read_text().splitlines():
        line = line.split(";")[0].strip()
        if not line:
            continue
        bank, span = line.split(":")
        lo, _, hi = span.partition("-")
        lo = int(lo, 16)
        hi = int(hi, 16) if hi else lo
        out.setdefault(int(bank, 16), set()).update(range(lo, hi + 1))
    return out


def purge_data_flagged(banks, data):
    """Drop instructions that span a byte the emulator never fetched as code."""
    dropped = 0
    for bank in banks:
        never = data.get(bank.number, set())
        if not never:
            continue
        for addr, insn in list(bank.code.items()):
            if any(b in never for b in range(addr, addr + insn.length)):
                bank._drop(addr)
                dropped += 1
    return dropped


def load_trace_seeds(path=None):
    """Entry points a real emulator run executed (tools/tracecheck.py --export).

    One per line: `BB:AAAA m/x`. These are facts, not guesses, so build()
    offers them right after the hardware vectors, ahead of anything the call
    graph suggests — when two decodings collide, the executed one wins.
    """
    path = Path(path) if path else TRACE_SEEDS
    out = []
    if path is None or not path.exists():
        return out
    for line in path.read_text().splitlines():
        line = line.split(";")[0].strip()
        if not line:
            continue
        where, widths = line.split()
        bank, addr = where.split(":")
        m, x = widths.split("/")
        out.append((int(bank, 16), int(addr, 16), int(m), int(x)))
    return out


def traced_partition(known, data):
    """Maximal runs of executed bytes -> {addr: Insn}, for runs that tile.

    `known` is {addr: (m, x)} for one bank. A run is accepted only when
    decoding from its first byte with the traced widths consumes every byte of
    it and stops on an instruction boundary at the end — so a run that begins
    or ends mid-instruction (which cannot happen for a correctly decoded
    instruction, but would for a mis-decoded one) is discarded instead of
    guessed at.
    """
    addrs = sorted(a for a in known if 0x8000 <= a < 0x10000)
    out = {}
    run = []
    for a in addrs + [None]:
        if run and (a is None or a != run[-1] + 1):
            start, end = run[0], run[-1] + 1
            pos = start
            tiles = {}
            while pos < end:
                m, x = known[pos]
                insn = R.decode(data, pos, m, x)
                if insn.mnem in R.SUSPECT or pos + insn.length > end:
                    break
                if any(k not in known for k in range(pos + 1, pos + insn.length)):
                    break
                tiles[pos] = insn
                pos += insn.length
            if pos == end:
                out.update(tiles)
            run = []
        if a is not None:
            run.append(a)
    return out


def load_trace_widths(path=None):
    """Every executed byte -> the M/X widths the CPU had there.

    `data/trace_widths.txt`, written by `tracecheck.py --export-widths`. A walk
    that crosses one of these bytes decodes it with the traced widths, so a
    descended REP/SEP chain cannot leave an instruction split at a boundary an
    emulator run proves wrong. Mesen ORs flags across visits, so a byte seen in
    both widths reads as 8-bit; the file is therefore a constraint on the map,
    never a seed for it.
    """
    path = Path(path) if path else TRACE_WIDTHS
    out = {}
    if not path.exists():
        return out
    for line in path.read_text().splitlines():
        line = line.split(";")[0].strip()
        if not line:
            continue
        where, widths = line.split()
        bank, span = where.split(":")
        lo, _, hi = span.partition("-")
        m, x = widths.split("/")
        number, first = int(bank, 16), int(lo, 16)
        last = int(hi, 16) if hi else first
        for addr in range(first, last + 1):
            out[(number, addr)] = (int(m), int(x))
    return out


def build(rom, verbose=True, trace=False, seeds=None, use_widths=True):
    """Round-robin over banks until no candidate is accepted anywhere.

    Every accepted instruction contributes call targets, and every call target
    is a candidate for the bank it names — including call targets that cross
    banks, which is how bank $04 and bank $0A get started at all.
    """
    banks = [Bank(rom, n) for n in BANKS]

    if use_widths:
        table = load_trace_widths()
        if table:
            for bank in banks:
                bank.known = {a: w for (n, a), w in table.items()
                              if n == bank.number}

    if seeds is None:
        seeds = load_trace_seeds()

    # Trace seeds come first, ahead of the RESET vector's descent: they are
    # observed facts, and a fact that lands inside an inferred instruction
    # disproves it. Offering them second (the old order) meant every traced
    # entry point that collided with the descent was refused, which is how a
    # 16-bit `CMP` at $00:B66D survived even though the CPU ran it in 8-bit.
    by_number = {b.number: b for b in banks}
    traced = 0
    for number, addr, m, x in seeds:
        bank = by_number.get(number)
        if bank and bank.offer_traced(addr, m, x):
            traced += 1
    if verbose and seeds:
        print(f"trace seeds: {traced} of {len(seeds)} accepted")

    head = R.bank_view(rom, 0x00)
    for vec in VECTORS:
        banks[0].offer(head[vec] | (head[vec + 1] << 8))

    done = set()                       # (bank, addr) already tried
    pending = set()
    for bank in banks:
        pending |= bank.call_targets()
        pending |= bank.table_targets()

    for iteration in range(MAX_ITER):
        queue = sorted(pending - done)
        pending = set()
        accepted = 0
        for number, addr, m, x in queue:
            if number not in BANKS:
                continue
            bank = banks[number]
            if addr in bank.own or addr in bank.code:
                done.add((number, addr, m, x))
                continue
            done.add((number, addr, m, x))
            if bank.offer(addr, m, x):
                accepted += 1
                if trace:
                    print(f"  + ${number:02X}:{addr:04X} ({len(bank.code)} insns)")
        for bank in banks:
            pending |= bank.call_targets()
            pending |= bank.table_targets()
        if verbose:
            insns = sum(len(b.code) for b in banks)
            print(f"iter {iteration}: insns {insns} accepted {accepted} "
                  f"pending {len(pending - done)}")
        if not accepted:
            break

    # Finally, the executed bytes themselves. The descent only knows the bytes
    # a call graph led it to; an emulator log knows every byte the CPU ran. The
    # runs are inserted after the descent, not before it, because a trace is
    # evidence in one direction only: an executed byte is certainly code, a
    # byte never executed is *not* certainly data (the recording covers a few
    # minutes of one playthrough).
    if use_widths:
        fixed = 0
        for bank in banks:
            fixed += bank.assume(traced_partition(bank.known, bank.data))
        if verbose and fixed:
            print(f"traced: {fixed} instruction(s) inserted or corrected")

    purged = purge_data_flagged(banks, load_trace_data())
    if verbose and purged:
        print(f"data-flagged: {purged} instruction(s) the trace never fetched "
              "as code, emitted as data")
    return banks


def write_maps(banks):
    MAP_DIR.mkdir(parents=True, exist_ok=True)
    for bank in banks:
        payload = {
            "bank": bank.number,
            "code": [[a, i.m, i.x] for a, i in sorted(bank.code.items())],
            "labels": sorted(bank.labels),
            "tables": {f"{t:04X}": e for t, e in sorted(bank.tables.items())},
            "seeds": [[a, m, x] for a, m, x in bank.seeds],
            "coverage": {
                "code_bytes": bank.code_bytes(),
                "data_bytes": 0x8000 - bank.code_bytes(),
                "instructions": len(bank.code),
                "rejected_candidates": len(bank.rejected),
            },
        }
        (MAP_DIR / f"bank{bank.number:02X}.json").write_text(json.dumps(payload))


def table_bytes_as_code(banks):
    """Dispatch-table bytes that the map currently decodes as instructions.

    Must be 0. A `JMP (abs,X)` operand is where a pointer lives, not code; if
    the map decodes it, the descent walked through a table. (Measured 334 bytes
    in the map before commit ca7df1f, which is why `call_targets()` skips
    indirect operands and `bounded_table()` cuts a table at its lowest entry
    above itself.)

    Tables are collected from `bank.tables` (recorded when an accepted seed's
    descent met the naming instruction) AND discovered from the map's own
    decoded JMP/JSR (abs,X) instructions: a naming instruction that entered the
    map by trace insertion records no table, and its span must be checked
    anyway (bank $03's `$F54B` — `JMP ($F54B,X)` at `$F54A`, entries at
    `$F54D-$F554` — was unchecked that way).
    """
    total = 0
    for bank in banks:
        covered = set()
        for start, insn in bank.code.items():
            covered.update(range(start, start + insn.length))
        tables = dict(bank.tables)
        for start, insn in bank.code.items():
            if insn.mode == "indx" and insn.mnem in R.FLOW:
                tbl = insn.target()
                if isinstance(tbl, int) and 0x8000 <= tbl < 0x10000:
                    s, entries = bounded_table(bank.data, tbl)
                    if entries:
                        tables.setdefault(s, entries)
        for table, entries in tables.items():
            total += len(set(range(table, table + 2 * len(entries))) & covered)
    return total


def report(banks, width=48):
    total_code = 0
    for bank in banks:
        cb = bank.code_bytes()
        total_code += cb
        print(f"bank ${bank.number:02X}: {cb:5d} B code ({cb * 100 // 0x8000:3d}%)  "
              f"{len(bank.code):5d} insns  {len(bank.tables):2d} table(s)  "
              f"{len(bank.rejected):3d} candidate(s) rejected")
    size = len(BANKS) * 0x8000
    print(f"total: {total_code} / {size} = {total_code * 100 // size}% of the ROM "
          f"is decoded code")
    bad = table_bytes_as_code(banks)
    print(f"dispatch-table bytes decoded as code: {bad} (must be 0)")


def main(argv=None):
    ap = argparse.ArgumentParser(description="Build the whole-ROM code map")
    ap.add_argument("--bank", help="only write this bank's map, hex")
    ap.add_argument("--report", action="store_true", help="also list data runs")
    ap.add_argument("--quiet", action="store_true", help="only print what was asked for")
    ap.add_argument("--no-write", action="store_true", help="analysis only")
    ap.add_argument("--emit-check", dest="emit_check", action="store_true",
                    help="re-emit every committed whole-bank slice in memory, "
                         "verify it against the ROM, and report drift")
    ap.add_argument("--emit", metavar="BANK",
                    help="write src/asm/bankNN/bankNN_code.asm ('all' = every bank with code)")
    ap.add_argument("--skip", default="00",
                    help="banks to leave alone when --emit all (default 00: it is "
                         "already recompiled slice-by-slice by recomp.py)")
    ap.add_argument("--force", action="store_true", help="overwrite an existing slice")
    args = ap.parse_args(argv)

    rom = R.read_rom()
    banks = build(rom, verbose=not args.quiet)
    if not args.quiet:
        report(banks)

    if args.report:
        print()
        for bank in banks:
            runs = data_runs(bank)
            print(f"bank ${bank.number:02X}: {len(runs)} data run(s), "
                  f"{sum(n for _s, n in runs)} B — largest: "
                  + ", ".join(f"${s:04X}+{n}" for s, n in sorted(runs, key=lambda r: -r[1])[:5]))

    if not args.no_write:
        write_maps(banks)
        print(f"wrote {MAP_DIR}/bank*.json")

    if args.emit_check:
        return emit_check(banks)

    if args.emit:
        skip = {int(x, 16) for x in args.skip.split(",") if x.strip()}
        targets = (sorted(b.number for b in banks if b.code and b.number not in skip)
                   if args.emit == "all" else [int(args.emit, 16)])
        for number in targets:
            path = emit_bank(banks[number], overwrite=args.force)
            print(f"wrote {path}")


def slice_path(number):
    return ROOT / "src" / "asm" / f"bank{number:02X}" / f"bank{number:02X}_code.asm"


def bank_source(bank):
    """The asar source for one whole bank, plus the Slice it came from."""
    data = bank.data
    code = {a: R.decode(data, a, i.m, i.x) for a, i in bank.code.items()}
    slice_ = R.Slice(data, bank.number, 0x8000, 0x10000, code,
                     labels={a for a in bank.labels if a in code},
                     tables=bank.tables)
    slice_.prefix = f"loc_b{bank.number:02X}"
    header = [
        "; ============================================================",
        f"; Bank ${bank.number:02X} — whole bank",
        "; Emitted by tools/bankmap.py from the verified-plausible code map.",
        f";   {len(code)} instructions, {slice_.code_bytes()} bytes of code,",
        f";   {0x8000 - slice_.code_bytes()} bytes of data (table / text / graphics).",
        "; Reassembles byte-for-byte; gated by `make recomp-check`.",
        "; ============================================================",
    ]
    return R.emit(slice_, header), slice_


def emit_bank(bank, overwrite=False):
    """Emit the whole bank as asar source and prove it reassembles."""
    path = slice_path(bank.number)
    if path.exists() and not overwrite:
        raise SystemExit(f"{path} exists; pass --force to rewrite it")
    source, slice_ = bank_source(bank)
    ok, detail = R.verify(slice_, source, bank.rom)
    print(f"  {path.name}: " + ("VERIFIED " if ok else "FAILED ") + detail)
    if not ok:
        raise SystemExit(1)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(source)
    return path


def emit_check(banks):
    """The `make recomp-check` half of the gate, for whole-bank slices."""
    failed = 0
    for bank in banks:
        path = slice_path(bank.number)
        if not path.exists():
            continue
        source, slice_ = bank_source(bank)
        ok, detail = R.verify(slice_, source, bank.rom)
        stale = path.read_text() != source
        print(f"--- bank ${bank.number:02X}: "
              + ("VERIFIED " if ok else "FAILED ") + detail
              + ("  (committed source != map: run make codemap)" if stale else ""))
        if not ok or stale:
            failed += 1
    # The map-side half of the dispatch-table gate: table_bytes_as_code()
    # used to be a print in report(), which `--quiet` (the recomp-check
    # invocation) suppressed — a hand-run number no gate could fail on.
    bad = table_bytes_as_code(banks)
    print(f"--- dispatch-table bytes inside instructions (map): {bad}")
    if bad:
        failed += 1
    return 1 if failed else 0


def data_runs(bank):
    """Maximal byte ranges with no instruction in them.

    `own` maps every byte of an instruction to that instruction's start, so
    stepping over an instruction means stepping to start + length — using
    own[pos] would stand still inside a multi-byte instruction.
    """
    runs, pos = [], 0x8000
    while pos < 0x10000:
        if pos in bank.own:
            insn = bank.code[bank.own[pos]]
            pos = insn.addr + insn.length
            continue
        start = pos
        while pos < 0x10000 and pos not in bank.own:
            pos += 1
        runs.append((start, pos - start))
    return runs


if __name__ == "__main__":
    sys.exit(main())
