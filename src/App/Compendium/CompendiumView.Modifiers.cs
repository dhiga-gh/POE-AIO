using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Modifiers sub-tab. Since round 151 T180's take B (Dillon 01-02 03:06 UTC: "this one best"), which replaced round 79's T152 design 1 (the bases as
/// tiles, every section a band that folded, prefixes and suffixes side by side in faint bubbles): the item classes under their headings on the left; the
/// class's header row - its name, its bases (a drop-down; a base picked shows what it can roll), the item level range, every tag, the search and an ⓘ;
/// the class's sections as pills with Both / Prefixes / Suffixes / Other; the picked section's prefixes and suffixes in two ledgers side by side - the
/// tiers inside the range, the tags, the poe2db weight - a click on a row opens its tiers under it (CompendiumView.Ledgers.cs, CompendiumView.ModRows.cs).
/// The rows' stars are stars.json's, as before.
/// </summary>
public partial class CompendiumView
{
    List<FamilyRow> _families = [];
    readonly List<TagFilter> _tagFilters = [];
    ModClass? _class;
    FamilyRow? _pickedFamily;
    bool _catalogueHooked;

    /// <summary>
    /// The fresh check's M3 (T85, the brief's 2b: the data built in the background, only the UI update on the window's thread): the class
    /// FillModifiers picks first has its families built on a pool thread as soon as the index is shown (CompendiumIndex.Families is pure data - the
    /// agent's compendium_search already builds it off the window's thread).
    /// CLAUDE-CHOICE(compendium-families-ahead): the Modifiers sub-tab is filled when its first class's families are built (a slice of the window's
    /// thread after them); a sub-tab click or the agent meanwhile waits for them | IMPLIES: the window answers while the first class is built; the
    /// Modifiers grid may show empty for that moment on a first open that lands on it; the cards' stars are set again from stars.json as the class is
    /// shown (T89's ApplyCardStars), so a star changed in between shows.
    /// </summary>
    void StartFamiliesAhead()
    {
        _familiesAhead = null;
        if (_index is not { } index || index.ModClasses.Count == 0) return;
        // POE2PT_COMPENDIUM_NO_AHEAD=1, Claude's check runs only: built on the window's thread as before (to measure both in one build).
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_NO_AHEAD") == "1") return;
        var cls = index.ModClasses[index.ModClasses.Count > 1 ? 1 : 0]; // the class FillModifiers picks (compendium-first-class)
        StarBook stars;
        try { stars = Stars.Current(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { stars = StarBook.Empty; }
        var mods = index.Set.Modifiers?.Mods ?? [];
        var catalogue = GameMods.Current is not null;
        _familiesAhead = Task.Run(() => (cls, catalogue, index.Families(cls, mods, stars)));
    }

    Task<(ModClass Cls, bool Catalogue, List<FamilyRow> Rows)>? _familiesAhead;

    /// <summary>The Modifiers sub-tab filled, its first class's families waited for first (compendium-families-ahead).</summary>
    async Task ModifiersFilledAsync()
    {
        if (_familiesAhead is { } ahead)
            try { await ahead; }
            catch (Exception ex) { Log.Error("Compendium", "the first class's modifiers were not built ahead (built on the window's thread instead)", ex); }
        EnsureFilled(Modifiers);
    }

    void FillModifiers()
    {
        ClassList.ItemsSource = _index!.ModClasses;
        // round 79: the classes under their headings (ModClass.GroupHead - compendium-class-headings); the list is in the headings' order already
        if (System.Windows.Data.CollectionViewSource.GetDefaultView(ClassList.ItemsSource) is System.Windows.Data.CollectionView view && view.CanGroup && view.GroupDescriptions is { Count: 0 } heads)
            heads.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ModClass.GroupHead)));
        // CLAUDE-CHOICE(compendium-first-class): the first class after "Every modifier" is picked on the first open | IMPLIES: the middle list opens on
        // one class's families (a short list), not on every mod.
        ClassList.SelectedIndex = _index.ModClasses.Count > 1 ? 1 : 0;
    }

    void ClassList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowClass(keep: false);

    /// <summary>
    /// Shows the picked class. keep: the same class shown again with new rows (the picker's catalogue read after the class was first shown) - F5 of the
    /// fresh check: his picked chips, the open row's detail and his scroll place are kept; only the rows are made again.
    /// </summary>
    void ShowClass(bool keep)
    {
        if (_index is null || ClassList.SelectedItem is not ModClass cls) return;
        var tagsOn = keep ? _tagFilters.Where(t => t.IsOn).Select(t => t.Tag).ToHashSet(StringComparer.Ordinal) : [];
        var open = keep && _pickedFamily is { } was ? (was.Section, was.Side, was.Text) : default((string, string, string)?);
        var offset = keep && FindChild<ScrollViewer>(FamilyGrid) is { } before ? before.VerticalOffset : 0;
        var watch = Stopwatch.StartNew();
        _class = cls;
        StarBook stars;
        try { stars = Stars.Current(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { stars = StarBook.Empty; }
        // compendium-families-ahead: the first class's families, built on a pool thread at ShowIndex, are used when they match (class, catalogue).
        var ahead = _familiesAhead;
        _familiesAhead = null;
        _families = !keep && ahead is { IsCompletedSuccessfully: true } done && ReferenceEquals(done.Result.Cls, cls) && done.Result.Catalogue == (GameMods.Current is not null)
            ? done.Result.Rows
            : _index.Families(cls, _index.Set.Modifiers?.Mods ?? [], stars);
        ApplyCardStars(stars); // T89: each row's star - its entry, else the picker's star with no entry
        // CLAUDE-CHOICE(compendium-check-open): POE2PT_COMPENDIUM_OPEN=<section>[;<section>...], Claude's check runs only (TestMode), picks the first
        // named section's pill as a click does ("*" picks none) | IMPLIES: nothing in his app.
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_OPEN") is { Length: > 0 } openAsk
            && openAsk.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(c => c != "*") is { } openName
            && _families.Select(f => f.Section).FirstOrDefault(s => string.Equals(s, openName, StringComparison.OrdinalIgnoreCase)) is { } openSection)
            _sectionPicks[ClassKey] = openSection;
        // The picker's catalogue not read yet (a first start): the class shows its kinds, and is read again once the catalogue is ready
        // (compendium-sections-from-catalogue).
        if (!cls.IsEvery && GameMods.Current is null && !_catalogueHooked)
        {
            _catalogueHooked = true;
            GameMods.Ready += _ => Dispatcher.BeginInvoke(() =>
            {
                if (ClassList.SelectedItem is not ModClass { IsEvery: false }) return;
                ShowClass(keep: true);
                if (TestMode) ApplyCheckRequest(); // a check run's picked row and scroll, again on the new rows
            });
        }
        FamilyTitle.Text = cls.IsEvery ? "Every modifier" : cls.Name;
        SetUpLevelRange();
        FillBasePick(cls, keep ? _pickedBase?.Base?.Id : null);
        // CLAUDE-CHOICE(compendium-tag-chips): the tag chips over the list are the class's ten most used mod tags; a picked chip keeps the families that
        // carry it (several picked: all of them) | IMPLIES: a rarer tag is found by typing it in the search instead.
        foreach (var t in _tagFilters) t.Changed -= ApplyModFilter;
        _tagFilters.Clear();
        // CLAUDE-CHOICE(compendium-lord-filters): the Abyssal Lords a class's modifiers name are filter chips before the ten tags, A to Z (UCM2: "Can we
        // make sure those are on there?") | IMPLIES: a class with desecrated modifiers shows three more chips; one picked keeps that lord's modifiers.
        var lords = _families.SelectMany(f => f.Lords).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        // compendium-tags-as-game-shows (TagColours.GameShows): the ten are counted among the tags the game shows, as the rows' chips are.
        Func<string, bool> shows = _index.ShowsTag;
        var common = _families.SelectMany(f => f.Tags).Where(t => shows(t) && !TagColours.IsLord(t)).GroupBy(t => t)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(10).Select(g => g.Key).ToList();
        var chips = new List<object>();
        foreach (var tag in lords.Concat(common))
        {
            var filter = new TagFilter(tag) { IsOn = tagsOn.Contains(tag) };
            filter.Changed += ApplyModFilter;
            _tagFilters.Add(filter);
            // the picture's thin line between the lords and the tags
            if (chips.Count == lords.Count && lords.Count > 0 && common.Count > 0) chips.Add(new TagDivider());
            chips.Add(filter);
        }
        TagFilters.ItemsSource = null;
        TagFilters.ItemsSource = chips;
        // T166: compendium-lists-rise (CompendiumView.Uniques.cs) - a chip is known by its class and tag, so the same class shown again moves nothing
        Theme.Motion.RiseNew(TagFilters, "compendium TagFilters", t => t is TagFilter x ? cls.Id + " / " + x.Tag : t is TagDivider ? cls.Id + " / |" : t);
        ShowInfo(cls, CompendiumIndex.WeightCreditLine(cls));
        // CLAUDE-CHOICE(compendium-detail-on-click): a new class closes the opened modifier; a click on a modifier opens its tiers under it, a click on it
        // again closes them (round 79: no detail beside the rows) | IMPLIES: the first look at a class is every row closed.
        PickFamily(null);
        _shownSection = "";
        ApplyModFilter();
        if (keep)
        {
            if (open is (string section, string side, string text) && _families.FirstOrDefault(f => f.Section == section && f.Side == side && f.Text == text) is { } again
                && _shownFamilies.Contains(again)) PickFamily(again);
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => FindChild<ScrollViewer>(FamilyGrid)?.ScrollToVerticalOffset(offset));
        }
        else if (FamilyGrid.Items.Count > 0 && FindChild<ScrollViewer>(FamilyGrid) is { } scroll) scroll.ScrollToTop();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => FitModHead(true)); // the tags of this class on one line or two (ledger-head-wrap)
        LogShown($"modifiers on {cls.Name} ({_families.Count} cards)", watch, FamilyGrid);
        // Claude's check runs only (TestMode, POE2PT_STAR_CHECK - MainWindow.StarsCheck.cs): the stars' check starts once, from the first class shown.
        if (TestMode && !_starCheckStarted && Environment.GetEnvironmentVariable("POE2PT_STAR_CHECK") is { Length: > 0 } && StarWindow is { } window)
        {
            _starCheckStarted = true;
            window.StartStarCheck(this);
        }
    }

    // ---- The rows' stars (T89) ----

    bool _starsHooked, _starCheckStarted;

    /// <summary>The window whose price check star code the rows use (MainWindow.StarsShared.cs); null while the Compendium is in no window.</summary>
    MainWindow? StarWindow => Window.GetWindow(this) as MainWindow;

    static StarBook ReadStars()
    {
        try { return Stars.Current(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return StarBook.Empty; }
    }

    /// <summary>
    /// Each row's star for the class shown: its stars.json entry (by the game's class id and the row's StarKey), else the affix picker's star with no
    /// entry (compendium-star-catalogue-gold, MainWindow.StarsShared.cs).
    /// CLAUDE-CHOICE(compendium-star-hybrid): a hybrid card (two or more lines) stars the hybrid as a whole, by its lines joined with " / ", as the affix
    /// picker does | IMPLIES: on a price check its star counts for each of its lines on an item that has all of them (hybrid-star-on-item); a card of one
    /// of those lines alone keeps a star of its own.
    /// CLAUDE-CHOICE(compendium-star-every-none): "Every modifier" shows no star - it is no item class, and stars.json keeps every star for a class |
    /// IMPLIES: a line is starred in a class's list; "Every modifier" is for looking through.
    /// </summary>
    void ApplyCardStars(StarBook book)
    {
        if (_class is not { IsEvery: false } cls || StarWindow is not { } window) return;
        foreach (var row in _families)
            if (row.StarKey.Length > 0) row.SetStar(book.Of(cls.Id, row.StarKey) ?? window.PickerPlainStar(cls.Id, row.StarKey));
    }

    /// <summary>
    /// The stars read again and drawn again on every row shown.
    /// CLAUDE-CHOICE(compendium-star-refresh): the rows' stars are read again from stars.json each time the ledgers come into view (the Compendium page or
    /// its Modifiers tab opened) and after each star click on a row | IMPLIES: a star set on the price check (or by hand in the file) shows on the rows
    /// when he comes back to the Compendium; nothing watches the file while the ledgers are in view (the price check is another page).
    /// </summary>
    void RefreshCardStars()
    {
        ApplyCardStars(ReadStars());
        foreach (var host in CardStarHosts()) DrawCardStar(host);
    }

    /// <summary>The star places of the rows drawn now (the ledgers' rows are virtualized: only those on screen are drawn).</summary>
    List<ContentControl> CardStarHosts() => Descendants<ContentControl>(FamilyGrid).Where(c => c.Tag as string == "card-star").ToList();

    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    void CardStar_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_starsHooked)
        {
            _starsHooked = true;
            FamilyGrid.IsVisibleChanged += (_, args) => { if (args.NewValue is true) RefreshCardStars(); };
        }
        DrawCardStar((ContentControl)sender);
    }

    void CardStar_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => DrawCardStar((ContentControl)sender);

    /// <summary>A row's star place: the price check's star button for its line (MainWindow.StarsShared.cs), or nothing on a row that cannot have one.</summary>
    void DrawCardStar(ContentControl host)
    {
        if (host.DataContext is not FamilyRow { StarKey.Length: > 0 } row || _class is not { IsEvery: false } cls || StarWindow is not { } window)
        {
            host.Content = null;
            host.Visibility = Visibility.Collapsed;
            return;
        }
        host.Visibility = Visibility.Visible;
        if (host.Content is Button shown) window.SharedStyleStar(shown, row.Star, cls.Id, row.StarKey);
        else host.Content = window.SharedStarButton(row.Star, cls.Id, row.StarKey, button => CardStar_Click(host, button));
    }

    /// <summary>
    /// A click on a row's star: the next star (none, gold, silver), saved at once in stars.json for the class by the price check's own save, as a
    /// price check line's or the picker's star click does; every row of the line shows it.
    /// </summary>
    void CardStar_Click(ContentControl host, Button button)
    {
        if (host.DataContext is not FamilyRow { StarKey.Length: > 0 } row || _class is not { IsEvery: false } cls || StarWindow is not { } window) return;
        var next = Stars.Next(row.Star);
        // S2: the star the row shows with no entry is written as no entry, so a full cycle is back to the catalogue's own state.
        if (MainWindow.SharedSaveStar(cls.Id, row.StarKey, next, window.PickerPlainStar(cls.Id, row.StarKey)) is { } error)
        {
            MainWindow.SharedStarError(button, error);
            return;
        }
        RefreshCardStars();
    }

    // ---- Claude's check runs of the rows' stars (MainWindow.StarsCheck.cs, TestMode and POE2PT_STAR_CHECK only; nothing calls these in his app) ----

    /// <summary>The rows of a line in the class shown and the stars they show; null while no row of a class has a star yet (the picker's catalogue
    /// not read).</summary>
    internal string? CheckStarState(string line)
    {
        if (_class is null || (!_class.IsEvery && !_families.Any(f => f.StarKey.Length > 0))) return null;
        var key = ModCategories.Key(line);
        var rows = _families.Where(f => f.StarKey.Length > 0 && ModCategories.Key(f.StarKey) == key).ToList();
        if (rows.Count == 0) return $"{_class.Name} ({_class.Id}) \"{line}\": no card with a star";
        var drawn = CardStarHosts().Where(h => h.DataContext is FamilyRow r && rows.Contains(r))
            .Select(h => h.Content is Button b ? b.Tag as string ?? "?" : "no button").ToList();
        return $"{_class.Name} ({_class.Id}) \"{line}\": card star {string.Join("/", rows.Select(r => r.Star).Distinct())} ({rows.Count} card(s), sections "
               + $"{string.Join(", ", rows.Select(r => r.Section).Distinct())}; drawn on screen: {(drawn.Count == 0 ? "none" : string.Join(", ", drawn))}; "
               + $"detail words \"{rows[0].StarText}\")";
    }

    /// <summary>Picks the pill of the line's first row and scrolls the row into view (the next step clicks its drawn button).</summary>
    internal string CheckStarBringIntoView(string line)
    {
        var key = ModCategories.Key(line);
        if (_families.FirstOrDefault(f => f.StarKey.Length > 0 && ModCategories.Key(f.StarKey) == key) is not { } row) return "no card of that line";
        if (row.Section != _shownSection) PickSection(row.Section);
        ScrollToCard(FamilyGrid, PlaceIn(FamilyGrid, row, -1));
        return $"its section \"{row.Section}\" picked, its row scrolled into view";
    }

    /// <summary>Clicks the drawn star button of the line's first row, as his mouse does (the button's Click).</summary>
    internal string CheckStarClick(string line)
    {
        var key = ModCategories.Key(line);
        var host = CardStarHosts().FirstOrDefault(h => h.DataContext is FamilyRow r && r.StarKey.Length > 0 && ModCategories.Key(r.StarKey) == key);
        if (host?.Content is not Button button) return "its card is not drawn: not clicked";
        var before = button.Tag as string;
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return $"clicked its drawn star button ({before} -> {(host.Content as Button)?.Tag})";
    }

    /// <summary>Picks a class in the left list by its name or id ("Every modifier" too).</summary>
    internal void CheckPickClass(string nameOrId)
    {
        if (_index?.ModClasses.FirstOrDefault(c => string.Equals(c.Name, nameOrId, StringComparison.OrdinalIgnoreCase)
                || (c.Id.Length > 0 && string.Equals(c.Id, nameOrId, StringComparison.OrdinalIgnoreCase))) is { } cls) ClassList.SelectedItem = cls;
    }

    /// <summary>The class shown and its stars: rows with a star place, their stars, and the star buttons drawn now.</summary>
    internal string CheckStarCount()
    {
        var hosts = CardStarHosts();
        var withButton = hosts.Count(h => h.Content is Button);
        return $"{_class?.Name}: {_families.Count} cards, {_families.Count(f => f.StarKey.Length > 0)} with a star place ("
               + string.Join(", ", _families.Where(f => f.StarKey.Length > 0).GroupBy(f => f.Star).Select(g => $"{g.Key} {g.Count()}")) + $"); drawn on screen: "
               + $"{hosts.Count} card(s), {withButton} star button(s)";
    }

    bool _checkSearched;

    /// <summary>
    /// CLAUDE-CHOICE(compendium-check-search): POE2PT_COMPENDIUM_SEARCH=&lt;words&gt;[;&lt;seconds&gt;], Claude's check runs only (TestMode), types the words in
    /// the Modifiers search as the voice agent does (applied at once), and with seconds clears them that long after - a picture of a search's pills
    /// and ledgers, or of the page back after it. It works only together with POE2PT_COMPENDIUM=modifiers:<class>[:<card>] (ApplyCheckRequest's
    /// modifiers case calls it) | IMPLIES: nothing in his app.
    /// </summary>
    void CheckSearch()
    {
        if (!TestMode || _checkSearched || Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_SEARCH") is not { Length: > 0 } ask) return;
        _checkSearched = true;
        var parts = ask.Split(';');
        void Type(string words)
        {
            SearchBox.Text = words;
            _searches[_sub] = words;
            _searchTimer.Stop();
            ApplySearch();
            Log.Info($"Compendium check search: \"{words}\" - {FamilyCount.Text} - pills: " + string.Join(", ",
                _sectionTabs.Select(t => $"{t.Name} {t.CountText}" + (t.IsCurrent ? " (picked)" : t.IsEmpty ? " (dimmed)" : ""))));
        }
        Type(parts[0]);
        if (parts.Length > 1 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var after))
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(after) };
            timer.Tick += (_, _) => { timer.Stop(); Type(""); };
            timer.Start();
        }
    }

    /// <summary>
    /// Every modifier the filters leave, in every section (not only the one the ledgers show) - the voice agent's pick looks here
    /// (CompendiumView.Agent.cs), and PickFamily picks the picked row's pill.
    /// </summary>
    List<FamilyRow> PickableFamilies() => _shownFamilies;

    void Side_Checked(object sender, RoutedEventArgs e) => ApplyModFilter();

    void ApplyModFilter()
    {
        if (_index is null || FamilyGrid is null) return;
        var watch = Stopwatch.StartNew();
        var words = SearchWords(Modifiers);
        var side = SidePrefix.IsChecked == true ? "prefix" : SideSuffix.IsChecked == true ? "suffix" : SideOther.IsChecked == true ? "other" : "";
        var tags = _tagFilters.Where(t => t.IsOn).Select(t => t.Tag).ToList();
        // The tick boxes (CompendiumView.Marks.cs): a family new in 1.0 or changed since 0.5; while one is ticked the two copy sections ("New in 1.0",
        // "New unique modifiers") are left out - each row shows once, in its own section.
        // CLAUDE-CHOICE(compendium-marks-skip-copy-sections) | IMPLIES: ticked, the "New in 1.0" pill is not shown; its rows are in their sections.
        var marks = MarkFilterOn;
        bool Copy(FamilyRow f) => f.Section == CompendiumBaseline.SectionName || f.Section == CompendiumIndex.NewUniqueSectionName;
        // round 79: each row's item level range and base picked (CompendiumView.ModRows.cs) - a row with no tier on the base picked is left out
        var (levelMin, levelMax) = LevelBounds();
        var basePicked = _pickedBase;
        var onBase = _onPickedBase;
        var shown = _families.Where(f => f.SetRange(levelMin, levelMax, basePicked, onBase) && (side.Length == 0 || f.Side == side) && tags.All(f.Tags.Contains) && CompendiumIndex.Matches(f.Search, words)
                                         && PassesMarks(f.IsNew, f.IsChanged) && !(marks && Copy(f))).ToList();
        // the pills: every section of the class in its order ("New in 1.0" first - its SectionOrder is the lowest)
        var sections = _families.Where(f => !(marks && Copy(f))).GroupBy(f => f.Section)
            .Select(g => (Name: g.Key, Order: g.Min(f => f.SectionOrder))).OrderBy(x => x.Order).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Name).ToList();
        ShowLedgers(shown, sections, side, watch);
        // F9 of the fresh check: the status line counts each modifier once - a modifier two groupings hold (a base prefix an essence also gives) has a row
        // in each section but is one prefix here.
        // CLAUDE-CHOICE(compendium-header-distinct): the status line's counts are distinct modifiers by side and words over every section, the section's
        // count its own rows | IMPLIES: the prefixes can be fewer than the sections' prefix rows added up.
        var distinct = shown.DistinctBy(f => (f.Side, f.Text)).ToList();
        int pre = distinct.Count(f => f.Side == "prefix"), suf = distinct.Count(f => f.Side == "suffix"), other = distinct.Count - pre - suf;
        if (TestMode)
            Log.Info($"Compendium sections: {_class?.Name}: " + string.Join("; ", shown.GroupBy(f => f.Section).Select(g =>
                $"{g.Key} {g.Count()} ({g.Count(f => f.Side == "prefix")} prefixes, {g.Count(f => f.Side == "suffix")} suffixes, {g.Count(f => f.Side == "other")} other)"
                + (g.Any(f => f.Subs.Count > 0) ? " [" + string.Join(", ", g.SelectMany(f => f.Subs.Select(n => (n, f))).GroupBy(x => x.n).Select(s =>
                    $"{s.Key} {s.Count()} ({s.Count(x => x.f.Side == "prefix")}P {s.Count(x => x.f.Side == "suffix")}S)")) + "]" : "")
                + (g.Any(f => f.Lords.Count > 0) ? " {" + string.Join(", ", g.SelectMany(f => f.Lords).GroupBy(l => l).Select(l => $"{l.Key} {l.Count()}")) + "}" : ""))));
        var withRows = shown.Select(f => f.Section).Distinct().Count();
        var dimmed = distinct.Count(f => f.IsDim);
        var inSection = shown.Count(f => f.Section == _shownSection);
        // the status line (the picture's): the section and its rows, then the class's counts under the filters, then where the weights come from.
        // CLAUDE-CHOICE(ledger-status-words): the picture's words but its "a pill picks the section; it fills both ledgers"; "· n with no tier in the range"
        // is kept from the header line before it; the weights' words only where weights show ("Every modifier" has none) | IMPLIES: the agent's summary of
        // the page (FamilyCount) reads "Base modifiers · 28 · 10 sections · ...".
        FamilyCount.Text = (_shownSection.Length > 0 ? $"{_shownSection} · {NumText(inSection)} · " : "")
                           + $"{withRows} {(withRows == 1 ? "section" : "sections")} · {pre} {(pre == 1 ? "prefix" : "prefixes")} · {suf} {(suf == 1 ? "suffix" : "suffixes")} · {other} other"
                           + (dimmed > 0 ? $" · {dimmed} with no tier in the range" : "")
                           + (_class is { } c && CompendiumIndex.WeightCreditLine(c).Length > 0 ? " · weights: poe2db estimates (credit under ⓘ)" : "");
        if (_pickedFamily is not null && !GridCards(FamilyGrid).Contains(_pickedFamily)) PickFamily(null);
    }

    /// <summary>
    /// Claude's check runs only (MainWindow.AnimShot.cs, kind "cardreopen", R1): step 0 opens the first row shown, step 1 closes it as a second click does,
    /// step 2 opens the same row again. Returns what it did. Nothing calls it in his app.
    /// </summary>
    internal string CheckReopenStep(int step)
    {
        if ((GridCards(FamilyGrid).OfType<FamilyRow>().FirstOrDefault() ?? PickableFamilies().FirstOrDefault()) is not { } first) return "no card in the class";
        if (step == 1)
        {
            PickFamily(null);
            return "its tiers closed (a click on it again)";
        }
        PickFamily(first);
        return first.Text;
    }

    /// <summary>Opens a row: marks it picked, which opens its tiers under it (round 79); null closes the open one.</summary>
    void PickFamily(FamilyRow? family, int place = -1)
    {
        // CLAUDE-CHOICE(compendium-pick-opens-section): a row picked in another section (the voice agent's pick, a check run) picks that section's pill
        // first, as his click on the pill does | IMPLIES: "show me <modifier>" shows its section's ledgers with its tiers open; that pill stays picked
        // for the class.
        if (family is not null && family.Section != _shownSection) PickSection(family.Section);
        if (_pickedFamily is not null) _pickedFamily.IsPicked = false;
        _pickedFamily = family;
        if (family is not null) family.IsPicked = true;
        _familyPlace = family is null ? -1 : place >= 0 ? place : PlaceIn(FamilyGrid, family, _familyPlace);
        if (family is not null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => ScrollToCard(FamilyGrid, PlaceIn(FamilyGrid, family, _familyPlace)));
    }
}
