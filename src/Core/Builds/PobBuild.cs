using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Builds;

/// <summary>A gem as GGG's .build names it: the game's own id, its shown name and "active", "support" or "meta".</summary>
public sealed record ImportGem(string Id, string Name, string Kind);

/// <summary>The game's gems by id and by name (data/game/skills.json).</summary>
public sealed class GemBook
{
    readonly Dictionary<string, ImportGem> _byLast = new(StringComparer.OrdinalIgnoreCase), _byName = new(StringComparer.OrdinalIgnoreCase);

    public GemBook(SkillsFile? file)
    {
        foreach (var g in file?.Gems ?? [])
        {
            var gem = new ImportGem(g.Id, g.Name, g.Kind);
            _byLast.TryAdd(Last(g.Id), gem);
            _byName.TryAdd(g.Name, gem);
        }
    }

    public int Count => _byLast.Count;
    public IEnumerable<ImportGem> All => _byLast.Values;

    /// <summary>The last part of a gem's id: it is the gem's own; the folder before it ("Gem/" or "Gems/") and its capitals differ between files (round 29's
    /// look at a friend's builds: the game shows "???" for a wrong folder).</summary>
    public static string Last(string id) => id[(id.LastIndexOf('/') + 1)..];

    public ImportGem? ById(string? id) => string.IsNullOrWhiteSpace(id) ? null : _byLast.GetValueOrDefault(Last(id));
    public ImportGem? ByName(string? name) => string.IsNullOrWhiteSpace(name) ? null : _byName.GetValueOrDefault(name.Trim());
}

/// <summary>A support in a skill, and a skill with its supports, as the .build gets them.</summary>
public sealed record ImportSupport(string Id, string Name, string? Note);
public sealed record ImportSkill(string Id, string Name, string? Note, List<ImportSupport> Supports);

/// <summary>A skill set: its skills, and what of it is not written, each with its reason.</summary>
public sealed record ImportSkillSet(string Title, List<ImportSkill> Skills, List<string> Left);

/// <summary>An item in its slot, as the .build gets it (GGG's inventory_id, slot_x), with the item's name for the page and its text as the note.</summary>
public sealed record ImportSlot(string Id, int X, string Where, string Name, string Text);
public sealed record ImportGearSet(string Title, List<ImportSlot> Slots);

/// <summary>A passive tree of the build: node numbers, the weapon sets' own, the versions and attributes picked, and the notes on nodes; which skill and gear
/// set go with it (PobBuild.Pair).</summary>
public sealed class ImportTree
{
    public string Title { get; init; } = "";
    public string Version { get; init; } = "";
    public bool Active { get; init; }
    /// <summary>The ascendancy's own id ("Duelist1") when the file has it; else its name and the class's, which the file gives for its active tree only.</summary>
    public string? AscId { get; init; }
    public string? Asc { get; init; }
    public string? Cls { get; init; }
    public List<int> Nodes { get; init; } = [];
    public Dictionary<string, List<int>> Sets { get; init; } = [];
    public Dictionary<string, string> Picks { get; init; } = [];
    public List<int> Str { get; init; } = [];
    public List<int> Dex { get; init; } = [];
    public List<int> Int { get; init; } = [];
    public Dictionary<string, string> Notes { get; init; } = [];
    public int SkillSet { get; set; }
    public int GearSet { get; set; }
}

/// <summary>
/// A Path of Building (PoE2) build read for the importer: its passive trees, skill sets and item sets, in the shapes GGG's .build wants. Which fields go where
/// follows Path of Building's own .build export (Modules/BuildExportPoE2.lua, MIT licence, Copyright (c) 2016 David Gowor); this is written anew in C#.
/// The account and character names a build can hold are never read.
/// </summary>
public sealed class PobBuild
{
    public string Class { get; private set; } = "";
    public string Ascendancy { get; private set; } = "";
    public int Level { get; private set; }
    public List<ImportTree> Trees { get; } = [];
    public List<ImportSkillSet> SkillSets { get; } = [];
    public List<ImportGearSet> GearSets { get; } = [];

