using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Bases;

/// <summary>What a crafting currency does to an item, as the game's own CurrencyItems table words it (1.0, read 12-15).</summary>
public enum CraftDoes
{
    /// <summary>Its odds are not in the game's files or on poe2db (forgemarks, Vaal Orb, the Altered Collarbone ...): never guessed.</summary>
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
    /// <summary>"Desecrates a Rare Weapon or Quiver" - a bone (round 116): an Unrevealed modifier, revealed at the Well of Souls as a pick of three.</summary>
    Desecrate,
}

/// <summary>What an omen changes about the currency it is for. Reroll: the three a bone offers, once more (Omen of Abyssal Echoes); Ulaman, Amanamu,
/// Kurgal: a bone's pick holds that lord's modifier (Omen of the Sovereign, of the Liege, of the Blackblooded).</summary>
public enum OmenDoes { None, Two, Prefixes, Suffixes, Lowest, MostPrefixes, MostSuffixes, NotKnown, Reroll, Ulaman, Amanamu, Kurgal, Catalyse }

/// <summary>
/// One crafting currency: what it does, its Minimum Modifier Level (0 = none), and for an omen which currencies it changes and how. Why: for a currency
/// whose odds are not known, the reason in words. MaxLevel: the highest item level it is used on (0 = any; the Gnawed bones' 64). Classes: the item
/// classes it is used on (GameClass.Id; null = any).
/// </summary>
public sealed record CraftCurrency(string Name, CraftDoes Does, int Floor = 0, OmenDoes Omen = OmenDoes.None, CraftDoes[]? For = null, string Why = "",
    int MaxLevel = 0, IReadOnlyList<string>? Classes = null)
{
    /// <summary>It can put a modifier on the item, so a line can name it as what makes it.</summary>
    public bool Adds => Does is CraftDoes.ToMagic or CraftDoes.AddToMagic or CraftDoes.MagicToRare or CraftDoes.Alchemy or CraftDoes.AddToRare or CraftDoes.Swap
        or CraftDoes.Essence or CraftDoes.SwapForEssence or CraftDoes.Desecrate;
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
    /// <summary>The item classes (GameClass.Id) the Jawbones are used on - Weapon or Quiver (AbyssBenchTicketTypes, 12-25). Above Known: static fields start in order.</summary>
    public static readonly IReadOnlyList<string> Weapons =
    [
        "Claw", "Dagger", "Wand", "One Hand Sword", "One Hand Axe", "One Hand Mace", "Bow", "Staff", "Two Hand Sword", "Two Hand Axe", "Two Hand Mace",
        "Quiver", "Sceptre", "FishingRod", "Warstaff", "Spear", "Crossbow", "Flail", "TrapTool", "Talisman",
    ];

    /// <summary>The item classes the Ribs are used on - Armour.</summary>
    public static readonly IReadOnlyList<string> Armour = ["Body Armour", "Helmet", "Gloves", "Boots", "TowerShield", "Focus", "Buckler", "Targe", "CrestShield"];

    /// <summary>The item classes the Collarbones are used on - Amulet, Ring or Belt.</summary>
    public static readonly IReadOnlyList<string> Jewellery = ["Amulet", "Ring", "Belt"];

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
        // Round 138 - Dillon 12-29: "This needs to also support the catalyzing exaltation omen. Doesn't right now. It's specifically on like rings and
        // amulets." poe2db's words: "your next Exalted Orb will consume all Catalyst Quality to increase the chance of the corresponding type of Modifier"
        // (no number); how much is poe2wiki's (CatalyseWeight). The catalysts it reads are Catalysts below.
        Put(new("Omen of Catalysing Exaltation", CraftDoes.Omen, 0, OmenDoes.Catalyse, [CraftDoes.AddToRare], Classes: ["Ring", "Amulet"]));
        NotKnown("Omen of Light", "it needs a desecrated modifier on the item", CraftDoes.Remove);

        // Round 116 - Dillon 12-25 19:47 UTC: "why on earth does crafting bases say not known for jawbones what half baked system did we build there for
        // crafting odds search onlione for informationabout this". This CHANGES Claude's 12-15 choice that a bone's odds are never guessed ("poe2db has no
        // odds for desecrated modifiers"): how a bone works is known, only the exclusive modifiers' weights are not (CraftOdds bone-exclusive-even).
        // VERIFIED 12-25 in the game's own AbyssBenchTicketTypes table (read by the Cli): the classes each bone is used on (UsableOnItemClasses), the
        // Gnawed bones' MaximumItemLevel 64 and the Ancient bones' MinimumModLevel 40 - as poe2wiki's Gnawed and Ancient Jawbone pages say.
        void Bones(string part, IReadOnlyList<string> on)
        {
            Put(new("Gnawed " + part, CraftDoes.Desecrate, MaxLevel: 64, Classes: on));
            Put(new("Preserved " + part, CraftDoes.Desecrate, Classes: on));
            Put(new("Ancient " + part, CraftDoes.Desecrate, 40, Classes: on));
        }
        Bones("Jawbone", Weapons);
        Bones("Rib", Armour);
        Bones("Collarbone", Jewellery);
        Put(new("Preserved Cranium", CraftDoes.Desecrate, Classes: ["Jewel"]));
        Put(new("Preserved Vertebrae", CraftDoes.Desecrate, Classes: ["Map"]));
        Put(new("Altered Collarbone", CraftDoes.Unknown, Why: "how often it gives an otherworldly modifier is not in the game's files or on any site", Classes: Jewellery));
        // The omens' effects in the game's words (CurrencyItems.Description, read 12-25).
        Omen("Omen of Sinistral Necromancy", OmenDoes.Prefixes, CraftDoes.Desecrate); // "will add only prefix modifiers"
        Omen("Omen of Dextral Necromancy", OmenDoes.Suffixes, CraftDoes.Desecrate); // "will add only suffix modifiers"
        Omen("Omen of Abyssal Echoes", OmenDoes.Reroll, CraftDoes.Desecrate); // "you can reroll the options once"
        Omen("Omen of the Sovereign", OmenDoes.Ulaman, CraftDoes.Desecrate); // "Weapon or Jewellery ... will guarantee a random Ulaman modifier"
        Omen("Omen of the Liege", OmenDoes.Amanamu, CraftDoes.Desecrate); // "... a random Amanamu modifier"
        Omen("Omen of the Blackblooded", OmenDoes.Kurgal, CraftDoes.Desecrate); // "... a random Kurgal modifier"
        NotKnown("Omen of Putrefaction", "it replaces every modifier with up to 6 Unrevealed ones and corrupts the item: how many is not in the game's files", CraftDoes.Desecrate);
        return d;
    }

    /// <summary>The bones used on this item class (GameClass.Id), Gnawed first.</summary>
    public static IEnumerable<string> BonesFor(string classId) =>
        Known.Values.Where(c => c.Does == CraftDoes.Desecrate && c.Classes is { } on && on.Contains(classId, StringComparer.OrdinalIgnoreCase)).Select(c => c.Name);

    /// <summary>The lord an omen gives a modifier of (Omen of the Sovereign: "Ulaman"), or null.</summary>
    public static string? LordOf(OmenDoes omen) => omen switch { OmenDoes.Ulaman => "Ulaman", OmenDoes.Amanamu => "Amanamu", OmenDoes.Kurgal => "Kurgal", _ => null };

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
        if (name.EndsWith("bone", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" Rib", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" Cranium", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(" Vertebrae", StringComparison.OrdinalIgnoreCase))
            return new(name, CraftDoes.Unknown, Why: "a bone the game's table did not have on 12-25");
        if (name.EndsWith(" Catalyst", StringComparison.OrdinalIgnoreCase)) return new(name, CraftDoes.NoModifier);
        return new(name, CraftDoes.Unknown, Why: "its odds are not in the game's files or on poe2db");
    }

    /// <summary>An essence or an Alloy, by its name.</summary>
    public static bool IsEssence(string name) =>
        name.Contains("Essence of ", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" Alloy", StringComparison.OrdinalIgnoreCase);

    /// <summary>The orbs that can put a random modifier on an item, plain first, in crafting order.</summary>
    public static readonly IReadOnlyList<string> Makers =
        [.. AttemptCost.Common.Where(n => Of(n).Adds)];

    /// <summary>The omens that change this currency, whose effect the app can count; one used on some item classes only (Omen of Catalysing Exaltation:
    /// rings and amulets) only for one of them (classId: GameClass.Id, null = not known).</summary>
    public static IEnumerable<string> OmensFor(CraftDoes does, string? classId = null) =>
        Known.Values.Where(c => c.Does == CraftDoes.Omen && c.Omen != OmenDoes.NotKnown && c.For is { } on && on.Contains(does)
                                && (c.Classes is null || classId is not null && c.Classes.Contains(classId, StringComparer.OrdinalIgnoreCase))).Select(c => c.Name);

    /// <summary>
    /// The ring and amulet catalysts, each with the modifier tag its quality is for and the game's word for it ("Adds quality that enhances Life modifiers
    /// on a ring or amulet" - the game's BaseItemTypes descriptions as NeverSink's BaseTypes.csv holds them, read 12-29).
    /// CLAUDE'S READING (not his words): "the corresponding type of Modifier" is the modifiers with the game's tag of the same word (life, mana, fire ...);
    /// Carapace's "Armour, Evasion and Energy Shield" is the defences tag, which every armour, evasion and energy shield modifier carries.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, string Tag, string Words)> Catalysts =
    [
        ("Flesh Catalyst", "life", "Life"), ("Neural Catalyst", "mana", "Mana"), ("Carapace Catalyst", "defences", "Armour, Evasion and Energy Shield"),
        ("Adaptive Catalyst", "attribute", "Attribute"), ("Xoph's Catalyst", "fire", "Fire"), ("Tul's Catalyst", "cold", "Cold"),
        ("Esh's Catalyst", "lightning", "Lightning"), ("Chayula's Catalyst", "chaos", "Chaos"), ("Uul-Netol's Catalyst", "physical", "Physical"),
        ("Reaver Catalyst", "attack", "Attack"), ("Sibilant Catalyst", "caster", "Caster"), ("Skittering Catalyst", "speed", "Speed"),
        ("Necrotic Catalyst", "minion", "Minion"),
    ];

    /// <summary>A ring or amulet catalyst by its name, or null.</summary>
    public static (string Name, string Tag, string Words)? CatalystOf(string name) =>
        Catalysts.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Name: not null } c ? c : null;

    /// <summary>
    /// How many times as likely the Omen of Catalysing Exaltation makes the quality's type of modifier, at this much catalyst quality.
    /// poe2wiki's Omen of Catalysing Exaltation page (read 12-29 through a search's quote; poe2db gives no number): "At 20% quality, this omen multiplies
    /// the weight of the corresponding tagged modifiers by 5x", and 7.5x at 40% (a Breach Ring's most).
    /// CLAUDE-CHOICE(catalyse-weight-line): between and beyond the two points a straight line - from 1x at 0% to 5x at 20%, then 0.125x a point through
    /// 7.5x at 40% (8.1x at a Refined Breach Ring's 45%) | IMPLIES: only 20% and 40% are poe2wiki's own numbers; a Refined Breach Ring's 45% is a guess.
    /// </summary>
    public static double CatalyseWeight(int quality) => quality <= 0 ? 1 : quality <= 20 ? 1 + quality / 5.0 : 5 + (quality - 20) * 0.125;

    /// <summary>
    /// The most catalyst quality this base takes: 20%, plus its implicit "+N% to Maximum Quality" (Breach Ring +20%, Refined Breach Ring +25%: bases.json).
    /// CLAUDE-CHOICE(catalyse-quality-full): the omen is counted at the base's most quality | IMPLIES: an item with less quality on it is counted as if
    /// filled; with no base picked ("any Ring") it is 20%.
    /// </summary>
    public static int MaxQuality(string? baseName)
    {
        if (string.IsNullOrEmpty(baseName) || GameBasesSource.Get() is not { } file) return 20;
        var more = 0;
        foreach (var b in file.Bases.Where(b => b.Name.Equals(baseName, StringComparison.OrdinalIgnoreCase)).Take(1))
            foreach (var line in b.ImplicitLines)
                if (System.Text.RegularExpressions.Regex.Match(line, @"^\+(\d+)% to Maximum Quality$") is { Success: true } m) more += int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        return 20 + more;
    }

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
        (OmenDoes.Reroll, _) => "offers three more once",
        (OmenDoes.Ulaman or OmenDoes.Amanamu or OmenDoes.Kurgal, _) => $"one of the three is {LordOf(o.Omen)}'s",
        (OmenDoes.Catalyse, _) => "the catalyst's type more likely",
        _ => "",
    } : "";
}
