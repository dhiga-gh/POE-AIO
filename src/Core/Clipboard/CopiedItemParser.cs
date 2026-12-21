// CopiedItemParser - reads the text PoE2 puts on the clipboard: Ctrl+C, or Ctrl+Alt+C for the advanced copy (each mod under a header
// naming it, its tier and prefix or suffix). English client text only.
//
// The rules were taken from Exiled Exchange 2 (github.com/Kvan7/Exiled-Exchange-2, branch master) and written again in C#, not copied
// line by line - Dillon 12-05: "we keep it C# and we look at like their functions and convert them into C# functions. I don't think we
// should rip things directly." Taken from:
//   renderer/src/parser/Parser.ts - itemTextToSections, parseNamePlate, parseUnidentified, parseCorrupted, parseMirrored,
//     parseItemLevel, parseRequirements, parseStackSize, parseAugmentSockets, parseArmour, parseWeapon, parsePriceNote,
//     parseSuperior / parseExceptional, markupConditionParser, parseModifiers / parseModifiersPoe2, removeLinesEnding
//   renderer/src/parser/advanced-mod-desc.ts - the kind markers, parseModType, parseModInfoLine, isModInfoLine, groupLinesByMod
//   renderer/src/parser/stat-translations.ts - the value(range) pattern, " - Unscalable Value", reminder text in brackets
//   renderer/public/data/en/client_strings.js - the English strings
// Dillon 12-05: "Control-C needs to also obviously be able to ignore things that aren't like an item ... it should not look up things
// that aren't." So anything that is not an item gives null, never an error.

using System.Globalization;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Clipboard;

/// <summary>Turns PoE2's copied item text into a <see cref="CopiedItem"/>; anything that is not an item gives null.</summary>
public static partial class CopiedItemParser
{
    private const int MaxLength = 20_000;
    private const string Separator = "--------";
    private const string ItemClassPrefix = "Item Class: ";
    private const string RarityPrefix = "Rarity: ";
    private const string ItemLevelPrefix = "Item Level: ";
    private const string StackSizePrefix = "Stack Size: ";
    private const string SocketsPrefix = "Sockets: ";
    private const string NotePrefix = "Note: ";
    private const string RequiresPrefix = "Requires: ";
    private const string RequirementsPrefix = "Requirements";
    private const string GrantsSkillPrefix = "Grants Skill: ";
    private const string CannotUseItem = "You cannot use this item. Its stats will be ignored";
    private const string UnscalableValue = " — Unscalable Value";
    private const char HeaderDash = '—';

    /// <summary>The markers at a line's end, in the order EE2's parseModType tests them.</summary>
    private static readonly (string Marker, string Kind)[] KindMarkers =
    [
        (" (enchant)", "enchant"),
        (" (implicit)", "implicit"),
        (" (fractured)", "fractured"),
        (" (crafted)", "crafted"),
        (" (rune)", "rune"),
        (" (added rune)", "rune"),
        (" (desecrated)", "desecrated"),
    ];

    /// <summary>Weapon damage lines that name one element (client_strings FIRE_DAMAGE, COLD_DAMAGE, LIGHTNING_DAMAGE).</summary>
    private static readonly (string Prefix, string Element)[] ElementLines =
    [
        ("Fire Damage: ", "Fire"),
        ("Cold Damage: ", "Cold"),
        ("Lightning Damage: ", "Lightning"),
    ];

    // CLAUDE-CHOICE(base): an item is taken as PoE1 (and gives null) when a line says "Critical Strike Chance: " (PoE2 says "Critical Hit
    // Chance: "), its Sockets line has PoE1 colours or links (R, B, W, A, "-"), or it has a PoE1 influence line of its own | IMPLIES: a
    // PoE1 item with none of these (a plain ring, say) still reads as a PoE2 item; a PoE2 line that ever used these words would be refused.
    private static readonly HashSet<string> Poe1OnlyLines =
    [
        "Shaper Item", "Elder Item", "Crusader Item", "Hunter Item", "Redeemer Item", "Warlord Item",
        "Synthesised Item", "Searing Exarch Item", "Eater of Worlds Item",
    ];
    private static readonly char[] Poe1SocketMarks = ['R', 'B', 'W', 'A', '-'];

