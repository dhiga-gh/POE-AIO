using System.Reflection;
using System.Text.RegularExpressions;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Filters;

/// <summary>The page's kinds of loot, in its order. An item is in one kind only (Dillon 12-17 03:03 UTC: "I don't want so many places referencing the same
/// items").</summary>
public enum FilterKind
{
    Currency, Essences, Catalysts, Omens, Runes, UncutGems, LineageGems, Waystones, Keys, Flasks, Jewels, Weapons, Armour, Jewellery, Uniques, Other,
}

/// <summary>One base a filter can name: its filter class, levels, size and defences.</summary>
public sealed partial record FilterItem(string Name, string Class, int DropLevel, string Rarities, int Width, int Height, int Armour, int Evasion, int EnergyShield,
    bool Drops)
{
    /// <summary>The skill a wand, sceptre or staff of this base grants ("Bone Blast"), several joined with a comma; empty for the rest.</summary>
    public string Grants { get; init; } = "";
    /// <summary>Monsters drop it; false for a base only made (a Kinetic Ring, a Stalking Belt) that the trade site lists all the same.</summary>
    public bool FromMonsters { get; init; } = true;
    /// <summary>On neither of NeverSink's lists: added from the game's files (round 126, T174 A).</summary>
    public bool FromGameFiles { get; init; }
    public FilterKind Kind { get; } = KindOf(Name, Class);
    /// <summary>"Uncut Skill Gem (Level 19)" -&gt; 19.</summary>
    public int? GemLevel { get; } = Name.StartsWith("Uncut", StringComparison.Ordinal) && InName().Match(Name) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
    /// <summary>"Waystone (Tier 15)" -&gt; 15.</summary>
    public int? WaystoneTier { get; } = Class == "Waystones" && InName().Match(Name) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>Shown base by rarity, as gear is: a table, not shelves.</summary>
    public bool ByRarity => Kind is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Jewels or FilterKind.Flasks;
    /// <summary>
    /// Gear laid out in brackets like currency, each base in one of them. Dillon 12-17 06:53 UTC: "For caster gear ... you care about the bases for them. They're
    /// not only like the higher tier ones, they have the same bases throughout their entirety. Same thing with stabs or staves. I'd love if these were put in
    /// tiers. Like the same kind of drag and drop interface that we have for currency."
    /// CLAUDE-CHOICE(caster-classes): wands, sceptres and staves, whose base decides the skill it grants and whose bases end at level 61 | IMPLIES: foci and
    /// quivers keep the table, as their higher bases replace the lower ones.
    /// </summary>
    public bool ByBracket => IsByBracket(Class);
    public static bool IsByBracket(string? cls) => cls is "Wands" or "Sceptres" or "Staves";
    /// <summary>The rarities a base in brackets is set for by itself; uniques lie on the Uniques page.</summary>
    // Any base can be shown in brackets since 12-17 (Dillon: "can we add both views actually?"), not only wands, sceptres and staves.
    public IReadOnlyList<string> RaritiesInBrackets => !ByRarity ? [] : AllRarities.Where(r => r != "Unique" && Rarities.Contains(r[0])).ToArray();
    /// <summary>The magic and rare ones fall with an unidentified tier.</summary>
    public bool HasTiers => Kind is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery;

    /// <summary>The rarities it is set for, in the page's order: none (one line) for currency and its like.</summary>
    public IReadOnlyList<string> RaritiesShown => !ByRarity ? [] : AllRarities.Where(r => Rarities.Contains(r[0])).ToArray();

    public static readonly string[] AllRarities = ["Normal", "Magic", "Rare", "Unique"];

    [GeneratedRegex(@"\((?:Level|Tier) (\d+)\)")] private static partial Regex InName();

    static FilterKind KindOf(string name, string cls) => cls switch
    {
        "Omen" => FilterKind.Omens,
        "Augment" => FilterKind.Runes,
        "Waystones" or "Tablet" => FilterKind.Waystones,
        "Map Fragments" or "Pinnacle Keys" or "Vault Keys" or "Expedition Logbook" or "Inscribed Ultimatum" or "Trial Coins" or "Relics" => FilterKind.Keys,
        "Skill Gems" or "Support Gems" => FilterKind.LineageGems,
        "Life Flasks" or "Mana Flasks" or "Charms" => FilterKind.Flasks,
        "Jewels" => FilterKind.Jewels,
        "Rings" or "Amulets" or "Belts" => FilterKind.Jewellery,
        "Helmets" or "Gloves" or "Boots" or "Body Armours" or "Foci" or "Tower Shields" or "Targes" or "Crest Shields" or "Bucklers" or "Quivers" => FilterKind.Armour,
        "Wands" or "Sceptres" or "One Hand Maces" or "Bows" or "Two Hand Maces" or "Quarterstaves" or "Crossbows" or "Staves" or "Spears" or "One Hand Swords"
            or "Two Hand Swords" or "Daggers" or "Traps" or "Talismans" => FilterKind.Weapons,
        "Wombgifts" or "Incubators" => FilterKind.Currency,
        "Stackable Currency" => name.StartsWith("Uncut ", StringComparison.Ordinal) ? FilterKind.UncutGems
            : name.Contains("Essence of", StringComparison.Ordinal) || name.EndsWith(" Essence", StringComparison.Ordinal) ? FilterKind.Essences
            : name.EndsWith("Catalyst", StringComparison.Ordinal) || Emotion(name) ? FilterKind.Catalysts : FilterKind.Currency,
        _ => FilterKind.Other,
    };

    // The distilled emotions: "Liquid Envy", "Diluted Liquid Greed", "Concentrated Liquid Fear" - but Liquid Verisium is an ore.
    static bool Emotion(string name) => name.Contains("Liquid ", StringComparison.Ordinal) && !name.Contains("Verisium", StringComparison.Ordinal);

    public static string KindName(FilterKind k) => k switch
    {
        FilterKind.Catalysts => "Catalysts and emotions", FilterKind.Runes => "Runes and soul cores", FilterKind.UncutGems => "Uncut gems",
        FilterKind.LineageGems => "Lineage gems", FilterKind.Waystones => "Waystones and tablets", FilterKind.Keys => "Keys and fragments",
        FilterKind.Flasks => "Flasks and charms", FilterKind.Jewellery => "Rings, amulets, belts", _ => k.ToString(),
    };
}

