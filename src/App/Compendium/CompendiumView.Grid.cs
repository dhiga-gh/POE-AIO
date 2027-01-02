using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Compendium;

// The Compendium's grids of cards (TM15 / TM17, Dillon 12-06 16:48: "I think it'd do better as like a five-by-5 table. Again, maybe it doesn't be 5x5
// exactly, but like a table with multiple things for it all." / "I actually think this would do better as like a bunch of like rectangles, maybe like a
// 5x5 grid for both the skills and the support gems rather than a table."). One way for both grids: the cards are cut into rows of as many as fit the
// grid's width, with a header row over each group, in a list virtualized row by row - only the rows on screen are made, so the 3,000-odd families of
// "Every modifier" or the 1,075 gems never hold the window's thread.

/// <summary>A group's title row in a grid: "PREFIXES" and its count.</summary>
public sealed record GridHeader(string Title, string CountText);

/// <summary>One row of a grid: its cards (FamilyRow or GemRow, each drawn by its own template) and how many columns the row is cut into.</summary>
public record CardRow(IReadOnlyList<object> Cards, int Columns);

/// <summary>A group of cards under one title.</summary>
public sealed record CardGroup(string Title, IReadOnlyList<object> Items, string Section = "", string Sub = "");

/// <summary>A sub-section's heading inside a section: "Base modifiers" holds his groupings (Common, Uncommon ... Not sorted yet), each one of these.</summary>
public sealed record SubSectionHead(string Name, string CountText, string Note);

/// <summary>
/// A section's heading band in a grid (UCM1, Dillon 12-06 21:47 UTC: "Can we have sections for like base modifiers and like all the different kinds of
/// sections we have for the modifiers? Like, I think without it, it's just too hard to read it. It's just like a wall of text."): its name, its card
/// count, a note ("28 prefixes · 29 suffixes") and whether it is folded.
/// </summary>
public sealed record SectionBand(string Name, string CountText, string Note, bool Folded)
{
    /// <summary>The fold arrow (Segoe Fluent: ChevronRight folded, ChevronDown open).</summary>
    public string Chevron => Folded ? "" : "";
}

public partial class CompendiumView
{
    // CLAUDE-CHOICE(compendium-card-width): a card is at least 270 px wide (8 apart); the columns are as many as fit - 5 across in a 1920 x 1080 window
    // with the detail closed, 3 with it open, 1-2 in the narrowest window | IMPLIES: the grid reflows as the window or the detail changes; a card never
    // narrows below 270 px.
    const double CardMinWidth = 270, CardGap = 8;

    /// <summary>His folded sections (by name): a band's click folds or opens one (the Skills grid's; since round 151 the Modifiers page has pills, not
    /// bands - CompendiumView.Ledgers.cs).</summary>
    readonly HashSet<string> _foldedSections = new(StringComparer.Ordinal);

    static int ColumnsFor(double width) => width <= 0 ? 5 : Math.Max(1, (int)((width - 14 + CardGap) / (CardMinWidth + CardGap))); // 14: the scrollbar

