using System.Globalization;
using System.Text.Json.Nodes;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool;

/// <summary>Everything the window and the command line share: the guard, the two clients, the config files, and the parts built on them.</summary>
public sealed class Engine
{
    public RequestGuard Guard { get; } = new();
    public TradeClient Trade { get; }
    public ExchangeClient Exchange { get; }
    public TierTable Tiers { get; } = new();
    public ItemPricer Pricer { get; }
    public PublicTabReader Reader { get; }
    public BaseTracker BaseTracker { get; }
    /// <summary>Headhunter and Mageblood: their price an hour, not corrupted, beside the title bar's currencies (round 52).</summary>
    public TrackedUniques TrackedUniques { get; }
    /// <summary>The Waystones' baseline prices by Monster Rarity, Effectiveness and Item Rarity (round 60).</summary>
    public WaystonePricer Waystones { get; }
    /// <summary>The tablets' prices by their lines, full ones only (round 64).</summary>
    public TabletPricer Tablets { get; }

    public Settings Settings { get; private set; } = new();
    public HeaderConfig Header { get; private set; } = new();
    public NotableAffixes Notable { get; private set; } = new();
    public UniqueLines Uniques { get; private set; } = new();
    public CraftingBases Bases { get; private set; } = new();

    public ItemNames Names { get; private set; } = null!;
    public StatIndex Stats { get; private set; } = null!;
    /// <summary>The trade site's own item list (its base types and uniques: TradeItemList); null while the app has no copy of it - every base the
    /// game's files or RePoE know is then taken as listed (BaseListed).</summary>
    public TradeItemList? TradeItems { get; private set; }
    /// <summary>What copies taught the app that no list knew (data/learned-from-copies.json): the last layer of the names (LearnedItems).</summary>
    public LearnedItems Learned { get; private set; } = new();
    /// <summary>Every mod tier with its item level (RePoE); null if it could not be loaded - the tier table learned from listings stands in.</summary>
    public ModTiers? ModTiers { get; private set; }
    public CurrencyRates Rates { get; private set; } = CurrencyRates.Empty;
    /// <summary>The rates as the pull an hour before worked them out (the same 24 hours, ending an hour earlier): the header's change since the last pull
    /// (Dillon 12-14: "how much it's gone up percentage-wise since like the last pull"). Empty while fewer than two hours are cached.</summary>
    public CurrencyRates PreviousRates { get; private set; } = CurrencyRates.Empty;

    /// <summary>
    /// Rates and PreviousRates from the newest hours (newest first; up to 25): now from the newest 24, the last pull from the 24 ending an hour before.
    /// CLAUDE-CHOICE(trend-last-pull-hour): "the last pull" is the hourly pull before the newest one, worked out again from the cached hours, so it is
    /// there at the app's start too and needs no file of its own | IMPLIES: one more hour (25, not 24) is read; the change is over one hour, as the
    /// header's "hourly" says.
    /// </summary>
    void UseHours(IReadOnlyList<PoE2PriceTool.Net.HourDigest> hours)
    {
        Rates = CurrencyRates.Build(hours.Take(24).ToList(), Settings.League, Names);
        PreviousRates = hours.Count > 1 ? CurrencyRates.Build(hours.Skip(1).Take(24).ToList(), Settings.League, Names) : CurrencyRates.Empty;
        try
        {
            if (History.AddHour(Rates)) HistoryChanged?.Invoke();
        }
        catch (IOException ex) { Log.Warn($"Price history: this pull's prices not saved ({ex.Message})."); }
    }

    PriceHistory? _history;
    readonly object _historyLock = new();

    /// <summary>The header tiles' price history for the league priced (PriceHistory), read again when the league changes.</summary>
    public PriceHistory History
    {
        get
        {
            lock (_historyLock)
                return _history is { } h && h.League == Settings.League ? h : (_history = PriceHistory.Load(Settings.League));
        }
    }

    /// <summary>Raised (on any thread) when the history gains points: an open price history pop-up draws again.</summary>
    public event Action? HistoryChanged;

    /// <summary>True while FillHistoryAsync works (the pop-up says it is filling in).</summary>
    public bool HistoryFilling => Volatile.Read(ref _filling) == 1;
    int _filling;

