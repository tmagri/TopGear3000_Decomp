// Gui.cs — the Avalonia shell for the Top Gear 3000 password generator.
// Same approach as RomPatcherCs's Gui.cs: the whole UI is built in C# (no XAML),
// dark Fluent theme, mono-font output cards. All codec work is pure arithmetic
// (microseconds), so everything stays on the UI thread — no cross-thread hazard.
//
//   Tg3kPassword            (no args)  → opens this window
//   Tg3kPassword gui                   → same, explicitly
using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Tg3kPassword;

public static class Gui
{
    public static void AppMain(string[] args)
    {
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }
}

public class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;

        Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty, new Thickness(16, 8)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
                new Setter(Avalonia.Controls.TextBlock.FontWeightProperty, FontWeight.SemiBold),
                new Setter(Button.BorderThicknessProperty, new Thickness(1)),
                new Setter(Button.BorderBrushProperty, new SolidColorBrush(Color.Parse("#5a6472"))),
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#2d4a7a"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Colors.White)),
            },
        });
        Styles.Add(new Style(x => x.OfType<Button>().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#3f6db5"))),
                new Setter(Button.BorderBrushProperty, new SolidColorBrush(Color.Parse("#7fb0ff"))),
            },
        });
        Styles.Add(new Style(x => x.OfType<Button>().Class(":pressed"))
        {
            Setters = { new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#24395c"))) },
        });
        Styles.Add(new Style(x => x.OfType<TextBox>())
        {
            Setters =
            {
                new Setter(TextBox.BackgroundProperty, new SolidColorBrush(Color.Parse("#1e1e22"))),
                new Setter(TextBox.ForegroundProperty, new SolidColorBrush(Color.Parse("#f0f0f0"))),
                new Setter(TextBox.BorderBrushProperty, new SolidColorBrush(Color.Parse("#4a4a52"))),
                new Setter(TextBox.CaretBrushProperty, new SolidColorBrush(Color.Parse("#7fb0ff"))),
                new Setter(Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty, new Thickness(8, 6)),
            },
        });
        Styles.Add(new Style(x => x.OfType<ComboBox>())
        {
            Setters =
            {
                new Setter(ComboBox.BackgroundProperty, new SolidColorBrush(Color.Parse("#1e1e22"))),
                new Setter(ComboBox.ForegroundProperty, new SolidColorBrush(Color.Parse("#f0f0f0"))),
                new Setter(ComboBox.BorderBrushProperty, new SolidColorBrush(Color.Parse("#4a4a52"))),
            },
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

public class MainWindow : Window
{
    // ---- brushes -------------------------------------------------------------
    static readonly SolidColorBrush Ink = new(Color.Parse("#e8e8ec"));
    static readonly SolidColorBrush Bright = new(Color.Parse("#f5f5f7"));
    static readonly SolidColorBrush Muted = new(Color.Parse("#8b93a1"));
    static readonly SolidColorBrush CardBg = new(Color.Parse("#202027"));
    static readonly SolidColorBrush CardBorder = new(Color.Parse("#33333c"));
    static readonly SolidColorBrush GoodBg = new(Color.Parse("#16301f"));
    static readonly SolidColorBrush GoodBorder = new(Color.Parse("#2f6b43"));
    static readonly SolidColorBrush GoodText = new(Color.Parse("#7ee2a0"));
    static readonly SolidColorBrush BadBg = new(Color.Parse("#33191b"));
    static readonly SolidColorBrush BadBorder = new(Color.Parse("#7a2f33"));
    static readonly SolidColorBrush BadText = new(Color.Parse("#ff9ba0"));
    static readonly SolidColorBrush InfoBg = new(Color.Parse("#14243a"));
    static readonly SolidColorBrush InfoBorder = new(Color.Parse("#2f5b8f"));
    static readonly SolidColorBrush InfoText = new(Color.Parse("#9cc8ff"));
    static readonly FontFamily Mono = new("Menlo, SFMono-Regular, Consolas, monospace");

    // ---- stage table (docs/game_systems/password_system.md §Planet Warp Cheats) ----
    // Planet 1..12 map to the race indices the game's own warp cheats write into
    // $7E:0444; planet 13 (Kraz) is the race the all-B password decodes to (1).
    internal static readonly string[] PlanetNames =
    {
        "RELAX", "Merak", "Zosma", "Sarin", "Alderam", "Kajam",
        "Lesath", "Miram", "Subrat", "Toygeta", "Vega 5", "Naosphein", "Kraz",
    };
    internal static readonly int[] PlanetRace = { 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 };
    internal const int CustomStage = 14;   // ComboBox index of "Custom race index"
    internal const int NewGameStage = 0;
    /// <summary>Default ComboBox selection: Planet 1 (race 0), so the generated
    /// password starts a championship at the first stage.</summary>
    internal const int DefaultStage = 1;

    // ---- controls ------------------------------------------------------------
    readonly ComboBox _stage = new() { MinWidth = 260 };
    readonly TextBox _raceBox = new() { MinWidth = 80, PlaceholderText = "0-63" };
    readonly StackPanel _raceRow;
    readonly TextBox _credits = new() { MinWidth = 100, PlaceholderText = "0–8191" };
    readonly TextBox _p2Credits = new() { MinWidth = 100, PlaceholderText = "0–8191" };

    readonly ComboBox _p1Engine = LevelCombo(), _p1Gearbox = LevelCombo(),
                      _p1Tires = LevelCombo(), _p1Armor = LevelCombo();
    readonly ComboBox _p1Car = CarCombo(), _p1Diff = DifficultyCombo();
    readonly ComboBox _p2Engine = LevelCombo(), _p2Gearbox = LevelCombo(),
                      _p2Tires = LevelCombo(), _p2Armor = LevelCombo();
    readonly ComboBox _p2Car = CarCombo(), _p2Diff = DifficultyCombo();
    readonly CheckBox _p1Boost = EquipCheck("Boost equipped");
    readonly CheckBox _p2Boost = EquipCheck("Boost equipped");
    // Equipment slots. P1 slots 3 and 4 alias the same storage bit ($039B bit 0)
    // and P2 slots 4 and 5 alias ($03CA bit 0), per the ROM's own field table —
    // so the UI offers them as one shared checkbox each, matching what the game
    // can actually distinguish.
    readonly CheckBox _p1e1 = EquipCheck("Slot 1"), _p1e2 = EquipCheck("Slot 2"),
                      _p1e34 = EquipCheck("Slots 3+4 (shared)"), _p1e5 = EquipCheck("Slot 5");
    readonly CheckBox _p2e1 = EquipCheck("Slot 1"), _p2e2 = EquipCheck("Slot 2"),
                      _p2e34 = EquipCheck("Slots 3+4 (shared)"), _p2e5 = EquipCheck("Slot 5");

    readonly TextBox _pwBox = new() { IsReadOnly = true, FontFamily = Mono, FontSize = 16 };
    readonly TextBlock _genInfo = new() { FontFamily = Mono, FontSize = 12, Foreground = Ink, TextWrapping = TextWrapping.Wrap };

    internal readonly TextBox _decodeBox = new() { FontFamily = Mono, FontSize = 14, PlaceholderText = "paste a 21-character password (or a cheat keyword)" };
    readonly Border _decodeVerdict = new()
    {
        CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10, 8),
        Margin = new Thickness(0, 6, 0, 0),
        Background = InfoBg,
        BorderBrush = InfoBorder,
        IsVisible = false,
    };
    readonly TextBlock _decodeVerdictText = new() { FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _decodeInfo = new() { FontFamily = Mono, FontSize = 12, Foreground = Ink, TextWrapping = TextWrapping.Wrap };

    readonly TextBlock _status = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 10, 0, 0),
        Foreground = Ink,
        FontFamily = Mono,
        FontSize = 12,
    };

    // Read-only views used by the headless GUI test.
    internal string PwText => _pwBox.Text ?? "";
    internal string StatusText => _status.Text ?? "";
    internal string GenInfoText => _genInfo.Text ?? "";
    internal string DecodeInfoText => _decodeInfo.Text ?? "";
    internal string VerdictText => _decodeVerdict.IsVisible ? (_decodeVerdictText.Text ?? "") : "";

    public MainWindow()
    {
        Title = "Top Gear 3000 — Password Generator";
        Width = 720; Height = 880;
        MinWidth = 560; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#18181c"));
        Foreground = Ink;

        _decodeVerdict.Child = _decodeVerdictText;

        _stage.Items.Add("New game (fresh championship)");
        for (int i = 0; i < PlanetNames.Length; i++)
            _stage.Items.Add($"Planet {i + 1} · {PlanetNames[i]}");
        _stage.Items.Add("Custom race index (0-63)");
        _stage.SelectedIndex = DefaultStage;
        _stage.SelectionChanged += (_, _) => _raceRow.IsVisible = _stage.SelectedIndex == CustomStage;
        _raceRow = RaceRow();
        _raceRow.IsVisible = false;

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 8 };
        var root = new ScrollViewer { Content = panel };

        // ---------- generate section ----------
        panel.Children.Add(Header("Generate a password"));

        var stageRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        stageRow.Children.Add(new TextBlock { Text = "Stage:", Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        stageRow.Children.Add(_stage);
        panel.Children.Add(stageRow);
        panel.Children.Add(_raceRow);

        panel.Children.Add(LabeledRow("Credits:", _credits, "(stored mod 8192 — max 8191)", _credits));

        panel.Children.Add(Header2("Player 1"));
        panel.Children.Add(PairRow("Engine:", _p1Engine, "Gearbox:", _p1Gearbox));
        panel.Children.Add(PairRow("Tires:", _p1Tires, "Armor:", _p1Armor));
        panel.Children.Add(PairRow("Car model:", _p1Car, "Difficulty:", _p1Diff));
        panel.Children.Add(_p1Boost);

        panel.Children.Add(Header2("Player 2 (2-player split screen)"));
        panel.Children.Add(PairRow("Engine:", _p2Engine, "Gearbox:", _p2Gearbox));
        panel.Children.Add(PairRow("Tires:", _p2Tires, "Armor:", _p2Armor));
        panel.Children.Add(PairRow("Car model:", _p2Car, "Difficulty:", _p2Diff));
        panel.Children.Add(_p2Boost);

        panel.Children.Add(Header2("Special equipment"));
        panel.Children.Add(EquipRow(_p1e1, _p1e2, _p1e34, _p1e5));
        panel.Children.Add(EquipRow(_p2e1, _p2e2, _p2e34, _p2e5));

        var genRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var genButton = new Button { Content = "Generate password", MinWidth = 160 };
        var copyButton = new Button { Content = "Copy" };
        genButton.Click += (_, _) => DoGenerate();
        copyButton.Click += (_, _) => DoCopy();
        genRow.Children.Add(genButton);
        genRow.Children.Add(copyButton);
        panel.Children.Add(genRow);

        panel.Children.Add(Card("Password", _pwBox));
        _pwBox.Text = "—";
        panel.Children.Add(Card("State summary", _genInfo));
        _genInfo.Text = "";

        // ---------- decode section ----------
        panel.Children.Add(new Separator { Margin = new Thickness(0, 18, 0, 10) });
        panel.Children.Add(Header("Decode a password"));
        panel.Children.Add(_decodeBox);
        var decodeButton = new Button { Content = "Decode", MinWidth = 120, Margin = new Thickness(0, 6, 0, 0) };
        decodeButton.Click += (_, _) => DoDecode();
        panel.Children.Add(decodeButton);
        panel.Children.Add(_decodeVerdict);
        panel.Children.Add(Card("Decoded state", _decodeInfo));
        _decodeInfo.Text = "";

        // ---------- cheats ----------
        panel.Children.Add(new Separator { Margin = new Thickness(0, 18, 0, 10) });
        panel.Children.Add(Header("Secret keyword passwords"));
        var cheatText = new TextBlock
        {
            FontFamily = Mono, FontSize = 12, Foreground = Ink,
            TextWrapping = TextWrapping.Wrap,
            Text = string.Join('\n', PasswordCodec.Cheats.Select(c => $"{c.Keyword,-16} {c.Effect}")),
        };
        panel.Children.Add(Card("Keywords ($0A:CDAB)", cheatText));

        // status last: the headless test finds the final TextBlock in the tree
        panel.Children.Add(new Separator { Margin = new Thickness(0, 18, 0, 10) });
        panel.Children.Add(new TextBlock { Text = "Output", FontWeight = FontWeight.Bold, Foreground = Bright });
        panel.Children.Add(_status);

        Content = root;
    }

    // ---- generate ------------------------------------------------------------
    internal void DoGenerate()
    {
        try
        {
            var st = new GameState();
            int stage = _stage.SelectedIndex;
            switch (stage)
            {
                case NewGameStage:
                    break;   // all fields zero — the verified fresh-start password
                case CustomStage:
                {
                    int race = ParseInt(_raceBox.Text, "race index", 0, 63);
                    st.Set(F("Race"), race);
                    SetMode(st, 0x0300);   // championship-in-progress bits, same as the CLI
                    break;
                }
                default:
                {
                    int p = stage;   // 1..13
                    st.Set(F("Race"), p == 13 ? 1 : PlanetRace[p - 1]);
                    SetMode(st, 0x0300);
                    break;
                }
            }

            int credits = string.IsNullOrWhiteSpace(_credits.Text) ? 0 : ParseInt(_credits.Text, "credits", 0, 8191);
            st.Set(F("P1Credits"), credits);
            int p2Credits = string.IsNullOrWhiteSpace(_p2Credits.Text) ? 0 : ParseInt(_p2Credits.Text, "P2 credits", 0, 8191);
            st.Set(F("P2Credits"), p2Credits);

            st.SetInput(F("P1Engine"), _p1Engine.SelectedIndex);
            st.SetInput(F("P1Gearbox"), _p1Gearbox.SelectedIndex);
            st.SetInput(F("P1Tires"), _p1Tires.SelectedIndex);
            st.SetInput(F("P1Armor"), _p1Armor.SelectedIndex);
            st.SetInput(F("P1CarModel"), _p1Car.SelectedIndex);
            st.SetInput(F("P1Difficulty"), _p1Diff.SelectedIndex);
            st.Set(F("P1Boost"), _p1Boost.IsChecked == true ? 1 : 0);

            st.SetInput(F("P2Engine"), _p2Engine.SelectedIndex);
            st.SetInput(F("P2Gearbox"), _p2Gearbox.SelectedIndex);
            st.SetInput(F("P2Tires"), _p2Tires.SelectedIndex);
            st.SetInput(F("P2Armor"), _p2Armor.SelectedIndex);
            st.SetInput(F("P2CarModel"), _p2Car.SelectedIndex);
            st.SetInput(F("P2Difficulty"), _p2Diff.SelectedIndex);
            st.SetInput(F("P2Boost"), _p2Boost.IsChecked == true ? 1 : 0);

            // Masks mirror the CLI's --weapons bitmask; the duplicated bit in each
            // player's mask keeps the aliased slot pair consistent.
            int p1Mask = (_p1e1.IsChecked == true ? 1 : 0)
                       | (_p1e2.IsChecked == true ? 2 : 0)
                       | (_p1e34.IsChecked == true ? 4 | 8 : 0)
                       | (_p1e5.IsChecked == true ? 16 : 0);
            int p2Mask = (_p2e1.IsChecked == true ? 1 : 0)
                       | (_p2e2.IsChecked == true ? 2 : 0)
                       | (_p2e34.IsChecked == true ? 4 | 8 : 0)
                       | (_p2e5.IsChecked == true ? 16 : 0);
            Program.ApplyWeapons(st, "P1", p1Mask.ToString(CultureInfo.InvariantCulture));
            Program.ApplyWeapons(st, "P2", p2Mask.ToString(CultureInfo.InvariantCulture));

            _pwBox.Text = PasswordCodec.Generate(st);
            _genInfo.Text = Program.StateText(st);
            _status.Text = "Password generated. Enter it on the game's password screen.";
        }
        catch (Exception e)
        {
            _status.Text = "error: " + e.Message;
        }
    }

    void DoCopy()
    {
        if (string.IsNullOrEmpty(_pwBox.Text) || _pwBox.Text == "—") { _status.Text = "Nothing to copy yet."; return; }
        // Avalonia 12 moved SetTextAsync off IClipboard; TryGetText/SetTextAsync live on the
        // concrete clipboard obtained from TopLevel. Use dynamic dispatch so this compiles
        // across versions; on failure the user can still select and copy manually.
        try
        {
            var clip = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clip == null) { _status.Text = "No clipboard available."; return; }
            clip.GetType().GetMethod("SetTextAsync", new[] { typeof(string) })
                ?.Invoke(clip, new[] { _pwBox.Text });
            _status.Text = "Password copied to the clipboard.";
        }
        catch (Exception e) { _status.Text = "Copy failed: " + e.Message; }
    }

    // ---- decode --------------------------------------------------------------
    internal void DoDecode()
    {
        string input = _decodeBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(input)) { _status.Text = "Type or paste a password first."; return; }

        string? cheat = PasswordCodec.MatchCheat(input);
        if (cheat != null)
        {
            var eff = PasswordCodec.Cheats.First(c => c.Keyword == cheat).Effect;
            SetVerdict(InfoBg, InfoBorder, InfoText, $"✔  Secret keyword: {cheat} — {eff}");
            _decodeInfo.Text = "Cheat keywords bypass the checksum entirely — the game\nrecognises the word before the codec ever runs.";
            _status.Text = "Cheat keyword recognised: " + cheat;
            return;
        }

        try
        {
            var p = PasswordCodec.Parse(input);
            if (p.ChecksumMatches)
            {
                SetVerdict(GoodBg, GoodBorder, GoodText,
                    $"✔  VALID — checksum ${p.StoredChecksum:X3} matches the computed ${p.ComputedChecksum:X3}");
            }
            else
            {
                SetVerdict(BadBg, BadBorder, BadText,
                    $"✘  INVALID — stored checksum ${p.StoredChecksum:X3} but computed ${p.ComputedChecksum:X3} (the game would reject it)");
            }
            _decodeInfo.Text = Program.StateText(p.State);
            _status.Text = p.ChecksumMatches ? "Password decoded (valid)." : "Password decoded — checksum INVALID.";
        }
        catch (Exception e)
        {
            SetVerdict(BadBg, BadBorder, BadText, "✘  Not a valid password: " + e.Message);
            _decodeInfo.Text = "";
            _status.Text = "Decode failed: " + e.Message;
        }
    }

    void SetVerdict(IBrush bg, IBrush border, IBrush fg, string text)
    {
        _decodeVerdict.IsVisible = true;
        _decodeVerdict.Background = bg;
        _decodeVerdict.BorderBrush = border;
        _decodeVerdictText.Foreground = fg;
        _decodeVerdictText.Text = text;
    }

    // ---- small builders ------------------------------------------------------
    static Field F(string name) => FieldTable.All.First(f => f.Name == name);

    static void SetMode(GameState st, int mode)
    {
        st.Set(F("ModeFlag0"), mode & 1);
        st.Set(F("ModeFlag5"), (mode >> 5) & 1);
        st.Set(F("ModeFlag8"), (mode >> 8) & 3);
    }

    static int ParseInt(string? s, string what, int min, int max)
    {
        if (!int.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
            throw new FormatException(what + " must be a whole number");
        if (v < min || v > max)
            throw new FormatException($"{what} must be {min}-{max}");
        return v;
    }

    static ComboBox LevelCombo()
    {
        var cb = new ComboBox { MinWidth = 76 };
        for (int i = 0; i <= GameLimits.MaxPartLevel; i++)
            cb.Items.Add(i == 0 ? "0 (stock)" : $"{i} (LV.{i + 1})");
        // Default to stored 0 = LV.1 stock, exactly the game's own new-game
        // struct ($83:8600 stores $00 in every part byte). Stored 0 DOES drive
        // and steer — it is the all-B password that misbehaves, not stock parts.
        cb.SelectedIndex = 0;
        return cb;
    }

    static ComboBox DifficultyCombo()
    {
        var cb = new ComboBox { MinWidth = 130 };
        cb.Items.Add("Easy");
        cb.Items.Add("Medium");
        cb.Items.Add("Hard");
        cb.SelectedIndex = 0;
        return cb;
    }

    static ComboBox CarCombo()
    {
        var cb = new ComboBox { MinWidth = 130 };
        cb.Items.Add("The Cheetah");
        cb.Items.Add("The Demon");
        cb.Items.Add("The Phantom");
        cb.Items.Add("The Pegasus");
        cb.SelectedIndex = 0;
        return cb;
    }

    static CheckBox EquipCheck(string label) => new()
    {
        Content = label,
        IsChecked = false,
        Margin = new Thickness(0, 0, 14, 0),
        Foreground = Ink,
    };

    static TextBlock Header(string text) => new()
    {
        Text = text, FontSize = 16, FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 0, 0, 6), Foreground = Bright,
    };

    static TextBlock Header2(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 10, 0, 2), Foreground = Muted,
    };

    static Border Card(string title, params Control[] content)
    {
        var inner = new StackPanel { Spacing = 2 };
        inner.Children.Add(new TextBlock
        {
            Text = title, FontWeight = FontWeight.Bold, Foreground = Muted,
            FontSize = 11, Margin = new Thickness(0, 0, 0, 4),
        });
        foreach (var c in content) inner.Children.Add(c);
        return new Border
        {
            Background = CardBg, BorderBrush = CardBorder, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10),
            Margin = new Thickness(0, 4, 0, 6),
            Child = inner,
        };
    }

    StackPanel RaceRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "Race index:", Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        row.Children.Add(_raceBox);
        row.Children.Add(new TextBlock { Text = "raw $7E:0444 progress value", VerticalAlignment = VerticalAlignment.Center, Foreground = Muted, FontSize = 11 });
        return row;
    }

    static StackPanel LabeledRow(string label, Control c, string note, Control _)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = label, Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        row.Children.Add(c);
        if (note.Length > 0)
            row.Children.Add(new TextBlock { Text = note, VerticalAlignment = VerticalAlignment.Center, Foreground = Muted, FontSize = 11 });
        return row;
    }

    static StackPanel PairRow(string l1, Control c1, string l2, Control c2)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = l1, Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        row.Children.Add(c1);
        var gap = new TextBlock { Text = l2, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink, Margin = new Thickness(24, 0, 0, 0) };
        row.Children.Add(gap);
        row.Children.Add(c2);
        return row;
    }

    static StackPanel EquipRow(params CheckBox[] boxes)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var b in boxes) row.Children.Add(b);
        return row;
    }
}
