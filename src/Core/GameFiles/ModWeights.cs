using System.Globalization;
using System.Text.Json;
using PoE2PriceTool.Data;
using PoE2PriceTool.Poe2Db;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The Compendium's modifier weights, per tier and item class, read from poe2db.tw (Dillon 12-06 16:48: "I'd also love to be able to see the weighting
/// ... I'd like to see it on the actual tiles first off, but there's also that the information there is wrong. It's not weight 1."; 17:3x, T18: "I trust
/// POE2DB exclusively for this kind of stuff because everyone else is pretty wrong for the most part"). The game's own files hold only 1 / 0 (can roll /
/// cannot); poe2db's numbers are estimates (its weightings page: "Weight information cannot be obtained from game file") - so every place that shows
/// one shows <see cref="Credit"/> with it.
/// The API:
///   <see cref="Weight"/>(mod id, item class, attribute type, base name) - the tier's weight on that class (int), null when poe2db gives none.
///   <see cref="WeightsOf"/>(mod id) - every class page's weight for the tier (the command line's "game-data weights &lt;mod id&gt;").
///   <see cref="AttrOf"/>(base tags) - a base's armour attribute type as poe2db's pages split them ("str_dex"), or null.
///   <see cref="IsEstimate"/>(weight) - false for poe2db's 1 (a group it has not estimated: Vaal, Medved's ...).
///   <see cref="Credit"/>, <see cref="ReadUtc"/> - the credit line and when the pages were last checked.
/// The weights live in data/cache/poe2db-weights.json (only the numbers, built from the saved pages - Poe2DbSite keeps the pages); they are read again
/// on the release-day re-read (SourceRefresh) and when the copy is older than <see cref="MaxAge"/> (the window app's start, <see cref="StartAsync"/>).
/// </summary>
public static class ModWeights
{
    public const string Credit = "Weights: estimates (Krakenbul's recombinator work) from poe2db.tw, licence CC BY-NC-SA 3.0";
    public const int Format = 2;

    /// <summary>CLAUDE-CHOICE(weights-max-age): the weights are read again when their copy is older than 7 days (RePoE's cache age), in the background
    /// at the window app's start (never in a check run) | IMPLIES: a week-old copy is used while the re-read runs (about 5 minutes at the crawler's
    /// pace); offline, the old copy stays.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    public static string FilePath => Paths.Data("cache", "poe2db-weights.json");

    public sealed class WeightsFile
    {
        public int Format { get; set; }
        /// <summary>When the pages were last checked: the oldest saved class page's last check (the copy is as fresh as its stalest page).</summary>
        public DateTime ReadUtc { get; set; }
        public DateTime BuiltUtc { get; set; }
        public string Credit { get; set; } = "";
        public List<PageInfo> Pages { get; set; } = [];
        /// <summary>Mod id -> class page -> weight (1 or more; a page that gives none has no entry).</summary>
        public Dictionary<string, Dictionary<string, int>> Weights { get; set; } = [];
        public BuildCounts? Counts { get; set; }
    }

    /// <summary>A class page the weights came from: its name, URL, the game's item class, the attribute type ("" when not split), the base it is about
    /// ("" for a whole class), when it was read and last checked, its tiers and how many matched a game modifier.</summary>
    public sealed record PageInfo(string Page, string Url, string ItemClass, string Attr, string BaseName, DateTime FetchedUtc, DateTime CheckedUtc,
        int Tiers, int Matched);

    /// <summary>A build's counts: pages (and pages not read); poe2db tiers, matched / unmatched / ambiguous (distinct tiers); game modifiers with a
    /// weight - an estimate (above 1) on at least one page, or only poe2db's 1; the game's rolling item affixes (domain item, prefix / suffix, not
    /// essence-only) and how many have an estimate / only 1; two weights for one tier within one list of a page (the first kept); a sample of unmatched
    /// tiers.</summary>
    public sealed record BuildCounts(int Pages, int PagesNotRead, int Tiers, int Matched, int Unmatched, int Ambiguous, int ModsEstimated, int ModsOnlyOne,
        int ItemAffixes, int ItemAffixesEstimated, int ItemAffixesOnlyOne, int Conflicts, List<string> UnmatchedSample);

    static WeightsFile? _current;
    static bool _loaded;
    static readonly object Gate = new();
    static Task? _starting;

