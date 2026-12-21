using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

// Round 79 - the Modifiers tab redrawn as T152's design 1 (Dillon 12-19 17:51 UTC: "I think the first one's the best one for T152") on T151's layout
// (17:26 UTC: "thats good but can we make it prettier its a bit clunky looking maybe give me some more designs"). His 17:04 UTC words set the goal: "It's
// just too hard to actually go view like items and their bases and the modifiers that can even apply to them ... it's very clear like what's in what and
// what things can drop for it. Like ours is very like pretty, but it's not very efficient in terms of like seeing all the categories. I'd like to
// implement as well like an eye level search. So like if you look with the modifiers in POE2DB, you can set like minimum eye level and maximum eye level
// so that you can try and narrow down mods. ... I don't want all the currency there." His 12-06 words on the rows still hold: "I like the ones with the
// tags. The tags are quite nice." / "if we could do like a faint bubbling around them ... because some things are multiple lines".
// What is here: the class's bases as a strip of tiles (a click shows what that base can roll), the item level range (a slider with two knobs and two
// boxes), the section tabs, and the rows - each section's prefixes and suffixes side by side, each modifier in a faint bubble with its tags as named
// chips, the tier it shows, a dot per tier (lit inside the range, white for the tier shown) and its poe2db weight; a click opens its tiers under it.
// The 5x5 cards (TM15) and the detail beside them are gone: T151's option A, which his "thats good" kept, "REPLACES your 12-06 five-by-five grid of
// cards (TM15 ...) and today's right-hand panel".

/// <summary>
/// A row of the Modifiers grid: a prefix on the left and a suffix on the right (either may be empty), or two of one side when only one side shows.
/// Its Cards are the row's modifiers left to right, so every grid helper that walks CardRow walks these too.
/// </summary>
public sealed record PairRow(FamilyRow? Left, FamilyRow? Right) : CardRow(Both(Left, Right), 2)
{
    static IReadOnlyList<object> Both(FamilyRow? left, FamilyRow? right) => new object?[] { left, right }.OfType<object>().ToList();
}

/// <summary>A section's two column titles: "PREFIXES 12" over the left, "SUFFIXES 14" over the right.</summary>
public sealed record ColumnsHead(string LeftTitle, string LeftCount, string RightTitle, string RightCount);

/// <summary>One of his groupings (Common, Uncommon ... Not sorted yet) at the head of each column with its count there; a column with none of it is empty.</summary>
public sealed record GroupPair(string LeftName, string LeftCount, string RightName, string RightCount)
{
    public bool HasLeft => LeftName.Length > 0;
    public bool HasRight => RightName.Length > 0;
}

/// <summary>A grouping's heading across the whole width (one side shown: its modifiers fill both columns).</summary>
public sealed record GroupHead(string Name, string CountText);

/// <summary>The foot of an open section: the bottom of its glass card (its band is the top, its rows the middle).</summary>
public sealed record SectionFoot(string Section);

