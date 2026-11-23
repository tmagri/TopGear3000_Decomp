#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — score the code map against a reference decode

The map has two independent checks:

  * tools/tracecheck.py — against an emulator run. Ground truth in one
    direction only: executed bytes are certainly code; bytes no recording
    reached are *not* certainly data.
  * this tool — against a reference *decode*: any asar source that reassembles
    byte-for-byte. Useful because a reference decode says something about the
    bytes the trace never executed, and useless for exactly the same reason:
    a decode is a claim, not an observation.

Definitions, per byte:

  TP  the map says code and the reference says code at that byte
  FP  the map says code and the reference says data   -> the map over-claims
  FN  the reference says code and the map says data   -> the map under-claims

Both sides are compared byte-wise, so an instruction decoded at a slightly
different offset still scores as code-on-both; the instruction-start
precision line at the end is the stricter version of the same question.

Usage:
  python3 tools/evalmap.py                      # default reference
  python3 tools/evalmap.py --bank 00 --runs 15  # one bank, list biggest FN runs
"""

import argparse
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import recomp as R      # noqa: E402
import bankmap as B     # noqa: E402

ROOT = Path(__file__).resolve().parent.parent

# The reference is bank $00's slice-by-slice recompilation (tools/recomp.py):
# a different descent, in a different tool, with instructions chosen per
# region. It shares the traced M/X widths with the whole-ROM map, so this is
# cross-tool agreement, not an independent measurement — that is
# tracecheck.py's job. Disagreement here is a lead, not a verdict: one of the
# two decodes is wrong about those bytes.
#
# ALL five slices. An earlier version listed only ppu_dma_render + engine, so
# every map-code byte in init/subroutines/interrupts (1,249 B, of which the CPU
# executes 1,101 B — the boot code) scored fp by construction: the reference
# had no opinion there, not a disagreement.
REFERENCES = {
    0x00: ["src/asm/bank00/init.asm", "src/asm/bank00/subroutines.asm",
           "src/asm/bank00/ppu_dma_render.asm", "src/asm/bank00/interrupts.asm",
           "src/asm/bank00/engine.asm"],
}


def reference_bytes(paths):
    """Each `; $AAAA: xx xx` comment in a verified slice gives addr -> is-start."""
    code = {}
    line_re = re.compile(r";\s*\$([0-9A-F]{4}):\s*((?:[0-9A-F]{2}\s*)+)")
    for rel in paths:
        path = ROOT / rel
        if not path.exists():
            continue
        for line in path.read_text().splitlines():
            m = line_re.search(line)
            if not m:
                continue
            addr = int(m.group(1), 16)
            for i, _byte in enumerate(m.group(2).split()):
                code[addr + i] = i == 0        # only the opcode byte is a start
    return code


def starts(marks):
    return {a for a, is_start in marks.items() if is_start}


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


def score(bank, marks, bank_number, list_runs=10, executed=None):
    own = set(bank.own)
    truth = set(marks)
    tp = own & truth
    fp = own - truth
    fn = truth - own
    print(f"bank ${bank_number:02X}: bytes  truth {len(truth):6,}  "
          f"map {len(own):6,}  tp {len(tp):6,}  "
          f"fp {len(fp):5,} ({len(fp) * 100 // max(1, len(own))}%)  "
          f"fn {len(fn):5,} ({len(fn) * 100 // max(1, len(truth))}%)")

    ref_starts = starts(marks)
    if ref_starts:
        mine = set(bank.code)
        start_tp = len(mine & ref_starts)
        print(f"          instruction starts: {start_tp:,} agree, "
              f"{len(mine - ref_starts):,} not a start in the reference "
              f"({start_tp * 100 // max(1, len(mine))}% precision)")

    if executed is not None:
        base = bank_number * 0x8000
        fn_exec = {a for a in fn if executed[base + a - 0x8000] & 1}
        if fn_exec:
            print(f"          fn bytes the emulator DID execute: {len(fn_exec):,} "
                  "— the map is wrong there, unambiguously")
        else:
            print("          fn bytes: none of them executed in any recording, "
                  "so neither side has evidence")

    if executed is not None and fp:
        # A byte-wise disagreement with the reference has two possible causes:
        # the map invented code, or the reference is wrong. An emulator run
        # settles it — an executed byte is certainly code, so FP that the CPU
        # ran means the *reference* is wrong there, and FP it never ran is the
        # map's own risk. Without this split, "FP went up" reads as a
        # regression when it may be the reference being corrected.
        base = bank.number * 0x8000
        fp_exec = {a for a in fp if executed[base + a - 0x8000] & 1}
        print(f"          fp split by the emulator trace: {len(fp_exec):,} executed "
              f"(the reference is wrong there), {len(fp) - len(fp_exec):,} never "
              f"executed (the map's own risk)")

    biggest = sorted(runs(fn), key=lambda r: -(r[1] - r[0]))[:list_runs]
    if biggest:
        print("          largest unreached reference runs: "
              + ", ".join(f"${s:04X}-{e - 1:04X} ({e - s} B)" for s, e in biggest))
    return len(truth), len(own), len(tp), len(fp), len(fn), len(ref_starts)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--bank", help="only this bank, hex (default: every reference)")
    ap.add_argument("--runs", type=int, default=8, help="how many FN runs to list")
    ap.add_argument("--no-trace", action="store_true",
                    help="score the map built with no emulator input at all")
    ap.add_argument("--cdl", nargs="*", default=[],
                    help="emulator CDL file(s); splits FP into 'the reference is "
                         "wrong' (executed) and 'the map's risk' (not executed)")
    args = ap.parse_args(argv)

    rom = R.read_rom()
    banks = B.build(rom, verbose=False,
                    seeds=[] if args.no_trace else None,
                    use_widths=not args.no_trace)
    wanted = {int(args.bank, 16)} if args.bank else set(REFERENCES)

    executed = None
    if args.cdl:
        import tracecheck as T
        executed = T.load_cdl(args.cdl)

    print("Reference decode: " + ", ".join(
        p for n in sorted(wanted) for p in REFERENCES.get(n, [])))
    totals = [0] * 6
    for number in sorted(wanted):
        paths = REFERENCES.get(number)
        if not paths:
            print(f"bank ${number:02X}: no reference decode; skipped")
            continue
        marks = reference_bytes(paths)
        if not marks:
            print(f"bank ${number:02X}: reference is empty; skipped")
            continue
        for i, value in enumerate(
                score(banks[number], marks, number, args.runs, executed)):
            totals[i] += value
    if totals[0]:
        truth, own, tp, fp, fn, _ref_starts = totals
        print(f"total: truth {truth:,}  map {own:,}  tp {tp:,}  "
              f"fp {fp:,}  fn {fn:,}  "
              f"(fp {fp * 100 // max(1, own)}% of the map's claims, "
              f"fn {fn * 100 // max(1, truth)}% of the reference)")
        print("Read FN with care: the reference decode is a claim, not an "
              "observation. tools/tracecheck.py is the check that has evidence "
              "behind it.")
    return 0


def oracle_decode():
    """Reproduce the *old* bank $00 decode: descent + `--auto-seeds`, no trace.

    `--auto-seeds` seeds from any `20 xx xx` / `4C xx xx` byte pattern. That is
    the heuristic this project rejected, and the trace shows what it claims:
    code bytes no recording ever executed. Returned as a set of addresses so
    the FP/FN split against the trace is reproducible from the repo alone.
    """
    rom = R.read_rom()
    code = set()
    for start, end in ((0x8373, 0x8807), (0x89DB, 0xFFC0)):
        data = R.bank_view(rom, 0)
        region, _dropped = R.build_region(data, 0, start, end, [(start, 16, 16)])
        # auto-seeds: greedy add of every call-shaped target that does not
        # overlap what is already decoded (same rule recomp.py uses)
        hints = R.scan(rom, 0, start, end)
        pending = [(t, 16, 16) for t in sorted(hints) if t not in region.code]
        progress = True
        while progress:
            progress = False
            for cand in list(pending):
                tgt = cand[0]
                if tgt in region.code:
                    pending.remove(cand)
                    continue
                trial = R.Region(data, 0, start, end)
                trial.code, trial._own, trial._root = dict(region.code), dict(region._own), dict(region._root)
                trial.labels = set(region.labels)
                trial._push(tgt, cand[1], cand[2], ("scan", None))
                while trial._queue:
                    a, m, x, src = trial._queue.pop(0)
                    trial._walk(a, m, x, src)
                if trial.overlaps or trial.suspects:
                    pending.remove(cand)
                    continue
                region.code, region._own, region._root = trial.code, trial._own, trial._root
                region.labels |= trial.labels
                pending.remove(cand)
                progress = True
        for a, insn in region.code.items():
            code.update(range(a, a + insn.length))
    return code


if __name__ == "__main__":
    sys.exit(main())
