using PoE2PriceTool.Data;

namespace PoE2PriceTool.Config;

/// <summary>
/// mod-categories.json - his categories for the affix picker, in order, and which modifier goes in which, keyed by its trade text (a hybrid: its lines'
/// texts joined with " / ", as the picker shows it). Dillon 12-06 05:09: "We'll put it in categories, maybe. Once you put them in there, I'll help you
/// break them into categories. The categories are going to be things like stats, flats, crit. Actually, instead of crit, maybe we just have common. And
/// then we have an uncommon that has a bunch of things that really aren't very used." / "let's build up the infrastructure first for the different
/// groupings for these stats, and then we can go from there." The lists start empty: he sorts the modifiers ("I'll help you break them into
/// categories"); a modifier the file does not place shows under "Not sorted yet", and the trade site's totals under "Pseudo modifiers" (his 12-06 name).
/// </summary>
public sealed class ModCategories
{
    public const string FileName = "mod-categories.json";

    /// <summary>The picker's group for every modifier the file does not place.</summary>
    public const string NotSorted = "Not sorted yet";

    /// <summary>The picker's group for the trade site's totals (pseudo stats). Dillon 12-06: "instead of calling it totals, can you call it pseudo
    /// modifiers? Just because that's the language I'm used to."</summary>
    public const string Totals = "Pseudo modifiers";

    /// <summary>His categories in order (his words, 12-06 05:09: stats, flats, common, uncommon).</summary>
    public List<ModCategory> Categories { get; set; } =
    [
        new() { Name = "Stats" },
        new() { Name = "Flats" },
        new() { Name = "Common" },
        new() { Name = "Uncommon" },
    ];

    /// <summary>
    /// The file as it is now. CLAUDE-CHOICE(categories-read-each-open): the affix picker reads the file each time it opens (it is small), so a change
    /// to it shows at the next picker without "Reload the JSON files" | IMPLIES: Engine.ReloadConfig does not hold it; a mistake in the file is shown in
    /// the picker, which then sorts nothing.
    /// </summary>
    public static ModCategories Load() => Tidy(ConfigStore.Load<ModCategories>(FileName));

    /// <summary>A hand edit's nulls ("pseudo": null, "mods": null, a null name or group) read as empty, so the picker never meets one.</summary>
    static ModCategories Tidy(ModCategories c)
    {
        static List<ModCategory> Clean(List<ModCategory>? groups) =>
            (groups ?? []).Where(g => g != null).Select(g => { g.Name ??= ""; g.Mods = (g.Mods ?? []).Where(m => m != null).ToList(); return g; }).ToList();
        c.Categories = Clean(c.Categories);
        c.Pseudo = Clean(c.Pseudo);
        return c;
    }

    /// <summary>
    /// The key a modifier is matched by: each " / " part through StatIndex.Normalize (case, "+" signs and spaces do not matter).
    /// CLAUDE-CHOICE(category-key-local): " (Local)" is left out of the key too, so "#% increased Armour" places the global and the local line alike |
    /// IMPLIES: the two cannot be put in different categories.
    /// </summary>
    public static string Key(string tradeText) =>
        string.Join(" / ", tradeText.Split(" / ").Select(p => StatIndex.Normalize(p).Replace(" (local)", "", StringComparison.Ordinal)));

    /// <summary>
    /// The categories a modifier is in, in the file's order (none = "Not sorted yet"). A modifier listed in two categories shows in both.
    /// A hybrid the file does not list by its whole text goes where its lines are - Dillon 12-06 09:39: "Can we move the hybrid modifiers to the common
    /// section? So like specifically the ones I'm talking about are like the increased physical damage, accuracy rating, increased energy shield, life,
    /// increased armor, flat energy shield. Like there's hybrids like that. Can we move those into common as well?" / "I think like I want hybrid to be
    /// included in that".
    /// CLAUDE-CHOICE(hybrid-follows-its-lines): a hybrid not listed goes in every category one of its lines is in (Common when one of its lines is
    /// Common), in the file's order | IMPLIES: a hybrid of a Common and an Uncommon line shows in both; listing a hybrid's whole text in the file
    /// still places it alone.
    /// </summary>
    public List<string> CategoriesOf(string tradeText)
    {
        var placed = Placed(Key(tradeText));
        if (placed.Count > 0 || !tradeText.Contains(" / ", StringComparison.Ordinal)) return placed;
        var byLines = tradeText.Split(" / ").SelectMany(p => Placed(Key(p))).ToHashSet();
        return Categories.Select(c => c.Name).Where(byLines.Contains).Distinct().ToList();
    }

    /// <summary>The categories the file lists a key in, in the file's order; the keys are worked out once per file read (the round 11 review: the
    /// picker asked about 300 keys again for each of its rows).</summary>
    List<string> Placed(string key)
    {
        _byKey ??= Categories.Where(c => c.Name.Length > 0)
            .SelectMany(c => c.Mods.Select(m => (Key: Key(m), c.Name)))
            .GroupBy(p => p.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Name).Distinct().ToList(), StringComparer.Ordinal);
        return _byKey.TryGetValue(key, out var names) ? [.. names] : [];
    }

    Dictionary<string, List<string>>? _byKey;

    /// <summary>
    /// The trade site's pseudo modifiers' own groups, in order, each by its trade text ("+#% total to Cold Resistance"). Dillon 12-06 08:28: "Maybe I
    /// can just talk through some of these pseudo modifiers because I think they're gonna have different categories than the rest of them." A pseudo
    /// modifier the file does not place shows under "Pseudo modifiers".
    /// </summary>
    public List<ModCategory> Pseudo { get; set; } = [];

    /// <summary>The pseudo groups a pseudo modifier is in, in the file's order (none: "Pseudo modifiers").</summary>
    public List<string> PseudoGroupsOf(string tradeText)
    {
        var key = Key(tradeText);
        return Pseudo.Where(c => c.Name.Length > 0 && c.Mods.Any(m => Key(m) == key)).Select(c => c.Name).Distinct().ToList();
    }
}

public sealed class ModCategory
{
    /// <summary>The category's name as the picker shows it.</summary>
    public string Name { get; set; } = "";

    /// <summary>The modifiers in it, each by its trade text ("# to maximum Life"; a hybrid "#% increased Physical Damage / # to Accuracy Rating").</summary>
    public List<string> Mods { get; set; } = [];
}