/// <summary>
/// Every base a filter can name. The list is FilterBlade's own (BaseTypes.csv from NeverSink's public files, MIT, kept in neversink/): it holds the filter's
/// class names, the sizes and defences filters ask for, and only what drops - the game's table has 5,497 bases, most of them the first game's. The game's
/// files add what is newer than that list by an item's own id: a renamed item takes its new name here too.
/// Since round 126 (T174) two more add what the built-in list lacks: NeverSink's newest copy of the same list from his GitHub (FilterUpstream.ListFile, fetched
/// once a day), and the game's own items that the trade site lists, gear and gems left out.
/// </summary>
public sealed class FilterItems
{
    public IReadOnlyList<FilterItem> All { get; }
    public IReadOnlyDictionary<string, FilterItem> ByName { get; }
    /// <summary>The uniques that fall on a base, by the base's name: a filter sees only the base of an unidentified unique.</summary>
    public IReadOnlyDictionary<string, string[]> Uniques { get; }
    /// <summary>Every name the game knows: its files', and FilterBlade's list's.</summary>
    public IReadOnlySet<string> Names { get; }
    /// <summary>FilterBlade's spelling of a base to the game's ("Fist of Kalguur" to "Fist Of Kalguur"), for each base whose two spellings differ.</summary>
    public IReadOnlyDictionary<string, string> Spelled { get; }
    /// <summary>What each rule can decide, worked out once (LevelBorders).</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<string, LevelBorders.Reach> Reached { get; } = new(StringComparer.Ordinal);

