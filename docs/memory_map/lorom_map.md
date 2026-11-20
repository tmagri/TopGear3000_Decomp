# LoROM Memory Map — Top Gear 3000

## Address Space Overview

```
CPU Address       Description
─────────────     ──────────────────────────────────────────────
$00:$0000–$1FFF   WRAM mirror (bank 0 low 8KB = $7E:$0000–$1FFF)
$00:$2000–$3FFF   Hardware I/O registers + DSP-4
  $2100–$213F       PPU registers
  $2140–$2143       APU (SPC-700) I/O ports
  $2180–$2183       WRAM access registers
  $3000–$3FFF       DSP-4 (Data Register, Status Register)
$00:$4000–$41FF   Old joypad (not used)
$00:$4200–$44FF   CPU control, DMA, joypad auto-read
$00:$8000–$FFFF   ROM bank $00 (32KB, slow)
  $7FB0–$7FFF       SNES internal ROM header + interrupt vectors

$7E:$0000–$FFFF   WRAM bank 1 (64KB)
$7F:$0000–$FFFF   WRAM bank 2 (64KB)

$80:$8000–$FFFF   ROM bank $00 fast mirror (FastROM)
$81:$8000–$FFFF   ROM bank $01 fast mirror
...
$9F:$8000–$FFFF   ROM bank $1F fast mirror
```

## LoROM File Offset Formula

```
CPU address: bank $BB, addr $AAAA (where $AAAA >= $8000)
File offset: ((BB & $7F) × $8000) + ($AAAA - $8000)
```

## Bank Map (1MB ROM = 32 banks of 32KB each)

| Bank (slow) | Bank (fast) | File Offset | Contents |
|---|---|---|---|
| $00 | $80 | $000000–$007FFF | Boot, NMI, IRQ, DSP-4 I/O, header |
| $01 | $81 | $008000–$00FFFF | Race engine |
| $02 | $82 | $010000–$017FFF | Track data, Mode 7 |
| $03 | $83 | $018000–$01FFFF | DSP-4 command dispatch |
| $04 | $84 | $020000–$027FFF | AI / opponent logic |
| $05 | $85 | $028000–$02FFFF | PPU init, sprites, HDMA |
| $06 | $86 | $030000–$037FFF | Audio interface |
| $07 | $87 | $038000–$03FFFF | Menus, text |
| $08–$1F | $88–$9F | $040000–$0FFFFF | Graphics data, track tables, SPC driver |

> **Note:** Bank boundaries are approximate until disassembly is complete.
