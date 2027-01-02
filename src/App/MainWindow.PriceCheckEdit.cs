using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The price check's item made editable: every affix slot shown, an affix added to an empty one, any line's value changed, and an item made from
/// nothing. Dillon 12-06 03:26: "it should always kind of show all the affix slots, whether they have something in them or not, for the reason that
/// players should be able to set them" / "like right now it has 4% increased cold damage. I'd love to be able to indicate on this as well, like what if
/// it also had 30% fire res, and I can set that sort of thing." 03:27: "doing like new item on price check and then just giving you the button to open
/// it as like a live search might also work." Also the listings' verdict colours (his 03:26 "an icon and colored text").
/// </summary>
public partial class MainWindow
{
    /// <summary>The item shown and how to turn its boxes as they stand into its ticks (ShowCheck's), so a change to its lines keeps what he ticked.</summary>
    (CheckEntry Entry, Action Commit)? _shownTicks;
    /// <summary>He moved a box on the item shown since it was drawn.</summary>
    bool _ticksTouched;
    /// <summary>RePoE's equipment bases, read at the first "New item".</summary>
    IReadOnlyList<EquipmentBases.Base>? _newItemBases;
    /// <summary>The uniques New item offers (NewItemChoice.Uniques), read at the first "New item" that finds any.</summary>
    IReadOnlyList<NewItemChoice.Choice>? _newItemUniques;
    /// <summary>The site's item list _newItemUniques were built with (N6: built again when the app holds another).</summary>
    TradeItemList? _newItemUniquesList;

    static readonly Regex EditNumber = new(@"-?\d+(\.\d+)?", RegexOptions.Compiled);

    // ---- The listings' verdicts (Dillon 12-06 03:26: "So like red would be like a lower tier than yours. Green would be a higher tier than yours. And then
    // gray could just be like same tier sort of thing.") ----

    /// <summary>
    /// CLAUDE-CHOICE(verdict-colours): red #E06C5F for the hints (a box that holds no number ...), readable on the cards' dark; the listings' verdicts take
    /// the design's own colours (VerdictBrush, below) | IMPLIES: a hint's red is not the design's worse-red; better is green, as good grey, worse red.
    /// </summary>
    static readonly SolidColorBrush VerdictRed = FrozenBrush(0xE0, 0x6C, 0x5F);

    static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>A verdict's colour: green better, red worse, gray as good; the text colour for a measure not judged.
    /// The listings in the approved look (01l) take the design's own green and red (VerdictBetter #4ADE9A, VerdictWorse #F2716B in Tokens.xaml); gray,
    /// not the design's yellow, for as good (Dillon 12-06 03:26: "And then gray could just be like same tier sort of thing.").</summary>
    Brush VerdictBrush(string verdict) => verdict switch
    {
        ListingGrades.BetterVerdict => CheckBrush("VerdictBetter"),
        ListingGrades.WorseVerdict => CheckBrush("VerdictWorse"),
        ListingGrades.AsGoodVerdict => Muted(),
        _ => TextColour(),
    };

    /// <summary>A verdict's icon and a space: ▲ better, ▼ worse, ● as good; nothing for a measure not judged.</summary>
    static string VerdictIcon(string verdict) => verdict switch
    {
        ListingGrades.BetterVerdict => "▲ ",
        ListingGrades.WorseVerdict => "▼ ",
        ListingGrades.AsGoodVerdict => "● ",
        _ => "",
    };

    // ---- Affix slots ----

    /// <summary>"P" or "S" from a tier's name ("P2", "S0"), "" when it names neither.</summary>
    static string SideOfTier(ModTier t) => t.Tier.Length > 0 && t.Tier[0] is 'P' or 'S' ? t.Tier[..1] : "";

    /// <summary>A line's side: the first of its tiers that names one ("P" or "S"), else "".</summary>
    static string SideOf(ItemMod mod) => mod.Tiers.Select(SideOfTier).FirstOrDefault(x => x.Length > 0) ?? "";

    static bool IsAffixLine(ItemMod mod) => mod.Kind is "explicit" or "fractured" or "desecrated" or "crafted";

    /// <summary>Round 135: his "any one flat damage" line that took the place of one of the item's flat damage lines (SwapFlatAny): its tier names the
    /// side of the line it replaced ("P2"), so it is drawn in that section and fills that slot.</summary>
    static bool IsSlotFlatAny(ItemMod mod) => ItemPricer.IsFlatAny(mod) && SideOf(mod).Length > 0;

    /// <summary>
    /// How many prefix and suffix slots the item's affixes fill, and how many affix lines say neither. An affix fills a slot by its generation: the
    /// advanced copy names it (its tier reads "P3" or "S2"), and so do a trade listing's tiers. A mod fills one slot however many lines it gives: lines
    /// whose tiers share a mod name and tier are one mod (a hybrid), as the pricer's hybrid check reads them.
    /// CLAUDE-CHOICE(slot-count): a line whose side is not known (a plain Ctrl+C names no prefix or suffix) fills no slot, and the page says how many such
    /// lines there are; a line with no mod name counts as a mod of its own.
    /// </summary>
    static (int Prefixes, int Suffixes, int Unknown) FilledSlots(TradeItem item)
    {
        var seen = new HashSet<string>();
        int prefixes = 0, suffixes = 0, unknown = 0;
        for (var i = 0; i < item.Mods.Count; i++)
        {
            var mod = item.Mods[i];
            if (!IsAffixLine(mod) && !IsSlotFlatAny(mod)) continue; // round 135: a swapped flat-any line fills the slot it took
            var sided = mod.Tiers.Where(t => SideOfTier(t).Length > 0).ToList();
            if (sided.Count == 0)
            {
                unknown++;
                continue;
            }
            foreach (var t in sided)
            {
                if (!seen.Add(t.Name.Length > 0 ? $"{t.Name}|{t.Tier}" : $"#{i}|{t.Tier}")) continue;
                if (SideOfTier(t) == "P") prefixes++;
                else suffixes++;
            }
        }
        return (prefixes, suffixes, unknown);
    }

