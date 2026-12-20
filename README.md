# Top Gear 3000 — Decompilation Project

> **⚠️ ROM NOT INCLUDED** — This repository contains no ROM data **and no disassembly of it**. The annotated assembly under `src/asm/` is *generated locally from your own ROM* (`make generate-src`); it is deliberately not stored here. You must supply your own legally-owned copy of `Top Gear 3000 (USA).sfc` and place it at `baserom/baserom.sfc`. See [SETUP.md](docs/SETUP.md).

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
| Version | 1.0.1 |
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
│   └── asm/
│       ├── main.asm        ← Root include / build entry point
│       ├── header.asm      ← SNES internal header + vectors
│       ├── bank00/bank00.asm ← include wrapper for the generated bank $00 slices
│       ├── bankNN/bankNN.asm ← per-bank wrappers (generated *_code.asm / incbin of your ROM)
│       └── …               ← GENERATED from your ROM by `make generate-src` (git-ignored):
│                              bank00/{init,subroutines,ppu_dma_render,interrupts,engine}.asm
│                              bank{01-06,0A}/bankNN_code.asm
├── tools/
│   ├── recomp.py           ← Region recompiler: descent + asar emitter + byte check
│   ├── bankmap.py          ← Whole-ROM code map: vectors -> call graph -> jump tables
│   ├── disasm65816.py      ← Linear dumper (spot checks only, no recursion)
│   ├── verify_rom.py       ← SHA-1 + checksum validator
│   ├── extract_spc.py      ← Dump SPC700 audio data
│   ├── gen_header.py       ← Regenerate SNES header bytes
│   └── PasswordGenerator/  ← C# password codec + CLI + Avalonia GUI + MCP server (see §Password)
├── mcp_server/
│   ├── server.py           ← Python MCP server for emulator control
│   ├── lua/
│   │   └── bridge.lua      ← Mesen/BizHawk Lua bridge script
│   └── python/
│       └── requirements.txt
├── docs/
│   ├── SETUP.md            ← How to get baserom + build toolchain
│   ├── game_systems/
│   │   ├── password_system.md ← Password encoding, checksum & cheat codes
│   │   ├── bonus_credits.md ← Bonus credits calculation reference
│   │   └── bonus_systems.md ← Prize/qualification/hidden-award tables & pickup list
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
# 1. Place your ROM (never committed: baserom/ is git-ignored)
cp "Top Gear 3000 (USA).sfc" baserom/baserom.sfc

# 2. Install tools (asar, python deps)
bash scripts/setup_tools.sh

# 3. Verify ROM integrity (size + SHA-1)
python3 tools/verify_rom.py

# 4. Generate the annotated source from YOUR ROM. It is not stored in this repo.
#    Every slice is assembled and byte-compared with the ROM as it is emitted.
make generate-src

# 5. Build the whole ROM from that source and verify the SHA-1
make
make verify

# Optional: recompile a single region and prove it byte-exact
python3 tools/recomp.py --bank 00 --start 8373 --end 8807 \
    --seed 8373:16/16 --auto-seeds --verify