    /// <summary>The weights in use: data/cache/poe2db-weights.json, read once (null when there is none; a read that fails is tried again next time).</summary>
    public static WeightsFile? Current
    {
        get
        {
            lock (Gate)
            {
                if (!_loaded) (_current, _loaded) = ReadFile();
                return _current;
            }
        }
    }

    public static DateTime? ReadUtc => Current?.ReadUtc;

    /// <summary>
    /// The tier's weight on an item class (the game's class id, "Bow", "Body Armour"); attr: the base's armour attribute type ("str_dex", AttrOf) where
    /// poe2db splits the class by it; baseName: the base's name where poe2db gives a page per base (jewels, relics, tablets). Null when poe2db has no
    /// weight for it there, or the base / attribute type has no page of a class that is split.
    /// CLAUDE-CHOICE(weight-split-class-no-attr): with no attr on a class poe2db splits, the weight is the estimate (above 1) its pages agree on; pages
    /// with only poe2db's 1 are left out, estimates that disagree give null (WeightsOf keeps each page's), and with no estimate at all 1 when a page
    /// gives it | IMPLIES: "+# to maximum Life" on Body Armour shows 1000 although the str/dex/int page says 1; a tier the attribute types rank
    /// differently shows no number on a class-wide card.
    /// </summary>
    public static int? Weight(string modId, string itemClass, string? attr = null, string? baseName = null) => WeightIn(Current, modId, itemClass, attr, baseName);

    /// <summary>Weight, in a given copy of the weights (the check's made-up ones).</summary>
    public static int? WeightIn(WeightsFile? weights, string modId, string itemClass, string? attr = null, string? baseName = null)
    {
        if (weights is not { } w || !w.Weights.TryGetValue(modId, out var byPage)) return null;
        var pages = w.Pages.Where(p => string.Equals(p.ItemClass, itemClass, StringComparison.OrdinalIgnoreCase)).ToList();
        if (pages.Count == 0) return null;
        // poe2db gives some classes a page per base (Jewel: Ruby, Time-Lost Ruby ...; Relic: Vase Relic ...): baseName picks it; a base without a page
        // of its own (Timeless Jewel) has no weight.
        if (!string.IsNullOrEmpty(baseName) && pages.Any(p => p.BaseName.Length > 0))
            return pages.FirstOrDefault(p => p.BaseName == baseName) is { } forBase && byPage.TryGetValue(forBase.Page, out var bv) ? bv : null;
        if (!string.IsNullOrEmpty(attr) && pages.Any(p => p.Attr.Length > 0))
            return pages.FirstOrDefault(p => p.Attr == attr) is { } one && byPage.TryGetValue(one.Page, out var v) ? v : null;
        var found = pages.Where(p => byPage.ContainsKey(p.Page)).Select(p => byPage[p.Page]).ToList();
        var estimates = found.Where(IsEstimate).Distinct().ToList();
        if (estimates.Count > 0) return estimates.Count == 1 ? estimates[0] : null;
        return found.Count > 0 ? 1 : null;
    }

    /// <summary>
    /// A tier's weight as the Compendium and the crafting odds show and use it (round 116; Dillon 12-25 19:36 UTC: "where is the weighting on the
    /// modifiers page this is not an optional field to display they neeeeeed to be there"; 19:47: "why on earth does crafting bases say not known for
    /// jawbones what half baked system did we build there for crafting odds"). Weight: poe2db's number; From: the pages it came from when it is not
    /// the class's one own estimate ("Quarterstaves 750", "Body Armours str 1,000 · Body Armours dex 800"); Borrowed: from another class's page.
    /// VERIFIED 12-25 (poe2db's pages read again that day): poe2db gives only 1 (not estimated) on every modifier of Claws, One Hand Swords, One Hand
    /// Axes, Flails, Two Hand Swords, Two Hand Axes and Traps - the weapon types new in 1.0 - and Craft of Exile's PoE2 data has the same 1s there.
    /// </summary>
    public readonly record struct Shown(int? Weight, string From, bool Borrowed)
    {
        public bool IsEstimate => Weight is { } w && w > 1;
    }

