namespace PoE2PriceTool.Monitoring;

/// <summary>
/// One price a tracked listing was seen at: the first (Kind First) or a change of price found by a run's comparison (Dropped or Raised), with the run's
/// time, the price as listed, its exalts at that run's rates, the listing id and whether the change kept the id.
/// </summary>
public sealed record MonitorStep(DateTime Time, double? Amount, string Currency, double? Ex, string Id, bool SameId, string Kind)
{
    public const string First = "first";
    public bool IsChange => Kind != First;
}

/// <summary>
/// One listing followed from run to run since the monitor first saw it - Dillon 12-07 07:41 UTC: "it's tracking what items are in the first pull, and
/// then it checks again for the items from the second pull ... that's the same item, same user, same. Like affixes and values sort of thing, and it
/// matches it" / "Then we compare it to the original price" / "When I say full history, I mean specifically the full history for that item since we
/// started tracking it." Matched as the comparison matches (MonitorService.Compare: its lines and its seller). Immutable: the history replaces a track
/// when it changes, so the window can hold one while a run goes on.
/// </summary>
public sealed record MonitorTrack(string Key, DateTime FirstSeen, IReadOnlyList<MonitorStep> Steps, DateTime LastSeen, string LastId, double? LastAmount,
    string LastCurrency, DateTime? GoneAt)
{
    /// <summary>What the page keeps a track open by: its lines, seller and first-seen time.</summary>
    public string Identity => MonitorHistory.IdentityOf(Key, FirstSeen);

    public MonitorStep FirstStep => Steps[0];

    /// <summary>Every price change seen, a new listing id or the same - CLAUDE'S READING (his 07:41 "relisted 3 times", confirmed): the count of them.</summary>
    public int Changes => Steps.Count - 1;

    /// <summary>The price changes seen up to a run's time (a card of an older run counts those of its own time).</summary>
    public int ChangesUpTo(DateTime time) => Steps.Count(s => s.IsChange && s.Time <= time);

    /// <summary>
    /// A listing's price against the price this track was first seen at, in the listing's own currency (his 07:41 "plus 10" / "minus 20") and in
    /// percent; null with no price.
    /// CLAUDE-CHOICE(monitor-change-other-currency): when the first price is in another currency, both are put in exalts at ONE set of rates (rates: the
    /// run's own, one-set-of-rates) and the difference is given in the listing's currency at that rate; with no rate for one of them, no change |
    /// IMPLIES: "250 div" relisted as exalts reads as its worth in exalts against 250 div at the latest run's divine rate, never at two runs' rates.
    /// </summary>
    public (double Amount, string Currency, double? Percent)? ChangeFromFirst(MonitorListing now, MonitorRates? rates)
    {
        var first = FirstStep;
        if (now.Amount is not { } a || first.Amount is not { } f) return null;
        if (string.Equals(now.Currency, first.Currency, StringComparison.OrdinalIgnoreCase))
            return (a - f, now.Currency, f != 0 ? (a / f - 1) * 100 : null);
        if (rates is null || rates.Ex(now) is not { } exNow || a == 0) return null;
        if (rates.Ex(new MonitorListing { Amount = f, Currency = first.Currency }) is not { } exFirst || exFirst == 0) return null;
        var perUnit = exNow / a;
        return (a - exFirst / perUnit, now.Currency, (exNow / exFirst - 1) * 100);
    }
}

/// <summary>A run's listed prices, by currency: the median of the run's listings priced in it and how many there were; and the run's one set of rates
/// (its record's stored rates, else its listings' own - one-set-of-rates), so a card can value two prices at the rates of the run that last saw it.</summary>
public sealed record MonitorLevel(DateTime Time, IReadOnlyDictionary<string, (double Median, int Count)> ByCurrency, IReadOnlyDictionary<string, double> Rates,
    string? Sellers = null);