    /// <summary>
    /// True only for PoE2 item text: the first non-empty line starts with "Item Class: ", the next non-empty line starts with
    /// "Rarity: ", and the text has "--------" separators. Cheap, and never throws.
    /// </summary>
    public static bool LooksLikeItem(string? text)
    {
        try
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return false;
            if (!text.Contains(Separator, StringComparison.Ordinal)) return false;
            bool sawClass = false;
            foreach (ReadOnlySpan<char> rawLine in text.AsSpan().EnumerateLines())
            {
                ReadOnlySpan<char> line = rawLine.Trim();
                if (line.IsEmpty) continue;
                if (!sawClass)
                {
                    if (!line.StartsWith(ItemClassPrefix, StringComparison.Ordinal)) return false;
                    sawClass = true;
                    continue;
                }
                return line.StartsWith(RarityPrefix, StringComparison.Ordinal);
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Reads a copied item. Returns null for anything that is not a PoE2 item: empty text, any other text, text over 20,000 characters,
    /// a PoE1 item it can tell apart. Never throws.
    /// </summary>
    public static CopiedItem? Parse(string? text)
    {
        try
        {
            return ParseItem(text);
        }
        catch
        {
            return null;
        }
    }

    private static CopiedItem? ParseItem(string? text)
    {
        if (!LooksLikeItem(text)) return null;
        // CLAUDE-CHOICE(base): RawText keeps the text with its line ends made "\n", not the text exactly as copied | IMPLIES: a "\r\n"
        // in the clipboard is not kept in RawText.
        string raw = text!.Replace("\r\n", "\n").Replace('\r', '\n');
        List<List<string>> sections = SplitSections(raw);
        if (sections.Count < 2) return null;

        // EE2: "You cannot use this item" sits in the plate's third line; drop it and join the plate to the next section.
        if (sections[0].Count >= 3 && sections[0][2] == CannotUseItem)
        {
            sections[0].RemoveAt(2);
            sections[1].InsertRange(0, sections[0]);
            sections.RemoveAt(0);
        }

        List<string> plate = sections[0];
        if (plate.Count < 3 || !plate[0].StartsWith(ItemClassPrefix, StringComparison.Ordinal)
            || !plate[1].StartsWith(RarityPrefix, StringComparison.Ordinal)) return null;
        if (LooksLikePoe1(sections)) return null;

        string itemClass = plate[0][ItemClassPrefix.Length..].Trim();
        string rarity = plate[1][RarityPrefix.Length..].Trim();
        string line3 = Markup(plate[2]);
        string? line4 = plate.Count > 3 ? Markup(plate[3]) : null;
        // A rare or unique has its own name over the base; unidentified it shows the base alone.
        bool named = rarity is "Rare" or "Unique" && line4 != null;
        string name = named ? line3 : "";
        string typeLine = named ? line4! : line3;

        bool isAdvanced = sections.Skip(1).Any(s => s.Any(IsModInfoLine));
        // Known before the sections are read, so a flavour section ahead of "Unidentified" is never taken for mods.
        var d = new Draft { Identified = !sections.Skip(1).Any(s => UnidentifiedRegex().IsMatch(s[0])) };
        foreach (List<string> section in sections.Skip(1))
            ReadSection(section, rarity, isAdvanced, d);
        // Granted skills wherever they sit: a section of their own (his Vortex Spire, Woe Bane, Lifesprig in data/checks.jsonl) or among a mod's lines.
        foreach (string line in sections.Skip(1).SelectMany(s => s))
            if (After(line, GrantsSkillPrefix) is { } skill && skill.Trim().Length > 0 && !d.GrantedSkills.Contains(skill.Trim()))
                d.GrantedSkills.Add(skill.Trim());

        string baseType = rarity switch
        {
            "Magic" => MagicBaseType(typeLine, d, isAdvanced),
            "Normal" or "Rare" or "Unique" => named ? typeLine : StripQualityWord(typeLine),
            _ => typeLine,
        };

        return new CopiedItem
        {
            ItemClass = itemClass,
            Rarity = rarity,
            Name = name,
            TypeLine = typeLine,
            BaseType = baseType,
            ItemLevel = d.ItemLevel,
            Quality = d.Quality,
            StackSize = d.StackSize,
            Identified = d.Identified,
            Corrupted = d.Corrupted,
            Mirrored = d.Mirrored,
            RuneSockets = d.RuneSockets,
            PhysicalDamage = d.Physical,
            ElementalDamage = d.Elemental,
            ChaosDamage = d.Chaos,
            AttacksPerSecond = d.AttacksPerSecond,
            CriticalHitChance = d.CriticalHitChance,
            Armour = d.Armour,
            Evasion = d.Evasion,
            EnergyShield = d.EnergyShield,
            BlockChance = d.BlockChance,
            Spirit = d.Spirit,
            IsAdvanced = isAdvanced,
            Mods = d.Mods,
            PlainSections = d.PlainSections,
            PlainModsStart = d.PlainModsStart,
            PlainModsCount = d.PlainModsCount,
            RawText = raw,
            Note = d.Note,
            ArmourAugmented = d.ArmourAugmented,
            EvasionAugmented = d.EvasionAugmented,
            EnergyShieldAugmented = d.EnergyShieldAugmented,
            Fractured = d.Fractured || d.Mods.Any(m => m.Kind == "fractured"),
            RequiredLevel = d.RequiredLevel,
            RequiredStr = d.RequiredStr,
            RequiredDex = d.RequiredDex,
            RequiredInt = d.RequiredInt,
            // CLAUDE-CHOICE(copy-socket-names): the copy text names no rune or soul core (his Vortex Spire: "Sockets: S" and one "(rune)" line), so
            // each socket is listed with Name "" and no lines; the lines they give are the "(rune)" lines, as one total | IMPLIES: the page shows
            // "N sockets" and the rune lines for a copied item, the rune's name only for a listing whose answer names it.
            Socketed = Enumerable.Range(0, d.RuneSockets).Select(i => new PoE2PriceTool.Net.SocketedItem(i, "", "", [])).ToList(),
            GrantedSkills = d.GrantedSkills,
            BaseArt = ArtPath(baseType, typeLine),
        };
    }

    /// <summary>What has been read so far; CopiedItem's properties are init-only, so it is built once at the end.</summary>
    private sealed class Draft
    {
        public int ItemLevel, Quality, StackSize = 1, RuneSockets;
        public bool Identified = true, Corrupted, Mirrored, ItemLevelSeen, ExplicitTaken;
        public string Note = "";
        public bool Fractured, ArmourAugmented, EvasionAugmented, EnergyShieldAugmented;
        public int RequiredLevel, RequiredStr, RequiredDex, RequiredInt;
        public readonly List<string> GrantedSkills = [];
        public (double Min, double Max)? Physical, Chaos;
        public double? AttacksPerSecond, CriticalHitChance, Armour, Evasion, EnergyShield, BlockChance, Spirit;
        public readonly List<(string Element, double Min, double Max)> Elemental = [];
        public readonly List<CopiedMod> Mods = [];
        /// <summary>Every unknown section after Item Level in a plain copy (the mods candidates), and where the first one's mods sit in Mods.</summary>
        public readonly List<List<string>> PlainSections = [];
        public int PlainModsStart = -1, PlainModsCount;
    }

    /// <summary>Splits on "--------" lines (EE2 itemTextToSections), dropping empty sections.</summary>
    private static List<List<string>> SplitSections(string text)
    {
        var sections = new List<List<string>>();
        var current = new List<string>();
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd();
            if (line == Separator)
            {
                if (current.Count > 0) sections.Add(current);
                current = [];
                continue;
            }
            // CLAUDE-CHOICE(base): blank lines inside a section are dropped (the advanced copy can put one between mod groups) |
            // IMPLIES: nothing reads a blank line; a mod's lines run on to the next header across a blank line, as in EE2.
            if (line.Length == 0) continue;
            current.Add(line);
        }
        if (current.Count > 0) sections.Add(current);
        return sections;
    }

    private static bool LooksLikePoe1(List<List<string>> sections)
    {
        foreach (List<string> section in sections)
        {
            foreach (string line in section)
            {
                if (line.StartsWith("Critical Strike Chance: ", StringComparison.Ordinal)) return true;
                if (line.StartsWith(SocketsPrefix, StringComparison.Ordinal)
                    && line.IndexOfAny(Poe1SocketMarks, SocketsPrefix.Length) >= 0) return true;
                if (section.Count == 1 && Poe1OnlyLines.Contains(line)) return true;
            }
        }
        return false;
    }

    /// <summary>Each section is read by the first rule that knows it, as EE2's parser list does.</summary>
    private static void ReadSection(List<string> s, string rarity, bool isAdvanced, Draft d)
    {
        string first = s[0];
        if (UnidentifiedRegex().IsMatch(first)) { d.Identified = false; return; }
        if (first.Trim() is "Corrupted" or "Twice Corrupted" or "Unmodifiable") { d.Corrupted = true; return; }
        if (s.Count == 1 && first == "Mirrored") { d.Mirrored = true; return; }
        // HYPOTHESIS (EE2's string; none of his copies is fractured): a fractured item has a "Fractured Item" section; its lines end " (fractured)" in a
        // plain copy, or sit under "{ Fractured Prefix Modifier ... }" in the advanced copy. Crafted lines' advanced header is VERIFIED (his Vortex
        // Spire, "{ Crafted Suffix Modifier ... }"); a plain copy's " (crafted)" ending is EE2's, not yet seen.
        if (s.Count == 1 && first == "Fractured Item") { d.Fractured = true; return; }
        if (s.Count == 1 && first is "Sanctified" or "Foil Unique") return;
        if (first.StartsWith(RequiresPrefix, StringComparison.Ordinal) || first.StartsWith(RequirementsPrefix, StringComparison.Ordinal))
        {
            ReadRequirements(s, d);
            return;
        }
        if (ReadItemLevel(s, d)) return;
        if (first.StartsWith(StackSizePrefix, StringComparison.Ordinal))
        {
            // "Stack Size: 2,448/40" - EE2 keeps only digits and the slash.
            string count = first[StackSizePrefix.Length..].Split('/')[0];
            if (TryNumber(count, out double n)) d.StackSize = (int)n;
            return;
        }
        if (first.StartsWith(SocketsPrefix, StringComparison.Ordinal))
        {
            d.RuneSockets = first[SocketsPrefix.Length..].Count(c => c == 'S');
            return;
        }
        if (s.FirstOrDefault(l => l.StartsWith(NotePrefix, StringComparison.Ordinal)) is { } note)
        {
            d.Note = note[NotePrefix.Length..].Trim();
            return;
        }
        if (ReadProperties(s, d)) return;

        // EE2 reads mods only on Normal, Magic, Rare and Unique items.
        if (rarity is not ("Normal" or "Magic" or "Rare" or "Unique")) return;
        if (IsModInfoLine(first)) { ReadAdvancedSection(s, d); return; }
        string? marked = KindOfLines(s);
        if (marked is "enchant" or "rune" or "implicit") { ReadOneModPerLine(s, marked, d); return; }
        if (s.All(l => l.StartsWith(GrantsSkillPrefix, StringComparison.Ordinal))) return;

        // CLAUDE-CHOICE(base): in the plain copy the explicit mods are the first section after "Item Level" that no rule above knows, on
        // a magic, rare or unique item that is identified; every later unknown section is flavour or help text and is skipped (EE2 tells
        // them apart with its stat list, which this parser does not have) | IMPLIES: a plain-copy section of mods that comes after
        // another unknown section would be skipped; in the advanced copy only sections under headers are mods.
        // CLAUDE-CHOICE(plain-mods-by-stat-match): every such section is also kept as a candidate (CopiedItem.PlainSections), and the reader takes as
        // the mods the candidate with the most lines the trade stat list knows (the first one on a tie, so today's copies read the same); the others
        // are kept as "other text" | IMPLIES: a new property or section ("Static Charges: 3/5") never hides the mods; a plain copy whose mods are all
        // unknown still reads its first unknown section as the mods.
        if (isAdvanced || !d.ItemLevelSeen || !d.Identified) return;
        if (rarity is not ("Magic" or "Rare" or "Unique")) return;
        d.PlainSections.Add([.. s]);
        if (d.ExplicitTaken) return;
        d.ExplicitTaken = true;
        d.PlainModsStart = d.Mods.Count;
        ReadOneModPerLine(s, "explicit", d);
        d.PlainModsCount = d.Mods.Count - d.PlainModsStart;
    }

    /// <summary>A plain-copy section's lines as mods, one mod per line, each line's kind from its marker (else explicit) - what the parser reads its
    /// first unknown section with; for the reader's choice among PlainSections (plain-mods-by-stat-match). Never throws.</summary>
    public static List<CopiedMod> ModsFromLines(IReadOnlyList<string> lines)
    {
        var d = new Draft();
        try { ReadOneModPerLine([.. lines], "explicit", d); }
        catch { return []; }
        return d.Mods;
    }

    private static bool ReadItemLevel(List<string> s, Draft d)
    {
        foreach (string line in s)
        {
            if (!line.StartsWith(ItemLevelPrefix, StringComparison.Ordinal)) continue;
            if (TryNumber(line[ItemLevelPrefix.Length..].Trim(), out double n)) d.ItemLevel = (int)n;
            d.ItemLevelSeen = true;
            return true;
        }
        return false;
    }

    /// <summary>The weapon and defence numbers (EE2 parseWeapon, parseArmour, parseSpirit, parseQualityNested). True when the section had any.</summary>
    private static bool ReadProperties(List<string> s, Draft d)
    {
        // CLAUDE-CHOICE(base): a unique's weapon and defence numbers are kept as shown (EE2 clears them on uniques for its own search) |
        // IMPLIES: whatever reads CopiedItem decides whether a unique's numbers are used.
        bool any = false;
        foreach (string line in s)
        {
            string? rest;
            if ((rest = After(line, "Quality: ")) != null) { d.Quality = (int)(FirstNumber(rest) ?? 0); any = true; }
            else if ((rest = After(line, "Physical Damage: ")) != null) { d.Physical = FirstRange(rest); any = true; }
            else if ((rest = After(line, "Elemental Damage: ")) != null) { AddElemental(rest, "", d); any = true; }
            // CLAUDE-CHOICE(base): "Chaos Damage: " is read like the elemental lines - HYPOTHESIS: EE2's English strings have no chaos
            // damage line, so this text is a guess at the game's | IMPLIES: if the game words it otherwise, ChaosDamage stays null.
            else if ((rest = After(line, "Chaos Damage: ")) != null) { d.Chaos = FirstRange(rest); any = true; }
            else if ((rest = After(line, "Critical Hit Chance: ")) != null) { d.CriticalHitChance = FirstNumber(rest); any = true; }
            else if ((rest = After(line, "Attacks per Second: ")) != null) { d.AttacksPerSecond = FirstNumber(rest); any = true; }
            // "Energy Shield: 112 (augmented)" (his Check Crown): the mark says quality or mods raised it.
            else if ((rest = After(line, "Armour: ")) != null) { d.Armour = FirstNumber(rest); d.ArmourAugmented = rest.Contains(Augmented); any = true; }
            else if ((rest = After(line, "Evasion Rating: ")) != null) { d.Evasion = FirstNumber(rest); d.EvasionAugmented = rest.Contains(Augmented); any = true; }
            else if ((rest = After(line, "Energy Shield: ")) != null) { d.EnergyShield = FirstNumber(rest); d.EnergyShieldAugmented = rest.Contains(Augmented); any = true; }
            else if ((rest = After(line, "Block chance: ")) != null) { d.BlockChance = FirstNumber(rest); any = true; }
            else if ((rest = After(line, "Spirit: ")) != null) { d.Spirit = FirstNumber(rest); any = true; }
            else if (line.StartsWith("Reload Time: ", StringComparison.Ordinal) || line.StartsWith("Runic Ward: ", StringComparison.Ordinal)) any = true;
            else
            {
                foreach (var (prefix, element) in ElementLines)
                {
                    if ((rest = After(line, prefix)) == null) continue;
                    AddElemental(rest, element, d);
                    any = true;
                    break;
                }
            }
        }
        return any;
    }

    private const string Augmented = "(augmented)";

    /// <summary>
    /// The requirements, in either form his copies show (data/checks.jsonl): "Requires: Level 65, 114 Int" (one line), or a "Requirements:" section
    /// of "Level: 65" / "Int: 150" lines. Str, Dex and Int also read as Strength, Dexterity, Intelligence; any "(unmet)" or "(augmented)" mark and
    /// "[a|b]" markup are skipped.
    /// </summary>
    private static void ReadRequirements(List<string> s, Draft d)
    {
        foreach (string raw in s)
        {
            string line = PoE2PriceTool.Net.ItemMod.StripMarkup(raw).Trim();
            if (After(line, RequiresPrefix) is { } rest)
            {
                foreach (string part in rest.Split(','))
                {
                    string p = part.Trim();
                    if (p.StartsWith("Level", StringComparison.Ordinal)) SetRequirement("Level", FirstNumber(p), d);
                    else SetRequirement(RequirementWord().Match(p).Value, FirstNumber(p), d);
                }
                continue;
            }
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0) SetRequirement(line[..colon].Trim(), FirstNumber(line[(colon + 2)..]), d);
        }
    }