    public static PobBuild Parse(string xml, GemBook gems)
    {
        XDocument doc;
        try
        {
            // No DTD, nothing fetched, a limit on the size: the text may come from a site.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = PobCode.MaxXml, CheckCharacters = false };
            using var reader = XmlReader.Create(new StringReader(xml.Trim().TrimStart('﻿')), settings);
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex) { throw new BuildImportException($"The build is cut short or damaged: copy it again. ({ex.Message.Split(". ")[0].TrimEnd('.')})"); }
        var root = doc.Root!;
        if (root.Name.LocalName == "PathOfBuilding") throw new BuildImportException("That is a Path of Exile 1 build: it is from Path of Building, not Path of Building (PoE2).");
        if (root.Name.LocalName != "PathOfBuilding2") throw new BuildImportException($"That is not a Path of Building (PoE2) build (it starts with <{root.Name.LocalName}>).");

        var b = new PobBuild();
        var build = root.Element("Build");
        b.Class = Text(build, "className");
        b.Ascendancy = Text(build, "ascendClassName") is "None" ? "" : Text(build, "ascendClassName");
        b.Level = Number(build, "level");
        var items = Items(root.Element("Items"));
        b.ReadTrees(root.Element("Tree"), items);
        if (b.Trees.Count == 0) throw new BuildImportException("That build has no passive tree.");
        var skillIds = b.ReadSkills(root.Element("Skills"), gems, b.Trees.Any(t => t.Sets.ContainsKey("3")) ? 3 : 2);
        var gearIds = b.ReadGear(root.Element("Items"), items);
        b.Pair(skillIds.IndexOf(Text(root.Element("Skills"), "activeSkillSet")), gearIds.IndexOf(Text(root.Element("Items"), "activeItemSet")));
        return b;
    }

    // ---- the passive trees ------------------------------------------------------------------------------------------------------------------

    void ReadTrees(XElement? tree, Dictionary<string, (string Name, List<string> Lines)> items)
    {
        if (tree is null) return;
        var active = Math.Max(1, Number(tree, "activeSpec"));
        var n = 0;
        foreach (var spec in tree.Elements("Spec"))
        {
            n++;
            var sets = new Dictionary<string, List<int>>();
            for (var k = 1; k <= 3; k++)
                if (Numbers(spec.Element("WeaponSet" + k), "nodes") is { Count: > 0 } own) sets[k.ToString(CultureInfo.InvariantCulture)] = own;
            var overrides = spec.Element("Overrides");
            var picks = new Dictionary<string, string>();
            foreach (var o in overrides?.Elements("VariantOverride") ?? [])
                if (Text(o, "nodeId") is { Length: > 0 } node && Text(o, "effectId") is { Length: > 0 } effect) picks[node] = effect;
            var attributes = overrides?.Element("AttributeOverride");
            var notes = new Dictionary<string, string>();
            foreach (var note in spec.Element("Notes")?.Elements("Note") ?? [])
                if (Text(note, "nodeId") is { Length: > 0 } node && Plain(note.Value) is { Length: > 0 } said) notes[node] = said;
            // CLAUDE-CHOICE(import-jewel-note): GGG's .build has no place for a jewel, so a jewel's name and lines are the note on its socket's node | IMPLIES: the
            // game shows them when the socket is hovered.
            foreach (var socket in spec.Element("Sockets")?.Elements("Socket") ?? [])
                if (Text(socket, "nodeId") is { Length: > 0 } node && items.TryGetValue(Text(socket, "itemId"), out var jewel))
                    notes[node] = (notes.TryGetValue(node, out var before) ? before + "\n" : "") + Note(jewel);
            var isActive = n == active;
            Trees.Add(new ImportTree
            {
                Title = Title(Text(spec, "title")), Version = Text(spec, "treeVersion").Replace('_', '.'), Active = isActive,
                AscId = Text(spec, "ascendancyInternalId") is { Length: > 0 } id and not "None" ? id : null,
                Asc = isActive && Ascendancy.Length > 0 ? Ascendancy : null, Cls = Class.Length > 0 ? Class : null,
                Nodes = Numbers(spec, "nodes"), Sets = sets, Picks = picks, Notes = notes,
                Str = Numbers(attributes, "strNodes"), Dex = Numbers(attributes, "dexNodes"), Int = Numbers(attributes, "intNodes"),
            });
        }
    }

