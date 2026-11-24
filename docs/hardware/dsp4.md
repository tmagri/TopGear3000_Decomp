# NEC uPD77C25 DSP-4 Coprocessor — Hardware Reference

> Top Gear 3000 is the **only** game in the entire SNES library that uses the DSP-4.

---

## 1. Hardware Architecture

* **Chip:** NEC uPD77C25 Digital Signal Processor
* **Instruction Word:** 24-bit VLIW (Very Long Instruction Word)
* **Program ROM:** 6,144 bytes (`dsp4.program.rom`, 2048 words × 24-bit)
* **Data ROM:** 2,048 bytes (`dsp4.data.rom`, 1024 words × 16-bit)
* **Clock:** ~8 MHz internal clock
* **Cartridge Memory Window:** Mapped across Bank `$30` (`$30:8000`–`$30:FFFF`) and CPU I/O space (`$00:$3000`–`$3FFF`)

---

## 2. Register Interface

> **Corrected by full-ROM static analysis (2026-11-20).** Earlier revisions of this
> document (and `agents.md`) claimed a byte-port at `$00:$3000-$3FFF`. No instruction
> in the ROM accesses that window. The game talks to the DSP-4 exclusively through
> **long-addressed word access to `$30:$8000`**:

| Address | Direction | Width | Description |
|---|---|---|---|
| `$30:$8000` | S-CPU → DSP-4 (write) | **16-bit word** (`STA.l $308000` with M=16) | Feeds the command/parameter byte stream (2 bytes per write) |
| `$30:$8000` | DSP-4 → S-CPU (read)  | **16-bit word** (`LDA.l $308000` with M=16) | Pulls the next two result bytes from the output queue |

* With M=8 the same port moves a single byte per access; the game consistently
  uses 16-bit accesses, so one `STA`/`LDA` = one word.
* There is **no polled status register** in the ROM. Between the parameter
  writes and the result reads the game simply executes `NOP NOP` — the
  uPD77C25 is fast enough to answer within those cycles for the commands used.
* The boot handshake polls the same address (`CMP.l $308000`, see §3A) and
  verifies the port returns `$FFFF` 256 times consecutively.

---

## 3. Discovered Protocols from ROM Disassembly

### A. Power-On Hardware Handshake (`$00:$8080`–`$8098`)
Before starting the game engine, the boot routine performs an expansion handshake with the DSP-4:

```asm
    PHB
    PEA $3030 : PLB : PLB       ; Switch Data Bank to $30 (DSP-4 window)
.wait_dsp4_ready:
    LDA #$FFFF
.wait1:
    CMP.l $308000               ; Poll DSP-4 expansion port
    BNE .wait1
    LDX #$0100                  ; Require 256 consecutive matches of $FFFF
.wait2:
    CMP.l $308000
    BNE .wait1                  ; If any read fails, restart loop
    DEX
    BNE .wait2
    PLB                         ; Restore Data Bank
    JSR $89DB                   ; Launch main game loop
```

### B. Command Protocol (verified against `bank01` helper, `$01:$8951`)
Word-wide writes to `$30:$8000` append to the DSP-4 command stream; word-wide
reads pop the result queue. Verified example — the game's **OP00 multiply**:

```asm
    LDA #$0000
    STA.l $308000               ; command word $0000 (OP00: 16x16 multiply)
    LDA $18 : ASL
    STA.l $308000               ; multiplier (ASL: 1.15.0 -> 1.15.16 convention)
    LDA $1C
    STA.l $308000               ; multiplicand
    NOP : NOP                   ; settle time (no status polling)
    LDA.l $308000               ; product low word
    LDA.l $308000               ; product high word
```

This byte stream is exactly what the Snes9x DSP-4 HLE (`tools/dsp4_reference.cpp`)
models, so the golden vectors in `build/dsp4_vectors/` are a valid oracle for
replacing these calls with pure 65816 math (Phase 1).

### C. Driver Site Inventory (all `$308000` accesses, full-ROM scan)

| Bank | Address range | Accesses | Role |
|---|---|---|---|
| `$00` | `$8088-$8091` | 2 | Boot handshake (§A) |
| `$01` | `$8956-$899E` | 10 | Inline OP00 multiply helpers (§B) |
| `$01` | `$E004-$E04C`, `$E54F-$E756` | 31 | Track/camera math calls |
| `$01` | `$F896-$FDE0` | 68 | **Main gameplay math driver** |
| `$02` | `$8FFC-$F8E1` | 340 | **Bulk of DSP-4 command builders** (projection/curve) |
| `$03` | `$ECBC-$FE47` | 70 | Multi-player / split-screen math |
| `$04` | `$A568-$A57D` | 5 | Isolated call |
| `$05` | `$BF91-$CD9D` | 105 | Object/sprite projection |
| `$07` | `$9190`, `$A14C` | 2 | Isolated calls |

(The `$00:$3000-$3FFF` window listed in the game's own header docs is **not**
used by any code path — do not chase false positives there.)

