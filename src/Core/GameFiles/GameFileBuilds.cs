using System.Diagnostics;
using System.Runtime;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// What the two builders that read the game's index share (the review of 12-06, T3 findings 2 and 7): GameMods' rebuild (game-mods.json) and
/// GameData's build (data/game) each open the index and parse stat_descriptions.csd - 0.8 to 1.4 GB at their peak, while he plays PoE2 alongside.
///   <see cref="Enter"/>(who) - the one gate: a build waits here until the other has finished, so the two never read the game at once.
///   <see cref="Hold"/>() - keeps the sitting open without building (the command line's game-mods, which reads the stat descriptions again after it).
///   <see cref="SharedStatTexts"/> / <see cref="Share"/> - the parsed stat_descriptions.csd of this sitting, so the next build (or the command line's
///     list) does not parse its 30 MB again.
/// A sitting lasts while a build holds the gate, another waits for it or a Hold is open; when the last one leaves, the shared parse is dropped. Each
/// build's garbage is collected as it leaves the gate (<see cref="Free"/>).
/// </summary>
public static partial class GameFileBuilds
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly object Lock = new();
    static int _users;
    static int _waiting;

    /// <summary>A build waits at the gate now (the app's load at start ends its open of the index for it: GameArtFiles).</summary>
    public static bool OthersWaiting => Volatile.Read(ref _waiting) > 0;
    static (string Stamp, GameStatTexts Texts)? _statTexts;

    /// <summary>Waits for the gate (logged when the other build has it) and returns what leaves it. Called on a worker thread, never the window's.</summary>
    public static IDisposable Enter(string who)
    {
        lock (Lock) _users++;
        try
        {
            if (!Gate.Wait(0))
            {
                Log.Detail($"{who}: waits for the other build from the game's files to finish (they run one at a time)");
                Interlocked.Increment(ref _waiting);
                try { Gate.Wait(); }
                finally { Interlocked.Decrement(ref _waiting); }
            }
        }
        catch
        {
            Leave(release: false);
            throw;
        }
        return new Leaving(release: true);
    }

    /// <summary>Keeps the sitting (and the shared parse) open until disposed, without taking the gate.</summary>
    public static IDisposable Hold()
    {
        lock (Lock) _users++;
        return new Leaving(release: false);
    }

    sealed class Leaving(bool release) : IDisposable
    {
        int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) Leave(release);
        }
    }

    static void Leave(bool release)
    {
        bool last;
        lock (Lock)
        {
            last = --_users == 0;
            if (last) _statTexts = null;
        }
        if (release) Gate.Release();
        // After every build, not only the sitting's last: a build waiting at the gate would otherwise start on top of the last one's garbage
        // (VERIFIED 12-06: the start-up pair peaked at 1,366 MB with the collection only at the end, against 891 MB and 852 MB alone).
        if (release || last) Free();
    }

    /// <summary>
    /// The memory of a build given back once nothing of the sitting is left.
    /// CLAUDE-CHOICE(free-after-build): one full collection with the large object heap compacted, on the build's own worker thread, each time a build
    /// leaves the gate (and when a Hold ends the sitting) | IMPLIES: a pause of the app's threads of some tens of ms once after each build (never at a
    /// cache hit); the hundreds of MB a build leaves as garbage go back to Windows at once, before the next build starts, instead of when the garbage
    /// collector next decides to.
    /// </summary>
    static void Free()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        // Aggressive (not Forced): also hands the heap's committed space back to Windows - VERIFIED 12-06 by the game-art reader, whose batch kept a
        // 537 MB working set after a Forced collection and 80 MB after an Aggressive one (about a 100 ms pause, once per build).
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>The game's index as a stamp (its size and time): a parse is shared only with a build of the same game files.</summary>
    public static string Stamp(GameInstall game)
    {
        var index = new FileInfo(GameTables.IndexFile(game));
        return $"{index.Length} {index.LastWriteTimeUtc.Ticks}";
    }

    /// <summary>stat_descriptions.csd as parsed earlier in this sitting from the same game files, or null.</summary>
    public static GameStatTexts? SharedStatTexts(string stamp)
    {
        lock (Lock) return _statTexts is { } s && s.Stamp == stamp ? s.Texts : null;
    }

    /// <summary>
    /// Offers a parse of stat_descriptions.csd to the rest of the sitting (kept only while the sitting is open).
    /// CLAUDE-CHOICE(share-plain-csd-only): only a parse of a file with no "include" lines is shared - the modifier picker's reading
    /// (GameStatTexts.Load) does not follow includes and the Compendium's (LoadFile) does, so the two are the same object only then (stat_descriptions.csd
    /// includes nothing today) | IMPLIES: if a patch gives it an include, each builder parses it again, as before; the picker's lines never change by sharing.
    /// </summary>
    public static void Share(string stamp, GameStatTexts? texts)
    {
        if (texts is not { HasIncludes: false }) return;
        lock (Lock) if (_users > 0) _statTexts = (stamp, texts);
    }

    [GeneratedRegex(@"^(?<file>.+\.json)\.(?<pid>\d+)\.tmp$", RegexOptions.IgnoreCase)] private static partial Regex TempName();

    /// <summary>
    /// The temporary files a copy of the app killed mid-write left in a folder (&lt;file&gt;.&lt;pid&gt;.tmp, finding 7: modifiers.json's is 9.9 MB): those of
    /// the files named whose process no longer runs are deleted. Never throws (a file that cannot be deleted is logged and left).
    /// CLAUDE-CHOICE(sweep-dead-pids): a temporary file is deleted only when no process of its id runs now | IMPLIES: a file of a process id Windows has
    /// since given to another program stays until that program ends; a copy of the app still writing is never touched.
    /// </summary>
    public static void SweepTemp(string folder, IEnumerable<string> files)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            var names = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(folder, "*.tmp"))
            {
                if (TempName().Match(Path.GetFileName(path)) is not { Success: true } m || !names.Contains(m.Groups["file"].Value)) continue;
                if (!int.TryParse(m.Groups["pid"].Value, out var pid) || pid == Environment.ProcessId || Runs(pid)) continue;
                try
                {
                    var bytes = new FileInfo(path).Length;
                    File.Delete(path);
                    Log.Info($"Game data: removed {path} ({bytes:N0} bytes), left by a copy of the app (process {pid}) that stopped mid-write");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Game data: {path}, left by a copy of the app that stopped mid-write, not removed ({ex.Message.TrimEnd('.')})");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Game data: the temporary files in {folder} not looked at ({ex.Message.TrimEnd('.')})");
        }
    }

    static bool Runs(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }          // no process of that id runs
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return true; }
    }
}
