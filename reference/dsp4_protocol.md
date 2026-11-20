# DSP-4 Protocol Reference — Top Gear 3000

> The NEC uPD7725 DSP-4 is the **only** SNES coprocessor used exclusively by one game.
> This document details the full I/O protocol as understood from reverse engineering.

## Hardware Interface

The DSP-4 appears in the CPU address space at:

| Address | Direction | Description |
|---|---|---|
| `$00:$3000` | SNES → DSP-4 (write) | Data Register write port |
| `$00:$3001` | DSP-4 → SNES (read) | Data Register read port |
| `$00:$3002` | SNES reads | Status Register (SR): **bit 7 = 1** means busy/not-ready |

The CPU must **poll SR** between every write and before every read. Never read DR while SR bit 7 is set.

## Communication Protocol

```
1. SNES writes opcode word to $3000
2. SNES polls $3002 until bit 7 = 0 (DSP ready)
3. SNES writes parameter word to $3000
4. SNES polls $3002 until bit 7 = 0
5. ... (repeat 3-4 for all params)
6. SNES reads result word from $3001
7. SNES polls $3002 until bit 7 = 0
8. ... (repeat 6-7 for all result words)
```

**Key observation:** The polling pattern `BIT $3000 / BMI .loop` appears at file offset `$094FE7`.

## Command Set

### OP00 — Horizon / Split Point Calculation

Used to determine where the horizon sits vertically and where the road split begins.

| Step | Direction | Data |
|---|---|---|
| 1 | SNES→DSP | Opcode `$0000` |
| 2 | SNES→DSP | Viewport Y position (signed 16-bit) |
| 3 | SNES→DSP | X center offset |
| 4 | SNES→DSP | Viewing angle (fixed-point) |
| 5 | DSP→SNES | Horizon line Y (screen coordinate) |
| 6 | DSP→SNES | Split X position |

### OP01 — Vehicle / Object Projection

Projects a 3D world-space coordinate to 2D screen space.

| Step | Direction | Data |
|---|---|---|
| 1 | SNES→DSP | Opcode `$0001` |
| 2 | SNES→DSP | World X (signed 16-bit) |
| 3 | SNES→DSP | World Z (depth) |
| 4 | SNES→DSP | Camera height Y |
| 5 | SNES→DSP | Camera yaw angle |
| 6 | DSP→SNES | Screen X |
| 7 | DSP→SNES | Screen Y |
| 8 | DSP→SNES | Scale factor |

### OP02 — Lateral Road Curvature

Calculates per-scanline horizontal offset to simulate curved roads.

| Step | Direction | Data |
|---|---|---|
| 1 | SNES→DSP | Opcode `$0002` |
| 2 | SNES→DSP | Curvature amount |
| 3 | SNES→DSP | Starting scanline |
| 4 | SNES→DSP | Number of scanlines N |
| 5+ | DSP→SNES | Lateral offset[0..N-1] |

Output is a table of N values fed into HDMA for per-scanline BG scroll.

### OP06 — Line Segment HDMA Parameters

Renders a 3D line segment as an HDMA table.

| Step | Direction | Data |
|---|---|---|
| 1 | SNES→DSP | Opcode `$0006` |
| 2 | SNES→DSP | Start X |
| 3 | SNES→DSP | Start Y (screen) |
| 4 | SNES→DSP | End X |
| 5 | SNES→DSP | End Y (screen) |
| 6+ | DSP→SNES | HDMA entries |

### OP07 — Multi-Track Split

Calculates HDMA parameters for a fork/junction with up to 4 split tracks.

| Step | Direction | Data |
|---|---|---|
| 1 | SNES→DSP | Opcode `$0007` |
| 2–5 | SNES→DSP | Split angle[0..3] |
| 6+ | DSP→SNES | Per-scanline merge/split params |

## Known Access Sites in ROM

| File Offset | Instruction | Context |
|---|---|---|
| `$094FE7` | `BIT $3000` | Poll SR busy loop (see OP02 curvature) |
| `$0C6B70` | `CMP $3001` | Read and compare DR result |

> More sites to be discovered via `dsp4_trace_enable` + CDL logging. See `agents.md`.
