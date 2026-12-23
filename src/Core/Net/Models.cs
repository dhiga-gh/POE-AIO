using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.Net;

public sealed record Price(double Amount, string Currency, string Type);

/// <summary>One tier of a mod as the trade site names it: "S4" = suffix tier 4, "P1" = prefix tier 1, with that tier's roll range.</summary>
public sealed record ModTier(string Name, string Tier, int Number, bool IsPrefix, int? Level, double? Min, double? Max);

/// <summary>
/// One socket and what sits in it, for the price check's full item display (Dillon 12-06 06:52: "the socketed item is listed there"; 06:55: "make sure
/// you say like how many sockets"). Socket: 0, 1, 2 ... Type: the site's socket type ("rune" ...), "" when not given. Name: the rune or soul core in it
/// ("Iron Rune"), "" when empty or not named (a copied item never names it - the game's copy text lists only the lines). Lines: what it gives, when
/// known (a listing's socketed item's own lines); a copied item's rune lines are the item's mods of kind "rune" (their total, not per socket).
/// </summary>
public sealed record SocketedItem(int Socket, string Type, string Name, List<string> Lines);

/// <summary>One stat line on an item, with the tiers that make it up (a hybrid line has two).</summary>
public sealed partial class ItemMod
{
    public string Kind { get; init; } = "";
    public string Text { get; init; } = "";
    public string? StatId { get; init; }
    public List<ModTier> Tiers { get; init; } = [];

    /// <summary>A line he added by hand on the price check page (Dillon 12-06 03:26: "what if it also had 30% fire res, and I can set that sort of
    /// thing"), not one the item has.</summary>
    public bool ByYou { get; init; }

    /// <summary>The line's own marks, for the page's per-line icons (Dillon 12-06 06:53: "we need to know if an item is corrupted, crafted, or fractured.
    /// ... I'd kind of prefer icons.").</summary>
    public bool IsFractured => Kind == "fractured";
    public bool IsCrafted => Kind == "crafted";
    public bool IsDesecrated => Kind == "desecrated";

    /// <summary>
    /// A cultivated line: a Vaal unique modifier a Vaal Cultivation Orb put on a unique (Dillon 12-21 08:35 UTC: "I want to be able to support uniques with
    /// cultivated modifiers. An example are these gloves."). The copy heads it "{ Vaal Unique Modifier — ... }" (CopiedMod.Cultivated); the trade site marks
    /// it "flags": {"mutated": true} and its filter "Cultivated Vaal Unique" is misc_filters' "mutated" (VERIFIED 12-21 in a raw fetch answer and
    /// data/cache/trade-filters.json). It is an explicit line (its trade id is the "explicit." one) and fills no slot.
    /// </summary>
    public bool Cultivated { get; init; }

    /// <summary>The best (lowest-numbered) tier on this line, if the site named one.</summary>
    public int? BestTier => Tiers.Where(t => t.Number > 0).Select(t => (int?)t.Number).Min();

    /// <summary>The lowest roll this line's tiers can have (each tier's minimum, summed): "this tier or better".</summary>
    public double? TierFloor => Tiers.Count == 0 || Tiers.Any(t => t.Min is null) ? null : Tiers.Sum(t => t.Min!.Value);

    /// <summary>"stat_3372524247" - the same across explicit, fractured, desecrated ...</summary>
    public string StatKey => StatId is null ? "" : StatId[(StatId.IndexOf('.') + 1)..];

    /// <summary>The numbers in the line ("Adds 2 to 19 Lightning Damage" -> 2, 19).</summary>
    public List<double> Values => Numbers().Matches(Text).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();

    /// <summary>The line's value as the trade site filters it: the number, or the average of two ("Adds # to #").</summary>
    public double? Value => Values is { Count: > 0 } v ? v.Average() : null;

    [GeneratedRegex(@"-?\d+(\.\d+)?")] private static partial Regex Numbers();

    [GeneratedRegex(@"\[([^\]|]+)\|([^\]]+)\]")] private static partial Regex PipeMarkup();
    [GeneratedRegex(@"\[([^\]]+)\]")] private static partial Regex PlainMarkup();

    /// <summary>"+6% to [Resistances|Fire Resistance]" -> "+6% to Fire Resistance".</summary>
    public static string StripMarkup(string s) => PlainMarkup().Replace(PipeMarkup().Replace(s, "$2"), "$1");
}

