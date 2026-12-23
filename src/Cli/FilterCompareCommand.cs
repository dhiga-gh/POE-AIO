using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-compare &lt;the filter it was made from&gt; &lt;the made filter&gt; [out.tsv] (round 70). Dillon 12-18: "I want you to compare it against just my normal
/// filter blade one ... just to see if there's anything important that's missing. Maybe you could do a bit of a analysis of what the difference is between them,
/// what's being hidden in one that's not being hidden in the other, so I can see if there's anything that's messed up inside of our filter software."
/// Every ordinary drop of every item (FilterDrops.Ordinary: each map and campaign level, each tier), and for gear a socketed and a quality one, for currency a
/// stack, through both files. Each item, rarity and place that differs gets what explains it: his own setting (the plan in POE2PT_CONFIG's loot-filter.json), a
/// bracket he hid, a base the game renamed that the first file names the old way - or UNEXPLAINED. Also: the made file against what the page makes today from the
/// same settings. Reads only; writes only the out file.
/// </summary>
static class FilterCompareCommand
{
    sealed record Diff(FilterItem Item, string? Rarity, FilterPlace Place, string Sort, int Drops, int Lost, int Gained, int Moved, string Levels, string Was, string Now,
        string Why, string RuleWas, string Rule, double? Ex);

