using System.Diagnostics;
using System.Text.Json;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The Compendium's data, read from the game's own files (Dillon 12-06 10:04: "pretty much everything else I'd love to pull from the game ... on
/// release day we're going to probably spend an hour like running this"): data/game/modifiers.json, bases.json, uniques.json, skills.json, areas.json
/// and manifest.json (counts, check lines, timings, the key they were built for). Built by GameDataBuilder in one run over one open index.
///
/// The Compendium's API:
///   <see cref="LoadAsync"/>(game, rebuild, accept) - returns at once with a Task (never blocks the UI thread). The files are read from data/game when
///     they were built for this game, this schema and this build of the app (the manifest's key: as game-mods.json's); else the game's files are read
///     again in the background, the files written, and the new sets returned. The task's GameDataSet holds the five sets (each null when its file is
///     missing) and the manifest; the task's result is null only when there is neither a game nor any earlier file.
///   <see cref="Read"/>() - the files as they are on disk, without looking at the game (null sets where a file is missing).
///   <see cref="BuildOnly"/>(game) - one build in memory, nothing written (the command line's game-data --check).
///   <see cref="CheckAtStartAsync"/>(game) - the engine's start, after the game-mods check: builds only when the game's key changed.
///   <see cref="AcceptAsync"/>(game, set) - the Compendium's Accept for a set held back by GAME DATA SHRANK (also one kept earlier).
///   <see cref="KeepAsync"/>(set) - the Compendium's "Keep the old file": remembered in the manifest for these game files.
/// Every build passes the gate it shares with GameMods' rebuild (GameFileBuilds): the two never read the game's files at once.
/// The command line's "game-data" forces a rebuild and prints the manifest (src/Cli/GameDataCommand.cs).
/// Read-only to the game: everything goes through GameTables (opened for reading, shared); only data/game is written, each file through a temporary
/// file of this process's own moved over it.
/// </summary>
public static class GameData
{
    /// <summary>The files' shape number. CLAUDE-CHOICE(game-data-format): bumped by hand when a set's shape changes; a manifest of another format is
    /// read as missing (the files are built again) | IMPLIES: an older copy of the app ignores newer files rather than misreading them.
    /// Format 2 (12-06): skills.json's gems gain their tooltip lines per level, sources, weapon types, gem cutting groups and uncut level.
    /// CLAUDE-CHOICE(format-2-all-files): the one shared number is bumped (all five files say 2), not a number for skills.json alone | IMPLIES: the
    /// first start of this build rebuilds every data/game file once (as any new app build already does: the key holds the app's build).</summary>
    public const int Format = 2;

    /// <summary>
    /// GAME DATA SHRANK: a set whose row count falls by more than this against the last manifest is not written (its last file stays) without --accept.
    /// CLAUDE-CHOICE(game-data-shrink): 20%, game-mods' limit, per file | IMPLIES: a patch that really removes over a fifth of a set needs
    /// "game-data --accept" once.
    /// </summary>
    public const double ShrinkLimit = 0.20;

    public const string AcceptCommand = "dotnet run --project src/Cli -- game-data --accept";

    /// <summary>The six sets' file names (data/game/&lt;name&gt;.json), in build order.</summary>
    public static readonly string[] Names = ["modifiers", "bases", "uniques", "skills", "areas", "keywords"];

    public static string Folder => Paths.Data("game");
    public static string FileOf(string name) => Path.Combine(Folder, name + ".json");
    public static string ManifestFile => FileOf("manifest");

    static readonly object Gate = new();
    static Task<GameDataSet?>? _running;
    static bool _runningIsCheck;
    static bool _resolving;

    static readonly Func<string, bool> AcceptNone = _ => false, AcceptAll = _ => true;

    /// <summary>The last set loaded or built in this process, or null.</summary>
    public static GameDataSet? Current { get; private set; }

    /// <summary>
    /// The five sets: from data/game when the manifest's key is this game's, this schema's and this app build's, else built again from the game's files
    /// (in the background - the task runs on the thread pool). rebuild: build even when the key matches (the command line). accept: write a set even
    /// when GAME DATA SHRANK. A plain load while a load runs gets that load's task; a rebuild, or a load while the start-up check runs, runs after it.
    /// Never throws (logged); null only with no game and no earlier files.
    /// </summary>
    public static Task<GameDataSet?> LoadAsync(GameInstall? game, bool rebuild = false, bool accept = false) =>
        Begin(game, rebuild, accept ? AcceptAll : AcceptNone, check: false);

    /// <summary>The Compendium's accept line (finding 6): the sets built again, the one named written even though GAME DATA SHRANK - the command line's
    /// "game-data --accept" for that set only.
    /// CLAUDE-CHOICE(accept-one-set): the line's Accept takes only its own set; another set that shrank stays held back with a line of its own |
    /// IMPLIES: two shrunk sets need two clicks, each after reading its own counts.</summary>
    public static Task<GameDataSet?> AcceptAsync(GameInstall? game, string set) =>
        Begin(game, rebuild: true, name => name == set, check: false);

    /// <summary>
    /// The Compendium's "Keep the old file" (the second check of 12-06, N2): the set's last file stays and the choice is written to the manifest
    /// (Kept, with the game's files' key), so no load builds over it and no line asks again until the game's files change. When no other set is held
    /// back, the manifest gets its key back, so the next open reads data/game as it is. Returns the set as it now stands (null when there is no manifest).
    /// CLAUDE-CHOICE(keep-remembered): a keep lasts until the game's files (or the app's build or the schema - the key's other parts) change; then the
    /// next build compares against the kept file's rows again and asks again if it still shrank | IMPLIES: an app update asks once more; the
    /// command line's "game-data --accept" (or AcceptAsync) still takes the new build and clears the keep.
    /// </summary>
    public static async Task<GameDataSet?> KeepAsync(string set)
    {
        Task? running;
        lock (Gate) running = _running is { IsCompleted: false } r ? r : null;
        if (running != null) await running.ConfigureAwait(false);
        return await Task.Run(() =>
        {
            lock (Gate)
            {
                if (ReadManifest() is not { } m) return Current;
                if (m.Shrank.Remove(set, out var rows)) m.Kept[set] = new KeptRows(rows.Was, rows.Now, m.BuiltKey);
                if (m.Shrank.Count == 0 && m.Key.Length == 0 && m.BuiltKey.Length > 0 && !m.Checks.Any(l => l.StartsWith("NOT BUILT", StringComparison.Ordinal)))
                    m.Key = m.BuiltKey;
                try { WriteFile(ManifestFile, m); }
                catch (WriteFailed ex)
                {
                    Log.Warn($"Game data (Compendium): the keep of {set} not remembered - {ex.Target} could not be written ({ex.InnerException?.Message.TrimEnd('.')}); the next open asks again.");
                }
                Log.Info($"Game data (Compendium): the game's {set} shrank from {rows?.Was} to {rows?.Now} - the old file kept for these game files (not asked again until they change).");
                return Current = (Current ?? Read()) is { } c ? c with { Manifest = m } : null;
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// The start-up check (finding 6): after the start-up game-mods check (GameMods.Start, which the engine calls first) has taken the builders' gate or
    /// ended, the game's key is compared with data/game's; the sets are built (through the same gate, GameFileBuilds) only when it is another, and
    /// <see cref="Current"/> is then the new build - the price check's bases.json no longer waits for the Compendium to open after a patch. When the key
    /// is the same nothing is read. Never throws.
    /// CLAUDE-CHOICE(start-check-built-key): "the key changed" is against the key the last build was made for (the manifest's BuiltKey), whether or not
    /// every set was written | IMPLIES: a set held back (GAME DATA SHRANK, a table changed, a busy bundle) is not built again at every start - it is at
    /// the Compendium's open, as before, until accepted.
    /// CLAUDE-CHOICE(start-check-holds-sets): a start-up build keeps the five sets in memory as Current, as a Compendium open does (about 35 MB) |
    /// IMPLIES: the price check reads the game's bases and uniques from it at once, and the Compendium's first open reads nothing again.
    /// </summary>
    public static Task CheckAtStartAsync(GameInstall? game) => Task.Run(async () =>
    {
        try
        {
            await GameMods.Decided.ConfigureAwait(false);
            await Begin(game, rebuild: false, AcceptNone, check: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error("Game data (Compendium)", "the start-up check of data/game failed", ex);
        }
    });

    static Task<GameDataSet?> Begin(GameInstall? game, bool rebuild, Func<string, bool> accept, bool check)
    {
        lock (Gate)
        {
            Resolve();
            if (_running is { IsCompleted: false } running)
            {
                if (check || !rebuild && accept == AcceptNone && !_runningIsCheck) return running;
                return running.ContinueWith(_ => Begin(game, rebuild, accept, check), TaskScheduler.Default).Unwrap();
            }
            _runningIsCheck = check;
            return _running = Task.Run(() => Run(game, rebuild, accept, check));
        }
    }

    /// <summary>LibGGPK3's files are loaded from the app's folder by name (a referencing app's deps.json does not list them - GameMods.Start's reason).</summary>
    static void Resolve()
    {
        if (_resolving) return;
        _resolving = true;
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
            name.Name is "LibBundle3" or "SystemExtensions" && Path.Combine(AppContext.BaseDirectory, name.Name + ".dll") is var f && File.Exists(f)
                ? ctx.LoadFromAssemblyPath(f) : null;
    }

    static GameDataSet? Run(GameInstall? game, bool rebuild, Func<string, bool> accept, bool check)
    {
        var total = Stopwatch.StartNew();
        try
        {
            GameFileBuilds.SweepTemp(Folder, Names.Append("manifest").Select(n => n + ".json"));
            var last = ReadManifest();
            GameDataSet? Stand(string why, bool warn = false)
            {
                if (check)
                {
                    Log.Detail($"Game data (Compendium), the start-up check: {why} - nothing built.");
                    return Current;
                }
                var set = Read();
                var line = $"Game data (Compendium): {why} - " + (set is null ? "no earlier files." : "the files in data/game stand.");
                if (warn) Log.Warn(line);
                else Log.Info(line);
                return Current = set;
            }
            // CLAUDE-CHOICE(start-check-after-first-build): the start-up check builds nothing while data/game has never been built (no manifest at all)
            // | IMPLIES: with Settings' LoadAllAtStart off, an app whose Compendium was never opened still never reads data/game (CompendiumView's
            // compendium-load-on-open); with it on (the default), the load at start (MainWindow.Preload.cs) builds it at the first start; once built,
            // data/game is kept up to the game's files from every start.
            if (check && !File.Exists(ManifestFile)) return Stand("data/game was never built (the Compendium not opened yet)");
            if (game is null) return Stand("the game was not found");
            // CLAUDE-CHOICE(game-data-bundles-only): as game-mods, the standalone client's Content.ggpk is not read | IMPLIES: a standalone install
            // uses whatever files data/game already has.
            if (game.Kind != GameInstall.Bundles) return Stand($"{game} is the standalone client's Content.ggpk, not read yet");
            var schema = GameTables.SchemaFile();
            Log.Detail(GameTables.SchemaChoice);
            if (schema is null) return Stand($"no schema.min.json found - put one at {GameTables.PatchSchemaFile}");
            string key;
            try { key = Key(game, schema); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Stand($"the key could not be worked out ({ex.Message.TrimEnd('.')})"); }
            if (!rebuild && last?.Key == key && Names.All(n => File.Exists(FileOf(n))))
            {
                if (check)
                {
                    Log.Detail("Game data (Compendium), the start-up check: data/game was built for this game's files - nothing to build.");
                    return Current;
                }
                // Built (or read) for this key earlier in this run of the app - the start-up check's build: not read again.
                if (Current?.Manifest?.Key == key) return Current;
                var cached = Read();
                Log.Info($"Game data (Compendium): from data/game, {total.Elapsed.TotalSeconds:0.0} s");
                return Current = cached;
            }
            if (check && last?.BuiltKey == key)
            {
                Log.Detail("Game data (Compendium), the start-up check: the last build was made for this game's files (a set was held back: " +
                           string.Join("; ", last.Checks.Where(l => l.StartsWith("GAME DATA SHRANK", StringComparison.Ordinal) || l.StartsWith("NOT BUILT", StringComparison.Ordinal))) +
                           ") - it is built again when the Compendium opens.");
                return Current;
            }
            // The start-up check built for this key earlier in this run of the app and held a shrunk set back: the Compendium's open shows that build
            // (and its accept line) instead of building the same again; a set NOT BUILT (a busy bundle) is still tried again.
            if (!rebuild && Current?.Manifest is { } cm && cm.BuiltKey == key && cm.Shrank.Count > 0 &&
                !cm.Checks.Any(l => l.StartsWith("NOT BUILT", StringComparison.Ordinal))) return Current;
            if (check) Log.Info("Game data (Compendium): the game's files changed since data/game was built - building it again in the background.");
            GameDataSet built;
            try { built = BuildAndWrite(game, schema, key, last, accept, write: true, allowFetch: !check); }
            catch (WriteFailed ex)
            {
                // Finding 8: a write that failed says so - not "a game file could not be read".
                return Stand($"{ex.Target} could not be written ({ex.InnerException?.Message.TrimEnd('.')}); the sets written before it are the new build's, " +
                             "the manifest is the last one, so the next load builds again", warn: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Stand($"a game file could not be read this time ({ex.Message.TrimEnd('.')}); nothing written, the next load tries again");
            }
            Log.Info($"Game data (Compendium): built from the game's files in {total.Elapsed.TotalSeconds:0.0} s - " + CountsLine(built.Manifest!));
            foreach (var line in built.Manifest!.Checks)
                if (line.StartsWith("GAME DATA SHRANK", StringComparison.Ordinal) || line.StartsWith("NOT BUILT", StringComparison.Ordinal) || line.Contains("GAME TABLE CHANGED") ||
                    line.Contains("BELOW 99%") || line.Contains("FORMAT 2 FAILED") || line.Contains("DESCRIPTION FILES NOT READ") ||
                    line.StartsWith("SKILL LINES: NOT BUILT", StringComparison.Ordinal)) Log.Warn("Game data (Compendium): " + line);
                else Log.Detail("Game data (Compendium): " + line);
            Current = built;
            // poe2db's weights are built against data/game/modifiers.json: on the first start after a new data format, ModWeights.StartAsync ran while
            // this build was still going and found none to build against (his app's log, 12-06 16:52:00: "weights not built (no data/game/modifiers.json)"),
            // so with no weights yet they are built now from the saved pages - no request.
            if (ModWeights.Current is null)
                _ = Task.Run(() =>
                {
                    try { Log.Info("poe2db.tw weights, after the game data build: " + ModWeights.Rebuild().Line); }
                    catch (Exception ex) { Log.Error("ModWeights", "the weights not built after the game data build", ex); }
                });
            return built;
        }
        catch (Exception ex)
        {
            Log.Error("Game data (Compendium)", "the game's data not built - the files in data/game stand", ex);
            return Current = Read();
        }
    }

    /// <summary>One build in memory, nothing written: the sets and the manifest the run would write (the command line's --check). Throws when the game's
    /// index cannot be opened.</summary>
    public static GameDataSet BuildOnly(GameInstall game)
    {
        Resolve();
        var schema = GameTables.SchemaFile() ?? throw new FileNotFoundException($"no schema.min.json found - put one at {GameTables.PatchSchemaFile}");
        return BuildAndWrite(game, schema, Key(game, schema), ReadManifest(), AcceptNone, write: false, allowFetch: false);
    }

    static GameDataSet BuildAndWrite(GameInstall game, string schema, string key, GameDataManifest? last, Func<string, bool> accept, bool write, bool allowFetch)
    {
        var sw = Stopwatch.StartNew();
        // Path of Building 2's unique files found (and, allowFetch, fetched) before the gate and the game's index are taken: a slow GitHub never holds
        // the game-mods build up. A check build (game-data --check, the start-up check) never fetches, so it writes nothing to data/cache either.
        var pob2 = Pob2Uniques.Find(allowFetch);
        // A fetch just made changes the source's identity: the key is worked out again so this build is written for it (not built again at the next start).
        if (pob2.At?.FetchLine.Length > 0) key = Key(game, schema);
        var pob2Ms = sw.ElapsedMilliseconds;
        GameDataBuilder.Result res;
        string schemaVersion;
        long openMs, waitMs;
        // Finding 2: one build from the game's files at a time (GameMods' rebuild waits here too), and one parse of stat_descriptions.csd a sitting.
        using (GameFileBuilds.Enter("Game data (Compendium)"))
        {
            waitMs = sw.ElapsedMilliseconds - pob2Ms;
            var stamp = GameFileBuilds.Stamp(game);
            using (var t = GameTables.Open(game, schema))
            {
                openMs = sw.ElapsedMilliseconds - pob2Ms - waitMs;
                schemaVersion = t.SchemaVersion;
                res = GameDataBuilder.Build(t, Paths.Data("cache", "repoe-mods.min.json"), game.Folder, GameFileBuilds.SharedStatTexts(stamp), pob2);
            }
            GameFileBuilds.Share(stamp, res.StatTexts);
            res.StatTexts = null;   // freed with the build when the gate is left (unless the next build of the sitting takes it)
        }
        var index = new FileInfo(GameTables.IndexFile(game));
        var m = new GameDataManifest
        {
            Format = Format, BuiltUtc = DateTime.UtcNow, GameIndexBytes = index.Length, GameIndexWriteUtc = index.LastWriteTimeUtc, Schema = schemaVersion,
            SchemaFile = schema, SchemaSha256 = GameTables.Hash(schema), Checks = [.. res.Checks],
        };
        if (pob2Ms >= 1) m.TimingsMs["pob2Files"] = pob2Ms;
        if (waitMs >= 100) m.TimingsMs["waited"] = waitMs;
        m.TimingsMs["index"] = openMs;
        foreach (var (k, v) in res.TimingsMs) m.TimingsMs[k] = v;
        var sets = new Dictionary<string, object?>
        {
            ["modifiers"] = res.Modifiers, ["bases"] = res.Bases, ["uniques"] = res.Uniques, ["skills"] = res.Skills, ["areas"] = res.Areas,
            ["keywords"] = res.Keywords,
        };
        var complete = true;
        var writeSw = Stopwatch.StartNew();
        foreach (var name in Names)
        {
            var lastCounts = last?.Counts.GetValueOrDefault(name);
            if (sets[name] is null)
            {
                // Not built (its table changed, a file not read): the last file stays, with its counts.
                complete = false;
                if (lastCounts != null) m.Counts[name] = lastCounts;
                sets[name] = null;
                continue;
            }
            var counts = res.Counts.GetValueOrDefault(name) ?? [];
            var was = lastCounts?.GetValueOrDefault("rows") ?? 0;
            var now = counts.GetValueOrDefault("rows");
            if (was > 0 && now < was * (1 - ShrinkLimit))
            {
                var line = $"GAME DATA SHRANK: {name} {was} -> {now} rows ({(now - was) * 100.0 / was:+0;-0}%)";
                // Kept by him for these same game files (KeepAsync): held back again without asking, the keep carried over.
                if (!accept(name) && last?.Kept.GetValueOrDefault(name) is { } kept && kept.Key == key)
                {
                    m.Checks.Add(line + " - the last file kept (his choice in the Compendium, for these game files); accept the build: " + AcceptCommand);
                    m.Kept[name] = kept with { Now = now };
                    m.Counts[name] = lastCounts!;
                    sets[name] = null;
                    continue;
                }
                if (!accept(name))
                {
                    m.Checks.Add(line + $" - the last file stays and this build of it is not written. If the game really lost them, accept the build: {AcceptCommand}" +
                                 " (or the Compendium's Accept)");
                    m.Shrank[name] = new ShrankRows(was, now);
                    m.Counts[name] = lastCounts!;
                    complete = false;
                    sets[name] = null;
                    continue;
                }
                m.Checks.Add(line + " - accepted by --accept");
            }
            m.Counts[name] = counts;
            if (write) m.Bytes[name] = WriteFile(FileOf(name), sets[name]!);
        }
        m.TimingsMs["write"] = writeSw.ElapsedMilliseconds;
        m.TimingsMs["total"] = sw.ElapsedMilliseconds;
        // CLAUDE-CHOICE(game-data-incomplete-key): a run that kept any set's last file writes the manifest without its key | IMPLIES: the next load
        // reads the game's files again (as game-mods does when a part was not read), until every set is built - or --accept takes a shrunk one.
        m.Key = complete ? key : "";
        m.BuiltKey = key;
        if (write) WriteFile(ManifestFile, m);
        // The sets not built this time are the files on disk.
        T? Disk<T>(string name, object? built) where T : class => built as T ?? (write ? ReadFile<T>(FileOf(name)) : null);
        return new GameDataSet(m, Disk<ModifiersFile>("modifiers", sets["modifiers"]), Disk<BasesFile>("bases", sets["bases"]), Disk<UniquesFile>("uniques", sets["uniques"]),
            Disk<SkillsFile>("skills", sets["skills"]), Disk<AreasFile>("areas", sets["areas"]), Disk<KeywordsFile>("keywords", sets["keywords"]));
    }

    /// <summary>"modifiers 16911, bases 5072, uniques 449, skills 1075, areas 448": each set's rows.</summary>
    public static string CountsLine(GameDataManifest m) =>
        string.Join(", ", Names.Select(n => $"{n} {(m.Counts.GetValueOrDefault(n)?.GetValueOrDefault("rows") is { } r ? r.ToString() : "-")}"));

    /// <summary>The files on disk (each set null when its file is missing or not readable), or null when there is no file at all.</summary>
    public static GameDataSet? Read() => ReadFolder(Folder);

    /// <summary>A set kept in another folder, read as data/game is (T116: data\backups\game_0.5_before_1.0, the 0.5 data the Compendium's "New in 1.0"
    /// sections compare with - CompendiumBaseline), or null when the folder has none of the files.</summary>
    /// <remarks>anyFormat: a kept copy is read whatever format wrote it (T116: a later copy of the app may write data/game in a new format; the
    /// kept 0.5 names and words still read) - CLAUDE-CHOICE(compendium-baseline-any-format) | IMPLIES: a field a later format renamed reads empty there.</remarks>
    public static GameDataSet? ReadFolder(string folder, bool anyFormat = false)
    {
        string In(string name) => Path.Combine(folder, name + ".json");
        var set = new GameDataSet(ReadFile<GameDataManifest>(In("manifest"), anyFormat) is { } m && (anyFormat || m.Format == Format) ? m : null,
            ReadFile<ModifiersFile>(In("modifiers"), anyFormat), ReadFile<BasesFile>(In("bases"), anyFormat), ReadFile<UniquesFile>(In("uniques"), anyFormat),
            ReadFile<SkillsFile>(In("skills"), anyFormat), ReadFile<AreasFile>(In("areas"), anyFormat), ReadFile<KeywordsFile>(In("keywords"), anyFormat));
        return set is { Manifest: null, Modifiers: null, Bases: null, Uniques: null, Skills: null, Areas: null, Keywords: null } ? null : set;
    }

    /// <summary>A kept copy's manifest alone (any format), or null.</summary>
    public static GameDataManifest? ReadManifestIn(string folder) => ReadFile<GameDataManifest>(Path.Combine(folder, "manifest.json"), anyFormat: true);

    /// <summary>"index &lt;bytes&gt; &lt;time&gt;" - the game files a manifest was built from (its key's part for the game's index; the key's other parts
    /// change with every build of the app). "" when it has none.</summary>
    public static string GameFilesOf(GameDataManifest m)
    {
        var key = m.Key.Length > 0 ? m.Key : m.BuiltKey;
        return key.Split('|').FirstOrDefault(p => p.StartsWith("index ", StringComparison.Ordinal)) ?? "";
    }

    static GameDataManifest? ReadManifest() => ReadFile<GameDataManifest>(ManifestFile) is { Format: Format } m ? m : null;

    /// <summary>A file's own format number (each set's and the manifest's "format").</summary>
    static int? FormatOf(object o) => o switch
    {
        ModifiersFile f => f.Format, BasesFile f => f.Format, UniquesFile f => f.Format, SkillsFile f => f.Format, AreasFile f => f.Format,
        KeywordsFile f => f.Format, GameDataManifest f => f.Format, _ => null,
    };

    /// <summary>One file of data/game read shared, or null (logged) when it is not there, does not read or is of another format - the readers of a single
    /// set (GameBasesSource) use it too, so every reader skips a file of another format alike.</summary>
    internal static T? ReadFile<T>(string file, bool anyFormat = false) where T : class
    {
        try
        {
            if (!File.Exists(file)) return null;
            // Shared: another copy of the app (or the command line) may replace the file while this one reads it.
            T? value;
            using (var s = GameTables.OpenShared(file)) value = JsonSerializer.Deserialize<T>(s, GameDataJson.Options);
            // Finding 5: a set of another format (an older or newer copy of the app wrote it) is not read, as a manifest of another format is not
            // (ReadManifest, quietly: the files are then built again).
            if (!anyFormat && value is not null and not GameDataManifest && FormatOf(value) is { } f && f != Format)
            {
                Log.Warn($"Game data (Compendium): {file} is format {f}, this copy of the app reads format {Format} - not read.");
                return null;
            }
            return value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"Game data (Compendium): {file} not read ({ex.Message})");
            return null;
        }
    }

    /// <summary>Writes through a file of this process's own (&lt;file&gt;.&lt;pid&gt;.tmp), then moves it over the file - never an empty or half file.
    /// Returns the bytes written. A file not written throws <see cref="WriteFailed"/> naming it (finding 8); a temporary file a crash leaves is
    /// removed at the next run's start (GameFileBuilds.SweepTemp).</summary>
    static long WriteFile(string file, object value)
    {
        var tmp = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            Paths.EnsureParent(file);
            using (var s = File.Create(tmp)) JsonSerializer.Serialize(s, value, value.GetType(), GameDataJson.Options);
            var bytes = new FileInfo(tmp).Length;
            File.Move(tmp, file, true);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            try { File.Delete(tmp); } catch (Exception dx) when (dx is IOException or UnauthorizedAccessException) { }
            throw new WriteFailed(file, ex);
        }
    }

    /// <summary>A file of data/game not written: which, and why (InnerException).</summary>
    sealed class WriteFailed(string target, Exception inner) : Exception($"{target} not written: {inner.Message}", inner)
    {
        public string Target => target;
    }

    /// <summary>
    /// The key the files are built for: the format, this app build's Core module version id, the game's index file (size and time) and the schema
    /// file's hash - game-mods.json's key without RePoE's and the trade site's files, which no set here is made from - and what the uniques' lines are
    /// read from (Pob2Uniques.Identity: his Path of Building 2's folder, version and files' date, or the download's shas), so an update of either
    /// builds the sets again at the next start, and only then.
    /// </summary>
    static string Key(GameInstall game, string schema)
    {
        var index = new FileInfo(GameTables.IndexFile(game));
        return $"format {Format}|app {typeof(GameData).Assembly.ManifestModule.ModuleVersionId}|index {index.Length} {index.LastWriteTimeUtc.Ticks}|schema {GameTables.Hash(schema)}" +
               $"|pob2 {Pob2Uniques.Identity()}";
    }
}
