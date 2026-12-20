using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 56, the price check's "Exact" button and the totals' slider. Dillon 12-16 05:41 UTC, with a unique's price check (its lines asked at "17.1+%",
/// "175.5+", "82.8+%" of 19, 195 and 92): "We need a function for exact or higher on this. There's specific mods that the exact number that I put in there
/// is where all the value is. So if you're doing a range, it's going to be wrong. So maybe on the right, we can put like a little exact button by the
/// pencil. And then also I'd love for pseudo mods to also get the slider like we give in other things."
/// What the search does with them: PriceOptions.Exact and PriceOptions.TotalValues (ItemPricer.cs).
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// The "Exact" button of one line or total, beside its pencil: on, the search asks its whole number or higher, else 90% of it as before.
    /// CLAUDE-CHOICE(exact-waits-for-search): a press marks the item changed and searches nothing by itself, as a number changed with the pencil does |
    /// IMPLIES: he can press several and send one search with "Search again".
    /// CLAUDE-CHOICE(exact-ticks-line): pressing it on a line that is not ticked ticks the line too (a resistance line then searched on its own, beside its
    /// total) | IMPLIES: an unticked line's button never shows on, as nothing of it is searched; ticked back, it is exact again if it was.
    /// CLAUDE-CHOICE(exact-per-check): kept with this check while the app runs; a fresh copy starts with none (but a total's, kept with the total's own
    /// tick, hand-total-kept-by-item) | IMPLIES: copying another item never starts with an exact line.
    /// `changed`: what the page does after the press (true: the press ticked the line).
    /// </summary>
    Button ExactButton(CheckEntry entry, string key, double value, CheckBox box, Action<bool> changed)
    {
        var button = new Button
        {
            Content = "Exact", FontSize = 11, Height = 22, MinHeight = 0, MinWidth = 0, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(4, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = !entry.Busy && box.IsEnabled, Tag = "exact",
        };
        var number = value.ToString("0.##", CultureInfo.InvariantCulture);
        void Draw()
        {
            var on = box.IsChecked == true && entry.Exact.Contains(key);
            // The rarity switch's two looks: the one in use white, the other quiet with a thin rim.
            button.Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button));
            button.Background = on ? CheckBrush("Primary") : Brushes.Transparent;
            button.BorderBrush = on ? CheckBrush("Primary") : CheckBrush("Outline");
            button.Foreground = on ? CheckBrush("OnPrimary") : Muted();
            button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            button.ToolTip = on
                ? $"On: the search asks for {number} or {(value < 0 ? "further below" : "higher")}. Press to go back to about {_e.Settings.Pricing.SimilarPercent}% of it."
                : $"Ask for {number} or {(value < 0 ? "further below" : "higher")}, in place of about {_e.Settings.Pricing.SimilarPercent}% of it. \"Search again\" then uses it.";
        }
        Draw();
        box.Checked += (_, _) => Draw();
        box.Unchecked += (_, _) => Draw();
        button.Click += (_, _) =>
        {
            if (entry.Busy || !box.IsEnabled) return;
            var ticked = box.IsChecked == true;
            if (ticked && entry.Exact.Contains(key)) entry.Exact.Remove(key);
            else entry.Exact.Add(key);
            if (!ticked) box.IsChecked = true;
            Draw();
            Log.Info($"Price check, exact {(entry.Exact.Contains(key) ? "on" : "off")}: {entry.Title}: {key} at {number}");
            changed(!ticked);
        };
        return button;
    }

    /// <summary>The number "Exact" asks for a line: every line of the item with its tick key added up, as the search adds them.</summary>
    static double ExactNumber(TradeItem item, ItemMod mod)
    {
        var key = NotableMatcher.TickKey(mod);
        var same = item.Mods.Where(m => m.StatId != null && m.Value is not null && m.Kind is "explicit" or "fractured" or "desecrated" or "crafted" && NotableMatcher.TickKey(m) == key).ToList();
        return same.Contains(mod) ? same.Sum(m => m.Value!.Value) : mod.Value ?? 0;
    }

    /// <summary>A total of the page as a pseudo line of its number, for its slider (LineLadders' pseudo-slider-range) and its click.</summary>
    static ItemMod TotalLine(ItemPricer.TotalOffer offer) => new()
    {
        Kind = "pseudo", StatId = offer.Id, Text = offer.Text.Replace("#", offer.Value.ToString("0.##", CultureInfo.InvariantCulture)),
    };

    /// <summary>The value editor under a total's row: the same box and slider, Set and Cancel a line gets.</summary>
    void OpenTotalEditor(CheckEntry entry, ItemPricer.TotalOffer offer, FrameworkElement row)
    {
        var line = TotalLine(offer);
        OpenValueEditor(row, width => NumberEditor(line.Text, LineLadders(line, [entry.Item.BaseType], null), width), text =>
        {
            if (NumberOf(text) is not { } value || value <= 0) return "The number must be above 0.";
            SetTotalValue(entry, offer, value);
            return null;
        });
    }

    /// <summary>
    /// His own number for a total, kept with its tick.
    /// CLAUDE-CHOICE(total-set-ticks): setting it ticks the total, so "Search again" asks it in place of its lines; set back to his lines' own sum, it is the
    /// item's own total again | IMPLIES: he never has to tick it as well; the item's lines keep their numbers.
    /// </summary>
    void SetTotalValue(CheckEntry entry, ItemPricer.TotalOffer offer, double value)
    {
        if (entry.Busy) return;
        if (_shownTicks is { } shown && shown.Entry == entry) shown.Commit(); // the ticks as they stand, as "Search again" takes them
        if (Math.Abs(value - offer.Sum) < 0.05) entry.TotalValues.Remove(offer.Id);
        else entry.TotalValues[offer.Id] = value;
        entry.Totals.Add(offer.Id);
        entry.TotalsOff.Remove(offer.Id);
        RememberTotals(entry);
        Log.Info($"Price check, pseudo total set: {entry.Title}: {offer.Text.Replace("#", value.ToString("0.##", CultureInfo.InvariantCulture))} (its lines add up to {offer.Sum.ToString("0.##", CultureInfo.InvariantCulture)})");
        MarkChanged(entry);
    }

    /// <summary>Check runs only (TestMode): POE2PT_EXACT_CLICK=&lt;n&gt;[,&lt;m&gt;...] presses the n-th Exact button on the selected check's page, then each
    /// further one (the page is drawn again after each), and logs what the next search will ask.</summary>
    async void ExactLinesCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_EXACT_CLICK") is not { Length: > 0 } asked) return;
        for (var waited = 0; waited < 60 && _checks.Count == 0; waited++) await Task.Delay(1000);
        await Task.Delay(2500);
        List<Button> Buttons()
        {
            var found = new List<Button>();
            void Under(DependencyObject at)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                    if (VisualTreeHelper.GetChild(at, i) is Button { Tag: "exact" } hit) found.Add(hit);
                    else Under(VisualTreeHelper.GetChild(at, i));
            }
            Under(CheckDetail);
            return found;
        }
        foreach (var part in asked.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var buttons = Buttons();
            var n = int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? k : 0;
            if (n < 1 || n > buttons.Count) { Log.Info($"Check run: no Exact button {part} (the page has {buttons.Count})"); continue; }
            buttons[n - 1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(800);
            if (CheckList.SelectedItem is CheckEntry entry)
                Log.Info($"Check run: Exact button {n} of {buttons.Count} pressed; the next search asks: {_e.Pricer.PlannedQuery(entry.Item, OptionsOf(entry) with { Normalized = true }).What}");
        }
    }
}
