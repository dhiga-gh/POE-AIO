using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Skills sub-tab (design 14d, its middle list made a grid of rectangles - TM17, Dillon 12-06 16:48: "I actually think this would do better as like
/// a bunch of like rectangles, maybe like a 5x5 grid for both the skills and the support gems rather than a table"): the kinds on the left (every gem,
/// skill / spirit / support / meta gems) with a second menu under them - skill and meta gems by the game's gem-cutting groups, spirit gems by attribute,
/// support gems by the uncut support gem that cuts them ("on the left, there needs to be a second menu here"; T117) - the gems as cards in the middle,
/// under a header per cutting level or as one A to Z list (the two buttons above the grid, T117), each with its skill's icon SQUARE as the game
/// draws it ("the actual icons are like squares, but we've created circles for them"), its name, its tags in colour and its source ("we need to say
/// where their source is from"); a click opens the gem's detail on the right - its tags, its description as the game writes it, its source and other
/// facts, a per-level section for the damage and the tooltip's lines (coming with the game-file update), and its levels (the character level each needs,
/// its cost). Icons: CompendiumView.Art.cs; the groups and the source: CompendiumIndex (GroupsOf, SourceLines, WeaponWords).
/// </summary>
public partial class CompendiumView
{
    GemRow? _pickedGem;
    static readonly GemGroup AllGroups = new("All", -1, 0);

    void FillSkills()
    {
        GemKindList.ItemsSource = _index!.GemKinds;
        GemKindList.SelectedItem = _index.EveryGem; // compendium-new-group-default: "New in 1.0" may sit above it
    }

    void GemKindList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_index is null || GemKindList.SelectedItem is not GemKind kind) return;
        // the second menu: the picked kind's groups, "All" first (none for every gem and the meta gems - one group each)
        var ofKind = _index.Gems.Where(g => kind.Kind.Length > 0 && g.KindKey == kind.Kind).ToList();
        var groups = ofKind.SelectMany(g => g.Groups).GroupBy(x => x).OrderBy(x => x.Key.Order).ThenBy(x => x.Key.Title, StringComparer.OrdinalIgnoreCase)
            .Select(x => new GemGroup(x.Key.Title, x.Key.Order, x.Count())).ToList();
        List<GemGroup> menu = groups.Count > 1 ? [AllGroups with { Count = ofKind.Count }, .. groups] : [];
        GemGroupTitle.Text = kind.Kind switch
        {
            "active" or "meta" => "BY GEM CUTTING GROUP", "spirit" => "BY ATTRIBUTE", "support" => "BY UNCUT SUPPORT GEM", _ => "GROUPS",
        };
        GemGroupNote.Text = kind.Kind switch
        {
            "active" => "The game's own groups for cutting each gem; a gem the game lists in two is in both. A skill not cut from a gem is under its one " +
                        "weapon, Any weapon, or Other skills.",
            "meta" => "The game's own groups for cutting each gem; a gem the game lists in two is in both.",
            "spirit" => "The attributes each spirit gem needs. Spirit gems are the cut gems at the levels only persistent buffs are cut at (4, 8 and 14) - " +
                        "the game's files do not name them.",
            "support" => "The uncut support gem that cuts each support, from the game's files.",
            _ => "",
        };
        GemGroupPanel.Visibility = menu.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        GemGroupList.ItemsSource = menu;
        // T166 (his pick A: "the lists that appear at once rise in like the others"): the second menu's groups rise as the grid's cards do, each known by
        // its kind and name (compendium-lists-rise, CompendiumView.Uniques.cs).
        Theme.Motion.RiseNew(GemGroupList, "compendium GemGroupList", g => g is GemGroup x ? kind.Kind + " / " + x.Name : g);
        GemGroupList.SelectedIndex = menu.Count > 0 ? 0 : -1;
        ApplyGemFilter();
    }

    void GemGroupList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyGemFilter();

    /// <summary>"Cutting level" or "Name" picked above the grid (T117).</summary>
    void GemSort_Checked(object sender, RoutedEventArgs e) => ApplyGemFilter();

    void ApplyGemFilter()
    {
        if (_index is null || GemKindList.SelectedItem is not GemKind kind) return;
        var watch = Stopwatch.StartNew();
        var words = SearchWords(Skills);
        var group = GemGroupList.SelectedItem as GemGroup;
        var shown = _index.Gems.Where(g => (kind.IsNew ? g.IsNew : kind.Kind.Length == 0 || g.KindKey == kind.Kind)
                                           && (group is null || group.Order < 0 || g.Groups.Any(x => x.Title == group.Name))
                                           && PassesMarks(g.IsNew, g.IsChanged)
                                           && CompendiumIndex.Matches(g.Search, words)).ToList();
        // CLAUDE-CHOICE(compendium-gem-grid-groups): "All" shows the groups one under another - every gem by its kind, skill gems by gem cutting group,
        // spirit gems by attribute, supports by the uncut support gem's tier - in the second menu's order, A to Z inside each cutting level | IMPLIES: a
        // picked group shows its levels alone, with no band.
        // "New in 1.0" (T116) is grouped as "Every gem" is: by kind.
        var outer = (kind.Kind.Length == 0 || kind.IsNew
                ? shown.Select(g => (Key: (KindOrder(g.KindKey), KindTitle(g.KindKey)), Gem: g))
                : shown.SelectMany(g => g.Groups.Where(x => group is null || group.Order < 0 || x.Title == group.Name).Select(x => (Key: x, Gem: g))))
            .GroupBy(p => p.Key, p => p.Gem).OrderBy(g => g.Key.Item1).ThenBy(g => g.Key.Item2, StringComparer.OrdinalIgnoreCase).ToList();
        // T117 (Dillon 12-10 18:43 UTC: "for skill gems that are cut, can we put like little section headers for their like the gem level cutting? So if
        // it's like a cut from uncut gem level 1, everyone that's 1 is like in a section, and that's how we order it" / "Maybe we could add buttons at the
        // top as like sort by gem cutting level and then sort by name. Like if we could do both"): by cutting level, each group's gems under a header per
        // uncut level, level 1 up, the gems not cut from a gem last - with more than one group, each group a band holding its levels; by name, one A to Z
        // list, each gem once.
        // CLAUDE-CHOICE(compendium-gem-sort-default): the page opens sorted by cutting level, and the two buttons serve every kind (supports too) |
        // IMPLIES: "Name" is one click away; the pick is not kept between starts.
        List<CardGroup> cards;
        var byLevel = GemSortName?.IsChecked != true;
        var title = (group is { Order: >= 0 } ? group.Name : kind.Name).ToUpperInvariant();
        if (!byLevel) cards = [new CardGroup(title, shown.ToList<object>())];
        else
        {
            var bands = outer.Count > 1;
            cards = outer.SelectMany(o => o.GroupBy(g => g.Gem.UncutLevel).OrderBy(l => l.Key == 0 ? int.MaxValue : l.Key)
                .Select(l => new CardGroup(l.Key == 0 ? "Not cut from a gem" : $"Cutting level {l.Key}", l.ToList<object>(), bands ? o.Key.Item2 : ""))).ToList();
        }
        FillGrid(GemGrid, cards, headers: byLevel);
        GemTitle.Text = title;
        GemCount.Text = shown.Count == 1 ? "1 gem" : $"{shown.Count:N0} gems";
        GemEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_pickedGem is not null && !shown.Contains(_pickedGem)) PickGem(null);
        if (FindChild<ScrollViewer>(GemGrid) is { } scroll && _pickedGem is null) scroll.ScrollToTop();
        LogShown($"skills: {kind.Name}{(group is { Order: >= 0 } ? " / " + group.Name : "")} ({shown.Count} gems)", watch, GemGrid);
    }

    static int KindOrder(string kind) => kind switch { "active" => 0, "spirit" => 1, "support" => 2, "meta" => 3, _ => 4 };
    static string KindTitle(string kind) => kind switch
    {
        "active" => "Skill gems", "spirit" => "Spirit gems", "support" => "Support gems", "meta" => "Meta gems", _ => "Other gems",
    };

    void GemCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GemRow row } card) PickGem(row, PlaceOfElement(GemGrid, card));
        GemGrid.Focus();
    }

    void GemDetailClose_Click(object sender, RoutedEventArgs e) => PickGem(null);

    /// <summary>Marks a card picked and shows its detail beside the grid (null: the detail closes and the grid takes the width again).</summary>
    void PickGem(GemRow? gem, int place = -1)
    {
        if (_pickedGem is not null) _pickedGem.IsPicked = false;
        _pickedGem = gem;
        if (gem is not null) gem.IsPicked = true;
        if (gem is null)
        {
            // T166: the detail fades out showing the gem it had; it is emptied once it has gone (ClosePane, compendium-pane-close-fade).
            ClosePane(GemDetailPanel, "compendium gem detail", () =>
            {
                GemDetail.DataContext = null;
                GemLevelPills.SelectedIndex = -1;
            });
        }
        else
        {
            OpenPane(GemDetailPanel);
            GemDetail.DataContext = gem;
            // CLAUDE-CHOICE(compendium-gem-level-pick): the detail opens on the gem's level 1; its level pills pick any other (the top level is the last
            // pill) | IMPLIES: a level's tooltip (cost, cast time, damage, stat lines) is one click away; level 1 is what a new gem shows.
            GemLevelPills.SelectedIndex = gem.HasLevelViews ? 0 : -1;
            Theme.Motion.Switched(GemDetailPanel, "compendium gem detail", gem.Name); // UAN12: another card's detail slides in (keyed by the gem's name, not its card object - F1)
        }
        _gemPlace = gem is null ? -1 : place >= 0 ? place : PlaceIn(GemGrid, gem, _gemPlace);
        if (gem is not null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => ScrollToCard(GemGrid, PlaceIn(GemGrid, gem, _gemPlace)));
    }
}