    /// <summary>
    /// The price history's missing hours worked out from GGG's exchange history, back to the league's first trades or 30 days (Dillon 12-14: "a bit of
    /// a longer history"): each pull's prices as the pull would have worked them out (its 24 hours, CurrencyRates), the hours of the last 7 days kept,
    /// older ones folded into their days. Runs in the background after each refresh; does nothing when nothing is missing.
    /// CLAUDE-CHOICE(history-fill-30-days): back 30 days at most, and no further than 6 hours in a row with no trade in the league (its start) |
    /// IMPLIES: a new league fills in a minute or so (about 1.6 MB an hour from GGG's CDN, two a second, not the trade site); an old league (Standard)
    /// takes about 6 minutes and 1.1 GB once; hours older than 2 days are never kept in data/cache/cx.
    /// </summary>
    public async Task<int> FillHistoryAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _filling, 1) == 1) return 0;
        var added = 0;
        try
        {
            var league = Settings.League;
            var history = History;
            var newest = PoE2PriceTool.Net.ExchangeClient.LastFinishedHour(DateTime.UtcNow);
            var horizon = newest - 30L * 24 * 3600;
            var keepHours = newest - (long)PriceHistory.HourDays * 24 * 3600;
            var today = DateOnly.FromDateTime(DateTime.Now);
            bool Needed(long h)
            {
                var end = DateTimeOffset.FromUnixTimeSeconds(h + 3600).UtcDateTime;
                if (h >= keepHours) return !history.HasHour(end);
                var day = DateOnly.FromDateTime(end.ToLocalTime().AddSeconds(-1));
                return day < today && !history.HasDay(day);
            }
            var oldestNeeded = long.MaxValue;
            for (var h = newest; h >= horizon; h -= 3600) if (Needed(h)) oldestNeeded = h;
            if (oldestNeeded == long.MaxValue) return 0;
            var stop = Math.Max(horizon - 23 * 3600L, oldestNeeded - 23 * 3600L);
            var window = new List<PoE2PriceTool.Net.HourDigest>(); // newest first
            int fetched = 0, empty = 0;
            var offline = false;
            var start = DateTime.UtcNow;
            void Work(PoE2PriceTool.Net.HourDigest front, List<PoE2PriceTool.Net.HourDigest> hours)
            {
                if (!Needed(front.HourUnix) || front.Markets.Count == 0) return;
                if (history.AddHour(CurrencyRates.Build(hours, league, Names), write: false)) added++;
            }
            for (var h = newest; h >= stop; h -= 3600)
            {
                ct.ThrowIfCancellationRequested();
                var cached = File.Exists(Paths.Data("cache", "cx", $"{h}.json"));
                PoE2PriceTool.Net.HourDigest? d;
                try { d = await Exchange.HourAsync(h, ct, keep: h >= newest - 47 * 3600L); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException && !ct.IsCancellationRequested)
                {
                    if (h == newest) continue; // the newest hour not out yet (or not reached): the older ones may be saved already
                    Log.Warn($"Price history: GGG's exchange history not reached ({ex.Message}); the older hours are filled in at the next refresh.");
                    offline = true;
                    break;
                }
                if (!cached) fetched++;
                if (d is null) { if (h == newest) continue; offline = true; break; }
                var mine = d with { Markets = d.Markets.Where(m => m.League == league).ToList() };
                window.Add(mine);
                if (window.Count == 25) { Work(window[0], window.Take(24).ToList()); window.RemoveAt(0); }
                empty = mine.Markets.Count == 0 ? empty + 1 : 0;
                if (empty >= 6) break; // the league's start
            }
            // the league's start, or the 30 days' end: the last hours' windows are shorter (no trades before them); offline, they wait for a full window
            if (!offline)
                while (window.Count > 0) { Work(window[0], window.ToList()); window.RemoveAt(0); }
            if (added > 0)
            {
                history.Save();
                Log.Info($"Price history: {added} pulls worked out from GGG's exchange history in {(DateTime.UtcNow - start).TotalSeconds:0.#} s ({fetched} hours fetched, " +
                         $"none kept past 2 days), back to {history.First:g}{(empty >= 6 ? " - the league's first trades" : "")}.");
                HistoryChanged?.Invoke();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn($"Price history: not filled in ({ex.GetType().Name}: {ex.Message}).");
        }
        finally { Volatile.Write(ref _filling, 0); }
        return added;
    }
    public List<string> Leagues { get; private set; } = [];

    /// <summary>The trade site's item categories: ("accessory.ring", "Ring") ...</summary>
    public List<(string Id, string Text)> CategoryOptions { get; private set; } = [];
    readonly Dictionary<string, string> _tradeCurrencyNames = new(StringComparer.OrdinalIgnoreCase);

    public Engine()
    {
        Trade = new TradeClient(Guard);
        Exchange = new ExchangeClient(Guard);
        Pricer = new ItemPricer(this);
        Reader = new PublicTabReader(this);
        BaseTracker = new BaseTracker(this);
        TrackedUniques = new TrackedUniques(this);
        Waystones = new WaystonePricer(this);
        Tablets = new TabletPricer(this);
        ReloadConfig();
    }

    /// <summary>Path of Exile 2's install, for the pictures in the game's own files (GameInstall); null when it is not found.</summary>
    public GameInstall? Game { get; private set; }
    string? _gameLogged;

    /// <summary>Looks for the game again - Settings' folder, else Steam, Epic, the standalone client - and logs where it is when that changed.</summary>
    public void FindGame()
    {
        Game = GameInstall.Find(Settings.GameFolder);
        var now = Game?.ToString() ?? "";
        if (now == _gameLogged) return;
        _gameLogged = now;
        Log.Info(Game is { } g ? $"Game files: {g}"
            : Settings.GameFolder.Length > 0 ? $"Game files: Settings' folder \"{Settings.GameFolder}\" is not Path of Exile 2's - item pictures come from the trade site"
            : "Game files: not found (Steam, Epic and the standalone client looked at) - item pictures come from the trade site");
    }

    public void ReloadConfig()
    {
        Settings = ConfigStore.Load<Settings>("settings.json");
        FindGame();
        LoadHeader();
        Notable = ConfigStore.Load<NotableAffixes>("notable-affixes.json");
        Uniques = ConfigStore.Load<UniqueLines>("unique-lines.json");
        Bases = ConfigStore.Load<CraftingBases>("crafting-bases.json");
        CheckConfigTexts();
    }

    /// <summary>
    /// Every line written in the JSON files must be a stat the trade site knows, or it can never match: each one that is not is logged as a
    /// warning when the files are read (after the site's stat list has loaded), so a misspelt line shows instead of silently counting for nothing.
    /// </summary>
    public List<string> CheckConfigTexts()
    {
        var unknown = new List<string>();
        if (Stats?.Count is not > 0) return unknown; // the stat list loads after the files at start; StartAsync checks again then
        void Check(string file, string where, string text)
        {
            if (text.Length > 0 && !Stats.Knows(text)) unknown.Add($"{file}, {where}: \"{text}\" is not a stat on the trade site");
        }
        foreach (var item in Notable.Items)
            foreach (var spec in item.RequireOneOf.Concat(item.RequireAll).Concat(item.Affixes))
                Check("notable-affixes.json", item.Name.Length > 0 ? item.Name : item.ItemClass, spec.Text);
        foreach (var u in Uniques.Uniques)
            foreach (var line in u.Lines) Check("unique-lines.json", u.Name, line.Text);
        foreach (var b in Bases.Bases)
            foreach (var spec in b.Affixes) Check("crafting-bases.json", b.Name, spec.Text);
        foreach (var line in unknown) Log.Warn(line);
        return unknown;
    }

    public void SaveSettings() => ConfigStore.Save("settings.json", Settings);

    /// <summary>Loads the lookup data (item names, stats, categories, currency names) and the exchange rates.</summary>
    public async Task StartAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        progress?.Report("Loading item names ...");
        // R2 (the T1b review): the learned file never stops the app starting - it starts without it (logged).
        try { Learned = LearnedItems.Load(); }
        catch (Exception ex) { Log.Warn($"{LearnedItems.FilePath} not used ({ex.GetType().Name}: {ex.Message}); the app starts without what copies taught it."); }
        Names = await ItemNames.LoadAsync(Guard, ct);
        PoE2PriceTool.Pricing.RuneAdjust.ClassOfBase = b => Names?.ItemClass(b); // round 115: a listing's class, for the sockets Artificer's Orbs give it
        try { Names.UseLearned(Learned.BaseToClass()); }
        catch (Exception ex)
        {
            Log.Warn($"{LearnedItems.FilePath} not used ({ex.GetType().Name}: {ex.Message}); the app starts without what copies taught it.");
            Learned = new LearnedItems();
        }
        progress?.Report("Loading the trade site's stats ...");
        Stats = await StatIndex.LoadAsync(Trade, ct);
        CheckConfigTexts();
        // The trade site's item list from its copy in the data folder only - no request at start: it is asked for when a copy has something unknown
        // (RefreshTradeListsAsync).
        // CLAUDE-CHOICE(items-list-no-start-request): the site's data/items list is read at start only from data/cache/trade-items.json, whatever its
        // age, and requested only by RefreshTradeListsAsync | IMPLIES: until the first unknown is copied the app may have no list (every base the game's
        // files or RePoE know is then taken as listed); the brief's rule "a refresh only when something unknown appears" holds from the first start.
        TradeItems = TradeItemList.FromCache();
        Names.UseTradeTypes(TradeItems?.Types);
        // The game's own bases (data/game/bases.json, the game-data reader's) read from disk without touching the game; game-mods.json's when it loads.
        _diskBases = ReadGameBases();
        // R5 (CHK3): the game's unique names from data/game/uniques.json, read at start off the window's thread - GameData.Current is set only when the
        // Compendium opens; without the file, the price check keeps today's rule (GameUniqueNames null).
        _diskUniques = await Task.Run(ReadGameUniqueNames, ct);
        PoE2PriceTool.GameFiles.GameMods.Ready += _ => SyncGameLayers();
        SyncGameLayers();
        progress?.Report("Loading the mod tiers ...");
        try { ModTiers = await ModTiers.LoadAsync(Guard, Stats, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Mod tiers not loaded ({ex.Message}); \"Item level\" uses the tiers learned from listings."); }
        // The modifier groups read from the game's own files (Dillon 12-06 07:43: "I'd prefer if we can to pull it from the game files on launch"):
        // returns at once; GameMods.Current is filled from the cache, or rebuilt in the background when the game's files changed.
        _ = PoE2PriceTool.GameFiles.GameMods.Start(Game, Stats);
        // Then data/game (bases.json for the names) checked in the background, built only when the game's files changed (GameData.CheckAtStartAsync).
        _ = PoE2PriceTool.GameFiles.GameData.CheckAtStartAsync(Game);
        SyncGameLayers();
        await RefreshLeaguesAsync(force: false, ct);

        using (var filters = await Trade.DataAsync("filters", ct))
        {
            var options = new List<(string, string)>();
            foreach (var group in filters.RootElement.GetProperty("result").EnumerateArray())
            {
                if (J.Str(group, "id") != "type_filters") continue;
                foreach (var f in group.GetProperty("filters").EnumerateArray())
                    if (J.Str(f, "id") == "category" && f.TryGetProperty("option", out var opt))
                        foreach (var o in opt.GetProperty("options").EnumerateArray())
                            if (o.TryGetProperty("id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String)
                                options.Add((id.GetString()!, J.Str(o, "text")));
            }
            CategoryOptions = options;
        }

        using (var stat = await Trade.DataAsync("static", ct))
            foreach (var group in stat.RootElement.GetProperty("result").EnumerateArray())
                foreach (var entry in group.GetProperty("entries").EnumerateArray())
                {
                    var id = J.Str(entry, "id");
                    if (id.Length > 0 && id != "sep") _tradeCurrencyNames.TryAdd(id, J.Str(entry, "text"));
                }

        await RefreshRatesAsync(progress, ct);
    }

    /// <summary>The league list, and a warning when the chosen league is not on it (a league that ended, or a new one to switch to).</summary>
    public async Task RefreshLeaguesAsync(bool force, CancellationToken ct = default)
    {
        Leagues = await Trade.LeaguesAsync(ct, force);
        if (!LeagueListed) Log.Warn($"League \"{Settings.League}\" is not on the trade site's list ({string.Join(", ", Leagues)}) - pick the league in Settings.");
    }

    public bool LeagueListed => Leagues.Count == 0 || Leagues.Contains(Settings.League);

    /// <summary>The Currency Exchange rates from the last 24 finished hours (cached; only new hours are fetched).</summary>
    public async Task RefreshRatesAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        UseHours(await Exchange.RecentAsync(25, progress, ct));
        // the price history's missing hours, in the background (FillHistoryAsync: nothing to do on most refreshes)
        _ = Task.Run(() => FillHistoryAsync());
        if (Rates.All.Count <= 1) Log.Warn($"No Currency Exchange trades found for league \"{Settings.League}\" in the last 24 hours.");
    }

    /// <summary>The trade category for an item class ("Ring" -> "accessory.ring"), if the site has one.</summary>
    public string? CategoryFor(string itemClass)
    {
        // The game's class names and the site's category names differ a little: "Two Hand Mace" / "Two-Handed Mace", "Warstaff" / "Quarterstaff".
        static string Norm(string s)
        {
            var n = s.ToLowerInvariant().Replace("-handed", " hand").Replace("handed", "hand").Replace("-", "").Replace(" ", "");
            // Dillon 12-12 (a Refined Trap, its box greyed): "this base only unslectable" - the game's files say "TrapTool" where the site says "Trap",
            // and "UtilityFlask" where it says "Charm", so both read as having no category.
            n = n switch { "warstaff" => "quarterstaff", "traptool" => "trap", "utilityflask" => "charm", _ => n };
            return n.EndsWith('s') && !n.EndsWith("ss") ? n[..^1] : n;
        }
        var want = Norm(itemClass);
        var id = CategoryOptions.FirstOrDefault(o => Norm(o.Text) == want).Id;
        // CLAUDE-CHOICE(shield-classes-1.0): 1.0 split the game's "Shield" class into "TowerShield", "Targe" and "CrestShield" (VERIFIED in 1.0's
        // ItemClasses, 12-11); while the site still has one "Shield" category, those three search under it | IMPLIES: once the site gives each its own
        // category ("Tower Shield"), the exact match above wins.
        if (id is null && ShieldClasses.Is(itemClass) && !string.Equals(want, "shield", StringComparison.Ordinal))
            id = CategoryOptions.FirstOrDefault(o => Norm(o.Text) == "shield").Id;
        // The site names jewels only as a group ("Any Jewel").
        if (id is null && want == "jewel") id = CategoryOptions.FirstOrDefault(o => o.Id == "jewel").Id;
        return id;
    }

    // ---------- release day: a base, class, unique, currency or line no list knows (Dillon 12-06 09:48) ----------

    PoE2PriceTool.GameFiles.BasesFile? _diskBases;
    IReadOnlySet<string>? _diskUniques;
    object? _gameModsSeen, _gameBasesSeen;

    /// <summary>The unique names in data/game/uniques.json as the game-data reader last wrote it, or null when there is none, it holds none, or it cannot
    /// be read (logged).</summary>
    static IReadOnlySet<string>? ReadGameUniqueNames()
    {
        var file = PoE2PriceTool.GameFiles.GameData.FileOf("uniques");
        if (!File.Exists(file)) return null;
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var read = System.Text.Json.JsonSerializer.Deserialize<PoE2PriceTool.GameFiles.UniquesFile>(s, PoE2PriceTool.GameFiles.GameDataJson.Options);
            var names = read?.Uniques?.Where(u => u?.Name is { Length: > 0 }).Select(u => u.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return names is { Count: > 0 } ? names : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        {
            Log.Warn($"Game data: {file} not read for the price check's uniques ({ex.Message}); a unique is judged as before (the trade site's list, or its base).");
            return null;
        }
    }
    readonly object _layersGate = new();

    /// <summary>data/game/bases.json as the game-data reader last wrote it, or null (logged when it cannot be read).</summary>
    static PoE2PriceTool.GameFiles.BasesFile? ReadGameBases()
    {
        var file = PoE2PriceTool.GameFiles.GameData.FileOf("bases");
        if (!File.Exists(file)) return null;
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return System.Text.Json.JsonSerializer.Deserialize<PoE2PriceTool.GameFiles.BasesFile>(s, PoE2PriceTool.GameFiles.GameDataJson.Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        {
            Log.Warn($"Game data: {file} not read for the price check's names ({ex.Message}); RePoE's stand.");
            return null;
        }
    }

    /// <summary>
    /// The game's files' layer of the names (ItemNames.UseGame) brought up to date when the game's data changed since the last look: game-mods.json
    /// (GameMods.Current) and bases.json (the game-data reader's GameData.Current, else the copy read at start). Cheap when nothing changed (two
    /// reference checks), so the reader calls it on every copy. A change also marks what the game's files now cover in learned-from-copies.json.
    /// </summary>
    public void SyncGameLayers() => SyncGameLayers(supersede: true);

    /// <summary>SyncGameLayers; supersede false: the names' layer only, the learned file not looked at (the dry learned check, learned --check).</summary>
    void SyncGameLayers(bool supersede)
    {
        if (Names is null) return;
        var mods = PoE2PriceTool.GameFiles.GameMods.Current;
        var bases = PoE2PriceTool.GameFiles.GameData.Current?.Bases ?? _diskBases;
        lock (_layersGate)
        {
            if (ReferenceEquals(mods, _gameModsSeen) && ReferenceEquals(bases, _gameBasesSeen)) return;
            _gameModsSeen = mods;
            _gameBasesSeen = bases;
            Names.UseGame(mods, bases);
        }
        if (mods is null && bases is null || !supersede) return;
        string line;
        // R2: the learned layer never stops a copy being read (this runs on every copy).
        try
        {
            line = Learned.Supersede(this);
            Names.UseLearned(Learned.BaseToClass());
        }
        catch (Exception ex)
        {
            line = $"learned from copies: not checked ({ex.GetType().Name}: {ex.Message})";
            Log.Warn($"{LearnedItems.FilePath}: {line}");
        }
        Log.Detail("Names: the game's files' layer " + (bases != null ? $"(bases.json: {bases.Bases.Count} bases) " : "") +
                   (mods != null ? $"(game-mods.json: {mods.Classes.Count} classes) " : "") + "- " + line);
    }

    /// <summary>
    /// The class of a copy's "Item Class:" text as the app's lists name classes, and where it came from: the game's files ("Spears" -> "Spear",
    /// "Quarterstaves" -> "Warstaff"), else RePoE's class ids by the plural rule CategoryFor uses ("Body Armours" -> "Body Armour"), else a class learned
    /// from an earlier copy; null when none has it (the copy's own text is then the class).
    /// </summary>
    public (string Class, string From)? ClassFromCopy(string copyClass)
    {
        if (copyClass.Length == 0 || Names is null) return null;
        if (Names.GameClassId(copyClass) is { } game) return (game, "game files");
        var want = ClassNorm(copyClass);
        if (Names.RePoEClasses.FirstOrDefault(c => ClassNorm(c) == want) is { } repoe) return (repoe, "RePoE class");
        if (Learned.ClassNamed(copyClass) is { } learned) return (learned, "learned");
        return null;
    }

    /// <summary>A class name compared without case, spaces, hyphens or a plural "s" ("Two-Handed Maces" ~ "Two Hand Mace").</summary>
    static string ClassNorm(string s)
    {
        var n = s.ToLowerInvariant().Replace("-handed", " hand").Replace("handed", "hand").Replace("-", "").Replace(" ", "");
        return n.EndsWith('s') && !n.EndsWith("ss") ? n[..^1] : n;
    }

    /// <summary>An item's class: its base's in the names' layers (game files, RePoE, learned), else the class its copy named (TradeItem.ItemClass);
    /// null when neither has one (a listing of a base no list knows).</summary>
    public string? ClassOf(TradeItem item) => Names?.ItemClass(item.BaseType) ?? (item.ItemClass.Length > 0 ? item.ItemClass : null);

    /// <summary>True when the base is known to the game's files or RePoE (not only to the trade site's list or a copy).</summary>
    public bool BaseKnown(string baseType) => Names?.SourceOf(baseType) is "game files" or "RePoE";

    /// <summary>
    /// True when the trade site can be searched by this base type: the game's files or RePoE know it, or the site's item list has it.
    /// CLAUDE-CHOICE(no-list-known-bases-listed): with no copy of the trade site's item list, a base the game's files or RePoE know is taken as listed
    /// (today's search) and any other base as not listed | IMPLIES: a release-day base is searched by its class until the list says the site has it.
    /// R6 (the T1b review): the site's list only adds to what the app knows, never takes away - a known base the list lacks or spells differently is
    /// still searched by its name.
    /// </summary>
    public bool BaseListed(string baseType) =>
        baseType.Length > 0 && (BaseKnown(baseType) || TradeItems?.HasType(baseType) == true);

    /// <summary>
    /// True when the trade site can be searched by this unique's name. R5/R6 (the T1b review): a unique the app holds - the game's own data
    /// (data/game/uniques.json) or unique-lines.json - counts as listed; the site's item list (on this base) adds to that, never takes away. With no
    /// game data loaded (game files not found, or not built yet), as before: the site's list when the app has one, else a unique on a base the game's
    /// files or RePoE know - so not every unique reads as new.
    /// CLAUDE-CHOICE(unique-known-by-name): the game's data names no base for a unique, so a unique it has counts as listed on any base | IMPLIES: a known
    /// unique on a base no list knows yet is searched by its name and base (the "same unique" search) rather than as a new unique.
    /// </summary>
    public bool UniqueListed(string name, string baseType) =>
        name.Length > 0 && (GameUniqueKnown(name) || Uniques.Uniques.Any(u => string.Equals(u?.Name, name, StringComparison.OrdinalIgnoreCase))
                            || TradeItems?.HasUnique(name, baseType) == true
                            || (GameUniqueNames() is null && TradeItems is null && BaseKnown(baseType)));

    IReadOnlySet<string>? _gameUniques;
    object? _gameUniquesOf;

    /// <summary>The unique names in the game's own data: GameData.Current's uniques.json once the game-data reader has loaded it, else the file as read
    /// at start; null when neither has any.</summary>
    IReadOnlySet<string>? GameUniqueNames()
    {
        var file = PoE2PriceTool.GameFiles.GameData.Current?.Uniques;
        if (file is null || file.Uniques.Count == 0) return _diskUniques;
        if (!ReferenceEquals(file, _gameUniquesOf))
        {
            _gameUniques = file.Uniques.Where(u => u?.Name is { Length: > 0 }).Select(u => u.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _gameUniquesOf = file;
        }
        return _gameUniques;
    }

    /// <summary>True when the game's own data (data/game/uniques.json, once loaded) has a unique of this name.</summary>
    public bool GameUniqueKnown(string name) => name.Length > 0 && GameUniqueNames()?.Contains(name) == true;

    /// <summary>
    /// R8 (the T1b review): why a base, currency or unique cannot be searched by its name, saying only what was looked at - "Voltaic Spear: not in the
    /// game's files or RePoE; not on the trade site's item list (read 12-06 13:05)", or "...; the trade site's item list has not been read".
    /// </summary>
    public string NotListedNote(string name, bool unique = false)
    {
        var known = !unique ? "not in the game's files or RePoE"
            : GameUniqueNames() != null ? "not in the game's data or unique-lines.json"
            : TradeItems != null ? "not in unique-lines.json (the game's data is not loaded)"
            : "not in unique-lines.json, and its base is not in the game's files or RePoE";
        var list = TradeItems is { } l ? $"not on the trade site's item list (read {l.ReadAt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)})"
            : "the trade site's item list has not been read";
        return $"{name}: {known}; {list}";
    }

    /// <summary>What a copy taught written to learned-from-copies.json (LearnedItems.Record), and the names' learned layer brought up to date; one
    /// line per entry added or counted again (empty when nothing was new).</summary>
    public List<string> LearnFromCopy(PoE2PriceTool.Clipboard.CopiedItem copied, PoE2PriceTool.Clipboard.CopiedItemReader.Result read)
    {
        var changed = Learned.Record(copied, read, this);
        if (changed.Count > 0)
        {
            Names.UseLearned(Learned.BaseToClass());
            Log.Info($"Learned from a copy ({LearnedItems.FilePath}): {string.Join("; ", changed)}");
        }
        return changed;
    }

    /// <summary>
    /// The learned check (the release-day re-read's last line, and the command line's "learned --check"): the names, the trade site's stat and item
    /// lists, the game's own bases and uniques (data/game, or the set this run just built: GameData.Current) and the exchange rates read from the data
    /// folder only - no request, in place of StartAsync - then each entry of learned-from-copies.json looked up in them (LearnedItems.Supersede: an entry
    /// a higher layer now has is marked "supersededBy", never deleted; write false: marked in a copy only, nothing written - LearnedItems.Preview).
    /// Returns the check line ("learned from copies: 4 bases (3 now in the game
    /// files), ... - left: ...") and the file as marked; a file that is there but does not read gives LearnedItems.UnreadLine and nothing is checked.
    /// CLAUDE-CHOICE(learned-check-from-disk): the check reads every list from the data folder and asks no site - the re-read has asked for its four
    /// sources just before (SourceRefresh), and the exchange's hours are its cached ones | IMPLIES: a learned currency is marked "Currency Exchange" only
    /// when the cached hours (the last 24, data/cache/cx) traded it; the check is the same offline as online.
    /// </summary>
    public async Task<(string Line, LearnedFile File)> LearnedCheckFromDiskAsync(bool write, CancellationToken ct = default)
    {
        try { Learned = LearnedItems.Load(); }
        catch (Exception ex)
        {
            Log.Warn($"{LearnedItems.FilePath} not used ({ex.GetType().Name}: {ex.Message}).");
            return (LearnedItems.UnreadLine($"{ex.GetType().Name}: {ex.Message}"), new LearnedFile());
        }
        // F3 (the P3 check): a file that is there but does not read is said so, never checked as if empty ("nothing").
        if (Learned.ReadError is { } why) return (LearnedItems.UnreadLine(why), Learned.Snapshot);
        Names = await ItemNames.FromCacheAsync(ct) ?? new ItemNames();
        PoE2PriceTool.Pricing.RuneAdjust.ClassOfBase = b => Names?.ItemClass(b); // round 115, as at the start
        Names.UseLearned(Learned.BaseToClass());
        if (StatIndex.FromFile(Paths.Data("cache", "trade-stats.json")) is { } stats) Stats = stats;
        TradeItems = TradeItemList.FromCache();
        Names.UseTradeTypes(TradeItems?.Types);
        _diskBases = ReadGameBases();
        _diskUniques = ReadGameUniqueNames();
        UseHours(await Exchange.CachedAsync(25, ct));
        SyncGameLayers(supersede: write);
        if (!write) return Learned.Preview(this);
        var line = Learned.Supersede(this);
        return (line, Learned.Snapshot);
    }

    /// <summary>When the trade site's lists were last asked for again (RefreshTradeListsAsync, local time), or null - "checked hh:mm" on a new line.</summary>
    public DateTime? TradeListsCheckedAt { get; private set; }
    DateTime _lastTradeRefresh = DateTime.MinValue;

    /// <summary>
    /// CLAUDE-CHOICE(refresh-cooldown): the trade site's lists are asked for again at most once every 15 minutes, whatever the unknowns | IMPLIES: a
    /// session of new items costs at most 8 data requests an hour; an unknown seen within 15 minutes of a refresh waits for the next one (the line
    /// shows "checked hh:mm").
    /// </summary>
    public static readonly TimeSpan TradeRefreshCooldown = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A copy had something the app's lists do not know (a base, unique, class, currency or line): the trade site's stat list and item list are asked
    /// for again - one request each (maxAge 0), through the guard's trade-data policy - the new ones swapped in, the config files' texts checked again,
    /// and what the site now has marked in learned-from-copies.json. At most once per TradeRefreshCooldown (false when it did not run). Never throws for
    /// the site's sake (a failure is logged and the lists stay as they were); never called by a check run.
    /// perRequest (R7, the T1b review): each of the two requests is given up after this long (logged; the lists stay as they were) - a guard waiting out
    /// a lockout counts in it.
    /// </summary>
    public async Task<bool> RefreshTradeListsAsync(string why, CancellationToken ct = default, TimeSpan? perRequest = null)
    {
        if (DateTime.UtcNow - _lastTradeRefresh < TradeRefreshCooldown) return false;
        _lastTradeRefresh = DateTime.UtcNow;
        var started = DateTime.UtcNow;
        var asked = new List<string>();
        CancellationTokenSource Limit()
        {
            var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (perRequest is { } limit) cts.CancelAfter(limit);
            return cts;
        }
        try
        {
            using var limit = Limit();
            Stats = await StatIndex.LoadAsync(Trade, limit.Token, TimeSpan.Zero);
            if (File.GetLastWriteTimeUtc(Paths.Data("cache", "trade-stats.json")) >= started.AddSeconds(-1)) asked.Add($"stats {Stats.Count}");
        }
        // R7: a failed write of its cache file (IOException, UnauthorizedAccessException) no longer escapes this filter.
        catch (Exception ex) when (ex is TradeException or HttpRequestException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException
                                       or IOException or UnauthorizedAccessException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Warn($"Trade site's stat list not refreshed ({(ex is OperationCanceledException ? $"no answer within {perRequest?.TotalSeconds:0} s" : ex.Message)}); the last one stands.");
        }
        try
        {
            using var limit = Limit();
            using var doc = await Trade.DataAsync("items", limit.Token, TimeSpan.Zero);
            var list = TradeItemList.From(doc, DateTime.Now);
            if (list.Types.Count > 0)
            {
                TradeItems = list;
                Names.UseTradeTypes(list.Types);
                if (File.GetLastWriteTimeUtc(Paths.Data("cache", "trade-items.json")) >= started.AddSeconds(-1))
                    asked.Add($"items {list.Types.Count} types, {list.UniqueCount} uniques");
            }
        }
        catch (Exception ex) when (ex is TradeException or HttpRequestException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Warn($"Trade site's item list not refreshed ({(ex is OperationCanceledException ? $"no answer within {perRequest?.TotalSeconds:0} s" : ex.Message)}); the last one stands.");
        }
        if (asked.Count > 0) TradeListsCheckedAt = DateTime.Now;
        CheckConfigTexts();
        string learned;
        try
        {
            learned = Learned.Supersede(this);
            Names.UseLearned(Learned.BaseToClass());
        }
        catch (Exception ex)
        {
            learned = $"learned from copies: not checked ({ex.GetType().Name}: {ex.Message})";
            Log.Warn($"{LearnedItems.FilePath}: {learned}");
        }
        Log.Info($"Trade lists refreshed for {why}: {(asked.Count > 0 ? string.Join(", ", asked) : "the site did not answer, the cached lists stand")} - {learned}");
        return true;
    }

    /// <summary>
    /// A tier from RePoE's one-line ladders over a class's bases (OneLineLaddersAsync with no base) - for a line on a base with no tags (a base no list
    /// knows yet): by its roll range when given, else the tier whose range holds its value (the worse when two do, as ModTiers.TierForValue). side: "P",
    /// "S" or "" (both sides). Null when the class has no ladder of the stat or no tier fits.
    /// CLAUDE-CHOICE(new-base-class-ladders): a line of a base with no tags is tiered by value in the class's ladders (the union over the class's bases,
    /// as OneLineLaddersAsync does for floors - CLAUDE-CHOICE(ladder-class-union)), else the learned table | IMPLIES: no tags are guessed for a new base;
    /// its tiers by value can differ from its own when it rolls a different pool, until the re-read gives its tags.
    /// </summary>
    public async Task<ModTiers.Tier?> TierInClassAsync(string itemClass, string statKey, string side, double? min, double? max, double? value,
        CancellationToken ct = default)
    {
        if (itemClass.Length == 0) return null;
        var ladders = await OneLineLaddersAsync(itemClass, "", statKey, ct);
        IEnumerable<ModTiers.Tier> pool = side switch
        {
            "P" => ladders.GetValueOrDefault("prefix") ?? [],
            "S" => ladders.GetValueOrDefault("suffix") ?? [],
            _ => (ladders.GetValueOrDefault("prefix") ?? []).Concat(ladders.GetValueOrDefault("suffix") ?? []),
        };
        if (min is { } lo && max is { } hi)
            return pool.FirstOrDefault(t => Math.Abs(t.Min - lo) < 0.01 && Math.Abs(t.Max - hi) < 0.01);
        if (value is { } v)
            return pool.Where(t => v >= Math.Min(t.Min, t.Max) - 0.01 && v <= Math.Max(t.Min, t.Max) + 0.01).MaxBy(t => t.Number);
        return null;
    }

    /// <summary>Tier ranges are kept per league: a new league (1.0) can change them.</summary>
    public string TierScope(string classOrBase) => $"{Settings.League}|{classOrBase}";

    /// <summary>The best tier a stat can roll at this item level on this base: RePoE's table first, else the one learned from listings.</summary>
    /// <summary>itemClass: the class a copy named, for a base no list knows (ClassOf) - its learned table then stands in.</summary>
    public int? BestAllowed(string baseType, string statKey, int itemLevel, string? itemClass = null)
    {
        if (ModTiers != null && Names.Tags(baseType) is { } tags && ModTiers.BestAllowed(tags, baseType, statKey, itemLevel) is { } best) return best;
        return (Names.ItemClass(baseType) ?? itemClass) is { Length: > 0 } cls ? Tiers.BestAllowed(TierScope(cls), statKey, itemLevel) : null;
    }

    IReadOnlyList<EquipmentBases.Base>? _equipment;

    /// <summary>
    /// The modifier families of every base of a class together (ModTiers.Union over the class's RePoE equipment bases with tags, as the affix picker
    /// unions a class's families) - the tier check's table for a base with no tags (a base no list knows yet). Empty when RePoE's mod table or base
    /// list is not loaded, or the class has none of its bases. Reads RePoE's base list once without waiting when nothing has read it yet.
    /// CLAUDE-CHOICE(tiercheck-class-families): the tier check's class table is the union of its catalogue families (FamiliesFor) over the class's
    /// bases - the families form of new-base-class-ladders, as the tier check reads families, not the one-line ladders | IMPLIES: a new base's line is
    /// judged against every tier any base of its class rolls (the best tier "at this item level" is the class's), until the re-read gives its tags. On a
    /// plain copy the plain-copy-summed verdict holds as for a known base, worded "may be two modifiers added together (a base of its class also rolls
    /// the hybrid ...)" (TierCheck) - the union can name a hybrid the new base itself cannot roll (an Int helmet and an evasion/energy shield hybrid), so
    /// such a line can read "tier unknown" where the base's own pool would have given a tier; the advanced copy (the live overlay's) is judged as before.
    /// CLAUDE-CHOICE(class-families-24-classes): the classes are the 24 RePoE's equipment list offers (EquipmentBases.Classes: the crafting page's) |
    /// IMPLIES: a new base of another class (an axe, flail, claw, buckler, jewel, flask or charm) still gets "not in RePoE's base list" and no tiers.
    /// CLAUDE-CHOICE(class-families-first-read-here): the first new-base check reads RePoE's base list (3.1 MB) and builds the class's families on the
    /// caller's thread - the overlay calls it from the window's thread - once; later checks reuse both | IMPLIES: the first check of a new base can take
    /// about 0.1 s longer (HYPOTHESIS in C#: the checker's JavaScript copy of the work took 21 ms to parse and 76 ms to build for 347 body armours).
    /// </summary>
    public IReadOnlyList<ModFamily> ClassFamilies(string itemClass)
    {
        if (ModTiers is not { } table || Names is null || itemClass.Length == 0) return [];
        var equipment = _equipment;
        if (equipment is not { Count: > 0 })
        {
            equipment = EquipmentBases.Load();
            if (equipment.Count > 0) _equipment = equipment;
        }
        var perBase = equipment.Where(b => b.ItemClass.Equals(itemClass, StringComparison.OrdinalIgnoreCase))
            .Select(b => Names.Tags(b.Name) is { } tags ? table.FamiliesFor(tags, b.Name) : null).OfType<IReadOnlyList<ModFamily>>().ToList();
        return perBase.Count > 0 ? ModTiers.Union(perBase) : [];
    }

    /// <summary>RePoE's equipment bases (EquipmentBases: the list the crafting builder offers), read once; empty until the file is in the data folder.</summary>
    async Task<IReadOnlyList<EquipmentBases.Base>> EquipmentAsync(CancellationToken ct)
    {
        if (_equipment is { Count: > 0 } known) return known;
        var list = await EquipmentBases.LoadAsync(ct);
        if (list.Count > 0) _equipment = list;
        return list;
    }

    /// <summary>
    /// RePoE's one-line ladders of a stat by side ("prefix", "suffix"), best tier first: the base's own when it is named and known, else every base of the
    /// class together. Empty when RePoE has no one-line family of the stat there (ModTiers' one-line table holds no hybrid).
    /// CLAUDE-CHOICE(ladder-class-union): for a class, each side's longest ladder over the class's bases (EquipmentBases), as the builder's
    /// builder-affix-union puts a class's affixes together, so the numbers are the ones the picker showed | IMPLIES: a class RePoE's base list does not
    /// offer (jewels, relics) has no ladder and keeps the learned table.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<ModTiers.Tier>>> OneLineLaddersAsync(string itemClass, string baseType, string statKey,
        CancellationToken ct = default)
    {
        var ladders = new Dictionary<string, IReadOnlyList<ModTiers.Tier>>();
        if (ModTiers is not { } table || Names is null) return ladders;
        var cls = itemClass.Length > 0 ? itemClass : Names.ItemClass(baseType) ?? "";
        IEnumerable<string> bases = baseType.Length > 0 && Names.Tags(baseType) != null ? [baseType]
            : cls.Length > 0 ? (await EquipmentAsync(ct)).Where(b => b.ItemClass.Equals(cls, StringComparison.OrdinalIgnoreCase)).Select(b => b.Name)
            : [];
        foreach (var name in bases)
        {
            if (Names.Tags(name) is not { } tags) continue;
            foreach (var side in new[] { "prefix", "suffix" })
                if (table.AffixesFor(tags, name, side).FirstOrDefault(a => a.StatKey == statKey) is { Tiers.Count: > 0 } affix
                    && (!ladders.TryGetValue(side, out var had) || affix.Tiers.Count > had.Count))
                    ladders[side] = affix.Tiers;
        }
        return ladders;
    }

    /// <summary>
    /// A tier's roll range in the trade site's own numbers, read from the tier's text at its lowest and highest roll through ItemMod.Value - as the picker's
    /// hybrid-tier-floor reads a hybrid's line. RePoE's raw stat numbers are not the site's for about 15 families (local critical hit chance x100, leech
    /// per ten thousand, life regeneration per minute): "+(3.11-3.8)% to Critical Hit Chance" is 3.11-3.8 here, 311-380 raw. Null when the text has no number.
    /// </summary>
    public static (double Lo, double Hi)? SiteRange(ModTiers.Tier t)
    {
        if (new ItemMod { Text = ModTiers.AtRoll(t.Text, true) }.Value is not { } a || new ItemMod { Text = ModTiers.AtRoll(t.Text, false) }.Value is not { } b)
            return null;
        return (Math.Min(a, b), Math.Max(a, b));
    }

    /// <summary>What "tier N or better" asks of a line on the trade site: at least Value, or at most Value (AtMost) for a line the site counts below 0.</summary>
    public readonly record struct TierBound(double Value, bool AtMost);

    /// <summary>
    /// CLAUDE-CHOICE(negative-floor-at-most): a tier whose range is below 0 in the site's numbers ("15% reduced Attribute Requirements" is -15 on the site's
    /// "#% increased Attribute Requirements", as the learned table holds it) is better the further below 0, so "tier N or better" is at most its roll
    /// nearest 0; any other tier, at least its lowest roll.
    /// </summary>
    static TierBound BoundOf(double lo, double hi) => hi < 0 ? new TierBound(hi, true) : new TierBound(lo, false);

    /// <summary>
    /// What "tier N or better" asks of a one-line modifier: the low end of tier N in RePoE's one-line ladder for the base or class, in the site's numbers
    /// (SiteRange); the tier table learned from listings only when RePoE has no one-line family for the stat there (a desecrated-only stat, a "reduced"
    /// line whose site stat says "increased" - its text matches no trade stat, so ModTiers has no family for it - or a class RePoE's base list does not
    /// offer) - TierTable.FloorAsync, which may search. Round 8: the learned table is kept by stat, and a hybrid's line stood in for the one-line tier 1
    /// (the spear's "tier 1 or better" physical damage asked 75%, the hybrid's tier 1, not 170%). Every tier floor goes through here. A hybrid's or
    /// desecrated line carries its own floor (CLAUDE-CHOICE(hybrid-tier-floor)) and does not come here.
    /// </summary>
    public async Task<TierBound?> TierFloorAsync(string itemClass, string baseType, string statId, int tier, string? generation, JsonObject typeFilters,
        CancellationToken ct = default)
    {
        var statKey = statId[(statId.IndexOf('.') + 1)..];
        var ladders = await OneLineLaddersAsync(itemClass, baseType, statKey, ct);
        // CLAUDE-CHOICE(floor-side-unknown): a line whose side is not named (or has no ladder on that side) takes the longer ladder, the prefix one on a
        // tie - as ModTiers.TiersFor keeps a stat's longest family.
        var ladder = ladders.GetValueOrDefault(generation ?? "")
                     ?? (ladders.GetValueOrDefault("prefix") is { } p && (ladders.GetValueOrDefault("suffix") is not { } s || p.Count >= s.Count)
                         ? p : ladders.GetValueOrDefault("suffix"));
        if (ladder is { Count: > 0 })
        {
            // CLAUDE-CHOICE(floor-past-ladder): a tier past the ladder's last asks the last tier's least roll (any roll of the modifier).
            var t = ladder.FirstOrDefault(x => x.Number == tier) ?? (tier > ladder.Count ? ladder[^1] : null);
            if (t is null) return null;
            if (SiteRange(t) is { } r) return BoundOf(r.Lo, r.Hi);
            Log.Warn($"Tier {tier} of {statId}: RePoE's line \"{t.Text}\" has no number; the tier table learned from listings is used.");
        }
        var scope = TierScope(itemClass.Length > 0 ? itemClass : baseType);
        if (await Tiers.FloorAsync(this, scope, typeFilters, statId, tier, ct) is not { } low) return null;
        return Tiers.Known(scope, statKey)?.GetValueOrDefault(tier) is { Length: >= 2 } range
            ? BoundOf(Math.Min(range[0], range[1]), Math.Max(range[0], range[1]))
            : new TierBound(low, false);
    }

    public void LearnTiers(TradeItem item)
    {
        var cls = ClassOf(item);
        if (cls != null) Tiers.Learn(TierScope(cls), item);
    }

    /// <summary>A listing's asking price in exalted orbs, through the exchange's rate for its currency.</summary>
    public double? ToExalted(Price price)
    {
        var name = _tradeCurrencyNames.GetValueOrDefault(price.Currency, price.Currency);
        return Rates.ByName(name) is { } rate ? price.Amount * rate.Ex : null;
    }

    public (double? Ex, int Used) PickPrice(IEnumerable<Listing> listings) =>
        PricePick.Pick(listings.Where(l => l.Price != null).Select(l => ToExalted(l.Price!)).Where(v => v.HasValue).Select(v => v!.Value),
            Settings.Pricing.SkipCheapest, Settings.Pricing.SampleSize);

    public double ThresholdEx =>
        Settings.NotableThreshold.Currency.StartsWith("div", StringComparison.OrdinalIgnoreCase) && double.IsFinite(Rates.DivineEx)
            ? Settings.NotableThreshold.Value * Rates.DivineEx
            : Settings.NotableThreshold.Value;

    // ---------- header.json: its sets of top prices ----------

    /// <summary>header.json's write time when the app last read or wrote it (HeaderChangedOnDisk).</summary>
    DateTime _headerStamp;

    static DateTime HeaderStamp()
    {
        var path = Paths.Config(HeaderConfig.File);
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
    }

    void LoadHeader()
    {
        Header = ConfigStore.Load<HeaderConfig>(HeaderConfig.File);
        _headerStamp = HeaderStamp();
    }

    /// <summary>header.json was changed on disk (by his hand) since the app last read or wrote it.</summary>
    public bool HeaderChangedOnDisk => HeaderStamp() != _headerStamp;

    /// <summary>
    /// header.json read again when it changed on disk since the app last read or wrote it; true when it was.
    /// CLAUDE-CHOICE(header-stamp): as crafting-bases.json's page does (its file-stamp check) - "Edit prices" and the arrows read his hand edits first, and
    /// a save refuses (SaveHeader) when the file changed while the window was open, so a hand edit is never overwritten.
    /// </summary>
    public bool ReloadHeaderIfChanged()
    {
        if (!HeaderChangedOnDisk) return false;
        LoadHeader();
        return true;
    }

    /// <summary>header.json's sets written anew ("Edit prices"; HeaderConfig.Save keeps the rest of the file) and read back, so the header shows what was
    /// saved. Refused (InvalidDataException) when the file changed on disk since it was read (header-stamp).</summary>
    public void SaveHeader(HeaderConfig header)
    {
        if (HeaderChangedOnDisk)
            throw new InvalidDataException($"{HeaderConfig.File} was changed on disk while this window was open, so it was not overwritten: press Cancel and " +
                                           "open Edit prices again to start from the file as it is now.");
        header.Save();
        LoadHeader();
    }

    /// <summary>The header's arrows: the set at this place shows (wrapping round at both ends), and header.json keeps which one (only its "showing").</summary>
    public void ShowHeaderSet(int index)
    {
        var count = Header.MoreSets.Count + 1;
        Header.Showing = ((index % count) + count) % count;
        Header.SaveShowing();
        _headerStamp = HeaderStamp();
    }

    // ---------- the one price formatter ----------

    /// <summary>The currencies prices can be shown in, in the header's button order (the UI lead's mock-up: Exalted / Divine / Chaos).</summary>
    public static readonly IReadOnlyList<string> PriceCurrencies = ["exalted", "divine", "chaos"];

    /// <summary>
    /// "Exalted" shows every price in exalts. Dillon 12-06 (T14): "Yeah, exalted shows every price in exalts. But maybe we can summarize it to like 3
    /// digits. So it says like, 6.25K. Or 13.2K." (Number writes the 3 digits.) True would bring back the tool's old way - divines at or above one
    /// divine. "Divine" and "Chaos" are always that currency alone.
    /// </summary>
    const bool ExaltedShowsDivines = false;

    /// <summary>The currency every price is shown in (Settings.PricesIn: his 12-06 07:21 "it would shuffle it for like the whole tool"); anything
    /// settings.json holds that is not one of the three reads "exalted".</summary>
    public string PricesIn => PriceCurrencies.FirstOrDefault(c => c.Equals(Settings.PricesIn?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "exalted";

    /// <summary>Exalted orbs per one of the currency, from the exchange (1 for exalted); null while the exchange has no price for it.</summary>
    public double? ExPer(string currency) => ExPer(Rates, currency);

    /// <summary>ExPer in the given rates (PreviousRates: one of the currency an hour before).</summary>
    public static double? ExPer(CurrencyRates rates, string currency)
    {
        var per = currency switch
        {
            "divine" => rates.DivineEx,
            "chaos" => rates.ById(CurrencyRates.ChaosId)?.Ex ?? double.NaN,
            _ => 1,
        };
        return double.IsFinite(per) && per > 0 ? per : null;
    }

    /// <summary>The short word after a price: "ex", "div", "chaos" (the trade site's own short words - CurrencyRates.Word).</summary>
    public static string PriceWord(string currency) => CurrencyRates.Word(currency);

    /// <summary>An amount of exalted orbs in one currency ("3.25 chaos"); null while the exchange has no price for that currency.</summary>
    public string? FormatIn(double ex, string currency) =>
        ExPer(currency) is { } per && double.IsFinite(ex) ? Number(ex / per) + " " + PriceWord(currency) : null;

    /// <summary>
    /// The currency Format writes this amount in: the chosen one; for "Exalted", exalts (divines at or above one only if ExaltedShowsDivines is set); exalts while the
    /// exchange has no price for the chosen currency.
    /// CLAUDE-CHOICE(no-rate-shows-ex): while the exchange has no price for the chosen currency (at start, or a league with no trades of it), prices
    /// show in exalts, labelled "ex", rather than nothing.
    /// </summary>
    public string FormatUnit(double ex)
    {
        var chosen = PricesIn;
        if (chosen == "exalted")
            return ExaltedShowsDivines && ExPer("divine") is { } div && Math.Abs(ex) >= div ? "divine" : "exalted";
        return ExPer(chosen) is null ? "exalted" : chosen;
    }

    /// <summary>
    /// Every price the tool writes out, in the currency the header's "Prices in" buttons chose (Dillon 12-06 07:21: "to cycle between like the divine
    /// prices, the chaos prices, and the exalted prices ... it would shuffle it for like the whole tool, not just for like the top bar"); FormatUnit says
    /// which currency each amount is written in.
    /// </summary>
    public string Format(double? ex)
    {
        if (ex is not { } v || !double.IsFinite(v)) return "-";
        return FormatIn(v, FormatUnit(v)) ?? FormatIn(v, "exalted")!;
    }

    /// <summary>
    /// The stash grid's short label in an item's corner, in the currency Format would use (FormatUnit): "12" exalts (no word, as it was), "1.4d"
    /// divines, "45c" chaos.
    /// The number is Number's - his 3 digits with K and M ("6.25K", "13.2K") - so the labels agree with every other price.
    /// CLAUDE-CHOICE(short-label): the word is a letter ("d", "c") or none for exalts (as it was), as a 2x1 cell has room for about five characters; below
    /// 0.01 "&lt;.01d", where 3 digits would not fit.
    /// </summary>
    public string FormatShort(double ex)
    {
        var currency = FormatUnit(ex);
        var v = ex / (ExPer(currency) ?? 1);
        var suffix = currency switch { "divine" => "d", "chaos" => "c", _ => "" };
        if (Math.Abs(v) is > 0 and < 0.01) return "<.01" + suffix;
        return Number(v) + suffix;
    }

    /// <summary>
    /// A price's number, in 3 significant digits with K for thousands and M for millions: 6,250 "6.25K", 13,240 "13.2K", 2,336,000 "2.34M", 625 "625",
    /// 62.5 "62.5", 6.25 "6.25", 0.318 "0.318". Dillon 12-06 (T14): "But maybe we can summarize it to like 3 digits. So it says like, 6.25K. Or 13.2K."
    /// CLAUDE-CHOICE(three-digits-every-mode): the same in Divine and Chaos ("45.0K chaos"), so the three modes read alike - his format, for every price.
    /// CLAUDE-CHOICE(three-digits-zeros): with K and M the 3 digits are always written ("45.0K", so the figure keeps its width); below 1,000 a trailing
    /// zero is left off ("60 ex", "1.5 div", not "60.0 ex", "1.50 div"). A number that rounds up to 1,000 moves to the next letter ("999.7" -> "1.00K").
    /// </summary>
    static string Number(double v)
    {
        var a = Math.Abs(v);
        if (a == 0 || !double.IsFinite(a)) return "0";
        string[] letters = ["", "K", "M", "B"];
        var at = 0;
        while (a >= 1000 && at < letters.Length - 1)
        {
            a /= 1000;
            at++;
        }
        var digits = Math.Min(12, Math.Max(0, 2 - (int)Math.Floor(Math.Log10(a))));
        var rounded = Math.Round(a, digits);
        if (rounded >= 1000 && at < letters.Length - 1)
        {
            at++;
            digits = 2;
            rounded = Math.Round(rounded / 1000, digits);
        }
        var text = at > 0 ? rounded.ToString("F" + digits, CultureInfo.InvariantCulture)
            : digits == 0 ? rounded.ToString("0", CultureInfo.InvariantCulture)
            : rounded.ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
        return (v < 0 ? "-" : "") + text + letters[at];
    }
}
