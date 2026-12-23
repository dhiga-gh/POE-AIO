using System.Globalization;
using System.IO;
using System.Windows;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Campaign;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>
/// The overlay on the game's Waystones tab (round 61). Dillon 12-17 02:00 UTC: "Can you build an overlay for in-game? Put a button on the actual Waystone tab
/// with the purpose of just highlighting them in-game, so that way you can, it's easier to find them."
/// While the tab is open in the game (WaystoneTabWatcher sees it), a button stands beside its page numbers (WaystoneBar). On a page not read yet it reads it
/// (the mouse goes over the page, as "Read my Waystone page" does); then it says how many searches the prices take and gets them at his next press; then it
/// puts a ring and the price on the Waystones worth picking out (WaystoneRings), and takes them off again. The step beside it changes from which price.
/// The same switch is on the app's "Waystone prices" card, and a line picked there is what is ringed in the game.
/// Round 64: the same on the Tablets page (Dillon 12-17 06:31 UTC: "I'm also going to want to build the same thing out for tablets"), and on a tab of his shop
/// (06:25: "I just want to check whether things are priced properly"), where the marks are the items whose asking price is off (MainWindow.ShopPage.cs).
/// Round 65 (12-17 14:42 UTC): "The overlay goes away when I hover over one of these. And then the other thing is, can we have like a dismiss overlay button? But
/// it just dismisses it for this page." The overlay stays while an item's own box is up, faint where the box lies over it (WaystoneRings.Faint), and the button has an x.
/// Round 82 (12-19 23:35 UTC): "Can we also add an overlay for this? Just to see, like, in game how much they're costing for like the relevant ones." The same
/// button and price rings on an ordinary tab of his stash, once it is read (an item of any size has its ring round all its slots).
/// CLAUDE-CHOICE(tab-button-both-places): "the actual Waystone tab" is taken as the game's own tab, and the card in the app has the switch too | IMPLIES: the
/// same highlight is turned on and off in either place.
/// </summary>
public partial class MainWindow
{
    readonly WaystoneTabWatch _tabWatch = new();
    WaystoneTabWatcher? _tabWatcher;
    WaystoneBar? _tabBar;
    WaystoneRings? _tabRings;
    TabState _tabState = TabState.Closed;

    /// <summary>The highlight is on. It stays as he left it from page to page, until the app closes.</summary>
    bool _highlightOn;
    /// <summary>The price it highlights from, in exalts, by the kind of page, once he has changed it; none: where it starts (StepsOf).</summary>
    readonly Dictionary<PageKind, double> _highlightFrom = [];

    /// <summary>At launch (from OnSourceInitialized, after the Alt overlay): the Settings box as overlay.json was left, and the watch when it is on. Never in a
    /// check run: it looks at the screen.</summary>
    void StartWaystoneOverlay()
    {
        WaystoneOverlayBox.IsChecked = OverlayConfig.Load().Waystones;
        Closed += (_, _) => StopTabWatch();
        if (WaystoneOverlayBox.IsChecked == true && !TestMode) StartTabWatch();
    }

    /// <summary>The Settings box: saved at once, as the Alt overlay's (overlay-saves-at-once); a check run's click writes and starts nothing.</summary>
    void WaystoneOverlayBox_Click(object sender, RoutedEventArgs args)
    {
        if (TestMode) return;
        var on = WaystoneOverlayBox.IsChecked == true;
        SaveOverlays(c => c.Waystones = on, "Waystone overlay", on);
        if (on) StartTabWatch();
        else StopTabWatch();
        ShowHighlightRow();
    }

    /// <summary>Changes one switch of overlay.json and leaves the others as they are.</summary>
    static void SaveOverlays(Action<OverlayConfig> change, string what, bool on)
    {
        var saved = OverlayConfig.Load();
        change(saved);
        try { saved.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{what}: {OverlayConfig.FileName} was not saved ({ex.Message}); it is {(on ? "on" : "off")} until the app closes.");
        }
    }

