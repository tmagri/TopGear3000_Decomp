# Top Gear 3000 — Full 65816 Opcode Reference

> Quick reference for disassemblers and agents working on the recomp.

## CPU Modes

The 65C816 starts in **emulation mode** (6502 compat). Top Gear 3000's RESET handler immediately calls `XCE` to switch to **native mode**.

| Instruction | Effect |
|---|---|
| `SEP #$20` | A = 8-bit |
| `REP #$20` | A = 16-bit |
| `SEP #$10` | X, Y = 8-bit |
| `REP #$10` | X, Y = 16-bit |
| `SEP #$30` | A, X, Y all 8-bit |
| `REP #$30` | A, X, Y all 16-bit |

## Addressing Mode Summary

| Mode | Example | Bytes | Notes |
|---|---|---|---|
| Implied | `NOP` | 1 | — |
| Accumulator | `ASL A` | 1 | — |
| Immediate | `LDA #$42` | 2/3 | Width depends on M flag |
| Direct Page | `LDA $10` | 2 | DP register adds base |
| Absolute | `LDA $1234` | 3 | Within current data bank |
| Long | `LDA $123456` | 4 | Full 24-bit address |
| DP Indexed X | `LDA $10,X` | 2 | — |
| Abs Indexed X | `LDA $1234,X` | 3 | — |
| Abs Indexed Y | `LDA $1234,Y` | 3 | — |
| DP Indirect | `LDA ($10)` | 2 | Pointer in DP |
| DP Ind Long | `LDA [$10]` | 2 | 24-bit pointer in DP |
| DP Ind X | `LDA ($10,X)` | 2 | Pre-indexed |
| DP Ind Y | `LDA ($10),Y` | 2 | Post-indexed |
| Stack Relative | `LDA $02,S` | 2 | Relative to S |
| Relative | `BRA $xx` | 2 | ±127 byte branch |
| Relative Long | `BRL $xxxx` | 3 | ±32767 byte branch |

## Full Opcode Table

