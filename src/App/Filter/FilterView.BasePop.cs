using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// A right-click on a base opens its settings in a pop-up, and a part of it is split out into a bracket of its own. Dillon 12-18 04:15 UTC: "when you right click
/// ... ideally, you can select, like, it pulls up a little pop-up with the item settings, and you can split out a subset of the item. So, like, some tiers, like
/// for dueling wand here, like a specific eye level plus some tiers of it dropping would be an example for it." His T142 = A (12-18: "looks good for T141 and
/// T142"): built as drawn in design/mockups/72_base_popup.png - the whole base as its row sets it, the parts split out of it, and the chips that split out one.
/// </summary>
public partial class FilterView
{
    Popup? _basePop;
    FilterItem? _popItem;
    PartPick _pick = new();
    /// <summary>The part's tile the pop-up was opened from and the rarities that tile holds; null when it was opened from the whole base.</summary>
    FilterPart? _popPart;
    IReadOnlyList<string>? _popOnly;

    /// <summary>What the "Split out a part" chips hold while the pop-up is open.</summary>
    sealed class PartPick
    {
        public HashSet<string> Rarities = [];
        public int? Level;
        public int? Tier;
        public FilterShelf Shelf = FilterShelf.Great;
    }

    /// <summary>The item levels a part can start from in maps, his drawing's: any, 75, 79, 81, 82.</summary>
    static readonly int?[] PartLevels = [null, 75, 79, 81, 82];

    /// <summary>White, magic and rare of a base: those it falls in.</summary>
    static IReadOnlyList<string> GearRarities(FilterItem item) => item.RaritiesInBrackets;

    /// <summary>
    /// Opens the pop-up of a base where the pointer is.
    /// CLAUDE-CHOICE(pop-starts-at-class-level): its chips start on the rarities on screen, from the item level its class's best modifiers need (81 for wands,
    /// staves and sceptres, 82 for the rest - his 12-18 01:19 levels), any tier, into Great | IMPLIES: a right-click and "Split it out" on a Dueling Wand puts
    /// 81 and up in Great, as the old right-click split did, unless he picks otherwise.
    /// </summary>
    void OpenBasePop(FilterItem item, IEnumerable<string?>? rarities = null, FilterPart? part = null, IReadOnlyList<string>? only = null)
    {
        if (!item.ByRarity || GearRarities(item).Count == 0) return;
        if (_basePop != null) _basePop.IsOpen = false;
        StartPick(item, rarities);
        (_popPart, _popOnly) = (part, only);
        var opened = _basePop = new Popup { Placement = PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true, Child = BasePopBody() };
        // T166 (his pick A: "the small pop-ups and the overlays fade in and out"): on the shared timings; BasePopBody's Border has its own opaque Surface fill.
        Theme.Motion.SetPopupFade(opened, true);
        opened.Closed += (_, _) => { if (ReferenceEquals(_basePop, opened)) (_basePop, _popItem, _popPart, _popOnly) = (null, null, null, null); };
        opened.IsOpen = true;
    }

    /// <summary>The base the pop-up is for, and its chips as they start.</summary>
    void StartPick(FilterItem item, IEnumerable<string?>? rarities)
    {
        _popItem = item;
        var all = GearRarities(item);
        var on = (rarities ?? all).OfType<string>().Where(all.Contains).ToHashSet();
        _pick = new PartPick { Rarities = on.Count > 0 ? on : [.. all], Level = _place == FilterPlace.Maps ? FilterSplit.LevelOf(item) : null };
    }

    /// <summary>Draws the open pop-up again, after a change made from it or on the page.</summary>
    void RedrawBasePop()
    {
        if (_basePop is { IsOpen: true } && _popItem != null && Editor.Items?.ByName.GetValueOrDefault(_popItem.Name) is { } item)
        {
            _popItem = item;
            _basePop.Child = BasePopBody();
        }
    }