    private static void SetRequirement(string name, double? value, Draft d)
    {
        if (value is not { } v) return;
        int n = (int)v;
        if (name == "Level") d.RequiredLevel = n;
        else if (name.StartsWith("Str", StringComparison.Ordinal)) d.RequiredStr = n;
        else if (name.StartsWith("Dex", StringComparison.Ordinal)) d.RequiredDex = n;
        else if (name.StartsWith("Int", StringComparison.Ordinal)) d.RequiredInt = n;
    }

    /// <summary>The base's art path (EquipmentBases.ArtFor): by the base type, else the type line; "" when neither is a base RePoE lists. Never throws,
    /// so a problem reading the art never makes the item "not an item".</summary>
    private static string ArtPath(string baseType, string typeLine)
    {
        try
        {
            return PoE2PriceTool.Data.EquipmentBases.ArtFor(baseType) ?? PoE2PriceTool.Data.EquipmentBases.ArtFor(typeLine) ?? "";
        }
        catch
        {
            return "";
        }
    }


    /// <summary>"27-36 (fire), 9-13 (cold), 5-82 (lightning)": each range with the element named in its brackets.</summary>
    private static void AddElemental(string rest, string lineElement, Draft d)
    {
        foreach (Match m in DamageRangeRegex().Matches(rest))
        {
            if (!TryNumber(m.Groups["min"].Value, out double min) || !TryNumber(m.Groups["max"].Value, out double max)) continue;
            string element = m.Groups["tag"].Value switch
            {
                "fire" => "Fire",
                "cold" => "Cold",
                "lightning" => "Lightning",
                // CLAUDE-CHOICE(base): an "Elemental Damage" range whose brackets name no element gets element "" | IMPLIES: whatever
                // reads ElementalDamage must treat "" as "element not shown".
                _ => lineElement,
            };
            d.Elemental.Add((element, min, max));
        }
    }

