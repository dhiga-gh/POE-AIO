using System.Globalization;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// One line of a tablet that the table counts (round 80): its trade stat key, its roll range from the worst roll to the best (none when it has no number),
/// and his name for it. A "reduced" line is the site's negative number, so its best roll is the lowest (Reroll cost: -20 worst, -30 best).
/// </summary>
public sealed record TabletTableLine(string Key, double? Worst, double? Best, string Words)
{
    /// <summary>The roll that is this share of the way up the range, from the worst roll to the best, rounded to a roll the line can have; null when the line
    /// has no number. Hiveblood 30-60%: 0.7 gives 51, 0.9 gives 57; Effectiveness 10-15%: 14 and 15.</summary>
    public double? Foot(double share)
    {
        if (Worst is not { } w || Best is not { } b) return null;
        var x = w + share * (b - w);
        return b > w ? Math.Ceiling(x - 1e-9) : Math.Floor(x + 1e-9);
    }

    /// <summary>Whether a roll is at least this share of the way up the range.</summary>
    public bool Reaches(double? value, double share) =>
        Foot(share) is { } f && value is { } v && (Best > Worst ? v >= f : v <= f);

    /// <summary>The line as a cell asks for it: his name, and the high roll's foot when the cell asks for a high roll.</summary>
    public string WordsAt(double? foot) => foot is not { } f ? Words
        : Best > Worst ? $"{Words} {f.ToString("0.##", CultureInfo.InvariantCulture)}+" : $"{Words} {(-f).ToString("0.##", CultureInfo.InvariantCulture)}% reduced or more";
}

/// <summary>
/// The tablets' price table (round 80). Dillon 12-19 19:27 UTC: "we need to price check tablets. So let's then figure out an efficient way so we're not doing
/// so many lookups. I kind of want to do something like a table for the tablets. There are specific modifiers that are worth something that add value based
/// on the tablets." His lines (T153, his pick list 12-19 ~19:40 UTC) are TableLines. How a line counts (T154, his 12-19 19:43 UTC): "I know it doubles the
/// roles, but maybe like if the tablet is worth something, like it's valuable, it gets a search, just so that we can price it properly. I mean, I wonder, my
/// thought too is like, maybe you just do a high roll and a low roll for the price check. So like minimum and then like 70% sort of thing. And then if it's
/// like sitting in the 90% of what that roll could roll, then just get into an individual price check." T155 (his answer: "Yeah, A is fine."): 70% and 90%
/// are measured along the line's range, from its lowest roll to its highest.
/// So a tablet on a page or tab is priced by its cell - its base, its rarity, and which of his lines it has, each asked at any roll or at a high roll (70% of
/// the way up its range or more) - as the round 64 pricer prices a tablet by its lines (Step, its fewer-lines steps too), with no search for its own rolls.
/// It gets its own search when a line of his is 90% of the way up its range or more, or when its cell is worth his notable price or more. Since round 81 (his
/// T156 = A, 12-19 23:33 UTC: "So let's do the 90% then. You don't need your own for anything above that, like the own search.") that search asks his lines
/// only, each at 90% of its roll or more (OwnOf), as his own "Search again" does, with no search for rolls as high as its own after it. One tablet he checks
/// himself on the Price check page is searched so too (its page lists what it was compared with).
/// CLAUDE'S READING (not his words): "You don't need your own for anything above that" is the round 64 search for rolls at least as high as its own, gone; a
/// tablet with a line at 90% or more, or a valuable cell, still gets its own search (his T154), and that search is now the 90% one.
/// CLAUDE'S READING (not his words): "worth something, like it's valuable" is a cell price at or above his notable price (Settings).
/// CLAUDE-CHOICE(tablet-line-no-number): a line with no number (Pit rewards doubled, +1 random modifier) is asked as there or not | IMPLIES: it has no high roll.
/// CLAUDE-CHOICE(tablet-other-lines-ignored): a tablet's lines that are not his are left out of its cell | IMPLIES: a tablet with only lines that are not his
/// is priced as the cheapest of its base and rarity; since round 81 its own search leaves them out too (T156).
/// CLAUDE-CHOICE(tablet-own-floor-range): a line's 90% is rounded up to a whole roll (down for a "reduced" line), and is never below the worst roll of its
/// range in TableLines, which stands for its tier | IMPLIES: Effectiveness 11 asks 10 or more (9.9 would find the same), Waystones 31 asks 30 or more.
/// CLAUDE-CHOICE(tablet-cells-13-hours): a cell's search is kept 13 hours and the cells his tabs use are searched again in the background over 12, as the
/// Waystone table's (his T148 for Waystones: "redo the search every 12 hours ... It's just like a rolling update over 12 hours"); a tablet's own search is
/// kept 3 hours as before | IMPLIES: a tab priced again within 13 hours takes no search for its cells while the app stays open; a cell's price is up to about
/// 12 hours old.
/// CLAUDE-CHOICE(tablet-small-rolls-own): a line of two or three rolls (Unstable +1-2 Rare, +1-3 rerolls, +2-3 Rares from Abysses) reaches 70% and 90% at
/// its top roll alone | IMPLIES: its top roll always gets the tablet its own search, and no cell asks for its high roll.
/// </summary>
public sealed partial class TabletPricer
{
    /// <summary>How long a cell's search is kept, and how often the background searches it again (tablet-cells-13-hours).</summary>
    public static readonly TimeSpan CellsFreshFor = TimeSpan.FromHours(13);
    public static readonly TimeSpan CellsRefreshAfter = TimeSpan.FromHours(12);

