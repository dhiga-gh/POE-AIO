using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>What the page needs of the window: the filter he works on, prices, and the agent he asks in words.</summary>
public sealed class FilterHost
{
    public required FilterEditor Editor { get; init; }
    /// <summary>An item's price in exalts, when the exchange has one.</summary>
    public required Func<string, double?> Price { get; init; }
    public required Func<double, string> Format { get; init; }
    public required Func<double, string> FormatShort { get; init; }
    /// <summary>Asks the app's agent, with what the page shows; its answer, or why there is none.</summary>
    public required Func<string, string, Task<string>> AskAsync { get; init; }
    public required Func<string> TalkKey { get; init; }
    public required Func<string?> GameFolder { get; init; }
    /// <summary>Waits for the game's own data (levels, classes, defences), which the bases are read from.</summary>
    public Func<Task>? Ready { get; set; }
    public required bool Test { get; init; }
    /// <summary>The bases' prices the page's "Refresh base prices" button pulls in (round 67b); null: the page shows none.</summary>
    public FilterBasePrices? BasePrices { get; init; }
    /// <summary>The hidden uniques' prices the Uniques page's button pulls in (round 70); null: the page shows none.</summary>
    public FilterUniquePrices? UniquePrices { get; init; }
}

public abstract class FilterRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    /// <summary>Says a property worked out from others changed.</summary>
    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A kind on the left, or a heading between them.</summary>
public sealed class KindRow(FilterKind? kind, string name) : FilterRow
{
    string _count = "";
    Visibility _mine = Visibility.Collapsed, _dot = Visibility.Collapsed;
    public FilterKind? Kind { get; } = kind;
    public bool IsHeader => Kind == null;
    public string Name { get; } = name;
    public string Count { get => _count; set => Set(ref _count, value); }
    public Visibility MineShown { get => _mine; set => Set(ref _mine, value); }
    /// <summary>Something of the kind is hidden in maps and worth over 5 chaos (the red dot).</summary>
    public Visibility DotShown { get => _dot; set => Set(ref _dot, value); }
}

/// <summary>Anything drawn with an item's picture.</summary>
public interface IHasItem
{
    FilterItem Item { get; }
    /// <summary>The unique whose picture stands for the base, null for the base's own.</summary>
    string? UniqueArt { get; }
}

/// <summary>One thing a tile sets: the item in this rarity (null: it has none), the bracket it lies in, and when it shows there with every bracket on.</summary>
public sealed record TilePart(string? Rarity, FilterShelf Shelf, FilterWhen? When = null);

/// <summary>An item on a shelf.</summary>
public class LootTile(FilterItem item, string? rarity, string name, string? unique) : FilterRow, IHasItem
{
    string _price = "", _tip = "";
    bool _mine, _picked, _dot;
    double _fade = 1;
    public FilterItem Item { get; } = item;
    /// <summary>"Unique" on the uniques' shelves, "Normal", "Magic", "Rare" or FilterView.EveryRarity for wands, sceptres and staves, else null: these items
    /// are set without a rarity.</summary>
    public string? Rarity { get; } = rarity;
    public IReadOnlyList<TilePart> Parts { get; set; } = [];
    /// <summary>How solid it is drawn while nothing is done with it: faint in Hidden, fainter in a bracket he switched off.</summary>
    public double Rest { get; set; } = 1;

