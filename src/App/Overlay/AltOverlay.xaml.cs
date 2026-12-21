using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Overlay;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The Alt overlay's panel (design 12): beside the item under the pointer while Alt is held over the game - "Item level N" and the base, "n of m lines at
/// their best", the Alt key cap; Prefixes and Suffixes, each line with its roll bars, its text, its tier chip, its tier's range and "✓ best" or "T1
/// possible"; the legend. A line TierCheck could not judge shows its reason in muted text instead of the bars.
/// The window is topmost, borderless and transparent, with no taskbar or Alt+Tab entry (WS_EX_TOOLWINDOW), never takes focus (WS_EX_NOACTIVATE,
/// ShowActivated false) and lets every click through to the game (WS_EX_TRANSPARENT | WS_EX_LAYERED): design 12 "clicks pass through it to the game".
/// AltOverlayMode fills it (ShowItem), places it (ShowBeside) and hides it when Alt is let go.
/// THREADS: a window - every member on its own thread.
/// </summary>
public partial class AltOverlay : Window
{
    // The design's sizes at 1080p; the pad round the pane for its shadow (AltOverlay.xaml's Pad margin).
    const double DesignHeight = 1080, PadLeft = 40, PadTop = 22, PadRight = 40, PadBottom = 58;
    /// <summary>
    /// CLAUDE-CHOICE(pointer-gap): the pane's near edge 24 design pixels from the pointer, to its right (or its left when flipped) | IMPLIES: the pointer
    /// and the item's corner under it stay uncovered; at 4K the gap is 48 pixels.
    /// </summary>
    const double PointerGap = 24;
    /// <summary>
    /// CLAUDE-CHOICE(pointer-rise): the pane's top 24 design pixels above the pointer, then kept inside the game | IMPLIES: the head row sits at about the
    /// pointer's height and the lines run down from it; the game's own item text is not read, so the pane is beside the pointer, not lined up with that text.
    /// </summary>
    const double PointerRise = 24;
    /// <summary>
    /// CLAUDE-CHOICE(pane-width-grows): the pane is the design's 420 wide, wider (up to 640) when a line's text would not fit beside the tier, the range and
    /// "best" | IMPLIES: a long line ("Adds 11 to 19 Physical Damage to Attacks") is shown whole, never cut; most items show at the design's 420.
    /// </summary>
    const double PaneWidth = 420, PaneMaxWidth = 640;
    // The fixed columns of a line (bars 18, chip ~32, best 70, each with its 8 gap) and the pane's and the bubble's padding and rings.
    const double RowFixed = 18 + 8 + 32 + 8 + 8 + 70 + 8, PaneInside = 12 * 2 + 2 + 10 * 2 + 2, RangeWidth = 58;

    IntPtr _hwnd;
    double _scale = 1;

    public AltOverlay()
    {
        InitializeComponent();
        UseSharedLook();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(_hwnd, GwlExStyle, GetWindowLong(_hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate | WsExTransparent | WsExLayered);
        };
        new WindowInteropHelper(this).EnsureHandle();
        DrawLegend();
    }

    /// <summary>Where the pane sat when it was last placed (this window's units) - for the check's pictures and lines.</summary>
    internal Rect PaneAt { get; private set; }
    internal double PanelScale => _scale;
    /// <summary>How many lines the panel drew: (with bars, with a reason in their place) - for the check.</summary>
    internal (int Bars, int Reasons) Drawn { get; private set; }

    // ---------- what it shows ----------

