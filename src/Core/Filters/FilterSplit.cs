namespace PoE2PriceTool.Filters;

/// <summary>
/// A base split in two by item level, each half in a bracket of its own. Dillon 12-18 01:19 UTC: "Can you add a function that if I right-click base on this screen,
/// it splits it into a level 79 base and a level 82 base? Because sometimes, like, it's not every single one of them that I want to move to a different drop
/// screen, but I do want to move, like, level 82 bases to that screen for, like, boots and things. ... make it 82 for boots, 82 for all martial weapons,
/// including talismans, and 81 for wands, staffs, and scepters when you right-click it, because that's when their best mods drop."
/// One setting holds both halves: Shelf is the upper half's bracket, FromLevel the level it splits at, Below the lower half's bracket.
/// </summary>
public static class FilterSplit
{
    /// <summary>The martial weapons, talismans with them: every weapon but wands, staves, sceptres and quivers.</summary>
    static readonly HashSet<string> Martial = ["One Hand Maces", "Two Hand Maces", "One Hand Swords", "Two Hand Swords", "One Hand Axes", "Two Hand Axes", "Daggers",
        "Claws", "Spears", "Flails", "Quarterstaves", "Bows", "Crossbows", "Talismans", "Traps"];

    static readonly HashSet<string> Casters = ["Wands", "Staves", "Sceptres"];

    /// <summary>
    /// The level the classes he did not name split at: gloves, helmets, body armours, shields, bucklers, foci, quivers, rings, amulets, belts, flasks, charms, jewels.
    /// CLAUDE-CHOICE(split-level-others): 82, as boots and the martial weapons | IMPLIES: a right-click on a pair of gloves or a ring splits it at 82; the lead
    /// asked him (T140) whether these should be 82 or 81, and this line is all that changes.
    /// </summary>
    const int Others = 82;

    /// <summary>The item level a base of this class splits at: boots and the martial weapons 82, wands, staves and sceptres 81.</summary>
    public static int LevelOf(FilterItem item) => item.Class == "Boots" || Martial.Contains(item.Class) ? 82 : Casters.Contains(item.Class) ? 81 : Others;

    /// <summary>
    /// The base can be split in this rarity and place: gear in white, magic or rare that falls both below the level and at it or over.
    /// CLAUDE-CHOICE(split-in-maps-only): only in maps | IMPLIES: campaign drops are under item level 65 anyway, so a split there would have no upper half.
    /// </summary>
    public static bool CanSplit(FilterItem item, string? rarity, FilterPlace place)
    {
        if (place != FilterPlace.Maps || !item.ByRarity || rarity is not ("Normal" or "Magic" or "Rare")) return false;
        var at = LevelOf(item);
        var drops = FilterDrops.Ordinary(item, rarity, place).ToList();
        return drops.Any(d => d.ItemLevel >= at) && drops.Any(d => d.ItemLevel < at);
    }

    /// <summary>The drops of one half: those at the level or over it, or those below it.</summary>
    public static Func<FilterDrop, bool> Band(int at, bool upper) => upper ? d => d.ItemLevel >= at : d => d.ItemLevel < at;

    /// <summary>
    /// The setting that splits a base, both halves in the bracket the whole base was in.
    /// A base he never set is split as the filter has it, from the tier it shows from today; one the filter does not show at all is split into two hidden halves.
    /// A setting with no item level gives both halves its bracket. A setting from an item level under the split keeps its bracket in both halves, the lower
    /// half from its own level (BelowFrom), and below that as it was. A setting from the split level or over it is split at its own level, the lower half hidden
    /// when it hid what was below its level, else as the filter has it.
    /// CLAUDE-CHOICE(split-keeps-his-level): a base set "from item level 75" split at 82 keeps 75 to 81 in its bracket and below 75 as it was; one set from 82 or
    /// over is split at that level, not the class's | IMPLIES: a right-click changes nothing on the ground; boots set "from 84" split into 84+ and below 84, and
    /// a lower half put in a bracket takes only the drops from his level up (75 to 81), not those below it.
    /// CLAUDE-CHOICE(split-keeps-the-tier): a base he never set keeps the unidentified tier the filter shows it from, and one the filter does not show at all
    /// gives two hidden halves | IMPLIES: a split on its own changes nothing on the ground; without these the upper half would show the tiers, or the whole base,
    /// the filter hides.
    /// </summary>
    /// <param name="now">How the base shows now (FilterWhen.Of with every bracket on); used only when there is no setting.</param>
    /// <param name="at">The level to split at; null: the class's own (LevelOf).</param>
    public static FilterWish Split(FilterWish? wish, FilterItem item, string rarity, FilterPlace place, FilterWhen? now = null, int? at = null)
    {
        var level = at ?? LevelOf(item);
        if (wish == null)
            return now is { Shows: false } ? new FilterWish(item.Name, rarity, place, FilterShelf.Hidden) { FromLevel = level, Below = FilterShelf.Hidden }
                : new FilterWish(item.Name, rarity, place, FilterShelf.AsIs) { FromLevel = level, FromTier = now?.FromTier, Below = FilterShelf.AsIs };
        if (wish.FromLevel == null) return wish with { FromLevel = level, Below = wish.Shelf };
        if (wish.FromLevel < level) return wish with { FromLevel = level, Below = wish.Shelf, BelowFrom = wish.FromLevel };
        return wish with { Below = wish.HideBelow ? FilterShelf.Hidden : FilterShelf.AsIs };
    }

