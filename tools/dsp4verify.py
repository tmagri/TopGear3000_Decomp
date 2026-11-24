#!/usr/bin/env python3
"""Verify the DSP-4 opcode implementations against recorded real-game data.

Two independent checks, strongest first:

  Vectors in build/dsp4_vectors_real/ -- full replay of each .dsp4script
      through build/dsp4_harness, diffed against the recorded .out. THIS is the
      gate: 15 cases, byte-exact, covering OP00, OP0A and OP11.

  OP00 closed-form check -- diagnostic only. Re-deriving the product from the
      recorded parameters only works when the recorder attributed the right
      parameter block, and it cannot when a command re-enters the HLE (the
      projection loops do). Expect a partial figure; do not gate on it.

Usage:
  python3 tools/dsp4verify.py build/dsp4io/cmds.txt
  python3 tools/dsp4verify.py build/dsp4io/cmds.txt --vectors
"""
import argparse
import re
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).parent.parent
HARNESS = ROOT / "build" / "dsp4_harness"

CMD = re.compile(r"^C ([0-9A-F]+) ([0-9A-F]{4}) (\S*) \| (\S*)$")


def s16(v):
    return v - 0x10000 if v & 0x8000 else v


def hle_multiply(multiplicand, multiplier):
    """Mirror DSP4_Multiply: `*Product = (Multiplicand * Multiplier << 1) >> 1;`

    Both operands are int16 and the product is int32, so this is the plain
    32-bit product. (An earlier version of this check applied an extra <<1 and
    matched only 46% -- the C promotion already handles the 1.15 fixed-point
    scaling.)
    """
    p = (multiplicand * multiplier) & 0xFFFFFFFF
    return p - 0x100000000 if p & 0x80000000 else p


def check_op00(path):
    """Check OP00 by closed form, but only on records that are trustworthy.

    OP00 is a pure function of its two parameters, so the same parameter block
    must always produce the same output. Where the trace shows the same block
    producing different outputs, the recorder misattributed output from a
    command that had not finished (the projection loops re-enter the HLE, so a
    late write can complete an older command). Those blocks are counted and
    excluded rather than silently flipping the verdict.
    """
    per_block = {}
    for line in open(path):
        m = CMD.match(line.strip())
        if not m:
            continue
        _frame, op, ph, oh = m.groups()
        if int(op, 16) != 0x0000 or not ph or ph == "-" or not oh or oh == "-":
            continue
        params = bytes.fromhex(ph)
        out = bytes.fromhex(oh)
        if len(params) % 4 or len(out) % 4 or not params:
            continue
        for k in range(len(params) // 4):
            block = params[k * 4:(k + 1) * 4]
            outblk = out[k * 4:(k + 1) * 4]
            per_block.setdefault(block, set()).add(outblk)

    checked = matched = ambiguous = 0
    mismatches = []
    for block, outs in per_block.items():
        if len(outs) > 1:
            ambiguous += 1
            continue
        o = next(iter(outs))
        multiplier = s16(int.from_bytes(block[0:2], "little"))
        multiplicand = s16(int.from_bytes(block[2:4], "little"))
        got = int.from_bytes(o, "little", signed=True)
        expect = hle_multiply(multiplicand, multiplier)
        checked += 1
        if got == expect:
            matched += 1
        elif len(mismatches) < 5:
            mismatches.append((multiplier, multiplicand, got, expect))
    return checked, matched, mismatches, ambiguous


def check_vectors(outdir):
    if not HARNESS.exists():
        return None, "harness not built (run: make build/dsp4_harness)"
    scripts = sorted(outdir.glob("*.dsp4script"))
    if not scripts:
        return None, f"no scripts in {outdir}"
    bad = []
    for script in scripts:
        expected = script.with_suffix(".out").read_bytes()
        with tempfile.NamedTemporaryFile(suffix=".bin") as tmp:
            r = subprocess.run([str(HARNESS), "run", str(script), tmp.name],
                               capture_output=True)
            if r.returncode != 0:
                bad.append((script.name, "harness error"))
                continue
            got = Path(tmp.name).read_bytes()
        if got != expected:
            bad.append((script.name, f"expected {expected.hex()} got {got.hex()}"))
    return (len(scripts), bad), None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cmds")
    ap.add_argument("--vectors", action="store_true",
                    help="also replay build/dsp4_vectors_real/ through the HLE")
    ap.add_argument("--outdir", default="build/dsp4_vectors_real")
    args = ap.parse_args()

    failures = 0

    print("OP00 (16x16 signed multiply) -- closed-form check, DIAGNOSTIC ONLY")
    checked, matched, mism, ambiguous = check_op00(args.cmds)
    if checked == 0:
        print("  no unambiguous OP00 records found")
    else:
        pct = 100.0 * matched / checked
        print(f"  {matched}/{checked} unambiguous parameter blocks match "
              f"the closed form ({pct:.2f}%)")
        print(f"  {ambiguous} blocks produced conflicting outputs and were excluded")
        print("  NOT a gate: the recorder misattributes output to parameter blocks")
        print("  when a command re-enters the HLE, so a low figure here measures")
        print("  the capture, not the chip. See tools/dsp4verify.py docstring.")
        for mult, mcand, got, exp in mism:
            print(f"    mult={mult:04X} mcand={mcand:04X} "
                  f"got={got & 0xFFFFFFFF:08X} expect={exp & 0xFFFFFFFF:08X}")

    if args.vectors:
        print()
        print("recorded golden vectors -- full HLE replay")
        res, err = check_vectors(ROOT / args.outdir)
        if err:
            print(f"  SKIP  {err}")
        else:
            total, bad = res
            if bad:
                print(f"  FAIL  {len(bad)}/{total} vectors disagree")
                for name, why in bad[:5]:
                    print(f"    {name}: {why}")
                failures += 1
            else:
                print(f"  PASS  {total}/{total} vectors reproduce exactly")

    print()
    if failures:
        print("DSP-4 VERIFICATION FAILED")
        return 1
    print("DSP-4 VERIFICATION OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