    void StartTabWatch()
    {
        if (_tabWatcher != null) return;
        TabSight? last = null;
        var queued = 0;
        var folder = _e.Settings.GameFolder;
        _tabWatcher = new WaystoneTabWatcher(sight =>
        {
            Volatile.Write(ref last, sight);
            // One call to the window's thread at a time, with the newest look.
            if (Interlocked.Exchange(ref queued, 1) == 0)
                Dispatcher.BeginInvoke(() =>
                {
                    Interlocked.Exchange(ref queued, 0);
                    if (_tabWatcher != null) TakeSight(Volatile.Read(ref last));
                });
        }, () => GameLog.ForGame(folder));
        _tabWatcher.Start();
        Log.Info("Waystone overlay on: a button on the game's Waystones and Tablets pages, on his shop and on an ordinary stash tab.");
    }

    void StopTabWatch()
    {
        if (_tabWatcher is null) return;
        _tabWatcher.Dispose();
        _tabWatcher = null;
        _tabState = _tabWatch.See(null);
        _tabBar?.Close();
        _tabRings?.Close();
        (_tabBar, _tabRings) = (null, null);
        Log.Info("Waystone overlay off.");
    }

    void TakeSight(TabSight? sight)
    {
        var before = _tabState.Known;
        _tabState = _tabWatch.See(sight);
        ShowTabOverlay();
        if (!ReferenceEquals(before, _tabState.Known)) ShowHighlightRow();
    }

    // ---------- what is highlighted ----------

    /// <summary>The line of the card picked in the app, when it is this page's: its Waystones are the highlighted ones, whatever they cost.</summary>
    WaystoneGroup? PickedOn(StashTab tab) =>
        _waystoneGroup is { } g && TabList.SelectedItem is TabRow row && ReferenceEquals(row.Tab, tab) && tab.Items.Any(i => InGroup(i, g)) ? g : null;

    /// <summary>
    /// Round 110, Dillon 12-23 18:03 UTC: "Also, there should be a floor. Things worth less than like 1C or less shouldn't get highlighted on the lowest
    /// setting, just because that highlights everything."
    /// CLAUDE-CHOICE(highlight-floor-1-chaos): the floor is 1 chaos at the exchange's rate of the hour, fixed (no setting), and an item at or under it is
    /// ringed by no price step and lies in no price bracket, on every page but his shop | IMPLIES: a Waystone or tablet page starts with every priced one
    /// over 1 chaos ringed (this changes T161 A, "every priced Waystone ringed"); the cheapest bracket is "1 to 3 chaos" in place of "under 3 chaos"; while
    /// the exchange has no chaos price there is no floor; a line picked on the Waystone prices card still rings all of its Waystones, whatever they cost.
    /// </summary>
    double HighlightFloorEx => _e.ExPer("chaos") ?? 0;

    /// <summary>Round 110: the bracket a price lies in, or -1 at or under the floor (highlight-floor-1-chaos).</summary>
    int BracketOfPrice(IReadOnlyList<double> edges, double ex) => ex > 0 && !HighlightSteps.AtOrUnder(ex, HighlightFloorEx) ? PriceBrackets.Of(edges, ex) : -1;

    /// <summary>Round 110: the floor shows in the cheapest bracket's words, while it is under that bracket's top.</summary>
    bool FloorInLastBracket(IReadOnlyList<double> edges) => edges.Count > 1 && HighlightFloorEx > 0 && HighlightFloorEx < edges[^2] * (1 - 1e-6);

    /// <summary>Round 110: how many of the tab's priced items are at or under the floor, so are never highlighted by price.</summary>
    int UnderFloor(StashTab tab) => tab.Items.Count(i => i.Price?.Ex is { } ex && ex > 0 && HighlightSteps.AtOrUnder(ex, HighlightFloorEx));

