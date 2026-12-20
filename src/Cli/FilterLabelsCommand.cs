using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-labels &lt;filter&gt; &lt;size %&gt; &lt;smallest pile in maps, or -&gt; &lt;in the campaign, or -&gt; [out.filter] (round 71). Dillon 12-18 03:52 UTC: "We need to
/// build something in to scale the actual item box sizes, like globally. And then we need to build something in to scale the how small of a gold pile you're
/// willing to see." The file the game would read (FilterLabels.Into) against the filter: the game would load it; every drop of every item shows or not as before,
/// in the same bracket, its label at the share of its size; every pile of gold at every area level shows from his smallest up, or as the filter has it where
/// he set none, in the filter's own gold look. Reads only; writes only the out file.
/// </summary>
static class FilterLabelsCommand
{
    public static int Run(string[] args)
    {
        if (args.Length < 4) { Console.WriteLine("filter-labels <filter> <size %> <smallest pile in maps, or -> <in the campaign, or -> [out.filter]"); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var (file, _) = FilterNames.Repair(FilterFile.Load(args[0]), items.Names, renames);
        int? Pile(string s) => s == "-" ? null : int.Parse(s);
        var labels = new FilterLabels { Size = int.Parse(args[1]), GoldMaps = Pile(args[2]), GoldCampaign = Pile(args[3]) };
        var made = labels.Into(file);
        if (args.Length > 4) File.WriteAllText(args[4], made.Text);
        var bad = 0;
        void Say(bool ok, string words) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + words); }
        var (was, now) = (new FilterSim(file), new FilterSim(made));
        Console.WriteLine($"labels at {labels.Size}%, gold piles from {labels.GoldMaps?.ToString() ?? "the filter's own"} in maps and {labels.GoldCampaign?.ToString() ?? "the filter's own"} in the campaign; {file.Rules.Count} rules, {made.Rules.Count} after");
        foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
            Console.WriteLine($"     smallest pile shown {(place == FilterPlace.Maps ? "in maps" : "in the campaign")}: the filter's own {FilterLabels.OwnWords(file, was, place)}; after {FilterLabels.OwnWords(made, now, place)}");
        var faults = FilterChecker.Faults(made, items.Names);
        Say(faults.Count == 0 && FilterNames.Unknown(made, items.Names).Count == 0, "nothing in it the game would refuse" + string.Concat(faults.Take(5).Select(f => "; " + f)));
        Say(made.Rules.Count(r => r.Type is var t && (t == FilterShelves.OwnType + "->gold" || t == FilterShelves.OwnType + "->labels")) == made.Rules.Count - file.Rules.Count,
            $"the filter's {file.Rules.Count} rules kept, {made.Rules.Count - file.Rules.Count} put before them");

        // Every drop of every item, as before but for its size.
        var (drops, wrong) = (0, new List<string>());
        var sizes = new SortedDictionary<int, int>();
        foreach (var item in items.All)
            foreach (var rarity in item.ByRarity ? new string?[] { "Normal", "Magic", "Rare" }.Where(r => item.Rarities.Contains(r![0])) : new string?[] { null })
                foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                    foreach (var d in FilterDrops.Ordinary(item, rarity, place).Concat(item.Kind is FilterKind.Currency or FilterKind.Runes ? FilterDrops.Ordinary(item, rarity, place).Select(x => x with { Stack = 20 }) : Enumerable.Empty<FilterDrop>()))
                    {
                        drops++;
                        var (a, b) = (was.Show(d), now.Show(d));
                        var why = a.Shown != b.Shown ? (b.Shown ? "shown now" : "hidden now")
                            : !a.Shown ? null
                            : FilterShelves.Of(a) != FilterShelves.Of(b) ? $"{FilterShelves.Of(a)} before, {FilterShelves.Of(b)} now"
                            : (a.Text, a.Border, a.Back, a.Sound, a.Effect, a.Icon) != (b.Text, b.Border, b.Back, b.Sound, b.Effect, b.Icon) ? "its look changed"
                            : b.Font != labels.Scale(a.Font ?? FilterLabels.GameSize) && !(labels.Size == 100 && a.Font == b.Font) ? $"size {a.Font?.ToString() ?? "none"} became {b.Font?.ToString() ?? "none"}" : null;
                        if (a.Shown && b.Font is { } f) sizes[f] = sizes.GetValueOrDefault(f) + 1;
                        if (why != null && wrong.Count < 2000) wrong.Add($"{item.Name} {rarity} area {d.AreaLevel} item level {d.ItemLevel}: {why}");
                    }
        Say(wrong.Count == 0, $"{drops} drops of {items.All.Count} items: as before, each label at {labels.Size}% of its size" + string.Concat(wrong.Take(8).Select(w => "; " + w)));
        Console.WriteLine("     label sizes after (size: drops shown): " + string.Join(", ", sizes.Select(s => $"{s.Key}: {s.Value}")));

        // Every pile of gold at every area level.
        var piles = FilterLabels.Piles(file, labels.GoldMaps, labels.GoldCampaign).Concat([2, 5, 50, 150, 300, 3000]).Distinct().Order().ToList();
        var goldWrong = new List<string>();
        var gold = 0;
        foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
        {
            var own = FilterLabels.Areas(place).ToDictionary(a => a, a => FilterLabels.SmallestShown(was, FilterLabels.Piles(file), a));
            foreach (var area in FilterLabels.Areas(place))
                foreach (var p in piles)
                {
                    gold++;
                    var (a, b) = (was.Show(FilterLabels.Gold(p, area)), now.Show(FilterLabels.Gold(p, area)));
                    var want = labels.GoldIn(place) is { } n ? p >= n : a.Shown;
                    // Its look: the filter's own where it showed it; the look of the filter's smallest pile there where it did not.
                    var like = a.Shown ? a : own[area] is { } o ? was.Show(FilterLabels.Gold(o, area)) : FilterLabels.Areas(place).Select(x => own[x]).OfType<int>().Any() ? null : a;
                    var why = b.Shown != want ? (b.Shown ? "shown" : "hidden")
                        : !b.Shown || like == null ? null
                        : (like.Text, like.Border, like.Back, like.Sound, like.Effect, like.Icon) != (b.Text, b.Border, b.Back, b.Sound, b.Effect, b.Icon) ? $"a look not the filter's ({b.By?.Tag})"
                        : b.Font != labels.Scale(like.Font ?? FilterLabels.GameSize) && !(labels.Size == 100 && like.Font == b.Font) ? $"size {b.Font}" : null;
                    if (why != null && goldWrong.Count < 500) goldWrong.Add($"{p} gold at area {area}: {why} (the filter's own: {(a.Shown ? "shown" : "hidden")})");
                }
        }
        Say(goldWrong.Count == 0, $"{gold} piles of gold at every area level: from his smallest up, or as the filter has them where he set none, in its own gold look" + string.Concat(goldWrong.Take(8).Select(w => "; " + w)));
        Console.WriteLine(bad == 0 ? "filter-labels: all ok" : $"filter-labels: {bad} FAILED");
        return bad == 0 ? 0 : 1;
    }
}
