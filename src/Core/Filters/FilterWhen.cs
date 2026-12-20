namespace PoE2PriceTool.Filters;

/// <summary>When an item shows, in words, and the label it shows with: "item level 81 and up", "tier 3 and up", "always", "not shown".</summary>
public sealed record FilterWhen(FilterLook Look, string Words, bool Shows, int? FromLevel = null, int? FromTier = null)
{
    /// <param name="keep">Only these drops: one half of a split base (FilterSplit.Band), its look taken from a drop inside it nearest the typical one.</param>
    public static FilterWhen Of(FilterSim sim, FilterItem item, string? rarity, FilterPlace place, Func<FilterDrop, bool>? keep = null)
    {
        var drops = FilterDrops.Ordinary(item, rarity, place).Where(d => keep == null || keep(d)).Select(d => (Drop: d, Look: sim.Show(d))).ToList();
        if (drops.Count == 0) return new(new FilterLook { Shown = false }, "does not fall there", false);
        var shown = drops.Where(d => d.Look.Shown).ToList();
        var most = FilterDrops.Typical(item, rarity, place);
        var typical = keep == null ? sim.Show(most) : drops.OrderBy(d => d.Drop.Tier == most.Tier ? 0 : 1).ThenBy(d => Math.Abs(d.Drop.ItemLevel - most.ItemLevel)).First().Look;
        if (shown.Count == 0) return new(typical, "not shown", false);
        if (shown.Count == drops.Count) return new(typical, "always", true);
        // The loosest limit that holds for every drop past it.
        if (drops[0].Drop.Tier != null)
            for (var t = 1; t <= 5; t++)
                if (drops.Where(d => d.Drop.Tier >= t).ToList() is { Count: > 0 } up && up.All(d => d.Look.Shown))
                {
                    // Below that tier some may show by their item level alone (NeverSink's item level 82 rings).
                    var also = shown.Where(d => d.Drop.Tier < t).ToList();
                    var level = also.Count > 0 ? also.Min(d => d.Drop.ItemLevel) : (int?)null;
                    var all = level is { } l && drops.Where(d => d.Drop.ItemLevel >= l).All(d => d.Look.Shown);
                    return new(up.MinBy(d => (d.Drop.Tier, Math.Abs(d.Drop.ItemLevel - 79))).Look, (t == 5 ? "tier 5" : $"tier {t} and up") + (all ? $", any from item level {level}" : ""), true, FromTier: t);
                }
        if (place == FilterPlace.Maps)
        {
            var from = drops.Select(d => d.Drop.ItemLevel).Distinct().Order().FirstOrDefault(l => drops.Where(d => d.Drop.ItemLevel >= l).All(d => d.Look.Shown));
            if (from > 0) return new(drops.First(d => d.Drop.ItemLevel == from).Look, $"item level {from} and up", true, FromLevel: from);
        }
        else
        {
            var last = shown.Max(d => d.Drop.AreaLevel);
            var first = shown.Min(d => d.Drop.AreaLevel);
            if (drops.Where(d => d.Drop.AreaLevel >= first && d.Drop.AreaLevel <= last).All(d => d.Look.Shown))
                return new(shown[^1].Look, last >= 64 ? $"from area level {first}" : drops[0].Drop.AreaLevel >= first ? $"up to area level {last}" : $"area level {first} to {last}", true);
        }
        return new(shown[0].Look, "sometimes", true);
    }
}