    /// <summary>The page's different prices and the one it highlights from now (-1: no price on the page, or none over the floor).</summary>
    (IReadOnlyList<double> Steps, int At) StepsOf(StashTab tab)
    {
        var steps = HighlightSteps.Of(tab, _e.ThresholdEx, HighlightFloorEx);
        // CLAUDE-CHOICE(tablets-highlight-all): a page of tablets starts with the price on every full one ("we would just go through and price check them as
        // they are") | IMPLIES: nearly no tablet is worth a divine, so a start at his notable price would ring the best one alone.
        // Round 88, T161 = A (Dillon 12-20: "Oh, I see. A is fine."): a Waystone page starts with every priced Waystone ringed, its price in the ring, as a
        // page of tablets does; the step's up arrow narrows it to the dearer ones. Before, it started at his notable price (1 divine), and his tier 15 page of
        // 60 rang 2 (12-20 03:28 UTC: "it just never showed me the waystones being highlighted").
        // CLAUDE-CHOICE(stash-tab-highlight-from-notable): an ordinary tab starts at his notable price, as "the relevant ones" (12-19 23:35 UTC) are taken
        // for those the Stash tabs page called notable | IMPLIES: the step's down arrow rings the cheaper ones; a tab with none that dear rings its dearest.
        return (steps, HighlightSteps.Start(steps, _highlightFrom.TryGetValue(tab.Page, out var from) ? from : tab.TabletPage || tab.WaystonePage ? 0 : _e.ThresholdEx));
    }

    /// <summary>Round 94: the bracket lit on the app's Price brackets card rings this page's items in it (stash-bracket-lit-every-page).</summary>
    bool BracketOn(StashTab tab) => _bracketOn && !tab.ShopPage;

    List<PricedItem> Wanted(StashTab tab)
    {
        if (PickedOn(tab) is { } g) return tab.Items.Where(i => InGroup(i, g)).ToList();
        if (BracketOn(tab)) return tab.Items.Where(InBracket).ToList();
        var (steps, at) = StepsOf(tab);
        return at < 0 ? [] : tab.Items.Where(i => i.Price?.Ex is { } ex && ex >= steps[at] * (1 - 1e-6) - 1e-9).ToList();
    }

    /// <summary>The highlighted Waystones (or tablets) as rings, on his shop the wrong prices; gone ones are left out.</summary>
    List<SlotRing> RingsOf(KnownPage page) => page.Kind == PageKind.Shop ? ShopMarks(page) : Wanted(page.Tab)
        .Select(i => (Item: i, Slot: i.Listing.Y * WaystonePage.Columns + i.Listing.X)).Where(x => page.Holds(x.Slot))
        .Select(x =>
        {
            // Round 82: on an ordinary tab an item takes its own size; a Waystone or a tablet on its own page takes one slot.
            var (w, h) = page.Kind == PageKind.Stash ? (Math.Max(1, x.Item.Listing.Item.W), Math.Max(1, x.Item.Listing.Item.H)) : (1, 1);
            if (x.Item.Price?.Ex is not { } ex) return new SlotRing(x.Slot, "?", StashRes("OnSurfaceMuted"), null, w, h);
            var (label, icon) = RingLabel(ex);
            return new SlotRing(x.Slot, label, PriceBrush(ex), icon, w, h);
        }).ToList();

    void SetHighlight(bool on)
    {
        _highlightOn = on;
        if (on) _tabWatch.BringBack(_tabState); // switched on in the app while this page's overlay is put away
        ShowTabOverlay();
        ShowHighlightRow();
    }

    void StepHighlight(int by)
    {
        if (_tabState.Known?.Tab is not { ShopPage: false } tab) return;
        if (PickedOn(tab) is not null)
        {
            // The x: the line picked in the app is let go, and the price step stands again.
            _waystoneGroup = null;
            if (TabList.SelectedItem is TabRow shown) DrawTab(shown.Tab);
        }
        else if (BracketOn(tab))
        {
            // Round 94: the step goes from bracket to bracket, and the app's card follows; up is the dearer one, which comes first on the card.
            // CLAUDE-CHOICE(bracket-step-skips-empty): a bracket with none of his priced items in it is stepped over | IMPLIES: the step can land on a bracket
            // with items on other tabs and none on this page ("Highlighting 0").
            var next = NextBracket(-by, tab);
            if (next < 0) return;
            PickBracket(next);
        }
        else
        {
            var (steps, at) = StepsOf(tab);
            if (at + by < 0 || at + by >= steps.Count) return;
            _highlightFrom[tab.Page] = steps[at + by];
        }
        ShowTabOverlay();
        ShowHighlightRow();
    }

    // ---------- the button ----------

