using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Clipboard;

/// <summary>
/// Turns a copied item into the trade site's terms - the same TradeItem a listing gives - so the catalogue and the pricer treat a copied item
/// and a listed one alike. Each line is matched to a trade stat by its text with its numbers as # ("165% increased Physical Damage" ->
/// "#% increased physical damage"). Dillon 12-05 23:27: "Okay, let's go Control-C."
/// </summary>
public static partial class CopiedItemReader
{
    /// <summary>The item in the trade site's terms, and the lines no trade stat matched (shown, never searched).</summary>
    public sealed record Result(TradeItem Item, List<string> Unmatched)
    {
        /// <summary>For each of Item.Mods, in the same order: the copied lines it was made from - one, or two or more of one stat added up (MergeLines).
        /// The granted skills' lines (round 153) come after all of these and have none.</summary>
        public List<List<LinePart>> Parts { get; init; } = [];
        /// <summary>What the copy had that the app's lists do not know (release day, Dillon 12-06 09:48): its base, unique, class, currency, lines -
        /// still priced with what is known, and written to learned-from-copies.json (LearnedItems.Record).</summary>
        public List<NewThing> New { get; init; } = [];
        /// <summary>True when the base is one the game's files or RePoE know.</summary>
        public bool BaseKnown { get; init; } = true;
        /// <summary>Where the item's class came from: "base, game files" / "base, RePoE" / "base, learned" (its base's), else "game files" / "RePoE class"
        /// / "learned" (the copy's "Item Class:" mapped), else "the copy's own text".</summary>
        public string ClassFrom { get; init; } = "";
        /// <summary>A plain copy's unknown sections that were not taken as its mods (plain-mods-by-stat-match): shown under the lines and recorded.</summary>
        public List<string> OtherText { get; init; } = [];
    }

    /// <summary>One thing a copy had that no list knows. Kind: "base", "unique", "class", "currency", "line"; Text: its name or line; Detail: why it is
    /// new and what is done instead ("not in the game's files, RePoE or the trade site's list").</summary>
    public sealed record NewThing(string Kind, string Text, string Detail);

    /// <summary>One copied line behind a line of the trade item: its mod (name, tier, prefix or suffix), the line, and its text as read (a "reduced" line
    /// as the site's negative "increased").</summary>
    public sealed record LinePart(CopiedMod Mod, CopiedLine Line, string Text);

