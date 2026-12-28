using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>
/// Every mod tier with the item level it needs, from RePoE's PoE2 export (mods.min.json, 9.2 MB, downloaded weekly - Dillon 12-06 00:16: "Yeah, you can
/// download this repoes mods min.json. You're good to go for it."). It answers what the "Item level" button asks (his T2: "best tier allowed") and which
/// tier a copied line's roll range is, without a trade search. Tiers are numbered as the trade site numbers them: 1 is the best of its family that can
/// roll on the base.
/// </summary>
public sealed partial class ModTiers
{
    internal const string Url = "https://repoe-fork.github.io/poe2/mods.min.json";

    /// <summary>One tier: its number on this base, its roll range (a two-number line by the average, as the site counts it) and the item level it needs.
    /// Text: the line as RePoE writes it, markup removed, each roll as its range ("(9-12)% increased Cast Speed").</summary>
    public sealed record Tier(int Number, double Min, double Max, int Level, string Name, string Generation)
    {
        public string Text { get; init; } = "";
    }

    /// <summary>One affix that can roll on a base on one side (prefix or suffix): its trade stat key and its tiers, best first.</summary>
    public sealed record Affix(string StatKey, string Generation, IReadOnlyList<Tier> Tiers);

    sealed record Mod(string Family, string Generation, string Name, int Level, string StatKey, double Min, double Max, (string Tag, int Weight)[] Weights,
        string Text);

    readonly List<Mod> _mods = [];
    readonly Dictionary<string, Dictionary<string, List<Tier>>> _byBase = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<Affix>> _affixes = new(StringComparer.OrdinalIgnoreCase);
    readonly object _lock = new();

    public int Count => _mods.Count;

    [GeneratedRegex(@"\((-?\d+(?:\.\d+)?)--?(\d+(?:\.\d+)?)\)")] private static partial Regex Range();

    public static async Task<ModTiers> LoadAsync(RequestGuard guard, StatIndex stats, CancellationToken ct = default)
    {
        var file = Paths.EnsureParent(Paths.Data("cache", "repoe-mods.min.json"));
        if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
        {
            try
            {
                using var resp = await guard.SendAsync(Policies.Web, () => new HttpRequestMessage(HttpMethod.Get, Url), ct);
                if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                var tmp = file + ".tmp";
                await using (var fs = File.Create(tmp)) await resp.Content.CopyToAsync(fs, ct);
                File.Move(tmp, file, true);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && File.Exists(file))
            {
                Log.Warn($"RePoE mods not refreshed ({ex.Message}); using the copy from {File.GetLastWriteTime(file):g}.");
            }
        }

        return await ReadAsync(file, stats, ct);
    }

