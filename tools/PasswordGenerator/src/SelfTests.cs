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
        TestPublishedCodes();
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
        Check("all-B P1 credits == $0BDF (word key $ABDF & $1FFF — credits are money in thousands)",
            p.State.Get(F("P1Credits")) == (0xABDF & 0x1FFF));
        Check("all-B race == 1 (key $41 & $3F)", p.State.Get(F("Race")) == (0x41 & 0x3F));
        Check("all-B difficulty == 3 (outside the 0-2 menu range - part of why all-B misbehaves)", p.State.Get(F("Difficulty")) == 3);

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
            Build("eng5 gb4 tir3 boost2, credits 5000 thousand = $5,000,000, race4, paint2, owned Jump+Warp", s =>
            {
                s.Set(F("P1Engine"), 5); s.Set(F("P1Gearbox"), 4); s.Set(F("P1Tires"), 3);
                s.Set(F("P1Boost"), 2); s.Set(F("P1Jump"), 1); s.Set(F("P1Warp"), 1);
                s.Set(F("P1Credits"), 5000);
                s.Set(F("Race"), 4); s.Set(F("P1Paint"), 2);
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
            "zero state" => "B722 3FR1 6H89 B6R1 3BBW Q",
            "all fields max" => "MFLL K7XN G5DC MGXN JBB4 V",
            "eng5 gb4 tir3 boost2, credits 5000 thousand = $5,000,000, race4, paint2, owned Jump+Warp" => "D722 3FR1 5QHS HYHP 3BBG R",
            _ => throw new InvalidOperationException("no golden vector registered for " + name),
        };

        static bool StateEquals(GameState a, GameState b) =>
            FieldTable.All.All(f => a.Get(f) == b.Get(f));
    }

    /// <summary>
    /// The three published world-of-nintendo codes, in the game's own 19-char
    /// barcode form (17 payload + 2 checksum; the two pad symbols of the full
    /// 21-char form are omitted). Each must checksum-validate and decode to a
    /// sensible state — they are the evidence that (a) the 19-char form is the
    /// minimal spelling of the same password and (b) $03DC bits 8-9 carry the
    /// difficulty (the "Hard" code says 2, the "Medium" code 1, the 2-player code 0).
    /// </summary>
    static void TestPublishedCodes()
    {
        // Final Stage (Kraz), 1P Full, HARD, max upgrades.
        var kraz = PasswordCodec.Parse("0MDW 3FJ6 R3ZT MR16 L58");
        Check("published Kraz code validates (19-char form)", kraz.ChecksumMatches,
            $"stored ${kraz.StoredChecksum:X3} vs computed ${kraz.ComputedChecksum:X3}");
        Check("published Kraz code: difficulty = Hard (2)", kraz.State.Get(F("Difficulty")) == 2,
            kraz.State.Get(F("Difficulty")).ToString());
        Check("published Kraz code: P1 money $6,808,000 / P2 $6,808,000 (word-key credits proof)",
            GameLimits.CreditsToMoney(kraz.State.Get(F("P1Credits"))) == 6_808_000
            && GameLimits.CreditsToMoney(kraz.State.Get(F("P2Credits"))) == 6_808_000,
            $"{GameLimits.CreditsToMoney(kraz.State.Get(F("P1Credits"))):N0}");
        Check("published Kraz code: race 42 = system Kraz ($04:A240)",
            Program.SystemOfRace(kraz.State.Get(F("Race"))) == "Kraz",
            Program.SystemOfRace(kraz.State.Get(F("Race"))) ?? "null");
        Check("published Kraz code: full form re-encodes identically",
            PasswordCodec.Generate(kraz.State) == PasswordCodec.Format(kraz.Symbols));

        // Stage 2 (Zosma), 1P Full, MEDIUM, max upgrades.
        var zosma = PasswordCodec.Parse("CTDW 3FR1 83ZT MR16 VX6");
        Check("published Zosma code validates (19-char form)", zosma.ChecksumMatches,
            $"stored ${zosma.StoredChecksum:X3} vs computed ${zosma.ComputedChecksum:X3}");
        Check("published Zosma code: difficulty = Medium (1)", zosma.State.Get(F("Difficulty")) == 1,
            zosma.State.Get(F("Difficulty")).ToString());
        Check("published Zosma code: race 3 = system Zosmar ($04:A240)",
            Program.SystemOfRace(zosma.State.Get(F("Race"))) == "Zosmar",
            Program.SystemOfRace(zosma.State.Get(F("Race"))) ?? "null");

        // 2-player setup.
        var two = PasswordCodec.Parse("0G1Y VSNH WYMS FNGX 9BL");
        Check("published 2-player code validates (19-char form)", two.ChecksumMatches,
            $"stored ${two.StoredChecksum:X3} vs computed ${two.ComputedChecksum:X3}");
        Check("published 2-player code: difficulty = Easy (0)", two.State.Get(F("Difficulty")) == 0,
            two.State.Get(F("Difficulty")).ToString());
        Check("published 2-player code: P1 $3,112,000 / P2 $145,000 (word-key credits proof)",
            GameLimits.CreditsToMoney(two.State.Get(F("P1Credits"))) == 3_112_000
            && GameLimits.CreditsToMoney(two.State.Get(F("P2Credits"))) == 145_000,
            $"{GameLimits.CreditsToMoney(two.State.Get(F("P1Credits"))):N0}/{GameLimits.CreditsToMoney(two.State.Get(F("P2Credits"))):N0}");

        // The two forms are the same password: pad symbols 17-18 are always 0,
        // so inserting/removing them must not change the decoded state or checksum.
        foreach (var p in new[] { kraz, zosma, two })
        {
            var full = PasswordCodec.Format(p.Symbols);
            var min = PasswordCodec.FormatMinimal(p.Symbols);
            Check($"19/21 equivalence: {min}", PasswordCodec.IsValid(min) && PasswordCodec.IsValid(full));
            var fromMin = PasswordCodec.Parse(min);
            Check($"  same state both ways: {min}",
                FieldTable.All.All(f => fromMin.State.Get(f) == p.State.Get(f)));
        }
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
        try { new GameState().SetInput(F("P1Paint"), 7); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("SetInput rejects paint 7 (paintshop has 7 colours, codes 0-6)", threw);
        threw = false;
        try { new GameState().SetInput(F("P1Boost"), 6); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("SetInput rejects boost level 6 (6-entry table $86:DD4D; 6+ shows 'unknown' in game)", threw);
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
