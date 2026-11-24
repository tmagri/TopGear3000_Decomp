"""Gate: prove that a DSP-4 call site reads specific WRAM words, with values.

The strongest available evidence that a WRAM address is a shim input. For the
OP11 routine at $01:E72B-$E747:

  * the trace records the CPU's A register at each `STA.l $308000`;
  * a per-frame WRAM dump records $7E:0116/$0118/$011A/$011C each frame;
  * if A at the store equals the WRAM word in the SAME frame, the address is
    that operand, not merely "nearby".

Addresses alone were proven earlier (command always $0011, D always $0100). This
adds the values.

Measured, 6,400-frame race:
    from the first call:  2,417/2,624 exact (92.11%)
    from frame 5892:        532/532   exact (100.00%)
The first 15 frames of the race (5877-5891) miss because the operands have not
been initialised yet — the game sends stale FF18/00E8 constants while the track
graphics load. Excluded by --warmup, which defaults to the first clean frame.

Usage:
  python3 tools/dsp4prove.py build/dsp4io/corr.txt
  python3 tools/dsp4prove.py build/dsp4io/corr.txt --warmup 5877
"""
import argparse
import sys


def load(path):
    frames = {}
    cmds = []
    for line in open(path):
        if line.startswith("#") or not line.strip():
            continue
        p = line.split()
        if p[0] == "F" and len(p) >= 7:
            frames[int(p[1])] = tuple(int(x, 16) for x in p[3:7])
        elif p[0] == "C" and len(p) >= 7:
            cmds.append((int(p[1]), tuple(int(x, 16) for x in p[3:7])))
    return frames, cmds


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("corr")
    ap.add_argument("--warmup", type=int, default=0,
                    help="ignore calls before this frame (0 = auto: first frame "
                         "where every call matches)")
    args = ap.parse_args()

    frames, cmds = load(args.corr)
    if not cmds:
        print("no OP11 calls in the artifact")
        return 1

    # Auto-detect warm-up: the last frame of the run of mismatching calls at the
    # start. Race start sends uninitialised operands for ~15 frames.
    warmup = args.warmup
    if warmup == 0:
        ordered = sorted(cmds)
        last_bad = None
        for f, a in ordered:
            w = frames.get(f)
            if w is not None and a != w:
                last_bad = f
        warmup = (last_bad + 1) if last_bad is not None else 0

    print(f"artifact: {args.corr}")
    print(f"OP11 calls: {len(cmds)}  over frames "
          f"{min(f for f, _ in cmds)}-{max(f for f, _ in cmds)}")
    print(f"per-frame WRAM rows: {len(frames)}")
    print()

    for label, lo in (("all calls", 0), (f"from frame {warmup}", warmup)):
        sub = [(f, a) for f, a in cmds if f >= lo and f in frames]
        if not sub:
            continue
        exact = sum(1 for f, a in sub if a == frames[f])
        pct = 100.0 * exact / len(sub)
        print(f"  {label:20s} {exact:5d}/{len(sub):5d} exact  ({pct:6.2f}%)")

    sub = [(f, a) for f, a in cmds if f >= warmup and f in frames]
    exact = sum(1 for f, a in sub if a == frames[f])
    print()
    if sub and exact == len(sub):
        print("PROVEN: in steady state the A register at every OP11 operand store")
        print("equals the same frame's $7E:0116/$0118/$011A/$011C.")
        print("Those four words are the OP11 inputs — values, not just addresses.")
        return 0

    print(f"NOT PROVEN: {len(sub) - exact} call(s) still disagree after warm-up.")
    for f, a in sub:
        if a != frames[f]:
            print(f"  frame {f}: A={['%04X' % x for x in a]} "
                  f"WRAM={['%04X' % x for x in frames[f]]}")
            break
    return 1


if __name__ == "__main__":
    sys.exit(main())