    // CLAUDE-CHOICE(weight-borrow-kin): where poe2db has not estimated a tier on a class (only its 1), the tier shows the same modifier's poe2db
    // estimate from the nearest kind of item: the class's own other pages (an armour's other attribute types), then the same group (one-hand martial,
    // two-hand martial, ranged, caster, armour, jewellery), then any martial weapon for a martial weapon, then every page; within the first that has
    // one, the number most of its pages give (a tie: the lower) | IMPLIES: a Two Hand Sword's Dexterity shows Quarterstaves' 750, not the gloves'
    // 1,000; a borrowed number is marked as borrowed wherever it shows, and a tier no page estimates still reads "not estimated".
    static readonly string[][] KinGroups =
    [
        ["Claw", "Dagger", "One Hand Sword", "One Hand Axe", "One Hand Mace", "Spear", "Flail"],
        ["Two Hand Sword", "Two Hand Axe", "Two Hand Mace", "Warstaff", "Talisman"],
        ["Bow", "Crossbow", "TrapTool"],
        ["Wand", "Sceptre", "Staff", "Focus"],
        ["Gloves", "Boots", "Body Armour", "Helmet", "Buckler", "TowerShield", "Targe", "CrestShield"],
        ["Amulet", "Ring", "Belt"],
    ];

