# Top Gear 3000 — Password System Specification

This document details the reverse-engineered password encoding, decoding, validation algorithm, and cheat keywords for **Top Gear 3000** (SNES, 1995).

A working reference implementation lives at [`tools/PasswordGenerator/`](../../tools/PasswordGenerator/) (C#, cross-platform): `make password` runs its self-tests, `make password-gen ARGS="..."` generates passwords. Every table below is cross-checked against that implementation and the ROM bytes themselves.

---

## 1. Overview & Format

Top Gear 3000 uses a **21-character Base32 password** displayed in 5 groups of 4 characters plus 1 trailing character:

```
XXXX XXXX XXXX XXXX XXXX X
```

- **Total characters:** 21 as stored/printed by the decomp's serializer — but the game's own password screen shows **19**, and both are the same password (see below)
- **Bits per character:** 5 (32-symbol alphabet) → 105 bits total
- **Payload bits:** 84 bits (game state, upgrades, credits, race progress)
- **Checksum bits:** 10 bits (the last 2 characters)
- **Padding:** of the 19 payload symbols, only the first **17 carry data** (85 bits ≥ the 84 state bits); symbols 17–18 are structurally always `B` (zero). The game's barcode simply omits them: **19 displayed chars = 17 payload + 2 checksum**. All three published fan codes (world-of-nintendo) validate under the checksum when read this way — e.g. `0MDW 3FJ6 R3ZT MR16 L58` → stored `$3BA` = computed `$3BA`. The full 21-char form is accepted in-game too (the parser reads 19 payload symbols regardless).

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
   | P1 paint, tires, turbo | **6** | same — past the game's own menus (see §4 ranges) |
   | P1 credits | **$0BDF thousand = $3,039,000** | `EOR $BC3D,Y` is 16-bit: word key `$ABDF & $1FFF = $0BDF` |
   | P1 boost, weapons | 0 | `key[1] & 1 = 0` |
   | P2 engine..armor | **6** each | `key[3] & 7` |
   | P2 boost | **0** | 1-bit field at `$03C7`: `key[1] & 1 = 0` |
   | P2 credits | **$0BDF thousand = $3,039,000** | same 16-bit word key |
   | Race/progress (`$7E:0444`) | **1** | `key[6] & $3F = $41 & $3F` |
   | Mode flags (`$7E:03DC`) | **$300** | `key[2] & 3 = 3` in bits 8–9 |

   All-B loads a mid-game save with level-6 equipment and $3,039,000 — a mathematically valid password, but not a zeroed one.

---

## 4. Bitstream Memory Mapping (`$0A:CF61`)

When a password is validated, the 84 payload bits in the 16-word shift register (`$7E:0DAC`–`$7E:0DCB`, low word first) are unpacked by `$0A:BAFF`, which walks the field descriptor table at **`$0A:CF61`** *backward*. Each entry is 6 bytes: `{addrLo, addrHi, bank($81), $00, shift, bits}`, terminated by `addr == 0` — 30 entries, 84 bits total. Packing (`$0A:BB99`) walks the same table *forward*.

Every field value is XORed with `key[bits]` on pack and unpack (§3). Pull/push order within a field is LSB-first on pack and MSB-first assembly on unpack (the ROM accumulates `A = (A << 1) | carry`).

| # | Target RAM | Shift | Bits | Description |
|---|---|---|---|---|
| 0 | `$7E:03DC` (bit 0) | 0 | 1 | Mode flag bit 0 — set **with** bit 5 = **2P** (`$021`, `0G1Y VSNH WYMS FNGX 9BL`); set **alone** (bit 5 clear) = **1P Split**; both clear = 1P full. Proven by the published Kraz-easy triple: full `0TDW 3FJ6 R3ZT MR16 356` (`$000`) vs split `0TDW 3FJ6 R3ZT MR16 546` (`$001`) vs 2P `0CDW M816 R3ZT MR16 90M` (`$021`) — same head symbols, only these bits differ |
| 1 | `$7E:03DC` (bit 5) | 5 | 1 | Mode flag bit 5 — the other half of the **2-player flag** (bits 0+5 = `$021`; bank `$02:$A2A0` masks `$30` of `$03DC` when deciding whether to initialise P2's part block at race start). Every published 1P code — full **and** split — leaves it clear |
| 2 | `$7E:03DC` (bits 8–9) | 8 | 2 | **Difficulty**: 0 = Easy, 1 = Medium, 2 = Hard (options strings `$0A:CCA1`/`$CCB3`/`$CCC5`). PROVEN by the published codes: the "Hard" Kraz code `0MDW 3FJ6 R3ZT MR16 L58` carries 2, the "Medium" Zosma code `CTDW 3FR1 83ZT MR16 VX6` carries 1, the 2-player code `0G1Y VSNH WYMS FNGX 9BL` carries 0. (Earlier "race-mode bits, `$300` = championship" was wrong — the `$05:EADB` ORA citation was data, not code.) |
| 3 | `$7E:0393` | 0 | 3 | **P1 engine** level 0–5 (LV.1–LV.6; indexes the top-speed tables `$86:DCE1`/`$DCED` at bank `$03:$E2FB`; display getter `$00:9F0A` loads it and `INC`s — the game shows stored+1) |
| 4 | `$7E:0394` | 0 | 3 | **P1 tires** level 0–5 (LV.1–LV.6; 6-entry grip table `$86:DD41`, bank `$03:$E32F`; display getter `$00:9F0F`) |
| 5 | `$7E:0395` | 0 | 3 | **P1 gearbox** level 0–5 (LV.1–LV.6; selects the gear-ratio table `$86:DAD9` via current gear `$021F`, bank `$03:$E2DD`; display getter `$00:9F14`) |
| 6 | `$7E:0396` | 0 | 3 | **P1 armor** level 0–5 (LV.1–LV.6; armor tables `$86:DD29`/`$DD35`, bank `$03:$E311`; display getter `$00:9F19`; shop menu lists Armor 5th at `$00:B3B0`) |
| 7 | `$7E:0397` | 0 | 3 | **P1 boost** level 0–5 (LV.1–LV.6; the shop's 6th upgrade — 6-entry boost table `$86:DD4D`, bank `$03:$E33F`/`$E499`; stored 6–7 read past the table and display as "unknown" in-game) |
| 8 | `$7E:0398` | 0 | 1 | P1 owns **Jump** (shop item 7) |
| 9 | `$7E:0399` | 0 | 1 | P1 owns **Attractor** (shop item 8) |
| 10 | `$7E:039A` | 0 | 1 | P1 owns **Warp** (shop item 9) |
| 11 | `$7E:039B` | 0 | 1 | P1 owns **White out** (shop item 11) — the status drawer's getter for the White out row reads `$039B` (`$00:9F38` via dispatch `$00:9EEA`) |
| 12 | `$7E:039B` | 0 | 1 | P1 duplicate `$039B` stream slot — the ROM table reads the byte twice; on decode the **last** duplicate wins, so this slot is shadowed by the White out entry (see the note below) |
| 13 | `$7E:039C` | 0 | 1 | P1 owns **Infra-red** (shop item 10; the Infra-red row's getter `$00:9F34` reads `$039C`) |
| 14 | `$7E:038E` | 0 | 13 | **P1 money in THOUSANDS of dollars**: after unpack, ram = `bits ^ $ABDF & $1FFF` — the field's XOR key is the 16-bit word `$ABDF` (both `EOR $BC3D,Y` sites run with M=16, so a 13-bit field consumes key bytes 13 AND 14), and the game displays the value ×1000 via the BCD converters (`$0A:BF4E` pack-side BCD→binary at `$BE92`; accept side `$0A:BF76` + `$BEA3` binary→BCD, then ×1000 as repeated-add of the `$0A:CABA` multiplier words). So 0 → $2,816,000 baseline, 8191 → $5,375,000, max useful store 5000-8191 for millions. Race winnings then add on top in BCD |
| 15 | `$7E:0392` | 0 | 3 | **P1 paint** colour 0–6 (7 options in the paintshop; shop buy handler `$00:9310`; display getter `$00:9F23`; sent to the DSP-4 alongside the shape table `$85:A118`, bank `$02:$A5E0`) |
| 16 | `$7E:03C2` | 0 | 3 | P2 engine level 0–5 (game copies P1's `$0393` here at 2P race start, bank `$02:$A2AB`) |
| 17 | `$7E:03C3` | 0 | 3 | P2 tires level 0–5 |
| 18 | `$7E:03C4` | 0 | 3 | P2 gearbox level 0–5 (copied from P1's `$0395`, bank `$02:$A2B1`) |
| 19 | `$7E:03C5` | 0 | 3 | P2 armor level 0–5 |
| 20 | `$7E:03C6` | 0 | 3 | P2 boost level 0–5 (mirrors P1's `$0397` at +$2F; same 6-entry table via bank `$03:$E499`) |
| 21 | `$7E:03C7` | 0 | 1 | P2 owns Jump |
| 22 | `$7E:03C8` | 0 | 1 | P2 owns Attractor |
| 23 | `$7E:03C9` | 0 | 1 | P2 owns Warp |
| 24 | `$7E:03CA` | 0 | 1 | P2 owns **White out** (mirrors P1's `$039B` at +$2F) |
| 25 | `$7E:03CA` | 0 | 1 | P2 duplicate `$03CA` stream slot (shadowed by the White out entry on decode) |
| 26 | `$7E:03CB` | 0 | 1 | P2 owns **Infra-red** (mirrors P1's `$039C` at +$2F) |
| 27 | `$7E:03BD` | 0 | 13 | **P2 money in thousands of dollars**, same 16-bit word key `$ABDF` |
| 28 | `$7E:03C1` | 0 | 3 | P2 paint colour 0–6 (read alongside `$85:A118` like P1's, bank `$02:$A60E`) |
| 29 | `$7E:0444` | 0 | 6 | Race / championship progress index 0-46. The 12 championship systems start at races 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 — the group starts of the race→system table `$04:A240` (47 entries; user-verified: race 24 shows SYSTEM MIRAM, race 42 KRAZ, race 3 ZOSMAR). The planet-warp cheats write exactly these values |

> [!NOTE]
> Entries 11/12 share `$7E:039B` and entries 24/25 share `$7E:03CA`, both with shift 0 — the ROM table genuinely lists those bytes twice. On **decode entry 11/24 wins** (the unpack at `$0A:BAFF` walks the table **backward**, so the *first* duplicate is stored *last* and overwrites the second; our C# Parse walks the same way). Proven by user-tested password `CV22 31P7 X08J 62NG SXC`: `$039B` stream bits 1 then 0, `$039C` 0 — the game lit **White out** only, i.e. entry 11's value survived. So entry 12/25 carries no settable state of its own (it packs the same `$039B` bit and is discarded on decode). The shop's own menu pointer table at `$00:B371` has exactly **six** special items after the parts — Boost, Jump, Attractor, Warp, Infra-red, White out (+ Posts/Cool/Crisp/Clear/EXIT UI rows) — and the status drawer pairs those rows with getters via dispatch table `$00:9EEA`: `$9F30/$9F2C/$9F28/$9F34/$9F38` read `$0398/$0399/$039A/$039C/$039B` = Jump, Attractor, Warp, **Infra-red, White out**. Note the last two are in **menu order, not RAM order** — `$039B` is White out and `$039C` is Infra-red.

> [!IMPORTANT]
> **P2's save block mirrors P1's at a constant +$2F stride** (`$038E→$03BD`, `$0392→$03C1`, `$0393→$03C2`, … `$039C→$03CB`), proven by: bank `$02:$A2AB` copying `$0393→$03C2` (engine) and `$0395→$03C4` (gearbox) when starting a 2-player race; bank `$03:$E455/$E46B` feeding `$03C2` and `$03C6` through the same stat tables as P1; and the bank `$04:$A536–$A54D` equipment cheat writing `{boost, w1, w2, w5}` symmetrically on both sides (`$0398/$0399/$039A/$039C` and `$03C7/$03C8/$03C9/$03CB`). Entry 20 is therefore P2 **armor**, not a 3-bit boost, and `$03C7` is P2 **boost**.

> [!WARNING]
> **Field identities were corrected five times on 2026-12-14** after in-game testing of generated passwords. First pass: `$0392` was mislabelled "car model" (it is **paint**) and `$0393` "difficulty" (it is **engine**) — the getters at `$00:9F0A–$9F27` all `INC` before display. Second pass: `$0396`/`$0397` were swapped (armor is `$0396`; `$0397` is the 3-bit **boost level** — the shop's 6th upgrade with its own 6-entry stat table `$86:DD4D`). Third pass: the five 1-bit fields `$0398–$039C` are not "weapon slots" but the **owned special items** Jump / Attractor / Warp / Infra-red / White out — proven by the shop menu's own pointer table at `$00:B371` listing exactly those six specials in RAM order. In-game evidence: pw `B7C2 3FR1 6CYS CW1Y BBB5 Q` (boost level 2 stored, only Jump owned) displayed "Boost and Jump active"; pw `B7C2 3FR1 5VX2 M5MJ BBB0 Q` (all five bits set) displayed "all weapons incl. unused active"; pw `B7C2 3FR1 3BR9 BKL2 BBB8 Q` (boost stored 7, nothing owned) showed boost "unknown at 7" with all slots inactive. **Fourth pass**: the 2-bit `$03DC` bits 8–9 field IS the difficulty (re-proven via the published fan codes), and the **2-player switch is `$03DC` bits 0+5** (published 2P code sets both; bank `$02:$A2A0` masks `$30`). **Fifth pass (final): `$039B`/`$039C` were swapped** — the status drawer's dispatch table `$00:9EEA` pairs the shop rows with getters `$9F34`→`$039C` (Infra-red) and `$9F38`→`$039B` (White out); user-tested password `CV22 31P7 X08J 62NG SXC` (encoded `$039B`=1, `$039C`=0) lit **White out** in-game, confirming the getter order. The password carries no car model — car choice lives in the car-select screen (names at `$0A:CE6C`+; the `A B C D` string at `$0A:CE5B` belongs to that screen, not paint). Field order, widths and addresses were never changed — only the labels moved.

### Game-legal value ranges

The bitstream can carry any value that fits a field's width, but the game only ever *writes* values from its own menus. Values past these limits make the game read past its stat tables — the classic symptoms are a glitch-colored car that cannot accelerate:

| Field | Legal range | Evidence |
|---|---|---|
| Engine/tires/gearbox/armor/boost (`$0393`–`$0397`, P2 +$2F) | 0–5 | each indexes a 6-entry stat table (boost's is `$86:DD4D`, referenced bank `$03:$E33F`/`$E499`); level displays as stored+1 (bank `$00:$9F0A` helpers `INC` before display), so 0–5 = LV.1–LV.6. Boost stored 6–7 displays as "unknown" in-game (user-verified) |
| Owned items (`$0398`–`$039C`, P2 +$2F) | bit per item | 1 = owned; five distinct items — Jump=`$0398`, Attractor=`$0399`, Warp=`$039A`, Infra-red=`$039C`, White out=`$039B` (menu order ≠ RAM order for the last two; see the note on entries 11/12) |
| Paint (`$0392`/`$03C1`) | 0–6 | 7 options in the paintshop (user-verified; the `A B C D` string at `$0A:CE5B` is the car-select screen's four car slots) |
| Money | $0 – $8,191,000 | credits field = dollars-in-thousands (word-keyed, see entry 14); 0 displays as the $2,816,000 baseline |
| Race/progress (`$0444`) | 0–46 | 6-bit field; 47 races; system groups start at 0,3,7,…,42 |
| Difficulty (`$03DC` bits 8–9) | 0–2 | exactly three options-menu entries (EASY/MEDIUM/HARD, `$0A:CCA1`+); published codes confirm 0/1/2 in use. Stored 3 (as in the all-B password) reads past the menu range |

The all-B password above decodes to level-6 parts and paint 6 — every one of them past these limits — which is why it produces the famous glitched-car "cheat" behaviour in-game. Generators should clamp to the legal ranges; the decoder stays permissive so cheat passwords still decode.

### Serialization (`$0A:BC8A`)

19 times: pull 5 bits (MSB-first) → alphabet symbol. Then the 10-bit checksum is appended as `sym[19] = chk & $1F`, `sym[20] = (chk >> 5) & $1F`. Because payload symbols 17–18 can only ever be zero (84 state bits end inside symbol 16), the game's own display omits them: the barcode is `sym[0..16] + sym[19] + sym[20]` = 19 characters, and every published code validates under that reading. Parsing (`$0A:BCEA`) pushes characters 18→0 (reverse order), computes the same running sum, and the comparator at `$0A:BD25` accepts when `sym[19] | sym[20]<<5 == chk & $3FF`. On success the entry flow at `$0A:B2CE` clears `$7E:03DC` bits 8–14 (`TRB #$79FF`), calls `$0A:BAFF` to unpack (restoring bits 0, 5, 8–9 from the password — the difficulty field), and sets the password-loaded flag (`TSB #$0010`). The credits fields unpack through the 16-bit key word `$ABDF` and hold **money in thousands** — the shop shows `(field ^ $ABDF) × 1000` dollars, with race winnings added afterwards in BCD (see field 14).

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

A cross-platform C# (.NET 10) implementation of everything above, laid out like [`RomPatcherCs`](../../../RomPatcherCs): `Tg3kPassword.csproj` at the root, `Program.cs` (CLI + MCP host), `src/PasswordCodec.cs` (the codec — every routine names its 65816 counterpart), `src/SelfTests.cs` (56-check battery incl. the three published codes), `src/McpServer.cs` (stdio MCP server).

```bash
make password            # build + run the 60-check self-test battery + cheat list
make password-gen ARGS="--planet 5 --credits 6000000 --engine 5 --gearbox 5 \
                         --tires 5 --armor 5 --boost 5 --paint 4 --owned all --diff 2"
dotnet run --project tools/PasswordGenerator -- decode "BBBB BBBB BBBB BBBB BBBB B"
dotnet run --project tools/PasswordGenerator -- decode "0MDW 3FJ6 R3ZT MR16 L58"   # 19-char barcode form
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
| eng 5 / gb 4 / tir 3 / boost 2, Jump+Warp owned, 5000 cr, race 4, paint 2 | `D7C2 3FR1 5N0S HYHP 3BBJ R` |
| Published: Kraz, 1P full, HARD, max upgrades (19-char) | `0MDW 3FJ6 R3ZT MR16 L58` |
| Published: Zosma, 1P full, MEDIUM, max upgrades (19-char) | `CTDW 3FR1 83ZT MR16 VX6` |
| Published: 2-player setup (19-char) | `0G1Y VSNH WYMS FNGX 9BL` |
| All `B` (decodes per §3) | `BBBB BBBB BBBB BBBB BBBB B` |

`selftest` round-trips 5000 random states (pack → serialize → parse → unpack, all fields equal, checksums matching) on top of these vectors.
