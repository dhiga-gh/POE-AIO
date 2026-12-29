using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The Loot filter page: what he plays with, kind by kind, each item in one place only. Dillon 12-17 03:03 UTC: "I'd love us to build our own into the system" /
/// "I don't want so many places referencing the same items" / "if I'm trying to figure out where things show up and where things don't show up, there's no way
/// for me to do that." Loot lies on shelves he drags between (.Shelves), and so do wands, sceptres and staves; other gear is a line per base with a bar per
/// rarity (.Gear). A bracket's look and sound open on the right (.Look), "+" opens the picker (.Picker), the left says which filter this is and what becomes of
/// it (.Left), and the bar on top asks the app's agent.
/// </summary>
public partial class FilterView : UserControl
{
    static readonly FilterKind[] Loot = [FilterKind.Currency, FilterKind.Essences, FilterKind.Catalysts, FilterKind.Omens, FilterKind.Runes, FilterKind.UncutGems, FilterKind.LineageGems, FilterKind.Waystones, FilterKind.Keys];
    /// <summary>The kinds that lie on shelves and have no rarity.</summary>
    public static IReadOnlyList<FilterKind> LootKinds => Loot;
    static readonly FilterKind[] Gear = [FilterKind.Weapons, FilterKind.Armour, FilterKind.Jewellery, FilterKind.Flasks, FilterKind.Jewels, FilterKind.Uniques];

    FilterHost? _host;
    FilterKind _kind = FilterKind.Currency;
    FilterPlace _place = FilterPlace.Maps;
    readonly List<KindRow> _kinds = [];
    bool _opened, _filling;

    public FilterView()
    {
        InitializeComponent();
        _kinds.Add(new KindRow(null, "LOOT"));
        _kinds.AddRange(Loot.Select(k => new KindRow(k, FilterItem.KindName(k))));
        _kinds.Add(new KindRow(null, "GEAR"));
        _kinds.AddRange(Gear.Select(k => new KindRow(k, FilterItem.KindName(k))));
        Kinds.ItemsSource = _kinds;
        (HeadWhite.Text, HeadMagic.Text, HeadRare.Text) = ("White", "Magic", "Rare");
        IsVisibleChanged += async (_, _) => { if (IsVisible) await OpenAsync(); };
    }

    /// <summary>Set once by the window, before the page is first shown.</summary>
    public FilterHost? Host
    {
        get => _host;
        set
        {
            _host = value;
            if (value != null) value.Editor.Changed += Refresh;
            HookPrices();
        }
    }

    FilterEditor Editor => _host!.Editor;
    bool IsGear => _kind is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Flasks or FilterKind.Jewels;

    Task? _opening;

    /// <summary>Opens the filter last worked on, or sees whether its file changed since. Asked again each time the page is shown; the page and the agent asking
    /// at once wait for the same opening.</summary>
    public Task OpenAsync(string? name = null) => name == null && _opening is { IsCompleted: false } now ? now : _opening = OpenNowAsync(name);