    (int Done, int All) _pageReadAt, _pricesAt;
    /// <summary>A pricing run of Waystone pages alone is on.</summary>
    bool _waystoneRun;
    /// <summary>Why the last read or run from the game's button ended early: shown on the button for a few seconds.</summary>
    (string Title, string Sub)? _barNote;
    DateTime _barNoteUntil;
    (StashTab Tab, int Priced, DateTime At, int Searches, double Seconds)? _barPlan;

    void BarNote(string title, string sub)
    {
        (_barNote, _barNoteUntil) = ((title, sub), DateTime.UtcNow.AddSeconds(5));
        ShowTabOverlay();
    }

    /// <summary>How many searches the page's missing prices take, as the window before a run counts them; worked out again when the page changed, or after 10 s.</summary>
    (int Searches, double Seconds) SearchesFor(StashTab tab)
    {
        if (_barPlan is { } p && ReferenceEquals(p.Tab, tab) && p.Priced == tab.PricedCount && DateTime.UtcNow - p.At < TimeSpan.FromSeconds(10)) return (p.Searches, p.Seconds);
        var plan = MakeStashPlan([tab]);
        var searches = tab.Items.All(i => i.Price is not null) ? plan.OwnListings : plan.Searches; // a shop tab read again: only its asking prices are missing
        var seconds = WaystoneSeconds(searches, searches + plan.MoreFetches);
        _barPlan = (tab, tab.PricedCount, DateTime.UtcNow, searches, seconds);
        return (searches, seconds);
    }

    bool NeedsPrices(StashTab tab) => tab.Items.Any(i => i.Price is null) || NeedsAsks(tab);

    // ---------- round 68d: a run held by the trade site, and a run stopped ----------
    // Dillon 12-18 01:25 UTC: "my overlay is broken" - his T15 page's run stopped after 22 of its 23 searches, while it waited on the trade site's limit for the
    // last one: no error, no end lines in his log, and no word of what stopped it, so the button asked for "1 search" again with no rings.

    /// <summary>What stopped the run going now (the button on the game's page, the app's Stop, ...), for the line his log gets when it stops; null: nothing yet.</summary>
    string? _stopBy;

    /// <summary>Stops the run or read going now, and says what stopped it.</summary>
    void StopWork(string by)
    {
        if (_work is null) return;
        _stopBy ??= by;
        _work.Cancel();
    }

    /// <summary>
    /// How long the run's next search or fetch is held by the trade site's limits; null when nothing waits, or for under a second.
    /// CLAUDE-CHOICE(bar-says-trade-wait): while a page's run waits on the trade site's limits, the button's second line counts that wait down in place of
    /// "press to stop" | IMPLIES: a press still stops the run then; the count is the guard's (the site's limits, as the app keeps them).
    /// </summary>
    TimeSpan? TradeWait()
    {
        if (_checkWait is { } made) return made; // the check run's made-up wait (TestMode only)
        var now = DateTime.UtcNow;
        var held = _e.Guard.Status()
            .Where(p => (p.Policy == PoE2PriceTool.Net.Policies.Search || p.Policy == PoE2PriceTool.Net.Policies.Fetch) && p.Waiting > 0)
            .Select(p => (p.LockedUntilUtc ?? p.NextFreeUtc) is { } at ? at - now : TimeSpan.Zero)
            .DefaultIfEmpty(TimeSpan.Zero).Max();
        return held >= TimeSpan.FromSeconds(1) ? held : null;
    }

    /// <summary>Check runs only (WaystoneOverlayCheck): a made-up wait on the trade site, as no request is made there.</summary>
    TimeSpan? _checkWait;

    /// <summary>The button drawn again each second while a page's run is on, so the trade site's wait counts down (the watch redraws it only when the page changes).</summary>
    System.Windows.Threading.DispatcherTimer? _runTick;

    void TickWhileRun()
    {
        if (_runTick is null)
        {
            _runTick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _runTick.Tick += (_, _) =>
            {
                if (_waystoneRun) ShowTabOverlay();
                else _runTick.Stop();
            };
        }
        _runTick.Start();
    }

    /// <summary>The button as it should be now, with its x. Round 65: put away on this page, the eye alone; a page being read still says how far it is.</summary>
    BarView MakeBar(TabState s) => _tabWatch.Dismissed(s) && !_readingPage ? BarView.PutAway : BarWords(s) with { CanDismiss = !_readingPage && !_waystoneRun };

