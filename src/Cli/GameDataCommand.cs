using System.Diagnostics;
using PoE2PriceTool;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

/// <summary>
/// game-data: the release-day run (Dillon 12-06 10:04: "on release day we're going to probably spend an hour like running this") - RePoE's two files, Path of Building 2's unique files and
/// the trade site's stats and items lists asked for again (one request each, SourceRefresh), the Compendium's five data sets built again from the game's
/// own files into data/game, the manifest's counts and check lines printed, and last the learned check (marks written): what of data/learned-from-copies.json the
/// game's files, RePoE and the trade site's lists now have ("learned from copies: 4 bases (3 now in the game files), ... - left: ..."). The game
/// read-only. Switches: --game &lt;dir&gt;, --accept (write a set even when GAME DATA SHRANK), --check (build in memory, print, write nothing: no source
/// asked again, no learned check), --start-check (what the app's start runs: the game-mods check, then the game-data check through the same gate -
/// builds only what changed; no source asked again).
/// Its checks (GameDataChecks, nothing asked, nothing written but a star given with --star / --unstar): rolls &lt;mod id&gt;..., attributes, favourites,
/// unique-base &lt;name&gt;.
/// game-data skill &lt;name&gt; [--levels 1,20]: one gem of data/game/skills.json printed (see <see cref="Skill"/>): the file only, nothing built.
/// </summary>
static class GameDataCommand
{
    public static async Task<int> Run(string[] args)
    {
        if (args.Length > 0 && Poe2DbCommand.Commands.Contains(args[0])) return await Poe2DbCommand.Run(args);
        if (args.Length > 0 && args[0] == "skill") return Skill(args.Skip(1).ToArray());
        Log.Line += Console.WriteLine;
        // The checks of the data the Compendium and the crafting page read (data/game and config only; no game, no request).
        if (args.Length > 0 && args[0] is "rolls" or "attributes" or "favourites" or "unique-base") return GameDataChecks.Run(args);
        var accept = args.Contains("--accept");
        var check = args.Contains("--check");
        var gameAt = Array.IndexOf(args, "--game") is var gi && gi >= 0 && gi + 1 < args.Length ? args[gi + 1] : null;
        var game = gameAt != null ? GameInstall.At(gameAt, "--game") : GameInstall.Find(null);
        Console.WriteLine($"game: {game?.ToString() ?? "not found"}");
        var sw = Stopwatch.StartNew();
        if (args.Contains("--start-check"))
        {
            if (game is null) return 1;
            var mods = GameMods.Start(game);
            await GameData.CheckAtStartAsync(game);
            await mods;
            Console.WriteLine($"start-up checks done in {sw.ElapsedMilliseconds} ms; game-mods: {(GameMods.Current is { } c ? GameMods.Counts(c) : "none")}; data/game: " +
                              (GameData.Current?.Manifest is { } cm ? GameData.CountsLine(cm) : "not built this time"));
            return 0;
        }
        if (check)
        {
            if (game is null) return 1;
            GameDataSet set;
            try { set = GameData.BuildOnly(game); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Console.WriteLine($"not built: {ex.Message}");
                return 1;
            }
            var checkCode = Print(set, sw, check: true);
            Console.WriteLine("--check: no source asked again and no learned check (nothing written)");
            return checkCode;
        }

        // The release-day re-read. CLAUDE-CHOICE(re-read-order): the five sources are asked for first, then the game's files read, then the learned check
        // | IMPLIES: data/game's modifier wording (GameDataBuilder reads RePoE's mods file) and, with no Path of Building 2 on this PC, the uniques'
        // lines come from the files asked for in this same run, and the learned check sees everything the run brought in.
        var e = new Engine();
        // CLAUDE-CHOICE(re-read-app-running): while a copy of the window app runs (as tiers-check --fix looks for it), the re-read does not ask the trade
        // site's two lists - the app keeps its own request guard and refreshes them itself; RePoE is still asked | IMPLIES: the command line's requests
        // never add to the app's unseen in the trade site's 5-per-10-s data limit; with the app open, the trade lists the re-read's learned check reads are
        // the app's copies in data/cache.
        var appRunning = System.Diagnostics.Process.GetProcessesByName("PoE2PriceTool.App").Length > 0;
        Console.WriteLine("sources (RePoE and the trade site one request each, Path of Building 2's unique files one a file, whatever the age of their " +
                          $"copies in data/cache, {SourceRefresh.PerSource.TotalSeconds:0} s each at most; then poe2db.tw's pages last checked over " +
                          $"{PoE2PriceTool.Poe2Db.Poe2DbSite.ReleaseDayAge.TotalHours:0} hour ago, one at a time {PoE2PriceTool.Poe2Db.Poe2DbSite.Pace.TotalSeconds:0} s " +
                          "apart, about 5 minutes for all of them):");
        foreach (var o in await SourceRefresh.AllAsync(e.Guard, e.Trade, askTrade: !appRunning,
                     // 12-11 (round 27): the message said the app refreshes both lists at its start when over 12 hours old - true of the stats list only;
                     // the items list is read at start from its copy whatever its age (Engine.cs, CLAUDE-CHOICE(items-list-no-start-request)).
                     tradeSkipped: "the app is running (close it and run this again to ask them; the app refreshes the stats list itself at its start " +
                                   "when its copy is over 12 hours old, and the items list only when a copy holds something no list knows)"))
            Console.WriteLine("  " + o.Line);
        int code;
        // CLAUDE-CHOICE(re-read-without-game): with no game found, the sources are still asked for and the learned check still runs (the run ends 1) |
        // IMPLIES: the learned check line is the last line of every re-read, against data/game as it was when the game's files could not be read.
        if (game is null)
        {
            Console.WriteLine("the game's files not read: the game was not found (--game <dir> names its folder)");
            code = 1;
        }
        else
        {
            var set = await GameData.LoadAsync(game, rebuild: true, accept: accept);
            code = Print(set, sw, check: false);
            // poe2db's weights matched again to the modifiers just built (the pages were read with the sources above; no request here).
            Console.WriteLine("poe2db.tw " + ModWeights.Rebuild().Line);
        }
        string learned;
        // CLAUDE-CHOICE(re-read-writes-marks): the re-read's learned check writes its marks to learned-from-copies.json (Supersede, merged under the
        // lock as the app's start does); only "learned --check" is dry | IMPLIES: after the release-day re-read the app reads the marked file at once.
        try { (learned, _) = await e.LearnedCheckFromDiskAsync(write: true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            learned = $"learned from copies: not checked ({ex.GetType().Name}: {ex.Message})";
        }
        Console.WriteLine(learned);
        return code;
    }

    /// <summary>
    /// game-data skill &lt;name&gt; [--levels 1,20]: the gems of data/game/skills.json whose name is the name given (or holds it, when none is
    /// exactly it) - kind, tags, uncut gem, gem cutting groups, weapon types, sources and the tooltip lines at the levels asked (1 and the gem's
    /// last level when not given). Reads the file only: no game file, no request.
    /// </summary>
    static int Skill(string[] args)
    {
        var levelsAt = Array.IndexOf(args, "--levels");
        var asked = levelsAt >= 0 && levelsAt + 1 < args.Length
            ? args[levelsAt + 1].Split(',').Select(x => int.TryParse(x, out var n) ? n : -1).Where(n => n > 0).ToList()
            : null;
        var words = args.Where((a, i) => !a.StartsWith("--", StringComparison.Ordinal) && (levelsAt < 0 || i != levelsAt + 1)).ToList();
        var name = string.Join(" ", words);
        if (name.Length == 0) { Console.WriteLine("game-data skill <name> [--levels 1,20]"); return 1; }
        var skills = GameData.Read()?.Skills;
        if (skills is null) { Console.WriteLine($"no skills file of format {GameData.Format} at {GameData.FileOf("skills")} - run game-data first"); return 1; }
        var gems = skills.Gems.Where(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (gems.Count == 0) gems = skills.Gems.Where(g => g.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (gems.Count == 0) { Console.WriteLine($"no gem named \"{name}\" in {skills.Gems.Count} gems"); return 1; }
        foreach (var g in gems)
        {
            Console.WriteLine($"== {g.Name} ({g.Kind}; {g.Id})");
            Console.WriteLine($"   tags: {string.Join(", ", g.Tags)}; colour {g.Colour}; tier {g.Tier}; min level {g.MinLevel}; levels 1-{g.MaxLevel}");
            Console.WriteLine($"   uncut: level {g.UncutLevel}{(g.UncutGem.Length > 0 ? $" - {g.UncutGem}" : "")}{(g.UncutNote.Length > 0 ? $" ({g.UncutNote})" : "")}");
            Console.WriteLine($"   gem cutting groups: {(g.CraftingTypes.Count > 0 ? string.Join(", ", g.CraftingTypes) : "none")}");
            Console.WriteLine($"   weapon types: {(g.WeaponTypes.Count > 0 ? string.Join(", ", g.WeaponTypes) : "none")}{(g.WeaponText.Length > 0 ? $" (\"{g.WeaponText}\")" : "")}");
            if (g.Sources.Count == 0) Console.WriteLine($"   source: {g.SourceNote}");
            foreach (var s in g.Sources)
                Console.WriteLine($"   source {s.Kind}: {(s.Names.Count > 0 ? string.Join(", ", s.Names.Take(12)) + (s.Names.Count > 12 ? $" ... ({s.Names.Count})" : "") : "-")}" +
                                  (s.Detail.Length > 0 ? $" [{s.Detail}]" : ""));
            if (g.Skill is { } sk) Console.WriteLine($"   skill: {sk.Id} - {sk.Short}");
            if (g.SupportText.Length > 0) Console.WriteLine($"   support: {g.SupportText}");
            var want = asked ?? (g.Levels.Count > 0 ? new[] { g.Levels[0].Level, g.Levels[^1].Level }.Distinct().ToList() : []);
            foreach (var l in g.Levels.Where(l => want.Contains(l.Level)))
            {
                Console.WriteLine($"   -- level {l.Level} (requires level {l.RequiredLevel}){(l.Label != null ? $" [{l.Label}]" : "")}");
                foreach (var p in l.Props) Console.WriteLine($"      {p}");
                foreach (var line in l.Lines) Console.WriteLine($"      | {line.Replace("\n", " / ")}");
                foreach (var s in l.Sets ?? [])
                {
                    Console.WriteLine($"      {(s.Label.Length > 0 ? s.Label : "(another set)")}:");
                    foreach (var p in s.Props) Console.WriteLine($"         {p}");
                    foreach (var line in s.Lines) Console.WriteLine($"         | {line.Replace("\n", " / ")}");
                }
            }
        }
        return 0;
    }

    /// <summary>The build's manifest (counts, timings, check lines); 1 when a set was not built or was held back (GAME DATA SHRANK, not accepted).</summary>
    static int Print(GameDataSet? set, Stopwatch sw, bool check)
    {
        Console.WriteLine($"done in {sw.ElapsedMilliseconds} ms{(check ? " (--check: nothing written)" : "")}");
        Console.WriteLine(GameTables.SchemaChoice);
        if (set?.Manifest is not { } m) { Console.WriteLine("no game data (see the log lines above)"); return 1; }
        Console.WriteLine($"schema {m.Schema}; built {m.BuiltUtc:u}; key {(m.Key.Length > 0 ? m.Key : "(none: a set kept its last file - the next load builds again)")}");
        foreach (var name in GameData.Names)
        {
            var file = GameData.FileOf(name);
            var size = File.Exists(file) ? $"{new FileInfo(file).Length:N0} bytes" : "not there";
            var counts = m.Counts.GetValueOrDefault(name);
            Console.WriteLine($"  {name,-10} {file} ({size}): " + (counts is null ? "no counts" : string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value:N0}"))));
        }
        Console.WriteLine("timings (ms): " + string.Join(", ", m.TimingsMs.Select(kv => $"{kv.Key} {kv.Value}")));
        foreach (var line in m.Checks) Console.WriteLine(line);
        return m.Checks.Any(l => l.StartsWith("NOT BUILT", StringComparison.Ordinal) || l.StartsWith("GAME DATA SHRANK", StringComparison.Ordinal) && !l.EndsWith("accepted by --accept", StringComparison.Ordinal)) ? 1 : 0;
    }
}
