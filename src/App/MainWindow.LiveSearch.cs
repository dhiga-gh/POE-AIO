using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameArt;
using PoE2PriceTool.Live;
using PoE2PriceTool.Monitoring;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using Shapes = System.Windows.Shapes;

namespace PoE2PriceTool.App;

/// <summary>
/// One search's card in the Item searches list (design/mockups/05, 05b): its name, what it searches, its price range, what it found.
/// The list keeps one row per search and brings it up to date in place (Update raises PropertyChanged for what changed), so the cards and their buttons
/// (Start / Stop / Remove / "Show its tab" / "+ n more") are never rebuilt under a click when a status changes (the review U1's finding 4).
/// </summary>
public sealed class LiveRunRow : System.ComponentModel.INotifyPropertyChanged
{
    public required LiveRun Run { get; init; }
    public required string Name { get; set; }
    /// <summary>The pencil after a name he gave it ("" for an auto-named search).</summary>
    public string Mark { get; set; } = "";
    public Visibility AutoVisibility { get; set; } = Visibility.Collapsed;
    public required Brush DotBrush { get; set; }
    /// <summary>The dot's glow: 1 while live, 0 otherwise.</summary>
    public double DotGlow { get; set; }
    public required string Chip { get; set; }
    public required Brush ChipFill { get; set; }
    public required Brush ChipRim { get; set; }
    public required Brush ChipText { get; set; }
    public string StatusTip { get; set; } = "";
    public string What { get; set; } = "";
    public string Stats { get; set; } = "";
    /// <summary>The stat lines drawn one per row (T88, LiveStatLines).</summary>
    public LiveStatRows StatRows { get; set; } = LiveStatRows.Empty;
    public Visibility StatsVisibility { get; set; } = Visibility.Collapsed;
    public string More { get; set; } = "";
    public Visibility MoreVisibility { get; set; } = Visibility.Collapsed;
    public string PriceInfo { get; set; } = "";
    public string SellersLine { get; set; } = "";
    public Visibility SellersVisibility { get; set; } = Visibility.Collapsed;
    public bool CanStart { get; set; }
    public bool CanStop { get; set; }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>This row takes a fresh row's values; each value that differs is told to its bindings (nothing else on the card is touched).</summary>
    public void Update(LiveRunRow fresh)
    {
        void U<T>(T now, T next, Action<T> set, string name)
        {
            if (EqualityComparer<T>.Default.Equals(now, next)) return;
            set(next);
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
        }
        U(Name, fresh.Name, v => Name = v, nameof(Name));
        U(Mark, fresh.Mark, v => Mark = v, nameof(Mark));
        U(AutoVisibility, fresh.AutoVisibility, v => AutoVisibility = v, nameof(AutoVisibility));
        U(DotBrush, fresh.DotBrush, v => DotBrush = v, nameof(DotBrush));
        U(DotGlow, fresh.DotGlow, v => DotGlow = v, nameof(DotGlow));
        U(Chip, fresh.Chip, v => Chip = v, nameof(Chip));
        U(ChipFill, fresh.ChipFill, v => ChipFill = v, nameof(ChipFill));
        U(ChipRim, fresh.ChipRim, v => ChipRim = v, nameof(ChipRim));
        U(ChipText, fresh.ChipText, v => ChipText = v, nameof(ChipText));
        U(StatusTip, fresh.StatusTip, v => StatusTip = v, nameof(StatusTip));
        U(What, fresh.What, v => What = v, nameof(What));
        U(Stats, fresh.Stats, v => Stats = v, nameof(Stats));
        U(StatRows, fresh.StatRows, v => StatRows = v, nameof(StatRows));
        U(StatsVisibility, fresh.StatsVisibility, v => StatsVisibility = v, nameof(StatsVisibility));
        U(More, fresh.More, v => More = v, nameof(More));
        U(MoreVisibility, fresh.MoreVisibility, v => MoreVisibility = v, nameof(MoreVisibility));
        U(PriceInfo, fresh.PriceInfo, v => PriceInfo = v, nameof(PriceInfo));
        U(SellersLine, fresh.SellersLine, v => SellersLine = v, nameof(SellersLine));
        U(SellersVisibility, fresh.SellersVisibility, v => SellersVisibility = v, nameof(SellersVisibility));
        U(CanStart, fresh.CanStart, v => CanStart = v, nameof(CanStart));
        U(CanStop, fresh.CanStop, v => CanStop = v, nameof(CanStop));
    }
}

/// <summary>
/// A kept search's card in the Item searches list (KeptSearchStore): its name, what it searches, its price and when it was kept - not live. Kept and
/// brought up to date in place as LiveRunRow is.
/// </summary>
public sealed class KeptSearchRow : System.ComponentModel.INotifyPropertyChanged
{
    public required KeptSearch Kept { get; init; }
    public required string Name { get; set; }
    /// <summary>The pencil after a name he gave it ("" for one named after what it searches).</summary>
    public string Mark { get; set; } = "";
    public string What { get; set; } = "";
    public string Stats { get; set; } = "";
    /// <summary>The stat lines drawn one per row (T88, LiveStatLines).</summary>
    public LiveStatRows StatRows { get; set; } = LiveStatRows.Empty;
    public Visibility StatsVisibility { get; set; } = Visibility.Collapsed;
    public string PriceInfo { get; set; } = "";
    public string Tip { get; set; } = "";

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public void Update(KeptSearchRow fresh)
    {
        void U<T>(T now, T next, Action<T> set, string name)
        {
            if (EqualityComparer<T>.Default.Equals(now, next)) return;
            set(next);
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
        }
        U(Name, fresh.Name, v => Name = v, nameof(Name));
        U(Mark, fresh.Mark, v => Mark = v, nameof(Mark));
        U(What, fresh.What, v => What = v, nameof(What));
        U(Stats, fresh.Stats, v => Stats = v, nameof(Stats));
        U(StatRows, fresh.StatRows, v => StatRows = v, nameof(StatRows));
        U(StatsVisibility, fresh.StatsVisibility, v => StatsVisibility = v, nameof(StatsVisibility));
        U(PriceInfo, fresh.PriceInfo, v => PriceInfo = v, nameof(PriceInfo));
        U(Tip, fresh.Tip, v => Tip = v, nameof(Tip));
    }
}

/// <summary>A search's price filter: its least and most, and the trade site's currency option (null = the site's "Exalted Orb Equivalent").</summary>
public sealed record LivePrice(double? Min, double? Max, string? Option);

/// <summary>One choice of the price's currency menu (05c): the site's option id (null = Exalted Orb equivalent), its names, its note and its colour.</summary>
public sealed record LiveCurrency(string? Id, string Name, string Short, string Note, Brush Dot, Brush? Ring);

/// <summary>
/// The Item searches list's panel: one column on the page, three when the list is expanded (05b), each card placed in the shortest column.
/// CLAUDE-CHOICE(expanded-list-packing): a card goes to the shortest column (the mock-up's "columns-3" fills top to bottom, column by column) | IMPLIES:
/// the cards read left to right in rows of roughly even height rather than down each column.
/// </summary>
public sealed class LiveColumnsPanel : Panel
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(LiveColumnsPanel),
        new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    const double Gap = 12;
    readonly List<Point> _places = [];

    double ColumnWidth(double width, int n) => double.IsInfinity(width) ? double.PositiveInfinity : Math.Max(0, (width - Gap * (n - 1)) / n);

    protected override Size MeasureOverride(Size available)
    {
        var n = Math.Max(1, Columns);
        var w = ColumnWidth(available.Width, n);
        var heights = new double[n];
        double widest = 0;
        _places.Clear();
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(w, double.PositiveInfinity));
            var c = Array.IndexOf(heights, heights.Min());
            _places.Add(new Point(c, heights[c]));
            heights[c] += child.DesiredSize.Height;
            widest = Math.Max(widest, child.DesiredSize.Width);
        }
        var width = double.IsInfinity(available.Width) ? widest * n + Gap * (n - 1) : available.Width;
        return new Size(width, heights.Max());
    }

    protected override Size ArrangeOverride(Size final)
    {
        var n = Math.Max(1, Columns);
        var w = ColumnWidth(final.Width, n);
        var heights = new double[n];
        foreach (UIElement child in InternalChildren)
        {
            var c = Array.IndexOf(heights, heights.Min());
            child.Arrange(new Rect(c * (w + Gap), heights[c], w, child.DesiredSize.Height));
            heights[c] += child.DesiredSize.Height;
        }
        return final;
    }
}

/// <summary>
/// The Item search page (it was "Live search") and each search's own tab. Dillon 12-06 00:16: "we could just rebuild a live search without the browser" /
/// "you would sign in, like you would authenticate" / "auto travel to hideout ... that's completely fine with me" / "you can absolutely use Microsoft
/// browser control. Ideally, it's like a Chromium browser". The browser (Microsoft's WebView2, Chromium as Edge) is where he signs in and sets a search's
/// filters; the searches themselves run in the app.
/// Dillon 12-06 01:15: "So ideally you set the trade filters for it, and there's a button that like makes tabs. So I'm thinking they're like just after
/// settings, we can put like a vertical bar that separates it. And then we can have like a series of live search tabs." / "once you start a live search,
/// it ends up as its own tab here at the top." / "this search tab that we're doing displays them, but they displayed on the right. Again, very clickable
/// and ways for us to teleport to them." 01:18: "I want this to function as like a search, and then you can click live on it rather than having to paste
/// in a live link."
/// The look is the approved design (12-06, Dillon: "Yeah, I think those look good. I'm happy with them." - design/mockups/05, 05b, 05c, 06) and his notes
/// on it (design/stitch/DESIGN.md, LIVE SEARCH and ITEM SEARCH): the tab is "Item search" ("We should rename the live search tab to just be search, or like
/// item search ... it's not always about it being live"), the list "Item searches".
/// </summary>
public partial class MainWindow
{
    LiveSearchService? _live;
    /// <summary>
    /// The trade site's own page (the sign-in, "+ New search", any search that is not a saved search's tab): started with the app, never disposed. Its
    /// profile is the one every search tab's browser shares (_browserEnv).
    /// </summary>
    WebView2? _siteBrowser;
    /// <summary>A saved search's tab's browser on screen; null while the trade site's own page (_siteBrowser) is.</summary>
    WebView2? _shownBrowser;
    /// <summary>
    /// The browser on screen: everything that reads "the browser" reads this one - the bar (back, forward, refresh, title, Copy URL, Open in your
    /// browser), "This search", Go live, BrowserSearch, the Price monitor's "Monitor the open item search" (MainWindow.Monitor.cs) and the check runs'
    /// pictures (MainWindow.Shot.cs).
    /// CLAUDE-CHOICE(browser-shown-property): "_browser" became this read-only property (the trade site's page is _siteBrowser) so the Price monitor's and
    /// the pictures' reads (other files, not changed) follow the browser on screen | IMPLIES: code that needs the trade site's page itself (the sign-in's
    /// cookies, the "starting the browser" chip) reads _siteBrowser.
    /// </summary>
    WebView2? _browser => _shownBrowser ?? _siteBrowser;
    /// <summary>BrowserHost's child: every browser, one above the other; only the one on screen is Visible (the others Hidden, so none leaves the window).</summary>
    Grid? _browserStack;
    /// <summary>The trade site page's environment (its profile): every search tab's browser is made on it, so all share his sign-in.</summary>
    CoreWebView2Environment? _browserEnv;
    /// <summary>The search tabs' browsers still loaded (the one on screen, and those left less than 60 s ago).</summary>
    readonly Dictionary<LiveRun, TabBrowser> _tabBrowsers = [];
    Task? _browserReady;

    /// <summary>
    /// His keep for a search tab's browser - Dillon 12-06 (design/stitch/DESIGN.md:282): "I'm fine with it reloading every time that you click it ... maybe
    /// we give it like a 60-second timeout" (the session leading 12-06 ruled it his setting, not a choice).
    /// </summary>
    static readonly TimeSpan BrowserKeep = TimeSpan.FromSeconds(60);

    /// <summary>A saved search's tab's own browser: its WebView2, the clock that unloads it after 60 s unseen, and its start.</summary>
    sealed class TabBrowser
    {
        public required WebView2 View { get; init; }
        public required DispatcherTimer Keep { get; init; }
        public Task Ready { get; set; } = Task.CompletedTask;
        /// <summary>Disposed (its page unloaded): its tab shows the moon.</summary>
        public bool Gone { get; set; }
        /// <summary>When it was last left (stopped being the browser on screen): the least recently seen goes first past the cap (KeptBrowserCap).</summary>
        public DateTime LeftAt { get; set; }
    }

    /// <summary>
    /// At most this many search tabs' browsers are kept unseen (the one on screen and the trade site's page are not counted); past it, the least recently
    /// seen is disposed at once, before its 60 s.
    /// CLAUDE-CHOICE(browser-keep-cap): 4 unseen kept browsers, the least recently seen disposed first (the review of round 2, item 1: ten tabs clicked
    /// in a minute held 11 renderers, likely over 1 GB; FOR HIS SIGN-OFF - his words set the 60 s and no cap) | IMPLIES: a fifth tab left within a minute
    /// unloads the one left longest ago (its tab shows the moon and loads again when clicked) before its 60 s are up; at most 6 pages of the trade site
    /// are loaded (the site's own, the one on screen, 4 kept).
    /// </summary>
    const int KeptBrowserCap = 4;

    /// <summary>The Item searches list's rows, one per search, kept and brought up to date in place (LiveRunRow.Update).</summary>
    readonly System.Collections.ObjectModel.ObservableCollection<LiveRunRow> _liveRows = [];
    /// <summary>The line the empty Item searches list shows (made in StartLive, beside the list).</summary>
    TextBlock? _liveEmptyNote;
    /// <summary>The kept searches (config/kept-searches.json): every search the page sees and every search the price check's Save keeps.</summary>
    KeptSearchStore? _kept;
    /// <summary>The kept cards the Search history draws now, in its order (round 17, T61: the history's own rows are _historyRows).</summary>
    readonly System.Collections.ObjectModel.ObservableCollection<KeptSearchRow> _keptRows = [];
    /// <summary>The list's items: the live searches' rows, then the kept searches' (one list, two kinds of card).</summary>
    CompositeCollection? _liveListItems;
    /// <summary>Clear was pressed once: the bar under the list asks before the kept searches go.</summary>
    bool _liveClearAsking;
    readonly Dictionary<LiveRun, LiveTab> _liveTabs = [];
    /// <summary>A search is being made live (or made again with a new price), so a second click does not make it twice.</summary>
    bool _liveAdding;
    /// <summary>What each search id asks for, read from the id (LiveSummaryOf).</summary>
    readonly Dictionary<string, LiveSummary> _liveSummaries = [];
    /// <summary>The narrow list's cards he unfolded ("+ n more").</summary>
    readonly HashSet<LiveRun> _liveUnfolded = [];
    /// <summary>The Item searches list has the whole page (05b).</summary>
    bool _liveExpanded;
    /// <summary>The name he gave with the pencil to the search open in the browser before it is live; null = auto name. Kept per tab (the browser on
    /// screen), so each New search tab keeps its own.
    /// CLAUDE-CHOICE(pending-name-per-tab): the one name became one per browser (TM10's several unsaved tabs) | IMPLIES: a name given in one New search
    /// tab is not shown on another; it goes with its tab when the tab is closed.</summary>
    string? _livePendingName
    {
        get => _browser is { } view && _livePendingNames.TryGetValue(view, out var name) ? name : null;
        set
        {
            if (_browser is not { } view) return;
            if (value is null) _livePendingNames.Remove(view);
            else _livePendingNames[view] = value;
        }
    }
    readonly Dictionary<WebView2, string> _livePendingNames = [];
    /// <summary>The search each tab's pending name was typed on (T30, the fresh check's F2): only that search is kept with it.</summary>
    readonly Dictionary<WebView2, (string League, string Id)?> _livePendingNameFor = [];

    /// <summary>
    /// The name he typed with the pencil in this browser for that very search, or null (the re-check's N5: "This search", Create live search, Create price
    /// monitor, the tab's label and the kept file all take a typed name only for the search it was typed on).
    /// CLAUDE-CHOICE(pending-name-per-search): replaces pending-name-kept (a name given before Go live stayed for the next search made in that tab) - a
    /// name typed on one search is never given to the next search made in the same tab | IMPLIES: after the site's Search makes a new search in that
    /// tab, it shows its auto name until he names it; going back to the named search shows his name again.
    /// </summary>
    string? PendingNameFor(WebView2? view, (string League, string Id)? search) =>
        view is not null && search is { } s && _livePendingNames.TryGetValue(view, out var name) && _livePendingNameFor.TryGetValue(view, out var typedOn)
        && typedOn is { } on && on.League == s.League && on.Id == s.Id ? name : null;

    /// <summary>What the left column's price row and Sellers box held for a tab when he left it (the fresh check's F3: "nothing wiped").</summary>
    sealed record LiveTabInputs(string? FilledFor, string Min, string Max, System.Collections.IEnumerable? Currencies, object? Currency, int Sellers);
    /// <summary>
    /// The price row and the Sellers box kept per tab (per browser), as the pending names are.
    /// CLAUDE-CHOICE(inputs-per-tab): leaving a tab keeps its price row (min, max, currency) and its Sellers choice; coming back puts them back. A tab
    /// not seen before gets its search's own price (an empty row while it shows no search) and keeps the Sellers choice of the tab it was opened from |
    /// IMPLIES: a price typed on one tab is never refilled by visiting another; the Sellers choice carries into a new tab until changed there.
    /// </summary>
    readonly Dictionary<WebView2, LiveTabInputs> _liveTabInputs = [];

    void SaveLiveInputs(WebView2? view)
    {
        if (view is null || _livePagePrice is not { } row) return;
        _liveTabInputs[view] = new LiveTabInputs(_livePriceFilledFor, row.Min.Text, row.Max.Text, row.Currency.ItemsSource, row.Currency.SelectedItem,
            LiveSellersBox.SelectedIndex);
    }

    void RestoreLiveInputs(WebView2 view)
    {
        if (_livePagePrice is not { } row) return;
        row.Filling = true;
        try
        {
            if (_liveTabInputs.TryGetValue(view, out var had))
            {
                row.Min.Text = had.Min;
                row.Max.Text = had.Max;
                row.Currency.ItemsSource = had.Currencies;
                row.Currency.SelectedItem = had.Currency;
                LiveSellersBox.SelectedIndex = had.Sellers;
                _livePriceFilledFor = had.FilledFor;
                return;
            }
            // Not seen before: an empty row (as MakeLivePriceRow makes it); ShowThisSearch fills it from its search's own price.
            row.Min.Text = "";
            row.Max.Text = "";
            row.Currency.ItemsSource = LiveCurrencies();
            row.Currency.SelectedIndex = 4;
            _livePriceFilledFor = null;
        }
        finally { row.Filling = false; }
    }

    /// <summary>A browser's per-tab state forgotten (its tab closed or its browser unloaded).</summary>
    void ForgetLiveTab(WebView2 view)
    {
        _livePendingNames.Remove(view);
        _livePendingNameFor.Remove(view);
        _liveTabInputs.Remove(view);
    }

    /// <summary>
    /// A New search tab: a browser of its own on the trade site page's profile, opened at the site's empty search page by the New search button (TM10,
    /// Dillon 12-06 16:48: "so you can press new and it creates you a new one ... When I press new search, it actually just wipes my search").
    /// CLAUDE-CHOICE(new-search-tabs-kept): a New search tab's browser is kept until its ✕ closes it - no 60 s clock and not counted in KeptBrowserCap,
    /// since it is in no saved search and its filters, until the site's Search is pressed, are only in its page; once it shows a search in Item searches
    /// (Create live search) it becomes that search's tab and keeps as those do (60 s unseen, at most 4 unseen: the fifth left unloads the one left
    /// longest ago, its tab then shows the moon and loads again when clicked) | IMPLIES: each open New search tab holds one more trade site page (a
    /// renderer, likely 100-200 MB) until it is closed or made live.
    /// </summary>
    sealed class DraftBrowser
    {
        public required WebView2 View { get; init; }
        /// <summary>Its number in its name while it shows no search ("New search 2"); the trade site's own page is "New search".</summary>
        public required int Number { get; init; }
        public Task Ready { get; set; } = Task.CompletedTask;
        /// <summary>Closed (disposed) - while it was still starting, its start stops there.</summary>
        public bool Gone { get; set; }
        /// <summary>The kept search it was opened for from the Search history (T62); null for a New search tab.</summary>
        public (string League, string Id)? OpenedFor { get; init; }
        /// <summary>A tab opened from the Search history: its 60 s clock while it is left (history-tab-keeps-as-saved); null for a New search tab.</summary>
        public DispatcherTimer? Keep { get; init; }
        /// <summary>When it was last left (the cap's least recently seen).</summary>
        public DateTime LeftAt { get; set; }
    }
    /// <summary>The New search tabs, in the order made (after the saved searches' tabs and the trade site page's own).</summary>
    readonly List<DraftBrowser> _draftBrowsers = [];
    /// <summary>The last New search tab's number (the trade site's own page is 1).</summary>
    int _draftNumber = 1;
    /// <summary>The page's price row was last filled from this search id (it is filled again only when the browser shows another search).</summary>
    string? _livePriceFilledFor;
    /// <summary>Why the browser did not start; null while it starts or runs.</summary>
    string? _browserError;
    LivePriceParts? _livePagePrice;

    // The finds: Dillon 12-06 03:26: "try to aim for like a 5x5 sort of thing. So as they fill, they're not moving around." - 25 fixed places; and on the
    // design (12-06): "I'd like for you to be able to see like 6 whole items at a time" - 3 across, two rows in view (the design's CLAUDE-CHOICE
    // finds-3-across), the rest below a scroll.
    const int PingSlots = 25;
    const int PingColumns = 3;
    const double FindGap = 12;
    // CLAUDE-CHOICE(find-row-least): a row of finds is half the view's height (two rows in view), never under 260 px | IMPLIES: in a window under about
    // 600 px tall fewer than six whole finds are in view.
    const double FindRowLeast = 260;

    static readonly Regex LiveDefaultName = new(@"^Search \d+$", RegexOptions.Compiled);
    static readonly Regex LiveSkillLevel = new(@"^Level (\d+) (.+)$", RegexOptions.Compiled);

    /// <summary>What a search id asks for, in short: its auto name, its item line, its stat lines and its price.</summary>
    sealed record LiveSummary(bool Readable, bool Labelled, string Auto, string What, IReadOnlyList<string> Stats, string PriceText, LivePrice Price)
    {
        /// <summary>The stat lines as the game writes them, one row each (T88, LiveStatRowOf); Stats keeps the short words the search and names use.</summary>
        public IReadOnlyList<LiveStatRow> Rows { get; init; } = [];
    }

    /// <summary>A price row (05's and 06's: "Price [min] to [max] [currency]"), the one row both the page and each search's tab use.</summary>
    sealed class LivePriceParts
    {
        public required Border Row { get; init; }
        public required TextBox Min { get; init; }
        public required TextBox Max { get; init; }
        public required ComboBox Currency { get; init; }
        /// <summary>Being filled from a search (its changes are not his).</summary>
        public bool Filling { get; set; }
    }

    /// <summary>One search's own tab after the bar (06): its column on the left, its finds in 25 fixed places on the right.</summary>
    sealed class LiveTab
    {
        public required LiveRun Run { get; init; }
        public required TabItem Tab { get; init; }
        /// <summary>The tab's label (the search's name), its dot and its count of finds, beside its ✕.</summary>
        public required TextBlock Header { get; init; }
        public required Shapes.Ellipse HeaderDot { get; init; }
        public required TextBlock HeaderCount { get; init; }
        public required TextBlock Title { get; init; }
        public required Shapes.Ellipse Dot { get; init; }
        public required Shapes.Ellipse Glow { get; init; }
        public required Border Chip { get; init; }
        public required TextBlock ChipText { get; init; }
        public required TextBlock Sub { get; init; }
        public required TextBlock Info { get; init; }
        public required TextBlock Fill { get; init; }
        public required Button Start { get; init; }
        public required Button Stop { get; init; }
        public required CheckBox Auto { get; init; }
        /// <summary>The Auto travel switch's note (it names Settings' "Auto travel also whispers" while that is on).</summary>
        public TextBlock? AutoNote { get; init; }
        public required LivePriceParts Price { get; init; }
        public required TextBlock PriceNote { get; init; }
        /// <summary>The places, in their fixed order; a place holds one find's card or is empty.</summary>
        public required Border[] Slots { get; init; }
        public required ScrollViewer Scroll { get; init; }
        /// <summary>The "Searching for" table's rows (SearchText, read from the search's id).</summary>
        public required StackPanel Searching { get; init; }
        /// <summary>When the tab was made: its finds are counted from then.</summary>
        public DateTime Made { get; } = DateTime.Now;
        public bool SearchingNamed { get; set; }
        public string SearchingText { get; set; } = "";
        /// <summary>The find in each place (null = empty) and when it was placed (a count), to find the oldest when every place is full.</summary>
        public LiveHit?[] Hits { get; } = new LiveHit?[PingSlots];
        public long[] Placed { get; } = new long[PingSlots];
        public long PlacedCount { get; set; }
        /// <summary>The place of the newest find (it glows); -1 for none.</summary>
        public int Newest { get; set; } = -1;
        /// <summary>A row's height (two rows fill the view) and the row at the view's top.</summary>
        public double RowHeight { get; set; } = 340;
        public int FirstRow { get; set; }
        /// <summary>Each find's travel line and Travel button, to update them after his click.</summary>
        public Dictionary<LiveHit, (TextBlock Travel, Button Button)> Shown { get; } = [];
        /// <summary>The finds the 25 places let go of (the oldest's place took a newer one), oldest first - the newest 1000 kept (T41, live-older-cap).</summary>
        public List<LiveHit> Older { get; } = [];
        /// <summary>How many older finds were dropped off the front of Older (live-older-cap): a find's number = its place in Older + this.</summary>
        public long OlderDropped { get; set; }
        /// <summary>The drawn older cards' numbers, oldest and newest (inclusive); DrawnHi below DrawnLo = none drawn. Drawn cards never move (N1).</summary>
        public long DrawnLo { get; set; } = 0;
        public long DrawnHi { get; set; } = -1;
        public required UniformGrid OlderGrid { get; init; }
        public required TextBlock OlderHead { get; init; }
        /// <summary>The line over the drawn older cards: "N newer older finds - show" (N1: they wait there instead of pushing the drawn cards down).</summary>
        public required Button Newer { get; init; }
        public required Button More { get; init; }
    }

    // ===================================================================================================================================================
    // Start, the browser, the sign-in
    // ===================================================================================================================================================

