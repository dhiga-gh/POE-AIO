using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The borders by item level, under the gear list: what each colour says, and the way to change one. Dillon 12-17 04:55 UTC: "can we give item level 82, 81, and
/// 79 their own like border color, and then everything below that has the same border color? This is for the in maps."
/// </summary>
public partial class FilterView
{
    void ShowBorders()
    {
        var borders = Editor.Borders;
        BorderLine.Visibility = _place == FilterPlace.Maps ? Visibility.Visible : Visibility.Collapsed;
        BordersOn.IsChecked = borders.On;
        BorderChips.Children.Clear();
        BorderChips.Opacity = borders.On ? 1 : 0.35;
        BorderChips.IsHitTestVisible = borders.On;
        foreach (var (from, to, colour) in borders.Steps)
        {
            var words = LevelWords(from, to);
            var label = new Border
            {
                BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(DropLabel.ColourOf(colour) ?? Colors.Gray), Background = new SolidColorBrush(Color.FromRgb(20, 20, 0)),
                MinWidth = 46, Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = $"The border of item level {words}. Click to change its colour.",
                Child = new TextBlock { Text = words, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 200)), HorizontalAlignment = HorizontalAlignment.Center },
            };
            label.MouseLeftButtonUp += (_, _) => PickBorder(label, from, words, colour);
            BorderChips.Children.Add(label);
        }
    }

    static string LevelWords(int? from, int? to) => from == null ? "lower" : to == null ? $"{from} and up" : from == to ? $"{from}" : $"{from}, {to}";

    void PickBorder(Border label, int? from, string words, string colour)
    {
        var now = DropLabel.ColourOf(colour) ?? Colors.Gray;
        var picked = now;
        var pick = new ColourPick(now, Editor.Borders.Steps.Select(s => DropLabel.ColourOf(s.Colour)).OfType<Color>().Distinct().ToList());
        pick.Trying += c => { picked = c; label.BorderBrush = new SolidColorBrush(c); };
        var popup = new Popup { PlacementTarget = label, Placement = PlacementMode.Top, VerticalOffset = -6, StaysOpen = false, AllowsTransparency = true, Child = pick };
        // T166 (his pick A: "the small pop-ups and the overlays fade in and out"): on the shared timings; ColourPick has its own opaque Surface fill.
        Theme.Motion.SetPopupFade(popup, true);
        popup.Closed += async (_, _) => { if (picked != now) await SetBorders($"the border of item level {words}", Editor.Borders.With(from, FilterStyles.Colour(picked.R, picked.G, picked.B, picked.A))); };
        popup.IsOpen = true;
    }

    async void BordersOn_Click(object sender, RoutedEventArgs e) =>
        await SetBorders(BordersOn.IsChecked == true ? "borders by item level" : "the filter's own borders", Editor.Borders with { On = BordersOn.IsChecked == true });

    Task SetBorders(string words, LevelBorders to) => Apply(words, [], null, to);

    /// <summary>A bracket's label as it falls where the page looks: on gear in maps with the border of item level 82, one of the four.</summary>
    FilterLook AsItFalls(FilterLook look, string? rarity) => BorderByLevel(rarity) && look.Shown ? look.WithBorder(Editor.Borders.At82) : look;

    /// <summary>Only gear has a rarity on the page; uniques keep their own border.</summary>
    bool BorderByLevel(string? rarity) => Editor.Borders.On && _place == FilterPlace.Maps && rarity is "Normal" or "Magic" or "Rare";
}
