# SNES Work RAM (WRAM) Map — Top Gear 3000

> **Status: measured, first pass.** Every row below is annotated with what the
> four headless recordings (`attract`, `menus_race`, `race`, `twoplayer`;
> `build/trace/*.wram`, written by `tools/trace/wram.lua`) actually wrote to it:
> peak per-byte write count per recording (Mesen 2 core access counters) and
> the value range seen in 30-frame snapshots of the low page. Run
> `python3 tools/wramcheck.py build/trace/*.wram --map docs/memory_map/wram_map.md`
> to reproduce the table; the evidence summary lives in `data/wram_activity.txt`.
>
> Verdicts: **ACTIVE** (value varies across snapshots or written ≥10×),
> **WRITTEN** (1–9 writes, constant — init-only in these recordings),
> **SILENT** (0 writes). First measured pass: 20 rows scored, **20 ACTIVE,
> 0 SILENT**; two rows were corrected from the original hypothesis (see
> `JOY3_HELD`/`JOY4_HELD` and `GAME_STATE` below).
>
> **Direct-page caveat:** DP-relative accesses land at `$7E:(D+offset)`.
> Counters measure absolute `$7E:` addresses, so a row is only proven where
> the writing routine runs with `D=0`. The joypad latches are `D=0`-confirmed
> (the measured `$7E:000C` transitions match the recording's known button
> script exactly); other rows inherit the caveat.

Memory range: `$7E:0000`–`$7F:FFFF` (128 KB).
Low page mirror: `$00:$0000`–`$1FFF` maps to `$7E:0000`–`$7E:1FFF`.

---

## Direct Page / Zero-Page ($7E:0000–$7E:00FF)

The game sets Direct Page `D = $0000` during engine execution (TCD at
`engine.asm:9408` etc.). Joypad and per-frame engine state live here.

| Address | Size | Name / Role | Measured |
|---|---|---|---|
| `$7E:000C` | 2B | `JOY1_HELD` | **ACTIVE** — P1 held bitmask from `$4218` auto-read (`bank03_code.asm:221`), debounced at `:224`. Measured: 24K–40K writes per recording; race snapshots match the recording's A/left/right script exactly. `D=0` confirmed. |
| `$7E:000E` | 2B | `JOY1_TRIG` | **ACTIVE** — P1 trigger, `ORA $0E : AND $0C` at `bank03_code.asm:225-227`. 20K–66K writes; edge spikes in snapshots. |
| `$7E:0010` | 2B | `JOY2_HELD` | **ACTIVE** — P2 debounced latch from the `$4017` strobe chain (`bank03_code.asm:242-248`). Written every frame (12K–32K), but held word stays 0 / aliases FFFF↔0000 churn: no real port-2 data in these recordings. |
| `$7E:0012` | 2B | `JOY2_TRIG` | **ACTIVE** — P2 trigger latch; snapshots show transient `0x3F3F` from the strobe chain. |
| `$7E:0014`–`$0016` | 2+2B | `JOY3` multitap latches | **WRITTEN (latch), never real data** — the strobe chain debounces multitap slots here (`bank03_code.asm:249-255, 290-295`). No multitap configured in any recording: values pin at 0/1. |
| `$7E:0018`–`$001E` | 3×2B | `JOY4`/`JOY5` multitap latches | **WRITTEN, never real data** — same chain (`bank03_code.asm:262-275, 297-309`). |
| ~~`$7E:0020`~~ | 2B | ~~`JOY3_HELD`~~ | **CORRECTED** — this is the *raw serial shift accumulator* for the `$4017` strobe (`ROL $21`, `bank03_code.asm:315`), not a player latch. Written every frame (251K–359K per recording) with pinned values even in the no-button attract run. |
| ~~`$7E:0022`~~ | 2B | ~~`JOY4_HELD`~~ | **CORRECTED** — the second raw shift accumulator (`ROL $23`, `bank03_code.asm:317`). Same 251K–359K writes, pinned values. |
| `$7E:003E` | 2B | `PHASE_STEP` (was `GAME_STATE`) | **CORRECTED** — the `JSR ($F1E3,X)` dispatch (`engine.asm:9352-9355`) indexes it, but it is not a persistent scene index: measured staying `0` through the twoplayer recording's title→VS-menu→race scene changes, and cycling `0x00–0x0C` every frame during championship racing (a per-frame phase/step within the current scene handler; also used as a countdown, `DEC $3E` at `engine.asm:5330`, sign-tested at `:5320`). |
| `$7E:0040` | 2B | `STATE_FRAME` | **ACTIVE** — 26–1.4K writes; varies with scene activity. |
| `$7E:0042` | 2B | `MENU_ANIM` | **ACTIVE** — 779–2.9K writes, value range `00–A6`. |
| `$7E:0048` | 2B | `MENU_SLOT` | **ACTIVE** — 907–2.7K writes. |
| `$7E:004A` | 2B | `MENU_SELECT` | **ACTIVE** — 589–2.8K writes. |
| `$7E:0076` | 2B | `UI_FLAGS` | **ACTIVE** — 3–902 writes; exercised by the race recording. |
| `$7E:0082`–`$0087` | 3×2B | `BG1_SCROLL_X/Y`, `BG2_SCROLL` | **ACTIVE** — 3–583 writes each; hot in menu/race scenes. |
| `$7E:008C` | 2B | `FRAME_COUNTER` | **WRITTEN-constant in snapshots** (581 in attract = per-init writes) — a 30-frame snapshot can alias per-frame counters; writeCount says it is written every init/timer tick, snapshots show a stable value. Treat as low-confidence. |
| `$7E:0094` | 2B | `CURSOR_INDEX` | **ACTIVE** — 3–584 writes. |
| `$7E:00E8`–`$00FF` | 24B | `MATH_SCRATCH` | **ACTIVE** — 3.0K–10.6K writes; full `00–FF` churn in all recordings. |

---

## Stack & System Buffers ($7E:0100–$7E:01FF)

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:0100`–`$01FF` | 256B | 65816 CPU stack | **ACTIVE** — hottest region in WRAM: 0.7M–1.5M writes per recording. |
| `$7E:0196` | 2B | Sound driver command buffer parameter | **ACTIVE** — 80–8.8K writes; `00–FF` range. |
| `$7E:0198` | 2B | APU communication queue write pointer | **ACTIVE** — 18–40 writes. |
| `$7E:019A` | 2B | APU communication queue status flag | **ACTIVE** — 298–676 writes; `00–C0`. |

---

## Display & Sprite Buffers ($7E:0200–$7E:07FF)

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:0200`–`$03FF` | 512B | PPU OAM buffer (DMA'd to `$2104`) | **ACTIVE** — 24K–33K writes; full byte range. |
| `$7E:036E`–`$038F` | 34B | Menu option table / string dispatch offsets | **ACTIVE** — 3–12 writes. |
| `$7E:0393`–`$03B0` | 30B | Player configuration attribute array | **ACTIVE** — 3–12 writes; only touched at init in these recordings. |

---

## Vehicle Physics & AI Opponent Arrays ($7E:0800–$7E:1FFF)

## Track Projection & HDMA Buffers ($7E:2000–$7F:FFFF)

> Measured: `$2000–$3FFF` and `$4000–$7FFF` are written in all four recordings
> but with low per-byte counts (max 3) — consistent with table regeneration
> per scene, not per-frame writes. The `$7F:0000` bank is fully written
> (every byte nonzero) with per-byte counts up to 198 — the decompression
> workspace is used and reused. Specific boundaries between geometry data and
> workspace remain unverified.
