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
│   ├── bankmap.py          ← Whole-ROM code map: vectors -> call graph -> jump tables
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

# 5. Rebuild the whole-ROM code map and every bank slice, then SHA-1
make codemap

# 6. Build the whole ROM from source
make

# 7. Verify output matches original
make verify
```

---

## Current State

| Bank | Code bytes | Data bytes | Verified |
|---|---|---|---|
| `$00` | 19,615 (60%) | 13,153 | ✅ byte-exact |
| `$01` | 11,179 (34%) | 21,589 | ✅ byte-exact |
| `$02` | 28,734 (88%) | 4,034 | ✅ byte-exact |
| `$03` | 15,677 (48%) | 17,091 | ✅ byte-exact |
| `$04` | 629 (2%) | 32,139 | ✅ byte-exact |
| `$05` | 18,218 (56%) | 14,550 | ✅ byte-exact |
| `$06` | 1,703 (5%) | 31,065 | ✅ byte-exact |
| `$0A` | 11,547 (35%) | 21,221 | ✅ byte-exact |
| `$07`-$1F (rest) | 0 | 32,768 each | ✅ byte-exact |

Every bank now assembles from `src/asm/`, and `make` matches the original
SHA-1 `058aadf1ee719cb9e0c7333e665797f990a6381d`. 107,302 of the ROM's
1,048,576 bytes are decoded as instructions; the rest is tables, text, graphics
and the DSP-4 program, and is emitted as `db` runs so the bytes stay exact.

Three tools made this:

* `tools/recomp.py` — one region at a time, recursive descent from explicit
  entry points, used for bank `$00`'s annotated slices.
* `tools/bankmap.py` — the whole ROM at once: descent from the executed entry
  points in `data/trace_seeds.txt`, then from the hardware vectors, then from
  every call site anywhere in the ROM, then from every `JMP (abs,X)` dispatch
  table, iterated to a fixed point — and finally the executed bytes of
  `data/trace_widths.txt` are inserted. It writes `build/codemap/bankNN.json`
  and emits `src/asm/bankNN/bankNN_code.asm`.
* `tools/tracecheck.py` — compares the map with what a real emulator run
  executed (below).

### Ground truth: execution traces

Static analysis cannot prove what is code, so the map is checked against
**Mesen 2 code/data logs** recorded headlessly (`make trace`, about 2 minutes):
20,000 frames of attract mode, and 14,000 frames through the menus into a
race. Mesen marks every byte of every instruction the CPU actually executed,
with the M/X widths it had there. That is ground truth in one direction:
executed bytes the map calls data are certainly wrong; map code that was not
executed is merely untested.

| | executed bytes covered by the map | misaligned | wrong width |
|---|---|---|---|
| call graph only (`--baseline`) | 78.9% of 70,718 | 1 | 1 |
| trace seeds only | 97.2% of 70,718 | 1 | 1 |
| trace seeds + traced widths | **100%** of 70,718 | 0 | 0 |
| the same map, one bank's trace input withheld | 80.3% of 70,585 | 0 | 0 |

The last row is the honest one. 100% is in-sample: the map is scored on the
same log it was built from, and inserting executed bytes can only raise that
number. Withholding one bank's seeds *and* widths and scoring that bank gives
80.3% — that is what the method can do on gameplay nobody recorded, and it is
the figure to compare against `--baseline` (78.9%) when deciding whether a new
recording is worth making.

`make trace-check` prints this per bank. Inputs from the logs:

* `data/trace_seeds.txt` — the jump targets and subroutine entries Mesen saw
  executed, with their traced widths.
* `data/trace_widths.txt` — the M/X widths of **all 70,723 executed bytes**.

Three mechanisms consume them, and each exists because the one before it left
a proven error behind:

1. **Traced entry points are offered before the vectors.** They used to be
   offered after, so `Bank.offer()` refused any that landed inside code the
   reset vector had already claimed. Offer them first and a fact that lands
   inside an inferred instruction disproves it, which is how `$00:B66D`
   stopped being a 16-bit `CMP` the CPU never ran.
2. **A traced width overrides the descended one.** `Region.known` holds the
   proved widths, so a walk that crosses such an address decodes it the way
   the CPU did, whatever its own `REP`/`SEP` chain inferred. This fixed the
   `$00:B66D` / `$B670` misalignment.
3. **Executed bytes are inserted last** (`Bank.assume` + `traced_partition`).
   A run of executed bytes is only accepted when it tiles exactly with
   instructions at the traced widths, so a boundary is never guessed. This is
   applied after the descent, never before: an executed byte is certainly
   code, a byte no recording reached is not certainly data.

What that changed against the previous commit: +235 instructions in bank `$01`,
+194 in `$02`, +78 in `$05`, +231 in `$06`, and in bank `$00` three
instructions replaced by the traced ones — nothing lost.

What the trace says about the earlier yardstick: the bank `$00` "oracle" (the
`recomp.py --auto-seeds` slices, which seed from any `20 xx xx` byte
pattern) claims 4,866 code bytes the map does not — **1** of them ever
executed — and it misses 2,484 executed bytes. It is retired as a measure.

Dispatch tables are never decoded as code. `call_targets()` skips the
operand of `JMP (abs)` / `JMP (abs,X)` / `JML [abs]` (it is where the pointer
lives), and `bounded_table()` ends a table at the lowest entry that points
above it. Before this, every table was also decoded as instructions (336
bytes ROM-wide, e.g. `$00:9EEA` read as `AND`), and a garbage entry `$93B9`
pulled in 1,160 bytes of code; the trace confirms none of it ever runs.

Two asar traps that a trace-driven map walks into, both now handled in
`tools/recomp.py`:

* **A numeric relative branch is silently wrong.** `BCS $BF44` inside bank
  `$02` assembles a displacement of `$44`, not `$02`, with no error — the
  slice stops being byte-exact. `emit()` now labels *every* branch target that
  is an instruction start, including ones inserted from the trace.
* **`assert pc() == $018000 + 32768`** is read as a bank increment, not
  arithmetic.

Still open:

* bank `$06` is 5% covered: the executed block at `$DD85-$E3xx` is in, but
  the rest of that bank never ran in these recordings.
* no confirmed race yet — the scripted menus stop at the championship screen,
  so race code is probably under-traced. `$01` covers 93% of what ran and
  `$02` 99%, but both banks are executed from top to bottom in a race and
  are far from fully mapped.
* banks `$04`, `$06`, `$07`-$1F are still almost entirely data — nothing in
  the call graph or the recordings reaches them, so the DSP-4 program in
  particular is untouched.

A plain linear sweep also invents jump tables out of tile data — it "found" a
57-entry table at `$8064` in bank `$01` that is a repeating `$E7CE` pattern
table. That is why the map is descent-driven and why a candidate entry point
must parse cleanly on its own path before anything reachable from it is
accepted.

### What is in bank `$01`

Bank `$01` is the part-shop and presentation bank. Four code regions came out
of the map, and the data between them is now labelled by what it obviously is:

| Range | Bytes | Content |
|---|---|---|
| `$80D0-$8A49` | 2,426 | Boot/init helper chain (unrolled `ASL`/`LSR`/`ROR` bit loops); reached from `$00:89D1` |
| `$DBAC-$E702` | 2,902 | Text/graphics drawing for the shop and the intro; heavy `STA` of long-addressed VRAM writes |
| `$F887-$FDED` | 1,383 | Shop logic; 8-entry dispatch table at `$F876` |
| `$ADAD-$AE24`, `$A305` | 145 | Small utilities, one `JSL` into bank `$1D` |
| `$8A4A-$A304`, `$AE25-$DBAB` | 18,000 | Tile, palette and layout data |
| `$B100-$BC00` | — | Part-shop text: armor, gearboxes, tires, engines (`Cyber Space III`, `FT8 Pulse 290 bhp`, `Max revs 5500 rpm`) |
| `$D4C3-$D66D` | — | Result strings: `DID NOT FINISH`, `FAILED TO QUALIFY`, `SECRET BONUS A`-`E` |
| `$D753-$D98A` | — | The intro story text ("Once every millennium, one of the greatest events in the galaxy begins…") |

`$C16B` holds `ABCDEFGHIJKLMNOPQRSTUVWXYZ!. ` — the same character-remap layout
bank `$00`'s string renderer uses, which is a good cross-check that the two
banks talk to each other through the expected table format.

---

## Contributing

1. Fork → branch → PR. All decompiled labels must be matched or manually confirmed.
2. No ROM bytes in commits — use `tools/verify_rom.py` to gate merges.
3. See [`agents.md`](agents.md) for AI-assisted reverse engineering workflow.

---

## Legal

This project contains **no copyrighted data** from the game. All assembly source is original work produced through reverse engineering for interoperability purposes. Top Gear 3000 is © 1995 Gremlin Interactive / Kemco.
