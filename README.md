# Top Gear 3000 — Recompilation Project

> **⚠️ ROM NOT INCLUDED** — This repository contains no copyrighted ROM data. You must supply your own legally-owned copy of `Top Gear 3000 (USA).sfc` and place it at `baserom/baserom.sfc`. See [SETUP.md](docs/SETUP.md).

---

## Overview

A collaborative disassembly and recompilation project for **Top Gear 3000** (Gremlin Interactive / Kemco, 1995) for the Super Nintendo Entertainment System.

The long-term goal is a fully annotated, buildable 65816 assembly source that:
1. **Reassembles** byte-for-byte to the original ROM (verified via SHA-1).
2. Provides clean, documented source as a foundation for future mods, ports, and analysis.

---

## Hardware Facts

| Property | Value |
|---|---|
| Title | `TOP GEAR 3000` |
| Developer | Gremlin Interactive |
| Publisher | Kemco |
| Year | 1995 |
| Map Mode | `0x30` — **LoROM FastROM** |
| Coprocessor | **NEC uPD7725 DSP-4** *(only SNES game using DSP-4)* |
| ROM Size | 1 MB (1024 KB, 8 Mbit) |
| SRAM Size | None (password saves) |
| Country | USA (`0x01`) |
| Version | 1.0 |
| SHA-1 | `058aadf1ee719cb9e0c7333e665797f990a6381d` |
| MD5 | `23eaa07e3f3315fa43f4b4d94ec97a7b` |

### Interrupt Vectors

| Vector | Address | File Offset |
|---|---|---|
| RESET (native) | `$00:$8002` | `$000002` |
| NMI (native) | `$00:$8000` | `$000000` |
| IRQ (native) | `$00:$8004` | `$000004` |
| COP | `$00:$8000` | `$000000` |
| RESET (emul.) | `$00:$8002` | `$000002` |

### DSP-4 Memory Map

| CPU Address | Description |
|---|---|
| `$30:$8000` | DSP-4 Data Register — word-wide write (commands/params) and read (results), accessed with long addressing (`STA.l $308000`) |

> Verified by full-ROM scan: every DSP-4 access in the game is `STA.l`/`LDA.l`/`CMP.l $308000`
> (~630 sites across banks `$00`/`$01`/`$02`/`$03`/`$05`). The `$00:$3000-$3FFF` window
> sometimes quoted for DSP-4 carts is **not used** by this game. See
> [docs/hardware/dsp4.md](docs/hardware/dsp4.md) and [reference/dsp4_protocol.md](reference/dsp4_protocol.md).

---

## Project Structure

```
TopGear3000/
├── README.md               ← This file
├── agents.md               ← Agent/LLM guide: MCP server + emulator setup
├── Makefile                ← Build system (verify → disasm → assemble → check)
├── baserom/
│   └── .gitkeep            ← Place baserom.sfc HERE (not committed)
├── src/
│   ├── asm/
│   │   ├── header.asm      ← SNES internal header + vectors
│   │   ├── main.asm        ← Root include / build entry point
│   │   ├── bank00/         ← Bank $00/$80: boot, init, NMI, IRQ handlers
│   │   ├── bank01/         ← Bank $01/$81: game logic
│   │   ├── bank02/         ← Bank $02/$82: ...
│   │   ├── ...
│   │   └── bankSPC/        ← SPC-700 audio driver
│   └── dsp4/
│       ├── dsp4_hle.asm    ← DSP-4 High-Level Emulation stubs
├── tools/
│   ├── recomp.py           ← Region recompiler: descent + asar emitter + byte check
│   ├── disasm65816.py      ← Linear dumper (spot checks only, no recursion)
│   ├── verify_rom.py       ← SHA-1 + checksum validator
│   ├── extract_spc.py      ← Dump SPC700 audio data
│   └── gen_header.py       ← Regenerate SNES header bytes
├── mcp_server/
│   ├── server.py           ← Python MCP server for emulator control
│   ├── lua/
│   │   └── bridge.lua      ← Mesen/BizHawk Lua bridge script
│   └── python/
│       └── requirements.txt
├── docs/
│   ├── SETUP.md            ← How to get baserom + build toolchain
│   ├── hardware/
│   │   ├── dsp4.md         ← DSP-4 chip reference
│   │   └── snes_cpu.md     ← 65816 quick reference
│   ├── memory_map/
│   │   ├── lorom_map.md    ← Full LoROM address map
│   │   ├── wram_map.md     ← WRAM ($7E:0000–$7F:FFFF) annotations
│   │   └── vram_map.md     ← VRAM layout notes
│   └── subroutines/
│       └── index.md        ← Known subroutine catalogue
├── reference/
│   ├── 65816_opcodes.md    ← Full 65816 opcode table
│   ├── snes_registers.md   ← All SNES hardware register addresses
│   └── dsp4_protocol.md    ← DSP-4 command protocol reference
├── scripts/
│   └── setup_tools.sh      ← Install asar, python deps, etc.
└── build/                  ← Generated files (gitignored)
```

---

## Quickstart

```bash
# 1. Place your ROM
cp "Top Gear 3000 (USA).sfc" baserom/baserom.sfc

# 2. Install tools
bash scripts/setup_tools.sh

# 3. Verify ROM integrity
python3 tools/verify_rom.py

# 4. Recompile a region and prove it byte-exact
python3 tools/recomp.py --bank 00 --start 8373 --end 8807 \
    --seed 8373:16/16 --auto-seeds --verify

# 5. Build the whole ROM from source
make

# 6. Verify output matches original
make verify
```

---

## Current State

| Bank | Source coverage | Verified |
|---|---|---|
| `$00` | `$8000-$FFFF` complete — boot, PPU/DMA library, main engine, header | ✅ byte-exact |

Bank `$00` was the first bank recompiled end to end: `$8000-$8372` (boot and
system subroutines), `$8373-$8806` (PPU/DMA helpers, OAM renderer, number and
string formatters, division, PRNG), `$8807-$89DA` (NMI and IRQ handlers) and
`$89DB-$FFBF` (main game engine, 8,837 instructions), plus the header and
vectors. `make` reassembles to the original SHA-1; `make recomp-check`
re-proves both generated slices on demand.

---

## Contributing

1. Fork → branch → PR. All decompiled labels must be matched or manually confirmed.
2. No ROM bytes in commits — use `tools/verify_rom.py` to gate merges.
3. See [`agents.md`](agents.md) for AI-assisted reverse engineering workflow.

---

## Legal

This project contains **no copyrighted data** from the game. All assembly source is original work produced through reverse engineering for interoperability purposes. Top Gear 3000 is © 1995 Gremlin Interactive / Kemco.
