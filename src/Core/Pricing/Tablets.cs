using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// What a tablet is, and its uses (round 64). Dillon 12-17 06:31 UTC: "Note the number of uses is very important because it impacts the price of them. To
/// be honest, I would look for full waste tablet prices. Just don't even price the ones that are not full. So if they have like less uses, you'll see in the
/// bottom right, then we just kind of want to ignore them."
/// VERIFIED 12-17: every tablet base of the game's files (data/game/bases.json) says "10 uses remaining"; a unique tablet on the trade site says 5, an
/// Irradiated or an Abyss one 1.
/// </summary>
public static partial class TabletStats
{
    [GeneratedRegex(@"\b(\d+) uses? remaining\b")] private static partial Regex Uses();

    /// <summary>The uses a magic or rare tablet drops with.</summary>
    public const int Full = 10;

    static string BaseOf(TradeItem item) =>
        item.BaseType.EndsWith(" Tablet", StringComparison.Ordinal) ? item.BaseType : item.TypeLine.EndsWith(" Tablet", StringComparison.Ordinal) ? item.TypeLine : "";

    public static bool IsTablet(TradeItem item) => item.Rarity is "Normal" or "Magic" or "Rare" or "Unique" && BaseOf(item).Length > 0;

    /// <summary>Whether the copied text is a tablet's ("Item Class: Tablet").</summary>
    public static bool IsTabletCopy(string text) =>
        text.StartsWith("Item Class: Tablet", StringComparison.Ordinal) || text.StartsWith("Item Class: Precursor Tablet", StringComparison.Ordinal);

    /// <summary>The uses a copied text says are left ("7 uses remaining"); null when it says none.</summary>
    public static int? UsesIn(string text) =>
        Uses().Match(text) is { Success: true } m && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>The uses a tablet has left, from its copy or from a listing's own lines; null when neither says.</summary>
    public static int? UsesOf(TradeItem item) => item.UsesLeft ?? item.Mods.Select(m => UsesIn(m.Text)).FirstOrDefault(n => n is not null);

    /// <summary>The uses this tablet has when none is spent.</summary>
    public static int FullUses(TradeItem item) => item.Rarity != "Unique" ? Full : BaseOf(item) is "Irradiated Tablet" or "Abyss Tablet" ? 1 : 5;

    /// <summary>Whether some of its uses are spent: such a tablet is not priced.</summary>
    public static bool IsSpent(TradeItem item) => IsTablet(item) && UsesOf(item) is { } left && left < FullUses(item);

    /// <summary>"7/10 uses", for a tablet with some spent; "" for any other item.</summary>
    public static string SpentWords(TradeItem item) => IsSpent(item) ? $"{UsesOf(item)}/{FullUses(item)} uses" : "";
}

/// <summary>One line of a tablet as a search asks for it: its stat, its own number (null when it has none), and how it reads.</summary>
public sealed record TabletLine(string Key, double? Value, string Text);

/// <summary>What a tablet's price goes by: its base, rarity, name (a unique's), the uses of a full one, and its lines. Unknown: its lines the trade site's list
/// does not have.</summary>
public sealed record TabletItem(string Type, string Rarity, string Name, int Full, IReadOnlyList<TabletLine> Lines, int Unknown = 0)
{
    public static TabletItem? Of(TradeItem item)
    {
        if (!TabletStats.IsTablet(item)) return null;
        var type = item.BaseType.EndsWith(" Tablet", StringComparison.Ordinal) ? item.BaseType : item.TypeLine;
        var own = item.Mods.Where(m => m.Kind is not ("implicit" or "pseudo") && TabletStats.UsesIn(m.Text) is null).ToList();
        return new TabletItem(type, item.Rarity, item.Rarity == "Unique" ? item.Name : "", TabletStats.FullUses(item),
            item.Rarity == "Unique" ? [] : own.Where(m => m.StatId is not null).DistinctBy(m => m.StatKey).Select(m => new TabletLine(m.StatKey, m.Value, m.Text)).ToList(),
            item.Rarity == "Unique" ? 0 : own.Count(m => m.StatId is null));
    }

    /// <summary>The search for some of its lines: each just there, or (exact) at the number it carries or more (a cell's high roll, or 90% of its roll).</summary>
    public TabletAsk Ask(IEnumerable<TabletLine> lines, bool exact = false) => new(Type, Rarity, Name, Full,
        string.Join(";", lines.OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => exact && l.Value is { } v ? l.Key + ":" + v.ToString("0.##", CultureInfo.InvariantCulture) : l.Key)));
}

