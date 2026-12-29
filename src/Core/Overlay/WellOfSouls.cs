using System.Globalization;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.Overlay;

/// <summary>
/// One modifier an option of the Well of Souls was matched to, in one item class: the family, the tier whose ranges hold the option's numbers, and for
/// each of the option's lines the family's line it is (Order[i]: the option's line i is the family's line Order[i]).
/// </summary>
public sealed record WellFit(string ItemClass, string ClassName, ModFamily Family, FamilyTier Tier, IReadOnlyList<int> Order)
{
    /// <summary>The tier's ranges in the option's line order: "16&#8211;20 to 25&#8211;31"; a hybrid's lines joined by " / ".</summary>
    public string Range => string.Join(" / ", Order.Select(j => WellOfSouls.RangeOf(Tier, j)));

    /// <summary>"T2 of 9 &#183; 16&#8211;20 to 25&#8211;31".</summary>
    public string Label => $"T{Tier.Number} of {Family.Tiers.Count} \u00B7 {Range}";
}

/// <summary>One option read under the Well of Souls' title: its lines as read, where it is (the reader's dots; 0 when read from text alone) and every
/// modifier it was matched to, one per item class (more when a class rolls it on both sides). No fits: read but matched to nothing.</summary>
public sealed record WellOption(IReadOnlyList<string> Lines, double Top, double Bottom, double Right, IReadOnlyList<WellFit> Fits)
{
    public double CenterY => (Top + Bottom) / 2;
}

/// <summary>The options as shown: each with the fits of the classes kept (WellOfSouls.Narrow), the classes kept, and how they were picked.</summary>
public sealed record WellRead(IReadOnlyList<WellOption> Options, IReadOnlyList<string> ClassNames, bool FromLastCopy, bool AllInOneClass)
{
    public static readonly WellRead None = new([], [], false, false);
}

/// <summary>
/// The desecration tiers overlay's matching. Dillon 12-29 ~05:45 UTC: "I would love to get like a feature as well to do an overlay for what
/// tier desecrations are. Like, for example, here, knowing what tier these are so I don't have to go look them up would be great." - with a picture of the
/// game's "The Well of Souls" window (the item in the middle, three options under it, a Confirm button). Logic only: no window, no screen. The overlay
/// reads the screen (WellWatch) and gives the lines here; the command line's well-check gives made-up lines.
/// How: an option's text with its numbers taken out (letters only, lower case - small caps and stray spaces read alike) is matched to the modifier lines
/// of RePoE's catalogue (ModTiers' families, as the Alt overlay's tier check reads them - TierCheck); a hybrid option (two or three lines read close
/// together) to a modifier whose lines are all of its lines; the tier is the one whose ranges hold the option's numbers.
/// CLAUDE-CHOICE(well-tiers-repoe-catalogue): the tiers are the catalogue's (ModTiers.FamiliesFor over a class's bases, Engine.ClassFamilies - the tier
/// check's table for a base no list knows), not the game files' table (game-mods.json, the Compendium's) | IMPLIES: the tier numbers are the ones the Alt
/// overlay shows on a copied item of that class; a modifier only the game's files have (a new league's, before RePoE has it) is "not found".
/// CLAUDE-CHOICE(well-pools-regular-and-desecrated): an option is matched among the class's regular, hybrid and desecrated families (the bones' Abyssal
/// modifiers) together | IMPLIES: the three options of his picture are found (they are regular modifiers: none of RePoE's 470 desecrated-domain mods
/// has their lines, VERIFIED 12-29); an option the class rolls as a regular and a desecrated modifier both shows both.
/// CLAUDE-CHOICE(well-item-level-ignored): the item level is not used - the tier is named with its range, as the brief's point 5 says (a revealed
/// option's tier does not change with the item level) | IMPLIES: no "best tier at this item level" here, unlike the Alt overlay.
/// </summary>
public sealed partial class WellOfSouls
{
    /// <summary>The window's title as the game writes it.</summary>
    public const string Title = "The Well of Souls";

