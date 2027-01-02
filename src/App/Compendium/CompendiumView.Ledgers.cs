using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Compendium;

// Round 151 - the Modifiers class page rebuilt as T180 take B, "sections as pills, two ledgers" (Dillon 01-02 03:06 UTC, sending its picture: "this one
// best"; 12-29, on the earlier drafts: "I think the one I like the most is the second one, which is B. But can we try it a couple different other ways? But
// like the same format."). One header row holds the class, its bases (a drop-down), the item level, every tag (12-20 05:48: "Not optional to show all the
// tags. We have to show all the tags."), the search and an ⓘ; the class's sections are pills - a pill picks the section the ledgers show; the picked
// section's prefixes fill the left ledger and its suffixes the right one, the other kinds a ledger under them; one status line closes the card.
// The section bands that folded, their pinned band and the strip of base tiles (round 79) are gone.

/// <summary>A row of a ledger: its modifier, whether it is a shaded (alternate) row, its place among the rows shown, and its columns' shares.</summary>
public sealed class LedgerRow
{
    // CLAUDE-CHOICE(ledger-column-widths): the two ledgers split the width 760 : 831 (the picture's); inside a ledger the star gutter is 24, the tiers 52
    // and the weight 56, and the rest is shared between the lines and the tags - prefixes 1.27 : 1 (the picture's 348 : 262 - their tags run longer),
    // suffixes 2.8 : 1 (505 : 176), a ledger across the whole width 2.2 : 1 | IMPLIES: every column grows and shrinks with the pane; a suffix with four
    // or more tags wraps them onto a second line at 1920 px; at 1280 px the lines wrap more.
    public static readonly GridLength LeftLedger = new(760, GridUnitType.Star), RightLedger = new(831, GridUnitType.Star);
    public static readonly GridLength Gutter = new(24), TierWidth = new(52), WeightWidth = new(56);
    public static readonly GridLength PrefixText = new(1.27, GridUnitType.Star), PrefixTags = new(1, GridUnitType.Star);
    public static readonly GridLength SuffixText = new(2.8, GridUnitType.Star), SuffixTags = new(1, GridUnitType.Star);
    public static readonly GridLength WideText = new(2.2, GridUnitType.Star), WideTags = new(1, GridUnitType.Star);

    public required FamilyRow Family { get; init; }
    public bool Alt { get; init; }
    public GridLength TextShare { get; init; }
    public GridLength TagsShare { get; init; }

    /// <summary>The tiers inside the item level range (and on the base picked): "T1–T6", "T1"; "–" when none is (the row is dimmed).</summary>
    public string TierRange { get; init; } = "";

    /// <summary>
    /// The modifier's lines as the row shows them, a hybrid's joined with " / ".
    /// CLAUDE-CHOICE(ledger-hybrid-one-line): a hybrid's lines are one text joined with " / " that wraps (the picture's), not a line each as the bubbles had
    /// | IMPLIES: a hybrid row is as short as its words allow; the " / " is in the lines' blue (ModText sets apart only the numbers).
    /// </summary>
    public string Lines => Family.ShownLines.Replace("\n", " / ");

    /// <summary>No poe2db number to show ("n/e", "–"): the weight is drawn faint.</summary>
    public bool WeightFaint => Family.ShownWeight is "n/e" or "–";

    internal static string TierRangeOf(FamilyRow f)
    {
        if (f.Tiers.Count == 0) return "";
        var dots = f.Dots; // lowest tier first, T1 last (FamilyRow.Compute)
        int first = -1, last = -1;
        for (var k = 0; k < f.Tiers.Count; k++)
        {
            if (dots.Count != f.Tiers.Count || !dots[f.Tiers.Count - 1 - k].InRange) continue;
            if (first < 0) first = k;
            last = k;
        }
        if (first < 0) return "–";
        return first == last ? f.Tiers[first].Tier : f.Tiers[first].Tier + "–" + f.Tiers[last].Tier;
    }
}

