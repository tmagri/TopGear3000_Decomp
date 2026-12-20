// PasswordCodec.cs - Top Gear 3000 (SNES, 1995) password encoder / decoder.
//
// This is a line-for-line port of the game's own 65816 code in bank $0A. Every
// routine below names the ROM address it mirrors, so the behaviour can be
// checked against src/asm/bank0A/bank0A_code.asm:
//
//   ROM          Purpose                         Ported as
//   $0A:BB99     pack RAM fields -> shift reg     Pack()
//   $0A:BBF4     push N bits (LSB-first)          ShiftRegister.Push()
//   $0A:BC32     running checksum ($92 += $0DCA)  inside Push()
//   $0A:BC8A     serialize reg -> 21 symbols      Serialize()
//   $0A:BB5C     pull 5 bits off the top          ShiftRegister.Pull()
//   $0A:BCEA     parse 21 symbols -> shift reg    Parse()
//   $0A:BD25     compare checksums                Parse() -> ChecksumMatches
//   $0A:BAFF     unpack shift reg -> RAM fields   Unpack()
//
// Nothing here reads the ROM at runtime; the three tables the game uses
// (alphabet, XOR key, field descriptors) are inlined as constants below and
// were extracted from baserom.sfc at the addresses in the comments.
//
// Format recap (see docs/game_systems/password_system.md):
//   21 chars, 5 bits each, custom 32-symbol alphabet
//   19 payload symbols = 95 bits, of which 84 carry state; symbols 17-18 are
//     pure zero pad (85 bits would already cover all 84), so the game's own
//     barcode omits them -> the 19-char form = 17 payload + 2 checksum.
//     Parse() accepts BOTH; GenerateMinimal() emits the 19-char form.
//    2 checksum symbols = 10-bit running sum of the shift register's top word

namespace Tg3kPassword;

/// <summary>32-symbol alphabet at $0A:BC5F. Index 0 == 'B'.</summary>
public static class Alphabet
{
    public const string Chars = "BCDFGHJKLN?PQRSTVWXYZ0123456789M";

    public static char ToChar(int index) => Chars[index & 0x1F];

    public static int ToIndex(char c)
    {
        int i = Chars.IndexOf(char.ToUpperInvariant(c));
        if (i < 0) throw new FormatException($"'{c}' is not a valid password symbol (alphabet: {Chars})");
        return i;
    }
}

/// <summary>
/// One row of the field descriptor table at $0A:CF61.
/// Each ROM entry is 6 bytes: {addrLo, addrHi, bank, $00, shift, bits}.
/// </summary>
public sealed record Field(
    string Name,        // human-readable label
    int Address,        // $7E:xxxx WRAM address the game reads/writes
    int Shift,          // LSR count applied to the 16-bit RAM word ($0A:B15E)
    int Bits,           // field width; also the index into the XOR key table
    string Description)
{
    public int Mask => (1 << Bits) - 1;
}

/// <summary>
/// The 30 field descriptors in table order. The game walks this FORWARD when
/// packing ($BB99) and BACKWARD when unpacking ($BAFF).
/// </summary>
public static class FieldTable
{
    // XOR key at $0A:BC3D, indexed by field width (Bits).
    public static readonly byte[] XorKey =
    {
        0xAD, 0xDE, 0xEF, 0xBE, 0xAC, 0xAC, 0x41, 0x15,
        0x21, 0x35, 0x21, 0xFE, 0x89, 0xDF, 0xAB, 0xAA,
        0xCD, 0xAB, 0x9A, 0x78, 0xFF, 0x77, 0xCA, 0x7A,
        0x51, 0x53, 0xF6, 0xAE, 0x69, 0x78, 0x39, 0x38,
    };

    /// <summary>
    /// The key word the ROM actually EORs. Both pack ($0A:BBC6) and unpack
    /// ($0A:BB2F) run `EOR $BC3D,Y` with **M=16**, so the operand is TWO key
    /// bytes: XorKey[bits] in the low byte and XorKey[bits+1] in the high.
    /// For fields up to 8 bits the `&amp; mask` afterwards drops the high byte,
    /// so nothing changes — but the 13-bit credit fields keep bits 8-12, and
    /// their effective key is $ABDF &amp; $1FFF = $0BDF, not $DF. That high half
    /// is why a generated "0 credits" password showed $2,816,000 in the game:
    /// the credits field is money in THOUSANDS (ram = field ^ $ABDF &amp; $1FFF,
    /// displayed ×1000). Proven against six in-game observations, 6/6 exact.
    /// </summary>
    public static ushort XorKeyWord(int bits) => (ushort)(XorKey[bits] | (XorKey[bits + 1] << 8));

