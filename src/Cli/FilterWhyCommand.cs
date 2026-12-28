using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-why &lt;filter&gt; &lt;item&gt;/&lt;rarity&gt;[/&lt;fromTier&gt;] ... (round 68, after "whenever I'm setting the tiers of the things that I want to see, they keep jumping up to
/// higher tiers", Dillon 12-17 23:58 UTC): his settings from the copy POE2PT_CONFIG names, each given base set from that tier, made as the page makes it, then every
/// drop of the base through the made filter with the rule that decides it. Reads only; writes nothing.
/// </summary>
static class FilterWhyCommand
{
    public static int Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 } || Environment.GetEnvironmentVariable("POE2PT_CONFIG") is not { Length: > 0 })
        { Console.WriteLine("POE2PT_DATA and POE2PT_CONFIG must name copies."); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var (start, _) = FilterNames.Repair(FilterFile.Load(args[0]), items.Names, renames);
        var plans = FilterPlans.Load();
        var plan = plans.Filters[plans.Current!];
        var wishes = plan.Wishes.ToList();
        if (args.Length > 1 && args[1] == "--uniques")
        {
            // Every base of the Uniques page, in the bracket the page puts it in (with every bracket on), and the uniques on it.
            var all = new FilterSim(FilterBuilder.Build(start, items, wishes, "x.filter", new FilterStyles(plan.Styles), plans.Borders, plan.Off.Count));
            foreach (var i in items.Of(FilterKind.Uniques).Where(i => i.Drops))
            {
                var w = FilterWhen.Of(all, i, "Unique", FilterPlace.Maps);
                Console.WriteLine($"UNI\t{(w.Shows ? FilterShelves.Of(w.Look) : FilterShelf.Hidden)}\t{i.Name}\t{string.Join(", ", items.Uniques.GetValueOrDefault(i.Name) ?? [])}");
            }
            return 0;
        }
        var asked = args.Skip(1).Select(a => a.Split('/')).ToList();
        // As the page sets a bar: the bracket each base shows in before the click, with every bracket on.
        var placed = new FilterSim(FilterBuilder.Build(start, items, wishes, "x.filter", new FilterStyles(plan.Styles), plans.Borders, plan.Off.Count));
        foreach (var a in asked.Where(a => a.Length > 2))
        {
            var item = items.All.First(i => i.Name == a[0]);
            var steps = FilterGear.Steps(item, a[1], FilterPlace.Maps);
            var at = steps.Select((s, n) => (s, n)).First(x => x.s.Label == a[2]).n;
            var keep = FilterGear.BracketNow(placed, wishes.FirstOrDefault(w => w.Key == (a[0], a[1], FilterPlace.Maps)), item, a[1], FilterPlace.Maps);
            Console.WriteLine($"set {a[0]} {a[1]} from {a[2]}: keeps the bracket {keep}");
            wishes.RemoveAll(w => w.Key == (a[0], a[1], FilterPlace.Maps));
            wishes.Add(FilterGear.Wish(item, a[1], FilterPlace.Maps, at, keep));
        }
        var shown = FilterBuilder.Build(start, items, wishes, "x.filter", new FilterStyles(plan.Styles), plans.Borders, plan.Off.Count);
        var made = BracketOff.Into(shown, items, plan.Off);
        var check = FilterChecker.Run(start, shown, made, items, wishes, new FilterStyles(plan.Styles), plans.Borders, plan.Off);
        Console.WriteLine($"{wishes.Count} settings; check {(check.Right ? "right" : $"{check.MissCount} wrong")}, {check.Drops} drops");
        // The first wrong drops, so a count is never all there is to read.
        foreach (var m in check.Misses.Take(12)) Console.WriteLine("   wrong: " + m);
        var (simShown, simMade, simStart) = (new FilterSim(shown), new FilterSim(made), new FilterSim(start));
        foreach (var a in asked)
        {
            if (a[1] == "-")
            {
                // Round 122 ("Why does my loop filter hide multiple simulacrum splinters that drop at once", Dillon 12-28): an item without a rarity, "Simulacrum
                // Splinter/-", in maps at area level 79 in stacks.
                var stacked = items.All.First(i => i.Name == a[0]);
                var own = wishes.FirstOrDefault(w => w.Item == a[0] && w.Rarity == null && w.Place == FilterPlace.Maps);
                Console.WriteLine($"== {a[0]} (no rarity); his setting in maps: {(own == null ? "none" : own.Shelf.ToString())}");
                foreach (var n in new[] { 1, 2, 3, 4, 5, 7, 8, 10, 19, 20, 40 })
                {
                    var d = FilterDrops.Typical(stacked, null, FilterPlace.Maps) with { Stack = n };
                    var (s0, m) = (simStart.Show(d), simMade.Show(d));
                    Console.WriteLine($"   stack {n}: made {(m.Shown ? FilterShelves.Of(m).ToString() : "HIDDEN")} by line {m.By?.FirstLine + 1} {m.By?.Tag}; the filter it was made from {(s0.Shown ? FilterShelves.Of(s0).ToString() : "hidden")} ({s0.By?.Tag})");
                }
                continue;
            }
            var item = items.All.First(i => i.Name == a[0]);
            var wish = wishes.FirstOrDefault(w => w.Key == (a[0], a[1], FilterPlace.Maps));
            Console.WriteLine($"== {a[0]} {a[1]} (drop level {item.DropLevel}); his setting: {(wish == null ? "none" : $"{wish.Shelf} from level {wish.FromLevel} tier {wish.FromTier} hide below {wish.HideBelow}")}");
            Console.WriteLine("   bar: " + string.Join(" ", FilterGear.Shows(simMade, item, a[1], FilterPlace.Maps)) + "; in words: " + FilterWhen.Of(simMade, item, a[1], FilterPlace.Maps).Words);
            var (w0, w1) = (FilterWhen.Of(simStart, item, a[1], FilterPlace.Maps), FilterWhen.Of(simMade, item, a[1], FilterPlace.Maps));
            Console.WriteLine($"   its bracket: the filter it was made from {(w0.Shows ? FilterShelves.Of(w0.Look) : FilterShelf.Hidden)} ({w0.Words}); with his settings {(w1.Shows ? FilterShelves.Of(w1.Look) : FilterShelf.Hidden)} ({w1.Words})");
            if (item.HasTiers && a[1] is "Magic" or "Rare")
                Console.WriteLine("   each tier at item level 79, in the filter it was made from: " + string.Join(", ", Enumerable.Range(1, 5).Select(t => simStart.Show(new FilterDrop(item, a[1]) { AreaLevel = 79, ItemLevel = Math.Max(79, item.DropLevel), Tier = t }) is var l ? $"T{t} {(l.Shown ? FilterShelves.Of(l) : FilterShelf.Hidden)} ({l.By?.Tag})" : "")));
            foreach (var d in FilterDrops.Ordinary(item, a[1], FilterPlace.Maps))
            {
                var (s, m) = (simShown.Show(d), simMade.Show(d));
                if (s.Shown && m.Shown) continue;
                Console.WriteLine($"   area {d.AreaLevel} ilvl {d.ItemLevel} tier {d.Tier}: {(s.Shown ? "shown" : "HIDDEN")} / made {(m.Shown ? "shown" : "HIDDEN")} by {Rule(m.By)}");
            }
        }
        return 0;

        string Rule(FilterRule? r) => r == null ? "no rule" : $"line {r.FirstLine + 1} ({r.Tag}): " + string.Join(" | ", made.Lines.Skip(r.FirstLine).Take(Math.Min(r.LastLine - r.FirstLine + 1, 9)).Select(l => l.Trim())).Replace("\t", " ");
    }
}
