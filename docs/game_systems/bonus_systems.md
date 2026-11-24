# Top Gear 3000 — Bonus & Reward Systems Reference

> [!NOTE]
> Scope: the prize / qualification / hidden-award tables the game displays after
> a race, how credits are packed into a password, and the per-race message
> tables. Every address and byte sequence below was read out of
> `baserom/baserom.sfc` and, where the region is decoded, cross-checked against
> `src/asm/`.
>
> **Read the verdict column.** This document separates what the ROM bytes prove
> from what is still a hypothesis. §7 is the authoritative summary; do not quote
> a value from §2–§6 as measured unless §7 lists it as established.
>
> Companion docs: [`password_system.md`](./password_system.md) for the bitstream,
> [`bonus_credits.md`](./bonus_credits.md) for the earlier narrower write-up,
> [`../memory_map/wram_map.md`](../memory_map/wram_map.md) for measured WRAM.

---

## 1. Two Unrelated "Bonus" Concepts

The game calls two different things "bonus". Conflating them is the main reason
the older notes drifted.

| Concept | What it is | Where it lives |
|---|---|---|
| **Post-race awards** | Prize by finishing position, qualification result, five hidden `SECRET BONUS` awards | Bank `$01` text records, `$D431`–`$D68B` |
| **In-race pickups** | Track items: `+4000 CREDITS`, `FULL BOOST`, `SPEEDUP`, … | Bank `$03` pointer table at `$A094`, records in bank `$05` at `$A118` |

---

## 2. The Text Record Format (Bank `$01`)

Result strings are **not** a flat array of NUL-terminated strings. Two distinct
encodings are interleaved in the same region, and both were confirmed by walking
the bytes.

### A. Encoding A — length-prefixed records

```
01 00 14 <n> 00 <text> 00
```

* `01 00 14` — fixed 3-byte header (type, type, attribute)
* `<n>` — payload length **including a 4-byte overhead**, so
  `len(text) == n - 4`
* `00` — mandatory pad byte before the text
* `<text>` — exactly `n - 4` printable ASCII characters, **not** NUL-terminated
* `00` — terminator

Record total size is `n + 2` bytes. Verified against every prize, result and
qualification string in the block — for all twelve, `n - (len(text) + 4) == 0`
exactly:

| Record | `n` | text | `n-4` = len |
|---|---|---|---|
| `$D4E9` | `12` | `100000 CREDITS` | 14 ✓ |
| `$D4FD` | `11` | `80000 CREDITS` | 13 ✓ |
| `$D510` | `11` | `70000 CREDITS` | 13 ✓ |
| `$D523` | `11` | `60000 CREDITS` | 13 ✓ |
| `$D536` | `11` | `50000 CREDITS` | 13 ✓ |
| `$D549` | `11` | `40000 CREDITS` | 13 ✓ |
| `$D55C` | `11` | `30000 CREDITS` | 13 ✓ |
| `$D56F` | `11` | `20000 CREDITS` | 13 ✓ |
| `$D582` | `11` | `10000 CREDITS` | 13 ✓ |
| `$D595` | `0C` | `NO PRIZE` | 8 ✓ |
| `$D5A3` | `10` | `QUALIFIED IN` | 12 ✓ |
| `$D5B5` | `15` | `FAILED TO QUALIFY` | 17 ✓ |

> [!IMPORTANT]
> A parser that treats `<n>` as the string length will over-read by 4 bytes on
> every record. A parser that NUL-terminates will run into the next record's
> `01 00 14` header. Both mistakes are easy to make and both were made while
> writing this document — hence the explicit table.

### B. Encoding B — the ordinal block

The position labels are a **single record** with a different internal format: a
3-byte header, then 20 `<len16 LE><text>` pairs with **no** NUL terminators and
no per-entry header.

```
$D44F: 01 00 14            <- one header for the whole block
$D452: 03 00 "1ST"         <- len16 = 3, text 3 bytes
$D457: 03 00 "2ND"
...
$D47F: 04 00 "10TH"        <- len16 = 4
...
$D4BB: 04 00 "20TH"        <- last entry, ends at $D4C0
```

Verified by parsing: 20 records, `1ST`–`9TH` at `len16 = 3` and `10TH`–`20TH` at
`len16 = 4`, ending exactly at `$D4C0`.

This is why a naive scan of the region looks like garbage: the ordinals are a
length-prefixed list inside one record, while the prize strings are individual
records each with their own header. **Two formats, one region.**

### C. `DID NOT FINISH` is a bare string