public sealed partial class TradeItem
{
    public string Name { get; init; } = "";
    public string TypeLine { get; init; } = "";
    public string BaseType { get; init; } = "";
    /// <summary>The class a copy names, mapped to the game's class id where it can be (Engine.ClassFromCopy: "Spears" -> "Spear"), else the copy's own
    /// text; "" for a listing. Engine.ClassOf reads it only when no list knows the base (release day: a base nobody has yet).</summary>
    public string ItemClass { get; init; } = "";
    public string Rarity { get; init; } = "";
    public int FrameType { get; init; }
    public int ItemLevel { get; init; }
    public int W { get; init; } = 1;
    public int H { get; init; } = 1;
    public string Icon { get; init; } = "";
    public int StackSize { get; init; } = 1;
    public bool Identified { get; init; } = true;
    public bool Corrupted { get; init; }
    public string? Note { get; init; }
    /// <summary>A copied tablet's uses left ("10 uses remaining"); null for anything else, and for a listing, whose own lines say it (TabletStats.UsesOf).</summary>
    public int? UsesLeft { get; init; }
    public List<ItemMod> Mods { get; init; } = [];
    public List<string> Properties { get; init; } = [];

    /// <summary>How many sockets the item has (Dillon 12-05: "the number of sockets are really important").</summary>
    public int Sockets { get; init; }
    /// <summary>How many of them hold a socket-bound augment, which cannot be taken out or replaced (GameModCatalogue.BoundSockets); 0 until the game's
    /// modifiers are read.</summary>
    public int BoundSockets => GameFiles.GameMods.Current?.BoundSockets(this) ?? 0;
    /// <summary>The sockets a rune can go in: all but the socket-bound ones. Dillon 12-16 15:26 UTC: "One of the things that is socket bound and takes up that
    /// socket. ... I can put one in, but I can't put the second one in." The trade site counts the same apart: "Augmentable Sockets" (rune_sockets), and
    /// "Total Augment Sockets", which "Includes sockets with Socket-Bound Augments" (its filter list, data/cache/trade-filters.json).</summary>
    public int OpenSockets => Math.Max(0, Sockets - BoundSockets);
    /// <summary>The socket count was set on the price check page (its − and +, or "+ Add socket"), not read from the item. Dillon 12-23 05:09 UTC, a
    /// unique helmet raised from 1 socket to 2: "I added a socket and it did nothing. The thing it took me to only had one socket." The search then asks
    /// for at least that many (ItemPricer.SocketsAsked).</summary>
    public bool SocketsSet { get; init; }
    public int Quality { get; init; }
    public double AttacksPerSecond { get; init; }

    /// <summary>The trade site's own sums of what the item says (its "extended" block): damage per second for weapons,
    /// armour, evasion and energy shield for armour. Null when the item has none.</summary>
    public double? Dps { get; init; }
    public double? Pdps { get; init; }
    public double? Edps { get; init; }
    public double? Armour { get; init; }
    public double? Evasion { get; init; }
    public double? EnergyShield { get; init; }

    /// <summary>True when the figures above are the trade site's own ("extended": a listing's or a stash item's), which it counts at maximum quality; false
    /// for a copied item's, which are as the game shows them at the item's own quality (RuneAdjust.AsSite brings those to the site's).</summary>
    public bool SiteFigures { get; init; }

    // The full item display (Dillon 12-06 06:52: "I'd rather just have the full item display. ... it should display like all the stats, all the
    // information, because you want to compare it all."): the fields below are carried for the page; nothing prices by them.

    /// <summary>Each defence raised by quality or mods ("augmented": the site's property value marked so, the copy's "(augmented)"; Dillon 12-06 06:52
    /// "evasion rating and quality are all in there").</summary>
    public bool ArmourAugmented { get; init; }
    public bool EvasionAugmented { get; init; }
    public bool EnergyShieldAugmented { get; init; }

    /// <summary>The defences as the game shows them (a listing's properties; a copy's own numbers), for the page. Armour / Evasion / EnergyShield above
    /// stay the site's "extended" sums, which it scales to 20% quality (VERIFIED 12-06 in the lead's raw answers: Woe Corona's "[Armour]" 576, its
    /// extended ar 691) - pricing reads those. Null when the item has none.</summary>
    public double? ArmourShown { get; init; }
    public double? EvasionShown { get; init; }
    public double? EnergyShieldShown { get; init; }

    /// <summary>The site's item-level "desecrated" flag (6 of the lead's 33 sample listings, each with desecrated lines); a copied item's is its
    /// desecrated lines (CopiedItemReader). HasDesecratedLine below is the lines alone.</summary>
    public bool Desecrated { get; init; }

