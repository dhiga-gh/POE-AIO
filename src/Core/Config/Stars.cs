using System.Text.Json;

namespace PoE2PriceTool.Config;

/// <summary>
/// stars.json - a star on a modifier, by item class: gold, always ticked on a price check; silver, added by Accurate search; none, not ticked even when
/// notable-affixes.json names it. Dillon 12-06 10:00: "I wonder if we could do like a star system next to the modifiers. So like I gave you all the stars,
/// like essentially earlier, or some of them. There's probably more to do, but that writes like to the JSON and then just like adds like a new tag, which is
/// like auto search this modifier sort of thing on price checks. I'd want 2 levels of this. So one, maybe like a gold star is like always include this one
/// by default, and then a silver star, which is like, I'll call it like accurate search."
/// CLAUDE-CHOICE(stars-own-file): stars are saved in a file of their own, config/stars.json, not in notable-affixes.json - saving the catalogue through
/// the app would drop its comments, which hold his words | IMPLIES: his catalogue stays as he wrote it; a star adds to it or overrides it.
/// CLAUDE-CHOICE(stars-file-shape): the file is an object with one list, "stars" (as notable-affixes.json has "items"), each { "itemClass", "text",
/// "star" } | IMPLIES: another field can be added later beside the list without changing what an old file means.
/// </summary>
public sealed class StarsFile
{
    public List<StarEntry> Stars { get; set; } = [];
}

/// <summary>One star: the game's item class, the line's trade text (# for numbers; a hybrid's lines joined with " / ") and "gold", "silver" or "none".</summary>
public sealed class StarEntry
{
    public string ItemClass { get; set; } = "";
    public string Text { get; set; } = "";
    public string Star { get; set; } = "";
}

/// <summary>
/// The stars as read at one moment, for looking a line up: by class and the text key the app uses for trade texts (ModCategories.Key: case, "+" signs,
/// spaces and " (Local)" do not matter).
/// </summary>
public sealed class StarBook
{
    public static readonly StarBook Empty = new([]);

    readonly Dictionary<string, string> _byKey = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<(IReadOnlyList<string> Parts, string Star)>> _hybrids = new(StringComparer.Ordinal);
    /// <summary>Each class's entries as written (the last one for a line wins), for StarredOf.</summary>
    readonly Dictionary<string, Dictionary<string, (string Text, string Star)>> _byClass = new(StringComparer.Ordinal);

    public StarBook(IEnumerable<StarEntry> entries)
    {
        foreach (var x in entries)
        {
            var cls = ClassKey(x.ItemClass);
            var key = ModCategories.Key(x.Text);
            // A later entry for the same line wins (the app never writes two; a hand edit might).
            _byKey[cls + "|" + key] = x.Star;
            if (!_byClass.TryGetValue(cls, out var mine)) _byClass[cls] = mine = new Dictionary<string, (string Text, string Star)>(StringComparer.Ordinal);
            mine[key] = (x.Text, x.Star);
            if (key.Contains(" / ", StringComparison.Ordinal))
            {
                if (!_hybrids.TryGetValue(cls, out var list)) _hybrids[cls] = list = [];
                list.RemoveAll(h => string.Join(" / ", h.Parts) == key);
                list.Add((key.Split(" / "), x.Star));
            }
        }
    }

    public bool IsEmpty => _byKey.Count == 0;

    static string ClassKey(string? itemClass) => (itemClass ?? "").Trim().ToLowerInvariant();

    /// <summary>The star stars.json gives this line (or hybrid, by its whole text) for this class; null when it has no entry.</summary>
    public string? Of(string? itemClass, string tradeText) =>
        string.IsNullOrWhiteSpace(itemClass) ? null : _byKey.GetValueOrDefault(ClassKey(itemClass) + "|" + ModCategories.Key(tradeText));

