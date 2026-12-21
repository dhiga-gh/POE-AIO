using PoE2PriceTool.Net;

namespace PoE2PriceTool.Clipboard;

/// <summary>
/// An item as PoE2 copies it to the clipboard (Ctrl+C, or Ctrl+Alt+C for the advanced copy with each mod's name, tier and prefix or suffix).
/// Dillon 12-05 23:27: "Okay, let's go Control-C." Read by CopiedItemParser; turned into a trade item by CopiedItemReader.
/// </summary>
public sealed class CopiedItem
{
    /// <summary>The class as the game writes it on the first line ("Two Hand Maces", "Body Armours", "Wands").</summary>
    public string ItemClass { get; init; } = "";
    /// <summary>Normal, Magic, Rare, Unique, Currency, Gem ...</summary>
    public string Rarity { get; init; } = "";
    /// <summary>A rare's or unique's own name ("Doom Crusher"); "" when the item has none.</summary>
    public string Name { get; init; } = "";
    /// <summary>The line under the name as shown; for a magic item it holds the affix words ("Tyrannical Tawhoan Greatclub of Radiance").</summary>
    public string TypeLine { get; init; } = "";
    /// <summary>The base type alone ("Tawhoan Greatclub"), when the parser can tell; for a magic item, the type line without its affix words.</summary>
    public string BaseType { get; init; } = "";
    public int ItemLevel { get; init; }
    public int Quality { get; init; }
    public int StackSize { get; init; } = 1;
    public bool Identified { get; init; } = true;
    public bool Corrupted { get; init; }
    public bool Mirrored { get; init; }
    /// <summary>How many rune sockets the item has (the "Sockets:" line's S marks).</summary>
    public int RuneSockets { get; init; }

    /// <summary>Weapon numbers as the game shows them, with quality, runes and the item's own local mods already in them.</summary>
    public (double Min, double Max)? PhysicalDamage { get; init; }
    /// <summary>Each elemental damage range shown: ("Fire", 10, 20) ...; chaos damage is not elemental.</summary>
    public List<(string Element, double Min, double Max)> ElementalDamage { get; init; } = [];
    public (double Min, double Max)? ChaosDamage { get; init; }
    public double? AttacksPerSecond { get; init; }
    public double? CriticalHitChance { get; init; }

    /// <summary>Defence numbers as the game shows them.</summary>
    public double? Armour { get; init; }
    public double? Evasion { get; init; }
    public double? EnergyShield { get; init; }
    public double? BlockChance { get; init; }
    public double? Spirit { get; init; }

    /// <summary>True when the text is the advanced copy (Ctrl+Alt+C): mods come with headers naming them, their tier and prefix or suffix.</summary>
    public bool IsAdvanced { get; init; }
    public List<CopiedMod> Mods { get; init; } = [];
    /// <summary>A plain copy (Ctrl+C): every section after "Item Level" no rule knew, in order - the mods' candidates (CopiedItemParser's
    /// plain-mods-by-stat-match); the first one's lines are in Mods at PlainModsStart (PlainModsCount of them; -1 when none was taken). Empty for an
    /// advanced copy.</summary>
    public List<List<string>> PlainSections { get; init; } = [];
    public int PlainModsStart { get; init; } = -1;
    public int PlainModsCount { get; init; }
    public string RawText { get; init; } = "";
    /// <summary>The asking price as the game writes it on an item that is for sale ("~b/o 14 divine"); "" when the copy has none (round 64, his shop).</summary>
    public string Note { get; init; } = "";

    // The full item display (Dillon 12-06 06:52: "I'd rather just have the full item display. ... it should display like all the stats, all the
    // information, because you want to compare it all."): the fields below are read for the page; nothing prices by them.

    /// <summary>Each defence shown "(augmented)" - raised by quality or mods (Dillon 12-06 06:52: "evasion rating and quality are all in there").</summary>
    public bool ArmourAugmented { get; init; }
    public bool EvasionAugmented { get; init; }
    public bool EnergyShieldAugmented { get; init; }

    /// <summary>Item flags (Dillon 12-06 06:53: "we need to know if an item is corrupted, crafted, or fractured"): fractured when the copy has a
    /// "Fractured Item" section or any fractured line.</summary>
    public bool Fractured { get; init; }
    public bool Unidentified => !Identified;
    /// <summary>Any line crafted, fractured or desecrated - the item's icons.</summary>
    public bool HasCraftedLine => Mods.Any(m => m.IsCrafted);
    public bool HasFracturedLine => Mods.Any(m => m.IsFractured);
    public bool HasDesecratedLine => Mods.Any(m => m.IsDesecrated);