    /// <summary>His 70%: a roll this share of the way up its range or more is asked as a high roll.</summary>
    public const double HighShare = 0.7;

    /// <summary>His 90%: a roll this share of the way up its range or more gets the tablet its own search.</summary>
    public const double OwnShare = 0.9;

    /// <summary>
    /// His lines (T153), with their ranges from the game's files (data/game/modifiers.json, the ranges of the list he ticked) and their trade stats
    /// (data/cache/trade-stats.json, VERIFIED 12-19 by their words, the effectiveness prefix also on his pasted tablet). The prefixes and the first three
    /// suffixes count on any tablet; the rest only roll on their own kind of tablet, so one list serves every kind.
    /// HYPOTHESIS: Delirium's "Special events" (the game's map_delirium_special_event_all_chance_+%, "of Shattering", whose words the game's files hide) is
    /// the site's "Delirium Fog in Map spawns #% increased Mirror Shards" - its name fits; a copied tablet that reads otherwise leaves the line uncounted.
    /// </summary>
    public static readonly IReadOnlyList<TabletTableLine> TableLines =
    [
        // Prefixes, any tablet.
        new("stat_4142653832", 15, 20, "Monster Rarity"),
        new("stat_2065500219", 10, 15, "Monster Effectiveness"),
        new("stat_2306002879", 8, 12, "Item Rarity"),
        new("stat_3793155082", 25, 35, "Rare Monsters"),
        // Suffixes, any tablet.
        new("stat_2777224821", 30, 40, "Waystones found"),
        new("stat_588512487", null, null, "+1 random map modifier"),
        new("stat_3371085671", null, null, "Uniques +1 rare modifier"),
        // Breach.
        new("stat_2778285247", 30, 60, "Hiveblood"),
        new("stat_3762913035", 1, 2, "Unstable +1-2 Rare"),
        new("stat_2895378479", 5, 20, "Rare Breach Effectiveness"),
        // Delirium.
        new("stat_3836551197", 15, 30, "Simulacrum stacks"),
        new("stat_3962960008", 15, 30, "Unique Boss chance"),
        new("stat_551040294", 15, 30, "Fracturing Mirrors"),
        new("stat_1769611692", 15, 30, "Deliriousness"),
        new("stat_900933517", 12, 26, "Special events"),
        // Ritual.
        new("stat_4219853180", 35, 70, "Omens"),
        new("stat_159726667", 18, 30, "Sacrifice Tribute"),
        new("stat_120737942", 1, 3, "+1-3 rerolls"),
        new("stat_2282052746", -20, -30, "Reroll cost"),
        // Overseer.
        new("stat_4255069232", 35, 60, "Boss item Rarity"),
        new("stat_3119172063", 13, 20, "Boss item Quantity"),
        new("stat_1457896329", 18, 30, "Boss Waystones"),
        // Abyss (all nine).
        new("stat_2890355696", 20, 40, "4 more Abysses"),
        new("stat_1070816711", null, null, "+1 Abyss"),
        new("stat_243380454", 2, 3, "+2-3 Rares from Abysses"),
        new("stat_944630113", 20, 30, "Abyss monsters"),
        new("stat_4256531808", null, null, "Pit rewards doubled"),
        new("stat_2722831300", 10, 20, "Abyssal Depths"),
        new("stat_2789248444", 20, 30, "Abyssal modifiers"),
        new("stat_1710200734", 20, 30, "Desecrated currency"),
        new("stat_664606484", 8, 12, "Effectiveness per Pit"),
        // Temple.
        new("stat_3937291366", 10, 25, "Beacon unique monster"),
        new("stat_1940774881", 5, 10, "Extra Crystal"),
    ];