    /// <summary>
    /// CLAUDE-CHOICE(well-fuzzy-0.85): a line read that is no modifier line's letters exactly is matched to the closest one when they are 85% alike or
    /// more (LogbookRumours.Alike: letters changed over the longer one's length) | IMPLIES: one or two letters misread in a line of twenty still match;
    /// "to maximum Mana" never matches "to maximum Life" (69% alike).
    /// </summary>
    public const double FuzzyAt = 0.85;

    readonly Engine _e;
    readonly object _gate = new();
    ModTiers? _builtFor;
    PoolSet? _classes;
    (string Base, PoolSet Set)? _base;

    public WellOfSouls(Engine e) => _e = e;

    /// <summary>A line read is the window's title: its letters hold "wellofsouls", or are 80% alike "thewellofsouls" (small caps, a letter misread).</summary>
    public static bool IsTitle(string text)
    {
        var l = LogbookRumours.Letters(text);
        return l.Contains("wellofsouls", StringComparison.Ordinal) || LogbookRumours.Alike(l, "thewellofsouls") >= 0.8 || LogbookRumours.Alike(l, "wellofsouls") >= 0.8;
    }

    /// <summary>The title among the lines read (the topmost when two are), or null when the window is not in them.</summary>
    public static OcrTextLine? FindTitle(IReadOnlyList<OcrTextLine> lines) => lines.Where(l => IsTitle(l.Text)).OrderBy(l => l.Y).FirstOrDefault();

