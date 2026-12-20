using System.Windows;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The head row's two tick boxes - Dillon 12-11 16:01 UTC: "And then I'd love like a new in 1.0 and like checkbox sort of thing, and then same thing
/// with like the changes." Ticked, the sub-tab shows only what is new in 1.0 (the kept 0.5 data does not have it) and / or what changed since 0.5
/// (CompendiumBaseline); both ticked shows either. Each sub-tab keeps its own ticks (compendium-new-changed-boxes-place, CompendiumView.xaml).
/// Also the keyword links' end (KeywordText.cs): GoToKeyword opens the keyword clicked on the Keywords sub-tab.
/// </summary>
public partial class CompendiumView
{
    readonly Dictionary<string, (bool New, bool Changed)> _marks = new(StringComparer.Ordinal);
    bool _settingMarks, _fullScreenLook;

    bool MarkFilterOn => OnlyNew.IsChecked == true || OnlyChanged.IsChecked == true;

    /// <summary>A row passes the ticked boxes: none ticked, or it is what a ticked box asks for.</summary>
    bool PassesMarks(bool isNew, bool isChanged) =>
        !MarkFilterOn || (OnlyNew.IsChecked == true && isNew) || (OnlyChanged.IsChecked == true && isChanged);

    /// <summary>The boxes for the sub-tab shown: its own ticks, hidden where they mean nothing (no 0.5 copy kept, Campaign, Regex - his own list, the web
    /// pages, full screen).</summary>
    void UpdateMarkBoxes()
    {
        var shown = _index?.Baseline is not null && !WebSub && _sub != Campaign && _sub != Regexes && !_fullScreenLook;
        MarkBoxes.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        var ticks = _marks.GetValueOrDefault(_sub);
        var keywords = _sub == Keywords;
        _settingMarks = true;
        OnlyNew.IsChecked = ticks.New;
        OnlyChanged.IsChecked = !keywords && ticks.Changed;
        _settingMarks = false;
        OnlyChanged.IsEnabled = !keywords;
        const string pob = " A unique's lines come from Path of Building 2's list, which may still be 0.5's, so few uniques show as changed.";
        OnlyNew.ToolTip = (keywords
            ? "Show only the keywords new in 1.0: 1.0's modifiers or gems name them, and nothing in the kept 0.5 data names them or uses their words."
            : "Show only what is new in 1.0: what the kept 0.5 data does not have.") + (_sub == Uniques ? pob : "");
        OnlyChanged.ToolTip = keywords
            ? "Not for keywords: the kept 0.5 data has no keyword list, so a definition cannot be compared."
            : "Show only what changed since 0.5: 0.5 had it, and its lines, numbers, levels or tags differ now." + (_sub == Uniques ? pob : "");
    }

    void MarkBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_settingMarks) return;
        _marks[_sub] = (OnlyNew.IsChecked == true, OnlyChanged.IsChecked == true);
        ApplySearch();
    }

    /// <summary>
    /// A keyword's link clicked (Dillon 12-11 16:01 UTC: "if you click them, it takes you to the other keyword"): the Keywords sub-tab, searched by the
    /// keyword's name, its card first. CLAUDE-CHOICE(compendium-keyword-link-goes): the link fills the Keywords search box with the keyword's name and
    /// clears that tab's "New in 1.0" tick | IMPLIES: the search box shows where he is; clearing the box shows every keyword again.
    /// </summary>
    internal void GoToKeyword(KeywordRow row)
    {
        if (_index is null) return;
        _searches[Keywords] = row.Term;
        _marks.Remove(Keywords);
        if (_sub != Keywords) TabKeywords.IsChecked = true; // SubTab_Checked puts the name in the box and shows the tab
        else
        {
            _settingSearch = true;
            SearchBox.Text = row.Term;
            _settingSearch = false;
            UpdateMarkBoxes();
        }
        ApplyKeywordFilter();
    }
}