    /// <summary>
    /// The lines (one-line entries, as written: "Adds # to # Fire damage to Attacks") stars.json gives this star for this class, in the file's order - the
    /// price check's "not" group reads the gold ones (T56, ItemPricer.NotGroup). A hybrid's entry (its lines joined with " / ") is not one of them.
    /// </summary>
    public IReadOnlyList<string> StarredOf(string? itemClass, string star) =>
        string.IsNullOrWhiteSpace(itemClass) || !_byClass.TryGetValue(ClassKey(itemClass), out var mine) ? []
        : mine.Values.Where(x => x.Star == star && !x.Text.Contains(" / ", StringComparison.Ordinal)).Select(x => x.Text).ToList();

    /// <summary>The hybrids starred for this class: each one's lines' keys (ModCategories.Key) and its star.</summary>
    public IReadOnlyList<(IReadOnlyList<string> Parts, string Star)> HybridsOf(string? itemClass) =>
        string.IsNullOrWhiteSpace(itemClass) ? [] : _hybrids.GetValueOrDefault(ClassKey(itemClass)) is { } list ? list : [];
}

/// <summary>
/// Reads and writes config/stars.json. The stars are read again whenever the file changed on disk (a hand edit counts at the next price check).
/// A save writes a temp file and renames it over stars.json; a read error is logged and leaves the stars as they were.
/// </summary>
public static class Stars
{
    public const string FileName = "stars.json";
    public const string Gold = "gold", Silver = "silver", None = "none";

    static readonly object Gate = new();
    static List<StarEntry> _entries = [];
    static StarBook _book = StarBook.Empty;
    /// <summary>The file's last write time when it was last read or written (MinValue: no file).</summary>
    static DateTime _stamp;
    static bool _read;
    /// <summary>The last read found a mistake in the file: the next write copies the file to data/backups/ first (his hand edit is never lost).</summary>
    static bool _readFailed;
    static bool _backedUp;
    /// <summary>Why the last read of the file failed (a mistake in it, or it could not be read), or null when it read: while set, Set refuses (S4 - his
    /// hand-edited file is never overwritten).</summary>
    static string? _readError;
    /// <summary>N5 (CHK3): _readError came from a moment's failure (the file's time or text could not be read just now): the next look reads it again,
    /// even when the file has not changed.</summary>
    static bool _readErrorPassing;
    /// <summary>Each line's star in the file before this run's first click on it (null: no entry), by class and text key (N3, CHK3).</summary>
    static readonly Dictionary<string, string?> _before = new(StringComparer.Ordinal);

    /// <summary>Why stars.json could not be read the last time it was looked at, or null when it read (or there is none): a star click is refused
    /// while this is set, and the star buttons say so.</summary>
    public static string? ReadError
    {
        get
        {
            lock (Gate)
            {
                Refresh();
                return _readError;
            }
        }
    }

    /// <summary>The next star of a click: none -> gold -> silver -> none.
    /// CLAUDE-CHOICE(star-click-cycles): one button per line, each click the next star in that order, saved at once for the item's class.</summary>
    public static string Next(string star) => star switch { Gold => Silver, Silver => None, _ => Gold };

    /// <summary>The stars as they are now (read again when the file changed).</summary>
    public static StarBook Current()
    {
        lock (Gate)
        {
            Refresh();
            return _book;
        }
    }

