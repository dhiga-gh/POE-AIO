using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Bases;

/// <summary>What a crafting currency does to an item, as the game's own CurrencyItems table words it (1.0, read 12-15).</summary>
public enum CraftDoes
{
    /// <summary>Its odds are not in the game's files or on poe2db (bones, forgemarks, Vaal Orb ...): never guessed.</summary>
    Unknown,
    /// <summary>"Upgrades a Normal item to a Magic item with 1 modifier" - Orb of Transmutation.</summary>
    ToMagic,
    /// <summary>"Augments a Magic item with a new random modifier" - Orb of Augmentation.</summary>
    AddToMagic,
    /// <summary>"Upgrades a Magic item to a Rare item, adding 1 modifier" - Regal Orb.</summary>
    MagicToRare,
    /// <summary>"Upgrades a Normal or Magic item to a Rare item with 4 random modifiers" - Orb of Alchemy.</summary>
    Alchemy,
    /// <summary>"Augments a Rare item with a new random modifier" - Exalted Orb.</summary>
    AddToRare,
    /// <summary>"Removes a random modifier and augments a Rare item with a new random modifier" - Chaos Orb.</summary>
    Swap,
    /// <summary>"Removes a random modifier from an item" - Orb of Annulment.</summary>
    Remove,
    /// <summary>"Upgrades a Magic item to a Rare item, adding a guaranteed modifier" - Lesser, plain and Greater essences.</summary>
    Essence,
    /// <summary>"Removes a random modifier and augments a Rare item with a new guaranteed modifier" - Perfect and corrupted essences, Alloys.</summary>
    SwapForEssence,
    /// <summary>"Fracture a random modifier on a rare item with at least 4 Fracturable modifiers, locking it in place."</summary>
    Fracture,
    /// <summary>An omen: changes the next currency of its kind.</summary>
    Omen,
    /// <summary>Changes no modifier's presence (Divine Orb, quality, sockets): a cost only.</summary>
    NoModifier,
}

/// <summary>What an omen changes about the currency it is for.</summary>
public enum OmenDoes { None, Two, Prefixes, Suffixes, Lowest, MostPrefixes, MostSuffixes, NotKnown }

/// <summary>
/// One crafting currency: what it does, its Minimum Modifier Level (0 = none), and for an omen which currencies it changes and how. Why: for a currency
/// whose odds are not known, the reason in words.
/// </summary>
public sealed record CraftCurrency(string Name, CraftDoes Does, int Floor = 0, OmenDoes Omen = OmenDoes.None, CraftDoes[]? For = null, string Why = "")
{
    /// <summary>It can put a modifier on the item, so a line can name it as what makes it.</summary>
    public bool Adds => Does is CraftDoes.ToMagic or CraftDoes.AddToMagic or CraftDoes.MagicToRare or CraftDoes.Alchemy or CraftDoes.AddToRare or CraftDoes.Swap
        or CraftDoes.Essence or CraftDoes.SwapForEssence;
}

/// <summary>
/// What each crafting currency does, for the odds of an outcome's lines (CraftOdds). Dillon 12-15 17:45: "I want you to say what currency you're using to
/// get this modifier ... so we can't do a calculation on the actual odds of this occurring."
/// VERIFIED 12-15: the effects are the game's own words (CurrencyItems.Description, its 49 "toggle_item" omens among them); the Minimum Modifier Levels
/// are the ones the items show - 35 on a Greater Regal Orb he price checked, the others read on poe2db.tw's page of each orb (12-15), where the Greater
/// Regal Orb says the same 35.
/// </summary>
public static class CraftCurrencies
{
    static readonly Dictionary<string, CraftCurrency> Known = Make();