/// <summary>A section's tab over the rows: its name and count; underlined while it is the section at the top of the rows.</summary>
public sealed class SectionTab(string name, string countText) : INotifyPropertyChanged
{
    bool _current;
    public string Name { get; } = name;
    public string CountText { get; } = countText;
    public bool IsCurrent
    {
        get => _current;
        set { if (_current == value) return; _current = value; PropertyChanged?.Invoke(this, new(nameof(IsCurrent))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A base of the class in the strip over the rows ("All bases" when Base is null): its art and drop level; picked, the rows show what it can roll.</summary>
public sealed class BaseTile : Pickable
{
    public BaseInfo? Base { get; init; }
    public HashSet<string> Tags { get; init; } = new(StringComparer.Ordinal);
    public string Name => Base?.Name ?? "All bases";
    public string Art => Base?.Art ?? "";
    public string LevelText => Base is { DropLevel: > 0 } b ? b.DropLevel.ToString(CultureInfo.InvariantCulture) : "";
    public string Tip => Base is { } b ? $"{b.Name} · drops from item level {b.DropLevel}\nA click shows only what it can roll (again: every base)" : "Every base of the class";
}

/// <summary>
/// Two columns side by side, the gap between them; both are drawn the height of the taller - a table's even rows - but while one holds an opened modifier
/// each keeps its own height, so the other column's bubble does not stretch the length of the opened tiers.
/// </summary>
public sealed class PairPanel : Panel
{
    public double Gap { get; set; } = 20;

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 900 : available.Width;
        var column = Math.Max(0, (width - Gap) / 2);
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(column, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var column = Math.Max(0, (final.Width - Gap) / 2);
        var open = InternalChildren.OfType<ContentPresenter>().Any(c => c.Content is FamilyRow { IsPicked: true });
        var i = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(i * (column + Gap), 0, column, open ? child.DesiredSize.Height : final.Height));
            i++;
        }
        return final;
    }
}

/// <summary>
/// A modifier's lines with their numbers set apart (design 1: the line in the Mod blue, each number or range - "(7-11)", "+30", "-20%" - semi-bold in
/// the text colour), so the rolls read at a glance.
/// </summary>
public static class ModText
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(ModText), new PropertyMetadata("", (o, e) => Fill(o as TextBlock, e.NewValue as string)));

    public static string GetText(DependencyObject o) => (string)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string value) => o.SetValue(TextProperty, value);

    static readonly Regex Numbers = new(@"\(?[+-]?\d[\d.,]*(?:-\d[\d.,]*)?\)?%?", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static void Fill(TextBlock? block, string? text)
    {
        if (block is null) return;
        block.Inlines.Clear();
        text ??= "";
        var strong = Application.Current?.TryFindResource("OnSurface") as Brush;
        var at = 0;
        foreach (Match m in Numbers.Matches(text))
        {
            if (m.Index > at) block.Inlines.Add(new Run(text[at..m.Index]));
            var run = new Run(m.Value) { FontWeight = FontWeights.SemiBold };
            if (strong is not null) run.Foreground = strong;
            block.Inlines.Add(run);
            at = m.Index + m.Length;
        }
        if (at < text.Length) block.Inlines.Add(new Run(text[at..]));
    }
}