    /// <summary>
    /// Sets one line's star for a class and saves stars.json at once; a null star takes the line's entry out (the line then shows what the catalogue
    /// gives it, as with no entry). Throws IOException / UnauthorizedAccessException when the file cannot be written, and InvalidDataException while the
    /// last read of the file failed (ReadError) - his file is then left as it is (the stars in memory stay as they were either way).
    /// S2 (the T1a review): a star cycle that comes back to what the line shows with no entry removes the entry instead of writing it, so the catalogue's
    /// own state (its upToTier, requireOneOf, requireAll) is back after a full cycle.
    /// plain: the star the line shows with no entry of its own (a star click passes it): a star equal to it takes the entry out, as a null star does -
    /// unless the line's entry before this run's first click on it had this same star, which is then written back (N3, CHK3: an entry he had, such as a
    /// gold that keeps the line ticked past the catalogue's tier limit on other items, is never lost to a full cycle).
    /// </summary>
    public static void Set(string itemClass, string tradeText, string? star, string? plain = null)
    {
        lock (Gate)
        {
            Refresh();
            if (_readError != null)
                throw new InvalidDataException($"{FileName} was not changed, because its last read failed ({_readError}). Correct the file and click again.");
            var cls = itemClass.Trim();
            var key = ModCategories.Key(tradeText);
            bool Same(StarEntry x) => x.ItemClass.Trim().Equals(cls, StringComparison.OrdinalIgnoreCase) && ModCategories.Key(x.Text) == key;
            var line = cls.ToLowerInvariant() + "|" + key;
            if (!_before.ContainsKey(line)) _before[line] = _entries.LastOrDefault(Same)?.Star;
            if (star != null && star == plain && _before[line] != star) star = null;
            var entries = _entries.Where(x => !Same(x)).ToList();
            if (star != null) entries.Add(new StarEntry { ItemClass = cls, Text = tradeText, Star = star });
            else if (entries.Count == _entries.Count) return; // no entry to take out: nothing to write
            Write(entries);
            _entries = entries;
            _book = new StarBook(Usable(entries));
        }
    }

    /// <summary>The entries a StarBook is built from: each with a class, a text and a star of gold, silver or none (S6: the live book and the read one
    /// alike).</summary>
    static IEnumerable<StarEntry> Usable(IEnumerable<StarEntry> entries) =>
        entries.Where(x => x.ItemClass.Length > 0 && x.Text.Length > 0 && x.Star is Gold or Silver or None);

    static void Refresh()
    {
        var path = Paths.Config(FileName);
        DateTime stamp;
        try { stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readError = $"its time could not be read: {ex.Message}";
            _readErrorPassing = true;
            return;
        }
        if (_read && stamp == _stamp && !_readErrorPassing) return;
        _readErrorPassing = false;
        if (stamp == DateTime.MinValue)
        {
            // No file (yet): no stars - the catalogue alone decides, as before stars.
            _read = true;
            _stamp = stamp;
            _entries = [];
            _book = StarBook.Empty;
            _readFailed = false;
            _readError = null;
            return;
        }
        try
        {
            var file = JsonSerializer.Deserialize<StarsFile>(File.ReadAllText(path), ConfigStore.Options) ?? new StarsFile();
            var entries = (file.Stars ?? []).Where(x => x != null).Select(x => new StarEntry
            {
                ItemClass = (x.ItemClass ?? "").Trim(), Text = (x.Text ?? "").Trim(), Star = (x.Star ?? "").Trim().ToLowerInvariant(),
            }).ToList();
            foreach (var bad in entries.Where(x => x.ItemClass.Length == 0 || x.Text.Length == 0 || x.Star is not (Gold or Silver or None)))
                Log.Warn($"{FileName}: the entry \"{bad.ItemClass}\" / \"{bad.Text}\" / \"{bad.Star}\" is not used (it needs an itemClass, a text and a star of gold, silver or none)");
            _entries = entries;
            _book = new StarBook(Usable(entries));
            _readFailed = false;
            _readError = null;
            _read = true;
            _stamp = stamp;
        }
        catch (JsonException ex)
        {
            // The stars stay as they were; this version of the file is not tried again until it changes, and no star click writes over it (S4).
            Log.Warn($"{FileName} has a mistake and was not read, so the stars stay as they were and a star click changes nothing until it is corrected: {ex.Message}");
            _readFailed = true;
            _readError = $"a mistake in it: {ex.Message}";
            _read = true;
            _stamp = stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Being written by something else this moment: tried again at the next look-up; a click until then is refused (S4).
            Log.Warn($"{FileName} could not be read just now, so the stars stay as they were: {ex.Message}");
            _readError = $"it could not be read: {ex.Message}";
            _readErrorPassing = true;
        }
    }