/// <summary>A row of the two ledgers side by side: a prefix's cell and a suffix's (a LedgerRow, the shorter ledger's LedgerNote, or nothing).
/// Its Cards are its modifiers left to right, so the grid helpers that walk CardRow (GridCards, PlaceIn, ScrollToCard) walk these too.</summary>
// CLAUDE-CHOICE(ledger-virtualized): the two ledgers are one virtualizing list of paired rows (the prefix and the suffix at the same place share a row),
// so one scroll moves both and only the rows in sight are drawn | IMPLIES: a row is as tall as the taller of its two sides (a three-line prefix leaves
// white space beside a one-line suffix); the two sides never scroll apart.
public sealed record LedgerPair(object? Left, object? Right) : CardRow(Both(Left, Right), 2)
{
    static IReadOnlyList<object> Both(object? left, object? right) =>
        new[] { left, right }.OfType<LedgerRow>().Select(r => (object)r.Family).ToList();
}

/// <summary>A ledger row across the whole width: one side shown, or the OTHER ledger under the two.</summary>
public sealed record LedgerWide(LedgerRow Row) : CardRow([Row.Family], 1);

/// <summary>The muted line where the shorter ledger ends ("all 8 prefixes of Base modifiers shown · the suffix side runs on to its 20").</summary>
public sealed record LedgerNote(string Text);

/// <summary>The OTHER ledger's band under the two ledgers: "OTHER 12 | TAGS | TIERS | WEIGHT".</summary>
public sealed record LedgerHead(string Title, string CountText, string Section);

/// <summary>The thin line between the Abyssal Lords' chips and the class's tags in the header row.</summary>
public sealed class TagDivider;

public partial class CompendiumView
{
    /// <summary>The section each class shows, as he picked it (by the class's Id, "*" for "Every modifier"), kept while the app runs.</summary>
    readonly Dictionary<string, string> _sectionPicks = new(StringComparer.Ordinal);

    /// <summary>The section the ledgers show now, and every modifier the filters leave in every section (in the pills' order).</summary>
    string _shownSection = "";
    List<FamilyRow> _shownFamilies = [];

    string ClassKey => _class is null ? "" : _class.IsEvery ? "*" : _class.Id;

    /// <summary>
    /// The section the class opens on: the one he picked in it before, else "Base modifiers" when the class has it, else its first.
    /// CLAUDE-CHOICE(ledger-first-pill): "Base modifiers" first, else the first pill; his pick is kept per class (by its Id) while the app runs, never saved
    /// | IMPLIES: flicking between two classes keeps the section he looked at in each; a new start opens every class on Base modifiers.
    /// </summary>
    string WantedSection(IReadOnlyList<string> sections)
    {
        if (_sectionPicks.TryGetValue(ClassKey, out var his) && sections.Contains(his)) return his;
        return sections.Contains(CompendiumIndex.BaseSection) ? CompendiumIndex.BaseSection : sections.FirstOrDefault() ?? "";
    }

    /// <summary>The ledgers and the pills for the modifiers the filters leave (ApplyModFilter): the section shown, its rows in the two ledgers (or one,
    /// with a side picked), the OTHER ledger under them, the status line.</summary>
    void ShowLedgers(List<FamilyRow> shown, List<string> sections, string side, Stopwatch watch)
    {
        var order = sections.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i, StringComparer.Ordinal);
        var subOrder = CompendiumIndex.SubOrder();
        int Rank(FamilyRow f) => f.Subs.Count == 0 ? 0 : f.Subs.Select(n => subOrder.IndexOf(n) is var i and >= 0 ? i : int.MaxValue).Min();
        static int SideRank(FamilyRow f) => f.Side switch { "prefix" => 0, "suffix" => 1, _ => 2 };
        // CLAUDE-CHOICE(ledger-pick-order): the list the voice agent and the check runs pick from (PickableFamilies) reads as the page does - the pills left
        // to right, and in each section the prefix ledger top to bottom, then the suffix ledger, then OTHER | IMPLIES: "the first one" is the top-left row.
        _shownFamilies = [.. shown.Select((f, i) => (f, i)).OrderBy(x => order.GetValueOrDefault(x.f.Section, int.MaxValue)).ThenBy(x => SideRank(x.f))
            .ThenBy(x => Rank(x.f)).ThenBy(x => x.i).Select(x => x.f)];
        var counts = shown.GroupBy(f => f.Section).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var wanted = WantedSection(sections);
        // CLAUDE-CHOICE(ledger-search-moves-pill): a search, a tag, the item level, a base or a side that leaves the picked section empty shows the first
        // pill with rows instead; his pick is kept, so it shows again once it has rows | IMPLIES: typing "life" on Base modifiers stays there while it has a
        // life row; on a section with none the ledgers move to the first that has one, and clearing the search brings his section back.
        var section = counts.GetValueOrDefault(wanted) > 0 ? wanted : sections.FirstOrDefault(s => counts.GetValueOrDefault(s) > 0) ?? wanted;
        var sectionChanged = section != _shownSection;
        _shownSection = section;

