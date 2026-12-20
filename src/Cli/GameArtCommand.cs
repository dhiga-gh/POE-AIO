using System.Diagnostics;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.GameArt;

/// <summary>
/// game-art: the game's own pictures exported as PNG through the app's art cache (GameArt: read from the game's bundles read-only, decoded in our own
/// code, cached in data/cache/art). Prints each picture's format, size and time, the formats found, the time per file and the peak memory.
///   game-art [--out &lt;dir&gt;] [--game &lt;dir&gt;] [--sample N]
///            [--path &lt;dds path&gt;] [--base &lt;name&gt;] [--skill &lt;name&gt;] [--unique &lt;name&gt;] [--icon &lt;trade icon url&gt;]  (each may repeat)
///   --sample N: N of each kind - bases (RePoE's released equipment), currency, skill icons, uniques, trade icon URLs (from trade-static.json).
/// Starts no engine and makes no request: a trade icon URL is decoded as a string only.
/// </summary>
static class GameArtCommand
{
    public static async Task<int> Run(string[] args)
    {
        Log.Line += Console.WriteLine;
        string? Opt(string name) => Array.IndexOf(args, name) is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        IEnumerable<string> All(string name) => args.Select((a, i) => (a, i)).Where(x => x.a == name && x.i + 1 < args.Length).Select(x => args[x.i + 1]);
        var outDir = Opt("--out");
        var sample = int.TryParse(Opt("--sample"), out var n) ? n : 0;
        if (Opt("--game") is { } gameAt) GameArtFiles.Game = GameInstall.At(gameAt, "--game");
        var game = GameArtFiles.Game;
        Console.WriteLine($"game: {game?.ToString() ?? "not found"}");
        Console.WriteLine($"cache: {GameArtPaths.CacheDir}");
        if (game is null) return 1;
        var startPeak = Process.GetCurrentProcess().PeakWorkingSet64;
        var startWs = Environment.WorkingSet;

        var wanted = new List<(string Kind, string Label, string? Path)>();
        foreach (var p in All("--path")) wanted.Add(("path", Path.GetFileNameWithoutExtension(p), GameArtPaths.Normalize(p)));
        foreach (var b in All("--base")) wanted.Add(("base", b, GameArtPaths.ForName(b)));
        foreach (var u in All("--icon")) wanted.Add(("icon", Path.GetFileNameWithoutExtension(u.Split('?')[0]), GameArtPaths.FromIcon(u)));

        var sw = Stopwatch.StartNew();
        var skillNames = All("--skill").ToList();
        var uniqueNames = All("--unique").ToList();
        if (skillNames.Count > 0 || uniqueNames.Count > 0 || sample > 0)
        {
            var skills = await GameArtNames.AllAsync(skills: true);
            var uniques = await GameArtNames.AllAsync(skills: false);
            Console.WriteLine($"names: {skills.Count} skills with an icon, {uniques.Count} uniques with art ({sw.ElapsedMilliseconds} ms; {GameArtNames.SkillIconsFile})");
            if (GameArtFiles.LastOpen is { } names) Console.WriteLine($"  that open: {names.OpenMs} ms to open the index, working set peak {names.WorkingSetPeak / 1048576} MB");
            foreach (var s in skillNames) wanted.Add(("skill", s, await GameArtNames.SkillIconAsync(s)));
            foreach (var u in uniqueNames) wanted.Add(("unique", u, await GameArtNames.UniqueArtAsync(u)));
            if (sample > 0)
            {
                foreach (var (name, path) in Spread(skills.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)), sample))
                    wanted.Add(("skill", name, path));
                foreach (var (name, path) in Spread(uniques.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)), sample))
                    wanted.Add(("unique", name, path));
            }
        }
        if (sample > 0)
        {
            var (bases, currency) = RePoE();
            foreach (var (name, path) in Spread(bases, sample)) wanted.Add(("base", name, path));
            foreach (var (name, path) in Spread(currency, sample)) wanted.Add(("currency", name, path));
            foreach (var (name, path) in Spread(TradeIcons(), sample)) wanted.Add(("icon", name, path));
        }
        foreach (var w in wanted.Where(w => w.Path is null)) Console.WriteLine($"  NO PATH  {w.Kind,-8} {w.Label}");

        var paths = wanted.Where(w => w.Path != null).Select(w => w.Path!).Distinct().ToList();
        var cachedBefore = paths.Count(p => GameArtFiles.Cached(p) != null);
        Console.WriteLine($"pictures: {paths.Count} paths ({cachedBefore} already in the cache)");
        sw.Restart();
        var lastBefore = GameArtFiles.LastOpen;
        var files = (await GameArtFiles.PngsAsync(paths)).ToDictionary(x => x.Path, x => x.Png);
        var totalMs = sw.ElapsedMilliseconds;
        await GameArtFiles.WhenIdle;
        var open = GameArtFiles.LastOpen != lastBefore ? GameArtFiles.LastOpen : null;

        if (open != null)
        {
            foreach (var m in open.Items)
                Console.WriteLine($"  {m.Format,-28} {m.Width,4}x{m.Height,-4} {m.Ms,7:0.0} ms {m.PngBytes,8:N0} B  {m.Path}{(m.Via != m.Path ? "  (via " + m.Via + ")" : "")}");
            Console.WriteLine($"formats: {string.Join(", ", open.Formats.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x{kv.Value}"))}");
            if (open.Made > 0)
            {
                var png = open.Items.Sum(i => (long)i.PngBytes);
                Console.WriteLine($"made {open.Made}, not in the game {open.Missing}, not decoded {open.Failed}; per file {open.MakeMs / (double)open.Made:0.0} ms " +
                                  $"(read, decode, PNG, write); PNG {png / (double)open.Items.Count / 1024:0.0} KB a file = {png * 100.0 / open.Items.Count / 1048576:0.00} MB per 100");
            }
            if (open.Error != null) Console.WriteLine($"open: NOT OPENED - {open.Error}");
            if (open.ReadFailed + open.WriteFailed + open.Failed > 0)
                Console.WriteLine($"failed: {open.ReadFailed} not read from the game, {open.Failed} not decoded, {open.WriteFailed} not written to the cache (each in the log)");
            if (open.BackOffUntilUtc is { } back) Console.WriteLine($"backing off: no open of the index for pictures before {back.ToLocalTime():HH:mm:ss}");
            Console.WriteLine($"un-premultiplied: {open.Unpremultiplied} of {open.Made}");
            Console.WriteLine($"open: waited {open.WaitMs} ms, index opened in {open.OpenMs} ms, all {open.TotalMs} ms; working set {open.WorkingSetBefore / 1048576} MB before, " +
                              $"{open.WorkingSetOpened / 1048576} MB once opened, {open.WorkingSetPeak / 1048576} MB at its peak (sampled), {open.WorkingSetAfter / 1048576} MB after");
        }
        else Console.WriteLine(cachedBefore == paths.Count ? "open: none (every picture was in the cache)"
            : $"open: none - {paths.Count - cachedBefore} pictures not made (failed lately or backing off; see the log)");
        Console.WriteLine($"after the batch: {Memory()}");
        var live = GC.GetTotalMemory(forceFullCollection: true);
        Console.WriteLine($"after a full collection: managed {live / 1048576} MB live; {Memory()}");
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Console.WriteLine($"after an aggressive collection: {Memory()}");
        Console.WriteLine($"all pictures: {totalMs} ms; process working set peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB " +
                          $"(at the start {startPeak / 1048576} MB, working set {startWs / 1048576} MB)");

        var missing = 0;
        if (outDir != null) Directory.CreateDirectory(outDir);
        foreach (var w in wanted.Where(w => w.Path != null))
        {
            var png = files.GetValueOrDefault(w.Path!);
            if (png is null) { missing++; Console.WriteLine($"  NO PICTURE {w.Kind,-8} {w.Label} ({w.Path})"); continue; }
            if (outDir is null) continue;
            var name = $"{w.Kind}-{string.Concat(w.Label.Select(c => char.IsLetterOrDigit(c) ? c : '_'))}.png";
            File.Copy(png, Path.Combine(outDir, name), overwrite: true);
        }
        if (outDir != null) Console.WriteLine($"exported {wanted.Count(w => w.Path != null) - missing} to {outDir}");
        return missing == 0 ? 0 : 1;
    }

    /// <summary>The process's memory: working set, private bytes, the managed heap's committed bytes (the rest of private bytes is native: LibBundle3's
    /// and oo2core's own allocations, the runtime).</summary>
    static string Memory()
    {
        using var p = Process.GetCurrentProcess();
        var gc = GC.GetGCMemoryInfo();
        return $"working set {p.WorkingSet64 / 1048576} MB, private {p.PrivateMemorySize64 / 1048576} MB, managed committed {gc.TotalCommittedBytes / 1048576} MB " +
               $"(heap {gc.HeapSizeBytes / 1048576} MB, of it large objects {GC.GetGCMemoryInfo().GenerationInfo[3].SizeAfterBytes / 1048576} MB)";
    }

    /// <summary>n items spread evenly through a list (all when it has fewer).</summary>
    static IEnumerable<(string Name, string Path)> Spread(IEnumerable<(string Name, string Path)> items, int n)
    {
        var list = items.ToList();
        if (list.Count <= n) return list;
        return Enumerable.Range(0, n).Select(i => list[(int)((long)i * list.Count / n)]);
    }

    /// <summary>RePoE's released equipment bases and currency with their art (the cached base_items.min.json; no download).</summary>
    static (List<(string, string)> Bases, List<(string, string)> Currency) RePoE()
    {
        var bases = new List<(string, string)>();
        var currency = new List<(string, string)>();
        var file = Paths.Data("cache", "repoe-base_items.min.json");
        if (!File.Exists(file)) { Console.WriteLine($"  no {file}: no base or currency samples"); return (bases, currency); }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var equipment = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "One Hand Sword", "Two Hand Sword", "One Hand Mace", "Two Hand Mace", "Spear", "Dagger", "Warstaff", "Wand", "Staff", "Bow", "Crossbow",
            "Sceptre", "Talisman", "Shield", "Focus", "Quiver", "Helmet", "Body Armour", "Boots", "Gloves", "Ring", "Amulet", "Belt",
            "TowerShield", "Targe", "CrestShield",   // CLAUDE-CHOICE(shield-classes-1.0)
        };
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var b = p.Value;
            if (b.ValueKind != JsonValueKind.Object || !b.TryGetProperty("release_state", out var rs) || rs.GetString() != "released") continue;
            var name = b.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
            var cls = b.TryGetProperty("item_class", out var c) ? c.GetString() ?? "" : "";
            var dds = b.TryGetProperty("visual_identity", out var vi) && vi.TryGetProperty("dds_file", out var d) ? d.GetString() : null;
            if (name.Length == 0 || GameArtPaths.Normalize(dds) is not { } path) continue;
            if (equipment.Contains(cls)) bases.Add((name, path));
            else if (cls == "StackableCurrency") currency.Add((name, path));
        }
        return (bases.DistinctBy(x => x.Item2).ToList(), currency.DistinctBy(x => x.Item2).ToList());
    }

    /// <summary>The trade site's icon URLs in the cached trade-static.json, each with the art path decoded from it.</summary>
    static List<(string, string)> TradeIcons()
    {
        var list = new List<(string, string)>();
        var file = Paths.Data("cache", "trade-static.json");
        if (!File.Exists(file)) return list;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "\"image\"\\s*:\\s*\"([^\"]+)\""))
        {
            var url = m.Groups[1].Value.Replace("\\/", "/");
            if (GameArtPaths.FromIcon(url) is { } path) list.Add((Path.GetFileNameWithoutExtension(url), path));
        }
        return list.DistinctBy(x => x.Item2).ToList();
    }
}
