using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>What kind of modifier a family is, as the shared affix picker marks it.</summary>
public static class ModKinds
{
    /// <summary>One line, rolled on the item (RePoE domain "item").</summary>
    public const string Regular = "regular";
    /// <summary>Two or more lines from one mod (RePoE domain "item"); it fills one slot.</summary>
    public const string Hybrid = "hybrid";
    /// <summary>From a bone (RePoE domain "desecrated"); one line or several.</summary>
    public const string Desecrated = "desecrated";
    /// <summary>
    /// From an essence. RePoE's mods.min.json gives these no base (checked 12-06: their spawn weights are "default 0", and its 117 mods of
    /// generation_type "essence" are monster mods, domain "monster"), so the catalogue holds none until a file says which essence mod goes on which base.
    /// </summary>
    public const string Essence = "essence";
    /// <summary>From a Vaal Orb's corruption or an Orb of Sacrifice's upgrade (the game's tables, GameFiles: "Corrupted", "Orb of Sacrifice").</summary>
    public const string Corrupted = "corrupted";
    /// <summary>From an augment in a socket - a rune, soul core or talisman - or its bonded line (the game's tables: "Augment", "Bonded Modifiers").</summary>
    public const string Augment = "augment";
    /// <summary>A Vaal unique modifier a Vaal Cultivation Orb puts on a unique (GameFiles.CultivatedMods; ItemMod.Cultivated).</summary>
    public const string Cultivated = "cultivated";
}

/// <summary>One line of a modifier family: the trade stat it is searched by and the trade site's text for it ("# to maximum Life").</summary>
public sealed record ModLine(string StatId, string TradeText)
{
    /// <summary>The game's stat ids this line shows (from the game's tables, GameFiles); empty for the RePoE catalogue's lines.</summary>
    public IReadOnlyList<string> GameStats { get; init; } = [];

    /// <summary>Why the line is marked, empty when it is not: "no trade stat" (the site has no stat for its text, so it cannot be searched), "no text yet"
    /// (no wording for its game stat - shown as the stat id) or "the numbers are RePoE's ...". From the game's tables only.</summary>
    public string Note { get; init; } = "";

    /// <summary>True when StatId is the site's "increased" / "more" twin of the game's "reduced" / "less" line (reduced-as-site-increased): the site counts
    /// its number below 0, so a tier "(10-20)% reduced" is -10 to -20 there; TradeText is the twin's text.</summary>
    public bool Negated { get; init; }

    /// <summary>The words the picker shows when they are not TradeText's: a Negated line's own game wording ("#% reduced Attribute Requirements").</summary>
    public string? ShownText { get; init; }

    /// <summary>False when the trade site has no stat for the line (StatId is empty): it is shown, not searched.</summary>
    public bool Searchable => StatId.Length > 0;

    /// <summary>"stat_3299347043" - the same across explicit, desecrated, fractured ...</summary>
    public string StatKey => StatId[(StatId.IndexOf('.') + 1)..];

