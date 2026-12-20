using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.Monitoring;

namespace PoE2PriceTool.App;

/// <summary>
/// The Price monitor's market movement (T50 + T51) - Dillon 12-07 07:35 UTC: "It should say relisted lower as an icon like it says sold then if it
/// disappears it says what it finally sold for. Again then in header some indication how market is moving"; 07:41: "if someone listed it higher ...
/// then I want the card to say like plus 10 as well ... or you can see like minus 20, and then it has like the little relisted lower, and then the
/// overall metric should be telling you like the trend for it across the board" / "Then we compare it to the original price ... Maybe we should track to
/// how many times they've relisted it. So like relisted 3 times. And then the change. Maybe if you click it, it will show you the full history sort of
/// thing." / "When I say full history, I mean specifically the full history for that item since we started tracking it."
/// This file: a card's history (shown in the card on a click), the header's trend line, the lowered cards' colours, and Claude's checks of them.
/// </summary>
public partial class MainWindow
{
    // ---------- the lowered cards' colours ----------

    /// <summary>
    /// CLAUDE-CHOICE(monitor-lowered-colour): a lowered price's pill and card are the design's teal (AccentTeal), at the same see-through steps as the
    /// raised card's amber (pill 15% / 40%, card 5% / 50% - monitor-local-brushes), made here from the token's colour rather than added to
    /// MainWindow.xaml's page brushes | IMPLIES: lowered reads teal, raised amber, sold green; the header's trend arrows use the same two colours (down
    /// teal, up amber); a change to AccentTealColor in Tokens.xaml reaches them.
    /// </summary>
    Brush MonLowered(byte alpha)
    {
        var teal = (Color)FindResource("AccentTealColor");
        var b = new SolidColorBrush(Color.FromArgb(alpha, teal.R, teal.G, teal.B));
        b.Freeze();
        return b;
    }

    /// <summary>A change's colour: down teal, up amber (VerdictEven), none muted - monitor-lowered-colour.</summary>
    Brush MonMoveBrush(double change) => change < 0 ? MonBrush("AccentTeal") : change > 0 ? MonBrush("VerdictEven") : MonBrush("OnSurfaceMuted");

    /// <summary>"+10 div", "-20 div" (his "plus 10" / "minus 20"), in the listing's own currency's short word; "no change" at 0.</summary>
    static string MonSigned(double amount, string currency)
    {
        var shown = MonitorService.Num(Math.Abs(amount));
        if (shown == "0") return "no change";
        return (amount > 0 ? "+" : "-") + shown + " " + PoE2PriceTool.Pricing.CurrencyRates.Word(currency);
    }

    /// <summary>"+8.3%", "-1.2%".</summary>
    static string MonPct(double percent) => percent.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>A step's price as a card writes it ("250 div").</summary>
    static string MonStepPrice(MonitorStep s) => s.Amount is { } a ? $"{MonitorService.Num(a)} {PoE2PriceTool.Pricing.CurrencyRates.Word(s.Currency)}" : "no price";

    /// <summary>"relisted 3 times".</summary>
    static string MonRelistedTimes(int n) => $"relisted {n} time{(n == 1 ? "" : "s")}";

    /// <summary>
    /// A change's pill word. CLAUDE-CHOICE(raised-pill-word), widened to the lower side as the brief names it: "relisted lower" when its listing id is
    /// new, "repriced lower" when it kept it; "relisted higher" / "repriced higher" the same | IMPLIES: the pill tells whether the seller made a new
    /// listing. Every listing is read again each run (T52, 12-07: his three tests showed a price change - and a listing taken out of a public tab and
    /// put back - keeps its id, which his T15 pick (b) never read), so his 600 -> 500 on the same listing shows as "repriced lower" at the next run. In
    /// runs recorded under T15 (b) (12-06 to 12-07) a price changed on a kept id was not seen, so their cards show it only from T52 on.
    /// </summary>
    static string MonChangeWord(bool lower, bool sameId) => (sameId ? "repriced " : "relisted ") + (lower ? "lower" : "higher");

    // ---------- a card's history, in the card ----------

    /// <summary>
    /// The tracks whose cards show their history, by MonitorTrack.Identity - kept across the page's redraws (a run's progress redraws it), so an open
    /// history stays open until it is clicked again.
    /// </summary>
    readonly HashSet<string> _monitorOpenHistories = [];

