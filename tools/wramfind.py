"""Find candidate WRAM variables for a behaviour by correlating with it.

Phase 2 tasks 2-4 need gear, rpm, armour, nitro, lap, checkpoint, rank and the
render buffers. None are mapped. Rather than guess addresses, this correlates
every low-page WRAM word against a known-behaviour proxy measured from the same
recording:

  --proxy inc     a word that only ever increases (elapsed race progress)
  --proxy mono    a word that is monotonic non-decreasing
  --proxy band:N  a word whose distinct value count is <= N (small state enum)

Usage:
  python3 tools/wramfind.py data/trace_wram/race.wram.gz --proxy band:16
  python3 tools/wramfind.py data/trace_wram/race.wram.gz --proxy inc --window 6000:14000
"""
import argparse
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from wramcheck import WramArtifact  # noqa: E402


def words(art, off, frames=None):
    out = []
    for f, snap in art.snaps:
        if frames and not (frames[0] <= f <= frames[1]):
            continue
        out.append((f, snap[off] | (snap[off + 1] << 8)))
    return out


def classify(series):
    vals = [v for _, v in series]
    if len(vals) < 4:
        return None
    changes = sum(1 for i in range(1, len(vals)) if vals[i] != vals[i - 1])
    distinct = len(set(vals))
    # monotonic non-decreasing, ignoring a single wrap
    inc = all(vals[i] >= vals[i - 1] for i in range(1, len(vals)))
    strictly = all(vals[i] > vals[i - 1] for i in range(1, len(vals)))
    return {"changes": changes, "distinct": distinct,
            "monotonic": inc, "strictly": strictly, "n": len(vals)}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("artifact")
    ap.add_argument("--proxy", required=True,
                    help="inc | mono | band:N | counter")
    ap.add_argument("--window", default=None, help="frame range lo:hi")
    ap.add_argument("--top", type=int, default=20)
    args = ap.parse_args()

    frames = None
    if args.window:
        lo, hi = args.window.split(":")
        frames = (int(lo), int(hi))

    art = WramArtifact(args.artifact)
    print(f"artifact: {art.name}  frames={art.frames}")

    kind, _, arg = args.proxy.partition(":")
    hits = []
    for off in range(0, 0x800 - 1, 2):
        series = words(art, off, frames)
        c = classify(series)
        if not c:
            continue
        if kind == "inc" and c["strictly"]:
            hits.append((off, c, series[:3], series[-3:]))
        elif kind == "mono" and c["monotonic"]:
            hits.append((off, c, series[:3], series[-3:]))
        elif kind == "band":
            if c["distinct"] <= int(arg) and c["changes"] > 0:
                hits.append((off, c, series[:3], series[-3:]))
        elif kind == "counter":
            if c["monotonic"] and c["changes"] > c["n"] * 0.8:
                hits.append((off, c, series[:3], series[-3:]))

    print(f"proxy={args.proxy}  candidates={len(hits)}")
    print(f"  {'addr':>10s} {'chg':>6s} {'dist':>5s} {'first':>16s} {'last':>16s}")
    for off, c, first, last in hits[:args.top]:
        fs = " ".join(f"{v:04X}" for _, v in first)
        ls = " ".join(f"{v:04X}" for _, v in last)
        print(f"  $7E:{off:04X} {c['changes']:6d} {c['distinct']:5d} {fs:>16s} {ls:>16s}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