    /// <summary>Item flags (Dillon 12-06 06:53: "we need to know if an item is corrupted, crafted, or fractured"): fractured when the site marks the item
    /// so or any line is fractured; mirrored when the site marks it duplicated / mirrored.</summary>
    public bool Fractured { get; init; }
    public bool Mirrored { get; init; }
    public bool Unidentified => !Identified;
    /// <summary>Any line crafted, fractured or desecrated - the item's icons.</summary>
    public bool HasCraftedLine => Mods.Any(m => m.IsCrafted);
    public bool HasFracturedLine => Mods.Any(m => m.IsFractured);
    public bool HasDesecratedLine => Mods.Any(m => m.IsDesecrated);

    /// <summary>What the item requires to wear (the mock-up's "Requires Level 75, 128 Int"); 0 = none.</summary>
    public int RequiredLevel { get; init; }
    public int RequiredStr { get; init; }
    public int RequiredDex { get; init; }
    public int RequiredInt { get; init; }

    /// <summary>One entry per socket (Count = Sockets when the site lists them), with the rune or soul core in it.</summary>
    public List<SocketedItem> Socketed { get; init; } = [];
    /// <summary>The skills the item grants, as written after "Grants Skill: " ("Level 19 Spellslinger").</summary>
    public List<string> GrantedSkills { get; init; } = [];
    /// <summary>The base's art in the game files (RePoE base_items' visual_identity.dds_file, "Art/2DItems/Armours/Helmets/Basetypes/HelmetInt08.dds");
    /// "" when the base is not in the cached copy.</summary>
    public string BaseArt { get; init; } = "";

    /// <summary>The lines by kind, for the page: enchants (an anointment and other enchants), the anointment alone ("Allocates ..." - Dillon 12-06 06:52
    /// "Like anointments"), implicits, and the lines the sockets give (kind "rune").</summary>
    public IEnumerable<ItemMod> EnchantLines => Mods.Where(m => m.Kind == "enchant");
    public IEnumerable<ItemMod> Anointments => EnchantLines.Where(m => m.Text.StartsWith("Allocates ", StringComparison.Ordinal));
    public IEnumerable<ItemMod> ImplicitLines => Mods.Where(m => m.Kind == "implicit");
    public IEnumerable<ItemMod> RuneLines => Mods.Where(m => m.Kind == "rune");

    public bool IsWeapon => (Dps ?? 0) > 0 || (Pdps ?? 0) > 0 || (Edps ?? 0) > 0;
    public bool HasDefences => (Armour ?? 0) > 0 || (Evasion ?? 0) > 0 || (EnergyShield ?? 0) > 0;

    public string DisplayName => string.IsNullOrEmpty(Name) ? TypeLine : $"{Name}, {TypeLine}";

    static readonly (string Key, string Kind)[] ModKeys =
    [
        ("implicitMods", "implicit"), ("explicitMods", "explicit"), ("fracturedMods", "fractured"), ("desecratedMods", "desecrated"),
        ("runeMods", "rune"), ("enchantMods", "enchant"), ("craftedMods", "crafted"), ("sanctifiedMods", "sanctified"), ("utilityMods", "utility"),
    ];

    public static TradeItem Parse(JsonElement e)
    {
        var mods = new List<ItemMod>();
        var mutated = J.True(e, "mutated");
        e.TryGetProperty("extended", out var extended);
        foreach (var (key, kind) in ModKeys)
            if (e.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var group = new List<ItemMod>();
                foreach (var m in arr.EnumerateArray())
                    if (ParseMod(m, kind) is { } mod) group.Add(mod);
                mods.AddRange(mutated || group.Any(x => x.Cultivated) ? Repaired(arr, kind, group, extended) : group);
            }

        var frame = J.Int(e, "frameType");
        var rarity = J.Str(e, "rarity");
        if (rarity.Length == 0)
            rarity = frame switch { 0 => "Normal", 1 => "Magic", 2 => "Rare", 3 => "Unique", 4 => "Gem", 5 => "Currency", _ => "" };

        var props = new List<string>();
        int quality = 0;
        double aps = 0;
        if (e.TryGetProperty("properties", out var ps) && ps.ValueKind == JsonValueKind.Array)
            foreach (var p in ps.EnumerateArray())
            {
                var name = ItemMod.StripMarkup(J.Str(p, "name"));
                var values = p.TryGetProperty("values", out var vs) && vs.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", vs.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0).Select(v => v[0].ToString()))
                    : "";
                if (name.Length > 0) props.Add(values.Length > 0 ? $"{name}: {values}" : name);
                var first = values.Split(',')[0].Trim().TrimStart('+').TrimEnd('%');
                if (name == "Quality" && int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q)) quality = q;
                if (name == "Attacks per Second" && double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) aps = a;
            }