/// <summary>One trade search of tablets: full ones of a base and rarity with every line named in Lines ("stat_1;stat_2:9": the second at 9 or more) - or,
/// Any (round 125, the Buy maps page's Or), with at least one of them.</summary>
public sealed record TabletAsk(string Type, string Rarity, string Name, int Uses, string Lines, bool Any = false)
{
    public int Count => Lines.Length == 0 ? 0 : Lines.Split(';').Length;
}

/// <summary>A search's answer: the cheapest listings' prices in exalts, cheapest first, how many are listed, when, and the trade site's search.</summary>
public sealed record TabletSearch(string League, string Sellers, TabletAsk Ask, IReadOnlyList<double> Cheapest, int Listed, DateTime AtUtc, string SearchId)
{
    /// <summary>The listings read (while the app runs; not in the saved file).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<Listing> Listings { get; init; } = [];
}

/// <summary>A tablet's price: how it was found in words, the search it is from, the asks it was taken from, and whether it is only the least it is worth.</summary>
public sealed record TabletPrice(double? Ex, string Said, TabletSearch From, IReadOnlyList<double> Asks, bool AtLeast = false);

/// <summary>
/// The tablets' prices (round 64). Dillon 12-17 06:31 UTC: "I'm also going to want to build the same thing out for tablets. ... we would just go through and price
/// check them as they are. ... Because they're going to also, when you're looking for results, make sure you're looking for ones that have full usages,
/// because the ones that are semi are people trying to scam."
/// So every search asks for the uses of a full one (the site's "uses remaining" total), and a listing that shows fewer is left out here as well.
/// VERIFIED 12-16 and 12-17 on the trade site (rare, full, instant buyout; chaos): any Breach tablet 2.8, one good line 3 to 5, Wombgifts with Hiveblood 28,
/// those two with any third line 28, all four good lines 35; Irradiated 3.5, all four good lines 14. So two or three lines together make the price, one
/// line or a high roll next to nothing.
/// Round 81, his T156 (A; 12-19 23:33 UTC: "So let's do the 90% then. You don't need your own for anything above that, like the own search."): a tablet's
/// own search asks only his lines (T153, TableLines), each at 90% of its roll or more (OwnOf) - as his own "Search again" on the Price check page - and no
/// search for rolls as high as its own follows (round 64's second search is gone).
/// CLAUDE-CHOICE(tablet-all-its-lines): his lines on it are searched together; with 6 or more listed the price is theirs | IMPLIES: one search past its base's
/// when enough are listed.
/// CLAUDE-CHOICE(tablet-fewer-lines): with fewer than 6 listed, it is searched by its lines less one, each way (and less two when those are rare too), and is worth
/// what the dearest of those goes for | IMPLIES: up to four more searches for a rare with four lines; a price found so is "at least" when none or only one
/// or two with all its lines are listed.
/// CLAUDE-CHOICE(tablet-cheap-enough): nothing more is searched for one whose own price is at most half as much again as the cheapest of its base, or a tenth
/// of his notable price | IMPLIES: cheap tablets are not told apart to the last exalted orb.
/// CLAUDE-CHOICE(tablet-fresh-3-hours), CLAUDE-CHOICE(tablet-one-a-seller): as the Waystones' (waystone-fresh-3-hours, waystone-one-a-seller); kept in
/// data/tablet-prices.json | IMPLIES: the same lines on another tablet, or the same page again, take no search within 3 hours.
/// </summary>
public sealed partial class TabletPricer(Engine e)
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromHours(3);
    const int Enough = 6, EnoughFewer = 4;

    readonly object _lock = new();
    readonly Dictionary<string, TabletSearch> _searches = new(StringComparer.Ordinal);
    readonly Dictionary<TabletAsk, Task<TabletSearch>> _going = [];
    bool _loaded;

    static string FileName => Paths.Data("tablet-prices.json");
    string Sellers => e.Settings.Pricing.SellersForChecks;
    static string Key(string league, string sellers, TabletAsk a) => $"{league}|{sellers}|{a.Type}|{a.Rarity}|{a.Name}|{a.Uses}|{a.Lines}{(a.Any ? "|any" : "")}"; // an Or search is never an and search's

    /// <summary>True when this item is priced here: a tablet (a normal one goes by the Currency Exchange when it trades there), with no line he ticked by hand on
    /// the Price check page. A tablet with some uses spent always is: its answer says that it is not priced.</summary>
    public bool Prices(TradeItem item, PriceOptions o) =>
        TabletStats.IsTablet(item) && (TabletStats.IsSpent(item)
            || o.Add is not { Count: > 0 } && !(item.Rarity == "Normal" && (e.Rates.ByName(item.BaseType) ?? e.Rates.ByName(item.TypeLine)) is not null));

    /// <summary>The search's last answer in this league, for these sellers; null when there is none.</summary>
    public TabletSearch? Known(TabletAsk a)
    {
        Load();
        lock (_lock) return _searches.GetValueOrDefault(Key(e.Settings.League, Sellers, a));
    }

    (double? Ex, int Used) Pick(TabletSearch s) => PricePick.Pick(s.Cheapest, e.Settings.Pricing.SkipCheapest, e.Settings.Pricing.SampleSize);

    /// <summary>The cheapest ask, one at under half of the next left out as bait; null when none is listed.</summary>
    double? First(IReadOnlyList<double> asks) =>
        asks.Count == 0 ? null : asks.Count >= 3 && e.Settings.Pricing.SkipCheapest > 0 && asks[0] < asks[1] * 0.5 ? asks[1] : asks[0];

    static IEnumerable<IReadOnlyList<TabletLine>> Without(IReadOnlyList<TabletLine> lines, int fewer)
    {
        if (fewer == 0) { yield return lines; yield break; }
        for (var i = 0; i < lines.Count; i++)
            foreach (var rest in Without(lines.Skip(i + 1).ToList(), fewer - 1))
                yield return [.. lines.Take(i), .. rest];
    }

    /// <summary>The price from the searches at hand made since then, or the next search it needs. cell (round 80): t is a table cell (CellOf); otherwise it is
    /// the tablet's own search (round 81, his T156: OwnOf - his lines, each from 90% of its roll). Either way its lines are asked at the numbers they carry
    /// (none: any roll), and no search for rolls as high as its own follows.</summary>
    (TabletPrice? Price, TabletAsk? Needs) Step(TabletItem t, DateTime since, bool cell = false)
    {
        var hadLines = t.Lines.Count > 0;
        if (!cell) t = OwnOf(t);
        TabletSearch? At(TabletAsk a) => Known(a) is { } s && s.AtUtc >= since ? s : null;
        string Asks(TabletSearch s) => string.Join(", ", s.Cheapest.Select(x => e.Format(x)));
        var floorAsk = t.Ask([]);
        if (At(floorAsk) is not { } floor) return (null, floorAsk);
        var (floorEx, floorUsed) = Pick(floor);
        var floorPrice = new TabletPrice(floorEx, floorEx is null ? floor.Listed == 0 ? "none listed" : $"{floor.Listed} listed, none priced in a known currency"
            : $"median of {floorUsed} cheapest of {floor.Listed} listed", floor, floor.Cheapest);
        if (t.Lines.Count == 0) return (!cell && hadLines ? floorPrice with { Said = floorPrice.Said + "; none of its lines is one of yours" } : floorPrice, null);

        var all = t.Ask(t.Lines, exact: true);
        if (At(all) is not { } whole) return (null, all);
        var cheap = Math.Max((floorEx ?? 0) * 1.5, e.ThresholdEx / 10);
        var lines = cell ? t.Lines.Count == 1 ? "its line" : $"all its {t.Lines.Count} lines"
            : t.Lines.Count == 1 ? "your line from 90% of its roll" : $"your {t.Lines.Count} lines, each from 90% of its roll";
        var whose = cell ? "its" : "your";
        if (whole.Cheapest.Count >= Enough)
        {
            var (ex, used) = Pick(whole);
            return (new TabletPrice(ex, $"median of {used} cheapest of {whole.Listed} with {lines}", whole, whole.Cheapest), null);
        }

        // Few with all its lines. A cheap one among two or more settles it.
        var count = whole.Cheapest.Count;
        if (count >= 2 && First(whole.Cheapest) is { } low && low <= cheap)
            return (new TabletPrice(Math.Max(low, floorEx ?? 0), $"the cheapest of only {whole.Listed} with {lines}", whole, whole.Cheapest), null);
        var reach = First(whole.Cheapest) / 1.25;
        (double Ex, TabletSearch From, string Said)? best = null;
        for (var fewer = 1; fewer <= 2 && t.Lines.Count - fewer >= 1 && best is null; fewer++)
            foreach (var some in Without(t.Lines, fewer))
            {
                if (best?.Ex >= reach) break; // they go for what the ones with all its lines ask: no more to learn
                var ask = t.Ask(some, exact: true);
                if (At(ask) is not { } part) return (null, ask);
                if (part.Cheapest.Count < EnoughFewer) continue;
                var (ex, used) = Pick(part);
                var at = part.Cheapest.Count >= Enough ? ex : First(part.Cheapest);
                if (at > (best?.Ex ?? 0))
                    best = (at!.Value, part, (part.Cheapest.Count >= Enough ? $"median of {used} cheapest of {part.Listed}" : $"the cheapest of only {part.Listed}")
                                            + $" with {some.Count} of {whose} {t.Lines.Count} lines ({string.Join("; ", some.Select(l => l.Text))})");
            }
        var found = best is { } b && b.Ex > (floorEx ?? 0) ? new TabletPrice(b.Ex, b.Said, b.From, b.From.Cheapest) : floorPrice;
        var none = whole.Listed == 0 ? $"; none listed with {lines}" : $"; only {whole.Listed} listed with {lines} ({Asks(whole)})";
        if (count >= 3 && First(whole.Cheapest) is { } dear && dear >= (found.Ex ?? 0))
            return (new TabletPrice(dear, $"the cheapest of only {whole.Listed} with {lines} ({Asks(whole)})", whole, whole.Cheapest), null);
        // Two or more with every line for less than some of its lines go for: no one pays more than the second of them.
        if (count >= 2 && whole.Cheapest[1] < found.Ex)
            return (new TabletPrice(whole.Cheapest[1], $"the second cheapest of only {whole.Listed} with {lines} ({Asks(whole)})", whole, whole.Cheapest), null);
        return (found with { Said = found.Said + none, AtLeast = count == 0 || First(whole.Cheapest) > found.Ex * 1.25 }, null);
    }

    /// <summary>The tablet's price from what is at hand; null when it needs a search. oldest: only searches made after it count (else those still fresh).</summary>
    public TabletPrice? Settled(TradeItem item, DateTime? oldest = null) =>
        TabletItem.Of(item) is { } t ? Step(t, oldest ?? DateTime.UtcNow - FreshFor).Price : null;

    /// <summary>True when pricing it needs no search now: some of its uses are spent, or what is at hand settles it. table: priced as a page or tab prices it
    /// (round 80, TableSettled).</summary>
    public bool IsFree(TradeItem item, bool table = false) => TabletStats.IsSpent(item) || (table ? TableSettled(item) : Settled(item)) is not null;

    /// <summary>
    /// About how many searches these tablets need now: each base and rarity once, then what the tablets that are not settled take each.
    /// CLAUDE-CHOICE(tablet-searches-about): one with two lines or more counts as 2, one with a single line as 1 (measured 12-17 with 13 made-up tablets: 25
    /// searches, 3 of them the bases' own, none more than 3) | IMPLIES: the number said before a run is an estimate; a page of cheap tablets takes fewer.
    /// </summary>
    public int SearchesAbout(IEnumerable<TradeItem> items, bool table = false)
    {
        if (table) return TableSearchesAbout(items);
        var since = DateTime.UtcNow - FreshFor;
        var open = items.Where(i => TabletStats.IsTablet(i) && !IsFree(i)).Select(i => OwnOf(TabletItem.Of(i)!)).DistinctBy(t => t.Ask(t.Lines, exact: true)).ToList();
        var floors = open.Select(t => t.Ask([])).Distinct().Count(a => !(Known(a) is { } k && k.AtUtc >= since));
        return floors + open.Where(t => t.Lines.Count > 0).Sum(t => Math.Min(t.Lines.Count, 2));
    }

    /// <summary>A tablet's price, with the searches it still needs. listings: one tablet he asked about himself, whose page lists what it was compared with - a saved
    /// price (data/tablet-prices.json keeps no listings) is then searched again, once. Round 80: any other (a page's, a tab's) is priced from the table
    /// (TableStep), so many tablets share their searches.</summary>
    public async Task<PriceResult> PriceAsync(TradeItem item, CancellationToken ct = default, bool listings = false, DateTime? since = null)
    {
        if (TabletStats.IsSpent(item))
            return new PriceResult("not-full", null, 0, $"{TabletStats.UsesOf(item)} of {TabletStats.FullUses(item)} uses left: only full tablets are priced") { League = e.Settings.League };
        var t = TabletItem.Of(item)!;
        var oldest = since ?? DateTime.UtcNow - FreshFor;
        var cellsOldest = since ?? DateTime.UtcNow - CellsFreshFor;
        try
        {
            TabletPrice? price;
            while (true)
            {
                (price, var needs) = listings ? Step(t, oldest) : TableStep(t, cellsOldest, oldest);
                if (needs is null) break;
                await SearchAsync(needs, ct);
            }
            if (listings && price!.From is { Listed: > 0, Listings.Count: 0 })
            {
                await SearchAsync(price.From.Ask, ct);
                price = (listings ? Step(t, oldest) : TableStep(t, cellsOldest, oldest)).Price ?? price;
            }
            return Result(t, price!);
        }
        catch (TradeException ex) { return new PriceResult("error", null, 0, ex.Message) { League = e.Settings.League }; }
    }

    /// <summary>The price as an item's: how it was found and what was compared, in words.</summary>
    public PriceResult Result(TabletItem t, TabletPrice p)
    {
        var s = p.From;
        var sellers = s.Sellers switch { "securable" => "; instant buyout sellers only", "onlineleague" or "online" => "; in person sellers only", _ => "" };
        var first = First(p.Asks);
        var one = first is { } f ? e.ExPer(e.FormatUnit(f)) ?? f : 0;
        return new PriceResult("tablet", p.Ex, s.Listed,
            $"{p.Said} - compared: {(t.Name.Length > 0 ? t.Name : $"{t.Rarity.ToLowerInvariant()} {t.Type}")}, all {t.Full} use{(t.Full == 1 ? "" : "s")} left{sellers}; searched {s.AtUtc.ToLocalTime():HH:mm}"
            + (t.Unknown > 0 ? $"; {t.Unknown} of its lines {(t.Unknown == 1 ? "is" : "are")} not on the trade site's list, so not counted" : ""))
        {
            League = s.League, SearchId = s.SearchId, Listings = s.Listings, AtLeast = p.AtLeast,
            // As the Waystones' (TwoPrices' undercut-price): 5% under the cheapest, or one of its currency when that is less.
            Undercut = p.Ex is null || first is null ? null : first - Math.Min(one, first.Value * 0.05), UndercutOf = first is { } u ? $"under the cheapest, {e.Format(u)}" : "none is listed",
            Measures = t.Lines.Select(l => new Measure(e.Stats.TextForKey(l.Key) ?? l.Text, new Dictionary<string, double> { [l.Key] = 1 })).ToList(),
        };
    }

    /// <summary>The trade search: full ones of the base and rarity (a unique by its name), with each line asked for, one listing a seller, the cheapest first.
    /// VERIFIED 12-16: the site has two entries of the same words for an additional Shrine, Strongbox, Essence or Azmeri Spirit (an Overseer tablet's and the
    /// others'): either counts.</summary>
    /// <remarks>Round 125, Dillon 12-28 17:14 UTC on the Buy maps page's tablets: "Can we introduce a or button for the by maps? Because I'm really fine with
    /// monster rarity or rare monsters." Any: every asked line goes into ONE count group of at least 1 (the site's "Count" with Min 1), so a tablet
    /// with any of them is listed; each line keeps its least roll.
    /// CLAUDE-CHOICE(buy-or-all-lines): the Or takes in every ticked line, not a group picked among them | IMPLIES: "Monster Rarity or Rare Monsters, and
    /// Item Rarity" cannot be asked in one search; ticking three lines with Or asks for any one of the three.</remarks>
    public JsonObject QueryFor(TabletAsk a)
    {
        var stats = new JsonArray();
        if (a.Uses > 1) stats.Add(UsesGroup(a.Uses));
        var every = new JsonArray();
        var anyOf = new JsonArray();
        foreach (var part in a.Lines.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (key, value) = part.Split(':') is [var k, var v] ? (k, double.Parse(v, CultureInfo.InvariantCulture)) : (part, (double?)null);
            JsonObject Filter(string id) => value is not { } n ? new JsonObject { ["id"] = id }
                : new JsonObject { ["id"] = id, ["value"] = new JsonObject { [n < 0 ? "max" : "min"] = n } }; // "20% reduced" is the site's -20: lower is better
            var ids = e.Stats.AlikeForMaps(key);
            if (a.Any) foreach (var id in ids) anyOf.Add(Filter(id));
            else if (ids.Count == 1) every.Add(Filter(ids[0]));
            else stats.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = new JsonArray(ids.Select(i => (JsonNode)Filter(i)).ToArray()) });
        }
        if (anyOf.Count > 0) stats.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = anyOf });
        if (every.Count > 0) stats.Add(new JsonObject { ["type"] = "and", ["filters"] = every });
        var q = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = Sellers },
            ["type"] = a.Type,
            ["filters"] = new JsonObject
            {
                ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = "map.tablet" }, ["rarity"] = new JsonObject { ["option"] = a.Rarity.ToLowerInvariant() } } },
                ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["collapse"] = new JsonObject { ["option"] = "true" } } },
            },
        };
        if (a.Name.Length > 0) q["name"] = a.Name;
        if (stats.Count > 0) q["stats"] = stats;
        return new JsonObject { ["query"] = q, ["sort"] = new JsonObject { ["price"] = "asc" } };
    }

    /// <summary>The site's "uses remaining" total, at least this many.</summary>
    public static JsonObject UsesGroup(int uses) => new()
    {
        ["type"] = "and",
        ["filters"] = new JsonArray(new JsonObject { ["id"] = "pseudo.pseudo_number_of_uses_remaining", ["value"] = new JsonObject { ["min"] = uses } }),
    };

    /// <summary>The search made now (two asked at once share one).</summary>
    async Task<TabletSearch> SearchAsync(TabletAsk a, CancellationToken ct)
    {
        Task<TabletSearch> going;
        lock (_lock)
            if (!_going.TryGetValue(a, out going!)) _going[a] = going = MakeAsync(a, ct);
        try { return await going; }
        finally { lock (_lock) if (_going.GetValueOrDefault(a) == going) _going.Remove(a); }
    }

    async Task<TabletSearch> MakeAsync(TabletAsk a, CancellationToken ct)
    {
        await Task.Yield(); // never under the caller's lock
        var (league, sellers) = (e.Settings.League, Sellers);
        var search = await e.Trade.SearchAsync(league, QueryFor(a), ct);
        var fetched = search.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(search, search.Ids.Take(10), ct);
        var account = e.Settings.AccountName.Trim();
        var listings = fetched.Where(l => (account.Length == 0 || !string.Equals(l.Account, account, StringComparison.OrdinalIgnoreCase)) && !TabletStats.IsSpent(l.Item)).ToList();
        var prices = listings.Where(l => l.Price is not null).Select(l => e.ToExalted(l.Price!)).OfType<double>().Where(x => x > 0 && double.IsFinite(x)).Order().ToList();
        var made = new TabletSearch(league, sellers, a, prices, Math.Max(0, search.Total - (fetched.Count - listings.Count)), DateTime.UtcNow, search.Id) { Listings = listings };
        lock (_lock) _searches[Key(league, sellers, a)] = made;
        Save();
        Log.Info($"Tablets{(RequestGuard.InBackgroundNow ? " (background)" : "")}, {a.Rarity.ToLowerInvariant()} {(a.Name.Length > 0 ? a.Name : a.Type)}, {a.Count} line{(a.Count == 1 ? "" : "s")}{(a.Lines.Contains(':') ? " (some at set rolls)" : "")}: "
                 + $"{(Pick(made).Ex is { } ex ? e.Format(ex) : "no price")}, {made.Listed} listed");
        return made;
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
                foreach (var s in JsonSerializer.Deserialize<List<TabletSearch>>(File.ReadAllText(FileName)) ?? [])
                    _searches[Key(s.League, s.Sellers, s.Ask)] = s;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Warn($"The tablets' saved prices were not read ({ex.Message.TrimEnd('.')}); they are searched again.");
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
            Log.Warn($"The tablets' prices were not saved ({ex.Message.TrimEnd('.')}).");
        }
    }
}