---

## 4. Known Command Opcode Set

| Opcode | Mnemonic | Function |
|---|---|---|
| `$0000` | `OP00` | Track horizon elevation & split-point coordinate calculation |
| `$0001` | `OP01` | 3D-to-2D vehicle coordinate projection (world X, Z → screen X, Y, scale) |
| `$0002` | `OP02` | Lateral track scanline curve offset generation (feeds HDMA table) |
| `$0006` | `OP06` | Line-segment 3D polygon parameters |
| `$0007` | `OP07` | 4-way multi-track split parameters |

---

## 5. Reverse Engineering & Firmware Assets

* Firmware dumps reside in `baserom/firmware/`:
  - `dsp4.data.rom` (SHA-1: `8f2ffb9c1702aa2f76191e98f3fef43f73e5aab7`)
  - `dsp4.program.rom` (SHA-1: `1abee528a59238fd5668fdcffd598d079cb056c2`)
  - `dsp4.bin` (8,192 bytes combined)

---

## 6. Measured Runtime Traffic (not synthetic)

Everything above is static analysis. This section is **measured** from a headless
Mesen run: `make dsp4-trace` records every byte the CPU writes to and reads from
`$30:8000`, then `make dsp4-sites` attributes each access to the instruction
that performed it.

Why it matters: the golden vectors in `build/dsp4_vectors/` are synthetic and
cover **7 of the 15 opcodes**. They cannot tell you what the game actually sends,
and they say nothing about the six call sites that read a result with **no settle**
after the write.

### A. When the DSP-4 is touched

The DSP-4 is **not accessed at all** until a race starts. A boot or attract-mode
recording shows only reads (the `$00:$8080` handshake polling `$FFFF`); the first
*write* lands at **frame 5766**, when the race begins. A short recording that
shows "0 writes" is correct, not a broken capture.

### B. Executed access sites (race, 8000 frames)

1,675,496 accesses in total, 2000 with CPU state captured. The dominant driver is
bank `$01`, not bank `$02`:

| Site | Accesses | W | R | Instruction |
|---|---|---|---|---|
| `$00:8091` | 512 | 0 | 512 | `CMP.l $308000` (boot handshake) |
| `$01:E72B` | 206 | 206 | 0 | `STA.l $308000` |
| `$01:E732` | 204 | 204 | 0 | `STA.l $308000` |
| `$01:E739` | 204 | 204 | 0 | `STA.l $308000` |
| `$01:E740` | 204 | 204 | 0 | `STA.l $308000` |
| `$01:E747` | 204 | 204 | 0 | `STA.l $308000` |
| `$01:E756` | 204 | 0 | 204 | `LDA.l $308000` |
| `$02:A590` | 40 | 40 | 0 | `STA.l $308000` |
| `$02:A59A` | 40 | 40 | 0 | `STA.l $308000` |
| `$02:A5A1` | 40 | 40 | 0 | `STA.l $308000` |
| `$02:A5A6` | 40 | 0 | 40 | `LDA.l $308000` |
| `$02:A5AD` | 40 | 0 | 40 | `LDA.l $308000` |
| `$84:A568`/`A56D`/`A574` | 2 each | 6 | 0 | `STA.l $308000` |
| `$84:A579`/`A57D` | 2 each | 0 | 4 | `LDA.l $308000` |

The `$01:E72B`–`$E756` block is a five-write, one-read command — the highest-traffic
DSP-4 routine in the race loop, at ~205 calls per recording.

`$84:xxxx` is the **FastROM mirror of bank `$04`** (`$84 & $7F = $04`). The code at
`$04:A568` *is* decoded (`bank04_code.asm:845`), but the CDL trace never executed
it, so bank `$04` sits at 0.6% code coverage in `data/trace_data.txt`. The DSP-4
race path does execute it.

### C. Opcode frequency

Recovered by taking the first 16-bit write after a read burst:

| Opcode | Occurrences |
|---|---|
| `$0000` (`OP00`) | **29,612** |
| `$0011` (`OP11`) | 2,624 |
| `$000A` (`OP0A`) | 1,418 |

`OP00` dominates by an order of magnitude — consistent with it being the general
16×16 multiply used far more often than any single projection command. This is
the strongest argument for implementing `OP00` first and verifying it hardest.

> [!WARNING]
> The opcode histogram above is an approximation. A command's parameter block is
> itself a sequence of 16-bit writes, so interpreting "first write after a read
> burst" as the opcode is only correct when the previous command consumed its
> reads before the next command starts. Words like `$20F7`, `$8000`, `$0717` in
> the raw histogram are almost certainly **parameters, not opcodes**. A rigorous
> decoder needs the per-opcode `in_count` table from the HLE
> (`tools/dsp4_reference.cpp`, the `switch (DSP4.command)` block) to know how
> many words each command consumes. The clear signal — `OP00` dominant, then
> `OP11`, then `OP0A` — survives the ambiguity; the exact counts past the top
> three do not.
