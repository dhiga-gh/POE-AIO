using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The 0.5 game data the Compendium's "New in 1.0" sections compare with (T116). Dillon 12-10 16:06 UTC: "I'd love to be able to have like a new section
/// of the compendium. So like we're gonna with every gem, like under skills, we have all this stuff. I'd love to have like a new section for it. And then
/// same thing with uniques. I'd love to have a new section, call it like new in 1.0. And then with modifiers too, I'd love to have a new section if that
/// exists." His go, 16:51 UTC: "This is the infrastructure for Friday's work. So 116 is fine."
/// The 0.5 data is the copy of data/game kept before the 1.0 patch (data\backups\game_0.5_before_1.0, made 12-10), read as data/game is
/// (GameData.ReadFolder); only the names and words it holds are kept here, the set itself is let go.
/// CLAUDE'S READING (not his words): a gem or a unique is new when 0.5 had none of its name; a modifier family is new on an item class when 0.5 had no
/// modifier of its words (its lines as the trade site words them, numbers as "#") that rolled on that class - so a family whose numbers changed is not
/// new, and one 0.5 rolled only on other classes is new on this one.
/// CHANGED (round 29, Dillon 12-11 15:51 UTC: "if it was new, can we put like a new icon in the top right of them? Or if they were just changed, put like
/// a different icon on them."): a gem, unique or modifier family 0.5 had whose player-facing words or numbers differ (ChangedGem, ChangedUnique,
/// ChangedFamily); a keyword is NEW only (IsNewKeyword - 0.5 kept no keyword list, so no keyword can be told changed).
/// THREADS: read on the thread pool with the index (CompendiumIndex.BuildNew); read-only after that.
/// </summary>
public sealed class CompendiumBaseline
{
    /// <summary>The sections' and groups' name.</summary>
    public const string SectionName = "New in 1.0";

    /// <summary>The kept 0.5 data, under the data folder.</summary>
    public static string Folder => Paths.Data("backups", "game_0.5_before_1.0");

    readonly HashSet<string> _gems, _uniques, _modTexts;
    readonly Dictionary<string, HashSet<string>> _classTexts;
    // round 29: what each 0.5 gem, unique and family looked like (hashes of its player-facing parts) and the keywords new in 1.0
    readonly Dictionary<string, int[]> _gemSigs = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<(string Key, int[] Sig)>> _uniqueSigs = new(StringComparer.Ordinal);
    readonly Dictionary<string, Dictionary<string, (int Hash, int Tiers)>> _familySigs = new(StringComparer.Ordinal);
    HashSet<string> _newKeywords = new(StringComparer.OrdinalIgnoreCase);

    CompendiumBaseline(HashSet<string> gems, HashSet<string> uniques, HashSet<string> modTexts, Dictionary<string, HashSet<string>> classTexts) =>
        (_gems, _uniques, _modTexts, _classTexts) = (gems, uniques, modTexts, classTexts);

