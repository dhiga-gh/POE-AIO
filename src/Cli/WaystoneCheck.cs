using System.Globalization;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

/// <summary>
/// waystones-check (round 60): the Waystone pricer without a trade request, the mouse, the clipboard or the game: a copy's numbers and their groups, the
/// searches as they would be sent, prices between two others, the page's grid found on a picture (and not on others), the read of a page with a made-up
/// mouse, clipboard and game, and the tabs it makes. It writes data/waystone-prices.json, so it runs only on a copy of the data folder (POE2PT_DATA set).
///   waystones-check [picture.gray width height gameHeight]   picture.gray: one byte a dot, row after row
/// waystones-price page.json: a page of copies ([{"column", "row", "text"}]) priced with real trade searches, on a copy of the data folder.
/// </summary>
static partial class WaystoneCheck
{
    static int _bad;
    static void Say(string what, bool ok, string got) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {got}"); if (!ok) _bad++; }

    static bool OnCopy()
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is { Length: > 0 }) return true;
        Console.WriteLine("POE2PT_DATA is not set: this check writes files, so it runs on a copy of the data folder only.");
        return false;
    }

    static string Copy(string name, int tier, int rarity, int effectiveness, int itemRarity, string kind = "Rare") =>
        string.Join("\r\n", new[]
        {
            "Item Class: Waystones", $"Rarity: {kind}", kind == "Rare" ? name : "", $"Waystone (Tier {tier})", "--------", "Revives Available: 2 (augmented)", "Pack Size: +9% (augmented)",
            itemRarity > 0 ? $"Item Rarity: +{itemRarity}% (augmented)" : "", rarity > 0 ? $"Monster Rarity: +{rarity}% (augmented)" : "",
            effectiveness > 0 ? $"Monster Effectiveness: +{effectiveness}% (augmented)" : "", "Waystone Drop Chance: +60% (augmented)", "--------", "Item Level: 80", "--------",
            "Rare Monsters have 48% more chance of Monster Modifiers", "Monsters deal 19% of Damage as Extra Chaos", "--------",
            "Can be used in a Map Device, allowing you to enter a Map. Waystones can only be used once.",
        }.Where(l => l.Length > 0));

    static TradeItem Item(Engine e, string copy) => CopiedItemReader.ToTradeItem(CopiedItemParser.Parse(copy)!, e).Item;

    public static int Run(Engine e, string[] args)
    {
        if (!OnCopy()) return 1;
        Numbers(e);
        Between(e);
        ByItsOwnNumbers(e);
        Finder(args);
        Eye(args);
        Watch();
        Sweeps();
        Tabs(e);
        Console.WriteLine(_bad == 0 ? "ALL OK" : $"{_bad} FAILED");
        return _bad == 0 ? 0 : 1;
    }

    // ---------- a copy's numbers, groups, searches ----------

    static void Numbers(Engine e)
    {
        var item = Item(e, Copy("Rotting Determination", 15, 48, 16, 30));
        var stats = WaystoneStats.Of(item)!;
        Say("a copy's numbers", stats == new WaystoneStats(15, 48, 16, 30, 9), stats.ToString());
        var group = WaystoneGroup.Of(stats);
        Say("its group", group == new WaystoneGroup(15, 40, 0, 30) && group.Words == "Monster Rarity 40+, Item Rarity 30+", group.Words);
        Say("none of the three", WaystoneGroup.Of(WaystoneStats.Of(Item(e, Copy("Plain", 15, 0, 0, 0)))!) == new WaystoneGroup(15, 0, 0, 0), "group 0/0/0");
        Say("30 is in, 29 is not", WaystoneGroup.Of(new WaystoneStats(15, 30, 29, 100)) == new WaystoneGroup(15, 30, 0, 80), WaystoneGroup.Of(new WaystoneStats(15, 30, 29, 100)).Words);
        Say("the picture's art path", item.BaseArt == "Art/2DItems/Maps/EndgameMaps/EndgameMap15.dds", item.BaseArt);
        Say("priced here", e.Waystones.Prices(item, PriceOptions.Default) && e.Pricer.Planned(item, PriceOptions.Default).Kind == "waystone", "a rare Waystone");
        var ring = CopiedItemParser.Parse("Item Class: Rings\r\nRarity: Rare\r\nGale Loop\r\nRuby Ring\r\n--------\r\nItem Level: 80\r\n--------\r\n+30 to maximum Life\r\n") is { } r ? CopiedItemReader.ToTradeItem(r, e).Item : null;
        Say("a ring is not", ring is not null && !e.Waystones.Prices(ring, PriceOptions.Default), "a rare ring");
        var q = e.Waystones.QueryFor(new WaystoneGroup(15, 50, 30, 0)).ToJsonString();
        Say("a group's search", q.Contains("\"map_tier\":{\"min\":15}") && q.Contains("\"map_rare_monsters\":{\"min\":50}") && q.Contains("\"map_magic_monsters\":{\"min\":30}") && !q.Contains("map_iir"), q);
        Say("the steps alone", WaystonePricer.Singles(15).Select(g => g.MonsterRarity).SequenceEqual([30, 40, 50, 60, 70, 80]), string.Join(", ", WaystonePricer.Singles(15).Select(g => g.Words)));
    }

    // ---------- prices between two others, few listed ----------

    static void Between(Engine e)
    {
        var file = Paths.Data("waystone-prices.json");
        var sellers = e.Settings.Pricing.SellersForChecks;
        WaystoneSearch Made(int rarity, int effectiveness, int itemRarity, double ex, int listed, double hoursAgo = 0, int tier = 15) =>
            new(e.Settings.League, sellers, new WaystoneGroup(tier, rarity, effectiveness, itemRarity), Enumerable.Range(0, Math.Min(10, listed)).Select(_ => ex).ToList(), listed, DateTime.UtcNow.AddHours(-hoursAgo), "check") { Seen = [] };
        var divine = e.Rates.DivineEx;
        File.WriteAllText(Paths.EnsureParent(file), JsonSerializer.Serialize(new List<WaystoneSearch>
        {
            Made(0, 0, 0, 2, 10000), Made(30, 0, 0, 2.5, 10000), Made(60, 0, 0, 20, 2000), Made(50, 0, 40, 3.5, 500), Made(70, 0, 0, 400, 250),
            Made(60, 40, 0, 500, 2), Made(60, 30, 0, 300, 130), Made(0, 40, 0, 60, 3000), Made(30, 30, 30, 900, 70, hoursAgo: 14),
        }));
        var w = new WaystonePricer(e);
        WaystoneGroup G(int a, int b, int c) => new(15, a, b, c);
        string Said(WaystonePrice? p) => p is null ? "no price" : $"{p.Ex?.ToString("0.##", CultureInfo.InvariantCulture)} ex from {p.From.Words}{(p.Above is { } a ? $", under {a.Group.Words} at {a.Ex:0.##}" : "")}";
        Say("its own search", w.Price(G(60, 0, 0)) is { Ex: 20, Above: null }, Said(w.Price(G(60, 0, 0))));
        // Round 76: a group between two near ones still shows their price on the card, but is searched (a Waystone is priced from its cell's listings).
        Say("between two near ones: the card's price, still searched", w.Price(G(40, 0, 30)) is { Ex: 2.5, Above: not null } p1 && p1.From == G(30, 0, 0) && w.SearchesAtMost([G(40, 0, 30)]) == 1, Said(w.Price(G(40, 0, 30))));
        Say("between two far ones needs a search", w.Price(G(60, 0, 30)) is null && w.SearchesAtMost([G(60, 0, 30)]) == 1, Said(w.Price(G(60, 0, 30))));
        Say("another tier has none", w.Price(new WaystoneGroup(16, 40, 0, 30)) is null, Said(w.Price(new WaystoneGroup(16, 40, 0, 30))));
        Say("few listed: the dearest lower one", w.Price(G(60, 40, 0)) is { Ex: 60 } p2 && p2.From == G(0, 40, 0), Said(w.Price(G(60, 40, 0))));
        Say("14 hours old is searched again (fresh for 13 since round 77)", !w.IsFresh(G(30, 30, 30)) && w.Price(G(30, 30, 30)) is { Ex: 900 }, Said(w.Price(G(30, 30, 30))));
        var groups = WaystonePricer.GroupsFor([new(15, 48, 0, 31), new(15, 61, 33, 0), new(15, 48, 0, 35), new(15, 0, 0, 0)]);
        // Round 73: the table's searches just under each (Monster Rarity 40+ and Item Rarity 30+ for both 48/31s), not each one's own steps.
        // Round 75: the 61/33 is under Monster Rarity 60+ with Effectiveness 26+ (the table's Effectiveness steps are 26 and 39 since then).
        // Round 76: each in the cell of its roll bands' feet - 48/31 in 48+ with Item Rarity 21+, 48/35 in 48+ with 34+, 61/33 in 60+ with Effectiveness 26+.
        Say("a page's groups", groups.Count == 10 && groups[0] == G(0, 0, 0) && groups[7] == G(60, 26, 0) && groups[8] == G(48, 0, 34) && groups[9] == G(48, 0, 21), string.Join(" / ", groups.Select(g => g.Words)));
        Console.WriteLine($"     (a divine is {divine:0.#} ex)");
        File.Delete(file);
    }

    /// <summary>Round 61: a Waystone by its own numbers, from searches at hand only (nothing is sent). Round 76: the table at the feet of the roll bands,
    /// each Waystone priced from the listings as good on its own numbers, its own search when too few are as good. Round 95: Pack Size counted (his 12-21
    /// 00:39 UTC "ok can we build the fix then for the pricing issue"), its steps 6, 13, 20 and 30.</summary>
    static void ByItsOwnNumbers(Engine e)
    {
        var file = Paths.Data("waystone-prices.json");
        var cheap = e.ThresholdEx / 10; // exalts
        var n = 0;
        WaystoneSearch Made(WaystoneGroup g, params (double Ex, int Rarity, int Effectiveness, int ItemRarity, int Pack)[] seen) =>
            new(e.Settings.League, e.Settings.Pricing.SellersForChecks, g, seen.Select(x => x.Ex).Order().ToList(), seen.Length, DateTime.UtcNow, "check")
            { Seen = seen.Select(x => new WaystoneSeen($"l{n++}", x.Ex, new WaystoneGroup(15, x.Rarity, x.Effectiveness, x.ItemRarity, x.Pack))).ToList() };
        (double, int, int, int, int)[] Many(int count, double ex, int a, int b, int c, int pack) => Enumerable.Range(0, count).Select(_ => (ex, a, b, c, pack)).ToArray();
        WaystoneGroup G(int a, int b, int c, int pack = 0) => new(15, a, b, c, pack);
        string Cells(params WaystoneStats[] s) => string.Join(" | ", s.Select(x => string.Join(" / ", WaystonePricer.CellsUnder(x).Select(g => g.Words))));
        Say("pack size counted (round 95): searched and compared", WaystonePricer.PackSizeCounted && WaystonePricer.Foot(new(15, 41, 13, 22, 22)).PackSize == 20 && WaystonePricer.Wanted(new(15, 41, 13, 22, 22)) == G(41, 13, 22, 22),
            WaystonePricer.Wanted(new(15, 41, 13, 22, 22)).Words);
        Say("the cell each falls in: its numbers at the feet of their roll bands", WaystonePricer.CellsUnder(new(15, 41, 13, 22, 22)).Single() == G(40, 13, 21, 20)
            && WaystonePricer.CellsUnder(new(15, 19, 31, 52, 0)).Single() == G(18, 26, 50) && WaystonePricer.CellsUnder(new(15, 66, 16, 24, 0)).Single() == G(66, 13, 21)
            && WaystonePricer.CellsUnder(new(15, 17, 12, 9, 8)).Single() == G(0, 0, 0, 6) && WaystonePricer.CellsUnder(new(15, 50, 0, 31, 0)).Single() == G(50, 0, 21)
            && WaystonePricer.CellsUnder(new(15, 43, 29, 23, 18)).Single() == G(40, 26, 21, 13) && WaystonePricer.CellsUnder(new(15, 59, 16, 14, 31)).Single() == G(55, 13, 10, 30),
            Cells(new(15, 41, 13, 22, 22), new(15, 19, 31, 52, 0), new(15, 66, 16, 24, 0), new(15, 17, 12, 9, 8), new(15, 50, 0, 31, 0), new(15, 43, 29, 23, 18), new(15, 59, 16, 14, 31)));
        // His Waystone of 12-18 (Monster Rarity 67, Effectiveness 29, Pack Size 7; its own search said 30 chaos): now in Monster Rarity 66+ with Effectiveness 26+.
        Say("his 67/29 Waystone: in Monster Rarity 66+ with Effectiveness 26+ (and Pack Size 6+)", WaystonePricer.CellsUnder(new(15, 67, 29, 0, 7)).Single() == G(66, 26, 0, 6), Cells(new WaystoneStats(15, 67, 29, 0, 7)));
        File.WriteAllText(Paths.EnsureParent(file), JsonSerializer.Serialize(new List<WaystoneSearch>
        {
            Made(G(0, 0, 0), Many(10, cheap * 0.1, 10, 0, 10, 5)), Made(G(40, 0, 34, 6), Many(10, cheap * 0.12, 41, 0, 35, 12)),
            Made(G(40, 26, 0), Many(6, cheap * 5, 48, 31, 0, 0).Concat(Many(4, cheap * 1, 41, 27, 0, 0)).ToArray()),
            // round 95: the same numbers with Pack Size 30 and up ask more
            Made(G(40, 26, 0, 30), Many(6, cheap * 8, 46, 31, 0, 31)),
            Made(G(60, 0, 0), Many(10, cheap * 1.2, 60, 0, 0, 0)), Made(G(66, 0, 0), Many(10, cheap * 2, 67, 0, 0, 0)),
            Made(G(67, 0, 0, 25), Many(10, cheap * 2.4, 67, 0, 0, 25)),
        }));
        var w = new WaystonePricer(e);
        string Said(WaystonePrice? p) => p is null ? "needs a search" : $"{p.Ex / cheap:0.##} x cheap{(p.AtLeast ? " at least" : "")}; {w.Result(p).Detail}";
        WaystonePrice? Of(int a, int b, int c, int pack) => w.Settled(new WaystoneStats(15, a, b, c, pack));
        bool Near(double? ex, double times) => ex is { } x && Math.Abs(x / cheap - times) < 1e-6;
        Say("from the table: the as good ones of the cell it falls in", Of(41, 0, 35, 9) is { AtLeast: false } a && Near(a.Ex, 0.12), Said(Of(41, 0, 35, 9)));
        Say("from the table: a combination's as good ones, not the cell's cheapest", Of(45, 31, 0, 0) is { AtLeast: false } b && Near(b.Ex, 5), Said(Of(45, 31, 0, 0)));
        Say("from the table: its Pack Size counts (round 95) - with Pack Size 30 the as good ones of its own cell, 8 against 5 without", Of(45, 31, 0, 30) is { AtLeast: false } b1 && Near(b1.Ex, 8), Said(Of(45, 31, 0, 30)));
        Say("from the table: Pack Size 14 falls in a cell of its own (Pack Size 13+), not searched yet: no price", Of(45, 31, 0, 14) is null, Said(Of(45, 31, 0, 14)));
        Say("from the table: none as good, at least the dearest search under it", Of(47, 32, 0, 0) is { AtLeast: true } b2 && Near(b2.Ex, 1) && w.Result(b2).AtLeast, Said(Of(47, 32, 0, 0)));
        Say("the cell it falls in not at hand: no price yet", Of(49, 0, 0, 30) is null, Said(Of(49, 0, 0, 30)));
        Say("one he checked himself: its own search (its Pack Size asked too)", Of(67, 0, 0, 25) is { } c && Near(c.Ex, 2.4) && c.Search?.Group == G(67, 0, 0, 25), Said(Of(67, 0, 0, 25)));
        var page = new WaystoneStats[] { new(15, 41, 0, 35, 9), new(15, 41, 0, 35, 9), new(15, 45, 31, 0, 0), new(15, 47, 32, 0, 0), new(15, 49, 0, 0, 30) };
        var order = w.ExactFor(page);
        var groups = WaystonePricer.GroupsFor(page);
        // Round 94 (waystone-own-when-notable-ish): the 45/31 the table prices at half his notable price is checked by its own search as well.
        Say("a page: two of their own (the 47/32, too few as good; the 45/31, at half his notable price), its cells among its groups, one cell to search", order.Count == 4 && w.ExactAbout(page) == 2
            && groups.Contains(G(40, 0, 34, 6)) && groups.Contains(G(40, 26, 0)) && groups.Contains(G(48, 0, 0, 30)) && w.SearchesAtMost(WaystonePricer.CellsFor(page)) == 1,
            $"{order.Count} different, {w.ExactAbout(page)} of their own, {w.SearchesAtMost(WaystonePricer.CellsFor(page))} cell to search; groups {string.Join(" / ", groups.Select(g => g.Words))}");
        var table = w.Table(15);
        Say("the table: the plain search, his steps alone, then the cells listings were seen in", table.Take(7).SequenceEqual(WaystonePricer.Singles(15).Prepend(G(0, 0, 0)))
            && table.Contains(G(48, 26, 0)) && table.Contains(G(40, 26, 0)) && table.Contains(G(40, 0, 34, 6)) && table.Contains(G(66, 0, 0)) && table.Contains(G(0, 0, 10))
            && table.Contains(G(40, 26, 0, 30)) && table.Contains(G(66, 0, 0, 20)),
            $"{table.Count}: {string.Join(" / ", table.Select(g => g.Words))}");
        var background = w.BackgroundOrder(page);
        Say("the background: the page's searches first, then the table's", background.Take(groups.Count).SequenceEqual(groups) && background.Contains(G(48, 26, 0)) && background.Distinct().Count() == background.Count,
            $"{background.Count}: {string.Join(" / ", background.Take(12).Select(g => g.Words))} ...");
        var query = w.QueryFor(G(40, 0, 0, 20)).ToJsonString();
        Say("a table search's query", query.Contains("\"map_rare_monsters\":{\"min\":40}") && query.Contains("\"map_packsize\":{\"min\":20}") && !query.Contains("map_iir") && !query.Contains("map_magic_monsters"), query[..Math.Min(300, query.Length)]);
        // The tracer: a line a Waystone priced, in the data folder (a copy: POE2PT_DATA).
        var traced = File.Exists(WaystoneTrace.FileName) ? File.ReadAllLines(WaystoneTrace.FileName).Length : 0;
        WaystoneTrace.Write(e, null, new WaystoneStats(15, 45, 31, 0, 0), Of(45, 31, 0, 0)!, null);
        var last = File.ReadAllLines(WaystoneTrace.FileName);
        Say("the tracer writes a line", last.Length == traced + 1 && last[^1].Contains("\"how\":\"table\"") && last[^1].Contains("\"monsterRarity\":45") && last[^1].Contains("\"cell\":\"Monster Rarity 40+, Effectiveness 26+\"") && last[^1].Contains("\"packCounted\":true"),
            last.Length > 0 ? last[^1] : "none");
        // His 12-18 question: a page read again (some taken out, corrupted and put back). While the searches are fresh (7 h) a Waystone with the same
        // numbers is priced from what the first read found - the table, or its own search - with no search; one whose numbers changed is priced anew.
        // A check makes no trade-site request: a search here would fail, so a Waystone that searched shows as searched.
        File.WriteAllText(file, JsonSerializer.Serialize(new List<WaystoneSearch>
        {
            Made(G(0, 0, 0), Many(10, cheap * 0.1, 10, 0, 10, 5)), Made(G(40, 0, 34, 6), Many(10, cheap * 0.12, 41, 0, 35, 12)),
            Made(G(40, 26, 0), Many(6, cheap * 5, 48, 31, 0, 0).Concat(Many(4, cheap * 1, 41, 27, 0, 0)).ToArray()),
            Made(G(60, 0, 0), Many(10, cheap * 1.2, 60, 0, 0, 0)), Made(G(66, 0, 0), Many(10, cheap * 2, 67, 0, 0, 0)),
            Made(G(67, 0, 0, 25), Many(10, cheap * 2.4, 67, 0, 0, 25)),
            // what the first read searched: the cell the 49/0/0/30 falls in, the 47/32's own search, and his steps alone
            Made(G(48, 0, 0, 30), Many(10, cheap * 1.1, 49, 0, 0, 31)), Made(G(47, 32, 0), Many(6, cheap * 3, 47, 32, 0, 0)),
            // round 94: the 45/31's own search (its table price, half his notable price, is checked)
            Made(G(45, 31, 0), Many(6, cheap * 2.5, 45, 31, 0, 0)),
        }.Concat(WaystonePricer.Singles(15).Where(g => g != G(60, 0, 0)).Select(g => Made(g, Many(10, cheap * 0.05, g.MonsterRarity, 0, 0, 0))))));
        var again = new WaystonePricer(e);
        var reread = page.ToList(); // round 95: the 47/32 with Pack Size 14 is no longer the same as the 47/32 (below, priced anew)
        var searched = new List<string>();
        var prices = reread.Select(s =>
        {
            try { return again.PriceAsync(s, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (Exception) { searched.Add($"{s.MonsterRarity}/{s.Effectiveness}/{s.ItemRarity}/{s.PackSize}"); return null; }
        }).ToList();
        bool Is(int i, double times, bool own) => prices[i] is { AtLeast: false } p && Near(p.Ex, times) && (p.Search?.Group == WaystonePricer.Wanted(reread[i])) == own;
        Say("a page read again: the same numbers priced with no search (from the table, or the search of its own the first read made)",
            searched.Count == 0 && again.ExactAbout(reread) == 0 && again.SearchesAtMost(WaystonePricer.GroupsFor(reread)) == 0
            && Is(0, 0.12, false) && Is(1, 0.12, false) && Is(2, 2.5, true) && Is(3, 3, true) && Is(4, 1.1, false),
            searched.Count > 0 ? $"searched: {string.Join(", ", searched)}" : string.Join(" | ", prices.Select((p, i) => p is null ? "none" : $"{p.Ex / cheap:0.##} x cheap{(p.Search?.Group == WaystonePricer.Wanted(reread[i]) ? " (its own search)" : "")}")));
        // Round 77: the tracer's "table alone" leaves the Waystone's own search out (in round 76 it counted it, so it always said the same as the own search).
        var alone = again.Settled(new WaystoneStats(15, 47, 32, 0, 0), tableOnly: true, withoutOwn: true);
        var withOwn = again.Settled(new WaystoneStats(15, 47, 32, 0, 0), tableOnly: true);
        // Round 94: the 45/31's own search (above) is under the 47/32 too, so the table alone says at least what it goes for (2.5 x cheap; 1 x before).
        Say("the tracer's table alone: its own search left out", alone is { AtLeast: true } && Near(alone.Ex, 2.5) && withOwn is { AtLeast: false } && Near(withOwn.Ex, 3),
            $"alone {Said(alone)}; with its own search {Said(withOwn)}");
        Say("a page read again: one whose numbers changed (47/32 corrupted to 52/32) is priced anew", again.Settled(new WaystoneStats(15, 52, 32, 0, 0)) is null,
            Said(again.Settled(new WaystoneStats(15, 52, 32, 0, 0))));
        Say("a page read again (round 95): the 47/32 with Pack Size 14 is priced anew, not by the 47/32's own search", again.Settled(new WaystoneStats(15, 47, 32, 0, 14)) is null,
            Said(again.Settled(new WaystoneStats(15, 47, 32, 0, 14))));
        // Round 77, the rolling refresh (his T148 B, 12-18 15:16 UTC: "It's just like a rolling update over 12 hours"): a table of 7 cells, the plain search
        // and his six steps alone (their listings in cells of their own).
        var now = DateTime.UtcNow;
        WaystoneSearch Aged(WaystoneGroup g, double hours) => Made(g, Many(10, cheap * 0.2, Math.Min(60, g.MonsterRarity), 0, 0, 0)) with { AtUtc = now.AddHours(-hours) };
        void Table7(params double[] hours) => File.WriteAllText(file, JsonSerializer.Serialize(WaystonePricer.Singles(15).Prepend(G(0, 0, 0)).Select((g, i) => Aged(g, hours[i])).Where((_, i) => hours[i] >= 0).ToList()));
        Table7(11, 1, 2, 3, 4, 5, 6);
        var roll = new WaystonePricer(e);
        var r1 = roll.BackgroundNext([], now, DateTime.MinValue, out var pace, out var rolled1);
        var r2 = roll.BackgroundNext([], now, now.AddMinutes(10), out _, out var rolled2);
        Say("the rolling refresh: the oldest cell, one every 12 hours shared out over the table's cells", r1 == G(0, 0, 0) && rolled1 && Math.Abs(pace.TotalMinutes - 720.0 / 7) < 0.01
            && r2 is null && !rolled2, $"{r1?.Words ?? "none"} first, then none until its time; one every {pace.TotalMinutes:0} min for 7 cells (about 3 min for 240)");
        Table7(11, 1, -1, 3, 4, 5, 6);
        var r3 = new WaystonePricer(e).BackgroundNext([], now, now.AddMinutes(10), out _, out var rolled3);
        Say("the rolling refresh: a cell never searched goes at once", r3 == G(40, 0, 0) && !rolled3, r3?.Words ?? "none");
        Table7(11, 1, 12.5, 3, 4, 5, 6);
        var r4 = new WaystonePricer(e).BackgroundNext([new WaystoneStats(15, 41, 0, 0, 0)], now, now.AddMinutes(10), out _, out var rolled4);
        var r5 = new WaystonePricer(e).BackgroundNext([], now, now.AddMinutes(10), out _, out _);
        Say("the rolling refresh: a cell of his pages 12 hours old goes at once, the others wait their turn", r4 == G(40, 0, 0) && !rolled4 && r5 is null,
            $"{r4?.Words ?? "none"} with his page, {r5?.Words ?? "none"} without");
        if (traced == 0) File.Delete(WaystoneTrace.FileName);
        File.Delete(file);
    }

    // ---------- the grid on a picture ----------

    static void Finder(string[] args)
    {
        if (args.Length >= 4 && File.Exists(args[0]))
        {
            int width = int.Parse(args[1], CultureInfo.InvariantCulture), height = int.Parse(args[2], CultureInfo.InvariantCulture), game = int.Parse(args[3], CultureInfo.InvariantCulture);
            var picture = Cut(new GrayImage(File.ReadAllBytes(args[0]), width, height), 0, 0, (int)(game * WaystonePage.PanelWidth), height);
            void Look(string what, GrayImage g, int gameHeight, double expectX, double expectY, double expectPitch)
            {
                var from = DateTime.UtcNow;
                var look = WaystonePage.Find(g, gameHeight);
                var ok = look.Grid is { } grid && Math.Abs(grid.X - expectX) < expectPitch * 0.06 && Math.Abs(grid.Y - expectY) < expectPitch * 0.06 && Math.Abs(grid.Pitch - expectPitch) < expectPitch * 0.006
                    && grid.Filled.Count(f => f) == 88;
                Say($"his picture, {what}", ok, $"{(look.Grid is { } gr ? $"slot {gr.Pitch:0.00} at {gr.X:0.0}, {gr.Y:0.0}" : "NOT FOUND")}; {look.Said}; {(DateTime.UtcNow - from).TotalMilliseconds:0} ms");
            }
            const double X = 53, Y = 457, P = 64.75;
            Look("as it is (1440 high)", picture, game, X, Y, P);
            Look("a 2160 high game", picture.Scaled(1.5), game * 3 / 2, X * 1.5, Y * 1.5, P * 1.5);
            Look("a 1080 high game", picture.Scaled(0.75), game * 3 / 4, X * 0.75, Y * 0.75, P * 0.75);
            Look("a 1600 high game", picture.Scaled(1600.0 / 1440), 1600, X * 1600 / 1440, Y * 1600 / 1440, P * 1600 / 1440);
            Look("a 3% smaller panel", picture.Scaled(0.97), game, X * 0.97, Y * 0.97, P * 0.97);
            Look("a 3% bigger panel", picture.Scaled(1.03), game, X * 1.03, Y * 1.03, P * 1.03);
            Look("half as bright", new GrayImage(picture.Pixels.Select(v => (byte)(v * 0.6)).ToArray(), picture.Width, picture.Height), game, X, Y, P);
            // A tooltip over a part of the grid: a 420 x 300 box.
            var covered = picture.Pixels.ToArray();
            for (var y = 500; y < 700; y++) for (var x = 250; x < 560; x++) covered[y * picture.Width + x] = 12;
            var under = WaystonePage.Find(new GrayImage(covered, picture.Width, picture.Height), game);
            Console.WriteLine($"     with a box over a part of it: {(under.Grid is null ? "not found" : "found")}; {under.Said}");

            // What must NOT be taken for the page.
            void Not(string what, GrayImage g) { var look = WaystonePage.Find(g, game); Say($"not the page: {what}", look.Grid is null, look.Said); }
            Not("his picture two slots up", Moved(picture, 0, -(int)(P * 2)));
            Not("his picture two slots down", Moved(picture, 0, (int)(P * 2)));
            Not("his picture a slot to the right", Moved(picture, (int)P, 0));
            Not("his picture half a slot to the right", Moved(picture, (int)(P / 2), 0));
            Not("the right part of his picture (the game)", Cut(new GrayImage(File.ReadAllBytes(args[0]), width, height), 409, 0, 893, height));
            Not("an ordinary 12 x 12 tab", Grid(893, 1440, 22, 168, 70.2, 12, 12));
            Not("a quad tab", Grid(893, 1440, 22, 168, 35.1, 24, 24));
            Not("black", new GrayImage(new byte[893 * 1440], 893, 1440));
            Not("noise", Noise(893, 1440));
        }
        else Console.WriteLine("     (no picture given: the grid is not looked for)");
    }

    // ---------- the quick look several times a second (round 61, the overlay in the game) ----------

    static void Eye(string[] args)
    {
        if (args.Length < 4 || !File.Exists(args[0])) return;
        int width = int.Parse(args[1], CultureInfo.InvariantCulture), height = int.Parse(args[2], CultureInfo.InvariantCulture);
        var picture = Cut(new GrayImage(File.ReadAllBytes(args[0]), width, height), 0, 0, 893, height);
        var place = new TabPlace(53, 457, 64.75);
        TabSight? At(GrayImage g, int gameHeight, TabPlace? p = null, bool cut = true)
        {
            var from = p ?? place;
            var r = cut ? WaystoneTabEye.Region(from, gameHeight) : (X: 0, Y: 0, W: g.Width, H: g.Height);
            return WaystoneTabEye.Look(cut ? Cut(g, r.X, r.Y, r.W, r.H) : g, r.X, r.Y, from, gameHeight);
        }
        static string Words(TabSight? t) => t is null ? "not there" : $"{t.Said}, button {(t.ButtonFree ? "free" : "COVERED")}, step {(t.StepFree ? "free" : "COVERED")}";
        bool Whole(TabSight? t, int tier = 15, int page = 1, int filled = 88) => t is { ButtonFree: true, StepFree: true, Boxes: >= 14 } && t.Tier == tier && t.Page == page
            && t.Slots.Count(x => x == SlotSeen.Filled) == filled && t.Slots.All(x => x != SlotSeen.Covered);
        void Seen(string what, TabSight? t, bool ok) => Say($"a look: {what}", ok, Words(t));

        foreach (var (what, by) in new[] { ("as it is", 1.0), ("a 2160 high game", 1.5), ("a 1080 high game", 0.75), ("a 1600 high game", 1600.0 / 1440), ("a 1200 high game", 1200.0 / 1440) })
        {
            var g = picture.Scaled(by);
            var gameHeight = (int)Math.Round(1440 * by);
            var r = WaystoneTabEye.Region(place, gameHeight);
            var part = Cut(g, r.X, r.Y, r.W, r.H);
            WaystoneTabEye.Look(part, r.X, r.Y, place, gameHeight);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            TabSight? t = null;
            for (var i = 0; i < 20; i++) t = WaystoneTabEye.Look(part, r.X, r.Y, place, gameHeight);
            var ms = watch.Elapsed.TotalMilliseconds / 20;
            Seen($"{what}, {ms:0.0} ms", t, Whole(t));
            var strips = new[] { 1, 6 }.Select(row => WaystoneTabEye.Strip(place, gameHeight, row)).Select(s => WaystoneTabEye.MayBeOpen(Cut(g, s.X, s.Y, s.W, s.H), s.X, s.Y, place, gameHeight)).ToList();
            Say($"a strip: {what}", strips.All(x => x), string.Join(", ", strips));
        }
        Seen("3 dots from the expected place", At(picture, 1440, new TabPlace(56, 454, 64.75)), Whole(At(picture, 1440, new TabPlace(56, 454, 64.75))));
        Seen("the game's measured slot size", At(picture, 1440, new TabPlace(53, 457, 64.63)), Whole(At(picture, 1440, new TabPlace(53, 457, 64.63))));
        Seen("half as bright", At(Changed(picture, (_, _, v) => (byte)(v * 0.6)), 1440), Whole(At(Changed(picture, (_, _, v) => (byte)(v * 0.6)), 1440)));

        // Another tier or page picked: the two boxes' (numbers') pictures changed places.
        var fourteen = Swapped(picture, 540, 290, 633, 290, 82, 80);
        Seen("tier 14 picked", At(fourteen, 1440), Whole(At(fourteen, 1440), tier: 14));
        var seven = Swapped(picture, 633, 290, 633, 203, 82, 80);
        Seen("tier 7 picked", At(seven, 1440), Whole(At(seven, 1440), tier: 7));
        var three = Swapped(picture, 209, 410, 370, 410, 64, 34);
        Seen("page 3 picked", At(three, 1440), Whole(At(three, 1440), page: 3));

        // An item's own box over a part of it: no slot under it is told, the rest stays, the tab stays open.
        var box = Changed(picture, (x, y, v) => x is >= 250 and < 640 && y is >= 480 and < 760 ? (byte)(10 + (x / 9 + y / 7) % 3) : v);
        var boxed = At(box, 1440);
        Seen("an item's box over the middle", boxed, boxed is { Tier: 15, Page: 1, ButtonFree: true } && boxed.Slots[2 * 12 + 5] == SlotSeen.Covered && boxed.Slots[2 * 12 + 1] == SlotSeen.Filled
            && boxed.Slots.Count(x => x == SlotSeen.Covered) is >= 12 and <= 30 && boxed.Slots[7 * 12 + 5] == SlotSeen.Filled);
        var over = Changed(picture, (x, y, v) => x is >= 520 and < 893 && y is >= 180 and < 620 ? (byte)9 : v);
        var overs = At(over, 1440);
        Seen("an item's box over the tiers, the 5, the 6 and the button's place", overs, overs is { ButtonFree: false, StepFree: true, Page: 1, Tier: 0 });
        var first = Changed(picture, (x, y, v) => x is >= 30 and < 300 && y is >= 380 and < 620 ? (byte)9 : v);
        Seen("a box over the 1 (the picked page) and the price step's place", At(first, 1440), At(first, 1440) is { StepFree: false, ButtonFree: true, Page: 0, Tier: 15 });

        // The overlay's own drawing on the screen: a ring and a price in every slot, the button and the step in their places.
        foreach (var by in new[] { 1.0, 1.5, 0.75 })
        {
            var gameHeight = (int)(1440 * by);
            var inset = WaystoneTabEye.RingInset(gameHeight);
            GrayImage Drawn(Func<int, int, byte, byte> before) => Changed(Changed(picture, before).Scaled(by), (x, y, v) =>
            {
                double u = (x + 0.5) / by - 53, w = (y + 0.5) / by - 457;
                foreach (var b in new[] { PageLayout.Waystones.Button, PageLayout.Waystones.Step!.Value })
                    if (u >= b.X && u < b.X + b.W && w >= b.Y && w < b.Y + b.H) return (byte)((x + y) % 9 == 0 ? 220 : 20);
                if (u < 0 || w < 0 || u >= 12 * 64.75 || w >= 8 * 64.75) return v;
                double a = u % 64.75, c = w % 64.75, edge = Math.Min(Math.Min(a, 64.75 - a), Math.Min(c, 64.75 - c));
                if (edge >= inset && edge < inset + 3) return 210;
                return c > 64.75 - inset - 3 - 15 && c < 64.75 - inset - 3 && a > 12 && a < 52 ? (byte)(x % 3 == 0 ? 200 : 14) : v;
            });
            var mine = At(Drawn((_, _, v) => v), gameHeight);
            Seen($"with the overlay's rings and button on it, {gameHeight} high", mine, Whole(mine));
            // Waystones taken out from under their rings: the first two of the last row.
            var taken = At(Drawn((x, y, v) => x is >= 55 and < 180 && y is >= 914 and < 972 && Math.Abs(x - 117.75) > 3 ? (byte)4 : v), gameHeight);
            Seen($"two taken out from under their rings, {gameHeight} high", taken, Whole(taken, filled: 86) && taken!.Slots[84] == SlotSeen.Empty && taken.Slots[85] == SlotSeen.Empty);
        }

        // Not the tab.
        void Not(string what, GrayImage g, int atX = 0)
        {
            var t = At(g, 1440, cut: false);
            Seen($"not the tab: {what}", t, t is null || t.Boxes < 12);
            var strips = new[] { 1, 6 }.Select(row => WaystoneTabEye.Strip(place, 1440, row)).Count(s => s.Y + s.H <= g.Height && WaystoneTabEye.MayBeOpen(Cut(g, s.X, s.Y, s.W, s.H), s.X, s.Y, place, 1440));
            Console.WriteLine($"     its strips: {strips} of 2 look like it");
        }
        Not("his picture two slots up", Moved(picture, 0, -130));
        Not("his picture half a slot to the right", Moved(picture, 32, 0));
        Not("the right part of his picture (the game)", Cut(new GrayImage(File.ReadAllBytes(args[0]), width, height), 409, 0, 893, height));
        Not("an ordinary 12 x 12 tab", Grid(893, 1440, 22, 168, 70.2, 12, 12));
        Not("a quad tab", Grid(893, 1440, 22, 168, 35.1, 24, 24));
        Not("black", new GrayImage(new byte[893 * 1440], 893, 1440));
        Not("noise", Noise(893, 1440));
    }

    static GrayImage Changed(GrayImage g, Func<int, int, byte, byte> to)
    {
        var made = new byte[g.Pixels.Length];
        for (var y = 0; y < g.Height; y++)
            for (var x = 0; x < g.Width; x++) made[y * g.Width + x] = to(x, y, g.Pixels[y * g.Width + x]);
        return new GrayImage(made, g.Width, g.Height);
    }

    static GrayImage Swapped(GrayImage g, int ax, int ay, int bx, int by, int w, int h) => Changed(g, (x, y, v) =>
        x >= ax && x < ax + w && y >= ay && y < ay + h ? g.Pixels[(y - ay + by) * g.Width + x - ax + bx]
        : x >= bx && x < bx + w && y >= by && y < by + h ? g.Pixels[(y - by + ay) * g.Width + x - bx + ax] : v);

    /// <summary>Which read page is open and which of its Waystones are in sight, look after look.</summary>
    static void Watch()
    {
        StashTab Page(string name, params int[] slots)
        {
            var tab = new StashTab { Name = name, WaystonePage = true };
            tab.Items.AddRange(slots.Select(s => new PricedItem { Listing = new Listing { Id = $"page:{s}", StashName = name, X = s % 12, Y = s / 12, Item = new TradeItem() } }));
            return tab;
        }
        TabSight Sight(int tier, int page, int[] filled, int[]? covered = null, int boxes = 16) => new(TabPlace.InGame, tier, page,
            Enumerable.Range(0, 96).Select(i => covered?.Contains(i) == true ? SlotSeen.Covered : filled.Contains(i) ? SlotSeen.Filled : SlotSeen.Empty).ToList(), boxes, true, true, "");
        string On(TabState s) => $"{(s.Open ? "open" : "closed")}, tier {s.Tier}, page {s.Page}, {s.Known?.Tab.Name ?? "not read"}, rings {string.Join(" ", Enumerable.Range(0, s.Shown.Count).Where(i => s.Shown[i]))}, {s.Unread} unread";
        void Is(string what, TabState s, string expect) => Say($"the watch: {what}", On(s) == expect, On(s));

        var watch = new WaystoneTabWatch();
        Is("a grid with no tier boxes is not the tab", watch.See(Sight(0, 0, [1, 2], boxes: 3)), "closed, tier 0, page 0, not read, rings , 0 unread");
        Is("the tab comes up, not read", watch.See(Sight(15, 1, [0, 1, 2, 3])), "open, tier 15, page 1, not read, rings , 0 unread");
        watch.Add(15, 1, Page("one", 0, 1, 2, 3));
        Is("read", watch.See(Sight(15, 1, [0, 1, 2, 3])), "open, tier 15, page 1, one, rings 0 1 2 3, 0 unread");
        Is("an item's box over two, the tier boxes too", watch.See(Sight(0, 0, [0, 1], [2, 3], boxes: 4)), "open, tier 15, page 1, one, rings 0 1, 0 unread");
        Is("the box gone", watch.See(Sight(15, 1, [0, 1, 2, 3])), "open, tier 15, page 1, one, rings 0 1 2 3, 0 unread");
        Is("one taken out", watch.See(Sight(15, 1, [0, 1, 3])), "open, tier 15, page 1, one, rings 0 1 3, 0 unread");
        watch.See(Sight(15, 1, [0, 1, 3]));
        Is("another put in its slot, and one in an empty slot", watch.See(Sight(15, 1, [0, 1, 2, 3, 9])), "open, tier 15, page 1, one, rings 0 1 3, 2 unread");
        Is("page 2, the first look", watch.See(Sight(15, 2, [0, 1, 2, 3])), "open, tier 15, page 1, not read, rings , 0 unread");
        Is("page 2, the second", watch.See(Sight(15, 2, [0, 1, 2, 3])), "open, tier 15, page 2, not read, rings , 0 unread");
        watch.See(Sight(15, 1, [0, 1, 2, 3]));
        Is("page 1 again, the second look", watch.See(Sight(15, 1, [0, 1, 2, 3])), "open, tier 15, page 1, one, rings 0 1 3, 1 unread");
        Is("the tab closes", watch.See(null), "closed, tier 0, page 0, not read, rings , 0 unread");
        Is("and opens on the page", watch.See(Sight(15, 1, [0, 1, 3])), "open, tier 15, page 1, one, rings 0 1 3, 0 unread");
        Is("most of it gone", watch.See(Sight(15, 1, [9, 10])), "open, tier 15, page 1, not read, rings , 0 unread");

        var priced = Page("prices", 0, 1, 2, 3, 4);
        foreach (var (item, ex) in priced.Items.Zip(new double?[] { 3, 230, 3, null, 70 })) item.Price = ex is { } e ? new PriceResult("waystone", e, 1, "") : null;
        var steps = HighlightSteps.Of(priced, 200);
        Say("the price steps", steps.SequenceEqual([3, 70, 230]) && HighlightSteps.Start(steps, 200) == 2 && HighlightSteps.Start(steps, 60) == 1 && HighlightSteps.Start(steps, 900) == 2 && HighlightSteps.Start([], 5) == -1,
            $"{string.Join(", ", steps)}; from 200: {HighlightSteps.Start(steps, 200)}, from 60: {HighlightSteps.Start(steps, 60)}, from 900 (none that high): {HighlightSteps.Start(steps, 900)}");
    }

    static GrayImage Cut(GrayImage g, int x0, int y0, int w, int h)
    {
        w = Math.Min(w, g.Width - x0); h = Math.Min(h, g.Height - y0);
        var made = new byte[w * h];
        for (var y = 0; y < h; y++) Array.Copy(g.Pixels, (y + y0) * g.Width + x0, made, y * w, w);
        return new GrayImage(made, w, h);
    }

    /// <summary>The picture moved on a black one of a 1440 high game.</summary>
    static GrayImage Moved(GrayImage g, int dx, int dy)
    {
        var made = new byte[g.Width * 1440];
        for (var y = 0; y < g.Height; y++)
            for (var x = 0; x < g.Width; x++)
                if (x + dx >= 0 && x + dx < g.Width && y + dy >= 0 && y + dy < 1440) made[(y + dy) * g.Width + x + dx] = g.Pixels[y * g.Width + x];
        return new GrayImage(made, g.Width, 1440);
    }

    static GrayImage Grid(int w, int h, double x0, double y0, double pitch, int columns, int rows)
    {
        var p = new byte[w * h];
        var rnd = new Random(5);
        for (var i = 0; i < p.Length; i++) p[i] = (byte)rnd.Next(4, 9);
        for (var k = 0; k <= columns; k++) for (var y = (int)y0; y < y0 + rows * pitch && y < h; y++) p[y * w + Math.Min(w - 1, (int)(x0 + k * pitch))] = 34;
        for (var k = 0; k <= rows; k++) for (var x = (int)x0; x < x0 + columns * pitch && x < w; x++) p[Math.Min(h - 1, (int)(y0 + k * pitch)) * w + x] = 34;
        return new GrayImage(p, w, h);
    }

    static GrayImage Noise(int w, int h)
    {
        var p = new byte[w * h];
        new Random(3).NextBytes(p);
        return new GrayImage(p, w, h);
    }

    // ---------- the read, with a made-up mouse, clipboard and game ----------

    /// <summary>A made-up game: it sees the mouse on a slot HoverMs after it was put there, answers a Ctrl+C AnswerMs later with the Waystone it saw at that
    /// moment, and its clipboard's count goes up then. Time passes only in Wait.</summary>
    sealed class Hands(PageGrid grid, Dictionary<(int, int), string> page) : IPageHands
    {
        public double HoverMs = 12, AnswerMs = 50;
        public Func<int, double>? AnswerOf; // by the copy's number
        public Action<Hands>? OnWait;
        public bool Front = true, Esc;
        public int Copies, Moves;
        public (int X, int Y)? At;
        double _now, _movedAt, _last;
        (int X, int Y) _seen;
        string _clip = "before the read";
        uint _count = 7;
        readonly List<(double Due, string Text)> _coming = [];
        readonly HashSet<(int, int)> _visited = [];
        public int Visited => _visited.Count;

        public bool InFront => Front;
        public bool StopAsked => Esc;
        public (int X, int Y)? Cursor => At;
        public void MoveTo(int x, int y) { Pass(); At = (x, y); _movedAt = _now; Moves++; }
        public uint ClipboardCount { get { Pass(); return _count; } }
        public bool SendCopy()
        {
            Pass();
            Copies++;
            var seen = _now - _movedAt >= HoverMs ? At!.Value : _seen;
            _seen = seen;
            var slot = ((int)Math.Floor((seen.X - grid.X) / grid.Pitch), (int)Math.Floor((seen.Y - grid.Y) / grid.Pitch));
            _visited.Add(slot);
            // the game answers in the order it was asked
            if (page.TryGetValue(slot, out var text)) _coming.Add((_last = Math.Max(_last, _now + (AnswerOf?.Invoke(Copies) ?? AnswerMs)), text));
            return true;
        }
        public string? ClipboardText() { Pass(); return _clip; }
        public void Wait(int ms) { _now += ms; if (_now - _movedAt >= HoverMs && At is { } a) _seen = a; Pass(); OnWait?.Invoke(this); }
        public TimeSpan Now => TimeSpan.FromMilliseconds(_now);
        void Pass()
        {
            foreach (var c in _coming.Where(c => c.Due <= _now).OrderBy(c => c.Due).ToList()) { _clip = c.Text; _count++; _coming.Remove(c); }
        }
    }

    static void Sweeps()
    {
        var empty = new HashSet<(int, int)> { (11, 0), (11, 2), (10, 3), (11, 3), (11, 4), (11, 5), (11, 6), (11, 7) };
        var page = new Dictionary<(int, int), string>();
        for (var r = 0; r < 8; r++) for (var c = 0; c < 12; c++) if (!empty.Contains((c, r))) page[(c, r)] = Copy($"Stone {c}-{r}", 15, 30 + c, r, 0);
        page[(5, 1)] = page[(4, 1)]; // two alike, side by side
        PageGrid Grid(Func<int, int, bool>? filled = null) => new(79.5, 685.5, 97.125, Enumerable.Range(0, 96).Select(i => (filled ?? ((c, r) => page.ContainsKey((c, r))))(i % 12, i / 12)).ToList());
        bool Right(PageRead read, int count) => read.Copies.Count == count && read.Copies.All(c => page[(c.Column, c.Row)] == c.Text);
        string Told(PageRead read, Hands h) => $"{read.Copies.Count} copied, {read.Missed.Count} missed, {read.Copies.Count(c => page.GetValueOrDefault((c.Column, c.Row)) != c.Text)} wrong, stop {read.Stop}, {h.Copies} copies sent, {read.Took.TotalSeconds:0.0} s";

        (PageRead Read, Hands H) Go(Action<Hands>? set = null, PageGrid? grid = null)
        {
            var g = grid ?? Grid();
            var h = new Hands(g, page);
            set?.Invoke(h);
            return (WaystonePage.Sweep(g, h), h);
        }

        var (a, ah) = Go();
        Say("a whole page", Right(a, 88) && a is { Stop: PageStop.None, Missed.Count: 0 } && ah.Visited == 96, Told(a, ah));
        var (b, bh) = Go(h => h.HoverMs = 60);
        Say("the game sees the mouse late", Right(b, 88) && b.Missed.Count == 0, Told(b, bh));
        var (c1, ch) = Go(h => h.AnswerOf = n => n % 9 == 0 ? 170 : 50);
        Say("every ninth answer comes late", Right(c1, 88) && c1.Missed.Count == 0, Told(c1, ch));
        var (d, dh) = Go(h => h.AnswerOf = n => n is > 20 and < 26 ? 900 : 55);
        Say("a hitch of the game", d.Copies.All(x => page[(x.Column, x.Row)] == x.Text), Told(d, dh));
        var (s, sh) = Go(h => h.AnswerMs = 110);
        Say("a slow game", Right(s, 88), Told(s, sh));
        var (f, fh) = Go(grid: Grid((_, _) => false));
        Say("the slots all look empty", Right(f, 88), Told(f, fh));
        // Round 77 (his 12-18 15:17 UTC: "But we can make it a bit faster, I think, because the pop-up's pretty instant."): a page of one Waystone, 95 slots empty.
        var lone = new Dictionary<(int, int), string> { [(0, 0)] = page[(0, 0)] };
        var oneGrid = new PageGrid(79.5, 685.5, 97.125, Enumerable.Range(0, 96).Select(i => i == 0).ToList());
        var oneHands = new Hands(oneGrid, lone);
        var one = WaystonePage.Sweep(oneGrid, oneHands);
        Say("a page of one Waystone: the empty slots waited for 75 ms each", one.Copies.Count == 1 && one.Copies[0].Text == lone[(0, 0)] && one.Took.TotalSeconds < 12,
            $"{one.Copies.Count} copied, {one.Took.TotalSeconds:0.0} s (his page of one took 16.2 s at 130 ms)");
        var (m, mh) = Go(h => h.OnWait = x => { if (x.Moves == 30 && x.At is { } at) x.At = (at.X + 200, at.Y - 90); });
        Say("he moves the mouse", m.Stop == PageStop.MouseMoved && m.Copies.Count is > 20 and < 31 && m.Copies.All(x => page[(x.Column, x.Row)] == x.Text), Told(m, mh));
        var (x1, xh) = Go(h => h.OnWait = x => x.Esc = x.Moves >= 12);
        Say("he presses Esc", x1.Stop == PageStop.Escape && x1.Copies.Count <= 12 && xh.Moves <= 13, Told(x1, xh));
        var (g1, gh) = Go(h => h.OnWait = x => x.Front = x.Moves < 12);
        Say("the game is left", g1.Stop == PageStop.GameNotInFront && gh.Moves <= 13, Told(g1, gh));
        page.Clear();
        var (n1, nh) = Go(grid: Grid((_, _) => true));
        Say("nothing is copied", n1.Stop == PageStop.NothingCopied && n1.Copies.Count == 0 && nh.Moves == 3, Told(n1, nh));
    }

    // ---------- the tabs ----------

    static void Tabs(Engine e)
    {
        PageCopy At(int i, string text) => new(i % 12, i / 12, text);
        var first = Enumerable.Range(0, 20).Select(i => At(i, Copy($"Stone {i}", 15, 30 + i, 0, 0))).Append(At(20, "Item Class: Rings\r\nRarity: Rare\r\nGale Loop\r\nRuby Ring\r\n--------\r\nItem Level: 80\r\n")).ToList();
        var (tab, left) = WaystonePage.ToTab(first, e);
        Say("a page as a tab", tab.Items.Count == 20 && left == 1 && tab is { Name: "Waystones T15", Size: 12, Rows: 8, WaystonePage: true } && tab.Items[13].Listing is { X: 1, Y: 1 }, $"{tab.Name}: {tab.Items.Count} Waystones, {left} other, {tab.Size} x {tab.Rows}");
        var mine = new StashTab { Name = "dump 1" };
        var (tabs, page) = WaystonePage.Put([mine], tab);
        Say("put before his public tabs", tabs.Count == 2 && tabs[0] == page && tabs[1] == mine, string.Join(", ", tabs.Select(t => t.Name)));
        var (tabs2, page2) = WaystonePage.Put(tabs, WaystonePage.ToTab(first.Skip(4).Take(16).Append(At(30, Copy("New one", 15, 72, 0, 0))).ToList(), e).Tab);
        Say("the same page read again takes its place", tabs2.Count == 2 && tabs2[0] == page2 && page2.Name == "Waystones T15" && page2.Items.Count == 17, $"{string.Join(", ", tabs2.Select(t => t.Name))}; {page2.Items.Count} Waystones");
        var (tabs3, page3) = WaystonePage.Put(tabs2, WaystonePage.ToTab(Enumerable.Range(0, 9).Select(i => At(i, Copy($"Other {i}", 15, 41, 0, 0))).ToList(), e).Tab);
        Say("another page stands beside it", tabs3.Count == 3 && page3.Name == "Waystones T15 · 2" && tabs3[1] == page3 && page3.Items[0].Listing.StashName == page3.Name, string.Join(", ", tabs3.Select(t => t.Name)));
        Say("mixed tiers", WaystonePage.ToTab([At(0, Copy("A", 14, 0, 0, 0)), At(1, Copy("B", 16, 0, 0, 0))], e).Tab.Name == "Waystones T14-16", "Waystones T14-16");
    }

    // ---------- a page priced with real searches ----------

    public static async Task<int> Price(Engine e, string file, int pace = 20)
    {
        if (!OnCopy()) return 1;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var copies = doc.RootElement.EnumerateArray().Select(x => new PageCopy(x.GetProperty("column").GetInt32(), x.GetProperty("row").GetInt32(), x.GetProperty("text").GetString() ?? "")).ToList();
        var (tab, left) = WaystonePage.ToTab(copies, e);
        Console.WriteLine($"{tab.Name}: {tab.Items.Count} Waystones, {left} other");
        var groups = WaystonePricer.GroupsFor(tab.Items.Select(i => WaystoneStats.Of(i.Listing.Item)!));
        Console.WriteLine($"{groups.Count} groups, at most {e.Waystones.SearchesAtMost(groups)} searches now");
        var from = DateTime.UtcNow;
        var made = 0;
        // 20 seconds after each search: the site counts them with the app's own, which may be in use.
        foreach (var g in groups)
        {
            var before = made;
            await e.Waystones.PrepareAsync([g], new Now<WaystonePrice>(Told), CancellationToken.None);
            if (made > before) await Task.Delay(TimeSpan.FromSeconds(pace));
        }
        void Told(WaystonePrice p)
        {
            var own = p.Search is { } s && s.AtUtc >= from;
            if (own) made++;
            var r = e.Waystones.Result(p);
            Console.WriteLine($"{(DateTime.UtcNow - from).TotalSeconds,5:0} s  {(own ? "searched" : "        ")}  {p.Group.Words,-70} {e.Format(p.Ex),-12} {r.Detail}");
        }
        Console.WriteLine($"{made} searches for {groups.Count} groups and {tab.Items.Count} Waystones, {(DateTime.UtcNow - from).TotalSeconds:0} s");
        // Round 61: then each by its own numbers, where the listings at hand do not settle it.
        var exact = e.Waystones.ExactFor(tab.Items.Select(i => WaystoneStats.Of(i.Listing.Item)!));
        var ownFrom = made;
        Console.WriteLine($"{exact.Count} different by their own numbers, about {e.Waystones.ExactAbout(exact)} to search");
        foreach (var s in exact)
        {
            var before = made;
            var log = e.Guard.Status().Where(p => p.Policy == Policies.Search).SelectMany(p => p.Rules).MaxBy(r => r.PeriodSec)?.Used ?? 0;
            await e.Waystones.PrepareExactAsync([s], new Now<(WaystoneStats Stats, WaystonePrice Price)>(p => Console.WriteLine($"{(DateTime.UtcNow - from).TotalSeconds,5:0} s  {p.Price.Group.Words,-75} step {e.Format(e.Waystones.Price(WaystoneGroup.Of(s))?.Ex),-12} own {e.Format(p.Price.Ex),-12} {e.Waystones.Result(p.Price).Detail}")), CancellationToken.None);
            made += (e.Guard.Status().Where(p => p.Policy == Policies.Search).SelectMany(p => p.Rules).MaxBy(r => r.PeriodSec)?.Used ?? 0) - log;
            if (made > before) await Task.Delay(TimeSpan.FromSeconds(pace * (made - before)));
        }
        Console.WriteLine($"{made - ownFrom} searches for {exact.Count} different Waystones");
        double sum = 0;
        foreach (var i in tab.Items)
        {
            i.Price = await e.Pricer.PriceAsync(i.Listing.Item);
            sum += i.Price.Ex ?? 0;
        }
        Console.WriteLine($"priced {tab.PricedCount} of {tab.Items.Count}, without a price {tab.Items.Count(i => i.Price?.Ex is null)}; the page {e.Format(sum)}");
        foreach (var g in tab.Items.GroupBy(i => WaystoneGroup.Of(WaystoneStats.Of(i.Listing.Item)!)).OrderByDescending(g => g.First().Price?.Ex))
            Console.WriteLine($"  {g.Count(),3} x {g.Key.Words,-70} {e.Format(g.First().Price?.Ex)}");
        return 0;
    }

    sealed class Now<T>(Action<T> act) : IProgress<T> { public void Report(T value) => act(value); }
}
