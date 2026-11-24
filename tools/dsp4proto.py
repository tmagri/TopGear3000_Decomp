"""Extract the DSP-4 command protocol table from the Snes9x HLE reference.

The HLE is the oracle, so its byte counts are the authority:
  * `in_count` comes from the `switch (DSP4.command)` block near DSP4_SetByte.
  * `out_count` is the number of bytes each command writes, which has to be
    counted from the DSP4_WRITE_WORD / DSP4_WRITE_16_WORD calls in each case.

Counting out_count from source text is fragile for the multi-word projection
commands (they emit through loop variables), so this reports what it can and
marks the rest "dynamic" -- the decoder then stops consuming at the first read
burst instead of trusting a wrong count.

Run: python3 tools/dsp4proto.py            (prints table)
     python3 tools/dsp4proto.py --json     (machine-readable)
"""
import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).parent.parent
REF = ROOT / "tools" / "dsp4_reference.cpp"


def extract():
    src = REF.read_text()

    # 1. in_count table: `case 0x0000: DSP4.in_count =  4; break;`
    in_counts = {}
    for m in re.finditer(r"case\s+0x([0-9A-Fa-f]{4}):\s*DSP4\.in_count\s*=\s*(\d+)\s*;",
                         src):
        in_counts[int(m.group(1), 16)] = int(m.group(2))

    # 2. Split the decode switch into case bodies so out_count can be counted.
    #    `case 0xNNNN:` appears TWICE per opcode: once in the in_count switch,
    #    once in the decode switch (which follows it). Only the decode switch
    #    has the DSP4_OP calls, so we take the LAST case body for each opcode.
    bodies = {}
    case_re = re.compile(r"case\s+0x([0-9A-Fa-f]{4}):\s*(?=\n|.)", re.S)
    positions = [(int(m.group(1), 16), m.start(), m.end())
                 for m in case_re.finditer(src)]
    for i, (op, _start, end) in enumerate(positions):
        nxt = positions[i + 1][1] if i + 1 < len(positions) else len(src)
        body = src[end:nxt]
        # The in_count cases are one-liners; the decode cases carry the work.
        if re.match(r"\s*DSP4\.in_count\s*=", body):
            continue
        # Last write wins: the decode switch is emitted after the in_count one.
        bodies[op] = body

    out_counts = {}
    for op, body in bodies.items():
        if not body:
            continue
        # Count explicit writes
        w_word = len(re.findall(r"DSP4_WRITE_WORD\s*\(", body))
        w_16 = len(re.findall(r"DSP4_WRITE_16_WORD\s*\(", body))
        # A 16-word write emits 32 bytes; each DSP4_WRITE_WORD emits 2.
        if w_16:
            out_counts[op] = ("dynamic", f"{w_16}x16-word + {w_word}xword")
        elif w_word:
            out_counts[op] = (w_word * 2, f"{w_word} words")
        else:
            # No explicit writes: either zero output or a helper that writes.
            helper = re.search(r"(DSP4_OP[0-9A-Fa-f]+)\s*\(", body)
            if helper:
                out_counts[op] = ("dynamic", f"via {helper.group(1)}()")
            else:
                out_counts[op] = (0, "none")

    return in_counts, out_counts


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--json", action="store_true")
    args = ap.parse_args()

    in_counts, out_counts = extract()
    rows = []
    for op in sorted(in_counts):
        oc, why = out_counts.get(op, (0, "none"))
        rows.append({
            "opcode": op,
            "in_bytes": in_counts[op],
            "params_words": in_counts[op] // 2,
            "out_bytes": oc,
            "out_note": why,
        })

    if args.json:
        json.dump(rows, sys.stdout, indent=2)
        print()
        return 0

    print(f"protocol table from {REF.relative_to(ROOT)}")
    print(f"  {'op':>7s} {'in B':>5s} {'params':>7s}  {'out B':>7s}  note")
    for r in rows:
        print(f"  ${r['opcode']:04X} {r['in_bytes']:5d} {r['params_words']:7d}  "
              f"{str(r['out_bytes']):>7s}  {r['out_note']}")
    print()
    dyn = [r['opcode'] for r in rows if r['out_bytes'] == "dynamic"]
    if dyn:
        print("dynamic out counts (loop-emitted): "
              + ", ".join(f"${o:04X}" for o in dyn))
        print("decoder must stop at the first read burst rather than trust a count")
    return 0


if __name__ == "__main__":
    sys.exit(main())
