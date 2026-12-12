# Agents Guide — Top Gear 3000 Recomp

This document is the primary reference for **local AI models** (Ollama, LM Studio, llama.cpp, etc.) and agent frameworks to:

1. **Set up an MCP server** connected to a SNES emulator
2. **Introspect and control** Top Gear 3000 at runtime
3. **Assist with disassembly** and labelling

---

## Table of Contents

- [What is MCP?](#what-is-mcp)
- [Recommended Emulators](#recommended-emulators)
- [MCP Server Setup](#mcp-server-setup)
  - [Option A: mcp-snes (simplest)](#option-a-mcp-snes-simplest)
  - [Option B: Mesen + bridge.lua (recommended)](#option-b-mesen--bridgelua-recommended)
  - [Option C: BizHawk + Lua](#option-c-bizhawk--lua)
- [MCP Tools Reference](#mcp-tools-reference)
- [Memory Map for Agents](#memory-map-for-agents)
- [DSP-4 Protocol for Agents](#dsp-4-protocol-for-agents)
- [Agent Workflow: Game Analysis](#agent-workflow-game-analysis)
  - [Simple Trace Runner CLI (For All Agents & Models)](#simple-trace-runner-cli-for-all-agents--models)
- [Local Model Configuration](#local-model-configuration)
- [Known RAM Addresses](#known-ram-addresses)
- [Glossary](#glossary)

---

## What is MCP?

**Model Context Protocol (MCP)** is an open standard (by Anthropic) that lets AI models call tools exposed by a local server over JSON-RPC (stdio or SSE). The pattern here:

```
Local Model (Ollama/LM Studio)
      │  MCP JSON-RPC (stdio / HTTP SSE)
      ▼
mcp_server/server.py  ←──────────────┐
      │  TCP socket / IPC             │
      ▼                               │
bridge.lua (inside Mesen)         reads back
      │  Mesen Lua API               memory, PPU, state
      ▼
SNES Core (running Top Gear 3000)
```

---

## Recommended Emulators

| Emulator | Platform | DSP-4 Support | Debug API | MCP-ready |
|---|---|---|---|---|
| **Mesen** (MesenCE) | Win/Mac/Linux | ✅ Full | Lua, C++ | ✅ Best |
| **BizHawk** | Win/Linux | ✅ Full | Lua, C# | ✅ Good |
| **mcp-snes** (Node/WASM) | Any | ✅ HLE | Built-in | ✅ Easiest |
| bsnes-plus | Win/Linux | ✅ Cycle-accurate | Custom | ⚠️ No MCP |
| Snes9x | Any | ✅ | Lua (fork) | ⚠️ Limited |

> **For this project: use Mesen (MesenCE) or mcp-snes.**
> Top Gear 3000 requires DSP-4 support. All recommended emulators include the `dsp4.bin` microcode or HLE equivalents.

---

## MCP Server Setup

### Option A: mcp-snes (simplest)

> Uses an embedded WASM SNES core — no emulator install needed.

```bash
# Prerequisites: Node.js >= 18
npm install -g mcp-snes

# Start MCP server (stdio mode — compatible with Ollama/LM Studio tool calling)
mcp-snes --stdio --rom baserom/baserom.sfc
```

Configure your local model client to connect via stdio:
```json
{
  "mcpServers": {
    "snes": {
      "command": "mcp-snes",
      "args": ["--stdio", "--rom", "/path/to/TopGear3000/baserom/baserom.sfc"]
    }
  }
}
```

---

### Option B: Mesen + bridge.lua (recommended)

Provides the richest debug surface: CDL (Code/Data Logger), breakpoints, PPU tile dumps, cycle-accurate memory reads.

#### Step 1 — Install Mesen

```bash
# macOS (via Homebrew)
brew install --cask mesen

# Or download from: https://www.mesen.ca
# Or build MesenCE: https://github.com/SourMesen/Mesen2
```

#### Step 2 — Start the MCP server bridge

```bash
cd mcp_server
pip install -r python/requirements.txt
python3 server.py --port 9876
```

#### Step 3 — Load bridge.lua in Mesen

1. Open Mesen → `Tools → Script Window`
2. Load `mcp_server/lua/bridge.lua`
3. Click **Run** — you will see `[MCP Bridge] Listening on :9877`

#### Step 4 — Load the ROM

```
File → Open → baserom/baserom.sfc
```

The MCP server auto-detects the Lua bridge connection. Your model can now call tools.

#### Step 5 — Connect your local model

For **Ollama** with tool-calling support (llama3.1, mistral-nemo, etc.):

```json
// ~/.ollama/mcp.json  (or your client's MCP config)
{
  "mcpServers": {
    "topgear3000": {
      "url": "http://localhost:9876/sse",
      "transport": "sse"
    }
  }
}
```

For **LM Studio** (v0.3.6+):
- Open Settings → Developer → MCP Servers → Add
- Transport: `SSE`
- URL: `http://localhost:9876/sse`

For **llama.cpp** / **Jan** / **AnythingLLM**:
- Set MCP transport to `stdio`, command: `python3 mcp_server/server.py --stdio`

---

### Option C: BizHawk + Lua

```bash
# Download BizHawk >= 2.9
# https://tasvideos.org/BizHawk

# Start BizHawk with the SNES core (Faust/BSNES)
# Load mcp_server/lua/bridge.lua via Tools → Lua Console
```

BizHawk exposes memory domains: `WRAM`, `ROM`, `VRAM`, `OAM`, `CGRAM`, `ARAM`.

---

## MCP Tools Reference

Once connected, the following tools are available to your model:

### Emulator Control

| Tool | Description | Parameters |
|---|---|---|
| `emu_load_rom` | Load/reload the ROM | `rom_path: str` |
| `emu_reset` | Soft reset the SNES | — |
| `emu_pause` | Pause emulation | — |
| `emu_resume` | Resume emulation | — |
| `emu_step_frame` | Advance exactly N frames | `frames: int = 1` |
| `emu_step_cpu` | Step N CPU instructions | `steps: int = 1` |
| `emu_get_state` | Get current CPU register state | — |
| `emu_screenshot` | Capture current framebuffer (PNG base64) | — |
| `emu_save_state` | Save state to slot | `slot: int` |
| `emu_load_state` | Load state from slot | `slot: int` |

### Memory Access

| Tool | Description | Parameters |
|---|---|---|
| `mem_read_byte` | Read 1 byte from CPU address | `address: int` |
| `mem_read_word` | Read 2 bytes (little-endian) | `address: int` |
| `mem_read_long` | Read 3 bytes (24-bit) | `address: int` |
| `mem_read_range` | Read N bytes from address | `address: int, length: int` |
| `mem_write_byte` | Write 1 byte (for testing/patching) | `address: int, value: int` |
| `mem_write_range` | Write multiple bytes | `address: int, data: list[int]` |
| `mem_read_wram` | Read from WRAM offset directly | `offset: int, length: int` |
| `mem_search` | Search WRAM for byte pattern | `pattern: list[int]` |

### CPU & Registers

| Tool | Description | Returns |
|---|---|---|
| `cpu_get_registers` | A, X, Y, S, D, DB, PB, PC, P flags | `dict` |
| `cpu_set_pc` | Force PC to address | `bank: int, addr: int` |
| `cpu_add_breakpoint` | Break on execute/read/write | `address: int, type: str` |
| `cpu_remove_breakpoint` | Remove breakpoint | `id: int` |
| `cpu_get_call_stack` | Current call stack | `list[dict]` |

### Disassembly

| Tool | Description | Parameters |
|---|---|---|
| `disasm_at` | Disassemble N instructions at address | `address: int, count: int = 20` |
| `disasm_range` | Disassemble entire address range | `start: int, end: int` |
| `disasm_function` | Disassemble until RTS/RTL/RTI | `start: int` |
| `cdl_get_flags` | Get CDL (Code/Data Log) byte flags | `start: int, length: int` |
| `cdl_export` | Export CDL to file | `path: str` |

### PPU / Graphics

| Tool | Description | Parameters |
|---|---|---|
| `ppu_read_vram` | Read VRAM bytes | `address: int, length: int` |
| `ppu_read_oam` | Read OAM sprite table | — |
| `ppu_read_cgram` | Read palette (CGRAM) | — |
| `ppu_dump_tiles` | Export tileset as PNG | `path: str` |
| `ppu_get_mode` | Get current PPU BG mode | — |

### DSP-4 Specific

| Tool | Description | Parameters |
|---|---|---|
| `dsp4_read_dr` | Read DSP-4 Data Register | — |
| `dsp4_write_dr` | Write to DSP-4 Data Register | `value: int` |
| `dsp4_read_sr` | Read DSP-4 Status Register | — |
| `dsp4_get_last_command` | Get last opcode sent to DSP-4 | — |
| `dsp4_trace_enable` | Log all DSP-4 I/O to file | `path: str` |

### Input

| Tool | Description | Parameters |
|---|---|---|
| `input_press` | Hold buttons for N frames | `buttons: list[str], frames: int` |
| `input_release` | Release all buttons | — |
| `input_tap` | Tap button (1 frame press) | `button: str` |

**Button names:** `up`, `down`, `left`, `right`, `a`, `b`, `x`, `y`, `l`, `r`, `start`, `select`

---

## Memory Map for Agents

### LoROM Address Translation

```
CPU Address $BB:AAAA → File Offset
  Bank $00–$3F: file = (bank * 0x8000) + (addr - 0x8000)   [ROM, slow]
  Bank $80–$BF: file = ((bank-$80) * 0x8000) + (addr - 0x8000) [ROM, fast]
  Bank $7E–$7F: WRAM ($7E:0000–$7F:FFFF, 128KB)
  Bank $00–$3F addr $0000–$1FFF: WRAM mirror ($7E:0000–$7E:1FFF)
  Bank $00–$3F addr $2000–$7FFF: I/O registers, DSP-4
```

### Key Address Regions

| CPU Range | Description |
|---|---|
| `$00:$0000–$1FFF` | WRAM mirror (low page — stack, zp) |
| `$00:$2100–$213F` | PPU registers (INIDISP, BGMODE, etc.) |
| `$00:$2140–$2143` | APU (SPC700) communication ports |
| `$00:$2180–$2183` | WRAM access registers (WMDATA/WMADD) |
| `$30:$8000` | **DSP-4 Data Register** — word-wide I/O (`STA.l $308000` / `LDA.l $308000`, or `STA $8000` with `DB=$30`). NOT at $00:$3000 despite what many DSP-4 references claim. |
| `$30:$C000` | **DSP-4 Status** — reads a fixed `$80` ("ready"). 53 `LDA $C000 : BPL` handshake loops in the ROM never branch because bit 7 is always set. A shim must return `$80` here or those sites hang. |
| `$00:$4000–$40FF` | Old-style joystick (not used directly) |
| `$00:$4200–$421F` | SNES IRQ/NMI/DMA control registers |
| `$00:$4300–$43FF` | DMA channel registers |
| `$00:$8000–$FFFF` | ROM bank $00 (FastROM mirror also at $80:$8000) |
| `$7E:$0000–$FFFF` | WRAM bank 1 (64KB) |
| `$7F:$0000–$FFFF` | WRAM bank 2 (64KB) |

---

## DSP-4 Protocol for Agents

The DSP-4 is accessed **only through the `$30:$8000` window**, in two
instruction forms. With M=16, one store appends a 16-bit word to the command
stream and one load pops a 16-bit result word:

* `STA.l $308000` / `LDA.l $308000` — 4-byte long addressing (11,932 sampled
  events).
* `STA $8000` / `LDA $8000` with `DB = $30` — 3-byte absolute addressing. **This
  is the majority form: 127,196 runtime events (89%).** Being a single 16-bit
  store, it presents the whole word to the port atomically rather than as two
  byte writes.

Do not assume every command word arrives as two separate byte writes — a shim
that only hooks the long form will mis-segment the stream for most of a race.
See `docs/hardware/dsp4.md` §6D.

**Status handshake.** There *is* a status port at `$30:$C000`. The window is
split by `DSP4_BOUNDARY = 0x4000`: offsets below it are the data register, and
offsets at or above it read back a fixed `$80`. So `LDA $C000` with `DB = $30`
returns `$80` — bit 7 set, "ready".

The ROM has **53** `LDA $C000 : BPL` spin loops (e.g. `$02:DEDF`, `$02:DF11`,
`$02:DF2F`, `$03:D006`, `$05:A68E`). Because the byte is always `$80`, none of
those branches are ever taken: the loops fall through on the first test. They are
a handshake that always succeeds, **not** a wait. A shim must return `$80` there
or the game hangs at those sites.

Separately, 140 of the 1,478 DSP-4 write sites do follow a write with `NOP NOP`
before reading, so the chip is expected to answer within a couple of cycles.

### DSP-4 Commands (verified against Snes9x HLE)

| Opcode | Phase-1 input | Description |
|---|---|---|
| `$0000` | 4 | 16×16 signed multiply |
| `$0001` | 44 | Single-player track projection |
| `$0003` | 0 | Single-player selection screen |
| `$0005` / `$0006` | 0 | Clear / transfer OAM state |
| `$0007` | 34 | Single-player track turnoff projection |
| `$0008` | 90 | Solid polygon projection |
| `$0009` | 14 | Sprite projection |
| `$000A` / `$000B` | 6 | Multi-player polygon / clip mode |
| `$000D` | 42 | Multi-player track projection |
| `$000E` | 0 | Multi-player selection screen |
| `$000F` | 46 | Track projection with lighting |
| `$0010` | 36 | Turnoff projection with lighting |
| `$0011` | 8 | Horizontal mapping |

(`$0002` and `$0004` are unused by the game and unimplemented by the firmware.)

### Access Pattern (agent-visible)

```asm
; Verified OP00 multiply helper (bank $01, $01:$8951)
LDA #$0000          ; command word $0000
STA.l $308000       ; append to DSP-4 command stream
LDA $18 : ASL
STA.l $308000       ; multiplier (ASL converts 1.15.0 -> 1.15.16)
LDA $1C
STA.l $308000       ; multiplicand
NOP : NOP           ; settle (this path polls no status)
LDA.l $308000       ; product low word
LDA.l $308000       ; product high word
```

Agents can trace this via `dsp4_trace_enable` or by watching `$308000` with
`cpu_add_breakpoint` on read/write. Driver code clusters live in banks `$01`,
`$02` (bulk), `$03`, and `$05` — see docs/hardware/dsp4.md §C for the inventory.

---

## Agent Workflow: Game Analysis

Use this step-by-step guide with your local model to systematically map the game.

### Phase 1 — Boot & Init

```
1. emu_load_rom(baserom/baserom.sfc)
2. emu_pause()
3. cpu_get_registers()         → record initial state at RESET=$8002
4. disasm_at(0x008002, 60)     → understand boot sequence
5. emu_step_frame(1)
6. mem_read_wram(0x0000, 256)  → capture initial WRAM state
```

### Phase 2 — Code/Data Logging

```
1. cdl_get_flags(0x000000, 0x100000)   → initial (all 0 = unknown)
2. emu_resume()
3. <play through menus, race, etc.>
4. emu_pause()
5. cdl_export("build/after_race.cdl")  → now code vs data is marked
6. disasm_range(0x000000, 0x100000)    → annotated by CDL flags
```

### Phase 3 — DSP-4 Reverse Engineering

```
1. dsp4_trace_enable("build/dsp4_trace.log")
2. emu_step_frame(300)                 → ~5 seconds of gameplay
3. <review dsp4_trace.log>
4. dsp4_get_last_command()
5. disasm_function(0x00<DSP4_CALL_SITE>)
```

### Phase 4 — WRAM Mapping

```
1. emu_save_state(0)
2. mem_read_wram(0x0000, 0x2000)      → baseline snapshot
3. input_press(["right"], 60)         → turn right
4. mem_read_wram(0x0000, 0x2000)      → compare → find car X/Y/speed
5. mem_search([<known_value>])        → cross-reference
```

### Phase 5 — Subroutine Labelling

```
For each identified function boundary:
  disasm_function(start_address)
  → provide to model with context (what triggered it, WRAM reads/writes)
  → model outputs .asm label + comment block
  → save to src/asm/bankXX/routines.asm
```

---

## Simple Trace Runner CLI (For All Agents & Models)

A single-command trace runner CLI is available at [`tools/trace/run_trace.py`](tools/trace/run_trace.py). It abstracts Mesen 2 execution, environment setup, and CDL log parsing so any agent (including lightweight or local models) can record execution traces without needing to configure emulator flags manually.

### Basic Usage

```bash
# Check current CDL code execution coverage
python3 tools/trace/run_trace.py --coverage

# List available recording modes
python3 tools/trace/run_trace.py --list

# Run a specific recording mode (e.g. single race or 2-player split screen)
python3 tools/trace/run_trace.py --mode race
python3 tools/trace/run_trace.py --mode twoplayer

# Run all standard recordings (attract, menus, race, shop, twoplayer)
python3 tools/trace/run_trace.py --mode standard

# Run the full championship autopilot (multi-race end-to-end playthrough)
python3 tools/trace/run_trace.py --mode championship
```

---

## Local Model Configuration

### Ollama (recommended for local)

Models with strong tool-calling for SNES analysis:

| Model | Size | Notes |
|---|---|---|
| `llama3.1:70b` | 40GB | Best reasoning for disassembly |
| `mistral-nemo:12b` | 7GB | Good balance, fast |
| `qwen2.5-coder:32b` | 20GB | Strong for assembly/hex analysis |
| `deepseek-coder-v2:16b` | 10GB | Good for structured code tasks |

```bash
# Pull and run with MCP
ollama pull qwen2.5-coder:32b
ollama run qwen2.5-coder:32b
```

### System Prompt for Agents

Include this context in your model's system prompt when doing SNES analysis:

```
You are a SNES reverse engineering assistant working on Top Gear 3000 (USA, 1995).

Hardware context:
- CPU: Ricoh 5A22 (65C816 core), LoROM FastROM mapping
- Coprocessor: NEC uPD7725 DSP-4 at $00:$3000-$3FFF
- ROM: 1MB at banks $00-$1F (slow) / $80-$9F (fast mirror)
- WRAM: 128KB at $7E:$0000-$7F:$FFFF
- RESET vector: $00:$8002
- NMI vector: $00:$8000

65816 addressing modes:
- REP #$30 → 16-bit A, X, Y
- SEP #$30 → 8-bit A, X, Y
- Always check M and X flags before interpreting operand widths
- JSL/RTL for cross-bank calls; JSR/RTS for same-bank

When disassembling, annotate:
- Register width changes (REP/SEP)
- DSP-4 access patterns
- DMA setup sequences
- NMI handler entry/exit
- SPC-700 communication sequences ($2140-$2143)
```

### LM Studio Configuration

```json
{
  "model": "qwen2.5-coder-32b-instruct",
  "temperature": 0.1,
  "tools": "auto",
  "mcp": {
    "servers": {
      "topgear": {
        "transport": "sse",
        "url": "http://localhost:9876/sse"
      }
    }
  }
}
```

---

## Known RAM Addresses

> 🚧 Work in progress — contribute via PR when you identify new addresses.

| WRAM Address | Size | Description | Confidence |
|---|---|---|---|
| `$7E:0000`–`$7E:00FF` | 256B | Zero-page mirror / Direct Page | High |
| `$7E:0100`–`$7E:01FF` | 256B | Stack (grows down from $01FF) | High |
| `$7E:????` | 2B | Player car X position | TBD |
| `$7E:????` | 2B | Player car Y/speed | TBD |
| `$7E:????` | 1B | Current lap number | TBD |
| `$7E:????` | 1B | Race position (1–8) | TBD |
| `$7E:????` | 2B | Race timer (frames) | TBD |

---

## Glossary

| Term | Meaning |
|---|---|
| **LoROM** | SNES memory mapping where ROM pages are 32KB, interleaved with I/O |
| **FastROM** | ROM accessed at 3.58 MHz (vs SlowROM at 2.68 MHz) |
| **DSP-4** | NEC uPD7725 math coprocessor used only by Top Gear 3000 |
| **CDL** | Code/Data Log — emulator flag per byte: code, data, or unknown |
| **NMI** | Non-Maskable Interrupt — fires every VBlank (~60 Hz) |
| **DMA** | Direct Memory Access — fast bulk memory copy hardware |
| **HDMA** | H-Blank DMA — per-scanline register updates (raster effects) |
| **SPC-700** | Sony audio CPU inside SNES — runs the sound driver |
| **MCP** | Model Context Protocol — open standard for AI ↔ tool communication |
| **WRAM** | Work RAM — 128KB main RAM of the SNES ($7E:0000–$7F:FFFF) |
| **DR** | Data Register — DSP-4 I/O register at $3000 |
| **SR** | Status Register — DSP-4 busy/ready flag at $3002 |