    static readonly Dictionary<string, TabletTableLine> ByKey = TableLines.ToDictionary(l => l.Key, StringComparer.Ordinal);

    /// <summary>His line for a stat key; null when it is not one of his.</summary>
    public static TabletTableLine? TableLine(string key) => ByKey.GetValueOrDefault(key);

    /// <summary>The tablet's cell: its base, rarity and name, and only his lines - each at the foot of a high roll when its roll reaches 70% of its range, else
    /// at any roll.</summary>
    public static TabletItem CellOf(TabletItem t) => t with
    {
        Unknown = 0,
        Lines = t.Lines.Where(l => ByKey.ContainsKey(l.Key)).Select(l =>
        {
            var line = ByKey[l.Key];
            var foot = line.Reaches(l.Value, HighShare) ? line.Foot(HighShare) : null;
            return new TabletLine(l.Key, foot, line.WordsAt(foot));
        }).ToList(),
    };

    /// <summary>Round 81 (his T156): the tablet as its own search asks for it - its base, rarity and name, and only his lines, each at 90% of its roll or more
    /// (similarPercent, as the Price check page's search again does), never below the worst roll of its range (tablet-own-floor-range).</summary>
    public TabletItem OwnOf(TabletItem t) => t with
    {
        Unknown = 0,
        Lines = t.Lines.Where(l => ByKey.ContainsKey(l.Key)).Select(l =>
        {
            var line = ByKey[l.Key];
            var from = OwnFloor(line, l.Value, e.Settings.Pricing.SimilarPercent / 100.0);
            return new TabletLine(l.Key, from, line.WordsAt(from));
        }).ToList(),
    };

    /// <summary>The least roll its own search asks for a line: share of its roll, rounded to a whole roll the stricter way, kept inside its range's worst
    /// roll and its own roll; null when the line has no number.</summary>
    public static double? OwnFloor(TabletTableLine line, double? roll, double share)
    {
        if (roll is not { } v || line.Worst is null) return null;
        var x = v * share;
        var at = v != Math.Floor(v) ? x : v < 0 ? Math.Floor(x + 1e-9) : Math.Ceiling(x - 1e-9);
        if (line.Worst is { } w) at = v < 0 ? Math.Min(at, w) : Math.Max(at, w);
        return v < 0 ? Math.Max(at, v) : Math.Min(at, v);
    }

    /// <summary>The cell in words: "rare Breach Tablet: Hiveblood 51+, Item Rarity".</summary>
    public static string CellWords(TabletItem cell) =>
        $"{(cell.Name.Length > 0 ? cell.Name : $"{cell.Rarity.ToLowerInvariant()} {cell.Type}")}{(cell.Lines.Count == 0 ? ", none of your lines" : ": " + string.Join(", ", cell.Lines.Select(l => l.Text)))}";

    /// <summary>His line of the tablet whose roll is 90% of the way up its range or more, with that roll; null when none is.</summary>
    static (TabletTableLine Line, double Roll)? Top(TabletItem t) =>
        t.Lines.Select(l => (Line: ByKey.GetValueOrDefault(l.Key), l.Value)).FirstOrDefault(x => x.Line?.Reaches(x.Value, OwnShare) == true) is ({ } line, { } roll) ? (line, roll) : null;

    /// <summary>Why the tablet gets its own search, or null when its cell prices it.</summary>
    string? OwnWhy(TabletItem t, TabletPrice? cellPrice) =>
        Top(t) is { } top ? $"its {top.Line.Words} roll of {Math.Abs(top.Roll).ToString("0.##", CultureInfo.InvariantCulture)} is 90% or more of its range"
        : cellPrice?.Ex is { } ex && ex >= e.ThresholdEx ? $"its cell goes for {e.Format(ex)}, your notable price or more"
        : null;

