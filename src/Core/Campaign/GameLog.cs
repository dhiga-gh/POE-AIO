using System.Text;

namespace PoE2PriceTool.Campaign;

/// <summary>
/// Campaign mode's reader of the game's log: keeps the current zone and the character's level (<see cref="State"/>) and raises events as the game writes
/// new lines. Dillon 12-06 09:30: "you turn on campaign mode and it would start doing it. So it need to be a toggleable thing in the game" -
/// <see cref="Start"/> and <see cref="Stop"/> switch it on and off.
/// The log is &lt;game folder&gt;\logs\Client.txt, or logs\LatestClient.txt when that one exists and was written later (Exile UI checks both); once one is
/// open the reader stays with it while the game keeps writing it (CLAUDE-CHOICE(stay-with-the-open-log)). It is opened read-only, sharing read, write
/// and delete, so the game is never blocked; nothing is ever written to it. The file it starts with, and any move to the other, is a DETAIL line in log.txt.
/// On start the last <see cref="RecoverBytes"/> of the file are read to recover the last area entered and the last level-up, then new lines are read as
/// they are written (a poll every <see cref="PollEvery"/>). A file that shrinks (cleared, or replaced by a new one) is read again from its start.
/// THREADS: the reader runs on a background thread of its own; <see cref="AreaEntered"/>, <see cref="AreaNamed"/> and <see cref="LevelChanged"/> are
/// raised on that thread (a window marshals them to its own, e.g. Dispatcher.BeginInvoke). <see cref="State"/> can be read from any thread. Problems
/// are written with <see cref="Log"/>; nothing is thrown into the caller's thread or out of an event handler.
/// </summary>
public sealed class GameLog : IDisposable
{
    // CLAUDE-CHOICE(recover-bytes): 8 MB read back from the end at start | IMPLIES: a level-up written more than 8 MB of log before the start is not found
    // (the level shows as unknown until the next level-up); the area is found unless the last 8 MB hold no area change at all.
    public const long RecoverBytes = 8L * 1024 * 1024;

    // CLAUDE-CHOICE(poll-every): a 250 ms poll of the open file's length, no FileSystemWatcher | IMPLIES: a new line is seen within about a quarter of a
    // second; a watcher would not be reliable here anyway, as Windows updates a file's directory entry late while another program holds it open.
    public static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(250);

    // CLAUDE-CHOICE(recheck-file-every): every 2 s the reader opens the log's path afresh to see whether the file was replaced, and (game folder mode)
    // whether the open one of Client.txt / LatestClient.txt is still the one to read (CLAUDE-CHOICE(stay-with-the-open-log)) | IMPLIES: a replaced file
    // is picked up within about 2 s.
    static readonly TimeSpan RecheckEvery = TimeSpan.FromSeconds(2);

    // CLAUDE-CHOICE(stay-with-the-open-log): once Client.txt or LatestClient.txt is open, the reader stays with it while the game keeps writing it, and
    // moves to the other only when the other was last written more than 10 s after the open one (or the open one's name is gone) | IMPLIES: the game's
    // same-moment writes to both files never move it - measured 12-06 on his game, both files grow line for line together and LatestClient.txt read
    // 0.5 ms newer in 5 of 153 looks, so "the newer one" flipped between them, each flip a re-read of the file's last 8 MB; if the game ever stops
    // writing the open one, the other is followed within about 12 s.
    public static readonly TimeSpan SwitchAfter = TimeSpan.FromSeconds(10);

    const int MaxLineBytes = 64 * 1024;

    readonly string? _file;        // one file (the command line, checks)
    readonly string? _gameFolder;  // the game's folder: its logs\Client.txt or logs\LatestClient.txt
    readonly object _gate = new();
    int _switches;
    GameLogParser _parser = new();
    Thread? _thread;
    CancellationTokenSource? _cts;
    string? _lastWarning;

    /// <summary>The area entered (a Generating line); its display name comes later with <see cref="AreaNamed"/>. Raised on the reader's thread.</summary>
    public event Action<CampaignState>? AreaEntered;
    /// <summary>The current area's display name was logged. Raised on the reader's thread.</summary>
    // CLAUDE-CHOICE(area-named-event): a third event beside the brief's two, as the name comes on its own line about a second after the area is entered |
    // IMPLIES: AreaEntered fires at once with the code and level (name null); a window shows the name on AreaNamed; neither fires twice for one entry.
    public event Action<CampaignState>? AreaNamed;
    /// <summary>A level-up line changed the character, class or level. Raised on the reader's thread.</summary>
    public event Action<CampaignState>? LevelChanged;

