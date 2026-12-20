using System.Diagnostics;
using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-every &lt;filter&gt; ... (round 66, after his two tablets could not be saved, 12-17 21:01 UTC): everything the Loot filter page can be used for, tried on
/// each filter: every item on every shelf, in maps, in the campaign and in both, alone and with the uniques and casters set too; every base of gear from every tier
/// and item level; then mixes with hidden brackets. Each is built and dropped through as the page's own check does. Reads only.
/// </summary>
static class FilterEveryCommand
{
    public static int Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: on a copy of the data folder only."); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var bad = 0;
        foreach (var path in args)
        {
            var (file, _) = FilterNames.Repair(FilterFile.Load(path), items.Names, renames);
            Console.WriteLine($"{file.Name}: {file.Rules.Count} rules, {file.Header("TYPE")}");
            bad += new Trial(file, items).All();
        }
        Console.WriteLine(bad == 0 ? "filter-every: all ok" : $"filter-every: {bad} FAILED");
        return bad == 0 ? 0 : 1;
    }

    sealed class Trial(FilterFile file, FilterItems items)
    {
        static readonly FilterPlace[][] Places = [[FilterPlace.Maps], [FilterPlace.Campaign], [FilterPlace.Maps, FilterPlace.Campaign]];
        int _bad, _tried;

        public int All()
        {
            var clock = Stopwatch.StartNew();
            var loot = items.All.Where(i => i.Drops && !i.ByRarity).ToList();
            var uniques = items.Of(FilterKind.Uniques).Where(i => i.Drops).ToList();
            var casters = items.All.Where(i => i.Drops && i.ByBracket).ToList();
            var gear = items.All.Where(i => i.Drops && i.ByRarity).ToList();
            foreach (var shelf in FilterShelves.Choices)
                foreach (var p in Places)
                {
                    var where = p.Length == 2 ? "both places" : p[0].ToString();
                    var all = loot.SelectMany(i => p.Select(x => new FilterWish(i.Name, null, x, shelf))).ToList();
                    Try($"all {loot.Count} items on {shelf}, {where}", all);
                    var rest = uniques.SelectMany(i => p.Select(x => new FilterWish(i.Name, "Unique", x, shelf))).Concat(casters.SelectMany(i => i.RaritiesInBrackets.SelectMany(r => p.Select(x => new FilterWish(i.Name, r, x, shelf))))).ToList();
                    Try($"{uniques.Count} uniques and {casters.Count} casters on {shelf}, {where}", rest);
                    if (p.Length == 2) Try($"all of them on {shelf}, {where}", [.. all, .. rest]);
                }
            // Gear, as the table's bar and its look list set it.
            foreach (var p in Places)
                foreach (var level in new int?[] { null, 79, 82 })
                    foreach (var tier in new int?[] { null, 1, 3, 5 })
                    {
                        if (level != null && tier != null) continue;
                        var all = gear.SelectMany(i => i.RaritiesShown.Where(r => tier == null || i.HasTiers && r is "Magic" or "Rare").SelectMany(r => p.Select(x => new FilterWish(i.Name, r, x, FilterShelf.AsIs) { FromLevel = level, FromTier = tier, HideBelow = level != null || tier != null }))).ToList();
                        Try($"all gear shown{(level == null ? "" : $" from item level {level}")}{(tier == null ? "" : $" from tier {tier}")}, {(p.Length == 2 ? "both places" : p[0])}", all);
                    }
            // Every base split in two by item level, in maps, as a right-click on the brackets view does (FilterSplit, Dillon 12-18 01:19 UTC): split alone, its
            // halves over the brackets, and split over settings of every sort.
            var start = new FilterSim(file);
            var cuts = gear.SelectMany(i => i.RaritiesInBrackets.Where(r => FilterSplit.CanSplit(i, r, FilterPlace.Maps)).Select(r => (Item: i, Rarity: r))).ToList();
            FilterWish Cut((FilterItem Item, string Rarity) c, FilterWish? w = null) => FilterSplit.Split(w, c.Item, c.Rarity, FilterPlace.Maps, FilterWhen.Of(start, c.Item, c.Rarity, FilterPlace.Maps));
            Try($"all {cuts.Count} gear bases and rarities split by item level", cuts.Select(c => Cut(c)).ToList());
            Try("all of them split, the upper half in Jackpot, the lower hidden", cuts.Select(c => FilterSplit.Put(FilterSplit.Put(Cut(c), true, FilterShelf.Jackpot), false, FilterShelf.Hidden)).ToList());
            var shelves = FilterShelves.Choices.Append(FilterShelf.AsIs).ToArray();
            Try("all of them split, both halves over every bracket", cuts.Select((c, n) => FilterSplit.Put(FilterSplit.Put(Cut(c), true, shelves[n % shelves.Length]), false, shelves[n * 5 / 3 % shelves.Length])).ToList());
            var roll = new Random(82);
            Try("all of them split over settings of every sort", cuts.Select(c =>
            {
                var shelf = roll.Next(3) == 0 ? FilterShelf.AsIs : FilterShelves.Choices[roll.Next(FilterShelves.Choices.Length)];
                var limited = shelf != FilterShelf.Hidden && roll.Next(2) == 0;
                int? tier = limited && c.Item.HasTiers && c.Rarity != "Normal" ? roll.Next(1, 6) : null;
                var was = roll.Next(4) == 0 ? null : new FilterWish(c.Item.Name, c.Rarity, FilterPlace.Maps, shelf) { FromTier = tier, FromLevel = limited && tier == null ? roll.Next(65, 83) : null, HideBelow = limited && roll.Next(2) == 0 };
                var cut = Cut(c, was);
                return roll.Next(3) switch { 0 => cut, 1 => FilterSplit.Put(cut, true, FilterShelves.Choices[roll.Next(FilterShelves.Choices.Length)]), _ => FilterSplit.Put(cut, false, FilterShelves.Choices[roll.Next(FilterShelves.Choices.Length)]) };
            }).ToList());
            // Anything anywhere, some brackets hidden.
            for (var seed = 1; seed <= 16; seed++)
            {
                var dice = new Random(seed);
                var set = new List<FilterWish>();
                foreach (var i in items.All.Where(i => i.Drops))
                    foreach (var r in i.ByRarity ? i.RaritiesShown.Cast<string?>() : i.Rarities.Contains('U') && items.Uniques.ContainsKey(i.Name) ? [null, "Unique"] : [null])
                        foreach (var p in Places[2])
                        {
                            if (dice.Next(3) != 0) continue;
                            var shelf = i.ByRarity && !i.ByBracket && r != "Unique" && dice.Next(3) != 0 ? FilterShelf.AsIs : FilterShelves.Choices[dice.Next(FilterShelves.Choices.Length)];
                            var limited = r is "Normal" or "Magic" or "Rare" && shelf != FilterShelf.Hidden && i.ByRarity && dice.Next(2) == 0;
                            int? tier = limited && i.HasTiers && r != "Normal" ? dice.Next(1, 6) : null;
                            set.Add(new(i.Name, r, p, shelf) { FromTier = tier, FromLevel = limited && tier == null ? dice.Next(65, 83) : null, HideBelow = limited && (shelf == FilterShelf.AsIs || dice.Next(2) == 0) });
                        }
                var off = new HashSet<BracketOff>();
                for (var n = 0; n < seed; n++)
                {
                    var kind = new[] { FilterKind.Currency, FilterKind.Essences, FilterKind.Catalysts, FilterKind.Omens, FilterKind.Runes, FilterKind.UncutGems, FilterKind.LineageGems, FilterKind.Waystones, FilterKind.Keys, FilterKind.Uniques }[dice.Next(10)];
                    off.Add(new(kind, null, kind == FilterKind.Uniques ? "Unique" : null, FilterShelves.Choices[dice.Next(6)], Places[2][dice.Next(2)]));
                }
                Try($"mix {seed}: {set.Count} settings, {off.Count} hidden brackets", set, off);
            }
            Console.WriteLine($"  {_tried - _bad} of {_tried} ok in {clock.Elapsed.TotalSeconds:0} s");
            return _bad;
        }

        void Try(string what, List<FilterWish> set, IReadOnlyCollection<BracketOff>? off = null)
        {
            _tried++;
            var borders = new LevelBorders();
            var shown = FilterBuilder.Build(file, items, set, "x.filter", null, borders, off?.Count ?? 0);
            var made = BracketOff.Into(shown, items, off ?? []);
            var check = FilterChecker.Run(file, shown, made, items, set, null, borders, off ?? []);
            if (check.Right) return;
            _bad++;
            Console.WriteLine($"  FAIL {what}: {check.MissCount} wrong" + string.Join("", check.Misses.GroupBy(m => (m.Item, m.Rarity)).Take(8).Select(g => $"\n       {g.First()}")) + string.Join("", check.Faults.Take(3).Select(f => "\n       " + f)));
        }
    }
}