    static Dictionary<string, CraftCurrency> Make()
    {
        var d = new Dictionary<string, CraftCurrency>(StringComparer.OrdinalIgnoreCase);
        void Put(CraftCurrency c) => d[c.Name] = c;
        void Three(string name, CraftDoes does, int greater, int perfect)
        {
            Put(new(name, does));
            Put(new("Greater " + name, does, greater));
            Put(new("Perfect " + name, does, perfect));
        }
        Three("Orb of Transmutation", CraftDoes.ToMagic, 44, 70);
        Three("Orb of Augmentation", CraftDoes.AddToMagic, 44, 70);
        Three("Regal Orb", CraftDoes.MagicToRare, 35, 50);
        Three("Exalted Orb", CraftDoes.AddToRare, 35, 50);
        Three("Chaos Orb", CraftDoes.Swap, 35, 50);
        Put(new("Orb of Alchemy", CraftDoes.Alchemy));
        Put(new("Orb of Annulment", CraftDoes.Remove));
        Put(new("Fracturing Orb", CraftDoes.Fracture));
        foreach (var n in new[] { "Divine Orb", "Blessed Orb", "Artificer's Orb", "Armourer's Scrap", "Blacksmith's Whetstone", "Arcanist's Etcher", "Scroll of Wisdom", "Hinekora's Lock" })
            Put(new(n, CraftDoes.NoModifier));
        Put(new("Vaal Orb", CraftDoes.Unknown, Why: "a corruption's odds are not in the game's files"));
        Put(new("Orb of Chance", CraftDoes.Unknown, Why: "its odds are not in the game's files"));

        void Omen(string name, OmenDoes omen, params CraftDoes[] on) => Put(new(name, CraftDoes.Omen, 0, omen, on));
        void NotKnown(string name, string why, params CraftDoes[] on) => Put(new(name, CraftDoes.Omen, 0, OmenDoes.NotKnown, on, why));
        Omen("Omen of Whittling", OmenDoes.Lowest, CraftDoes.Swap);
        Omen("Omen of Sinistral Erasure", OmenDoes.Prefixes, CraftDoes.Swap);
        Omen("Omen of Dextral Erasure", OmenDoes.Suffixes, CraftDoes.Swap);
        Omen("Omen of Sinistral Alchemy", OmenDoes.MostPrefixes, CraftDoes.Alchemy);
        Omen("Omen of Dextral Alchemy", OmenDoes.MostSuffixes, CraftDoes.Alchemy);
        Omen("Omen of Sinistral Coronation", OmenDoes.Prefixes, CraftDoes.MagicToRare);
        Omen("Omen of Dextral Coronation", OmenDoes.Suffixes, CraftDoes.MagicToRare);
        Omen("Omen of Greater Exaltation", OmenDoes.Two, CraftDoes.AddToRare);
        Omen("Omen of Sinistral Exaltation", OmenDoes.Prefixes, CraftDoes.AddToRare);
        Omen("Omen of Dextral Exaltation", OmenDoes.Suffixes, CraftDoes.AddToRare);
        Omen("Omen of Greater Annulment", OmenDoes.Two, CraftDoes.Remove);
        Omen("Omen of Sinistral Annulment", OmenDoes.Prefixes, CraftDoes.Remove);
        Omen("Omen of Dextral Annulment", OmenDoes.Suffixes, CraftDoes.Remove);
        Omen("Omen of Sinistral Crystallisation", OmenDoes.Prefixes, CraftDoes.SwapForEssence);
        Omen("Omen of Dextral Crystallisation", OmenDoes.Suffixes, CraftDoes.SwapForEssence);
        NotKnown("Omen of Homogenising Exaltation", "how it picks the \"same type\" is not in the game's files", CraftDoes.AddToRare);
        NotKnown("Omen of Homogenising Coronation", "how it picks the \"same type\" is not in the game's files", CraftDoes.MagicToRare);
        NotKnown("Omen of Catalysing Exaltation", "how much the quality raises the chance is not in the game's files", CraftDoes.AddToRare);
        NotKnown("Omen of Light", "it needs a desecrated modifier on the item", CraftDoes.Remove);
        return d;
    }

    /// <summary>What a currency does; an essence or an Alloy by the class's own list (GameClass.Essences). Anything else the table above does not name is
    /// Unknown, with the reason in words.</summary>
    public static CraftCurrency Of(string name, GameClass? itemClass = null)
    {
        if (Known.TryGetValue(name, out var k)) return k;
        if (IsEssence(name))
        {
            var mine = itemClass?.Essences.Where(r => r.Essence.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList() ?? [];
            if (mine.Count == 0)
                return new(name, CraftDoes.Unknown, Why: itemClass is null ? "the item class is not known" : $"it has no modifier for {itemClass.Name}");
            return new(name, mine[0].Perfect ? CraftDoes.SwapForEssence : CraftDoes.Essence);
        }
        if (name.StartsWith("Omen of", StringComparison.OrdinalIgnoreCase)) return new(name, CraftDoes.Omen, 0, OmenDoes.NotKnown, [], "what it changes is not a modifier's chance the app can work out");
        if (name.EndsWith("bone", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" Rib", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" Cranium", StringComparison.OrdinalIgnoreCase))
            return new(name, CraftDoes.Unknown, Why: "poe2db has no odds for desecrated modifiers");
        if (name.EndsWith(" Catalyst", StringComparison.OrdinalIgnoreCase)) return new(name, CraftDoes.NoModifier);
        return new(name, CraftDoes.Unknown, Why: "its odds are not in the game's files or on poe2db");
    }

    /// <summary>An essence or an Alloy, by its name.</summary>
    public static bool IsEssence(string name) =>
        name.Contains("Essence of ", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" Alloy", StringComparison.OrdinalIgnoreCase);

    /// <summary>The orbs that can put a random modifier on an item, plain first, in crafting order.</summary>
    public static readonly IReadOnlyList<string> Makers =
        [.. AttemptCost.Common.Where(n => Of(n).Adds)];

    /// <summary>The omens that change this currency, whose effect the app can count.</summary>
    public static IEnumerable<string> OmensFor(CraftDoes does) =>
        Known.Values.Where(c => c.Does == CraftDoes.Omen && c.Omen != OmenDoes.NotKnown && c.For is { } on && on.Contains(does)).Select(c => c.Name);

    /// <summary>An omen's effect in a few words, for its tile ("only prefixes", "adds two").</summary>
    public static string OmenWords(string name) => Of(name) is { Does: CraftDoes.Omen } o ? (o.Omen, o.For?.FirstOrDefault()) switch
    {
        (OmenDoes.Two, CraftDoes.Remove) => "removes two",
        (OmenDoes.Two, _) => "adds two",
        (OmenDoes.Prefixes, CraftDoes.Swap or CraftDoes.Remove or CraftDoes.SwapForEssence) => "removes only prefixes",
        (OmenDoes.Suffixes, CraftDoes.Swap or CraftDoes.Remove or CraftDoes.SwapForEssence) => "removes only suffixes",
        (OmenDoes.Prefixes, _) => "adds only prefixes",
        (OmenDoes.Suffixes, _) => "adds only suffixes",
        (OmenDoes.Lowest, _) => "removes the lowest level one",
        (OmenDoes.MostPrefixes, _) => "3 prefixes",
        (OmenDoes.MostSuffixes, _) => "3 suffixes",
        _ => "",
    } : "";
}
