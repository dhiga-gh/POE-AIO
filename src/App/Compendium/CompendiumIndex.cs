using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

// The Compendium's rows, made from data/game/*.json (GameData.LoadAsync) - Dillon 12-06 09:47: "a place to look through different modifiers and their
// weightings and their tags and all of that ... a tab that goes through and looks at all the uniques ... all the skills" / "being filled by like a JSON
// sort of thing. That way, it's easy for us to update." Nothing here is typed in: every name, number and tag is the game files'.
// THREADS: CompendiumIndex.Build runs on the thread pool; the rows are read on the window's thread after that (only IsPicked changes there).

/// <summary>A small fact under a title: "Group" / "LocalPhysicalDamagePercent" / "family LocalPhysicalDamagePercent".</summary>
public sealed record Fact(string Label, string Value, string Sub);

/// <summary>A row that can be marked picked (the uniques' cards, which are not ListBox items).</summary>
public abstract class Pickable : INotifyPropertyChanged
{
    bool _picked;
    public bool IsPicked
    {
        get => _picked;
        set { if (_picked == value) return; _picked = value; PropertyChanged?.Invoke(this, new(nameof(IsPicked))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify(string property) => PropertyChanged?.Invoke(this, new(property));
    /// <summary>A copy (MemberwiseClone) starts unpicked, with no one listening to it.</summary>
    protected void ClearPickable()
    {
        _picked = false;
        PropertyChanged = null;
    }
}

/// <summary>A tag chip that filters the list it sits over.</summary>
public sealed class TagFilter(string tag) : INotifyPropertyChanged
{
    bool _on;
    public string Tag { get; } = tag;
    /// <summary>The chip's words ("elemental damage") and colour family (TagColours).</summary>
    public string Text => TagColours.Words(Tag);
    public string Family => TagColours.FamilyOf(Tag);
    public bool IsOn
    {
        get => _on;
        set { if (_on == value) return; _on = value; PropertyChanged?.Invoke(this, new(nameof(IsOn))); Changed?.Invoke(); }
    }
    public event Action? Changed;
    public event PropertyChangedEventHandler? PropertyChanged;
}

// ---- modifiers ----------------------------------------------------------------------------------------------------------------------------------

/// <summary>An item class of the left list: its bases and every mod that can roll on one of them, with the class's weight for it.</summary>
public sealed class ModClass
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Bases { get; init; }
    public string CountText { get; init; } = "";
    /// <summary>The left list's number alone ("37" of "37 bases"; round 79: the words cut the class names short), the words in its tooltip.</summary>
    public string CountShort => CountText.Split(' ', 2)[0];
    /// <summary>Null for "Every modifier" (no class: every mod, weights as the game's tables hold them).</summary>
    public List<(ModInfo Mod, int Weight)>? Mods { get; init; }
    public bool IsEvery => Mods is null;
    /// <summary>
    /// The heading the left list files it under (round 79, T152 design 1): "ONE-HANDED", "TWO-HANDED", "RANGED", "CASTER", "ARMOUR", "SHIELDS",
    /// "JEWELLERY", "OTHER"; "" for "Every modifier" (no heading over it).
    /// </summary>
    public string GroupHead { get; init; } = "";
}

public sealed class TierRow
{
    public string Tier { get; init; } = "";
    public string Name { get; init; } = "";
    public string Needs { get; init; } = "";
    public string Rolls { get; init; } = "";
    /// <summary>
    /// Where this tier rolls, in words ("Sceptres, Staves, Wands"; GameModRolls) - TM14, Dillon 12-06 16:48: "the weighting all says weight 1 ... the information
    /// there is wrong. It's not weight 1. There's weird text around the weighting too". The game's files hold only 1 (can roll) or 0 (cannot) per item
    /// kind (VERIFIED by the T session), so the tier says where, not "weight 1" and not the table's "weapon 1 · default 0".
    /// </summary>
    public string RollsOn { get; init; } = "";
    /// <summary>This tier's poe2db weight on the class in words ("weight 1,000 · poe2db estimate", "poe2db: not estimated", "poe2db: no weight");
    /// "" where no weight is shown (every modifier; no weights read yet) - CompendiumIndex.WeightWords.</summary>
    public string WeightText { get; init; } = "";
    public string Id { get; init; } = "";
    /// <summary>The item level the tier needs (0: not known - a catalogue card's tier with no level).</summary>
    public int Level { get; init; }
    /// <summary>poe2db's weight of the tier on the class as ModWeights holds it: above 1 an estimate, 1 "not estimated", null no weight (or no weights
    /// shown: "Every modifier", none read yet - FamilyRow.HasWeight says which).</summary>
    public int? Weight { get; init; }
    /// <summary>Round 116: the pages Weight came from when it is not the class's one own estimate (ModWeights.Shown.From), and whether it is borrowed
    /// from another class (weight-borrow-kin); its short words and tooltip.</summary>
    public string WeightFrom { get; init; } = "";
    public bool WeightBorrowed { get; init; }
    public string WeightShort => FamilyRow.WeightShortOf(Weight, WeightBorrowed);
    public string WeightTip { get; init; } = "";
}

/// <summary>One dot of a modifier row's tier ladder (round 79, T152 design 1): lit when the tier is inside the item level range (and on the base picked),
/// white for the tier the row shows. The ladder reads from the lowest tier on the left to T1 on the right.</summary>
public sealed record TierDot(bool InRange, bool Shown, string Tip);

/// <summary>
/// A tier's row in a modifier's opened table (round 79, T152 design 1): the tier, its name, its lines, poe2db's weight as a bar (its share of the
/// family's highest estimate) and in words, the item level it needs; faded when outside the item level range, ringed for the tier the row shows.
/// </summary>
public sealed record TierView(TierRow Tier, bool InRange, bool Shown, double BarShare, string WeightShort, string WeightTip)
{
    public string TierText => Tier.Tier;
    public string Name => Tier.Name;
    public string Lines => Tier.Rolls;
    public string LevelText => Tier.Level > 0 ? $"ilvl {Tier.Level}" : "-";
    public bool HasBar => BarShare > 0;
    public double BarWidth => Math.Round(120 * BarShare, 1);
    public string Tip => Tier.RollsOn.Length > 0 ? $"{Tier.Id} · rolls on {Tier.RollsOn}" : Tier.Id;
}

/// <summary>A mod family: the mods of one domain, generation and ModType, each a tier (T1 the highest item level).</summary>
public sealed class FamilyRow : Pickable
{
    public string Text { get; init; } = "";
    /// <summary>A family 0.5 did not have on this class (CompendiumBaseline.IsNewFamily) - the "New in 1.0" section's cards and the same card
    /// in its own section.</summary>
    public bool IsNew { get; init; }
    /// <summary>Round 29's mark (Dillon 12-11 15:51 UTC: "if it was new, can we put like a new icon in the top right of them? Or if they were just
    /// changed, put like a different icon on them."): what changed since 0.5 (CompendiumBaseline), "" when nothing did or it is new.</summary>
    public string ChangedTip { get; init; } = "";
    public bool IsChanged => !IsNew && ChangedTip.Length > 0;
    public string Mark => CompendiumBaseline.MarkOf(IsNew, ChangedTip);
    public string MarkTip => CompendiumBaseline.MarkTipOf(IsNew, ChangedTip);
    public bool HasMark => IsNew || ChangedTip.Length > 0;
    /// <summary>The top tier's lines as the game writes them ("(170-179)% increased Physical Damage"): the card's main words.</summary>
    public string TopLines { get; init; } = "";
    /// <summary>"prefix", "suffix" or "other" - the chip's look.</summary>
    public string Side { get; init; } = "";
    string _section = "";
    int _sectionOrder;
    List<string> _subs = [];
    /// <summary>Its section in the grid (CompendiumIndex.SectionOf): "Base modifiers", "Desecrated Modifiers", "Corrupted" ... and the section's place.</summary>
    public string Section { get => _section; init => _section = value; }
    public int SectionOrder { get => _sectionOrder; init => _sectionOrder = value; }

    /// <summary>
    /// The same card in another section (T116: the "New in 1.0" section's copy of a family 0.5 did not have) - a card of its own, as a modifier two
    /// sections hold has one in each; no sub-sections there (Subs empty).
    /// </summary>
    public FamilyRow CopyInto(string section, int order)
    {
        var copy = (FamilyRow)MemberwiseClone();
        copy._section = section;
        copy._sectionOrder = order;
        copy._subs = [];
        copy.ClearPickable();
        return copy;
    }
    /// <summary>The chip's words: prefix, suffix, or the generation's name (unique, corrupted, essence ...).</summary>
    public string KindText { get; init; } = "";
    /// <summary>The domain when it is not "item" (desecrated, flask, misc ...), else empty.</summary>
    public string DomainText { get; init; } = "";
    public string Type { get; init; } = "";
    public List<string> Tags { get; init; } = [];
    /// <summary>The tags as coloured chips (TagColours; the bookkeeping tags left out).</summary>
    public List<TagChip> Chips { get; init; } = [];
    List<object>? _cardChips;
    /// <summary>The card's chips: Chips and, last, the "+N" chip ChipRowsPanel shows when they need more rows than the card has
    /// (compendium-chips-whole-rows); its tooltip every chip's words.</summary>
    public List<object> CardChips => _cardChips ??= [.. Chips, new MoreChip { Tip = string.Join(" · ", Chips.Select(c => c.Text)) }];
    /// <summary>"rolls on: Sceptres, Staves, Wands" - where any of its tiers can roll, in words (CompendiumIndex.RollsOnWords).</summary>
    public string RollsOn { get; init; } = "";
    /// <summary>poe2db's weight per tier on the class, one line ("poe2db estimate per tier: T1 250 · T2 500 · T3 not estimated"); never a sum
    /// (CompendiumIndex.TierWeightsLine). "" where no weight is shown.</summary>
    public string WeightText { get; init; } = "";
    public bool HasWeight => WeightText.Length > 0;
    /// <summary>The credit to poe2db and when its pages were read, shown wherever its weights show (ModWeights.Credit).</summary>
    public string WeightCredit { get; init; } = "";
    public List<TierRow> Tiers { get; init; } = [];
    public string TierLine { get; init; } = "";
    public List<Fact> Facts { get; init; } = [];
    /// <summary>"★ gold star in price checks" when the card's star (Star) is gold, "★ silver star (accurate search)" when silver; empty otherwise.</summary>
    public string StarText { get; private set; } = "";
    /// <summary>
    /// The line the card's star is kept by in stars.json (T89): the price check picker's trade text of its family ("# to maximum Life"; a hybrid's lines
    /// joined with " / "), the key the price check's and the picker's star buttons write; "" when the card has no star (CompendiumIndex.CanStar).
    /// </summary>
    public string StarKey { get; init; } = "";
    /// <summary>The card's star: "gold", "silver" or "none" (Config.Stars) - its stars.json entry for the class, else the picker's star with no entry.</summary>
    public string Star { get; private set; } = Stars.None;

    /// <summary>Sets the card's star; its detail's words (StarText) follow it.</summary>
    public void SetStar(string star)
    {
        Star = star;
        var text = star switch
        {
            Stars.Gold => "★ gold star in price checks",
            Stars.Silver => "★ silver star (accurate search)",
            _ => "",
        };
        if (text == StarText) return;
        StarText = text;
        Notify(nameof(StarText));
    }
    public string Search { get; init; } = "";
    /// <summary>Base modifiers only: his importance groupings it sits in (config/mod-categories.json - "Common", "Uncommon" ... or "Not sorted yet"),
    /// as the price check's picker places it (ModCategories.CategoriesOf); empty in every other section.</summary>
    public List<string> Subs { get => _subs; init => _subs = value; }
    /// <summary>The Abyssal Lords its tiers name ("Amanamu", "Kurgal", "Ulaman"; CompendiumIndex.LordsOf) - UCM2.</summary>
    public List<string> Lords { get; init; } = [];
    /// <summary>The game's keywords its tiers' lines name (their markup - KeywordBook.OfMarkup), each with its definition, for the detail.</summary>
    public List<KeywordRow> Keywords { get; init; } = [];
    public bool HasKeywords => Keywords.Count > 0;

    // ---- round 79 (T152 design 1, Dillon 12-19 17:51 UTC: "I think the first one's the best one for T152"): what the row shows for the item level
    // range and the base picked over the rows (CompendiumView.Modifiers.cs ApplyModFilter sets it; the window's thread only) ----

    (int Min, int Max, object? Base) _range = (-1, -1, null);
    Func<TierRow, bool>? _onBase;
    bool _onBaseAny = true;
    TierRow? _shown;
    List<TierDot> _dots = [];
    List<TierView>? _table;

    /// <summary>
    /// The tier the row shows: the highest tier inside the item level range (and on the base picked); null when none is - the row is dimmed and reads its
    /// top tier's lines (T151's words: "A row shows its best tier inside the item level range ... a row with no tier in range is dimmed").
    /// CLAUDE'S READING (not his words): a tier is inside the range when the item level it needs is from the minimum to the maximum, as poe2db's two item
    /// level boxes narrow its list (his 12-19 17:04 words: "you can set like minimum eye level and maximum eye level so that you can try and narrow down
    /// mods"); a tier with no known level (a catalogue card's) is always inside.
    /// </summary>
    public TierRow? ShownTier { get { Ensure(); return _shown; } }
    public string ShownTierText => ShownTier?.Tier ?? "";
    public bool HasShownTier => ShownTier is not null;
    public string ShownLines => ShownTier is { Rolls.Length: > 0 } t && t.Rolls != CompendiumIndex.NoLineWords ? t.Rolls : TopLines;
    public bool IsDim => Tiers.Count > 0 && ShownTier is null;
    public IReadOnlyList<TierDot> Dots { get { Ensure(); return _dots; } }
    public string LadderTip
    {
        get
        {
            Ensure();
            var lit = _dots.Count(d => d.InRange);
            return $"{lit} of {Tiers.Count} {(Tiers.Count == 1 ? "tier" : "tiers")} inside the item level range" + (_shown is { } t ? $" · the row shows {t.Tier}" : "");
        }
    }
    /// <summary>The shown tier's poe2db weight, short ("1,000", "n/e" not estimated, "–" no weight); "" where no weights show.</summary>
    public string ShownWeight => !HasWeight || ShownTier is not { } t ? "" : t.WeightShort;
    public string ShownWeightTip => !HasWeight || ShownTier is not { } t ? "" : t.WeightTip.Length > 0 ? t.WeightTip : WeightTipOf(t.Weight);
    /// <summary>The opened table's rows (T1 first), made when first shown for the range now.</summary>
    public IReadOnlyList<TierView> TableRows { get { Ensure(); return _table ??= MakeTable(); } }

    /// <summary>CLAUDE-CHOICE(weight-borrowed-mark): a number borrowed from another class (ModWeights weight-borrow-kin) reads "≈750" | IMPLIES: the
    /// row says at a glance it is not this class's own poe2db number; its tooltip says where it came from.</summary>
    public static string WeightShortOf(int? w, bool borrowed = false) => w switch { > 1 => (borrowed ? "≈" : "") + w.Value.ToString("N0", CultureInfo.InvariantCulture), 1 => "n/e", _ => "–" };
    public static string WeightTipOf(int? w) => w switch { > 1 => "poe2db estimate", 1 => "poe2db: not estimated", _ => "poe2db: no weight" };

    /// <summary>
    /// Sets the item level range and the base picked (null: every base; baseKey keys it, onBase says whether a tier rolls on it); its words are drawn
    /// again. Returns false when no tier of the row rolls on the base picked (the row is then left out of the rows).
    /// </summary>
    public bool SetRange(int min, int max, object? baseKey, Func<TierRow, bool>? onBase)
    {
        if (_range.Min >= 0 && _range == (min, max, baseKey)) return _onBaseAny;
        Compute(min, max, baseKey, onBase);
        Notify(string.Empty);
        return _onBaseAny;
    }

    void Ensure()
    {
        if (_range.Min < 0) Compute(0, int.MaxValue, null, null);
    }

    bool OnBase(TierRow t) => _onBase is null || _onBase(t);
    bool InRange(TierRow t) => OnBase(t) && (t.Level <= 0 || (t.Level >= _range.Min && t.Level <= _range.Max));

    void Compute(int min, int max, object? baseKey, Func<TierRow, bool>? onBase)
    {
        _range = (min, max, baseKey);
        _onBase = onBase;
        _onBaseAny = onBase is null || Tiers.Count == 0 || Tiers.Any(OnBase);
        _shown = Tiers.FirstOrDefault(InRange);
        _dots = Enumerable.Range(0, Tiers.Count).Reverse()
            .Select(i => new TierDot(InRange(Tiers[i]), ReferenceEquals(Tiers[i], _shown), Tiers[i].Level > 0 ? $"{Tiers[i].Tier} · item level {Tiers[i].Level}" : Tiers[i].Tier)).ToList();
        _table = null;
    }

    List<TierView> MakeTable()
    {
        var top = Tiers.Where(t => t.Weight > 1).Select(t => t.Weight!.Value).DefaultIfEmpty(0).Max();
        return Tiers.Select(t => new TierView(t, InRange(t), ReferenceEquals(t, _shown),
            HasWeight && t.Weight > 1 && top > 0 ? (double)t.Weight.Value / top : 0,
            !HasWeight ? "" : t.Weight > 1 ? t.WeightShort : WeightTipOf(t.Weight),
            !HasWeight ? "" : t.WeightTip.Length > 0 ? t.WeightTip : WeightTipOf(t.Weight))).ToList();
    }
}

// ---- uniques ------------------------------------------------------------------------------------------------------------------------------------

public sealed class UniqueGroup
{
    public string Name { get; init; } = "";
    /// <summary>The "New in 1.0" group (T116: the uniques 0.5 did not have - CompendiumBaseline).</summary>
    public bool IsNew { get; init; }
    public List<UniqueRow> Items { get; init; } = [];
    public string CountText => Items.Count.ToString("N0", CultureInfo.InvariantCulture);
}

public sealed class UniqueRow : Pickable
{
    public UniqueInfo Info { get; init; } = new();
    public string Name => Info.Name;
    /// <summary>A unique 0.5 did not have, by name (T116, CompendiumBaseline); false while there is nothing to compare with.</summary>
    public bool IsNew { get; init; }
    /// <summary>Round 29's mark (Dillon 12-11 15:51 UTC: "if it was new, can we put like a new icon in the top right of them? Or if they were just
    /// changed, put like a different icon on them."): what changed since 0.5 (CompendiumBaseline), "" when nothing did or it is new.</summary>
    public string ChangedTip { get; init; } = "";
    public bool IsChanged => !IsNew && ChangedTip.Length > 0;
    public string Mark => CompendiumBaseline.MarkOf(IsNew, ChangedTip);
    public string MarkTip => CompendiumBaseline.MarkTipOf(IsNew, ChangedTip);
    public bool HasMark => IsNew || ChangedTip.Length > 0;
    public string Sub { get; init; } = "";
    public string Flavour => Info.Flavour;
    public bool HasFlavour => Info.Flavour.Length > 0;
    public List<Fact> Facts { get; init; } = [];
    public string Note { get; init; } = "";
    /// <summary>The unique's base, required level, implicit lines and lines (CompendiumIndex.UniqueLines): the variant Path of Building shows first.</summary>
    public string Base { get; init; } = "";
    /// <summary>"Requires level 52"; "" when uniques.json gives none.</summary>
    public string LevelText { get; init; } = "";
    public List<string> ImplicitLines { get; init; } = [];
    public List<string> ModLines { get; init; } = [];
    public bool HasLines => ImplicitLines.Count > 0 || ModLines.Count > 0;
    public bool HasImplicits => ImplicitLines.Count > 0;
    /// <summary>
    /// A page for what the card cannot show (UniqueInfo.Link, T's UniqueLinks - D-88, Dillon 12-06 22:39 UTC: "There's a whole tab on PUE2DB that's
    /// dedicated to all the different grip of Coolomech mods that are possible. To be honest, you can just say like, maybe just have a link to it
    /// because it's not even going to display on the card. It's like 100."); null for every other unique.
    /// </summary>
    public UniqueLink? Link => Info.Link;
    public bool HasLink => Info.Link is not null;
    /// <summary>Its mod lines show (no link stands in their place).</summary>
    public bool ShowsModLines => Info.Link is null;
    /// <summary>"No lines" shows: no lines and no link.</summary>
    public bool ShowsNoLines => !HasLines && Info.Link is null;
    /// <summary>"Variant shown: Current" when the unique has variants (SelectedVariants), else "".</summary>
    public string VariantText { get; init; } = "";
    /// <summary>The other variants, each with the lines it changes.</summary>
    public List<VariantLines> OtherVariants { get; init; } = [];
    public bool HasOtherVariants => OtherVariants.Count > 0;
    /// <summary>"Lines from Path of Building 2" when any line came from it (UniqueMod.From "pob2"), else "".</summary>
    public string LinesFrom { get; init; } = "";
    public string Search { get; init; } = "";
    /// <summary>The game's keywords its shown lines name (KeywordBook.OfLines: the game's modifier lines worded the same), for the detail.</summary>
    public List<KeywordRow> Keywords { get; init; } = [];
    public bool HasKeywords => Keywords.Count > 0;
}

/// <summary>A variant of a unique not shown first, and the lines only it has.</summary>
public sealed record VariantLines(string Name, List<string> Lines);

/// <summary>Two uniques side by side: the middle column's two-column cards in a list that is virtualized row by row.</summary>
public sealed record UniquePair(UniqueRow Left, UniqueRow? Right);

// ---- skills -------------------------------------------------------------------------------------------------------------------------------------

public sealed class GemKind
{
    public string Name { get; init; } = "";
    /// <summary>"active", "spirit" (T117), "support", "meta", "" for every gem, or "new" for the gems 0.5 did not have (T116).</summary>
    public string Kind { get; init; } = "";
    public const string NewKind = "new";
    public bool IsNew => Kind == NewKind;
    public int Count { get; init; }
    public string CountText => Count.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>A group of the Skills sub-tab's second menu: "Bows", "Uncut Support Gem (Level 3)" ... ("All" first).</summary>
public sealed record GemGroup(string Name, int Order, int Count)
{
    public string CountText => Count.ToString("N0", CultureInfo.InvariantCulture);
    /// <summary>
    /// The menu's words: "Uncut Support Gem (Level 3)" as "Uncut gem, level 3", every other name as it is (the full name in its tooltip and over the
    /// grid's group).
    /// CLAUDE-CHOICE(compendium-menu-short-uncut): the support menu says "Uncut gem, level N" (F6 of the round's check: the full name was trimmed) |
    /// IMPLIES: the left menu fits at 200 and 260 px; the grid's header keeps the game's full name.
    /// </summary>
    public string Short => Name.StartsWith("Uncut Support Gem (Level ", StringComparison.Ordinal) && Name.EndsWith(")", StringComparison.Ordinal)
        ? "Uncut gem, level " + Name["Uncut Support Gem (Level ".Length..^1] : Name;
}

public sealed record LevelRow(string Level, string Requires, string Cost);

/// <summary>A stat set or granted skill of a gem at a level: its label ("Beam"), property lines and stat lines (GemStatSet).</summary>
public sealed record LevelSet(string Label, List<string> Props, List<string> Lines)
{
    public bool HasLabel => Label.Length > 0;
}

/// <summary>
/// A gem's tooltip at one level, as skills.json (format 2) holds it: the level's label, property lines ("Cost: 6 Mana", "Cast Time: 1.10s", "Attack
/// Damage: 80% of base"), stat lines ("Deals 1 to 13 Lightning Damage") and the other stat sets / granted skills - TM17, Dillon 12-06 16:48: "we need
/// to show like the detail of the skills, like their damage and like what their tooltip says".
/// </summary>
public sealed record LevelView(int Level, string Pill, string Title, List<string> Props, List<string> Lines, List<LevelSet> Sets)
{
    public bool HasSets => Sets.Count > 0;
    public bool IsEmpty => Props.Count == 0 && Lines.Count == 0 && Sets.Count == 0;
}

public sealed class GemRow : Pickable
{
    public GemInfo Gem { get; init; } = new();
    public string Name => Gem.Name;
    /// <summary>A gem 0.5 did not have, by name (T116, CompendiumBaseline); false while there is nothing to compare with.</summary>
    public bool IsNew { get; init; }
    /// <summary>Round 29's mark (Dillon 12-11 15:51 UTC: "if it was new, can we put like a new icon in the top right of them? Or if they were just
    /// changed, put like a different icon on them."): what changed since 0.5 (CompendiumBaseline), "" when nothing did or it is new.</summary>
    public string ChangedTip { get; init; } = "";
    public bool IsChanged => !IsNew && ChangedTip.Length > 0;
    public string Mark => CompendiumBaseline.MarkOf(IsNew, ChangedTip);
    public string MarkTip => CompendiumBaseline.MarkTipOf(IsNew, ChangedTip);
    public bool HasMark => IsNew || ChangedTip.Length > 0;
    public string Colour => Gem.Colour;
    public string Initial => Gem.Name.Length > 0 ? Gem.Name[..1] : "";
    public string Sub { get; init; } = "";
    /// <summary>The kind the left's first menu files it under: "active", "spirit" (T117: a cut skill gem told as a spirit gem, CompendiumIndex.IsSpirit),
    /// "support" or "meta".</summary>
    public string KindKey { get; init; } = "";
    public List<string> Tags { get; init; } = [];
    /// <summary>The shown tags as coloured chips (TagColours by the tag's id: Fire red, Spell indigo ...).</summary>
    public List<TagChip> TagChips { get; init; } = [];
    /// <summary>Where the gem comes from, short, for its card (CompendiumIndex.SourceLines' first): "Uncut Support Gem (Level 3)", "granted by Wand bases".</summary>
    public string Source { get; init; } = "";
    /// <summary>Every source in words, for the detail (CompendiumIndex.SourceLines: skills.json's Sources, else its SourceNote).</summary>
    public List<string> SourceLines { get; init; } = [];
    /// <summary>The weapons it needs, in words ("Bows", "Any Melee Martial Weapon"); "" when none.</summary>
    public string WeaponText { get; init; } = "";
    public bool HasWeapon => WeaponText.Length > 0;
    /// <summary>The groups of the left's second menu it is in, each (order, title) - CompendiumIndex.GroupsOf: a skill gem under each of the game's
    /// gem-cutting groups it is in (T117).</summary>
    public List<(int Order, string Title)> Groups { get; init; } = [];
    /// <summary>Its tooltip per level (skills.json Levels: Props, Lines, Sets); the detail's level pills pick one (level 1 first).</summary>
    public List<LevelView> LevelViews { get; init; } = [];
    public bool HasLevelViews => LevelViews.Count > 0;
    public string Description { get; init; } = "";
    public string Flavour => Gem.Flavour;
    public bool HasFlavour => Gem.Flavour.Length > 0;
    public List<Fact> Facts { get; init; } = [];
    public bool HasFacts => Facts.Count > 0;
    public List<LevelRow> Levels { get; init; } = [];
    public string Search { get; init; } = "";
}

// ---- campaign -----------------------------------------------------------------------------------------------------------------------------------

public sealed class ActEntry : Pickable
{
    public int Number { get; init; }
    public string Title { get; init; } = "";
    public List<ZoneRow> Zones { get; init; } = [];
}

public sealed class ZoneRow
{
    public AreaInfo Area { get; init; } = new();
    public string Name => Area.Name;
    public string LevelText => $"level {Area.Level}";
    public string Search { get; init; } = "";
}

// ---- keywords -----------------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// One of the game's keywords (keywords.json, the game's KeywordPopups) as the side windows and the Keywords tab show it - Dillon 12-11 15:20 UTC: "if
/// there are keywords being used inside of any of these, can we have it display like in the little side window? This goes for both like the items as
/// well as the modifiers." / 15:21: "like keywords with keyword definition, maybe we can make a keywords compendium tab as well".
/// </summary>
public sealed class KeywordRow
{
    public string Id { get; init; } = "";
    public string Term { get; init; } = "";
    public string Definition { get; init; } = "";
    public string DefinitionShown => Definition.Length > 0 ? Definition : "No definition in the game's files.";
    /// <summary>
    /// The definition in pieces, each other keyword it names a link (KeywordBook: its markup, "[ReadyStance|Blood Stance]") - Dillon 12-11 16:01 UTC:
    /// "Inside of this one keyword, so blood soaked, there's another keyword, blood stance. Can we make it so that if you first off, the other keywords
    /// are underlined, then if you click them, it takes you to the other keyword?" Empty when the markup does not read as the definition (the
    /// definition then shows as plain words).
    /// </summary>
    public List<KeywordPart> Parts { get; internal set; } = [];
    public bool HasParts => Parts.Count > 0;
    /// <summary>A keyword new in 1.0 (CompendiumBaseline.IsNewKeyword); a keyword is never CHANGED - 0.5 kept no keyword list.</summary>
    public bool IsNew { get; init; }
    public string Mark => IsNew ? "NEW" : "";
    public string MarkTip => IsNew ? CompendiumBaseline.NewKeywordTip : "";
    public bool HasMark => IsNew;
    public bool IsChanged => false;
    /// <summary>How many of the game's modifiers name it in their markup.</summary>
    public int UsedBy { get; init; }
    /// <summary>
    /// CLAUDE-CHOICE(compendium-keyword-used-count): the Keywords tab says how many modifiers name each keyword, with up to five of their lines as
    /// examples | IMPLIES: a keyword no modifier names (a skill's or the passive tree's word) reads "named by no modifier", its definition still shown.
    /// </summary>
    public string UsedText => UsedBy switch { 0 => "named by no modifier", 1 => "named by 1 modifier", _ => $"named by {UsedBy.ToString("N0", CultureInfo.InvariantCulture)} modifiers" };
    public List<string> Examples { get; init; } = [];
    public bool HasExamples => Examples.Count > 0;
    public string ExamplesText => Examples.Count > 0 ? "e.g. " + string.Join("  ·  ", Examples) : "";
    public string Search { get; init; } = "";
}

/// <summary>A piece of a keyword's definition: plain words, or another keyword's name (Link: that keyword) shown underlined, a click away.</summary>
public sealed record KeywordPart(string Text, KeywordRow? Link)
{
    public string Tip => Link is null ? "" : $"Go to the keyword {Link.Term}";
}

/// <summary>
/// The game's keywords and which modifier lines name which, made once per set (CompendiumIndex.Keywords). A modifier's keywords are read from its own
/// markup ("[KeystoneChaosIncarnate|Chaos Incarnate]" names KeystoneChaosIncarnate); a unique's lines carry no markup (Path of Building 2's text), so
/// each is matched to the game's modifier lines worded the same, numbers aside (CompendiumIndex.TradeText).
/// CLAUDE-CHOICE(compendium-unique-keywords-by-line): a unique line gets the keywords of the game's modifier lines worded as it is, and no others - no
/// search for a keyword's word in the line | IMPLIES: a line Path of Building words differently from the game shows no keyword; a unique with no
/// lines (the 85 new 1.0 uniques Path of Building does not have yet) shows none.
/// </summary>
public sealed class KeywordBook
{
    static readonly Regex Markup = new(@"\[([^\[\]|]+)(?:\|[^\[\]]*)?\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    readonly Dictionary<string, KeywordRow> _byId = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<string>> _byLine = new(StringComparer.Ordinal);
    public List<KeywordRow> All { get; } = [];
    public static KeywordBook Empty { get; } = new(null, null);

    /// <summary>The keyword ids a line's markup names, in order.</summary>
    public static IEnumerable<string> IdsIn(string markup)
    {
        foreach (Match m in Markup.Matches(markup)) yield return m.Groups[1].Value.Trim();
    }

    static string LineKey(string line) => CompendiumIndex.TradeText(line).Trim().ToLowerInvariant();

    public KeywordBook(GameDataSet? set, CompendiumBaseline? baseline)
    {
        if (set?.Keywords is null) return;
        var uses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var examples = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in set.Modifiers?.Mods ?? [])
        {
            if (m.Markup.Count == 0) continue;
            var all = m.Markup.SelectMany(IdsIn).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (all.Count == 0) continue;
            foreach (var id in all) uses[id] = uses.GetValueOrDefault(id) + 1;
            for (var i = 0; i < m.Lines.Count; i++)
            {
                // the lines and their markup are kept side by side (GameDataFiles.ModInfo); where they are not, each line takes every id of the mod
                var ids = m.Lines.Count == m.Markup.Count ? IdsIn(m.Markup[i]).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : all;
                if (ids.Count == 0) continue;
                var key = LineKey(m.Lines[i]);
                if (!_byLine.TryGetValue(key, out var list)) _byLine[key] = list = [];
                foreach (var id in ids)
                {
                    if (!list.Contains(id, StringComparer.OrdinalIgnoreCase)) list.Add(id);
                    if (!examples.TryGetValue(id, out var ex)) examples[id] = ex = [];
                    if (ex.Count < 5 && !ex.Contains(m.Lines[i], StringComparer.Ordinal)) ex.Add(m.Lines[i]);
                }
            }
        }
        foreach (var k in set.Keywords.Keywords)
        {
            if (_byId.ContainsKey(k.Id)) continue;
            var row = new KeywordRow
            {
                Id = k.Id,
                Term = k.Term,
                Definition = k.Definition,
                UsedBy = uses.GetValueOrDefault(k.Id),
                IsNew = baseline?.IsNewKeyword(k.Id) ?? false,
                Examples = examples.GetValueOrDefault(k.Id) ?? [],
                Search = $"{k.Term}\n{k.Id}\n{k.Definition}".ToLowerInvariant(),
            };
            _byId[k.Id] = row;
            All.Add(row);
        }
        All.Sort((a, b) => string.Compare(a.Term, b.Term, StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : string.CompareOrdinal(a.Id, b.Id));
        foreach (var k in set.Keywords.Keywords)
            if (_byId.TryGetValue(k.Id, out var row) && row.Parts.Count == 0) row.Parts = PartsOf(k, row);
    }

    static readonly Regex Space = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// A definition's pieces from its markup: plain words, and each name of another keyword the book has as a link to it (the shown words: the part
    /// after "|"). None when the markup has no other keyword, or does not read as the plain definition (a rune's colour markup, 34 of 1.0's).
    /// CLAUDE-CHOICE(compendium-keyword-links): a name links to the keyword its markup names, which can be another word for it (Blood-Soaked's "Blood
    /// Stance" names Ready Stance, the keyword that explains the stances) | IMPLIES: the link's tooltip names the keyword it opens; a name whose id the
    /// book does not have stays plain words.
    /// </summary>
    List<KeywordPart> PartsOf(KeywordInfo k, KeywordRow own)
    {
        var markup = k.DefinitionMarkup;
        if (markup.Length == 0 || !markup.Contains('[')) return [];
        var parts = new List<KeywordPart>();
        var at = 0;
        var links = 0;
        foreach (Match m in Markup.Matches(markup))
        {
            if (m.Index > at) parts.Add(new KeywordPart(markup[at..m.Index], null));
            var inner = m.Value[1..^1];
            var bar = inner.IndexOf('|');
            var shown = bar >= 0 ? inner[(bar + 1)..] : inner;
            var target = _byId.GetValueOrDefault(m.Groups[1].Value.Trim());
            if (target is not null && !ReferenceEquals(target, own)) links++;
            parts.Add(new KeywordPart(shown, ReferenceEquals(target, own) ? null : target));
            at = m.Index + m.Length;
        }
        if (at < markup.Length) parts.Add(new KeywordPart(markup[at..], null));
        var read = string.Concat(parts.Select(p => p.Text));
        if (links == 0 || Space.Replace(read, " ").Trim() != Space.Replace(k.Definition, " ").Trim()) return [];
        return parts;
    }

    /// <summary>The keywords lines with the game's markup name, each once, in the order they are first named.</summary>
    public List<KeywordRow> OfMarkup(IEnumerable<string> markupLines) =>
        _byId.Count == 0 ? [] : markupLines.SelectMany(IdsIn).Distinct(StringComparer.OrdinalIgnoreCase).Select(id => _byId.GetValueOrDefault(id)).OfType<KeywordRow>().ToList();

    /// <summary>The keywords of plain lines (a unique's): those of the game's modifier lines worded the same, numbers aside.</summary>
    public List<KeywordRow> OfLines(IEnumerable<string> lines) =>
        _byId.Count == 0 ? [] : lines.SelectMany(l => _byLine.GetValueOrDefault(LineKey(l)) ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => _byId.GetValueOrDefault(id)).OfType<KeywordRow>().ToList();
}

/// <summary>
/// Everything the Compendium lists, made once from the game data set. The mod lists per class are worked out here too, so a click on a class only
/// groups (no weights to work out on the window's thread).
/// </summary>
public sealed class CompendiumIndex
{
    public GameDataSet Set { get; private init; } = null!;
    public List<ModClass> ModClasses { get; private init; } = [];
    public int ModCount { get; private init; }
    public List<UniqueGroup> UniqueGroups { get; private init; } = [];
    public int UniqueCount { get; private init; }
    public List<GemKind> GemKinds { get; private init; } = [];
    public List<GemRow> Gems { get; private init; } = [];
    public List<ActEntry> Acts { get; private init; } = [];
    /// <summary>The game's keywords (keywords.json) and which lines name them - the side windows' KEYWORDS and the Keywords tab.</summary>
    public KeywordBook Keywords { get; private init; } = KeywordBook.Empty;
    /// <summary>The kept 0.5 data the "New in 1.0" sections compare with (T116); null when there is none to compare with (CompendiumBaseline.Read).</summary>
    public CompendiumBaseline? Baseline { get; private init; }
    /// <summary>"Every unique" - every unique, A to Z (the agent's searches read it; "New in 1.0" may sit above it in the list).</summary>
    public List<UniqueRow> AllUniques => UniqueGroups.FirstOrDefault(g => !g.IsNew)?.Items ?? [];
    /// <summary>"Every gem" (the list's default; "New in 1.0" may sit above it).</summary>
    public GemKind? EveryGem => GemKinds.FirstOrDefault(k => k.Kind.Length == 0);
    public string Source { get; private init; } = "";
    /// <summary>What is missing ("uniques.json not there"), one line each.</summary>
    public List<string> Missing { get; private init; } = [];

    static readonly Regex Range = new(@"\(-?[\d.]+--?[\d.]+\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex Number = new(@"(?<![A-Za-z_])-?\d+(\.\d+)?(?![A-Za-z_])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>A line as the trade site words it: every roll and number a "#" ("(40-49)% increased Physical Damage" -> "#% increased Physical Damage").</summary>
    public static string TradeText(string line) => Number.Replace(Range.Replace(line, "#"), "#");

    /// <summary>
    /// The domains a class's mods come from: GameModRolls.DomainsOf (src/Core, the T session's - the same rule as before: flasks and charms "flask",
    /// jewels "misc", waystones "area", every other class "item", "desecrated" added to each), so a class's list and "rolls on" share one rule.
    /// </summary>
    static IReadOnlyList<string> DomainsOf(string classId) => GameModRolls.DomainsOf(classId);

    /// <summary>A mod's weight on a base with these tags: the first of its spawn weights whose tag the base has (the game's rule), and that tag.</summary>
    static (string Tag, int Weight) WeightOn(ModInfo mod, HashSet<string> tags)
    {
        foreach (var w in mod.Spawn)
            if (tags.Contains(w.Tag)) return (w.Tag, w.Weight);
        return ("", 0);
    }

    static readonly object LastLock = new();
    static (GameDataSet Set, Lazy<CompendiumIndex> Index)? _last;

    /// <summary>
    /// The index of a set, made once per set: the app's load at start (MainWindow.Preload.cs) makes it, and the Compendium's first open gets the same
    /// one (or waits for the one being made) instead of making it again; a new set (an Accept, a build after a patch) is made anew.
    /// CLAUDE-CHOICE(index-kept-per-set): the last set's index is kept for the app's life | IMPLIES: with the load at start on, the Compendium's rows
    /// stay in memory from the start whether or not it is opened (it holds them anyway once opened).
    /// </summary>
    public static CompendiumIndex Build(GameDataSet set)
    {
        Lazy<CompendiumIndex> index;
        lock (LastLock)
        {
            if (_last is not { } last || !ReferenceEquals(last.Set, set)) _last = (set, new Lazy<CompendiumIndex>(() => BuildNew(set), LazyThreadSafetyMode.ExecutionAndPublication));
            index = _last.Value.Index;
        }
        try { return index.Value; }
        catch
        {
            // CLAUDE-CHOICE(index-fault-not-kept): a build that threw is forgotten (the next open builds again), not kept in the Lazy for the app's life
            // | IMPLIES: a failed start-up load (a file being written, a passing read error) does not leave the Compendium broken until a restart.
            lock (LastLock) if (_last is { } kept && ReferenceEquals(kept.Index, index)) _last = null;
            throw;
        }
    }

    /// <summary>Whether this set's index is already made (kept from the load at start or an earlier open) - the check runs' timing line says so.</summary>
    public static bool IsMade(GameDataSet set)
    {
        lock (LastLock) return _last is { } last && ReferenceEquals(last.Set, set) && last.Index.IsValueCreated;
    }

    static CompendiumIndex BuildNew(GameDataSet set)
    {
        var missing = new List<string>();
        foreach (var (name, value) in new (string, object?)[] { ("modifiers", set.Modifiers), ("bases", set.Bases), ("uniques", set.Uniques), ("skills", set.Skills), ("areas", set.Areas), ("keywords", set.Keywords) })
            if (value is null) missing.Add($"{name}.json is not in data/game");

        var built = set.Manifest?.BuiltUtc is { } b && b > DateTime.MinValue ? b.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "-";
        var baseline = CompendiumBaseline.Read(set);
        var classes = BuildClasses(set, out var modCount);
        // every distinct spawn list's "rolls on" worked out here, off the window's thread (Build runs on the thread pool / the load at start), so no card
        // waits for its words (GameModRolls keeps them until bases.json changes)
        GameModRolls.Prewarm(set.Modifiers?.Mods ?? []);
        var book = new KeywordBook(set, baseline);
        var index = new CompendiumIndex
        {
            Set = set,
            ModClasses = classes,
            ModCount = modCount,
            UniqueGroups = BuildUniques(set, baseline, book, out var uniqueCount),
            UniqueCount = uniqueCount,
            GemKinds = BuildGemKinds(set, baseline),
            Gems = BuildGems(set, baseline),
            Acts = BuildActs(set),
            Baseline = baseline,
            Keywords = book,
            Source = $"From the game's own files, read {built}\nwritten to data/game as JSON · read again when the game updates",
            Missing = missing,
        };
        // T116: what the "New in 1.0" sections hold, in the log (the modifiers' are worked out per item class when a class is opened)
        if (baseline is not null)
            Log.Info($"Compendium: \"{CompendiumBaseline.SectionName}\" - {index.GemKinds.FirstOrDefault(k => k.IsNew)?.Count ?? 0} gems, " +
                     $"{index.UniqueGroups.FirstOrDefault(g => g.IsNew)?.Items.Count ?? 0} uniques not in the kept 0.5 data; changed since 0.5: " +
                     $"{index.Gems.Count(g => g.IsChanged)} gems, {index.AllUniques.Count(u => u.IsChanged)} uniques; " +
                     $"{book.All.Count(k => k.IsNew)} keywords new, {book.All.Count(k => k.HasParts)} with links to other keywords");
        return index;
    }

    // ---- modifiers ----

    /// <summary>The item classes of a set and the mods each rolls (also CompendiumBaseline's, for the kept 0.5 set).</summary>
    internal static List<ModClass> BuildClasses(GameDataSet set, out int modCount)
    {
        var mods = set.Modifiers?.Mods ?? [];
        modCount = mods.Count;
        var list = new List<ModClass>
        {
            // CLAUDE-CHOICE(compendium-every-modifier): the class list opens with "Every modifier" - all 16,911 rows of modifiers.json, any domain, their
            // spawn weights as the game's tables hold them | IMPLIES: a search finds monster, area and unique mods too, not only what rolls on an item.
            new() { Id = "", Name = "Every modifier", Bases = 0, CountText = $"{mods.Count:N0} mods", Mods = null },
        };
        if (set.Bases is null) return list;
        var rolling = mods.Where(m => m.Rolls).ToList();
        // CLAUDE-CHOICE(compendium-classes-gamemodrolls): the class list leaves out the classes GameModRolls never names (IsLeftOutClass: Claw, One and
        // Two Hand Axe, Flail - Dillon 12-05 22:43: "Axes, flails, and claws don't exist" - and HiddenItem) and counts no special row
        // (IsSpecialRow: Golden Flame, [DNT] rows, a unique's own base) | IMPLIES: the left list, its base counts and "rolls on" agree; Shields no
        // longer counts Golden Flame.
        foreach (var cls in set.Bases.Classes)
        {
            if (GameModRolls.IsLeftOutClass(cls.Id)) continue;
            var bases = set.Bases.Bases.Where(x => x.Class == cls.Id && !GameModRolls.IsSpecialRow(x)).ToList();
            if (bases.Count == 0) continue;
            var tagSets = bases.Select(x => x.Tags).DistinctBy(t => string.Join(",", t)).Select(t => new HashSet<string>(t, StringComparer.Ordinal)).ToList();
            var domains = DomainsOf(cls.Id);
            var own = new List<(ModInfo, int)>();
            foreach (var m in rolling)
            {
                if (!domains.Contains(m.Domain)) continue;
                var best = 0;
                foreach (var tags in tagSets)
                {
                    var (tag, weight) = WeightOn(m, tags);
                    // CLAUDE-CHOICE(compendium-default-weight): in the item domain a weight reached only through the "default" tag does not count (seven
                    // jewel corruption mods carry "default 1" and would show on every class); in the flask, misc and area domains it does (their mods are
                    // weighted by "default") | IMPLIES: an item mod that rolls on everything through "default" alone is not listed under a class.
                    if (weight > 0 && (tag != "default" || GameModRolls.DefaultCounts(m.Domain))) best = Math.Max(best, weight);
                }
                if (best > 0) own.Add((m, best));
            }
            if (!own.Any(x => x.Item1.Generation is "prefix" or "suffix")) continue;
            list.Add(new ModClass
            {
                Id = cls.Id,
                Name = cls.Name.Length > 0 ? cls.Name : cls.Id,
                Bases = bases.Count,
                CountText = bases.Count == 1 ? "1 base" : $"{bases.Count} bases",
                Mods = own,
                GroupHead = GroupOf(cls.Id).ToUpperInvariant(),
            });
        }
        // CLAUDE-CHOICE(compendium-class-order): the classes after "Every modifier" under the headings of T152's design 1 (round 79: One-handed,
        // Two-handed, Ranged, Caster, Armour, Shields, Jewellery, Other - in that order), A to Z under each | IMPLIES: the first class shown on a first
        // open is the first One-handed class (Daggers), no longer the first class A to Z (Amulets).
        return [list[0], .. list.Skip(1).OrderBy(c => Array.IndexOf(GroupOrder, GroupOf(c.Id))).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The left list's headings in their order (round 79, T152 design 1).</summary>
    static readonly string[] GroupOrder = ["One-handed", "Two-handed", "Ranged", "Caster", "Armour", "Shields", "Jewellery", "Other"];

    /// <summary>
    /// The heading a class is filed under in the left list, by the game's class id.
    /// CLAUDE-CHOICE(compendium-class-groups): the headings and what goes under each are T151's picture's (his "thats good" kept that layout): bucklers,
    /// targes, crest and tower shields under Shields; quivers and traps under Ranged; foci under Caster; every class not named here (flasks, charms,
    /// jewels, talismans, waystones, tablets ...) under Other | IMPLIES: a class a game patch adds shows under Other until it is named here.
    /// </summary>
    static string GroupOf(string classId) => classId switch
    {
        "" => "",
        "Dagger" or "One Hand Sword" or "One Hand Mace" or "Spear" or "Claw" or "One Hand Axe" or "Flail" => "One-handed",
        "Warstaff" or "Two Hand Sword" or "Two Hand Mace" or "Two Hand Axe" => "Two-handed",
        "Bow" or "Crossbow" or "Quiver" or "TrapTool" => "Ranged",
        "Wand" or "Sceptre" or "Staff" or "Focus" => "Caster",
        "Body Armour" or "Helmet" or "Gloves" or "Boots" => "Armour",
        "Buckler" or "Targe" or "CrestShield" or "TowerShield" or "Shield" => "Shields",
        "Amulet" or "Ring" or "Belt" => "Jewellery",
        _ => "Other",
    };

    /// <summary>A tier with no line in the game's descriptions says so in its table.</summary>
    public const string NoLineWords = "(no line in the game's descriptions)";

    /// <summary>
    /// Whether a mod can roll on a base with these tags (round 79's base strip): its first spawn weight whose tag the base has is above 0 (the game's
    /// rule, WeightOn), with the class list's own rule for "default" (compendium-default-weight). A mod with no spawn weight above 0 anywhere (an
    /// essence's, a catalogue-only line) is not decided by the base and counts as rolling (null).
    /// </summary>
    public static bool? RollsOnBase(ModInfo mod, HashSet<string> tags)
    {
        if (!mod.Spawn.Any(w => w.Weight > 0)) return null;
        var (tag, weight) = WeightOn(mod, tags);
        return weight > 0 && (tag != "default" || GameModRolls.DefaultCounts(mod.Domain));
    }

    /// <summary>A mod by its id (every mod of the set), for the base strip's test of a tier; null when the set has no such mod.</summary>
    public ModInfo? ModById(string id) => Set.Modifiers is { } m && ModsById(m.Mods).TryGetValue(id, out var mod) ? mod : null;

    /// <summary>
    /// Where these mods roll, in words - TM14, Dillon 12-06 16:48: "I'd also love to be able to see the weighting ... I'd like to see it on the actual
    /// tiles first off, but there's also that the information there is wrong. It's not weight 1." The game's files hold only 1 (it can roll there) or 0
    /// (it cannot) per item kind, so the words say where it rolls: GameModRolls.Of (src/Core, the T session's) - "Bows, Daggers, One Hand Maces", a class
    /// it rolls on only in part with which ("Body Armours (Int, Str/Dex/Int bases)").
    /// CLAUDE-CHOICE(compendium-rolls-on-family-union): a family's words are its tiers' together - the tiers' own words when they all agree, else each
    /// class once (A-Z), the widest part of it any tier reaches (whole beats a part) | IMPLIES: a family whose low tiers reach more bases than its high
    /// ones reads as its widest; the detail's tier table shows each tier's own words.
    /// </summary>
    public static string RollsOnWords(IEnumerable<ModInfo> mods)
    {
        var list = mods.ToList();
        var rolls = list.Select(GameModRolls.Of).ToList();
        var words = rolls.Select(r => r.Words).Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (words.Count == 1) return words[0];
        if (words.Count > 1)
        {
            var widest = rolls.SelectMany(r => r.Classes).GroupBy(c => c.ItemClass, StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(c => c.Which.Length == 0).ThenByDescending(c => c.Bases).First())
                .OrderBy(c => c.ClassName, StringComparer.OrdinalIgnoreCase);
            return string.Join(", ", widest.Select(c => c.Which.Length == 0 ? c.ClassName : $"{c.ClassName} ({c.Which})"));
        }
        // CLAUDE-CHOICE(compendium-rolls-on-none): a mod no item class rolls (unique, corrupted, monster, area ...) says so with its kind | IMPLIES: the
        // "Every modifier" cards of non-crafting mods read "no item kind by crafting (a unique modifier)".
        var top = list.FirstOrDefault();
        var kind = top is null ? "" : top.Generation.Length > 0 ? top.Generation : top.Domain;
        return kind.Length > 0 ? $"no item kind by crafting (a {kind} modifier)" : "no item kind by crafting";
    }

    /// <summary>
    /// A tier's weight on a class in words - poe2db's (Dillon 12-06 16:48: "I'd also love to be able to see the weighting ... I'd like to see it on the
    /// actual tiles first off"; board D-80: "I trust POE2DB exclusively for this kind of stuff"), from ModWeights (src/Core, T's): above 1 an estimate
    /// ("weight 1,000 · poe2db estimate"), 1 poe2db's "not estimated", null no weight on that class page. "" where no weight is shown: "Every
    /// modifier" (no class) or no weights read yet.
    /// CLAUDE-CHOICE(compendium-weight-1-words): a tier poe2db gives 1 reads "poe2db: not estimated", a tier it has no number for "poe2db: no weight" -
    /// never a number | IMPLIES: "weight 1" (the number he called wrong) never shows; a class page poe2db splits by attribute and disagrees on reads "no
    /// weight" on the class-wide card (ModWeights' own rule weight-split-class-no-attr).
    /// </summary>
    public static string WeightWords(ModInfo mod, ModClass cls)
    {
        if (ShownOf(mod, cls) is not { } s) return "";
        return s.Weight switch
        {
            null => "poe2db: no weight",
            { } w when ModWeights.IsEstimate(w) => $"weight {FamilyRow.WeightShortOf(w, s.Borrowed)} · " + (s.Borrowed ? $"poe2db estimate on {s.From} (not estimated on {cls.Name} yet)" : s.From.Length > 0 ? $"poe2db estimate (its pages: {s.From})" : "poe2db estimate"),
            _ => "poe2db: not estimated",
        };
    }

    /// <summary>The tier's weight on the class as ModWeights.WeightShown gives it (round 116); null where no weight is shown (every modifier, none read).</summary>
    public static ModWeights.Shown? ShownOf(ModInfo mod, ModClass cls) =>
        cls.IsEvery || ModWeights.Current is null ? null : ModWeights.WeightShown(mod.Id, cls.Id);

    /// <summary>A tier's weight tooltip: where a borrowed or split number came from; "" for the class's own single estimate (FamilyRow.WeightTipOf).</summary>
    public static string ShownTip(ModWeights.Shown? s, ModClass cls) => s switch
    {
        { Borrowed: true, IsEstimate: true } b => $"poe2db has not estimated this on {cls.Name} yet: the same modifier's poe2db estimate on the nearest kind of item - {b.From}",
        { IsEstimate: true, From.Length: > 0 } o => $"poe2db estimate; its pages for {cls.Name} differ ({o.From}) - the number most give",
        _ => "",
    };

    /// <summary>
    /// A card's weight line: poe2db's weight PER TIER on the class, never added up (F1 of the round's check: a sum of 1s read as "weight 8").
    /// CLAUDE-CHOICE(compendium-card-weights-per-tier): "poe2db estimate per tier: T1 250 · T2 500 · T3 not estimated" on the card (two lines, the
    /// rest in its tooltip and the detail); a family with no estimate at all says so in words ("poe2db: not estimated" / "poe2db: no weight") |
    /// IMPLIES: a card never shows one number standing for the family; the tiers keep the detail's order (T1 the highest).
    /// </summary>
    public static string TierWeightsLine(IReadOnlyList<ModInfo> tiers, ModClass cls)
    {
        if (cls.IsEvery || ModWeights.Current is null) return "";
        var shown = tiers.Select(m => ModWeights.WeightShown(m.Id, cls.Id)).ToList();
        if (!shown.Any(s => s.IsEstimate))
            return shown.Any(s => s.Weight == 1) ? "poe2db: not estimated" : "poe2db: no weight";
        return "poe2db estimate per tier: " + string.Join(" · ", shown.Select((s, i) => $"T{i + 1} " + s.Weight switch
        {
            null => "no weight",
            { } v when ModWeights.IsEstimate(v) => FamilyRow.WeightShortOf(v, s.Borrowed),
            _ => "not estimated",
        })) + (shown.Any(s => s.Borrowed && s.IsEstimate) ? $" (≈ borrowed: poe2db has not estimated {cls.Name} yet)" : "");
    }

    /// <summary>The credit shown wherever poe2db's weights show, with when its pages were read ("" where none show).</summary>
    public static string WeightCreditLine(ModClass cls) =>
        cls.IsEvery || ModWeights.Current is null ? "" :
        ModWeights.Credit + (ModWeights.ReadUtc is { } read && read > DateTime.MinValue ? " · pages read " + read.ToLocalTime().ToString("MM-dd", CultureInfo.InvariantCulture) : "");

    /// <summary>
    /// The families of a class (or of every mod), each with its tiers; stars from stars.json for the class. A class's families are placed in the
    /// sections the price check's picker shows for it (CatalogueSections) - his importance groupings inside "Base modifiers" (Subs) - and every
    /// desecrated family names its Abyssal Lords (LordsOf).
    /// </summary>
    public List<FamilyRow> Families(ModClass cls, IReadOnlyList<ModInfo> every, StarBook stars)
    {
        IEnumerable<(ModInfo Mod, int Weight)> mods = cls.Mods ?? every.Select(m => (m, -1));
        var categories = Categories();
        var catalogue = cls.IsEvery ? null : CatalogueSections(cls, every);
        // Each mod once per section it is in (a mod two of the picker's groupings hold shows in both, as the picker shows it).
        var placed = new List<(ModInfo Mod, Placement Where)>();
        var extra = new List<FamilyRow>();
        if (catalogue is not null)
        {
            var own = mods.Select(x => x.Mod).ToList();
            var kinds = new Dictionary<(string, string, string), List<Placement>>();
            foreach (var m in own.Concat(catalogue.Added))
            {
                if (!catalogue.ById.TryGetValue(m.Id, out var where)) continue;
                foreach (var w in where) placed.Add((m, w));
                var kind = (m.Domain, m.Generation, m.Type);
                if (!kinds.TryGetValue(kind, out var list)) kinds[kind] = list = [];
                foreach (var w in where) if (!list.Any(x => x.Section == w.Section)) list.Add(w);
            }
            // CLAUDE-CHOICE(compendium-sections-leftover-tiers): a tier the class lists hold that the picker's groupings leave out (a tier only some kind
            // of base rolls - the catalogue keeps the kind with the most tiers) joins its family's section(s); a mod of no family the groupings hold
            // goes in its kind's own section after them (CompendiumIndex.SectionOf) | IMPLIES: a card keeps every tier the class can roll, as before.
            // A leftover kind whose section the catalogue has too (Desecrated Modifiers ...) takes that section's place, so the section is one band.
            var orders = catalogue.ById.Values.SelectMany(x => x).Concat(catalogue.Rows.Select(r => r.Where))
                .GroupBy(x => x.Section, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Order, StringComparer.Ordinal);
            foreach (var m in own.Where(m => !catalogue.ById.ContainsKey(m.Id)))
            {
                if (kinds.TryGetValue((m.Domain, m.Generation, m.Type), out var same))
                    foreach (var w in same) placed.Add((m, w with { Label = "", TradeText = "" }));
                else
                {
                    var s = SectionOf(m, false);
                    placed.Add((m, new Placement(s.Name, orders.TryGetValue(s.Name, out var at) ? at : 1000 + s.Order, "", "")));
                }
            }
            extra = catalogue.Rows.Select(r => RowFromCatalogue(r.Family, r.Where, cls, categories)).ToList();
        }
        else
        {
            foreach (var (m, _) in mods)
            {
                var s = SectionOf(m, cls.IsEvery);
                placed.Add((m, new Placement(s.Name, s.Order, "", "")));
            }
        }
        var rows = new List<FamilyRow>();
        // T116: the families 0.5 did not have (CompendiumBaseline.IsNewFamily), copied into "New in 1.0" at the top below.
        var fresh = new List<FamilyRow>();
        var ownIds = Baseline is null || cls.Mods is null ? null : cls.Mods.Select(x => x.Mod.Id).ToHashSet(StringComparer.Ordinal);
        // round 29: the class's families as they are today, to compare with 0.5's (CompendiumBaseline.ChangedFamily) - worked out once per class
        var nowSigs = Baseline is null ? null : _familySigsNow.GetOrAdd(cls.IsEvery ? "" : cls.Id, _ => CompendiumBaseline.FamilySigs((cls.Mods?.Select(x => x.Mod) ?? every)));
        foreach (var g in placed.GroupBy(x => (x.Where.Section, x.Where.Order, x.Mod.Domain, x.Mod.Generation, x.Mod.Type)))
        {
            var tiers = g.DistinctBy(x => x.Mod.Id).OrderByDescending(x => x.Mod.Level).ThenBy(x => x.Mod.Id, StringComparer.Ordinal).ToList();
            var top = tiers[0].Mod;
            var text = FamilyText(top);
            var side = top.Generation is "prefix" or "suffix" ? top.Generation : "other";
            var lordTags = LordTags(every);
            var lords = tiers.SelectMany(x => LordsOf(x.Mod, lordTags)).Distinct(StringComparer.Ordinal).ToList();
            // CLAUDE-CHOICE(compendium-lord-tag-first): an Abyssal Lord is one of the card's tags - the first chip on the card and in the detail, a filter
            // chip over the grid, found by the search | IMPLIES: a desecrated card's chips open with its lord; a lord picked in the filter row keeps only
            // that lord's modifiers.
            var tags = lords.Concat(tiers.SelectMany(x => x.Mod.Tags)).Distinct(StringComparer.Ordinal).ToList();
            var tierRows = tiers.Select((x, i) => new TierRow
            {
                Tier = $"T{i + 1}",
                // F4 of the fresh check: a tier the picker names by its essence ("Greater Essence of the Body") is named so here, as the picker does.
                Name = x.Where.Label.Length > 0 ? x.Where.Label : x.Mod.Name.Length > 0 ? x.Mod.Name : "-",
                Needs = $"item level {x.Mod.Level}",
                Rolls = x.Mod.Lines.Count > 0 ? string.Join("\n", x.Mod.Lines) : NoLineWords,
                RollsOn = RollsOnWords([x.Mod]),
                WeightText = WeightWords(x.Mod, cls),
                Id = x.Mod.Id,
                Level = x.Mod.Level,
                Weight = ShownOf(x.Mod, cls)?.Weight,
                WeightFrom = ShownOf(x.Mod, cls)?.From ?? "",
                WeightBorrowed = ShownOf(x.Mod, cls)?.Borrowed == true,
                WeightTip = ShownTip(ShownOf(x.Mod, cls), cls),
            }).ToList();
            var rollsOn = RollsOnWords(tiers.Select(x => x.Mod));
            var stats = top.Stats.Select(s => s.Id).ToList();
            var tradeTexts = tiers.Select(x => x.Where.TradeText).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            // CLAUDE-CHOICE(compendium-star-one-per-card): a card has one star, its family's line (stars.json keys a line by its trade text, which every
            // tier shares) - the top tier's picker family when its tiers sit in more than one | IMPLIES: starring a card stars every tier of it, as a star
            // on the price check stars the line whatever its tier; the settings' tier limit still applies on a price check.
            var starKey = tiers.Select(x => x.Where).FirstOrDefault(w => w.CanStar && w.TradeText.Length > 0)?.TradeText ?? "";
            var isNew = Baseline is { } baseline && baseline.IsNewFamily(cls, text, ownIds is null || tiers.Any(x => ownIds.Contains(x.Mod.Id)));
            var row = new FamilyRow
            {
                Text = text,
                IsNew = isNew,
                ChangedTip = isNew || Baseline is null || nowSigs is null ? "" : Baseline.ChangedFamily(cls, CompendiumBaseline.FamilyKey(top), nowSigs),
                StarKey = cls.IsEvery ? "" : starKey,
                // CLAUDE-CHOICE(compendium-card-top-tier): a card shows the top tier's lines as the game writes them ("(170-179)% increased Physical
                // Damage") under nothing else - the family's "#" words stay the detail's title and the star's key | IMPLIES: the card reads the best roll
                // the class can get; the other tiers are one click away.
                TopLines = top.Lines.Count > 0 ? string.Join("\n", top.Lines) : text,
                Side = side,
                Section = g.Key.Section,
                SectionOrder = g.Key.Order,
                Subs = g.Key.Section == BaseSection ? SubsOf(categories, tradeTexts.Count > 0 ? tradeTexts : [text]) : [],
                Lords = lords,
                KindText = top.Generation.Length > 0 ? top.Generation : "other",
                DomainText = top.Domain is "item" or "" ? "" : top.Domain,
                Type = top.Type,
                Tags = tags,
                Chips = TagColours.ModChips(tags, ShowsTag), // compendium-tags-as-game-shows (TagColours.GameShows)
                RollsOn = "rolls on: " + rollsOn,
                WeightText = TierWeightsLine(tiers.Select(x => x.Mod).ToList(), cls),
                WeightCredit = WeightCreditLine(cls),
                Tiers = tierRows,
                Keywords = this.Keywords.OfMarkup(tiers.SelectMany(x => x.Mod.Markup)),
                TierLine = $"{tiers.Count} {(tiers.Count == 1 ? "tier" : "tiers")} · T1 at item level {top.Level}",
                Facts =
                [
                    new("Group", top.Type.Length > 0 ? top.Type : "-", top.Families.Count > 0 ? "family " + string.Join(", ", top.Families) : "no family"),
                    // CLAUDE-CHOICE(compendium-how-often): the fact's note says how often comes from poe2db (per tier, in the table) or, where none
                    // shows, that the game's files hold where, not how often | IMPLIES: the fact never carries a weight number of its own.
                    new("Rolls on", rollsOn, cls.IsEvery || ModWeights.Current is null ? "how often: not in the game's files" : "how often: poe2db per tier, below"),
                    new("Game stat", stats.Count > 0 ? stats[0] : "-",
                        stats.Count > 1 ? $"+{stats.Count - 1} more" : top.HiddenStats.Count > 0 ? $"{top.HiddenStats.Count} hidden" : top.Domain),
                ],
                Search = string.Join("\n", new[] { text, top.Type, string.Join(" ", tags), top.Generation, top.Domain, rollsOn, g.Key.Section }
                    .Concat(tiers.Select(x => x.Mod.Name)).Concat(tiers.Select(x => x.Where.Label)).Concat(tiers.SelectMany(x => x.Mod.Lines))).ToLowerInvariant(),
            };
            rows.Add(row);
            if (isNew) fresh.Add(row);
        }
        // CLAUDE-CHOICE(compendium-new-section-top): "New in 1.0" is the list's first section, one card per family (a family two sections hold once);
        // the catalogue's own cards (augments, bonded lines - extra) are not compared: no 0.5 catalogue is kept | IMPLIES: the section folds and opens
        // as every section does; a new soul core's augment line shows in its own section only.
        foreach (var row in fresh.DistinctBy(r => (r.Side, r.Text, r.KindText, r.DomainText)))
            rows.Add(row.CopyInto(CompendiumBaseline.SectionName, NewSectionOrder));
        // Dillon 12-11 15:19 UTC: "is it possible to also add like a unique new modifiers section to this? So we can see what the new unique modifiers are?"
        // CLAUDE-CHOICE(compendium-new-unique-section): the new families of the game's unique-item modifiers (generation "unique": "Unique item
        // modifiers" on "Every modifier", "Orb of Sacrifice" on a class page) get a section of their own, "New unique modifiers", under "New in 1.0"
        // (they stay in "New in 1.0" too) | IMPLIES: a class page shows only the unique modifiers that roll on that class; which unique carries a
        // modifier is not in the game's files (a unique's lines are Path of Building 2's text), so a card names no unique.
        foreach (var row in fresh.Where(r => r.KindText == "unique" && r.DomainText.Length == 0).DistinctBy(r => (r.Side, r.Text, r.KindText, r.DomainText)))
            rows.Add(row.CopyInto(NewUniqueSectionName, NewSectionOrder + 1));
        rows.AddRange(extra);
        // T89: the class's own name in stars.json is the game's class id ("Amulet", as the price check's e.ClassOf and notable-affixes.json name it),
        // not the list's shown name ("Amulets"). The entry alone here; CompendiumView.Modifiers.cs adds the picker's star with no entry (CardStarOf).
        if (!cls.IsEvery)
            foreach (var row in rows.Where(r => r.StarKey.Length > 0))
                row.SetStar(stars.Of(cls.Id, row.StarKey) ?? Stars.None);
        // CLAUDE-CHOICE(compendium-family-order): by section (the picker's order of its groupings, then the kinds it does not have), then prefixes,
        // suffixes, the rest; within each, the family's text A to Z | IMPLIES: the list reads as the mock-up's (prefixes over suffixes), not in the
        // game's table order.
        return rows.OrderBy(r => r.SectionOrder).ThenBy(r => r.Section, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Side switch { "prefix" => 0, "suffix" => 1, _ => 2 }).ThenBy(r => r.Text, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The section his importance groupings sit in.</summary>
    public const string BaseSection = "Base modifiers";

    /// <summary>Per class id ("" = every modifier), its families today (CompendiumBaseline.FamilySigs) - round 29's CHANGED marks.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, (int Hash, int Tiers)>> _familySigsNow = new(StringComparer.Ordinal);

    /// <summary>"New in 1.0"'s place: before every other section (theirs are 0 and up).</summary>
    const int NewSectionOrder = -1000;

    /// <summary>The section of the game's new unique-item modifiers (under "New in 1.0").</summary>
    public const string NewUniqueSectionName = "New unique modifiers";

    /// <summary>A family's words, as its card's title and its star's key (the top tier's lines as the trade site words them); also how
    /// CompendiumBaseline keeps 0.5's modifiers, so a family compares by its words, not its numbers.</summary>
    internal static string FamilyText(ModInfo top) =>
        top.Lines.Count > 0 ? string.Join(" / ", top.Lines.Select(TradeText)) : (top.Type.Length > 0 ? top.Type : top.Id);

    /// <summary>One section a mod is placed in: its name and place, the picker's tier name for it ("" = the mod's own), and the picker's trade text of
    /// its family (what his groupings key a modifier by; "" when the picker does not hold it).</summary>
    sealed record Placement(string Section, int Order, string Label, string TradeText, bool CanStar = false);

    /// <summary>
    /// Whether a card of this picker family has a star (T89), by the picker's own rule (MainWindow.Stars.cs PickerStar, picker-stars-prefix-suffix): a
    /// prefix or a suffix, every line of it searchable on the trade site.
    /// CLAUDE-CHOICE(compendium-star-picker-lines): only a card the price check's picker holds for the class gets a star - a line stars.json could not key
    /// to a trade stat (no trade stat, an augment's, a corruption's, an "Other" card, a class the picker's catalogue does not hold: flasks, jewels,
    /// waystones), and every card until the picker's catalogue is read (a first start), has none | IMPLIES: a card's star is always a line a price check can
    /// tick; such a card shows no star and its detail no star words.
    /// </summary>
    static bool CanStar(ModFamily f) =>
        f.Generation is "prefix" or "suffix" && f.Lines.Count > 0 && f.Lines.All(l => l.Searchable) && f.TradeText.Length > 0;

    /// <summary>A class's placements from the picker's catalogue: each mod id's sections, the mods the class lists did not hold, and the families with
    /// no mod in modifiers.json (Augment, Bonded Modifiers - built by the catalogue from the soul cores' stats).</summary>
    sealed record CatalogueView(Dictionary<string, List<Placement>> ById, List<ModInfo> Added, List<(ModFamily Family, Placement Where)> Rows);

    /// <summary>
    /// The sections of a class's modifiers: the groupings the price check's and crafting page's picker shows for the class - GameModCatalogue's
    /// GroupsForClass, the same call the picker's GameFamilies makes for "any base of a class" (MainWindow.GameGroups.cs). Null when the catalogue is not
    /// read yet or does not hold the class (flasks, jewels, waystones ...): the kinds (SectionOf) then, as before. Dillon 12-06 07:49: "you want to put
    /// them in the groupings as like sort of we have them ... Like otherworldly prefix, all of that. If we want to put those as the groupings, then that
    /// should work as well. Again, the groupings we've already made, leave those"; 21:47: "sections for like base modifiers and like all the different
    /// kinds of sections we have for the modifiers".
    /// CLAUDE-CHOICE(compendium-sections-from-catalogue): one source for the grouping - the Compendium asks GameMods.Current for the class's groups and
    /// places each of their modifiers by its game id (a group's tier matched to its entry by stats, item level and lines; the entry's id is the row's id
    /// in modifiers.json); a group's Prefix and Suffix are one section ("Thrud's Might Prefix" -> "Thrud's Might", "Base Prefix" -> "Base modifiers"),
    /// in GameModCatalogue.Order; the modifiers of a group the class lists did not hold (Otherworldly, the soul cores, the Genesis Tree, Essence ...)
    /// are added from modifiers.json; Augment and Bonded Modifiers (no row in modifiers.json) are cards made from the catalogue's own families | IMPLIES:
    /// the Compendium and the picker always show the same groupings for a class; a class the catalogue does not hold keeps the kinds; until the
    /// catalogue is read (a first start), the kinds show and the class is read again when it is ready (CompendiumView.Modifiers.cs).
    /// </summary>
    CatalogueView? CatalogueSections(ModClass cls, IReadOnlyList<ModInfo> every)
    {
        if (GameMods.Current is not { } c || c.Class(cls.Id) is null) return null;
        var groups = c.GroupsForClass(cls.Id);
        if (groups.Count == 0) return null;
        var entries = EntriesOf(c);
        var byId = ModsById(every);
        var sections = GameModCatalogue.Order(groups.Select(g => g.Name)).Select(SectionName).Distinct(StringComparer.Ordinal).ToList();
        var view = new CatalogueView(new(StringComparer.Ordinal), [], []);
        var own = (cls.Mods ?? []).Select(x => x.Mod.Id).ToHashSet(StringComparer.Ordinal);
        var added = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in groups)
        {
            var section = SectionName(g.Name);
            var order = sections.IndexOf(section);
            var desecrated = g.Name.StartsWith("Desecrated", StringComparison.Ordinal) || g.Name.StartsWith("Otherworldly", StringComparison.Ordinal);
            foreach (var f in g.Families)
            {
                var stats = f.Key[(f.Key.LastIndexOf('|') + 1)..];
                var any = false;
                foreach (var t in f.Tiers)
                {
                    if (!entries.TryGetValue($"{stats}|{t.Level}|{string.Join("\n", t.Lines)}", out var found)) continue;
                    // Round 104: a conqueror's group ("Bloodvial of Komaki Suffix") holds bloodmark-domain mods.
                    var domain = desecrated ? GameModBuilder.DomainDesecrated
                        : GameModCatalogue.Conquerors.Any(q => g.Name.StartsWith(q.Name, StringComparison.Ordinal)) ? GameModBuilder.DomainBloodmark : GameModBuilder.DomainItem;
                    // F1 of the fresh check: the family's side narrows the candidates too (EssenceAbyssPrefix and EssenceAbyssSuffix share stats, level and
                    // line; without the side the suffix took the prefix's id).
                    var gen = f.Generation switch { "prefix" => GameModBuilder.GenPrefix, "suffix" => GameModBuilder.GenSuffix, _ => -1 };
                    var pick = found.Where(e => e.Domain == domain && (gen < 0 || e.Gen == gen)).ToList();
                    if (pick.Count > 1 && pick.Where(e => e.Name == t.Name).ToList() is { Count: > 0 } named) pick = named;
                    if (pick.Count > 1 && pick.Where(e => own.Contains(e.Id)).ToList() is { Count: > 0 } held) pick = held;
                    if (pick.FirstOrDefault() is not { } entry || !byId.TryGetValue(entry.Id, out var mod)) continue;
                    any = true;
                    if (!view.ById.TryGetValue(mod.Id, out var list)) view.ById[mod.Id] = list = [];
                    var label = t.Name == mod.Name || t.Name == g.Name ? "" : t.Name;
                    if (list.FindIndex(p => p.Section == section) is var had and >= 0)
                    {
                        // The same mod under two names in one section (two essences giving it): both names.
                        if (label.Length > 0 && !list[had].Label.Split(" / ").Contains(label)) list[had] = list[had] with { Label = list[had].Label.Length > 0 ? list[had].Label + " / " + label : label };
                    }
                    else list.Add(new Placement(section, order, label, f.TradeText, CanStar(f)));
                    if (!own.Contains(mod.Id) && added.Add(mod.Id)) view.Added.Add(mod);
                }
                if (!any) view.Rows.Add((f, new Placement(section, order, "", f.TradeText, CanStar(f))));
            }
        }
        return view;
    }

    /// <summary>"Base Prefix" -> "Base modifiers"; "Thrud's Might Suffix" -> "Thrud's Might" (the picker's GroupWord); "Corrupted" as it is.</summary>
    static string SectionName(string group)
    {
        var name = group.EndsWith(" Prefix", StringComparison.Ordinal) || group.EndsWith(" Suffix", StringComparison.Ordinal) ? group[..^7] : group;
        return name == "Base" ? BaseSection : name;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameModCatalogue, Dictionary<string, List<GameEntry>>> EntryKeys = new();

    /// <summary>The catalogue's entries by their stats (sorted, as a family's key holds them), item level and lines - how a group's tier finds its id.</summary>
    static Dictionary<string, List<GameEntry>> EntriesOf(GameModCatalogue c) => EntryKeys.GetValue(c, cat =>
    {
        var map = new Dictionary<string, List<GameEntry>>(StringComparer.Ordinal);
        foreach (var e in cat.Data.Entries)
        {
            var key = $"{string.Join(",", e.Stats.OrderBy(s => s, StringComparer.Ordinal))}|{e.Level}|{string.Join("\n", e.Lines.Select(l => l.Text))}";
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(e);
        }
        return map;
    });

    Dictionary<string, ModInfo>? _modsById;

    Dictionary<string, ModInfo> ModsById(IReadOnlyList<ModInfo> every) =>
        _modsById ??= every.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    /// <summary>A card for a family of the catalogue with no row in modifiers.json (an augment or a bonded line): its lines and tiers as the picker has them.</summary>
    static FamilyRow RowFromCatalogue(ModFamily f, Placement where, ModClass cls, ModCategories categories)
    {
        var top = f.Tiers.FirstOrDefault();
        var side = f.Generation is "prefix" or "suffix" ? f.Generation : "other";
        var lines = top?.Lines ?? f.Lines.Select(l => l.Shown).ToList();
        return new FamilyRow
        {
            Text = f.Shown,
            StarKey = where.CanStar ? where.TradeText : "",
            TopLines = lines.Count > 0 ? string.Join("\n", lines) : f.Shown,
            Side = side,
            Section = where.Section,
            SectionOrder = where.Order,
            Subs = where.Section == BaseSection ? SubsOf(categories, [f.TradeText]) : [],
            KindText = f.Generation.Length > 0 ? f.Generation : "other",
            DomainText = "",
            Type = f.Group,
            RollsOn = "rolls on: " + cls.Name + " (the price check's groupings)",
            Tiers = f.Tiers.Select((t, i) => new TierRow
            {
                Tier = $"T{i + 1}", Name = t.Name, Needs = t.Level > 0 ? $"item level {t.Level}" : "-", Rolls = string.Join("\n", t.Lines), RollsOn = cls.Name,
                Level = t.Level,
            }).ToList(),
            TierLine = $"{f.Tiers.Count} {(f.Tiers.Count == 1 ? "tier" : "tiers")}" + (top is { Level: > 0 } ? $" · T1 at item level {top.Level}" : ""),
            Facts =
            [
                new("Group", f.Group, "the price check's grouping (the game's soul core stats)"),
                new("Rolls on", cls.Name, "how often: not in the game's files"),
                new("Game stat", f.Lines.SelectMany(l => l.GameStats).FirstOrDefault() ?? "-", f.Lines.Count > 1 ? $"{f.Lines.Count} lines" : ""),
            ],
            Search = string.Join("\n", new[] { f.Shown, f.Group, where.Section }.Concat(f.Tiers.Select(t => t.Name)).Concat(f.Tiers.SelectMany(t => t.Lines))).ToLowerInvariant(),
        };
    }

    /// <summary>
    /// His importance groupings, read as the picker reads them (each time a class is shown); none when the file cannot be read (every modifier then
    /// "Not sorted yet", as in the picker).
    /// </summary>
    static ModCategories Categories()
    {
        // F9 of the fresh check: read once per change of the file (its time and size), not on every filter change.
        DateTime stamp;
        long size;
        try
        {
            var file = new FileInfo(Paths.Config(ModCategories.FileName));
            (stamp, size) = file.Exists ? (file.LastWriteTimeUtc, file.Length) : (DateTime.MinValue, -1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { (stamp, size) = (DateTime.MinValue, -1); }
        lock (CategoriesGate)
        {
            if (_categories is { } kept && _categoriesStamp == (stamp, size)) return kept;
            ModCategories read;
            try { read = ModCategories.Load(); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { read = new ModCategories { Categories = [] }; }
            _categoriesStamp = (stamp, size);
            return _categories = read;
        }
    }

    static readonly object CategoriesGate = new();
    static ModCategories? _categories;
    static (DateTime, long) _categoriesStamp;

    /// <summary>His groupings' names in the picker's order: his file's order (an empty one left out), then "Not sorted yet".</summary>
    public static List<string> SubOrder() =>
        [.. Categories().Categories.Where(c => c.Mods.Count > 0).Select(c => c.Name).Where(n => n.Length > 0 && n != ModCategories.NotSorted && n != ModCategories.Totals).Distinct(),
            ModCategories.NotSorted];

    /// <summary>
    /// The groupings a base modifier sits in: ModCategories.CategoriesOf of the picker's trade text (each of a card's families'), "Not sorted yet" when
    /// none - the picker's own rule (MainWindow.AffixPicker.cs).
    /// CLAUDE-CHOICE(compendium-base-subsections): "Base modifiers" holds his groupings as sub-sections (Common, Uncommon ... Not sorted yet - his file's
    /// order, an empty grouping left out), each split Prefixes / Suffixes; a modifier his file puts in two groupings shows in both, as in the picker |
    /// IMPLIES: a hybrid of a Common and an Uncommon line has a card in each; the section's count counts it once.
    /// </summary>
    static List<string> SubsOf(ModCategories categories, IReadOnlyList<string> tradeTexts)
    {
        var subs = tradeTexts.SelectMany(categories.CategoriesOf).Distinct(StringComparer.Ordinal).ToList();
        return subs.Count > 0 ? subs : [ModCategories.NotSorted];
    }

    static readonly Regex LordName = new(@"^(?:of (?<lord>[A-Z][\w-]*)|(?<lord>[A-Z][\w-]*)'s)$", RegexOptions.Compiled);

    /// <summary>
    /// The Abyssal Lord of a modifier - UCM2, Dillon 12-06 22:03 UTC: "One thing about the desecrated modifiers is they have like Amamamu and like
    /// other Abyssal Lord tags. Can we make sure those are on there?" The game tags a lord's modifiers with him (amanamu_mod, kurgal_mod, ulaman_mod -
    /// a bookkeeping tag the chips leave out) and names them for him ("of Amanamu", "Kurgal's").
    /// CLAUDE-CHOICE(compendium-lord-from-tag): a modifier's lord is its lord tag ("x_mod" read as X); the lord tags are the "x_mod" tags some
    /// modifier named for X ("of X" / "X's") carries - read from the data, no list of lords or mods typed in; a modifier with no lord tag takes the
    /// lord its own name gives, when that name is a lord's (F3 of the fresh check: the tag is his "Abyssal Lord tags") | IMPLIES: the Talisman
    /// mod AbyssModTalismanUlamanSuffixGainXRageOnMeleeHit, named "of Ulaman" but tagged kurgal_mod, reads Kurgal, as the game's tag says;
    /// "of Union" or "Tul's" is no lord (no modifier so named carries "union_mod" / "tul_mod").
    /// </summary>
    public static IEnumerable<string> LordsOf(ModInfo mod, IReadOnlyDictionary<string, string> lordTags)
    {
        var tagged = mod.Tags.Where(lordTags.ContainsKey).Select(t => lordTags[t]).Distinct(StringComparer.Ordinal).ToList();
        if (tagged.Count > 0) return tagged;
        return LordName.Match(mod.Name) is { Success: true } m && lordTags.Values.Contains(m.Groups["lord"].Value, StringComparer.Ordinal) ? [m.Groups["lord"].Value] : [];
    }

    Func<string, bool>? _showsTag;

    /// <summary>Whether a modifier tag shows as a chip, on a card or over the list: the tags the game shows (compendium-tags-as-game-shows,
    /// TagColours.GameShows - his 12-29 "elemental damage and elemental aren't [both tags]"), read once from the game's tags list. Made on first use
    /// (the first class's families are built on a pool thread; two threads making it at once make the same test).</summary>
    public bool ShowsTag(string tag) => (_showsTag ??= TagColours.GameShows(Set.Modifiers?.Tags))(tag);

    Dictionary<string, string>? _lordTags;

    /// <summary>The lord tags of the data ("amanamu_mod" -> "Amanamu"): an "x_mod" tag a modifier named "of X" / "X's" carries; and the Conquerors'
    /// tags ("conquerors_ezomyte_mod" -> "Eldra"), read from the Bloodvials' bases (ConquerorsTags).</summary>
    Dictionary<string, string> LordTags(IReadOnlyList<ModInfo> every)
    {
        if (_lordTags is not null) return _lordTags;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var m in every)
            if (LordName.Match(m.Name) is { Success: true } hit && hit.Groups["lord"].Value is var lord && m.Tags.Contains(lord.ToLowerInvariant() + "_mod", StringComparer.Ordinal))
                map[lord.ToLowerInvariant() + "_mod"] = lord;
        foreach (var (tag, name) in ConquerorsTags(every, Set?.Bases?.Bases.Select(b => (b.Id, b.Name)) ?? []))
            map.TryAdd(tag, name);
        return _lordTags = map;
    }

    static readonly Regex ConquerorTag = new(@"^conquerors_(?<w>[a-z]+)_mod$", RegexOptions.Compiled);
    static readonly Regex ConquerorItem = new(@"^\S+ of (?<name>[A-Z][\w-]*)$", RegexOptions.Compiled);
    const string ConquerorsReforge = "Metadata/Items/Currency/ConquerorsReforge";

    /// <summary>
    /// The Conqueror a 1.0 Bloodmark modifier belongs to, for its first chip - Dillon 12-11: "this is also a new item Bloodvial of Eldra that comes with
    /// the new release ... these come with new modifier pools id love to get pulled". The game tags the Bloodmark mods conquerors_karui_mod,
    /// conquerors_ezomyte_mod, conquerors_maraketh_mod and conquerors_vampire_mod and names them all "of Blood", so the name gives no Conqueror.
    /// CLAUDE-CHOICE(compendium-bloodvial-chips): a "conquerors_w_mod" tag some modifier carries reads as the name after "of" of the currency whose base id
    /// starts Metadata/Items/Currency/ConquerorsReforge + W (Ezomyte -> "Bloodvial of Eldra" -> Eldra; Vampire -> "Bloodvial of Sevira" and "Bloodstone of
    /// Sevira" -> Sevira) - read from the data, no list typed in; a W whose items give no one name (none, or two names) gets no chip | IMPLIES: the
    /// mods' chips read Komaki, Eldra, Rithva and Sevira, the filter row gets those four, and which Bloodvial gives which mods rests on the base ids'
    /// words, not on a table linking them (none was found in the 1.0 schema).
    /// </summary>
    internal static IEnumerable<(string Tag, string Name)> ConquerorsTags(IReadOnlyList<ModInfo> every, IEnumerable<(string Id, string Name)> bases)
    {
        var tags = every.SelectMany(m => m.Tags).Where(t => ConquerorTag.IsMatch(t)).Distinct(StringComparer.Ordinal).ToList();
        if (tags.Count == 0) yield break;
        var items = bases.Where(b => b.Id.StartsWith(ConquerorsReforge, StringComparison.Ordinal)).ToList();
        foreach (var tag in tags)
        {
            var w = ConquerorTag.Match(tag).Groups["w"].Value;
            var prefix = ConquerorsReforge + char.ToUpperInvariant(w[0]) + w[1..];
            var names = items.Where(b => b.Id.StartsWith(prefix, StringComparison.Ordinal))
                .Select(b => ConquerorItem.Match(b.Name)).Where(h => h.Success).Select(h => h.Groups["name"].Value)
                .Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 1) yield return (tag, names[0]);
        }
    }

    /// <summary>
    /// A modifier's section by its kind, from the data's Domain and Generation - used on "Every modifier", for a class the picker's catalogue does not
    /// hold (or before it is read), and for a class's modifiers of no family the catalogue's groupings hold (CatalogueSections is the class's source) (UCM1, Dillon 12-06 21:47 UTC: "Can we have sections for
    /// like base modifiers and like all the different kinds of sections we have for the modifiers?"; 07:49: "put them in the groupings as like sort of we
    /// have them where like threads might put that as like a threads might grouping ... Like otherworldly prefix ... the groupings we've already made,
    /// leave those").
    /// CLAUDE-CHOICE(compendium-section-names): the sections a class has are named as the app's existing groupings name the same pools
    /// (GameModCatalogue: item prefixes and suffixes "Base modifiers", the desecrated domain "Desecrated Modifiers", item corrupted "Corrupted", an
    /// item "unique" generation that rolls on the class "Orb of Sacrifice", an essence-only affix "Essence"); any other kind by its own words (item:
    /// its generation, "Talisman"; another domain: "Monster modifiers", "Heist npc modifiers" ...), and on "Every modifier" the unique items' own lines
    /// "Unique item modifiers" | IMPLIES: no list of kinds is typed in - a kind the game adds shows as its own section. (The catalogue's sections -
    /// Otherworldly, the Genesis Tree, the soul cores, Augment ... - come from CatalogueSections, compendium-sections-from-catalogue.)
    /// CLAUDE-CHOICE(compendium-section-order): Base modifiers first, then Desecrated Modifiers, Essence, Corrupted, Orb of Sacrifice (the groupings'
    /// own order), any other item kind A to Z, then the other domains A to Z | IMPLIES: the regular prefixes and suffixes open the page.
    /// </summary>
    public static (int Order, string Name) SectionOf(ModInfo top, bool every)
    {
        static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].Replace('_', ' ');
        var gen = top.Generation;
        switch (top.Domain)
        {
            case "item" or "":
                if (gen is "prefix" or "suffix") return top.EssenceOnly ? (20, "Essence") : (0, "Base modifiers");
                if (gen == "corrupted") return (30, "Corrupted");
                if (gen == "unique") return every ? (60, "Unique item modifiers") : (40, "Orb of Sacrifice");
                return (50, Cap(gen.Length > 0 ? gen : "other") + " modifiers");
            case "desecrated":
                return (10, "Desecrated Modifiers");
            // CLAUDE-CHOICE(compendium-bloodmark-section): 1.0's Bloodvial reforging mods (domain "bloodmark") are one section named with his word and the
            // game's - Dillon 12-11: "these come with new modifier pools id love to get pulled these are called bloodforged modifiers"; the game's strings say
            // "Bloodmark modifier" and nowhere "Bloodforged" - after Desecrated on "Every modifier"; on a class page after the picker's own groupings (the
            // picker holds no bloodmark group), and every one of them also in "New in 1.0" at the top | IMPLIES: searching "bloodforged" or "bloodmark"
            // finds the section; each card's first chip is its Bloodvial (LordTags).
            case "bloodmark":
                return (15, "Bloodforged Modifiers (Bloodmark)");
            default:
                return (100, Cap(top.Domain) + " modifiers");
        }
    }

    // ---- uniques ----

    static List<UniqueGroup> BuildUniques(GameDataSet set, CompendiumBaseline? baseline, KeywordBook book, out int count)
    {
        var all = (set.Uniques?.Uniques ?? []).Select(u =>
        {
            var facts = new List<Fact>
            {
                // UniqueStashLayout.ShowIfEmptyChallengeLeague: HYPOTHESIS, strongly supported (GameDataFiles.cs) - so it is worded as a hint.
                new("Drops", u.Drops ? "still drops" : "no longer drops", "the game's unique collection (a hint)"),
                new("Collection", u.StashName.Length > 0 ? u.StashName : "-", u.AlternateArt ? "an alternate art" : u.Key),
            };
            if (u.GoldPrice > 0) facts.Add(new("Gold price", u.GoldPrice.ToString("N0", CultureInfo.InvariantCulture), "the game's vendor gold"));
            if (u.Origin is { Length: > 0 } o) facts.Add(new("Origin", o.Replace("{0}", "").Trim(), "the unique's origin (UniqueOrigins)"));
            var lines = UniqueLines(u);
            var level = u.RequiredLevel is > 0 ? $"Requires level {u.RequiredLevel}" : "";
            return new UniqueRow
            {
                Info = u,
                IsNew = baseline?.IsNewUnique(u) ?? false,
                ChangedTip = baseline?.ChangedUnique(u) ?? "",
                Sub = (u.Base.Length > 0 ? u.Base : (u.StashName.Length > 0 ? u.StashName : "-")) + (u.RequiredLevel is > 0 ? $" · level {u.RequiredLevel}" : "")
                      + (u.Drops ? "" : " · no longer drops"),
                Facts = facts,
                Note = u.Note,
                Base = u.Base,
                LevelText = level,
                ImplicitLines = lines.Implicits,
                ModLines = lines.Lines,
                VariantText = lines.Shown.Length > 0 ? "Variant shown: " + lines.Shown : "",
                OtherVariants = lines.Others,
                Keywords = book.OfLines(lines.Implicits.Concat(lines.Lines)),
                LinesFrom = lines.FromPob2 ? "Lines from Path of Building 2 (pob2), where the game's own files do not word them" : "",
                Search = $"{u.Name}\n{u.StashName}\n{u.Flavour}\n{u.Origin}\n{u.Base}\n{string.Join("\n", lines.Implicits.Concat(lines.Lines).Concat(lines.Others.SelectMany(v => v.Lines)))}".ToLowerInvariant(),
            };
        }).ToList();
        count = all.Count;
        // CLAUDE-CHOICE(compendium-unique-classes): the uniques are grouped by their collection category (UniqueStashTypes: Body Armour, Wand ...), as
        // the game files give no unique its base's item class; "Every unique" first, then the categories in the game's order | IMPLIES: the left list is
        // the unique collection's, its names singular as the game writes them.
        var groups = new List<UniqueGroup> { new() { Name = "Every unique", Items = all.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList() } };
        groups.AddRange(all.GroupBy(u => u.Info.StashName.Length > 0 ? u.Info.StashName : "Other")
            .Select(g => new UniqueGroup { Name = g.Key, Items = g.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList() }));
        // T116 (Dillon 12-10 16:06 UTC: "And then same thing with uniques. I'd love to have a new section, call it like new in 1.0."): the uniques 0.5
        // did not have, first in the list.
        // CLAUDE-CHOICE(compendium-new-group-default): "New in 1.0" sits at the top of the list but the list still opens on "Every unique" (and the
        // Skills list on "Every gem") | IMPLIES: the Compendium opens as before; the new ones are one click away. No group when nothing is new.
        if (all.Where(u => u.IsNew).OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } added)
            groups.Insert(0, new UniqueGroup { Name = CompendiumBaseline.SectionName, Items = added, IsNew = true });
        return groups;
    }

    /// <summary>
    /// A unique's implicits and lines for its card and detail (TM16, Dillon 12-06 16:48: "We need to see what the modifiers are on these unique items in
    /// the compendium here.") - from uniques.json (T's merge): Implicits and Mods, each mod's Lines (one modifier can have two), its Variants (empty =
    /// every variant) and From ("game" / "pob2"); the unique's Variants and SelectedVariants (what Path of Building shows first).
    /// CLAUDE-CHOICE(compendium-unique-variants): the lines shown are those of the variants Path of Building shows first (SelectedVariants; the lines of
    /// every variant when it names none); each other variant follows by name with only the lines it has that the shown ones do not | IMPLIES: a unique
    /// with versions reads as its current version, the older ones named below it.
    /// </summary>
    public static (List<string> Implicits, List<string> Lines, string Shown, List<VariantLines> Others, bool FromPob2) UniqueLines(UniqueInfo u)
    {
        var selected = new HashSet<string>(u.SelectedVariants, StringComparer.Ordinal);
        bool Shown(UniqueMod m) => m.Variants.Count == 0 || selected.Count == 0 || m.Variants.Any(selected.Contains);
        var implicits = u.Implicits.Where(Shown).SelectMany(m => m.Lines).ToList();
        var lines = u.Mods.Where(Shown).SelectMany(m => m.Lines).ToList();
        var shownLines = new HashSet<string>(implicits.Concat(lines), StringComparer.Ordinal);
        var others = selected.Count == 0 ? [] : u.Variants.Where(v => !selected.Contains(v))
            .Select(v => new VariantLines(v, u.Implicits.Concat(u.Mods).Where(m => m.Variants.Contains(v)).SelectMany(m => m.Lines).Where(l => !shownLines.Contains(l)).ToList()))
            .Where(v => v.Lines.Count > 0).ToList();
        var fromPob2 = u.ModsFrom == "pob2" || u.Implicits.Concat(u.Mods).Any(m => m.From == "pob2");
        return (implicits, lines, string.Join(", ", u.SelectedVariants), others, fromPob2);
    }

    // ---- skills ----

    static List<GemKind> BuildGemKinds(GameDataSet set, CompendiumBaseline? baseline)
    {
        var gems = set.Skills?.Gems ?? [];
        var spiritLevels = SpiritLevels(gems);
        List<GemKind> kinds =
        [
            new() { Name = "Every gem", Kind = "", Count = gems.Count },
            new() { Name = "Skill gems", Kind = "active", Count = gems.Count(g => g.Kind == "active" && !IsSpirit(g, spiritLevels)) },
            // T117 (Dillon 12-10 18:43 UTC: "for the spirit skills, can we do like categories for like dex requirement, strength dex requirement")
            new() { Name = "Spirit gems", Kind = "spirit", Count = gems.Count(g => IsSpirit(g, spiritLevels)) },
            new() { Name = "Support gems", Kind = "support", Count = gems.Count(g => g.Kind == "support") },
            new() { Name = "Meta gems", Kind = "meta", Count = gems.Count(g => g.Kind == "meta") },
        ];
        // T116 (Dillon 12-10 16:06 UTC: "with every gem, like under skills, we have all this stuff. I'd love to have like a new section for it."): the
        // gems 0.5 did not have, first (compendium-new-group-default: the list still opens on "Every gem").
        if (baseline is not null && gems.Count(baseline.IsNewGem) is var added and > 0)
            kinds.Insert(0, new() { Name = CompendiumBaseline.SectionName, Kind = GemKind.NewKind, Count = added });
        return kinds;
    }

    static string KindName(string kind) => kind switch { "active" => "Skill gem", "spirit" => "Spirit gem", "support" => "Support gem", "meta" => "Meta gem", _ => "Gem" };
    static string ColourName(string colour) => colour switch { "str" => "Strength", "dex" => "Dexterity", "int" => "Intelligence", _ => "" };

    static List<GemRow> BuildGems(GameDataSet set, CompendiumBaseline? baseline)
    {
        var shown = (set.Skills?.GemTags ?? []).ToDictionary(t => t.Id, t => t.Name, StringComparer.Ordinal);
        var spiritLevels = SpiritLevels(set.Skills?.Gems ?? []);
        return (set.Skills?.Gems ?? []).Select(g =>
        {
            var spirit = IsSpirit(g, spiritLevels);
            var kindKey = spirit ? "spirit" : g.Kind;
            // CLAUDE-CHOICE(compendium-gem-tags): a gem's chips are its tags with a shown name (GemTags.Name); hidden tags (strength, grants_active_skill)
            // are left out | IMPLIES: the chips read as the game's own gem tags ("Spell", "AoE"), not as table ids.
            var tags = g.Tags.Select(t => shown.GetValueOrDefault(t) ?? "").Where(t => t.Length > 0).Distinct().ToList();
            var description = g.Skill?.Description is { Length: > 0 } d ? d : g.SupportText.Length > 0 ? g.SupportText : "No description in the game's files.";
            var sources = SourceLines(g);
            var weapon = WeaponWords(g);
            var facts = new List<Fact>();
            if (weapon.Length > 0) facts.Add(new("Weapon", weapon, g.WeaponTypes.Count > 0 ? "what the skill needs" : ""));
            var attrs = new[] { ("Strength", g.Attributes.Str), ("Dexterity", g.Attributes.Dex), ("Intelligence", g.Attributes.Int) }.Where(a => a.Item2 > 0).ToList();
            if (attrs.Count > 0) facts.Add(new("Attributes", string.Join(" · ", attrs.Select(a => $"{a.Item1} {a.Item2}%")), "share of its attribute requirement"));
            if (g.Skill is { CastTimeMs: > 0 } s) facts.Add(new("Cast time", $"{s.CastTimeMs / 1000.0:0.00} s", s.Name));
            if (g.Families.Count > 0) facts.Add(new("Support family", string.Join(", ", g.Families), ""));
            if (g.CraftingTypes.Count > 0) facts.Add(new("Gem cutting", string.Join(", ", g.CraftingTypes), "the cutting window's groups"));
            if (g.Lineage) facts.Add(new("Found as", "lineage", ""));
            var groups = GroupsOf(g, spirit);
            var colour = ColourName(g.Colour);
            var levels = g.Levels.Select(l => new LevelView(l.Level, l.Level.ToString(CultureInfo.InvariantCulture),
                    $"Level {l.Level}" + (l.RequiredLevel > 0 ? $" · character level {l.RequiredLevel}" : "") + (l.Label is { Length: > 0 } label ? $" · {label}" : ""),
                    l.Props ?? [], l.Lines ?? [], (l.Sets ?? []).Select(x => new LevelSet(x.Label ?? "", x.Props ?? [], x.Lines ?? [])).ToList()))
                .ToList();
            return new GemRow
            {
                Gem = g,
                IsNew = baseline?.IsNewGem(g) ?? false,
                ChangedTip = baseline?.ChangedGem(g) ?? "",
                KindKey = kindKey,
                Sub = KindName(kindKey) + (colour.Length > 0 ? " · " + colour : "") + (g.MaxLevel > 1 ? $" · {g.MaxLevel} levels" : g.MaxLevel == 1 ? " · 1 level" : ""),
                Tags = tags,
                TagChips = g.Tags.Where(t => (shown.GetValueOrDefault(t) ?? "").Length > 0).DistinctBy(t => shown[t])
                    .Select(t => new TagChip(shown[t], TagColours.FamilyOf(t))).ToList(),
                Source = sources.Count > 0 ? sources[0] + (sources.Count > 1 ? $" (+{sources.Count - 1} more)" : "") : "",
                SourceLines = sources,
                WeaponText = weapon,
                Groups = groups,
                LevelViews = levels.Any(l => !l.IsEmpty) ? levels : [],
                Description = description,
                Facts = facts,
                Levels = g.Levels.Select(l => new LevelRow(l.Level.ToString(CultureInfo.InvariantCulture),
                    l.RequiredLevel > 0 ? $"character level {l.RequiredLevel}" : "none",
                    l.Cost.Length > 0 ? string.Join(" / ", l.Cost) : "-")).ToList(),
                Search = $"{g.Name}\n{string.Join(" ", tags)}\n{description}\n{KindName(kindKey)}\n{string.Join(" ", g.Families)}\n{string.Join("\n", sources)}\n{weapon}\n{string.Join(" ", groups.Select(x => x.Title))}".ToLowerInvariant(),
            };
        }).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---- skills: where a gem comes from and its groups (TM17) ----
    // Dillon 12-06 16:48: "These skills, we need to say where their source is from ... on the left, there needs to be a second menu here that says, like,
    // under skill gems, for example, it shows something like the weapon type, and then if it's from a like weapon, then it just needs to say its source"
    // / "support gems, we need to care about what level of support gem can make them, and that's how they should be grouped".
    // The data: skills.json format 2 (T's merge) - UncutLevel / UncutGem / UncutNote, WeaponTypes (bases.json class ids) / WeaponText, Sources (Kind,
    // Names, Detail) / SourceNote, CraftingTypes; Levels with Props, Lines, Sets.

    /// <summary>The weapons a skill needs, in words: the game's own words when it has them ("Any Melee Martial Weapon"), else the classes' shown names.</summary>
    public static string WeaponWords(GemInfo g) =>
        g.WeaponText.Length > 0 ? g.WeaponText : string.Join(", ", Weapons(g).Select(GameModRolls.ClassName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// A skill's weapon classes without the ones GameModRolls never names (IsLeftOutClass - Dillon 12-05 22:43: "Axes, flails, and claws don't exist").
    /// CLAUDE-CHOICE(compendium-weapons-left-out): claws, axes and flails are left out of a skill's weapons and the weapon menu, unless they are all
    /// the skill names | IMPLIES: the menu has no Claws / Flails / One or Two Hand Axes group; a skill only for those keeps them.
    /// </summary>
    static List<string> Weapons(GemInfo g)
    {
        var kept = g.WeaponTypes.Where(c => !GameModRolls.IsLeftOutClass(c)).ToList();
        return kept.Count > 0 ? kept : g.WeaponTypes;
    }

    /// <summary>
    /// A gem's groups for the second menu and the grid's headers (order, title). T117 (Dillon 12-10 18:43 UTC, whole in ITEMS.md): "archon of chayula is
    /// in crossbows but this isnt really crossbow related. can we add a generic attack category where crossbow category or any weapon category has its
    /// specific to weapon only?" / "we have an unarmed category, so leave them in the unarmed category section" / "for the spirit skills, can we do like
    /// categories for like dex requirement, strength dex requirement" / "I don't know if you need like a generic like unsorted one" / "The one exception
    /// to this is spells ... can we not have it sort by like wands and staves? Instead, can it be like occult and elemental? Because those are how the
    /// game sorts it." - his go 12-10 18:51 UTC.
    /// A skill or meta gem cut from a gem is under each of the game's own gem-cutting groups it is in (skills.json CraftingTypes, SkillGems.CraftingTypes:
    /// Bow, Crossbow, Mace, Quarterstaff, Spear, then Elemental, Occult, Primal) - a gem the game puts in two is in both. A skill not cut from a gem: "Any
    /// weapon" when the game says it takes any weapon ("Any Martial Weapon", "Any Melee Martial Weapon, Unarmed"); its one weapon's group when it needs one
    /// kind ("Bow", "Mace", "Unarmed", "Talisman"); else "Other skills"; and "Not cut from a gem" as well. A spirit gem only by the attributes it needs.
    /// CLAUDE-CHOICE(compendium-gem-cutting-groups): a not-cut skill's one weapon is named as the game's group is (Warstaff = Quarterstaff, one and two
    /// hand maces = Mace, any shield or buckler = Shield), so "Bow Shot" sits with the cut bow skills | IMPLIES: the menu has one "Bow", one "Mace"; a
    /// skill for two kinds of weapon that are not one group (maces, swords and axes) is under "Other skills".
    /// CLAUDE-CHOICE(compendium-spirit-only-there): a spirit gem shows only under Spirit gems (by attribute), not also under its gem-cutting groups |
    /// IMPLIES: Skill gems' Mace group has no Herald of Ash; its card says "Spirit gem".
    /// CLAUDE-CHOICE(compendium-support-groups-uncut-level): a support is under the uncut support gem that cuts it - skills.json's UncutGem ("Uncut
    /// Support Gem (Level 3)"), by UncutLevel - then "Lineage supports" and "Not cut from a gem" | IMPLIES: the menu reads level 1 up.
    /// </summary>
    public static List<(int Order, string Title)> GroupsOf(GemInfo g, bool spirit = false)
    {
        if (g.Kind == "support")
        {
            if (g.UncutLevel > 0) return [(g.UncutLevel, g.UncutGem.Length > 0 ? g.UncutGem : $"Uncut Support Gem (Level {g.UncutLevel})")];
            return [g.Lineage ? (900, "Lineage supports") : (910, "Not cut from a gem")];
        }
        if (spirit) return [AttributeGroup(g)];
        if (g.CraftingTypes.Count > 0)
            return g.CraftingTypes.Distinct(StringComparer.Ordinal).Select(c => (SpellGroups.Contains(c) ? 200 : 100, c)).ToList();
        if (g.Kind != "active") return [(900, "Not cut from a gem")];
        List<(int Order, string Title)> list =
            g.WeaponText.Contains("Any", StringComparison.OrdinalIgnoreCase) && g.WeaponText.Contains("Weapon", StringComparison.OrdinalIgnoreCase)
                ? [(700, "Any weapon")]
                : Weapons(g).Select(WeaponGroup).Distinct(StringComparer.Ordinal).ToList() is [var one] ? [(100, one)] : [(800, "Other skills")];
        if (g.UncutLevel == 0 && !g.Craftable) list.Add((900, "Not cut from a gem"));
        return list;
    }

    /// <summary>The game's gem-cutting groups for spells (after the weapons' in the menu).</summary>
    static readonly HashSet<string> SpellGroups = new(["Elemental", "Occult", "Primal"], StringComparer.Ordinal);

    /// <summary>A weapon class's group, as the game's gem-cutting groups name it (compendium-gem-cutting-groups).</summary>
    static string WeaponGroup(string cls) => cls switch
    {
        "Warstaff" => "Quarterstaff",
        "Buckler" => "Shield",
        "Targe" => "Shield",   // CLAUDE-CHOICE(shield-classes-1.0): 1.0's third shield class
        // Dillon 12-11 17:0x UTC, his picture of Skills > Dagger (4 skills, "Dagger & Trap" 24 below it): "dagger skilsl are missing still". 1.0 names its
        // dagger gem-cutting group "Dagger & Trap" (skills.json CraftingTypes); a dagger-only skill not cut from a gem (Dagger Stab, Parry, Batwing
        // Brume) goes there too, as compendium-gem-cutting-groups means, so there is one dagger entry and no "Dagger" of 4 beside it.
        "Dagger" or "TrapTool" => "Dagger & Trap",
        _ when cls.EndsWith("Mace", StringComparison.Ordinal) => "Mace",
        _ when cls.EndsWith("Sword", StringComparison.Ordinal) => "Sword",
        _ when cls.EndsWith("Axe", StringComparison.Ordinal) => "Axe",
        _ when cls.Contains("Shield", StringComparison.Ordinal) => "Shield",
        _ => cls,
    };

    /// <summary>A spirit gem's group by the attributes it needs: Strength, Dexterity, Intelligence, then the pairs, then "No attribute".</summary>
    static (int Order, string Title) AttributeGroup(GemInfo g)
    {
        var a = g.Attributes;
        var parts = new[] { (a.Str > 0, "Strength"), (a.Dex > 0, "Dexterity"), (a.Int > 0, "Intelligence") };
        var named = parts.Where(p => p.Item1).Select(p => p.Item2).ToList();
        if (named.Count == 0) return (300, "No attribute");
        var first = Array.FindIndex(parts, p => p.Item1);
        var last = Array.FindLastIndex(parts, p => p.Item1);
        return (named.Count == 1 ? 100 + first : 200 + first * 3 + last, string.Join(" / ", named));
    }

    /// <summary>
    /// The uncut gem levels whose cut skill gems are all persistent - the levels the game's Uncut Spirit Gems cut (0.5: 4, 8 and 14; no persistent buff is
    /// cut at any other level, VERIFIED in skills.json 12-10).
    /// CLAUDE-CHOICE(compendium-spirit-gems): a spirit gem is a cut skill gem tagged persistent at one of those levels, or tagged persistent and buff at any
    /// level - the game's files do not name which uncut gem cuts a skill gem (GameDataBuilder's uncut-note), so this reads it from the levels (HYPOTHESIS
    /// that the game sorts them so) | IMPLIES: 43 spirit gems in 0.5 (Wolf Pack among them, Skeletal Reaver and Tame Beast not); a skill not cut from
    /// a gem (Discipline, the item-granted heralds) is never one.
    /// </summary>
    static HashSet<int> SpiritLevels(IEnumerable<GemInfo> gems) =>
        gems.Where(g => g.Kind == "active" && g.UncutLevel > 0).GroupBy(g => g.UncutLevel).Where(l => l.All(g => HasTag(g, "persistent")))
            .Select(l => l.Key).ToHashSet();

    static bool IsSpirit(GemInfo g, HashSet<int> spiritLevels) =>
        g.Kind == "active" && g.UncutLevel > 0 && HasTag(g, "persistent") && (spiritLevels.Contains(g.UncutLevel) || HasTag(g, "buff"));

    static bool HasTag(GemInfo g, string tag) => g.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Where a gem comes from, in words, one line per source (skills.json's Sources; its SourceNote when it has none) - F3 of the round's check: no
    /// "granted" guessed for a gem the files say nothing of.
    /// CLAUDE-CHOICE(compendium-source-words): gem "cut from &lt;uncut gem&gt;" (its Detail when it names no gem), base "granted by the base &lt;names&gt;
    /// (&lt;classes&gt;)", passive "granted by the passive &lt;names&gt; (&lt;ascendancy&gt;)", mod "granted by the modifier &lt;its line&gt;", weapon "the default
    /// attack of &lt;weapon classes&gt;", shapeshift "the basic skill of &lt;forms&gt;"; at most three names, then "+N more" | IMPLIES: the card shows the first
    /// source (and "+N more"), the detail every one.
    /// </summary>
    public static List<string> SourceLines(GemInfo g)
    {
        static string Names(List<string> names) => names.Count == 0 ? "" : string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" +{names.Count - 3} more" : "");
        var lines = new List<string>();
        foreach (var s in g.Sources)
        {
            var names = Names(s.Names ?? []);
            var detail = s.Detail ?? "";
            lines.Add(s.Kind switch
            {
                "gem" => names.Length > 0 ? $"cut from {names}" : detail.Length > 0 ? detail : "cut from an uncut gem",
                "base" => $"granted by the base {names}" + (detail.Length > 0 ? $" ({detail})" : ""),
                "passive" => $"granted by the passive {names}" + (detail.Length > 0 ? $" ({detail})" : ""),
                "mod" => "granted by the modifier " + (detail.Length > 0 ? detail : names),
                "weapon" => $"the default attack of {names}",
                "shapeshift" => $"the basic skill of {names}",
                _ => (s.Kind + " " + names).Trim(),
            });
        }
        if (lines.Count == 0 && g.SourceNote.Length > 0) lines.Add(g.SourceNote);
        if (lines.Count == 0 && g.UncutGem.Length > 0) lines.Add("cut from " + g.UncutGem);
        if (lines.Count == 0 && g.UncutNote.Length > 0) lines.Add(g.UncutNote);
        if (lines.Count == 0) lines.Add("source: not in the game's files");
        return lines;
    }

    // ---- campaign ----

    static List<ActEntry> BuildActs(GameDataSet set)
    {
        if (set.Areas is null) return [];
        // CLAUDE-CHOICE(compendium-campaign-zones): an act's zones are its campaign areas in areas.json's order, towns and hideouts left out; an act with
        // no such zone gets no pill | IMPLIES: the act pills are the game's acts that have zones (Act 1-4 and the interludes as the files hold them).
        return set.Areas.Acts.Select(a => new ActEntry
        {
            Number = a.Number,
            Title = a.Title.Length > 0 ? a.Title : $"Act {a.Number}",
            Zones = set.Areas.Areas.Where(z => z.Campaign && z.Act == a.Number && !z.Town && !z.Hideout)
                .Select(z => new ZoneRow { Area = z, Search = $"{z.Name}\n{z.Id}".ToLowerInvariant() }).ToList(),
        }).Where(a => a.Zones.Count > 0).ToList();
    }

    /// <summary>True when every word of the query is in the row's search text (the query lowered and split at spaces).</summary>
    public static bool Matches(string search, string[] words)
    {
        foreach (var w in words)
            if (!search.Contains(w, StringComparison.Ordinal)) return false;
        return true;
    }

    public static string[] Words(string query) => query.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
