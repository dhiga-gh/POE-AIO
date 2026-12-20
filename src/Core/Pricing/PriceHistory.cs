using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// The header tiles' price history (Dillon 12-14: "Can we build in a feature where if you click on one of the top cells, it gives you like a bit of a
/// longer history for it all? Like you can see a trend, like a trend graph for that thing to see how it's been rising." / "Would love on the little pop-up
/// too to have the different time scales. So like by week, by hour, and by day."): every item's price in exalts, as each hourly pull works it out
/// (CurrencyRates: its newest trades in the market it trades most in), for one league.
/// Two files in data\price-history: hours.jsonl, one line a pull, kept 7 days; days.jsonl, one line a finished day (the mean of its hours), kept a year.
/// CLAUDE-CHOICE(history-files): an hour's line holds every item the exchange priced (about 700 in a new league, about 32 KB), its id without
/// "Metadata/Items/" | IMPLIES: any item put on a tile later has its history too; the two files stay near 5 MB and 12 MB.
/// CLAUDE-CHOICE(history-day-mean): a day is the mean of its hours' prices, a week the mean of its days (Monday to Sunday, this PC's time) | IMPLIES: a
/// day's point is its typical price, not its last.
/// </summary>
public sealed class PriceHistory
{
    public const int HourDays = 7, KeepDays = 366;

    /// <summary>
    /// The way the exchange's prices were worked out, on every line of its two files ("v"): 2 since 12-16 (rate-busiest-market, rate-newest-trades); a
    /// line without it is 1.
    /// CLAUDE-CHOICE(history-version): a line of an older way is left out, so the fill (Engine.FillHistoryAsync) works its hour out again from GGG's
    /// history - Dillon 12-16 07:24 UTC, of the chart: "You're saying that the price of Omens of Light are tanking ... they're not." The two files are
    /// copied once, as hours.v1.jsonl and days.v1.jsonl, before the first line is written | IMPLIES: the first start after the change fills the chart
    /// in again in the background (about 2 minutes, GGG's CDN, not the trade site); the uniques' files are searches, not this, and stay.
    /// </summary>
    public const int Version = 2;
    const string Prefix = "Metadata/Items/";

    /// <summary>One point: when (this PC's time: the pull's hour end, or a day's or a week's start), one item's price in exalts and one divine's and one
    /// chaos's at that point (to show it in either); Partial for today or this week, still filling.</summary>
    public sealed record Point(DateTime Local, double Ex, double DivineEx, double ChaosEx, int Hours, bool Partial);

    readonly object _lock = new();
    readonly SortedDictionary<long, Dictionary<string, double>> _hours = [];  // a pull's hour end (unix seconds) -> id -> ex
    readonly SortedDictionary<DateOnly, (int Hours, Dictionary<string, double> Prices)> _days = [];
    public string League { get; }

    /// <summary>What the two files' names start with: "" for the exchange's prices, "uniques-" for the uniques' (TrackedUniques, round 52).</summary>
    readonly string _files;

    PriceHistory(string league, string files) => (League, _files) = (league, files);

    static string Dir => Paths.Data("price-history");
    string HoursFile => Path.Combine(Dir, _files + "hours.jsonl");
    string DaysFile => Path.Combine(Dir, _files + "days.jsonl");