    /// <summary>
    /// Fills the panel with one item's verdicts (TierCheck.Check).
    /// CLAUDE-CHOICE(base-kind): the head's second word is the item's base type ("Ancestral Tiara"), the item class when it has none | IMPLIES: design
    /// 12's "int helmet" reads as the base's own name; nothing new is looked up.
    /// CLAUDE-CHOICE(at-best-count): "n of m lines at their best" counts modifiers (a hybrid's two lines are one): m = every prefix and suffix shown,
    /// judged or not; n = the judged ones whose tier is the best this item level allows | IMPLIES: a line whose tier is unknown counts against the item.
    /// </summary>
    public void ShowItem(TierCheckResult r, string rarity)
    {
        ItemLevelText.Text = r.ItemLevel > 0 ? $"Item level {r.ItemLevel}" : "Item level unknown";
        BaseText.Text = r.BaseType.Length > 0 ? r.BaseType : r.ItemClass;
        var affixes = r.Mods.Where(m => m.Status != TierStatus.NotJudged).ToList();
        var atBest = affixes.Count(IsBest);
        AtBestText.Text = affixes.Count == 0 ? "no prefixes or suffixes" : $"{atBest} of {affixes.Count} line{(affixes.Count == 1 ? "" : "s")} at their best";
        NoteText.Text = r.Note;
        NoteText.Visibility = r.Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var prefixes = affixes.Where(m => m.Generation == "prefix").ToList();
        var suffixes = affixes.Where(m => m.Generation == "suffix").ToList();
        var other = r.Mods.Where(m => !prefixes.Contains(m) && !suffixes.Contains(m)).ToList();
        Frame.Width = WidthFor(r.Mods);
        Body.Children.Clear();
        int bars = 0, reasons = 0;
        var slots = Slots(rarity, r.ItemClass);
        void Section(string title, List<TierCheckMod> mods, bool affixes)
        {
            if (mods.Count == 0 && !affixes) return;
            Body.Children.Add(Label(affixes && slots is { } n ? $"{title} {mods.Count} of {n}" : $"{title} {mods.Count}"));
            foreach (var m in mods)
            {
                Body.Children.Add(Row(m));
                if (m.Status == TierStatus.Judged) bars++;
                else reasons++;
            }
        }
        // CLAUDE-CHOICE(empty-sections): Prefixes and Suffixes always show, "0 of 3" when the item has none of a side | IMPLIES: an open side reads at a
        // glance; a normal item (no modifiers) shows both at 0.
        Section("Prefixes", prefixes, true);
        Section("Suffixes", suffixes, true);
        // CLAUDE-CHOICE(other-lines-shown): the lines TierCheck lists but does not judge (implicits, runes, enchants, corruptions) and the modifiers whose
        // side is unknown show last, under "Other lines", each with its reason in muted text | IMPLIES: a few more rows on most items (an implicit, a rune);
        // dropping the section would leave the panel to design 12's two sections.
        Section("Other lines", other, false);
        Drawn = (bars, reasons);
    }

    /// <summary>
    /// Scales the panel to the game and puts it beside the pointer, then shows it (never activated).
    /// CLAUDE-CHOICE(overlay-scale-game-height): design 12's 1080p sizes are scaled by the game's height / 1080 - STYLE 12's "scale 1.33 at 1440p, 2 at
    /// 4K (the game's UI scale)"; the game's rectangle is in this window's units (GameWindow.ToDips), so Windows' own display scale is already out of it |
    /// IMPLIES: the panel is the same share of the game at 1080p, 1440p and 4K, at any Windows scale.
    /// </summary>
    /// <param name="game">The game's drawing area, in this window's units.</param>
    /// <param name="pointer">The pointer, in this window's units.</param>
    public void ShowBeside(Rect game, Point pointer)
    {
        // T166 (his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays fade in and out"): the panel's face (Root) fades in when it appears - from
        // hidden, or called back while it fades out - made visible before it is measured below. A panel already up is not faded again.
        // CLAUDE-CHOICE(alt-overlay-fade): the Alt panel fades in (MotionPopInMs, 160 ms, after its first frame) and out when Alt is let go (MotionPopOutMs,
        // 120 ms), at once in Performance mode; it is placed once, beside the pointer, and never follows it | IMPLIES: the lines are there from its first
        // frame, faint for about a sixth of a second; after Alt it lingers 120 ms, taking no clicks (it never takes any).
        if (!IsVisible || _fadingOut || Root.Visibility != Visibility.Visible)
        {
            _fadingOut = false;
            Motion.Appear(Root);
        }
        _scale = Math.Max(0.5, game.Height / DesignHeight);
        Scale.ScaleX = Scale.ScaleY = _scale;
        Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var full = Root.DesiredSize;
        var pane = new Size(Math.Max(1, full.Width - (PadLeft + PadRight) * _scale), Math.Max(1, full.Height - (PadTop + PadBottom) * _scale));
        var at = Place(pointer, pane, game, _scale);
        PaneAt = new Rect(at, pane);
        Left = at.X - PadLeft * _scale;
        Top = at.Y - PadTop * _scale;
        if (!IsVisible) Show();
    }

