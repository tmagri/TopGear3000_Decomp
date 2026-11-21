# Setup Guide — Top Gear 3000 Recomp

## 1. Obtaining a Legal ROM

You must own a physical copy of **Top Gear 3000 (USA)** (SNES cartridge).

Dump the ROM from your cartridge using:
- [Retrode 2](https://www.retrode.com) (USB SNES cartridge reader)
- [sd2snes / FXPAK Pro](https://sd2snes.de) with backup software
- [GB Operator](https://www.epilogue.co) (not for SNES — for reference only)

Place the resulting `.sfc` file at:
```
baserom/baserom.sfc
```

Verify it matches the expected hash:
```bash
python3 tools/verify_rom.py
```

Expected:
- **SHA-1:** `058aadf1ee719cb9e0c7333e665797f990a6381d`
- **MD5:** `23eaa07e3f3315fa43f4b4d94ec97a7b`
- **Size:** 1,048,576 bytes (1MB)

## 2. Installing Build Tools

```bash
bash scripts/setup_tools.sh
```

### Required

| Tool | Purpose | Install |
|---|---|---|
| `python3` | Scripts, MCP server | Included on macOS |
| `asar` | 65816 assembler | [GitHub releases](https://github.com/RPGHacker/asar/releases) |

### Optional (for MCP / emulator work)

| Tool | Purpose | Install |
|---|---|---|
| Mesen (MesenCE) | SNES emulator with Lua debug | `brew install --cask mesen` |
| Node.js >= 18 | For `mcp-snes` simple setup | [nodejs.org](https://nodejs.org) |
| `aiohttp` | Python MCP HTTP transport | `pip3 install aiohttp` |

## 3. Recompiling ROM regions

Banks are recompiled one address range at a time, and every range is proved
byte-exact before it is committed:

```bash
# see which call sites target a range (seed candidates)
python3 tools/recomp.py --bank 00 --start 89DB --end FFC0 --scan

# emit source, reassemble it, and byte-compare against the ROM
python3 tools/recomp.py --bank 00 --start 8373 --end 8807 \
    --seed 8373:16/16 --auto-seeds --verify \
    --out src/asm/bank00/ppu_dma_render.asm

# or through make
make recomp BANK=00 START=8373 END=8807 SEED=8373:16/16 OUT=src/asm/bank00/x.asm
make recomp-check      # re-verify every slice already checked in
```

`tools/disasm65816.py` is only a linear dumper for spot checks (`make disasm`).
It does **not** recurse through JSR/JSL and does **not** write files, so it
cannot produce the bank sources. `tools/recomp.py` does: recursive descent from
explicit entry points, M/X width tracking, labels on real instruction starts,
`db` runs for tables and graphics, and an `assert pc() == end` guard.

Read what it emits. A guessed width can reassemble perfectly while an operand
reads oddly; the bytes must stay, the annotation should be corrected.

## 4. Building (once source is annotated)

```bash
make        # build + verify SHA-1
make verify # verify only
```

## 5. MCP Server for Agent Analysis

See [`../agents.md`](../agents.md) for the full guide.

Quick start:
```bash
# Option A: mcp-snes (easiest, no emulator install)
npm install -g mcp-snes
mcp-snes --stdio --rom baserom/baserom.sfc

# Option B: Mesen + Python bridge
make mcp   # starts server.py on :9876
# Then load mcp_server/lua/bridge.lua in Mesen's Script Window
```
