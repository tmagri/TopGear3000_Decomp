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

## 2b. Generating the source from your ROM

The annotated disassembly in `src/asm/` is **not stored in this repository**. It is
produced from `baserom/baserom.sfc`:

```bash
make generate-src      # = bash scripts/generate_src.sh
make verify            # assemble and compare the SHA-1 with the original
```

`generate-src` runs `tools/recomp.py` for the bank `$00` slices and
`tools/bankmap.py --emit all` for banks `$01`-`$06` and `$0A`, using the address
lists in `data/trace_*.txt`. Each slice is assembled and byte-compared with the
ROM as it is written, so a successful run is also a proof that the source is exact.
The generated files are git-ignored, so they cannot be committed by accident.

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

### 3b. Whole banks (tools/bankmap.py)

`recomp.py` needs entry points you already know. For a bank where you do not,
`tools/bankmap.py` derives them: hardware vectors first, then every JSR/JMP/
JSL/JML anywhere in the ROM whose target is in ROM, then every `(abs,X)` dispatch
table, iterated until nothing new is accepted.

```bash
python3 tools/bankmap.py                 # rebuild the map, write build/codemap/
python3 tools/bankmap.py --report        # + what is left as data, per bank
python3 tools/bankmap.py --emit 01 --force   # one bank -> src/asm/bank01/
make codemap                             # every bank + SHA-1 check
```

A candidate entry point is accepted only if its own path parses cleanly (no
`BRK`/`COP`/`WDM`/`STP`, no instruction running off the end of the bank) and
ends at `RTS`/`RTL`/`RTI`, an unconditional jump, or already-decoded code.
Anything it gains through that entry point may carry up to
`max(3, instructions/50)` width conflicts or dead ends, because a wrong guess
deep inside a function costs a few instructions — cutting it off instead
orphans whole banks.

Three asar traps that silently produce a wrong build, all handled in the
emitters:

* `assert pc() == $018000 + 32768` is **not** the sum — asar reads it as a bank
  increment. Emit the six-digit end address.
* Labels are global across a whole build. Two banks both defining `loc_8A1F`
  makes a branch resolve into the wrong bank, so each slice has its own prefix
  (`loc_b01_`) and its own end label (`__rc_end_01`).
* `db` runs are padded to 16 bytes; that is cosmetic, but a line-level diff
  against the ROM is then readable.

### 3c. Execution traces (Mesen 2)

The code map is checked against what the game really executes.

1. Install Mesen 2 (macOS ARM64 build from github.com/SourMesen/Mesen2
   releases). The scripts expect it at
   `~/Tools/Mesen2/Mesen.app/Contents/MacOS/Mesen`; set `MESEN=` to override.
2. Copy the DSP-4 firmware into Mesen's firmware folder:
   `cp baserom/firmware/dsp4.* ~/Library/Application\ Support/Mesen2/Firmware/`.
   Without it the game hangs forever at `$80:8088` polling the DSP-4.
3. `make trace` records three runs headlessly — `build/trace/attract.cdl`
   (20,000 frames, no input), `menus_race.cdl` (14,000 frames through the
   option screens) and `race.cdl` (16,000 frames of actually driving a race) —
   then rewrites both committed inputs `bankmap.py` reads:
   * `data/trace_seeds.txt` — executed jump targets and subroutine entries
     (`--export`), used as entry points ahead of the call graph.
   * `data/trace_widths.txt` — the M/X widths of every executed byte
     (`--export-widths`, run-length encoded: ~1 KB per 4 KB of traced code),
     used as a hard constraint on decoding.
4. `make trace-check` reports per bank how much executed code the map
   covers, plus misaligned instructions and wrong M/X widths.
   `--misses` / `--entries` list the exact addresses.
   `--baseline` scores the map with no trace input at all — use it to see what
   static analysis alone achieves.

How bankmap.py consumes a trace, and why in that order:

1. Executed entry points are offered **before** the hardware vectors. Offered
   afterwards they are refused whenever the reset vector already claimed the
   byte, and an inferred instruction then keeps a decode the CPU disproved.
2. A traced width **overrides** the descended one (`Region.known`), so a
   crossed address is decoded as executed no matter what `REP`/`SEP` said.
3. Executed bytes are **inserted last** (`Bank.assume` + `traced_partition`),
   and only as maximal runs that tile exactly at the traced widths. Last, not
   first: executed bytes are certainly code, but bytes no recording reached
   are not certainly data, so the trace must not cut descent short.

Be careful with asar and relative branches: `BCS $BF44` inside bank `$02`
assembles a displacement of `$44`, not `$02`, with no error and no warning. Any
branch target that is an instruction start must be a label. `emit()` now labels
every one, including targets introduced by traced instructions.

Mesen gotchas found on the way:

* Its .NET single-instance pipe fails if `$TMPDIR` is longer than 104
  characters; `record.sh` sets `TMPDIR=/tmp/`.
* Lua `emu.setInput()` only works from an `inputPolled` callback, and only
  with `--Snes.Port1.Type=SnesController` on the command line.
* The CDL marks every byte of an instruction, not just the opcode.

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