    // ---- skills -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>The skill sets; returns their ids, in order.</summary>
    List<string> ReadSkills(XElement? skills, GemBook gems, int weaponSets)
    {
        if (skills is null) return [];
        var sets = skills.Elements("SkillSet").ToList();
        if (sets.Count == 0) sets = [skills]; // an old build has its groups straight under <Skills>
        foreach (var set in sets)
        {
            var list = new List<ImportSkill>();
            var left = new List<string>();
            foreach (var group in set.Elements("Skill"))
                if (Text(group, "enabled") != "false") ReadGroup(group, gems, weaponSets, list, left);
            SkillSets.Add(new ImportSkillSet(Title(Text(set, "title")), list, left.Distinct().ToList()));
        }
        return sets.ConvertAll(s => Text(s, "id"));
    }

    static void ReadGroup(XElement group, GemBook gems, int weaponSets, List<ImportSkill> list, List<string> left)
    {
        var granted = Text(group, "source").Length > 0;
        var active = new List<(ImportGem Gem, string? Note)>();
        var supports = new List<ImportSupport>();
        foreach (var g in group.Elements("Gem"))
        {
            if (Text(g, "enabled") == "false") continue;
            var name = Plain(Text(g, "nameSpec"));
            if (granted && Text(g, "gemId").Length == 0)
            {
                if (name.Length > 0) left.Add($"{name} (an item or a passive grants it)");
                continue;
            }
            if ((gems.ById(Text(g, "gemId")) ?? gems.ByName(name)) is not { } gem)
            {
                // CLAUDE-CHOICE(import-unknown-gem): a gem this version of the game does not have is not written, and is named | IMPLIES: the game shows
                // "???" for an id it does not know (seen in his own test build, T125).
                left.Add($"{(name.Length > 0 ? name : GemBook.Last(Text(g, "gemId")))} (not a gem of this version of the game)");
                continue;
            }
            var note = GemNote(g, gem.Kind);
            if (gem.Kind == "support") supports.Add(new ImportSupport(gem.Id, gem.Name, note));
            else active.Add((gem, note));
        }
        // CLAUDE-CHOICE(import-meta-gems): GGG's page says "Meta gems are currently not supported" in a .build, so a meta gem (Cast on Critical, Spell
        // Totem) is not written and is named; the skills socketed in it are, with "Socketed in Cast on Critical" as their note | IMPLIES: the meta gem
        // itself is added by hand in the game.
        var metas = active.Where(a => a.Gem.Kind == "meta").Select(a => a.Gem.Name).ToList();
        foreach (var meta in metas) left.Add($"{meta} (the game's build files cannot hold meta gems)");
        var inside = metas.Count > 0 ? "Socketed in " + string.Join(", ", metas) : null;
        // the weapon sets the skill is used with, when it is not all of them
        var uses = Enumerable.Range(1, weaponSets).Where(k => Text(group, "set" + k) == "true").ToList();
        var onSets = uses.Count > 0 && uses.Count < weaponSets ? "Weapon set " + string.Join(" and ", uses) : null;
        var own = active.Where(a => a.Gem.Kind != "meta").ToList();
        if (own.Count == 0)
        {
            if (supports.Count > 0 && metas.Count == 0) left.Add($"{string.Join(", ", supports.Select(s => s.Name))} (no skill in the same group)");
            return;
        }
        // CLAUDE-CHOICE(import-every-skill): every skill of a group is written, the group's supports on its main skill (Path of Building's export writes the
        // main one only) | IMPLIES: a second skill kept in the same group comes without supports.
        var main = active.ElementAtOrDefault(Math.Max(1, Number(group, "mainActiveSkill")) - 1).Gem;
        var first = Math.Max(0, own.FindIndex(a => ReferenceEquals(a.Gem, main)));
        list.Add(Skill(own[first], supports));
        for (var i = 0; i < own.Count; i++) if (i != first) list.Add(Skill(own[i], []));

        ImportSkill Skill((ImportGem Gem, string? Note) a, List<ImportSupport> with) => new(a.Gem.Id, a.Gem.Name, Join(a.Note, inside, onSets), with);
    }

