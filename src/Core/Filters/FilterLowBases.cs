namespace PoE2PriceTool.Filters;

/// <summary>
/// NeverSink's unidentified-tier rules for gear ($type->ut->rare and ut->magic: the named lists gear4a to gear5c, and the catch-all anyremaining4gear and
/// anyremaining5gear, which tests no base at all) show a magic or rare piece of tier 4 or 5 in maps whatever its base's level. Dillon 12-22 20:00 UTC: "I keep
/// seeing a bunch of tier 4, tier 5 rares and magics that have a lower required level, like they're just lower level bases. Why is that? Is that just because of
/// the filter this was based on? If so, can we remove those? I want to keep like, you know, any kind of like exceptional bases and all of that, and like chance
/// normal drops, but you know, like I don't want to see a required level 62 chess piece in tier 4 because we're supposed to be filtering those out."
/// CLAUDE'S READING (not his words): "chess piece" is a chest piece (body armour); a lower level base is one whose drop level (the level it asks for) is under
/// the line; "exceptional bases" are exceptional pieces (quality 21 and up, a socket more than the class rolls), which pass every hide rule of the app
/// (FilterBuilder.Put's guard); "chance normal drops" are white bases, which these rules never show.
/// CLAUDE-CHOICE(lower-bases-line-65): the line is drop level 65, where the endgame bases start; a number he changes on the gear page
/// (LevelBorders.LowerBasesBelow) | IMPLIES: the level 61 and 62 bases (Glorious Plate, Stone Cuirass, Heroic Armour) are lower bases; a level 65 one is not.
/// CLAUDE-CHOICE(lower-bases-class-best): a class whose best base that monsters drop is under the line keeps its best: its line is that level (Sceptres and
/// Quivers, best 61) | IMPLIES: a tier 4 rare of the best sceptre or quiver still shows.
/// CLAUDE-CHOICE(lower-bases-never-set): only the bases he never set in that rarity in maps, counted as FilterCrafting counts them | IMPLIES: the wands, staves,
/// sceptres and quivers under 65 that he set keep his settings; a base set "as the filter has it" keeps NeverSink's rules.
/// CLAUDE-CHOICE(lower-bases-all-tier-rules): every one of those rules that asks for tier 4 or 5, NeverSink's named lists as well as the catch-all | IMPLIES: a
/// tier 4 rare of a base NeverSink lists (a Bone Wand, a Heroic Armour) that he never set is hidden; tiers 2 and 3 stay as NeverSink has them (T149, left as it is).
/// CLAUDE-CHOICE(lower-bases-gear-only): weapons and armour | IMPLIES: rings, amulets, belts, jewels and flasks keep NeverSink's tier rules (their own rules, the
/// "j" tiers; a ring's base differs by its implicit, not by its level).
/// </summary>
public static class FilterLowBases
{
    /// <summary>The line a new plan starts with.</summary>
    public const int Line = 65;

    /// <summary>The order the hide rules stand in among the app's rules before the same rule of the filter: after the crafting ones, before a base's minimum.</summary>
    internal const int Order = -290;

    /// <summary>The rarities the rules are taken from.</summary>
    internal static readonly string[] Rarities = ["Magic", "Rare"];

    /// <summary>A rule of NeverSink's unidentified-tier section for gear that asks for tier 4 or more: on, deciding (not Continue), showing.</summary>
    public static bool Is(FilterRule r) =>
        r.On && !r.Hides && !r.Continues && r.Type is "ut->rare" or "ut->magic"
        && (r.Tier.StartsWith("gear", StringComparison.Ordinal) || r.Tier.StartsWith("anyremaining", StringComparison.Ordinal) && r.Tier.EndsWith("gear", StringComparison.Ordinal))
        && r.Condition("UnidentifiedItemTier") is { Op: ">=" } c && c.Number >= 4;

    /// <summary>The rules in a filter, by their index.</summary>
    public static IReadOnlySet<int> Rules(FilterFile f) => f.Rules.Where(Is).Select(r => r.Index).ToHashSet();

    /// <summary>Each gear class's line: the setting, or the best level its bases drop at when that is lower (lower-bases-class-best).</summary>
    public static IReadOnlyDictionary<string, int> Lines(FilterItems items, int below) =>
        items.All.Where(Gear).Where(i => i.Drops && i.FromMonsters).GroupBy(i => i.Class).ToDictionary(g => g.Key, g => Math.Min(below, g.Max(i => i.DropLevel)));

    /// <summary>A weapon or armour base under its class's line.</summary>
    public static bool Under(IReadOnlyDictionary<string, int> lines, FilterItem item) => Gear(item) && lines.TryGetValue(item.Class, out var line) && item.DropLevel < line;

    static bool Gear(FilterItem i) => i.Kind is FilterKind.Weapons or FilterKind.Armour;
}
