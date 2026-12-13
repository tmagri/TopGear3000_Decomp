# SNES Work RAM (WRAM) Map — Top Gear 3000

> **Status: measured, first pass.** Every row below is annotated with what the
> five headless recordings (`attract`, `menus_race`, `race`, `shop`, `twoplayer`;
> `build/trace/*.wram`, written by `tools/trace/wram.lua`) actually wrote to it:
> peak per-byte write count per recording (Mesen 2 core access counters) and
> the value range seen in 30-frame snapshots of the low page. The raw files stay
> untracked under `build/trace/`; the committed copies the commands below use are
> gzipped in `data/trace_wram/`, refreshed by `make wram-check` (which runs
> `make trace` first). Reproduce the table with
> `python3 tools/wramcheck.py data/trace_wram/*.wram.gz --map docs/memory_map/wram_map.md`
> to reproduce the table; the evidence summary lives in `data/wram_activity.txt`.
>
> Verdicts: **ACTIVE** (value varies across snapshots or written ≥10×),
> **WRITTEN** (1–9 writes, constant — init-only in these recordings),
> **SILENT** (0 writes). First measured pass: 29 rows scored, **29 ACTIVE,
> 0 WRITTEN, 0 SILENT**; two rows were corrected from the original hypothesis
> (see `JOY3_HELD`/`JOY4_HELD` and `GAME_STATE` below). The `shop` recording
> (reached deterministically via `tools/trace/shop.lua`) contributes the
> Part Shop's WRAM footprint — see the `$0144` and `$1FBE` rows.
> chg = snapshot-to-snapshot value changes; range = per-byte value range.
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

The joypad and per-frame engine state at `$000C`–`$00FF` is reached with
Direct Page = 0. `D` is not globally fixed: `init.asm:37` (`$00:8033`) sets
`D = $0100` at boot, and some routines set it to `$0100` themselves
(`engine.asm:4094`, `$00:BAEC`). The joypad chain runs after `bank03_code.asm:121`
(`$03:8632`: `LDA #$0000 : TCD`), so the `$0C`–`$FF` references there are direct-page
relative to page 0 — which is what the snapshot data measures.

