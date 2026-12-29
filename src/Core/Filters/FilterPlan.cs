using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoE2PriceTool.Filters;

/// <summary>Where a setting counts: in maps (area level 65 and up) or in the campaign (64 and below), NeverSink's own line between the two.</summary>
public enum FilterPlace { Maps, Campaign }

/// <summary>
/// One thing he set: this item, in this rarity, in this place, goes on this shelf. An item, rarity and place have one setting at most, so nothing is ever set
/// in two places (Dillon 12-17 03:03 UTC: "I don't want so many places referencing the same items").
/// </summary>
public sealed record FilterWish(string Item, string? Rarity, FilterPlace Place, FilterShelf Shelf)
{
    /// <summary>Only from this item level on.</summary>
    public int? FromLevel { get; init; }
    /// <summary>Only from this unidentified tier on (magic and rare gear, 1 to 5).</summary>
    public int? FromTier { get; init; }
    /// <summary>Below those: not shown (true), or as the filter it started from has it (false).</summary>
    public bool HideBelow { get; init; }
    /// <summary>
    /// A base split in two by item level (FilterSplit, Dillon 12-18 01:19 UTC): the bracket of the drops below FromLevel - Hidden, not shown; AsIs, as the filter
    /// it started from has it; any other, shown with that bracket's look. Null: not split, HideBelow decides, as in the files saved before it.
    /// </summary>
    public FilterShelf? Below { get; init; }
    /// <summary>
    /// A split base's lower half starts at this item level: a setting "from item level 75" split at 82 keeps 75 to 81 in its bracket, and below 75 as it was
    /// (hidden when HideBelow). Null: the lower half is every drop below FromLevel.
    /// </summary>
    public int? BelowFrom { get; init; }

    /// <summary>Parts split out of the base (FilterPart), each in a bracket of its own; the first that covers a drop decides it. Null: none.</summary>
    public List<FilterPart>? Parts { get; init; }
    /// <summary>Only its parts are set: the rest of the base is as the filter has it, as if nothing were set for it (Shelf and the limits then mean nothing).</summary>
    public bool OnlyParts { get; init; }

    /// <summary>
    /// No drop of it below this item level shows, whatever else is set for it (Dillon 12-18 05:06 UTC: "for like all of the caster stuff, so dueling wands,
    /// scepters, and staves, I actually don't want to see any of them below eye level 81 ... So I suggest we add a column to the table that just says minimum eye
    /// level and applies to all of them. And like applies to all dueling wands. And then you would set it for each one of them."). Set from the table's column on
    /// a base's white, magic and rare at once; an exceptional piece still shows (his 12-17 rule). Null: none.
    /// </summary>
    public int? MinLevel { get; init; }
    /// <summary>A drop lies under its minimum item level.</summary>
    public bool Floors(FilterDrop d) => MinLevel is { } m && d.ItemLevel < m;
    /// <summary>Nothing is set: no whole base, no part, no minimum.</summary>
    [JsonIgnore] public bool Empty => OnlyParts && Parts is not { Count: > 0 } && MinLevel == null;

    [JsonIgnore] public (string, string?, FilterPlace) Key => (Item, Rarity, Place);
    /// <summary>Split in two by item level: below FromLevel lies in Below.</summary>
    [JsonIgnore] public bool IsSplit => Below != null && FromLevel != null;
    /// <summary>
    /// Its parts with one more: a part over the same drops is replaced, and the parts stand narrowest first, so a part split out of another wins for its drops.
    /// CLAUDE-CHOICE(parts-narrowest-first): the part from the higher item level first, at the same level the one from the higher tier | IMPLIES: "82 and up,
    /// tiers 4 and 5" split out after "81 and up" takes its drops from it; two parts neither of which lies inside the other ("82 and up" and "tier 5") share
    /// their common drops by the higher item level.
    /// </summary>
    public List<FilterPart> WithPart(FilterPart part) =>
        [.. (Parts ?? []).Where(p => (p.FromLevel, p.FromTier) != (part.FromLevel, part.FromTier)).Append(part).OrderByDescending(p => p.FromLevel ?? 0).ThenByDescending(p => p.FromTier ?? 0)];

    /// <summary>The part that decides a drop; null when no part covers it.</summary>
    public FilterPart? PartOf(FilterDrop d) => Parts?.FirstOrDefault(p => p.Covers(d));

    public override string ToString() => (OnlyParts ? $"{Item}{(Rarity == null ? "" : " " + Rarity.ToLowerInvariant())} {(Place == FilterPlace.Maps ? "in maps" : "in the campaign")}: as the filter has it" + PartWords : Whole + PartWords)
        + (MinLevel is { } m ? $"; nothing below item level {m}" : "");

