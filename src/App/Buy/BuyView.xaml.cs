using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Buy;

/// <summary>What the Buy maps page needs of the window: the searches, the price words, the Item search page's trade site, a listing's buy buttons, and
/// whether this is a check run.</summary>
public sealed class BuyHost
{
    public required MapBuyer Buyer { get; init; }
    public required Func<double?, string> Format { get; init; }
    /// <summary>Opens a trade search (league, search id) on the Item search page.</summary>
    public required Action<string, string> OpenSearch { get; init; }
    /// <summary>The app's stat list: a tablet line's other wordings on the site (an Overseer tablet's additional Shrine ...).</summary>
    public required Func<string, IReadOnlyList<string>> Alike { get; init; }
    /// <summary>Round 99: a listing's Travel to hideout (true) or Whisper (false) for a search id, as the price check's buttons send them
    /// (LiveSearchService.ListingActionAsync): what the press did, and a whisper to put on the clipboard when the site could not send it.</summary>
    public Func<Listing, string, bool, Task<(string Said, string? Copy)>>? Act { get; init; }
    /// <summary>Round 103: a search (name, league, search id) made live on the Item search page and its tab shown, as the price check's Create live search
    /// does (MainWindow.StartLiveFromSearch).</summary>
    public Action<string, string, string>? GoLive { get; init; }
    public bool Test { get; init; }
}

/// <summary>
/// The Buy maps page (round 98): Waystones by how many of their modifiers add to each pool, and a kind of tablet by its lines. Dillon 12-21 17:32 UTC (the
/// page's words, BuyView.xaml). Nothing is searched until he presses Search; Show more fetches the next ones; round 99 (his 12-21 18:54 UTC "Can you put in
/// buttons to buy or travel to Hideout, essentially, to buy them?"): each listing has Travel to hideout (instant buyout) or Whisper (in person), pressed
/// only by him.
/// </summary>
public partial class BuyView : UserControl
{
    BuyHost? _host;
    int _tier = 15;
    readonly int[] _hits = new int[WaystonePools.All.Count];
    int _totalHits;
    readonly TextBox[] _totals = new TextBox[WaystonePools.All.Count];
    readonly List<Action> _showPips = [];
    string _kind = TabletPool.Kinds[0];
    readonly Dictionary<string, Image> _kindArt = new(StringComparer.Ordinal);
    readonly Dictionary<string, (CheckBox Tick, TextBox? Min, TabletPoolLine Line)> _lines = new(StringComparer.Ordinal);
    readonly HashSet<string> _ticked = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _mins = new(StringComparer.Ordinal);
    bool _uncommonOpen;
    BuyResult? _result;
    bool _resultIsTablets;
    /// <summary>Round 103: the Waystone search the listings came from (null for tablets), for the regex a Travel to hideout copies; and the name a live
    /// search of it gets.</summary>
    WaystoneBuyAsk? _resultAsk;
    string _resultName = "";
    HashSet<string> _asked = new(StringComparer.Ordinal);
    CancellationTokenSource? _cts;
    bool _ready; // false while the XAML loads: its pills raise Checked before the pool rows exist
    int _artAsked, _artFound;

    public BuyView()
    {
        InitializeComponent();
        BuildPools();
        foreach (var kind in TabletPool.Kinds)
        {
            var art = new Image { Width = 40, Height = 40, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            _kindArt[kind] = art;
            var words = new TextBlock { Text = kind, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            var tile = new RadioButton
            {
                Content = new StackPanel { Children = { art, words } }, Tag = kind, GroupName = "TabKind", Style = (Style)Resources["KindTile"], IsChecked = kind == _kind,
                ToolTip = $"{kind} Tablets: the {TabletPool.LinesFor(kind).Count} lines they can roll",
            };
            // the name takes the tile's colour (muted, white when picked or pointed at): a TextBlock of its own otherwise takes the app's white
            words.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = tile });
            var order = KindPanel.Children.Count;
            // T166 (his pick A: "the switching between things needs the animation"): another kind's lines slide in from its side, as a sub-tab does.
            // CLAUDE-CHOICE(buy-kind-switch): a kind picked is a view switch of the lines (Motion.Switched, the tiles' order for the side) | IMPLIES: a
            // tile to the right of the last one brings its lines in from the right, one to the left from the left; the same kind again moves nothing.
            tile.Checked += (_, _) => { _kind = kind; TabletArt.Source = _kindArt[kind].Source; BuildLines(); Theme.Motion.Switched(LinesPanel, "buy tablet kind", kind, order); ShowSummary(); };
            KindPanel.Children.Add(tile);
            _ = ArtAsync(art, TabletPool.BaseOf(kind), kind == _kind ? TabletArt : null);
        }
        _ = ArtAsync(WaystoneArt, "Waystone (Tier 15)", null);
        BuildLines();
        // What shows first is remembered without a motion (the page is not on screen yet), so the first switch slides from its own side.
        Theme.Motion.Switched(LinesPanel, "buy tablet kind", _kind, 0);
        Theme.Motion.Switched(WaystoneGrid, "buy result", "waystones", 0);
        _ready = true;
        ShowSummary();
    }

    /// <summary>Set once by the window, before the page is first shown.</summary>
    public BuyHost? Host { get => _host; set => _host = value; }

    bool Tablets => PickTablets.IsChecked == true;

    /// <summary>A base's game picture (GameArtImages, the pictures the other pages show), into the image and, when given, a second one.</summary>
    async Task ArtAsync(Image into, string baseName, Image? also)
    {
        _artAsked++;
        try
        {
            if (await GameArtImages.ForNameAsync(baseName) is not { } art) return;
            into.Source = art;
            if (also is not null) also.Source = art;
            _artFound++;
        }
        catch (Exception ex) { Log.Detail($"Buy page: no picture for {baseName} ({ex.Message})"); }
    }

