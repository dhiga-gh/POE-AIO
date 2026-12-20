using System.Text.Json;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Filters;

/// <summary>A unique's price: in exalts (null: none listed, none priced in a known currency, or the search failed - Error says), how many are listed, how many
/// of them the price is the median of, when it was searched, and the trade site's id for the search.</summary>
public sealed record UniquePrice(double? Ex, int Listed, int Used, DateTime AtUtc, string SearchId = "", string Error = "");

/// <summary>
/// The Loot filter page's hidden uniques priced (round 70). Dillon 12-18 03:07 UTC: "Can we also build a function to price check uniques that you've hidden to
/// see if they're worth anything?"
/// A loot filter cannot tell the uniques of one base apart (it names the base), so a unique is hidden when its base's unique drops show nowhere in maps. Each
/// such unique is searched by its name - not corrupted, the cheapest first, as the header's uniques are (TrackedUniques.QueryFor), with the Sellers setting as
/// every price check - and priced as every price check is (Engine.PickPrice).
/// Only the page's button searches. Dillon 12-17 (T137): "No, only when you press the button. Otherwise, we don't want to use searches on this."
/// CLAUDE-CHOICE(hidden-uniques-maps): "hidden" is hidden in maps, as the red dot's | IMPLIES: a unique base shown in maps but hidden in the campaign is not
/// searched.
/// CLAUDE-CHOICE(hidden-uniques-only): a press searches only the uniques hidden when it is pressed | IMPLIES: a unique he shows gets no price until it is hidden
/// and the button is pressed again; a price found while it was hidden stays on it.
/// CLAUDE-CHOICE(unique-prices-background): the searches leave 40% of every limit free, as the base prices do | IMPLIES: his own price checks never wait behind
/// them; 300 uniques take about an hour and a half.
/// </summary>
public sealed class FilterUniquePrices(Engine e)
{
    public static string FilePath => Paths.Data("filter-unique-prices.json");

    /// <summary>
    /// The uniques a press searches: every unique that drops on a base whose unique drops show nowhere in maps, each name once (a unique on two bases is one
    /// search: the search names it, not its base), with the base it was found on.
    /// </summary>
    public static IReadOnlyList<(string Base, string Unique)> Hidden(FilterSim sim, FilterItems items) =>
        items.Of(FilterKind.Uniques)
            .Where(i => !FilterWhen.Of(sim, i, "Unique", FilterPlace.Maps).Shows)
            .SelectMany(i => (items.Uniques.GetValueOrDefault(i.Name) ?? []).Select(u => (Base: i.Name, Unique: u)))
            .DistinctBy(x => x.Unique, StringComparer.Ordinal)
            .ToList();

    /// <summary>A unique's search: by name (and its base when it has one only), not corrupted, the Sellers setting, the cheapest first.</summary>
    public static System.Text.Json.Nodes.JsonObject QueryFor(Engine e, string unique) =>
        PoE2PriceTool.Pricing.TrackedUniques.QueryFor(e, unique, e.Settings.Pricing.SellersForChecks);

    // ---------- the prices kept ----------

    sealed class Saved
    {
        public string League { get; set; } = "";
        /// <summary>When the last press that ran to its end finished; null before one has.</summary>
        public DateTime? DoneUtc { get; set; }
        /// <summary>When the last press started.</summary>
        public DateTime? StartedUtc { get; set; }
        public Dictionary<string, UniquePrice> Uniques { get; set; } = new(StringComparer.Ordinal);
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    readonly object _gate = new();
    Saved? _saved;
    int _busy;
    CancellationTokenSource? _stop;

    /// <summary>Raised (on any thread) when a unique has a new price, or a press starts, moves on or ends.</summary>
    public event Action? Changed;

    /// <summary>True while a press runs; Done and Searches say how far it is.</summary>
    public bool Running => Volatile.Read(ref _busy) == 1;
    public int Done { get; private set; }
    public int Searches { get; private set; }

