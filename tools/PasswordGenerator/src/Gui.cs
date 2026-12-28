// Gui.cs — the Avalonia shell for the Top Gear 3000 password generator.
// Same approach as RomPatcherCs's Gui.cs: the whole UI is built in C# (no XAML),
// dark Fluent theme, mono-font output cards. All codec work is pure arithmetic
// (microseconds), so everything stays on the UI thread — no cross-thread hazard.
//
// The form is BIDIRECTIONAL: any control change re-encodes the password live,
// and a checksum-valid password (typed in the password card, pasted into the
// decode box) loads its decoded state back into the controls.
//
//   Tg3kPassword            (no args)  → opens this window
//   Tg3kPassword gui                   → same, explicitly
using System;
using System.Collections.Generic;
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
    // Bundled OFL display font (Assets/RussoOne-Regular.ttf) — angular racing
    // lettering in the spirit of the game's title screen, original artwork.
    static readonly FontFamily Display = new("avares://Tg3kPassword/Assets#Russo One");
    static readonly SolidColorBrush Gold = new(Color.Parse("#e8b341"));

    // ---- stage table (race→system table $04:A240; names $06:CEA7 -> $06:D054+) ----
    // 12 systems; each entry here is the FIRST race of that system (what $7E:0444
    // holds when the championship is at it). Proven in game: race 24 = Miram.
    internal static readonly string[] PlanetNames =
    {
        "Merak", "Zosmar", "Sarin", "Alderam", "Kajam", "Lesath",
        "Miram", "Subrat", "Toygeta", "Vega 5", "Naosphein", "Kraz",
    };
    internal static readonly int[] PlanetRace = { 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 };
    internal const int CustomStage = 13;   // ComboBox index of "Custom race index" (after 12 systems)
    internal const int NewGameStage = 0;
    /// <summary>Default ComboBox selection: Planet 1 (race 0), so the generated
    /// password starts a championship at the first stage.</summary>
    internal const int DefaultStage = 1;

    // ---- controls ------------------------------------------------------------
    readonly ComboBox _stage = new() { MinWidth = 260 };
    readonly ComboBox _players = new() { MinWidth = 120 };
    readonly ComboBox _diff = new() { MinWidth = 120 };
    readonly TextBox _raceBox = new() { MinWidth = 80, PlaceholderText = "0-63" };
    readonly StackPanel _raceRow;
    readonly TextBox _credits = new() { MinWidth = 100, PlaceholderText = "0–8,191,000" };
    readonly TextBox _p2Credits = new() { MinWidth = 100, PlaceholderText = "0–8,191,000" };

    readonly ComboBox _p1Engine = LevelCombo(), _p1Gearbox = LevelCombo(),
                      _p1Tires = LevelCombo(), _p1Armor = LevelCombo(),
                      _p1Boost = LevelCombo();
    readonly ComboBox _p1Paint = PaintCombo();
    readonly ComboBox _p2Engine = LevelCombo(), _p2Gearbox = LevelCombo(),
                      _p2Tires = LevelCombo(), _p2Armor = LevelCombo(),
                      _p2Boost = LevelCombo();
    readonly ComboBox _p2Paint = PaintCombo();
    // Owned special items, in the shop menu's own order ($00:B371): Jump,
    // Attractor, Warp, Infra-red, White out — five bits, five checkboxes.
    // (The ROM field table lists Infra-red's byte $039B twice — a duplicated
    // read of the same bit, which is the "unused" 6th slot the game shows.)
    readonly CheckBox _p1Jump = EquipCheck("Jump"), _p1Attract = EquipCheck("Attractor"),
                      _p1Warp = EquipCheck("Warp"), _p1Infra = EquipCheck("Infra-red"),
                      _p1White = EquipCheck("White out");
    readonly CheckBox _p2Jump = EquipCheck("Jump"), _p2Attract = EquipCheck("Attractor"),
                      _p2Warp = EquipCheck("Warp"), _p2Infra = EquipCheck("Infra-red"),
                      _p2White = EquipCheck("White out");

    // Editable — the password card is the password->controls half of the
    // bidirectional form: a checksum-valid password typed or pasted here
    // loads its state into every generating control (TryLoadFromPassword).
    internal readonly TextBox _pwBox = new() { FontFamily = Mono, FontSize = 16 };
    readonly TextBlock _genInfo = new() { FontFamily = Mono, FontSize = 12, Foreground = Ink, TextWrapping = TextWrapping.Wrap };

    internal readonly TextBox _decodeBox = new() { FontFamily = Mono, FontSize = 14, PlaceholderText = "paste a 19- or 21-character password (or a cheat keyword)" };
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
        Title = "Top Gear 3000 · SA-1 Edition — Password Generator";
        Width = 720; Height = 880;
        MinWidth = 560; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#18181c"));
        Foreground = Ink;

        _decodeVerdict.Child = _decodeVerdictText;
        UpdateP2Enabled();

        _stage.Items.Add("New game (fresh championship)");
        for (int i = 0; i < PlanetNames.Length; i++)
            _stage.Items.Add($"System {i + 1} · {PlanetNames[i]}");
        _stage.Items.Add("Custom race index (0-63)");
        _stage.SelectedIndex = DefaultStage;
        foreach (var n in Program.DifficultyNames) _diff.Items.Add(n);
        _diff.SelectedIndex = 0;
        _stage.SelectionChanged += (_, _) => _raceRow.IsVisible = _stage.SelectedIndex == CustomStage;
        _raceRow = RaceRow();
        _raceRow.IsVisible = false;

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 8 };
        var root = new ScrollViewer { Content = panel };

        // ---------- title-screen-style banner ----------
        panel.Children.Add(BrandBanner());

        // ---------- generate section ----------
        panel.Children.Add(Header("Generate a password"));

        var stageRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        stageRow.Children.Add(new TextBlock { Text = "Stage:", Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        stageRow.Children.Add(_stage);
        panel.Children.Add(stageRow);
        panel.Children.Add(PlayersRow());
        panel.Children.Add(LabeledRow("Difficulty:", _diff, "Easy / Medium / Hard ($7E:03DC bits 8-9)", _diff));
        panel.Children.Add(_raceRow);

        panel.Children.Add(LabeledRow("Money:", _credits, "(real dollars, 0–8,191,000 — shown 1:1 in game)", _credits));

        panel.Children.Add(Header2("Player 1"));
        panel.Children.Add(PairRow("Engine:", _p1Engine, "Gearbox:", _p1Gearbox));
        panel.Children.Add(PairRow("Tires:", _p1Tires, "Armor:", _p1Armor));
        panel.Children.Add(PairRow("Boost:", _p1Boost, "Paint:", _p1Paint));
        panel.Children.Add(EquipRow(_p1Jump, _p1Attract, _p1Warp, _p1Infra, _p1White));

        panel.Children.Add(Header2("Player 2 (enabled by Players: 2)"));
        var p2MoneyRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        p2MoneyRow.Children.Add(new TextBlock { Text = "Money:", Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        p2MoneyRow.Children.Add(_p2Credits);
        p2MoneyRow.Children.Add(new TextBlock { Text = "(P2 real dollars)", VerticalAlignment = VerticalAlignment.Center, Foreground = InfoText });
        panel.Children.Add(p2MoneyRow);
        panel.Children.Add(PairRow("Engine:", _p2Engine, "Gearbox:", _p2Gearbox));
        panel.Children.Add(PairRow("Tires:", _p2Tires, "Armor:", _p2Armor));
        panel.Children.Add(PairRow("Boost:", _p2Boost, "Paint:", _p2Paint));
        panel.Children.Add(EquipRow(_p2Jump, _p2Attract, _p2Warp, _p2Infra, _p2White));
        panel.Children.Add(new TextBlock
        {
            Text = "* Stored levels 6–7 (LV.7–LV.8) are only supported by the SA-1 edition (build with TG_SA1_PARTTABLE=1); the stock game reads past its 6-entry part tables.",
            Foreground = InfoText,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });

        // (the old stray "Special equipment (owned items)" header — which sat
        // here with no content below it — removed; each player's checkboxes
        // live under their own section)

        // No "Generate password" button: every control change re-encodes the
        // password live (HookBidirectionalSync -> Regenerate), so a manual
        // generate click would be redundant. Only Copy remains.
        var genRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var copyButton = new Button { Content = "Copy" };
        copyButton.Click += (_, _) => DoCopy();
        genRow.Children.Add(copyButton);
        panel.Children.Add(genRow);

        panel.Children.Add(Card("Password — editable; a checksum-valid password loads into the form", _pwBox));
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
        panel.Children.Add(new TextBlock
        {
            Text = "Decoding is live: a checksum-valid password is loaded straight into the form's controls.",
            Foreground = InfoText, FontSize = 11, TextWrapping = TextWrapping.Wrap,
        });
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

        // Bidirectional live sync: control changes rewrite the password, and a
        // checksum-valid password rewrites the controls. Must come after every
        // control's initial selection so construction does not churn events.
        HookBidirectionalSync();
    }

    // ---- generate (controls -> password) -------------------------------------
    internal void DoGenerate() => Regenerate();

    /// <summary>Build the GameState the controls currently encode.</summary>
    GameState StateFromControls()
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
                SetMode(st, _diff.SelectedIndex << 8);
                break;
            }
            default:
            {
                int p = stage;   // 1..12 systems
                st.Set(F("Race"), PlanetRace[p - 1]);
                SetMode(st, _diff.SelectedIndex << 8);
                break;
            }
        }

        // Players (after the stage switch so it always wins): published
        // barcodes — 1P full $000, 1P Split $001 (bit 0 set, bit 5 clear),
        // 2P $021 (bits 0+5). Difficulty rides in the same word at bits 8-9.
        SetMode(st, (_players.SelectedIndex switch { 1 => 0x01, 2 => 0x21, _ => 0x00 }) | (_diff.SelectedIndex << 8));

        int credits = string.IsNullOrWhiteSpace(_credits.Text) ? 0 : ParseInt(_credits.Text, "money", 0, GameLimits.MaxCredits * 1000);
        st.Set(F("P1Credits"), GameLimits.MoneyToCredits(credits));
        int p2Credits = string.IsNullOrWhiteSpace(_p2Credits.Text) ? 0 : ParseInt(_p2Credits.Text, "P2 money", 0, GameLimits.MaxCredits * 1000);
        st.Set(F("P2Credits"), GameLimits.MoneyToCredits(p2Credits));

        st.SetInput(F("P1Engine"), _p1Engine.SelectedIndex);
        st.SetInput(F("P1Gearbox"), _p1Gearbox.SelectedIndex);
        st.SetInput(F("P1Tires"), _p1Tires.SelectedIndex);
        st.SetInput(F("P1Armor"), _p1Armor.SelectedIndex);
        st.SetInput(F("P1Boost"), _p1Boost.SelectedIndex);
        st.SetInput(F("P1Paint"), _p1Paint.SelectedIndex);

        st.SetInput(F("P2Engine"), _p2Engine.SelectedIndex);
        st.SetInput(F("P2Gearbox"), _p2Gearbox.SelectedIndex);
        st.SetInput(F("P2Tires"), _p2Tires.SelectedIndex);
        st.SetInput(F("P2Armor"), _p2Armor.SelectedIndex);
        st.SetInput(F("P2Boost"), _p2Boost.SelectedIndex);
        st.SetInput(F("P2Paint"), _p2Paint.SelectedIndex);

        // Owned-item bits, shop-menu order ($00:B371): Jump | Attractor |
        // Warp | Infra-red | White out. RAM bytes: Jump=$0398, Attractor=
        // $0399, Warp=$039A, Infra-red=$039C, White out=$039B (status
        // drawer dispatch $00:9EEA; the ROM field table's duplicate $039B
        // stream slot is shadowed by the White out one).
        int p1Mask = (_p1Jump.IsChecked == true ? 1 : 0)
                   | (_p1Attract.IsChecked == true ? 2 : 0)
                   | (_p1Warp.IsChecked == true ? 4 : 0)
                   | (_p1Infra.IsChecked == true ? 8 : 0)
                   | (_p1White.IsChecked == true ? 16 : 0);
        int p2Mask = (_p2Jump.IsChecked == true ? 1 : 0)
                   | (_p2Attract.IsChecked == true ? 2 : 0)
                   | (_p2Warp.IsChecked == true ? 4 : 0)
                   | (_p2Infra.IsChecked == true ? 8 : 0)
                   | (_p2White.IsChecked == true ? 16 : 0);
        Program.ApplyOwned(st, Program.P1Owned, p1Mask);
        Program.ApplyOwned(st, Program.P2Owned, p2Mask);
        return st;
    }

    /// <summary>Controls -> password, live. Runs on every control change and
    /// once at startup (there is no Generate button — DoGenerate() is kept
    /// only as the headless test's entry point).</summary>
    void Regenerate()
    {
        try
        {
            var st = StateFromControls();
            bool saved = _syncing;
            _syncing = true;
            try
            {
                _pwBox.Text = PasswordCodec.GenerateMinimal(st);   // the game's own 19-char barcode form
                _genInfo.Text = "Full 21-char form: " + PasswordCodec.Generate(st) + "\n" + Program.StateText(st);
            }
            finally { _syncing = saved; }
            _status.Text = "Password updated from the controls (live sync).";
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

    // ---- decode (password -> controls) ---------------------------------------
    internal void DoDecode() => Decode(_decodeBox.Text ?? "", loud: true);

    void DecodeLive()
    {
        string input = _decodeBox.Text ?? "";
        if (!string.IsNullOrWhiteSpace(input)) Decode(input, loud: false);
    }

    /// <summary>Decode the given text. A checksum-valid password is loaded
    /// straight into the form's controls — the "load a password" direction.</summary>
    void Decode(string input, bool loud)
    {
        string? cheat = PasswordCodec.MatchCheat(input);
        if (cheat != null)
        {
            var eff = PasswordCodec.Cheats.First(c => c.Keyword == cheat).Effect;
            SetVerdict(InfoBg, InfoBorder, InfoText, $"✔  Secret keyword: {cheat} — {eff}");
            _decodeInfo.Text = "Cheat keywords bypass the checksum entirely — the game\nrecognises the word before the codec ever runs.";
            _status.Text = "Cheat keyword recognised: " + cheat;
            return;
        }

        string compact = new string(input.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (compact.Length < PasswordCodec.MinimalLength)
        {
            _decodeVerdict.IsVisible = false;
            _decodeInfo.Text = "";
            _status.Text = $"Password so far: {compact.Length}/{PasswordCodec.MinimalLength} characters.";
            return;
        }

        try
        {
            var p = PasswordCodec.Parse(input);
            if (p.ChecksumMatches)
            {
                SetVerdict(GoodBg, GoodBorder, GoodText,
                    $"✔  VALID — checksum ${p.StoredChecksum:X3} matches the computed ${p.ComputedChecksum:X3} — form controls updated to match");
                _decodeInfo.Text = Program.StateText(p.State);
                string? warn = LoadStateIntoControls(p.State);
                _status.Text = "Valid password decoded — the form controls now match it." + (warn != null ? " " + warn : "");
            }
            else
            {
                SetVerdict(BadBg, BadBorder, BadText,
                    $"✘  INVALID — stored checksum ${p.StoredChecksum:X3} but computed ${p.ComputedChecksum:X3} (the game would reject it; form left unchanged)");
                _decodeInfo.Text = Program.StateText(p.State);
                _status.Text = "Password decoded — checksum INVALID; the form was not changed.";
            }
        }
        catch (Exception e)
        {
            SetVerdict(BadBg, BadBorder, BadText, "✘  Not a valid password: " + e.Message);
            _decodeInfo.Text = "";
            _status.Text = (loud ? "Decode failed: " : "Decode: ") + e.Message;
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

    // ---- bidirectional sync ----------------------------------------------------
    // Guard flag: while the form programs itself (loading a decoded password,
    // rewriting the password card) the change handlers below must not fire,
    // or loading a password would immediately re-encode and fight itself.
    bool _syncing;

    /// <summary>Wire both directions: any control change re-encodes the
    /// password; a checksum-valid password (edited in the password card or
    /// pasted into the decode box) rewrites the controls.</summary>
    void HookBidirectionalSync()
    {
        _stage.SelectionChanged += OnControlChanged;
        _players.SelectionChanged += OnControlChanged;
        _diff.SelectionChanged += OnControlChanged;
        foreach (var cb in new[] { _p1Engine, _p1Gearbox, _p1Tires, _p1Armor, _p1Boost, _p1Paint,
                                   _p2Engine, _p2Gearbox, _p2Tires, _p2Armor, _p2Boost, _p2Paint })
            cb.SelectionChanged += OnControlChanged;
        foreach (var cb in new[] { _p1Jump, _p1Attract, _p1Warp, _p1Infra, _p1White,
                                   _p2Jump, _p2Attract, _p2Warp, _p2Infra, _p2White })
            cb.PropertyChanged += (_, e) => { if (e.Property == CheckBox.IsCheckedProperty) OnControlChanged(cb, e); };
        _credits.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) OnControlChanged(_credits, e); };
        _p2Credits.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) OnControlChanged(_p2Credits, e); };
        _raceBox.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) OnControlChanged(_raceBox, e); };

        // password -> controls (the other direction). Watch the Text property
        // itself rather than the TextChanged event: Avalonia 12 raises
        // TextChanged from the text presenter, so an assignment to .Text (test,
        // paste helper) never raises it, while the property change always does.
        _pwBox.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && !_syncing) TryLoadFromPassword(); };
        _decodeBox.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && !_syncing) DecodeLive(); };

        // The password starts live: the default state's barcode, not a dash.
        Regenerate();
    }

    void OnControlChanged(object? sender, EventArgs e)
    {
        if (!_syncing) Regenerate();
    }

    /// <summary>The password card was edited: if it parses with a matching
    /// checksum, load its state into the controls; otherwise report it and
    /// leave the controls untouched.</summary>
    void TryLoadFromPassword()
    {
        string raw = _pwBox.Text ?? "";
        string compact = new string(raw.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (compact.Length == 0 || compact == "—") return;
        if (compact.Length < PasswordCodec.MinimalLength)
        {
            _status.Text = $"Editing password: {compact.Length}/{PasswordCodec.MinimalLength} characters (the checksum runs once it is complete).";
            return;
        }
        try
        {
            var p = PasswordCodec.Parse(raw);
            if (!p.ChecksumMatches)
            {
                _status.Text = $"Edited password rejected — checksum stored ${p.StoredChecksum:X3} vs computed ${p.ComputedChecksum:X3}; controls unchanged.";
                return;
            }
            string? warn = LoadStateIntoControls(p.State);
            _status.Text = "Password loaded — the form controls now match it." + (warn != null ? " " + warn : "");
        }
        catch (Exception e)
        {
            _status.Text = "Edited password: " + e.Message;
        }
    }

    /// <summary>Push a decoded state into every generating control — the
    /// "load a password" direction: stage, players, difficulty, race index,
    /// credits, part levels, paint, owned items — then regenerate so both
    /// sides agree. Returns null, or a warnings line for values the form
    /// cannot represent (difficulty 3, stored paint 7, mode bit 5 without
    /// bit 0) — those are clamped so the regenerated password stays game-legal.</summary>
    string? LoadStateIntoControls(GameState st)
    {
        var warnings = new List<string>();
        _syncing = true;
        try
        {
            // Stage: fresh game (every field zero) > named system whose first
            // race matches $7E:0444 (PlanetRace) > custom race index.
            int race = st.Get(F("Race"));
            int stageIdx = CustomStage;
            if (FieldTable.All.All(f => st.Get(f) == 0)) stageIdx = NewGameStage;
            else
            {
                for (int p = 1; p <= PlanetNames.Length; p++)
                    if (PlanetRace[p - 1] == race) { stageIdx = p; break; }
            }
            _stage.SelectedIndex = stageIdx;
            _raceRow.IsVisible = stageIdx == CustomStage;
            if (stageIdx == CustomStage)
                _raceBox.Text = race.ToString(CultureInfo.InvariantCulture);

            // Published barcodes: bits 0+5 = 2P (combo index 2), bit 0 alone =
            // 1P Split (index 1), both clear = 1P full (index 0).
            int players = Program.PlayersOf(st);
            _players.SelectedIndex = players switch { 2 => 2, 3 => 1, _ => 0 };
            if (st.Get(F("ModeFlag5")) != 0 && st.Get(F("ModeFlag0")) == 0)
                warnings.Add("mode bit 5 set without bit 0 is not representable — the form shows 1 player");

            int diff = st.Get(F("Difficulty"));
            if (diff <= GameLimits.MaxDifficulty) _diff.SelectedIndex = diff;
            else { _diff.SelectedIndex = 0; warnings.Add($"difficulty {diff} is outside Easy/Medium/Hard — the form shows Easy"); }

            _credits.Text = GameLimits.CreditsToMoney(st.Get(F("P1Credits"))).ToString(CultureInfo.InvariantCulture);
            _p2Credits.Text = GameLimits.CreditsToMoney(st.Get(F("P2Credits"))).ToString(CultureInfo.InvariantCulture);

            _p1Engine.SelectedIndex = st.Get(F("P1Engine"));
            _p1Gearbox.SelectedIndex = st.Get(F("P1Gearbox"));
            _p1Tires.SelectedIndex = st.Get(F("P1Tires"));
            _p1Armor.SelectedIndex = st.Get(F("P1Armor"));
            _p1Boost.SelectedIndex = st.Get(F("P1Boost"));
            _p2Engine.SelectedIndex = st.Get(F("P2Engine"));
            _p2Gearbox.SelectedIndex = st.Get(F("P2Gearbox"));
            _p2Tires.SelectedIndex = st.Get(F("P2Tires"));
            _p2Armor.SelectedIndex = st.Get(F("P2Armor"));
            _p2Boost.SelectedIndex = st.Get(F("P2Boost"));

            int p1Paint = st.Get(F("P1Paint"));
            if (p1Paint <= GameLimits.MaxPaint) _p1Paint.SelectedIndex = p1Paint;
            else { _p1Paint.SelectedIndex = GameLimits.MaxPaint; warnings.Add($"P1 paint {p1Paint + 1} is outside 1-7 — the form shows 7"); }
            int p2Paint = st.Get(F("P2Paint"));
            if (p2Paint <= GameLimits.MaxPaint) _p2Paint.SelectedIndex = p2Paint;
            else { _p2Paint.SelectedIndex = GameLimits.MaxPaint; warnings.Add($"P2 paint {p2Paint + 1} is outside 1-7 — the form shows 7"); }

            _p1Jump.IsChecked = st.Get(F("P1Jump")) != 0;
            _p1Attract.IsChecked = st.Get(F("P1Attract")) != 0;
            _p1Warp.IsChecked = st.Get(F("P1Warp")) != 0;
            _p1Infra.IsChecked = st.Get(F("P1Infra")) != 0;
            _p1White.IsChecked = st.Get(F("P1White")) != 0;
            _p2Jump.IsChecked = st.Get(F("P2Jump")) != 0;
            _p2Attract.IsChecked = st.Get(F("P2Attract")) != 0;
            _p2Warp.IsChecked = st.Get(F("P2Warp")) != 0;
            _p2Infra.IsChecked = st.Get(F("P2Infra")) != 0;
            _p2White.IsChecked = st.Get(F("P2White")) != 0;
        }
        finally { _syncing = false; }

        UpdateP2Enabled();
        Regenerate();
        return warnings.Count == 0 ? null : "Warnings: " + string.Join("; ", warnings) + ".";
    }

    // ---- small builders ------------------------------------------------------
    static Field F(string name) => FieldTable.All.First(f => f.Name == name);

    static void SetMode(GameState st, int mode)
    {
        st.Set(F("ModeFlag0"), mode & 1);
        st.Set(F("ModeFlag5"), (mode >> 5) & 1);
        st.Set(F("Difficulty"), (mode >> 8) & 3);
    }

 /// <summary>The 1P/2P/1P-Split switch, encoded exactly like the game's
 /// own published barcodes: 2P = mode $021 ($03DC bits 0+5, per 0G1Y VSNH
 /// WYMS FNGX 9BL), 1P Split = $001 (bit 0 set, bit 5 clear), 1P full =
 /// $000. Proof: the Kraz-easy triple 356 / 546 / 90M differs only in
 /// those bits. bank02 $A2A0 masks $30 of $03DC at race start to decide
 /// whether P2's part block is initialised — P2 controls enable for 2P
 /// only.</summary>
    StackPanel PlayersRow()
    {
        _players.Items.Add("1 player");
 _players.Items.Add("1P Split (split screen)");
        _players.Items.Add("2 players (split screen)");
        _players.SelectedIndex = 0;
        _players.SelectionChanged += (_, _) => UpdateP2Enabled();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "Players:", Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink });
        row.Children.Add(_players);
        row.Children.Add(new TextBlock
        {
 Text = "2P = bits 0+5 ($021), 1P Split = bit 0 ($001)",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = InfoText
        });
        return row;
    }

    void UpdateP2Enabled()
    {
 bool two = _players.SelectedIndex == 2;
        foreach (var c in new Control[] { _p2Engine, _p2Gearbox, _p2Tires, _p2Armor, _p2Boost, _p2Paint,
                                          _p2Jump, _p2Attract, _p2Warp, _p2Infra, _p2White, _p2Credits })
            c.IsEnabled = two;
    }

    static int ParseInt(string? s, string what, int min, int max)
    {
        // AllowThousands so money pasted with separators ("2,000,000") parses too.
        if (!int.TryParse((s ?? "").Trim(), NumberStyles.Integer | NumberStyles.AllowThousands,
                          CultureInfo.InvariantCulture, out int v))
            throw new FormatException(what + " must be a whole number");
        if (v < min || v > max)
            throw new FormatException($"{what} must be {min}-{max}");
        return v;
    }

    static ComboBox LevelCombo()
    {
        var cb = new ComboBox { MinWidth = 112 };
        for (int i = 0; i <= GameLimits.MaxPartLevel; i++)
            cb.Items.Add(i == 0 ? "0 (stock)"
                : i >= 6 ? $"{i} (LV.{i + 1}) * SA-1 only"
                : $"{i} (LV.{i + 1})");
        // Default to stored 0 = LV.1 stock, exactly the game's own new-game
        // struct ($83:8600 stores $00 in every part byte). Stored 0 DOES drive
        // and steer — it is the all-B password that misbehaves, not stock parts.
        cb.SelectedIndex = 0;
        return cb;
    }

    static ComboBox PaintCombo()
    {
        var cb = new ComboBox { MinWidth = 130 };
        for (int i = 1; i <= GameLimits.MaxPaint + 1; i++) cb.Items.Add($"{i}");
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
        Text = text, FontSize = 17, FontFamily = Display, FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 0, 0, 6), Foreground = Gold,
    };

    static TextBlock Header2(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = Display, FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 10, 0, 2), Foreground = InfoText,
    };

    /// <summary>Title-screen-style banner: checkered-flag stripes around the
    /// game title and edition line, set in the bundled Russo One display font.
    /// Uses only our own shapes/text — no game artwork or logo is copied.</summary>
    static Control BrandBanner()
    {
        var title = new TextBlock
        {
            Text = "TOP GEAR 3000",
            FontFamily = Display,
            FontSize = 30,
            Foreground = Gold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var sub = new TextBlock
        {
            Text = "SA-1 EDITION  ·  PASSWORD GENERATOR",
            FontFamily = Display,
            FontSize = 12,
            Foreground = InfoText,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 10),
        };
        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(new CheckerStripe { Height = 12 });
        stack.Children.Add(title);
        stack.Children.Add(sub);
        stack.Children.Add(new CheckerStripe { Height = 12 });
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#121216")),
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack,
        };
    }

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

/// <summary>Two-row checkered-flag stripe drawn with plain rectangles.</summary>
public class CheckerStripe : Control
{
    public override void Render(DrawingContext ctx)
    {
        const double sq = 12;
        var dark = new SolidColorBrush(Color.Parse("#121216"));
        var light = new SolidColorBrush(Color.Parse("#e8e8ec"));
        ctx.FillRectangle(dark, new Rect(Bounds.Size));
        int rows = (int)Math.Ceiling(Bounds.Height / sq);
        int cols = (int)Math.Ceiling(Bounds.Width / sq);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (((r + c) & 1) == 0)
                    ctx.FillRectangle(light, new Rect(c * sq, r * sq, sq, sq));
    }
}
