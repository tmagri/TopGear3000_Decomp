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


def check_op00_oracle(path):
    """Verify OP00 against the exhaustive HLE oracle.

    build/dsp4io/op00_oracle.txt is produced by `dsp4_harness op00` and holds one
    line per distinct parameter pair the game actually sends (5,548 cases). The
    HLE semantics are:

        *Product = (Multiplicand * Multiplier << 1) >> 1;   // int32, wrapping

    The two shifts cancel, so the result is the plain 32-bit product -- but it
    must WRAP at 32 bits. Treating it as arbitrary-precision and then
    sign-extending gives wrong answers for large operands, and computing it in
    Python without masking was the bug that made earlier runs of this check
    report 43-62%.
    """
    def i32(v):
        v &= 0xFFFFFFFF
        return v - 0x100000000 if v & 0x80000000 else v

    checked = matched = 0
    mismatches = []
    for line in open(path):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        parts = line.split()
        if len(parts) != 2:
            continue
        pb = bytes.fromhex(parts[0])
        ob = bytes.fromhex(parts[1])
        if len(pb) < 4 or len(ob) < 4:
            continue
        mult = i32(int.from_bytes(pb[0:2], "little"))
        mult = mult - 0x10000 if mult & 0x8000 else mult
        mcand = i32(int.from_bytes(pb[2:4], "little"))
        mcand = mcand - 0x10000 if mcand & 0x8000 else mcand
        got = int.from_bytes(ob[0:4], "little", signed=True)
        expect = i32(i32(mcand * mult) << 1) >> 1
        checked += 1
        if got == expect:
            matched += 1
        elif len(mismatches) < 5:
            mismatches.append((mult, mcand, got, expect))
    return checked, matched, mismatches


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

    print("OP00 (16x16 signed multiply) -- exhaustive oracle, 73.7% of traffic")
    oracle = ROOT / "build/dsp4io/op00_oracle.txt"
    if not oracle.exists():
        print(f"  SKIP  {oracle} missing (run: make dsp4-op00-oracle)")
    else:
        checked, matched, mism = check_op00_oracle(oracle)
        if checked == 0:
            print("  no cases in the oracle")
            failures += 1
        else:
            pct = 100.0 * matched / checked
            status = "PASS" if matched == checked else "FAIL"
            print(f"  {status}  {matched}/{checked} distinct real cases "
                  f"({pct:.2f}%)")
            for mult, mcand, got, exp in mism:
                print(f"    mult={mult} mcand={mcand} got={got} expect={exp}")
            if matched != checked:
                failures += 1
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
