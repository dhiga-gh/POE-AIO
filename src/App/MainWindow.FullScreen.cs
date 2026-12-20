using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.App.Compendium;

namespace PoE2PriceTool.App;

/// <summary>
/// T97, the Compendium's expander (Dillon 12-10 04:3x: "a full screen button so it just takes over the full screen like an expand sort of thing"),
/// CORRECTED by him 12-10 06:0x UTC: "When I said full screen, I didn't actually mean enter like literal full screen. I just meant that it's
/// essentially showing you the window like you're seeing it here" / "it is like a little bit of a jarring kind of like screen flash when it goes
/// full screen" / "Like I just want to take up the entire window." So the window itself never changes (its size, place and maximised state stay):
/// the Compendium's sub-tab takes the whole window - the header, the page tabs and the status line are hidden, nothing is moved to another window
/// (the browsers are windows of their own inside this one, WPF's airspace, so they stay where they are). The button again, or Esc, shows them again.
/// The Compendium's head row keeps only the button while expanded (no sub-tab switching then).
/// T111 (his 06:2x: "a little animation as it expands"): the header, the page tabs and the status line fold away and back over 200 ms, the
/// window's margins gliding with them (Theme.Motion.Fold / Slide - layout only, no transform over the browsers); at once in Performance mode.
/// Every page since 12-11 (Dillon 15:27 UTC: "can we also add an expand to the other main tabs which does the same thing as what it did in the
/// compendium and just fills the whole window? it can go below the edit prices in top right.  for item search can we also have an expand to fill in
/// the beside the copy url as well."): one state for the window (_beforeFullScreen), three ways in - the Compendium's button, the page button
/// (PageExpandButton, under Edit prices) and the trade site's (beside Copy URL, SetTradeFull) - and Esc or the same button out.
/// CLAUDE-CHOICE(page-expand-row): a page without a button of its own keeps a 44 px row at the top while expanded, the page button at its right, so
/// the button never covers the page's own top-right controls | IMPLIES: an expanded page starts 44 px under the window's top; the Compendium and the
/// trade site's expanded view start at the top (their own buttons are in their own head rows).
/// </summary>
public partial class MainWindow
{
    sealed record BeforeFullScreen(Thickness ShellMargin, Thickness PagesMargin, Visibility Header, Visibility Status, Visibility Strip);

    BeforeFullScreen? _beforeFullScreen;

    internal bool CompendiumFullScreen => _beforeFullScreen is not null;

    const double ExpandRow = 44; // page-expand-row
    const double StripKeepFree = 52; // page-expand-button: the tab row's right end left for the button (40 px and a gap)
    bool _stripKept, _compendiumLook, _tradeFull, _tradeMadeFull;
    Thickness _browserCardMargin;

