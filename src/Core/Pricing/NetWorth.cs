using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using PoE2PriceTool.Config;

namespace PoE2PriceTool.Pricing;

/// <summary>One Ctrl+C counted on the Net worth card: the item's name as the Currency Exchange knows it, how many were in the stack, and when.</summary>
public sealed record CountedStack
{
    public string Name { get; init; } = "";
    public int Count { get; init; } = 1;
    /// <summary>ISO 8601 UTC, to the second ("2026-12-21T09:20:00Z").</summary>
    public string At { get; init; } = "";
}

/// <summary>One line of the Net worth card: every counted stack of one item, added together.</summary>
public sealed record NetWorthRow(string Name, long Count, int Stacks);

/// <summary>
/// The Net worth card's list (round 96) - Dillon 12-21 08:35 UTC: "I would love to get like a net worth calculator. The idea would just be that you just
/// Control-C a bunch of stacks of things in game. It'd be currency and things like that, so it wouldn't be like items you have to look up. But then it
/// just adds them together so you can see how much money you have. You could throw it inside the stash tabs".
/// Kept in data/net-worth.json: <code>{ "format": 1, "stacks": [ { "name": "Exalted Orb", "count": 20, "at": "&lt;ISO UTC&gt;" } ] }</code>
/// CLAUDE-CHOICE(net-worth-kept): the counted stacks are kept between starts of the app (data/net-worth.json) until "Clear" | IMPLIES: a count can be
/// built over several sittings; a new count starts with "Clear".
/// CLAUDE-CHOICE(net-worth-stacks-not-prices): the file keeps what was counted, never a price; the card prices it at the Currency Exchange rates of the
/// moment | IMPLIES: the total moves with the market each hour, as the title bar's prices do; it is never the worth at the time of the copy.
/// A file that does not read is never written over: the card says so and counts nothing until it reads again.
/// </summary>
public sealed class NetWorthList
{
    public const string FileName = "net-worth.json";
    public const int CurrentFormat = 1;

    readonly string _path;
    readonly List<CountedStack> _stacks = [];

    public NetWorthList(string? path = null) => _path = path ?? Paths.Data(FileName);

    /// <summary>False for Claude's check runs: the list changes on screen only, nothing is written.</summary>
    public bool SaveChanges { get; init; } = true;

    /// <summary>Why net-worth.json was not read, or null. While it is set nothing is counted or saved over the file.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Every stack counted, oldest first.</summary>
    public IReadOnlyList<CountedStack> Stacks => _stacks;

    /// <summary>
    /// The stacks of each item added together, in the order each item was first counted.
    /// CLAUDE-CHOICE(net-worth-rows-merge): stacks merge by name, case aside (three stacks of Exalted Orbs are one row, "3 stacks") | IMPLIES: a row's ✕
    /// takes every stack of that item off.
    /// </summary>
    public IReadOnlyList<NetWorthRow> Rows =>
        _stacks.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(g => new NetWorthRow(g.First().Name, g.Sum(s => (long)s.Count), g.Count())).ToList();

    sealed class NetWorthFile
    {
        public int Format { get; set; } = CurrentFormat;
        public List<CountedStack>? Stacks { get; set; }
    }

    static readonly JsonSerializerOptions WriteOptions = new(ConfigStore.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Reads the file (again). No file: nothing counted.</summary>
    public void Load()
    {
        _stacks.Clear();
        LoadError = null;
        if (!File.Exists(_path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<NetWorthFile>(File.ReadAllText(_path), ConfigStore.Options) ?? throw new JsonException("the file holds no object");
            if (file.Format > CurrentFormat) throw new JsonException($"it is format {file.Format}; this app reads format {CurrentFormat}");
            foreach (var s in file.Stacks ?? [])
                if (s is { Name.Length: > 0 }) _stacks.Add(s with { Count = Math.Max(1, s.Count), At = s.At ?? "" });
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _stacks.Clear();
            LoadError = ex.Message;
            Log.Warn($"{FileName} was not read, so the Net worth card counts nothing and saves nothing over it until it reads again: {ex.Message}");
        }
    }

    /// <summary>One stack counted. Null when done, else why not (nothing changed).</summary>
    public string? Add(string name, int count)
    {
        if (LoadError is not null) return Refused();
        _stacks.Add(new CountedStack { Name = name, Count = Math.Max(1, count), At = Now() });
        return Commit();
    }

    /// <summary>The last stack counted taken off again; null when there was none.</summary>
    public CountedStack? UndoLast()
    {
        if (LoadError is not null || _stacks.Count == 0) return null;
        var last = _stacks[^1];
        _stacks.RemoveAt(_stacks.Count - 1);
        Commit();
        return last;
    }

    /// <summary>Every stack of one item taken off; how many there were.</summary>
    public int Remove(string name)
    {
        if (LoadError is not null) return 0;
        var n = _stacks.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (n > 0) Commit();
        return n;
    }

    /// <summary>Everything counted taken off.</summary>
    public void Clear()
    {
        if (LoadError is not null || _stacks.Count == 0) return;
        _stacks.Clear();
        Commit();
    }

    string Refused() => $"Not counted: {FileName} could not be read ({LoadError}), and the app never writes over a file it could not read.";

    string? Commit()
    {
        if (!SaveChanges) return null;
        try
        {
            var file = Paths.EnsureParent(_path);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new NetWorthFile { Format = CurrentFormat, Stacks = [.. _stacks] }, WriteOptions) + "\n");
            File.Move(tmp, file, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{FileName} was not written ({ex.Message}); the count shows on the card but is not kept for the next start.");
            return $"{FileName} could not be written ({ex.Message}): the count is not kept for the next start.";
        }
    }

    static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