    // ===============================================================================================================================================
    // What is asked
    // ===============================================================================================================================================

    /// <summary>
    /// A card per pool: its name, the least hits as dots to click (round 99, "the UI on the tablets one is bad ... UI pass"), and the least total; then all
    /// four pools' hits together (his "can we have like a total hits?").
    /// CLAUDE-CHOICE(buy-pips): a pool's least hits is a row of dots - click the third for 3 or more, the lit last one again for any - as many dots as the
    /// pool has modifiers, at most 6 | IMPLIES: no number to type for hits; a pool's dots say at a glance what is asked.
    /// </summary>
    void BuildPools()
    {
        for (var i = 0; i < WaystonePools.All.Count; i++)
        {
            var pool = WaystonePools.All[i];
            var at = i;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // the pool's name and its count of modifiers on one line, so the four pools, Total hits and Room fit a 1080p window without scrolling
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = $"{pool.Keys.Count} Waystone modifiers add to {pool.Name}" };
            name.Inlines.Add(new System.Windows.Documents.Run(pool.Name) { Foreground = Brush("OnSurface"), FontWeight = FontWeights.SemiBold });
            name.Inlines.Add(new System.Windows.Documents.Run($"   {pool.Keys.Count} modifiers") { Foreground = Brush("OnSurfaceFaint"), FontSize = (double)FindResource("LabelSm") });
            var pips = PipRow(Math.Min(6, pool.Keys.Count), () => _hits[at], v => _hits[at] = v, pool.Name);
            Grid.SetColumn(pips, 1);
            var total = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            total.Children.Add(new TextBlock { Text = "total +", VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("OnSurfaceMuted"), FontSize = (double)FindResource("LabelSm"), Margin = new Thickness(0, 0, 4, 0) });
            _totals[i] = new TextBox { Width = 46, Style = (Style)FindResource("NumberBox"), Padding = new Thickness(6, 3, 6, 3), ToolTip = $"The least {pool.Name} the Waystone says (empty: any)" };
            _totals[i].TextChanged += (_, _) => ShowSummary();
            total.Children.Add(_totals[i]);
            total.Children.Add(new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("OnSurfaceMuted"), FontSize = (double)FindResource("LabelSm"), Margin = new Thickness(4, 0, 0, 0) });
            Grid.SetColumn(total, 2);
            row.Children.Add(name);
            row.Children.Add(pips);
            row.Children.Add(total);
            PoolsPanel.Children.Add(new Border { Style = (Style)FindResource("Bubble"), Padding = new Thickness(12, 6, 12, 6), Child = row });
        }
        TotalHitsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TotalHitsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var all = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = "Every pool's hits together: the least modifiers that add to any of the four pools" };
        all.Inlines.Add(new System.Windows.Documents.Run("Total hits") { Foreground = Brush("OnSurface"), FontWeight = FontWeights.SemiBold });
        all.Inlines.Add(new System.Windows.Documents.Run("   all four pools together") { Foreground = Brush("OnSurfaceFaint"), FontSize = (double)FindResource("LabelSm") });
        // Round 114, Dillon 12-24 UTC, a picture of this page: "also this needs a 7th hit spot as well". CLAUDE'S READING (not his words): "this" is the
        // Total hits row, the row with six spots that counts all four pools together; the pools' own rows keep theirs. The search asks the site for at
        // least that many modifiers (LeastModifiers), so 7 finds a Waystone with 7 modifiers when the site has one.
        var allPips = PipRow(7, () => _totalHits, v => _totalHits = v, "modifier");
        Grid.SetColumn(allPips, 1);
        TotalHitsRow.Children.Add(all);
        TotalHitsRow.Children.Add(allPips);
    }

    /// <summary>A row of dots for a least number of hits: the first n lit in the aurora (THE LOOK: the aurora on what is picked), "any" or "n+" after them.</summary>
    StackPanel PipRow(int most, Func<int> get, Action<int> set, string what)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pips = new Button[most];
        var said = new TextBlock { MinWidth = 30, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = (double)FindResource("LabelSm"), FontWeight = FontWeights.SemiBold };
        void Show()
        {
            var n = get();
            for (var k = 0; k < most; k++)
            {
                pips[k].Background = k < n ? Brush("ProgressFill") : System.Windows.Media.Brushes.Transparent;
                pips[k].BorderBrush = k < n ? System.Windows.Media.Brushes.Transparent : Brush("OutlineStrong");
            }
            said.Text = n == 0 ? "any" : $"{n}+";
            said.Foreground = Brush(n == 0 ? "OnSurfaceFaint" : "OnSurface");
        }
        var noun = what == "modifier" ? "modifier" : what + " modifier";
        for (var k = 1; k <= most; k++)
        {
            var at = k;
            var pip = new Button { Style = (Style)Resources["PipButton"], ToolTip = $"At least {k} {noun}{(k == 1 ? "" : "s")} (click the last lit one again for any)" };
            pip.Click += (_, _) => { set(get() == at ? 0 : at); Show(); ShowSummary(); };
            pips[k - 1] = pip;
            panel.Children.Add(pip);
        }
        panel.Children.Add(said);
        _showPips.Add(Show);
        Show();
        return panel;
    }

    void ShowPips() { foreach (var show in _showPips) show(); }

    /// <summary>
    /// The kind's lines: his lines first ("Common", T153) in a section of their own, then the rest of its pool ("Uncommon", folded under a quiet heading),
    /// each split into prefixes and suffixes. A ticked line is asked for; a line with a number takes a least roll (its box shows once it is ticked; empty:
    /// any roll).
    /// CLAUDE-CHOICE(buy-uncommon-folded): the uncommon lines are folded under their heading until opened, the common ones always open | IMPLIES: a kind
    /// opens with only his lines in sight; a ticked uncommon line keeps the section open.
    /// CLAUDE-CHOICE(buy-ticks-per-kind): a line ticked on one kind stays ticked on another that has it (the 25 of any tablet) | IMPLIES: Waystones found,
    /// ticked on Breach, is still asked after switching to Ritual.
    /// CLAUDE-CHOICE(buy-min-when-ticked): a line's least-roll box shows only while the line is ticked | IMPLIES: an unticked list is words only; the box
    /// keeps what was typed while it is hidden.
    /// </summary>
    void BuildLines()
    {
        foreach (var (key, (_, min, _)) in _lines)
            if (min is not null) _mins[key] = min.Text;
        _lines.Clear();
        LinesPanel.Children.Clear();
        var all = TabletPool.LinesFor(_kind);
        var common = all.Where(l => l.Common).ToList();
        var uncommon = all.Where(l => !l.Common).ToList();
        var commonBody = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var note = new TextBlock { Text = "the tablet pricer's lines", Style = (Style)FindResource("SmallText"), Foreground = Brush("OnSurfaceFaint") };
        DockPanel.SetDock(note, Dock.Right);
        head.Children.Add(note);
        head.Children.Add(new TextBlock { Text = $"COMMON LINES ({common.Count})", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0) });
        commonBody.Children.Add(head);
        AddLines(commonBody, common);
        LinesPanel.Children.Add(new Border { Style = (Style)FindResource("Section"), Padding = new Thickness(14, 12, 14, 8), Margin = new Thickness(0, 0, 0, 10), Child = commonBody });

        var chevron = new TextBlock { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
        var words = new TextBlock { Text = "UNCOMMON LINES", VerticalAlignment = VerticalAlignment.Center };
        var count = new TextBlock { Text = $"  {uncommon.Count} more the {_kind} Tablet can roll", Foreground = Brush("OnSurfaceFaint"), VerticalAlignment = VerticalAlignment.Center };
        var fold = new ToggleButton { Style = (Style)Resources["FoldHead"], Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { chevron, words, count } },
            IsChecked = _uncommonOpen || uncommon.Any(l => _ticked.Contains(l.Key)), ToolTip = "Show or hide the lines the tablet pricer does not count" };
        // the chevron and the words take the heading's colour (muted, white under the pointer): TextBlocks of their own otherwise take the app's white
        chevron.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = fold });
        words.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = fold });
        var body = new StackPanel { Margin = new Thickness(14, 0, 14, 6) };
        AddLines(body, uncommon);
        void Chevron() => chevron.Text = fold.IsChecked == true ? "\uE70D" : "\uE76C";
        // T166 (his pick A: "every fold and editor closes as smoothly as it opens"): the uncommon lines open in place (ExpandIn) and fold away
        // (ExpandOut); the drawing of the lines (a kind picked, the page made) shows the fold as it is, at once.
        // CLAUDE-CHOICE(buy-uncommon-fold-motion): the heading's click grows the lines' space and fades them in (160 ms), and a second click eases it back
        // to nothing before the lines are collapsed; a click again while it closes opens it again | IMPLIES: the uncommon lines unfold and fold under their
        // heading instead of popping in and out; what is asked does not change while the fold moves.
        fold.Checked += (_, _) =>
        {
            _uncommonOpen = true;
            Chevron();
            body.Visibility = Visibility.Visible;
            Theme.Motion.ExpandIn(body);
        };
        fold.Unchecked += (_, _) =>
        {
            _uncommonOpen = false;
            Chevron();
            Theme.Motion.ExpandOut(body, () => { if (fold.IsChecked != true) body.Visibility = Visibility.Collapsed; });
        };
        body.Visibility = fold.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Chevron();
        LinesPanel.Children.Add(fold);
        LinesPanel.Children.Add(body);
    }

    void AddLines(Panel to, IReadOnlyList<TabletPoolLine> lines)
    {
        foreach (var (words, side) in new[] { ("PREFIXES", true), ("SUFFIXES", false) })
        {
            var some = lines.Where(l => l.Prefix == side).ToList();
            if (some.Count == 0) continue;
            to.Children.Add(new TextBlock { Text = words, Foreground = Brush("OnSurfaceFaint"), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) });
            foreach (var line in some) to.Children.Add(LineRow(line));
        }
    }

    FrameworkElement LineRow(TabletPoolLine line)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 4), MinHeight = 28 }; // rows with and without a number box alike
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new TextBlock { Text = AsListed(line.Words), TextWrapping = TextWrapping.Wrap };
        if (line.Hypothesis) words.Inlines.Add(new System.Windows.Documents.Run("  ?") { Foreground = Brush("OnSurfaceFaint") });
        var tick = new CheckBox { Content = words, IsChecked = _ticked.Contains(line.Key), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = line.Hypothesis ? "The game's files do not word this line; it is matched to the trade site's line by its meaning, not checked on a listing yet." : null };
        grid.Children.Add(tick);
        TextBox? min = null;
        if (line.HasNumber)
        {
            var box = min = new TextBox { Width = 50, Margin = new Thickness(8, 0, 0, 0), Style = (Style)FindResource("NumberBox"), VerticalAlignment = VerticalAlignment.Center,
                Text = _mins.GetValueOrDefault(line.Key, ""), Visibility = tick.IsChecked == true ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = line.Reduced ? $"At least this much reduced ({-line.Worst}-{-line.Best}); empty: any roll" : $"At least this roll ({line.Worst}-{line.Best}); empty: any roll" };
            box.TextChanged += (_, _) => ShowSummary();
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
        }
        // CLAUDE-CHOICE(buy-min-box-motion): the least-roll box opens in its place when the line is ticked (ExpandIn) and closes the same way when it is
        // unticked (ExpandOut, then collapsed); the tick and what is asked change at once | IMPLIES: the box grows and fades in beside the line, and
        // shrinks and fades out, in 160 ms; the row keeps its height (its 28 px least) so nothing under it moves.
        tick.Checked += (_, _) =>
        {
            _ticked.Add(line.Key);
            if (min is not null)
            {
                min.Visibility = Visibility.Visible;
                Theme.Motion.ExpandIn(min);
            }
            ShowSummary();
        };
        tick.Unchecked += (_, _) =>
        {
            _ticked.Remove(line.Key);
            if (min is { } shown) Theme.Motion.ExpandOut(shown, () => { if (tick.IsChecked != true) shown.Visibility = Visibility.Collapsed; });
            ShowSummary();
        };
        _lines[line.Key] = (tick, min, line);
        return grid;
    }

    /// <summary>The game's files say "Area" where a listed tablet says "Map" ("Area contains an additional Shrine" is listed "Map contains ..."); the page
    /// shows the listing's words. "in this Area" stays, as listed ("32% increased Gold found in this Area").
    /// CLAUDE-CHOICE(buy-area-as-map): the page words a line as a listing does | IMPLIES: a line reads "Map contains an additional Shrine", not the game file's "Area ...".</summary>
    static string AsListed(string words) =>
        System.Text.RegularExpressions.Regex.Replace(words, @"^Area\b", "Map").Replace(" in Area", " in Map", StringComparison.Ordinal);

    static int? Number(string text) =>
        int.TryParse(text.Trim().TrimStart('+').TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    bool Room => RoomBox.IsChecked == true;

    WaystoneBuyAsk WaystoneAsk() => new(_tier, Picked(WayRarity), Room ? "false" : Picked(WayCorrupted), [.. _hits], [.. _totals.Select(t => Number(t.Text) ?? 0)],
        _totalHits, Room, Picked(Sellers));

    /// <summary>The tablet search: its kind's base, the rarity, full uses or any, and each ticked line of the kind (at its least roll when one is given).</summary>
    TabletAsk TabletAskNow()
    {
        var parts = new List<string>();
        foreach (var (key, (tick, min, line)) in _lines.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (tick.IsChecked != true) continue;
            parts.Add(min is not null && Number(min.Text) is { } n ? key + ":" + (line.Reduced ? -n : n).ToString(CultureInfo.InvariantCulture) : key);
        }
        return new TabletAsk(TabletPool.BaseOf(_kind), Picked(TabRarity), "", FullUses.IsChecked == true ? TabletStats.Full : 0, string.Join(";", parts), AnyLine);
    }

    /// <summary>Round 125: the TICKED LINES switch is on Any (or): a tablet with one of the ticked lines is listed.</summary>
    bool AnyLine => Picked(TabMatch) == "any";

    static string Picked(Panel pills) => pills.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "";

    string SellersWords => Picked(Sellers) == "securable" ? "instant buyout" : "in person";

    void ShowSummary()
    {
        if (!_ready || AskSummary is null) return;
        if (!Tablets)
        {
            var a = WaystoneAsk();
            var asks = WaystonePools.All.Select((p, i) => (p, i)).Where(x => _hits[x.i] > 0 || Number(_totals[x.i].Text) is not null)
                .Select(x => x.p.Short + (_hits[x.i] > 0 ? $" {_hits[x.i]}+" : "") + (Number(_totals[x.i].Text) is { } t ? $" (+{t}%)" : "")).ToList();
            if (_totalHits > 0) asks.Add($"{_totalHits}+ hits in all");
            if (Room) asks.Add("room for another modifier");
            var (site, here, _) = MapBuyer.SplitPools(a);
            var split = here.Count == 0 ? "" : $" The site counts {Names(site)}; {Names(here)} {(here.Count == 1 ? "is" : "are")} counted here on the listings fetched (the site refuses more at once).";
            if (_totalHits > 0) split += $" The {_totalHits}+ hits in all are checked here on each listing fetched."; // round 125: the site's modifier count is not the pools' hits
            AskSummary.Text = $"Tier {_tier}+ {(a.Rarity.Length > 0 ? a.Rarity + " " : "")}Waystones, {SellersWords}" + (asks.Count == 0 ? ", any pools." : ": " + string.Join(", ", asks) + ".") + split;
        }
        else
        {
            var n = _lines.Values.Count(x => x.Tick.IsChecked == true);
            AskSummary.Text = $"{_kind} Tablets{(FullUses.IsChecked == true ? ", full uses" : "")}, {SellersWords}: {(n == 0 ? "any lines." : n == 1 ? "the ticked line." : AnyLine ? $"any of the {n} ticked lines." : $"all {n} ticked lines.")}";
        }
    }

    static string Names(IEnumerable<int> pools)
    {
        var names = pools.Select(i => WaystonePools.All[i].Short).ToList();
        return names.Count == 0 ? "no pool" : names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    void What_Checked(object sender, RoutedEventArgs e)
    {
        if (WaystonePanel is null || TabletPanel is null) return;
        WaystonePanel.Visibility = Tablets ? Visibility.Collapsed : Visibility.Visible;
        TabletPanel.Visibility = Tablets ? Visibility.Visible : Visibility.Collapsed;
        AskScroll.ScrollToTop();
        // T166 (his pick A: "the ... Buy page switches get the same slide as the other tabs"): Waystones (first) and Tablets (second) slide in from their side.
        Theme.Motion.Switched(Tablets ? TabletPanel : WaystonePanel, "buy view", Tablets ? "tablets" : "waystones", Tablets ? 1 : 0);
        ShowSummary();
    }

    /// <summary>Room asks for a Waystone not corrupted (a corrupted one takes no new modifier): the Corrupted switch is set to it and held while room is on.</summary>
    void Room_Changed(object sender, RoutedEventArgs e)
    {
        if (CorruptedPill is null) return;
        if (Room && WayCorrupted.Children.OfType<RadioButton>().FirstOrDefault(r => (r.Tag as string) == "false") is { } not) not.IsChecked = true;
        CorruptedPill.IsEnabled = !Room;
        CorruptedPill.Opacity = Room ? 0.55 : 1;
        ShowSummary();
    }

    void Ask_Changed(object sender, RoutedEventArgs e) => ShowSummary();
    void TierDown_Click(object sender, RoutedEventArgs e) { _tier = Math.Max(1, _tier - 1); TierText.Text = _tier.ToString(CultureInfo.InvariantCulture); ShowSummary(); }
    void TierUp_Click(object sender, RoutedEventArgs e) { _tier = Math.Min(16, _tier + 1); TierText.Text = _tier.ToString(CultureInfo.InvariantCulture); ShowSummary(); }

    // ===============================================================================================================================================
    // The search and its listings
    // ===============================================================================================================================================

    async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        SearchButton.IsEnabled = false;
        MoreButton.IsEnabled = OpenButton.IsEnabled = LiveButton.IsEnabled = false;
        ResultNote.Text = "Searching the trade site ...";
        try
        {
            var sellers = Picked(Sellers);
            if (Tablets)
            {
                var ask = TabletAskNow();
                _asked = AskedIds(ask);
                _result = _host.Test ? CheckResult(_host.Buyer.TabletQuery(ask, sellers), l => !TabletStats.IsSpent(l.Item) && HasLines(l, ask), sellers, [], [])
                    : await _host.Buyer.TabletsAsync(ask, sellers, cts.Token);
                _resultIsTablets = true;
                _resultAsk = null;
                _resultName = $"Buy maps - {_kind} Tablets{(FullUses.IsChecked == true ? ", full uses" : "")}{(ask.Any && ask.Count > 1 ? ", any line" : "")}";
            }
            else
            {
                var ask = WaystoneAsk();
                var (site, here, _) = MapBuyer.SplitPools(ask);
                // a check run's made-up listings stand for the site's answer: every asked hit is filtered here (room is the site's alone)
                _result = _host.Test ? CheckResult(_host.Buyer.WaystoneQuery(ask), l => MapBuyer.HasHits(l.Item, ask.Hits, null, ask.TotalHits) && !(ask.Room && l.Item.Corrupted), sellers, site, here)
                    : await _host.Buyer.WaystonesAsync(ask, cts.Token);
                _resultIsTablets = false;
                _resultAsk = ask;
                _resultName = LiveNameOf(ask);
            }
            ShowResult();
        }
        catch (OperationCanceledException) { }
        catch (TradeException ex) { ResultNote.Text = "The trade site said: " + ex.Message; ResultCount.Text = ""; }
        finally { if (_cts == cts) SearchButton.IsEnabled = true; }
    }

    async void More_Click(object sender, RoutedEventArgs e)
    {
        if (_host is null || _result is null || _host.Test) return;
        MoreButton.IsEnabled = false;
        try { await _host.Buyer.MoreAsync(_result, _cts?.Token ?? default); ShowResult(); }
        catch (OperationCanceledException) { }
        catch (TradeException ex) { ResultNote.Text = "The trade site said: " + ex.Message; }
    }

    void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_host is null || _result is null || _result.Search.Id.Length == 0) return;
        _host.OpenSearch(_result.League, _result.Search.Id);
    }

    /// <summary>
    /// Round 103, Dillon 12-22 00:02 UTC: "And then I'd love a way to convert this into a live search. ... if you want to reuse the code from the other one,
    /// just open up a live search tab. I think actually I'll just do that because we have code for it. So let's just use the code we have. But right now we
    /// have like a open in item search. Let's just get an open in live search button." The search is made live the way the price check's Create live search
    /// makes one (MainWindow.StartLiveFromSearch): its sellers as the search has them, its tab shown.
    /// CLAUDE-CHOICE(buy-live-name): the live search is named "Buy maps - Waystones T15+, Rarity 2+, ..." (or "Buy maps - Breach Tablets") | IMPLIES: its
    /// card says what it watches; the pencil renames it.
    /// </summary>
    void Live_Click(object sender, RoutedEventArgs e)
    {
        if (_host?.GoLive is not { } goLive || _result is null || _result.Search.Id.Length == 0) return;
        goLive(_resultName.Length > 0 ? _resultName : "Buy maps", _result.League, _result.Search.Id);
    }

    static string LiveNameOf(WaystoneBuyAsk a)
    {
        var pools = WaystonePools.All.Select((p, i) => (p, i)).Where(x => (x.i < a.Hits.Count && a.Hits[x.i] > 0) || (x.i < a.Totals.Count && a.Totals[x.i] > 0))
            .Select(x => x.p.Short + (a.Hits[x.i] > 0 ? $" {a.Hits[x.i]}+" : "") + (a.Totals[x.i] > 0 ? $" (+{a.Totals[x.i]}%)" : ""));
        return $"Buy maps - Waystones T{a.Tier}+{(a.Rarity.Length > 0 ? " " + a.Rarity : "")}" + string.Concat(pools.Select(p => ", " + p));
    }

    /// <summary>The regex of the Waystone search the listings came from (WaystoneRegex.ForBuy); null for tablets or a search that asks nothing a regex finds.</summary>
    string? TravelRegex => !_resultIsTablets && _resultAsk is { } a && WaystoneRegex.Of(WaystoneRegex.ForBuy(a)) is { Length: > 0 } regex ? regex : null;

    /// <summary>
    /// His press of a listing's Travel to hideout or Whisper (round 99): the button off while it goes, the line under it says what is happening and then what
    /// happened, as on a price check listing (MainWindow.ListingAct); a whisper the site could not send is put on the clipboard.
    /// </summary>
    async void Act_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BuyRow row } button || _host?.Act is not { } act) return;
        row.CanAct = false;
        var first = row.Said.Length == 0;
        row.Show(row.Travel ? "sending Travel to Hideout ..." : "sending Direct Whisper ...", Brush("OnSurfaceMuted"));
        // CLAUDE-CHOICE(buy-said-line-opens): the line under the button opens in place (ExpandIn) the first time a press shows it; its later words
        // change in place | IMPLIES: the listing's row grows smoothly to make room for "sending ..." instead of jumping; the press is sent at once.
        if (first && button.Parent is Panel cell && cell.Children.OfType<TextBlock>().FirstOrDefault() is { } saidLine) Theme.Motion.ExpandIn(saidLine);
        string text;
        try
        {
            var (said, copy) = await act(row.Listing, row.SearchId, row.Travel);
            text = said;
            if (copy is not null)
            {
                try { global::System.Windows.Clipboard.SetText(copy); }
                catch (Exception ex) { text = $"whisper not copied: the clipboard was busy ({ex.Message.TrimEnd('.')}) - press Whisper again"; }
            }
            // Round 103 (Dillon 12-22 00:01 UTC: "if you can just fill it in my copy, like in my clipboard sort of thing, so that I can paste it in and see if
            // any other maps that are in there match it. So like that's when I press travel to hide out from here."): the search's regex goes on the
            // clipboard as the travel is sent, for the seller's tab.
            // CLAUDE-CHOICE(buy-regex-on-travel-sent): copied only when the site took the Travel ("travelling ..."), Waystones only | IMPLIES: a Travel the
            // site refused leaves the clipboard as it was; a Whisper or a tablet listing copies no regex.
            if (row.Travel && row is WaystoneRow && text.StartsWith("travelling", StringComparison.Ordinal) && TravelRegex is { } regex)
            {
                try
                {
                    global::System.Windows.Clipboard.SetText(regex);
                    text += "; the search's regex is on your clipboard for the seller's tab";
                    Log.Info($"Buy page: Travel to hideout put the search's regex on the clipboard ({regex.Length} characters): {regex}");
                }
                catch (Exception ex) { text += $"; regex not copied: the clipboard was busy ({ex.Message.TrimEnd('.')})"; }
            }
        }
        catch (Exception ex)
        {
            text = "not sent: " + ex.Message;
            Log.Warn($"Buy page listing {row.Listing.Item.DisplayName}: {(row.Travel ? "Travel" : "Whisper")} failed - {ex.Message}");
        }
        finally { row.CanAct = true; }
        row.Show($"{text} (your click, {DateTime.Now:HH:mm:ss})", Brush(text.StartsWith("travelling", StringComparison.Ordinal) || text.StartsWith("whispered", StringComparison.Ordinal)
            || text.StartsWith("whisper copied", StringComparison.Ordinal) ? "VerdictBetter" : text.StartsWith("no ", StringComparison.Ordinal) ? "OnSurfaceMuted" : "VerdictWorse"));
    }

    /// <summary>Every trade id that counts as one of the asked lines (the site words some lines two ways: an Overseer tablet's additional Shrine ...).</summary>
    HashSet<string> AskedIds(TabletAsk ask) =>
        ask.Lines.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':')[0])
            .SelectMany(k => _host!.Alike(k).Select(id => id[(id.IndexOf('.') + 1)..]).Append(k)).ToHashSet(StringComparer.Ordinal);

    /// <summary>The fixture's own filter in a check run: every asked line there, at its least roll (round 125: one of them, for Any).</summary>
    bool HasLines(Listing l, TabletAsk ask)
    {
        if (l.Item.BaseType != ask.Type && l.Item.TypeLine != ask.Type) return false;
        var parts = ask.Lines.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (ask.Any && parts.Length > 0) return parts.Any(p => HasLines(l, ask with { Lines = p, Any = false }));
        foreach (var part in parts)
        {
            var bits = part.Split(':');
            var ids = _host!.Alike(bits[0]).Select(id => id[(id.IndexOf('.') + 1)..]).Append(bits[0]).ToHashSet(StringComparer.Ordinal);
            var mod = l.Item.Mods.FirstOrDefault(m => ids.Contains(m.StatKey));
            if (mod is null) return false;
            if (bits.Length > 1 && double.Parse(bits[1], CultureInfo.InvariantCulture) is var least && mod.Value is { } v && (least < 0 ? v > least : v < least)) return false;
        }
        return true;
    }

    void ShowResult()
    {
        if (_result is not { } r || _host is null) return;
        WaystoneGrid.Visibility = _resultIsTablets ? Visibility.Collapsed : Visibility.Visible;
        TabletGrid.Visibility = _resultIsTablets ? Visibility.Visible : Visibility.Collapsed;
        var canAct = !_host.Test && _host.Act is not null && r.Search.Id.Length > 0;
        List<BuyRow> rows = _resultIsTablets
            ? [.. r.Listings.Select(l => TabletRow.Of(l, _host.Buyer.Ex(l), _asked, this, r.Search.Id, r.Instant, canAct))]
            : [.. r.Listings.Select(l => WaystoneRow.Of(l, _host.Buyer.Ex(l), this, r.Search.Id, r.Instant, canAct))];
        foreach (var row in rows) _ = row.ArtAsync();
        var grid = _resultIsTablets ? TabletGrid : WaystoneGrid;
        grid.ItemsSource = rows;
        // T166 (his pick A: "the lists that appear at once rise in like the others"): the other kind's table slides in from its side (Waystones first,
        // Tablets second), and the listings new to the table rise.
        // CLAUDE-CHOICE(buy-rows-rise): a listing is known by the trade site's id of it, against the table's last fill | IMPLIES: a new search's listings
        // rise 20 ms apart; Show more raises only the ones it added; the same search again, a sort or a buy press moves nothing.
        Theme.Motion.Switched(grid, "buy result", _resultIsTablets ? "tablets" : "waystones", _resultIsTablets ? 1 : 0);
        Theme.Motion.RiseNew(grid, "buy " + grid.Name, r => r is BuyRow { Listing.Id: { Length: > 0 } id } ? id : r);
        ResultTitle.Text = _resultIsTablets ? "Tablets listed" : "Waystones listed";
        ResultCount.Text = $"{r.Search.Total:N0} listed - {r.Listings.Count} shown";
        // Round 150, Dillon 01-02 01:43 UTC: "because I searched for waystones and it says there are none, when in reality there are waystones im looking at
        // the trade site." With a pool counted here and none of the fetched having it, the page says it checked only those, not that there are none.
        var tooComplex = r.Retried > 0 ? $" (it said too complex {r.Retried} time{(r.Retried == 1 ? "" : "s")}, so it was asked with less)" : "";
        var signIn = r.SignedIn ? "" : "Signed in on the Item search page, the site takes bigger searches. ";
        var counted = _resultIsTablets || !r.Dropped ? ""
            : r.Listings.Count == 0 && r.Fetched > 0
                ? $"None of the {r.Fetched} cheapest of the {r.Search.Total:N0} listed has the {Names(r.HereCounted)} hits asked: the site could not count {Names(r.HereCounted)} in this search{tooComplex}, so only the fetched ones were checked here - there may be Waystones with them further down. " + signIn
                : $"The site counted {Names(r.SiteCounted)}{tooComplex}; {Names(r.HereCounted)} counted here, so fewer show than are listed. " + signIn;
        var leftOut = r.Listings.Count < r.Fetched ? $", {r.Fetched - r.Listings.Count} left out ({(_resultIsTablets ? "yours, or some uses spent" : "yours, or short of the hits")})" : "";
        var regex = TravelRegex;
        // Round 129, Dillon 12-28 (a picture of Tier 15+, Rarity 3+, Effectiveness 2+, Item Rarity 1+, "8,734 listed - 2 shown"): "Why does this only show 2
        // items? Is there actually, because there's only 2 items, there's only 2 waystones in existence at the moment on the market that meet this criteria?
        // Seems hard to believe." VERIFIED in his log 13:40:08 to 13:42:05: the same search fetched 40 and showed 6 to 9 four times in a minute; from 13:41:04
        // it fetched only its first 10 ("no more fetched now - the fetches left are kept for Travel presses and live finds"), and the page never said why.
        var held = r.HeldBack
            ? "The fetching stopped after this press's first 10: the searches of the last few minutes used up the share of the trade site's fetches the page may spend on its own (the rest is kept for Travel and live finds); Show more fetches 10 more. "
            : "";
        ResultNote.Text = counted + $"The {r.Fetched} cheapest fetched{leftOut}. " + held
                          + (!r.Instant ? "In person sellers: Whisper sends the trade site's whisper (copied for you when it cannot be sent)."
                              : regex is null ? "Instant buyout sellers: Travel to hideout takes you to the seller's hideout to buy."
                              : $"Instant buyout sellers: Travel to hideout takes you to the seller's hideout to buy, and puts this regex on your clipboard to paste in the seller's tab: {regex}"
                                + (regex.Length > WaystoneRegex.GameLimit ? $" ({regex.Length} characters, past the {WaystoneRegex.GameLimit} the game's search box takes)" : ""));
        MoreButton.IsEnabled = !_host.Test && r.Fetched < r.Search.Ids.Count;
        OpenButton.IsEnabled = r.Search.Id.Length > 0 && !_host.Test;
        LiveButton.IsEnabled = r.Search.Id.Length > 0 && !_host.Test && _host.GoLive is not null;
        // what a live search of it watches: the pools the site counted; those counted here on the fetched listings are not checked on its finds
        List<int> hereCounted = _resultAsk is not null ? [.. r.HereCounted] : []; // round 150: as this search was made, after any try again
        LiveButton.ToolTip = "Puts this search in Item searches on the Item search page and starts it live"
                             + (hereCounted.Count == 0 ? "." : $" - it watches what the site counts; {Names(hereCounted)} (counted here on the fetched listings) {(hereCounted.Count == 1 ? "is" : "are")} not checked on what it finds.");
    }

    internal Brush Brush(string key) => (Brush)FindResource(key);

    internal string Asked(Listing l, double? ex) =>
        l.Price is { } p ? $"{p.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {Engine.PriceWord(p.Currency)}" : _host?.Format(ex) ?? "-";

    internal Brush RarityBrush(string rarity) => Brush(rarity switch { "Magic" => "RarityMagic", "Rare" => "RarityRare", "Unique" => "RarityUnique", _ => "RarityNormal" });
}

