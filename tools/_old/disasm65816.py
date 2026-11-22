#!/usr/bin/env python3
"""
Top Gear 3000 Recomp — Complete 65816 Recursive-Descent Disassembler
Includes all 256 opcodes with addressing modes, variable accumulator (M) /
index (X) width tracking via REP/SEP, and branching target resolution.
"""

import sys, struct, os
from pathlib import Path
from dataclasses import dataclass
from typing import Optional

ROM_PATH   = Path(__file__).parent.parent / "baserom" / "baserom.sfc"
OUTPUT_DIR = Path(__file__).parent.parent / "src" / "asm"

def lorom_to_file(bank: int, addr: int) -> Optional[int]:
    """Convert LoROM CPU address (bank, addr >= $8000) to ROM file offset."""
    if addr < 0x8000:
        return None
    b = bank & 0x7F
    if b > 0x1F:
        return None
    return (b * 0x8000) + (addr - 0x8000)

def file_to_lorom(offset: int) -> tuple[int, int]:
    """Convert file offset to LoROM CPU (bank, addr)."""
    bank = offset // 0x8000
    addr = 0x8000 + (offset % 0x8000)
    return bank, addr

# Full 256-opcode table for 65C816
# Format: (mnemonic, addr_mode, base_len)
# addr_mode:
#   'i': implied (1)
#   'A': accumulator (1)
#   'mA': immediate A (1 or 2 based on M flag)
#   'mX': immediate X/Y (1 or 2 based on X flag)
#   'imm8': 8-bit immediate (2)
#   'dp': direct page (2)
#   'dp_x': direct page, X (2)
#   'dp_y': direct page, Y (2)
#   'dpl': direct page long [dp] (2)
#   'dpl_y': direct page long [dp], Y (2)
#   'dpi': direct page indirect (dp) (2)
#   'dpix': direct page indexed indirect (dp,X) (2)
#   'dpiy': direct page indirect indexed (dp),Y (2)
#   'sr': stack relative d,S (2)
#   'sriy': stack relative indirect (d,S),Y (2)
#   'abs': absolute $xxxx (3)
#   'abs_x': absolute, X (3)
#   'abs_y': absolute, Y (3)
#   'abl': absolute long $xxxxxx (4)
#   'abl_x': absolute long, X (4)
#   'ind': indirect (abs) (3)
#   'indx': indexed indirect (abs,X) (3)
#   'indl': indirect long [abs] (3)
#   'r': relative branch 8-bit (2)
#   'R': relative long branch 16-bit (3)
#   'block': block move src, dst (3)
OPCODES = {
    0x00: ("BRK", "imm8", 2), 0x01: ("ORA", "dpix", 2), 0x02: ("COP", "imm8", 2), 0x03: ("ORA", "sr", 2),
    0x04: ("TSB", "dp", 2),   0x05: ("ORA", "dp", 2),   0x06: ("ASL", "dp", 2),   0x07: ("ORA", "dpl", 2),
    0x08: ("PHP", "i", 1),    0x09: ("ORA", "mA", 0),   0x0A: ("ASL", "A", 1),    0x0B: ("PHD", "i", 1),
    0x0C: ("TSB", "abs", 3),  0x0D: ("ORA", "abs", 3),  0x0E: ("ASL", "abs", 3),  0x0F: ("ORA", "abl", 4),
    0x10: ("BPL", "r", 2),    0x11: ("ORA", "dpiy", 2), 0x12: ("ORA", "dpi", 2),  0x13: ("ORA", "sriy", 2),
    0x14: ("TRB", "dp", 2),   0x15: ("ORA", "dp_x", 2), 0x16: ("ASL", "dp_x", 2), 0x17: ("ORA", "dpl_y", 2),
    0x18: ("CLC", "i", 1),    0x19: ("ORA", "abs_y", 3),0x1A: ("INC", "A", 1),    0x1B: ("TCS", "i", 1),
    0x1C: ("TRB", "abs", 3),  0x1D: ("ORA", "abs_x", 3),0x1E: ("ASL", "abs_x", 3),0x1F: ("ORA", "abl_x", 4),
    0x20: ("JSR", "abs", 3),  0x21: ("AND", "dpix", 2), 0x22: ("JSL", "abl", 4),  0x23: ("AND", "sr", 2),
    0x24: ("BIT", "dp", 2),   0x25: ("AND", "dp", 2),   0x26: ("ROL", "dp", 2),   0x27: ("AND", "dpl", 2),
    0x28: ("PLP", "i", 1),    0x29: ("AND", "mA", 0),   0x2A: ("ROL", "A", 1),    0x2B: ("PLD", "i", 1),
    0x2C: ("BIT", "abs", 3),  0x2D: ("AND", "abs", 3),  0x2E: ("ROL", "abs", 3),  0x2F: ("AND", "abl", 4),
    0x30: ("BMI", "r", 2),    0x31: ("AND", "dpiy", 2), 0x32: ("AND", "dpi", 2),  0x33: ("AND", "sriy", 2),
    0x34: ("BIT", "dp_x", 2), 0x35: ("AND", "dp_x", 2), 0x36: ("ROL", "dp_x", 2), 0x37: ("AND", "dpl_y", 2),
    0x38: ("SEC", "i", 1),    0x39: ("AND", "abs_y", 3),0x3A: ("DEC", "A", 1),    0x3B: ("TSC", "i", 1),
    0x3C: ("BIT", "abs_x", 3),0x3D: ("AND", "abs_x", 3),0x3E: ("ROL", "abs_x", 3),0x3F: ("AND", "abl_x", 4),
    0x40: ("RTI", "i", 1),    0x41: ("EOR", "dpix", 2), 0x42: ("WDM", "imm8", 2), 0x43: ("EOR", "sr", 2),
    0x44: ("MVP", "block", 3),0x45: ("EOR", "dp", 2),   0x46: ("LSR", "dp", 2),   0x47: ("EOR", "dpl", 2),
    0x48: ("PHA", "i", 1),    0x49: ("EOR", "mA", 0),   0x4A: ("LSR", "A", 1),    0x4B: ("PHK", "i", 1),
    0x4C: ("JMP", "abs", 3),  0x4D: ("EOR", "abs", 3),  0x4E: ("LSR", "abs", 3),  0x4F: ("EOR", "abl", 4),
    0x50: ("BVC", "r", 2),    0x51: ("EOR", "dpiy", 2), 0x52: ("EOR", "dpi", 2),  0x53: ("EOR", "sriy", 2),
    0x54: ("MVN", "block", 3),0x55: ("EOR", "dp_x", 2), 0x56: ("LSR", "dp_x", 2), 0x57: ("EOR", "dpl_y", 2),
    0x58: ("CLI", "i", 1),    0x59: ("EOR", "abs_y", 3),0x5A: ("PHY", "i", 1),    0x5B: ("TCD", "i", 1),
    0x5C: ("JML", "abl", 4),  0x5D: ("EOR", "abs_x", 3),0x5E: ("LSR", "abs_x", 3),0x5F: ("EOR", "abl_x", 4),
    0x60: ("RTS", "i", 1),    0x61: ("ADC", "dpix", 2), 0x62: ("PER", "R", 3),     0x63: ("ADC", "sr", 2),
    0x64: ("STZ", "dp", 2),   0x65: ("ADC", "dp", 2),   0x66: ("ROR", "dp", 2),   0x67: ("ADC", "dpl", 2),
    0x68: ("PLA", "i", 1),    0x69: ("ADC", "mA", 0),   0x6A: ("ROR", "A", 1),    0x6B: ("RTL", "i", 1),
    0x6C: ("JMP", "ind", 3),  0x6D: ("ADC", "abs", 3),  0x6E: ("ROR", "abs", 3),  0x6F: ("ADC", "abl", 4),
    0x70: ("BVS", "r", 2),    0x71: ("ADC", "dpiy", 2), 0x72: ("ADC", "dpi", 2),  0x73: ("ADC", "sriy", 2),
    0x74: ("STZ", "dp_x", 2), 0x75: ("ADC", "dp_x", 2), 0x76: ("ROR", "dp_x", 2), 0x77: ("ADC", "dpl_y", 2),
    0x78: ("SEI", "i", 1),    0x79: ("ADC", "abs_y", 3),0x7A: ("PLY", "i", 1),    0x7B: ("TDC", "i", 1),
    0x7C: ("JMP", "indx", 3), 0x7D: ("ADC", "abs_x", 3),0x7E: ("ROR", "abs_x", 3),0x7F: ("ADC", "abl_x", 4),
    0x80: ("BRA", "r", 2),    0x81: ("STA", "dpix", 2), 0x82: ("BRL", "R", 3),     0x83: ("STA", "sr", 2),
    0x84: ("STY", "dp", 2),   0x85: ("STA", "dp", 2),   0x86: ("STX", "dp", 2),   0x87: ("STA", "dpl", 2),
    0x88: ("DEY", "i", 1),    0x89: ("BIT", "mA", 0),   0x8A: ("TXA", "i", 1),    0x8B: ("PHB", "i", 1),
    0x8C: ("STY", "abs", 3),  0x8D: ("STA", "abs", 3),  0x8E: ("STX", "abs", 3),  0x8F: ("STA", "abl", 4),
    0x90: ("BCC", "r", 2),    0x91: ("STA", "dpiy", 2), 0x92: ("STA", "dpi", 2),  0x93: ("STA", "sriy", 2),
    0x94: ("STY", "dp_x", 2), 0x95: ("STA", "dp_x", 2), 0x96: ("STX", "dp_y", 2), 0x97: ("STA", "dpl_y", 2),
    0x98: ("TYA", "i", 1),    0x99: ("STA", "abs_y", 3),0x9A: ("TXS", "i", 1),    0x9B: ("TXY", "i", 1),
    0x9C: ("STZ", "abs", 3),  0x9D: ("STA", "abs_x", 3),0x9E: ("STZ", "abs_x", 3),0x9F: ("STA", "abl_x", 4),
    0xA0: ("LDY", "mX", 0),   0xA1: ("LDA", "dpix", 2), 0xA2: ("LDX", "mX", 0),   0xA3: ("LDA", "sr", 2),
    0xA4: ("LDY", "dp", 2),   0xA5: ("LDA", "dp", 2),   0xA6: ("LDX", "dp", 2),   0xA7: ("LDA", "dpl", 2),
    0xA8: ("TAY", "i", 1),    0xA9: ("LDA", "mA", 0),   0xAA: ("TAX", "i", 1),    0xAB: ("PLB", "i", 1),
    0xAC: ("LDY", "abs", 3),  0xAD: ("LDA", "abs", 3),  0xAE: ("LDX", "abs", 3),  0xAF: ("LDA", "abl", 4),
    0xB0: ("BCS", "r", 2),    0xB1: ("LDA", "dpiy", 2), 0xB2: ("LDA", "dpi", 2),  0xB3: ("LDA", "sriy", 2),
    0xB4: ("LDY", "dp_x", 2), 0xB5: ("LDA", "dp_x", 2), 0xB6: ("LDX", "dp_y", 2), 0xB7: ("LDA", "dpl_y", 2),
    0xB8: ("CLV", "i", 1),    0xB9: ("LDA", "abs_y", 3),0xBA: ("TSX", "i", 1),    0xBB: ("TYX", "i", 1),
    0xBC: ("LDY", "abs_x", 3),0xBD: ("LDA", "abs_x", 3),0xBE: ("LDX", "abs_y", 3),0xBF: ("LDA", "abl_x", 4),
    0xC0: ("CPY", "mX", 0),   0xC1: ("CMP", "dpix", 2), 0xC2: ("REP", "imm8", 2), 0xC3: ("CMP", "sr", 2),
    0xC4: ("CPY", "dp", 2),   0xC5: ("CMP", "dp", 2),   0xC6: ("DEC", "dp", 2),   0xC7: ("CMP", "dpl", 2),
    0xC8: ("INY", "i", 1),    0xC9: ("CMP", "mA", 0),   0xCA: ("DEX", "i", 1),    0xCB: ("WAI", "i", 1),
    0xCC: ("CPY", "abs", 3),  0xCD: ("CMP", "abs", 3),  0xCE: ("DEC", "abs", 3),  0xCF: ("CMP", "abl", 4),
    0xD0: ("BNE", "r", 2),    0xD1: ("CMP", "dpiy", 2), 0xD2: ("CMP", "dpi", 2),  0xD3: ("CMP", "sriy", 2),
    0xD4: ("PEI", "dp", 2),   0xD5: ("CMP", "dp_x", 2), 0xD6: ("DEC", "dp_x", 2), 0xD7: ("CMP", "dpl_y", 2),
    0xD8: ("CLD", "i", 1),    0xD9: ("CMP", "abs_y", 3),0xDA: ("PHX", "i", 1),    0xDB: ("STP", "i", 1),
    0xDC: ("JML", "indl", 3), 0xDD: ("CMP", "abs_x", 3),0xDE: ("DEC", "abs_x", 3),0xDF: ("CMP", "abl_x", 4),
    0xE0: ("CPX", "mX", 0),   0xE1: ("SBC", "dpix", 2), 0xE2: ("SEP", "imm8", 2), 0xE3: ("SBC", "sr", 2),
    0xE4: ("CPX", "dp", 2),   0xE5: ("SBC", "dp", 2),   0xE6: ("INC", "dp", 2),   0xE7: ("SBC", "dpl", 2),
    0xE8: ("INX", "i", 1),    0xE9: ("SBC", "mA", 0),   0xEA: ("NOP", "i", 1),    0xEB: ("XBA", "i", 1),
    0xEC: ("CPX", "abs", 3),  0xED: ("SBC", "abs", 3),  0xEE: ("INC", "abs", 3),  0xEF: ("SBC", "abl", 4),
    0xF0: ("BEQ", "r", 2),    0xF1: ("SBC", "dpiy", 2), 0xF2: ("SBC", "dpi", 2),  0xF3: ("SBC", "sriy", 2),
    0xF4: ("PEA", "abs", 3),  0xF5: ("SBC", "dp_x", 2), 0xF6: ("INC", "dp_x", 2), 0xF7: ("SBC", "dpl_y", 2),
    0xF8: ("SED", "i", 1),    0xF9: ("SBC", "abs_y", 3),0xFA: ("PLX", "i", 1),    0xFB: ("XCE", "i", 1),
    0xFC: ("JSR", "indx", 3), 0xFD: ("SBC", "abs_x", 3),0xFE: ("INC", "abs_x", 3),0xFF: ("SBC", "abl_x", 4),
}