    public static readonly Field[] All =
    {
        // -- Player 1 ------------------------------------------------------
        // Byte map proven by the shop itself: the shop menu's own pointer
        // table at $00:B371 lists "Paintshop Engine Tires Gearbox Armor
        // Boost Jump Attractor Warp Infra-red White out (+ Posts Cool Crisp
        // Clear EXIT)" — one entry per RAM byte, in exactly the order
        // $0392..$039C. So Boost ($0397) is a 3-bit LEVEL like the other
        // parts (stock 6-entry table $86:DD4D, bank03 $E33F; stored 6/7 are
        // only valid in the SA-1 edition build with TG_SA1_PARTTABLE=1),
        // and $0398..$039C are the five
        // OWNED special items: Jump, Attractor, Warp, Infra-red, White out.
        // The ROM's field table encodes $039B twice (two entries, same bit) —
        // that duplicated bit is the "unused" extra slot visible in-game.
        // Display getters ($00:9F0A-$9F27) INC before showing, so part
        // levels display as stored+1. bank03 physics init ($E2DD-$E342)
        // wires $0393 -> top-speed tables $86:DCE1/$DCED, $0395 ->
        // gear-ratio table via $021F, $0396 -> armor tables $86:DD29/$DD35.
        // Each shop buy handler stores its item code with $80 OR'd in
        // (e.g. $00:963F); the password keeps the low bits.
 new("ModeFlag0", 0x03DC, 0, 1, "Mode flag bit 0 — set WITH bit 5 = 2P ($021); set ALONE (bit 5 clear) = 1P Split; both clear = 1P full. PROVEN by the published Kraz-easy triple: full 0TDW 3FJ6 R3ZT MR16 356 ($000) vs split 0TDW 3FJ6 R3ZT MR16 546 ($001) vs 2P 0CDW M816 R3ZT MR16 90M ($021) — same head symbols, only these bits differ"),
 new("ModeFlag5", 0x03DC, 5, 1, "Mode flag bit 5 — the other half of the 2P flag (bits 0+5 = $021); every published 1P code, full AND split, leaves it clear"),
        new("Difficulty",    0x03DC, 8, 2,  "Game difficulty: 0=Easy, 1=Medium, 2=Hard (options strings $0A:CCA1; PROVEN by published codes — the 'Hard' Kraz code carries 2, the 'Medium' Zosma code 1; was once mislabelled 'race-mode bits')"),
        new("P1Engine",      0x0393, 0, 3,  "P1 engine level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; indexes top-speed tables $86:DCE1/$DCED, bank03 $E2FB; display getter $00:9F0A)"),
        new("P1Tires",       0x0394, 0, 3,  "P1 tires level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; grip table $86:DD41, bank03 $E32F; display getter $00:9F0F)"),
        new("P1Gearbox",     0x0395, 0, 3,  "P1 gearbox level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; indexes gear-ratio table $86:DAD9 via $021F, bank03 $E2DD; display getter $00:9F14)"),
        new("P1Armor",       0x0396, 0, 3,  "P1 armor level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; tables $86:DD29/$DD35, bank03 $E311; display getter $00:9F19; shop menu lists Armor 5th, $00:B3B0)"),
        new("P1Boost",       0x0397, 0, 3,  "P1 boost level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; boost table $86:DD4D, bank03 $E33F/$E499 — the shop's 6th item; stock ROM reads past the table at 6-7)"),
        new("P1Jump",        0x0398, 0, 1,  "P1 owns Jump (shop item 7)"),
        new("P1Attract",     0x0399, 0, 1,  "P1 owns Attractor (shop item 8)"),
        new("P1Warp",        0x039A, 0, 1,  "P1 owns Warp (shop item 9)"),
        new("P1White",       0x039B, 0, 1,  "P1 owns White out (shop item 11; the ROM field table lists $039B twice — this entry wins on decode because the unpack walks the table BACKWARD, storing entry 11 last)"),
        new("P1UnusedInfra", 0x039B, 0, 1,  "P1 duplicate $039B stream slot — DISCARDED on decode (entry 11 = P1White is stored after it by the backward walk); proven by CV22 31P7 X08J 62NG SXC: stream 1,0 -> game lit White out"),
        new("P1Infra",       0x039C, 0, 1,  "P1 owns Infra-red (shop item 10; display getter $00:9F34 reads $039C)"),
        new("P1Credits",     0x038E, 0, 13, "P1 money in THOUSANDS of dollars, XOR-keyed with the word $ABDF (EOR $BC3D,Y is 16-bit): ram = bits ^ $0BDF, displayed ×1000"),
        new("P1Paint",       0x0392, 0, 3,  "P1 paint colour 0-6 (7 options in the paintshop; shop buy handler $00:9310; display getter $00:9F23; sent with shape table $85:A118 to the DSP-4, bank02 $A5E0)"),
        // -- Player 2 -------------------------------------------------------
        // P2's save block mirrors P1's at a constant +$2F stride (bank02 $A2AB
        // copies $0393->$03C2 and $0395->$03C4 — engine and gearbox — proving
        // both the stride and that $0393 is engine; bank04 $A536-$A54D cheat
        // writes boost/w1/w2/w5 symmetrically on both sides). Same byte roles
        // as P1: paint, engine, tires, gearbox, armor, jump-item. ROM table
        // order preserved.
        new("P2Engine",      0x03C2, 0, 3,  "P2 engine level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; game copies P1's $0393 here at 2P race start and may INC it, bank02 $A2AB-$A2C2)"),
        new("P2Tires",       0x03C3, 0, 3,  "P2 tires level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *)"),
        new("P2Gearbox",     0x03C4, 0, 3,  "P2 gearbox level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; copied from P1's $0395, bank02 $A2B1)"),
        new("P2Armor",       0x03C5, 0, 3,  "P2 armor level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *)"),
        new("P2Boost",       0x03C6, 0, 3,  "P2 boost level 0-7 (LV.1-LV.8; 6-7 = SA-1 edition only *; mirrors P1's $0397 at +$2F; table $86:DD4D via bank03 $E499)"),
        new("P2Jump",        0x03C7, 0, 1,  "P2 owns Jump (shop item 7)"),
        new("P2Attract",     0x03C8, 0, 1,  "P2 owns Attractor (shop item 8)"),
        new("P2Warp",        0x03C9, 0, 1,  "P2 owns Warp (shop item 9)"),
        new("P2White",       0x03CA, 0, 1,  "P2 owns White out (shop item 11; mirrors P1's $039B at +$2F; this entry wins on decode — backward walk)"),
        new("P2UnusedInfra", 0x03CA, 0, 1,  "P2 duplicate $03CA stream slot — discarded on decode (P2White is stored after it)"),
        new("P2Infra",       0x03CB, 0, 1,  "P2 owns Infra-red (shop item 10; mirrors P1's $039C at +$2F)"),
        new("P2Credits",     0x03BD, 0, 13, "P2 money in THOUSANDS of dollars, XOR-keyed with the word $ABDF (same 16-bit EOR as P1)"),
        new("P2Paint",       0x03C1, 0, 3,  "P2 paint colour 0-6 (read alongside $85:A118 like P1's, bank02 $A60E)"),
        // -- Championship progress -----------------------------------------
        new("Race",          0x0444, 0, 6,  "Race / championship progress index (planet warps write 0,3,7,11,...)"),
    };