/// <summary>A listing counted gone and not come back, its last listed price, and the run that last saw it (it is sold once it stayed away the back
/// window - MonitorMemory.StayedAway, T78).</summary>
public sealed record MonitorSoldPrice(DateTime Time, string Key, double Amount, string Currency, DateTime LastSeen);

/// <summary>
/// Which way the market moves (the page's header) - Dillon 12-07 07:35 UTC: "Again then in header some indication how market is moving"; 07:41: "it
/// should tell you the percentage it's fallen since the monitor started. And then the percentage per hour. Or maybe percentage per read ... if you're
/// reading every 30 minutes, for example, then it does it every 30 minutes".
/// Currency: the one most of the latest run's listings use. Now / Start / Previous: the median listed price in it at the latest run, the monitor's first
/// run and the run before the latest. SoldOlder / SoldNewer: the medians of the older and the newer half of the sales in it, once SoldTrendMin have sold.
/// ListedTracked / Lower / Higher: of the listings in the latest run, how many the history follows and how many are now below or above their first price.
/// </summary>
public sealed record MonitorTrend(string Currency, int CountNow, double MedianNow, DateTime TimeNow, DateTime StartTime, double MedianStart,
    DateTime? PreviousTime, double? MedianPrevious, int Sold, double? SoldOlder, double? SoldNewer, int ListedTracked, int ListedLower, int ListedHigher)
{
    /// <summary>
    /// CLAUDE-CHOICE(monitor-trend-min-listings): "since it started" and "per read" show only when both runs compared have at least 5 listings priced
    /// in the main currency; the start is the first run that had 5 or more | IMPLIES: a median of fewer than 5 prices moves by a third or more when one
    /// listing comes or goes, so below 5 the header says how many there are instead of a percent; a monitor whose first run had 3 in divines is followed
    /// from its first run with 5.
    /// </summary>
    public const int MinListings = 5;

    /// <summary>
    /// CLAUDE-CHOICE(monitor-per-hour-gap): no per-hour figure when the two newest runs are under 10 minutes apart (a Run now right after a timed run)
    /// | IMPLIES: one short gap never turns a small move into a large hourly one; monitors that run every 1 or 5 minutes show no per-hour figure.
    /// </summary>
    public const double PerHourMinGapMinutes = 10;

    /// <summary>Since the monitor started, in percent; null while the latest run is the start (or has fewer than MinListings in this currency).</summary>
    public double? SinceStart => CountNow >= MinListings && StartTime < TimeNow && MedianStart > 0 ? (MedianNow / MedianStart - 1) * 100 : null;
    /// <summary>The latest read against the read before, in percent (CLAUDE'S READING, his "percentage per read", confirmed); null when either run has
    /// fewer than MinListings in this currency (the read before is then not given).</summary>
    public double? PerRead => CountNow >= MinListings && MedianPrevious is > 0 ? (MedianNow / MedianPrevious.Value - 1) * 100 : null;
    /// <summary>The per-read figure over the hours between those two reads; null when they are under PerHourMinGapMinutes apart.</summary>
    public double? PerHour => PerRead is { } p && PreviousTime is { } t && (TimeNow - t).TotalMinutes >= PerHourMinGapMinutes ? p / (TimeNow - t).TotalHours : null;
    /// <summary>The newer half of the sales against the older half, in percent; null until SoldTrendMin have sold.</summary>
    public double? SoldChange => SoldOlder is > 0 && SoldNewer is { } n ? (n / SoldOlder.Value - 1) * 100 : null;
}