    /// <summary>
    /// The rarities a move to this shelf changes. CLAUDE-CHOICE(bracket-drag-shown): of white, magic and rare together, those that show move and one the filter
    /// hides stays hidden; when none shows, all three are shown there | IMPLIES: dragging a wand never brings its magic ones back by itself - its three dots say
    /// which show, and the switch on top sets one rarity alone.
    /// </summary>
    public IEnumerable<string?> Moves(FilterShelf to)
    {
        var all = Parts.All(p => p.Shelf == FilterShelf.Hidden);
        return Parts.Where(p => p.Shelf != to && (all || p.Shelf != FilterShelf.Hidden)).Select(p => p.Rarity);
    }
    public string Name { get; } = name;
    public string? UniqueArt { get; } = unique;
    public double Ex { get; set; }
    public FilterShelf Shelf { get; set; }
    public string Price { get => _price; set => Set(ref _price, value); }
    public string Tip { get => _tip; set => Set(ref _tip, value); }
    public bool Mine { get => _mine; set => Set(ref _mine, value); }
    public bool Picked { get => _picked; set => Set(ref _picked, value); }
    public double Fade { get => _fade; set => Set(ref _fade, value); }
    /// <summary>Hidden in maps and worth over 5 chaos: the red dot. Dillon 12-17 21:58 UTC: "That puts a little red dot if you're hiding something that has over like
    /// 5 chaos in value."</summary>
    public bool Dot { get => _dot; set => Set(ref _dot, value); }
}

/// <summary>A wand, sceptre or staff on a shelf: wide enough for its name and the skill it grants, which is what he picks it for. A base he split by item level
/// (FilterSplit) is two of these, one for each half.</summary>
/// <param name="splitAt">The item level it is split at; null for a whole base.</param>
/// <param name="upper">The half from that level up; else the one below it.</param>
public sealed class BaseTile(FilterItem item, string rarity, string? defences = null, int? splitAt = null, bool upper = false, FilterPart? part = null, IReadOnlyList<string>? only = null) : LootTile(item, rarity, item.Name, null)
{
    public int? SplitAt { get; } = splitAt;
    public bool Upper { get; } = upper;
    /// <summary>A part split out of the base (FilterPart, his T142 = A), a tile of its own; null for the whole base or a half. Its bracket is the part's.</summary>
    public FilterPart? Part { get; } = part;
    /// <summary>The rarities on screen it stands for: of a part, those that have it; null: every one on screen.</summary>
    public IReadOnlyList<string>? Only { get; } = only;
    /// <summary>The drops it stands for: its half, its part, or of the whole base those no part takes; null: every drop.</summary>
    public Func<FilterDrop, bool>? Band { get; set; } = splitAt is { } at ? FilterSplit.Band(at, upper) : null;
    /// <summary>Its name with its half or its part: "Temple Maul 82+", "Temple Maul below 82", "Dueling Wand 82+ T4-5".</summary>
    public string Named => Part is { } p ? $"{Name} {p.Short}" : SplitAt is { } at ? $"{Name} {(Upper ? $"{at}+" : $"below {at}")}" : Name;
    string _limit = "", _line = "";
    double _white, _magic, _rare;
    /// <summary>The skill it grants; a base that grants none its level, and armour its defences before it ("Str/Int · level 65").</summary>
    public string Skill { get; } = item.Grants.Length > 0 ? item.Grants : defences is { } d ? $"{d} · level {item.DropLevel}" : $"level {item.DropLevel}";
    /// <summary>The second line: the skill it grants, with its base prices first when it has them ("15 chaos · fire 8 chaos · Spark").</summary>
    public string Line { get => _line.Length > 0 ? _line : Skill; set { Set(ref _line, value); Priced = value.Length > 0; } }
    bool _priced;
    /// <summary>Its prices are on its line: the tile grows wider to show them whole.</summary>
    public bool Priced { get => _priced; private set => Set(ref _priced, value); }
    /// <summary>One rarity: from where it shows ("82+", "T3+"), nothing when always.</summary>
    public string Limit { get => _limit; set => Set(ref _limit, value); }
    /// <summary>All rarities: a dot for white, magic and rare each, lit when it shows on the ground, else nearly out.</summary>
    public Visibility DotsShown { get; } = rarity == FilterView.EveryRarity ? Visibility.Visible : Visibility.Collapsed;
    public double White { get => _white; set => Set(ref _white, value); }
    public double Magic { get => _magic; set => Set(ref _magic, value); }
    public double Rare { get => _rare; set => Set(ref _rare, value); }
}