    string PartWords => Parts is { Count: > 0 } p ? "; " + string.Join("; ", p.Select(x => $"part {x.Words}: {FilterSplit.Words(x.Shelf)}")) : "";

    string Whole => $"{Item}{(Rarity == null ? "" : " " + Rarity.ToLowerInvariant())} {(Place == FilterPlace.Maps ? "in maps" : "in the campaign")}: {Shelf}"
        + (FromLevel is { } l ? $" from item level {l}" : "") + (FromTier is { } t ? $" from tier {t}" : "")
        + (IsSplit ? $", below item level {FromLevel} {FilterSplit.Words(Below!.Value)}" + (BelowFrom is { } f ? $" from item level {f}" : "")
            + (!HideBelow ? "" : (BelowFrom, FromTier) switch { ({ } b, null) => $", not shown below item level {b}", ({ } b, _) => $", not shown below item level {b} or below the tier", (null, not null) => ", not shown below the tier", _ => "" })
            : HideBelow && (FromLevel ?? FromTier) != null ? ", not shown below" : "");
}

/// <summary>
/// A part split out of a base: its drops from an item level, from an unidentified tier, or both, in a bracket of their own. Dillon 12-18 04:15 UTC: "it pulls up
/// a little pop-up with the item settings, and you can split out a subset of the item. So, like, some tiers, like for dueling wand here, like a specific eye
/// level plus some tiers of it dropping would be an example for it." His T142 = A (12-18, "looks good for T141 and T142"): a part wins for the drops it covers.
/// </summary>
public sealed record FilterPart(int? FromLevel, int? FromTier, FilterShelf Shelf)
{
    public bool Covers(FilterDrop d) => (FromLevel is not { } l || d.ItemLevel >= l) && (FromTier is not { } t || d.Tier is { } at && at >= t);

    /// <summary>What it covers in words: "item level 82 and up, tiers 4 and 5", "every drop".</summary>
    [JsonIgnore] public string Words => (FromLevel, FromTier) switch
    {
        (null, null) => "every drop",
        ({ } l, null) => $"item level {l} and up",
        (null, { } t) => Tiers(t),
        ({ } l, { } t) => $"item level {l} and up, {Tiers(t)}",
    };

    /// <summary>What it covers in a few letters, for its tile: "82+ T4-5", "T5", "82+".</summary>
    [JsonIgnore] public string Short => string.Join(' ', new[] { FromLevel is { } l ? $"{l}+" : null, FromTier is { } t ? t == 5 ? "T5" : $"T{t}-5" : null }.OfType<string>()) is { Length: > 0 } s ? s : "all";

    static string Tiers(int t) => t switch { 5 => "tier 5", 4 => "tiers 4 and 5", _ => $"tiers {t} to 5" };
}

/// <summary>
/// How a bracket looks and sounds, where he changed it (Dillon 12-17 03:42 UTC: "being able to configure the sound that happens for the brackets too is
/// important, as well as how they look is very important"): the kind of loot, for gear its rarity, the shelf, and only the lines he changed - a filter's word
/// and its new value, or null for a line taken out.
/// </summary>
public sealed record FilterStyle(FilterKind Kind, string? Rarity, FilterShelf Shelf, Dictionary<string, string?> Set)
{
    [JsonIgnore] public (FilterKind, string?, FilterShelf) Key => (Kind, Rarity, Shelf);
}

/// <summary>One change, kept so it can be undone: what each key had before (null: nothing set).</summary>
public sealed record FilterStep(string Words, DateTime At, List<FilterStepEntry> Before)
{
    public List<FilterStyleEntry>? Styles { get; init; }
    /// <summary>The item level borders before this step, when it changed them.</summary>
    public LevelBorders? Borders { get; init; }
    /// <summary>The brackets that were hidden before this step, when it changed them.</summary>
    public List<BracketOff>? Off { get; init; }
    /// <summary>The label size and smallest gold piles before this step, when it changed them.</summary>
    public FilterLabels? Labels { get; init; }
    /// <summary>The louder brackets added before this step, when it changed them.</summary>
    public List<FilterTier>? Louder { get; init; }
}

/// <summary>A louder bracket above Jackpot (FilterShelves.Louder) he added on the page of one kind of loot (round 139).</summary>
public sealed record FilterTier(FilterKind Kind, FilterShelf Shelf);

public sealed record FilterStyleEntry(FilterKind Kind, string? Rarity, FilterShelf Shelf, FilterStyle? Was);

public sealed record FilterStepEntry(string Item, string? Rarity, FilterPlace Place, FilterWish? Was);