    /// <summary>A snapshot of the state, safe from any thread.</summary>
    public CampaignState State { get { lock (_gate) return _parser.State; } }

    /// <summary>The file being read now (null before the first is found).</summary>
    public string? FilePath { get; private set; }

    public bool Running { get { lock (_gate) return _thread != null; } }

    /// <summary>How many times the reader moved from one of the game's two log files to the other since it was made (the check reads it).</summary>
    public int Switches => Volatile.Read(ref _switches);

    /// <summary>A reader of one log file (the command line, checks).</summary>
    public GameLog(string logFile) => _file = logFile;

    GameLog(string? file, string? gameFolder)
    {
        _file = file;
        _gameFolder = gameFolder;
    }

    /// <summary>
    /// A reader of the game's own log: the game found with <see cref="GameInstall.Find"/> (Settings' folder, else Steam, Epic, the standalone client).
    /// Null, with a log line, when the game is not found. The file (Client.txt or LatestClient.txt) is picked again while running.
    /// </summary>
    public static GameLog? ForGame(string? gameFolderSetting)
    {
        var game = GameInstall.Find(gameFolderSetting);
        if (game is null)
        {
            Log.Warn("Campaign mode: the game's folder was not found, so its log cannot be read (set the game folder in Settings).");
            return null;
        }
        return new GameLog(null, game.Folder);
    }

    /// <summary>The game's log in its folder: logs\Client.txt or logs\LatestClient.txt, whichever exists and was written later; null when neither exists.</summary>
    public static string? LogFileIn(string gameFolder)
    {
        string? best = null;
        var bestTime = DateTime.MinValue;
        foreach (var name in new[] { "Client.txt", "LatestClient.txt" })
        {
            try
            {
                var file = new FileInfo(Path.Combine(gameFolder, "logs", name));
                if (!file.Exists) continue;
                // CLAUDE-CHOICE(log-tie): on equal write times Client.txt is kept | IMPLIES: LatestClient.txt is read only when it is strictly newer.
                if (best is null || file.LastWriteTimeUtc > bestTime) { best = file.FullName; bestTime = file.LastWriteTimeUtc; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        return best;
    }

    /// <summary>Switches campaign mode's reader on: a background thread recovers the state from the end of the log, then follows it. Does nothing when running.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_thread != null) return;
            // CLAUDE-CHOICE(start-fresh): each Start begins from an empty state and recovers it from the log again | IMPLIES: after Stop and Start the
            // state is what the log's last 8 MB say, not what the reader held before.
            _parser = new GameLogParser();
            _lastWarning = null;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _thread = new Thread(() => Run(token)) { IsBackground = true, Name = "Campaign game log" };
            _thread.Start();
        }
    }

    /// <summary>Switches the reader off; waits up to 2 s for its thread (not when called from one of its own event handlers). Never throws.</summary>
    public void Stop()
    {
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            _thread = null;
            try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        }
        if (thread != null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(2));
    }

    public void Dispose() => Stop();

    // ---- the reader's thread ----

    sealed class Open : IDisposable
    {
        public required FileStream Stream;
        public required string Path;
        public long Position;
        public readonly MemoryStream Partial = new();
        public void Dispose() => Stream.Dispose();
    }