After `20TH`, the bytes `14 00` at `$D4C1` are the attribute word that follows
the ordinal block, then `DID NOT FINISH` runs `$D4C3`–`$D4D0`. It has **no**
`01 00 14` header of its own and no length prefix — it is terminated only by the
`00` at `$D4D1`.

The next record begins at `$D4D4` with header `01 00 14` and length `$13`, whose
payload is a mixed binary+text blob (`POSITION` plus control words). That blob is
layout data, not a message — treat it as opaque.

---

## 3. Prize Table by Finishing Position

Strings only — see §7 for why no binary award table is claimed.

| Position | Displayed | ROM record |
|---|---|---|
| 1st | `100000 CREDITS` | `$D4E9` |
| 2nd | `80000 CREDITS` | `$D4FD` |
| 3rd | `70000 CREDITS` | `$D510` |
| 4th | `60000 CREDITS` | `$D523` |
| 5th | `50000 CREDITS` | `$D536` |
| 6th | `40000 CREDITS` | `$D549` |
| 7th | `30000 CREDITS` | `$D55C` |
| 8th | `20000 CREDITS` | `$D56F` |
| 9th | `10000 CREDITS` | `$D582` |
| 10th–20th | `NO PRIZE` | `$D595` |

`10th`–`20th` share **one** string. The ordinal still comes from the position
table (§4), so the screen reads e.g. `14TH` over `NO PRIZE`.

This region ships in `src/asm/bank01/bank01_code.asm` as `db` bytes covering
`$D4BA`–`$D5FA`. It is **not** decoded into instructions yet, so a `file:line`
citation would be misleading — the authoritative reference is the ROM address.

---

## 4. Position, Countdown and Lap Tables (Bank `$03`)

These are genuine 16-bit pointer tables; every word was decoded.

### A. Countdown + first ordinals — `$03:A006`

| Slot | Pointer | String |
|---|---|---|
| `$A006` | `$A27E` | *(empty)* |
| `$A008` | `$A27E` | *(empty)* |
| `$A00A` | `$A27F` | `3` |
| `$A00C` | `$A281` | `2` |
| `$A00E` | `$A283` | `1` |
| `$A010` | `$A285` | `GO!` |
| `$A012` | `$A289` | `1ST` |
| `$A014` | `$A28D` | `2ND` |
| `$A016` | `$A291` | `3RD` |
| `$A018` | `$A295` | `4TH` |

### B. Full finishing-order table — `$03:A02A`–`$03:A078`

20 consecutive pointers, `$A289` (`1ST`) through `$A2DF` (`20TH`). The same
20-string run `$A289`–`$A2DF` is also pointed at again from
`$03:A052`–`$03:A078`, i.e. two identical 20-entry tables.

### C. Lap announcements — `$03:A01A`–`$03:A028`

| Slot | Pointer | String |
|---|---|---|
| `$A01A` | `$A2E4` | `FINAL LAP` |
| `$A01C` | `$A2EE` | `2 LAPS LEFT` |
| `$A01E` | `$A2FA` | `3 LAPS LEFT` |
| `$A020` | `$A306` | `4 LAPS LEFT` |
| `$A022` | `$A312` | `5 LAPS LEFT` |
| `$A024` | `$A31E` | `6 LAPS LEFT` |
| `$A026` | `$A32A` | `7 LAPS LEFT` |
| `$A028` | `$A336` | `8 LAPS LEFT` |

The `FINAL LAP` slot is read by `LDA.l $83A006,X` at `bank02_code.asm:3255`
(`$02:A14A`) and `bank02_code.asm:3275` (`$02:A16E`, the player-position path) —
that is the same table base `$A006`, indexed past the countdown entries. The same
table is read twice more at `bank02_code.asm:5077` (`$02:B1A1`) and
`bank02_code.asm:5097` (`$02:B1C5`).

### D. Other race messages

Adjacent pointers used by the same HUD: `$03:A07A`→`$A342` `RECHARGE!`,
`$A07C`→`$A34C` `REPAIR!`, `$A07E`→`$A354` `RACE OVER!`.

---

## 5. The Five `SECRET BONUS` Awards

### A. The names and their amounts

| Award | Name address | Amount address | Amount |
|---|---|---|---|
| A | `$D5D9` | `$D5EB` | `30000 CREDITS` |
| B | `$D5FE` | `$D610` | `50000 CREDITS` |
| C | `$D623` | `$D635` | `70000 CREDITS` |
| D | `$D648` | `$D65A` | `40000 CREDITS` |
| E | `$D66D` | `$D67F` | `20000 CREDITS` |