 /// <summary>Total state bits carried by the password (84 = the ROM's
 /// 30-entry table at $0A:CF61; the 17-symbol payload carries 85 bits, so
 /// one pad bit stays zero and the game's unpack never reads it — 1P Split
 /// rides in mode bit 0, NOT in the pad).</summary>
 public const int PayloadBits = 84;

}

/// <summary>
/// Value ranges the game itself produces, proven from the ROM. A password may
/// technically carry any value that fits a field's width (and Parse/Decode
/// accept those, so cheats like all-B still decode), but writing a value past
/// these limits makes the game read past its stat tables — the glitched-car /
/// cannot-accelerate behaviour. Generators (GUI/CLI/MCP) enforce these.
/// </summary>
public static class GameLimits
{
    /// <summary>Part levels 0-7 display as LV.1-LV.8. Stored 6-7 (LV.7-LV.8) require the
    /// SA-1 edition build with extended part tables (TG_SA1_PARTTABLE=1); the stock
    /// ROM has 6-entry tables and reads past them for 6-7.</summary>
    public const int MaxPartLevel = 7;
    /// <summary>Paint colours: 7 options in the paintshop (user-verified in game; 3-bit field).</summary>
    public const int MaxPaint = 6;
    /// <summary>Difficulty menu has exactly three entries: Easy / Medium / Hard ($0A:CCA1 strings).</summary>
    public const int MaxDifficulty = 2;
    /// <summary>Credits hold money in thousands of dollars (see FieldTable.XorKeyWord).</summary>
    public const int MaxCredits = 8191;

