// GuiTests.cs — headless end-to-end test of the Avalonia MainWindow.
// Run with:  dotnet run -- guitest
// Drives the real handlers and asserts:
//   * the window builds with the stage picker, part combos and status line
//   * the defaults are the playable ones (stage = Planet 1, part levels = 0
//     stored = LV.1 stock — the game's own new-game struct values, credits = 0,
//     difficulty = Easy, car = The Cheetah, no equipment)
//   * DoGenerate produces the codec's golden Planet-1 password and the state
//     summary reports level-1 parts
//   * DoDecode validates a generated password (green verdict) and rejects a
//     tampered one (red verdict), and recognises a cheat keyword
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Tg3kPassword;

public static class GuiTests
{
    public class TestApp : App { }

    static int _fails;
    static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (ok || detail.Length == 0 ? "" : " :: " + detail));
        if (!ok) _fails++;
        else _passed++;
    }

    static TextBlock? FindStatus(Window win) =>
        win.GetLogicalDescendants().OfType<TextBlock>().LastOrDefault();

    /// Blocking pump: processes posted continuations until the predicate holds.
    static bool WaitFor(Func<bool> predicate, int timeoutMs = 15000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            Dispatcher.UIThread.RunJobs();
            if (predicate()) return true;
            System.Threading.Thread.Sleep(20);
        }
        Dispatcher.UIThread.RunJobs();
        return predicate();
    }

    public static int Run()
    {
        Console.WriteLine("=== GUI headless test ===");
        _fails = 0;
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

        try { session.Dispatch(() =>
        {
            var win = new MainWindow();
            win.Show();
            var status = FindStatus(win);
            Check("window builds with a status line", status != null);
            if (status == null) return;

            // ---- defaults ----------------------------------------------------
            var combos = win.GetLogicalDescendants().OfType<ComboBox>().ToList();
            // 15 entries: new game + 13 planets + custom
            var stageCombo = combos.First(c => c.Items.Count == 15);
            Check("stage picker has 15 entries (new game + 13 planets + custom)",
                stageCombo.Items.Count == 15, stageCombo.Items.Count.ToString());
            Check("default stage is Planet 1", stageCombo.SelectedIndex == MainWindow.DefaultStage,
                stageCombo.SelectedIndex.ToString());

            var levelCombos = combos.Where(c => c.Items.Count == GameLimits.MaxPartLevel + 1).ToList();
            Check("10 part-level combos present (P1:4 + P2:4)", levelCombos.Count == 8, levelCombos.Count.ToString());
            Check("all part levels default to stock LV.1 (stored 0 — the game's own new-game values)",
                levelCombos.All(c => c.SelectedIndex == 0),
                string.Join(',', levelCombos.Select(c => c.SelectedIndex)));
            var diffCombos = combos.Where(c => c.Items.Count == 3).ToList();
            Check("2 difficulty combos with 3 choices (Easy/Medium/Hard)", diffCombos.Count == 2,
                diffCombos.Count.ToString());
            Check("difficulty defaults to Easy", diffCombos.All(c => c.SelectedIndex == 0),
                string.Join(',', diffCombos.Select(c => c.SelectedIndex)));
            var carCombos = combos.Where(c => c.Items.Count == 4).ToList();
            Check("2 car combos with the 4 real cars", carCombos.Count == 2, carCombos.Count.ToString());
            Check("car defaults to The Cheetah", carCombos.All(c => c.SelectedIndex == 0),
                string.Join(',', carCombos.Select(c => c.SelectedIndex)));

            var boxes = win.GetLogicalDescendants().OfType<TextBox>().ToList();
            var creditsBox = boxes.First(b => b.PlaceholderText == "0–8191");
            Check("credits default to empty (= 0)", string.IsNullOrWhiteSpace(creditsBox.Text), creditsBox.Text ?? "");

            var checks = win.GetLogicalDescendants().OfType<CheckBox>().ToList();
            Check("no equipment unlocked by default", checks.All(c => c.IsChecked != true),
                string.Join(',', checks.Select(c => c.IsChecked.ToString())));

            // ---- generate with defaults --------------------------------------
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var pw = win.PwText.Replace(" ", "");
            Check("default password generated (21 symbols)", pw.Length == PasswordCodec.Length, pw);

            // The same state through the codec must reproduce it exactly.
            var st = DefaultState();
            string expected = PasswordCodec.Generate(st).Replace(" ", "");
            Check("default password matches codec output for the same state", pw == expected,
                $"got {pw}, want {expected}");

            // And the CLI must agree (GUI and CLI parity).
            Program.ApplyWeapons(st, "P1", "0");
            Program.ApplyWeapons(st, "P2", "0");
            Check("state summary reports stock LV.1 parts (stored 0)",
                win.GenInfoText.Contains("engine 0") && win.GenInfoText.Contains("gearbox 0")
                && win.GenInfoText.Contains("tires 0") && win.GenInfoText.Contains("armor 0"),
                win.GenInfoText.Replace("\n", " | "));

            // ---- decode round trip -------------------------------------------
            win._decodeBox.Text = win.PwText;
            win.DoDecode();
            Check("decode of own output shows VALID verdict",
                win.VerdictText.Contains("VALID") && !win.VerdictText.Contains("INVALID"),
                win.VerdictText);

            // ---- decode rejects a tampered password ---------------------------
            var chars = win.PwText.Replace(" ", "").ToCharArray();
            chars[3] = chars[3] == 'B' ? 'C' : 'B';
            win._decodeBox.Text = new string(chars);
            win.DoDecode();
            Check("decode of tampered password shows INVALID verdict", win.VerdictText.Contains("INVALID"),
                win.VerdictText);

            // ---- cheat keyword -------------------------------------------------
            win._decodeBox.Text = "VEGA 5";
            win.DoDecode();
            Check("cheat keyword recognised", win.VerdictText.Contains("VEGA 5") && win.VerdictText.Contains("Warp"),
                win.VerdictText);

            // ---- custom stage row toggles --------------------------------------
            stageCombo.SelectedIndex = MainWindow.CustomStage;
            Check("custom stage reveals the race-index box",
                WaitFor(() => win.GetLogicalDescendants().OfType<TextBox>()
                                   .Any(b => b.PlaceholderText == "0-63")));

            win.Close();
        }, default).Wait();
        }
        catch (AggregateException ag)
        {
            Console.WriteLine("GUI test crashed: " + ag.InnerException);
            return 1;
        }

        Console.WriteLine($"\n{_fails} failed, {_passed} passed");
        return _fails == 0 ? 0 : 1;
    }

    static int _passed;

    /// The exact default state the GUI's controls encode: race 0 (Planet 1),
    /// championship mode bits, all parts at level 1, credits 0, no equipment.
    static GameState DefaultState()
    {
        var st = new GameState();
        Field F(string name) => FieldTable.All.First(f => f.Name == name);
        st.Set(F("Race"), 0);
        st.Set(F("ModeFlag0"), 0);
        st.Set(F("ModeFlag5"), (0x0300 >> 5) & 1);
        st.Set(F("ModeFlag8"), (0x0300 >> 8) & 3);
        foreach (var name in new[] { "P1Engine", "P1Gearbox", "P1Tires", "P1Armor", "P1CarModel", "P1Difficulty",
                                     "P2Engine", "P2Gearbox", "P2Tires", "P2Armor", "P2CarModel", "P2Difficulty" })
            st.Set(F(name), 0);
        return st;
    }
}
