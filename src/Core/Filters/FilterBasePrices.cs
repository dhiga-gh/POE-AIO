using System.Text.Json;
using System.Text.Json.Nodes;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Filters;

/// <summary>One stat a base's search asks for: the trade site's id, the least value, and the game's line as the tooltip names it.</summary>
public sealed record BaseStat(string Id, double Min, string Line);

/// <summary>One search of a base: its key ("phys", "spell", "fire" ...), the words a tooltip uses ("+4 to fire spells"), and the stat it asks for.</summary>
public sealed record BaseAsk(string Key, string Words, BaseStat Stat);

/// <summary>A search's answer: the price in exalts (null: none listed, none priced, or the search failed - Error says), how many fit, how many of them the
/// price is the median of, when it was searched, and the trade site's id for the search.</summary>
public sealed record BasePrice(string Key, string Words, double? Ex, int Listed, int Used, DateTime AtUtc, string SearchId = "", string Error = "");

/// <summary>
/// The Loot filter page's base prices (round 67b). Dillon 12-17 21:58 UTC: "Can we get a price check for the bases on here? So specifically what we care about
/// for any of the like martial weapons. We want to look with the T2 increased physical going rate is for in-person or for hideout instant buyout." / "for wands,
/// ... we want to know what the price of them with their max spell levels is. So that's like T1 spell levels at the different bases for them all" / "if it's a
/// fire wand, like the volatile wand, you'll probably want to pull fire spell skills as well, just to see. Just put them on the actual tiles so we can actually
/// price them." / "For int bases, we're caring about like high % energy shield. For the rest of them, we're caring about like what the price of T1 physical on
/// them is. Boots, these are these boots with 35% move speed. Body armors, again, we're looking for high % of their defense stat. Focuses are +1 to spell
/// skills." / "Tower shields is high % physical, or armor in this case." / quivers: "+1 to level. And then ... flat damage, so like high physical".
/// 22:18 UTC: "scepters should be +4 minion skills. You're correct." / "They should be priced at magic items. Magic items with these affixes, because if you're
/// picking up white bases, it's to turn them into magic items." / rings and amulets: "You don't have to put a price on those".
/// 22:22 UTC: "add maybe something like a refresh base button or refresh costs button, which repulls them in. So that way you're not like every time you click
/// this, it then runs all these searches." - so nothing here searches until RefreshAsync is called (the page's button).
/// The rolls and their tiers come from the game's own modifier files (GameMods.Current): the modifiers that can roll on the base (its tags), the tiers ranked
/// by the item level they need. Each search: the base by name, magic, the stat at least the tier's lowest roll, the Sellers setting, the cheapest first; its
/// price is the one every price check gives (Engine.PickPrice).
/// CLAUDE-CHOICE(belts-no-price): belts get no price, as rings and amulets | IMPLIES: no red dot on a belt base.
/// CLAUDE-CHOICE(base-prices-high-is-top-tier): "high %" and "T1" are the top tier the base can roll (the highest item level it needs) | IMPLIES: a body
/// armour's armour % asks 101%+, a helmet's 92%+ (the game gives helmets no higher tier).
/// CLAUDE-CHOICE(gloves-int-is-pure-int): "int bases" are gloves whose only attribute is Int (int_armour) | IMPLIES: Str/Int and Dex/Int gloves are priced by
/// flat physical damage.
/// CLAUDE-CHOICE(base-type-price-one-type): a wand's or staff's own-type price only when one spell type can roll on it (a Volatile Wand: fire) | IMPLIES:
/// an Attuned Wand, with all five, has the all-spells price only.
/// CLAUDE-CHOICE(quiver-two-prices): a quiver has two prices, +1 to projectile skills and flat physical T1, each its own search | IMPLIES: a quiver with both
/// is not priced as one.
/// CLAUDE-CHOICE(base-prices-background): the searches leave 40% of every limit free, as a price monitor's do | IMPLIES: his own price checks never wait
/// behind them; one press takes about an hour and a half.
/// </summary>
public sealed class FilterBasePrices(Engine e)
{
    /// <summary>The red dot's line: a hidden base worth more than this many chaos. Dillon 12-17 21:58 UTC: "That puts a little red dot if you're hiding
    /// something that has over like 5 chaos in value."</summary>
    public const double DotChaos = 5;

    public static string FilePath => Paths.Data("filter-prices.json");

