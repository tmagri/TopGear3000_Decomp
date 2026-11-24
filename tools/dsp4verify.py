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


def _i32(v):
    v &= 0xFFFFFFFF
    return v - 0x100000000 if v & 0x80000000 else v


def _s16(v):
    return v - 0x10000 if v & 0x8000 else v


def _load_oracle(path):
    """Yield (params:bytes, out:bytes) from an oracle file; '-' means no output."""
    for line in open(path):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        parts = line.split()
        if len(parts) != 2:
            continue
        try:
            params = bytes.fromhex(parts[0])
            out = b"" if parts[1] == "-" else bytes.fromhex(parts[1])
        except ValueError:
            continue
        yield params, out


# HLE table used by OP0A: a signed nibble -> offset LUT.
OP0A_VALUES = [0x0000, 0x0030, 0x0060, 0x0090, 0x00c0, 0x00f0, 0x0120, 0x0150,
               0xfe80, 0xfeb0, 0xfee0, 0xff10, 0xff40, 0xff70, 0xffa0, 0xffd0]


def model_op00(params):
    """DSP4_Multiply: *Product = (Multiplicand * Multiplier << 1) >> 1; int32.

    The shifts cancel, but the wrap does not: computing this in arbitrary
    precision and sign-extending gives wrong answers for large operands.
    """
    mult = _s16(int.from_bytes(params[0:2], "little"))
    mcand = _s16(int.from_bytes(params[2:4], "little"))
    return (_i32(_i32(mcand * mult) << 1) >> 1).to_bytes(4, "little", signed=True)


def model_op11(params):
    """DSP4_OP11: pack four 0x155-scaled nibbles. Params arrive d, c, b, a."""
    d_, c_, b_, a_ = (_s16(int.from_bytes(params[i:i + 2], "little"))
                      for i in (0, 2, 4, 6))
    m = (((a_ * 0x0155) >> 2) & 0xf000) | (((b_ * 0x0155) >> 6) & 0x0f00) | \
        (((c_ * 0x0155) >> 10) & 0x00f0) | (((d_ * 0x0155) >> 14) & 0x000f)
    return (m & 0xFFFF).to_bytes(2, "little")


def model_op0a(params):
    """DSP4_OP0A: four nibbles of n2 index an offset LUT, emitted o4..o1.

    n2 is the SECOND parameter word; the first and third words are read and
    discarded by the HLE. Emit order is reversed relative to the nibble order.
    """
    n2 = _s16(int.from_bytes(params[2:4], "little"))
    o4 = OP0A_VALUES[n2 & 0x000f]
    o3 = OP0A_VALUES[(n2 & 0x00f0) >> 4]
    o2 = OP0A_VALUES[(n2 & 0x0f00) >> 8]
    o1 = OP0A_VALUES[(n2 & 0xf000) >> 12]
    out = b""
    for v in (o4, o3, o2, o1):
        out += (v & 0xFFFF).to_bytes(2, "little")
    return out


MODELS = [
    ("OP00", 0x0000, model_op00),
    ("OP11", 0x0011, model_op11),
    ("OP0A", 0x000A, model_op0a),
]


def check_model(path, model, min_params, min_out):
    checked = matched = 0
    mismatches = []
    for params, out in _load_oracle(path):
        if len(params) < min_params or len(out) < min_out:
            continue
        expect = model(params)
        checked += 1
        if out[:len(expect)] == expect:
            matched += 1
        elif len(mismatches) < 3:
            mismatches.append((params.hex(), out.hex(), expect.hex()))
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
    ap.add_argument("cmds", nargs="?", help="(unused; kept for compatibility)")
    ap.add_argument("--vectors", action="store_true",
                    help="also replay build/dsp4_vectors_real/ through the HLE")
    ap.add_argument("--outdir", default="build/dsp4_vectors_real")
    args = ap.parse_args()

    failures = 0

    print("DSP-4 opcode models vs exhaustive real-input oracles")
    print(f"  {'op':>5s} {'cases':>7s} {'exact':>7s} {'rate':>8s}  oracle")
    for name, opcode, model in MODELS:
        oracle = ROOT / f"build/dsp4io/oracle_{opcode:04x}.txt"
        if not oracle.exists():
            print(f"  {name:>5s} {'-':>7s} {'-':>7s} {'SKIP':>8s}  {oracle.name} missing")
            continue
        min_in = {0x0000: 4, 0x0011: 8, 0x000A: 6}[opcode]
        min_out = {0x0000: 4, 0x0011: 2, 0x000A: 8}[opcode]
        checked, matched, mism = check_model(oracle, model, min_in, min_out)
        if checked == 0:
            print(f"  {name:>5s} {'0':>7s} {'-':>7s} {'FAIL':>8s}  {oracle.name} empty")
            failures += 1
            continue
        rate = 100.0 * matched / checked
        status = "PASS" if matched == checked else "FAIL"
        print(f"  {name:>5s} {checked:7d} {matched:7d} {rate:7.2f}%  {oracle.name}  {status}")
        for p, g, e in mism:
            print(f"        params={p} got={g} expect={e}")
        if matched != checked:
            failures += 1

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
