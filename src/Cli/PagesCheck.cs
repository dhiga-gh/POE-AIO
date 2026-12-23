using System.Globalization;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

/// <summary>
/// pages-check (round 64): the Tablets page and his shop, as waystones-check does the Waystones: each page told from the others on his pictures, the watch over the
/// shop's tabs, the shop's read with items of several slots, the tabs, the tablets' prices from searches at hand, the asking prices' verdicts. No trade
/// request, mouse, clipboard or game.
///   pages-check waystones.gray w h tablets.gray w h shop.gray w h [hovered.gray w h]      (one byte a dot, of a game 1440 high)
/// tablets-price page.json: a page of copied tablets priced with real trade searches, on a copy of the data folder.
/// </summary>
static partial class WaystoneCheck
{
    public static int RunPages(Engine e, string[] args)
    {
        if (!OnCopy()) return 1;
        TabletCopies(e);
        TabletSearches(e);
        TabletTable(e);
        Asks(e);
        ShopSweep(e);
        ShopAgain(e);
        ShopTabs(e);
        Brackets();
        if (args.Length >= 9) Pictures(args);
        Dismissals();
        if (args.Length >= 12) Hovers(args);
        Console.WriteLine(_bad == 0 ? "ALL OK" : $"{_bad} FAILED");
        return _bad == 0 ? 0 : 1;
    }

    static string Tablet(string type, int uses, string[] lines, string rarity = "Rare", string name = "Hallowed Slab", string? note = null, bool plain = false)
    {
        var implicits = type == "Breach Tablet" ? "Adds an Otherworldy Breach to a Map" : "Adds Irradiated to a Map";
        var left = $"{uses} use{(uses == 1 ? "" : "s")} remaining";
        var text = new List<string> { "Item Class: Tablet", $"Rarity: {rarity}" };
        if (rarity is "Rare" or "Unique") text.Add(name);
        text.AddRange([rarity == "Magic" ? $"Plain {type} of Nothing" : type, "--------", "Item Level: 81", "--------"]);
        text.AddRange(plain ? [$"{implicits} (implicit)", $"{left} (implicit)", "--------"] : ["{ Implicit Modifier }", implicits, left, "--------"]);
        foreach (var l in lines)
        {
            if (!plain) text.Add("{ Prefix Modifier \"Some\" (Tier: 1) }");
            text.Add(plain ? System.Text.RegularExpressions.Regex.Replace(l, @"\(\S+?\)", "") : l);
        }
        text.AddRange(["--------", "Can be used in a personal Map Device to add modifiers to a Map."]);
        if (note is not null) text.AddRange(["--------", $"Note: {note}"]);
        return string.Join("\r\n", text) + "\r\n";
    }

    static readonly string[] Good = ["11(8-12)% increased Rarity of Items found in Map", "32(25-35)% increased Gold found in Map", "Map has 88(70-100)% increased chance to contain Shrines", "Map contains 2(2-3) additional Rare Chests"];

