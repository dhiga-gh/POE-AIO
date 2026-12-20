using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PoE2PriceTool.Config;

namespace PoE2PriceTool.App.Compendium;

/// <summary>One saved regex of the Compendium's Regex sub-tab: its title, the regex as typed for the game's search box, his notes, when it was made and changed.</summary>
public sealed record RegexEntry
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Regex { get; init; } = "";
    public string Notes { get; init; } = "";
    /// <summary>ISO 8601 UTC, to the second ("2026-12-11T15:20:00Z").</summary>
    public string Created { get; init; } = "";
    public string Updated { get; init; } = "";
    /// <summary>
    /// CLAUDE-CHOICE(regex-file-unknown-keys-kept): keys the app does not know (one added by hand) are kept and written back at the next save |
    /// IMPLIES: a field he adds to an entry or to the file survives the app's saves; the app never shows or edits it.
    /// </summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>
/// The saved regexes of the Compendium's Regex sub-tab - the owner 12-11: "can we build something for the compendium to hold regex statements then a
/// clicking then would copy that regex. it would also need notes and a title." His own file, config\regexes.json:
/// <code>{ "format": 1, "regexes": [ { "id": "&lt;guid&gt;", "title": "", "regex": "", "notes": "", "created": "&lt;ISO UTC&gt;", "updated": "&lt;ISO UTC&gt;" } ] }</code>
/// No file: an empty list, and no file is written until the first save. A file that cannot be read (a mistake in it, locked, no access) is never
/// written over: the tab says so and every save is refused until it reads again (as kept-searches.json and stars.json do). A save writes a file beside
/// it and swaps it in, keeping the version before as regexes.json.bak.
/// CLAUDE-CHOICE(regex-store-in-app): the store lives in src/App/Compendium beside the tab (as the Skill tree's TreeBuilds lives beside its tab), not in
/// src/Core | IMPLIES: the command line and the MCP relay cannot read the regexes; only the window's Regex sub-tab does.
/// </summary>
public sealed class RegexLibrary
{
    public const string FileName = "regexes.json";
    public const int CurrentFormat = 1;

    readonly string _path;
    readonly List<RegexEntry> _entries = [];
    Dictionary<string, JsonElement>? _extra;
    DateTime _stamp = DateTime.MinValue;

    /// <summary>The store on config\regexes.json, or on another file.</summary>
    public RegexLibrary(string? path = null) => _path = path ?? Paths.Config(FileName);

    /// <summary>
    /// The entries in the file's order.
    /// CLAUDE-CHOICE(regex-order-oldest-first): a new regex goes at the end of the file and the cards show the file's order - oldest first, an edit
    /// keeps its place | IMPLIES: the newest regex is the last card; reordering is by hand in the file (the app keeps whatever order it finds).
    /// </summary>
    public IReadOnlyList<RegexEntry> Entries => _entries;

    /// <summary>Why regexes.json was not read, or null. While it is set nothing is saved over the file.</summary>
    public string? LoadError { get; private set; }

    /// <summary>
    /// False for Claude's check runs: the list changes on screen only, nothing is written.
    /// CLAUDE-CHOICE(regex-check-runs-write-nothing): as KeptSearchStore.SaveChanges, a check run never writes regexes.json | IMPLIES: a check run
    /// started on his own config folder cannot change his regexes.
    /// </summary>
    public bool SaveChanges { get; init; } = true;