    /// <summary>The 16-bit key word the credit fields XOR with ($ABDF & $1FFF = $0BDF):
    /// the ROM's `EOR $BC3D,Y` runs with M=16, so wide fields consume two key bytes.</summary>
    public const int CreditsXor = 0x0BDF;

    /// <summary>Convert user-facing money (real dollars) to the stored credits
    /// field (thousands). E.g. $2,000,000 stores 2000. Range 0..8,191,000.</summary>
    public static int MoneyToCredits(int dollars)
    {
        if (dollars < 0 || dollars > MaxCredits * 1000)
            throw new ArgumentOutOfRangeException(nameof(dollars), dollars, $"money must be $0..${MaxCredits * 1000:N0}");
        return dollars / 1000;
    }

    /// <summary>Convert a stored credits field (thousands) back to real dollars.</summary>
    public static int CreditsToMoney(int credits) => credits * 1000;

    /// <summary>Race/progress index $7E:0444 (planet warps write 0,3,7,...,42).</summary>
    public const int MaxRace = 63;
}

/// <summary>
/// The 16-word shift register at $0DAC..$0DC9. Word 0 is $0DAC (low end),
/// word 15 is $0DCA (high end). Pushed bits travel from the high end toward
/// the low end; pulled bits come off the high end.
/// </summary>
public sealed class ShiftRegister
{
    private readonly ushort[] _w = new ushort[16];

    public void Clear() => Array.Clear(_w);

    public ushort Top => _w[15];   // $0DCA — the word the checksum sums

    /// <summary>
    /// $0A:BBF4 body — one bit in. ROL $0DCA, ROL $0DC8 ... ROL $0DAC:
    /// the carry enters the top word and chains down to the bottom word.
    /// </summary>
    public void Push(int bit)
    {
        int carry = bit & 1;
        for (int k = 15; k >= 0; k--)
        {
            int w = _w[k];
            _w[k] = (ushort)((w << 1) | carry);
            carry = (w >> 15) & 1;
        }
    }

    /// <summary>
    /// $0A:BB5C body (one iteration) — one bit out. ROR $0DAC, ROR $0DAE ...
    /// ROR $0DCA: the carry enters the bottom word and chains up; the bit
    /// that leaves the top word is the result.
    /// </summary>
    public int Pull()
    {
        int carry = 0;
        for (int k = 0; k < 16; k++)
        {
            int w = _w[k];
            _w[k] = (ushort)((w >> 1) | (carry << 15));
            carry = w & 1;
        }
        return carry;
    }

    /// <summary>Push the low <paramref name="count"/> bits of <paramref name="value"/>, LSB first.</summary>
    public void PushBits(int value, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Push(value & 1);
            value >>= 1;
        }
    }

    /// <summary>Pull <paramref name="count"/> bits; the first bit pulled becomes the MSB.</summary>
    public int PullBits(int count)
    {
        int a = 0;
        for (int i = 0; i < count; i++) a = (a << 1) | Pull();
        return a;
    }
}

/// <summary>A decoded game state. Values are the raw RAM words the game would see after $0A:BAFF.</summary>
public sealed class GameState
{
    private readonly Dictionary<int, int> _ram = new();

    public int GetWord(int address) => _ram.TryGetValue(address, out int v) ? v : 0;

    /// <summary>Set a field to a value. Bits above the field's width are rejected.</summary>
    public void Set(Field f, int value)
    {
        if (value < 0 || value > f.Mask)
            throw new ArgumentOutOfRangeException(f.Name, value, $"{f.Name} must be 0..{f.Mask}");
        int w = GetWord(f.Address);
        w &= ~(f.Mask << f.Shift);
        w |= value << f.Shift;
        _ram[f.Address] = w & 0xFFFF;
    }