| Address | Size | Name / Role | Measured |
|---|---|---|---|
| `$7E:000C` | 2B | `JOY1_HELD` | **ACTIVE** — P1 held bitmask from `$4218` auto-read (`bank03_code.asm:221`), debounced at `:224`. Measured: 23.9K–39.9K writes per recording; race snapshots match the recording's A/left/right script exactly. `D=0` confirmed. |
| `$7E:000E` | 2B | `JOY1_TRIG` | **ACTIVE** — P1 trigger, `ORA $0E : AND $0C` at `bank03_code.asm:225-227`. 19.6K–56.4K writes; edge spikes in snapshots. |
| `$7E:0010` | 2B | `JOY2_HELD` | **ACTIVE** — P2 debounced latch from the `$4017` strobe chain (`bank03_code.asm:242-248`). Written every frame (11.9K–39.9K), but held word stays 0 / aliases FFFF↔0000 churn: no real port-2 data in these recordings. |
| `$7E:0012` | 2B | `JOY2_TRIG` | **ACTIVE** — P2 trigger latch; snapshots show transient `0x3F3F` from the strobe chain. 16.7K–76.3K writes. |
| `$7E:0014`–`$0017` | 2+2B | `JOY3` multitap latches (`$14` held, `$16` trig) | **ACTIVE (latch), never real data** — the strobe chain debounces the P3 slot here (`bank03_code.asm:251-255`, pinned to `$0001` at `:290-295`). 28.3K–76.1K writes per recording. No multitap configured: held word pins at 0/1 with a transient `$3F` from the chain (measured range `00–3F`). |
| `$7E:0018`–`$001F` | 4×2B | `JOY4`/`JOY5` multitap latches (`$18`/`$1A` P4, `$1C`/`$1E` P5) | **ACTIVE (latch), never real data** — same chain (`bank03_code.asm:264-275`, pinned at `:297-309`). 28.3K–76.1K writes per recording; same pinned 0/1 + transient `$3F` values (range `00–3F`). |
| `$7E:0020` | 2B | `SERIAL_SHIFT_ACC` (was ~~`JOY3_HELD`~~) | **CORRECTED** — raw serial shift accumulator for the `$4017` strobe (`ROL $21`, `bank03_code.asm:315`), not a player latch. 215K–359K writes per recording with pinned values even in the no-button attract run. |
| `$7E:0022` | 2B | `SERIAL_SHIFT_ACC2` (was ~~`JOY4_HELD`~~) | **CORRECTED** — second raw shift accumulator (`ROL $23`, `bank03_code.asm:317`). Same 215K–359K writes, pinned values. |
| `$7E:003E` | 2B | `PHASE_STEP` (was `GAME_STATE`) | **CORRECTED** — the `JSR ($F1E3,X)` dispatch (`engine.asm:9703-9706`, `$00:F172-F176`) indexes it, but it is not a persistent scene index and not a per-frame cycle. Measured: 305–2,930 writes per recording — only 680 over the whole 16,000-frame race, with 0–24 snapshot transitions — so it changes at scene/phase boundaries, not every frame. It stayed `0` through all of the twoplayer recording's title→VS-menu→race scene changes. It is also decremented as a counter: `LDX $3E : BMI` and `DEC $3E` ×2 at `engine.asm:5421-5432` (`$00:C82C`, `$00:C848/4A`), and the same `INC`/`DEC` pairs appear at `$A32C/A330`, `$AC30/AC34`, `$AEB7/AEBB`, `$B041/B045`. |
| `$7E:0040` | 2B | `STATE_FRAME` | **ACTIVE** — 23–1,399 writes; varies with scene activity. |
| `$7E:0024` | 2B | `GLOBAL_TICK` | **ACTIVE, near-per-frame** — a free-running tick counter, not car state: it rises in 661/665, 462/465, 529/532 and 398/399 consecutive snapshot intervals in attract/menus/race/twoplayer — including through the *static menu screens* of the menus_race recording, so it is not distance/speed. Wraps through `0000` in all four recordings. It is the operand of the frame-wait idiom at `bank02_code.asm:157-159` (`CLC : ADC $0024 … CMP $0024 : BNE`, `$02:841E-8425`): callers do `LDA #1 : JSR` to spin until it advances — a "wait one tick" primitive, so it is incremented from the per-frame path (NMI handler). ~14K–20K writes per recording. |
| `$7E:03DC` | 2B | `MODE_FLAGS` | **ACTIVE, unmapped until now** — the game-mode variable. Low 2 bits = title-menu selection (`bank0A_code.asm:3062-3071`: `LDA #$2000 : STA $03DC`, selection `ORA`'d in at `$0A:9F7B-9F90`); bit 13 = title-menu flag (cleared at `bank0A_code.asm:2974-2976`, `$0A:9E9D-9EA3`); bits 8–9 = fade (`engine.asm:162-165`, `$00:8B6E-8B75`); bank02's race/shop frame loop dispatches on it (`bank02_code.asm:114-118`, `$02:83AF-83B8` `LDA $8103DC : AND #$0003 : ASL : TAX : JSR ($8418,X)`). Measured timelines (30-frame snapshots): attract `0`↔`2` (title↔demo), race `0`→`1`@5730 (championship) →`2`@14400 (post-race/DNF back to demo), twoplayer `0`→`18`@1170 (VS race). 7–26 writes per recording. |
| `$7E:0042` | 2B | `MENU_ANIM` | **ACTIVE** — 299–5,075 writes, value range `00–A6`. |
| `$7E:0048` | 2B | `MENU_SLOT` | **ACTIVE** — 327–5,251 writes. |
| `$7E:004A` | 2B | `MENU_SELECT` | **ACTIVE** — 299–2,766 writes. |
| `$7E:0076` | 2B | `UI_FLAGS` | **ACTIVE** — 3–671 writes; exercised by the race recording. |
| `$7E:0082`–`$0087` | 3×2B | `BG1_SCROLL_X/Y`, `BG2_SCROLL` | **ACTIVE** — 3–2,275 writes; hot in menu/race scenes. Measured: `$82`–`$8D` is one 12-byte block a single routine writes uniformly (write counts identical across the block), so the three-variable split is hypothesis; block write is the measurement. |
| `$7E:008C` | 2B | `FRAME_COUNTER` | **ACTIVE** — 3–2,275 writes, 12 snapshot changes; a 30-frame snapshot can alias per-frame counters. Treat as low-confidence. |
| `$7E:0094` | 2B | `CURSOR_INDEX` | **ACTIVE** — 3–306 writes. |
| `$7E:00E8`–`$00FF` | 24B | `MATH_SCRATCH` | **ACTIVE** — 1.5K–13.1K writes; full `00–FF` churn in all recordings. |

---

## Stack & System Buffers ($7E:0100–$7E:01FF)

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:0100`–`$01FF` | 256B | 65816 CPU stack | **ACTIVE** — hottest region in WRAM: 0.8M–1.4M writes per recording. |
| `$7E:0144`–`$0145` | 2B | Text/UI draw cursor | **ACTIVE** — 136,808–908,195 writes; the shop recording hammers it ~6.6× harder than the race (908K vs 137K in 30K vs 16K frames ≈ 12× the rate): the shop redraws its text every frame. |
| `$7E:0196` | 2B | Sound driver command buffer parameter | **ACTIVE** — 73–8.8K writes; `00–FF` range. |
| `$7E:0198` | 2B | APU communication queue write pointer | **ACTIVE** — 18–34 writes. |
| `$7E:019A` | 2B | APU communication queue status flag | **ACTIVE** — 298–579 writes; `00–C0`. |

---

## Display & Sprite Buffers ($7E:0200–$7E:07FF)

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:0200`–`$0367` | 360B | Player structs (`P1=$0200`, `P3=$0262`, `P2=$02B3`, `P4=$0315`; P1/P2 stride `$B3`, `bank02_code.asm:2517-2568`, `bank03_code.asm:5079-5113`) | **ACTIVE** — formerly misattributed as PPU OAM; contains speed, lap, checkpoint/progress, rank, gear, fuel/health, and nitro per player (see table below). Real OAM mirror is at `$7E:19B6` / `$7E:1BD6` (`bank05_code.asm:2126-2140`). |
| `$7E:036E`–`$038F` | 34B | Menu option table / string dispatch offsets | **ACTIVE** — 3–10 writes. |
| `$7E:0393`–`$03B0` | 30B | Player configuration attribute array | **ACTIVE** — 3–10 writes; only touched at init in these recordings. |

### Player Physics, Progression & HUD State (inside `$7E:0200`–`$0367` & `$7E:003E`–`$0068`)

Verified by disassembly (`bank02_code.asm`, `bank03_code.asm`, `bank05_code.asm`) and `race.wram.gz` / `twoplayer.wram.gz` 30-frame snapshots. `D = $0200` for P1, `D = $02B3` for P2 (`+$B3`), `D = $0262` for P3, `D = $0315` for P4 during physics (`$03:E28C`).

| Address | Size | Name / Role | Measured |
|---|---|---|---|
| `$7E:020E` | 2B | `P1_SPEED_FRAC` (`+$0E` in P1 struct) | **ACTIVE** — 16-bit fractional speed accumulator paired with `$7E:0210` (`bank03_code.asm:6223-6245`). `race` w=443, `twoplayer` w=2,799. |
| `$7E:0210` | 2B | `P1_SPEED` (`+$10` in P1 struct; P2 at `$02C3`) | **ACTIVE** — integer longitudinal speed (`0000`→`0075` in race), scaled by 8 via `OP00` (`$02:B543`, `$02:9C83`) to draw the HUD speedometer (`$00:003E`/`$0040` RPM/speed digits, `bank02_code.asm:2712-2773`). |
| `$7E:0216`–`$0219` | 4B | `P1_RPM_ACC` (`+$16`..`+$19`; P2 at `$02C9`) | **ACTIVE** — 32-bit speed/RPM integration accumulator (`bank03_code.asm:6356-6431`), drained when decelerating/braking (`$03:ECAC`). `race` w=6,398, `twoplayer` w=32,533. |
| `$7E:021F` | 2B | `P1_GEAR` (`+$1F` in P1 struct; P2 at `$02D2`) | **ACTIVE** — current transmission gear (`00`→`03` in `race`, `00`→`04` in `twoplayer`), indexes `OP00` gear ratios at `$03:E2EB` (`bank03_code.asm:5123`) and shifts `0→1→2→3` in step with `$022B`. |
| `$7E:0225`–`$0228` | 4B | `P1_TRACK_POS` / checkpoint segment (`+$25`..`+$28`; P2 at `$02D8`) | **ACTIVE** — 32-bit track progress / segment index (`$25..$26` sub-segment, `$27..$28` wrapped checkpoint/segment counter, `$03:F9D1`), compared against `$7E:1F06` lap length (`$03:F9DE`) and used by `loc_b02_9B62` (`bank02_code.asm:2570-2611`) to compute race rank/position. |
| `$7E:022B` | 2B | `P1_GEAR_RATIO` (`+$2B`; P2 at `$02DE`) | **ACTIVE** — active gear torque/RPM ratio loaded from `$86:DAD9` by `loc_b03_EA9B` (`$03:E2F5`); steps `0196→043C→06E1→0987` across gears 0–3 in `race`. |
| `$7E:0233` | 2B | `P1_RANK` / race position (`+$33`; P2 at `$02E6`) | **ACTIVE** — current race rank/position (1-based `0001`..`0014` in `twoplayer`; countdown/finish flags `$003F`..`$0043` in `race` pre-finish), written by rank comparator `loc_b02_9AF4` (`bank02_code.asm:2517-2568`). |
| `$7E:0235` | 2B | `P1_LAP` (`+$35`; P2 at `$02E8`) | **ACTIVE** — completed lap counter (`$FFFF` on pre-start grid, `0000` on Lap 1, `0001` on Lap 2, `0002` on Lap 3 in `twoplayer`), incremented at start/finish (`$03:F9D8`) and rendered on HUD (`$05:8907`). |
| `$7E:023E` | 2B | `P1_CAM_POS` (`+$3E`; P2 at `$02F1`) | **ACTIVE** — camera track-segment cursor chasing `$0226` (`bank02_code.asm:10213-10310`). |
| `$7E:0240` | 2B | `P1_DISTANCE` (`+$40`; P2 at `$02F3`) | **ACTIVE** — cumulative race distance / odometer (`0000→02C7` in `race`, `0000→0983` in `twoplayer`), updated by `$02:E096` (`bank02_code.asm:10315`) and passed to HUD distance/RPM readout (`$02:9CFA`). |
| `$7E:0244` | 2B | `P1_CAR_FLAGS` (`+$44`; P2 at `$02F7`) | **ACTIVE** — car state bitmask (`bit 0` = active/lap-started, `bit 2` = finished/AI control, `bit 4` = braking/on-track; `bank03_code.asm:7731-7748`). |
| `$7E:024E` | 1B | `P1_NITRO_COUNT` (`+$4E`; P2 at `$0301`) | **ACTIVE** — remaining nitro charges (init `04`, decremented on nitro trigger at `$03:EB4A` and rendered as nitro icons at `$03:9BA5` / `$03:9C8D`). |
| `$7E:0256`–`$0259` | 4B | `P1_FUEL_HEALTH` (`+$56` frac, `+$58` integer; P2 at `$0309`/`$030B`) | **ACTIVE** — 32-bit fuel / car energy (init `$0028` = 40 bars, drained during throttle `$03:F570`, refilled across pit/recharge strip `f=10920..11010` back to `$0028`, checked for low-fuel warning `< 9` at `$02:B632`). |
| `$7E:025C` | 2B | `P1_ARMOR_LEVEL` (`+$5C`; P2 at `$030F`) | **ACTIVE** — equipped armor/engine tier copied from `$024E,X` at gear/upgrade update (`$02:A4A8`, `$03:E42A`) and drawn as armor/status bar at `$05:89F0` (`SBC $025C`). |

---

## Vehicle Physics & AI Opponent Arrays ($7E:0800–$7E:1FFF)

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:1FBE`–`$1FD2` | 21B | Shop/overlay draw staging | **ACTIVE** — 1,005,911 peak writes in the 30K-frame shop recording vs 15,779–85,679 in the others (`wram_activity.txt`): a per-frame staging block the Part Shop's draw loop rebuilds continuously. No byte is shop-*only* written — every recording uses the same workspace, the shop just drives it ~12× harder than the race does per frame. |

## DSP-4 Operand Block ($7E:0114–$7E:011F)

> These four words are the **proven** inputs of `OP11` (horizontal screen
> mapping), the second-hottest DSP-4 command (2,624 calls per race). They are
> read as direct-page `$16`/`$18`/`$1A`/`$1C` at `bank01_code.asm:3934`–`3947`,
> and the DSP-4 call site runs with **`D = $0100`** (measured, 100% of accesses),
> so the direct-page offsets resolve to `$7E:0116`–`$7E:011C`.
>
> The **addresses are proven**, not inferred. A runtime trace recorded with CPU
> state (`TG_DSP4_STATE`, 26,240 stores in this range) shows:
> * the command store always sends `$0011` — 5,248/5,248 samples, so this site
>   really is `OP11`;
> * `D = $0100` at **every** sample (26,240/26,240), so the direct-page offsets
>   resolve deterministically;
> * the four operand stores therefore land on exactly four words.
>
> Reproduce: `python3 tools/dsp4attrib.py build/dsp4io/state6800.txt`.
>
> **Values are proven too.** A dedicated per-frame correlation run
> (`tools/trace/correlate.lua` + `tools/dsp4prove.py`, `make dsp4-prove`) joins a
> per-frame WRAM dump with the traced `A` register on the same frame:
>
> | Window | Exact matches |
> |---|---|
> | all `OP11` calls | 2,417 / 2,624 (92.11%) |
> | from frame 5892 | **532 / 532 (100.00%)** |
>
> The 207 misses are all in frames 5877-5891, the race's first 15 frames, where
> the operands still hold uninitialised constants (`FF18`/`00E8`) while the track
> loads. In steady state **every** operand store sends exactly the same frame's
> `$7E:0116`/`$0118`/`$011A`/`$011C`.
>
> Note also that `OP11` is a **track-setup burst, not a per-frame routine**: all
> 2,624 calls occur in 19 frames (5877-5895), ~140 per frame. That is why it is
> 11.6% of commands despite running for a fifth of a second.

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:0116` | 2B | `OP11` operand A (horizontal mapping word 1) | **ACTIVE** — 77 changes / 261 snapshots, 56 distinct values, 12 distinct at runtime. |
| `$7E:0118` | 2B | `OP11` operand B | **ACTIVE** — 73 changes, 36 distinct, 23 distinct at runtime. |
| `$7E:011A` | 2B | `OP11` operand C | **ACTIVE** — 75 changes, 31 distinct, 17 distinct at runtime. |
| `$7E:011C` | 2B | `OP11` operand D | **ACTIVE** — 72 changes, 36 distinct, 5 distinct at runtime. |

`$7E:0114` is also live (79 changes, used as a scratch high byte at
`bank03_code.asm:6340`) and sits immediately before this block.

> [!IMPORTANT]
> **Direct-page caveat, resolved for this block.** The map's general warning is
> that DP-relative accesses only resolve correctly when the writing routine runs
> with `D = 0`. These four words are the exception: their consumer runs with
> `D = $0100`, which is why the direct-page offsets `$16`–`$1C` land at
> `$0116`–`$011C`. Do not assume `D = 0` for this group.

## Track Projection & HDMA Buffers ($7E:2000–$7F:FFFF)

> Measured: `$2000–$3FFF` (peak 5,523 writes/byte) and `$4000–$7FFF` (peak
> 13,199) are written in all four recordings (`in-every 8192/8192` and
> `16384/16384` respectively in `data/wram_activity.txt`'s region table) —
> consistent with table regeneration per scene, not per-frame writes.
> `$7E:8000–$7E:FFFF` is the high half of WRAM bank 1 — a **distinct bank**
> from `$7F`, not a mirror of it (the only WRAM mirroring is the low 8 KB
> into banks `$00–$3F`/`$80–$BF`; the game addresses this range directly,
> e.g. `LDA $7EFA3C,X` in `subroutines.asm`, and copies bank-to-bank with
> `MVN $7E,$7F` (`bank02_code.asm:4100`, `$02:A978`), which would be meaningless if they
> aliased). It is live: 32,436/32,768 bytes written in at least one
> recording, 31,536/32,768 in all four (peak 5,863), with 332 bytes no
> recording touched. The `$7F:0000` bank is fully written (every byte
> nonzero, `in-every 65536/65536`) with per-byte counts up to 12,153 — the
> decompression workspace is used and reused. Specific boundaries between
> geometry data and workspace remain unverified.

| Address | Size | Description | Measured |
|---|---|---|---|
| `$7E:382C`–`$386B` | 64B | Vehicle World X coordinate array (2B × 32 cars) | **ACTIVE** — written by Bank $02 ($C22D) and $05 ($B075); read by camera ($01:E4A9). |
| `$7E:386C`–`$38AB` | 64B | Vehicle World Y / elevation coordinate array (2B × 32 cars) | **ACTIVE** — written by Bank $02 ($C559/$CE3B) and $05 ($BA51). |
| `$7E:38AC`–`$38EB` | 64B | Vehicle World Z / track progress coordinate array (2B × 32 cars) | **ACTIVE** — written by Bank $02 ($C884/$D42B) and $05 ($AD2D). |
| `$7E:38EC`–`$392B` | 64B | Vehicle heading angle and velocity scale array (2B × 32 cars) | **ACTIVE** — written by Bank $03 ($D449) and $05 ($A9C8/$B65F). |
