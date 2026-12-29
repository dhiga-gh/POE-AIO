using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The brackets and what lies in each, dragged between them. Dillon 12-17 03:42 UTC: "I'd love to have like a drag and drop for that, so I can drag it between
/// different brackets" / "the big thing is the drag and drops can be a big deal." The drag is the page's own (a ghost under the pointer, the bracket under it
/// lit, the list scrolling at its edges), not Windows' drag and drop, which draws nothing while it moves.
/// </summary>
public partial class FilterView
{
    readonly Dictionary<(FilterKind, string?, string), LootTile> _tiles = [];
    readonly ObservableCollection<ShelfRow> _rows = [];
    /// <summary>What the brackets on screen were made for: the kind, the rarity and the louder brackets among them.</summary>
    string? _rowsOf;

    // ---- wands, sceptres and staves: white, magic and rare in brackets ----

    /// <summary>White, magic and rare together, as the switch over wands, sceptres and staves starts.</summary>
    public const string EveryRarity = "All";
    string _rarity = EveryRarity;

    /// <summary>The page shows brackets of a class of gear, not the table: wands, sceptres and staves start in brackets (FilterItem.ByBracket), the rest in the
    /// table, and the switch above swaps a class to the other. Dillon 12-17: "can we add both views actually? Because this is quite nice for doing this in bulk.
    /// ... is a button to swap between the two of them? Because they're sort of indicating different things, right? It's indicating like what drop tier it's in,
    /// and then the other one's indicating like how you want it to show up."</summary>
    bool InBrackets => IsGear && FilterItem.IsByBracket(_class) != _swapped.Contains((_kind, _class));
    /// <summary>The classes swapped to the other view. CLAUDE-CHOICE(view-swap-per-class): each class keeps its own view while the app is open | IMPLIES: a
    /// class he swapped stays swapped as he goes between classes; after a restart wands, sceptres and staves start in brackets again and the rest in the table.</summary>
    readonly HashSet<(FilterKind, string)> _swapped = [];