    /// <summary>
    /// The part of the game's picture under the title where the options are, in the picture's dots (clamped to it).
    /// CLAUDE-CHOICE(well-options-region): from the title's bottom down 75% of the game's height, and across the title's middle half the larger of three
    /// title widths and a quarter of the game's height each way | IMPLIES: the options are looked for in a band about the window's width under its
    /// title - HYPOTHESIS that the window is no wider than that (his picture showed the window, not where it stands on his screen); a line of chat or a
    /// tooltip in that band is read too and dropped unless it is a modifier line.
    /// </summary>
    public static (int X, int Y, int W, int H) OptionsRegion(OcrTextLine title, int width, int height)
    {
        var half = Math.Max(3 * title.W, 0.25 * height);
        var x0 = (int)Math.Max(0, Math.Floor(title.CenterX - half));
        var x1 = (int)Math.Min(width, Math.Ceiling(title.CenterX + half));
        var y0 = (int)Math.Max(0, Math.Floor(title.Bottom));
        var y1 = (int)Math.Min(height, Math.Ceiling(title.Bottom + 0.75 * height));
        return (x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    /// <summary>
    /// The lines that can be options: under the title, inside OptionsRegion's band, above the Confirm button when it is read, top to bottom.
    /// CLAUDE-CHOICE(well-stop-at-confirm): a line whose letters are "confirm" ends the options | IMPLIES: what is under the button (chat, the
    /// inventory) is never matched when the button is read.
    /// </summary>
    public static IReadOnlyList<OcrTextLine> OptionLines(IReadOnlyList<OcrTextLine> lines, OcrTextLine title, int width, int height)
    {
        var (x, y, w, h) = OptionsRegion(title, width, height);
        var kept = new List<OcrTextLine>();
        foreach (var l in lines.Where(l => l.Y >= title.Bottom - 1 && !ReferenceEquals(l, title) && !IsTitle(l.Text)).OrderBy(l => l.Y))
        {
            if (LogbookRumours.Letters(l.Text) == "confirm") break;
            if (l.CenterX < x || l.CenterX > x + w || l.Y > y + h) continue;
            kept.Add(l);
        }
        return kept;
    }

    /// <summary>
    /// CLAUDE-CHOICE(well-two-reads): a look reads the whole game's picture at 0.75 of its size to find the title, then, when it is there, the band
    /// under it (OptionsRegion) at full size for the options | IMPLIES: a look away from the window is one read (as the Logbook overlay's whole read at
    /// 0.75, RumourWatch.SmallerBy); on the window two, the options read at the screen's own size. HYPOTHESIS that the title reads at 0.75 (the Logbook
    /// check of 12-27 read 20 px words there).
    /// </summary>
    public const double WholeBy = 0.75;

    /// <summary>What one look at the game's picture saw: the title (null: the window is not up), the lines kept as options' lines, and the options.</summary>
    public sealed record Look(OcrTextLine? Title, IReadOnlyList<OcrTextLine> OptionLines, WellRead Read, bool Failed)
    {
        public bool Seen => Title is not null;
    }

    /// <summary>
    /// One look at the game's picture with a reader of lines (WindowsOcrLines.ReadLines): the title found in the whole picture read smaller, then the band
    /// under it read at full size and matched. blank: a part of the picture painted black first (the panel's own place, so its words are never read as
    /// the game's) - the picture is changed. Lines are in the picture's dots.
    /// </summary>
    public Look LookAt(GrayImage whole, Func<GrayImage, IReadOnlyList<OcrTextLine>?> read, (int X, int Y, int W, int H)? blank = null,
        string? preferClass = null, string? preferBase = null)
    {
        if (blank is { } b) Blank(whole, b);
        var small = read(whole.Scaled(WholeBy));
        if (small is null) return new Look(null, [], WellRead.None, true);
        var lines = small.Select(l => l.Moved(0, 0, 1 / WholeBy)).ToList();
        if (FindTitle(lines) is not { } title) return new Look(null, [], WellRead.None, false);
        var (x, y, w, h) = OptionsRegion(title, whole.Width, whole.Height);
        var part = PoE2PriceTool.CastleWar.CastleSight.CutRect(whole, x, y, w, h);
        var near = part is null ? null : read(part)?.Select(l => l.Moved(x, y)).ToList();
        var options = OptionLines(near ?? lines, title, whole.Width, whole.Height);
        return new Look(title, options, Read(options, preferClass, preferBase), false);
    }

    static void Blank(GrayImage image, (int X, int Y, int W, int H) r)
    {
        int x0 = Math.Max(0, r.X), y0 = Math.Max(0, r.Y), x1 = Math.Min(image.Width, r.X + r.W), y1 = Math.Min(image.Height, r.Y + r.H);
        for (var y = y0; y < y1; y++) Array.Clear(image.Pixels, y * image.Width + x0, Math.Max(0, x1 - x0));
    }

    /// <summary>Lines read under the title into options and matched, then narrowed (Narrow). preferClass / preferBase: the last copied item's, when recent.</summary>
    public WellRead Read(IReadOnlyList<OcrTextLine> lines, string? preferClass = null, string? preferBase = null)
    {
        var set = Classes();
        return set is null ? WellRead.None : Narrow(Group(lines, set), set, preferClass, preferBase);
    }

    /// <summary>Options given whole (each its lines, as the command line's check gives them) matched and narrowed.</summary>
    public WellRead ReadOptions(IReadOnlyList<IReadOnlyList<string>> options, string? preferClass = null, string? preferBase = null)
    {
        var set = Classes();
        if (set is null) return WellRead.None;
        return Narrow(options.Select(o => new WellOption(o, 0, 0, 0, FitsFor(o, set))).ToList(), set, preferClass, preferBase);
    }

    /// <summary>
    /// The lines into options, top to bottom: two or three lines read close together that are all the lines of one hybrid modifier (with a tier that holds
    /// their numbers) are one option; else a line alone; else a line and the next read as one line (an option written over two lines). A line that
    /// matches no modifier is left out.
    /// CLAUDE-CHOICE(well-hybrid-close): lines are "close" when the gap between them is at most 1.5 times their height | IMPLIES: a hybrid's two lines are
    /// one option and two one-line options in boxes of their own are two. VERIFIED on his 12-29 picture of the window, read by Windows' reader through
    /// well-check: lines 18-19 dots high, the hybrid's two lines 11 apart (0.6 of their height - the first reading's "at most 0.6" split them into two
    /// one-line options, "22% increased Armour" T7 and "+21 to maximum Life" T8), the options 74-76 apart (4 times); lines close enough are still one
    /// option only when together they are one hybrid modifier's lines with a tier that holds their numbers.
    /// CLAUDE-CHOICE(well-one-line-one-line-mods): an option of one line is matched to one-line modifiers only | IMPLIES: "+21 to maximum Life" alone is a
    /// life tier, never a hybrid's line, as the Alt overlay's plain-copy-one-line.
    /// CLAUDE-CHOICE(well-unmatched-dropped): a line under the title that matches no modifier is not shown (the item's name, the window's words) |
    /// IMPLIES: an option Windows misreads past FuzzyAt shows no tier, and the panel has one row fewer.
    /// </summary>
    List<WellOption> Group(IReadOnlyList<OcrTextLine> lines, PoolSet set)
    {
        var sorted = lines.OrderBy(l => l.Y).ToList();
        var options = new List<WellOption>();
        var i = 0;
        while (i < sorted.Count)
        {
            WellOption? took = null;
            var used = 1;
            for (var k = 3; k >= 2 && took is null; k--)
            {
                if (i + k > sorted.Count || !Close(sorted, i, k)) continue;
                var part = sorted.GetRange(i, k);
                var fits = FitsFor(part.Select(l => l.Text).ToList(), set);
                if (fits.Count > 0) (took, used) = (Option(part, part.Select(l => l.Text).ToList(), fits), k);
            }
            if (took is null)
            {
                var fits = FitsFor([sorted[i].Text], set);
                if (fits.Count > 0) took = Option([sorted[i]], [sorted[i].Text], fits);
            }
            if (took is null && i + 1 < sorted.Count && Close(sorted, i, 2))
            {
                var joined = sorted[i].Text + " " + sorted[i + 1].Text;
                var fits = FitsFor([joined], set);
                if (fits.Count > 0) (took, used) = (Option(sorted.GetRange(i, 2), [joined], fits), 2);
            }
            if (took is not null) options.Add(took);
            i += used;
        }
        return options;
    }

    static WellOption Option(List<OcrTextLine> part, IReadOnlyList<string> texts, IReadOnlyList<WellFit> fits) =>
        new(texts, part.Min(l => l.Y), part.Max(l => l.Bottom), part.Max(l => l.Right), fits);

    static bool Close(List<OcrTextLine> lines, int from, int count)
    {
        for (var j = from; j + 1 < from + count; j++)
        {
            var (a, b) = (lines[j], lines[j + 1]);
            if (b.Y - a.Bottom > 1.5 * Math.Max(1, (a.H + b.H) / 2)) return false;
        }
        return true;
    }

    /// <summary>
    /// The options with the classes kept.
    /// CLAUDE-CHOICE(well-class-candidates): the classes kept are those whose pools hold every option read (the item's class is one of them); when the
    /// last copied item (Ctrl+C, the last 10 minutes) is of one of them, that class alone, on its own base's modifiers when the base is known; when no one
    /// class holds them all (a misread option), each option keeps its own classes | IMPLIES: with his three options only gloves are kept (12-29, RePoE's
    /// data re-counted outside the app: cold damage to attacks rolls on gloves, rings and quivers, the armour and life hybrid on gloves, helmets and body
    /// armours - HYPOTHESIS in the app until well-check prints it), and a copy of a ring an hour before changes nothing.
    /// </summary>
    WellRead Narrow(List<WellOption> options, PoolSet set, string? preferClass, string? preferBase)
    {
        var found = options.Where(o => o.Fits.Count > 0).ToList();
        if (found.Count == 0) return new WellRead(options, [], false, false);
        var common = found.Select(o => o.Fits.Select(f => f.ItemClass).ToHashSet(StringComparer.OrdinalIgnoreCase))
            .Aggregate((a, b) => { a.IntersectWith(b); return a; });
        var all = common.Count > 0;
        if (preferClass is { Length: > 0 } && all && common.Contains(preferClass))
        {
            var baseSet = preferBase is { Length: > 0 } ? BaseSet(preferBase, preferClass) : null;
            var kept = options.Select(o =>
            {
                var own = o.Fits.Where(f => f.ItemClass.Equals(preferClass, StringComparison.OrdinalIgnoreCase)).ToList();
                // CLAUDE-CHOICE(well-last-copy-base): the last copy's base's own families (FamiliesFor) number the tiers, as the Alt overlay numbers them on
                // that base, when the base rolls the option; else the class's | IMPLIES: a base that rolls fewer tiers of a modifier than its class shows its
                // own count ("T2 of 8").
                var onBase = baseSet is null || own.Count == 0 ? [] : FitsFor(o.Lines, baseSet);
                return o with { Fits = onBase.Count > 0 ? onBase : own };
            }).ToList();
            return new WellRead(kept, [ClassName(preferClass)], true, all);
        }
        if (!all) return new WellRead(options, [], false, false);
        var names = set.Pools.Where(p => common.Contains(p.Class)).Select(p => p.Name).ToList();
        return new WellRead(options.Select(o => o with { Fits = o.Fits.Where(f => common.Contains(f.ItemClass)).ToList() }).ToList(), names, false, true);
    }

    /// <summary>
    /// What the panel shows for an option: one label when every class kept gives it the same tier and range ("T2 of 9 &#183; 16&#8211;20 to 25&#8211;31"),
    /// else each class's tier where they differ ("T2 Gloves &#183; T3 Rings"); "not found" when it matched nothing.
    /// CLAUDE-CHOICE(well-differ-four): at most four classes are named, then "+N more" | IMPLIES: an option many classes roll at different tiers reads
    /// as a short line, not every class.
    /// </summary>
    public static string Describe(WellOption o)
    {
        if (o.Fits.Count == 0) return "not found";
        var labels = o.Fits.Select(f => f.Label).Distinct().ToList();
        if (labels.Count == 1) return labels[0];
        var parts = o.Fits.GroupBy(f => f.ItemClass, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.Select(f => $"T{f.Tier.Number} {f.ClassName}{(g.Count() > 1 ? " " + f.Family.Generation : "")}")).Distinct().ToList();
        return parts.Count <= 4 ? string.Join(" \u00B7 ", parts) : string.Join(" \u00B7 ", parts.Take(4)) + $" \u00B7 +{parts.Count - 4} more";
    }

    /// <summary>The panel's heading: the class (or classes) the tiers are of.</summary>
    public static string Caption(WellRead r) =>
        r.Options.All(o => o.Fits.Count == 0) ? "Desecration tiers"
        : r.FromLastCopy ? $"{r.ClassNames.FirstOrDefault()} (your last copy)"
        : !r.AllInOneClass ? "No one item class rolls all of these"
        : r.ClassNames.Count <= 3 ? string.Join(", ", r.ClassNames)
        : string.Join(", ", r.ClassNames.Take(3)) + $" +{r.ClassNames.Count - 3} more";

    // ===== The pools: each class's families (and the last copy's base's), indexed by each line's letters =====

    sealed record Pool(string Class, string Name, IReadOnlyList<ModFamily> Families);

    /// <summary>The pools and, for each modifier line's letters, the families (and their pool) that have that line.</summary>
    sealed class PoolSet
    {
        public List<Pool> Pools { get; } = [];
        public Dictionary<string, List<(int Pool, ModFamily Family)>> ByLetters { get; } = new(StringComparer.Ordinal);
        public Dictionary<ModFamily, string[]> LettersOf { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<string, IReadOnlyList<string>> Near { get; } = new(StringComparer.Ordinal);

        public void Add(Pool pool)
        {
            var at = Pools.Count;
            Pools.Add(pool);
            foreach (var f in pool.Families)
            {
                if (f.Kind is not (ModKinds.Regular or ModKinds.Hybrid or ModKinds.Desecrated) || f.Tiers.Count == 0) continue;
                if (!LettersOf.TryGetValue(f, out var letters))
                    LettersOf[f] = letters = f.Tiers[0].Lines.Select(LogbookRumours.Letters).ToArray();
                foreach (var key in letters.Distinct())
                {
                    if (!ByLetters.TryGetValue(key, out var list)) ByLetters[key] = list = [];
                    list.Add((at, f));
                }
            }
        }
    }

    /// <summary>Every class's pool (the classes RePoE's equipment list offers: EquipmentBases), built once per mod table; null before it is loaded.</summary>
    PoolSet? Classes()
    {
        lock (_gate)
        {
            if (_e.ModTiers is not { } table || _e.Names is null) return null;
            if (_classes is not null && ReferenceEquals(_builtFor, table)) return _classes;
            var set = new PoolSet();
            foreach (var cls in EquipmentBases.Load().Select(b => b.ItemClass).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.Ordinal))
            {
                var families = _e.ClassFamilies(cls);
                if (families.Count > 0) set.Add(new Pool(cls, ClassName(cls), families));
            }
            (_classes, _builtFor, _base) = (set, table, null);
            return set;
        }
    }

    /// <summary>One base's own pool (its class named as the class's), or null when the base has no tags.</summary>
    PoolSet? BaseSet(string baseName, string cls)
    {
        lock (_gate)
        {
            if (_base is { } had && had.Base.Equals(baseName, StringComparison.OrdinalIgnoreCase)) return had.Set;
            if (_e.ModTiers is not { } table || _e.Names?.Tags(baseName) is not { } tags) return null;
            var set = new PoolSet();
            set.Add(new Pool(cls, ClassName(cls), table.FamiliesFor(tags, baseName)));
            _base = (baseName, set);
            return set;
        }
    }

    string ClassName(string cls) => _e.Names?.GameClassName(cls) ?? cls;

    // ===== One option against a pool set =====

    /// <summary>Every family of every pool whose lines are the option's lines (each once, any order) with the tier that holds its numbers: one per pool
    /// and family. A one-line option against one-line families only.</summary>
    List<WellFit> FitsFor(IReadOnlyList<string> texts, PoolSet set)
    {
        var read = texts.Select(Parse).ToList();
        var fits = new List<WellFit>();
        if (read.Any(r => r.Letters.Length == 0)) return fits;
        var seen = new HashSet<(int, ModFamily)>();
        foreach (var key in Keys(read[0].Letters, set))
            foreach (var (pool, family) in set.ByLetters[key])
            {
                if (family.Lines.Count != read.Count || !seen.Add((pool, family))) continue;
                if (Assign(read, set.LettersOf[family]) is not { } order) continue;
                // CLAUDE-CHOICE(value-tier-overlap), reused from ModTiers.TierForValue: when the numbers fit two tiers, the worse of them.
                var tier = family.Tiers.Where(t => Holds(t, read, order)).MaxBy(t => t.Number);
                if (tier is null) continue;
                var p = set.Pools[pool];
                fits.Add(new WellFit(p.Class, p.Name, family, tier, order));
            }
        return fits;
    }

    /// <summary>The modifier lines' letters a read line's letters are: itself when a line has them exactly, else the closest at FuzzyAt or more (all of
    /// them when several are as close).</summary>
    static IReadOnlyList<string> Keys(string letters, PoolSet set)
    {
        if (set.ByLetters.ContainsKey(letters)) return [letters];
        lock (set.Near)
        {
            if (set.Near.TryGetValue(letters, out var near)) return near;
            var best = 0.0;
            var keys = new List<string>();
            foreach (var key in set.ByLetters.Keys)
            {
                var alike = LogbookRumours.Alike(letters, key);
                if (alike < FuzzyAt || alike < best - 1e-9) continue;
                if (alike > best + 1e-9) keys.Clear();
                best = Math.Max(best, alike);
                keys.Add(key);
            }
            if (set.Near.Count > 2000) set.Near.Clear();
            set.Near[letters] = keys;
            return keys;
        }
    }

    static bool Same(string read, string line) => read == line || LogbookRumours.Alike(read, line) >= FuzzyAt;

    /// <summary>For each read line, the family's line it is (each used once), or null.</summary>
    static int[]? Assign(List<(string Letters, IReadOnlyList<IReadOnlyList<double>> Values)> read, string[] lines)
    {
        var order = new int[read.Count];
        var used = new bool[lines.Length];
        bool Place(int i)
        {
            if (i == read.Count) return true;
            for (var j = 0; j < lines.Length; j++)
            {
                if (used[j] || !Same(read[i].Letters, lines[j])) continue;
                (used[j], order[i]) = (true, j);
                if (Place(i + 1)) return true;
                used[j] = false;
            }
            return false;
        }
        return read.Count == lines.Length && Place(0) ? order : null;
    }

    /// <summary>The tier's ranges hold the read numbers of every line (one way of reading each line's numbers is enough).</summary>
    static bool Holds(FamilyTier tier, List<(string Letters, IReadOnlyList<IReadOnlyList<double>> Values)> read, int[] order)
    {
        for (var i = 0; i < read.Count; i++)
        {
            if (order[i] >= tier.Lines.Count) return false;
            var slots = Slots(tier.Lines[order[i]]);
            if (!read[i].Values.Any(v => v.Count == slots.Count && v.Select((x, k) => x >= slots[k].Lo - 0.01 && x <= slots[k].Hi + 0.01).All(ok => ok))) return false;
        }
        return true;
    }

    /// <summary>A tier line's numbers, each as (lowest, highest) roll in the order written - a fixed number as (n, n) - as TierCheck reads them.</summary>
    static List<(double Lo, double Hi)> Slots(string tierLine)
    {
        var lo = new ItemMod { Text = ModTiers.AtRoll(tierLine, true) }.Values;
        var hi = new ItemMod { Text = ModTiers.AtRoll(tierLine, false) }.Values;
        if (lo.Count != hi.Count) return [];
        return lo.Zip(hi, (a, b) => (Math.Min(a, b), Math.Max(a, b))).ToList();
    }

    /// <summary>A tier line's range as the panel shows it: "155&#8211;169", "16&#8211;20 to 25&#8211;31", a fixed number alone.</summary>
    public static string RangeOf(FamilyTier tier, int lineIndex)
    {
        if (lineIndex >= tier.Lines.Count) return "-";
        var slots = Slots(tier.Lines[lineIndex]);
        return slots.Count == 0 ? "-" : string.Join(" to ", slots.Select(s => Math.Abs(s.Hi - s.Lo) < 0.01 ? Num(s.Lo) : $"{Num(s.Lo)}\u2013{Num(s.Hi)}"));
    }

    static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// A read line's letters (lower case, nothing else) and its numbers: as read, and with digits split by a stray space joined ("1 15" -> 115) - the
    /// tier test takes either. Letters Windows reads for digits inside a number ("1l5", "2O") are digits first.
    /// </summary>
    public static (string Letters, IReadOnlyList<IReadOnlyList<double>> Values) Parse(string text)
    {
        var fixedText = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(DigitsFixed));
        var letters = LogbookRumours.Letters(fixedText);
        var asRead = Numbers(fixedText);
        var joined = Numbers(SplitDigits().Replace(fixedText, "$1$2"));
        IReadOnlyList<IReadOnlyList<double>> values = joined.SequenceEqual(asRead) ? [asRead] : [asRead, joined];
        return (letters, values);
    }

    static List<double> Numbers(string text) => Number().Matches(text).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();

    /// <summary>A word with a digit in it whose other marks are all letters Windows reads for digits: those letters as the digits.</summary>
    static string DigitsFixed(string word)
    {
        if (!word.Any(char.IsAsciiDigit)) return word;
        var core = word.Trim('+', '-', '%', '(', ')', ',', '.');
        if (!core.All(c => char.IsAsciiDigit(c) || c is '.' or 'O' or 'o' or 'I' or 'l' or '|' or 'S' or 's' or 'B')) return word;
        return word.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1').Replace('|', '1').Replace('S', '5').Replace('s', '5').Replace('B', '8');
    }

    [GeneratedRegex(@"-?\d+(?:\.\d+)?")] private static partial Regex Number();
    [GeneratedRegex(@"(\d) (\d)")] private static partial Regex SplitDigits();
}
