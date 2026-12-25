using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The one affix picker both pages use: the price check's "+ add a prefix / suffix / search term" (OpenAffixPicker, a line's numbers on sliders since
/// round 13) and the crafting page's builder and outcome editor ("tier N or better"; stay-open since round 13, MainWindow.PickerTarget.cs). Dillon 12-06 05:09: "the hybrid mods need to be here on the result. When
/// you're choosing prefixes, that one's relevant for some things. Honestly, ideally, there are all of the modifiers that can affect the weapon on this, not
/// just these ones, just because it makes it a bit easier to see. We'll put it in categories, maybe." / "Trying making an item now. And then same thing
/// with make an item. We're going to put them in categories." / "there's a bunch of pseudo modifiers, like specifically the ones that are typically
/// important are like total elemental resistance is important. Things like that, total chaos resistance as a search term."
/// The modifiers come from ModTiers' catalogue (every family the base rolls: regular, hybrid, desecrated), the totals from the trade site's pseudo stats,
/// the categories from config/mod-categories.json (ModCategories).
/// THE LOOK (approved 12-06, design/mockups/10, 10b, 10c, 10e): three panes - CATEGORY, MODIFIER, TIER - each line in a faint bubble of its own (Dillon
/// 12-06 09:42: "if we could do like a faint bubbling around them, and the only reason I bring that up is because some things are multiple lines"), the
/// modifiers' marks as coloured tags ("I like the ones with the tags"). The price check's picker (10e) stays open: + Add on every tier, a switch at its
/// top left between the item's sides (09:46: "I'd like to be able to like just add it from here, like a quick add button ... a little button in the top
/// left to just kind of like chunk between them ... prefix, suffixes, augments, corruptions, pseudos"), and the item building on its left (09:52: "it'd
/// be great to have like the item you can see it building like on the left here as you're doing it").
/// </summary>
public partial class MainWindow
{
    /// <summary>The picker's two modes: lines with their numbers in boxes (the price check), or "tier N or better" (the crafting page).</summary>
    enum AffixPickMode { Values, Tier }


    /// <summary>One row of the modifier list: a family, or one of the trade site's totals. Blocked: why it cannot be chosen ("" when it can).</summary>
    sealed record PickRow(ModFamily? Family, PseudoStat? Pseudo, string Shown, string Marks, List<string> Categories)
    {
        public string Blocked { get; init; } = "";
        /// <summary>The price check's picker (10e): the item's line this modifier (or this pseudo modifier) gave, when it is on the item already ("✓ on
        /// the item"); null when it is not.</summary>
        public ItemMod? OnItemLine { get; set; }
        public bool OnItem => OnItemLine != null;
        /// <summary>The line on it already has these words but came from another modifier (an essence's beside the normal one): a pick of this row takes
        /// its place, and the row has no "✓".</summary>
        public bool Twin { get; set; }
    }

    /// <summary>What the picker offers on one side (prefix, suffix, augment, corruption, pseudo): its modifiers and totals as rows, and its categories.</summary>
    sealed class PickSide
    {
        public string Generation = "";
        public List<ModFamily> Families = [];
        public bool FromGame;
        public List<PseudoStat> Totals = [];
        public List<PickRow> Rows = [];
        public List<string> GroupNames = [];
        public string? CategoriesWrong;
        /// <summary>A family of the game's own groups other than Base Prefix / Base Suffix (it goes in its group's category).</summary>
        public bool OwnGroup(ModFamily f) => FromGame && !IsBaseGroup(f);
    }

    /// <summary>"a prefix", "a suffix", "an augment", "a corruption", "a pseudo modifier".</summary>
    static string PickNoun(string generation) => generation switch
    {
        "prefix" => "a prefix", "suffix" => "a suffix", AugmentGen => "an augment", CorruptedGen => "a corruption", CultivatedGen => "a cultivated modifier", _ => "a pseudo modifier",
    };

    /// <summary>"prefixes", "suffixes", "augments", "corruptions", "cultivated modifiers".</summary>
    static string PickPlural(string generation) => generation switch
    {
        "prefix" => "prefixes", "suffix" => "suffixes", AugmentGen => "augments", CorruptedGen => "corruptions", CultivatedGen => "cultivated modifiers", _ => "pseudo modifiers",
    };

    /// <summary>A tier's chip: "T3", or "range" for a one-range modifier with no tier number (a cultivated one, cultivated-one-range).</summary>
    static string TierChip(FamilyTier t) => t.Number > 0 ? $"T{t.Number}" : "range";

    /// <summary>What the price check's item has already, for the stay-open picker (10e): the item's line a modifier gave, and its pseudo line.</summary>
    sealed record PickerOnItem(Func<ModFamily, ItemMod?> Family, Func<PseudoStat, ItemMod?> Total)
    {
        /// <summary>The tier names every modifier of the open side holds (set by GatherSide and after a change), or null while unknown.</summary>
        public HashSet<string>? Claimed { get; set; }
        /// <summary>True when the line on it already (Family's) came from this very modifier, not from another with the same words; null: not told apart.</summary>
        public Func<ModFamily, bool>? FromIt { get; init; }
        /// <summary>The row of a modifier whose words are on it already from another modifier (PickRow.Twin).</summary>
        public bool IsTwin(ModFamily f, ItemMod? line) => line != null && FromIt is { } fromIt && !fromIt(f);
    }