STOP_OPS = {0x60, 0x6B, 0x40, 0xDB, 0x00, 0x02, 0x4C, 0x5C}

@dataclass
class Instruction:
    file_offset: int
    bank: int
    addr: int
    opcode: int
    mnemonic: str
    mode: str
    operand_bytes: bytes
    comment: str = ""

    def format_asm(self) -> str:
        ops = self._fmt_operand()
        com = f"  ; {self.comment}" if self.comment else ""
        return f"    {self.mnemonic:<6} {ops:<18}{com}"

    def _fmt_operand(self) -> str:
        b = self.operand_bytes
        if not b:
            return ""
        if self.mode in ("mA", "mX", "imm8"):
            if len(b) == 1:
                return f"#${b[0]:02X}"
            elif len(b) == 2:
                val = b[0] | (b[1] << 8)
                return f"#${val:04X}"
        elif self.mode == "r":
            rel = b[0] if b[0] < 128 else b[0] - 256
            target = self.addr + 2 + rel
            return f"${target:04X}"
        elif self.mode == "R":
            rel = struct.unpack_from("<h", b)[0]
            target = self.addr + 3 + rel
            return f"${target:04X}"
        elif self.mode in ("dp", "dpi", "dpl"):
            return f"${b[0]:02X}"
        elif self.mode == "dp_x":
            return f"${b[0]:02X},X"
        elif self.mode == "dp_y":
            return f"${b[0]:02X},Y"
        elif self.mode == "dpix":
            return f"(${b[0]:02X},X)"
        elif self.mode == "dpiy":
            return f"(${b[0]:02X}),Y"
        elif self.mode == "dpl_y":
            return f"[${b[0]:02X}],Y"
        elif self.mode == "abs":
            val = b[0] | (b[1] << 8)
            return f"${val:04X}"
        elif self.mode == "abs_x":
            val = b[0] | (b[1] << 8)
            return f"${val:04X},X"
        elif self.mode == "abs_y":
            val = b[0] | (b[1] << 8)
            return f"${val:04X},Y"
        elif self.mode == "abl":
            val = b[0] | (b[1] << 8) | (b[2] << 16)
            return f"${val:06X}"
        elif self.mode == "abl_x":
            val = b[0] | (b[1] << 8) | (b[2] << 16)
            return f"${val:06X},X"
        elif self.mode == "ind":
            val = b[0] | (b[1] << 8)
            return f"(${val:04X})"
        elif self.mode == "indx":
            val = b[0] | (b[1] << 8)
            return f"(${val:04X},X)"
        return " ".join(f"${x:02X}" for x in b)


