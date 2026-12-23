using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-shown &lt;filter&gt; [kind] [area] [item level] (round 111, after Dillon 12-23: "i mean what other low required level bases for weapons are still being
/// displayed I do not want to see them even if they are tier 4 or tier 5"): every base of the kind (Weapons unless named), magic and rare, dropped in maps
/// (area 83, item level 82 unless named) at tiers 1 to 5 through a filter, with the tiers it shows at and the rule that shows each. Reads only; writes nothing.
/// </summary>
static class FilterShownCommand
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("filter-shown <filter> [kind] [area] [item level]"); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, null, null);
        var sim = new FilterSim(FilterFile.Load(args[0]));
        var kind = args.Length > 1 ? Enum.Parse<FilterKind>(args[1], true) : FilterKind.Weapons;
        var (area, level) = (args.Length > 2 ? int.Parse(args[2]) : 83, args.Length > 3 ? int.Parse(args[3]) : 82);
        Console.WriteLine($"class\tdrop level\tbase\trarity\tshown at area {area}, item level {level} (tier: rule)");
        foreach (var item in items.Of(kind).Where(i => i.Drops).OrderBy(i => i.Class).ThenBy(i => i.DropLevel).ThenBy(i => i.Name))
            foreach (var rarity in new[] { "Magic", "Rare" })
            {
                var shown = new List<string>();
                for (var t = 1; t <= 5; t++)
                {
                    var l = sim.Show(new FilterDrop(item, rarity) { AreaLevel = area, ItemLevel = level, Tier = t });
                    if (l.Shown) shown.Add($"T{t}: {l.By?.Tag ?? "no rule"}");
                }
                Console.WriteLine($"{item.Class}\t{item.DropLevel}\t{item.Name}\t{rarity}\t{(shown.Count == 0 ? "hidden" : string.Join(", ", shown))}");
            }
        return 0;
    }
}