    public int Get(Field f) => (GetWord(f.Address) >> f.Shift) & f.Mask;

    /// <summary>
    /// Set a field with the game's own value-range check. Use this on the
    /// generate path so a typo'd level or paint index cannot produce a password
    /// that glitches the game; the wider Set() stays for decoding raw RAM.
    /// </summary>
    public void SetInput(Field f, int value)
    {
        int max = f.Name switch
        {
            "P1Engine" or "P1Tires" or "P1Gearbox" or "P1Armor" or "P1Boost" => GameLimits.MaxPartLevel,
            "P2Engine" or "P2Tires" or "P2Gearbox" or "P2Armor" or "P2Boost" => GameLimits.MaxPartLevel,
            "P1Paint" or "P2Paint" => GameLimits.MaxPaint,
            "Difficulty" => GameLimits.MaxDifficulty,
            "P1Credits" or "P2Credits" => GameLimits.MaxCredits,
            "Race" => GameLimits.MaxRace,
            _ => f.Mask,
        };
        if (value < 0 || value > max)
            throw new ArgumentOutOfRangeException(f.Name, value, $"{f.Name} must be 0..{max} (game-legal range)");
        Set(f, value);
    }

    public GameState Clone()
    {
        var c = new GameState();
        foreach (var kv in _ram) c._ram[kv.Key] = kv.Value;
        return c;
    }
}

public sealed class ParsedPassword
{
    public required int[] Symbols { get; init; }         // 21 alphabet indices
    public required int InputLength { get; init; }       // 19 (game barcode) or 21 (full form) as typed
    public required int StoredChecksum { get; init; }    // from chars 20-21
    public required int ComputedChecksum { get; init; }  // running sum over chars 1-19
    public bool ChecksumMatches => StoredChecksum == ComputedChecksum;
    public required GameState State { get; init; }       // always populated; only meaningful when ChecksumMatches
}

public static class PasswordCodec
{
    public const int Length = 21;
    public const int PayloadSymbols = 19;
    /// <summary>The game's own barcode: 17 payload symbols (85 bits ≥ the 84
    /// state bits) + 2 checksum. Symbols 17-18 of the full form are always
    /// zero pad, so the game just omits them. Verified against the three
    /// published world-of-nintendo codes — each is checksum-valid when the
    /// pad is implied.</summary>
    public const int MinimalLength = 19;
    public const int CarriedPayloadSymbols = 17;

    // ---- $0A:BB99 + $0A:BC8A --------------------------------------------
    public static string Generate(GameState state) => Format(PackSymbols(state));

    /// <summary>The 19-char form the game's own password screen prints:
    /// same bits, pad symbols omitted.</summary>
    public static string GenerateMinimal(GameState state) => FormatMinimal(PackSymbols(state));

    /// <summary>Strip the two pad symbols from a full 21-char password.</summary>
    public static string ToMinimal(string fullPassword) => FormatMinimal(Parse(fullPassword).Symbols);

    internal static int[] PackSymbols(GameState state)
    {
        var reg = new ShiftRegister();
        int chk = 0;
        foreach (var f in FieldTable.All)
        {
            // $0A:BBC6: EOR $BC3D,Y with M=16 — the key is a WORD (low byte
            // XorKey[bits], high byte XorKey[bits+1]); & f.Mask then drops
            // everything past the field width. For <=8-bit fields this is
            // byte-identical to the old byte key; the 13-bit credit fields
            // additionally absorb $AB in bits 8-12.
            int v = (state.Get(f) ^ FieldTable.XorKeyWord(f.Bits)) & f.Mask;
            for (int i = 0; i < f.Bits; i++)
            {
                reg.Push(v & 1);
                v >>= 1;
                chk = (chk + reg.Top) & 0xFFFF;   // $0A:BC32
            }
        }
        chk &= 0x3FF;

        var syms = new int[Length];
        for (int i = 0; i < PayloadSymbols; i++) syms[i] = reg.PullBits(5) & 0x1F;
        syms[19] = chk & 0x1F;
        syms[20] = (chk >> 5) & 0x1F;
        return syms;
    }

    public static string Format(int[] symbols)
    {
        var s = string.Concat(symbols.Select(Alphabet.ToChar));
        return $"{s[0..4]} {s[4..8]} {s[8..12]} {s[12..16]} {s[16..20]} {s[20]}";
    }