    /// <summary>RePoE's mods file read into the tier table and the picker's catalogue (LoadAsync's reading; the release-day re-read's check of a new
    /// copy before it replaces the old one: SourceRefresh). Throws when the file does not read as RePoE's mods.</summary>
    internal static async Task<ModTiers> ReadAsync(string file, StatIndex stats, CancellationToken ct = default)
    {
        var tiers = new ModTiers();
        await using var stream = File.OpenRead(file);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var m = prop.Value;
            // Every modifier a base can roll, hybrids and desecrated ones too, for the shared affix picker (ModTiers.Catalogue.cs).
            tiers.AddToCatalogue(m, stats);
            if (J.Str(m, "domain") != "item" || m.TryGetProperty("is_essence_only", out var eo) && eo.ValueKind == JsonValueKind.True) continue;
            var gen = J.Str(m, "generation_type");
            if (gen is not ("prefix" or "suffix")) continue;
            var text = J.Str(m, "text");
            // One line only: a hybrid's lines are another family, with tiers of their own.
            if (text.Length == 0 || text.Contains('\n')) continue;
            if (!m.TryGetProperty("stats", out var st) || st.ValueKind != JsonValueKind.Array || st.GetArrayLength() is 0 or > 2) continue;
            var mins = st.EnumerateArray().Select(s => J.Num(s, "min") ?? 0).ToList();
            var maxs = st.EnumerateArray().Select(s => J.Num(s, "max") ?? 0).ToList();
            var local = st.EnumerateArray().Any(s => J.Str(s, "id").StartsWith("local_", StringComparison.Ordinal));
            // The line's trade stat, by its text with each "(a-b)" range and number as # - the way copied lines are matched (156 of 156, 12-05).
            var pattern = StatIndex.Pattern(Range().Replace(ItemMod.StripMarkup(text), "#"));
            var ids = (local ? stats.IdsFor(pattern + " (local)") : null) ?? stats.IdsFor(pattern);
            // Round 120: a wand's, staff's or focus's "more Spell Damage" is its own stat (StatIndex class-same-words).
            ids = StatIndex.ForItem(ids, null, st.EnumerateArray().Select(s => J.Str(s, "id")).ToList(), only: true);
            var id = ids?.FirstOrDefault(i => i.StartsWith("explicit.", StringComparison.Ordinal));
            if (id is null) continue;
            var weights = m.TryGetProperty("spawn_weights", out var sw) && sw.ValueKind == JsonValueKind.Array
                ? sw.EnumerateArray().Select(w => (J.Str(w, "tag"), (int)(J.Num(w, "weight") ?? 0))).ToArray()
                : [];
            tiers._mods.Add(new Mod(J.Str(m, "type"), gen, J.Str(m, "name"), (int)(J.Num(m, "required_level") ?? 0), id[(id.IndexOf('.') + 1)..],
                mins.Average(), maxs.Average(), weights, ItemMod.StripMarkup(text)));
        }
        return tiers;
    }

    /// <summary>A mod can roll on a base when the first of its spawn tags the base has carries a weight above 0 (the game's rule).</summary>
    static bool Spawns(Mod mod, IReadOnlyList<string> baseTags) => Spawns(mod.Weights, baseTags);

    static bool Spawns((string Tag, int Weight)[] weights, IReadOnlyList<string> baseTags)
    {
        foreach (var (tag, weight) in weights)
            if (baseTags.Contains(tag)) return weight > 0;
        return false;
    }

    /// <summary>The tiers of a stat on a base, best first: the family that can roll on it with the most tiers, numbered by the item level each needs.</summary>
    public IReadOnlyList<Tier>? TiersFor(IReadOnlyList<string> baseTags, string baseName, string statKey)
    {
        lock (_lock)
        {
            if (!_byBase.TryGetValue(baseName, out var byStat))
            {
                byStat = [];
                foreach (var family in _mods.Where(m => Spawns(m, baseTags)).GroupBy(m => (m.Family, m.Generation, m.StatKey)))
                {
                    var list = family.OrderByDescending(m => m.Level).ThenByDescending(m => m.Max)
                        .Select((m, i) => new Tier(i + 1, m.Min, m.Max, m.Level, m.Name, m.Generation) { Text = m.Text }).ToList();
                    if (!byStat.TryGetValue(family.Key.StatKey, out var had) || list.Count > had.Count) byStat[family.Key.StatKey] = list;
                }
                _byBase[baseName] = byStat;
            }
            return byStat.GetValueOrDefault(statKey);
        }
    }

    /// <summary>
    /// The affixes that can roll on this base on one side ("prefix" or "suffix"), for the price check's "+ add a prefix" / "+ add a suffix" (Dillon
    /// 12-06 03:26: "it should always kind of show all the affix slots, whether they have something in them or not, for the reason that players should
    /// be able to set them"). The same rules as TiersFor - RePoE's item mods, prefix or suffix, by spawn weight against the base's tags, one line only
    /// (a hybrid's lines are not offered) - but per side, so a stat that rolls as both (rarity on rings and helmets) is offered on each side with that
    /// side's own tiers. Per stat, the family with the most tiers; tiers numbered by the item level each needs, best first.
    /// </summary>
    public IReadOnlyList<Affix> AffixesFor(IReadOnlyList<string> baseTags, string baseName, string generation)
    {
        lock (_lock)
        {
            var key = baseName + "|" + generation;
            if (_affixes.TryGetValue(key, out var known)) return known;
            var byStat = new Dictionary<string, List<Tier>>();
            foreach (var family in _mods.Where(m => m.Generation == generation && Spawns(m, baseTags)).GroupBy(m => (m.Family, m.StatKey)))
            {
                var list = family.OrderByDescending(m => m.Level).ThenByDescending(m => m.Max)
                    .Select((m, i) => new Tier(i + 1, m.Min, m.Max, m.Level, m.Name, m.Generation) { Text = m.Text }).ToList();
                if (!byStat.TryGetValue(family.Key.StatKey, out var had) || list.Count > had.Count) byStat[family.Key.StatKey] = list;
            }
            var affixes = byStat.Select(kv => new Affix(kv.Key, generation, kv.Value)).ToList();
            _affixes[key] = affixes;
            return affixes;
        }
    }

    /// <summary>A tier's line at its lowest roll (lowest true) or its highest: each "(a-b)" in its text becomes a, or b ("(9-12)% increased Cast Speed"
    /// -> "9% increased Cast Speed"; "Adds 1 to (2-3) Cold damage to Attacks" -> "Adds 1 to 2 Cold damage to Attacks").</summary>
    public static string AtRoll(string tierText, bool lowest) =>
        Range().Replace(tierText, m => lowest ? m.Groups[1].Value : (m.Value.Contains("--") ? "-" : "") + m.Groups[2].Value); // "(-15--10)": both negative

    /// <summary>The best tier a stat can roll at this item level on this base (his T2), or null when RePoE has no such stat for it.</summary>
    public int? BestAllowed(IReadOnlyList<string> baseTags, string baseName, string statKey, int itemLevel) =>
        TiersFor(baseTags, baseName, statKey)?.FirstOrDefault(t => t.Level <= itemLevel)?.Number;

    /// <summary>The tier whose roll range is this one, or null.</summary>
    public int? TierForRange(IReadOnlyList<string> baseTags, string baseName, string statKey, double min, double max) =>
        TiersFor(baseTags, baseName, statKey)?.FirstOrDefault(t => Math.Abs(t.Min - min) < 0.01 && Math.Abs(t.Max - max) < 0.01)?.Number;

    /// <summary>
    /// The tier whose roll range holds this value, or null: for a copied line that shows no "(min-max)" - a tier of one value is written without one
    /// ("+4 to Level of all Lightning Spell Skills", RePoE's own text too), so the 12-06 test's wands Woe Bane and Vortex Spire showed "tier ?".
    /// CLAUDE-CHOICE(value-tier-overlap): when two tiers' ranges both hold the value, the worse of them - a line is never counted as a better tier
    /// than it can be shown to be.
    /// </summary>
    public int? TierForValue(IReadOnlyList<string> baseTags, string baseName, string statKey, double value) =>
        TiersFor(baseTags, baseName, statKey)?
            .Where(t => value >= Math.Min(t.Min, t.Max) - 0.01 && value <= Math.Max(t.Min, t.Max) + 0.01)
            .Select(t => (int?)t.Number).Max();

    /// <summary>The tier numbered `number` of a stat on this base, or null when RePoE has no such tier.</summary>
    public Tier? TierNumbered(IReadOnlyList<string> baseTags, string baseName, string statKey, int number) =>
        TiersFor(baseTags, baseName, statKey)?.FirstOrDefault(t => t.Number == number);
}