    /// <param name="onTrade">The trade site lists a base of this name; null when its list was not read.</param>
    /// <param name="tradeBases">The bases the trade site lists a unique on (TradeItemList.UniqueBasesOf); null when its list was not read.</param>
    /// <param name="newerList">Adds what NeverSink's newest kept list has (round 126); false only for a check that compares with the built-in list.</param>
    public FilterItems(BasesFile? bases, UniquesFile? uniques, IReadOnlyDictionary<string, string>? renames = null, Func<string, bool>? onTrade = null,
        Func<string, IReadOnlyList<string>>? tradeBases = null, bool newerList = true)
    {
        var list = new List<FilterItem>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in bases?.Bases ?? []) if (b.Name.Length > 0) names.Add(b.Name);
        // Dillon 12-18 03:37 UTC, "Tried loading again, different error.", the game refusing his filter: Line 4631: Unable to parse parameter for BaseType rule: No base types found exactly matching
        // "Legacy of Edyrns Tusks". FilterBlade's list spells it without the apostrophe, writes "Fist of Kalguur" for the game's "Fist Of Kalguur", and has a
        // "Legacy of Hysseg's Claw" the game does not have.
        // CLAUDE-CHOICE(game-spelling-wins): with the game's list read, a base of FilterBlade's list takes the game's name of the same letters, and one the game
        // has under no spelling is on no page and never written | IMPLIES: his settings for it move to the game's spelling (FilterPlan.Respell); a setting for
        // a base the game does not have stays in his file and makes no rule.
        var game = names.ToHashSet(StringComparer.Ordinal);
        var byLetters = game.GroupBy(FilterNames.Letters).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var spelled = new Dictionary<string, string>(StringComparer.Ordinal);
        // Round 126, Dillon 12-28 17:15 UTC: "I'd love to build a method for us to check against like the never sync GitHub to see when he adds new items and then
        // just place them into those tiers. There's like a sync function for that. I don't want to, again, copy his loop filter, but I do want to merge in the things."
        // CLAUDE-CHOICE(upstream-list-adds-only): the rows of NeverSink's newest list are read after the built-in ones, so only a name the built-in list does not
        // have is added from it | IMPLIES: a size, level or defence he changes on an old row is not taken; an item he adds is on the page the day his list has it.
        var rows = ReadCsv(Embedded("BaseTypes.csv")).Skip(1);
        if (newerList && FilterUpstream.KeptList() is { } newer) rows = rows.Concat(ReadCsv(newer).Skip(1));
        foreach (var f in rows)
        {
            if (f.Count < 12) continue;
            var name = f[1];
            if (renames != null && renames.TryGetValue(name, out var now)) name = now;
            if (game.Count > 0 && !game.Contains(name))
            {
                if (byLetters.GetValueOrDefault(FilterNames.Letters(name)) is not { } theirs) continue;
                spelled[name] = theirs;
                name = theirs;
            }
            // "Gold" has rules of its own by the size of the pile; it is no item to place on a shelf.
            names.Add(name);
            if (name == "Gold" || list.Any(i => i.Name == name)) continue;
            // "disa" is FilterBlade's word for a base it has switched off. CLAUDE-CHOICE(bases-not-in-game): one the trade site does not list either is not in the
            // game (Torture Wand, Lupine Sceptre, Dark Staff) | IMPLIES: it is on no page; the day the trade site lists it, it is. "nonDrop" is its word for a base
            // monsters never drop: on no page either, but for gear the trade site lists (made-bases-listed, below).
            var falls = f[9] != "nonDrop" && !(f[9] == "disa" && onTrade != null && !onTrade(name));
            var item = new FilterItem(name, f[0], Int(f, 2), f[3], Int(f, 5), Int(f, 4), Int(f, 23), Int(f, 25), Int(f, 27), falls)
            {
                Grants = f.Count > 20 ? string.Join(", ", f[20].Split("\\n").Select(g => g.Trim()).Where(g => g.StartsWith("Grants Skill:", StringComparison.Ordinal)).Select(g => g[13..].Trim())) : "",
            };
            // Dillon 12-17 21:58 UTC: "There's like other base types of rings that I'm not seeing here, like kinetic and all of that ... Make sure we're covering all
            // the bases." Kinetic, Biostatic, Refined Breach rings, Stalking and Sinew belts, Grasping Mail: made, not dropped, and sold on the trade site.
            // CLAUDE-CHOICE(made-bases-listed): gear bases monsters never drop but the trade site lists are listed, marked "not dropped by monsters" | IMPLIES: they
            // can be set like any base; their filter rules are written for them like any base; currency-like ones (artifacts, shards, Exotic Coinage) stay out.
            // CLAUDE-CHOICE(made-bases-not-unique-only): a made base only uniques use (Ancient Mail, Loaded Belt, Timeless Jewel) stays off the gear pages | IMPLIES:
            // it is on the Uniques page only, and only when a unique that drops falls on it (below).
            if (f[9] == "nonDrop" && item.ByRarity && item.Rarities != "U" && onTrade != null && onTrade(name)) item = item with { Drops = true, FromMonsters = false };
            list.Add(item);
        }
        // Round 126, Dillon 12-28 17:15 UTC, T174 answered: "It should add itself T174." (T174 A: the new items that are not gear are added by themselves.)
        // CLAUDE-CHOICE(game-items-not-gear): an item of the game's files that the trade site lists and neither list has is added by itself, with the game's class
        // and drop level, when it is no gear, no gem and of a kind the page has (omens, runes, currency) | IMPLIES: on 12-28 the 12 new omens, the 4 Vision Runes,
        // Rogue's Marker and Preserved Vertebrae; the ~940 gear bases neither list has stay off (T174 B was not picked); a [DNT] or "Not Shown" item never.
        if (bases != null && onTrade != null)
        {
            var classNames = bases.Classes.GroupBy(c => c.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
            var onList = list.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var b in bases.Bases)
            {
                if (b.Name.Length == 0 || b.Name == "Gold" || onList.Contains(b.Name) || b.Name.StartsWith("[DNT]", StringComparison.Ordinal)
                    || b.Name.Contains("Not Shown", StringComparison.Ordinal) || !onTrade(b.Name)) continue;
                if (classNames.GetValueOrDefault(b.Class) is not { Length: > 0 } cls) continue;
                var item = new FilterItem(b.Name, cls, b.DropLevel, "", 1, 1, 0, 0, 0, true) { FromGameFiles = true };
                if (item.ByRarity || item.Kind is FilterKind.Other or FilterKind.LineageGems or FilterKind.UncutGems) continue;
                onList.Add(b.Name);
                list.Add(item);
            }
        }
        // Dillon 12-18 (round 70): "I feel like the new uniques aren't in here when I'm looking at them." A unique's base comes from Path of Building 2's files
        // (GameDataBuilder.Pob2), and his copy has none of the uniques new in 1.0: 89 that drop had no base, the 72 new ones among them, so none was on the page.
        // CLAUDE-CHOICE(unique-base-from-trade): a unique that drops with no base takes the bases the trade site lists it on, as the price check does
        // (NewItemChoice) | IMPLIES: a unique the trade site does not list yet is on no base until it does (6 on 12-18), or Path of Building has it.
        Uniques = (uniques?.Uniques ?? []).Where(u => u.Drops)
            .SelectMany(u => BasesOf(u).Select(b => (Base: b, u.Name)))
            .GroupBy(p => p.Base)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Name).Distinct().Order().ToArray(), StringComparer.Ordinal);
        // Dillon 12-18 00:17 UTC: "feel like this is missing a lot of uniques ... Like, I don't see mage blood anywhere." FilterBlade's list leaves the unique
        // rarity off bases a unique falls on (Corvus Mantle, Prismatic Ring, every charm) and calls unique-only bases never dropped (Ancient Mail, Timeless
        // Jewel): the game's own list of the uniques that drop decides both.
        for (var n = 0; n < list.Count; n++)
        {
            if (!Uniques.ContainsKey(list[n].Name)) continue;
            var item = list[n];
            if (!item.Rarities.Contains('U')) item = item with { Rarities = item.Rarities + "U" };
            if (!item.Drops && item.Rarities == "U") item = item with { Drops = true };
            list[n] = item;
        }
        All = list;
        ByName = list.ToDictionary(i => i.Name, StringComparer.Ordinal);

        IReadOnlyList<string> BasesOf(UniqueInfo u) => u.Base is { Length: > 0 } b ? [b] : tradeBases?.Invoke(u.Name) ?? [];
        Names = names;
        Spelled = spelled;
    }

    /// <summary>A kind's items as the page lists them; Uniques are the bases a unique falls on.</summary>
    public IEnumerable<FilterItem> Of(FilterKind kind) => kind == FilterKind.Uniques
        ? All.Where(i => i.Rarities.Contains('U') && Uniques.ContainsKey(i.Name))
        : All.Where(i => i.Kind == kind && (!i.ByRarity || i.Rarities != "U"));

    static int Int(List<string> f, int at) => at < f.Count && int.TryParse(f[at], out var n) ? n : 0;

    internal static string Embedded(string name)
    {
        var a = Assembly.GetExecutingAssembly();
        var full = a.GetManifestResourceNames().First(n => n.EndsWith(name, StringComparison.Ordinal));
        using var r = new StreamReader(a.GetManifestResourceStream(full)!);
        return r.ReadToEnd();
    }

    static IEnumerable<List<string>> ReadCsv(string text)
    {
        var row = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in text)
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == ',' && !quoted) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n' && !quoted)
            {
                row.Add(cell.ToString().TrimEnd('\r')); cell.Clear();
                if (row.Count > 1) yield return row;
                row = [];
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); if (row.Count > 1) yield return row; }
    }
}