    /// <summary>"Level 19, 20% Quality" and the gem's own note (a support of level 1 without quality: the note only), as Path of Building's export.</summary>
    static string? GemNote(XElement g, string kind)
    {
        int level = Math.Max(1, Number(g, "level")), quality = Number(g, "quality");
        var said = quality > 0 ? $"Level {level}, {quality}% Quality" : kind == "support" && level == 1 ? null : $"Level {level}";
        return Join(said, Plain(Text(g, "note")));
    }

    // ---- gear -------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Path of Building's slots as GGG's inventory ids, in the order they are written (its export's table; the game's own Inventories table has Weapon1 to
    /// Weapon3 and Offhand1 to Offhand3, and no "Charm1": the charms sit beside the flasks).</summary>
    static readonly (string Pob, string Id, int X, string Where)[] SlotIds =
    [
        ("Weapon 1", "Weapon1", 0, "Weapon set 1"), ("Weapon 2", "Offhand1", 0, "Weapon set 1, off hand"),
        ("Weapon 1 Swap", "Weapon2", 0, "Weapon set 2"), ("Weapon 2 Swap", "Offhand2", 0, "Weapon set 2, off hand"),
        ("Weapon 1 Set 3", "Weapon3", 0, "Weapon set 3"), ("Weapon 2 Set 3", "Offhand3", 0, "Weapon set 3, off hand"),
        ("Helmet", "Helm1", 0, "Helmet"), ("Body Armour", "BodyArmour1", 0, "Body armour"), ("Gloves", "Gloves1", 0, "Gloves"), ("Boots", "Boots1", 0, "Boots"),
        ("Amulet", "Amulet1", 0, "Amulet"), ("Ring 1", "Ring1", 0, "Ring 1"), ("Ring 2", "Ring2", 0, "Ring 2"), ("Ring 3", "Ring3", 0, "Ring 3"), ("Belt", "Belt1", 0, "Belt"),
        ("Flask 1", "Flask1", 0, "Flask 1"), ("Flask 2", "Flask1", 1, "Flask 2"),
        ("Charm 1", "Flask1", 2, "Charm 1"), ("Charm 2", "Flask1", 3, "Charm 2"), ("Charm 3", "Flask1", 4, "Charm 3"), ("Trinket", "Trinket1", 0, "Trinket"),
    ];

    /// <summary>The item sets; returns their ids, in order.</summary>
    List<string> ReadGear(XElement? items, Dictionary<string, (string Name, List<string> Lines)> known)
    {
        if (items is null) return [];
        var sets = items.Elements("ItemSet").ToList();
        if (sets.Count == 0) sets = [items]; // an old build has its slots straight under <Items>
        foreach (var set in sets)
        {
            var slots = new List<ImportSlot>();
            foreach (var (pob, id, x, where) in SlotIds)
            {
                if (set.Elements("Slot").FirstOrDefault(s => Text(s, "name").Equals(pob, StringComparison.OrdinalIgnoreCase)) is not { } slot) continue;
                if (!known.TryGetValue(Text(slot, "itemId"), out var item)) continue;
                slots.Add(new ImportSlot(id, x, where, item.Name, Join(Plain(Text(slot, "note")), Note(item)) ?? ""));
            }
            GearSets.Add(new ImportGearSet(Title(Text(set, "title")), slots));
        }
        return sets.ConvertAll(s => Text(s, "id"));
    }

