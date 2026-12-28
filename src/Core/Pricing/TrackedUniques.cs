using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// The uniques whose price the title bar keeps beside the currencies (round 52). Dillon 12-15 22:45 UTC: "Can you add a feature for this for keeping
/// track of Headhunter and Mageblood uncorrupted prices? You would put them just beside the div and chaos pricing that you put at the top there. Refresh
/// hourly along with the prices of the currencies. And then we want to track it over time too, see if it's going up, how fast it's going up."
/// A unique is not on the Currency Exchange, so each is one trade search an hour (and one request for its ten cheapest listings): the name, not
/// corrupted, the cheapest first. Its price is the one every price check gives (Engine.PickPrice: Settings' "skip the cheapest" and sample size).
/// Each hour's price goes in data\price-history\uniques-hours.jsonl and, a finished day at a time, uniques-days.jsonl (PriceHistory, the currencies' own
/// way: the hours of 7 days, the days of a year), with what a divine and a chaos were worth then, so the line can be drawn in any of the three.
/// CLAUDE-CHOICE(uniques-background): the searches leave 40% of every limit free, as a price monitor's do (MonitorService.Reserve) | IMPLIES: his own price
/// checks never wait behind them; in a busy stretch the two prices come later.
/// CLAUDE-CHOICE(uniques-once-an-hour): one search a name an hour, by this PC's clock; a search that failed is made again at the next look (10 minutes, or
/// Refresh) | IMPLIES: Refresh in the same hour searches only a name that has no price for the hour yet.
/// </summary>
public sealed class TrackedUniques(Engine e)
{
    /// <summary>Every unique the app can track, in the title bar's order. Round 130 (Dillon 12-28: "I also wanted to add one for an uncorrupted temporalis.
    /// But then let's make it so you can toggle them in the settings."): Temporalis added; each is switched on or off in Settings (Settings.TrackedUniquesOff).
    /// Temporalis is on two bases (Silk Robe, Runemastered Silk Robe), so its search names the unique alone, as a price check of it does (QueryFor).</summary>
    public static readonly IReadOnlyList<string> All = ["Headhunter", "Mageblood", "Temporalis"];

    /// <summary>The tracked uniques switched on in Settings, in All's order: the hourly searches and the title bar take only these.</summary>
    public IReadOnlyList<string> On => [.. All.Where(n => !e.Settings.TrackedUniquesOff.Contains(n, StringComparer.OrdinalIgnoreCase))];

    /// <summary>A name's key in the history file, and the key of how many were listed then.</summary>
    public static string IdOf(string name) => "unique:" + name;
    public static string ListedOf(string name) => "listed:" + name;

    /// <summary>A search's answer: the price (null: none listed, none priced, or the search failed - Error says), how many fit, how many of them the price is
    /// the median of, and the trade site's id for the search.</summary>
    public sealed record Look(DateTime AtUtc, double? Ex, int Listed, int Used, string SearchId, string Error);

    readonly ConcurrentDictionary<string, Look> _looks = new(StringComparer.Ordinal);
    readonly object _historyLock = new();
    PriceHistory? _history;
    int _busy;

    /// <summary>Raised (on any thread) when a name has a new price or a search of one failed.</summary>
    public event Action? Changed;

    /// <summary>True while the hour's searches are made or wait for room.</summary>
    public bool Searching => Volatile.Read(ref _busy) == 1;

    /// <summary>The league's saved prices, read again when the league changes.</summary>
    public PriceHistory History
    {
        get
        {
            lock (_historyLock)
                return _history is { } h && h.League == e.Settings.League ? h : (_history = PriceHistory.Load(e.Settings.League, "uniques-"));
        }
    }

    /// <summary>The last search of a name in this league while the app runs; null before the first.</summary>
    public Look? LastLook(string name) => _looks.GetValueOrDefault(e.Settings.League + "|" + name);

    static DateTime HourOf(DateTime utc) => new(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);

    /// <summary>The name's trade search: not corrupted, the cheapest first, sellers as Settings' pricing asks for them.</summary>
    public JsonObject QueryFor(string name) => QueryFor(e, name, e.Settings.Pricing.Status);

