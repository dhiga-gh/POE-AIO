using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.GameFiles;

/// <summary>One group of modifiers on a class or base, named as poe2db names it, with its families. Rows: its entries (tiers) as poe2db counts them.</summary>
public sealed record GameModGroup(string Name, IReadOnlyList<ModFamily> Families, int Rows);

/// <summary>
/// The game's modifier groups, read from the game's files at launch (Dillon 12-06 07:43: "I'd prefer if we can to pull it from the game files on launch,
/// rather than have to scrape PUE 2DB"), kept in data/cache/game-mods.json and read again only when the game changes.
/// Entry point: <see cref="Start"/>, from the engine's start. Until it is ready (or when the game is not found) <see cref="Current"/> is null and the
/// RePoE catalogue (ModTiers.FamiliesFor) stands as today.
/// </summary>
public static class GameMods
{
    /// <summary>
    /// The cache file's shape: a new number makes every older cache unreadable (not even kept for the shrink check). The builder's rules no longer
    /// need it bumped - the cache's key holds the Core assembly's module version id, so each new build of the app reads the tables once.
    /// CLAUDE-CHOICE(cache-format): bumped by hand only when GameModData's fields change so an older cache cannot be read | IMPLIES: a build that only
    /// changes the rules keeps the last cache for the shrink check.
    /// </summary>
    public const int Format = 3; // 3: GameLine.Negated (reduced-as-site-increased, 12-13)

    /// <summary>
    /// GAME DATA SHRANK: a new build replaces the last cache only when no part that had mods has none now and the total rows fall by no more than this.
    /// CLAUDE-CHOICE(game-mods-shrink): 20% | IMPLIES: a patch that really removes over a fifth of the modifiers needs game-mods --accept once.
    /// </summary>
    public const double ShrinkLimit = 0.20;

    /// <summary>What the shrink warning tells to run, on patch day, after looking at the counts.</summary>
    public const string AcceptCommand = "dotnet run --project src/Cli -- game-mods --accept";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    static readonly object Gate = new();
    static Task? _running;
    static bool _resolving;
    static TaskCompletionSource _decided = Done();

    static TaskCompletionSource Done()
    {
        var d = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        d.SetResult();
        return d;
    }

    /// <summary>Ends when the run Start began has either taken the builders' gate to read the game's tables again, or ended without (the cache served):
    /// GameData's start-up check waits for it, so it queues behind this rebuild and shares its parse (GameFileBuilds).</summary>
    internal static Task Decided { get { lock (Gate) return _decided.Task; } }

    /// <summary>The game's groups, or null until read (or when the game is not found - the RePoE catalogue stands).</summary>
    public static GameModCatalogue? Current { get; private set; }

    /// <summary>Raised (on a worker thread) when Current is set or replaced: from the cache, then again if a rebuild finishes. Each handler is called
    /// on its own: one that throws is logged ("a handler of the game data failed") and stops nothing.</summary>
    public static event Action<GameModCatalogue>? Ready;

    public static string CacheFile => Paths.Data("cache", "game-mods.json");

    static StatIndex? _tradeStats;

    /// <summary>The trade site's stat list for ids looked up when the groups are worked out (a bonded line's "Bonded: " id, GameModCatalogue.Line): the
    /// one Start was given, else data/cache/trade-stats.json, read once; null when neither is there.</summary>
    internal static StatIndex? TradeStats
    {
        get { lock (Gate) return _tradeStats ??= StatIndex.FromFile(Paths.Data("cache", "trade-stats.json")); }
    }

    /// <summary>
    /// Reads the game's modifier groups in the background and returns at once; the task ends when Current is set (or it gave up, logged). The
    /// cache unchanged -> it is read; changed -> the last cache serves while the tables are read again, then "Game modifiers: ..." is logged (the full
    /// counts go to log.txt only, Log.Detail). stats: the trade site's stat list for the lines' trade ids (null: read from data/cache/trade-stats.json).
    /// rebuild: ignore the cache (the command line's --rebuild). accept: write the new build even when it shrank against the last cache (the command
    /// line's --accept, after looking at GAME DATA SHRANK). Never throws; never writes outside the data folder; reads the game read-only.
    /// </summary>
    public static Task Start(GameInstall? game, StatIndex? stats = null, bool rebuild = false, bool accept = false)
    {
        lock (Gate)
        {
            if (stats != null) _tradeStats = stats;
            if (!_resolving)
            {
                // CLAUDE-CHOICE(load-libggpk-beside-app): LibGGPK3's files are referenced by Core and copied beside the app, but a referencing app's
                // deps.json does not list them (VERIFIED 12-06: the command line threw "Could not load file or assembly 'LibBundle3'"), so they are
                // loaded from the app's folder by name.
                _resolving = true;
                System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
                    name.Name is "LibBundle3" or "SystemExtensions" && Path.Combine(AppContext.BaseDirectory, name.Name + ".dll") is var f && File.Exists(f)
                        ? ctx.LoadFromAssemblyPath(f) : null;
            }
            if (_running is { IsCompleted: false }) return _running;
            var decided = _decided = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _running = Task.Run(() =>
            {
                try { Run(game, stats, rebuild, accept, decided); }
                finally { decided.TrySetResult(); }
            });
        }
    }

