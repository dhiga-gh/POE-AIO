using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.GameFiles;

/// <summary>One shown line of a game modifier: its text with each roll as "(a-b)", the game stats it shows, and the trade site's ids and text for it.
/// Note: why the line is marked (no text yet, values not the game's), empty when it is not.</summary>
public sealed record GameLine(string Text, string[] Stats, string[] TradeIds, string TradeText, string Note)
{
    /// <summary>True when the site lists the line only as its "increased" / "more" twin, which counts the game's "reduced" / "less" number as below 0
    /// (reduced-as-site-increased): TradeIds and TradeText are the twin's.</summary>
    public bool Negated { get; init; }
}

/// <summary>
/// Each game modifier's lines as text. The game's tables hold stat ids and numbers only; the words come from what the app already has: RePoE's
/// mods.min.json (data/cache/repoe-mods.min.json, the same file ModTiers reads - its keys are the game's own mod ids) for the line's wording, and the
/// trade site's stat list (data/cache/trade-stats.json) for the line's trade id and text with #, matched the way ModTiers.Catalogue matches them.
/// The numbers are the game's: a line's wording is RePoE's, with each roll put back from the game's own values (RePoE's own mod tells which roll is
/// which stat and by how much it is scaled - per minute shown per second, and so on).
/// A stat no RePoE mod words (the augments' and bonded lines' stats live only in SoulCoreStats, never in the Mods table RePoE lists) takes the game's
/// own words from its stat_descriptions.csd (GameStatTexts). A stat with no text even there is kept, shown as its stat id and marked - never dropped.
/// Read-only: reads the two files from disk, never downloads them (the engine's start does).
/// </summary>
public sealed partial class GameModTexts
{
    sealed record RMod(string Id, bool Item, string[] Lines, string[] Stats, double[] Min, double[] Max)
    {
        public Token[][]? Map;   // per line, its rolls in order; null when a roll could not be tied to a stat
        public bool Mapped;
    }

    /// <summary>A roll in a RePoE line: the stat it shows, scaled by Factor; Abs when the line shows it without its sign ("reduced").</summary>
    readonly record struct Token(int Index, int Length, int Stat, double Factor, bool Abs);

    readonly Dictionary<string, RMod> _byId = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<RMod>> _bySet = new(StringComparer.Ordinal);
    readonly StatIndex? _stats;
    readonly GameStatTexts? _game;

    public int RePoEMods => _byId.Count;
    public bool HasTradeStats => _stats is { Count: > 0 };

    /// <summary>Lines whose numbers were put back from the game's values and came out as RePoE's text (the renderer's own check, today's data).</summary>
    public int RenderChecked { get; private set; }
    public int RenderEqual { get; private set; }

    GameModTexts(StatIndex? stats, GameStatTexts? game) => (_stats, _game) = (stats, game);

    [GeneratedRegex(@"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)|(?<![\w.])(\d+(?:\.\d+)?)(?![\w.])")] private static partial Regex Roll();
    [GeneratedRegex(@"\((-?\d+(?:\.\d+)?)--?(\d+(?:\.\d+)?)\)")] private static partial Regex Range();
    [GeneratedRegex(@"(?<![-\d.])\((\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)\)")] private static partial Regex UnsignedRange();

