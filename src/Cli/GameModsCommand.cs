using System.Diagnostics;
using PoE2PriceTool;
using PoE2PriceTool.GameFiles;

/// <summary>
/// game-mods: the modifier groups read from the game's own files, without the engine (no request to any site; the game read-only). Dillon 12-06 07:43:
/// "try and find them in the game files" - this prints what the tool found, to compare with poe2db's pages and the research's counts.
/// Switches: --rebuild (ignore the cache), --game <dir>, --accept (write the build even when GAME DATA SHRANK - run on patch day after looking at the
/// counts; implies --rebuild), --pretend-changed A,B (those tables treated as changed; never cached), --pretend-empty Desecrated (the build leaves out
/// the desecrated-domain mods, to see GAME DATA SHRANK; never cached, --accept or not).
/// </summary>
static class GameModsCommand
{
    public static async Task<int> Run(string[] args)
    {
        Log.Line += Console.WriteLine;
        var rebuild = args.Contains("--rebuild");
        // CLAUDE-CHOICE(accept-rebuilds): --accept reads the tables again even when the cache's key is unchanged | IMPLIES: "game-mods --accept" always
        // writes a fresh build (one read of the tables, about a minute), never only re-serves the cache.
        var accept = args.Contains("--accept");
        if (accept) rebuild = true;
        var gameAt = Array.IndexOf(args, "--game") is var gi && gi >= 0 && gi + 1 < args.Length ? args[gi + 1] : null;
        var pretendAt = Array.IndexOf(args, "--pretend-changed");
        if (pretendAt >= 0 && pretendAt + 1 < args.Length)
        {
            GameModBuilder.PretendChanged = args[pretendAt + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            rebuild = true;
        }
        var emptyAt = Array.IndexOf(args, "--pretend-empty");
        if (emptyAt >= 0 && emptyAt + 1 < args.Length)
        {
            var parts = args[emptyAt + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Any(p => !p.Equals("Desecrated", StringComparison.OrdinalIgnoreCase))) { Console.WriteLine("--pretend-empty takes Desecrated only"); return 1; }
            GameModBuilder.PretendEmpty = parts;
            rebuild = true;
        }
        var cls = args.Where((a, i) => !a.StartsWith("--", StringComparison.Ordinal) && (i == 0 || args[i - 1] is not ("--game" or "--pretend-changed" or "--pretend-empty"))).FirstOrDefault();
        var game = gameAt != null ? GameInstall.At(gameAt, "--game") : GameInstall.Find(null);
        Console.WriteLine($"game: {game?.ToString() ?? "not found"}");
        var sw = Stopwatch.StartNew();
        // The sitting stays open until the command ends: the list of stats with no text below takes the build's parse of stat_descriptions.csd
        // instead of opening the game's index and parsing it again (finding 2: 1.39 GB at its peak before).
        using var sitting = GameFileBuilds.Hold();
        await GameMods.Start(game, null, rebuild, accept);
        Console.WriteLine($"ready in {sw.ElapsedMilliseconds} ms");
        Console.WriteLine(GameTables.SchemaChoice);   // the app writes it to log.txt only (Log.Detail)
        Console.WriteLine($"cache {GameMods.CacheFile}: {(File.Exists(GameMods.CacheFile) ? $"{new FileInfo(GameMods.CacheFile).Length} bytes, written {File.GetLastWriteTime(GameMods.CacheFile):HH:mm:ss}" : "none")}");
        if (GameMods.Current is not { } c) { Console.WriteLine("no game data (see the log line above)"); return 1; }
        Console.WriteLine($"serving: key {c.Data.Key}");
        Console.WriteLine($"counts: {GameMods.Counts(c)}");

        var lines = c.Data.Entries.SelectMany(e => e.Lines).ToList();
        Console.WriteLine($"entries {c.Data.Entries.Count}, lines {lines.Count}: no text yet {lines.Count(l => l.Note == "no text yet")}, numbers RePoE's {lines.Count(l => l.Note.StartsWith("the numbers"))}, " +
                          $"no trade stat {lines.Count(l => l.TradeIds.Length == 0)}; renderer check {c.Data.RenderEqual} of {c.Data.RenderChecked} lines equal RePoE's; " +
                          $"schema {c.Data.Schema}; built {c.Data.BuiltUtc:u}" + (c.Data.TablesKept.Count > 0 ? $"; TABLES KEPT FROM THE LAST CACHE: {string.Join(", ", c.Data.TablesKept)}" : ""));
        NoTextWhy(c, game);

        if (cls is null)
        {
            Console.WriteLine("Rows per group as poe2db counts them (prefix/suffix; one number when the group has no side). A class with kinds of base");
            Console.WriteLine("(armour by attribute) shows each kind, then all its bases together (families counted once, with the most tiers).");
            foreach (var gc in c.Classes)
            {
                var kinds = c.Kinds(gc);
                if (kinds.Count > 1)
                    foreach (var k in kinds) Console.WriteLine($"  {gc.Name + " [" + (k.Kind.Length > 0 ? k.Kind : "no attribute") + "]",-38} {Cells(c.GroupsFor(gc, k.Tags))}");
                Console.WriteLine($"  {gc.Name + (kinds.Count > 1 ? " [all]" : ""),-38} {Cells(c.GroupsForClass(gc.Id))}");
            }
            return 0;
        }

        var target = c.Class(cls);
        var groups = target != null ? c.GroupsForClass(target.Id) : c.GroupsForBase(cls);
        if (groups.Count == 0) { Console.WriteLine($"\"{cls}\" is not a class or base in scope; classes: {string.Join(", ", c.Classes.Select(x => x.Id))}"); return 1; }
        Console.WriteLine(target != null ? $"{target.Name} ({target.Id}), {target.Bases.Count} bases" : $"base {cls}");
        foreach (var g in groups)
        {
            Console.WriteLine($"== {g.Name}: {g.Rows} rows, {g.Families.Count} families");
            foreach (var f in g.Families)
            {
                Console.WriteLine($"   {f.Kind,-10} {f.Generation,-9} {f.Shown}   [{string.Join("; ", f.Lines.Select(l => (l.StatId.Length > 0 ? l.StatId : "-") + " <- " + string.Join("+", l.GameStats) + (l.Note.Length > 0 ? " MARKED: " + l.Note : "")))}]");
                foreach (var t in f.Tiers) Console.WriteLine($"        T{t.Number,-2} ilvl {t.Level,-3} {t.Name}: {t.Text}");
            }
        }
        return 0;
    }

    /// <summary>Each stat still shown as its id ("no text yet"), with why the game's stat_descriptions.csd gives it no line (the build's parse when this run built, else read again, read-only).</summary>
    static void NoTextWhy(GameModCatalogue c, GameInstall? game)
    {
        var left = c.Data.Entries.SelectMany(e => e.Lines.Where(l => l.Note == "no text yet").SelectMany(l => l.Stats).Select(s => (Stat: s, E: e)))
            .GroupBy(x => x.Stat).Select(g => (g.Key, First: g.First().E, Count: g.Count())).ToList();
        if (left.Count == 0) return;
        GameStatTexts? st = null;
        if (game is { Kind: GameInstall.Bundles } && GameTables.SchemaFile() is { } schema)
            try { st = GameFileBuilds.SharedStatTexts(GameFileBuilds.Stamp(game)) ?? Read(game, schema); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Console.WriteLine($"no text yet: the game's stat descriptions not read ({ex.Message})"); }
        Console.WriteLine($"no text yet, by stat ({left.Count} stats): " + string.Join("; ", left.Select(x =>
        {
            var i = Array.IndexOf(x.First.Stats, x.Key);
            var why = st is null ? "the game's stat descriptions not read" : st.Why(x.Key, x.First.Min[i], x.First.Max[i]) is { Length: > 0 } w ? w : "described alone, not with its modifier's other stats";
            return $"{x.Key} x{x.Count} (e.g. {x.First.Id}): {why}";
        })));
    }

    static GameStatTexts? Read(GameInstall game, string schema)
    {
        using var gate = GameFileBuilds.Enter("game-mods: the stats with no text");
        using var t = GameTables.Open(game, schema);
        return GameStatTexts.Load(t);
    }

    static string Cells(IReadOnlyList<GameModGroup> groups)
    {
        var cells = new List<string>();
        foreach (var g in groups.GroupBy(g => g.Name.EndsWith(" Prefix") ? g.Name[..^7] : g.Name.EndsWith(" Suffix") ? g.Name[..^7] : g.Name))
        {
            var p = g.FirstOrDefault(x => x.Name.EndsWith(" Prefix"))?.Rows ?? 0;
            var s = g.FirstOrDefault(x => x.Name.EndsWith(" Suffix"))?.Rows ?? 0;
            var x = g.FirstOrDefault(x => x.Name == g.Key)?.Rows ?? 0;
            var v = (p > 0 || s > 0 ? $"{p}/{s}" : "") + (x > 0 ? (p > 0 || s > 0 ? "+" : "") + x : "");
            cells.Add($"{g.Key} {v}");
        }
        return string.Join(" | ", cells);
    }
}
