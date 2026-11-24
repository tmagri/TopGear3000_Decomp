#!/usr/bin/env python3
"""
wramcheck.py — score the WRAM map against recorded .wram artifacts.

Each build/trace/<name>.wram (written by tools/trace/wram.lua) holds, for one
headless recording: per-byte write counts, read counts, last-write clocks
(Mesen 2 core access counters), the final 128 KB of WRAM, and low-page
($7E:0000-$7E:07FF) snapshots every TG_SNAP frames.

Usage:
  python3 tools/wramcheck.py build/trace/*.wram                 # report
  python3 tools/wramcheck.py build/trace/*.wram --map docs/memory_map/wram_map.md
  python3 tools/wramcheck.py build/trace/*.wram --export data/wram_activity.txt

Verdicts per map entry (see docs/memory_map/wram_map.md):
  ACTIVE   — snapshot value varies across a recording, or written ≥10 times:
             a live variable the game keeps using.
  WRITTEN  — written 1-9 times and constant in snapshots: init-only /
             one-shot use in these recordings.
  SILENT   — zero writes in every recording: either a wrong map address or
             code the recordings never reached (e.g. multitap routines).
  A SILENT entry whose snapshot value changed anyway is flagged: the core
  counter missed a write — e.g. a DMA path the counter does not see.
"""

import argparse
import array
import struct
import sys
import re
from pathlib import Path

W = 131072  # 128 KB WRAM
LOW_PAGE = 2048

HEADER_FMT = "<6s5I"
HEADER_SIZE = 6 + 20  # magic + version, frames, snap_every, snap_count, flags


class WramArtifact:
    def __init__(self, path):
        path = Path(path)
        data = path.read_bytes()
        if data[:2] == b"\x1f\x8b":  # gzip: the committed data/trace_wram/*.wram.gz
            import gzip
            data = gzip.decompress(data)
        if len(data) < HEADER_SIZE + 16 * W:
            raise ValueError(f"{path}: too small ({len(data)} bytes) to be a .wram artifact")
        magic, ver, frames, snap_every, snap_count, flags = struct.unpack_from(HEADER_FMT, data, 0)
        if magic != b"TGWRAM":
            raise ValueError(f"{path}: bad magic {magic!r} — not a .wram artifact")
        if ver != 1:
            raise ValueError(f"{path}: unsupported version {ver}")
        nlen = data[HEADER_SIZE]
        self.name = data[HEADER_SIZE + 1:HEADER_SIZE + 1 + nlen].decode()
        off = HEADER_SIZE + 1 + nlen
        self.path, self.frames = path, frames
        self.snap_every, self.flags = snap_every, flags
        self.write = array.array("I"); self.write.frombytes(data[off:off + 4 * W])
        off += 4 * W
        self.last_write = array.array("Q"); self.last_write.frombytes(data[off:off + 8 * W])
        off += 8 * W
        self.read = array.array("I"); self.read.frombytes(data[off:off + 4 * W])
        off += 4 * W
        self.values = data[off:off + W]
        off += W
        self.snaps = []
        for _ in range(snap_count):
            frame = struct.unpack_from("<I", data, off)[0]
            self.snaps.append((frame, data[off + 4:off + 4 + LOW_PAGE]))
            off += 4 + LOW_PAGE
        if off != len(data):
            raise ValueError(f"{path}: {len(data) - off} trailing bytes — layout mismatch")

    def written(self, offset):
        return self.write[offset]

    def snapshot_values(self, offset):
        return [snap[offset] for _, snap in self.snaps]


# ── map parsing ────────────────────────────────────────────────────
# Rows look like: | `$7E:000C` | 2B | `JOY1_HELD` | ... |
# or with a range: | `$7E:00E8`–`$00FF` | 24B | `MATH_SCRATCH` | ... |
# Compound sizes (2+2B, 3×2B) and strikethrough rows (~~`$7E:0020`~~) are
# accepted too; the size field is the row's total byte span.
ROW_RE = re.compile(r"^\|\s*~{0,2}\s*`\$([0-9A-Fa-f]{2}):([0-9A-Fa-f]{4})`~{0,2}\s*"
                    r"(?:[–—-]+\s*~{0,2}\s*`\$?(?:[0-9A-Fa-f]{2}:)?([0-9A-Fa-f]{4})`~{0,2}\s*)?"
                    r"\|\s*([0-9+×x]+)\s*B\s*\|"
                    r"\s*([^|]+?)\s*\|")


def parse_size(size):
    """'2+2B' -> 4, '3×2B' -> 6, '4×2B' -> 8, '24B' -> 24.
    A trailing 'B' is accepted and stripped. '+' adds parts; '×'/'x'
    multiplies factors within a part (3×2B = three 2-byte words = 6 bytes,
    not 3+2=5)."""
    size = size.strip().rstrip("Bb")
    total = 0
    for part in size.split("+"):
        prod = 1
        for factor in re.split(r"[×x]", part):
            prod *= int(factor)
        total += prod
    return total


