using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-superior &lt;filter&gt; [another filter ...] (round 71). Dillon 12-18: "it looks like you're just displaying superior items. But should not be happening.
/// Exceptionals, yes, but superiors, no. Like especially shouldn't ignore the filter for a superior." Every ordinary drop of every piece of gear, white, magic
/// and rare, in maps and the campaign, through the filter as it falls (quality 0) and with quality 1, 10 and 20 (a superior one, not exceptional): each drop
/// hidden plain but shown with quality is listed with the rule that shows it. Reads only.
/// </summary>
static class FilterSuperiorCommand
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("filter-superior <filter> [another filter ...]"); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var bad = 0;
        foreach (var path in args)
        {
            var file = FilterFile.Load(path);
            var sim = new FilterSim(file);
            var found = new List<(FilterItem Item, string Rarity, FilterPlace Place, int Quality, FilterRule? By, FilterDrop Drop)>();
            var drops = 0;
            foreach (var item in items.All.Where(i => i.ByRarity && i.Drops))
                foreach (var rarity in new[] { "Normal", "Magic", "Rare" }.Where(r => item.Rarities.Contains(r[0])))
                    foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                        foreach (var d in FilterDrops.Ordinary(item, rarity, place))
                        {
                            drops++;
                            if (sim.Show(d with { Quality = 0 }).Shown) continue;
                            foreach (var q in new[] { 1, 10, 20 })
                            {
                                var look = sim.Show(d with { Quality = q });
                                if (look.Shown) { found.Add((item, rarity, place, q, look.By, d)); break; }
                            }
                        }
            Console.WriteLine($"== {Path.GetFileName(path)}: {drops} drops of gear checked plain and with quality 1, 10 and 20");
            if (found.Count == 0) { Console.WriteLine("ok   no superior piece shows where the plain one is hidden"); continue; }
            bad++;
            Console.WriteLine($"FAIL {found.Count} drops hidden plain show with quality ({found.Select(f => (f.Item.Name, f.Rarity, f.Place)).Distinct().Count()} bases by rarity and place):");
            foreach (var g in found.GroupBy(f => f.By?.FirstLine ?? -1).OrderBy(g => g.Key))
            {
                var r = g.First().By;
                var head = r == null ? "no rule" : file.Lines[r.FirstLine].Trim();
                Console.WriteLine($"     line {g.Key + 1}: {head}");
                Console.WriteLine($"       {g.Count()} drops, from quality {g.Min(f => f.Quality)}; " + string.Join(", ", g.GroupBy(f => (f.Item.Class, f.Rarity, f.Place))
                    .Select(c => $"{c.Key.Class} {c.Key.Rarity.ToLowerInvariant()} {(c.Key.Place == FilterPlace.Maps ? "maps" : "campaign")} ({c.Select(f => f.Item.Name).Distinct().Count()}, e.g. {c.First().Item.Name})").Take(10)));
            }
        }
        return bad == 0 ? 0 : 1;
    }
}
