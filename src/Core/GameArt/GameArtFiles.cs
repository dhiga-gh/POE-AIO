using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.GameArt;

/// <summary>
/// The game's art as PNG files in the data folder's cache (data/cache/art/v2/, the game's path below it): a picture is decoded from the game's files once
/// and read from the cache afterwards. The owner's ask (12-06): what we show pulled from the game's files where possible.
/// When pictures are missing, one worker (never the window's thread) takes the shared gate of the builders that read the game
/// (<see cref="GameFileBuilds.Enter"/> - never two opens of the index at once), opens the index read-only and shared (<see cref="GameTables.Open"/>),
/// decodes every picture asked for while it is open (asks that arrive meanwhile join the same open), then closes it.
/// Each picture fails on its own (one bad file or folder never sinks the others); a failure that may pass (a bundle locked mid-patch, a cache file not
/// written) is tried again after a while, and when nothing could be opened or written the whole reader waits longer each time (5, 10, 20 ... 60 minutes).
/// The game's files are only read.
/// CLAUDE-CHOICE(art-cache-kept-across-patches): a cached PNG is kept until it is deleted, whatever patch the game gets | IMPLIES: a picture GGG
/// redraws under the same path keeps its old look until data/cache/art is emptied; a picture under a new path is made at its first ask.
/// </summary>
public static partial class GameArtFiles
{
    static readonly object Lock = new();
    static readonly Dictionary<string, TaskCompletionSource<string?>> Asked = new(StringComparer.Ordinal);
    static readonly Queue<string> Todo = new();
    /// <summary>The app's load at start (<see cref="PngsBehindAsync"/>): made after every picture a page asks for meanwhile.</summary>
    static readonly Queue<string> Later = new();
    /// <summary>A path that failed, and when it may be tried again (DateTime.MaxValue: not this sitting).</summary>
    static readonly Dictionary<string, DateTime> RetryAfter = new(StringComparer.Ordinal);
    static readonly List<Action<GameTables, GameInstall>> TableJobs = [];
    static readonly HashSet<string> Said = new(StringComparer.Ordinal);
    static bool _working, _swept;
    static TaskCompletionSource _idle = Done();
    static long _jobSeq;
    static DateTime _unavailableUntil;
    static int _failures;
    static GameInstall? _game;
    static bool _gameSet;
    static DateTime _lookedAt;
    /// <summary>The back-off is for a game not found: a game found later ends it at once.</summary>
    static bool _noGame;

    /// <summary>The key a names job is asked under (it is not a path).</summary>
    internal const string TablesKey = "#tables";