    static void Run(GameInstall? game, StatIndex? stats, bool rebuild, bool accept, TaskCompletionSource decided)
    {
        var total = Stopwatch.StartNew();
        try
        {
            GameFileBuilds.SweepTemp(Path.GetDirectoryName(CacheFile)!, [Path.GetFileName(CacheFile)]);
            if (game is null) { Log.Info("Game data: the game was not found - the modifier picker keeps RePoE's catalogue."); return; }
            // CLAUDE-CHOICE(ggpk-not-read): the standalone client's Content.ggpk is not read yet (his install is Steam's) - RePoE's catalogue stands there.
            if (game.Kind != GameInstall.Bundles) { Log.Info($"Game data: {game} is the standalone client's Content.ggpk, not read yet - the modifier picker keeps RePoE's catalogue."); return; }
            // The last cache first, before anything that can throw: it serves whatever happens next (no schema, a key that cannot be worked out, the
            // game's files busy, a build that shrank).
            var last = ReadCache();
            var readMs = total.ElapsedMilliseconds;
            var lastCat = last != null ? Set(last) : null;
            var stands = last != null ? "the last cache stays in use" : "the modifier picker keeps RePoE's catalogue";
            var schema = GameTables.SchemaFile();
            Log.Detail(GameTables.SchemaChoice);
            if (schema is null) { Log.Warn($"Game data: no schema.min.json found - put one at {GameTables.PatchSchemaFile}; {stands}."); return; }
            string key;
            try { key = Key(game, schema); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Game data: the cache's key could not be worked out ({ex.Message.TrimEnd('.')}) - {stands}; the next launch tries again.");
                return;
            }
            var keyMs = total.ElapsedMilliseconds - readMs;
            if (!rebuild && last is { } hit && hit.Key == key)
            {
                var rows = hit.GroupRows ?? GroupRows(lastCat!);
                Log.Info($"Game modifiers: {rows.Count} groups from the cache, {total.Elapsed.TotalSeconds:0.0} s");
                Log.Detail($"Game data from the cache: {Counts(lastCat!, rows)}, {total.ElapsedMilliseconds} ms (cache read {readMs} ms, key {keyMs} ms; schema {hit.Schema})");
                WarnKept(hit);
                return;
            }
            // The cache's key changed (or --rebuild): the last cache serves while the game's tables are read again.
            GameModData built;
            try
            {
                using var gate = GameFileBuilds.Enter("Game modifiers");
                decided.TrySetResult();
                built = Build(game, schema, stats, last);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Game data: a file could not be read this time: {ex.Message.TrimEnd('.')} - {stands}, nothing is written, and the next launch reads the " +
                         "game's tables again.");
                return;
            }
            built.Key = key;
            built.Format = Format;
            var same = ReferenceEquals(built, last);           // every core table changed: the builder kept the whole last cache
            var cat = same ? lastCat! : new GameModCatalogue(built);
            built.GroupRows = GroupRows(cat);
            var pretend = GameModBuilder.PretendChanged.Count > 0 || GameModBuilder.PretendEmpty.Count > 0;
            if (last != null && !same && Shrank(last.GroupRows ?? GroupRows(lastCat!), built.GroupRows) is { Count: > 0 } lost)
            {
                if (!accept)
                {
                    Log.Warn($"GAME DATA SHRANK: {string.Join("; ", lost)} - the last cache (schema {last.Schema}, built {last.BuiltUtc:u}) stays in use and this build " +
                             $"is not written. If the game really lost them, accept the build: {AcceptCommand}");
                    return;
                }
                Log.Warn($"GAME DATA SHRANK: {string.Join("; ", lost)} - accepted by --accept: " +
                         (pretend ? "served for this run only (a --pretend build is never written)." : "this build replaces the last cache."));
            }
            if (same)
            {
                Log.Info($"Game modifiers: {built.GroupRows.Count} groups - the last cache kept whole (the game's core tables {string.Join(", ", built.TablesKept)} " +
                         $"no longer fit the schema), {total.Elapsed.TotalSeconds:0.0} s");
                Log.Detail($"Game data: the last cache kept whole: {Counts(cat, built.GroupRows)}; {total.ElapsedMilliseconds} ms; schema {built.Schema}, {schema}");
            }
            else
            {
                Set(cat);
                var t = built.Timing;
                Log.Info($"Game modifiers: {built.GroupRows.Count} groups read from the game's tables, {total.Elapsed.TotalSeconds:0.0} s");
                Log.Detail($"Game data read: {Counts(cat, built.GroupRows)}, {total.ElapsedMilliseconds} ms (index {t.GetValueOrDefault("index")}, tables {t.GetValueOrDefault("tables")}, " +
                           $"mods {t.GetValueOrDefault("mods")}, bases and .it files {t.GetValueOrDefault("bases")}, parts {t.GetValueOrDefault("parts")}, " +
                           $"text {t.GetValueOrDefault("texts")} ms; schema {built.Schema}, {schema})");
            }
            WarnKept(built);
            if (built.PartsNotRead.Count > 0)
            {
                Log.Warn("Game data: this build is not cached (a part was not read) - the next launch reads the game's tables again.");
                return;
            }
            if (pretend)
            {
                Log.Info("Game data: this build is not cached - a build made with --pretend-changed or --pretend-empty is never written, --accept or not.");
                return;
            }
            // The new build is served before the cache is written: a failed write loses nothing for this launch.
            try { WriteCache(built); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
            {
                Log.Warn($"Game data: the cache was not written: {ex.Message.TrimEnd('.')}; this launch uses the new build, the next one reads the tables again.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Game data", "the game's modifier tables not read" + (Current is null ? " - the modifier picker keeps RePoE's catalogue" : " - the last cache stands"), ex);
        }
    }

    static GameModData Build(GameInstall game, string schema, StatIndex? stats, GameModData? last)
    {
        var sw = Stopwatch.StartNew();
        using var tables = GameTables.Open(game, schema);
        var open = sw.ElapsedMilliseconds;
        sw.Restart();
        // One parse of stat_descriptions.csd a sitting: the Compendium's build just before this one (or after it) uses the same (GameFileBuilds).
        var stamp = GameFileBuilds.Stamp(game);
        var statTexts = GameFileBuilds.SharedStatTexts(stamp) ?? GameStatTexts.Load(tables);
        GameFileBuilds.Share(stamp, statTexts);
        var texts = GameModTexts.Load(stats, statTexts);
        var textLoad = sw.ElapsedMilliseconds;
        var data = GameModBuilder.Build(tables, texts, last);
        data.Timing["index"] = open;
        data.Timing["texts"] = data.Timing.GetValueOrDefault("texts") + textLoad;
        return data;
    }

    /// <summary>GAME TABLE CHANGED, and the parts not read: a WARN each, naming where the newer schema goes.</summary>
    static void WarnKept(GameModData d)
    {
        foreach (var part in d.PartsNotRead) Log.Warn($"Game data: {part}: not read - its table changed and there is no earlier cache");
        if (d.TablesKept.Count == 0) return;
        Log.Warn($"GAME TABLE CHANGED: {string.Join(", ", d.TablesKept)} - " +
                 (d.PartsNotRead.Count == 0 ? "their part is the last good cache's" : "their part is empty") +
                 $"; a newer schema is needed: put the new schema.min.json at {GameTables.PatchSchemaFile} (no rebuild of the app needed)");
    }

    /// <summary>Calls each Ready handler on its own, so one that throws is logged and stops nothing.</summary>
    static GameModCatalogue Set(GameModData data) => Set(new GameModCatalogue(data));

    static GameModCatalogue Set(GameModCatalogue c)
    {
        Current = c;
        if (Ready is { } ready)
            foreach (var h in ready.GetInvocationList().Cast<Action<GameModCatalogue>>())
            {
                try { h(c); }
                catch (Exception ex) { Log.Error("Game data", $"a handler of the game data failed: {h.Method.DeclaringType?.Name}.{h.Method.Name}", ex); }
            }
        return c;
    }

    /// <summary>
    /// The cache's key: the Core assembly's module version id (each new build of the app reads the tables once), the game's index file (size and
    /// time), the schema file's hash, RePoE's mods file's time and the trade stat list's hash.
    /// CLAUDE-CHOICE(cache-key-texts): RePoE's mods file and the trade stat list are in the key too, as the lines' text comes from them | IMPLIES:
    /// RePoE's weekly download reads the game's tables again once (in the background); the trade stat list, rewritten every 12 hours, does so only
    /// when its content changed (its SHA-256, not its time).
    /// </summary>
    static string Key(GameInstall game, string schema)
    {
        var index = new FileInfo(GameTables.IndexFile(game));
        string Stamp(string f) => File.Exists(f) ? File.GetLastWriteTimeUtc(f).Ticks.ToString() : "none";
        var stats = Paths.Data("cache", "trade-stats.json");
        return $"format {Format}|app {typeof(GameMods).Assembly.ManifestModule.ModuleVersionId}|index {index.Length} {index.LastWriteTimeUtc.Ticks}|schema {GameTables.Hash(schema)}" +
               $"|repoe {Stamp(Paths.Data("cache", "repoe-mods.min.json"))}|stats {(File.Exists(stats) ? GameTables.Hash(stats) : "none")}";
    }

    static GameModData? ReadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return null;
            // Shared for writing and deleting: another copy of the app (or the command line) may replace the file (File.Move) while this one reads it.
            using var s = GameTables.OpenShared(CacheFile);
            var d = JsonSerializer.Deserialize<GameModData>(s, Json);
            return d is { Format: Format } ? d : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"Game data: the cache {CacheFile} not read ({ex.Message}); the game's tables are read again.");
            return null;
        }
    }

    /// <summary>
    /// Writes the cache through a file of this process's own, then moves it over the cache. Throws when it cannot (the caller logs it).
    /// CLAUDE-CHOICE(cache-tmp-per-process): the temporary file is named for the process id, so two copies writing at once never share it | IMPLIES:
    /// a copy killed mid-write leaves a game-mods.json.&lt;pid&gt;.tmp behind in data/cache until the next run's start (GameFileBuilds.SweepTemp
    /// removes it once that process no longer runs).
    /// </summary>
    static void WriteCache(GameModData d)
    {
        var file = Paths.EnsureParent(CacheFile);
        var tmp = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            using (var s = File.Create(tmp)) JsonSerializer.Serialize(s, d, Json);
            File.Move(tmp, file, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Each group's rows over every class in scope (each class's groups, all its bases together).</summary>
    public static Dictionary<string, int> GroupRows(GameModCatalogue c)
    {
        var sum = new Dictionary<string, int>();
        foreach (var cls in c.Classes)
            foreach (var g in c.GroupsForClass(cls.Id))
                sum[g.Name] = sum.GetValueOrDefault(g.Name) + g.Rows;
        return sum;
    }

    /// <summary>"24 classes, 9000 entries; Base Prefix 1234, Base Suffix 1500, ...": each group's rows over every class in scope.</summary>
    public static string Counts(GameModCatalogue c) => Counts(c, c.Data.GroupRows ?? GroupRows(c));

    static string Counts(GameModCatalogue c, Dictionary<string, int> sum) =>
        $"{c.Classes.Count} classes, {c.Data.Entries.Count} entries; " + string.Join(", ", GameModCatalogue.Order(sum.Keys).Select(k => $"{k} {sum[k]}"));

    static readonly string[] Sources =
    [
        "Base", "Desecrated Modifiers", "Otherworldly", "The Genesis Tree Minion", "The Genesis Tree Caster", "Essence", "Perfect Essence / Alloy",
        "Corrupted", "Orb of Sacrifice", "Augment", "Bonded Modifiers",
    ];

    /// <summary>
    /// A group's source: its name without " Prefix" / " Suffix".
    /// CLAUDE-CHOICE(shrink-sources): every soul core's group (Thrud's Might ...) counts as one source, "soul cores", and the total is the sum of every
    /// group's rows over the classes | IMPLIES: a patch that renames one soul core does not trip GAME DATA SHRANK; one that empties them all does.
    /// </summary>
    public static string Source(string group)
    {
        var s = group.EndsWith(" Prefix", StringComparison.Ordinal) || group.EndsWith(" Suffix", StringComparison.Ordinal) ? group[..^7] : group;
        return Sources.Contains(s) ? s : "soul cores";
    }

    /// <summary>The last cache against a new build, source by source: each source that had rows and has none now, and - when the total fell by more
    /// than <see cref="ShrinkLimit"/> - the total and every source that fell. Empty when it did not shrink.</summary>
    public static List<string> Shrank(Dictionary<string, int> before, Dictionary<string, int> now)
    {
        static Dictionary<string, int> BySource(Dictionary<string, int> rows)
        {
            var d = new Dictionary<string, int>();
            foreach (var (g, n) in rows) d[Source(g)] = d.GetValueOrDefault(Source(g)) + n;
            return d;
        }
        var a = BySource(before);
        var b = BySource(now);
        var oldTotal = a.Values.Sum();
        var newTotal = b.Values.Sum();
        var totalFell = oldTotal > 0 && newTotal < oldTotal * (1 - ShrinkLimit);
        var lost = new List<string>();
        foreach (var s in Sources.Append("soul cores"))
        {
            var was = a.GetValueOrDefault(s);
            var isNow = b.GetValueOrDefault(s);
            if (was > 0 && isNow == 0) lost.Add($"{s} {was} -> 0");
            else if (totalFell && isNow < was) lost.Add($"{s} {was} -> {isNow}");
        }
        if (lost.Count > 0 || totalFell) lost.Add($"total {oldTotal} -> {newTotal} ({(newTotal - oldTotal) * 100.0 / Math.Max(1, oldTotal):+0;-0}%)");
        return lost;
    }
}

