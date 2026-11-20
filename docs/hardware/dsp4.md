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