    /// <summary>
    /// The kept 0.5 data, or null when there is nothing to compare with: the folder is missing or unreadable, or it was built from the same game files
    /// as the current set (GameData.GameFilesOf - before the patch, data/game is still 0.5).
    /// CLAUDE-CHOICE(compendium-new-only-after-patch): no "New in 1.0" section while data/game is the kept data itself | IMPLIES: before Friday's
    /// patch the Compendium is as it was and reads nothing more at its start; after the game data is built from 1.0 the sections appear.
    /// </summary>
    public static CompendiumBaseline? Read(GameDataSet current)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            if (!Directory.Exists(Folder)) return null;
            // The same game files (the key's "index" part: the game's index file's size and time) - nothing new to show, nothing more to read.
            if (GameData.ReadManifestIn(Folder) is { } kept && current.Manifest is { } now
                && GameData.GameFilesOf(kept) is { Length: > 0 } was && was == GameData.GameFilesOf(now)) return null;
            if (GameData.ReadFolder(Folder, anyFormat: true) is not { } old) return null;
            // A set the folder lacks compares with nothing: its section stays away (an empty set would call every row new).
            var gems = old.Skills is { } s ? s.Gems.Select(g => g.Name).ToHashSet(StringComparer.Ordinal) : null;
            var uniques = old.Uniques is { } u ? u.Uniques.Select(x => x.Name).ToHashSet(StringComparer.Ordinal) : null;
            HashSet<string>? texts = null;
            var classTexts = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (old.Modifiers is { } m)
            {
                texts = m.Mods.Select(CompendiumIndex.FamilyText).ToHashSet(StringComparer.Ordinal);
                foreach (var cls in CompendiumIndex.BuildClasses(old, out _).Where(c => !c.IsEvery))
                    classTexts[cls.Id] = cls.Mods!.Select(x => CompendiumIndex.FamilyText(x.Mod)).ToHashSet(StringComparer.Ordinal);
            }
            var baseline = new CompendiumBaseline(gems ?? [], uniques ?? [], texts ?? [], classTexts) { HasGems = gems is not null, HasUniques = uniques is not null, HasMods = texts is not null };
            foreach (var g in old.Skills?.Gems ?? []) baseline._gemSigs.TryAdd(g.Name, GemSig(g));
            foreach (var ou in old.Uniques?.Uniques ?? [])
            {
                if (!baseline._uniqueSigs.TryGetValue(ou.Name, out var list)) baseline._uniqueSigs[ou.Name] = list = [];
                list.Add((ou.Key, UniqueSig(ou)));
            }
            if (old.Modifiers is { } om)
            {
                baseline._familySigs[""] = FamilySigs(om.Mods);
                foreach (var cls in CompendiumIndex.BuildClasses(old, out _).Where(c => !c.IsEvery))
                    baseline._familySigs[cls.Id] = FamilySigs(cls.Mods!.Select(x => x.Mod));
            }
            baseline._newKeywords = NewKeywords(current, old, out var treeName);
            Log.Info($"Compendium: 0.5 data read from {Folder} for \"{SectionName}\" ({gems?.Count ?? 0} gems, {uniques?.Count ?? 0} uniques, " +
                     $"{texts?.Count ?? 0} modifier words, {classTexts.Count} classes; {baseline._newKeywords.Count} keywords new in 1.0, 0.5 passive tree " +
                     $"{treeName}) in {watch.ElapsedMilliseconds} ms");
            return baseline;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Compendium: the 0.5 data in {Folder} not read ({ex.Message}) - no \"{SectionName}\" sections.");
            return null;
        }
    }

    bool HasGems { get; init; }
    bool HasUniques { get; init; }
    bool HasMods { get; init; }

    // ---- round 29: CHANGED, and the keywords new in 1.0 ----

    static readonly Regex Space = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    /// <summary>Words compared as the player reads them: runs of white space as one space, case aside.</summary>
    static string Norm(string? s) => Space.Replace(s ?? "", " ").Trim().ToLowerInvariant();
    static int Hash(string s) => StringComparer.Ordinal.GetHashCode(s);

    static readonly string[] GemPartNames = ["description", "support text", "levels (numbers, costs or tooltip lines)", "tags", "weapons it needs"];

    /// <summary>A gem's player-facing parts, each hashed: description, support text, every level's tooltip, tags, weapons.</summary>
    static int[] GemSig(GemInfo g) =>
    [
        Hash(Norm(g.Skill?.Description)),
        Hash(Norm(g.SupportText)),
        // Levels 1-20 only (12-11, the levels to 40): 0.5's data was built from the experience table's 20 levels, so levels 21-40 are in 1.0's data
        // alone and would mark every gem CHANGED.
        Hash(Norm(string.Join("\n", g.Levels.Where(l => l.Level <= 20).Select(l => $"{l.Level}~{l.RequiredLevel}~{string.Join(",", l.Cost ?? [])}~{l.Label}~{string.Join("|", l.Props ?? [])}~" +
            $"{string.Join("|", l.Lines ?? [])}~{string.Join("#", (l.Sets ?? []).Select(s => $"{s.Label}|{string.Join("|", s.Props ?? [])}|{string.Join("|", s.Lines ?? [])}"))}")))),
        Hash(string.Join(",", g.Tags.Order(StringComparer.Ordinal))),
        Hash(string.Join(",", g.WeaponTypes.Order(StringComparer.Ordinal))),
    ];

    static readonly string[] UniquePartNames = ["base", "required level", "implicit lines", "lines"];

    static string ModsText(IEnumerable<UniqueMod> mods) => Norm(string.Join("\n", mods.Select(m => string.Join("|", m.Lines) + "@" + string.Join(",", m.Variants))));

    /// <summary>A unique's parts, each hashed: base, required level, implicit lines and lines (with the variants each belongs to).</summary>
    static int[] UniqueSig(UniqueInfo u) => [Hash(u.Base), u.RequiredLevel ?? 0, Hash(ModsText(u.Implicits)), Hash(ModsText(u.Mods))];

    /// <summary>A modifier family's key on a class: its generation, domain and words (numbers as "#").</summary>
    internal static string FamilyKey(ModInfo m) => m.Generation + "\n" + m.Domain + "\n" + CompendiumIndex.FamilyText(m);

    /// <summary>Per family key, a hash of its tiers (each tier's item level and lines) and how many tiers it has.</summary>
    internal static Dictionary<string, (int Hash, int Tiers)> FamilySigs(IEnumerable<ModInfo> mods) =>
        mods.DistinctBy(m => m.Id).GroupBy(FamilyKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g =>
        {
            var tiers = g.Select(m => $"{m.Level}|{Norm(string.Join("|", m.Lines))}").Order(StringComparer.Ordinal).ToList();
            return (Hash(string.Join("\n", tiers)), tiers.Count);
        }, StringComparer.Ordinal);

    /// <summary>What changed since 0.5 in a gem 0.5 had ("Changed since 0.5: support text, levels ..."); "" when nothing did, or 0.5 had none of it.</summary>
    public string ChangedGem(GemInfo gem)
    {
        if (!HasGems || !_gemSigs.TryGetValue(gem.Name, out var was)) return "";
        var now = GemSig(gem);
        var parts = GemPartNames.Where((_, i) => now[i] != was[i]).ToList();
        return parts.Count == 0 ? "" : "Changed since 0.5: " + string.Join(", ", parts) + ".";
    }

    /// <summary>
    /// What changed since 0.5 in a unique 0.5 had; "" when nothing did. A name 0.5 held more than once (alternate arts) is unchanged when any of them is
    /// the same, else compared with the one of the same key.
    /// CLAUDE-CHOICE(compendium-changed-unique-pob2): a unique's lines are compared as uniques.json holds them | IMPLIES: lines from Path of Building 2
    /// (most uniques' until it updates to 1.0) are 0.5's on both sides, so a unique whose lines changed in 1.0 shows no CHANGED mark until then.
    /// </summary>
    public string ChangedUnique(UniqueInfo unique)
    {
        if (!HasUniques || !_uniqueSigs.TryGetValue(unique.Name, out var olds) || olds.Count == 0) return "";
        var now = UniqueSig(unique);
        if (olds.Any(o => o.Sig.AsSpan().SequenceEqual(now))) return "";
        var was = olds.FirstOrDefault(o => o.Key == unique.Key).Sig ?? olds[0].Sig;
        var parts = UniquePartNames.Where((_, i) => now[i] != was[i]).ToList();
        return parts.Count == 0 ? "" : "Changed since 0.5: " + string.Join(", ", parts) + ".";
    }

    /// <summary>
    /// What changed since 0.5 in a family the class rolled in 0.5 too (its key's tiers on the class: item levels or lines); "" when nothing did, when 0.5
    /// had no such class, or the family is not the class's own (now: CompendiumIndex.FamilySigs of the class's mods today).
    /// CLAUDE-CHOICE(compendium-changed-family): a family is CHANGED when the tiers of its words that roll on the class differ from 0.5's - a tier added
    /// or taken away, a number or an item level changed | IMPLIES: the card's mark says what (the tier count or the numbers); a family only the price
    /// check's groupings add to the class is never marked.
    /// </summary>
    public string ChangedFamily(ModClass cls, string key, IReadOnlyDictionary<string, (int Hash, int Tiers)> now)
    {
        if (!HasMods || !_familySigs.TryGetValue(cls.IsEvery ? "" : cls.Id, out var sigs) || !sigs.TryGetValue(key, out var was)
            || !now.TryGetValue(key, out var today) || today.Hash == was.Hash) return "";
        var where = cls.IsEvery ? "in the game" : "on this class";
        return today.Tiers != was.Tiers
            ? $"Changed since 0.5: {today.Tiers} {(today.Tiers == 1 ? "tier" : "tiers")} {where}, 0.5 had {was.Tiers}."
            : $"Changed since 0.5: the tiers' numbers or item levels {where}.";
    }

    /// <summary>A keyword new in 1.0 (NewKeywords).</summary>
    public bool IsNewKeyword(string id) => _newKeywords.Contains(id);

    /// <summary>The tooltip of a keyword's NEW mark: how it is told.</summary>
    public const string NewKeywordTip = "New in 1.0: 1.0's modifiers or gems name it, and nothing in the kept 0.5 data (its modifiers, gems, uniques and " +
                                        "passive tree) names it or uses its words.";

    static readonly Regex Markup = new(@"\[([^\[\]|]+)(?:\|([^\[\]]*))?\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// The keywords new in 1.0. 0.5 kept no keyword list (data\backups has no keywords.json), so a keyword is told new from the words 0.5 had.
    /// CLAUDE-CHOICE(compendium-keyword-new-rule): NEW when 1.0's modifiers' or gems' markup names the keyword, no 0.5 markup named its id, and its
    /// term is in none of 0.5's text (modifier lines, gem names, descriptions, support text and level lines, unique names and lines, and the newest
    /// kept 0.5 passive tree's node names and stats, data/skilltree/0.5.*) | IMPLIES: 62 of the 919 keywords are marked (12-11's data); a term only
    /// 0.5's interface or a passive outside the kept tree used can be marked new by mistake; a keyword 1.0 names only on a unique (Path of
    /// Building 2's text, no markup) is never marked.
    /// </summary>
    static HashSet<string> NewKeywords(GameDataSet current, GameDataSet old, out string treeName)
    {
        treeName = "not found";
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (current.Keywords is not { } book) return result;
        var oldIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var text = new System.Text.StringBuilder(1 << 22);
        void Take(string? markup)
        {
            if (string.IsNullOrEmpty(markup)) return;
            foreach (Match m in Markup.Matches(markup)) oldIds.Add(m.Groups[1].Value.Trim());
            text.Append(Markup.Replace(markup, m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value)).Append('\n');
        }
        void Add(string? s) { if (!string.IsNullOrEmpty(s)) text.Append(s).Append('\n'); }
        foreach (var m in old.Modifiers?.Mods ?? [])
        {
            foreach (var l in m.Markup) Take(l);
            foreach (var l in m.Lines) Add(l);
        }
        foreach (var g in old.Skills?.Gems ?? [])
        {
            Take(g.Skill?.DescriptionMarkup);
            Take(g.SupportTextMarkup);
            Add(g.Name); Add(g.Skill?.Description); Add(g.SupportText);
            foreach (var l in g.Levels)
            {
                foreach (var p in l.Props ?? []) Add(p);
                foreach (var p in l.Lines ?? []) Add(p);
                foreach (var s in l.Sets ?? []) { Add(s.Label); foreach (var p in s.Props ?? []) Add(p); foreach (var p in s.Lines ?? []) Add(p); }
            }
        }
        foreach (var u in old.Uniques?.Uniques ?? [])
        {
            Add(u.Name);
            foreach (var m in u.Implicits.Concat(u.Mods)) foreach (var l in m.Lines) Add(l);
        }
        try
        {
            var trees = Directory.Exists(Paths.Data("skilltree"))
                ? Directory.GetDirectories(Paths.Data("skilltree"), "0.5*").Where(d => File.Exists(Path.Combine(d, "data.json")))
                    .OrderByDescending(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version(0, 0)).ToList()
                : [];
            if (trees.Count > 0)
            {
                using var stream = File.OpenRead(Path.Combine(trees[0], "data.json"));
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Object)
                    foreach (var node in nodes.EnumerateObject())
                    {
                        if (node.Value.ValueKind != JsonValueKind.Object) continue;
                        if (node.Value.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String) Add(name.GetString());
                        if (node.Value.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Array)
                            foreach (var st in stats.EnumerateArray()) if (st.ValueKind == JsonValueKind.String) Take(st.GetString());
                    }
                treeName = Path.GetFileName(trees[0]);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Compendium: the 0.5 passive tree not read for the keywords new in 1.0 ({ex.Message}) - told from the rest of the 0.5 data.");
        }
        var blob = Norm(text.ToString());
        var nowIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Named(string? markup) { if (!string.IsNullOrEmpty(markup)) foreach (Match m in Markup.Matches(markup)) nowIds.Add(m.Groups[1].Value.Trim()); }
        foreach (var m in current.Modifiers?.Mods ?? []) foreach (var l in m.Markup) Named(l);
        foreach (var g in current.Skills?.Gems ?? []) { Named(g.Skill?.DescriptionMarkup); Named(g.SupportTextMarkup); }
        foreach (var k in book.Keywords)
        {
            if (!nowIds.Contains(k.Id) || oldIds.Contains(k.Id)) continue;
            var term = Norm(k.Term);
            if (term.Length > 0 && !blob.Contains(term, StringComparison.Ordinal)) result.Add(k.Id);
        }
        return result;
    }

    /// <summary>The mark's words: "NEW", "CHANGED" or "".</summary>
    public static string MarkOf(bool isNew, string changedTip) => isNew ? "NEW" : changedTip.Length > 0 ? "CHANGED" : "";

    /// <summary>The mark's tooltip.</summary>
    public static string MarkTipOf(bool isNew, string changedTip) => isNew ? "New in 1.0: the kept 0.5 data has none of it." : changedTip;

    /// <summary>A gem 0.5 had none of by name.</summary>
    public bool IsNewGem(GemInfo gem) => HasGems && gem.Name.Length > 0 && !_gems.Contains(gem.Name);

    /// <summary>A unique 0.5 had none of by name.</summary>
    public bool IsNewUnique(UniqueInfo unique) => HasUniques && unique.Name.Length > 0 && !_uniques.Contains(unique.Name);

    /// <summary>
    /// A modifier family new on this class: words 0.5 had nowhere, or (a family the class itself rolls) words 0.5 did not roll on this class.
    /// CLAUDE-CHOICE(compendium-new-class-fallback): on a class 0.5 did not have, and on "Every modifier", only words new to the game count | IMPLIES: a
    /// brand-new item class does not list all of its modifiers as new; a family the price check's groupings add to a class (an essence's, a soul
    /// core's) is new only when its words are.
    /// </summary>
    public bool IsNewFamily(ModClass cls, string text, bool own)
    {
        if (!HasMods) return false;
        if (!_modTexts.Contains(text)) return true;
        if (cls.IsEvery || !own) return false;
        return _classTexts.TryGetValue(cls.Id, out var held) && !held.Contains(text);
    }
}
