#!/usr/bin/env python3
"""Build real DSP-4 golden vectors from a recorded I/O trace.

build/dsp4_vectors/ holds *synthetic* vectors for 7 of the 15 opcodes: hand-built
parameter blocks that exercise one case each. This turns the measured game stream
into vectors instead, so the Phase-1 shim is verified against what Top Gear 3000
actually sends — including the arithmetic that only appears mid-race.

Pipeline:
  build/dsp4io/<mode>.txt      raw I/O trace      (tools/trace/dsp4io.lua)
  build/dsp4io/cmds.txt        one line per command (dsp4_harness trace)
    C <frame> <opcode> <params-hex> | <output-hex>
  build/dsp4_vectors_real/     one .dsp4script + .out pair per case

Each emitted .out is produced by the Snes9x HLE (tools/dsp4_reference.cpp), so
replaying a .dsp4script through the harness and diffing .out is a self-check of
the whole pipeline.

Usage:
  python3 tools/dsp4vectors.py build/dsp4io/cmds.txt --outdir build/dsp4_vectors_real
  python3 tools/dsp4vectors.py build/dsp4io/cmds.txt --verify
"""
import argparse
import sys
from collections import Counter, defaultdict
from pathlib import Path

ROOT = Path(__file__).parent.parent
HARNESS = ROOT / "build" / "dsp4_harness"

# Opcodes whose result depends only on their own parameter block, so one
# recorded block is a complete, replayable test case.
#   OP00 multiply, OP0A polygon, OP11 mapping  -> pure functions of params
#   OP01/OP07/OP08 (projection loops)          -> multi-stage: the HLE streams
#        through DSP4.Logic across several SetByte calls, so a single block does
#        not determine the full result
#   OP0B set OAM, OP09 sprite                  -> write to OAM rows / return no
#        output; their result depends on accumulated OAM_Row state
STATELESS = {0x0000, 0x000A, 0x0011}

# Parameter byte counts from the HLE (tools/dsp4proto.py). Only used to split
# blocks where the opcode was not re-sent; the authoritative count is whatever
# the HLE consumed, recorded in the trace.
OP_IN_BYTES = {0x0000: 4, 0x0001: 44, 0x0007: 34, 0x0008: 90,
               0x0009: 14, 0x000A: 6, 0x000B: 6, 0x0011: 8}

OPNAMES = {
    0x0000: "op00_multiply",
    0x0001: "op01_track_projection",
    0x0003: "op03_sp_selection",
    0x0005: "op05_clear_oam",
    0x0006: "op06_transfer_oam",
    0x0007: "op07_turnoff_projection",
    0x0008: "op08_solid_polygon",
    0x0009: "op09_sprite_projection",
    0x000A: "op0a_multi_polygon",
    0x000B: "op0b_set_oam",
    0x000D: "op0d_mp_track_projection",
    0x000E: "op0e_mp_selection",
    0x000F: "op0f_projection_lighting",
    0x0010: "op10_turnoff_lighting",
    0x0011: "op11_horizontal_mapping",
}


