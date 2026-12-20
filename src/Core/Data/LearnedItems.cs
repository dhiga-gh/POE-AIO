using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PoE2PriceTool.Clipboard;

namespace PoE2PriceTool.Data;

/// <summary>
/// What copies taught the app that no list knew: data/learned-from-copies.json. Dillon 12-06 09:48: "If there's ways for us to still be able to process
/// it, and then the result of what it does is it adds that item to the JSON. Because again, you'll get all like the base information about it and like
/// what the names for the affixes and base type are when we copy the item, right?"
/// The last layer of the lookup order (ItemNames: game files > RePoE > the trade site's lists > learned from copies). A copy writes what was new to it,
/// at the copy, before its price; seen again, its entry's "seen" goes up. The release-day re-read and a trade-list refresh mark an entry a higher layer
/// now has "supersededBy" (Supersede) - it is then no longer used for lookups, never deleted.
/// CLAUDE-CHOICE(learned-file): data/learned-from-copies.json (the data folder, beside tiers.json - machine-written, out of git, one file every copy of the
/// app shares) | IMPLIES: not in config/ beside his hand-written files; the Compendium (item 8) reads it for its "seen in a copy" rows.
/// CLAUDE-CHOICE(learn-unknowns-only): a known base or line is never written | IMPLIES: the file stays a list of what release day added.
/// CLAUDE-CHOICE(learned-never-deleted): an entry a higher layer now has is marked "supersededBy" with the source and the date and is no longer used for
/// lookups | IMPLIES: the file is also the record of what release day taught the app.
/// </summary>
public sealed partial class LearnedItems
{
    public const int Format = 1;
    public static string FilePath => Paths.Data("learned-from-copies.json");

    /// <summary>A plain copy's unknown line takes no more examples than this into its entry.</summary>
    const int MaxExamples = 5;

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    readonly object _gate = new();
    /// <summary>The file as last read or written by this process; replaced whole under the gate.</summary>
    LearnedFile _file = new();

    public LearnedFile Snapshot { get { lock (_gate) return _file; } }

    /// <summary>What this process taught is in memory only: the last write did not happen (the file could not be read or written). The next write lays
    /// it over the file as it then reads (Merge).</summary>
    bool _unsaved;

    /// <summary>The file in the data folder, or an empty one when there is none or it cannot be read (logged).</summary>
    public static LearnedItems Load()
    {
        var learned = new LearnedItems();
        var read = ReadDisk();
        learned._file = read.File ?? new LearnedFile();
        if (read.File is null && read.Exists) learned.ReadError = read.Error ?? "unknown";
        return learned;
    }

    /// <summary>Why the file was there but did not read at Load (a JSON mistake, a lock), or null. While set, nothing is checked against it
    /// (Supersede, Preview) - the learned check says so (UnreadLine) instead of "nothing"; cleared once this process writes the file again.</summary>
    public string? ReadError { get; private set; }

    /// <summary>The learned check's line for a file that did not read: never "learned from copies: nothing".</summary>
    public static string UnreadLine(string why) =>
        $"learned-from-copies.json could not be read ({why.TrimEnd('.')}) - nothing checked; the file is left as it is";

    /// <summary>The file as read now. File: null when there is none or it did not read. Bad: it is there, but its text is not a learned file (a JSON
    /// mistake - it never reads as it is). Error: why it did not read.</summary>
    readonly record struct DiskRead(LearnedFile? File, bool Exists, bool Bad, string? Error);

