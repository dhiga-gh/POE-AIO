using System.Text;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-audit &lt;filter&gt; &lt;out folder&gt; (round 123, after "Can we do an audit to check if anything else got left behind like this?", Dillon 12-28 03:32 UTC,
/// resumed 03:48): the drops the builder and its check never model, run through his settings from the copy POE2PT_CONFIG names.
///   A. every area level (65-84 in maps, 1-64 in the campaign), item levels up to two above the area, every tier: the check of his settings on all of them.
///   B. each ordinary drop again as a stack, with quality, with fewer sockets and corrupted: where the made filter shows it quieter than the plain drop, and
///      the filter it was made from did not.
///   C. the trade site's items (data/cache/trade-items.json) that the filter page does not have.
///   D. (round 126, T174) what the page places by itself where NeverSink's newest kept filter has it (FilterUpstream.Placements), and the new items on the
///      page: from NeverSink's newer list, and from the game's files.
/// Reads only; writes its tables into the out folder.
/// </summary>
static class FilterAuditCommand
{
    public static int Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 } || Environment.GetEnvironmentVariable("POE2PT_CONFIG") is not { Length: > 0 })
        { Console.WriteLine("POE2PT_DATA and POE2PT_CONFIG must name copies."); return 1; }
        if (args.Length < 2) { Console.WriteLine("filter-audit <filter> <out folder> [A] [B] [C] [D]"); return 1; }
        var parts = args.Length > 2 ? args.Skip(2).Select(a => a.ToUpperInvariant()).ToHashSet() : ["A", "B", "C", "D"];
        var outDir = args[1];
        Directory.CreateDirectory(outDir);
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var trade = PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } t ? t : null;
        var items = new FilterItems(data.Bases, data.Uniques, renames, trade != null ? trade.HasType : null, trade != null ? trade.UniqueBasesOf : null);
        var (start, _) = FilterNames.Repair(FilterFile.Load(args[0]), items.Names, renames);
        var plans = FilterPlans.Load();
        var plan = plans.Filters[plans.Current!];
        var wishes = plan.Wishes.ToList();
        var styles = new FilterStyles(plan.Styles);
        var shown = FilterBuilder.Build(start, items, wishes, "x.filter", styles, plans.Borders, plan.Off.Count);
        var made = BracketOff.Into(shown, items, plan.Off);
        Console.WriteLine($"{items.All.Count} items, {wishes.Count} settings, {plan.Off.Count} brackets hidden");
        File.WriteAllText(Path.Combine(outDir, "made.filter"), made.Text);

        if (parts.Contains("A")) PartA(start, shown, made, items, wishes, styles, plans.Borders, plan.Off, outDir);
        if (parts.Contains("B")) PartB(start, shown, made, items, wishes, plan.Off, outDir);
        if (parts.Contains("C")) PartC(items, data, made, outDir);
        if (parts.Contains("D")) PartD(start, made, items, plan, new FilterItems(data.Bases, data.Uniques, renames, trade != null ? trade.HasType : null, trade != null ? trade.UniqueBasesOf : null, newerList: false));
        return 0;
    }

    /// <summary>Every area level and every tier, item levels the area and up to two above it (a magic or rare monster's).</summary>
    static IEnumerable<FilterDrop> Dense(FilterItem item, string? rarity, FilterPlace place)
    {
        rarity ??= FilterDrops.RarityOf(item);
        int?[] tiers = item.HasTiers && rarity is "Magic" or "Rare" ? [1, 2, 3, 4, 5] : [null];
        var (from, to) = place == FilterPlace.Maps ? (65, 84) : (1, 64);
        for (var area = from; area <= to; area++)
            foreach (var up in new[] { 0, 1, 2 })
            {
                var level = Math.Min(area + up, place == FilterPlace.Maps ? 84 : 66);
                if (up > 0 && level == area) continue;
                var falls = item.ByRarity && place == FilterPlace.Maps ? Math.Max(level, Math.Min(item.DropLevel, 84)) : level;
                if (item.ByRarity && item.DropLevel > falls) continue;
                foreach (var tier in tiers)
                    yield return new FilterDrop(item, rarity) { AreaLevel = area, ItemLevel = falls, Tier = tier };
            }
    }

    static void PartA(FilterFile start, FilterFile shown, FilterFile made, FilterItems items, List<FilterWish> wishes, FilterStyles styles, LevelBorders borders,
        IReadOnlyCollection<BracketOff> off, string outDir)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var check = FilterChecker.Run(start, shown, made, items, wishes, styles, borders, off, default, Dense, 2_000_000);
        Console.WriteLine($"== A. every level and tier: {check.Drops:N0} drops, {check.MissCount:N0} not as set or as before ({watch.Elapsed.TotalSeconds:0} s); faults {check.Faults.Count}");
        var sb = new StringBuilder("item\trarity\tplace\tarea\titem level\ttier\twanted\tshows\n");
        foreach (var m in check.Misses)
            sb.Append($"{m.Item}\t{m.Rarity ?? "-"}\t{(m.AreaLevel >= 65 ? "maps" : "campaign")}\t{m.AreaLevel}\t{m.ItemLevel}\t{m.Tier}\t{m.Wanted}\t{m.Got}\n");
        File.WriteAllText(Path.Combine(outDir, "A_levels.tsv"), sb.ToString());
        foreach (var g in check.Misses.GroupBy(m => (m.Item, m.Rarity, Place: m.AreaLevel >= 65 ? "maps" : "campaign", m.Wanted, m.Got)).OrderByDescending(g => g.Count()).Take(60))
            Console.WriteLine($"   A\t{g.Count()}\t{g.Key.Item}\t{g.Key.Rarity ?? "-"}\t{g.Key.Place}\tarea {g.Min(m => m.AreaLevel)}-{g.Max(m => m.AreaLevel)}\titem level {g.Min(m => m.ItemLevel)}-{g.Max(m => m.ItemLevel)}\ttiers {string.Join(",", g.Select(m => m.Tier).Distinct().Order())}\twanted {g.Key.Wanted}\tshows {g.Key.Got}");
        foreach (var f in check.Faults.Take(10)) Console.WriteLine("   fault: " + f);
    }

    static int Rank(FilterLook l) => FilterShelves.Of(l) switch { FilterShelf.Hidden => 9, FilterShelf.New => 1, var s => (int)s };
    static string Words(FilterLook l) => l.Shown ? $"{FilterShelves.Of(l)} (line {l.By?.FirstLine + 1} {l.By?.Tag})" : $"HIDDEN (line {l.By?.FirstLine + 1} {l.By?.Tag})";

    static void PartB(FilterFile start, FilterFile shown, FilterFile made, FilterItems items, List<FilterWish> wishes, IReadOnlyCollection<BracketOff> off, string outDir)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (simStart, simShown, simMade) = (new FilterSim(start), new FilterSim(shown), new FilterSim(made));
        var set = wishes.ToDictionary(w => w.Key);
        var sb = new StringBuilder("cause\tkind\tvalue\titem\tclass\trarity\tplace\tarea\titem level\ttier\this setting\tplain made\tvariant made\tplain start\tvariant start\n");
        var counts = new Dictionary<(string Cause, string Kind), int>();
        var bad = new Dictionary<(string Cause, string Item, string? Rarity, FilterPlace Place, string Kind), (int Count, SortedSet<int> Values, string Example)>();
        long tried = 0;
        foreach (var item in items.All.Where(i => i.Drops))
            foreach (var rarity in FilterDrops.Rarities(item))
            {
                var rules = simStart.RulesOf(item, rarity).Concat(simMade.RulesOf(item, rarity)).ToList();
                int[] Around(string key, int lo, int hi) => rules.SelectMany(r => r.Conditions).Where(c => c.Key == key && !double.IsNaN(c.Number))
                    .SelectMany(c => new[] { (int)c.Number - 1, (int)c.Number, (int)c.Number + 1 }).Where(n => n >= lo && n <= hi).Distinct().Order().ToArray();
                var stacks = Around("StackSize", 2, 100000);
                var quality = Around("Quality", 1, 20);
                var sockets = FilterExceptional.Sockets(item) is { } max ? Enumerable.Range(1, max - 1).Union(Around("Sockets", 1, max - 1)).ToArray() : [];
                foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                {
                    var wish = set.GetValueOrDefault((item.Name, item.ByRarity || rarity == "Unique" ? rarity : null, place))
                        ?? (!item.ByRarity && set.GetValueOrDefault((item.Name, null, place)) is { } plain && FilterDrops.SetFor(item, null).Contains(rarity) ? plain : null);
                    foreach (var d in FilterDrops.Ordinary(item, rarity, place))
                    {
                        var (plainMade, plainStart) = (simMade.Show(d), simStart.Show(d));
                        if (!plainMade.Shown) continue;
                        IEnumerable<(string Kind, int Value, FilterDrop Drop)> Variants()
                        {
                            foreach (var n in stacks) yield return ("stack", n, d with { Stack = n });
                            foreach (var q in quality) yield return ("quality", q, d with { Quality = q });
                            foreach (var s in sockets) yield return ("sockets", s, d with { Sockets = s });
                            yield return ("corrupted", 1, d with { Corrupted = true });
                        }
                        foreach (var (kind, value, v) in Variants())
                        {
                            tried++;
                            var vm = simMade.Show(v);
                            if (Rank(vm) <= Rank(plainMade)) continue;
                            var vs = simStart.Show(v);
                            var hisOwn = wish != null && wish.Shelf < FilterShelf.Hidden && FilterBuilder.InScope(wish, d);
                            var cause = Rank(vm) <= Rank(vs) ? "NeverSink's own"
                                : hisOwn && Rank(vm) > (int)wish!.Shelf ? "QUIETER THAN HIS SETTING"
                                : BracketOff.Hides(off, item, rarity, place, simShown.Show(v)) ? "in a bracket he hid"
                                : "made quieter by the app";
                            counts[(cause, kind)] = counts.GetValueOrDefault((cause, kind)) + 1;
                            var line = $"{cause}\t{kind}\t{value}\t{item.Name}\t{item.Class}\t{rarity ?? "-"}\t{place}\t{d.AreaLevel}\t{d.ItemLevel}\t{d.Tier}\t{(wish == null ? "none" : wish.Shelf.ToString())}\t{Words(plainMade)}\t{Words(vm)}\t{Words(plainStart)}\t{Words(vs)}\n";
                            if (cause != "NeverSink's own" || counts[(cause, kind)] <= 5000) sb.Append(line);
                            if (cause == "NeverSink's own") continue;
                            var key = (cause, item.Name, rarity, place, kind);
                            var was = bad.TryGetValue(key, out var had) ? had : (Count: 0, Values: new SortedSet<int>(), Example: line.TrimEnd());
                            was.Values.Add(value);
                            bad[key] = (was.Count + 1, was.Values, was.Example);
                        }
                    }
                }
            }
        File.WriteAllText(Path.Combine(outDir, "B_variants.tsv"), sb.ToString());
        Console.WriteLine($"== B. stacks, quality, sockets, corrupted: {tried:N0} variant drops ({watch.Elapsed.TotalSeconds:0} s); quieter than the plain drop:");
        foreach (var c in counts.OrderBy(c => c.Key.Cause).ThenBy(c => c.Key.Kind)) Console.WriteLine($"   B\t{c.Key.Cause}\t{c.Key.Kind}\t{c.Value:N0}");
        foreach (var g in bad.OrderBy(b => b.Key.Cause).ThenByDescending(b => b.Value.Count).Take(120))
            Console.WriteLine($"   B!\t{g.Key.Cause}\t{g.Key.Kind}\t{g.Key.Item}\t{g.Key.Rarity ?? "-"}\t{g.Key.Place}\t{g.Value.Count} drops\tvalues {string.Join(",", g.Value.Values.Take(12))}\teg: {g.Value.Example.Split('\t').Skip(7).Aggregate((a, b) => a + " | " + b)}");
    }

    static void PartD(FilterFile start, FilterFile made, FilterItems items, FilterPlan plan, FilterItems builtInOnly)
    {
        var builtIn = builtInOnly.All.Where(i => !i.FromGameFiles).Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        var fromList = items.All.Where(i => !i.FromGameFiles && !builtIn.Contains(i.Name)).Select(i => i.Name).ToList();
        var fromGame = items.All.Where(i => i.FromGameFiles).Select(i => $"{i.Name} ({i.Class})").ToList();
        Console.WriteLine($"== D. new on the page: {fromList.Count} from NeverSink's newer list ({(FilterUpstream.KeptList() == null ? "none kept" : "kept")}): {string.Join(", ", fromList)}");
        Console.WriteLine($"   D	from the game's files {fromGame.Count}: {string.Join(", ", fromGame)}");
        if (FilterUpstream.TypeOf(start) is not { } type || FilterUpstream.Kept(type) is not { } upstream) { Console.WriteLine("   D	no kept NeverSink filter of this type"); return; }
        var placed = FilterUpstream.Placements(new FilterSim(made), upstream, items, plan.Wishes).Where(w => !plan.PlacedNew.Contains(w.Item)).ToList();
        Console.WriteLine($"   D	placed by themselves as NeverSink's {upstream.Header("VERSION")} has them: {placed.Count} settings, {placed.Select(w => w.Item).Distinct().Count()} items");
        foreach (var w in placed) Console.WriteLine($"   D!	{w.Item}	{w.Place}	{w.Shelf}");
    }

    static void PartC(FilterItems items, GameDataSet data, FilterFile made, string outDir)
    {
        var file = Paths.Data("cache", "trade-items.json");
        if (!File.Exists(file)) { Console.WriteLine("== C. no trade-items.json"); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var have = items.All.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var game = (data.Bases?.Bases ?? []).GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // The class a filter names: the game's own class name (SoulCore is "Augment", StackableCurrency "Stackable Currency").
        var classes = (data.Bases?.Classes ?? []).ToDictionary(c => c.Id, c => c.Name);
        var sim = new FilterSim(made);
        var sb = new StringBuilder("category\ttype\tgame class\tfilter class\tdrop level\tgame id\tin maps (area 79)\tin the campaign\n");
        var byOutcome = new SortedDictionary<string, List<string>>();
        var skipped = new Dictionary<string, int>();
        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            var cat = group.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
            foreach (var e in group.GetProperty("entries").EnumerateArray())
            {
                if (e.TryGetProperty("name", out _)) continue;
                if (!e.TryGetProperty("type", out var tp) || tp.GetString() is not { Length: > 0 } type || have.Contains(type)) continue;
                var b = game.GetValueOrDefault(type);
                // Skill gems fall as uncut gems, never by name; a [DNT] base is not shown to players.
                if (cat == "gem" || b == null || type.StartsWith("[DNT]", StringComparison.Ordinal) || type.Contains("Not Shown", StringComparison.Ordinal))
                { var why = b == null ? "not in game data" : cat == "gem" ? "a skill gem" : "not shown to players"; skipped[why] = skipped.GetValueOrDefault(why) + 1; continue; }
                var cls = classes.GetValueOrDefault(b.Class, b.Class);
                var probe = new FilterItem(type, cls, b.DropLevel, "NMRU", 1, 1, 0, 0, 0, true);
                var gear = probe.ByRarity;
                if (gear) probe = new FilterItem(type, cls, b.DropLevel, "NMRU", 2, 3, 0, 0, 0, true);
                else probe = new FilterItem(type, cls, b.DropLevel, "", 1, 1, 0, 0, 0, true);
                string Seen(FilterPlace place) => string.Join(", ", (gear ? new string?[] { "Normal", "Magic", "Rare" } : [FilterDrops.RarityOf(probe)]).Select(r =>
                {
                    var d = FilterDrops.Typical(probe, r, place);
                    if (gear && r != "Normal") d = d with { Tier = 3 };
                    var l = sim.Show(d);
                    return $"{(r == null ? "" : r.ToLowerInvariant() + " ")}{(l.Shown ? FilterShelves.Of(l).ToString() : "HIDDEN")} ({l.By?.Tag ?? "no rule"})";
                }));
                var (maps, camp) = (Seen(FilterPlace.Maps), Seen(FilterPlace.Campaign));
                sb.Append($"{cat}\t{type}\t{b.Class}\t{cls}\t{b.DropLevel}\t{b.Id}\t{maps}\t{camp}\n");
                var key = $"{cat} | {cls} | maps: {maps}";
                if (!byOutcome.TryGetValue(key, out var list)) byOutcome[key] = list = [];
                list.Add($"{type} ({b.DropLevel})");
            }
        }
        File.WriteAllText(Path.Combine(outDir, "C_new_items.tsv"), sb.ToString());
        Console.WriteLine($"== C. trade items not on the filter page: {byOutcome.Values.Sum(l => l.Count)} that can fall; left out: {string.Join(", ", skipped.Select(k => $"{k.Value} {k.Key}"))}");
        foreach (var (key, list) in byOutcome) Console.WriteLine($"   C\t{list.Count}\t{key}\t{string.Join("; ", list.Take(12))}{(list.Count > 12 ? $"; and {list.Count - 12} more" : "")}");
    }
}