/// <summary>A bracket and what is in it.</summary>
public sealed class ShelfRow(FilterShelf shelf) : FilterRow
{
    string _count = "", _words = "", _offer = "";
    FilterLook? _look;
    bool _over, _off;
    public FilterShelf Shelf { get; } = shelf;
    public string Name => Shelf == FilterShelf.New ? "New" : Shelf.ToString();
    public string Sample => Shelf switch { FilterShelf.Hidden => "not shown", FilterShelf.New => "no rule yet", _ => Shelf.ToString() };
    public string? Rarity { get; init; }
    /// <summary>Hidden has no look, and New is what the filter has not placed: nothing to change on either.</summary>
    public bool LookFixed => Shelf is FilterShelf.Hidden or FilterShelf.New;
    public Visibility AddShown => Shelf == FilterShelf.New ? Visibility.Collapsed : Visibility.Visible;
    public ObservableCollection<LootTile> Tiles { get; } = [];
    public string Count { get => _count; set => Set(ref _count, value); }
    public string Words { get => _words; set => Set(ref _words, value); }
    public FilterLook? Look { get => _look; set => Set(ref _look, value); }
    /// <summary>He hid the bracket whole, in the place on screen: its items stay in it, greyed.</summary>
    public bool Off { get => _off; set { Set(ref _off, value); Dim = value ? 0.4 : 1; (EyeIcon, EyeTip) = value ? ("\uED1A", $"{Name} is hidden. Click to show it again.") : ("\uE890", $"Hide everything in {Name}"); } }
    string _eyeIcon = "\uE890", _eyeTip = "";
    public string EyeIcon { get => _eyeIcon; private set => Set(ref _eyeIcon, value); }
    public string EyeTip { get => _eyeTip; private set => Set(ref _eyeTip, value); }
    /// <summary>The name and the label of a hidden bracket, greyed with its items.</summary>
    public double Dim { get => _dim; private set => Set(ref _dim, value); }
    double _dim = 1;
    /// <summary>Hidden is hidden already, and New has no rule to hide.</summary>
    public Visibility EyeShown => LookFixed ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>A louder bracket above Jackpot (round 139) can be taken away again; the others always stand.</summary>
    public Visibility RemoveShown => FilterShelves.IsLouder(Shelf) ? Visibility.Visible : Visibility.Collapsed;
    public string RemoveTip => $"Take the {Name} bracket away (move what lies in it out first)";
    /// <summary>How many tiles lie in it, the ones the find box hides too.</summary>
    public int Held { get; set; }
    /// <summary>Something is being dragged over it.</summary>
    public bool Over { get => _over; set => Set(ref _over, value); }
    /// <summary>On New: what NeverSink's newest filter does with these ("Place 12 as NeverSink does").</summary>
    public string Offer { get => _offer; set { Set(ref _offer, value); HasOffer = value.Length > 0; } }
    bool _hasOffer;
    public bool HasOffer { get => _hasOffer; private set => Set(ref _hasOffer, value); }
}

/// <summary>How wide the bars' columns are, the same for every row and the line above them; they give way when the window is narrow.</summary>
public sealed class GearWidths : FilterRow
{
    GridLength _bar = new(216), _unique = new(106);
    public GridLength Bar { get => _bar; set => Set(ref _bar, value); }
    public GridLength Unique { get => _unique; set => Set(ref _unique, value); }
}