    static DiskRead ReadDisk()
    {
        var file = FilePath;
        if (!File.Exists(file)) return new DiskRead(null, false, false, null);
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var read = JsonSerializer.Deserialize<LearnedFile>(s, Json);
            if (read is null) return new DiskRead(null, true, true, "it holds null");
            if (read.Format != Format) Log.Warn($"{file}: format {read.Format}, this app reads {Format} - read as far as it fits.");
            return new DiskRead(Clean(read), true, false, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"{file} not read ({ex.Message}); nothing learned from copies is used until it reads again.");
            return new DiskRead(null, true, ex is JsonException, ex.Message);
        }
    }

    /// <summary>
    /// R2 (the T1b review): one null in the file ("bases": {"X": null}, "itemClass": null, "modifiers": [null]) stopped the app starting. Each null entry
    /// is dropped, each null text read as "", each null list as empty - the rest of the file is used. The keys compare without case again (the reader's
    /// own dictionaries do not). N4 (CHK3): two keys that differ only in case are merged into one entry (the one seen last kept, the sightings added
    /// up, the earlier first sighting, a "supersededBy" kept) - neither is dropped at the next write.
    /// </summary>
    static LearnedFile Clean(LearnedFile f)
    {
        static List<string> Texts(List<string>? l) => l?.Where(x => x != null).ToList() ?? [];
        static List<double[]> Ranges(List<double[]>? l) => l?.Where(x => x != null).ToList() ?? [];
        static Dictionary<string, T> Dict<T>(Dictionary<string, T>? d, Action<T> clean) where T : LearnedEntry
        {
            var o = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            if (d != null)
                foreach (var (k, v) in d)
                {
                    if (k is null || v is null) continue;
                    clean(v);
                    if (!o.TryGetValue(k, out var had))
                    {
                        o[k] = v;
                        continue;
                    }
                    var (keep, other) = v.LastSeen >= had.LastSeen ? (v, had) : (had, v);
                    keep.Seen = had.Seen + v.Seen;
                    keep.FirstSeen = had.FirstSeen <= v.FirstSeen ? had.FirstSeen : v.FirstSeen;
                    keep.SupersededBy ??= other.SupersededBy;
                    Log.Warn($"{FilePath}: \"{k}\" is in it twice, in different case - read as one entry.");
                    o[k] = keep;
                }
            return o;
        }
        f.Bases = Dict(f.Bases, b =>
        {
            b.ItemClass ??= ""; b.CopyClass ??= ""; b.ClassFrom ??= ""; b.CopiedText ??= "";
            b.Rarities = Texts(b.Rarities); b.Implicits = Texts(b.Implicits); b.GrantedSkills = Texts(b.GrantedSkills);
            b.Requires ??= new LearnedRequires(0, 0, 0, 0);
        });
        f.Uniques = Dict(f.Uniques, u =>
        {
            u.Base ??= ""; u.ItemClass ??= ""; u.CopiedText ??= "";
            u.Lines = u.Lines?.Where(l => l != null).ToList() ?? [];
            foreach (var l in u.Lines)
            {
                l.Kind ??= ""; l.Text ??= ""; l.Pattern ??= "";
                l.Ranges = Ranges(l.Ranges);
            }
        });
        f.Classes = Dict(f.Classes, k =>
        {
            k.ItemClass ??= "";
            k.Bases = Texts(k.Bases);
        });
        f.Currencies = Dict(f.Currencies, c =>
        {
            c.CopyClass ??= ""; c.CopiedText ??= "";
            c.Text = Texts(c.Text);
        });
        f.Modifiers = f.Modifiers?.Where(m => m != null).ToList() ?? [];
        foreach (var m in f.Modifiers)
        {
            m.Pattern ??= ""; m.Kind ??= ""; m.Generation ??= ""; m.ModName ??= "";
            m.Tiers = (m.Tiers ?? new Dictionary<string, LearnedTier>()).Where(t => t.Key != null && t.Value != null).ToDictionary(t => t.Key, t => t.Value);
            foreach (var t in m.Tiers.Values)
            {
                t.Ranges = Ranges(t.Ranges);
                t.ItemLevels ??= [];
            }
            m.Tags = Texts(m.Tags); m.HybridWith = Texts(m.HybridWith); m.ItemClasses = Texts(m.ItemClasses); m.Bases = Texts(m.Bases); m.Examples = Texts(m.Examples);
        }
        return f;
    }

    /// <summary>
    /// The file to lay this process's changes over before a write (null when there is none, or it is set aside), and whether the write may go ahead.
    /// R1 (the T1b review): a file there that did not read was written over with this process's own entries - 40 bases with one stray character became 1.
    /// CLAUDE-CHOICE(learned-bad-file-aside): a file whose text is not a learned file is moved aside whole, to learned-from-copies.bad-&lt;time&gt;.json beside
    /// it (logged), and a new file is started with what this process holds; a file that cannot be read just now (locked, no access) is not written
    /// at all - what was taught stays in memory and is laid over the file at the next write that reads it | IMPLIES: nothing in a broken file is ever
    /// lost, but its entries are not used again until he merges the set-aside file back (or fixes and renames it).
    /// </summary>
    static bool PrepareWrite(out LearnedFile? disk)
    {
        var read = ReadDisk();
        disk = read.File;
        if (read.File != null || !read.Exists) return true;
        if (read.Bad)
        {
            var file = FilePath;
            var aside = Path.Combine(Path.GetDirectoryName(file)!, $"learned-from-copies.bad-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            for (var n = 2; File.Exists(aside); n++)
                aside = Path.Combine(Path.GetDirectoryName(file)!, $"learned-from-copies.bad-{DateTime.Now:yyyyMMdd-HHmmss}-{n}.json");
            try
            {
                File.Move(file, aside);
                Log.Warn($"{file} did not read ({read.Error}): moved aside whole to {aside}, nothing in it deleted; a new file is started.");
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"{file} did not read ({read.Error}) and could not be moved aside ({ex.Message}): not written; what this copy taught is kept in memory.");
                return false;
            }
        }
        Log.Warn($"{FilePath} could not be read just now ({read.Error}): not written; what this copy taught is kept in memory until it reads again.");
        return false;
    }

    /// <summary>The bases learned (not superseded), base -> class: ItemNames' last layer.</summary>
    public IReadOnlyDictionary<string, string> BaseToClass()
    {
        var f = Snapshot;
        return f.Bases.Where(kv => kv.Value.SupersededBy is null && kv.Value.ItemClass.Length > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value.ItemClass, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A class text learned from a copy (not superseded), or null: Engine.ClassFromCopy's last step.</summary>
    public string? ClassNamed(string copyClass)
    {
        var f = Snapshot;
        return f.Classes.TryGetValue(copyClass, out var c) && c.SupersededBy is null ? c.ItemClass : null;
    }

    /// <summary>
    /// The tier an earlier advanced copy recorded for an unknown line whose range holds this value (same text pattern, kind and class), or null.
    /// CLAUDE-CHOICE(new-line-learned-tier): a plain copy's unknown line whose value lies in a range an advanced copy recorded for that line (same text
    /// pattern, same class) shows that tier as "T2 (from an earlier copy)" | IMPLIES: shown only; still not searched.
    /// When two tiers' ranges hold it, the worse (value-tier-overlap, as ModTiers.TierForValue).
    /// </summary>
    public int? LearnedTier(string lineText, string kind, string itemClass, double value)
    {
        var key = ModifierKey(PatternOf(lineText), kind, itemClass);
        var f = Snapshot;
        var m = f.Modifiers.FirstOrDefault(x => x.SupersededBy is null && ModifierKey(x.Pattern, x.Kind, x.ItemClasses.FirstOrDefault() ?? "") == key);
        if (m is null) return null;
        int? found = null;
        foreach (var (tierText, tier) in m.Tiers)
        {
            if (!int.TryParse(tierText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) continue;
            // A one-number line's range; a two-number line ("Adds 3 to 61 ...") by the average of its ranges, as the trade site counts it.
            foreach (var r in tier.Ranges)
            {
                if (r.Length < 2) continue;
                var (lo, hi) = r.Length >= 4 ? ((r[0] + r[2]) / 2, (r[1] + r[3]) / 2) : (r[0], r[1]);
                if (value >= Math.Min(lo, hi) - 0.01 && value <= Math.Max(lo, hi) + 0.01) found = found is { } had ? Math.Max(had, n) : n;
            }
        }
        return found;
    }

    [GeneratedRegex(@"[+-]?\d+(?:\.\d+)?")] private static partial Regex Numbers();

    /// <summary>A line with its numbers as # and its case kept ("32% increased Voltaic Spell Damage" -> "#% increased Voltaic Spell Damage").</summary>
    public static string PatternOf(string line) => Numbers().Replace(line.Trim(), "#");

    static string ModifierKey(string pattern, string kind, string itemClass) =>
        $"{StatIndex.Normalize(pattern)}|{kind}|{itemClass.ToLowerInvariant()}";

    /// <summary>
    /// What this copy taught: each of the read's new things (CopiedItemReader.Result.New) written or counted again ("seen"), at the copy, before its
    /// price. Returns one line per entry added or updated ("base Voltaic Spear (new)", "line ... (seen 2)"); empty when nothing was new. The file is read
    /// again under the lock first, so another copy of the app's entries are kept (merged by key), then written whole through a temporary file.
    /// </summary>
    public List<string> Record(CopiedItem c, CopiedItemReader.Result read, Engine e)
    {
        var changed = new List<string>();
        if (read.New.Count == 0) return changed;
        var now = DateTime.UtcNow;
        var item = read.Item;
        var cls = item.ItemClass;
        lock (_gate)
        {
            using var mutex = CrossProcessLock();
            // R1: the file as it reads now, with anything only in memory laid over it; a file that does not read is never written over.
            var canWrite = PrepareWrite(out var disk);
            var f = disk is null ? _file : _unsaved ? Merge(disk, _file) : disk;
            foreach (var thing in read.New)
            {
                switch (thing.Kind)
                {
                    case "base":
                    {
                        if (item.BaseType.Length == 0) break; // a magic name whose base no list holds: nothing to key it by
                        var had = f.Bases.TryGetValue(item.BaseType, out var b);
                        b ??= new LearnedBase { FirstSeen = now, CopiedText = c.RawText };
                        // Where its class came from is kept as the first copy found it; a later copy reads it back from this entry ("base, learned").
                        // R4 (the T1b review): each copy's own "Item Class:" is mapped again (CopiedItemReader.ToTradeItem), so a class the first copy
                        // got wrong (a made-up copy, or one taken while the game's files were not loaded) is replaced - logged.
                        if (!had || !read.ClassFrom.StartsWith("base", StringComparison.Ordinal))
                        {
                            if (had && b.ItemClass.Length > 0 && cls.Length > 0 && !b.ItemClass.Equals(cls, StringComparison.OrdinalIgnoreCase))
                                Log.Warn($"LEARNED CLASS REPLACED: {item.BaseType} - was {b.ItemClass}, this copy's \"{c.ItemClass}\" reads {cls} ({read.ClassFrom})");
                            b.ItemClass = cls;
                            b.CopyClass = c.ItemClass;
                            b.ClassFrom = read.ClassFrom;
                        }
                        if (!b.Rarities.Contains(c.Rarity)) b.Rarities.Add(c.Rarity);
                        b.Requires = new LearnedRequires(c.RequiredLevel, c.RequiredStr, c.RequiredDex, c.RequiredInt);
                        foreach (var l in c.ImplicitLines) if (!b.Implicits.Contains(l.Text)) b.Implicits.Add(l.Text);
                        foreach (var g in c.GrantedSkills) if (!b.GrantedSkills.Contains(g)) b.GrantedSkills.Add(g);
                        b.MaxSocketsSeen = Math.Max(b.MaxSocketsSeen, c.RuneSockets);
                        b.OnTradeSite = e.TradeItems?.HasType(item.BaseType) ?? false;
                        Seen(b, now);
                        f.Bases[item.BaseType] = b;
                        changed.Add($"base {item.BaseType} ({(had ? $"seen {b.Seen}" : "new")})");
                        break;
                    }
                    case "unique":
                    {
                        var had = f.Uniques.TryGetValue(item.Name, out var u);
                        u ??= new LearnedUnique { FirstSeen = now, CopiedText = c.RawText };
                        u.Base = item.BaseType;
                        u.ItemClass = cls;
                        if (u.Lines.Count == 0) u.Lines = LinesOf(read);
                        u.OnTradeSite = e.TradeItems?.HasUnique(item.Name) ?? false;
                        Seen(u, now);
                        f.Uniques[item.Name] = u;
                        changed.Add($"unique {item.Name} ({(had ? $"seen {u.Seen}" : "new")})");
                        break;
                    }
                    case "class":
                    {
                        var had = f.Classes.TryGetValue(thing.Text, out var k);
                        k ??= new LearnedClass { FirstSeen = now, ItemClass = thing.Text };
                        k.Category = e.CategoryFor(thing.Text);
                        if (item.BaseType.Length > 0 && !k.Bases.Contains(item.BaseType)) k.Bases.Add(item.BaseType);
                        Seen(k, now);
                        f.Classes[thing.Text] = k;
                        changed.Add($"class {thing.Text} ({(had ? $"seen {k.Seen}" : "new")})");
                        break;
                    }
                    case "currency":
                    {
                        var had = f.Currencies.TryGetValue(thing.Text, out var cur);
                        cur ??= new LearnedCurrency { FirstSeen = now, CopiedText = c.RawText, CopyClass = c.ItemClass, Text = CurrencyText(c.RawText) };
                        cur.StackMax = StackMax(c.RawText) ?? cur.StackMax;
                        cur.OnExchange = e.Rates.ByName(thing.Text) != null;
                        cur.OnTradeSite = e.TradeItems?.HasType(thing.Text) ?? false;
                        Seen(cur, now);
                        f.Currencies[thing.Text] = cur;
                        changed.Add($"currency {thing.Text} ({(had ? $"seen {cur.Seen}" : "new")})");
                        break;
                    }
                }
            }
            // The unknown lines: one entry per pattern, kind and class, each with the tiers and ranges advanced copies showed.
            for (var i = 0; i < item.Mods.Count && i < read.Parts.Count; i++)
            {
                if (item.Mods[i].StatId != null) continue;
                foreach (var part in read.Parts[i])
                {
                    var pattern = PatternOf(part.Line.Text);
                    var key = ModifierKey(pattern, part.Mod.Kind, cls);
                    var m = f.Modifiers.FirstOrDefault(x => ModifierKey(x.Pattern, x.Kind, x.ItemClasses.FirstOrDefault() ?? "") == key);
                    var had = m != null;
                    if (m is null)
                    {
                        m = new LearnedModifier { Pattern = pattern, Kind = part.Mod.Kind, FirstSeen = now, ItemClasses = [cls] };
                        f.Modifiers.Add(m);
                    }
                    if (part.Mod.Generation.Length > 0) m.Generation = part.Mod.Generation;
                    if (part.Mod.ModName.Length > 0) m.ModName = part.Mod.ModName;
                    if (part.Mod.GameTier is { } t && part.Line.Ranges.Count > 0)
                    {
                        var tierKey = t.ToString(CultureInfo.InvariantCulture);
                        if (!m.Tiers.TryGetValue(tierKey, out var tier)) m.Tiers[tierKey] = tier = new LearnedTier();
                        var range = part.Line.Ranges.SelectMany(r => new[] { r.Min, r.Max }).ToArray();
                        if (!tier.Ranges.Any(r => r.SequenceEqual(range))) tier.Ranges.Add(range);
                        if (c.ItemLevel > 0 && !tier.ItemLevels.Contains(c.ItemLevel)) tier.ItemLevels.Add(c.ItemLevel);
                    }
                    foreach (var tag in part.Mod.Tags) if (!m.Tags.Contains(tag)) m.Tags.Add(tag);
                    foreach (var other in part.Mod.Lines.Where(l => l != part.Line).Select(l => PatternOf(l.Text)))
                        if (!m.HybridWith.Contains(other)) m.HybridWith.Add(other);
                    if (item.BaseType.Length > 0 && !m.Bases.Contains(item.BaseType)) m.Bases.Add(item.BaseType);
                    if (m.Examples.Count < MaxExamples && !m.Examples.Contains(part.Line.Text)) m.Examples.Add(part.Line.Text);
                    m.CheckedOnTradeSite = e.TradeListsCheckedAt?.ToUniversalTime();
                    Seen(m, now);
                    changed.Add($"line \"{pattern}\" ({(had ? $"seen {m.Seen}" : "new")})");
                }
            }
            if (changed.Count > 0)
            {
                _unsaved = !(canWrite && Write(f));
                if (!_unsaved) ReadError = null;
            }
            _file = f;
        }
        return changed;
    }

    static void Seen(LearnedEntry entry, DateTime now)
    {
        entry.Seen++;
        entry.LastSeen = now;
    }

    static List<LearnedLine> LinesOf(CopiedItemReader.Result read)
    {
        var lines = new List<LearnedLine>();
        for (var i = 0; i < read.Item.Mods.Count && i < read.Parts.Count; i++)
            foreach (var part in read.Parts[i])
                lines.Add(new LearnedLine
                {
                    Kind = part.Mod.Kind, Text = part.Line.Text, Pattern = PatternOf(part.Line.Text),
                    Ranges = part.Line.Ranges.Select(r => new[] { r.Min, r.Max }).ToList(), TradeId = read.Item.Mods[i].StatId,
                });
        return lines;
    }

    [GeneratedRegex(@"Stack Size: [\d,.]+/(?<max>[\d,.]+)")] private static partial Regex StackMaxRegex();

    static int? StackMax(string raw) =>
        StackMaxRegex().Match(raw) is { Success: true } m && int.TryParse(m.Groups["max"].Value.Replace(",", "").Replace(".", ""), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>A currency copy's own text: the lines of its sections after the name plate, the stack size left out.</summary>
    static List<string> CurrencyText(string raw) =>
        raw.Split("--------").Skip(1).SelectMany(s => s.Split('\n')).Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("Stack Size:", StringComparison.Ordinal)).ToList();

    /// <summary>
    /// Each entry a higher layer now has is marked "supersededBy" (source and date) and no longer used: a base the game's files or RePoE have, a unique
    /// or base the trade site lists, a class the game's files or RePoE name, a currency the exchange trades or the game's files have, a line the trade
    /// site's stat list matches (its trade id kept). Run when the game's files load, after a trade-list refresh, at start. Returns the learned check
    /// line ("learned from copies: 4 bases (3 now in the game files), ...").
    /// CLAUDE-CHOICE(learned-class-check): a learned base whose class differs from the game files' class logs LEARNED CLASS DIFFERS: base - learned X,
    /// game files Y | IMPLIES: a wrong mapping from the copy's class text shows up instead of silently standing.
    /// </summary>
    public string Supersede(Engine e)
    {
        if (ReadError is { } why) return UnreadLine(why);
        lock (_gate)
        {
            var f = _file;
            if (f.Bases.Count + f.Uniques.Count + f.Classes.Count + f.Currencies.Count + f.Modifiers.Count == 0) return CheckLine(f);
            var any = MarkAll(f, e);
            if (any)
            {
                using var mutex = CrossProcessLock();
                // Another copy's entries kept: the disk's file with this one's marks laid over it; a file that does not read is never written over (R1).
                var canWrite = PrepareWrite(out var disk);
                if (disk != null) f = Merge(disk, f);
                _unsaved = !(canWrite && Write(f));
                _file = f;
            }
            return CheckLine(f);
        }
    }

    /// <summary>
    /// What learned-from-copies.json would read after the learned check, without writing anything: the file as this process holds it, copied, each entry
    /// a higher layer now has marked in the copy (Supersede's marks), and the check line of the copy.
    /// CLAUDE-CHOICE(learned-check-dry): the command line's "learned --check" shows the marks it would make and writes nothing, as its other --check
    /// switches; the release-day re-read (game-data) writes them (Supersede), as the app's start does | IMPLIES: a check run against his data folder
    /// never changes his file; the marks land at the next re-read or app start.
    /// </summary>
    public (string Line, LearnedFile File) Preview(Engine e)
    {
        if (ReadError is { } why) return (UnreadLine(why), Snapshot);
        LearnedFile copy;
        lock (_gate) copy = Clean(JsonSerializer.Deserialize<LearnedFile>(JsonSerializer.Serialize(_file, Json), Json) ?? new LearnedFile());
        if (copy.Bases.Count + copy.Uniques.Count + copy.Classes.Count + copy.Currencies.Count + copy.Modifiers.Count > 0) MarkAll(copy, e);
        return (CheckLine(copy), copy);
    }

    /// <summary>Each entry of f a higher layer now has marked "supersededBy" (in f itself); true when any was marked.</summary>
    static bool MarkAll(LearnedFile f, Engine e)
    {
        var day = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var any = false;
        void Mark(LearnedEntry entry, string by)
        {
            entry.SupersededBy = $"{by} {day}";
            any = true;
        }
        foreach (var (name, b) in f.Bases)
        {
            if (b.SupersededBy != null) continue;
            var source = e.Names.SourceOf(name);
            if (source is "game files" or "RePoE")
            {
                if (source == "game files" && e.Names.ItemClass(name) is { } real && !real.Equals(b.ItemClass, StringComparison.OrdinalIgnoreCase))
                    Log.Warn($"LEARNED CLASS DIFFERS: {name} - learned {b.ItemClass}, game files {real}");
                Mark(b, source);
            }
            else if (e.TradeItems?.HasType(name) == true && !b.OnTradeSite)
            {
                b.OnTradeSite = true; // the site lists it now; its class still comes from the copy, so the entry stays in use
                any = true;
            }
        }
        foreach (var (name, u) in f.Uniques)
        {
            if (u.SupersededBy != null) continue;
            // R5: a unique the game's own data now has (data/game/uniques.json) is known, as one the trade site lists.
            if (e.GameUniqueKnown(name)) Mark(u, "game files");
            else if (e.TradeItems?.HasUnique(name) == true) Mark(u, "trade site");
        }
        foreach (var (name, k) in f.Classes)
            if (k.SupersededBy is null && (e.Names.GameClassId(name) != null || e.Names.RePoEClasses.Contains(name))) Mark(k, e.Names.GameClassId(name) != null ? "game files" : "RePoE");
        foreach (var (name, cur) in f.Currencies)
        {
            if (cur.SupersededBy != null) continue;
            if (e.Rates.ByName(name) != null) Mark(cur, "Currency Exchange");
            else if (e.Names.SourceOf(name) is "game files" or "RePoE" && e.Names.Id(name) is { Length: > 0 }) Mark(cur, e.Names.SourceOf(name)!);
        }
        foreach (var m in f.Modifiers)
        {
            if (m.SupersededBy != null || e.Stats is null) continue;
            var example = m.Examples.FirstOrDefault() ?? m.Pattern.Replace("#", "1");
            if (e.Stats.IdsFor(StatIndex.Pattern(example)) is { Count: > 0 } ids)
            {
                m.TradeId = ids.FirstOrDefault(i => i.StartsWith(m.Kind + ".", StringComparison.Ordinal)) ?? ids[0];
                Mark(m, "trade site");
            }
        }
        return any;
    }

    /// <summary>
    /// The learned check line, in the release-day design's shape (3.4): "learned from copies: 4 bases (3 now in the game files, 1 in RePoE), 2 uniques
    /// (2 on the trade site), 6 modifiers (5 on the trade site), 1 class, 1 currency - left: ..." - each kind's count, how many a higher layer now has
    /// by which layer, and what no layer has yet ("what the game-file reader still misses").
    /// CLAUDE-CHOICE(learned-check-by-source): each kind's superseded count is split by the layer that has it now (the source "supersededBy" names), in
    /// the lookup order; a kind with none superseded shows its count alone | IMPLIES: the line's wording changed from phase 2's single "(3 now in the
    /// game files or RePoE)" - the app's log lines after a trade-list refresh and at the game's files' load read the same new way.
    /// </summary>
    public static string CheckLine(LearnedFile f)
    {
        if (f.Bases.Count + f.Uniques.Count + f.Classes.Count + f.Currencies.Count + f.Modifiers.Count == 0) return "learned from copies: nothing";
        static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        static string Kind<T>(ICollection<T> xs, string one, string many) where T : LearnedEntry
        {
            var by = xs.Where(x => x.SupersededBy != null).GroupBy(x => SourceOf(x.SupersededBy!))
                .OrderBy(g => Array.IndexOf(SourceOrder, g.Key) is var i && i >= 0 ? i : SourceOrder.Length).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select((g, i) => $"{g.Count()} {(i == 0 ? "now " : "")}{Where(g.Key)}").ToList();
            return Count(xs.Count, one, many) + (by.Count > 0 ? $" ({string.Join(", ", by)})" : "");
        }
        var line = "learned from copies: " + string.Join(", ",
            Kind(f.Bases.Values, "base", "bases"), Kind(f.Uniques.Values, "unique", "uniques"), Kind(f.Modifiers, "modifier", "modifiers"),
            Kind(f.Classes.Values, "class", "classes"), Kind(f.Currencies.Values, "currency", "currencies"));
        var left = f.Bases.Where(kv => kv.Value.SupersededBy is null).Select(kv => kv.Key)
            .Concat(f.Uniques.Where(kv => kv.Value.SupersededBy is null).Select(kv => kv.Key))
            .Concat(f.Classes.Where(kv => kv.Value.SupersededBy is null).Select(kv => kv.Key))
            .Concat(f.Currencies.Where(kv => kv.Value.SupersededBy is null).Select(kv => kv.Key))
            .Concat(f.Modifiers.Where(x => x.SupersededBy is null).Select(x => x.Pattern)).ToList();
        return line + (left.Count > 0 ? " - left: " + string.Join("; ", left) : " - none left");
    }

    /// <summary>The layers that supersede an entry, in the lookup order (CLAUDE-CHOICE(lookup-order)), the exchange last.</summary>
    static readonly string[] SourceOrder = ["game files", "RePoE", "trade site", "Currency Exchange"];

    /// <summary>The layer a "supersededBy" names, without its date ("game files 2026-12-12" -> "game files").</summary>
    public static string SourceOf(string supersededBy)
    {
        var at = supersededBy.LastIndexOf(' ');
        return at > 0 && DateTime.TryParseExact(supersededBy[(at + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? supersededBy[..at] : supersededBy;
    }

    static string Where(string source) => source switch
    {
        "game files" => "in the game files",
        "RePoE" => "in RePoE",
        "trade site" => "on the trade site",
        "Currency Exchange" => "on the Currency Exchange",
        _ => "in " + source,
    };

    /// <summary>The disk's file with this process's entries laid over it: an entry in both keeps the one seen last, the larger "seen" and any
    /// "supersededBy"; one in either alone is kept (the file never shrinks).</summary>
    static LearnedFile Merge(LearnedFile disk, LearnedFile mine)
    {
        T Pick<T>(T a, T b) where T : LearnedEntry
        {
            var later = b.LastSeen >= a.LastSeen ? b : a;
            later.Seen = Math.Max(a.Seen, b.Seen);
            later.SupersededBy ??= (ReferenceEquals(later, a) ? b : a).SupersededBy;
            return later;
        }
        void Dict<T>(Dictionary<string, T> into, Dictionary<string, T> from) where T : LearnedEntry
        {
            foreach (var (k, v) in from) into[k] = into.TryGetValue(k, out var had) ? Pick(had, v) : v;
        }
        Dict(disk.Bases, mine.Bases);
        Dict(disk.Uniques, mine.Uniques);
        Dict(disk.Classes, mine.Classes);
        Dict(disk.Currencies, mine.Currencies);
        foreach (var m in mine.Modifiers)
        {
            var key = ModifierKey(m.Pattern, m.Kind, m.ItemClasses.FirstOrDefault() ?? "");
            var at = disk.Modifiers.FindIndex(x => ModifierKey(x.Pattern, x.Kind, x.ItemClasses.FirstOrDefault() ?? "") == key);
            if (at >= 0) disk.Modifiers[at] = Pick(disk.Modifiers[at], m);
            else disk.Modifiers.Add(m);
        }
        return disk;
    }

    /// <summary>One writer at a time across every copy of the app on this machine (the file is shared, CLAUDE-CHOICE(learned-file)).</summary>
    static IDisposable CrossProcessLock()
    {
        Mutex mutex;
        // R7 (the T1b review): a mutex another copy made as administrator cannot be opened by this one - the write then goes ahead without it (logged)
        // rather than the copy being dropped.
        try { mutex = new Mutex(false, @"Local\PoE2PriceTool.learned-from-copies"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            Log.Warn($"The learned file's lock across copies of the app could not be opened ({ex.Message}); written without it.");
            return new Releaser(null);
        }
        try { mutex.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { }
        return new Releaser(mutex);
    }

    sealed class Releaser(Mutex? m) : IDisposable
    {
        public void Dispose()
        {
            if (m is null) return;
            try { m.ReleaseMutex(); } catch (ApplicationException) { }
            m.Dispose();
        }
    }

    /// <summary>Written whole through a file of this process's own, then moved over it - never an empty or half file. False (logged) when it was not
    /// written: what this copy taught is then kept in memory and laid over the file at the next write.</summary>
    static bool Write(LearnedFile f)
    {
        var file = Paths.EnsureParent(FilePath);
        var tmp = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            f.Format = Format;
            File.WriteAllText(tmp, JsonSerializer.Serialize(f, Json));
            File.Move(tmp, file, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{file} not written ({ex.Message}); what this copy taught is kept in memory until the next write.");
            try { File.Delete(tmp); } catch (Exception) { }
            return false;
        }
    }
}

/// <summary>data/learned-from-copies.json, format 1 (the shape in the release-day design, 3.4).</summary>
public sealed class LearnedFile
{
    public int Format { get; set; } = LearnedItems.Format;
    public Dictionary<string, LearnedBase> Bases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, LearnedUnique> Uniques { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, LearnedClass> Classes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, LearnedCurrency> Currencies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<LearnedModifier> Modifiers { get; set; } = [];
}

public abstract class LearnedEntry
{
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public int Seen { get; set; }
    /// <summary>Null while in use; "game files 2026-12-12", "RePoE 2026-12-13", "trade site ..." once a higher layer has it.</summary>
    public string? SupersededBy { get; set; }
}

public sealed record LearnedRequires(int Level, int Str, int Dex, int Int);

public sealed class LearnedBase : LearnedEntry
{
    public string ItemClass { get; set; } = "";
    public string CopyClass { get; set; } = "";
    /// <summary>"game files" | "RePoE class" | "learned" | "the copy's own text".</summary>
    public string ClassFrom { get; set; } = "";
    public List<string> Rarities { get; set; } = [];
    public LearnedRequires Requires { get; set; } = new(0, 0, 0, 0);
    public List<string> Implicits { get; set; } = [];
    public List<string> GrantedSkills { get; set; } = [];
    public int MaxSocketsSeen { get; set; }
    public bool OnTradeSite { get; set; }
    /// <summary>The first copy, whole.</summary>
    public string CopiedText { get; set; } = "";
}

public sealed class LearnedLine
{
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public string Pattern { get; set; } = "";
    public List<double[]> Ranges { get; set; } = [];
    public string? TradeId { get; set; }
}

public sealed class LearnedUnique : LearnedEntry
{
    public string Base { get; set; } = "";
    public string ItemClass { get; set; } = "";
    public List<LearnedLine> Lines { get; set; } = [];
    public bool OnTradeSite { get; set; }
    public string CopiedText { get; set; } = "";
}

public sealed class LearnedClass : LearnedEntry
{
    public string ItemClass { get; set; } = "";
    public string? Category { get; set; }
    public List<string> Bases { get; set; } = [];
}

public sealed class LearnedCurrency : LearnedEntry
{
    public string CopyClass { get; set; } = "";
    public int? StackMax { get; set; }
    public List<string> Text { get; set; } = [];
    public bool OnExchange { get; set; }
    public bool OnTradeSite { get; set; }
    public string CopiedText { get; set; } = "";
}

public sealed class LearnedTier
{
    /// <summary>Each range seen, its numbers' min and max in order ([30, 35]; [1, 4, 58, 87] for a two-number line).</summary>
    public List<double[]> Ranges { get; set; } = [];
    /// <summary>The item levels the tier was seen on (a tier seen on item level 82 needs 82 or less).</summary>
    public List<int> ItemLevels { get; set; } = [];
}

public sealed class LearnedModifier : LearnedEntry
{
    public string Pattern { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Generation { get; set; } = "";
    public string ModName { get; set; } = "";
    public Dictionary<string, LearnedTier> Tiers { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    /// <summary>The other lines' patterns under the same advanced header (a hybrid's partners).</summary>
    public List<string> HybridWith { get; set; } = [];
    public List<string> ItemClasses { get; set; } = [];
    public List<string> Bases { get; set; } = [];
    public List<string> Examples { get; set; } = [];
    public string? TradeId { get; set; }
    public DateTime? CheckedOnTradeSite { get; set; }
}