    /// <summary>
    /// The groups cut into rows of the one virtualized list: a section's band when the groups' Section changes (its groups' rows left out while it is
    /// folded), a group's header row (always with <paramref name="headers"/> - the Skills page's cutting levels, T117; else when its section has more
    /// than one group, or, with no sections, when there is more than one group), and its cards' rows.
    /// </summary>
    static List<object> GridRows(IReadOnlyList<CardGroup> groups, int columns, bool headers, ISet<string> folded)
    {
        var rows = new List<object>();
        var live = groups.Where(g => g.Items.Count > 0).ToList();
        string? section = null, sub = null;
        static string N(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var g in live)
        {
            var inSection = live.Where(x => x.Section == g.Section).ToList();
            if (g.Section.Length > 0 && g.Section != section)
            {
                // A section with sub-sections names each with its count; else each group (Prefixes / Suffixes / Other). A card two sub-sections hold
                // (a modifier in two of his groupings) is counted once in the band.
                var subs = inSection.Select(x => x.Sub).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                var note = subs.Count > 0
                    ? string.Join(" · ", subs.Select(n => $"{N(inSection.Where(x => x.Sub == n).SelectMany(x => x.Items).Distinct().Count())} {n}"))
                    : string.Join(" · ", inSection.Select(x => $"{N(x.Items.Count)} {x.Title.ToLowerInvariant()}"));
                rows.Add(new SectionBand(g.Section, N(inSection.SelectMany(x => x.Items).Distinct().Count()), note, folded.Contains(g.Section)));
                sub = null;
            }
            section = g.Section;
            if (g.Section.Length > 0 && folded.Contains(g.Section)) continue;
            if (g.Sub.Length > 0 && g.Sub != sub)
            {
                var inSub = inSection.Where(x => x.Sub == g.Sub).ToList();
                rows.Add(new SubSectionHead(g.Sub, N(inSub.SelectMany(x => x.Items).Distinct().Count()),
                    string.Join(" · ", inSub.Select(x => $"{N(x.Items.Count)} {x.Title.ToLowerInvariant()}"))));
            }
            sub = g.Sub;
            var showHeader = headers || (g.Section.Length > 0 ? inSection.Count > 1 || g.Sub.Length > 0 : live.Count > 1);
            if (showHeader) rows.Add(new GridHeader(g.Title.ToUpperInvariant(), g.Items.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            for (var i = 0; i < g.Items.Count; i += columns)
                rows.Add(new CardRow(g.Items.Skip(i).Take(columns).ToList(), columns));
        }
        return rows;
    }

    /// <summary>Fills a grid: its groups cut to its width now, the columns kept on the grid (Tag) so a width change or a fold cuts again.</summary>
    void FillGrid(ItemsControl grid, IReadOnlyList<CardGroup> groups, bool headers)
    {
        CancelFold(); // a section still folding away (FoldAway) is drawn as it now is at once
        var columns = ColumnsFor(grid.ActualWidth);
        grid.Tag = (groups, headers, columns);
        grid.ItemsSource = GridRows(groups, columns, headers, _foldedSections);
        // UAN5: rows with cards new to the grid rise; a heading is keyed by what it is - its section, sub-section and name, never its counts (F7, R9: two
        // sections' "PREFIXES" are two keys) - so a re-cut, a narrower search or a fold moves nothing. RiseNew reads the rows in order, once each.
        string band = "", sub = "";
        object? KeyOf(object row)
        {
            switch (row)
            {
                case CardRow r: return r.Cards;
                case SectionBand b:
                    band = b.Name;
                    sub = "";
                    return "band " + b.Name;
                case SubSectionHead h:
                    sub = h.Name;
                    return "sub " + band + " / " + h.Name;
                case GridHeader g: return "head " + band + " / " + sub + " / " + g.Title;
                default: return row;
            }
        }
        Theme.Motion.RiseNew(grid, "compendium " + grid.Name, KeyOf);
    }

    /// <summary>A grid's width changed (the window, the detail opening or closing): cut its rows again when the columns differ.</summary>
    void Grid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || sender is not ItemsControl grid || grid == FamilyGrid || grid.Tag is not (IReadOnlyList<CardGroup> groups, bool headers, int columns)) return;
        if (ColumnsFor(grid.ActualWidth) == columns) return;
        FillGrid(grid, groups, headers);
    }