    /// <summary>The advanced copy: every line after a header belongs to that header's mod (EE2 groupLinesByMod).</summary>
    private static void ReadAdvancedSection(List<string> s, Draft d)
    {
        string? header = null;
        var statLines = new List<string>();
        foreach (string line in s)
        {
            if (!IsModInfoLine(line)) { statLines.Add(line); continue; }
            if (header != null) AddAdvancedMod(header, statLines, d);
            header = line;
            statLines = [];
        }
        if (header != null) AddAdvancedMod(header, statLines, d);
    }

    private static void AddAdvancedMod(string header, List<string> statLines, Draft d)
    {
        string kind = KindOfLines(statLines) ?? "explicit";
        string generation = "", modName = "";
        int? tier = null;
        var tags = new List<string>();
        var cultivated = false;

        // "{ Fractured Prefix Modifier "Flaring" (Tier: 1) — Damage, Physical, Attack }" (EE2 parseModInfoLine)
        string[] parts = header[1..^1].Split(HeaderDash).Select(p => p.Trim()).ToArray();
        Match m = ModifierLineRegex().Match(parts[0]);
        if (m.Success)
        {
            string type = m.Groups["type"].Value.Trim();
            // His Atziri's Acuity (12-21 08:35 UTC): "{ Vaal Unique Modifier — Life }" heads a cultivated line (a Vaal Cultivation Orb's).
            cultivated = StripLeadingWord(ref type, "Vaal");
            bool fractured = StripLeadingWord(ref type, "Fractured");
            if (fractured) kind = "fractured";
            if (StripLeadingWord(ref type, "Desecrated")) { if (!fractured) kind = "desecrated"; }
            else if (StripLeadingWord(ref type, "Crafted")) { if (!fractured) kind = "crafted"; }
            switch (type)
            {
                case "Prefix Modifier": generation = "prefix"; break;
                case "Suffix Modifier": generation = "suffix"; break;
                case "Implicit Modifier": kind = "implicit"; break;
                // EE2 gives these the generation "corrupted"; CopiedMod.Generation has no such value, so it stays "".
                case "Corruption Enhancement": kind = "enchant"; break;
                case "Enhancement": kind = "enchant"; break;
            }
            modName = m.Groups["name"].Value;
            if (m.Groups["tier"].Success && int.TryParse(m.Groups["tier"].Value, out int t)) tier = t;
        }
        // The text after the first dash is the tags, unless it is a "N% Increased" roll note (then the tags, if any, come before it).
        string? tagText = parts.Length >= 3 ? parts[1]
            : parts.Length == 2 && !IncreasedRegex().IsMatch(parts[1]) ? parts[1] : null;
        if (!string.IsNullOrEmpty(tagText)) tags.AddRange(tagText.Split(", ").Select(x => x.Trim()).Where(x => x.Length > 0));

        if (statLines.Count > 0 && VeiledGeneration(statLines[0]) is string veiled)
        {
            kind = "desecrated";
            if (generation == "") generation = veiled;
        }

        List<CopiedLine> lines = StatLines(statLines).Select(ReadLine).ToList();
        // CLAUDE-CHOICE(base): a mod left with no lines (only "Grants Skill:" or reminder text under its header) is not added |
        // IMPLIES: a unique's granted skill is not in Mods.
        if (lines.Count == 0) return;
        d.Mods.Add(new CopiedMod { Kind = kind, Generation = generation, ModName = modName, GameTier = tier, Tags = tags, Lines = lines, Cultivated = cultivated });
    }

