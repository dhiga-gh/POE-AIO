namespace PoE2PriceTool.Filters;

/// <summary>
/// A whole bracket switched off. Dillon 12-17 06:53 UTC: "we need to be able to hide entire brackets. So you need like an I symbol, and then it grays out all of
/// the items within it. So if I wanted to hide like good, for example, then I would click the button and it would hide it."
/// The items stay in their bracket, so one click brings all of them back as they were.
/// CLAUDE-CHOICE(bracket-off-scope): one kind's bracket (for wands, sceptres and staves one class's), where the maps / campaign switch stands | IMPLIES: hiding
/// Good under Currency leaves Good under Runes, and Good in the campaign, as they are.
/// CLAUDE-CHOICE(bracket-off-louder): what is hidden is every drop that shows with that bracket's look | IMPLIES: a big stack of an item in Good still shows
/// when the filter puts big stacks in a louder bracket; hide that bracket too, or put the item in Hidden.
/// </summary>
/// <param name="Class">For the classes laid out in brackets by themselves ("Wands"); null for a whole kind.</param>
/// <param name="Rarity">"Normal", "Magic" or "Rare" for those classes, "Unique" for the uniques; null for what has no rarity.</param>
public sealed record BracketOff(FilterKind Kind, string? Class, string? Rarity, FilterShelf Shelf, FilterPlace Place)
{
    /// <summary>The tag its rules carry in the file.</summary>
    public const string OwnType = FilterShelves.OwnType + "-off";

    public bool Holds(FilterItem item, string? rarity) =>
        FilterStyles.Group(item, rarity) is var (kind, group) && kind == Kind && group == Rarity && (Class == null || Class == item.Class);

    string Words => $"the {Shelf} bracket of {(Class ?? FilterItem.KindName(Kind)).ToLowerInvariant()} is hidden";

    /// <summary>Is this drop in a bracket that is off?</summary>
    public static bool Hides(IReadOnlyCollection<BracketOff> off, FilterItem item, string? rarity, FilterPlace place, FilterLook look) =>
        look.Shown && off.Count > 0 && FilterShelves.Of(look) is var shelf && off.Any(o => o.Shelf == shelf && o.Place == place && o.Holds(item, rarity));

    /// <summary>
    /// The pass over a finished filter before the exceptional looks (FilterExceptionalLooks), the last: just before each rule that shows something in a bracket that is off stands a copy of it that hides exactly that -
    /// the rule's own conditions, narrowed to the bracket's items and to maps or the campaign. Nothing already in the file is changed or taken out.
    /// </summary>
    public static FilterFile Into(FilterFile shown, FilterItems items, IReadOnlyCollection<BracketOff> off) => FilterExceptionalLooks.Into(Hide(shown, items, off), items);

    /// <summary>The hiding alone, without the exceptional looks that follow it (FilterExceptionalLooks).</summary>
    public static FilterFile Hide(FilterFile shown, FilterItems items, IReadOnlyCollection<BracketOff> off)
    {
        if (off.Count == 0) return shown;
        var sim = new FilterSim(shown);
        var shelves = off.Select(o => o.Shelf).ToHashSet();
        var mayFit = items.All.SelectMany(i => FilterDrops.Rarities(i).Select(r => (Item: i, Rarity: r))).Select(d => (d.Item, d.Rarity, Off: off.Where(o => o.Holds(d.Item, d.Rarity)).ToList()))
            .Where(d => d.Off.Count > 0).ToList();
        var lines = new List<string>(shown.Lines.Count + 500);
        var heads = shown.Rules.ToDictionary(r => r.FirstLine);
        for (var i = 0; i < shown.Lines.Count; i++)
        {
            if (heads.TryGetValue(i, out var rule) && rule is { On: true, Hides: false, Continues: false } && FilterShelves.Of(rule) is var shelf && shelves.Contains(shelf))
                lines.AddRange(Copies(rule, shelf));
            lines.Add(shown.Lines[i].TrimEnd('\r'));
        }
        return FilterFile.Parse(shown.Name, string.Join(shown.NewLine, lines));

        IEnumerable<string> Copies(FilterRule rule, FilterShelf shelf)
        {
            var maps = LevelBorders.Areas(rule, 65, 100);
            var campaign = LevelBorders.Areas(rule, 1, 64);
            // What the rule decides of each bracket that is off, and in which places it is off.
            var hit = mayFit.Where(d => d.Off.Any(o => o.Shelf == shelf) && sim.Fits(rule, d.Item, d.Rarity)).SelectMany(d => d.Off.Where(o => o.Shelf == shelf).GroupBy(o => (o.Kind, o.Class, o.Rarity))
                .Select(g => (Group: g.Key, In: (Maps: maps && g.Any(o => o.Place == FilterPlace.Maps), Campaign: campaign && g.Any(o => o.Place == FilterPlace.Campaign)), d.Item, d.Rarity, Off: g.First())))
                .Where(h => h.In.Maps || h.In.Campaign).GroupBy(h => (h.Group.Kind, h.Group.Class, h.In, Guard: FilterExceptional.Guard(h.Item, h.Rarity))).ToList();
            foreach (var g in hit)
            {
                var gear = g.First().Group.Rarity != null;
                var by = g.Key.Kind == FilterKind.Uniques ? "" : gear || g.Key.Kind == FilterKind.Waystones ? "Class" : "BaseType";
                yield return $"Hide # POE AIO: {g.First().Off.Words} $type->{OwnType} $tier->{shelf.ToString().ToLowerInvariant()}";
                foreach (var c in rule.Conditions) if (c.Key != by && !(gear && c.Key == "Rarity")) yield return "\t" + FilterBuilder.Written(c);
                // An exceptional piece passes, with its bracket hidden too (Dillon 12-17: "if an item's exceptional, especially exceptional sockets, you should always show it").
                foreach (var s in g.Key.Guard.Split('\n', StringSplitOptions.RemoveEmptyEntries)) yield return "\t" + s;
                // Off in one place only: the copy keeps to it, unless the rule does already.
                if (g.Key.In is { Maps: true, Campaign: false } && campaign) yield return "\tAreaLevel >= 65";
                if (g.Key.In is { Maps: false, Campaign: true } && maps) yield return "\tAreaLevel <= 64";
                if (gear) yield return "\tRarity " + string.Join(' ', FilterItem.AllRarities.Where(r => g.Any(h => h.Rarity == r)));
                if (by == "Class") yield return "\tClass == " + FilterBuilder.Quoted(g.Select(h => h.Item.Class).Distinct().Order(StringComparer.Ordinal));
                if (by == "BaseType")
                    yield return "\t" + (g.Key.Kind == FilterKind.UncutGems ? "BaseType " + FilterBuilder.Quoted(g.Select(h => FilterBuilder.Short(h.Item)).Distinct().Order(StringComparer.Ordinal))
                        : "BaseType == " + FilterBuilder.Quoted(g.Select(h => h.Item.Name).Distinct().Order(StringComparer.Ordinal)));
                yield return "";
            }
        }
    }
}
