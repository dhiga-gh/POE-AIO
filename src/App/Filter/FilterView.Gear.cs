using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// Weapons, armour, jewellery, flasks and jewels: a line per base, a bar per rarity. Dillon 12-17 03:42 UTC: "you need to be able to say like which you want to
/// see white, which you want to see with tears on it, and which you don't want to see at all" / "I want to see these all in if there are normals, or I want to see
/// these in magics. I don't want to see these in rares unless they're tier 5, and then or I want to see this unique."
/// </summary>
public partial class FilterView
{
    List<GearRow> _gear = [];
    readonly Dictionary<FilterKind, string> _classes = [];
    GearRow? _gearPicked;
    readonly Dictionary<(FilterKind, FilterPlace, bool), int> _levels = [];

    /// <summary>The lowest required level listed. CLAUDE-CHOICE(gear-from-65): weapons and armour in maps start at 65, everything else at 1 | IMPLIES: low bases of
    /// gear are a typed number away; rings, flasks and jewels fall at every level and are all listed, and so are quivers, whose bases end at 64.</summary>
    int _level
    {
        get => EveryLevel ? 1 : _levels.TryGetValue((_kind, _place, _class == "Quivers"), out var l) ? l : _place == FilterPlace.Maps && _kind is FilterKind.Weapons or FilterKind.Armour && _class != "Quivers" ? 65 : 1;
        set { if (!EveryLevel) _levels[(_kind, _place, _class == "Quivers")] = value; }
    }

    /// <summary>Wands, sceptres and staves list every base, with no level to start from (Dillon 12-18 01:17 UTC: "wands staves dont ahve base 65s because all wands
    /// are the same from level 1" / "same with scepters").</summary>
    bool EveryLevel => FilterItem.IsByBracket(_class);
    int _gearVersion;
    string _gearKey = "";

    string _class
    {
        get => _classes.GetValueOrDefault(_kind) ?? "";
        set => _classes[_kind] = value;
    }

    /// <summary>The game's class name as he says it: "Two Hand Swords" as "Two-handed swords".</summary>
    static string ClassName(string c)
    {
        var s = c.Replace("One Hand ", "One-handed ").Replace("Two Hand ", "Two-handed ");
        return s[0] + s[1..].ToLowerInvariant();
    }

