namespace PoE2PriceTool.Filters;

/// <summary>
/// NeverSink's crafting-base section ($type->endgame->normalcraft: its "economy" groups and its "any" tiers), which shows white and magic bases in maps for
/// crafting on. Dillon 12-18 (his picture of a magic Cinquedea in a map): "Still seeing this Syncada. I mean, honestly, if this is another of those things
/// that's in like this chancing base or whatever, like endgame crafting thing, like I've already set that. So I don't know that we even need the section that
/// filter blade automatically sets up for it."
/// CLAUDE'S READING (not his words): "Syncada" is the Cinquedea, and the message answers T143 (12-18 05:42 UTC) with its option A - those rules stop showing
/// white and magic bases he never set, in maps; a base he set shows only where his own settings show it; rare ones, and every base he set, stay as they are.
/// CLAUDE-CHOICE(crafting-section-scope): the section is every rule whose type starts "endgame->normalcraft->" and that decides a drop (not a decorator that
/// only restyles and goes on, not a hide); the chancing rules ($type->chancing), the exotic bases and the rare tiers are not part of it | IMPLIES: a chancing
/// base he never set still shows as NeverSink has it, and so does a rare Cinquedea (the rare tier-1 rules).
/// CLAUDE-CHOICE(crafting-never-set): a base counts as set when it has any setting of his for that rarity in maps - a bracket, as the filter has it, a
/// minimum item level or parts | IMPLIES: a base he set only for the campaign is hidden from these rules in maps; one he set "as the filter has it" keeps them.
/// </summary>
public static class FilterCrafting
{
    /// <summary>The order the hide rules stand in among the app's rules before the same rule of the filter (FilterBuilder's groups): first.</summary>
    internal const int Order = -300;

    /// <summary>The rarities the section's rules are taken from.</summary>
    internal static readonly string[] Rarities = ["Normal", "Magic"];

    /// <summary>A rule of the section: on, deciding (not Continue), showing.</summary>
    public static bool Is(FilterRule r) => r.On && !r.Hides && !r.Continues && r.Type.StartsWith("endgame->normalcraft->", StringComparison.Ordinal);

    /// <summary>The section's rules in a filter, by their index.</summary>
    public static IReadOnlySet<int> Rules(FilterFile f) => f.Rules.Where(Is).Select(r => r.Index).ToHashSet();

    /// <summary>He has a setting for this base in this rarity in maps.</summary>
    public static bool Set(IReadOnlySet<(string, string?, FilterPlace)> wishes, FilterItem item, string rarity) => wishes.Contains((item.Name, rarity, FilterPlace.Maps));

    /// <summary>
    /// A hide rule's lines before one of the section's rules: that rule's own conditions but its names, class and rarity (the hide rule names its bases and
    /// its rarity itself), so it hides exactly what that rule would show of them.
    /// </summary>
    internal static string Limits(FilterRule r) =>
        string.Concat(r.Conditions.Where(c => c.Key is not ("BaseType" or "Class" or "Rarity")).Select(c => FilterBuilder.Written(c) + "\n"));
}
