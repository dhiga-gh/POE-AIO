using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// What a Waystone's price goes by (round 60). Dillon 12-17 00:42 UTC: "search for the different like Waystone rarities or Waystone rates at different
/// rarities. So like 30 and above monster rarity is kind of what you want to count for. ... And then anything that's 40 and above, 50 and above, 60 and
/// above. And then the combinations of the specifically monster rarity effectiveness and item rarity."
/// The numbers are the ones the game writes on the Waystone ("Monster Rarity: +48%"), in a copy and in a listing alike. Round 61: the Pack Size too, for a
/// Waystone's own search (WaystonesExact.cs).
/// </summary>
public sealed partial record WaystoneStats(int Tier, int MonsterRarity, int Effectiveness, int ItemRarity, int PackSize = 0)
{
    [GeneratedRegex(@"Waystone \(Tier (\d+)\)")] private static partial Regex TierInName();
    [GeneratedRegex(@"^(?<name>[A-Z][A-Za-z ]+): \+?(?<value>\d+)%")] private static partial Regex Property();
    [GeneratedRegex(@"^[A-Z][A-Za-z ]+: \+?\d+%?( \(augmented\))?$")] private static partial Regex PropertyLine();

    /// <summary>The Waystone's tier, read from its base ("Waystone (Tier 15)"); null for anything that is not a Waystone.</summary>
    public static int? TierOf(TradeItem item)
    {
        foreach (var text in new[] { item.BaseType, item.TypeLine })
            if (TierInName().Match(text) is { Success: true } m && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var tier)) return tier;
        return null;
    }

    /// <summary>The Waystone's tier and three numbers (0 when it has none); null for anything that is not a Waystone.</summary>
    public static WaystoneStats? Of(TradeItem item)
    {
        if (TierOf(item) is not { } tier) return null;
        int Number(string name)
        {
            foreach (var line in item.Properties)
                if (Property().Match(line) is { Success: true } m && m.Groups["name"].Value == name
                    && int.TryParse(m.Groups["value"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return v;
            return 0;
        }
        return new WaystoneStats(tier, Number("Monster Rarity"), Number("Monster Effectiveness"), Number("Item Rarity"), Number("Pack Size"));
    }

    /// <summary>The numbers as a listing is measured beside his Waystone on the Price check page (ListingGrades), by name and figure key.</summary>
    public static readonly IReadOnlyList<(string Name, string Figure)> Figures =
        [("Monster Rarity", "waystone-rarity"), ("Monster Effectiveness", "waystone-effectiveness"), ("Item Rarity", "waystone-iir"), ("Pack Size", "waystone-pack")];

    /// <summary>One of the numbers by its figure key; null for another figure, or for anything that is not a Waystone.</summary>
    public static double? Figure(TradeItem item, string figure) => Of(item) is not { } s ? null : figure switch
    {
        "waystone-rarity" => s.MonsterRarity, "waystone-effectiveness" => s.Effectiveness, "waystone-iir" => s.ItemRarity, "waystone-pack" => s.PackSize, _ => null,
    };

    /// <summary>The property lines of a copied Waystone ("Revives Available: 2 (augmented)", "Monster Rarity: +48% (augmented)"), as a listing's properties
    /// are kept ("Monster Rarity: +48%"): the copy's second section. Empty for a copy with none.</summary>
    public static List<string> PropertiesOf(string copy)
    {
        var sections = copy.Replace("\r\n", "\n").Split("\n--------\n");
        if (sections.Length < 2) return [];
        var lines = sections[1].Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return lines.Count > 0 && lines.All(l => PropertyLine().IsMatch(l)) && !lines[0].StartsWith("Item Level:", StringComparison.Ordinal)
            ? lines.Select(l => l.Replace(" (augmented)", "")).ToList() : [];
    }
}

/// <summary>
/// The group a Waystone is priced in: its tier, and each of its three numbers' step (0: under 30, so it is not asked for). A group's search asks for at
/// least these, so a Waystone's price is the price of the ones at least as good on the steps it reaches.
/// Round 61: also one Waystone's own numbers, its Pack Size with them (WaystonePricer.Exact).
/// </summary>
public readonly record struct WaystoneGroup(int Tier, int MonsterRarity, int Effectiveness, int ItemRarity, int PackSize = 0)
{
    /// <summary>
    /// His steps for Monster Rarity: 30, 40, 50 and 60 and above (Dillon 12-17 00:42 UTC), used for the other two numbers too.
    /// CLAUDE-CHOICE(waystone-steps-70-80): 70 and 80 are added, for all three | IMPLIES: a Waystone of Monster Rarity 72 is not priced as one of 60:
    /// VERIFIED 12-16 on the trade site (tier 15 and up, instant buyout): 60 and above is about 4 chaos, 70 and above about 2 div. A step costs a search
    /// only when a Waystone on the page reaches it.
    /// </summary>
    public static readonly IReadOnlyList<int> Steps = [30, 40, 50, 60, 70, 80];

    static int StepOf(int value) => Steps.LastOrDefault(s => s <= value);

    public static WaystoneGroup Of(WaystoneStats s) => new(s.Tier, StepOf(s.MonsterRarity), StepOf(s.Effectiveness), StepOf(s.ItemRarity));

    /// <summary>"Monster Rarity 50+, Item Rarity 30+", or "no number asked" (round 73: the price table's floor; before, "no number at 30 or more").</summary>
    public string Words
    {
        get
        {
            var parts = new List<string>();
            if (MonsterRarity > 0) parts.Add($"Monster Rarity {MonsterRarity}+");
            if (Effectiveness > 0) parts.Add($"Effectiveness {Effectiveness}+");
            if (ItemRarity > 0) parts.Add($"Item Rarity {ItemRarity}+");
            if (PackSize > 0) parts.Add($"Pack Size {PackSize}+");
            return parts.Count == 0 ? "no number asked" : string.Join(", ", parts);
        }
    }

    /// <summary>Whether it asks for at least what the other one asks for, on every number (its own steps the same or higher).</summary>
    public bool AtLeast(WaystoneGroup other) =>
        Tier == other.Tier && MonsterRarity >= other.MonsterRarity && Effectiveness >= other.Effectiveness && ItemRarity >= other.ItemRarity && PackSize >= other.PackSize;

    /// <summary>The price table's steps of Pack Size (round 73, waystone-table; round 75 waystone-steps-at-band-feet).</summary>
    public static readonly IReadOnlyList<int> PackSteps = [20, 27, 42];

    /// <summary>How many of the numbers it asks for (round 73: the Pack Size counted too).</summary>
    public int Numbers => (MonsterRarity > 0 ? 1 : 0) + (Effectiveness > 0 ? 1 : 0) + (ItemRarity > 0 ? 1 : 0) + (PackSize > 0 ? 1 : 0);

    /// <summary>The lower groups a Waystone of this one is in too: one number left out each; for a group of one number, its next lower step.</summary>
    public IEnumerable<WaystoneGroup> Lower()
    {
        if (Numbers > 1)
        {
            if (MonsterRarity > 0) yield return this with { MonsterRarity = 0 };
            if (Effectiveness > 0) yield return this with { Effectiveness = 0 };
            if (ItemRarity > 0) yield return this with { ItemRarity = 0 };
            if (PackSize > 0) yield return this with { PackSize = 0 };
            yield break;
        }
        static int Down(int step) => Steps.LastOrDefault(s => s < step);
        static int DownPack(int step) => PackSteps.LastOrDefault(s => s < step);
        if (Numbers == 1) yield return this with { MonsterRarity = Down(MonsterRarity), Effectiveness = Down(Effectiveness), ItemRarity = Down(ItemRarity), PackSize = DownPack(PackSize) };
    }
}

/// <summary>A group's search answer: the cheapest listings' prices in exalts, cheapest first, how many are listed, when, and the trade site's search.</summary>
public sealed record WaystoneSearch(string League, string Sellers, WaystoneGroup Group, IReadOnlyList<double> Cheapest, int Listed, DateTime AtUtc, string SearchId)
{
    /// <summary>The listings read (while the app runs; not in the saved file).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<Listing> Listings { get; init; } = [];
    /// <summary>The same listings' numbers and prices, saved with it (round 61); null in a file saved before.</summary>
    public IReadOnlyList<WaystoneSeen>? Seen { get; init; }
}

/// <summary>A group's price: From is the group whose search gave it - the group itself, a lower one when too few are listed (waystone-few-listed), or a lower
/// one when a dearer group above goes for nearly the same (waystone-between; Above names it, and the group has no Search of its own).</summary>
public sealed record WaystonePrice(WaystoneGroup Group, double? Ex, int Used, WaystoneSearch? Search, WaystoneGroup From, WaystoneSearch FromSearch)
{
    public (WaystoneGroup Group, double Ex)? Above { get; init; }
    /// <summary>How the price was found, in words, when it is not the median of FromSearch (round 61); Asks: the prices it was taken from.</summary>
    public string? Said { get; init; }
    public IReadOnlyList<double>? Asks { get; init; }
    /// <summary>Round 73: the price is the least it is worth - too few of the price table's listings are as good as it (waystone-from-table).</summary>
    public bool AtLeast { get; init; }
}

/// <summary>
/// The Waystones' baseline prices (round 60). Dillon 12-17 00:42 UTC: "do searches on those to get the baseline price of them to then price check a tab, so
/// you don't have to individually look up the price of each one of them. There's only one mod on a Waystone you have to care about, which is increase
/// monster modifiers. The rest of them, that does change the value of it, but the rest of them don't matter."
/// One search a group (WaystoneGroup), whatever the number of Waystones in it; the modifiers are not compared. Round 61: then the better ones by their own
/// numbers (WaystonesExact.cs).
/// CLAUDE'S READING (not his words): "increase monster modifiers" is the Waystone's Monster Rarity number. VERIFIED in the game's files (data/game/
/// modifiers.json): every Waystone modifier that says "Rare Monsters have N% more chance of Monster Modifiers" is the one that gives N Monster Rarity; and on
/// the trade site (12-16) no Waystone is listed with a separate "additional Modifier" line. So it counts through the Monster Rarity step.
/// CLAUDE-CHOICE(waystone-only-groups-on-page): the combinations searched are the ones the Waystones being priced fall in, not all of them (7 x 7 x 7) |
/// IMPLIES: a page of 88 takes as many searches as it has different groups; the site allows 30 in 5 minutes.
/// CLAUDE-CHOICE(waystone-tier-and-up): a group asks for the Waystone's own tier and up | IMPLIES: a tier 16 one listed cheaper than a tier 15 counts.
/// A search is used for 13 hours since round 77 (3 hours before round 76, 7 in round 76): the background table searches each again after 12 (his T148 B,
/// 12-18 15:16 UTC: "Yeah, why don't we redo the search every 12 hours"), WaystonesBackground.cs, so a page finds it at hand), kept in data/waystone-prices.json, so the next page needs few searches or none |
/// IMPLIES: "Search the prices again" on the Waystone card makes them new at any time.
/// CLAUDE-CHOICE(waystone-few-listed): a group with fewer than 4 priced listings takes the dearest of its lower groups' prices, as two or three asking prices
/// say little | IMPLIES: a very good Waystone is priced as "at least"; its line says so and names the asking prices.
/// CLAUDE-CHOICE(waystone-between, since round 76 only the card's price of a group not searched): a group is not searched when the group above it (at least its steps) and the one below it are both at hand and the one
/// above costs at most half as much again as the one below, or within a hundredth of a divine of it | IMPLIES: cheap Waystones of many near alike
/// groups take few searches (a page's searches are made dearest group first, so the ones under it can be skipped), and such a group shows the lower price.
/// VERIFIED 12-16 on the site: Monster Rarity 30+ and 40+ alone, and Item Rarity 30+ and 40+ alone, all go for 2 to 3 ex.
/// CLAUDE-CHOICE(waystone-one-a-seller): one listing a seller (the site's own "collapse"), and his own left out | IMPLIES: one seller's 40 alike Waystones
/// are one price.
/// </summary>
public sealed partial class WaystonePricer(Engine e)
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromHours(13);
    const int EnoughListed = 4;

    readonly object _lock = new();
    readonly Dictionary<string, WaystoneSearch> _searches = new(StringComparer.Ordinal);
    readonly Dictionary<WaystoneGroup, Task<WaystoneSearch>> _going = [];
    bool _loaded;

    static string FileName => Paths.Data("waystone-prices.json");

    string Sellers => e.Settings.Pricing.SellersForChecks;

    static string Key(string league, string sellers, WaystoneGroup g) => $"{league}|{sellers}|{g.Tier}|{g.MonsterRarity}|{g.Effectiveness}|{g.ItemRarity}|{g.PackSize}";

    /// <summary>True when this item is priced here: a Waystone (never a unique, and a normal one goes by the Currency Exchange when it trades there), with no
    /// line he ticked by hand on the Price check page.</summary>
    public bool Prices(TradeItem item, PriceOptions o) =>
        item.Rarity != "Unique" && WaystoneStats.TierOf(item) is not null && !(item.Rarity == "Normal" && (e.Rates.ByName(item.BaseType) ?? e.Rates.ByName(item.TypeLine)) is not null)
        && o.Add is not { Count: > 0 };

    /// <summary>Whether a group's search is at hand, with its listings' numbers (round 61), and not older than FreshFor.</summary>
    public bool IsFresh(WaystoneGroup g) => Known(g) is { Seen: not null } s && DateTime.UtcNow - s.AtUtc < FreshFor;

    /// <summary>The group's last search in this league, for these sellers; null when there is none.</summary>
    public WaystoneSearch? Known(WaystoneGroup g)
    {
        Load();
        lock (_lock) return _searches.GetValueOrDefault(Key(e.Settings.League, Sellers, g));
    }

    /// <summary>His steps of Monster Rarity alone, the table's first rows ("30 and above ... that's like one search. And then anything that's 40 and above").</summary>
    public static IReadOnlyList<WaystoneGroup> Singles(int tier) => WaystoneGroup.Steps.Select(s => new WaystoneGroup(tier, s, 0, 0)).ToList();

    /// <summary>Every search a page needs for its price list: the tier with no number asked, his Monster Rarity steps alone, and (round 73) the price
    /// table's searches just under each Waystone (CellsFor) - the dearest asked first (waystone-between), after the steps alone.</summary>
    public static IReadOnlyList<WaystoneGroup> GroupsFor(IEnumerable<WaystoneStats> page)
    {
        var waystones = page.ToList();
        return waystones.Select(s => s.Tier).Distinct().Order().SelectMany(t => Singles(t).Prepend(new WaystoneGroup(t, 0, 0, 0)))
            .Concat(CellsFor(waystones)).Distinct().ToList();
    }

    /// <summary>How many of these groups may need a search now: those with no fresh search, and no price between two others (fewer may be made, as the first
    /// answers can settle the later ones; more when few are listed).</summary>
    public int SearchesAtMost(IEnumerable<WaystoneGroup> groups) => groups.Count(g => !IsFresh(g)); // round 76: none left out between two others

    /// <summary>The groups' prices made ready, one search after another; each is reported when it is done, whether it needed a search or not.</summary>
    public async Task PrepareAsync(IReadOnlyList<WaystoneGroup> groups, IProgress<WaystonePrice>? progress, CancellationToken ct, bool fresh = false)
    {
        var from = DateTime.UtcNow;
        foreach (var g in groups)
        {
            ct.ThrowIfCancellationRequested();
            // fresh: every search is made again, but none twice in this run.
            progress?.Report(await PriceAsync(g, ct, fresh && !(Known(g) is { } k && k.AtUtc >= from), fresh ? from : null));
        }
    }

    /// <summary>The price between two others' (waystone-between): null when there are no two, or they differ. since: only searches made after it count.</summary>
    WaystonePrice? Between(WaystoneGroup g, DateTime? since = null)
    {
        Load();
        List<(WaystoneSearch S, double Ex, int Used)> at;
        var oldest = since ?? DateTime.UtcNow - FreshFor;
        lock (_lock)
            at = _searches.Values.Where(s => s.League == e.Settings.League && s.Sellers == Sellers && s.Group.Tier == g.Tier && s.Group != g && s.Cheapest.Count >= EnoughListed && s.AtUtc >= oldest)
                .Select(s => (s, Pick(s))).Where(x => x.Item2.Ex is not null).Select(x => (x.s, x.Item2.Ex!.Value, x.Item2.Used)).ToList();
        var below = at.Where(x => g.AtLeast(x.S.Group)).OrderByDescending(x => x.Ex).ToList();
        var above = at.Where(x => x.S.Group.AtLeast(g)).OrderBy(x => x.Ex).ToList();
        if (below.Count == 0 || above.Count == 0) return null;
        var (lo, hi) = (below[0], above[0]);
        var near = e.Rates.DivineEx is > 0 and var divine ? divine / 100 : 0; // NaN before the rates are read
        if (hi.Ex > lo.Ex * 1.5 && hi.Ex - lo.Ex > near) return null;
        return new WaystonePrice(g, lo.Ex, lo.Used, null, lo.S.Group, lo.S) { Above = (hi.S.Group, hi.Ex) };
    }

    /// <summary>The price a group has from the searches at hand (nothing is searched); null when they do not say.</summary>
    public WaystonePrice? Price(WaystoneGroup g)
    {
        if (Known(g) is not { } own) return Between(g);
        var (ex, used) = Pick(own);
        if (own.Cheapest.Count >= EnoughListed) return new WaystonePrice(g, ex, used, own, g, own);
        // Few listed: the dearest of the lower groups at hand; with none of them at hand, its own few.
        var lower = g.Lower().Select(Price).OfType<WaystonePrice>().Where(p => p.Ex is not null).MaxBy(p => p.Ex);
        return lower is null ? new WaystonePrice(g, ex, used, own, g, own) : new WaystonePrice(g, lower.Ex, lower.Used, own, lower.From, lower.FromSearch);
    }

    /// <summary>The group's price when it needs no search now: its own fresh one, with the lower groups' when few are listed, or one between two others; else null.</summary>
    public WaystonePrice? Ready(WaystoneGroup g) =>
        Price(g) is { } p && (p.Search is null || IsFresh(g) && (p.Search.Cheapest.Count >= EnoughListed || p.From != g || g.Numbers == 0)) ? p : null;

    (double? Ex, int Used) Pick(WaystoneSearch s) => PricePick.Pick(s.Cheapest, e.Settings.Pricing.SkipCheapest, e.Settings.Pricing.SampleSize);

    /// <summary>The group's price, its search made when none is fresh and none two settle it (fresh: made again whatever its age, unless two searches made
    /// since settle it), and its lower groups' when few are listed.</summary>
    public async Task<WaystonePrice> PriceAsync(WaystoneGroup g, CancellationToken ct = default, bool fresh = false, DateTime? since = null)
    {
        // Round 76: no group is left unsearched for two others near it (waystone-between prices only a group the card shows unsearched): a Waystone is
        // priced from the listings of the cell it falls in, so that cell is searched. Few listed: the lower groups are searched only for a step alone.
        var own = await SearchAsync(g, ct, fresh);
        if (own.Cheapest.Count < EnoughListed && g.Numbers <= 1)
            foreach (var lower in g.Lower()) await PriceAsync(lower, ct);
        return Price(g)!;
    }

    /// <summary>A Waystone's price by its own numbers (round 61; WaystonesExact.cs). listings: one Waystone he asked about himself, whose page lists what it was compared with - a saved price
    /// (data/waystone-prices.json keeps no listings) is then searched again, once.</summary>
    public async Task<PriceResult> PriceAsync(TradeItem item, CancellationToken ct = default, bool listings = false)
    {
        var stats = WaystoneStats.Of(item)!;
        try
        {
            var price = await PriceAsync(stats, ct, ownSearch: listings);
            if (listings && price.FromSearch is { Listed: > 0, Listings.Count: 0 })
            {
                await SearchAsync(price.From, ct, fresh: true);
                price = Settled(stats) ?? price;
            }
            WaystoneTrace.Write(e, item, stats, price, Settled(stats, tableOnly: true)); // round 76: his tracer
            return Result(price);
        }
        catch (TradeException ex) { return new PriceResult("error", null, 0, ex.Message) { League = e.Settings.League }; }
    }

    /// <summary>
    /// The price to ask to be the cheapest: under the cheapest listing by 5%, or one of the currency it is shown in when that is less (TwoPrices' undercut-price);
    /// a cheapest one at under half of the next is taken as bait and skipped.
    /// </summary>
    (double? Ex, string Of, double? First) Undercut(IReadOnlyList<double> cheapest)
    {
        if (cheapest.Count == 0) return (null, "none is listed", null);
        var first = cheapest.Count >= 3 && e.Settings.Pricing.SkipCheapest > 0 && cheapest[0] < cheapest[1] * 0.5 ? cheapest[1] : cheapest[0];
        var one = e.ExPer(e.FormatUnit(first)) ?? first;
        return (first - Math.Min(one, first * 0.05), $"under the cheapest, {e.Format(first)}", first);
    }

    static readonly IReadOnlyList<Measure> Measured = WaystoneStats.Figures.Select(f => new Measure(f.Name, new Dictionary<string, double>(), f.Figure)).ToList();

    /// <summary>A group's price as an item's: the price, how many are listed, and how it was found in words.</summary>
    public PriceResult Result(WaystonePrice p)
    {
        var s = p.FromSearch;
        var g = p.Group;
        var sellers = s.Sellers switch { "securable" => "; instant buyout sellers only", "onlineleague" or "online" => "; in person sellers only", _ => "" };
        var few = p.From == g || p.Said is not null ? "" : p.Above is { } above ? $" - {g.Words}: not searched on its own, as {above.Group.Words} goes for {e.Format(above.Ex)}, nearly the same"
            : p.Search is not { } own || own.Listed == 0 ? $" - none listed with {g.Words}, so this is the least it is worth"
            : $" - only {own.Listed} listed with {g.Words} ({string.Join(", ", own.Cheapest.Select(x => e.Format(x)))}), so this is the least it is worth";
        var said = p.Said ?? (p.Ex is null ? s.Listed == 0 ? "none listed" : $"{s.Listed} listed, none priced in a known currency" : $"median of {p.Used} cheapest of {s.Listed} listed");
        var (undercut, of, _) = Undercut(p.Asks ?? s.Cheapest);
        return new PriceResult("waystone", p.Ex, s.Listed, $"{said} - compared: tier {g.Tier} and up, {p.From.Words}{sellers}; searched {s.AtUtc.ToLocalTime():HH:mm}{few}")
        {
            League = s.League, SearchId = s.SearchId, Listings = s.Listings, Undercut = p.Ex is null ? null : undercut, UndercutOf = of,
            Measures = Measured, AtLeast = p.AtLeast,
        };
    }

    /// <summary>The group's trade search: its tier and up, at least each step it asks for, one listing a seller, the cheapest first.</summary>
    public JsonObject QueryFor(WaystoneGroup g)
    {
        static JsonObject Min(int v) => new() { ["min"] = v };
        // VERIFIED 12-16 in the site's filter list (data/cache/trade-filters.json): its "Monster Rarity" is map_rare_monsters, its "Monster Effectiveness"
        // map_magic_monsters, its "Waystone IIR" map_iir.
        var map = new JsonObject { ["map_tier"] = Min(g.Tier) };
        if (g.MonsterRarity > 0) map["map_rare_monsters"] = Min(g.MonsterRarity);
        if (g.Effectiveness > 0) map["map_magic_monsters"] = Min(g.Effectiveness);
        if (g.ItemRarity > 0) map["map_iir"] = Min(g.ItemRarity);
        if (g.PackSize > 0) map["map_packsize"] = Min(g.PackSize);
        return new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = Sellers },
                ["filters"] = new JsonObject
                {
                    ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = "map.waystone" } } },
                    ["map_filters"] = new JsonObject { ["filters"] = map },
                    ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["collapse"] = new JsonObject { ["option"] = "true" } } },
                },
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
    }

    /// <summary>The group's search: the one at hand when fresh, else made now (two asked at once share one).</summary>
    async Task<WaystoneSearch> SearchAsync(WaystoneGroup g, CancellationToken ct, bool fresh, bool reuse = false)
    {
        if (!fresh && IsFresh(g)) return Known(g)!;
        Task<WaystoneSearch> going;
        lock (_lock)
            if (!_going.TryGetValue(g, out going!)) _going[g] = going = MakeAsync(g, ct, reuse);
        try { return await going; }
        finally { lock (_lock) if (_going.GetValueOrDefault(g) == going) _going.Remove(g); }
    }

    /// <summary>
    /// The search made now. reuse (round 76, the background table's searches): only the listings not seen before are fetched.
    /// CLAUDE-CHOICE(waystone-reuse-seen): a listing seen keeps its price (VERIFIED 12-06 on the monitor's 27 runs: no listing changed price while keeping its
    /// id) | IMPLIES: the table's refresh costs one search and few fetches; such a search's Listings hold only the new ones (the background shows none).
    /// </summary>
    async Task<WaystoneSearch> MakeAsync(WaystoneGroup g, CancellationToken ct, bool reuse = false)
    {
        await Task.Yield(); // never under the caller's lock
        var (league, sellers) = (e.Settings.League, Sellers);
        var search = await e.Trade.SearchAsync(league, QueryFor(g), ct);
        var ids = search.Ids.Take(FetchEach).ToList(); // round 73: 20 (waystone-table-20)
        var known = reuse ? SeenById() : [];
        var toFetch = ids.Where(id => !known.ContainsKey(id)).ToList();
        var fetched = toFetch.Count == 0 ? [] : await e.Trade.FetchAsync(search, toFetch, ct);
        var account = e.Settings.AccountName.Trim();
        var listings = fetched.Where(l => account.Length == 0 || !string.Equals(l.Account, account, StringComparison.OrdinalIgnoreCase)).ToList();
        var news = listings.Select(l => SeenOf(l, l.Price is null ? null : e.ToExalted(l.Price))).OfType<WaystoneSeen>().ToList();
        var seen = reuse ? ids.Select(id => known.TryGetValue(id, out var k) ? k : news.FirstOrDefault(x => x.Id == id)).Where(x => x.Id is not null).ToList() : news;
        var prices = reuse ? seen.Select(x => x.Ex).Order().ToList()
            : listings.Where(l => l.Price is not null).Select(l => e.ToExalted(l.Price!)).OfType<double>().Where(x => x > 0 && double.IsFinite(x)).Order().ToList();
        var made = new WaystoneSearch(league, sellers, g, prices, Math.Max(0, search.Total - (fetched.Count - listings.Count)), DateTime.UtcNow, search.Id)
        {
            Listings = listings, Seen = seen,
        };
        lock (_lock) _searches[Key(league, sellers, g)] = made;
        Save();
        Log.Info($"Waystones{(RequestGuard.InBackgroundNow ? " (background)" : "")}, tier {g.Tier} and up, {g.Words}:{(Pick(made).Ex is { } ex ? e.Format(ex) : "no price")}, {made.Listed} listed");
        return made;
    }

    /// <summary>Every listing remembered in this league by its id, the newest search's when two have it (waystone-reuse-seen).</summary>
    Dictionary<string, WaystoneSeen> SeenById()
    {
        Load();
        lock (_lock)
            return _searches.Values.Where(s => s.League == e.Settings.League).OrderBy(s => s.AtUtc).SelectMany(s => s.Seen ?? []).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.Last());
    }

    void Load()
    {
        lock (_lock)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(FileName)) return;
                foreach (var s in JsonSerializer.Deserialize<List<WaystoneSearch>>(File.ReadAllText(FileName)) ?? [])
                    _searches[Key(s.League, s.Sellers, s.Group)] = s;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Warn($"The Waystones' saved prices were not read ({ex.Message.TrimEnd('.')}); they are searched again.");
            }
        }
    }

    /// <summary>The searches of the last day saved (older ones are left out).</summary>
    void Save()
    {
        try
        {
            lock (_lock)
            {
                var keep = _searches.Values.Where(s => DateTime.UtcNow - s.AtUtc < TimeSpan.FromDays(1)).OrderBy(s => s.AtUtc).ToList();
                File.WriteAllText(Paths.EnsureParent(FileName), JsonSerializer.Serialize(keep, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The Waystones' prices were not saved ({ex.Message.TrimEnd('.')}).");
        }
    }
}
