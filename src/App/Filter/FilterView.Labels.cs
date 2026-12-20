using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The label size and the smallest gold pile shown, on the left over the whole filter (round 71). Dillon 12-18 03:52 UTC: "We need to build something in to
/// scale the actual item box sizes, like globally. And then we need to build something in to scale the how small of a gold pile you're willing to see."
/// Both go into the file the game reads when it is saved (FilterLabels).
/// </summary>
public partial class FilterView
{
    bool _labelsFilling;

    void ShowLabels()
    {
        var labels = Editor.Labels;
        _labelsFilling = true;
        try
        {
            if (LabelSize.Items.Count == 0)
                foreach (var s in FilterLabels.Sizes) LabelSize.Items.Add(new ComboBoxItem { Content = s == 100 ? "100% (own)" : $"{s}%", Tag = s });
            LabelSize.SelectedItem = LabelSize.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == labels.Size);
            if (!GoldMaps.IsKeyboardFocused) GoldMaps.Text = labels.GoldMaps?.ToString() ?? "";
            if (!GoldCampaign.IsKeyboardFocused) GoldCampaign.Text = labels.GoldCampaign?.ToString() ?? "";
        }
        finally { _labelsFilling = false; }
        GoldOwn.Text = Editor.Made is { } made && Editor.Sim is { } sim
            ? $"Empty: as the filter has it - {FilterLabels.OwnWords(made, sim, FilterPlace.Maps)} in maps, {FilterLabels.OwnWords(made, sim, FilterPlace.Campaign)} in the campaign."
            : "Empty: as the filter has it.";
    }

    async void LabelSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_labelsFilling || LabelSize.SelectedItem is not ComboBoxItem { Tag: int size } || size == Editor.Labels.Size) return;
        await SetLabels(size == 100 ? "labels at the filter's own size" : $"labels at {size}% of the filter's own size", Editor.Labels with { Size = size });
    }

    void Gold_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = KeepGoldAsync((TextBox)sender);
    }

    void Gold_Left(object sender, KeyboardFocusChangedEventArgs e) => _ = KeepGoldAsync((TextBox)sender);

    async Task KeepGoldAsync(TextBox box)
    {
        if (_labelsFilling) return;
        var maps = box == GoldMaps;
        var text = box.Text.Replace(",", "").Trim();
        int? pile = text.Length == 0 ? null : int.TryParse(text, out var n) && n >= 1 ? n : -1;
        var labels = Editor.Labels;
        if (pile == -1)
        {
            Say("A gold pile is a whole number from 1, or empty for the filter's own.");
            box.Text = (maps ? labels.GoldMaps : labels.GoldCampaign)?.ToString() ?? "";
            return;
        }
        if (pile == (maps ? labels.GoldMaps : labels.GoldCampaign)) return;
        var where = maps ? "in maps" : "in the campaign";
        await SetLabels(pile is { } p ? $"gold piles from {p:N0} {where}" : $"the filter's own gold piles {where}", maps ? labels with { GoldMaps = pile } : labels with { GoldCampaign = pile });
    }

    async Task SetLabels(string words, FilterLabels to)
    {
        try { await Editor.SetLabelsAsync(words, to); }
        catch (FilterException ex) { Say(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Loot filter", "a change was not kept", ex);
            Say("The change was not kept: " + ex.Message);
        }
    }
}