    async Task OpenNowAsync(string? name)
    {
        if (_host == null) return;
        AskKey.Text = _host.TalkKey() is { Length: > 0 } key ? $"or press {key} and say it" : "";
        try
        {
            if (!_opened) WaitingWords.Text = "Opening your filter...";
            if (_host.Ready is { } ready) await ready();
            await Editor.OpenAsync(name);
            if (!_opened)
            {
                _opened = true;
                Refresh();
                // NeverSink's newest once a day, to place what his filter does not know yet; a check run reads only the kept copy.
                await Editor.LookUpstreamAsync(mayFetch: !_host.Test);
                // Round 126 (T174): what NeverSink's newest places and his filter does not know yet is placed by itself, once (FilterEditor.PlaceNewAsync).
                try
                {
                    if (await Editor.PlaceNewAsync() is { Count: > 0 } placed)
                        Say($"New item{(placed.Count == 1 ? "" : "s")} placed as NeverSink's newest filter has {(placed.Count == 1 ? "it" : "them")}: {FilterEditor.Listed(placed)}. Undo takes {(placed.Count == 1 ? "it" : "them")} back; Save writes {(placed.Count == 1 ? "it" : "them")} to the game.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Loot filter", "the new items were not placed", ex); }
            }
        }
        catch (FilterException ex) { Say(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("Loot filter", "the filter was not opened", ex);
            (Waiting.Visibility, Middle.Visibility, WaitingWords.Text) = (Visibility.Visible, Visibility.Collapsed, "The filter was not opened: " + ex.Message);
        }
    }

    // ---- the whole page ----

    void Refresh()
    {
        if (_host == null || !_opened) return;
        if (Editor.Problem is { } problem)
        {
            (Waiting.Visibility, Middle.Visibility, ProposalPage.Visibility, WaitingWords.Text) = (Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed, problem);
            return;
        }
        if (Editor.Sim == null) return;
        var sw = Stopwatch.StartNew();
        _dotted = Dots();
        _uniqueDots = UniqueDots();
        if (_host.Test) Log.Info($"FILTER page: {_dotted.Count} red dots: {string.Join(", ", _dotted.Order(StringComparer.Ordinal).Take(30))}; {_uniqueDots.Count} on unique bases: {string.Join(", ", _uniqueDots.Order(StringComparer.Ordinal).Take(30))}");
        ShowLeft();
        var proposal = Editor.Proposal;
        Waiting.Visibility = Visibility.Collapsed;
        ProposalPage.Visibility = proposal == null ? Visibility.Collapsed : Visibility.Visible;
        Middle.Visibility = proposal == null ? Visibility.Visible : Visibility.Collapsed;
        if (proposal != null) ShowProposal(proposal);
        ShowKind();
        ShowSide();
        if (_host.Test) Log.Info($"FILTER page: {_kind} drawn in {sw.ElapsedMilliseconds} ms");
    }

    static string Plain(string type) => string.Join(' ', type.TrimStart('0', '1', '2', '3', '4', '5', '6', '-', ' ').Split('-', ' ').Where(w => w.Length > 0).Select(w => w[0] + w[1..].ToLowerInvariant()));

    void ShowKind()
    {
        KindTitle.Text = FilterItem.KindName(_kind);
        GearTop.Visibility = IsGear || _kind == FilterKind.Uniques ? Visibility.Visible : Visibility.Collapsed;
        if (_kind == FilterKind.Uniques)
        {
            // Round 70: the Uniques page shows this strip for its prices bar only; the classes are built again when a gear kind is shown.
            Classes.Visibility = Visibility.Collapsed;
            Classes.Tag = null;
        }
        // The classes first: which one is on screen says whether it is the table or brackets.
        if (IsGear) ShowClasses();
        (LevelFrom.Visibility, RarityPick.Visibility) = (IsTable && !EveryLevel ? Visibility.Visible : Visibility.Collapsed, InBrackets ? Visibility.Visible : Visibility.Collapsed);
        ViewPick.Visibility = IsGear ? Visibility.Visible : Visibility.Collapsed;
        KindWords.ToolTip = IsGear ? "Exceptional: uncorrupted, with 2 or more sockets (3 or more on body armour and two-handed weapons) or quality over 20%. They always show, whatever is set for their base." : null;
        _filling = true;
        (ViewBrackets.IsChecked, ViewTable.IsChecked) = (InBrackets, !InBrackets);
        _filling = false;
        ShelfScroll.Visibility = IsTable ? Visibility.Collapsed : Visibility.Visible;
        GearPage.Visibility = IsTable ? Visibility.Visible : Visibility.Collapsed;
        if (IsTable) ShowGear(); else { ShowShelves(); ShowBorders(); } // round 109: the two lines under the Brackets too (the Table's ShowGear shows them)
        ShowPricesBar();
    }

    void Kinds_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Kinds.SelectedItem is not KindRow { Kind: { } kind }) return;
        ShowKindPage(kind);
    }

    void ShowKindPage(FilterKind kind)
    {
        if (_kind == kind) return;
        _kind = kind;
        ClearPicked();
        _look = null;
        _find = "";
        FindBox.Text = "";
        ShelfScroll.ScrollToTop();
        GearScroll.ScrollToTop();
        Refresh();
        Motion.Switched(Middle, "filter-kind", kind, (int)kind);
    }

    void Place_Checked(object sender, RoutedEventArgs e)
    {
        var place = ReferenceEquals(sender, PlaceCampaign) ? FilterPlace.Campaign : FilterPlace.Maps;
        if (_place == place || !IsInitialized) return;
        _place = place;
        Refresh();
    }

    string PlaceWords => _place == FilterPlace.Maps ? "in maps" : "in the campaign";

    // ---- the search box ----

    string _find = "";

    void Find_Changed(object sender, TextChangedEventArgs e)
    {
        FindHint.Visibility = FindBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_find == FindBox.Text.Trim()) return;
        _find = FindBox.Text.Trim();
        if (Editor.Sim != null) ShowKind();
    }

    static bool Holds(string find, params string[] texts) => find.Length == 0 || find.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => texts.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Nothing here has the words: says where they are found instead.</summary>
    void SayNoneFound(bool none)
    {
        NoneFound.Visibility = none && _find.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!none || _find.Length == 0) return;
        var at = Loot.Concat(Gear).Where(k => k != _kind).Select(k => (Kind: k, Item: Editor.Items!.Of(k).FirstOrDefault(i => Holds(_find, i.Name, k == FilterKind.Uniques ? string.Join(' ', Editor.Items.Uniques.GetValueOrDefault(i.Name) ?? []) : "")))).Where(x => x.Item != null).ToList();
        NoneFound.Text = at.Count == 0 ? $"No item has \"{_find}\" in its name." : $"Not here. Found in {string.Join(", ", at.Take(3).Select(x => $"{FilterItem.KindName(x.Kind)} ({x.Item!.Name})"))}.";
    }

    // ---- pictures (as the Compendium's: asked for only what is on screen, kept by GameArtImages) ----

    void Art_Loaded(object sender, RoutedEventArgs e) => ShowArt(sender);
    void Art_Changed(object sender, DependencyPropertyChangedEventArgs e) => ShowArt(sender);

    static async void ShowArt(object sender)
    {
        if (sender is not Image image) return;
        var row = image.DataContext as IHasItem;
        if (!ReferenceEquals(image.Tag, row)) (image.Tag, image.Source) = (row, null);
        if (row == null || image.Source != null || !image.IsVisible) return;
        if (await ArtAsync(row.Item, row.UniqueArt) is { } picture && ReferenceEquals(image.Tag, row)) image.Source = picture;
    }

    static async Task<ImageSource?> ArtAsync(FilterItem item, string? unique)
    {
        try
        {
            if (unique != null && await GameArtImages.ForUniqueAsync(unique) is { } own) return own;
            return await GameArtImages.ForNameAsync(item.Name);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            Log.Warn($"Loot filter: the picture of {item.Name} was not read ({ex.Message})");
            return null;
        }
    }

    // ---- changes ----

    /// <summary>Makes a change; a refusal is said in the bar on top, never swallowed.</summary>
    async Task Apply(string words, IReadOnlyList<FilterChange> changes, IReadOnlyList<FilterStyle>? looks = null, LevelBorders? borders = null, IReadOnlyList<BracketOff>? off = null)
    {
        try { await Editor.ApplyAsync(words, changes, looks, borders, off); }
        catch (FilterException ex) { Say(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Loot filter", "a change was not kept", ex);
            Say("The change was not kept: " + ex.Message);
        }
    }

    // ---- in words ----

    void AskBox_Changed(object sender, TextChangedEventArgs e) => AskHint.Visibility = AskBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    void AskBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Ask_Click(sender, e); } }
    void AskClose_Click(object sender, RoutedEventArgs e) => AskAnswer.Visibility = Visibility.Collapsed;

    /// <summary>The agent's answer, or the page's own word when something did not work.</summary>
    public void Say(string words)
    {
        AskWords.Text = words;
        AskAnswer.Visibility = Visibility.Visible;
    }

    async void Ask_Click(object sender, RoutedEventArgs e)
    {
        if (_host == null || AskBox.Text.Trim() is not { Length: > 0 } words || !AskButton.IsEnabled) return;
        (AskButton.IsEnabled, AskButton.Content, AskBox.IsReadOnly) = (false, "Asking...", true);
        try
        {
            Say(await _host.AskAsync(words, OnScreen()));
            AskBox.Clear();
        }
        catch (Exception ex)
        {
            Log.Error("Loot filter", "the question was not answered", ex);
            Say("No answer: " + ex.Message);
        }
        finally { (AskButton.IsEnabled, AskButton.Content, AskBox.IsReadOnly) = (true, "Ask", false); }
    }

    /// <summary>What he is looking at, so "these" and "this one" mean something to the agent.</summary>
    public string OnScreen()
    {
        var s = $"the Loot filter page, editing the filter \"{Editor.Name}\"; {FilterItem.KindName(_kind)}";
        if (IsTable) s += EveryLevel ? $", {_class}, every base" : $", {_class} from level {_level}";
        if (InBrackets) s += $", {_class} in brackets, " + (_rarity == EveryRarity ? "white, magic and rare together" : $"only the {Word(_rarity).ToLowerInvariant()} ones");
        s += ", " + PlaceWords;
        if (_find.Length > 0) s += $", searched for \"{_find}\"";
        if (!IsTable && _rows.Where(r => FilterShelves.IsLouder(r.Shelf)).Select(r => r.Name).ToList() is { Count: > 0 } louder) s += $"; louder brackets above Jackpot here: {string.Join(", ", louder)}";
        if (_look is { } l) s += $"; the look of the {l.Shelf} bracket is open";
        else if (PickedNames() is { Count: > 0 } names) s += "; picked: " + string.Join(", ", names.Take(12));
        return s;
    }

    /// <summary>Shows a kind, a class of gear from a level, or an item, as the agent's tools ask.</summary>
    public async Task<string> ShowForAgentAsync(FilterKind? kind, FilterPlace? place, string? item, string? gearClass = null, int? level = null)
    {
        await OpenAsync();
        if (Editor.Items is not { } items) return Editor.Problem ?? "no filter is open";
        FilterItem? found = null;
        if (item is { Length: > 0 })
        {
            found = FilterFinder.ByName(items, item) ?? throw new FilterException($"No item is named \"{item}\".");
            kind ??= items.Uniques.Any(u => u.Value.Contains(item, StringComparer.OrdinalIgnoreCase)) ? FilterKind.Uniques : found.Kind;
        }
        if (place is { } p) (p == FilterPlace.Maps ? PlaceMaps : PlaceCampaign).IsChecked = true;
        if (kind is { } k && k != FilterKind.Other) ShowKindPage(k);
        if (IsGear && (gearClass != null || level != null))
        {
            _class = gearClass ?? _class;
            if (level is { } l) _level = l;
            ShowKind();
        }
        if (found != null) PickItem(found);
        return OnScreen();
    }

    /// <summary>Opens a bracket's look on the right, as a click on its label does.</summary>
    public void ShowLookForAgent(FilterKind kind, string? rarity, FilterShelf shelf)
    {
        if (kind != _kind) ShowKindPage(kind);
        OpenLook(kind, rarity, shelf);
    }

    // ---- a change asked for in words, before it is made ----

    void ShowProposal(FilterProposal p)
    {
        ProposalTitle.Text = p.Words;
        ProposalYes.Content = $"Apply to {(p.Items.Count == 1 ? "it" : $"all {p.Items.Count}")}";
        // Both sides with every bracket on, as the proposal is made: a bracket he hid is said in words.
        var (items, now) = (Editor.Items!, Editor.Placed!);
        // CLAUDE-CHOICE(proposal-first-60): the first 60 items are drawn, the rest counted in the title's number | IMPLIES: "hide every armour under 65" opens at once.
        ProposalRows.ItemsSource = p.Changes.GroupBy(c => c.Item).Take(60).Select(g =>
        {
            var item = items.ByName[g.Key];
            var uniques = g.All(c => c.Rarity == "Unique") ? items.Uniques.GetValueOrDefault(item.Name) : null;
            // White, magic, rare, whatever order they were said in; a line that stays as it is only when the whole item does.
            var lines = g.OrderBy(c => c.Place).ThenBy(c => Array.IndexOf(FilterItem.AllRarities, c.Rarity)).Select(c => new ProposalLine((c.Rarity == "Normal" ? "White" : c.Rarity ?? "It") + (p.Changes.Any(x => x.Place != p.Place) ? c.Place == FilterPlace.Maps ? ", maps" : ", campaign" : ""),
                When(FilterWhen.Of(now, item, c.Rarity, c.Place), item, c.Rarity, c.Place), When(FilterWhen.Of(p.After, item, c.Rarity, c.Place), item, c.Rarity, c.Place))).ToList();
            if (lines.Where(l => l.Was != l.Now).ToList() is { Count: > 0 } moved) lines = moved;
            // As on the Uniques page (T138): the base's name and picture, its uniques under it.
            return new ProposalRow(item, item.Name, uniques is { Length: > 0 } ? string.Join(", ", uniques) : item.ByRarity ? $"level {item.DropLevel}" : FilterItem.KindName(item.Kind), lines, null);
        }).ToList();
    }

    /// <summary>"Good, always", "tier 5 and up", "not shown", "Good, which is hidden".</summary>
    string When(FilterWhen w, FilterItem item, string? rarity, FilterPlace place) => !w.Shows ? w.Words
        : (item.ByRarity && !item.ByBracket && rarity != "Unique" ? w.Words : FilterShelves.Of(w.Look) + (w.Words == "always" ? "" : ", " + w.Words))
          + (BracketOff.Hides(Editor.Plan.Off, item, rarity, place, w.Look) ? ", in a bracket you hid" : "");

    async void ProposalYes_Click(object sender, RoutedEventArgs e)
    {
        try { await Editor.ApplyProposalAsync(); }
        catch (FilterException ex) { Say(ex.Message); }
    }

    void ProposalNo_Click(object sender, RoutedEventArgs e) => Editor.DropProposal();
}