    Border BasePopBody()
    {
        var item = _popItem!;
        var body = new StackPanel { Width = 600 };

        // The head: its picture, its name, its class and level, and the one red square X.
        var head = new DockPanel { Margin = new Thickness(4, 2, 2, 10) };
        var close = new Button { Style = (Style)FindResource("PopClose"), ToolTip = "Close" };
        close.Click += (_, _) => { if (_basePop != null) _basePop.IsOpen = false; };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var picture = new Image { Width = 44, Height = 44, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        _ = LoadArt(picture, item);
        DockPanel.SetDock(picture, Dock.Left);
        head.Children.Add(picture);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Words(item.Name, "LabelText", size: 16));
        names.Children.Add(Words($"{ClassName(item.Class)} · drops from level {item.DropLevel} · {PlaceWords}", "SmallText", colour: "OnSurfaceMuted"));
        head.Children.Add(names);
        body.Children.Add(head);

        // The part's tile it was opened from, with its Delete on top. Dillon 12-18 07:39 UTC: "I need a way to delete entries. So, like, if I right-click them,
        // maybe I can delete them." The red square X in the corner only closes the pop-up (his UI rule: one red square X), so Delete is a word of its own.
        // CLAUDE-CHOICE(part-delete-in-pop): a right-click on a part's tile still opens the base's settings (his T142 = A), with "Delete this part" at the top;
        // Ctrl+right-click still deletes it at once | IMPLIES: deleting from a right-click takes two clicks, and the settings stay one right-click away.
        if (_popPart is { } tp && _popOnly is { Count: > 0 } only && only.Where(r => Editor.PartsOf(item.Name, r, _place).Any(p => SameLimits(p, tp))).ToList() is { Count: > 0 } held)
        {
            var del = DeleteButton("Delete this part", $"Deletes the part {tp.Words} from {RarityWords(held)} {item.Name}s: their drops go back to the whole base's row");
            del.Tag = "delete-tile-part";
            del.Click += async (_, _) => await DeletePartAsync(item, tp, held);
            var shelves = held.Select(r => Editor.PartsOf(item.Name, r, _place).First(p => SameLimits(p, tp)).Shelf).Distinct().ToList();
            body.Children.Add(PopSection($"This tile: {item.Name} {tp.Short}",
                PopLine(held.Count == 1 ? Word(held[0]) : "Tile", $"{char.ToUpperInvariant(RarityWords(held)[0])}{RarityWords(held)[1..]}, {tp.Words}", shelves.Count == 1 ? Pill(item, held[0], shelves[0]) : null, del)));
        }

        // The whole base, as its row sets it: what is left of each rarity once its parts are taken out.
        var whole = new StackPanel();
        foreach (var r in GearRarities(item))
        {
            var raw = Editor.RawOf(item.Name, r, _place);
            var when = FilterWhen.Of(Editor.Placed!, item, r, _place, d => raw?.PartOf(d) == null);
            var rest = raw?.Parts is { Count: > 0 };
            whole.Children.Add(PopLine(Word(r), when.Shows ? rest ? $"{when.Words}, of the drops no part takes" : when.Words : rest && when.Words == "does not fall there" ? "every drop is in a part below" : "not shown",
                when.Shows ? Pill(item, r, FilterShelves.Of(when.Look)) : null));
        }
        var floors = GearRarities(item).Select(r => Editor.RawOf(item.Name, r, _place)?.MinLevel).Distinct().ToList();
        if (floors is [{ } floor]) whole.Children.Add(PopLine("All", $"nothing below item level {floor} (the table's column)", null));
        else if (floors.Any(f => f != null)) whole.Children.Add(PopLine("All", "nothing below " + string.Join(", ", GearRarities(item).Select(r => (r, f: Editor.RawOf(item.Name, r, _place)?.MinLevel)).Where(x => x.f != null).Select(x => $"item level {x.f} in {Word(x.r).ToLowerInvariant()}")), null));
        body.Children.Add(PopSection("The whole base, as its row sets it", whole));

        // The parts split out of it, each with its x.
        var parts = new StackPanel();
        foreach (var r in GearRarities(item))
            foreach (var p in Editor.PartsOf(item.Name, r, _place))
            {
                var (rarity, part) = (r, p);
                var x = DeleteButton("Delete", $"Deletes this part from {Word(r).ToLowerInvariant()} {item.Name}s: its drops go back to the whole base's row");
                x.Tag = $"delete-part {r}/{p.FromLevel?.ToString() ?? "-"}/{p.FromTier?.ToString() ?? "-"}";
                x.Click += async (_, _) => await RemovePartAsync(item, rarity, part);
                parts.Children.Add(PopLine(Word(r), part.Words + TakenWords(item, r, p), Pill(item, r, part.Shelf), x));
            }
        if (parts.Children.Count == 0) parts.Children.Add(Words("None yet: split one out below.", "SmallText", 2, "OnSurfaceFaint"));
        body.Children.Add(PopSection("Parts split out of it (a part wins for the drops it covers)", parts));

        // Split out a part.
        body.Children.Add(PopSection("Split out a part", SplitChips(item)));

        return new Border
        {
            Background = (Brush)FindResource("Surface"), BorderBrush = (Brush)FindResource("OutlineStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 12, 14, 12), Child = body,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Opacity = 0.55 },
        };
    }

    static async Task LoadArt(Image image, FilterItem item)
    {
        if (await ArtAsync(item, null) is { } art) image.Source = art;
    }

    /// <summary>A section of the pop-up: its heading and what is in it, in a box of its own.</summary>
    Border PopSection(string heading, UIElement content)
    {
        var s = new StackPanel();
        s.Children.Add(new TextBlock { Text = heading, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 7) });
        s.Children.Add(content);
        return Box(s, new Thickness(13, 10, 13, 11));
    }