    /// <summary>One half of a split base put in a bracket.</summary>
    public static FilterWish Put(FilterWish split, bool upper, FilterShelf shelf) => upper ? split with { Shelf = shelf } : split with { Below = shelf };

    /// <summary>
    /// The two halves joined again: the whole base takes the bracket of the half he clicked, from the lower half's own level when it had one; null when that
    /// leaves nothing set (as the filter has it).
    /// CLAUDE-CHOICE(split-joins-to-clicked-half): the half clicked decides | IMPLIES: a right-click on the 82+ half in Jackpot puts the whole base in Jackpot, on
    /// the lower half in Hidden hides the whole base.
    /// </summary>
    public static FilterWish? Join(FilterWish wish, bool upper)
    {
        if (!wish.IsSplit) return wish;
        var shelf = upper ? wish.Shelf : wish.Below!.Value;
        if (shelf == FilterShelf.Hidden) return new FilterWish(wish.Item, wish.Rarity, wish.Place, FilterShelf.Hidden);
        var whole = wish with { Shelf = shelf, FromLevel = wish.BelowFrom, BelowFrom = null, Below = null, HideBelow = wish.HideBelow && (wish.FromTier ?? wish.BelowFrom) != null };
        return whole is { Shelf: FilterShelf.AsIs, HideBelow: false, FromLevel: null } ? null : whole;
    }

    /// <summary>
    /// A base split by the old right-click, made a part (his T142 = A, 12-18: "looks good for T141 and T142"; the drawing he passed said splits already made
    /// become parts): the upper half, from item level L and the tier, is a part in its bracket; the lower half is the whole base's setting, from the lower half's
    /// own level, with the same tier and the same hiding below. A split whose upper half is "as the filter has it" stays a split (a part is always in a bracket),
    /// and so does one whose lower half is "as the filter has it" unless nothing below it was hidden or limited.
    /// CLAUDE-CHOICE(splits-become-parts): every split the drops of which come out the same as parts is turned into parts when the plans load; the rest stay
    /// splits, shown and built as before | IMPLIES: his six splits of 12-18 (Dueling Wand and Rattling Sceptre at 81) show as a part each from then on, and the
    /// made filter is the same drop for drop (checked by the Cli's filter-parts before it went in).
    /// </summary>
    public static FilterWish AsParts(FilterWish w)
    {
        if (!w.IsSplit || w.Shelf == FilterShelf.AsIs) return w;
        var part = new FilterPart(w.FromLevel, w.FromTier, w.Shelf);
        var parts = w.WithPart(part);
        if (w.Below == FilterShelf.AsIs)
            return w is { BelowFrom: null, HideBelow: false } ? new FilterWish(w.Item, w.Rarity, w.Place, FilterShelf.AsIs) { OnlyParts = true, Parts = parts, MinLevel = w.MinLevel } : w;
        // Hiding below means something only under a limit, as when two halves are joined (Join): a base hidden whole is not "hidden below".
        return new FilterWish(w.Item, w.Rarity, w.Place, w.Below!.Value) { FromLevel = w.BelowFrom, FromTier = w.FromTier, HideBelow = w.HideBelow && (w.FromTier ?? w.BelowFrom) != null, Parts = parts, MinLevel = w.MinLevel };
    }

    /// <summary>A half's bracket in words: "Jackpot", "not shown", "as the filter has it".</summary>
    public static string Words(FilterShelf shelf) => shelf switch { FilterShelf.Hidden => "not shown", FilterShelf.AsIs => "as the filter has it", _ => shelf.ToString() };
}