        var sockets = e.TryGetProperty("sockets", out var so) && so.ValueKind == JsonValueKind.Array ? so.GetArrayLength() : 0;
        e.TryGetProperty("extended", out var ext);
        var stack = J.Int(e, "stackSize");
        var (reqLevel, reqStr, reqDex, reqInt) = Requirements(e);
        var baseType = J.Str(e, "baseType");
        var typeLine = J.Str(e, "typeLine");
        var armour = Shown(e, "Armour");
        var evasion = Shown(e, "Evasion Rating");
        var energyShield = Shown(e, "Energy Shield");
        return new TradeItem
        {
            Name = J.Str(e, "name"),
            TypeLine = typeLine,
            BaseType = baseType,
            Rarity = rarity,
            FrameType = frame,
            ItemLevel = J.Int(e, "ilvl"),
            W = Math.Max(1, J.Int(e, "w")),
            H = Math.Max(1, J.Int(e, "h")),
            Icon = J.Str(e, "icon"),
            StackSize = stack > 0 ? stack : 1,
            Identified = !e.TryGetProperty("identified", out var id) || id.ValueKind != JsonValueKind.False,
            Corrupted = e.TryGetProperty("corrupted", out var c) && c.ValueKind == JsonValueKind.True,
            Note = e.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
            Mods = mods,
            Properties = props,
            Sockets = sockets,
            Quality = quality,
            AttacksPerSecond = aps,
            Dps = J.Num(ext, "dps"),
            Pdps = J.Num(ext, "pdps"),
            Edps = J.Num(ext, "edps"),
            Armour = J.Num(ext, "ar"),
            Evasion = J.Num(ext, "ev"),
            EnergyShield = J.Num(ext, "es"),
            SiteFigures = ext.ValueKind == JsonValueKind.Object,
            ArmourAugmented = armour.Augmented,
            EvasionAugmented = evasion.Augmented,
            EnergyShieldAugmented = energyShield.Augmented,
            ArmourShown = armour.Value,
            EvasionShown = evasion.Value,
            EnergyShieldShown = energyShield.Value,
            Desecrated = J.True(e, "desecrated"),
            // CLAUDE-CHOICE(listing-flags): HYPOTHESIS until a raw fetch answer is seen (POE2PT_RAW_DUMP) - the item's "fractured" flag (or any
            // fractured line), and "duplicated" (the PoE1 API's word for mirrored) or "mirrored" for a mirrored item.
            Fractured = J.True(e, "fractured") || mods.Any(m => m.IsFractured),
            Mirrored = J.True(e, "duplicated") || J.True(e, "mirrored"),
            RequiredLevel = reqLevel,
            RequiredStr = reqStr,
            RequiredDex = reqDex,
            RequiredInt = reqInt,
            Socketed = SocketsOf(e, EquipmentBases.ClassFor(baseType) ?? EquipmentBases.ClassFor(typeLine)),
            GrantedSkills = GrantedSkillsOf(e),
            BaseArt = EquipmentBases.ArtFor(baseType) ?? EquipmentBases.ArtFor(typeLine) ?? "",
        };
    }

    /// <summary>
    /// The named property's first value as shown, and whether it is marked augmented: the site writes each value as [text, type], type 1 = augmented
    /// (shown blue) - VERIFIED 12-06 in the lead's raw answers ("[EnergyShield|Energy Shield]": [["269", 1]] on a 20% quality Ancestral Tiara; the
    /// names "[Armour]", "[Evasion|Evasion Rating]", "[EnergyShield|Energy Shield]", read here after their markup). A property that is not a JSON
    /// object is skipped. (null, false) when the item has no such property.
    /// </summary>
    static (double? Value, bool Augmented) Shown(JsonElement e, string property)
    {
        if (!e.TryGetProperty("properties", out var ps) || ps.ValueKind != JsonValueKind.Array) return (null, false);
        foreach (var p in ps.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object || ItemMod.StripMarkup(J.Str(p, "name")) != property) continue;
            if (!p.TryGetProperty("values", out var vs) || vs.ValueKind != JsonValueKind.Array) continue;
            foreach (var v in vs.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() == 0) continue;
                double? value = double.TryParse(v[0].ToString().Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
                var augmented = v.GetArrayLength() > 1 && v[1].ValueKind == JsonValueKind.Number && v[1].TryGetInt32(out var t) && t == 1;
                return (value, augmented);
            }
        }
        return (null, false);
    }

    /// <summary>
    /// The item's "requirements": [{"name": "Level", "values": [["75", 0]]}, {"name": "[Intelligence|Int]", "values": [["128", 0]]} ...].
    /// CLAUDE-CHOICE(listing-requirements): HYPOTHESIS - the PoE1 trade API's shape; a name is read after its markup, "Str"/"Strength",
    /// "Dex"/"Dexterity", "Int"/"Intelligence" alike | IMPLIES: an unknown shape gives all four 0.
    /// </summary>
    static (int Level, int Str, int Dex, int Int) Requirements(JsonElement e)
    {
        int level = 0, str = 0, dex = 0, intel = 0;
        if (!e.TryGetProperty("requirements", out var rs) || rs.ValueKind != JsonValueKind.Array) return (0, 0, 0, 0);
        foreach (var r in rs.EnumerateArray())
        {
            // An entry that is not an object is skipped: Listing.Parse is not wrapped, so one odd entry would fail the whole fetch.
            if (r.ValueKind != JsonValueKind.Object) continue;
            var name = ItemMod.StripMarkup(J.Str(r, "name")).Trim();
            if (!r.TryGetProperty("values", out var vs) || vs.ValueKind != JsonValueKind.Array || vs.GetArrayLength() == 0) continue;
            var v = vs[0];
            var text = v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? v[0].ToString() : v.ToString();
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) continue;
            switch (name)
            {
                case "Level": level = n; break;
                case "Str" or "Strength": str = n; break;
                case "Dex" or "Dexterity": dex = n; break;
                case "Int" or "Intelligence": intel = n; break;
            }
        }
        return (level, str, dex, intel);
    }

    /// <summary>
    /// One entry per socket in "sockets" (its "type"), with the rune or soul core from "socketedItems" whose "socket" is that index: its typeLine, and
    /// the lines it gives THIS item (SocketLines). VERIFIED 12-06 in the lead's raw answers: "sockets": [{"group": 0, "type": "rune"}], "socketedItems":
    /// [{"socket": 0, "typeLine": "Greater Iron Rune", "explicitMods": [...], "bondedMods": [...]}]. A socketed item with no matching socket gets an
    /// entry of its own after the sockets.
    /// </summary>
    static List<SocketedItem> SocketsOf(JsonElement e, string? itemClass)
    {
        var list = new List<SocketedItem>();
        if (e.TryGetProperty("sockets", out var so) && so.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var s in so.EnumerateArray())
                list.Add(new SocketedItem(i++, s.ValueKind == JsonValueKind.Object ? J.Str(s, "type") : "", "", []));
        }
        if (!e.TryGetProperty("socketedItems", out var si) || si.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in si.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var name = J.Str(item, "typeLine") is { Length: > 0 } t ? t : J.Str(item, "baseType");
            var lines = SocketLines(item, itemClass);
            var at = item.TryGetProperty("socket", out var sk) && sk.ValueKind == JsonValueKind.Number && sk.TryGetInt32(out var n) ? n : -1;
            if (at >= 0 && at < list.Count && list[at].Name.Length == 0) list[at] = list[at] with { Name = name, Lines = lines };
            else list.Add(new SocketedItem(at >= 0 ? at : list.Count, "", name, lines));
        }
        return list;
    }

    /// <summary>The prefixes a rune's lines carry, one per kind of item it can sit in (the only three in the lead's raw answers, 12-06).</summary>
    static readonly HashSet<string> RuneKinds = ["Martial Weapon", "Wand or Staff", "Armour"];
    static readonly HashSet<string> ArmourClassNames = new(StringComparer.OrdinalIgnoreCase) { "Body Armour", "Helmet", "Gloves", "Boots", "Shield", "Buckler", "Focus", "TowerShield", "Targe", "CrestShield" };   // CLAUDE-CHOICE(shield-classes-1.0)
    static readonly HashSet<string> CasterWeaponClasses = new(StringComparer.OrdinalIgnoreCase) { "Wand", "Staff" };
    static readonly HashSet<string> MartialWeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "One Hand Mace", "Two Hand Mace", "One Hand Sword", "Two Hand Sword", "One Hand Axe", "Two Hand Axe", "Dagger", "Claw", "Bow", "Crossbow",
        "Warstaff", "Spear", "Flail", "Talisman",
    };

    [GeneratedRegex(@"^(?<kind>[A-Z][A-Za-z ]*):(?:\s+(?<rest>.*))?$")] private static partial Regex KindPrefix();

    /// <summary>
    /// The lines a socketed rune or soul core gives the item it sits in. Its explicitMods list its effect for every kind of item ("Martial Weapon: 18%
    /// increased Physical Damage", "Wand or Staff: 30% increased Spell Damage", "Armour: 18% increased Armour, Evasion and Energy Shield"); only the
    /// lines of this item's kind are kept, without the prefix. Its bondedMods (plain strings: "Bonded:", then "Kind: line", or a "Kind:" line with
    /// the lines under it) the same, each kept line starting "Bonded: ". A line with no kind prefix is kept (it names no kind, so it applies).
    /// CLAUDE-CHOICE(rune-lines-by-kind): the item's kind from its RePoE class - armour pieces (Body Armour, Helmet, Gloves, Boots, Shield, Buckler,
    /// Focus) are "Armour", Wand and Staff "Wand or Staff", the other weapons (Warstaff, Talisman included) "Martial Weapon". When the kind cannot be
    /// told - a class not in those lists (Sceptre, Quiver ...), an unknown base, or any line with a prefix other than those three (and "Bonded") - the
    /// list is left empty, and TradeItem.RuneLines (the item's runeMods, what applies) carries the effect | IMPLIES: a Focus's or Talisman's
    /// socket lines are a guess; a rune with a fourth kind shows its name only.
    /// CLAUDE-CHOICE(bonded-lines): bonded lines are kept, marked "Bonded: " (they apply only with the bond, the site's "ShamanOnlyMods" markup).
    /// </summary>
    static List<string> SocketLines(JsonElement socketed, string? itemClass)
    {
        string? wanted = itemClass is null ? null
            : ArmourClassNames.Contains(itemClass) ? "Armour"
            : CasterWeaponClasses.Contains(itemClass) ? "Wand or Staff"
            : MartialWeaponClasses.Contains(itemClass) ? "Martial Weapon"
            : null;
        if (wanted is null) return [];
        var lines = new List<string>();
        foreach (var (key, kind) in ModKeys)
            if (socketed.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var m in arr.EnumerateArray())
                {
                    if (ParseMod(m, kind) is not { Text.Length: > 0 } mod) continue;
                    var p = KindPrefix().Match(mod.Text.Trim());
                    if (!p.Success) { lines.Add(mod.Text.Trim()); continue; }
                    var k = p.Groups["kind"].Value.Trim();
                    if (!RuneKinds.Contains(k)) return [];
                    if (k == wanted && p.Groups["rest"].Value.Trim() is { Length: > 0 } rest) lines.Add(rest);
                }
        if (socketed.TryGetProperty("bondedMods", out var bonded) && bonded.ValueKind == JsonValueKind.Array)
        {
            string? group = null; // the kind of a "Kind:" line with the lines under it
            foreach (var b in bonded.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.String) continue;
                var text = ItemMod.StripMarkup(b.GetString() ?? "").Trim();
                if (text.Length == 0) continue;
                var p = KindPrefix().Match(text);
                if (!p.Success)
                {
                    if (group is null || group == wanted) lines.Add("Bonded: " + text);
                    continue;
                }
                var k = p.Groups["kind"].Value.Trim();
                var rest = p.Groups["rest"].Value.Trim();
                if (k == "Bonded") { group = null; continue; }
                if (!RuneKinds.Contains(k)) return [];
                if (rest.Length == 0) { group = k; continue; }
                group = null;
                if (k == wanted) lines.Add("Bonded: " + rest);
            }
        }
        return lines;
    }

    /// <summary>
    /// The item's granted skills: "grantedSkills": [{"name": "Grants Skill", "values": [["Level 19 Spellslinger", 0]]} ...], or plain strings.
    /// CLAUDE-CHOICE(listing-granted-skills): HYPOTHESIS - that field name and shape; a leading "Grants Skill: " is taken off so a copied item and a
    /// listing read alike | IMPLIES: if PoE2 puts them elsewhere, the list stays empty.
    /// </summary>
    static List<string> GrantedSkillsOf(JsonElement e)
    {
        var list = new List<string>();
        if (!e.TryGetProperty("grantedSkills", out var gs) || gs.ValueKind != JsonValueKind.Array) return list;
        foreach (var g in gs.EnumerateArray())
        {
            if (g.ValueKind == JsonValueKind.String) { Add(g.GetString() ?? ""); continue; }
            if (g.ValueKind != JsonValueKind.Object) continue;
            if (g.TryGetProperty("values", out var vs) && vs.ValueKind == JsonValueKind.Array)
                foreach (var v in vs.EnumerateArray())
                    Add(v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? v[0].ToString() : v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "");
        }
        return list;

        void Add(string text)
        {
            text = ItemMod.StripMarkup(text).Trim();
            if (text.StartsWith("Grants Skill: ", StringComparison.Ordinal)) text = text["Grants Skill: ".Length..].Trim();
            if (text.Length > 0) list.Add(text);
        }
    }

    static ItemMod? ParseMod(JsonElement m, string kind)
    {
        if (m.ValueKind == JsonValueKind.String) return new ItemMod { Kind = kind, Text = ItemMod.StripMarkup(m.GetString() ?? "") };
        if (m.ValueKind != JsonValueKind.Object) return null;
        var hash = J.Str(m, "hash");
        var tiers = new List<ModTier>();
        if (m.TryGetProperty("mods", out var ms) && ms.ValueKind == JsonValueKind.Array)
            foreach (var t in ms.EnumerateArray())
            {
                var tier = J.Str(t, "tier");
                var number = 0;
                if (tier.Length > 1) int.TryParse(tier.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
                double? min = null, max = null;
                if (t.TryGetProperty("magnitudes", out var mg) && mg.ValueKind == JsonValueKind.Array)
                {
                    var mins = mg.EnumerateArray().Select(x => J.Num(x, "min")).Where(v => v.HasValue).Select(v => v!.Value).ToList();
                    var maxs = mg.EnumerateArray().Select(x => J.Num(x, "max")).Where(v => v.HasValue).Select(v => v!.Value).ToList();
                    // CLAUDE-CHOICE(two-value-lines): a line with two numbers ("Adds # to # Fire Damage") counts by their average, as the site's filter does.
                    if (mins.Count > 0) min = mins.Average();
                    if (maxs.Count > 0) max = maxs.Average();
                }
                int? level = t.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : null;
                tiers.Add(new ModTier(J.Str(t, "name"), tier, number, tier.StartsWith('P'), level, min, max));
            }
        // A line's own "domain" (explicit, fractured, desecrated, crafted, rune ...) when the site gives one: PoE2 lists all of them in explicitMods.
        var domain = J.Str(m, "domain");
        return new ItemMod
        {
            Kind = domain.Length > 0 ? domain : kind,
            Text = ItemMod.StripMarkup(J.Str(m, "description")),
            StatId = hash.StartsWith("stat.") ? hash[5..] : hash.Length > 0 ? hash : null,
            Tiers = tiers,
            Cultivated = m.TryGetProperty("flags", out var flags) && flags.ValueKind == JsonValueKind.Object && J.True(flags, "mutated"),
        };
    }

    /// <summary>
    /// A cultivated unique's lines with each line's stat id and rolls put back on its own words. VERIFIED 12-21 in a raw fetch answer of four Atziri's
    /// Acuity listings (his item of Dillon's 12-21 08:35 UTC message: "if I selected a cultivated modifier, it like ignored it"): on an item marked
    /// "mutated" the site lists the lines' words (and their "mutated" flags) in the order the game shows them - the two cultivated lines first - but each
    /// line's "hash" and "mods" in the item's own order, so "24% increased amount of Life Leeched" came with the id and rolls of "Leech 10% of Physical
    /// Attack Damage as Life", and the pricer read the listing's Bleeding line as 0. Over all 297 items of the saved raw answers (31 files) only those
    /// four were out of step. The fix: each line's words matched to the id whose trade text they are (the site's stat list); where the list is not there
    /// or a line matches none, the site's own extended.hashes ("explicit.stat_2112395885", [0]: that id is the line shown first) - and the lines as given
    /// when neither pairs every line.
    /// </summary>
    static List<ItemMod> Repaired(JsonElement arr, string kind, List<ItemMod> group, JsonElement extended)
    {
        if (group.Count < 2 || arr.GetArrayLength() != group.Count) return group;
        var ids = group.Select(x => x.StatId ?? "").ToList();
        // By the words: each shown line takes the one id whose stat text its words are.
        if (GameFiles.GameMods.TradeStats is { } stats)
        {
            var taken = new int[group.Count];
            var used = new bool[group.Count];
            var all = true;
            for (var d = 0; d < group.Count && all; d++)
            {
                var could = stats.IdsFor(StatIndex.Pattern(group[d].Text))?.Select(id => id[(id.IndexOf('.') + 1)..]).ToHashSet(StringComparer.Ordinal);
                var k = could is null ? -1 : Enumerable.Range(0, group.Count).Where(j => !used[j]).FirstOrDefault(j => could.Contains(group[j].StatKey), -1);
                if (k < 0) all = false;
                else { used[k] = true; taken[d] = k; }
            }
            if (all) return Paired(group, taken);
        }
        // By the site's hashes: entry k is line k's id and, in its list, the place the line is shown at.
        if (extended.ValueKind != JsonValueKind.Object || !extended.TryGetProperty("hashes", out var hashes) || hashes.ValueKind != JsonValueKind.Object
            || !hashes.TryGetProperty(kind, out var h) || h.ValueKind != JsonValueKind.Array || h.GetArrayLength() != group.Count) return group;
        var at = new int[group.Count];
        var seen = new bool[group.Count];
        var n = 0;
        foreach (var entry in h.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() < 2 || entry[0].ValueKind != JsonValueKind.String) return group;
            var places = entry[1];
            if (places.ValueKind != JsonValueKind.Array || places.GetArrayLength() != 1 || places[0].ValueKind != JsonValueKind.Number) return group;
            var d = places[0].GetInt32();
            if (d < 0 || d >= group.Count || seen[d] || entry[0].GetString() != ids[n]) return group;
            seen[d] = true;
            at[d] = n++;
        }
        return Paired(group, at);
    }

    /// <summary>The shown lines (their words, kind and cultivated mark), each with the id and rolls of the entry `from[d]` names.</summary>
    static List<ItemMod> Paired(List<ItemMod> group, int[] from) =>
        group.Select((shown, d) => new ItemMod { Kind = shown.Kind, Text = shown.Text, Cultivated = shown.Cultivated, StatId = group[from[d]].StatId, Tiers = group[from[d]].Tiers }).ToList();
}