/// <summary>
/// The groups of a class or base, worked out from GameModData by the research's rules (GameModBuilder): the base's tags decide which mods can roll
/// (the first spawn tag it has), each group adds what puts it on the item (a bone, a tag a currency or soul core adds, an essence, an augment).
/// Families: one per group and stat set, tiers best first (item level, then the bigger roll), as ModTiers.FamiliesFor numbers them.
/// </summary>
public sealed partial class GameModCatalogue
{
    public GameModData Data { get; }
    readonly Dictionary<string, GameEntry> _entries;
    readonly ConcurrentDictionary<string, IReadOnlyList<GameModGroup>> _memo = new();

    public GameModCatalogue(GameModData data)
    {
        Data = data;
        _entries = new Dictionary<string, GameEntry>(StringComparer.Ordinal);
        foreach (var e in data.Entries) _entries.TryAdd(e.Id, e);
    }

    public IReadOnlyList<GameClass> Classes => Data.Classes;

    /// <summary>A class by the game's id ("Ring", "Warstaff") or its name ("Rings", "Quarterstaves"), or null.</summary>
    public GameClass? Class(string itemClass) =>
        Data.Classes.FirstOrDefault(c => c.Id.Equals(itemClass, StringComparison.OrdinalIgnoreCase) || c.Name.Equals(itemClass, StringComparison.OrdinalIgnoreCase));