    /// <summary>
    /// A card's history in place of its item (rows 2 to 4 of MonitorCard): every price the listing was seen at since the monitor first saw it, oldest
    /// first, each with its run's time, its change and whether its listing id was new; then how it ends (gone, or still listed).
    /// CLAUDE-CHOICE(monitor-history-view): a click on a card turns that card to its history and a second click turns it back; the card keeps its pill,
    /// its name and its prices above it | IMPLIES: no pop-up and no new window (the UI rules: a pop-up is for a choice; this is information), several
    /// cards can show their history at once, and an open one stays open when the page is drawn again.
    /// </summary>
    FrameworkElement MonHistoryView(MonitorTrack t, DateTime? goneBy, bool sold = false)
    {
        var muted = MonBrush("OnSurfaceMuted");
        var faint = MonBrush("OnSurfaceFaint");
        var outline = MonBrush("Outline");
        var panel = new DockPanel();
        var last = t.Steps[^1];
        var heading = MonText($"HISTORY SINCE FIRST SEEN  ·  {MonRelistedTimes(t.Changes).ToUpperInvariant()}", 10, muted, FontWeights.Medium, new Thickness(4, 0, 4, 3));
        heading.TextWrapping = TextWrapping.NoWrap;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        var foot = MonText("Click the card again for the item.", 10.5, faint, margin: new Thickness(4, 4, 4, 0));
        DockPanel.SetDock(foot, Dock.Bottom);
        panel.Children.Add(foot);

        // A row: the run's time, the price and its change on one line; what happened, small, under them (the card is about 300 px wide).
        var rows = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        void Row(string when, string price, Brush priceBrush, string change, Brush changeBrush, string what, Brush whatBrush)
        {
            var top = new DockPanel();
            var time = MonText(when, 12, muted, margin: new Thickness(0, 0, 10, 0));
            time.TextWrapping = TextWrapping.NoWrap;
            time.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(time, Dock.Left);
            top.Children.Add(time);
            if (change.Length > 0)
            {
                var moved = MonText(change, 12, changeBrush, FontWeights.SemiBold, new Thickness(8, 0, 0, 0));
                moved.TextWrapping = TextWrapping.NoWrap;
                moved.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(moved, Dock.Right);
                top.Children.Add(moved);
            }
            var amount = MonText(price, 13, priceBrush, FontWeights.SemiBold);
            amount.TextWrapping = TextWrapping.NoWrap;
            amount.TextTrimming = TextTrimming.CharacterEllipsis;
            top.Children.Add(amount);
            var words = MonText(what, 10.5, whatBrush, margin: new Thickness(0, 1, 0, 0));
            rows.Children.Add(new Border
            {
                BorderBrush = outline, BorderThickness = new Thickness(0, rows.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(10, 4, 10, 4),
                Child = new StackPanel { Children = { top, words } },
            });
        }
        MonitorStep? before = null;
        foreach (var s in t.Steps)
        {
            if (before is null) Row(MonWhenDated(s.Time), MonStepPrice(s), ListedBrush(s.Currency), "", muted, "first seen", faint);
            else
            {
                var lower = s.Kind == MonitorComparison.Dropped;
                var change = s.Amount is { } a && before.Amount is { } b && string.Equals(s.Currency, before.Currency, StringComparison.OrdinalIgnoreCase)
                    ? MonSigned(a - b, s.Currency) : "";
                Row(MonWhenDated(s.Time), MonStepPrice(s), ListedBrush(s.Currency), change, MonMoveBrush(lower ? -1 : 1),
                    $"{MonChangeWord(lower, s.SameId)}  ·  {(s.SameId ? "same" : "new")} listing id", muted);
            }
            before = s;
        }
        // T78: "sold" only once it stayed away 6 hours (the card says which); before that it is gone, not counted.
        if (goneBy is { } gone)
            Row(MonWhenDated(gone), MonStepPrice(last), sold ? MonBrush("VerdictBetter") : ListedBrush(last.Currency), "", muted,
                sold ? "gone, stayed away 6 h: counted as sold at its last price" : "gone: not counted as sold until it stays away 6 h", muted);
        else Row(MonWhenDated(t.LastSeen), t.LastAmount is { } now ? $"{MonitorService.Num(now)} {PoE2PriceTool.Pricing.CurrencyRates.Word(t.LastCurrency)}" : "no price",
            ListedBrush(t.LastCurrency), "", muted, t.GoneAt is null ? "still listed (the latest run that saw it)" : "the last run that saw it", faint);
        panel.Children.Add(new Border
        {
            BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), Child = rows,
            VerticalAlignment = VerticalAlignment.Top,
        });
        return panel;
    }

