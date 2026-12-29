using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Filters;

/// <summary>A filter file to start from: his own files, and the game's copies of the ones he follows online.</summary>
public sealed record FilterSource(string Name, string Path, DateTime Changed, bool Online);

/// <summary>One item, rarity and place, and what it is set to (null: nothing, as the filter it started from has it).</summary>
public sealed record FilterChange(string Item, string? Rarity, FilterPlace Place, FilterWish? To)
{
    public (string, string?, FilterPlace) Key => (Item, Rarity, Place);
    /// <summary>To stands for the base's parts too: without this, a change to the whole base keeps the parts split out of it (FilterPart).</summary>
    public bool WithParts { get; init; }
}

/// <summary>A change asked for in words and not made yet: what was asked, every piece of it, and the filter as it would be, so the page shows both.</summary>
public sealed class FilterProposal(string words, IReadOnlyList<FilterChange> changes, FilterSim after)
{
    public string Words { get; } = words;
    public IReadOnlyList<FilterChange> Changes { get; } = changes;
    public FilterSim After { get; } = after;
    /// <summary>The place the page shows it in: maps, unless only the campaign changes.</summary>
    public FilterPlace Place { get; } = changes.All(c => c.Place == FilterPlace.Campaign) ? FilterPlace.Campaign : FilterPlace.Maps;
    public IReadOnlyList<string> Items { get; } = changes.Select(c => c.Item).Distinct().ToList();
}

/// <summary>One of his filters, as the list on the page shows it.</summary>
/// <param name="From">The filter it was made from, without ".filter".</param>
public sealed record FilterMine(string Key, string Name, string From, int Settings, DateTime? SavedAt, bool Open, bool InGame);

/// <summary>What a save did: the file's name, the sound files put beside it, and those the filter names that the folder still lacks.</summary>
public sealed record FilterSaved(string Name, IReadOnlyList<string> Sounds, IReadOnlyList<string> Missing);

/// <summary>Something the page or the agent asked for that cannot be done, in words for him.</summary>
public sealed class FilterException(string message) : Exception(message);

/// <summary>
/// The loot filter he is working on, shared by the page and the app's agent (Dillon 12-17 03:07 UTC: "I think the big thing too is being able to interact with
/// you about editing filters as the most part"). Holds the three he asked for at 03:03: what he sets (Plan), what that makes of the file (Made, and how each
/// item shows in it), and what is put in the game's folder (SaveAsync) - and whether it is built right (Check), worked out again after every change.
/// Used from the window's thread; building and checking run beside it and come back to it.
/// </summary>
public sealed class FilterEditor(string folder, Func<GameDataSet?> game)
{
    public const string SavedPrefix = "POE AIO - ";
    const string OnlineMark = "#Online Item Filter";
    static readonly string[] OnlineLines = [OnlineMark, "#name:", "#version:", "#realm:"];

    readonly FilterPlans _plans = FilterPlans.Load();
    BasesFile? _bases;
    (long Length, DateTime Changed) _stamp;
    int _version;
    CancellationTokenSource? _checking;
    string? _key;

    /// <summary>The game's own folder in his Documents, or the folder a check run gives it.</summary>
    public string Folder { get; } = folder;

    public FilterSource? Source { get; private set; }
    public FilterItems? Items { get; private set; }
    /// <summary>The filter he started from, with the names the game refuses put right.</summary>
    public FilterFile? Start { get; private set; }
    public IReadOnlyList<FilterFix> Fixes { get; private set; } = [];
    /// <summary>The finished filter: the one he started from with his settings in it.</summary>
    public FilterFile? Made { get; private set; }
    public FilterSim? Sim { get; private set; }
    /// <summary>The finished filter before his hidden brackets went in, which Placed plays.</summary>
    public FilterFile? Shown { get; private set; }
    /// <summary>The same filter with every bracket on: where each item lies, also the ones whose bracket he hid.</summary>
    public FilterSim? Placed { get; private set; }
    /// <summary>The finished filter's check; null while it runs.</summary>
    public FilterCheckResult? Check { get; private set; }
    public FilterProposal? Proposal { get; private set; }
    /// <summary>NeverSink's newest filter, as strict as his; null until it was read.</summary>
    public FilterFile? Upstream { get; private set; }
    /// <summary>Why no filter is open, in words; null when one is.</summary>
    public string? Problem { get; private set; }

    public FilterPlan Plan => _key is { } k && _plans.Filters.TryGetValue(k, out var p) ? p : new FilterPlan();
    public FilterStyle? StyleOf(FilterKind kind, string? rarity, FilterShelf shelf) => Plan.Styles.FirstOrDefault(s => s.Key == (kind, rarity, shelf));
    /// <summary>The look of a bracket, his changes in it.</summary>
    public FilterLook LookOf(FilterKind kind, string? rarity, FilterShelf shelf) =>
        Start is { } start ? FilterShelves.LookOf(start, kind, rarity, shelf, new FilterStyles(Plan.Styles)) : new FilterLook { Shown = false };
    /// <summary>The borders by item level on gear in maps.</summary>
    public LevelBorders Borders => _plans.Borders;
    /// <summary>The label size and the smallest gold piles, put into the file the game reads (FilterLabels).</summary>
    public FilterLabels Labels => _plans.Labels;