    /// <summary>A fade-out of the face is under way (HideFaded); ShowBeside meanwhile calls it back, and then the window stays.</summary>
    bool _fadingOut;

    /// <summary>
    /// Alt let go (AltOverlayMode): the face fades out (Motion.Hide, MotionPopOutMs; at once in Performance mode or when it is not on screen) and the window
    /// is hidden when the fade ends. ShowBeside during the fade brings the face back and the window is not hidden.
    /// </summary>
    public void HideFaded()
    {
        if (_fadingOut || !IsVisible) return;
        _fadingOut = true;
        Motion.Hide(Root, () =>
        {
            _fadingOut = false;
            if (IsVisible) Hide(); // not when it was closed during the fade (switched off): a closed window cannot be hidden
        });
    }

    /// <summary>
    /// The pane's top-left beside the pointer: to its right; flipped to its left when the right side has no room in the game; then kept inside the game
    /// (left and top first when the pane is bigger than the game).
    /// </summary>
    public static Point Place(Point pointer, Size pane, Rect game, double scale)
    {
        var gap = PointerGap * scale;
        var x = pointer.X + gap;
        if (x + pane.Width > game.Right) x = pointer.X - gap - pane.Width;
        x = Math.Max(game.Left, Math.Min(x, game.Right - pane.Width));
        var y = pointer.Y - PointerRise * scale;
        y = Math.Max(game.Top, Math.Min(y, game.Bottom - pane.Height));
        return new Point(x, y);
    }

    static bool IsBest(TierCheckMod m) => m.Status == TierStatus.Judged && m.Tier is int t && m.BestTier is int b && t <= b;

    /// <summary>
    /// How many prefixes (and suffixes) the item can have, for "Prefixes 1 of 3"; null when the rarity has no fixed number (the label then has no "of").
    /// CLAUDE-CHOICE(affix-slots): a rare 3 of each (a rare jewel 2), a magic item 1 of each | IMPLIES: a unique, normal or other item's sections read
    /// "Prefixes 2" without a limit.
    /// </summary>
    static int? Slots(string rarity, string itemClass) => rarity switch
    {
        "Rare" => itemClass.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ? 2 : 3,
        "Magic" => 1,
        _ => null,
    };

    /// <summary>The pane's width: the design's 420, or wider for the longest line's text (CLAUDE-CHOICE(pane-width-grows)).</summary>
    double WidthFor(IReadOnlyList<TierCheckMod> mods)
    {
        var face = new Typeface(TryFindResource("AppFont") as FontFamily ?? new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Measure(string s, double size) =>
            new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, Brushes.White, dip).WidthIncludingTrailingWhitespace;
        var text = mods.SelectMany(m => m.Lines).Select(l => Measure(l.Text, 13)).DefaultIfEmpty(0).Max();
        var range = Math.Max(RangeWidth, mods.SelectMany(m => m.Lines).Select(l => Measure(l.TierRange, 11)).DefaultIfEmpty(0).Max());
        return Math.Clamp(Math.Ceiling(PaneInside + RowFixed + range + text + 2), PaneWidth, PaneMaxWidth);
    }

    // ---------- drawing ----------

    /// <summary>"PREFIXES 1 OF 3": 10, OnSurfaceFaint (design 12's letter-spacing is left out: WPF's TextBlock has none).</summary>
    TextBlock Label(string text)
    {
        var t = Text(text.ToUpperInvariant(), 10, "OnSurfaceFaint");
        t.Margin = new Thickness(2, 8, 2, 0);
        return t;
    }