    /// <summary>Weapon classes as RePoE names them; a weapon's own damage, attack speed, critical and accuracy lines are its local stats.</summary>
    static readonly HashSet<string> WeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "One Hand Mace", "Two Hand Mace", "One Hand Sword", "Two Hand Sword", "One Hand Axe", "Two Hand Axe", "Dagger", "Claw", "Bow", "Crossbow",
        "Warstaff", "Spear", "Flail", "Sceptre", "Wand", "Staff", "Talisman", "TrapTool",
    };

    /// <summary>True for a weapon class (WeaponClasses): its lines with a "(Local)" twin on the site are searched as that twin (round 117).</summary>
    public static bool IsWeaponClass(string itemClass) => WeaponClasses.Contains(itemClass);

    /// <summary>Armour classes; their armour, evasion and energy shield lines are local, anything else on them is not (gloves' attack speed is global).</summary>
    static readonly HashSet<string> ArmourClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Body Armour", "Helmet", "Gloves", "Boots", "Shield", "Buckler", "Focus", "TowerShield", "Targe", "CrestShield",   // CLAUDE-CHOICE(shield-classes-1.0)
    };

    [GeneratedRegex(@"\b(armour|evasion|energy shield)\b", RegexOptions.IgnoreCase)] private static partial Regex DefenceWords();
    [GeneratedRegex(@"[+-]?\d+(\.\d+)?")] private static partial Regex Number();

    /// <summary>A merged line's parts' own values, in its tiers' order (the line itself holds only their sum).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ItemMod, List<double?>> Values = new();

    /// <summary>
    /// The value of each part of a line merged from a copy (MergeLines), in the order of the line's tiers; null for any other line (a listing's line the
    /// site merged gives no parts' values). The pricer checks a pure-only catalogue line's least roll against its pure part's own value.
    /// </summary>
    public static IReadOnlyList<double?>? PartValues(ItemMod mod) => Values.TryGetValue(mod, out var v) ? v : null;

    /// <summary>
    /// The copied item as a trade item. mergeLines: Settings' "Merge identical lines" (Dillon 12-06 06:50: "I'm noticing that like the spell damage isn't
    /// merged. I'd love to get that to be like a setting, like merge identical lines to be in here. And then that way, like when I look at this setting
    /// here for this wand, for example, I see this as like 96% spell damage. That way the filtering works better, rather than a 54% line and a 42% line.")
    /// - see MergeLines. Off: one trade line per copied line. Only an advanced copy (Ctrl+Alt+C) is merged: its lines name each mod and its tier, so each
    /// part keeps a tier; a plain copy's lines have only their values to find a tier by, and a merged value matches no one mod's range.
    /// </summary>
    public static Result ToTradeItem(CopiedItem c, Engine e, bool mergeLines = false)
    {
        e.SyncGameLayers();
        var baseType = BaseOf(c, e);
        // The class: the base's (game files, RePoE), else the copy's own "Item Class:" mapped to a class the lists name, else a learned base's, else its text.
        // R4 (the T1b review): a base learned from a copy takes its class from each copy's own "Item Class:" mapped again (LearnedItems.Record replaces a
        // learned class that disagrees, logged) - the first copy's class no longer stands for good.
        string itemClass, classFrom;
        if (e.BaseKnown(baseType) && e.Names.ItemClass(baseType) is { } known) (itemClass, classFrom) = (known, "base, " + (e.Names.SourceOf(baseType) ?? "?"));
        else if (e.ClassFromCopy(c.ItemClass) is { } mapped) (itemClass, classFrom) = mapped;
        else if (e.Names.ItemClass(baseType) is { } learnedClass) (itemClass, classFrom) = (learnedClass, "base, " + (e.Names.SourceOf(baseType) ?? "?"));
        else (itemClass, classFrom) = (c.ItemClass, "the copy's own text");
        var isWeapon = WeaponClasses.Contains(itemClass) || c.PhysicalDamage != null || c.ElementalDamage.Count > 0;
        var isArmour = ArmourClasses.Contains(itemClass);
        var isTablet = baseType.EndsWith(" Tablet", StringComparison.Ordinal);

        // A plain copy's mods: the unknown section with the most lines the stat list knows (plain-mods-by-stat-match, CopiedItemParser.ReadSection).
        var copiedMods = c.Mods;
        var otherText = new List<string>();
        if (!c.IsAdvanced && c.PlainSections.Count > 1 && c.PlainModsStart >= 0)
        {
            int Known(IReadOnlyList<string> section) =>
                CopiedItemParser.ModsFromLines(section).SelectMany(m => m.Lines.Select(l => (m, l))).Count(x => StatFor(x.l.Text, x.m.Kind, isWeapon, isArmour, isTablet, e.Stats, itemClass).StatId != null);
            var scores = c.PlainSections.Select(Known).ToList();
            var best = scores.IndexOf(scores.Max());
            if (best > 0)
            {
                copiedMods = [.. c.Mods.Take(c.PlainModsStart), .. CopiedItemParser.ModsFromLines(c.PlainSections[best]), .. c.Mods.Skip(c.PlainModsStart + c.PlainModsCount)];
            }
            // R8 (the T1b review): the other sections are shown only when a later section was taken as the mods over the first - a unique's flavour
            // text or a jewel's help text after its mods is no news.
            if (best > 0)
                for (var k = 0; k < c.PlainSections.Count; k++)
                    if (k != best) otherText.AddRange(c.PlainSections[k]);
        }

        var lines = new List<(ItemMod Mod, List<LinePart> Parts)>();
        var unmatched = new List<string>();
        // Every copied line in order, so a line the site's stat list holds as two or three (a timeless jewel's, TimelessLine) can take the next ones.
        var flat = copiedMods.SelectMany(m => m.Lines.Select(l => (Mod: m, Line: l))).ToList();
        for (var at = 0; at < flat.Count; at++)
            {
                var (mod, line) = flat[at];
                var (statId, text) = StatFor(line.Text, mod.Kind, isWeapon, isArmour, isTablet, e.Stats, itemClass);
                if (statId is null && TimelessLine(flat, at, e.Stats) is { } timeless)
                {
                    (statId, text) = (timeless.Id, timeless.Text);
                    at += timeless.Extra;
                }
                if (statId is null) unmatched.Add(line.Text);
                var part = new LinePart(mod, line, text);
                var same = mergeLines && c.IsAdvanced && statId != null ? lines.FindIndex(x => x.Mod.StatId == statId && x.Mod.Kind == mod.Kind) : -1;
                if (same >= 0 && MergeLines(lines[same].Parts.Append(part).ToList()) is { } merged)
                {
                    var joined = new ItemMod { Kind = mod.Kind, Text = merged.Text, StatId = statId, Tiers = merged.Tiers, Cultivated = mod.Cultivated };
                    Values.AddOrUpdate(joined, merged.Parts.Select(x => new ItemMod { Text = x.Text }.Value).ToList());
                    lines[same] = (joined, merged.Parts);
                    continue;
                }
                lines.Add((new ItemMod { Kind = mod.Kind, Text = text, StatId = statId, Tiers = TiersFor(mod, line), Cultivated = mod.Cultivated }, new List<LinePart> { part }));
            }
        var mods = lines.Select(x => x.Mod).ToList();

        double Avg((double Min, double Max) r) => (r.Min + r.Max) / 2;
        var aps = c.AttacksPerSecond ?? 0;
        double? pdps = c.PhysicalDamage is { } p ? Avg(p) * aps : null;
        double? edps = c.ElementalDamage.Count > 0 ? c.ElementalDamage.Sum(d => (d.Min + d.Max) / 2) * aps : null;
        double? cdps = c.ChaosDamage is { } ch ? Avg(ch) * aps : null;
        double? dps = pdps is null && edps is null && cdps is null ? null : (pdps ?? 0) + (edps ?? 0) + (cdps ?? 0);

        var item = new TradeItem
        {
            Name = c.Name,
            TypeLine = c.TypeLine.Length > 0 ? c.TypeLine : baseType,
            BaseType = baseType,
            ItemClass = itemClass,
            Rarity = c.Rarity,
            FrameType = c.Rarity switch { "Normal" => 0, "Magic" => 1, "Rare" => 2, "Unique" => 3, "Gem" => 4, "Currency" => 5, _ => 0 },
            ItemLevel = c.ItemLevel,
            StackSize = c.StackSize,
            W = SizeOf(c, e)?.W ?? 1,
            H = SizeOf(c, e)?.H ?? 1,
            Note = c.Note.Length > 0 ? c.Note : null,
            UsesLeft = PoE2PriceTool.Pricing.TabletStats.UsesIn(c.RawText),
            Identified = c.Identified,
            Corrupted = c.Corrupted,
            // Round 153: the skills it grants as lines of their own, after its copied lines (Parts covers those alone, in their order), each with its box on
            // the page (NotableMatcher.SkillLines). Dillon 01-02 (round 153): "Some items have skills and it's variable. You've noted the skill here, but
            // you haven't made it so that I can search for it."
            // CLAUDE-CHOICE(skill-line-not-new): a granted skill the site's list does not hold is not one of the copy's new lines (NewThings, the record
            // of new things) nor an unmatched line | IMPLIES: it is shown as before, in its cell with no box, and is not written to learned-from-copies.json.
            Mods = [.. mods, .. PoE2PriceTool.Pricing.NotableMatcher.SkillLines(c.GrantedSkills, e.Stats)],
            // Round 60: a copied Waystone's numbers (Monster Rarity, Effectiveness, Item Rarity), as a listing's properties are kept.
            Properties = c.BaseType.Contains("Waystone", StringComparison.Ordinal) || c.TypeLine.Contains("Waystone", StringComparison.Ordinal)
                ? PoE2PriceTool.Pricing.WaystoneStats.PropertiesOf(c.RawText) : [],
            Sockets = c.RuneSockets,
            Quality = c.Quality,
            AttacksPerSecond = aps,
            Dps = dps,
            Pdps = pdps,
            Edps = edps,
            Armour = c.Armour,
            Evasion = c.Evasion,
            EnergyShield = c.EnergyShield,
            // The full item display's fields, carried as read (Dillon 12-06 06:52: "I'd rather just have the full item display").
            ArmourAugmented = c.ArmourAugmented,
            EvasionAugmented = c.EvasionAugmented,
            EnergyShieldAugmented = c.EnergyShieldAugmented,
            // A copy's defences are the game's own numbers, so they are also what is shown.
            ArmourShown = c.Armour,
            EvasionShown = c.Evasion,
            EnergyShieldShown = c.EnergyShield,
            // CLAUDE-CHOICE(copy-desecrated-flag): a copied item is desecrated when it has a desecrated line - the copy has no flag of its own, and in the
            // lead's 33 sample listings the site's "desecrated": true went with desecrated lines on all 6 | IMPLIES: an item the site flags without a
            // desecrated line would read differently from its copy.
            Desecrated = c.HasDesecratedLine,
            Fractured = c.Fractured,
            Mirrored = c.Mirrored,
            RequiredLevel = c.RequiredLevel,
            RequiredStr = c.RequiredStr,
            RequiredDex = c.RequiredDex,
            RequiredInt = c.RequiredInt,
            Socketed = [.. c.Socketed],
            GrantedSkills = [.. c.GrantedSkills],
            // The base found here (a magic item's plain copy names none on its own), else what the parser found.
            BaseArt = EquipmentBases.ArtFor(baseType) is { } art ? art : c.BaseArt,
        };
        return new Result(item, unmatched)
        {
            Parts = lines.Select(x => x.Parts).ToList(), New = NewThings(c, e, item, classFrom, unmatched, mods), BaseKnown = e.BaseKnown(baseType),
            ClassFrom = classFrom, OtherText = otherText,
        };
    }

    /// <summary>
    /// The base as the copy names it. A magic item's type line holds affix words: its base is the parser's (the advanced copy's type line without its
    /// mods' names) whenever it found one, else the longest base name a list holds inside the type line (ItemNames.BaseIn), else "".
    /// CLAUDE-CHOICE(named-base-kept): a Normal, Rare or Unique copy's base line is the base, never shortened by BaseIn (BaseIn stays for magic names
    /// only) | IMPLIES: "Runeforged Dueling Wand" is a new base of class Wand (from the copy), not a Dueling Wand.
    /// CLAUDE-CHOICE(no-type-line-as-base): the type line is never sent as the base; a magic plain copy whose base no list holds has base "" and is
    /// searched by its class's category | IMPLIES: a magic item of a base nobody knows yet is priced against its whole class, with the note "base not
    /// recognised in the magic name - any Spear searched".
    /// Anything else (currency, gems, ...) as before: the parser's base when a list knows it, else one inside the type line, else the parser's.
    /// </summary>
    /// <summary>The slots the copied item takes, by its base (RePoE's list), or by its class for the classes that take one slot; null when neither says it
    /// (a base newer than the list). Round 64: his shop holds items of every size.</summary>
    public static (int W, int H)? SizeOf(CopiedItem c, Engine e) =>
        e.Names.SizeOf(BaseOf(c, e)) ?? (OneSlotClasses.Contains(c.ItemClass) ? (1, 1) : null);

    static readonly HashSet<string> OneSlotClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Waystones", "Tablet", "Tablets", "Rings", "Amulets", "Jewels", "Charms", "Stackable Currency", "Currency", "Socketable", "Augment", "Omen", "Omens", "Skill Gems", "Support Gems", "Uncut Skill Gems",
        "Uncut Support Gems", "Uncut Spirit Gems", "Map Fragments", "Pinnacle Keys", "Inscribed Ultimatum", "Trial Coins", "Expedition Logbooks", "Incubators",
    };

    static string BaseOf(CopiedItem c, Engine e)
    {
        if (c.Rarity == "Magic")
        {
            // R3 (the T1b review): the base the parser found (an advanced copy's type line without its mods' names, or an unidentified item's name) is
            // kept even when no list knows it - "Runeforged Dueling Wand" is a new base, not a Dueling Wand; BaseIn only when the parser found none.
            if (c.BaseType.Length > 0) return c.BaseType;
            return e.Names.BaseIn(c.TypeLine) ?? "";
        }
        if (c.Rarity is "Normal" or "Rare" or "Unique" && c.BaseType.Length > 0) return c.BaseType;
        return e.Names.ItemClass(c.BaseType) != null ? c.BaseType : e.Names.BaseIn(c.TypeLine) ?? (c.BaseType.Length > 0 ? c.BaseType : c.TypeLine);
    }

    /// <summary>What the copy has that no list knows - shown on the page ("New to the app: ..."), and written to learned-from-copies.json.</summary>
    static List<NewThing> NewThings(CopiedItem c, Engine e, TradeItem item, string classFrom, List<string> unmatched, List<ItemMod> mods)
    {
        var news = new List<NewThing>();
        var isCurrency = c.Rarity == "Currency";
        var source = e.Names.SourceOf(item.BaseType);
        // R8 (the T1b review): each detail says only what is true of the thing - what was looked at and what had it. How the item was searched (or that it
        // was not: "nothing notable") is said by its price, from the plan itself, so a note never says "any Warblades searched" of an item not searched.
        // The part after the name of Engine.NotListedNote: "not in the game's files or RePoE; the trade site's item list has not been read".
        string NotListed(string name, bool unique = false) => e.NotListedNote(name, unique)[(name.Length + 2)..];
        if (isCurrency)
        {
            if (e.Rates.ByName(c.TypeLine) is null && e.Rates.ByName(item.BaseType) is null && !e.BaseKnown(item.BaseType))
                news.Add(new NewThing("currency", item.BaseType, (e.Rates.All.Count <= 1 ? "the Currency Exchange rates did not load" : "not on the Currency Exchange list yet")
                    + (e.BaseListed(item.BaseType) ? " - searched on the trade site by its name" : "; " + NotListed(item.BaseType))));
        }
        else if (item.BaseType.Length == 0)
            news.Add(new NewThing("base", c.TypeLine, "base not recognised in the magic name"));
        else if (source is not ("game files" or "RePoE"))
            news.Add(new NewThing("base", item.BaseType, source switch
            {
                "learned" => "seen in an earlier copy; " + (e.BaseListed(item.BaseType) ? "on the trade site's item list, not yet in the game's files or RePoE"
                    : NotListed(item.BaseType)),
                "trade site" => "on the trade site's item list, not yet in the game's files or RePoE",
                _ => NotListed(item.BaseType),
            }));
        // A class neither the game's files nor RePoE name, however it was found (the copy's text, a learned class, a learned base's class).
        if (item.ItemClass.Length > 0 && e.Names.GameClassId(item.ItemClass) is null && !e.Names.RePoEClasses.Contains(item.ItemClass))
            news.Add(new NewThing("class", item.ItemClass, (classFrom != "the copy's own text" ? "seen in an earlier copy; " : "") +
                $"not a class the game's files or RePoE name{(e.CategoryFor(item.ItemClass) is null ? "; the trade site has no category for it" : "")}"));
        // R5 (the T1b review): a unique the app does not hold (the game's data, unique-lines.json) or the trade site does not list (Engine.UniqueListed).
        if (c.Rarity == "Unique" && c.Name.Length > 0 && !e.UniqueListed(c.Name, item.BaseType))
            news.Add(new NewThing("unique", c.Name, NotListed(c.Name, unique: true)));
        foreach (var m in mods.Where(m => m.StatId is null))
            news.Add(new NewThing("line", m.Text, e.TradeListsCheckedAt is { } at
                ? $"not on the trade site's stat list (checked {at:HH:mm}) - shown, never searched"
                : "not on the trade site's stat list - shown, never searched"));
        return news;
    }

    /// <summary>
    /// Lines of one stat, as one line with their numbers added ("54% increased Spell Damage" and the 42% of a spell damage and maximum mana hybrid ->
    /// "96% increased Spell Damage"); the trade site compares a stat filter with the item's total of that stat (VERIFIED 12-05 on shields, the pricer's
    /// note in NotableMatcher.Lines), so the one line is what its search filter uses. The line keeps every part's tier (ItemMod.Tiers, which can hold
    /// several, as a listing's line can), so whether it is notable and its tier are still judged on the parts: a hybrid part stays marked a hybrid (its
    /// mod name and tier are also on the hybrid's other line), and a pure-only catalogue line (the wands' spell damage, his 12-05 "I'm specifically
    /// talking about increased spell damage") still counts through the pure part's tier alone. Its floor is the parts' tier floors added up.
    /// Only lines of one stat and one kind merge (an explicit line and a desecrated one stay two lines; the pricer adds them up in the search, as before).
    /// CLAUDE-CHOICE(merge-same-kind): lines of one stat but different kinds (explicit, desecrated, fractured, a rune) are not merged, so each keeps its
    /// kind's mark on the page; their search already adds them up.
    /// Null when the parts' numbers do not line up (a different count of numbers): they stay separate lines.
    /// </summary>
    static (string Text, List<ModTier> Tiers, List<LinePart> Parts)? MergeLines(List<LinePart> parts)
    {
        var numbers = parts.Select(p => Number().Matches(p.Text).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList()).ToList();
        var count = numbers[0].Count;
        if (count == 0 || numbers.Any(n => n.Count != count)) return null;
        var i = 0;
        var text = Number().Replace(parts[0].Text, m =>
        {
            var sum = numbers.Sum(n => n[i]);
            i++;
            return (m.Value.StartsWith('+') && sum >= 0 ? "+" : "") + sum.ToString("0.##", CultureInfo.InvariantCulture);
        });
        return (text, parts.SelectMany(p => TiersFor(p.Mod, p.Line)).ToList(), parts);
    }

    /// <summary>A merged line's parts, for the page: "54% + 42%" (a two-number line "2 to 5 + 1 to 3").</summary>
    public static string MergeNote(IReadOnlyList<LinePart> parts) => string.Join(" + ", parts.Select(p =>
    {
        var found = Number().Matches(p.Text);
        if (found.Count == 0) return p.Text;
        var shown = string.Join(" to ", found.Select(m => m.Value));
        var after = found[0].Index + found[0].Length;
        return after < p.Text.Length && p.Text[after] == '%' ? shown + "%" : shown;
    }));

    /// <summary>
    /// A timeless jewel's conquering line (StatIndex.TimelessChoices), which the copy writes as two lines or three and the site's stat list as one stat
    /// of those lines. VERIFIED in his check log (data/checks.jsonl, 12-29 08:59 his time): his Heroic Tragedy's "Remembrancing 862(100-8000) songworthy
    /// deeds by the line of Medved(Vorana-Olroth)" and "Passives in radius are Conquered by the Kalguur" each matched no stat ("new: not on the trade site's
    /// stat list"), and its search went out by name and base alone (the cheapest of 9,692 listed, any seed). Here the conqueror's own range ("(Vorana-Olroth)")
    /// is taken off its name, the next copied line (then the next two) is joined on with a line break, and the whole is matched; only a conquering stat
    /// counts. Returns its id, its words as the site writes them (the seed kept) and how many more copied lines it took; null when it is no such line.
    /// </summary>
    static (string Id, string Text, int Extra)? TimelessLine(IReadOnlyList<(CopiedMod Mod, CopiedLine Line)> flat, int at, StatIndex stats)
    {
        var first = NameRange().Replace(flat[at].Line.Text.TrimEnd(), "$1");
        for (var extra = 1; extra <= 2 && at + extra < flat.Count; extra++)
        {
            var joined = string.Join("\n", flat.Skip(at + 1).Take(extra).Select(x => x.Line.Text.TrimEnd()).Prepend(first));
            if (stats.IdsFor(StatIndex.Pattern(joined))?.FirstOrDefault(i => i.StartsWith("explicit.", StringComparison.Ordinal)) is { } id
                && stats.IsTimeless(id[(id.IndexOf('.') + 1)..]))
                return (id, joined, extra);
        }
        return null;
    }

    /// <summary>A roll range written after a word, at the line's end: "Medved(Vorana-Olroth)" -> "Medved".</summary>
    [GeneratedRegex(@"(\w)\([^()]*\)$")] private static partial Regex NameRange();

    /// <summary>
    /// The trade stat for one line: its text with numbers as #; "reduced" and "less" lines are the site's "increased" and "more" stats with the
    /// number negated. Where the site has a "(Local)" twin, a weapon's own lines and an armour piece's defence lines are the local stat (the game's
    /// text never says "Local": a shield's "30% increased Armour" is the site's "#% increased Armour (Local)", 12-05).
    /// </summary>
    static (string? StatId, string Text) StatFor(string text, string kind, bool isWeapon, bool isArmour, bool isTablet, StatIndex stats, string itemClass)
    {
        var shown = text;
        var pattern = StatIndex.Pattern(text);
        var ids = stats.IdsFor(pattern);
        if (ids is null)
        {
            foreach (var (from, to) in new[] { (" reduced ", " increased "), (" less ", " more ") })
            {
                if (!text.Contains(from, StringComparison.OrdinalIgnoreCase)) continue;
                var flipped = Regex.Replace(text, Regex.Escape(from), to, RegexOptions.IgnoreCase);
                if (stats.IdsFor(StatIndex.Pattern(flipped)) is not { } alt) continue;
                ids = alt;
                pattern = StatIndex.Pattern(flipped);
                // The number becomes negative, as the site counts it: "10% reduced X" is "-10% increased X".
                shown = Number().Replace(flipped, m => (-double.Parse(m.Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture), 1);
                break;
            }
        }
        // Round 64: a tablet's line in the site's other words ("2 additional Rare Chests" is its "an additional Rare Chest"); "25% slower" is its "faster", negated.
        if (ids is null && isTablet && kind is not ("implicit" or "rune" or "enchant"))
        {
            ids = stats.LooseIdsFor(text);
            if (ids is null && text.EndsWith(" slower", StringComparison.OrdinalIgnoreCase) && stats.LooseIdsFor(text[..^7] + " faster") is { } faster)
                (ids, shown) = (faster, Number().Replace(text[..^7] + " faster", m => (-double.Parse(m.Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture), 1));
        }
        if ((isWeapon || (isArmour && DefenceWords().IsMatch(text))) && stats.IdsFor(pattern + " (local)") is { } local) ids = local;
        // Round 120: a wand's, staff's or focus's "more Spell Damage" is its own class's stat (StatIndex class-same-words).
        ids = StatIndex.ForItem(ids, itemClass);
        if (ids is null) return (null, shown);

        // The line's own kind when the site has it; an affix (fractured, desecrated, crafted) else its explicit id - the explicit filter finds them all.
        var wanted = kind is "implicit" or "rune" or "enchant" or "fractured" or "desecrated" or "crafted" ? kind + "." : "explicit.";
        var id = ids.FirstOrDefault(i => i.StartsWith(wanted)) ?? ids.FirstOrDefault(i => i.StartsWith("explicit.")) ?? ids[0];
        return (id, shown);
    }

    /// <summary>
    /// The line's tier as the advanced copy names it: the mod's name, prefix or suffix, the game's own "(Tier: N)" as its number (0 when the copy
    /// shows none), and the line's roll range (a two-number line by the average of its ranges, as the trade site counts it). The game's numbering
    /// is the app's (VERIFIED 12-06: Woe Bane's five lines, the app's T7/T1/T8/T5/T6 against the game's Tier 7/1/8/5/6). A line without the game's
    /// number gets one from ResolveTiersAsync.
    /// </summary>
    static List<ModTier> TiersFor(CopiedMod mod, CopiedLine line)
    {
        // A plain Ctrl+C names no mod and no tier: a line with a value still gets a tier slot, found from its value by ResolveTiersAsync (c).
        if (mod.ModName.Length == 0 && mod.GameTier is null && line.Values.Count == 0) return [];
        double? min = line.Ranges.Count > 0 ? line.Ranges.Average(r => r.Min) : null;
        double? max = line.Ranges.Count > 0 ? line.Ranges.Average(r => r.Max) : null;
        var side = mod.Generation == "prefix" ? "P" : mod.Generation == "suffix" ? "S" : "";
        var number = mod.GameTier is > 0 ? mod.GameTier.Value : 0;
        return [new ModTier(mod.ModName, side + number.ToString(CultureInfo.InvariantCulture), number, mod.Generation == "prefix", null, min, max)];
    }

    /// <summary>"P" or "S" from a tier name ("P2", "S0"); "" when it has neither.</summary>
    static string Side(string tier) => tier.Length > 0 && tier[0] is 'P' or 'S' ? tier[..1] : "";

    /// <summary>
    /// Gives each copied affix line its tier number, in this order (the 12-06 test's wands showed "tier ?" on lines the game named Tier 1 and 2):
    /// (a) the game's own "(Tier: N)", when the copy shows it; (b) else its roll range, in RePoE's table, then in the table learned from listings
    /// (learning it with one search when that has not seen it); (c) else, for a line with no range (a tier of one value is copied without
    /// "(min-max)"), the tier whose range holds its value - RePoE's, then the learned table's, no search.
    /// CLAUDE-CHOICE(no-range-floor): a line whose tier is known but whose range the copy did not show gets its tier's range (RePoE's, else the learned
    /// table's), so its "this tier or better" floor is the tier's least roll rather than 90% of its own value. Returns how many copied lines (a merged line's parts each) got a tier;
    /// `how` (when given) says for each line how its tier was found, or "not found".
    /// </summary>
    public static async Task<int> ResolveTiersAsync(TradeItem item, Engine e, CancellationToken ct, IDictionary<ItemMod, string>? how = null)
    {
        var itemClass = e.ClassOf(item);
        var category = itemClass != null ? e.CategoryFor(itemClass) : null;
        var scope = itemClass != null ? e.TierScope(itemClass) : null;
        var tags = e.Names.Tags(item.BaseType);
        var typeFilters = category != null ? new JsonObject { ["category"] = new JsonObject { ["option"] = category } } : null;
        var resolved = 0;
        // Set when a learning search could not reach the site: the item's other lines make no more searches (each would wait on the guard and fail).
        var siteDown = false;
        foreach (var mod in item.Mods)
        {
            // A line no trade stat matched (release day): a plain copy's gets the tier an earlier advanced copy recorded for it (new-line-learned-tier,
            // LearnedItems.LearnedTier) - shown only, never searched.
            if (mod.StatId is null && mod.Tiers is [{ Number: 0 } t0] && mod.Value is { } unknownValue && itemClass != null
                && e.Learned.LearnedTier(mod.Text, mod.Kind, itemClass, unknownValue) is { } learnedTier)
            {
                mod.Tiers[0] = t0 with { Number = learnedTier, Tier = Side(t0.Tier) + learnedTier.ToString(CultureInfo.InvariantCulture) };
                if (how != null) how[mod] = "from an earlier copy (learned-from-copies.json)";
                continue;
            }
            if (mod.StatId is null || mod.Tiers.Count == 0) continue;
            if (mod.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted")) continue;
            // A merged line (MergeLines) has one tier per copied line, each found on its own; a line of one copied line has one.
            var froms = new List<string>();
            for (var k = 0; k < mod.Tiers.Count; k++)
            {
                var t = mod.Tiers[k];
                int? tier = null;
                var from = "";
                if (t.Number > 0)
                {
                    tier = t.Number;
                    from = "the game's (Tier: N)";
                }
                else if (t is { Min: { } min, Max: { } max })
                {
                    // RePoE's table first (no search); else the table learned from listings, learning with one search when it has not seen the range.
                    tier = e.ModTiers != null && tags != null ? e.ModTiers.TierForRange(tags, item.BaseType, mod.StatKey, min, max) : null;
                    from = "its roll range (RePoE)";
                    // A base with no tags (no list knows it yet): the class's ladders (new-base-class-ladders).
                    if (tier is null && tags is null && itemClass != null && await e.TierInClassAsync(itemClass, mod.StatKey, Side(t.Tier), min, max, null, ct) is { } inClass)
                    {
                        tier = inClass.Number;
                        from = "its roll range (RePoE, the class's bases)";
                    }
                    if (tier is null && scope != null && typeFilters != null && !siteDown)
                    {
                        var searchId = e.Stats.HasId("explicit." + mod.StatKey) ? "explicit." + mod.StatKey : mod.StatId;
                        try { tier = await e.Tiers.TierForRangeAsync(e, scope, typeFilters, searchId, min, max, ct); }
                        catch (TradeException ex) { Log.Warn($"Tier of \"{mod.Text}\" not found: {ex.Message}"); }
                        // CLAUDE-CHOICE(tier-lookup-failure-not-fatal): a network failure or a timeout (not his own cancel) is treated like a refused
                        // search - this line's tier is "not found" and the check goes on | IMPLIES: on a launch-day site that times out, a check is priced
                        // with fewer tiers rather than shown as an error.
                        // CLAUDE-CHOICE(site-down-one-try): after one such failure the item's other lines make no learning search | IMPLIES: an
                        // unreachable site costs a check one failed request, not one per line (each paced by the guard).
                        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
                        {
                            siteDown = true;
                            Log.Warn($"Tier of \"{mod.Text}\" not found: the trade site could not be reached ({ex.Message}); the item's other lines are not looked up");
                        }
                        from = "its roll range (learned from listings)";
                    }
                }
                // CLAUDE-CHOICE(merged-no-value-tier): a merged line's part with neither the game's tier nor a range is not looked up by value - the line's
                // value is the parts' sum, not the part's own (an advanced copy, the only one merged, names each mod's tier anyway).
                else if (mod.Tiers.Count == 1 && mod.Value is { } value)
                {
                    tier = e.ModTiers != null && tags != null ? e.ModTiers.TierForValue(tags, item.BaseType, mod.StatKey, value) : null;
                    from = "its value, in RePoE's ranges (no range in the copy)";
                    if (tier is null && tags is null && itemClass != null && await e.TierInClassAsync(itemClass, mod.StatKey, Side(t.Tier), null, null, value, ct) is { } inClass)
                    {
                        tier = inClass.Number;
                        from = "its value, in RePoE's ranges for the class's bases (no range in the copy)";
                    }
                    if (tier is null && scope != null)
                    {
                        tier = e.Tiers.TierForValue(scope, mod.StatKey, value);
                        from = "its value, in the ranges learned from listings (no range in the copy)";
                    }
                }
                if (tier is not { } n)
                {
                    froms.Add("not found");
                    continue;
                }
                double? lo = t.Min, hi = t.Max;
                if (lo is null || hi is null)
                {
                    if (e.ModTiers != null && tags != null && e.ModTiers.TierNumbered(tags, item.BaseType, mod.StatKey, n) is { } known)
                        (lo, hi) = (known.Min, known.Max);
                    else if (tags is null && itemClass != null && (await e.OneLineLaddersAsync(itemClass, "", mod.StatKey, ct)) is { Count: > 0 } ladders
                             && (Side(t.Tier) switch { "P" => ladders.GetValueOrDefault("prefix"), "S" => ladders.GetValueOrDefault("suffix"), _ => null })?
                                 .FirstOrDefault(x => x.Number == n) is { } classTier)
                        (lo, hi) = (classTier.Min, classTier.Max);
                    else if (scope != null && e.Tiers.Known(scope, mod.StatKey)?.GetValueOrDefault(n) is { Length: >= 2 } learned)
                        (lo, hi) = (learned[0], learned[1]);
                }
                mod.Tiers[k] = t with { Number = n, Tier = Side(t.Tier) + n.ToString(CultureInfo.InvariantCulture), Min = lo, Max = hi };
                froms.Add(from);
                resolved++;
            }
            if (how != null) how[mod] = froms.Count == 1 ? froms[0] : string.Join("; ", froms.Select((f, k) => $"part {k + 1}: {f}"));
        }
        return resolved;
    }
}