/// <summary>A listing as the page shows it: its price, its picture and name, and its buy button with the line under it (round 99).</summary>
public abstract class BuyRow : INotifyPropertyChanged
{
    public required Listing Listing { get; init; }
    public required string SearchId { get; init; }
    /// <summary>An instant buyout listing: Travel to hideout; else Whisper.</summary>
    public bool Travel { get; init; }
    public required string Asked { get; init; }
    public double SortEx { get; init; }
    public required string Name { get; init; }
    public required Brush NameBrush { get; init; }
    public required string Sub { get; init; }
    public string ActGlyph => Travel ? "\uE80F" : "\uE8BD"; // Home, Message (Segoe Fluent Icons)
    public string ActWords => Travel ? "Travel to hideout" : "Whisper";
    public string ActTip => !CanAct && Said.Length == 0 ? "Only in the app, after a search" : Travel ? "The trade site's Travel to Hideout: the game takes you to the seller's hideout to buy it"
        : "The trade site's Direct Whisper to the seller (copied for you when the seller cannot be whispered)";

    bool _canAct;
    public bool CanAct { get => _canAct; set { _canAct = value; Changed(); } }
    string _said = "";
    public string Said => _said;
    Brush? _saidBrush;
    public Brush? SaidBrush => _saidBrush;
    public Visibility SaidShown => _said.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    ImageSource? _art;
    public ImageSource? Art => _art;