    /// <summary>What the item requires ("Requires: Level 65, 114 Int", or the "Requirements:" section's "Level: 75" / "Int: 128" lines); 0 = none.</summary>
    public int RequiredLevel { get; init; }
    public int RequiredStr { get; init; }
    public int RequiredDex { get; init; }
    public int RequiredInt { get; init; }

    /// <summary>One entry per socket (Count = RuneSockets). The copy names no rune or soul core, so each Name is "" and its Lines empty; what the
    /// sockets give is <see cref="RuneLines"/> (their total).</summary>
    public List<SocketedItem> Socketed { get; init; } = [];
    /// <summary>The skills the item grants, as written after "Grants Skill: " ("Level 18 Spellslinger").</summary>
    public List<string> GrantedSkills { get; init; } = [];
    /// <summary>The base's art in the game files (RePoE base_items' visual_identity.dds_file); "" when the base is not known from the copy alone
    /// (a magic item's plain copy - CopiedItemReader finds its base and the art).</summary>
    public string BaseArt { get; init; } = "";

    /// <summary>The lines by kind, for the page: enchants, the anointment alone ("Allocates ..." - Dillon 12-06 06:52 "Like anointments"), implicits, and
    /// the lines the sockets give ("(rune)").</summary>
    public IEnumerable<CopiedLine> EnchantLines => Mods.Where(m => m.Kind == "enchant").SelectMany(m => m.Lines);
    public IEnumerable<CopiedLine> Anointments => EnchantLines.Where(l => l.Text.StartsWith("Allocates ", StringComparison.Ordinal));
    public IEnumerable<CopiedLine> ImplicitLines => Mods.Where(m => m.Kind == "implicit").SelectMany(m => m.Lines);
    public IEnumerable<CopiedLine> RuneLines => Mods.Where(m => m.Kind == "rune").SelectMany(m => m.Lines);
}

/// <summary>One mod: one line, or a hybrid's several lines under one header in the advanced copy.</summary>
public sealed class CopiedMod
{
    /// <summary>implicit, explicit, fractured, desecrated, crafted, rune, enchant - the line's own marker, as the trade site names its kinds.</summary>
    public string Kind { get; init; } = "explicit";
    /// <summary>"prefix", "suffix", or "" when the copy does not say (a plain Ctrl+C, an implicit, a unique's mod).</summary>
    public string Generation { get; init; } = "";
    /// <summary>The mod's name in the advanced copy ("Tyrannical"); "" otherwise.</summary>
    public string ModName { get; init; } = "";
    /// <summary>The "(Tier: N)" the game shows in the advanced copy, exactly as written (the game's own numbering); null when not shown.</summary>
    public int? GameTier { get; init; }
    /// <summary>The header's tags in the advanced copy ("Damage", "Physical", "Attack").</summary>
    public List<string> Tags { get; init; } = [];
    public List<CopiedLine> Lines { get; init; } = [];

    /// <summary>The mod's own marks, for the page's per-line icons (Dillon 12-06 06:53: "I'd kind of prefer icons.").</summary>
    public bool IsFractured => Kind == "fractured";
    public bool IsCrafted => Kind == "crafted";
    public bool IsDesecrated => Kind == "desecrated";

    /// <summary>A Vaal unique modifier (cultivated): the advanced copy heads it "{ Vaal Unique Modifier — Damage, Physical, Attack, Ailment }" (his
    /// Atziri's Acuity, 12-21 08:35 UTC). Its lines are explicit lines (ItemMod.Cultivated).</summary>
    public bool Cultivated { get; init; }
}

/// <summary>One stat line of a mod.</summary>
public sealed class CopiedLine
{
    /// <summary>The line as the game shows it, without the advanced copy's ranges and without the kind marker: "165% increased Physical Damage".</summary>
    public string Text { get; init; } = "";
    /// <summary>The numbers on the line, in order (165; or 2 and 19 for "Adds 2 to 19 ..."). A "reduced"/"less" line keeps its numbers positive as shown.</summary>
    public List<double> Values { get; init; } = [];
    /// <summary>Each number's roll range from the advanced copy ("165(155-169)" gives 155-169), in the same order; empty in a plain copy.</summary>
    public List<(double Min, double Max)> Ranges { get; init; } = [];
}