    void View_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _filling || !IsGear || sender is not RadioButton b || (b == ViewBrackets) == InBrackets) return;
        if (!_swapped.Remove((_kind, _class))) _swapped.Add((_kind, _class));
        ClearPicked();
        _look = null;
        GearScroll.ScrollToTop();
        ShelfScroll.ScrollToTop();
        ShowKind();
        ShowSide();
        Motion.Switched(InBrackets ? Shelves : GearScroll, "filter-view", InBrackets ? "brackets" : "table");
    }
    bool IsTable => IsGear && !InBrackets;

    /// <summary>The rarity the brackets on screen set: "Unique", one of the three or EveryRarity for wands, sceptres and staves, null for loot.</summary>
    string? Rarity => _kind == FilterKind.Uniques ? "Unique" : InBrackets ? _rarity : null;
    /// <summary>The rarities that stands for.</summary>
    static IReadOnlyList<string?> Each(string? rarity) => rarity == EveryRarity ? ["Normal", "Magic", "Rare"] : [rarity];
    /// <summary>The one a bracket is drawn by. CLAUDE-CHOICE(every-rarity-drawn-white): the white one's look while all three are shown together | IMPLIES: a look
    /// changed there is changed for all three; a rarity with a look of its own is seen by turning the switch to it.</summary>
    static string? One(string? rarity) => rarity == EveryRarity ? "Normal" : rarity;

    /// <summary>What the page lists in brackets: the kind's items, and of weapons the class on screen. A base over area level 64 never falls in the campaign.</summary>
    IEnumerable<FilterItem> Listed => Editor.Items!.Of(_kind).Where(i => i.Drops && (!InBrackets || i.Class == _class && (_rarity == EveryRarity || i.RaritiesInBrackets.Contains(_rarity)) && (_place == FilterPlace.Maps || i.DropLevel <= 64)));

    void Rarity_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not RadioButton { Tag: string rarity } || _rarity == rarity) return;
        _rarity = rarity;
        ClearPicked();
        _look = null;
        ShowKind();
        ShowSide();
        Motion.Switched(Shelves, "filter-rarity", rarity, Array.IndexOf([EveryRarity, "Normal", "Magic", "Rare"], rarity));
    }

    /// <summary>An item's tile; of a base he split, its upper half.</summary>
    LootTile TileOf(FilterItem item) => TilesOf(item)[0];

    /// <summary>An item's tiles: one, or for a base he split by item level two, the upper half first; then a tile for each part split out of it (FilterPart).</summary>
    IReadOnlyList<LootTile> TilesOf(FilterItem item)
    {
        var tiles = new List<LootTile>();
        if (InBrackets && SplitOf(item) is { } at) { tiles.Add(HalfOf(item, at, true)); tiles.Add(HalfOf(item, at, false)); }
        else tiles.Add(WholeOf(item));
        tiles.AddRange(PartTilesOf(item));
        return tiles;
    }

    /// <summary>
    /// The parts split out of a base on screen, a tile each: a part the rarities on screen share (the same item level and tier) is one tile.
    /// CLAUDE-CHOICE(part-tile-per-limits): one tile for "82+ T4-5" in magic and rare together, lying in the loudest of their brackets | IMPLIES: dragging it
    /// moves the part in both; the switch on top shows one rarity's part alone.
    /// </summary>
    IEnumerable<LootTile> PartTilesOf(FilterItem item)
    {
        if (!InBrackets) yield break;
        var rarities = Each(_rarity).OfType<string>().Where(r => item.RaritiesInBrackets.Contains(r)).ToList();
        var parts = rarities.SelectMany(r => Editor.PartsOf(item.Name, r, _place).Select(p => (Rarity: r, Part: p))).GroupBy(x => (x.Part.FromLevel, x.Part.FromTier));
        foreach (var g in parts)
        {
            var only = g.Select(x => x.Rarity).ToList();
            var key = (_kind, Rarity, $"{item.Name}\npart {g.Key.FromLevel}/{g.Key.FromTier}/{string.Join(',', only)}");
            if (!_tiles.TryGetValue(key, out var t) || !ReferenceEquals(t.Item, item)) _tiles[key] = t = new BaseTile(item, _rarity, DefencesOf(item), part: g.First().Part with { Shelf = FilterShelf.AsIs }, only: only);
            yield return t;
        }
    }

    /// <summary>The item level a base on screen is split at: that of the first of its rarities on screen he split; null when none is.</summary>
    int? SplitOf(FilterItem item) => _place != FilterPlace.Maps ? null
        : Each(_rarity).Where(r => item.RaritiesInBrackets.Contains(r!)).Select(r => Editor.WishOf(item.Name, r, _place)).FirstOrDefault(w => w is { IsSplit: true })?.FromLevel;

    /// <summary>One half's tile, kept apart from the whole base's by its key.</summary>
    LootTile HalfOf(FilterItem item, int at, bool upper)
    {
        var key = HalfKey(item, at, upper);
        if (_tiles.TryGetValue(key, out var t) && ReferenceEquals(t.Item, item)) return t;
        return _tiles[key] = new BaseTile(item, _rarity, DefencesOf(item), at, upper);
    }

    (FilterKind, string?, string) HalfKey(FilterItem item, int at, bool upper) => (_kind, Rarity, $"{item.Name}\n{(upper ? "from" : "below")} {at}");

    static string? DefencesOf(FilterItem item) => item.Kind == FilterKind.Armour && SectionOf(item) < 7 ? DefenceWords[SectionOf(item)] : null;

    LootTile WholeOf(FilterItem item)
    {
        var key = (_kind, Rarity, item.Name);
        if (_tiles.TryGetValue(key, out var t) && ReferenceEquals(t.Item, item)) return t;
        if (InBrackets) return _tiles[key] = new BaseTile(item, _rarity, DefencesOf(item));
        // Dillon 12-17 (T138): "I wonder if we put the bases images on there, and then if you click them, it tells you which uniques those bases have. Rather than
        // having to sort like Cato, Ninetails, and Mageblood." A unique's tile is its base, with the base's own name and picture; its uniques are in its tip,
        // found by the search, and listed on the right when it is clicked.
        return _tiles[key] = new LootTile(item, Rarity, item.Name, null);
    }

    /// <summary>On the Uniques page, the uniques that drop on a base; elsewhere none.</summary>
    string[] UniquesOn(FilterItem item) => _kind == FilterKind.Uniques ? Editor.Items!.Uniques.GetValueOrDefault(item.Name) ?? [] : [];

    /// <summary>Where a wand, sceptre or staff lies: its loudest bracket among the rarities on screen, with every bracket on; and what of it shows. A half of a
    /// split base by the drops of its half alone.</summary>
    void PlaceBase(BaseTile t, FilterSim placed, FilterSim sim)
    {
        // A part's tile stands for the drops its part decides; the whole base's (or a half's) for those no part takes.
        var raws = t.Item.RaritiesInBrackets.ToDictionary(r => r, r => Editor.RawOf(t.Item.Name, r, _place));
        FilterPart? Deciding(FilterDrop d) => d.Rarity is { } r ? raws.GetValueOrDefault(r)?.PartOf(d) : null;
        if (t.Part is { } mine) t.Band = d => Deciding(d) is { } p && (p.FromLevel, p.FromTier) == (mine.FromLevel, mine.FromTier);
        else if (raws.Values.Any(w => w?.Parts is { Count: > 0 }))
        {
            var half = t.SplitAt is { } cut ? FilterSplit.Band(cut, t.Upper) : null;
            t.Band = d => Deciding(d) == null && (half == null || half(d));
        }
        t.Parts = Each(_rarity).Where(r => t.Item.RaritiesInBrackets.Contains(r) && (t.Only == null || t.Only.Contains(r))).Select(r => FilterWhen.Of(placed, t.Item, r, _place, t.Band) is var w ? new TilePart(r, w.Shows ? FilterShelves.Of(w.Look) : FilterShelf.Hidden, w) : null!).ToList();
        // New is quieter than any bracket and louder than nothing.
        t.Shelf = t.Parts.Select(p => p.Shelf).OrderBy(s => s switch { FilterShelf.New => 60, FilterShelf.Hidden => 70, _ => (int)s * 10 }).First();
        var shown = t.Parts.ToDictionary(p => p.Rarity!, p => FilterWhen.Of(sim, t.Item, p.Rarity, _place, t.Band));
        double Lit(string r) => shown.GetValueOrDefault(r) is { Shows: true } ? 1 : 0.16;
        (t.White, t.Magic, t.Rare) = (Lit("Normal"), Lit("Magic"), Lit("Rare"));
        // A half says which it is beside its name, as a limit does: "82+", "below 82".
        t.Limit = t.Part is { } part ? part.Short : t.SplitAt is { } at ? t.Upper ? $"{at}+" : $"below {at}" : _rarity == EveryRarity ? "" : Limit(t.Parts[0].When!);
        // A weapon base under the weapon line (round 111): its magic and rare ones say why they are not shown.
        var under = FilterLowBases.UnderWeaponLine(WeaponLinesHere(), t.Item);
        t.Tip = $"{t.Named}, level {t.Item.DropLevel}" + (t.Item.Grants.Length > 0 ? $"\ngrants {t.Item.Grants}" : "")
            + string.Concat(t.Parts.Select(p => $"\n{Word(p.Rarity!)}: " + (p.Shelf == FilterShelf.Hidden ? (under && p.Rarity is "Magic" or "Rare") ? "not shown: under your weapon line" : "not shown" : (p.Shelf == FilterShelf.New ? "the game's label" : p.Shelf.ToString()) + (p.When!.Words == "always" ? "" : ", " + p.When.Words) + (shown[p.Rarity!].Shows ? "" : ", hidden with its bracket"))));
        PriceTile(t);
    }

    /// <summary>From where it shows, in a few letters; nothing when always.</summary>
    static string Limit(FilterWhen w) => !w.Shows || w.Words == "always" ? "" : w.FromTier is { } t ? t == 5 ? "T5" : $"T{t}+" : w.FromLevel is { } l ? $"{l}+" : w.Words == "sometimes" ? "some" : Short(w.Words).Replace("up to ", "to ");

    // ---- a bracket hidden whole ----

    /// <summary>The eye's entries for a bracket on screen: one, or one for each rarity on screen.</summary>
    IEnumerable<BracketOff> EyeOf(FilterShelf shelf) => Each(Rarity).Select(r => new BracketOff(_kind, InBrackets ? _class : null, r, shelf, _place));
    bool IsOff(FilterShelf shelf) => EyeOf(shelf).All(Editor.Plan.Off.Contains);

    async void Eye_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShelfRow row) await EyeAsync(row.Shelf);
    }

    /// <summary>Hides a bracket with everything in it, or shows it again as it was.</summary>
    Task EyeAsync(FilterShelf shelf)
    {
        var mine = EyeOf(shelf).ToHashSet();
        var off = IsOff(shelf);
        var what = InBrackets ? ClassName(_class) + (_rarity == EveryRarity ? "" : $", {Word(_rarity).ToLowerInvariant()}") : FilterItem.KindName(_kind);
        return Apply($"{what}: {shelf} {(off ? "shown again" : "hidden")} {PlaceWords}", [], off: off ? Editor.Plan.Off.Where(o => !mine.Contains(o)).ToList() : [.. Editor.Plan.Off.Union(mine)]);
    }

    // ---- the louder brackets above Jackpot (round 139) ----

    async void LouderAdd_Click(object sender, RoutedEventArgs e)
    {
        if (LouderAdd.Tag is not FilterShelf shelf || IsGear) return;
        var below = _rows.Select(r => r.Shelf).Where(s => FilterShelves.IsLouder(s) && s > shelf).DefaultIfEmpty(FilterShelf.Jackpot).Min();
        await SetLouder($"{FilterItem.KindName(_kind)}: {shelf} added above {below}", [.. Editor.Plan.Louder.Where(t => t.Kind != _kind || t.Shelf != shelf), new FilterTier(_kind, shelf)]);
    }

    /// <summary>Takes a louder bracket away; one that still holds items says so and stays.</summary>
    async void LouderRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ShelfRow row || !FilterShelves.IsLouder(row.Shelf)) return;
        if (row.Held > 0)
        {
            Say($"{row.Name} still holds {row.Held} {(row.Held == 1 ? "item" : "items")}: drag {(row.Held == 1 ? "it" : "them")} to another bracket first, then take {row.Name} away.");
            return;
        }
        await SetLouder($"{FilterItem.KindName(_kind)}: {row.Shelf} taken away", Editor.Plan.Louder.Where(t => t != new FilterTier(_kind, row.Shelf)).ToList());
    }

    async Task SetLouder(string words, IReadOnlyList<FilterTier> to)
    {
        try { await Editor.SetLouderAsync(words, to); }
        catch (FilterException ex) { Say(ex.Message); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error("Loot filter", "a change was not kept", ex);
            Say("The change was not kept: " + ex.Message);
        }
    }

    /// <summary>The brackets an item on this page can be put in: those on screen, without New.</summary>
    IEnumerable<FilterShelf> PutChoices() => _rows.Count > 0 ? _rows.Select(r => r.Shelf).Where(s => s != FilterShelf.New) : FilterShelves.Choices;

    /// <summary>Every item of the kind on the shelf the finished filter puts it, dearest first.</summary>
    void ShowShelves()
    {
        // Placed has every bracket on: an item whose bracket he hid still lies in it, greyed.
        var (ed, placed) = (Editor, Editor.Placed!);
        var all = Listed.SelectMany(TilesOf).ToList();
        foreach (var t in all)
        {
            if (t is BaseTile b) PlaceBase(b, placed, ed.Sim!);
            else
            {
                t.Shelf = FilterShelves.Of(placed.Show(FilterDrops.Typical(t.Item, t.Rarity, _place)));
                t.Parts = [new TilePart(t.Rarity, t.Shelf)];
                var on = UniquesOn(t.Item);
                if (on.Length > 0) PriceUniqueTile(t, on);
                else
                {
                    t.Ex = t.Rarity == null ? _host!.Price(t.Item.Name) ?? 0 : 0;
                    t.Price = t.Ex > 0 ? _host!.FormatShort(t.Ex) : "";
                    t.Tip = t.Name + (t.Ex > 0 ? $"\n{_host!.Format(t.Ex)}" : "");
                    t.Dot = _dotted.Contains(t.Item.Name);
                    if (t.Dot) t.Tip += "\nHidden in maps, and worth over 5 chaos.";
                }
            }
            t.Mine = t is BaseTile { Part: not null } || t.Parts.Any(p => ed.WishOf(t.Item.Name, p.Rarity, _place) != null);
            if (t is BaseTile { Part: { } part, Only: { } only }) t.Tip += $"\na part you split out of {t.Item.Name} ({string.Join(" and ", only.Select(r => Word(r).ToLowerInvariant()))}): {part.Words}; drag it to move the part; right-click opens the base's settings with Delete at the top; Ctrl+right-click deletes the part at once";
            else if (t is BaseTile { SplitAt: { } at }) t.Tip += $"\nsplit by you at item level {at}: right-click opens the base's settings; Ctrl+right-click puts the base back as the filter has it";
            else if (t is BaseTile) t.Tip += "\nright-click opens its settings, where a part of it is split out into a bracket of its own" + (t.Mine ? "; put here by you, Ctrl+right-click puts it back" : "");
            else if (t.Mine) t.Tip += "\nput here by you; right-click puts it back";
        }
        // The brackets: New, the louder ones he added on this page or that hold something (round 139), and the rest.
        var louder = FilterShelves.Louder.Where(s => ed.LouderOf(_kind).Contains(s) || all.Any(t => t.Shelf == s)).Order().ToList();
        var rowsOf = $"{_kind}|{Rarity}|{string.Join(',', louder)}";
        if (_rowsOf != rowsOf)
        {
            _rowsOf = rowsOf;
            _rows.Clear();
            foreach (var s in louder.Concat(FilterShelves.Choices).Prepend(FilterShelf.New)) _rows.Add(new ShelfRow(s) { Rarity = One(Rarity) });
            Shelves.ItemsSource = _rows;
        }
        foreach (var row in _rows) row.Off = !row.LookFixed && IsOff(row.Shelf);
        var off = _rows.Where(r => r.Off).Select(r => r.Shelf).ToHashSet();
        foreach (var t in all)
        {
            if (off.Contains(t.Shelf) && t is not BaseTile) t.Tip += $"\nhidden with {t.Shelf}";
            t.Fade = t.Rest = off.Contains(t.Shelf) ? 0.26 : t.Shelf == FilterShelf.Hidden ? 0.42 : 1;
        }
        // A louder bracket is for loot and uniques, not gear (his "We don't do it for the gear ones").
        var next = IsGear ? null : FilterShelves.Louder.Cast<FilterShelf?>().FirstOrDefault(s => !louder.Contains(s!.Value));
        LouderAdd.Visibility = next == null ? Visibility.Collapsed : Visibility.Visible;
        if (next is { } n)
        {
            LouderAdd.Content = $"+  Add {n}, a louder bracket above {louder.Where(s => s > n).DefaultIfEmpty(FilterShelf.Jackpot).Min()}";
            LouderAdd.ToolTip = $"A bracket louder than Jackpot for the few {FilterItem.KindName(_kind).ToLowerInvariant()} that should make more noise. It starts with a look and sound of its own; click its label to change them. Up to three: Grand, Mythic and Mirror.";
            LouderAdd.Tag = n;
        }
        var found = all.Where(t => Holds(_find, t.Name, t.Item.Name, t.Item.Grants, string.Join(' ', UniquesOn(t.Item)))).ToList();
        foreach (var row in _rows)
        {
            row.Look = AsItFalls(ed.LookOf(_kind, One(Rarity), row.Shelf), One(Rarity));
            row.Words = row.Shelf == FilterShelf.New ? "the game's plain label" : row.Off ? $"hidden {PlaceWords}" : FilterShelves.Words(row.Look);
            var here = found.Where(t => t.Shelf == row.Shelf).OrderByDescending(t => t.Ex).ThenByDescending(t => t.Item.GemLevel ?? t.Item.WaystoneTier ?? 0).ThenBy(t => t is BaseTile ? SectionOf(t.Item) : 0).ThenBy(t => t is BaseTile ? t.Item.DropLevel : 0).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();
            row.Held = all.Count(t => t.Shelf == row.Shelf);
            row.Count = row.Held > 0 ? row.Held.ToString() : "";
            Sync(row.Tiles, here);
            row.Offer = row.Shelf == FilterShelf.New && here.Count > 0 && NewHere() is { Count: > 0 } o ? $"Place {o.Count} as NeverSink does" : "";
        }
        // New is drawn only while something is in it.
        if (Shelves.ItemContainerGenerator.ContainerFromItem(_rows[0]) is UIElement first) first.Visibility = _rows[0].Tiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        else Dispatcher.BeginInvoke(() =>
        {
            if (_rows.Count > 0 && Shelves.ItemContainerGenerator.ContainerFromItem(_rows[0]) is UIElement later) later.Visibility = _rows[0].Tiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        KindWords.Text = _kind == FilterKind.Uniques
            ? $"{all.Count} bases a unique falls on. The game shows only the base until you pick it up."
            : InBrackets ? $"{all.Select(t => t.Item).Distinct().Count()} bases{(all.All(t => t.Item.Grants.Length > 0) ? ", each with the skill it grants" : "")}. Exceptional ones always show. " + (_rarity == EveryRarity ? "Dots: its white, magic and rare ones, lit when they show." : $"Only the {Word(_rarity).ToLowerInvariant()} ones are set here.")
            : $"{all.Count} items, each in one place only. Drag one to another bracket, or click it.";
        SayNoneFound(found.Count == 0);
    }

    /// <summary>Makes a shelf hold these in this order, touching only what moved, so nothing on it flickers.</summary>
    static void Sync(ObservableCollection<LootTile> have, List<LootTile> want)
    {
        var keep = want.ToHashSet();
        for (var i = have.Count - 1; i >= 0; i--) if (!keep.Contains(have[i])) have.RemoveAt(i);
        for (var i = 0; i < want.Count; i++)
        {
            if (i < have.Count && ReferenceEquals(have[i], want[i])) continue;
            var at = have.IndexOf(want[i]);
            if (at >= 0) have.Move(at, i); else have.Insert(i, want[i]);
        }
    }

    /// <summary>What NeverSink's newest does with the items on this page no rule names yet.</summary>
    List<FilterChange> NewHere() => Editor.FromUpstream().Where(c => c.Place == _place && Editor.Items!.ByName.GetValueOrDefault(c.Item) is { } i && i.Kind == _kind && (!InBrackets || i.Class == _class)).ToList();

    async void PlaceNew_Click(object sender, RoutedEventArgs e)
    {
        var changes = NewHere();
        if (changes.Count > 0) await Apply($"{changes.Count} new items placed as NeverSink does", changes);
    }

    // ---- picking ----

    readonly List<LootTile> _picked = [];

    void ClearPicked()
    {
        foreach (var t in _picked) t.Picked = false;
        _picked.Clear();
        if (_gearPicked != null) _gearPicked.Picked = false;
        _gearPicked = null;
    }

    /// <summary>A click picks one; with Ctrl it joins or leaves what is picked, so several move as one.</summary>
    void Pick(LootTile t, bool add)
    {
        if (!add) ClearPicked();
        if (add && _picked.Remove(t)) t.Picked = false;
        else { _picked.Add(t); t.Picked = true; }
        _look = null;
        ShowSide();
    }

    IReadOnlyList<string> PickedNames() => _gearPicked is { } g ? [g.Name] : _picked.Select(t => t.Name).ToList();

    void PickItem(FilterItem item)
    {
        if (IsGear)
        {
            _class = item.Class;
            if (IsTable && item.DropLevel < _level) _level = 1;
            ShowKind();
        }
        if (IsTable) { if (_gear.FirstOrDefault(r => r.Item.Name == item.Name) is { } row) PickGear(row); }
        else if (_tiles.GetValueOrDefault(InBrackets && SplitOf(item) is { } at ? HalfKey(item, at, true) : (_kind, Rarity, item.Name)) is { } t) Pick(t, add: false);
    }

    // ---- dragging ----

    LootTile? _pressed;
    Point _pressedAt;
    List<LootTile>? _dragged;
    FrameworkElement? _ghost;
    Point _dragAt;
    System.Windows.Threading.DispatcherTimer? _edge;

    void Tile_Down(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not LootTile t) return;
        (_pressed, _pressedAt) = (t, e.GetPosition(Page));
        e.Handled = true;
        Focus();
    }

    /// <summary>
    /// A right click on a base opens its settings in a pop-up, where a part of it is split out (his 12-18 04:15 words and T142 = A, in place of the automatic split
    /// his 12-18 01:19 words had asked for: "trying to do it like automatically splitting the base isn't great"); on anything else it puts the item back where the
    /// filter had it.
    /// CLAUDE-CHOICE(ctrl-right-click-puts-back): on a base Ctrl+right-click puts it back as the filter has it, and on a part's tile takes the part back | IMPLIES:
    /// putting a base back takes Ctrl; every other tile is as before.
    /// Round 75 (his 12-18 07:39 words, CLAUDE-CHOICE(part-delete-in-pop) in FilterView.BasePop.cs): a right-click on a part's tile opens the pop-up with
    /// "Delete this part" at the top.
    /// </summary>
    async void Tile_Right(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not LootTile t) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (t is BaseTile { Part: { } part, Only: { } only } && ctrl) await DeletePartAsync(t.Item, part, only);
        else if (t is BaseTile b && !ctrl) OpenBasePop(b.Item, b.Parts.Select(p => p.Rarity), b.Part, b.Only);
        else if (t.Mine) await PutBackAsync([t]);
    }

    /// <summary>Takes back what he set for these, in the place and the rarities on screen.</summary>
    Task PutBackAsync(IReadOnlyList<LootTile> tiles) => Apply($"{(tiles.Count == 1 ? tiles[0].Name : $"{tiles.Count} items")} back as the filter has it",
        tiles.SelectMany(t => t.Parts.Where(p => Editor.WishOf(t.Item.Name, p.Rarity, _place) != null).Select(p => new FilterChange(t.Item.Name, p.Rarity, _place, null))).ToList());

    void Page_Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) { _pressed = null; return; }
        var p = e.GetPosition(Page);
        if (_painting != null) { PaintAt(p); return; }
        if (_dragged != null) { DragTo(p); return; }
        if (_pressed is { } t && (Math.Abs(p.X - _pressedAt.X) > 5 || Math.Abs(p.Y - _pressedAt.Y) > 5))
        {
            StartDrag(t);
            Mouse.Capture(Page, CaptureMode.SubTree);
            DragTo(p);
        }
    }

    async void Page_Up(object sender, MouseButtonEventArgs e)
    {
        if (_painting != null) { await EndPaintAsync(); return; }
        if (_dragged != null)
        {
            var at = RowAt(e.GetPosition(Page));
            var moved = _dragged;
            EndDrag();
            if (at != null) await PutAsync(moved, at.Shelf);
            return;
        }
        if (_pressed is { } t)
        {
            _pressed = null;
            Pick(t, add: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        }
    }

    void Page_LostCapture(object sender, MouseEventArgs e)
    {
        if (_dragged != null && ReferenceEquals(e.OriginalSource, Page)) EndDrag();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _dragged != null) { EndDrag(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Lifts the item, and every picked one with it when it is one of them.</summary>
    void StartDrag(LootTile t)
    {
        _pressed = null;
        _dragged = _picked.Contains(t) ? [.. _picked] : [t];
        foreach (var d in _dragged) d.Fade = 0.25;
        var picture = new Image { Width = 40, Height = 40, Source = Find(t)?.Source };
        var box = new Grid { Children = { picture } };
        if (_dragged.Count > 1)
            box.Children.Add(new Border
            {
                Background = (Brush)FindResource("AccentIndigo"), CornerRadius = new CornerRadius(9), MinWidth = 18, Height = 18, Padding = new Thickness(5, 0, 5, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -8, -8, 0),
                Child = new TextBlock { Text = _dragged.Count.ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        _ghost = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(11), Background = (Brush)FindResource("SurfaceRaised"), BorderBrush = (Brush)FindResource("PickedRim"), BorderThickness = new Thickness(1), Child = box, Opacity = 0.96,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 6, Opacity = 0.6 },
        };
        DragLayer.Children.Add(_ghost);
        // Held near the top or the bottom the list keeps scrolling, the hand still.
        _edge ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(15), System.Windows.Threading.DispatcherPriority.Input, (_, _) => EdgeScroll(), Dispatcher);
        _edge.Start();

        Image? Find(LootTile tile) => ImagesIn(Shelves).FirstOrDefault(i => ReferenceEquals(i.DataContext, tile));
    }

    static IEnumerable<Image> ImagesIn(DependencyObject at)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var c = VisualTreeHelper.GetChild(at, i);
            if (c is Image image) yield return image;
            else foreach (var deeper in ImagesIn(c)) yield return deeper;
        }
    }

    void DragTo(Point p)
    {
        _dragAt = p;
        Canvas.SetLeft(_ghost!, p.X - 28);
        Canvas.SetTop(_ghost!, p.Y - 28);
        LightRow();
    }

    void LightRow()
    {
        var over = RowAt(_dragAt);
        foreach (var r in _rows) r.Over = ReferenceEquals(r, over);
    }

    void EdgeScroll()
    {
        if (_dragged == null) { _edge?.Stop(); return; }
        var (y, high) = (Page.TranslatePoint(_dragAt, ShelfScroll).Y, ShelfScroll.ActualHeight);
        const double near = 48;
        var by = y < near ? -(near - Math.Max(y, -near)) : y > high - near ? Math.Min(y, high + near) - (high - near) : 0;
        if (by == 0) return;
        ShelfScroll.ScrollToVerticalOffset(ShelfScroll.VerticalOffset + by / 6);
        LightRow();
    }

    void EndDrag()
    {
        if (_dragged is { } d) foreach (var t in d) t.Fade = t.Rest;
        _dragged = null;
        if (_ghost != null) DragLayer.Children.Remove(_ghost);
        _ghost = null;
        _edge?.Stop();
        foreach (var r in _rows) r.Over = false;
        if (Mouse.Captured == Page) Mouse.Capture(null);
    }

    /// <summary>The bracket under a point of the page; none outside the list, and never New.</summary>
    ShelfRow? RowAt(Point p)
    {
        var inList = Page.TranslatePoint(p, ShelfScroll);
        if (inList.X < 0 || inList.Y < 0 || inList.X > ShelfScroll.ActualWidth || inList.Y > ShelfScroll.ActualHeight) return null;
        foreach (var r in _rows)
            if (r.Shelf != FilterShelf.New && Shelves.ItemContainerGenerator.ContainerFromItem(r) is FrameworkElement { IsVisible: true } c && Page.TranslatePoint(p, c).Y is var y && y >= 0 && y < c.ActualHeight) return r;
        return null;
    }

    /// <summary>Puts items in a bracket, in the place on screen. CLAUDE-CHOICE(filter-one-place): a change counts where the switch stands, in maps or in the
    /// campaign | IMPLIES: hiding Scrolls of Wisdom in maps leaves them in the campaign.</summary>
    Task PutAsync(IReadOnlyList<LootTile> tiles, FilterShelf shelf)
    {
        var moving = tiles.Select(t => (Tile: t, Rarities: t.Moves(shelf).ToList())).Where(m => m.Rarities.Count > 0).ToList();
        if (moving.Count == 0) return Task.CompletedTask;
        var what = (moving[0].Tile is BaseTile && _rarity != EveryRarity ? Word(_rarity) + " " : "") + (moving.Count == 1 ? (moving[0].Tile as BaseTile)?.Named ?? moving[0].Tile.Name : moving[0].Tile is BaseTile ? $"{ClassName(_class).ToLowerInvariant()} ({moving.Count})" : $"{moving.Count} items");
        // One setting for each base and rarity: both halves of a split base moved together make one, and so do a base and its part. A part's tiles come last, on
        // top of what the whole base's move left, and their change holds the parts (WithParts).
        var set = new Dictionary<(string, string?, FilterPlace), FilterWish?>();
        var withParts = new HashSet<(string, string?, FilterPlace)>();
        foreach (var (tile, rarities) in moving.OrderBy(m => m.Tile is BaseTile { Part: not null }))
            foreach (var r in rarities)
            {
                var key = (tile.Item.Name, r, _place);
                if (tile is BaseTile { Part: { } part } && r != null)
                {
                    set[key] = PartTo(set.TryGetValue(key, out var made) ? made : null, Editor.RawOf(tile.Item.Name, r, _place), tile.Item.Name, r, part, shelf);
                    withParts.Add(key);
                }
                else set[key] = tile is BaseTile { SplitAt: { } at } half && r != null
                    ? HalfTo(set.GetValueOrDefault(key) ?? Editor.WishOf(tile.Item.Name, r, _place), half, r, at, shelf) : WishTo(tile.Item, r, shelf);
            }
        return Apply(shelf == FilterShelf.Hidden ? $"{what} hidden {PlaceWords}" : $"{what} to {shelf} {PlaceWords}", set.Select(x => new FilterChange(x.Key.Item1, x.Key.Item2, _place, x.Value) { WithParts = withParts.Contains(x.Key) }).ToList());
    }

    /// <summary>The setting that puts one part of a base on a shelf, on top of what the same move made of the whole base (made) or what is kept (raw).</summary>
    FilterWish PartTo(FilterWish? made, FilterWish? raw, string item, string rarity, FilterPart part, FilterShelf shelf)
    {
        var parts = (made?.Parts ?? raw?.Parts ?? []).Select(p => (p.FromLevel, p.FromTier) == (part.FromLevel, part.FromTier) ? p with { Shelf = shelf } : p).ToList();
        var basis = made ?? raw ?? new FilterWish(item, rarity, _place, FilterShelf.AsIs) { OnlyParts = true };
        return basis with { Parts = parts, MinLevel = made?.MinLevel ?? raw?.MinLevel };
    }

    /// <summary>The setting that puts one half of a split base on a shelf: the upper half's bracket or the lower's. A rarity on screen not split yet is split first.</summary>
    FilterWish HalfTo(FilterWish? wish, BaseTile half, string rarity, int at, FilterShelf shelf) =>
        FilterSplit.Put(wish is { IsSplit: true } ? wish : FilterSplit.Split(wish, half.Item, rarity, _place, FilterWhen.Of(Editor.Placed!, half.Item, rarity, _place), at), half.Upper, shelf);

    /// <summary>The setting that puts one item on a shelf. Gear keeps the item level or the tier it shows from, unless it is hidden.</summary>
    FilterWish WishTo(FilterItem item, string? rarity, FilterShelf shelf)
    {
        if (shelf == FilterShelf.Hidden || !item.ByRarity || rarity is null or "Unique") return new FilterWish(item.Name, rarity, _place, shelf);
        if (Editor.WishOf(item.Name, rarity, _place) is { } wish) return wish with { Shelf = shelf };
        var w = FilterWhen.Of(Editor.Placed!, item, rarity, _place);
        return new FilterWish(item.Name, rarity, _place, shelf) { FromLevel = w.FromTier == null ? w.FromLevel : null, FromTier = w.FromTier, HideBelow = w.FromLevel != null || w.FromTier != null };
    }
}
