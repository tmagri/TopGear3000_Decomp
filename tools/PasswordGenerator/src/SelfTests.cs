// SelfTests.cs - headless validation battery for the password codec.
// Run with:  dotnet run -- selftest
// The golden vectors below were produced by an independent Python model of the
// same 65816 routines (pack $0A:BB99 / serialize $0A:BC8A / parse $0A:BCEA /
// unpack $0A:BAFF) executed directly against baserom/baserom.sfc, so the two
// implementations must agree byte-for-byte.

using Tg3kPassword;

namespace Tg3kPassword;

public static class SelfTests
{
    static int _passed, _failed;
    static readonly List<string> Failures = new();

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) { _passed++; Console.WriteLine("PASS  " + name); }
        else { _failed++; Failures.Add(name + " :: " + detail); Console.WriteLine("FAIL  " + name + " :: " + detail); }
    }

    public static int Run()
    {
        Console.WriteLine("=== Tg3kPassword self tests ===\n");

        TestTables();
        TestAllB();
        TestGoldenVectors();
        TestRoundTrip();
        TestRejection();
        TestCheats();

        Console.WriteLine("\n=== " + _passed + " passed, " + _failed + " failed ===");
        if (_failed > 0) { Console.WriteLine("Failures:"); foreach (var f in Failures) Console.WriteLine("  " + f); }
        return _failed == 0 ? 0 : 1;
    }

    static Field F(string n) => FieldTable.All.First(f => f.Name == n);

    static void TestTables()
    {
        Check("alphabet has 32 symbols", Alphabet.Chars.Length == 32);
        Check("alphabet[0] == 'B' (symbol zero)", Alphabet.ToChar(0) == 'B');
        Check("alphabet[10] == '?'", Alphabet.ToChar(10) == '?');
        Check("alphabet[31] == 'M'", Alphabet.ToChar(31) == 'M');
        Check("field table has 30 entries", FieldTable.All.Length == 30);
        Check("field widths sum to 84 bits", FieldTable.All.Sum(f => f.Bits) == 84);
        Check("XOR key has 32 bytes", FieldTable.XorKey.Length == 32);
        Check("every field's Bits indexes the XOR key", FieldTable.All.All(f => f.Bits < 32));
    }

    static void TestAllB()
    {
        const string allB = "BBBB BBBB BBBB BBBB BBBB B";
        var p = PasswordCodec.Parse(allB);
        Check("all-B parses to 21 zero symbols", p.Symbols.All(s => s == 0));
        Check("all-B checksum matches (0 == 0)", p.ChecksumMatches);
        Check("all-B IsValid", PasswordCodec.IsValid(allB));

        // Re-encode the decoded state -> must be all-B again.
        Check("all-B round-trips", PasswordCodec.Generate(p.State) == allB);

        // Because of the XOR key, all-B is NOT a zeroed save: zeros encode as
        // key & mask. Check a few decoded values against the ROM tables.
        Check("all-B P1 engine == 6 (key $BE & 7 — above GameLimits, decode stays permissive)", p.State.Get(F("P1Engine")) == (0xBE & 7));
        Check("all-B P1 credits == 223 (key $DF & $1FFF)", p.State.Get(F("P1Credits")) == (0xDF & 0x1FFF));
        Check("all-B race == 1 (key $41 & $3F)", p.State.Get(F("Race")) == (0x41 & 0x3F));
        Check("all-B mode flags == $300", ((p.State.Get(F("ModeFlag0"))) | (p.State.Get(F("ModeFlag5")) << 5) | (p.State.Get(F("ModeFlag8")) << 8)) == 0x300);

        // A truly zeroed state must produce something else.
        var zero = new GameState();
        string zeroPw = PasswordCodec.Generate(zero);
        Check("zero state is not all-B", zeroPw != allB);
        Check("zero state re-parses to zero", PasswordCodec.Parse(zeroPw).State.Get(F("P1Engine")) == 0 && PasswordCodec.Parse(zeroPw).State.Get(F("P1Credits")) == 0);
    }

    static void TestGoldenVectors()
    {
        // Produced by the Python reference model on 2025-12-14 from baserom.sfc.
        (string name, GameState st, string expected)[] vectors =
        {
            Build("zero state", s => { }),
            Build("all fields max", s => { foreach (var f in FieldTable.All) s.Set(f, f.Mask); }),
            Build("eng5 gb4 tir3 arm2 boost1, 5000cr, race4, car2, diff1", s =>
            {
                s.Set(F("P1Engine"), 5); s.Set(F("P1Gearbox"), 4); s.Set(F("P1Tires"), 3);
                s.Set(F("P1Armor"), 2); s.Set(F("P1Boost"), 1); s.Set(F("P1Credits"), 5000);
                s.Set(F("Race"), 4); s.Set(F("P1CarModel"), 2); s.Set(F("P1Difficulty"), 1);
            }),
        };

        foreach (var (name, st, expected) in vectors)
        {
            string got = PasswordCodec.Generate(st);
            Check("golden vector: " + name, got == expected, $"got {got}, want {expected}");
            var back = PasswordCodec.Parse(got);
            Check("  parses valid", back.ChecksumMatches);
            Check("  state matches", StateEquals(back.State, st));
        }

        static (string, GameState, string) Build(string name, Action<GameState> fill)
        {
            var s = new GameState(); fill(s);
            return (name, s, GoldenFor(name));
        }

        static string GoldenFor(string name) => name switch
        {
            "zero state" => "B7C2 3FR1 6BR9 B6R1 3BB2 Q",
            "all fields max" => "MF9L K7XN GMXC MGXN JBBY V",
            "eng5 gb4 tir3 arm2 boost1, 5000cr, race4, car2, diff1" => "D7C2 3FR1 5N0S CXZM 3BBJ R",
            _ => throw new InvalidOperationException("no golden vector registered for " + name),
        };

        static bool StateEquals(GameState a, GameState b) =>
            FieldTable.All.All(f => a.Get(f) == b.Get(f));
    }

    static void TestRoundTrip()
    {
        // Deterministic PRNG so failures reproduce.
        var rng = new Random(0x5EED);
        int mismatches = 0;
        for (int t = 0; t < 5000; t++)
        {
            var st = new GameState();
            foreach (var f in FieldTable.All) st.Set(f, rng.Next(f.Mask + 1));
            string pw = PasswordCodec.Generate(st);
            var p = PasswordCodec.Parse(pw);
            if (!p.ChecksumMatches || !FieldTable.All.All(f => p.State.Get(f) == st.Get(f))) mismatches++;
        }
        Check("5000 random states round-trip", mismatches == 0, $"{mismatches} mismatches");
    }

    static void TestRejection()
    {
        var st = new GameState(); st.Set(F("P1Engine"), 3); st.Set(F("P1Credits"), 1234);
        string pw = PasswordCodec.Generate(st);
        Check("baseline is valid", PasswordCodec.IsValid(pw));

        // Flip one payload symbol -> checksum must fail.
        char[] arr = pw.Replace(" ", "").ToCharArray();
        int idx = Alphabet.ToIndex(arr[0]);
        arr[0] = Alphabet.ToChar((idx + 1) & 0x1F);
        string tampered = PasswordCodec.Format(arr.Select(Alphabet.ToIndex).ToArray());
        Check("single-symbol change is rejected", !PasswordCodec.IsValid(tampered));
        Check("tampered != original", tampered != pw);

        bool threw = false;
        try { PasswordCodec.Parse("AAAA AAAA AAAA AAAA AAAA A"); } catch (FormatException) { threw = true; }
        Check("vowels are rejected (not in alphabet)", threw);

        threw = false;
        try { PasswordCodec.Parse("BBBB BBBB BBBB BBBB BBBB"); } catch (FormatException) { threw = true; }
        Check("20 chars is rejected", threw);

        threw = false;
        try { new GameState().Set(F("P1Engine"), 8); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("engine level 8 is rejected at input", threw);
        threw = false;
        try { new GameState().SetInput(F("P1Engine"), 6); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("SetInput rejects engine 6 (game max 5; 6+ reads past the stat table)", threw);
        threw = false;
        try { new GameState().SetInput(F("P1Difficulty"), 3); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("SetInput rejects difficulty 3 (menu has EASY/MEDIUM/HARD only)", threw);
        threw = false;
        try { new GameState().SetInput(F("P1CarModel"), 4); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("SetInput rejects car 4 (4 selectable cars; higher indexes junk shapes)", threw);
        threw = false;
        try { new GameState().SetInput(F("P1Engine"), 5); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("SetInput accepts engine 5 (LV.6, top legal level)", !threw);
    }

    static void TestCheats()
    {
        Check("cheat: RELAX", PasswordCodec.MatchCheat("relax") == "RELAX");
        Check("cheat: VEGA 5 (whitespace-insensitive)", PasswordCodec.MatchCheat("vega5") == "VEGA 5");
        Check("cheat: DISPLAY CREDITS", PasswordCodec.MatchCheat("Display Credits") == "DISPLAY CREDITS");
        Check("non-cheat returns null", PasswordCodec.MatchCheat("BBBB") == null);
        Check("17 cheats listed", PasswordCodec.Cheats.Length == 17);
    }
}
