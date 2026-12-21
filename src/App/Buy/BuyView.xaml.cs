using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App.Buy;

/// <summary>What the Buy maps page needs of the window: the searches, the price words, the Item search page's trade site, and whether this is a check run.</summary>
public sealed class BuyHost
{
    public required MapBuyer Buyer { get; init; }
    public required Func<double?, string> Format { get; init; }
    /// <summary>Opens a trade search (league, search id) on the Item search page.</summary>
    public required Action<string, string> OpenSearch { get; init; }
    /// <summary>The app's stat list: a tablet line's other wordings on the site (an Overseer tablet's additional Shrine ...).</summary>
    public required Func<string, IReadOnlyList<string>> Alike { get; init; }
    public bool Test { get; init; }
}

/// <summary>
/// The Buy maps page (round 98): Waystones by how many of their modifiers add to each pool, and a kind of tablet by its lines. Dillon 12-21 17:32 UTC (the
/// page's words, BuyView.xaml). Nothing is searched until he presses Search; Show more fetches the next 40; Open on Item search shows the search on the
/// trade site, where he buys (the page itself never whispers or travels).
/// </summary>
public partial class BuyView : UserControl
{
    BuyHost? _host;
    int _tier = 15;
    readonly int[] _hits = new int[WaystonePools.All.Count];
    readonly TextBlock[] _hitTexts = new TextBlock[WaystonePools.All.Count];
    readonly TextBox[] _totals = new TextBox[WaystonePools.All.Count];
    string _kind = TabletPool.Kinds[0];
    readonly Dictionary<string, (CheckBox Tick, TextBox? Min, TabletPoolLine Line)> _lines = new(StringComparer.Ordinal);
    readonly HashSet<string> _ticked = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _mins = new(StringComparer.Ordinal);
    bool _uncommonOpen;
    BuyResult? _result;
    bool _resultIsTablets;
    HashSet<string> _asked = new(StringComparer.Ordinal);
    CancellationTokenSource? _cts;
    bool _ready; // false while the XAML loads: its pills raise Checked before the pool rows exist

    public BuyView()
    {
        InitializeComponent();
        BuildPools();
        foreach (var kind in TabletPool.Kinds)
        {
            var chip = new RadioButton { Content = kind, Tag = kind, GroupName = "TabKind", Style = (Style)Resources["KindChip"], IsChecked = kind == _kind };
            chip.Checked += (_, _) => { _kind = kind; BuildLines(); ShowSummary(); };
            KindPanel.Children.Add(chip);
        }
        BuildLines();
        _ready = true;
        ShowSummary();
    }

    /// <summary>Set once by the window, before the page is first shown.</summary>
    public BuyHost? Host { get => _host; set => _host = value; }

    bool Tablets => PickTablets.IsChecked == true;

    // ===============================================================================================================================================
    // What is asked
    // ===============================================================================================================================================

