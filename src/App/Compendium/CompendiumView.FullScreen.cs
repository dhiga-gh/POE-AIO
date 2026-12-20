using System.Windows;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// T97, the expander. Dillon 12-10 04:3x: "Can we add a full screen button so it just takes over the full screen like an expand sort of thing?" /
/// "If you could add like a full screen button, kind of the same thing for all of these, like a little expander for anything in the compendium."
/// One button at the head row's right, on every sub-tab (Campaign, Modifiers, Uniques, Skills, Skill tree, FilterBlade); the window's side is
/// MainWindow.FullScreen.cs. Full screen, the head row keeps only this button: the title, the sub-tabs, the search box and the source line go.
/// </summary>
public partial class CompendiumView
{
    Visibility _searchAreaBefore;

    void ExpandButton_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow main) main.ToggleCompendiumFullScreen();
    }

    /// <summary>Called by the window as it goes full screen or back: the head row's parts and the card's margin.</summary>
    internal void SetFullScreenLook(bool on)
    {
        if (on) _searchAreaBefore = SearchArea.Visibility;
        _fullScreenLook = on;
        UpdateMarkBoxes();
        var rest = on ? Visibility.Collapsed : Visibility.Visible;
        HeadTitle.Visibility = rest;
        SubTabs.Visibility = rest;
        SourceText.Visibility = rest;
        SearchArea.Visibility = on ? Visibility.Collapsed : _searchAreaBefore;
        Card.Margin = on ? new Thickness(0) : new Thickness(0, 8, 0, 0);
        ExpandButton.Content = on ? "" : ""; // Back to window / Full screen
        ExpandButton.ToolTip = on ? "Show the window's header and pages again (Esc)" : "Expand: this fills the whole window (Esc or this button again to go back)";
    }

    /// <summary>Esc pressed in the tree's page (it has the keys while it has the focus): the window leaves full screen.</summary>
    void TreeEscape()
    {
        if (Window.GetWindow(this) is MainWindow main) main.ExitCompendiumFullScreen();
    }

    // ---- Claude's check runs only (MainWindow.RunExpanderCheckAsync) ----

    internal void PickSubForCheck(string sub)
    {
        var tab = sub switch { Campaign => TabCampaign, Uniques => TabUniques, Skills => TabSkills, Keywords => TabKeywords, Regexes => TabRegex, Tree => TabTree, FilterBlade => TabFilterBlade, _ => TabModifiers };
        tab.IsChecked = true;
    }

    internal void PressExpanderForCheck() => ExpandButton_Click(ExpandButton, new RoutedEventArgs());

    /// <summary>An Esc keydown inside the tree's page, as a press there would make it.</summary>
    internal async Task<string> EscapeInTreePageForCheck() =>
        _treeWeb?.CoreWebView2 is { } core
            ? await core.ExecuteScriptAsync("window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); 'sent'")
            : "no tree page";

    /// <summary>Whether FilterBlade's browser still answers (its page's state and address), and its size.</summary>
    internal async Task<string> FilterBladeProbeForCheck()
    {
        if (_filterBlade?.CoreWebView2 is not { } core) return "no FilterBlade browser";
        var answer = await core.ExecuteScriptAsync("document.readyState + ' ' + location.href");
        return $"answers {answer}, {_filterBlade.ActualWidth:0}x{_filterBlade.ActualHeight:0}, {_filterBlade.Visibility}";
    }
}