/// <summary>One trade listing: where the item sits (tab name, x, y), its asking price, and the item.</summary>
public sealed class Listing
{
    public string Id { get; init; } = "";
    public DateTime? IndexedUtc { get; init; }
    public string StashName { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }
    public string Account { get; init; } = "";
    public Price? Price { get; init; }
    public required TradeItem Item { get; init; }
    /// <summary>The trade site's token for its "Travel to Hideout" button (instant buyout listings, fetched while signed in); "" when none.</summary>
    public string HideoutToken { get; init; } = "";
    /// <summary>The seller's character, for the whisper the site writes ("@Name Hi, I would like to buy ...").</summary>
    public string Whisper { get; init; } = "";
    /// <summary>
    /// The trade site's token for its "Direct Whisper" button (in person listings, fetched while signed in); "" when none. Dillon 12-07 01:37 UTC: "does it
    /// also support like direct whispers? Because it should support direct whispers." The site sends the listing's whisper to the seller in the game
    /// when this token is posted to its whisper endpoint (LiveSearchService.WhisperNowAsync). Never saved: RawDump drops every field holding "token".
    /// </summary>
    public string WhisperToken { get; init; } = "";
    /// <summary>The seller is online or away (listing.account.online is an object); false when it is null or missing - the site's offline mark.</summary>
    public bool SellerOnline { get; init; }
    /// <summary>The seller's last character (listing.account.lastCharacterName, else the name after "@" in the site's whisper); "" when neither - for
    /// a Make offer text (an instant buyout listing has no whisper of its own).</summary>
    public string SellerCharacter { get; init; } = "";
    /// <summary>T80 (fix pass F3): the gold fee an instant buyout listing carries (listing.fee); null when the answer has none.</summary>
    public double? Fee { get; init; }