    /// <summary>A row per pool: its name, the least hits (a stepper, 0 to 6) and the least total.</summary>
    void BuildPools()
    {
        PoolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        PoolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        PoolsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < WaystonePools.All.Count; i++)
        {
            var pool = WaystonePools.All[i];
            var at = i;
            PoolsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = pool.Name, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("OnSurface"), Margin = new Thickness(0, 0, 8, 8),
                ToolTip = $"{pool.Keys.Count} Waystone modifiers add to {pool.Name}" };
            var hits = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 8) };
            var down = new Button { Content = "\u2212", Width = 30, Style = (Style)FindResource("CompactButton"), ToolTip = "One hit fewer" };
            var up = new Button { Content = "+", Width = 30, Style = (Style)FindResource("CompactButton"), ToolTip = "One hit more" };
            _hitTexts[i] = new TextBlock { MinWidth = 62, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("OnSurface") };
            down.Click += (_, _) => { _hits[at] = Math.Max(0, _hits[at] - 1); ShowHits(); };
            up.Click += (_, _) => { _hits[at] = Math.Min(6, _hits[at] + 1); ShowHits(); };
            hits.Children.Add(down);
            hits.Children.Add(_hitTexts[i]);
            hits.Children.Add(up);
            var total = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            total.Children.Add(new TextBlock { Text = "total +", VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("OnSurfaceMuted"), Margin = new Thickness(0, 0, 4, 0) });
            _totals[i] = new TextBox { Width = 52, Style = (Style)FindResource("NumberBox"), ToolTip = $"The least {pool.Name} the Waystone says (empty: any)" };
            _totals[i].TextChanged += (_, _) => ShowSummary();
            total.Children.Add(_totals[i]);
            total.Children.Add(new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("OnSurfaceMuted"), Margin = new Thickness(4, 0, 0, 0) });
            Grid.SetRow(name, i);
            Grid.SetRow(hits, i);
            Grid.SetColumn(hits, 1);
            Grid.SetRow(total, i);
            Grid.SetColumn(total, 2);
            PoolsGrid.Children.Add(name);
            PoolsGrid.Children.Add(hits);
            PoolsGrid.Children.Add(total);
        }
        ShowHits();
    }

    void ShowHits()
    {
        for (var i = 0; i < _hits.Length; i++) _hitTexts[i].Text = _hits[i] == 0 ? "any" : _hits[i] == 1 ? "1 hit" : $"{_hits[i]} hits";
        ShowSummary();
    }

    /// <summary>
    /// The kind's lines: his lines first ("Common", T153), then the rest of its pool ("Uncommon", folded), each split into prefixes and suffixes. A ticked line
    /// is asked for; a line with a number takes a least roll (empty: any roll).
    /// CLAUDE-CHOICE(buy-uncommon-folded): the uncommon lines are folded under their heading until opened, the common ones always open | IMPLIES: a kind
    /// opens with only his lines in sight; a ticked uncommon line keeps the section open.
    /// CLAUDE-CHOICE(buy-ticks-per-kind): a line ticked on one kind stays ticked on another that has it (the 25 of any tablet) | IMPLIES: Waystones found,
    /// ticked on Breach, is still asked after switching to Ritual.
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
        LinesPanel.Children.Add(new TextBlock { Text = "COMMON LINES", Style = (Style)FindResource("SectionLabel") });
        LinesPanel.Children.Add(new TextBlock { Text = "The lines the tablet pricer counts (your T153 list).", Style = (Style)FindResource("SmallText"), Margin = new Thickness(0, 2, 0, 6) });
        AddLines(LinesPanel, common);
        var head = new ToggleButton { Margin = new Thickness(0, 10, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 4, 12, 4),
            IsChecked = _uncommonOpen || uncommon.Any(l => _ticked.Contains(l.Key)), FontSize = (double)FindResource("LabelSm"), FontWeight = FontWeights.SemiBold };
        var body = new StackPanel();
        AddLines(body, uncommon);
        void Fold() { body.Visibility = head.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; head.Content = $"{(head.IsChecked == true ? "\u25BE" : "\u25B8")}  UNCOMMON LINES ({uncommon.Count})"; }
        head.Checked += (_, _) => { _uncommonOpen = true; Fold(); };
        head.Unchecked += (_, _) => { _uncommonOpen = false; Fold(); };
        Fold();
        LinesPanel.Children.Add(head);
        LinesPanel.Children.Add(body);
    }

    void AddLines(Panel to, IReadOnlyList<TabletPoolLine> lines)
    {
        foreach (var (words, side) in new[] { ("Prefixes", true), ("Suffixes", false) })
        {
            var some = lines.Where(l => l.Prefix == side).ToList();
            if (some.Count == 0) continue;
            to.Children.Add(new TextBlock { Text = words, Foreground = Brush("OnSurfaceFaint"), FontSize = (double)FindResource("LabelSm"), Margin = new Thickness(0, 6, 0, 4) });
            foreach (var line in some) to.Children.Add(LineRow(line));
        }
    }

    FrameworkElement LineRow(TabletPoolLine line)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5), MinHeight = 30 }; // rows with and without a number box alike
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new TextBlock { Text = AsListed(line.Words), TextWrapping = TextWrapping.Wrap };
        if (line.Hypothesis) words.Inlines.Add(new System.Windows.Documents.Run("  ?") { Foreground = Brush("OnSurfaceFaint") });
        var tick = new CheckBox { Content = words, IsChecked = _ticked.Contains(line.Key), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = line.Hypothesis ? "The game's files do not word this line; it is matched to the trade site's line by its meaning, not checked on a listing yet." : null };
        tick.Checked += (_, _) => { _ticked.Add(line.Key); ShowSummary(); };
        tick.Unchecked += (_, _) => { _ticked.Remove(line.Key); ShowSummary(); };
        grid.Children.Add(tick);
        TextBox? min = null;
        if (line.HasNumber)
        {
            min = new TextBox { Width = 52, Margin = new Thickness(8, 0, 0, 0), Style = (Style)FindResource("NumberBox"), VerticalAlignment = VerticalAlignment.Center,
                Text = _mins.GetValueOrDefault(line.Key, ""),
                ToolTip = line.Reduced ? $"At least this much reduced ({-line.Worst}-{-line.Best}); empty: any roll" : $"At least this roll ({line.Worst}-{line.Best}); empty: any roll" };
            min.TextChanged += (_, _) => { if (min.Text.Length > 0 && tick.IsChecked != true) tick.IsChecked = true; ShowSummary(); };
            Grid.SetColumn(min, 1);
            grid.Children.Add(min);
        }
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

    WaystoneBuyAsk WaystoneAsk() => new(_tier, Picked(WayRarity), Picked(WayCorrupted), [.. _hits], [.. _totals.Select(t => Number(t.Text) ?? 0)]);

    /// <summary>The tablet search: its kind's base, the rarity, full uses or any, and each ticked line of the kind (at its least roll when one is given).</summary>
    TabletAsk TabletAskNow()
    {
        var parts = new List<string>();
        foreach (var (key, (tick, min, line)) in _lines.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (tick.IsChecked != true) continue;
            parts.Add(min is not null && Number(min.Text) is { } n ? key + ":" + (line.Reduced ? -n : n).ToString(CultureInfo.InvariantCulture) : key);
        }
        return new TabletAsk(TabletPool.BaseOf(_kind), Picked(TabRarity), "", FullUses.IsChecked == true ? TabletStats.Full : 0, string.Join(";", parts));
    }

    static string Picked(Panel pills) => pills.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "";

    void ShowSummary()
    {
        if (!_ready || AskSummary is null) return;
        if (!Tablets)
        {
            var asks = WaystonePools.All.Select((p, i) => (p, i)).Where(x => _hits[x.i] > 0 || Number(_totals[x.i].Text) is not null)
                .Select(x => x.p.Short + (_hits[x.i] > 0 ? $" {_hits[x.i]}+ hit{(_hits[x.i] == 1 ? "" : "s")}" : "") + (Number(_totals[x.i].Text) is { } t ? $" (+{t}%)" : "")).ToList();
            AskSummary.Text = $"Tier {_tier}+ Waystones" + (asks.Count == 0 ? ", any pools." : ": " + string.Join(", ", asks) + ".");
        }
        else
        {
            var n = _lines.Values.Count(x => x.Tick.IsChecked == true);
            AskSummary.Text = $"{_kind} Tablets{(FullUses.IsChecked == true ? ", full uses" : "")}: {(n == 0 ? "any lines." : n == 1 ? "the ticked line." : $"all {n} ticked lines.")}";
        }
    }

    void What_Checked(object sender, RoutedEventArgs e)
    {
        if (WaystonePanel is null || TabletPanel is null) return;
        WaystonePanel.Visibility = Tablets ? Visibility.Collapsed : Visibility.Visible;
        TabletPanel.Visibility = Tablets ? Visibility.Visible : Visibility.Collapsed;
        AskScroll.ScrollToTop();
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
        MoreButton.IsEnabled = OpenButton.IsEnabled = false;
        ResultNote.Text = "Searching the trade site ...";
        try
        {
            if (Tablets)
            {
                var ask = TabletAskNow();
                _asked = AskedIds(ask);
                _result = _host.Test ? CheckResult(_host.Buyer.TabletQuery(ask), l => !TabletStats.IsSpent(l.Item) && HasLines(l, ask)) : await _host.Buyer.TabletsAsync(ask, cts.Token);
                _resultIsTablets = true;
            }
            else
            {
                var ask = WaystoneAsk();
                _result = _host.Test ? CheckResult(_host.Buyer.WaystoneQuery(ask), l => MapBuyer.HasHits(l.Item, ask.Hits)) : await _host.Buyer.WaystonesAsync(ask, cts.Token);
                _resultIsTablets = false;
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

    /// <summary>Every trade id that counts as one of the asked lines (the site words some lines two ways: an Overseer tablet's additional Shrine ...).</summary>
    HashSet<string> AskedIds(TabletAsk ask) =>
        ask.Lines.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':')[0])
            .SelectMany(k => _host!.Alike(k).Select(id => id[(id.IndexOf('.') + 1)..]).Append(k)).ToHashSet(StringComparer.Ordinal);

    /// <summary>The fixture's own filter in a check run: every asked line there, at its least roll.</summary>
    bool HasLines(Listing l, TabletAsk ask)
    {
        if (l.Item.BaseType != ask.Type && l.Item.TypeLine != ask.Type) return false;
        foreach (var part in ask.Lines.Split(';', StringSplitOptions.RemoveEmptyEntries))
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
        if (_resultIsTablets) TabletGrid.ItemsSource = r.Listings.Select(l => TabletRow.Of(l, _host.Buyer.Ex(l), _asked, this)).ToList();
        else WaystoneGrid.ItemsSource = r.Listings.Select(l => WaystoneRow.Of(l, _host.Buyer.Ex(l), this)).ToList();
        ResultTitle.Text = _resultIsTablets ? "Tablets listed" : "Waystones listed";
        ResultCount.Text = $"{r.Search.Total:N0} listed - {r.Listings.Count} shown";
        ResultNote.Text = (r.Dropped ? "The trade site found the pool counts too complex, so this search asked without them and the hits are counted here: fewer may show than are listed. " : "")
                          + $"The {r.Fetched} cheapest fetched{(r.Listings.Count < r.Fetched ? $", {r.Fetched - r.Listings.Count} left out ({(_resultIsTablets ? "yours, or some uses spent" : "yours, or short of the hits")})" : "")}. "
                          + "A column's header sorts by it; Open on Item search to buy.";
        MoreButton.IsEnabled = !_host.Test && r.Fetched < r.Search.Ids.Count;
        OpenButton.IsEnabled = r.Search.Id.Length > 0 && !_host.Test;
    }

    internal Brush Brush(string key) => (Brush)FindResource(key);

    internal string Asked(Listing l, double? ex) =>
        l.Price is { } p ? $"{p.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {Engine.PriceWord(p.Currency)}" : _host?.Format(ex) ?? "-";

    internal Brush RarityBrush(string rarity) => Brush(rarity switch { "Magic" => "RarityMagic", "Rare" => "RarityRare", "Unique" => "RarityUnique", _ => "RarityNormal" });
}

