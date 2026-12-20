namespace PoE2PriceTool.Data;

/// <summary>
/// The game's shield classes. 0.5 had one, "Shield" (151 bases, RePoE still lists it); 1.0 split it into "TowerShield" (Tower Shields, 60 bases, str),
/// "Targe" (Targes, 47, str/dex) and "CrestShield" (Crest Shields, 45, str/int) - VERIFIED in 1.0's ItemClasses and BaseItemTypes, 12-11. Bucklers stay
/// their own class, as before.
/// CLAUDE-CHOICE(shield-classes-1.0): every list that named "Shield" names all four, so a 1.0 shield is an armour piece, gets its defence boxes, its
/// attribute choice and its game modifiers as a 0.5 shield did | IMPLIES: a list of the app's that names "Shield" alone misses a 1.0 shield.
/// </summary>
public static class ShieldClasses
{
    /// <summary>The class ids: 0.5's and 1.0's.</summary>
    public static readonly string[] All = ["Shield", "TowerShield", "Targe", "CrestShield"];

    /// <summary>The 1.0 class ids alone (the game files' since 1.0).</summary>
    public static readonly string[] Split = ["TowerShield", "Targe", "CrestShield"];

    /// <summary>
    /// True when a class named in a list of his (notable-affixes.json's "itemClasses") covers the item's class: the same class, or his "Shield" and any
    /// 1.0 shield class. CLAUDE-CHOICE(shield-classes-1.0): his 12-05 Shields entry ("The most important thing with shields is just high armor.") keeps
    /// covering every shield after the split, so his file is not changed.
    /// </summary>
    public static bool Covers(string listed, string? itemClass) =>
        itemClass != null && (listed.Equals(itemClass, StringComparison.OrdinalIgnoreCase) || listed.Equals("Shield", StringComparison.OrdinalIgnoreCase) && Is(itemClass));

    /// <summary>True for a shield class, by its id or by the name a copy shows ("Tower Shields", "Targes", "Shields"); a buckler is not one.</summary>
    public static bool Is(string? itemClass)
    {
        if (string.IsNullOrWhiteSpace(itemClass)) return false;
        var n = itemClass.Replace(" ", "", StringComparison.Ordinal);
        if (n.EndsWith('s')) n = n[..^1];
        return All.Contains(n, StringComparer.OrdinalIgnoreCase);
    }
}
