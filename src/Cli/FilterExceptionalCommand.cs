using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-exceptional &lt;filter&gt; [made.filter] [&lt;item&gt;/&lt;rarity&gt; ...] (round 72): his settings from the copy POE2PT_CONFIG names, made as the page makes
/// them, and then the exceptional looks (FilterExceptionalLooks, his T141 = A and 12-18 04:38 UTC "make exceptioonal sockets red backgrounds"): how many copies,
/// the check of every exceptional piece, the whole check, and for each item asked its plain and exceptional pieces side by side. Reads only; writes only the
/// made file it is given (a copy, never his folder).
/// </summary>
static class FilterExceptionalCommand
{
    public static int Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 } || Environment.GetEnvironmentVariable("POE2PT_CONFIG") is not { Length: > 0 })
        { Console.WriteLine("POE2PT_DATA and POE2PT_CONFIG must name copies."); return 1; }
        if (args.Length < 1) { Console.WriteLine("filter-exceptional <filter> [made.filter] [<item>/<rarity> ...]"); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var (start, _) = FilterNames.Repair(FilterFile.Load(args[0]), items.Names, renames);
        var plans = FilterPlans.Load();
        var plan = plans.Filters[plans.Current!];
        var styles = new FilterStyles(plan.Styles);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var shown = FilterBuilder.Build(start, items, plan.Wishes, "x.filter", styles, plans.Borders, plan.Off.Count);
        var hid = BracketOff.Hide(shown, items, plan.Off);
        var built = clock.Elapsed.TotalSeconds;
        var pass = FilterExceptionalLooks.Run(hid, items);
        var made = pass.File;
        Console.WriteLine($"his settings: {plan.Wishes.Count}, {plan.Off.Count} brackets hidden; built in {built:0.0} s, the exceptional pass {clock.Elapsed.TotalSeconds - built:0.0} s");
        Console.WriteLine($"exceptional copies written: {pass.Copies}; bases left with the look they had (no exact cut): {pass.Kept}; NeverSink's oversocket rules made red: {pass.Red}; rules {hid.Rules.Count} -> {made.Rules.Count}");
        clock.Restart();
        var (drops, missed, misses) = FilterExceptionalLooks.Check(made, items);
        Console.WriteLine($"{(missed == 0 ? "ok  " : "FAIL")} exceptional looks: {drops:N0} exceptional pieces, {missed:N0} wrong ({clock.Elapsed.TotalSeconds:0.0} s)");
        foreach (var m in misses.Take(15)) Console.WriteLine("     " + m);
        clock.Restart();
        var check = FilterChecker.Run(start, shown, made, items, plan.Wishes, styles, plans.Borders, plan.Off);
        Console.WriteLine($"{(check.Right ? "ok  " : "FAIL")} the whole check: {check.Drops:N0} drops, {check.MissCount:N0} wrong, {check.Faults.Count} faults ({clock.Elapsed.TotalSeconds:0.0} s)");
        foreach (var m in check.Misses.Take(10)) Console.WriteLine("     " + m);
        foreach (var f in check.Faults.Take(10)) Console.WriteLine("     fault: " + f);
        if (args.Length > 1 && !args[1].Contains('/'))
        {
            File.WriteAllText(args[1], made.Text);
            Console.WriteLine($"made: {args[1]}");
        }
        var sim = new FilterSim(made);
        foreach (var a in args.Skip(1).Where(a => a.Contains('/')).Select(a => a.Split('/')))
        {
            var item = items.All.FirstOrDefault(i => i.Name == a[0]);
            if (item == null) { Console.WriteLine($"no item named {a[0]}"); continue; }
            Console.WriteLine($"== {a[0]} {a[1]}");
            foreach (var (area, level) in new[] { (75, 75), (79, 79), (82, 82), (82, 84), (40, 40) })
                foreach (var tier in item.HasTiers && a[1] != "Normal" ? new int?[] { 1, 3, 5 } : [null])
                {
                    var d = new FilterDrop(item, a[1]) { AreaLevel = area, ItemLevel = level, Tier = tier };
                    if (item.DropLevel > level) continue;
                    Console.WriteLine($"   area {area} ilvl {level}{(tier is { } t ? $" tier {t}" : "")}:");
                    Console.WriteLine("      plain     " + Words(sim.Show(d)));
                    foreach (var s in FilterExceptionalLooks.Kinds(item))
                        Console.WriteLine($"      {(s is { } n ? $"{n} sockets" : "quality 21"),-9} " + Words(sim.Show(FilterExceptionalLooks.Of(d, s))));
                }
        }
        return missed == 0 && check.Right ? 0 : 2;

        static string Words(FilterLook l) => !l.Shown ? $"HIDDEN ({l.By?.Tag})"
            : $"{FilterShelves.Of(l),-7} text {l.Text ?? "-"} | border {l.Border ?? "-"} | back {l.Back ?? "-"} | size {l.Font?.ToString() ?? "-"} | {l.Effect ?? "no beam"} | line {(l.By?.FirstLine + 1)?.ToString() ?? "-"} ({l.By?.Tag ?? "no rule"})";
    }
}
