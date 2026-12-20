using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// "+" on a bracket: everything of the kind that is not in it, to click. Dillon 12-17 03:03 UTC: "I think adding things is really hard, honestly, as well. Like
/// having to type in a lot of these things. We should be able to like click them."; of the drawing at 03:42: "that screen looks fine."
/// </summary>
public partial class FilterView
{
    FilterShelf _pickFor;
    List<PickRow> _pickRows = [];

    void ShelfAdd_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShelfRow row) OpenPicker(row.Shelf);
    }

    void OpenPicker(FilterShelf shelf)
    {
        // Laid over the whole window, as Settings is: a pop-up that dims only its page would leave the tabs looking free to click.
        if (Window.GetWindow(this) is { Content: Grid root } && !ReferenceEquals(PickLayer.Parent, root))
        {
            ((Panel)PickLayer.Parent).Children.Remove(PickLayer);
            root.Children.Add(PickLayer);
            Grid.SetRowSpan(PickLayer, Math.Max(1, root.RowDefinitions.Count));
            Grid.SetColumnSpan(PickLayer, Math.Max(1, root.ColumnDefinitions.Count));
            Panel.SetZIndex(PickLayer, 50);
        }
        _pickFor = shelf;
        PickTitle.Text = shelf == FilterShelf.Hidden ? "Hide" : $"Add to {shelf}";
        _pickRows = Listed.Select(TileOf).Where(t => t.Moves(shelf).Any()).OrderByDescending(t => t.Ex).ThenBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new PickRow(t, (t.Price.Length > 0 ? _host!.Format(t.Ex) + ", " : "") + (t is BaseTile b && b.Item.Grants.Length > 0 ? b.Skill + ", " : "") + $"now in {t.Shelf}")).ToList();
        PickFind.Text = "";
        ShowPicks();
        PickLayer.Visibility = Visibility.Visible;
        Motion.PopIn(PickCardBox, PickLayer);
        PickFind.Focus();
    }

    void ShowPicks()
    {
        PickCards.ItemsSource = _pickRows.Where(r => r.Picked || Holds(PickFind.Text, r.Name, r.Item.Name, r.Item.Grants)).ToList();
        CountPicks();
    }

    void CountPicks()
    {
        var n = _pickRows.Count(r => r.Picked);
        PickDone.Content = _pickFor == FilterShelf.Hidden ? n == 0 ? "Hide" : $"Hide {n}" : n == 0 ? "Move here" : $"Move {n} here";
        PickDone.IsEnabled = n > 0;
        PickCount.Text = n == 0 ? "" : $"{n} picked";
    }

    void PickFind_Changed(object sender, TextChangedEventArgs e)
    {
        PickFindHint.Visibility = PickFind.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPicks();
    }

    void PickCard_Down(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PickRow r) return;
        r.Picked = !r.Picked;
        CountPicks();
        e.Handled = true;
    }

    async void PickDone_Click(object sender, RoutedEventArgs e)
    {
        var picked = _pickRows.Where(r => r.Picked).Select(r => r.Tile).ToList();
        ClosePicker();
        await PutAsync(picked, _pickFor);
    }

    void ClosePicker() => Motion.Hide(PickLayer);
    void PickCancel_Click(object sender, RoutedEventArgs e) => ClosePicker();
    void PickBack_Down(object sender, MouseButtonEventArgs e) => ClosePicker();
    void PickBox_Down(object sender, MouseButtonEventArgs e) => e.Handled = true;
    void Pick_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { ClosePicker(); e.Handled = true; } }
}