| Hex | Mnemonic | Mode | Bytes | Cycles |
|---|---|---|---|---|
| $00 | BRK | implied | 1 | 8 |
| $01 | ORA | (dp,X) | 2 | 6+ |
| $02 | COP | imm8 | 2 | 8 |
| $03 | ORA | sr,S | 2 | 4 |
| $04 | TSB | dp | 2 | 5+ |
| $05 | ORA | dp | 2 | 3+ |
| $06 | ASL | dp | 2 | 5+ |
| $07 | ORA | [dp] | 2 | 6+ |
| $08 | PHP | implied | 1 | 3 |
| $09 | ORA | imm | 2/3 | 2+ |
| $0A | ASL | A | 1 | 2 |
| $0B | PHD | implied | 1 | 4 |
| $0C | TSB | abs | 3 | 6+ |
| $0D | ORA | abs | 3 | 4+ |
| $0E | ASL | abs | 3 | 6+ |
| $0F | ORA | long | 4 | 5+ |
| $10 | BPL | rel | 2 | 2+ |
| $18 | CLC | implied | 1 | 2 |
| $19 | ORA | abs,Y | 3 | 4+ |
| $1A | INC | A | 1 | 2 |
| $1B | TCS | implied | 1 | 2 |
| $20 | JSR | abs | 3 | 6 |
| $22 | JSL | long | 4 | 8 |
| $28 | PLP | implied | 1 | 4 |
| $29 | AND | imm | 2/3 | 2+ |
| $2A | ROL | A | 1 | 2 |
| $2B | PLD | implied | 1 | 5 |
| $2C | BIT | abs | 3 | 4+ |
| $30 | BMI | rel | 2 | 2+ |
| $38 | SEC | implied | 1 | 2 |
| $3B | TSC | implied | 1 | 2 |
| $40 | RTI | implied | 1 | 6+ |
| $42 | WDM | imm8 | 2 | 2 |
| $48 | PHA | implied | 1 | 3+ |
| $4A | LSR | A | 1 | 2 |
| $4B | PHK | implied | 1 | 3 |
| $4C | JMP | abs | 3 | 3 |
| $4D | EOR | abs | 3 | 4+ |
| $54 | MVN | src,dst | 3 | 7 per byte |
| $5B | TCD | implied | 1 | 2 |
| $5C | JML | long | 4 | 4 |
| $60 | RTS | implied | 1 | 6 |
| $62 | PER | rel16 | 3 | 6 |
| $64 | STZ | dp | 2 | 3+ |
| $68 | PLA | implied | 1 | 4+ |
| $6B | RTL | implied | 1 | 6 |
| $6C | JMP | (abs) | 3 | 5 |
| $7B | TDC | implied | 1 | 2 |
| $7C | JMP | (abs,X) | 3 | 6 |
| $80 | BRA | rel | 2 | 3+ |
| $82 | BRL | rel16 | 3 | 4 |
| $84 | STY | dp | 2 | 3+ |
| $85 | STA | dp | 2 | 3+ |
| $86 | STX | dp | 2 | 3+ |
| $87 | STA | [dp] | 2 | 6+ |
| $88 | DEY | implied | 1 | 2 |
| $89 | BIT | imm | 2/3 | 2+ |
| $8A | TXA | implied | 1 | 2 |
| $8B | PHB | implied | 1 | 3 |
| $8C | STY | abs | 3 | 4+ |
| $8D | STA | abs | 3 | 4+ |
| $8E | STX | abs | 3 | 4+ |
| $8F | STA | long | 4 | 5+ |
| $90 | BCC | rel | 2 | 2+ |
| $98 | TYA | implied | 1 | 2 |
| $99 | STA | abs,Y | 3 | 5+ |
| $9A | TXS | implied | 1 | 2 |
| $9B | TXY | implied | 1 | 2 |
| $9C | STZ | abs | 3 | 4+ |
| $9D | STA | abs,X | 3 | 5+ |
| $9E | STZ | abs,X | 3 | 5+ |
| $A0 | LDY | imm | 2/3 | 2+ |
| $A2 | LDX | imm | 2/3 | 2+ |
| $A8 | TAY | implied | 1 | 2 |
| $A9 | LDA | imm | 2/3 | 2+ |
| $AA | TAX | implied | 1 | 2 |
| $AB | PLB | implied | 1 | 4 |
| $AC | LDY | abs | 3 | 4+ |
| $AD | LDA | abs | 3 | 4+ |
| $AE | LDX | abs | 3 | 4+ |
| $AF | LDA | long | 4 | 5+ |
| $B0 | BCS | rel | 2 | 2+ |
| $BB | TYX | implied | 1 | 2 |
| $C0 | CPY | imm | 2/3 | 2+ |
| $C2 | REP | imm8 | 2 | 3 |
| $C8 | INY | implied | 1 | 2 |
| $C9 | CMP | imm | 2/3 | 2+ |
| $CA | DEX | implied | 1 | 2 |
| $CB | WAI | implied | 1 | 3 |
| $D0 | BNE | rel | 2 | 2+ |
| $D8 | CLD | implied | 1 | 2 |
| $DA | PHX | implied | 1 | 3+ |
| $DB | STP | implied | 1 | 3 |
| $E0 | CPX | imm | 2/3 | 2+ |
| $E2 | SEP | imm8 | 2 | 3 |
| $E8 | INX | implied | 1 | 2 |
| $EA | NOP | implied | 1 | 2 |
| $EB | XBA | implied | 1 | 3 |
| $F0 | BEQ | rel | 2 | 2+ |
| $FA | PLX | implied | 1 | 4+ |
| $FB | XCE | implied | 1 | 2 |

> **Cycle notes:** `+` = add 1 for 16-bit operand; add 1 for DP ≠ 0 page; add 1 per branch taken; add 1 if branch crosses page boundary.