    /// <summary>A page's or tab's tablet: its own search first when a line of his is at 90% or more; else its cell, then its own search when the cell is worth his
    /// notable price or more. cellsSince: the oldest cell search that counts; ownSince: the oldest own search that counts.</summary>
    (TabletPrice? Price, TabletAsk? Needs) TableStep(TabletItem t, DateTime cellsSince, DateTime ownSince)
    {
        if (Top(t) is null)
        {
            var cell = CellOf(t);
            var (price, needs) = Step(cell, cellsSince, cell: true);
            if (needs is not null) return (null, needs);
            if (OwnWhy(t, price) is null) return (price! with { Said = $"{price.Said} - the table's cell, {CellWords(cell)}" }, null);
        }
        var (own, ownNeeds) = Step(t, ownSince);
        if (ownNeeds is not null) return (null, ownNeeds);
        var cellPrice = Top(t) is null ? Step(CellOf(t), cellsSince, cell: true).Price : null;
        return (own! with { Said = $"{own.Said} - its own search, as {OwnWhy(t, cellPrice)}" }, null);
    }

    /// <summary>A page's or tab's tablet's price from what is at hand (TableStep); null when it needs a search.</summary>
    public TabletPrice? TableSettled(TradeItem item) =>
        TabletItem.Of(item) is { } t ? TableStep(t, DateTime.UtcNow - CellsFreshFor, DateTime.UtcNow - FreshFor).Price : null;

    /// <summary>
    /// About how many searches a page's or tab's tablets need now: each base and rarity once, each cell not at hand once, and what the tablets with a line at
    /// 90% or more take each (as SearchesAbout counts them).
    /// CLAUDE-CHOICE(tablet-table-searches-about): a cell counts as 1; a tablet whose cell is not searched yet is not counted ahead for its own search, one whose
    /// cell is at hand and worth his notable price is | IMPLIES: the number said before a run is an estimate, low by the own searches of valuable tablets in
    /// cells not searched yet.
    /// </summary>
    int TableSearchesAbout(IEnumerable<TradeItem> items)
    {
        var (cellsSince, ownSince) = (DateTime.UtcNow - CellsFreshFor, DateTime.UtcNow - FreshFor);
        bool Fresh(TabletAsk a, DateTime since) => Known(a) is { } k && k.AtUtc >= since;
        var open = items.Where(i => TabletStats.IsTablet(i) && !IsFree(i, table: true)).Select(i => TabletItem.Of(i)!).ToList();
        // Its own search: a line at 90% or more, or a cell at hand worth his notable price.
        bool Own(TabletItem t) => Top(t) is not null || Step(CellOf(t), cellsSince, cell: true).Price is { } p && OwnWhy(t, p) is not null;
        var own = open.Where(Own).Select(OwnOf).DistinctBy(t => t.Ask(t.Lines, exact: true)).ToList();
        var cells = open.Where(t => !Own(t)).Select(CellOf).DistinctBy(c => c.Ask(c.Lines, exact: true)).ToList();
        var floors = cells.Select(c => c.Ask([])).Where(a => !Fresh(a, cellsSince)).Concat(own.Select(t => t.Ask([])).Where(a => !Fresh(a, ownSince))).Distinct().Count();
        return floors + cells.Count(c => c.Lines.Count > 0 && !Fresh(c.Ask(c.Lines, exact: true), cellsSince)) + own.Sum(t => Math.Min(t.Lines.Count, 2));
    }
}