    /// <summary>An item's note: its name in bold (GGG's &lt;b&gt;{...}), then its lines.</summary>
    static string Note((string Name, List<string> Lines) item) => $"<b>{{{item.Name}}}" + (item.Lines.Count > 0 ? "\n" + string.Join("\n", item.Lines) : "");

    static Dictionary<string, (string Name, List<string> Lines)> Items(XElement? items)
    {
        var all = new Dictionary<string, (string, List<string>)>();
        foreach (var item in items?.Elements("Item") ?? [])
            if (Text(item, "id") is { Length: > 0 } id && ReadItem(string.Concat(item.Nodes().OfType<XText>().Select(t => t.Value))) is { } read) all[id] = read;
        return all;
    }

    /// <summary>A figure or a header of the item, not one of its modifiers ("Critical Hit Chance: 7.61%"; a skill it grants, "Grants Skill: ...", is a modifier).</summary>
    static readonly Regex Figure = new(@"^(Armour|Evasion( Rating)?|Energy Shield|Runic Ward|Ward|Spirit|Block( chance)?|(Physical|Elemental|Fire|Cold|Lightning|Chaos) Damage|Critical Hit Chance|Attacks per Second|Reload Time|Weapon Range|LevelReq|Item Level|Quality|Sockets|Rune|Charm Slots|Limited to|Radius|Unique ID|Requires|Implicits|Prefix|Suffix|Crafted|Variant|Selected Variant|Source|League|Has Alt Variant|Catalyst|CatalystQuality)\s*:", RegexOptions.CultureInvariant);

