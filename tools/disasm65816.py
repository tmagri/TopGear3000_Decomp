#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — 65816 Disassembly Scaffold Generator

Performs a recursive-descent disassembly starting from the RESET/NMI/IRQ vectors,
following JSR/JSL/BRA/BEQ/etc. branches, and emitting annotated .asm stubs.

Usage:
    python3 tools/disasm65816.py [baserom_path] [output_dir]
"""

import sys, struct, os
from pathlib import Path
from dataclasses import dataclass, field
from typing import Optional

ROM_PATH   = Path(__file__).parent.parent / "baserom" / "baserom.sfc"
OUTPUT_DIR = Path(__file__).parent.parent / "src" / "asm"

# LoROM translation: CPU address → file offset
def lorom_to_file(bank: int, addr: int) -> Optional[int]:
    """Convert a LoROM CPU address to a ROM file offset."""
    if addr < 0x8000:
        return None  # not ROM
    if bank > 0x7D and bank < 0x80:
        return None  # not ROM
    b = bank & 0x7F  # strip fast mirror
    if b > 0x3F:
        return None
    return (b * 0x8000) + (addr - 0x8000)

def file_to_lorom(offset: int) -> tuple[int, int]:
    """Convert file offset to LoROM CPU (bank, addr)."""
    bank = offset // 0x8000
    addr = 0x8000 + (offset % 0x8000)
    return bank, addr


# ---- 65816 Opcode table (simplified — enough for recursive descent) ----
# Format: (mnemonic, addr_mode, length_callback_key)
# length_callback_key: 'i'=implied, '1'=1 byte imm, '2'=2 byte imm, '3'=3 byte imm,
#   'r'=relative, 'R'=relative long, 'a'=absolute, 'l'=long, 'x'=extra(A/X widths)
OPCODES = {
    0x00: ("BRK", "i",  1), 0x01: ("ORA", "dp_x", 2), 0x02: ("COP", "i", 2),
    0x03: ("ORA", "sr",  2), 0x04: ("TSB", "dp",   2), 0x05: ("ORA", "dp", 2),
    0x06: ("ASL", "dp",  2), 0x07: ("ORA", "dpl",  2), 0x08: ("PHP", "i", 1),
    0x09: ("ORA", "mX",  0), 0x0A: ("ASL", "A",    1), 0x0B: ("PHD", "i", 1),
    0x0C: ("TSB", "abs", 3), 0x0D: ("ORA", "abs",  3), 0x0E: ("ASL", "abs", 3),
    0x0F: ("ORA", "abl", 4), 0x10: ("BPL", "r",    2), 0x18: ("CLC", "i", 1),
    0x1B: ("TCS", "i",   1), 0x20: ("JSR", "abs",  3), 0x22: ("JSL", "abl", 4),
    0x28: ("PLP", "i",   1), 0x2B: ("PLD", "i",    1), 0x2C: ("BIT", "abs", 3),
    0x30: ("BMI", "r",   2), 0x38: ("SEC", "i",    1), 0x3B: ("TSC", "i",  1),
    0x40: ("RTI", "i",   1), 0x48: ("PHA", "i",    1), 0x4B: ("PHK", "i",  1),
    0x4C: ("JMP", "abs", 3), 0x5B: ("TCD", "i",    1), 0x5C: ("JML", "abl", 4),
    0x60: ("RTS", "i",   1), 0x62: ("PER", "R",    3), 0x64: ("STZ", "dp", 2),
    0x68: ("PLA", "i",   1), 0x6B: ("RTL", "i",    1), 0x6C: ("JMP", "ind", 3),
    0x7C: ("JMP", "indx",3), 0x7B: ("TDC", "i",    1), 0x80: ("BRA", "r",  2),
    0x82: ("BRL", "R",   3), 0x8B: ("PHB", "i",    1), 0x8D: ("STA", "abs", 3),
    0x8F: ("STA", "abl", 4), 0x90: ("BCC", "r",    2), 0x9B: ("TXY", "i",  1),
    0x9C: ("STZ", "abs", 3), 0x9E: ("STZ", "absX", 3),0xA0: ("LDY", "mX", 0),
    0xA2: ("LDX", "mX",  0), 0xA8: ("TAY", "i",    1), 0xA9: ("LDA", "mA", 0),
    0xAA: ("TAX", "i",   1), 0xAB: ("PLB", "i",    1), 0xAD: ("LDA", "abs", 3),
    0xAF: ("LDA", "abl", 4), 0xB0: ("BCS", "r",    2), 0xBB: ("TYX", "i",  1),
    0xC2: ("REP", "imm8",2), 0xC9: ("CMP", "mA",   0), 0xCA: ("DEX", "i",  1),
    0xCB: ("WAI", "i",   1), 0xD0: ("BNE", "r",    2), 0xD8: ("CLD", "i",  1),
    0xDB: ("STP", "i",   1), 0xE2: ("SEP", "imm8", 2), 0xE8: ("INX", "i",  1),
    0xEA: ("NOP", "i",   1), 0xEB: ("XBA", "i",    1), 0xF0: ("BEQ", "r",  2),
    0xFB: ("XCE", "i",   1),
}

BRANCH_OPS = {0x10, 0x30, 0x50, 0x70, 0x90, 0xB0, 0xD0, 0xF0, 0x80}  # rel branches
CALL_OPS   = {0x20, 0x22}   # JSR, JSL
JUMP_OPS   = {0x4C, 0x5C}   # JMP, JML (absolute/long)
STOP_OPS   = {0x60, 0x6B, 0x40, 0xDB, 0x00, 0x02, 0x6C, 0x7C, 0x82}  # RTS,RTL,RTI,STP,BRK,JMP ind

@dataclass
class Instruction:
    file_offset: int
    bank: int
    addr: int
    opcode: int
    mnemonic: str
    operand_bytes: bytes
    comment: str = ""

    @property
    def cpu_addr(self) -> str:
        return f"${self.bank:02X}:{self.addr:04X}"

    @property
    def length(self) -> int:
        return 1 + len(self.operand_bytes)

    def __str__(self) -> str:
        hex_bytes = ' '.join(f'{b:02X}' for b in [self.opcode] + list(self.operand_bytes))
        ops = self._fmt_operand()
        comment = f"  ; {self.comment}" if self.comment else ""
        label = f"CODE_{self.bank:02X}_{self.addr:04X}"
        return f"  {self.mnemonic:<6} {ops:<20}{comment}"

    def _fmt_operand(self) -> str:
        ob = self.operand_bytes
        mode = OPCODES.get(self.opcode, ("???","i",1))[1]
        if not ob: return ""
        if len(ob) == 1:
            if mode == 'r':
                rel = ob[0] if ob[0] < 128 else ob[0]-256
                target = self.addr + 2 + rel
                return f"${target:04X}"
            return f"#${ob[0]:02X}"
        if len(ob) == 2:
            if mode == 'R':
                rel = struct.unpack_from('<h', ob)[0]
                target = self.addr + 3 + rel
                return f"${target:04X}"
            w = struct.unpack_from('<H', ob)[0]
            return f"${w:04X}"
        if len(ob) == 3:
            l = ob[0] | (ob[1]<<8) | (ob[2]<<16)
            return f"${l:06X}"
        return ' '.join(f'{b:02X}' for b in ob)


def disassemble_function(data: bytes, start_offset: int, m_flag: bool = True, x_flag: bool = True) -> list[Instruction]:
    """Disassemble a single function (until RTS/RTL/RTI/STP or unknown opcode)."""
    instructions = []
    offset = start_offset
    seen = set()
    
    while offset < len(data):
        if offset in seen:
            break
        seen.add(offset)
        
        op = data[offset]
        bank, addr = file_to_lorom(offset)
        
        info = OPCODES.get(op)
        if info is None:
            instructions.append(Instruction(offset, bank, addr, op, "???", b"", f"unknown opcode ${op:02X}"))
            break
        
        mnem, mode, length = info
        
        # Handle variable-length immediates based on M/X flags
        if mode == 'mA':
            length = 2 if m_flag else 3
        elif mode == 'mX':
            length = 2 if x_flag else 3
        elif mode == 'imm8':
            length = 2

        if length == 0:
            length = 2  # fallback
        
        operand = data[offset+1:offset+length]
        
        # Update M/X flags on REP/SEP
        comment = ""
        if op == 0xC2 and operand:  # REP
            if operand[0] & 0x20: m_flag = False
            if operand[0] & 0x10: x_flag = False
            comment = f"M={'8' if m_flag else '16'} X={'8' if x_flag else '16'}"
        elif op == 0xE2 and operand:  # SEP
            if operand[0] & 0x20: m_flag = True
            if operand[0] & 0x10: x_flag = True
            comment = f"M={'8' if m_flag else '16'} X={'8' if x_flag else '16'}"
        
        instr = Instruction(offset, bank, addr, op, mnem, bytes(operand), comment)
        instructions.append(instr)
        offset += length
        
        if op in STOP_OPS:
            break
    
    return instructions


def emit_bank_asm(bank: int, instructions: list[Instruction], known_labels: dict) -> str:
    """Format instructions as annotated assembly."""
    lines = [
        f"; ============================================================",
        f"; Bank ${bank:02X} — Top Gear 3000 Disassembly Scaffold",
        f"; Generated by tools/disasm65816.py — EDIT AND ANNOTATE",
        f"; ============================================================",
        f"",
        f'arch snes.cpu',
        f'lorom',
        f"",
    ]
    
    prev_addr = None
    for instr in instructions:
        # Emit label if this is a known entry point or first in sequence
        if prev_addr is None or instr.addr != prev_addr + 1:
            label = known_labels.get(instr.file_offset, f"CODE_{instr.bank:02X}_{instr.addr:04X}")
            lines.append(f"")
            lines.append(f"{label}:")  
        lines.append(f"  ; ${instr.bank:02X}:{instr.addr:04X} | {str(instr)}")
        prev_addr = instr.addr
    
    return "\n".join(lines)


def main(rom_path: Path, output_dir: Path):
    if not rom_path.exists():
        print(f"ERROR: {rom_path} not found.")
        sys.exit(1)
    
    data = rom_path.read_bytes()
    if len(data) % 1024 == 512:
        data = data[512:]
    
    print(f"ROM: {len(data)} bytes")

    # Entry points from vectors
    reset_vec = struct.unpack_from('<H', data, 0x7FFC)[0]
    nmi_vec   = struct.unpack_from('<H', data, 0x7FEA)[0]
    irq_vec   = struct.unpack_from('<H', data, 0x7FEE)[0]
    
    known_labels = {}
    entry_points = {}
    
    if reset_vec:
        fo = lorom_to_file(0x00, reset_vec)
        if fo is not None:
            entry_points[fo] = "Reset"
            known_labels[fo] = "Reset"
    if nmi_vec:
        fo = lorom_to_file(0x00, nmi_vec)
        if fo is not None:
            entry_points[fo] = "NMI_Handler"
            known_labels[fo] = "NMI_Handler"
    if irq_vec:
        fo = lorom_to_file(0x00, irq_vec)
        if fo is not None:
            entry_points[fo] = "IRQ_Handler"
            known_labels[fo] = "IRQ_Handler"

    print(f"Entry points: {[(hex(k), v) for k,v in entry_points.items()]}")

    # Disassemble each entry point's function
    all_by_bank: dict[int, list[Instruction]] = {}
    
    for offset, label in entry_points.items():
        print(f"  Disassembling {label} @ file+${offset:06X}...")
        instrs = disassemble_function(data, offset)
        
        for i in instrs:
            b = i.bank
            if b not in all_by_bank:
                all_by_bank[b] = []
            all_by_bank[b].append(i)
        
        # Collect JSR/JSL targets for further disassembly
        for i in instrs:
            if i.opcode in CALL_OPS and len(i.operand_bytes) >= 2:
                if i.opcode == 0x20:  # JSR abs
                    target = struct.unpack_from('<H', i.operand_bytes)[0]
                    tfo = lorom_to_file(i.bank, target)
                elif i.opcode == 0x22:  # JSL long
                    tl = i.operand_bytes[0] | (i.operand_bytes[1]<<8) | (i.operand_bytes[2]<<16)
                    tb = (tl >> 16) & 0xFF
                    ta = tl & 0xFFFF
                    tfo = lorom_to_file(tb, ta)
                else:
                    tfo = None
                
                if tfo and tfo not in known_labels and tfo < len(data):
                    lbl = f"sub_{i.bank:02X}_{i.operand_bytes[0] | (i.operand_bytes[1]<<8):04X}"
                    known_labels[tfo] = lbl
    
    # Write bank files
    output_dir.mkdir(parents=True, exist_ok=True)
    
    for bank, instrs in sorted(all_by_bank.items()):
        bank_dir = output_dir / f"bank{bank:02X}"
        bank_dir.mkdir(exist_ok=True)
        asm_path = bank_dir / "init.asm"
        
        content = emit_bank_asm(bank, sorted(instrs, key=lambda i: i.addr), known_labels)
        asm_path.write_text(content)
        print(f"  Wrote {asm_path} ({len(instrs)} instructions)")
    
    # Write main entry point
    main_asm = output_dir / "main.asm"
    if not main_asm.exists():
        main_lines = [
            "; Top Gear 3000 Recomp — Main assembly entry point",
            "; Include all bank files here",
            "",
            'arch snes.cpu',
            'lorom',
            "",
        ]
        for bank in sorted(all_by_bank.keys()):
            main_lines.append(f'incsrc "bank{bank:02X}/init.asm"')
        main_asm.write_text("\n".join(main_lines))
        print(f"  Wrote {main_asm}")
    
    print(f"\nDone. Edit src/asm/ files to annotate and complete the disassembly.")


if __name__ == "__main__":
    rom   = Path(sys.argv[1]) if len(sys.argv) > 1 else ROM_PATH
    out   = Path(sys.argv[2]) if len(sys.argv) > 2 else OUTPUT_DIR
    main(rom, out)
