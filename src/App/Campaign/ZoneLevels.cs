using System.Collections.Concurrent;
using System.IO;
using System.Text;
using PoE2PriceTool.Campaign;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// Each zone's monster level as the game's log has written it ("Generating level N area" then the zone's name), for the panel's "Next: &lt;zone&gt; ·
/// monster level N" - the brief: "the level when known, else left out". The guide's pages give no levels; the game's own zone list (its WorldAreas
/// table) is not in the app yet.
/// CLAUDE-CHOICE(levels-from-log-history): the levels come from the last 64 MB of the game's log (read once in the background when campaign mode is
/// switched on) and from every zone entered while it runs | IMPLIES: the next zone's level shows when he has been there before in that much of the log
/// (another character, an earlier league), else it is left out; the latest level written for a name wins.
/// THREADS: safe from any thread.
/// </summary>
public sealed class ZoneLevels
{
    const long ScanBytes = 64L * 1024 * 1024;
    readonly ConcurrentDictionary<string, int> _levels = new(StringComparer.Ordinal);

    public int Count => _levels.Count;

    public int? Of(string zoneName) => _levels.TryGetValue(Guide.Key(zoneName), out var level) ? level : null;

    public void Record(string zoneName, int level)
    {
        var key = Guide.Key(zoneName);
        if (key.Length > 0) _levels[key] = level;
    }

    /// <summary>Reads the end of the log for every zone and its level; a zone recorded since (live) is not overwritten by an older line.</summary>
    public Task ScanAsync(string? logFile, CancellationToken ct) => Task.Run(() =>
    {
        if (logFile is null || !File.Exists(logFile)) return;
        try
        {
            var found = new Dictionary<string, int>(StringComparer.Ordinal);
            using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            var from = Math.Max(0, stream.Length - ScanBytes);
            stream.Position = from;
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1 << 16);
            if (from > 0) reader.ReadLine(); // the first line read back is cut through its middle
            var parser = new GameLogParser();
            string? line;
            var lines = 0;
            while ((line = reader.ReadLine()) != null)
            {
                if ((++lines & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
                if (parser.Feed(line).HasFlag(GameLogChange.AreaNamed) && parser.State is { AreaName: { } name, AreaLevel: { } level, IsTown: false })
                    found[Guide.Key(name)] = level;
            }
            foreach (var (key, level) in found) _levels.TryAdd(key, level);
            Log.Detail($"Campaign mode: {found.Count} zones' levels read from the end of the game's log ({logFile})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Campaign mode: the zones' levels were not read from the game's log ({ex.Message}); the next zone's level shows once it is visited.");
        }
    }, ct);
}
