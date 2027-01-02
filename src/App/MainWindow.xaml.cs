using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>The side app (Dillon 12-05 20:25: "I think the app on the side works best"): the header, your public tabs, the crafting bases, settings.</summary>
public partial class MainWindow : Window
{
    readonly Engine _e = new();
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Dictionary<string, BitmapImage> _icons = [];
    List<StashTab> _tabs = [];
    CancellationTokenSource? _work;
    DateTime _lastRatesCheck = DateTime.UtcNow;

    // The theme's gold (Theme/Tokens.xaml "Gold", the design's exalted #D9C08A), so the code's gold and the XAML's are one (review of screen 0, finding 8).
    static readonly SolidColorBrush Gold = Frozen(0xD9, 0xC0, 0x8A);
    // The stash grid's own colours are the design's now (the tokens and the Stash tabs page's resources - StashRes).

    /// <summary>Set by --snapshot: draw the window off-screen into this PNG, then close (for checking the window without showing it).</summary>
    public string? SnapshotPath { get; init; }
    /// <summary>Set by --sample: fill a tab with live trade listings so the grid can be checked without an account.</summary>
    public bool SampleTab { get; init; }
    /// <summary>Set by --page: open this page first (0 price check, 1 stash tabs, 2 crafting bases - refreshed, 3 live search, 4 price monitor, 5 compendium,
    /// 6 settings - the pop-up the header's cog opens, its tab hidden, 7 loot filter), for checking each page's picture.</summary>
    public int? StartPage { get; init; }
    /// <summary>Set by --copy: price this file's text as if it had been copied in the game (for checking the price check page).</summary>
    public string? CopyFile { get; init; }
    /// <summary>Set by --shot: a picture of the window as the screen shows it, the browser included, ShotAfter seconds after the start; then close.</summary>
    public string? ShotPath { get; init; }
    public int ShotAfter { get; init; } = 20;
    /// <summary>Set for Claude's check runs (--snapshot, --shot, --offscreen): no clipboard listening and no saved live searches started.</summary>
    public bool TestMode { get; init; }

    public MainWindow()
    {
        InitializeComponent();
        SetUpWindowChrome(); // TM19: the app's own title bar and rounded corners (MainWindow.Chrome.cs)
        SetUpFullScreen(); // T97: the Compendium's expander - Esc leaves full screen (MainWindow.FullScreen.cs)
        ShowHeaderFold(); // round 99: the price tiles folded into a thin line when he left them so (MainWindow.HeaderFold.cs)
        Backdrop.Held = _e.Settings.PerformanceMode; // TM18: Performance mode holds the aurora still (settings.json is read by the engine before this)
        FillMonitorIntervals();
        WatchGameMods(); // the game's modifier groups, when they come in (MainWindow.GameGroups.cs)
        Log.Line += line => Dispatcher.BeginInvoke(() => StatusText.Text = line.Length > 11 ? line[11..] : line);
        _tick.Tick += (_, _) => Tick();
        Loaded += async (_, _) => await StartAsync();
        Loaded += (_, _) => { try { StartUpdates(); } catch (Exception ex) { Log.Error("updates", "the Update button did not start", ex); } }; // round 92 (MainWindow.Updates.cs)
        ContentRendered += (_, _) => StartPreload(); // the load at start, once the window has shown (MainWindow.Preload.cs)
        Loaded += (_, _) => { try { AddCampaignToggle(); } catch (Exception ex) { Log.Error("campaign mode", "the Campaign mode switch was not added or campaign mode did not start", ex); } }; // after the app's start (MainWindow.Header.cs)
        // The price monitors run only while the app is open; each one's on or off stays as saved (MainWindow.Monitor.cs).
        Closed += (_, _) => _monitors?.StopAll();
    }