        // the rows of the section: his groupings' order (Base modifiers), then the families' own (side, then A to Z)
        // CLAUDE-CHOICE(ledger-rows-order): inside a section the rows keep round 79's order - his groupings (Common, Uncommon ... Not sorted yet) first to
        // last, A to Z inside each - with no heading row for a grouping (the picture has none) | IMPLIES: the Base modifiers ledgers read Common first; a
        // grouping's name is not shown on the page.
        var rows = shown.Where(f => f.Section == section).Select((f, i) => (f, i)).OrderBy(x => Rank(x.f)).ThenBy(x => x.i).Select(x => x.f).ToList();
        var pre = rows.Where(f => f.Side == "prefix").ToList();
        var suf = rows.Where(f => f.Side == "suffix").ToList();
        var oth = rows.Where(f => f.Side == "other").ToList();

        static LedgerRow Row(FamilyRow f, int i, GridLength text, GridLength tags) =>
            new() { Family = f, Alt = i % 2 == 1, TextShare = text, TagsShare = tags, TierRange = LedgerRow.TierRangeOf(f) };
        static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        var items = new List<object>();
        // CLAUDE-CHOICE(ledger-other-under): in Both the OTHER ledger runs across the whole width under the two (its own band); a section with only other
        // kinds, or a side picked, shows one ledger across the width under one band | IMPLIES: Orb of Sacrifice or Corrupted read as one wide ledger.
        var pair = side.Length == 0 && pre.Count + suf.Count > 0;
        if (pair)
        {
            for (var i = 0; i < Math.Max(pre.Count, suf.Count) + 1; i++)
            {
                object? left = i < pre.Count ? Row(pre[i], i, LedgerRow.PrefixText, LedgerRow.PrefixTags) : i == pre.Count && pre.Count < suf.Count ? EndNote(pre.Count, "prefix", suf.Count, "suffix") : null;
                object? right = i < suf.Count ? Row(suf[i], i, LedgerRow.SuffixText, LedgerRow.SuffixTags) : i == suf.Count && suf.Count < pre.Count ? EndNote(suf.Count, "suffix", pre.Count, "prefix") : null;
                if (left is null && right is null) break;
                items.Add(new LedgerPair(left, right));
            }
            if (oth.Count > 0)
            {
                items.Add(new LedgerHead("OTHER", N(oth.Count), section));
                items.AddRange(oth.Select((f, i) => new LedgerWide(Row(f, i, LedgerRow.WideText, LedgerRow.WideTags))));
            }
        }
        else
        {
            var one = side switch { "prefix" => pre, "suffix" => suf, "other" => oth, _ => oth };
            items.AddRange(one.Select((f, i) => new LedgerWide(Row(f, i, LedgerRow.WideText, LedgerRow.WideTags))));
        }
        LedgerNote EndNote(int n, string kind, int m, string other)
        {
            string Plural(string k, int c) => c == 1 ? k : k + "es";
            // CLAUDE-CHOICE(ledger-end-note): the shorter ledger ends with the picture's muted line; a ledger with none says "no prefixes in <section>";
            // two ledgers of one length have no line | IMPLIES: the empty room under the shorter ledger is explained in words.
            return new LedgerNote(n == 0
                ? $"no {Plural(kind, 0)} in {section} · the {other} side holds its {N(m)}"
                : $"all {N(n)} {Plural(kind, n)} of {section} shown · the {other} side runs on to its {N(m)}");
        }

