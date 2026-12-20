namespace PoE2PriceTool.Filters;

/// <summary>One step of a piece of gear's bar: an item level or an unidentified tier, from which it can be shown.</summary>
public sealed record GearStep(string Label, int? FromLevel = null, int? FromTier = null);

/// <summary>What a step shows now: nothing, some of its drops, all of them; or Never: no drop of the base falls in it, because the base first drops higher up (a
/// Maji Talisman, level 79, has no "any" or "75").</summary>
public enum GearShow { Off, Some, On, Never }

/// <summary>
/// A base's four settings as the page draws them: white by item level, magic and rare by tier, unique on or off. Dillon 12-17 03:42 UTC: "I want to see these all
/// in if there are normals, or I want to see these in magics. I don't want to see these in rares unless they're tier 5, and then or I want to see this unique.
/// That being like the big configuration point." / "And then item level does impact."
/// </summary>
public static class FilterGear
{
    // CLAUDE-CHOICE(gear-level-steps): the item levels where the best modifiers open on white bases and flasks (75, 79, 81, 82) | IMPLIES: any other item level is
    // set in words, through the agent; the page then shows its nearest steps.
    static readonly GearStep[] Levels = [new("any"), new("75", 75), new("79", 79), new("81", 81), new("82", 82)];
    static readonly GearStep[] Tiers = [new("1"), new("2", null, 2), new("3", null, 3), new("4", null, 4), new("5", null, 5)];
    static readonly GearStep[] Whole = [new("")];

    /// <summary>The steps of one rarity of a base. In the campaign, and for uniques and jewels, it is shown or it is not.</summary>
    public static IReadOnlyList<GearStep> Steps(FilterItem item, string rarity, FilterPlace place) =>
        place == FilterPlace.Campaign || rarity == "Unique" || item.Kind == FilterKind.Jewels ? Whole : item.HasTiers && rarity is "Magic" or "Rare" ? Tiers : Levels;

    static int StepOf(IReadOnlyList<GearStep> steps, FilterDrop d)
    {
        for (var i = steps.Count - 1; i > 0; i--) if (steps[i].FromTier is { } t ? d.Tier >= t : d.ItemLevel >= steps[i].FromLevel) return i;
        return 0;
    }

    /// <summary>
    /// What each step shows in this filter. A step nothing falls in (a base that starts at item level 80 has no 75) is Never, drawn dark and apart from the rest:
    /// Dillon 12-17 22:04 UTC, of a Maji Talisman: "when I click 79, it just fills out 75 in any" / "I can't just make it 79 and above." It was 79 and above, but
    /// the steps below its drop level read as the next one up, so the bar looked like "any".
    /// </summary>
    public static GearShow[] Shows(FilterSim sim, FilterItem item, string rarity, FilterPlace place)
    {
        var steps = Steps(item, rarity, place);
        var (shown, all) = (new int[steps.Count], new int[steps.Count]);
        foreach (var d in FilterDrops.Ordinary(item, rarity, place))
        {
            var at = StepOf(steps, d);
            all[at]++;
            if (sim.Show(d).Shown) shown[at]++;
        }
        var made = new GearShow[steps.Count];
        for (var i = steps.Count - 1; i >= 0; i--)
            made[i] = all[i] == 0 ? all.Skip(i + 1).Any(n => n > 0) ? GearShow.Never : GearShow.Off : shown[i] == 0 ? GearShow.Off : shown[i] == all[i] ? GearShow.On : GearShow.Some;
        return made;
    }

    /// <summary>The step it is shown from, when every step above shows too and none below does; null when it is not that plain.</summary>
    public static int? From(IReadOnlyList<GearShow> shows)
    {
        var from = shows.Count;
        while (from > 0 && shows[from - 1] is GearShow.On or GearShow.Never) from--;
        while (from < shows.Count && shows[from] == GearShow.Never) from++;
        return from < shows.Count && shows.Take(from).All(s => s is GearShow.Off or GearShow.Never) ? from : null;
    }

    /// <summary>
    /// The setting a step stands for: shown from there up, not shown below; no step: not shown at all.
    /// The look is the caller's: the loot filter page passes the bracket the base shows in now (his words 12-17: "I don't actually want to jump them up to
    /// higher tiers."), and AsIs, the filter's own look, only for a base not shown at all.
    /// </summary>
    public static FilterWish Wish(FilterItem item, string rarity, FilterPlace place, int? step, FilterShelf look = FilterShelf.AsIs)
    {
        if (step is not { } at) return new FilterWish(item.Name, rarity, place, FilterShelf.Hidden);
        var s = Steps(item, rarity, place)[at];
        return new FilterWish(item.Name, rarity, place, look) { FromLevel = s.FromLevel, FromTier = s.FromTier, HideBelow = s.FromLevel != null || s.FromTier != null };
    }

    /// <summary>
    /// The bracket a base's rarity shows in now, as the brackets view places it (placed: the filter with every bracket on, so a bracket he hid still
    /// counts); AsIs, the filter's own look, only for a base not shown at all. The bracket his setting names wins.
    /// CLAUDE-CHOICE(bar-keeps-its-bracket): the whole base takes that bracket, every tier it shows | IMPLIES: tiers the filter made louder than the
    /// lowest one shown (NeverSink's tier 4 and 5 sceptres in Fine over tier 2 in Quiet) take the base's bracket; a drag to another bracket still moves it.
    /// </summary>
    public static FilterShelf BracketNow(FilterSim? placed, FilterWish? wish, FilterItem item, string rarity, FilterPlace place)
    {
        if (wish is { Shelf: not (FilterShelf.Hidden or FilterShelf.AsIs) }) return wish.Shelf;
        if (placed is null) return FilterShelf.AsIs;
        var now = FilterWhen.Of(placed, item, rarity, place);
        var shelf = FilterShelves.Of(now.Look);
        return now.Shows && shelf is not (FilterShelf.New or FilterShelf.Hidden) ? shelf : FilterShelf.AsIs;
    }
}