    public static async Task<int> Run(string[] args, Engine e)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 } || Environment.GetEnvironmentVariable("POE2PT_CONFIG") is not { Length: > 0 })
        { Console.WriteLine("POE2PT_DATA and POE2PT_CONFIG must name copies."); return 1; }
        if (args.Length < 2) { Console.WriteLine("filter-compare <the filter it was made from> <the made filter> [out.tsv]"); return 1; }
        // The exchange prices cached on disk, for what a hidden currency is worth: read only, no search.
        try { await e.LearnedCheckFromDiskAsync(false); } catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Text.Json.JsonException) { Console.WriteLine($"no cached prices: {ex.Message}"); }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var raw = FilterFile.Load(args[0]);
        var made = FilterFile.Load(args[1]);
        var (start, fixes) = FilterNames.Repair(raw, items.Names, renames);
        var plans = FilterPlans.Load();
        var file = Path.GetFileName(args[1]);
        var plan = plans.Filters.Values.FirstOrDefault(p => string.Equals(p.SavedAs, file, StringComparison.OrdinalIgnoreCase) || p.Name + ".filter" == file)
                   ?? (plans.Current is { } c ? plans.Filters.GetValueOrDefault(c) : null);
        if (plan is null) { Console.WriteLine("no settings of his for this filter in the config copy"); return 1; }
        Console.WriteLine($"his settings for \"{plan.Name}\" (made from {plan.From}): {plan.Wishes.Count} settings, {plan.Styles.Count} looks, {plan.Off.Count} brackets hidden" +
                          $" ({string.Join(", ", plan.Off.Select(o => $"{FilterItem.KindName(o.Kind)}{(o.Class != null ? " " + o.Class : "")}{(o.Rarity != null ? " " + o.Rarity : "")} {o.Shelf} {o.Place}"))}); saved {plan.SavedAt:MMM d HH:mm}");
        Console.WriteLine($"names the game renamed, put right in the made file: {fixes.Count}{(fixes.Count > 0 ? ": " + string.Join(", ", fixes.Take(12).Select(f => $"{f.Was} -> {f.Now ?? "(none)"} x{f.Times}")) : "")}");

        // The page's own build from the same file and settings: the made file should be it.
        var unknown = FilterNames.Unknown(made, items.Names);
        Console.WriteLine(unknown.Count == 0 ? "ok   every base the made file names is the game's" : $"FAIL the made file names bases the game does not have (it refuses the whole filter): {string.Join(", ", unknown)}");
        var respelled = plan.Respell(items.Spelled);
        Console.WriteLine($"FilterBlade's spellings the game writes otherwise: {(items.Spelled.Count == 0 ? "none" : string.Join(", ", items.Spelled.Select(s => $"{s.Key} -> {s.Value}")))}; his settings moved to the game's spelling (in memory only): {respelled}");
        var all = FilterBuilder.Build(start, items, plan.Wishes, file, new FilterStyles(plan.Styles), plans.Borders, plan.Off.Count);
        var again = BracketOff.Into(all, items, plan.Off);
        var unknownAgain = FilterNames.Unknown(again, items.Names);
        // [out.tsv] [remade.filter]: the filter as the page makes it today, written to a file named on the line (a copy, never his folder), and the lines it changes.
        if (args.Length > 3)
        {
            File.WriteAllText(args[3], again.Text);
            foreach (var (a, m, n) in again.Lines.Zip(made.Lines, Enumerable.Range(1, again.Lines.Count)).Where(p => p.First != p.Second).Take(20))
            {
                var at = a.Zip(m).TakeWhile(p => p.First == p.Second).Count();
                Console.WriteLine($"  line {n}: made \"...{m[Math.Max(0, at - 20)..Math.Min(m.Length, at + 40)]}...\" today \"...{a[Math.Max(0, at - 20)..Math.Min(a.Length, at + 40)]}...\"");
            }
            Console.WriteLine($"  made today: {args[3]}");
        }
        Console.WriteLine(unknownAgain.Count == 0 ? "ok   made again today, every base it names is the game's" : $"FAIL made again today, it still names bases the game does not have: {string.Join(", ", unknownAgain)}");
        var same = again.Text == made.Text;
        Console.WriteLine(same ? "ok   the made file is what the page makes today from the same file and settings"
            : $"NOTE the made file differs from what the page makes today ({again.Lines.Count} lines against {made.Lines.Count}; " +
              $"{again.Lines.Zip(made.Lines).Count(p => p.First != p.Second)} lines differ): it was made by an older build, or the settings changed after the save");

        var (simRaw, simStart, simAll, simMade) = (new FilterSim(raw), new FilterSim(start), new FilterSim(all), new FilterSim(made));
        var craftRules = FilterCrafting.Rules(start);
        var lowRules = FilterLowBases.Rules(start);
        var lowLines = plans.Borders.LowerBasesBelow is { } lowBelow ? FilterLowBases.Lines(items, lowBelow) : null;
        var weaponLines = plans.Borders.WeaponBasesBelow is { } weaponBelow ? FilterLowBases.WeaponLines(items, weaponBelow) : null;
        var diffs = new List<Diff>();
        var drops = 0;
        foreach (var item in items.All.Where(i => i.Drops))
            foreach (var rarity in FilterDrops.Rarities(item))
                foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                {
                    var set = FilterDrops.Ordinary(item, rarity, place).Select(d => ("ordinary", d)).ToList();
                    // The exceptional ones his first file looks for (Sockets >= 2 / 3, Quality >= 1 / 10 / 21), on the typical drop.
                    if (item.ByRarity && rarity != "Unique")
                    {
                        var typical = FilterDrops.Typical(item, rarity, place);
                        foreach (var n in new[] { 2, 3 }) set.Add(($"{n} sockets", typical with { Sockets = n }));
                        foreach (var q in new[] { 10, 21 }) set.Add(($"quality {q}", typical with { Quality = q }));
                    }
                    if (place == FilterPlace.Maps && rarity == null)
                        foreach (var n in new[] { 5, 20 }) set.Add(($"stack {n}", FilterDrops.Typical(item, rarity, place) with { Stack = n }));
                    foreach (var group in set.GroupBy(s => s.Item1))
                    {
                        int lost = 0, gained = 0, moved = 0;
                        var levels = new SortedSet<int>();
                        FilterLook? was = null, now = null, renamedLook = null;
                        var eye = false;
                        var craft = false;
                        var low = false;
                        var weapon = false;
                        var renamed = false;
                        foreach (var (_, d) in group)
                        {
                            drops++;
                            var (a, m) = (simRaw.Show(d), simMade.Show(d));
                            var differs = a.Shown != m.Shown || a.Shown && FilterShelves.Of(a) != FilterShelves.Of(m);
                            if (!differs) continue;
                            if (a.Shown && !m.Shown) lost++;
                            else if (!a.Shown && m.Shown) gained++;
                            else moved++;
                            levels.Add(d.ItemLevel);
                            (was, now) = (was ?? a, now ?? m);
                            if (simAll.Show(d).Shown && !m.Shown) eye = true;
                            if (!m.Shown && simStart.Show(d).By is { } sb && craftRules.Contains(sb.Index)) craft = true;
                            if (!m.Shown && lowLines != null && FilterLowBases.Under(lowLines, item) && simStart.Show(d).By is { } lb && lowRules.Contains(lb.Index)) low = true;
                            if (!m.Shown && place == FilterPlace.Maps && rarity is "Magic" or "Rare" && FilterLowBases.UnderWeaponLine(weaponLines, item)) weapon = true;
                            var s = simStart.Show(d);
                            if (s.Shown != a.Shown || s.Shown && FilterShelves.Of(s) != FilterShelves.Of(a)) { renamed = true; renamedLook ??= s; }
                        }
                        if (lost + gained + moved == 0) continue;
                        var wish = plan.Wishes.FirstOrDefault(w => w.Item == item.Name && w.Place == place && (w.Rarity == rarity || w.Rarity == null && FilterDrops.SetFor(item, null).Contains(rarity)));
                        var whys = new List<string>();
                        if (wish != null) whys.Add($"your setting: {wish}");
                        if (eye) whys.Add("a bracket you hid");
                        if (craft && wish == null) whys.Add("a crafting base you never set: NeverSink's crafting section shows only what you set (12-18)");
                        if (low && wish == null) whys.Add($"a lower base you never set (under level {lowLines![item.Class]}): NeverSink's tier 4 and 5 rules no longer show it (12-22)");
                        if (weapon) whys.Add($"a weapon base under your weapon line (level {weaponLines![item.Class]}): hidden in maps at every tier, your setting too (12-23)");
                        if (renamed) whys.Add("a base the game renamed: the first file names it the old way");
                        var why = whys.Count > 0 ? string.Join("; ", whys) : "UNEXPLAINED";
                        var ex = rarity == null ? e.Rates.ByName(item.Name)?.Ex : null;
                        diffs.Add(new Diff(item, rarity, place, group.Key, group.Count(), lost, gained, moved, Range(levels), Word(was!), Word(now!), why, Rule(was!, raw), Rule(now!, made), ex));
                    }
                }
        Console.WriteLine($"{drops} drops of {items.All.Count(i => i.Drops)} items through both files; {diffs.Count} item, rarity, place and kind of drop differ");

        Console.WriteLine();
        Console.WriteLine("Table: the item, rarity and place groups that differ, by kind of loot and by what explains them (lost = shown by the first file, hidden by the made one)");
        Console.WriteLine($"{"kind",-28}{"lost: yours",12}{"lost: eye",10}{"lost: renamed",14}{"LOST: ?",9}{"gained",8}{"moved",7}");
        foreach (var k in diffs.GroupBy(d => d.Item.Kind).OrderBy(g => g.Key))
        {
                int L(string w) => k.Count(d => d.Lost > 0 && d.Why.StartsWith(w, StringComparison.Ordinal));
            Console.WriteLine($"{FilterItem.KindName(k.Key),-28}{L("your"),12}{L("a bracket"),10}{L("a base"),14}{L("UNEXPLAINED"),9}{k.Count(d => d.Gained > 0),8}{k.Count(d => d.Moved > 0 && d.Lost + d.Gained == 0),7}");
        }

        void Print(string title, IEnumerable<Diff> list, int most)
        {
            var l = list.ToList();
            Console.WriteLine();
            Console.WriteLine($"{title}: {l.Count}");
            foreach (var d in l.Take(most))
                Console.WriteLine($"  {d.Item.Name} [{FilterItem.KindName(d.Item.Kind)}{(d.Item.ByRarity ? ", " + d.Item.Class : "")}] {d.Rarity ?? "-"} {d.Place} {d.Sort}: " +
                                  $"{(d.Lost > 0 ? $"hidden {d.Lost} of {d.Drops}" : d.Gained > 0 ? $"shown {d.Gained} of {d.Drops}" : $"moved {d.Moved} of {d.Drops}")} (item level {d.Levels}); " +
                                  $"first file {d.Was}, made {d.Now}{(d.Ex is { } x ? $"; {e.Format(x)}" : "")}; {d.Why}{(d.Why == "UNEXPLAINED" ? $"\n      first file {d.RuleWas}\n      made file  {d.Rule}" : "")}");
            if (l.Count > most) Console.WriteLine($"  ... and {l.Count - most} more");
        }
        Print("HIDDEN IN THE MADE FILE, SHOWN IN THE FIRST, NOTHING OF YOURS EXPLAINS IT", diffs.Where(d => d.Lost > 0 && d.Why == "UNEXPLAINED").OrderByDescending(d => d.Ex ?? 0), 80);
        Print("SHOWN IN THE MADE FILE, HIDDEN IN THE FIRST, NOTHING OF YOURS EXPLAINS IT", diffs.Where(d => d.Gained > 0 && d.Lost == 0 && d.Why == "UNEXPLAINED"), 60);
        Print("ANOTHER BRACKET IN THE MADE FILE, NOTHING OF YOURS EXPLAINS IT", diffs.Where(d => d.Moved > 0 && d.Lost + d.Gained == 0 && d.Why == "UNEXPLAINED"), 60);
        Print("HIDDEN BY A BASE THE GAME RENAMED", diffs.Where(d => d.Lost > 0 && d.Why.StartsWith("a base", StringComparison.Ordinal)), 30);
        Print("HIDDEN BY YOUR SETTINGS OR A BRACKET YOU HID, DEAREST FIRST", diffs.Where(d => d.Lost > 0 && d.Why != "UNEXPLAINED" && !d.Why.StartsWith("a base", StringComparison.Ordinal))
            .OrderByDescending(d => d.Ex ?? 0), 400);

        if (args.Length > 2)
        {
            File.WriteAllLines(args[2], diffs.Select(d => string.Join('\t', d.Item.Name, FilterItem.KindName(d.Item.Kind), d.Item.Class, d.Rarity ?? "-", d.Place, d.Sort, d.Drops, d.Lost,
                d.Gained, d.Moved, d.Levels, d.Was, d.Now, d.Ex?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "", d.Why, d.RuleWas, d.Rule)).Prepend(
                "item\tkind\tclass\trarity\tplace\tdrop\tdrops\tlost\tgained\tmoved\titem levels\tfirst file\tmade\tex\twhy\tthe first file's rule\tthe made file's rule"));
            Console.WriteLine($"\nevery difference: {args[2]}");
        }
        return 0;
    }

    static string Word(FilterLook l) => l.Shown ? FilterShelves.Of(l).ToString() : "hidden";

    static string Rule(FilterLook l, FilterFile f) => l.By is not { } r ? "no rule"
        : $"line {r.FirstLine + 1} ({r.Tag}): " + string.Join(" | ", f.Lines.Skip(r.FirstLine).Take(Math.Min(r.LastLine - r.FirstLine + 1, 6)).Select(x => x.Trim())).Replace("\t", " ");

    static string Range(SortedSet<int> levels)
    {
        if (levels.Count == 0) return "";
        var parts = new List<string>();
        int? from = null, last = null;
        foreach (var l in levels)
        {
            if (from == null) (from, last) = (l, l);
            else if (l <= last + 4) last = l;
            else { parts.Add(from == last ? $"{from}" : $"{from}-{last}"); (from, last) = (l, l); }
        }
        parts.Add(from == last ? $"{from}" : $"{from}-{last}");
        return string.Join(",", parts);
    }
}
