using System.Globalization;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Overlay;

/// <summary>Where a roll sits inside its own tier's range: the bottom, middle or top third (None when it has no number or no range to judge by).</summary>
public enum RollPlace { None, Low, Mid, High }

/// <summary>Judged: the tier was found. Unknown: a prefix or suffix whose tier was not found (Reason says why). NotJudged: a line the tier table does not
/// cover (an implicit, a rune's line, an enchant or a corruption) - listed only.</summary>
public enum TierStatus { Judged, Unknown, NotJudged }

/// <summary>One line of a modifier as copied, with its tier's range on this base ("155-169"; "16-24 to 28-42" for a two-number line; "-" when unknown).</summary>
public sealed record TierCheckLine(string Text, string TierRange);

/// <summary>
/// One modifier of the item (one line, or a hybrid's lines together) and its verdict: its tier (T1 = the best), the best tier any item of this base can
/// have at this item level, how far below that it is, where its roll sits in its tier, and the item level its own tier needs.
/// </summary>
public sealed record TierCheckMod
{
    /// <summary>explicit, fractured, desecrated, crafted, implicit, rune, enchant - the copied line's kind.</summary>
    public string Kind { get; init; } = "";
    /// <summary>"prefix" or "suffix": the copy's own word, else the side of the table's modifier the line was matched to; "" when neither says.</summary>
    public string Generation { get; init; } = "";
    /// <summary>The modifier's name: the copy's (advanced copy), else the matched tier's ("Tyrannical"); "" when unknown.</summary>
    public string Name { get; init; } = "";
    public IReadOnlyList<TierCheckLine> Lines { get; init; } = [];
    public TierStatus Status { get; init; }
    /// <summary>Why the tier is unknown or the line is not judged; for a judged line, anything odd about it (empty when nothing is).</summary>
    public string Reason { get; init; } = "";
    /// <summary>How the tier was found: "the game's (Tier: N)", "its roll range", "its value (no range in the copy)".</summary>
    public string How { get; init; } = "";
    public int? Tier { get; init; }
    /// <summary>How many tiers the modifier has on this base (any item level).</summary>
    public int TierCount { get; init; }
    /// <summary>The item level the line's own tier needs.</summary>
    public int? TierLevel { get; init; }
    /// <summary>The best tier any item of this base can have at this item level; null when the item level is not known.</summary>
    public int? BestTier { get; init; }
    /// <summary>How many tiers below that best the line is (0 = the best it could have dropped).</summary>
    public int? Below => Tier is { } t && BestTier is { } b ? t - b : null;
    public RollPlace Roll { get; init; }
}

/// <summary>The item as the check read it, and one verdict per modifier in the copy's order.</summary>
public sealed record TierCheckResult(string BaseType, string ItemClass, int ItemLevel, bool Advanced, IReadOnlyList<TierCheckMod> Mods)
{
    /// <summary>Anything that kept the whole item from being judged ("RePoE's mod table is not loaded"), or how it was judged when its base is new to
    /// the app's lists (against its class's modifiers); empty when neither.</summary>
    public string Note { get; init; } = "";
}

/// <summary>
/// The tier check behind the in-game overlay (Dillon 12-06 09:30: "it takes a look at the item's eye level [item level] ... and then it determines like
/// how good of a tier is this, like is this like the best it could have dropped, like where is it? And then the second thing was I actually don't care
/// too much about this, but if it could just have an icon that indicates if it's like a low roll, mid roll, or high roll sort of thing."). Logic only:
/// no window, no key hook. A copied item in (CopiedItemParser), one verdict per modifier out; a line whose tier cannot be found is listed with the
/// reason, never an exception.
/// The lines' trade stats come from CopiedItemReader.ToTradeItem (the price check's own reading); the tiers from RePoE's table the price check uses
/// (ModTiers), through its catalogue of families per base (ModTiers.FamiliesFor): every tier there already rolls on the base by its spawn weights.
/// CLAUDE-CHOICE(tier-table-families): the catalogue's families (FamiliesFor), not the one-line ladders ResolveTiersAsync reads (TiersFor/TierForRange)
/// | IMPLIES: a hybrid is judged on its own ladder, and a stat that rolls on both sides (rarity on rings) is judged on the side the copy names - the
/// one-line ladders hold no hybrid and keep one side per stat. No trade search is made (ResolveTiersAsync's learned table can search): a line RePoE's
/// table does not have is "tier unknown".
/// </summary>
public static class TierCheck
{
    const double Near = 0.01;