    /// <summary>The kind's classes, the one on screen lit.</summary>
    void ShowClasses()
    {
        // Those in brackets stand together, first.
        var classes = Editor.Items!.Of(_kind).Where(i => i.Drops).GroupBy(i => i.Class).Select(g => (Class: g.Key, Count: g.Count())).OrderBy(c => c.Class switch { "Wands" => 0, "Sceptres" => 1, "Staves" => 2, _ => 3 }).ToList();
        // CLAUDE-CHOICE(gear-one-class): one class at a time, no "all" | IMPLIES: the table stays a page long; all of a kind at once is asked for in words.
        if (classes.All(c => c.Class != _class)) _class = classes[0].Class;
        if (Classes.Tag as string != $"{_kind}")
        {
            Classes.Tag = $"{_kind}";
            Classes.Children.Clear();
            foreach (var (c, _) in classes)
            {
                var b = new RadioButton { Content = PillContent(ClassName(c)), Tag = c, GroupName = "FilterClass", Style = (Style)FindResource("SegmentPill"), Height = 28, Padding = new Thickness(11, 0, 11, 0), Margin = new Thickness(0, 0, 3, 3) };
                b.Checked += (_, _) =>
                {
                    if (_filling || (string)b.Tag == _class) return;
                    _class = (string)b.Tag;
                    ClearPicked();
                    _look = null;
                    GearScroll.ScrollToTop();
                    ShelfScroll.ScrollToTop();
                    ShowKind();
                    ShowSide();
                    Motion.Switched(InBrackets ? Shelves : GearScroll, "filter-class", _class);
                };
                Classes.Children.Add(b);
            }
            Classes.Visibility = classes.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        _filling = true;
        foreach (RadioButton b in Classes.Children) b.IsChecked = (string)b.Tag == _class;
        _filling = false;
        ShowClassDots();
    }

    void ShowGear()
    {
        var items = Editor.Items!;
        _filling = true;
        if (LevelBox.Text != $"{_level}" && !LevelBox.IsKeyboardFocused) LevelBox.Text = $"{_level}";
        _filling = false;

        var maps = _place == FilterPlace.Maps;
        (HeadWhite.Text, HeadMagic.Text, HeadRare.Text) = maps && _kind is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery
            ? ("White, from item level", "Magic, from tier", "Rare, from tier") : maps && _kind == FilterKind.Flasks ? ("White, from item level", "Magic, from item level", "") : ("White", "Magic", "Rare");
        if (!maps) (HeadWhite.Text, HeadMagic.Text, HeadRare.Text) = ("White", "Magic", "Rare");

        var key = $"{_kind}/{_class}/{_level}/{_place}/{_find}/{Editor.Borders.WeaponBasesBelow}";
        if (_gearKey != key || !ReferenceEquals(_gearItems, items))
        {
            (_gearKey, _gearItems) = (key, items);
            FitBars();
            var was = _gearPicked?.Name;
            var weaponLines = WeaponLinesHere();
            // In the campaign a base over area level 64 never falls; the list runs up as he levels, in maps down from the best.
            _gear = items.Of(_kind).Where(i => i.Drops && i.Class == _class && i.DropLevel >= _level && (maps || i.DropLevel <= 64) && Holds(_find, i.Name, string.Join(' ', items.Uniques.GetValueOrDefault(i.Name) ?? [])))
                .OrderBy(SectionOf).ThenBy(i => maps ? -i.DropLevel : i.DropLevel).ThenBy(i => i.Name, StringComparer.Ordinal).Select(i => new GearRow(i, _place, _wide, items.Uniques.GetValueOrDefault(i.Name) ?? [], UnderWeaponLineWords(weaponLines, i))).ToList();
            _gearPicked = _gear.FirstOrDefault(r => r.Name == was);
            if (_gearPicked != null) _gearPicked.Picked = true;
            GearRows.ItemsSource = Sectioned(_gear);
            AlignHead();
            foreach (var (bar, rarity) in Bars())
            {
                var with = _gear.SelectMany(r => r.Cells).Where(c => c.Rarity == rarity).SelectMany(c => c.Items).ToList();
                bar.Cell = with.Count == 0 ? null : new GearCell(with, rarity, _place);
            }
        }
        foreach (var row in _gear) PriceRow(row);
        GearAll.Text = _gear.Count == 1 ? "The one base below" : $"All {_gear.Count} below";
        GearHint.Text = maps && _kind != FilterKind.Jewels ? "lit is shown; click where to start" : "lit is shown";
        ShowBorders();
        GearHead.Visibility = _gear.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        KindWords.Text = (maps ? "Set from where each base shows. Drag down a column to set several." : "What shows up to area level 64.") + " Exceptional ones always show.";
        SayNoneFound(_gear.Count == 0);
        if (_gear.Count == 0 && _find.Length == 0) { NoneFound.Text = $"No {ClassName(_class).ToLowerInvariant()} from level {_level}."; NoneFound.Visibility = Visibility.Visible; }
        _ = FillGearAsync();
    }

    // ---- sections: Dillon 12-17 21:58 UTC: "sorted by eye level, but also by their base type. And if we could build in sections for it, for like the different base
    // types for it all." ----

    /// <summary>Armour by its defences, in this order; a base with none of the three last.</summary>
    static readonly string[] Defences = ["Armour (Str)", "Evasion (Dex)", "Energy shield (Int)", "Armour and evasion (Str/Dex)", "Armour and energy shield (Str/Int)",
        "Evasion and energy shield (Dex/Int)", "Armour, evasion and energy shield", "No defence"];

    /// <summary>The section a base lies in, in the order they are listed: armour by its defences, rings, amulets and belts by whether monsters drop them; weapons,
    /// flasks and jewels have one.</summary>
    /// <summary>A base's defences in a word or two, on its tile in brackets ("Str/Int · level 65"), in the order of Defences.</summary>
    static readonly string[] DefenceWords = ["Str", "Dex", "Int", "Str/Dex", "Str/Int", "Dex/Int", "Str/Dex/Int"];

    static int SectionOf(FilterItem i) => i.Kind switch
    {
        FilterKind.Armour => (i.Armour > 0, i.Evasion > 0, i.EnergyShield > 0) switch
        {
            (true, false, false) => 0, (false, true, false) => 1, (false, false, true) => 2, (true, true, false) => 3, (true, false, true) => 4, (false, true, true) => 5,
            (true, true, true) => 6, _ => 7,
        },
        FilterKind.Jewellery => i.FromMonsters ? 0 : 1,
        _ => 0,
    };

    static string SectionName(FilterItem i) => i.Kind == FilterKind.Jewellery ? i.FromMonsters ? "Dropped by monsters" : "Not dropped by monsters" : Defences[SectionOf(i)];

    /// <summary>The lines the table draws: the bases, with a heading over each section when the class on screen has two or more.</summary>
    static List<object> Sectioned(List<GearRow> rows)
    {
        var sections = rows.GroupBy(r => SectionOf(r.Item)).ToList();
        if (sections.Count < 2) return [.. rows];
        var lines = new List<object>();
        foreach (var s in sections)
        {
            lines.Add(new GearSection(SectionName(s.First().Item), s.Count(), lines.Count == 0));
            lines.AddRange(s);
        }
        return lines;
    }

    FilterItems? _gearItems;
    IEnumerable<(GearBar Bar, string Rarity)> Bars() => [(AllWhite, "Normal"), (AllMagic, "Magic"), (AllRare, "Rare"), (AllUnique, "Unique")];

    /// <summary>Drops every base on screen through the finished filter, beside the window's thread, and lights the bars with what came out.</summary>
    async Task FillGearAsync()
    {
        if (Editor.Made is not { } made) return;
        var version = ++_gearVersion;
        var (rows, place) = (_gear, _place);
        var shown = await Task.Run(() =>
        {
            var sim = new FilterSim(made);
            return rows.SelectMany(r => r.Cells).ToDictionary(c => c, c => (Shows: FilterGear.Shows(sim, c.Items[0], c.Rarity, place), When: FilterWhen.Of(sim, c.Items[0], c.Rarity, place)));
        });
        if (version != _gearVersion || !ReferenceEquals(rows, _gear) || _painting != null) return;
        foreach (var (cell, (shows, when)) in shown)
        {
            var name = cell.Items[0].Name;
            var wish = Editor.WishOf(name, cell.Rarity, place);
            var mine = wish != null;
            // A base split on the brackets view says so, with the bracket of each half; a click on its bar sets the whole base again.
            var raw = Editor.RawOf(name, cell.Rarity, place);
            cell.Set(shows, mine, place == FilterPlace.Campaign && shows[0] == GearShow.Some ? Short(when.Words) : "", $"{Word(cell.Rarity)} {name}: {when.Words}" + Never(cell, shows)
                + (wish is { IsSplit: true } ? $"\nsplit at {wish.FromLevel}: {FilterSplit.Words(wish.Shelf)} from it, {FilterSplit.Words(wish.Below!.Value)} below{(wish.BelowFrom is { } bf ? $" down to item level {bf}" : "")}; a click here sets the whole base again" : "")
                + (raw?.Parts is { Count: > 0 } parts ? "\n" + string.Join("\n", parts.Select(p => $"part: {p.Words} - {FilterSplit.Words(p.Shelf)}; a part wins for its drops")) : "")
                + (raw?.MinLevel is { } floor ? $"\nnothing below item level {floor} (the Min item level column)" : "")
                + (mine ? "\nset by you; Ctrl+right-click puts it back" : "") + "\nright-click: its settings and parts");
        }
        foreach (var row in rows) FillFloor(row);
        var common = _gear.Select(r => r.Floor).Distinct().ToList();
        if (!FloorAll.IsKeyboardFocused) FloorAll.Text = common is [var one] ? one : "";
        FillHead();
    }

    // ---- the minimum item level (Dillon 12-18 05:06 UTC: "So I suggest we add a column to the table that just says minimum eye level and applies to all of
    // them. And like applies to all dueling wands. And then you would set it for each one of them.") ----

    /// <summary>A base's minimum item level and its parts, on its row: the box, its tooltip and the line under it.</summary>
    void FillFloor(GearRow row)
    {
        var item = row.Item;
        var raws = item.RaritiesInBrackets.Select(r => (Rarity: r, Raw: Editor.RawOf(item.Name, r, _place))).ToList();
        var floors = raws.Select(x => x.Raw?.MinLevel).Distinct().ToList();
        row.Floor = floors is [] or [null] ? "" : floors is [{ } one] ? one.ToString() : string.Join("/", floors.Select(f => f?.ToString() ?? "-"));
        row.FloorTip = raws.Count == 0 ? "This base has no white, magic or rare ones"
            : floors is [{ } f] ? $"No white, magic or rare {item.Name} below item level {f} shows {PlaceWords}; exceptional ones still do. Empty it and press Enter to take the minimum away."
            : floors.Count > 1 ? "Not the same for each rarity: " + string.Join(", ", raws.Select(x => $"{Word(x.Rarity).ToLowerInvariant()} {(x.Raw?.MinLevel is { } m ? $"from {m}" : "no minimum")}")) + ". Type a level and press Enter to set all three."
            : $"No minimum. Type an item level and press Enter: no white, magic or rare {item.Name} below it shows {PlaceWords} (exceptional ones still do).";
        var parts = raws.SelectMany(x => (x.Raw?.Parts ?? []).Select(p => (x.Rarity, Part: p))).GroupBy(x => x.Part)
            .Select(g => $"{Together(g.Select(x => Word(x.Rarity).ToLowerInvariant()).ToList())} {g.Key.Short} → {FilterSplit.Words(g.Key.Shelf)}").ToList();
        row.PartsLine = parts.Count == 0 ? "" : (parts.Count == 1 ? "Part split out: " : $"{parts.Count} parts split out: ") + string.Join("  ·  ", parts);
    }

    static string Together(IReadOnlyList<string> words) => words.Count switch { 0 => "", 1 => words[0], _ => $"{string.Join(", ", words.Take(words.Count - 1))} and {words[^1]}" };

    async void Floor_Key(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        if (e.Key == Key.Escape) { e.Handled = true; Refresh(box); Keyboard.ClearFocus(); return; }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await FloorAsync(box);
    }

    async void Floor_Lost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box) await FloorAsync(box);
    }

    /// <summary>The box's text back as the setting has it (a row's box from its row; the one above the table from the rows below).</summary>
    void Refresh(TextBox box)
    {
        if (box == FloorAll) FloorAll.Text = _gear.Select(r => r.Floor).Distinct().ToList() is [var one] ? one : "";
        else box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
    }

    /// <summary>What a box says, set: the row's base, or every base below for the box above the table. Empty: no minimum. A word that is not a level is
    /// put back as it was.</summary>
    async Task FloorAsync(TextBox box)
    {
        var text = box.Text.Trim();
        var rows = box == FloorAll ? _gear : box.DataContext is GearRow r ? [r] : [];
        if (rows.Count == 0) return;
        if (box == FloorAll ? text == (_gear.Select(x => x.Floor).Distinct().ToList() is [var one] ? one : "") : text == rows[0].Floor) return;
        if (text.Length > 0 && !(int.TryParse(text, out var typed) && typed is >= 1 and <= 100)) { Refresh(box); Say($"\"{text}\" is not an item level: type 1 to 100, or nothing for no minimum."); return; }
        await SetFloorAsync(rows, text.Length == 0 ? null : int.Parse(text), box == FloorAll);
        Refresh(box);
    }

    /// <summary>
    /// Sets the minimum item level of each base given, for its white, magic and rare ones at once, where the page is (maps or the campaign).
    /// CLAUDE-CHOICE(min-level-not-uniques): the minimum covers white, magic and rare; a base's uniques keep the Uniques page's tiers | IMPLIES: a unique
    /// Dueling Wand below 81 still shows as its unique tier says.
    /// CLAUDE-CHOICE(min-level-per-place): it is set for the place on screen, as the bars are | IMPLIES: 81 set in maps leaves the campaign's wands showing.
    /// CLAUDE-CHOICE(min-level-all-box): the box above the column sets every base below at once, as the "All below" bars do.
    /// </summary>
    internal async Task SetFloorAsync(IReadOnlyList<GearRow> rows, int? floor, bool all = false)
    {
        var changes = rows.SelectMany(r => FloorChanges(r.Item, floor)).ToList();
        if (changes.Count == 0) return;
        var what = all && rows.Count > 1 ? $"{ClassName(_class)} ({rows.Count})" : rows.Count == 1 ? rows[0].Name : $"{rows.Count} bases";
        await Apply(floor is { } f ? $"{what}: nothing white, magic or rare below item level {f} {PlaceWords}" : $"{what}: no minimum item level {PlaceWords}", changes);
    }

    IEnumerable<FilterChange> FloorChanges(FilterItem item, int? floor)
    {
        foreach (var r in item.RaritiesInBrackets)
        {
            var raw = Editor.RawOf(item.Name, r, _place);
            if (raw?.MinLevel == floor) continue;
            yield return new FilterChange(item.Name, r, _place, raw == null ? new FilterWish(item.Name, r, _place, FilterShelf.AsIs) { OnlyParts = true, MinLevel = floor } : raw with { MinLevel = floor }) { WithParts = true };
        }
    }

    /// <summary>A right-click on a row, off its bars and its box, opens the base's settings and parts (his T142 = A).</summary>
    void GearRow_Right(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || (sender as FrameworkElement)?.DataContext is not GearRow row) return;
        for (var at = e.OriginalSource as DependencyObject; at != null && at != sender; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is GearBar or TextBox) return;
        e.Handled = true;
        OpenBasePop(row.Item);
    }

    void PartsLine_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GearRow row) return;
        e.Handled = true;
        OpenBasePop(row.Item);
    }

    /// <summary>Keeps the line above the table over its columns, whether the list has a scroll bar or not.</summary>
    void GearScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0 || e.ExtentHeightChange != 0) AlignHead();
    }

    void GearScroll_Sized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitBars();
        AlignHead();
    }

    /// <summary>In a narrow window the two sides give way, so the list keeps every column; in the narrowest the right one is there only while it says something.</summary>
    void Page_Sized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitSides();
        // In a low window the three steps leave no room for the kinds: only where the save stands is said then.
        if (_low != Page.ActualHeight < 560) { _low = !_low; if (_host?.Editor.Start != null) ShowLeft(); }
    }

    void FitSides()
    {
        var wide = Page.ActualWidth;
        if (wide <= 0) return;
        // The tab can be clicked before its filter is read (his log 12-17 18:09 and 18:14: a click on it while the app was starting).
        var says = _look != null || _gearPicked != null || _picked.Count > 0 || _changes || _host?.Editor.Proposal != null;
        var (left, side) = wide >= 1600 ? (292, 392) : wide >= 1320 ? (252, 312) : (240, says ? 252 : 0);
        (LeftColumn.Width, SideColumn.Width) = (new GridLength(left), new GridLength(side));
        SideCard.Visibility = side > 0 ? Visibility.Visible : Visibility.Collapsed;
        SideGap.Width = new GridLength(side > 0 ? 16 : 0);
    }

    readonly GearWidths _wide = new();

    /// <summary>The bars as wide as they read best, less when the window is narrow: the names keep their room.</summary>
    void FitBars()
    {
        var steps = _place == FilterPlace.Maps && _kind != FilterKind.Jewels;
        var list = GearScroll.ActualWidth;
        // Under 800 the unique's column keeps only its bar's width, and the names the least they can do with.
        var unique = list is > 0 and < 800 ? 66 : 106;
        // 74: the minimum item level's column.
        var room = list > 0 ? (list - 26 - 174 - 74 - unique) / 3 : 216;
        _wide.Bar = new GridLength(steps ? Math.Clamp(room, 144, 216) : Math.Clamp(room, 112, 128));
        _wide.Unique = new GridLength(unique);
        (Wide1.Width, Wide2.Width, Wide3.Width, Wide4.Width) = (_wide.Bar, _wide.Bar, _wide.Bar, _wide.Unique);
    }

    void AlignHead() => Dispatcher.BeginInvoke(() =>
    {
        // Measured on the bars themselves: the first one drawn in a row against the one over its column. The list is measured from its own place in the page, not
        // where it is drawn: it may still be sliding in.
        if (Under(GearRows).OfType<GearBar>().FirstOrDefault(b => b.Cell != null && b.IsVisible) is not { } bar) return;
        var head = Bars().First(b => b.Rarity == bar.Cell!.Rarity).Bar;
        var off = head.TranslatePoint(new Point(0, 0), GearPage).X - VisualTreeHelper.GetOffset(GearScroll).X - bar.TranslatePoint(new Point(0, 0), GearScroll).X;
        if (Math.Abs(off) > 0.5) GearHead.Margin = new Thickness(0, 0, Math.Max(0, GearHead.Margin.Right + off), 0);
    }, System.Windows.Threading.DispatcherPriority.Loaded);

    static string Short(string words) => words.Replace("up to area level ", "to ").Replace("from area level ", "from ").Replace("area level ", "");
    static string Word(string rarity) => rarity == "Normal" ? "White" : rarity;

    /// <summary>The steps a base never drops in, said in its bar's tooltip: "" when there are none.</summary>
    static string Never(GearCell cell, GearShow[] shows)
    {
        var dark = cell.Steps.Where((_, i) => i < shows.Length && shows[i] == GearShow.Never).Select(s => s.Label == "any" ? "\"any\"" : s.Label).ToList();
        return dark.Count == 0 ? "" : $"\nNo {cell.Items[0].Name} drops below item level {cell.Items[0].DropLevel}, so {string.Join(" and ", dark)} stay dark: from {cell.Items[0].DropLevel} up is every one of it.";
    }

    /// <summary>The line above the table: lit where every base below is; a step none of them drops in stays dark.</summary>
    void FillHead()
    {
        foreach (var (bar, rarity) in Bars())
        {
            if (bar.Cell is not { } all) continue;
            var cells = _gear.SelectMany(r => r.Cells).Where(c => c.Rarity == rarity && c.Shows.Length > 0).ToList();
            if (cells.Count == 0) continue;
            all.Set(all.Steps.Select((_, i) => cells.Where(c => c.Shows[i] != GearShow.Never).ToList() is var real && real.Count == 0 ? GearShow.Never
                : real.All(c => c.Shows[i] == GearShow.On) ? GearShow.On : real.All(c => c.Shows[i] == GearShow.Off) ? GearShow.Off : GearShow.Some).ToArray(), false, "",
                $"{Word(rarity)}, all {cells.Count} below at once");
        }
    }

    // ---- the required level ----

    void Level_Changed(object sender, TextChangedEventArgs e)
    {
        if (_filling || !int.TryParse(LevelBox.Text, out var level) || level == _level) return;
        _level = Math.Clamp(level, 1, 99);
        if (Editor.Sim != null && IsTable) ShowGear();
    }

    // ---- setting a bar, and painting it down the column ----

    /// <summary>What a press on a bar sets: the rarity, the step it shows from (null: hidden), and the cells it was dragged over.</summary>
    sealed record Painting(string Rarity, int? From, HashSet<GearCell> Over, bool Back = false);
    Painting? _painting;

    void Bar_Down(object sender, MouseButtonEventArgs e)
    {
        if (sender is not GearBar { Cell: { } cell } bar) return;
        e.Handled = true;
        _painting = new Painting(cell.Rarity, bar.StepAt(e.GetPosition(bar)), []);
        if (cell.Items.Count > 1) foreach (var c in _gear.SelectMany(r => r.Cells).Where(c => c.Rarity == cell.Rarity)) Paint(c);
        else if (_gear.FirstOrDefault(r => r.Cells.Contains(cell)) is { } row) { Paint(cell); PickGear(row); }
        Mouse.Capture(Page, CaptureMode.SubTree);
    }

    void Paint(GearCell c)
    {
        if (_painting is not { } p || !p.Over.Add(c)) return;
        c.Expect(p.From);
        FillHead();
    }

    void PaintAt(Point at)
    {
        if (_painting is not { } p) return;
        var hit = VisualTreeHelper.HitTest(GearRows, Page.TranslatePoint(at, GearRows))?.VisualHit;
        while (hit != null && hit is not GearBar) hit = VisualTreeHelper.GetParent(hit);
        if (hit is GearBar { Cell: { } cell } && cell.Rarity == p.Rarity) Paint(cell);
    }

    async Task EndPaintAsync()
    {
        if (_painting is not { } p) return;
        _painting = null;
        if (Mouse.Captured == Page) Mouse.Capture(null);
        await SetGearAsync(p.Over.SelectMany(c => c.Items).ToList(), p.Rarity, p.From);
    }

    /// <summary>One change for every base painted: shown from this step up, or not shown. The base's parts and its minimum item level stay (FilterEditor.Merged:
    /// parts-outlive-the-whole, floor-outlives-the-whole).</summary>
    Task SetGearAsync(IReadOnlyList<FilterItem> bases, string rarity, int? from)
    {
        if (bases.Count == 0) return Task.CompletedTask;
        var step = from is { } i ? FilterGear.Steps(bases[0], rarity, _place)[i] : null;
        var what = $"{Word(rarity)} {(bases.Count == 1 ? bases[0].Name : $"{ClassName(bases[0].Class).ToLowerInvariant()} ({bases.Count})")}";
        var how = step == null ? "hidden" : step.FromTier is { } t ? $"from tier {t}" : step.FromLevel is { } l ? $"from item level {l}" : "shown";
        // His words 12-17: "I don't actually want to jump them up to higher tiers." A click on the bar keeps the base in the bracket it shows in now.
        return Apply($"{what} {how} {PlaceWords}", bases.Select(b => new FilterChange(b.Name, rarity, _place,
            FilterGear.Wish(b, rarity, _place, from, FilterGear.BracketNow(Editor.Placed, Editor.WishOf(b.Name, rarity, _place), b, rarity, _place)))).ToList());
    }

    /// <summary>
    /// A right-click on a bar opens the base's settings and parts on that rarity; Ctrl+right-click puts a bar he set back as the filter has it.
    /// CLAUDE-CHOICE(ctrl-right-click-puts-back): as on the brackets view | IMPLIES: a plain right-click no longer puts a bar back.
    /// </summary>
    async void Bar_Right(object sender, MouseButtonEventArgs e)
    {
        if (sender is not GearBar { Cell: { } cell }) return;
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (cell.Mine) await Apply($"{Word(cell.Rarity)} {cell.Items[0].Name} back as the filter has it", [new FilterChange(cell.Items[0].Name, cell.Rarity, _place, null)]);
            return;
        }
        if (cell.Items.Count == 1) OpenBasePop(cell.Items[0], [cell.Rarity]);
    }

    void GearRow_Down(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GearRow row) PickGear(row);
    }

    void PickGear(GearRow row)
    {
        ClearPicked();
        _gearPicked = row;
        row.Picked = true;
        _look = null;
        ShowSide();
    }
}