    /// <summary>The plain copy, and rune / enchant sections in either copy: each line is a mod of its own, its kind from its marker.</summary>
    private static void ReadOneModPerLine(List<string> s, string sectionKind, Draft d)
    {
        foreach (string line in StatLines(s))
        {
            string kind = KindOfLine(line) ?? sectionKind;
            string generation = "";
            if (VeiledGeneration(line) is string veiled) { kind = "desecrated"; generation = veiled; }
            d.Mods.Add(new CopiedMod { Kind = kind, Generation = generation, Lines = [ReadLine(line)] });
        }
    }

    // CLAUDE-CHOICE(base): an unrevealed desecrated mod ("Desecrated Prefix" / "Desecrated Suffix", EE2's veiled mod) is a mod of kind
    // "desecrated" with that prefix or suffix and its one line of text, no values | IMPLIES: whatever prices it must skip a line with no
    // values or treat it as unrevealed.
    private static string? VeiledGeneration(string line) => line switch
    {
        "Desecrated Prefix" => "prefix",
        "Desecrated Suffix" => "suffix",
        _ => null,
    };

    /// <summary>The lines that are stats: reminder text in brackets and "Grants Skill:" lines are left out (EE2 linesToStatStrings).</summary>
    private static IEnumerable<string> StatLines(IEnumerable<string> lines)
    {
        bool inReminder = false;
        foreach (string line in lines)
        {
            if (line.TrimStart().StartsWith('(')) inReminder = true;
            if (inReminder)
            {
                if (line.TrimEnd().EndsWith(')')) inReminder = false;
                continue;
            }
            if (line.StartsWith(GrantsSkillPrefix, StringComparison.Ordinal)) continue;
            yield return line;
        }
    }