The amounts are **not** monotonic: C is the largest at 70,000, then B at 50,000,
then D at 40,000, A at 30,000, and E smallest at 20,000. Any hypothesis of the
form "later bonus is worth more" is contradicted by the data.

> [!WARNING]
> **This sub-block does not follow Encoding A.** The prize strings in §2 use
> `01 00 14 <n>` with `n = len(text) + 4`; the secret-bonus strings do **not**.
> Their length byte is `00` (`$D5FE` onward) or absent (`$D5D9`), and the only
> thing separating entries is the NUL terminator plus the fixed
> `01 00 14 00 00` / `01 00 14 <len>` inter-entry bytes. Measured
> `n - (len(text) + 4)` for these ten records is **−17, −18, or +91** — never 0.
>
> Do **not** reuse the §2A parser here. Read this block as NUL-terminated
> strings at fixed addresses, which is exactly what the `$D5CF` pointer array
> provides.

### B. The pointer array — and its real consumer

Immediately after `FAILED TO QUALIFY` sits a five-word array:

```
$D5CF: D9 D5  FE D5  23 D6  48 D6  6D D6
       └─$D5D9 └─$D5FE └─$D623 └─$D648 └─$D66D
```

Exactly the five name addresses in order. And unlike the earlier assumption in
this project's notes, **this array is read**:

```
bank00/engine.asm (disassembly of $00:EA09):
    LDX  $4A
    LDA  $81D5CF,X      ; $EA0B: BF CF D5 81   <- reads the array
    TAY
```

`$4A` is a small index; the loaded value is then used as a **source offset** into
a `$81:xxxx` copy loop (`JSR loc_EBF7`), not as a code pointer. So the array is
a *selector for which award text to copy*, which is consistent with `$4A`
stepping through award slots.

> [!NOTE]
> An operand-level scan of the whole ROM for every absolute, indexed and long
> instruction form whose operand is `$D5CF` returns **exactly one** hit:
> `$00:EA0B`. There is no second reader, and no `JSR ($D5CF,X)` indirect
> dispatch — the array is data for a copy routine, not a jump table.

### C. What selects an award is still unknown

`$4A` is the index, but what writes `$4A` before `$EA09` is not established
here. Nothing in the six shipped recordings reached any `SECRET BONUS` string —
both the `race` and `championship` recordings end on a `DID NOT FINISH` path and
`$7E:03DC` returns to demo. Candidate triggers that fit the bytes but are
**unverified**: win every track, beat a hidden lap threshold, finish with a full
meter, or collect every pickup.

---

## 6. Credits: Packing, Range and the Single Writer

### A. Where they live

| Variable | Address | Password field width |
|---|---|---|
| P1 credits | `$7E:0392` | 13 bits |
| P2 credits | `$7E:03C1` | 13 bits |

The width is read from the password descriptor table at `$0A:CF60`. Each
descriptor is 6 bytes, `width, addr-lo, addr-hi, bank, 00, 00`:

```
$0A:CFBA  0D 92 03 81 00 00   -> width $0D = 13 bits -> $81:0392
$0A:D008  0D C1 03 81 00 00   -> width $0D = 13 bits -> $81:03C1
```

13 bits caps the *stored* value at `$1FFF` = 8,191, while the prize strings go to
100,000. A scale factor must therefore exist between award and storage. Its
location is **not** established (§7).

### B. Exhaustive write-site scan

A scan for every store/mutate opcode (`STA`, `STZ`, `STX`, `STY`, `INC`, `DEC`,
`ASL`, `LSR`, `ROL`, `ROR`, `TSB`, `TRB`) with operand `$0392` or `$03C1`
returns exactly two instructions in the entire 1 MB ROM:

| Instruction | ROM address | Meaning |
|---|---|---|
| `STA $0392,X` | `$00:9310` | the **only** writer of P1 credits |
| `TSB $03C1` | `$1E:CAFA` | bit-set on P2 credits (bank `$1E`, undecoded region) |

There is **no** `STA $03C1` anywhere. P2 credits are therefore only ever
bit-set, never assigned — worth knowing before anyone "fixes" the P2 path.

### C. The writer runs in 8-bit A

`$00:9310` sits inside a `db` run the code map has not promoted to instructions
(the `$930A`–`$93FB` data block in `src/asm/bank00/engine.asm`):

```
; $930A: A6 94         LDX $94
; $930C: E2 20         SEP #$20        <- 8-bit accumulator
; $930E: A5 4A         LDA $4A
; $9310: 9D 92 03      STA $0392,X     <- writes ONE byte
; $9313: C2 20         REP #$20
; $9315: 22 DB E4 80   JSL $80E4DB
; $9319: 60            RTS
```