    static void TabletCopies(Engine e)
    {
        foreach (var plain in new[] { false, true })
        {
            var how = plain ? "a plain copy" : "a copy with its ranges";
            var item = Item(e, Tablet("Irradiated Tablet", 10, Good, plain: plain));
            var t = TabletItem.Of(item);
            Say($"{how}: a tablet, its uses and lines", t is { Type: "Irradiated Tablet", Rarity: "Rare", Full: 10, Unknown: 0 } && t.Lines.Count == 4 && TabletStats.UsesOf(item) == 10 && !TabletStats.IsSpent(item),
                t is null ? "not a tablet" : $"{t.Type}, {TabletStats.UsesOf(item)} uses, {t.Lines.Count} lines ({string.Join("; ", t.Lines.Select(l => $"{l.Key} {l.Value}"))}), {t.Unknown} unknown");
        }
        var spent = Item(e, Tablet("Breach Tablet", 7, Good));
        Say("seven uses left: spent, not priced, no search", TabletStats.IsSpent(spent) && TabletStats.SpentWords(spent) == "7/10 uses" && e.Pricer.IsFree(spent) && e.Pricer.PriceAsync(spent).Result is { Kind: "not-full", Ex: null },
            e.Pricer.PriceAsync(spent).Result.Detail);
        var unique = Item(e, Tablet("Breach Tablet", 5, [], "Unique", "Wraeclast Besieged"));
        Say("a unique one with 5 is full", !TabletStats.IsSpent(unique) && TabletItem.Of(unique) is { Full: 5, Lines.Count: 0, Name: "Wraeclast Besieged" }, TabletItem.Of(unique)?.ToString() ?? "none");
        Say("an Irradiated unique with 1 is full", !TabletStats.IsSpent(Item(e, Tablet("Irradiated Tablet", 1, [], "Unique", "The Grand Project"))), "1 of 1");
        var magic = Item(e, Tablet("Breach Tablet", 10, Good.Take(1).ToArray(), "Magic"));
        Say("a magic one's base", TabletItem.Of(magic) is { Type: "Breach Tablet", Lines.Count: 1 }, $"{magic.BaseType} / {magic.TypeLine}");
        var mods = Paths.Data("game/modifiers.json");
        if (File.Exists(mods))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(mods));
            var lines = doc.RootElement.GetProperty("mods").EnumerateArray().Where(m => m.GetProperty("domain").GetString() == "tablet" && m.GetProperty("spawn").EnumerateArray().Any(s => s[1].GetDouble() > 0))
                .SelectMany(m => m.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!))
                .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"\((-?[\d.]+)-(-?[\d.]+)\)", "$2").Replace("Areas", "Maps").Replace("Area", "Map")).Distinct().ToList();
            var none = lines.Where(l => Item(e, Tablet("Breach Tablet", 10, [l])).Mods.All(m => m.Kind == "implicit" || m.StatId is null)).ToList();
            Say($"all {lines.Count} lines a tablet can have are on the trade site's list", lines.Count > 50 && none.Count == 0, none.Count == 0 ? "each matched" : string.Join(" / ", none));
        }
        Say("a ring and a Waystone are none", !TabletStats.IsTablet(Item(e, "Item Class: Rings\r\nRarity: Rare\r\nGale Loop\r\nRuby Ring\r\n--------\r\nItem Level: 80\r\n")) && !TabletStats.IsTablet(Item(e, Copy("A", 15, 40, 0, 0))), "no");
        Say("an ordinary search by ticked lines asks for full ones too", e.Pricer.PlannedQuery(Item(e, Tablet("Breach Tablet", 10, Good)), PriceOptions.Default with { Add = TabletItem.Of(Item(e, Tablet("Breach Tablet", 10, Good)))!.Lines.Select(l => l.Key).ToHashSet() })
            .Query?.ToJsonString().Contains("pseudo_number_of_uses_remaining") == true, "uses remaining 10+");
    }

    /// <summary>The prices from searches at hand only: nothing is sent.</summary>
    static void TabletSearches(Engine e)
    {
        var file = Paths.Data("tablet-prices.json");
        var kept = File.Exists(file) ? File.ReadAllText(file) : null;
        var cheap = e.ThresholdEx / 10;
        // Round 81 (his T156): four of his lines and one that is not (Gold found); its own search asks his four, each from 90% of its roll.
        var item = Item(e, Tablet("Irradiated Tablet", 10, ["11(8-12)% increased Rarity of Items found in Map", "Map has 19(15-20)% increased Monster Rarity",
            "31(30-40)% increased Quantity of Waystones found in Map", "Map has 30(25-35)% increased number of Rare Monsters", "32(25-35)% increased Gold found in Map"]));
        var t = TabletItem.Of(item)!;
        var o = new TabletPricer(e).OwnOf(t);
        TabletSearch Made(TabletAsk a, params double[] asks) => new(e.Settings.League, e.Settings.Pricing.SellersForChecks, a, asks.Select(x => x * cheap).ToList(), asks.Length, DateTime.UtcNow, "check");
        double[] Many(double x, int n = 10) => Enumerable.Repeat(x, n).ToArray();
        TabletAsk Without(params int[] left) => o.Ask(o.Lines.Where((_, i) => !left.Contains(i)), exact: true);
        var notHis = t.Lines.Where(l => TabletPricer.TableLine(l.Key) is null).Select(l => l.Key).ToList();
        Say("a tablet's own search: your four lines from 90% of its rolls (Item Rarity 11 -> 10, Monster Rarity 19 -> 18, Waystones 31 -> 30, Rare Monsters 30 -> 27), not Gold found",
            t.Lines.Count == 5 && notHis.Count == 1 && o.Lines.Count == 4 && string.Join(",", o.Lines.Select(l => l.Value)) == "10,18,30,27",
            $"{string.Join("; ", o.Lines.Select(l => $"{l.Text} ({l.Key} {l.Value})"))} | its lines: {string.Join("; ", t.Lines.Select(l => $"{l.Key} {l.Value}"))}");
        string Run(string what, Func<PriceResult?, bool> ok, bool free, params TabletSearch[] at)
        {
            File.WriteAllText(Paths.EnsureParent(file), JsonSerializer.Serialize(at));
            var p = new TabletPricer(e);
            var settled = p.Settled(item);
            var r = settled is null ? null : p.Result(t, settled);
            var said = r is null ? $"needs a search; about {p.SearchesAbout([item])}" : $"{r.Ex / cheap:0.##} x cheap{(r.AtLeast ? " at least" : "")}, undercut {r.Undercut / cheap:0.##}; {r.Detail}";
            Say($"a tablet: {what}", ok(r) && p.IsFree(item) == free, said);
            return said;
        }
        bool Near(double? ex, double x) => ex is { } v && Math.Abs(v / cheap - x) < 1e-6;
        var floor = Made(t.Ask([]), Many(0.3));
        var all = o.Ask(o.Lines, exact: true);
        Run("nothing at hand", r => r is null, false);
        Run("its base's floor alone does not settle it", r => r is null, false, floor);
        Run("its lines at any roll do not settle it (round 81: from 90% of its rolls)", r => r is null, false, floor, Made(t.Ask(t.Lines), Many(0.5)));
        Run("many with your lines from 90%, cheap", r => Near(r?.Ex, 0.5), true, floor, Made(all, Many(0.5)));
        Run("many with your lines from 90%, dear: their median, no search for rolls as high as its own", r => Near(r?.Ex, 3) && r!.Detail.Contains("your 4 lines, each from 90% of its roll"),
            true, floor, Made(all, Many(3)));
        Run("two with all its lines, one cheap", r => Near(r?.Ex, 0.6), true, floor, Made(all, 0.6, 9));
        Run("one dear one: its lines less one", r => r is null, false, floor, Made(all, 9), Made(Without(3), Many(2)));
        Run("... the dearest of them", r => Near(r?.Ex, 4) && r!.AtLeast, true, floor, Made(all, 9), Made(Without(3), Many(2)), Made(Without(0), Many(4)), Made(Without(1), 2, 3), Made(Without(2), Many(1)));
        Run("... none needed once they go for what it asks", r => Near(r?.Ex, 8) && !r!.AtLeast, true, floor, Made(all, 9), Made(Without(0), Many(8)));
        Run("four with all its lines, dearer than its parts", r => Near(r?.Ex, 6) && !r!.AtLeast, true, floor, Made(all, 6, 7, 7, 8), Made(Without(3), Many(2)), Made(Without(0), Many(4)), Made(Without(1), Many(1)), Made(Without(2), Many(1)));
        var query = new TabletPricer(e).QueryFor(all).ToJsonString();
        Say("its query: full ones, its base, rarity and your four lines from 90%, not Gold found", query.Contains("\"pseudo.pseudo_number_of_uses_remaining\",\"value\":{\"min\":10}") && query.Contains("\"type\":\"Irradiated Tablet\"") && query.Contains("\"rarity\":{\"option\":\"rare\"}")
            && query.Contains("map.tablet") && query.Split("explicit.stat_").Length - 1 >= 4 && query.Contains("\"id\":\"explicit.stat_2306002879\",\"value\":{\"min\":10}")
            && query.Contains("\"id\":\"explicit.stat_2777224821\",\"value\":{\"min\":30}") && notHis.All(k => !query.Contains(k)), query);
        var spirits = TabletItem.Of(Item(e, Tablet("Breach Tablet", 10, ["Map contains 1 additional Azmeri Spirit", "Map contains an additional Shrine"])))!;
        var both = new TabletPricer(e).QueryFor(spirits.Ask(spirits.Lines)).ToJsonString();
        Say("a line the site has twice: either counts", both.Contains("\"count\"") && both.Contains("stat_358129101") && both.Contains("stat_775597083") && both.Contains("stat_1468737867") && both.Contains("stat_3042527515"), both);
        if (kept is null) File.Delete(file); else File.WriteAllText(file, kept);
    }

    /// <summary>Round 80: the tablet table - his lines, the 70% and 90% feet (T155 A), the cells, and when a tablet gets its own search. Nothing is sent.</summary>
    static void TabletTable(Engine e)
    {
        string Feet(string key) => TabletPricer.TableLine(key) is { } l ? $"{l.Foot(TabletPricer.HighShare)}/{l.Foot(TabletPricer.OwnShare)}" : "none";
        Say("tablet table: 70% and 90% along the range (Hiveblood 51/57, Effectiveness 14/15, Reroll cost -27/-29, Unstable 2/2, rerolls 3/3)",
            Feet("stat_2778285247") == "51/57" && Feet("stat_2065500219") == "14/15" && Feet("stat_2282052746") == "-27/-29" && Feet("stat_3762913035") == "2/2" && Feet("stat_120737942") == "3/3"
            && Feet("stat_4256531808") == "/",
            $"Hiveblood {Feet("stat_2778285247")}, Effectiveness {Feet("stat_2065500219")}, Reroll cost {Feet("stat_2282052746")}, Unstable {Feet("stat_3762913035")}, rerolls {Feet("stat_120737942")}, Pit rewards {Feet("stat_4256531808")}");
        var missing = TabletPricer.TableLines.Where(l => e.Stats.TextForKey(l.Key) is null).Select(l => l.Words).ToList();
        Say($"tablet table: all {TabletPricer.TableLines.Count} of his lines are on the trade site's list", TabletPricer.TableLines.Count == 33 && missing.Count == 0,
            missing.Count == 0 ? "each found" : string.Join(", ", missing));

        // His pasted Ritual Tablet (12-19): Effectiveness 11 (10-15), Item Rarity 11 (8-12), Reroll cost 24% reduced (20-30), Rogue Exiles 99 (not one of his).
        string[] His = ["Monsters have 11(10-15)% increased Effectiveness", "11(8-12)% increased Rarity of Items found in Map",
            "Rerolling Favours at Ritual Altars in Map costs 24(30-20)% reduced Tribute", "Map has 99(70-100)% increased chance to contain Rogue Exiles"];
        var item = Item(e, Tablet("Ritual Tablet", 10, His));
        var t = TabletItem.Of(item)!;
        var cell = TabletPricer.CellOf(t);
        Say("tablet table: his pasted tablet's cell (Effectiveness any, Item Rarity 11+, Reroll cost any; Rogue Exiles left out)",
            t.Lines.Count == 4 && cell.Lines.Count == 3 && cell.Lines.Single(l => l.Key == "stat_2306002879").Value == 11
            && cell.Lines.Where(l => l.Key != "stat_2306002879").All(l => l.Value is null) && t.Lines.Single(l => l.Key == "stat_2282052746").Value == -24,
            $"{TabletPricer.CellWords(cell)} (its lines: {string.Join("; ", t.Lines.Select(l => $"{l.Key} {l.Value}"))})");
        var query = new TabletPricer(e).QueryFor(cell.Ask(cell.Lines, exact: true)).ToJsonString();
        Say("tablet table: the cell's query asks Item Rarity 11 or more, the other two at any roll, no Rogue Exiles",
            query.Contains("\"id\":\"explicit.stat_2306002879\",\"value\":{\"min\":11}") && query.Contains("\"id\":\"explicit.stat_2065500219\"}") && query.Contains("stat_2282052746")
            && !query.Contains("stat_2282052746\",\"value") && query.Contains("\"type\":\"Ritual Tablet\"") && query.Contains("pseudo_number_of_uses_remaining"), query);
        // Round 81 (his T156): its own search asks his three lines from 90% of its rolls - Effectiveness 10 (9.9, its range's worst 10), Item Rarity 10 (9.9),
        // Reroll cost 22% reduced or more (21.6) - and no Rogue Exiles.
        var own = new TabletPricer(e).OwnOf(t);
        var ownQuery = new TabletPricer(e).QueryFor(own.Ask(own.Lines, exact: true)).ToJsonString();
        Say("tablet table: his pasted tablet's own search asks Effectiveness 10+, Item Rarity 10+, Reroll cost at most -22, no Rogue Exiles",
            own.Lines.Count == 3 && ownQuery.Contains("\"id\":\"explicit.stat_2065500219\",\"value\":{\"min\":10}") && ownQuery.Contains("\"id\":\"explicit.stat_2306002879\",\"value\":{\"min\":10}")
            && ownQuery.Contains("\"value\":{\"max\":-22}") && t.Lines.Where(l => TabletPricer.TableLine(l.Key) is null).All(l => !ownQuery.Contains(l.Key)),
            $"{string.Join("; ", own.Lines.Select(l => l.Text))} | {ownQuery}");

        var file = Paths.Data("tablet-prices.json");
        var kept = File.Exists(file) ? File.ReadAllText(file) : null;
        var cheap = e.ThresholdEx / 10;
        TabletSearch Made(TabletAsk a, params double[] asks) => new(e.Settings.League, e.Settings.Pricing.SellersForChecks, a, asks.Select(x => x * cheap).ToList(), asks.Length, DateTime.UtcNow, "check");
        double[] Many(double x, int n = 10) => Enumerable.Repeat(x, n).ToArray();
        bool Near(double? ex, double x) => ex is { } v && Math.Abs(v / cheap - x) < 1e-6;
        var other = Item(e, Tablet("Ritual Tablet", 10, ["Monsters have 12(10-15)% increased Effectiveness", "11(8-12)% increased Rarity of Items found in Map",
            "Rerolling Favours at Ritual Altars in Map costs 22(30-20)% reduced Tribute", "Map has 31(25-35)% increased Gold found in Map"]));
        var top = Item(e, Tablet("Ritual Tablet", 10, ["Monsters have 11(10-15)% increased Effectiveness", "12(8-12)% increased Rarity of Items found in Map"]));
        var floor = Made(t.Ask([]), Many(0.3));
        var cellAll = Made(cell.Ask(cell.Lines, exact: true), Many(0.5));
        void Run(string what, Func<TabletPricer, bool> ok, Func<TabletPricer, string> said, params TabletSearch[] at)
        {
            File.WriteAllText(Paths.EnsureParent(file), JsonSerializer.Serialize(at));
            var p = new TabletPricer(e);
            Say($"tablet table: {what}", ok(p), said(p));
        }
        string Price(TabletPricer p, TradeItem i) => p.TableSettled(i) is { } s ? $"{s.Ex / cheap:0.##} x cheap: {s.Said}" : $"needs a search; about {p.SearchesAbout([i], table: true)}";
        Run("nothing at hand: two tablets of one cell take its two searches", p => p.TableSettled(item) is null && p.SearchesAbout([item, other], table: true) == 2,
            p => $"about {p.SearchesAbout([item, other], table: true)} searches for the two; {Price(p, item)}");
        Run("its cell prices it, and the tablet of the same cell too", p => Near(p.TableSettled(item)?.Ex, 0.5) && Near(p.TableSettled(other)?.Ex, 0.5) && p.IsFree(item, table: true)
            && p.TableSettled(item)!.Said.Contains("the table's cell"), p => $"{Price(p, item)} | the other: {Price(p, other)}", floor, cellAll);
        Run("... and one at the price check is still searched by its own lines", p => p.Settled(item) is null && !p.IsFree(item), p => p.Settled(item) is null ? "needs its own search" : "settled", floor, cellAll);
        Run("a cell worth his notable price: the tablet gets its own search", p => p.TableSettled(item) is null && p.SearchesAbout([item], table: true) == 2, p => Price(p, item), floor, Made(cellAll.Ask, Many(11)));
        Run("... and is priced by it", p => Near(p.TableSettled(item)?.Ex, 12) && p.TableSettled(item)!.Said.Contains("its own search, as its cell goes for"), p => Price(p, item),
            floor, Made(cellAll.Ask, Many(11)), Made(own.Ask(own.Lines, exact: true), Many(12)));
        var topT = new TabletPricer(e).OwnOf(TabletItem.Of(top)!);
        Run("a line at 90% of its range (Item Rarity 12): its own search, no cell", p => p.TableSettled(top) is null && p.SearchesAbout([top], table: true) == 2, p => Price(p, top), floor);
        Run("... priced by your lines from 90% of its rolls (Effectiveness 10+, Item Rarity 11+)", p => Near(p.TableSettled(top)?.Ex, 0.7) && p.TableSettled(top)!.Said.Contains("Item Rarity roll of 12 is 90% or more")
            && p.TableSettled(top)!.Said.Contains("your 2 lines, each from 90% of its roll") && string.Join(",", topT.Lines.Select(l => l.Value)) == "10,11", p => Price(p, top),
            floor, Made(topT.Ask(topT.Lines, exact: true), Many(0.7)));
        var plain = Item(e, Tablet("Ritual Tablet", 10, ["Map has 99(70-100)% increased chance to contain Rogue Exiles"]));
        Run("a tablet with none of his lines: the cheapest of its kind", p => Near(p.TableSettled(plain)?.Ex, 0.3) && p.TableSettled(plain)!.Said.Contains("none of your lines"), p => Price(p, plain), floor);
        // The background refresh: the searches his tabs' tablets rest on (the base and rarity, the cell; not the 90% one's), the oldest again at the rolling pace.
        string Background(TabletPricer p)
        {
            var used = p.UsedCells([item, other, top, plain]);
            var now = DateTime.UtcNow;
            var soon = p.BackgroundNext(used, now, DateTime.MinValue, out var pace);
            var later = p.BackgroundNext(used, now + pace, DateTime.MinValue, out _);
            var waits = p.BackgroundNext(used, now + pace, now + pace + TimeSpan.FromMinutes(1), out _);
            return $"{used.Count} used ({string.Join(" | ", used.Select(a => a.Lines.Length == 0 ? "base" : a.Lines))}); pace {pace.TotalHours:0.#} h; now {(soon is null ? "none" : "one")}, "
                 + $"a pace later {(later is null ? "none" : later.Lines.Length == 0 ? "the base" : "the cell")}, before its time {(waits is null ? "none" : "one")}";
        }
        Run("the background refresh: 2 used, none now, the oldest a pace later, none before its time", p => Background(p).StartsWith("2 used") && Background(p).EndsWith("pace 6 h; now none, a pace later the base, before its time none")
            || Background(p).StartsWith("2 used") && Background(p).Contains("pace 6 h; now none, a pace later") && Background(p).EndsWith("before its time none"), Background, floor, cellAll);
        if (kept is null) File.Delete(file); else File.WriteAllText(file, kept);
    }

    static void Asks(Engine e)
    {
        Say("notes", AskingPrices.InNote("~b/o 14 divine") is { Amount: 14, Currency: "divine" } && AskingPrices.InNote("~price 1/2 divine") is { Amount: 0.5 } && AskingPrices.InNote("~b/o 2.5 chaos") is { Amount: 2.5, Currency: "chaos" }
            && AskingPrices.InNote("sell me") is null && AskingPrices.InNote(null) is null, "b/o, price, a fraction, none");
        var copied = Item(e, Tablet("Breach Tablet", 10, Good, note: "~b/o 14 divine"));
        Say("a copy's note", copied.Note == "~b/o 14 divine", copied.Note ?? "none");
        var divine = e.Rates.DivineEx;
        PricedItem Shop(double ask, PriceResult? price) => new() { Listing = new Listing { Item = copied, Price = new Price(ask, "divine", "~b/o") }, Price = price };
        PriceResult Worth(double ex, double? under = null, bool atLeast = false) => new("tablet", ex * divine, 9, "") { Undercut = under * divine, AtLeast = atLeast };
        void Is(string what, Asking a, AskVerdict v) => Say($"an asking price: {what}", a.Verdict == v, $"{a.Verdict}: {a.Said}{(a.To is { } to ? $" -> {e.Format(to)}" : "")}");
        Is("14 for one worth 15 (14.25 to undercut)", AskingPrices.Of(Shop(14, Worth(15, 14.25)), e), AskVerdict.Right);
        Is("12 for it", AskingPrices.Of(Shop(12, Worth(15, 14.25)), e), AskVerdict.Right);
        Is("10 for it", AskingPrices.Of(Shop(10, Worth(15, 14.25)), e), AskVerdict.TooLow);
        Is("18 for it", AskingPrices.Of(Shop(18, Worth(15, 14.25)), e), AskVerdict.Right);
        Is("20 for it", AskingPrices.Of(Shop(20, Worth(15, 14.25)), e), AskVerdict.TooHigh);
        Is("20 for one worth at least 15", AskingPrices.Of(Shop(20, Worth(15, 14.25, true)), e), AskVerdict.NotCompared);
        Is("10 for one worth at least 15", AskingPrices.Of(Shop(10, Worth(15, 14.25, true)), e), AskVerdict.TooLow);
        Is("nothing notable", AskingPrices.Of(Shop(10, new PriceResult("skipped", null, 0, "nothing notable")), e), AskVerdict.NotCompared);
        Is("no asking price", AskingPrices.Of(new PricedItem { Listing = new Listing { Item = copied }, Price = Worth(15) }, e), AskVerdict.NoAsk);

        // His own listings give the prices the copies did not.
        Listing L(string tab, int x, int y, string name, double? divines) => new() { StashName = tab, X = x, Y = y, Item = Item(e, Copy(name, 15, 40, 0, 0)), Price = divines is { } d ? new Price(d, "divine", "~b/o") : null };
        StashTab Tab(string name, params Listing[] items) { var t = new StashTab { Name = name, Page = PageKind.Shop }; t.Items.AddRange(items.Select(i => new PricedItem { Listing = i })); return t; }
        var shop = Tab("Shop", L("Shop", 0, 0, "A", null), L("Shop", 1, 0, "B", null), L("Shop", 2, 0, "C", null), L("Shop", 3, 0, "D", null));
        var need = AskingPrices.NeedsOwnListings(shop);
        var took = AskingPrices.Take(shop, [Tab("3", L("3", 0, 0, "A", 1), L("3", 1, 0, "B", 2), L("3", 5, 5, "C", 3)), Tab("4", L("4", 0, 0, "A", 9), L("4", 7, 7, "E", 9))]);
        Say("prices from his own listings, by place, then by name", need && took == 3 && shop.Items.Select(i => i.Listing.Price?.Amount).SequenceEqual([1, 2, 3, null]), $"{took} of 4: {string.Join(", ", shop.Items.Select(i => i.Listing.Price?.Amount.ToString() ?? "-"))}");
    }

    /// <summary>A tab of his shop read again: the items there before keep their prices, whatever they ask now; a new one has none.</summary>
    static void ShopAgain(Engine e)
    {
        Listing L(int x, string name, double ask) => new() { StashName = "Shop", X = x, Y = 0, Item = Item(e, Copy(name, 15, 40, 0, 0)), Price = new Price(ask, "chaos", "~b/o") };
        StashTab Read(params Listing[] items) { var t = new StashTab { Name = "Shop", Page = PageKind.Shop }; t.Items.AddRange(items.Select(i => new PricedItem { Listing = i })); return t; }
        var (tabs, first) = WaystonePage.Put([], Read(L(0, "A", 5), L(1, "B", 6), L(2, "C", 7), L(3, "D", 8)));
        foreach (var i in first.Items) i.Price = new PriceResult(i.Listing.X == 3 ? "error" : "similar", i.Listing.X == 3 ? null : 100 + i.Listing.X, 5, "");
        var (after, again) = WaystonePage.Put(tabs, Read(L(0, "A", 9), L(5, "C", 7), L(3, "D", 8), L(1, "New", 4)));
        Say("a shop tab read again", after.Count == 1 && again.Items.Select(i => i.Price?.Ex).SequenceEqual([100, 102, null, null]) && again.Items[0].Listing.Price?.Amount == 9
            && again.Items[0].PricedAt == first.Items[0].PricedAt && again.Items[2].Price is null, string.Join(", ", again.Items.Select(i => $"{i.Listing.Item.Name} {i.Price?.Ex?.ToString() ?? "no price"}")));
    }

    /// <summary>The shop's read: an item of 2 x 3 slots is copied once, one of unknown size too, and the plainly empty slots are passed by.</summary>
    static void ShopSweep(Engine e)
    {
        var page = new Dictionary<(int, int), string>();
        void Put(int x, int y, int w, int h, string text) { for (var r = y; r < y + h; r++) for (var c = x; c < x + w; c++) page[(c, r)] = text; }
        string Ring(string name) => $"Item Class: Rings\r\nRarity: Rare\r\n{name}\r\nRuby Ring\r\n--------\r\nItem Level: 80\r\n";
        var armour = e.Names.SizeOf("Rusted Cuirass") is (2, 3) ? "Rusted Cuirass" : "Vaal Cuirass";
        Say("sizes", e.Names.SizeOf(armour) is (2, 3) && e.Names.SizeOf("Ruby Ring") is (1, 1), $"{armour} {e.Names.SizeOf(armour)}, Ruby Ring {e.Names.SizeOf("Ruby Ring")}");
        Put(0, 0, 2, 3, $"Item Class: Body Armours\r\nRarity: Rare\r\nHonour Shell\r\n{armour}\r\n--------\r\nItem Level: 80\r\n");
        Put(2, 0, 1, 1, Ring("Gale Loop"));
        Put(3, 0, 1, 1, Ring("Gale Loop")); // two alike side by side: both count
        Put(2, 1, 2, 4, "Item Class: Odd Things\r\nRarity: Rare\r\nStrange Pole\r\nNo Known Base\r\n--------\r\nItem Level: 80\r\n");
        Put(11, 11, 1, 1, Ring("Last Loop"));
        var grid = new PageGrid(34.5, 321.75, 105.225, Enumerable.Range(0, 144).Select(i => page.ContainsKey((i % 12, i / 12))).ToList()) { Empty = Enumerable.Range(0, 144).Select(i => !page.ContainsKey((i % 12, i / 12))).ToList() };
        var h = new Hands(grid, page);
        var read = WaystonePage.Sweep(grid, h, null, text => WaystonePage.SizeOf(text, e));
        Say("the shop's read", read.Copies.Select(c => (c.Column, c.Row)).SequenceEqual([(0, 0), (2, 0), (3, 0), (2, 1), (11, 11)]) && read is { Stop: PageStop.None, Missed.Count: 0 },
            $"{string.Join(" ", read.Copies.Select(c => $"{c.Column},{c.Row}"))}; {h.Moves} places of 144, {read.Took.TotalSeconds:0.0} s");
        var (tab, left) = WaystonePage.ToTab(read.Copies, e, PageKind.Shop);
        Say("the shop as a tab", tab is { Name: "Shop", ShopPage: true, Rows: 12 } && tab.Items.Count == 5 && left == 0 && tab.Items[0].Listing.Item is { W: 2, H: 3 }, $"{tab.Name}, {tab.Items.Count} items, {tab.Rows} rows, the first {tab.Items[0].Listing.Item.W} x {tab.Items[0].Listing.Item.H}");
    }

    static void ShopTabs(Engine e)
    {
        PageCopy At(int i, string text) => new(i % 12, i / 12, text);
        var breach = Enumerable.Range(0, 6).Select(i => At(i, Tablet("Breach Tablet", i == 2 ? 4 : 10, Good, name: $"Slab {i}"))).ToList();
        var (tab, left) = WaystonePage.ToTab([.. breach, At(9, Copy("A", 15, 40, 0, 0))], e, PageKind.Tablets);
        Say("tablets as a tab", tab is { Name: "Breach Tablets", TabletPage: true, Rows: 8 } && tab.Items.Count == 6 && left == 1, $"{tab.Name}, {tab.Items.Count} items, {left} other");
        Say("which page the copies are", WaystonePage.KindOf(breach, PageKind.Waystones) == PageKind.Tablets && WaystonePage.KindOf([At(0, Copy("A", 15, 40, 0, 0))], PageKind.Tablets) == PageKind.Waystones && WaystonePage.KindOf(breach, PageKind.Shop) == PageKind.Shop, "tablets, Waystones, the shop");
        var (tabs, again) = WaystonePage.Put([tab], WaystonePage.ToTab(breach, e, PageKind.Tablets).Tab);
        Say("read again: the same tab", tabs.Count == 1 && again.Name == "Breach Tablets", string.Join(", ", tabs.Select(t => t.Name)));
        var (tabs2, shop) = WaystonePage.Put(tabs, WaystonePage.ToTab(breach, e, PageKind.Shop).Tab);
        Say("the shop is never a tablet page read again", tabs2.Count == 2 && shop.ShopPage, string.Join(", ", tabs2.Select(t => t.Name)));
        // Round 80: an ordinary tab keeps its 12 rows and every item in it, and is named by what lies in it.
        var (plain, plainLeft) = WaystonePage.ToTab([.. breach, At(143, Tablet("Breach Tablet", 10, Good, name: "Corner Slab"))], e, WaystonePage.KindOf(breach, PageKind.Stash));
        var (mixed, mixedLeft) = WaystonePage.ToTab([.. breach, At(9, Copy("A", 15, 40, 0, 0))], e, PageKind.Stash);
        Say("an ordinary tab of tablets", plain is { Name: "Breach Tablets", Page: PageKind.Stash, Rows: 12, TabletPage: false } && plain.Items.Count == 7 && plainLeft == 0 && plain.Items[^1].Listing is { X: 11, Y: 11 },
            $"{plain.Name}, {plain.Page}, {plain.Rows} rows, {plain.Items.Count} items, {plainLeft} other");
        Say("an ordinary tab of several things", mixed is { Name: "Stash tab", Page: PageKind.Stash } && mixed.Items.Count == 7 && mixedLeft == 0, $"{mixed.Name}, {mixed.Items.Count} items, {mixedLeft} other");
        var (tabs3, own) = WaystonePage.Put(tabs, plain);
        Say("an ordinary tab is never a tablet page read again", tabs3.Count == 2 && own is { Page: PageKind.Stash, Name: "Breach Tablets · 2" }, string.Join(", ", tabs3.Select(t => t.Name)));

        // The watch over the shop's tabs.
        TabSight Sight(int[] filled, double pickedX, bool title = true, int[]? dim = null, int[]? covered = null)
        {
            var slots = Enumerable.Range(0, 144).Select(i => covered?.Contains(i) == true ? SlotSeen.Covered : filled.Contains(i) ? SlotSeen.Filled : SlotSeen.Empty).ToList();
            return new TabSight(PageLayout.Shop.InGame, 0, 0, slots, title ? 1 : 0, true, false, "")
            { Kind = PageKind.Shop, PickedX = pickedX, Means = Enumerable.Range(0, 144).Select(i => !filled.Contains(i) ? 4.0 : dim?.Contains(i) == true ? 30 : 60).ToList() };
        }
        StashTab Shop(string name, params int[] at) { var t = new StashTab { Name = name, Page = PageKind.Shop }; t.Items.AddRange(at.Select(i => new PricedItem { Listing = new Listing { X = i % 12, Y = i / 12, Item = new TradeItem() } })); return t; }
        string On(TabState s) => $"{(s.Open ? "open" : "closed")}, {s.Known?.Tab.Name ?? "not read"}, marks {string.Join(" ", Enumerable.Range(0, s.Shown.Count).Where(i => s.Shown[i]))}, {s.Unread} unread";
        void Is(string what, TabState s, string expect) => Say($"the shop's watch: {what}", On(s) == expect, On(s));
        var watch = new WaystoneTabWatch();
        int[] one = [0, 1, 2, 3, 12, 13], two = [0, 1, 2, 5, 6, 7, 8, 9];
        Is("a tab with no title is not the shop", watch.See(Sight(one, 280, title: false)), "closed, not read, marks , 0 unread");
        Is("it comes up", watch.See(Sight(one, 280)), "open, not read, marks , 0 unread");
        watch.AddShop(Shop("one", one), Sight(one, 280));
        Is("read", watch.See(Sight(one, 280)), "open, one, marks 0 1 2 3 12 13, 0 unread");
        Is("an item's box over two", watch.See(Sight(one, 280, dim: [2, 3])), "open, one, marks 0 1 12 13, 0 unread");
        Is("another tab, the first look", watch.See(Sight(two, 400)), "open, not read, marks , 0 unread");
        Is("another tab, not read", watch.See(Sight(two, 400)), "open, not read, marks , 0 unread");
        watch.AddShop(Shop("two", two), Sight(two, 400));
        Is("read too", watch.See(Sight(two, 400)), "open, two, marks 0 1 2 5 6 7 8 9, 0 unread");
        watch.See(Sight(one, 280));
        Is("the first again", watch.See(Sight(one, 280)), "open, one, marks 0 1 2 3 12 13, 0 unread");
        watch.See(Sight([0, 1, 2, 3, 12], 280));
        Is("one sold", watch.See(Sight([0, 1, 2, 3, 12], 280)), "open, one, marks 0 1 2 3 12, 0 unread");
        Is("the Waystones tab comes up", watch.See(new TabSight(TabPlace.InGame, 15, 1, Enumerable.Repeat(SlotSeen.Filled, 96).ToList(), 16, true, true, "")), "open, not read, marks , 0 unread");

        // Round 82: an ordinary tab, read, is known again as a tab of his shop is - and never for a tab of his shop with the same slots, or the other way.
        TabSight Ordinary(int[] filled, double pickedX) => Sight(filled, pickedX) with { Kind = PageKind.Stash };
        StashTab Plain(string name, params int[] at) { var t = new StashTab { Name = name, Page = PageKind.Stash }; t.Items.AddRange(at.Select(i => new PricedItem { Listing = new Listing { X = i % 12, Y = i / 12, Item = new TradeItem() } })); return t; }
        void Ord(string what, TabState s, string expect) => Say($"the ordinary tab's watch: {what}", On(s) == expect, On(s));
        var ow = new WaystoneTabWatch();
        Ord("it comes up", ow.See(Ordinary(one, 280)), "open, not read, marks , 0 unread");
        ow.AddShop(Plain("Tablets", one), Ordinary(one, 280));
        Ord("read", ow.See(Ordinary(one, 280)), "open, Tablets, marks 0 1 2 3 12 13, 0 unread");
        Ord("a tab of his shop with the same slots is not it", ow.See(Sight(one, 280)), "open, not read, marks , 0 unread");
        Ord("the ordinary tab again", ow.See(Ordinary(one, 280)), "open, Tablets, marks 0 1 2 3 12 13, 0 unread");
        Ord("another ordinary tab beside it", ow.See(Ordinary(two, 400)), "open, not read, marks , 0 unread");
        var at280 = ow.See(Ordinary(one, 280));
        at280 = ow.See(Ordinary(one, 280));
        ow.Dismiss(at280);
        var shopThere = ow.See(Sight(one, 280));
        Say("the ordinary tab's watch: put away there, and not on his shop's tab at its place", ow.Dismissed(ow.See(Ordinary(one, 280))) && !ow.Dismissed(shopThere), "");
        watch.AddShop(Plain("Dump", two), Ordinary(two, 400));
        watch.See(Sight(two, 400));
        Is("his shop's tab two is not the ordinary tab read with its slots", watch.See(Sight(two, 400)), "open, two, marks 0 1 2 5 6 7 8 9, 0 unread");
    }

    /// <summary>Round 82: the Stash tabs page's price brackets (PriceBrackets, stash-brackets-edges), at his notable price of 22.2 chaos and in divines.</summary>
    static void Brackets()
    {
        const double chaos = 15.3; // exalts in a chaos orb, about as on 12-19
        var edges = PriceBrackets.Edges(22.2 * chaos, chaos);
        string In(IEnumerable<double> x, double unit) => string.Join(", ", x.Select(v => Math.Round(v / unit, 6).ToString(CultureInfo.InvariantCulture)));
        // Round 94 (stash-brackets-down-to-3): two more edges under 10 chaos, at 5 and 3 chaos.
        Say("the price brackets at his 22.2 chaos: 100, 50, 20, 10, 5 and 3 chaos", In(edges, chaos) == "100, 50, 20, 10, 5, 3, 0", In(edges, chaos));
        var prices = new[] { 108, 50, 43.1, 20, 12.5, 9.9, 5, 4.2, 3, 2.9 };
        Say("prices put in their brackets (108, 50, 43.1, 20, 12.5, 9.9, 5, 4.2, 3 and 2.9 chaos)", prices.Select(c => PriceBrackets.Of(edges, c * chaos)).SequenceEqual([0, 1, 2, 2, 3, 4, 4, 5, 5, 6]),
            string.Join(" ", prices.Select(c => PriceBrackets.Of(edges, c * chaos))));
        // Round 110 (stash-brackets-last-rounds-down): the last edge rounds down, so 0.15 divine is a 0.1 divine edge, and at his 26.4 chaos (12-23) 3.96 is 3.
        Say("at a notable price of 1 divine: 5, 2, 1, 0.5, 0.2 and 0.1 divine (0.15 rounds down to 0.1)", In(PriceBrackets.Edges(310, 310), 310) == "5, 2, 1, 0.5, 0.2, 0.1, 0", In(PriceBrackets.Edges(310, 310), 310));
        Say("at his 26.4 chaos (1 divine, 12-23): 100, 50, 20, 10, 5 and 3 chaos (0.15 of it, 3.96, rounds down to 3)", In(PriceBrackets.Edges(26.4 * chaos, chaos), chaos) == "100, 50, 20, 10, 5, 3, 0", In(PriceBrackets.Edges(26.4 * chaos, chaos), chaos));
        Say("in exalts at 150 ex: 1000, 300 rounds to 200, 150 to 200 (one bracket fewer), 75 to 100, 37.5 to 50, 22.5 to 20", In(PriceBrackets.Edges(150, 1), 1) == "1000, 200, 100, 50, 20, 0", In(PriceBrackets.Edges(150, 1), 1));
        Say("no notable price: one bracket", PriceBrackets.Edges(0, chaos).SequenceEqual([0.0]), In(PriceBrackets.Edges(0, chaos), chaos));
    }

    /// <summary>The three pages told from each other on his pictures, each put where it is in the game, at several sizes.</summary>
    static void Pictures(string[] args)
    {
        GrayImage Read(int i) => new(File.ReadAllBytes(args[i]), int.Parse(args[i + 1], CultureInfo.InvariantCulture), int.Parse(args[i + 2], CultureInfo.InvariantCulture));
        GrayImage Game(int i, int dx, int dy) { var g = Read(i); return Moved(Cut(g, 0, 0, Math.Min(g.Width, 893), g.Height), dx, dy); }
        var pages = new (PageKind Kind, GrayImage Picture, int Filled)[] { (PageKind.Waystones, Game(0, 5, 0), 88), (PageKind.Tablets, Game(3, 13, 57), -1), (PageKind.Shop, Game(6, 3, 4), -1) };
        static string Words(TabSight? t) => t is null ? "not there" : $"{(t.Header ? "IT IS" : "not")} {t.Kind}; {t.Said}; button {(t.ButtonFree ? "free" : "COVERED")}, step {(t.StepFree ? "free" : "covered")}";
        TabSight? See(GrayImage g, PageKind kind, int gameHeight)
        {
            var l = PageLayout.Of(kind);
            var r = WaystoneTabEye.Region(l.InGame, gameHeight, l, Math.Max(l.Play.X, l.Play.Y));
            return WaystoneTabEye.Look(Cut(g, r.X, r.Y, r.W, r.H), r.X, r.Y, l.InGame, gameHeight, l, l.Play);
        }
        foreach (var (kind, picture, filled) in pages)
        {
            foreach (var by in new[] { 1.0, 1.5, 0.75, 1600.0 / 1440 })
            {
                var height = (int)Math.Round(1440 * by);
                var g = picture.Scaled(by);
                var t = See(g, kind, height);
                Say($"{kind}, {height} high", t is { Header: true, ButtonFree: true } && (filled < 0 || t.Slots.Count(s => s == SlotSeen.Filled) == filled), Words(t));
                foreach (var other in PageLayout.All.Where(l => l.Kind != kind))
                {
                    var no = See(g, other.Kind, height);
                    Say($"{kind} is not taken for {other.Kind}, {height} high", no is not { Header: true }, Words(no));
                }
                // The read's own look: the whole left part of the screen, with no word of which page it is, then with one.
                var open = PageFinder.Find(g, height);
                Say($"{kind}, {height} high: the read finds it", open.Kind == kind && open.Grid is { } og && og.Rows == PageLayout.Of(kind).Rows && Math.Abs(og.X - t!.Place.X * height / 1440) < 2
                    && Math.Abs(og.Y - t.Place.Y * height / 1440) < 2, $"{open.Kind}, {open.Grid?.Filled.Count(f => f)} filled, {open.Grid?.Empty?.Count(x => x) ?? 0} plainly empty");
                // Round 87: every page passes its plainly empty slots by (the Waystone page too), and never one that seems filled.
                Say($"{kind}, {height} high: the read passes by only plainly empty slots", open.Grid is { Empty: { } pe } pg && pe.Count(x => x) > 0
                    && Enumerable.Range(0, pe.Count).All(i => !(pe[i] && pg.Filled[i])) && (filled < 0 || pe.Count(x => x) >= pg.Filled.Count - filled - 2),
                    $"{open.Grid?.Empty?.Count(x => x) ?? 0} of {open.Grid?.Filled.Count ?? 0} passed by, {open.Grid?.Filled.Count(f => f) ?? 0} seem filled");
                Say($"{kind}, {height} high: the read sees what is picked above the grid", open.Sight is { Header: true } os && os.Tier == t!.Tier && os.Page == t.Page && os.Slots.SequenceEqual(t.Slots), open.Sight?.Said ?? "no look");
                Say($"{kind}, {height} high: the read asked for the shop", PageFinder.Find(g, height, PageKind.Shop).Grid is not null == (kind == PageKind.Shop), "");
                var strips = new[] { false, true }.Select(lower =>
                {
                    var s = WaystoneTabEye.AnyStrip(height, lower);
                    var strip = Cut(g, s.X, s.Y, s.W, s.H);
                    var l = PageLayout.Of(kind);
                    return $"{(WaystoneTabEye.MayBeOpen(strip, s.X, s.Y, PageLayout.Waystones.InGame, height, 8, 7) ? "64.6" : "-")}/{(WaystoneTabEye.MayBeOpen(strip, s.X, s.Y, PageLayout.Shop.InGame, height, 4, 7) ? "70.15" : "-")}";
                }).ToList();
                Say($"{kind}'s strips, {height} high", strips.Any(s => kind == PageKind.Shop ? s.EndsWith("70.15") : s.StartsWith("64.6")), string.Join(", ", strips));
            }
        }
        Say("no page on a noisy picture", PageFinder.Find(Noise(893, 1440), 1440).Grid is null, PageFinder.Find(Noise(893, 1440), 1440).Said);
        var shop = pages[2].Picture;
        var title = WaystoneTabEye.TitleRegion(PageLayout.Shop.InGame, 1440, 7, 14);
        bool Title(GrayImage g) => WaystoneTabEye.TitleSeen(Cut(g, title.X, title.Y, title.W, title.H), title.X, title.Y, PageLayout.Shop.InGame, 1440, 7, 14);
        Say("the title alone", Title(shop) && !Title(pages[0].Picture) && !Title(pages[1].Picture) && !Title(Noise(893, 1440)), $"{Title(shop)}, {Title(pages[0].Picture)}, {Title(pages[1].Picture)}");
        Stash(shop, See(shop, PageKind.Shop, 1440)!);
        // An item's box over a part of the shop; the overlay's marks and button drawn on it.
        var seen = See(shop, PageKind.Shop, 1440)!;
        Console.WriteLine($"     the shop's filled slots: {string.Join(" ", Enumerable.Range(0, 12).Select(r => new string(Enumerable.Range(0, 12).Select(c => seen.Slots[r * 12 + c] == SlotSeen.Filled ? '#' : seen.Slots[r * 12 + c] == SlotSeen.Covered ? '?' : '.').ToArray())))}");
        var tablets = See(pages[1].Picture, PageKind.Tablets, 1440)!;
        Console.WriteLine($"     the tablets' filled slots: {string.Join(" ", Enumerable.Range(0, 8).Select(r => new string(Enumerable.Range(0, 12).Select(c => tablets.Slots[r * 12 + c] == SlotSeen.Filled ? '#' : tablets.Slots[r * 12 + c] == SlotSeen.Covered ? '?' : '.').ToArray())))}");
        var boxed = See(Changed(shop, (x, y, v) => x is >= 400 and < 800 && y is >= 300 and < 700 ? (byte)(10 + (x / 9 + y / 7) % 3) : v), PageKind.Shop, 1440);
        Say("an item's box over the shop's middle", boxed is { Header: true } && boxed.Slots[0] == seen.Slots[0], Words(boxed));
        foreach (var layout in new[] { PageLayout.Tablets, PageLayout.Shop })
        {
            var g = pages[layout.Kind == PageKind.Shop ? 2 : 1].Picture;
            var at = See(g, layout.Kind, 1440)!.Place;
            var inset = WaystoneTabEye.RingInset(1440);
            var drawn = Changed(g, (x, y, v) =>
            {
                double u = x + 0.5 - at.X, w = y + 0.5 - at.Y;
                foreach (var b in new[] { layout.Button, layout.Step ?? layout.Button })
                    if (u >= b.X && u < b.X + b.W && w >= b.Y && w < b.Y + b.H) return (byte)((x + y) % 9 == 0 ? 220 : 20);
                if (u < 0 || w < 0 || u >= 12 * at.Pitch || w >= layout.Rows * at.Pitch) return v;
                double a = u % at.Pitch, c = w % at.Pitch, edge = Math.Min(Math.Min(a, at.Pitch - a), Math.Min(c, at.Pitch - c));
                if (edge >= inset && edge < inset + 3) return 210;
                return c > at.Pitch - inset - 18 && c < at.Pitch - inset - 3 && a > 12 && a < 52 ? (byte)(x % 3 == 0 ? 200 : 14) : v;
            });
            var mine = See(drawn, layout.Kind, 1440);
            var plain = See(g, layout.Kind, 1440)!;
            Say($"{layout.Kind} with the overlay's rings and button on it", mine is { Header: true, ButtonFree: true } && (layout.Step is null || mine.StepFree) && mine.Slots.SequenceEqual(plain.Slots) && Math.Abs(mine.Place.X - at.X) < 1 && Math.Abs(mine.Place.Y - at.Y) < 1, Words(mine));
        }
    }

    /// <summary>
    /// Round 80: an ordinary stash tab, made from his shop's picture - its title taken out, and its grid moved to where his tab of tablets lay on 12-19 (about 13 dots
    /// lower: his log's "grid at 22.4, 227.3"), then further up and down - found at each size, never for the game's own buttons; and a quad tab (the same with lines
    /// through the middle of its slots), never read. Not his tab's own picture: none was taken.
    /// </summary>
    static void Stash(GrayImage shop, TabSight seen)
    {
        var at = seen.Place;
        var filled = seen.Slots.Count(s => s == SlotSeen.Filled);
        foreach (var dy in new[] { 13, 60, -50 })
        {
            var plain = Moved(Changed(shop, (x, y, v) => x is >= 330 and < 580 && y is >= 50 and < 140 ? (byte)6 : v), 0, dy);
            foreach (var by in new[] { 1.0, 1.5, 0.75, 1600.0 / 1440 })
            {
                var height = (int)Math.Round(1440 * by);
                var g = plain.Scaled(by);
                var s = height / 1440.0;
                var found = PageFinder.Find(g, height);
                Say($"an ordinary tab {dy:+0;-0} dots from the shop's place, {height} high", found is { Kind: PageKind.Stash, Grid: { Rows: 12 } og } && Math.Abs(og.X - at.X * s) < 2
                    && Math.Abs(og.Y - (at.Y + dy) * s) < 2 && og.Filled.Count(f => f) == filled && og.Empty is { } empty && empty.Count(x => x) >= 144 - filled - 2,
                    $"{found.Kind}, {found.Grid?.Filled.Count(f => f)} filled (the shop's look {filled}), {found.Grid?.Empty?.Count(x => x)} plainly empty; {found.Said}");
                Say($"an ordinary tab {dy:+0;-0}, {height} high: not for the buttons of the other pages", new[] { PageKind.Waystones, PageKind.Tablets, PageKind.Shop }.All(k => PageFinder.Find(g, height, k).Grid is null), "");
                // Round 82: the button over an ordinary tab in the game asks for it; the overlay's own first look finds it where his lay (13 lower), elsewhere once read.
                var asked = PageFinder.Find(g, height, PageKind.Stash);
                Say($"an ordinary tab {dy:+0;-0}, {height} high: its own button in the game", asked is { Kind: PageKind.Stash, Grid: { Rows: 12 } ag, Sight: { Kind: PageKind.Stash } } && Math.Abs(ag.Y - (at.Y + dy) * s) < 2, asked.Said);
                var l = PageLayout.Stash;
                var (place, play) = dy == 13 ? (l.InGame, l.Play) : (asked.Sight?.Place ?? l.InGame, (4.0, 4.0));
                var r = WaystoneTabEye.Region(place, height, l, Math.Max(play.Item1, play.Item2));
                // His picture of the shop is cut a few dots right of and under its grid; the game's screen goes on there, so the look's region is given dark dots.
                int padW = (int)(60 * s), padH = (int)(120 * s);
                var wide = new byte[(g.Width + padW) * (g.Height + padH)];
                for (var y = 0; y < g.Height; y++) Array.Copy(g.Pixels, y * g.Width, wide, y * (g.Width + padW), g.Width);
                var tall = new GrayImage(wide, g.Width + padW, g.Height + padH);
                var look = r.X >= 0 && r.Y >= 0 && r.X + r.W <= tall.Width && r.Y + r.H <= tall.Height ? WaystoneTabEye.Look(Cut(tall, r.X, r.Y, r.W, r.H), r.X, r.Y, place, height, l, play) : null;
                var tr = WaystoneTabEye.TitleRegion(PageLayout.Shop.InGame, height, 7, 14);
                var titled = WaystoneTabEye.TitleSeen(Cut(g, tr.X, tr.Y, tr.W, tr.H), tr.X, tr.Y, PageLayout.Shop.InGame, height, 7, 14);
                Say($"an ordinary tab {dy:+0;-0}, {height} high: the overlay sees it ({(dy == 13 ? "its first look" : "where the read found it")}), no title over it", look is { Kind: PageKind.Stash, Header: true, Box: false, ButtonFree: true }
                    && Math.Abs(look.Place.Y - (at.Y + dy)) < 1.5 && Math.Abs(look.Place.X - at.X) < 1.5 && look.Slots.Count(x => x == SlotSeen.Filled) == filled && !titled, $"{look?.Said ?? "not there"}; title {(titled ? "SEEN" : "not seen")}; region {r}, picture {tall.Width} x {tall.Height}");
            }
            var quad = Changed(plain, (x, y, v) =>
            {
                double u = x + 0.5 - at.X, w = y + 0.5 - (at.Y + dy), half = at.Pitch / 2;
                if (u < 2 || w < 2 || u >= 12 * at.Pitch - 2 || w >= 12 * at.Pitch - 2) return v;
                return Math.Abs(u % at.Pitch - half) < 0.75 || Math.Abs(w % at.Pitch - half) < 0.75 ? Math.Max(v, (byte)150) : v;
            });
            var q = PageFinder.Find(quad, 1440);
            Say($"a quad tab {dy:+0;-0} dots from the shop's place is not read", q.Grid is null && q.Said.EndsWith(WaystonePage.QuadWords, StringComparison.Ordinal), q.Said);
        }
    }

    public static async Task<int> PriceTablets(Engine e, string file, int pace = 12)
    {
        if (!OnCopy()) return 1;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var copies = doc.RootElement.EnumerateArray().Select((x, i) => new PageCopy(i % 12, i / 12, x.GetProperty("text").GetString() ?? "")).ToList();
        var (tab, left) = WaystonePage.ToTab(copies, e, PageKind.Tablets);
        Console.WriteLine($"{tab.Name}: {tab.Items.Count} tablets, {left} other; about {e.Tablets.SearchesAbout(tab.Items.Select(i => i.Listing.Item))} searches");
        int Used() => e.Guard.Status().Where(p => p.Policy == Policies.Search).SelectMany(p => p.Rules).MaxBy(r => r.PeriodSec)?.Used ?? 0;
        var from = DateTime.UtcNow;
        var first = Used();
        foreach (var i in tab.Items)
        {
            var before = Used();
            i.Price = await e.Pricer.PriceAsync(i.Listing.Item);
            Console.WriteLine($"{(DateTime.UtcNow - from).TotalSeconds,5:0} s  {Used() - before} searches  {e.Format(i.Price.Ex)}{(i.Price.AtLeast ? " at least" : "")} (undercut {e.Format(i.Price.Undercut)})  {string.Join("; ", TabletItem.Of(i.Listing.Item)!.Lines.Select(l => l.Text))}\n         {i.Price.Detail}");
            await Task.Delay(TimeSpan.FromSeconds(pace * Math.Max(0, Used() - before)));
        }
        Console.WriteLine($"{Used() - first} searches for {tab.Items.Count} tablets; the page {e.Format(tab.TotalEx)}");
        return 0;
    }
}