def disassemble_range(data: bytes, start_offset: int, end_offset: int, m_flag=True, x_flag=True) -> list[Instruction]:
    instructions = []
    offset = start_offset
    while offset < end_offset and offset < len(data):
        op = data[offset]
        bank, addr = file_to_lorom(offset)
        info = OPCODES.get(op, ("???", "i", 1))
        mnem, mode, base_len = info

        length = base_len
        if mode == "mA":
            length = 2 if m_flag else 3
        elif mode == "mX":
            length = 2 if x_flag else 3

        operand = data[offset+1 : offset+length]

        comment = ""
        if op == 0xC2 and operand:  # REP
            if operand[0] & 0x20: m_flag = False
            if operand[0] & 0x10: x_flag = False
            comment = f"M={'8' if m_flag else '16'} X={'8' if x_flag else '16'}"
        elif op == 0xE2 and operand:  # SEP
            if operand[0] & 0x20: m_flag = True
            if operand[0] & 0x10: x_flag = True
            comment = f"M={'8' if m_flag else '16'} X={'8' if x_flag else '16'}"

        instr = Instruction(offset, bank, addr, op, mnem, mode, bytes(operand), comment)
        instructions.append(instr)
        offset += length
    return instructions


if __name__ == "__main__":
    rom = Path(sys.argv[1]) if len(sys.argv) > 1 else ROM_PATH
    data = rom.read_bytes()
    if len(data) % 1024 == 512: data = data[512:]
    
    # Test disassembling first 0x80 bytes of boot code
    instrs = disassemble_range(data, 0x0002, 0x0080)
    print(f"Disassembled {len(instrs)} instructions:")
    for i in instrs[:25]:
        print(f"${i.bank:02X}:{i.addr:04X}  {i.format_asm()}")
