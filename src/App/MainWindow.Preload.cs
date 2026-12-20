using System.Diagnostics;
using System.IO;
using System.Windows;
using PoE2PriceTool.App.Campaign;
using PoE2PriceTool.App.Compendium;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameArt;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// THE LOAD AT START (Dillon 12-06 16:48: "I'd love for it to do the read. Like, I'm seeing a lot of like waiting here. I don't know if there's a way to like
/// just load this at the start when you open the app ... I don't want to sit here waiting, to be completely honest." and "maybe like a setting as well to
/// get it to like load all this data immediately. And if it causes a bunch of lag, then like, and a bunch of RAM usage out of this app, then we can do what
/// we've done here, which is like the dynamic loading"). With Settings.LoadAllAtStart on, once the window has shown (ContentRendered - the window is
/// never held for it):
///   1. the Compendium's game data (data/game, built again when stale, as its open does) and its index (CompendiumIndex.Build, kept per set), so the
///      Compendium's first open finds both made;
///   2. the campaign guide's four acts (the zones' layout pictures and notes) through campaign mode's own read (CampaignMode.GuideTask, in memory
///      only), which the Compendium's Campaign tab joins - whether campaign mode is on or not (Dillon 12-07 01:31 UTC: "Then also, the zones, just when
///      you open the app, don't load. It's not the end of the world. But when you, I have the setting checked to load everything, and those aren't
///      loaded."); with the setting off the guide's site is contacted only when campaign mode or the Campaign tab asks, as before;
///   3. every picture the pages can show made into the picture cache on disk (data/cache/art) in one opening of the game's index, its garbage
///      collected after each batch (PreloadCollectEvery), only those not cached yet - unique art, skill icons, the bases New item and the crafting
///      bases offer, the currencies of the header, the one-try grid and the
///      stash chips. A page then reads its pictures from disk (a few ms each) and never waits for the index.
/// One log line says what it cost: "Load at start: data X s, guide Y s, pictures N made in Z s (index opened once), working set A MB before, B MB at the
/// peak, C MB after" (the app's own process; the guide's browser processes are not in it). Off: nothing of this runs; each page reads what it shows when it is first opened, as before.
/// THREADS: the data and the pictures run on the thread pool and the pictures' own worker; only the guide's hidden browser uses the window's thread
/// (WebView2 needs one), and it only waits there.
/// </summary>
public partial class MainWindow
{
    bool _preloadStarted;