public partial class CompendiumView
{
    static string NumText(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    // ---- the rows ----

    /// <summary>
    /// The Modifiers grid's rows: a section's band, and while it is open its column titles, his groupings at the head of each column (Base modifiers),
    /// and the modifiers two by two - prefix beside suffix; with only one side shown (the Prefixes / Suffixes switch, or a section of one side) its
    /// modifiers fill both columns; the Other kind last, two by two.
    /// CLAUDE-CHOICE(compendium-pairs-aligned): the two columns are cut into rows together - the n-th prefix beside the n-th suffix, a grouping starting
    /// on the same row in both (T151's picture has each column run on by itself) - so the list stays virtualized row by row | IMPLIES: a column with fewer
    /// modifiers in a grouping has empty room under it before the next grouping; two bubbles side by side are one height.
    /// </summary>
    static List<object> ModRows(IReadOnlyList<CardGroup> groups, ISet<string> folded)
    {
        var rows = new List<object>();
        var live = groups.Where(g => g.Items.Count > 0).ToList();
        static List<FamilyRow> Of(IEnumerable<CardGroup> gs, string side) => gs.SelectMany(g => g.Items).OfType<FamilyRow>().Where(f => f.Side == side).Distinct().ToList();
        foreach (var section in live.GroupBy(g => g.Section))
        {
            var inSection = section.ToList();
            var subs = inSection.Select(x => x.Sub).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (section.Key.Length > 0)
            {
                // the band's words as before (GridRows): each sub-section with its count, else each side's
                var note = subs.Count > 0
                    ? string.Join(" · ", subs.Select(n => $"{NumText(inSection.Where(x => x.Sub == n).SelectMany(x => x.Items).Distinct().Count())} {n}"))
                    : string.Join(" · ", inSection.Select(x => $"{NumText(x.Items.Count)} {x.Title.ToLowerInvariant()}"));
                rows.Add(new SectionBand(section.Key, NumText(inSection.SelectMany(x => x.Items).Distinct().Count()), note, folded.Contains(section.Key)));
                if (folded.Contains(section.Key)) continue;
            }
            var prefixes = Of(inSection, "prefix");
            var suffixes = Of(inSection, "suffix");
            var others = Of(inSection, "other");
            var keys = subs.Count > 0 ? subs : [""];
            if (prefixes.Count > 0 && suffixes.Count > 0)
            {
                rows.Add(new ColumnsHead(prefixes.Count == 1 ? "PREFIX" : "PREFIXES", NumText(prefixes.Count), suffixes.Count == 1 ? "SUFFIX" : "SUFFIXES", NumText(suffixes.Count)));
                foreach (var sub in keys)
                {
                    var inSub = inSection.Where(g => g.Sub == sub).ToList();
                    var p = Of(inSub, "prefix");
                    var s = Of(inSub, "suffix");
                    if (p.Count + s.Count == 0) continue;
                    if (sub.Length > 0) rows.Add(new GroupPair(p.Count > 0 ? sub : "", NumText(p.Count), s.Count > 0 ? sub : "", NumText(s.Count)));
                    for (var i = 0; i < Math.Max(p.Count, s.Count); i++) rows.Add(new PairRow(i < p.Count ? p[i] : null, i < s.Count ? s[i] : null));
                }
            }
            else if (prefixes.Count + suffixes.Count > 0)
            {
                var side = prefixes.Count > 0 ? "prefix" : "suffix";
                var all = prefixes.Count > 0 ? prefixes : suffixes;
                rows.Add(new GridHeader(side == "prefix" ? (all.Count == 1 ? "PREFIX" : "PREFIXES") : (all.Count == 1 ? "SUFFIX" : "SUFFIXES"), NumText(all.Count)));
                foreach (var sub in keys)
                {
                    var list = Of(inSection.Where(g => g.Sub == sub), side);
                    if (list.Count == 0) continue;
                    if (sub.Length > 0) rows.Add(new GroupHead(sub, NumText(list.Count)));
                    for (var i = 0; i < list.Count; i += 2) rows.Add(new PairRow(list[i], i + 1 < list.Count ? list[i + 1] : null));
                }
            }
            if (others.Count > 0)
            {
                rows.Add(new GridHeader("OTHER", NumText(others.Count)));
                for (var i = 0; i < others.Count; i += 2) rows.Add(new PairRow(others[i], i + 1 < others.Count ? others[i + 1] : null));
            }
            if (section.Key.Length > 0) rows.Add(new SectionFoot(section.Key));
        }
        return rows;
    }

    // ---- the keys ----

    /// <summary>
    /// The rows' keys (as the cards' were, compendium-card-keys): Left / Right the modifier before / after (across the two columns, then on), Up / Down
    /// the one above / below in the same column, Home / End the first / last, Enter opens the picked one (the first when none), Escape closes it.
    /// </summary>
    void FamilyKeys(KeyEventArgs e)
    {
        if (FamilyGrid.ItemsSource is not List<object> rows) return;
        var spots = new List<(int Row, int Column, FamilyRow Card)>();
        for (var i = 0; i < rows.Count; i++)
            if (rows[i] is PairRow p)
            {
                if (p.Left is { } l) spots.Add((i, 0, l));
                if (p.Right is { } r) spots.Add((i, 1, r));
            }
        if (spots.Count == 0 && e.Key != Key.Escape)
        {
            e.Handled = KeysOpenSection(e.Key); // every section folded: a key opens one (compendium-keys-open-section)
            return;
        }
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
            case Key.Escape:
                PickFamily(null);
                e.Handled = true;
                return;
            default: return;
        }
        e.Handled = true;
        next = Math.Clamp(next, 0, spots.Count - 1);
        PickFamily(spots[next].Card, next);
    }

    // ---- the section tabs ----

    readonly List<SectionTab> _sectionTabs = [];