    /// <summary>
    /// A click on a section's band folds it (its cards leave the list, the band stays) or opens it again.
    /// CLAUDE-CHOICE(compendium-section-fold): a band folds or opens on a click, kept by the section's name (the Skills grid's bands; the Modifiers page
    /// has pills since round 151) | IMPLIES: a picked card inside a section folded by a click closes its detail.
    /// </summary>
    void SectionBand_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SectionBand band } element) return;
        ItemsControl? grid = null;
        for (DependencyObject? up = element; up is not null && grid is null; up = System.Windows.Media.VisualTreeHelper.GetParent(up))
            if (up == GemGrid) grid = (ItemsControl)up;
        FinishFold(); // a click while a section still folds away: that fold is drawn done at once
        if (!_foldedSections.Remove(band.Name)) _foldedSections.Add(band.Name);
        void Refill()
        {
            if (grid?.Tag is (IReadOnlyList<CardGroup> groups, bool headers, int _)) FillGrid(grid, groups, headers);
        }
        // T166 (his pick A: "every fold and editor closes as smoothly as it opens"): a section opened rises in (RiseNew, FillGrid); one folded folds away.
        if (grid is null || !_foldedSections.Contains(band.Name) || !FoldAway(grid, band.Name, Refill)) Refill();
        e.Handled = true;
    }

    /// <summary>The rows of a section folding away now (FoldAway), the fill that follows them, and the turn they belong to.</summary>
    readonly List<FrameworkElement> _folding = [];
    Action? _foldRefill;
    int _foldTurn;

    /// <summary>
    /// A section folded by its band's click: its rows on screen ease to nothing and fade (Motion.ExpandOut, 160 ms) while the rows under them move up,
    /// and the grid is filled without them when they have gone (`refill`). False when nothing of the section is on screen (or Performance mode): the
    /// caller fills at once.
    /// CLAUDE-CHOICE(compendium-section-fold-away): the fold is read at once (his folds, the keys), the rows' fill waits for their fold to end; a click on
    /// any band, a search, a class or a width change meanwhile draws the grid as it now is at once | IMPLIES: a folded section's cards close up under
    /// its band like the price check's removed lines; its band shows its folded look (chevron, rounded foot) when the 160 ms end; two quick clicks show
    /// the first fold done at once.
    /// </summary>
    bool FoldAway(ItemsControl grid, string section, Action refill)
    {
        if (Theme.Motion.Limited || !grid.IsVisible || grid.ItemsSource is not List<object> rows) return false;
        var at = rows.FindIndex(r => r is SectionBand b && b.Name == section);
        if (at < 0) return false;
        var going = new List<FrameworkElement>();
        for (var i = at + 1; i < rows.Count && rows[i] is not SectionBand; i++)
            if (grid.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsLoaded: true, IsVisible: true, ActualHeight: > 0 } row) going.Add(row);
        if (going.Count == 0) return false;
        CancelFold();
        var turn = _foldTurn;
        var left = going.Count;
        _folding.AddRange(going);
        _foldRefill = refill;
        foreach (var row in going)
            Theme.Motion.ExpandOut(row, () =>
            {
                if (--left > 0 || turn != _foldTurn) return;
                var then = _foldRefill;
                _foldRefill = null;
                _folding.Clear();
                then?.Invoke();
            });
        return true;
    }

    /// <summary>A fold still moving is drawn done now: its rows put back as they were and the grid filled as it now is.</summary>
    void FinishFold()
    {
        if (_foldRefill is not { } refill) return;
        CancelFold();
        refill();
    }

    /// <summary>A fold still moving is let go (the grid is about to be filled anew): its rows' motion stopped, its fill dropped.</summary>
    void CancelFold()
    {
        _foldTurn++;
        _foldRefill = null;
        foreach (var row in _folding)
        {
            row.BeginAnimation(HeightProperty, null);
            row.BeginAnimation(MarginProperty, null);
            row.BeginAnimation(OpacityProperty, null);
            // ExpandOut's own end (which a stopped motion never reaches) puts these back: a row the new fill reuses takes clicks at once (the rows have no value of their own).
            row.ClearValue(IsHitTestVisibleProperty);
            row.ClearValue(ClipToBoundsProperty);
        }
        _folding.Clear();
    }

    /// <summary>The cards a grid shows now (in its rows' order).</summary>
    static List<object> GridCards(ItemsControl grid) =>
        grid.ItemsSource is List<object> rows ? rows.OfType<CardRow>().SelectMany(r => r.Cards).ToList() : [];

    /// <summary>The picked card's place in each grid's list of cards (F2 of the fresh check: a card his file puts in two groupings is in the list
    /// twice, so a card is found by its place, not by its first index).</summary>
    int _familyPlace = -1, _gemPlace = -1;

    /// <summary>A card's place in the grid's cards: the hint when that place holds it, else its first place (-1 when it is not shown).</summary>
    static int PlaceIn(ItemsControl grid, object card, int hint)
    {
        var cards = GridCards(grid);
        return hint >= 0 && hint < cards.Count && ReferenceEquals(cards[hint], card) ? hint : cards.FindIndex(c => ReferenceEquals(c, card));
    }

    /// <summary>The place of the card a click landed on: its row (the CardRow it was drawn in) and its spot in that row.</summary>
    static int PlaceOfElement(ItemsControl grid, FrameworkElement element)
    {
        CardRow? row = null;
        for (DependencyObject? up = element; up is not null && row is null; up = VisualTreeHelper.GetParent(up))
            if (up is FrameworkElement { DataContext: CardRow r }) row = r;
        if (row is null || grid.ItemsSource is not List<object> rows) return -1;
        var before = 0;
        foreach (var r in rows)
        {
            if (ReferenceEquals(r, row))
            {
                for (var i = 0; i < row.Cards.Count; i++) if (ReferenceEquals(row.Cards[i], element.DataContext)) return before + i;
                return -1;
            }
            if (r is CardRow c) before += c.Cards.Count;
        }
        return -1;
    }

    /// <summary>The list row (CardRow) holding the card at this place.</summary>
    static int RowOfPlace(List<object> rows, int place)
    {
        var before = 0;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i] is CardRow c)
            {
                if (place < before + c.Cards.Count) return i;
                before += c.Cards.Count;
            }
        return -1;
    }

    /// <summary>Brings the card at this place into view (the check runs' picked card; a card kept picked over a new search; a key or a click); in the
    /// Modifiers ledgers, the row holding that modifier.</summary>
    void ScrollToCard(ItemsControl grid, int place)
    {
        if (grid.ItemsSource is not List<object> rows || place < 0) return;
        var row = RowOfPlace(rows, place);
        if (row < 0) return;
        if (grid.ItemContainerGenerator.ContainerFromIndex(row) is FrameworkElement shown) shown.BringIntoView();
        else if (FindChild<VirtualizingStackPanel>(grid) is { } panel) panel.BringIndexIntoViewPublic(row);
    }

    static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T hit) return hit;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>
    /// CLAUDE-CHOICE(compendium-timing-check): Claude's check runs only (TestMode): how long a sub-tab's grid took from the click (or the request) until
    /// the frame after its pane was laid out and drawn - "Compendium timing: ..." in the log; a pane not on screen is not timed (F8 of the round's
    /// check: the start-up fill of a hidden pane was timed) | IMPLIES: nothing in his app; the number in a report is a check run's, off screen.
    /// </summary>
    void LogShown(string what, Stopwatch watch, UIElement? pane = null)
    {
        if (!TestMode || pane is { IsVisible: false }) return;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            EventHandler? drawn = null;
            drawn = (_, _) =>
            {
                System.Windows.Media.CompositionTarget.Rendering -= drawn;
                Log.Info($"Compendium timing: {what} shown in {watch.ElapsedMilliseconds} ms");
            };
            System.Windows.Media.CompositionTarget.Rendering += drawn;
        });
    }

    /// <summary>
    /// The cards answer the keys as the old lists did (F7 of the round's check): Left / Right the card before / after, Up / Down the one a row above /
    /// below, Home / End the first / last, Enter opens the picked card (the first when none), Escape closes the detail.
    /// CLAUDE-CHOICE(compendium-card-keys): an arrow picks the next card and shows its detail at once, as the old list's selection did | IMPLIES: walking
    /// the cards with the keys keeps the detail open beside them.
    /// </summary>
    void Grid_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ItemsControl grid || grid.ItemsSource is not List<object> rows) return;
        if (grid == FamilyGrid) { FamilyKeys(e); return; } // the ledgers' own keys (CompendiumView.Ledgers.cs)
        var cards = rows.OfType<CardRow>().SelectMany(r => r.Cards).ToList();
        if (cards.Count == 0 && e.Key != Key.Escape) return; // Escape still closes the detail below
        var columns = grid.Tag is (IReadOnlyList<CardGroup>, bool, int c) ? c : 1;
        object? picked = grid == FamilyGrid ? _pickedFamily : _pickedGem;
        var at = picked is null ? -1 : PlaceIn(grid, picked, grid == FamilyGrid ? _familyPlace : _gemPlace);
        int next;
        switch (e.Key)
        {
            case Key.Left: next = at - 1; break;
            case Key.Right: next = at + 1; break;
            case Key.Up: next = at - columns; break;
            case Key.Down: next = at < 0 ? 0 : at + columns; break;
            case Key.Home: next = 0; break;
            case Key.End: next = cards.Count - 1; break;
            case Key.Enter: next = Math.Max(at, 0); break;
            case Key.Escape:
                if (grid == FamilyGrid) PickFamily(null); else PickGem(null);
                e.Handled = true;
                return;
            default: return;
        }
        e.Handled = true;
        next = Math.Clamp(next, 0, cards.Count - 1);
        if (cards[next] is FamilyRow family) PickFamily(family, next);
        else if (cards[next] is GemRow gem) PickGem(gem, next);
    }

    /// <summary>
    /// Fits a pane's columns to its width (F2 of the round's check: at a narrow window the fixed 260 + 600 left the grid ~260 px): the left list 260
    /// (200 under 1,300 px), the detail a third of the pane between 340 and 600, and never so wide that the grid falls under one card.
    /// CLAUDE-CHOICE(compendium-narrow-fit): those numbers - a third, 340-600, the list 200 under 1,300 | IMPLIES: at 1920 the detail stays 600 and the
    /// grid 3 across; at a 1000 px window the list is 200, the detail 340 and the grid one card.
    /// </summary>
    void FitPane(FrameworkElement pane, ColumnDefinition left, FrameworkElement detail)
    {
        var width = pane.ActualWidth;
        if (width <= 0) return;
        left.Width = new GridLength(width < 1300 ? 200 : 260);
        var room = width - left.Width.Value - 16 - 16 - CardMinWidth - 14 - 34; // 16 + 16 between, one card, its scrollbar, the section's padding
        detail.Width = Math.Max(280, Math.Min(Math.Clamp(width / 3, 340, 600), room));
    }

    /// <summary>The Modifiers pane has no detail beside its ledgers (the tiers open under a row): only its left list is fitted.</summary>
    void ModifiersPane_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ModifiersPane.ActualWidth > 0) ModsLeftColumn.Width = new GridLength(ModifiersPane.ActualWidth < 1300 ? 200 : 236);
    }
    void SkillsPane_SizeChanged(object sender, SizeChangedEventArgs e) => FitPane(SkillsPane, SkillsLeftColumn, GemDetailPanel);
}
