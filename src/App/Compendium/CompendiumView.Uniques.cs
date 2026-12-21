using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Uniques sub-tab (design 14c): the unique collection's categories on the left, the category's uniques as two-column cards in the middle (name in
/// the unique colour, its category, a "no longer drops" hint), the picked unique on the right - its flavour text and what the game files say of it. Its
/// base and lines are not in the game's files: the panel says so where the design shows them. The art in the cards' and the detail's frames: CompendiumView.Art.cs.
/// </summary>
public partial class CompendiumView
{
    UniqueRow? _pickedUnique;

    void FillUniques()
    {
        UniqueGroupList.ItemsSource = _index!.UniqueGroups;
        // compendium-new-group-default: "Every unique", with "New in 1.0" (T116) above it when there is one.
        UniqueGroupList.SelectedItem = _index.UniqueGroups.FirstOrDefault(g => !g.IsNew);
    }

    void UniqueGroupList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyUniqueFilter();

    void ApplyUniqueFilter()
    {
        if (_index is null || UniqueGroupList.SelectedItem is not UniqueGroup group) return;
        var words = SearchWords(Uniques);
        var shown = group.Items.Where(u => PassesMarks(u.IsNew, u.IsChanged) && CompendiumIndex.Matches(u.Search, words)).ToList();
        var pairs = new List<UniquePair>();
        for (var i = 0; i < shown.Count; i += 2) pairs.Add(new UniquePair(shown[i], i + 1 < shown.Count ? shown[i + 1] : null));
        UniquePairs.ItemsSource = pairs;
        // T166 (his pick A: "the lists that appear at once rise in like the others"): the pairs of cards rise as the Skills and Modifiers grids' rows do.
        // CLAUDE-CHOICE(compendium-lists-rise): the Compendium's other lists (these pairs, the keywords' and the regexes' pairs, the Campaign's zones, notes and
        // pictures, the Skills second menu, the Modifiers base strip, tag chips and section tabs) rise with Motion.RiseNew, a row new when one of its keys
        // was not in the list's last fill | IMPLIES: a category, act, class or kind picked brings its rows in rising 20 ms apart; a narrower search, a
        // redraw or a pick inside the list moves nothing; a wider search raises only what it adds.
        Theme.Motion.RiseNew(UniquePairs, "compendium UniquePairs", p => p is UniquePair x ? new object?[] { x.Left, x.Right } : p);
        UniqueTitle.Text = group.Name.ToUpperInvariant();
        UniqueCount.Text = shown.Count == 1 ? "1 unique" : $"{shown.Count} uniques";
        UniqueEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PickUnique(_pickedUnique is not null && shown.Contains(_pickedUnique) ? _pickedUnique : shown.FirstOrDefault());
    }

    /// <summary>
    /// A unique's link (D-88): opens his browser at the page - the app fetches nothing.
    /// CLAUDE-CHOICE(compendium-unique-link-opens-browser): the link opens his default browser (the shell), from the card or the detail; on the card the
    /// click opens the detail too; Claude's check runs (TestMode) only log it | IMPLIES: a check run never opens a page.
    /// </summary>
    void UniqueLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Documents.Hyperlink { DataContext: UniqueRow { Link: { } link } }) return;
        if (TestMode)
        {
            Log.Info($"Compendium check: the link \"{link.Text}\" would open {link.Url}");
            return;
        }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link.Url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Info($"Compendium: the link {link.Url} did not open ({ex.Message})"); }
    }

    void UniqueCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: UniqueRow row }) PickUnique(row);
    }

    void PickUnique(UniqueRow? row)
    {
        if (_pickedUnique is not null) _pickedUnique.IsPicked = false;
        _pickedUnique = row;
        if (row is not null) row.IsPicked = true;
        if (row is null)
        {
            // T166: the detail fades out showing the unique it had, then is hidden and emptied (ClosePane, compendium-pane-close-fade).
            ClosePane(UniqueDetail, "compendium unique detail", () =>
            {
                UniqueDetail.Visibility = Visibility.Hidden;
                UniqueDetail.DataContext = null;
            });
            return;
        }
        OpenPane(UniqueDetail);
        UniqueDetail.DataContext = row;
        Theme.Motion.Switched(UniqueDetail, "compendium unique detail", row.Name); // UAN12: another card's detail slides in (keyed by the unique's name, not its card object - F1)
    }
}