    // ---------- what each base is priced by ----------

    const string Phys = "local_physical_damage_+%", Spells = "spell_skill_gem_level_+", Minions = "minion_skill_gem_level_+", Projectiles = "projectile_skill_gem_level_+",
        Movement = "base_movement_velocity_+%", FlatMin = "attack_minimum_added_physical_damage", FlatMax = "attack_maximum_added_physical_damage";

    static readonly string[] SpellTypes = ["fire", "cold", "lightning", "chaos", "physical"];

    /// <summary>A base's own defence % by its attribute tag.</summary>
    static readonly Dictionary<string, (string Stat, string Name)> Defence = new(StringComparer.Ordinal)
    {
        ["str_armour"] = ("local_physical_damage_reduction_rating_+%", "armour"),
        ["dex_armour"] = ("local_evasion_rating_+%", "evasion"),
        ["int_armour"] = ("local_energy_shield_+%", "energy shield"),
        ["str_dex_armour"] = ("local_armour_and_evasion_+%", "armour and evasion"),
        ["str_int_armour"] = ("local_armour_and_energy_shield_+%", "armour and energy shield"),
        ["dex_int_armour"] = ("local_evasion_and_energy_shield_+%", "evasion and energy shield"),
        ["str_dex_int_armour"] = ("local_armour_and_evasion_and_energy_shield_+%", "armour, evasion and energy shield"),
    };

    static readonly HashSet<string> Martial = new(StringComparer.Ordinal)
    {
        "Bows", "Crossbows", "Quarterstaves", "Spears", "One Hand Maces", "Two Hand Maces", "One Hand Swords", "Two Hand Swords", "Daggers", "Traps", "Talismans",
        "Claws", "One Hand Axes", "Two Hand Axes", "Flails",
    };
    static readonly HashSet<string> DefenceClasses = new(StringComparer.Ordinal) { "Helmets", "Body Armours", "Targes", "Crest Shields", "Bucklers", "Tower Shields" };

    /// <summary>The classes that get prices; every other class has none (rings, amulets, belts, flasks, charms, jewels).</summary>
    public static bool Priced(string itemClass) =>
        Martial.Contains(itemClass) || DefenceClasses.Contains(itemClass) || itemClass is "Wands" or "Staves" or "Sceptres" or "Foci" or "Quivers" or "Gloves" or "Boots";

    /// <summary>
    /// The bases a press of the button prices: every wand, sceptre and staff (Dillon: "at the different bases for them all") and every quiver (their bases end at
    /// 64), and of the other classes priced the bases from level 65.
    /// CLAUDE-CHOICE(prices-from-65): the rest from level 65, the ones the page lists in maps | IMPLIES: a level 52 base is not priced until he asks.
    /// </summary>
    public static bool Wanted(FilterItem i) =>
        i.Drops && i.FromMonsters && i.Rarities != "U" && Priced(i.Class) && (i.Class is "Wands" or "Staves" or "Sceptres" or "Quivers" || i.DropLevel >= 65);

    /// <summary>The modifier entries of one stat (exactly that stat) that can roll on these tags, best tier first, one per tier.</summary>
    static List<GameEntry> Tiers(GameModCatalogue mods, IReadOnlyCollection<string> tags, params string[] stats) =>
        mods.Data.Entries
            .Where(x => x.Domain == GameModBuilder.DomainItem && x.Gen is GameModBuilder.GenPrefix or GameModBuilder.GenSuffix && !x.EssenceOnly
                        && x.Stats.SequenceEqual(stats) && x.Min.Length == stats.Length && x.Spawns(tags))
            .GroupBy(x => (x.Level, string.Join(",", x.Min), string.Join(",", x.Max)))
            .Select(g => g.First())
            .OrderByDescending(x => x.Level).ThenByDescending(x => x.Min.Sum())
            .ToList();

    /// <summary>The trade site's explicit id of an entry's line; null when it has none.</summary>
    static string? TradeId(GameEntry x) => x.Lines.SelectMany(l => l.TradeIds).FirstOrDefault(id => id.StartsWith("explicit.", StringComparison.Ordinal));

    /// <summary>The search of a tier: at least its lowest roll (for "Adds # to #" the site's value is the two numbers' mean).</summary>
    static BaseAsk? Ask(string key, string words, GameEntry? tier)
    {
        if (tier is null || TradeId(tier) is not { } id) return null;
        var min = tier.Min.Length == 2 ? (tier.Min[0] + tier.Min[1]) / 2.0 : tier.Min[0];
        return new BaseAsk(key, words, new BaseStat(id, min, tier.Lines.FirstOrDefault()?.Text ?? tier.Name));
    }

