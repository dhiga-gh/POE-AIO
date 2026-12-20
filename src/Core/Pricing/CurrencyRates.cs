using System.Globalization;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// One market an item trades in: how many of it traded there (Units) in the newest Hours hours its price rests on, how many of the paying currency
/// changed hands for them (Paid), and its price in exalts at that currency's own rate (Ex); Traded is how many traded there over the whole window.
/// </summary>
public sealed record MarketPrice(string Via, double Units, double Ex, double Paid)
{
    /// <summary>The newest hours the price rests on (rate-newest-trades).</summary>
    public int Hours { get; init; }

    /// <summary>How many traded in this market over the whole window (CurrencyRates.WindowHours, or every hour loaded): what makes it the busiest.</summary>
    public double Traded { get; init; } = Units;

    /// <summary>The paying currency per unit (NaN when nothing traded).</summary>
    public double Each => Units > 0 && Paid > 0 ? Paid / Units : double.NaN;

    /// <summary>
    /// The market's ratio over the window, Dillon 12-06 01:21: "Or I'll say the price is 1 to 6 sort of thing. And then separately, you see the
    /// trades are being done at like 7 Chaos for 42 collarbones sort of thing." - "1 chaos : 6" when one of the paying currency buys several,
    /// "13.5 chaos : 1" when one costs several. GGG's hourly history holds each market's totals (Paid for Units), not single trades, so the
    /// ratio is those totals'. "-" when nothing traded.
    /// </summary>
    public string Ratio
    {
        get
        {
            if (!double.IsFinite(Each)) return "-";
            var word = CurrencyRates.Word(Via);
            return Each >= 1 ? $"{Num(Each)} {word} : 1" : $"1 {word} : {Num(Units / Paid)}";
        }
    }