    BarView BarWords(TabState s)
    {
        if (_readingPage) return new BarView(_pageReadAt.All == 0 ? "Reading" : $"Reading {_pageReadAt.Done} of {_pageReadAt.All}", "move the mouse to stop");
        if (_waystoneRun) return new BarView(_pricesAt.All == 0 ? "Pricing" : $"Prices {_pricesAt.Done} of {_pricesAt.All}",
            TradeWait() is { } wait ? $"trade site limit, {Math.Ceiling(wait.TotalSeconds):0} s" : "press to stop");
        if (_barNote is { } note && DateTime.UtcNow < _barNoteUntil) return new BarView(note.Title, note.Sub);
        if (s.Known is not { Tab: { } tab } known) return s.Kind == PageKind.Shop ? new BarView("Check prices", "reads this tab first") : new BarView("Highlight", s.Kind == PageKind.Stash ? "reads this tab first" : "reads this page first");
        if (NeedsPrices(tab))
        {
            var (searches, seconds) = SearchesFor(tab);
            return new BarView("Get the prices", searches == 0 ? "no search needed"
                : $"{searches} search{(searches == 1 ? "" : "es")}, {(seconds < 100 ? $"about {Math.Ceiling(seconds / 10) * 10:0} s" : $"about {Math.Ceiling(seconds / 60):0} min")}");
        }
        if (tab.ShopPage) return ShopBar(s, tab);
        var count = RingsOf(known).Count;
        var (steps, at) = StepsOf(tab);
        var picked = PickedOn(tab);
        var bracket = picked is null && BracketOn(tab);
        (string, string)? step = !_highlightOn ? null : picked is { } g ? ("Picked in the app", g.Words) : bracket ? BracketStep()
            : steps.Count <= 1 || at < 0 ? null : at == 0 ? (UnderFloor(tab) > 0 ? $"Over {_e.Format(HighlightFloorEx)}" : "All of them", $"from {_e.Format(steps[0])}")
            : (_e.Format(steps[at]), "and up");
        return new BarView(_highlightOn ? $"Highlighting {count}" : $"Highlight {count}", s.Unread > 0 ? $"{s.Unread} new, not read" : _highlightOn ? "press to hide" : "press to show",
            On: _highlightOn, Again: true, Step: step, Picked: picked is not null,
            CanDown: bracket ? NextBracket(1, tab) >= 0 : at > 0, CanUp: bracket ? NextBracket(-1, tab) >= 0 : at < steps.Count - 1);
    }

    /// <summary>Round 94: the step's two lines for the lit bracket: "10 chaos" / "to 20 chaos", "100 chaos" / "and up", "Under 3 chaos" / "the cheapest";
    /// round 110, with the floor: "Over 1 chaos" / "to 3 chaos".</summary>
    (string, string) BracketStep()
    {
        var (b, e) = (_bracketPicked, _bracketEdges);
        return e.Count <= 1 ? ("Any price", "bracket") : b == 0 ? (_e.Format(e[0]), "and up")
            : b == e.Count - 1 ? FloorInLastBracket(e) ? ($"Over {_e.Format(HighlightFloorEx)}", $"to {_e.Format(e[^2])}") : ($"Under {_e.Format(e[^2])}", "the cheapest")
            : (_e.Format(e[b]), $"to {_e.Format(e[b - 1])}");
    }