    /// <summary>The text the game gets: the made filter with the label size and gold piles, and without a sound file the folder does not have.</summary>
    public (string Text, IReadOnlyList<string> Left) ForGame(FilterFile made) => FilterSounds.ForGame(Labels.Into(made), Folder);

    /// <summary>Sets the label size and gold piles: one step, undone as one.</summary>
    public Task SetLabelsAsync(string words, FilterLabels to)
    {
        if (Start == null) throw new FilterException(Problem ?? "No loot filter is open.");
        if (to == Labels) return Task.CompletedTask;
        var plan = Plan;
        plan.Steps.Add(new FilterStep(words, DateTime.Now, []) { Labels = Labels });
        if (plan.Steps.Count > 50) plan.Steps.RemoveRange(0, plan.Steps.Count - 50);
        _plans.Labels = to;
        _plans.Save();
        Proposal = null;
        Log.Info($"Loot filter: {words} (label size {to.Size}%, gold piles from {to.GoldMaps?.ToString() ?? "the filter's own"} in maps, {to.GoldCampaign?.ToString() ?? "the filter's own"} in the campaign)");
        return Rebuild();
    }
    /// <summary>The louder brackets he added on the page of this kind of loot (round 139), loudest first.</summary>
    public IReadOnlyList<FilterShelf> LouderOf(FilterKind kind) => Plan.Louder.Where(t => t.Kind == kind && FilterShelves.IsLouder(t.Shelf)).Select(t => t.Shelf).Distinct().Order().ToList();

    /// <summary>Adds or takes away louder brackets: one step, undone as one. An item lying in one stays there; the page asks for it to be moved out first.</summary>
    public Task SetLouderAsync(string words, IReadOnlyList<FilterTier> to)
    {
        if (Start == null) throw new FilterException(Problem ?? "No loot filter is open.");
        var plan = Plan;
        if (plan.Louder.ToHashSet().SetEquals(to)) return Task.CompletedTask;
        plan.Steps.Add(new FilterStep(words, DateTime.Now, []) { Louder = [.. plan.Louder] });
        if (plan.Steps.Count > 50) plan.Steps.RemoveRange(0, plan.Steps.Count - 50);
        plan.Louder = [.. to.Distinct()];
        _plans.Save();
        Proposal = null;
        Log.Info($"Loot filter: {words} ({plan.Louder.Count} louder bracket{(plan.Louder.Count == 1 ? "" : "s")} in all)");
        return Rebuild();
    }

    /// <summary>What he set for the whole base; null when nothing is, or only parts of it (PartsOf).</summary>
    public FilterWish? WishOf(string item, string? rarity, FilterPlace place) => RawOf(item, rarity, place) is { OnlyParts: false } w ? w : null;
    /// <summary>The parts split out of a base, in order (FilterPart); none when it has none.</summary>
    public IReadOnlyList<FilterPart> PartsOf(string item, string? rarity, FilterPlace place) => RawOf(item, rarity, place)?.Parts ?? [];
    /// <summary>The setting as it is kept: the whole base and its parts.</summary>
    public FilterWish? RawOf(string item, string? rarity, FilterPlace place) => Plan.Wishes.FirstOrDefault(w => w.Key == (item, rarity, place));

    /// <summary>
    /// The setting a change leaves. A change to the whole base keeps the parts split out of it, unless it names parts of its own or stands for them
    /// (WithParts); taking the whole base back leaves its parts, which go with their own x.
    /// CLAUDE-CHOICE(parts-outlive-the-whole): a drag, a bar click or "put back" on the whole base leaves its parts as they are | IMPLIES: a part goes only by its x
    /// in the pop-up, by undo, or when "Save without it" takes a setting that did not come out right.
    /// </summary>
    /// CLAUDE-CHOICE(floor-outlives-the-whole): the base's minimum item level is kept the same way, and changed only from its own column | IMPLIES: putting a
    /// rarity back as the filter has it leaves its minimum; emptying the column's box takes it away.
    FilterWish? Merged(FilterChange c)
    {
        var was = RawOf(c.Item, c.Rarity, c.Place);
        var to = c.To;
        if (!c.WithParts)
        {
            if (to != null)
            {
                if (to.Parts == null && was?.Parts is { Count: > 0 } kept) to = to with { Parts = kept, OnlyParts = false };
                if (to.MinLevel == null && was?.MinLevel is { } floor) to = to with { MinLevel = floor };
            }
            else if (was is { Parts.Count: > 0 } or { MinLevel: not null }) to = new FilterWish(c.Item, c.Rarity, c.Place, FilterShelf.AsIs) { OnlyParts = true, Parts = was.Parts is { Count: > 0 } ? was.Parts : null, MinLevel = was.MinLevel };
        }
        if (to is { Parts.Count: 0 }) to = to with { Parts = null };
        return to is { Empty: true } ? null : to;
    }
    /// <summary>The bracket is hidden whole, in this place.</summary>
    public bool IsOff(FilterKind kind, string? cls, string? rarity, FilterShelf shelf, FilterPlace place) => Plan.Off.Contains(new BracketOff(kind, cls, rarity, shelf, place));
    /// <summary>What he set differs from what the last saved file holds.</summary>
    public bool Unsaved { get; private set; }

