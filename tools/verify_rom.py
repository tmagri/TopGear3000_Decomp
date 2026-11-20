#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — ROM Verifier
Checks SHA-1 and SNES internal checksum of baserom/baserom.sfc
"""

import sys, hashlib, struct, os
from pathlib import Path

ROM_PATH = Path(__file__).parent.parent / "baserom" / "baserom.sfc"
EXPECTED_SHA1 = "058aadf1ee719cb9e0c7333e665797f990a6381d"
EXPECTED_MD5  = "23eaa07e3f3315fa43f4b4d94ec97a7b"
EXPECTED_SIZE = 1048576  # 1MB

def verify_rom(path: Path) -> bool:
    if not path.exists():
        print(f"❌ ROM not found: {path}")
        print("   Place Top Gear 3000 (USA).sfc at baserom/baserom.sfc")
        return False

    data = path.read_bytes()
    size = len(data)

    # Strip 512-byte copier header if present
    if size % 1024 == 512:
        print("⚠️  Copier header detected — stripping 512 bytes")
        data = data[512:]
        size = len(data)

    ok = True

    # Size check
    if size != EXPECTED_SIZE:
        print(f"❌ Size mismatch: expected {EXPECTED_SIZE}, got {size}")
        ok = False
    else:
        print(f"✅ Size: {size} bytes ({size//1024}KB)")

    # SHA-1
    sha1 = hashlib.sha1(data).hexdigest()
    if sha1 == EXPECTED_SHA1:
        print(f"✅ SHA-1: {sha1}")
    else:
        print(f"❌ SHA-1 mismatch:\n   Expected: {EXPECTED_SHA1}\n   Got:      {sha1}")
        ok = False

    # MD5
    md5 = hashlib.md5(data).hexdigest()
    if md5 == EXPECTED_MD5:
        print(f"✅ MD5:  {md5}")
    else:
        print(f"❌ MD5 mismatch:\n   Expected: {EXPECTED_MD5}\n   Got:      {md5}")
        ok = False

    # SNES header check (LoROM at $7FC0)
    base = 0x7FC0
    title = bytes(data[base:base+21]).decode("ascii", errors="replace").strip()
    chk      = struct.unpack_from("<H", data, base+30)[0]
    chk_comp = struct.unpack_from("<H", data, base+28)[0]
    chk_valid = (chk ^ chk_comp) == 0xFFFF
    map_mode  = data[base+21]
    rom_type  = data[base+22]

    print(f"\n--- SNES Header ---")
    print(f"  Title:      '{title}'")
    print(f"  Map Mode:   0x{map_mode:02X}  ({'LoROM FastROM' if map_mode == 0x30 else 'unknown'})")
    print(f"  ROM Type:   0x{rom_type:02X}  ({'ROM + DSP' if rom_type == 0x03 else 'unknown'})")
    print(f"  Checksum:   0x{chk:04X}  (complement 0x{chk_comp:04X}) → {'✅ valid' if chk_valid else '❌ invalid'}")

    if not chk_valid:
        ok = False

    return ok


if __name__ == "__main__":
    path = Path(sys.argv[1]) if len(sys.argv) > 1 else ROM_PATH
    success = verify_rom(path)
    sys.exit(0 if success else 1)