    // ---------- the header's trend ----------

    /// <summary>The header's trend line, put under the header's line of run times the first time it is drawn (monitor-trend-line).</summary>
    TextBlock? _monitorHeadTrend;
    /// <summary>The trend the header shows now (the check reads it).</summary>
    MonitorTrend? _monitorTrendShown;

    /// <summary>
    /// The header's trend - his 07:35 "in header some indication how market is moving" and 07:41 "the percentage it's fallen since the monitor started.
    /// And then the percentage per hour. Or maybe percentage per read": an arrow and a percent for the listed prices since the monitor started, the same
    /// for the latest read against the read before (per hour in the tooltip), and the sold figures' direction once enough have sold
    /// (MonitorHistory.Trend; monitor-trend-basis, monitor-sold-trend-enough).
    /// CLAUDE-CHOICE(monitor-trend-line): one line of its own under the header's line of run times (made here and put under it, so MainWindow.xaml is
    /// not touched), arrows in the change colours (monitor-lowered-colour), the figures' workings in its tooltip | IMPLIES: the header is one line taller.
    /// </summary>
    void ShowMonitorTrend(MonitorRun? r)
    {
        if (_monitorHeadTrend is null)
        {
            _monitorHeadTrend = new TextBlock
            {
                FontSize = (double)FindResource("LabelMd"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0),
                Foreground = MonBrush("OnSurfaceMuted"),
            };
            if (MonitorHeadSub.Parent is Panel parent) parent.Children.Insert(parent.Children.IndexOf(MonitorHeadSub) + 1, _monitorHeadTrend);
        }
        var line = _monitorHeadTrend;
        line.Inlines.Clear();
        line.ToolTip = null;
        _monitorTrendShown = null;
        var trend = r is { HistoryLoaded: true } ? r.History.Trend() : null;
        line.Visibility = r is null ? Visibility.Collapsed : Visibility.Visible;
        if (r is null) return;
        var muted = MonBrush("OnSurfaceMuted");
        var faint = MonBrush("OnSurfaceFaint");
        void Add(string text, Brush brush, bool strong = false) =>
            line.Inlines.Add(new System.Windows.Documents.Run(text) { Foreground = brush, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal });
        if (trend is null)
        {
            Add(r.HistoryLoaded ? "Market: shows after the first run" : "Market: reading its record ...", faint);
            return;
        }
        _monitorTrendShown = trend;
        var word = PoE2PriceTool.Pricing.CurrencyRates.Word(trend.Currency);
        void Move(double? pct, string after)
        {
            if (pct is not { } p) return;
            Add(p < -0.05 ? "▼ " : p > 0.05 ? "▲ " : "", MonMoveBrush(Math.Abs(p) <= 0.05 ? 0 : p), true);
            // The arrow says the direction, so the figure after it has no sign ("▼ 7.5%").
            Add(Math.Abs(p).ToString("0.0", CultureInfo.InvariantCulture) + "%", MonMoveBrush(Math.Abs(p) <= 0.05 ? 0 : p), true);
            Add(after, muted);
        }
        Add($"Listed in {word}  ", muted);
        if (trend.CountNow < MonitorTrend.MinListings) Add($"too few listed in {word} for a trend ({trend.CountNow}, {MonitorTrend.MinListings} needed)", faint);
        else if (trend.SinceStart is null) Add("the trend shows from the next run", faint);
        else
        {
            Move(trend.SinceStart, " since it started");
            if (trend.PerRead is not null)
            {
                Add("  ·  ", faint);
                Move(trend.PerRead, " per read");
            }
        }
        Add("  ·  ", faint);
        if (trend.SoldChange is { } sold)
        {
            Add("sold ", muted);
            Move(sold, "");
        }
        else Add($"sold: its direction after {MonitorHistory.SoldTrendMin} sales in {word} ({trend.Sold} so far)", faint);

        string Fig(double v) => $"{MonitorService.Num(v)} {word}";
        var tip = new List<string>
        {
            $"Listed prices: the median of the listings priced in {word} among the cheapest the run returns ({trend.CountNow} now; listings in other currencies are left out).",
            $"Now {Fig(trend.MedianNow)} ({MonWhenDated(trend.TimeNow)}); at the first run, {MonWhenDated(trend.StartTime)}, {Fig(trend.MedianStart)}" +
            (trend.SinceStart is { } s0 ? $": {MonPct(s0)} since it started." : "."),
        };
        if (trend.PerRead is { } pr && trend.PreviousTime is { } pt && trend.MedianPrevious is { } mp)
            tip.Add($"Per read: against the run before, {MonWhenDated(pt)} ({Fig(mp)}): {MonPct(pr)}" +
                    (trend.PerHour is { } ph ? $"; {MonPct(ph)} an hour."
                        : $"; no per-hour figure: the two runs are under {MonitorTrend.PerHourMinGapMinutes:0} minutes apart."));
        tip.Add($"Percents show only when both runs compared have {MonitorTrend.MinListings} or more listings in {word}.");
        tip.Add(trend.SoldChange is { } sc
            ? $"Sold: the newer {trend.Sold / 2} sales in {word} sold at a median of {Fig(trend.SoldNewer!.Value)}, the older {trend.Sold / 2} at {Fig(trend.SoldOlder!.Value)}: {MonPct(sc)} ({trend.Sold} sold in {word})."
            : $"Sold: the direction shows once {MonitorHistory.SoldTrendMin} have sold in {word} ({trend.Sold} so far).");
        tip.Add($"Relistings: of the {trend.ListedTracked} listings in the latest run, {trend.ListedLower} are listed below and {trend.ListedHigher} above the price they were first seen at.");
        tip.Add("Every listing is read again at each run, so a price changed on the same listing shows at the next run (\"repriced\"); one a run could not read counts at its last read price.");
        line.ToolTip = string.Join("\n", tip);
    }