    /// <summary>The tier names the modifiers of one side hold (PickerOnItem.Claimed).</summary>
    static HashSet<string> ClaimedNames(IEnumerable<ModFamily> families) =>
        families.SelectMany(f => f.Tiers).Select(t => t.Name).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The line of the price check's item that a modifier of the picker's side gave, read from the item as it stands (again after every add or ✕). Review
    /// A-F1 / A-F3 (12-06): a hybrid is matched too, and only a line of its own kind counts.
    /// CLAUDE-CHOICE(on-item-own-kind): a prefix or a suffix matches only the item's affix lines (explicit, fractured, desecrated, crafted), never an implicit,
    /// a rune or an enchant line of the same stat; a line that names its mod (an advanced copy, a trade listing, a line he added) matches only a modifier
    /// of that name, so a hybrid's line never marks the one-line modifier of its stat and the reverse; a line that names no mod (a plain Ctrl+C) matches by
    /// its stat - a hybrid only when every one of its lines is there. An augment or a corruption matches the item's very line (its id, kind and all); a
    /// pseudo modifier only his pseudo lines | IMPLIES: a ring's implicit cold resistance no longer marks the suffix "+#% to Cold Resistance".
    /// </summary>
    static PickerOnItem OnItemLines(CheckEntry entry, string generation)
    {
        var mods = entry.Item.Mods;
        PickerOnItem? self = null;
        ItemMod? Family(ModFamily f)
        {
            if (IsSlotless(generation))
                return mods.FirstOrDefault(m => m.StatId != null && f.Lines.Any(l => l.StatId.Length > 0 && l.StatId == m.StatId));
            // Round 100, Dillon 12-21 13:2x UTC: "when i added rarity as a suffix it took away rarity from prefix that mod can roll in both pools". A line the
            // page knows is of the other side (its tier says "P" or "S") is never this side's modifier, whatever its stat - the suffix "Rarity of Items found"
            // no longer marks, nor replaces, the prefix "Hoarder's" line of the same stat; a line whose side is not known still matches by its stat.
            var side = f.Generation == "prefix" ? "P" : f.Generation == "suffix" ? "S" : "";
            var affix = mods.Where(m => IsAffixLine(m) && m.StatId != null && (side.Length == 0 || SideOf(m) is not { Length: > 0 } s || s == side)).ToList();
            var names = f.Tiers.Select(t => t.Name).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Count > 0 && affix.FirstOrDefault(m => f.Lines.Any(l => l.StatKey == m.StatKey) && m.Tiers.Any(t => names.Contains(t.Name))) is { } named)
                return named;
            bool Unnamed(ItemMod m) => m.Tiers.All(t => t.Name.Length == 0);
            // CLAUDE-CHOICE(named-line-unclaimed-by-stat): a line whose mod name no modifier of this side holds (a name the game's files spell otherwise, an
            // essence's line named after its essence) is matched by its stat, as a line with no name is (the round 12 re-check's finding 2) | IMPLIES: such
            // a line still marks its row "on the item", so a pick replaces it rather than adding a second one.
            bool Unclaimed(ItemMod m) => self?.Claimed is { } claimed && m.Tiers.All(t => t.Name.Length == 0 || !claimed.Contains(t.Name));
            var byStat = f.Lines.Select(l => affix.FirstOrDefault(m => m.StatKey == l.StatKey && (Unnamed(m) || names.Count == 0 || Unclaimed(m)))).ToList();
            return byStat.All(m => m != null) ? byStat[0] : null;
        }
        ItemMod? Total(PseudoStat p) => mods.FirstOrDefault(m => m.Kind == "pseudo" && m.StatId != null && m.StatKey == p.StatKey);
        self = new PickerOnItem(Family, Total);
        return self;
    }

    /// <summary>
    /// The modifiers, the totals and the categories one side of the picker offers; null with `why` when there is nothing to offer. `markHad` (the price
    /// check's picker, which stays open): a modifier already on the item is shown and marked "✓ on the item" (PickRow.OnItem) where the crafting page's
    /// picker leaves it out.
    /// The modifiers come from the game's files (GameMods, MainWindow.GameGroups.cs) once they are read, every group the item can have; until then (and
    /// for a base the game's files do not cover) from RePoE's catalogue as before. An augment or a corruption comes only from the game's files.
    /// </summary>
    PickSide? GatherSide(AffixPickMode mode, string what, IReadOnlyList<string> bases, string generation, Func<ModLine, bool> hadLine,
        Func<PseudoStat, bool> hadTotal, PickerOnItem? onItemMarks, string? itemClass, out string? why)
    {
        var markHad = onItemMarks != null;
        why = null;
        var totalsOnly = generation == "pseudo";
        var slotless = IsSlotless(generation);
        var families = new List<ModFamily>();
        var fromGame = false;
        bool Had(ModFamily f) => f.Lines.Count == 1 && hadLine(f.Lines[0]);
        // CLAUDE-CHOICE(picker-on-item-shown): the price check's picker, which stays open and adds as he goes (10e), shows a modifier the item has
        // already - a hybrid too (review A-F1) - marked "✓ on the item" as the mock-up draws it, and refuses to add it again (he takes his line off with
        // its ✕ first; the item's own line is named in the refusal); the crafting page's picker still leaves a one-line one out (picker-had-hybrid) |
        // IMPLIES: in the price check the list does not shrink as he adds, and one hybrid cannot be added twice.
        bool LeftOut(ModFamily f) => !markHad && Had(f);
        if (generation == CultivatedGen)
        {
            // Every cultivated modifier, on any unique (CultivatedMods: cultivated-all-offered).
            fromGame = true;
            families = CultivatedMods.Families().Where(f => !LeftOut(f)).ToList();
            if (families.Count == 0)
            {
                why = SlotlessWhy(generation, bases, itemClass, what) ?? $"\"{what}\" has every cultivated modifier already.";
                return null;
            }
        }
        else if (!totalsOnly && GameFamilies(bases, itemClass) is { } game)
        {
            // Dillon 12-06 07:49: "put them in the groupings ... Like otherworldly prefix, all of that." Every group's families on this side; a one-line
            // modifier whose stat the item has is left out, as below (CLAUDE-CHOICE(picker-had-hybrid)).
            fromGame = true;
            families = game.Where(f => f.Generation == generation && f.Tiers.Count > 0 && !LeftOut(f)).ToList();
            if (families.Count == 0 && slotless)
            {
                why = game.Any(f => f.Generation == generation) ? $"\"{what}\" has every {SlotlessWord(generation)} the game's files list for it already."
                    : $"The game's files list no {PickPlural(generation)} for \"{what}\".";
                return null;
            }
        }
        else if (slotless)
        {
            why = GameDataWhy() ?? $"The game's files list no {PickPlural(generation)} for \"{what}\".";
            return null;
        }
        else if (!totalsOnly)
        {
            if (_e.ModTiers is not { } table)
            {
                why = "RePoE's mod list is not loaded yet - try again in a moment.";
                return null;
            }
            if (bases.Count == 0)
            {
                why = "RePoE's base list is not in the data folder yet (the app downloads it at start) - try again in a moment.";
                return null;
            }
            var perBase = bases.Select(b => _e.Names.Tags(b) is { } tags ? table.FamiliesFor(tags, b) : null).OfType<IReadOnlyList<ModFamily>>().ToList();
            if (perBase.Count == 0)
            {
                why = $"\"{what}\" is not among RePoE's bases, so the modifiers it can roll are not known.";
                return null;
            }
            // CLAUDE-CHOICE(picker-had-hybrid): a one-line modifier is left out (not shown) when its stat is already on the item or outcome; a hybrid is
            // always offered, as the game rolls it beside the one-line modifier of the same stat (his Vortex Spire's two spell damage lines, 12-06 05:09;
            // his "the hybrid mods need to be here on the result" - a spear's physical damage and the physical damage and accuracy hybrid) | IMPLIES: a
            // hybrid the item already has is offered again (the lines cannot say which modifier gave them).
            families = ModTiers.Union(perBase).Where(f => f.Generation == generation && f.Tiers.Count > 0 && !LeftOut(f)).ToList();
        }
        // CLAUDE-CHOICE(picker-totals-where): the totals are offered with the price check's "pseudo" (its search-term button) and in every crafting pick
        // (Tier mode - the crafting page has no other way to add one), not with the price check's "+ add a prefix / suffix" (a total fills no slot) |
        // IMPLIES: the builder's prefix or suffix slot can hold a total.
        // An augment's or a corruption's picker offers no total (a total is no augment).
        var totals = totalsOnly || (mode == AffixPickMode.Tier && !slotless) ? ModTiers.PseudoStats().Where(p => markHad || !hadTotal(p)).ToList() : [];
        if (families.Count == 0 && totals.Count == 0)
        {
            why = totalsOnly ? "The trade site's pseudo modifiers are not known yet (its stat list loads at start) - try again in a moment."
                : fromGame ? $"The game's files list no {generation} for {what}."
                : $"RePoE lists no {generation} for {what} that the trade site can search.";
            return null;
        }
        var side = new PickSide { Generation = generation, Families = families, FromGame = fromGame, Totals = totals };
        // A family of the game's own groups other than Base Prefix / Base Suffix goes in its group's category (his "the rest of these should be kind of put
        // in the categories for what they are"); the base groups go in his categories (Common, Uncommon ...) as before.
        bool OwnGroup(ModFamily f) => side.OwnGroup(f);

        ModCategories categories;
        try { categories = ModCategories.Load(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            categories = new ModCategories { Categories = [] };
            side.CategoriesWrong = $"{ModCategories.FileName} was not read ({ex.Message}), so every modifier shows under \"{ModCategories.NotSorted}\".";
        }

        static string SideWord(string g) => g switch { "prefix" => "prefix", AugmentGen => "augment", CorruptedGen => "corruption", CultivatedGen => "cultivated", _ => "suffix" };
        // "Thrud's Might Prefix" -> "Thrud's Might" (the side is its own mark).
        static string GroupWord(string g) => g.EndsWith(" Prefix", StringComparison.Ordinal) || g.EndsWith(" Suffix", StringComparison.Ordinal) ? g[..^7] : g;
        var rows = new List<PickRow>();
        if (onItemMarks is not null) onItemMarks.Claimed = ClaimedNames(families);
        foreach (var f in families)
        {
            var marks = new List<string> { SideWord(f.Generation) };
            if (f.IsHybrid) marks.Add("hybrid");
            if (OwnGroup(f) && !slotless) marks.Add(GroupWord(f.Group));
            else if (OwnGroup(f) && f.Group != "Augment" && f.Group != "Corrupted" && f.Group != CultivatedMods.Group) marks.Add(f.Group);
            else if (!fromGame && f.Kind is ModKinds.Desecrated or ModKinds.Essence) marks.Add(f.Kind);
            // CLAUDE-CHOICE(unsearchable-family-blocked): a family with a line the trade site has no stat for (ModLine.Searchable false: "no trade stat",
            // "no text yet") is shown in gray with its note and cannot be chosen - it could not be searched | IMPLIES: a hybrid with one such line is not
            // offered for its other lines either.
            var blocked = f.Lines.FirstOrDefault(l => !l.Searchable) is { } cannot ? (cannot.Note.Length > 0 ? cannot.Note : "no trade stat") : "";
            // CLAUDE-CHOICE(reduced-crafting-blocked): a "reduced" line searched as the site's negative "increased" one (ModLine.Negated) is offered on the
            // price check only; the crafting search's "T{n} or better" and least roll count up from 0 | IMPLIES: the crafting page grays it with this note.
            if (blocked.Length == 0 && mode == AffixPickMode.Tier && f.Lines.Any(l => l.Negated)) blocked = "a reduced line: the crafting search cannot take it yet";
            if (blocked.Length > 0) marks.Add(blocked);
            var inCategories = OwnGroup(f) ? [f.Group] : categories.CategoriesOf(f.TradeText);
            rows.Add(new PickRow(f, null, f.Shown, string.Join(" · ", marks), inCategories.Count > 0 ? inCategories : [ModCategories.NotSorted])
            {
                Blocked = blocked, OnItemLine = onItemMarks?.Family(f), Twin = onItemMarks is { } had && had.IsTwin(f, had.Family(f)),
            });
        }
        // CLAUDE-CHOICE(picker-order): modifiers alphabetically by their text, a regular one before a hybrid or desecrated one of the same text; the totals
        // after them in the site's own order | IMPLIES: a hybrid sits beside the one-line modifier it starts with.
        rows = rows.OrderBy(r => r.Shown, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Marks, StringComparer.Ordinal).ToList();
        // His pseudo groups (mod-categories.json "pseudo"; Dillon 12-06 08:28: "I think they're gonna have different categories than the rest of them").
        // CLAUDE-CHOICE(pseudo-group-names): in the price check's pseudo picker (pseudo modifiers only) his names as they are; in a crafting pick, which shows
        // the item's own modifiers too, each starts "Pseudo: " ("Pseudo: Resistances" ... "Pseudo: Uncommon") | IMPLIES: the pseudo Uncommon never mixes
        // with his modifiers' Uncommon; a pseudo modifier the file does not place stays under "Pseudo modifiers".
        string PseudoName(string g) => totalsOnly ? g : $"Pseudo: {g}";
        rows.AddRange(totals.Select(p => new PickRow(null, p, p.Text, "pseudo modifier",
            categories.PseudoGroupsOf(p.Text) is { Count: > 0 } pseudoGroups ? pseudoGroups.Select(PseudoName).ToList() : [ModCategories.Totals])
        {
            OnItemLine = onItemMarks?.Total(p),
        }));

        // The categories: "All", his in the file's order, "Not sorted yet", the game's other groups the item has (poe2db's names and order), the totals -
        // each with how many of the modifiers (as the search leaves them) it holds. An augment's or a corruption's picker has no base modifier, so none of
        // his categories.
        var groupNames = new List<string> { PickAll };
        var baseFamilies = families.Count(f => !OwnGroup(f));
        if (!totalsOnly && (baseFamilies > 0 || families.Count == 0))
            groupNames.AddRange(categories.Categories.Select(c => c.Name).Where(n => n.Length > 0 && n != ModCategories.NotSorted && n != ModCategories.Totals).Distinct());
        if (baseFamilies > 0) groupNames.Add(ModCategories.NotSorted);
        groupNames.AddRange(GameModCatalogue.Order(families.Where(OwnGroup).Select(f => f.Group).Distinct()));
        // The pseudo groups in the file's order, each only when it holds one the picker offers; then "Pseudo modifiers" for any the file does not place.
        var pseudoRows = rows.Where(r => r.Pseudo != null).ToList();
        groupNames.AddRange(categories.Pseudo.Select(c => c.Name).Where(n => n.Length > 0).Distinct().Select(PseudoName)
            .Where(n => pseudoRows.Any(r => r.Categories.Contains(n))));
        if (pseudoRows.Any(r => r.Categories.Contains(ModCategories.Totals))) groupNames.Add(ModCategories.Totals);
        side.GroupNames = groupNames.Distinct().ToList();
        side.Rows = rows;
        return side;
    }

    /// <summary>The categories' first entry: every modifier.</summary>
    const string PickAll = "All";

    /// <summary>
    /// The picker window. `bases`: the base or bases whose modifiers are offered (several = any base of a class, put together by ModTiers.Union);
    /// `generation`: "prefix", "suffix", "augment", "corrupted" or "pseudo" (the totals only); `itemLevel`: the item's (Values mode; a tier above it is
    /// gray but can be chosen); `hadLine` / `hadTotal`: true for a line already on the item (left out, GatherSide; the stay-open picker marks what its
    /// item has through target.Marks instead). `why` takes the reason when nothing can be offered (no window then). `itemClass`: the class of "any base
    /// of a class" (the game's groups are asked for the class then).
    /// `target` (MainWindow.PickerTarget.cs): the picker stays open - each + Add puts the lines on that item at once (the price check's item, a crafting
    /// base being edited, an outcome), its left pane shows the item building (a line clicked opens its slider, TM1 / TM6), and its switch changes the
    /// side; what was added is on the item already when it closes. Since round 13 every picker is this one (TM6, TM9: "rather than get kicked out"):
    /// the one pick (no target, its "WHAT WILL BE ADDED" bar and Choose) went with its last caller, PickAffix (the round 13 check's F9).
    /// </summary>
    void ShowAffixPicker(AffixPickMode mode, string what, IReadOnlyList<string> bases, string generation, int? itemLevel, Func<ModLine, bool> hadLine,
        Func<PseudoStat, bool> hadTotal, Window? owner, out string? why, PickTarget target, string? itemClass = null)
    {
        if (GatherSide(mode, what, bases, generation, hadLine, hadTotal, target.Marks(generation), itemClass, out why) is not { } side) return;
        var totalsOnly = generation == "pseudo";
        var slotless = IsSlotless(generation);
        // The window's state, declared before any handler that reads it.
        // The stay-open picker's pseudo modifier: the number on its card's slider (TM1: no boxes).
        double pseudoLeast = 0;
        // The tier rows' parts, restyled when the picked tier changes: the picked one's T-chip white (and, 10e, its + Add).
        var tierParts = new List<(ListBoxItem Item, Border Chip, TextBlock ChipText, Button? Quick, bool Allowed)>();
        Button? totalAdd = null; // the pseudo modifier's card's button, while its card is shown
        var groupItems = new List<ListBoxItem>();
        var fillingGroups = false;
        // His stars on the modifiers, for the class being edited (MainWindow.Stars.cs; Dillon 12-06 10:00: "as we're sort of like going through prefixes
        // and suffixes while playing the game, you can go ahead and star them as you want to"). Set again for each side the switch shows.
        string? starClass = null;
        // The switch's sides (10e) and their buttons.
        var sideNames = new (string Gen, string Name)[] { ("prefix", "Prefixes"), ("suffix", "Suffixes"), (AugmentGen, "Augments"), (CorruptedGen, "Corruption"), ("pseudo", "Pseudo") };
        // CLAUDE-CHOICE(cultivated-switch-uniques): the switch shows "Cultivated" only where it can open (a unique's price check), so a rare's picker
        // keeps its five | IMPLIES: the crafting page's pickers never show it.
        if (generation == CultivatedGen || target.SideWhy(CultivatedGen) is null)
            sideNames = [.. sideNames[..4], (CultivatedGen, "Cultivated"), sideNames[4]];
        var switchButtons = new Dictionary<string, Button>();
        // The first two panes' widths, narrowed on a narrow screen (picker-narrow).
        var itemColumn = new ColumnDefinition { Width = new GridLength(330) };
        var categoryColumn = new ColumnDefinition { Width = new GridLength(220) };
        var narrowPanes = false;
        // The key of the line the last + Add put on (the check hook POE2PT_PICKER_ADJUST opens its slider).
        object? lastKey = null;
        // The stay-open picker's left pane (set below, once its handlers exist).
        PickPane pane = null!;

        string WindowTitle() => totalsOnly ? $"Add a pseudo modifier - {what}"
            : mode == AffixPickMode.Values ? $"Add {PickNoun(generation)} - {what}, {(itemLevel is { } titleLevel ? $"item level {titleLevel}" : "any item level")}"
            : $"Add {PickNoun(generation)} - {what}";
        // CLAUDE-CHOICE(picker-size): the mock-ups' 1560 x 880 (10, 10b, 10c) and, with the item on the left, 1820 x 880 (10e) - smaller when the screen's
        // work area is | IMPLIES: on a small screen the panes narrow and the lines wrap.
        var area = SystemParameters.WorkArea;
        var (winWidth, winHeight) = (Math.Min(1820, area.Width - 40), Math.Min(880, area.Height - 40));
        // A check run's picture at another screen size (picker-check-hooks): POE2PT_PICKER_SIZE=<width>x<height>, e.g. 1240x680 for a 1280 x 720 work area.
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_PICKER_SIZE")?.Split('x') is [var sizeW, var sizeH]
            && double.TryParse(sizeW, NumberStyles.Float, CultureInfo.InvariantCulture, out var testW) && double.TryParse(sizeH, NumberStyles.Float, CultureInfo.InvariantCulture, out var testH))
            (winWidth, winHeight) = (testW, testH);
        var win = Dialog(WindowTitle(), winWidth, winHeight);
        if (owner != null) win.Owner = owner;
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        win.Content = root;

        // ---- The header: (10e) the side switch, or (10, 10b, 10c) the base's picture; the title and what the picker does; the search; (the stay-open
        // picker) Done; the close button.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        root.Children.Add(head);
        var close = new Button { Content = "\uE711", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        close.ToolTip = $"Close: what you added stays on {target.Noun}";
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        // TM1: the bottom bar goes ("We wouldn't need this whole like enter your value sort of thing"), and the stay-open picker's Done with it.
        // CLAUDE-CHOICE(done-in-header): the stay-open picker's Done (the white button) moves to the header, left of the close button, so the bar under
        // the lists goes whole and its room goes to the lists | IMPLIES: Done is at the top right, not the bottom right of 10e.
        var done = new Button
        {
            Content = "Done", Style = (Style)FindResource("PrimaryButton"), MinHeight = 40, Width = 120, Margin = new Thickness(16, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = $"Closes the picker: what you added is on {target.Noun}",
        };
        done.Click += (_, _) => win.Close();
        DockPanel.SetDock(done, Dock.Right);
        head.Children.Add(done);
        var search = new TextBox { MinHeight = 40, Padding = new Thickness(38, 7, 14, 7) };
        var searchGlyph = new TextBlock
        {
            Text = "\uE721", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, Foreground = Muted(), IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
        };
        var searchWords = new TextBlock
        {
            Text = "Search the modifiers", Foreground = PickerRes("OnSurfaceFaint"), FontSize = 14, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(39, 0, 0, 0),
        };
        var searchBox = new Grid { Width = 520, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { search, searchGlyph, searchWords } };
        DockPanel.SetDock(searchBox, Dock.Right);
        head.Children.Add(searchBox);
        // The side switch (10e), built below once its parts exist.
        var switchPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var headLeft = new Border
        {
            Background = PickerRes("Glass"), BorderBrush = PickerRes("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(3), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Child = switchPanel,
        };
        DockPanel.SetDock(headLeft, Dock.Left);
        head.Children.Add(headLeft);
        var title = new TextBlock { Style = (Style)FindResource("Headline"), TextWrapping = TextWrapping.Wrap, FontSize = (double)FindResource("TitleMd") };
        var intro = new TextBlock { Foreground = Muted(), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, intro } });
        // Review A-F4 (12-06): on a narrow screen (1280 DIPs: 1080p at 150%) the header keeps room for its title - the search box gives way first, from
        // the mock-up's 520 down to 220 - and the item and category panes narrow.
        // CLAUDE-CHOICE(picker-narrow): the title keeps at least 300 px; the search box takes what is left up to 520 (at least 220); under 1500 px wide the
        // item pane is 270 (not 330) and the categories 190 (not 220; 210 not 250 in the crafting picker) | IMPLIES: on a narrow screen the search box
        // is shorter than the mock-up's and long category names wrap sooner.
        void FitWidth()
        {
            var room = head.ActualWidth - headLeft.ActualWidth - headLeft.Margin.Right - close.ActualWidth - close.Margin.Left - searchBox.Margin.Left - 300
                       - done.ActualWidth - done.Margin.Left;
            searchBox.Width = Math.Clamp(room, 220, 520);
            var narrow = root.ActualWidth < 1500;
            if (narrow != narrowPanes)
            {
                narrowPanes = narrow;
                ShowTiers(); // the tier rows drawn again for the width
            }
            itemColumn.Width = new GridLength(narrow ? 270 : 330);
            categoryColumn.Width = new GridLength(narrow ? 190 : 220);
        }

        // The note when his categories file could not be read; (the stay-open picker) under it, what the last + Add, ✕ or switch said.
        var wrong = new TextBlock { Foreground = VerdictRed, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
        var notes = new StackPanel { Children = { wrong, hint } };
        Grid.SetRow(notes, 1);
        root.Children.Add(notes);

        // ---- The panes: (10e) the item so far; the categories; the modifiers; the tiers.
        var panes = new Grid();
        Grid.SetRow(panes, 2);
        root.Children.Add(panes);
        panes.ColumnDefinitions.Add(itemColumn);
        panes.ColumnDefinitions.Add(categoryColumn);
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var column = 0;
        DockPanel Pane(UIElement? heading)
        {
            var body = new DockPanel();
            if (heading != null)
            {
                DockPanel.SetDock(heading, Dock.Top);
                body.Children.Add(heading);
            }
            var section = new Border { Style = (Style)FindResource("Section"), Padding = new Thickness(12), Margin = new Thickness(column == 0 ? 0 : 16, 0, 0, 0), Child = body };
            Grid.SetColumn(section, column++);
            panes.Children.Add(section);
            return body;
        }
        DockPanel Heading(string words, TextBlock? right)
        {
            var h = new DockPanel { Margin = new Thickness(6, 2, 6, 8) };
            if (right != null)
            {
                DockPanel.SetDock(right, Dock.Right);
                h.Children.Add(right);
            }
            h.Children.Add(new TextBlock { Text = words, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0) });
            return h;
        }
        TextBlock HeadNote() => new() { FontSize = 11, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center };

        var itemPane = new StackPanel();
        Pane(null).Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = itemPane,
                Padding = new Thickness(0, 0, 2, 0),
            });
        var categoryList = PickerList();
        Pane(Heading("CATEGORY", null)).Children.Add(categoryList);
        var modCount = HeadNote();
        var modList = PickerList();
        Pane(Heading("MODIFIER", modCount)).Children.Add(modList);
        var tierNote = HeadNote();
        var tierHeading = Heading(mode == AffixPickMode.Tier ? "TIER IT MUST BE AT LEAST" : "TIER", tierNote);
        var tierList = PickerList();
        Pane(tierHeading).Children.Add(tierList);

        // CLAUDE-CHOICE(escape-closes): Escape closes the picker as the close button does, with what was added left on the item | IMPLIES: Escape never
        // undoes an add.
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            win.Close();
        };

        void Say(string text, bool problem = true)
        {
            hint.Foreground = problem ? VerdictRed : PickerRes("VerdictBetter");
            hint.Text = text;
            hint.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        bool Matches(PickRow r, List<string> words) => words.All(w => r.Shown.Contains(w, StringComparison.OrdinalIgnoreCase) || r.Marks.Contains(w, StringComparison.OrdinalIgnoreCase));

        UIElement RowContent(PickRow r)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (starClass != null && r.Family is { } starred && PickerStar(starClass, starred) is { } star) g.Children.Add(star);
            var shown = new TextBlock
            {
                Text = r.Shown, Foreground = r.Blocked.Length > 0 ? Muted() : TextColour(), FontSize = 13, FontWeight = FontWeights.Medium,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(shown, 1);
            g.Children.Add(shown);
            // Its marks as tags (10): its side, hybrid, its group or kind, a note on why it cannot be searched; "✓ on the item" first (10e).
            var marks = new WrapPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            if (r is { OnItem: true, Twin: false }) marks.Children.Add(PickChip(target.OnWord, PickGreenSoft, PickerRes("Live")));
            foreach (var mark in r.Marks.Split(" · ", StringSplitOptions.RemoveEmptyEntries)) marks.Children.Add(MarkChip(mark, r.Blocked));
            Grid.SetColumn(marks, 2);
            g.Children.Add(marks);
            // CLAUDE-CHOICE(row-tags-under-when-narrow): when a row's tags would take more than 45% of its width (a narrow window, a hybrid with three or four
            // tags), they go on a line of their own under the modifier's words, from the left - at 1240 wide a hybrid's words read one word a line beside
            // them; they come back beside the words only under 40% (a band, so a row never flips back and forth), and only a change of the row's width
            // moves them (the round 12 re-check's finding 1) | IMPLIES: in a narrow picker some rows are two lines taller; at 1920 a row with four tags (a
            // hybrid on the item) has them under its words too.
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.SizeChanged += (_, e) =>
            {
                if (!e.WidthChanged) return; // a height change is the move itself
                marks.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var tags = marks.DesiredSize.Width - marks.Margin.Left - marks.Margin.Right;
                var isUnder = Grid.GetRow(marks) == 1;
                var under = isUnder ? tags > g.ActualWidth * 0.40 : tags > g.ActualWidth * 0.45;
                if (under == isUnder) return;
                Grid.SetRow(marks, under ? 1 : 0);
                Grid.SetColumn(marks, under ? 1 : 2);
                Grid.SetColumnSpan(marks, under ? 2 : 1);
                marks.HorizontalAlignment = under ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                marks.Margin = under ? new Thickness(0, 4, 0, 0) : new Thickness(10, 0, 0, 0);
            };
            return g;
        }

        // A category's row: its name, and how many of the modifiers (as the search leaves them) it holds; faint when none.
        UIElement CategoryContent(string name, int count)
        {
            var row = new DockPanel();
            var n = new TextBlock
            {
                Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 11, Foreground = count > 0 ? Muted() : PickerRes("OnSurfaceFaint"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            };
            DockPanel.SetDock(n, Dock.Right);
            row.Children.Add(n);
            row.Children.Add(new TextBlock
            {
                Text = name, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = count > 0 ? TextColour() : PickerRes("OnSurfaceFaint"),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            });
            return row;
        }

        void Fill()
        {
            var words = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var shown = side.Rows.Where(r => Matches(r, words)).ToList();
            foreach (var g in groupItems)
            {
                var name = g.Tag as string ?? "";
                g.Content = CategoryContent(name, name == PickAll ? shown.Count : shown.Count(r => r.Categories.Contains(name)));
            }
            var group = (categoryList.SelectedItem as ListBoxItem)?.Tag as string ?? PickAll;
            var keep = (modList.SelectedItem as ListBoxItem)?.Tag;
            modList.Items.Clear();
            foreach (var r in shown.Where(x => group == PickAll || x.Categories.Contains(group)))
            {
                var item = new ListBoxItem { Content = RowContent(r), Tag = r, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 5) };
                if (r.Blocked.Length > 0)
                {
                    item.IsEnabled = false;
                    item.ToolTip = $"Cannot be chosen: {r.Blocked} - the trade site has no stat for a line of it, so it could not be searched.";
                    ToolTipService.SetShowOnDisabled(item, true);
                }
                // The row's text for screen readers and UI Automation (the row is a panel, which has no name of its own).
                System.Windows.Automation.AutomationProperties.SetName(item, r.Marks.Length > 0 ? $"{r.Shown} · {r.Marks}" : r.Shown);
                modList.Items.Add(item);
                if (ReferenceEquals(r, keep)) modList.SelectedItem = item;
            }
            modCount.Text = $"{modList.Items.Count} of {side.Rows.Count}";
        }
        search.TextChanged += (_, _) =>
        {
            searchWords.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Fill();
        };
        categoryList.SelectionChanged += (_, _) =>
        {
            if (!fillingGroups) Fill();
        };

        void StyleTiers()
        {
            foreach (var (item, chip, chipText, quick, allowed) in tierParts)
            {
                var on = item.IsSelected;
                chip.Background = on ? PickerRes("Primary") : PickerRes("Glass");
                chipText.Foreground = on ? PickerRes("OnPrimary") : allowed ? PickerRes("OnSurface") : PickerRes("OnSurfaceFaint");
                chipText.FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium;
                if (quick != null) quick.Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button));
            }
        }

        // What a tier's button says: "+ Add", or "Replace" while the modifier is on already (Dillon 12-12 11:01 UTC: "anywhere you're selecting a modifier,
        // you're replacing it"). CLAUDE-CHOICE(button-says-replace): the word on the button changes with what it does | IMPLIES: the tier buttons of a
        // modifier with "✓ on the item" read "Replace".
        // Round 115b: a rune on the price check's item while a socket is open is put in again (AddAnotherRune), so its buttons read "+ Add" (Dillon 12-25:
        // "i cantbadd two iron runes cause it says replace").
        void AddWords(Button b, bool on)
        {
            var again = on && target.AddsAgain(generation);
            b.Content = on && !again ? "Replace" : "+ Add";
            b.ToolTip = again ? $"Puts another of this in an open socket: its line on {target.Noun} adds up both, as the game shows two of a kind. The picker stays open for the next one."
                : (mode, on) switch
            {
                (AffixPickMode.Values, false) => "Adds this tier to the item at its lowest roll; click its line on the left to raise it on a slider. The picker stays open for the next one.",
                (AffixPickMode.Values, true) => "Puts this tier, at its lowest roll, in place of the line the item has now; click its line on the left to raise it on a slider. The picker stays open.",
                (_, false) => $"Adds this to {target.Noun} at this tier or better; click its line on the left to move its tier on a slider. The picker stays open for the next one.",
                _ => $"Puts this tier or better in place of the line {target.Noun} has now; click its line on the left to move its tier on a slider. The picker stays open.",
            };
        }

        // The pseudo modifier's card's button, the same way.
        void TotalWords(Button b, bool on)
        {
            b.Content = on ? "Replace it" : "+ Add it";
            b.ToolTip = on ? $"Puts this number in place of the one {target.Noun} has now." : null;
        }

        ListBoxItem TierItem(string chipWord, UIElement middle, object tag, bool allowed, string automation, Action? quickAdd)
        {
            var chipText = new TextBlock { Text = chipWord, FontSize = 13, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var chip = new Border { Width = 36, Height = 28, CornerRadius = new CornerRadius(999), Child = chipText, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel();
            DockPanel.SetDock(chip, Dock.Left);
            row.Children.Add(chip);
            Button? quick = null;
            if (quickAdd != null)
            {
                // Dillon 12-06 09:46: "I'd like to be able to like just add it from here, like a quick add button." It adds the tier at its lowest roll
                // (the crafting page's: "T{n} or better").
                quick = new Button { Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                AddWords(quick, (modList.SelectedItem as ListBoxItem)?.Tag is PickRow { OnItem: true });
                quick.Click += (_, _) => quickAdd();
                DockPanel.SetDock(quick, Dock.Right);
                row.Children.Add(quick);
            }
            // Review A-F7 (12-06): a tier above the item level is clearly gray - its words at 45% and its chip faint - and can still be chosen.
            // CLAUDE-CHOICE(tier-above-level-dim): the tier's words dimmed to 45% (not only the Muted colour, which read like the others) | IMPLIES: its
            // + Add stays at full strength, as it can still be added.
            if (!allowed) middle.Opacity = 0.45;
            row.Children.Add(middle);
            var item = new ListBoxItem { Content = row, Tag = tag, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 5), Foreground = allowed ? TextColour() : Muted() };
            System.Windows.Automation.AutomationProperties.SetName(item, automation);
            tierParts.Add((item, chip, chipText, quick, allowed));
            return item;
        }

        TextBlock Words13(string s, Brush brush) => new() { Text = s, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = brush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        // The pseudo modifier's card in the tier pane (10c): it has no tiers. The stay-open picker's card has its slider and + Add (TM1); the one
        // pick's sends him to the box below.
        UIElement TotalCard(PseudoStat p)
        {
            var stack = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = p.Text, Style = (Style)FindResource("TitleSmText"), TextWrapping = TextWrapping.Wrap },
                    new TextBlock
                    {
                        Text = "A pseudo modifier: the trade site adds it up from the item's lines, so it has no tiers. Move the slider to the number it must be at least, then + Add it.",
                        Foreground = Muted(), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                    },
                },
            };
            // CLAUDE-CHOICE(pseudo-starts-at-zero): the card's slider starts at 0 and + Add needs a number above 0 | IMPLIES: no total is added that
            // asks nothing; he moves it first (and again on the left once it is on).
            pseudoLeast = 0;
            var least = new ValueEditor([PseudoTier(null)], 0, 0);
            least.Changing += v => pseudoLeast = v;
            stack.Children.Add(new Border { Margin = new Thickness(0, 12, 0, 0), Child = PickSlider($"total:{p.Id}", "At least", least, v => pseudoLeast = v) });
            var addTotal = new Button { Style = (Style)FindResource("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 8, 0, 0) };
            TotalWords(addTotal, (modList.SelectedItem as ListBoxItem)?.Tag is PickRow { OnItem: true });
            totalAdd = addTotal;
            addTotal.Click += (_, _) => Add();
            stack.Children.Add(addTotal);
            return new Border
            {
                BorderBrush = PickerRes("Outline"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), Padding = new Thickness(16),
                Margin = new Thickness(6, 0, 6, 0), Child = stack,
            };
        }

        void ShowTiers()
        {
            tierList.Items.Clear();
            tierParts.Clear();
            totalAdd = null;
            if (modList.SelectedItem is not ListBoxItem { Tag: PickRow row }) return;
            if (row.Pseudo is { } p)
            {
                tierList.Items.Add(new ListBoxItem { Content = TotalCard(p), Padding = new Thickness(0), Background = Brushes.Transparent, Focusable = false, Template = BareItem() });
                return;
            }
            if (row.Family is not { } family) return;
            ListBoxItem? first = null;
            foreach (var t in family.Tiers)
            {
                // CLAUDE-CHOICE(augment-no-item-level): an augment's tiers are never grayed by the item level - a rune goes in any item's socket.
                var allowed = mode == AffixPickMode.Tier || generation == AugmentGen || itemLevel is not { } atLevel || t.Level <= atLevel;
                var lineBrush = TextColour(); // a tier above the item level is dimmed as a whole (tier-above-level-dim)
                UIElement middle;
                string text;
                if (mode == AffixPickMode.Values)
                {
                    // 10: the tier's chip, its item level, its lines one above the other (a hybrid's two).
                    text = $"{TierChip(t)}   item level {t.Level}   {t.Text}";
                    var g = new Grid();
                    var levelWords = new TextBlock { Text = $"item level {t.Level}", FontSize = 11, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center };
                    var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    // On a narrow window (picker-narrow) the item level sits above the tier's lines, which keep the row's width.
                    if (narrowPanes) lines.Children.Add(levelWords);
                    else
                    {
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        g.Children.Add(levelWords);
                        Grid.SetColumn(lines, 1);
                    }
                    foreach (var l in t.Lines) lines.Children.Add(Words13(l, lineBrush));
                    g.Children.Add(lines);
                    middle = g;
                }
                else
                {
                    // 10b: "T1 or better · needs item level 73 · +(23-25)% to Critical Damage Bonus".
                    text = $"T{t.Number} or better      (T{t.Number} needs item level {t.Level})   {t.Text}";
                    var g = new Grid();
                    var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    // The tier pane is narrow (the item pane takes 330): "or better" and the item level sit above the tier's lines.
                    lines.Children.Add(new TextBlock { Text = $"or better · needs item level {t.Level}", FontSize = 11, Foreground = Muted() });
                    g.Children.Add(lines);
                    foreach (var l in t.Lines) lines.Children.Add(Words13(l, lineBrush));
                    middle = g;
                }
                ListBoxItem? item = null;
                var tier = t;
                item = TierItem(TierChip(t), middle, t, allowed, text, () =>
                {
                    tierList.SelectedItem = item;
                    Add(tier);
                });
                if (!allowed)
                {
                    item.ToolTip = $"Needs item level {t.Level}; this item is {itemLevel}.";
                    ToolTipService.SetShowOnDisabled(item, true);
                }
                tierList.Items.Add(item);
                if (allowed) first ??= item;
            }
            if (mode == AffixPickMode.Tier)
            {
                ListBoxItem? any = null;
                any = TierItem("*", Words13("Any tier", TextColour()), 0, true, "Any tier", () =>
                {
                    tierList.SelectedItem = any;
                    Add(0);
                });
                tierList.Items.Add(any);
            }
            StyleTiers();
            // Values mode: the best tier the item's level allows is chosen first, else the lowest (as before). Tier mode: none (CLAUDE-CHOICE(builder-no-tier-default)).
            if (mode == AffixPickMode.Values) tierList.SelectedItem = first ?? tierList.Items.Cast<ListBoxItem>().LastOrDefault();
        }
        modList.SelectionChanged += (_, _) => ShowTiers();

        // A tier row picked shows nothing more: each row's + Add (or a double click) adds it.
        tierList.SelectionChanged += (_, _) => StyleTiers();

        // ---- The stay-open picker's item (10e): the left pane (target.DrawPane), the switch, what an add or a ✕ changes.
        pane = new PickPane
        {
            Panel = itemPane, SwitchTo = gen => SwitchTo(gen), Say = (words, problem) => Say(words, problem), Changed = () => AfterChange(),
            Redraw = () => DrawItem(),
        };

        void DrawSwitch()
        {
            foreach (var (gen, name) in sideNames)
            {
                var b = switchButtons[gen];
                var on = gen == generation;
                var count = target.SideCount(gen);
                b.Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button));
                b.Background = on ? PickerRes("Primary") : Brushes.Transparent;
                b.BorderBrush = on ? PickerRes("Primary") : Brushes.Transparent;
                var words = new StackPanel { Orientation = Orientation.Horizontal };
                words.Children.Add(new TextBlock
                {
                    Text = name, FontSize = 13, FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium, Foreground = on ? PickerRes("OnPrimary") : Muted(),
                });
                if (count.Length > 0)
                    words.Children.Add(new TextBlock
                    {
                        Text = count, FontSize = 13, Margin = new Thickness(5, 0, 0, 0), Foreground = on ? PickerRes("OnPrimary") : PickerRes("OnSurfaceFaint"),
                        Opacity = on ? 0.6 : 1,
                    });
                b.Content = words;
                var no = target.SideWhy(gen);
                b.IsEnabled = no is null;
                b.ToolTip = no ?? $"Show the {PickPlural(gen)} {target.Noun} can have; + Add puts one on it.";
                ToolTipService.SetShowOnDisabled(b, true);
            }
        }

        void DrawItem()
        {
            pane.Generation = generation;
            target.DrawPane(pane);
        }

        // After an add or a ✕: what the item has is read again, so the rows' "✓ on the item", the pane and the switch's counts follow it.
        void AfterChange()
        {
            var marks = target.Marks(generation);
            marks.Claimed = ClaimedNames(side.Rows.Where(r => r.Family is not null).Select(r => r.Family!));
            foreach (var r in side.Rows)
            {
                r.OnItemLine = r.Family is { } f ? marks.Family(f) : r.Pseudo is { } p ? marks.Total(p) : null;
                r.Twin = r.Family is { } of && marks.IsTwin(of, r.OnItemLine);
            }
            foreach (var li in modList.Items.OfType<ListBoxItem>())
                if (li.Tag is PickRow r) li.Content = RowContent(r);
            // The tiers' buttons follow it too: "Replace" once the modifier is on, "+ Add" again when it is taken off.
            var onNow = (modList.SelectedItem as ListBoxItem)?.Tag is PickRow { OnItem: true };
            foreach (var (_, _, _, quick, _) in tierParts)
                if (quick != null) AddWords(quick, onNow);
            if (totalAdd != null) TotalWords(totalAdd, onNow);
            DrawItem();
            DrawSwitch();
        }

        // ---- One side loaded into the window: the titles, the categories, the stars, the lists.
        void LoadSide()
        {
            win.Title = WindowTitle();
            var families = side.Families;
            var source = side.FromGame ? "from the game's files: every group it can have, as poe2db groups them" : "from RePoE's mods: one-line, hybrid and desecrated";
            var greyNote = side.Rows.Any(r => r.Blocked.Length > 0) ? ". A modifier in gray has a line the trade site has no stat for, so it cannot be searched" : "";
            if (mode == AffixPickMode.Values)
            {
                // 10e: "Grand Spear, any item level" / "30 prefixes it can roll. + Add puts a tier on the item at its lowest roll; the picker stays open for
                // the next one."
                // CLAUDE-CHOICE(live-intro-short): the mock-up's short words, with the gray-row and item-level notes after them when they apply; where the
                // modifiers come from (the game's files or RePoE) is in the words' tooltip | IMPLIES: the source is one hover away, not on screen.
                title.Text = $"{what}, {(itemLevel is { } level ? $"item level {level}" : "any item level")}";
                intro.Text = (totalsOnly
                        ? $"The trade site's pseudo modifiers ({side.Totals.Count}): each adds up every line of its kind on the item. Move its slider to the number it must be at least, then + Add it"
                        : $"{families.Count} {PickPlural(generation)} it can {(slotless ? "take" : "roll")}"
                          + (slotless ? $" ({(generation == AugmentGen ? "it goes in the item's sockets" : generation == CultivatedGen ? "a Vaal unique modifier, searched as a cultivated unique" : "the item becomes corrupted, and its search asks for corrupted items")}, in no prefix or suffix slot)" : "")
                          + ". + Add puts a tier on the item at its lowest roll; click a line on the left to raise its numbers on a slider")
                    + "; the picker stays open for the next one" + greyNote
                    + (totalsOnly ? "." : itemLevel is { } introLevel ? $". A tier in gray needs a higher item level than this item's {introLevel}." : ". The item level is not ticked, so every tier can be chosen.");
                intro.ToolTip = totalsOnly ? null : slotless
                    ? generation == CultivatedGen ? "From the game's files (data/game/modifiers.json): every Vaal unique modifier, as the files do not say which unique takes which." : $"From the game's files: {string.Join(" and ", generation == AugmentGen ? AugmentGroups : CorruptionGroups)}."
                    : $"The {PickPlural(generation)} {what} can roll, {source}.";
            }
            else
            {
                // The crafting page's stay-open picker (TM6, TM9): the same short words as 10e, for "tier N or better".
                title.Text = what;
                intro.Text = (totalsOnly
                        ? $"The trade site's pseudo modifiers ({side.Totals.Count}): each adds up every line of its kind. Move its slider to the number it must be at least, then + Add it"
                        : $"{families.Count} {PickPlural(generation)} it can {(slotless ? "take" : "roll")}"
                          + (bases.Count != 1 ? " (all of its bases together)" : "")
                          + $". + Add puts it on {target.Noun} at that tier or better (T1 is the best); click a line on the left to move its tier on a slider")
                    + "; the picker stays open for the next one" + greyNote + ".";
                intro.ToolTip = totalsOnly ? null : slotless
                    ? generation == CultivatedGen ? "From the game's files (data/game/modifiers.json): every Vaal unique modifier, as the files do not say which unique takes which." : $"From the game's files: {string.Join(" and ", generation == AugmentGen ? AugmentGroups : CorruptionGroups)}."
                    : $"The {PickPlural(generation)} {what} can roll, {source}.";
            }
            tierNote.Text = totalsOnly ? "" : mode == AffixPickMode.Tier ? "T1 is the best" : "+ Add puts the tier on at its lowest roll";
            wrong.Text = side.CategoriesWrong ?? "";
            wrong.Visibility = side.CategoriesWrong is null ? Visibility.Collapsed : Visibility.Visible;
            fillingGroups = true;
            categoryList.Items.Clear();
            groupItems = side.GroupNames.Select(n => new ListBoxItem { Tag = n, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 5) }).ToList();
            foreach (var g in groupItems) categoryList.Items.Add(g);
            categoryList.SelectedItem = groupItems[0];
            fillingGroups = false;
            starClass = PickerStarClass(bases, itemClass, generation);
            modList.Items.Clear();
            Fill();
            DrawSwitch();
            DrawItem();
        }

        void SwitchTo(string gen)
        {
            if (gen == generation) return;
            if (target.SideWhy(gen) is { } no)
            {
                Say(no);
                return;
            }
            if (GatherSide(mode, what, bases, gen, hadLine, hadTotal, target.Marks(gen), itemClass, out var none) is not { } next)
            {
                Say(none ?? $"Nothing to offer for {PickPlural(gen)}.");
                return;
            }
            generation = gen;
            totalsOnly = gen == "pseudo";
            slotless = IsSlotless(gen);
            side = next;
            // CLAUDE-CHOICE(switch-keeps-search): the search box keeps what he typed when the side changes | IMPLIES: "life" typed on Prefixes still filters
            // Suffixes.
            LoadSide();
            Say("");
        }
        foreach (var (gen, _) in sideNames)
        {
            var b = new Button { Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0), FontSize = 13 };
            b.Click += (_, _) => SwitchTo(gen);
            switchButtons[gen] = b;
            switchPanel.Children.Add(b);
        }

        // The stay-open picker: a pick put on its item at once (target.Add), the picker left open, the pane and the rows' marks drawn again.
        void Give(PickWhat w)
        {
            if (target.Busy() is { } busy)
            {
                Say(busy);
                return;
            }
            var did = target.Add(w);
            if (!did.Added)
            {
                if (did.Words.Length > 0) Say(did.Words);
                return;
            }
            lastKey = did.Key;
            AfterChange();
            Say(did.Words, problem: false);
        }

        // `at`: the tier to add (a tier row's + Add; 0 = "any tier"); null: the tier row picked (a double click).
        void Add(object? at = null)
        {
            Say("");
            if (modList.SelectedItem is not ListBoxItem { Tag: PickRow row } || row.Blocked.Length > 0) return;
            // Dillon 12-11 01:21 UTC: "when selecting the same mod of a different tier, this goes for price check and crafting bases it should just
            // replace the same mod with the new one." 12-12 11:01 UTC: "In this point, we still get an error up here. Again, this should kind of be
            // anywhere you're selecting a modifier, you're replacing it, sort of thing, in general. For it all."
            // So a modifier picked while it is on already replaces its line wherever the picker opens: a prefix, suffix, hybrid, augment, corruption or
            // pseudo modifier, on the price check's item (a line he added and the item's own line alike), a crafting base and an outcome. Nothing is
            // refused for being on already.
            var replacing = row.OnItemLine;
            if (row.Pseudo is { } p)
            {
                if (pseudoLeast <= 0)
                {
                    Say("Move the slider to the number it must be at least first.");
                    return;
                }
                Give(new PickWhat(null, null, p, pseudoLeast, false, replacing));
                return;
            }
            if (row.Family is not { } family) return;
            var tag = at ?? (tierList.SelectedItem as ListBoxItem)?.Tag;
            if (tag is not (FamilyTier or int)) return;
            var pick = new PickWhat(family, tag as FamilyTier, null, null, side.OwnGroup(family), replacing);
            if (mode == AffixPickMode.Values && pick.Tier is null) return;
            Give(pick);
        }
        // A double click on a tier adds it as before; not on its own + Add, which has added it already.
        tierList.MouseDoubleClick += (_, e) =>
        {
            for (var at = e.OriginalSource as DependencyObject; at != null && at is not ListBoxItem; at = VisualTreeHelper.GetParent(at))
                if (at is System.Windows.Controls.Primitives.ButtonBase or Slider) return;
            Add();
        };
        LoadSide();
        root.SizeChanged += (_, _) => FitWidth();
        win.Loaded += (_, _) =>
        {
            search.Focus();
            PickerCheckSelect(modList, tierList, (r, words) => r is ListBoxItem { Tag: PickRow row } && (words.StartsWith('=') ? $"{row.Shown} [{row.Marks}]" == words[1..]
                    : Matches(row, words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList())),
                SwitchTo, () =>
                {
                    pane.OpenKey = lastKey;
                    Theme.Motion.Arm("picker line detail"); // check runs only: opened as a click opens it (its grow, then brought into view - F6)
                    DrawItem();
                    Log.Info($"Check run: the last added line's sliders opened - its grow {(Theme.Motion.IsArmed("picker line detail") ? "did not run (left armed)" : "started")} (F6)");
                });
        };
        win.ShowDialog();
    }

    /// <summary>A list of the picker: transparent, its lines in their bubbles (Controls.xaml's ListBoxItem), never scrolled sideways.</summary>
    static ListBox PickerList()
    {
        var list = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        return list;
    }

    /// <summary>A list item drawn as its content alone (no bubble): the pseudo modifier's card in the tier pane.</summary>
    static ControlTemplate BareItem()
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        return new ControlTemplate(typeof(ListBoxItem)) { VisualTree = presenter };
    }

    Brush PickerRes(string key) => (Brush)FindResource(key);

    /// <summary>The colour of an item's name by its rarity (the design's rarity colours).</summary>
    Brush RarityInk(string rarity) => PickerRes(rarity.ToLowerInvariant() switch
    {
        "rare" => "RarityRare", "magic" => "RarityMagic", "unique" => "RarityUnique", _ => "RarityNormal",
    });

    /// <summary>
    /// How many of the item's sockets hold an augment, for the picker's switch and its Augments section (review A-F6, 12-06): a trade listing names what
    /// is in each socket (Socketed); a copied item does not - its "(rune)" lines are one total of all its runes (copy-socket-names), so two equal runes
    /// give one line. His added augment lines each fill one more socket.
    /// CLAUDE-CHOICE(augments-copied-unknown): a copied item with rune lines of its own counts at least one filled socket and says it is not known how many
    /// more - "1+ of 2", "up to 1 socket open" | IMPLIES: the count never claims an empty socket that may be filled, nor a full one that may be empty.
    /// Round 115b: a rune line holding several runes (one he put in again, AddAnotherRune: its tiers, one a rune) fills as many sockets - his own lines
    /// count one each, or their runes when more; the item's own rune lines count one each, or their tiers when more (still "+": a copied line may hold
    /// more). The sockets are RuneAdjust.RuneSockets - with fewer of its own, as many as Artificer's Orbs give its class.
    /// CLAUDE-CHOICE(augment-room-orb-sockets): the picker counts the sockets Artificer's Orbs can give, as the Iron Rune price does (round 115) - Dillon
    /// 12-24 17:05 UTC: "we know how many augmentation slots each item has. Can we make it so that that's there and I don't have to put in artificers to
    /// figure it out?" | IMPLIES: a body armour with no sockets reads "Augments 0 of 2" and takes two runes; the Sockets figure and the search still go
    /// by the sockets it has.
    /// </summary>
    static (int Filled, bool Known, int Sockets, string Count) AugmentsOn(TradeItem item)
    {
        var sockets = Math.Max(RuneAdjust.RuneSockets(item), item.Socketed.Count);
        var added = item.Mods.Where(m => m.Kind == "rune" && m.ByYou).Sum(m => Math.Max(1, m.Tiers.Count));
        var own = item.Mods.Where(m => m.Kind == "rune" && !m.ByYou).Sum(m => Math.Max(1, m.Tiers.Count));
        var named = item.Socketed.Count(x => x.Name.Length > 0);
        var (filled, known) = named > 0 ? (Math.Max(named, own) + added, true) : own > 0 ? (own + added, false) : (added, true);
        var count = $"{filled}{(known ? "" : "+")}{(sockets > 0 ? $" of {sockets}" : "")}";
        return (filled, known, sockets, count);
    }

    // The tags' tints, from the mock-ups (10, 10e): hybrid violet at 20%, a total teal at 20%, Essence teal at 15%, Desecrated red at 15%, Thrud's Might
    // gold at 15%, "on the item" green at 15%.
    static readonly SolidColorBrush PickVioletFill = PickTint(0x33, 0xA8, 0x7B, 0xFF);
    static readonly SolidColorBrush PickTealFill = PickTint(0x33, 0x4F, 0xB8, 0xC9);
    static readonly SolidColorBrush PickTealSoft = PickTint(0x26, 0x4F, 0xB8, 0xC9);
    static readonly SolidColorBrush PickRedSoft = PickTint(0x26, 0xF2, 0x71, 0x6B);
    static readonly SolidColorBrush PickGoldSoft = PickTint(0x26, 0xE0, 0xB4, 0x5A);
    static readonly SolidColorBrush PickGreenSoft = PickTint(0x26, 0x4A, 0xDE, 0x9A);

    static SolidColorBrush PickTint(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>A small rounded tag: a modifier's mark, a tier, "on the item".</summary>
    static Border PickChip(string text, Brush fill, Brush ink, bool strong = false, Thickness? margin = null) => new()
    {
        Background = fill, CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 1, 8, 2), Margin = margin ?? new Thickness(4, 1, 0, 1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Medium, Foreground = ink },
    };

    /// <summary>
    /// A modifier's mark as its tag, in the mock-up's colours: its side gray, hybrid violet, a pseudo modifier teal, Essence and Perfect Essence teal,
    /// Desecrated red, Thrud's Might gold, a note on why it cannot be searched faint.
    /// CLAUDE-CHOICE(other-group-tags-gray): the game's other groups (Otherworldly, Bonded Modifiers, Orb of Sacrifice ...) the mock-up does not colour
    /// are gray as the side is | IMPLIES: only the five colours the mock-up shows are used.
    /// </summary>
    Border MarkChip(string mark, string blocked)
    {
        if (mark == blocked) return PickChip(mark, PickerRes("Glass"), PickerRes("OnSurfaceFaint"));
        if (mark == "hybrid") return PickChip(mark, PickVioletFill, PickerRes("AccentViolet"));
        if (mark == "pseudo modifier") return PickChip(mark, PickTealFill, PickerRes("AccentTeal"));
        if (mark.StartsWith("Essence", StringComparison.OrdinalIgnoreCase) || mark.StartsWith("Perfect Essence", StringComparison.OrdinalIgnoreCase))
            return PickChip(mark, PickTealSoft, PickerRes("AccentTeal"));
        if (mark.StartsWith("Desecrated", StringComparison.OrdinalIgnoreCase)) return PickChip(mark, PickRedSoft, PickerRes("VerdictWorse"));
        if (mark.StartsWith("Thrud", StringComparison.OrdinalIgnoreCase)) return PickChip(mark, PickGoldSoft, PickerRes("BaseGold"));
        return PickChip(mark, PickerRes("Glass"), Muted());
    }

    // ---- Check runs only: the picker and New item pictured ----
    // CLAUDE-CHOICE(picker-check-hooks): hooks for Claude's check pictures of the pop-ups (as POE2PT_DIALOG_SHOTS pictures them, MainWindow.Shot.cs). Each
    // runs only in a check run (TestMode) with its environment variable set, so the player's app never runs them; none saves or searches, and none
    // prices except New item's Make it (below), whose made unique a check run never searches ("check run: not searched"):
    //   POE2PT_PICKER=<prefix|suffix|augment|corrupted|pseudo>  opens the price check's picker (10e) on the selected check (else the list's first);
    //   POE2PT_NEW_ITEM=<search words>                          opens New item (09) with its search filled and the first base picked; its own
    //                                                           switches (_KIND, _ATTR, _UNIQUE, _MAKE) are read and described in NewItem_Click;
    //   POE2PT_CRAFT_PICKER=<prefix|suffix|...>                 on the Crafting page, opens the stay-open picker (round 13) on the base editor, which holds the
    //                                                           base POE2PT_CRAFT_SELECT picked (a line added goes on the builder only: nothing is saved);
    //   POE2PT_CRAFT_OUTCOME_PICKER=<case> (with CRAFT_PICKER)  instead opens the outcome editor on that base's "best" / "middle" / "worst" case and presses
    //                                                           its "+ Add a <side>", so the picker opens over it (round 13; nothing is saved);
    //   POE2PT_PICKER_SIZE=<w>x<h>                              opens the picker at that size (picker-narrow: a narrow screen's work area)
    //   POE2PT_PICKER_ROW=<words>[|<words>...] (either picker)  picks the first modifier whose text or marks hold the words
    //                                                           ("=<text> [<marks>]": that very row, as "=#% to Lightning Resistance [suffix]"), and
    //   POE2PT_PICKER_TIER=<n>                                  its n-th tier; several rows (split by "|") each in turn;
    //   POE2PT_PICKER_SWITCH=<side> (the stay-open picker)      the switch pressed to that side first, and
    //   POE2PT_PICKER_ADD=<1-3> (the stay-open picker)          each picked tier's + Add pressed that many times (the line goes on the item in memory only:
    //                                                           nothing is saved, priced or searched);
    //   POE2PT_PICKER_ADJUST=1 (the stay-open picker)           then the last added line's slider opened on the left (round 13, TM1 / TM6);
    //   POE2PT_LINE_EDIT=<n> (page 0)                           the n-th ✎ of the selected check's page pressed (its value editor shown, round 13; nothing set).
    //   POE2PT_LINE_CLICK=<n>[,<m>...] (page 0)                 the n-th line with a number on the selected check's page clicked (a mouse button's press and
    //                                                           release raised on its words, T40: its value editor shown as a click shows it; nothing set),
    //                                                           then each further one in turn; the editors left open are logged.
    //   POE2PT_LINE_DRAG=<tier>[,set] (with LINE_CLICK)         the handle of the editor left open let go in that tier ("T1"), and with ",set" its Set pressed
    //                                                           (the line changes in the check copy's memory only: nothing searched).
    //   POE2PT_LINE_SET=<number> (with LINE_CLICK)              the number typed in the box of the editor left open and its Set pressed, then what the next
    //                                                           search asks logged (round 56: a pseudo total's slider has one part without a name to drag to).
    // Each pop-up closes by itself after POE2PT_PICKER_CLOSE seconds (10 when not set); what was picked in it is dropped.
    // Round 13: the price check's picker has no number boxes any more (TM1), so no hook types into them; POE2PT_PICKER_ADD presses + Add as before.
    // | IMPLIES: the player's app never has TestMode; a check run's pop-up adds nothing to an item unless something in it is pressed.
    void StartPickerCheckHooks()
    {
        if (!TestMode) return;
        if (new[] { "POE2PT_PICKER", "POE2PT_NEW_ITEM", "POE2PT_CRAFT_PICKER", "POE2PT_LINE_EDIT", "POE2PT_LINE_CLICK", "POE2PT_SWITCH_BASE" }.All(v => Environment.GetEnvironmentVariable(v) is not { Length: > 0 })) return;
        RunPickerCheckHooks();
    }

    /// <summary>The hooks awaited, so an error in them is logged at once (review A-F10), not only when the task is collected.</summary>
    async void RunPickerCheckHooks()
    {
        try { await PickerCheckHooksAsync(); }
        catch (Exception ex)
        {
            Log.Warn($"Check run: the pop-up hooks stopped ({ex.GetType().Name}: {ex.Message})");
        }
    }

    async Task PickerCheckHooksAsync()
    {
        if (!TestMode) return;
        // The app's start first: the game's groups (else RePoE's catalogue) and the names, at most a minute; then the start page laid out.
        for (var waited = 0; waited < 60 && (GameMods.Current is null || _e.Stats is null || _e.Names is null || _e.ModTiers is null); waited++) await Task.Delay(1000);
        await Task.Delay(3000);
        UpdateLayout();
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PICKER_CLOSE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 10;
        // The pop-up closes itself after its seconds, started as it opens.
        void CloseAfter(Window over, int after)
        {
            var closer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(after) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                foreach (var w in over.OwnedWindows.OfType<Window>().ToList()) w.Close();
            };
            closer.Start();
        }
        if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM") is { Length: > 0 })
        {
            Log.Info("Check run: New item opens.");
            CloseAfter(this, seconds);
            NewItem_Click(this, new RoutedEventArgs());
            return;
        }
        // Round 101: POE2PT_SWITCH_BASE=<base name> opens Switch base on the selected check (else the list's first) once it is priced; the window's own
        // hook (PickBaseAsync) picks that base, and POE2PT_SWITCH_BASE_MAKE=1 presses "Switch to it".
        if (Environment.GetEnvironmentVariable("POE2PT_SWITCH_BASE") is { Length: > 0 })
        {
            for (var waited = 0; waited < 150 && _checks.Count == 0; waited++) await Task.Delay(1000);
            await Task.Delay(1500);
            if ((CheckList.SelectedItem as CheckEntry ?? _checks.FirstOrDefault()) is not { } toSwitch) return;
            CheckList.SelectedItem = toSwitch;
            for (var waited = 0; waited < 60 && toSwitch.Busy; waited++) await Task.Delay(1000);
            await Task.Delay(1000);
            Log.Info($"Check run: Switch base opens on {toSwitch.Title} ({toSwitch.Item.BaseType}).");
            CloseAfter(this, seconds);
            await PickBaseAsync(toSwitch);
            return;
        }
        if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_LINE_EDIT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pencil) && pencil > 0)
        {
            for (var waited = 0; waited < 150 && _checks.Count == 0; waited++) await Task.Delay(1000);
            await Task.Delay(1500);
            if ((CheckList.SelectedItem as CheckEntry ?? _checks.FirstOrDefault()) is not { } edited) return;
            CheckList.SelectedItem = edited;
            for (var waited = 0; waited < 60 && edited.Busy; waited++) await Task.Delay(1000);
            await Task.Delay(1000);
            var pencils = new List<Button>();
            void Find(DependencyObject under)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
                {
                    var child = VisualTreeHelper.GetChild(under, i);
                    if (child is Button { Content: "✎" } b) pencils.Add(b);
                    Find(child);
                }
            }
            Find(this);
            Log.Info($"Check run: the price check page's ✎ {pencil} of {pencils.Count} pressed.");
            if (pencil > pencils.Count) return;
            pencils[pencil - 1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            // The editor brought into view (a narrow page has it below the fold).
            await Task.Delay(500);
            FrameworkElement? opened = null;
            void FindEditor(DependencyObject under)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under) && opened is null; i++)
                {
                    var child = VisualTreeHelper.GetChild(under, i);
                    if (child is FrameworkElement { Tag: "line-editor" } found) opened = found;
                    else FindEditor(child);
                }
            }
            FindEditor(this);
            opened?.BringIntoView();
            return;
        }
        if (Environment.GetEnvironmentVariable("POE2PT_LINE_CLICK") is { Length: > 0 } lineClicks)
        {
            var order = lineClicks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? k : 0).Where(k => k > 0).ToList();
            for (var waited = 0; waited < 150 && _checks.Count == 0; waited++) await Task.Delay(1000);
            await Task.Delay(1500);
            if ((CheckList.SelectedItem as CheckEntry ?? _checks.FirstOrDefault()) is not { } clicked) return;
            CheckList.SelectedItem = clicked;
            for (var waited = 0; waited < 60 && clicked.Busy; waited++) await Task.Delay(1000);
            await Task.Delay(1000);
            // The page's lines a click opens (OpenOnLineClick), in the order they show.
            var lines = new List<FrameworkElement>();
            void FindLines(DependencyObject under)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
                {
                    var child = VisualTreeHelper.GetChild(under, i);
                    if (child is FrameworkElement fe && _clickableLines.TryGetValue(fe, out _)) lines.Add(fe);
                    else FindLines(child);
                }
            }
            FindLines(this);
            FrameworkElement? EditorUnder(FrameworkElement line) =>
                line.Parent is Panel holder && holder.Children.IndexOf(line) is var at and >= 0 && at + 1 < holder.Children.Count
                && holder.Children[at + 1] is FrameworkElement { Tag: "line-editor" } editor ? editor : null;
            foreach (var lineClick in order)
            {
                Log.Info($"Check run: the price check page's line {lineClick} of {lines.Count} clicked.");
                if (lineClick > lines.Count) return;
                var line = lines[lineClick - 1];
                // Its words (the row's last part, MainWindow.PriceCheck.cs AddLine) take the press and the release; WPF turns a left button's MouseDown and
                // MouseUp into MouseLeftButtonDown / Up on every element on their way up, as a real click's.
                UIElement words = line is Border { Child: Panel { Children.Count: > 0 } row } && row.Children[^1] is UIElement last ? last : line;
                foreach (var routed in new[] { System.Windows.Input.Mouse.MouseDownEvent, System.Windows.Input.Mouse.MouseUpEvent })
                    words.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left)
                    {
                        RoutedEvent = routed,
                    });
                await Task.Delay(500);
            }
            var open = lines.Select((l, i) => (Line: i + 1, Editor: EditorUnder(l))).Where(x => x.Editor != null).ToList();
            Log.Info($"Check run: {open.Count} line editor(s) open, under line(s) {string.Join(", ", open.Select(x => x.Line))}.");
            open.LastOrDefault().Editor?.BringIntoView();
            if (Environment.GetEnvironmentVariable("POE2PT_LINE_DRAG") is { Length: > 0 } drag && open.LastOrDefault().Editor is { } holderOf)
            {
                var ask = drag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                IEnumerable<T> Under<T>(DependencyObject under) where T : DependencyObject
                {
                    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
                    {
                        var child = VisualTreeHelper.GetChild(under, i);
                        if (child is T hit) yield return hit;
                        foreach (var deeper in Under<T>(child)) yield return deeper;
                    }
                }
                await Task.Delay(500); // the editor grown to its place (UAN6)
                var ladder = Under<ValueEditor>(holderOf).FirstOrDefault();
                var moved = ladder?.CheckDragTo(ask[0]) == true;
                Log.Info($"Check run: the handle let go in {ask[0]}: {(moved ? $"the value is {ladder!.Value:0.##}, its box {ladder.Box.Text}" : "no such tier on the ladder")}.");
                if (moved && ask.Contains("set") && Under<Button>(holderOf).FirstOrDefault(b => b.Content is "Set") is { } press)
                {
                    press.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Log.Info("Check run: Set pressed.");
                }
            }
            if (Environment.GetEnvironmentVariable("POE2PT_LINE_SET") is { Length: > 0 } typed && open.LastOrDefault().Editor is { } into)
            {
                List<T> In<T>(DependencyObject under) where T : DependencyObject
                {
                    var hits = new List<T>();
                    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
                    {
                        var child = VisualTreeHelper.GetChild(under, i);
                        if (child is T hit) hits.Add(hit);
                        hits.AddRange(In<T>(child));
                    }
                    return hits;
                }
                await Task.Delay(500); // the editor grown to its place (UAN6)
                if (In<ValueEditor>(into).FirstOrDefault() is not { } slider || In<Button>(into).FirstOrDefault(b => b.Content is "Set") is not { } set)
                {
                    Log.Info("Check run: no slider with a Set button in the editor left open.");
                    return;
                }
                slider.Box.Text = typed.Trim();
                Log.Info($"Check run: {typed.Trim()} typed, the slider is at {slider.Value:0.##}; Set pressed.");
                set.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(800);
                Log.Info($"Check run: the next search asks: {_e.Pricer.PlannedQuery(clicked.Item, OptionsOf(clicked) with { Normalized = true }).What}");
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("POE2PT_PICKER") is { Length: > 0 } gen)
        {
            // A check in the list first (--copy prices one as the app starts), at most a minute.
            for (var waited = 0; waited < 150 && _checks.Count == 0; waited++) await Task.Delay(1000);
            await Task.Delay(1500);
            if ((CheckList.SelectedItem as CheckEntry ?? _checks.FirstOrDefault()) is not { } entry)
            {
                Log.Warn("Check run: POE2PT_PICKER needs a check in the list.");
                return;
            }
            CheckList.SelectedItem = entry;
            for (var waited = 0; waited < 60 && entry.Busy; waited++) await Task.Delay(1000); // its first price done (offline it fails at once)
            Log.Info($"Check run: the price check's picker opens on {entry.Title}, {gen.Trim()}.");
            CloseAfter(this, seconds);
            OpenAffixPicker(entry, gen.Trim());
            return;
        }
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_PICKER") is { Length: > 0 } craftGen)
        {
            if (BasesGrid.SelectedItem is not BaseRow row)
            {
                Log.Warn("Check run: POE2PT_CRAFT_PICKER needs a base picked (POE2PT_CRAFT_SELECT on --page 2).");
                return;
            }
            var side = craftGen.Trim();
            if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_OUTCOME_PICKER") is { Length: > 0 } outcome)
            {
                var caseName = outcome.Trim().ToLowerInvariant();
                var label = side switch { "prefix" => "+ Add a prefix", "suffix" => "+ Add a suffix", AugmentGen => "+ Add an augment", CorruptedGen => "+ Add a corruption", _ => "" };
                Log.Info($"Check run: the outcome editor opens on {row.Base.Name}'s {caseName} case, its picker on {side}.");
                // The editor's own add button pressed once it shows (the picker opens over it); the picker closes after its seconds, the editor 2 s later.
                var press = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                press.Tick += (_, _) =>
                {
                    if (OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsLoaded && w.Title.Contains("what you would make from", StringComparison.Ordinal)) is not { } editor) return;
                    press.Stop();
                    CloseAfter(editor, seconds);
                    CloseAfter(this, seconds + 2);
                    if (FindButton(editor, label) is { } addButton) addButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    else Log.Warn($"Check run: the outcome editor has no \"{label}\" button.");
                };
                press.Start();
                _ = OpenOutcomeEditor(row.Base, row.Base.Outcomes.FirstOrDefault(o => o.Case == caseName), caseName); // what it returns is dropped: nothing is saved
                return;
            }
            Log.Info($"Check run: the base editor's picker opens on {row.Base.Name}, {side}.");
            CloseAfter(this, seconds);
            _bForm.Hint.Text = "";
            AddFormLine(_bForm, side); // a line added goes on the builder only: nothing is saved
            if (_bForm.Hint.Text.Length > 0) Log.Warn($"Check run: the crafting picker did not open: {_bForm.Hint.Text}");
        }
    }

    /// <summary>The first button in a window whose content is these words (a check run's hook presses it).</summary>
    static Button? FindButton(DependencyObject under, string words)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
        {
            var child = VisualTreeHelper.GetChild(under, i);
            if (child is Button { Content: string text } b && text == words) return b;
            if (FindButton(child, words) is { } found) return found;
        }
        return null;
    }

    /// <summary>POE2PT_PICKER_ROW / _TIER / _ADD / _ADJUST in a check run (picker-check-hooks): each row and its tier picked as a click would, its + Add
    /// pressed, and the last added line's slider opened.</summary>
    void PickerCheckSelect(ListBox modList, ListBox tierList, Func<object, string, bool> isRow, Action<string>? switchTo, Action? adjust)
    {
        if (!TestMode) return;
        if (switchTo != null && Environment.GetEnvironmentVariable("POE2PT_PICKER_SWITCH") is { Length: > 0 } toSide) switchTo(toSide.Trim());
        if (Environment.GetEnvironmentVariable("POE2PT_PICKER_ROW") is not { Length: > 0 } rows) return;
        foreach (var words in rows.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (modList.Items.Cast<object>().FirstOrDefault(r => isRow(r, words)) is not { } row) continue;
            modList.SelectedItem = row;
            modList.ScrollIntoView(row);
            if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PICKER_TIER"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= tierList.Items.Count)
                tierList.SelectedIndex = n - 1;
            if (switchTo != null && int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PICKER_ADD"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var presses)
                && tierList.SelectedItem is ListBoxItem { Content: DockPanel tierRow } && tierRow.Children.OfType<Button>().FirstOrDefault() is { } quick)
                for (var i = 0; i < Math.Clamp(presses, 0, 3); i++) quick.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        if (adjust != null && Environment.GetEnvironmentVariable("POE2PT_PICKER_ADJUST") == "1") adjust();
    }

    /// <summary>A family tier's line as the trade site names a line's tier ("P3"), its range at the line's lowest and highest roll. A hybrid's lines share
    /// the mod's name and tier, so the page counts them as one slot (FilledSlots).</summary>
    static ModTier LineTier(FamilyTier t, int line, string side, bool negated = false) =>
        new(t.Name, side + t.Number.ToString(CultureInfo.InvariantCulture), t.Number, side == "P", t.Level,
            Signed(NumberOf(ModTiers.AtRoll(t.Lines[line], true)), negated), Signed(NumberOf(ModTiers.AtRoll(t.Lines[line], false)), negated));

    /// <summary>A tier's number as the trade site counts it: below 0 for a line the site lists as its "increased" twin (ModLine.Negated).</summary>
    static double? Signed(double? n, bool negated) => negated ? -n : n;

    /// <summary>True when a family tier's line range holds the value (read from its own text, as Holds does for one-line tiers).</summary>
    static bool LineHolds(FamilyTier t, int line, double value, bool negated = false)
    {
        if (NumberOf(ModTiers.AtRoll(t.Lines[line], true)) is not { } lo || NumberOf(ModTiers.AtRoll(t.Lines[line], false)) is not { } hi) return false;
        if (negated) (lo, hi) = (-lo, -hi);
        return value >= Math.Min(lo, hi) - 0.01 && value <= Math.Max(lo, hi) + 0.01;
    }

    /// <summary>
    /// The price check item's lines a pick takes the place of (Dillon 12-12 11:01 UTC: "anywhere you're selecting a modifier, you're replacing it"): each
    /// new line goes in its old one's place, so a copied item's lines stay in step with its copy's. A line he added stays "added by you"; the item's own
    /// line reads "changed by you (was ...)", as one moved on its slider does. Each is ticked, so "Search again" searches what he just picked.
    /// </summary>
    void ReplaceLines(CheckEntry entry, IReadOnlyList<(ItemMod Old, ItemMod New)> lines, string how)
    {
        if (entry.Busy || lines.Count == 0) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        foreach (var (old, mod) in lines)
        {
            var i = entry.Item.Mods.IndexOf(old);
            if (i < 0) continue;
            entry.Item.Mods[i] = mod;
            var before = entry.ChangedFrom.Remove(old, out var was) ? was : old.Text;
            if (!mod.ByYou && before != mod.Text) entry.ChangedFrom[mod] = before;
            entry.TierFrom.Remove(old);
            entry.TierFrom[mod] = $"{(mod.ByYou ? "added" : "changed")} by you: {how}";
            var key = NotableMatcher.TickKey(mod);
            if (!NotableMatcher.IsHandAdded(mod)) entry.Added.Add(key);
            entry.Removed.Remove(key);
            Log.Info($"Price check, line replaced: {entry.Title}: \"{old.Text}\" -> \"{mod.Text}\" ({how})");
        }
        MarkChanged(entry);
    }

    /// <summary>
    /// Lines the picker gave, added to the price check's item as lines "added by you", ticked so "Search again" searches them - AddAffixLine's steps for
    /// several lines at once (a hybrid's lines go in together, the page redrawn once), each with how its tier was found.
    /// </summary>
    void AddPickedLines(CheckEntry entry, IReadOnlyList<ItemMod> mods, string how)
    {
        if (entry.Busy || mods.Count == 0) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        foreach (var mod in mods)
        {
            entry.Item.Mods.Add(mod);
            // An augment's or a corruption's line is searched without a tick (NotableMatcher.HandAdded) and is ticked by a key of its own (TickKey), so
            // adding it never ticks again an explicit line of its stat he unticked.
            if (!NotableMatcher.IsHandAdded(mod)) entry.Added.Add(mod.StatKey);
            entry.Removed.Remove(NotableMatcher.TickKey(mod));
            entry.TierFrom[mod] = how;
            Log.Info($"Price check, line added: {entry.Title}: \"{mod.Text}\" ({how})");
        }
        // A corruption makes the item corrupted (its search then asks for corrupted items, ItemPricer.AsksCorrupted).
        if (!entry.Item.Corrupted && mods.Any(m => m.Kind == "enchant"))
        {
            entry.Item = CopyItem(entry.Item, corrupted: true);
            entry.CorruptedByYou = true;
        }
        MarkChanged(entry);
    }

    /// <summary>A stat text in the form lines are compared by: StatIndex.Normalize, " (local)" left out.</summary>
    static string PickKey(string text) => StatIndex.Normalize(text).Replace(" (local)", "", StringComparison.Ordinal);
}
