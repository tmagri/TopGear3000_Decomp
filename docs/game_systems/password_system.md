# Top Gear 3000 — Password System Specification

This document details the reverse-engineered password encoding, decoding, validation algorithm, and cheat keywords for **Top Gear 3000** (SNES, 1995).

---

## 1. Overview & Format

Top Gear 3000 uses a **21-character Base32 password** displayed in 5 groups of 4 characters plus 1 trailing character:

```
XXXX XXXX XXXX XXXX XXXX X
```

- **Total characters:** 21
- **Bits per character:** 5 (32-symbol alphabet)
- **Total bitstream length:** $21 \times 5 = 105\text{ bits}$
- **Payload bits:** 95 bits (game state, upgrades, credits, planet)
- **Checksum bits:** 10 bits (2 Base32 characters)

---

## 2. Base32 Alphabet

The 32-character alphabet is stored in ROM at **Bank `$0A`, address `$BC5F`**:

```
Index:  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F
Char:    B  C  D  F  G  H  J  K  L  N  ?  P  Q  R  S  T

Index:  10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F
Char:    V  W  X  Y  Z  0  1  2  3  4  5  6  7  8  9  M
```

> [!NOTE]
> Notice the excluded characters: vowels `A`, `E`, `I`, `O`, `U` are omitted to avoid generating offensive random words. Symbol `10` is `?`, and symbol `31` is `M`.
> Crucially, **symbol 0 is `'B'`**.

---

## 3. The "BBBB BBBB BBBB BBBB BBBB B" Password

A well-known phenomenon in Top Gear 3000 is that entering all `B`s (`BBBB BBBB BBBB BBBB BBBB B`) is accepted as a valid password.

### Why Does It Work?

1. **Symbol Zero:** In the custom 32-character alphabet, `'B'` corresponds to index `0` (`00000b`).
2. **Payload:** A string of all `B`s decodes into a 95-bit payload of all zeros (`$00`).
3. **Checksum Calculation:**
   - The game's checksum routine (`$0A:BC32` and `$0A:BBD7`) computes an arithmetic running sum over the bitstream words:
     $$\text{Checksum} = \sum \text{Words} \pmod{1024}$$
   - Since every bit in the payload is `0`, the calculated 10-bit checksum is strictly `$0000`.
4. **Checksum Comparison:**
   - The password's checksum characters are the last 2 characters (characters 20 and 21), which are also `B` and `B`.
   - `B` and `B` decode to $(0 \ll 5) \mid 0 = 0$.
   - The comparator at `$0A:BD66` checks:
     ```asm
     CMP $92    ; compare password checksum with calculated checksum
     BEQ valid  ; 0 == 0 -> match!
     ```
   - The checksum check passes with zero errors.
5. **Decoded Result:**
   - Planet: `0` (First planet)
   - Player 1 Equipment: Level 0 (Stock engine, gearbox, tires, armor, boost)
   - Player 1 Credits: `$0000` (0 credits)
   - Player 2 Equipment: Level 0
   - Mode: Standard 1-player championship

Entering all `B`s acts as a mathematically valid "fresh start" password.

---

## 4. Bitstream Memory Mapping (`$0A:CF65`)

When a password is validated, the 95 bits in the 16-word shift buffer (`$0DCA`–`$0DAC`) are unpacked according to the field table at `$0A:CF65`:

| Field | Bit Length | Target RAM Address | Description |
|---|---|---|---|
| Mode Flag 0 | 1 bit | `$7E:03DC` (bit 0) | Game mode flag |
| Mode Flag 5 | 1 bit | `$7E:03DC` (bit 5) | Game mode flag |
| P1 Difficulty/Type | 2 bits | `$7E:0393` | Difficulty / transmission selection |
| P1 Engine Level | 3 bits | `$7E:0394` | Engine upgrade level (0–7) |
| P1 Gearbox Level | 3 bits | `$7E:0395` | Transmission/gearbox upgrade (0–7) |
| P1 Tires Level | 3 bits | `$7E:0396` | Tires upgrade level (0–7) |
| P1 Armor Level | 3 bits | `$7E:0397` | Armor/body upgrade level (0–7) |
| P1 Boost Level | 3 bits | `$7E:0398` | Nitro/boost upgrade level (0–7) |
| P1 Weapon 1 | 1 bit | `$7E:0399` | Special equipment slot 1 |
| P1 Weapon 2 | 1 bit | `$7E:039A` | Special equipment slot 2 |
| P1 Weapon 3 | 1 bit | `$7E:039B` (bit 0) | Special equipment slot 3 |
| P1 Weapon 4 | 1 bit | `$7E:039B` (bit 1) | Special equipment slot 4 |
| P1 Weapon 5 | 1 bit | `$7E:039C` | Special equipment slot 5 |
| P1 Active | 1 bit | `$7E:038E` | Player 1 participation flag |
| P1 Credits | 13 bits | `$7E:0392` | Bank credits ($0 to $8,191 × multiplier) |
| P2 Equipment | 24 bits | `$7E:03C2`–`$7E:03CB` | Player 2 upgrades (Engine, Gearbox, etc.) |
| P2 Active | 1 bit | `$7E:03BD` | Player 2 participation flag |
| P2 Credits | 13 bits | `$7E:03C1` | Player 2 bank credits |
| Planet Number | 3 bits | `$7E:0444` | Championship planet progression (0–7) |

---

## 5. Secret Cheat Keyword Passwords

Before the standard 21-character Base32 parser runs, the input string is checked against a secret keyword table at **Bank `$0A`, address `$CDAB`** (subroutine `$0A:B35B`).

Strings in this table are stored obfuscated with `XOR $9A` (`EOR #$9A` in 65816 assembly).

### Planet Warp Cheats

Entering any of the following planet names as a password jumps directly to that planet in Championship mode:

| Password | Target Handler | Effect |
|---|---|---|
| `RELAX` | `$0A:BD9D` | Warp to Planet 1 |
| `MERAK` | `$0A:BDEC` | Warp to Planet Merak |
| `ZOSMAR` | `$0A:BDF1` | Warp to Planet Zosma |
| `SARIN` | `$0A:BDF6` | Warp to Planet Sarin |
| `ALDERAM` | `$0A:BDFB` | Warp to Planet Alderam |
| `KAJAM` | `$0A:BE00` | Warp to Planet Kajam |
| `LESATH` | `$0A:BE05` | Warp to Planet Lesath |
| `MIRAM` | `$0A:BE0A` | Warp to Planet Miram |
| `SUBRAT` | `$0A:BE0F` | Warp to Planet Subrat |
| `TOYGETA` | `$0A:BE14` | Warp to Planet Toygeta |
| `VEGA 5` | `$0A:BE19` | Warp to Planet Vega 5 |
| `NAOSPHEIN` | `$0A:BE1E` | Warp to Planet Naosphein |
| `KRAZ` | `$0A:BE23` | Warp to Planet Kraz |

### Developer & Special Cheats

| Password | Target Handler | Description |
|---|---|---|
| `DISPLAY CREDITS` | `$0A:C004` | Immediately rolls the ending credits sequence |
| `INFODATA` | `$0A:C013` | Developer debug / telemetry mode |
| `MICK4CLAUDIA` | `$0A:C01D` | Gremlin Graphics programmer easter egg (Mick & Claudia) |
| `MICKSMELANIE` | `$0A:C018` | Gremlin Graphics programmer easter egg (Mick & Melanie) |