    /// <summary>
    /// A line's unsigned ranges low to high. RePoE writes a range min first, so a negated stat - one the game shows without its sign, "faster" /
    /// "reduced" for -30 to -20 - comes out "(30-20)% faster Curse Activation" (found 12-06: 44 lines, against poe2db's "(20-30)%"). A range after a
    /// minus ("-(8-5)% to Chaos Resistance", a negative value shown with its sign) is left as RePoE writes it.
    /// </summary>
    public static string AscendingRanges(string line) => UnsignedRange().Replace(line, m =>
        double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) > double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
            ? $"({m.Groups[2].Value}-{m.Groups[1].Value})" : m.Value);

    /// <summary>Reads RePoE's mods file and takes the trade stat list given (or reads it from the data folder when none is given). Either may be
    /// missing: the lines are then marked "no text yet" / without a trade id. game: the game's own stat descriptions, for the stats no RePoE mod
    /// words (null: those stay "no text yet").</summary>
    public static GameModTexts Load(StatIndex? stats, GameStatTexts? game = null)
    {
        stats ??= StatIndex.FromFile(Paths.Data("cache", "trade-stats.json"));
        var t = new GameModTexts(stats, game);
        var file = Paths.Data("cache", "repoe-mods.min.json");
        if (!File.Exists(file)) return t;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var m = p.Value;
                var text = J.Str(m, "text");
                if (text.Length == 0 || !m.TryGetProperty("stats", out var st) || st.ValueKind != JsonValueKind.Array) continue;
                // CLAUDE-CHOICE(repoe-ranges-ascending): RePoE's own wording is read with its negated ranges low to high (AscendingRanges), so a line
                // shown as RePoE's and one rendered from it read alike | IMPLIES: those 43 lines' text changes order only, but the modifier picker's
                // numbers taken from them change (corrected by the review of 12-06, T3 finding 3): its Min floor and its pre-fill take each range's first
                // number (ModTiers.AtRoll on FamilyTier.Lines, MainWindow.AffixPicker), so they are now the tier's lowest roll where they were its highest - "(15-25)% slower" floor
                // 25 -> 15, Corrupted "(10-20)% reduced Attribute Requirements" floor 20 -> 10, "(20-30)% faster Curse Activation" pre-fill 30 -> 20.
                var lines = ItemMod.StripMarkup(text).Split('\n').Select(l => AscendingRanges(l.Trim())).Where(l => l.Length > 0).ToArray();
                if (lines.Length == 0) continue;
                var ids = st.EnumerateArray().Select(s => J.Str(s, "id")).ToArray();
                var r = new RMod(p.Name, J.Str(m, "domain") == "item", lines, ids, st.EnumerateArray().Select(s => J.Num(s, "min") ?? 0).ToArray(),
                    st.EnumerateArray().Select(s => J.Num(s, "max") ?? 0).ToArray());
                t._byId[p.Name] = r;
                var key = SetKey(ids);
                if (!t._bySet.TryGetValue(key, out var list)) t._bySet[key] = list = [];
                list.Add(r);
            }
            // CLAUDE-CHOICE(template-item-first): for a stat set with several RePoE mods, an item mod's wording is tried first (then the rest in the
            // file's order) | IMPLIES: an augment's line reads as the same line on an item does.
            foreach (var list in t._bySet.Values)
            {
                var ordered = list.OrderBy(x => x.Item ? 0 : 1).ToList();
                list.Clear();
                list.AddRange(ordered);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"Game data: RePoE's mods file not read for the lines' text ({ex.Message}); every line is marked \"no text yet\".");
        }
        return t;
    }

    static string SetKey(IEnumerable<string> stats) => string.Join("+", stats.OrderBy(s => s, StringComparer.Ordinal));

    /// <summary>
    /// The lines of a game modifier: modId is the game's mod id (null for an augment's row, which is no mod), stats its stat ids with the game's
    /// min and max rolls. RePoE's mod of the same id gives the wording; with no such mod, a RePoE mod with the same stats (or several covering them).
    /// </summary>
    public List<GameLine> LinesFor(string? modId, string[] stats, int[] min, int[] max)
    {
        var lines = new List<GameLine>();
        if (stats.Length == 0) return lines;
        if (modId != null && _byId.TryGetValue(modId, out var own))
        {
            var sameValues = SameValues(own, stats, min, max);
            var rendered = Map(own) ? Render(own, stats, min, max) : null;
            if (sameValues)
            {
                // Today's data: RePoE's text is the game's. Count how often the renderer agrees with it (its check).
                if (rendered != null)
                {
                    RenderChecked += own.Lines.Length;
                    RenderEqual += own.Lines.Where((l, i) => i < rendered.Count && Same(l, rendered[i].Text)).Count();
                }
                return own.Lines.Select((l, i) => Line(l, StatsOf(own, i, stats), "")).ToList();
            }
            if (rendered != null) return rendered.Select(r => Line(r.Text, r.Stats, "")).ToList();
            return own.Lines.Select((l, i) => Line(l, StatsOf(own, i, stats), "the numbers are RePoE's: the game's differ and its line could not be read")).ToList();
        }
        // No RePoE mod of this id (an augment's row, or a mod new in a patch): RePoE mods with the same stats, the biggest sets first.
        var left = new List<int>(Enumerable.Range(0, stats.Length));
        while (left.Count > 0)
        {
            var (template, used) = Cover(stats, left, max);
            if (template is null)
            {
                // CLAUDE-CHOICE(stat-desc-after-repoe): the game's own descriptions word only the stats no RePoE mod words, after RePoE's lines |
                // IMPLIES: every line RePoE words stays as it is; a stat the game describes with one RePoE worded shows only its own part.
                while (left.Count > 0)
                {
                    var i = left[0];
                    // Finding 4: Describe takes a stat's values from its first copy in the modifier; for a later copy of a stat listed twice that
                    // copy is not among those left, so the line would not use stat i and i would never leave - the loop added lines until memory ran out.
                    // CLAUDE-CHOICE(duplicate-stat-line): a stat the description cannot take (a second copy in the same modifier) is shown as its stat
                    // id and its own roll, marked "no text yet", and leaves the list | IMPLIES: never a hang and never a line with another copy's
                    // numbers; none of today's 3,163 modifiers lists a stat twice, so no line changes.
                    if (_game?.Describe(stats, min, max, i, left, out _) is { } d && d.Used.Contains(i))
                    {
                        lines.Add(Line(d.Text, d.Used.Select(u => stats[u]).ToArray(), ""));
                        left.RemoveAll(d.Used.Contains);
                    }
                    else
                    {
                        lines.Add(new GameLine(stats[i] + " " + Value(min[i], max[i], 1, false), [stats[i]], [], "", "no text yet"));
                        left.RemoveAt(0);
                    }
                }
                break;
            }
            var sub = used.Select(i => stats[i]).ToArray();
            var r = Render(template, sub, used.Select(i => min[i]).ToArray(), used.Select(i => max[i]).ToArray());
            if (r != null) lines.AddRange(r.Select(x => Line(x.Text, x.Stats, "")));
            left.RemoveAll(used.Contains);
        }
        return lines;
    }

    static bool Same(string a, string b) => string.Equals(a.Replace("+", ""), b.Replace("+", ""), StringComparison.Ordinal);

    static bool SameValues(RMod r, string[] stats, int[] min, int[] max)
    {
        if (r.Stats.Length != stats.Length) return false;
        for (var i = 0; i < stats.Length; i++)
        {
            var j = System.Array.IndexOf(r.Stats, stats[i]);
            if (j < 0 || r.Min[j] != min[i] || r.Max[j] != max[i]) return false;
        }
        return true;
    }

    /// <summary>The game stats a RePoE line shows (by its mapped rolls), or every stat of the mod when the line could not be read.</summary>
    static string[] StatsOf(RMod r, int line, string[] all) =>
        r.Map is { } map && line < map.Length && map[line].Length > 0 ? map[line].Select(t => r.Stats[t.Stat]).Distinct().ToArray()
        : r.Map is null || r.Lines.Length == 1 ? all : [];

    /// <summary>
    /// The largest set of the stats left that some RePoE mod (whose rolls can be read) has exactly, with the same signs: a wording is worded for its
    /// sign ("Lose 1% of maximum Life on Kill" is the negative of "Recover ..."), so a template whose stat has the other sign is not used.
    /// </summary>
    (RMod? Template, List<int> Used) Cover(string[] stats, List<int> left, int[] max)
    {
        bool SameSigns(RMod r, List<int> combo) =>
            combo.All(i => System.Array.IndexOf(r.Stats, stats[i]) is var j && j >= 0 && (max[i] == 0 || r.Max[j] == 0 || Math.Sign(r.Max[j]) == Math.Sign(max[i])));
        for (var size = Math.Min(left.Count, 8); size >= 1; size--)
            foreach (var combo in Combinations(left, size))
                if (_bySet.TryGetValue(SetKey(combo.Select(i => stats[i])), out var list) && list.FirstOrDefault(r => Map(r) && SameSigns(r, combo)) is { } r)
                    return (r, combo);
        return (null, []);
    }

    static IEnumerable<List<int>> Combinations(List<int> items, int size)
    {
        if (size == 0) { yield return []; yield break; }
        for (var i = 0; i <= items.Count - size; i++)
            foreach (var rest in Combinations(items.GetRange(i + 1, items.Count - i - 1), size - 1))
                yield return [items[i], .. rest];
    }

    // CLAUDE-CHOICE(roll-scales): a shown roll is a stat's value times one of these (per minute shown per second is 1/60, permyriad 1/100 ...);
    // a roll that fits none, or fits no stat, leaves the mod's line "not read" and its wording is not reused with other numbers.
    static readonly double[] Factors = [1, 1 / 60.0, 1 / 100.0, 1 / 10.0, 1 / 1000.0, 60, 100, 10, 1000];

    /// <summary>Ties each roll in a RePoE mod's text to one of its stats and a scale, once. False when any roll fits no stat.</summary>
    bool Map(RMod r)
    {
        if (r.Mapped) return r.Map != null;
        r.Mapped = true;
        var used = new bool[r.Stats.Length];
        var map = new Token[r.Lines.Length][];
        for (var li = 0; li < r.Lines.Length; li++)
        {
            var tokens = new List<Token>();
            foreach (Match m in Roll().Matches(r.Lines[li]))
            {
                double lo, hi;
                if (!m.Groups[1].Success) lo = hi = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                else
                {
                    lo = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    hi = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                }
                var found = false;
                foreach (var abs in new[] { false, true })
                {
                    foreach (var f in Factors)
                    {
                        for (var s = 0; s < r.Stats.Length && !found; s++)
                        {
                            if (used[s]) continue;
                            var a = r.Min[s] * f;
                            var b = r.Max[s] * f;
                            if (abs) { (a, b) = (Math.Min(Math.Abs(a), Math.Abs(b)), Math.Max(Math.Abs(a), Math.Abs(b))); }
                            if (Near(a, lo) && Near(b, hi))
                            {
                                used[s] = true;
                                tokens.Add(new Token(m.Index, m.Length, s, f, abs));
                                found = true;
                            }
                        }
                        if (found) break;
                    }
                    if (found) break;
                }
                if (!found) { r.Map = null; return false; }
            }
            map[li] = tokens.ToArray();
        }
        r.Map = map;
        return true;
    }

    static bool Near(double shown, double text) => Math.Abs(shown - text) <= 0.051 + 0.005 * Math.Abs(text) || Math.Abs(Math.Round(shown, 1) - text) < 1e-9
                                                    || Math.Abs(Math.Floor(shown) - text) < 1e-9;

    /// <summary>A mapped RePoE mod's lines with the game's values for its stats (by id) in place of RePoE's. Null when a stat is missing.</summary>
    List<(string Text, string[] Stats)>? Render(RMod r, string[] stats, int[] min, int[] max)
    {
        if (r.Map is null && !Map(r)) return null;
        var outLines = new List<(string, string[])>();
        for (var li = 0; li < r.Lines.Length; li++)
        {
            var line = r.Lines[li];
            var tokens = r.Map![li];
            var shown = new List<string>();
            for (var k = tokens.Length - 1; k >= 0; k--)
            {
                var t = tokens[k];
                var at = System.Array.IndexOf(stats, r.Stats[t.Stat]);
                if (at < 0) return null;
                line = line[..t.Index] + Value(min[at], max[at], t.Factor, t.Abs) + line[(t.Index + t.Length)..];
                shown.Add(stats[at]);
            }
            outLines.Add((line, shown.AsEnumerable().Reverse().ToArray()));
        }
        return outLines;
    }

    /// <summary>A roll as RePoE writes it: "(a-b)", or one number when both ends are the same.</summary>
    static string Value(int min, int max, double factor, bool abs)
    {
        double a = min * factor, b = max * factor;
        if (abs) (a, b) = (Math.Min(Math.Abs(a), Math.Abs(b)), Math.Max(Math.Abs(a), Math.Abs(b)));
        static string F(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
        return F(a) == F(b) ? F(a) : $"({F(a)}-{F(b)})";
    }

    /// <summary>A line with its trade ids (every kind the site has for its text) and the site's text, matched as ModTiers.Catalogue matches.</summary>
    GameLine Line(string text, string[] stats, string note)
    {
        if (_stats is null) return new GameLine(text, stats, [], "", note);
        var ids = IdsFor(_stats, text, stats);
        // CLAUDE-CHOICE(reduced-as-site-increased): a "reduced" or "less" line the site has no stat for takes its "increased" or "more" twin's stat, as a
        // copied item's line does (CopiedItemReader.StatFor) - the site counts "15% reduced X" as "-15% increased X". Dillon 12-13 his time, the price check's picker on a Khanda showing "#% reduced Attribute Requirements" grayed "no trade stat": "wtf why doesnt this work" / "its in as increased attribute requirement in trade" / "they are always the positive version not the negative" / "id rpefer to not have to fill the postive version" | IMPLIES: 50 lines that
        // were grayed (Attribute Requirements, Bleeding and Poison duration on you, Slowing Potency of Debuffs on you ...) can be picked and searched.
        var negated = false;
        if (ids.Length == 0 && Flipped(text) is { } flipped && IdsFor(_stats, flipped, stats) is { Length: > 0 } twin) (ids, negated) = (twin, true);
        if (ids.Length == 0) return new GameLine(text, stats, [], "", note);
        var first = ids[0];
        return new GameLine(text, stats, ids, _stats.TextForKey(first[(first.IndexOf('.') + 1)..]) ?? "", note) { Negated = negated };
    }

    static readonly (string From, string To)[] Flips = [(" reduced ", " increased "), (" less ", " more ")];
    static readonly Regex FirstNumber = new(@"[+-]?\d+(\.\d+)?", RegexOptions.Compiled);

    /// <summary>The line with its "reduced" / "less" read as the site's "increased" / "more" (its numbers as written), or null when it has neither word.</summary>
    public static string? Flipped(string text)
    {
        foreach (var (from, to) in Flips)
            if (text.Contains(from, StringComparison.OrdinalIgnoreCase)) return Regex.Replace(text, Regex.Escape(from), to, RegexOptions.IgnoreCase);
        return null;
    }

    /// <summary>A rolled "reduced" / "less" line as the site counts it - "15% reduced Attribute Requirements" -> "-15% increased Attribute Requirements",
    /// its first number negated, as CopiedItemReader.StatFor writes a copied one; any other line as it is.</summary>
    public static string AsSite(string text) => Flipped(text) is { } f
        ? FirstNumber.Replace(f, m => (-double.Parse(m.Value, CultureInfo.InvariantCulture)).ToString("0.##", CultureInfo.InvariantCulture), 1)
        : text;

    /// <summary>
    /// The trade site's ids for a game line's text (each "(a-b)" and number as #; a line of a local stat tried as " (local)" first), every kind the site
    /// has. sitePrefix: words the site puts before the text - "Bonded: " for a bonded line, which the site lists under ids of its own ("Bonded: # to
    /// maximum Life", rune.stat_2280525771, not the augment's rune.stat_3299347043).
    /// </summary>
    public static string[] IdsFor(StatIndex stats, string text, string[] gameStats, string sitePrefix = "")
    {
        var pattern = StatIndex.Pattern(sitePrefix + Range().Replace(text, "#"));
        var local = gameStats.Any(s => s.StartsWith("local_", StringComparison.Ordinal));
        var ids = (local ? stats.IdsFor(pattern + " (local)") : null) ?? stats.IdsFor(pattern);
        // Round 120: a wand's, staff's or focus's "more Spell Damage" line takes only its own stat's ids (StatIndex class-same-words).
        ids = StatIndex.ForItem(ids, null, gameStats, only: true);
        return ids is null ? [] : [.. ids];
    }
}