/// <summary>A base of gear and its four bars; a rarity it never falls in has none.</summary>
/// <param name="note">Said after its level: a weapon base under the weapon line says so (round 111); empty for the rest.</param>
public sealed class GearRow(FilterItem item, FilterPlace place, GearWidths wide, IReadOnlyList<string> uniques, string note = "") : FilterRow, IHasItem
{
    bool _picked, _dot;
    string _price = "", _priceTip = "";
    public FilterItem Item { get; } = item;
    public string? UniqueArt => null;
    public string Name => Item.Name;
    public string Level { get; } = (item.DropLevel > 1 ? $"level {item.DropLevel}" : "any level") + (item.FromMonsters ? "" : " · not dropped by monsters") + (note.Length > 0 ? " · " + note : "");
    public GearWidths Wide { get; } = wide;
    public IReadOnlyList<string> Uniques { get; } = uniques;
    public GearCell? White { get; } = Cell(item, "Normal", place);
    public GearCell? Magic { get; } = Cell(item, "Magic", place);
    public GearCell? Rare { get; } = Cell(item, "Rare", place);
    public GearCell? Unique { get; } = Cell(item, "Unique", place);
    public IEnumerable<GearCell> Cells => new[] { White, Magic, Rare, Unique }.OfType<GearCell>();
    public bool Picked { get => _picked; set => Set(ref _picked, value); }
    /// <summary>Its base prices, short ("151c", "proj 12c · phys 30c"), and in full for the tooltip; empty before the button has priced it.</summary>
    public string Price { get => _price; set => Set(ref _price, value); }
    public string PriceTip { get => _priceTip; set => Set(ref _priceTip, value); }
    /// <summary>Hidden in maps and worth over 5 chaos: the red dot.</summary>
    public bool Dot { get => _dot; set => Set(ref _dot, value); }
    string _floor = "", _floorTip = "", _partsLine = "";
    /// <summary>Its minimum item level (FilterWish.MinLevel), the same over white, magic and rare; empty: none.</summary>
    public string Floor { get => _floor; set => Set(ref _floor, value); }
    public string FloorTip { get => _floorTip; set => Set(ref _floorTip, value); }
    /// <summary>The parts split out of it, in a line: "2 parts: magic and rare, item level 82 and up, tiers 4 and 5 → Great"; empty: none.</summary>
    public string PartsLine { get => _partsLine; set { Set(ref _partsLine, value); Raise(nameof(HasParts)); } }
    public bool HasParts => _partsLine.Length > 0;
    /// <summary>Whether it has white, magic or rare ones for the minimum item level to cover.</summary>
    public bool CanFloor => Item.RaritiesInBrackets.Count > 0;

    static GearCell? Cell(FilterItem item, string rarity, FilterPlace place) => item.RaritiesShown.Contains(rarity) ? new GearCell([item], rarity, place) : null;
}

/// <summary>A quiet heading between the gear table's bases: a defence type ("Armour (Str) · 12"), or whether monsters drop them. Dillon 12-17 21:58 UTC: "if we
/// could build in sections for it, for like the different base types for it all."</summary>
public sealed record GearSection(string Name, int Count, bool First)
{
    public string Words => $"{Name} · {Count}";
}

/// <summary>The gear table's lines: a base's row, or a section's heading.</summary>
public sealed class GearTemplates : System.Windows.Controls.DataTemplateSelector
{
    public DataTemplate? Row { get; set; }
    public DataTemplate? Section { get; set; }
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item is GearSection ? Section : Row;
}

/// <summary>One item of a change asked for in words, with what it did and what it will do.</summary>
public sealed record ProposalRow(FilterItem Item, string Name, string Level, IReadOnlyList<ProposalLine> Lines, string? UniqueArt) : IHasItem;
public sealed record ProposalLine(string What, string Was, string Now);

/// <summary>An item in the click-to-add window.</summary>
public sealed class PickRow(LootTile tile, string level) : FilterRow, IHasItem
{
    bool _picked;
    public LootTile Tile { get; } = tile;
    public FilterItem Item => Tile.Item;
    public string? UniqueArt => Tile.UniqueArt;
    public string Name => Tile.Name;
    public string Level { get; } = level;
    public bool Picked { get => _picked; set => Set(ref _picked, value); }
}