    async Task StartAsync()
    {
        try
        {
            await _e.StartAsync(new Progress<string>(s => StatusText.Text = s));
            if (!TestMode) _ = PoE2PriceTool.GameFiles.ModWeights.StartAsync(); // poe2db's weights read again in the background when over 7 days old; never in a check run
            SkillTree.TreeStore.StartAtAppStart(TestMode); // T93: GGG's passive tree looked for on GitHub (a check run only with POE2PT_TREE_GITHUB)
            FillSettings();
            ShowPricesIn();
            StartFilterPage(); // the Loot filter page (MainWindow.Filter.cs); it opens his filter when it is first shown
            StartBuyPage(); // the Buy maps page (MainWindow.BuyPage.cs); it searches only when he presses Search
            ShowHeader();
            RefreshTrackedUniques(); // Headhunter and Mageblood: this hour's searches (MainWindow.Header.cs)
            ShowThreshold();
            ShowJudge();
            StatusText.Text = $"Ready. {_e.Rates.All.Count} exchange prices for {_e.Settings.League}.";
            _tick.Start();
            if (SampleTab) await LoadSampleAsync();
            if (TestMode) LoadStashFixture(); // check runs only, with POE2PT_STASH_FIXTURE set (stash-check-fixture, the stash members)
            if (TestMode) WaystonePageCheck(); // check runs only, with POE2PT_WAYSTONE_PAGE set (MainWindow.WaystonePage.cs)
            if (TestMode) NetWorthCheck(); // check runs only, with POE2PT_NET_WORTH set (MainWindow.NetWorth.cs)
            if (CopyFile != null) await CopiedTextAsync(await File.ReadAllTextAsync(CopyFile));
            if (SnapshotPath == null) StartLive();
            if (SnapshotPath == null) StartMonitors();
            // round 76 / round 80: the Waystone table filled and the tablet table's used cells refreshed in the background; never in a check run; round 99:
            // each only while its Settings switch is on (MainWindow.WaystonePage.cs)
            ApplyBackgroundTables();
            if (StartPage is { } page)
            {
                ShowPageNumber(page);
                // Not in a check run (TestMode): a refresh prices every base with trade searches (12-06: a check run of page 2 tried it, stopped only by the
                // shut proxy).
                if (page == 2 && !TestMode) await RefreshBasesAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error("app", "the window's start stopped part-way", ex); // T 12-06: was only a status line, which the next log line hides
            StatusText.Text = "Start failed: " + ex.Message;
        }
        if (SnapshotPath != null) await SnapshotAsync(SnapshotPath);
        if (ShotPath != null)
        {
            await Task.Delay(TimeSpan.FromSeconds(ShotAfter));
            Shot(ShotPath);
            Close();
        }
    }

    void Tick()
    {
        GuardText.Text = string.Join("    ", _e.Guard.Status()
            .Where(p => p.Policy is Policies.Search or Policies.Fetch)
            .OrderBy(p => p.Policy)
            .Select(p =>
            {
                var name = p.Policy == Policies.Search ? "Trade searches" : "Fetches";
                var busiest = p.Rules.OrderByDescending(r => (double)r.Used / r.Allowed).FirstOrDefault();
                var counts = busiest is null ? "" : $" {busiest.Used}/{busiest.Allowed} per {Period(busiest.PeriodSec)}";
                // His 08:28 "I'm looking at the totals in the bottom right. I'm not seeing that we're close to it": a monitor waiting for room on this
                // limit says so here, with when it runs (the first, when several wait); past the monitors' share with none waiting, the share is named
                // (MonitorService.Reserve, monitor-reserve).
                var now = DateTime.UtcNow;
                var waits = _monitors?.Runs.Select(r => r.RoomWait).OfType<RequestGuard.Room>()
                    .Where(w => w.HeldBy?.Policy == p.Policy && w.AtUtc > now).Select(w => w.AtUtc).ToList();
                if (waits is { Count: > 0 }) counts += $" (a monitor waits until {waits.Min().ToLocalTime():HH:mm})";
                else if (busiest is not null && RequestGuard.ShareOf(busiest.Allowed, PoE2PriceTool.Monitoring.MonitorService.Reserve) is var share && busiest.Used >= share)
                    counts += $" (monitors wait above {share})";
                var wait = p.LockedUntilUtc is { } l ? $", LOCKED {(l - DateTime.UtcNow).TotalSeconds:0} s"
                    : p.NextFreeUtc is { } n ? $", next in {(n - DateTime.UtcNow).TotalSeconds:0} s" : "";
                return $"{name}{counts}{wait}{(p.Waiting > 0 ? $", {p.Waiting} waiting" : "")}";
            }));
        // GGG's history adds a finished hour once an hour: look for one every 10 minutes.
        if (DateTime.UtcNow - _lastRatesCheck > TimeSpan.FromMinutes(10))
        {
            _lastRatesCheck = DateTime.UtcNow;
            _ = RefreshHeaderAsync(quiet: true);
        }
    }

    async Task CheckLeaguesAsync(bool force)
    {
        try
        {
            await _e.RefreshLeaguesAsync(force);
            LeagueBox.ItemsSource = _e.Leagues;
            ShowHeader();
        }
        catch (Exception ex)
        {
            StatusText.Text = "League list not refreshed: " + ex.Message;
        }
    }

    async void RefreshLeagues_Click(object sender, RoutedEventArgs args)
    {
        await CheckLeaguesAsync(force: true);
        SettingsNote.Text = $"Leagues on the trade site: {string.Join(", ", _e.Leagues)}";
    }

    static string Period(int s) => s >= 3600 ? $"{s / 3600} h" : s >= 60 ? $"{s / 60} min" : $"{s} s";

    // ---------- the header ----------

    /// <summary>A header tile: the price, the market it is cheapest in (Cheapest, on the top line) and one row per paying market (Rows).</summary>
    sealed record HeaderTile(string Name, string Price, string Note, string Tip, string Cheapest, IReadOnlyList<MarketRow> Rows)
    {
        /// <summary>The big figure as the switch above "Prices in" shows it, its words swapped for pictures (InView, MainWindow.Header.cs): "0.0861",
        /// "1 = 11.6" or "3 = 35"; Price when not set.</summary>
        public string Figure { get; init; } = "";
        /// <summary>The picture before the figure (a currency's name, for a trade: "Divine Orb"), "" for none.</summary>
        public string LeadArt { get; init; } = "";
        /// <summary>The picture after the figure: the currency the price is in, or the item for a trade; "" for none.</summary>
        public string TrailArt { get; init; } = "";
        public string Shown => Figure.Length > 0 ? Figure : Price;
        /// <summary>The change since the last pull, on the name line's right ("▲ 2.8%"; TrendOf, MainWindow.Header.cs); "" when there is none to show.</summary>
        public string Change { get; init; } = "";
        public Brush? ChangeColour { get; init; }
        /// <summary>The currency the figure is in ("chaos"): the price history pop-up shows the same (WithTrend sets it).</summary>
        public string Currency { get; init; } = "exalted";
    }

    /// <summary>One paying market under a header tile: its ratio ("1 chaos : 6"), one in exalts, how many traded; the cheapest marked.</summary>
    sealed record MarketRow(string Ratio, string Each, string Traded, string Mark, bool IsCheapest)
    {
        /// <summary>UPT4 (Dillon 12-06: "I think UPT4 is the best one in terms of laying out the different ratios"): the market currency's picture (its
        /// name, "Chaos Orb"), the ratio with the picture in place of its word ("1.44 : 1"), the amount traded ("296"), one's price as a bare number in
        /// the currency of the tile's big figure ("0.115"), whether it is the market the big price comes from (IsMain), whether its price is the
        /// yellow one (IsBusiest: the most units traded, UL15-4) and whether it wears the aurora (IsLit: the cheapest market, MarketRows).</summary>
        public string Art { get; init; } = "";
        public string RatioShown { get; init; } = "";
        public string TradedShown { get; init; } = "";
        public string EachShown { get; init; } = "";
        public bool IsMain { get; init; }
        public bool IsBusiest { get; init; }
        public bool IsLit { get; init; }
        /// <summary>The market's currency ("chaos"), for the check runs' header line.</summary>
        public string Via { get; init; } = "";
        /// <summary>Round 104: in the ratio's place, how much more or less one sells for in this market than in the selected one ("+1.8%"; the
        /// selected one's own row reads "selected"), its colour and its tooltip (MarketRows, market-percent).</summary>
        public string PercentShown { get; init; } = "";
        public Brush? PercentColour { get; init; }
        public string PercentTip { get; init; } = "";
    }

    void ShowHeader()
    {
        // The set of top prices showing (Dillon 12-06 07:41: "little arrows beside hidden rights, like a left and a right one, then it would just shuffle
        // to the next set"; MainWindow.Header.cs).
        var items = _e.Header.Current.Items;
        var tiles = items.Select(name =>
        {
            var r = _e.Rates.ByName(name);
            return r is null
                ? new HeaderTile(name, "no trades", "", "No Currency Exchange trades of it in the last 24 hours", "", [])
                : r.Id == CurrencyRates.DivineId ? DivineTile(r, name)
                : new HeaderTile(name, TilePrice(r), ExaltNote(r), RateTip(r), CheapestLine(r), MarketRows(r));
        }).ToList();
        // Round 48: the Divine Orb's tile is no longer added at the end when the set showing does not tick it (it was CLAUDE-CHOICE(divine-tile-once),
        // mine). Dillon 12-15 15:57 UTC: "can we figure out a easy way to show div and exalt prices at the set currency right now im wasting space on it
        // in the bar and I dont want to be" - the title bar's quick rates (ShowQuickRates) now always show the divine, so a set without it ticked has
        // no Divine Orb tile; a set that ticks it shows it where he put it, as before.
        HeaderItems.ItemsSource = tiles.Select(InView).ToList(); // the switch above "Prices in": Price, Per <currency> or Ratio (MainWindow.Header.cs)
        ShowQuickRates(); // round 48: the other two currencies in the title bar, in the same way (MainWindow.Header.cs)
        ShowTrackedUniques(); // round 52: Headhunter and Mageblood beside them
        ShowNetWorth(); // round 96: the Stash tabs page's Net worth card at the new rates (MainWindow.NetWorth.cs)
        if (TestMode)
        {
            var shown = items.Select(n => (n, _e.Rates.ByName(n))).Where(t => t.Item2 is not null).Select(t => (t.n, t.Item2!)).ToList();
            LogHeaderRows(shown);
            LogHeaderTrend(HeaderItems.ItemsSource as IEnumerable<HeaderTile> ?? []);
            OpenHistoryForCheck(HeaderItems.ItemsSource as IEnumerable<HeaderTile> ?? []); // POE2PT_HISTORY_OPEN (MainWindow.PriceHistory.cs)
        }
        ShowHeaderSet();
        HeaderAsOf.Text = _e.Rates.AsOfUtc == default ? "" : $"as of {_e.Rates.AsOfUtc.ToLocalTime():HH:mm}, hourly";
        ShowLeague();
    }

    /// <summary>
    /// The league at the top right of the header, beside the cog (Dillon 12-06 03:26: "I would love to add what the selected league is in the top right
    /// as well in the header"); shown again whenever the header is, and the moment a new league is saved.
    /// CLAUDE-CHOICE(league-not-listed): a league the trade site does not list reads "name (not listed)", its tooltip saying to pick one in Settings (the
    /// warning the header's "as of" line carried before).
    /// </summary>
    void ShowLeague()
    {
        var listed = _e.LeagueListed;
        HeaderLeague.Text = _e.Settings.League + (listed ? "" : " (not listed)");
        HeaderLeague.ToolTip = listed
            ? "The league every price is for (change it in Settings, the cog)"
            : "NOT on the trade site's list - pick the league in Settings (the cog)";
    }

    /// <summary>The header's cog opens the Settings page (Dillon 12-06 03:26: "I'd love to move the settings to the top right, just as a little cog.").
    /// CLAUDE-CHOICE(cog-opens-only): the cog always opens Settings; since the pop-up (mock-up 08) he leaves it by Cancel, the X, Escape or Save.</summary>
    void SettingsCog_Click(object sender, RoutedEventArgs args) => OpenSettings();

    /// <summary>Where a header price comes from: the market it trades most in (or a much cheaper one that trades nearly as much; CurrencyRates.Measure,
    /// rate-busiest-market), and what each market it trades in charges.</summary>
    string RateTip(Rate r)
    {
        var lines = new List<string>
        {
            $"{PriceOf(r, r.Ex)} each ({r.Ex:0.####} exalted), from the {r.Via} market, " +
            (r.Id == CurrencyRates.DivineId ? "" : r.Markets.Count == 0 || r.Markets[0].Via == r.Via ? "where most of it trades: " : "where one costs under half as much and nearly as many trade: ") +
            $"{r.Units:#,0} traded in the {HoursWord(r.Hours)} to {r.AsOfUtc.ToLocalTime():HH:mm}",
            "(GGG's Currency Exchange history)",
        };
        if (r.Hours > CurrencyRates.WindowHours) lines.Add($"No trade of it in the last {CurrencyRates.WindowHours} hours: priced from the last {r.Hours}.");
        if (r.Markets.Count > 0)
        {
            // The totals beside each market (Dillon 12-06 01:21: "you see the trades are being done at like 7 Chaos for 42 collarbones").
            lines.Add("What each market charges, by its newest trades (10 or more, 6 hours back at most):");
            lines.AddRange(r.Markets.Select(m =>
                $"   bought with {m.Via}: {PriceOf(r, m.Ex)} each ({m.Units:#,0} traded for {Amount(m.Paid)} {CurrencyRates.Word(m.Via)} in the last {HoursWord(m.Hours)}, {m.Ratio}" +
                $"{(m.Traded > m.Units ? $"; {m.Traded:#,0} in all {Math.Max(CurrencyRates.WindowHours, m.Hours)}" : "")})"));
        }
        if (ExaltNote(r) != "") lines.Add("The small figure is the exalted market's price, when it is 20% or more away from the main one.");
        return string.Join("\n", lines);
    }

    static string HoursWord(int n) => n == 1 ? "hour" : $"{n} hours";

    static string Amount(double v) => v.ToString(v >= 100 ? "#,0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);

    /// <summary>The tile's top line: the market where one costs the fewest exalts (Dillon 12-06 01:21: "is it cheapest in Exalts, Chaos, or Divines?").</summary>
    static string CheapestLine(Rate r) => r.Cheapest is { } c ? $"cheapest paying {CurrencyRates.PayingName(c.Via)}" : "";

    /// <summary>
    /// The tile's rows: exalted, chaos and divine markets in that order (an item's own currency left out), each with its ratio, one in
    /// the chosen currency ("Prices in") and how many traded; a market with nothing traded shows "-".
    /// CLAUDE-CHOICE(market-each-in-ex): the three rows' prices are in one currency, so they compare side by side - since his 12-06 07:21 "it would
    /// shuffle it for like the whole tool, not just for like the top bar", the currency "Prices in" chose (Engine.Format; it was always exalts); a tile
    /// of that currency itself (the Divine Orb in Divine) has its rows in exalts (PriceOf).
    /// The aurora (IsLit) sits on the cheapest market's row, and the yellow price on the row with the most units traded (IsBusiest) - Dillon 12-07
    /// 06:5x UTC: "I think the one that's the Aurora should be the one that is the cheapest.", then 07:18 UTC: "swap the yellow price, and the Aurora
    /// row just so that it's like Aurora's cheapest and then yellow is highest volume trades."
    /// CLAUDE-CHOICE(header-yellow-busiest-units): the yellow price is on the row whose market traded the most units in the window (a flag of its own,
    /// IsBusiest), not on the big figure's market (IsMain) - UL15-4, 12-07: the Divine Orb is priced from its exalted market only (CurrencyRates,
    /// "poe.ninja's divine"), so its yellow sat on the exalted row (1,274 traded) while the chaos row traded 29,929; two rows with the same units: the
    /// big figure's market when it is one of them (as CurrencyRates.Measure picks it), else the first in the rows' order (exalted, chaos, divine); a
    /// tile none of whose rows traded has no yellow | IMPLIES: the big figure and the market behind it stay as they were (his words name the yellow
    /// only), so on the Divine Orb's tile the yellow price is no longer the big figure's market; on every other tile whose busiest market is its big
    /// figure's nothing moves; a tile priced from none of its rows' markets (an Exalted Orb tile, if a set holds one) now has its yellow on its busiest
    /// row, where it had none.
    /// CLAUDE-CHOICE(header-aurora-no-cheapest): a tile none of whose rows is the cheapest (no market with a trade and a price, or the cheapest is a
    /// market not shown as a row) keeps the aurora on the row with the most units traded, where the yellow price is too; a tile with no trades at all
    /// ("no trades") has no rows, as today | IMPLIES: such a tile's aurora means "where most of it trades", not "cheapest".
    /// </summary>
    IReadOnlyList<MarketRow> MarketRows(Rate r)
    {
        var cheapest = r.Cheapest;
        var self = r.Id switch
        {
            CurrencyRates.ExaltedId => "exalted",
            CurrencyRates.ChaosId => "chaos",
            CurrencyRates.DivineId => "divine",
            _ => "",
        };
        var unit = TileUnit(r); // the rows' bare prices are in the big figure's currency (MainWindow.Header.cs, rows-in-figure-unit)
        var busiest = BusiestRowMarket(r, self);
        var rows = CurrencyRates.Paying.Where(via => via != self).Select(via => r.Market(via) is { } m
                ? new MarketRow(m.Ratio, PriceOf(r, m.Ex), $"{m.Traded:#,0} traded", ReferenceEquals(m, cheapest) ? "cheapest" : "", ReferenceEquals(m, cheapest))
                {
                    Art = CurrencyArt(via), RatioShown = BareRatio(m.Ratio, via), TradedShown = $"{m.Traded:#,0}",
                    EachShown = unit is { } u && double.IsFinite(m.Ex) ? Figure(m.Ex / u.Ex) : "-", IsMain = m.Via == r.Via,
                    IsBusiest = ReferenceEquals(m, busiest), Via = via,
                }
                : new MarketRow($"{CurrencyRates.Word(via)}: -", "-", "", "", false) { Art = CurrencyArt(via), RatioShown = "-", TradedShown = "", EachShown = "-", Via = via })
            .ToList();
        var anyCheapest = rows.Any(row => row.IsCheapest);
        return WithPercents(r, rows.Select(row => row with { IsLit = anyCheapest ? row.IsCheapest : row.IsBusiest }).ToList(), unit?.Currency, busiest?.Via);
    }

    /// <summary>
    /// Round 104: each row's percent against the selected market, in the ratio's place. Dillon 12-22 01:31 UTC: "also this image instead of this ratio
    /// telling you relative price can we get a percent cheaper etc for it", then 01:32 UTC: "based on whichever you have selected. so its like i have
    /// chaos selected and then the div one says you make x% more selling in div". "Selected" as he used it of "Prices in" on 12-15 15:57 UTC ("So like if
    /// I have chaos selected, it should show me exalt, divine").
    /// CLAUDE-CHOICE(market-percent): a row's percent is (its one-in-exalts / the selected row's one-in-exalts - 1), at the exchange's rates now: "+1.8%"
    /// in green where one sells for more than in the selected currency, "-16%" in red where for less, "0%" muted within 0.05%; one decimal under 10%, none
    /// above; the selected currency's own row reads "selected"; the ratio stays in the tile's tooltip | IMPLIES: the green row is the dearer one to buy
    /// in (the aurora still marks the cheapest).
    /// CLAUDE-CHOICE(market-percent-fallback): a tile with no row of the selected currency (that currency's own tile) or no trade in it measures against
    /// the row of the big figure's currency, else the busiest row; that row reads "base" (not "selected") and the tooltips name it; with none of those
    /// every row reads "-" | IMPLIES: the Chaos Orb's tile in chaos compares its divine row with its exalted one, which reads "base".
    /// </summary>
    IReadOnlyList<MarketRow> WithPercents(Rate r, List<MarketRow> rows, string? unitCurrency, string? busiestVia)
    {
        var chosen = _e.ExPer(_e.PricesIn) is null ? "exalted" : _e.PricesIn;
        double? ExOf(string? via) => via is null ? null : r.Market(via) is { } m && rows.Any(x => x.Via == via && x.TradedShown != "") && m.Ex > 0 && double.IsFinite(m.Ex) ? m.Ex : null;
        var baseVia = ExOf(chosen) is not null ? chosen : ExOf(unitCurrency) is not null ? unitCurrency : ExOf(busiestVia) is not null ? busiestVia : null;
        if (baseVia is null || ExOf(baseVia) is not { } baseEx)
            return rows.Select(x => x with { PercentShown = "-", PercentColour = (Brush)FindResource("OnSurfaceMuted"), PercentTip = "No market of this tile to measure the others against." }).ToList();
        var baseName = CurrencyRates.Word(baseVia);
        var how = baseVia == chosen ? "selected" : "measured against";
        var why = baseVia == chosen ? "the currency selected in Prices in" : "the market the others are measured against (this tile has no trade paying the currency selected in Prices in)";
        return rows.Select(x =>
        {
            if (x.Via == baseVia)
                return x with { PercentShown = baseVia == chosen ? "selected" : "base", PercentColour = (Brush)FindResource("OnSurfaceMuted"), PercentTip = $"Paying {baseName}: {why}. The other rows say how much more or less one sells for in their currency." };
            if (ExOf(x.Via) is not { } ex) return x with { PercentShown = "-", PercentColour = (Brush)FindResource("OnSurfaceMuted"), PercentTip = $"No trades paying {CurrencyRates.Word(x.Via)}." };
            var p = (ex / baseEx - 1) * 100;
            var flat = Math.Abs(p) < 0.05;
            var text = flat ? "0%" : (p > 0 ? "+" : "-") + Math.Abs(p).ToString(Math.Abs(p) < 10 ? "0.0" : "#,0", CultureInfo.InvariantCulture) + "%";
            var word = CurrencyRates.Word(x.Via);
            var tip = flat ? $"Selling it for {word} makes the same as selling it for {baseName}."
                : p > 0 ? $"Selling it for {word} makes {text[1..]} more than selling it for {baseName} ({how}); buying it with {word} costs {text[1..]} more."
                : $"Selling it for {word} makes {text[1..]} less than selling it for {baseName} ({how}); buying it with {word} costs {text[1..]} less.";
            return x with { PercentShown = text, PercentColour = (Brush)FindResource(flat ? "OnSurfaceMuted" : p > 0 ? "VerdictBetter" : "VerdictWorse"), PercentTip = tip + " (At the exchange's rates now.)" };
        }).ToList();
    }

    /// <summary>The market of a tile's rows that traded the most units (header-yellow-busiest-units): on a tie the big figure's market when it is one of
    /// them, else the first in the rows' order; none when no row's market traded.</summary>
    static MarketPrice? BusiestRowMarket(Rate r, string self)
    {
        MarketPrice? busiest = null;
        foreach (var via in CurrencyRates.Paying.Where(via => via != self))
            if (r.Market(via) is { Units: > 0 } m
                && (busiest is null || m.Traded > busiest.Traded || (m.Traded == busiest.Traded && m.Via == r.Via && busiest.Via != r.Via)))
                busiest = m;
        return busiest;
    }

    string _headerRowsLogged = "";

    /// <summary>
    /// Claude's check runs only (UL15-4): for every tile, the row with the yellow price and the row with the most units traded, the aurora's row and
    /// the cheapest market - each pair SAME or DIFFERENT; logged when it changes. The most units and the cheapest are worked here from the rate's
    /// markets, apart from the rows' flags.
    /// </summary>
    /// <summary>Check runs only (TestMode): each tile's change since the last pull and its tooltip's first line, logged once per change ("HEADER TREND:").</summary>
    void LogHeaderTrend(IEnumerable<HeaderTile> tiles)
    {
        var lines = tiles.Select(t => $"{t.Name}: {(t.Change.Length > 0 ? t.Change : "none")} - {t.Tip.Split('\n')[0]}").ToList();
        var line = string.Join(" | ", lines);
        if (line == _headerTrendLogged) return;
        _headerTrendLogged = line;
        Log.Info($"HEADER TREND: last pull {(_e.PreviousRates.AsOfUtc == default ? "none" : _e.PreviousRates.AsOfUtc.ToLocalTime().ToString("HH:mm"))}, now {_e.Rates.AsOfUtc.ToLocalTime():HH:mm}");
        foreach (var l in lines) Log.Info("HEADER TREND: " + l);
    }

    string _headerTrendLogged = "";

    void LogHeaderRows(IEnumerable<(string Name, Rate Rate)> tiles)
    {
        var lines = new List<string>();
        foreach (var (name, r) in tiles)
        {
            var rows = MarketRows(r);
            var yellow = rows.FirstOrDefault(x => x.IsBusiest)?.Via ?? "none";
            var lit = rows.FirstOrDefault(x => x.IsLit)?.Via ?? "none";
            var most = r.Markets.Where(m => m.Traded > 0).OrderByDescending(m => m.Traded).FirstOrDefault();
            var mostVia = most is null ? "none" : most.Via + $" ({most.Traded:#,0})";
            var cheapest = r.Cheapest?.Via ?? "none";
            lines.Add($"{name}: yellow {yellow}, most units {mostVia} - {(yellow == (most?.Via ?? "none") ? "SAME" : "DIFFERENT")}; aurora {lit}, " +
                      $"cheapest {cheapest} - {(lit == cheapest ? "SAME" : "DIFFERENT")}; big figure from {r.Via}; percents " +
                      string.Join(", ", rows.Select(x => $"{x.Via} {x.PercentShown} (each {x.EachShown})")));
        }
        var line = string.Join(" | ", lines);
        if (line == _headerRowsLogged) return;
        _headerRowsLogged = line;
        foreach (var l in lines) Log.Info("HEADER ROWS: " + l);
    }

    /// <summary>
    /// The exalted market's price beside the main one when they are 20% or more apart.
    /// CLAUDE-CHOICE(exalt-note): on 12-05 six of the seven header items were priced from the divine market, which charged 1.5 to 8 times
    /// the exalted market (a Greater Orb of Augmentation 1 ex against 0.13 ex paying exalts); at least 10 traded there in the window, so
    /// one odd trade is not shown.
    /// </summary>
    string ExaltNote(Rate r)
    {
        if (r.Via == "exalted" || r.Markets.FirstOrDefault(m => m.Via == "exalted") is not { Units: >= 10 } ex) return "";
        return Math.Abs(ex.Ex - r.Ex) >= 0.2 * r.Ex ? $"{PriceOf(r, ex.Ex)} paying exalts" : "";
    }

    async Task RefreshHeaderAsync(bool quiet = false)
    {
        try
        {
            if (quiet) await CheckLeaguesAsync(force: false); // the league list is kept an hour, so a new league appears within it
            await _e.RefreshRatesAsync(quiet ? null : new Progress<string>(s => StatusText.Text = s));
            // New rates move every converted price, not only the header's: everything on screen is drawn again as "Prices in" draws it (never what he
            // is editing - RedrawPrices).
            RedrawPrices();
            RefreshTrackedUniques();
            if (!quiet) StatusText.Text = "Header refreshed.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Header refresh failed: " + ex.Message;
        }
    }

    async void HeaderRefresh_Click(object sender, RoutedEventArgs args) => await RefreshHeaderAsync();

    // ---------- your public tabs ----------

    /// <summary>
    /// A row of the tabs list (03b): the tab's name, "Normal · 38 items · 3 notable", its total as a price chip, and its own "Price check this tab" (Dillon
    /// 12-06: "there should be a button on the actual row on the left that says price check this tab"); CanPrice grays the button while a job runs.
    /// </summary>
    sealed class TabRow(StashTab tab, string total, Brush totalBrush, bool canPrice, string? asks = null)
    {
        public StashTab Tab => tab;
        public string Title => tab.Name;
        public string Sub =>
            $"{StashTabType(tab)} · {tab.Items.Count} items · " +
            (tab.PricedCount == 0 && tab.Items.Count > 0
                ? "not priced yet"
                : (asks ?? $"{tab.NotableCount} notable") + (tab.PricedCount < tab.Items.Count ? $" · priced {tab.PricedCount}/{tab.Items.Count}" : ""));
        public string Total => total;
        public Brush TotalBrush => totalBrush;
        public string TotalTip => tab.PricedCount == 0 ? "Not priced yet" : $"The {tab.PricedCount} priced items of {tab.Items.Count}, added up";
        public bool CanPrice => canPrice;
        /// <summary>The total's currency picture (StashCurrencyIcon), or null: the chip shows the number alone.</summary>
        public ImageSource? TotalIcon { get; init; }
    }

    /// <summary>The orb pictures of the stash page's price chips, by the currency Format writes a price in ("exalted", "divine", "chaos").</summary>
    readonly Dictionary<string, ImageSource?> _stashCurrencyIcons = [];

    /// <summary>
    /// The orb picture on a stash price chip - 03 draws the currency's icon before the number (the price tool session's round 3, item 8) - from the game's
    /// own art (GameArtImages.ForNameAsync, nothing fetched). Each currency's picture is asked for once, the first time a chip on screen needs it; until it
    /// comes the chip shows the number alone, and the page is drawn again when it arrives (at most three times: exalted, divine, chaos).
    /// </summary>
    ImageSource? StashCurrencyIcon(double ex)
    {
        var unit = _e.FormatUnit(ex);
        if (_stashCurrencyIcons.TryGetValue(unit, out var known)) return known;
        _stashCurrencyIcons[unit] = null;
        _ = LoadStashCurrencyIconAsync(unit, unit switch { "divine" => "Divine Orb", "chaos" => "Chaos Orb", _ => "Exalted Orb" });
        return null;
    }

    async Task LoadStashCurrencyIconAsync(string unit, string name)
    {
        try
        {
            if (await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(name) is not { } picture) return;
            _stashCurrencyIcons[unit] = picture;
            ShowTabs(keepSelection: true);
            ShowNetWorth(); // round 96: the Net worth card's chips too
        }
        catch (Exception ex)
        {
            Log.Warn($"Stash: the {name} picture was not read from the game's art: {ex.Message}");
        }
    }

    /// <summary>
    /// A tab's kind, as the tabs list and the grid's header say it ("Normal", "Quad").
    /// CLAUDE-CHOICE(tab-type-by-size): the public tab reader knows no tab's kind (the trade site lists items, not tabs), so the kind is read from the
    /// grid's size alone - 24 columns "Quad", else "Normal". | IMPLIES: a currency or other special tab reads "Normal" (the mock-up's "Currency" needs the
    /// tab's kind from the site, which the app does not read).
    /// </summary>
    static string StashTabType(StashTab tab) => tab.WaystonePage ? "Waystones" : tab.TabletPage ? "Tablets" : tab.ShopPage ? "Shop" : StashPacked(tab) ? "Special" : tab.Size == 24 ? "Quad" : "Normal"; // round 47: a currency-like tab (stash-special-packed)

    /// <summary>A row of the notable list (03, right): the item's picture ringed in its rarity's colour, its name and base, where it is, how it was
    /// priced, its price; Mark is its corrupted / fractured / crafted sign (the legend's).</summary>
    sealed record NotableRow(StashTab Tab, PricedItem Item, ImageSource? Picture, Brush RarityBrush, Brush RarityText, string Name, string Base,
        string Where, string How, string HowFull, string Price, Brush PriceBrush, string Mark, Brush? MarkBrush)
    {
        /// <summary>The price's currency picture (StashCurrencyIcon), or null: the chip shows the number alone.</summary>
        public ImageSource? PriceIcon { get; init; }

        /// <summary>
        /// The row's name only. A record's own ToString prints every member, the pictures too - and a picture made on another thread (the load at start
        /// makes them off the window's thread) throws when Windows' accessibility asks a list row for its name (his app's log, 12-06 16:54:21: two
        /// "unhandled error on the window's thread", NotableRow.ToString -> BitmapDecoder.ToString).
        /// </summary>
        public override string ToString() => Name;
    }

    /// <summary>The kind as the header and the window before a run say it: "Waystone page", "Tablet page", "Shop tab", "Quad tab".</summary>
    static string StashTabKind(StashTab tab) => tab.WaystonePage ? "Waystone page" : tab.TabletPage ? "Tablet page" : $"{StashTabType(tab)} tab";

    const string LoadTabsText = "Load my public tabs";
    const string PriceTabsText = "Price check the tabs";

    int StashItemCount => _tabs.Sum(t => t.Items.Count);
    int StashPricedCount => _tabs.Sum(t => t.PricedCount);

    /// <summary>
    /// Reads the public tabs without pricing anything. Dillon 12-06 01:26: "If first it like loaded up all of your public stash tabs and without
    /// price checking anything, and then you click price check on it. So it's like load versus check are like two separate things."
    /// CLAUDE-CHOICE(load-stop): the load button shows Stop while it reads too (a split read is several searches), and a load starts every
    /// item unpriced - prices from an earlier load are not carried over.
    /// </summary>
    async void LoadTabs_Click(object sender, RoutedEventArgs args)
    {
        if (_work != null)
        {
            StopWork("the app's \"" + LoadTabsText + "\" button");
            return;
        }
        var account = _e.Settings.AccountName;
        if (string.IsNullOrWhiteSpace(account))
        {
            StatusText.Text = "Set your account name in Settings first.";
            OpenSettings();
            return;
        }
        _work = new CancellationTokenSource();
        StashBusy(LoadTabsButton);
        try
        {
            var read = await _e.Reader.ReadAsync(account, new Progress<string>(s => StatusText.Text = s), _work.Token);
            _tabs = [.. _tabs.Where(t => t.ReadPage), .. read]; // round 60: the pages he read with the mouse stay
            _stashFound = null;
            _waystoneGroup = null;
            ShowTabs();
            if (read.Count > 0) TabList.SelectedItem = (TabList.ItemsSource as IEnumerable<TabRow>)?.FirstOrDefault(r => ReferenceEquals(r.Tab, read[0]));
            StatusText.Text = $"Loaded {read.Sum(t => t.Items.Count)} items in {read.Count} public tabs, not priced yet: press \"{PriceTabsText}\" to price them.";
        }
        catch (OperationCanceledException) when (_work is { IsCancellationRequested: true })
        {
            StatusText.Text = "Loading stopped.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Loading your public tabs failed: " + ex.Message;
            Log.Error("stash", "Loading the public tabs failed: " + ex.Message, ex, new { account, league = _e.Settings.League });
        }
        finally
        {
            _work = null;
            StashIdle();
        }
    }

    /// <summary>"Price check the tabs": every loaded tab, after the window that says what it will search (ConfirmStashPricing).</summary>
    async void PriceTabs_Click(object sender, RoutedEventArgs args)
    {
        if (_work != null)
        {
            StopWork("the app's \"" + PriceTabsText + "\" button");
            return;
        }
        await RunStashPricingAsync(_tabs, null);
    }

    /// <summary>
    /// A tab row's "Price check this tab": that tab's items only, the same way (Dillon 12-06: "realistically, the price checking should happen tab by tab
    /// sort of thing. And like there should be a button on the actual row on the left that says price check this tab"). The tab is shown in the middle
    /// while it prices.
    /// </summary>
    async void PriceThisTab_Click(object sender, RoutedEventArgs args)
    {
        if (_work != null || sender is not FrameworkElement { DataContext: TabRow row }) return;
        TabList.SelectedItem = row;
        await RunStashPricingAsync([row.Tab], row.Tab.Name);
    }

    /// <summary>The progress section's Stop: the run stops after the item it is on; what is priced keeps its price.</summary>
    void PriceStop_Click(object sender, RoutedEventArgs args) => StopWork("the app's Stop button");

    /// <summary>
    /// Prices the given tabs (all of them, or one - tabName names it), after the window that says what it will search; the progress, Stop and the
    /// status lines work the same for both. saidGo: the agent's price_stash_tab after he said go to its estimate (stash-go-keeps-5-minutes in
    /// MainWindow.AgentScreens.cs), so the window is not shown again. freshWaystones: every Waystone price is searched again, whatever its age (round 60).
    /// CLAUDE-CHOICE(waystone-page-no-window): pages of Waystones whose prices are all at hand are priced with no window, as nothing is searched | IMPLIES:
    /// the next page of the same kind of Waystones is priced as soon as it is read.
    /// </summary>
    async Task RunStashPricingAsync(List<StashTab> tabs, string? tabName, bool saidGo = false, bool freshWaystones = false)
    {
        if (_work != null) return;
        var count = tabs.Sum(t => t.Items.Count);
        if (count == 0)
        {
            StatusText.Text = tabName is null ? $"Nothing loaded: press \"{LoadTabsText}\" first." : $"{tabName} has no items to price.";
            return;
        }
        // Dillon 12-06: "I would love for it to estimate the total like trade searches basically that are going to be a result of the action you're doing.
        // Because if we don't do that, I'm worried we're going to like hit the trade search limit." Nothing is searched until he says go.
        var plan = MakeStashPlan(tabs, freshWaystones);
        var nothingToSearch = plan.Searches == 0 && tabs.All(t => t.ReadPage); // waystone-page-no-window
        if (!saidGo && !nothingToSearch && !ConfirmStashPricing(tabs, tabName, plan))
        {
            StatusText.Text = $"Not priced: nothing was searched{(tabName is null ? "" : $" for {tabName}")}.";
            return;
        }
        var where = tabName ?? $"{tabs.Count} tab{(tabs.Count == 1 ? "" : "s")}";
        var button = tabName is null ? $"\"{PriceTabsText}\"" : $"\"Price check this tab\" on {tabName}";
        int Priced() => tabs.Sum(t => t.PricedCount);
        (_work, _stopBy) = (new CancellationTokenSource(), null);
        (_waystoneRun, _pricesAt) = (tabs.All(t => t.ReadPage), default); // round 61: the game's own button shows how far it is
        if (_waystoneRun) TickWhileRun(); // round 68d: the trade site's wait counted down on the button
        StashBusy(PriceTabsButton);
        try
        {
            await PriceTabsAsync(tabs, plan, tabName, _work.Token);
            foreach (var t in tabs) History.Append("tab", t.Name, t.TotalEx, t.Items.Count);
            var unpriced = count - Priced();
            StatusText.Text = $"Priced {Priced()} items in {where}: {tabs.Sum(t => t.NotableCount)} notable." +
                              (unpriced > 0 ? $" {unpriced} could not be priced (log.txt in the data folder says why); press {button} to try them again." : "");
            if (_pageNoteIsRun) PageNote(null); // the last run's error is over
        }
        catch (OperationCanceledException) when (_work is { IsCancellationRequested: true })
        {
            StatusText.Text = $"Stopped: {Priced()} of {count} priced in {where}. Press {button} to price the rest.";
            // Round 68d: a stop says so in his log, with what stopped it, and on the game's button for a few seconds (it said nothing before).
            Log.Info($"Pricing {where} stopped by {_stopBy ?? "a stop with no name"}: {Priced()} of {count} priced.");
            if (_waystoneRun) BarNote("Stopped", $"{Priced()} of {count} priced");
            ShowTabs(keepSelection: true);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Pricing {where} stopped ({Priced()} of {count} priced): {ex.Message}";
            if (tabs.All(t => t.ReadPage)) PageNote($"{StatusText.Text.TrimEnd('.')}. Press {button} to price the rest.", ofRun: true);
            Log.Error("stash", "Pricing the tabs stopped: " + ex.Message, ex, new { tabs = tabs.Count, tab = tabName, items = count, priced = Priced() });
            ShowTabs(keepSelection: true);
        }
        finally
        {
            _work = null;
            _waystoneRun = false;
            PriceProgressPanel.Visibility = Visibility.Collapsed;
            StashIdle();
            ShowTabOverlay();
        }
    }

    /// <summary>
    /// While a stash job runs: a load's button says Stop and the other waits; a pricing run's Stop is the one in its progress section
    /// (CLAUDE-CHOICE(stash-stop-in-progress), MainWindow.xaml), so both buttons and every tab's own button gray.
    /// </summary>
    void StashBusy(Button running)
    {
        if (running != PriceTabsButton) running.Content = "Stop";
        LoadTabsButton.IsEnabled = running == LoadTabsButton;
        ReadPageButton.IsEnabled = running == ReadPageButton;
        PriceTabsButton.IsEnabled = false;
        ShowTabs(keepSelection: true);
    }

    void StashIdle()
    {
        LoadTabsButton.Content = LoadTabsText;
        ReadPageButton.Content = ReadPageText;
        PriceTabsButton.Content = PriceTabsText;
        LoadTabsButton.IsEnabled = true;
        ReadPageButton.IsEnabled = true;
        PriceTabsButton.IsEnabled = StashItemCount > 0;
        ShowTabs(keepSelection: true);
    }

    /// <summary>
    /// What a pricing run of these tabs will do, worked out by the run's own code before it starts: the items in PublicTabReader.PriceOrder's order (the
    /// one PriceAsync prices in), those ItemPricer.IsFree says need no trade search, and whether only the unpriced ones are priced. The window before
    /// the run (ConfirmStashPricing) and the run's progress (PriceTabsAsync) both read it, so they count the same items.
    /// CLAUDE-CHOICE(price-resume): when some of these tabs' items are priced and some not (after a Stop or an error), only the unpriced ones are priced;
    /// when all or none are, every item is - so a Stop costs no searches done again. | IMPLIES: since tab by tab pricing, it is judged on the tabs being
    /// priced (one tab's own items for "Price check this tab"), not on every loaded tab.
    /// </summary>
    sealed record StashPlan(bool UnpricedOnly, List<PricedItem> Order, HashSet<PricedItem> Free)
    {
        /// <summary>The items that need a trade search: one search each, more when a search finds nothing listed (ItemPricer's step-down) - and the Waystone
        /// groups that do (round 60): a Waystone needs none of its own, so it is among the Free.</summary>
        public int Searches => ItemSearches + GroupSearches + TabletSearches + OwnListings;
        /// <summary>The searches of the items that are no Waystone and no tablet: one each, in his shop one for each price the price check makes (round 64).</summary>
        public int ItemSearches => Order.Count - Free.Count + Extra;
        public int Extra { get; init; }
        /// <summary>Round 64: about how many searches the tablets take (TabletPricer.SearchesAbout); they are among the Free, as the Waystones. OpenTablets: how many
        /// are not settled by what is at hand; SpentTablets: how many are not full, so not priced.</summary>
        public int TabletSearches { get; init; }
        public int OpenTablets { get; init; }
        public int SpentTablets { get; init; }
        /// <summary>1 when his shop's copies carry no asking price, so his own listings are read from the trade site for them.</summary>
        public int OwnListings { get; init; }
        /// <summary>The fetches above one a search: a shop's item has up to 30 listings read, 10 a fetch, until 3 of them are about as good.</summary>
        public int MoreFetches { get; init; }
        /// <summary>Only pages read in the game: a short run, at the pace the limits let out, not the pace of hours.</summary>
        public bool Pages { get; init; }
        /// <summary>The Waystone groups priced before the items, in their order.</summary>
        public IReadOnlyList<WaystoneGroup> Groups { get; init; } = [];
        /// <summary>Round 61: the Waystones then priced by their own numbers, and about how many of those need a search of their own.</summary>
        public IReadOnlyList<WaystoneStats> Exact { get; init; } = [];
        public int ExactSearches { get; init; }
        /// <summary>About how many searches the Waystones take: their groups' and their own.</summary>
        public int GroupSearches { get; init; }
        /// <summary>Every group's search made again, whatever its age ("Search again").</summary>
        public bool FreshWaystones { get; init; }
    }

    StashPlan MakeStashPlan(IReadOnlyList<StashTab> tabs, bool freshWaystones = false)
    {
        var count = tabs.Sum(t => t.Items.Count);
        var priced = tabs.Sum(t => t.PricedCount);
        var unpricedOnly = priced > 0 && priced < count;
        // The run learns each item's tiers before pricing it (PublicTabReader.PriceAsync); learning them here first (it sends nothing) lets IsFree judge
        // the plan as the run will - with "Judge by item level" and no game tier table, a tier not yet learned made an item free here that searched in the
        // run (the price tool session's review of 03, finding 3). The order is taken again after, as PriceOrder puts the free ones first.
        foreach (var item in _e.Reader.PriceOrder(tabs, unpricedOnly)) _e.LearnTiers(item.Listing.Item);
        var order = _e.Reader.PriceOrder(tabs, unpricedOnly);
        // Round 60: a page of Waystones asks for its whole price list (his Monster Rarity steps and the page's combinations), a public tab's Waystones for
        // their own groups only.
        bool Waystone(PricedItem i) => _e.Waystones.Prices(i.Listing.Item, PriceOptions.Default);
        var pages = tabs.Where(t => t.WaystonePage).SelectMany(t => t.Items).Select(i => WaystoneStats.Of(i.Listing.Item)).OfType<WaystoneStats>();
        // Round 73: a public tab's Waystones need the price table's searches just under them (WaystonePricer.CellsFor), as a page's do.
        var others = WaystonePricer.CellsFor(order.Where(Waystone).Select(i => WaystoneStats.Of(i.Listing.Item)!));
        var groups = WaystonePricer.GroupsFor(pages).Concat(others).Distinct().ToList();
        var exact = _e.Waystones.ExactFor(tabs.Where(t => t.WaystonePage).SelectMany(t => t.Items).Concat(order.Where(Waystone)).Select(i => WaystoneStats.Of(i.Listing.Item)).OfType<WaystoneStats>());
        var own = _e.Waystones.ExactAbout(exact);
        var groupSearches = (freshWaystones ? groups.Count : _e.Waystones.SearchesAtMost(groups)) + own;
        // Round 64: the tablets by their own count, as the Waystones; his shop's other items as the Price check page prices them (ShopOptions).
        bool Tablet(PricedItem i) => _e.Tablets.Prices(i.Listing.Item, PriceOptions.Default);
        var inShop = tabs.Where(t => t.ShopPage).SelectMany(t => t.Items).ToHashSet();
        var shopOptions = ShopRunOptions(); // round 115: one search an item, every number at 100% of its own
        var tablets = order.Where(Tablet).ToList();
        var free = order.Where(i => Waystone(i) || Tablet(i) || (inShop.Contains(i) ? _e.Pricer.IsFree(i.Listing.Item, shopOptions) : _e.Pricer.IsFree(i.Listing.Item))).ToHashSet();
        var shopSearched = order.Count(i => inShop.Contains(i) && !free.Contains(i));
        return new StashPlan(unpricedOnly, order, free)
        {
            Extra = 0 /* round 115: the shop's read runs one price an item (ShopRunOptions), whatever Settings' price checks are */, MoreFetches = shopSearched * 2 + groupSearches /* round 73: a Waystone search fetches 20, two requests */, Pages = tabs.All(t => t.ReadPage),
            // Round 80: a page's or tab's tablets are priced from the tablet table; his shop's as the Price check page prices them (ShopOptions, one each).
            TabletSearches = TabletSearchesAbout(tablets, inShop), OpenTablets = tablets.Count(i => !_e.Tablets.IsFree(i.Listing.Item, table: !inShop.Contains(i))),
            SpentTablets = tablets.Count(i => TabletStats.IsSpent(i.Listing.Item)), OwnListings = tabs.Any(NeedsAsks) ? 1 : 0,
            Groups = groups, Exact = exact, ExactSearches = own, FreshWaystones = freshWaystones,
            GroupSearches = groupSearches,
        };
    }

    /// <summary>Round 80: about how many searches these tablets take - his shop's each by its own (as the Price check page), the rest from the tablet table.</summary>
    int TabletSearchesAbout(IEnumerable<PricedItem> tablets, IReadOnlySet<PricedItem> inShop) =>
        _e.Tablets.SearchesAbout(tablets.Where(i => !inShop.Contains(i)).Select(i => i.Listing.Item), table: true)
        + _e.Tablets.SearchesAbout(tablets.Where(inShop.Contains).Select(i => i.Listing.Item));

    /// <summary>For --sample: the items that need no trade search are priced, with no bar and no window (nothing is searched).</summary>
    async Task PriceFreeOnlyAsync(CancellationToken ct)
    {
        foreach (var item in _tabs.SelectMany(t => t.Items).Where(i => _e.Pricer.IsFree(i.Listing.Item)))
        {
            item.Price = await _e.Pricer.PriceAsync(item.Listing.Item, ct, item.Listing.Id);
            item.Notable = item.Price.Ex >= _e.ThresholdEx;
        }
        ShowTabs(keepSelection: true);
    }

    /// <summary>The seconds one searched item took, on average, over the last run's last 10 - the pace the next window's time estimate starts from.</summary>
    double? _stashPace;

    /// <summary>
    /// Prices the plan's items, with the progress section (Dillon 12-06 01:18: "It'd be great to have like a progress bar on the stash tab one."):
    /// "Pricing 38 of 112", the bar, "about 12 min left · 29 searches per 5 min, shared with Ctrl+C".
    /// CLAUDE-CHOICE(time-left): the time left is the items still needing a trade search times the average time of the last 10 such
    /// items (the free ones price at once and come first; the trade site's 30 searches per 5 minutes sets the pace after its first few).
    /// Until the first searched item is done it says "working out the time left".
    /// </summary>
    async Task PriceTabsAsync(IReadOnlyList<StashTab> tabs, StashPlan plan, string? tabName, CancellationToken ct)
    {
        var unpricedOnly = plan.UnpricedOnly;
        var free = plan.Free;
        var total = plan.Order.Count;
        var all = tabs.Sum(t => t.Items.Count);
        var searchesLeft = plan.ItemSearches;
        var searched = searchesLeft + plan.TabletSearches > 0;
        var perItem = Math.Max(1, plan.ItemSearches / Math.Max(1, total - free.Count)); // one a price the check makes, in his shop
        var tabletsLeft = plan.Order.Where(i => _e.Tablets.Prices(i.Listing.Item, PriceOptions.Default)).ToHashSet();
        var tabletsInShop = tabs.Where(t => t.ShopPage).SelectMany(t => t.Items).ToHashSet();
        var done = 0;
        var paces = new Queue<double>();
        var kept = new Queue<double>();
        var lastAt = DateTime.UtcNow;
        var lastDrawn = DateTime.MinValue;
        var limits = StashSearchLimits();
        var paceLine = limits.PaceLine;
        // CLAUDE-CHOICE(pace-samples): the pace kept for the next window's estimate (_stashPace) leaves out a searched item that took under half a second
        // (its price came from the cache: no search went out) and counts one that took more than 3 times the limits' share (about 31 s) as 3 times the
        // share (the guard held it at a limit - after a run that waited an hour, a 41-search window said about 4 h; the review of 03, finding 2). This
        // run's own time left still reads every item as it took. | IMPLIES: a slow connection is read as at most 31 s a search for the next estimate;
        // the window also uses the kept pace only within 2x of the share either way (ConfirmStashPricing).
        var cap = limits.Share > 0 ? limits.Share * 3 : double.MaxValue;
        // Round 64: the tablets' searches are part of what is left; a run of pages read in the game goes as fast as the limits let it.
        string Left()
        {
            var left = searchesLeft + (tabletsLeft.Count == 0 ? 0 : TabletSearchesAbout(tabletsLeft, tabletsInShop));
            return !plan.Pages ? TimeLeft(left, paces) : left <= 0 ? "nearly done"
                : WaystoneSeconds(left) is var s && s < 60 ? "under a minute left" : $"about {Math.Ceiling(s / 60):0} min left";
        }
        void Draw()
        {
            DrawStashProgress(tabName, done, total, Left(), unpricedOnly, all, paceLine);
            if (!plan.Pages || !searched) return;
            _pricesAt = (done, total);
            ShowTabOverlay();
        }
        PriceProgress.Maximum = Math.Max(1, total);
        PriceProgress.Value = 0;
        Draw();
        PriceProgressPanel.Visibility = Visibility.Visible;
        var progress = new Progress<PricedItem>(item =>
        {
            done++;
            var now = DateTime.UtcNow;
            tabletsLeft.Remove(item);
            if (!free.Contains(item))
            {
                searchesLeft = Math.Max(0, searchesLeft - perItem);
                var took = (now - lastAt).TotalSeconds;
                paces.Enqueue(took);
                if (paces.Count > 10) paces.Dequeue();
                if (took >= 0.5)
                {
                    kept.Enqueue(Math.Min(took, cap));
                    if (kept.Count > 10) kept.Dequeue();
                }
            }
            lastAt = now;
            PriceProgress.Value = done;
            Draw();
            if (now - lastDrawn < TimeSpan.FromMilliseconds(700)) return;
            lastDrawn = now;
            ShowTabs(keepSelection: true);
        });
        try
        {
            if (plan.OwnListings > 0)
            {
                await ReadAsksAsync(tabs, ct); // round 64: what he asks for his shop's items
                lastAt = DateTime.UtcNow;
                Draw();
            }
            // Round 60: the Waystones' prices first (the list, then the ones by their own numbers, round 61), then every item.
            if (plan.GroupSearches > 0)
            {
                await SearchWaystonePricesAsync(tabs, plan, tabName, ct);
                lastAt = DateTime.UtcNow;
                PriceProgress.Maximum = Math.Max(1, total);
                PriceProgress.Value = 0;
                Draw();
            }
            var inShop = tabs.Where(t => t.ShopPage).SelectMany(t => t.Items).ToHashSet();
            await _e.Reader.PriceAsync(tabs, progress, ct, unpricedOnly, inShop.Count == 0 ? null : item => ShopPrices(item, inShop, ct));
            foreach (var page in tabs.Where(t => t.ReadPage)) LogPage(page);
        }
        finally
        {
            if (kept.Count > 0) _stashPace = kept.Average();
        }
        ShowTabs(keepSelection: true);
    }

    /// <summary>The progress section's two lines (a run's, and the check run's POE2PT_STASH_PROGRESS picture of one).</summary>
    void DrawStashProgress(string? tabName, int done, int total, string timeLeft, bool unpricedOnly, int all, string paceLine)
    {
        PriceProgressTitle.Text = tabName is null ? $"Pricing {done} of {total}" : $"Pricing {tabName}: {done} of {total}";
        PriceProgressText.Text = $"{timeLeft}{(unpricedOnly ? $" (the rest of {all})" : "")} · {paceLine}";
    }

    static string TimeLeft(int searchesLeft, IReadOnlyCollection<double> paces)
    {
        if (searchesLeft <= 0) return "nearly done";
        if (paces.Count == 0) return "working out the time left";
        var seconds = searchesLeft * paces.Average();
        return seconds < 60 ? "under a minute left" : $"about {Math.Ceiling(seconds / 60):0} min left";
    }

    /// <summary>
    /// The trade site's limits a stash run spends, as the app counts them (the request guard - the same counts as GuardText at the window's bottom).
    /// Searches: the 6-hour one (SixHour: used and allowed) and the one that sets a run's pace (Pace: the slowest of the shorter ones per search, 29 per
    /// 5 minutes as the site reported them on 12-05), with the line that names it. Fetches: every search that finds anything also fetches its first
    /// listings, one request against the fetch limit (ItemPricer's Take(10)), whose 6-hour rule (FetchSixHour, 999 on 12-05) the price monitors and Item
    /// search share - so a run can run out of fetches before searches (the review of 03, finding 1). Share: the seconds a run's item needs at the slower
    /// of the two pace rules.
    /// </summary>
    sealed record StashLimits(RequestGuard.RuleStatus? SixHour, RequestGuard.RuleStatus? Pace, string PaceLine, RequestGuard.RuleStatus? FetchSixHour, double Share);

    /// <summary>One policy's 6-hour rule (its longest) and its pace rule (the slowest per request of the shorter ones), as the guard counts them.</summary>
    (RequestGuard.RuleStatus? Longest, RequestGuard.RuleStatus? Pace) GuardRules(string policy)
    {
        // RoomAt makes the guard keep the policy (with the site's limits of 12-05 until it reports its own), so Status lists it before any request.
        _e.Guard.RoomAt(policy, 1, 0);
        var rules = _e.Guard.Status().FirstOrDefault(p => p.Policy == policy)?.Rules ?? [];
        var longest = rules.MaxBy(r => r.PeriodSec);
        var pace = rules.Where(r => longest is null || r.PeriodSec < longest.PeriodSec).MaxBy(r => (double)r.PeriodSec / Math.Max(1, r.Allowed));
        return (longest, pace);
    }

    static double ShareOf(RequestGuard.RuleStatus? pace) => pace is { } p ? p.PeriodSec / (double)Math.Max(1, p.Allowed) : 0;

    StashLimits StashSearchLimits()
    {
        var (longest, pace) = GuardRules(Policies.Search);
        var (fetchLongest, fetchPace) = GuardRules(Policies.Fetch);
        // "Ctrl+C" with word joiners (U+2060) so a wrapped line never breaks it at the "+" (the 03c check picture read "Ctrl" / "+C").
        var line = pace is null ? "shared with Ctrl⁠+⁠C" : $"{pace.Allowed} searches per {Period(pace.PeriodSec)}, shared with Ctrl⁠+⁠C";
        return new StashLimits(longest, pace, line, fetchLongest, Math.Max(ShareOf(pace), ShareOf(fetchPace)));
    }

    /// <summary>
    /// The window before any pricing (03c; Dillon 12-06: "I would love for it to estimate the total like trade searches basically that are going to be a
    /// result of the action you're doing. Because if we don't do that, I'm worried we're going to like hit the trade search limit. And then we're going to
    /// be like locked out of the trade site for like 6 hours."): the trade searches the run will use, the items priced without one, about how long it
    /// takes, and the site's 6-hour limit as a bar - used, this run, left - red, with how many items fit, when the run would pass it. True: price.
    /// </summary>
    bool ConfirmStashPricing(IReadOnlyList<StashTab> tabs, string? tabName, StashPlan plan)
    {
        // The numbers, worked out once for this window and the agent's price_stash_tab (MainWindow.StashEstimate.cs).
        var est = MakeStashEstimate(tabs, plan);
        var (searches, items, count, takes, paceNote, binding, second, oldest) =
            (est.Searches, est.Items, est.Count, est.Takes, est.PaceNote, est.Binding, est.Second, est.Oldest);
        static int LeftOf(RequestGuard.RuleStatus r) => Math.Max(0, r.Allowed - r.Used);

        var win = Dialog(tabName is null ? "Price check the tabs" : $"Price check {tabName}", 780, 560);
        win.SizeToContent = SizeToContent.Height;
        var go = false;
        var root = new StackPanel { Margin = new Thickness(24) };

        // The title, and what is priced.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var close = new Button { Content = "", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Close: nothing is searched" };
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var kind = tabName is null ? $"{tabs.Count} tab{(tabs.Count == 1 ? "" : "s")}" : StashTabKind(tabs[0]);
        var rest = plan.UnpricedOnly ? $" {items} of them are not priced yet: only those are priced." : "";
        head.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = tabName is null ? "Price check the tabs?" : $"Price check {tabName}?", Style = (Style)FindResource("Headline"), TextWrapping = TextWrapping.Wrap },
                StashText($"{kind} · {count} items.{rest} Nothing is searched until you press the button.", 13, StashRes("OnSurfaceMuted"), margin: new Thickness(0, 2, 0, 0)),
            },
        });
        root.Children.Add(head);

        // The three counts.
        Border Cell(string label, string value, string note) => new()
        {
            Style = (Style)FindResource("Bubble"), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(5, 0, 5, 0),
            Child = new StackPanel
            {
                Children =
                {
                    StashText(label, 11, StashRes("OnSurfaceMuted"), FontWeights.Medium),
                    StashText(value, 22, StashRes("OnSurface"), FontWeights.SemiBold),
                    StashText(note, 11, StashRes("OnSurfaceMuted")),
                },
            },
        };
        var counts = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
        // CLAUDE-CHOICE(search-count-first-searches): "Trade searches" counts each item's first search (one per item ItemPricer.IsFree says needs one);
        // the step-down's extra searches (an item whose search finds none listed searches again without its last line, up to ItemPricer's MaxDrops,
        // 2, written here by hand as it is private to Core) are said in words under the bar, as they cannot be known before the searches answer.
        // | IMPLIES: a run can use more searches than the number shown; MaxDrops changed in Core needs this "2" changed too.
        // Round 60: a Waystone price list's searches are the most it can take (waystone-between leaves some out), and its Waystones need none of their own.
        var (groupSearches, itemSearches) = (plan.GroupSearches, searches - plan.GroupSearches);
        var pageOnly = tabs.All(t => t.WaystonePage);
        var pages = plan.TabletSearches + plan.SpentTablets > 0 || tabs.Any(t => t.ShopPage); // round 64: tablets or his shop among them (PageRunWords)
        counts.Children.Add(Cell("Trade searches", (groupSearches + plan.TabletSearches > 0 ? "about " : "") + searches.ToString("#,0", CultureInfo.InvariantCulture),
            pages ? PageRunWords(tabs, plan).Searches
            : groupSearches == 0 ? "one per item with a notable affix"
            : itemSearches == 0 ? (plan.ExactSearches > 0 ? $"{groupSearches - plan.ExactSearches} for the price list, about {plan.ExactSearches} for single Waystones" : $"{groupSearches} for the Waystone price table")
            : $"{groupSearches} for the Waystones, {itemSearches} for items with a notable affix"));
        counts.Children.Add(Cell("Without a search", (pageOnly ? Math.Max(0, count - plan.ExactSearches) : Math.Max(0, plan.Free.Count - plan.OpenTablets - (pages ? plan.ExactSearches : 0))).ToString("#,0", CultureInfo.InvariantCulture),
            pages ? PageRunWords(tabs, plan).Free : pageOnly ? "Waystones, priced from the price table's listings" : "no notable affix, currency, or a Waystone"));
        counts.Children.Add(Cell("Takes about", takes, paceNote));
        root.Children.Add(new Border { Style = (Style)FindResource("Section"), Margin = new Thickness(0, 0, 0, 16), Child = counts });

        // The binding 6-hour limit as a bar: used, this run, left (binding-limit); the other limit a line under it.
        var limit = new StackPanel();
        if (binding is not { } bind)
            limit.Children.Add(StashText("The trade site's search limits are not known yet; the request guard keeps every search under them as they come in.", 13, StashRes("OnSurfaceMuted")));
        else
        {
            var allowed = bind.Rule.Allowed;
            var used = bind.Rule.Used;
            var left = LeftOf(bind.Rule);
            var need = bind.Need;
            var isFetch = bind.Policy == Policies.Fetch;
            var over = est.Over;
            var addBrush = over ? StashRes("VerdictWorse") : StashRes("AccentTeal");
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var usedText = StashText($"{used:#,0} used · this adds {(isFetch ? "up to " : "")}{need:#,0}", 13, StashRes("OnSurfaceMuted"));
            usedText.TextWrapping = TextWrapping.NoWrap;
            DockPanel.SetDock(usedText, Dock.Right);
            top.Children.Add(usedText);
            top.Children.Add(StashText($"The trade site's limit: {allowed:#,0} {bind.Word} per {Period(bind.Rule.PeriodSec)}", 13, StashRes("OnSurface"), FontWeights.Medium));
            limit.Children.Add(top);
            var bar = new Grid { Height = 12, Background = StashRes("Field") };
            bar.SizeChanged += (_, a) => bar.Clip = new RectangleGeometry(new Rect(a.NewSize), 6, 6);
            var adds = Math.Min(need, left);
            foreach (var (part0, brush) in new[] { (used, StashRes("AccentIndigo")), (adds, addBrush), (Math.Max(0, left - adds), (Brush)Brushes.Transparent) })
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, part0), GridUnitType.Star) });
                var part = new Border { Background = brush };
                Grid.SetColumn(part, bar.ColumnDefinitions.Count - 1);
                bar.Children.Add(part);
            }
            limit.Children.Add(bar);
            var status = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (oldest.Length > 0)
            {
                var when = StashText(oldest, 11, StashRes("OnSurfaceFaint"));
                DockPanel.SetDock(when, Dock.Right);
                status.Children.Add(when);
            }
            var verdict = over ? StashRes("VerdictWorse") : StashRes("Live");
            var said = est.Verdict;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = verdict, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 6, 0) });
            var saidText = StashText(said, 11, verdict, FontWeights.Medium);
            saidText.MaxWidth = 470;
            line.Children.Add(saidText);
            status.Children.Add(line);
            limit.Children.Add(status);
            if (second is { } s2 && est.SecondLine is { } secondLine)
                limit.Children.Add(StashText(secondLine, 11, s2.Need > LeftOf(s2.Rule) ? StashRes("VerdictWorse") : StashRes("OnSurfaceMuted"), margin: new Thickness(0, 6, 0, 0)));
            limit.Children.Add(StashText(pages ? PageRunWords(tabs, plan).How : itemSearches == 0 && groupSearches > 0
                ? "Searched: " + WaystoneWords(plan.Groups) + ". No Waystone gets a search of its own: each is priced from those searches' listings - the cheapest "
                  + "at least as good on all four numbers, or, when fewer than 5 of them are, at least what the dearest search under it goes for. Each search also fetches "
                  + $"its 20 cheapest, two requests against the fetch limit. The searches are kept for {WaystonePricer.FreshFor.TotalHours:0} hours and used for every page, so the next page takes few searches or none."
                : "Each search that finds items also fetches them, one request against the fetch limit. An item whose search finds none listed searches again " +
                "without its least important line, up to 2 more times, so a run can use a few more searches than this. The tool never sends a request past " +
                "a limit: at the limit the run waits and prices the rest as room frees up.",
                11, StashRes("OnSurfaceMuted"), margin: new Thickness(0, 8, 0, 0)));
        }
        root.Children.Add(new Border { Style = (Style)FindResource("Section"), Margin = new Thickness(0, 0, 0, 20), Child = limit });

        // Cancel, and the one white button.
        var foot = new DockPanel();
        var goButton = new Button
        {
            Content = $"Price check {items - plan.SpentTablets:#,0} {(tabs.All(t => t.TabletPage) ? PageLayout.Word(PageKind.Tablets, items - plan.SpentTablets) : items - plan.SpentTablets == 1 ? "item" : "items")}", Style = (Style)FindResource("PrimaryButton"), MinHeight = 44, Padding = new Thickness(24, 0, 24, 0),
            // Not IsDefault: a held Enter must not start a run of hundreds of searches (the review of 03, finding 4); Esc cancels.
            Margin = new Thickness(0),
        };
        // CLAUDE-CHOICE(go-button-counts-items): the white button counts every item the run prices (searched and catalogued), as "Price check N items";
        // the mock-up's 41 was its searched items. | IMPLIES: the button and the "Trade searches" count differ by the items without a search.
        goButton.Click += (_, _) =>
        {
            go = true;
            win.Close();
        };
        var cancel = new Button { Content = "Cancel", MinHeight = 44, Width = 140, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
        DockPanel.SetDock(goButton, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        foot.Children.Add(goButton);
        foot.Children.Add(cancel);
        var other = StashText(tabName is null
                ? "Price check this tab, on each tab's row: the same, for one tab."
                : "Price check the tabs: the same, for every tab at once.", 11, StashRes("OnSurfaceMuted"), margin: new Thickness(0, 0, 12, 0));
        other.VerticalAlignment = VerticalAlignment.Center;
        foot.Children.Add(other);
        root.Children.Add(foot);

        win.Content = root;
        win.ShowDialog();
        return go;
    }

    /// <summary>A time for the window before a run: "under a minute", "7 min", "1 h 20 min".</summary>
    static string StashDuration(double seconds)
    {
        if (seconds < 60) return "under a minute";
        var minutes = (int)Math.Ceiling(seconds / 60);
        return minutes < 90 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
    }

    /// <summary>
    /// Round 49 - Dillon 12-15: "for anything that's been price checked, sum up the tabs ... maybe right next to the price check the tabs button for
    /// what's already been price checked." The chip beside "Price check the tabs": every priced tab's total added up, in the currency "Prices in" chose.
    /// CLAUDE-CHOICE(stash-all-total): the sum of the tabs' own totals (each one its priced items, as its row's chip shows); a tab not priced yet adds
    /// nothing, and the tooltip names how many tabs and items are in it | IMPLIES: a tab priced half way counts what is priced so far; the chip is hidden
    /// until a tab has a price.
    /// </summary>
    void ShowStashAllTotal()
    {
        var priced = _tabs.Where(t => t.PricedCount > 0).ToList();
        StashAllTotalChip.Visibility = priced.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (priced.Count == 0) return;
        var sum = priced.Sum(t => t.TotalEx);
        StashAllTotal.Text = _e.Format(sum);
        StashAllTotal.Foreground = PriceBrush(sum);
        StashAllTotalIcon.Source = StashCurrencyIcon(sum);
        StashAllTotalIcon.Visibility = StashAllTotalIcon.Source is null ? Visibility.Collapsed : Visibility.Visible;
        var notYet = _tabs.Where(t => t.PricedCount == 0 && t.Items.Count > 0).Select(t => t.Name).ToList();
        StashAllTotalChip.ToolTip = $"Your {priced.Count} priced tab{(priced.Count == 1 ? "" : "s")} of {_tabs.Count} added up: {StashPricedCount} priced items of {StashItemCount}, "
            + "in the currency \"Prices in\" chose."
            + (notYet.Count > 0 ? $" Not priced yet, so not in it: {string.Join(", ", notYet)}." : "")
            + (priced.Count(t => t.PricedCount < t.Items.Count) is var part and > 0 ? $" {part} tab{(part == 1 ? " is" : "s are")} priced part way: only what is priced counts." : "");
        if (TestMode)
            Log.Info($"STASH TOTAL: {_e.Format(sum)} from {priced.Count} of {_tabs.Count} tabs ({string.Join(", ", priced.Select(t => $"{t.Name} {_e.Format(t.TotalEx)}"))})");
    }

    /// <summary>The tabs list, the counts, the notable list and the selected tab drawn again; keepSelection keeps the tab (by name) and the notable row.</summary>
    void ShowTabs(bool keepSelection = false)
    {
        if (_work == null) PriceTabsButton.IsEnabled = StashItemCount > 0;
        var selectedTab = keepSelection ? (TabList.SelectedItem as TabRow)?.Tab : null;
        var keepItem = keepSelection ? (NotableList.SelectedItem as NotableRow)?.Item : null; // before the tab's selection redraws the card
        var selected = selectedTab?.Name;
        var rows = _tabs.Select(t => new TabRow(t,
            t.PricedCount == 0 ? "not priced" : _e.Format(t.TotalEx),
            t.PricedCount == 0 ? StashRes("OnSurfaceMuted") : PriceBrush(t.TotalEx),
            _work == null && t.Items.Count > 0, t.ShopPage ? AskWords(t) : null)
        { TotalIcon = t.PricedCount == 0 ? null : StashCurrencyIcon(t.TotalEx) }).ToList();
        TabList.ItemsSource = rows;
        TabList.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Tab, selectedTab)) ?? rows.FirstOrDefault(r => r.Tab.Name == selected) ?? rows.FirstOrDefault();
        if (rows.Count == 0)
        {
            GridCanvas.Children.Clear();
            ShowStashHeader(null);
        }
        StashCountText.Text = _tabs.Count == 0 ? "nothing loaded" : $"{_tabs.Count} tab{(_tabs.Count == 1 ? "" : "s")} · {StashItemCount} items";
        ShowStashAllTotal();

        ShowBrackets(keepItem);
    }

    // ---------- round 82: the price brackets card, in the notable list's place ----------

    /// <summary>A bracket's chip on the card: its range ("50 - 100" and the currency's picture) and how many priced items are in it; what they add up to is in its
    /// tooltip and, when it is picked, in the line under the chips.</summary>
    sealed record BracketRow(int At, string Range, ImageSource? RangeIcon, Brush Ink, string Count, Brush CountInk, string Total, ImageSource? TotalIcon, Brush TotalInk, string Tip)
    {
        public override string ToString() => Range; // as NotableRow: Windows' accessibility asks a row for its name, and a record's own would print its pictures
    }

    /// <summary>The bracket picked on the card (stash-brackets-picked); -1 until the first one with items is picked for him.</summary>
    int _bracketPicked = -1;
    /// <summary>Each bracket's priced items, the dearest bracket first, as the card was last drawn.</summary>
    List<List<(StashTab Tab, PricedItem Item)>> _bracketItems = [];
    IReadOnlyList<double> _bracketEdges = [];
    bool _bracketsDrawing;

    /// <summary>
    /// Round 94: the picked bracket is lit, on the grid and in the game. Dillon 12-20 23:52 UTC: "I have the other bracket selected here, which is the 10 to
    /// 20, but the overlay is stuck on showing me the highest bracket. Like when I change the bracket inside of the tool, it also needs to change what it's
    /// showing me in game." ... "Also, when you select the brackets, I'd like to see the main section also highlighted with all those ones."
    /// CLAUDE-CHOICE(stash-bracket-lit-on-click): it is lit once he clicks a bracket (another one, or the one picked), and a second click on it puts it out;
    /// until then the grid and the game's rings are as before (an ordinary tab from his notable price, a Waystone or tablet page every priced one, T161) |
    /// IMPLIES: the card opening on the dearest bracket lights nothing by itself; a new notable price or "Prices in" currency puts it out.
    /// CLAUDE-CHOICE(stash-bracket-lit-every-page): while lit, the game's rings on every page but his shop are the bracket's items of that page, and a line
    /// clicked on the Waystone prices card takes over from it, as the bracket takes over from that line | IMPLIES: one thing is lit at a time; the card
    /// counts the tab shown in the app (his 12-21 00:11 UTC words, ShowBrackets), the game's step the page open in the game.
    /// CLAUDE-CHOICE(stash-bracket-turns-highlight-on): lighting a bracket in the app switches the game's highlight on, so it shows there at once | IMPLIES: a
    /// page put away with its x stays put away.
    /// </summary>
    bool _bracketOn;

    /// <summary>An item lies in the lit bracket.</summary>
    bool InBracket(PricedItem item) => _bracketOn && item.Price?.Ex is { } ex && _bracketPicked >= 0 && BracketOfPrice(_bracketEdges, ex) == _bracketPicked;

    /// <summary>The bracket lit or put out: the grid, the card's line, the Waystone card's line and the game's rings follow.</summary>
    void LightBracket(bool on)
    {
        _bracketOn = on && _bracketPicked >= 0 && _bracketPicked < _bracketItems.Count;
        if (_bracketOn)
        {
            _waystoneGroup = null;
            _highlightOn = true;
        }
        ShowBracketSub();
        if (TabList.SelectedItem is TabRow shown) DrawTab(shown.Tab);
        ShowHighlightRow();
        ShowTabOverlay();
        Log.Detail($"Price brackets: {(_bracketOn ? $"{BracketWords(_bracketPicked)} lit on the grid and in the game" : "none lit")}.");
    }

    /// <summary>The next bracket with items from the picked one: +1 the cheaper side, -1 the dearer; -1 when there is none. on: that page's items (the page
    /// open in the game), else the card's (the tab shown).</summary>
    int NextBracket(int dir, StashTab? on = null)
    {
        for (var b = _bracketPicked + dir; b >= 0 && b < _bracketItems.Count; b += dir)
            if (on is null ? _bracketItems[b].Count > 0 : on.Items.Any(i => i.Price?.Ex is { } ex && BracketOfPrice(_bracketEdges, ex) == b)) return b;
        return -1;
    }

    /// <summary>The bracket picked from the game's step: the card's chip and list follow, and it stays lit.</summary>
    void PickBracket(int b)
    {
        _bracketPicked = b;
        _bracketsDrawing = true;
        BracketList.SelectedIndex = b;
        _bracketsDrawing = false;
        ShowBracketItems(null);
        LightBracket(true);
    }

    /// <summary>The tab the card was last drawn for.</summary>
    StashTab? _bracketTab;

    /// <summary>
    /// The card drawn from the priced items of the tab shown; keep: the item picked in its list, picked again when it is still there.
    /// Round 94, Dillon 12-21 00:11 UTC: "Also, the Notable tab just needs to be for whatever tab you're looking at, because otherwise you're looking at
    /// waystones like I've had those waystones corrupted them into the new set. So if you're not looking at this, then it's not. helpful because it pulls back
    /// to waystones that no longer exist." Before, it counted every tab loaded.
    /// CLAUDE-CHOICE(stash-brackets-repick-per-tab): another tab shown opens on its dearest bracket with items, unless a bracket is lit, which stays lit |
    /// IMPLIES: a lit 10 to 20 chaos stays 10 to 20 chaos from tab to tab, with none on a tab that has none in it.
    /// </summary>
    void ShowBrackets(PricedItem? keep)
    {
        var unitEx = _e.ExPer(_e.FormatUnit(_e.ThresholdEx)) ?? 1;
        var edges = PriceBrackets.Edges(_e.ThresholdEx, unitEx);
        var tab = (TabList.SelectedItem as TabRow)?.Tab is { ShopPage: false } shown ? shown : null;
        var priced = tab is null ? [] : tab.Items.Where(i => i.Price?.Ex is > 0).Select(i => (Tab: tab, Item: i)).ToList();
        var notYet = tab?.Items.Count(i => i.Price?.Ex is not > 0) ?? 0;
        // Round 110 (highlight-floor-1-chaos): an item at or under 1 chaos is in no bracket; the count line says how many.
        var items = Enumerable.Range(0, edges.Count).Select(b => priced.Where(x => BracketOfPrice(edges, x.Item.Price!.Ex!.Value) == b).OrderByDescending(x => x.Item.Price!.Ex).ToList()).ToList();
        var underFloor = tab is null ? 0 : UnderFloor(tab);
        var wasOn = _bracketOn;
        if (_bracketPicked < 0 || _bracketPicked >= edges.Count || !edges.SequenceEqual(_bracketEdges))
        {
            _bracketPicked = Math.Max(0, items.FindIndex(g => g.Count > 0));
            _bracketOn = false; // new brackets: nothing of the old pick stays lit (stash-bracket-lit-on-click)
        }
        else if (!ReferenceEquals(tab, _bracketTab) && !_bracketOn) _bracketPicked = Math.Max(0, items.FindIndex(g => g.Count > 0)); // stash-brackets-repick-per-tab
        (_bracketItems, _bracketEdges, _bracketTab) = (items, edges, tab);

        // One hue for one measure: the prices' currency colour, fainter for each cheaper bracket (a sequential ramp).
        var hue = (PriceBrush(edges[0]) as SolidColorBrush)?.Color ?? Colors.White;
        var rows = items.Select((g, b) =>
        {
            var sum = g.Sum(x => x.Item.Price!.Ex!.Value);
            var (label, icon) = edges.Count == 1 ? ("", null) : b == edges.Count - 1 ? RingLabel(edges[^2]) : RingLabel(edges[b]);
            var range = edges.Count == 1 ? "any price" : b == 0 ? label + "+" : b == edges.Count - 1 ? FloorInLastBracket(edges) ? $"{RingLabel(HighlightFloorEx).Label} – {label}" : "under " + label
                : $"{label} – {RingLabel(edges[b - 1]).Label}";
            var ink = new SolidColorBrush(hue) { Opacity = 1 - 0.75 * b / Math.Max(1, edges.Count - 1) };
            ink.Freeze();
            return new BracketRow(b, range, icon, ink, g.Count.ToString(CultureInfo.InvariantCulture), StashRes(g.Count == 0 ? "OnSurfaceFaint" : "OnSurfaceMuted"),
                g.Count == 0 ? "-" : _e.Format(sum), g.Count == 0 ? null : StashCurrencyIcon(sum), g.Count == 0 ? StashRes("OnSurfaceFaint") : PriceBrush(sum),
                $"{BracketWords(b)}: {(g.Count == 0 ? "none of this tab's priced items" : $"{g.Count} of this tab's priced items, {_e.Format(sum)} together")}. "
                + "Click it to light them up on the tab and in the game; click it again to stop.");
        }).ToList();
        _bracketsDrawing = true;
        BracketList.ItemsSource = rows;
        Theme.Motion.RiseNew(BracketList, "stash brackets", x => ((BracketRow)x).Range); // T166: the brackets rise in when first shown; a redraw moves nothing
        BracketList.SelectedIndex = _bracketPicked;
        _bracketsDrawing = false;
        var any = priced.Count > 0;
        BracketList.Visibility = BracketSub.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        NotableCountText.Text = tab is null ? "" : $"{priced.Count} priced on this tab" + (notYet > 0 ? $" · {notYet} not yet" : "");
        // Round 110: the header has no room for more words beside its hint (seen in the check's picture); the floor's count is in its tooltip and the line under the chips.
        NotableCountText.ToolTip = underFloor > 0 ? $"{underFloor} of them at {_e.Format(HighlightFloorEx)} or less: in no bracket, never lit (the floor, round 110)." : null;
        NotableEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        ShowBracketItems(keep);
        if (wasOn && !_bracketOn)
        {
            // Put out by new brackets: the grid and the game's rings as before.
            if (TabList.SelectedItem is TabRow drawn) DrawTab(drawn.Tab);
            ShowHighlightRow();
            ShowTabOverlay();
        }
        if (TestMode)
            Log.Info($"PRICE BRACKETS: {string.Join("; ", rows.Select(r => $"{r.Range} {r.Count} {r.Total}"))}; picked {(rows.Count > 0 ? rows[_bracketPicked].Range : "none")}; "
                + $"{underFloor} at or under the floor of {_e.Format(HighlightFloorEx)} in none");
    }

    /// <summary>The bracket in words: "100 chaos and up", "20 chaos to 50 chaos", "under 10 chaos".</summary>
    string BracketWords(int b) => _bracketEdges.Count <= 1 ? "Any price" : b == 0 ? $"{_e.Format(_bracketEdges[0])} and up"
        : b == _bracketEdges.Count - 1 ? FloorInLastBracket(_bracketEdges) ? $"Over {_e.Format(HighlightFloorEx)} to {_e.Format(_bracketEdges[^2])}" : $"Under {_e.Format(_bracketEdges[^2])}"
        : $"{_e.Format(_bracketEdges[b])} to {_e.Format(_bracketEdges[b - 1])}";

    /// <summary>The picked bracket's items under the brackets, priciest first.</summary>
    void ShowBracketItems(PricedItem? keep)
    {
        var picked = _bracketPicked >= 0 && _bracketPicked < _bracketItems.Count ? _bracketItems[_bracketPicked] : [];
        var rows = picked.Select(x => NotableRowFor(x.Tab, x.Item)).ToList();
        NotableList.ItemsSource = rows;
        // T166 (his pick A: "the lists that appear at once rise in like the others"): another bracket's items, or a tab read again, rise in.
        Theme.Motion.RiseNew(NotableList, "stash bracket items", x => ((NotableRow)x).Item);
        NotableList.SelectedItem = rows.FirstOrDefault(n => ReferenceEquals(n.Item, keep));
        ShowBracketSub();
    }

    /// <summary>The line under the chips: the picked bracket, its items and what they add up to, and whether it is lit.</summary>
    void ShowBracketSub()
    {
        var picked = _bracketPicked >= 0 && _bracketPicked < _bracketItems.Count ? _bracketItems[_bracketPicked] : [];
        var words = BracketWords(_bracketPicked);
        var underFloor = _bracketTab is { } shown ? UnderFloor(shown) : 0;
        BracketSub.Text = (picked.Count == 0 ? $"{words}: none priced yet."
            : $"{words}: {picked.Count} item{(picked.Count == 1 ? "" : "s")}, {_e.Format(picked.Sum(x => x.Item.Price!.Ex!.Value))} together, "
              + (_bracketOn ? "lit on the tab and in the game" : "priciest first"))
            + (underFloor > 0 ? $" · {underFloor} at {_e.Format(HighlightFloorEx)} or less, in no bracket" : ""); // round 110 (highlight-floor-1-chaos)
    }

    void BracketList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_bracketsDrawing || BracketList.SelectedItem is not BracketRow row) return;
        _bracketPicked = row.At;
        ShowBracketItems(null);
        LightBracket(true); // round 94: another bracket picked is lit (stash-bracket-lit-on-click)
    }

    /// <summary>Round 94: a click on the bracket already picked lights it, or puts it out (another bracket clicked is lit by the selection's change).</summary>
    void BracketList_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is BracketRow row && row.At == _bracketPicked && BracketList.SelectedIndex == row.At)
            LightBracket(!_bracketOn);
    }

    /// <summary>
    /// One notable item's row: its picture ringed in its rarity's colour, "Vortex Spire" in that colour and its base after, "dump 1 · column 5, row 1",
    /// how it was priced, its price in the "Prices in" currency's colour.
    /// CLAUDE-CHOICE(notable-how-short): the row says how it was priced up to " - compared:" ("median of 3 about as good of 12 listed"), the rest (what was
    /// compared) in its tooltip with the price's kind. | IMPLIES: the old table's full "How it was priced" text is a hover away, not on the row.
    /// </summary>
    NotableRow NotableRowFor(StashTab tab, PricedItem item)
    {
        var it = item.Listing.Item;
        var named = it.Name.Length > 0;
        var detail = item.Price?.Detail ?? "";
        var cut = detail.IndexOf(" - compared:", StringComparison.Ordinal);
        var (mark, markBrush) = StashMark(it);
        var ex = item.Price?.Ex ?? 0;
        return new NotableRow(tab, item, StashNotablePicture(item), RarityBrush(it, rim: true), RarityBrush(it, rim: false),
            named ? it.Name : it.TypeLine, named ? it.BaseType : "",
            $"{tab.Name} · column {item.Listing.X + 1}, row {item.Listing.Y + 1}",
            cut > 0 ? detail[..cut] : detail, item.Price is null ? "" : $"{item.Price.Kind}: {detail}",
            _e.Format(item.Price?.Ex), PriceBrush(ex), mark, markBrush) { PriceIcon = item.Price?.Ex is { } priced ? StashCurrencyIcon(priced) : null };
    }

    /// <summary>
    /// A click on a notable row finds the item: its tab is picked (drawn in the middle), the item ringed in indigo and scrolled into view (03's "click to
    /// find it").
    /// CLAUDE-CHOICE(found-ring): the found item keeps an indigo ring until another is found or the tabs are loaded again. | IMPLIES: one item at a time
    /// is ringed; the ring is not saved.
    /// </summary>
    void NotableList_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        var context = args.OriginalSource switch
        {
            FrameworkElement fe => fe.DataContext,
            FrameworkContentElement fce => fce.DataContext,
            _ => null,
        };
        if (context is not NotableRow row) return;
        _stashFound = row.Item;
        var tabRow = (TabList.ItemsSource as IEnumerable<TabRow>)?.FirstOrDefault(r => ReferenceEquals(r.Tab, row.Tab));
        if (tabRow != null && !ReferenceEquals(TabList.SelectedItem, tabRow))
        {
            TabList.SelectedItem = tabRow; // draws the tab, the ring with it
            TabList.ScrollIntoView(tabRow);
        }
        else if (TabList.SelectedItem is TabRow shown) DrawTab(shown.Tab);
        if (_stashBoxes.TryGetValue(row.Item, out var box))
            Dispatcher.BeginInvoke(() => box.BringIntoView(), DispatcherPriority.Loaded);
    }

    /// <summary>The item the notable list last found (ringed on the grid - found-ring), and each drawn item's box, to scroll to it.</summary>
    PricedItem? _stashFound;
    readonly Dictionary<PricedItem, FrameworkElement> _stashBoxes = [];

    /// <summary>The grid's header: the tab's name, "Normal tab · 12 × 12 · 38 items, 31 priced", and its total.</summary>
    void ShowStashHeader(StashTab? tab)
    {
        StashTabTitle.Text = tab?.Name ?? (_tabs.Count == 0 ? "No tab loaded" : "No tab picked");
        StashTabSub.Text = tab is null
            ? _tabs.Count == 0 ? $"Press \"{LoadTabsText}\" to read your public tabs" : "Pick a tab on the left"
            : StashPacked(tab) ? $"Special tab (its slots in rows of {StashPackedColumns}) · {tab.Items.Count} items, {tab.PricedCount} priced · prices are each stack's whole"
            : $"{StashTabKind(tab)} · {tab.Size} × {tab.Rows} · {tab.Items.Count} items, {tab.PricedCount - NotFull(tab)} priced{(NotFull(tab) is var spent and > 0 ? $", {spent} not full" : "")}";
        static int NotFull(StashTab t) => t.Items.Count(i => i.Price?.Kind == "not-full");
        ShowWaystoneCard(tab); // round 60: the Waystone prices beside a page of Waystones
        StashTabTotal.Text = tab is { PricedCount: > 0 } ? _e.Format(tab.TotalEx) : "-";
        StashTabTotal.Foreground = tab is { PricedCount: > 0 } ? PriceBrush(tab.TotalEx) : StashRes("OnSurfaceMuted");
        StashTabTotalIcon.Source = tab is { PricedCount: > 0 } ? StashCurrencyIcon(tab.TotalEx) : null;
        StashTabTotalIcon.Visibility = StashTabTotalIcon.Source is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A brush of the design (Theme/Tokens.xaml) or of the Stash tabs page's own resources (stash-local-brushes).</summary>
    Brush StashRes(string key) => (Brush)StashPage.FindResource(key);

    /// <summary>A price's colour: the colour of the currency Format writes it in (divine, chaos, exalted).</summary>
    Brush PriceBrush(double ex) => StashRes(_e.FormatUnit(ex) switch { "divine" => "CurrencyDivine", "chaos" => "CurrencyChaos", _ => "CurrencyExalted" });

    /// <summary>A listed price's colour, by the currency it is listed in.</summary>
    Brush ListedBrush(string currency) => StashRes(currency switch { "divine" => "CurrencyDivine", "chaos" => "CurrencyChaos", _ => "CurrencyExalted" });

    /// <summary>
    /// An item's rarity colour (the design's RarityNormal / Magic / Rare / Unique): the name's colour, or its ring (rim). Anything else (currency, gems)
    /// has the plain text colour and a faint ring.
    /// </summary>
    Brush RarityBrush(TradeItem it, bool rim) => it.Rarity switch
    {
        "Normal" => StashRes("RarityNormal"),
        "Magic" => StashRes("RarityMagic"),
        "Rare" => StashRes("RarityRare"),
        "Unique" => StashRes("RarityUnique"),
        _ => rim ? StashRes("OutlineStrong") : StashRes("OnSurface"),
    };

    /// <summary>The ring of an item's cell on the grid: its rarity's colour at 60% (the mock-up's), a faint ring for anything else.</summary>
    Brush CellRim(TradeItem it)
    {
        if (RarityBrush(it, rim: true) is not SolidColorBrush { Color: var c } || it.Rarity is not ("Normal" or "Magic" or "Rare" or "Unique")) return StashRes("StashCellRim");
        var key = c.ToString();
        if (_cellRims.TryGetValue(key, out var known)) return known;
        var brush = new SolidColorBrush(Color.FromArgb(0x99, c.R, c.G, c.B));
        brush.Freeze();
        return _cellRims[key] = brush;
    }

    readonly Dictionary<string, Brush> _cellRims = [];

    /// <summary>
    /// An item's sign on the grid and in the notable list, as the legend shows them: corrupted, fractured, crafted (the first that applies).
    /// CLAUDE-CHOICE(stash-mark-glyphs): Windows' own icon font (the tokens' IconFont) - a drop (EB42) in VerdictWorse for corrupted, a lightning bolt
    /// (E945) in VerdictEven for fractured, a wrench (E90F) in Mod for crafted - for the mock-up's drawn icons. | IMPLIES: the signs look like Windows'
    /// icons, not the mock-up's SVGs; one sign per item.
    /// </summary>
    (string Glyph, Brush? Brush) StashMark(TradeItem it) =>
        it.Corrupted ? ("", StashRes("VerdictWorse"))
        : it.Fractured || it.HasFracturedLine ? ("", StashRes("VerdictEven"))
        : it.HasCraftedLine ? ("", StashRes("Mod"))
        : ("", null);

    /// <summary>A line of text for the stash page's code-built parts (the hover card, the window before a run).</summary>
    static TextBlock StashText(string text, double size, Brush brush, FontWeight? weight = null, Thickness? margin = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
        Margin = margin ?? new Thickness(0),
    };

    void TabList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        Theme.Motion.Switched(StashView, "stash tab", (TabList.SelectedItem as TabRow)?.Tab.Name, TabList.SelectedIndex, closed: TabList.Items.Count == 0); // UAN12: the tab shown slides in from its side (keyed by its name: F1; an emptied list forgets it: R1)
        ShowBrackets(null); // round 94: the Price brackets card is the tab shown's
        if (TabList.SelectedItem is TabRow row) DrawTab(row.Tab);
        else
        {
            GridCanvas.Children.Clear();
            _stashBoxes.Clear();
            ShowStashHeader(null);
        }
    }

    /// <summary>
    /// The tab as the game lays it out (03): each item at its column and row in a rounded cell ringed in its rarity's colour, its price on a dark label
    /// across its bottom, notable ones lit in the divine colour, its corrupted / fractured / crafted sign in its top right corner.
    /// </summary>
    /// <summary>
    /// Round 47 - Dillon 12-15 07:4x UTC (00:4x his time), his Currency tab: "when I zoom in, I can't really pan to the notables. I also think it's
    /// displayed far too small. In general, when I'm trying to do this, I can't really see what anything is worth." The trade site gives a special
    /// tab's slots (currency, fragments ...) as one long row - his Vaal Orb "column 6, row 1", slots past column 24 - which the 24 x 24 grid drew as a
    /// thin strip along its top, partly off the grid.
    /// CLAUDE-CHOICE(stash-special-packed): a tab with an item outside the 24 x 24 grid, or a quad tab whose items all sit in its first row, is drawn
    /// as its slots in rows of StashPackedColumns big cells, in the game's order (left to right) | IMPLIES: its cells are about four times as wide as
    /// a quad tab's; a real quad tab with things only in its top row is drawn this way too.
    /// </summary>
    static bool StashPacked(StashTab tab) =>
        tab.Items.Count > 0 && (tab.Items.Any(i => i.Listing.X + i.Listing.Item.W > 24 || i.Listing.Y + i.Listing.Item.H > 24)
                                || tab.Size == 24 && tab.Items.All(i => i.Listing.Y == 0));

    // CLAUDE-CHOICE(stash-packed-columns): 6 across, so a cell's price label reads at 100% on his screen (the grid area is about 650 px wide) |
    // IMPLIES: 31 slots make 6 rows.
    const int StashPackedColumns = 6;

    void DrawTab(StashTab tab)
    {
        GridCanvas.Children.Clear();
        _stashBoxes.Clear();
        ShowStashHeader(tab);
        var packed = StashPacked(tab);
        var order = packed ? tab.Items.OrderBy(i => i.Listing.Y).ThenBy(i => i.Listing.X).ToList() : tab.Items;
        var n = packed ? StashPackedColumns : tab.Size;
        var rows = packed ? (order.Count + n - 1) / n : tab.Rows;
        var cell = GridCanvas.Width / n;
        if (GridCanvas.Height != rows * cell)
        {
            GridCanvas.Height = rows * cell; // a packed tab is as tall as its rows, a Waystone page 8 rows; a grid is square, as before
            ApplyStashZoom();
        }
        var ringed = tab.WaystonePage ? _waystoneGroup : null; // the group clicked on the Waystone prices card
        var bracketLit = _bracketOn && !tab.ShopPage; // round 94: the bracket lit on the Price brackets card (stash-bracket-lit-on-click)
        var lit = ringed is not null || bracketLit;
        ShopLegend.Visibility = tab.ShopPage ? Visibility.Visible : Visibility.Collapsed;
        NotableLegend.Visibility = NotableLegendText.Visibility = tab.ShopPage ? Visibility.Collapsed : Visibility.Visible;
        var gap = cell * 0.04; // the mock-up's 2 px round a 52 px cell
        var gridLine = StashRes("StashGridLine");
        for (var i = 0; i <= n; i++)
            GridCanvas.Children.Add(new System.Windows.Shapes.Line { X1 = i * cell, Y1 = 0, X2 = i * cell, Y2 = rows * cell, Stroke = gridLine, StrokeThickness = 1 });
        for (var i = 0; i <= rows; i++)
            GridCanvas.Children.Add(new System.Windows.Shapes.Line { X1 = 0, Y1 = i * cell, X2 = n * cell, Y2 = i * cell, Stroke = gridLine, StrokeThickness = 1 });
        var slot = 0;
        var labelBack = StashRes("StashLabelBack");
        var divine = StashRes("CurrencyDivine");
        var glow = ((SolidColorBrush)divine).Color;
        foreach (var item in order)
        {
            var l = item.Listing;
            var it = l.Item;
            // A packed tab's slot: one cell each, in rows (stash-special-packed); a grid's item at its own column and row, its own size.
            var (w, h) = packed ? (1, 1) : (it.W, it.H);
            var (cx, cy) = packed ? (slot % n, slot / n) : (l.X, l.Y);
            slot++;
            var content = new Grid();
            if (StashIcon(it) is { Length: > 0 } icon)
            {
                var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(cell * 0.08) };
                content.Children.Add(image);
                var drawn = item;
                // Put in only while this cell is the item's cell on the grid (a redraw makes new cells).
                StashItemPicture(icon, p => image.Source = p, () => _stashBoxes.TryGetValue(drawn, out var b) && b is Border { Child: var shown } && ReferenceEquals(shown, content));
            }
            // CLAUDE-CHOICE(stack-top-left): a stack's size stays in the cell's top left (the mock-up has it bottom right), as the price label runs across the
            // bottom and a priced currency stack would cover it. | IMPLIES: the count and the sign share the top edge, left and right.
            if (it.StackSize > 1)
                content.Children.Add(new TextBlock
                {
                    Text = it.StackSize.ToString(CultureInfo.InvariantCulture), FontSize = Math.Max(6, cell * 0.22), FontWeight = FontWeights.SemiBold,
                    Foreground = StashRes("OnSurface"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(cell * 0.06, 0, 0, 0),
                });
            var (mark, markBrush) = StashMark(it);
            if (mark.Length > 0)
                content.Children.Add(new Border
                {
                    Width = cell * 0.3, Height = cell * 0.3, CornerRadius = new CornerRadius(cell * 0.15), Background = labelBack,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, gap, gap, 0),
                    Child = new TextBlock
                    {
                        Text = mark, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = Math.Max(5, cell * 0.18), Foreground = markBrush,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                });
            // CLAUDE-CHOICE(stash-pricing-mark): an item being priced from the tab (a right or left click) shows "..." in its corner until its price is in.
            var pricing = _stashPricing.Contains(item);
            // Round 64. CLAUDE-CHOICE(shop-grid-marks-wrong-only): on a tab of his shop the lit items are the ones whose asking price is wrong - an arrow, the price to
            // ask and their ring in the verdict's colour - and not the notable ones | IMPLIES: a notable item he asks the right price for looks like any other there.
            var ask = tab.ShopPage && AskMark(item) is { } marked ? marked : ((string Arrow, Brush Ink, double To)?)null;
            var notable = item.Notable && !tab.ShopPage;
            // CLAUDE-CHOICE(spent-tablet-grey): a tablet with uses spent is dim, with its uses ("7/10") where a price would be | IMPLIES: it is seen at a glance which
            // ones the prices leave out.
            var spent = TabletStats.IsSpent(it) ? $"{TabletStats.UsesOf(it)}/{TabletStats.FullUses(it)}" : null;
            var fits = Math.Max(6, cell * 0.2);
            var label = pricing ? "···" : spent is not null ? spent
                : ask is { } a0 ? a0.Arrow + " " + StashLabel(a0.To, w * cell - 4 * gap - 2 - fits, fits)
                : item.Price?.Ex is { } ex ? StashLabel(ex, w * cell - 4 * gap - 2, fits) : null;
            if (label != null)
                content.Children.Add(new Border
                {
                    Background = labelBack, CornerRadius = new CornerRadius(cell * 0.08), VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(gap),
                    Child = new TextBlock
                    {
                        Text = label, FontSize = Math.Max(6, cell * 0.2), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.None,
                        FontWeight = pricing ? FontWeights.Normal : FontWeights.SemiBold,
                        Foreground = pricing || spent is not null ? StashRes("OnSurfaceMuted") : ask is { } a1 ? a1.Ink : notable ? divine : StashRes("OnSurface"),
                    },
                });
            var inGroup = ringed is { } g0 && InGroup(item, g0) || bracketLit && InBracket(item);
            var found = ReferenceEquals(item, _stashFound) && ringed is null || inGroup;
            var box = new Border
            {
                Width = Math.Max(1, w * cell - 2 * gap),
                Height = Math.Max(1, h * cell - 2 * gap),
                CornerRadius = new CornerRadius(cell * 0.12),
                Background = notable ? StashRes("StashNotableFill") : StashRes("StashCellFill"),
                BorderBrush = found ? StashRes("AccentIndigo") : ask is { } a2 ? a2.Ink : notable ? StashRes("StashNotableRim") : CellRim(it),
                BorderThickness = new Thickness(found || ask is not null ? 2.5 : it.Rarity is "Normal" or "Magic" or "Rare" or "Unique" || notable ? 1.5 : 1),
                Effect = notable ? new System.Windows.Media.Effects.DropShadowEffect { Color = glow, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.35 } : null,
                Child = content,
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = !lit && spent is null || inGroup ? 1 : spent is not null ? 0.4 : 0.3,
            };
            // The hover card (03b) is built when it opens, from the item as it is then (its latest price), so a redraw while a run prices costs nothing.
            // CLAUDE-CHOICE(hover-built-on-open): the ToolTip is made empty and filled on ToolTipOpening. | IMPLIES: a card already open is not rebuilt
            // when the item's price comes in; the next hover shows it.
            var tip = new ToolTip();
            Theme.Motion.GrowOnOpen(tip); // UAN6: the hover box grows in from its corner as it fades in (160 ms)
            box.ToolTip = tip;
            var hovered = item;
            box.ToolTipOpening += (_, _) => tip.Content = Tooltip(hovered);
            _stashBoxes[item] = box;
            // Dillon 12-06 01:15: "it kind of does display the information, but maybe it's a bit slow on getting it to display, so it probably
            // should show up faster." The hover box opens at once.
            ToolTipService.SetInitialShowDelay(box, 0);
            ToolTipService.SetBetweenShowDelay(box, 0);
            // CLAUDE-CHOICE(hover-stays): the hover box stays up to a minute while the mouse rests on the item, long enough to read its mods.
            ToolTipService.SetShowDuration(box, 60_000);
            // Dillon 12-06 01:18: "I'd love if you clicked an item inside of your stash tab. It opens it up for price checking as well for it all."
            // 12-06 03:26: "if you right click the item, it just does the price check for you instantly, and it updates on the icon. If you left click
            // it, it takes it over to the actual price check window for it all."
            var picked = item;
            box.MouseLeftButtonUp += async (_, _) => await OpenInPriceCheckAsync(picked);
            box.MouseRightButtonUp += async (_, a) =>
            {
                a.Handled = true;
                await PriceStashItemAsync(picked);
            };
            Canvas.SetLeft(box, cx * cell + gap);
            Canvas.SetTop(box, cy * cell + gap);
            GridCanvas.Children.Add(box);
        }
    }

    // Dillon 12-06 05:12: "There'd be great to have a zoom function on the different stash tabs as well." The Stash tabs page's "-" and "+" make the grid's
    // cells smaller or bigger, for every tab (one grid draws each tab); the hover boxes keep their size. 100% is the whole tab fitted to the space, as the
    // grid was before; above it the grid scrolls.
    // CLAUDE-CHOICE(stash-zoom-steps): 50% to 300% in 10% steps (300% so a quad tab's small cells can be read; 50% leaves room around a small tab).
    const int StashZoomMin = 50, StashZoomMax = 300, StashZoomStep = 10;
    // CLAUDE-CHOICE(stash-zoom-saved): the zoom is saved in data/stash-zoom.txt (one number, the percent), so it is the same after a restart; it is not
    // in settings.json.
    int _stashZoom = LoadStashZoom();

    static string StashZoomFile => Paths.Data("stash-zoom.txt");

    static int LoadStashZoom()
    {
        try
        {
            if (File.Exists(StashZoomFile) && int.TryParse(File.ReadAllText(StashZoomFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var saved))
                return Math.Clamp((int)Math.Round(saved / (double)StashZoomStep) * StashZoomStep, StashZoomMin, StashZoomMax);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The stash zoom was not read ({ex.Message}); it starts at 100%.");
        }
        return 100;
    }

    void StashZoom_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var way))
            SetStashZoom(_stashZoom + way * StashZoomStep);
    }

    // CLAUDE-CHOICE(stash-zoom-reset): a double click on the percent sets the zoom back to 100%.
    void StashZoomText_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (args.ClickCount == 2) SetStashZoom(100);
    }

    void SetStashZoom(int percent)
    {
        percent = Math.Clamp(percent, StashZoomMin, StashZoomMax);
        if (percent == _stashZoom) return;
        _stashZoom = percent;
        ApplyStashZoom();
        try { File.WriteAllText(Paths.EnsureParent(StashZoomFile), _stashZoom.ToString(CultureInfo.InvariantCulture)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The stash zoom was not saved ({ex.Message}); it stays {_stashZoom}% while the app runs.");
        }
    }

    void StashScroll_SizeChanged(object sender, SizeChangedEventArgs args) => ApplyStashZoom();

    /// <summary>The grid's square side: the space's shorter side (less a pixel, so 100% never shows a scroll bar) times the zoom.</summary>
    void ApplyStashZoom()
    {
        // The biggest the grid's own shape fits: a square for a tab, wider than high for a Waystone page (round 60) or a packed tab of few rows.
        var fit = Math.Max(0, Math.Min((StashScroll.ActualWidth - 1) / GridCanvas.Width, (StashScroll.ActualHeight - 1) / GridCanvas.Height));
        StashView.Width = GridCanvas.Width * fit * _stashZoom / 100.0;
        StashView.Height = GridCanvas.Height * fit * _stashZoom / 100.0;
        StashZoomText.Text = $"{_stashZoom}%";
        StashZoomOut.IsEnabled = _stashZoom > StashZoomMin;
        StashZoomIn.IsEnabled = _stashZoom < StashZoomMax;
    }

    // Dillon 12-06 ~10:00: "Something else, you put a zoom on the stash tabs tab, like the little plus button. But I was kind of hoping I'd be able to do
    // this with like the scroll wheel to zoom me in, and then like if I click mouse button 3 and drag it, it would like drag around the screen, would sort of
    // be what I expect, rather than just like buttons to zoom in and out."
    // CLAUDE-CHOICE(stash-zoom-buttons-kept): his "rather than just like buttons" read as adding the wheel and drag, not removing the buttons; the "-" / "+"
    // and the percent (a double click sets 100%) stay as they were. | IMPLIES: three ways to zoom; the buttons go only if he says so.

    /// <summary>The wheel's turn not yet made into a zoom step (a fine-grained wheel or touchpad sends less than a notch at a time).</summary>
    int _stashWheelRest;

    /// <summary>The mouse wheel over the stash grid zooms it (SetStashZoom, so the percent and the saved zoom stay right), keeping the point under the pointer
    /// under the pointer; the grid no longer scrolls with the wheel.</summary>
    // CLAUDE-CHOICE(stash-wheel-zoom): one wheel notch = one 10% step; no modifier key needed. | IMPLIES: the wheel never scrolls the grid; the scroll bars
    // and the middle-button drag move it.
    // CLAUDE-CHOICE(stash-wheel-notch): a notch is the wheel's standard 120; smaller turns add up until they make one (Delta / 120, the rest kept).
    // | IMPLIES: a touchpad zooms one step per notch's worth of travel, not one step per event.
    void StashScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs args)
    {
        args.Handled = true;
        _stashWheelRest += args.Delta;
        var steps = _stashWheelRest / System.Windows.Input.Mouse.MouseWheelDeltaForOneLine;
        _stashWheelRest %= System.Windows.Input.Mouse.MouseWheelDeltaForOneLine;
        if (steps == 0 || StashView.ActualWidth <= 0 || StashView.ActualHeight <= 0) return;

        // Where the pointer is, in the scroll view and as a share of the grid's size, before the zoom.
        var pointer = args.GetPosition(StashScroll);
        var onGrid = args.GetPosition(StashView);
        var shareX = onGrid.X / StashView.ActualWidth;
        var shareY = onGrid.Y / StashView.ActualHeight;

        var before = _stashZoom;
        SetStashZoom(_stashZoom + steps * StashZoomStep);
        if (_stashZoom == before) return;

        // After the layout takes the new size, scroll so the same point of the grid is back under the pointer.
        StashScroll.UpdateLayout();
        var now = StashView.TranslatePoint(new Point(shareX * StashView.ActualWidth, shareY * StashView.ActualHeight), StashScroll);
        StashScroll.ScrollToHorizontalOffset(StashScroll.HorizontalOffset + now.X - pointer.X);
        StashScroll.ScrollToVerticalOffset(StashScroll.VerticalOffset + now.Y - pointer.Y);
    }

    // CLAUDE-CHOICE(stash-middle-drag): the middle button (mouse button 3) held on the grid and dragged moves the view with the pointer (the content follows
    // it), the mouse captured and the cursor the four-way move cursor (Cursors.ScrollAll) while dragging; letting go, or losing the capture, ends it. The left
    // and right buttons are not touched (an item's left click and right click work as before). | IMPLIES: the middle button does nothing else on the grid.
    bool _stashPanning;
    Point _stashPanLast;

    // Round 47 (his "when I zoom in, I can't really pan to the notables"): the left button dragged moves the view too, once it has moved a few pixels
    // and the grid is bigger than its space; a left click that does not move still opens the item on the Price check page.
    // CLAUDE-CHOICE(stash-left-drag-pan): 6 px of travel starts a drag | IMPLIES: a drag that starts on an item does not open it.
    bool _stashLeftDown, _stashLeftPanned;
    Point _stashLeftStart;

    void StashScroll_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (args.ChangedButton == System.Windows.Input.MouseButton.Left)
        {
            (_stashLeftDown, _stashLeftPanned, _stashLeftStart) = (true, false, args.GetPosition(StashScroll));
            return;
        }
        if (args.ChangedButton != System.Windows.Input.MouseButton.Middle) return;
        args.Handled = true;
        if (_stashPanning || !StashScroll.CaptureMouse()) return;
        _stashPanning = true;
        _stashPanLast = args.GetPosition(StashScroll);
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.ScrollAll;
    }

    void StashScroll_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs args)
    {
        if (!_stashPanning && _stashLeftDown && args.LeftButton == System.Windows.Input.MouseButtonState.Pressed
            && (StashScroll.ScrollableWidth > 0 || StashScroll.ScrollableHeight > 0)
            && (args.GetPosition(StashScroll) - _stashLeftStart).Length > 6 && StashScroll.CaptureMouse())
        {
            (_stashPanning, _stashLeftPanned, _stashPanLast) = (true, true, args.GetPosition(StashScroll));
            System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.ScrollAll;
        }
        if (!_stashPanning) return;
        var at = args.GetPosition(StashScroll);
        StashScroll.ScrollToHorizontalOffset(StashScroll.HorizontalOffset - (at.X - _stashPanLast.X));
        StashScroll.ScrollToVerticalOffset(StashScroll.VerticalOffset - (at.Y - _stashPanLast.Y));
        _stashPanLast = at;
        args.Handled = true;
    }

    void StashScroll_PreviewMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (args.ChangedButton == System.Windows.Input.MouseButton.Left)
        {
            _stashLeftDown = false;
            if (!_stashLeftPanned) return; // a click: the item's own left click opens it
            _stashLeftPanned = false;
            args.Handled = true; // the drag's end opens nothing
            EndStashPan();
            return;
        }
        if (args.ChangedButton != System.Windows.Input.MouseButton.Middle || !_stashPanning) return;
        args.Handled = true;
        EndStashPan();
    }

    void StashScroll_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs args)
    {
        // The event bubbles up from the grid's items too; only the scroll view's own capture ending ends the drag.
        if (_stashPanning && !StashScroll.IsMouseCaptured) EndStashPan();
    }

    void EndStashPan()
    {
        if (!_stashPanning) return;
        _stashPanning = false;
        System.Windows.Input.Mouse.OverrideCursor = null;
        if (StashScroll.IsMouseCaptured) StashScroll.ReleaseMouseCapture();
    }

    /// <summary>The stash grid's short label, in the currency "Prices in" chose (Engine.FormatShort).</summary>
    string Short(double ex) => _e.FormatShort(ex);

    /// <summary>
    /// The price on an item's label in the stash grid: Core's short label ("57.9K", "4.2d") with its currency's word when the item is wide enough for it
    /// ("57.9K ex", "4.2 div"), as the legend and the 03 mock-up show it (the price tool session's review of 03, finding 5).
    /// CLAUDE-CHOICE(label-unit-when-room): the word goes in when the whole label fits the item's width at the label's size; otherwise Core's short label
    /// as it was (CLAUDE-CHOICE short-label in Engine.FormatShort). | IMPLIES: at 100% a 1-wide item reads "57.9K", a 2-wide one "57.9K ex"; zooming in
    /// can add the word.
    /// </summary>
    string StashLabel(double ex, double width, double fontSize)
    {
        var shortText = Short(ex);
        if (shortText.StartsWith('<')) return shortText;
        var unit = _e.FormatUnit(ex);
        var number = unit is "divine" or "chaos" && shortText.Length > 1 ? shortText[..^1] : shortText;
        var full = number + " " + unit switch { "divine" => "div", "chaos" => "c", _ => "ex" };
        var measured = new FormattedText(full, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), fontSize, Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return measured.Width <= width ? full : shortText;
    }

    /// <summary>The stash items being priced from the tab by a click (shown "..." on their icons; a second click on one waits for the first).</summary>
    readonly HashSet<PricedItem> _stashPricing = [];

    /// <summary>
    /// A left click: the stash item opened on the Price check page and priced there (CheckTradeItemAsync, the price check page's); when that check is done,
    /// its price goes back onto the stash tab too (Dillon 12-06 03:26: "Then it should also update on the stash tab because I now know the price of it.").
    /// CLAUDE-CHOICE(stash-takes-check-price): the stash item takes the check's normalized price when that ran and worked (his T8 default, "one search,
    /// the normalized one"), else the check's first price (CheckEntry.Primary); a check that failed leaves the item's earlier price as it was.
    /// </summary>
    async Task OpenInPriceCheckAsync(PricedItem stashItem)
    {
        var item = stashItem.Listing.Item;
        var marked = _stashPricing.Add(stashItem);
        if (marked) RedrawStash();
        try
        {
            await CheckTradeItemAsync(item);
            // The entry CheckTradeItemAsync made for this item: the newest one in the running list with this very item, finished.
            if (_checks.FirstOrDefault(c => ReferenceEquals(c.Item, item) && !c.Busy) is { } entry)
            {
                var result = entry.Normalized is { Kind: not "error" } normalized ? normalized : entry.Primary;
                if (result is { Kind: not "error" }) SetStashPrice(stashItem, result);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Pricing {item.DisplayName} failed: {ex.Message}";
            Log.Error("stash", $"Opening {item.DisplayName} from the stash tab for a price check failed: " + ex.Message, ex, new { item.BaseType, item.Rarity, item.ItemLevel });
        }
        finally
        {
            if (marked) _stashPricing.Remove(stashItem);
            RedrawStash();
        }
    }

    /// <summary>
    /// A right click: the item priced right there, with no page switch, the way "Price check the tabs" prices each item (its tiers learned, then
    /// Pricer.PriceAsync with its own listing left out); its price shows on its icon and in its hover box, and its tab's totals and the notable list update.
    /// Dillon 12-06 03:26: "if you right click the item, it just does the price check for you instantly, and it updates on the icon."
    /// CLAUDE-CHOICE(right-click-reprices): an item already priced is priced again (a fresh price, his 12-05 21:26 "it just needs to reset each time");
    /// a right click on an item already being priced does nothing.
    /// CLAUDE-CHOICE(right-click-fresh): the pricer's within-a-refresh memory is cleared first, as a price check clears it - except while "Price check the
    /// tabs" runs, so that run never searches the same thing twice.
    /// CLAUDE-CHOICE(right-click-error-keeps): a failed price leaves the item's earlier price, and the status line says why (Log.Error "stash").
    /// </summary>
    async Task PriceStashItemAsync(PricedItem stashItem)
    {
        var item = stashItem.Listing.Item;
        if (_e.Stats is null || _e.Names is null) return; // still starting
        if (!_stashPricing.Add(stashItem)) return;
        StatusText.Text = $"Pricing {item.DisplayName} ...";
        RedrawStash();
        try
        {
            if (_work == null) _e.Pricer.BeginRefresh();
            _e.LearnTiers(item);
            // CLAUDE-CHOICE(right-click-as-check): the right click prices the item as the Price check page does - the searches Settings sets (A or B),
            // "This base only" by its Settings default - and the icon takes the price a left click would give it (stash-takes-check-price), so both
            // clicks give the same number (the stash tabs' "Price check" run keeps to the catalogue). His "it just does the price check for you instantly".
            // Accurate as the Price check page's default (Settings' "Price check default", PricingSettings.AccurateByDefault), as the price check does
            // (MainWindow.PriceCheck.cs) - asked by the price tool session, 12-06.
            // CLAUDE-CHOICE(shop-right-click-at-100): a right click on a gear item of his shop prices it as the shop's read does (every number at 100% of
            // its own, round 115), so the price held against his asking price is the same whichever priced it; anywhere else, and his Waystones and
            // tablets, as before | IMPLIES: a shop item's right click and its left click (the Price check page, 90%) can give two prices.
            var inShopGear = _tabs.Any(t => t.ShopPage && t.Items.Contains(stashItem))
                             && !_e.Waystones.Prices(item, PriceOptions.Default) && !_e.Tablets.Prices(item, PriceOptions.Default);
            var result = inShopGear ? await PriceShopItemAsync(item, stashItem.Listing.Id, CancellationToken.None)
                : await PriceAsCheckedAsync(item, stashItem.Listing.Id, CancellationToken.None);
            SetStashPrice(stashItem, result);
            StatusText.Text = $"{item.DisplayName}: {_e.Format(result.Ex)} ({result.Kind}: {result.Detail})";
            Log.Info($"Stash price check (right click): {item.DisplayName} ({stashItem.Listing.StashName}, column {stashItem.Listing.X + 1}, row {stashItem.Listing.Y + 1}): {_e.Format(result.Ex)}");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Pricing {item.DisplayName} failed: {ex.Message}";
            Log.Error("stash", $"Pricing {item.DisplayName} from the stash tab (right click) failed: " + ex.Message, ex,
                new { stashItem.Listing.Id, stashItem.Listing.StashName, item.BaseType, item.Rarity, item.ItemLevel });
        }
        finally
        {
            _stashPricing.Remove(stashItem);
            RedrawStash();
        }
    }

    /// <summary>A price for one stash item from a click, flagged notable as the tab's own pricing flags it.</summary>
    void SetStashPrice(PricedItem stashItem, PriceResult result)
    {
        stashItem.Price = result;
        stashItem.Notable = result.Ex is { } ex && ex >= _e.ThresholdEx;
    }

    /// <summary>The tabs' list (their totals), the notable list and the selected tab drawn again, the selection kept.</summary>
    void RedrawStash() => ShowTabs(keepSelection: true);

    /// <summary>
    /// The hover card: the whole item (03b; Dillon 12-06: "it should look like the one we designed for the price check tab"; approved: "I think the hover
    /// looks good, by the way. I think that's a good use of it."): its picture and name in its rarity's colour, its kind and where it is; its figures -
    /// Dillon 12-06 01:15: "for like armor and weapons, it's important to also display like the energy shield total and the like weapon damage total,
    /// because that's really what we were filtering by, like DPS and physical DPS for like weapons and all that. Wands is a bit different because they
    /// don't have like inherent DPS for them" - weapons their damage per second (physical and elemental), armour its defences, with its item level,
    /// sockets and requirements; implicit, augments, corruption and granted skill; prefixes and suffixes with their tiers; the price, his listed price
    /// and the click hint.
    /// </summary>
    object Tooltip(PricedItem item)
    {
        var it = item.Listing.Item;
        var l = item.Listing;
        var muted = StashRes("OnSurfaceMuted");
        var faint = StashRes("OnSurfaceFaint");
        var outline = StashRes("Outline");
        var modBrush = StashRes("Mod");
        // CLAUDE-CHOICE(hover-width): 410 wide - the mock-up's 430 less the shared ToolTip style's padding, inside its 460 limit (Controls.xaml).
        var card = new StackPanel { Width = 410, Margin = new Thickness(4, 6, 4, 4) };

        // The picture, the name in the rarity's colour and the base after it, then "Helmet · Rare · dump 1, column 1, row 1".
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var picture = new Border
        {
            Width = 48, Height = 48, CornerRadius = new CornerRadius(8), Background = StashRes("Canvas"), BorderBrush = RarityBrush(it, rim: true),
            BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        if (StashIcon(it) is { Length: > 0 } icon)
        {
            var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(2) };
            picture.Child = image;
            // This hover card's own picture: the card is made for this item alone (built again at each opening), so it never shows another's.
            StashItemPicture(icon, p => image.Source = p, () => true);
        }
        // Round 60: a Waystone's card has its numbers for figures (Monster Rarity, Monster Effectiveness, Item Rarity and the rest), no boxes for what it
        // cannot have, and its lines in one list, as a copy does not say which are prefixes.
        var waystone = WaystoneStats.TierOf(it) is not null;
        var tablet = TabletStats.IsTablet(it); // round 64: the same for a tablet, its uses its figure
        var oneList = waystone || tablet;
        DockPanel.SetDock(picture, Dock.Left);
        head.Children.Add(picture);
        var title = new TextBlock { FontSize = 15, TextWrapping = TextWrapping.Wrap };
        var named = it.Name.Length > 0;
        title.Inlines.Add(new System.Windows.Documents.Run(named ? it.Name : it.TypeLine) { Foreground = RarityBrush(it, rim: false), FontWeight = FontWeights.SemiBold });
        if (named) title.Inlines.Add(new System.Windows.Documents.Run(" " + it.BaseType) { Foreground = muted });
        var kind = string.Join(" · ", new[] { _e.Names?.ItemClass(it.BaseType) is { } cls ? cls == "TowerAugmentation" ? "Tablet" : CraftClassName(cls) : "", it.Rarity, waystone && it.Corrupted ? "corrupted" : "", $"{l.StashName}, column {l.X + 1}, row {l.Y + 1}" }.Where(x => x.Length > 0));
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, StashText(kind, 11, muted, margin: new Thickness(0, 2, 0, 0)) } });
        card.Children.Add(head);

        // The figures: damage or defences, item level, quality, sockets, stack; what it requires on the right.
        var figures = new WrapPanel();
        void Figure(string label, string value)
        {
            figures.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 0, 18, 4),
                Children = { StashText(label, 11, muted), StashText(value, 18, StashRes("OnSurface"), FontWeights.SemiBold) },
            });
        }
        if (it.IsWeapon)
        {
            Figure("Damage per second", $"{it.Dps ?? (it.Pdps ?? 0) + (it.Edps ?? 0):0.#}");
            if (it.Pdps is > 0) Figure("Physical", $"{it.Pdps:0.#}");
            if (it.Edps is > 0) Figure("Elemental", $"{it.Edps:0.#}");
        }
        if (waystone)
            foreach (var part in it.Properties.Select(p => p.Split(": ", 2)).Where(p => p.Length == 2)
                         .OrderBy(p => Array.IndexOf(["Monster Rarity", "Monster Effectiveness", "Item Rarity"], p[0]) is >= 0 and var at ? at : 9)) Figure(part[0], part[1]);
        if (tablet && TabletStats.UsesOf(it) is { } uses) Figure("Uses", $"{uses} of {TabletStats.FullUses(it)}");
        // The defences as the game shows them (the "Shown" ones), else the site's sums.
        if ((it.EnergyShieldShown ?? it.EnergyShield) is > 0 and var es) Figure("Energy Shield", $"{es:0}");
        if ((it.ArmourShown ?? it.Armour) is > 0 and var ar) Figure("Armour", $"{ar:0}");
        if ((it.EvasionShown ?? it.Evasion) is > 0 and var ev) Figure("Evasion", $"{ev:0}");
        if (it.ItemLevel > 0) Figure("Item level", it.ItemLevel.ToString(CultureInfo.InvariantCulture));
        if (it.Quality > 0) Figure("Quality", $"+{it.Quality}%");
        if (it.StackSize > 1) Figure("Stack", it.StackSize.ToString(CultureInfo.InvariantCulture));
        if (it.Sockets > 0)
        {
            var rings = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            for (var s = 0; s < it.Sockets; s++)
            {
                var filled = s < it.Socketed.Count && it.Socketed[s].Name.Length > 0;
                rings.Children.Add(new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 4, 0),
                    BorderBrush = StashRes("OutlineStrong"), Background = filled ? modBrush : Brushes.Transparent,
                    ToolTip = filled ? it.Socketed[s].Name : "empty",
                });
            }
            figures.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 18, 4), Children = { StashText($"Sockets {it.Sockets}", 11, muted), rings } });
        }
        var needs = new List<string>();
        if (it.RequiredLevel > 0) needs.Add($"Level {it.RequiredLevel}");
        if (it.RequiredStr > 0) needs.Add($"{it.RequiredStr} Str");
        if (it.RequiredDex > 0) needs.Add($"{it.RequiredDex} Dex");
        if (it.RequiredInt > 0) needs.Add($"{it.RequiredInt} Int");
        if (figures.Children.Count > 0 || needs.Count > 0)
        {
            var box = new DockPanel();
            if (needs.Count > 0)
            {
                var requires = new StackPanel { Margin = new Thickness(8, 0, 0, 4), Children = { StashText("Requires", 11, muted), StashText(string.Join(", ", needs), 13, StashRes("OnSurface"), FontWeights.SemiBold, new Thickness(0, 4, 0, 0)) } };
                foreach (TextBlock t in requires.Children) t.TextAlignment = TextAlignment.Right;
                DockPanel.SetDock(requires, Dock.Right);
                box.Children.Add(requires);
            }
            box.Children.Add(figures);
            card.Children.Add(new Border
            {
                BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 4),
                Margin = new Thickness(0, 0, 0, 12), Child = box,
            });
        }

        // Implicit, augments, corruption, granted skill: two by two, "none" when the item has none.
        var others = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(4, 0, 4, 12) };
        void Other(string label, IReadOnlyList<string> lines, string none)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 12, 6) };
            cell.Children.Add(StashText(label.ToUpperInvariant(), 10.5, muted, FontWeights.Medium));
            if (lines.Count == 0) cell.Children.Add(StashText(none, 12, faint));
            foreach (var line in lines) cell.Children.Add(StashText(line, 12, modBrush));
            others.Children.Add(cell);
        }
        var socketed = it.Socketed.Where(s => s.Name.Length > 0).Select(s => s.Name).ToList();
        var empty = Math.Max(0, it.Sockets - socketed.Count);
        var augments = socketed.Concat(it.Anointments.Select(m => m.Text)).ToList();
        if (empty > 0) augments.Add($"{empty} socket{(empty == 1 ? "" : "s")}, empty");
        // CLAUDE-CHOICE(hover-corruption-lines): a corrupted item's enchant lines other than an anointment are its corruption; a corrupted item with none
        // reads "corrupted". | IMPLIES: an uncorrupted item's other enchants are not shown in the four boxes (its anointment is, under Augments).
        var corruption = it.Corrupted
            ? it.EnchantLines.Where(m => !it.Anointments.Contains(m)).Select(m => m.Text).DefaultIfEmpty("corrupted").ToList()
            : [];
        Other("Implicit", it.ImplicitLines.Select(m => m.Text).ToList(), "none");
        Other("Augments", augments, "none");
        Other("Corruption", corruption, "not corrupted");
        Other("Granted skill", it.GrantedSkills, "none");
        if (!oneList) card.Children.Add(others);

        // The affixes: prefixes and suffixes, each line with its tier's pill (the tier's P or S says its side).
        // CLAUDE-CHOICE(hover-affix-slots): "of 3" for a rare, "of 1" for a magic item (the game's slots); a unique's or another item's affix lines,
        // and any line whose side is not known, go under "Modifiers" with no count. | IMPLIES: a rare with a line of unknown side shows it under
        // Modifiers, not counted in its prefixes or suffixes.
        var affixes = it.Mods.Where(m => m.Kind is "explicit" or "fractured" or "desecrated" or "crafted").ToList();
        static char Side(ItemMod m) => m.Tiers.Select(t => t.Tier).FirstOrDefault(t => t.Length > 0 && t[0] is 'P' or 'S') is { } s ? s[0] : '?';
        int? slots = oneList ? null : it.Rarity switch { "Rare" => 3, "Magic" => 1, _ => null };
        var prefixes = slots is null ? [] : affixes.Where(m => Side(m) == 'P').ToList();
        var suffixes = slots is null ? [] : affixes.Where(m => Side(m) == 'S').ToList();
        var unsided = affixes.Except(prefixes).Except(suffixes).ToList();
        void Group(string name, List<ItemMod> lines, bool always)
        {
            if (lines.Count == 0 && !always) return;
            var top = new DockPanel { Margin = new Thickness(4, 0, 4, 3) };
            var tierWord = StashText("TIER", 11, muted, FontWeights.Medium);
            DockPanel.SetDock(tierWord, Dock.Right);
            if (!oneList) top.Children.Add(tierWord); // a copied Waystone's lines have no tier known
            top.Children.Add(StashText(name, 11, muted, FontWeights.Medium));
            card.Children.Add(top);
            var rows = new StackPanel();
            if (lines.Count == 0) rows.Children.Add(StashText("none", 12.5, faint, margin: new Thickness(12, 5, 12, 5)));
            for (var k = 0; k < lines.Count; k++)
            {
                var mod = lines[k];
                var row = new DockPanel { Margin = new Thickness(12, 5, 10, 5) };
                var tier = mod.Tiers.Count == 0 || oneList ? "" : string.Join("+", mod.Tiers.Select(t => t.Number > 0 ? $"T{t.Number}" : "T?"));
                if (tier.Length > 0)
                {
                    var pill = new Border
                    {
                        BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 1, 7, 1),
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Child = StashText(tier, 10, StashRes("OnSurface")),
                    };
                    DockPanel.SetDock(pill, Dock.Right);
                    row.Children.Add(pill);
                }
                var (glyph, glyphBrush) = mod.IsFractured ? ("", StashRes("VerdictEven")) : mod.IsCrafted ? ("", modBrush) : ("", null);
                if (glyph.Length > 0)
                {
                    var sign = new TextBlock
                    {
                        Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11, Foreground = glyphBrush, VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, 0, 0, 0), ToolTip = mod.IsFractured ? "fractured" : "crafted",
                    };
                    DockPanel.SetDock(sign, Dock.Right);
                    row.Children.Add(sign);
                }
                row.Children.Add(StashText(mod.Text + (mod.IsDesecrated ? "  (desecrated)" : ""), 12.5, modBrush));
                rows.Children.Add(k == 0 ? row : new Border { BorderBrush = outline, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });
            }
            card.Children.Add(new Border
            {
                BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 10), Child = rows,
            });
        }
        if (slots is { } n)
        {
            Group($"PREFIXES {prefixes.Count} OF {n}", prefixes, always: true);
            Group($"SUFFIXES {suffixes.Count} OF {n}", suffixes, always: true);
        }
        Group("MODIFIERS", unsided, always: false);
        // Lines of kinds the boxes above do not hold (sanctified, utility, a rune's own lines), so nothing on the item is left out.
        // Round 153: a granted skill's line (NotableMatcher.SkillLines) is in the Granted skill box above, not again here.
        var rest = it.Mods.Where(m => m.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted" or "implicit" or "enchant" or "skill") && !BondedHidden(m.Text)).Select(m => m.Text).ToList();
        if (rest.Count > 0)
        {
            card.Children.Add(StashText("OTHER LINES", 11, muted, FontWeights.Medium, new Thickness(4, 0, 4, 3)));
            foreach (var line in rest) card.Children.Add(StashText(line, 12, modBrush, margin: new Thickness(4, 0, 4, 2)));
            card.Children.Add(new Border { Height = 8 });
        }

        // The price, his listed price, then how it was priced and the click hint.
        var foot = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        if (l.Price is { } listed)
        {
            var yours = new TextBlock { FontSize = 11, FontWeight = FontWeights.Medium, Foreground = StashRes("OnSurface"), VerticalAlignment = VerticalAlignment.Center };
            yours.Inlines.Add(new System.Windows.Documents.Run("your listed price "));
            yours.Inlines.Add(new System.Windows.Documents.Run($"{listed.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {CurrencyRates.Word(listed.Currency)}")
                { Foreground = ListedBrush(listed.Currency), FontWeight = FontWeights.SemiBold });
            var chip = new Border { Style = (Style)FindResource("Chip"), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center, Child = yours };
            DockPanel.SetDock(chip, Dock.Right);
            foot.Children.Add(chip);
        }
        if (_stashPricing.Contains(item)) foot.Children.Add(StashText("Pricing ...", 13, muted));
        else if (item.Price is { } price)
        {
            var ex = price.Ex ?? 0;
            // Round 47 (his "I want to know how much the stack is"): a priced stack says it is the whole stack's price, and what one is.
            // CLAUDE-CHOICE(stack-price-words): "1.4 chaos for the stack of 7 · 0.2 chaos each" | IMPLIES: the cell's label and the tab total were already
            // the stack's whole (the Currency Exchange's price times the stack); only the words are new.
            var stackWords = it.StackSize > 1 && price.Ex is { } whole && price.Kind == "currency"
                ? $" for the stack of {it.StackSize.ToString("N0", CultureInfo.InvariantCulture)} · {_e.Format(whole / it.StackSize)} each" : "";
            foot.Children.Add(new Border
            {
                Style = (Style)FindResource("Chip"), Padding = new Thickness(10, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = StashText(price.Kind == "not-full" ? "Not full, so not priced" : _e.Format(price.Ex) + stackWords, 12, price.Ex is null ? muted : PriceBrush(ex), FontWeights.SemiBold),
            });
        }
        else foot.Children.Add(StashText("Not priced yet", 13, muted));
        card.Children.Add(new Border { BorderBrush = outline, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = foot });
        if (_tabs.Any(t => t.ShopPage && t.Items.Contains(item)) && AskingPrices.Of(item, _e) is { Verdict: not AskVerdict.NoAsk } asking) // round 64: his asking price against it
            card.Children.Add(StashText(asking.Said, 13, asking.Verdict switch { AskVerdict.TooLow => StashRes("VerdictBetter"), AskVerdict.TooHigh => StashRes("VerdictWorse"), _ => StashRes("OnSurface") },
                FontWeights.Medium, new Thickness(0, 8, 0, 0)));
        if (item.Price is { } how && !_stashPricing.Contains(item))
            card.Children.Add(StashText(how.Kind is "tablet" or "not-full" ? how.Detail : $"{how.Kind}: {how.Detail}", 11, muted, margin: new Thickness(0, 6, 0, 0)));
        card.Children.Add(StashText("right click: price it here · left click: price it on the Price check page", 11, faint, margin: new Thickness(0, 8, 0, 0)));
        return card;
    }

    /// <summary>
    /// A picture from a file on this machine (the check runs' fixtures' icons), read whole and frozen; a web address or a network path (\\host\share)
    /// is refused (NotSupportedException) - since the round 3 check's item 4 no picture is loaded from the web (it was BitmapImage.UriSource).
    /// </summary>
    BitmapImage IconImage(string url)
    {
        if (_icons.TryGetValue(url, out var image)) return image;
        var uri = new Uri(url);
        if (!uri.IsFile || uri.IsUnc) throw new NotSupportedException("only a file on this machine is read");
        image = new BitmapImage();
        using (var file = File.OpenRead(uri.LocalPath))
        {
            image.BeginInit();
            image.StreamSource = file;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
        }
        image.Freeze();
        return _icons[url] = image;
    }

    /// <summary>
    /// A stash item's picture from the game's own files (the round 3 check's item 4): the art path read from the trade site's icon URL (GameArtPaths.FromIcon,
    /// decoded as text - nothing is fetched), the picture put in at once when the reader holds it (GameArtImages.Cached), else asked for
    /// (GameArtImages.ForIconAsync, off the window's thread) and put in on the window's thread when it comes, only if stillWanted says the place still
    /// shows that item. The place keeps its stand-in (the empty, rarity-ringed frame) until then, and when the game has no such picture.
    /// CLAUDE-CHOICE(stash-picture-local-file): an icon that is a file on this machine (the check runs' stash fixture, POE2PT_STASH_FIXTURE) is read from
    /// it, in Claude's check runs only (TestMode) and never a network path, as Item search's find-picture-local-file | IMPLIES: no stash picture loads
    /// from the web or the network; in his app an icon with no art path in it shows the empty frame.
    /// </summary>
    void StashItemPicture(string icon, Action<ImageSource> put, Func<bool> stillWanted)
    {
        var artPath = PoE2PriceTool.GameArt.GameArtPaths.FromIcon(icon);
        if (artPath is null)
        {
            if (TestMode && Uri.TryCreate(icon, UriKind.Absolute, out var local) && local.IsFile && !local.IsUnc)
                try { put(IconImage(icon)); }
                catch (Exception ex) when (ex is UriFormatException or NotSupportedException or IOException or UnauthorizedAccessException or FormatException) { }
            return;
        }
        if (PoE2PriceTool.App.Art.GameArtImages.Cached(artPath) is { } now)
        {
            put(now);
            return;
        }
        _ = Later();

        async Task Later()
        {
            ImageSource? picture;
            try { picture = await PoE2PriceTool.App.Art.GameArtImages.ForIconAsync(icon); } // resumes on the window's thread
            catch (Exception ex)
            {
                Log.Warn($"Stash: the picture {artPath} was not read from the game's art ({ex.Message.TrimEnd('.')})");
                return;
            }
            if (picture is not null && stillWanted()) put(picture);
        }
    }

    /// <summary>The text StashItemPicture reads an item's art path from: its icon's address, or for a copied item (round 60: it has none) its base's art.</summary>
    static string StashIcon(TradeItem it) => it.Icon.Length > 0 ? it.Icon : it.BaseArt.Length > 0 ? "/image/" + it.BaseArt : "";

    /// <summary>
    /// A notable row's picture as the row is made: the one in hand at once (StashItemPicture), else null - the frame stays empty - and the list is drawn
    /// again when it comes (StashNotablesAgain), the row given its picture then if it is still on the list.
    /// </summary>
    ImageSource? StashNotablePicture(PricedItem item)
    {
        var icon = StashIcon(item.Listing.Item);
        if (icon.Length == 0) return null;
        ImageSource? inHand = null;
        var making = true;
        StashItemPicture(icon, p =>
        {
            if (making) inHand = p;
            else StashNotablesAgain();
        }, () => NotableList.ItemsSource is IEnumerable<NotableRow> rows && rows.Any(r => ReferenceEquals(r.Item, item))
            || AskList.ItemsSource is IEnumerable<AskRow> asks && asks.Any(r => ReferenceEquals(r.Item, item)));
        making = false;
        return inHand;
    }

    bool _stashNotablesAgain;

    /// <summary>
    /// The notable list's rows given the pictures that came since they were made: once for every burst of arrivals (the reader makes a batch in one
    /// open), at the window's Background priority. Each row gets only its own item's picture (by its icon's art path); the selected row stays selected.
    /// CLAUDE-CHOICE(stash-notable-pictures-again): the list's rows are made again with their pictures (a record's copy), as the currency icons draw the
    /// page again (StashCurrencyIcon), rather than a picture holder the row template binds to | IMPLIES: the list may jump back to its top when pictures
    /// arrive while he has scrolled it (only in the first seconds after the page is drawn, as for the currency icons); MainWindow.xaml is unchanged.
    /// </summary>
    void StashNotablesAgain()
    {
        if (_stashNotablesAgain) return;
        _stashNotablesAgain = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _stashNotablesAgain = false;
            if (AskList.ItemsSource is List<AskRow> asks && asks.Any(r => r.Picture is null)) ShowAskCard((TabList.SelectedItem as TabRow)?.Tab); // round 64: the same for his shop's card
            if (NotableList.ItemsSource is not List<NotableRow> rows) return;
            var keep = (NotableList.SelectedItem as NotableRow)?.Item;
            var again = rows.Select(r => r.Picture is null && StashIcon(r.Item.Listing.Item) is { Length: > 0 } icon
                && PoE2PriceTool.App.Art.GameArtImages.Cached(PoE2PriceTool.GameArt.GameArtPaths.FromIcon(icon)) is { } p ? r with { Picture = p } : r).ToList();
            if (again.SequenceEqual(rows, ReferenceEqualityComparer.Instance)) return;
            NotableList.ItemsSource = again;
            NotableList.SelectedItem = again.FirstOrDefault(n => ReferenceEquals(n.Item, keep));
        });
    }

    /// <summary>The note on the Stash tabs page (03): the notable price, then what the clicks do (Dillon 12-06 03:26: "if you right click the item, it just
    /// does the price check for you instantly ... If you left click it, it takes it over to the actual price check window"); the rest in its tooltip.</summary>
    void ShowThreshold()
    {
        ThresholdText.Text = $"Notable at {_e.Format(_e.ThresholdEx)} or more (Settings). Right click an item to price it here; left click opens it on Price check, " +
                             "and its price comes back here.";
        ThresholdText.ToolTip = $"Notable at or above {_e.Settings.NotableThreshold.Value.ToString(CultureInfo.InvariantCulture)} {_e.Settings.NotableThreshold.Currency} " +
                                "(change it in Settings). Items without a notable affix (notable-affixes.json) are catalogued without a trade search. " +
                                "Hover an item for the whole item.";
    }

    // ---------- check runs only: the Stash tabs page's check pictures ----------
    // CLAUDE-CHOICE(stash-check-fixture): three hooks that exist for the UI session's check pictures of this page (as POE2PT_DIALOG_SHOTS does for the
    // dialogs, MainWindow.Shot.cs). Each runs only in Claude's check runs (TestMode) with its environment variable set, so the player's app never runs
    // them, and none makes a request:
    //   POE2PT_STASH_FIXTURE=<file.json>  a pretend stash from a file of trade-site fetch results (Listing.Parse), grouped into tabs as
    //                                     PublicTabReader.ReadAsync groups them; a result's extra "checkPrice": {"ex", "how", optional "kind"} gives
    //                                     its item a price, flagged notable as a pricing run flags it (the Engine's ThresholdEx).
    //   POE2PT_STASH_HOVER=<n>            the selected tab's n-th item's hover card (1 = its first, in the tab's top-left-first order), drawn on the
    //                                     window beside the item.
    //   POE2PT_STASH_CONFIRM=<tab|all>    the window before pricing (03c) for that tab, or every tab; nothing is priced whatever is pressed, and it
    //                                     closes by itself after 6 s.
    //   POE2PT_STASH_PROGRESS=<tab>       the progress section and its Stop as a run of that tab shows them, three items in; nothing is priced.
    // | IMPLIES: the hover card in a check picture is a copy laid on the window (a ToolTip is a window of its own, which --snapshot does not draw); a
    // fixture price's kind is "unique" for a unique, "currency" for anything that is not Normal / Magic / Rare, else "similar", unless "kind" is given.

    /// <summary>The fixture (POE2PT_STASH_FIXTURE), loaded in place of a read of the public tabs; then the hover and the window (stash-check-fixture).</summary>
    void LoadStashFixture()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_STASH_FIXTURE") is not { Length: > 0 } file) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            var items = new List<PricedItem>();
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (r.ValueKind != System.Text.Json.JsonValueKind.Object || Listing.Parse(r) is not { } listing) continue;
                var priced = new PricedItem { Listing = listing };
                if (r.TryGetProperty("checkPrice", out var check) && J.Num(check, "ex") is { } ex)
                {
                    var kind = J.Str(check, "kind") is { Length: > 0 } k ? k
                        : listing.Item.Rarity switch { "Unique" => "unique", "Normal" or "Magic" or "Rare" => "similar", _ => "currency" };
                    priced.Price = new PriceResult(kind, ex, 0, J.Str(check, "how"));
                    priced.Notable = ex >= _e.ThresholdEx;
                }
                items.Add(priced);
            }
            _tabs = items
                .DistinctBy(i => i.Listing.Id)
                .GroupBy(i => i.Listing.StashName)
                .Select(g =>
                {
                    var tab = new StashTab { Name = g.Key.Length > 0 ? g.Key : "(no tab name)" };
                    tab.Items.AddRange(g.OrderBy(i => i.Listing.Y).ThenBy(i => i.Listing.X));
                    return tab;
                })
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _stashFound = null;
            ShowTabs();
            StatusText.Text = $"Check run: stash fixture {Path.GetFileName(file)}, {StashItemCount} items in {_tabs.Count} tabs.";
            Log.Info($"Check run: stash fixture {file}: {StashItemCount} items in {_tabs.Count} tabs, {StashPricedCount} priced.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            StatusText.Text = "Check run: the stash fixture was not read: " + ex.Message;
            Log.Warn($"Check run: the stash fixture {file} was not read: {ex.Message}");
            return;
        }
        Dispatcher.BeginInvoke(async () => await StashCheckHooksAsync(), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>POE2PT_STASH_HOVER and POE2PT_STASH_CONFIRM, once the page is laid out (StartPage applied, the zoom fitted).</summary>
    async Task StashCheckHooksAsync()
    {
        if (!TestMode) return; // check runs only, whoever calls it (the review of 03, finding 8)
        await Task.Delay(1500);
        UpdateLayout();
        if (Environment.GetEnvironmentVariable("POE2PT_STASH_HOVER") is { Length: > 0 } hover
            && int.TryParse(hover.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            && TabList.SelectedItem is TabRow { Tab.Items.Count: > 0 } row)
            ShowStashHoverForCheck(row.Tab.Items[Math.Clamp(n, 1, row.Tab.Items.Count) - 1]);
        // POE2PT_STASH_PROGRESS=<tab>: the progress section as a run of that tab draws it three items in, at the pace rules' share a search - nothing is
        // priced and nothing searched (the review of 03, finding 7: the section and its Stop were never pictured).
        if (Environment.GetEnvironmentVariable("POE2PT_STASH_PROGRESS") is { Length: > 0 } prog && _tabs.FirstOrDefault(t => t.Name == prog.Trim()) is { } ptab)
        {
            var plan = MakeStashPlan([ptab]);
            var limits = StashSearchLimits();
            var done = Math.Min(3, plan.Order.Count);
            PriceProgress.Maximum = Math.Max(1, plan.Order.Count);
            PriceProgress.Value = done;
            DrawStashProgress(ptab.Name, done, plan.Order.Count, TimeLeft(Math.Max(0, plan.Searches - 1), [Math.Max(1, limits.Share)]),
                plan.UnpricedOnly, ptab.Items.Count, limits.PaceLine);
            PriceProgressPanel.Visibility = Visibility.Visible;
            StashBusy(PriceTabsButton);
            Log.Info($"Check run: the progress section drawn for {ptab.Name}: {done} of {plan.Order.Count}.");
        }
        if (Environment.GetEnvironmentVariable("POE2PT_STASH_CONFIRM") is { Length: > 0 } which)
        {
            var all = which.Trim().Equals("all", StringComparison.OrdinalIgnoreCase);
            var tabs = all ? _tabs : _tabs.Where(t => t.Name == which.Trim()).ToList();
            if (tabs.Count == 0)
            {
                Log.Warn($"Check run: POE2PT_STASH_CONFIRM names no loaded tab (\"{which}\").");
                return;
            }
            var closer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                foreach (var w in OwnedWindows.OfType<Window>().Where(w => w.Title.StartsWith("Price check", StringComparison.Ordinal)).ToList()) w.Close();
            };
            closer.Start();
            // Never priced in a check run, whatever is pressed.
            _ = ConfirmStashPricing(tabs, all ? null : tabs[0].Name, MakeStashPlan(tabs));
        }
    }

    /// <summary>The hover card of one item laid on the window beside it, in the ToolTip's own look (Controls.xaml), for a check picture.</summary>
    void ShowStashHoverForCheck(PricedItem item)
    {
        if (!_stashBoxes.TryGetValue(item, out var box) || !box.IsVisible) return;
        var card = new Border
        {
            Background = StashRes("Surface"), BorderBrush = StashRes("OutlineStrong"), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusMd"), Padding = new Thickness(12, 8, 12, 8), IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Opacity = 0.55, Color = Colors.Black },
            Child = (UIElement)Tooltip(item),
        };
        card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = card.DesiredSize;
        var right = box.TranslatePoint(new Point(box.ActualWidth + 8, 0), Root);
        var left = box.TranslatePoint(new Point(-8 - size.Width, 0), Root);
        var x = right.X + size.Width <= Root.ActualWidth - 8 ? right.X : Math.Max(8, left.X);
        var y = Math.Max(8, Math.Min(right.Y, Root.ActualHeight - size.Height - 8));
        var layer = new Canvas { IsHitTestVisible = false };
        Canvas.SetLeft(card, x);
        Canvas.SetTop(card, y);
        layer.Children.Add(card);
        Root.Children.Add(layer);
        Log.Info($"Check run: the hover card of {item.Listing.Item.DisplayName} drawn at {x:0}, {y:0}.");
    }

    /// <summary>For --sample: live listings laid out as a pretend tab, so the grid can be checked without an account. Only the items that need
    /// no trade search are priced.</summary>
    async Task LoadSampleAsync()
    {
        var query = new System.Text.Json.Nodes.JsonObject
        {
            ["query"] = new System.Text.Json.Nodes.JsonObject
            {
                ["status"] = new System.Text.Json.Nodes.JsonObject { ["option"] = "available" },
                ["filters"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["type_filters"] = new System.Text.Json.Nodes.JsonObject
                    {
                        ["filters"] = new System.Text.Json.Nodes.JsonObject { ["category"] = new System.Text.Json.Nodes.JsonObject { ["option"] = "currency" } },
                    },
                },
            },
            ["sort"] = new System.Text.Json.Nodes.JsonObject { ["indexed"] = "desc" },
        };
        var search = await _e.Trade.SearchAsync(_e.Settings.League, query);
        var listings = await _e.Trade.FetchAsync(search, search.Ids.Take(30));
        var tab = new StashTab { Name = "sample (live currency listings)" };
        var i = 0;
        foreach (var l in listings)
        {
            tab.Items.Add(new PricedItem { Listing = new Listing { Id = l.Id, StashName = tab.Name, X = i % 12, Y = i / 12 * 2, Price = l.Price, Item = l.Item } });
            i++;
        }
        _tabs = [tab];
        await PriceFreeOnlyAsync(CancellationToken.None);
        StatusText.Text = $"Sample: {tab.Items.Count} live listings, {tab.PricedCount} priced from the exchange, {tab.NotableCount} notable.";
    }

    async Task SnapshotAsync(string path)
    {
        await Task.Delay(4000); // icons finish loading
        UpdateLayout();
        var root = Root;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using (var fs = File.Create(path)) encoder.Save(fs);
        Application.Current.Shutdown();
    }

    // ---------- crafting bases ----------
    // The page (the builder, the list, the cost of an attempt) is MainWindow.Crafting.cs.

    void EditNotable_Click(object sender, RoutedEventArgs args) => Open(Paths.Config("notable-affixes.json"));
    void OpenConfig_Click(object sender, RoutedEventArgs args) => Open(Paths.ConfigDir);

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception) { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true }); }
    }

    // ---------- settings ----------

    // Settings is a pop-up over the dimmed window (the approved mock-up 08, design/mockups/08_settings.png): SettingsLayer at the end of Root in
    // MainWindow.xaml. The cog, the stash's "set your account name first" and any code or --page switch that selects SettingsPage open it; Cancel, the X
    // and Escape close it without saving; Save saves as before and closes it.

    /// <summary>The footer's note while nothing has been saved, refreshed or reloaded (mock-up 08's words).
    /// CLAUDE-CHOICE(settings-footer-words): "a changed tier limit shows the open item again" for the mock-up's "prices the open item again" - Save
    /// redraws the open price check (ShowCheck) and searches nothing | IMPLIES: the note says what the code does.</summary>
    const string SettingsFooterNote = "A changed league reloads the prices across the top; a changed tier limit shows the open item again.";

    /// <summary>The Item search page's browser, hidden while the pop-up is open (its value before), or null while it is closed.</summary>
    Visibility? _browserBeforeSettings;
    bool _settingsHooked;
    bool _settingsSyncing;
    /// <summary>The game folder found by itself and shown in Settings' box while the setting is empty, else null (game-folder-shown-found).</summary>
    string? _gameFolderFound;

    /// <summary>
    /// Opens the Settings pop-up over the page showing, filled from settings.json (what was typed and cancelled before is gone).
    /// CLAUDE-CHOICE(settings-hides-browser): the Item search page's browser is hidden while the pop-up is open - Windows draws a browser over everything
    /// in the window, the dimming and the pop-up too | IMPLIES: over Item search the page behind shows its frame without the trade site until the pop-up
    /// closes.
    /// </summary>
    void OpenSettings()
    {
        Theme.Motion.Settle(SettingsLayer); // UAN2: a pop-up still fading out is closed now, so a cog click then opens it again
        if (SettingsLayer.Visibility == Visibility.Visible) return;
        FillSettings();
        AskClaudeSignInOnOpen(); // the Agent card's Claude Code line: asked once per opening (Agent/MainWindow.AgentSettings.cs)
        _browserBeforeSettings = BrowserHost.Visibility;
        BrowserHost.Visibility = Visibility.Hidden;
        SettingsLayer.Visibility = Visibility.Visible;
        Theme.Motion.PopIn(SettingsCard, SettingsLayer); // UAN2: the backdrop dims in as the card grows from 97% (160 ms)
        _ = ShowSettingsOrbsAsync();
        Dispatcher.BeginInvoke(() => SettingsLayer.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Closes the pop-up; nothing typed in it is saved (Save saves first).</summary>
    void CloseSettings()
    {
        if (SettingsLayer.Visibility != Visibility.Visible) return;
        // UAN2: no clicks or keys at once, then a quicker fade (120 ms) and collapsed - at once in Performance mode; F5: the browser comes back when it has gone
        Theme.Motion.Hide(SettingsLayer, () =>
        {
            if (_browserBeforeSettings is { } before) BrowserHost.Visibility = before;
            _browserBeforeSettings = null;
        });
    }

    void SettingsCancel_Click(object sender, RoutedEventArgs args) => CloseSettings();

    void SettingsLayer_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs args)
    {
        // Escape closes the league list first when it is open, then the pop-up.
        if (args.Key != System.Windows.Input.Key.Escape || LeagueBox.IsDropDownOpen) return;
        args.Handled = true;
        CloseSettings();
    }

    /// <summary>Selecting the (empty, hidden) Settings page - --page 6, or code that still selects it - opens the pop-up and goes back to the page before.</summary>
    void SettingsLayer_Loaded(object sender, RoutedEventArgs args)
    {
        if (_settingsHooked) return;
        _settingsHooked = true;
        Pages.SelectionChanged += SettingsPages_SelectionChanged;
        // CLAUDE-CHOICE(settings-window-size-check): Claude's check runs only (TestMode) - POE2PT_SETTINGS_WINDOW=<width>x<height> (say 1180x700) sizes
        // the window, so a picture with --page 6 shows the pop-up on a short window (the card's body scrolls) | IMPLIES: the player's app never has TestMode.
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_SETTINGS_WINDOW") is { Length: > 0 } size && size.Split('x') is [var w, var h]
            && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
            && double.TryParse(h, NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
        {
            Width = width;
            Height = height;
        }
        ThresholdCurrencyBox.SelectionChanged += ThresholdCurrency_SelectionChanged;
    }

    /// <summary>The exalted / divine pills always hold one choice: a Ctrl+click that clears the chosen one puts it back (the part 1 check's note 5 - Save
    /// wrote "exalted" for a cleared choice).</summary>
    void ThresholdCurrency_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ThresholdCurrencyBox.SelectedIndex < 0 && args.RemovedItems.Count > 0) ThresholdCurrencyBox.SelectedItem = args.RemovedItems[0];
    }

    void SettingsPages_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!ReferenceEquals(args.OriginalSource, Pages) || !ReferenceEquals(Pages.SelectedItem, SettingsPage)) return;
        var before = args.RemovedItems.Count > 0 && args.RemovedItems[0] is TabItem t && Pages.Items.Contains(t) ? t : Pages.Items[0];
        OpenSettings();
        Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(Pages.SelectedItem, SettingsPage)) Pages.SelectedItem = before;
        });
    }

    /// <summary>The exalted and divine orbs' pictures in the "notable at or above" choice (the game's own art; empty until they come).</summary>
    async Task ShowSettingsOrbsAsync()
    {
        try
        {
            SettingsExaltedIcon.Source ??= await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync("Exalted Orb");
            SettingsDivineIcon.Source ??= await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync("Divine Orb");
        }
        catch (Exception ex)
        {
            Log.Error("settings", "the orbs' pictures in Settings did not load", ex);
        }
    }

    /// <summary>An A / B card's words: the choice's name in bold, what it searches under it in the muted colour.</summary>
    TextBlock SettingsChoiceText(string name, string what)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 18 };
        text.Inlines.Add(new System.Windows.Documents.Run(name) { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new System.Windows.Documents.LineBreak());
        text.Inlines.Add(new System.Windows.Documents.Run(what) { Foreground = (Brush)FindResource("OnSurfaceMuted") });
        return text;
    }

    /// <summary>A tier chip writes the tier limit's box (UpToTierBox, which Save reads): 1 to 5, or 99 for every tier.</summary>
    void UpToTierChip_Checked(object sender, RoutedEventArgs args)
    {
        if (_settingsSyncing || sender is not RadioButton { Tag: string tier }) return;
        _settingsSyncing = true;
        try { UpToTierBox.Text = tier; }
        finally { _settingsSyncing = false; }
    }

    /// <summary>The box's number lights its chip; a number with no chip (6 to 98, set by hand in settings.json) lights none and is kept.</summary>
    void UpToTierBox_TextChanged(object sender, TextChangedEventArgs args)
    {
        if (_settingsSyncing || UpToTierChips is null) return;
        _settingsSyncing = true;
        try
        {
            var text = UpToTierBox.Text.Trim();
            foreach (var chip in UpToTierChips.Children.OfType<RadioButton>()) chip.IsChecked = Equals(chip.Tag, text);
        }
        finally { _settingsSyncing = false; }
    }

    /// <summary>The "about as good" slider writes its box (AsGoodBox, which Save reads) in whole percents.</summary>
    void AsGoodSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (_settingsSyncing || AsGoodBox is null) return;
        _settingsSyncing = true;
        try { AsGoodBox.Text = Math.Round(args.NewValue).ToString(CultureInfo.InvariantCulture); }
        finally { _settingsSyncing = false; }
    }

    /// <summary>A typed percent moves the slider (to its end when over the slider's 20%).</summary>
    void AsGoodBox_TextChanged(object sender, TextChangedEventArgs args)
    {
        if (_settingsSyncing || AsGoodSlider is null) return;
        if (!double.TryParse(AsGoodBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var band)) return;
        _settingsSyncing = true;
        try { AsGoodSlider.Value = Math.Clamp(band, AsGoodSlider.Minimum, AsGoodSlider.Maximum); }
        finally { _settingsSyncing = false; }
    }

    /// <summary>Browse: Windows' folder picker for the game folder; the folder goes in the box and is checked and saved by Save (CLAUDE-CHOICE(settings-browse)).</summary>
    void BrowseGameFolder_Click(object sender, RoutedEventArgs args)
    {
        var typed = GameFolderBox.Text.Trim().Trim('"');
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Path of Exile 2's folder" };
        if (typed.Length > 0 && Directory.Exists(typed)) picker.InitialDirectory = typed;
        if (picker.ShowDialog(this) == true) GameFolderBox.Text = picker.FolderName;
    }

    void FillSettings()
    {
        AccountBox.Text = _e.Settings.AccountName;
        LeagueBox.ItemsSource = _e.Leagues;
        LeagueBox.Text = _e.Settings.League;
        ThresholdBox.Text = _e.Settings.NotableThreshold.Value.ToString(CultureInfo.InvariantCulture);
        ThresholdCurrencyBox.SelectedIndex = _e.Settings.NotableThreshold.Currency.StartsWith("div", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        UpToTierBox.Text = _e.Settings.UpToTier.ToString(CultureInfo.InvariantCulture);
        var pricing = _e.Settings.Pricing;
        // The cards of mock-up 08: the choice's name in bold, what it searches under it.
        ChecksOneSearch.Content = SettingsChoiceText("A - one search", $"the normalized price (each line at {pricing.SimilarPercent}% of yours) and its listings");
        ChecksTwoSearches.Content = SettingsChoiceText("B - two searches", "the normalized price, and the price at its tiers' lowest rolls");
        var checks = pricing.CheckPrices ?? [];
        ChecksTwoSearches.IsChecked = checks.Contains("normalized", StringComparer.OrdinalIgnoreCase) && checks.Contains("floor", StringComparer.OrdinalIgnoreCase);
        ChecksOneSearch.IsChecked = ChecksTwoSearches.IsChecked != true;
        AsGoodBox.Text = pricing.AsGoodPercent.ToString(CultureInfo.InvariantCulture);
        // Dillon 12-06 03:26: "in the settings, we have to make it so that you can make it this base only on the actual price check, the default."
        ThisBaseOnlyBox.IsChecked = pricing.ThisBaseOnly;
        // Round 54 (MainWindow.CheckSellers.cs): drawn here too, so a settings.json read again shows at once.
        DrawCheckSellers();
        // Dillon 12-06 06:50: "like merge identical lines to be in here".
        MergeLinesBox.IsChecked = pricing.MergeIdenticalLines;
        ShowBondedBox.IsChecked = _e.Settings.ShowBondedModifiers; // T83 (his 12-07 18:1x UTC: "a cog setting which displays bonded modifiers")
        StartBondedCheck(); // T83's check line, check runs only (MainWindow.Bonded.cs)
        // TM13 and TM18 (Dillon 12-06 16:48): "load all this data immediately" / "like performance mode would be great".
        LoadAllAtStartBox.IsChecked = _e.Settings.LoadAllAtStart;
        PerformanceModeBox.IsChecked = _e.Settings.PerformanceMode;
        FillTrackedUniqueRows(); // round 130: a switch a tracked unique (MainWindow.Header.cs)
        // T67 (his 12-07 16:1x UTC): put in use here too, so the start and Reload apply it (MainWindow.StayActive.cs)
        StayActiveBox.IsChecked = _e.Settings.StayActive;
        ApplyStayActive(_e.Settings.StayActive);
        AutoWhisperBox.IsChecked = _e.Settings.AutoWhisper; // D-93 (MainWindow.LiveSearch.cs)
        AlchemyInOffersBox.IsChecked = _e.Settings.AlchemyInOffers; // D-96
        // Round 99 (his 12-21 18:54 UTC "a place to toggle the auto tablet, like table build and the waystone table build"); put in use after Save
        WaystoneTableBox.IsChecked = _e.Settings.WaystoneTableInBackground;
        TabletTableBox.IsChecked = _e.Settings.TabletTableInBackground;
        // Dillon 12-06 05:09: "Can you make that a setting, what item level default is?"
        NewItemLevelBox.Text = pricing.NewItemLevel.ToString(CultureInfo.InvariantCulture);
        // Dillon 12-07 01:33 UTC: "maybe just put it in there regardless, even if it found it itself, just so that like it doesn't look like it's empty."
        // CLAUDE-CHOICE(game-folder-shown-found): with the setting empty and the game found by itself, the box shows the folder it found; Save keeps the
        // setting empty while the box still shows that folder | IMPLIES: the game is still found by itself (a Steam library moved later is found again); a
        // folder he types or browses to is saved as before.
        _gameFolderFound = _e.Settings.GameFolder.Length == 0 && _e.Game is { } found ? found.Folder : null;
        GameFolderBox.Text = _gameFolderFound ?? _e.Settings.GameFolder;
        ShowGameFolder();
        // The two folders have their own boxes in the Files card (mock-up 08); the footer's note says what a change does.
        SettingsConfigFolderText.Text = Paths.ConfigDir;
        SettingsDataFolderText.Text = Paths.DataDir;
        SettingsNote.Text = SettingsFooterNote;
        FillAgentSettings(); // the Agent card (Agent/MainWindow.AgentSettings.cs)
    }

    /// <summary>Settings' line under the game folder box: where the game was found, or that it was not.</summary>
    /// The line and its dot are green when the game is found (mock-up 08's "Using ..."), amber when not (CLAUDE-CHOICE(game-folder-dot), MainWindow.xaml).
    void ShowGameFolder()
    {
        GameFolderNote.Text = _e.Game is { } g
            ? $"Using {g}"
            : _e.Settings.GameFolder.Length > 0
                ? "That folder is not Path of Exile 2's, so the pictures come from the trade site."
                : "Not found on this PC (Steam, Epic and the standalone client were looked at): the pictures come from the trade site. Put the game's folder here.";
        var brush = (Brush)FindResource(_e.Game is null ? "VerdictEven" : "Live");
        GameFolderNote.Foreground = brush;
        GameFolderDot.Fill = brush;
    }

    async void SaveSettings_Click(object sender, RoutedEventArgs args)
    {
        if (!double.TryParse(ThresholdBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            SettingsNote.Text = "The threshold must be a number.";
            return;
        }
        if (!int.TryParse(UpToTierBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var upToTier) || upToTier < 1)
        {
            SettingsNote.Text = "The tier limit must be a whole number, 1 or more (99 = every tier).";
            return;
        }
        if (!double.TryParse(AsGoodBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var band) || band < 0 || band >= 100)
        {
            SettingsNote.Text = "The \"about as good\" percent must be a number from 0 to under 100.";
            return;
        }
        if (!int.TryParse(NewItemLevelBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var newItemLevel) || newItemLevel < 1 || newItemLevel > 100)
        {
            SettingsNote.Text = "The New item's item level must be a whole number from 1 to 100.";
            return;
        }
        var gameFolder = GameFolderBox.Text.Trim().Trim('"');
        // The folder found by itself, shown in the box unchanged (game-folder-shown-found), stays "found by itself".
        if (_gameFolderFound is { } shownFound && string.Equals(gameFolder, shownFound, StringComparison.OrdinalIgnoreCase)) gameFolder = "";
        if (gameFolder.Length > 0 && GameInstall.At(gameFolder, "Settings") is null)
        {
            SettingsNote.Text = "That folder is not Path of Exile 2's: it has neither Bundles2\\_.index.bin nor Content.ggpk. Leave the box empty to find the game by itself.";
            return;
        }
        if (AgentSettingsProblem() is { } agentProblem)
        {
            SettingsNote.Text = agentProblem;
            return;
        }
        ReadAgentSettings(); // the Agent card (Agent/MainWindow.AgentSettings.cs)
        _e.Settings.GameFolder = gameFolder;
        _e.Settings.Pricing.NewItemLevel = newItemLevel;
        var tierChanged = upToTier != _e.Settings.UpToTier;
        _e.Settings.UpToTier = upToTier;
        // His T8 (12-06 02:28): A, one search, or B, two; a new band regroups the listings shown at once, with no new search.
        _e.Settings.Pricing.CheckPrices = ChecksTwoSearches.IsChecked == true ? ["normalized", "floor"] : ["normalized"];
        _e.Settings.Pricing.AsGoodPercent = band;
        _e.Settings.Pricing.ThisBaseOnly = ThisBaseOnlyBox.IsChecked == true;
        // Read at the next copy (the items in the list keep their lines).
        _e.Settings.Pricing.MergeIdenticalLines = MergeLinesBox.IsChecked == true;
        _e.Settings.ShowBondedModifiers = ShowBondedBox.IsChecked == true; // T83: the shown check is drawn again below; other pages at their next draw
        // TM13: read when the app opens (the T session's loading). TM18: the aurora holds still at once.
        _e.Settings.LoadAllAtStart = LoadAllAtStartBox.IsChecked == true;
        _e.Settings.PerformanceMode = PerformanceModeBox.IsChecked == true;
        // Round 130: the uniques switched off; the title bar and the hourly searches follow below (RefreshTrackedUniques).
        _e.Settings.TrackedUniquesOff = [.. TrackedUniquesList.Children.OfType<CheckBox>().Where(c => c.IsChecked != true).Select(c => (string)c.Tag)];
        _e.Settings.StayActive = StayActiveBox.IsChecked == true; // T67: in use at once (ApplyStayActive below)
        // D-93: read at the next ping; the tabs' Auto travel notes say it at once. D-96: read each time an offer box opens.
        _e.Settings.AutoWhisper = AutoWhisperBox.IsChecked == true;
        _e.Settings.AlchemyInOffers = AlchemyInOffersBox.IsChecked == true;
        _e.Settings.WaystoneTableInBackground = WaystoneTableBox.IsChecked == true; // round 99: stopped or started below (ApplyBackgroundTables)
        _e.Settings.TabletTableInBackground = TabletTableBox.IsChecked == true;
        ShowLiveAutoNotes();
        Backdrop.Held = _e.Settings.PerformanceMode;
        ApplyStayActive(_e.Settings.StayActive);
        if (CheckList.SelectedItem is CheckEntry shown) ShowCheck(shown);
        var leagueChanged = !string.Equals(LeagueBox.Text.Trim(), _e.Settings.League, StringComparison.Ordinal);
        _e.Settings.AccountName = AccountBox.Text.Trim();
        _e.Settings.League = LeagueBox.Text.Trim();
        _e.Settings.NotableThreshold = new Amount { Value = value, Currency = ThresholdCurrencyBox.SelectedIndex == 1 ? "divine" : "exalted" };
        // The part 1 check's F2: a write refused (settings.json locked or read-only) is said in the pop-up, which stays open.
        // CLAUDE-CHOICE(settings-in-use-unsaved): the new values are put in use anyway, everywhere (the game folder, the threshold, the league with its
        // clearing and the header's prices, the notable flags - the steps below run as after a save), and the note says they hold until the app closes
        // | IMPLIES: a refused write never leaves the app half on the old values; Cancel then closes the pop-up with the new values still in use.
        string? notSaved = null;
        try { _e.SaveSettings(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notSaved = $"settings.json was not saved ({ex.Message.TrimEnd('.')}). The new values are in use until the app closes; close the file elsewhere and press Save again to keep them.";
            Log.Warn("Settings: settings.json was not saved: " + ex.Message);
        }
        if (notSaved is null) CloseSettings(); // saved: the pop-up closes (mock-up 08); what follows is told in the status line as well as the note
        _agent?.ApplySettings(); // the agent's hot mic key read again (Agent/MainWindow.Agent.cs)
        ApplyBackgroundTables(); // round 99: a table build switched off stops now, one switched on starts (MainWindow.WaystonePage.cs)
        ShowTrackedUniques(); RefreshTrackedUniques(); // round 130: a unique switched off leaves the title bar now; one switched on is searched now if this hour has no price of it
        _e.FindGame();
        ShowGameFolder();
        ShowThreshold();
        ShowLeague(); // the header's league, at once (the league list and the header's prices follow below)
        if (leagueChanged)
        {
            // Another league's tabs and prices say nothing about this one: clear them, and price the header for the new league.
            _tabs = [];
            ShowTabs();
            BasesGrid.ItemsSource = null;
            await CheckLeaguesAsync(force: false);
            await RefreshHeaderAsync();
            SettingsNote.Text = notSaved ?? $"Saved at {DateTime.Now:HH:mm}. League is now {_e.Settings.League}: load and price your public tabs and refresh the bases again.";
            StatusText.Text = "Settings: " + SettingsNote.Text;
            return;
        }
        // Dillon 12-05: "you can set sort of like what notable means" - a new threshold re-flags what is already priced, no new searches.
        foreach (var item in _tabs.SelectMany(t => t.Items)) item.Notable = item.Price?.Ex >= _e.ThresholdEx;
        ShowTabs(keepSelection: true);
        SettingsNote.Text = notSaved ?? $"Saved at {DateTime.Now:HH:mm}." + (tierChanged ? $" The tier limit changes which affixes count: press \"{PriceTabsText}\" to price your tabs again." : "");
        StatusText.Text = "Settings: " + SettingsNote.Text;
    }

    void ReloadConfig_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            _e.ReloadConfig();
            FillSettings();
            Backdrop.Held = _e.Settings.PerformanceMode; // settings.json's performanceMode may have been changed by hand
            RedrawPrices(); // settings.json's "Prices in" and header.json's sets may have changed by hand: every price on screen, the header's with them
            SettingsNote.Text = $"Reloaded: {_e.Header.Sets.Count} sets of top prices ({_e.Header.Current.Items.Count} in the one showing), {_e.Notable.Items.Count} notable-affix entries, {_e.Uniques.Uniques.Count} uniques with key lines, {_e.Bases.Bases.Count} crafting bases.";
        }
        catch (Exception ex)
        {
            SettingsNote.Text = ex.Message;
        }
    }

    static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