    /// <summary>The league's history from the two files (a line of another league is kept in the file, not read); a line that does not read is skipped and logged once.</summary>
    public static PriceHistory Load(string league, string files = "")
    {
        var h = new PriceHistory(league, files);
        int bad = 0, old = 0;
        bool Old(JsonObject o) => files.Length == 0 && ((int?)o["v"] ?? 1) < Version && ++old > 0;
        foreach (var line in Lines(h.HoursFile))
            try
            {
                var o = JsonNode.Parse(line)?.AsObject();
                if (o is null || (string?)o["l"] != league || o["t"] is null || o["p"] is not JsonObject p || Old(o)) continue;
                h._hours[(long)o["t"]!] = Prices(p);
            }
            catch (JsonException) { bad++; }
        foreach (var line in Lines(h.DaysFile))
            try
            {
                var o = JsonNode.Parse(line)?.AsObject();
                if (o is null || (string?)o["l"] != league || o["p"] is not JsonObject p || Old(o)
                    || !DateOnly.TryParseExact((string?)o["d"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
                h._days[d] = ((int?)o["n"] ?? 0, Prices(p));
            }
            catch (JsonException) { bad++; }
        if (bad > 0) Log.Warn($"Price history: {bad} lines of {Dir} do not read; they are left out.");
        if (old > 0)
        {
            foreach (var f in new[] { h.HoursFile, h.DaysFile })
                if (File.Exists(f) && Path.ChangeExtension(f, ".v1.jsonl") is var kept && !File.Exists(kept)) File.Copy(f, kept);
            Log.Info($"Price history: {old} lines worked out the old way (before 12-16) are left out and worked out again; the old files are kept as *.v1.jsonl.");
        }
        return h;
    }

    static IEnumerable<string> Lines(string file) => File.Exists(file) ? File.ReadLines(file).Where(l => l.Length > 0) : [];

    static Dictionary<string, double> Prices(JsonObject p)
    {
        var d = new Dictionary<string, double>(p.Count, StringComparer.Ordinal);
        foreach (var (k, v) in p)
            if (v is JsonValue jv && jv.TryGetValue<double>(out var x)) d[k] = x;
        return d;
    }

    static string Short(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) ? id[Prefix.Length..] : id;
    static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();
    static DateTime LocalOf(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
    static DateOnly DayOf(long unix) => DateOnly.FromDateTime(LocalOf(unix - 1)); // a pull ending at midnight belongs to the day before

    public bool HasHour(DateTime endUtc) { lock (_lock) return _hours.ContainsKey(Unix(endUtc)); }
    /// <summary>The hour is saved and holds this item.</summary>
    public bool HasHour(DateTime endUtc, string id) { lock (_lock) return _hours.TryGetValue(Unix(endUtc), out var p) && p.ContainsKey(Short(id)); }
    public bool HasDay(DateOnly day) { lock (_lock) return _days.ContainsKey(day); }
    public int HourCount { get { lock (_lock) return _hours.Count; } }
    public DateTime? First { get { lock (_lock) return _days.Count > 0 ? _days.Keys.First().ToDateTime(TimeOnly.MinValue) : _hours.Count > 0 ? LocalOf(_hours.Keys.First()) : null; } }

    /// <summary>A pull's prices (the rates as it worked them out), once per hour end. Written at once unless <paramref name="write"/> is false (the
    /// fill writes its hours together, Save).</summary>
    public bool AddHour(CurrencyRates rates, bool write = true)
    {
        if (rates.AsOfUtc == default) return false;
        var t = Unix(rates.AsOfUtc);
        var prices = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var r in rates.All.Values)
            if (r.Id != CurrencyRates.ExaltedId && double.IsFinite(r.Ex) && r.Ex > 0) prices[Short(r.Id)] = double.Parse(r.Ex.ToString("G6", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (prices.Count == 0) return false;
        lock (_lock)
        {
            if (_hours.ContainsKey(t)) return false;
            _hours[t] = prices;
            if (write)
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(HoursFile, HourLine(t, prices) + "\n");
                Fold(prune: true);
            }
        }
        return true;
    }

    /// <summary>
    /// Prices put in an hour that may hold some already (the uniques' searches come one after another, round 52): the first of the hour adds its line, a
    /// later one puts its own in and the hours are written again (their file is small: 7 days of a few numbers). A price the hour has is kept.
    /// </summary>
    public void Merge(DateTime endUtc, IReadOnlyDictionary<string, double> prices)
    {
        var t = Unix(endUtc);
        lock (_lock)
        {
            var had = _hours.TryGetValue(t, out var hour);
            hour = had ? new Dictionary<string, double>(hour!, StringComparer.Ordinal) : new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (id, ex) in prices)
                if (double.IsFinite(ex) && ex > 0) hour.TryAdd(Short(id), double.Parse(ex.ToString("G6", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
            if (hour.Count == 0) return;
            _hours[t] = hour;
            Directory.CreateDirectory(Dir);
            if (had) Rewrite(HoursFile, _hours.Select(x => HourLine(x.Key, x.Value)));
            else File.AppendAllText(HoursFile, HourLine(t, hour) + "\n");
            Fold(prune: true);
        }
    }

    /// <summary>After a fill: every finished day folded, the hours older than 7 days dropped, both files written whole.</summary>
    public void Save()
    {
        lock (_lock)
        {
            Fold(prune: false);
            DropOld();
            Directory.CreateDirectory(Dir);
            Rewrite(HoursFile, _hours.Select(x => HourLine(x.Key, x.Value)));
            Rewrite(DaysFile, _days.Select(x => DayLine(x.Key, x.Value.Hours, x.Value.Prices)));
        }
    }

    /// <summary>Another league's lines are kept as they are: only this league's are written again.</summary>
    void Rewrite(string file, IEnumerable<string> mine)
    {
        var others = Lines(file).Where(l => !l.Contains("\"l\":" + JsonSerializer.Serialize(League), StringComparison.Ordinal));
        var tmp = file + ".tmp";
        File.WriteAllLines(tmp, others.Concat(mine));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>The line's "v" (Version), the exchange's two files only.</summary>
    string V => _files.Length == 0 ? $"\"v\":{Version}," : "";
    string HourLine(long t, Dictionary<string, double> p) => $"{{\"t\":{t},\"l\":{JsonSerializer.Serialize(League)},{V}\"p\":{JsonSerializer.Serialize(p)}}}";
    string DayLine(DateOnly d, int n, Dictionary<string, double> p) =>
        $"{{\"d\":\"{d:yyyy-MM-dd}\",\"l\":{JsonSerializer.Serialize(League)},\"n\":{n},{V}\"p\":{JsonSerializer.Serialize(p)}}}";

    /// <summary>Every finished day with hours and no line yet becomes a day (the mean of its hours); with prune, an hour line older than 7 days (and a
    /// day older than a year) is dropped and the files written again once a day.</summary>
    void Fold(bool prune)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var added = new List<DateOnly>();
        foreach (var day in _hours.Keys.Select(DayOf).Distinct().Where(d => d < today && !_days.ContainsKey(d)).ToList())
        {
            _days[day] = Mean(_hours.Where(x => DayOf(x.Key) == day).Select(x => x.Value).ToList());
            added.Add(day);
        }
        if (!prune) return;
        Directory.CreateDirectory(Dir);
        if (added.Count > 0) File.AppendAllLines(DaysFile, added.Select(d => DayLine(d, _days[d].Hours, _days[d].Prices)));
        var cut = Unix(DateTime.UtcNow.AddDays(-HourDays - 1));
        if (_hours.Keys.FirstOrDefault() is var oldest && oldest > 0 && oldest < cut)
        {
            DropOld();
            Rewrite(HoursFile, _hours.Select(x => HourLine(x.Key, x.Value)));
            Rewrite(DaysFile, _days.Select(x => DayLine(x.Key, x.Value.Hours, x.Value.Prices)));
        }
    }

    void DropOld()
    {
        var cut = Unix(DateTime.UtcNow.AddDays(-HourDays));
        foreach (var t in _hours.Keys.Where(t => t < cut).ToList()) _hours.Remove(t);
        var dayCut = DateOnly.FromDateTime(DateTime.Now.AddDays(-KeepDays));
        foreach (var d in _days.Keys.Where(d => d < dayCut).ToList()) _days.Remove(d);
    }

    static (int, Dictionary<string, double>) Mean(IReadOnlyList<Dictionary<string, double>> hours)
    {
        var sum = new Dictionary<string, (double Total, int N)>(StringComparer.Ordinal);
        foreach (var h in hours)
            foreach (var (k, v) in h)
            {
                var s = sum.GetValueOrDefault(k);
                sum[k] = (s.Total + v, s.N + 1);
            }
        return (hours.Count, sum.ToDictionary(x => x.Key, x => double.Parse((x.Value.Total / x.Value.N).ToString("G6", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
            StringComparer.Ordinal));
    }

    static Point? PointOf(DateTime local, Dictionary<string, double> p, string id, int hours, bool partial) =>
        p.TryGetValue(Short(id), out var ex)
            ? new Point(local, ex, p.GetValueOrDefault(Short(CurrencyRates.DivineId), double.NaN), p.GetValueOrDefault(Short(CurrencyRates.ChaosId), double.NaN), hours, partial)
            : null;

    /// <summary>An item's price at every pull saved (the last 7 days), oldest first.</summary>
    public List<Point> Hourly(string id)
    {
        lock (_lock) return _hours.Select(x => PointOf(LocalOf(x.Key), x.Value, id, 1, false)).OfType<Point>().ToList();
    }

    /// <summary>An item's price a day: each finished day's mean, then today so far (Partial), oldest first.</summary>
    public List<Point> Daily(string id)
    {
        lock (_lock)
        {
            var list = _days.Select(x => PointOf(x.Key.ToDateTime(TimeOnly.MinValue), x.Value.Prices, id, x.Value.Hours, false)).OfType<Point>().ToList();
            var today = DateOnly.FromDateTime(DateTime.Now);
            var todays = _hours.Where(x => DayOf(x.Key) >= today).Select(x => x.Value).ToList();
            if (todays.Count > 0 && Mean(todays) is var (n, p) && PointOf(today.ToDateTime(TimeOnly.MinValue), p, id, n, true) is { } now) list.Add(now);
            return list;
        }
    }

    /// <summary>An item's price a week (Monday to Sunday): the mean of its days, the week still running Partial, oldest first.</summary>
    public List<Point> Weekly(string id)
    {
        var days = Daily(id);
        static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        var thisWeek = Monday(DateTime.Now);
        return days.GroupBy(d => Monday(d.Local)).OrderBy(g => g.Key).Select(g => new Point(g.Key, g.Average(d => d.Ex), Avg(g.Select(d => d.DivineEx)),
            Avg(g.Select(d => d.ChaosEx)), g.Sum(d => d.Hours), g.Key >= thisWeek)).ToList();

        static double Avg(IEnumerable<double> v) => v.Where(double.IsFinite).DefaultIfEmpty(double.NaN).Average();
    }
}