/// <summary>One Waystone listing as the page shows it.</summary>
public sealed class WaystoneRow
{
    public required string Asked { get; init; }
    public double SortEx { get; init; }
    public required string Name { get; init; }
    public required Brush NameBrush { get; init; }
    public required string Sub { get; init; }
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

    internal static WaystoneRow Of(Listing l, double? ex, BuyView v)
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
public sealed class TabletRow
{
    public required string Asked { get; init; }
    public double SortEx { get; init; }
    public required string Name { get; init; }
    public required Brush NameBrush { get; init; }
    public required string Sub { get; init; }
    public required IReadOnlyList<TabletLineView> Lines { get; init; }
    public int LitCount { get; init; }

    internal static TabletRow Of(Listing l, double? ex, HashSet<string> asked, BuyView v)
    {
        var item = l.Item;
        var own = item.Mods.Where(m => m.Kind is not ("implicit" or "pseudo") && TabletStats.UsesIn(m.Text) is null).ToList();
        var lines = own.Select(m => asked.Contains(m.StatKey) ? new TabletLineView("\u25CF  " + m.Text, v.Brush("OnSurface"), FontWeights.SemiBold)
            : new TabletLineView("    " + m.Text, v.Brush("OnSurfaceMuted"), FontWeights.Normal)).ToList();
        var uses = TabletStats.UsesOf(item);
        return new TabletRow
        {
            Asked = v.Asked(l, ex), SortEx = ex ?? double.MaxValue,
            Name = item.Name.Length > 0 ? item.Name : item.TypeLine, NameBrush = v.RarityBrush(item.Rarity),
            Sub = $"{item.Rarity}{(uses is { } u ? $" - {u}/{TabletStats.FullUses(item)} uses" : "")}",
            Lines = lines.Count == 0 ? [new TabletLineView("no lines", v.Brush("OnSurfaceFaint"), FontWeights.Normal)] : lines,
            LitCount = own.Count(m => asked.Contains(m.StatKey)),
        };
    }
}