    /// <summary>The overlay as it should be now: the button while the tab is open and its place is free, the rings while the highlight is on.</summary>
    void ShowTabOverlay()
    {
        if (_tabWatcher is null) return;
        var s = _tabState;
        var game = GameWindow.Find();
        if (!s.Open || s.Sight is not { } sight || GameWindow.ClientRectPx(game) is not { } px)
        {
            // T166 (his pick A: "the overlays fade in and out"): the button and the rings fade as a whole (waystone-bar-fade, waystone-rings-fade).
            _tabBar?.HideFaded();
            _tabRings?.HideFaded();
            _overlaySaid = null;
            return;
        }
        if (_tabBar is null)
        {
            _tabBar = new WaystoneBar();
            _tabBar.MainPressed += TabButtonPressed;
            _tabBar.AgainPressed += () => _ = ReadFromGameAsync();
            _tabBar.DownPressed += () => StepHighlight(-1);
            _tabBar.UpPressed += () => StepHighlight(1);
            _tabBar.DismissPressed += () => DismissPage(true);
            _tabBar.BackPressed += () => DismissPage(false);
        }
        _tabRings ??= new WaystoneRings();
        if (GameWindow.ToDips(px, _tabBar) is not { } at) return;

        // While a page is read the game shows each Waystone's own box as the mouse passes: the button stays, so it can say how far it is. Under the box of an
        // item he looks at it stays faintly; under anything else of the game's it is not shown.
        var bar = MakeBar(s);
        if (sight.ButtonFree || sight.Hovered || _readingPage)
        {
            _tabBar.Show(bar);
            // Round 82: no line under an ordinary tab's button is known, so it goes faint while an item's box is up with the mouse on the slots (stash-tab-button-place).
            var under = sight.Kind == PageKind.Stash ? sight.Hovered && sight.Box : !sight.ButtonFree;
            _tabBar.Dim(under && !_readingPage, !sight.StepFree);
            _tabBar.ShowStep((sight.StepFree || sight.Hovered) && !_readingPage);
            _tabBar.PlaceOver(at, sight.Place, PageLayout.Of(sight.Kind));
            _tabBar.ShowFaded();
        }
        else _tabBar.HideFaded();

        int? ringed = null;
        if (_highlightOn && !_readingPage && !_tabWatch.Dismissed(s) && s.Known is { } known && GameWindow.ToDips(px, _tabRings) is { } over)
        {
            var rings = RingsOf(known);
            ringed = rings.Count;
            _tabRings.Show(rings);
            _tabRings.PlaceOver(over, (int)px.Height, sight.Place, PageLayout.Of(sight.Kind));
            _tabRings.InSight(s);
            _tabRings.ShowFaded();
        }
        else _tabRings.HideFaded();
        SayOverlay(s, sight, bar, ringed);
    }

    /// <summary>The overlay's last line in his log, so it is written again only when it changes; null when no page is open.</summary>
    string? _overlaySaid;

    /// <summary>
    /// Round 88: a line in his log (DETAIL, log.txt only) each time what the overlay shows on the open page changes - the button's words, and how many rings
    /// it drew or why it drew none. Dillon 12-20 03:28 UTC: "No, it just never showed me the waystones being highlighted. I just couldn't even, like, I checked
    /// the thing and they weren't highlighted." His log then had the read and the prices, but not what the button and the rings showed.
    /// CLAUDE-CHOICE(overlay-says-what-it-shows): not while a page is read or priced (the button counts each slot and second then; those have lines of their
    /// own) | IMPLIES: the line after a read or a run says what it ended on.
    /// </summary>
    void SayOverlay(TabState s, TabSight sight, BarView bar, int? ringed)
    {
        if (_readingPage || _waystoneRun) return;
        var why = ringed is { } n ? $"{n} ring{(n == 1 ? "" : "s")} drawn"
            : !_highlightOn ? "no rings: the highlight is off"
            : _tabWatch.Dismissed(s) ? "no rings: put away on this page"
            : s.Known is null ? "no rings: the page is not known as read"
            : "no rings: no place for them on the game's window";
        var step = bar.Step is { } st ? $", the step \"{st.Title}\" / \"{st.Sub}\"" : "";
        var said = $"Waystone overlay, {sight.Kind} page: the button \"{bar.Title}\" / \"{bar.Sub}\"{step}, {why}.";
        if (said == _overlaySaid) return;
        _overlaySaid = said;
        Log.Detail(said);
    }

    /// <summary>The x on the button, and the eye left in its place: the overlay put away on the page open in the game, or back.</summary>
    void DismissPage(bool away)
    {
        if (away) _tabWatch.Dismiss(_tabState);
        else _tabWatch.BringBack(_tabState);
        Log.Detail($"Waystone overlay: {(away ? "put away on" : "back on")} {_tabState.Kind}{(_tabState.Kind is PageKind.Shop or PageKind.Stash ? $", the tab at {_tabState.ShopAt:0}" : $" {_tabState.Tier}, page {_tabState.Page}")}.");
        ShowTabOverlay();
        ShowHighlightRow();
    }

