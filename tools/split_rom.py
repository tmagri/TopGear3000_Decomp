#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — ROM Splitter
Extracts baserom/baserom.sfc into individual 32KB bank slices:
  baserom/banks/bank00.bin ... bank1F.bin
"""

import sys, os
from pathlib import Path

ROM_PATH   = Path(__file__).parent.parent / "baserom" / "baserom.sfc"
BANKS_DIR  = Path(__file__).parent.parent / "baserom" / "banks"
BANK_SIZE  = 0x8000  # 32KB per LoROM bank
TOTAL_BANKS = 32     # 1MB / 32KB = 32 banks

def split_rom(rom_path: Path, out_dir: Path):
    if not rom_path.exists():
        print(f"ERROR: ROM not found at {rom_path}")
        sys.exit(1)
        
    data = rom_path.read_bytes()
    if len(data) % 1024 == 512:
        print("Stripping 512-byte copier header...")
        data = data[512:]
        
    if len(data) != 1048576:
        print(f"ERROR: Unexpected ROM size {len(data)} (expected 1048576)")
        sys.exit(1)
        
    out_dir.mkdir(parents=True, exist_ok=True)
    
    for i in range(TOTAL_BANKS):
        chunk = data[i * BANK_SIZE : (i + 1) * BANK_SIZE]
        bank_file = out_dir / f"bank{i:02X}.bin"
        bank_file.write_bytes(chunk)
        
    print(f"✅ Successfully split {TOTAL_BANKS} banks into {out_dir}/")

if __name__ == "__main__":
    p = Path(sys.argv[1]) if len(sys.argv) > 1 else ROM_PATH
    d = Path(sys.argv[2]) if len(sys.argv) > 2 else BANKS_DIR
    split_rom(p, d)