/// <summary>
/// Every listing's history since the monitor first saw it, its runs' price levels and its sales - built by folding each run with its comparison
/// (Apply), at load from the whole data file and then after each run.
/// CLAUDE-CHOICE(monitor-history-from-runs): the histories are not written anywhere new: they are worked again from the data file each time the app
/// reads it (every run compared with the run before, as the comparison did then) and brought up to date by each run | IMPLIES: a monitor's old file
/// (written since 12-05) gives every listing's history from its first run; nothing about the file changes; reading a file costs one comparison per run
/// more than before (timed by the check run's HISTORY FILE line).
/// Locked inside: a run applies on the thread pool while the window reads.
/// </summary>
public sealed class MonitorHistory
{
    /// <summary>
    /// CLAUDE-CHOICE(monitor-sold-trend-enough): the sold figures' direction shows once 8 listings in the main currency have sold (two halves of 4) |
    /// IMPLIES: until then the header says how many have sold so far.
    /// </summary>
    public const int SoldTrendMin = 8;

    /// <summary>A track's slot: the history replaces its track (immutable) under the lock.</summary>
    sealed class Slot(MonitorTrack track)
    {
        public MonitorTrack Track = track;
    }

    readonly Lock _lock = new();
    /// <summary>The listings a later comparison can meet as its "before" (the last run's, and sightings within the back window), to their tracks.</summary>
    readonly Dictionary<MonitorListing, (Slot Slot, DateTime Seen)> _byListing = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, List<Slot>> _byIdentity = [];
    readonly List<Slot> _all = [];
    readonly List<MonitorLevel> _levels = [];
    readonly List<MonitorSoldPrice> _sold = [];

    internal static string IdentityOf(string key, DateTime firstSeen) => key + "\n#" + firstSeen.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// One run folded in, with its comparison against the run before (null for the first run): each matched listing carries its track on (a step when
    /// its price dropped or rose), each listing counted gone marks its track gone and adds a sale, a listing found back after it was counted gone takes
    /// its sale out again (gone-then-back), and every listing not matched starts a track.
    /// </summary>
    public void Apply(MonitorRecord r, MonitorComparison? c)
    {
        lock (_lock)
        {
            var carried = new HashSet<MonitorListing>(ReferenceEqualityComparer.Instance);
            if (c != null)
                foreach (var ch in c.Changes)
                {
                    if (ch.Now is { } now && ch.Before is { } before)
                    {
                        var slot = SlotOf(before);
                        var t = slot.Track;
                        var steps = t.Steps;
                        if (ch.Kind is MonitorComparison.Dropped or MonitorComparison.Raised)
                            steps = [.. steps, new MonitorStep(r.Time, now.Amount, now.Currency, now.Ex, now.Id, ch.SameId, ch.Kind)];
                        slot.Track = t with { Steps = steps, LastSeen = r.Time, LastId = now.Id, LastAmount = now.Amount, LastCurrency = now.Currency, GoneAt = null };
                        _byListing[now] = (slot, r.Time);
                        carried.Add(now);
                        if (ch.AfterGone) TakeBackSale(MonitorService.Key(before));
                    }
                    else if (ch.Kind == MonitorComparison.Gone && ch.Before is { } gone)
                    {
                        var slot = SlotOf(gone);
                        slot.Track = slot.Track with { GoneAt = r.Time };
                        if (gone.Amount is { } a) _sold.Add(new MonitorSoldPrice(r.Time, MonitorService.Key(gone), a, gone.Currency, c.Previous.Time));
                    }
                }
            foreach (var l in r.Listings)
            {
                if (carried.Contains(l)) continue;
                var slot = NewSlot(l, r.Time);
                _byListing[l] = (slot, r.Time);
            }
            _levels.Add(LevelOf(r));
            // Only what a later comparison can meet is kept: this run's listings and the sightings within the back window (MonitorMemory).
            foreach (var old in _byListing.Where(kv => r.Time - kv.Value.Seen > MonitorMemory.BackWindow).Select(kv => kv.Key).ToList()) _byListing.Remove(old);
        }
    }

    /// <summary>The newest sale of that listing (lines and seller) taken out - it came back (the summary's gone-then-back).</summary>
    void TakeBackSale(string key)
    {
        var at = _sold.FindLastIndex(s => s.Key == key);
        if (at >= 0) _sold.RemoveAt(at);
    }