    void StartLive()
    {
        // A check run (TestMode) never writes his saved searches' file (the review U1's finding 8): the service's own saves are off as the command line's
        // check has them, and the app's (SaveLiveSpecs) check TestMode too.
        _live = new LiveSearchService(_e) { SaveChanges = !TestMode };
        _live.Load();
        _live.Session = () => Dispatcher.InvokeAsync(ReadSessionAsync).Task.Unwrap();
        _live.PageSocket = LivePageSocketAsync; // used once the site refuses the app's own connection
        _live.PageClient = new System.Net.Http.HttpClient(new LivePageHandler(this)) { Timeout = TimeSpan.FromSeconds(60) };
        _live.Changed += _ => Dispatcher.InvokeAsync(ShowLiveList);
        _live.Found += hit => Dispatcher.InvokeAsync(() => ShowLiveHit(hit));
        _live.HitChanged += hit => Dispatcher.InvokeAsync(() => ShowLiveTravel(hit));
        // The kept searches (T30): a check run's store never writes, as the live searches' file is never written by one. The fresh check's F3: _kept is
        // set only once its file was read (a file that cannot be read is its LoadError, said in the list's bar), and nothing in it can stop the rest of
        // the page's start.
        try
        {
            var kept = new KeptSearchStore { SaveChanges = !TestMode };
            kept.Load();
            kept.Changed += () => Dispatcher.InvokeAsync(ShowLiveList);
            _kept = kept;
        }
        catch (Exception ex)
        {
            Log.Error("live search", "the kept searches (kept-searches.json) did not start", ex);
        }
        _livePagePrice = MakeLivePriceRow();
        LivePriceRow.Child = _livePagePrice.Row;
        MakeLiveEmptyNote();
        LiveList.ItemsSource = LiveListItems();
        ShowLiveList();
        if (TestMode) Dispatcher.BeginInvoke(ShowKeptForCheck, DispatcherPriority.ApplicationIdle); // POE2PT_KEPT_VIEW (kept-check-hook)
        if (TestMode) Dispatcher.BeginInvoke(ShowHistoryForCheck, DispatcherPriority.ApplicationIdle); // POE2PT_HISTORY_VIEW / _CHECK (history-check-hook)
        if (TestMode) ClickFoldsForCheck(); // POE2PT_ITEM_FOLDS_CLICK (item-folds-check-hook, round 109)
        _browserReady = StartBrowserAsync();
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_LIVE_PAGE_CHECK") == "1")
            _ = LivePageCheckAsync().ContinueWith(t => Log.Error("live page check", "stopped", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        Closed += (_, _) => DisposeTabBrowsers(); // every search tab's browser disposed at close (browser-keep-cap)
        // Check runs (TestMode) open the browser only: no saved search connects, so nothing travels him.
        if (!TestMode) _live.StartSaved();
        if (TestMode) Dispatcher.BeginInvoke(LoadLiveFindsFixture, DispatcherPriority.ApplicationIdle); // POE2PT_LIVE_FINDS (live-finds-fixture)
        // CLAUDE-CHOICE(live-new-check-hook): Claude's check runs only - POE2PT_LIVE_NEW=<n> presses New search n times once the browser runs, to
        // picture the New search tabs (nothing saved or searched: a check run's browsers stay at about:blank) | IMPLIES: none in his app (TestMode only);
        // a check run with it set starts with n more browsers (at most 6), so it takes longer to settle before its picture.
        if (TestMode && int.TryParse(Environment.GetEnvironmentVariable("POE2PT_LIVE_NEW"), out var presses) && presses > 0) _ = PressNewSearchForCheckAsync(presses);
    }

    /// <summary>The check run's New search presses (POE2PT_LIVE_NEW, live-new-check-hook).</summary>
    async Task PressNewSearchForCheckAsync(int presses)
    {
        if (!TestMode) return;
        for (var i = 0; i < Math.Min(presses, 6); i++) await OpenNewSearchTabAsync();
        Log.Info($"Check run: New search pressed {Math.Min(presses, 6)} times (POE2PT_LIVE_NEW).");
    }

    /// <summary>
    /// The empty Item searches list says what to do (the review U1's finding 8: it was a bare area): a line put before the list in its panel, shown while
    /// the list has no search.
    /// </summary>
    void MakeLiveEmptyNote()
    {
        if (_liveEmptyNote is not null || LiveList.Parent is not Panel panel) return;
        _liveEmptyNote = new TextBlock
        {
            // T30: each search made on the page is kept here now, so the line says so (it named Create live search as the only way in).
            // Round 17 (T61): the searches made are kept in the Search history at the top; this list holds the live ones.
            Text = "No live searches yet: Create live search above makes the search on the right live. Each search you make is kept in Search history at the top.",
            FontSize = 13, Foreground = LiveBrush("OnSurfaceMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 8, 4, 8),
            Visibility = Visibility.Collapsed,
        };
        // The list is its DockPanel's last child (it fills the rest), so the line goes in before it, at the top.
        DockPanel.SetDock(_liveEmptyNote, Dock.Top);
        panel.Children.Insert(panel.Children.IndexOf(LiveList), _liveEmptyNote);
    }

    /// <summary>A check run's browser profile folder: its root in Windows' temp folder, and the file in each that names the process using it.</summary>
    static readonly string CheckBrowserRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PoE2PriceTool-webview2-check");
    const string CheckBrowserMarker = "process.txt";

    /// <summary>
    /// A new check run browser profile (the review U1's finding 5): a folder named by a GUID under %TEMP%\PoE2PriceTool-webview2-check, with a marker file
    /// holding this process's id and start time. Only for TestMode; his own profile (Paths.BrowserDir) is never touched. Also the Skill tree's
    /// browser in a check run (CompendiumView.SkillTree.cs).
    /// </summary>
    internal static string NewCheckBrowserFolder()
    {
        var dir = System.IO.Path.Combine(CheckBrowserRoot, Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        using var me = Process.GetCurrentProcess();
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, CheckBrowserMarker),
            $"{me.Id}\n{me.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)}");
        return dir;
    }

    /// <summary>
    /// At a check run's start: the check runs' browser profile folders whose process has ended are deleted (the review U1's finding 5: 20 folders, 88 MB
    /// after 15 minutes of runs). Only two kinds are ever deleted (the review of round 2, item 2): (a) a folder named by a GUID that has its process.txt
    /// marker, once the marker's process has ended (that id no longer runs, or runs with another start time - an id used again); (b) an old folder named
    /// by a process id (before the markers), once no process has that id. Anything else is left; so is a folder whose process cannot be read (a
    /// protected process that took an old id: HasExited / StartTime throw - counted as still running), and a folder in use (locked).
    /// CLAUDE-CHOICE(check-profile-sweep): exactly (a) and (b) above; a GUID folder with no marker (its run's marker not written, or never written) and any
    /// other folder stay for good | IMPLIES: a folder of a run that died between making its folder and writing its marker is never swept (delete it by
    /// hand); an old id-named folder whose id now belongs to another running process waits until that process ends.
    /// </summary>
    static void SweepCheckBrowserFolders()
    {
        if (!System.IO.Directory.Exists(CheckBrowserRoot)) return;
        // True when the process is known to have ended; false when it runs or cannot be read (that folder is skipped).
        static bool Ended(int pid, long? startTicks)
        {
            Process p;
            try { p = Process.GetProcessById(pid); }
            catch (ArgumentException) { return true; } // no process has that id
            catch (InvalidOperationException) { return true; } // it ended while being read
            using (p)
            {
                try
                {
                    if (p.HasExited) return true;
                    return startTicks is { } ticks && p.StartTime.ToUniversalTime().Ticks != ticks; // the id is another process's now
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    return false; // a protected process (an old id used again) - skipped, as if still running
                }
            }
        }
        foreach (var dir in System.IO.Directory.EnumerateDirectories(CheckBrowserRoot))
        {
            try
            {
                var folder = System.IO.Path.GetFileName(dir);
                var marker = System.IO.Path.Combine(dir, CheckBrowserMarker);
                bool ended;
                if (Guid.TryParseExact(folder, "N", out _) && System.IO.File.Exists(marker))
                {
                    var lines = System.IO.File.ReadAllLines(marker);
                    ended = lines.Length > 0 && int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)
                        && Ended(pid, lines.Length > 1 && long.TryParse(lines[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ? t : null);
                }
                else if (int.TryParse(folder, NumberStyles.None, CultureInfo.InvariantCulture, out var oldPid))
                    ended = Ended(oldPid, null);
                else ended = false; // neither kind: left alone
                if (!ended) continue;
                // The marker goes last (the round 3 check's item 1): the folder's other contents first, then process.txt, then the empty folder - so a
                // delete stopped part way by a locked file leaves the marker, and the next check run's sweep reads it and tries again.
                if (System.IO.File.Exists(marker))
                {
                    foreach (var sub in System.IO.Directory.EnumerateDirectories(dir)) System.IO.Directory.Delete(sub, recursive: true);
                    foreach (var file in System.IO.Directory.EnumerateFiles(dir))
                        if (!string.Equals(System.IO.Path.GetFileName(file), CheckBrowserMarker, StringComparison.OrdinalIgnoreCase)) System.IO.File.Delete(file);
                    System.IO.File.Delete(marker);
                }
                System.IO.Directory.Delete(dir, recursive: true);
                Log.Info($"Check run: an ended check run's browser profile deleted ({System.IO.Path.GetFileName(dir)}).");
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // In use (a browser of a running check holds it) or a file in it locked: the delete stops there. The marker (process.txt) is deleted
                // only after everything else in the folder, so a folder left part deleted still has it, and a later check run's sweep deletes the rest.
            }
        }
    }

    Task<CoreWebView2Environment>? _tradeEnvironment;

    /// <summary>
    /// The trade site's browser environment (its profile), made once and shared: the trade site's page and every search tab's browser, and the
    /// Compendium's FilterBlade page (T95) - two environments on one profile folder in one process must match, so there is one.
    /// The browser's profile (his sign-in) stays per Windows user, out of the shared data folder (Paths.BrowserDir).
    /// Claude's check runs (TestMode) get a browser profile of their own: VERIFIED 12-06 that a copy started from Claude's side could read his
    /// profile and showed him signed in, so the check runs never load his session.
    /// Since 12-06 (asked by the price tool session after a check run loaded a saved search's trade page): a check run's profile is a new,
    /// empty folder each run (in Windows' temp folder), never one that ever held a session. Since the review U1 (finding 5) it is named by a
    /// GUID with a marker naming its process, and the ended runs' folders are deleted at a check run's start (SweepCheckBrowserFolders).
    /// CLAUDE-CHOICE(filterblade-shares-trade-profile): FilterBlade's page uses this same profile | IMPLIES: a pathofexile.com sign-in made on Item
    /// search counts on FilterBlade too (its sync to a PoE account signs in through pathofexile.com), and FilterBlade's own sign-in and cookies live
    /// in his trade site profile (%LOCALAPPDATA%PoE2PriceToolwebview2).
    /// </summary>
    internal Task<CoreWebView2Environment> TradeBrowserEnvironmentAsync()
    {
        if (_tradeEnvironment is { IsFaulted: true } or { IsCanceled: true }) _tradeEnvironment = null; // a failed start is tried again next time
        return _tradeEnvironment ??= CoreWebView2Environment.CreateAsync(null, TestMode ? NewCheckBrowserFolder() : Paths.BrowserDir);
    }

    /// <summary>
    /// The browser needs a window of its own before it starts, and the Live search page's contents are in the window only while the page is open (12-06: put
    /// on the page at start, the browser never started and the start stalled; HYPOTHESIS that this was why, until this way is seen working). So it starts hidden in a strip of no height at the window's top and moves onto
    /// the page once it runs; off the page it keeps running (Windows parks its window), so saved searches can read the session from the start.
    /// </summary>
    async Task StartBrowserAsync()
    {
        var park = new Border { Height = 0 };
        DockPanel.SetDock(park, Dock.Top);
        try
        {
            if (TestMode) _ = Task.Run(SweepCheckBrowserFolders); // the ended check runs' profiles (finding 5); this run's own is in use
            // Round 18 (T95): its profile is made once by TradeBrowserEnvironmentAsync, which the Compendium's FilterBlade page shares (it was this
            // browser's CreationProperties, with the same folder).
            var site = _siteBrowser = new WebView2 { Visibility = Visibility.Hidden };
            park.Child = site;
            Root.Children.Insert(0, park);
            await site.EnsureCoreWebView2Async(await TradeBrowserEnvironmentAsync());
            park.Child = null;
            Root.Children.Remove(park);
            // Every search tab's browser is made on this one's environment: the same profile, so the same sign-in (and in a check run the same empty
            // check-run profile).
            _browserEnv = site.CoreWebView2.Environment;
            site.Visibility = Visibility.Visible;
            _browserStack = new Grid { Children = { site } };
            BrowserHost.Child = _browserStack;
            HookBrowser(site);
            HookLivePage(site.CoreWebView2);
            if (TestMode) site.CoreWebView2.Navigate("about:blank");
            else site.CoreWebView2.Navigate($"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(_e.Settings.League)}");
            _browserError = null;
            ShowSignIn();
        }
        catch (Exception ex)
        {
            Root.Children.Remove(park);
            _browserError = ex.Message;
            ShowSignIn();
            Log.Error("live search", "the browser (WebView2) did not start", ex);
            throw;
        }
    }

    /// <summary>
    /// A browser's events (the trade site's page and each search tab's): its page loads wake the waiting searches; the page's tab strip, "This search" and
    /// the bar above the browser follow the page the browser on screen shows (the site changes its address without a new page when Search is pressed),
    /// and back / forward follow its history. In a check run (TestMode) it never leaves about:blank.
    /// </summary>
    void HookBrowser(WebView2 view)
    {
        var core = view.CoreWebView2;
        core.NavigationCompleted += (_, _) => BrowserPageLoaded(view);
        core.SourceChanged += (_, _) =>
        {
            KeepSeenSearch(view); // T30: each new trade search a browser shows is kept in Item searches
            if (view == _browser) ShowBrowserPlace();
        };
        core.HistoryChanged += (_, _) => { if (view == _browser) ShowBrowserHistory(); };
        WatchPageTimes(core); // round 113: the trade page's own live search times, beside the app's
        if (!TestMode) return;
        // A check run's browser never leaves about:blank (the embedded browser ignores HTTPS_PROXY, so the proxy that shuts a check run's other requests
        // does not stop it): every navigation to anything else - a search opened, a tab clicked, a link, a new window - is cancelled. Every search tab's
        // browser gets the same guard as the trade site's.
        core.NavigationStarting += (_, a) =>
        {
            if (a.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
            a.Cancel = true;
            Log.Info("Check run: the browser stays at about:blank (" + a.Uri + " not loaded).");
        };
        core.NewWindowRequested += (_, a) => a.Handled = true;
    }

    /// <summary>
    /// His trade site session, read from the browser's own cookie store when a search connects; nothing of it is written or logged by the app. Read from the
    /// trade site's page: every search tab's browser shares its profile, so its cookies are the same.
    /// Two cookies, as the site's own page sends: POESESSID (the session) and POETOKEN (a one-day token the site gives the browser when it signs him in on a
    /// page load; VERIFIED 12-12 in the browser's cookie names and dates). 12-12 00:57: the site answered 401 to POESESSID alone while its own page still
    /// took him as signed in. Without a POETOKEN, POESESSID goes alone, as before.
    /// </summary>
    async Task<string?> ReadSessionAsync()
    {
        try { if (_browserReady is { } ready) await ready; } catch { return null; }
        if (_siteBrowser?.CoreWebView2 is not { } core) return null;
        var cookies = await core.CookieManager.GetCookiesAsync("https://www.pathofexile.com");
        string? Value(string name) => cookies.FirstOrDefault(c => c.Name == name)?.Value is { Length: > 0 } v ? v : null;
        if (Value("POESESSID") is not { } session) return null;
        return "POESESSID=" + session + (Value("POETOKEN") is { } token ? "; POETOKEN=" + token : "");
    }

    /// <summary>
    /// After each page a browser loads: waiting searches try again at once (a sign-in ends with a page load, in whichever browser he signed in). Whether he is
    /// signed in is not read from the session cookie: the site gives one to every visitor (VERIFIED 12-06: a fresh browser had one before any sign-in). The
    /// site's answer to a live search says it: "live", or "refused (HTTP 401)" (VERIFIED 12-06 for a session it does not know).
    /// </summary>
    void BrowserPageLoaded(WebView2 view)
    {
        // The address without what follows the "?": a sign-in's addresses carry one-time codes there, which stay out of the log.
        Log.Info($"Browser: {view.Source?.GetLeftPart(UriPartial.Path)} ({_live?.Runs.Count ?? 0} saved live searches)");
        if (view == _siteBrowser) _keptOpening = null; // a kept search's Open may load it again (T30, F4)
        _live?.Wake();
        if (view == _browser) ShowBrowserPlace();
    }

    /// <summary>
    /// The chip at the page's top right: "signed in" once a search is live (the site accepted his session), "not signed in" while the site refuses it,
    /// otherwise "sign in on the right"; the whole explanation in its tooltip.
    /// CLAUDE-CHOICE(signed-in-chip): read from the searches' own statuses (the cookie cannot say it, see BrowserPageLoaded) | IMPLIES: with no search
    /// running the chip says "sign in on the right" even when he is signed in.
    /// </summary>
    void ShowSignIn()
    {
        string text, brush;
        if (_browserError is { } why) (text, brush) = ("the browser did not start", "VerdictWorse");
        else if (_siteBrowser?.CoreWebView2 is null) (text, brush) = ("starting the browser", "OnSurfaceFaint");
        else if (_live?.Runs.Any(r => r.Status == "live") == true) (text, brush) = ("signed in", "Live");
        else if (_live?.Runs.Any(r => r.Status.Contains("refused", StringComparison.Ordinal)) == true) (text, brush) = ("not signed in", "VerdictWorse");
        else (text, brush) = ("sign in on the right", "OnSurfaceMuted");
        LiveSignIn.Text = text;
        LiveSignIn.Foreground = LiveBrush(brush);
        LiveSignInDot.Fill = LiveBrush(brush);
        LiveSignIn.ToolTip = _browserError is { } error
            ? "The browser did not start: " + error
            : "Sign in to the trade site in the browser on the right (its Continue button; the site asks before it shows a search). A search says \"live\" " +
              "once the site accepts you, and \"refused (HTTP 401)\" while it does not.";
    }

    // ===================================================================================================================================================
    // The browser: its tabs (one per search), its bar, "This search"
    // ===================================================================================================================================================

    /// <summary>
    /// A trade search opened in the app's browser, on the Item search page (the price check's "Open search" button calls it, each search's tab, a right
    /// click in the page's list and the browser's own tab strip).
    /// </summary>
    public void OpenSearchInBrowser(string league, string searchId)
    {
        Pages.SelectedItem = LivePage;
        // A saved search opens in its own tab's browser (kept 60 s after it is left); any other search in the trade site's page.
        if (RunOf((league, searchId)) is { } run)
        {
            _ = ShowRunBrowserAsync(run, toItsSearch: true);
            return;
        }
        _ = NavigateWhenReadyAsync(SearchUrl(league, searchId), league, searchId);
    }

    static string SearchUrl(string league, string searchId) =>
        $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}" + (searchId.Length > 0 ? "/" + searchId : "");

    /// <summary>The trade site's page brought on screen and sent to a page (a search that is not a saved search's, or the empty search page).</summary>
    async Task NavigateWhenReadyAsync(string url, string league, string searchId)
    {
        try
        {
            if (_browserReady is { } ready) await ready;
            if (_siteBrowser?.CoreWebView2 is { } core)
            {
                ShowBrowser(_siteBrowser);
                core.Navigate(url);
            }
            else LiveAddNote.Text = "The browser is not running, so the search did not open: " + url;
        }
        catch (Exception ex)
        {
            LiveAddNote.Text = "The search did not open in the browser: " + ex.Message;
            Log.Error("live search", "a search did not open in the browser", ex, new { league, searchId });
        }
    }

    /// <summary>
    /// One browser on screen in the page's browser area (the trade site's page or a search tab's); the others hidden in place. A search tab's browser left
    /// starts its 60 s clock (his keep), the one shown stops its own. The bar, "This search" and the tab strip follow the one shown.
    /// CLAUDE-CHOICE(browser-keep-page-off): the clock runs only for a tab's browser that is not the one in the page's browser area; the one there is kept
    /// while another page of the app is open (as the one browser was) | IMPLIES: leaving the Item search page unloads nothing; the tab shown there when he
    /// comes back is as he left it.
    /// </summary>
    void ShowBrowser(WebView2 view)
    {
        if (_browserStack is null) return;
        var before = _browser;
        if (before != view) SaveLiveInputs(before); // the tab left keeps its price row and Sellers (inputs-per-tab)
        _shownBrowser = view == _siteBrowser ? null : view;
        if (before != view) RestoreLiveInputs(view);
        foreach (UIElement child in _browserStack.Children) child.Visibility = child == view ? Visibility.Visible : Visibility.Hidden;
        foreach (var kept in _tabBrowsers.Values)
            if (kept.View == view) kept.Keep.Stop();
            else if (!kept.Keep.IsEnabled)
            {
                kept.LeftAt = DateTime.UtcNow;
                kept.Keep.Start();
            }
        // A tab opened from the Search history keeps as a saved search's tab does (history-tab-keeps-as-saved, the fresh check's F3).
        foreach (var draft in _draftBrowsers)
            if (draft.Keep is not { } clock) continue;
            else if (draft.View == view) clock.Stop();
            else if (!clock.IsEnabled)
            {
                draft.LeftAt = DateTime.UtcNow;
                clock.Start();
            }
        CapKeptBrowsers(view);
        ShowBrowserHistory();
        ShowBrowserPlace();
    }

    /// <summary>His 60 s, with the cap (browser-keep-cap): past 4 unseen, the least recently seen go first (the one on screen is not counted).</summary>
    void CapKeptBrowsers(WebView2 onScreen)
    {
        // The tabs opened from the Search history that still show their search are counted with them (history-tab-keeps-as-saved).
        var why = $"more than {KeptBrowserCap} tabs kept unseen; it was left longest ago";
        var unseen = _tabBrowsers.Where(kv => kv.Value.View != onScreen).Select(kv => (kv.Value.LeftAt, Drop: (Action)(() => DropRunBrowser(kv.Key, kv.Value, why))))
            .Concat(_draftBrowsers.Where(d => d.View != onScreen && HistoryTabShowsItsSearch(d)).Select(d => (d.LeftAt, Drop: (Action)(() => CloseLiveDraft(d, why)))))
            .OrderBy(u => u.LeftAt).SkipLast(KeptBrowserCap).ToList();
        foreach (var u in unseen) u.Drop();
    }

    /// <summary>Every search tab's browser disposed when the window closes (the review of round 2, item 1); the trade site's page goes with the window.</summary>
    void DisposeTabBrowsers()
    {
        foreach (var tab in _tabBrowsers.Values.ToList())
        {
            tab.Keep.Stop();
            tab.Gone = true;
            _browserStack?.Children.Remove(tab.View);
            tab.View.Dispose();
        }
        _tabBrowsers.Clear();
        foreach (var draft in _draftBrowsers) // the New search tabs' browsers too (new-search-tabs-kept)
        {
            draft.Gone = true;
            draft.Keep?.Stop();
            _browserStack?.Children.Remove(draft.View);
            draft.View.Dispose();
        }
        _draftBrowsers.Clear();
        _shownBrowser = null;
    }

    /// <summary>
    /// A saved search's tab clicked (or the search opened from its tab, the list's right click, the price check or the Price monitor): its own browser on
    /// screen - the kept one when it is still loaded (no reload), else a new one, made on the trade site page's profile and loading the search.
    /// toItsSearch: a kept browser now on another page (he changed the filters and pressed the site's Search) is sent back to the search's own page.
    /// CLAUDE-CHOICE(browser-tab-click-keeps-page): a click on the tab strip shows a kept browser as he left it (its page, filters he set and did not search,
    /// its history); "Open in the browser" / a right click / the price check send it to the search's page | IMPLIES: after a tab's price is changed (a new
    /// id) its kept browser still shows the old id until it is opened from the search's tab or reloads after 60 s unseen.
    /// How many are kept: his 60 s, and at most 4 unseen (CLAUDE-CHOICE browser-keep-cap, at KeptBrowserCap; it replaces browser-keep-no-cap).
    /// </summary>
    async Task ShowRunBrowserAsync(LiveRun run, bool toItsSearch)
    {
        try
        {
            if (_tabBrowsers.TryGetValue(run, out var kept))
            {
                ShowBrowser(kept.View);
                await kept.Ready;
                if (toItsSearch && !kept.Gone && kept.View.CoreWebView2 is { } core && RunOf(BrowserSearchOf(kept.View)) != run)
                    core.Navigate(SearchUrl(run.Spec.League, run.Spec.SearchId));
                return;
            }
            // The trade site's page shows this search (it was made live there, or found again with the site's Search): it is this tab's page.
            if (_siteBrowser is { } site && RunOf(BrowserSearchOf(site)) == run)
            {
                ShowBrowser(site);
                return;
            }
            if (_browserReady is { } ready) await ready;
            if (_live is not { } live || !live.Runs.Contains(run)) return;
            if (_tabBrowsers.TryGetValue(run, out kept))
            {
                ShowBrowser(kept.View); // made by a second click while the trade site's page was starting
                return;
            }
            if (_browserEnv is null || _browserStack is null)
            {
                LiveAddNote.Text = "The browser is not running, so the search did not open.";
                return;
            }
            // The new browser goes into the window at once, in the page's browser area (the page is open: its tab was clicked), so it has a window of its
            // own before it starts (see StartBrowserAsync); it stays there, hidden when another is shown, until it is disposed.
            var view = new WebView2 { Visibility = Visibility.Visible };
            var tab = new TabBrowser { View = view, Keep = new DispatcherTimer { Interval = BrowserKeep } };
            tab.Keep.Tick += (_, _) => DropRunBrowser(run, tab, $"not looked at for {BrowserKeep.TotalSeconds:0} s", byClock: true);
            _tabBrowsers[run] = tab;
            _browserStack.Children.Add(view);
            ShowBrowser(view);
            tab.Ready = StartRunBrowserAsync(run, tab);
            await tab.Ready;
        }
        catch (Exception ex)
        {
            LiveAddNote.Text = $"\"{run.Spec.Name}\" did not open in the browser: " + ex.Message;
            Log.Error("live search", "a search tab's browser did not start", ex, new { search = run.Spec.Name });
            if (_tabBrowsers.TryGetValue(run, out var failed)) DropRunBrowser(run, failed, "it did not start");
        }
    }

    /// <summary>A search tab's new browser started on the trade site page's environment (his profile), its events hooked, its search loaded.</summary>
    async Task StartRunBrowserAsync(LiveRun run, TabBrowser tab)
    {
        try { await tab.View.EnsureCoreWebView2Async(_browserEnv); }
        catch (Exception) when (tab.Gone) { return; } // disposed while it started (60 s unseen, or its search removed)
        if (tab.Gone) return;
        HookBrowser(tab.View);
        // In a check run the guard (HookBrowser) cancels this and the browser stays at about:blank, as the trade site's page does.
        tab.View.CoreWebView2.Navigate(SearchUrl(run.Spec.League, run.Spec.SearchId));
        Log.Info($"Browser: \"{run.Spec.Name}\"'s tab loaded in a browser of its own (kept {BrowserKeep.TotalSeconds:0} s after it is left).");
    }

    /// <summary>
    /// A search tab's browser disposed (Dispose(): its page and its renderer unloaded) - after 60 s unseen, when its search is removed, or when it did not
    /// start; its tab shows the moon. The one on screen is never dropped by its clock; when its search is removed the trade site's page is shown instead.
    /// </summary>
    void DropRunBrowser(LiveRun run, TabBrowser tab, string why, bool byClock = false)
    {
        tab.Keep.Stop();
        if (!_tabBrowsers.TryGetValue(run, out var now) || now != tab) return;
        var gone = _live is not { } live || !live.Runs.Contains(run);
        var shown = tab.View == _shownBrowser;
        if (shown && byClock && !gone) return;
        tab.Gone = true;
        _tabBrowsers.Remove(run);
        if (shown)
        {
            if (_siteBrowser is not null) ShowBrowser(_siteBrowser); // the trade site's page on screen instead (the bar and the tab strip follow)
            else _shownBrowser = null;
        }
        _browserStack?.Children.Remove(tab.View);
        ForgetLiveTab(tab.View); // its pending name and its price row go with it (the fresh check's F6)
        tab.View.Dispose();
        Log.Info($"Browser: \"{run.Spec.Name}\"'s tab unloaded ({why}).");
        if (!shown && !gone) ShowBrowserPlace(); // its tab shows the moon
    }

    /// <summary>The removed searches' tab browsers disposed (ShowLiveList, after a Remove or a tab's ✕).</summary>
    void DropRemovedRunBrowsers()
    {
        if (_live is not { } live) return;
        foreach (var (run, tab) in _tabBrowsers.Where(kv => !live.Runs.Contains(kv.Key)).ToList()) DropRunBrowser(run, tab, "its search was removed");
    }

    /// <summary>The trade search the browser shows (its league and id), or null when it shows no search (the site's empty search page, another page).</summary>
    // T60's check stands a made-up search in for it while Create price monitor is pressed (CheckOpenSearch: TestMode only, null in his app).
    (string League, string Id)? BrowserSearch() => CheckOpenSearch is { } check && _live?.ParseSearch(check) is { } made ? made : BrowserSearchOf(_browser);

    /// <summary>The trade search one browser shows, or null.</summary>
    (string League, string Id)? BrowserSearchOf(WebView2? view)
    {
        var source = view?.CoreWebView2?.Source;
        return string.IsNullOrEmpty(source) || _live is null ? null : _live.ParseSearch(source);
    }

    /// <summary>
    /// The live search for a search: the same id, else (round 17, the fresh check's F6) the same query under another id - the site's own id for it
    /// (KeptSearchStore.SameSearch, kept-same-query-is-one), so the site's page showing a live search's query is that search's page.
    /// </summary>
    LiveRun? RunOf((string League, string Id)? search) =>
        search is not { } s || _live is not { } live ? null
        : live.Runs.FirstOrDefault(r => r.Spec.SearchId == s.Id && r.Spec.League == s.League)
          ?? (_kept is { } store ? live.Runs.FirstOrDefault(r => store.SameSearch(r.Spec.League, r.Spec.SearchId, s.League, s.Id)) : null);

    /// <summary>Everything that follows the page the browser shows: "This search", the browser's tab strip and the bar above it.</summary>
    void ShowBrowserPlace()
    {
        var search = BrowserSearch();
        Theme.Motion.Switched(LiveThisCard, "item search browser tab", _browser is { } shownView ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shownView) : null); // UAN12: another browser tab shown - This search slides in (the browser itself is drawn by Windows and cannot move); keyed by the browser's id (F9)
        ShowThisSearch(search);
        SyncBrowserTabs(search);
        ShowBrowserBar(search);
    }

    void ShowBrowserHistory()
    {
        if (_browser?.CoreWebView2 is not { } core)
        {
            // A search tab's browser still starting: nothing to go back to yet.
            LiveBackButton.IsEnabled = false;
            LiveForwardButton.IsEnabled = false;
            return;
        }
        LiveBackButton.IsEnabled = core.CanGoBack;
        LiveForwardButton.IsEnabled = core.CanGoForward;
    }

    /// <summary>
    /// The browser's own tabs (05), one per search, the shown one joined to the bar below it, then "+ New search". Dillon 12-06: "click test search, pulls
    /// up its search window, click test, it pulls up its search window, kind of like different tabs on a browser"; "I'm fine with it reloading every time
    /// that you click it ... maybe we give it like a 60-second timeout" (a moon on an unloaded tab).
    /// His keep is built as he set it (the review U1's finding 1; the earlier CLAUDE-CHOICE(browser-tabs), one browser and no keep, is gone): each search
    /// tab has a browser of its own (ShowRunBrowserAsync), all on the trade site page's profile; a tab left keeps its page for 60 s and is then disposed
    /// (DropRunBrowser); the moon shows only on a tab whose browser is gone, and a click on it loads the search again. The trade site's own page
    /// (_siteBrowser: the sign-in, "+ New search", any search that is not a saved one) stays loaded.
    /// The tab shown: the one whose browser is on screen; while the trade site's page is, the saved search it shows (if it shows one).
    /// </summary>
    void SyncBrowserTabs((string League, string Id)? search)
    {
        if (_live is not { } live) return;
        LiveBrowserTabs.Children.Clear();
        // The search the trade site's page shows is loaded there (a click shows that page and loads nothing new): no moon on it (the review of round 2,
        // item 5), even while a search tab's browser is on screen.
        var onSitePage = RunOf(BrowserSearchOf(_siteBrowser));
        // The site's page is that search's tab's page only while the search has no browser of its own; else it keeps a tab of its own (the fresh check's
        // F1: the site's own page never loses its tab).
        var sitePageIsRunTab = onSitePage is not null && !_tabBrowsers.ContainsKey(onSitePage);
        var shownRun = _shownBrowser is { } onScreen ? _tabBrowsers.FirstOrDefault(kv => kv.Value.View == onScreen).Key : sitePageIsRunTab ? onSitePage : null;
        foreach (var run in live.Runs)
        {
            var shown = run == shownRun;
            var loaded = shown || run == onSitePage || _tabBrowsers.ContainsKey(run);
            var dot = new Shapes.Ellipse { Width = 8, Height = 8, Fill = LiveBrush(run.Status == "live" ? "Live" : "OnSurfaceFaint"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, LiveText(run.Spec.Name, 13, shown ? "OnSurface" : "OnSurfaceMuted", bold: shown) } };
            if (!loaded)
                row.Children.Add(new TextBlock
                {
                    Text = "☾", FontSize = 12, Foreground = LiveBrush("OnSurfaceFaint"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = $"Not loaded (not looked at for {BrowserKeep.TotalSeconds:0} s, or left longest ago of more than {KeptBrowserCap} kept): it loads again when clicked",
                });
            var tab = new Border
            {
                Height = 36, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 4, -1), CornerRadius = new CornerRadius(14, 14, 0, 0),
                BorderThickness = new Thickness(1, 1, 1, 0), Cursor = Cursors.Hand, Child = row,
                Background = LiveBrush(shown ? "SurfaceRaised" : "LiveTabIdle"), BorderBrush = LiveBrush(shown ? "OutlineStrong" : "Outline"),
                ToolTip = shown ? $"{run.Spec.Name}: shown below"
                    : loaded ? $"Show \"{run.Spec.Name}\" in the browser (still loaded: kept {BrowserKeep.TotalSeconds:0} s after it is left)"
                    : $"Show \"{run.Spec.Name}\" in the browser (it loads again)",
            };
            Panel.SetZIndex(tab, shown ? 1 : 0);
            tab.MouseLeftButtonUp += (_, _) =>
            {
                Pages.SelectedItem = LivePage;
                _ = ShowRunBrowserAsync(run, toItsSearch: false);
            };
            LiveBrowserTabs.Children.Add(tab);
        }
        // TM10 (Dillon 12-06 16:48: "It should be a button rather than like these tabs across the top. I think it should generate these tabs across the
        // top"): the "+ New search" place at the strip's end is gone (the New search button on the left, LiveNewSearchButton); after the saved searches
        // come the unsaved ones - the trade site's own page while it shows no saved search, then each New search tab.
        // CLAUDE-CHOICE(unsaved-tabs): the trade site's own page is a tab of its own ("New search", or its search's name) while it shows no saved search,
        // with no ✕ (it holds the sign-in and the price check's Open search); each New search tab has a ✕; an unsaved tab's dot is a hollow ring |
        // IMPLIES: there is always at least one unsaved tab unless the site's own page shows a saved search (and is that search's tab).
        if (_siteBrowser is { } site && !sitePageIsRunTab) LiveBrowserTabs.Children.Add(UnsavedBrowserTab(site, 1, null));
        foreach (var draft in _draftBrowsers) LiveBrowserTabs.Children.Add(UnsavedBrowserTab(draft.View, draft.Number, draft));
    }

    /// <summary>An unsaved search's tab in the browser's strip (unsaved-tabs): the same look as a saved search's, a hollow ring for its dot, its ✕ when it
    /// is a New search tab.</summary>
    Border UnsavedBrowserTab(WebView2 view, int number, DraftBrowser? draft)
    {
        var shown = view == _browser;
        var name = UnsavedTabName(view, number);
        // Its tooltip says truthfully whether what it shows is in Item searches (the fresh check's F1): a tab not adopted can show a saved search whose
        // own tab is another.
        var saved = RunOf(BrowserSearchOf(view));
        var where = saved is null ? " - not in Item searches yet (Create live search on the left puts it there)"
            : $" - the same search as \"{saved.Spec.Name}\" in Item searches, whose own tab is \"{saved.Spec.Name}\"";
        var ring = new Shapes.Ellipse
        {
            Width = 8, Height = 8, Stroke = LiveBrush("OnSurfaceFaint"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { ring, LiveText(name, 13, shown ? "OnSurface" : "OnSurfaceMuted", bold: shown) } };
        if (draft is not null)
        {
            var close = new TextBlock
            {
                Text = "✕", FontSize = 11, Foreground = LiveBrush("OnSurfaceFaint"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = saved is null ? "Close this tab (what it shows is not in Item searches, so it is gone)" : $"Close this tab (\"{saved.Spec.Name}\" stays in Item searches)",
            };
            close.MouseLeftButtonUp += (_, a) =>
            {
                a.Handled = true; // the tab's own click does not run
                CloseLiveDraft(draft);
            };
            row.Children.Add(close);
        }
        var tab = new Border
        {
            Height = 36, Padding = new Thickness(16, 0, draft is null ? 16 : 12, 0), Margin = new Thickness(0, 0, 4, -1), CornerRadius = new CornerRadius(14, 14, 0, 0),
            BorderThickness = new Thickness(1, 1, 1, 0), Cursor = Cursors.Hand, Child = row,
            Background = LiveBrush(shown ? "SurfaceRaised" : "LiveTabIdle"), BorderBrush = LiveBrush(shown ? "OutlineStrong" : "Outline"),
            ToolTip = (shown ? $"{name}: shown below" : $"Show \"{name}\" in the browser") + where,
        };
        Panel.SetZIndex(tab, shown ? 1 : 0);
        tab.MouseLeftButtonUp += (_, _) =>
        {
            Pages.SelectedItem = LivePage;
            if (draft is { Gone: true }) return;
            ShowBrowser(view);
        };
        return tab;
    }

    /// <summary>
    /// An unsaved tab's name: the one he gave it with the pencil, else its search's own (auto) name, else "New search" ("New search 2", ...). It is an
    /// unsaved tab (not adopted) even when it shows a saved search whose own tab is another; then its name says "(copy)" so two tabs never read alike.
    /// CLAUDE-CHOICE(unsaved-copy-name): an unsaved tab showing a search that is in Item searches is named "<its name> (copy)" | IMPLIES: the saved
    /// search's own tab keeps the plain name; the copy's tooltip names the saved search.
    /// </summary>
    string UnsavedTabName(WebView2 view, int number)
    {
        if (PendingNameFor(view, BrowserSearchOf(view)) is { } given) return given; // pending-name-per-search
        // T62: a tab opened from the Search history is named after its search while its page is still blank (a check run's stays blank).
        var source = view.CoreWebView2?.Source ?? "";
        var opened = source.Length == 0 || source.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ? _draftBrowsers.FirstOrDefault(d => d.View == view)?.OpenedFor : null;
        if ((BrowserSearchOf(view) ?? opened) is { } s)
        {
            if (RunOf(s) is { } run) return run.Spec.Name + " (copy)";
            // CLAUDE-CHOICE(tab-takes-kept-name): a tab showing a kept search he named (the pencil, or the price check's Save) takes that name, as This
            // search does | IMPLIES: a search opened from the history reads the same on its card, its tab and the bar above the browser.
            if (KeptNameOf(s) is { } keptName) return keptName;
            if (LiveSummaryOf(s.Id).Auto is { Length: > 0 } auto) return auto;
        }
        return number > 1 ? $"New search {number}" : "New search";
    }

    /// <summary>
    /// A New search tab on which Create live search was pressed becomes that search's tab (only then - the fresh check's F1: a tab is adopted for the tab
    /// it was pressed on, never because it shows the same search as another): its browser is kept as a saved search tab's is (60 s unseen,
    /// KeptBrowserCap) - new-search-tabs-kept.
    /// </summary>
    void AdoptLiveDraft(DraftBrowser draft, LiveRun run)
    {
        _draftBrowsers.Remove(draft);
        draft.Keep?.Stop(); // the live search's tab has its own clock
        _livePendingNames.Remove(draft.View);
        var tab = new TabBrowser { View = draft.View, Keep = new DispatcherTimer { Interval = BrowserKeep }, Ready = draft.Ready };
        tab.Keep.Tick += (_, _) => DropRunBrowser(run, tab, $"not looked at for {BrowserKeep.TotalSeconds:0} s", byClock: true);
        _tabBrowsers[run] = tab;
        if (draft.View != _browser)
        {
            tab.LeftAt = DateTime.UtcNow;
            tab.Keep.Start();
            // Left unseen when it was adopted (he clicked another tab while it was made live): the cap counts it now, not at the next tab shown (F7).
            if (_browser is { } onScreen) CapKeptBrowsers(onScreen);
        }
        Log.Info($"Browser: a New search tab is now \"{run.Spec.Name}\"'s tab (kept {BrowserKeep.TotalSeconds:0} s after it is left).");
    }

    /// <summary>A New search tab's ✕: its browser disposed; when it was on screen the trade site's own page shows instead.</summary>
    void CloseLiveDraft(DraftBrowser draft, string? why = null)
    {
        if (!_draftBrowsers.Remove(draft)) return;
        draft.Gone = true;
        draft.Keep?.Stop();
        if (draft.View == _shownBrowser)
        {
            if (_siteBrowser is not null) ShowBrowser(_siteBrowser);
            else _shownBrowser = null;
        }
        ForgetLiveTab(draft.View); // after ShowBrowser, which keeps the tab left's inputs
        _browserStack?.Children.Remove(draft.View);
        draft.View.Dispose();
        Log.Info($"Browser: New search tab {draft.Number} closed{(why is null ? "" : " (" + why + ")")}.");
        ShowBrowserPlace();
    }

    /// <summary>
    /// The bar above the browser (05): back, forward, refresh, the shown search's name and what it searches, Copy URL and Open in your browser - no address
    /// (Dillon 12-06: "I don't know that we need like a whole URL. I'd love to just have like a copy URL button" / "I like the open your browser button, or
    /// I like the refresh button").
    /// </summary>
    void ShowBrowserBar((string League, string Id)? search)
    {
        if (search is not { } s)
        {
            // An unsaved tab's name over its page, the same as on its tab (TM10's New search tabs; the trade site's own page too - the fresh check's F9);
            // "Trade site" for anything else.
            var draft = _draftBrowsers.FirstOrDefault(d => d.View == _browser);
            LiveBrowserTitle.Text = draft is not null ? UnsavedTabName(draft.View, draft.Number)
                : _siteBrowser is { } site && _browser == site ? UnsavedTabName(site, 1) : "Trade site";
            LiveBrowserSub.Text = _e.Settings.League;
            return;
        }
        LiveBrowserTitle.Text = LiveThisName.Text;
        var summary = LiveSummaryOf(s.Id);
        LiveBrowserSub.Text = $"{s.League}  ·  {summary.What}";
    }

    /// <summary>
    /// The New search button (the left column, TM10): a new tab across the top with the trade site's empty search page, in a browser of its own; the
    /// search he was making stays in its own tab. Dillon 12-06 16:48: "so you can press new and it creates you a new one ... When I press new search, it
    /// actually just wipes my search." (The earlier CLAUDE-CHOICE(new-search-in-site-page), which loaded it in the trade site's own page, is gone.)
    /// </summary>
    void LiveNewSearch_Click(object sender, RoutedEventArgs args)
    {
        Pages.SelectedItem = LivePage;
        _ = OpenNewSearchTabAsync();
    }

    /// <summary>
    /// A New search tab made, shown and started (new-search-tabs-kept); the reason under Create live search when the browser is not running. Given a
    /// search (a kept one opened from the Search history, T62), the tab opens at that search instead of the empty search page.
    /// </summary>
    async Task OpenNewSearchTabAsync(string? league = null, string? searchId = null)
    {
        DraftBrowser? draft = null;
        try
        {
            if (_browserReady is { } ready) await ready;
            if (_browserEnv is null || _browserStack is null)
            {
                LiveAddNote.Text = "The browser is not running, so no new search tab was opened.";
                return;
            }
            // As a search tab's browser (ShowRunBrowserAsync): into the page's browser area at once, so it has a window before it starts.
            draft = new DraftBrowser
            {
                View = new WebView2 { Visibility = Visibility.Visible }, Number = ++_draftNumber,
                OpenedFor = league is { Length: > 0 } && searchId is { Length: > 0 } ? (league, searchId) : null,
                Keep = league is { Length: > 0 } && searchId is { Length: > 0 } ? new DispatcherTimer { Interval = BrowserKeep } : null,
            };
            if (draft.Keep is { } clock)
            {
                var made = draft;
                clock.Tick += (_, _) =>
                {
                    clock.Stop();
                    if (!made.Gone && made.View != _browser && HistoryTabShowsItsSearch(made)) CloseLiveDraft(made, $"not looked at for {BrowserKeep.TotalSeconds:0} s");
                };
            }
            _draftBrowsers.Add(draft);
            if (draft.OpenedFor is not null) _keptOpening = null; // its tab is there now: a second Open shows it (TabShowing)
            _browserStack.Children.Add(draft.View);
            ShowBrowser(draft.View);
            draft.Ready = StartDraftBrowserAsync(draft);
            await draft.Ready;
        }
        catch (Exception ex)
        {
            // A tab whose browser did not start is taken away, as ShowRunBrowserAsync drops a failed tab (the fresh check's F2).
            if (draft is not null) CloseLiveDraft(draft);
            LiveAddNote.Text = "The new search tab did not open: " + ex.Message;
            Log.Error("live search", "a New search tab's browser did not start", ex);
        }
    }

    /// <summary>A New search tab's browser started on the trade site page's environment (his profile), its events hooked, the empty search page loaded.</summary>
    async Task StartDraftBrowserAsync(DraftBrowser draft)
    {
        try { await draft.View.EnsureCoreWebView2Async(_browserEnv); }
        catch (Exception) when (draft.Gone) { return; } // its ✕ closed it while it started
        if (draft.Gone) return;
        HookBrowser(draft.View);
        // In a check run the guard (HookBrowser) cancels this and the browser stays at about:blank, as the trade site's page does.
        draft.View.CoreWebView2.Navigate(draft.OpenedFor is { } kept ? SearchUrl(kept.League, kept.Id) : SearchUrl(_e.Settings.League, ""));
        if (draft.View == _browser) ShowBrowserHistory();
        Log.Info($"Browser: New search tab {draft.Number} opened ({(draft.OpenedFor is null ? "the trade site's empty search page" : "a search from the Search history")}).");
    }

    void LiveBack_Click(object sender, RoutedEventArgs args)
    {
        if (_browser?.CoreWebView2 is { CanGoBack: true } core) core.GoBack();
    }

    void LiveForward_Click(object sender, RoutedEventArgs args)
    {
        if (_browser?.CoreWebView2 is { CanGoForward: true } core) core.GoForward();
    }

    void LiveRefresh_Click(object sender, RoutedEventArgs args) => _browser?.CoreWebView2?.Reload();

    /// <summary>The shown page's address to the clipboard; the button says "Copied" for a moment.</summary>
    async void LiveCopyUrl_Click(object sender, RoutedEventArgs args)
    {
        var url = _browser?.CoreWebView2?.Source;
        if (string.IsNullOrEmpty(url)) return;
        try { global::System.Windows.Clipboard.SetText(url); }
        catch (Exception ex)
        {
            LiveAddNote.Text = "The address was not copied (the clipboard was busy): " + ex.Message;
            return;
        }
        LiveCopyUrlText.Text = "Copied";
        await Task.Delay(1500);
        LiveCopyUrlText.Text = "Copy URL";
    }

    /// <summary>The shown page in his own browser (Windows' default).</summary>
    void LiveOpenOutside_Click(object sender, RoutedEventArgs args)
    {
        var url = _browser?.CoreWebView2?.Source;
        if (string.IsNullOrEmpty(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            LiveAddNote.Text = "Your browser did not open: " + ex.Message;
            Log.Error("live search", "the page did not open in his own browser", ex, new { url });
        }
    }

    /// <summary>
    /// "This search" (05): the search open in the browser - its name, what it searches and its stat lines - with the "auto name" box and the pencil
    /// (Dillon 12-06: "the name of the search should be whatever item you're searching up ... Or you can like have a pencil and manually name it. So it's
    /// either like in auto name mode or it's like in rename mode"; "I think just have this auto name checkbox in the pencil to rename it"). The page's price
    /// row is filled from the search's own price when the browser shows another search.
    /// CLAUDE-CHOICE(price-row-follows-browser): the row is filled again only when the browser shows a different search id | IMPLIES: a price he typed is
    /// replaced when the site's Search makes a new id (its own price filter then shows).
    /// </summary>
    void ShowThisSearch((string League, string Id)? search)
    {
        if (search is not { } s)
        {
            LiveThisName.Text = "No search open";
            LiveThisWhat.Text = "Set the filters on the right and press its Search.";
            LiveThisStats.Visibility = Visibility.Collapsed;
            LiveAutoNameBox.IsEnabled = false;
            LiveRenameButton.IsEnabled = false;
            return;
        }
        var summary = LiveSummaryOf(s.Id);
        bool auto;
        if (RunOf(search) is { } run)
        {
            LiveThisName.Text = run.Spec.Name;
            auto = LiveIsAuto(run);
        }
        else
        {
            var given = PendingNameFor(_browser, s) ?? KeptNameOf(s); // pending-name-per-search; a kept search's name of his shows when it is opened again (T30)
            auto = given is null;
            LiveThisName.Text = auto ? (summary.Auto.Length > 0 ? summary.Auto : "New search") : given!;
        }
        LiveAutoNameBox.IsChecked = auto && summary.Readable;
        LiveAutoNameBox.IsEnabled = summary.Readable;
        LiveRenameButton.IsEnabled = true;
        LiveThisWhat.Text = summary.What;
        LiveThisStats.Text = string.Join("  ·  ", summary.Stats);
        LiveThisStats.Visibility = summary.Stats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_livePriceFilledFor != s.Id && _livePagePrice is { } row)
        {
            FillLivePrice(row, summary.Price);
            _livePriceFilledFor = s.Id;
        }
    }

    /// <summary>The pencil: the name becomes a box; Enter or leaving it keeps the name, Escape keeps the old one.</summary>
    void LiveRename_Click(object sender, RoutedEventArgs args)
    {
        if (BrowserSearch() is null) return;
        LiveRenameBox.Text = LiveThisName.Text;
        LiveThisName.Visibility = Visibility.Collapsed;
        Theme.Motion.Appear(LiveRenameBox); // T166: the box fades in where the name was (his pick A: the pop-ups and small changes fade)
        LiveRenameBox.Focus();
        LiveRenameBox.SelectAll();
    }

    void LiveRenameBox_KeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter) { EndLiveRename(keep: true); args.Handled = true; }
        else if (args.Key == Key.Escape) { EndLiveRename(keep: false); args.Handled = true; }
    }

    void LiveRenameBox_LostFocus(object sender, RoutedEventArgs args) => EndLiveRename(keep: true);

    /// <summary>
    /// A name he typed: on a search already in the list it is that search's name (saved); on a search not live yet it is the name Go live gives it.
    /// The name is for the search it was typed on only (pending-name-per-search, at PendingNameFor; it replaced pending-name-kept, under which the name
    /// stayed for the next Go live after the site's Search changed the id).
    /// </summary>
    void EndLiveRename(bool keep)
    {
        if (LiveRenameBox.Visibility != Visibility.Visible) return;
        LiveRenameBox.Visibility = Visibility.Collapsed;
        Theme.Motion.Appear(LiveThisName); // T166: the name fades back in
        var name = LiveRenameBox.Text.Trim();
        if (keep && name.Length > 0 && name != LiveThisName.Text)
        {
            var search = BrowserSearch();
            if (RunOf(search) is { } run)
            {
                Log.Info($"Live search {run.Spec.Name}: renamed \"{name}\"");
                run.Spec.Name = name;
                SaveLiveSpecs();
                ShowLiveList();
                return;
            }
            _livePendingName = name;
            if (_browser is { } named) _livePendingNameFor[named] = search; // the search it was given for (the fresh check's F2)
            if (search is { } open && _kept?.Find(open.League, open.Id) is { } kept) _kept.Rename(kept, name); // its kept card takes the name (T30)
        }
        ShowBrowserPlace();
    }

    /// <summary>
    /// The "auto name" box: ticked, the search takes its auto name again; unticked, the pencil's box opens to name it.
    /// CLAUDE-CHOICE(auto-name-untick-renames): unticking opens the rename box (a search out of auto name needs a name of his) | IMPLIES: leaving the box
    /// with the same name keeps the search in auto name.
    /// </summary>
    void LiveAutoName_Click(object sender, RoutedEventArgs args)
    {
        if (BrowserSearch() is not { } search) return;
        if (LiveAutoNameBox.IsChecked == true)
        {
            var summary = LiveSummaryOf(search.Id);
            if (RunOf(search) is { } run)
            {
                if (summary.Auto.Length > 0 && run.Spec.Name != summary.Auto)
                {
                    run.Spec.Name = summary.Auto;
                    SaveLiveSpecs();
                }
                ShowLiveList();
                return;
            }
            _livePendingName = null;
            if (_kept?.Find(search.League, search.Id) is { } kept) _kept.Rename(kept, ""); // its kept card is named after what it searches again (T30)
            ShowBrowserPlace();
            return;
        }
        LiveAutoNameBox.IsChecked = true;
        LiveRename_Click(sender, args);
    }

    // ===================================================================================================================================================
    // What a search asks for, read from its id; its auto name
    // ===================================================================================================================================================

    static JsonNode? LiveAt(JsonNode? node, params string[] keys)
    {
        foreach (var k in keys) node = node is JsonObject o ? o[k] : null;
        return node;
    }

    /// <summary>A string, or an object's "option" string; "" for anything else.</summary>
    static string LiveStr(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s
        : node is JsonObject o && o["option"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : "";

    static bool LiveOff(JsonNode? node) => node is JsonObject o && o["disabled"] is JsonValue d && d.TryGetValue<bool>(out var off) && off;

    static double? LiveNumber(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    /// <summary>
    /// A filter's number as words show it ("0.125", "35.1"): up to four decimals (the review U1's finding 3 - "0.##" showed 0.125 as "0.13").
    /// CLAUDE-CHOICE(price-text-four-decimals): the cards' and the bar's numbers show up to four decimals; the price boxes show the number whole
    /// (LiveBoxN) | IMPLIES: a price of 0.00001 reads "0" on a card, never in its box.
    /// </summary>
    static string LiveN(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>A price box's number: the whole number as the search has it (round-trip), so reading the box back gives the same number.</summary>
    static string LiveBoxN(double v) => v.ToString("0.###############", CultureInfo.InvariantCulture);

    /// <summary>
    /// Two prices ask the same (the review U1's finding 3): the same currency option, and each bound absent in both or equal within a millionth of its
    /// size - compared as numbers, never as their text, so 0.125 read back from its box is no change.
    /// </summary>
    static bool SameLivePrice(LivePrice a, LivePrice b)
    {
        static bool Near(double? x, double? y) => (x, y) switch
        {
            (null, null) => true,
            ({ } p, { } q) => Math.Abs(p - q) <= 1e-6 * Math.Max(1, Math.Max(Math.Abs(p), Math.Abs(q))),
            _ => false,
        };
        return a.Option == b.Option && Near(a.Min, b.Min) && Near(a.Max, b.Max);
    }

    /// <summary>"35.1+", "up to 82", "75 to 82"; "" with neither.</summary>
    static string LiveBound(JsonObject? value)
    {
        var (min, max) = (LiveNumber(value?["min"]), LiveNumber(value?["max"]));
        return (min, max) switch
        {
            ({ } lo, { } hi) => $"{LiveN(lo)} to {LiveN(hi)}",
            ({ } lo, null) => $"{LiveN(lo)}+",
            (null, { } hi) => $"up to {LiveN(hi)}",
            _ => "",
        };
    }

    /// <summary>A price currency in short, for the cards ("5 div").</summary>
    static string LiveCurrencyShort(string? option) => option switch
    {
        null => "ex equivalent",
        "exalted" => "ex",
        "divine" => "div",
        "chaos" => "chaos",
        "alch" => "alch",
        "exalted_divine" => "ex or div",
        _ => option,
    };

    /// <summary>
    /// What a search id asks for, in short (05's cards): the item (its unique's name, its base or its category), its rarity, item level and equipment
    /// filters; its stat lines; its price. Read from the id itself (MonitorService.DecodeQuery: the site's long ids are the search's filters, gzip and
    /// base64 - no request); the stats' and filters' words from the site's lists the app keeps (SearchText). An id that cannot be read (the site's older
    /// short ids) is not Readable: its search keeps the name it has.
    /// </summary>
    LiveSummary LiveSummaryOf(string searchId)
    {
        var labels = SearchText.Labels();
        if (_liveSummaries.TryGetValue(searchId, out var known) && (known.Labelled || labels is null)) return known;
        JsonObject q;
        try { q = MonitorService.DecodeQuery(searchId); }
        catch (FormatException)
        {
            return _liveSummaries[searchId] = new LiveSummary(false, true, "", "what it searches cannot be read from its id (the site's older short ids)", [],
                "price as the site has it", new LivePrice(null, null, null));
        }

        var name = LiveStr(q["name"]);
        var type = LiveStr(q["type"]);
        var term = LiveStr(q["term"]);
        var typeGroup = q["filters"] is JsonObject groups && groups["type_filters"] is JsonObject tg && !LiveOff(tg) ? tg["filters"] as JsonObject : null;
        var category = typeGroup is null || LiveOff(typeGroup["category"]) ? "" : LiveStr(typeGroup["category"]);
        var categoryText = category.Length == 0 ? "" : _e.CategoryOptions.FirstOrDefault(o => o.Id == category).Text is { Length: > 0 } ct ? ct : category;
        var item = name.Length > 0 ? (type.Length > 0 ? $"{name} ({type})" : name)
            : type.Length > 0 ? type : categoryText.Length > 0 ? categoryText : term.Length > 0 ? $"\"{term}\"" : "Any item";
        var what = new List<string> { item };
        var rarity = typeGroup is null || LiveOff(typeGroup["rarity"]) ? "" : LiveStr(typeGroup["rarity"]);
        var rarityText = rarity switch
        {
            "" or "any" => "",
            "nonunique" => "non-unique",
            "uniquefoil" => "unique (foil)",
            _ => rarity,
        };
        if (rarityText.Length > 0) what.Add(rarityText);
        if (typeGroup?["ilvl"] is JsonObject ilvl && !LiveOff(ilvl) && LiveBound(ilvl) is { Length: > 0 } levels) what.Add("item level " + levels);

        // The attributes a crafting base asks (BaseTracker, attributes-by-requirements): the ones required, the others at most 0 - "Str only".
        if (LiveAt(q, "filters", "req_filters") is JsonObject rg && !LiveOff(rg) && rg["filters"] is JsonObject required)
        {
            var of = new[] { ("str", "Str"), ("dex", "Dex"), ("int", "Int") }.Where(x => required[x.Item1] is JsonObject r && !LiveOff(r) && r["min"] is not null).Select(x => x.Item2).ToList();
            if (of.Count > 0) what.Add(string.Join("/", of) + (required.Any(x => x.Value is JsonObject r && r["max"] is JsonValue v && v.TryGetValue<double>(out var most) && most <= 0) ? " only" : ""));
        }

        // The equipment filters, each in the site's words ("Energy Shield 217+"); the first is the auto name's second half.
        string? firstShort = null;
        if (LiveAt(q, "filters", "equipment_filters") is JsonObject eg && !LiveOff(eg) && eg["filters"] is JsonObject equipment)
            foreach (var (id, value) in equipment)
            {
                if (LiveOff(value) || LiveBound(value as JsonObject) is not { Length: > 0 } bound) continue;
                var label = LiveFilterLabel("equipment_filters", id, value, labels).ToLowerInvariant();
                what.Add($"{label} {bound}");
                firstShort ??= $"{label} {bound}";
            }

        // The stat lines ("#% increased Energy Shield 35.1+"); a "none of these" group's lines start with "not".
        var stats = new List<string>();
        var statRows = new List<LiveStatRow>();
        if (q["stats"] is JsonArray statGroups)
            foreach (var groupNode in statGroups)
            {
                if (groupNode is not JsonObject group || LiveOff(group) || group["filters"] is not JsonArray filters) continue;
                var not = LiveStr(group["type"]) == "not";
                foreach (var f in filters)
                {
                    if (f is not JsonObject filter || LiveOff(filter)) continue;
                    var id = LiveStr(filter["id"]);
                    var known2 = labels?.Stat(id);
                    var text = known2 is { } k ? (k.Kind is "" or "Explicit" or "Pseudo" ? k.Text : $"{k.Kind}: {k.Text}") : id;
                    var bound = LiveBound(filter["value"] as JsonObject);
                    stats.Add((not ? "not " : "") + text + (bound.Length > 0 ? " " + bound : ""));
                    var boundOf = filter["value"] as JsonObject;
                    statRows.Add(LiveStatRowOf((not ? "not " : "") + (known2 is { } kk && !(kk.Kind is "" or "Explicit" or "Pseudo") ? kk.Kind + ": " : ""),
                        known2?.Text ?? id, LiveNumber(boundOf?["min"]), LiveNumber(boundOf?["max"])));
                    if (!not && known2 is { } named) firstShort ??= LiveShortStat(named.Text) + (bound.Length > 0 ? " " + bound : "");
                }
            }

        // The price (the site's trade filters' "price": its min, max and currency option).
        var priceFilter = LiveAt(q, "filters", "trade_filters") is JsonObject trade && !LiveOff(trade) && LiveAt(trade, "filters", "price") is JsonObject p && !LiveOff(p) ? p : null;
        var price = new LivePrice(LiveNumber(priceFilter?["min"]), LiveNumber(priceFilter?["max"]),
            priceFilter?["option"] is JsonValue ov && ov.TryGetValue<string>(out var option) ? option : null);
        var cur = LiveCurrencyShort(price.Option);
        var priceText = (price.Min, price.Max) switch
        {
            ({ } lo, { } hi) => $"{LiveN(lo)} to {LiveN(hi)} {cur}",
            ({ } lo, null) => $"from {LiveN(lo)} {cur}",
            (null, { } hi) => $"up to {LiveN(hi)} {cur}",
            _ => price.Option is null ? "any price" : $"any price in {cur}",
        };

        // CLAUDE-CHOICE(auto-name-shape): "<item> · <first equipment filter or first stat>" as the mock-up's ("Body Armour · energy shield 600+", "Boots ·
        // movement speed 30+"), the item being a unique's name, a base or a category; while the site's lists are not there yet, the item alone | IMPLIES:
        // the second half is the stat's own words shortened ("increased", "maximum", "to" and the # marks dropped), not the mock-up's hand-made words.
        var auto = (name.Length > 0 ? name : type.Length > 0 ? type : categoryText.Length > 0 ? categoryText : "Any item") +
                   (labels is not null && firstShort is { Length: > 0 } second ? " · " + second : "");
        return _liveSummaries[searchId] = new LiveSummary(true, labels is not null, auto, string.Join(", ", what), stats, priceText, price) { Rows = statRows };
    }

    /// <summary>A filter's name in the site's words ("Energy Shield"), through SearchText with the one filter alone; the site's id while its lists are not there.</summary>
    static string LiveFilterLabel(string group, string id, JsonNode? value, SearchText? labels)
    {
        var one = new JsonObject { ["filters"] = new JsonObject { [group] = new JsonObject { ["filters"] = new JsonObject { [id] = value?.DeepClone() } } } };
        var line = SearchText.Lines(one, labels).FirstOrDefault(l => l.Part == "filter" && !l.Heading)?.Text ?? id;
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 ? line[..colon] : line;
    }

    /// <summary>"# to maximum Energy Shield" -> "energy shield"; "#% increased Movement Speed" -> "movement speed".</summary>
    static string LiveShortStat(string text)
    {
        var s = text.Replace("#%", "").Replace("#", "").Replace("+", "").Trim();
        string[] lead = ["to ", "increased ", "reduced ", "maximum ", "total ", "additional "];
        for (var again = true; again;)
        {
            again = false;
            foreach (var word in lead)
                if (s.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                {
                    s = s[word.Length..].TrimStart();
                    again = true;
                }
        }
        return s.ToLowerInvariant();
    }

    /// <summary>
    /// A search is in auto name mode while its name is its auto name.
    /// CLAUDE-CHOICE(auto-name-by-name): the mode is not saved on its own (the saved searches' file has a name only, and Core is not changed tonight):
    /// a search whose name is its auto name, an empty name, or the old default "Search N" is in auto name; any other name is his | IMPLIES: renaming a
    /// search to exactly its auto name puts it back in auto name; a search named while the site's stat list was missing keeps that shorter name as his.
    /// </summary>
    bool LiveIsAuto(LiveRun run)
    {
        var summary = LiveSummaryOf(run.Spec.SearchId);
        return summary.Readable && summary.Auto.Length > 0 &&
               (run.Spec.Name == summary.Auto || run.Spec.Name.Length == 0 || LiveDefaultName.IsMatch(run.Spec.Name));
    }

    /// <summary>Searches in auto name take their auto name (once the site's lists are there to word it); saved when one changed.</summary>
    void LiveSyncAutoNames()
    {
        if (_live is not { } live || SearchText.Labels() is null) return;
        var changed = false;
        foreach (var run in live.Runs)
            if (LiveIsAuto(run) && LiveSummaryOf(run.Spec.SearchId).Auto is var auto && run.Spec.Name != auto)
            {
                run.Spec.Name = auto;
                changed = true;
            }
        // A check run (TestMode) renames in memory only: it never writes his saved searches (the review U1's finding 8).
        if (changed && !TestMode) SaveLiveSpecs();
    }

    /// <summary>
    /// The saved searches' file written again after a rename, an auto name or a new price.
    /// CLAUDE-CHOICE(live-save-from-app): the same file and the same writer LiveSearchService.Save uses (ConfigStore.Save of "live-searches.json" with the
    /// searches' specs in their order), called from here because the service has no rename and Core is not changed tonight | IMPLIES: if Core's file shape
    /// changes, this line changes with it; Core could take a Rename(run, name) and drop it.
    /// </summary>
    void SaveLiveSpecs()
    {
        if (TestMode || _live is not { SaveChanges: true } live) return; // a check run never writes live-searches.json (the review U1's finding 8)
        // A mistake in live-searches.json (LoadError): the file is never written over - not by a rename, a new price or an automatic name either - so
        // his saved searches stay in it until he corrects it (the phase 2 check's F1; Core's own Save refuses the same way).
        if (live.LoadError != null) return;
        ConfigStore.Save("live-searches.json", new LiveSearchList { Searches = live.Runs.Select(r => r.Spec).ToList() });
    }

    // ===================================================================================================================================================
    // The price row and the price filter
    // ===================================================================================================================================================

    /// <summary>
    /// The currencies a search's price can be in - Dillon 12-06: "exalted orbs, chaos orbs, divine orbs, early league alchemy orbs ... And then exalted orb
    /// equivalents" - with the trade site's own option ids (data/cache/trade-filters.json, trade_filters.price: "exalted", "chaos", "divine", "alch"; the
    /// equivalent is the filter with no option, the site's first, "Exalted Orb Equivalent"; its "exalted" is the Exalted Orb alone).
    /// CLAUDE-CHOICE(currency-dots): each currency shows the game's own orb picture as 05c draws it (GameArtImages.ForNameAsync of its name, through
    /// LiveCurrencyArt), its dot of colour standing in until the picture comes (the tokens' CurrencyExalted / Chaos / Divine; alchemy muted); the
    /// equivalent shows the Exalted Orb's picture (05c), its exalted ring standing in | IMPLIES: with the game not found (no picture) the dots stay, as
    /// before; the menu's template draws the picture in its 12 px circle (MainWindow.xaml's LiveCurrencyTemplate - 05c's orbs are larger, a XAML change).
    /// </summary>
    List<LiveCurrency> LiveCurrencies()
    {
        LiveCurrency Make(string? id, string name, string shortName, string note, string brush, bool ring)
        {
            var (dot, rim) = LiveCurrencyArt(id ?? "equivalent", LiveCurrencyArtName(id ?? "exalted"), ring ? Brushes.Transparent : LiveBrush(brush), ring ? LiveBrush(brush) : null);
            return new LiveCurrency(id, name, shortName, note, dot, rim);
        }
        return
        [
            Make("exalted", "Exalted Orb", "Exalted", "", "CurrencyExalted", false),
            Make("chaos", "Chaos Orb", "Chaos", "", "CurrencyChaos", false),
            Make("divine", "Divine Orb", "Divine", "", "CurrencyDivine", false),
            Make("alch", "Orb of Alchemy", "Alchemy", "early league", "OnSurfaceMuted", false),
            Make(null, "Exalted Orb equivalent", "Ex equiv.", "any of these, counted in exalts", "CurrencyExalted", true),
        ];
    }

    /// <summary>
    /// The game's name of a trade site currency id, for its picture ("exalted" -> "Exalted Orb"); GameArtNames has no such map (it names skills and
    /// uniques), so the site's ids of the price filter are named here, the others as LiveOtherCurrencyName names them.
    /// </summary>
    static string LiveCurrencyArtName(string id) => id switch
    {
        "exalted" => "Exalted Orb",
        "divine" => "Divine Orb",
        "chaos" => "Chaos Orb",
        "alch" => "Orb of Alchemy",
        _ => LiveOtherCurrencyName(id),
    };

    /// <summary>Each currency's picture as a brush, made once and shared by every price row, menu and button (see LiveCurrencyArt).</summary>
    readonly Dictionary<string, (Brush Dot, Brush? Ring)> _liveCurrencyArt = [];

    /// <summary>
    /// A currency's dot for the price menu's template (its Ellipse's Fill and Stroke): a brush that draws the stand-in dot (or nothing, for the
    /// equivalent's ring) and is changed in place, on the window's thread, to the game's picture of the currency when it comes (GameArtImages; nothing is
    /// fetched); the ring brush turns clear then. Asked once per currency, when a price row first shows it.
    /// </summary>
    (Brush Dot, Brush? Ring) LiveCurrencyArt(string key, string artName, Brush standIn, Brush? ring)
    {
        if (_liveCurrencyArt.TryGetValue(key, out var made)) return made;
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(standIn, null, new EllipseGeometry(new Point(0.5, 0.5), 0.5, 0.5)));
        var dot = new DrawingBrush(drawing) { Stretch = Stretch.Uniform };
        var rim = ring is SolidColorBrush r ? new SolidColorBrush(r.Color) : null;
        void Show(ImageSource picture)
        {
            drawing.Children.Clear();
            drawing.Children.Add(new ImageDrawing(picture, new Rect(0, 0, 1, 1)));
            if (rim is not null) rim.Color = Colors.Transparent;
        }
        var path = GameArtPaths.ForName(artName);
        if (GameArtImages.Cached(path) is { } now) Show(now);
        else if (path is not null) _ = LiveArtLaterAsync(GameArtImages.GetAsync(path), () => true, Show);
        return _liveCurrencyArt[key] = (dot, rim);
    }

    /// <summary>
    /// A game picture swapped in when it comes: awaited from the window's thread (the work runs elsewhere, GameArtImages), shown only while it is still
    /// wanted (a find's card still in its place - the grid reuses its 25 places); the stand-in stays when the game has no picture.
    /// </summary>
    async Task LiveArtLaterAsync(Task<ImageSource?> load, Func<bool> stillWanted, Action<ImageSource> show)
    {
        try
        {
            await Task.Yield(); // after the card that asked is placed (PlacePing), so stillWanted sees it
            if (await load is { } picture && stillWanted()) show(picture);
        }
        catch (Exception ex)
        {
            Log.Warn("Item search: a game picture was not shown: " + ex.Message);
        }
    }

    /// <summary>A find's card is still in its search's grid (not replaced by a newer find in its place, not cleared, its search not removed).</summary>
    bool IsLiveFindShown(LiveHit hit) => _liveTabs.TryGetValue(hit.Run, out var t) && t.Shown.ContainsKey(hit);

    /// <summary>The site's other price options (set on the site), named as its filter list names them, for a search that has one.</summary>
    static string LiveOtherCurrencyName(string id) => id switch
    {
        "exalted_divine" => "Exalted or Divine Orbs",
        "aug" => "Orb of Augmentation",
        "transmute" => "Orb of Transmutation",
        "regal" => "Regal Orb",
        "vaal" => "Vaal Orb",
        "annul" => "Orb of Annulment",
        "mirror" => "Mirror of Kalandra",
        _ => id,
    };

    /// <summary>
    /// A price row: "Price", the min and max boxes (the theme's NumberBox: the lead's 12-06 note, a box under about 80 px keeps its number whole) and the
    /// currency menu (05c). The page's row is read at Go live; a search tab's row makes its search again when changed (ApplyLivePrice).
    /// </summary>
    LivePriceParts MakeLivePriceRow()
    {
        Grid Box(string hint, out TextBox box)
        {
            box = new TextBox { Style = LiveStyle("NumberBox"), MinWidth = 60, MinHeight = 0, Height = 32, FontSize = 13 };
            var placeholder = new TextBlock
            {
                Text = hint, FontSize = 13, Foreground = LiveBrush("OnSurfaceFaint"), IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var b = box;
            box.TextChanged += (_, _) => placeholder.Visibility = b.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            return new Grid { Children = { box, placeholder } };
        }
        var minHost = Box("min", out var min);
        var maxHost = Box("max", out var max);
        var currency = new ComboBox
        {
            MinHeight = 0, Height = 32, MinWidth = 112, ItemTemplate = (DataTemplate)LivePage.FindResource("LiveCurrencyTemplate"), ItemsSource = LiveCurrencies(),
            ToolTip = "The price's currency. Exalted Orb equivalent: a listing in any currency, its price counted in exalted orbs (the trade site's own way).",
        };
        currency.SelectedIndex = 4;
        var grid = new Grid();
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var label = LiveText("Price", 13, "OnSurfaceMuted");
        label.Margin = new Thickness(0, 0, 8, 0);
        var to = LiveText("to", 13, "OnSurfaceFaint");
        to.Margin = new Thickness(8, 0, 8, 0);
        UIElement[] parts = [label, minHost, to, maxHost, currency];
        for (var i = 0; i < parts.Length; i++)
        {
            Grid.SetColumn(parts[i], i);
            if (parts[i] is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(parts[i]);
        }
        currency.Margin = new Thickness(8, 0, 0, 0);
        var row = new Border
        {
            Background = LiveBrush("SurfaceRaised"), BorderBrush = LiveBrush("Outline"), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)LivePage.FindResource("RadiusFull"), Padding = new Thickness(16, 3, 3, 3), Child = grid,
        };
        return new LivePriceParts { Row = row, Min = min, Max = max, Currency = currency };
    }

    /// <summary>The row shows a search's price (an option of the site's that is not among the five is added to its menu).</summary>
    void FillLivePrice(LivePriceParts row, LivePrice price)
    {
        row.Filling = true;
        try
        {
            row.Min.Text = price.Min is { } lo ? LiveBoxN(lo) : "";
            row.Max.Text = price.Max is { } hi ? LiveBoxN(hi) : "";
            var items = LiveCurrencies();
            if (items.All(c => c.Id != price.Option) && price.Option is { } other)
                items.Add(new LiveCurrency(other, LiveOtherCurrencyName(other), LiveOtherCurrencyName(other), "set on the site",
                    LiveCurrencyArt("other:" + other, LiveCurrencyArtName(other), LiveBrush("OnSurface"), null).Dot, null));
            row.Currency.ItemsSource = items;
            row.Currency.SelectedItem = items.First(c => c.Id == price.Option);
        }
        finally { row.Filling = false; }
    }

    /// <summary>
    /// The price the row asks for; false, with why, when a box is not a number.
    /// CLAUDE-CHOICE(price-currency-alone): a currency other than the equivalent with no min and no max is still searched (listings in that currency
    /// only, the site's own way with its currency box; HYPOTHESIS that the site takes an option alone); the equivalent with no min and no max is no price
    /// filter at all | IMPLIES: what the row shows is what the search asks.
    /// </summary>
    static bool ReadLivePrice(LivePriceParts row, out LivePrice price, out string error)
    {
        static bool Num(string text, out double? value)
        {
            value = null;
            var t = text.Trim().Replace(',', '.');
            if (t.Length == 0) return true;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0) return false;
            value = v;
            return true;
        }
        price = new LivePrice(null, null, null);
        error = "";
        if (!Num(row.Min.Text, out var min) || !Num(row.Max.Text, out var max))
        {
            error = "The price's min and max are numbers (5, 0.5), or empty for no limit.";
            return false;
        }
        if (min is { } lo && max is { } hi && lo > hi)
        {
            error = "The price's min is more than its max.";
            return false;
        }
        price = new LivePrice(min, max, (row.Currency.SelectedItem as LiveCurrency)?.Id);
        return true;
    }

    /// <summary>
    /// The search made again on the trade site with other sellers and / or another price, as the Sellers choice is made (LiveSearchService.AddAsync): its
    /// id read back into its query, the query's status and trade_filters.price set, one search made for the new id. Throws FormatException for an id that
    /// cannot be read, TradeException or HttpRequestException when the search fails, OperationCanceledException when ct ends it (LiveRemakeWait).
    /// </summary>
    async Task<string> LiveRemakeAsync(string league, string searchId, string? sellers, LivePrice price, CancellationToken ct)
    {
        var query = MonitorService.DecodeQuery(searchId);
        if (sellers is not null) query["status"] = new JsonObject { ["option"] = sellers };
        if (query["filters"] is not JsonObject filters) query["filters"] = filters = new JsonObject();
        if (filters["trade_filters"] is not JsonObject trade) filters["trade_filters"] = trade = new JsonObject();
        if (trade["filters"] is not JsonObject tradeFilters) trade["filters"] = tradeFilters = new JsonObject();
        if (price is { Min: null, Max: null, Option: null }) tradeFilters.Remove("price");
        else
        {
            var p = new JsonObject();
            if (price.Min is { } lo) p["min"] = lo;
            if (price.Max is { } hi) p["max"] = hi;
            if (price.Option is { } option) p["option"] = option;
            tradeFilters["price"] = p;
            // CLAUDE-CHOICE(price-turns-trade-group-on): a price set here switches the site's trade filters group on if the search had it off | IMPLIES: his
            // other trade filters in that group (switched off with it) are searched again too.
            trade.Remove("disabled");
        }
        // As the price monitor and the Sellers choice send a decoded query (VERIFIED 12-06 by the lead): {"query": ..., "sort": {"price": "asc"}}.
        var body = new JsonObject { ["query"] = query, ["sort"] = new JsonObject { ["price"] = "asc" } };
        var result = await _e.Trade.SearchAsync(league, body, ct);
        if (string.IsNullOrEmpty(result.Id)) throw new TradeException("the trade site gave no search id for it");
        Log.Info($"Live search: made again with price {price} and sellers {sellers ?? "as it has them"}, search {searchId} -> {result.Id}");
        return result.Id;
    }

    /// <summary>
    /// How long Go live, Paste link, the price check's Go live and a tab's new price wait for their trade search (the review U1's finding 8: at a search
    /// limit the guard's wait held them, and every other Go live, for as long as it waited).
    /// CLAUDE-CHOICE(remake-timeout): 20 s, then the search is given up with a note to try again in a minute; nothing else cancels it | IMPLIES: near the
    /// trade site's search limit a new price or a Go live with other sellers or price fails after 20 s instead of waiting for room; a search the guard had
    /// already sent may still count on the site.
    /// </summary>
    static readonly TimeSpan LiveRemakeWait = TimeSpan.FromSeconds(20);

    const string LiveRemakeTimedOut = "its trade search did not finish within 20 s (near the site's search limit the app waits for room, so it is never locked out) - try again in a minute";

    /// <summary>
    /// A price typed in a search tab's box and not applied yet says how it is applied (nothing is sent until Enter).
    /// CLAUDE-CHOICE(price-typed-note): the note under the row says "Press Enter to search with this price (Escape puts back ...)" while the boxes differ from
    /// the search's own price | IMPLIES: a typed price left unapplied stays in its box with that note until Enter, Escape or a currency pick.
    /// </summary>
    void ShowLivePriceTyped(LiveTab t)
    {
        if (t.Price.Filling || _liveAdding) return;
        var own = LiveSummaryOf(t.Run.Spec.SearchId).Price;
        if (!ReadLivePrice(t.Price, out var typed, out _)) return; // the error shows at Enter
        t.PriceNote.Text = SameLivePrice(typed, own) ? "" : $"Press Enter to search with this price (Escape puts back {LiveSummaryOf(t.Run.Spec.SearchId).PriceText}).";
    }

    /// <summary>
    /// A search tab's price row changed: the search is made again with that price and keeps running on the new id (its tab, finds and name kept; an auto
    /// name follows its search). Dillon 12-06: "it should at the very least have like minimum, maximum prices ... You also have to set like which currency".
    /// Applied on Enter in a box or a currency pick only, and only when it differs from the search's own price (each change is one trade search); a box
    /// losing the keyboard applies nothing (the review U1's finding 2, which set the rule: "Apply only on Enter or a currency pick").
    /// </summary>
    async Task ApplyLivePriceAsync(LiveTab t)
    {
        if (t.Price.Filling || _live is not { } live) return;
        if (!ReadLivePrice(t.Price, out var price, out var error))
        {
            t.PriceNote.Text = error;
            return;
        }
        var run = t.Run;
        if (SameLivePrice(price, LiveSummaryOf(run.Spec.SearchId).Price))
        {
            t.PriceNote.Text = "";
            return;
        }
        if (_liveAdding)
        {
            t.PriceNote.Text = "Still making the last search - change the price again in a moment.";
            return;
        }
        _liveAdding = true;
        try
        {
            t.PriceNote.Text = "Making the search again with this price (one trade search) ...";
            var wasAuto = LiveIsAuto(run);
            using var wait = new CancellationTokenSource(LiveRemakeWait);
            var id = await LiveRemakeAsync(run.Spec.League, run.Spec.SearchId, null, price, wait.Token);
            if (!live.Runs.Contains(run)) return;
            if (live.Runs.FirstOrDefault(r => r != run && r.Spec.SearchId == id && r.Spec.League == run.Spec.League) is { } other)
            {
                t.PriceNote.Text = $"That price makes the same search as \"{other.Spec.Name}\", so this one was not changed.";
                FillLivePrice(t.Price, LiveSummaryOf(run.Spec.SearchId).Price);
                return;
            }
            var running = run.Running;
            if (running) live.Stop(run);
            run.Spec.SearchId = id;
            if (wasAuto && LiveSummaryOf(id) is { Readable: true, Auto.Length: > 0 } now) run.Spec.Name = now.Auto;
            SaveLiveSpecs();
            if (running) live.Start(run);
            t.SearchingNamed = false;
            t.PriceNote.Text = $"Now searching {LiveSummaryOf(id).PriceText} (the search was made again on the site).";
            ShowLiveList();
        }
        catch (FormatException ex)
        {
            t.PriceNote.Text = "The price cannot be set on this search: " + ex.Message;
            FillLivePrice(t.Price, LiveSummaryOf(run.Spec.SearchId).Price);
        }
        catch (OperationCanceledException)
        {
            t.PriceNote.Text = "The price was not changed: " + LiveRemakeTimedOut + " (press Enter again).";
            Log.Warn($"Live search {run.Spec.Name}: a new price was not searched within {LiveRemakeWait.TotalSeconds:0} s (the search limit).");
        }
        catch (Exception ex)
        {
            t.PriceNote.Text = "The search with this price failed: " + ex.Message;
            Log.Error("live search", "making a search again with a new price failed", ex, new { search = run.Spec.Name, price = price.ToString() });
        }
        finally { _liveAdding = false; }
    }

    // ===================================================================================================================================================
    // The Item searches list (05, 05b)
    // ===================================================================================================================================================

    /// <summary>The saved searches' list on the Item search page, and the tabs after the bar kept to the same searches.</summary>
    void ShowLiveList()
    {
        if (_live is null) return;
        LiveSyncAutoNames();
        SyncKeptRows();
        SyncLiveRows();
        var rows = _liveRows;
        // CLAUDE-CHOICE(list-caption-right-click): the caption says "right click one to show it" where the mock-up says "click one to show it" - a left click
        // still only selects (his 06:50: "it's not just like every time you click it, because you may want to do something with it, like start, stop,
        // and remove it. Maybe it's like if you right click it") | IMPLIES: the caption's words differ from the approved picture's.
        // CLAUDE-CHOICE(list-caption-both-kinds): since round 17 (T61) the list holds the live searches only (the kept ones are in the Search history at
        // the pane's top), so the caption names one kind: a right click shows one, a double click its tab | IMPLIES: the caption no longer speaks of kept
        // searches; the tooltip says where they are.
        // Round 109: the list's head is a bar (MainWindow.ItemSearchFolds.cs); the caption's two clicks stand at its right while it is open.
        LiveListLabel.Text = rows.Count > 0 ? $"Item searches  ·  {rows.Count}" : "Item searches";
        LiveListBar.ToolTip = "The live searches. A click on this bar opens or folds the list. Right click one to show it on the right; double click one for its tab. The searches you made and kept are in Search history at the top.";
        if (!_liveFoldsShown) ShowLiveFolds();
        SyncLiveTabs();
        DropRemovedRunBrowsers();
        ShowSignIn();
        ShowBrowserPlace();
        RefreshSaveButtons(); // the price check's Save buttons follow the list (F7: a Clear, an ✕, a search made live or removed)
    }

    /// <summary>
    /// The list's rows kept to the searches, in their order, each brought up to date in place (the review U1's finding 4: the list's ItemsSource was
    /// replaced at every status change - each 10 s sign-in retry too - so a click on a card's Start / Stop / Remove / "Show its tab" / "+ n more" could land
    /// on a card being thrown away). A row is made for a new search and taken out for a removed one; the others keep their card, its buttons and the
    /// selection.
    /// </summary>
    void SyncLiveRows()
    {
        if (_live is not { } live) return;
        if (!ReferenceEquals(LiveList.ItemsSource, LiveListItems())) LiveList.ItemsSource = LiveListItems();
        for (var i = _liveRows.Count - 1; i >= 0; i--)
            if (!live.Runs.Contains(_liveRows[i].Run)) _liveRows.RemoveAt(i);
        for (var i = 0; i < live.Runs.Count; i++)
        {
            var run = live.Runs[i];
            var fresh = LiveRowOf(run);
            var at = -1;
            for (var k = i; k < _liveRows.Count; k++)
                if (_liveRows[k].Run == run) { at = k; break; }
            if (at < 0) _liveRows.Insert(i, fresh);
            else
            {
                if (at != i) _liveRows.Move(at, i);
                _liveRows[i].Update(fresh);
            }
        }
        while (_liveRows.Count > live.Runs.Count) _liveRows.RemoveAt(_liveRows.Count - 1);
        if (_liveEmptyNote is { } empty)
        {
            // A mistake in live-searches.json (LiveSearchService.LoadError, the price tool session's round 4 item): the list was skipped and is never
            // written over, so the note says so in the worse colour.
            // CLAUDE-CHOICE(live-file-mistake-note-stays): with the mistake the note stays above the list after a search is made too, as a search made now is
            // not kept | IMPLIES: until he corrects the file and restarts, the warning never leaves the page.
            if (_live?.LoadError is { } mistake)
            {
                empty.Text = $"live-searches.json has a mistake: {mistake} - correct it and restart; until then nothing new is kept.";
                empty.Foreground = LiveBrush("VerdictWorse");
                empty.Visibility = Visibility.Visible;
            }
            else empty.Visibility = _liveRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// A search's card (05): the dot and name (a pencil after a name of his, "auto name" after an auto one), its status, what it searches, its stat lines
    /// (the narrow list: the first and "+ n more"; the expanded list: all of them and its sellers), its price and what it found.
    /// Dillon 12-06: "if it could say here like what you're actually searching, that'd be really helpful"; the narrow list's cards "one search line and
    /// '+ n more'".
    /// </summary>
    LiveRunRow LiveRowOf(LiveRun run)
    {
        var s = LiveSummaryOf(run.Spec.SearchId);
        var auto = LiveIsAuto(run);
        var (chip, kind) = LiveChipOf(run.Status);
        var unfolded = _liveExpanded || _liveUnfolded.Contains(run);
        var found = run.Found == 0 ? "nothing found yet" : $"found {run.Found}, last at {run.LastFound:HH:mm:ss}";
        var sellers = $"sellers: {run.Sellers}  ·  auto travel {(run.Spec.AutoTravel ? "on" : "off")}";
        return new LiveRunRow
        {
            Run = run,
            Name = run.Spec.Name,
            Mark = auto ? "" : "  ✎",
            AutoVisibility = auto ? Visibility.Visible : Visibility.Collapsed,
            DotBrush = LiveBrush(run.Status == "live" ? "Live" : "OnSurfaceFaint"),
            DotGlow = run.Status == "live" ? 1 : 0,
            Chip = chip,
            ChipFill = LiveBrush(kind == 1 ? "LiveChipFill" : "Glass"),
            ChipRim = LiveBrush(kind == 1 ? "LiveChipRim" : kind == 3 ? "VerdictWorse" : "Outline"),
            ChipText = LiveBrush(kind switch { 1 => "Live", 3 => "VerdictWorse", 2 => "OnSurface", _ => "OnSurfaceMuted" }),
            StatusTip = $"{run.Status}\n{sellers}\n{run.Spec.League}",
            What = s.What,
            Stats = s.Stats.Count == 0 ? "" : unfolded ? string.Join("  ·  ", s.Stats) : s.Stats[0],
            // CLAUDE-CHOICE(live-card-lines): the Item searches list's cards draw their stat lines as the history's cards do (T88, one row each, the value
            // in its own colour); folded, the first row and "+ n more" as before | IMPLIES: a live card unfolded is as tall as its lines.
            StatRows = s.Rows.Count == 0 ? LiveStatRows.Empty : new LiveStatRows(unfolded ? s.Rows : [s.Rows[0]]),
            StatsVisibility = s.Stats.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
            More = unfolded ? "show less ▴" : $"+ {s.Stats.Count - 1} more ▾",
            MoreVisibility = !_liveExpanded && s.Stats.Count > 1 ? Visibility.Visible : Visibility.Collapsed,
            PriceInfo = $"{s.PriceText}  ·  {found}",
            SellersLine = sellers,
            SellersVisibility = _liveExpanded ? Visibility.Visible : Visibility.Collapsed,
            CanStart = !run.Running,
            CanStop = run.Running,
        };
    }

    /// <summary>
    /// A status in a word for its chip: 0 stopped, 1 live, 2 on its way (connecting, waiting for the sign-in), 3 refused or dropped; the whole status is
    /// in the chip's tooltip.
    /// </summary>
    static (string Text, int Kind) LiveChipOf(string status) => status switch
    {
        "live" => ("live", 1),
        "stopped" => ("stopped", 0),
        _ when status.StartsWith("waiting for you to sign in", StringComparison.Ordinal) => ("sign in", 2),
        _ when status.Contains("refused", StringComparison.Ordinal) => ("refused", 3),
        _ when status.StartsWith("dropped", StringComparison.Ordinal) => ("dropped", 3),
        _ when status.StartsWith("connect", StringComparison.Ordinal) => ("connecting", 2),
        _ => (status, 2),
    };

    /// <summary>A card's "+ n more" / "show less".</summary>
    void LiveMore_Click(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not LiveRunRow row) return;
        if (!_liveUnfolded.Remove(row.Run)) _liveUnfolded.Add(row.Run);
        ShowLiveList();
        args.Handled = true;
    }

    /// <summary>
    /// The list's expand button: the list takes the whole page, three across, and back (Dillon 12-06: "we might need an expand for the left bar as well,
    /// because you might have a lot of searches").
    /// CLAUDE-CHOICE(list-expand-no-animation): it switches at once, without Crafting bases' 320 ms grow | IMPLIES: the animation can follow when the
    /// crafting bases' one is shared.
    /// SUPERSEDED 12-21 by his T166 pick A ("lets just do 1 roound"; its list: "the switching between things needs the animation" from D-85):
    /// CLAUDE-CHOICE(list-expand-switch): the list card slides in as a view switch does (Motion.Switched: 10 px, 180 ms) - from the right when it
    /// expands, from the left when it goes back - while the browser card, which Windows draws and which cannot move, shows or goes at once | IMPLIES:
    /// the expand and its way back move like the other switches; Performance mode: at once, as before.
    /// </summary>
    void LiveExpand_Click(object sender, RoutedEventArgs args)
    {
        if (!_liveExpanded && _tradeFull) SetTradeFull(false); // the trade site's expand hides this pane: the page comes back first (MainWindow.FullScreen.cs)
        _liveExpanded = !_liveExpanded;
        LiveSetup.Visibility = _liveExpanded ? Visibility.Collapsed : Visibility.Visible;
        LiveBrowserCard.Visibility = _liveExpanded ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumnSpan(LiveListCard, _liveExpanded ? 2 : 1);
        LiveList.Tag = 1; // T84: the full-page view gives the big area to the Search history; the live searches' list is a 480 px strip, one across (expanded-history-wide)
        // The fresh check's F4: in the full-page view the history stands beside the list, the page's height (list-pinned-under-pane), not a 420 px box.
        LivePane.SideBySide = _liveExpanded;
        LiveHistoryList.MaxHeight = _liveExpanded ? double.PositiveInfinity : 420;
        ShowLiveFolds(); // round 109: the full-page view shows both open
        LiveExpandButton.Content = _liveExpanded ? "" : "";
        LiveExpandButton.ToolTip = _liveExpanded ? "Back to the page (the list and the browser)" : "Expand the history and the list to the whole page";
        ShowLiveList();
        Theme.Motion.Switched(LiveListCard, "item search expand", _liveExpanded, _liveExpanded ? 1 : 0); // list-expand-switch
    }

    /// <summary>One tab per live search, after the bar: made for a new search, taken away with a removed one, each brought up to date.</summary>
    void SyncLiveTabs()
    {
        if (_live is not { } live) return;
        foreach (var gone in _liveTabs.Keys.Where(r => !live.Runs.Contains(r)).ToList())
        {
            var tab = _liveTabs[gone].Tab;
            if (Pages.SelectedItem == tab) Pages.SelectedItem = LivePage;
            Pages.Items.Remove(tab);
            _liveTabs.Remove(gone);
            _liveUnfolded.Remove(gone);
        }
        foreach (var run in live.Runs)
        {
            if (!_liveTabs.TryGetValue(run, out var t))
            {
                t = MakeLiveTab(run);
                _liveTabs[run] = t;
                Pages.Items.Add(t.Tab);
            }
            UpdateLiveTab(t);
        }
        LiveTabsBar.Visibility = _liveTabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ===================================================================================================================================================
    // Shared pieces
    // ===================================================================================================================================================

    /// <summary>A brush (or other resource) by its key: the Item search page's own, then the app's tokens.</summary>
    Brush LiveBrush(string key) => (Brush)LivePage.FindResource(key);

    Style LiveStyle(string key) => (Style)LivePage.FindResource(key);

    TextBlock LiveText(string text, double size, string brush, bool bold = false, bool wrap = false) => new()
    {
        Text = text, FontSize = size, Foreground = LiveBrush(brush), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A status dot with its glow behind it (the glow shows while live).</summary>
    (Grid Host, Shapes.Ellipse Dot, Shapes.Ellipse Glow) LiveDot(double size)
    {
        var glow = new Shapes.Ellipse { Width = size + 6, Height = size + 6, Effect = new BlurEffect { Radius = 6 }, Opacity = 0 };
        var dot = new Shapes.Ellipse { Width = size, Height = size };
        return (new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { glow, dot } }, dot, glow);
    }

    Button LiveSmallButton(string text, string? tip = null) => new()
    {
        Content = text, MinHeight = 0, Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0), FontSize = 11, ToolTip = tip,
    };

    /// <summary>The corrupted / fractured / crafted marks (the stash page's glyphs: Windows' icon font).</summary>
    static readonly (string Glyph, string Brush, string Word)[] LiveMarks =
    [
        ("", "VerdictWorse", "Corrupted"), ("", "VerdictEven", "Fractured"), ("", "Mod", "Crafted"),
    ];

    UIElement LiveMarkChip(int mark, bool chip)
    {
        var (glyph, brush, word) = LiveMarks[mark];
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)LivePage.FindResource("IconFont"), FontSize = 10, Foreground = LiveBrush(brush), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        row.Children.Add(LiveText(word, chip ? 10.5 : 11, chip ? brush : "OnSurfaceMuted"));
        if (!chip) return new Border { Child = row, Margin = new Thickness(0, 0, 14, 0) };
        return new Border { Style = LiveStyle("Chip"), Padding = new Thickness(7, 1, 8, 1), Margin = new Thickness(0, 3, 4, 0), Child = row };
    }

    // ===================================================================================================================================================
    // A search's own tab (06)
    // ===================================================================================================================================================

    LiveTab MakeLiveTab(LiveRun run)
    {
        // The column: what the search is, its finds' count and Clear, the marks' key, Start / Stop, Auto travel, the price, what it searches, Open / Remove.
        var (dotHost, dot, glow) = LiveDot(12);
        var title = new TextBlock { Style = LiveStyle("Headline"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var chipText = LiveText("", 11, "OnSurfaceMuted");
        var chip = new Border { CornerRadius = new CornerRadius(999), BorderThickness = new Thickness(1), Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Center, Child = chipText, Margin = new Thickness(8, 0, 0, 0) };
        var head = new DockPanel();
        DockPanel.SetDock(chip, Dock.Right);
        head.Children.Add(chip);
        dotHost.Margin = new Thickness(0, 2, 0, 0);
        head.Children.Add(new DockPanel { Children = { dotHost, title } });
        var sub = LiveText("", 13, "OnSurfaceMuted", wrap: true);
        sub.Margin = new Thickness(0, 4, 0, 0);
        var info = LiveText("", 11, "OnSurfaceFaint");
        info.Margin = new Thickness(0, 2, 0, 0);

        // His finds' count and Clear moved to this column (ITEM SEARCH notes 12-06: "the finds' count, key and Clear moved to the left column").
        var fill = LiveText("", 13, "OnSurfaceMuted");
        fill.Margin = new Thickness(10, 0, 0, 0);
        var clear = LiveSmallButton("Clear", "Empty every place of this search's finds (nothing changes on the trade site).");
        clear.Click += (_, _) => ClearPings(run);
        var findsRow = new DockPanel();
        DockPanel.SetDock(clear, Dock.Right);
        findsRow.Children.Add(clear);
        findsRow.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { LiveText("Finds", 15, "OnSurface", bold: true), fill } });
        var finds = new Border
        {
            Background = LiveBrush("SurfaceRaisedSoft"), BorderBrush = LiveBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 5, 5, 5), Margin = new Thickness(0, 16, 0, 0), Child = findsRow,
        };
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 12, 0, 0) };
        for (var m = 0; m < LiveMarks.Length; m++) legend.Children.Add(LiveMarkChip(m, chip: false));

        var start = new Button { Content = "Start", Height = 40, Margin = new Thickness(0, 0, 4, 0) };
        var stop = new Button { Content = "Stop", Height = 40, Margin = new Thickness(4, 0, 0, 0) };
        start.Click += (_, _) => _live?.Start(run);
        stop.Click += (_, _) => _live?.Stop(run);
        var startStop = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 0), Children = { start, stop } };

        // T5 = (a), Dillon 12-06 01:40: "With your pick around T5." - the search's Auto travel switch; off by default since his 12-06 03:26:
        // "Auto travel should be unchecked by default." (LiveSearchSpec.AutoTravel). Drawn as the design's switch (06).
        var auto = new CheckBox { Style = LiveStyle("LiveSwitch"), IsChecked = run.Spec.AutoTravel, VerticalAlignment = VerticalAlignment.Center };
        auto.Click += (_, _) => _live?.SetAutoTravel(run, auto.IsChecked == true);
        var autoHead = new DockPanel();
        DockPanel.SetDock(auto, Dock.Right);
        autoHead.Children.Add(auto);
        autoHead.Children.Add(LiveText("Auto travel", 15, "OnSurface", bold: true));
        var autoNote = LiveText("", 11, "OnSurfaceMuted", wrap: true);
        ShowAutoNote(autoNote, run);
        autoNote.Margin = new Thickness(0, 8, 0, 0);
        var autoBox = new Border
        {
            Background = LiveBrush("SurfaceRaisedSoft"), BorderBrush = LiveBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16), Margin = new Thickness(0, 12, 0, 0), Child = new StackPanel { Children = { autoHead, autoNote } },
        };

        // The price, changed here without going back to the site (06).
        var price = MakeLivePriceRow();
        price.Row.Margin = new Thickness(0, 12, 0, 0);
        var priceNote = LiveText("", 11, "OnSurfaceMuted", wrap: true);
        priceNote.Margin = new Thickness(4, 4, 0, 0);

        // Dillon 12-06 05:09: "when you're looking at live search, it'd be great if on this left panel, maybe it showed you exactly what you're searching
        // for. It just showed the stats of what you're searching for with all the things that you've checked, sort of thing. That way you can see."
        var searchingHead = new DockPanel { Margin = new Thickness(4, 16, 4, 4) };
        var setOnSite = LiveText("set on the site", 11, "OnSurfaceFaint");
        DockPanel.SetDock(setOnSite, Dock.Right);
        searchingHead.Children.Add(setOnSite);
        searchingHead.Children.Add(LiveText("SEARCHING FOR", 11, "OnSurfaceMuted", bold: true));
        var searching = new StackPanel { Background = Brushes.Transparent };
        // The whole text in one tooltip over the table; it opens at once and stays while read (as the stash's hover boxes).
        ToolTipService.SetInitialShowDelay(searching, 0);
        ToolTipService.SetShowDuration(searching, 60_000);
        var searchingTable = new Border
        {
            Background = LiveBrush("SurfaceRaisedSoft"), BorderBrush = LiveBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Child = searching,
        };

        var open = new Button { Content = "Open in the browser", Height = 36, Margin = new Thickness(0, 0, 4, 0), ToolTip = "Show this search on the Item search page's browser (to see or change its filters)." };
        open.Click += (_, _) => OpenSearchInBrowser(run.Spec.League, run.Spec.SearchId);
        var remove = new Button { Content = "Remove", Height = 36, Margin = new Thickness(4, 0, 0, 0), Foreground = LiveBrush("VerdictWorse"), ToolTip = "Stop this search and take it away (its tab too)." };
        remove.Click += (_, _) => RemoveLive(run);
        var bottom = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 0), Children = { open, remove } };

