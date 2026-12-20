using System.Text.Json;
using System.Text.Json.Nodes;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// Each affix's tier ranges per item class, learned from the trade site's own listings: every listing names each mod's tier and that
/// tier's roll range (checked 12-05). Kept in tiers.json in the data folder. "Tier 2 or better" becomes "at least tier 2's lowest roll".
/// </summary>
public sealed class TierTable
{
    readonly string _file = Paths.Data("tiers.json");
    readonly Dictionary<string, SortedDictionary<int, double[]>> _table;
    readonly object _lock = new();

    public TierTable()
    {
        try
        {
            _table = File.Exists(_file)
                ? JsonSerializer.Deserialize<Dictionary<string, SortedDictionary<int, double[]>>>(File.ReadAllText(_file)) ?? []
                : [];
        }
        catch (JsonException) { _table = []; }
    }

    static string Key(string scope, string statKey) => $"{scope}|{statKey}";

    /// <summary>Records the tiers on every single-tier line of the item (a line of two mods' sum says nothing about one tier); a hybrid's lines are left out.</summary>
    public void Learn(string scope, TradeItem item)
    {
        // Round 8: a hybrid's line is never learned - the table is kept by stat, so the spear's physical damage and accuracy hybrid's tier 1 (75-79%)
        // stood in for the one-line modifier's tier 1 (170-179%) and "tier 1 or better" asked 75%. A hybrid shows the same mod name and tier on two of
        // the item's lines (ItemPricer.HybridMods' check, live 12-05 on sceptres and bows).
        var hybrids = item.Mods.SelectMany(m => m.Tiers.Where(t => t.Name.Length > 0 && t.Tier.Length > 0).Select(t => (Key: $"{t.Name}|{t.Tier}", Line: m)))
            .GroupBy(x => x.Key).Where(g => g.Select(x => x.Line).Distinct().Count() > 1).Select(g => g.Key).ToHashSet();
        var changed = false;
        lock (_lock)
            foreach (var mod in item.Mods)
            {
                if (mod.StatId is null || mod.Tiers.Count != 1) continue;
                var t = mod.Tiers[0];
                if (t.Number <= 0 || t.Min is null || t.Max is null) continue;
                if (hybrids.Contains($"{t.Name}|{t.Tier}")) continue;
                var key = Key(scope, mod.StatKey);
                if (!_table.TryGetValue(key, out var tiers)) _table[key] = tiers = new();
                // [lowest roll, highest roll, the item level the tier needs (-1 when the listing did not say)].
                var level = t.Level ?? (tiers.TryGetValue(t.Number, out var had) && had.Length > 2 ? (int)had[2] : -1);
                if (!tiers.TryGetValue(t.Number, out var known) || known[0] != t.Min || known[1] != t.Max || known.Length < 3 || known[2] != level)
                {
                    tiers[t.Number] = [t.Min.Value, t.Max.Value, level];
                    changed = true;
                }
            }
        if (changed) Save();
    }

    /// <summary>The lowest roll of tier `tier` for this affix and class, if a listing has shown it.</summary>
    public double? Floor(string scope, string statKey, int tier)
    {
        lock (_lock)
            return _table.TryGetValue(Key(scope, statKey), out var tiers) && tiers.TryGetValue(tier, out var range) ? range[0] : null;
    }

    public IReadOnlyDictionary<int, double[]>? Known(string scope, string statKey)
    {
        lock (_lock) return _table.TryGetValue(Key(scope, statKey), out var t) ? new SortedDictionary<int, double[]>(t) : null;
    }

    /// <summary>A copy of every learned entry ("League|Class|stat" -> its tiers), for the Cli's tiers-check.</summary>
    public List<(string Key, SortedDictionary<int, double[]> Tiers)> Entries()
    {
        lock (_lock) return _table.Select(kv => (kv.Key, new SortedDictionary<int, double[]>(kv.Value))).ToList();
    }

    /// <summary>
    /// Takes out exactly these entries and writes the file, after copying it to `backupFile` (the Cli's tiers-check --fix). Nothing else is touched (his
    /// standing rule, no blanket wipes). Throws when the file cannot be copied or written, or when `backupFile` is already there (an earlier copy is
    /// never written over). Returns how many were taken out.
    /// </summary>
    public int RemoveEntries(IReadOnlyCollection<string> keys, string backupFile)
    {
        lock (_lock)
        {
            if (File.Exists(_file)) File.Copy(_file, backupFile, overwrite: false);
            var removed = keys.Count(k => _table.Remove(k));
            File.WriteAllText(_file, JsonSerializer.Serialize(_table));
            return removed;
        }
    }

    /// <summary>
    /// The best tier (the site's numbering) a stat can roll at this item level, from the tiers listings have shown with the item level each needs:
    /// the first tier, from 1 down, that needs no more than the item's level. Null unless every tier above it is known with its level - a gap could
    /// hide a better one (his T2, 12-05 23:27: "best tier allowed").
    /// </summary>
    public int? BestAllowed(string scope, string statKey, int itemLevel)
    {
        lock (_lock)
        {
            if (!_table.TryGetValue(Key(scope, statKey), out var tiers)) return null;
            for (var n = 1; tiers.TryGetValue(n, out var range); n++)
            {
                if (range.Length < 3 || range[2] < 0) return null;
                if (range[2] <= itemLevel) return n;
            }
            return null;
        }
    }