    // ---------- Claude's checks (TestMode only) ----------

    /// <summary>One card's figures as drawn: its seller, pill, price, change against its first price, relist count and history rows - the check reads them.</summary>
    sealed record MonCardFigures(string Seller, string Pill, string Price, double? Change, string Currency, int Relists, int HistoryRows);

    /// <summary>The figures of the cards drawn last (filled while the cards are made; Claude's checks read them).</summary>
    readonly List<MonCardFigures> _monitorCardFigures = [];
    /// <summary>The sold figures drawn last, in one line (T78; Claude's checks read it).</summary>
    string _monitorSoldFigures = "";
    bool _monitorMoveChecked;

    /// <summary>
    /// CLAUDE-CHOICE(monitor-move-check-hook): Claude's check runs only (TestMode) - POE2PT_MONITOR_MOVE_EXPECT=&lt;json&gt; compares the cards and the
    /// header the page drew for the chosen monitor (once, the first drawing after its record is read) with the figures a node script worked out from the
    /// fixture apart from the app: one "MOVE CHECK" line per card (pill, price, change against its first price, relist count, history rows) and one for
    /// the header (since it started, per read, per hour, sold), each SAME or DIFFERENT | IMPLIES: the player's app never has TestMode.
    /// </summary>
    void MonitorMoveCheck(MonitorRun r)
    {
        if (!TestMode || _monitorMoveChecked || !r.HistoryLoaded || Environment.GetEnvironmentVariable("POE2PT_MONITOR_MOVE_EXPECT") is not { Length: > 0 } path) return;
        _monitorMoveChecked = true;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            int same = 0, different = 0;
            void Say(string what, bool ok, string app, string expected)
            {
                if (ok) same++;
                else different++;
                Log.Info($"MOVE CHECK {what}: app {app}  |  expected {expected}  ->  {(ok ? "SAME" : "DIFFERENT")}");
            }
            static bool Near(double? a, double? b) => a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 1e-6;
            static double? Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static string Show(double? v) => v is { } x ? x.ToString("0.######", CultureInfo.InvariantCulture) : "none";
            foreach (var want in root.GetProperty("cards").EnumerateArray())
            {
                var seller = Str(want, "seller");
                var expected = $"pill \"{Str(want, "pill")}\", price \"{Str(want, "price")}\", change {Show(Num(want, "change"))} {Str(want, "currency")}, relisted {Show(Num(want, "relists"))}, history rows {Show(Num(want, "historyRows"))}";
                if (_monitorCardFigures.FirstOrDefault(f => f.Seller == seller) is not { } got)
                {
                    Say($"card {seller}", false, "no card drawn", expected);
                    continue;
                }
                var app = $"pill \"{got.Pill}\", price \"{got.Price}\", change {Show(got.Change)} {got.Currency}, relisted {got.Relists}, history rows {got.HistoryRows}";
                var ok = got.Pill == Str(want, "pill") && got.Price == Str(want, "price") && Near(got.Change, Num(want, "change"))
                         && (got.Change is null || got.Currency == Str(want, "currency")) && got.Relists == (int)(Num(want, "relists") ?? -1)
                         && got.HistoryRows == (int)(Num(want, "historyRows") ?? -1);
                Say($"card {seller}", ok, app, expected);
            }
            var cardsWanted = root.GetProperty("cards").GetArrayLength();
            Say("cards drawn", _monitorCardFigures.Count == (int)(Num(root, "cardCount") ?? -1), $"{_monitorCardFigures.Count} cards", $"{Show(Num(root, "cardCount"))} cards ({cardsWanted} checked one by one)");
            var h = root.GetProperty("header");
            var t = _monitorTrendShown;
            var appHead = t is null ? "no trend"
                : $"{t.Currency}: since it started {Show(t.SinceStart)}, per read {Show(t.PerRead)}, per hour {Show(t.PerHour)}, sold {Show(t.SoldChange)} ({t.Sold} sold), listed {t.ListedTracked} tracked / {t.ListedLower} lower / {t.ListedHigher} higher";
            var wantHead = $"{Str(h, "currency")}: since it started {Show(Num(h, "sinceStart"))}, per read {Show(Num(h, "perRead"))}, per hour {Show(Num(h, "perHour"))}, sold {Show(Num(h, "sold"))} ({Show(Num(h, "soldCount"))} sold), listed {Show(Num(h, "tracked"))} tracked / {Show(Num(h, "lower"))} lower / {Show(Num(h, "higher"))} higher";
            var headOk = t is not null && t.Currency == Str(h, "currency") && Near(t.SinceStart, Num(h, "sinceStart")) && Near(t.PerRead, Num(h, "perRead"))
                         && Near(t.PerHour, Num(h, "perHour")) && Near(t.SoldChange, Num(h, "sold")) && t.Sold == (int)(Num(h, "soldCount") ?? -1)
                         && t.ListedTracked == (int)(Num(h, "tracked") ?? -1) && t.ListedLower == (int)(Num(h, "lower") ?? -1) && t.ListedHigher == (int)(Num(h, "higher") ?? -1);
            Say("header", headOk, appHead, wantHead);
            // T78 / T79: what the statistics and the "Searches for" box drew, for the report (not counted).
            Log.Info($"MOVE CHECK sold figures: {_monitorSoldFigures}");
            Log.Info($"MOVE CHECK sellers line: {_monitorSellersShown}");
            Log.Info($"MOVE CHECK done: {same} SAME, {different} DIFFERENT");
        }
        catch (Exception ex)
        {
            Log.Error("price monitor", "MOVE CHECK failed", ex);
        }
    }

    /// <summary>
    /// CLAUDE-CHOICE(monitor-history-open-hook): Claude's check runs only (TestMode) - POE2PT_MONITOR_HISTORY_OPEN=&lt;seller&gt;[,&lt;seller&gt;] opens the
    /// history of the cards of those (made-up) sellers when they are drawn, as a click does, so a picture shows it | IMPLIES: the player's app never has
    /// TestMode.
    /// </summary>
    bool MonitorHistoryOpenFixture(MonitorListing l) =>
        TestMode && l.Account.Length > 0 && Environment.GetEnvironmentVariable("POE2PT_MONITOR_HISTORY_OPEN") is { Length: > 0 } v
        && v.Split(',').Any(s => s.Trim() == l.Account);

    /// <summary>
    /// CLAUDE-CHOICE(monitor-timing-hook): Claude's check runs only (TestMode) - POE2PT_MONITOR_TIMING=1 writes how long the chosen monitor's detail took
    /// to build and to be laid out, each time it is drawn once its record is read | IMPLIES: the player's app never has TestMode.
    /// </summary>
    void MonitorDrawTiming(MonitorRun r, System.Diagnostics.Stopwatch clock)
    {
        if (!TestMode || !r.HistoryLoaded || Environment.GetEnvironmentVariable("POE2PT_MONITOR_TIMING") != "1") return;
        var built = clock.Elapsed.TotalMilliseconds;
        var cards = _monitorCardFigures.Count;
        Dispatcher.InvokeAsync(() => Log.Info(
                $"MONITOR DRAW {r.Spec.Name}: the detail built in {built:0} ms, laid out and drawn after {clock.Elapsed.TotalMilliseconds:0} ms ({cards} cards)"),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