    Slot SlotOf(MonitorListing before)
    {
        if (_byListing.TryGetValue(before, out var known)) return known.Slot;
        // Not met before in this history (a sighting it never folded): by its lines, seller and first-seen time, else a track that starts with it.
        if (Pick(before) is { } same) return same;
        return NewSlot(before, before.FirstSeen);
    }

    Slot NewSlot(MonitorListing l, DateTime time)
    {
        var first = new MonitorStep(time, l.Amount, l.Currency, l.Ex, l.Id, false, MonitorStep.First);
        var slot = new Slot(new MonitorTrack(MonitorService.Key(l), l.FirstSeen, [first], time, l.Id, l.Amount, l.Currency, null));
        var id = slot.Track.Identity;
        if (!_byIdentity.TryGetValue(id, out var list)) _byIdentity[id] = list = [];
        list.Add(slot);
        _all.Add(slot);
        return slot;
    }

    /// <summary>
    /// The track of a listing by its lines, seller and first-seen time. CLAUDE-CHOICE(monitor-track-duplicates): when one seller has two identical
    /// items first seen in the same run, the one last seen with this listing id is taken, else the first | IMPLIES: two such copies can swap histories
    /// on a card when both are relisted (none in his files: the HISTORY FILE check counts the tracks).
    /// </summary>
    Slot? Pick(MonitorListing l)
    {
        if (!_byIdentity.TryGetValue(IdentityOf(MonitorService.Key(l), l.FirstSeen), out var list) || list.Count == 0) return null;
        return list.FirstOrDefault(s => s.Track.LastId == l.Id) ?? list[0];
    }

    /// <summary>The history of a listing a card shows (as a run recorded it, or as a sold card read it back); null when it is not tracked.</summary>
    public MonitorTrack? Find(MonitorListing l)
    {
        lock (_lock) return Pick(l)?.Track;
    }

