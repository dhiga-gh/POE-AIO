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
        BorderLine.Visibility = _place == FilterPlace.Maps && IsGear ? Visibility.Visible : Visibility.Collapsed; // round 109: under both views of gear (GearLines)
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
        ShowLowerBases();
    }

    /// <summary>The lower bases line under the borders, in maps (FilterLowBases, his 12-22 words: "I don't want to see a required level 62 chess piece in tier 4").</summary>
    void ShowLowerBases()
    {
        var below = Editor.Borders.LowerBasesBelow;
        LowerBasesLine.Visibility = _place == FilterPlace.Maps && IsGear ? Visibility.Visible : Visibility.Collapsed;
        LowerBasesOn.IsChecked = below != null;
        LowerBasesLevel.Text = (below ?? FilterLowBases.Line).ToString();
        LowerBasesLevel.IsEnabled = below != null;
        ShowWeaponBases();
    }

    /// <summary>The weapon line, on the Weapons page in maps (FilterLowBases.WeaponLine, round 111, his 12-23 words: "I do not want to see them even if they are
    /// tier 4 or tier 5").</summary>
    void ShowWeaponBases()
    {
        var below = Editor.Borders.WeaponBasesBelow;
        WeaponBasesLine.Visibility = _place == FilterPlace.Maps && _kind == FilterKind.Weapons ? Visibility.Visible : Visibility.Collapsed;
        WeaponBasesOn.IsChecked = below != null;
        WeaponBasesLevel.Text = (below ?? FilterLowBases.WeaponLine).ToString();
        WeaponBasesLevel.IsEnabled = below != null;
    }

    (int? Below, FilterItems? Items, IReadOnlyDictionary<string, int>? Lines) _weaponLines;

    /// <summary>The weapon line's level for each class, in maps (round 111); null in the campaign or when the line is off.</summary>
    IReadOnlyDictionary<string, int>? WeaponLinesHere()
    {
        if (_place != FilterPlace.Maps || Editor.Borders.WeaponBasesBelow is not { } below || Editor.Items is not { } items) return null;
        if (_weaponLines.Below != below || !ReferenceEquals(_weaponLines.Items, items)) _weaponLines = (below, items, FilterLowBases.WeaponLines(items, below));
        return _weaponLines.Lines;
    }

    /// <summary>What a weapon base under the weapon line says on the page: why its magic and rare ones never show in maps, whatever is set (round 111).</summary>
    static string UnderWeaponLineWords(IReadOnlyDictionary<string, int>? lines, FilterItem item) =>
        FilterLowBases.UnderWeaponLine(lines, item) ? $"under your weapon line ({lines![item.Class]}): magic and rare hidden" : "";

    async void WeaponBasesOn_Click(object sender, RoutedEventArgs e) =>
        await SetBorders(WeaponBasesOn.IsChecked == true ? "weapon bases under the line hidden at every tier" : "weapon bases as the rest of the filter has them",
            Editor.Borders with { WeaponBasesBelow = WeaponBasesOn.IsChecked == true ? LevelOf(WeaponBasesLevel.Text) ?? FilterLowBases.WeaponLine : null });

    async void WeaponBases_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; ShowWeaponBases(); Keyboard.ClearFocus(); return; }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await WeaponBasesAsync();
    }

    async void WeaponBases_Lost(object sender, KeyboardFocusChangedEventArgs e) => await WeaponBasesAsync();

    /// <summary>The level typed, set; a word that is not a level from 2 to 99 is put back as it was.</summary>
    async Task WeaponBasesAsync()
    {
        var level = LevelOf(WeaponBasesLevel.Text);
        if (level == null || Editor.Borders.WeaponBasesBelow is not { } now) { ShowWeaponBases(); return; }
        if (level == now) return;
        await SetBorders($"weapon bases under level {level} hidden at every tier", Editor.Borders with { WeaponBasesBelow = level });
    }

    async void LowerBasesOn_Click(object sender, RoutedEventArgs e) =>
        await SetBorders(LowerBasesOn.IsChecked == true ? "lower bases hidden at tier 4 and 5" : "lower bases as the filter has them",
            Editor.Borders with { LowerBasesBelow = LowerBasesOn.IsChecked == true ? LevelOf(LowerBasesLevel.Text) ?? FilterLowBases.Line : null });

    async void LowerBases_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; ShowLowerBases(); Keyboard.ClearFocus(); return; }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await LowerBasesAsync();
    }

    async void LowerBases_Lost(object sender, KeyboardFocusChangedEventArgs e) => await LowerBasesAsync();

    /// <summary>The level typed, set; a word that is not a level from 2 to 99 is put back as it was.</summary>
    async Task LowerBasesAsync()
    {
        var level = LevelOf(LowerBasesLevel.Text);
        if (level == null || Editor.Borders.LowerBasesBelow is not { } now) { ShowLowerBases(); return; }
        if (level == now) return;
        await SetBorders($"lower bases under level {level} hidden at tier 4 and 5", Editor.Borders with { LowerBasesBelow = level });
    }

    static int? LevelOf(string text) => int.TryParse(text.Trim(), out var n) && n is >= 2 and <= 99 ? n : null;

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
