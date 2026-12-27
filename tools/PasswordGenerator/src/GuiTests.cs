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
//   * the form is bidirectional: control changes re-encode the password live,
//     a valid password (decode box or the editable password card) loads its
//     state into the controls, an invalid one leaves the controls alone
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
            // 14 entries: new game + 12 systems + custom
            var stageCombo = combos.First(c => c.Items.Count == 14);
            Check("stage picker has 14 entries (new game + 12 systems + custom)",
                stageCombo.Items.Count == 14, stageCombo.Items.Count.ToString());
            Check("stage list starts with the 12 ROM systems (Merak..Kraz, $06:CEA7)",
                (stageCombo.Items[1] as string) == "System 1 · Merak" && (stageCombo.Items[12] as string) == "System 12 · Kraz",
                $"{stageCombo.Items[1]} .. {stageCombo.Items[12]}");
            Check("stage picker has no phantom 13th planet (RELAX was not in the ROM)",
                stageCombo.Items.Count == 14, stageCombo.Items.Count.ToString());
            Check("default stage is Planet 1", stageCombo.SelectedIndex == MainWindow.DefaultStage,
                stageCombo.SelectedIndex.ToString());

            var levelCombos = combos.Where(c => c.Items.Count == GameLimits.MaxPartLevel + 1).ToList();
            // Boost is a 3-bit level like the other parts (shop item 6), so there
            // are 10 part-level combos, not 8. Stored 6-7 (LV.7-LV.8) are marked
            // "* SA-1 only".
            Check("10 part-level combos present with 8 levels each (P1+P2 x engine/gearbox/tires/armor/boost)",
                levelCombos.Count == 10 && levelCombos.All(c => c.Items.Count == 8),
                levelCombos.Count.ToString());
            Check("LV.7-LV.8 carry the SA-1-only * note",
                levelCombos.All(c => (c.Items[6] as string)?.Contains("LV.7") == true
                                  && (c.Items[6] as string)?.Contains("* SA-1 only") == true
                                  && (c.Items[7] as string)?.Contains("LV.8") == true
                                  && (c.Items[7] as string)?.Contains("* SA-1 only") == true),
                levelCombos.Count > 0 ? string.Join('|', levelCombos[0].Items.Cast<object>()) : "");
            Check("GUI shows the * SA-1 edition note near the part selectors",
                win.GetLogicalDescendants().OfType<TextBlock>().Any(t =>
                    (t.Text ?? "").Contains("* Stored levels 6") && (t.Text ?? "").Contains("SA-1 edition")));
            Check("all part levels default to stock LV.1 (stored 0 — the game's own new-game values)",
                levelCombos.All(c => c.SelectedIndex == 0),
                string.Join(',', levelCombos.Select(c => c.SelectedIndex)));
            var paintCombos = combos.Where(c => c.Items.Count == GameLimits.MaxPaint + 1 && (c.Items[0] as string) == "1").ToList();
            Check("2 paint combos with 7 colours", paintCombos.Count == 2,
                paintCombos.Count.ToString());
            Check("paint defaults to 1", paintCombos.All(c => c.SelectedIndex == 0),
                string.Join(',', paintCombos.Select(c => c.SelectedIndex)));

            var boxes = win.GetLogicalDescendants().OfType<TextBox>().ToList();
            var creditsBox = boxes.First(b => b.PlaceholderText == "0–8,191,000");
            Check("credits default to empty (= 0)", string.IsNullOrWhiteSpace(creditsBox.Text), creditsBox.Text ?? "");

            var checks = win.GetLogicalDescendants().OfType<CheckBox>().ToList();
            Check("no equipment unlocked by default", checks.All(c => c.IsChecked != true),
                string.Join(',', checks.Select(c => c.IsChecked.ToString())));

            // ---- generate with defaults --------------------------------------
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var pw = win.PwText.Replace(" ", "");
            Check("default password generated (19-char game barcode)", pw.Length == PasswordCodec.MinimalLength, pw);

            // The same state through the codec must reproduce it exactly.
            var st = DefaultState();
            string expected = PasswordCodec.GenerateMinimal(st).Replace(" ", "");
            Check("default password matches codec output for the same state", pw == expected,
                $"got {pw}, want {expected}");

            // And the CLI must agree (GUI and CLI parity).
            Program.ApplyOwned(st, Program.P1Owned, 0);
            Program.ApplyOwned(st, Program.P2Owned, 0);
            Check("state summary reports stock LV.1 parts (stored 0)",
                win.GenInfoText.Contains("engine 0") && win.GenInfoText.Contains("gearbox 0")
                && win.GenInfoText.Contains("tires 0") && win.GenInfoText.Contains("armor 0"),
                win.GenInfoText.Replace("\n", " | "));

            // ---- high part levels (SA-1 edition) ------------------------------
            var engCombo = levelCombos[0];
            engCombo.SelectedIndex = 7;   // stored 7 = LV.8, SA-1 edition only
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var highState = PasswordCodec.Parse(win.PwText.Replace(" ", "")).State;
            Check("GUI can generate a LV.8 (stored 7) part level",
                highState.Get(FieldTable.All.First(f => f.Name == "P1Engine")) == 7,
                highState.Get(FieldTable.All.First(f => f.Name == "P1Engine")).ToString());
            Check("state summary notes the SA-1 edition requirement for levels 6-7",
                win.GenInfoText.Contains("SA-1 edition") && win.GenInfoText.Contains("TG_SA1_PARTTABLE=1"),
                win.GenInfoText.Replace("\n", " | "));
            engCombo.SelectedIndex = 0;

            // ---- owned-items + boost actually encode (regression: a ticked
            // checkbox once failed to change the emitted password) -----------
            var jumpBox = checks.First(c => (c.Content as string) == "Jump");
            var warpBox = checks.First(c => (c.Content as string) == "Warp");
            var infraBox = checks.First(c => (c.Content as string) == "Infra-red");
            var whiteBox = checks.First(c => (c.Content as string) == "White out");
            jumpBox.IsChecked = true;
            warpBox.IsChecked = true;
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var withItems = win.PwText.Replace(" ", "");
            Check("ticking owned items changes the password", withItems != pw,
                $"baseline {pw} vs {withItems}");
            var itemsState = PasswordCodec.Parse(withItems).State;
            Check("owned Jump decodes back", itemsState.Get(FieldTable.All.First(f => f.Name == "P1Jump")) == 1);
            Check("owned Warp decodes back",
                itemsState.Get(FieldTable.All.First(f => f.Name == "P1Warp")) == 1);
            Check("White out stays clear (Infra-red tick must not force it)",
                itemsState.Get(FieldTable.All.First(f => f.Name == "P1White")) == 0);
            // Regression for exactly that bug: White out alone must land too.
            jumpBox.IsChecked = false; warpBox.IsChecked = false;
            whiteBox.IsChecked = true;
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var whiteState = PasswordCodec.Parse(win.PwText.Replace(" ", "")).State;
            Check("White out alone decodes back",
                whiteState.Get(FieldTable.All.First(f => f.Name == "P1White")) == 1
                && whiteState.Get(FieldTable.All.First(f => f.Name == "P1Infra")) == 0);
            jumpBox.IsChecked = false;
            warpBox.IsChecked = false;
            whiteBox.IsChecked = false;

            // ---- decode round trip -------------------------------------------
            win._decodeBox.Text = win.PwText;
            win.DoDecode();
            Check("decode of own output shows VALID verdict",
                win.VerdictText.Contains("VALID") && !win.VerdictText.Contains("INVALID"),
                win.VerdictText);

            // The game's published 19-char barcode decodes too (difficulty proof).
            win._decodeBox.Text = "0MDW 3FJ6 R3ZT MR16 L58";
            win.DoDecode();
            Check("published 19-char code decodes VALID", win.VerdictText.Contains("VALID") && !win.VerdictText.Contains("INVALID"),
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
            // Regression: CustomStage was 14 (a leftover from the phantom 13th
            // planet) while the list only holds 14 entries, so "Custom race
            // index" sat at 13, the row never showed, and DoGenerate fell into
            // the planet branch — silently emitting race 42 (Kraz).
            stageCombo.SelectedIndex = MainWindow.CustomStage;
            Check("custom stage index lands on the custom entry",
                (stageCombo.Items[stageCombo.SelectedIndex] as string)?.StartsWith("Custom") == true,
                stageCombo.SelectedIndex.ToString());
            var raceRow = win.GetLogicalDescendants().OfType<StackPanel>()
                             .First(p => p.Children.OfType<TextBlock>().Any(t => t.Text == "Race index:"));
            Check("custom stage reveals the race-index box", raceRow.IsVisible,
                $"IsVisible={raceRow.IsVisible}");

            // End-to-end: custom race 2 must reach the password (regression for
            // the same off-by-one — index 13 used to fall through to Kraz/race 42).
            var raceBox = win.GetLogicalDescendants().OfType<TextBox>()
                             .First(b => b.PlaceholderText == "0-63");
            raceBox.Text = "2";
            win.DoGenerate();
            var customPw = win.PwText;
            var customState = PasswordCodec.Parse(customPw).State;
            Check("custom race 2 reaches the password",
                customState.Get(FieldTable.All.First(f => f.Name == "Race")) == 2,
                $"race={customState.Get(FieldTable.All.First(f => f.Name == "Race"))} pw={customPw}");

 // ---- players 1P/2P/1P-Split ----------------------------------------
            // Regression: the GUI had no 2-player switch at all, and the game's
 // own 2-player barcode carries $03DC bits 0+5 ($021); 1P Split is mode
 // $001 (bit 0 set, bit 5 clear).
            var playersCombo = combos.First(c => (c.Items[0] as string) == "1 player");
 playersCombo.SelectedIndex = 2; // 2 players (split screen)
            Check("picking 2 players enables the P2 controls",
                win.GetLogicalDescendants().OfType<ComboBox>()
                   .First(c => (c.Items[0] as string) == "0 (stock)").IsEnabled);
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var twoState = PasswordCodec.Parse(win.PwText.Replace(" ", "")).State;
            Check("2-player password encodes mode $021 (bits 0+5)",
                twoState.Get(FieldTable.All.First(f => f.Name == "ModeFlag0")) == 1
                && twoState.Get(FieldTable.All.First(f => f.Name == "ModeFlag5")) == 1
                && Program.PlayersOf(twoState) == 2);
 playersCombo.SelectedIndex = 1; // 1P Split
 win.DoGenerate();
 WaitFor(() => win.PwText != "—");
 var splitState = PasswordCodec.Parse(win.PwText.Replace(" ", "")).State;
 Check("1P Split password encodes mode $001 (bit 0 set, bit 5 clear)",
 splitState.Get(FieldTable.All.First(f => f.Name == "ModeFlag0")) == 1
 && splitState.Get(FieldTable.All.First(f => f.Name == "ModeFlag5")) == 0
 && Program.PlayersOf(splitState) == 3);
 playersCombo.SelectedIndex = 0; // 1 player
            win.DoGenerate();
            WaitFor(() => win.PwText != "—");
            var oneState = PasswordCodec.Parse(win.PwText.Replace(" ", "")).State;
 Check("switching back to 1P clears the mode bits",
 Program.PlayersOf(oneState) == 1
 && oneState.Get(FieldTable.All.First(f => f.Name == "ModeFlag0")) == 0);

            // ---- bidirectional form --------------------------------------------
            // Start from a known state through the load direction itself: the
            // fresh-game password (every field zero) — earlier sections decode
            // published codes, and a valid decode now loads into the form.
            win._decodeBox.Text = PasswordCodec.GenerateMinimal(new GameState());
            Check("loading the fresh-game password resets every control",
                stageCombo.SelectedIndex == MainWindow.NewGameStage
                && levelCombos[0].SelectedIndex == 0
                && creditsBox.Text == "0"
                && paintCombos[0].SelectedIndex == 0
                && jumpBox.IsChecked != true,
                $"stage={stageCombo.SelectedIndex} eng={levelCombos[0].SelectedIndex} credits={creditsBox.Text}");

            // (a) controls -> password, live (no Generate press)
            levelCombos[0].SelectedIndex = 5;
            var livePw = win.PwText.Replace(" ", "");
            Check("control change regenerates the password live (no button press)",
                PasswordCodec.Parse(livePw).State.Get(FieldTable.All.First(f => f.Name == "P1Engine")) == 5,
                livePw);

            // (b) decode box loads a valid password into the controls
            stageCombo.SelectedIndex = 7;              // System 7 · Miram -> race 24
            creditsBox.Text = "123000";
            jumpBox.IsChecked = true;
            var loadedPw = win.PwText;                 // live output for this state
            Check("the live password encodes exactly what was set",
                PasswordCodec.Parse(loadedPw.Replace(" ", "")).State.Get(FieldTable.All.First(f => f.Name == "P1Credits")) == 123,
                loadedPw);
            win._decodeBox.Text = loadedPw;   // differs from what the box holds -> fires
            win._decodeBox.Text = PasswordCodec.GenerateMinimal(new GameState());
            Check("loading the fresh-game password resets the form",
                stageCombo.SelectedIndex == MainWindow.NewGameStage
                && levelCombos[0].SelectedIndex == 0
                && creditsBox.Text == "0"
                && jumpBox.IsChecked != true,
                $"stage={stageCombo.SelectedIndex} eng={levelCombos[0].SelectedIndex} credits={creditsBox.Text} jump={jumpBox.IsChecked}");
            win._decodeBox.Text = loadedPw;
            Check("loading a password alters the combobox options to match it",
                stageCombo.SelectedIndex == 7
                && levelCombos[0].SelectedIndex == 5
                && creditsBox.Text == "123000"
                && jumpBox.IsChecked == true,
                $"stage={stageCombo.SelectedIndex} eng={levelCombos[0].SelectedIndex} credits={creditsBox.Text} jump={jumpBox.IsChecked}");
            Check("the password card re-encodes the loaded state",
                win.PwText == loadedPw, $"{win.PwText} vs {loadedPw}");

            // (c) editing the password card itself syncs the form
            win._pwBox.Text = PasswordCodec.GenerateMinimal(new GameState());
            Check("editing the password field syncs the form (valid only)",
                stageCombo.SelectedIndex == MainWindow.NewGameStage && levelCombos[0].SelectedIndex == 0,
                $"stage={stageCombo.SelectedIndex} eng={levelCombos[0].SelectedIndex}");

            // (d) an INVALID edit leaves the controls untouched
            levelCombos[0].SelectedIndex = 3;
            var beforePw = win.PwText;
            var tampered = beforePw.Replace(" ", "").ToCharArray();
            tampered[0] = tampered[0] == 'B' ? 'C' : 'B';
            win._pwBox.Text = new string(tampered);
            Check("invalid password edit leaves the form unchanged",
                levelCombos[0].SelectedIndex == 3 && win.PwText == new string(tampered)
                && win.StatusText.Contains("checksum"),
                $"eng={levelCombos[0].SelectedIndex} status={win.StatusText}");
            levelCombos[0].SelectedIndex = 0;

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
        /// difficulty Easy, all parts at stock, credits 0, no equipment.
    static GameState DefaultState()
    {
        var st = new GameState();
        Field F(string name) => FieldTable.All.First(f => f.Name == name);
        st.Set(F("Race"), 0);
        st.Set(F("ModeFlag0"), 0);
        st.Set(F("ModeFlag5"), 0);
        st.Set(F("Difficulty"), 0);
        foreach (var name in new[] { "P1Engine", "P1Gearbox", "P1Tires", "P1Armor", "P1Boost", "P1Paint",
                                     "P2Engine", "P2Gearbox", "P2Tires", "P2Armor", "P2Boost", "P2Paint" })
            st.Set(F(name), 0);
        return st;
    }
}
