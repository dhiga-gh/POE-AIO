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

// Round 79 - the Modifiers tab redrawn as T152's design 1 (Dillon 12-19 17:51 UTC: "I think the first one's the best one for T152") on T151's layout.
// His 17:04 UTC words set the goal: "It's just too hard to actually go view like items and their bases and the modifiers that can even apply to them ...
// it's very clear like what's in what and what things can drop for it. Like ours is very like pretty, but it's not very efficient in terms of like seeing
// all the categories. I'd like to implement as well like an eye level search. So like if you look with the modifiers in POE2DB, you can set like minimum
// eye level and maximum eye level so that you can try and narrow down mods. ... I don't want all the currency there."
// Since round 151 (T180 take B, CompendiumView.Ledgers.cs) what is here: the class's bases as a drop-down in the header row (a base picked shows what it
// can roll), the item level range (a slider with two knobs and two boxes), a section's pill, and the modifier lines' number styling.

/// <summary>A section's pill over the ledgers: its name and the count the filters leave in it; IsCurrent while it is the section the ledgers show, IsEmpty
/// (dimmed) while the filters leave nothing in it.</summary>
public sealed class SectionTab(string name, string countText) : INotifyPropertyChanged
{
    bool _current, _empty;
    public string Name { get; } = name;
    public string CountText { get; } = countText;
    public bool IsCurrent
    {
        get => _current;
        set { if (_current == value) return; _current = value; PropertyChanged?.Invoke(this, new(nameof(IsCurrent))); }
    }
    public bool IsEmpty
    {
        get => _empty;
        set { if (_empty == value) return; _empty = value; PropertyChanged?.Invoke(this, new(nameof(IsEmpty))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A base of the class in the bases drop-down ("All bases" when Base is null): its art and drop level; picked, the ledgers show what it can roll.</summary>
public sealed class BaseTile : Pickable
{
    public BaseInfo? Base { get; init; }
    public HashSet<string> Tags { get; init; } = new(StringComparer.Ordinal);
    /// <summary>"All bases": the art it shows (the class's first base's) and how many bases the class has.</summary>
    public string AllArt { get; init; } = "";
    public int AllCount { get; init; }
    public string Name => Base?.Name ?? "All bases";
    public string Art => Base?.Art ?? AllArt;
    public string LevelText => Base is { DropLevel: > 0 } b ? b.DropLevel.ToString(CultureInfo.InvariantCulture) : "";
    /// <summary>The drop-down's right-hand words: a base's level, "All bases"' count.</summary>
    public string RightText => Base is null ? AllCount.ToString("N0", CultureInfo.InvariantCulture) : LevelText.Length > 0 ? "level " + LevelText : "";
    public string Tip => Base is { } b ? $"{b.Name} · drops from item level {b.DropLevel}\nA click shows only what it can roll" : "Every base of the class";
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

    // ---- the bases drop-down ----

    BaseTile _allBases = new() { IsPicked = true };
    BaseTile? _pickedBase;
    Func<TierRow, bool>? _onPickedBase;
    List<BaseTile> _baseTiles = [];

    /// <summary>
    /// The class's bases in the header row's drop-down, by drop level (the same bases the class counts: GameModRolls.IsSpecialRow left out), "All bases"
    /// first and picked. keepId: the class shown again (the picker's catalogue read after it) keeps the base he picked.
    /// CLAUDE-CHOICE(compendium-base-strip): a base picked shows only the modifiers with a tier that can roll on that base (its tiers that cannot are
    /// faded), "All bases" every base's | IMPLIES: on a class whose bases differ (Str / Dex / Int body armours) a base's own rows show; on Spears every
    /// base rolls the same.
    /// CLAUDE-CHOICE(base-pick): T180 take B's bases pick - the picked base's art and name (for "All bases" the class's first base's art and "All 37
    /// bases"), a ▾, and a list under it of every base with its art, name and drop level (bases.json holds no level requirement, so "level" is the level
    /// it drops from) | IMPLIES: the strip of tiles is gone; a base is two clicks away instead of one.
    /// </summary>
    void FillBasePick(ModClass cls, string? keepId)
    {
        var bases = cls.IsEvery || _index?.Set.Bases is not { } file ? [] :
            file.Bases.Where(b => b.Class == cls.Id && !GameModRolls.IsSpecialRow(b)).OrderBy(b => b.DropLevel).ThenBy(b => b.Name, StringComparer.Ordinal).ToList();
        _allBases = new BaseTile { IsPicked = true, AllArt = bases.FirstOrDefault(b => b.Art.Length > 0)?.Art ?? "", AllCount = bases.Count };
        _baseTiles = bases.Select(b => new BaseTile { Base = b, Tags = new HashSet<string>(b.Tags, StringComparer.Ordinal) }).ToList();
        BaseList.ItemsSource = new List<BaseTile> { _allBases }.Concat(_baseTiles).ToList();
        BasePickButton.Visibility = bases.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BasePickPopup.IsOpen = false;
        _pickedBase = null;
        SetPickedBase(keepId is null ? null : _baseTiles.FirstOrDefault(t => t.Base?.Id == keepId), filter: false);
    }

    void BasePick_Click(object sender, RoutedEventArgs e)
    {
        BasePickPopup.IsOpen = !BasePickPopup.IsOpen;
        if (!BasePickPopup.IsOpen) return;
        var now = _pickedBase ?? _allBases;
        BaseList.SelectedItem = now;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            BaseList.ScrollIntoView(now);
            (BaseList.ItemContainerGenerator.ContainerFromItem(now) as ListBoxItem)?.Focus();
        });
    }

    void BaseTile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BaseTile tile }) return;
        PickBaseFromList(tile);
        e.Handled = true;
    }

    void BaseList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && BaseList.SelectedItem is BaseTile tile)
        {
            PickBaseFromList(tile);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            BasePickPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    void PickBaseFromList(BaseTile tile)
    {
        BasePickPopup.IsOpen = false;
        SetPickedBase(tile.Base is null ? null : tile, filter: true);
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
        var shown = tile ?? _allBases;
        BasePickArt.DataContext = shown;
        BasePickText.Text = tile is null ? $"All {NumText(_allBases.AllCount)} {(_allBases.AllCount == 1 ? "base" : "bases")}" : tile.Name;
        BasePickButton.ToolTip = tile is null ? "Pick a base: the ledgers show only what it can roll" : $"{tile.Name}: the ledgers show only what it can roll (pick All bases for every base)";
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

    /// <summary>Claude's check runs only (TestMode, POE2PT_COMPENDIUM_BASE=<base name>): picks that base in the bases drop-down as a click does.</summary>
    void CheckBase()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_BASE") is not { Length: > 0 } name) return;
        if (_baseTiles.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } tile)
        {
            Log.Info($"Compendium check base: no base \"{name}\"");
            return;
        }
        SetPickedBase(tile, filter: true);
        Log.Info($"Compendium check base: {tile.Name} - {FamilyCount.Text}");
    }
}
