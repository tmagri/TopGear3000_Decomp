# Top Gear 3000 — Password System Specification

This document details the reverse-engineered password encoding, decoding, validation algorithm, and cheat keywords for **Top Gear 3000** (SNES, 1995).

A working reference implementation lives at [`tools/PasswordGenerator/`](../../tools/PasswordGenerator/) (C#, cross-platform): `make password` runs its self-tests, `make password-gen ARGS="..."` generates passwords. Every table below is cross-checked against that implementation and the ROM bytes themselves.

---

## 1. Overview & Format

Top Gear 3000 uses a **21-character Base32 password** displayed in 5 groups of 4 characters plus 1 trailing character:

```
XXXX XXXX XXXX XXXX XXXX X
```

- **Total characters:** 21
- **Bits per character:** 5 (32-symbol alphabet) → 105 bits total
- **Payload bits:** 84 bits (game state, upgrades, credits, race progress)
- **Checksum bits:** 10 bits (the last 2 characters)
- **Padding:** the remaining 11 bits of the 256-bit shift register are zero and never emitted

The pipeline is: **pack** each field (XOR-obfuscated) into a 256-bit shift register → **serialize** 19 symbols → append a **10-bit running-sum checksum** as 2 more symbols. Decoding runs the same stages in reverse; the XOR key is what makes the all-B password decode to non-zero values (§3).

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

1. **Symbol Zero:** In the custom 32-character alphabet, `'B'` corresponds to index `0` (`00000b`), so the 84 payload bits are all zero.
2. **The XOR key:** packing does **not** emit field values directly. Each field is XORed with a key byte before its bits are pushed (`$0A:BB99`, key table `$0A:BC3D`, indexed by field width):

   ```
   Index:  01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10
   Key:    DE EF BE AC AC 41 15 21 35 21 FE 89 DF AB AA CD

   Index:  11 12 13 1D
   Key:    AB 9A 78 DF   (only widths 1, 2, 3, 13 and 6 are used)
   ```

   (Full 32-byte table: `AD DE EF BE AC AC 41 15 21 35 21 FE 89 DF AB AA CD AB 9A 78 FF 77 CA 7A 51 53 F6 AE 69 78 39 38`.)

   A payload bit of 0 therefore means the **stored field value equals `key[width] & mask`**, not zero.
3. **Checksum Calculation:** the running sum (`$0A:BC32`) adds the top word of the shift register after every pushed bit. Pushing only zeros leaves the register zero, so the calculated checksum is `$000`.
4. **Checksum Comparison:** the last 2 characters are `B`,`B` = 0, and the comparator (`$0A:BD25`, invoked from the entry flow at `$0A:B2CE`) accepts `0 == 0`.
5. **Decoded Result** (verified against the ROM tables — *not* a fresh start):

   | Field | Value | Why |
   |---|---|---|
   | P1 engine / gearbox / tires / armor | **6** each | `key[3] & 7 = $AC & 7` |
   | P1 difficulty, car model | **6** | same — both past the game's own menus (see §4 ranges) |
   | P1 credits | **223** | `key[13] & $1FFF = $DF & $1FFF` |
   | P1 boost, weapons | 0 | `key[1] & 1 = 0` |
   | P2 engine..armor | **6** each | `key[3] & 7` |
   | P2 boost | **0** | 1-bit field at `$03C7`: `key[1] & 1 = 0` |
   | P2 credits | **223** | `key[13] & $1FFF` |
   | Race/progress (`$7E:0444`) | **1** | `key[6] & $3F = $41 & $3F` |
   | Mode flags (`$7E:03DC`) | **$300** | `key[2] & 3 = 3` in bits 8–9 |

   All-B loads a mid-game save with level-6 equipment and 223 credits — a mathematically valid password, but not a zeroed one.

---

## 4. Bitstream Memory Mapping (`$0A:CF61`)

When a password is validated, the 84 payload bits in the 16-word shift register (`$7E:0DAC`–`$7E:0DCB`, low word first) are unpacked by `$0A:BAFF`, which walks the field descriptor table at **`$0A:CF61`** *backward*. Each entry is 6 bytes: `{addrLo, addrHi, bank($81), $00, shift, bits}`, terminated by `addr == 0` — 30 entries, 84 bits total. Packing (`$0A:BB99`) walks the same table *forward*.

Every field value is XORed with `key[bits]` on pack and unpack (§3). Pull/push order within a field is LSB-first on pack and MSB-first assembly on unpack (the ROM accumulates `A = (A << 1) | carry`).

| # | Target RAM | Shift | Bits | Description |
|---|---|---|---|---|
| 0 | `$7E:03DC` (bit 0) | 0 | 1 | Mode flag bit 0 |
| 1 | `$7E:03DC` (bit 5) | 5 | 1 | Mode flag bit 5 |
| 2 | `$7E:03DC` (bits 8–9) | 8 | 2 | Mode flag bits 8–9 (`$300` = championship in progress) |
| 3 | `$7E:0393` | 0 | 3 | P1 difficulty 0–2 (EASY/MEDIUM/HARD menu strings at `$0A:CCAE`; bit 7 of `$0393` is the automatic/manual transmission toggle, set in-game) |
| 4 | `$7E:0394` | 0 | 3 | P1 engine level 0–5 (LV.1–LV.6; indexes the 6-entry stat table at `$86:DD41`) |
| 5 | `$7E:0395` | 0 | 3 | P1 gearbox level 0–5 (LV.1–LV.6) |
| 6 | `$7E:0396` | 0 | 3 | P1 tires level 0–5 (LV.1–LV.6) |
| 7 | `$7E:0397` | 0 | 3 | P1 armor level 0–5 (LV.1–LV.6) |
| 8 | `$7E:0398` | 0 | 1 | P1 boost equipped |
| 9 | `$7E:0399` | 0 | 1 | P1 special equipment slot 1 |
| 10 | `$7E:039A` | 0 | 1 | P1 special equipment slot 2 |
| 11 | `$7E:039B` | 0 | 1 | P1 special equipment slot 3 |
| 12 | `$7E:039B` | 0 | 1 | P1 special equipment slot 4 |
| 13 | `$7E:039C` | 0 | 1 | P1 special equipment slot 5 |
| 14 | `$7E:038E` | 0 | 13 | **P1 credits**, low 13 bits (mod 8192) of the 32-bit money counter at `$7E:038E/$7E:0390` |
| 15 | `$7E:0392` | 0 | 3 | P1 car model 0–3 (THE CHEETAH / THE DEMON / THE PHANTOM / THE PEGASUS, name strings at `$0A:CE6C`+; indexes the 7-entry shape table `$85:A118`, stride 30) |
| 16 | `$7E:03C2` | 0 | 3 | P2 difficulty 0–2 |
| 17 | `$7E:03C3` | 0 | 3 | P2 engine level 0–5 |
| 18 | `$7E:03C4` | 0 | 3 | P2 gearbox level 0–5 |
| 19 | `$7E:03C5` | 0 | 3 | P2 tires level 0–5 |
| 20 | `$7E:03C6` | 0 | 3 | P2 armor level 0–5 |
| 21 | `$7E:03C7` | 0 | 1 | P2 boost equipped |
| 22 | `$7E:03C8` | 0 | 1 | P2 special equipment slot 1 |
| 23 | `$7E:03C9` | 0 | 1 | P2 special equipment slot 2 |
| 24 | `$7E:03CA` | 0 | 1 | P2 special equipment slot 3 |
| 25 | `$7E:03CA` | 0 | 1 | P2 special equipment slot 4 |
| 26 | `$7E:03CB` | 0 | 1 | P2 special equipment slot 5 |
| 27 | `$7E:03BD` | 0 | 13 | **P2 credits**, low 13 bits (mod 8192) |
| 28 | `$7E:03C1` | 0 | 3 | P2 car model index |
| 29 | `$7E:0444` | 0 | 6 | Race / championship progress index (the planet-warp cheats write 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 — one value per planet, 5 races each) |

> [!NOTE]
> Entries 11/12 share `$7E:039B` and entries 24/25 share `$7E:03CA`, both with shift 0 — the ROM table genuinely aliases those slot pairs, so a password cannot set them to different values. This mirror of the ROM is reproduced verbatim by the generator.

> [!IMPORTANT]
> **P2's save block mirrors P1's at a constant +$2F stride** (`$038E→$03BD`, `$0392→$03C1`, `$0393→$03C2`, … `$039C→$03CB`), proven by: bank `$02:$A2AB` copying `$0393→$03C2` and `$0395→$03C4` when starting a 2-player race; bank `$03:$E455/$E46B` feeding `$03C2` and `$03C6` through the same difficulty/armor stat tables as P1; and the bank `$04:$A536–$A54D` equipment cheat writing `{boost, w1, w2, w5}` symmetrically on both sides (`$0398/$0399/$039A/$039C` and `$03C7/$03C8/$03C9/$03CB`). Entry 20 is therefore P2 **armor**, not a 3-bit boost, and `$03C7` is P2 **boost**.

### Game-legal value ranges

The bitstream can carry any value that fits a field's width, but the game only ever *writes* values from its own menus. Values past these limits make the game read past its stat tables — the classic symptoms are a glitch-colored car that cannot accelerate:

| Field | Legal range | Evidence |
|---|---|---|
| Difficulty (`$0393`/`$03C2`) | 0–2 | options menu has exactly three strings: EASY, MEDIUM, HARD (`$0A:CCAE` region) |
| Engine/gearbox/tires/armor | 0–5 | each indexes a 6-entry stat table (`$86:DCE1`, `$86:DD29`, `$86:DD41`…); level displays as stored+1 (bank `$00:$9F0A` helpers `INC` before display), so 0–5 = LV.1–LV.6 |
| Car model (`$0392`/`$03C1`) | 0–3 | car-select menu offers 4 named cars (`$0A:CE6C`+); the shape table `$85:A118` has 7 stride-30 entries before turning to junk, so 4–6 show broken graphics and 7 collides with other data |
| Credits | 0–8191 | 13-bit field (stored mod 8192) |
| Race/progress (`$0444`) | 0–63 | 6-bit field; planet warps use 0, 3, 7, …, 42 |

The all-B password above decodes to level-6 parts and difficulty/car 6 — every one of them past these limits — which is why it produces the famous glitched-car "cheat" behaviour in-game. Generators should clamp to the legal ranges; the decoder stays permissive so cheat passwords still decode.

### Serialization (`$0A:BC8A`)

19 times: pull 5 bits (MSB-first) → alphabet symbol. Then the 10-bit checksum is appended as `sym[19] = chk & $1F`, `sym[20] = (chk >> 5) & $1F`. Parsing (`$0A:BCEA`) pushes characters 18→0 (reverse order), computes the same running sum, and the comparator at `$0A:BD25` accepts when `sym[19] | sym[20]<<5 == chk & $3FF`. On success the entry flow at `$0A:B2CE` clears `$7E:03DC` bits 8–14 (`TRB #$79FF`), calls `$0A:BAFF` to unpack, and sets the password-loaded flag (`TSB #$0010`). Credits are written back exactly as decoded — no scaling — so only the low 13 bits of the money counter survive a password load.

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

The warp handlers write the race index for that planet into `$7E:0444`: 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 (12 entries; `RELAX` writes 0).

### Developer & Special Cheats

| Password | Target Handler | Description |
|---|---|---|
| `DISPLAY CREDITS` | `$0A:C004` | Immediately rolls the ending credits sequence |
| `INFODATA` | `$0A:C013` | Developer debug / telemetry mode |
| `MICK4CLAUDIA` | `$0A:C01D` | Gremlin Graphics programmer easter egg (Mick & Claudia) |
| `MICKSMELANIE` | `$0A:C018` | Gremlin Graphics programmer easter egg (Mick & Melanie) |

---

## 6. Reference Implementation — `tools/PasswordGenerator`

A cross-platform C# (.NET 10) implementation of everything above, laid out like [`RomPatcherCs`](../../../RomPatcherCs): `Tg3kPassword.csproj` at the root, `Program.cs` (CLI + MCP host), `src/PasswordCodec.cs` (the codec — every routine names its 65816 counterpart), `src/SelfTests.cs` (39-check battery), `src/McpServer.cs` (stdio MCP server).

```bash
make password            # build + run the 39-check self-test battery + cheat list
make password-gen ARGS="--planet 5 --credits 6000 --engine 7 --gearbox 6 \
                         --tires 5 --armor 4 --boost --weapons all --car 2 --diff 1"
make password-gen ARGS="--planet 3 --credits 900 --p2-engine 7 --p2-weapons all"
dotnet run --project tools/PasswordGenerator -- decode "BBBB BBBB BBBB BBBB BBBB B"
dotnet run --project tools/PasswordGenerator -- publish-info   # see csproj for RIDs
```

CLI commands: `gen` (all P1 fields, `--p2-*` for player 2, `--race N` for the raw `$7E:0444` index), `decode` (every stored field + checksum verdict), `cheats`, `selftest`, `mcp`.

The `mcp` mode is a stdio JSON-RPC MCP server (`tg3k_generate`, `tg3k_decode`, `tg3k_cheats`) with the same framing as RomPatcherCs:

```json
{ "mcpServers": { "tg3k-password": { "command": "dotnet",
  "args": ["run", "--project", "tools/PasswordGenerator", "--", "mcp"] } } }
```

### Golden vectors (independently modelled, then verified in the ROM tables)

| State | Password |
|---|---|
| All fields zero | `B7C2 3FR1 6BR9 B6R1 3BB2 Q` |
| Every field at max | `MF9L K7XN GMXC MGXN JBBY V` |
| eng 7 / gb 5 / tir 6 / arm 4 / boost, 5000 cr, race 4, car 2, diff 1 | `D7C2 3FR1 5N0S CLJT 3BBL R` |
| All `B` (decodes per §3) | `BBBB BBBB BBBB BBBB BBBB B` |

`selftest` round-trips 5000 random states (pack → serialize → parse → unpack, all fields equal, checksums matching) on top of these vectors.