    /// <summary>Anything above changed; raised on the window's thread.</summary>
    public event Action? Changed;

    /// <summary>The newest build and check, to wait for.</summary>
    public Task Settled { get; private set; } = Task.CompletedTask;

    // ---- the files ----

    /// <summary>The filters to start from: every .filter file in the game's folder that the app did not write, newest first, then the online ones' copies.</summary>
    public IReadOnlyList<FilterSource> Sources()
    {
        var list = new List<FilterSource>();
        if (!Directory.Exists(Folder)) return list;
        foreach (var f in Directory.EnumerateFiles(Folder, "*.filter"))
            if (!IsOurs(f)) list.Add(new FilterSource(Path.GetFileName(f), f, File.GetLastWriteTime(f), false));
        var online = Path.Combine(Folder, "OnlineFilters");
        if (Directory.Exists(online))
            foreach (var f in Directory.EnumerateFiles(online))
            {
                var head = Head(f, 4);
                if (head.Length < 2 || !head[0].StartsWith(OnlineMark, StringComparison.Ordinal)) continue;
                if (head.FirstOrDefault(l => l.StartsWith("#name:", StringComparison.Ordinal))?[6..].Trim() is { Length: > 0 } name)
                    list.Add(new FilterSource(name + " (online)", f, File.GetLastWriteTime(f), true));
            }
        return list.OrderBy(s => s.Online).ThenByDescending(s => s.Changed).ToList();
    }

    /// <summary>The filter the game is set to now, as its settings file has it ("Filterblade-EA.filter", or an online one's id); null when it has none.</summary>
    public string? GameUses()
    {
        try
        {
            var ini = Path.Combine(Folder, "poe2_production_Config.ini");
            if (!File.Exists(ini)) return null;
            foreach (var line in Lines(ini)) if (line.StartsWith("item_filter=", StringComparison.Ordinal)) return line[12..].Trim() is { Length: > 0 } v ? v : null;
        }
        catch (IOException) { }
        return null;
    }

    /// <summary>The same by the name he knows it by: an online one's, not its id.</summary>
    public string? GameUsesName() => GameUses() is { } uses ? Sources().FirstOrDefault(s => Path.GetFileName(s.Path).Equals(uses, StringComparison.OrdinalIgnoreCase)) is { } s ? Stem(s.Name) : Stem(uses) : null;

    // ---- his filters ----

    /// <summary>A filter file's name as he reads it: "Final Campaign 1.0.filter" and "Some build (online)" without their ends.</summary>
    public static string Stem(string file) => file.EndsWith(".filter", StringComparison.OrdinalIgnoreCase) ? file[..^7] : file.EndsWith(" (online)", StringComparison.Ordinal) ? file[..^9] : file;

    /// <summary>The name of the filter he works on: the one he gave it, or "POE AIO - (the filter it was made from)".</summary>
    public string Name => _key is { } k ? NameOf(k, Plan) : "";
    /// <summary>The file a save writes.</summary>
    public string SaveName => Name + ".filter";

    string NameOf(string key, FilterPlan p) => p.Name ?? (p.SavedAs is { } saved ? Stem(saved) : FreeName(key, p));

