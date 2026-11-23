# SNES Work RAM (WRAM) Map — Top Gear 3000

Memory range: `$7E:0000`–`$7F:FFFF` (128 KB).
Low page mirror: `$00:$0000`–`$1FFF` maps to `$7E:0000`–`$7E:1FFF`.

---

## Direct Page / Zero-Page ($7E:0000–$7E:00FF)

The game frequently sets Direct Page register `D = $0000` during engine execution.
High-frequency game engine, joypad, and scene manager state variables live here.

| Address | Size | Name / Role | Details |
|---|---|---|---|
| `$7E:000C` | 2B | `JOY1_HELD` | Player 1 held button bitmask (Format: `BYsSUUDLRaxlr0000`) |
| `$7E:000E` | 2B | `JOY1_TRIG` | Player 1 newly pressed / trigger button bitmask (`ORA $0E : AND $0C`) |
| `$7E:0010` | 2B | `JOY2_HELD` | Player 2 held button bitmask (read from `$4016` multitap strobe) |
| `$7E:0012` | 2B | `JOY2_TRIG` | Player 2 newly pressed / trigger button bitmask |
| `$7E:0020` | 2B | `JOY3_HELD` | Player 3 held button bitmask (multitap port 2) |
| `$7E:0022` | 2B | `JOY4_HELD` | Player 4 held button bitmask (multitap port 2) |
| `$7E:003E` | 2B | `GAME_STATE` | Top-level scene manager index (dispatched via `JSR ($F1E3,X)` — `engine.asm:9355`, dispatch table at `$F1E3`) |
| `$7E:0040` | 2B | `STATE_FRAME`| Frame counter / timer within current game state |
| `$7E:0042` | 2B | `MENU_ANIM` | Menu transition and scroll step counter |
| `$7E:0048` | 2B | `MENU_SLOT` | Active menu slot / player configuration pointer |
| `$7E:004A` | 2B | `MENU_SELECT`| Selected option index |
| `$7E:0076` | 2B | `UI_FLAGS` | UI status flags (Bit 1: option selected/active) |
| `$7E:0082` | 2B | `BG1_SCROLL_X`| Mode 7 / BG1 horizontal scroll register mirror |
| `$7E:0084` | 2B | `BG1_SCROLL_Y`| Mode 7 / BG1 vertical scroll register mirror |
| `$7E:0086` | 2B | `BG2_SCROLL` | BG2 raster offset |
| `$7E:008C` | 2B | `FRAME_COUNTER`| Global V-Blank frame increment |
| `$7E:0094` | 2B | `CURSOR_INDEX`| Cursor position index on active screen |
| `$7E:00E8`–`$00FF` | 24B | `MATH_SCRATCH` | Scratch registers for track projection and trigonometry |

---

## Stack & System Buffers ($7E:0100–$7E:01FF)

| Address | Size | Description |
|---|---|---|
| `$7E:0100`–`$7E:01FF` | 256B | 65816 CPU Stack (initialized to `$01FF`, grows downward) |
| `$7E:0196` | 2B | Sound driver command buffer parameter |
| `$7E:0198` | 2B | APU communication queue write pointer |
| `$7E:019A` | 2B | APU communication queue status flag |

---

## Display & Sprite Buffers ($7E:0200–$7E:07FF)

| Address | Size | Description |
|---|---|---|
| `$7E:0200`–`$7E:03FF` | 512B | **PPU OAM Sprite Table Buffer** (DMA transferred to `$2104` during V-Blank) |
| `$7E:036E`–`$7E:038F` | 34B | Menu option table / string dispatch offsets |
| `$7E:0393`–`$7E:03B0` | 30B | Player configuration attribute array (vehicle type, color, gearbox, engine) |

---

## Vehicle Physics & AI Opponent Arrays ($7E:0800–$7E:1FFF)

* Up to 20 car structures (Player 1, Player 2, and 18 AI opponents).
* Each vehicle struct contains:
  - World coordinate $X$ (32-bit fixed point)
  - World coordinate $Y$ / Elevation (32-bit fixed point)
  - World track progress $Z$ (32-bit fixed point)
  - Forward velocity and angular momentum
  - Steering deflection angle
  - Engine RPM and transmission gear
  - Armor/health bar value
  - Boost / nitro reserve count

---

## Track Projection & HDMA Buffers ($7E:2000–$7F:FFFF)

| Address Range | Size | Description |
|---|---|---|
| `$7E:2000`–`$7E:3FFF` | 8 KB | HDMA scanline curve offset tables (generated from DSP-4 `OP02` / `OP07`) |
| `$7E:4000`–`$7E:7FFF` | 16 KB | Mode 7 track tilemap / background layout buffers |
| `$7F:0000`–`$7F:FFFF` | 64 KB | Track segment geometry database and decompression workspace |
