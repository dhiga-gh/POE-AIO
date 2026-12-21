using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Compendium tab (design 14 / 14b / 14c / 14d): one glass card with four sub-tabs - Campaign, Modifiers, Uniques, Skills - a search box that
/// filters the picked sub-tab's list, and where the data came from. The data is data/game/*.json through <see cref="GameData.LoadAsync"/>, read off the
/// window's thread and turned into rows by <see cref="CompendiumIndex.Build"/> (also off it). Each sub-tab's code is a part of its own:
/// CompendiumView.Modifiers.cs, .Uniques.cs, .Skills.cs, .Campaign.cs.
/// </summary>
public partial class CompendiumView : UserControl
{
    CompendiumIndex? _index;
    bool _started;
    bool _settingSearch;
    readonly Dictionary<string, string> _searches = new(StringComparer.Ordinal);
    readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    const string Campaign = "campaign", Modifiers = "modifiers", Uniques = "uniques", Skills = "skills", Keywords = "keywords";
    /// <summary>T94 / T95 (round 18): the two web sub-tabs - shown whether or not the game's data has loaded (they need none of it).</summary>
    const string Tree = "tree", FilterBlade = "filterblade";
    /// <summary>The Regex sub-tab (CompendiumView.Regex.cs): his own saved regexes - shown whether or not the game's data has loaded (it needs none of it).</summary>
    const string Regexes = "regex";
    /// <summary>The Castle war sub-tab (CompendiumView.Castles.cs, Dillon 12-20 00:59 UTC): GGG's castles - shown whether or not the game's data has loaded.</summary>
    const string Castles = "castles";
    bool WebSub => _sub is Tree or FilterBlade;
    string _sub = Modifiers;