    // CLAUDE-CHOICE(ratio-digits): a ratio shows 0 decimals from 100, 1 from 10, 2 below (the way Engine.Format shows exalts).
    static string Num(double v) => v.ToString(v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// A price from the Currency Exchange: exalted orbs per unit, from the market it trades the most of in (rate-busiest-market; Via: exalted, divine or
/// chaos) over that market's newest Hours hours ending at AsOfUtc (rate-newest-trades). Markets lists every market it traded in against those three
/// (the divine's chaos market included, though the divine's own price is its exalted market's), for comparison.
/// </summary>
public sealed record Rate(string Id, string Name, double Ex, string Via, double Units, int Hours, DateTime AsOfUtc, IReadOnlyList<MarketPrice> Markets)
{
    /// <summary>
    /// The market where one costs the fewest exalts, Dillon 12-06 01:21: "So like if I want to buy Preserved Collarbone, is it cheapest in
    /// Exalts, Chaos, or Divines?" Null when it traded in none.
    /// CLAUDE-CHOICE(cheapest-any-volume): every market with a trade in the window counts, however few traded there (each row shows how many).
    /// </summary>
    public MarketPrice? Cheapest => Markets.Where(m => m.Units > 0 && double.IsFinite(m.Ex)).MinBy(m => m.Ex);

    /// <summary>The market paying with this currency ("exalted", "chaos", "divine"), or null when nothing traded there.</summary>
    public MarketPrice? Market(string via) => Markets.FirstOrDefault(m => m.Via == via);
}

/// <summary>
/// Prices from GGG's Currency Exchange history: a divine is the divine-exalted market's volume-weighted rate, and every other item takes the
/// volume-weighted rate of the market it traded the most units in over the newest six finished hours - against exalted, divine or chaos - at that
/// currency's rate (poe.ninja's way to pick the market, checked 12-05 on all nine header items; his T9 = B, 12-06 03:13: "Um, cheapest is not most
/// accurate, so let's go B.", B being the market with the most units traded).
/// CLAUDE-CHOICE(rate-method): the busiest market, never a mean of the markets: the first build's way (newest hour first, every market's mean weighted
/// by units) priced a Greater Orb of Transmutation at 3.3 ex - one trader paying a divine for about 112 of them every few hours - where the market
/// they trade most in said 0.12 ex.
/// CLAUDE-CHOICE(rate-newest-trades): a market's price is the mean of its newest hours' trades, as few hours as hold 10 trades and six at most (it was
/// always all six) - Dillon 12-16 07:24 UTC, of an Omen of Light the app had at 5.99 div and the game at 7.86: "so your prices are wrong". VERIFIED on
/// 23 hours of the league: against what the next hour traded at, an item trading 100 or more an hour was 7.7% off (the middle item; 10.6% over six
/// hours, 12.9% the cheapest-market way) | IMPLIES: a price is the last finished hour's for anything that trades 10 an hour, so it follows a rise within the hour and moves
/// more from pull to pull; the saved history is worked out again this way (PriceHistory.Version).
/// CLAUDE-CHOICE(rate-fallback): an item with no trade in the six hours is priced the same way from every hour loaded (24), and its
/// Hours says so.
/// </summary>
public sealed class CurrencyRates
{
    public const string ExaltedId = "Metadata/Items/Currency/CurrencyAddModToRare";
    public const string DivineId = "Metadata/Items/Currency/CurrencyModValues";
    public const string ChaosId = "Metadata/Items/Currency/CurrencyRerollRare";
    public const int WindowHours = 6;
    /// <summary>The trades a market's price rests on at least, when its newest six hours hold them (rate-newest-trades).</summary>
    public const double EnoughUnits = 10;

    readonly Dictionary<string, Rate> _rates = [];
    readonly ItemNames? _names;

    public static readonly CurrencyRates Empty = new(null);
    public DateTime AsOfUtc { get; private set; }
    public double DivineEx => _rates.TryGetValue(DivineId, out var r) ? r.Ex : double.NaN;
    public IReadOnlyDictionary<string, Rate> All => _rates;

    CurrencyRates(ItemNames? names) => _names = names;

    public Rate? ById(string id) => _rates.GetValueOrDefault(id);
    public Rate? ByName(string name) => _names?.Id(name) is { } id ? _rates.GetValueOrDefault(id) : null;

    /// <summary>Units of an item traded against another currency, and how many of that currency changed hands for them.</summary>
    readonly record struct Flow(double Units, double Paid);

    sealed class Window
    {
        public int Hours;
        public DateTime AsOf;
        public readonly Dictionary<(string Item, string Other), Flow> Flows = [];
        /// <summary>The same trades up to the hour that brought them to EnoughUnits (rate-newest-trades), and how many hours that took.</summary>
        public readonly Dictionary<(string Item, string Other), (Flow Flow, int Hours)> Newest = [];
    }

    static Window Sum(IReadOnlyList<HourDigest> newestFirst, string league, int hours)
    {
        var w = new Window { Hours = Math.Min(hours, newestFirst.Count), AsOf = newestFirst[0].EndUtc };
        var n = 0; // the hour being added, the newest 1
        foreach (var hour in newestFirst.Take(hours))
        {
            n++;
            foreach (var m in hour.Markets)
            {
                if (m.League != league || m.VolumeA <= 0 || m.VolumeB <= 0) continue;
                Add(m.A, m.B, m.VolumeA, m.VolumeB);
                Add(m.B, m.A, m.VolumeB, m.VolumeA);
            }
        }
        return w;

        void Add(string item, string other, double units, double paid)
        {
            var key = (item, other);
            var f = w.Flows.GetValueOrDefault(key);
            w.Flows[key] = new Flow(f.Units + units, f.Paid + paid);
            // A market is one line an hour, so a whole hour is in or out.
            if (f.Units < EnoughUnits) w.Newest[key] = (w.Flows[key], n);
        }
    }

    public static CurrencyRates Build(IReadOnlyList<HourDigest> newestFirst, string league, ItemNames names)
    {
        var rates = new CurrencyRates(names);
        if (newestFirst.Count == 0) return rates;
        rates.AsOfUtc = newestFirst[0].EndUtc;
        var recent = Sum(newestFirst, league, WindowHours);
        var all = Sum(newestFirst, league, newestFirst.Count);
        rates._rates[ExaltedId] = new Rate(ExaltedId, names.Name(ExaltedId) ?? "Exalted Orb", 1, "", 0, 0, rates.AsOfUtc, []);
        // The divine from its exalted market only (poe.ninja's divine); then the chaos and every other item, from the market each trades most in
        // (rate-busiest-market, Measure).
        rates.Measure(DivineId, [ExaltedId], recent, all);
        rates.Measure(ChaosId, [ExaltedId, DivineId], recent, all);
        foreach (var id in all.Flows.Keys.Select(k => k.Item).ToHashSet())
            if (!rates._rates.ContainsKey(id)) rates.Measure(id, [ExaltedId, DivineId, ChaosId], recent, all, guard: true);
        rates.ListMarkets(recent);
        return rates;
    }

    /// <summary>
    /// An item's price: the market with the most units over the newest window it traded in.
    /// CLAUDE-CHOICE(rate-busiest-market): replaces rate-cheapest-market (12-11: every item took its cheapest market, after "that is not he price it
    /// should be 15 to 1" of the Greater Essence of Opulence), which undid his T9 = B. Dillon 12-16 07:24 UTC: "You're saying that the price of Omens of
    /// Light are tanking, but when I go ahead and take a look at the game, they're not." VERIFIED on the raw hours: the Omen's exalted market (about 20
    /// an hour, 5.2 to 6.1 div) set the price while its divine market (about 800 an hour) said 7.86, the game's own ratio; of 642 items in two or more
    /// markets 34 were priced at under half their busiest market, Dialla's Desire at 250 ex from one trade where 151 traded at 7,490.
    /// With guard: a cheaper market is taken instead when one costs less than half there AND it trades at least a third as many - the Opulence case
    /// (10 traded for 75 div, 4 for 60 ex), where the markets are both thin and neither is the price | IMPLIES: 5 of the 642 items take it now; the
    /// rows on a tile still say which market is the cheapest.
    /// </summary>
    void Measure(string id, string[] against, Window recent, Window all, bool guard = false)
    {
        foreach (var w in new[] { recent, all })
        {
            var markets = against.Select(other => MarketIn(id, other, w)).OfType<MarketPrice>().Where(m => double.IsFinite(m.Ex)).ToList();
            if (markets.Count == 0) continue;
            var best = markets[0];
            foreach (var m in markets) if (m.Traded > best.Traded) best = m;
            if (guard && markets.Where(m => m.Traded * 3 >= best.Traded && m.Ex * 2 < best.Ex).MinBy(m => m.Ex) is { } cheaper) best = cheaper;
            _rates[id] = new Rate(id, _names?.Name(id) ?? id, best.Ex, best.Via, best.Units, best.Hours, w.AsOf,
                markets.OrderByDescending(m => m.Traded).ToList());
            _windows[id] = w;
            return;
        }
    }

    /// <summary>The item's market paying with another currency over a window, its newest trades (rate-newest-trades) at that currency's rate; null when it
    /// did not trade there.</summary>
    MarketPrice? MarketIn(string id, string other, Window w) =>
        other != id && _rates.TryGetValue(other, out var o) && w.Newest.TryGetValue((id, other), out var n) && n.Flow.Units > 0
            ? new MarketPrice(Short(other), n.Flow.Units, n.Flow.Paid / n.Flow.Units * o.Ex, n.Flow.Paid) { Hours = n.Hours, Traded = w.Flows[(id, other)].Units }
            : null;

    /// <summary>
    /// Every item's Markets made all three paying markets (Dillon 12-06 01:21: "it'd be nice if it just showed all 3 prices under the
    /// sections"), from the window its price came from. No price changes: the divine keeps its exalted market's price. A last pass, since the
    /// divine's chaos market is only known once the chaos is priced.
    /// </summary>
    void ListMarkets(Window recent)
    {
        foreach (var r in _rates.Values.ToList())
        {
            var w = _windows.GetValueOrDefault(r.Id) ?? recent;
            var markets = PayingIds.Select(p => MarketIn(r.Id, p, w)).OfType<MarketPrice>().OrderByDescending(m => m.Traded).ToList();
            _rates[r.Id] = r with { Markets = markets };
        }
        _windows.Clear();
    }

    /// <summary>The window each item's price came from, while building.</summary>
    readonly Dictionary<string, Window> _windows = [];

    static readonly string[] PayingIds = [ExaltedId, ChaosId, DivineId];

    /// <summary>The three paying markets, in the order the header shows them.</summary>
    public static readonly string[] Paying = ["exalted", "chaos", "divine"];

    static string Short(string id) => id switch { ExaltedId => "exalted", DivineId => "divine", ChaosId => "chaos", _ => id };

    /// <summary>The short word for a paying currency in a ratio ("1 chaos : 6").</summary>
    // CLAUDE-CHOICE(ratio-words): ex, chaos and div, the short words the trade site's own price notes use.
    public static string Word(string via) => via switch { "exalted" => "ex", "divine" => "div", _ => via };

    /// <summary>A paying market named for a sentence ("cheapest paying exalts").</summary>
    public static string PayingName(string via) => via switch { "exalted" => "exalts", "divine" => "divines", _ => via };
}

/// <summary>How a price is picked from listings. CLAUDE-CHOICE(price-pick): skip the cheapest (often bait) when four or more, then the median of the next few.</summary>
public static class PricePick
{
    public static (double? Ex, int Used) Pick(IEnumerable<double> exPrices, int skipCheapest, int sampleSize)
    {
        var sorted = exPrices.Where(p => p > 0 && double.IsFinite(p)).Order().ToList();
        if (sorted.Count == 0) return (null, 0);
        var skip = sorted.Count >= 4 ? Math.Min(skipCheapest, sorted.Count - 1) : 0;
        var sample = sorted.Skip(skip).Take(Math.Max(1, sampleSize)).ToList();
        var mid = sample.Count / 2;
        var median = sample.Count % 2 == 1 ? sample[mid] : (sample[mid - 1] + sample[mid]) / 2;
        return (median, sample.Count);
    }
}
