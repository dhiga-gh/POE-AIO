namespace PoE2PriceTool.Filters;

/// <summary>
/// NeverSink's newest filter from his public GitHub (MIT): the upkeep Dillon asked for (12-17 03:03 UTC: "use their GitHub as sort of like the back end, not the
/// back end, but like the maintenance for it"). One file, the one as strict as his, at most once a day, kept in data/filters.
/// </summary>
public static class FilterUpstream
{
    public static readonly string[] Types = ["0-SOFT", "1-REGULAR", "2-SEMI-STRICT", "3-STRICT", "4-VERY-STRICT", "5-UBER-STRICT", "6-UBER-PLUS-STRICT"];

    /// <summary>CLAUDE-CHOICE(upstream-once-a-day) | IMPLIES: an item NeverSink places today shows on the page by tomorrow at the latest.</summary>
    static readonly TimeSpan Fresh = TimeSpan.FromHours(24);

    /// <summary>"4-VERY STRICT" (FilterBlade writes a space) is "4-VERY-STRICT"; null for a filter that is none of NeverSink's.</summary>
    public static string? TypeOf(FilterFile f) => f.Header("TYPE")?.Trim().Replace(' ', '-').ToUpperInvariant() is { Length: > 0 } t ? Types.FirstOrDefault(x => x == t) : null;

    /// <summary>"4-VERY-STRICT" is "Very Strict".</summary>
    public static string Words(string type) => string.Join(' ', type[2..].Split('-').Select(w => w[0] + w[1..].ToLowerInvariant()));

    static string FileOf(string type) => Paths.Data("filters", $"neversink {type}.filter");

    /// <summary>The kept copy, whatever its age; null when there is none.</summary>
    public static FilterFile? Kept(string type) => File.Exists(FileOf(type)) ? FilterFile.Load(FileOf(type)) : null;

    /// <summary>The newest one: the kept copy under a day old, else fetched. A failed fetch gives the kept copy (logged), never an error.</summary>
    public static async Task<FilterFile?> LatestAsync(string type, CancellationToken ct = default)
    {
        var file = FileOf(type);
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh) return Kept(type);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PoE2PriceTool/0.1");
            var text = await http.GetStringAsync($"https://raw.githubusercontent.com/NeverSinkDev/NeverSink-Filter-for-PoE2/main/NeverSink's%20filter%202%20-%20{type}.filter", ct).ConfigureAwait(false);
            var read = FilterFile.Parse(Path.GetFileName(file), text);
            if (read.Rules.Count < 100 || read.Header("VERSION") == null) throw new InvalidDataException($"what GitHub gave is no filter ({read.Rules.Count} rules)");
            await File.WriteAllTextAsync(Paths.EnsureParent(file), text, ct).ConfigureAwait(false);
            Log.Info($"Loot filter: NeverSink's {Words(type)} filter, version {read.Header("VERSION")}, fetched from GitHub ({text.Length / 1024} KB)");
            return read;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            Log.Warn($"Loot filter: NeverSink's newest filter was not fetched ({ex.Message})");
            return Kept(type);
        }
    }

    // ---- NeverSink's newest item list (round 126, T174) ----

    /// <summary>
    /// Round 126, Dillon 12-28 17:15 UTC (T174): "It should add itself T174. I mean, I'd love to build a method for us to check against like the never sync GitHub
    /// to see when he adds new items and then just place them into those tiers. There's like a sync function for that. I don't want to, again, copy his loop
    /// filter, but I do want to merge in the things." NeverSink's own list of what a filter can name (FilterBlade's BaseTypes.csv, MIT, the one built into the
    /// app came from 12-16) is kept up on GitHub by his "sync from FB to GitHub" commits (12-23 and 12-25 since: Bat Idol, Bloodbound Essence, Essence of
    /// the Sanguar, Studded Boots, Enriched Crimson and Enriched Bloodstone Amulet). Fetched as his filter is, at most once a day, kept in data/filters;
    /// FilterItems merges in the names the built-in list lacks.
    /// CLAUDE-CHOICE(upstream-list-once-a-day): the list is fetched with his filter, once a day, when the Loot filter page opens | IMPLIES: an item NeverSink
    /// adds today is on the page by tomorrow at the latest.
    /// </summary>
    public static string ListFile => Paths.Data("filters", "neversink BaseTypes.csv");

    /// <summary>The kept list's text, whatever its age; null when there is none or it is no item list.</summary>
    public static string? KeptList()
    {
        try { return File.Exists(ListFile) && File.ReadAllText(ListFile) is var t && t.StartsWith("Class,BaseType,", StringComparison.Ordinal) ? t : null; }
        catch (IOException) { return null; }
    }

    /// <summary>Fetches NeverSink's newest list when the kept one is a day old or missing: true when the kept file changed (the items are to be made
    /// again). A failed fetch keeps the kept one (logged), never an error.</summary>
    public static async Task<bool> LatestListAsync(CancellationToken ct = default)
    {
        var file = ListFile;
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PoE2PriceTool/0.1");
            var text = await http.GetStringAsync("https://raw.githubusercontent.com/NeverSinkDev/FilterBlade-Public-Assets/main/FbPoe2Configs/BaseTypes.csv", ct).ConfigureAwait(false);
            var rows = text.Split('\n').Length;
            if (!text.StartsWith("Class,BaseType,", StringComparison.Ordinal) || rows < 1000) throw new InvalidDataException($"what GitHub gave is no item list ({rows} lines)");
            var before = File.Exists(file) ? await File.ReadAllTextAsync(file, ct).ConfigureAwait(false) : null;
            await File.WriteAllTextAsync(Paths.EnsureParent(file), text, ct).ConfigureAwait(false);
            Log.Info($"Loot filter: NeverSink's item list fetched from GitHub ({rows} lines{(before == text ? ", as kept" : "")})");
            return before != text;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            Log.Warn($"Loot filter: NeverSink's newest item list was not fetched ({ex.Message})");
            return false;
        }
    }

    /// <summary>
    /// The items no rule of his filter names yet (the "New" shelf) that NeverSink's newest places: where he puts each, in each place.
    /// Only those: a tier Dillon moved himself in FilterBlade is never argued with.
    /// </summary>
    public static List<FilterWish> Placements(FilterSim his, FilterFile upstream, FilterItems items, IReadOnlyCollection<FilterWish> wishes)
    {
        var sim = new FilterSim(upstream);
        var set = wishes.Select(w => w.Key).ToHashSet();
        var list = new List<FilterWish>();
        foreach (var item in items.All.Where(i => !i.ByRarity && i.Drops))
            foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
            {
                if (set.Contains((item.Name, null, place))) continue;
                var drop = FilterDrops.Typical(item, null, place);
                if (FilterShelves.Of(his.Show(drop)) != FilterShelf.New) continue;
                if (FilterShelves.Of(sim.Show(drop)) is var shelf and not FilterShelf.New) list.Add(new FilterWish(item.Name, null, place, shelf));
            }
        return list;
    }
}