    /// <summary>One line of the pop-up: the rarity, what it covers, its bracket and, for a part, its x.</summary>
    Grid PopLine(string rarity, string words, UIElement? pill, UIElement? end = null)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 30 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var r = Words(rarity, "SmallText", colour: "OnSurfaceMuted");
        r.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(r);
        var w = Words(words, "LabelText");
        w.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(w, 1);
        g.Children.Add(w);
        if (pill is FrameworkElement p)
        {
            p.VerticalAlignment = VerticalAlignment.Center;
            p.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(p, 2);
            g.Children.Add(p);
        }
        if (end != null)
        {
            Grid.SetColumn(end, 3);
            g.Children.Add(end);
        }
        return g;
    }

    /// <summary>A bracket drawn as it looks for this rarity; "not shown" for Hidden.</summary>
    UIElement Pill(FilterItem item, string rarity, FilterShelf shelf)
    {
        if (shelf is FilterShelf.Hidden or FilterShelf.AsIs or FilterShelf.New) return Words(shelf switch { FilterShelf.Hidden => "not shown", FilterShelf.New => "the game's label", _ => "as the filter has it" }, "SmallText", colour: "OnSurfaceFaint");
        var (kind, group) = FilterStyles.Group(item, rarity);
        return new DropLabel { Look = AsItFalls(Editor.LookOf(kind, group, shelf), rarity), Words = shelf.ToString(), Rarity = rarity, Scale = 0.36 };
    }

    /// <summary>The chips that split out a part, the sentence that says what it does, and its button.</summary>
    StackPanel SplitChips(FilterItem item)
    {
        var s = new StackPanel();
        var group = "BasePop" + Guid.NewGuid().ToString("N");
        var sentence = Words("", "SmallText", colour: "OnSurfaceMuted");
        sentence.VerticalAlignment = VerticalAlignment.Center;
        sentence.Margin = new Thickness(14, 0, 0, 0);
        var go = new Button { Content = "Split it out", Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(18, 7, 18, 7), VerticalAlignment = VerticalAlignment.Center };
        var tiers = new List<RadioButton>();

        void Say()
        {
            sentence.Text = PartSentence(item, _pick);
            go.IsEnabled = _pick.Rarities.Count > 0 && (_pick.Level != null || _pick.Tier != null && _pick.Rarities.Any(r => r != "Normal"));
            var tiered = item.HasTiers && _pick.Rarities.Any(r => r != "Normal");
            foreach (var t in tiers) t.IsEnabled = tiered;
        }

        // Rarity: several at once.
        var rarities = ChipRow("Rarity");
        foreach (var r in GearRarities(item))
        {
            var chip = new ToggleButton { Content = Word(r), Style = (Style)FindResource("ChipToggle"), IsChecked = _pick.Rarities.Contains(r) };
            chip.Checked += (_, _) => { _pick.Rarities.Add(r); Say(); };
            chip.Unchecked += (_, _) => { _pick.Rarities.Remove(r); Say(); };
            ((Panel)rarities.Children[1]).Children.Add(chip);
        }
        s.Children.Add(rarities);

        // Item level from: in maps only; campaign drops all lie under 65.
        if (_place == FilterPlace.Maps)
        {
            var levels = ChipRow("Item level from");
            foreach (var l in PartLevels.Append(FilterSplit.LevelOf(item)).Distinct().OrderBy(l => l ?? 0))
            {
                var chip = new RadioButton { Content = l?.ToString() ?? "any", GroupName = group + "L", Style = (Style)FindResource("ChipToggle"), IsChecked = _pick.Level == l };
                chip.Checked += (_, _) => { _pick.Level = l; Say(); };
                ((Panel)levels.Children[1]).Children.Add(chip);
            }
            s.Children.Add(levels);
        }

        // Tiers from: magic and rare gear only (a white one has no tier).
        if (item.HasTiers)
        {
            var row = ChipRow("Tiers from");
            foreach (var t in new int?[] { null, 2, 3, 4, 5 })
            {
                var chip = new RadioButton { Content = t?.ToString() ?? "any", GroupName = group + "T", Style = (Style)FindResource("ChipToggle"), IsChecked = _pick.Tier == t };
                chip.Checked += (_, _) => { _pick.Tier = t; Say(); };
                tiers.Add(chip);
                ((Panel)row.Children[1]).Children.Add(chip);
            }
            s.Children.Add(row);
        }

        // Into the bracket.
        var into = ChipRow("Into the bracket");
        foreach (var shelf in FilterShelves.Choices)
        {
            var chip = new RadioButton { Content = shelf.ToString(), GroupName = group + "S", Style = (Style)FindResource("ChipToggle"), IsChecked = _pick.Shelf == shelf };
            chip.Checked += (_, _) => { _pick.Shelf = shelf; Say(); };
            ((Panel)into.Children[1]).Children.Add(chip);
        }
        s.Children.Add(into);

        var end = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(go, Dock.Left);
        end.Children.Add(go);
        end.Children.Add(sentence);
        s.Children.Add(end);
        go.Click += async (_, _) => await SplitOutAsync(item);
        Say();
        return s;
    }

    /// <summary>A row of chips with its name on the left.</summary>
    Grid ChipRow(string name)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var t = Words(name, "SmallText", colour: "OnSurfaceMuted");
        t.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(t);
        var chips = new WrapPanel();
        Grid.SetColumn(chips, 1);
        g.Children.Add(chips);
        return g;
    }

    /// <summary>What the part does in words: "Magic Dueling Wands of item level 82 and up, tier 4 or 5, go to Great. Every other Dueling Wand stays as its row sets it."</summary>
    string PartSentence(FilterItem item, PartPick pick)
    {
        if (pick.Rarities.Count == 0) return "Pick a rarity.";
        var tiered = item.HasTiers && pick.Rarities.Any(r => r != "Normal");
        if (pick.Level == null && (pick.Tier == null || !tiered)) return _place == FilterPlace.Maps ? "Pick an item level or a tier: a part with neither is the whole base, which is dragged instead." : "Pick a tier: a part without one is the whole base, which is dragged instead.";
        var which = GearRarities(item).Where(pick.Rarities.Contains).Select(r => Word(r).ToLowerInvariant()).ToList();
        var who = which.Count switch { 1 => which[0], 2 => $"{which[0]} and {which[1]}", _ => $"{which[0]}, {which[1]} and {which[2]}" };
        var limits = new List<string>();
        if (pick.Level is { } l) limits.Add($"of item level {l} and up");
        if (pick.Tier is { } t && tiered) limits.Add(t == 5 ? "tier 5" : $"tier {t} to 5" + (pick.Rarities.Contains("Normal") ? " (white ones have no tier)" : ""));
        var goes = pick.Shelf == FilterShelf.Hidden ? "are not shown" : $"go to {pick.Shelf}";
        return $"{char.ToUpperInvariant(who[0])}{who[1..]} {item.Name}s {string.Join(", ", limits)}, {goes}. Every other {item.Name} stays as its row sets it.";
    }

    /// <summary>Adds the part picked to each rarity picked, then draws the pop-up again.</summary>
    async Task SplitOutAsync(FilterItem item)
    {
        var pick = _pick;
        var changes = GearRarities(item).Where(pick.Rarities.Contains).Select(r =>
        {
            var part = new FilterPart(pick.Level, r == "Normal" || !item.HasTiers ? null : pick.Tier, pick.Shelf);
            var raw = Editor.RawOf(item.Name, r, _place);
            var to = raw == null ? new FilterWish(item.Name, r, _place, FilterShelf.AsIs) { OnlyParts = true, Parts = [part] } : raw with { Parts = raw.WithPart(part) };
            return (Part: part, Change: new FilterChange(item.Name, r, _place, to) { WithParts = true });
        }).Where(x => (x.Part.FromLevel != null || x.Part.FromTier != null) && FilterDrops.Ordinary(Editor.Items!.ByName[item.Name], x.Change.Rarity, _place).Any(x.Part.Covers))
          .Select(x => x.Change).ToList();
        if (changes.Count == 0) { Say($"No {item.Name} falls {PlaceWords} in that part."); return; }
        var words = PartSentence(item, pick);
        await Apply($"{item.Name}: a part split out - {words[..words.IndexOf('.')]} {PlaceWords}", changes);
        RedrawBasePop();
    }

    /// <summary>A Delete button: its word in red, apart from the pop-up's one red square X, which only closes it.</summary>
    Button DeleteButton(string words, string tip) => new()
    {
        Style = (Style)FindResource("CompactButton"), Content = words, Foreground = (Brush)FindResource("VerdictWorse"), Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center, ToolTip = tip,
    };

    static bool SameLimits(FilterPart a, FilterPart b) => (a.FromLevel, a.FromTier) == (b.FromLevel, b.FromTier);

    /// <summary>"magic and rare", "white, magic and rare".</summary>
    static string RarityWords(IReadOnlyList<string> rarities)
    {
        var w = rarities.Select(r => Word(r).ToLowerInvariant()).ToList();
        return w.Count switch { 1 => w[0], 2 => $"{w[0]} and {w[1]}", _ => $"{string.Join(", ", w.Take(w.Count - 1))} and {w[^1]}" };
    }

    /// <summary>
    /// Where another part of the same rarity takes some of this part's drops: " - the 81+ T4-5 part takes item level 81 and up, tiers 4 and 5, to Good". The
    /// parts stand narrowest first and a part wins for the drops it covers (his T142 = A), so a wider part keeps only what the narrower ones leave.
    /// </summary>
    string TakenWords(FilterItem item, string rarity, FilterPart part)
    {
        if (Editor.RawOf(item.Name, rarity, _place) is not { Parts.Count: > 1 } raw || Editor.Items?.ByName.GetValueOrDefault(item.Name) is not { } full) return "";
        var taken = FilterDrops.Ordinary(full, rarity, _place).Where(part.Covers).Select(raw.PartOf).OfType<FilterPart>().Where(p => !SameLimits(p, part)).Distinct().ToList();
        return string.Concat(taken.Select(p => $" - the {p.Short} part takes {p.Words}, to {FilterSplit.Words(p.Shelf)}"));
    }

    /// <summary>Deletes a part's tile: the part of these limits, from each rarity the tile holds, in one change; then draws the pop-up again.</summary>
    async Task DeletePartAsync(FilterItem item, FilterPart part, IEnumerable<string> only)
    {
        await Apply($"{item.Name}: the part {part.Words} taken back {PlaceWords}", only.Select(r => Editor.RawOf(item.Name, r, _place)).OfType<FilterWish>()
            .Select(w => new FilterChange(w.Item, w.Rarity, w.Place, w with { Parts = [.. (w.Parts ?? []).Where(p => !SameLimits(p, part))] }) { WithParts = true }).ToList());
        RedrawBasePop();
    }

    /// <summary>Takes one part back into the whole base.</summary>
    async Task RemovePartAsync(FilterItem item, string rarity, FilterPart part)
    {
        if (Editor.RawOf(item.Name, rarity, _place) is not { } raw) return;
        await Apply($"{Word(rarity)} {item.Name}: the part {part.Words} taken back {PlaceWords}",
            [new FilterChange(item.Name, rarity, _place, raw with { Parts = [.. (raw.Parts ?? []).Where(p => p != part)] }) { WithParts = true }]);
        RedrawBasePop();
    }
}
