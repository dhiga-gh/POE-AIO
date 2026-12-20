using System.Text.Json;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>
/// The trade site's own item list (/api/trade2/data/items): the base types and the uniques it can search by name. Release day (Dillon 12-06 09:48: "we
/// go ahead and copy an item with a base type you don't recognize, or like an item you haven't seen before ... I still want everything to function"):
/// a base or unique the site does not list yet cannot be searched by its name, so the price check searches its class instead.
/// HYPOTHESIS until the first request: PoE2's list has PoE1's shape - result[] groups {id, label, entries[{type, name?, text, flags.unique}]}; the
/// first read logs its group ids so the shape shows in the log.
/// </summary>
public sealed class TradeItemList
{
    readonly HashSet<string> _types = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _uniques = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _uniqueOnType = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When the list was read (its file's time when it came from the cache).</summary>
    public DateTime ReadAt { get; private init; }
    public IReadOnlyCollection<string> Types => _types;
    public int UniqueCount => _uniques.Count;

    public bool HasType(string type) => type.Length > 0 && _types.Contains(type);

    /// <summary>True when the site lists a unique of this name; with a base given, of this name on this base.
    /// CLAUDE-CHOICE(unique-on-its-base): a unique the site lists on another base only counts as not listed on this one | IMPLIES: a new variant of a
    /// known unique on a new base is priced as a new unique (its base's or class's uniques) until the site lists it there.</summary>
    public bool HasUnique(string name, string type = "") =>
        name.Length > 0 && (type.Length == 0 ? _uniques.Contains(name) : _uniqueOnType.Contains(name + "|" + type) || (_uniques.Contains(name) && !_typedUniques.Contains(name)));

    /// <summary>Uniques whose entries name a base (so HasUnique can check the base).</summary>
    readonly HashSet<string> _typedUniques = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each unique's base types, in the list's order (one per entry that names a type, no repeats).</summary>
    readonly Dictionary<string, List<string>> _uniqueBases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The base types the site lists a unique on, in the list's order; empty when it lists none (or not this unique).</summary>
    public IReadOnlyList<string> UniqueBasesOf(string uniqueName) =>
        uniqueName.Length > 0 && _uniqueBases.TryGetValue(uniqueName.Trim(), out var list) ? list : [];

    /// <summary>The names of the uniques the site lists on a base, in no set order (New item's Other uniques that uniques.json lacks: N2).</summary>
    public IEnumerable<string> UniqueNames => _uniqueBases.Keys;

    static readonly object CacheGate = new();
    static TradeItemList? _cached;
    static DateTime _cachedStamp;

    /// <summary>
    /// A unique's base type from the trade site's item list as the data folder holds it (data/cache/trade-items.json) - for the Compendium's Uniques page
    /// (Dillon 12-06 16:48: "We need to see what the modifiers are on these unique items in the compendium here"; the game's files name no unique's
    /// base, uniques.json "base" is empty). No request is made: null when there is no copy, or the copy does not list the unique (or names no base for
    /// it). The copy is read again only when its file's time changes.
    /// CLAUDE-CHOICE(unique-several-bases): a unique the site lists on several bases gives them all in one string, in the list's order, joined with
    /// " / " ("Ring A / Ring B"); UniqueBasesOf gives them as a list | IMPLIES: a page shows every base a unique comes on, on one line.
    /// </summary>
    public static string? UniqueBaseType(string uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName)) return null;
        return Cached()?.UniqueBasesOf(uniqueName) is { Count: > 0 } bases ? string.Join(" / ", bases) : null;
    }

    /// <summary>The list as the data folder holds it, read again when its file's time changes; null when there is no copy. No request is made.</summary>
    public static TradeItemList? Cached()
    {
        var file = Paths.Data("cache", "trade-items.json");
        TradeItemList? list;
        lock (CacheGate)
        {
            DateTime stamp;
            try { stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { stamp = _cachedStamp; }
            if (stamp != _cachedStamp)
            {
                _cachedStamp = stamp;
                _cached = stamp == DateTime.MinValue ? null : FromCache();
            }
            list = _cached;
        }
        return list;
    }

    static bool _logged;

    public static TradeItemList From(JsonDocument doc, DateTime readAt)
    {
        var list = new TradeItemList { ReadAt = readAt };
        var groups = new List<string>();
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Array)
            foreach (var group in result.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object) continue;
                groups.Add(J.Str(group, "id"));
                if (!group.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in entries.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object) continue;
                    var type = J.Str(entry, "type");
                    var name = J.Str(entry, "name");
                    var unique = name.Length > 0 || (entry.TryGetProperty("flags", out var flags) && flags.ValueKind == JsonValueKind.Object
                                                     && flags.TryGetProperty("unique", out var u) && u.ValueKind == JsonValueKind.True);
                    if (type.Length > 0) list._types.Add(type);
                    if (unique && name.Length > 0)
                    {
                        list._uniques.Add(name);
                        if (type.Length > 0)
                        {
                            list._uniqueOnType.Add(name + "|" + type);
                            list._typedUniques.Add(name);
                            if (!list._uniqueBases.TryGetValue(name, out var bases)) list._uniqueBases[name] = bases = [];
                            if (!bases.Contains(type, StringComparer.OrdinalIgnoreCase)) bases.Add(type);
                        }
                    }
                }
            }
        if (!_logged)
        {
            _logged = true;
            Log.Info($"Trade site's item list: {list._types.Count} types, {list._uniques.Count} uniques, groups [{string.Join(", ", groups)}]" +
                     (list._types.Count == 0 ? " - NOT READ: the answer is not PoE1's shape (result[].entries[].type); the price check treats every base as listed" : ""));
        }
        return list;
    }

    /// <summary>The copy in the data folder (data/cache/trade-items.json, written by TradeClient.DataAsync), without a request; null when there is none
    /// or it cannot be read.</summary>
    public static TradeItemList? FromCache()
    {
        var file = Paths.Data("cache", "trade-items.json");
        if (!File.Exists(file)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var list = From(doc, File.GetLastWriteTime(file));
            return list._types.Count > 0 ? list : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"The trade site's item list not read from {file}: {ex.Message}");
            return null;
        }
    }
}