    /// <summary>
    /// One modifier in its bubble: the roll bars, its line(s), the tier chip, the tier's range per line, "✓ best" or "T1 possible"; under it, in muted
    /// text, the reason when TierCheck gave one. A modifier TierCheck could not judge has its reason in the bars' place (no bars, no verdict).
    /// </summary>
    Border Row(TierCheckMod m)
    {
        var judged = m.Status == TierStatus.Judged;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Chip" });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Range", MinWidth = RangeWidth });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        IReadOnlyList<TierCheckLine> lines = m.Lines.Count > 0 ? m.Lines : [new TierCheckLine(m.Name.Length > 0 ? m.Name : "(a line with no text)", "-")];
        for (var i = 0; i < lines.Count; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (judged) Put(grid, RollIcon(m.Roll), 0, 0, lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = Text(lines[i].Text, 13, "Mod");
            line.Margin = new Thickness(8, 0, 0, 0);
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            Put(grid, line, i, 1);
            if (lines[i].TierRange is { Length: > 0 } range && range != "-")
            {
                var r = Text(range, 11, "OnSurfaceMuted");
                r.Margin = new Thickness(8, 0, 0, 0);
                r.TextAlignment = TextAlignment.Right;
                r.HorizontalAlignment = HorizontalAlignment.Right;
                Put(grid, r, i, 3);
            }
        }
        if (m.Tier is int tier && m.Status != TierStatus.NotJudged) Put(grid, Chip($"T{tier}", IsBest(m)), 0, 2, lines.Count);
        if (judged && m.BestTier is int best)
        {
            var verdict = IsBest(m) ? Text("✓ best", 11, "VerdictBetter", FontWeights.SemiBold) : Text($"T{best} possible", 11, "VerdictEven", FontWeights.Medium);
            verdict.HorizontalAlignment = HorizontalAlignment.Right;
            Put(grid, verdict, 0, 4, lines.Count);
        }
        if (m.Reason.Length > 0)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var why = Text(m.Reason, 11, "OnSurfaceMuted");
            why.TextWrapping = TextWrapping.Wrap;
            why.Margin = new Thickness(8, 2, 0, 0);
            Put(grid, why, lines.Count, 1);
            Grid.SetColumnSpan(why, 4);
        }
        var bubble = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 6, 0, 0), Child = grid };
        bubble.SetResourceReference(Border.BackgroundProperty, "BubbleFill");
        bubble.SetResourceReference(Border.BorderBrushProperty, "BubbleRing");
        return bubble;
    }

    static void Put(Grid grid, UIElement e, int row, int column, int rowSpan = 1)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, column);
        if (rowSpan > 1) Grid.SetRowSpan(e, rowSpan);
        grid.Children.Add(e);
    }

    /// <summary>The tier pill: 20 high, 11 SemiBold; white with dark text when it is the best this item level allows, else white 10%.</summary>
    FrameworkElement Chip(string text, bool best)
    {
        var label = Text(text, 11, best ? "OnPrimary" : "OnSurface", FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        var chip = new Border
        {
            Height = 20, Padding = new Thickness(7, 0, 7, 0), CornerRadius = new CornerRadius(10), Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = label,
        };
        if (best) chip.SetResourceReference(Border.BackgroundProperty, "Primary");
        else chip.Background = WhiteTen;
        return chip;
    }

    static readonly SolidColorBrush WhiteTen = Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    static readonly SolidColorBrush WhiteSixteen = Frozen(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));

    /// <summary>
    /// The roll icon (design 12): three bars 4 wide, 8 / 12 / 16 high, 2 apart, radius 1 - one filled for a low roll (VerdictWorse), two for mid
    /// (VerdictEven), three for high (VerdictBetter); the rest white 16%. A roll TierCheck could not place (None) shows the three bars empty.
    /// </summary>
    static FrameworkElement RollIcon(RollPlace roll)
    {
        var (filled, key) = roll switch
        {
            RollPlace.Low => (1, "VerdictWorse"),
            RollPlace.Mid => (2, "VerdictEven"),
            RollPlace.High => (3, "VerdictBetter"),
            _ => (0, ""),
        };
        var icon = new StackPanel { Orientation = Orientation.Horizontal, Width = 18, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 1; i <= 3; i++)
        {
            var bar = new Border { Width = 4, Height = 4 + i * 4, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(i > 1 ? 2 : 0, 0, 0, 0) };
            if (i <= filled) bar.SetResourceReference(Border.BackgroundProperty, key);
            else bar.Background = WhiteSixteen;
            icon.Children.Add(bar);
        }
        return icon;
    }

    void DrawLegend()
    {
        Legend.Children.Clear();
        foreach (var (roll, word) in new[] { (RollPlace.Low, "low"), (RollPlace.Mid, "mid"), (RollPlace.High, "high roll") })
        {
            var icon = RollIcon(roll);
            icon.Margin = new Thickness(Legend.Children.Count == 0 ? 0 : 12, 0, 6, 0);
            Legend.Children.Add(icon);
            var t = Text(word, 10, "OnSurfaceFaint");
            t.VerticalAlignment = VerticalAlignment.Center;
            Legend.Children.Add(t);
        }
    }

    static TextBlock Text(string text, double size, string colourKey, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, colourKey);
        return t;
    }

    /// <summary>The shared look's keys the panel uses; any the app's look does not have (it always should) gets design 12's value, and is logged.</summary>
    void UseSharedLook()
    {
        var keys = new (string Key, object Fallback)[]
        {
            ("AppFont", new FontFamily("Segoe UI Variable Text, Segoe UI")),
            ("OnSurface", Frozen(Color.FromRgb(0xEC, 0xED, 0xF2))), ("OnSurfaceMuted", Frozen(Color.FromRgb(0x9A, 0x9D, 0xAB))),
            ("OnSurfaceFaint", Frozen(Color.FromRgb(0x62, 0x65, 0x6F))), ("Mod", Frozen(Color.FromRgb(0x9F, 0xD3, 0xF2))),
            ("Primary", Frozen(Colors.White)), ("OnPrimary", Frozen(Color.FromRgb(0x0B, 0x0C, 0x10))),
            ("VerdictBetter", Frozen(Color.FromRgb(0x4A, 0xDE, 0x9A))), ("VerdictEven", Frozen(Color.FromRgb(0xE7, 0xC5, 0x5B))),
            ("VerdictWorse", Frozen(Color.FromRgb(0xF2, 0x71, 0x6B))), ("BubbleFill", Frozen(Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF))),
            ("BubbleRing", Frozen(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF))),
        };
        var missing = new List<string>();
        foreach (var (key, fallback) in keys)
        {
            if (TryFindResource(key) != null) continue;
            Resources[key] = fallback;
            missing.Add(key);
        }
        if (missing.Count > 0) Log.Warn($"Alt overlay: the app's look has no {string.Join(", ", missing)}; the panel uses design 12's values for them.");
    }

    static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // ---------- a picture of the panel (the check) ----------

    /// <summary>The panel as drawn now, its shadow pad included, at 96 dpi and its present scale (1 = the design's 1080p pixels).</summary>
    internal BitmapSource Snapshot()
    {
        // CLAUDE-CHOICE(check-picture-at-rest): the check's picture (taken 150 ms after ShowBeside, inside the 160 ms fade-in) is of the face at rest - the
        // fade's hold or the fade itself is let go for it; one taken while it fades out is as drawn | IMPLIES: the check's pictures of the panel are whole,
        // as before T166; Claude's check runs only.
        if (!_fadingOut) Root.BeginAnimation(OpacityProperty, null);
        UpdateLayout();
        var w = Math.Max(1, (int)Math.Ceiling(Root.ActualWidth * _scale));
        var h = Math.Max(1, (int)Math.Ceiling(Root.ActualHeight * _scale));
        var visual = new DrawingVisual();
        var brush = new VisualBrush(Root) { Viewbox = new Rect(0, 0, Root.ActualWidth, Root.ActualHeight), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The window's extended styles as Windows has them (the check reads them back).</summary>
    internal (bool ToolWindow, bool NoActivate, bool Transparent, bool Layered) Styles()
    {
        var s = _hwnd == IntPtr.Zero ? 0 : GetWindowLong(_hwnd, GwlExStyle);
        return ((s & WsExToolWindow) != 0, (s & WsExNoActivate) != 0, (s & WsExTransparent) != 0, (s & WsExLayered) != 0);
    }

    // ---------- Win32 ----------

    const int GwlExStyle = -20;
    const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
