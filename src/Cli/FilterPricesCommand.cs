using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-prices plan (round 67b): what the Loot filter page's "Refresh base prices" button would search, base by base, from the game's modifier files - no
/// search is made. Checks each class's roll against Dillon's words of 12-17 (FilterBasePrices' summary) and prints the count of searches one press makes.
/// filter-prices send &lt;base&gt;... : the real searches of the bases named (the trade site; run only with the request guard's headroom, never two at once).
/// </summary>
static class FilterPricesCommand
{
    static int _bad;

    static void Say(bool ok, string what)
    {
        if (!ok) _bad++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    static (FilterItems Items, GameModCatalogue Mods)? Load()
    {
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return null; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        using var s = File.OpenRead(GameMods.CacheFile);
        var mods = JsonSerializer.Deserialize<GameModData>(s);
        if (mods is null) { Console.WriteLine("no game-mods.json"); return null; }
        return (items, new GameModCatalogue(mods));
    }

    public static async Task<int> Run(string[] args, Engine e)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: on a copy of the data folder only."); return 1; }
        _bad = 0;
        if (Load() is not var (items, mods)) return 1;
        var wanted = items.All.Where(FilterBasePrices.Wanted).ToList();
        var plan = wanted.Select(i => (Item: i, Asks: FilterBasePrices.AsksFor(mods, i))).ToList();

        if (args.FirstOrDefault() == "send")
        {
            foreach (var name in args.Skip(1))
            {
                var item = items.All.FirstOrDefault(i => i.Name == name);
                if (item is null) { Console.WriteLine($"{name}: not a base"); continue; }
                foreach (var ask in FilterBasePrices.AsksFor(mods, item))
                {
                    var q = FilterBasePrices.QueryFor(item.Name, ask.Stat, e.Settings.Pricing.SellersForChecks);
                    var found = await e.Trade.SearchAsync(e.Settings.League, q);
                    var listings = found.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(found, found.Ids.Take(10));
                    var (ex, used) = e.PickPrice(listings);
                    var chaos = Engine.ExPer(e.Rates, "chaos");
                    Console.WriteLine($"{item.Name}, magic, {ask.Words}: {found.Total} listed, {(ex is { } v ? $"{e.Format(v)} ({(chaos is { } c ? $"{v / c:0.##} chaos" : "no chaos rate")}), the median of {used}" : "no price")}");
                }
            }
            return 0;
        }

        foreach (var g in plan.GroupBy(p => p.Item.Class).OrderBy(g => g.Key))
        {
            var words = g.SelectMany(p => p.Asks.Select(a => $"{a.Key} {a.Stat.Min:0.#}")).GroupBy(w => w).Select(w => $"{w.Key} x{w.Count()}");
            Console.WriteLine($"     {g.Key}: {g.Count()} bases, {g.Sum(p => p.Asks.Count)} searches - {string.Join(", ", words)}");
        }
        var none = plan.Where(p => p.Asks.Count == 0).Select(p => $"{p.Item.Name} ({p.Item.Class})").ToList();
        Console.WriteLine($"     no search (not in the game's modifier files): {(none.Count == 0 ? "none" : string.Join(", ", none))}");
        var searches = plan.Sum(p => p.Asks.Count);
        Say(searches is > 150 and < 400, $"one press: {plan.Count} bases, {searches} searches (about {searches / 18.0 * 5:0} minutes at 18 searches per 5 minutes, 40% of the site's 30 left free)");

        BaseAsk? One(string name, string key) => plan.FirstOrDefault(p => p.Item.Name == name).Asks?.FirstOrDefault(a => a.Key == key);
        IReadOnlyList<BaseAsk> All(string name) => plan.FirstOrDefault(p => p.Item.Name == name).Asks ?? [];
        void Is(string name, string key, string id, double min, string why)
        {
            var a = One(name, key);
            Say(a is not null && a.Stat.Id == id && Math.Abs(a.Stat.Min - min) < 0.01, $"{name}: {why} - {(a is null ? "none" : $"{a.Words}, {a.Stat.Id} at least {a.Stat.Min}")}");
        }
        // The trade ids VERIFIED 12-17 against game-mods.json and the site's local stats; the floors are the game's tiers.
        Is("Khanda", "phys", "explicit.stat_1509134228", 155, "martial weapons by T2 physical (\"the T2 increased physical\")");
        Is("Maji Talisman", "phys", "explicit.stat_1509134228", 155, "talismans too");
        Is("Volatile Wand", "spell", "explicit.stat_124131830", 3, "wands by all spells T1");
        Is("Volatile Wand", "fire", "explicit.stat_591105508", 4, "and a fire wand by fire spells (\"like the volatile wand\")");
        Say(All("Attuned Wand").Count == 1, $"Attuned Wand (all five types): the all-spells price only - {string.Join("; ", All("Attuned Wand").Select(a => a.Words))}");
        Is("Rattling Sceptre", "minion", "explicit.stat_2162097452", 4, "sceptres by +4 minion (\"scepters should be +4 minion skills\")");
        Say(All("Rattling Sceptre").Count == 1, "sceptres have no spell price");
        Is("Ashen Staff", "spell", "explicit.stat_124131830", 4, "staves by all spells (+4)");
        Is("Ashen Staff", "fire", "explicit.stat_591105508", 5, "and their own type (+5)");
        Is("Tasalian Focus", "spell", "explicit.stat_124131830", 1, "foci by +1 spell skills");
        Is("Sekhema Sandals", "movement", "explicit.stat_2250533757", 35, "boots by 35% movement speed");
        Is("Vile Robe", "defence", "explicit.stat_4015621042", 101, "an int body armour by its energy shield % T1");
        Say(One("Vaal Tower Shield", "defence")?.Words.Contains("increased armour") == true, $"Vaal Tower Shield: tower shields by armour % - {One("Vaal Tower Shield", "defence")?.Words}");
        var intGloves = plan.Where(p => p.Item.Class == "Gloves" && mods.Base(p.Item.Name)?.Base.Tags.Contains("int_armour") == true).ToList();
        var otherGloves = plan.Where(p => p.Item.Class == "Gloves").Except(intGloves).ToList();
        Say(intGloves.Count > 0 && intGloves.All(p => p.Asks.Count == 1 && p.Asks[0].Key == "defence" && p.Asks[0].Words.Contains("energy shield")),
            $"{intGloves.Count} Int gloves by energy shield %: {string.Join(", ", intGloves.Select(p => p.Item.Name))}");
        Say(otherGloves.Count > 0 && otherGloves.All(p => p.Asks.Count == 1 && p.Asks[0].Key == "flat" && p.Asks[0].Stat.Id == "explicit.stat_3032590688"),
            $"{otherGloves.Count} other gloves by flat physical T1 ({otherGloves.FirstOrDefault().Asks?.FirstOrDefault()?.Words})");
        var quivers = plan.Where(p => p.Item.Class == "Quivers").ToList();
        Say(quivers.Count > 0 && quivers.All(p => p.Asks.Select(a => a.Key).Order().SequenceEqual(["flat", "projectile"])),
            $"{quivers.Count} quivers, two prices each: {string.Join("; ", quivers.FirstOrDefault().Asks?.Select(a => a.Words) ?? [])}");
        Say(!plan.Any(p => p.Item.Class is "Rings" or "Amulets" or "Belts"), "no ring, amulet or belt is priced (\"You don't have to put a price on those\")");
        Say(plan.Where(p => p.Item.Class is "Helmets" or "Body Armours" or "Targes" or "Crest Shields" or "Bucklers" or "Tower Shields")
                .All(p => p.Asks.Count == 1 && p.Asks[0].Key == "defence"), "helmets, body armours and shields: one defence % each");
        var khanda = FilterBasePrices.QueryFor("Khanda", One("Khanda", "phys")!.Stat, "securable");
        Console.WriteLine($"     the Khanda's search: {khanda.ToJsonString()}");
        Console.WriteLine(_bad == 0 ? "all ok" : $"{_bad} FAILED");
        return _bad == 0 ? 0 : 1;
    }
}