    public CompendiumView()
    {
        InitializeComponent();
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ApplySearch(); };
        // CLAUDE-CHOICE(compendium-first-sub-tab): the Modifiers sub-tab is the one shown first (the approved picture 14) | IMPLIES: the sub-tabs keep
        // the design's order Campaign, Modifiers, Uniques, Skills, with the second picked on the first open.
        TabModifiers.IsChecked = true;
        IsVisibleChanged += OnVisibleChanged;
        CompendiumGuide.Ready += OnGuideReady;
    }

    /// <summary>Claude's check runs only (the window's TestMode): the player's app never has it.</summary>
    bool TestMode => Window.GetWindow(this) is MainWindow { TestMode: true };

    /// <summary>
    /// CLAUDE-CHOICE(compendium-load-on-open): with Settings' LoadAllAtStart off, the data loads the first time the tab is shown (the control first
    /// becomes visible), never at the app's start; with it on (the default), the load at start (MainWindow.Preload.cs) reads data/game and makes the index
    /// once the window has shown, and this open shows both at once and checks them against the game's files afterwards (ShowHeldThenCheckAsync) | IMPLIES: off, an app that never opens the Compendium never reads data/game and the first open
    /// after a game patch waits 5-6 s for the build, with a line saying so; on, data/game is read (or built) at every start - the window's thread is never held.
    /// Not Loaded: WPF raises Loaded through the logical tree, so a closed tab's page gets it at the window's start (VERIFIED 12-06: a check run that
    /// never opened the tab built data/game); IsVisible is true only on screen.
    /// </summary>
    async void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_started || e.NewValue is not true) return;
        _started = true;
        EnsureRegexes(); // the Regex pill's count (compendium-regex-load-on-open)
        if (TestMode) ApplyWebCheckRequest(); // POE2PT_TREE_CHECK / POE2PT_FILTERBLADE_CHECK: open that sub-tab at once (CompendiumView.SkillTreeCheck.cs)
        var opened = System.Diagnostics.Stopwatch.StartNew();
        LoadingText.Text = "Reading the Compendium's data from data/game - after a game patch it is built again from the game's own files (about 6 s).";
        // The set the load at start (or the start-up check) holds, with its index made: shown at once, checked against the game's files afterwards.
        // POE2PT_COMPENDIUM_NO_HELD=1, Claude's check runs only: the open as before this change (waits for that check first), to compare the two.
        if (GameData.Current is { } held && CompendiumIndex.IsMade(held) && !(TestMode && Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_NO_HELD") == "1")
            && await ShowHeldThenCheckAsync(held, opened)) return;
        GameDataSet? set;
        try
        {
            _game = await Task.Run(FindGame);
            var gameMs = opened.ElapsedMilliseconds;
            var heldBefore = GameData.Current;
            set = await GameData.LoadAsync(_game);
            var dataMs = opened.ElapsedMilliseconds;
            if (set is null)
            {
                LoadingBar.Visibility = Visibility.Collapsed;
                LoadingText.Text = "No Compendium data: Path of Exile 2 was not found (Settings' game folder, Steam, Epic, the standalone client) and data/game has no files yet.";
                return;
            }
            var made = CompendiumIndex.IsMade(set);
            _index = await Task.Run(() => CompendiumIndex.Build(set));
            // Claude's check runs only: where the first open's wait goes (the game looked for, the data, the index).
            if (TestMode)
                Log.Info($"Compendium timing: the first open's parts - game found {gameMs} ms, data {dataMs - gameMs} ms (" +
                         (heldBefore is null ? "none held before" : ReferenceEquals(heldBefore, set) ? "the set held already" : "another set than the one held") +
                         $"), index {opened.ElapsedMilliseconds - dataMs} ms ({(made ? "kept" : "made now")})");
        }
        catch (Exception ex)
        {
            Log.Error("Compendium", "the Compendium's data was not loaded", ex);
            LoadingBar.Visibility = Visibility.Collapsed;
            LoadingText.Text = "The Compendium's data was not loaded: " + ex.Message;
            return;
        }
        var fill = System.Diagnostics.Stopwatch.StartNew();
        ShowIndex();
        if (TestMode) Log.Info($"Compendium timing: the first open's sub-tabs filled in {fill.ElapsedMilliseconds} ms (the window's thread)");
        ShowShrunk(set);
        LogShown("the first open (data read, index built, the first sub-tab drawn)", opened, CurrentPane());
        if (TestMode) ApplyCheckRequest();
    }

    /// <summary>
    /// The first open with Load everything at start's work done (Dillon 12-07 01:31 UTC: "I have the setting checked to load everything ... I think the
    /// compendium isn't loading by default."): the set already held (GameData.Current, from the load at start or the start-up check) and its index,
    /// made at start, are shown at once; then the open's usual check against the game's files (GameData.LoadAsync: the key, the schema, Path of
    /// Building 2's files) runs, and only when it gives another set (the game patched while the app ran) is that shown in its place.
    /// MEASURED 12-06 in check runs (a busy machine): before this, the first open after a finished load at start waited 1.6-6.8 s with the data and
    /// its index already made - 0.5-1.0 s of it this check (the game looked for 0.3-1.0 s, data/game's key 0.07-0.2 s), the rest the sub-tabs' fill
    /// (ShowIndex), which this does not change.
    /// CLAUDE-CHOICE(compendium-held-first): the held set is shown before the game's files are looked at again | IMPLIES: a game patch that landed
    /// while the app ran shows the old rows for the second or so of the check (or the build after it, about 6-15 s), then the new rows - with his
    /// picked sub-tab kept but his class, card and scroll place reset, as after an Accept.
    /// </summary>
    async Task<bool> ShowHeldThenCheckAsync(GameDataSet held, System.Diagnostics.Stopwatch opened)
    {
        // T85: one slice first, so a voice agent's open_compendium that showed the page (ShowForAgentAsync) picks its sub-tab before the fill - the
        // fill then starts with the one it asked for (compendium-fill-shown-first).
        await Dispatcher.Yield(DispatcherPriority.Background);
        try { _index = CompendiumIndex.Build(held); } // kept: made at start, returned at once
        catch (Exception ex)
        {
            Log.Error("Compendium", "the Compendium's held data was not shown - read as without the load at start", ex);
            return false;
        }
        var fill = System.Diagnostics.Stopwatch.StartNew();
        ShowIndex();
        if (TestMode)
            Log.Info($"Compendium timing: the first open showed the held set (made at start) at {opened.ElapsedMilliseconds} ms; its sub-tabs filled in {fill.ElapsedMilliseconds} ms (the window's thread)");
        ShowShrunk(held);
        LogShown("the first open (the held set, its index made at start, the first sub-tab drawn)", opened, CurrentPane());
        if (TestMode) ApplyCheckRequest();
        try
        {
            var check = System.Diagnostics.Stopwatch.StartNew();
            _game = await Task.Run(FindGame);
            var set = await GameData.LoadAsync(_game);
            if (TestMode)
                Log.Info($"Compendium timing: the open's check against the game's files took {check.ElapsedMilliseconds} ms after the rows showed - " +
                         (set is null || ReferenceEquals(set, held) ? "the same set, nothing shown again" : "another set, shown in its place"));
            if (set is null || ReferenceEquals(set, held)) return true;
            _index = await Task.Run(() => CompendiumIndex.Build(set));
            ShowIndex();
            ShowShrunk(set);
        }
        catch (Exception ex)
        {
            Log.Error("Compendium", "the Compendium's data was not checked against the game's files", ex);
        }
        return true;
    }

    /// <summary>
    /// The loaded index into the sub-tabs (the first open, and again after an Accept wrote a new set).
    /// MEASURED 12-06 in check runs (a busy machine): with the data and its index made at start, this fill is what the first open still waits for -
    /// 0.7-4.3 s, nearly all of it the Modifiers sub-tab's first class (FillModifiers -> ShowClass: 2.4 s of it in one run, the other three sub-tabs
    /// 0.24 s together). Since round 17 part H (T85): the shown sub-tab is filled first and each other one in a slice of its own after it
    /// (compendium-fill-shown-first), and the Modifiers sub-tab's first class is built off the window's thread (compendium-families-ahead).
    /// </summary>
    void ShowIndex()
    {
        if (_index is null) return;
        foreach (var line in _index.Missing) Log.Warn("Compendium: " + line);
        SourceText.Text = _index.Source;
        TabCampaign.Tag = _index.Acts.Count == 1 ? "1 act" : $"{_index.Acts.Count} acts";
        TabModifiers.Tag = _index.ModCount.ToString("N0", CultureInfo.InvariantCulture);
        TabUniques.Tag = _index.UniqueCount.ToString("N0", CultureInfo.InvariantCulture);
        TabSkills.Tag = (_index.Set.Skills?.Gems.Count ?? 0).ToString("N0", CultureInfo.InvariantCulture);
        TabKeywords.Tag = _index.Keywords.All.Count.ToString("N0", CultureInfo.InvariantCulture);
        LoadingPanel.Visibility = Visibility.Collapsed;
        ForgetArtMisses();
        // T85 (round 17 part H): the sub-tab shown is filled now, each other one in a slice of its own after it (EnsureFilled at Background priority),
        // so the window answers between them; a sub-tab picked before its slice came is filled when picked (ShowSub).
        // CLAUDE-CHOICE(compendium-fill-shown-first): the shown sub-tab first, the others after it in the order Modifiers, Uniques, Skills, Campaign |
        // IMPLIES: the agent's "Ogham Village" no longer waits for the Modifiers grid (213 ms of the 685 ms block measured); a sub-tab he picks in the
        // moment after the first open is filled on his click (as before, all at once).
        _filled.Clear();
        var version = ++_fillVersion;
        StartFamiliesAhead();
        var parts = System.Diagnostics.Stopwatch.StartNew();
        ShowSub(); // fills the shown sub-tab (EnsureFilled)
        if (TestMode) Log.Info($"Compendium timing: ShowIndex - the shown sub-tab ({_sub}) filled in {parts.ElapsedMilliseconds} ms; the others follow in slices of their own");
        foreach (var sub in new[] { Modifiers, Uniques, Skills, Keywords, Campaign })
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (version != _fillVersion || _filled.Contains(sub)) return;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                EnsureFilled(sub);
                if (TestMode) Log.Info($"Compendium timing: the {sub} sub-tab filled after the first in {watch.ElapsedMilliseconds} ms (a slice of its own)");
            });
    }

    /// <summary>The sub-tabs filled from the index shown (ShowIndex clears it), and which ShowIndex the queued fills belong to.</summary>
    readonly HashSet<string> _filled = new(StringComparer.Ordinal);
    int _fillVersion;

    /// <summary>A sub-tab's lists filled from the index, once per ShowIndex.</summary>
    void EnsureFilled(string sub)
    {
        if (_index is null || !_filled.Add(sub)) return;
        switch (sub)
        {
            case Modifiers:
                // compendium-families-ahead: filled once its first class's families are built (a later slice of the window's thread).
                if (_familiesAhead is { IsCompleted: false } ahead)
                {
                    _filled.Remove(Modifiers);
                    var version = _fillVersion;
                    ahead.ContinueWith(_ => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (version == _fillVersion) EnsureFilled(Modifiers); }),
                        TaskScheduler.Default);
                    return;
                }
                var fill = System.Diagnostics.Stopwatch.StartNew();
                var built = _familiesAhead is { IsCompletedSuccessfully: true };
                FillModifiers();
                if (TestMode) Log.Info($"Compendium timing: the Modifiers sub-tab filled in {fill.ElapsedMilliseconds} ms on the window's thread ({(built ? "its first class built ahead, off the window's thread" : "its first class built here")})");
                break;
            case Uniques: FillUniques(); break;
            case Skills: FillSkills(); break;
            case Keywords: FillKeywords(); break;
            case Campaign: FillCampaign(); break;
        }
    }

    static GameInstall? FindGame()
    {
        try { return GameInstall.Find(ConfigStore.Load<Settings>("settings.json").GameFolder); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // settings.json not read: the game is looked for in the usual places.
            return GameInstall.Find(null);
        }
    }

    // ---- sub-tabs and the search ----

    void SubTab_Checked(object sender, RoutedEventArgs e)
    {
        _sub = sender == TabCampaign ? Campaign : sender == TabUniques ? Uniques : sender == TabSkills ? Skills : sender == TabKeywords ? Keywords
            : sender == TabRegex ? Regexes : sender == TabCastles ? Castles : sender == TabTree ? Tree : sender == TabFilterBlade ? FilterBlade : Modifiers;
        // CLAUDE-CHOICE(compendium-search-per-tab): each sub-tab keeps its own search text; the box shows the picked one's | IMPLIES: a search typed
        // in Uniques is still there on coming back, and does not filter the other lists.
        _settingSearch = true;
        SearchBox.Text = _searches.GetValueOrDefault(_sub, "");
        _settingSearch = false;
        SearchHint.Text = _sub switch { Campaign => "Search a zone", Uniques => "Search the uniques", Skills => "Search the skills", Keywords => "Search the keywords", Regexes => "Search the regexes", Castles => "Search a castle: its number, name or faction", _ => "Search the modifiers" };
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        ShowSub();
        LogShown("the sub-tab " + _sub, watch, CurrentPane());
    }

    void ShowSub()
    {
        UpdateMarkBoxes();
        // The two web sub-tabs fill the pane whatever the game's data does; the head's search box is not theirs (the tree has its own on its page).
        // CLAUDE-CHOICE(tree-own-search): the Compendium's search box is hidden on the Skill tree and FilterBlade sub-tabs - the tree's search is the
        // box on its page | IMPLIES: a word typed in the Compendium's box never searches the tree; the box comes back on the other sub-tabs.
        SearchArea.Visibility = WebSub ? Visibility.Collapsed : Visibility.Visible;
        TreePane.Visibility = _sub == Tree ? Visibility.Visible : Visibility.Collapsed;
        FilterBladePane.Visibility = _sub == FilterBlade ? Visibility.Visible : Visibility.Collapsed;
        RegexPane.Visibility = _sub == Regexes ? Visibility.Visible : Visibility.Collapsed;
        CastlePane.Visibility = _sub == Castles ? Visibility.Visible : Visibility.Collapsed;
        if (_sub != Castles) CastlesHidden();
        if (WebSub)
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            ModifiersPane.Visibility = CampaignPane.Visibility = UniquesPane.Visibility = SkillsPane.Visibility = KeywordsPane.Visibility = Visibility.Collapsed;
            SourceText.Text = _sub == Tree ? TreeSourceText() : "filterblade.xyz - its own site, signed in as on Item search";
            if (_sub == Tree) TreeShown(); else FilterBladeShown();
            return;
        }
        TreeHidden();
        if (_sub == Regexes)
        {
            // His own list, not the game's data: shown at once, loaded or not.
            LoadingPanel.Visibility = Visibility.Collapsed;
            ModifiersPane.Visibility = CampaignPane.Visibility = UniquesPane.Visibility = SkillsPane.Visibility = KeywordsPane.Visibility = Visibility.Collapsed;
            ShowRegexes();
            Theme.Motion.Switched(RegexPane, "compendium sub-tab", _sub, 5); // UAN12: the sub-tab slides in from its side
            SourceText.Text = "Your own list: config\\" + RegexLibrary.FileName + "\nA click on a card copies its regex";
            return;
        }
        if (_sub == Castles)
        {
            // GGG's castles, not the game's data: shown at once, loaded or not.
            LoadingPanel.Visibility = Visibility.Collapsed;
            ModifiersPane.Visibility = CampaignPane.Visibility = UniquesPane.Visibility = SkillsPane.Visibility = KeywordsPane.Visibility = Visibility.Collapsed;
            CastlesShown();
            Theme.Motion.Switched(CastlePane, "compendium sub-tab", _sub, 6); // UAN12: the sub-tab slides in from its side
            return;
        }
        LoadingPanel.Visibility = _index is null ? Visibility.Visible : Visibility.Collapsed;
        if (_index is null) return;
        EnsureFilled(_sub);
        ModifiersPane.Visibility = _sub == Modifiers ? Visibility.Visible : Visibility.Collapsed;
        CampaignPane.Visibility = _sub == Campaign ? Visibility.Visible : Visibility.Collapsed;
        UniquesPane.Visibility = _sub == Uniques ? Visibility.Visible : Visibility.Collapsed;
        SkillsPane.Visibility = _sub == Skills ? Visibility.Visible : Visibility.Collapsed;
        KeywordsPane.Visibility = _sub == Keywords ? Visibility.Visible : Visibility.Collapsed;
        Theme.Motion.Switched(CurrentPane(), "compendium sub-tab", _sub, _sub switch { Campaign => 0, Modifiers => 1, Uniques => 2, Skills => 3, Keywords => 4, Regexes => 5, Tree => 6, _ => 7 }); // UAN12: the sub-tab slides in from its side
        SourceText.Text = _sub == Campaign
            ? "Zones and levels: the game files · layouts and notes:\nMobalytics' act guides (by Lolcohol), loaded when shown"
            : _index.Source;
        if (_sub == Campaign) CampaignOpened();
    }

    /// <summary>The picked sub-tab's pane (the timing lines time only a pane on screen).</summary>
    UIElement CurrentPane() => _sub switch { Campaign => CampaignPane, Uniques => UniquesPane, Skills => SkillsPane, Keywords => KeywordsPane, Regexes => RegexPane, Castles => CastlePane, Tree => TreePane, FilterBlade => FilterBladePane, _ => ModifiersPane };

    /// <summary>
    /// T166 (his pick A of 12-21 21:36 UTC, whose list said "every fold and editor closes as smoothly as it opens"): a detail or an editor on a pane's
    /// right (the gem detail, the unique detail, the regex editor, the Waystone regex builder) - which slides in when it opens (Switched) - fades out when
    /// it closes, then is collapsed and `then` runs; its group forgets what it showed, so the same card opened again slides in again.
    /// CLAUDE-CHOICE(compendium-pane-close-fade): a right-hand pane closes with Motion.Hide (it stops taking clicks and keys at once, fades out over 120 ms,
    /// then collapses), not ExpandOut - these panes are the pane's whole height, so folding their height would shrink them to their middle | IMPLIES: a
    /// closed detail or editor fades where it stood; what sat beside it widens when the fade ends, as it did at once before; in Performance mode all of it
    /// is at once.
    /// </summary>
    static void ClosePane(FrameworkElement pane, string group, Action? then = null)
    {
        Theme.Motion.Switched(pane, group, null, closed: true);
        Theme.Motion.Hide(pane, then);
    }

    /// <summary>A right-hand pane opened: a close of it still fading ends now (Motion.Settle - its `then` runs first), so the fade cannot collapse it.</summary>
    static void OpenPane(FrameworkElement pane)
    {
        Theme.Motion.Settle(pane);
        pane.Visibility = Visibility.Visible;
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_settingSearch) return;
        _searches[_sub] = SearchBox.Text;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    void ApplySearch()
    {
        if (_sub == Regexes) { ApplyRegexFilter(); return; } // his own list: searched whether or not the game's data has loaded
        if (_sub == Castles) { ApplyCastleSearch(); return; } // GGG's castles: searched whether or not the game's data has loaded
        if (_index is null) return;
        switch (_sub)
        {
            case Modifiers: ApplyModFilter(); break;
            case Uniques: ApplyUniqueFilter(); break;
            case Skills: ApplyGemFilter(); break;
            case Keywords: ApplyKeywordFilter(); break;
            case Campaign: ApplyZoneFilter(); break;
        }
    }

    /// <summary>A check request's card: the n-th card of the grid (1 = the first) or the first whose name is the words given.</summary>
    static object? CheckPick(ItemsControl grid, string pick, Func<object, string> name) =>
        CheckPick(grid.ItemsSource is List<object> rows ? rows.OfType<CardRow>().SelectMany(r => r.Cards).ToList() : [], pick, name);

    /// <summary>The same among these cards (the Modifiers grid's, folded sections' included - PickableFamilies).</summary>
    static object? CheckPick(List<object> cards, string pick, Func<object, string> name)
    {
        if (pick.Length == 0) return null;
        if (int.TryParse(pick, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n >= 1 && n <= cards.Count ? cards[n - 1] : null;
        return cards.FirstOrDefault(c => string.Equals(name(c), pick, StringComparison.OrdinalIgnoreCase));
    }

    string[] SearchWords(string sub) => CompendiumIndex.Words(_searches.GetValueOrDefault(sub, ""));

    /// <summary>
    /// POE2PT_COMPENDIUM, Claude's check runs only (TestMode): "modifiers:Spears", "uniques:Wand", "skills:Support gems", "campaign:1" - opens that
    /// sub-tab with that class, kind or act picked, so a check picture shows it. The player's app never reads it.
    /// CLAUDE-CHOICE(compendium-check-pick): a third part picks a card and opens its detail ("modifiers:Wands:3" - the third card, or a card by its
    /// name, among the class's cards with its sections folded too - the pick opens its section; "uniques:Every unique:Headhunter" a unique by name),
    /// POE2PT_COMPENDIUM_SECTION opens the section it brings to the top, and POE2PT_COMPENDIUM_GROUP picks a group of the Skills sub-tab's second menu ("Bows", "Uncut Support Gem (Level 2)") | IMPLIES: check
    /// runs only (TestMode); nothing is saved or searched.
    /// </summary>
    void ApplyCheckRequest()
    {
        if (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM") is not { Length: > 0 } request) return;
        Log.Info("Compendium check request: " + request);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var parts = request.Split(':', 3);
        var arg = parts.Length > 1 ? parts[1].Trim() : "";
        var pick = parts.Length > 2 ? parts[2].Trim() : "";
        bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        switch (parts[0].Trim().ToLowerInvariant())
        {
            case Modifiers:
                TabModifiers.IsChecked = true;
                if (!_filled.Contains(Modifiers)) { try { _familiesAhead?.Wait(); } catch (AggregateException) { } EnsureFilled(Modifiers); } // check runs only
                if (_index!.ModClasses.FirstOrDefault(c => Is(c.Name, arg) || Is(c.Id, arg)) is { } cls) ClassList.SelectedItem = cls;
                if (ClassList.SelectedItem is { } picked) ClassList.ScrollIntoView(picked);
                CheckSearch(); // POE2PT_COMPENDIUM_SEARCH (compendium-check-search, CompendiumView.Modifiers.cs)
                CheckLevels(); // POE2PT_COMPENDIUM_LEVELS (round 79, CompendiumView.ModRows.cs)
                CheckBase(); // POE2PT_COMPENDIUM_BASE (round 79)
                // With POE2PT_COMPENDIUM_SECTION, the picked card is that section's (a modifier two sections hold has a card in each).
                var inSection = (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_SECTION") ?? "").Split('+')[0];
                if (CheckPick(PickableFamilies().ToList<object>(), pick, c => inSection.Length > 0 && !Is(((FamilyRow)c).Section, inSection) ? "" : ((FamilyRow)c).Text) is FamilyRow family)
                    PickFamily(family);
                // CLAUDE-CHOICE(compendium-check-scroll): POE2PT_COMPENDIUM_SCROLL=<pixels>, check runs only, scrolls the modifier grid that far (a picture of a
                // section mid-way) | IMPLIES: nothing in his app.
                if (double.TryParse(Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_SCROLL"), NumberStyles.Float, CultureInfo.InvariantCulture, out var down))
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => FindChild<ScrollViewer>(FamilyGrid)?.ScrollToVerticalOffset(down));
                // CLAUDE-CHOICE(compendium-check-section): POE2PT_COMPENDIUM_SECTION=<section name>[+pixels], check runs only, brings that section's band to
                // the grid's top (and that many pixels further, to show it pinned) | IMPLIES: nothing in his app.
                if (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_SECTION") is { Length: > 0 } sectionWanted)
                {
                    var cut = sectionWanted.LastIndexOf('+');
                    var plus = cut > 0 && double.TryParse(sectionWanted[(cut + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var more) ? more : 0;
                    var sectionName = plus > 0 ? sectionWanted[..cut] : sectionWanted;
                    OpenSectionNamed(sectionName); // every section starts folded (compendium-sections-start-folded): the one pictured is opened
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
                    {
                        if (FamilyGrid.ItemsSource is not List<object> rows || FindChild<VirtualizingStackPanel>(FamilyGrid) is not { } stack) return;
                        var at = rows.FindIndex(r => r is SectionBand b && Is(b.Name, sectionName));
                        if (at < 0) { Log.Info($"Compendium check: no section \"{sectionName}\""); return; }
                        stack.BringIndexIntoViewPublic(at);
                        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
                        {
                            if (FindChild<ScrollViewer>(FamilyGrid) is { } viewer && FamilyGrid.ItemContainerGenerator.ContainerFromIndex(at) is FrameworkElement row)
                                viewer.ScrollToVerticalOffset(viewer.VerticalOffset + row.TransformToAncestor(viewer).Transform(new Point()).Y + plus);
                        });
                    });
                }
                LogShown("the check request " + request, watch, CurrentPane());
                break;
            case Uniques:
                TabUniques.IsChecked = true;
                if (_index!.UniqueGroups.FirstOrDefault(g => Is(g.Name, arg)) is { } group) UniqueGroupList.SelectedItem = group;
                if (pick.Length > 0 && UniqueGroupList.SelectedItem is UniqueGroup shownGroup
                    && shownGroup.Items.FirstOrDefault(u => Is(u.Name, pick)) is { } unique) PickUnique(unique);
                break;
            case Skills:
                TabSkills.IsChecked = true;
                if (_index!.GemKinds.FirstOrDefault(k => Is(k.Name, arg) || Is(k.Kind, arg)) is { } kind) GemKindList.SelectedItem = kind;
                if (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_GROUP") is { Length: > 0 } groupName
                    && GemGroupList.Items.OfType<GemGroup>().FirstOrDefault(g => Is(g.Name, groupName)) is { } gemGroup)
                    GemGroupList.SelectedItem = gemGroup;
                // CLAUDE-CHOICE(compendium-check-sort): POE2PT_COMPENDIUM_SORT=name, check runs only, presses the Skills page's "Name" button (T117) |
                // IMPLIES: nothing in his app.
                if (Is(Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_SORT") ?? "", "name")) GemSortName.IsChecked = true;
                if (CheckPick(GemGrid, pick, c => ((GemRow)c).Name) is GemRow gem) PickGem(gem);
                // CLAUDE-CHOICE(compendium-check-level): POE2PT_COMPENDIUM_LEVEL=<n>, check runs only, opens the picked gem's level n (the levels to 40,
                // 12-11) | IMPLIES: nothing in his app.
                if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_LEVEL"), out var checkLevel) && GemLevelPills.Items.Count > 0)
                    GemLevelPills.SelectedIndex = Math.Clamp(checkLevel, 1, GemLevelPills.Items.Count) - 1;
                LogShown("the check request " + request, watch, CurrentPane());
                break;
            // "keywords" or "keywords:<words>" - the Keywords sub-tab, searched for those words (check runs only)
            case Keywords:
                TabKeywords.IsChecked = true;
                if (arg.Length > 0) { _searches[Keywords] = arg; _settingSearch = true; SearchBox.Text = arg; _settingSearch = false; ApplyKeywordFilter(); }
                LogShown("the check request " + request, watch, CurrentPane());
                // CLAUDE-CHOICE(compendium-check-keyword-link): POE2PT_COMPENDIUM_LINK=1, check runs only, presses the first keyword link on the cards shown
                // (the link's own Click, as his mouse would) | IMPLIES: nothing in his app.
                if (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_LINK") == "1")
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
                    {
                        var link = Descendants<TextBlock>(KeywordPairs).SelectMany(t => t.Inlines.OfType<System.Windows.Documents.Hyperlink>()).FirstOrDefault();
                        Log.Info("Compendium check: keyword link " + (link?.Tag is KeywordRow to ? "pressed, to " + to.Term : "not found"));
                        link?.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent, link));
                        Log.Info($"Compendium check: after the link - sub-tab {_sub}, search \"{SearchBox.Text}\", first card " +
                                 ((KeywordPairs.ItemsSource as List<KeywordPair>)?.FirstOrDefault()?.Left.Term ?? "none"));
                    });
                break;
            // "regex" or "regex:<words>" - the Regex sub-tab, searched for those words; POE2PT_REGEX_EDIT=<title> opens that regex in the editor
            // (check runs only, for a picture of the editor)
            case Regexes:
                TabRegex.IsChecked = true;
                if (arg.Length > 0) { _searches[Regexes] = arg; _settingSearch = true; SearchBox.Text = arg; _settingSearch = false; ApplyRegexFilter(); }
                if (Environment.GetEnvironmentVariable("POE2PT_REGEX_EDIT") is { Length: > 0 } regexTitle) OpenRegexForCheck(regexTitle);
                // POE2PT_WAYSTONE_REGEX=<ir=40;mr=30;tier=15-16;rarity=magic;corrupted=no>, check runs only: the Waystone builder opened with those values.
                if (TestMode && Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_REGEX") is { Length: > 0 } waystoneWants) OpenWaystoneRegexForCheck(waystoneWants);
                LogShown("the check request " + request, watch, CurrentPane());
                break;
            case Campaign:
                TabCampaign.IsChecked = true;
                if (int.TryParse(arg, out var act) && _index!.Acts.FirstOrDefault(a => a.Number == act) is { } entry) PickAct(entry);
                break;
        }
        // CLAUDE-CHOICE(compendium-check-marks): POE2PT_COMPENDIUM_MARKS=new|changed|both, check runs only, ticks the head row's boxes on the sub-tab
        // asked for (their own Checked event, as his click would) | IMPLIES: nothing in his app.
        if (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_MARKS") is { Length: > 0 } marks)
        {
            OnlyNew.IsChecked = Is(marks, "new") || Is(marks, "both");
            OnlyChanged.IsChecked = Is(marks, "changed") || Is(marks, "both");
            Log.Info($"Compendium check: boxes New {OnlyNew.IsChecked}, Changed {OnlyChanged.IsChecked} on {_sub} (shown: {MarkBoxes.Visibility})");
        }
    }
}

/// <summary>The view's small converters.</summary>
public static class Converters
{
    /// <summary>An empty or null string: Collapsed.</summary>
    public static readonly IValueConverter EmptyCollapsed = new Fn(v => v is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed);
    public static readonly IValueConverter NullCollapsed = new Fn(v => v is null ? Visibility.Collapsed : Visibility.Visible);
    /// <summary>Null: Visible (a stand-in shown only while its picture has not come).</summary>
    public static readonly IValueConverter NullVisible = new Fn(v => v is null ? Visibility.Visible : Visibility.Collapsed);
    public static readonly IValueConverter TrueVisible = new Fn(v => v is true ? Visibility.Visible : Visibility.Collapsed);
    public static readonly IValueConverter FalseVisible = new Fn(v => v is true ? Visibility.Collapsed : Visibility.Visible);

    /// <summary>Dillon 12-11 18:34 UTC: "can we have commas in our numbers to make it more readable" - a number whose whole part has 4 digits or more,
    /// grouped by thousands ("1010.7" -> "1,010.7"); only what is shown changes, the text searched stays the game's own.</summary>
    public static readonly IValueConverter Grouped = new Fn(v => v is string s ? GroupDigits(s) : v ?? "");

    // CLAUDE-CHOICE(compendium-number-commas): a run of 4 or more digits not after a digit, a "." or a "," is grouped with "," (the decimals after
    // a point never are), on the Compendium's modifier, unique and skill-level lines | IMPLIES: names, sources, regexes and the search box are left
    // as they are; a 4-digit number of any other kind on those lines (none seen) would be grouped too.
    static readonly System.Text.RegularExpressions.Regex Digits = new(@"(?<![\d.,])\d{4,18}(?!\d)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static string GroupDigits(string s) =>
        s.Length < 4 ? s : Digits.Replace(s, m => long.Parse(m.Value, CultureInfo.InvariantCulture).ToString("#,0", CultureInfo.InvariantCulture));

    sealed class Fn(Func<object?, object> f) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => f(value);
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