    // CLAUDE-CHOICE(regex-save-readable): written with readable characters (a regex's " < > & + ' stay as typed, only " and \ escaped), as stars.json
    // is | IMPLIES: the file can be read and edited by hand; it is still plain JSON.
    static readonly JsonSerializerOptions WriteOptions = new(ConfigStore.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Reads the file (again). No file: no regexes.</summary>
    public void Load()
    {
        _entries.Clear();
        _extra = null;
        LoadError = null;
        _stamp = Stamp();
        if (!File.Exists(_path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<RegexFile>(File.ReadAllText(_path), ConfigStore.Options)
                       ?? throw new JsonException("the file holds no object");
            // CLAUDE-CHOICE(regex-format-newer-refused): a file whose "format" is above 1 is treated as one that cannot be read (shown, never saved
            // over); a missing format reads as 1 | IMPLIES: a newer app's file is safe from an older app; a hand-made file without "format" works.
            if (file.Format > CurrentFormat)
                throw new JsonException($"it is format {file.Format}; this app reads format {CurrentFormat}");
            // CLAUDE-CHOICE(regex-entries-mended-on-read): an entry with no id (made by hand) or the id of an entry before it gets a new id; null
            // fields read as empty; nothing is dropped | IMPLIES: every entry in the file shows as a card; the new ids are written at the next save.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in file.Regexes ?? [])
            {
                if (e is null) continue;
                var id = string.IsNullOrWhiteSpace(e.Id) || !seen.Add(e.Id) ? NewId() : e.Id;
                seen.Add(id);
                _entries.Add(e with
                {
                    Id = id, Title = e.Title ?? "", Regex = e.Regex ?? "", Notes = e.Notes ?? "", Created = e.Created ?? "", Updated = e.Updated ?? "",
                });
            }
            _extra = file.Extra;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _entries.Clear();
            _extra = null;
            LoadError = ex.Message;
            Log.Warn($"{FileName} was not read, so the Regex sub-tab shows nothing and saves nothing over it until it reads again: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the file again when it changed on disk since it was read (edited by hand while the app runs).
    /// CLAUDE-CHOICE(regex-reread-before-save): the file is read again before every save and delete, and when the tab is shown, if its time changed |
    /// IMPLIES: a hand edit made while the app runs is never lost to a save from the app; an entry being edited that the hand edit removed is saved as a
    /// new one.
    /// </summary>
    public void Refresh()
    {
        if (Stamp() != _stamp) Load();
    }

    /// <summary>A new regex (id null, or an id no longer in the file) or a changed one. Null when saved, else why not (nothing changed).</summary>
    public string? Save(string? id, string title, string regex, string notes)
    {
        Refresh();
        if (LoadError is not null) return Refused();
        var now = Now();
        var list = new List<RegexEntry>(_entries);
        var at = id is null ? -1 : list.FindIndex(e => e.Id == id);
        if (at >= 0) list[at] = list[at] with { Title = title, Regex = regex, Notes = notes, Updated = now };
        else list.Add(new RegexEntry { Id = NewId(), Title = title, Regex = regex, Notes = notes, Created = now, Updated = now });
        return Commit(list);
    }

    /// <summary>The regex of this id taken out. Null when done (or it was not there), else why not (nothing changed).</summary>
    public string? Delete(string id)
    {
        Refresh();
        if (LoadError is not null) return Refused();
        var list = _entries.Where(e => e.Id != id).ToList();
        return list.Count == _entries.Count ? null : Commit(list);
    }

    string Refused() =>
        $"Not saved: {FileName} could not be read ({LoadError}), and the app never writes over a file it could not read. Correct the file (or move it away) and try again.";

    string? Commit(List<RegexEntry> list)
    {
        if (!SaveChanges)
        {
            Log.Info($"{FileName} not written: a check run (the list changes on screen only)");
        }
        else
        {
            try { Write(list); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"{FileName} was not written ({ex.Message}); the regexes stay as they were.");
                return $"Not saved: {FileName} could not be written ({ex.Message}). Nothing was changed - try again.";
            }
            _stamp = Stamp();
        }
        _entries.Clear();
        _entries.AddRange(list);
        return null;
    }

    /// <summary>The file written beside it (regexes.json.tmp), then swapped in; the version before kept as regexes.json.bak.</summary>
    void Write(List<RegexEntry> list)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
        var json = JsonSerializer.Serialize(new RegexFile { Format = CurrentFormat, Regexes = [.. list], Extra = _extra }, WriteOptions) + "\n";
        var tmp = _path + ".tmp";
        var bak = _path + ".bak";
        try
        {
            File.WriteAllText(tmp, json);
            if (!File.Exists(_path))
            {
                File.Move(tmp, _path);
                return;
            }
            try { File.Replace(tmp, _path, bak, ignoreMetadataErrors: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Some folders refuse the one-step swap: the file before copied to the .bak, then the new one moved over it.
                Log.Warn($"{FileName}: the one-step swap failed ({ex.Message}) - the file before copied to {System.IO.Path.GetFileName(bak)}, then the new one moved over it");
                if (File.Exists(_path)) File.Copy(_path, bak, overwrite: true);
                File.Move(tmp, _path, overwrite: true);
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    DateTime Stamp()
    {
        try { return File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    static string NewId() => Guid.NewGuid().ToString("D");
    static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    sealed class RegexFile
    {
        public int Format { get; set; }
        public List<RegexEntry?>? Regexes { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }
}
