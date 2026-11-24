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
> in the ROM accesses that window. The game talks to the DSP-4 only through
> **word access to `$30:$8000`**, in two forms — long-addressed
> (`STA.l $308000`) and absolute with `DB=$30` (`STA $8000`). Measured traffic is
> **89% the absolute form**; see §6D:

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

### C. Opcode frequency (decoded by the HLE, not guesswork)

An earlier revision of this section counted "the first 16-bit write after a read
burst" as the opcode. That is wrong: parameter blocks are themselves sequences of
16-bit writes, and the HLE has a rule where a write can consume a pending output
byte. The resulting histogram was full of parameter words (`$20F7`, `$8000`,
`$0717`) masquerading as opcodes.

The authoritative decode replays the recorded stream through the **Snes9x HLE's
own state machine** (`build/dsp4_harness trace`), so no hand-written protocol
model can disagree with it. Over one 8000-frame race (1,675,496 I/O accesses):

| Opcode | Commands | Share |
|---|---|---|
| `$0000` (`OP00`) | **16,628** | 73.7% |
| `$0011` (`OP11`) | 2,624 | 11.6% |
| `$000A` (`OP0A`) | 1,398 | 6.2% |
| `$000B` (`OP0B`) | 636 | 2.8% |
| `$0007` (`OP07`) | 319 | 1.4% |
| `$0001` (`OP01`) | 319 | 1.4% |
| `$0009` (`OP09`) | 318 | 1.4% |
| `$0008` (`OP08`) | 317 | 1.4% |

`OP00` is 74% of all DSP-4 traffic. Implement and verify it first; nothing else
is close.

### D. Two different instruction forms reach the DSP-4

Earlier revisions of this document (and `agents.md`) describe the DSP-4 as
reached **exclusively** through `STA.l $308000` with 16-bit A. The measured
stream says otherwise, and the difference matters for a shim:

| Instruction form | Runtime events | Share |
|---|---|---|
| `STA $8000` (3-byte absolute, needs `DB`) | **127,196** | 89.0% |
| `STA.l $308000` (4-byte long, bank in the operand) | 11,932 | 8.4% |
| unattributed | 4,311 | 3.0% |

Both forms were confirmed by decoding the bytes at each recorded access
(`make dsp4-sites` walks the PC back to the opcode). The absolute form is the
majority: it is a **single 16-bit store**, so the DSP-4 sees the whole word
atomically instead of as two sequential byte writes.

A note on how these are counted: the *static* instruction count in the ROM is
1,084 `STA $8000` vs 394 `STA.l $308000`, but that understates the absolute form
at runtime because the same routine is reached through several bank mirrors
(`$02`/`$82`, `$03`/`$83`, `$04`/`$84`) and executes on every frame.

Measured data-bank mix at the window itself (sampled): `DBR=$30` for 86.5% of
accesses, with `$83` (9.4%) and `$7E` (3.9%) also present. The non-`$30` samples
are consistent with the long form (which carries its own bank and ignores `DB`)
and with DMA-side traffic; they are *not* absolute-form accesses with a wrong
bank, which would not reach the window at all.

**Consequence for the shim:** do not assume every command word arrives as two
separate byte writes, and do not hook only the long-addressed form — either
mistake mis-segments the command stream for most of a race.

### D. Which opcodes are vectorisable

Only commands that are a pure function of their own parameter block can become a
replayable golden vector. Measured across the same race:

| Opcode | Vectorisable | Why |
|---|---|---|
| `OP00`, `OP0A`, `OP11` | **yes** | pure function of the parameter block |
| `OP01`, `OP07`, `OP08` | no | multi-stage: the HLE streams through `DSP4.Logic` across several calls, so one block does not determine the result |
| `OP09` | no | emits no output-queue bytes at all |
| `OP0B` | no | writes to OAM rows; result depends on accumulated `DSP4.OAM_Row` state |

`make dsp4-vectors-real` therefore emits **9 verified cases** covering
`OP00`, `OP0A`, `OP11`, and `make dsp4-verify` replays each through the HLE and
diffs. All 9 reproduce byte-exactly.

### E. `OP00` — exact semantics and an exhaustive oracle

`OP00` is 73.7% of all DSP-4 traffic, so it is the first thing a shim must get
right. Its semantics, read from the HLE and confirmed against every real input:

```c
*Product = (Multiplicand * Multiplier << 1) >> 1;   /* int32, wrapping */
```

The two shifts cancel, so the result is the plain 32-bit product — but it must
**wrap at 32 bits**. Computing it in arbitrary precision and then sign-extending
gives wrong answers for large operands (e.g. `1 × -15232` yields `-15232`, not
`-4294982528`).

`make dsp4-op00-oracle` replays **every distinct parameter pair the game actually
sends** through the HLE: **5,548 cases, all reproduced exactly** by the formula
above. That is the Phase-1 acceptance test for the multiply — not the 3 synthetic
vectors in `build/dsp4_vectors/`.

> [!NOTE]
> Two earlier figures in this project (46% and 62% match for a closed-form
> `OP00` check) were a **bug in the checker**, not in the chip: the product was
> computed without 32-bit masking. With correct wrapping the figure is 100%.
> Anyone re-deriving these numbers in Python must mask.

### F. What `OP00`'s operands are

Characterising the operand distribution answers whether a shim needs to map two
independent variables or one constant:

| Measure | Value |
|---|---|
| calls | 16,628 |
| distinct `(operand1, operand2)` pairs | **4,539** |
| distinct first operands | 2,082 |
| distinct second operands | 727 |
| most common second operand | `0000` (18.6%), then `0400` (7.5%), `0030` (6.0%) |
| most common first operand | `0000` (38.9%) |

Both sides vary widely, so `OP00` is a **general multiply, not scale-by-constant**.
That means its operands are per-object state (positions, velocities, angles) which
must be mapped variable by variable — there is no single constant to hard-code.

Two data points that look alarming but are not:
* 38.9% of first operands are `0000`, and `0000 × 0000 → 0` occurs 1,399 times.
  That is arithmetically correct, not a mis-decode.
* The streaming display-list loops at `$02:DEA8`/`$02:DF39` write
  `$86:0000,X` with `X` advancing by 6 each iteration, so those operand values
  come from ROM tables rather than from named WRAM variables. Operand pairs do
  appear verbatim in the `$83`/`$86` ROM windows (6,832 and 5,092 hits), which is
  consistent with that indexing.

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