    static MonitorLevel LevelOf(MonitorRecord r)
    {
        var by = new Dictionary<string, (double, int)>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in r.Listings.Where(l => l.Amount is not null && l.Currency.Length > 0).GroupBy(l => l.Currency, StringComparer.OrdinalIgnoreCase))
        {
            var amounts = g.Select(l => l.Amount!.Value).ToList();
            by[g.Key] = (Median(amounts), amounts.Count);
        }
        var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (r.Rates is { } stored) foreach (var (currency, rate) in stored) rates.TryAdd(currency, rate);
        else foreach (var (currency, rate) in MonitorRates.FromListings(r.Listings)) rates.TryAdd(currency, rate);
        return new MonitorLevel(r.Time, by, rates, r.Sellers);
    }

    /// <summary>
    /// The one set of rates of the run at that time (a sold card's: the run that last saw it), or null when no run of that time was folded. Only that
    /// run's rates: a currency it did not price has no rate (never today's).
    /// </summary>
    public MonitorRates? RatesAt(DateTime time)
    {
        lock (_lock)
        {
            var level = _levels.LastOrDefault(l => l.Time == time);
            return level is null ? null : new MonitorRates(new MonitorRecord { Time = time, Rates = new Dictionary<string, double>(level.Rates, StringComparer.OrdinalIgnoreCase) });
        }
    }

    /// <summary>Every track as it stands, for the checks.</summary>
    public IReadOnlyList<MonitorTrack> Tracks()
    {
        lock (_lock) return _all.Select(s => s.Track).ToList();
    }

    static double Median(List<double> values)
    {
        values.Sort();
        var n = values.Count;
        return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2;
    }

    /// <summary>
    /// Which way the market moves, or null before a run priced anything.
    /// CLAUDE-CHOICE(monitor-trend-basis): the listed prices are the median of each run's listings priced in the main currency - the 100 cheapest the
    /// run returns, in their own currency, never converted - now against the monitor's first run, and the latest run against the run before | IMPLIES:
    /// listings in other currencies are left out of it; a cheaper listing coming in or a cheap one selling moves it, not only relistings; how many of
    /// the listings now are below or above their first price is in its tooltip. Every listing is read again each run (T52, 12-07: his three tests
    /// changed his T15 pick (b), under which a listing already held kept the price it was first read at), so a price changed on a kept listing id moves
    /// this figure at the next run; a listing a run could not read counts at the price it was last read at.
    /// CLAUDE-CHOICE(monitor-trend-currency): the main currency is the one most of the latest run's listings are priced in (a tie: the one whose name
    /// comes first); when the first run had none in it, the earliest run that had some is the start | IMPLIES: a market that moved from exalts to divines
    /// is followed in divines from the first run that listed some in divines.
    /// </summary>
    public MonitorTrend? Trend()
    {
        lock (_lock)
        {
            if (_levels.Count == 0) return null;
            var latest = _levels[^1];
            if (latest.ByCurrency.Count == 0) return null;
            // monitor-any-first-run-baseline (T79): only the runs that asked the same sellers as the latest count - from the first "any" run on, the
            // runs before it (online sellers only) are left out of "since it started" and "per read"; a file written before T79 reads as before.
            var from = _levels.FindLastIndex(l => l.Sellers != latest.Sellers) + 1;
            var levels = _levels.Skip(from).ToList();
            var currency = latest.ByCurrency.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key, StringComparer.Ordinal).First().Key;
            // monitor-trend-min-listings: the start is the first run with MinListings or more in the currency, the read before counts only with as many;
            // with none, the start is the latest run itself (no percent).
            static bool Enough(MonitorLevel l, string c) => l.ByCurrency.TryGetValue(c, out var v) && v.Count >= MonitorTrend.MinListings;
            var start = levels.FirstOrDefault(l => Enough(l, currency)) ?? latest;
            MonitorLevel? previous = levels.Count >= 2 && Enough(levels[^2], currency) ? levels[^2] : null;
            // T78: a listing gone less than the back window (6 h, to the latest run) is not a sale yet.
            var sold = _sold.Where(s => string.Equals(s.Currency, currency, StringComparison.OrdinalIgnoreCase) && MonitorMemory.StayedAway(s.Time, latest.Time))
                .Select(s => s.Amount).ToList();
            double? older = null, newer = null;
            if (sold.Count >= SoldTrendMin)
            {
                var half = sold.Count / 2;
                older = Median(sold.Take(half).ToList());
                newer = Median(sold.Skip(sold.Count - half).ToList());
            }
            int tracked = 0, lower = 0, higher = 0;
            foreach (var s in _all)
            {
                var t = s.Track;
                if (t.LastSeen != latest.Time || t.GoneAt != null) continue;
                tracked++;
                var f = t.FirstStep;
                if (t.LastAmount is not { } a || f.Amount is not { } b || !string.Equals(t.LastCurrency, f.Currency, StringComparison.OrdinalIgnoreCase)) continue;
                if (Math.Abs(a - b) <= MonitorService.SameShare * Math.Max(Math.Abs(a), Math.Abs(b))) continue;
                if (a < b) lower++;
                else higher++;
            }
            var now = latest.ByCurrency[currency];
            return new MonitorTrend(currency, now.Count, now.Median, latest.Time, start.Time, start.ByCurrency.TryGetValue(currency, out var s0) ? s0.Median : now.Median, previous?.Time,
                previous?.ByCurrency[currency].Median, sold.Count, older, newer, tracked, lower, higher);
        }
    }

    /// <summary>For the checks: the listings tracked, how many have a price change (a history), the most changes one has, and the changes in all.</summary>
    public (int Tracks, int WithChanges, int Longest, int AllChanges) Counts()
    {
        lock (_lock)
        {
            var changes = _all.Select(s => s.Track.Changes).ToList();
            return (changes.Count, changes.Count(n => n > 0), changes.DefaultIfEmpty(0).Max(), changes.Sum());
        }
    }
}