    /// <summary>
    /// The game read from: the app may set it (Engine.Game); else found as Settings says, as the Compendium does. A game not found is looked for again
    /// once 5 minutes have passed, so one installed while the app runs is found.
    /// </summary>
    public static GameInstall? Game
    {
        get
        {
            lock (Lock)
            {
                if (_gameSet || _game != null) return _game;
                if (_lookedAt != default && DateTime.UtcNow < _lookedAt.AddMinutes(5)) return null;
            }
            GameInstall? found;
            try { found = GameInstall.Find(ConfigStore.Load<Settings>("settings.json").GameFolder); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { found = GameInstall.Find(null); }
            lock (Lock)
            {
                if (!_gameSet)
                {
                    _game = found;
                    _lookedAt = DateTime.UtcNow;
                    if (found != null && _noGame)
                    {
                        _noGame = false;
                        _unavailableUntil = default;
                        _failures = 0;
                    }
                }
                return _game;
            }
        }
        set
        {
            lock (Lock)
            {
                _game = value;
                _gameSet = true;
                _unavailableUntil = default;
                _failures = 0;
                _noGame = false;
            }
        }
    }

    static int _opens;

    /// <summary>Within an open, the garbage of the load at start's pictures (the bundles' and pictures' bytes already written) collected after every this
    /// many of them, by a background collection (the app's threads are not stopped for it, the open index is not moved); 0: never. The load at start
    /// sets it (MainWindow.Preload.cs).</summary>
    public static int LaterCollectEvery { get; set; }

    /// <summary>How many times the index has been opened for pictures in this sitting (the load at start says how many its pictures took).</summary>
    public static int Opens { get { lock (Lock) return _opens; } }

    /// <summary>What the last open of the game's index did, or why it was not opened (the command line prints it; the log has a DETAIL line per open).</summary>
    public static ArtOpenReport? LastOpen { get; private set; }

    static TaskCompletionSource Done()
    {
        var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        t.SetResult();
        return t;
    }

    /// <summary>Ends when no worker runs (the index closed and <see cref="LastOpen"/> written) - for the command line's report.</summary>
    public static Task WhenIdle { get { lock (Lock) return _idle.Task; } }

    /// <summary>The cached PNG's path when it is there, else null - reads nothing but the folder entry (safe on any thread).</summary>
    public static string? Cached(string? path)
    {
        var n = GameArtPaths.Normalize(path);
        if (n is null) return null;
        var file = GameArtPaths.CacheFile(n);
        return File.Exists(file) ? file : null;
    }

    /// <summary>
    /// The cached PNG's path, decoded from the game's files first when it is not there yet. Null when the game, the file or its format is not there,
    /// or the picture failed lately (said in the log).
    /// </summary>
    public static Task<string?> PngAsync(string? path)
    {
        var n = GameArtPaths.Normalize(path);
        if (n is null) return Task.FromResult<string?>(null);
        var file = GameArtPaths.CacheFile(n);
        if (File.Exists(file)) return Task.FromResult<string?>(file);
        LookAgainForGame();
        lock (Lock)
        {
            var now = DateTime.UtcNow;
            if (now < _unavailableUntil || RetryAfter.TryGetValue(n, out var after) && now < after) return Task.FromResult<string?>(null);
            return Ask(n).Task;
        }
    }

    /// <summary>Every path's PNG (decoded in one open when some are missing); the paths in the one form, each with its file or null.</summary>
    public static async Task<IReadOnlyList<(string Path, string? Png)>> PngsAsync(IEnumerable<string> paths)
    {
        var list = paths.Select(GameArtPaths.Normalize).Where(p => p != null).Select(p => p!).Distinct().ToList();
        var tasks = list.Select(PngAsync).ToList();
        var files = await Task.WhenAll(tasks);
        return list.Select((p, i) => (p, files[i])).ToList();
    }

    /// <summary>
    /// Every path's PNG as <see cref="PngsAsync"/>, for the app's load at start (Dillon 12-06 16:48: "I don't know if there's a way to like just load this
    /// at the start when you open the app"): the paths not cached yet join one open, behind any picture a page asks for.
    /// CLAUDE-CHOICE(art-preload-behind): the load at start's pictures wait behind every picture a page asks for while they are made (a page's ask is
    /// served next, in the same open) | IMPLIES: the header's orbs or a price check's picture shown during the load at start come in a few ms after the
    /// picture being made, not after the whole list.
    /// </summary>
    public static async Task<IReadOnlyList<(string Path, string? Png)>> PngsBehindAsync(IEnumerable<string> paths)
    {
        var list = paths.Select(GameArtPaths.Normalize).Where(p => p != null).Select(p => p!).Distinct().ToList();
        var tasks = new List<Task<string?>>(list.Count);
        LookAgainForGame();
        lock (Lock)
        {
            var now = DateTime.UtcNow;
            foreach (var n in list)
            {
                var file = GameArtPaths.CacheFile(n);
                if (File.Exists(file)) tasks.Add(Task.FromResult<string?>(file));
                else if (now < _unavailableUntil || RetryAfter.TryGetValue(n, out var after) && now < after) tasks.Add(Task.FromResult<string?>(null));
                else tasks.Add(Ask(n, later: true).Task);
            }
        }
        var files = await Task.WhenAll(tasks).ConfigureAwait(false);
        return list.Select((p, i) => (p, files[i])).ToList();
    }

    /// <summary>Runs a job on the game's tables in the next open (the names maps): the task ends when it has run, false when the game could not be read.</summary>
    internal static Task<bool> WithTables(Action<GameTables, GameInstall> job)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        LookAgainForGame();
        lock (Lock)
        {
            if (DateTime.UtcNow < _unavailableUntil) return Task.FromResult(false);
            TableJobs.Add((t, g) =>
            {
                try { job(t, g); done.TrySetResult(true); }
                catch (Exception ex)
                {
                    // The stack once a sitting for each message; again only one line (a job may fail at every retry until the schema is updated).
                    bool first;
                    lock (Lock) first = Said.Add("job: " + ex.Message);
                    if (first) Log.Error("Game art", "a job on the game's tables failed", ex);
                    else Log.Warn($"Game art: a job on the game's tables failed again ({ex.GetType().Name}: {ex.Message.TrimEnd('.')})");
                    done.TrySetResult(false);
                }
            });
            // Its own key each time (a running job's key is never joined).
            Ask(TablesKey + ++_jobSeq).Task.ContinueWith(t => { if (t.Result is null) done.TrySetResult(false); }, TaskScheduler.Default);
        }
        return done.Task;
    }

