using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 109: the Item search page's two folding bars - the Search history at the top and the Item searches list at the bottom. Dillon 12-23 05:47 UTC:
/// "This item search is a bit of a mess. It needs to be cleaned up. There's too much scrolling involved with it. Like, I think we just need collapsible
/// sections. Like, you're not always going to interact with the search history. Like, make it a single bar at the top. And then this item searches here
/// at the bottom needs to be a bar too, because it's just too hard to move through what is set up here."
/// A click on a bar opens or folds what is under it, with the fold animation (Theme.Motion.Fold; at once in Performance mode), and is saved in
/// settings.json (ItemSearchHistoryOpen, ItemSearchesOpen) so the page opens as he left it. A folded list leaves its room to the setup above it
/// (LivePanePanel gives the list part only what it needs).
/// CLAUDE-CHOICE(item-search-folds-full-page): the full-page view (the expand button) shows both open whatever the bars say, their chevrons hidden and
/// their clicks doing nothing, since that view is the history and the list | IMPLIES: going back to the page brings back the folds as he left them.
/// </summary>
public partial class MainWindow
{
    const string FoldedChevron = "\uE76C", OpenChevron = "\uE70D";
    bool _liveFoldsShown;

    bool LiveHistoryOpen => _liveExpanded || _e.Settings.ItemSearchHistoryOpen;
    bool LiveListOpen => _liveExpanded || _e.Settings.ItemSearchesOpen;

    void LiveHistoryBar_Click(object sender, MouseButtonEventArgs e)
    {
        if (_liveExpanded || Within(e.OriginalSource as DependencyObject, LiveHistoryExpandAll)) return;
        e.Handled = true;
        _e.Settings.ItemSearchHistoryOpen = !_e.Settings.ItemSearchHistoryOpen;
        SaveLiveFolds("Search history", _e.Settings.ItemSearchHistoryOpen);
        FoldTo(LiveHistoryBody, _e.Settings.ItemSearchHistoryOpen);
        ShowLiveFoldHeads();
    }

    void LiveListBar_Click(object sender, MouseButtonEventArgs e)
    {
        if (_liveExpanded) return;
        e.Handled = true;
        _e.Settings.ItemSearchesOpen = !_e.Settings.ItemSearchesOpen;
        SaveLiveFolds("Item searches", _e.Settings.ItemSearchesOpen);
        FoldTo(LiveList, _e.Settings.ItemSearchesOpen);
        ShowLiveFoldHeads();
    }

    void SaveLiveFolds(string what, bool open)
    {
        try { _e.SaveSettings(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Item search: settings.json was not saved, the {what} fold holds until the app closes: " + ex.Message);
        }
        Log.Info($"Item search: {what} {(open ? "opened" : "folded")}.");
    }

    /// <summary>Both parts as the settings (or the full-page view) say, at once: at the page's first fill and when the full-page view comes or goes.</summary>
    void ShowLiveFolds()
    {
        _liveFoldsShown = true;
        FoldTo(LiveHistoryBody, LiveHistoryOpen);
        FoldTo(LiveList, LiveListOpen);
        ShowLiveFoldHeads();
    }

    /// <summary>The bars' chevrons, Expand all (only while the history is open) and the list's caption (only while it is open).</summary>
    void ShowLiveFoldHeads()
    {
        bool historyOpen = LiveHistoryOpen, listOpen = LiveListOpen;
        LiveHistoryChevron.Text = historyOpen ? OpenChevron : FoldedChevron;
        LiveListChevron.Text = listOpen ? OpenChevron : FoldedChevron;
        LiveHistoryChevron.Visibility = LiveListChevron.Visibility = _liveExpanded ? Visibility.Collapsed : Visibility.Visible;
        LiveHistoryBar.Cursor = LiveListBar.Cursor = _liveExpanded ? Cursors.Arrow : Cursors.Hand;
        LiveHistoryExpandAll.Visibility = historyOpen ? Visibility.Visible : Visibility.Collapsed;
        LiveListHint.Visibility = listOpen ? Visibility.Visible : Visibility.Collapsed;
        LiveHistoryBar.ToolTip = _liveExpanded ? null : historyOpen ? "A click folds the Search history into this bar" : "A click opens the Search history: the searches you made, by the day and the hour";
        if (TestMode) Log.Info($"Check run: Item search folds - Search history {(historyOpen ? "open" : "folded")}, Item searches {(listOpen ? "open" : "folded")}{(_liveExpanded ? " (the full-page view)" : "")}");
    }

    /// <summary>Opens or folds a part with the fold animation (at once before the page is loaded and in Performance mode) - only when it is not
    /// already so, since Theme.Motion.Fold opens an open part again from nothing.</summary>
    static void FoldTo(FrameworkElement el, bool show)
    {
        if (!el.HasAnimatedProperties && (el.Visibility == Visibility.Visible) == show) return;
        Theme.Motion.Fold(el, show);
    }

    /// <summary>
    /// CLAUDE-CHOICE(item-folds-check-hook): Claude's check runs only - POE2PT_ITEM_FOLDS_CLICK=history,list (either or both, in that order) presses
    /// those bars 8 s after the page fills, through the bars' own MouseLeftButtonDown, so a check covers the click, the save and the fold | IMPLIES: none
    /// in his app (TestMode only); a check's settings copy keeps the folds the presses leave.
    /// </summary>
    async void ClickFoldsForCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_ITEM_FOLDS_CLICK") is not { Length: > 0 } which) return;
        await System.Threading.Tasks.Task.Delay(8000);
        foreach (var part in which.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            UIElement? bar = part switch { "history" => LiveHistoryBar, "list" => LiveListBar, _ => null };
            if (bar is null) { Log.Warn("Check run: POE2PT_ITEM_FOLDS_CLICK has no bar " + part); continue; }
            bar.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent, Source = bar });
            Log.Info($"Check run: the {part} bar pressed (POE2PT_ITEM_FOLDS_CLICK)");
        }
    }

    static bool Within(DependencyObject? d, DependencyObject ancestor)
    {
        for (; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, ancestor)) return true;
        return false;
    }
}
