// Program.cs - Top Gear 3000 password generator CLI.
//
//   Tg3kPassword gen [--planet N] [--credits N] [--engine N] [--gearbox N] [--tires N] [--armor N]
//                         [--boost N] [--owned N|all] [--p2 ...same...] [--race N]
//   Tg3kPassword decode <password>
//   Tg3kPassword selftest
//   Tg3kPassword mcp
//   Tg3kPassword [gui]        Avalonia GUI (the default with no arguments)
//
// Exit codes: 0 ok, 1 invalid input / checksum mismatch, 2 usage.

using System.Globalization;
using System.Runtime.InteropServices;
using Tg3kPassword;

namespace Tg3kPassword;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] == "gui")
        {
            Gui.AppMain(args);
            return 0;
        }

        try
        {
            switch (args[0])
            {
                case "guitest":
                    return GuiTests.Run();

                case "gen":
                case "generate":
                    return CliGen(args.Skip(1).ToArray());

                case "decode":
                case "info":
                    if (args.Length < 2) { Console.WriteLine("usage: decode <password>"); return 2; }
                    return CliDecode(string.Join(' ', args.Skip(1)));

                case "selftest":
                    return SelfTests.Run();

                case "mcp":
                    return McpServer.Run();

                case "cheats":
                    Console.WriteLine("Secret keyword passwords ($0A:CDAB):");
                    foreach (var (kw, eff) in PasswordCodec.Cheats)
                        Console.WriteLine($"  {kw,-16} {eff}");
                    return 0;

                case "help":
                case "--help":
                case "-h":
                    Usage();
                    return 0;

                default:
                    Console.WriteLine("Unknown command: " + args[0]);
                    Console.WriteLine("commands: gui | gen | decode | cheats | selftest | guitest | mcp | help");
                    return 2;
            }
        }
        catch (FormatException e) { Console.Error.WriteLine("error: " + e.Message); return 1; }
        catch (Exception e) { Console.Error.WriteLine("error: " + e.Message); return 1; }
    }

    static void Usage()
    {
        Console.WriteLine("Tg3kPassword - Top Gear 3000 password generator");
        Console.WriteLine();
        Console.WriteLine("  (no args) / gui            open the Avalonia GUI");
        Console.WriteLine("  gen [options]              generate a password (defaults: fresh championship, 0 credits)");
        Console.WriteLine("  decode <password>          decode a password and verify its checksum");
        Console.WriteLine("  cheats                     list the secret keyword passwords");
        Console.WriteLine("  selftest                   run the round-trip test battery");
        Console.WriteLine("  mcp                        run as an MCP stdio server (tools: tg3k_generate, tg3k_decode)");
        Console.WriteLine();
        Console.WriteLine("gen options (each accepts p1- prefix; p2- prefix sets player 2):");
        Console.WriteLine("  --planet N      1-12 system (Merak..Kraz; first race of that system)");
        Console.WriteLine("  --race N        raw race/progress index 0-63 written to $7E:0444");
        Console.WriteLine("  --credits N     money in real dollars 0-8,191,000 (stored as thousands;");
        Console.WriteLine("                  the game displays exactly what you type)");
        Console.WriteLine("  --engine N      engine level 0-7      --gearbox N   0-7 (LV.1-LV.8)");
        Console.WriteLine("  --tires N       tires level 0-7       --armor N     0-7");
        Console.WriteLine("  --boost N       boost level 0-7 (LV.1-LV.8)");
        Console.WriteLine("  * Stored levels 6-7 (LV.7-LV.8) are only supported by the SA-1 edition");
        Console.WriteLine("    build (TG_SA1_PARTTABLE=1); the stock game reads past its part tables.");
        Console.WriteLine("  --paint N       paint colour 1-7");
        Console.WriteLine("  --owned N       owned items bitmask (or 'all'/'none'): bit0 Jump, 1 Attractor,");
        Console.WriteLine("                  2 Warp, 3 Infra-red, 4 White out — the shop menu's own order");
        Console.WriteLine("  --diff N        difficulty 0-2 = Easy/Medium/Hard ($7E:03DC bits 8-9 -");
        Console.WriteLine("                  it IS carried by the password; proven against published codes)");
 Console.WriteLine(" --mode N raw $7E:03DC bits 0-9 (overrides --players/--diff mode bits)");
 Console.WriteLine(" --players N 1=1P full, 2=2P split, 3=1P Split (mode $001: bit 0)");
        Console.WriteLine("  (car model is not carried by the password - the game asks on the");
        Console.WriteLine("   car-select screen; $0392 stores paint)");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  Tg3kPassword gen --planet 5 --credits 6000000 --engine 5 --gearbox 4 --tires 3 --armor 2 --boost 3 --paint 4 --owned all");
        Console.WriteLine("  Tg3kPassword decode \"BBBB BBBB BBBB BBBB BBBB B\"");
        Console.WriteLine("  Tg3kPassword decode \"0MDW 3FJ6 R3ZT MR16 L58\"  (the game's 19-char barcode form)");
    }

    // ---- gen ---------------------------------------------------------------
    static int CliGen(string[] a)
    {
        var st = new GameState();
        int? race = null, mode = null, diff = null;
        string? owned = null, p2owned = null;
        int? players = null;

        for (int i = 0; i < a.Length; i++)
        {
            string k = a[i];
            int Val() => i + 1 < a.Length ? int.Parse(a[++i], CultureInfo.InvariantCulture) : throw new FormatException(k + " needs a value");

            switch (k)
            {
                case "--planet":   race ??= PlanetToRace(Val()); break;
                case "--race":     race = Val(); break;
                case "--credits":  st.SetInput(F("P1Credits"), GameLimits.MoneyToCredits(Val())); break;
                case "--engine":   st.SetInput(F("P1Engine"), Val()); break;
                case "--gearbox":  st.SetInput(F("P1Gearbox"), Val()); break;
                case "--tires":    st.SetInput(F("P1Tires"), Val()); break;
                case "--armor":    st.SetInput(F("P1Armor"), Val()); break;
                case "--boost":    st.SetInput(F("P1Boost"), Val()); break;
                case "--paint":    st.SetInput(F("P1Paint"), Val() - 1); break;   // user-facing 1-7, stored 0-6
                case "--owned":    owned = a[++i]; break;
                case "--diff":     diff = Val(); break;
                case "--players":  players = Val(); break;
                case "--mode":     mode = Val(); break;

                case "--p2-credits":  st.SetInput(F("P2Credits"), GameLimits.MoneyToCredits(Val())); break;
                case "--p2-engine":   st.SetInput(F("P2Engine"), Val()); break;
                case "--p2-gearbox":  st.SetInput(F("P2Gearbox"), Val()); break;
                case "--p2-tires":    st.SetInput(F("P2Tires"), Val()); break;
                case "--p2-armor":    st.SetInput(F("P2Armor"), Val()); break;
                case "--p2-boost":    st.SetInput(F("P2Boost"), Val()); break;
                case "--p2-paint":    st.SetInput(F("P2Paint"), Val() - 1); break;
                case "--p2-owned":    p2owned = a[++i]; break;
                default: throw new FormatException("unknown option " + k);
            }
        }

        if (race.HasValue) st.Set(F("Race"), race.Value);
        if (diff.HasValue) st.SetInput(F("Difficulty"), diff.Value);
        if (players.HasValue)
        {
 if (players.Value is not (1 or 2 or 3)) throw new FormatException("--players must be 1, 2 or 3 (3 = 1P Split)");
 // Published barcodes (FULL/SPLIT/2P x Easy/Medium/Hard): 1P full =
 // $000/$100/$200, 1P Split = $001/$101/$201 (bit 0 set, bit 5 clear),
 // 2P = $021. SetMode also re-encodes difficulty, so pass it through.
 int modeWord = players.Value switch { 2 => 0x21, 3 => 0x01, _ => 0x00 };
 SetMode(st, modeWord | ((mode ?? (diff << 8)) ?? 0));
        }
        else if (diff.HasValue && !mode.HasValue)
        {
            SetMode(st, diff.Value << 8);
        }
        if (mode.HasValue) SetMode(st, mode.Value);

        ApplyOwnedFromSpec(st, P1Owned, owned);
        ApplyOwnedFromSpec(st, P2Owned, p2owned);

        string pw = PasswordCodec.Generate(st);
        Console.WriteLine(pw);
        Console.WriteLine("game barcode (19): " + PasswordCodec.GenerateMinimal(st));
        PrintState(st, pw);
        return 0;
    }

    static Field F(string name) => FieldTable.All.First(f => f.Name == name);

    internal static readonly string[] DifficultyNames = { "Easy", "Medium", "Hard" };

    /// <summary>The 12 championship systems, in the ROM's own order: the name
    /// pointer table at $06:CEA7 points at $06:D054(MERAK)..$06:D0A2(KRAZ) and
    /// the race→system table at $04:A240 starts a new group exactly at races
    /// 0,3,7,11,15,20,24,28,32,35,39,42 (47 races total, 0-46). Proven in game:
    /// race 24 shows SYSTEM MIRAM, race 42 KRAZ, race 3 ZOSMAR.</summary>
    internal static readonly string[] SystemNames =
    {
        "Merak", "Zosmar", "Sarin", "Alderam", "Kajam", "Lesath",
        "Miram", "Subrat", "Toygeta", "Vega 5", "Naosphein", "Kraz",
    };

 static int GetMode(GameState st) => (st.Get(F("ModeFlag0")) << 0) | (st.Get(F("ModeFlag5")) << 5) | (st.Get(F("Difficulty")) << 8);

 /// <summary>1, 2 or 3 from the mode bits, per the published barcodes:
 /// bits 0+5 = 2P, bit 0 alone = 1P Split, both clear = 1P full.</summary>
 internal static int PlayersOf(GameState st)
 {
 bool bit0 = (st.Get(F("ModeFlag0")) & 1) != 0;
 bool bit5 = (st.Get(F("ModeFlag5")) & 1) != 0;
 if (bit0 && bit5) return 2;
 if (bit0) return 3; // 1P Split: bit 0 alone
 return 1;
 }

    static void SetMode(GameState st, int mode)
    {
        st.Set(F("ModeFlag0"), mode & 1);
        st.Set(F("ModeFlag5"), (mode >> 5) & 1);
        st.Set(F("Difficulty"), (mode >> 8) & 3);
    }

    /// <summary>Map a 1-based system (1..12) to the race index its first race
    /// carries in $7E:0444 — the group starts in the race→system table
    /// $04:A240, identical to the values the planet-warp cheats write.</summary>
    internal static int PlanetToRace(int planet)
    {
        if (planet < 1 || planet > SystemNames.Length)
            throw new FormatException($"planet must be 1-{SystemNames.Length}");
        int[] starts = { 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 };
        return starts[planet - 1];
    }

    /// <summary>Name of the system a race index belongs to ($04:A240 groups),
    /// or null past the last race (47 entries, 0-46).</summary>
    internal static string? SystemOfRace(int race)
    {
        if (race < 0 || race > 46) return null;
        int[] starts = { 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 };
        int sys = 0;
        for (int i = 0; i < starts.Length; i++)
            if (race >= starts[i]) sys = i;
        return SystemNames[sys];
    }

    static void ApplyOwnedFromSpec(GameState st, string[] fields, string? spec)
    {
        if (spec == null) return;
        int mask = spec.Equals("all", StringComparison.OrdinalIgnoreCase) ? 0x1F
                 : spec.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0
                 : int.Parse(spec, CultureInfo.InvariantCulture);
        ApplyOwned(st, fields, mask);
    }

    // Owned-item fields in shop-menu order ($00:B371): bit0 Jump ($0398),
    // 1 Attractor ($0399), 2 Warp ($039A), 3 Infra-red ($039C), 4 White out
    // ($039B). NOTE the RAM order differs from the menu order for the last
    // two — proven by the status drawer's dispatch table $00:9EEA. The ROM
    // field table's duplicate $039B stream entry is decoded as P1UnusedInfra
    // and is shadowed by the White out slot (last duplicate wins). bit and are never set directly.
    internal static readonly string[] P1Owned = { "P1Jump", "P1Attract", "P1Warp", "P1Infra", "P1White" };
    internal static readonly string[] P2Owned = { "P2Jump", "P2Attract", "P2Warp", "P2Infra", "P2White" };

    /// <summary>Set the owned-item bits from a 5-bit mask: bit0 Jump, 1 Attractor,
    /// 2 Warp, 3 Infra-red, 4 White out (the shop menu's own order, $00:B371).</summary>
    internal static void ApplyOwned(GameState st, string[] fields, int mask)
    {
        if (mask < 0 || mask > 0x1F) throw new FormatException($"owned items must be 0-31 or all/none");
        for (int b = 0; b < fields.Length; b++)
            st.Set(F(fields[b]), (mask >> b) & 1);
    }

    internal static int OwnedMask(GameState st, string[] fields)
    {
        int m = 0;
        for (int b = 0; b < fields.Length; b++)
            if (st.Get(F(fields[b])) != 0) m |= 1 << b;
        return m;
    }

    internal static string OwnedNames(int mask)
    {
        string[] names = { "Jump", "Attractor", "Warp", "Infra-red", "White out" };
        var owned = new List<string>();
        for (int b = 0; b < names.Length; b++)
            if (((mask >> b) & 1) != 0) owned.Add(names[b]);
        return owned.Count == 0 ? "none" : string.Join(", ", owned);
    }

    // ---- decode ------------------------------------------------------------
    static int CliDecode(string pw)
    {
        string? cheat = PasswordCodec.MatchCheat(pw);
        if (cheat != null)
        {
            var eff = PasswordCodec.Cheats.First(c => c.Keyword == cheat).Effect;
            Console.WriteLine($"Secret keyword: {cheat} - {eff}");
            return 0;
        }

        var p = PasswordCodec.Parse(pw);
        Console.WriteLine("Password        : " + PasswordCodec.Format(p.Symbols));
        Console.WriteLine("Game barcode    : " + PasswordCodec.FormatMinimal(p.Symbols) + "  (19-char form the game's screen prints)");
        Console.WriteLine($"Checksum        : stored ${p.StoredChecksum:X3}  computed ${p.ComputedChecksum:X3}  -> {(p.ChecksumMatches ? "VALID" : "INVALID (game would reject)")}");
        Console.WriteLine("Symbols (5-bit) : " + string.Join(' ', p.Symbols.Select(s => s.ToString("X2"))));
        Console.WriteLine();
        PrintState(p.State, null);
        return p.ChecksumMatches ? 0 : 1;
    }

    public static void PrintState(GameState st, string? pw)
    {
        Console.WriteLine("Player 1");
        Console.WriteLine($"  credits ${GameLimits.CreditsToMoney(st.Get(F("P1Credits"))),9:N0}   paint {st.Get(F("P1Paint")) + 1} (1-7)");
        Console.WriteLine($"  engine {st.Get(F("P1Engine"))}   gearbox {st.Get(F("P1Gearbox"))}   tires {st.Get(F("P1Tires"))}   armor {st.Get(F("P1Armor"))}   boost {st.Get(F("P1Boost"))}   paint {st.Get(F("P1Paint")) + 1} (1-7)");
        int o1 = OwnedMask(st, P1Owned);
        Console.WriteLine($"  owned items: {OwnedNames(o1)} [{Convert.ToString(o1, 2).PadLeft(5, '0')}]");
        Console.WriteLine("Player 2");
        Console.WriteLine($"  credits ${GameLimits.CreditsToMoney(st.Get(F("P2Credits"))),9:N0}   paint {st.Get(F("P2Paint")) + 1} (1-7)");
        Console.WriteLine($"  engine {st.Get(F("P2Engine"))}   gearbox {st.Get(F("P2Gearbox"))}   tires {st.Get(F("P2Tires"))}   armor {st.Get(F("P2Armor"))}   boost {st.Get(F("P2Boost"))}   paint {st.Get(F("P2Paint")) + 1} (1-7)");
        int o2 = OwnedMask(st, P2Owned);
        Console.WriteLine($"  owned items: {OwnedNames(o2)} [{Convert.ToString(o2, 2).PadLeft(5, '0')}]");
        Console.WriteLine($"Race/progress   : {st.Get(F("Race"))} ($7E:0444{(SystemOfRace(st.Get(F("Race"))) is { } sys ? $", system {sys}" : "")})");
 Console.WriteLine($"Players : {PlayersOf(st)} ({(PlayersOf(st) == 2 ? "2P split screen, $03DC bits 0+5" : PlayersOf(st) == 3 ? "1P Split, $03DC bit 0 (bit 5 clear)" : "$03DC bits 0+5 clear")})");
        int diff = st.Get(F("Difficulty"));
        Console.WriteLine($"Difficulty      : {(diff < DifficultyNames.Length ? DifficultyNames[diff] : $"out of range {diff}")} ($7E:03DC bits 8-9, raw mode ${GetMode(st):X3})");
        bool sa1Only = new[] { "P1Engine", "P1Gearbox", "P1Tires", "P1Armor", "P1Boost",
                               "P2Engine", "P2Gearbox", "P2Tires", "P2Armor", "P2Boost" }
                           .Any(f => st.Get(F(f)) >= 6);
        if (sa1Only)
            Console.WriteLine("* Part levels 6-7 (LV.7-LV.8) require the SA-1 edition build (TG_SA1_PARTTABLE=1); the stock game reads past its 6-entry tables.");
        if (pw != null) Console.WriteLine();
    }

    /// <summary>Return PrintState as a string (GUI + tests reuse the CLI's exact
    /// formatting; PrintState itself keeps writing to stdout).</summary>
    internal static string StateText(GameState st)
    {
        var old = Console.Out;
        try
        {
            using var sw = new StringWriter();
            Console.SetOut(sw);
            PrintState(st, null);
            return sw.ToString().TrimEnd();
        }
        finally { Console.SetOut(old); }
    }
}