    Saved Kept
    {
        get
        {
            lock (_gate)
            {
                if (_saved is { } s && s.League == e.Settings.League) return s;
                _saved = null;
                try
                {
                    if (File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath), Json) is { } read && read.League == e.Settings.League)
                    {
                        _saved = read;
                        if (UnfinishedOf(read) is { } left)
                            Log.Info($"Loot filter unique prices: the press of {left.StartedUtc.ToLocalTime():MMM d h:mm tt} did not run through - {left.Uniques} uniques priced and kept; Resume on the Loot filter's Uniques page carries on from there.");
                    }
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    Log.Warn($"The loot filter's unique prices were not read ({ex.Message}); they come back at the next press.");
                }
                return _saved ??= new Saved { League = e.Settings.League };
            }
        }
    }

    /// <summary>A unique's price in this league; null before a press has searched it.</summary>
    public UniquePrice? PriceOf(string unique)
    {
        lock (_gate) return Kept.Uniques.GetValueOrDefault(unique);
    }

    /// <summary>The highest price of the uniques named (in exalts), null when none of them has one.</summary>
    public double? Top(IEnumerable<string> uniques)
    {
        lock (_gate)
        {
            var kept = Kept;
            return uniques.Select(u => kept.Uniques.GetValueOrDefault(u)?.Ex).Max();
        }
    }

    /// <summary>When the prices were last searched: the end of the last press that ran through, else the newest price; null with none.</summary>
    public DateTime? FromUtc
    {
        get
        {
            lock (_gate)
            {
                var kept = Kept;
                return kept.DoneUtc ?? (kept.Uniques.Count == 0 ? null : kept.Uniques.Values.Max(p => (DateTime?)p.AtUtc));
            }
        }
    }

    /// <summary>
    /// A press that did not run through (stopped, or the app closed): the uniques it priced and kept, and when it started; null when the last press ran through
    /// or none was made. As the base prices' Resume (Dillon 12-17: "It crashed midway through collecting bases. Is there a way for us to have a resume").
    /// </summary>
    public (int Uniques, DateTime StartedUtc)? Unfinished
    {
        get { lock (_gate) return UnfinishedOf(Kept); }
    }

    static (int Uniques, DateTime StartedUtc)? UnfinishedOf(Saved kept)
    {
        if (kept.StartedUtc is not { } was || kept.DoneUtc is { } done && done >= was) return null;
        return (kept.Uniques.Values.Count(p => p.AtUtc >= was && p.Error.Length == 0), was);
    }

    /// <summary>The app closes: a press still running says so in the log, with what is kept.</summary>
    public void AppCloses()
    {
        if (Running) Log.Info($"Loot filter unique prices: the app closes during the pricing, after {Done} of {Searches} searches; the prices found so far are kept, and Resume on the Uniques page carries on.");
    }

    void Save()
    {
        string text;
        lock (_gate) text = JsonSerializer.Serialize(Kept, Json);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, FilePath, true);
    }

    /// <summary>Stops a press that runs; the prices found so far stay.</summary>
    public void Stop() => _stop?.Cancel();

    /// <summary>
    /// The button: every unique named searched, one search at a time, each price saved as soon as it is found (a stopped press keeps what it found). Does
    /// nothing without the exchange's rates (a listing's price could not be read in exalts), with no names, or while one runs.
    /// CLAUDE-CHOICE(unique-prices-resume): a press after one that did not run through carries on, however long ago; the uniques it priced are not searched
    /// again | IMPLIES: only a press after a finished one searches every hidden unique again, or fresh: true.
    /// </summary>
    public async Task RefreshAsync(IReadOnlyList<string> uniques, bool fresh = false, CancellationToken outer = default)
    {
        if (uniques.Count == 0 || e.Rates.All.Count <= 1 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        using var stop = _stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = stop.Token;
        var league = e.Settings.League;
        var work = uniques.Distinct(StringComparer.Ordinal).ToList();
        var skip = new HashSet<string>(StringComparer.Ordinal);
        lock (_gate)
        {
            var kept = Kept;
            var resume = !fresh && UnfinishedOf(kept) != null;
            var started = resume ? kept.StartedUtc!.Value : DateTime.UtcNow;
            kept.StartedUtc = started;
            if (resume)
                foreach (var u in work)
                    if (kept.Uniques.TryGetValue(u, out var p) && p.AtUtc >= started && p.Error.Length == 0) skip.Add(u);
        }
        (Done, Searches) = (skip.Count, work.Count);
        if (skip.Count > 0) Log.Info($"Loot filter unique prices: carrying on the press that did not run through; {skip.Count} uniques already priced by it.");
        var failed = 0;
        Log.Info($"Loot filter unique prices: {work.Count} hidden uniques, {work.Count - skip.Count} searches, leaving {PoE2PriceTool.Monitoring.MonitorService.Reserve:P0} of every limit free.");
        Changed?.Invoke();
        try
        {
            foreach (var unique in work)
            {
                if (skip.Contains(unique)) continue;
                ct.ThrowIfCancellationRequested();
                UniquePrice found;
                try
                {
                    var (search, listings) = await RequestGuard.InBackground(PoE2PriceTool.Monitoring.MonitorService.Reserve, async () =>
                    {
                        var s = await e.Trade.SearchAsync(league, QueryFor(e, unique), ct);
                        return (s, s.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(s, s.Ids.Take(10), ct));
                    });
                    var (ex, used) = e.PickPrice(listings);
                    found = new UniquePrice(ex, search.Total, used, DateTime.UtcNow, search.Id);
                }
                catch (Exception ex) when (ex is TradeException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    failed++;
                    found = new UniquePrice(null, 0, 0, DateTime.UtcNow, "", ex.Message);
                    Log.Warn($"Loot filter unique price: {unique}: not searched ({ex.Message}).");
                }
                Done++;
                if (league != e.Settings.League) return; // the league was changed: this price is the old league's
                lock (_gate) Kept.Uniques[unique] = found;
                Save();
                Changed?.Invoke();
            }
            lock (_gate) Kept.DoneUtc = DateTime.UtcNow;
            Save();
            Log.Info($"Loot filter unique prices: done, {work.Count - skip.Count} searches{(failed > 0 ? $", {failed} failed (they keep no price until the next press)" : "")}.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Log.Info($"Loot filter unique prices: stopped after {Done} of {Searches}; the prices found so far are kept.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The loot filter's unique prices were not saved ({ex.Message}).");
        }
        finally
        {
            _stop = null;
            Volatile.Write(ref _busy, 0);
            Changed?.Invoke();
        }
    }
}