    /// <summary>The same search with the sellers given: the Loot filter's hidden uniques (FilterUniquePrices) ask the Sellers setting, as every price check does.</summary>
    public static JsonObject QueryFor(Engine e, string name, string sellers)
    {
        var q = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = sellers },
            ["name"] = name,
        };
        if (e.TradeItems?.UniqueBasesOf(name) is [var only]) q["type"] = only; // as a price check names it; on several bases the name alone
        q["filters"] = new JsonObject { ["misc_filters"] = new JsonObject { ["filters"] = new JsonObject { ["corrupted"] = new JsonObject { ["option"] = "false" } } } };
        return new JsonObject { ["query"] = q, ["sort"] = new JsonObject { ["price"] = "asc" } };
    }

    /// <summary>True when this hour still needs a search of the name: none saved for it, and none that found nothing to price.</summary>
    bool Needed(string name)
    {
        var hour = HourOf(DateTime.UtcNow);
        return !History.HasHour(hour, IdOf(name)) && !(LastLook(name) is { Error: "" } look && HourOf(look.AtUtc) == hour);
    }

    /// <summary>The hour's searches: each name that has no price for this hour yet. Does nothing without the exchange's rates (a listing's price could not be
    /// read in exalts) or while the last call still works.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (e.Rates.All.Count <= 1 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            foreach (var name in On.Where(Needed).ToList())
            {
                var league = e.Settings.League;
                Look look;
                try
                {
                    var (search, listings) = await RequestGuard.InBackground(PoE2PriceTool.Monitoring.MonitorService.Reserve, async () =>
                    {
                        var found = await e.Trade.SearchAsync(league, QueryFor(name), ct);
                        return (found, found.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(found, found.Ids.Take(10), ct));
                    });
                    if (league != e.Settings.League) return; // the league was changed while it waited: the next look searches the new one
                    var (ex, used) = e.PickPrice(listings);
                    look = new Look(DateTime.UtcNow, ex, search.Total, used, search.Id, "");
                    if (ex is { } price) Save(name, price, search.Total, look.AtUtc);
                    Log.Info($"{name}, not corrupted: {(ex is { } v ? $"{e.Format(v)}, the median of {used} of the cheapest of {search.Total} listed" : search.Total == 0 ? "none listed" : $"{search.Total} listed, none priced in a known currency")}.");
                }
                catch (Exception ex) when (ex is TradeException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    look = new Look(DateTime.UtcNow, null, 0, 0, "", ex.Message);
                    Log.Warn($"{name}'s price not searched ({ex.Message}); it is tried again at the next look for prices.");
                }
                _looks[league + "|" + name] = look;
                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The uniques' prices were not saved ({ex.Message}).");
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
            Changed?.Invoke();
        }
    }

    void Save(string name, double ex, int listed, DateTime atUtc)
    {
        var prices = new Dictionary<string, double>(StringComparer.Ordinal) { [IdOf(name)] = ex, [ListedOf(name)] = listed };
        if (Engine.ExPer(e.Rates, "divine") is { } divine) prices[CurrencyRates.DivineId] = divine;
        if (Engine.ExPer(e.Rates, "chaos") is { } chaos) prices[CurrencyRates.ChaosId] = chaos;
        History.Merge(HourOf(atUtc), prices);
    }

    // ---------- is it going up, and how fast ----------

    /// <summary>A price then and now, and the time between.</summary>
    public sealed record Step(double Was, double Now, TimeSpan Over)
    {
        public double Share => Now / Was - 1;
    }

    /// <summary>
    /// The last price against the one nearest to `back` before it; null with one price only, or when the nearest is not near (under half of `back` away, or
    /// over half as much again). `orOldest`: while fewer than that are saved, the oldest one stands in (Over says how long that is).
    /// </summary>
    public static Step? StepOver(IReadOnlyList<(DateTime At, double Value)> points, TimeSpan back, bool orOldest = false)
    {
        if (points.Count < 2) return null;
        var last = points[^1];
        var near = points.Take(points.Count - 1).MinBy(p => Math.Abs((last.At - p.At - back).TotalSeconds));
        var over = last.At - near.At;
        if (over > back * 1.5 || over < back * 0.5 && !orOldest) return null;
        return new Step(near.Value, last.Value, over);
    }

    /// <summary>How fast a price moves: so much a day, and as a share of its mean a day.</summary>
    public sealed record Pace(double PerDay, double ShareAday, TimeSpan Over, int Points);

    /// <summary>
    /// The pace of a run of prices: the straight line that fits them best (least squares), so one odd hour does not set it.
    /// CLAUDE-CHOICE(uniques-pace): it needs 4 prices over 3 hours or more; before that it is too early to say (null).
    /// </summary>
    public static Pace? PaceOf(IReadOnlyList<(DateTime At, double Value)> points)
    {
        if (points.Count < 4) return null;
        var over = points[^1].At - points[0].At;
        if (over < TimeSpan.FromHours(3)) return null;
        var x = points.Select(p => (p.At - points[0].At).TotalDays).ToList();
        double mx = x.Average(), my = points.Average(p => p.Value);
        var sxx = x.Sum(v => (v - mx) * (v - mx));
        if (sxx <= 0 || my <= 0) return null;
        var slope = points.Select((p, i) => (x[i] - mx) * (p.Value - my)).Sum() / sxx;
        return new Pace(slope, slope / my, over, points.Count);
    }
}