        // the bands: two side by side, or one across the width
        PairBand.Visibility = pair ? Visibility.Visible : Visibility.Collapsed;
        WideBand.Visibility = pair ? Visibility.Collapsed : Visibility.Visible;
        BandLeftTitle.Text = pre.Count == 1 ? "PREFIX" : "PREFIXES";
        BandLeftCount.Text = N(pre.Count);
        BandRightTitle.Text = suf.Count == 1 ? "SUFFIX" : "SUFFIXES";
        BandRightCount.Text = N(suf.Count);
        var wide = side switch { "prefix" => ("PREFIXES", pre.Count), "suffix" => ("SUFFIXES", suf.Count), _ => ("OTHER", oth.Count) };
        BandWideTitle.Text = wide.Item1;
        BandWideCount.Text = N(wide.Item2);

        FamilyGrid.Tag = null;
        FamilyGrid.ItemsSource = items;
        // UAN5: rows new to the ledgers rise (a new section, a wider search); a row is known by its modifiers, the band and the end's line by their section
        Theme.Motion.RiseNew(FamilyGrid, "compendium ledgers", row => row switch
        {
            CardRow r => r.Cards,
            LedgerHead h => "head " + h.Section,
            LedgerNote n => "note " + section + " " + n.Text,
            _ => row,
        });
        if (sectionChanged && FindChild<ScrollViewer>(FamilyGrid) is { } viewer) viewer.ScrollToTop();
        FamilyEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        FillPills(sections, counts, section);
        LogLedgers(section, pre.Count, suf.Count, oth.Count, sections.Count, pair ? "two ledgers" : side.Length > 0 ? side + " ledger" : "one ledger", watch);
    }

    // ---- the pills ----

    readonly List<SectionTab> _sectionTabs = [];

    /// <summary>
    /// The class's sections as pills, in the sections' order ("New in 1.0" first where it is), each with the count the filters leave in it.
    /// CLAUDE-CHOICE(ledger-pills-all-sections): every section of the class stays a pill whatever the filters; its count is its rows under them (the
    /// search's matches while a search is on) and a pill left with none is dimmed; with a "New in 1.0" / "Changed in 1.0" box ticked the two copy sections
    /// ("New in 1.0", "New unique modifiers") are no pills (their rows are in their own sections) | IMPLIES: the pills do not jump about as he types.
    /// </summary>
    void FillPills(List<string> sections, Dictionary<string, int> counts, string picked)
    {
        _sectionTabs.Clear();
        foreach (var s in sections)
        {
            var n = counts.GetValueOrDefault(s);
            _sectionTabs.Add(new SectionTab(s, NumText(n)) { IsCurrent = s == picked, IsEmpty = n == 0 });
        }
        SectionTabs.ItemsSource = null;
        SectionTabs.ItemsSource = _sectionTabs;
        // T166: compendium-lists-rise (CompendiumView.Uniques.cs) - a pill is known by its class and section, so the filter drawing them again moves nothing
        Theme.Motion.RiseNew(SectionTabs, "compendium SectionTabs", t => t is SectionTab x ? _class?.Id + " / " + x.Name : t);
        SectionTabsBar.Visibility = _sectionTabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_sectionTabs.FirstOrDefault(t => t.IsCurrent) is { } now && SectionTabs.ItemContainerGenerator.ContainerFromItem(now) is FrameworkElement box && box.IsVisible)
                box.BringIntoView(new Rect(-40, 0, box.ActualWidth + 80, box.ActualHeight));
        });
    }

    void SectionTab_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SectionTab tab }) return;
        PickSection(tab.Name);
        FamilyGrid.Focus();
        e.Handled = true;
    }

    /// <summary>A pill picked (his click, the agent's pick of a row in another section, a check run): the ledgers show that section.</summary>
    void PickSection(string section)
    {
        if (section.Length == 0 || _class is null) return;
        _sectionPicks[ClassKey] = section;
        ApplyModFilter();
    }

    /// <summary>Claude's check runs (POE2PT_COMPENDIUM_SECTION / _OPEN, CompendiumView.xaml.cs): picks the pill of that name, any case; false when none.</summary>
    bool PickSectionNamed(string name)
    {
        var hit = _families.Select(f => f.Section).FirstOrDefault(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase));
        if (hit is null) return false;
        PickSection(hit);
        return true;
    }

    void SectionScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        SectionScroll.ScrollToHorizontalOffset(SectionScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    void SectionLeft_Click(object sender, RoutedEventArgs e) => SectionScroll.ScrollToHorizontalOffset(SectionScroll.HorizontalOffset - SectionScroll.ViewportWidth * 0.8);
    void SectionRight_Click(object sender, RoutedEventArgs e) => SectionScroll.ScrollToHorizontalOffset(SectionScroll.HorizontalOffset + SectionScroll.ViewportWidth * 0.8);

    void SectionScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        SectionLeft.IsEnabled = SectionScroll.HorizontalOffset > 0.5;
        SectionRight.IsEnabled = SectionScroll.HorizontalOffset < SectionScroll.ScrollableWidth - 0.5;
        var arrows = SectionScroll.ScrollableWidth > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        SectionLeft.Visibility = arrows;
        SectionRight.Visibility = arrows;
    }

    // ---- the rows: a click, the keys, the bands over them ----

    /// <summary>A click on a row: opens its tiers under it, or closes them when it is the open one (as a card's click did - round 79).</summary>
    void LedgerRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LedgerRow row }) return;
        if (ReferenceEquals(row.Family, _pickedFamily)) PickFamily(null);
        else PickFamily(row.Family, PlaceIn(FamilyGrid, row.Family, -1));
        FamilyGrid.Focus();
    }

    /// <summary>
    /// The rows' keys (as the cards' were, compendium-card-keys): Left / Right the modifier before / after (the prefix, then the suffix beside it, then
    /// on), Up / Down the one above / below in the same ledger, Home / End the first / last, Enter opens the picked one (the first when none), Escape
    /// closes it.
    /// </summary>
    void FamilyKeys(KeyEventArgs e)
    {
        if (FamilyGrid.ItemsSource is not List<object> rows) return;
        var spots = new List<(int Row, int Column, FamilyRow Card)>();
        for (var i = 0; i < rows.Count; i++)
            switch (rows[i])
            {
                case LedgerPair p:
                    if (p.Left is LedgerRow l) spots.Add((i, 0, l.Family));
                    if (p.Right is LedgerRow r) spots.Add((i, 1, r.Family));
                    break;
                case LedgerWide w:
                    spots.Add((i, 2, w.Row.Family));
                    break;
            }
        if (e.Key == Key.Escape)
        {
            PickFamily(null);
            e.Handled = true;
            return;
        }
        if (spots.Count == 0) return;
        var at = _pickedFamily is null ? -1 : PlaceIn(FamilyGrid, _pickedFamily, _familyPlace);
        int Vertical(int step)
        {
            if (at < 0) return 0;
            var (row, column, _) = spots[at];
            for (var i = at + step; i >= 0 && i < spots.Count; i += step)
                if (spots[i].Row != row && spots[i].Column == column) return i;
            return at;
        }
        int next;
        switch (e.Key)
        {
            case Key.Left: next = at - 1; break;
            case Key.Right: next = at + 1; break;
            case Key.Up: next = Vertical(-1); break;
            case Key.Down: next = at < 0 ? 0 : Vertical(1); break;
            case Key.Home: next = 0; break;
            case Key.End: next = spots.Count - 1; break;
            case Key.Enter: next = Math.Max(at, 0); break;
            default: return;
        }
        e.Handled = true;
        next = Math.Clamp(next, 0, spots.Count - 1);
        PickFamily(spots[next].Card, next);
    }

    bool _ledgerScrollHooked;

    /// <summary>The bands over the rows end where the rows do: the list's scroll bar, when it shows, is left out of the bands' width too.</summary>
    void HookLedgerScroll()
    {
        if (_ledgerScrollHooked || FindChild<ScrollViewer>(FamilyGrid) is not { } viewer) return;
        _ledgerScrollHooked = true;
        viewer.ScrollChanged += (_, _) =>
        {
            var bar = Math.Max(0, viewer.ActualWidth - viewer.ViewportWidth);
            if (Math.Abs(LedgerBands.Margin.Right - bar) > 0.5) LedgerBands.Margin = new Thickness(0, 0, bar, 0);
        };
    }

    // ---- the header row: the tags' fit, the search box's place, the ⓘ ----

    /// <summary>
    /// CLAUDE-CHOICE(ledger-head-wrap): when every tag fits on the header row with the search box at least 150 px wide, the tags take their own width and
    /// the search box the rest (the picture's row); when they do not, the tags move to a line of their own under the row, across its whole width, and the
    /// search box keeps its own width at the row's right end | IMPLIES: at 1920 px the row reads as the picture; on a narrower window the header is two
    /// lines (the tags' line, then the pills) and the ledgers about 30 px shorter, never a tall column of chips squeezed beside the search box.
    /// </summary>
    void FitModHead() => FitModHead(false);

    /// <param name="settle">after a class change: lay the row out first, so the new class's title, bases pick and tags are measured, not the last class's</param>
    void FitModHead(bool settle)
    {
        if (settle) ModHeadRow.UpdateLayout();
        if (ModHeadRow.ActualWidth <= 0) return;
        double Used(FrameworkElement el) => el.Visibility == Visibility.Collapsed ? 0 : el.ActualWidth + el.Margin.Left + el.Margin.Right;
        var fixedWidth = Used(FamilyTitle) + Used(BasePickButton) + Used((FrameworkElement)LevelRange.Parent) + 9 + Used(ModInfo) + ModSearchSlot.Margin.Right;
        ModTagsDock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tags = ModTagsDock.DesiredSize.Width; // DesiredSize holds the dock's margin
        var fits = ModHeadRow.ActualWidth - fixedWidth >= tags + 150;
        if (fits == (Grid.GetRow(ModTagsDock) == 0)) return;
        Grid.SetRow(ModTagsDock, fits ? 0 : 1);
        Grid.SetColumn(ModTagsDock, fits ? 4 : 0);
        Grid.SetColumnSpan(ModTagsDock, fits ? 1 : 7);
        ModTagsDock.Margin = fits ? new Thickness(0, 0, 6, 0) : new Thickness(0, 8, 0, 0);
        ModTagsDivider.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
        ModTagsColumn.Width = fits ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        ModSearchColumn.Width = fits ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
    }

    void ModHeadRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitModHead();
    }

    /// <summary>
    /// The Compendium's one search box: in the Modifiers header row while Modifiers shows, in the Compendium's head row on every other sub-tab.
    /// CLAUDE-CHOICE(ledger-search-moves): the same box (its words per sub-tab, its timer, the voice agent's typing) is moved between the two places -
    /// never a second box - and in the header row it is 30 px tall (its padding 38,5,14,5; 38,8,14,8 in the head row) | IMPLIES: the head row shows no
    /// search box on Modifiers; full screen hides it as before (FullScreen.cs hides SearchArea wherever it is).
    /// </summary>
    void PlaceSearchBox(bool inClassRow)
    {
        Decorator to = inClassRow ? ModSearchSlot : HeadSearchHost;
        if (ReferenceEquals(SearchArea.Parent, to)) return;
        if (SearchArea.Parent is Decorator from) from.Child = null;
        to.Child = SearchArea;
        SearchBox.Padding = inClassRow ? new Thickness(38, 5, 14, 5) : new Thickness(38, 8, 14, 8);
    }

    /// <summary>The ⓘ's tooltip: the credit to poe2db for the weights (word for word, WeightCreditLine) and the class's counts (every modifier, no filter).</summary>
    void ShowInfo(ModClass cls, string credit)
    {
        var all = _families.DistinctBy(f => (f.Side, f.Text)).ToList();
        int pre = all.Count(f => f.Side == "prefix"), suf = all.Count(f => f.Side == "suffix"), other = all.Count - pre - suf;
        var sections = _families.Select(f => f.Section).Distinct().Count();
        var lines = new List<string>
        {
            cls.IsEvery ? "Every modifier in the game's files" : $"{cls.Name}: {cls.Bases} {(cls.Bases == 1 ? "base" : "bases")} · the modifiers any of them can roll",
            $"{sections} {(sections == 1 ? "section" : "sections")} · {pre} {(pre == 1 ? "prefix" : "prefixes")} · {suf} {(suf == 1 ? "suffix" : "suffixes")} · {other} other",
        };
        if (credit.Length > 0) lines.Add(credit);
        ModInfo.ToolTip = new TextBlock { Text = string.Join("\n", lines), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    }

    // ---- Claude's check runs only ----

    bool _pillWalkStarted;

    /// <summary>
    /// CLAUDE-CHOICE(ledger-check-pills): POE2PT_COMPENDIUM_PILLS=&lt;seconds&gt;[;&lt;class&gt;], Claude's check runs only (TestMode): that long after the check
    /// request (the page settled), picks the class named (if any), then each pill of the class in turn, 1.5 s apart, as his click does, and the first
    /// pill again - each draw logs its "Compendium ledgers" line, so a section's show time is measured on a page at rest | IMPLIES: nothing in his app.
    /// </summary>
    void CheckPillWalk()
    {
        if (!TestMode || _pillWalkStarted || Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_PILLS") is not { Length: > 0 } ask) return;
        _pillWalkStarted = true;
        var parts = ask.Split(';', 2);
        var wait = double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 10;
        var step = -1;
        List<string> names = [];
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(wait) };
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromSeconds(1.5);
            if (step == -1)
            {
                step = 0;
                if (parts.Length > 1 && parts[1].Trim().Length > 0)
                {
                    var classWatch = Stopwatch.StartNew();
                    CheckPickClass(parts[1].Trim());
                    LogShown($"the check's class pick {parts[1].Trim()}", classWatch, FamilyGrid);
                    return;
                }
            }
            if (step == 0) names = _sectionTabs.Select(t => t.Name).ToList();
            if (step > names.Count) { timer.Stop(); return; }
            PickSection(names.Count == 0 ? "" : names[step % names.Count]);
            step++;
        };
        timer.Start();
    }

    /// <summary>
    /// CLAUDE-CHOICE(ledger-check-line): Claude's check runs only (TestMode): "Compendium ledgers: ..." in the log each time the ledgers are drawn - the
    /// class, the section, each ledger's rows, the pills, and the time from the filter's start until the frame after they were drawn | IMPLIES: nothing in
    /// his app; the time is a check run's, off screen.
    /// </summary>
    void LogLedgers(string section, int pre, int suf, int other, int pills, string layout, Stopwatch watch)
    {
        HookLedgerScroll();
        if (!TestMode || !FamilyGrid.IsVisible) return;
        var name = _class?.Name ?? "";
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            EventHandler? drawn = null;
            drawn = (_, _) =>
            {
                CompositionTarget.Rendering -= drawn;
                var made = FindChild<VirtualizingStackPanel>(FamilyGrid)?.Children.Count ?? 0;
                Log.Info($"Compendium ledgers: {name} · {section} · prefixes {pre} · suffixes {suf} · other {other} shown ({layout}, {made} rows drawn) · "
                         + $"{pills} pills · shown in {watch.ElapsedMilliseconds} ms");
            };
            CompositionTarget.Rendering += drawn;
        });
    }
}