/// <summary>
/// One filter of his: what it is made from, what he set, and the file it is saved to. Dillon 12-17 06:53 UTC: "I don't know what filter you're editing right now
/// for the game. I don't know if you're making a new filter. It doesn't really say what the name of it is, or if you're making a new one".
/// </summary>
public sealed class FilterPlan
{
    /// <summary>Its name, which is its file's without ".filter"; null until he names it: then it is "POE AIO - (the filter it was made from)".</summary>
    public string? Name { get; set; }
    /// <summary>The file it was made from; null: the plan's own key names it (the plans made before a filter could have a name).</summary>
    public string? From { get; set; }
    public List<FilterWish> Wishes { get; set; } = [];
    public List<FilterStyle> Styles { get; set; } = [];
    /// <summary>The brackets he hid whole.</summary>
    public List<BracketOff> Off { get; set; } = [];
    public List<FilterStep> Steps { get; set; } = [];
    /// <summary>The file the finished filter was last saved to, its name only.</summary>
    public string? SavedAs { get; set; }
    public DateTime? SavedAt { get; set; }
    /// <summary>Round 126 (T174): the items the app placed by themselves where NeverSink's newest filter puts them, each once - one he moves or puts back
    /// afterwards stays as he left it. Older plans have none (an empty list).</summary>
    public List<string> PlacedNew { get; set; } = [];
    /// <summary>Round 139: the louder brackets above Jackpot he added, each on the page of its kind of loot. Older plans have none.</summary>
    public List<FilterTier> Louder { get; set; } = [];

    /// <summary>How many things he set.</summary>
    [JsonIgnore] public int Count => Wishes.Count + Styles.Count + Off.Count;

    /// <summary>
    /// His settings for a base the app listed by FilterBlade's spelling move to the game's (FilterItems.Spelled; 12-18, the game refusing "Legacy of Edyrns
    /// Tusks"). A setting already there under the game's spelling is kept as it is. Gives how many moved.
    /// </summary>
    public int Respell(IReadOnlyDictionary<string, string> spelled)
    {
        var moved = 0;
        for (var i = 0; i < Wishes.Count; i++)
            if (spelled.TryGetValue(Wishes[i].Item, out var now) && !Wishes.Any(w => w.Key == (now, Wishes[i].Rarity, Wishes[i].Place)))
            {
                Wishes[i] = Wishes[i] with { Item = now };
                moved++;
            }
        return moved;
    }
}

/// <summary>config/loot-filter.json: the filter he is working on, and what he set over each one.</summary>
public sealed class FilterPlans
{
    /// <summary>The key of the filter he works on.</summary>
    public string? Current { get; set; }
    /// <summary>His filters, each under a key that never changes: the name it was first given, or the file it was made from.</summary>
    public Dictionary<string, FilterPlan> Filters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The borders by item level, the same over every filter he works on.</summary>
    public LevelBorders Borders { get; set; } = new();

    /// <summary>The label size and the smallest gold piles shown, the same over every filter he works on (FilterLabels).</summary>
    public FilterLabels Labels { get; set; } = new();

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string FilePath => Paths.Config("loot-filter.json");

    /// <param name="splitsAsParts">The old right-click's splits made parts where that changes no drop (FilterSplit.AsParts); false only for the Cli's check of it.</param>
    public static FilterPlans Load(bool splitsAsParts = true)
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<FilterPlans>(File.ReadAllText(FilePath), Json) is { } p)
            {
                p.Filters = new(p.Filters, StringComparer.OrdinalIgnoreCase);
                if (splitsAsParts) p.SplitsAsParts();
                return p;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // Never thrown away: what he set is kept beside it under another name.
            Log.Error("Loot filter", $"{FilePath} could not be read; a copy is kept as loot-filter.broken.json", ex);
            try { File.Copy(FilePath, Paths.Config("loot-filter.broken.json"), overwrite: true); } catch (IOException) { }
        }
        return new FilterPlans();
    }

    /// <summary>Every split in every plan, and in the steps kept for undo, made parts where that changes no drop (FilterSplit.AsParts). Gives how many changed.</summary>
    public int SplitsAsParts()
    {
        var changed = 0;
        foreach (var plan in Filters.Values)
        {
            for (var i = 0; i < plan.Wishes.Count; i++)
                if (FilterSplit.AsParts(plan.Wishes[i]) is var now && !ReferenceEquals(now, plan.Wishes[i])) { plan.Wishes[i] = now; changed++; }
            foreach (var step in plan.Steps)
                for (var i = 0; i < step.Before.Count; i++)
                    if (step.Before[i].Was is { } was && FilterSplit.AsParts(was) is var now && !ReferenceEquals(now, was)) step.Before[i] = step.Before[i] with { Was = now };
        }
        return changed;
    }

    public void Save()
    {
        var tmp = FilePath + ".tmp";
        File.WriteAllText(Paths.EnsureParent(tmp), JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