    /// <summary>
    /// The tier (the trade site's numbering, 1 = the best) whose roll range is exactly this one, if a listing has shown it. A copied item's
    /// advanced text gives each line's range. (The game's own "(Tier: N)" is the same numbering - VERIFIED 12-06 on Woe Bane's five lines - and is
    /// used first when the copy shows it; this is for a line without it.)
    /// </summary>
    public int? TierForRange(string scope, string statKey, double min, double max)
    {
        lock (_lock)
            if (_table.TryGetValue(Key(scope, statKey), out var tiers))
                foreach (var (tier, range) in tiers)
                    if (Math.Abs(range[0] - min) < 0.01 && Math.Abs(range[1] - max) < 0.01) return tier;
        return null;
    }

    /// <summary>
    /// The tier whose range, as listings have shown it, holds this value - for a copied line with no "(min-max)" when RePoE's table does not have the
    /// stat. No search: only what the table already knows. Two tiers holding it: the worse (CLAUDE-CHOICE(value-tier-overlap), as in ModTiers).
    /// </summary>
    public int? TierForValue(string scope, string statKey, double value)
    {
        lock (_lock)
            return _table.TryGetValue(Key(scope, statKey), out var tiers)
                ? tiers.Where(kv => value >= Math.Min(kv.Value[0], kv.Value[1]) - 0.01 && value <= Math.Max(kv.Value[0], kv.Value[1]) + 0.01)
                    .Select(kv => (int?)kv.Key).Max()
                : null;
    }

    /// <summary>
    /// The tier of a range, learning it if needed: one search for the class with the stat inside the range, best first, and one fetch.
    /// CLAUDE-CHOICE(range-tier-learn): once per stat, class, range and league - the table keeps what it learns.
    /// </summary>
    public async Task<int?> TierForRangeAsync(Engine e, string scope, JsonObject typeFilters, string statId, double min, double max, CancellationToken ct)
    {
        var statKey = statId[(statId.IndexOf('.') + 1)..];
        if (TierForRange(scope, statKey, min, max) is { } known) return known;
        var query = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "any" },
                ["filters"] = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = typeFilters.DeepClone() } },
                ["stats"] = new JsonArray(new JsonObject
                {
                    ["type"] = "and",
                    ["filters"] = new JsonArray(new JsonObject { ["id"] = statId, ["value"] = new JsonObject { ["min"] = min, ["max"] = max } }),
                }),
            },
            ["sort"] = new JsonObject { [$"stat.{statId}"] = "desc" },
        };
        var search = await e.Trade.SearchAsync(e.Settings.League, query, ct);
        if (search.Ids.Count == 0) return null;
        foreach (var l in await e.Trade.FetchAsync(search, search.Ids.Take(10), ct)) Learn(scope, l.Item);
        return TierForRange(scope, statKey, min, max);
    }

    /// <summary>
    /// The lowest roll of `tier`, learning it if needed. Every listing names its mod's tier and that tier's whole range, so one listing
    /// with the tier is enough: a search for the class with the affix, best rolls first; then, while the tier is still unseen, the best
    /// rolls below the lowest roll of the tiers seen above it.
    /// CLAUDE-CHOICE(tier-learn): sorted by the stat, highest first, stepping down at most 4 searches (each one search and one fetch,
    /// once per affix, class and league - the table keeps what it learned). The first build searched once, saw only tier 1 rolls and
    /// priced a "tier 2 or better" base with no minimum (12-05).
    /// Round 8: called only through Engine.TierFloorAsync, when RePoE has no one-line family for the stat (RePoE's ladder comes first).
    /// </summary>
    public async Task<double?> FloorAsync(Engine e, string scope, JsonObject typeFilters, string statId, int tier, CancellationToken ct)
    {
        var statKey = statId[(statId.IndexOf('.') + 1)..];
        if (Floor(scope, statKey, tier) is { } known) return known;
        double? below = null;
        for (var step = 0; step < 4; step++)
        {
            var stat = new JsonObject { ["id"] = statId };
            if (below is { } b) stat["value"] = new JsonObject { ["max"] = Math.Round(b - 0.01, 2) };
            var query = new JsonObject
            {
                ["query"] = new JsonObject
                {
                    ["status"] = new JsonObject { ["option"] = "any" },
                    ["filters"] = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = typeFilters.DeepClone() } },
                    ["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray(stat) }),
                },
                ["sort"] = new JsonObject { [$"stat.{statId}"] = "desc" },
            };
            var search = await e.Trade.SearchAsync(e.Settings.League, query, ct);
            if (search.Ids.Count == 0) break;
            var listings = await e.Trade.FetchAsync(search, search.Ids.Take(10), ct);
            foreach (var l in listings) Learn(scope, l.Item);
            var rolls = listings.Select(l => l.Item.Mods.Where(m => m.StatKey == statKey).Sum(m => m.Value ?? 0));
            Log.Info($"Tier learning, {statId} on {scope}{(below is { } u ? $" below {u}" : "")}: {listings.Count} listings, rolls in order {string.Join(", ", rolls)}");
            if (Floor(scope, statKey, tier) is { } found) return found;
            // Step below the lowest roll of the tiers better than the one asked for; stop when that does not move.
            var better = Known(scope, statKey)?.Where(kv => kv.Key < tier).Select(kv => kv.Value[0]).ToList();
            if (better is not { Count: > 0 }) break;
            var next = better.Min();
            if (below is { } prev && next >= prev) break;
            below = next;
        }
        Log.Warn($"Tier {tier} of {statId} on {scope} not seen yet; that affix is searched without a minimum for now.");
        return null;
    }

    void Save()
    {
        lock (_lock)
            try { File.WriteAllText(_file, JsonSerializer.Serialize(_table)); }
            catch (IOException) { }
    }
}