    /// <summary>Under Lock: the ask for a path, joining one already waiting; starts the worker when none runs, else wakes it if it lingers. later: the
    /// load at start's ask, made after the pages' asks (a page asking for a path the load at start waits for moves it to the front).</summary>
    static TaskCompletionSource<string?> Ask(string key, bool later = false)
    {
        if (Asked.TryGetValue(key, out var waiting))
        {
            if (!later && Later.Contains(key)) Todo.Enqueue(key); // made at its first dequeue; the other is skipped (no longer asked)
            return waiting;
        }
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Asked[key] = tcs;
        (later ? Later : Todo).Enqueue(key);
        if (!_working)
        {
            _working = true;
            if (_idle.Task.IsCompleted) _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // CLAUDE-CHOICE(art-worker-thread): a thread of its own (LongRunning), as it may wait minutes at the gate while a game-data build runs |
            // IMPLIES: the thread pool is never held by a wait; one thread lives only while pictures are being made.
            Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        else Monitor.PulseAll(Lock);
        return tcs;
    }

    /// <summary>While the reader backs off because the game was not found, the game is looked for again (at most every 5 minutes, by
    /// <see cref="Game"/>): found, the back-off ends at once.</summary>
    static void LookAgainForGame()
    {
        bool look;
        lock (Lock) look = _noGame && DateTime.UtcNow < _unavailableUntil;
        if (look) _ = Game;
    }

    /// <summary>A warning said once a sitting (the same words are not repeated at every wait).</summary>
    static void WarnOnce(string message)
    {
        lock (Lock) if (!Said.Add(message)) return;
        Log.Warn(message);
    }

    /// <summary>
    /// The wait before the reader tries again after nothing could be opened or written: 5 minutes, doubled each time in a row, at most 60.
    /// CLAUDE-CHOICE(art-backoff): 5, 10, 20, 40, 60, 60 ... minutes; a batch that writes a picture resets it | IMPLIES: with no game or a cache that cannot
    /// be written, the ~0.7 GB open happens at most 6 times in the first 2.5 hours and then hourly, not every minute.
    /// </summary>
    static void BackOff(ArtOpenReport report)
    {
        lock (Lock)
        {
            _failures++;
            _unavailableUntil = DateTime.UtcNow.AddMinutes(Math.Min(60, 5 << Math.Min(_failures - 1, 4)));
            report.BackOffUntilUtc = _unavailableUntil;
        }
    }

    static void Work()
    {
        try
        {
            // The load at start's open ended for a build waiting at the gate: once that build has the gate, the rest of them wait their turn after it.
            while (WorkOnce()) SpinWait.SpinUntil(() => !GameFileBuilds.OthersWaiting, 10_000);
        }
        finally
        {
            TaskCompletionSource? idle;
            // A new ask may have started another worker after this one let go: that one ends the idle task.
            lock (Lock) idle = _working ? null : _idle;
            idle?.TrySetResult();
        }
    }

    /// <summary>One open of the index; true when it ended for a build waiting at the gate while the load at start's pictures remain (made after it).</summary>
    static bool WorkOnce()
    {
        var report = new ArtOpenReport();
        var sw = Stopwatch.StartNew();
        try
        {
            var game = Game;
            var schema = GameTables.SchemaFile();
            if (game is not { Kind: GameInstall.Bundles } || schema is null)
            {
                report.Error = game is null ? "the game was not found - pictures from the game's files are not shown"
                    : schema is null ? "no dat schema found - the game's index is not opened for pictures"
                    : $"the game at {game.Folder} is the standalone client (Content.ggpk) - its pictures are not read yet";
                WarnOnce("Game art: " + report.Error);
                lock (Lock) _noGame = game is null;
                BackOff(report);
                LastOpen = report;
                FailAll();
                return false;
            }
            SweepTemp();
            report.WorkingSetBefore = Environment.WorkingSet;
            if (!RunOpen(game, schema, report, sw)) return false;
            // Every collection's pauses from taking the gate to leaving it, the gate's closing one (GameFileBuilds.Free) included.
            report.PauseMs = (long)(GC.GetTotalPauseDuration() - report.PausedAtGate).TotalMilliseconds;
            report.TotalMs = sw.ElapsedMilliseconds;
            report.WorkingSetAfter = Environment.WorkingSet;
            // Nothing made and something failed that may pass (a cache that cannot be written, bundles locked mid-patch): the next burst waits.
            if (report.Made == 0 && report.WriteFailed + report.ReadFailed > 0) BackOff(report);
            else if (report.Made > 0) lock (Lock) _failures = 0;
            LastOpen = report;
            Log.Detail($"Game art: the game's index opened for {report.Files} pictures ({report.Made} made, {report.Missing} not in the game, {report.Failed} " +
                       $"not decoded, {report.ReadFailed} not read, {report.WriteFailed} not written) in {report.TotalMs} ms (waited {report.WaitMs}, opened " +
                       $"{report.OpenMs}; the app's threads paused {report.PauseMs} ms by collections, the closing one included); working set {report.WorkingSetBefore / 1048576} MB before, {report.WorkingSetPeak / 1048576} MB at " +
                       $"its peak, {report.WorkingSetAfter / 1048576} MB after; formats " +
                       string.Join(", ", report.Formats.Select(kv => $"{kv.Key} {kv.Value}")) +
                       (report.BackOffUntilUtc is { } b ? $"; nothing could be read or written - tried again after {b.ToLocalTime():HH:mm}" : "") +
                       (report.Collections > 0 ? $"; {report.Collections} background collections within the open" : "") +
                       (report.LeftForBuild > 0 ? $"; ended for a build waiting at the gate, {report.LeftForBuild} of the load at start's pictures made after it" : "") +
                       (report.LaterDropped > 0 ? $"; the cache could not be written, so the load at start's other {report.LaterDropped} pictures are not made this time" : ""));
            if (report.LeftForBuild == 0) return false;
            if (report.BackOffUntilUtc is not null)
            {
                FailAll(); // backed off: the rest are asked again when shown
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            // Only a fault of this code itself lands here (each picture's own failures are caught in Make).
            report.Error = $"stopped by {ex.GetType().Name}: {ex.Message.TrimEnd('.')}";
            Log.Error("Game art", "the pictures' worker stopped", ex);
            BackOff(report);
            LastOpen = report;
            FailAll();
            return false;
        }
    }

    /// <summary>
    /// One open of the index under the shared gate: every picture and table job asked meanwhile; false when the index was not opened.
    /// CLAUDE-CHOICE(art-free-by-the-gate): the memory is given back only by the gate's own collection as the art leaves it (GameFileBuilds.Free,
    /// Aggressive since 12-06); the open runs in <see cref="Serve"/>, a method of its own, so no frame still holds the index when that collection runs |
    /// IMPLIES: one blocking full collection per open (MEASURED 12-06: the working set back to ~80 MB after a batch), none of the art's own
    /// but the load at start's background ones within its open (LaterCollectEvery).
    /// </summary>
    static bool RunOpen(GameInstall game, string schema, ArtOpenReport report, Stopwatch sw)
    {
        using (GameFileBuilds.Enter("Game art"))
        {
            report.WaitMs = sw.ElapsedMilliseconds;
            report.PausedAtGate = GC.GetTotalPauseDuration();
            return Serve(game, schema, report, sw);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool Serve(GameInstall game, string schema, ArtOpenReport report, Stopwatch sw)
    {
        {
            GameTables tables;
            try { tables = GameTables.Open(game, schema); }
            catch (Exception ex)
            {
                report.Error = $"the game's index was not opened ({ex.GetType().Name}: {ex.Message.TrimEnd('.')})";
                Log.Error("Game art", "the game's index was not opened for pictures", ex);
                BackOff(report);
                LastOpen = report;
                FailAll();
                return false;
            }
            lock (Lock) _opens++;
            using (tables)
            {
                report.OpenMs = sw.ElapsedMilliseconds - report.WaitMs;
                report.WorkingSetOpened = Environment.WorkingSet;
                report.Peak(report.WorkingSetOpened);
                long lingered = 0;
                var laterServed = 0;
                var collect = false;
                while (true)
                {
                    string key;
                    lock (Lock)
                    {
                        // CLAUDE-CHOICE(art-open-linger): the index stays open up to 1.5 s after the last ask, for asks that follow at once (a screen's
                        // next pictures), and at most 3 s of such waits in all an open | IMPLIES: a burst right after another joins its open instead of
                        // paying a fresh ~2 s open; a game-data build waiting at the gate waits at most 3 s more for it, however the asks trickle in -
                        // the load at start's pictures never keep it waiting: with none of a page's asks left the open ends for it, and they wait.
                        if (Todo.Count == 0 && Later.Count > 0 && GameFileBuilds.OthersWaiting)
                        {
                            report.LeftForBuild = Later.Count;
                            break;
                        }
                        if (Todo.Count + Later.Count == 0 && lingered < 3000)
                        {
                            var waited = Stopwatch.StartNew();
                            Monitor.Wait(Lock, (int)Math.Min(1500, 3000 - lingered));
                            lingered += waited.ElapsedMilliseconds;
                        }
                        if (Todo.Count + Later.Count == 0)
                        {
                            _working = false;
                            break;
                        }
                        if (Todo.Count > 0) key = Todo.Dequeue();
                        else
                        {
                            key = Later.Dequeue();
                            laterServed++;
                            if (LaterCollectEvery > 0 && laterServed % LaterCollectEvery == 0) collect = true;
                        }
                        // A path asked twice (the load at start's, then a page's moved to the front) is made once: the second is no longer asked.
                        if (!Asked.ContainsKey(key)) continue;
                    }
                    string? result;
                    if (key.StartsWith(TablesKey, StringComparison.Ordinal))
                    {
                        List<Action<GameTables, GameInstall>> jobs;
                        lock (Lock) { jobs = [.. TableJobs]; TableJobs.Clear(); }
                        foreach (var job in jobs) job(tables, game);
                        result = "";
                    }
                    else result = Make(tables, key, report);
                    report.Peak(Environment.WorkingSet);
                    if (collect)
                    {
                        collect = false;
                        GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: false);
                        report.Collections++;
                    }
                    Complete(key, result);
                    // The cache could not be written (a full disk): the load at start's other pictures are not decoded only to fail too.
                    if (report.WriteFailed > 0) DropLater(report);
                }
            }
        }
        return true;
    }

    /// <summary>The load at start's pictures still queued answered "not made" (asked again when a page shows them).</summary>
    static void DropLater(ArtOpenReport report)
    {
        List<TaskCompletionSource<string?>> dropped = [];
        lock (Lock)
        {
            while (Later.Count > 0)
                if (Asked.Remove(Later.Dequeue(), out var tcs)) dropped.Add(tcs);
        }
        report.LaterDropped += dropped.Count;
        foreach (var t in dropped) t.TrySetResult(null);
    }

    static void Complete(string key, string? result)
    {
        TaskCompletionSource<string?>? tcs;
        lock (Lock) Asked.Remove(key, out tcs);
        tcs?.TrySetResult(result);
    }

    static void FailAll()
    {
        List<TaskCompletionSource<string?>> all;
        lock (Lock)
        {
            all = [.. Asked.Values];
            Asked.Clear();
            Todo.Clear();
            Later.Clear();
            TableJobs.Clear();
            _working = false;
        }
        foreach (var t in all) t.TrySetResult(null);
    }

    /// <summary>Under no lock: a failed path is not asked again before <paramref name="minutes"/> (null: not this sitting).</summary>
    static void Remember(string path, int? minutes)
    {
        lock (Lock) RetryAfter[path] = minutes is { } m ? DateTime.UtcNow.AddMinutes(m) : DateTime.MaxValue;
    }

    /// <summary>
    /// One picture: read (following the game's "*" pointers), decoded, un-premultiplied when the game stored it premultiplied, written as PNG beside the
    /// others (written whole, then moved in place, so a reader never sees half a file). Null when it failed - each failure only this picture's.
    /// CLAUDE-CHOICE(art-retry-times): not in the game or a format not read - not asked again this sitting; a broken file (a patch half applied) or a
    /// bundle not read (locked) - again after 10 minutes; a cache file not written - again after 10 minutes | IMPLIES: a picture missing mid-patch
    /// comes back within 10 minutes of the patch ending, without a restart.
    /// </summary>
    static string? Make(GameTables t, string path, ArtOpenReport report)
    {
        var file = GameArtPaths.CacheFile(path);
        if (File.Exists(file)) return file;
        report.Files++;
        var sw = Stopwatch.StartNew();
        byte[]? bytes;
        string via;
        try { bytes = ReadArt(t, path, out via); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            report.ReadFailed++;
            Remember(path, 10);
            Say(report, $"Game art: {path} not read from the game's files this time ({ex.Message.TrimEnd('.')})");
            return null;
        }
        if (bytes is null)
        {
            report.Missing++;
            Remember(path, null);
            Log.Detail($"Game art: {path} is not in the game's files{(via != path ? $" (it points to {via})" : "")}");
            return null;
        }
        ArtPixels pixels;
        bool premultiplied;
        try
        {
            pixels = DdsDecoder.Decode(bytes);
            premultiplied = DdsDecoder.Unpremultiply(pixels);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            report.Failed++;
            report.Count(ex is NotSupportedException ? DdsDecoder.FormatOf(bytes) + " (not read)" : "broken");
            Remember(path, ex is NotSupportedException ? null : 10);
            Say(report, $"Game art: {path} not decoded ({ex.Message.TrimEnd('.')})");
            return null;
        }
        report.Count(pixels.Format);
        var png = PngFile.Encode(pixels);
        var tmp = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            Paths.EnsureParent(file);
            File.WriteAllBytes(tmp, png);
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            report.WriteFailed++;
            Remember(path, 10);
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Say(report, $"Game art: {file} not written ({ex.Message.TrimEnd('.')})");
            return null;
        }
        report.Made++;
        report.MakeMs += sw.ElapsedMilliseconds;
        if (premultiplied) report.Unpremultiplied++;
        if (report.Items.Count < 10_000) report.Items.Add(new(path, pixels.Format, pixels.Width, pixels.Height, sw.Elapsed.TotalMilliseconds, png.Length, via));
        return file;
    }

    /// <summary>A picture's failure in the log: the first 5 of an open as warnings, the rest as DETAIL lines (the open's summary counts them all).</summary>
    static void Say(ArtOpenReport report, string message)
    {
        if (++report.Said <= 5) Log.Warn(message);
        else Log.Detail(message);
    }

    /// <summary>
    /// A picture's bytes by its path, read-only, following a pointer: a file of the game that is only text "*&lt;another path&gt;" is read from that path
    /// instead, at most 4 times (none found in a sample of 2,200 on 12-06; kept for safety). Null when the path (or where it points) is not in the game.
    /// </summary>
    public static byte[]? ReadArt(GameTables t, string path, out string via)
    {
        via = path;
        for (var hop = 0; hop < 5; hop++)
        {
            var bytes = t.ReadFile(via);
            if (bytes is null) return null;
            if (Pointer(bytes) is not { } next) return bytes;
            via = GameArtPaths.Normalize(next) ?? next;
        }
        throw new InvalidDataException($"{path}: more than 4 pointers in a row");
    }

    /// <summary>The path a "*" pointer file names (UTF-8 or UTF-16), else null.</summary>
    static string? Pointer(byte[] b)
    {
        if (b.Length < 2 || b.Length > 1024) return null;
        string text;
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xFE && b[2] == '*' && b[3] == 0) text = Encoding.Unicode.GetString(b, 4, b.Length - 4);
        else if (b[0] == '*' && b[1] == 0) text = Encoding.Unicode.GetString(b, 2, b.Length - 2);
        else if (b[0] == '*') text = Encoding.UTF8.GetString(b, 1, b.Length - 1);
        else return null;
        text = text.Trim('\0', ' ', '\r', '\n', '\t');
        return text.Length > 0 ? text : null;
    }

    [GeneratedRegex(@"\.png\.(?<pid>\d+)\.tmp$", RegexOptions.IgnoreCase)] private static partial Regex TempName();

    /// <summary>
    /// Once a sitting, before the first open: the temporary files (&lt;picture&gt;.png.&lt;pid&gt;.tmp) a copy of the app killed mid-write left in the cache
    /// are deleted when no process of that id runs, as GameFileBuilds.SweepTemp does for the game data. Never throws.
    /// </summary>
    static void SweepTemp()
    {
        lock (Lock)
        {
            if (_swept) return;
            _swept = true;
        }
        var removed = 0;
        try
        {
            if (!Directory.Exists(GameArtPaths.CacheDir)) return;
            foreach (var path in Directory.EnumerateFiles(GameArtPaths.CacheDir, "*.tmp", SearchOption.AllDirectories))
            {
                if (TempName().Match(path) is not { Success: true } m || !int.TryParse(m.Groups["pid"].Value, out var pid)) continue;
                if (pid == Environment.ProcessId || Runs(pid)) continue;
                try { File.Delete(path); removed++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (removed > 0) Log.Detail($"Game art: removed {removed} temporary files left in {GameArtPaths.CacheDir} by a copy of the app that stopped mid-write");
    }

    static bool Runs(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return true; }
    }
}

/// <summary>What one open of the game's index did (or why it was not opened): times, counts, formats and working set.</summary>
public sealed class ArtOpenReport
{
    public long WaitMs, OpenMs, TotalMs, MakeMs;
    public int Files, Made, Missing, Failed, ReadFailed, WriteFailed, Unpremultiplied;
    /// <summary>The collections run within this open (LaterCollectEvery).</summary>
    public int Collections;
    /// <summary>How long the garbage collector held the app's threads from the open to the gate's closing collection (every collection's pauses, the
    /// app's own included).</summary>
    public long PauseMs;
    /// <summary>The load at start's pictures left for after a build that waited at the gate (this open ended for it), and those dropped after a
    /// write failed.</summary>
    public int LeftForBuild, LaterDropped;
    internal TimeSpan PausedAtGate;
    internal int Said;
    public long WorkingSetBefore, WorkingSetOpened, WorkingSetPeak, WorkingSetAfter;
    /// <summary>Why the index was not opened (or the worker stopped); null when it was.</summary>
    public string? Error;
    /// <summary>When the reader tries again after nothing could be opened or written; null when it did not back off.</summary>
    public DateTime? BackOffUntilUtc;
    public Dictionary<string, int> Formats { get; } = new(StringComparer.Ordinal);
    /// <summary>Each picture made in this open (the first 10,000).</summary>
    public List<ArtMade> Items { get; } = [];

    internal void Peak(long ws) => WorkingSetPeak = Math.Max(WorkingSetPeak, ws);
    internal void Count(string format) => Formats[format] = Formats.GetValueOrDefault(format) + 1;
}

/// <summary>One picture made: its path, format, size, the time to read, decode and write it, the PNG's bytes and the path read (after a pointer).</summary>
public sealed record ArtMade(string Path, string Format, int Width, int Height, double Ms, int PngBytes, string Via);