    public static TierCheckResult Check(CopiedItem copied, Engine e)
    {
        // The engine's lookups are set by StartAsync; before it has finished every line is listed as unknown.
        if (e.Names is null || e.Stats is null)
            return new TierCheckResult(copied.BaseType, copied.ItemClass, copied.ItemLevel, copied.IsAdvanced,
                copied.Mods.Select(m => Unknown(m, "", "the app's data (item names, trade stats) is not loaded yet")).ToList()) { Note = "the app's data is not loaded yet" };

        var read = CopiedItemReader.ToTradeItem(copied, e);
        var item = read.Item;
        // Each copied line's trade stat, as the price check reads it (no merging: one trade line per copied line).
        var statOf = new Dictionary<CopiedLine, string?>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < item.Mods.Count && i < read.Parts.Count; i++)
            foreach (var part in read.Parts[i]) statOf[part.Line] = item.Mods[i].StatId;

        // Release day (Dillon 12-06 09:48: "I still want everything to function"): the class by the engine's lookup - the base's in the names' layers
        // (game files, RePoE, learned), else the copy's own class mapped to the game's id ("Spears" -> Spear: CopiedItemReader's ItemClass) - not the
        // copy's plural text alone.
        var itemClass = e.ClassOf(item) ?? copied.ItemClass;
        var tags = e.Names.Tags(item.BaseType);
        // A base with no tags (no list knows it yet): its lines are judged against its class's modifiers (Engine.ClassFamilies,
        // CLAUDE-CHOICE(tiercheck-class-families)).
        var classFamilies = e.ModTiers != null && tags is null ? e.ClassFamilies(itemClass) : [];
        var noTable = e.ModTiers is null ? "RePoE's mod table is not loaded"
            : tags is null && classFamilies.Count == 0 ? $"the base \"{item.BaseType}\" is not in RePoE's base list"
            : "";
        IReadOnlyList<ModFamily> families = noTable.Length > 0 ? [] : tags is null ? classFamilies : e.ModTiers!.FamiliesFor(tags, item.BaseType);
        // F9 (the P3 check): what he reads names the class as the game does - the copy's own "Item Class:" text ("Quarterstaves"), else the game's files'
        // name for the id, else the id - never an id ("Warstaff", "TrapTool").
        // CLAUDE-CHOICE(tiercheck-class-name): the result's class (the overlay's heading when the copy has no base, the rare-jewel slot count, the command
        // line's tier-check) is the class's name as the game shows it, not the app's id | IMPLIES: the command line's tier-check reads "Wands" where it read
        // "Wand"; the slot count's "Jewel" test reads "Jewels" alike.
        var className = copied.ItemClass.Length > 0 ? copied.ItemClass : e.Names.GameClassName(itemClass) ?? itemClass;
        // CLAUDE-CHOICE(tiercheck-class-note): a check judged against the class's modifiers says so in its note ("... judged against the modifiers of
        // every base of its class (Spears)") | IMPLIES: the overlay shows that note on a new base's check, where it showed "not in RePoE's base list" and
        // judged nothing.
        var note = noTable.Length > 0 ? noTable
            : tags is null ? (item.BaseType.Length > 0 ? $"the base \"{item.BaseType}\" is new to the app's lists" : $"no known base in \"{copied.TypeLine}\"") +
                             $": judged against the modifiers of every base of its class ({className})"
            : "";
        var magic = copied.Rarity.Equals("Magic", StringComparison.OrdinalIgnoreCase) ? MagicAffixes(copied, item.BaseType) : null;
        // N1 (the P3 re-check): in class mode the plain copy's "may be two modifiers added together" verdict holds as for a known base (plain-copy-summed),
        // worded for the class (tiercheck-class-families' IMPLIES).
        var classMode = noTable.Length == 0 && tags is null;
        var mods = copied.Mods.Select(m => CheckMod(m, statOf, families, noTable, copied.ItemLevel, copied.IsAdvanced, magic, classMode)).ToList();
        return new TierCheckResult(item.BaseType, className, copied.ItemLevel, copied.IsAdvanced, mods) { Note = note };
    }

    static TierCheckMod CheckMod(CopiedMod mod, Dictionary<CopiedLine, string?> statOf, IReadOnlyList<ModFamily> families, string noTable, int itemLevel,
        bool advanced, (string Prefix, string Suffix)? magic, bool classMode = false)
    {
        // CLAUDE-CHOICE(non-affix-not-judged): implicits, runes' lines, enchants and corruptions are listed, not judged - the table the price check uses
        // (RePoE's item and desecrated prefixes and suffixes) has no tiers for them | IMPLIES: a corrupted implicit or a rune line never shows a tier
        // until a table of theirs is used (the game files' Corrupted and Augment groups, GameMods, are not read here).
        if (mod.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted"))
            return Unknown(mod, "", $"{mod.Kind} line: the tier table holds prefixes and suffixes only") with { Status = TierStatus.NotJudged };
        if (mod.Lines.All(l => l.Values.Count == 0) && mod.Kind == "desecrated")
            return Unknown(mod, "", "an unrevealed desecrated modifier");
        if (noTable.Length > 0) return Unknown(mod, "", noTable);
        if (mod.Lines.FirstOrDefault(l => statOf.GetValueOrDefault(l) is null) is { } notStat)
            return Unknown(mod, "", $"\"{notStat.Text}\" is not a stat on the trade site, so RePoE's table has no tier for it");
        var keys = mod.Lines.Select(l => StatKey(statOf[l]!)).ToList();

        // The table's modifiers with these lines: the copy's side when it names one; a desecrated line among the desecrated ones, any other among the
        // regular and hybrid ones.
        // CLAUDE-CHOICE(plain-copy-one-line): a plain copy (no headers) writes each line as a modifier of its own, so its lines are matched only to
        // one-line modifiers, on either side | IMPLIES: a hybrid's line in a plain copy gets a one-line tier when its value fits one, else "tier unknown";
        // the advanced copy (Ctrl+Alt+C) is what judges a hybrid.
        var candidates = new List<(ModFamily Family, int[] Order)>();
        foreach (var f in families)
        {
            if (mod.Kind == "desecrated" ? f.Kind != ModKinds.Desecrated : f.Kind is not (ModKinds.Regular or ModKinds.Hybrid)) continue;
            if (mod.Generation.Length > 0 && f.Generation != mod.Generation) continue;
            if (Order(f, keys) is { } order) candidates.Add((f, order));
        }
        var side = mod.Generation.Length > 0 ? mod.Generation + " " : "";
        if (candidates.Count == 0)
            return Unknown(mod, "", $"no {side}modifier of this base with {(mod.Lines.Count > 1 ? "these lines" : "this line")} in RePoE's table");

        ModFamily family;
        int[] lineOrder;
        FamilyTier tier;
        string how, note = "";
        var outOfStep = false;
        // CLAUDE-CHOICE(game-tier-first): the game's own "(Tier: N)" names the tier, as ResolveTiersAsync takes it first; when the copy's numbers do not fit
        // the table's tier N the verdict stays tier N with a note | IMPLIES: a table out of step with the game shows the game's tier and says so.
        if (mod.GameTier is int n && n > 0)
        {
            var withN = candidates.Where(c => c.Family.Tiers.Any(t => t.Number == n)).ToList();
            if (withN.Count == 0)
                return Unknown(mod, "", $"the game's Tier {n}, but RePoE's table has {candidates[0].Family.Tiers.Count} tiers of it on this base");
            (family, lineOrder) = withN.FirstOrDefault(c => Fits(c.Family.Tiers.First(t => t.Number == n), mod.Lines, c.Order)) is { Family: not null } fit ? fit : withN[0];
            tier = family.Tiers.First(t => t.Number == n);
            how = $"the game's (Tier: {n})";
            outOfStep = !Fits(tier, mod.Lines, lineOrder);
            if (outOfStep)
                note = $"the copy's numbers are not the table's T{n} ({Range(tier, lineOrder[0])})" +
                       (family.Tiers.FirstOrDefault(t => Fits(t, mod.Lines, lineOrder)) is { } other ? $"; they are its T{other.Number}" : "");
        }
        else
        {
            // CLAUDE-CHOICE(value-tier-overlap): when the value fits two tiers of one modifier, the worse of them (ModTiers.TierForValue's rule, reused
            // here) | IMPLIES: a plain copy's line on a boundary is never counted better than it can be shown to be.
            // CLAUDE-CHOICE(match-within-item-level): without the game's tier, only tiers the item's level allows are matched (all of them when the copy
            // shows no item level) | IMPLIES: rarity 17% on an item level 40 ring is the suffix's T1 (15-18, item level 40), not the prefix's T1 (16-19,
            // item level 47); a roll that fits only a higher tier's range is "tier unknown". (Since finding 1, a plain copy of that ring reads "may be
            // two modifiers added together" when a prefix tier of rarity also rolls at its level - plain-copy-summed below.)
            var fits = candidates
                .Select(c => (c.Family, c.Order, Tier: c.Family.Tiers.Where(t => (itemLevel <= 0 || t.Level <= itemLevel) && Fits(t, mod.Lines, c.Order)).MaxBy(t => t.Number)))
                .Where(x => x.Tier != null).ToList();
            var byRange = mod.Lines.Any(l => l.Ranges.Count > 0);
            // Finding 1: the plain copy writes two modifiers of the same stat as one summed line ("+165 to maximum Life" = a one-line 125 and a hybrid's
            // 40), so its value names no tier when the base rolls the stat in another modifier too.
            // CLAUDE-CHOICE(plain-copy-summed): on a plain copy, when another modifier of the base (a hybrid, or the other side's one-line modifier)
            // with the line's stat can roll at this item level, the line is "tier unknown" with "may be two modifiers added together - use Ctrl+Alt+C",
            // never a clean tier; what the value alone fits is named in the note. A magic item (one prefix and one suffix at most) is flagged only
            // when the affix words of its name name a prefix and a suffix that both have the stat (the second check of 12-06, N1) | IMPLIES: a plain
            // copy of a rare's life, armour, energy shield or rarity line on such a base shows no tier even when it is one modifier (12-06: a plain
            // spear went from 2 of its 4 lines judged to 0); a magic item's lines are judged as before unless its name shows the two could add up;
            // the advanced copy (the live overlay's) is judged as before.
            var withStat = advanced ? [] : WithStat(families, keys, itemLevel);
            if (magic is { } affixes && !MagicCouldSum(withStat, affixes)) withStat = [];
            if (fits.Count == 0)
                return Unknown(mod, "", (byRange ? "its roll range is no tier's in RePoE's table for this base" : "its value is in no tier's range in RePoE's table for this base") +
                                        (withStat.Count < 2 ? "" : $"; {SummedNote(withStat.FirstOrDefault(f => f.Lines.Count > 1) ?? withStat[1], classMode)}"));
            if (fits.Count > 1)
                return Unknown(mod, "", "it fits more than one modifier (" + string.Join(", ", fits.Select(x => $"{x.Family.Generation} T{x.Tier!.Number} {Range(x.Tier, x.Order[0])}")) +
                                        ") and the copy does not say which");
            (family, lineOrder, tier) = (fits[0].Family, fits[0].Order, fits[0].Tier!);
            how = byRange ? "its roll range" : "its value (no range in the copy)";
            if (withStat.FirstOrDefault(f => !ReferenceEquals(f, family)) is { } other)
                return Unknown(mod, how, $"{SummedNote(other, classMode)} (alone its value fits {family.Generation} T{tier.Number}/{family.Tiers.Count} {tier.Name})");
        }

        // The best tier this base can have at this item level: every tier in the family already rolls on the base (FamiliesFor's spawn weights); the
        // lowest-numbered of those whose item level is at most the item's.
        int? best = itemLevel > 0 ? family.Tiers.Where(t => t.Level <= itemLevel).Select(t => (int?)t.Number).Min() : null;
        if (itemLevel <= 0) note = Join(note, "the copy shows no item level");
        else if (best is null) note = Join(note, $"no tier of it needs item level {itemLevel} or less");
        // CLAUDE-CHOICE(hybrid-first-line): a hybrid gets one roll verdict, from its first line as the copy writes it | IMPLIES: a hybrid with a high
        // first line and a low second one shows "high".
        var roll = RollOf(mod.Lines[0], tier, lineOrder[0]);
        return new TierCheckMod
        {
            Kind = mod.Kind,
            Generation = mod.Generation.Length > 0 ? mod.Generation : family.Generation,
            Name = mod.ModName.Length > 0 ? mod.ModName : tier.Name,
            // CLAUDE-CHOICE(out-of-step-range): a line whose numbers are not the table's tier N shows the copy's own range (the game's), when the copy has
            // one | IMPLIES: the range column and the roll then follow the game; the tier number and "best" stay the table's.
            Lines = mod.Lines.Select((l, i) => new TierCheckLine(l.Text, outOfStep && l.Ranges.Count > 0 ? CopyRange(l) : Range(tier, lineOrder[i]))).ToList(),
            Status = TierStatus.Judged,
            Reason = note,
            How = how,
            Tier = tier.Number,
            TierCount = family.Tiers.Count,
            TierLevel = tier.Level,
            BestTier = best,
            Roll = roll,
        };
    }

    static string Join(string a, string b) => a.Length == 0 ? b : a + "; " + b;

    /// <summary>The base's modifiers that can add to one of these stats on this item: the regular, hybrid and desecrated families with a line of one of
    /// the stats and a tier the item level allows (any tier when the copy shows no item level).</summary>
    static List<ModFamily> WithStat(IReadOnlyList<ModFamily> families, IReadOnlyList<string> keys, int itemLevel) =>
        families.Where(f => f.Kind is ModKinds.Regular or ModKinds.Hybrid or ModKinds.Desecrated && f.Lines.Any(l => keys.Contains(l.StatKey)) &&
                            f.Tiers.Any(t => itemLevel <= 0 || t.Level <= itemLevel)).ToList();

    /// <summary>A magic item's affix words: its name line's words before the base (its prefix's name, "" with none) and after it ("of Archaeology",
    /// "" with none); null when the base is not in the line.</summary>
    static (string Prefix, string Suffix)? MagicAffixes(CopiedItem c, string baseType)
    {
        var line = c.Name.Length > 0 ? c.Name : c.TypeLine;
        var at = baseType.Length == 0 ? -1 : line.IndexOf(baseType, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? null : (line[..at].Trim(), line[(at + baseType.Length)..].Trim());
    }

    /// <summary>A magic item's one prefix and one suffix could add up to the line: it has both (by its name), and the prefix's name is a tier of a
    /// prefix with the stat and the suffix's name a tier of a suffix with it.</summary>
    static bool MagicCouldSum(List<ModFamily> withStat, (string Prefix, string Suffix) a)
    {
        bool Names(string side, string word) => word.Length > 0 && withStat.Any(f => f.Generation == side &&
            f.Tiers.Any(t => t.Name.Equals(word, StringComparison.OrdinalIgnoreCase)));
        return Names("prefix", a.Prefix) && Names("suffix", a.Suffix);
    }

    /// <summary>classMode: a new base judged against its class's modifiers - the other modifier is one a base of its class rolls, not one this base is
    /// known to roll (N1, the P3 re-check).</summary>
    static string SummedNote(ModFamily other, bool classMode = false) =>
        $"may be two modifiers added together ({(classMode ? "a base of its class" : "this base")} also rolls {(other.Lines.Count > 1 ? "the hybrid " : "")}{other.Generation} \"{other.Shown}\") - use Ctrl+Alt+C";

    static TierCheckMod Unknown(CopiedMod mod, string how, string reason) => new()
    {
        Kind = mod.Kind,
        Generation = mod.Generation,
        Name = mod.ModName,
        Lines = mod.Lines.Select(l => new TierCheckLine(l.Text, CopyRange(l))).ToList(),
        Status = TierStatus.Unknown,
        Reason = reason,
        How = how,
        Tier = mod.GameTier is > 0 ? mod.GameTier : null,
        // A tier unknown to the table still gets its roll from the copy's own range, when the copy shows one for each number.
        Roll = RollFromCopy(mod.Lines.FirstOrDefault()),
    };

    static string StatKey(string statId) => statId[(statId.IndexOf('.') + 1)..];

    /// <summary>For each of the copy's lines, the index of the family's line of the same trade stat (each used once); null when they are not the same set.</summary>
    static int[]? Order(ModFamily f, IReadOnlyList<string> keys)
    {
        if (f.Lines.Count != keys.Count) return null;
        var order = new int[keys.Count];
        var used = new bool[keys.Count];
        for (var i = 0; i < keys.Count; i++)
        {
            var j = -1;
            for (var k = 0; k < f.Lines.Count; k++)
                if (!used[k] && f.Lines[k].StatKey == keys[i]) { j = k; break; }
            if (j < 0) return null;
            used[j] = true;
            order[i] = j;
        }
        return order;
    }

    /// <summary>A tier line's numbers, each as (lowest, highest) roll in the order written - a fixed number as (n, n) - read through ModTiers.AtRoll and
    /// ItemMod.Values, as Engine.SiteRange reads a tier ("Adds (16-24) to (28-42) Physical Damage" -> (16, 24), (28, 42)).</summary>
    static List<(double Lo, double Hi)> Slots(string tierLine)
    {
        var lo = new ItemMod { Text = ModTiers.AtRoll(tierLine, true) }.Values;
        var hi = new ItemMod { Text = ModTiers.AtRoll(tierLine, false) }.Values;
        if (lo.Count != hi.Count) return [];
        return lo.Zip(hi, (a, b) => (Math.Min(a, b), Math.Max(a, b))).ToList();
    }

    /// <summary>
    /// The copy's lines are this tier's: each line's roll ranges (the advanced copy) are the tier's ranges, in order; a line the copy shows without
    /// ranges (the plain copy, or a number the tier does not roll) by its values, each inside the tier's range for it.
    /// </summary>
    static bool Fits(FamilyTier tier, IReadOnlyList<CopiedLine> lines, int[] order)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (order[i] >= tier.Lines.Count) return false;
            var slots = Slots(tier.Lines[order[i]]);
            var line = lines[i];
            var ranged = slots.Where(s => Math.Abs(s.Hi - s.Lo) >= Near).ToList();
            if (line.Ranges.Count > 0 && line.Ranges.Count == ranged.Count)
            {
                for (var k = 0; k < ranged.Count; k++)
                    if (Math.Abs(line.Ranges[k].Min - ranged[k].Lo) >= Near || Math.Abs(line.Ranges[k].Max - ranged[k].Hi) >= Near) return false;
                continue;
            }
            if (line.Values.Count == 0 || line.Values.Count != slots.Count) return false;
            for (var k = 0; k < slots.Count; k++)
                if (line.Values[k] < slots[k].Lo - Near || line.Values[k] > slots[k].Hi + Near) return false;
        }
        return true;
    }

    /// <summary>A tier line's range as shown in the check: "155-169", "16-24 to 28-42", a fixed number alone.</summary>
    static string Range(FamilyTier tier, int lineIndex)
    {
        if (lineIndex >= tier.Lines.Count) return "-";
        var slots = Slots(tier.Lines[lineIndex]);
        return slots.Count == 0 ? "-" : string.Join(" to ", slots.Select(s => Math.Abs(s.Hi - s.Lo) < Near ? Num(s.Lo) : $"{Num(s.Lo)}-{Num(s.Hi)}"));
    }

    static string CopyRange(CopiedLine l) => l.Ranges.Count == 0 ? "-" : string.Join(" to ", l.Ranges.Select(r => r.Min == r.Max ? Num(r.Min) : $"{Num(r.Min)}-{Num(r.Max)}"));

    static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Where the line's roll sits in its tier: by the copy's own ranges when it shows one for each number (the game's numbers), else by the table's tier.
    /// CLAUDE-CHOICE(roll-thirds): the tier's range in thirds - the bottom third low, the middle mid, the top third high; a tier of one fixed value is high
    /// | IMPLIES: a tier of four values (15-18) reads 15 low, 16 mid, 17 and 18 high.
    /// CLAUDE-CHOICE(roll-two-numbers): a line of two numbers ("Adds 20 to 41") by their average against the average of their ranges, as the trade site
    /// counts it | IMPLIES: a low first number and a high second can read mid.
    /// CLAUDE-CHOICE(roll-bigger-is-higher): the bigger number is the higher roll on every line ("reduced" lines too) | IMPLIES: a line where a smaller
    /// number is better would read the wrong way round (none known among the prefixes and suffixes).
    /// </summary>
    static RollPlace RollOf(CopiedLine line, FamilyTier tier, int lineIndex)
    {
        if (RollFromCopy(line) is var fromCopy and not RollPlace.None) return fromCopy;
        if (line.Values.Count == 0 || lineIndex >= tier.Lines.Count) return RollPlace.None;
        var slots = Slots(tier.Lines[lineIndex]);
        if (slots.Count != line.Values.Count) return RollPlace.None;
        return Place(line.Values.Average(), slots.Average(s => s.Lo), slots.Average(s => s.Hi));
    }

    static RollPlace RollFromCopy(CopiedLine? line)
    {
        if (line is null || line.Values.Count == 0 || line.Ranges.Count != line.Values.Count) return RollPlace.None;
        return Place(line.Values.Average(), line.Ranges.Average(r => r.Min), line.Ranges.Average(r => r.Max));
    }

    static RollPlace Place(double value, double lo, double hi)
    {
        if (hi - lo < 1e-9) return RollPlace.High;
        var p = (value - lo) / (hi - lo);
        return p < 1.0 / 3 ? RollPlace.Low : p < 2.0 / 3 ? RollPlace.Mid : RollPlace.High;
    }
}