    public static Listing? Parse(JsonElement r)
    {
        if (!r.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Object) return null;
        Price? price = null;
        string stash = "", account = "", hideout = "", whisper = "", whisperToken = "";
        var online = false;
        var character = "";
        int x = 0, y = 0;
        DateTime? indexed = null;
        double? fee = null;
        if (r.TryGetProperty("listing", out var l) && l.ValueKind == JsonValueKind.Object)
        {
            fee = J.Num(l, "fee");
            if (l.TryGetProperty("price", out var p) && p.ValueKind == JsonValueKind.Object && J.Num(p, "amount") is { } amount)
                price = new Price(amount, J.Str(p, "currency"), J.Str(p, "type"));
            if (l.TryGetProperty("stash", out var s) && s.ValueKind == JsonValueKind.Object)
            {
                stash = J.Str(s, "name");
                x = J.Int(s, "x");
                y = J.Int(s, "y");
            }
            if (l.TryGetProperty("account", out var a) && a.ValueKind == JsonValueKind.Object)
            {
                account = J.Str(a, "name");
                online = a.TryGetProperty("online", out var on) && on.ValueKind == JsonValueKind.Object;
                character = J.Str(a, "lastCharacterName");
            }
            if (DateTime.TryParse(J.Str(l, "indexed"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
                indexed = d;
            hideout = J.Str(l, "hideout_token");
            whisper = J.Str(l, "whisper");
            whisperToken = J.Str(l, "whisper_token");
            if (character.Length == 0 && whisper.StartsWith('@') && whisper.IndexOf(' ') is > 1 and var space) character = whisper[1..space];
        }
        return new Listing
        {
            Id = J.Str(r, "id"), IndexedUtc = indexed, StashName = stash, X = x, Y = y, Account = account, Price = price, Item = TradeItem.Parse(item),
            HideoutToken = hideout, Whisper = whisper, WhisperToken = whisperToken, SellerOnline = online, SellerCharacter = character, Fee = fee,
        };
    }
}

/// <summary>Small JSON helpers that never throw on a missing or odd field.</summary>
public static class J
{
    public static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static bool True(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

    public static double? Num(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String => double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
            _ => null,
        };
    }
}