    /// <summary>The overlay is put away on this page, which is the one open in the game.</summary>
    bool PutAwayOn(StashTab tab) => ReferenceEquals(_tabState.Known?.Tab, tab) && _tabWatch.Dismissed(_tabState);

    void TabButtonPressed()
    {
        if (_readingPage || _waystoneRun) StopWork(_readingPage ? "the button on the game's page, while the page was read" : "the button on the game's page");
        else if (_tabState.Known?.Tab is not { } tab) _ = ReadFromGameAsync();
        else if (NeedsPrices(tab)) _ = PriceFromGameAsync(tab);
        else SetHighlight(!_highlightOn);
    }

    /// <summary>
    /// The page open in the game read from its own button: the game stays in front.
    /// CLAUDE-CHOICE(tab-button-asks-on-itself): the prices it then needs are got at a second press, the button saying how many trade searches that is; none are
    /// needed when every price is at hand, and the rings come up at once | IMPLIES: the app's window naming the searches does not come up over the game.
    /// </summary>
    async Task ReadFromGameAsync()
    {
        if (_work != null)
        {
            BarNote("Busy", "the app is pricing");
            return;
        }
        var page = await ReadPageAsync(_tabState.Open ? _tabState.Kind : PageKind.Waystones);
        if (page is null)
        {
            BarNote("Not read", _pageStopWords);
            return;
        }
        _highlightOn = true;
        if (!NeedsPrices(page)) LogPage(page); // a shop tab read again, its prices kept and its asking prices in the copies
        else if (SearchesFor(page).Searches == 0) await PriceFromGameAsync(page);
        ShowTabOverlay();
        ShowHighlightRow();
    }

    async Task PriceFromGameAsync(StashTab tab)
    {
        if (_work != null)
        {
            BarNote("Busy", "the app is pricing");
            return;
        }
        _highlightOn = true;
        await PricePageAsync(tab, saidGo: true);
        if (_pageNoteIsRun) BarNote("Prices stopped", "the app says why");
        ShowTabOverlay();
        ShowHighlightRow();
    }

    // ---------- the same switch on the app's card ----------

    void HighlightBox_Click(object sender, RoutedEventArgs args) => SetHighlight(((System.Windows.Controls.CheckBox)sender).IsChecked == true);

    /// <summary>The card's switch as it is now, and in words what it lights up on the page shown.</summary>
    void ShowHighlightRow()
    {
        HighlightBox.IsChecked = _highlightOn;
        HighlightBox.IsEnabled = WaystoneOverlayBox.IsChecked == true;
        // Round 64: the same switch on his shop's card.
        AskMarkBox.IsChecked = _highlightOn;
        AskMarkBox.IsEnabled = HighlightBox.IsEnabled;
        AskMarkSub.Text = AskMarkBox.IsEnabled && TabList.SelectedItem is TabRow { Tab: { ShopPage: true } asked } && PutAwayOn(asked) ? "put away on this tab: press the eye in the game, or off and on here"
            : AskMarkBox.IsEnabled ? "an arrow and the price to ask, while this tab is open in your shop" : "switched off in Settings";
        if (TabList.SelectedItem is not TabRow { Tab: { WaystonePage: true } tab }) return;
        var (steps, at) = StepsOf(tab);
        var count = Wanted(tab).Count;
        HighlightSub.Text = !HighlightBox.IsEnabled ? "switched off in Settings"
            : PutAwayOn(tab) ? "put away on this page: press the eye in the game, or off and on here"
            : PickedOn(tab) is { } g ? $"the {count} with {g.Words}"
            : BracketOn(tab) ? $"the {count} of the bracket lit on the Price brackets card, {BracketWords(_bracketPicked)}"
            : at < 0 ? UnderFloor(tab) > 0 ? $"none: every price on the page is {_e.Format(HighlightFloorEx)} or less" : "once the page has prices"
            : $"the {count} at {_e.Format(steps[at])} and up, or the line you click below";
    }
}
