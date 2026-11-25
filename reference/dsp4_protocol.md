# DSP-4 Protocol Reference — Top Gear 3000

> The NEC uPD77C25 DSP-4 is the **only** SNES coprocessor used exclusively by one game.
> This document details the I/O protocol as verified against the ROM disassembly
> and the Snes9x DSP-4 HLE reference (`tools/dsp4_reference.cpp`).

## Hardware Interface

> **Corrected 2026-11-20.** The DSP-4 is **not** accessed via `$00:$3000-$3FFF`
> (an earlier revision of this doc claimed that; no ROM code touches that window).

The game communicates through a single word-wide register with long addressing:

| Address | Direction | Width | Description |
|---|---|---|---|
| `$30:$8000` | SNES → DSP-4 (write) | 16-bit word | Appends 2 bytes to the command stream |
| `$30:$8000` | DSP-4 → SNES (read)  | 16-bit word | Pops 2 bytes from the result queue |
| `$30:$C000` | DSP-4 → SNES (read)  | 8-bit | **Status**: fixed `$80` ("ready") |

The window is split by `DSP4_BOUNDARY = 0x4000`: offsets below it are the data
register, offsets at or above it return `$80`. So `$C000` is a status port whose
bit 7 is always set.

`LDA $C000 : BPL` appears **53** times in the ROM as a handshake before a DSP-4
exchange. Because the byte is always `$80`, none of those branches are ever
taken — the loops execute once and fall through. The handshake always succeeds;
it never waits. A reimplementation must return `$80` at `$30:$C000` or the game
hangs at those sites.

Most individual routines then use `NOP NOP` rather than the status port before
reading a result (140 of 1,478 write sites), so the chip is expected to answer
within a couple of cycles.

## Communication Protocol

```
1. SNES writes 16-bit opcode word to $308000        (M=16: one STA = 2 bytes)
2. SNES writes parameter words to $308000
3. NOP NOP  (settle)
4. SNES reads result words from $308000
```

The DSP-4 command interpreter (per the HLE) treats the write stream as:
first byte = opcode low, second byte = opcode high, then `in_count` parameter
bytes. Reading past the output queue returns `$FF`.

## Verified Command Set (from Snes9x DSP-4 HLE)

| Opcode | Phase-1 input size | Function |
|---|---|---|
| `$0000` | 4 | 16×16 signed multiply (1.15 fixed-point), 4-byte product out |
| `$0001` | 44 | Single-player track projection (raster loop; multi-phase) |
| `$0003` | 0 | Single-player selection screen (OAM row state reset) |
| `$0005` | 0 | Clear OAM index/attr state |
| `$0006` | 0 | Transfer 16-word OAM attribute table (32 bytes out) |
| `$0007` | 34 | Single-player track turnoff projection |
| `$0008` | 90 | Solid polygon projection |
| `$0009` | 14 | Sprite projection |
| `$000A` | 6 | Multi-player polygon core |
| `$000B` | 6 | Multi-player clip mode |
| `$000D` | 42 | Multi-player track projection |
| `$000E` | 0 | Multi-player selection screen |
| `$000F` | 46 | Single-player track projection with lighting |
| `$0010` | 36 | Single-player turnoff projection with lighting |
| `$0011` | 8 | Horizontal mapping (screen-width nibble packing) |

Notes:
* `$0002` and `$0004` are **not implemented** by the DSP-4 firmware (unknown/
  unused; writes of these opcodes are ignored and the DSP waits for a new one).
* The big projection ops (`$0001`/`$0007`/`$000D`/`$000F`/`$0010`) consume
  additional parameter words *inside* their raster loop — the `in_count` above
  is only the first phase. Exact phase boundaries are visible in the game's
  driver code (bank `$02` clusters below).
* Golden vectors for the self-contained ops live in `build/dsp4_vectors/`
  (regenerate with `make dsp4-vectors`).

## Verified Access Sites in ROM (full-ROM `$308000` scan)

| CPU Address | Instruction | Context |
|---|---|---|
| `$00:$8088` | `CMP.l $308000` | Boot hardware handshake (expects `$FFFF` ×256) |
| `$01:$8954` | `STA.l $308000` | Inline OP00 multiply helper (see docs/hardware/dsp4.md §B) |
| `$02:$8FFC-$F8E1` | — | **Bulk of DSP-4 command builders** (~340 accesses) |
| `$03:$ECBC-$FE47` | — | Multi-player / split-screen math (~70) |
| `$05:$BF91-$CD9D` | — | Object/sprite projection (~105) |

> Earlier revisions listed `$094FE7 BIT $3000` and `$0C6B70 CMP $3001` — those
> are data-table false positives (byte coincidences), not code.