    // CLAUDE-CHOICE(stars-save-readable): written with readable characters ("#%", "'"), as header.json is, because he edits the file by hand.
    static readonly JsonSerializerOptions WriteOptions = new(ConfigStore.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The comment the file starts with, written again at every save (a save writes the file whole, so a comment of his own elsewhere in it is not kept).
    /// CLAUDE-CHOICE(stars-header-rewritten): the app writes these lines at the top of every save | IMPLIES: his words stay in the file after the app
    /// changes it; other comments in it do not.
    /// </summary>
    public static readonly string Header = string.Join("\n",
    [
        "// Stars on modifiers, by item class - set by the star buttons on the price check page and in the affix picker; it can be edited by hand too.",
        "// Dillon 12-06 10:00: \"I wonder if we could do like a star system next to the modifiers. So like I gave you all the stars, like essentially earlier,",
        "// or some of them. There's probably more to do, but that writes like to the JSON and then just like adds like a new tag, which is like auto search this",
        "// modifier sort of thing on price checks. I'd want 2 levels of this. So one, maybe like a gold star is like always include this one by default, and",
        "// then a silver star, which is like, I'll call it like accurate search.\"",
        "//   itemClass  the game's class name: Spear, Ring, Body Armour ... (as notable-affixes.json names them)",
        "//   text       the line as the trade site writes it, # for numbers (\"#% increased Physical Damage\"); a hybrid: its lines joined with \" / \"",
        "//   star       \"gold\": always ticked on a price check; \"silver\": added by Accurate search; \"none\": not ticked, even when notable-affixes.json ticks it",
        "// A line with no entry here is gold when notable-affixes.json ticks it on the item, else none. The settings' tier limit (upToTier) still applies.",
        "// The app writes this file whole when a star is clicked (these lines are written again, other comments are not kept) and copies it to the data",
        "// folder's backups/ before its first change in each run.",
        "",
    ]);

    static void Write(List<StarEntry> entries)
    {
        var path = Paths.Config(FileName);
        if (File.Exists(path) && (!_backedUp || _readFailed)) Backup(path);
        _backedUp = true;
        var json = Header + JsonSerializer.Serialize(new StarsFile { Stars = entries }, WriteOptions) + "\n";
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
        _stamp = File.GetLastWriteTimeUtc(path);
        _read = true;
        _readFailed = false;
    }

    /// <summary>A copy of stars.json in the data folder's backups/, the time in its name; nothing there is ever deleted by the app.</summary>
    static void Backup(string path)
    {
        var dir = Paths.Data("backups");
        Directory.CreateDirectory(dir);
        var stem = $"stars-{DateTime.Now:yyyyMMdd-HHmmss}";
        var target = Path.Combine(dir, stem + ".json");
        for (var n = 2; File.Exists(target); n++) target = Path.Combine(dir, $"{stem}-{n}.json");
        File.Copy(path, target);
        Log.Info($"{FileName} copied to {target} before the stars change");
    }

    /// <summary>
    /// True when notable-affixes.json names this line for this class (an entry whose classes include it, or an entry for every class) - whatever its tier,
    /// base or required lines. For the affix picker, which shows no item.
    /// </summary>
    public static bool CatalogueNames(NotableAffixes notable, string itemClass, string tradeText)
    {
        var key = ModCategories.Key(tradeText);
        foreach (var entry in notable.Items)
        {
            var classes = entry.ItemClasses.Append(entry.ItemClass).Where(c => c.Length > 0).ToList();
            if (classes.Count > 0 && !classes.Any(c => PoE2PriceTool.Data.ShieldClasses.Covers(c, itemClass))) continue;   // shield-classes-1.0
            if (entry.RequireOneOf.Concat(entry.RequireAll).Concat(entry.Affixes).Any(s => ModCategories.Key(s.Text) == key)) return true;
        }
        return false;
    }
}
