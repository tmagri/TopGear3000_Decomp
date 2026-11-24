"""Cross-check the DSP-4 call sites observed at runtime against the code map.

Answers two questions:
  1. Which DSP-4 access instructions does the game actually execute?
  2. Are those sites decoded in src/asm/ (covered by the code map), or in the
     dark part of a bank the CDL trace never reached?

The trace records the CPU state at each access. The PC in that state is the
instruction *after* the access, so this tool walks back over NOP padding to find
the access instruction itself ($8F 00 80 30 / $AF 00 80 30 / $8D 00 80), which
is the address a shim or a patch actually cares about.

Usage: python3 tools/dsp4sites.py build/dsp4io/race.txt
"""
import argparse
import re
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).parent.parent
ROM = ROOT / "baserom" / "baserom.sfc"

# LoROM: bank $NN:$8000-$FFFF -> (NN & 0x7F) * 0x8000 + (addr - 0x8000)
def rom_offset(bank, addr):
    return ((bank & 0x7F) * 0x8000) + (addr - 0x8000)


# Access opcodes at the DSP-4 window, long and absolute forms.
ACCESS_PATTERNS = [
    (b"\x8f\x00\x80\x30", "STA.l $308000"),
    (b"\xaf\x00\x80\x30", "LDA.l $308000"),
    (b"\xcf\x00\x80\x30", "CMP.l $308000"),
    (b"\x8d\x00\x80",     "STA $8000"),
    (b"\xad\x00\x80",     "LDA $8000"),
    (b"\x9c\x00\x80",     "STZ $8000"),
]


def find_access_instruction(rom, bank, pc, max_back=12):
    """Walk back from `pc` (already past the access) to the access opcode.

    Returns (site_addr, mnemonic) or (None, None). NOPs ($EA) between the
    access and the recorded PC are skipped, which is the common shape here
    (`STA $308000 : NOP`).
    """
    for back in range(1, max_back + 1):
        addr = pc - back
        if addr < 0x8000:
            break
        o = rom_offset(bank, addr)
        if o < 0 or o >= len(rom):
            continue
        for pat, mnem in ACCESS_PATTERNS:
            if rom[o:o + len(pat)] == pat:
                return addr, mnem
    return None, None


def parse_events(path):
    pat = re.compile(r"^E (\d+) ([WR]) ([0-9A-F]{6}) ([0-9A-F]{2})(?: (.*))?$")
    with open(path) as fh:
        for line in fh:
            m = pat.match(line.rstrip("\n"))
            if not m:
                continue
            frame, di, addr, value, state = m.groups()
            yield int(frame), di, int(addr, 16), int(value, 16), state


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("artifact")
    ap.add_argument("--top", type=int, default=25)
    args = ap.parse_args()

    rom = ROM.read_bytes()
    sites = Counter()
    site_dir = Counter()
    unresolved = Counter()
    total = 0
    state_events = 0

    # DSP-4 command decode. After a read burst, the next 16-bit write is an
    # opcode. Track that boundary rather than "first write of the run", which
    # mislabels multi-write commands.
    expect_opcode = True
    lo_byte = None
    opcodes = Counter()

    for frame, di, addr, value, state in parse_events(args.artifact):
        total += 1
        if state:
            state_events += 1
            f = state.split()
            if len(f) >= 7:
                pb = int(f[4], 16)
                pc = int(f[5], 16)
                site, mnem = find_access_instruction(rom, pb, pc)
                if site is None:
                    unresolved[f"{pb:02X}:{pc:04X}"] += 1
                else:
                    sites[(pb, site, mnem)] += 1
                    site_dir[(pb, site, di)] += 1

        if di == "R":
            expect_opcode = True
        elif di == "W":
            if expect_opcode:
                if addr == 0x308000:
                    lo_byte = value
                elif addr == 0x308001 and lo_byte is not None:
                    opcodes[lo_byte | (value << 8)] += 1
                    expect_opcode = False
                    lo_byte = None

    print(f"artifact: {args.artifact}")
    print(f"events:   {total}  ({state_events} carried CPU state)")
    print()

    total_sites = sum(sites.values())
    print("DSP-4 access instructions executed (PC walked back to the opcode)")
    print(f"  {'site':>10s} {'count':>8s} {'W':>7s} {'R':>7s}  instruction")
    for (pb, site, mnem), n in sites.most_common(args.top):
        w = site_dir[(pb, site, "W")]
        r = site_dir[(pb, site, "R")]
        print(f"  {pb:02X}:{site:04X} {n:8d} {w:7d} {r:7d}  {mnem}")
    print(f"  ({total_sites} attributed)")
    if unresolved:
        print(f"  WARNING: {sum(unresolved.values())} events unresolved:")
        for k, v in unresolved.most_common(5):
            print(f"    {k}  x{v}")
    print()

    if opcodes:
        print("DSP-4 opcodes seen (first 16-bit write after a read burst)")
        print(f"  {'opcode':>8s} {'count':>8s}")
        for word, n in opcodes.most_common(20):
            print(f"  ${word:04X}   {n:8d}")


if __name__ == "__main__":
    main()
