using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The game's own words for its stats: data/statdescriptions/stat_descriptions.csd in the game's bundles (UTF-16 text, read read-only and shared
/// through <see cref="GameTables.ReadFile"/>, as every other game file here). GameModTexts uses it for the stats no RePoE mod words - the augments'
/// and bonded lines' stats that only SoulCoreStats rows carry ("local_requirements_%_to_convert_to_strength", "global_knockback", ...), which RePoE's
/// mods file cannot have, as it lists the Mods table only (found 12-06: 238 of the 243 "no text yet" lines; their stats are all described here).
/// The file's shape, per stat group:
///   description
///       1 curse_delay_+%                                   (how many stats, their ids)
///       2                                                  (how many lines, English first; "lang ..." blocks follow and are skipped)
///           1|# "{0}% slower [Curse] Activation"           (a condition per stat, the text, then handlers: "negate 1" acts on stat 1)
///           #|-1 "{0}% faster [Curse] Activation" negate 1 canonical_line
/// CLAUDE-CHOICE(stat-desc-file): only stat_descriptions.csd is read - the file item modifiers are described by (it includes no other file today) |
/// IMPLIES: a stat described only in another file (skills', atlas', ...) stays "no text yet" and the game-mods command names it.
/// </summary>
public sealed partial class GameStatTexts
{
    public const string FilePath = "data/statdescriptions/stat_descriptions.csd";

    /// <summary>A condition on one stat's value: "#" any, "N" exactly, "N|M" / "N|#" / "#|M" a range, "!N" anything but N.</summary>
    readonly record struct Cond(int Lo, int Hi, bool Not)
    {
        public bool Fits(int v) => Not ? v != Lo : v >= Lo && v <= Hi;
    }

    /// <summary>One line of a description: its conditions (one per stat), its text, and its handlers (name, stat index from 0; -1 for none).</summary>
    sealed record Variant(Cond[] Conds, string Text, (string Name, int Stat)[] Handlers);

    /// <summary>A description: its stats, its lines, and its place in the order the game read the files (an included file's descriptions come
    /// before the including file's: <see cref="Render"/> with fileOrder sorts the lines by it).</summary>
    sealed record Desc(string[] Stats, Variant[] Variants, int Order);

    readonly Dictionary<string, Desc> _byStat = new(StringComparer.Ordinal);
    readonly HashSet<string> _hidden = new(StringComparer.Ordinal);

    /// <summary>The files this one includes, read (in include order): a stat this file does not describe is looked up in them, the last included
    /// first - the same answer as copying their descriptions in, without a copy per file (the skills' 400-odd files each include
    /// skill_stat_descriptions.csd and through it stat_descriptions.csd).</summary>
    readonly List<GameStatTexts> _parents = [];

    /// <summary>The order counter shared by every parse (see Desc.Order).</summary>
    static int _nextOrder;

    /// <summary>The description that words a stat in this file or the files it includes, or null.</summary>
    Desc? Find(string stat)
    {
        if (_byStat.TryGetValue(stat, out var d)) return d;
        for (var i = _parents.Count - 1; i >= 0; i--)
            if (_parents[i].Find(stat) is { } p) return p;
        return null;
    }

    /// <summary>The stat is marked no_description in this file or a file it includes.</summary>
    public bool IsHidden(string stat) => _hidden.Contains(stat) || _parents.Any(p => p.IsHidden(stat));

    /// <summary>The stat has a description in this file or a file it includes.</summary>
    public bool Describes(string stat) => Find(stat) != null;

    /// <summary>The descriptions read (English lines), for the log.</summary>
    public int Descriptions { get; private set; }

    GameStatTexts() { }

    [GeneratedRegex(@"\{(\d*)(?::([^}]*))?\}")] private static partial Regex Placeholder();

    /// <summary>
    /// Reads the game's stat_descriptions.csd. Null when the game has no such file or it cannot be parsed (logged; the lines are then "no text yet",
    /// as before). A bundle that cannot be read throws GameFileNotReadException, as for every game file: not read this time.
    /// </summary>
    public static GameStatTexts? Load(GameTables t)
    {
        var raw = t.ReadFile(FilePath);
        if (raw is null)
        {
            Log.Warn($"Game data: the game has no {FilePath} - the stats RePoE does not word stay \"no text yet\".");
            return null;
        }
        try
        {
            var text = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? Encoding.Unicode.GetString(raw, 2, raw.Length - 2) : Encoding.UTF8.GetString(raw);
            var s = Parse(text);
            s.HasIncludes = IncludeLines(text).Count > 0;
            if (s.Descriptions == 0) Log.Warn($"Game data: no description read from the game's {FilePath} - its shape may have changed; the stats RePoE does not word stay \"no text yet\".");
            return s;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            Log.Warn($"Game data: the game's {FilePath} not read ({ex.Message}) - the stats RePoE does not word stay \"no text yet\".");
            return null;
        }
    }

    /// <summary>The descriptions of a stat description file's text (English lines only). Its "include" lines are not followed (<see cref="LoadFile"/> does).</summary>
    public static GameStatTexts Parse(string text) => ParseInto(new GameStatTexts(), text);

    /// <summary>A stat description file's text read into s: each description it holds replaces the one s had for the same stat.</summary>
    static GameStatTexts ParseInto(GameStatTexts s, string text)
    {
        var pos = 0;
        // The next line as a string (only the lines read are made strings: the file is 30 MB with every language's lines).
        string? Next()
        {
            if (pos >= text.Length) return null;
            var nl = text.IndexOf('\n', pos);
            var end = nl < 0 ? text.Length : nl;
            var line = text[pos..end].TrimEnd('\r');
            pos = end + 1;
            return line;
        }
        while (pos < text.Length)
        {
            var start = pos;
            var nl = text.IndexOf('\n', pos);
            var end = nl < 0 ? text.Length : nl;
            pos = end + 1;
            // The stats, lines and language blocks of a description are indented: a line read below, or another language's.
            if (end == start || char.IsWhiteSpace(text[start])) continue;
            var l = text.AsSpan(start, end - start).Trim();
            if (l.StartsWith("no_description ", StringComparison.Ordinal)) { s._hidden.Add(l[15..].Trim().ToString()); continue; }
            if (!l.SequenceEqual("description") && !l.StartsWith("description ", StringComparison.Ordinal)) continue;
            if (Next() is not { } headLine || Next() is not { } countLine) break;
            var head = Words(headLine);
            if (head.Length == 0 || !int.TryParse(head[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 1 || head.Length < n + 1) continue;
            if (!int.TryParse(countLine.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count < 0) continue;
            var stats = head[1..(n + 1)];
            var variants = new List<Variant>();
            for (var k = 0; k < count && Next() is { } line; k++)
                if (ParseVariant(line, n) is { } v) variants.Add(v);
            var d = new Desc(stats, variants.ToArray(), Interlocked.Increment(ref _nextOrder));
            // CLAUDE-CHOICE(stat-desc-last-wins): a stat described twice takes the later description (26 stats are, most with the same words; RePoE's
            // text for self_bleed_duration_+% is the later one's) | IMPLIES: if the game reads the first, those few stats' wording differs.
            foreach (var st in stats) s._byStat[st] = d;
            s.Descriptions++;
        }
        return s;
    }

    static string[] Words(string line) => line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

    static Variant? ParseVariant(string line, int stats)
    {
        var q = line.IndexOf('"');
        var q2 = q < 0 ? -1 : line.IndexOf('"', q + 1);
        if (q2 < 0) return null;
        var pre = Words(line[..q]);
        // "table_only" / "gem_quality" before the text: a line for the game's tables or a gem's quality, never an item's line.
        if (pre.Length != stats) return null;
        var conds = new Cond[stats];
        for (var k = 0; k < stats; k++)
            if (ParseCond(pre[k]) is { } c) conds[k] = c;
            else return null;
        var post = Words(line[(q2 + 1)..]);
        var handlers = new List<(string, int)>();
        for (var j = 0; j < post.Length; j++)
        {
            if (j + 1 < post.Length && int.TryParse(post[j + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var at)) { handlers.Add((post[j], at - 1)); j++; }
            else if (post[j] == "reminderstring") j++;   // its argument is a reminder text's id, not a stat
            else handlers.Add((post[j], -1));
        }
        return new Variant(conds, line[(q + 1)..q2], handlers.ToArray());
    }

    static Cond? ParseCond(string c)
    {
        static int? Bound(string s, int any) => s == "#" ? any : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
        if (c == "#") return new Cond(int.MinValue, int.MaxValue, false);
        if (c.StartsWith('!')) return int.TryParse(c[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var not) ? new Cond(not, not, true) : null;
        var bar = c.IndexOf('|');
        if (bar < 0) return Bound(c, 0) is { } v ? new Cond(v, v, false) : null;
        return Bound(c[..bar], int.MinValue) is { } lo && Bound(c[(bar + 1)..], int.MaxValue) is { } hi ? new Cond(lo, hi, false) : null;
    }

    /// <summary>How a handler changes a value, and how many decimals the game shows (Fixed: always that many; else up to that many; -1: as before it).</summary>
    readonly record struct Scale(Func<double, double> F, int Decimals, bool Fixed);

    // CLAUDE-CHOICE(stat-desc-handlers): the handlers read are these (the ones whose effect is plain from their names and the numbers RePoE
    // shows for them); a line that needs any other one (passive_hash, mod_value_to_item_class ...) is not worded and keeps its stat id | IMPLIES:
    // a new handler shows up as "no text yet" with its name in the game-mods command's list, never as a wrong number.
    static readonly Dictionary<string, Scale> Scales = new(StringComparer.Ordinal)
    {
        ["negate"] = new(v => -v, -1, false),
        ["negate_and_double"] = new(v => -2 * v, -1, false),
        ["double"] = new(v => 2 * v, -1, false),
        ["times_twenty"] = new(v => 20 * v, -1, false),
        ["plus_two_hundred"] = new(v => v + 200, -1, false),
        ["add_one"] = new(v => v + 1, -1, false),
        ["subtract_one"] = new(v => v - 1, -1, false),
        ["divide_by_one_hundred"] = new(v => v / 100, 2, false),
        ["divide_by_one_hundred_and_negate"] = new(v => -v / 100, 2, false),
        ["divide_by_one_hundred_1dp"] = new(v => v / 100, 1, true),
        ["divide_by_one_hundred_2dp"] = new(v => v / 100, 2, true),
        ["divide_by_one_hundred_2dp_if_required"] = new(v => v / 100, 2, false),
        ["divide_by_ten_0dp"] = new(v => v / 10, 0, true),
        ["divide_by_ten_1dp"] = new(v => v / 10, 1, true),
        ["divide_by_ten_1dp_if_required"] = new(v => v / 10, 1, false),
        ["divide_by_two_0dp"] = new(v => v / 2, 0, true),
        ["divide_by_five"] = new(v => v / 5, 2, false),
        ["per_minute_to_per_second"] = new(v => v / 60, 1, false),
        ["per_minute_to_per_second_0dp"] = new(v => v / 60, 0, true),
        ["per_minute_to_per_second_1dp"] = new(v => v / 60, 1, true),
        ["per_minute_to_per_second_2dp"] = new(v => v / 60, 2, true),
        ["per_minute_to_per_second_2dp_if_required"] = new(v => v / 60, 2, false),
        ["milliseconds_to_seconds"] = new(v => v / 1000, 2, false),
        ["milliseconds_to_seconds_0dp"] = new(v => v / 1000, 0, true),
        ["milliseconds_to_seconds_1dp"] = new(v => v / 1000, 1, true),
        ["milliseconds_to_seconds_2dp"] = new(v => v / 1000, 2, true),
        ["milliseconds_to_seconds_2dp_if_required"] = new(v => v / 1000, 2, false),
        ["deciseconds_to_seconds"] = new(v => v / 10, 1, false),
    };

    /// <summary>Handlers that change no number (where the line is listed, its reminder text).</summary>
    static readonly HashSet<string> NoEffect = new(StringComparer.Ordinal) { "canonical_line", "canonical_stat" };

    /// <summary>
    /// The game's line for the stat at index <paramref name="at"/> of a modifier (its stats with their min and max rolls), together with the other
    /// stats of the same description still in <paramref name="left"/> (Used: their indices, <paramref name="at"/> included). A description written
    /// over several rows keeps its "\n" - one line, as the trade site lists it. Null when the game has no line for it; why says what was missing.
    /// </summary>
    public (string Text, int[] Used)? Describe(string[] stats, int[] min, int[] max, int at, ICollection<int> left, out string why)
    {
        var stat = stats[at];
        if (Find(stat) is not { } d)
        {
            why = IsHidden(stat) ? "the game hides it (no_description)" : "described nowhere in the game's stat_descriptions.csd";
            return null;
        }
        // CLAUDE-CHOICE(stat-desc-shown-once): a stat of the description that a RePoE line already words (or the modifier does not have) counts as
        // 0, as the game counts a stat an item does not have | IMPLIES: a description that pairs a worded stat with one left shows only the one left.
        var lo = new int[d.Stats.Length];
        var hi = new int[d.Stats.Length];
        var used = new List<int>();
        for (var k = 0; k < d.Stats.Length; k++)
        {
            var j = Array.IndexOf(stats, d.Stats[k]);
            if (j < 0 || !left.Contains(j)) continue;
            lo[k] = min[j];
            hi[k] = max[j];
            used.Add(j);
        }
        // CLAUDE-CHOICE(stat-desc-range-pick): a roll's range takes the first line whose conditions hold at both its ends, else at its top, else at
        // its bottom | IMPLIES: a range that crosses a line's bound (none of the augments' fixed values do) reads as its top's line.
        var v = d.Variants.FirstOrDefault(x => Fits(x, lo) && Fits(x, hi)) ?? d.Variants.FirstOrDefault(x => Fits(x, hi)) ?? d.Variants.FirstOrDefault(x => Fits(x, lo));
        if (v is null)
        {
            why = "no line of its description fits its values";
            return null;
        }
        var missing = "";
        var next = 0;
        var text = Placeholder().Replace(v.Text, m =>
        {
            var k = m.Groups[1].Value.Length > 0 ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : next++;
            var format = m.Groups[2].Value;
            if (k >= d.Stats.Length || format is not ("" or "d" or "+d" or "-d")) { missing = $"its placeholder {m.Value} is not read"; return m.Value; }
            double a = lo[k], b = hi[k];
            int decimals = 0;
            var isFixed = false;
            foreach (var (name, stat) in v.Handlers)
            {
                if (stat != k || NoEffect.Contains(name)) continue;
                if (!Scales.TryGetValue(name, out var sc)) { missing = $"its handler {name} is not read"; return m.Value; }
                (a, b) = (sc.F(a), sc.F(b));
                if (sc.Decimals >= 0) (decimals, isFixed) = (sc.Decimals, sc.Fixed);
            }
            return Range(a, b, format == "+d", decimals, isFixed);
        });
        if (missing.Length > 0)
        {
            why = missing;
            return null;
        }
        why = "";
        var rows = ItemMod.StripMarkup(text).Replace("\\n", "\n").Split('\n').Select(r => r.Trim()).Where(r => r.Length > 0);
        return (string.Join("\n", rows), used.ToArray());
    }

    static bool Fits(Variant v, int[] values)
    {
        for (var k = 0; k < values.Length && k < v.Conds.Length; k++)
            if (!v.Conds[k].Fits(values[k])) return false;
        return true;
    }

    /// <summary>
    /// A roll as the lines are written (RePoE's way): one number when both ends are the same, else "(a-b)" low to high; "+" before it for a "+d"
    /// placeholder; a range below zero as "-(20-10)", the way RePoE and the game's own lines write one.
    /// CLAUDE-CHOICE(negated-range-ascending): a negated stat (the game shows -30 to -20 as "faster", "reduced") reads low to high, "(20-30)% faster"
    /// (poe2db's order, 12-06) | IMPLIES: the same order as an item's line of a stat that is not negated.
    /// </summary>
    static string Range(double a, double b, bool plus, int decimals, bool isFixed)
    {
        if (a > b) (a, b) = (b, a);
        string F(double x)
        {
            var r = Math.Round(x, decimals, MidpointRounding.AwayFromZero) + 0.0;   // + 0.0: a negated 0 is "0", not "-0"
            return r.ToString(isFixed ? "F" + decimals : decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture);
        }
        if (F(a) == F(b)) return (plus && Math.Round(a, decimals) >= 0 ? "+" : "") + F(a);
        if (b < 0) return $"-({F(-a)}-{F(-b)})";
        return (plus ? "+" : "") + $"({F(a)}-{F(b)})";
    }

    /// <summary>Why a stat has no game line, for the game-mods command's list ("" when it has one for these values).</summary>
    public string Why(string stat, int min, int max)
    {
        Describe([stat], [min], [max], 0, [0], out var why);
        return why;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------------
    // The full renderer, for the Compendium's data (GameDataBuilder, data/game/*.json): any description file with its includes, every line of a
    // modifier in one go, the keyword markup kept beside a plain copy. Describe above stays as it was (the modifier picker's augment lines use it).
    // ---------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The files this one includes, in the order read (lower-case game paths).</summary>
    public List<string> Includes { get; } = [];

    /// <summary>The file read has "include" lines (whether or not they were followed): such a parse is never shared between the builders
    /// (GameFileBuilds.Share), as Load and LoadFile read it differently.</summary>
    public bool HasIncludes { get; private set; }

    /// <summary>
    /// A stat description file of the game ("data/statdescriptions/map_stat_descriptions.csd") with every file it includes: each included file is read
    /// first, then this file's own descriptions replace theirs stat by stat. Null when the game has no such file. cache: the files read so far in this
    /// run (lower-case path -> texts), so stat_descriptions.csd is parsed once however many files include it.
    /// </summary>
    public static GameStatTexts? LoadFile(GameTables t, string path, Dictionary<string, GameStatTexts?> cache)
    {
        path = path.ToLowerInvariant();
        if (cache.TryGetValue(path, out var known)) return known;
        cache[path] = null;   // a file that includes itself (directly or not) reads as missing there, never loops
        try { return LoadUncached(t, path, cache); }
        catch
        {
            // Not read this time (a locked bundle) or not parsed: never left in the cache as "missing", so the next file that includes it reads it again.
            cache.Remove(path);
            throw;
        }
    }

    static GameStatTexts? LoadUncached(GameTables t, string path, Dictionary<string, GameStatTexts?> cache)
    {
        var raw = t.ReadFile(path);
        if (raw is null) return null;
        var text = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? Encoding.Unicode.GetString(raw, 2, raw.Length - 2) : Encoding.UTF8.GetString(raw);
        var s = new GameStatTexts();
        var includes = IncludeLines(text);
        s.HasIncludes = includes.Count > 0;
        foreach (var inc in includes)
        {
            if (LoadFile(t, inc, cache) is not { } parent) continue;
            s.Includes.Add(inc.ToLowerInvariant());
            s._parents.Add(parent);
            s.Descriptions += parent.Descriptions;
        }
        ParseInto(s, text);
        cache[path] = s;
        return s;
    }

    /// <summary>The paths of a file's top-level include "Data/StatDescriptions/x.csd" lines.</summary>
    static List<string> IncludeLines(string text)
    {
        var list = new List<string>();
        for (var pos = 0; pos < text.Length;)
        {
            var nl = text.IndexOf('\n', pos);
            var end = nl < 0 ? text.Length : nl;
            if (end - pos > 8 && text[pos] == 'i' && text.AsSpan(pos, end - pos).StartsWith("include ", StringComparison.Ordinal))
            {
                var line = text[pos..end];
                var q = line.IndexOf('"');
                var q2 = q < 0 ? -1 : line.IndexOf('"', q + 1);
                if (q2 > q + 1) list.Add(line[(q + 1)..q2]);
            }
            pos = end + 1;
        }
        return list;
    }

    /// <summary>A modifier's lines: Markup with the game's keyword markup ("[Physical|Physical]"), Lines the same plain; Hidden the stats no
    /// description shows (kept, never lost); Notes why a line is marked (an unknown handler, a lookup not mapped), empty when none is.</summary>
    public sealed record Rendered(List<string> Markup, List<string> Lines, List<string> Hidden, List<string> Notes);

    /// <summary>
    /// The lines of a modifier with these stats and rolls, as the game words them. One group of lines per description, in the order of the
    /// modifier's own stats (the first of its stats each description covers); a stat of a description the modifier does not have counts as 0; a
    /// description whose stats are all 0 shows nothing. The line used is the first whose conditions hold at both ends of every roll, else the first
    /// that holds at the top.
    /// CLAUDE-CHOICE(mod-order): lines in the order of the modifier's own stats, not the description file's | IMPLIES: 99.79% equal to RePoE / poe2db
    /// in the research's prototype; hybrid "increased Armour + to Armour" mods follow the mod.
    /// lookup: names a value for a lookup handler (mod_value_to_item_class -> ItemClasses' name), null when it cannot. unknown: handler names this
    /// renderer does not know, counted (the value is shown as it is and the line is marked, never dropped).
    /// </summary>
    public Rendered Render(string[] stats, int[] min, int[] max, Func<string, int, string?>? lookup = null, Dictionary<string, int>? unknown = null) =>
        Render(stats, min, max, lookup, unknown, fileOrder: false);

    /// <summary>
    /// As <see cref="Render(string[], int[], int[], Func{string, int, string?}?, Dictionary{string, int}?)"/>; fileOrder: the lines in the order of the
    /// descriptions in the files (an included file's first), not the stats' order - a skill's lines (GameDataBuilder's skills).
    /// CLAUDE-CHOICE(skill-line-order): a skill's lines follow the description files' order, the way the game reads them | IMPLIES: a skill's lines
    /// read in the same order at every level, whatever order its stat set lists its stats in (the stat order of a stat set is not the tooltip's).
    /// </summary>
    public Rendered Render(string[] stats, int[] min, int[] max, Func<string, int, string?>? lookup, Dictionary<string, int>? unknown, bool fileOrder)
    {
        var groups = new List<(int Order, List<string> Rows)>();
        var markup = new List<string>();
        var hidden = new List<string>();
        var notes = new List<string>();
        var done = new bool[stats.Length];
        for (var i = 0; i < stats.Length; i++)
        {
            if (done[i]) continue;
            if (Find(stats[i]) is not { } d)
            {
                done[i] = true;
                hidden.Add(stats[i]);
                continue;
            }
            var lo = new int[d.Stats.Length];
            var hi = new int[d.Stats.Length];
            for (var k = 0; k < d.Stats.Length; k++)
            {
                var j = Array.IndexOf(stats, d.Stats[k]);
                if (j < 0) continue;
                lo[k] = min[j];
                hi[k] = max[j];
                done[j] = true;
            }
            if (lo.All(x => x == 0) && hi.All(x => x == 0)) continue;
            var v = d.Variants.FirstOrDefault(x => Fits(x, lo) && Fits(x, hi)) ?? d.Variants.FirstOrDefault(x => Fits(x, hi));
            if (v is null)
            {
                notes.Add($"no line of {stats[i]}'s description fits its values");
                continue;
            }
            var text = Fill(d, v, lo, hi, lookup, unknown, notes);
            var rows = new List<string>();
            foreach (var row in text.Split("\\n"))
                if (row.Trim() is { Length: > 0 } r) rows.Add(r);
            // CLAUDE-CHOICE(skill-line-rows): with fileOrder (a skill's tooltip) a description written over several rows stays one line, its rows
            // joined by "\n" ("Gains 1 Energy per Power of enemies you\nCritically Hit with Skills, ...") | IMPLIES: a skill line can hold a line
            // break - the Skills page shows it as the game does, over two rows; a modifier's rows stay lines of their own, as before.
            groups.Add((d.Order, fileOrder && rows.Count > 1 ? [string.Join("\n", rows)] : rows));
        }
        foreach (var g in fileOrder ? groups.OrderBy(g => g.Order) : (IEnumerable<(int Order, List<string> Rows)>)groups) markup.AddRange(g.Rows);
        return new Rendered(markup, markup.Select(ItemMod.StripMarkup).ToList(), hidden, notes);
    }

    // CLAUDE-CHOICE(more-handlers): the full renderer reads these too (the spec's list of handlers in stat_descriptions.csd; Describe keeps its own
    // list, so the modifier picker's lines do not change) | IMPLIES: a line using one of these renders here and stays "no text yet" in the picker.
    static readonly Dictionary<string, Scale> MoreScales = new(StringComparer.Ordinal)
    {
        ["divide_by_three"] = new(v => v / 3, 2, false),
        ["divide_by_four"] = new(v => v / 4, 2, false),
        ["divide_by_fifty"] = new(v => v / 50, 2, false),
        ["divide_by_fifteen_0dp"] = new(v => v / 15, 0, true),
        ["divide_by_twenty_then_double_0dp"] = new(v => Math.Round(v / 20, MidpointRounding.AwayFromZero) * 2, 0, true),
        // CLAUDE-CHOICE(skill-handlers): the six handlers the skills' description files use beyond these (12-06's SKILL LINES check: 20-40 values each),
        // read from their names - multiplicative_damage_modifier as 100 plus the value (a "-30% more" read as "70% of"), Path of Building's reading |
        // IMPLIES: no item modifier uses them (UNKNOWN HANDLERS: none), so the modifiers' lines do not change; a skill line using one shows its number.
        ["divide_by_one_thousand"] = new(v => v / 1000, 3, false),
        ["divide_by_one_hundred_0dp"] = new(v => v / 100, 0, true),
        ["divide_by_ten_thousand_1dp"] = new(v => v / 10000, 1, true),
        ["multiply_by_one_hundred"] = new(v => v * 100, 0, false),
        ["one_hundred_divide_by_value"] = new(v => v == 0 ? 0 : 100 / v, 2, false),
        ["multiplicative_damage_modifier"] = new(v => 100 + v, -1, false),
    };

    /// <summary>
    /// Handlers whose value is a row of another table. CLAUDE-CHOICE(lookup-placeholders): mod_value_to_item_class is named from ItemClasses (the
    /// caller's lookup); the others show RePoE's placeholder ("&lt;Keystone Passive Skill&gt;", "&lt;Utility Flask&gt;") or "&lt;handler name&gt;"
    /// and mark the line | IMPLIES: 6 item mods (the random keystone and Mage's Legacy uniques) read as placeholders until each table is mapped.
    /// </summary>
    static readonly Dictionary<string, string> Lookups = new(StringComparer.Ordinal)
    {
        ["passive_hash"] = "<Passive Skill>",
        ["affliction_reward_type"] = "<affliction_reward_type>",
        ["mages_legacy_index"] = "<Utility Flask>",
        ["passive_keystone_index"] = "<Keystone Passive Skill>",
        ["display_indexable_support"] = "<Support Gem>",
        ["specific_skill"] = "<Skill>",
        ["ultimatum_wager_type_hash"] = "<ultimatum_wager_type_hash>",
        ["mod_value_to_item_class"] = "<Item Class>",
        ["tree_expansion_jewel_passive"] = "<Passive Skill>",
    };

    string Fill(Desc d, Variant v, int[] lo, int[] hi, Func<string, int, string?>? lookup, Dictionary<string, int>? unknown, List<string> notes)
    {
        var next = 0;
        return Placeholder().Replace(v.Text, m =>
        {
            // CLAUDE-CHOICE(bare-placeholder-next): "{}" takes the next stat (the first "{}" is stat 0, as the spec reads it), the way Describe reads it |
            // IMPLIES: a line with two bare "{}" shows two stats, not the first twice.
            var k = m.Groups[1].Value.Length > 0 ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : next++;
            var format = m.Groups[2].Value;
            if (k >= d.Stats.Length)
            {
                notes.Add($"its placeholder {m.Value} names no stat");
                return m.Value;
            }
            double a = lo[k], b = hi[k];
            var decimals = 0;
            var isFixed = false;
            string? looked = null;
            foreach (var (name, stat) in v.Handlers)
            {
                if (stat != k || NoEffect.Contains(name)) continue;
                if (Scales.TryGetValue(name, out var sc) || MoreScales.TryGetValue(name, out sc))
                {
                    (a, b) = (sc.F(a), sc.F(b));
                    if (sc.Decimals >= 0) (decimals, isFixed) = (sc.Decimals, sc.Fixed);
                    continue;
                }
                if (Lookups.TryGetValue(name, out var shown))
                {
                    looked = a == b && lookup?.Invoke(name, (int)a) is { Length: > 0 } named ? named : shown;
                    if (looked == shown) notes.Add($"lookup {name} not mapped");
                    continue;
                }
                if (unknown != null) unknown[name] = unknown.GetValueOrDefault(name) + 1;
                notes.Add($"unknown handler {name}");
            }
            if (looked != null) return looked;
            // "{0:+}" (one line in stat_descriptions) is read as "+d".
            var plus = format is "+d" or "+";
            if (format is not ("" or "d" or "+d" or "-d" or "+")) notes.Add($"its placeholder {m.Value} read as a plain number");
            return Range(a, b, plus, decimals, isFixed);
        });
    }
}