    static bool SameClass(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static string[]? GroupOf(string itemClass) => KinGroups.FirstOrDefault(g => g.Any(c => SameClass(c, itemClass)));

    static bool Martial(string itemClass) => KinGroups.Take(3).Any(g => g.Any(c => SameClass(c, itemClass)));

    /// <summary>A page's name as words ("Body_Armours_str_dex" -> "Body Armours str dex").</summary>
    public static string PageWords(string page) => page.Replace('_', ' ');

    /// <summary>The tier's weight on the class as shown (Shown): its own estimate, the number its own pages give most (a class poe2db splits with
    /// no attr), or one borrowed from the nearest kind of item (weight-borrow-kin); 1 when no page estimates it; null when poe2db gives none there.</summary>
    public static Shown WeightShown(string modId, string itemClass, string? attr = null, string? baseName = null) => ShownIn(Current, modId, itemClass, attr, baseName);

    /// <summary>WeightShown, in a given copy of the weights (the check's made-up ones).</summary>
    public static Shown ShownIn(WeightsFile? weights, string modId, string itemClass, string? attr = null, string? baseName = null)
    {
        var own = WeightIn(weights, modId, itemClass, attr, baseName);
        if (own is { } o && IsEstimate(o)) return new(o, "", false);
        if (weights is not { } w || !w.Weights.TryGetValue(modId, out var byPage)) return new(own, "", false);
        var mine = w.Pages.Where(p => SameClass(p.ItemClass, itemClass)).ToList();
        if (mine.Count == 0) return new(own, "", false);
        var whole = string.IsNullOrEmpty(attr) && string.IsNullOrEmpty(baseName);
        // A class poe2db splits whose pages give different estimates (own is null for it): the number most of them give, its own (not borrowed).
        if (own is null && whole && Most(mine, byPage) is { } split) return new(split.Weight, split.From, false);
        // poe2db does not list the tier on the class at all: no weight there, nothing borrowed.
        if (own is null && !mine.Any(p => byPage.ContainsKey(p.Page))) return new(null, "", false);
        var group = GroupOf(itemClass);
        var levels = new List<Func<PageInfo, bool>>
        {
            p => SameClass(p.ItemClass, itemClass),
            p => group is not null && group.Any(c => SameClass(c, p.ItemClass)),
            p => Martial(itemClass) && Martial(p.ItemClass),
            _ => true,
        };
        foreach (var level in levels)
            if (Most(w.Pages.Where(level).ToList(), byPage) is { } got) return new(got.Weight, got.From, true);
        return new(own ?? 1, "", false);
    }

    /// <summary>Of these pages, the estimate most give (a tie: the lower) and the pages that give estimates, in words; null when none does.</summary>
    static (int Weight, string From)? Most(List<PageInfo> pages, Dictionary<string, int> byPage)
    {
        var est = pages.Where(p => byPage.TryGetValue(p.Page, out var v) && IsEstimate(v)).Select(p => (p.Page, Value: byPage[p.Page])).ToList();
        if (est.Count == 0) return null;
        var pick = est.GroupBy(x => x.Value).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        var words = est.Take(6).Select(x => $"{PageWords(x.Page)} {x.Value.ToString("N0", CultureInfo.InvariantCulture)}").ToList();
        if (est.Count > 6) words.Add($"{est.Count - 6} more");
        return (pick, string.Join(" · ", words));
    }

    /// <summary>Every class page's weight for the tier (page -> weight; empty when poe2db has none).</summary>
    public static IReadOnlyDictionary<string, int> WeightsOf(string modId) =>
        Current?.Weights.GetValueOrDefault(modId) ?? new Dictionary<string, int>();

    /// <summary>A base's armour attribute type from its tags ("str_dex_armour" -> "str_dex"), or null for a base that has none.</summary>
    public static string? AttrOf(IEnumerable<string> baseTags) =>
        baseTags.Where(t => t.EndsWith("_armour", StringComparison.Ordinal) && t[..^"_armour".Length].Split('_').All(p => p is "str" or "dex" or "int"))
                .Select(t => t[..^"_armour".Length]).OrderByDescending(t => t.Length).FirstOrDefault();

    /// <summary>
    /// CLAUDE-CHOICE(weight-1-not-estimated): poe2db's weight 1 means it has no estimate (the game files' "can roll"); anything above 1 is an estimate |
    /// IMPLIES: a card can show "not estimated" for 1 instead of a number that reads as very rare.
    /// </summary>
    public static bool IsEstimate(int weight) => weight > 1;

    /// <summary>
    /// The window app's start (never a check run's - the caller leaves TestMode out): when the copy is missing or older than MaxAge, the stale pages are
    /// read again in the background (the crawler's pace) and the weights built again. Returns at once; never throws.
    /// CLAUDE-CHOICE(weights-start-reread): a missing copy counts as old, so the first start reads the pages (about 5 minutes in the background) |
    /// IMPLIES: the cards have no weights until the first read ends; an app closed sooner leaves the rest to its next start (the read goes on where it
    /// stopped).
    /// </summary>
    public static Task StartAsync()
    {
        lock (Gate)
        {
            if (_starting is { IsCompleted: false }) return _starting;
            var w = Current;
            var stale = w is null || w.ReadUtc <= DateTime.UtcNow - MaxAge;
            var hungry = w is null ? [] : Unestimated(w).Where(p => p.CheckedUtc <= DateTime.UtcNow - UnestimatedAge).Select(p => p.Page).ToHashSet(StringComparer.Ordinal);
            if (!stale && hungry.Count == 0) return Task.CompletedTask;
            Func<string, TimeSpan>? ageOf = stale ? null : page => hungry.Contains(page) ? UnestimatedAge : MaxAge;
            return _starting = Task.Run(async () =>
            {
                try { Log.Info((stale ? "" : $"poe2db pages with no estimate yet, read again after a day ({string.Join(", ", hungry.Order(StringComparer.Ordinal))}): ") + (await RefreshAsync(MaxAge, ageOf: ageOf)).Line); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("ModWeights.StartAsync", "poe2db weights not read again", ex); }
            });
        }
    }

    /// <summary>
    /// CLAUDE-CHOICE(weights-unestimated-daily): a weapon, armour or jewellery class page on which poe2db gives no estimate at all (only its 1) is read
    /// again at the window app's start once a day, not once a week - poe2db fills the 1.0 classes in over time (Daggers had none on 12-18 and 157 on
    /// 12-25) | IMPLIES: about 8 requests a day at the crawler's pace while those pages wait for numbers; flasks, charms, jewels, relics and tablets
    /// (pages poe2db gives no weights on by design) keep the 7 days.
    /// </summary>
    public static readonly TimeSpan UnestimatedAge = TimeSpan.FromDays(1);

    /// <summary>The weapon, armour and jewellery class pages with no estimate on any tier (weights-unestimated-daily).</summary>
    public static List<PageInfo> Unestimated(WeightsFile w)
    {
        var withEstimate = new HashSet<string>(StringComparer.Ordinal);
        foreach (var byPage in w.Weights.Values)
            foreach (var (page, v) in byPage)
                if (IsEstimate(v)) withEstimate.Add(page);
        return w.Pages.Where(p => GroupOf(p.ItemClass) is not null && !withEstimate.Contains(p.Page)).ToList();
    }

    /// <summary>
    /// The release-day re-read's source (SourceRefresh.AllAsync, the last one): pages last checked over Poe2DbSite.ReleaseDayAge ago read again, then the
    /// weights built. Never throws but for the caller's cancel: anything unexpected is said in the line, the copy kept.
    /// CLAUDE-CHOICE(poe2db-refresh-guarded): its own try/catch, not SourceRefresh's Guarded (no 30 s limit: the read takes about 5 minutes) |
    /// IMPLIES: a failure here never stops the re-read; the release-day run waits for poe2db's pages.
    /// </summary>
    public static async Task<SourceRefresh.Outcome> RefreshOutcomeAsync(CancellationToken ct = default, TimeSpan? age = null)
    {
        // age: the agent's data_refresh asks pages over 7 days old instead when a full poe2db read was done in the last 6 hours (its
        // crawler-full-read-6-hours); everyone else the release-day age.
        try { return await RefreshAsync(age ?? Poe2DbSite.ReleaseDayAge, ct: ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new SourceRefresh.Outcome(Source, false, $"{Source}: not refreshed ({ex.GetType().Name}: {ex.Message.TrimEnd('.')}) - {Kept()}");
        }
    }

    const string Source = "poe2db.tw weights";

    /// <summary>
    /// The pages read again (each one checked within maxAge is skipped) and, when any was asked or there is no copy, the weights built again from the
    /// saved pages against data/game/modifiers.json. As RePoE's files in the release-day re-read: the new copy replaces the old only when it holds more
    /// than 0 weights; a stopped or skipped read says "not refreshed" and what was kept.
    /// </summary>
    public static async Task<SourceRefresh.Outcome> RefreshAsync(TimeSpan maxAge, Action<string>? line = null, CancellationToken ct = default,
        Func<string, TimeSpan>? ageOf = null)
    {
        var crawl = await Poe2DbSite.CrawlAsync(maxAge, line: line, ct: ct, ageOf: ageOf);
        (bool Written, string Line) built = crawl.Requests > 0 || Current is null ? Rebuild() : (false, "weights not rebuilt (no page asked)");
        if (crawl.Skipped != null || crawl.Stopped != null)
            return new SourceRefresh.Outcome(Source, false, $"{Source}: not refreshed ({crawl.Skipped ?? crawl.Stopped}) - {crawl.Summary}; {built.Line}; {Kept()}");
        return new SourceRefresh.Outcome(Source, built.Written || crawl.Requests == 0, $"{Source}: {crawl.Summary}; {built.Line}");
    }

    static readonly object RebuildGate = new();

    /// <summary>The weights built again from the saved pages (no request), written when they hold more than 0 weights. The line says what happened. One
    /// build at a time (the start's read and the game data build's call can meet; they share one temp file name).</summary>
    public static (bool Written, string Line) Rebuild()
    {
        lock (RebuildGate) return RebuildOnce();
    }

    static (bool Written, string Line) RebuildOnce()
    {
        if (GameData.Read()?.Modifiers is not { } mods) return (false, "weights not built (no data/game/modifiers.json) - " + Kept());
        WeightsFile w;
        try { w = Build(mods); }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or ArgumentException)
        {
            return (false, $"weights not built ({ex.GetType().Name}: {ex.Message}) - {Kept()}");
        }
        if (w.Counts is not { } c || c.ModsEstimated + c.ModsOnlyOne <= 0) return (false, "the saved pages read as 0 weights - " + Kept());
        var tmp = $"{FilePath}.{Environment.ProcessId}.tmp";
        try
        {
            Paths.EnsureParent(FilePath);
            File.WriteAllText(tmp, JsonSerializer.Serialize(w, GameDataJson.Options));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, $"weights not written ({ex.Message.TrimEnd('.')}) - {Kept()}");
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception dx) when (dx is IOException or UnauthorizedAccessException) { }
        }
        lock (Gate) { _current = w; _loaded = true; }
        return (true, $"weights built: {CountsLine(c)}");
    }

    public static string CountsLine(BuildCounts c) =>
        $"{c.Pages} pages{(c.PagesNotRead > 0 ? $" ({c.PagesNotRead} saved pages not read)" : "")}, {c.Tiers:N0} poe2db tiers, {c.Matched:N0} matched to a game " +
        $"modifier, {c.Unmatched:N0} unmatched, {c.Ambiguous:N0} ambiguous; game modifiers with a weight: {c.ModsEstimated:N0} with an estimate (above 1), " +
        $"{c.ModsOnlyOne:N0} with only poe2db's 1 (not estimated); the game's {c.ItemAffixes:N0} rolling item affixes: {c.ItemAffixesEstimated:N0} with an " +
        $"estimate, {c.ItemAffixesOnlyOne:N0} with only 1, {c.ItemAffixes - c.ItemAffixesEstimated - c.ItemAffixesOnlyOne:N0} with none" +
        (c.Conflicts > 0 ? $"; {c.Conflicts} tiers listed twice in one list of a page with two weights (the first kept)" : "");

    static string Kept()
    {
        try
        {
            return File.Exists(FilePath)
                ? $"the copy from {File.GetLastWriteTime(FilePath).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)} kept"
                : "no copy; the cards show no weights";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "the copy kept"; }
    }

    /// <summary>The weights built from the saved class pages against the game's modifiers (no request).</summary>
    public static WeightsFile Build(ModifiersFile mods)
    {
        var matcher = new Poe2DbPages.Matcher(mods);
        var w = new WeightsFile { Format = Format, BuiltUtc = DateTime.UtcNow, Credit = Credit };
        int tiers = 0, matched = 0, conflicts = 0, notRead = 0;
        var unmatched = new SortedSet<string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        var oldest = DateTime.MaxValue;
        var firstList = new Dictionary<(string Page, string Id), string>();
        foreach (var name in Poe2DbSite.ClassPages())
        {
            if (Poe2DbPages.Read(name) is not { } page) { notRead++; continue; }
            var meta = Poe2DbSite.MetaOf(name);
            var checkedUtc = meta?.CheckedUtc ?? default;
            if (checkedUtc < oldest) oldest = checkedUtc;
            var pageMatched = 0;
            foreach (var e in page.Mods)
            {
                tiers++;
                if (matcher.Match(e, out var amb) is not { } m)
                {
                    var key = e.Code.Length > 0 ? e.Code : $"{e.List}: {e.Name} (level {e.Level}, {string.Join(",", e.Families)}) {e.Text.Replace('\n', '/')}";
                    if (amb) ambiguous.Add(key); else unmatched.Add(key);
                    continue;
                }
                matched++;
                pageMatched++;
                if (e.Weight is not { } weight) continue;
                if (!w.Weights.TryGetValue(m.Id, out var byPage)) w.Weights[m.Id] = byPage = [];
                // CLAUDE-CHOICE(weight-first-list): a tier listed twice on a page keeps its first weight - the Base list comes first, so a tier an
                // essence also gives keeps its rolling weight | IMPLIES: only two weights within one list count as a conflict.
                var key2 = (name, m.Id);
                if (byPage.TryGetValue(name, out var had)) { if (had != weight && firstList.GetValueOrDefault(key2) == e.List) conflicts++; }
                else { byPage[name] = weight; firstList[key2] = e.List; }
            }
            w.Pages.Add(new PageInfo(name, meta?.Url ?? Poe2DbSite.UrlOf(name), page.ItemClass, page.Attr, page.BaseName, meta?.FetchedUtc ?? default,
                checkedUtc, page.Mods.Count, pageMatched));
        }
        foreach (var empty in w.Weights.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList()) w.Weights.Remove(empty);
        w.ReadUtc = oldest == DateTime.MaxValue ? default : oldest;
        bool Estimated(string id) => w.Weights.TryGetValue(id, out var p) && p.Values.Any(IsEstimate);
        bool OnlyOne(string id) => w.Weights.TryGetValue(id, out var p) && p.Count > 0 && !p.Values.Any(IsEstimate);
        var affixes = mods.Mods.Where(m => m.Domain == "item" && m.Generation is "prefix" or "suffix" && m.Rolls && !m.EssenceOnly).ToList();
        w.Counts = new BuildCounts(w.Pages.Count, notRead, tiers, matched, unmatched.Count, ambiguous.Count, w.Weights.Keys.Count(Estimated),
            w.Weights.Keys.Count(OnlyOne), affixes.Count, affixes.Count(m => Estimated(m.Id)), affixes.Count(m => OnlyOne(m.Id)), conflicts,
            unmatched.Take(40).ToList());
        return w;
    }

    /// <summary>The file read: (weights, true) when read or not there; (null, false) when it could not be read just now (tried again next time).</summary>
    static (WeightsFile?, bool) ReadFile()
    {
        try
        {
            if (!File.Exists(FilePath)) return (null, true);
            using var s = GameTables.OpenShared(FilePath);
            var w = JsonSerializer.Deserialize<WeightsFile>(s, GameDataJson.Options);
            return (w?.Format == Format ? w : null, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"poe2db weights: {FilePath} not read just now ({ex.Message})");
            return (null, false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            Log.Warn($"poe2db weights: {FilePath} not read ({ex.Message})");
            return (null, true);
        }
    }
}
