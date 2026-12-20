using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-parts &lt;filter&gt; [&lt;item&gt;/&lt;rarity&gt;/&lt;from level or -&gt;/&lt;from tier or -&gt;/&lt;bracket&gt; ...] (round 72, his T142 = A): his settings from the copy
/// POE2PT_CONFIG names, made twice - with the old right-click's splits as they are saved, and with them made parts (FilterSplit.AsParts) - and every drop of
/// every item, plain and exceptional, compared between the two; then the whole check on the parts. Each part given is added to a copy of the settings (after
/// any it has), made, checked, and its item shown drop by drop. Reads only; writes nothing.
/// </summary>
static class FilterPartsCommand
{
    public static int Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 } || Environment.GetEnvironmentVariable("POE2PT_CONFIG") is not { Length: > 0 })
        { Console.WriteLine("POE2PT_DATA and POE2PT_CONFIG must name copies."); return 1; }
        if (args.Length < 1) { Console.WriteLine("filter-parts <filter> [<item>/<rarity>/<level|->/<tier|->/<bracket> ...]"); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var (start, _) = FilterNames.Repair(FilterFile.Load(args[0]), items.Names, renames);
        var raw = FilterPlans.Load(splitsAsParts: false);
        var plans = FilterPlans.Load();
        var rawPlan = raw.Filters[raw.Current!];
        var plan = plans.Filters[plans.Current!];
        var styles = new FilterStyles(plan.Styles);
        var bad = 0;

        var turned = rawPlan.Wishes.Zip(plan.Wishes).Where(x => x.First != x.Second).ToList();
        var splits = rawPlan.Wishes.Count(w => w.IsSplit);
        Console.WriteLine($"his settings: {plan.Wishes.Count}; splits: {splits}, made parts: {turned.Count}, left splits: {plan.Wishes.Count(w => w.IsSplit)}");
        foreach (var (was, now) in turned) Console.WriteLine($"   was: {was}\n   now: {now}");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var before = Made(rawPlan.Wishes);
        var after = Made(plan.Wishes);
        Console.WriteLine($"made twice in {clock.Elapsed.TotalSeconds:0.0} s; rules {before.Rules.Count} with the splits, {after.Rules.Count} with the parts");
        clock.Restart();
        var (drops, differ, samples) = Compare(before, after);
        Console.WriteLine($"{(differ == 0 ? "ok  " : "FAIL")} splits against parts: {drops:N0} drops (plain and exceptional, every item), {differ:N0} look different ({clock.Elapsed.TotalSeconds:0.0} s)");
        foreach (var s in samples) Console.WriteLine("     " + s);
        if (differ > 0) bad++;
        bad += Checked("the parts", plan.Wishes, after);

        // A minimum item level for every base named, white, magic and rare (his 12-18 05:06 words): "<item>/floor/<level>", several made together.
        var floors = args.Skip(1).Select(a => a.Split('/')).Where(a => a.Length == 3 && a[1] == "floor").ToList();
        if (floors.Count > 0)
        {
            var wishes = plan.Wishes.ToList();
            foreach (var a in floors)
                foreach (var r in new[] { "Normal", "Magic", "Rare" })
                {
                    var i = wishes.FindIndex(w => w.Key == (a[0], r, FilterPlace.Maps));
                    var level = int.Parse(a[2]);
                    if (i < 0) wishes.Add(new FilterWish(a[0], r, FilterPlace.Maps, FilterShelf.AsIs) { OnlyParts = true, MinLevel = level });
                    else wishes[i] = wishes[i] with { MinLevel = level };
                }
            Console.WriteLine($"== with minimum item levels: {string.Join(", ", floors.Select(a => $"{a[0]} {a[2]}"))}");
            var made = Made(wishes);
            bad += Checked("with them", wishes, made);
            var sim = new FilterSim(made);
            foreach (var a in floors)
            {
                if (items.All.FirstOrDefault(i => i.Name == a[0]) is not { } item) continue;
                Console.WriteLine($"   {a[0]}:");
                foreach (var r in new[] { "Normal", "Magic", "Rare" })
                    foreach (var level in new[] { 65, 79, 80, 81, 82, 84 })
                        foreach (var tier in r == "Normal" ? new int?[] { null } : [1, 5])
                        {
                            var d = new FilterDrop(item, r) { AreaLevel = Math.Min(level, 82), ItemLevel = level, Tier = tier };
                            var ex = FilterExceptionalLooks.Of(d, FilterExceptionalLooks.Kinds(item).First());
                            Console.WriteLine($"      {r,-6} ilvl {level}{(tier is { } t ? $" tier {t}" : ""),-7} {Words(sim.Show(d))}  || exceptional: {Words(sim.Show(ex))}");
                        }
            }
        }

        foreach (var a in args.Skip(1).Select(a => a.Split('/')).Where(a => !(a.Length == 3 && a[1] == "floor")))
        {
            if (a.Length != 5 || items.All.FirstOrDefault(i => i.Name == a[0]) is not { } item || !Enum.TryParse<FilterShelf>(a[4], true, out var shelf))
            { Console.WriteLine($"not a part: {string.Join('/', a)}"); bad++; continue; }
            var rarity = a[1] is "-" or "" ? null : a[1];
            var part = new FilterPart(a[2] == "-" ? null : int.Parse(a[2]), a[3] == "-" ? null : int.Parse(a[3]), shelf);
            var wishes = plan.Wishes.ToList();
            var i = wishes.FindIndex(w => w.Key == (item.Name, rarity, FilterPlace.Maps));
            wishes = i < 0 ? [.. wishes, new FilterWish(item.Name, rarity, FilterPlace.Maps, FilterShelf.AsIs) { OnlyParts = true, Parts = [part] }]
                : [.. wishes.Take(i), wishes[i] with { Parts = wishes[i].WithPart(part) }, .. wishes.Skip(i + 1)];
            var w = wishes.First(x => x.Key == (item.Name, rarity, FilterPlace.Maps));
            Console.WriteLine($"== with a part: {w}");
            var made = Made(wishes);
            bad += Checked("with it", wishes, made);
            var sim = new FilterSim(made);
            foreach (var level in new[] { 75, 79, 81, 82, 84 })
                foreach (var tier in item.HasTiers && rarity is "Magic" or "Rare" ? new int?[] { 1, 3, 4, 5 } : [null])
                {
                    if (item.DropLevel > level) continue;
                    var d = new FilterDrop(item, rarity) { AreaLevel = Math.Min(level, 82), ItemLevel = level, Tier = tier };
                    Console.WriteLine($"   ilvl {level}{(tier is { } t ? $" tier {t}" : ""),-7} {(part.Covers(d) ? "PART " : "     ")} {Words(sim.Show(d))}");
                }
        }
        return bad == 0 ? 0 : 2;

        FilterFile Made(List<FilterWish> wishes) =>
            BracketOff.Into(FilterBuilder.Build(start, items, wishes, "x.filter", styles, plans.Borders, plan.Off.Count), items, plan.Off);

        int Checked(string what, List<FilterWish> wishes, FilterFile made)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var shown = FilterBuilder.Build(start, items, wishes, "x.filter", styles, plans.Borders, plan.Off.Count);
            var (n, missed, misses) = FilterExceptionalLooks.Check(made, items);
            Console.WriteLine($"{(missed == 0 ? "ok  " : "FAIL")} exceptional looks, {what}: {n:N0} pieces, {missed:N0} wrong");
            foreach (var m in misses.Take(10)) Console.WriteLine("     " + m);
            var check = FilterChecker.Run(start, shown, made, items, wishes, styles, plans.Borders, plan.Off);
            Console.WriteLine($"{(check.Right ? "ok  " : "FAIL")} the whole check, {what}: {check.Drops:N0} drops, {check.MissCount:N0} wrong, {check.Faults.Count} faults ({clock.Elapsed.TotalSeconds:0.0} s)");
            foreach (var m in check.Misses.Take(10)) Console.WriteLine("     " + m);
            foreach (var f in check.Faults.Take(10)) Console.WriteLine("     fault: " + f);
            return (missed == 0 ? 0 : 1) + (check.Right ? 0 : 1);
        }

        (int, int, List<string>) Compare(FilterFile x, FilterFile y)
        {
            var (sx, sy) = (new FilterSim(x), new FilterSim(y));
            var (n, differ, samples) = (0, 0, new List<string>());
            foreach (var item in items.All)
                foreach (var rarity in FilterDrops.Rarities(item))
                    foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                        foreach (var d in FilterDrops.Ordinary(item, rarity, place))
                            foreach (var e in new[] { d }.Concat(item.ByRarity && rarity is "Normal" or "Magic" or "Rare" ? FilterExceptionalLooks.Kinds(item).Select(s => FilterExceptionalLooks.Of(d, s)) : []))
                            {
                                n++;
                                var (a, b) = (sx.Show(e), sy.Show(e));
                                if (a.SameAs(b)) continue;
                                if (differ++ < 12) samples.Add($"{item.Name} {rarity} area {e.AreaLevel} ilvl {e.ItemLevel} tier {e.Tier?.ToString() ?? "-"} sockets {e.Sockets} quality {e.Quality}: splits {Words(a)} || parts {Words(b)}");
                            }
            return (n, differ, samples);
        }

        static string Words(FilterLook l) => !l.Shown ? $"HIDDEN ({l.By?.Tag})"
            : $"{FilterShelves.Of(l),-7} text {l.Text ?? "-"} | border {l.Border ?? "-"} | back {l.Back ?? "-"} | size {l.Font?.ToString() ?? "-"} | {l.Effect ?? "no beam"} | {l.By?.Tag ?? "no rule"}";
    }
}
