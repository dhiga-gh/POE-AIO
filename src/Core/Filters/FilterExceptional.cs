namespace PoE2PriceTool.Filters;

/// <summary>
/// Exceptional gear, as NeverSink's [[0300]] Exceptional Items rules have it: white, magic or rare, uncorrupted, with quality over 20% (overqual1q2, any class)
/// or one socket more than its base rolls (oversockt2s3 and oversockt2s2, by class). Dillon 12-17 23:58 UTC: "So if an item's exceptional, especially
/// exceptional sockets, you should always show it."
/// </summary>
public static class FilterExceptional
{
    /// <summary>The quality from which a piece is exceptional.</summary>
    public const int Quality = 21;

    /// <summary>The classes that roll 2 sockets, so 3 is exceptional (oversockt2s3).</summary>
    public static readonly HashSet<string> RollTwo = ["Body Armours", "Bows", "Crossbows", "Quarterstaves", "Staves", "Talismans", "Traps", "Two Hand Maces", "Two Hand Swords"];

    /// <summary>The classes that roll 1 socket, so 2 is exceptional (oversockt2s2). The rest (rings, amulets, belts, quivers, jewels, flasks, charms) have no
    /// sockets to count.</summary>
    public static readonly HashSet<string> RollOne = ["Boots", "Bucklers", "Crest Shields", "Daggers", "Foci", "Gloves", "Helmets", "One Hand Maces", "One Hand Swords",
        "Sceptres", "Spears", "Targes", "Tower Shields", "Wands"];

    /// <summary>How many sockets make a piece of this class exceptional; null for a class without sockets.</summary>
    public static int? Sockets(FilterItem item) => RollTwo.Contains(item.Class) ? 3 : RollOne.Contains(item.Class) ? 2 : null;

    /// <summary>
    /// The lines a rule of the app's that hides gear carries, so it hides only what is not exceptional: "Quality &lt; 21" and, for a class with sockets,
    /// "Sockets &lt; 3" or "Sockets &lt; 2". Empty for what is not gear, and for uniques.
    /// CLAUDE-CHOICE(exceptional-passes-hides): an exceptional piece passes the app's hide rules to the rules after them - the filter he started from, which
    /// shows it - rather than a rule of the app's own showing it | IMPLIES: it shows with the look that filter gives it there (NeverSink's exceptional look, or
    /// the look of an exotic base whose rule stands above the exceptional ones); a corrupted piece with that quality or those sockets passes too, and shows
    /// where that filter shows it.
    /// </summary>
    /// <param name="rarities">The rarity or rarities the rule is for ("Magic", "Normal Magic"); null for every one.</param>
    public static string Guard(FilterItem item, string? rarities)
    {
        if (!item.ByRarity || rarities != null && !rarities.Split(' ').Any(r => r is "Normal" or "Magic" or "Rare")) return "";
        return $"Quality < {Quality}\n" + (Sockets(item) is { } s ? $"Sockets < {s}\n" : "");
    }
}
