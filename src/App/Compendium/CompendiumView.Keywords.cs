using System.Windows;

namespace PoE2PriceTool.App.Compendium;

/// <summary>Two keyword cards side by side, one row of the Keywords list (as the Uniques' UniquePair).</summary>
public sealed record KeywordPair(KeywordRow Left, KeywordRow? Right);

/// <summary>
/// The Keywords sub-tab - Dillon 12-11 15:21 UTC: "like keywords with keyword definition, maybe we can make a keywords compendium tab as well". The
/// game's keyword pop-ups (keywords.json, from KeywordPopups) A to Z, each with its definition, how many modifiers name it and a few of their lines;
/// the search box finds a word in its name, its id or its definition.
/// CLAUDE-CHOICE(compendium-keywords-tab-place): the tab sits after Skills, before the two web pages (Skill tree, FilterBlade), one list across the pane
/// in two columns of cards, no detail panel | IMPLIES: everything a keyword has is on its card; the side windows of the Modifiers and Uniques tabs show
/// the keywords of the picked card.
/// </summary>
public partial class CompendiumView
{
    void FillKeywords() => ApplyKeywordFilter();

    void ApplyKeywordFilter()
    {
        if (_index is null) return;
        var words = SearchWords(Keywords);
        // "New in 1.0" ticked: only the keywords new in 1.0 (CompendiumBaseline.IsNewKeyword); "Changed in 1.0" does not apply here (no 0.5 list).
        var onlyNew = OnlyNew.IsChecked == true;
        var typed = _searches.GetValueOrDefault(Keywords, "").Trim();
        // A keyword gone to by its link (GoToKeyword) is searched by its name: the keyword of that exact name comes first, the rest A to Z after it.
        var shown = _index.Keywords.All.Where(k => (!onlyNew || k.IsNew) && CompendiumIndex.Matches(k.Search, words))
            .OrderBy(k => string.Equals(k.Term, typed, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
        var pairs = new List<KeywordPair>();
        for (var i = 0; i < shown.Count; i += 2) pairs.Add(new KeywordPair(shown[i], i + 1 < shown.Count ? shown[i + 1] : null));
        KeywordPairs.ItemsSource = pairs;
        Theme.Motion.RiseNew(KeywordPairs, "compendium KeywordPairs", p => p is KeywordPair x ? new object?[] { x.Left, x.Right } : p); // T166: compendium-lists-rise (CompendiumView.Uniques.cs)
        KeywordCount.Text = shown.Count == 1 ? "1 keyword" : $"{shown.Count:N0} keywords";
        KeywordEmpty.Text = _index.Keywords.All.Count == 0 ? "No keywords: keywords.json is not in data/game yet (it is built from the game's files)." : "No keyword matches.";
        KeywordEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FindChild<System.Windows.Controls.ScrollViewer>(KeywordPairs)?.ScrollToTop();
    }
}