Two consequences:

1. Credits are frequently written **byte-wide**. The renderer at `$02:A5E0`
   matches this: `LDA $0392 : AND #$00FF` (`bank02/bank02_code.asm:3715`) reads
   only the low byte.
2. Note the index register is `$94` and the value register is `$4A`, which is
   *the same `$4A`* that indexes the `SECRET BONUS` array at `$00:EA0B`. The
   award copy loop and this credit writer are in the same code neighbourhood
   and share a register.

### D. Confirmed readers

| `LDA $0392,Y` | `$00:9F23` | `bank00/engine.asm:1655` | Shop upgrade-level display |
| `LDA $0392,Y` | `$00:E64A` | `bank00/engine.asm:8363` | Post-race credit text |
| `LDA $0392` | `$02:A5E0` | `bank02/bank02_code.asm:3715` | Award animation, low byte |
| `LDA $03C1` | `$02:A60E` | `bank02/bank02_code.asm:3730` | P2 award animation |

### E. The traces never earn anything

Across all six recordings `$7E:0392` stays `0` and `$7E:03C1` only flips between
`0` and `1`, with at most 8 writes each:

```
race          $7E:0392 writes=8  changes=0  values=[0]
championship  $7E:0392 writes=2  changes=0  values=[0]
shop          $7E:0392 writes=6  changes=0  values=[0]
race          $7E:03C1 writes=8  changes=1  values=[0,1]
```

Those `0/1` values are participation flags living on the adjacent bytes
(`$7E:038E`, `$7E:03BD`) bleeding into the word read. **No award arithmetic has
ever executed under observation**, which is why §3 is a table of strings rather
than a table of numbers.

### F. Difficulty and planet

| Variable | Address | Password width | Note |
|---|---|---|---|
| Difficulty / transmission | `$7E:0393` | 2 bits | Values 0–5 (`CMP #$0005`, `bank02/bank02_code.asm:3426`) |
| Planet | `$7E:0444` | 3 bits | 0–7 |

Code branches on these, but **no** difficulty × prize table exists in ROM: the
prize records in §3 are indexed by finishing position only, and no binary
`100000/80000/…` array was found. The difficulty multiplier asserted in
`bonus_credits.md` §2 is **not supported by any data located here**.

---

## 7. Verdict Summary

### Established (direct ROM bytes, reproducible)

* Both text encodings (§2A, §2B): Encoding A's `n == len(text) + 4` rule holds
  for all twelve prize/result/qualification records; Encoding B's ordinal block
  parses as 20 `<len16><text>` pairs ending exactly at `$D4C0`.
* **The `SECRET BONUS` sub-block uses neither encoding** — its length bytes are
  `00` or absent. See §5A.
* The nine prize strings and their addresses; one shared `NO PRIZE` for 10–20.
* `DID NOT FINISH` is a bare string with no header of its own.
* The complete `$03:A006` / `$03:A02A` / `$03:A01A` / `$03:A094` pointer tables.
* The five `SECRET BONUS` names, amounts, order (30/50/70/40/20 k) and the
  `$D5CF` array contents.
* `$D5CF` has exactly one consumer, `$00:EA0B`, an indexed copy, not a jump.
* Credits are 13-bit fields at `$7E:0392` / `$7E:03C1`.
* `$00:9310` is the only writer of P1 credits and it runs with 8-bit A.
* `$1E:CAFA` (`TSB $03C1`) is the only mutator of P2 credits; there is no
  `STA $03C1` in the ROM.
* No recording ever earns credits.

### Open

* Which routine computes the award amount (best lead: callee chain of
  `JSL $80E4DB`, reached from `bank00/engine.asm:531`).
* The 13-bit-field → displayed-credits scale factor.
* What writes `$4A` before the `SECRET BONUS` copy at `$EA09`.
* Whether a difficulty multiplier exists at all.
* Whether pickup amounts are numeric or string-derived (the bank `$05` `$A118`
  records are 30-byte structures ending in a 12-byte ramp — animation, not
  amounts).

### Cheapest way to close the gap

Record a race that **wins**. `tools/trace/race.lua` currently DNFs.

```bash
# after teaching tools/trace/race.lua a winning schedule:
python3 tools/trace/run_trace.py --mode race
python3 tools/wramcheck.py data/trace_wram/race.wram.gz --timeline 0392
python3 tools/wramcheck.py data/trace_wram/race.wram.gz --timeline 03C1
```

`--timeline` prints the word at every snapshot, so a real balance appears as a
step change instead of today's `0/1` noise. That single recording converts most
of §7's "Open" list into measurements.