    /// <summary>
    /// The tabs over the rows, one per section the filter leaves, in the rows' order, with their counts.
    /// CLAUDE-CHOICE(compendium-section-tabs): a tab's click opens its section (folded ones too) and brings its band to the top; the tab of the section at
    /// the top is underlined as the rows scroll; the bands still fold and open as before (his 12-07 words: every section starts folded) | IMPLIES: the
    /// tabs are a way to jump, not a second fold; a folded section's tab still shows.
    /// </summary>
    void FillSectionTabs(IReadOnlyList<CardGroup> groups)
    {
        var current = _sectionTabs.FirstOrDefault(t => t.IsCurrent)?.Name;
        _sectionTabs.Clear();
        foreach (var section in groups.Where(g => g.Items.Count > 0 && g.Section.Length > 0).GroupBy(g => g.Section))
            _sectionTabs.Add(new SectionTab(section.Key, NumText(section.SelectMany(g => g.Items).Distinct().Count())) { IsCurrent = section.Key == current });
        if (_sectionTabs.Count > 0 && !_sectionTabs.Any(t => t.IsCurrent)) _sectionTabs[0].IsCurrent = true;
        SectionTabs.ItemsSource = null;
        SectionTabs.ItemsSource = _sectionTabs;
        // T166: compendium-lists-rise (CompendiumView.Uniques.cs) - a tab is known by its class and section, so the filter drawing them again moves nothing
        Theme.Motion.RiseNew(SectionTabs, "compendium SectionTabs", t => t is SectionTab x ? _class?.Id + " / " + x.Name : t);
        SectionTabsBar.Visibility = _sectionTabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    void MarkCurrentSection(string? name)
    {
        if (name is null) return;
        SectionTab? now = null;
        foreach (var tab in _sectionTabs)
        {
            if (tab.Name == name && !tab.IsCurrent) now = tab;
            tab.IsCurrent = tab.Name == name;
        }
        // the one-line tabs (compendium-section-tabs-one-line): the current one is scrolled into sight
        if (now is not null && SectionTabs.ItemContainerGenerator.ContainerFromItem(now) is FrameworkElement box)
            box.BringIntoView(new Rect(-40, 0, box.ActualWidth + 80, box.ActualHeight));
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

    void SectionTab_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SectionTab tab }) return;
        OpenSection(tab.Name);
        BringSectionToTop(tab.Name);
        FamilyGrid.Focus();
        e.Handled = true;
    }

    /// <summary>Scrolls the rows so the section's band is at their top (after the rows are made again).</summary>
    void BringSectionToTop(string name) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (FamilyGrid.ItemsSource is not List<object> rows || FindChild<VirtualizingStackPanel>(FamilyGrid) is not { } stack) return;
        var at = rows.FindIndex(r => r is SectionBand b && b.Name == name);
        if (at < 0) return;
        stack.BringIndexIntoViewPublic(at);
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            if (FindChild<ScrollViewer>(FamilyGrid) is { } viewer && FamilyGrid.ItemContainerGenerator.ContainerFromIndex(at) is FrameworkElement row)
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset + row.TransformToAncestor(viewer).Transform(new Point()).Y);
            MarkCurrentSection(name);
        });
    });

    // ---- the base strip ----

    readonly BaseTile _allBases = new() { IsPicked = true };
    BaseTile? _pickedBase;
    Func<TierRow, bool>? _onPickedBase;

    /// <summary>
    /// The class's bases in the strip over the rows, by drop level (the same bases the class counts: GameModRolls.IsSpecialRow left out), "All bases"
    /// first and picked. keepId: the class shown again (the picker's catalogue read after it) keeps the base he picked.
    /// CLAUDE-CHOICE(compendium-base-strip): T151's picture's - each base's art with its drop level; a click shows only the modifiers with a tier that can
    /// roll on that base (its tiers that cannot are faded, its dots unlit), a click on it again or on "All bases" shows every base's | IMPLIES: on a class
    /// whose bases differ (Str / Dex / Int body armours) a base's own rows show; on Spears every base rolls the same.
    /// </summary>
    void FillBaseStrip(ModClass cls, string? keepId)
    {
        var bases = cls.IsEvery || _index?.Set.Bases is not { } file ? [] :
            file.Bases.Where(b => b.Class == cls.Id && !GameModRolls.IsSpecialRow(b)).OrderBy(b => b.DropLevel).ThenBy(b => b.Name, StringComparer.Ordinal).ToList();
        var tiles = bases.Select(b => new BaseTile { Base = b, Tags = new HashSet<string>(b.Tags, StringComparer.Ordinal) }).ToList();
        BaseStrip.ItemsSource = tiles;
        // T166: compendium-lists-rise (CompendiumView.Uniques.cs) - a tile is known by its base (its tile is made again at every fill)
        Theme.Motion.RiseNew(BaseStrip, "compendium BaseStrip", t => t is BaseTile { Base: { } b } ? b.Id : t);
        AllBasesTile.DataContext = _allBases;
        AllBasesCount.Text = NumText(bases.Count);
        BaseStripRow.Visibility = bases.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BaseScroll.ScrollToHorizontalOffset(0);
        SetPickedBase(keepId is null ? null : tiles.FirstOrDefault(t => t.Base?.Id == keepId), filter: false);
    }

    void BaseTile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BaseTile tile }) return;
        SetPickedBase(tile.Base is null || ReferenceEquals(tile, _pickedBase) ? null : tile, filter: true);
        e.Handled = true;
    }

    void SetPickedBase(BaseTile? tile, bool filter)
    {
        if (_pickedBase is not null) _pickedBase.IsPicked = false;
        _pickedBase = tile;
        if (tile is not null) tile.IsPicked = true;
        _allBases.IsPicked = tile is null;
        _onPickedBase = null;
        if (tile is not null && _index is { } index)
        {
            var known = new Dictionary<string, bool>(StringComparer.Ordinal);
            _onPickedBase = t =>
            {
                if (t.Id.Length == 0) return true; // a catalogue card's tier (no game id): not decided by the base
                if (!known.TryGetValue(t.Id, out var rolls))
                    known[t.Id] = rolls = index.ModById(t.Id) is not { } mod || CompendiumIndex.RollsOnBase(mod, tile.Tags) != false;
                return rolls;
            };
        }
        BaseNote.Text = tile is null ? "" : $"what {tile.Name} can roll";
        BaseNote.Visibility = tile is null ? Visibility.Collapsed : Visibility.Visible;
        if (filter) ApplyModFilter();
    }

    void BaseArt_Loaded(object sender, RoutedEventArgs e) => BaseArt(sender);
    void BaseArt_Changed(object sender, DependencyPropertyChangedEventArgs e) => BaseArt(sender);
    void BaseArt(object sender)
    {
        if (sender is Image image)
            ShowArt(image, image.DataContext as BaseTile, t => t.Art.Length > 0 ? GameArtImages.Cached(t.Art) : null,
                t => t.Art.Length > 0 ? GameArtImages.GetAsync(t.Art) : Task.FromResult<ImageSource?>(null), t => "base:" + t.Art);
    }

    void BaseScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        BaseScroll.ScrollToHorizontalOffset(BaseScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    void BaseLeft_Click(object sender, RoutedEventArgs e) => BaseScroll.ScrollToHorizontalOffset(BaseScroll.HorizontalOffset - BaseScroll.ViewportWidth * 0.8);
    void BaseRight_Click(object sender, RoutedEventArgs e) => BaseScroll.ScrollToHorizontalOffset(BaseScroll.HorizontalOffset + BaseScroll.ViewportWidth * 0.8);

    void BaseScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        BaseLeft.IsEnabled = BaseScroll.HorizontalOffset > 0.5;
        BaseRight.IsEnabled = BaseScroll.HorizontalOffset < BaseScroll.ScrollableWidth - 0.5;
        var arrows = BaseScroll.ScrollableWidth > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        BaseLeft.Visibility = arrows;
        BaseRight.Visibility = arrows;
    }

    // ---- the item level range ----

    /// <summary>The range's two ends, kept while the app runs (every class) and never saved; the full range (1 to the top) narrows nothing.</summary>
    int _levelLow = 1, _levelHigh = 82, _levelTop = 82;
    bool _levelHooked;
    readonly DispatcherTimer _levelTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };

    /// <summary>
    /// The range's top: the highest item level a prefix or suffix of the game's files needs (at least 82), set once the data is shown.
    /// CLAUDE-CHOICE(compendium-level-range): the range starts full - 1 to the top - and is kept across classes while the app runs, not saved; a knob
    /// dragged narrows the rows as it moves (after 90 ms still), a number typed in a box and Enter (or leaving the box) sets that end; a range that is
    /// full narrows nothing, so a monster or unique tier above the top is never dimmed | IMPLIES: a new start of the app opens on every tier.
    /// </summary>
    void SetUpLevelRange()
    {
        var mods = _index?.Set.Modifiers?.Mods ?? [];
        var top = mods.Where(m => m.Rolls && m.Generation is "prefix" or "suffix").Select(m => m.Level).DefaultIfEmpty(82).Max();
        var wasFull = _levelHigh >= _levelTop;
        _levelTop = Math.Max(82, top);
        if (wasFull || _levelHigh > _levelTop) _levelHigh = _levelTop;
        _levelLow = Math.Clamp(_levelLow, 1, _levelHigh);
        if (!_levelHooked)
        {
            _levelHooked = true;
            _levelTimer.Tick += (_, _) =>
            {
                _levelTimer.Stop();
                ApplyModFilter();
            };
        }
        LevelRange.Set(1, _levelTop, _levelLow, _levelHigh);
        ShowLevelBoxes();
    }

    /// <summary>The ends as the rows use them: the full range's ends narrow nothing.</summary>
    (int Min, int Max) LevelBounds() => (_levelLow <= 1 ? 0 : _levelLow, _levelHigh >= _levelTop ? int.MaxValue : _levelHigh);

    void LevelRange_Changed(object? sender, EventArgs e)
    {
        _levelLow = LevelRange.Low;
        _levelHigh = LevelRange.High;
        ShowLevelBoxes();
        _levelTimer.Stop();
        _levelTimer.Start();
    }

    void LevelBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        LevelBoxDone();
        e.Handled = true;
    }

    void LevelBox_LostFocus(object sender, RoutedEventArgs e) => LevelBoxDone();

    void LevelBoxDone()
    {
        int Read(TextBox box, int was) => int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 1, _levelTop) : was;
        var low = Read(LevelLowBox, _levelLow);
        var high = Read(LevelHighBox, _levelHigh);
        if (low > high) (low, high) = (high, low);
        var changed = low != _levelLow || high != _levelHigh;
        _levelLow = low;
        _levelHigh = high;
        LevelRange.Set(1, _levelTop, low, high);
        ShowLevelBoxes();
        if (changed) ApplyModFilter();
    }

    void ShowLevelBoxes()
    {
        LevelLowBox.Text = _levelLow.ToString(CultureInfo.InvariantCulture);
        LevelHighBox.Text = _levelHigh.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Claude's check runs only (TestMode, POE2PT_COMPENDIUM_LEVELS=low-high): sets the range as the boxes do. Nothing calls it in his app.</summary>
    void CheckLevels()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_LEVELS") is not { Length: > 0 } ask) return;
        var parts = ask.Split('-', 2);
        if (parts.Length != 2) return;
        LevelLowBox.Text = parts[0];
        LevelHighBox.Text = parts[1];
        LevelBoxDone();
        Log.Info($"Compendium check levels: {_levelLow}-{_levelHigh} - {FamilyCount.Text}");
    }

    /// <summary>Claude's check runs only (TestMode, POE2PT_COMPENDIUM_BASE=<base name>): picks that base in the strip as a click does.</summary>
    void CheckBase()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_BASE") is not { Length: > 0 } name) return;
        if ((BaseStrip.ItemsSource as List<BaseTile>)?.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } tile)
        {
            Log.Info($"Compendium check base: no base \"{name}\"");
            return;
        }
        SetPickedBase(tile, filter: true);
        Log.Info($"Compendium check base: {tile.Name} - {FamilyCount.Text}");
    }
}