    /// <summary>
    /// One stat line: "165(155-169)% increased Physical Damage (fractured)" gives Text "165% increased Physical Damage", Values [165] and
    /// Ranges [(155, 169)]. The kind marker and " — Unscalable Value" are taken off.
    /// </summary>
    private static CopiedLine ReadLine(string line)
    {
        string text = StripEndings(line).Replace("()", "");
        var values = new List<double>();
        var ranges = new List<(double Min, double Max)>();
        string shown = ValueRegex().Replace(text, m =>
        {
            string value = m.Groups["value"].Value;
            values.Add(TryNumber(value, out double v) ? v : 0);
            if (!m.Groups["min"].Success) return value;
            string minText = m.Groups["min"].Value;
            string maxText = m.Groups["max"].Success ? m.Groups["max"].Value : minText; // "(5)": EE2 reads it as 5-5
            if (TryNumber(minText, out double a) && TryNumber(maxText, out double b))
            {
                // CLAUDE-CHOICE(base): a range written high-to-low ("48(50-46)% reduced ...") is stored low-to-high, (46, 50) |
                // IMPLIES: Ranges always has Min <= Max; which end is the better roll is not kept.
                ranges.Add((Math.Min(a, b), Math.Max(a, b)));
                return value;
            }
            return m.Value; // brackets that are not a roll range stay as written
        });
        return new CopiedLine { Text = shown.Trim(), Values = values, Ranges = ranges };
    }