    /// <summary>The window has shown (its first ContentRendered): the load at start begins, when Settings has it on.</summary>
    void StartPreload()
    {
        if (_preloadStarted) return;
        _preloadStarted = true;
        var shown = SinceAppStart();
        bool on;
        try { on = ConfigStore.Load<Settings>("settings.json").LoadAllAtStart; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { on = new Settings().LoadAllAtStart; }
        // CLAUDE-CHOICE(preload-check-runs-skip): a check run (TestMode) skips the load at start unless a POE2PT_PRELOAD_* switch asks for it
        // (POE2PT_PRELOAD_RUN=1, or a measuring switch) | IMPLIES: a check run of a fresh copy does not make 1,500 pictures (1-2 GB, a minute) beside his
        // game, and its pictures (--shot) are never taken mid-load; a check of the load itself sets the switch.
        var skipped = on && TestMode && !Environment.GetEnvironmentVariables().Keys.Cast<object>().Any(k => k is string n && n.StartsWith("POE2PT_PRELOAD_", StringComparison.OrdinalIgnoreCase));
        Log.Info($"Load at start: the window shown {shown:0.0} s after the app started - " +
                 (skipped ? "skipped in a check run (POE2PT_PRELOAD_RUN=1 runs it)." : on ? "reading the Compendium's data, the pictures and the campaign guide now."
                     : "off in Settings, each page reads what it shows when it is first opened."));
        if (skipped) return;
        if (on) _ = PreloadAsync(shown);
        else if (TestMode) OpenCheckPageAfterPreload(); // the start as today, for comparison: the page opened at once
    }

    async Task PreloadAsync(double shown)
    {
        var before = Environment.WorkingSet;
        long peak = before;
        void Sample()
        {
            var ws = Environment.WorkingSet;
            long seen;
            while (ws > (seen = Interlocked.Read(ref peak)) && Interlocked.CompareExchange(ref peak, ws, seen) != seen) { }
        }
        // CLAUDE-CHOICE(preload-sample-250ms): the app's working set read every 250 ms while the load at start runs, for its line's peak | IMPLIES: a peak
        // shorter than a quarter second may be missed (the picture reader's own peak, read at each picture, is taken too).
        using var sampler = new System.Threading.Timer(_ => Sample(), null, 0, 250);
        string data = "-", guide = "-", pictures = "-";
        try
        {
            var guideTask = PreloadGuideAsync(); // starts on the window's thread (its hidden browser needs it)
            var collectEvery = PreloadCollectEvery;
            if (TestMode && int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PRELOAD_COLLECT"), out var every) && every >= 0) collectEvery = every; // measuring
            // POE2PT_PRELOAD_TEST_BUILD=<s>, check runs only: a data/game build asked s seconds into the pictures (as his Compendium Accept), to see
            // that it waits only for the picture being made (GameArtFiles ends its open for it).
            var testBuild = TestMode && int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PRELOAD_TEST_BUILD"), out var tb) && tb > 0 ? tb : 0;
            var restTask = Task.Run(() => PreloadDataAndArtAsync(collectEvery, testBuild));
            guide = await guideTask;
            (data, pictures, var artPeak) = await restTask;
            Interlocked.Exchange(ref peak, Math.Max(Interlocked.Read(ref peak), artPeak));
        }
        catch (Exception ex)
        {
            Log.Error("load at start", "the load at start stopped part-way", ex);
        }
        Sample();
        var after = Environment.WorkingSet;
        Log.Info($"Load at start: data {data}, guide {guide}, pictures {pictures}, working set (the app's own process) {before / 1048576} MB before, {Interlocked.Read(ref peak) / 1048576} MB " +
                 $"at the peak, {after / 1048576} MB after; ended {SinceAppStart():0.0} s after the app started (the window shown at {shown:0.0} s)");
        if (TestMode) OpenCheckPageAfterPreload();
    }

    /// <summary>
    /// The pictures are made in batches within the one open of the game's index: after each batch the reader's garbage (the bundles' and pictures'
    /// bytes already written) is collected by a background collection (GameArtFiles.LaterCollectEvery), so the memory falls back between batches.
    /// CLAUDE-CHOICE(preload-batches): one open, its garbage collected in the background after every 100 pictures | IMPLIES: a cold start (1,526
    /// pictures) peaks at about 1.1 GB instead of 2.0 GB, for no time measured and about 0.2 s of the app's threads held in all; 700 MB is not
    /// reached - the open index alone holds about 630 MB (18 pictures peaked at 871 MB from 238 MB).
    /// MEASURED 12-06, cold, 1,526 pictures, a busy machine (times vary 2-3x between runs): no collection 1,968 MB peak (0.9 s paused); the index closed
    /// and opened again every 300 or 600 pictures 1,099-1,549 MB an open, 3-5 s more per open; blocking collections (GameFileBuilds.Free) every 100
    /// 1,045-1,070 MB but 14.7 s paused; background ones every 100 1,088 MB (0.2 s paused, 39.7 s), every 50 1,016 MB (2.1 s paused, 82.6 s).
    /// </summary>
    const int PreloadCollectEvery = 100;

    /// <summary>The guide's four acts through campaign mode's own read, which the Compendium's Campaign tab joins, whether campaign mode is on or not
    /// (Dillon 12-07 01:31 UTC: "the zones, just when you open the app, don't load ... I have the setting checked to load everything, and those aren't
    /// loaded."). What the log line says of it.</summary>
    async Task<string> PreloadGuideAsync()
    {
        // The guide's site is contacted at start only with Load everything at start on (this load runs only then); with it off, only when campaign mode
        // or the Compendium's Campaign tab asks, as before.
        // CLAUDE-CHOICE(preload-guide-check-switch): a check run (TestMode) reads the guide at start only with POE2PT_PRELOAD_GUIDE=1 (a check of this
        // read, run with the proxies pointed at a dead port so the site is not reached) | IMPLIES: the other check runs of the load at start
        // (POE2PT_PRELOAD_RUN, the measuring switches) reach no site, as before; the player's app never reads the switch.
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_PRELOAD_GUIDE") != "1") return "not read (a check run without POE2PT_PRELOAD_GUIDE=1)";
        var sw = Stopwatch.StartNew();
        try
        {
            // CLAUDE-CHOICE(preload-guide-campaign-read): the load at start starts (or joins, when campaign mode's switch-on already started it) campaign
            // mode's own read - one per app run - and hands it to the Compendium, with campaign mode on or off | IMPLIES: no second browser is started:
            // campaign mode switched on later, and the Compendium's Campaign tab, get this read (CompendiumGuide reads through the same CampaignMode.GuideTask);
            // switching campaign mode on and off during it stops it (campaign mode's stop-stops-reading), and the guide is read again when campaign mode or
            // the Campaign tab next asks; acts that failed (no connection at start) are read again at the next ask, the others kept.
            var reading = CampaignMode.GuideTask();
            CompendiumGuide.Join(reading);
            var read = await reading;
            return $"{sw.Elapsed.TotalSeconds:0.0} s ({read.Acts.Count} of {GuideLoader.Pages.Count} acts" +
                   (read.Failures.Count > 0 ? "; " + string.Join("; ", read.Failures.OrderBy(f => f.Key).Select(f => $"act {f.Key}: {f.Value}")) : "") + ")";
        }
        catch (OperationCanceledException)
        {
            return $"stopped after {sw.Elapsed.TotalSeconds:0.0} s (campaign mode switched on and off during it)";
        }
        catch (Exception ex)
        {
            Log.Error("load at start", "the campaign guide was not read", ex);
            return $"not read ({ex.Message.TrimEnd('.')})";
        }
    }

    /// <summary>The Compendium's data and index, then the pictures in one open. Off the window's thread. What the log line says of each, and the picture
    /// reader's own peak.</summary>
    static async Task<(string Data, string Pictures, long ArtPeak)> PreloadDataAndArtAsync(int collectEvery, int testBuildAfter = 0)
    {
        var sw = Stopwatch.StartNew();
        GameDataSet? set = null;
        string data;
        try
        {
            set = await GameData.LoadAsync(PreloadGame()).ConfigureAwait(false);
            if (set is not null) CompendiumIndex.Build(set);
            data = set is null ? $"none ({sw.Elapsed.TotalSeconds:0.0} s: no game and no data/game)" : $"{sw.Elapsed.TotalSeconds:0.0} s";
        }
        catch (Exception ex)
        {
            Log.Error("load at start", "the Compendium's data was not read", ex);
            data = $"not read ({ex.Message.TrimEnd('.')})";
        }

        sw.Restart();
        var opensBefore = GameArtFiles.Opens;
        var lastBefore = GameArtFiles.LastOpen;
        var paths = await PreloadPicturePathsAsync(set).ConfigureAwait(false);
        var missing = paths.Where(p => GameArtFiles.Cached(p) is null).ToList();
        var made = 0;
        if (missing.Count > 0)
        {
            GameArtFiles.LaterCollectEvery = collectEvery;
            if (testBuildAfter > 0)
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(testBuildAfter));
                    var asked = Stopwatch.StartNew();
                    Log.Info("Load at start (check run): a data/game build asked for during the pictures");
                    await GameData.LoadAsync(PreloadGame(), rebuild: true);
                    Log.Info($"Load at start (check run): that build ended {asked.Elapsed.TotalSeconds:0.0} s after it was asked for");
                });
            var files = await GameArtFiles.PngsBehindAsync(missing).ConfigureAwait(false);
            made = files.Count(f => f.Png is not null);
        }
        await GameArtFiles.WhenIdle.ConfigureAwait(false); // the index closed and its memory given back (GameFileBuilds.Free)
        var opens = GameArtFiles.Opens - opensBefore;
        var open = GameArtFiles.LastOpen is { } last && !ReferenceEquals(last, lastBefore) ? last : null;
        var notMade = missing.Count - made;
        var pictures = $"{made} made in {sw.Elapsed.TotalSeconds:0.0} s ({paths.Count} wanted, {paths.Count - missing.Count} cached already" +
                       (notMade > 0 ? $", {notMade} not in the game or not read" : "") + "; " +
                       (opens == 0 ? "index not opened" : opens == 1 ? "index opened once" : $"index opened {opens} times") +
                       (collectEvery > 0 ? $", its garbage collected every {collectEvery} pictures" : "") + ")";
        return (data, pictures, open?.WorkingSetPeak ?? 0);
    }

    /// <summary>The game as the Compendium finds it (Settings' folder, else Steam, Epic, the standalone client), so the data's key is the one its open asks for.</summary>
    static GameInstall? PreloadGame()
    {
        try { return GameInstall.Find(ConfigStore.Load<Settings>("settings.json").GameFolder); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { return GameInstall.Find(null); }
    }

    /// <summary>
    /// Every picture the pages can show, as game art paths (each once).
    /// CLAUDE-CHOICE(preload-skill-icons-all): every icon of the game's skill map (ActiveSkills, about 600 pictures), not only the gems' | IMPLIES: a
    /// granted skill on a listing (the monitor, the price check) finds its icon on disk too; some of them are monster or weapon skills never shown.
    /// CLAUDE-CHOICE(preload-unique-art-both): each unique's own art (uniques.json, alternate arts included) and the name map's (unique-art.json) |
    /// IMPLIES: the Compendium's cards and a price check of a unique by its name both find theirs.
    /// CLAUDE-CHOICE(preload-currencies-named): the currencies of the header's sets, the one-try grid (AttemptCost.Common) and the price chips (exalted,
    /// divine, chaos) - not every item the exchange prices | IMPLIES: a currency outside those (an omen, an essence on a monitor's chip) is still
    /// made at its first showing, in an open of its own.
    /// </summary>
    static async Task<List<string>> PreloadPicturePathsAsync(GameDataSet? set)
    {
        var paths = new List<string?>();
        foreach (var u in set?.Uniques?.Uniques ?? []) paths.Add(GameArtPaths.Normalize(u.Art));
        try
        {
            // The two name maps (built in the next open of the index when stale - the pictures asked right after join that open).
            paths.AddRange((await GameArtNames.AllAsync(skills: false).ConfigureAwait(false)).Values);
            paths.AddRange((await GameArtNames.AllAsync(skills: true).ConfigureAwait(false)).Values);
        }
        catch (Exception ex)
        {
            Log.Warn($"Load at start: the skill icon and unique art maps were not read ({ex.Message.TrimEnd('.')})");
        }
        var offered = await Task.Run(() => EquipmentBases.LoadGame()).ConfigureAwait(false); // New item's list (new-item-bases-1.0)
        foreach (var b in offered) paths.Add(GameArtPaths.ForName(b.Name));
        try
        {
            foreach (var b in ConfigStore.Load<CraftingBases>("crafting-bases.json").Bases)
            {
                // "Any (class)" shows the class's first base (MainWindow.Crafting's any-class-art).
                var name = b.BaseType.Length > 0 ? b.BaseType : offered.FirstOrDefault(x => x.ItemClass == b.ItemClass)?.Name;
                paths.Add(GameArtPaths.ForName(name));
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        var currencies = new List<string>(AttemptCost.Common) { "Exalted Orb", "Divine Orb", "Chaos Orb" };
        try { currencies.AddRange(ConfigStore.Load<HeaderConfig>(HeaderConfig.File).Sets.SelectMany(s => s.Items)); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        foreach (var name in currencies) paths.Add(GameArtPaths.ForName(name));
        return paths.Select(GameArtPaths.Normalize).Where(p => p is not null).Select(p => p!).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Seconds since this process started (the log's "window shown" and "ended" times).</summary>
    static double SinceAppStart()
    {
        using var me = Process.GetCurrentProcess();
        return (DateTime.Now - me.StartTime).TotalSeconds;
    }

    /// <summary>
    /// POE2PT_PRELOAD_THEN_PAGE, Claude's check runs only (TestMode): the page (0-6, as --page) opened once the load at start has ended (at once when it is
    /// off), so a check shows whether that page still waits after it - with POE2PT_COMPENDIUM picking the Compendium's sub-tab. The player's app never reads it.
    /// </summary>
    void OpenCheckPageAfterPreload()
    {
        if (!TestMode || !int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PRELOAD_THEN_PAGE"), out var page)) return;
        Log.Info($"Load at start (check run): page {page} opened {SinceAppStart():0.0} s after the app started");
        ShowPageNumber(page);
        if (page == 5) _ = WatchCompendiumOpenAsync();
    }

    /// <summary>Check runs only: how long the Compendium's first open waits for its data (its loading panel shown), the index opens for pictures meanwhile,
    /// and how many of the pictures on screen are there 0.5, 3 and 8 s after its rows show.</summary>
    async Task WatchCompendiumOpenAsync()
    {
        var sw = Stopwatch.StartNew();
        var opens = GameArtFiles.Opens;
        CompendiumView? view = null;
        while (sw.ElapsedMilliseconds < 60_000)
        {
            view ??= Find<CompendiumView>(this);
            if (view is { LoadingPanel.Visibility: Visibility.Collapsed }) break;
            await Task.Delay(20);
        }
        Log.Info($"Load at start (check run): the Compendium showed its rows {sw.ElapsedMilliseconds} ms after its page opened");
        foreach (var wait in new[] { 500, 2500, 5000 })
        {
            await Task.Delay(wait);
            // A frame with no picture yet lays out 0 wide: every visible Image counts (a support gem's, which has no icon, stays empty for good).
            var images = view is null ? [] : Visuals(view).OfType<System.Windows.Controls.Image>().Where(i => i.IsVisible).ToList();
            Log.Info($"Load at start (check run): {sw.ElapsedMilliseconds} ms after the open, {images.Count(i => i.Source is not null)} of {images.Count} pictures on " +
                     $"screen shown; the index opened {GameArtFiles.Opens - opens} times for pictures since the open");
        }
    }

    static T? Find<T>(DependencyObject root) where T : DependencyObject => Visuals(root).OfType<T>().FirstOrDefault();

    static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>([root]);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            yield return d;
            if (d is not System.Windows.Media.Visual and not System.Windows.Media.Media3D.Visual3D) continue;
            for (var i = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d) - 1; i >= 0; i--) stack.Push(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
        }
    }
}
