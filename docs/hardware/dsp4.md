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

| Address | Direction | Description |
|---|---|---|
| `$00:$3000` | S-CPU → DSP-4 (write) | Data Register Write Port (Command Opcode / Parameters) |
| `$00:$3001` | DSP-4 → S-CPU (read)  | Data Register Read Port (Output Results) |
| `$00:$3002` | S-CPU reads           | Status Register (`SR`): **Bit 7 = 1** indicates DSP-4 is busy |
| `$30:$8000` | S-CPU reads           | Hardware Ready / Expansion Handshake Port |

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

### B. Command Protocol & Polling Pattern
To send commands to the DSP-4:
1. Poll Status Register (`BIT $3002`) until bit 7 is clear.
2. Write the 16-bit command opcode (`$0000`–`$0007`) to `$3000`.
3. Sequentially write each parameter word to `$3000`, polling between writes.
4. Sequentially read result words from `$3001`, polling between reads.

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
