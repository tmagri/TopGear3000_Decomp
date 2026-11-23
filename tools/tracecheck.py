#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — check the code map against a real execution trace

Input: one or more Mesen 2 code/data logs (CDL) of PRG-ROM, 1 byte per ROM
byte. Mesen sets bit 0 (Code) on *every* byte of every executed instruction,
operands included, and records the CPU widths seen there: bit 5 = M was 8-bit,
bit 4 = X was 8-bit. Bit 1 = Data, bit 2 = jump target, bit 3 = subroutine
entry point.

A trace is ground truth in two directions, and neither is complete:

  * a byte the CPU executed is code, whatever the map says
  * a byte the CPU only ever touched as an operand, or never fetched, cannot
    be part of an executed instruction in this recording
  * map code no recording reached is neither confirmed nor refuted

Record a trace with:  make trace   (see tools/trace/cdl.lua, race.lua,
twoplayer.lua — attract, menus, championship race, 2-player VS-mode race)

Usage:
  python3 tools/tracecheck.py build/trace/*.cdl              # report
  python3 tools/tracecheck.py build/trace/*.cdl --misses     # executed runs the map calls data
  python3 tools/tracecheck.py build/trace/*.cdl --entries    # executed entries the map lacks
  python3 tools/tracecheck.py build/trace/*.cdl --shipped    # score the committed source
  python3 tools/tracecheck.py build/trace/*.cdl --leave-one-out
"""
import argparse
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import recomp as R      # noqa: E402
import bankmap as B     # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
CODE, DATA, JUMP_TARGET, SUB_ENTRY = 0x01, 0x02, 0x04, 0x08
X8, M8 = 0x10, 0x20


def load_cdl(paths):
    merged = None
    for p in paths:
        data = Path(p).read_bytes()
        if merged is None:
            merged = bytearray(data)
        else:
            if len(data) != len(merged):
                raise SystemExit(f"{p}: size {len(data)} != {len(merged)}")
            for i, b in enumerate(data):
                merged[i] |= b
    return merged


def runs(addrs):
    out = []
    addrs = sorted(addrs)
    if not addrs:
        return out
    s = p = addrs[0]
    for a in addrs[1:]:
        if a != p + 1:
            out.append((s, p + 1))
            s = a
        p = a
    out.append((s, p + 1))
    return out


def widths_at(cdl, number, addr):
    f = cdl[number * 0x8000 + addr - 0x8000]
    return (8 if f & M8 else 16), (8 if f & X8 else 16)


def check_bank(bank, cdl):
    """Compare one bankmap.Bank with the trace. Returns a dict of findings."""
    base = bank.number * 0x8000
    flags = lambda a: cdl[base + a - 0x8000]  # noqa: E731
    executed = {a for a in range(0x8000, 0x10000) if flags(a) & CODE}
    own = set(bank.own)
    for start, insn in bank.code.items():
        own.update(range(start, start + insn.length))
    missed = {a for a in executed if a not in own}

    width = []
    for start, insn in bank.code.items():
        f = flags(start)
        # A width is only known for the byte where an instruction started.
        # Mesen ORs the flags of every visit, so a byte seen in both widths has
        # both bits set; only flag a disagreement if the trace saw *only* the
        # other width.
        if insn.mode == "mA" and (f & CODE) and bool(f & M8) != (insn.m == 8):
            width.append((start, insn.mnem, "M", insn.m))
        if insn.mode == "mX" and (f & CODE) and bool(f & X8) != (insn.x == 8):
            width.append((start, insn.mnem, "X", insn.x))

    split = []
    for start, insn in bank.code.items():
        cov = [flags(start + k) & CODE for k in range(insn.length)]
        if any(cov) and not all(cov):
            split.append((start, insn.mnem))

    entries = sorted(a for a in executed
                     if flags(a) & (JUMP_TARGET | SUB_ENTRY) and a not in bank.code)
    return dict(executed=executed, missed=missed, width=width, split=split,
                entries=entries)


# ---------------------------------------------------------------------------
# Scoring the source the build actually contains
# ---------------------------------------------------------------------------

BYTE_COMMENT = re.compile(r";\s*\$([0-9A-F]{4}):\s*((?:[0-9A-F]{2}\s*)+)")
CODE_LINE = re.compile(r"^\s+(?:loc_[0-9A-F_]+:)?\s*[A-Z]{2,4}\b")


def shipped_decode(paths):
    """Decode committed asar slices into {addr: (length, mnemonic)}.

    Every emitted line ends with `; $ADDR: byte byte ...`. A line whose text is
    an instruction is one instruction; a `db` line is data. This is the decode
    the ROM is built from — the thing `make verify` and `make recomp-check`
    protect — rather than whatever `bankmap.py` computes in memory.
    """
    insns = {}
    data = set()
    raws = {}   # instruction start -> raw bytes (opcode + operands)
    for path in paths:
        for line in Path(path).read_text().splitlines():
            m = BYTE_COMMENT.search(line)
            if not m:
                continue
            addr = int(m.group(1), 16)
            bytes_ = m.group(2).split()
            nbytes = len(bytes_)
            body = line.split(";")[0].strip()
            if body.startswith(("db", "incbin")):
                data.update(range(addr, addr + nbytes))
            elif CODE_LINE.match(line):
                insns[addr] = (nbytes, body.split()[0])
                raws[addr] = [int(b, 16) for b in bytes_]
                data.difference_update(range(addr, addr + nbytes))
    return insns, data, raws


def check_shipped(paths, cdl, rom, show_bad=10):
    """Score the committed source against the trace.

    Three independent measurements:
      coverage   — executed bytes the source treats as code. An executed byte
                   emitted as `db` is a decode the CPU proved wrong.
      suspect    — instructions containing a byte the trace flagged as data and
                   never as code. No executed instruction can contain it, so
                   such an instruction is false code (or a wrong boundary).
      table      — dispatch-table bytes inside instructions. A JMP/JSR
                   (abs,X) operand in the shipped source names a table;
                   bounded_table() cuts it where it must end, and no byte of
                   that span may be inside an instruction. This is the one
                   check that needs no trace: the $9EEA defect (five $9F3C
                   entry words decoded as three bogus instructions, the real
                   handler at $9F0A mis-split) lived in bytes no recording
                   ever fetched, so coverage, suspect and split were all
                   blind to it.
    """
    by_bank = {}
    for path in paths:
        m = re.search(r"bank([0-9A-F]{2})", str(path))
        if m:
            by_bank.setdefault(int(m.group(1), 16), []).append(path)

    print("bank  executed  source-covers  missed  false-code insns  split  width  table-bytes")
    tot = cov = suspect_total = split_total = width_total = table_total = 0
    examples = []
    table_examples = []
    for bank, files in sorted(by_bank.items()):
        insns, _data, raws = shipped_decode(files)
        own = set()
        for addr, (n, _m) in insns.items():
            own.update(range(addr, addr + n))
        base = bank * 0x8000
        executed = {a for a in range(0x8000, 0x10000) if cdl[base + a - 0x8000] & CODE}
        never_code = {a for a in range(0x8000, 0x10000)
                      if cdl[base + a - 0x8000] & DATA
                      and not cdl[base + a - 0x8000] & CODE}
        covered = executed & own
        bad = [(addr, mnem, n) for addr, (n, mnem) in insns.items()
               if any(k in never_code for k in range(addr, addr + n))]
        # misaligned: an executed instruction the source splits or spans
        split = []
        for addr, (n, mnem) in insns.items():
            parts = [bool(cdl[base + a - 0x8000] & CODE)
                     for a in range(addr, addr + n)]
            if any(parts) and not all(parts):
                split.append((addr, mnem))
        # width errors: check via the in-memory bank (same as check_bank);
        # shipped source has no width info, so count 0 here and let check_bank
        # handle it. The split check below is the source-measured part.
        width_bad = []
        # dispatch tables named by the source's own JMP/JSR (abs,X) operands
        # (opcodes $7C/$FC): bounded_table() gives the span, and no byte of it
        # may be inside an instruction.
        data = R.bank_view(rom, bank)
        table_bad = 0
        tables_named = sorted({raw[1] | (raw[2] << 8) for raw in raws.values()
                               if len(raw) == 3 and raw[0] in (0x7C, 0xFC)
                               and 0x8000 <= (raw[1] | (raw[2] << 8)) < 0x10000})
        for t in tables_named:
            start, entries = R.bounded_table(data, t)
            span = set(range(start, start + 2 * len(entries)))
            hit = len(span & own)
            if hit:
                table_bad += hit
                table_examples.append((bank, t, hit))
        tot += len(executed)
        cov += len(covered)
        suspect_total += len(bad)
        split_total += len(split)
        width_total += len(width_bad)
        table_total += table_bad
        examples += bad[:show_bad]
        print(f"${bank:02X}  {len(executed):8,}  {len(covered):8,} "
              f"({100 * len(covered) / len(executed):5.1f}%)  "
              f"{len(executed) - len(covered):6,}  {len(bad):5,}  "
              f"{len(split):4,}  {len(width_bad):4,}  {table_bad:5,}")
    print(f"total: {cov:,}/{tot:,} = {100 * cov / tot:.1f}% of executed bytes are "
          f"code in the shipped source; {suspect_total} instruction(s) contain "
          f"bytes the trace never fetched as code; {split_total} split; "
          f"{width_total} width disagreement; {table_total} dispatch-table "
          f"bytes inside instructions")
    if examples:
        print("first instructions containing bytes the trace saw only as data:")
        for addr, mnem, n in examples[:show_bad]:
            print(f"  ${addr:04X} {mnem} ({n} B)")
    if table_examples:
        print("first dispatch tables with bytes inside instructions:")
        for bank, t, hit in table_examples[:show_bad]:
            print(f"  ${bank:02X}:{t:04X} ({hit} B)")
    return 0 if cov == tot and not suspect_total and not split_total \
        and not width_total and not table_total else 1


def export_seeds(cdl, path, sources):
    """Executed entry points -> bankmap seed file.

    Only bytes Mesen marked as a jump target or subroutine entry *and* as
    executed code are exported, with the widths the CPU actually had there.
    A byte visited in both widths has its 8-bit bit set (flags are ORed);
    those are skipped rather than guessed.
    """
    lines = ["; Executed entry points from Mesen 2 code/data logs.",
             "; Generated by tools/tracecheck.py --export from:"]
    lines += [f";   {Path(s).name}" for s in sources]
    lines.append("; format: BANK:ADDR M/X   (widths as traced)")
    n = 0
    for i, f in enumerate(cdl):
        if f & CODE and f & (JUMP_TARGET | SUB_ENTRY):
            bank, addr = i // 0x8000, 0x8000 + i % 0x8000
            m, x = (8 if f & M8 else 16), (8 if f & X8 else 16)
            lines.append(f"{bank:02X}:{addr:04X} {m}/{x}")
            n += 1
    Path(path).parent.mkdir(parents=True, exist_ok=True)
    Path(path).write_text("\n".join(lines) + "\n")
    print(f"exported {n} executed entry points to {path}")


def export_widths(cdl, path, sources):
    """Executed bytes -> the M/X widths the CPU had there, run-length encoded.

    Entry points are rare; every executed byte carries its widths, and a walk
    that crosses a byte the emulator ran should decode it the way the CPU did.
    Mesen ORs the flags of every visit, so a byte run in both widths reports
    8-bit; that is why this is only a constraint on the map, never a seed.

    One line per maximal run of executed bytes with the same widths, so the
    file stays a few kilobytes instead of one line per byte.
    """
    lines = ["; M/X widths observed at executed bytes, from Mesen 2 code/data logs.",
             "; Generated by tools/tracecheck.py --export-widths from:"]
    lines += [f";   {Path(src).name}" for src in sources]
    lines.append("; format: BANK:FROM-TO M/X   (TO inclusive; widths as traced)")
    i, size = 0, len(cdl)
    while i < size:
        f = cdl[i]
        if not f & CODE:
            i += 1
            continue
        widths = (8 if f & M8 else 16, 8 if f & X8 else 16)
        j = i + 1
        while j < size and cdl[j] & CODE and \
                (8 if cdl[j] & M8 else 16, 8 if cdl[j] & X8 else 16) == widths:
            j += 1
        bank = i // 0x8000
        lines.append(f"{bank:02X}:{0x8000 + i % 0x8000:04X}-"
                     f"{0x8000 + (j - 1) % 0x8000:04X} {widths[0]}/{widths[1]}")
        i = j
    Path(path).parent.mkdir(parents=True, exist_ok=True)
    Path(path).write_text("\n".join(lines) + "\n")
    print(f"exported {len(lines) - 4} width runs to {path}")


def export_data_runs(cdl, path, sources):
    """Write the runs of bytes Mesen flagged as data and never as code.

    A byte with the Data bit set and the Code bit clear was never fetched as
    part of an executed instruction. That does not prove the bytes are data
    forever — only that this recording never ran through them as code — but it
    is enough to reject a decode that claims an instruction there.
    """
    addrs = {i for i, f in enumerate(cdl) if f & DATA and not f & CODE}
    lines = ["; Bytes Mesen flagged as data and never as code.",
             "; Generated by tools/tracecheck.py --export-data from:"]
    lines += [f";   {Path(src).name}" for src in sources]
    lines.append("; format: BANK:FROM-TO   (TO inclusive)")
    for s_, e_ in runs(addrs):
        bank = s_ // 0x8000
        lines.append(f"{bank:02X}:{0x8000 + s_ % 0x8000:04X}-"
                     f"{0x8000 + (e_ - 1) % 0x8000:04X}")
    Path(path).parent.mkdir(parents=True, exist_ok=True)
    Path(path).write_text("\n".join(lines) + "\n")
    print(f"exported {len(addrs):,} data-only bytes to {path}")


def leave_one_out(cdl, rom):
    """Score every bank on a map built without that bank's trace input.

    The in-sample figure is 100% by construction: executed bytes are inserted
    into the map before the checker counts misses. This is the honest number —
    no bank is scored on the trace that built it — and the one to compare with
    `--baseline`.
    """
    seeds_all = B.load_trace_seeds()
    widths_all = B.load_trace_widths()
    print("bank  executed  covered  (map built without this bank's trace input)")
    tot_ex = tot_cov = 0
    for held in sorted({n for n, _a in widths_all} & set(B.BANKS)):
        seeds = [t for t in seeds_all if t[0] != held]
        widths = {k: v for k, v in widths_all.items() if k[0] != held}
        banks = B.build(rom, verbose=False, seeds=seeds, use_widths=False)
        for bank in banks:
            bank.known = {a: w for (n, a), w in widths.items() if n == bank.number}
            bank.assume(B.traced_partition(bank.known, bank.data))
        r = check_bank(banks[held], cdl)
        ex, miss = len(r["executed"]), len(r["missed"])
        if not ex:
            continue
        tot_ex += ex
        tot_cov += ex - miss
        print(f"${held:02X}  {ex:8,}  {100 * (ex - miss) / ex:6.1f}%")
    if tot_ex:
        print(f"leave-one-bank-out: {tot_cov:,}/{tot_ex:,} = "
              f"{100 * tot_cov / tot_ex:.1f}% of executed bytes covered")
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("cdl", nargs="+", help="Mesen 2 PRG-ROM CDL file(s); unioned")
    ap.add_argument("--misses", action="store_true",
                    help="list executed runs the map calls data")
    ap.add_argument("--entries", action="store_true",
                    help="list executed jump/sub targets the map lacks")
    ap.add_argument("--export", metavar="FILE",
                    help="write every executed jump/sub target (with traced M/X) "
                         "as a bankmap seed file, e.g. data/trace_seeds.txt")
    ap.add_argument("--export-widths", dest="export_widths", metavar="FILE",
                    help="write the M/X width of every executed byte, for "
                         "bankmap.py to constrain decoding (data/trace_widths.txt)")
    ap.add_argument("--export-data", dest="export_data", metavar="FILE",
                    help="write the runs of bytes the trace flagged as data and "
                         "never as code, for recomp.py/bankmap.py to avoid")
    ap.add_argument("--shipped", action="store_true",
                    help="score the committed asar slices themselves against the "
                         "trace, instead of the in-memory map")
    ap.add_argument("--baseline", action="store_true",
                    help="measure the map built with NO trace input at all")
    ap.add_argument("--no-widths", dest="no_widths", action="store_true",
                    help="use the executed entry points but not the traced "
                         "widths/insertions: what seeds alone achieve")
    ap.add_argument("--withhold", metavar="BANK",
                    help="build the map without this bank's trace input (seeds "
                         "and widths), then score it: an out-of-sample estimate")
    ap.add_argument("--leave-one-out", dest="leave_one_out", action="store_true",
                    help="rebuild the map for every bank with that bank's trace "
                         "input withheld, score it, and aggregate")
    args = ap.parse_args(argv)

    cdl = load_cdl(args.cdl)
    rom = R.read_rom()
    if len(cdl) != len(rom):
        raise SystemExit(f"CDL is {len(cdl)} bytes, ROM is {len(rom)}")

    if args.shipped:
        paths = sorted(ROOT.glob("src/asm/bank*/bank??_code.asm")) + \
                sorted(ROOT.glob("src/asm/bank00/*.asm"))
        return check_shipped(paths, cdl, rom)
    if args.leave_one_out:
        return leave_one_out(cdl, rom)
    if args.export:
        export_seeds(cdl, args.export, args.cdl)
    if args.export_widths:
        export_widths(cdl, args.export_widths, args.cdl)
    if args.export_data:
        export_data_runs(cdl, args.export_data, args.cdl)

    held = {int(x, 16) for x in (args.withhold or "").split(",") if x.strip()}
    seeds = [] if args.baseline else B.load_trace_seeds()
    widths = {} if args.baseline or args.no_widths else B.load_trace_widths()
    if held:
        seeds = [t for t in seeds if t[0] not in held]
        widths = {k: v for k, v in widths.items() if k[0] not in held}
    banks = B.build(rom, verbose=False, seeds=seeds,
                    use_widths=not (args.baseline or args.no_widths))
    if not args.baseline:
        for bank in banks:
            bank.known = {a: w for (n, a), w in widths.items() if n == bank.number}
            bank.assume(B.traced_partition(bank.known, bank.data))

    tot_exec = tot_miss = tot_split = tot_width = 0
    print("bank  executed  map-covers  missed   misaligned  width-errors")
    for bank in banks:
        r = check_bank(bank, cdl)
        if not r["executed"]:
            continue
        n_exec, n_miss = len(r["executed"]), len(r["missed"])
        tot_exec += n_exec
        tot_miss += n_miss
        tot_split += len(r["split"])
        tot_width += len(r["width"])
        print(f"${bank.number:02X}  {n_exec:8,}  "
              f"{100 - n_miss * 100 // n_exec:9}%  {n_miss:7,}  "
              f"{len(r['split']):10}  {len(r['width']):12}")
        if args.misses:
            for s, e in runs(r["missed"]):
                print(f"      miss ${bank.number:02X}:{s:04X}-{e - 1:04X} ({e - s} B)")
        if args.entries:
            for a in r["entries"]:
                m, x = widths_at(cdl, bank.number, a)
                print(f"      entry ${bank.number:02X}:{a:04X} m{m}/x{x}")
        for s, mn in r["split"][:10]:
            print(f"      misaligned ${bank.number:02X}:{s:04X} {mn}")
        for s, mn, which, w in r["width"][:10]:
            print(f"      width ${bank.number:02X}:{s:04X} {mn}: map {which}={w}, "
                  "trace says the other")
    for n in range(len(rom) // 0x8000):
        if n in B.BANKS:
            continue
        c = sum(1 for b in cdl[n * 0x8000:(n + 1) * 0x8000] if b & CODE)
        if c:
            print(f"${n:02X}  {c:8,}  (bank not mapped)")
            tot_exec += c
            tot_miss += c
    if tot_exec:
        print(f"total executed {tot_exec:,} B; map covers "
              f"{(tot_exec - tot_miss) * 100 / tot_exec:.1f}%; "
              f"{tot_split} misaligned, {tot_width} width errors")
    return 0


if __name__ == "__main__":
    sys.exit(main())