    /// <summary>The text as shown: " (Local)" left out.</summary>
    public string Shown => ShownText ?? TradeText.Replace(" (Local)", "", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One tier of a family: its number on the base (1 = the best), the item level it needs, the mod's name, and each line with its "(a-b)" ranges.</summary>
public sealed record FamilyTier(int Number, int Level, string Name, IReadOnlyList<string> Lines)
{
    public string Text => string.Join(" / ", Lines);
}

/// <summary>
/// One modifier family a base can roll: its kind (ModKinds), its side ("prefix" or "suffix"), its lines (one per stat; a hybrid has two or more) and its
/// tiers, best first. Key: the kind, side and lines' stats, the same on every base, so families of several bases can be put together.
/// </summary>
public sealed record ModFamily(string Key, string Kind, string Generation, IReadOnlyList<ModLine> Lines, IReadOnlyList<FamilyTier> Tiers)
{
    /// <summary>
    /// The group it came from, named as poe2db names it ("Base Prefix", "Desecrated Modifiers Suffix", "Thrud's Might Prefix", "Corrupted", "Augment" ...).
    /// Dillon 12-06 07:49: "put them in the groupings as like sort of we have them where like threads might put that as like a threads might grouping ...
    /// Like otherworldly prefix". The RePoE catalogue's families are "Base Prefix" / "Base Suffix", or "Desecrated Modifiers Prefix" / "... Suffix".
    /// </summary>
    public string Group { get; init; } = "";

    public bool IsHybrid => Lines.Count > 1;

    /// <summary>The lines' texts as shown, joined: "#% increased Physical Damage / # to Accuracy Rating".</summary>
    public string Shown => string.Join(" / ", Lines.Select(l => l.Shown));

    /// <summary>The lines' trade texts joined with " / " - what config/mod-categories.json keys a modifier by.</summary>
    public string TradeText => string.Join(" / ", Lines.Select(l => l.TradeText));
}

/// <summary>One of the trade site's totals ("pseudo.pseudo_total_elemental_resistance", "+#% total Elemental Resistance"), searched as a term of its own.</summary>
public sealed record PseudoStat(string Id, string Text)
{
    public string StatKey => Id[(Id.IndexOf('.') + 1)..];
}

/// <summary>
/// The catalogue of every modifier a base can roll, for the shared affix picker. Dillon 12-06 05:09: "the hybrid mods need to be here on the result" /
/// "Honestly, ideally, there are all of the modifiers that can affect the weapon on this, not just these ones, just because it makes it a bit easier to
/// see." CLAUDE'S READING of "all of the modifiers that can affect the weapon" (the lead's brief): every prefix and suffix of RePoE's item mods (one line
/// or hybrid) and desecrated mods whose spawn weights let it roll on the base, by the game's rule ModTiers.Spawns uses. Essence mods: none (ModKinds.Essence).
/// </summary>
public sealed partial class ModTiers
{
    sealed record CatMod(string Key, string Type, string Kind, string Generation, string Name, int Level, double Order, ModLine[] Lines, string[] LineTexts,
        (string Tag, int Weight)[] Weights);

    readonly List<CatMod> _catMods = [];
    readonly Dictionary<string, IReadOnlyList<ModFamily>> _families = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>RePoE's mods in the catalogue (every tier of every family).</summary>
    public int CatalogueCount => _catMods.Count;

    /// <summary>Mods that could roll somewhere but were left out because a line of theirs is not a stat the trade site has (so it could not be searched).</summary>
    public int CatalogueUnsearchable { get; private set; }

    [GeneratedRegex(@"-?\d+(\.\d+)?")] private static partial Regex Number();

    /// <summary>One RePoE mod into the catalogue when it is an item or desecrated prefix or suffix that rolls somewhere and every line is a trade stat.</summary>
    void AddToCatalogue(JsonElement m, StatIndex stats)
    {
        var domain = J.Str(m, "domain");
        var kind = domain switch { "item" => ModKinds.Regular, "desecrated" => ModKinds.Desecrated, _ => null };
        if (kind is null) return;
        var gen = J.Str(m, "generation_type");
        if (gen is not ("prefix" or "suffix")) return;
        if (m.TryGetProperty("is_essence_only", out var eo) && eo.ValueKind == JsonValueKind.True) return;
        var text = J.Str(m, "text");
        if (text.Length == 0) return;
        var weights = m.TryGetProperty("spawn_weights", out var sw) && sw.ValueKind == JsonValueKind.Array
            ? sw.EnumerateArray().Select(w => (J.Str(w, "tag"), (int)(J.Num(w, "weight") ?? 0))).ToArray()
            : [];
        if (!weights.Any(w => w.Item2 > 0)) return; // rolls on nothing (essence, vendor and old mods)
        var lineTexts = ItemMod.StripMarkup(text).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lineTexts.Length == 0) return;
        var local = m.TryGetProperty("stats", out var st) && st.ValueKind == JsonValueKind.Array
                    && st.EnumerateArray().Any(s => J.Str(s, "id").StartsWith("local_", StringComparison.Ordinal));
        var gameStatIds = m.TryGetProperty("stats", out var st2) && st2.ValueKind == JsonValueKind.Array
            ? st2.EnumerateArray().Select(s => J.Str(s, "id")).ToList() : new List<string>();
        var lines = new ModLine[lineTexts.Length];
        for (var i = 0; i < lineTexts.Length; i++)
        {
            // Each line's trade stat by its text, each "(a-b)" and number as # - as the one-line table above finds them.
            var pattern = StatIndex.Pattern(Range().Replace(lineTexts[i], "#"));
            var ids = (local ? stats.IdsFor(pattern + " (local)") : null) ?? stats.IdsFor(pattern);
            // Round 120: a wand's, staff's or focus's "more Spell Damage" is its own stat (StatIndex class-same-words).
            ids = StatIndex.ForItem(ids, null, gameStatIds, only: true);
            // A desecrated line keeps its desecrated id when the site has one (as a copied desecrated line does); the pricer searches it through the
            // explicit filter when there is one (ItemPricer.SearchId).
            var id = kind == ModKinds.Desecrated
                ? ids?.FirstOrDefault(x => x.StartsWith("desecrated.", StringComparison.Ordinal)) ?? ids?.FirstOrDefault(x => x.StartsWith("explicit.", StringComparison.Ordinal))
                : ids?.FirstOrDefault(x => x.StartsWith("explicit.", StringComparison.Ordinal));
            if (id is null)
            {
                CatalogueUnsearchable++;
                return;
            }
            var key = id[(id.IndexOf('.') + 1)..];
            lines[i] = new ModLine(id, stats.TextForKey(key) ?? lineTexts[i]);
        }
        var shownKind = kind == ModKinds.Regular && lines.Length > 1 ? ModKinds.Hybrid : kind;
        // The order of tiers of one level: the bigger rolls first (the sum of every line's top roll).
        var order = lineTexts.Sum(l => Number().Matches(AtRoll(l, false)).Sum(x => double.Parse(x.Value, CultureInfo.InvariantCulture)));
        _catMods.Add(new CatMod($"{kind}|{gen}|{string.Join(",", lines.Select(l => l.StatKey))}", J.Str(m, "type"), shownKind, gen, J.Str(m, "name"),
            (int)(J.Num(m, "required_level") ?? 0), order, lines, lineTexts, weights));
    }

    /// <summary>
    /// Every modifier family this base can roll, prefixes and suffixes, regular, hybrid and desecrated; tiers best first, numbered by the item level each
    /// needs (as TiersFor numbers them).
    /// CLAUDE-CHOICE(catalogue-one-family-per-stats): two RePoE families with the same kind, side and stats on one base are offered once, with the tiers of
    /// the one that has the most (as AffixesFor keeps one family per stat) | IMPLIES: the other family's tiers are not shown on that base.
    /// </summary>
    public IReadOnlyList<ModFamily> FamiliesFor(IReadOnlyList<string> baseTags, string baseName)
    {
        lock (_lock)
        {
            if (_families.TryGetValue(baseName, out var known)) return known;
            var byKey = new Dictionary<string, ModFamily>();
            foreach (var g in _catMods.Where(c => Spawns(c.Weights, baseTags)).GroupBy(c => (c.Key, c.Type)))
            {
                var first = g.First();
                var tiers = g.OrderByDescending(c => c.Level).ThenByDescending(c => c.Order)
                    .Select((c, i) => new FamilyTier(i + 1, c.Level, c.Name, c.LineTexts)).ToList();
                if (!byKey.TryGetValue(g.Key.Key, out var had) || tiers.Count > had.Tiers.Count)
                    byKey[g.Key.Key] = new ModFamily(g.Key.Key, first.Kind, first.Generation, first.Lines, tiers)
                    {
                        Group = (first.Kind == ModKinds.Desecrated ? "Desecrated Modifiers " : "Base ") + (first.Generation == "prefix" ? "Prefix" : "Suffix"),
                    };
            }
            var list = byKey.Values.ToList();
            _families[baseName] = list;
            return list;
        }
    }

    /// <summary>
    /// The families of several bases together ("any base of a class"): every family any of them rolls, with the tiers of the base that has the most of
    /// them - as the crafting builder's CLAUDE-CHOICE(builder-affix-union) puts one-line affixes together.
    /// </summary>
    public static IReadOnlyList<ModFamily> Union(IEnumerable<IReadOnlyList<ModFamily>> perBase)
    {
        var byKey = new Dictionary<string, ModFamily>();
        foreach (var list in perBase)
            foreach (var f in list)
                if (!byKey.TryGetValue(f.Key, out var had) || f.Tiers.Count > had.Tiers.Count)
                    byKey[f.Key] = f;
        return byKey.Values.ToList();
    }

    static readonly object PseudoGate = new();
    static List<PseudoStat>? _pseudo;

    /// <summary>
    /// The trade site's totals (its "pseudo" group: "+#% total Elemental Resistance", "+#% total to Chaos Resistance", "+# total maximum Life" ...), read
    /// once from the copy of the site's stat list in the data folder (data/cache/trade-stats.json, which StatIndex loads at start). Dillon 12-06 05:09:
    /// "there's a bunch of pseudo modifiers, like specifically the ones that are typically important are like total elemental resistance is important.
    /// Things like that, total chaos resistance as a search term." Empty when the file is not there or cannot be read (logged).
    /// CLAUDE-CHOICE(pseudo-all-36): every stat of the site's pseudo group is offered, in the site's order, the counts of modifiers too | IMPLIES: lines
    /// like "# Empty Prefix Modifiers" and "# uses remaining (Tablets)" show among the totals.
    /// </summary>
    public static IReadOnlyList<PseudoStat> PseudoStats()
    {
        lock (PseudoGate)
        {
            if (_pseudo is { Count: > 0 }) return _pseudo;
            var list = new List<PseudoStat>();
            var file = Paths.Data("cache", "trade-stats.json");
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
                {
                    if (J.Str(group, "id") != "pseudo" || !group.TryGetProperty("entries", out var entries)) continue;
                    foreach (var e in entries.EnumerateArray())
                    {
                        var id = J.Str(e, "id");
                        var text = J.Str(e, "text");
                        if (id.StartsWith("pseudo.", StringComparison.Ordinal) && text.Length > 0) list.Add(new PseudoStat(id, text));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                Log.Warn($"The trade site's totals (pseudo stats) not read from {file}: {ex.Message}");
            }
            _pseudo = list;
            return list;
        }
    }
}