    public void Show(string said, Brush brush)
    {
        _said = said;
        _saidBrush = brush;
        Changed(nameof(Said));
        Changed(nameof(SaidBrush));
        Changed(nameof(SaidShown));
    }

    /// <summary>The listing's picture: its own trade icon's art (nothing fetched), else its base's.</summary>
    public async Task ArtAsync()
    {
        try { _art = await GameArtImages.ForIconAsync(Listing.Item.Icon) ?? await GameArtImages.ForNameAsync(Listing.Item.BaseType); }
        catch (Exception) { _art = null; }
        if (_art is not null) Changed(nameof(Art));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One Waystone listing as the page shows it.</summary>
public sealed class WaystoneRow : BuyRow
{
    public int Tier { get; init; }
    public required PoolCellView Pool0 { get; init; }
    public required PoolCellView Pool1 { get; init; }
    public required PoolCellView Pool2 { get; init; }
    public required PoolCellView Pool3 { get; init; }
    public long Sort0 => Pool0.Sort;
    public long Sort1 => Pool1.Sort;
    public long Sort2 => Pool2.Sort;
    public long Sort3 => Pool3.Sort;
    public int AllHits { get; init; }
    public required string Lines { get; init; }

    internal static WaystoneRow Of(Listing l, double? ex, BuyView v, string searchId, bool travel, bool canAct)
    {
        var item = l.Item;
        var stats = WaystoneStats.Of(item);
        var hits = WaystonePools.HitsOf(item);
        int[] totals = stats is null ? [0, 0, 0, 0] : [stats.MonsterRarity, stats.Effectiveness, stats.ItemRarity, stats.PackSize];
        var lines = item.Mods.Where(m => m.Kind is not ("implicit" or "pseudo" or "enchant" or "rune"))
            .Select(m => (WaystonePools.PoolIndex(m.StatKey) is var i and >= 0 ? WaystonePools.All[i].Short + ": " : "") + m.Text).ToList();
        PoolCellView Cell(int i) => new(hits[i], totals[i], $"{hits[i]} {WaystonePools.All[i].Name} modifier{(hits[i] == 1 ? "" : "s")}, {WaystonePools.All[i].Name} +{totals[i]}% in all",
            v.Brush(totals[i] > 0 ? "OnSurface" : "OnSurfaceFaint"));
        return new WaystoneRow
        {
            Listing = l, SearchId = searchId, Travel = travel, CanAct = canAct,
            Asked = v.Asked(l, ex), SortEx = ex ?? double.MaxValue,
            Name = item.Name.Length > 0 ? item.Name : item.TypeLine, NameBrush = v.RarityBrush(item.Rarity),
            Sub = $"Tier {stats?.Tier ?? WaystoneStats.TierOf(item) ?? 0}{(item.Corrupted ? " - corrupted" : "")}",
            Tier = stats?.Tier ?? 0,
            Pool0 = Cell(0), Pool1 = Cell(1), Pool2 = Cell(2), Pool3 = Cell(3),
            AllHits = hits.Sum(),
            Lines = lines.Count == 0 ? "No modifiers" : string.Join("\n", lines),
        };
    }
}

/// <summary>A pool's cell as bound: its dots, its total's words and colour, and what it sorts by (hits first, then the total).</summary>
public sealed record PoolCellView(int Hits, int TotalNumber, string Tip, Brush TotalBrush)
{
    public IEnumerable<int> Pips => Enumerable.Range(0, Hits);
    public string Total => TotalNumber > 0 ? $"+{TotalNumber}%" : "-";
    public long Sort => Hits * 1000L + TotalNumber;
}

/// <summary>One line of a tablet listing: lit when it is one he asked for.</summary>
public sealed record TabletLineView(string Text, Brush Brush, FontWeight Weight);

/// <summary>One tablet listing as the page shows it.</summary>
public sealed class TabletRow : BuyRow
{
    public required IReadOnlyList<TabletLineView> Lines { get; init; }
    public int LitCount { get; init; }

    internal static TabletRow Of(Listing l, double? ex, HashSet<string> asked, BuyView v, string searchId, bool travel, bool canAct)
    {
        var item = l.Item;
        var own = item.Mods.Where(m => m.Kind is not ("implicit" or "pseudo") && TabletStats.UsesIn(m.Text) is null).ToList();
        var lines = own.Select(m => asked.Contains(m.StatKey) ? new TabletLineView("\u25CF  " + m.Text, v.Brush("OnSurface"), FontWeights.SemiBold)
            : new TabletLineView("    " + m.Text, v.Brush("OnSurfaceMuted"), FontWeights.Normal)).ToList();
        var uses = TabletStats.UsesOf(item);
        return new TabletRow
        {
            Listing = l, SearchId = searchId, Travel = travel, CanAct = canAct,
            Asked = v.Asked(l, ex), SortEx = ex ?? double.MaxValue,
            Name = item.Name.Length > 0 ? item.Name : item.TypeLine, NameBrush = v.RarityBrush(item.Rarity),
            Sub = $"{item.Rarity}{(uses is { } u ? $" - {u}/{TabletStats.FullUses(item)} uses" : "")}",
            Lines = lines.Count == 0 ? [new TabletLineView("no lines", v.Brush("OnSurfaceFaint"), FontWeights.Normal)] : lines,
            LitCount = own.Count(m => asked.Contains(m.StatKey)),
        };
    }
}