    static string Plus(GameEntry? t) => t is null ? "" : $"+{t.Min[0]}";

    /// <summary>
    /// What a base is priced by, from the game's modifiers for its tags; empty for a class with no price or a base the game's files do not have.
    /// </summary>
    public static IReadOnlyList<BaseAsk> AsksFor(GameModCatalogue mods, FilterItem item)
    {
        if (!Priced(item.Class) || mods.Base(item.Name) is not { } cb) return [];
        var tags = cb.Base.Tags.ToHashSet(StringComparer.Ordinal);
        var asks = new List<BaseAsk?>();
        switch (item.Class)
        {
            case "Wands" or "Staves":
            {
                var all = Tiers(mods, tags, Spells).FirstOrDefault();
                asks.Add(Ask("spell", $"{Plus(all)} to all spell skills", all));
                // "if it's a fire wand, like the volatile wand, you'll probably want to pull fire spell skills as well"
                var types = SpellTypes.Select(t => (Type: t, Top: Tiers(mods, tags, t + "_spell_skill_gem_level_+").FirstOrDefault())).Where(t => t.Top != null).ToList();
                if (types.Count == 1) asks.Add(Ask(types[0].Type, $"{Plus(types[0].Top)} to {types[0].Type} spell skills", types[0].Top));
                break;
            }
            case "Sceptres":
            {
                var top = Tiers(mods, tags, Minions).FirstOrDefault();
                asks.Add(Ask("minion", $"{Plus(top)} to minion skills", top));
                break;
            }
            case "Foci":
            {
                var top = Tiers(mods, tags, Spells).FirstOrDefault();
                asks.Add(Ask("spell", $"{Plus(top)} to all spell skills", top));
                break;
            }
            case "Quivers":
            {
                var levels = Tiers(mods, tags, Projectiles).FirstOrDefault();
                asks.Add(Ask("projectile", $"{Plus(levels)} to projectile skills", levels));
                asks.Add(Flat(mods, tags));
                break;
            }
            case "Boots":
            {
                var top = Tiers(mods, tags, Movement).FirstOrDefault();
                asks.Add(Ask("movement", top is null ? "" : $"{top.Min[0]}% movement speed", top));
                break;
            }
            case "Gloves":
            {
                var attribute = tags.FirstOrDefault(Defence.ContainsKey);
                asks.Add(attribute == "int_armour" ? Defences(mods, tags, attribute) : Flat(mods, tags));
                break;
            }
            default:
                if (Martial.Contains(item.Class))
                {
                    // "T2 increased physical": the second tier and up
                    var tiers = Tiers(mods, tags, Phys);
                    var t2 = tiers.Count > 1 ? tiers[1] : tiers.FirstOrDefault();
                    asks.Add(Ask("phys", t2 is null ? "" : $"{t2.Min[0]}%+ increased physical damage (T{(tiers.Count > 1 ? 2 : 1)} and up)", t2));
                }
                else if (tags.FirstOrDefault(Defence.ContainsKey) is { } attribute)
                    asks.Add(Defences(mods, tags, attribute));
                break;
        }
        return asks.OfType<BaseAsk>().ToList();
    }

    static BaseAsk? Flat(GameModCatalogue mods, IReadOnlyCollection<string> tags)
    {
        var top = Tiers(mods, tags, FlatMin, FlatMax).FirstOrDefault();
        return Ask("flat", top is null ? "" : $"adds {top.Min[0]}-{top.Max[0]} to {top.Min[1]}-{top.Max[1]} physical damage to attacks (T1)", top);
    }

    static BaseAsk? Defences(GameModCatalogue mods, IReadOnlyCollection<string> tags, string attribute)
    {
        var (stat, name) = Defence[attribute];
        var top = Tiers(mods, tags, stat).FirstOrDefault();
        return Ask("defence", top is null ? "" : $"{top.Min[0]}%+ increased {name} (T1)", top);
    }