/// <summary>
/// The tablet table refreshed in the background (round 80). The plan he took (12-19 19:41 UTC, "Yeah, that completely works with what you did."): "a cell is
/// filled the first time one of your tablets needs it, then kept for 12 hours like the Waystones. The cells your tabs used get refreshed in the background at
/// half the trade limit."
/// While the app is open (never in a check run), one search at a time: the table searches his tabs' tablets rest on now (UsedCells: each one's base and
/// rarity, its cell, and its cell's fewer-line searches made before), the oldest searched again every 12 hours divided by their count, as the Waystone
/// table's rolling refresh (WaystonesBackground.cs). A cell never searched is left to the next pricing run, which searches it.
/// CLAUDE-CHOICE(tablet-background-half): the refresh leaves half of every search and fetch limit free (RequestGuard.InBackground, shared with the Waystone
/// table's) | IMPLIES: a price check's own requests never wait behind it.
/// CLAUDE-CHOICE(tablet-background-tabs): the tablets of every tab he has open in the app count, his shop's left out (they are priced one by one) | IMPLIES:
/// after he loads his public tabs, their tablets' cells are kept fresh too.
/// </summary>
public sealed partial class TabletPricer
{
    /// <summary>What the background refresh is doing, in words (for the log).</summary>
    public string BackgroundSaid { get; private set; } = "not started";

    /// <summary>The table searches these tablets' prices rest on, that were made before: each one's base and rarity, its cell, and the fewer-line searches of
    /// its cell. A tablet with a line at 90% or more has none (its own search prices it).</summary>
    public IReadOnlyList<TabletAsk> UsedCells(IEnumerable<TradeItem> tablets)
    {
        var asks = new List<TabletAsk>();
        foreach (var t in tablets.Where(i => TabletStats.IsTablet(i) && !TabletStats.IsSpent(i)).Select(i => TabletItem.Of(i)!).Where(t => Top(t) is null))
        {
            var cell = CellOf(t);
            asks.Add(cell.Ask([]));
            if (cell.Lines.Count == 0) continue;
            asks.Add(cell.Ask(cell.Lines, exact: true));
            for (var fewer = 1; fewer <= 2 && cell.Lines.Count - fewer >= 1; fewer++)
                asks.AddRange(Without(cell.Lines, fewer).Select(some => cell.Ask(some, exact: true)));
        }
        return asks.Distinct().Where(a => Known(a) is not null).ToList();
    }

    /// <summary>The next search the refresh makes, or null: once the rolling pace allows (rollAt), the oldest of the used cells, when it is at least one pace old.</summary>
    public TabletAsk? BackgroundNext(IReadOnlyList<TabletAsk> used, DateTime now, DateTime rollAt, out TimeSpan pace)
    {
        pace = CellsRefreshAfter / Math.Max(1, used.Count);
        if (used.Count == 0 || now < rollAt) return null;
        var oldest = used.MinBy(a => Known(a)!.AtUtc)!;
        return now - Known(oldest)!.AtUtc >= pace ? oldest : null;
    }

    /// <summary>Runs until ct ends: the used cells searched again one after another (BackgroundNext). tablets: the tablets of his tabs now.</summary>
    public async Task RunBackgroundAsync(Func<IReadOnlyList<TradeItem>> tablets, CancellationToken ct)
    {
        try
        {
            BackgroundSaid = "starts in a minute";
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
            string? lastProblem = null;
            var rollAt = DateTime.MinValue;
            while (!ct.IsCancellationRequested)
            {
                var now = DateTime.UtcNow;
                var used = UsedCells(tablets());
                if (BackgroundNext(used, now, rollAt, out var pace) is not { } ask)
                {
                    BackgroundSaid = used.Count == 0 ? "no tablet cells in your tabs" : $"{used.Count} cells kept fresh; the oldest again within {pace.TotalMinutes:0} min";
                    await Task.Delay(TimeSpan.FromMinutes(1), ct); // his tabs are looked at again each minute
                    continue;
                }
                BackgroundSaid = $"searching again {ask.Rarity.ToLowerInvariant()} {(ask.Name.Length > 0 ? ask.Name : ask.Type)}, {ask.Count} line{(ask.Count == 1 ? "" : "s")} (the rolling refresh)";
                try
                {
                    await RequestGuard.InBackground(WaystonePricer.BackgroundReserve, () => SearchAsync(ask, ct));
                    lastProblem = null;
                    rollAt = DateTime.UtcNow + pace;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    if (ex.Message != lastProblem) Log.Warn($"The tablet table's background search stopped for 5 minutes: {ex.Message.TrimEnd('.')}.");
                    lastProblem = ex.Message;
                    BackgroundSaid = "waiting 5 minutes after an error";
                    await Task.Delay(TimeSpan.FromMinutes(5), ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Warn($"The tablet table's background stopped: {ex.Message.TrimEnd('.')}.");
        }
        BackgroundSaid = "stopped";
    }
}