    string FreeName(string key, FilterPlan p)
    {
        var stem = SavedPrefix + Stem(p.From ?? key);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? stem : $"{stem} ({n})";
            var path = Path.Combine(Folder, name + ".filter");
            if (!Claimed(name, key) && (!File.Exists(path) || IsOurs(path))) return name;
        }
    }

    /// <summary>Another filter of his has this name.</summary>
    bool Claimed(string name, string? key) => _plans.Filters.Any(o => o.Key != key && name.Equals(o.Value.Name ?? (o.Value.SavedAs is { } s ? Stem(s) : null), StringComparison.OrdinalIgnoreCase));

    /// <summary>His filters, the open one first, then the last worked on: those with a name, a save or a change of his.</summary>
    public IReadOnlyList<FilterMine> Mine()
    {
        var uses = GameUses();
        return _plans.Filters.Where(p => p.Key == _key || p.Value.Name != null || p.Value.SavedAs != null || p.Value.Count > 0)
            .OrderByDescending(p => p.Key == _key).ThenByDescending(p => p.Value.Steps.Count > 0 ? p.Value.Steps[^1].At : p.Value.SavedAt ?? DateTime.MinValue)
            .Select(p => new FilterMine(p.Key, NameOf(p.Key, p.Value), Stem(p.Value.From ?? p.Key), p.Value.Count, p.Value.SavedAt, p.Key == _key, p.Value.SavedAs is { } s && s.Equals(uses, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>A name he may give: one a file can have, that nothing in the game's folder and no other filter of his has.</summary>
    string Checked(string name, string? key)
    {
        name = Stem(name.Trim()).TrimEnd();
        if (name.Length == 0) throw new FilterException("It needs a name.");
        if (name.Length > 80) throw new FilterException("That name is too long for the game's list. 80 letters at most.");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) is >= 0 and var at) throw new FilterException($"A file's name cannot have {name[at]} in it.");
        if (name.EndsWith('.')) throw new FilterException("A file's name cannot end with a dot.");
        if (Claimed(name, key)) throw new FilterException($"Another filter of yours is named \"{name}\".");
        var own = key != null && _plans.Filters.GetValueOrDefault(key)?.SavedAs is { } saved && Stem(saved).Equals(name, StringComparison.OrdinalIgnoreCase);
        if (!own && File.Exists(Path.Combine(Folder, name + ".filter"))) throw new FilterException($"The game's folder has a filter named \"{name}\" already.");
        return name;
    }

    /// <summary>
    /// A new filter of his, opened at once: from a filter file, nothing set, or with no file named a copy of the open one with all he set in it. Nothing is
    /// written to the game's folder before he saves it.
    /// </summary>
    public async Task NewAsync(string name, string? source = null)
    {
        name = Checked(name, null);
        var sources = Sources();
        var open = Plan;
        var from = source == null ? _key is { } k ? open.From ?? k : throw new FilterException(Problem ?? "No loot filter is open.")
            : sources.FirstOrDefault(s => s.Name.Equals(source, StringComparison.OrdinalIgnoreCase) || Stem(s.Name).Equals(source, StringComparison.OrdinalIgnoreCase))?.Name ?? throw new FilterException($"There is no filter named \"{source}\" in the game's folder.");
        var key = name;
        for (var n = 2; _plans.Filters.ContainsKey(key) || sources.Any(s => s.Name.Equals(key, StringComparison.OrdinalIgnoreCase)); n++) key = $"{name} ({n})";
        _plans.Filters[key] = source != null ? new FilterPlan { Name = name, From = from } : new FilterPlan { Name = name, From = from, Wishes = [.. open.Wishes], Styles = [.. open.Styles], Off = [.. open.Off], Louder = [.. open.Louder] };
        _plans.Save();
        Log.Info($"Loot filter: a new filter \"{name}\" made from \"{from}\"{(source == null ? $", with the {open.Count} settings of the open one" : "")}");
        await OpenAsync(key);
    }

    /// <summary>
    /// Gives the open filter another name; a file the app saved for it goes along, after a copy of it is kept. The answer: what he has to know, or "".
    /// CLAUDE-CHOICE(filter-rename-in-use): while the game is set to that file it stays where it is under its old name, and the next save writes the new one |
    /// IMPLIES: a new name never leaves the game without a filter; he picks the new one in the game after the save.
    /// </summary>
    public async Task<string> RenameAsync(string name)
    {
        if (_key is not { } key) throw new FilterException(Problem ?? "No loot filter is open.");
        var was = Name;
        name = Checked(name, key);
        if (name == was) return "";
        var plan = Plan;
        var stays = false;
        if (plan.SavedAs is { } saved && Path.Combine(Folder, saved) is var old && File.Exists(old) && IsOurs(old))
        {
            if (saved.Equals(GameUses(), StringComparison.OrdinalIgnoreCase)) stays = true;
            else
            {
                File.Copy(old, Paths.EnsureParent(Paths.Data("filters", "before", saved)), overwrite: true);
                File.Move(old, Path.Combine(Folder, name + ".filter"));
                plan.SavedAs = name + ".filter";
            }
        }
        plan.Name = name;
        _plans.Save();
        Log.Info($"Loot filter: \"{was}\" is now named \"{name}\"{(stays ? "; the game uses the old file, which stays" : "")}");
        await Rebuild();
        return stays ? $"The game still uses \"{was}\", so that file stays. Save, then pick \"{name}\" in the game." : "";
    }

    static bool IsOurs(string file) => Head(file, 1).FirstOrDefault()?.StartsWith(FilterBuilder.Mark, StringComparison.Ordinal) == true;
    static string[] Head(string file, int lines) { try { return Lines(file).Take(lines).ToArray(); } catch (IOException) { return []; } }

    /// <summary>A file's lines, read while the game or FilterBlade may have it open.</summary>
    static IEnumerable<string> Lines(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(s);
        while (r.ReadLine() is { } line) yield return line;
    }

    static string ReadText(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>
    /// The filter the page opens when none is named: the one last worked on. CLAUDE-CHOICE(filter-first-source): the first time, the one the game uses; a file the
    /// app wrote counts as that filter of his; else the newest file | IMPLIES: the page opens on what he plays with.
    /// </summary>
    string? First(IReadOnlyList<FilterSource> sources)
    {
        if (_plans.Current is { } kept && SourceOf(kept, sources) != null) return kept;
        if (GameUses() is { } uses)
        {
            if (sources.FirstOrDefault(s => Path.GetFileName(s.Path).Equals(uses, StringComparison.OrdinalIgnoreCase)) is { } now) return now.Name;
            if (_plans.Filters.FirstOrDefault(p => uses.Equals(p.Value.SavedAs, StringComparison.OrdinalIgnoreCase)).Key is { } his && SourceOf(his, sources) != null) return his;
        }
        return sources.FirstOrDefault()?.Name;
    }

    /// <summary>The file a filter of his is made from; null when it is not in the folder any more.</summary>
    FilterSource? SourceOf(string key, IReadOnlyList<FilterSource> sources)
    {
        var from = _plans.Filters.GetValueOrDefault(key)?.From ?? key;
        return sources.FirstOrDefault(s => s.Name.Equals(from, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The key a name means: a filter of his by key or name, or a file in the game's folder (which then becomes one of his).</summary>
    string? KeyOf(string name, IReadOnlyList<FilterSource> sources)
    {
        if (_plans.Filters.ContainsKey(name)) return _plans.Filters.Keys.First(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
        var stem = Stem(name);
        return _plans.Filters.FirstOrDefault(p => stem.Equals(p.Value.Name ?? (p.Value.SavedAs is { } s ? Stem(s) : null), StringComparison.OrdinalIgnoreCase)).Key
            ?? sources.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || Stem(s.Name).Equals(stem, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    /// <summary>
    /// Opens a filter of his (the one last worked on when none is named) or a file to start one from, or looks whether the open one's file changed on disk since:
    /// a newer file keeps his settings on top of it. Nothing is written to the game's folder.
    /// </summary>
    public async Task OpenAsync(string? name = null)
    {
        var sources = Sources();
        var key = name != null ? KeyOf(name, sources) ?? throw new FilterException($"There is no filter named \"{name}\".") : _key is { } open && SourceOf(open, sources) != null ? open : First(sources);
        var source = key == null ? null : SourceOf(key, sources);
        if (name != null && source == null) throw new FilterException($"\"{_plans.Filters.GetValueOrDefault(key!)?.From ?? key}\", which this filter is made from, is not in the game's folder any more.");
        var set = await Task.Run(game);
        if (source == null || set?.Bases == null)
        {
            Problem = source == null ? $"No loot filter was found in {Folder}. Put one there (FilterBlade's Save to PC does), then open this page again."
                : "The game's items are not read yet. Open this page again in a moment.";
            (_key, Source, Start, Made, Shown, Sim, Placed, Check, Proposal) = (null, null, null, null, null, null, null, null, null);
            Changed?.Invoke();
            return;
        }
        var info = new FileInfo(source.Path);
        var stamp = (info.Length, info.LastWriteTimeUtc);
        if (Source?.Name == source.Name && _stamp == stamp && ReferenceEquals(_bases, set.Bases) && Start != null)
        {
            if (_key != key)
            {
                // Another filter of his made from the same file: only what he set differs.
                Proposal = null;
                Use(key!);
                Respell();
                await Rebuild();
            }
            else if (Sim == null) await Settled;
            return;
        }
        var (items, start, fixes) = await Task.Run(() =>
        {
            var renames = FilterNames.Update(set.Bases);
            var trade = TradeItemList.Cached();
            var known = new FilterItems(set.Bases, set.Uniques, renames, trade is { Types.Count: > 0 } ? trade.HasType : null, trade is { Types.Count: > 0 } ? trade.UniqueBasesOf : null);
            var text = ReadText(source.Path);
            // The game's copy of an online filter starts with lines of its own.
            while (source.Online && OnlineLines.Any(l => text.StartsWith(l, StringComparison.Ordinal)) && text.IndexOf('\n') is > 0 and var end) text = text[(end + 1)..];
            var (file, put) = FilterNames.Repair(FilterFile.Parse(source.Name, text), known.Names, renames);
            return (known, file, put);
        });
        if (Source?.Name != source.Name) (Proposal, Upstream) = (null, null);
        (Source, Items, Start, Fixes, _bases, _stamp, Problem) = (source, items, start, fixes, set.Bases, stamp, null);
        Use(key!);
        Respell();
        Log.Info($"Loot filter: \"{Name}\" opened, made from \"{source.Name}\" ({start.Rules.Count} rules, {start.Header("TYPE") ?? "no type"}, version {start.Header("VERSION") ?? "none"}), {Plan.Count} settings of his"
            + (fixes.Count > 0 ? "; names put right: " + string.Join(", ", fixes.Select(f => f.Now == null ? $"{f.Was} taken out" : $"{f.Was} to {f.Now}")) : ""));
        var built = Rebuild();
        await built;
    }

    /// <summary>Makes a filter of his the one worked on, and remembers it.</summary>
    void Use(string key)
    {
        _key = key;
        if (_plans.Current == key && _plans.Filters.ContainsKey(key)) return;
        _plans.Current = key;
        _plans.Filters.TryAdd(key, new FilterPlan());
        _plans.Save();
    }

    /// <summary>His settings for a base the app once listed by FilterBlade's spelling move to the game's (FilterPlan.Respell), and are kept.</summary>
    void Respell()
    {
        if (Items is not { Spelled.Count: > 0 } items) return;
        var moved = Plan.Respell(items.Spelled);
        if (moved == 0) return;
        _plans.Save();
        Log.Info($"Loot filter: {moved} settings of his moved to the game's spelling of their base ({string.Join(", ", items.Spelled.Select(s => $"{s.Key} to {s.Value}"))})");
    }

    // ---- what he sets ----

    /// <summary>Makes a change: one step, undone as one. The task ends when the filter is made again (its check runs on: Settled).</summary>
    /// <param name="looks">Bracket looks to set whole; one without lines goes back to the filter's own.</param>
    /// <param name="off">The brackets that are hidden from now on, all of them; null: as they are.</param>
    public Task ApplyAsync(string words, IReadOnlyList<FilterChange> changes, IReadOnlyList<FilterStyle>? looks = null, LevelBorders? borders = null, IReadOnlyList<BracketOff>? off = null)
    {
        looks ??= [];
        if (Start == null) throw new FilterException(Problem ?? "No loot filter is open.");
        if (borders == Borders) borders = null;
        var plan = Plan;
        if (off != null && plan.Off.ToHashSet().SetEquals(off)) off = null;
        var count = changes.Count + looks.Count + (borders == null ? 0 : 1) + (off == null ? 0 : off.Except(plan.Off).Count() + plan.Off.Except(off).Count());
        if (count == 0) return Task.CompletedTask;
        var merged = changes.Select(c => (c.Key, To: Merged(c))).ToList();
        plan.Steps.Add(new FilterStep(words, DateTime.Now, changes.Select(c => new FilterStepEntry(c.Item, c.Rarity, c.Place, RawOf(c.Item, c.Rarity, c.Place))).ToList())
        {
            Styles = looks.Count == 0 ? null : looks.Select(s => new FilterStyleEntry(s.Kind, s.Rarity, s.Shelf, StyleOf(s.Kind, s.Rarity, s.Shelf))).ToList(),
            Borders = borders == null ? null : Borders,
            Off = off == null ? null : [.. plan.Off],
        });
        // CLAUDE-CHOICE(filter-undo-depth): the last 50 changes can be undone | IMPLIES: older ones stay as they are; each item can still be put back by itself.
        if (plan.Steps.Count > 50) plan.Steps.RemoveRange(0, plan.Steps.Count - 50);
        foreach (var (key, to) in merged)
        {
            plan.Wishes.RemoveAll(w => w.Key == key);
            if (to != null) plan.Wishes.Add(to);
        }
        foreach (var s in looks)
        {
            plan.Styles.RemoveAll(x => x.Key == s.Key);
            if (s.Set.Count > 0) plan.Styles.Add(s);
        }
        if (borders != null) _plans.Borders = borders;
        if (off != null) plan.Off = [.. off.Distinct()];
        _plans.Save();
        Proposal = null;
        Log.Info($"Loot filter: {words} ({count} setting{(count == 1 ? "" : "s")}, {plan.Count} in all)");
        return Rebuild();
    }

    /// <summary>Takes the last change back; its words, or null when there is none.</summary>
    public async Task<string?> UndoAsync()
    {
        var plan = Plan;
        if (plan.Steps.Count == 0) return null;
        var step = plan.Steps[^1];
        plan.Steps.RemoveAt(plan.Steps.Count - 1);
        foreach (var e in step.Before)
        {
            plan.Wishes.RemoveAll(w => w.Key == (e.Item, e.Rarity, e.Place));
            if (e.Was != null) plan.Wishes.Add(e.Was);
        }
        foreach (var e in step.Styles ?? [])
        {
            plan.Styles.RemoveAll(s => s.Key == (e.Kind, e.Rarity, e.Shelf));
            if (e.Was != null) plan.Styles.Add(e.Was);
        }
        if (step.Borders != null) _plans.Borders = step.Borders;
        if (step.Labels != null) _plans.Labels = step.Labels;
        if (step.Off != null) plan.Off = [.. step.Off];
        if (step.Louder != null) plan.Louder = [.. step.Louder];
        _plans.Save();
        Proposal = null;
        Log.Info($"Loot filter: undone - {step.Words}");
        await Rebuild();
        return step.Words;
    }

    /// <summary>Shows a change on the page before it is made: nothing is set until ApplyProposalAsync.</summary>
    public async Task<FilterProposal> ProposeAsync(string words, IReadOnlyList<FilterChange> changes)
    {
        if (Start is not { } start || Items is not { } items) throw new FilterException(Problem ?? "No loot filter is open.");
        if (changes.Count == 0) throw new FilterException("Nothing to change.");
        var keys = changes.Select(c => c.Key).ToHashSet();
        var wishes = Plan.Wishes.Where(w => !keys.Contains(w.Key)).Concat(changes.Select(Merged).OfType<FilterWish>()).ToList();
        var name = SaveName;
        var (styles, borders) = (new FilterStyles(Plan.Styles), Borders);
        var after = await Task.Run(() => new FilterSim(FilterBuilder.Build(start, items, wishes, name, styles, borders)));
        Proposal = new FilterProposal(words, changes, after);
        Changed?.Invoke();
        return Proposal;
    }

    public Task ApplyProposalAsync() => Proposal is { } p ? ApplyAsync(p.Words, p.Changes) : throw new FilterException("Nothing is waiting to be applied.");

    public void DropProposal()
    {
        if (Proposal == null) return;
        Proposal = null;
        Changed?.Invoke();
    }

    /// <summary>The finished file made again from the settings, then dropped through item by item. The page shows the new file as soon as it is made (the task's
    /// end); the check's answer follows (Settled's end).</summary>
    Task Rebuild()
    {
        if (Start is not { } start || Items is not { } items) return Task.CompletedTask;
        var version = ++_version;
        // A change made while the last one is still checked: that check is stopped, so a run of clicks never holds the processor while he plays.
        _checking?.Cancel();
        var ct = (_checking = new CancellationTokenSource()).Token;
        var wishes = Plan.Wishes.ToList();
        var (styles, borders, off) = (new FilterStyles(Plan.Styles), Borders, Plan.Off.ToList());
        var name = SaveName;
        Check = null;
        var built = new TaskCompletionSource();
        Settled = Run();
        return built.Task;

        async Task Run()
        {
            try
            {
                var path = Path.Combine(Folder, name);
                var (shown, made, saved) = await Task.Run(() =>
                {
                    var all = FilterBuilder.Build(start, items, wishes, name, styles, borders, off.Count);
                    return (all, BracketOff.Into(all, items, off), File.Exists(path) ? ReadText(path) : null);
                });
                if (version != _version) return;
                (Made, Sim, Unsaved) = (made, new FilterSim(made), saved == null ? wishes.Count + styles.Count + off.Count > 0 || Fixes.Count > 0 || borders.On || Labels.Changes : saved != made.Text && saved != ForGame(made).Text);
                (Shown, Placed) = (shown, off.Count == 0 ? Sim : new FilterSim(shown));
                Changed?.Invoke();
                built.TrySetResult();
                await Task.Delay(400, ct);
                var check = await Task.Run(() => FilterChecker.Run(start, shown, made, items, wishes, styles, borders, off, ct), ct);
                if (version != _version) return;
                Check = check;
                if (check.Right) Log.Detail($"Loot filter: built right, {check.Drops} drops of {check.Items} items, {check.Settings} settings");
                else
                    Log.Warn($"Loot filter: NOT BUILT RIGHT - {check.MissCount} of {check.Drops} drops, {check.Faults.Count} lines the game would refuse: "
                        + string.Join(" | ", check.Misses.Take(5).Select(m => m.ToString()).Concat(check.Faults.Take(5))));
                Changed?.Invoke();
            }
            catch (OperationCanceledException) { }
            finally { built.TrySetResult(); }
        }
    }

    /// <summary>Waits until no build or check is running.</summary>
    public async Task WaitAsync()
    {
        for (Task? now = null; !ReferenceEquals(now, Settled);)
        {
            now = Settled;
            await now;
        }
    }

    // ---- into the game ----

    /// <summary>
    /// Writes the finished filter as a file of its own beside his, under its own name, and puts the sound files it names beside it. The filter he started from is
    /// never touched, and a file the app did not write is never written over.
    /// CLAUDE-CHOICE(filter-save-only-right): a filter the check found wrong is not saved | IMPLIES: the game never gets a file it would refuse, or one that does
    /// not show what the page says.
    /// </summary>
    public async Task<FilterSaved> SaveAsync()
    {
        // One save at a time, the page's and the agent's alike (12-19 10:52:44: Save pressed three times while the filter was still being made; the three ran together
        // over the one saving.tmp, and the last two were told "Not saved" though the first had saved it).
        await _saving.WaitAsync();
        try { return await SaveNowAsync(); }
        finally { _saving.Release(); }
    }

    readonly SemaphoreSlim _saving = new(1, 1);

    async Task<FilterSaved> SaveNowAsync()
    {
        await WaitAsync();
        if (Made is not { } made || Check is not { } check) throw new FilterException(Problem ?? "No loot filter is open.");
        if (!check.Right)
            throw new FilterException($"Not saved: {check.Words}." + (check.Failed.Count > 0 ? $" \"{check.Without}\" on the left keeps everything else." : ""));
        var name = SaveName;
        var path = Path.Combine(Folder, name);
        if (File.Exists(path))
        {
            if (!IsOurs(path)) throw new FilterException($"Not saved: \"{name}\" is there already and the app did not write it.");
            File.Copy(path, Paths.EnsureParent(Paths.Data("filters", "before", name)), overwrite: true);
        }
        // Its sounds first, so the game finds them when it reads the filter. A sound that cannot be put there is no reason not to save.
        (IReadOnlyList<string> Put, IReadOnlyList<string> Missing) sounds = ([], []);
        try { sounds = FilterSounds.Bring(made, Folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Loot filter", "a sound was not put in the filter folder", ex); sounds = ([], FilterSounds.In(made).Where(f => !File.Exists(Path.Combine(Folder, f))).ToList()); }
        // The game refuses a whole filter that names a sound file it cannot find (12-18): such a line goes in as a comment, and he is told.
        // The label size and the smallest gold piles go in here too (FilterLabels, CLAUDE-CHOICE(labels-at-save)).
        var (text, left) = ForGame(made);
        sounds = (sounds.Put, left);
        // The game refuses a whole filter that names a base it does not have (12-18, "Legacy of Edyrns Tusks"): never written.
        if (Items is { } known && FilterNames.Unknown(FilterFile.Parse(name, text), known.Names) is { Count: > 0 } unknown)
            throw new FilterException($"Not saved: the game would refuse it, as it names bases the game does not have: {string.Join(", ", unknown.Take(8))}.");
        // Written in full beside the app first, so the game never reads a half-written one.
        var whole = Paths.EnsureParent(Paths.Data("filters", "saving.tmp"));
        await File.WriteAllTextAsync(whole, text);
        File.Copy(whole, path, overwrite: true);
        File.Delete(whole);
        var plan = Plan;
        (plan.SavedAs, plan.SavedAt) = (name, DateTime.Now);
        _plans.Save();
        Unsaved = false;
        Log.Info($"Loot filter: saved as \"{name}\" ({made.Rules.Count} rules, {plan.Count} settings of his); the game uses {GameUses() ?? "none"}"
            + (sounds.Put.Count > 0 ? $"; sounds put beside it: {string.Join(", ", sounds.Put)}" : "") + (sounds.Missing.Count > 0 ? $"; sounds it names that are not there: {string.Join(", ", sounds.Missing)}" : ""));
        Changed?.Invoke();
        return new FilterSaved(name, sounds.Put, sounds.Missing);
    }

    /// <summary>
    /// Takes the changes that do not come out right back, as one step he can undo, and saves the rest: a fault in one of them (two tablets, 12-17 21:01 UTC) never
    /// again keeps everything else he set out of the game.
    /// </summary>
    public async Task<(FilterSaved Saved, IReadOnlyList<string> Without)> SaveWithoutFailedAsync()
    {
        await WaitAsync();
        if (Check?.Failed is not { Count: > 0 } failed) return (await SaveAsync(), []);
        var items = failed.Select(w => w.Item).Distinct().ToList();
        await ApplyAsync($"Put back, as {(items.Count == 1 ? "it" : "they")} did not come out right: {string.Join(", ", items)}", failed.Select(w => new FilterChange(w.Item, w.Rarity, w.Place, null) { WithParts = true }).ToList());
        return (await SaveAsync(), items);
    }

    /// <summary>The game is set to the file a save writes: it only needs to load it again.</summary>
    public bool GameUsesOurs => Plan.SavedAs is { } n && n.Equals(GameUses(), StringComparison.OrdinalIgnoreCase);

    // ---- NeverSink's newest ----

    /// <summary>Reads NeverSink's newest filter as strict as his, so the items his does not know yet can be placed; nothing for a filter that is not NeverSink's.</summary>
    public async Task LookUpstreamAsync(bool mayFetch = true)
    {
        if (Start == null) return;
        // Round 126 (T174): NeverSink's newest item list first, so what he added is on the page before his filter places it; a list that changed makes the
        // items again (OpenAsync reads the kept list).
        if (mayFetch && await FilterUpstream.LatestListAsync())
        {
            _stamp = default;
            await OpenAsync();
        }
        if (Start is not { } start || FilterUpstream.TypeOf(start) is not { } type) return;
        var latest = mayFetch ? await FilterUpstream.LatestAsync(type) : await Task.Run(() => FilterUpstream.Kept(type));
        if (latest == null || !ReferenceEquals(start, Start)) return;
        Upstream = latest;
        Changed?.Invoke();
    }

    /// <summary>
    /// Round 126, Dillon 12-28 17:15 UTC (T174): "I'd love to build a method for us to check against like the never sync GitHub to see when he adds new items and
    /// then just place them into those tiers." Places the items no rule of his filter names yet where NeverSink's newest filter has them, each item once (the
    /// plan's PlacedNew): one he moves or puts back afterwards is never placed again by itself. One step, so Undo takes it back. The names placed.
    /// CLAUDE-CHOICE(upstream-places-itself): this CHANGES the Place new button's press into something the page does by itself when it first opens | IMPLIES:
    /// the button stays for an item he put back; Save to the game is still his press.
    /// </summary>
    public async Task<IReadOnlyList<string>> PlaceNewAsync()
    {
        await Settled;
        if (Start == null) return [];
        var plan = Plan;
        var done = plan.PlacedNew.ToHashSet(StringComparer.Ordinal);
        var changes = FromUpstream().Where(c => !done.Contains(c.Item)).ToList();
        if (changes.Count == 0) return [];
        var names = changes.Select(c => c.Item).Distinct().ToList();
        plan.PlacedNew.AddRange(names);
        await ApplyAsync($"{names.Count} new item{(names.Count == 1 ? "" : "s")} placed as NeverSink's newest filter has {(names.Count == 1 ? "it" : "them")}: {Listed(names)}", changes);
        return names;
    }

    /// <summary>Names joined with a comma, the first ten and how many more.</summary>
    public static string Listed(IReadOnlyList<string> names) => names.Count <= 10 ? string.Join(", ", names) : string.Join(", ", names.Take(10)) + $" and {names.Count - 10} more";

    /// <summary>Where NeverSink's newest puts the items no rule of his filter names yet.</summary>
    public IReadOnlyList<FilterChange> FromUpstream() => Upstream is { } u && Placed is { } sim && Items is { } items
        ? FilterUpstream.Placements(sim, u, items, Plan.Wishes).Select(w => new FilterChange(w.Item, w.Rarity, w.Place, w)).ToList() : [];
}