def parse_cmds(path):
    """Yield (frame, opcode, params:bytes, out:bytes)."""
    for line in open(path):
        line = line.strip()
        if not line.startswith("C "):
            continue
        head, _, tail = line.partition("|")
        parts = head.split()
        if len(parts) < 3:
            continue
        frame = int(parts[1], 16)
        opcode = int(parts[2], 16)
        ph = parts[3] if len(parts) > 3 and parts[3] != "-" else ""
        oh = tail.strip()
        params = bytes.fromhex(ph) if ph else b""
        out = bytes.fromhex(oh) if oh and oh != "-" else b""
        yield frame, opcode, params, out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cmds")
    ap.add_argument("--outdir", default="build/dsp4_vectors_real")
    ap.add_argument("--per-opcode", type=int, default=3,
                    help="distinct cases to emit per opcode")
    ap.add_argument("--verify", action="store_true",
                    help="replay each emitted script through the HLE and diff")
    args = ap.parse_args()

    counts = Counter()
    with_output = Counter()
    # Deduplicate by parameter block: identical inputs are one test case.
    seen = defaultdict(dict)          # opcode -> {params: out}
    for _frame, opcode, params, out in parse_cmds(args.cmds):
        counts[opcode] += 1
        if out:
            with_output[opcode] += 1
        # When a command re-executes without the CPU re-sending its opcode, the
        # recorder sees the second command's parameters appended to the first
        # block. Split them so every stored case is one complete command.
        in_words = OP_IN_BYTES.get(opcode)
        if in_words and len(params) > in_words and len(params) % in_words == 0:
            n = len(params) // in_words
            if len(out) % n == 0:
                per_out = len(out) // n
                for k in range(n):
                    p = params[k * in_words:(k + 1) * in_words]
                    o = out[k * per_out:(k + 1) * per_out]
                    if p not in seen[opcode]:
                        seen[opcode][p] = o
                continue
        if params not in seen[opcode]:
            seen[opcode][params] = out

    total_cmds = sum(counts.values())
    print(f"commands: {total_cmds}")
    print(f"distinct param blocks: {sum(len(v) for v in seen.values())}")
    print()
    print(f"  {'op':>7s} {'name':28s} {'cmds':>7s} {'distinct':>9s} {'with-out':>9s}  vectorisable")
    for op in sorted(counts):
        name = OPNAMES.get(op, "unknown")
        # A command is vectorisable when it produces its own output and does can
        # be replayed from a single parameter block. OP0B writes to OAM rather
        # than the output queue; the projection loops stream across several
        # calls, so one block does not determine the result.
        vec = "yes" if with_output[op] else "no (no output)"
        print(f"  ${op:04X} {name:28s} {counts[op]:7d} {len(seen[op]):9d} "
              f"{with_output[op]:9d}  {vec}")
    print()

    outdir = ROOT / args.outdir
    outdir.mkdir(parents=True, exist_ok=True)

    emitted = []
    skipped = []
    for op in sorted(seen):
        name = OPNAMES.get(op, f"op{op:04x}")
        if not with_output[op]:
            skipped.append((op, name + " (no output)"))
            continue
        if op not in STATELESS:
            skipped.append((op, name + " (stateful/multi-stage)"))
            continue
        # Prefer blocks with output: they exercise the result path.
        blocks = [(p, o) for p, o in seen[op].items() if o]
        if not blocks:
            blocks = list(seen[op].items())
        blocks.sort(key=lambda po: (len(po[1]) == 0, po[0]))
        for i, (params, out) in enumerate(blocks[:args.per_opcode]):
            tag = f"{name}_{i}"
            script = outdir / f"{tag}.dsp4script"
            result = outdir / f"{tag}.out"
            # opcode bytes first, then params, then drain the output queue
            full = op.to_bytes(2, "little") + params
            script.write_text("W " + " ".join(f"{b:02X}" for b in full) + "\nR -1\n")
            result.write_bytes(out)
            emitted.append((tag, op, params, out))

    print(f"wrote {len(emitted)} cases to {args.outdir}")
    if skipped:
        print("skipped (produce no output queue bytes): "
              + ", ".join(f"${o:04X} {n}" for o, n in skipped))

    if args.verify:
        print("\nverifying each script through the HLE...")
        import subprocess
        import tempfile
        bad = 0
        for tag, op, params, out in emitted:
            script = outdir / f"{tag}.dsp4script"
            with tempfile.NamedTemporaryFile(suffix=".bin") as tmp:
                r = subprocess.run([str(HARNESS), "run", str(script), tmp.name],
                                   capture_output=True)
                if r.returncode != 0:
                    print(f"  FAIL {tag}: harness error")
                    bad += 1
                    continue
                got = Path(tmp.name).read_bytes()
            if got == out:
                continue
            print(f"  FAIL {tag}: expected {out.hex()} got {got.hex()}")
            bad += 1
        if bad:
            print(f"{bad} case(s) disagree with the HLE")
            return 1
        print(f"all {len(emitted)} cases reproduce exactly through the HLE")

    return 0


if __name__ == "__main__":
    sys.exit(main())