        var column = new StackPanel();
        foreach (var child in new UIElement[] { head, sub, info, finds, legend, startStop, autoBox, price.Row, priceNote, searchingHead, searchingTable })
            column.Children.Add(child);
        var leftDock = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        leftDock.Children.Add(bottom);
        leftDock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = column });
        var left = new Border { Style = LiveStyle("GlassCard"), Child = leftDock };

        // The finds: 25 fixed places, 3 across, two rows in view.
        var slots = new Border[PingSlots];
        var places = new UniformGrid { Columns = PingColumns, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, -FindGap, 0) };
        for (var i = 0; i < PingSlots; i++)
        {
            slots[i] = new Border { Margin = new Thickness(0, 0, FindGap, FindGap), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14) };
            places.Children.Add(slots[i]);
        }
        // T41: under the places, the older finds (drawn only after Load more) and the Load more button (live-finds-ceiling).
        var olderHead = LiveText("", 11, "OnSurfaceMuted", bold: true);
        olderHead.Margin = new Thickness(4, 6, 0, 8);
        olderHead.Visibility = Visibility.Collapsed;
        var olderGrid = new UniformGrid { Columns = PingColumns, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, -FindGap, 0) };
        var more = new Button { Style = LiveStyle("LiveLoadMore"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 12) };
        var newer = new Button { Style = LiveStyle("LiveLoadMore"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
        var findsView = new StackPanel { Children = { places, olderHead, newer, olderGrid, more } };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = findsView };
        var right = new Border { Style = LiveStyle("GlassCard"), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(24, 0, 0, 0), Child = scroll };

        // CLAUDE-CHOICE(live-tab-columns): the column 3 shares and at least 380 wide, the finds 9 shares (the design's 3 + 9 of 12 columns).
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 380 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        var tab = new TabItem { Content = grid };

        // Dillon 12-06 06:50: "The different tabs up here need ways to like have you X out of them and just remove it from the list on the actual live
        // monitor as well, like the live search tab." CLAUDE'S READING (not his words): the ✕ removes the live search itself - stopped, off the page's
        // list and its tab closed, as Remove does - not only the tab.
        // The header: the search's dot, its name, its count of finds and the ✕ (06); the label keeps the tab's colours (muted, light on hover and chosen)
        // through its Foreground.
        var headerText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        headerText.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TabItem.Foreground)) { Source = tab });
        var headerDot = new Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var headerCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        // CLAUDE-CHOICE(live-tab-x-on-chosen): the ✕ shows on the chosen tab only, as 06 draws it; no question before it removes | IMPLIES: a search's ✕
        // takes a click on its tab first.
        var close = new Button
        {
            Content = "✕", FontSize = 10, MinHeight = 0, Padding = new Thickness(4, 0, 4, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = LiveBrush("OnSurfaceMuted"), Focusable = false,
            ToolTip = "Remove this search: stop it, take it off the Item search page's list and close this tab (as Remove there).",
        };
        close.SetBinding(VisibilityProperty, new Binding(nameof(TabItem.IsSelected)) { Source = tab, Converter = new BooleanToVisibilityConverter() });
        close.Click += (_, _) => RemoveLive(run);
        tab.HeaderTemplate = null;
        tab.Header = new StackPanel { Orientation = Orientation.Horizontal, Children = { headerDot, headerText, headerCount, close } };

        var t = new LiveTab
        {
            Run = run, Tab = tab, Header = headerText, HeaderDot = headerDot, HeaderCount = headerCount, Title = title, Dot = dot, Glow = glow, Chip = chip,
            ChipText = chipText, Sub = sub, Info = info, Fill = fill, Start = start, Stop = stop, Auto = auto, AutoNote = autoNote, Price = price, PriceNote = priceNote,
            Slots = slots, Scroll = scroll, Searching = searching, OlderGrid = olderGrid, OlderHead = olderHead, Newer = newer, More = more,
        };
        more.Click += (_, _) => LoadOlderFinds(t);
        newer.Click += (_, _) => ShowNewerOlderFinds(t);
        FillLivePrice(price, LiveSummaryOf(run.Spec.SearchId).Price);
        // A price is applied on Enter in a box or a currency pick only - never when a box loses the keyboard (the review U1's finding 2: a find switching
        // tabs, Alt-tab to the game, or Remove / ✕ sent a half-typed "1" on the way to "15" as a trade search). Escape puts the search's own price back.
        foreach (var box in new[] { price.Min, price.Max })
        {
            box.KeyDown += (_, a) =>
            {
                if (a.Key == Key.Enter)
                {
                    _ = ApplyLivePriceAsync(t);
                    a.Handled = true;
                }
                else if (a.Key == Key.Escape)
                {
                    FillLivePrice(t.Price, LiveSummaryOf(t.Run.Spec.SearchId).Price);
                    t.PriceNote.Text = "";
                    a.Handled = true;
                }
            };
            box.TextChanged += (_, _) => ShowLivePriceTyped(t);
        }
        price.Currency.SelectionChanged += (_, _) => _ = ApplyLivePriceAsync(t);
        scroll.SizeChanged += (_, a) => SizeLiveRows(t, a.NewSize.Height);
        scroll.ScrollChanged += (_, _) => t.FirstRow = (int)Math.Round(scroll.VerticalOffset / (t.RowHeight + FindGap));
        for (var i = 0; i < PingSlots; i++) ShowSlotEmpty(t, i);
        SizeLiveRows(t, 0);
        return t;
    }

    /// <summary>Two rows of finds fill the view (six whole finds, his "6 whole items at a time"); the row at the top stays at the top.</summary>
    void SizeLiveRows(LiveTab t, double viewHeight)
    {
        var first = t.FirstRow;
        t.RowHeight = Math.Max(FindRowLeast, (viewHeight - 10 - FindGap) / 2);
        foreach (var slot in t.Slots) slot.Height = t.RowHeight;
        foreach (var older in t.OlderGrid.Children.OfType<Border>()) older.Height = t.RowHeight; // the older finds (T41) as tall as the places
        t.Scroll.ScrollToVerticalOffset(first * (t.RowHeight + FindGap));
    }

    /// <summary>
    /// UL1, Dillon 12-06: "I'd love for it to like scroll down when a 7th one appears ... so that way like what the second row is becomes the first row" -
    /// a new find's row is brought into view as the lower of the two rows (the view moves down one row at the seventh, the tenth ...); a find placed above
    /// the view (the oldest's place, once all 25 are full) is brought in as the upper row.
    /// </summary>
    void ShowLiveRow(LiveTab t, int row)
    {
        if (row >= t.FirstRow && row <= t.FirstRow + 1) return;
        // T41 (N1): while his view is below the places (reading the older finds), a new find never scrolls him - the places' last two rows are as far as
        // the places alone ever scroll.
        if (t.Scroll.VerticalOffset > (Math.Ceiling(PingSlots / (double)PingColumns) - 2) * (t.RowHeight + FindGap) + 4) return;
        var target = row < t.FirstRow ? row : row - 1;
        t.FirstRow = target;
        var offset = target * (t.RowHeight + FindGap);
        t.Scroll.Dispatcher.BeginInvoke(() => t.Scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The "Searching for" table (06): what the search asks, read from its id (SearchText) - its item, each filter in a row ("Item category  Helmet"), each
    /// stat group with its lines. Drawn again at each update until the site's filter and stat lists were there to name its lines.
    /// CLAUDE-CHOICE(searching-no-group-titles): the filter groups' titles (Type Filters, Equipment Filters ...) are left out as 06 draws it; the stat
    /// groups' titles ("Stats: all of these") stay | IMPLIES: a filter's group shows only in the tooltip's text.
    /// CLAUDE-CHOICE(searching-no-sellers-line): the table leaves out its sellers line, as the column's line under the name says it; the tooltip keeps it.
    /// </summary>
    void ShowSearching(LiveTab t)
    {
        if (t.SearchingNamed) return;
        var (lines, named) = SearchText.Describe(t.Run.Spec.SearchId);
        t.SearchingNamed = named;
        t.SearchingText = SearchText.AsText(lines);
        t.Searching.Children.Clear();
        var shown = lines.Where(l => l.Part != "sellers" && !(l.Heading && l.Part == "filter")).ToList();
        if (shown.Count == 0) shown.Add(new SearchLine("Any item (the search sets no filters)", "item"));
        StackPanel? stats = null;
        void Row(UIElement child)
        {
            t.Searching.Children.Add(new Border
            {
                BorderBrush = LiveBrush("Outline"), BorderThickness = new Thickness(0, t.Searching.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(12, 6, 12, 6), Child = child,
            });
        }
        foreach (var l in shown)
        {
            if (l.Heading && l.Part == "stats")
            {
                stats = new StackPanel { Opacity = l.Off ? 0.5 : 1 };
                stats.Children.Add(LiveText(l.Text, 12.5, "OnSurfaceMuted", wrap: true));
                Row(stats);
                continue;
            }
            if (l.Part == "stats" && stats is not null)
            {
                // "#% increased Energy Shield  35.1 or more": the stat in its colour, its number in the text colour.
                var line = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Opacity = l.Off ? 0.5 : 1 };
                var gap = l.Text.IndexOf("  ", StringComparison.Ordinal);
                line.Inlines.Add(new System.Windows.Documents.Run(gap > 0 ? l.Text[..gap] : l.Text) { Foreground = LiveBrush("Mod") });
                if (gap > 0) line.Inlines.Add(new System.Windows.Documents.Run(" " + l.Text[(gap + 2)..]) { Foreground = LiveBrush("OnSurface") });
                stats.Children.Add(line);
                continue;
            }
            stats = null;
            var colon = l.Text.IndexOf(": ", StringComparison.Ordinal);
            var row = new DockPanel { Opacity = l.Off ? 0.5 : 1 };
            if (colon > 0)
            {
                var value = LiveText(l.Text[(colon + 2)..], 12.5, "OnSurface", wrap: true);
                value.TextAlignment = TextAlignment.Right;
                value.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(value, Dock.Right);
                row.Children.Add(value);
                row.Children.Add(LiveText(l.Text[..colon], 12.5, "OnSurfaceMuted"));
            }
            else row.Children.Add(LiveText(l.Text, 12.5, "OnSurface", wrap: true));
            Row(row);
        }
        t.Searching.ToolTip = t.SearchingText;
    }

    /// <summary>
    /// The Auto travel switch's note; while Settings' "Auto travel also whispers" is on it says so in a few words (D-93: the setting itself is in
    /// Settings, "not next to it").
    /// </summary>
    string AutoTravelNote() =>
        "Off: nothing travels by itself - press Travel to hideout on a find. On: the first new find with Travel to Hideout is travelled to by itself, at " +
        $"most once every {LiveSearchService.TravelCooldown.TotalSeconds:0} s." +
        (_e.Settings.AutoWhisper ? " Settings' \"Auto travel also whispers\" is on: an in person find is whispered the same way." : "");

    /// <summary>
    /// A tab's Auto travel note: the note above, or - while its automatic actions are paused (auto-pause-after-refusal, the re-check's M1) - one line
    /// in the refusals' red saying why and what starts them again.
    /// </summary>
    void ShowAutoNote(TextBlock note, LiveRun run)
    {
        note.Text = run.AutoPaused is { } why
            ? $"Paused: {why}. Nothing travels or whispers by itself until a Travel or Whisper of yours goes through, or Auto travel is switched off and on."
            : AutoTravelNote();
        note.Foreground = LiveBrush(run.AutoPaused is null ? "OnSurfaceMuted" : "VerdictWorse");
    }

    /// <summary>Every search tab's Auto travel note again (Settings' "Auto travel also whispers" was saved).</summary>
    void ShowLiveAutoNotes()
    {
        foreach (var t in _liveTabs.Values)
            if (t.AutoNote is { } note) ShowAutoNote(note, t.Run);
    }

    void UpdateLiveTab(LiveTab t)
    {
        var run = t.Run;
        var live = run.Status == "live";
        var (chip, kind) = LiveChipOf(run.Status);
        t.Header.Text = run.Spec.Name;
        t.HeaderDot.Fill = LiveBrush(live ? "Live" : "OnSurfaceFaint");
        t.HeaderCount.Text = run.Found.ToString(CultureInfo.InvariantCulture);
        t.HeaderCount.Foreground = LiveBrush(run.Found > 0 ? "OnSurface" : "OnSurfaceFaint");
        Theme.Motion.Pulse(live, t.Dot, t.HeaderDot); // UAN10: the live dot pulses slowly while the search is live
        ShowSearching(t);
        // CLAUDE-CHOICE(searching-in-tab-tooltip): the search's whole "Searching for" text is also in its tab's tooltip, under the status line, so hovering
        // a tab says what it searches without opening it.
        t.Tab.ToolTip = $"{run.Spec.Name}: {run.Status}  ·  sellers: {run.Sellers}\n\nSearching for:\n{t.SearchingText}";
        t.Title.Text = run.Spec.Name;
        t.Dot.Fill = LiveBrush(live ? "Live" : "OnSurfaceFaint");
        t.Glow.Fill = LiveBrush("Live");
        t.Glow.Opacity = live ? 0.6 : 0;
        t.ChipText.Text = chip;
        t.ChipText.Foreground = LiveBrush(kind switch { 1 => "Live", 3 => "VerdictWorse", 2 => "OnSurface", _ => "OnSurfaceMuted" });
        t.Chip.Background = LiveBrush(kind == 1 ? "LiveChipFill" : "Glass");
        t.Chip.BorderBrush = LiveBrush(kind == 1 ? "LiveChipRim" : kind == 3 ? "VerdictWorse" : "Outline");
        t.Chip.ToolTip = run.Status;
        t.Sub.Text = $"{run.Spec.League}  ·  sellers: {run.Sellers}";
        t.Sub.ToolTip = "search " + run.Spec.SearchId;
        t.Info.Text = run.Found == 0 ? $"nothing found yet  ·  counting since {t.Made:HH:mm}" : $"found {run.Found} since {t.Made:HH:mm}  ·  last at {run.LastFound:HH:mm:ss}";
        t.Start.IsEnabled = !run.Running;
        t.Stop.IsEnabled = run.Running;
        t.Auto.IsChecked = run.Spec.AutoTravel;
        if (t.AutoNote is { } autoNote) ShowAutoNote(autoNote, run);
        var filled = t.Hits.Count(h => h is not null);
        t.Fill.Text = $"{filled} of {PingSlots} places" + (t.Older.Count > 0 ? $"  ·  {t.Older.Count} older" : "");
        t.Fill.ToolTip = "Each new find takes the next empty place and stays there; the newest glows. Once all 25 are full, the oldest find's place takes the next, " +
                         "and the find it held goes to the older finds under the places (Load more shows them).";
    }

    /// <summary>An empty place: a dashed outline (the grid's shape shows before it fills); the next to fill says so.</summary>
    void ShowSlotEmpty(LiveTab t, int i)
    {
        var slot = t.Slots[i];
        var next = Array.IndexOf(t.Hits, null) == i;
        slot.Background = Brushes.Transparent;
        slot.BorderBrush = Brushes.Transparent;
        slot.Effect = null;
        slot.Child = new Grid
        {
            Children =
            {
                new Shapes.Rectangle { RadiusX = 14, RadiusY = 14, Stroke = LiveBrush("Outline"), StrokeDashArray = [4, 3], StrokeThickness = 1 },
                new TextBlock { Text = next ? "next find here" : "", FontSize = 12, Foreground = LiveBrush("OnSurfaceFaint"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            },
        };
    }

    /// <summary>A find's place: its card, clipped to the place, with the "newest" badge over its top edge while it is the newest.</summary>
    void ShowSlotFind(LiveTab t, int i, UIElement card)
    {
        var slot = t.Slots[i];
        var badge = new Border
        {
            Background = LiveBrush("AccentTeal"), CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 0, 8, 1), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -9, 0, 0), Tag = "newest",
            Child = new TextBlock { Text = "newest", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = LiveBrush("OnPrimary") },
        };
        slot.Child = new Grid
        {
            Children = { new Border { Padding = new Thickness(12, 8, 12, 8), ClipToBounds = true, Child = card }, badge },
        };
    }

    /// <summary>
    /// A find's place drawn as the newest (teal edge and glow, its "newest" badge, a white Travel button) or as the others.
    /// CLAUDE-CHOICE(ping-newest-mark): the newest find glows teal with a "newest" badge (06); the one before goes back to the plain edge.
    /// </summary>
    void MarkLiveSlot(LiveTab t, int i, bool newest)
    {
        var slot = t.Slots[i];
        slot.Background = LiveBrush(newest ? "LiveNewestFill" : "LiveCardFill");
        slot.BorderBrush = LiveBrush(newest ? "LiveNewestRim" : "Outline");
        slot.Effect = newest ? new DropShadowEffect { Color = ((SolidColorBrush)LiveBrush("AccentTeal")).Color, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.45 } : null;
        if (slot.Child is Grid g)
            foreach (var badge in g.Children.OfType<Border>().Where(b => "newest".Equals(b.Tag)))
                badge.Visibility = newest ? Visibility.Visible : Visibility.Collapsed;
        if (t.Hits[i] is { } hit && t.Shown.TryGetValue(hit, out var shown)) ShowTravelOn(hit, shown.Travel, shown.Button);
    }

    /// <summary>
    /// A find's card (06): the whole item - Dillon 12-06: "I need to see the whole item ... Even if that involves us showing less items on the page, that
    /// is okay"; the corrupted / crafted / fractured marks by its name ("the icons need to be here too"); an Augments cell naming each socketed augment and
    /// what it gives ("we need to have what the socketed augment is"), the granted skill and its level, the implicit / corruption; Travel beside the price,
    /// the requirements in the number strip; its prefixes and suffixes with their tiers.
    /// CLAUDE-CHOICE(find-card-clipped): a card is the place's height (six in view); lines past it are cut at the place's edge | IMPLIES: an item with more
    /// lines than fit (a unique with many) shows its first ones - the place's tooltip has every line.
    /// </summary>
    (UIElement Content, TextBlock Travel, Button Button) MakeLiveCard(LiveHit hit)
    {
        var l = hit.Listing;
        var it = l.Item;
        var faint = LiveBrush("OnSurfaceFaint");
        var muted = LiveBrush("OnSurfaceMuted");
        var mod = LiveBrush("Mod");
        var outline = LiveBrush("Outline");
        TextBlock Tx(string text, double size, Brush brush, bool bold = false, bool wrap = false) => new()
        {
            Text = text, FontSize = size, Foreground = brush, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        Border Box(UIElement child, double top) => new()
        {
            BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, top, 0, 0), Child = child,
        };
        var card = new StackPanel();
        var all = new List<string> { it.DisplayName };

        // The head: the picture, the name and base, the seller and time, the marks; the price and Travel on the right.
        var picture = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(6), Background = LiveBrush("Canvas"), BorderBrush = RarityBrush(it, rim: true),
            BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
        };
        // The item's picture from the game's own files (GameArtImages.ForIconAsync's two steps: the art path read from the trade site's icon URL, then
        // the picture) - nothing is fetched; the empty frame stands in until it comes, and it is put in only while this card is still in its place.
        // CLAUDE-CHOICE(find-picture-local-file): an icon that is a file on this machine (the check runs' finds fixture) is still read as before
        // (IconImage, no request) - in Claude's check runs only (TestMode), and never a network path (\\host\share, the round 3 check's item 3); a web
        // icon with no art path in it shows the empty frame | IMPLIES: no find card ever loads a picture from the web or the network, and in his app
        // a find whose icon is a file path shows the empty frame.
        if (it.Icon.Length > 0)
        {
            var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(2) };
            picture.Child = image;
            var artPath = GameArtPaths.FromIcon(it.Icon);
            if (GameArtImages.Cached(artPath) is { } now) image.Source = now;
            else if (artPath is not null) _ = LiveArtLaterAsync(GameArtImages.GetAsync(artPath), () => IsLiveFindShown(hit), s => image.Source = s);
            else if (TestMode && Uri.TryCreate(it.Icon, UriKind.Absolute, out var local) && local.IsFile && !local.IsUnc)
                try { image.Source = IconImage(it.Icon); }
                catch (Exception ex) when (ex is UriFormatException or NotSupportedException or System.IO.IOException or UnauthorizedAccessException or FormatException) { }
        }
        var button = new Button { MinHeight = 0, Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 5, 0, 0), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
        button.Click += async (_, _) => await LiveFindClickAsync(hit);
        // CLAUDE-CHOICE(copy-after-refusal): a Whisper that did not go (refused, not sent, failed, no answer) keeps its Whisper button for another try and
        // shows a small Copy whisper button under it (the fresh check's F4) | IMPLIES: after a refusal the card is one row taller in its head; the second
        // button sits in the first one's Tag, so the card's other code keeps its one button.
        var copy = new Button
        {
            Content = "Copy whisper", MinHeight = 0, Height = 22, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 4, 0, 0), FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed,
        };
        copy.Click += (_, _) => LiveCopyWhisper(hit);
        button.Tag = copy;
        var right = new StackPanel { Margin = new Thickness(8, 0, 0, 0), Children = { LivePriceChip(l.Price, hit), button, copy } };
        // D-95: an instant buyout find (Travel to hideout) also has Make offer; it opens the offer box under the card's head.
        // CLAUDE-CHOICE(offer-button-under-travel): a small "Make offer" button under Travel (the card's right column), as copy-after-refusal's.
        var offerBox = hit.CanTravel ? MakeLiveOfferBox(hit) : null;
        if (offerBox is not null)
        {
            var offer = new Button
            {
                Content = "Make offer", MinHeight = 0, Height = 22, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 4, 0, 0), FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                ToolTip = "Write an offer for this item (an amount and a currency) - it is copied for the game's chat; the trade site cannot send an offer.",
            };
            offer.Click += (_, _) => offerBox.Visibility = offerBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            right.Children.Add(offer);
        }
        var head = new DockPanel();
        DockPanel.SetDock(picture, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(picture);
        head.Children.Add(right);
        var name = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
        var named = it.Name.Length > 0;
        name.Inlines.Add(new System.Windows.Documents.Run(named ? it.Name : it.TypeLine) { Foreground = RarityBrush(it, rim: false), FontWeight = FontWeights.SemiBold });
        // The name in its rarity's colour, the base after it in grey, as 06 draws it ("Gale Crown" gold, "Ancestral Tiara" grey - the review of round 2, item 6).
        if (named) name.Inlines.Add(new System.Windows.Documents.Run(" " + it.TypeLine) { Foreground = muted });
        var mid = new StackPanel { Children = { name, Tx($"{l.Account}  ·  {hit.At:HH:mm:ss}", 11, faint) } };
        var marks = new WrapPanel();
        if (it.Corrupted) marks.Children.Add(LiveMarkChip(0, chip: true));
        if (it.Fractured || it.HasFracturedLine) marks.Children.Add(LiveMarkChip(1, chip: true));
        if (it.HasCraftedLine) marks.Children.Add(LiveMarkChip(2, chip: true));
        if (marks.Children.Count > 0) mid.Children.Add(marks);
        var travel = Tx("", 10.5, muted, wrap: true);
        travel.Margin = new Thickness(0, 2, 0, 0);
        mid.Children.Add(travel);
        head.Children.Add(mid);
        card.Children.Add(head);
        if (offerBox is not null) card.Children.Add(offerBox);

        // The number strip: the item's main figure, quality, item level, sockets, what it requires.
        // The first column takes the room its label needs ("Energy Shield" was cut to "Energy Shield..." in a fifth of the strip - the review of round 2,
        // item 6); the others share the rest as before.
        var strip = new Grid();
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var w in new[] { 0.8, 0.9, 1.0, 1.5 }) strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        void Cell(int column, string label, UIElement value)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, column == 0 ? 14 : 4, 0), Children = { Tx(label, 10, muted), value } };
            Grid.SetColumn(cell, column);
            strip.Children.Add(cell);
        }
        // CLAUDE-CHOICE(find-main-figure): the first cell is a weapon's damage per second, else the item's defences as the game shows them (two or three
        // joined with "/"), else its stack; an item with none of them has no first cell (06 shows no "none" figure - the review of round 2, item 6: a ring
        // read "Figure none") | IMPLIES: a weapon's physical and elemental split is in no cell; a ring's strip starts at Quality.
        // CLAUDE-CHOICE(find-figure-label): one defence is named whole ("Energy Shield", as 06); two or three are named short ("ES / AR", "AR / EV",
        // "ES / EV") so the cell stays narrow | IMPLIES: a hybrid base's label uses the trade site's short words, not the game's.
        var defences = new List<(string Name, string Short, double Value)>();
        if ((it.EnergyShieldShown ?? it.EnergyShield) is > 0 and var es) defences.Add(("Energy Shield", "ES", es));
        if ((it.ArmourShown ?? it.Armour) is > 0 and var ar) defences.Add(("Armour", "AR", ar));
        if ((it.EvasionShown ?? it.Evasion) is > 0 and var ev) defences.Add(("Evasion", "EV", ev));
        (string Name, string Value)? figure = it.IsWeapon ? ("DPS", $"{it.Dps ?? (it.Pdps ?? 0) + (it.Edps ?? 0):0.#}")
            : defences.Count == 1 ? (defences[0].Name, $"{defences[0].Value:0}")
            : defences.Count > 1 ? (string.Join(" / ", defences.Select(d => d.Short)), string.Join(" / ", defences.Select(d => $"{d.Value:0}")))
            : it.StackSize > 1 ? ("Stack", it.StackSize.ToString(CultureInfo.InvariantCulture)) : null;
        if (figure is { } f) Cell(0, f.Name, Tx(f.Value, 14, LiveBrush("OnSurface"), bold: true));
        Cell(1, "Quality", Tx($"{it.Quality}%", 14, it.Quality > 0 ? LiveBrush("OnSurface") : faint, bold: true));
        Cell(2, "Item level", Tx(it.ItemLevel > 0 ? it.ItemLevel.ToString(CultureInfo.InvariantCulture) : "-", 14, LiveBrush("OnSurface"), bold: true));
        var rings = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        for (var s = 0; s < it.Sockets; s++)
        {
            var filled = s < it.Socketed.Count && it.Socketed[s].Name.Length > 0;
            rings.Children.Add(new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 3, 0),
                Background = filled ? LiveBrush("LiveSocketFill") : Brushes.Transparent, BorderBrush = LiveBrush(filled ? "LiveSocketRim" : "OutlineStrong"),
                ToolTip = filled ? it.Socketed[s].Name : "empty",
            });
        }
        if (it.Sockets == 0) rings.Children.Add(Tx("none", 10, faint));
        var socketLabel = new TextBlock { FontSize = 10, Foreground = muted };
        socketLabel.Inlines.Add(new System.Windows.Documents.Run("Sockets "));
        socketLabel.Inlines.Add(new System.Windows.Documents.Run(it.Sockets.ToString(CultureInfo.InvariantCulture)) { Foreground = LiveBrush("OnSurface") });
        var socketCell = new StackPanel { Children = { socketLabel, rings } };
        Grid.SetColumn(socketCell, 3);
        strip.Children.Add(socketCell);
        var needs = new List<string>();
        if (it.RequiredLevel > 0) needs.Add($"Level {it.RequiredLevel}");
        if (it.RequiredStr > 0) needs.Add($"{it.RequiredStr} Str");
        if (it.RequiredDex > 0) needs.Add($"{it.RequiredDex} Dex");
        if (it.RequiredInt > 0) needs.Add($"{it.RequiredInt} Int");
        Cell(4, "Requires", Tx(needs.Count > 0 ? string.Join(", ", needs) : "none", 11, needs.Count > 0 ? LiveBrush("OnSurface") : faint, wrap: true));
        card.Children.Add(Box(strip, 8));

        // Augments (each socketed augment and what it gives, alike ones counted), the granted skill and its level, the implicit and the corruption.
        var others = new Grid();
        others.ColumnDefinitions.Add(new ColumnDefinition());
        others.ColumnDefinitions.Add(new ColumnDefinition());
        others.RowDefinitions.Add(new RowDefinition());
        others.RowDefinitions.Add(new RowDefinition());
        var augments = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        augments.Inlines.Add(new System.Windows.Documents.Run("AUGMENTS ") { FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = muted });
        var socketed = it.Socketed.Where(s => s.Name.Length > 0).GroupBy(s => s.Name).ToList();
        var augmentParts = 0;
        foreach (var group in socketed)
        {
            if (augmentParts++ > 0) augments.Inlines.Add(new System.Windows.Documents.Run("; ") { Foreground = muted });
            augments.Inlines.Add(new System.Windows.Documents.Run(group.Key + (group.Count() > 1 ? $" ×{group.Count()}" : "")) { Foreground = LiveBrush("AccentTeal") });
            var gives = ShownLines(group.First().Lines); // T83: bonded lines hidden unless Settings shows them
            if (gives.Count > 0) augments.Inlines.Add(new System.Windows.Documents.Run(" " + string.Join(", ", gives)) { Foreground = mod });
            all.Add($"Augment: {group.Key} x{group.Count()} {string.Join(", ", gives)}");
        }
        // A socket's own lines unknown: the item's rune lines (what its sockets give together).
        if (socketed.All(g => g.First().Lines.Count == 0) && it.RuneLines.Any())
        {
            if (augmentParts++ > 0) augments.Inlines.Add(new System.Windows.Documents.Run("; ") { Foreground = muted });
            augments.Inlines.Add(new System.Windows.Documents.Run(string.Join(", ", ShownLines(it.RuneLines.Select(m => m.Text)))) { Foreground = mod });
        }
        foreach (var anoint in it.Anointments)
        {
            if (augmentParts++ > 0) augments.Inlines.Add(new System.Windows.Documents.Run("; ") { Foreground = muted });
            augments.Inlines.Add(new System.Windows.Documents.Run(anoint.Text) { Foreground = mod });
        }
        var emptySockets = Math.Max(0, it.Sockets - it.Socketed.Count(s => s.Name.Length > 0));
        if (emptySockets > 0)
        {
            if (augmentParts++ > 0) augments.Inlines.Add(new System.Windows.Documents.Run("; ") { Foreground = muted });
            augments.Inlines.Add(new System.Windows.Documents.Run($"{emptySockets} socket{(emptySockets == 1 ? "" : "s")} empty") { Foreground = faint });
        }
        if (augmentParts == 0) augments.Inlines.Add(new System.Windows.Documents.Run("none") { Foreground = faint });
        Grid.SetColumnSpan(augments, 2);
        others.Children.Add(augments);

        // Granted skills (DESIGN.md GRANTED SKILLS, his 12-06: "they have a skill with like a specific, like wands have this ... and then levels on that
        // skill"): the skill's name and a "level n" pill.
        // CLAUDE-CHOICE(granted-skill-glyph): the skill's own icon from the game's files (GameArtImages.ForSkillAsync of its name), the lightning glyph
        // standing in until it comes and staying when the game has none | IMPLIES: a skill the icon map does not know keeps the glyph.
        var skills = new WrapPanel { Margin = new Thickness(0, 2, 6, 0) };
        skills.Children.Add(new TextBlock { Text = "GRANTED SKILL ", FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = muted, VerticalAlignment = VerticalAlignment.Center });
        if (it.GrantedSkills.Count == 0) skills.Children.Add(Tx("none", 11, faint));
        foreach (var skill in it.GrantedSkills)
        {
            var m = LiveSkillLevel.Match(skill);
            var skillName = m.Success ? m.Groups[2].Value : skill;
            var glyph = new TextBlock { Text = "", FontFamily = (FontFamily)LivePage.FindResource("IconFont"), FontSize = 10, Foreground = mod, VerticalAlignment = VerticalAlignment.Center };
            var icon = new Image { Width = 16, Height = 16, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
            skills.Children.Add(new Grid { Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center, Children = { glyph, icon } });
            _ = LiveArtLaterAsync(GameArtImages.ForSkillAsync(skillName), () => IsLiveFindShown(hit), s =>
            {
                icon.Source = s;
                icon.Visibility = Visibility.Visible;
                glyph.Visibility = Visibility.Collapsed;
            });
            skills.Children.Add(Tx(skillName, 11, LiveBrush("OnSurface")));
            if (m.Success)
                skills.Children.Add(new Border
                {
                    BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(4, 0, 6, 0),
                    Child = Tx("level " + m.Groups[1].Value, 9.5, LiveBrush("OnSurface")),
                });
            all.Add("Granted skill: " + skill);
        }
        Grid.SetRow(skills, 1);
        others.Children.Add(skills);
        // CLAUDE-CHOICE(find-corruption-lines): as the stash's hover card, a corrupted item's enchant lines other than an anointment are its corruption
        // (in the corrupted colour), under its implicit lines.
        var implicitCell = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        implicitCell.Inlines.Add(new System.Windows.Documents.Run("IMPLICIT / CORRUPTION ") { FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = muted });
        var implicits = it.ImplicitLines.Select(x => x.Text).ToList();
        var corruption = it.Corrupted ? it.EnchantLines.Where(x => !it.Anointments.Contains(x)).Select(x => x.Text).ToList() : [];
        if (implicits.Count > 0) implicitCell.Inlines.Add(new System.Windows.Documents.Run(string.Join(", ", implicits)) { Foreground = mod });
        if (corruption.Count > 0) implicitCell.Inlines.Add(new System.Windows.Documents.Run((implicits.Count > 0 ? "; " : "") + string.Join(", ", corruption)) { Foreground = LiveBrush("VerdictWorse") });
        if (implicits.Count + corruption.Count == 0) implicitCell.Inlines.Add(new System.Windows.Documents.Run("none") { Foreground = faint });
        all.AddRange(implicits.Select(x => "Implicit: " + x));
        all.AddRange(corruption.Select(x => "Corruption: " + x));
        Grid.SetRow(implicitCell, 1);
        Grid.SetColumn(implicitCell, 1);
        others.Children.Add(implicitCell);
        card.Children.Add(Box(others, 6));

        // The affixes: prefixes and suffixes ("of 3" for a rare, "of 1" for a magic item), each line with its tier; a unique's or another item's lines,
        // and any line whose side is not known, under "Modifiers" (the stash hover card's CLAUDE-CHOICE hover-affix-slots).
        var affixes = it.Mods.Where(x => x.Kind is "explicit" or "fractured" or "desecrated" or "crafted").ToList();
        static char Side(ItemMod x) => x.Tiers.Select(t => t.Tier).FirstOrDefault(t => t.Length > 0 && t[0] is 'P' or 'S') is { } s ? s[0] : '?';
        int? slotsOf = it.Rarity switch { "Rare" => 3, "Magic" => 1, _ => null };
        var prefixes = slotsOf is null ? [] : affixes.Where(x => Side(x) == 'P').ToList();
        var suffixes = slotsOf is null ? [] : affixes.Where(x => Side(x) == 'S').ToList();
        var unsided = affixes.Except(prefixes).Except(suffixes).ToList();
        void Group(string title, List<ItemMod> lines, bool always)
        {
            if (lines.Count == 0 && !always) return;
            var top = new DockPanel { Margin = new Thickness(4, 6, 4, 2) };
            var tierWord = Tx("TIER", 10, muted, bold: true);
            DockPanel.SetDock(tierWord, Dock.Right);
            top.Children.Add(tierWord);
            top.Children.Add(Tx(title, 10, muted, bold: true));
            card.Children.Add(top);
            var rows = new StackPanel();
            if (lines.Count == 0) rows.Children.Add(new Border { Padding = new Thickness(8, 2, 8, 2), Child = Tx("none", 12, faint) });
            for (var k = 0; k < lines.Count; k++)
            {
                var line = lines[k];
                var row = new DockPanel { Margin = new Thickness(8, 2, 6, 2) };
                var tier = line.Tiers.Count == 0 ? "" : string.Join("+", line.Tiers.Select(x => x.Number > 0 ? $"T{x.Number}" : "T?"));
                if (tier.Length > 0)
                {
                    var pill = new Border
                    {
                        BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 0, 6, 0), Height = 18,
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Child = Tx(tier, 10, LiveBrush("OnSurface")),
                    };
                    DockPanel.SetDock(pill, Dock.Right);
                    row.Children.Add(pill);
                }
                else if (line.IsCrafted)
                {
                    var word = Tx("Crafted", 10, mod);
                    DockPanel.SetDock(word, Dock.Right);
                    row.Children.Add(word);
                }
                var text = new StackPanel { Orientation = Orientation.Horizontal };
                text.Children.Add(Tx(line.Text + (line.IsDesecrated ? "  (desecrated)" : ""), 12, mod));
                var mark = line.IsFractured ? 1 : line.IsCrafted ? 2 : -1;
                if (mark >= 0)
                    text.Children.Add(new TextBlock
                    {
                        Text = LiveMarks[mark].Glyph, FontFamily = (FontFamily)LivePage.FindResource("IconFont"), FontSize = 10, Foreground = LiveBrush(LiveMarks[mark].Brush),
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0), ToolTip = LiveMarks[mark].Word.ToLowerInvariant(),
                    });
                row.Children.Add(text);
                rows.Children.Add(k == 0 ? row : new Border { BorderBrush = outline, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });
                all.Add(line.Text + (tier.Length > 0 ? $"  ({tier})" : ""));
            }
            card.Children.Add(new Border { BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = rows });
        }
        if (slotsOf is { } n)
        {
            Group($"PREFIXES {prefixes.Count} OF {n}", prefixes, always: true);
            Group($"SUFFIXES {suffixes.Count} OF {n}", suffixes, always: true);
        }
        Group("MODIFIERS", unsided, always: false);
        // Round 153: a granted skill's line (a price check's listing has one, NotableMatcher.AddSkillLines) is shown under its skills above, not again here.
        var rest = it.Mods.Where(x => x.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted" or "implicit" or "enchant" or "rune" or "skill")).Select(x => x.Text).ToList();
        if (rest.Count > 0)
        {
            card.Children.Add(new Border { Margin = new Thickness(4, 6, 4, 2), Child = Tx("OTHER LINES", 10, muted, bold: true) });
            foreach (var line in rest) card.Children.Add(new Border { Margin = new Thickness(4, 0, 4, 1), Child = Tx(line, 12, mod) });
            all.AddRange(rest);
        }

        card.ToolTip = string.Join("\n", all);
        ToolTipService.SetInitialShowDelay(card, 600);
        ShowTravelOn(hit, travel, button);
        return (card, travel, button);
    }

    /// <summary>
    /// A find's price as a chip in its currency's colour; its worth in the currency "Prices in" chose in its tooltip (his 12-06 07:21). The currency's
    /// picture from the game's files (GameArtImages, by its name) replaces the dot when it comes, as 06 draws it, while the find's card is in its place.
    /// CLAUDE-CHOICE(find-price-orb): with its orb picture the chip reads the amount alone ("4", as 06); while the dot stands in (or the game has no
    /// picture) it keeps the word ("4 div") | IMPLIES: the currency's name is in the picture and the tooltip once the picture is there.
    /// </summary>
    Border LivePriceChip(Price? price, LiveHit? hit = null)
    {
        var chip = new Border { Style = LiveStyle("Chip"), Padding = new Thickness(9, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Right };
        if (price is not { } p)
        {
            chip.Child = LiveText("no price", 12, "OnSurfaceMuted");
            return chip;
        }
        var brush = p.Currency switch { "divine" => "CurrencyDivine", "chaos" => "CurrencyChaos", "exalted" => "CurrencyExalted", _ => "OnSurface" };
        var dot = new Shapes.Ellipse { Width = 8, Height = 8, Fill = LiveBrush(brush), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var orb = new Image { Width = 18, Height = 18, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 5, -2) };
        var amount = LiveText($"{LiveNum(p.Amount)} {CurrencyRates.Word(p.Currency)}", 12.5, brush, bold: true);
        chip.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, orb, amount } };
        void Show(ImageSource picture)
        {
            orb.Source = picture;
            orb.Visibility = Visibility.Visible;
            dot.Visibility = Visibility.Collapsed;
            amount.Text = LiveNum(p.Amount);
        }
        var path = GameArtPaths.ForName(LiveCurrencyArtName(p.Currency));
        if (GameArtImages.Cached(path) is { } now) Show(now);
        else if (path is not null) _ = LiveArtLaterAsync(GameArtImages.GetAsync(path), () => hit is null || IsLiveFindShown(hit), Show);
        chip.ToolTip = _e.ToExalted(p) is { } ex ? $"{LiveNum(p.Amount)} {p.Currency} = {_e.Format(ex)}" : $"{LiveNum(p.Amount)} {p.Currency} (no exchange rate for it)";
        return chip;
    }

    static string LiveNum(double v) => v.ToString(v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// A find's button and travel line (06): "Travel to hideout" (white on the newest find), "✓ travelled" once it went; on an in person listing
    /// "Whisper" (the site's Direct Whisper - Dillon 12-07 01:37 UTC: "it should support direct whispers"), "✓ whispered" once it went, or "Copy whisper"
    /// when the site gave no whisper token, "✓ copied" after; "in person only" when there is neither; "sending ..." while his click is sent; a refusal
    /// or failure is written under the seller's line; the whole text in the button's tooltip. A Whisper that did not go also shows a small Copy whisper
    /// (copy-after-refusal).
    /// Dillon 12-07 ~05:16 UTC (D-94): "There should only be a whisper button if it's a in-person trade." - Whisper and Copy whisper come only on in
    /// person finds (LiveHit: no hideout token); an instant buyout find has Travel to hideout only, and a refused Travel offers no Copy whisper.
    /// </summary>
    void ShowTravelOn(LiveHit hit, TextBlock travel, Button button)
    {
        if (button.Tag is Button copyButton)
        {
            copyButton.Visibility = hit.WhisperTrouble ? Visibility.Visible : Visibility.Collapsed;
            var copiedNow = hit.Travel.StartsWith("whisper copied", StringComparison.Ordinal);
            copyButton.Content = copiedNow ? "✓ copied" : "Copy whisper";
            copyButton.Foreground = copiedNow ? LiveBrush("Live") : LiveBrush("OnSurface");
            copyButton.ToolTip = "The Direct Whisper did not go. Press to copy the listing's whisper, to paste in the game's chat:\n" + hit.Listing.Whisper;
        }
        var t = _liveTabs.GetValueOrDefault(hit.Run);
        var newest = t is not null && t.Newest >= 0 && t.Hits[t.Newest] == hit;
        var travelled = hit.CanTravel && hit.Travel.StartsWith("travelling", StringComparison.Ordinal);
        var whispered = hit.CanWhisper && hit.Travel.StartsWith("whispered", StringComparison.Ordinal);
        var copied = hit.CanCopyWhisper && hit.Travel.StartsWith("whisper copied", StringComparison.Ordinal);
        var done = travelled || whispered || copied;
        var action = hit.CanTravel ? "Travel to hideout" : hit.CanWhisper ? "Whisper" : "Copy whisper";
        button.ClearValue(StyleProperty);
        button.ClearValue(BackgroundProperty);
        button.ClearValue(BorderBrushProperty);
        button.ClearValue(ForegroundProperty);
        button.FontWeight = FontWeights.SemiBold;
        if (!hit.CanTravel && !hit.CanWhisper && !hit.CanCopyWhisper)
        {
            button.Content = "in person only";
            button.Foreground = LiveBrush("OnSurfaceFaint");
        }
        else if (hit.Sending) button.Content = "sending ...";
        else if (done)
        {
            button.Content = travelled ? "✓ travelled" : whispered ? "✓ whispered" : "✓ copied";
            button.Foreground = LiveBrush("Live");
            button.BorderBrush = LiveBrush("LiveTravelledRim");
        }
        else if (newest)
        {
            button.Style = LiveStyle("PrimaryButton");
            button.Content = action;
        }
        else
        {
            button.Content = action;
            button.Background = LiveBrush("LiveTravelFill");
            button.BorderBrush = LiveBrush("LiveTravelRim");
        }
        button.IsEnabled = (hit.CanTravel || hit.CanWhisper || hit.CanCopyWhisper) && !hit.Sending;
        button.ToolTip = hit.CanTravel
            ? travelled ? hit.Travel + " - press to travel there again" : hit.Travel.Length > 0 ? hit.Travel + "\nPress to travel to the seller's hideout now (the game must be running)."
              : "Travel to the seller's hideout now (the game must be running)."
            : hit.CanWhisper
            ? whispered ? hit.Travel + " - press to whisper again"
              : "Direct Whisper: the trade site sends the seller this listing's whisper from your character (signed in here, and the game must be running):\n" +
                hit.Listing.Whisper + (hit.Travel.StartsWith("in person", StringComparison.Ordinal) ? "" : "\n" + hit.Travel)
            : hit.CanCopyWhisper
            ? (hit.Listing.WhisperToken.Length > 0 && !hit.Listing.SellerOnline
                  ? "The seller is offline: the site offers no Direct Whisper. Press to copy the listing's whisper, to paste in the game's chat:\n"
                  : "This listing has no Direct Whisper (the site gave no whisper token). Press to copy its whisper, to paste in the game's chat:\n") + hit.Listing.Whisper
            : "This listing has no Travel to Hideout (not an instant buyout).";
        // T41 (N2, older-token-life): an older card found over 300 s ago - its Travel / Whisper token is likely gone; Copy whisper and Make offer stay.
        if ((hit.CanTravel || hit.CanWhisper) && !hit.Sending && _olderDrawn.Contains(hit) && DateTime.Now - hit.At > OlderTokenLife)
        {
            button.IsEnabled = false;
            if (!done) button.Content = "token likely expired";
            button.ClearValue(StyleProperty);
            button.Foreground = LiveBrush("OnSurfaceFaint");
            button.ToolTip = $"Found at {hit.At:HH:mm:ss}: the site's {(hit.CanTravel ? "Travel to Hideout" : "Direct Whisper")} token lasts about 5 minutes, so it is likely expired." +
                             (hit.Listing.Whisper.Length > 0 ? " Copy whisper still works." : "");
            if (button.Tag is Button copyOld && hit.CanWhisper && hit.Listing.Whisper.Length > 0) copyOld.Visibility = Visibility.Visible;
        }
        // The travel line under the seller shows only what the button cannot say (a refusal, a failure, the 15 s gap).
        var notCopied = hit.Travel.StartsWith("whisper not copied", StringComparison.Ordinal);
        var plain = done || hit.Sending || (!hit.CanTravel && !hit.CanWhisper && !notCopied) || hit.Travel.StartsWith("auto travel is off", StringComparison.Ordinal)
                    || hit.Travel.StartsWith("in person", StringComparison.Ordinal) || hit.Travel.Length == 0;
        // A Make offer's line (D-95) comes under the travel line: "offer copied ..." or why it was not.
        var text = string.Join("\n", new[] { plain ? "" : hit.Travel, hit.Offer }.Where(x => x.Length > 0));
        travel.Text = text;
        travel.ToolTip = text.Length > 0 ? text : null;
        travel.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var failed = !plain && (hit.Travel.StartsWith("travel", StringComparison.Ordinal) || hit.Travel.StartsWith("not whispered:", StringComparison.Ordinal)
                     || hit.Travel.StartsWith("gone:", StringComparison.Ordinal) || hit.Travel.StartsWith("no Travel to Hideout on this listing now", StringComparison.Ordinal)
                     || (hit.Travel.StartsWith("whisper", StringComparison.Ordinal) && !hit.Travel.StartsWith("whisper copied", StringComparison.Ordinal)))
                     || hit.Offer.StartsWith("offer not copied", StringComparison.Ordinal);
        travel.Foreground = LiveBrush(failed && !done ? "VerdictWorse" : "OnSurfaceMuted");
    }

    /// <summary>
    /// A find's place in its search's grid: the first empty place, in the places' fixed order, so the finds already shown never move (his 03:26 "So as they
    /// fill, they're not moving around."). The newest glows; the view moves down a row when a find lands below it (UL1, ShowLiveRow).
    /// CLAUDE-CHOICE(ping-grid-full): when all 25 places are full, the oldest find's place takes the new one (the other 24 stay where they are), so a new
    /// listing is never left out; the column's Clear empties every place at any time.
    /// </summary>
    void PlacePing(LiveTab t, LiveHit hit)
    {
        var i = Array.IndexOf(t.Hits, null);
        if (i < 0)
        {
            i = 0;
            for (var k = 1; k < PingSlots; k++) if (t.Placed[k] < t.Placed[i]) i = k;
        }
        if (t.Hits[i] is { } old)
        {
            t.Shown.Remove(old);
            KeepOlderFind(t, old); // T41: the find let go of is kept, not dropped
        }
        var previous = t.Newest;
        t.Hits[i] = hit;
        t.Placed[i] = ++t.PlacedCount;
        t.Newest = i;
        var (content, travel, button) = MakeLiveCard(hit);
        t.Shown[hit] = (travel, button);
        ShowSlotFind(t, i, content);
        Theme.Motion.RiseIn(t.Slots[i]); // UAN5: the new find fades and rises into its place
        MarkLiveSlot(t, i, newest: true);
        if (previous >= 0 && previous != i && t.Hits[previous] is not null) MarkLiveSlot(t, previous, newest: false);
        // The "next find here" hint moves to the next empty place.
        for (var k = 0; k < PingSlots; k++) if (t.Hits[k] is null) ShowSlotEmpty(t, k);
        ShowLiveRow(t, i / PingColumns);
    }

    /// <summary>The column's Clear button: every place empty again (the search itself keeps running).</summary>
    void ClearPings(LiveRun run)
    {
        if (!_liveTabs.TryGetValue(run, out var t)) return;
        for (var i = 0; i < PingSlots; i++) t.Hits[i] = null;
        for (var i = 0; i < PingSlots; i++) ShowSlotEmpty(t, i);
        t.Shown.Clear();
        // T41: the column's Clear empties the older finds too (Load more after a Clear never brings back what was cleared); the search's count stays.
        foreach (var drawn in t.OlderGrid.Children.OfType<FrameworkElement>()) if (drawn.Tag is LiveHit gone) _olderDrawn.Remove(gone);
        t.OlderDropped += t.Older.Count;
        t.Older.Clear();
        t.DrawnLo = 0;
        t.DrawnHi = -1;
        t.OlderGrid.Children.Clear();
        ShowOlderFinds(t);
        t.Newest = -1;
        t.FirstRow = 0;
        t.Scroll.ScrollToVerticalOffset(0);
        UpdateLiveTab(t);
    }

    // ---------- T41: the older finds and Load more ----------
    // Dillon 12-07 06:5x UTC: "It would be great if for these, like I'm just thinking it's just going to keep growing. So at some point we need a ceiling
    // for it. And I don't know if we have a ceiling for it. Like I think it should, I guess it doesn't need to display them. It can still keep track of
    // them. Maybe we can have like a load more button sort of thing for it."
    // CLAUDE-CHOICE(live-finds-ceiling): what the tab had before T41: 25 fixed places (his 5x5, 12-06 03:26: "try to aim for like a 5x5 sort of thing. So
    // as they fill, they're not moving around"), and once all 25 were full the oldest find's place took the next - the find it held was dropped (only the
    // search's count kept it). The ceiling stays those 25 places, his own number, so the tab's scroll is never longer than now (9 rows); the finds let go
    // of are now kept (live-older-cap), and "Load more" under the places draws them newest first, 12 at a press (two views of his six). Drawn older cards
    // never move (the re-check's N1, his "they're not moving around"): finds let go of after they were drawn wait in a line over them - "N newer older
    // finds - show" - and only his press draws them (on top, or, past 12 waiting, the drawn ones are replaced by the newest 12); a new find never scrolls
    // him while his view is below the places. The older finds' cards are the same cards (Copy whisper and Make offer always; Travel and Whisper until
    // their token is likely gone, older-token-life). The count (found N), the whispers and travels and the automatic actions' records are the search's,
    // untouched | IMPLIES: the tab scrolls no further than before until he presses Load more; a smaller ceiling would change his 5x5 - one constant
    // (PingSlots), his call.
    // CLAUDE-CHOICE(live-older-cap): each tab keeps the newest 1000 older finds; past that the oldest is dropped (the search's "found N" stays true) |
    // IMPLIES: a search that has found more than 1025 shows its newest 1025 (25 places + 1000 older); the memory per tab stays bounded (likely a few MB).

    /// <summary>How many older finds one Load more draws (live-finds-ceiling).</summary>
    const int OlderFindsPage = 12;
    /// <summary>The older finds kept per tab (live-older-cap).</summary>
    const int OlderCap = 1000;
    /// <summary>
    /// A Travel to Hideout or Direct Whisper token's life (Core LiveSearch.cs: "the source says tokens last 300 s").
    /// CLAUDE-CHOICE(older-token-life): an older card found more than 300 s ago has its Travel / Whisper greyed with "token likely expired"; Copy whisper and
    /// Make offer stay (the re-check's N2) | IMPLIES: an old in person find is reached by Copy whisper; an old buyout by its seller's whisper or an offer.
    /// </summary>
    static readonly TimeSpan OlderTokenLife = TimeSpan.FromSeconds(300);
    /// <summary>The finds drawn as older cards (their buttons follow older-token-life).</summary>
    readonly HashSet<LiveHit> _olderDrawn = [];

    long OlderTotal(LiveTab t) => t.OlderDropped + t.Older.Count;
    LiveHit OlderAt(LiveTab t, long number) => t.Older[(int)(number - t.OlderDropped)];
    bool OlderAnyDrawn(LiveTab t) => t.DrawnHi >= t.DrawnLo;

    /// <summary>A find the places let go of: kept (the newest 1000); never drawn by itself - it waits for his Load more or "show".</summary>
    void KeepOlderFind(LiveTab t, LiveHit hit)
    {
        t.Older.Add(hit);
        while (t.Older.Count > OlderCap)
        {
            t.Older.RemoveAt(0);
            t.OlderDropped++;
        }
        ShowOlderFinds(t);
    }

    /// <summary>Load more: the next older finds drawn under those drawn, newest first (the first press draws the newest 12).</summary>
    void LoadOlderFinds(LiveTab t)
    {
        var total = OlderTotal(t);
        if (!OlderAnyDrawn(t))
        {
            t.DrawnHi = total - 1;
            t.DrawnLo = total;
        }
        var from = t.DrawnLo - 1;
        var to = Math.Max(t.OlderDropped, t.DrawnLo - OlderFindsPage);
        for (var n = from; n >= to; n--) t.OlderGrid.Children.Add(MakeOlderFindCard(t, OlderAt(t, n)));
        if (from >= to) t.DrawnLo = to;
        ShowOlderFinds(t);
    }

    /// <summary>"N newer older finds - show": those waiting drawn on top of the drawn ones (at most 12; with more waiting, the newest 12 replace the drawn).</summary>
    void ShowNewerOlderFinds(LiveTab t)
    {
        var total = OlderTotal(t);
        if (!OlderAnyDrawn(t) || t.DrawnHi >= total - 1) return;
        if (total - 1 - t.DrawnHi > OlderFindsPage)
        {
            foreach (var drawn in t.OlderGrid.Children.OfType<FrameworkElement>())
                if (drawn.Tag is LiveHit gone)
                {
                    _olderDrawn.Remove(gone);
                    t.Shown.Remove(gone);
                }
            t.OlderGrid.Children.Clear();
            t.DrawnHi = -1;
            t.DrawnLo = 0;
            LoadOlderFinds(t);
            return;
        }
        for (var n = t.DrawnHi + 1; n <= total - 1; n++) t.OlderGrid.Children.Insert(0, MakeOlderFindCard(t, OlderAt(t, n)));
        t.DrawnHi = total - 1;
        ShowOlderFinds(t);
    }

    /// <summary>An older find's card: the same card as a place's, plain (never the newest), as tall as the places; its token's end greys Travel / Whisper.</summary>
    Border MakeOlderFindCard(LiveTab t, LiveHit hit)
    {
        var inner = new Border { Padding = new Thickness(12, 8, 12, 8), ClipToBounds = true };
        _olderDrawn.Add(hit);
        FillOlderFindCard(t, inner, hit);
        var left = OlderTokenLife - (DateTime.Now - hit.At);
        if (left > TimeSpan.Zero && (hit.CanTravel || hit.CanWhisper))
        {
            var expire = new DispatcherTimer { Interval = left + TimeSpan.FromSeconds(1) };
            expire.Tick += (_, _) =>
            {
                expire.Stop();
                if (t.Shown.TryGetValue(hit, out var shown)) ShowTravelOn(hit, shown.Travel, shown.Button);
            };
            expire.Start();
        }
        return new Border
        {
            Margin = new Thickness(0, 0, FindGap, FindGap), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Height = t.RowHeight,
            Background = LiveBrush("LiveCardFill"), BorderBrush = LiveBrush("Outline"), Tag = hit, Child = inner,
        };
    }

    void FillOlderFindCard(LiveTab t, Border inner, LiveHit hit)
    {
        var (content, travel, button) = MakeLiveCard(hit);
        inner.Child = content;
        t.Shown[hit] = (travel, button);
        ShowTravelOn(hit, travel, button);
    }

    /// <summary>The drawn older cards made again in place (the re-check's N4: "Prices in" changed - their worth line follows, as the places' do).</summary>
    void RedrawOlderFinds(LiveTab t)
    {
        foreach (var card in t.OlderGrid.Children.OfType<Border>())
            if (card is { Tag: LiveHit hit, Child: Border inner }) FillOlderFindCard(t, inner, hit);
    }

    /// <summary>The older finds' heading, the waiting line and Load more.</summary>
    void ShowOlderFinds(LiveTab t)
    {
        var total = OlderTotal(t);
        var drawn = t.OlderGrid.Children.Count;
        var any = OlderAnyDrawn(t);
        var waiting = any ? total - 1 - t.DrawnHi : 0;
        var left = any ? Math.Max(0, t.DrawnLo - t.OlderDropped) : t.Older.Count;
        t.OlderHead.Visibility = drawn > 0 ? Visibility.Visible : Visibility.Collapsed;
        t.OlderHead.Text = $"OLDER FINDS  ·  {drawn} OF {t.Older.Count} DRAWN, NEWEST FIRST";
        t.Newer.Visibility = waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
        t.Newer.Content = $"{waiting} newer older {(waiting == 1 ? "find" : "finds")} - show";
        t.Newer.ToolTip = waiting > OlderFindsPage
            ? $"Finds the places let go of since these were drawn. Shows the newest {OlderFindsPage} in place of those drawn below."
            : "Finds the places let go of since these were drawn: shows them above those drawn below (the cards below stay where they are until you press).";
        t.More.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
        t.More.Content = $"Load more  ·  {Math.Min(OlderFindsPage, left)} of {left} older {(left == 1 ? "find" : "finds")}";
        t.More.ToolTip = $"The finds the 25 places let go of (the oldest place takes each new find once all are full) - the newest {OlderCap} are kept while the app is open.";
    }

    /// <summary>
    /// A ping: a card in the next place of its search's grid with what its travel did, a sound, the taskbar blinking, and its search's tab shown.
    /// CLAUDE-CHOICE(no-focus-steal): the window does not take the keyboard from the game (he is travelling and must buy); the tab comes up in the window
    /// on his other monitor.
    /// </summary>
    void ShowLiveHit(LiveHit hit) => ShowLiveHit(hit, fixture: false);

    /// <summary>fixture: a check run's pretend find (POE2PT_LIVE_FINDS): placed and drawn the same way, without the sound, the blinking or the tab switch.</summary>
    void ShowLiveHit(LiveHit hit, bool fixture)
    {
        SyncLiveTabs();
        if (!_liveTabs.TryGetValue(hit.Run, out var t)) return; // removed while its listing was being fetched
        PlacePing(t, hit);
        UpdateLiveTab(t);
        var l = hit.Listing;
        if (fixture)
        {
            Log.Info($"Check run: pretend find {hit.Run.Spec.Name}: {l.Item.DisplayName}, {(l.Price is { } fp ? $"{fp.Amount} {fp.Currency}" : "no price")} - {hit.Travel}");
            return;
        }
        Pages.SelectedItem = t.Tab;
        System.Media.SystemSounds.Exclamation.Play();
        if (!IsActive) Flash();
        // Round 113: when the card and its sound came, and how long after the find was ready (the window's thread may have been busy) - set beside the
        // trade page's own times (MainWindow.PageTimes.cs).
        var shown = DateTime.Now;
        Log.Info($"Live search {hit.Run.Spec.Name}: {l.Item.DisplayName}, {(l.Price is { } p ? $"{p.Amount} {p.Currency}" : "no price")} - {hit.Travel} "
            + $"[card and sound at {shown:HH:mm:ss.fff}, {Math.Max(0, (shown - hit.At).TotalMilliseconds):0} ms after the find was ready]");
    }

    // ---------- check runs only: the search tab's finds (06) ----------
    // CLAUDE-CHOICE(live-finds-fixture): a hook that exists for the check pictures of a search's tab and its find cards (the review U1's finding 7: 06 was
    // never pictured), as POE2PT_STASH_FIXTURE does for the stash page. It runs only in Claude's check runs (TestMode) with its environment variable set,
    // so the player's app never runs it, and it makes no request and saves nothing:
    //   POE2PT_LIVE_FINDS=<file.json>   an array of the trade site's fetch "result" entries (what Listing.Parse reads), fed one a second into the first
    //                                   saved search's tab as pings are (its finds' count up, the newest badge moving, the view moving down at the 7th);
    //                                   a listing with a hideout_token has Travel to hideout; one without has Whisper with a whisper_token, Copy
    //                                   whisper with only its whisper text, else "in person only".
    //   POE2PT_LIVE_FINDS_TAB=1         that search's tab opened first (else the finds land in it without the tab switching, as the check run's
    //                                   start page stays).
    // | IMPLIES: the check run's config needs one saved search in live-searches.json (a check run never connects it - StartSaved is off - and never
    // writes the file); a Travel pressed on a pretend find is sent as a real one would be (a check run's proxy shuts it); the first find comes about a
    // second after the window is idle.

    /// <summary>The finds fixture (POE2PT_LIVE_FINDS): its listings read, then fed to the first saved search's tab one a second (live-finds-fixture).</summary>
    void LoadLiveFindsFixture()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_LIVE_FINDS") is not { Length: > 0 } file || _live is not { } live) return;
        List<Listing> listings = [];
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
            foreach (var r in doc.RootElement.EnumerateArray())
                if (r.ValueKind == System.Text.Json.JsonValueKind.Object && Listing.Parse(r) is { } listing) listings.Add(listing);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            LiveAddNote.Text = "Check run: the finds fixture was not read: " + ex.Message;
            Log.Warn($"Check run: the finds fixture {file} was not read: {ex.Message}");
            return;
        }
        if (live.Runs.FirstOrDefault() is not { } run)
        {
            LiveAddNote.Text = "Check run: the finds fixture needs a saved search (live-searches.json has none).";
            Log.Warn($"Check run: the finds fixture {file} has no saved search to go to (live-searches.json has none).");
            return;
        }
        Log.Info($"Check run: finds fixture {file}: {listings.Count} finds for \"{run.Spec.Name}\", one a second.");
        SyncLiveTabs();
        if (Environment.GetEnvironmentVariable("POE2PT_LIVE_FINDS_TAB") == "1") ShowLiveTab(run);
        var next = 0;
        // T41's check pictures: POE2PT_LIVE_FINDS_EVERY_MS=<ms> feeds the finds faster than one a second; POE2PT_LIVE_FINDS_MORE=<n> presses the tab's
        // Load more n times after the last find and scrolls to the end (check runs only, as the rest of this fixture).
        var every = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_LIVE_FINDS_EVERY_MS"), out var ms) && ms >= 50 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.FromSeconds(1);
        // POE2PT_LIVE_FINDS_MORE_AT=<n>: Load more pressed once after the n-th find (the re-check's N3 timing); each find's handling is timed and logged at the end.
        var moreAt = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_LIVE_FINDS_MORE_AT"), out var at) ? at : -1;
        var perFind = new List<double>();
        var timer = new DispatcherTimer { Interval = every };
        timer.Tick += (_, _) =>
        {
            if (next >= listings.Count || !live.Runs.Contains(run))
            {
                timer.Stop();
                if (perFind.Count > 0)
                {
                    var sorted = perFind.OrderBy(x => x).ToList();
                    var half = Math.Max(1, moreAt);
                    Log.Info($"Check run: {perFind.Count} finds handled - each {perFind.Average():0.0} ms on average, median {sorted[sorted.Count / 2]:0.0} ms, " +
                             $"95th {sorted[(int)(sorted.Count * 0.95)]:0.0} ms, slowest {sorted[^1]:0.0} ms; before Load more {perFind.Take(half).Average():0.0} ms, after " +
                             $"{(perFind.Count > half ? perFind.Skip(half).Average() : 0):0.0} ms" +
                             (_liveTabs.TryGetValue(run, out var timed) ? $"; {timed.Older.Count} older kept, {timed.OlderGrid.Children.Count} drawn" : ""));
                }
                // With MORE_AT, the picture shows the older part from its heading (the "newer older finds" line over the drawn cards).
                if (moreAt > 0 && _liveTabs.TryGetValue(run, out var shownTab) && shownTab.Scroll.Content is UIElement view)
                    shownTab.Scroll.Dispatcher.BeginInvoke(() => shownTab.Scroll.ScrollToVerticalOffset(shownTab.OlderHead.TranslatePoint(new Point(0, 0), view).Y - 8),
                        DispatcherPriority.Loaded);
                if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_LIVE_FINDS_MORE"), out var presses) && presses > 0 && _liveTabs.TryGetValue(run, out var tab))
                {
                    for (var p = 0; p < presses; p++) LoadOlderFinds(tab);
                    tab.Scroll.Dispatcher.BeginInvoke(() => tab.Scroll.ScrollToEnd(), DispatcherPriority.Loaded);
                    Log.Info($"Check run: Load more pressed {presses} times on \"{run.Spec.Name}\" ({tab.OlderGrid.Children.Count} of {tab.Older.Count} older finds drawn, {run.Found} found).");
                }
                return;
            }
            var l = listings[next++];
            // The travel line the service writes for a find when auto travel is off (LiveSearchService's ping handling), so the cards read as his do.
            var travel = l.HideoutToken.Length == 0 ? LiveSearchService.InPersonText(l) : "auto travel is off - press Travel to hideout";
            run.Found++;
            run.LastFound = DateTime.Now;
            var sw = Stopwatch.StartNew();
            ShowLiveHit(new LiveHit(run, l, DateTime.Now, travel), fixture: true);
            ShowLiveList();
            perFind.Add(sw.Elapsed.TotalMilliseconds);
            if (next == moreAt && _liveTabs.TryGetValue(run, out var halfway)) LoadOlderFinds(halfway);
        };
        timer.Start();
    }

    /// <summary>A find's travel line and button after his Travel click.</summary>
    void ShowLiveTravel(LiveHit hit)
    {
        if (_liveTabs.TryGetValue(hit.Run, out var t) && t.Shown.TryGetValue(hit, out var shown)) ShowTravelOn(hit, shown.Travel, shown.Button);
    }

    /// <summary>A find's button: Travel to hideout, Whisper (the site's Direct Whisper) or Copy whisper, as the listing has (ShowTravelOn).</summary>
    async Task LiveFindClickAsync(LiveHit hit)
    {
        if (_live is null) return;
        if (hit.CanCopyWhisper)
        {
            LiveCopyWhisper(hit);
            return;
        }
        var what = hit.CanWhisper ? "Whisper" : "Travel";
        try { await (hit.CanWhisper ? _live.WhisperNowAsync(hit) : _live.TravelNowAsync(hit)); }
        catch (Exception ex)
        {
            Log.Error("live search", $"{hit.Run.Spec.Name}: the {what} click failed", ex, new { listing = hit.Listing.Id, seller = hit.Listing.Account });
        }
        ShowLiveTravel(hit);
    }

    /// <summary>
    /// The Make offer box on an instant buyout find's card (D-95): an amount, a currency (D-96: exalted, divine, chaos and - while Settings' "Alchemy in
    /// offers" is on - alchemy; the listing's own currency first when it is one of them), Copy offer and Cancel. Nothing is ever sent by itself: only
    /// his Copy offer, and only with an amount above 0.
    /// CLAUDE-CHOICE(offer-copy-label): the box's send button reads "Copy offer", since the site cannot send an offer (the research: the whisper endpoint
    /// takes a token only) | IMPLIES: the button never says it sends; the card's line says "offer copied - paste it in the game's chat".
    /// CLAUDE-CHOICE(live-offer-check-hook): Claude's check runs only (TestMode) with POE2PT_LIVE_FINDS_OFFER=<amount>: each buyout find's box starts open
    /// with that amount typed, for the picture; nothing is copied or sent | IMPLIES: none in his app.
    /// </summary>
    Border MakeLiveOfferBox(LiveHit hit)
    {
        var l = hit.Listing;
        var alchemy = _e.Settings.AlchemyInOffers;
        var amount = new TextBox { Width = 70, Height = 26, Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 11 };
        var currency = new ComboBox { Width = 92, Height = 26, Margin = new Thickness(6, 0, 0, 0), FontSize = 11, ItemsSource = LiveSearchService.OfferCurrencies(alchemy) };
        currency.SelectedItem = LiveSearchService.OfferDefaultCurrency(l, alchemy);
        var send = new Button { Content = "Copy offer", MinHeight = 0, Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(6, 0, 0, 0), FontSize = 11, IsEnabled = false };
        var cancel = new Button { Content = "Cancel", MinHeight = 0, Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(6, 0, 0, 0), FontSize = 11 };
        var preview = LiveText("", 10.5, "OnSurfaceMuted", wrap: true);
        preview.Margin = new Thickness(0, 6, 0, 0);
        // The re-check's M3: with no character name the offer has no "@name" - the box says so plainly, and the preview with it.
        var noName = l.SellerCharacter.Length == 0;
        var note = LiveText((noName ? char.ToUpperInvariant(LiveSearchService.OfferNoCharacter[0]) + LiveSearchService.OfferNoCharacter[1..] + ". " : "") +
                            "The trade site cannot send an offer: Copy offer puts it on the clipboard for the game's chat." +
                            (l.SellerOnline ? "" : " The seller is offline: the offer may not reach them."), 10.5, l.SellerOnline && !noName ? "OnSurfaceFaint" : "VerdictEven", wrap: true);
        note.Margin = new Thickness(0, 4, 0, 0);
        var box = new Border
        {
            BorderBrush = LiveBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed,
            Child = new StackPanel
            {
                Children =
                {
                    LiveText("MAKE AN OFFER", 10, "OnSurfaceMuted", bold: true),
                    new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { amount, currency, send, cancel } },
                    preview, note,
                },
            },
        };
        void Show()
        {
            var ok = LiveSearchService.TryOfferAmount(amount.Text, out var a);
            send.IsEnabled = ok && currency.SelectedItem is string;
            preview.Text = ok && currency.SelectedItem is string c ? (noName ? "@<the seller's name> + " : "") + LiveSearchService.OfferText(l, a, c) : "Type an amount above 0.";
        }
        // Settings' "Alchemy in offers" is read each time the box opens: the list again, his currency kept while it is still in it.
        void Refill()
        {
            var on = _e.Settings.AlchemyInOffers;
            var had = currency.SelectedItem as string;
            currency.ItemsSource = LiveSearchService.OfferCurrencies(on);
            currency.SelectedItem = had is not null && LiveSearchService.OfferCurrencies(on).Contains(had) ? had : LiveSearchService.OfferDefaultCurrency(l, on);
        }
        box.IsVisibleChanged += (_, _) => { if (box.IsVisible) Refill(); };
        amount.TextChanged += (_, _) => Show();
        currency.SelectionChanged += (_, _) => Show();
        cancel.Click += (_, _) => box.Visibility = Visibility.Collapsed;
        send.Click += (_, _) =>
        {
            if (!LiveSearchService.TryOfferAmount(amount.Text, out var a) || currency.SelectedItem is not string c) return;
            string? error = null;
            try { global::System.Windows.Clipboard.SetText(LiveSearchService.OfferText(l, a, c)); }
            catch (Exception ex) { error = "the clipboard was busy (" + ex.Message.TrimEnd('.') + ")"; }
            _live?.NoteOffer(hit, error);
            if (error is null) box.Visibility = Visibility.Collapsed;
            ShowLiveTravel(hit);
        };
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_LIVE_FINDS_OFFER") is { Length: > 0 } typed)
        {
            amount.Text = typed;
            box.Visibility = Visibility.Visible;
        }
        Show();
        return box;
    }

    /// <summary>
    /// Copy whisper: an in person listing with no Direct Whisper token - its whisper text ("@Seller Hi, I would like to buy ...") to the clipboard, to
    /// paste in the game's chat.
    /// CLAUDE-CHOICE(copy-whisper-fallback): with no whisper token (signed out on the site, or a listing the site gives none for) the button copies the
    /// listing's whisper instead of being greyed | IMPLIES: he pastes it in the game himself; the app's own price check does not price it (a whisper has
    /// no "--------" line, so CopiedItemParser.LooksLikeItem drops it with no search - the command line's travel-check checks this).
    /// </summary>
    void LiveCopyWhisper(LiveHit hit)
    {
        string? error = null;
        try { global::System.Windows.Clipboard.SetText(hit.Listing.Whisper); }
        catch (Exception ex) { error = "the clipboard was busy (" + ex.Message.TrimEnd('.') + ")"; } // said under the seller's line (the fresh check's F3)
        _live?.NoteWhisperCopy(hit, error);
        ShowLiveTravel(hit);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo { public uint Size; public IntPtr Hwnd; public uint Flags; public uint Count; public uint Timeout; }
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);

    /// <summary>The window's taskbar button blinks three times (it does not take the keyboard from the game).</summary>
    void Flash()
    {
        var info = new FlashInfo { Hwnd = new WindowInteropHelper(this).Handle, Flags = 2 /* FLASHW_TRAY */, Count = 3 };
        info.Size = (uint)Marshal.SizeOf(info);
        FlashWindowEx(ref info);
    }

    void ShowLiveTab(LiveRun run)
    {
        if (_liveTabs.TryGetValue(run, out var t)) Pages.SelectedItem = t.Tab;
    }

    void RemoveLive(LiveRun run)
    {
        _live?.Remove(run);
        // CLAUDE-CHOICE(remove-live-keeps-kept): Remove on a live search's card takes away the live search only; a kept search of the same league and id
        // (kept before it was made live) stays, and its kept card shows again - his "until they clear it out" (12-07 06:2x UTC) | IMPLIES: a search made
        // on the page, made live and then removed is back among the kept cards until Clear or its ✕; a live search that was never kept (Paste link) is gone.
        ShowLiveList();
    }

    // ===================================================================================================================================================
    // Go live, Paste link, the price check's Go live
    // ===================================================================================================================================================

    /// <summary>
    /// Go live: the search open in the browser becomes a live search with its own tab (Dillon 12-06 01:18: "you can click live on it rather than having to
    /// paste in a live link"), with the Sellers and Price chosen above it. It takes the search's id, which is the search's filters as he set them in the
    /// browser (his 03:27 "Or is it just copying whatever I have inside of the web search that I have here?" - yes, VERIFIED by the lead). Its name: the
    /// search's own (auto name) or the one he gave with the pencil (the Name box is gone, his ITEM SEARCH notes 12-06).
    /// CLAUDE-CHOICE(go-live-restarts): Go live on a search already in the list starts it again if it was stopped, and shows its tab.
    /// </summary>
    async void LiveGoLive_Click(object sender, RoutedEventArgs args)
    {
        if (_live is null) return;
        var source = _browser?.CoreWebView2?.Source ?? _browser?.Source?.ToString();
        if (string.IsNullOrEmpty(source))
        {
            LiveAddNote.Text = "The browser is not running yet.";
            return;
        }
        if (_live.ParseSearch(source) is not { } search)
        {
            LiveAddNote.Text = "The page open on the right is not a trade search yet: set its filters and press Search there, then Create live search.";
            return;
        }
        if (_livePagePrice is not { } row) return;
        if (!ReadLivePrice(row, out var price, out var error))
        {
            LiveAddNote.Text = "Not made live: " + error;
            return;
        }
        var summary = LiveSummaryOf(search.Id);
        var name = RunOf(search)?.Spec.Name ?? PendingNameFor(_browser, search) ?? KeptNameOf(search) ?? (summary.Readable ? summary.Auto : "");
        var view = _browser; // the tab it was pressed on (he may click another while it is made)
        if (await MakeLiveAsync(search.League, search.Id, name, ChosenSellers(), SameLivePrice(price, summary.Price) ? null : price) is not { } run) return;
        if (view is null) return;
        _livePendingNames.Remove(view);
        // TM10: the tab it was pressed on is the search's tab from now on (new-search-tabs-kept). The fresh check's F1: the pressed tab is preferred over
        // any other showing the same search - a browser the search already had is let go (its tab is the pressed one now) when the pressed tab is a New
        // search tab, or the site's own page showing this very search; the site's own page itself is never adopted, so it never loses its tab.
        var draft = _draftBrowsers.FirstOrDefault(d => d.View == view);
        var pressedIsItsPage = draft is not null || (view == _siteBrowser && RunOf(BrowserSearchOf(view)) == run);
        if (pressedIsItsPage && _tabBrowsers.TryGetValue(run, out var other) && other.View != view)
            DropRunBrowser(run, other, "its search was made live on another tab, which is its tab now");
        if (draft is not null && !_tabBrowsers.ContainsKey(run))
        {
            AdoptLiveDraft(draft, run);
            // Sent to the search's own page when the sellers or the price made it a new search id.
            if (RunOf(BrowserSearchOf(draft.View)) != run && draft.View.CoreWebView2 is { } core) core.Navigate(SearchUrl(run.Spec.League, run.Spec.SearchId));
        }
        ShowBrowserPlace();
    }

    /// <summary>
    /// Create price monitor (TM11, Dillon 12-06 16:48: "a button that says create price monitor ... you should be able to do it from the item search
    /// page"): the Price monitor page's own way (MonitorFromOpenSearch) with this search's name; the note under the buttons says what was made and where.
    /// </summary>
    void LiveCreateMonitor_Click(object sender, RoutedEventArgs args)
    {
        var search = BrowserSearch();
        // The fresh check's F4: a search already monitored is said so, and is not started again (MonitorService.Add would restart a stopped one).
        if (search is { } open && _monitors?.Runs.FirstOrDefault(r => r.Spec.SearchId == open.Id && r.Spec.League == open.League) is { } had)
        {
            LiveAddNote.Text = $"Already a price monitor: \"{had.Spec.Name}\"{(had.Spec.On ? "" : " (stopped)")} - opened on the Price monitor page.";
            // T60 (Create price monitor opens it). CLAUDE-CHOICE(create-monitor-existing-shown): a search already monitored opens the page with that
            // monitor selected too, not started again | IMPLIES: the press always ends on the Price monitor page when there is a monitor of the search.
            ShowMonitorPage(had, $"\"{had.Spec.Name}\" is already a price monitor of that search{(had.Spec.On ? "" : " (stopped: Start it here)")}.");
            return;
        }
        var name = search is not { } s ? "" : RunOf(s)?.Spec.Name ?? PendingNameFor(_browser, s) ?? (LiveSummaryOf(s.Id) is { Readable: true } summary ? summary.Auto : "");
        var made = MonitorFromOpenSearch(name, keepNameBox: true);
        LiveAddNote.Text = made is { } run
            ? $"Price monitor \"{run.Spec.Name}\" is set up: it runs every {MinutesText(run.Spec.IntervalMinutes)} while the app is open - opened on the Price monitor page."
            : "No price monitor made: " + MonitorAddNote.Text;
        // T60: the Price monitor page comes up with the new monitor selected (AddMonitor selected it).
        // CLAUDE-CHOICE(create-monitor-refused-stays): when no monitor is made the Item search page stays, its note saying why | IMPLIES: the reason (the
        // browser's page is not a trade search yet) is read where it is put right.
        if (made is not null) ShowMonitorPage(made);
    }

    /// <summary>
    /// Paste link (a button beside Go live, his ITEM SEARCH notes 12-06): a trade search link or id from the clipboard, made live with the sellers chosen in
    /// the box, as Go live does (it was "Add link" with a box to paste into).
    /// CLAUDE-CHOICE(paste-link-price): a pasted search keeps its own price (the price row shows the browser's search, not the pasted one) and takes its
    /// auto name | IMPLIES: its price is changed on its own tab after.
    /// CLAUDE-CHOICE(add-link-starts): a pasted search already in the list starts again if it was stopped (as Go live).
    /// </summary>
    async void LiveAddLink_Click(object sender, RoutedEventArgs args)
    {
        if (_live is null) return;
        string text;
        try { text = global::System.Windows.Clipboard.ContainsText() ? global::System.Windows.Clipboard.GetText().Trim() : ""; }
        catch (Exception ex)
        {
            LiveAddNote.Text = "The clipboard could not be read: " + ex.Message;
            return;
        }
        if (_live.ParseSearch(text) is not { } search)
        {
            LiveAddNote.Text = "Copy a trade search link first (it looks like .../trade2/search/poe2/<league>/<id>) or a search id, then press Paste link.";
            return;
        }
        var summary = LiveSummaryOf(search.Id);
        await MakeLiveAsync(search.League, search.Id, summary.Readable ? summary.Auto : "", ChosenSellers(), null);
    }

    /// <summary>
    /// The sellers chosen in the setup's Sellers box: the site's status option ("available", "securable", "onlineleague"), or null for "As the search
    /// has it" (the box's first, its default).
    /// CLAUDE-CHOICE(sellers-box-kept): the box keeps his choice after a search is made live (it is not set back to "As the search has it").
    /// </summary>
    string? ChosenSellers() => (LiveSellersBox.SelectedItem as ComboBoxItem)?.Tag is string { Length: > 0 } option ? option : null;

    /// <summary>
    /// Go live from the price check (its agent calls this): a live search for that search - with the sellers in status as in the setup's Sellers box
    /// (the site's status option: "available", "securable", "onlineleague", "online", "any"; null or "" = as the search has it) - started, and its tab
    /// shown. A search already in the list starts again. Dillon 12-06 03:27: "doing like new item on price check and then just giving you the button to
    /// open it as like a live search might also work. That we don't have to have two different menus that do the live search."
    /// CLAUDE-CHOICE(from-price-check-failure): when it cannot be made live, the Item search page opens with the reason under Go live.
    /// CLAUDE-CHOICE(price-check-name-kept): the price check's name ("item - price") is kept as a name given to it, not an auto name | IMPLIES: its card
    /// shows the pencil; ticking auto name on it names it after its search.
    /// </summary>
    public void StartLiveFromSearch(string name, string league, string searchId, string? status = null) =>
        _ = StartLiveFromSearchAsync(name, league, searchId, string.IsNullOrWhiteSpace(status) ? null : status.Trim());

    async Task StartLiveFromSearchAsync(string name, string league, string searchId, string? status)
    {
        if (await MakeLiveAsync(league, searchId, name.Trim(), status, null) is null) Pages.SelectedItem = LivePage;
    }

    /// <summary>
    /// The one way a search is made live (Go live, Paste link, the price check): with sellers other than the search's own, the search is made again on the
    /// site for a new id first (LiveSearchService.AddAsync); with a price other than its own, the App makes it again with both (LiveRemakeAsync, one trade
    /// search); then it is started and its tab shown. Null, with the reason under Go live, when it is not.
    /// </summary>
    async Task<LiveRun?> MakeLiveAsync(string league, string searchId, string name, string? sellers, LivePrice? price)
    {
        if (_live is not { } live)
        {
            LiveAddNote.Text = "Item search is not running yet.";
            return null;
        }
        if (_liveAdding)
        {
            LiveAddNote.Text = "Still making the last search live - try again in a moment.";
            return null;
        }
        _liveAdding = true;
        try
        {
            var id = searchId;
            using var wait = new CancellationTokenSource(LiveRemakeWait);
            if (price is not null)
            {
                LiveAddNote.Text = "Making the search with the price you set (one trade search) ...";
                id = await LiveRemakeAsync(league, searchId, sellers, price, wait.Token);
                sellers = null;
            }
            else if (sellers is not null) LiveAddNote.Text = $"Checking the search's sellers (\"{LiveSearchService.SellersLabel(sellers)}\") ...";
            var run = await live.AddAsync(league, id, name, sellers, wait.Token);
            live.Start(run);
            LiveAddNote.Text = $"\"{run.Spec.Name}\" is started (sellers: {run.Sellers}; {LiveSummaryOf(run.Spec.SearchId).PriceText}); its tab is at the top, after Price monitor.";
            ShowLiveList();
            ShowLiveTab(run);
            return run;
        }
        catch (OperationCanceledException)
        {
            LiveAddNote.Text = "Not made live: " + LiveRemakeTimedOut + ".";
            Log.Warn($"Live search: making {searchId} live was given up after {LiveRemakeWait.TotalSeconds:0} s (the search limit).");
            return null;
        }
        catch (FormatException ex)
        {
            LiveAddNote.Text = $"Not made live: the sellers or the price cannot be set on this search - {ex.Message}. Choose \"As the search has it\" and leave the price as it shows to make it live as it is.";
            return null;
        }
        catch (Exception ex)
        {
            LiveAddNote.Text = "Not made live: the search with the sellers or price you chose failed - " + ex.Message;
            Log.Error("live search", "making a search live with the chosen sellers or price failed", ex, new { league, searchId, sellers, price = price?.ToString() });
            return null;
        }
        finally { _liveAdding = false; }
    }

    // ===================================================================================================================================================
    // The list's buttons and clicks
    // ===================================================================================================================================================

    /// <summary>The search a card's button belongs to (its card's), else the list's selected one.</summary>
    LiveRun? LiveRunFrom(object sender) =>
        ((sender as FrameworkElement)?.DataContext as LiveRunRow)?.Run ?? (LiveList.SelectedItem as LiveRunRow)?.Run;

    void LiveStart_Click(object sender, RoutedEventArgs args)
    {
        if (LiveRunFrom(sender) is { } run) _live?.Start(run);
    }

    void LiveStop_Click(object sender, RoutedEventArgs args)
    {
        if (LiveRunFrom(sender) is { } run) _live?.Stop(run);
    }

    void LiveRemove_Click(object sender, RoutedEventArgs args)
    {
        if (LiveRunFrom(sender) is { } run) RemoveLive(run);
    }

    /// <summary>The selected card's "Show its tab" (05).</summary>
    void LiveShowTab_Click(object sender, RoutedEventArgs args)
    {
        if (LiveRunFrom(sender) is { } run) ShowLiveTab(run);
    }

    // CLAUDE-CHOICE(list-double-click): a double click on a search in the page's list shows its tab.
    void LiveList_DoubleClick(object sender, MouseButtonEventArgs args)
    {
        // The fresh check's F4: a double click that starts on a card's button (✕, Open, Start, Remove ...) is that button's two presses, never also the card's.
        for (var d = args.OriginalSource as DependencyObject; d is not null && d != LiveList; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        if (LiveList.SelectedItem is LiveRunRow row) ShowLiveTab(row.Run);
    }

    /// <summary>
    /// A right click on a search in the list selects it and opens it in the page's browser on the right, at its trade site page (its league and id).
    /// Dillon 12-06 06:50: "when you're clicking on the different things in the live search, ideally that pulls up that search on the right. Like maybe we
    /// had a button to it, so it's not just like every time you click it, because you may want to do something with it, like start, stop, and remove it.
    /// Maybe it's like if you right click it, it like pulls that one up on the right." A left click still only selects it (for Start, Stop and Remove).
    /// </summary>
    void LiveList_RightClick(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(LiveList, source) is not ListBoxItem { DataContext: LiveRunRow row } item) return;
        item.IsSelected = true;
        // CLAUDE-CHOICE(right-click-leaves-expanded): in the expanded list (no browser on the page) a right click first brings the page back, so the search
        // shows | IMPLIES: the expanded list closes on a right click.
        if (_liveExpanded) LiveExpand_Click(sender, args);
        OpenSearchInBrowser(row.Run.Spec.League, row.Run.Spec.SearchId);
        args.Handled = true;
    }

    // ===================================================================================================================================================
    // Kept searches (T30) - Dillon 12-07 06:2x UTC: "To be honest with you, I think everything should get saved in this sort of like bottom item searches
    // section to be referenced later, because you may come back to it until they clear it out. So we'd also have to add like a clear button for it down
    // there." / "So maybe what we do is like on this search, there's a save button, and then it saves it to your searches. And then again, like maybe in
    // like the full screen for the searches, you can clear it."
    // Every trade search a browser on the page shows (its address: .../trade2/search/poe2/{league}/{id}) is kept in config/kept-searches.json
    // (KeptSearchStore) with its name and league; the price check's Save search keeps its search too. No request is made by any of it.
    // Since round 17 (T61) the kept cards are in the Search history at the top of the pane (MainWindow.SearchHistory.cs), by the day and the hour each
    // was kept or last run - the lead's reading of his "at the top of this item search pane, like a search history": the history holds the kept (not
    // live) searches; live searches stay in the Item searches list. That replaces CLAUDE-CHOICE(kept-in-one-list) (kept cards after the live ones in
    // one list). Each kept card keeps its look (a hollow dot, a "kept" chip, its ✕; selected, Open and Create live search); a kept search whose league
    // and id are a live search's is still not shown while that live search is in the list (remove-live-keeps-kept).
    // ===================================================================================================================================================

    /// <summary>The Item searches list's items: the live searches' cards (the kept ones are in the Search history since round 17).</summary>
    CompositeCollection LiveListItems() => _liveListItems ??= new CompositeCollection
    {
        new CollectionContainer { Collection = _liveRows },
    };

    /// <summary>The name he gave a kept search, or null (none kept, or named after what it searches).</summary>
    string? KeptNameOf((string League, string Id)? search) =>
        search is { } s && _kept?.Find(s.League, s.Id) is { Name.Length: > 0 } kept ? kept.Name : null;

    /// <summary>The search the price check's Open search is opening, and where it came from (the fresh check's F7): kept as from there, not "page".</summary>
    (string League, string Id, string From)? _keptNextFrom;

    /// <summary>
    /// A browser now shows a trade search: kept, with the name he typed with the pencil on that very search (else named after what it searches). A live
    /// search's own search is not kept again (it is in the list already).
    /// CLAUDE-CHOICE(kept-every-search-seen): every search id any browser on the page shows is kept - one he made with the site's Search, one opened from
    /// the price check (kept as from there), the Price monitor or a pasted link - not only those he pressed Search for | IMPLIES: each change of filters
    /// followed by the site's Search is one more card; a search opened to look at it is kept too.
    /// CLAUDE-CHOICE(kept-no-exchange): the site's Currency Exchange pages (.../trade2/exchange/...) are never kept - they are not item searches | IMPLIES:
    /// an exchange search he makes in the page's browser is not in Item searches.
    /// </summary>
    void KeepSeenSearch(WebView2 view) => KeepSeenAt(view, view.CoreWebView2?.Source ?? "");

    /// <summary>The address a browser shows now (its Source; a check run passes the addresses the site would show, T65's check line).</summary>
    void KeepSeenAt(WebView2 view, string source)
    {
        if (_kept is not { } store) return;
        if (source.Contains("/trade2/exchange/", StringComparison.OrdinalIgnoreCase)) return; // kept-no-exchange
        if (source.Length == 0 || _live?.ParseSearch(source) is not { } s || RunOf(s) is not null) return;
        // The fresh check's F2: a pending name goes only to the search it was typed on - never to the next searches made in that tab.
        var name = PendingNameFor(view, s) ?? "";
        var from = "page";
        // T65: the site's own id for the opened query is the same search (KeptSearchStore.SameSearch), so the store keeps it once (kept-same-query-is-one).
        if (_keptNextFrom is { } next && store.SameSearch(next.League, next.Id, s.League, s.Id))
        {
            from = next.From;
            _keptNextFrom = null;
        }
        store.Keep(s.League, s.Id, name, from, typed: name.Length > 0);
    }

    /// <summary>The price check's Open search: the search opened on the Item search page and, when it is kept, kept as from the price check (F7).</summary>
    public void OpenSearchFromPriceCheck(string league, string searchId, string from)
    {
        _keptNextFrom = (league, searchId, from);
        OpenSearchInBrowser(league, searchId);
    }

    /// <summary>
    /// How many kept cards the Search history draws before Load more, and how many each Load more adds.
    /// CLAUDE-CHOICE(kept-list-ceiling): the history draws at most 30 kept cards in its open hours (newest first), then a "Load more" button under it for
    /// the next 30; the file keeps every one, and Clear clears every one (the fresh check's F5, the remedy he asked for in T41). Round 17 changed what is
    /// counted: the cards of open hours only, folded ones draw none (SyncKeptRows, MainWindow.SearchHistory.cs) | IMPLIES: Expand all on a long history
    /// draws 30 cards and Load more under it; the history is back to 30 at a restart or a Clear.
    /// </summary>
    const int KeptPage = 30;
    int _keptDrawn = KeptPage;
    /// <summary>Kept searches not hidden behind a live one (what the history can show).</summary>
    int _keptNotLive;

    /// <summary>The list's Load more (kept-list-ceiling): 30 more kept cards.</summary>
    void LiveKeptMore_Click(object sender, RoutedEventArgs args)
    {
        _keptDrawn += KeptPage;
        ShowLiveList();
    }

    /// <summary>A kept search's card: its name (his, or what it searches), what it searches, its first stat line, its price and when it was kept.</summary>
    KeptSearchRow KeptRowOf(KeptSearch kept)
    {
        var s = LiveSummaryOf(kept.SearchId);
        var named = !string.IsNullOrEmpty(kept.Name); // F6: a hand-edited "name": null reads as no name
        var name = named ? kept.Name : s.Readable && s.Auto.Length > 0 ? s.Auto : "Search " + (kept.SearchId.Length > 10 ? kept.SearchId[..10] + "..." : kept.SearchId);
        static string At(DateTime utc) => utc.ToLocalTime() is var at && at.Date == DateTime.Today ? $"at {at:HH:mm}" : at.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
        // T61: a search run again since it was kept (opened from the history, or shown again) says both - the history files it by the run.
        var when = kept.WhenUtc > kept.KeptUtc.AddMinutes(1) ? $"run {At(kept.WhenUtc)}, kept {At(kept.KeptUtc)}" : $"kept {At(kept.KeptUtc)}";
        var from = kept.From switch { "price check" => " from the price check", "new item" => " from New item", "crafting bases" => " from Crafting bases", _ => "" };
        return new KeptSearchRow
        {
            Kept = kept,
            Name = name,
            Mark = named && kept.NameTyped ? "  ✎" : "", // save-search-name: ✎ only for a name he typed
            What = s.What,
            Stats = s.Stats.Count == 0 ? "" : _liveExpanded ? string.Join("  ·  ", s.Stats) : s.Stats[0] + (s.Stats.Count > 1 ? $"  ·  + {s.Stats.Count - 1} more" : ""),
            // CLAUDE-CHOICE(history-card-lines-narrow): a history card shows every stat line, one per row, in the page's narrow pane as in the full-page
            // view (before T88 the narrow pane showed the first and "+ n more") | IMPLIES: the narrow pane's cards are taller, fewer in view at once.
            StatRows = new LiveStatRows(s.Rows),
            StatsVisibility = s.Stats.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
            PriceInfo = $"{s.PriceText}  ·  {when}{from}",
            Tip = $"Kept, not live ({kept.League})\n{kept.Link}\nRight click, double click or Open shows it on the right; Create live search makes it live; ✕ takes it out.",
        };
    }

    /// <summary>What the Clear bar said last (a Clear done), until a search is kept again.</summary>
    string? _keptNote;
    /// <summary>When the Clear bar last changed what it offers (F1: a press within 0.5 s of that is not taken).</summary>
    DateTime _clearBarChangedUtc;
    string _clearBarShape = "";
    static readonly TimeSpan ClearBarSettle = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The bar under the list (the page and its full-screen view alike): how many are kept and Clear; after one press, the question, Clear them and
    /// Keep them.
    /// CLAUDE-CHOICE(kept-clear-asks): Clear asks once in the bar ("Clear the 6 kept searches? Live searches stay.") and takes out only the kept
    /// searches - every one in the file, those hidden behind a live search too (the question's count is the number it removes); live searches are
    /// never touched by it. Asking, "Keep them" takes the place where Clear was and "Clear them" sits to its left, and a press on the bar within 0.5 s
    /// of it changing is not taken (the fresh check's F1: a double click on Clear cleared without asking) | IMPLIES: clearing is two presses at least
    /// half a second apart, the second one place to the left.
    /// CLAUDE-CHOICE(kept-clear-bar-hidden-empty): the bar shows only while a search is kept (or kept-searches.json cannot be read, or just after a
    /// Clear) | IMPLIES: an empty list has no Clear button.
    /// </summary>
    void ShowKeptClearBar(KeptSearchStore store)
    {
        var all = store.Searches.Count;
        var hidden = all - _keptNotLive;
        if (all > 0) _keptNote = null;
        if (all == 0) _liveClearAsking = false;
        var mistake = store.LoadError;
        var bar = all > 0 || mistake is not null || _keptNote is not null;
        var shape = $"{bar}|{all > 0}|{_liveClearAsking}";
        if (shape != _clearBarShape)
        {
            _clearBarShape = shape;
            _clearBarChangedUtc = DateTime.UtcNow;
        }
        LiveClearBar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        LiveClearButton.Visibility = all > 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveClearKeepButton.Visibility = _liveClearAsking ? Visibility.Visible : Visibility.Collapsed;
        LiveClearButton.Content = _liveClearAsking ? "Clear them" : "Clear";
        LiveClearButton.Foreground = LiveBrush(_liveClearAsking ? "VerdictWorse" : "OnSurface");
        var searches = all == 1 ? "search" : "searches";
        var alsoLive = hidden > 0 ? $" ({hidden} of them also live: only the kept {(hidden == 1 ? "copy goes" : "copies go")})" : "";
        LiveClearText.Foreground = LiveBrush(mistake is not null ? "VerdictWorse" : _liveClearAsking ? "OnSurface" : "OnSurfaceMuted");
        LiveClearText.Text = mistake is not null ? $"kept-searches.json cannot be read: {mistake} - correct it and restart; until then nothing kept is written to it."
            : _liveClearAsking ? $"Clear the {all} kept {searches}?{alsoLive} Live searches stay."
            : all > 0 ? $"{all} kept {searches} (not live){alsoLive} - Clear takes them out; live searches stay."
            : _keptNote ?? "";
    }

    bool ClearBarJustChanged() => DateTime.UtcNow - _clearBarChangedUtc < ClearBarSettle;

    /// <summary>Clear under the list: the first press asks (kept-clear-asks), the second takes out every kept search.</summary>
    void LiveClear_Click(object sender, RoutedEventArgs args)
    {
        if (_kept is not { } store || ClearBarJustChanged()) return;
        if (!_liveClearAsking)
        {
            _liveClearAsking = true;
            ShowLiveList();
            return;
        }
        _liveClearAsking = false;
        var n = store.Clear();
        _keptDrawn = KeptPage;
        _keptNote = $"{n} kept {(n == 1 ? "search" : "searches")} cleared; live searches stay.";
        ShowLiveList();
    }

    void LiveClearKeep_Click(object sender, RoutedEventArgs args)
    {
        if (ClearBarJustChanged()) return;
        _liveClearAsking = false;
        ShowLiveList();
    }

    /// <summary>The kept search a card's button belongs to (its card's), else the list's selected one.</summary>
    KeptSearch? KeptFrom(object sender) =>
        ((sender as FrameworkElement)?.DataContext as KeptSearchRow)?.Kept ?? (LiveHistoryList.SelectedItem as KeptSearchRow)?.Kept;

    /// <summary>F4: a second press of a kept card's ✕ or Open within this is not taken (a double click is one press).</summary>
    static readonly TimeSpan KeptPressGap = TimeSpan.FromSeconds(1);
    DateTime _keptForgetUtc, _keptOpenUtc;
    /// <summary>F4: the kept search the trade site's page is loading (Open does nothing more for it until the page has loaded, or 20 s).</summary>
    (string League, string Id, DateTime At)? _keptOpening;

    /// <summary>
    /// A kept search on the right, in a tab of its own; the full-screen list gives the page back first, as a right click does. Each load runs the site's
    /// own search, so a search a tab already shows is only brought on screen, and one still opening is not asked again.
    /// T62 - Dillon 12-07 15:48 UTC: "when I open a new, it's like a thing in the search history, it just replaces the tab that I already have up on the
    /// right here. It should just make a new tab so you can tab between them." (It loaded the trade site's own page, the tab he had up.)
    /// CLAUDE-CHOICE(history-open-new-tab): a kept search opens in a New search tab of its own (a ✕ closes it, as New search's tabs); a search a tab
    /// already shows - the trade site's own page or a tab opened before, the same query under another id too - is only brought on screen | IMPLIES:
    /// opening the same search twice gives one tab; each tab opened from the history holds a trade site page (likely 100-200 MB) until it is closed:
    /// its ✕, 60 s unseen or past the 4 kept unseen (history-tab-keeps-as-saved, the fresh check's F3), or made live with Create live search.
    /// </summary>
    void OpenKept(KeptSearch kept)
    {
        if (_liveExpanded) LiveExpand_Click(this, new RoutedEventArgs());
        // T61: run now, so the history files it at this hour (KeptSearchStore.Touch), its day and hour opened (history-open-shows-it).
        if (_kept is { } store && store.Searches.Contains(kept))
        {
            store.Touch(kept);
            ShowInHistory(kept);
        }
        if (RunOf((kept.League, kept.SearchId)) is not null)
        {
            OpenSearchInBrowser(kept.League, kept.SearchId); // a live search: its own tab
            return;
        }
        Pages.SelectedItem = LivePage;
        if (TabShowing(kept.League, kept.SearchId) is { } shown)
        {
            ShowBrowser(shown);
            return;
        }
        if (_keptOpening is { } loading && loading.League == kept.League && loading.Id == kept.SearchId && DateTime.UtcNow - loading.At < TimeSpan.FromSeconds(20)) return;
        _keptOpening = (kept.League, kept.SearchId, DateTime.UtcNow);
        _ = OpenNewSearchTabAsync(kept.League, kept.SearchId);
    }

    void KeptOpen_Click(object sender, RoutedEventArgs args)
    {
        args.Handled = true;
        if (DateTime.UtcNow - _keptOpenUtc < KeptPressGap) return;
        _keptOpenUtc = DateTime.UtcNow;
        if (KeptFrom(sender) is { } kept) OpenKept(kept);
    }

    /// <summary>
    /// A kept card's Create live search: made live as the page's Create live search does (MakeLiveAsync), with its name.
    /// CLAUDE-CHOICE(kept-make-live-sellers): with the Sellers box above (as Paste link) and the search's own price | IMPLIES: "As the search has it" keeps
    /// the same search id (its kept card then hides behind the live one); another choice makes a new search id on the site (one trade search).
    /// </summary>
    async void KeptMakeLive_Click(object sender, RoutedEventArgs args)
    {
        if (KeptFrom(sender) is not { } kept) return;
        if (_liveExpanded) LiveExpand_Click(this, new RoutedEventArgs()); // its note shows under Create live search on the page
        var s = LiveSummaryOf(kept.SearchId);
        await MakeLiveAsync(kept.League, kept.SearchId, !string.IsNullOrEmpty(kept.Name) ? kept.Name : s.Readable ? s.Auto : "", ChosenSellers(), null);
    }

    /// <summary>A kept card's ✕: that one search taken out (its own card's only - never the selected card's).</summary>
    void KeptForget_Click(object sender, RoutedEventArgs args)
    {
        args.Handled = true;
        if (DateTime.UtcNow - _keptForgetUtc < KeptPressGap) return;
        _keptForgetUtc = DateTime.UtcNow;
        if ((sender as FrameworkElement)?.DataContext is KeptSearchRow { Kept: var kept }) _kept?.Forget(kept);
    }

    /// <summary>The search is in Item searches (kept, or a live search).</summary>
    public bool IsSearchInItemSearches(string league, string searchId) =>
        _kept?.Find(league, searchId) is not null || RunOf((league, searchId)) is not null;

    /// <summary>
    /// THE HOOK for other pages (the price check's Save search; T-J's New item): a trade search kept in Item searches, not live, with a name ("" = named
    /// after what it searches; a name given here is the app's, shown without ✎) and where it came from ("price check", "new item"). Returns the line to
    /// show by the button. No request is made.
    /// </summary>
    public string SaveSearchToItemSearches(string league, string searchId, string name, string from = "price check")
    {
        if (_kept is not { } store) return "Not saved: Item search is not running yet.";
        if (store.Keep(league, searchId, name.Trim(), from) is null) return "Not saved: this price has no trade search.";
        return store.LoadError is not null ? "Saved to Item searches until the app closes (kept-searches.json cannot be read, so it is not written)."
            : "Saved to Search history (at the top of the Item search page).";
    }

    /// <summary>The price check's Save buttons drawn, so each says again whether its search is in Item searches when the list changes (F7).</summary>
    readonly List<WeakReference<Button>> _saveButtons = [];
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, SaveButtonOf> _saveButtonOf = new();
    sealed record SaveButtonOf(TextBlock Label, string League, string Id, bool Small);

    /// <summary>A Save button drawn by the price check: shown as saved or not now, and again whenever the Item searches list changes.</summary>
    public void TrackSaveButton(Button button, TextBlock label, string league, string searchId, bool small)
    {
        _saveButtonOf.AddOrUpdate(button, new SaveButtonOf(label, league, searchId, small));
        _saveButtons.RemoveAll(w => !w.TryGetTarget(out _));
        if (_saveButtons.Count > 60) _saveButtons.RemoveRange(0, _saveButtons.Count - 60); // the price block is drawn again often; the old ones are gone from the page
        _saveButtons.Add(new WeakReference<Button>(button));
        ShowSaveButton(button);
    }

    void ShowSaveButton(Button button)
    {
        if (!_saveButtonOf.TryGetValue(button, out var of)) return;
        var saved = IsSearchInItemSearches(of.League, of.Id);
        of.Label.Text = saved ? "Saved ✓" : of.Small ? "Save" : "Save search";
        button.ToolTip = saved ? "This search is in Item search's Search history (or its live searches)."
            : "Keeps this price's search in Search history on the Item search page (not live), to come back to until you clear it.";
    }

    void RefreshSaveButtons()
    {
        foreach (var w in _saveButtons)
            if (w.TryGetTarget(out var button)) ShowSaveButton(button);
    }

    // CLAUDE-CHOICE(kept-check-hook): Claude's check runs only (TestMode) - POE2PT_KEPT_VIEW=select selects the first kept card (its buttons shown);
    // =expanded opens the list's full-screen view; =expanded-ask / =ask also press its Clear once (the question shown, nothing cleared; a check run's
    // store never writes); POE2PT_KEPT_TIMING=1 times a load of the kept file, a keep and the list's refresh and logs them | IMPLIES: none in his app
    // (TestMode only).
    void ShowKeptForCheck()
    {
        if (!TestMode) return;
        if (Environment.GetEnvironmentVariable("POE2PT_KEPT_TIMING") == "1" && _kept is { } store)
        {
            var sw = Stopwatch.StartNew();
            var probe = new KeptSearchStore { SaveChanges = false };
            probe.Load();
            var load = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            ShowLiveList();
            var refresh = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            for (var i = 0; i < 10; i++) ShowLiveList();
            var refreshAgain = sw.Elapsed.TotalMilliseconds / 10;
            sw.Restart();
            store.Keep(_e.Settings.League, "timing-check-" + Guid.NewGuid().ToString("N"), "", "page"); // a check run's store writes nothing
            ShowLiveList();
            var keep = sw.Elapsed.TotalMilliseconds;
            Log.Info($"Check run: kept timing - {probe.Searches.Count} kept: the file read {load:0.0} ms; the list's first refresh {refresh:0.0} ms, then " +
                     $"{refreshAgain:0.0} ms each (10); a keep and its refresh {keep:0.0} ms; {_keptRows.Count} kept cards drawn.");
        }
        if (Environment.GetEnvironmentVariable("POE2PT_KEPT_VIEW") is not { Length: > 0 } view) return;
        if (view.StartsWith("expanded", StringComparison.Ordinal) && !_liveExpanded) LiveExpand_Click(this, new RoutedEventArgs());
        if (view.EndsWith("ask", StringComparison.Ordinal) && _keptNotLive > 0) _liveClearAsking = true;
        // Round 17: the kept cards are in the Search history, folded at the start - "select" opens every day and hour first, so there is a card to pick.
        if (view == "select") _historyOpen.UnionWith(_historyKeys.SelectMany(d => d.Hours.Prepend(d.Day)));
        ShowLiveList();
        if (view == "select" && _keptRows.Count > 0)
        {
            LiveHistoryList.SelectedItem = _keptRows[0];
            LiveHistoryList.ScrollIntoView(_keptRows[0]);
        }
        if (view.StartsWith("expanded", StringComparison.Ordinal))
            Dispatcher.BeginInvoke(() => (VisualTreeHelper.GetChildrenCount(LiveList) > 0 ? FindScroll(LiveList) : null)?.ScrollToEnd(), DispatcherPriority.Loaded);
        Log.Info($"Check run: POE2PT_KEPT_VIEW={view} ({_keptRows.Count} kept cards drawn of {_keptNotLive}, {_liveRows.Count} live).");

        static ScrollViewer? FindScroll(DependencyObject d)
        {
            if (d is ScrollViewer sv) return sv;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (FindScroll(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
            return null;
        }
    }
}
