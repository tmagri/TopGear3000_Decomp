// Program.cs - Top Gear 3000 password generator CLI.
//
//   Tg3kPassword gen [--planet N] [--credits N] [--engine N] [--gearbox N] [--tires N] [--armor N]
//                         [--boost] [--weapons N|all] [--p2 ...same...] [--race N] [--car N] [--diff N]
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
        Console.WriteLine("  --planet N      1-13 planet (1-13, mapped to the race index the game uses)");
        Console.WriteLine("  --race N        raw race/progress index 0-63 written to $7E:0444");
        Console.WriteLine("  --credits N     credits 0-8191 (the password stores money mod 8192)");
        Console.WriteLine("  --engine N      engine level 0-5      --gearbox N   0-5 (LV.1-LV.6)");
        Console.WriteLine("  --tires N       tires level 0-5       --armor N     0-5");
        Console.WriteLine("  --boost         equip boost           --weapons N   bitmask (or 'all')");
        Console.WriteLine("  --car N         car 0-3 (CHEETAH/DEMON/PHANTOM/PEGASUS)");
        Console.WriteLine("  --diff N        difficulty 0-2 (EASY/MEDIUM/HARD)");
        Console.WriteLine("  --mode N        raw $7E:03DC bits 0-9 (overrides --planet's mode bits)");
        Console.WriteLine("  --p2-diff N     P2 difficulty 0-2 (the game copies P1's at 2P race start)");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  Tg3kPassword gen --planet 5 --credits 6000 --engine 5 --gearbox 4 --tires 3 --armor 2 --boost --weapons all");
        Console.WriteLine("  Tg3kPassword decode \"BBBB BBBB BBBB BBBB BBBB B\"");
    }

    // ---- gen ---------------------------------------------------------------
    static int CliGen(string[] a)
    {
        var st = new GameState();
        int? race = null, mode = null;
        string? weapons = null, p2weapons = null;

        for (int i = 0; i < a.Length; i++)
        {
            string k = a[i];
            int Val() => i + 1 < a.Length ? int.Parse(a[++i], CultureInfo.InvariantCulture) : throw new FormatException(k + " needs a value");

            switch (k)
            {
                case "--planet":   race ??= PlanetToRace(Val()); break;
                case "--race":     race = Val(); break;
                case "--credits":  st.SetInput(F("P1Credits"), Val()); break;
                case "--engine":   st.SetInput(F("P1Engine"), Val()); break;
                case "--gearbox":  st.SetInput(F("P1Gearbox"), Val()); break;
                case "--tires":    st.SetInput(F("P1Tires"), Val()); break;
                case "--armor":    st.SetInput(F("P1Armor"), Val()); break;
                case "--boost":    st.Set(F("P1Boost"), 1); break;
                case "--weapons":  weapons = a[++i]; break;
                case "--car":      st.SetInput(F("P1CarModel"), Val()); break;
                case "--diff":     st.SetInput(F("P1Difficulty"), Val()); break;
                case "--mode":     mode = Val(); break;

                case "--p2-credits":  st.SetInput(F("P2Credits"), Val()); break;
                case "--p2-engine":   st.SetInput(F("P2Engine"), Val()); break;
                case "--p2-gearbox":  st.SetInput(F("P2Gearbox"), Val()); break;
                case "--p2-tires":    st.SetInput(F("P2Tires"), Val()); break;
                case "--p2-armor":    st.SetInput(F("P2Armor"), Val()); break;
                case "--p2-boost":    st.Set(F("P2Boost"), 1); break;
                case "--p2-weapons":  p2weapons = a[++i]; break;
                case "--p2-car":      st.SetInput(F("P2CarModel"), Val()); break;
                case "--p2-diff":     st.SetInput(F("P2Difficulty"), Val()); break;
                default: throw new FormatException("unknown option " + k);
            }
        }

        if (race.HasValue) st.Set(F("Race"), race.Value);
        if (mode.HasValue) SetMode(st, mode.Value);
        else if (race.HasValue && (GetMode(st) & 0x0300) == 0) SetMode(st, 0x0300);   // championship-in-progress bits

        ApplyWeapons(st, "P1", weapons);
        ApplyWeapons(st, "P2", p2weapons);

        string pw = PasswordCodec.Generate(st);
        Console.WriteLine(pw);
        PrintState(st, pw);
        return 0;
    }

    static Field F(string name) => FieldTable.All.First(f => f.Name == name);

    static int GetMode(GameState st) => (st.Get(F("ModeFlag0")) << 0) | (st.Get(F("ModeFlag5")) << 5) | (st.Get(F("ModeFlag8")) << 8);

    static void SetMode(GameState st, int mode)
    {
        st.Set(F("ModeFlag0"), mode & 1);
        st.Set(F("ModeFlag5"), (mode >> 5) & 1);
        st.Set(F("ModeFlag8"), (mode >> 8) & 3);
    }

    /// <summary>
    /// Map a 1-based planet (1..13) to the race index the game writes to
    /// $7E:0444. Values are the ones the game's own planet-warp cheats use
    /// ($0A:BDEA..$0A:BE1F): 0,3,7,11,15,20,24,28,32,35,39,42 (12 entries).
    /// Planet 13 is the value the all-B password decodes to (1) — see docs.
    /// </summary>
    static int PlanetToRace(int planet)
    {
        int[] warp = { 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 };
        if (planet < 1 || planet > warp.Length)
            throw new FormatException($"planet must be 1-{warp.Length}");
        return warp[planet - 1];
    }

    internal static void ApplyWeapons(GameState st, string p, string? spec)
    {
        if (spec == null) return;
        var slots = FieldTable.All.Where(f => f.Name.StartsWith(p + "Weapon", StringComparison.Ordinal))
                                  .OrderBy(f => f.Name).ToArray();
        int mask = spec.Equals("all", StringComparison.OrdinalIgnoreCase) ? 0x1F
                 : spec.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0
                 : int.Parse(spec, CultureInfo.InvariantCulture);
        int max = (1 << slots.Length) - 1;
        if (mask < 0 || mask > max) throw new FormatException($"weapons must be 0-{max} or all/none");
        for (int b = 0; b < slots.Length; b++)
            st.Set(slots[b], (mask >> b) & 1);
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
        Console.WriteLine($"Checksum        : stored ${p.StoredChecksum:X3}  computed ${p.ComputedChecksum:X3}  -> {(p.ChecksumMatches ? "VALID" : "INVALID (game would reject)")}");
        Console.WriteLine("Symbols (5-bit) : " + string.Join(' ', p.Symbols.Select(s => s.ToString("X2"))));
        Console.WriteLine();
        PrintState(p.State, null);
        return p.ChecksumMatches ? 0 : 1;
    }

    public static void PrintState(GameState st, string? pw)
    {
        Console.WriteLine("Player 1");
        Console.WriteLine($"  credits ${st.Get(F("P1Credits")),6}   car {st.Get(F("P1CarModel"))}   difficulty {st.Get(F("P1Difficulty"))}");
        Console.WriteLine($"  engine {st.Get(F("P1Engine"))}   gearbox {st.Get(F("P1Gearbox"))}   tires {st.Get(F("P1Tires"))}   armor {st.Get(F("P1Armor"))}   boost {(st.Get(F("P1Boost")) != 0 ? "yes" : "no")}");
        int w1 = WeaponMask(st, "P1");
        Console.WriteLine($"  weapons {Convert.ToString(w1, 2).PadLeft(WeaponBits("P1"), '0')} ({w1})");
        Console.WriteLine("Player 2");
        Console.WriteLine($"  credits ${st.Get(F("P2Credits")),6}   car {st.Get(F("P2CarModel"))}");
        Console.WriteLine($"  engine {st.Get(F("P2Engine"))}   gearbox {st.Get(F("P2Gearbox"))}   tires {st.Get(F("P2Tires"))}   armor {st.Get(F("P2Armor"))}   boost {(st.Get(F("P2Boost")) != 0 ? "yes" : "no")}");
        int w2 = WeaponMask(st, "P2");
        Console.WriteLine($"  weapons {Convert.ToString(w2, 2).PadLeft(WeaponBits("P2"), '0')} ({w2})");
        Console.WriteLine($"Race/progress   : {st.Get(F("Race"))} ($7E:0444)");
        Console.WriteLine($"Mode flags      : ${GetMode(st):X3} ($7E:03DC bits 0-9)");
        if (pw != null) Console.WriteLine();
    }

    internal static int WeaponBits(string p) => FieldTable.All.Count(f => f.Name.StartsWith(p + "Weapon", StringComparison.Ordinal));

    internal static int WeaponMask(GameState st, string p)
    {
        int m = 0;
        foreach (var f in FieldTable.All.Where(f => f.Name.StartsWith(p + "Weapon", StringComparison.Ordinal)))
        {
            int digit = f.Name[^1] - '1';
            m |= st.Get(f) << digit;
        }
        return m;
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