def parse_map(path):
    """Yield (start_off, end_off, size, label, line_no) for each variable row."""
    entries = []
    for ln, line in enumerate(Path(path).read_text().splitlines(), 1):
        m = ROW_RE.match(line)
        if not m:
            continue
        bank1, addr1, addr2, size, label = m.groups()
        bank1 = int(bank1, 16)
        off1 = int(addr1, 16)
        if bank1 == 0x7F:
            off1 += 0x10000
        if addr2:
            # `$00FF` in a range means the same bank as the start address
            off2 = int(addr2, 16) + (0x10000 if bank1 == 0x7F else 0)
            if off2 < off1 & 0xFFFF and bank1 == 0x7E:
                off2 |= off1 & 0x10000
            if off2 - off1 + 1 != parse_size(size):
                # the address span wins (it is what gets scored); say so loudly
                print(f"warning: {path}:{ln}: declared size {size}B != address span "
                      f"${off1:06X}-${off2:06X} ({off2 - off1 + 1}B); scoring the span",
                      file=sys.stderr)
        else:
            off2 = off1 + parse_size(size) - 1
        # A row whose verdict field says CORRECTED has a struck-through name
        # and a new one in bold; the export must carry the new name, not the
        # one the measurement disproved.
        # A row marked CORRECTED has had its original name struck through.
        # The name column carries the corrected name, optionally followed by
        # "(was ~~OLD~~)"; only the old name is struck, so drop that
        # parenthetical and keep the real label.
        if "CORRECTED" in line.upper():
            cols = [c.strip() for c in line.split("|")[1:-1]]
            name = cols[2] if len(cols) > 2 else ""
            name = re.sub(r"\(was.*?\)", "", name)
            name = re.sub(r"[`~]", "", name).strip()
            if name:
                label = name
        entries.append((off1, off2, parse_size(size),
                        re.sub(r"[`~]", "", label).strip(), ln))
    return entries