    /// <summary>The class and base of a base's name, or null when it is not a base of a class in scope.</summary>
    public (GameClass Class, GameBase Base)? Base(string baseName)
    {
        foreach (var c in Data.Classes)
            if (c.Bases.FirstOrDefault(b => b.Name.Equals(baseName, StringComparison.OrdinalIgnoreCase)) is { } b) return (c, b);
        return null;
    }

    /// <summary>The groups a base can have, by its own tags (the price check's item). Empty when it is not a base of a class in scope.</summary>
    public IReadOnlyList<GameModGroup> GroupsForBase(string baseName) =>
        Base(baseName) is { } cb ? GroupsFor(cb.Class, cb.Base.Tags) : [];

    /// <summary>The groups for a class and tags given (a base's tags from elsewhere, e.g. ItemNames.Tags).</summary>
    public IReadOnlyList<GameModGroup> GroupsFor(string itemClass, IReadOnlyList<string> tags) =>
        Class(itemClass) is { } c ? GroupsFor(c, tags) : [];

    [GeneratedRegex("^(str|dex|int)(_dex|_int)*_armour$")] private static partial Regex Attribute();

    /// <summary>
    /// The class's kinds of base: its bases grouped by their attribute tag (str_armour, str_dex_armour ... - poe2db's pages per attribute), each with the
    /// tags most of its bases carry. CLAUDE-CHOICE(class-majority-tags): the research's reading - the tags more than half the kind's bases carry, so one
    /// odd base does not take dex_armour off every buckler; bases tagged demigods (unique-only, "Golden" bases) are left out of it.
    /// </summary>
    public IReadOnlyList<(string Kind, string[] Tags, int Bases)> Kinds(GameClass c)
    {
        var bases = c.Bases.Where(b => !b.Tags.Contains("demigods")).ToList();
        var list = new List<(string, string[], int)>();
        foreach (var g in bases.GroupBy(b => b.Tags.FirstOrDefault(t => Attribute().IsMatch(t)) ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var n = g.Count();
            var tags = g.SelectMany(b => b.Tags).Distinct().Where(t => g.Count(b => b.Tags.Contains(t)) * 2 > n).ToArray();
            list.Add((g.Key, tags, n));
        }
        return list;
    }

    /// <summary>The groups of a class, all its kinds of base together: every family any kind has, with the tiers of the kind that has the most.</summary>
    public IReadOnlyList<GameModGroup> GroupsForClass(string itemClass)
    {
        if (Class(itemClass) is not { } c) return [];
        return _memo.GetOrAdd("class|" + c.Id, _ =>
        {
            var perKind = Kinds(c).Select(k => GroupsFor(c, k.Tags)).ToList();
            if (perKind.Count == 1) return perKind[0];
            var names = Order(perKind.SelectMany(g => g.Select(x => x.Name)).Distinct());
            return names.Select(name =>
            {
                var groups = perKind.Select(g => g.FirstOrDefault(x => x.Name == name)).OfType<GameModGroup>().ToList();
                var families = ModTiers.Union(groups.Select(g => g.Families));
                return new GameModGroup(name, families, families.Sum(f => f.Tiers.Count));
            }).ToList();
        });
    }

    static readonly string[] SoulOrder = ["destruction", "soul", "berserking", "marksman", "decay", "chronomancy"];

    /// <summary>
    /// The conquerors' groups (domain bloodmark): each conqueror's tag and the name of the Bloodvial that adds his modifiers (bases.json:
    /// ConquerorsReforgeKarui = Bloodvial of Komaki ...). Dillon 12-22 01:31 UTC: "t167 your sand disks are vampiric is missing along with other komaki
    /// modifiers". CLAUDE-CHOICE(conqueror-groups): all four conquerors, as his first words were "the new mods from 1.0 on gear"; a group is named
    /// after the Bloodvial; the two amulet suffixes tagged Rithva's and Sevira's are in both groups | IMPLIES: the picker's category list gains
    /// "Bloodvial of Komaki Suffix" and the like on the classes they roll on.
    /// </summary>
    public static readonly (string Tag, string Name)[] Conquerors =
    [
        ("conquerors_karui_mod", "Bloodvial of Komaki"), ("conquerors_ezomyte_mod", "Bloodvial of Eldra"),
        ("conquerors_maraketh_mod", "Bloodvial of Rithva"), ("conquerors_vampire_mod", "Bloodvial of Sevira"),
    ];

    /// <summary>The groups for a class and tags, in poe2db's order.</summary>
    public IReadOnlyList<GameModGroup> GroupsFor(GameClass c, IReadOnlyList<string> tags)
    {
        var tagSet = tags.ToHashSet(StringComparer.Ordinal);
        return _memo.GetOrAdd(c.Id + "|" + string.Join(",", tagSet.OrderBy(t => t, StringComparer.Ordinal)), _ =>
        {
            var items = new List<(string Group, GameEntry E, string Label)>();
            bool Can(GameEntry e, params string[] extra)
            {
                if (extra.Length == 0) return e.Spawns(tagSet);
                var with = new HashSet<string>(tagSet, StringComparer.Ordinal);
                foreach (var x in extra) with.Add(x);
                return e.Spawns(with);
            }
            static string Side(GameEntry e) => e.Gen == GameModBuilder.GenPrefix ? " Prefix" : e.Gen == GameModBuilder.GenSuffix ? " Suffix" : "";
            var affixes = Data.Entries.Where(e => e.Gen is GameModBuilder.GenPrefix or GameModBuilder.GenSuffix).ToList();
            foreach (var e in affixes.Where(e => e.Domain == GameModBuilder.DomainItem && !e.EssenceOnly && Can(e))) items.Add(("Base" + Side(e), e, e.Name));
            if (c.Desecrated)
                foreach (var e in affixes.Where(e => e.Domain == GameModBuilder.DomainDesecrated && Can(e))) items.Add(("Desecrated Modifiers" + Side(e), e, e.Name));
            if (c.OtherworldlyTags.Length > 0)
                foreach (var e in affixes.Where(e => e.Domain == GameModBuilder.DomainDesecrated && !Can(e) && Can(e, c.OtherworldlyTags)))
                    items.Add(("Otherworldly" + Side(e), e, e.Name));
            foreach (var (tag, title) in new[] { ("genesis_tree_minion", "The Genesis Tree Minion"), ("genesis_tree_caster", "The Genesis Tree Caster") })
                if (c.GenesisTags.Contains(tag))
                    foreach (var e in affixes.Where(e => e.Domain == GameModBuilder.DomainItem && e.HasTag(tag) && Can(e, tag))) items.Add((title + Side(e), e, e.Name));
            foreach (var sc in c.SoulCoreTags.OrderBy(s => Array.IndexOf(SoulOrder, s.Tag) < 0 ? 99 : Array.IndexOf(SoulOrder, s.Tag)))
                foreach (var e in affixes.Where(e => e.Domain == GameModBuilder.DomainItem && e.HasTag(sc.Tag) && Can(e, sc.Tag))) items.Add((sc.Name + Side(e), e, e.Name));
            foreach (var (tag, title) in Conquerors)
                foreach (var e in affixes.Where(e => e.Domain == GameModBuilder.DomainBloodmark && e.ImplicitTags.Contains(tag) && Can(e))) items.Add((title + Side(e), e, e.Name));
            foreach (var r in c.Essences)
                if (_entries.TryGetValue(r.Mod, out var e)) items.Add(((r.Perfect ? "Perfect Essence / Alloy" : "Essence") + Side(e), e, r.Essence));
            foreach (var e in Data.Entries.Where(e => e.Domain == GameModBuilder.DomainItem && e.Gen == GameModBuilder.GenCorrupted && Can(e))) items.Add(("Corrupted", e, e.Name));
            foreach (var e in Data.Entries.Where(e => e.Domain == GameModBuilder.DomainItem && e.Gen == GameModBuilder.GenUnique && Can(e))) items.Add(("Orb of Sacrifice", e, e.Name));
            foreach (var id in c.Augments) if (_entries.TryGetValue(id, out var e)) items.Add(("Augment", e, e.Name));
            foreach (var id in c.Bonded) if (_entries.TryGetValue(id, out var e)) items.Add(("Bonded Modifiers", e, e.Name));

            return Order(items.Select(i => i.Group).Distinct())
                .Select(name =>
                {
                    var mine = items.Where(i => i.Group == name).ToList();
                    return new GameModGroup(name, Families(name, mine.Select(i => (i.E, i.Label)).ToList()), mine.Count);
                }).ToList();
        });
    }

    /// <summary>poe2db's order of the groups (the research's ORDER), then any other name.</summary>
    public static List<string> Order(IEnumerable<string> names)
    {
        string[] order =
        [
            "Base Prefix", "Base Suffix", "Desecrated Modifiers Prefix", "Desecrated Modifiers Suffix", "Otherworldly Prefix", "Otherworldly Suffix",
            "The Genesis Tree Minion Prefix", "The Genesis Tree Minion Suffix", "The Genesis Tree Caster Prefix", "The Genesis Tree Caster Suffix",
            "Bloodvial of Komaki Suffix", "Bloodvial of Eldra Suffix", "Bloodvial of Rithva Suffix", "Bloodvial of Sevira Suffix",
        ];
        string[] tail = ["Essence Prefix", "Essence Suffix", "Essence", "Perfect Essence / Alloy Prefix", "Perfect Essence / Alloy Suffix",
            "Perfect Essence / Alloy", "Corrupted", "Orb of Sacrifice", "Augment", "Bonded Modifiers"];
        var list = names.ToList();
        int Rank(string n)
        {
            var i = Array.IndexOf(order, n);
            if (i >= 0) return i;
            var j = Array.IndexOf(tail, n);
            return j >= 0 ? 1000 + j : 500;
        }
        return list.Select((n, i) => (n, i)).OrderBy(x => Rank(x.n)).ThenBy(x => x.i).Select(x => x.n).ToList();
    }

    /// <summary>
    /// A group's families: its entries put together by their game stats, tiers best first. Kind and Generation as the picker reads them (ModKinds);
    /// each line's trade id the kind the group is searched by.
    /// CLAUDE-CHOICE(trade-kind-by-group): Desecrated and Otherworldly lines take the site's "desecrated." id, every other affix group its "explicit."
    /// id - each falling back to the explicit id, then any id the site has for the text.
    /// The lead's round 9 fixes: Corrupted and Orb of Sacrifice lines take only an "enchant." id, Augment lines only a "rune." id, Bonded lines only the
    /// site's "Bonded: <text>" rune id; with none the line has no trade stat (grayed in the picker, never searched as an explicit or plain augment line).
    /// </summary>
    static IReadOnlyList<ModFamily> Families(string group, List<(GameEntry E, string Label)> items)
    {
        var (kind, prefer, gen) = group switch
        {
            _ when group.StartsWith("Desecrated", StringComparison.Ordinal) || group.StartsWith("Otherworldly", StringComparison.Ordinal) => (ModKinds.Desecrated, "desecrated.", ""),
            _ when group.StartsWith("Essence", StringComparison.Ordinal) || group.StartsWith("Perfect Essence", StringComparison.Ordinal) => (ModKinds.Essence, "explicit.", ""),
            "Corrupted" or "Orb of Sacrifice" => (ModKinds.Corrupted, "enchant.", "corrupted"),
            "Augment" or "Bonded Modifiers" => (ModKinds.Augment, "rune.", "augment"),
            _ => (ModKinds.Regular, "explicit.", ""),
        };
        var families = new List<ModFamily>();
        foreach (var g in items.GroupBy(i => string.Join(",", i.E.Stats.OrderBy(s => s, StringComparer.Ordinal))))
        {
            var tiers = g.DistinctBy(i => (i.E.Id, i.Label)).OrderByDescending(i => i.E.Level).ThenByDescending(i => i.E.Max.Sum(x => (double)Math.Abs(x))).ToList();
            var best = tiers[0].E;
            var side = gen.Length > 0 ? gen : best.Gen == GameModBuilder.GenPrefix ? "prefix" : best.Gen == GameModBuilder.GenSuffix ? "suffix" : "";
            var lines = best.Lines.Select(l => Line(l, group, prefer)).ToList();
            var k = kind == ModKinds.Regular && lines.Count > 1 ? ModKinds.Hybrid : kind;
            families.Add(new ModFamily($"{group}|{side}|{g.Key}", k, side, lines,
                tiers.Select((i, n) => new FamilyTier(n + 1, i.E.Level, i.Label.Length > 0 ? i.Label : group, i.E.Lines.Select(l => l.Text).ToList())).ToList()) { Group = group });
        }
        return families;
    }

    static ModLine Line(GameLine l, string group, string prefer)
    {
        var ids = l.TradeIds;
        var text = l.TradeText.Length > 0 ? l.TradeText : HashText(l.Text);
        if (group == "Bonded Modifiers")
        {
            // The site lists a bonded line as "Bonded: # to maximum Life" under ids of its own (212 in its rune group), so its id is looked up by that text.
            ids = GameMods.TradeStats is { } stats ? GameModTexts.IdsFor(stats, l.Text, l.Stats, "Bonded: ") : [];
            var bonded = ids.FirstOrDefault(x => x.StartsWith(prefer, StringComparison.Ordinal));
            text = bonded is not null && GameMods.TradeStats?.TextForKey(bonded[(bonded.IndexOf('.') + 1)..]) is { Length: > 0 } siteText ? siteText : "Bonded: " + text;
        }
        // An augment's, bonded or corruption's line takes only its own kind's id (no explicit fallback).
        var ownKindOnly = group is "Augment" or "Bonded Modifiers" or "Corrupted" or "Orb of Sacrifice";
        var id = ids.FirstOrDefault(x => x.StartsWith(prefer, StringComparison.Ordinal))
                 ?? (ownKindOnly ? null : ids.FirstOrDefault(x => x.StartsWith("explicit.", StringComparison.Ordinal)) ?? ids.FirstOrDefault())
                 ?? "";
        var note = id.Length == 0 ? (l.Note == "no text yet" ? l.Note : "no trade stat") : l.Note;
        // reduced-as-site-increased: the site's "increased" stat, the game's own words in the picker's list.
        var negated = l.Negated && id.Length > 0;
        return new ModLine(id, text) { GameStats = l.Stats, Note = note, Negated = negated, ShownText = negated ? HashText(l.Text) : null };
    }

    [GeneratedRegex(@"\(-?\d+(?:\.\d+)?--?\d+(?:\.\d+)?\)|\d+(?:\.\d+)?")] private static partial Regex Numbers();

    static string HashText(string text) => Numbers().Replace(text, "#");
}