    public static string FormatMinimal(int[] symbols)
    {
        var t = string.Concat(symbols.Take(CarriedPayloadSymbols).Concat(symbols.Skip(19)).Select(Alphabet.ToChar));
        return $"{t[0..4]} {t[4..8]} {t[8..12]} {t[12..16]} {t[16..19]}";
    }

    // ---- $0A:BCEA + $0A:BD25 + $0A:BAFF ---------------------------------
    public static ParsedPassword Parse(string password)
    {
        string s = new string(password.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (s.Length != Length)
        {
            if (s.Length != MinimalLength)
                throw new FormatException($"Password must be {MinimalLength} (game barcode) or {Length} characters, got {s.Length}.");
        }

        var syms = new int[Length];
        if (s.Length == MinimalLength)
        {
            // The game's own 19-char form: 17 payload + 2 checksum; the two
            // pad symbols it omits are always zero ($0A:BC8A pulls 95 bits
            // but only 85 can be non-zero).
            for (int i = 0; i < CarriedPayloadSymbols; i++) syms[i] = Alphabet.ToIndex(s[i]);
            syms[17] = 0;
            syms[18] = 0;
            syms[19] = Alphabet.ToIndex(s[17]);
            syms[20] = Alphabet.ToIndex(s[18]);
        }
        else
        {
            for (int i = 0; i < Length; i++) syms[i] = Alphabet.ToIndex(s[i]);
        }

        var reg = new ShiftRegister();
        int chk = 0;
        for (int i = PayloadSymbols - 1; i >= 0; i--)    // $BD03: DEX DEX DEX -> start at char 18
        {
            int sym = syms[i];
            for (int b = 0; b < 5; b++)
            {
                reg.Push(sym & 1);
                sym >>= 1;
                chk = (chk + reg.Top) & 0xFFFF;
            }
        }
        chk &= 0x3FF;

        int stored = syms[19] | (syms[20] << 5);

        // Unpack always runs so callers can inspect what the bits say even
        // when the checksum fails (the game refuses to; see $B2E6 BCC $B31B).
        var state = new GameState();
        for (int i = FieldTable.All.Length - 1; i >= 0; i--)   // $BAFF walks backward
        {
            var f = FieldTable.All[i];
            int a = reg.PullBits(f.Bits);
            int v = (a ^ FieldTable.XorKeyWord(f.Bits)) & f.Mask;
            state.Set(f, v);
        }

        return new ParsedPassword
        {
            Symbols = syms,
            InputLength = s.Length,
            StoredChecksum = stored,
            ComputedChecksum = chk,
            State = state,
        };
    }

    /// <summary>True when the password's checksum matches — i.e. the game would accept it.</summary>
    public static bool IsValid(string password) => Parse(password).ChecksumMatches;

    // ---- Secret keywords ($0A:CDAB, XOR $9A) ----------------------------
    public static readonly (string Keyword, string Effect)[] Cheats =
    {
        ("RELAX",         "Warp to planet 1"),
        ("MERAK",         "Warp to planet Merak"),
        ("ZOSMAR",        "Warp to planet Zosma"),
        ("SARIN",         "Warp to planet Sarin"),
        ("ALDERAM",       "Warp to planet Alderam"),
        ("KAJAM",         "Warp to planet Kajam"),
        ("LESATH",        "Warp to planet Lesath"),
        ("MIRAM",         "Warp to planet Miram"),
        ("SUBRAT",        "Warp to planet Subrat"),
        ("TOYGETA",       "Warp to planet Toygeta"),
        ("VEGA 5",        "Warp to planet Vega 5"),
        ("NAOSPHEIN",     "Warp to planet Naosphein"),
        ("KRAZ",          "Warp to planet Kraz"),
        ("DISPLAY CREDITS","Roll the ending credits"),
        ("MICK4CLAUDIA",  "Gremlin Graphics easter egg (Mick & Claudia)"),
        ("MICKSMELANIE",  "Gremlin Graphics easter egg (Mick & Melanie)"),
        ("INFODATA",      "Developer debug / telemetry mode"),
    };

    public static string? MatchCheat(string input)
    {
        string s = new string(input.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        foreach (var (kw, _) in Cheats)
            if (new string(kw.Where(c => !char.IsWhiteSpace(c)).ToArray()) == s) return kw;
        return null;
    }
}