    /// <summary>Called once from the constructor: Esc leaves full screen (the browsers' pages tell the app of theirs).</summary>
    void SetUpFullScreen()
    {
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _beforeFullScreen is null) return;
            ExitCompendiumFullScreen();
            e.Handled = true;
        };
        Loaded += (_, _) => { if (TestMode) _ = RunExpanderCheckAsync(); }; // POE2PT_EXPANDER_CHECK, check runs only
        Pages.Loaded += (_, _) =>
        {
            if (_stripKept || FindDescendant<TabPanel>(Pages) is not { } strip) return;
            _stripKept = true;
            var m = strip.Margin;
            strip.Margin = new Thickness(m.Left, m.Top, m.Right + StripKeepFree, m.Bottom);
        };
        Pages.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, Pages)) return;
            if (_beforeFullScreen is not null) Theme.Motion.Slide(Pages, FullPagesMargin());
            SyncExpanders();
        };
        SyncExpanders();
    }

    void PageExpand_Click(object sender, RoutedEventArgs e) => ToggleCompendiumFullScreen();

    void LiveBrowserExpand_Click(object sender, RoutedEventArgs e) => SetTradeFull(!_tradeFull);

    /// <summary>The page shown has a button of its own for this (the Compendium; Item search while the trade site fills the window).</summary>
    bool PageHasOwnExpander => ReferenceEquals(Pages.SelectedItem, CompendiumPage) || (_tradeFull && ReferenceEquals(Pages.SelectedItem, LivePage));

    /// <summary>The pages' margin while expanded (page-expand-row).</summary>
    Thickness FullPagesMargin() => PageHasOwnExpander ? new Thickness(0) : new Thickness(0, ExpandRow, 0, 0);

    /// <summary>The three buttons and the Compendium's head row as the state now is.</summary>
    void SyncExpanders()
    {
        var full = _beforeFullScreen is not null;
        var look = full && ReferenceEquals(Pages.SelectedItem, CompendiumPage);
        if (look != _compendiumLook)
        {
            _compendiumLook = look;
            Compendium?.SetFullScreenLook(look);
        }
        PageExpandButton.Visibility = PageHasOwnExpander ? Visibility.Collapsed : Visibility.Visible;
        PageExpandButton.Margin = full ? new Thickness(0, 2, 2, 0) : new Thickness(0, 6, 6, 0);
        PageExpandButton.Content = full ? "\uE73F" : "\uE740"; // Back to window / Full screen, as the Compendium's
        PageExpandButton.ToolTip = full ? "Show the window's header, page tabs and status line again (Esc)" : "Expand: this page fills the whole window (Esc or this button again to go back)";
        LiveBrowserExpandButton.Content = _tradeFull ? "\uE73F" : "\uE740";
        LiveBrowserExpandButton.ToolTip = _tradeFull ? "Show the left pane and the window's header, page tabs and status line again (Esc)"
                                                     : "Expand: the trade site fills the whole window (Esc or this button again to go back)";
    }

    /// <summary>
    /// The trade site's expand (trade-expand): the left pane hidden and the browser's card across the page, with the window expanded; off, the page as
    /// it was and the window back too when this button expanded it.
    /// </summary>
    void SetTradeFull(bool on)
    {
        if (on == _tradeFull) return;
        if (on && _liveExpanded) LiveExpand_Click(this, new RoutedEventArgs()); // the list's full view hides the browser: back to the page first
        _tradeFull = on;
        if (on)
        {
            _browserCardMargin = LiveBrowserCard.Margin;
            LiveListCard.Visibility = Visibility.Collapsed;
            Grid.SetColumn(LiveBrowserCard, 0);
            Grid.SetColumnSpan(LiveBrowserCard, 2);
            LiveBrowserCard.Margin = new Thickness(0);
            _tradeMadeFull = _beforeFullScreen is null;
            if (_tradeMadeFull) EnterCompendiumFullScreen();
            else Theme.Motion.Slide(Pages, FullPagesMargin());
        }
        else
        {
            LiveListCard.Visibility = Visibility.Visible;
            Grid.SetColumn(LiveBrowserCard, 1);
            Grid.SetColumnSpan(LiveBrowserCard, 1);
            LiveBrowserCard.Margin = _browserCardMargin;
            var madeFull = _tradeMadeFull;
            _tradeMadeFull = false;
            if (madeFull && _beforeFullScreen is not null) ExitCompendiumFullScreen();
            else if (_beforeFullScreen is not null) Theme.Motion.Slide(Pages, FullPagesMargin());
        }
        SyncExpanders();
        Log.Info($"Trade site expanded: {(on ? "on" : "off")} (the window expanded {_beforeFullScreen is not null}; {ActualWidth:0}x{ActualHeight:0}).");
    }

    internal void ToggleCompendiumFullScreen()
    {
        if (_beforeFullScreen is null) EnterCompendiumFullScreen();
        else ExitCompendiumFullScreen();
    }

    CompendiumView? Compendium => CompendiumPage.Content as CompendiumView;

    internal void EnterCompendiumFullScreen()
    {
        if (_beforeFullScreen is not null) return;
        var strip = FindDescendant<TabPanel>(Pages);
        // The margins' own values (not where a glide back is half-way).
        _beforeFullScreen = new BeforeFullScreen((Thickness)Shell.GetAnimationBaseValue(MarginProperty), (Thickness)Pages.GetAnimationBaseValue(MarginProperty),
            HeaderBand.Visibility, StatusBar.Visibility, strip?.Visibility ?? Visibility.Visible);
        Theme.Motion.Fold(HeaderBand, show: false);
        Theme.Motion.Fold(StatusBar, show: false);
        if (strip is not null) Theme.Motion.Fold(strip, show: false);
        Theme.Motion.Slide(Shell, new Thickness(0));
        Theme.Motion.Slide(Pages, FullPagesMargin());
        SyncExpanders();
        Log.Info($"Expanded: {(Pages.SelectedItem as TabItem)?.Header} fills the window ({WindowState}, {ActualWidth:0}x{ActualHeight:0}; the window unchanged).");
    }

    internal void ExitCompendiumFullScreen()
    {
        if (_beforeFullScreen is not { } was) return;
        _beforeFullScreen = null;
        if (_tradeFull) SetTradeFull(false); // the trade site's expand ends with the window's
        Back(HeaderBand, was.Header);
        Back(StatusBar, was.Status);
        if (FindDescendant<TabPanel>(Pages) is { } strip) Back(strip, was.Strip);
        Theme.Motion.Slide(Shell, was.ShellMargin);
        Theme.Motion.Slide(Pages, was.PagesMargin);
        SyncExpanders();
        Log.Info($"Expanded: off (the window's header, page tabs and status line shown again; {WindowState}, {ActualWidth:0}x{ActualHeight:0}).");
    }

    /// <summary>A band shown again as it was before the expander: folded back in when it was shown.</summary>
    static void Back(FrameworkElement band, Visibility was)
    {
        if (was == Visibility.Visible) Theme.Motion.Fold(band, show: true);
        else band.Visibility = was;
    }

    static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>
    /// Claude's check runs only: POE2PT_EXPANDER_CHECK=&lt;folder&gt; - the Compendium's Skill tree, FilterBlade and Modifiers sub-tabs each pictured
    /// before, full screen and after (left by Esc in the tree's page, by Esc in the window, by the button), the window's size and place compared
    /// with what they were; then the trade site's browser and FilterBlade's asked whether they still answer, and the Item search page pictured.
    /// </summary>
    async Task RunExpanderCheckAsync()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_EXPANDER_CHECK") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        await Task.Delay(TimeSpan.FromSeconds(4));
        Width = 1600; // a size of its own, so the return to it is seen
        Height = 900;
        Pages.SelectedItem = CompendiumPage;
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (Compendium is not { } comp) { Log.Info("Expander check: no Compendium"); return; }
        foreach (var (sub, leave) in new[] { ("tree", "Esc in the tree's page"), ("filterblade", "Esc in the window"), ("modifiers", "the button again") })
        {
            comp.PickSubForCheck(sub);
            await Task.Delay(TimeSpan.FromSeconds(sub == "modifiers" ? 3 : 7));
            var before = (WindowState, Left, Top, Width, Height);
            Shot(Path.Combine(folder, $"expander_{sub}_1_before.png"));
            // T111: a picture 100 ms into the motion going in (the tree) and coming back (FilterBlade); Modifiers in Performance mode, no motion.
            var heldBefore = Backdrop.Held;
            if (sub == "modifiers") Backdrop.Held = true;
            if (sub == "tree") CaptureExpander(folder, $"expander_{sub}_1b_going_in_100ms.png", before);
            comp.PressExpanderForCheck();
            if (sub == "modifiers") Log.Info($"Expander check: Performance mode on - the motions running right after the press: {Theme.Motion.LiveClockTimes()}");
            await Task.Delay(TimeSpan.FromSeconds(2));
            Shot(Path.Combine(folder, $"expander_{sub}_2_full.png"));
            var on = (WindowState, Left, Top, Width, Height);
            if (sub == "filterblade") CaptureExpander(folder, $"expander_{sub}_2b_coming_back_100ms.png", before);
            switch (sub)
            {
                case "tree": Log.Info("Expander check: " + await comp.EscapeInTreePageForCheck()); break;
                case "filterblade":
                    RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    break;
                default: comp.PressExpanderForCheck(); break;
            }
            await Task.Delay(TimeSpan.FromSeconds(2));
            Backdrop.Held = heldBefore;
            Shot(Path.Combine(folder, $"expander_{sub}_3_after.png"));
            var after = (WindowState, Left, Top, Width, Height);
            Log.Info($"Expander check: {sub} - before {before}, full {on}, after {after} (left by {leave}); full screen now {CompendiumFullScreen}; " +
                     $"restored exactly: {before == after}");
        }
        Log.Info("Expander check: FilterBlade after the round trips - " + await comp.FilterBladeProbeForCheck());
        Pages.SelectedItem = LivePage;
        await Task.Delay(TimeSpan.FromSeconds(2));
        var trade = _siteBrowser?.CoreWebView2 is { } core ? await core.ExecuteScriptAsync("document.readyState + ' ' + location.href") : "no browser";
        Log.Info($"Expander check: the trade site's browser after the round trips answers {trade}, {_siteBrowser?.ActualWidth:0}x{_siteBrowser?.ActualHeight:0}, visible {_siteBrowser?.IsVisible}");
        Shot(Path.Combine(folder, "expander_trade_after.png"));
        // 12-11: the trade site's expand (on, then Esc) and the page button on Price check (on, to the Compendium and back while on, then the button).
        var size = (WindowState, Left, Top, Width, Height);
        SetTradeFull(true);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Shot(Path.Combine(folder, "expander_trade_full.png"));
        Log.Info($"Expander check: trade site expanded - the browser {_siteBrowser?.ActualWidth:0}x{_siteBrowser?.ActualHeight:0} in a {ActualWidth:0}x{ActualHeight:0} window; " +
                 $"the left pane {LiveListCard.Visibility}, the page button {PageExpandButton.Visibility}, the window expanded {CompendiumFullScreen}");
        RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        await Task.Delay(TimeSpan.FromSeconds(2));
        Shot(Path.Combine(folder, "expander_trade_esc.png"));
        Log.Info($"Expander check: trade site after Esc - the left pane {LiveListCard.Visibility}, the browser {_siteBrowser?.ActualWidth:0}x{_siteBrowser?.ActualHeight:0}, " +
                 $"expanded {CompendiumFullScreen}, the window as before: {(WindowState, Left, Top, Width, Height) == size}");
        Pages.SelectedItem = PriceCheckPage;
        await Task.Delay(TimeSpan.FromSeconds(2));
        Shot(Path.Combine(folder, "expander_page_1_before.png"));
        PageExpand_Click(PageExpandButton, new RoutedEventArgs());
        await Task.Delay(TimeSpan.FromSeconds(2));
        Shot(Path.Combine(folder, "expander_page_2_full.png"));
        Pages.SelectedItem = CompendiumPage;
        await Task.Delay(TimeSpan.FromSeconds(2));
        Shot(Path.Combine(folder, "expander_page_3_compendium_while_full.png"));
        Log.Info($"Expander check: expanded, switched to the Compendium - the page button {PageExpandButton.Visibility}, the pages' margin {Pages.Margin}");
        Pages.SelectedItem = PriceCheckPage;
        await Task.Delay(TimeSpan.FromSeconds(2));
        PageExpand_Click(PageExpandButton, new RoutedEventArgs());
        await Task.Delay(TimeSpan.FromSeconds(2));
        Shot(Path.Combine(folder, "expander_page_4_after.png"));
        Log.Info($"Expander check: page button round trip - expanded now {CompendiumFullScreen}, the window as before: {(WindowState, Left, Top, Width, Height) == size}");
        Log.Info("Expander check: done");
    }

    /// <summary>Check runs only: the next expander motion pictured 100 ms in, with the window's size and place then (they must be as before).</summary>
    void CaptureExpander(string folder, string file, (WindowState, double, double, double, double) before) =>
        Theme.Motion.CaptureNext("expander", 100, (_, held) =>
        {
            Shot(Path.Combine(folder, file));
            var now = (WindowState, Left, Top, Width, Height);
            Log.Info($"Expander check: pictured 100 ms into the motion, {held} animations held ({Theme.Motion.LiveClockTimes()}); the window {now}, " +
                     $"as before: {now == before}; the header band {HeaderBand.Height:0.0} px high (its animated height), opacity {HeaderBand.Opacity:0.00}");
        });
}