def verdict_for(entry, arts, quiet_threshold=10):
    """ACTIVE  — written ≥ quiet_threshold times in some recording (i.e. the game
                 keeps writing it: a live variable), or snapshot value varies.
       WRITTEN — written at least once but < threshold and constant in snapshots:
                 init-only / one-shot (its label may still be right, but the
                 recording never exercised it).
       SILENT  — zero writes everywhere. Either the map is wrong or no
                 recording reached the code that writes it.
    Returns (verdict, {name: max_write_count}, transitions, lo, hi) where
    transitions = max per-byte count of snapshot-to-snapshot value changes,
    lo/hi = the observed per-byte value range across all snapshots (or, for
    entries above the snapshotted low page, across the final-WRAM dumps)."""
    off1, off2, size, label, ln = entry
    wc = {a.name: max(a.write[off] for off in range(off1, off2 + 1)) for a in arts}
    total = max(wc.values()) if wc else 0
    trans, lo, hi = 0, 0x100, -1
    snap_end = min(off2, LOW_PAGE - 1)
    if off1 <= snap_end:  # at least one byte covered by 30-frame snapshots
        for a in arts:
            for off in range(off1, snap_end + 1):
                vals = a.snapshot_values(off)
                if not vals:
                    continue
                lo, hi = min(lo, min(vals)), max(hi, max(vals))
                t = sum(1 for i in range(1, len(vals)) if vals[i] != vals[i - 1])
                trans = max(trans, t)
    if hi < 0:  # no snapshot coverage: fall back to each recording's final WRAM
        for a in arts:
            for off in range(off1, off2 + 1):
                lo, hi = min(lo, a.values[off]), max(hi, a.values[off])
    varies = trans > 0
    if total == 0:
        # zero counted writes but the value moved: a DMA path the counter misses
        return ("SILENT", wc, trans, lo, hi)
    if varies or total >= quiet_threshold:
        return ("ACTIVE", wc, trans, lo, hi)
    return ("WRITTEN", wc, trans, lo, hi)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("artifacts", nargs="+", help="build/trace/*.wram files")
    ap.add_argument("--map", help="wram_map.md to score entry by entry")
    ap.add_argument("--export", metavar="FILE", help="write the per-map-entry table to this file")
    ap.add_argument("--regions", action="store_true", help="print the per-region activity report")
    ap.add_argument("--timeline", metavar="OFFSET", help="print a variable's value at every snapshot, hex offset")
    args = ap.parse_args()

    arts = [WramArtifact(p) for p in args.artifacts]
    names = [a.name for a in arts]
    print(f"artifacts: {', '.join(names)}")
    for a in arts:
        nz = sum(1 for v in a.write if v)
        print(f"  {a.name:12s} frames={a.frames:6d} snaps={len(a.snaps):4d} "
              f"nonzero-write bytes={nz}/{W}")

    if args.timeline:
        off = int(args.timeline, 16)
        for a in arts:
            print(f"\n{a.name} — $7E:{off:04X} at each snapshot:")
            prev = None
            for f, snap in a.snaps:
                v = snap[off]
                if v != prev:
                    print(f"  frame {f:6d}: 0x{v:02X}")
                prev = v

    regions = [("DP $0000-$00FF", 0x0000, 0x00FF), ("stack $0100-$01FF", 0x0100, 0x01FF),
               ("OAM $0200-$03FF", 0x0200, 0x03FF), ("$0400-$07FF", 0x0400, 0x07FF),
               ("$0800-$1FFF", 0x0800, 0x1FFF), ("HDMA $2000-$3FFF", 0x2000, 0x3FFF),
               ("BG $4000-$7FFF", 0x4000, 0x7FFF),
               # `$7E:8000-$7E:FFFF` is WRAM bank 1's high half — a distinct
               # 32 KB from bank `$7F`'s $0000-$FFFF halves; both are listed
               # because the map is addressed per CPU bank.
               ("$7E:8000-$7E:FFFF", 0x08000, 0x0FFFF),
               ("$7F:0000-$7F:FFFF", 0x10000, 0x1FFFF)]
    region_rows = []  # (region, union_count, in_every_count, total, peak writes/byte)
    for nm, a, b in regions:
        mx = nz = inter = 0
        for off in range(a, b + 1):
            ws = [art.write[off] for art in arts]
            if any(ws):
                nz += 1
                mx = max(mx, max(ws))
            if all(ws):
                inter += 1
        region_rows.append((nm, nz, inter, b - a + 1, mx))

    if args.regions or not args.map:
        print("\nper-region write activity:")
        print("  union = written in at least one recording; in-every = written in ALL recordings")
        print(f"  {'region':22s} {'union':>14s} {'in-every':>14s} {'max writes/byte':>16s}")
        for nm, nz, inter, tot, mx in region_rows:
            print(f"  {nm:22s} {nz:8d}/{tot:<5d} {inter:8d}/{tot:<5d} {mx:16d}")

    if args.map:
        entries = parse_map(args.map)
        print(f"\nmap entries: {len(entries)} (from {args.map})")
        rows = []
        counts = {"ACTIVE": 0, "WRITTEN": 0, "SILENT": 0}
        print(f"  {'verdict':8s} {'addr':<18s} {'label':20s} {'chg':>5s} {'range':9s} {'max wc (per recording)'}")
        for e in entries:
            v, wc, chg, lo, hi = verdict_for(e, arts)
            flag = "  <-- ZERO writes but snapshot value changed (DMA?)" if (v == "SILENT" and chg) else ""
            counts[v] += 1
            per = ", ".join(f"{n}={wc[n]}" for n in names)
            addr = f"${e[0]:06X}"
            if e[1] != e[0]:
                addr += f"-${e[1]:06X}"
            rng = f"{lo:02X}-{hi:02X}" if hi >= 0 else "?"
            row = (v, addr, e[3], chg, rng, per + flag)
            rows.append(row)
            print(f"  {v:8s} {addr:<18s} {e[3]:20s} {chg:5d} {rng:9s} {per}{flag}")
        print(f"\ntotals: {counts['ACTIVE']} ACTIVE, {counts['WRITTEN']} (constant), "
              f"{counts['SILENT']} SILENT")

        if args.export:
            out = Path(args.export)
            lines = ["# WRAM activity — measured from .wram artifacts (tools/wramcheck.py)",
                     f"# artifacts: {', '.join(names)}",
                     "# verdict per wram_map.md entry: ACTIVE = written and value changes across",
                     "# snapshots (or written >=10x); WRITTEN = written but constant; SILENT = never written.",
                     "# chg = snapshot-to-snapshot value changes; range = per-byte value range;",
                     "# max wc = peak per-byte write count per recording."]
            lines.append(f"{'verdict':8s} {'address':<18s} {'label':22s} {'chg':>5s} {'range':9s} max write counts")
            for v, addr, label, chg, rng, per in rows:
                lines.append(f"{v:8s} {addr:<18s} {label:22s} {chg:5d} {rng:9s} {per}")
            lines.append("")
            lines.append("# per-region write activity (bytes with writeCount > 0):")
            lines.append("# union = written in at least one recording; in-every = written in ALL recordings.")
            lines.append(f"{'region':22s} {'union':>12s} {'in-every':>12s} {'peak writes/byte':>16s}")
            for nm, nz, inter, tot, mx in region_rows:
                lines.append(f"{nm:22s} {nz:6d}/{tot:<5d} {inter:6d}/{tot:<5d} {mx:16d}")
            out.write_text("\n".join(lines) + "\n")
            print(f"exported {len(rows)} rows + {len(region_rows)} regions to {out}")


if __name__ == "__main__":
    sys.exit(main())