    private static string StripEndings(string line)
    {
        string text = line.TrimEnd();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (marker, _) in KindMarkers)
            {
                if (!text.EndsWith(marker, StringComparison.Ordinal)) continue;
                text = text[..^marker.Length].TrimEnd();
                changed = true;
            }
            if (text.EndsWith(UnscalableValue, StringComparison.Ordinal))
            {
                text = text[..^UnscalableValue.Length].TrimEnd();
                changed = true;
            }
        }
        return text;
    }

    private static string? KindOfLine(string line)
    {
        string text = line.TrimEnd();
        foreach (var (marker, kind) in KindMarkers)
            if (text.EndsWith(marker, StringComparison.Ordinal)) return kind;
        return null;
    }

    /// <summary>The first marker, in EE2's order, that any of the lines ends with.</summary>
    private static string? KindOfLines(IReadOnlyList<string> lines)
    {
        foreach (var (marker, kind) in KindMarkers)
            foreach (string line in lines)
                if (line.TrimEnd().EndsWith(marker, StringComparison.Ordinal)) return kind;
        return null;
    }

    /// <summary>
    /// A magic item's base: EE2 (magic-name.ts) tries every run of words in the name against its list of bases; this parser has no such
    /// list, so it takes off the prefix and suffix names the advanced copy gives, and only when each is found where it should be.
    /// In the plain copy the affix words cannot be told from the base, so BaseType is left "" there.
    /// </summary>
    private static string MagicBaseType(string typeLine, Draft d, bool isAdvanced)
    {
        if (!d.Identified) return StripQualityWord(typeLine); // unidentified, the name is the base alone
        if (!isAdvanced) return "";
        string baseType = typeLine;
        foreach (CopiedMod mod in d.Mods)
        {
            if (mod.Kind is "implicit" or "rune" or "enchant" || mod.Generation == "") continue;
            if (mod.ModName == "") return "";
            if (mod.Generation == "prefix" && baseType.StartsWith(mod.ModName + " ", StringComparison.Ordinal))
                baseType = baseType[(mod.ModName.Length + 1)..];
            else if (mod.Generation == "suffix" && baseType.EndsWith(" " + mod.ModName, StringComparison.Ordinal))
                baseType = baseType[..^(mod.ModName.Length + 1)];
            else
                return "";
        }
        return baseType.Trim();
    }

    /// <summary>"Superior Divine Crown" gives "Divine Crown" (EE2 parseSuperior / parseExceptional).</summary>
    private static string StripQualityWord(string name)
    {
        foreach (string word in QualityWords)
            if (name.StartsWith(word, StringComparison.Ordinal)) return name[word.Length..];
        return name;
    }

    private static readonly string[] QualityWords = ["Superior ", "Exceptional "];

    /// <summary>EE2 markupConditionParser: drops "&lt;&lt;set:..&gt;&gt;" and keeps only the first branch of "&lt;if:..&gt;{...}".</summary>
    private static string Markup(string text)
    {
        if (!text.Contains('<')) return text;
        text = MarkupSetRegex().Replace(text, "");
        return MarkupIfRegex().Replace(text, m => m.Groups[1].Value.StartsWith("if:", StringComparison.Ordinal) ? m.Groups[2].Value : "");
    }

    private static bool IsModInfoLine(string line) => line.StartsWith('{') && line.EndsWith('}');

    private static bool StripLeadingWord(ref string type, string word)
    {
        if (!type.StartsWith(word + " ", StringComparison.Ordinal)) return false;
        type = type[word.Length..].Trim();
        return true;
    }

    private static string? After(string line, string prefix) =>
        line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..] : null;

    private static double? FirstNumber(string text)
    {
        Match m = FirstNumberRegex().Match(text);
        return m.Success && TryNumber(m.Value, out double v) ? v : null;
    }

    private static (double Min, double Max)? FirstRange(string text)
    {
        Match m = DamageRangeRegex().Match(text);
        if (!m.Success || !TryNumber(m.Groups["min"].Value, out double min) || !TryNumber(m.Groups["max"].Value, out double max)) return null;
        return (min, max);
    }

    // CLAUDE-CHOICE(base): a comma between digit groups is read as a thousands mark ("1,043" is 1043), in property lines (EE2 does
    // this) and in mod lines (EE2 does not) | IMPLIES: a mod line "+1,000 to Armour" gives the one value 1000, not 1 and 0.
    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>A number with its optional roll range: "165(155-169)", "-10(-15--5)", "1.5(1.2-1.8)", "+57". From EE2 stat-translations.ts.</summary>
    [GeneratedRegex(@"(?<![\d)])(?<value>[+-]?\d+(?:,\d{3})*(?:\.\d+)?)(?:\((?<min>.[^)-]*)(?:-(?<max>[^)]+))?\))?")]
    private static partial Regex ValueRegex();

    /// <summary>A mod header's first part: type, optional quoted name, optional tier and rank (client_strings MODIFIER_LINE).</summary>
    [GeneratedRegex(@"^(?<type>[^""(]+?)\s*(?:""(?<name>[^""]*)"")?\s*(?:\(Tier: (?<tier>\d+)\))?\s*(?:\(Rank: (?<rank>\d+)\))?$")]
    private static partial Regex ModifierLineRegex();

    [GeneratedRegex(@"^(.*)% Increased$")]
    private static partial Regex IncreasedRegex();

    [GeneratedRegex(@"^Unidentified(?:\s*\(Tier\s*(?<tier>\d+)\))?$")]
    private static partial Regex UnidentifiedRegex();

    /// <summary>"414-1,043 (augmented)" or "27-36 (fire)".</summary>
    [GeneratedRegex(@"(?<min>\d[\d,]*(?:\.\d+)?)-(?<max>\d[\d,]*(?:\.\d+)?)(?:\s*\((?<tag>[^)]*)\))?")]
    private static partial Regex DamageRangeRegex();

    [GeneratedRegex(@"[+-]?\d[\d,]*(?:\.\d+)?")]
    private static partial Regex FirstNumberRegex();

    /// <summary>The attribute in a "Requires:" part ("114 Int", "50 (unmet) Strength").</summary>
    [GeneratedRegex(@"\b(?:Str|Dex|Int)[a-z]*\b")]
    private static partial Regex RequirementWord();

    [GeneratedRegex(@"<<set:.+?>>")]
    private static partial Regex MarkupSetRegex();

    [GeneratedRegex(@"<(if:.+?|elif:.+?|else)>\{(.+?)\}")]
    private static partial Regex MarkupIfRegex();
}