    /// <summary>The base's search: the base by name, magic, the stat at least its floor, the Sellers setting, the cheapest first.</summary>
    public static JsonObject QueryFor(string baseName, BaseStat stat, string sellers) => new()
    {
        ["query"] = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = sellers },
            ["type"] = baseName,
            ["filters"] = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["rarity"] = new JsonObject { ["option"] = "magic" } } } },
            ["stats"] = new JsonArray(new JsonObject
            {
                ["type"] = "and",
                ["filters"] = new JsonArray(new JsonObject { ["id"] = stat.Id, ["value"] = new JsonObject { ["min"] = stat.Min } }),
            }),
        },
        ["sort"] = new JsonObject { ["price"] = "asc" },
    };

    // ---------- the prices kept ----------

    sealed class Saved
    {
        public string League { get; set; } = "";
        /// <summary>When the last press that ran to its end finished; null before one has.</summary>
        public DateTime? DoneUtc { get; set; }
        /// <summary>When the last press started.</summary>
        public DateTime? StartedUtc { get; set; }
        public Dictionary<string, List<BasePrice>> Bases { get; set; } = new(StringComparer.Ordinal);
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    readonly object _gate = new();
    Saved? _saved;
    int _busy;
    CancellationTokenSource? _stop;

    /// <summary>Raised (on any thread) when a base has a new price, or a refresh starts, moves on or ends.</summary>
    public event Action? Changed;

    /// <summary>True while a refresh runs; Done and Searches say how far it is.</summary>
    public bool Running => Volatile.Read(ref _busy) == 1;
    public int Done { get; private set; }
    public int Searches { get; private set; }

    Saved Kept
    {
        get
        {
            lock (_gate)
            {
                if (_saved is { } s && s.League == e.Settings.League) return s;
                _saved = null;
                try
                {
                    if (File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath), Json) is { } read && read.League == e.Settings.League)
                    {
                        _saved = read;
                        if (UnfinishedOf(read) is { } left)
                            Log.Info($"Loot filter base prices: the press of {left.StartedUtc.ToLocalTime():MMM d h:mm tt} did not run through - {left.Bases} bases ({left.Searches} searches) priced and kept; Resume on the Loot filter page carries on from there.");
                    }
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    Log.Warn($"The loot filter's base prices were not read ({ex.Message}); they come back at the next refresh.");
                }
                return _saved ??= new Saved { League = e.Settings.League };
            }
        }
    }

    /// <summary>A base's prices in this league; empty before a refresh has priced it.</summary>
    public IReadOnlyList<BasePrice> PricesOf(string baseName)
    {
        lock (_gate) return Kept.Bases.TryGetValue(baseName, out var list) ? [.. list] : [];
    }

    /// <summary>When the prices were last searched: the end of the last press that ran through, else the newest price; null with none.</summary>
    public DateTime? FromUtc
    {
        get
        {
            lock (_gate)
            {
                var kept = Kept;
                return kept.DoneUtc ?? (kept.Bases.Count == 0 ? null : kept.Bases.Values.SelectMany(l => l).Max(p => (DateTime?)p.AtUtc));
            }
        }
    }

    /// <summary>
    /// A press that did not run through (stopped, or the app closed): the bases it priced and kept, their searches, and when it started; null when the last
    /// press ran through or none was made. Dillon 12-17: "It crashed midway through collecting bases. Is there a way for us to have a resume".
    /// </summary>
    public (int Bases, int Searches, DateTime StartedUtc)? Unfinished
    {
        get { lock (_gate) return UnfinishedOf(Kept); }
    }

    static (int Bases, int Searches, DateTime StartedUtc)? UnfinishedOf(Saved kept)
    {
        if (kept.StartedUtc is not { } was || kept.DoneUtc is { } done && done >= was) return null;
        var priced = kept.Bases.Values.Where(l => l.Count > 0 && l.All(p => p.AtUtc >= was && p.Error.Length == 0)).ToList();
        return (priced.Count, priced.Sum(l => l.Count), was);
    }

    /// <summary>The app closes: a press still running says so in the log, with what is kept.</summary>
    public void AppCloses()
    {
        if (Running) Log.Info($"Loot filter base prices: the app closes during the pricing, after {Done} of {Searches} searches; the prices found so far are kept, and Resume on the Loot filter page carries on.");
    }

    /// <summary>The highest price of a base (any of its searches), null with none.</summary>
    public double? Top(string baseName) => PricesOf(baseName).Max(p => p.Ex);

    void Save()
    {
        string text;
        lock (_gate) text = JsonSerializer.Serialize(Kept, Json);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, FilePath, true);
    }

    /// <summary>Stops a refresh that runs; the prices found so far stay.</summary>
    public void Stop() => _stop?.Cancel();

    /// <summary>
    /// The button: every base given searched again, one search at a time, each base's prices saved as soon as they are found (a stopped refresh keeps what it
    /// found). Does nothing without the exchange's rates (a listing's price could not be read in exalts), without the game's modifiers, or while one runs.
    /// </summary>
    public async Task RefreshAsync(IReadOnlyList<FilterItem> items, bool fresh = false, CancellationToken outer = default)
    {
        if (GameMods.Current is not { } mods || e.Rates.All.Count <= 1 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        using var stop = _stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = stop.Token;
        var league = e.Settings.League;
        var work = items.Where(Wanted).Select(i => (Item: i, Asks: AsksFor(mods, i))).Where(w => w.Asks.Count > 0).ToList();
        // Dillon 12-17: "if it stops midway through, like, can we add it midway for it to resume? ... We just have to get it a way for it not to get lost in the
        // future." CLAUDE-CHOICE(base-prices-resume): a press after one that did not run through (stopped, or the app closed) carries on, however long ago;
        // the bases it priced are not searched again | IMPLIES: the first part's prices keep their own times (each price's tip shows it); only a press after
        // a finished one searches every base again ("it will then recalculate everything"), or fresh: true.
        var skip = new HashSet<string>(StringComparer.Ordinal);
        lock (_gate)
        {
            var kept = Kept;
            var resume = !fresh && UnfinishedOf(kept) != null;
            var started = resume ? kept.StartedUtc!.Value : DateTime.UtcNow;
            kept.StartedUtc = started;
            if (resume)
                foreach (var w in work)
                    if (kept.Bases.TryGetValue(w.Item.Name, out var list) && list.Count == w.Asks.Count && list.All(p => p.AtUtc >= started && p.Error.Length == 0)) skip.Add(w.Item.Name);
        }
        (Done, Searches) = (work.Where(w => skip.Contains(w.Item.Name)).Sum(w => w.Asks.Count), work.Sum(w => w.Asks.Count));
        if (skip.Count > 0) Log.Info($"Loot filter base prices: carrying on the press that did not run through; {skip.Count} bases already priced by it.");
        var failed = 0;
        Log.Info($"Loot filter base prices: {work.Count} bases, {Searches} searches, leaving {PoE2PriceTool.Monitoring.MonitorService.Reserve:P0} of every limit free.");
        Changed?.Invoke();
        try
        {
            foreach (var (item, asks) in work)
            {
                if (skip.Contains(item.Name)) continue;
                var found = new List<BasePrice>();
                foreach (var ask in asks)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var (search, listings) = await RequestGuard.InBackground(PoE2PriceTool.Monitoring.MonitorService.Reserve, async () =>
                        {
                            var s = await e.Trade.SearchAsync(league, QueryFor(item.Name, ask.Stat, e.Settings.Pricing.SellersForChecks), ct);
                            return (s, s.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(s, s.Ids.Take(10), ct));
                        });
                        var (ex, used) = e.PickPrice(listings);
                        found.Add(new BasePrice(ask.Key, ask.Words, ex, search.Total, used, DateTime.UtcNow, search.Id));
                    }
                    catch (Exception ex) when (ex is TradeException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                    {
                        failed++;
                        found.Add(new BasePrice(ask.Key, ask.Words, null, 0, 0, DateTime.UtcNow, "", ex.Message));
                        Log.Warn($"Loot filter base price: {item.Name}, {ask.Words}: not searched ({ex.Message}).");
                    }
                    Done++;
                }
                if (league != e.Settings.League) return; // the league was changed: these prices are the old league's
                lock (_gate) Kept.Bases[item.Name] = found;
                Save();
                Changed?.Invoke();
            }
            lock (_gate) Kept.DoneUtc = DateTime.UtcNow;
            Save();
            Log.Info($"Loot filter base prices: done, {Searches} searches{(failed > 0 ? $", {failed} failed (their bases keep no price until the next press)" : "")}.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Log.Info($"Loot filter base prices: stopped after {Done} of {Searches} searches; the prices found so far are kept.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The loot filter's base prices were not saved ({ex.Message}).");
        }
        finally
        {
            _stop = null;
            Volatile.Write(ref _busy, 0);
            Changed?.Invoke();
        }
    }
}
