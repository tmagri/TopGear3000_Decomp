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
//   19 payload symbols = 95 bits, of which 84 carry state (rest is zero pad)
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

    public static readonly Field[] All =
    {
        // -- Player 1 ------------------------------------------------------
        new("ModeFlag0",     0x03DC, 0, 1,  "Mode flag bit 0 (title-menu selection)"),
        new("ModeFlag5",     0x03DC, 5, 1,  "Mode flag bit 5"),
        new("ModeFlag8",     0x03DC, 8, 2,  "Mode flag bits 8-9"),
        new("P1Difficulty",  0x0393, 0, 3,  "P1 difficulty 0-2 (EASY/MEDIUM/HARD menu, $0A:CCAE; bit 7 of $0393 is transmission)"),
        new("P1Engine",      0x0394, 0, 3,  "P1 engine level 0-5 (LV.1-LV.6; indexes the 6-entry table at $86:DD41)"),
        new("P1Gearbox",     0x0395, 0, 3,  "P1 gearbox level 0-5 (LV.1-LV.6)"),
        new("P1Tires",       0x0396, 0, 3,  "P1 tires level 0-5 (LV.1-LV.6)"),
        new("P1Armor",       0x0397, 0, 3,  "P1 armor level 0-5 (LV.1-LV.6)"),
        new("P1Boost",       0x0398, 0, 1,  "P1 boost equipped"),
        new("P1Weapon1",     0x0399, 0, 1,  "P1 special equipment slot 1"),
        new("P1Weapon2",     0x039A, 0, 1,  "P1 special equipment slot 2"),
        new("P1Weapon3",     0x039B, 0, 1,  "P1 special equipment slot 3 (aliases $039B bit 0 with slot 4, per ROM table)"),
        new("P1Weapon4",     0x039B, 0, 1,  "P1 special equipment slot 4 (aliases $039B bit 0 with slot 3, per ROM table)"),
        new("P1Weapon5",     0x039C, 0, 1,  "P1 special equipment slot 5"),
        new("P1Credits",     0x038E, 0, 13, "P1 credits (low 13 bits of the 32-bit money counter)"),
        new("P1CarModel",    0x0392, 0, 3,  "P1 car model 0-3 (CHEETAH/DEMON/PHANTOM/PEGASUS, $0A:CE6C+; indexes shape table $85:A118)"),
        // -- Player 2 -------------------------------------------------------
        // P2's save block mirrors P1's at a constant +$2F stride (bank02 $A2AB
        // copies $0393->$03C2, $0395->$03C4; bank04 $A536-$A54D cheat writes
        // boost/w1/w2/w5 symmetrically on both sides). ROM table order preserved.
        new("P2Difficulty",  0x03C2, 0, 3,  "P2 difficulty 0-2 (game copies P1's at 2P race start, bank02 $A2AB)"),
        new("P2Engine",      0x03C3, 0, 3,  "P2 engine level 0-5 (LV.1-LV.6)"),
        new("P2Gearbox",     0x03C4, 0, 3,  "P2 gearbox level 0-5 (LV.1-LV.6)"),
        new("P2Tires",       0x03C5, 0, 3,  "P2 tires level 0-5 (LV.1-LV.6)"),
        new("P2Armor",       0x03C6, 0, 3,  "P2 armor level 0-5 (LV.1-LV.6)"),
        new("P2Boost",       0x03C7, 0, 1,  "P2 boost equipped (1 bit, same as P1's $0398)"),
        new("P2Weapon1",     0x03C8, 0, 1,  "P2 special equipment slot 1"),
        new("P2Weapon2",     0x03C9, 0, 1,  "P2 special equipment slot 2"),
        new("P2Weapon3",     0x03CA, 0, 1,  "P2 special equipment slot 3 (aliases $03CA bit 0 with slot 4, per ROM table)"),
        new("P2Weapon4",     0x03CA, 0, 1,  "P2 special equipment slot 4 (aliases $03CA bit 0 with slot 3, per ROM table)"),
        new("P2Weapon5",     0x03CB, 0, 1,  "P2 special equipment slot 5"),
        new("P2Credits",     0x03BD, 0, 13, "P2 credits (low 13 bits of the 32-bit money counter)"),
        new("P2CarModel",    0x03C1, 0, 3,  "P2 car model index"),
        // -- Championship progress -----------------------------------------
        new("Race",          0x0444, 0, 6,  "Race / championship progress index (planet warps write 0,3,7,11,...)"),
    };

    /// <summary>Total state bits carried by the password (84; the remaining 11 of 95 are zero pad).</summary>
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
    /// <summary>Difficulty: 0=EASY, 1=MEDIUM, 2=HARD (options menu, $0A:CCAE).</summary>
    public const int MaxDifficulty = 2;
    /// <summary>Part levels 0-5 display as LV.1-LV.6 (6-entry stat tables $86:DCE1+).</summary>
    public const int MaxPartLevel = 5;
    /// <summary>Car models: 4 selectable cars (CHEETAH/DEMON/PHANTOM/PEGASUS, $0A:CE6C+).</summary>
    public const int MaxCarModel = 3;
    /// <summary>Credits are the low 13 bits of the money counter.</summary>
    public const int MaxCredits = 8191;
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
    /// generate path so a typo'd level or car index cannot produce a password
    /// that glitches the game; the wider Set() stays for decoding raw RAM.
    /// </summary>
    public void SetInput(Field f, int value)
    {
        int max = f.Name switch
        {
            "P1Difficulty" or "P2Difficulty" => GameLimits.MaxDifficulty,
            "P1Engine" or "P1Gearbox" or "P1Tires" or "P1Armor" => GameLimits.MaxPartLevel,
            "P2Engine" or "P2Gearbox" or "P2Tires" or "P2Armor" => GameLimits.MaxPartLevel,
            "P1CarModel" or "P2CarModel" => GameLimits.MaxCarModel,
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
    public required int StoredChecksum { get; init; }    // from chars 20-21
    public required int ComputedChecksum { get; init; }  // running sum over chars 1-19
    public bool ChecksumMatches => StoredChecksum == ComputedChecksum;
    public required GameState State { get; init; }       // always populated; only meaningful when ChecksumMatches
}

public static class PasswordCodec
{
    public const int Length = 21;
    public const int PayloadSymbols = 19;

    // ---- $0A:BB99 + $0A:BC8A --------------------------------------------
    public static string Generate(GameState state)
    {
        var reg = new ShiftRegister();
        int chk = 0;
        foreach (var f in FieldTable.All)
        {
            int v = state.Get(f) ^ FieldTable.XorKey[f.Bits];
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
        return Format(syms);
    }

    public static string Format(int[] symbols)
    {
        var s = string.Concat(symbols.Select(Alphabet.ToChar));
        return $"{s[0..4]} {s[4..8]} {s[8..12]} {s[12..16]} {s[16..20]} {s[20]}";
    }

    // ---- $0A:BCEA + $0A:BD25 + $0A:BAFF ---------------------------------
    public static ParsedPassword Parse(string password)
    {
        string s = new string(password.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (s.Length != Length)
            throw new FormatException($"Password must be {Length} characters, got {s.Length}.");

        var syms = new int[Length];
        for (int i = 0; i < Length; i++) syms[i] = Alphabet.ToIndex(s[i]);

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
            int v = (a ^ FieldTable.XorKey[f.Bits]) & f.Mask;
            state.Set(f, v);
        }

        return new ParsedPassword
        {
            Symbols = syms,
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