    /// <summary>An item's text as Path of Building keeps it: "Rarity: RARE", its name, its base, header lines, "Implicits: N", then its modifiers.</summary>
    static (string Name, List<string> Lines)? ReadItem(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var at = lines.FindIndex(l => l.StartsWith("Rarity:", StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 1 >= lines.Count) return null;
        var named = lines[at][7..].Trim().ToUpperInvariant() is "RARE" or "UNIQUE" or "RELIC";
        var name = lines[at + 1];
        var body = at + 2;
        var said = new List<string>();
        if (named && body < lines.Count && !lines[body].Contains(':')) said.Add(Plain(lines[body++]));
        string Header(string key) => lines.Skip(body).FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)) is { } l ? l[(key.Length + 1)..].Trim() : "";
        if (Header("Quality").TrimEnd('%') is { Length: > 0 } quality && quality != "0") said.Add($"Quality {quality}%");
        var runes = lines.Skip(body).Where(l => l.StartsWith("Rune:", StringComparison.OrdinalIgnoreCase)).Select(l => l[5..].Trim()).Where(r => r.Length > 0 && r != "None")
            .GroupBy(r => r).Select(g => (g.Count() > 1 ? g.Count() + "x " : "") + g.Key).ToList();
        if (runes.Count > 0) said.Add("Runes: " + string.Join(", ", runes));
        var variant = Header("Selected Variant");
        var mods = lines.FindIndex(body, l => l.StartsWith("Implicits:", StringComparison.OrdinalIgnoreCase));
        foreach (var raw in lines.Skip(mods < 0 ? body : mods + 1))
        {
            var line = raw;
            var tags = new List<string>();
            while (Regex.Match(line, @"^\{([^}]*)\}") is { Success: true } tag) { tags.Add(tag.Groups[1].Value); line = line[tag.Length..]; }
            if (line.Length == 0 || Figure.IsMatch(line)) continue;
            string? Tag(string key) => tags.FirstOrDefault(t => t.StartsWith(key + ":", StringComparison.Ordinal)) is { } t ? t[(key.Length + 1)..] : null;
            if (variant.Length > 0 && Tag("variant") is { } only && !only.Split(',').Contains(variant)) continue;
            if (tags.Contains("rune") && runes.Count > 0) continue; // the rune's own name says it
            if (double.TryParse(Tag("range"), NumberStyles.Float, CultureInfo.InvariantCulture, out var part)) line = AtRange(line, part);
            said.Add(Plain(line));
        }
        return (Plain(name), said);
    }

    /// <summary>"(10-20)% increased ..." with the item's roll in its place: the number that far along the range.</summary>
    static string AtRange(string line, double part) => Regex.Replace(line, @"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)", m =>
    {
        var low = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var high = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var places = Math.Max(Places(m.Groups[1].Value), Places(m.Groups[2].Value));
        var scale = Math.Pow(10, places);
        return (Math.Floor((low + part * (high - low)) * scale + 0.5) / scale).ToString("F" + places, CultureInfo.InvariantCulture);
        static int Places(string n) => n.IndexOf('.') is >= 0 and var dot ? n.Length - dot - 1 : 0;
    });

    // ---- which sets go together -----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Path of Building's loadouts: a tree, a skill set and an item set of the same name (or with the same mark in braces at the end, "Act 3 {3}") belong
    /// together. CLAUDE-CHOICE(import-loadouts): a set with no namesake is the one picked in the build (its active skill set, its active item set) |
    /// IMPLIES: the page shows which set each tree gets, and another can be picked there.
    /// </summary>
    void Pair(int activeSkills, int activeGear)
    {
        foreach (var tree in Trees)
        {
            tree.SkillSet = Match(tree.Title, SkillSets.ConvertAll(s => s.Title), activeSkills);
            tree.GearSet = Match(tree.Title, GearSets.ConvertAll(s => s.Title), activeGear);
        }

        static int Match(string title, List<string> titles, int active)
        {
            if (titles.Count == 0) return -1;
            if (title != NoTitle && titles.FindIndex(t => t.Equals(title, StringComparison.OrdinalIgnoreCase)) is >= 0 and var same) return same;
            if (Marks(title) is { Count: > 0 } marks && titles.FindIndex(t => Marks(t).Overlaps(marks)) is >= 0 and var marked) return marked;
            return Math.Clamp(active, 0, titles.Count - 1);
        }

        static HashSet<string> Marks(string title) =>
            Regex.Match(title, @"\{([^}]*)\}\s*$") is { Success: true } m ? [.. m.Groups[1].Value.Split(',').Select(x => x.Trim())] : [];
    }

    // ---- small readers ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Path of Building's name for a set nobody named.</summary>
    const string NoTitle = "Default";

    static string Text(XElement? e, string name) => (string?)e?.Attribute(name) is { } v && v != "nil" ? v.Trim() : "";

    static int Number(XElement? e, string name) => double.TryParse(Text(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? (int)Math.Clamp(n, -1e9, 1e9) : 0;

    static List<int> Numbers(XElement? e, string name) =>
        Text(e, name).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();

    static string? Join(params string?[] parts) => string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p))) is { Length: > 0 } all ? all : null;

    static string NoColours(string text) => Regex.Replace(text.Replace("\r", ""), @"\^(x[0-9A-Fa-f]{6}|\d)", "").Trim();

    /// <summary>A set's name: Path of Building's colour codes (^7, ^xFF8800) gone; its loadout mark in braces kept.</summary>
    static string Title(string text) => NoColours(text) is { Length: > 0 } t ? t : NoTitle;

    /// <summary>Words from a build as plain text: no colour codes, and no character GGG's markup would read (&lt; &gt; { }).</summary>
    static string Plain(string text) => Regex.Replace(NoColours(text), "[<>{}]", "");
}
