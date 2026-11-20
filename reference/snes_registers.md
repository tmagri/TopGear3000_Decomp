# SNES Hardware Registers — Quick Reference

> All addresses in CPU space (bank $00/$80 for most).

## PPU Registers ($2100–$213F)

| Address | Name | R/W | Description |
|---|---|---|---|
| $2100 | INIDISP | W | Screen brightness + forced blank |
| $2101 | OBSEL | W | OBJ (sprite) size and name base |
| $2102 | OAMADDL | W | OAM address low |
| $2103 | OAMADDH | W | OAM address high + priority |
| $2104 | OAMDATA | W | OAM data write |
| $2105 | BGMODE | W | BG mode (0–7) and tile sizes |
| $2106 | MOSAIC | W | Mosaic effect size and enable |
| $2107 | BG1SC | W | BG1 tilemap address and size |
| $2108 | BG2SC | W | BG2 tilemap address and size |
| $2109 | BG3SC | W | BG3 tilemap address and size |
| $210A | BG4SC | W | BG4 tilemap address and size |
| $210B | BG12NBA | W | BG1/BG2 chr (tile) name base |
| $210C | BG34NBA | W | BG3/BG4 chr (tile) name base |
| $210D | BG1HOFS | W | BG1 horizontal scroll (write twice) |
| $210E | BG1VOFS | W | BG1 vertical scroll |
| $2115 | VMAIN | W | VRAM address increment mode |
| $2116 | VMADDL | W | VRAM address low |
| $2117 | VMADDH | W | VRAM address high |
| $2118 | VMDATAL | W | VRAM data write low |
| $2119 | VMDATAH | W | VRAM data write high |
| $211A | M7SEL | W | Mode 7 settings (flip, repeat) |
| $211B | M7A | W | Mode 7 matrix A (write twice) |
| $211C | M7B | W | Mode 7 matrix B |
| $211D | M7C | W | Mode 7 matrix C |
| $211E | M7D | W | Mode 7 matrix D |
| $211F | M7X | W | Mode 7 centre X |
| $2120 | M7Y | W | Mode 7 centre Y |
| $2121 | CGADD | W | CGRAM (palette) address |
| $2122 | CGDATA | W | CGRAM data write |
| $2123 | W12SEL | W | Window mask settings BG1/BG2 |
| $2124 | W34SEL | W | Window mask settings BG3/BG4 |
| $2125 | WOBJSEL | W | Window mask settings OBJ/Color |
| $2130 | CGWSEL | W | Color math control |
| $2131 | CGADSUB | W | Color math add/subtract select |
| $2132 | COLDATA | W | Fixed color data |
| $2133 | SETINI | W | Screen mode + interlace |
| $213C | OPHCT | R | H scanline counter (read twice) |
| $213D | OPVCT | R | V scanline counter (read twice) |
| $213E | STAT77 | R | PPU1 status + PPU1 version |
| $213F | STAT78 | R | PPU2 status + PPU2 version |

## APU / SPC-700 ($2140–$2143)

| Address | Name | R/W | Description |
|---|---|---|---|
| $2140 | APUIO0 | R/W | SPC I/O port 0 |
| $2141 | APUIO1 | R/W | SPC I/O port 1 |
| $2142 | APUIO2 | R/W | SPC I/O port 2 |
| $2143 | APUIO3 | R/W | SPC I/O port 3 |

## WRAM Access ($2180–$2183)

| Address | Name | R/W | Description |
|---|---|---|---|
| $2180 | WMDATA | R/W | WRAM data read/write |
| $2181 | WMADDL | W | WRAM address low |
| $2182 | WMADDM | W | WRAM address mid |
| $2183 | WMADDH | W | WRAM address high (bit 0 = bank) |

## DSP-4 Registers ($3000–$3FFF)

| Address | Description |
|---|---|
| $3000 | Data Register write (command / parameter) |
| $3001 | Data Register read (result) |
| $3002 | Status Register (bit 7 = busy/not ready) |

## CPU Control ($4200–$421F)

| Address | Name | R/W | Description |
|---|---|---|---|
| $4200 | NMITIMEN | W | NMI/IRQ/H-counter enable |
| $4201 | WRIO | W | Programmable I/O port (bit 7/6 = latch PPU) |
| $4202 | WRMPYA | W | Multiply factor A |
| $4203 | WRMPYB | W | Multiply factor B (triggers) |
| $4204 | WRDIVL | W | Dividend low |
| $4205 | WRDIVH | W | Dividend high |
| $4206 | WRDIVB | W | Divisor (triggers) |
| $4207 | HTIMEL | W | H-IRQ timer low |
| $4208 | HTIMEH | W | H-IRQ timer high |
| $4209 | VTIMEL | W | V-IRQ timer low |
| $420A | VTIMEH | W | V-IRQ timer high |
| $420B | MDMAEN | W | DMA enable (bits 0–7 = channels 0–7) |
| $420C | HDMAEN | W | HDMA enable |
| $420D | MEMSEL | W | FastROM select (bit 0) |
| $4210 | RDNMI | R | NMI flag + CPU version |
| $4211 | TIMEUP | R | IRQ flag |
| $4212 | HVBJOY | R | H/V-blank and joypad busy flags |
| $4214 | RDDIVL | R | Divide result low |
| $4215 | RDDIVH | R | Divide result high |
| $4216 | RDMPYL | R | Multiply result low |
| $4217 | RDMPYH | R | Multiply result high |
| $4218 | JOY1L | R | Joypad 1 low byte |
| $4219 | JOY1H | R | Joypad 1 high byte |
| $421A | JOY2L | R | Joypad 2 low byte |
| $421B | JOY2H | R | Joypad 2 high byte |

## DMA Channel Registers ($4300–$43FF, 8 channels)

> Channel N base: `$4300 + (N * $10)`

| Offset | Name | Description |
|---|---|---|
| +$0 | DMAP | DMA parameters (direction, addr mode, transfer unit) |
| +$1 | BBAD | Bus B (PPU) address |
| +$2 | A1TL | Source address low |
| +$3 | A1TH | Source address high |
| +$4 | A1B | Source bank |
| +$5 | DASL | Transfer size low |
| +$6 | DASH | Transfer size high |
| +$7 | DASB | Indirect HDMA bank |
| +$8 | A2AL | HDMA table address low |
| +$9 | A2AH | HDMA table address high |
| +$A | NTRL | HDMA line counter |