    /// <summary>The slots a rarity has: a rare 3 prefixes and 3 suffixes, a magic item 1 and 1, anything else none.</summary>
    static (int Prefixes, int Suffixes) SlotsOf(string rarity) =>
        rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase) ? (3, 3) : rarity.Equals("Magic", StringComparison.OrdinalIgnoreCase) ? (1, 1) : (0, 0);

    /// <summary>"P" or "S" for an affix line: its tiers' side (SideOf), else the advanced copy's word ("prefix", "suffix"); "" when neither says.</summary>
    static string LineSide(ItemMod mod, CopiedMod? copied) =>
        SideOf(mod) is { Length: > 0 } side ? side
        : copied?.Generation.StartsWith("pre", StringComparison.OrdinalIgnoreCase) == true ? "P"
        : copied?.Generation.StartsWith("suf", StringComparison.OrdinalIgnoreCase) == true ? "S"
        : "";

    /// <summary>A section's heading over its box (01l: "PREFIXES 1 OF 3" on the left, "TIER" on the right).</summary>
    DockPanel GroupHeader(string title, string right = "")
    {
        var header = new DockPanel { Margin = new Thickness(4, 8, 4, 3) };
        if (right.Length > 0)
        {
            var r = new TextBlock { Text = right.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Medium, Foreground = TextColour() };
            DockPanel.SetDock(r, Dock.Right);
            header.Children.Add(r);
        }
        header.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Medium, Foreground = TextColour() });
        return header;
    }

    /// <summary>
    /// A section of the item's lines (01l): its heading, then a box (surface-raised at 65%, radius 20) whose rows are divided by thin lines. The rows go
    /// in the returned panel; FinishRows draws the lines between them once they are in.
    /// </summary>
    StackPanel CheckSection(UIElementCollection d, string title, string right)
    {
        d.Add(GroupHeader(title, right));
        var rows = new StackPanel();
        d.Add(new Border
        {
            Background = CheckBrush("SurfaceRaisedSoft"), BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusLg"), Child = rows, SnapsToDevicePixels = true,
        });
        return rows;
    }

    /// <summary>The thin line above every row of a section but its first (01l's divided rows).</summary>
    void FinishRows(StackPanel rows)
    {
        for (var k = 0; k < rows.Children.Count; k++)
            if (rows.Children[k] is Border row)
            {
                row.BorderBrush = CheckBrush("Outline");
                row.BorderThickness = new Thickness(0, k == 0 ? 0 : 1, 0, 0);
            }
    }

    /// <summary>
    /// A section's "+ Add ..." button on a row of its own (01m: "+ Add prefixes", "+ Add suffixes", "+ Add pseudo lines"). Dillon 12-06 09:46: "We could
    /// instead do it with like add prefixes. Just make the thing say add prefixes. And then add suffixes, add augments. So you can still separate out the
    /// menus."
    /// </summary>
    Border AddRowButton(string text, string tip, bool enabled, Action click)
    {
        var add = new Button
        {
            Content = text, ToolTip = tip, IsEnabled = enabled, Height = 28, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0),
            FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left,
        };
        ToolTipService.SetShowOnDisabled(add, true);
        add.Click += (_, _) => click();
        return new Border { Padding = new Thickness(14, 6, 14, 6), Child = add };
    }

    /// <summary>An item with affix slots, or with a line that names its side (a prefix or a suffix): its lines are shown by side.</summary>
    static bool HasSides(TradeItem item, List<CopiedMod> copiedMods)
    {
        var (maxPrefixes, maxSuffixes) = SlotsOf(item.Rarity);
        return maxPrefixes + maxSuffixes > 0
               || item.Mods.Select((m, i) => (m, i)).Any(x => IsAffixLine(x.m) && LineSide(x.m, x.i < copiedMods.Count ? copiedMods[x.i] : null).Length > 0);
    }

    /// <summary>
    /// The item's lines grouped by side (Dillon 12-06 05:09: "One other note is that if I fill out like 2 prefixes and then a suffix, what ends up happening
    /// is that the prefix goes prefix, add suffix, add suffix. Can we set a divider between the prefixes and the suffixes?"), in 01l's sections:
    /// "PREFIXES n OF 3" - its prefix lines, then 01m's "+ Add prefixes" while a slot is empty - and "SUFFIXES n OF 3" the same; then an affix line that
    /// says neither side, under "Modifiers". The implicit, augment and enchant lines are in the item box's cells (AddItemFigures) when it is drawn
    /// (cellsShown). For copied and stash items as for made ones. addLine draws one line (ShowCheck's row, by the line's index on the item).
    /// An item with no slots and no sided line (a unique, a currency) shows its lines as one list, as before. His search terms (totals) are drawn by
    /// AddTotals, below.
    /// CLAUDE-CHOICE(add-button-while-room): one "+ Add prefixes" under the prefixes while the item has an empty prefix slot (01m's one button in place of
    /// one "+ add a prefix" per empty slot), none when the slots are full | IMPLIES: a full rare shows no add button; ✕ on a line he added frees a slot.
    /// CLAUDE-CHOICE(over-slots): an item with more prefixes or suffixes than its rarity has (a rare turned magic on its page) keeps every line, all of them
    /// searched; a note under them says how many slots the rarity has, and he takes out the ones he does not want with ✕ (nothing is removed for him).
    /// </summary>
    void AddLineGroups(UIElementCollection d, CheckEntry entry, List<CopiedMod> copiedMods, Action<int, UIElementCollection, bool> addLine, bool cellsShown)
    {
        var item = entry.Item;
        List<int> prefixLines = [], suffixLines = [], otherLines = [];
        for (var i = 0; i < item.Mods.Count; i++)
        {
            var mod = item.Mods[i];
            // His search terms: AddTotals - but his "any one flat damage" line swapped in for a flat damage line is drawn here, in that line's place (round 135).
            if (mod.Kind == "pseudo" && !IsSlotFlatAny(mod)) continue;
            // the item box's cells: AddItemFigures (round 153: a granted skill's line too, in its Granted skill cell)
            if (cellsShown && mod.Kind is "implicit" or "rune" or "enchant" or "skill") continue;
            var side = IsAffixLine(mod) || IsSlotFlatAny(mod) ? LineSide(mod, i < copiedMods.Count ? copiedMods[i] : null) : "";
            (side == "P" ? prefixLines : side == "S" ? suffixLines : otherLines).Add(i);
        }
        FlatSwapCheckHook(entry);
        var (maxPrefixes, maxSuffixes) = SlotsOf(item.Rarity);
        // CLAUDE-CHOICE(waystone-lines-one-list): a Waystone's lines are one list with no "+ Add prefixes", as its price goes by its three numbers (Dillon
        // 12-17 00:42 UTC: "the rest of them don't matter") | IMPLIES: a line he ticks is still searched by "Search again with the ticked lines".
        var waystone = WaystoneStats.TierOf(item) is not null;
        if (waystone) { otherLines = [.. otherLines.Concat(prefixLines).Concat(suffixLines).Order()]; prefixLines = []; suffixLines = []; }
        var sided = !waystone && (maxPrefixes + maxSuffixes > 0 || prefixLines.Count + suffixLines.Count > 0);
        var (prefixes, suffixes, unknown) = FilledSlots(item);
        var flatSide = sided ? FlatSlotSide(item) : ""; // round 140: the open slot of this side also offers "+ Any one flat damage" (WithFlatAnyButton)
        var slotFlatShown = "";
        if (sided)
        {
            var tags = _e.Names.Tags(item.BaseType);
            var why = _e.ModTiers is null ? "RePoE's mod list is not loaded, so the affixes this base can roll are not known."
                : tags is null ? entry.NewBase ? $"\"{item.BaseType}\" is a new base (not in the game's files or RePoE yet), so the affixes it can roll are not known."
                : $"\"{item.BaseType}\" is not among RePoE's bases, so the affixes it can roll are not known."
                : null;
            foreach (var (title, generation, plural, lines, slots, filled) in new[]
                     {
                         ("Prefixes", "prefix", "prefixes", prefixLines, maxPrefixes, prefixes),
                         ("Suffixes", "suffix", "suffixes", suffixLines, maxSuffixes, suffixes),
                     })
            {
                var rows = CheckSection(d, $"{title} {filled} of {slots}", "Tier");
                foreach (var i in lines) addLine(i, rows.Children, false);
                if (lines.Count == 0 && filled >= slots)
                    rows.Children.Add(new Border { Padding = new Thickness(14, 6, 14, 6), Child = Text("none", 13, CheckBrush("OnSurfaceFaint")) });
                if (filled < slots)
                {
                    var addSide = AddRowButton($"+ Add {plural}", why ?? $"Choose {plural} this base can roll and their tiers; each is added to the item, ticked, for \"Search again\".",
                        why is null && !entry.Busy, () => OpenAffixPicker(entry, generation));
                    var side = generation == "prefix" ? "P" : "S";
                    if (why is null && flatSide == side)
                    {
                        addSide = WithFlatAnyButton(entry, addSide, side);
                        if (addSide.Child is StackPanel) slotFlatShown = side;
                    }
                    rows.Children.Add(addSide);
                }
                if (filled > slots)
                    rows.Children.Add(new Border
                    {
                        Padding = new Thickness(14, 5, 14, 5),
                        Child = Text($"A {item.Rarity.ToLowerInvariant()} item has {slots} {generation} slot{(slots == 1 ? "" : "s")}: {filled - slots} {generation}"
                                     + $"{(filled - slots == 1 ? " is" : "es are")} more than it can have. They are still searched - ✕ takes one out.", 11, VerdictRed),
                    });
                FinishRows(rows);
            }
        }
        FlatSlotCheckHook(entry, flatSide, slotFlatShown);
        var unique = item.Rarity == "Unique";
        if (otherLines.Count > 0 || unique)
        {
            var rows = CheckSection(d, !sided ? $"{(unique ? "Unique modifiers" : "Modifiers")} {otherLines.Count}" : "Modifiers - prefix or suffix not known",
                otherLines.Any(i => item.Mods[i].Tiers.Any(t => t.Number > 0)) || (sided && !unique) ? "Tier" : "");
            foreach (var i in otherLines) addLine(i, rows.Children, false);
            // Dillon 12-21 08:35 UTC: "I want to be able to support uniques with cultivated modifiers ... And then similar for the cultivated modifiers, we
            // have to be able to support it in this menu. When we're actually setting them up." The Vaal Cultivation Orb's lines (the game's
            // "mutatedunique_vaal" mods), added like an augment: one row under the unique's own lines, for a copied unique and a made one alike.
            // CLAUDE-CHOICE(cultivated-add-row): the button sits under the unique's lines and is always there on a unique (the orb can be used on any
            // unique) | IMPLIES: a unique with two cultivated lines still shows it; the game's own limit on how many a unique takes is not checked.
            if (unique)
            {
                var cultivatedWhy = SlotlessWhy(CultivatedGen, [item.BaseType], null, item.BaseType);
                rows.Children.Add(AddRowButton("+ Add cultivated modifiers",
                    cultivatedWhy ?? "Choose the Vaal Cultivation Orb's modifiers (cultivated) and their values; each is added to the unique, ticked, for \"Search again\".",
                    cultivatedWhy is null && !entry.Busy, () => OpenAffixPicker(entry, CultivatedGen)));
            }
            FinishRows(rows);
        }
        if (sided && unknown > 0)
            d.Add(Note($"{unknown} affix line{(unknown == 1 ? "" : "s")} on this item {(unknown == 1 ? "does" : "do")} not say whether {(unknown == 1 ? "it is" : "they are")} a prefix or a suffix, so "
                       + $"{(unknown == 1 ? "it fills" : "they fill")} no slot above. Ctrl+Alt+C in the game names each one."));
    }

    /// <summary>
    /// The item box under the head (01l): its main figures - damage per second on an attack weapon (Dillon 12-06 01:15: "it's important to also display
    /// like the energy shield total and the like weapon damage total ... Wands is a bit different because they don't have like inherent DPS for them"),
    /// its defences - then Quality, Sockets, Item level and Requires; his "at least" boxes; then the cells Implicit, Augments (01m's "+ Add augments"),
    /// Anointment, Corruption (01m's "+ Add corruption") and Granted skill, each "none" when empty, their lines with their boxes (addLine, compact).
    /// Not on a currency item (false: its lines are listed by AddLineGroups).
    /// </summary>
    bool AddItemFigures(UIElementCollection d, CheckEntry entry, string kind, PlannedSearch planned, string? itemClass, List<CopiedMod> copiedMods,
        Action<int, UIElementCollection, bool> addLine)
    {
        if (kind == "currency") return false;
        var item = entry.Item;
        var muted = Muted();
        var faint = CheckBrush("OnSurfaceFaint");
        var stack = new StackPanel();
        d.Add(new Border
        {
            Background = CheckBrush("SurfaceRaisedSoft"), BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusLg"), Margin = new Thickness(0, 0, 0, 2), Child = stack, SnapsToDevicePixels = true,
        });
        Border Part(UIElement child, bool first = false) => new()
        {
            BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(16, 6, 16, 6), Child = child,
        };

        // The figures strip, as the game's tooltip lists them.
        var strip = new Grid();
        var col = 0;
        StackPanel Figure(string label, string value, Brush brush, double width, string sub = "", Brush? subBrush = null, bool right = false, double size = 21, string? tip = null)
        {
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 8, 0) };
            if (tip is { Length: > 0 }) { cell.ToolTip = tip; cell.Background = Brushes.Transparent; }
            cell.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = muted, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left });
            var v = new TextBlock { FontSize = size, FontWeight = size > 15 ? FontWeights.SemiBold : FontWeights.Medium, Foreground = brush, Margin = new Thickness(0, size > 15 ? 1 : 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            v.Inlines.Add(new System.Windows.Documents.Run(value));
            if (sub.Length > 0) v.Inlines.Add(new System.Windows.Documents.Run(" " + sub) { FontSize = 10, FontWeight = FontWeights.Normal, Foreground = subBrush ?? faint });
            cell.Children.Add(v);
            Grid.SetColumn(cell, col++);
            strip.Children.Add(cell);
            return cell;
        }
        // CLAUDE-CHOICE(made-unique-figures): a unique made in New item (T31 / F7) shows none of the strip's figures - no damage, defences, quality,
        // sockets, item level or requirements - as it has none of its own (its search is the unique by name and base, any rolls) | IMPLIES: its item
        // box starts at its "at least" boxes; a figure he wants searched is typed there.
        var madeUnique = entry.MadeUnique;
        var attack = !madeUnique && item.IsWeapon && !SpellWeaponClasses.Contains(itemClass ?? "");
        // Hovering a figure lists its numbers (Dillon 12-15 02:2x UTC: "when you hover over armor, it says you all the numbers"), the same as the buttons
        // above the "At least" boxes (FigureNumbers).
        string FigureTip(string key) => string.Join("\n", FigureNumbers(item, key, planned.OwnFigures?.TryGetValue(key, out var o) == true ? o : null,
            _e.Settings.Pricing.SimilarPercent, WorkedOut(entry)).Select(n => $"{n.Value:0}  {n.Caption}"));
        if (attack)
            Figure("Damage per second", $"{item.Dps ?? 0:0}", TextColour(), 1.4, $"phys {item.Pdps ?? 0:0} · ele {item.Edps ?? 0:0}", tip: FigureTip("pdps"));
        // CLAUDE-CHOICE(figure-sub-as-copied): a defence's small word is "as copied" (or "in game" on a stash item), where it was the game's
        // "augmented" - Dillon 12-15 02:2x UTC: "this says 1461 augmented, as though that's what the total is" | IMPLIES: whether quality or a modifier
        // raised the figure is no longer shown beside it.
        foreach (var (label, value, key) in new[]
                 {
                     ("Energy Shield", item.EnergyShieldShown ?? item.EnergyShield, "es"),
                     ("Armour", item.ArmourShown ?? item.Armour, "ar"),
                     ("Evasion", item.EvasionShown ?? item.Evasion, "ev"),
                 })
            if (value is > 0)
                Figure(label, $"{value:0}", TextColour(), 1.2, item.SiteFigures ? "in game" : "as copied", tip: FigureTip(key));
        if (WaystoneStats.Of(item) is { } waystone)
        {
            // Round 60: a Waystone's numbers, the ones its price goes by, in place of the quality, sockets and requirements it has none of, and no
            // Implicit / Augments / Anointment cells (false: every line it has is in the list below).
            Figure("Monster Rarity", $"+{waystone.MonsterRarity}%", waystone.MonsterRarity > 0 ? TextColour() : faint, 1.1);
            Figure("Monster Effectiveness", $"+{waystone.Effectiveness}%", waystone.Effectiveness > 0 ? TextColour() : faint, 1.3);
            Figure("Item Rarity", $"+{waystone.ItemRarity}%", waystone.ItemRarity > 0 ? TextColour() : faint, 1);
            Figure("Pack Size", $"+{waystone.PackSize}%", waystone.PackSize > 0 ? TextColour() : faint, 1); // round 61: its price goes by this one too
            if (item.Corrupted) Figure("Corruption", "corrupted", VerdictRed, 0.9, right: true, size: 13);
            stack.Children.Add(Part(strip, first: true));
            return false;
        }
        if (!madeUnique)
        {
            Figure("Quality", $"{item.Quality}%", item.Quality > 0 ? TextColour() : faint, 1);
            // Round 58: a socket-bound augment's socket is said under the count, as no rune can go in it (TradeItem.OpenSockets).
            var socketCell = Figure("Sockets", item.Sockets.ToString(CultureInfo.InvariantCulture), item.Sockets > 0 ? TextColour() : faint, 1,
                item.BoundSockets > 0 ? $"{item.BoundSockets} bound" : "", tip: item.BoundSockets > 0 ? SocketBoundWords(item.BoundSockets) : null);
            AddSocketStepper(socketCell, entry, itemClass);
            Figure("Item level", entry.ItemLevelTicked == false ? "any" : item.ItemLevel.ToString(CultureInfo.InvariantCulture), TextColour(), 1);
            var needs = Requirements(item);
            Figure("Requires", needs.Length > 0 ? needs : "none", needs.Length > 0 ? TextColour() : faint, 1.6, right: true, size: 13);
        }
        if (strip.Children.Count > 0) stack.Children.Add(Part(strip, first: true));

        // Damage and defences without runes and with Greater Iron Runes (his 12-05 22:46: "I want to evaluate like if I threw in 2 iron runes"; 12-15 00:31
        // UTC: "It just calculates it as though it had the greater iron runes in it in it."), as the search counts them: at 20% quality (RuneAdjust.AsSite).
        // CLAUDE-CHOICE(iron-rune-greater-line): this line counts the Greater Iron Rune, as his "Price with Greater Iron Runes" does, where it counted the
        // normal one (settings.json ironRune, no longer read) | IMPLIES: a weapon's "with" number is 18% a rune, where it was 16%.
        // Since round 46 the numbers are buttons above the "At least" boxes (AddFigureBoxes, FigureNumbers); this line stays only on a page without them.
        if (!madeUnique && (attack || item.HasDefences) && kind is not ("similar" or "skipped" or "unique"))
        {
            var without = RuneAdjust.AsSite(item, true);
            var count = RuneAdjust.IronRuneSockets(item); // round 115: with none of its own, the sockets Artificer's Orbs give its class
            var with = count > 0 ? RuneAdjust.AsSite(item, true, true) : null;
            var figures = new List<(string Name, double? Without, double? With)>();
            if (attack) figures.Add(("physical", without.Pdps, with?.Pdps));
            figures.Add(("armour", without.Armour, with?.Armour));
            figures.Add(("evasion", without.Evasion, with?.Evasion));
            figures.Add(("energy shield", without.EnergyShield, with?.EnergyShield));
            figures.RemoveAll(f => f.Without is not > 0 && !(f.Name == "physical"));
            var at = RuneAdjust.RaisedToSite(item) ? "At 20% quality, as the trade site counts it - without" : "Without";
            var line = $"{at} its runes: {string.Join(", ", figures.Select(f => $"{f.Name} {f.Without ?? 0:0}"))}"
                       + (attack ? $", elemental {without.Edps ?? 0:0}" : "")
                       + (with is null ? "  ·  no rune sockets for Iron Runes"
                           : $"  ·  with {count} Greater Iron Rune{(count == 1 ? "" : "s")} ({RuneAdjust.GreaterIronRune:0}% each{(count > item.OpenSockets ? $", in {RuneAdjust.IronSocketWords(item)}" : "")}): {string.Join(", ", figures.Select(f => $"{f.Name} {f.With ?? 0:0}"))}");
            stack.Children.Add(Part(Text(line, 11, muted)));
        }
        // The item's totals as "at least" boxes (Dillon 12-06: "there's no like DPS, physical DPS. Elemental DPS, boxes"); part of "Search again".
        var boxes = new StackPanel();
        AddLevelBox(boxes.Children, entry, kind);
        AddFigureBoxes(boxes.Children, entry, kind, planned);
        if (boxes.Children.Count > 0) stack.Children.Add(Part(boxes));

        // The cells (his 12-06: "augments and corruptions and anointments ... The implicit ... Ideally, those fit in the top section"), each "none" when
        // empty; Augments and Corruption with 01m's links on an item with affix slots.
        // CLAUDE-CHOICE(slotless-buttons-every-sided-item): the two links are on every item with affix slots (copied, stash and made alike, as "+ Add
        // prefixes" is), any number of times | IMPLIES: an item can be given more augments than it has sockets; the search asks for each.
        // T58 (Dillon 12-07 16:0x UTC: "very much so uniques can be corrupted and augmented"): a unique has both links too.
        var sided = HasSides(item, copiedMods) || item.Rarity == "Unique";
        var cells = new Grid();
        cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < 3; r++) cells.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        StackPanel Cell(string label, int row, int column)
        {
            var c = new StackPanel { Margin = new Thickness(0, 0, column == 0 ? 16 : 0, 4) };
            c.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = muted });
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            cells.Children.Add(c);
            return c;
        }
        // The cell's lines by index (each with its box when it has one), "none" (or the cell's own word) when it has none, then its link.
        void Fill(StackPanel cell, List<int> lines, string empty, Brush? emptyBrush, string generation, string link)
        {
            foreach (var i in lines) addLine(i, cell.Children, true);
            var tail = new WrapPanel();
            if (empty.Length > 0) tail.Children.Add(new TextBlock { Text = empty, FontSize = 12, Foreground = emptyBrush ?? faint, VerticalAlignment = VerticalAlignment.Center });
            if (link.Length > 0 && sided)
            {
                var gameWhy = SlotlessWhy(generation, [item.BaseType], null, item.BaseType);
                var add = new Button
                {
                    Content = link, IsEnabled = gameWhy is null && !entry.Busy, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                    Foreground = CheckBrush("AccentIndigo"), FontSize = 12, FontWeight = FontWeights.Normal, Padding = new Thickness(4, 0, 4, 0), MinHeight = 0,
                    Margin = new Thickness(empty.Length > 0 ? 4 : 0, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = gameWhy ?? (generation == AugmentGen
                        ? "Choose augments this base can take (a rune, soul core or talisman, from the game's files) and their values; each is searched as the augment line."
                        : "Choose a corruption this base can have (from the game's files) and its value; the item becomes corrupted, and its search asks for corrupted items."),
                };
                ToolTipService.SetShowOnDisabled(add, true);
                add.Click += (_, _) => OpenAffixPicker(entry, generation);
                tail.Children.Add(add);
                // Round 105: one more socket from the Augments cell, beside its socket count. Dillon 12-22 (his picture of Blood Price, a helmet with its one
                // socket filled): "this needs to allow me to add another socket even though the normal item did not hav eone".
                // CLAUDE-CHOICE(augments-add-socket): "+ Add socket" beside "+ Add augments", the same step as the + under Sockets (SetSockets, the
                // class's SocketLimit: a helmet 2, a corruption's extra socket counted); off with the reason at the limit | IMPLIES: two places add a
                // socket; neither goes past the class's limit.
                if (generation == AugmentGen && !madeUnique && SocketLimit(item, itemClass) is var most and > 0)
                {
                    var can = item.Sockets < most;
                    var socket = new Button
                    {
                        Content = "+ Add socket", Tag = "add-socket", IsEnabled = can && !entry.Busy, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                        Foreground = CheckBrush("AccentIndigo"), FontSize = 12, FontWeight = FontWeights.Normal, Padding = new Thickness(4, 0, 4, 0), MinHeight = 0,
                        Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = can ? $"One more rune socket: {item.Sockets + 1} of at most {most} for this class (a corruption's extra socket counted) - then \"+ Add augments\" can fill it, and \"Search again\" asks for it."
                            : $"An item of this class is given at most {most} sockets here (a corruption's extra socket counted).",
                    };
                    ToolTipService.SetShowOnDisabled(socket, true);
                    var next = item.Sockets + 1;
                    socket.Click += (_, _) => SetSockets(entry, next);
                    tail.Children.Add(socket);
                    if (TestMode) Log.Info($"Check run: + Add socket on {entry.Title}: {(socket.IsEnabled ? "on" : "off")} ({item.Sockets} of at most {most})");
                    // Check runs only (TestMode): POE2PT_SOCKET_ADD=1 presses it once the page has settled.
                    if (TestMode && Environment.GetEnvironmentVariable("POE2PT_SOCKET_ADD") == "1" && socket.IsEnabled)
                        socket.Loaded += (_, _) => _ = Dispatcher.InvokeAsync(async () =>
                        {
                            await Task.Delay(2500);
                            if (socket.IsVisible && socket.IsEnabled) socket.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        });
                }
            }
            if (tail.Children.Count > 0) cell.Children.Add(tail);
        }
        List<int> Lines(Func<ItemMod, bool> which) => Enumerable.Range(0, item.Mods.Count).Where(i => which(item.Mods[i])).ToList();
        var implicits = Lines(m => m.Kind == "implicit");
        var runes = Lines(m => m.Kind == "rune");
        var anointments = Lines(m => m.Kind == "enchant" && m.Text.StartsWith("Allocates ", StringComparison.Ordinal));
        var corruptions = Lines(m => m.Kind == "enchant" && !m.Text.StartsWith("Allocates ", StringComparison.Ordinal));
        Fill(Cell("Implicit", 0, 0), implicits, implicits.Count == 0 ? "none" : "", null, "", "");
        var sockets = $"{item.Sockets} socket{(item.Sockets == 1 ? "" : "s")}{(item.BoundSockets > 0 ? $", {item.BoundSockets} socket-bound" : "")}";
        var augments = Cell("Augments", 0, 1);
        // made-unique-figures: a made unique's sockets are not known either, so its Augments cell names none.
        Fill(augments, runes, madeUnique ? (runes.Count == 0 ? "none" : "") : runes.Count == 0 ? $"none · {sockets}" : sockets, null, AugmentGen, "+ Add augments");
        if (runes.Count > 0)
            augments.ToolTip = $"Searched by the {SlotlessWord(AugmentGen)} line itself (rune ids on the trade site), even with runes ignored in Settings - only those you add.";
        Fill(Cell("Anointment", 1, 0), anointments, anointments.Count == 0 ? "none" : "", null, "", "");
        Fill(Cell("Corruption", 1, 1), corruptions, corruptions.Count > 0 ? "" : item.Corrupted ? "corrupted" : "not corrupted",
            item.Corrupted ? CheckBrush("VerdictWorse") : null, CorruptedGen, "+ Add corruption");
        // Round 153 (Dillon 01-02: "Some items have skills and it's variable. You've noted the skill here, but you haven't made it so that I can search for
        // it."): a granted skill the trade site lists is a line of its own (kind "skill", NotableMatcher.SkillLines) with its box, its "Exact" and its ✎,
        // as an augment's line; one the site does not list, and an item with no skill lines (a stash item), keep the plain words.
        var skillLines = Lines(m => m.Kind == "skill" && m.StatId != null);
        var plainSkills = item.Mods.Any(m => m.Kind == "skill")
            ? item.Mods.Where(m => m.Kind == "skill" && m.StatId == null)
                .Select(m => m.Text.StartsWith(NotableMatcher.GrantsSkillWords, StringComparison.Ordinal) ? m.Text[NotableMatcher.GrantsSkillWords.Length..] : m.Text).ToList()
            : item.GrantedSkills.ToList();
        if (skillLines.Count > 0)
        {
            // CLAUDE-CHOICE(skill-cell-full-width): the Granted skill cell with lines is a cell as the others are (its name above its lines), across both
            // columns as the plain one was | IMPLIES: the row is a line taller than the plain "GRANTED SKILL  ..." line it replaces.
            var skillCell = Cell("Granted skill", 2, 0);
            Grid.SetColumnSpan(skillCell, 2);
            skillCell.Margin = new Thickness(0, 0, 0, 4);
            Fill(skillCell, skillLines, "", null, "", "");
            if (plainSkills.Count > 0)
                skillCell.Children.Add(new TextBlock { Text = string.Join(", ", plainSkills), FontSize = 12, Foreground = CheckBrush("Mod"), TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            var skill = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
            skill.Inlines.Add(new System.Windows.Documents.Run("GRANTED SKILL  ") { FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = muted });
            skill.Inlines.Add(new System.Windows.Documents.Run(plainSkills.Count > 0 ? string.Join(", ", plainSkills) : "none")
            {
                FontSize = 12, Foreground = plainSkills.Count > 0 ? CheckBrush("Mod") : faint,
            });
            Grid.SetRow(skill, 2);
            Grid.SetColumnSpan(skill, 2);
            cells.Children.Add(skill);
        }
        stack.Children.Add(Part(cells));
        return true;
    }

    /// <summary>
    /// The trade site's totals on the item's page, and his search terms, under 01m's "PSEUDO - THE TRADE SITE'S SUMS". Dillon 12-06 05:12: "having like
    /// just boxes you can select on this screen specifically. Like by Apocalypse Salvation to just automatically search for total elemental resistance
    /// rather than to search for the resistances individually." 05:09: "there's a bunch of pseudo modifiers, like specifically the ones that are
    /// typically important are like total elemental resistance is important. Things like that, total chaos resistance as a search term."
    /// A row for each total the item's lines add up to (ItemPricer.TotalsOn): [box] "+78% total Elemental Resistance  instead of each resistance" with
    /// its "Total" chip; ticked, "Search again" searches the total in place of its lines. Then his search terms (pseudo lines he added, each with ✎ and
    /// ✕, in no slot), and 01m's "+ Add pseudo lines", which opens the affix picker on the site's totals.
    /// CLAUDE-CHOICE(totals-where): the boxes are offered on an item compared with similar ones (and one with nothing notable yet, which a total can make
    /// searchable), not on a unique (compared by its key lines) or a currency item; the search-term button is on every item but a currency one.
    /// </summary>
    // T81 (Dillon 12-07 18:1x UTC: "for resistances, when we're doing searches on them, can we always do like the pseudo line for it?"): a resistance
    // total's box is ticked exactly when the shown search asked that total (asked: the pseudo ids of its measures - fix pass F1, never from its lines'
    // keys, which two totals can share), and the box is one choice with its lines (setRow, MainWindow.PriceCheck.cs SetResistance): unticking it takes
    // the total and its lines out of the search, ticking it brings them back, and the page is drawn again to show it.
    // CLAUDE-CHOICE(res-box-moves-lines): the total's box and its lines' boxes are one choice | IMPLIES: a resistance line cannot be searched on its own;
    // unticking any one of its lines unticks the total (and every total that line adds to).
    void AddTotals(UIElementCollection d, CheckEntry entry, string kind, PriceOptions options, Action<int, UIElementCollection, bool> addLine, bool showStars,
        IReadOnlySet<string> asked, Action<ItemPricer.TotalOffer, bool> setRow)
    {
        if (kind == "currency") return;
        var item = entry.Item;
        // A swapped "any one flat damage" line is drawn in its slot's section (AddLineGroups, round 135), not here a second time.
        var terms = Enumerable.Range(0, item.Mods.Count).Where(i => item.Mods[i].Kind == "pseudo" && !IsSlotFlatAny(item.Mods[i])).ToList();
        List<ItemPricer.TotalOffer> offers = kind == "unique" ? [] : _e.Pricer.TotalsOn(item, options);
        // His name for them, Dillon 12-06: "instead of calling it totals, can you call it pseudo modifiers? Just because that's the language I'm used to."
        // 01m titles the section "PSEUDO - THE TRADE SITE'S SUMS".
        var rows = CheckSection(d, "Pseudo - the trade site's sums", "");
        var asNormal = ItemPricer.AsNormal(item, options); // normal items are searched: they have no modifiers to sum (normal-holds-ticks)
        foreach (var offer in offers)
        {
            var id = offer.Id;
            var total = offer.Text.Replace("#", offer.Value.ToString("0.#", CultureInfo.InvariantCulture));
            var row = new DockPanel();
            var holder = new Border { Padding = new Thickness(14, 4, 10, 4), Child = row };
            // T166: the pseudo row's key across draws and what it says (his number for it lights it, as a changed line).
            Theme.Motion.SetRowKey(holder, "total|" + id);
            Theme.Motion.SetRowLook(holder, total + "|" + offer.Set?.ToString(CultureInfo.InvariantCulture));
            if (showStars) row.Children.Add(new Border { Width = StarWidth }); // the star's room, so the boxes stay in a column
            var box = new CheckBox
            {
                IsChecked = offer.Resistance ? asked.Contains(id) : !asNormal && entry.Totals.Contains(id), IsEnabled = !entry.Busy && !asNormal,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                ToolTip = $"Ticked: \"Search again\" asks for the pseudo modifier, the sum of the {offer.Lines} line{(offer.Lines == 1 ? "" : "s")} that make it, in place of each line - "
                          + $"at {_e.Settings.Pricing.SimilarPercent}% of it in the normalized price, all of it as is, its lines' tier floors added up at their tiers' lowest rolls."
                          // Dillon 12-12 11:01 UTC: "We also need to take a look at if there is implicits because the trade site factors those in."
                          + (offer.FromImplicit != 0 ? $" {offer.FromImplicit.ToString("0.#", CultureInfo.InvariantCulture)} of it is the implicit's: the trade site's total counts it,"
                                                       + " so it counts here, in the search and on the listings." : "")
                          // F3, in plain words.
                          + (offer.Resistance ? " Resistances are always searched as this total, never line by line: a gold-starred or ticked resistance line ticks"
                                                + " this total in its place. Unticking this box takes the total out of the search; ticking it, or any of its lines,"
                                                + " brings it back. Your tick is kept when you search again or copy the item again." : ""),
            };
            void Shade() => holder.Background = box.IsChecked == true ? CheckBrush("CheckTotalFill") : Brushes.Transparent;
            box.Checked += (_, _) =>
            {
                Shade();
                if (offer.Resistance) setRow(offer, true); // the page is drawn again with the search it now makes
                else { entry.Totals.Add(id); RememberTotals(entry); }
            };
            box.Unchecked += (_, _) =>
            {
                Shade();
                if (offer.Resistance) setRow(offer, false);
                else { entry.Totals.Remove(id); RememberTotals(entry); }
            };
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            var chip = new Border
            {
                BorderBrush = CheckBrush("CheckTotalRim"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 1, 8, 1),
                Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "Total", FontSize = 11, Foreground = CheckBrush("AccentIndigo") },
            };
            // Round 56 (Dillon 12-16: "I'd love for pseudo mods to also get the slider like we give in other things"): ✎ and a click on the row open its
            // number and slider as a line's do, with "Exact" beside it (MainWindow.ExactLines.cs).
            var edit = SmallLineButton(entry, "✎", "Change this pseudo modifier's number; \"Search again\" then searches with yours.");
            edit.Click += (_, _) => OpenTotalEditor(entry, offer, holder);
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            OpenOnLineClick(entry, TotalLine(offer), holder, () => OpenTotalEditor(entry, offer, holder));
            // Round 154: "Exact" is in the total's small menu (LineMenuButton, MainWindow.ExactLines.cs), its OR choices off (or-no-totals); the word
            // "Exact" beside the chip while it is on (exact-mark).
            void ExactChanged(bool tickedNow)
            {
                RememberTotals(entry);
                if (tickedNow && offer.Resistance) return; // its box's own change (SetResistance) draws the page again
                if (_shownTicks is { } shown && shown.Entry == entry) shown.Commit(); // the ticks as they stand, as "Search again" takes them
                MarkChanged(entry);
            }
            var menu = LineMenuButton(entry, offer.Key, offer.Value, box, ExactChanged, null, OrWhyTotal);
            DockPanel.SetDock(menu, Dock.Right);
            row.Children.Add(menu);
            var exactMark = ExactMark(entry, offer.Key, box);
            DockPanel.SetDock(exactMark, Dock.Right);
            row.Children.Add(exactMark);
            if (TestMode && _orMenuLaid == offer.Key) LayMenuOpen(holder, LineMenuContent(entry, offer.Key, offer.Value, box, ExactChanged, null, OrWhyTotal));
            DockPanel.SetDock(chip, Dock.Right);
            row.Children.Add(chip);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5, ToolTip = box.ToolTip };
            text.Inlines.Add(new System.Windows.Documents.Run(total) { Foreground = TextColour() });
            text.Inlines.Add(new System.Windows.Documents.Run($"  instead of {offer.Instead}"
                + (offer.Set is not null ? $" · changed by you (was {offer.Sum.ToString("0.#", CultureInfo.InvariantCulture)})"
                   : offer.FromImplicit != 0 ? $" · {offer.FromImplicit.ToString("0.#", CultureInfo.InvariantCulture)} from the implicit" : "")) { FontSize = 11, Foreground = Muted() });
            row.Children.Add(text);
            Shade();
            rows.Children.Add(holder);
        }
        if (offers.Count == 0 && terms.Count == 0)
            rows.Children.Add(new Border
            {
                Padding = new Thickness(14, 6, 14, 6), Child = Text("None of this item's lines adds up to a pseudo modifier the boxes offer.", 12, CheckBrush("OnSurfaceFaint")),
            });
        foreach (var i in terms) addLine(i, rows.Children, false);
        var addRow = AddRowButton("+ Add pseudo lines",
            "Choose the trade site's pseudo modifiers (total Chaos Resistance ...) and their values; each is searched as that pseudo modifier, in no affix slot.",
            !entry.Busy, () => OpenAffixPicker(entry, "pseudo"));
        // Round 132 (Dillon 12-29 05:35 UTC: "create our own pseudo mod that does like a count 1 on all flat damage? So like it would do like T2 flat fire, T2
        // flat cold, T2 flat lightning, T2 flat physical"): his own pseudo line, searched as one count group (ItemPricer.FlatAnyPart).
        // CLAUDE-CHOICE(flat-any-button): a second button on the "+ Add pseudo lines" row, "+ Any one flat damage, T2+", not a row in the affix picker - the
        // picker lists the trade site's own pseudo stats and is shared with the crafting page and New monitor, which would send the app's id as a site stat
        // | IMPLIES: no new row on the page; the picker does not offer it.
        // CLAUDE-CHOICE(flat-any-where): offered on an item whose base rolls flat damage (ItemPricer.FlatAnyOn) - never on a currency item or a unique - while
        // the item has no such line yet | IMPLIES: a unique (compared by its key lines) is never offered it; one line per item - ✕ takes it off, and the button
        // comes back.
        // Round 135 (Dillon 12-29: "I was kind of imagining it would like take the place of one of the modifiers, so I'd like remove, for example, this guy,
        // like cold damage to attacks, and then in its place I would put the any1 flat"): on an item with a flat damage line of the family, the line is
        // swapped in for that line from the line's own ⇄ (LineButtons, SwapFlatAny), so this button is left for an item with none.
        // CLAUDE-CHOICE(flat-any-button-no-line), SUPERSEDED in round 140 by flat-any-button-always below: the button stayed only on an item with no flat
        // damage line the ⇄ is offered on (a ring with none), and pressed it opens the same small pop-up as ⇄, with both versions at the button's tier.
        // Round 140 (Dillon 12-29 22:50 UTC: "It's not in pseudo. It's not on the item. It's not. Well, I removed a mod, then tried. It's not. It's
        // nowhere."): on his gloves round 135 had hidden this button (flat-any-button-no-line), and taking the cold line off left it hidden, as the physical
        // line still had its ⇄.
        // CLAUDE-CHOICE(flat-any-button-always): the button is back on every item whose base rolls flat damage while it has no such line yet, beside ⇄ on its
        // flat lines and the open slot's button (WithFlatAnyButton) | IMPLIES: the PSEUDO section always offers it there; pressed here, the line is added
        // in no slot, as in round 132.
        if (kind != "unique") addRow = WithFlatAnyButton(entry, addRow, "");
        rows.Children.Add(addRow);
        FinishRows(rows);
    }

    /// <summary>
    /// Round 140: the tier the "+ Any one flat damage" buttons offer - the tier of the flat damage line he took off this item (CheckEntry.FlatTakenOffTier,
    /// his "remove ... this guy, like cold damage to attacks, and then in its place I would put the any1 flat"), else the item's own (ItemPricer.FlatAnyOn);
    /// null when the base rolls no flat damage.
    /// CLAUDE-CHOICE(flat-any-taken-tier): the line taken off last gives the tier, when one element at least has that tier on the base | IMPLIES: on his
    /// gloves, ✕ on the T2 cold line makes the buttons "T2+", though the T1 physical line is still there.
    /// </summary>
    int? FlatButtonTier(CheckEntry entry) =>
        entry.FlatTakenOffTier is { } taken && _e.Pricer.FlatAnyOn(entry.Item, taken) is not null ? taken : _e.Pricer.FlatAnyOn(entry.Item)?.Tier;

    /// <summary>Round 140: the side the base's flat damage lines roll on ("P" or "S", RePoE's tables for the base), or "" when not known.</summary>
    string FlatSlotSide(TradeItem item)
    {
        if (FlatFamilyKeys(item) is not { Count: > 0 } keys || _e.ModTiers is not { } table || _e.Names?.Tags(item.BaseType) is not { } tags) return "";
        if (table.AffixesFor(tags, item.BaseType, "prefix").Any(a => keys.Contains(a.StatKey))) return "P";
        return table.AffixesFor(tags, item.BaseType, "suffix").Any(a => keys.Contains(a.StatKey)) ? "S" : "";
    }

    /// <summary>
    /// Round 140: "+ Any one flat damage, T2+" put beside a section's add button (addRow, AddRowButton's row) - the PSEUDO section's (side "") and, Dillon
    /// 12-29 22:50 UTC ("Well, I removed a mod, then tried. It's not."), the open slot's "+ Add prefixes" (side "P"), so the line goes in the slot a flat
    /// line he took off left. Pressed, it opens the pop-up of the two versions (FlatAnyPopup). addRow unchanged on a unique or currency item, on an item
    /// that has the line already (one per item, flat-any-where), and on a base that rolls no flat damage.
    /// CLAUDE-CHOICE(flat-any-slot-button): on the open slot's row of the side the base's flat lines roll on (FlatSlotSide: prefixes on gloves, rings and
    /// weapons), never in the affix picker (flat-any-button) | IMPLIES: a rare with three prefixes shows it only in PSEUDO and as ⇄; ✕ on the added line
    /// opens the slot again.
    /// </summary>
    Border WithFlatAnyButton(CheckEntry entry, Border addRow, string side)
    {
        var item = entry.Item;
        if (item.Rarity is "Unique" or "Currency" || item.Mods.Any(ItemPricer.IsFlatAny) || addRow.Child is not Button first
            || FlatButtonTier(entry) is not { } tier || _e.Pricer.FlatAnyOn(item, tier) is not { } flat) return addRow;
        var where = side == "P" ? "Puts a pseudo line of your own in this open prefix slot" : side == "S" ? "Puts a pseudo line of your own in this open suffix slot"
            : "Adds a pseudo line of your own";
        var tip = $"{where}: listings with at least one flat damage line {flat.DamageWords} at T{tier} or better - choose Fire, Cold or Lightning, or those and "
                  + "Physical. \"Search again\" asks it as one more group, any one of them (count 1), beside the ticked lines."
                  + (entry.FlatTakenOffTier == tier ? $" T{tier}: the flat damage line you took off." : "")
                  + (side.Length > 0 ? " ✕ on it opens the slot again." : "");
        Button? flatAdd = null;
        var flatRow = AddRowButton($"+ Any one flat damage, T{tier}+", tip, !entry.Busy, () => { if (flatAdd != null) FlatAnyPopup(entry, flatAdd, null, tier, side); });
        flatAdd = flatRow.Child as Button;
        if (flatAdd == null) return addRow;
        flatRow.Child = null;
        addRow.Child = null;
        flatAdd.Margin = new Thickness(8, 0, 0, 0);
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        both.Children.Add(first);
        both.Children.Add(flatAdd);
        addRow.Child = both;
        return addRow;
    }

    /// <summary>Round 132: his "any one flat damage" line added to the item, ticked, as a pseudo line he added (ItemPricer.FlatAnyLine); "Search again"
    /// searches it. Its tier is the one the button showed. Round 135: elemental - the version without Physical. Round 140: side "P" / "S" - in the open
    /// slot of that side (drawn in that section and filling that slot, as a swapped line); "" in no slot.</summary>
    void AddFlatAny(CheckEntry entry, int tier, bool elemental, string side = "")
    {
        if (entry.Busy || entry.Item.Mods.Any(ItemPricer.IsFlatAny) || _e.Pricer.FlatAnyOn(entry.Item, tier, elemental) is not { } flat) return;
        var slot = side == "P" ? " in an open prefix slot" : side == "S" ? " in an open suffix slot" : "";
        AddPickedLines(entry, [ItemPricer.FlatAnyLine(flat, side)], $"added by you{slot}: any one of flat {flat.ElementWords}, T{flat.Tier} or better");
    }

    // ---- Round 135: the "any one flat damage" line swapped in for one of the item's flat damage lines ----
    // Dillon 12-29: "I was kind of imagining it would like take the place of one of the modifiers, so I'd like remove, for example, this guy, like cold
    // damage to attacks, and then in its place I would put the any1 flat fire cold lightning physical. I mean, the only issue with doing that too, with
    // including physical, like maybe we just need two, one that includes physical and one that doesn't include physical."

    /// <summary>The flat damage family's stat keys of the item's base (ItemPricer.FlatAnyOffer.FamilyKeys), kept for the item drawn last - every line's
    /// buttons ask it, and a base's family does not change with its lines.</summary>
    (TradeItem? Item, IReadOnlySet<string>? Keys) _flatFamilyKeys;

    IReadOnlySet<string>? FlatFamilyKeys(TradeItem item)
    {
        if (!ReferenceEquals(_flatFamilyKeys.Item, item)) _flatFamilyKeys = (item, _e.Pricer.FlatAnyOn(item)?.FamilyKeys);
        return _flatFamilyKeys.Keys;
    }

    /// <summary>
    /// True when the line can be swapped for the "any one flat damage" line: a flat damage line of the family the base rolls (one of the four elements'
    /// lines, ItemPricer.FlatAnyOn) - one of the item's own affix lines or one he added - while the item has no such line yet.
    /// CLAUDE-CHOICE(flat-swap-one-per-item): the ⇄ shows only while the item has no "any one flat damage" line (either version), as flat-any-where's one
    /// line per item | IMPLIES: after one swap no other flat line shows ⇄ until ✕ puts the swapped one back.
    /// CLAUDE-CHOICE(flat-swap-where): on the item's own explicit, fractured, desecrated and crafted lines and on the lines he added, never on a unique or a
    /// currency item, and not on a hybrid's line or a line merged from several mods (Tiers.Count over 1) | IMPLIES: the slot a swap takes is always one
    /// whole mod's; a merged flat line (two copied lines added up) has no ⇄.
    /// </summary>
    bool CanSwapFlat(TradeItem item, ItemMod mod) =>
        IsAffixLine(mod) && mod.StatId != null && mod.Tiers.Count <= 1 && item.Rarity is not ("Unique" or "Currency") && !IsHybridLine(item, mod)
        && !item.Mods.Any(ItemPricer.IsFlatAny) && FlatFamilyKeys(item)?.Contains(mod.StatKey) == true;

    /// <summary>
    /// The small pop-up of the two versions, in the app's raised surface as MoreButton's (never a WPF ContextMenu, which draws light): "Any one of flat
    /// Fire, Cold or Lightning, T2 or better" and "Any one of flat Fire, Cold, Lightning or Physical, T2 or better". replacing: the line ⇄ was pressed
    /// on (SwapFlatAny), or null for the PSEUDO section's button (AddFlatAny). A version no element of which has the tier on the base is greyed.
    /// CLAUDE-CHOICE(flat-swap-popup-order): the elemental version first, the one with Physical second, as his words name them | IMPLIES: the pop-up's
    /// first button is the one his gloves' physical line cannot satisfy.
    /// </summary>
    void FlatAnyPopup(CheckEntry entry, FrameworkElement anchor, ItemMod? replacing, int tier, string side = "")
    {
        if (entry.Busy) return;
        var list = new StackPanel { Margin = new Thickness(8), MinWidth = 220 };
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true,
            Child = new Border
            {
                Background = CheckBrush("SurfaceRaised"), BorderBrush = CheckBrush("OutlineStrong"), BorderThickness = new Thickness(1),
                CornerRadius = (CornerRadius)FindResource("RadiusLg"), Child = list,
            },
        };
        foreach (var elemental in new[] { true, false })
        {
            var offer = _e.Pricer.FlatAnyOn(entry.Item, tier, elemental);
            var words = elemental ? "Fire, Cold or Lightning" : "Fire, Cold, Lightning or Physical";
            var floors = offer is null ? "" : string.Join(", ", offer.Filters.Select(f => $"{f.Element} {f.Least.ToString("0.#", CultureInfo.InvariantCulture)}+"));
            var button = new Button
            {
                Content = $"Any one of flat {offer?.ElementWords ?? words}, T{tier} or better", Height = 30, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0),
                FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, elemental ? 6 : 0), IsEnabled = offer is not null,
                ToolTip = offer is null ? $"No element of it has a T{tier} on this base."
                    : (replacing is not null ? $"Puts a pseudo line of your own in this line's place (\"{replacing.Text}\")"
                       : side == "P" ? "Puts a pseudo line of your own in the open prefix slot" : side == "S" ? "Puts a pseudo line of your own in the open suffix slot"
                       : "Adds a pseudo line of your own")
                      + $": listings with at least one of flat {offer.ElementWords} {offer.DamageWords} at T{tier} or better ({floors}, each counted as the trade site "
                      + "counts \"Adds # to #\": the average of the two numbers). \"Search again\" asks it as one more group, any one of them (count 1)."
                      + (offer.Missing.Count > 0 ? $" Left out: {string.Join(", ", offer.Missing)} (no T{tier} of it on this base)." : "")
                      + (replacing is null ? "" : " ✕ on it puts this line back."),
            };
            ToolTipService.SetShowOnDisabled(button, true);
            button.Click += (_, _) =>
            {
                popup.IsOpen = false;
                if (replacing is null) AddFlatAny(entry, tier, elemental, side);
                else SwapFlatAny(entry, replacing, elemental);
            };
            list.Children.Add(button);
        }
        Theme.Motion.SetPopupFade(popup, true); // fades in and out on the shared timings, as MoreButton's (popup-fade-shared)
        popup.IsOpen = true;
    }

    /// <summary>
    /// The line swapped for his "any one flat damage" line of the version he chose, at the same index in the item's lines, at that line's own tier (its
    /// best; FlatAnyDefaultTier when it has none) and on its side ("P2"), so the page draws it where the line was and counts it as that slot. Parts keeps
    /// its place (index-aligned, as RemoveOwnLine keeps it) with a part of no copied tier, ranges or merge in it; the line it replaced, that line's Parts
    /// entry and its marks are kept (CheckEntry.FlatSwaps) for ✕. The new line is ticked; "Search again" prices it.
    /// CLAUDE-CHOICE(flat-swap-undo): ✕ on the swapped line puts the line it replaced back in its place, with its Parts entry and its tick, untick and
    /// Exact marks as they were at the swap; its "changed by you" and tier records are kept for it meanwhile | IMPLIES: a swap never opens the slot empty;
    /// "+ Add prefixes" never shows because of a swap.
    /// CLAUDE-CHOICE(flat-swap-marks): the replaced line's tick, untick and Exact marks go with it (as RemoveOwnLine), unless another line of the item has
    /// its stat | IMPLIES: no mark of the replaced line is left behind to act on another line; ✕ on the swapped line gives them back (flat-swap-undo).
    /// </summary>
    void SwapFlatAny(CheckEntry entry, ItemMod old, bool elemental)
    {
        if (entry.Busy || !CanSwapFlat(entry.Item, old)) return;
        var tier = old.BestTier ?? ItemPricer.FlatAnyDefaultTier;
        if (_e.Pricer.FlatAnyOn(entry.Item, tier, elemental) is not { } offer) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        var item = entry.Item;
        var i = item.Mods.IndexOf(old);
        if (i < 0) return;
        var copiedMods = entry.CopiedMods;
        var side = LineSide(old, i < copiedMods.Count ? copiedMods[i] : null);
        var line = ItemPricer.FlatAnyLine(offer, side);
        var key = NotableMatcher.TickKey(old);
        var part = i < entry.Parts.Count ? entry.Parts[i] : null;
        entry.FlatSwaps[line] = new FlatSwap(old, part, entry.Added.Contains(key), entry.Removed.Contains(key), entry.Exact.Contains(key));
        item.Mods[i] = line;
        if (part != null)
            entry.Parts[i] = [new CopiedItemReader.LinePart(
                new CopiedMod { Kind = "pseudo", Generation = side == "P" ? "prefix" : side == "S" ? "suffix" : "" }, new CopiedLine { Text = line.Text }, line.Text)];
        if (!item.Mods.Any(m => m.StatId != null && NotableMatcher.TickKey(m) == key))
        {
            entry.Added.Remove(key);
            entry.Removed.Remove(key);
            entry.Exact.Remove(key);
        }
        entry.Added.Add(line.StatKey);
        entry.Removed.Remove(NotableMatcher.TickKey(line));
        entry.TierFrom[line] = $"added by you in place of \"{old.Text}\": any one of flat {offer.ElementWords}, T{offer.Tier} or better";
        Log.Info($"Price check, line swapped for any one flat damage: {entry.Title}: \"{old.Text}\" -> \"{line.Text}\" (T{offer.Tier}, "
                 + $"{(elemental ? "elemental only" : "with physical")}, {(side.Length > 0 ? side == "P" ? "its prefix slot" : "its suffix slot" : "side not known")})");
        MarkChanged(entry);
    }

    /// <summary>✕ on a swapped "any one flat damage" line (flat-swap-undo): the line it replaced back in its place, with its Parts entry and its marks.</summary>
    void PutBackFlatSwap(CheckEntry entry, ItemMod line)
    {
        if (entry.Busy || !entry.FlatSwaps.TryGetValue(line, out var swap)) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        var item = entry.Item;
        var i = item.Mods.IndexOf(line);
        entry.FlatSwaps.Remove(line);
        if (i < 0) return;
        item.Mods[i] = swap.Line;
        if (swap.Part != null && i < entry.Parts.Count) entry.Parts[i] = swap.Part;
        var key = NotableMatcher.TickKey(line);
        if (!item.Mods.Any(m => m.StatId != null && NotableMatcher.TickKey(m) == key))
        {
            entry.Added.Remove(key);
            entry.Removed.Remove(key);
            entry.Exact.Remove(key);
        }
        entry.TierFrom.Remove(line);
        var oldKey = NotableMatcher.TickKey(swap.Line);
        if (swap.Added) entry.Added.Add(oldKey);
        if (swap.Removed) entry.Removed.Add(oldKey);
        if (swap.Exact) entry.Exact.Add(oldKey);
        Log.Info($"Price check, any one flat damage taken off, its line put back: {entry.Title}: \"{line.Text}\" -> \"{swap.Line.Text}\"");
        MarkChanged(entry);
    }

    /// <summary>Check runs only: the POE2PT_FLAT_SWAP hook is spent.</summary>
    bool _flatSwapHookDone;

    /// <summary>
    /// CLAUDE-CHOICE(flat-swap-check-hook): Claude's check runs only (TestMode) - POE2PT_FLAT_SWAP=&lt;line index&gt;:&lt;elemental|physical&gt; swaps the item's
    /// line at that index (0-based, in the item's lines as copied) for that version, once, the first time a price check that is not busy is drawn; it
    /// logs which line it swapped, or the indexes ⇄ is offered on when that line has none | IMPLIES: the player's app never has TestMode, so it never
    /// runs; nothing is searched until "Search again" (a check run does not press it).
    /// </summary>
    void FlatSwapCheckHook(CheckEntry entry)
    {
        if (!TestMode || _flatSwapHookDone || entry.Busy || Environment.GetEnvironmentVariable("POE2PT_FLAT_SWAP") is not { Length: > 0 } ask) return;
        _flatSwapHookDone = true;
        var parts = ask.Split(':');
        var elemental = parts.Length > 1 && parts[1].Trim().Equals("elemental", StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var at) || at < 0 || at >= entry.Item.Mods.Count
            || !CanSwapFlat(entry.Item, entry.Item.Mods[at]))
        {
            var offered = Enumerable.Range(0, entry.Item.Mods.Count).Where(k => CanSwapFlat(entry.Item, entry.Item.Mods[k]))
                .Select(k => $"{k} \"{entry.Item.Mods[k].Text}\"").ToList();
            Log.Warn($"Check run: POE2PT_FLAT_SWAP={ask}: no ⇄ on that line of {entry.Title}; offered on: {(offered.Count == 0 ? "none" : string.Join(", ", offered))}");
            return;
        }
        var old = entry.Item.Mods[at];
        Log.Info($"Check run: POE2PT_FLAT_SWAP swaps line {at} \"{old.Text}\" of {entry.Title} for the {(elemental ? "elemental" : "physical")} version");
        // After this draw: the swap draws the page again (MarkChanged).
        Dispatcher.BeginInvoke(() => SwapFlatAny(entry, old, elemental), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Check runs only: how far the POE2PT_FLAT_SLOT hook has gone (0 not started, 1 the line taken off, 2 spent).</summary>
    int _flatSlotHookStage;

    /// <summary>
    /// CLAUDE-CHOICE(flat-slot-check-hook): Claude's check runs only (TestMode) - POE2PT_FLAT_SLOT=&lt;line index&gt;:&lt;elemental|physical&gt;[:nopress] takes
    /// the item's line at that index off with ✕'s own code (RemoveOwnLine), once, the first time a price check that is not busy is drawn; at the next draw
    /// it logs whether the open slot shows "+ Any one flat damage" (WithFlatAnyButton) and at which tier, then does what the pop-up's button of that version
    /// does (AddFlatAny, in that slot) - not with "nopress", so the picture shows the open slot | IMPLIES: the player's app never has TestMode, so it
    /// never runs; nothing is searched until "Search again" (a check run does not press it).
    /// </summary>
    void FlatSlotCheckHook(CheckEntry entry, string flatSide, string shownOn)
    {
        if (!TestMode || _flatSlotHookStage >= 2 || entry.Busy || Environment.GetEnvironmentVariable("POE2PT_FLAT_SLOT") is not { Length: > 0 } ask) return;
        var parts = ask.Split(':');
        var elemental = parts.Length > 1 && parts[1].Trim().Equals("elemental", StringComparison.OrdinalIgnoreCase);
        var press = !(parts.Length > 2 && parts[2].Trim().Equals("nopress", StringComparison.OrdinalIgnoreCase));
        if (_flatSlotHookStage == 0)
        {
            _flatSlotHookStage = 1;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var at) || at < 0 || at >= entry.Item.Mods.Count
                || !CanTakeOff(entry.Item, entry.Item.Mods[at]))
            {
                _flatSlotHookStage = 2;
                Log.Warn($"Check run: POE2PT_FLAT_SLOT={ask}: line {parts[0]} of {entry.Title} cannot be taken off");
                return;
            }
            var old = entry.Item.Mods[at];
            Log.Info($"Check run: POE2PT_FLAT_SLOT takes off line {at} \"{old.Text}\" (T{old.BestTier?.ToString(CultureInfo.InvariantCulture) ?? "-"}) of {entry.Title}");
            Dispatcher.BeginInvoke(() => RemoveOwnLine(entry, old), System.Windows.Threading.DispatcherPriority.Background);
            return;
        }
        if (entry.TakenOff.Count == 0) return; // a draw before the take-off ran
        _flatSlotHookStage = 2;
        var tier = FlatButtonTier(entry);
        Log.Info($"Check run: POE2PT_FLAT_SLOT after the take-off: the base's flat lines roll as {(flatSide.Length > 0 ? flatSide : "not known")}; "
                 + $"\"+ Any one flat damage, T{tier?.ToString(CultureInfo.InvariantCulture) ?? "-"}+\" shown on the open slot: {(shownOn.Length > 0 ? shownOn : "none")}; "
                 + $"taken-off tier {entry.FlatTakenOffTier?.ToString(CultureInfo.InvariantCulture) ?? "none"}"
                 + (press && shownOn.Length > 0 && tier is { } ? $"; pressing the {(elemental ? "elemental" : "physical")} version" : "; not pressed"));
        if (press && shownOn.Length > 0 && tier is { } t)
            Dispatcher.BeginInvoke(() => AddFlatAny(entry, t, elemental, shownOn), System.Windows.Threading.DispatcherPriority.Background);
    }

    // ---- A made item's rarity and item level (Dillon 12-06 05:09) ----

    /// <summary>
    /// The item level the affix picker should judge a made item's tiers at: its level while ticked, null while unticked (Dillon 12-06 05:09: "Because
    /// sometimes you don't care") - then no tier is gray and the first tier offered is the best (CLAUDE-CHOICE(unticked-level-judging), ItemPricer.Match).
    /// A copied or stash item: its own level. For the shared affix picker to read.
    /// </summary>
    static int? JudgedItemLevel(CheckEntry entry) => entry.ItemLevelTicked == false ? null : entry.Item.ItemLevel;

    /// <summary>The trade site's frame type for a rarity: 0 normal, 1 magic, 2 rare, 3 unique (a unique made in New item, T31).</summary>
    static int FrameOf(string rarity) => rarity switch { "Magic" => 1, "Rare" => 2, "Unique" => 3, _ => 0 };

    /// <summary>
    /// A made item's rarity and item level on its page: Normal / Magic / Rare (the one it is in gold), then a tick box and the item level. Dillon 12-06
    /// 05:09: "it'd be great if like what you select there also becomes selectable settings when you have the page up for it" / "Can you add a checkbox to
    /// the left of it to see if it even, like, maybe it's grayed out, and then if you check the checkbox, it even checks item level?"
    /// CLAUDE-CHOICE(level-box-live): a new item level counts as he types it (the item is marked changed, the page is not redrawn under his cursor); a
    /// box that does not hold a whole number from 1 to 100 changes nothing and says so beside it.
    /// </summary>
    void AddMadeItemControls(UIElementCollection d, CheckEntry entry)
    {
        var item = entry.Item;
        // CLAUDE-CHOICE(made-unique-no-rarity-row): a unique made in New item (T31) has no Rarity / Item level row - its rarity is Unique and its search
        // ("same unique") asks no item level | IMPLIES: its page is a copied unique's, with "made here" on its line.
        if (item.Rarity.Equals("Unique", StringComparison.OrdinalIgnoreCase)) return;
        var bar = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
        TextBlock Caption(string s) => new() { Text = s, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        bar.Children.Add(Caption("Rarity"));
        foreach (var rarity in new[] { "Normal", "Magic", "Rare" })
        {
            var on = item.Rarity.Equals(rarity, StringComparison.OrdinalIgnoreCase);
            var button = new Button
            {
                Content = rarity, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 0), IsEnabled = !entry.Busy,
                BorderBrush = on ? Gold : (Brush)FindResource("Line"), Foreground = on ? Gold : Muted(), FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                ToolTip = "The item's rarity: its affix slots follow it (normal none, magic 1 and 1, rare 3 and 3).",
            };
            button.Click += (_, _) => SetMadeRarity(entry, rarity);
            bar.Children.Add(button);
        }
        var ticked = entry.ItemLevelTicked == true;
        var tick = new CheckBox
        {
            IsChecked = ticked, IsEnabled = !entry.Busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 6, 0),
            ToolTip = "Ticked: the searches ask for this item level or higher, and tiers are judged at it. Unticked: the item level plays no part.",
        };
        var level = new TextBox
        {
            Style = (Style)FindResource("NumberBox"), Text = item.ItemLevel.ToString(CultureInfo.InvariantCulture), Width = 50, IsEnabled = ticked && !entry.Busy, VerticalAlignment = VerticalAlignment.Center,
        };
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        tick.Checked += (_, _) => SetItemLevelTicked(entry, true);
        tick.Unchecked += (_, _) => SetItemLevelTicked(entry, false);
        level.TextChanged += (_, _) =>
        {
            if (!int.TryParse(level.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) || l < 1 || l > 100)
            {
                hint.Text = "Item level: a whole number from 1 to 100.";
                return;
            }
            hint.Text = "";
            SetMadeLevel(entry, l);
        };
        bar.Children.Add(tick);
        bar.Children.Add(Caption("Item level"));
        bar.Children.Add(level);
        bar.Children.Add(hint);
        d.Add(bar);
    }

    /// <summary>A made item's new rarity: the item is made again with it (its lines kept), and its slots follow it (CLAUDE-CHOICE(over-slots)).</summary>
    void SetMadeRarity(CheckEntry entry, string rarity)
    {
        if (entry.Busy || entry.Item.Rarity.Equals(rarity, StringComparison.OrdinalIgnoreCase)) return;
        CommitTicks(entry);
        entry.Item = CopyItem(entry.Item, rarity: rarity);
        Log.Info($"Price check, made item's rarity: {entry.Title} -> {rarity}");
        MarkChanged(entry);
    }

    /// <summary>A made item's item level box ticked or unticked; its next search asks "item level at least" while ticked.</summary>
    void SetItemLevelTicked(CheckEntry entry, bool on)
    {
        if (entry.Busy || entry.ItemLevelTicked == on) return;
        CommitTicks(entry);
        entry.ItemLevelTicked = on;
        Log.Info($"Price check, made item's item level {(on ? "ticked" : "unticked")}: {entry.Title} ({entry.Item.ItemLevel})");
        MarkChanged(entry);
    }

    /// <summary>A made item's new item level, as he types it: the item is made again with it and marked changed; the page is not redrawn (level-box-live).</summary>
    void SetMadeLevel(CheckEntry entry, int level)
    {
        if (entry.Busy || entry.Item.ItemLevel == level) return;
        entry.Item = CopyItem(entry.Item, level: level);
        entry.Dirty = true;
        entry.Show(_e.Format);
        // The price foot says at once that the price is of the item before (review P-F3); the box he types in is not redrawn.
        if (CheckList.SelectedItem == entry) ShowCheckPrice(entry);
    }

    // ---- A copied or stash item's item level (Dillon 12-12) ----

    /// <summary>
    /// The item level its search asks, over the "At least" boxes: a tick and a number, as a made item has (AddMadeItemControls). Dillon 12-12, a normal
    /// Sleek Jacket on the page: "I can't set eye level on the items that I search. Like there's nothing for me to do it here, and that's all that matters
    /// with the thing that I have up, so you need to fix it."
    /// CLAUDE-CHOICE(level-box-like-made): the made item's tick and box, in place of a fourth "At least" box (the row holds three) | IMPLIES: unticked, the
    /// box is grayed and the search asks no item level; ticked, "Search again" asks it. The number starts at the item's own level and a number he types
    /// counts as he types it (level-box-live); the item's own level, above, never changes.
    /// CLAUDE-CHOICE(level-box-where): on every copied or stash item that is searched (a unique too), not on a currency item | IMPLIES: an item with nothing
    /// notable on it shows it unticked; ticking it searches its base at that level (PriceOptions.LevelAsked).
    /// </summary>
    void AddLevelBox(UIElementCollection d, CheckEntry entry, string kind)
    {
        if (entry.Made || kind is not ("similar" or "skipped" or "unique")) return;
        var item = entry.Item;
        // Nothing was searched yet on a "nothing notable" item, so its box starts unticked whatever its rarity (as the rarity switch shows none lit).
        var on = entry.LevelTicked ?? (kind != "skipped" && OptionsOf(entry).MinItemLevel is not null);
        var own = item.ItemLevel.ToString(CultureInfo.InvariantCulture);
        var bar = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        var tick = new CheckBox
        {
            IsChecked = on, IsEnabled = !entry.Busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            Content = new TextBlock { Text = "Item level at least", Foreground = on ? TextColour() : Muted(), VerticalAlignment = VerticalAlignment.Center },
            ToolTip = $"Ticked: \"Search again\" asks for items of this item level or higher. Unticked: any item level. It starts at this item's own, {own}.",
        };
        var level = new TextBox
        {
            Style = (Style)FindResource("NumberBox"), Text = entry.LevelAtLeast is { } l ? l.ToString(CultureInfo.InvariantCulture) : item.ItemLevel > 0 ? own : "", Width = 60,
            IsEnabled = on && !entry.Busy, VerticalAlignment = VerticalAlignment.Center, ToolTip = tick.ToolTip,
        };
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        void Ticked(bool now)
        {
            if (entry.Busy) return;
            CommitTicks(entry);
            entry.LevelTicked = now;
            Log.Info($"Price check, item level {(now ? $"{entry.LevelAtLeast ?? item.ItemLevel}+ asked" : "not asked")}: {entry.Title}");
            MarkChanged(entry);
        }
        tick.Checked += (_, _) => Ticked(true);
        tick.Unchecked += (_, _) => Ticked(false);
        level.TextChanged += (_, _) =>
        {
            if (!int.TryParse(level.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed) || typed < 1 || typed > 100)
            {
                hint.Text = "A whole number from 1 to 100.";
                return;
            }
            hint.Text = "";
            if (entry.Busy || (entry.LevelAtLeast ?? item.ItemLevel) == typed) return;
            (entry.LevelTicked, entry.LevelAtLeast) = (true, typed);
            entry.Dirty = true;
            entry.Show(_e.Format);
            // The price foot says at once that the price is of the search before; the box he types in is not redrawn.
            if (CheckList.SelectedItem == entry) ShowCheckPrice(entry);
        };
        bar.Children.Add(tick);
        bar.Children.Add(level);
        bar.Children.Add(hint);
        d.Add(bar);
    }

    // ---- The item's totals as boxes (Dillon 12-06) ----

    /// <summary>
    /// Weapon classes whose damage per second the boxes offer: the attack weapons (as Models' martial weapons). Wands, staves and sceptres have none
    /// (SpellWeaponClasses, the page's damage line).
    /// CLAUDE-CHOICE(box-weapon-classes): Talisman, Warstaff, Bow and Crossbow among them, as among the martial weapons | IMPLIES: a made Talisman shows
    /// the DPS boxes; a made wand, staff or sceptre shows none.
    /// </summary>
    static readonly HashSet<string> AttackWeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "One Hand Mace", "Two Hand Mace", "One Hand Sword", "Two Hand Sword", "One Hand Axe", "Two Hand Axe", "Dagger", "Claw", "Bow", "Crossbow",
        "Warstaff", "Spear", "Flail", "Talisman",
    };

    /// <summary>
    /// The armour pieces whose defences the boxes offer (the brief's helmet, body armour, gloves, boots, shield, buckler, focus).
    /// CLAUDE-CHOICE(box-defence-all-three): Armour, Evasion and Energy Shield on every armour piece, whatever defences its base has | IMPLIES: a focus
    /// (energy shield only) shows an Armour box too; a box left empty asks nothing.
    /// </summary>
    static readonly HashSet<string> ArmourPieceClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Helmet", "Body Armour", "Gloves", "Boots", "Shield", "Buckler", "Focus", "TowerShield", "Targe", "CrestShield",   // CLAUDE-CHOICE(shield-classes-1.0)
    };

    /// <summary>
    /// The item's totals as "at least" boxes, a row under a made item's Rarity / Item level row (Dillon 12-06: "right now we on this screen we don't have
    /// like item totals. So there's no like DPS, physical DPS. Elemental DPS, boxes" / "I want to show me a helmet with crit chance and above 400 energy
    /// shield"): DPS, Physical DPS and Elemental DPS on a weapon, Armour, Evasion and Energy Shield on an armour piece. Each box is the trade site's own
    /// filter of that name (ItemPricer.FigureFilters); a box left empty asks nothing; "Search again" searches them.
    /// CLAUDE-CHOICE(box-start-own): a box starts with the item's own figure when its search asks for that figure today (a copied item: its physical or
    /// elemental damage by the damage-split rule, its defences unless the catalogue leaves them out; without runes when runes are ignored, as searched),
    /// else empty | IMPLIES: left as it started, the box searches 90% (similarPercent) of the figure shown, as before - only a number he types is
    /// searched as typed, and a box he empties takes the figure out.
    /// CLAUDE-CHOICE(boxes-where): on an item compared with similar ones, with nothing notable yet (a made item) or with copies of the same unique, not on
    /// a currency item. Uniques since Dillon 12-07 02:05 (Horror's Flight, Evasion 540, beside a crossbow's DPS boxes): "if in order for me to search the
    /// evasion rating of this, like really I have to select all the evasion rating mods. When really I'd love to just be able to click the evasion sort
    /// of on it ... the weapon actually has it. It's more just like the armor that doesn't have it for it all. So having it sort of appear like the
    /// weapon, I guess, would work." | IMPLIES: a number he types in a unique's box goes in the unique's own search ("same unique", or a unique the site
    /// does not list yet) as the site's equipment filter (ItemPricer.UniqueBoxes); the pseudo modifier boxes stay off a unique.
    /// CLAUDE-CHOICE(unique-box-start-empty): a unique's box starts empty - its default search, by its key lines, is unchanged until he types a number -
    /// with the item's own figure faint inside it as a hint of what to type (the site's figure the pricer reads: TradeItem.Dps ... EnergyShield, runes
    /// and quality as the item has them) | IMPLIES: a box he types the hint's number in searches that number as typed, not 90% of it.
    /// CLAUDE-CHOICE(unique-row-same-look): a unique's row is the weapon's row unchanged ("At least", each label and its box), only the faint hint added.
    /// CLAUDE-CHOICE(box-live): a number counts as he types it (the item marked changed, the page not redrawn under his cursor), as the item level box;
    /// a box that holds neither a number of 0 or more nor nothing changes nothing and says so beside the row.
    /// </summary>
    void AddFigureBoxes(UIElementCollection d, CheckEntry entry, string kind, PlannedSearch planned)
    {
        if (kind is not ("similar" or "skipped" or "unique")) return;
        var unique = kind == "unique";
        var item = entry.Item;
        var itemClass = _e.ClassOf(item) ?? entry.Copied?.ItemClass ?? "";
        var weapon = !SpellWeaponClasses.Contains(itemClass) && (item.IsWeapon || AttackWeaponClasses.Contains(itemClass));
        var armour = item.HasDefences || ArmourPieceClasses.Contains(itemClass);
        var keys = new List<string>();
        if (weapon) keys.AddRange(["dps", "pdps", "edps"]);
        if (armour) keys.AddRange(["ar", "ev", "es"]);
        if (keys.Count == 0) return;
        var pct = _e.Settings.Pricing.SimilarPercent;
        // The trade site counts physical damage and defences at 20% quality (RuneAdjust.AsSite), so a copied item below it starts from that number.
        var atSite = RuneAdjust.RaisedToSite(item);
        var site = RuneAdjust.AsSite(item, false);
        var bar = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        TextBlock Caption(string s, double left = 0) =>
            new() { Text = s, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 6, 0) };
        bar.Children.Add(Caption("At least"));
        // The item's numbers for each figure, each a button that puts it in that figure's box (Dillon 12-15 02:2x UTC: "I think you just need to list
        // multiple numbers. Like, and then you need to be able to click one for what you gets filled in for the at least armor, because it's confusing
        // the way that it's built."). The number now in the box is lit, as the rarity switch lights its pick.
        // CLAUDE-CHOICE(number-fills-as-shown): a click puts that exact number in the box, the "first search" one included (90% of the item's own
        // figure, what the box starts at) | IMPLIES: clicking "1753 at 20% quality" searches 1753 or more, as typed.
        // CLAUDE-CHOICE(number-click-no-search): a click fills the box only; "Search again" searches it, as a typed number | IMPLIES: no trade-site
        // request is made by the click.
        var numbers = new StackPanel();
        var numbersHead = Text("Click a number to put it in its At least box. The trade site counts armour, evasion, energy shield and physical damage at 20% quality.", 11, Muted());
        numbersHead.Margin = new Thickness(0, 2, 0, 4);
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var bad = new HashSet<string>();
        void ShowBad() => hint.Text = bad.Count == 0 ? ""
            : $"{string.Join(", ", ItemPricer.FigureFilters.Where(f => bad.Contains(f.Key)).Select(f => f.Label))}: a number of 0 or more, or empty.";
        foreach (var key in keys)
        {
            var label = ItemPricer.FigureFilters.First(f => f.Key == key).Label;
            // The box as it starts: what the search asks today for this figure, else empty; his number (or his emptied box) when he changed it.
            // CLAUDE-CHOICE(box-start-searched): a box starts at similarPercent of the item's own figure, rounded - the number the search asks - not
            // the item's own figure (the round 11 review: "At least 450" beside a search for 405 misleads) | IMPLIES: left as it is, or retyped the
            // same, it is the default search, unchanged.
            double? ownValue = planned.OwnFigures?.TryGetValue(key, out var own) == true ? own : null;
            var start = ownValue is { } ov ? (ov * pct / 100.0).ToString("0", CultureInfo.InvariantCulture) : "";
            var shown = entry.FigureBoxes.TryGetValue(key, out var mine) ? mine is { } m ? m.ToString("0.#", CultureInfo.InvariantCulture) : "" : start;
            // A unique's box starts empty, the item's own figure faint inside it (CLAUDE-CHOICE(unique-box-start-empty)).
            double? hintValue = unique ? key switch
            {
                "dps" => item.IsWeapon ? site.Dps : null, "pdps" => site.Pdps, "edps" => site.Edps, "ar" => site.Armour, "ev" => site.Evasion, "es" => site.EnergyShield, _ => null,
            } : null;
            var quality = atSite && key != "edps" ? $" at 20% quality, as the trade site counts it (the item is at {item.Quality}%)" : "";
            var hintText = hintValue is > 0 ? hintValue.Value.ToString("0", CultureInfo.InvariantCulture) : "";
            var box = new TextBox
            {
                Style = (Style)FindResource("NumberBox"), Text = shown, Width = 60, IsEnabled = !entry.Busy, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"{label} at least this; empty asks nothing. \"Search again\" searches it."
                          + (ownValue is { } shownOwn ? $" It starts at {pct}% of this item's own {shownOwn.ToString("0", CultureInfo.InvariantCulture)}{quality}, what the search asks; a number you type is searched as typed." : "")
                          + (unique ? " Empty, this unique is searched by its own lines as before; a number you type is searched as typed, beside its name."
                                      + (hintText.Length > 0 ? $" The faint {hintText} is this item's own{quality}." : "") : ""),
            };
            box.TextChanged += (_, _) =>
            {
                var text = box.Text.Trim();
                bool had = entry.FigureBoxes.TryGetValue(key, out var before);
                if (text == start) entry.FigureBoxes.Remove(key);
                else if (text.Length == 0) entry.FigureBoxes[key] = null;
                else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= 0) entry.FigureBoxes[key] = v;
                else
                {
                    bad.Add(key);
                    ShowBad();
                    return;
                }
                bad.Remove(key);
                ShowBad();
                bool has = entry.FigureBoxes.TryGetValue(key, out var after);
                if (had == has && before == after) return;
                entry.Dirty = true;
                entry.Show(_e.Format);
                // The price foot says at once that the price is of the item before (review P-F3); the box he types in is not redrawn.
                if (CheckList.SelectedItem == entry) ShowCheckPrice(entry);
            };
            var options = FigureNumbers(item, key, ownValue, pct, WorkedOut(entry));
            if (options.Count > 0)
            {
                // Round 46b - Dillon 12-15 07:20 UTC (00:20 his time): "the buttons aren't the same size. This is, like, meets none of our UI standards here. This is
                // really bad. Can we try again with it? I think the first one here with the 3 different options works better." The first take: one glass
                // pill with the figure's numbers in it, the one in the box white (as the rarity switch's pick).
                // CLAUDE-CHOICE(number-pill-equal): every button in the pill is the same width and height (a one-row UniformGrid): as wide as the widest
                // when they fit, sharing the row's width when they do not, their small words wrapping | IMPLIES: an item with runes and sockets shows
                // four buttons of one size whose words take two lines, where the first take ran off the card.
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var name = new TextBlock { Text = label, Width = 96, FontSize = 12, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(name, Dock.Left);
                row.Children.Add(name);
                var pill = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
                var choices = new List<(Button Button, TextBlock Number, TextBlock Words, string Text)>();
                foreach (var o in options)
                {
                    var text = o.Value.ToString("0", CultureInfo.InvariantCulture);
                    var number = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
                    var words = new TextBlock { Text = o.Caption, FontSize = 10, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                    var choice = new Button
                    {
                        Content = new StackPanel { Children = { number, words }, VerticalAlignment = VerticalAlignment.Center }, MinHeight = 0, MinWidth = 0,
                        Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                        IsEnabled = !entry.Busy, ToolTip = $"{o.Tip} Click to put {text} in At least {label}; \"Search again\" searches it.",
                        Template = PillChoiceTemplate(), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
                    };
                    choice.Click += (_, _) =>
                    {
                        if (entry.Busy || box.Text.Trim() == text) return;
                        box.Text = text;
                        Log.Info($"Price check, {label} box set from its numbers: {text} ({o.Caption}): {entry.Title}");
                    };
                    choices.Add((choice, number, words, text));
                    pill.Children.Add(choice);
                }
                void Paint()
                {
                    var now = box.Text.Trim();
                    foreach (var (b, n, w, t) in choices)
                    {
                        var on = t == now;
                        b.Background = on ? CheckBrush("Primary") : Brushes.Transparent;
                        n.Foreground = on ? CheckBrush("OnPrimary") : TextColour();
                        w.Foreground = on ? CheckBrush("OnPrimary") : Muted();
                    }
                }
                Paint();
                box.TextChanged += (_, _) => Paint();
                row.Children.Add(new Border
                {
                    Background = CheckBrush("Glass"), BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(2), Child = pill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                });
                if (numbers.Children.Count == 0) numbers.Children.Add(numbersHead);
                numbers.Children.Add(row);
            }
            bar.Children.Add(Caption(label, key == keys[0] ? 0 : 10));
            if (hintText.Length == 0) bar.Children.Add(box);
            else
            {
                // The live search's price boxes' faint placeholder (MakeLivePriceRow), shown while the box is empty.
                var placeholder = new TextBlock
                {
                    Text = hintText, FontSize = box.FontSize, Foreground = CheckBrush("OnSurfaceFaint"), IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
                };
                box.TextChanged += (_, _) => placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                bar.Children.Add(new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { box, placeholder } });
            }
        }
        bar.Children.Add(hint);
        if (numbers.Children.Count > 0) d.Add(numbers);
        d.Add(bar);
    }

    /// <summary>
    /// The figure pill's buttons (round 46b): a rounded rectangle rather than the round "PrimaryButton", whose full corner made a two- or three-line
    /// button a white circle that cut its words off (seen on the first build of 46b). Its fill is the button's Background (Primary when its number is
    /// in the box, clear otherwise); a light wash on hover, as the app's switches.
    /// </summary>
    static ControlTemplate? _pillChoiceTemplate;

    static ControlTemplate PillChoiceTemplate() => _pillChoiceTemplate ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
        + "<Grid SnapsToDevicePixels='True'><Border Background='{TemplateBinding Background}' CornerRadius='12'/>"
        + "<Border x:Name='Hover' Background='#1CFFFFFF' CornerRadius='12' Visibility='Hidden'/>"
        + "<ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid>"
        + "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Hover' Property='Visibility' Value='Visible'/></Trigger>"
        + "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

    /// <summary>
    /// One figure's numbers, for its buttons above the "At least" boxes and its tooltip in the figures strip (Dillon 12-15 02:2x UTC: "I think you just
    /// need to list multiple numbers"): the item as copied (its quality, its runes); at 20% quality with its runes, when it has runes on this figure; at
    /// 20% quality without runes (his 12-05 21:26 rule: runes are not looked at when pricing); with a Greater Iron Rune in each socket; and the first
    /// search's number, similarPercent of the item's own figure. A number the same as one before it (rounded) is left out.
    /// CLAUDE-CHOICE(figure-numbers-which): these five, in this order | IMPLIES: an item at 20% quality with no runes shows its own number once.
    /// </summary>
    static List<(double Value, string Caption, string Tip)> FigureNumbers(TradeItem item, string key, double? ownValue, int pct, string? workedOut = null)
    {
        // Round 119: workedOut is WorkedOut(entry) - "base" after Switch base, "lines" when a copied weapon's damage follows his changed lines.
        var switched = workedOut == "base";
        var byLines = workedOut == "lines" && key is "dps" or "pdps" or "edps";
        static double? Pick(RuneAdjust.Numbers n, string key) => key switch
        {
            "dps" => n.Dps > 0 ? n.Dps : null, "pdps" => n.Pdps, "edps" => n.Edps, "ar" => n.Armour, "ev" => n.Evasion, "es" => n.EnergyShield, _ => null,
        };
        var list = new List<(double Value, string Caption, string Tip)>();
        // A number the same as one before it joins that one: "at 20% quality · with its runes / 1 Greater Iron Rune" (his Dire Fend: its own rune is 18%).
        void Add(double? value, string caption, string tip, string? same = null)
        {
            if (value is not { } v || v <= 0) return;
            var at = list.FindIndex(o => Math.Round(o.Value) == Math.Round(v));
            if (at < 0) list.Add((v, caption, tip));
            else if (same is not null) list[at] = (list[at].Value, $"{list[at].Caption} / {same}", $"{list[at].Tip} {tip}");
        }
        var elemental = key == "edps";
        var raised = RuneAdjust.RaisedToSite(item) && !elemental;
        var runesHere = Pick(RuneAdjust.Of(item, false), key) is { } a && Pick(RuneAdjust.Of(item, true), key) is { } b && Math.Round(a) != Math.Round(b);
        var q = item.Quality;
        var quality = elemental ? "" : $" · {q}% quality";
        double? shown = key switch
        {
            "ar" => item.ArmourShown ?? item.Armour, "ev" => item.EvasionShown ?? item.Evasion, "es" => item.EnergyShieldShown ?? item.EnergyShield,
            _ => item.SiteFigures && !elemental ? null : Pick(RuneAdjust.Of(item, false), key),
        };
        // Round 101: a weapon moved to another base (Switch base) has its damage worked out for that base, not copied from the game.
        // Round 119: a copied weapon whose lines he changed has its damage worked out from them (FillCopiedFigures).
        Add(shown, (switched || byLines ? "worked out" : item.SiteFigures ? "in game" : "as copied") + quality + (runesHere ? " · with its runes" : ""),
            byLines ? $"The item's damage worked out from its lines as you changed them, starting from the numbers it was copied with{(elemental ? "" : $", at its own {q}% quality")}{(runesHere ? ", its runes counted" : "")}."
            : switched ? $"The item's damage worked out for its new base{(elemental ? "" : $", at its own {q}% quality")}{(runesHere ? ", its runes counted" : "")}."
                     : $"The item as {(item.SiteFigures ? "the game shows it" : "copied")}{(elemental ? "" : $", at its own {q}% quality")}{(runesHere ? ", its runes counted" : "")}.");
        var site = item.SiteFigures ? "as the trade site counts it" : raised ? "at 20% quality" : elemental ? "" : $"at {q}% quality";
        if (runesHere && (raised || item.SiteFigures))
            Add(Pick(RuneAdjust.AsSite(item, false), key), $"{site} · with its runes", $"The item {site}, its runes counted.");
        Add(Pick(RuneAdjust.AsSite(item, true), key), site.Length == 0 ? "without runes" : site + (runesHere ? " · without runes" : ""),
            $"The item {(site.Length == 0 ? "" : site + ", ")}{(runesHere ? "without its runes (runes are not counted when pricing)" : "as the trade site's filter counts it")}.");
        var count = RuneAdjust.IronRuneSockets(item); // round 115: with none of its own, the sockets Artificer's Orbs give its class
        if (count > 0 && !elemental)
            Add(Pick(RuneAdjust.AsSite(item, true, true), key), $"{count} Greater Iron Rune{(count == 1 ? "" : "s")}{(site.Length > 0 ? " · " + site : "")}",
                $"The item with a Greater Iron Rune ({RuneAdjust.GreaterIronRune:0}% increased) in {RuneAdjust.IronSocketWords(item)}{(site.Length > 0 ? ", " + site : "")}.{(item.BoundSockets > 0 ? " " + SocketBoundWords(item.BoundSockets) : "")}",
                $"{count} Greater Iron Rune{(count == 1 ? "" : "s")}");
        if (ownValue is { } own)
            Add(own * pct / 100.0, $"{pct}% of {own:0} · the first search",
                $"What the box starts at: {pct}% of the item's own {own:0}, the number its first search asked.");
        return list;
    }

    // ---- His changes to the item's lines ----

    /// <summary>The boxes he moved on the item shown become its ticks before its lines change, so redrawing it does not lose them.</summary>
    void CommitTicks(CheckEntry entry)
    {
        if (_ticksTouched && _shownTicks is { } shown && shown.Entry == entry) shown.Commit();
    }

    /// <summary>
    /// An item clicked in a stash tab is the stash tab's own object, so it is copied before his first change (CLAUDE-CHOICE(edit-copy)): his what-if
    /// lines stay on the price check and never show on the stash tab's item.
    /// </summary>
    static void EnsureOwnItem(CheckEntry entry)
    {
        // Round 119: every change to the item's lines comes through here first, so the item before his first change is kept for FillCopiedFigures.
        entry.LinesFrom ??= CopyItem(entry.Item);
        if (entry.OwnItem) return;
        entry.Item = CopyItem(entry.Item);
        entry.OwnItem = true;
    }

    /// <summary>The item copied (its lines in a list of its own, the lines themselves shared), with a new rarity or item level when given - a TradeItem's
    /// fields are fixed once made.</summary>
    static TradeItem CopyItem(TradeItem i, string? rarity = null, int? level = null, bool? corrupted = null, int? sockets = null, SwitchedBase? switched = null,
        (double? Dps, double? Pdps, double? Edps, double Aps)? made = null) => new()
    {
        Name = i.Name, TypeLine = switched?.TypeLine ?? i.TypeLine, BaseType = switched?.BaseType ?? i.BaseType, ItemClass = i.ItemClass, Rarity = rarity ?? i.Rarity,
        FrameType = rarity is null ? i.FrameType : FrameOf(rarity), ItemLevel = level ?? i.ItemLevel, W = i.W, H = i.H,
        Icon = switched is null ? i.Icon : "", StackSize = i.StackSize, Identified = i.Identified, Corrupted = corrupted ?? i.Corrupted, Note = i.Note, Mods = [.. i.Mods],
        Properties = switched is null ? [.. i.Properties] : [], Sockets = sockets ?? i.Sockets, SocketsSet = sockets is not null || i.SocketsSet, Quality = i.Quality,
        // A made weapon's damage worked out from its base and lines (FillMadeFigures) comes before all else.
        AttacksPerSecond = made?.Aps ?? switched?.Weapon?.Aps ?? i.AttacksPerSecond,
        Dps = made is { } m1 ? m1.Dps : switched is { } w1 && (w1.Weapon is not null || w1.NoFigures) ? w1.Weapon?.Dps : i.Dps,
        Pdps = made is { } m2 ? m2.Pdps : switched is { } w2 && (w2.Weapon is not null || w2.NoFigures) ? w2.Weapon?.Pdps : i.Pdps,
        Edps = made is { } m3 ? m3.Edps : switched is { } w3 && (w3.Weapon is not null || w3.NoFigures) ? w3.Weapon?.Edps : i.Edps,
        Armour = switched is { NoFigures: true } ? null : i.Armour, Evasion = switched is { NoFigures: true } ? null : i.Evasion,
        EnergyShield = switched is { NoFigures: true } ? null : i.EnergyShield, SiteFigures = i.SiteFigures,
        // The full item display's fields (Dillon 12-06 06:52: "I'd rather just have the full item display"), kept through an edit.
        ArmourAugmented = switched is null && i.ArmourAugmented, EvasionAugmented = switched is null && i.EvasionAugmented,
        EnergyShieldAugmented = switched is null && i.EnergyShieldAugmented,
        ArmourShown = switched is { NoFigures: true } ? null : i.ArmourShown, EvasionShown = switched is { NoFigures: true } ? null : i.EvasionShown,
        EnergyShieldShown = switched is { NoFigures: true } ? null : i.EnergyShieldShown, Desecrated = i.Desecrated,
        Fractured = i.Fractured, Mirrored = i.Mirrored, RequiredLevel = switched?.RequiredLevel ?? i.RequiredLevel, RequiredStr = switched is null ? i.RequiredStr : 0,
        RequiredDex = switched is null ? i.RequiredDex : 0, RequiredInt = switched is null ? i.RequiredInt : 0,
        Socketed = sockets is { } kept && i.Socketed.Count > kept ? [.. i.Socketed.Take(kept)] : [.. i.Socketed], GrantedSkills = [.. i.GrantedSkills],
        BaseArt = switched?.BaseArt ?? i.BaseArt,
    };

    /// <summary>The most rune sockets an item of this class can be given on the page: RuneAdjust.SocketLimit (socket-limits; moved to the pricing in round 115).</summary>
    static int SocketLimit(TradeItem item, string? itemClass) => RuneAdjust.SocketLimit(item, itemClass);

    /// <summary>The Sockets figure's − and + (SocketLimit), under its number; nothing on an item that can have none.</summary>
    void AddSocketStepper(StackPanel cell, CheckEntry entry, string? itemClass)
    {
        var item = entry.Item;
        var most = SocketLimit(item, itemClass);
        if (most <= 0) return;
        var least = item.BoundSockets;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-5, 0, 0, 0) };
        foreach (var (mark, to, tip) in new[]
                 {
                     ("−", item.Sockets - 1, item.Sockets <= least ? (item.Sockets == 0 ? "It has no sockets." : "Its socket-bound augments' sockets cannot be taken off.") : "One socket fewer."),
                     ("+", item.Sockets + 1, item.Sockets >= most ? $"An item of this class is given at most {most} sockets here." : "One more rune socket: \"+ Add augments\" and the Greater Iron Rune figures count it, and \"Search again\" asks it."),
                 })
        {
            var button = SmallLineButton(entry, mark, tip);
            button.IsEnabled = !entry.Busy && to >= least && to <= most;
            ToolTipService.SetShowOnDisabled(button, true);
            var n = to;
            button.Click += (_, _) => SetSockets(entry, n);
            row.Children.Add(button);
        }
        cell.Children.Add(row);
        // Check runs only (TestMode): the stepper's state in the log, for the socket checks.
        if (TestMode)
            Log.Info($"Check run: sockets stepper on {entry.Title}: {item.Sockets} of at most {most} (class {itemClass} / {item.ItemClass}), bound {least}, busy {entry.Busy}; " +
                     string.Join(", ", row.Children.OfType<Button>().Select(b => $"{b.Content} {(b.IsEnabled ? "on" : "off")}")));
        // Check runs only (TestMode): what a click at the + button's middle would land on, once the page is laid out; POE2PT_SOCKET_PLUS=1 then presses it.
        if (TestMode && row.Children.OfType<Button>().LastOrDefault() is { } plusButton)
            plusButton.Loaded += (_, _) => _ = Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(2500);
                var blockers = new List<string>();
                for (DependencyObject? d = plusButton; d is not null; d = VisualTreeHelper.GetParent(d))
                    if (d is UIElement { IsHitTestVisible: false } || d is UIElement { IsEnabled: false } || d is UIElement { Opacity: < 0.5 })
                        blockers.Add($"{d.GetType().Name}{(d is FrameworkElement { Name.Length: > 0 } nf ? "#" + nf.Name : "")}(hit {((UIElement)d).IsHitTestVisible}, enabled {((UIElement)d).IsEnabled}, opacity {((UIElement)d).Opacity:0.##})");
                Log.Info($"Check run: the sockets + on {entry.Title}, 2.5 s after it showed: visible {plusButton.IsVisible}, busy {entry.Busy}; blocked by: {(blockers.Count == 0 ? "nothing" : string.Join(" < ", blockers))}");
                if (!plusButton.IsVisible) return;
                var at = plusButton.TranslatePoint(new Point(plusButton.ActualWidth / 2, plusButton.ActualHeight / 2), this);
                var hit = VisualTreeHelper.HitTest(this, at)?.VisualHit as DependencyObject;
                var lands = hit is not null && (ReferenceEquals(hit, plusButton) || (hit as Visual)?.IsDescendantOf(plusButton) == true);
                var chain = new List<string>();
                for (var d = hit; d is not null && chain.Count < 6; d = VisualTreeHelper.GetParent(d)) chain.Add(d.GetType().Name + (d is FrameworkElement { Name.Length: > 0 } fe ? "#" + fe.Name : ""));
                Log.Info($"Check run: a click at the sockets + ({at.X:0},{at.Y:0}, {plusButton.ActualWidth:0}x{plusButton.ActualHeight:0}) lands on {(lands ? "the + button" : "something else")}: {string.Join(" < ", chain)}; enabled {plusButton.IsEnabled}");
                if (Environment.GetEnvironmentVariable("POE2PT_SOCKET_PLUS") == "1" && lands && plusButton.IsEnabled)
                    plusButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            });
    }

    /// <summary>His socket count on the item (AddSocketStepper): the item copied with it, its prices of the item before until "Search again".</summary>
    void SetSockets(CheckEntry entry, int sockets)
    {
        if (entry.Busy || sockets == entry.Item.Sockets || sockets < 0) return;
        CommitTicks(entry);
        var was = entry.Item.Sockets;
        entry.Item = CopyItem(entry.Item, sockets: sockets);
        entry.OwnItem = true;
        Log.Info($"Price check, sockets changed: {entry.Title}: {was} -> {sockets}");
        // Check runs only (TestMode): what "Search again" would ask now, with the site's equipment filters (round 108: a socket he set is searched).
        if (TestMode && _e.Pricer.PlannedQuery(entry.Item, OptionsOf(entry) with { Pressed = true }) is var next)
            Log.Info($"Check run: after the sockets change, the next search ({next.Kind}) asks: {next.What} | equipment filters "
                     + (next.Query?["query"]?["filters"]?["equipment_filters"]?.ToJsonString() ?? "none"));
        MarkChanged(entry);
    }

    /// <summary>The item changed: its prices are of the item before until "Search again"; the list's row and the page are redrawn.</summary>
    void MarkChanged(CheckEntry entry)
    {
        FillMadeFigures(entry);
        FillCopiedFigures(entry); // round 119: a copied weapon's damage follows his changed lines
        entry.Dirty = true;
        entry.Show(_e.Format);
        if (CheckList.SelectedItem == entry) ShowCheck(entry);
    }

    /// <summary>
    /// Round 115b: a weapon made on New item gets its damage per second, physical and elemental, as a copy of it shows them - worked out from its base
    /// (the game's files) and its lines, as Path of Building works out a weapon (RuneAdjust.MadeWeapon) - when it is made and after every change to its
    /// lines (MarkChanged). Dillon 12-25 his time: "also i hand made anitem and dps phys dps and ele dps didnt get filled out can we makenit do that".
    /// CLAUDE-CHOICE(made-weapon-searched): the figures are the item's own, as a copy's are, so its DPS boxes start from them and its search asks them (at
    /// 90%, at the site's 20% quality) | IMPLIES: a weapon base made with no line is now searched at once by its base damage, as a copied white weapon of
    /// that base is, where before it waited "nothing notable" for a line; a number he types in a box still wins over the item's own.
    /// CLAUDE-CHOICE(made-armour-no-defences): armour's defences are not filled - the game files the app reads give no base armour, evasion or energy
    /// shield (as switch-base-figures) | IMPLIES: a made armour piece is still searched by its lines and the numbers he types in its boxes.
    /// A made unique is left as it is (it is priced as its unique), and so is one made from an "Any ..." tile (CheckEntry.MadeAny) until he switches it to a base.
    /// </summary>
    void FillMadeFigures(CheckEntry entry)
    {
        var item = entry.Item;
        if (!entry.Made || entry.MadeAny || item.Rarity == "Unique" || item.BaseType.Length == 0) return;
        if (RuneAdjust.MadeWeapon(item, WeaponOf(item.BaseType)) is not { } made) return;
        if (SameFigures(made, item)) return;
        entry.Item = CopyItem(item, made: made);
        Log.Info($"Price check, made weapon's damage: {entry.Title}: {made.Pdps?.ToString("0.#") ?? "-"} physical, {made.Edps?.ToString("0.#") ?? "-"} elemental, "
                 + $"{made.Dps?.ToString("0.#") ?? "-"} in all, {made.Aps:0.##} attacks a second");
    }

    /// <summary>A weapon base's numbers from the game's files (New item's list first), by its name; null for a base that is no weapon or not known.</summary>
    PoE2PriceTool.GameFiles.WeaponInfo? WeaponOf(string baseType) =>
        (_newItemBases ?? []).FirstOrDefault(b => b.Weapon is not null && b.Name.Equals(baseType, StringComparison.OrdinalIgnoreCase))?.Weapon
        ?? PoE2PriceTool.GameFiles.GameBasesSource.Get()?.Bases.FirstOrDefault(b => b.Weapon is not null && b.Name.Equals(baseType, StringComparison.OrdinalIgnoreCase))?.Weapon;

    /// <summary>True when worked-out weapon numbers are the item's own already (to the hundredth).</summary>
    static bool SameFigures((double? Dps, double? Pdps, double? Edps, double Aps) f, TradeItem item)
    {
        static bool Same(double? a, double? b) => a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 0.005;
        return Same(f.Dps, item.Dps) && Same(f.Pdps, item.Pdps) && Same(f.Edps, item.Edps) && Same(f.Aps, item.AttacksPerSecond);
    }

    /// <summary>"base" after Switch base, "lines" when a copied weapon's damage follows his changed lines, else null - FigureNumbers' caption.</summary>
    static string? WorkedOut(CheckEntry entry) => entry.SwitchedFrom is not null ? "base" : entry.DamageWorkedOut ? "lines" : null;

    /// <summary>
    /// Round 119: a copied weapon's damage per second, physical and elemental, and its attacks a second, worked out again after every change to its
    /// lines (MarkChanged), starting from the numbers its copy showed and the lines it had then (CheckEntry.LinesFrom; RuneAdjust.WeaponAfterLines).
    /// Dillon 12-28 00:08 UTC: "So that it properly reflects it with the stats, instead of just using the one that was copied."
    /// CLAUDE-CHOICE(copied-weapon-searched): the worked-out numbers become the item's own, as a made weapon's are (made-weapon-searched): the figures
    /// row, the DPS boxes' starting numbers and "Search again" use them | IMPLIES: an attack speed or damage line he changes moves the DPS the next
    /// search asks; a number he types in a box still wins; lines put back as copied give the copy's own numbers back.
    /// </summary>
    void FillCopiedFigures(CheckEntry entry)
    {
        var item = entry.Item;
        if (entry.Made || entry.LinesFrom is not { } from || from.AttacksPerSecond <= 0) return;
        if (RuneAdjust.WeaponAfterLines(from, item, WeaponOf(from.BaseType)) is not { } worked) return;
        entry.DamageWorkedOut = !SameFigures(worked, from);
        var now = entry.DamageWorkedOut ? worked : (from.Dps, from.Pdps, from.Edps, Aps: from.AttacksPerSecond);
        if (SameFigures(now, item)) return;
        entry.Item = CopyItem(item, made: now);
        Log.Info($"Price check, copied weapon's damage worked out from its changed lines: {entry.Title}: {now.Pdps?.ToString("0.##") ?? "-"} physical, "
                 + $"{now.Edps?.ToString("0.##") ?? "-"} elemental, {now.Dps?.ToString("0.##") ?? "-"} in all, {now.Aps:0.##} attacks a second "
                 + $"(copied: {from.Pdps?.ToString("0.##") ?? "-"} physical, {from.AttacksPerSecond:0.##} a second)");
    }

    /// <summary>01l's quiet mark at a row's end (✎, ✕): no pill, the muted colour.</summary>
    Button SmallLineButton(CheckEntry entry, string content, string tip) => new()
    {
        Content = content, ToolTip = tip, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(2, 0, 0, 0), FontSize = 12, MinHeight = 0, Height = 22,
        Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, IsEnabled = !entry.Busy,
    };

    /// <summary>A line's own buttons: ✎ (change its value) on any line with a number, ✕ (take it off) on a line he added and on the item's own affix
    /// lines (CanTakeOff); a line with a number also opens its editor on a click (OpenOnLineClick).</summary>
    List<Button> LineButtons(CheckEntry entry, ItemMod mod, FrameworkElement row)
    {
        var list = new List<Button>();
        Button Small(string content, string tip) => SmallLineButton(entry, content, tip);
        if (CanTakeOff(entry.Item, mod))
        {
            var remove = Small("✕", entry.FlatSwaps.TryGetValue(mod, out var swapped) ? $"Take this line off and put back the line it took the place of (\"{swapped.Line.Text}\")."
                : mod.ByYou ? "Remove this line you added."
                : "Take this line off the item, to put a different one in its place: its slot opens for \"+ Add\", and \"Search again\" prices the item without it. Ctrl+C the item again to have it back.");
            remove.Click += (_, _) => TakeOffLine(entry, mod);
            list.Add(remove);
        }
        // Round 135: ⇄ swaps a flat damage line for his "any one flat damage" line, in its place (FlatAnyPopup, SwapFlatAny).
        // CLAUDE-CHOICE(flat-swap-button): "⇄", a quiet mark as ✎ and ✕, just left of ✕ (between ✎ and ✕) | IMPLIES: the row's end reads ✎ ⇄ ✕ on a
        // flat damage line; no new row or section on the page.
        if (CanSwapFlat(entry.Item, mod))
        {
            var swap = Small("⇄", "Swap this line for any one flat damage line at its tier or better, in its place: choose Fire, Cold or Lightning, or those and "
                                  + "Physical. \"Search again\" then asks any one of them (count 1); ✕ on the new line puts this one back.");
            // Round 140 (Dillon 12-29 22:50 UTC: "It's not on the item."): the bare ⇄ in the muted colour was not seen at the row's end.
            // CLAUDE-CHOICE(flat-swap-label): "⇄ Any one", in the accent colour of the PSEUDO section's "Total" chips | IMPLIES: the row's end reads
            // ✎ ⇄ Any one ✕, wider by about 60 px on a flat damage line; its words wrap a little sooner.
            swap.Content = "⇄ Any one";
            swap.Foreground = CheckBrush("AccentIndigo");
            swap.Click += (_, _) => FlatAnyPopup(entry, swap, mod, mod.BestTier ?? ItemPricer.FlatAnyDefaultTier);
            list.Add(swap);
        }
        if (mod.Values.Count > 0)
        {
            // CLAUDE-CHOICE(pencil-kept): ✎ stays beside the line as a second way to open its editor (the page's head says "✎ edits a value",
            // MainWindow.PriceCheck.cs) | IMPLIES: two ways to open one editor; taking ✎ away is a change to this block and that head note.
            var edit = Small("✎", "Change this line's value; \"Search again\" then searches with yours.");
            edit.Click += (_, _) => OpenLineEditor(entry, mod, row);
            list.Add(edit);
            OpenOnLineClick(entry, mod, row);
        }
        return list;
    }

    /// <summary>The line editor open on the page (line-click-one-open), or one already gone with its page.</summary>
    FrameworkElement? _openLineEditor;

    /// <summary>The lines a click opens the editor under (OpenOnLineClick), for the check run's POE2PT_LINE_CLICK.</summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, ItemMod> _clickableLines = new();

    /// <summary>
    /// T40 (Dillon 12-07, of the price check: "This slider only is accessible when I press the edit button versus when I go to the crafting bases, this
    /// happens when I click the actual skill. I like that better, personally speaking. And I prefer that when I click the skill, the little bar shows
    /// up."): a click on a line with a number opens its editor (the box and the tier ladder, OpenLineEditor) under it, as a click on a crafting base's
    /// line opens its slider; a second click closes it. A click on the line's own controls (its star, its box, ✎, ✕) does only what they do.
    /// CLAUDE-CHOICE(line-click-whole-row): the whole row is the place to click (its text, its chip and the space between them), not the words alone |
    /// IMPLIES: a click anywhere on the row away from its controls opens or closes the editor.
    /// The click is a press and its release on the row (the round 15 check's F3): a release that did not start on it does nothing, and a double click is
    /// one click (its second press is let go).
    /// CLAUDE-CHOICE(line-click-one-open): one editor is open at a time, as on the Crafting bases page (his "I like that better" of its way) - opening
    /// another line's editor, by a click or by ✎, closes the open one (OpenLineEditor) | IMPLIES: a number typed in one editor and not Set is dropped when
    /// another line's editor opens.
    /// </summary>
    void OpenOnLineClick(CheckEntry entry, ItemMod mod, FrameworkElement row, Action? open = null)
    {
        _clickableLines.AddOrUpdate(row, mod);
        row.Cursor = System.Windows.Input.Cursors.Hand;
        // The row's empty space takes the click too (a Border with no background lets it through).
        if (row is Border { Background: null } holder) holder.Background = Brushes.Transparent;
        var pressed = false;
        row.MouseLeftButtonDown += (_, e) =>
        {
            // A double click's second press (ClickCount 2) is let go, so the double click opens or closes once.
            pressed = !e.Handled && e.ClickCount <= 1 && !OnLineControl(e.OriginalSource as DependencyObject, row);
        };
        row.MouseLeave += (_, _) => pressed = false;
        row.MouseLeftButtonUp += (_, e) =>
        {
            var wasPressed = pressed;
            pressed = false;
            if (!wasPressed || e.Handled || entry.Busy || OnLineControl(e.OriginalSource as DependencyObject, row)) return;
            e.Handled = true;
            if (row.Parent is Panel parent && parent.Children.IndexOf(row) is var at and >= 0 && at + 1 < parent.Children.Count
                && parent.Children[at + 1] is FrameworkElement { Tag: "line-editor" } opened)
            {
                CloseLineEditor(opened); // open already: the second click closes it, as Cancel does
                return;
            }
            if (open is not null) open(); // a total's own editor (round 56)
            else OpenLineEditor(entry, mod, row);
        };
    }

    /// <summary>True when a click's source is one of the row's own controls (a button, a tick box, a text box), not the line itself.</summary>
    static bool OnLineControl(DependencyObject? at, DependencyObject row)
    {
        for (; at != null && !ReferenceEquals(at, row); at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase) return true;
        return false;
    }

    /// <summary>
    /// A line's numbers, each in a box, between its words: "Adds [1] to [2] Cold damage to Attacks". Read gives the line with the boxes' numbers, or null
    /// when a box does not hold a number.
    /// `ladders` (round 13, Dillon 12-06 ~17:5x: "I'd love to have the ability to hand enter numbers, but then having the slider to the right of it";
    /// his pick USL3 and "there's not that much space for it"): the line's ladders (LineLadders) - then the editor is the app's value editor alone, the box
    /// and the tier ladder to its right, without the line's words (the line above says them): [box][ladder] (a two-number line one, on its average).
    /// CLAUDE-CHOICE(pencil-ladder-width): in the page's line editor the ladder takes the line's width less the box, Set and Cancel (`ladderWidth`), 140
    /// to 320 px | IMPLIES: on a narrow page a modifier of many tiers shows only the current tier's name under its ladder (segments under 24 px).
    /// </summary>
    (WrapPanel Panel, Func<string?> Read) NumberEditor(string text, List<LineLadder>? ladders = null, double ladderWidth = 300)
    {
        var panel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (ladders is { Count: > 0 })
        {
            var rows = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var editors = new List<(LineLadder Ladder, ValueEditor Editor)>();
            foreach (var ladder in ladders)
            {
                var editor = new ValueEditor(ladder.Tiers, ladder.Decimals, ladder.Value, ladderWidth: ladderWidth) { Margin = new Thickness(0, 2, 8, 2) };
                editors.Add((ladder, editor));
                if (ladder.Words != null) rows.Children.Add(new TextBlock { Text = ladder.Words, FontSize = 11, Foreground = Muted() });
                rows.Children.Add(editor);
            }
            panel.Children.Add(rows);
            string? ReadLadders()
            {
                var line = text;
                foreach (var (ladder, editor) in editors)
                {
                    if (!editor.Valid) return null;
                    if (Math.Abs(editor.Value - ladder.Value) > 1e-9) line = ladder.Write(line, editor.Value);
                }
                return line;
            }
            return (panel, ReadLadders);
        }
        var boxes = new List<TextBox>();
        var matches = EditNumber.Matches(text);
        var at = 0;
        TextBlock Words(string s) => new() { Text = s, Foreground = TextColour(), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        foreach (Match m in matches)
        {
            if (m.Index > at) panel.Children.Add(Words(text[at..m.Index]));
            var box = new TextBox { Style = (Style)FindResource("NumberBox"), Text = m.Value, Width = 58, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
            boxes.Add(box);
            panel.Children.Add(box);
            at = m.Index + m.Length;
        }
        if (at < text.Length) panel.Children.Add(Words(text[at..]));
        string? Read()
        {
            var sb = new StringBuilder();
            var from = 0;
            for (var i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                if (!double.TryParse(boxes[i].Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
                sb.Append(text, from, m.Index - from).Append(v.ToString("0.##", CultureInfo.InvariantCulture));
                from = m.Index + m.Length;
            }
            return sb.Append(text[from..]).ToString();
        }
        return (panel, new Func<string?>(Read));
    }

    /// <summary>
    /// The editor for one line's value, opened under it by a click on the line (OpenOnLineClick) or by ✎ (Dillon 12-06 03:26: "players should be able to set them").
    /// CLAUDE-CHOICE(edit-values): each number of the line has its own box (a two-number line, "Adds # to #", counts by their average, as the trade site
    /// does); "Set" changes the line on the item, and the next search asks for his value as it asks for any roll (the normalized price at 90% of it,
    /// the tier floor at the lowest roll of the tier his value falls in).
    /// </summary>
    void OpenLineEditor(CheckEntry entry, ItemMod mod, FrameworkElement row) =>
        // Round 13 (USL3): a line whose tiers are known gets the box and the tier ladder (ValueEditor) - [box][ladder][Set][Cancel]; a hybrid's line its
        // own tier alone (ApplyLineEdit keeps a hybrid's tiers).
        // CLAUDE-CHOICE(two-number-line-editors-differ): left as it is (the round 15 check's F6) - a two-number line ("Adds # to #") gets here one box and
        // ladder of its average when its tiers are known, one plain box per number when they are not (NumberEditor); the Crafting bases page's slider is
        // always one box (its tier floor's value, the average) | IMPLIES: a two-number line whose tiers are not known shows two boxes here and one there.
        // SUPERSEDED 12-11 by his "this should be a bar i think": such a line now gets one bar of its average too (two-number-bar-no-range, LineLadders).
        OpenValueEditor(row, width => NumberEditor(mod.Text, LineLadders(mod, [entry.Item.BaseType], JudgedItemLevel(entry), !RetiersByValue(entry.Item, mod)), width),
            text =>
            {
                ApplyLineEdit(entry, mod, text);
                return null;
            });

    /// <summary>The editor opened under a row: its numbers (`numbers`, given the ladder's width), Set (`apply`: null when done, else what to say beside it) and
    /// Cancel - a line's (OpenLineEditor) and a total's (OpenTotalEditor) alike.</summary>
    void OpenValueEditor(FrameworkElement row, Func<double, (WrapPanel Panel, Func<string?> Read)> numbers, Func<string, string?> apply)
    {
        // Under the line, in its own section's rows (or its cell, a compact line) - 01l's lines sit in section boxes, not on the page itself.
        if (row.Parent is not Panel parent) return;
        var d = parent.Children;
        var at = d.IndexOf(row);
        if (at < 0) return;
        if (at + 1 < d.Count && d[at + 1] is FrameworkElement { Tag: "line-editor" }) return; // already open
        // line-click-one-open (OpenOnLineClick): the editor open under another line closes first.
        if (_openLineEditor is { Parent: Panel })
        {
            CloseLineEditor(_openLineEditor);
            at = d.IndexOf(row);
            if (at < 0) return;
        }
        var (panel, read) = numbers(Math.Clamp(row.ActualWidth - 58 - 12 - 200, 140, 320));
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var set = new Button
        {
            Content = "Set", Style = (Style)FindResource("PrimaryButton"), Height = 26, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0),
        };
        var cancel = new Button { Content = "Cancel", Height = 26, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(6, 0, 0, 0) };
        var bar = new WrapPanel { Children = { panel, set, cancel, hint } };
        // A row of the line's section (or a block in its cell), under the line: the section's divider above it, a shade darker.
        var editor = new Border
        {
            Tag = "line-editor", Background = CheckBrush("CheckChipFill"), BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 6, 14, 6), Child = bar,
        };
        set.Click += (_, _) =>
        {
            if (read() is not { } text)
            {
                hint.Text = "Each box needs a number.";
                return;
            }
            if (apply(text) is { } problem) hint.Text = problem;
        };
        cancel.Click += (_, _) => CloseLineEditor(editor);
        // T166: the editor's key across draws, so Set (which draws the page again) folds it away under its line (line-gone-fold).
        Theme.Motion.SetRowKey(editor, "editor");
        d.Insert(at + 1, editor);
        _openLineEditor = editor;
        Theme.Motion.ExpandIn(editor); // UAN6: the space under the line grows and the editor fades in
    }

    /// <summary>
    /// The line editor closed by Cancel, a second click on its line, or another line's editor opening: it folds away as it opened (T166, his pick A:
    /// "every fold and editor closes as smoothly as it opens"; Theme.Motion.ExpandOut), then is taken out. At once in Performance mode.
    /// While it folds it is no longer the open editor (line-click-one-open), so a click on its line opens a new one.
    /// </summary>
    void CloseLineEditor(FrameworkElement editor)
    {
        if (ReferenceEquals(_openLineEditor, editor)) _openLineEditor = null;
        editor.Tag = "line-editor-closing";
        Theme.Motion.SetRowKey(editor, null); // a page drawn again while it folds does not fold it a second time
        Theme.Motion.ExpandOut(editor, () => (editor.Parent as Panel)?.Children.Remove(editor));
    }

    /// <summary>The number a line counts as (the average of its numbers, as the trade site filters it), or null.</summary>
    static double? NumberOf(string text) => new ItemMod { Text = text }.Value;

    /// <summary>True when a RePoE tier's range (read from its own text, so it is in the line's own units) holds the value.</summary>
    static bool Holds(ModTiers.Tier t, double value)
    {
        var lo = NumberOf(ModTiers.AtRoll(t.Text, true)) ?? t.Min;
        var hi = NumberOf(ModTiers.AtRoll(t.Text, false)) ?? t.Max;
        return value >= Math.Min(lo, hi) - 0.01 && value <= Math.Max(lo, hi) + 0.01;
    }

    /// <summary>A RePoE tier as the trade site names a line's tier: "S5", with its range at the lowest and highest roll of the line.</summary>
    static ModTier TierOf(ModTiers.Tier t, string side) =>
        new(t.Name, side + t.Number.ToString(CultureInfo.InvariantCulture), t.Number, side == "P", t.Level,
            NumberOf(ModTiers.AtRoll(t.Text, true)) ?? t.Min, NumberOf(ModTiers.AtRoll(t.Text, false)) ?? t.Max);

    /// <summary>True when the line is one of a hybrid's lines: another line of the item shares a tier's mod name and tier. A line of several mods (a merged
    /// line, MergedLineEdit) is not by that alone.</summary>
    static bool IsHybridLine(TradeItem item, ItemMod mod) =>
        mod.Tiers.Any(t => t.Name.Length > 0 && item.Mods.Any(o => o != mod && o.Tiers.Any(u => u.Name == t.Name && u.Tier == t.Tier)));

    /// <summary>
    /// The tiers of a changed line made of several mods (a copied line merged by "Merge identical lines", Dillon 12-06 06:50, or a listing's line the site
    /// merged). How the new value splits between its mods is not known, so no part is given a new tier.
    /// CLAUDE-CHOICE(merged-line-edit): its parts' tiers are kept - so whether it is notable is judged as before - while the new value is inside its parts'
    /// ranges added up; then its tier-floor search asks the parts' lowest rolls added up. Outside them, the parts keep their tier numbers but lose their
    /// ranges, so the tier-floor search asks 90% (similarPercent) of the new value, as for a line with no known range; "as is" and "normalized" ask the
    /// new value and 90% of it in both cases.
    /// </summary>
    (List<ModTier> Tiers, string How) MergedLineEdit(ItemMod old, double? value)
    {
        var tiers = old.Tiers.ToList();
        double? lo = tiers.All(t => t.Min is not null) ? tiers.Sum(t => t.Min!.Value) : null;
        double? hi = tiers.All(t => t.Max is not null) ? tiers.Sum(t => t.Max!.Value) : null;
        var parts = string.Join(" + ", tiers.Select(t => t.Number > 0 ? $"T{t.Number}" : "tier ?"));
        if (value is { } v && lo is { } low && hi is { } high && v >= Math.Min(low, high) - 0.01 && v <= Math.Max(low, high) + 0.01)
            return (tiers, $"changed by you: a line of {tiers.Count} mods ({parts}), still inside their ranges added up - its tier floor stays {low.ToString("0.##", CultureInfo.InvariantCulture)}");
        return (tiers.Select(t => t with { Min = null, Max = null }).ToList(),
            $"changed by you: a line of {tiers.Count} mods ({parts}) - outside their ranges added up, so its tier-floor search asks {_e.Settings.Pricing.SimilarPercent}% of the new value");
    }

    /// <summary>
    /// True when a changed line is given a new tier by its value (Retier) - and so its ladder offers every tier of its modifier (LineLadders): a line of
    /// one mod (one tier) that is an affix, an augment or a corruption, and not a hybrid's line. Any other line keeps its tiers, and its ladder offers its
    /// own tier alone.
    /// CLAUDE-CHOICE(retier-like-ladder): one rule for the ladder and the chip (the round 13 check's F2) - an augment's or a corruption's line moved into
    /// another tier's range takes that tier as an affix's does | IMPLIES: a rune line moved from T3's range to T1's reads T1 on its chip, the ladder
    /// lighting T1 too.
    /// A unique's own line never does (Dillon 12-11 01:21 UTC: "uniques are a bit broken after pressing search again" - his Atziri's Contempt's
    /// "120% increased Physical Damage" took a rare's T4 and its T8-T1 ladder by RePoE's table, and "Adds 2 to 412 Lightning Damage" lost its range,
    /// so two boxes, "this should be a bar i think"): it keeps its unique range, so its ladder is that range's one bar (LineLadders, T77).
    /// </summary>
    static bool RetiersByValue(TradeItem item, ItemMod mod) =>
        mod.Tiers.Count == 1 && (IsAffixLine(mod) || mod.Kind is "rune" or "enchant") && !IsHybridLine(item, mod)
        && !(item.Rarity == "Unique" && IsAffixLine(mod) && !mod.ByYou);

    /// <summary>
    /// The tier of a changed line, by its new value. CLAUDE-CHOICE(edit-retier): a value still inside the line's own tier keeps that tier; else the
    /// tier whose range holds it in the same modifier family its ladder is drawn from (TierFamilyFor: the game's files first, else RePoE's - the round
    /// 13 check's F3, so an Essence or Desecrated line keeps its own family's tiers), the worse when two do (as ModTiers.TierForValue does), its side's
    /// letter kept; a line no family is found for, by RePoE's table as before (its side's affixes, or its stat alone when its side is not known); a value
    /// no tier holds is "tier ?" (its floor then 90% of the value). A hybrid's line keeps its tiers (RetiersByValue).
    /// </summary>
    (List<ModTier> Tiers, string How) Retier(TradeItem item, ItemMod old, double value)
    {
        var t0 = old.Tiers[0];
        if (t0 is { Number: > 0, Min: { } lo, Max: { } hi } && value >= Math.Min(lo, hi) - 0.01 && value <= Math.Max(lo, hi) + 0.01)
            return (new List<ModTier> { t0 }, $"changed by you: still in its tier T{t0.Number}");
        var side = SideOf(old);
        if (TierFamilyFor(old, [item.BaseType]) is var (family, li, _))
        {
            // The ladder's own family: the worse tier when two hold the value (the higher number).
            var negated = family.Lines[li].Negated; // reduced-as-site-increased: its value is below 0, as its tiers are read
            if (family.Tiers.Where(t => li < t.Lines.Count && LineHolds(t, li, value, negated)).MaxBy(t => t.Number) is { } held)
                return (new List<ModTier> { LineTier(held, li, side, negated) }, $"changed by you: T{held.Number} by its value, in its modifier's ranges");
            return (new List<ModTier> { t0 with { Number = 0, Tier = side + "0", Min = null, Max = null } }, "changed by you: no tier's range holds the value");
        }
        var tags = _e.Names.Tags(item.BaseType);
        if (IsAffixLine(old) && _e.ModTiers is { } table && tags != null && old.StatId != null)
        {
            if (side.Length > 0)
            {
                var affix = table.AffixesFor(tags, item.BaseType, side == "P" ? "prefix" : "suffix").FirstOrDefault(a => a.StatKey == old.StatKey);
                if (affix?.Tiers.Where(x => Holds(x, value)).MaxBy(x => x.Number) is { } t)
                    return (new List<ModTier> { TierOf(t, side) }, $"changed by you: T{t.Number} by its value, in RePoE's ranges");
            }
            else if (table.TierForValue(tags, item.BaseType, old.StatKey, value) is { } n && table.TierNumbered(tags, item.BaseType, old.StatKey, n) is { } known)
                return (new List<ModTier> { t0 with { Number = n, Tier = n.ToString(CultureInfo.InvariantCulture), Level = known.Level, Min = known.Min, Max = known.Max } },
                    $"changed by you: T{n} by its value, in RePoE's ranges");
        }
        return (new List<ModTier> { t0 with { Number = 0, Tier = side + "0", Min = null, Max = null } }, "changed by you: no tier's range holds the value");
    }

    /// <summary>
    /// His new value for a line: the line is replaced on the item (an ItemMod's text is fixed once made) with its kind, stat and side kept, its tier found
    /// again by its value, and marked "changed by you" with its text before, for the page and the record of the check.
    /// </summary>
    void ApplyLineEdit(CheckEntry entry, ItemMod old, string text)
    {
        if (entry.Busy) return;
        if (text == old.Text)
        {
            ShowCheck(entry);
            return;
        }
        CommitTicks(entry);
        EnsureOwnItem(entry);
        var item = entry.Item;
        var i = item.Mods.IndexOf(old);
        if (i < 0) return;
        var tiers = old.Tiers.ToList();
        var how = "changed by you";
        if (IsAffixLine(old) && old.Tiers.Count > 1)
            (tiers, how) = MergedLineEdit(old, NumberOf(text));
        else if (RetiersByValue(item, old) && NumberOf(text) is { } value)
            (tiers, how) = Retier(item, old, value);
        else if (IsHybridLine(item, old)) how = "changed by you: a hybrid's line keeps its tiers";
        var mod = new ItemMod { Kind = old.Kind, Text = text, StatId = old.StatId, Tiers = tiers, ByYou = old.ByYou, Cultivated = old.Cultivated };
        item.Mods[i] = mod;
        // The text before his first change stays the one recorded; set back to it, the line is no longer "changed".
        var before = entry.ChangedFrom.Remove(old, out var was) ? was : old.Text;
        if (!mod.ByYou && before != text) entry.ChangedFrom[mod] = before;
        entry.TierFrom.Remove(old);
        entry.TierFrom[mod] = how;
        Log.Info($"Price check, line changed: {entry.Title}: \"{old.Text}\" -> \"{text}\" ({how})");
        MarkChanged(entry);
    }

    /// <summary>
    /// Lines with a ✕: one he added, and the item's own affix lines. Dillon 12-21 08:35 UTC: "if it has full mods, there's no option to like add another
    /// prefix. But really what I want to do is like remove one that's on there and add a different one instead ... I don't really want to introduce like
    /// more bloat to it visually. My thought is maybe just to introduce like an X button somewhere ... I guess if we have space beside the pencil works.
    /// I think that's probably best."
    /// CLAUDE-CHOICE(own-line-x): the item's own explicit, fractured, desecrated and crafted lines get the ✕; on a unique only its cultivated lines do (its
    /// fixed lines cannot be changed - unticking one leaves it out of the search, as before); implicits, its own runes, corruptions and the pseudo lines get
    /// none | IMPLIES: a unique's cultivated line can be swapped for another through "+ Add cultivated modifiers".
    /// Round 131, fractured lines too: Dillon 12-29 05:27 UTC, with a picture of a fractured "+2 to Level of all Melee Skills" with no ✕: "I can't remove
    /// this +2 mealy mod. I don't understand why." (the 12-21 choice left fractured lines out because no orb takes one off in the game; the price check
    /// is his "what if", so his line comes off as any other).
    /// </summary>
    static bool CanTakeOff(TradeItem item, ItemMod mod) =>
        mod.ByYou || (item.Rarity == "Unique" ? mod.Cultivated : mod.Kind is "explicit" or "fractured" or "desecrated" or "crafted");

    /// <summary>A line's ✕: a line he added comes off as before (RemoveAddedLine), one of the item's own as RemoveOwnLine.</summary>
    void TakeOffLine(CheckEntry entry, ItemMod mod)
    {
        if (entry.FlatSwaps.ContainsKey(mod)) PutBackFlatSwap(entry, mod); // round 135 (flat-swap-undo)
        else if (mod.ByYou) RemoveAddedLine(entry, mod);
        else RemoveOwnLine(entry, mod);
    }

    /// <summary>
    /// One of the item's own lines taken off (own-line-x): out of the item's lines and out of Parts at the same place (CopiedMods and MergedAt read
    /// them by index), its tick, exact mark, change and tier record with it; its text kept in TakenOff for the record.
    /// CLAUDE-CHOICE(own-line-x-no-undo): no undo button - Ctrl+C in the game brings the item back whole | IMPLIES: one more line on the page is not added.
    /// </summary>
    void RemoveOwnLine(CheckEntry entry, ItemMod mod)
    {
        if (entry.Busy) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        var i = entry.Item.Mods.IndexOf(mod);
        if (i < 0) return;
        // Round 140: a flat damage line of the base's family keeps its tier for the "+ Any one flat damage" buttons (FlatButtonTier), so the line put in
        // the slot it opens asks that line's tier. Read before the line goes (the family is worked out from the item).
        var flatTier = mod.StatId != null && mod.BestTier is { } takenTier && FlatFamilyKeys(entry.Item)?.Contains(mod.StatKey) == true ? takenTier : (int?)null;
        entry.Item.Mods.RemoveAt(i);
        if (i < entry.Parts.Count) entry.Parts.RemoveAt(i);
        var tickKey = NotableMatcher.TickKey(mod);
        if (!entry.Item.Mods.Any(m => m.StatId != null && NotableMatcher.TickKey(m) == tickKey))
        {
            entry.Added.Remove(tickKey);
            entry.Removed.Remove(tickKey);
            entry.Exact.Remove(tickKey);
        }
        entry.TakenOff.Add(entry.ChangedFrom.Remove(mod, out var was) ? was : mod.Text);
        entry.TierFrom.Remove(mod);
        if (flatTier != null) entry.FlatTakenOffTier = flatTier;
        Log.Info($"Price check, own line taken off: {entry.Title}: \"{mod.Text}\"");
        MarkChanged(entry);
    }

    /// <summary>A line he added, taken off the item again; its tick goes with it unless another line has the same stat.</summary>
    void RemoveAddedLine(CheckEntry entry, ItemMod mod)
    {
        if (entry.Busy) return;
        CommitTicks(entry);
        if (!entry.Item.Mods.Remove(mod)) return;
        var tickKey = NotableMatcher.TickKey(mod);
        if (!entry.Item.Mods.Any(m => m.StatId != null && NotableMatcher.TickKey(m) == tickKey))
        {
            entry.Added.Remove(tickKey);
            entry.Removed.Remove(tickKey);
            entry.Exact.Remove(tickKey);
        }
        entry.TierFrom.Remove(mod);
        // His last corruption taken off an item his corruption made corrupted: it is uncorrupted again.
        if (entry.CorruptedByYou && !entry.Item.Mods.Any(m => m.ByYou && m.Kind == "enchant"))
        {
            entry.Item = CopyItem(entry.Item, corrupted: false);
            entry.CorruptedByYou = false;
        }
        Log.Info($"Price check, added line removed: {entry.Title}: \"{mod.Text}\"");
        MarkChanged(entry);
    }

    /// <summary>An affix he chose, added to the item as a line "added by you", ticked so "Search again" searches it (whatever its tier).</summary>
    void AddAffixLine(CheckEntry entry, ItemMod mod, int tier)
    {
        if (entry.Busy) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        entry.Item.Mods.Add(mod);
        entry.Added.Add(mod.StatKey);
        entry.Removed.Remove(mod.StatKey);
        entry.TierFrom[mod] = tier > 0 ? $"added by you: T{tier}" : "added by you: no tier's range holds the value";
        Log.Info($"Price check, line added: {entry.Title}: \"{mod.Text}\" (T{tier})");
        MarkChanged(entry);
    }

    // ---- The affix picker ----

    /// <summary>A dialog window in the app's colours, over the main window.</summary>
    Window Dialog(string title, double width, double height)
    {
        var win = new Window
        {
            Owner = this, Title = title, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)FindResource("Bg"), Foreground = TextColour(),
        };
        WatchDialogForShots(win); // check runs only (MainWindow.Shot.cs)
        KeepCheckDialogOffScreen(win); // check runs only (MainWindow.CheckDialogs.cs)
        DialogChrome(win); // TM19: no white title bar, rounded corners, moved by its top (MainWindow.Chrome.cs)
        Theme.Motion.PopIn(win); // UAN2: opens with a fade and a grow from 97%, closes with a quicker fade (Theme/Motion.cs)
        return win;
    }

    ListBox DialogList() => new()
    {
        Background = (Brush)FindResource("Panel"), Foreground = TextColour(), BorderBrush = (Brush)FindResource("Line"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };

    /// <summary>
    /// The price check's "+ add a prefix", "+ add a suffix" (an empty slot) and "+ add a search term" (generation "pseudo": the trade site's totals only):
    /// the shared affix picker (MainWindow.AffixPicker.cs) in Values mode - every modifier this base can roll on that side, hybrids and desecrated ones
    /// too, in his categories; a tier's lines start at its lowest roll in number boxes; a hybrid adds its lines together (one slot); a total adds a line
    /// "at least" a number. A stat the item already has is not offered (CLAUDE-CHOICE(picker-had-hybrid)). Dillon 12-06 03:26: "what if it also had 30%
    /// fire res, and I can set that sort of thing"; 12-06 05:09: "the hybrid mods need to be here on the result".
    /// The picker stays open on the item (10e, Dillon 12-06 09:46: "really what I need to be able to do in this menu is just add the thing that I'm
    /// looking for. And then I add another one"): each + Add puts its lines on the item at once, its switch changes the side, Done closes it.
    /// Round 13 (TM1, Dillon 12-06 16:48: "if I wanted to select higher, like I could click it and then I get a little slider to increase it"): a line
    /// clicked on the picker's left opens its sliders (CheckTarget, MainWindow.PickerTarget.cs); the number boxes at its foot are gone.
    /// </summary>
    void OpenAffixPicker(CheckEntry entry, string generation)
    {
        var item = entry.Item;
        // The picker reads what the item has itself (OnItemLines, again after every add or ✕), so the crafting page's two "had" tests are not used here;
        // each + Add puts its lines on the item at once, and the picker returns nothing (review A-F8).
        ShowAffixPicker(AffixPickMode.Values, item.BaseType, [item.BaseType], generation, JudgedItemLevel(entry), _ => false,
            _ => false, null, out var why, CheckTarget(entry));
        if (why != null) Log.Warn($"Price check, affix picker not opened: {why}");
    }

    // ---- New item (Dillon 12-06 03:27: "doing like new item on price check and then just giving you the button to open it as like a live search might
    // also work. That we don't have to have two different menus that do the live search.") ----

    /// <summary>
    /// "New item": a base type (a searchable list of RePoE's equipment bases), a rarity and an item level, then an empty item at the top of the checks
    /// list; he adds its affixes in its empty slots and prices it with "Search again", and "Go live" on its price makes it a live search.
    /// CLAUDE-CHOICE(new-item-defaults): rare, until he changes it in the dialog. The item level starts at Settings' "the item level a New item starts
    /// with" (pricing.newItemLevel, 79 - Dillon 12-06 05:09: "Can you make that a setting, what item level default is?"), its box to the right of a tick.
    /// CLAUDE-CHOICE(item-level-unticked-start): the tick starts unticked, the level box grayed - his "maybe it's grayed out, and then if you check the
    /// checkbox, it even checks item level" (12-06 05:09); unticked, the item level plays no part in its searches or tier judging. The list shows each
    /// base's required level (RePoE's requirements.level; his "it should say that required level blank").
    /// CLAUDE-CHOICE(new-item-no-figures): the item has no damage, defences, sockets, quality or implicit lines (only its affixes are his to set), so its
    /// searches compare its affixes alone, and its listings are measured on its lines alone.
    /// THE LOOK (approved 12-06, design/mockups/09_new_item.png): the bases that match the search as tiles with their art from the game's files, the picked
    /// one ringed; the picked base on the right - its picture, rarity, item level, what it will start as - and Make it.
    /// Round 14 (Dillon 12-07 06:2x UTC, T31 / T32): "the price check does not support searching for uniques when it should support searching for
    /// uniques" / "the first thing you're going to say is you're going to say, I'm looking for a chess piece. And then the second menu, it says, so maybe
    /// we have like 2 lines of that top thing, where the second menu is like asking you what the attributes on it are to help narrow it down. So like you
    /// select, like, am I looking for like armor, weapon, offhand, like all of those kind of categories. And then we probably need a setting too, or like
    /// some quick menus for like helmet, gloves, boots, body armor, all of that. And then weapon needs to then have the different weapon types." - over
    /// the tiles, line 1 the kind and its quick picks (NewItemChoice.Kinds), line 2 the attributes where they apply; the uniques in the list after the
    /// bases (NewItemChoice.Uniques), marked, and a unique picked is made as a copied unique reads and priced as that unique at once.
    /// </summary>
    async void NewItem_Click(object sender, RoutedEventArgs args) => await PickBaseAsync(null);

    /// <summary>
    /// New item's window (09). With `switching` it is Switch base's (round 101, MainWindow.SwitchBase.cs; Dillon 12-21 21:12 UTC: "There needs to be a
    /// way to switch bases as well."): the same window on the item's own type alone, its base ringed, no uniques, no "Any" tile, no rarity or item level
    /// (the item keeps its own); "Switch to it" puts the picked base on the item.
    /// CLAUDE-CHOICE(switch-base-window): New item's window, not a new one - its search, its tiles with their pictures and icons, its attributes row
    /// for armour - with the kinds and types rows hidden, as the type is the item's | IMPLIES: a ring is switched only to another ring; a Strength
    /// helmet can be switched to an Intelligence one (the attributes row picks them).
    /// </summary>
    async Task PickBaseAsync(CheckEntry? switching)
    {
        if (_e.Stats is null || _e.Names is null) return; // still starting
        var switchClass = switching is null ? null : _e.ClassOf(switching.Item);
        if (switching is not null && switchClass is null)
        {
            Log.Warn($"Switch base: the type of {switching.Title} is not known, so no bases are offered.");
            return;
        }
        // T37: and the Other kind's bases (jewels, flasks, charms, relics - NewItemChoice.OtherClasses), which the equipment list does not hold.
        // new-item-bases-1.0 (Dillon 12-11 15:51 UTC: "also seems like were missing daggers?"): the game files' bases, RePoE's without them.
        // CLAUDE-CHOICE(new-item-bases-read-again): read again while no base has its weapon numbers (the app's first minute after an update, before the
        // game data is rebuilt) | IMPLIES: the damage and the icons show at the next New item, with no restart.
        try
        {
            if (_newItemBases is null || !_newItemBases.Any(b => b.Weapon is not null))
                _newItemBases = [.. await Task.Run(() => EquipmentBases.LoadGame()), .. await Task.Run(NewItemChoice.OtherBases)];
        }
        catch (Exception ex)
        {
            Log.Error("new item, base list", ex.Message, ex);
            _newItemBases = [];
        }
        // T31: the uniques on the classes New item offers, from data/game/uniques.json (the Compendium's Uniques page's file), read off the window's thread.
        // CLAUDE-CHOICE(new-item-uniques-read-once): kept for the run once read with any in it (as the base list is); read again at the next New item while
        // there were none (the file not built yet), and (N6) when the site's item list the app holds is not the one they were built with (it arrived or
        // was read again since) | IMPLIES: a uniques.json rebuilt while the app runs reaches New item at the app's next start; Prism Guardian moves to the
        // site's bases at the first New item after the item list arrives.
        if (_newItemUniques is not { Count: > 0 } || !ReferenceEquals(_newItemUniquesList, _e.TradeItems))
        {
            var forBases = _newItemBases;
            var tradeList = _e.TradeItems; // F1: each unique on every base the site's item list holds it on (new-item-unique-each-base)
            _newItemUniquesList = tradeList;
            try { _newItemUniques = await Task.Run(() => NewItemChoice.Uniques(NewItemChoice.ReadUniques(), forBases, tradeList)); }
            catch (Exception ex)
            {
                Log.Error("new item, uniques", ex.Message, ex);
                _newItemUniques = [];
            }
        }
        var uniques = _newItemUniques;
        var allBases = _newItemBases;
        var weaponMarks = WeaponMarks.Of(allBases); // the three icons (Dillon 12-12 21:48 UTC), each base judged against its own class
        var baseChoices = new Dictionary<EquipmentBases.Base, NewItemChoice.Choice>();
        foreach (var b in allBases) baseChoices.TryAdd(b, NewItemChoice.Of(b));
        // TM4 (Dillon 12-06 16:48: "if we get favorites to this too, so they appear at the top, but otherwise appears in alphabetical order" / "for a like
        // jewelry specifically, I think it's better if it's alphabetical" / "Like weapons too, you'd want like the highest required level ones first"):
        // BaseChoice.Order - favourites first, jewellery A-Z, the rest by required level, highest first; "[DNT" bases never offered. Fill orders again, so
        // a star clicked here counts at the next search typed. Then the uniques A-Z (new-item-uniques-after-bases).
        // CLAUDE-CHOICE(new-item-star-reorders-on-search): a star clicked moves its base only when the list is filled again (the search changed, or New
        // item opened again) | IMPLIES: the tiles do not jump under the mouse.
        List<NewItemChoice.Choice> AllChoices() => NewItemChoice.ListOf(BaseChoice.Order(allBases), uniques, b => baseChoices[b]);
        var choices = AllChoices();
        NewItemChoice.Index(choices); // F4: the compound names' later parts (new-item-search-compounds), once, before the first search
        Brush Res(string key) => (Brush)FindResource(key);
        // A class as the game names it: the quick pick's singular ("Charm" for RePoE's UtilityFlask), else the crafting page's words.
        static string ClassWords(string cls) => NewItemChoice.PickOf(cls)?.One ?? CraftClassName(cls);

        // CLAUDE-CHOICE(new-item-size): the mock-up's 1320 x 880, smaller when the screen's work area is | IMPLIES: on a small screen fewer tiles show.
        var area = SystemParameters.WorkArea;
        var win = Dialog(switching is null ? "New item" : "Switch base", Math.Min(1320, area.Width - 40), Math.Min(880, area.Height - 40));
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        win.Content = root;

        // The header: the + badge, "New item", what it makes, the close button (09).
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var close = new Button { Content = "", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Close: nothing is made" };
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var badge = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(999), Background = Res("Glass"), BorderBrush = Res("Outline"), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0), Child = new TextBlock { Text = switching is null ? "+" : "⇄", FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        DockPanel.SetDock(badge, Dock.Left);
        head.Children.Add(badge);
        var headline = new TextBlock { Text = switching is null ? "New item" : "Switch base", Style = (Style)FindResource("Headline"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(headline, Dock.Left);
        head.Children.Add(headline);
        head.Children.Add(new TextBlock
        {
            Text = switching is null ? "A base starts with no affixes: add them in its empty slots, then search again. A unique is priced as that unique at once."
                : $"Another base for {switching.Title}: its modifiers stay, its implicit becomes the new base's. Then search again.", FontSize = 13,
            Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        });
        root.Children.Add(head);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        // ---- LEFT: the search, how many match, the kind row, the attributes row, and the bases and uniques as tiles.
        var left = new DockPanel();
        body.Children.Add(new Border { Style = (Style)FindResource("Section"), Child = left });
        var search = new TextBox { MinHeight = 40, Padding = new Thickness(38, 7, 14, 7) };
        var count = new TextBlock { FontSize = 13, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        // CLAUDE-CHOICE(new-item-search-words): the empty search box says "Search the bases and uniques" (the mock-up shows it with "spear" typed) |
        // IMPLIES: none.
        var searchWords = new TextBlock
        {
            Text = switching is null ? "Search the bases and uniques: a name, a base or a class" : "Search the bases", Foreground = Res("OnSurfaceFaint"), FontSize = 14, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(39, 0, 0, 0),
        };
        var searchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(count, Dock.Right);
        searchRow.Children.Add(count);
        searchRow.Children.Add(new Grid
        {
            Children =
            {
                search,
                new TextBlock
                {
                    Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, Foreground = Muted(), IsHitTestVisible = false,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
                },
                searchWords,
            },
        });
        DockPanel.SetDock(searchRow, Dock.Top);
        left.Children.Add(searchRow);
        var listNote = new TextBlock
        {
            Text = switching is not null && choices.Count > 0 ? $"The bases of its type, {switching.Item.BaseType} ringed. A click picks; a double click switches at once."
                : choices.Count > 0
                ? "Favourites (★) first; rings, amulets and belts A-Z, the rest highest required level first. Unique lists the uniques (a unique's name typed finds it too); Runeforged lists the Runeforged and Runemastered ones, hidden otherwise. A click picks; a double click makes it at once."
                : "RePoE's base list is not in the data folder yet (the app downloads it at start) - try again in a moment.",
            FontSize = 11, Foreground = choices.Count > 0 ? Res("OnSurfaceFaint") : VerdictRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 10),
        };
        DockPanel.SetDock(listNote, Dock.Top);
        left.Children.Add(listNote);
        // T37 (Dillon 12-07 06:5x UTC: "you'd have weapons, offhands, jewelry, armor, other ... And then below that, like under weapons is like all the
        // different weapon types ... For jewelry, you'd select like rings, amulet, or belt ... a unique option so you can like filter for the uniques ... So
        // if I wanted to get to like a unique spear, I'd go like weapon, spear, unique. Like maybe it can just be a checkbox or something like that. Like
        // maybe not a checkbox specifically, but like a button that says unique, so it matches our style." / "the way that we build crafting bases, like
        // from a menu perspective, is basically kind of what I'm describing"): row 1 the kinds as the crafting builder's category tiles, row 2 the picked
        // kind's classes as its class pills and the Unique button at the row's end, row 3 the attributes once an armour slot or Shields is picked.
        // CLAUDE-CHOICE(new-item-kind-row): the builder's look (ChoiceLook.Category tiles side by side in equal widths, ChoiceLook.Class pills) and, as
        // the builder has, no "All" chip; nothing is picked at the start and the list shows every base, searchable; unlike the builder, a kind tile or a
        // class pill clicked again lets go of it (back to every kind, or the whole kind) | IMPLIES: the dialog opens as before; another kind lets go of
        // the class picked; a search typed narrows within what is picked and stays when a kind is picked.
        // Switch base: the item's type picked, and the kinds and types rows hidden (switch-base-window).
        var switchPick = switchClass is null ? default
            : NewItemChoice.Kinds.SelectMany(k => k.Picks.Select(p => (Kind: k, Pick: p))).FirstOrDefault(x => x.Pick.ItemClass.Equals(switchClass, StringComparison.OrdinalIgnoreCase));
        NewItemChoice.Kind? chosenKind = switchPick.Kind;
        NewItemChoice.QuickPick? chosenPick = switchPick.Pick;
        var uniquesOnly = false;
        // T63: the Runeforged button (NewItemChoice.Filter's runeforged).
        // CLAUDE-CHOICE(new-item-runeforged-not-kept): off each time New item opens, as Unique is; nothing is saved | IMPLIES: no setting file changes;
        // a restart, or the next New item, starts without the Runeforged bases.
        var runeforgedOnly = false;
        var kindTiles = new System.Windows.Controls.Primitives.UniformGrid
        {
            Columns = NewItemChoice.Kinds.Count, Margin = new Thickness(-3, 0, -3, 0),
            ToolTip = "What you are looking for - then its type below, and Unique for its uniques.",
        };
        DockPanel.SetDock(kindTiles, Dock.Top);
        left.Children.Add(kindTiles);
        var pickRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
        DockPanel.SetDock(pickRow, Dock.Top);
        left.Children.Add(pickRow);
        if (switching is not null)
        {
            kindTiles.Visibility = Visibility.Collapsed;
            pickRow.Visibility = Visibility.Collapsed;
        }
        // TM5 (16:48: "for armor ... select like the base, like int dex, strength sort of thing ... is a freebooter cap index or is it which?"), T37 row 3
        // ("once you select one of those armor slots, you also select like the like strength, int, dex"): the attributes' choice, in a segmented pill.
        // CLAUDE-CHOICE(new-item-attributes): All (as the builder's attribute choice has), then the groups (Str, Dex, Int and the pairs) the picked
        // class's bases have; a choice shows only those bases of exactly those attributes, as the crafting page's choice does, and the uniques on them.
        // CLAUDE-CHOICE(new-item-attributes-where): the row shows only once an armour slot or Shields is picked (the classes of AttributeClasses); with a
        // kind alone, another class or nothing picked it is hidden and its choice let go | IMPLIES: a Dex/Int helmet is found by Armour, Helmets, Dex/Int;
        // the Armour kind alone has no attributes row.
        // CLAUDE-CHOICE(switch-base-same-attributes): Switch base on armour or a shield opens on the item's own attributes (a Str plate on Str), as its
        // armour, evasion and energy shield lines roll on those bases | IMPLIES: a Str/Int body armour is one click away (All, or Str/Int), not in the
        // first list; a ring or a weapon has no attributes row, as on New item.
        BaseAttributes? chosenAttributes = switching is not null && switchClass is not null && AttributeClasses.Contains(switchClass)
                                           && BaseChoice.AttributesOf(switching.Item.BaseType) is var own && own != BaseAttributes.None ? own : null;
        var attributeRow = new StackPanel { Orientation = Orientation.Horizontal };
        var attributePill = new Border
        {
            Background = Res("Glass"), BorderBrush = Res("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10), Child = attributeRow,
            ToolTip = "Armour by its attributes: the bases of exactly these (Dex is the pure Dexterity bases, Dex/Int the hybrids).",
        };
        DockPanel.SetDock(attributePill, Dock.Top);
        left.Children.Add(attributePill);
        var markLegend = WeaponMarkLegend(); // what the weapon tiles' icons mean; shown while a weapon base is listed (Fill)
        DockPanel.SetDock(markLegend, Dock.Top);
        left.Children.Add(markLegend);
        // The tiles: six to a row (09), the picked one ringed. Review A-F2 (12-06: 1,641 bases, every tile built and kept): the list holds rows of six,
        // and only the rows in view (and the panel's small cache around them) are built; a row scrolled away is dropped with its pictures.
        // CLAUDE-CHOICE(new-item-rows-virtual): a virtualizing list of rows (NewItemTileRow), each row built when it comes into view and thrown away when
        // it leaves; a tile asks for its picture a moment after it is shown (120 ms, so a fast scroll does not queue every tile it passes) and lets it
        // go when it leaves | IMPLIES: a tile scrolled back into view asks for its picture again (from the art reader's cache when it still has it); the
        // tiles are clicked, not reached with the arrow keys.
        var tiles = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ScrollViewer.SetHorizontalScrollBarVisibility(tiles, ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(tiles, true);
        VirtualizingPanel.SetIsVirtualizing(tiles, true);
        VirtualizingPanel.SetVirtualizationMode(tiles, VirtualizationMode.Standard);
        VirtualizingPanel.SetScrollUnit(tiles, ScrollUnit.Pixel);
        var rowStyle = new Style(typeof(ListBoxItem));
        rowStyle.Setters.Add(new Setter(TemplateProperty, BareItem()));
        rowStyle.Setters.Add(new Setter(FocusableProperty, false));
        rowStyle.Setters.Add(new Setter(MarginProperty, new Thickness(0)));
        rowStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
        tiles.ItemContainerStyle = rowStyle;
        var rowView = new FrameworkElementFactory(typeof(ContentPresenter));
        rowView.SetBinding(ContentPresenter.ContentProperty, new System.Windows.Data.Binding(nameof(NewItemTileRow.View)));
        tiles.ItemTemplate = new DataTemplate { VisualTree = rowView };
        left.Children.Add(tiles);
        // What is picked, and what Make it took (declared before any handler that reads them).
        NewItemChoice.Choice? pickedBase = null;
        NewItemChoice.Choice? chosen = null;
        var chosenLevel = Math.Clamp(_e.Settings.Pricing.NewItemLevel, 1, 100);
        var chosenTicked = false;

        // ---- RIGHT: the picked base, its rarity and item level, what it will start as, Cancel and Make it.
        var right = new DockPanel();
        body.Children.Add(new Border { Style = (Style)FindResource("Section"), Margin = new Thickness(16, 0, 0, 0), Child = right });
        Grid.SetColumn((UIElement)body.Children[1], 1);
        var make = new Button { Content = switching is null ? "Make it" : "Switch to it", Style = (Style)FindResource("PrimaryButton"), IsEnabled = false, MinHeight = 44, Margin = new Thickness(4, 0, 0, 0) };
        var cancel = new Button { Content = "Cancel", MinHeight = 44, Margin = new Thickness(0, 0, 4, 0), IsCancel = true };
        cancel.Click += (_, _) => win.Close();
        var buttonRow = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Children = { cancel, make } };
        DockPanel.SetDock(buttonRow, Dock.Bottom);
        right.Children.Add(buttonRow);
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(hint, Dock.Bottom);
        right.Children.Add(hint);
        var startsLine = new TextBlock { FontSize = 13, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap };
        var slotsLine = new TextBlock { FontSize = 13, Foreground = Muted(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        var startsAs = new Border
        {
            BorderBrush = Res("Outline"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 16),
            Child = new StackPanel { Children = { new TextBlock { Text = switching is null ? "IT WILL START AS" : "IT WILL BECOME", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 4) }, startsLine, slotsLine } },
        };
        DockPanel.SetDock(startsAs, Dock.Bottom);
        right.Children.Add(startsAs);
        var settings = new StackPanel();
        DockPanel.SetDock(settings, Dock.Top);
        right.Children.Add(settings);
        right.Children.Add(new Border()); // the room between the settings and what it will start as

        // The picked base: its big picture, BASE (UNIQUE for a unique), its name, its class, its required level (09).
        var bigArt = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(6) };
        var pickedLabel = new TextBlock { Text = "BASE", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 4) };
        var baseName = new TextBlock { FontSize = (double)FindResource("TitleMd"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var baseClass = new TextBlock { FontSize = 13, Foreground = Muted(), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        var baseLevel = new TextBlock { FontSize = 13, Foreground = Muted(), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        // Dillon 12-11 15:51 UTC: "can we make it show the implicits on the bases too on the right section when selecting the base".
        // CLAUDE-CHOICE(new-item-base-implicits): a base's implicit lines (the game files', with their ranges) under its required level, in the magic
        // colour the game writes modifier lines in, under an IMPLICIT label; none shown when the base has none (or RePoE's list was read, which has no
        // lines) | IMPLIES: a unique's implicits stay in its ITS LINES box, as before.
        var baseImplicits = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        // Dillon 12-12 21:48 UTC: "This needs to show the implicit damage range of the crossbow as well." - a weapon base's own numbers (WeaponPanel).
        var baseWeapon = new ContentControl { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed, Focusable = false };
        var picked = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var bigFrame = new Border
        {
            Width = 96, Height = 236, CornerRadius = (CornerRadius)FindResource("RadiusLg"), Background = Res("Field"), BorderBrush = Res("Outline"),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 16, 0), Child = bigArt,
        };
        DockPanel.SetDock(bigFrame, Dock.Left);
        picked.Children.Add(bigFrame);
        picked.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { pickedLabel, baseName, baseClass, baseLevel, baseWeapon, baseImplicits },
        });
        settings.Children.Add(picked);
        // A base's rarity and item level; a unique's lines in their place (new-item-unique-shown).
        var baseSettings = new StackPanel();
        settings.Children.Add(baseSettings);
        // CLAUDE-CHOICE(new-item-unique-shown): a unique picked shows its picture, UNIQUE, its name in the unique colour, its base and class, its required
        // level and its lines as uniques.json gives them (implicits faint, then its modifiers, with their ranges; read only), in place of the rarity and
        // item level, which a unique does not take | IMPLIES: nothing of a unique is set in the dialog; its page has no Rarity / Item level row either
        // (AddMadeItemControls); it is searched as a copied unique is, by its name and base.
        var uniqueLines = new StackPanel();
        var uniqueBox = new Border
        {
            BorderBrush = Res("Outline"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), Padding = new Thickness(12),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "ITS LINES", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 4) },
                    new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = uniqueLines },
                },
            },
        };
        settings.Children.Add(uniqueBox);

        // The rarity: three equal parts of one pill, the chosen one white (09); his Normal too, as the item's page offers it.
        // CLAUDE-CHOICE(new-item-normal): Normal, Magic and Rare as the mock-up draws them (the dialog before offered Rare and Magic) | IMPLIES: a normal
        // item can be made; it has no affix slots, so only its pseudo modifiers can be added until its rarity is changed on its page.
        var chosenRarity = "Rare";
        baseSettings.Children.Add(new TextBlock { Text = "Rarity", FontSize = 11, Foreground = Muted(), Margin = new Thickness(2, 0, 0, 6) });
        var rarityParts = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        baseSettings.Children.Add(new Border
        {
            Background = Res("Glass"), BorderBrush = Res("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(3),
            Child = rarityParts, Margin = new Thickness(0, 0, 0, 16),
        });
        var rarityButtons = new List<Button>();

        // The item level: the tick, its words, the number; the note under them (09).
        baseSettings.Children.Add(new TextBlock { Text = "Item level", FontSize = 11, Foreground = Muted(), Margin = new Thickness(2, 0, 0, 6) });
        var startLevel = Math.Clamp(_e.Settings.Pricing.NewItemLevel, 1, 100);
        var levelTick = new CheckBox
        {
            IsChecked = false, VerticalAlignment = VerticalAlignment.Center,
            Content = new TextBlock { Text = "Set an item level", FontSize = 13, FontWeight = FontWeights.Medium },
            ToolTip = "Ticked: the item's searches ask for this item level or higher, and its tiers are judged at it. Unticked: the item level plays no part.",
        };
        var level = new TextBox
        {
            Style = (Style)FindResource("NumberBox"), Text = startLevel.ToString(CultureInfo.InvariantCulture), Width = 80, MinHeight = 40, VerticalAlignment = VerticalAlignment.Center, IsEnabled = false,
        };
        var levelRow = new DockPanel();
        DockPanel.SetDock(level, Dock.Right);
        levelRow.Children.Add(level);
        levelRow.Children.Add(levelTick);
        baseSettings.Children.Add(levelRow);
        baseSettings.Children.Add(new TextBlock
        {
            Text = "Unticked, every tier can be chosen. The number starts at the one in Settings.", FontSize = 11, Foreground = Res("OnSurfaceFaint"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 0),
        });

        // What it will start as: "Rare Akoyan Spear, item level 79" / "6 empty slots: 3 prefixes, 3 suffixes" (09); a unique's name and base.
        void ShowStart()
        {
            var b = pickedBase;
            if (switching is not null)
            {
                var it = switching.Item;
                var same = b is not null && b.BaseName.Equals(it.BaseType, StringComparison.OrdinalIgnoreCase);
                make.IsEnabled = b is { IsUnique: false, AnyBase: false, Base: not null } && !same;
                if (b is null)
                {
                    startsLine.Text = "Pick a base on the left.";
                    slotsLine.Text = "";
                    return;
                }
                startsLine.Text = same ? $"{it.BaseType}: the base it is on now" : $"{it.Rarity} {b.Name}, item level {it.ItemLevel}";
                var kept = it.Mods.Count(m => m.Kind != "implicit");
                var oldWeapon = (_newItemBases ?? []).FirstOrDefault(x => x.Name.Equals(it.BaseType, StringComparison.OrdinalIgnoreCase))?.Weapon;
                var figures = it.Armour is not null || it.Evasion is not null || it.EnergyShield is not null || it.Pdps is not null || it.Edps is not null || it.Dps is not null;
                slotsLine.Text = same ? "Pick another base to switch to."
                    : $"Its {kept} other line{(kept == 1 ? "" : "s")} kept; its implicit becomes {b.Name}'s"
                      + (b.Base?.Weapon is not null && oldWeapon is not null && it.AttacksPerSecond > 0 ? "; its damage worked out for the new base"
                          : figures ? "; its defences or damage dropped (the new base's own numbers are not known)" : "") + ".";
                return;
            }
            if (b is { IsUnique: true })
            {
                startsLine.Text = $"{b.Name}, {b.BaseName}";
                slotsLine.Text = "Priced at once as this unique (its name and base, any rolls), as a copied unique is; its lines are filled in unticked - tick one to search it.";
                return;
            }
            var ticked = levelTick.IsChecked == true;
            var levelWords = !ticked ? "any item level"
                : int.TryParse(level.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) && l >= 1 && l <= 100 ? $"item level {l}" : "item level ?";
            startsLine.Text = b is null ? "Pick a base or a unique on the left." : b.AnyBase ? $"{chosenRarity} {ClassWords(b.ItemClass)}, any base, {levelWords}"
                : $"{chosenRarity} {b.Name}, {levelWords}";
            var (prefixes, suffixes) = SlotsOf(chosenRarity);
            slotsLine.Text = (prefixes + suffixes == 0 ? $"No affix slots: a {chosenRarity.ToLowerInvariant()} item has none"
                : $"{prefixes + suffixes} empty slots: {prefixes} prefix{(prefixes == 1 ? "" : "es")}, {suffixes} suffix{(suffixes == 1 ? "" : "es")}")
                + (b is { AnyBase: true } ? "; This base only starts off" : "");
        }
        void ShowRarity()
        {
            foreach (var button in rarityButtons)
            {
                var on = (string)button.Tag == chosenRarity;
                button.Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button));
                button.Background = on ? Res("Primary") : Brushes.Transparent;
                button.BorderBrush = on ? Res("Primary") : Brushes.Transparent;
                button.Foreground = on ? Res("OnPrimary") : Muted();
            }
            ShowStart();
        }
        foreach (var r in new[] { "Normal", "Magic", "Rare" })
        {
            var button = new Button
            {
                Content = r, Tag = r, Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(0),
                ToolTip = "The item's rarity: its affix slots follow it (normal none, magic 1 and 1, rare 3 and 3).",
            };
            button.Click += (_, _) =>
            {
                chosenRarity = r;
                ShowRarity();
            };
            rarityButtons.Add(button);
            rarityParts.Children.Add(button);
        }
        levelTick.Checked += (_, _) =>
        {
            level.IsEnabled = true;
            ShowStart();
        };
        levelTick.Unchecked += (_, _) =>
        {
            level.IsEnabled = false;
            ShowStart();
        };
        level.TextChanged += (_, _) =>
        {
            hint.Text = "";
            ShowStart();
        };

        // The tiles of the rows in view (new-item-rows-virtual): a tile is built when its row comes into view and its picture asked for a moment later;
        // when the row leaves the view the tile is dropped and lets its picture go.
        var shownTiles = new Dictionary<NewItemChoice.Choice, Border>();
        List<NewItemChoice.Choice> shownBases = [];
        string? bigShown = null; // the big picture shown or on its way
        void StyleTile(Border tile, bool on, bool over = false)
        {
            tile.Background = on ? Res("PickedFill") : over ? Res("Glass") : Res("BubbleFill");
            tile.BorderBrush = on ? Res("AccentIndigo") : over ? Res("OutlineStrong") : Res("BubbleRing");
            tile.BorderThickness = new Thickness(on ? 2 : 1);
        }
        Border Tile(NewItemChoice.Choice b)
        {
            // Until its picture comes: the base's first letter, faint, in its place.
            var letter = new TextBlock
            {
                Text = b.Name.Length > 0 ? b.Name[..1] : "?", FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = Res("OnSurfaceFaint"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            // A weapon base's numbers and icons (a unique's own lines change its base's numbers, so it shows none; "Any ..." is no one base's).
            var weapon = b.IsUnique || b.AnyBase ? null : b.Base?.Weapon;
            var marks = weapon is null ? null : weaponMarks.GetValueOrDefault(b.Name);
            var picture = new Image { Stretch = Stretch.Uniform, Height = weapon is null ? 100 : 92, HorizontalAlignment = HorizontalAlignment.Center };
            var face = new Grid();
            face.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            face.Children.Add(new Grid { Children = { letter, picture } });
            var name = new TextBlock
            {
                Text = b.Name, FontSize = 13, FontWeight = FontWeights.Medium, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 36, VerticalAlignment = VerticalAlignment.Bottom,
            };
            if (b.IsUnique) name.Foreground = Res("RarityUnique");
            Grid.SetRow(name, 1);
            face.Children.Add(name);
            // Dillon 12-06 05:09: "When note doesn't say drops from level 79, it should say that required level blank".
            // TM5: an armour base names its attributes ("level 65 · Dex/Int"). T31: a unique names its base ("Attuned Wand · level 25").
            var attributeWords = AttributeClasses.Contains(b.ItemClass) ? BaseChoice.AttributeWords(BaseChoice.AttributesOf(b.BaseName)) : "";
            var levelWords = b.RequiredLevel > 0 ? $"level {b.RequiredLevel}" : "no required level";
            var levelText = new TextBlock
            {
                Text = b.AnyBase ? "every base of its class" : b.IsUnique ? $"{b.BaseName} · {levelWords}" : levelWords + (attributeWords.Length > 0 ? " · " + attributeWords : ""),
                FontSize = 11, Foreground = Muted(), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetRow(levelText, 2);
            face.Children.Add(levelText);
            if (weapon is not null)
            {
                var damage = TileDamage(weapon, marks);
                Grid.SetRow(damage, 3);
                face.Children.Add(damage);
            }
            // The icons down the tile's left edge, beside the picture (the star is top-right).
            if (weapon is not null && marks is { Any: true })
            {
                var badges = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-2, -2, 0, 0) };
                foreach (var mark in MarksOf(b.ItemClass, weapon, marks))
                {
                    var badge = MarkBadge(mark, 22);
                    badge.Margin = new Thickness(0, 0, 0, 4);
                    badges.Children.Add(badge);
                }
                face.Children.Add(badges);
            }
            if (b.IsUnique || b.AnyBase)
            {
                // T31: a unique marked in the tile's top-left corner, where a base has no mark (its star is top-right).
                // CLAUDE-CHOICE(new-item-any-tile): "Any ..." is marked ANY there in the theme's indigo, with no star (it is no base to favour) and no
                // damage line | IMPLIES: it reads apart from the bases beside it; its picture is its model base's.
                var markBrush = b.AnyBase ? Res("AccentIndigo") : Res("RarityUnique");
                face.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-2, -2, 0, 0),
                    Padding = new Thickness(7, 1, 7, 2), CornerRadius = new CornerRadius(999), Background = Res("Glass"), BorderBrush = markBrush,
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = b.AnyBase ? "ANY" : "UNIQUE", FontSize = 9, FontWeight = FontWeights.SemiBold, Foreground = markBrush },
                });
            }
            else
            {
                // TM4: the base's favourite star in the tile's top-right corner (a click on it stars the base and does not pick the tile).
                var star = BaseStarButton(b.Name);
                star.HorizontalAlignment = HorizontalAlignment.Right;
                star.VerticalAlignment = VerticalAlignment.Top;
                star.Margin = new Thickness(0, -4, -4, 0);
                face.Children.Add(star);
            }
            var what = b.AnyBase ? $"{b.Name}: searched as any base of its class (its modifiers are {b.BaseName}'s)"
                : b.IsUnique ? $"{b.Name} · unique {b.BaseName} · {ClassWords(b.ItemClass)}" : $"{b.Name} · {ClassWords(b.ItemClass)}";
            var tile = new Border
            {
                Child = face, Height = 178, Margin = new Thickness(4), Padding = new Thickness(8, 8, 8, 6), CornerRadius = (CornerRadius)FindResource("RadiusMd"),
                Cursor = System.Windows.Input.Cursors.Hand, SnapsToDevicePixels = true,
                ToolTip = $"{what} · {RequiredWords(b.RequiredLevel)}" + (weapon is null ? "" : "\n" + WeaponWords(weapon)),
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, $"{(b.IsUnique ? $"{b.Name}   ·   unique {b.BaseName}" : b.Name)}   ·   {b.ItemClass}   ·   {RequiredWords(b.RequiredLevel)}");
            StyleTile(tile, ReferenceEquals(b, pickedBase));
            tile.MouseEnter += (_, _) => StyleTile(tile, ReferenceEquals(b, pickedBase), over: true);
            tile.MouseLeave += (_, _) => StyleTile(tile, ReferenceEquals(b, pickedBase));
            // A click picks the base; a double click makes it at once (09).
            tile.MouseLeftButtonDown += (_, e) =>
            {
                Pick(b);
                if (e.ClickCount == 2) Make();
            };
            var path = b.Art;
            tile.Loaded += (_, _) =>
            {
                shownTiles[b] = tile;
                if (picture.Source != null || path is null) return;
                var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                wait.Tick += (_, _) =>
                {
                    wait.Stop();
                    if (!tile.IsLoaded) return; // scrolled past before its picture was asked for
                    ShowGameArt(path, p =>
                    {
                        picture.Source = p;
                        letter.Visibility = Visibility.Collapsed;
                    }, () => tile.IsLoaded);
                };
                wait.Start();
            };
            tile.Unloaded += (_, _) =>
            {
                if (shownTiles.TryGetValue(b, out var shown) && ReferenceEquals(shown, tile)) shownTiles.Remove(b);
                picture.Source = null;
                letter.Visibility = Visibility.Visible;
            };
            return tile;
        }
        UIElement TileRow(IReadOnlyList<NewItemChoice.Choice> row)
        {
            var cells = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6 };
            foreach (var b in row) cells.Children.Add(Tile(b));
            return cells;
        }

        // The attributes' test of the choice (new-item-attributes): an armour or shield base, or a unique on one, of exactly the attributes chosen.
        bool AttributesKeep(NewItemChoice.Choice c) =>
            chosenAttributes is not { } want || AttributeClasses.Contains(c.ItemClass) && BaseChoice.AttributesOf(c.BaseName) == want;
        // Round 97 (Dillon 12-21: "can we add like a placeholder one for like any two-handed sword? So it's not just this base."): the picked class's
        // "Any ..." tile, first in the list.
        // CLAUDE-CHOICE(new-item-any-where): offered once a class is picked (Two Hand Swords, Gloves ...), with Unique and Runeforged off and the words
        // typed (if any) naming it ("any", "two hand", "sword"); never for a kind alone or with no class picked | IMPLIES: a typed base name
        // ("greatsword") hides it; the Other kind (uniques only) never has one.
        var anyChoices = new Dictionary<string, NewItemChoice.Choice>(StringComparer.OrdinalIgnoreCase);
        NewItemChoice.Choice? AnyChoice()
        {
            if (switching is not null || chosenPick is not { } pick || uniquesOnly || runeforgedOnly || chosenKind is { UniquesOnly: true }) return null;
            var model = choices.Where(c => !c.IsUnique && c.Base is not null && c.ItemClass.Equals(pick.ItemClass, StringComparison.OrdinalIgnoreCase)
                                           && !NewItemChoice.IsRuneforged(c) && AttributesKeep(c))
                .MaxBy(c => c.RequiredLevel);
            if (model is null) return null;
            var key = pick.ItemClass + "|" + model.BaseName;
            if (!anyChoices.TryGetValue(key, out var any)) anyChoices[key] = any = NewItemChoice.AnyOf(pick, model);
            return search.Text.Trim().Length == 0 || NewItemChoice.Filter([any], search.Text, chosenKind, chosenPick).Count > 0 ? any : null;
        }
        void Fill()
        {
            choices = AllChoices(); // TM4: a star clicked since the last fill counts now
            // NewItemChoice.Filter: of the kind and quick pick chosen, of the attributes chosen, every typed word starting a word of its name, base, class or
            // kind (new-item-search-word-starts - the cause of "If I search spears show up here").
            shownBases = NewItemChoice.Filter(choices, search.Text, chosenKind, chosenPick, chosenAttributes is null ? null : AttributesKeep, uniquesOnly, runeforgedOnly);
            // Switch base: the bases of the item's own type alone (switch-base-window).
            if (switching is not null)
                shownBases = shownBases.Where(c => !c.IsUnique && !c.AnyBase && c.Base is not null && c.ItemClass.Equals(switchClass, StringComparison.OrdinalIgnoreCase)).ToList();
            if (AnyChoice() is { } any) shownBases.Insert(0, any);
            var rows = shownBases.Chunk(6).Select(c => new NewItemTileRow(c, TileRow)).ToList();
            tiles.ItemsSource = rows;
            if (rows.Count > 0) tiles.ScrollIntoView(rows[0]);
            markLegend.Visibility = shownBases.Any(c => c is { IsUnique: false, Base.Weapon: not null }) ? Visibility.Visible : Visibility.Collapsed;
            var uniqueCount = shownBases.Count(c => c.IsUnique);
            var baseCount = shownBases.Count - uniqueCount - shownBases.Count(c => c.AnyBase);
            count.Text = $"{baseCount} base{(baseCount == 1 ? "" : "s")}" + (uniqueCount > 0 ? $" · {uniqueCount} unique{(uniqueCount == 1 ? "" : "s")}" : "");
            // A choice the list no longer shows is no longer picked (as the list's selection was lost before).
            if (pickedBase is { } had && !shownBases.Contains(had)) Pick(null);
        }
        search.TextChanged += (_, _) =>
        {
            searchWords.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Fill();
        };
        // T37 row 1: the kinds as the builder's category tiles; row 2: the picked kind's classes as its class pills, then the Unique button.
        void DrawKinds()
        {
            kindTiles.Children.Clear();
            foreach (var k in NewItemChoice.Kinds)
            {
                var on = ReferenceEquals(chosenKind, k);
                kindTiles.Children.Add(ChoiceButton(k.Name, on, () => ChooseKind(on ? null : k),
                    on ? $"{k.Name} - click again for every kind" : $"{k.Name}: {string.Join(", ", k.Picks.Select(p => p.Name.ToLowerInvariant()))}", ChoiceLook.Category));
            }
            pickRow.Children.Clear();
            if (chosenKind is { } kind)
                foreach (var p in kind.Picks.Where(p => NewItemChoice.Listed(p, choices, _e.TradeItems))) // F8 (new-item-pick-unlisted)
                {
                    var on = ReferenceEquals(chosenPick, p);
                    var pick = ChoiceButton(p.Name, on, () => ChoosePick(on ? null : p),
                        on ? $"Only {p.Name.ToLowerInvariant()} - click again for every {kind.Name.ToLowerInvariant()} type" : $"Only {p.Name.ToLowerInvariant()}");
                    pick.VerticalAlignment = VerticalAlignment.Center;
                    pickRow.Children.Add(pick);
                }
            // CLAUDE-CHOICE(new-item-unique-button-look): "Unique" as one more class pill at the row's end (the builder's pill, his "a button that says
            // unique, so it matches our style"), its words in the unique colour, ringed in it while on, a little apart from the classes; with no kind
            // picked it stands alone on the row | IMPLIES: the uniques of every kind are one click away; on, it stays on when the kind or class changes.
            var unique = ChoiceButton("Unique", uniquesOnly, () =>
            {
                uniquesOnly = !uniquesOnly;
                DrawKinds();
                Fill();
            }, uniquesOnly ? "Only the uniques of what is picked - click again for the bases" : "Only the uniques of what is picked");
            unique.Foreground = Res("RarityUnique");
            if (uniquesOnly) unique.BorderBrush = Res("RarityUnique");
            unique.VerticalAlignment = VerticalAlignment.Center;
            unique.Margin = new Thickness(pickRow.Children.Count > 0 ? 10 : 0, 0, 5, 5);
            pickRow.Children.Add(unique);
            // T63 (Dillon 12-07 15:48 UTC: "like right next to the unique one, there's a RuneForge"): the Runeforged button right after Unique.
            // CLAUDE-CHOICE(new-item-runeforged-button-look): one more class pill, the builder's own look (its "on" fill while on), in the text colour
            // - Unique keeps the unique colour alone | IMPLIES: on, it stays on when the kind, class or Unique changes; with Unique on too, only the
            // uniques on Runeforged and Runemastered bases.
            // F9 (round 17's fix pass): offered only where it lists something (NewItemChoice.RuneforgedOffered: not under Other, Rings ...).
            // CLAUDE-CHOICE(new-item-runeforged-let-go): where it is not offered it is let go (turned off), as the attributes' choice is when its row
            // hides | IMPLIES: Weapons with Runeforged on, then Jewellery / Rings, then back: Runeforged is off.
            if (!NewItemChoice.RuneforgedOffered(choices, chosenKind, chosenPick, uniquesOnly))
            {
                runeforgedOnly = false;
                return;
            }
            var runeforged = ChoiceButton("Runeforged", runeforgedOnly, () =>
            {
                runeforgedOnly = !runeforgedOnly;
                DrawKinds();
                Fill();
            }, runeforgedOnly ? "Only the Runeforged and Runemastered bases (and the uniques on them) - click again for the others"
                : "Only the Runeforged and Runemastered bases (and the uniques on them); off, they are not listed");
            runeforged.VerticalAlignment = VerticalAlignment.Center;
            runeforged.Margin = new Thickness(0, 0, 5, 5);
            pickRow.Children.Add(runeforged);
        }
        void ChooseKind(NewItemChoice.Kind? k)
        {
            chosenKind = k;
            chosenPick = null;
            DrawKinds();
            DrawAttributes();
            Fill();
        }
        void ChoosePick(NewItemChoice.QuickPick? p)
        {
            chosenPick = p;
            DrawKinds();
            DrawAttributes();
            Fill();
        }
        // T37 row 3 (TM5's choice): All, then each group the picked armour slot's or shields' bases have, in the choice's order (AttributeOrder, the
        // crafting page's); hidden until such a class is picked (new-item-attributes-where).
        void DrawAttributes()
        {
            attributeRow.Children.Clear();
            string[] classes = chosenPick is { } p && AttributeClasses.Contains(p.ItemClass) ? [p.ItemClass] : [];
            var present = allBases.Where(b => classes.Contains(b.ItemClass) && AttributeClasses.Contains(b.ItemClass))
                .Select(b => BaseChoice.AttributesOf(b.Name)).Where(a => a != BaseAttributes.None).ToHashSet();
            if (present.Count == 0)
            {
                attributePill.Visibility = Visibility.Collapsed;
                chosenAttributes = null;
                return;
            }
            if (chosenAttributes is { } had && !present.Contains(had)) chosenAttributes = null;
            attributePill.Visibility = Visibility.Visible;
            attributeRow.Children.Add(ChoiceButton("All", chosenAttributes is null, () => ChooseAttributes(null), "Every attribute", ChoiceLook.Segment));
            foreach (var a in AttributeOrder.Where(present.Contains))
            {
                var words = BaseChoice.AttributeWords(a);
                attributeRow.Children.Add(ChoiceButton(words, chosenAttributes == a, () => ChooseAttributes(a), $"Only the {words} bases, and the uniques on them", ChoiceLook.Segment));
            }
        }
        void ChooseAttributes(BaseAttributes? a)
        {
            chosenAttributes = a;
            DrawAttributes();
            Fill();
        }
        DrawKinds();
        DrawAttributes();

        void Pick(NewItemChoice.Choice? b)
        {
            var before = pickedBase;
            pickedBase = b;
            if (before != null && shownTiles.TryGetValue(before, out var old)) StyleTile(old, false);
            if (b != null && shownTiles.TryGetValue(b, out var now)) StyleTile(now, true);
            make.IsEnabled = b is not null;
            var unique = b is { IsUnique: true };
            var anyBase = b is { AnyBase: true };
            pickedLabel.Text = unique ? "UNIQUE" : anyBase ? "ANY BASE" : "BASE";
            baseName.Text = b?.Name ?? "No base picked";
            if (unique) baseName.Foreground = Res("RarityUnique");
            else baseName.ClearValue(TextBlock.ForegroundProperty);
            baseClass.Text = b is null ? "A click on a base or a unique on the left picks it." : unique ? $"{b.BaseName} · {ClassWords(b.ItemClass)}"
                : anyBase ? $"Every {ClassWords(b.ItemClass)} base is searched" : ClassWords(b.ItemClass);
            // CLAUDE-CHOICE(new-item-class-words): the base's class as the game names it ("Spear", "Quarterstaff") - the mock-up's "Spear · one hand"
            // names how it is held, which RePoE's base list does not give | IMPLIES: no "one hand / two hand" words.
            baseLevel.Text = b is null ? "" : anyBase ? $"Its modifiers are {b.BaseName}'s, the highest level one"
                : b.RequiredLevel > 0 ? $"Required level {b.RequiredLevel}" : "No required level";
            var weapon = unique || anyBase ? null : b?.Base?.Weapon;
            baseWeapon.Content = weapon is null ? null : WeaponPanel(b!.ItemClass, weapon, weaponMarks.GetValueOrDefault(b.Name));
            baseWeapon.Visibility = weapon is null ? Visibility.Collapsed : Visibility.Visible;
            baseImplicits.Children.Clear();
            IReadOnlyList<string> implicits = unique || anyBase ? [] : b?.Base?.Implicits ?? [];
            if (implicits.Count > 0)
            {
                baseImplicits.Children.Add(new TextBlock { Text = implicits.Count == 1 ? "IMPLICIT" : "IMPLICITS", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 2) });
                foreach (var line in implicits)
                    baseImplicits.Children.Add(new TextBlock { Text = line, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), Foreground = Res("RarityMagic") });
            }
            baseImplicits.Visibility = implicits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            baseSettings.Visibility = unique || switching is not null ? Visibility.Collapsed : Visibility.Visible; // a switched item keeps its rarity and level
            uniqueBox.Visibility = unique ? Visibility.Visible : Visibility.Collapsed;
            uniqueLines.Children.Clear();
            if (b?.Unique is { } info)
            {
                var lines = NewItemChoice.UniqueLines(info);
                foreach (var (line, isImplicit) in lines)
                    uniqueLines.Children.Add(new TextBlock
                    {
                        Text = line, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1),
                        Foreground = isImplicit ? Muted() : Res("RarityMagic"),
                    });
                if (lines.Count == 0) uniqueLines.Children.Add(new TextBlock { Text = "uniques.json gives no lines for it.", FontSize = 12, Foreground = Muted() });
            }
            hint.Text = "";
            var path = b?.Art;
            if (path != bigShown)
            {
                bigShown = path;
                bigArt.Source = null;
                ShowGameArt(path, p => bigArt.Source = p, () => bigShown == path);
            }
            ShowStart();
        }

        void Make()
        {
            if (pickedBase is not { } b) return;
            if (switching is not null)
            {
                if (b.Base is null || b.IsUnique || b.AnyBase || b.BaseName.Equals(switching.Item.BaseType, StringComparison.OrdinalIgnoreCase)) return;
                chosen = b;
                win.Close();
                return;
            }
            if (b.IsUnique)
            {
                // A unique takes no rarity or item level (new-item-unique-shown): its level is the setting's, unticked, as it plays no part in its search.
                chosen = b;
                chosenLevel = startLevel;
                chosenTicked = false;
                win.Close();
                return;
            }
            var ticked = levelTick.IsChecked == true;
            var valid = int.TryParse(level.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) && l >= 1 && l <= 100;
            // Unticked, the grayed box plays no part: a number it holds that is not a level gives way to the setting's.
            if (!valid && ticked)
            {
                hint.Text = "Item level: a whole number from 1 to 100.";
                return;
            }
            chosen = b;
            chosenLevel = valid ? l : startLevel;
            chosenTicked = ticked;
            win.Close();
        }
        make.Click += (_, _) => Make();
        Fill();
        ShowRarity();
        baseName.Text = "No base picked";
        baseClass.Text = "A click on a base or a unique on the left picks it.";
        // Switch base: the base it is on picked and ringed, scrolled into view.
        if (switching is not null && shownBases.FirstOrDefault(c => c.BaseName.Equals(switching.Item.BaseType, StringComparison.OrdinalIgnoreCase)) is { } current)
        {
            Pick(current);
            if (tiles.ItemsSource is IEnumerable<NewItemTileRow> shownRows && shownRows.FirstOrDefault(r => r.Bases.Contains(current)) is { } currentRow)
                tiles.ScrollIntoView(currentRow);
        }
        // Check runs only (picker-check-hooks): POE2PT_SWITCH_BASE=<base name> picks that base in Switch base; POE2PT_SWITCH_BASE_MAKE=1 presses
        // "Switch to it" 3 s after the window is drawn (the item changes in the check copy's memory only; nothing is searched).
        if (switching is not null && TestMode && Environment.GetEnvironmentVariable("POE2PT_SWITCH_BASE") is { Length: > 0 } switchWords)
        {
            var wasRinged = pickedBase?.BaseName ?? "nothing";
            if ((shownBases.FirstOrDefault(c => c.BaseName.Equals(switchWords.Trim(), StringComparison.OrdinalIgnoreCase))
                 ?? shownBases.FirstOrDefault(c => c.BaseName.Contains(switchWords.Trim(), StringComparison.OrdinalIgnoreCase))) is { } toPick)
                Pick(toPick);
            Log.Info($"Check run: Switch base shows {count.Text} of class {switchClass}: {string.Join(", ", shownBases.Take(30).Select(c => c.BaseName))}; "
                     + $"ringed at the start {wasRinged}; picked {pickedBase?.BaseName ?? "nothing"}; Switch to it {(make.IsEnabled ? "on" : "off")}.");
            if (Environment.GetEnvironmentVariable("POE2PT_SWITCH_BASE_MAKE") == "1")
                win.ContentRendered += (_, _) =>
                {
                    var press = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    press.Tick += (_, _) =>
                    {
                        press.Stop();
                        Log.Info($"Check run: Switch base's Switch to it pressed on {pickedBase?.BaseName ?? "nothing"}.");
                        Make();
                    };
                    press.Start();
                };
        }
        // A check run's picture (picker-check-hooks, MainWindow.AffixPicker.cs): POE2PT_NEW_ITEM fills the search and picks the first base.
        if (switching is null && TestMode && Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM") is { Length: > 0 } checkWords)
        {
            // CLAUDE-CHOICE(new-item-kind-hook): check runs only (TestMode), read here - POE2PT_NEW_ITEM_KIND=<kind>[/<class>] ("Armour/Helmets",
            // "Weapons/Spears", "Other/Jewels") picks that kind and class first; POE2PT_NEW_ITEM_UNIQUE=1 turns Unique on; POE2PT_NEW_ITEM="*" leaves the
            // search empty | IMPLIES: a check picture can show a kind and class picked with no words typed.
            // CLAUDE-CHOICE(new-item-make-hook): POE2PT_NEW_ITEM_MAKE=1 presses Make it on the first one shown, 3 s after the dialog is drawn (after its
            // picture); a made unique is never searched in a check run (N3: "check run: not searched", below), whatever the launch sets | IMPLIES: a
            // check run can picture a made unique's page (F7) and no check can search.
            if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM_UNIQUE") == "1") uniquesOnly = true;
            // CLAUDE-CHOICE(new-item-runeforged-hook): POE2PT_NEW_ITEM_RUNEFORGED=1 turns Runeforged on (check runs only, read here) | IMPLIES: a check
            // picture can show the dialog with the button on.
            if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM_RUNEFORGED") == "1") runeforgedOnly = true;
            if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM_KIND") is { Length: > 0 } checkKind)
            {
                var parts = checkKind.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && NewItemChoice.Kinds.FirstOrDefault(k => k.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) is { } hookKind)
                {
                    ChooseKind(hookKind);
                    if (parts.Length > 1 && hookKind.Picks.FirstOrDefault(p => p.Name.Equals(parts[1], StringComparison.OrdinalIgnoreCase) || p.One.Equals(parts[1], StringComparison.OrdinalIgnoreCase)) is { } hookPick)
                        ChoosePick(hookPick);
                }
            }
            search.Text = checkWords.Trim() == "*" ? "" : checkWords.Trim();
            // CLAUDE-CHOICE(new-item-attr-hook): POE2PT_NEW_ITEM_ATTR=<Str|Dex|Int|Str/Dex|...> chooses that attributes' button too (check runs only).
            if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM_ATTR") is { Length: > 0 } checkAttr
                && AttributeOrder.FirstOrDefault(a => BaseChoice.AttributeWords(a).Equals(checkAttr.Trim(), StringComparison.OrdinalIgnoreCase)) is var attr and not BaseAttributes.None)
                ChooseAttributes(attr);
            DrawKinds();
            Fill();
            if (shownBases.Count > 0) Pick(shownBases[0]);
            Log.Info($"Check run: New item shows {count.Text} ({shownBases.Count(NewItemChoice.IsRuneforged)} on Runeforged / Runemastered bases), kind {chosenKind?.Name ?? "none"}, "
                     + $"pick {chosenPick?.Name ?? "none"}, unique {(uniquesOnly ? "on" : "off")}, runeforged {(runeforgedOnly ? "on" : "off")}, attributes "
                     + $"{(chosenAttributes is { } shownAttr ? BaseChoice.AttributeWords(shownAttr) : "All")}; picked {pickedBase?.Name ?? "nothing"}{(pickedBase is { IsUnique: true } pu ? $" (unique, {pu.BaseName})" : "")}; "
                     + $"{shownBases.Count(c => c.Base?.Weapon is not null)} with weapon numbers, {shownBases.Count(c => !c.IsUnique && weaponMarks.GetValueOrDefault(c.Name) is { Any: true })} with an icon.");
            if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM_MAKE") == "1")
                win.ContentRendered += (_, _) =>
                {
                    var press = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    press.Tick += (_, _) =>
                    {
                        press.Stop();
                        // CLAUDE-CHOICE(new-item-rarity-hook): POE2PT_NEW_ITEM_RARITY=<Normal|Magic|Rare> picks that rarity before Make it (check runs
                        // only, read here) | IMPLIES: a check picture can show a made Normal base's page (round 38).
                        if (Environment.GetEnvironmentVariable("POE2PT_NEW_ITEM_RARITY") is { } hookRarity && hookRarity is "Normal" or "Magic" or "Rare")
                        {
                            chosenRarity = hookRarity;
                            ShowRarity();
                        }
                        Log.Info($"Check run: New item's Make it pressed on {pickedBase?.Name ?? "nothing"}, {chosenRarity}.");
                        Make();
                    };
                    press.Start();
                };
        }
        win.Loaded += (_, _) => search.Focus();
        win.ShowDialog();
        if (chosen is null) return;
        if (switching is not null)
        {
            if (chosen.Base is { } newBase) SwitchBase(switching, newBase);
            return;
        }

        // T31: a unique is made as a copied unique reads (NewItemChoice.UniqueItem) and priced at once by the price check's own unique path ("same
        // unique": its name and base), as a copied unique is; a base is made empty, as before.
        // T64: a unique's lines filled in (NewItemChoice.UniqueMods: the preview's "ITS LINES", each with its trade stat and range), as a copy's are.
        var (uniqueMods, uniqueUnmatched) = chosen.IsUnique ? NewItemChoice.UniqueMods(chosen, _e) : ([], []);
        // Round 97: "Any ..." is made on its model base (BaseName), named "Any Two Hand Sword", with This base only off - any base of the class is searched.
        // CLAUDE-CHOICE(new-item-any-name): the page and Recent checks name it "Any Two Hand Sword" (its name line, where a rare's name goes), its model
        // base under it | IMPLIES: ticking This base only on its page searches the model base alone, as for any made base.
        var item = chosen.IsUnique ? NewItemChoice.UniqueItem(chosen, chosenLevel, uniqueMods) : new TradeItem
        {
            Name = chosen.AnyBase ? chosen.Name : "",
            TypeLine = chosen.BaseName, BaseType = chosen.BaseName, Rarity = chosenRarity, FrameType = FrameOf(chosenRarity), ItemLevel = chosenLevel,
            BaseArt = EquipmentBases.ArtFor(chosen.BaseName) ?? "",
        };
        var entry = new CheckEntry { Item = item, Made = true, OwnItem = true, ItemLevelTicked = chosenTicked, Unmatched = uniqueUnmatched };
        if (chosen.AnyBase) { entry.MatchBase = false; entry.MadeAny = true; }
        FillMadeFigures(entry); // round 115b: a made weapon's damage per second, physical and elemental, from its base
        // T64 ("can we autofill them in here, just unchecked?"): every line its search would take by itself (a unique's key lines, unique-lines.json) is
        // unticked, as a line he unticked is (CheckEntry.Removed); the others are unticked already. A line he ticks is searched as any ticked line is.
        if (chosen.IsUnique)
            foreach (var key in _e.Pricer.Planned(item, OptionsOf(entry)).Keys) entry.Removed.Add(key);
        var checksBefore = _checks.Count;
        _checks.Insert(0, entry);
        Pages.SelectedItem = PriceCheckPage;
        CheckList.SelectedItem = entry;
        // N3: a check run (TestMode) never searches a made unique, whatever its launch sets: the page is drawn with "check run: not searched".
        if (TestMode && chosen.IsUnique)
        {
            entry.Floor = new PriceResult("skipped", null, 0, "check run: not searched");
            entry.Show(_e.Format);
            ShowCheck(entry);
            // T66b's check: one Make it adds one row to Recent checks.
            Log.Info($"Check run: New item's unique {chosen.Name} ({chosen.BaseName}) made - check run: not searched. Recent checks {checksBefore} before Make it, "
                     + $"{_checks.Count} after; its lines {item.Mods.Count} ({item.Mods.Count(m => m.StatId != null)} with a trade stat, "
                     + $"{item.Mods.Count(m => m.Tiers is [{ Min: not null, Max: not null }])} with a range), ticked {_e.Pricer.Planned(item, OptionsOf(entry)).Keys.Count}: "
                     + string.Join(" | ", item.Mods.Select(m => (m.Kind == "implicit" ? "(implicit) " : "") + m.Text + (m.Tiers is [{ Min: { } lo, Max: { } hi }] ? $" [{lo}-{hi}]" : ""))));
            return;
        }
        // A base with no affix yet is "nothing notable" at once - no trade search is made until he adds a line and searches again; a unique is searched now.
        await PriceEntryAsync(entry);
        Log.Info(chosen.IsUnique
            ? $"Price check, new item: the unique {chosen.Name} ({chosen.BaseName}), priced as that unique"
            : $"Price check, new item: {chosen.Name}{(chosen.AnyBase ? $" (made on {chosen.BaseName}, any base of its class searched)" : "")} ({chosenRarity}, item level {chosenLevel}, {(chosenTicked ? "ticked" : "unticked")})");
    }

    /// <summary>One row of New item's tiles (up to six bases or uniques): View builds the row's tiles each time the list shows the row, so a row scrolled
    /// away is dropped with its pictures (new-item-rows-virtual).</summary>
    public sealed class NewItemTileRow(IReadOnlyList<NewItemChoice.Choice> bases, Func<IReadOnlyList<NewItemChoice.Choice>, UIElement> build)
    {
        public IReadOnlyList<NewItemChoice.Choice> Bases => bases;
        public UIElement View => build(bases);
    }
}