    void Run(CancellationToken token)
    {
        Open? open = null;
        var nextCheck = 0L;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (open is null || Environment.TickCount64 >= nextCheck)
                    {
                        nextCheck = Environment.TickCount64 + (long)RecheckEvery.TotalMilliseconds;
                        open = CheckFile(open, token);
                    }
                    if (open != null) ReadNew(open, token);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Warn($"Campaign mode: the game's log could not be read ({ex.Message}); trying again.");
                    open?.Dispose();
                    open = null;
                }
                catch (Exception ex)
                {
                    Log.Error("GameLog", "the campaign log reader failed; trying again", ex, new { file = open?.Path });
                    open?.Dispose();
                    open = null;
                }
                token.WaitHandle.WaitOne(PollEvery);
            }
        }
        finally
        {
            open?.Dispose();
        }
    }

    /// <summary>Opens the log when none is open, follows a switch to the other file, and notices a file replaced under the same name.</summary>
    Open? CheckFile(Open? open, CancellationToken token)
    {
        var want = Want(open, out var why);
        if (want is null || !File.Exists(want))
        {
            if (open is null) Warn($"Campaign mode: the game's log was not found{(want is null ? "" : $" ({want})")}; waiting for it.");
            return open;
        }

        if (open is null || !SamePath(want, open.Path))
        {
            // CLAUDE-CHOICE(switch-recovers): a first open, or a switch between Client.txt and LatestClient.txt, recovers from the end of the file (as at
            // start) rather than reading it from its start | IMPLIES: an older log already full of lines is never replayed as if it were new.
            var fresh = OpenShared(want);
            if (fresh is null) return open;
            var from = open?.Path;
            open?.Dispose();
            var next = new Open { Stream = fresh, Path = want };
            Recover(next, token);
            FilePath = want;
            _lastWarning = null;
            var mb = RecoverBytes / (1024 * 1024);
            if (from is null)
                Log.Detail($"Campaign mode: reading the game's log {want} ({next.Position:N0} bytes; its last {mb} MB read for the zone and the level) - " +
                           $"{State.AreaText}");
            else
            {
                Interlocked.Increment(ref _switches);
                Log.Detail($"Campaign mode: the game's log switched from {Path.GetFileName(from)} to {Path.GetFileName(want)} ({why}); its last {mb} MB " +
                           $"read again - {State.AreaText}");
            }
            return next;
        }

        // Same path: a new file under the name (deleted and made again) is seen as a fresh handle shorter than where the open one is.
        using var probe = OpenShared(want);
        if (probe != null && probe.Length < open.Position && open.Stream.Length >= open.Position)
        {
            Log.Info($"Campaign mode: {Path.GetFileName(want)} was replaced; reading the new file from its start.");
            open.Dispose();
            var stream = OpenShared(want);
            return stream is null ? null : new Open { Stream = stream, Path = want };
        }
        return open;
    }

    /// <summary>
    /// The file to read: the one file given, or in the game's folder the newer of its two logs at the first open (<see cref="LogFileIn"/>) and after that
    /// the open one, unless the other was written more than <see cref="SwitchAfter"/> later or the open one's name is gone
    /// (CLAUDE-CHOICE(stay-with-the-open-log)). <paramref name="why"/> says why it moves.
    /// </summary>
    string? Want(Open? open, out string why)
    {
        why = "";
        if (_gameFolder is null) return _file;
        var newest = LogFileIn(_gameFolder);
        if (open is null || newest is null || SamePath(newest, open.Path)) return newest;
        var openTime = WriteTime(open.Path);
        var otherTime = WriteTime(newest);
        if (openTime is null)
        {
            why = $"{Path.GetFileName(open.Path)} is gone";
            return newest;
        }
        if (otherTime is { } t && t - openTime.Value > SwitchAfter)
        {
            why = $"{Path.GetFileName(open.Path)} last written {openTime.Value.ToLocalTime():HH:mm:ss}, {Path.GetFileName(newest)} " +
                  $"{(t - openTime.Value).TotalSeconds:0} s later";
            return newest;
        }
        return open.Path;
    }

    static DateTime? WriteTime(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? file.LastWriteTimeUtc : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    static FileStream? OpenShared(string path)
    {
        try
        {
            // Read-only, sharing read, write and delete: the game keeps writing, and may delete or replace the file, while it is open here.
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads the last <see cref="RecoverBytes"/> of the file with no events, then raises one event per kind for what it found.</summary>
    void Recover(Open open, CancellationToken token)
    {
        var length = open.Stream.Length;
        var from = Math.Max(0, length - RecoverBytes);
        var before = State;
        open.Stream.Position = from;
        var skipFirst = from > 0;   // the first line read back is cut through its middle
        var buffer = new byte[64 * 1024];
        while (open.Stream.Position < length && !token.IsCancellationRequested)
        {
            var n = open.Stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - open.Stream.Position));
            if (n <= 0) break;
            var start = 0;
            if (skipFirst)
            {
                var nl = Array.IndexOf(buffer, (byte)'\n', 0, n);
                if (nl < 0) continue;
                start = nl + 1;
                skipFirst = false;
            }
            Lines(open, buffer, start, n - start, raise: false);
        }
        open.Position = open.Stream.Position;
        // CLAUDE-CHOICE(recovered-events): what the recovery found is raised once, as AreaEntered (and AreaNamed when it has a name) and LevelChanged |
        // IMPLIES: a window that only listens to the events shows the recovered zone and level without reading State; a later line is raised as usual.
        var after = State;
        if (after.AreaCode != null && (after.AreaCode != before.AreaCode || after.AreaAt != before.AreaAt))
        {
            Raise(AreaEntered, after, nameof(AreaEntered));
            if (after.AreaName != null) Raise(AreaNamed, after, nameof(AreaNamed));
        }
        else if (after.AreaName != null && after.AreaName != before.AreaName) Raise(AreaNamed, after, nameof(AreaNamed));
        if (after.Level != null && (after.Level != before.Level || after.CharacterName != before.CharacterName || after.CharacterClass != before.CharacterClass))
            Raise(LevelChanged, after, nameof(LevelChanged));
    }

    /// <summary>Reads what was written since the last read; a file shorter than where it was read to (cleared) is read again from 0.</summary>
    void ReadNew(Open open, CancellationToken token)
    {
        var length = open.Stream.Length;
        if (length < open.Position)
        {
            Log.Info($"Campaign mode: {Path.GetFileName(open.Path)} got shorter (cleared); reading it again from its start.");
            open.Position = 0;
            open.Partial.SetLength(0);
        }
        if (length == open.Position) return;
        open.Stream.Position = open.Position;
        var buffer = new byte[64 * 1024];
        while (open.Stream.Position < length && !token.IsCancellationRequested)
        {
            var n = open.Stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - open.Stream.Position));
            if (n <= 0) break;
            Lines(open, buffer, 0, n, raise: true);
        }
        open.Position = open.Stream.Position;
    }

    /// <summary>Splits bytes into lines; a line without its break yet waits in <see cref="Open.Partial"/> for the rest.</summary>
    void Lines(Open open, byte[] buffer, int offset, int count, bool raise)
    {
        var end = offset + count;
        var at = offset;
        while (at < end)
        {
            var nl = Array.IndexOf(buffer, (byte)'\n', at, end - at);
            if (nl < 0)
            {
                // CLAUDE-CHOICE(max-line): a line longer than 64 KB without a break is dropped | IMPLIES: a runaway line never grows memory; no line the
                // reader looks for is anywhere near that long.
                if (open.Partial.Length + (end - at) <= MaxLineBytes) open.Partial.Write(buffer, at, end - at);
                else open.Partial.SetLength(0);
                return;
            }
            string line;
            if (open.Partial.Length > 0)
            {
                open.Partial.Write(buffer, at, nl - at);
                line = Encoding.UTF8.GetString(open.Partial.GetBuffer(), 0, (int)open.Partial.Length);
                open.Partial.SetLength(0);
            }
            else line = Encoding.UTF8.GetString(buffer, at, nl - at);
            at = nl + 1;
            OnLine(line.TrimEnd('\r'), raise);
        }
    }

    void OnLine(string line, bool raise)
    {
        GameLogChange change;
        CampaignState state;
        lock (_gate)
        {
            change = _parser.Feed(line);
            state = _parser.State;
        }
        if (!raise || change == GameLogChange.None) return;
        if (change.HasFlag(GameLogChange.AreaEntered)) Raise(AreaEntered, state, nameof(AreaEntered));
        if (change.HasFlag(GameLogChange.AreaNamed)) Raise(AreaNamed, state, nameof(AreaNamed));
        if (change.HasFlag(GameLogChange.LevelChanged)) Raise(LevelChanged, state, nameof(LevelChanged));
    }

    static void Raise(Action<CampaignState>? handlers, CampaignState state, string name)
    {
        if (handlers is null) return;
        foreach (var h in handlers.GetInvocationList().Cast<Action<CampaignState>>())
        {
            try { h(state); }
            catch (Exception ex) { Log.Error("GameLog", $"a {name} handler threw", ex, new { state = state.ToString() }); }
        }
    }

    /// <summary>A warning written once until a different one (or a successful open) - the poll would otherwise write the same line every 2 s.</summary>
    void Warn(string message)
    {
        if (message == _lastWarning) return;
        _lastWarning = message;
        Log.Warn(message);
    }
}