# Optional: rebuild the whole-ROM code map and every bank slice, then SHA-1
make codemap
```

`make` / `make verify` call the generator automatically when `src/asm` has not
been generated yet, so steps 4–5 can be a single `make verify`.

### What is not in this repository

| Not included | Why | How to get it |
|---|---|---|
| The game ROM | copyrighted | your own dump → `baserom/baserom.sfc` |
| `src/asm/**` annotated disassembly | it reproduces the game's code and data | `make generate-src` (uses `tools/recomp.py`, `tools/bankmap.py` and the address lists in `data/trace_*.txt`) |
| `data/trace_wram/*.wram.gz` | recordings of the game's memory | record them yourself with Mesen 2: `make trace`, then `make wram-check` |

The address lists in `data/` (`trace_seeds.txt`, `trace_widths.txt`,
`trace_data.txt`) are measurements of *which* addresses execute, not ROM bytes.

---

## Password Generator

A cross-platform C# tool that generates and decodes the game's passwords —
stage (12 championship systems Merak→Kraz, or raw race index), **money in real
dollars (the game shows exactly what you type)**, paint colour (1–7),
**difficulty (Easy/Medium/Hard — carried in `$7E:03DC` bits 8–9)**, part levels
(engine/gearbox/tires/armor/boost 0–5 = LV.1–LV.6 on stock, or 0–7 = LV.1–LV.8
for the SA-1 Edition Upgrades builds) and the owned special items
(Jump / Attractor / Warp / Infra-red / White out). Car model is **not** carried
(the game asks on the car-select screen). The codec accepts **both** password
forms: the game's own **19-character barcode** (what the screen prints) and the
full 21-character form — they are the same bits, the 21-char form just spells
out two always-zero pad symbols. The codec is a line-for-line port of the
game's own bank `$0A` routines, verified against the ROM tables and the three
published world-of-nintendo codes by a 124-check self-test battery.
Values are clamped to the game's own legal ranges (parts LV.1–LV.6 on stock,
LV.1–LV.8 with SA-1 Edition Upgrades, paint
1–7) so a password can never produce the glitched-car / cannot-accelerate
state that out-of-range values cause. Money is stored as thousands-of-dollars
under a 16-bit XOR key word (`$ABDF`) and displayed ×1000 — so typing 5000000
gives exactly $5,000,000 in the shop (proven against six in-game readings).
Full algorithm spec
(field table, XOR key, checksum, the all-B password decoded, cheat keywords):
[docs/game_systems/password_system.md](docs/game_systems/password_system.md).

```bash
make password        # build + self-test (124 checks) + cheat list
make password-guitest  # headless Avalonia GUI test (34 checks)

# Generate: system 5, $6,000,000, max parts, all owned items
make password-gen ARGS="--planet 5 --credits 6000000 --engine 5 --gearbox 5 \
     --tires 5 --armor 5 --boost 5 --paint 4 --owned all --diff 2"

# Decode any password — 19-char game barcode or 21-char full form
# (also prints the secret keywords when given one)
dotnet run --project tools/PasswordGenerator -- decode "BBBB BBBB BBBB BBBB BBBB B"
dotnet run --project tools/PasswordGenerator -- decode "0MDW 3FJ6 R3ZT MR16 L58"

# Open the GUI — system picker, players 1/2, difficulty picker, part levels
# (incl. Boost), paint colours 1-7, owned-item checkboxes, green/red checksum
# verdict, cheat list. Defaults are playable: Merak (system 1), 1P, Easy,
# stock parts, $0.
make password-gui

# Single self-contained binary (no .NET install needed on the target)
make password-publish                # osx-arm64: binary + Tg3kPassword.app bundle
make password-publish RID=linux-x64  # linux single binary
make password-publish RID=win-x64    # windows single binary
```

The published Mac app lands at
`tools/PasswordGenerator/bin/Release/net10.0/osx-arm64/publish/Tg3kPassword.app`
— double-clickable, dark-themed, checkered-flag icon. VS Code: **Terminal ▸
Run Task…** for one-click build/test/GUI/publish of the tool.

`gen` takes `--planet 1-12`, `--race 0-46` (raw `$7E:0444` index),
`--credits 0-8191000` (real dollars),
`--diff 0-2` (Easy/Medium/Hard), `--players 1|2` (2 encodes `$03DC` bits 0+5 `$021`,
the game's own 2-player flag), `--engine/--gearbox/--tires/--armor/--boost 0-7`
(0–5 stock LV.1–LV.6; 6–7 = LV.7–LV.8 for SA-1 Edition Upgrades),
`--paint 1-7`, `--owned 0-31|all|none` (bit0 Jump, 1 Attractor, 2 Warp, 3
Infra-red, 4 White out), and the same with a `--p2-` prefix for player 2.
It also runs as an MCP stdio server (`dotnet run --project
tools/PasswordGenerator -- mcp`; tools `tg3k_generate`, `tg3k_decode`,
`tg3k_cheats`).

---

## Current State

| Bank | Code bytes | Data bytes | Verified |
|---|---|---|---|
| `$00` | 19,607 (60%) | 13,161 | ✅ byte-exact |
| `$01` | 11,179 (34%) | 21,589 | ✅ byte-exact |
| `$02` | 30,190 (92%) | 2,578 | ✅ byte-exact |
| `$03` | 15,613 (48%) | 17,155 | ✅ byte-exact |
| `$04` | 629 (2%) | 32,139 | ✅ byte-exact |
| `$05` | 18,218 (56%) | 14,550 | ✅ byte-exact |
| `$06` | 1,703 (5%) | 31,065 | ✅ byte-exact |
| `$0A` | 11,547 (35%) | 21,221 | ✅ byte-exact |
| `$07`-$1F (rest) | 0 | 32,768 each | ✅ byte-exact |

Every bank now assembles from `src/asm/`, and `make` matches the original
SHA-1 `058aadf1ee719cb9e0c7333e665797f990a6381d`. 108,686 of the ROM's
1,048,576 bytes (45,698 instructions) are decoded as code; the rest is tables,
text, graphics and the DSP-4 program, and is emitted as `db` runs so the bytes
stay exact.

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
  executed (below), and scores it out-of-sample (`--leave-one-out`).
* `tools/evalmap.py` — compares the map with bank `$00`'s independently
  written region decode, and uses the trace to say which side is wrong.

### Ground truth: execution traces

Static analysis cannot prove what is code, so the map is checked against
**Mesen 2 code/data logs** recorded headlessly (`make trace`, about 10 minutes):
20,000 frames of attract mode, 14,000 frames through the option screens,
16,000 frames of a championship race, 30,000 frames that run the whole
championship and then browse the Part Shop (`tools/trace/shop.lua` — the
between-race shop screen, whose idle/selection handler in bank `$0A
$B0AD-$B0D2` and a text-print path at `$B678-$B67E` no other recording
executes), and 12,000 frames of a 2-player VS-mode
race (`tools/trace/twoplayer.lua` — the VS-mode setup menu and its race code
live in bank `$0A $A500-$AE83`, which the other recordings never
execute). Mesen marks every byte of every instruction the CPU actually
executed, with the M/X widths it had there. That is ground truth in one
direction: executed bytes the map calls data are certainly wrong; map code
that was not executed is merely untested.

Recordings are **bit-reproducible**: `record.sh` passes
`--Snes.RamPowerOnState=AllZeros` because Mesen's default is to randomize
power-on RAM, and this game reads uninitialized WRAM during init and branches
on it — without the flag, every recording is a different run and
`make recomp-check` flaps between builds.

| | executed bytes covered by the map | misaligned | wrong width |
|---|---|---|---|
| call graph only (`--baseline`) | 75.2% of 78,415 | 1 | 1 |
| executed entry points only (`--no-widths`) | 96.9% of 78,415 | 0 | 0 |
| entry points + traced widths | 100% of 78,415 | 0 | 0 |
| leave one bank's trace input out (`make trace-honest`) | **76.9%** of 78,415 | 0 | 0 |

**Quote the 76.9%, not the 100%.** Both 100% figures are in-sample and
circular in the same way: executed bytes are inserted into the map before any
checker counts misses, so the map built from a trace covers that trace by
construction. `make trace-honest` rebuilds the whole map nine times, each
time withholding one bank's seeds *and* widths, and scores that bank — 91.3%
for `$00`, 64.2% `$01`, 91.7% `$02`, 77.2% `$03`, 68.2% `$05`, 29.4% `$06`,
52.3% `$0A`, 100% `$04` (160 executed bytes). That is what this method can do
on gameplay nobody recorded, and it is the number to compare with `--baseline`
(75.2%) when deciding whether another recording is worth making. The shipped-
source check below is in-sample too; its value is that it scores the bytes in
the build, not a parallel in-memory map, and that the false-code half of it is
not circular — a byte flagged data-only is a constraint the map must satisfy,
not a fact it was seeded with.

Bank `$06` is the weak spot and it is honest about why: 1,420 executed bytes,
most of them reached only from inside the bank, so with the bank's own seeds
removed the call graph has almost nothing to start from. Bank `$0A`'s out-of-
sample figure (52.7%) is the price of its code being menu-conditional: the
VS-mode routines only run in VS mode, so without that bank's seeds the call
graph never enters them. The two-player recording exists precisely to make the
*in-sample* gate cover that code, not to make the honest number look better.

The second measure is `make eval`, which scores the map against bank `$00`'s
slice-by-slice recompilation — a different descent written by a different
tool. It is **cross-tool agreement, not ground truth**, and it disagrees in
both directions:

| bank `$00` | map claims | agrees | fp | fn |
|---|---|---|---|---|
| against the reference decode | 19,607 B | 19,603 B (99.98% of claims) | 4 B | 4,996 B |

The reference decode *is* the shipped bank `$00` slices — **all five of them**
(`init`, `subroutines`, `ppu_dma_render`, `interrupts`, `engine`), since
`9fd1c0e` regenerating `engine.asm`. An earlier version of this score listed
only two of the five (`ppu_dma_render`, `engine`), so every map-code byte in
the boot block and the NMI/IRQ path — 1,249 B, of which the CPU executes
1,101 B — counted as "fp" *by construction*: the reference had no opinion
there, not a disagreement. With all five slices in, the real fp is
**4 bytes, none of them executed in any recording**: `$809E-$809F` (a `BRA`
the boot jumps over), `$89DA` (an `RTS` byte the NMI path skips), and `$EE0D`
(an `LDA`-shaped byte in data no trace has fetched). Those 4
bytes are the map's own honest risk; instruction-start agreement is 8,591 of
8,596 (99%).

On the 4,996 bytes the map calls data and the reference calls code: no
recording executed any of them either, so neither side has evidence. The
largest runs are `$A403-$A716` (788 B), `$982E-$9AC7` (666 B) and
`$BA6C-BC95` (554 B) — the reference reaches them through `--auto-seeds`
call patterns inside `db` runs, the same heuristic the retired oracle used —
and `$9052-$9EE9` holds 923 of them across several shorter runs. That is a
good argument for making a recording that reaches those parts of the game
rather than for loosening the plausibility test.

The third measure is the one that is actually gated. `make recomp-check`
finishes by scoring **the source the build contains** — every committed slice,
parsed from its `; $ADDR: byte ...` comments — against the trace:

```
total: 78,415/78,415 = 100.0% of executed bytes are code in the shipped source;
       0 instruction(s) contain bytes the trace never fetched as code; 0 split;
       0 width disagreement; 0 dispatch-table bytes inside instructions
```

Three independent measurements run there. An executed byte emitted as `db` is
a decode the CPU proved wrong. An instruction containing a byte Mesen
flagged as data and never as code cannot have been executed as that
instruction: it is either false code or a wrong boundary. That test found
`$00:$F224 SBC ($60)` sitting inside the dispatch table at `$F1E3`, and 34
instructions like it across the ROM; they are now emitted as data. The shop
recording added a second kind of catch: it fetched `$03:$F700-$F703` (the
`AF 00 80 30` operand pair of a never-executed DSP-4 handshake decode at
`$F6E1`) as *data* — a DMA source, by the read pattern — so the two
instructions overlapping it are now emitted as `db` too. The third
needs no trace at all: every `JMP/JSR ($nnnn,X)` operand in the shipped
source names a dispatch table, `bounded_table()` cuts it where it must end,
and no byte of that span may fall inside an instruction — the `$00:9EEA`
defect described below lived in bytes no recording ever fetched, so every
trace-based check was blind to it. Absence of execution is weak evidence — a
recording only covers one playthrough — so the data flag is used only to
*reject* a decode, never to make one.

`make trace-check` prints this per bank. Inputs from the logs:

* `data/trace_seeds.txt` — the jump targets and subroutine entries Mesen saw
  executed, with their traced widths (2,608 of them).
* `data/trace_widths.txt` — the M/X widths of **all 78,415 executed bytes**,
  run-length encoded (1,005 lines).
* `data/trace_data.txt` — the runs of bytes Mesen flagged as data and never as
  code. Used only to reject decodes, never to create them.

A doc citation is a claim too, so it is gated the same way. `make check-cites`
(part of `make all`) scans every `file.asm:line` reference in the docs and
requires that line to exist in the shipped source and to carry its
`; $ADDR: bytes` comment — a citation pointing at a blank line, a header, or a
line that no longer exists fails the build. It found the `$3E` row's stale
`engine.asm:9352-9355` reference; the dispatch is at `9703-9706`.

### Ground truth: WRAM sampling

The same recordings also capture what the game actually writes to work RAM.
`tools/trace/wram.lua` (loaded by every recording script when `TG_WRAM` is set)
dumps, at end of run, Mesen 2's per-byte **access counters** for all 128 KB —
write count, read count, last-write clock — plus a snapshot of
`$7E:0000-$7E:07FF` every 30 frames and a final full-WRAM value dump, into
`build/trace/<name>.wram`. Sampling is essentially free: a 16,000-frame race
took 53 s with it on vs 54 s off.

```
make wram-check        # record, then score every wram_map.md row
```

or, if the recordings are already on disk, score them directly:

```
python3 tools/wramcheck.py data/trace_wram/*.wram.gz --map docs/memory_map/wram_map.md
```

`make wram-check` runs `make trace`, gzips the four artifacts into
`data/trace_wram/`, and then scores every row of `docs/memory_map/wram_map.md`
against them (ACTIVE / WRITTEN / SILENT, with per-recording write counts and
snapshot value ranges), exporting the evidence table to `data/wram_activity.txt`.
Only the four recordings `record.sh` produces are scored — a leftover `smoke`
run in `build/trace/` is deliberately excluded. The committed artifacts are
`data/trace_wram/<name>.wram.gz` (~420 KB each); the raw `build/trace/*.wram`
are untracked, like the `.cdl` logs.

Two Mesen 2 quirks the sampler works around, both worth knowing:

* `emu.getAccessCounters` reads its arguments **swapped** in the current
  macOS build (`(memoryType, counterType)`, the opposite of the published
  source). The sampler probes both orders at startup and records the winning
  order in the artifact header, so a fixed future build fails loudly instead
  of silently.
* `emu.read` on `snesWorkRam` takes the **offset within the 128 KB**, not the
  CPU address — `read(0x7E0020, ...)` reads past the end and always returns 0.

First measured results: all 25 mapped rows are written in all four
recordings (0 SILENT); two rows were **wrong and are now corrected** —
`$7E:0020/22` are the joypad strobe's raw shift accumulators, not player
latches (`JOY3_HELD`/`JOY4_HELD` were misidentifications), and `$7E:003E` is
not a top-level scene index: it is a scene/phase step the `$F1E3` dispatch
indexes (it stays 0 across the twoplayer recording's scene changes, and the
race recording writes it only 680 times in 16,000 frames — it changes at
scene/phase boundaries, not every frame). See
`docs/memory_map/wram_map.md` for the per-row evidence.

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

The race recording matters most for bank `$02`: it took that bank from 88% to
92% and added 2,230 executed bytes the menu recordings never reach. The
two-player recording matters most for bank `$0A`: it adds 2,739 executed bytes
the other three recordings never reach — the whole VS-mode setup menu and its
race code, `$A509-$AE83` — and the map now decodes them as instructions
(bank `$0A`'s shipped slice grew 215 lines of `db` into named instructions).
It also caught a real decode in bank `$06`: `$E1BA-$E1E5` was emitted as
`db` data until the 2-player run executed it as the HDMA scroll-curve loader
it is.

Dispatch tables are never decoded as code — in the whole-bank map *and* in the
shipped source, measured separately. `call_targets()` skips the operand of
`JMP (abs)` / `JMP (abs,X)` / `JML [abs]` (it is where the pointer lives),
and `bounded_table()` ends a table at the lowest entry that points above it.
Before this, table bytes were decoded as instructions too — **334 bytes
ROM-wide**. That number is reproducible from the repo:

```bash
mkdir -p _oldcheck
git show e9d55af:tools/bankmap.py     > _oldcheck/bankmap.py
git show e9d55af:tools/recomp.py      > _oldcheck/recomp.py
git show e9d55af:tools/disasm65816.py > _oldcheck/disasm65816.py
python3 - <<'EOF'
import pathlib, sys
sys.path.insert(0, "_oldcheck")
import recomp as R, bankmap as B
R.ROM_PATH = pathlib.Path("baserom/baserom.sfc")
banks = B.build(R.read_rom(), verbose=False)
covered = lambda b: {a for s, i in b.code.items() for a in range(s, s + i.length)}
print(sum(len(set(range(t, t + 2 * len(es))) & covered(b))
          for b in banks for t, es in b.tables.items()))   # 334
EOF
rm -rf _oldcheck
```

`tools/bankmap.py:table_bytes_as_code()` is the same function on the current
map and reports **0** (`make codemap` prints it). One case measured directly:
the `$00:9EEA` table read 17 words, the 17th of which, `$93B9`, is not an
entry — it is the handler's own bytes at $9F0C (`B9 93` = `CPL #$0393`).
Seeding from it descended 262 instructions (582 bytes, spanning
`$93B9-$9AC7`) of code that no recording ever executes.

The region recompiler (`tools/recomp.py`, which emits bank `$00`) had the
same disease by a different route, and it took a review round to see it:
`--auto-seeds` accepted phantom `JMP $9F00` byte patterns that were really
operands of other instructions (`ADC #$004C` at `$B5BB` contains `4C 00 9F`;
five sites target the `$9EEA` table), seeding the middle of the table. The
descent decoded its five `$9F3C` default-entry words (`$9F00-$9F09`) as
three bogus instructions writing to unmapped long addresses and mis-split
the real handler at `$9F0A` — invisible to every trace-based gate, because
no recording ever executed those bytes. Fixed at both ends: `bounded_table()`
now lives in recomp.py and is shared with bankmap, the auto-seed filter drops
any candidate inside a discovered table's span and offers the table's entries
through the same trial gate instead, and `tracecheck.py --shipped` gained a
table-bytes column that measures the shipped source itself — it printed
**10** for the defective `engine.asm` and prints **0** now (`make
recomp-check` gates it). The regenerated slice turns `$9F00-$9F09` back
into `db` and decodes the real handlers: `$9F0A`'s `LDA $0393,Y : INC : RTS`
and the other entries of the `$9EEA`, `$B6BC`, `$C5D5`/`$C636` and `$EDDB`
tables, byte-exact.

`make eval` scores the map against bank `$00`'s committed reference decode,
and the numbers are reproducible from the repo:

```
bank $00: truth 24,599  map 19,607  tp 19,603  fp 4 (0%)  fn 4,996 (20%)
          fp split: 0 executed, 4 never executed (the map's own risk)
          fn: none of them executed in any recording
```

`tools/evalmap.py:oracle_decode()` reproduces the retired yardstick — the
`--auto-seeds` descent with no trace input — so its claims can be checked
instead of quoted: it asserts 21,081 code bytes in bank `$00`, of which the
CPU executed 2,784, and it misses 2,519 bytes the CPU *did* execute. That is
why it stopped being the measure.

Two asar traps that a trace-driven map walks into, both now handled in
`tools/recomp.py`:

* **A numeric relative branch is silently wrong.** `BCS $BF44` inside bank
  `$02` assembles a displacement of `$44`, not `$02`, with no error — the
  slice stops being byte-exact. `emit()` now labels *every* branch target that
  is an instruction start, including ones inserted from the trace.
* **`assert pc() == $018000 + 32768`** is read as a bank increment, not
  arithmetic.

Still open:

* bank `$06` is 5% covered and `$04` 2%: nothing in the call graph or the
  three recordings reaches most of them, so the DSP-4 program in particular is
  untouched.
* banks `$01` (34%), `$03` (48%), `$05` (56%) and `$0A` (35%) are executed and
  only partly mapped — the rest of their code needs a longer recording (or a
  different path through the game), not a better heuristic.
* one lap of one track was driven, and the Part Shop is now recorded
  (`tools/trace/shop.lua`). The other tracks and the password screen are
  still unrecorded.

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

---

## Releases

The GitHub Releases page carries:

* **Password Generator** builds for macOS (arm64), Linux (x64) and Windows (x64);
* a **BPS patch** for the SA-1 edition of the game (apply it to your own unheadered
  USA ROM with any BPS patcher; the release notes list the exact checksums).

## Third-party material

See [THIRD_PARTY.md](THIRD_PARTY.md).
