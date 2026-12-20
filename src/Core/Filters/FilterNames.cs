using System.Text.Json;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Filters;

/// <summary>A name put right in a filter file: what it said, what it says now (null: the game has no such item any more and the name is taken out), and how often.</summary>
public sealed record FilterFix(string Was, string? Now, int Times);

/// <summary>
/// Renamed items (Dillon 12-17 03:08 UTC: "It's more some items were renamed and it's breaking the filter."). An item keeps its id when the game renames it, so the
/// names of every game build are kept by id (data/filters/names.json) and a name that changed under the same id is a rename (data/filters/renames.json).
/// The patch of 12-16 is put in by hand: the app had not started keeping names yet.
/// </summary>
public static class FilterNames
{
    static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["Crimson Copper"] = "Sanguar Resin", ["Crimson Leather"] = "Sanguar Thread", ["Crimson Silver"] = "Sanguar Oil",
    };

    static string NamesFile => Paths.Data("filters", "names.json");
    static string RenamesFile => Paths.Data("filters", "renames.json");

    /// <summary>The renames known now, after comparing the game's names with those of the last build. Old name to new name.</summary>
    public static Dictionary<string, string> Update(BasesFile? bases)
    {
        var renames = new Dictionary<string, string>(Known, StringComparer.Ordinal);
        foreach (var (was, now) in Read(RenamesFile)) renames[was] = now;
        if (bases is not { Bases.Count: > 0 }) return renames;
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var b in bases.Bases) if (b.Name.Length > 0) current[b.Id] = b.Name;
        var live = current.Values.ToHashSet(StringComparer.Ordinal);
        var before = Read(NamesFile);
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, was) in before)
            if (current.TryGetValue(id, out var now) && now != was && !live.Contains(was)) found[was] = now;
        foreach (var (was, now) in found) renames[was] = now;
        // A name that is back in the game is no rename any more, and a chain ends at the newest name.
        foreach (var was in renames.Keys.Where(live.Contains).ToList()) renames.Remove(was);
        foreach (var was in renames.Keys.ToList())
            for (var i = 0; i < 5 && renames.TryGetValue(renames[was], out var next); i++) renames[was] = next;
        if (found.Count > 0) Log.Info("Loot filter: the game renamed " + string.Join(", ", found.Select(f => $"{f.Key} to {f.Value}")));
        if (before.Count != current.Count || current.Any(c => before.GetValueOrDefault(c.Key) != c.Value)) Write(NamesFile, current);
        if (found.Count > 0) Write(RenamesFile, renames);
        return renames;
    }

    static Dictionary<string, string> Read(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [] : []; }
        catch (Exception ex) when (ex is JsonException or IOException) { Log.Warn($"Loot filter: {file} could not be read ({ex.Message})"); return []; }
    }

    static void Write(string file, Dictionary<string, string> what)
    {
        try { File.WriteAllText(Paths.EnsureParent(file), JsonSerializer.Serialize(what, new JsonSerializerOptions { WriteIndented = true })); }
        catch (IOException ex) { Log.Warn($"Loot filter: {file} could not be written ({ex.Message})"); }
    }

    /// <summary>A name's letters and digits, small: "Legacy of Edyrns Tusks" and "Legacy of Edyrn's Tusks" are the same.</summary>
    public static string Letters(string name) => string.Concat(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    /// <summary>
    /// The base names a filter's rules that are on name and the game does not have: the game refuses the whole filter at the first one (12-18: "No base
    /// types found exactly matching"). Empty when every name is the game's.
    /// </summary>
    public static IReadOnlyList<string> Unknown(FilterFile f, IReadOnlySet<string> names)
    {
        var bad = new List<string>();
        foreach (var r in f.Rules.Where(r => r.On))
            for (var i = r.FirstLine + 1; i <= r.LastLine && i < f.Lines.Count; i++)
            {
                var body = f.Lines[i].TrimStart('\t', ' ');
                if (!body.StartsWith("BaseType", StringComparison.Ordinal)) continue;
                var exact = body.StartsWith("BaseType ==", StringComparison.Ordinal);
                foreach (var n in System.Text.RegularExpressions.Regex.Matches(body, "\"([^\"]+)\"").Select(m => m.Groups[1].Value))
                    if (!(exact ? InGame(n, names) : names.Any(x => x.Contains(n, StringComparison.OrdinalIgnoreCase))) && !bad.Contains(n)) bad.Add(n);
            }
        return bad;
    }

    /// <summary>
    /// The game has this base name in some case: it loads a filter naming "Fist of Kalguur" for its "Fist Of Kalguur" (FilterBlade's Final Campaign 1.0,
    /// in his game 12-18), so a name is refused only when no case of it is the game's (CLAUDE-CHOICE(base-names-any-case), FilterCheck.Faults).
    /// </summary>
    public static bool InGame(string name, IReadOnlySet<string> names) =>
        names.Contains(name) || names.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A filter with the names the game refuses put right: renamed ones get their new name, ones the game no longer has are taken out of their list (a rule left
    /// without a name is switched off). Switched-off rules are put right too, so a tier switched on later still loads. Returns the same file when nothing was wrong.
    /// </summary>
    public static (FilterFile File, IReadOnlyList<FilterFix> Fixes) Repair(FilterFile f, IReadOnlySet<string> names, IReadOnlyDictionary<string, string> renames)
    {
        Dictionary<string, string>? letters = null;
        var fixes = new Dictionary<string, (string? Now, int Times)>(StringComparer.Ordinal);
        var lines = f.Lines.ToArray();
        foreach (var r in f.Rules)
            for (var i = r.FirstLine + 1; i <= r.LastLine; i++)
            {
                var body = lines[i].TrimStart('#', '\t', ' ');
                if (!body.StartsWith("BaseType", StringComparison.Ordinal)) continue;
                var exact = body.StartsWith("BaseType ==", StringComparison.Ordinal);
                var quoted = System.Text.RegularExpressions.Regex.Matches(lines[i], "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
                var left = quoted.Count;
                var line = lines[i];
                foreach (var n in quoted.Distinct())
                {
                    if (exact ? InGame(n, names) : names.Any(x => x.Contains(n, StringComparison.OrdinalIgnoreCase))) continue;
                    var now = renames.GetValueOrDefault(n);
                    if (now != null && !names.Contains(now)) now = null;
                    // The game's own spelling of the same letters ("Legacy of Edyrns Tusks" is its "Legacy of Edyrn's Tusks"; 12-18, the game refusing his
                    // filter). A name it has in another case is left as it is: the game loads it (InGame).
                    if (now == null && exact)
                    {
                        letters ??= names.GroupBy(Letters).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                        now = letters.GetValueOrDefault(Letters(n));
                    }
                    fixes[n] = (now, fixes.GetValueOrDefault(n).Times + 1);
                    if (now != null && !line.Contains($"\"{now}\"")) line = line.Replace($"\"{n}\"", $"\"{now}\"");
                    else { line = line.Replace($" \"{n}\"", ""); left--; }
                }
                if (left == 0 && r.On) for (var k = r.FirstLine; k <= r.LastLine; k++) lines[k] = "#" + (k == i ? line : lines[k]);
                else lines[i] = line;
            }
        if (fixes.Count == 0) return (f, []);
        return (FilterFile.Parse(f.Name, string.Join(f.NewLine, lines)), fixes.Select(x => new FilterFix(x.Key, x.Value.Now, x.Value.Times)).ToList());
    }
}
