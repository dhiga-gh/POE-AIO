using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// His stars on the modifiers (config/stars.json, Config.Stars): a star button before each modifier line on the price check page and on each modifier row of
/// the affix picker, "Accurate search" beside "Search again", and the Settings page's "Price check default" row. Dillon 12-06 10:00: "I wonder if we could do
/// like a star system next to the modifiers. So like I gave you all the stars, like essentially earlier, or some of them. There's probably more to do, but that
/// writes like to the JSON and then just like adds like a new tag, which is like auto search this modifier sort of thing on price checks. I'd want 2 levels of
/// this. So one, maybe like a gold star is like always include this one by default, and then a silver star, which is like, I'll call it like accurate search.
/// I would also love to have like in the price check right now, we just have like a search again with this tick, with the tick lines, like have a little
/// button that's like accurate search, and then put in the settings a like always use accurate search, always use favorite search, whatever you want to call
/// it, for like to the gold star search. And then that way, like as we're sort of like going through prefixes and suffixes while playing the game, you can go
/// ahead and star them as you want to."
/// </summary>
public partial class MainWindow
{
    /// <summary>The star colours (the lead's brief): gold #E7C55B, silver #C0C4CF; no star is an outline in the theme's Muted.</summary>
    static readonly SolidColorBrush StarGold = FrozenBrush(0xE7, 0xC5, 0x5B);
    static readonly SolidColorBrush StarSilver = FrozenBrush(0xC0, 0xC4, 0xCF);

    /// <summary>The room a star takes before a line's box (a line with no star keeps it, so the boxes stay in a column).</summary>
    const double StarWidth = 24;

    /// <summary>The Settings row is being filled from settings.json: its buttons' Checked is not a choice of his.</summary>
    bool _fillingCheckDefault;

    // ---- One star button (the page and the picker alike) ----

    /// <summary>A star button showing `star` for a line of `itemClass`; a click calls `click`.</summary>
    Button StarButton(string star, string itemClass, string lineText, Action<Button> click)
    {
        var button = new Button
        {
            Width = StarWidth, Height = StarWidth, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0, 0, 2, 0),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
        };
        StyleStar(button, star, itemClass, lineText);
        button.Click += (_, _) => click(button);
        return button;
    }

    /// <summary>The button as its star: an outline star for none, a gold or a silver star; its tooltip, and its name for UI Automation ("Star gold: ...").</summary>
    void StyleStar(Button button, string star, string itemClass, string lineText)
    {
        button.Tag = star;
        button.Content = new TextBlock
        {
            Text = star == Stars.None ? "☆" : "★", FontSize = 15, Margin = new Thickness(0, -2, 0, 0),
            Foreground = star switch { Stars.Gold => StarGold, Stars.Silver => StarSilver, _ => Muted() },
        };
        button.ToolTip = $"Gold: always ticked on a price check. Silver: added by Accurate search. Saved for every {itemClass}.\n"
                         + $"This line: {(star == Stars.None ? "no star" : star + " star")} - a click makes it {(Stars.Next(star) == Stars.None ? "no star" : Stars.Next(star))}.";
        AutomationProperties.SetName(button, $"Star {star}: {lineText}");
        // S4: while stars.json does not read, a click changes nothing - the button says why.
        if (Stars.ReadError is { } readError) ShowStarError(button, $"stars.json did not read ({readError}): a click changes nothing until the file is corrected.");
    }

    /// <summary>A star button showing why its click did not change the star: its tooltip (first) and its UI Automation help text.</summary>
    static void ShowStarError(Button button, string error)
    {
        button.ToolTip = "NOT SAVED: " + error + (button.ToolTip is string before ? "\n" + before : "");
        AutomationProperties.SetHelpText(button, "NOT SAVED: " + error);
    }

    /// <summary>Sets a star in stars.json; plain, the line's star with no entry - a star equal to it takes the line's entry out unless he had that entry
    /// before (S2, N3: Stars.Set). The reason, logged, when the file could not be written or its last read failed (S4), else null.</summary>
    static string? SaveStar(string itemClass, string lineText, string star, string plain)
    {
        try
        {
            Stars.Set(itemClass, lineText, star, plain);
            Log.Info($"Star: {itemClass}, \"{lineText}\" -> {star}{(star == plain ? " (the line's star with no entry)" : "")} (stars.json)");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("star", $"stars.json was not written, so the star of \"{lineText}\" ({itemClass}) did not change: {ex.Message}", ex);
            return ex.Message;
        }
    }

    // ---- The price check page ----

    /// <summary>
    /// A modifier line's star on the price check page, or null for a line that cannot have one: not one of the item's own affixes (an implicit, rune,
    /// enchant or pseudo line - nothing the catalogue can tick), no trade stat, or an item whose class is not known.
    /// </summary>
    Button? LineStar(CheckEntry entry, string? itemClass, IReadOnlyDictionary<string, string> stars, ItemMod mod, List<(string Key, Button Button)> all)
    {
        if (itemClass is null || mod.StatId is null || !IsAffixLine(mod) || NotableMatcher.IsHandAdded(mod)) return null;
        if (!stars.TryGetValue(mod.StatKey, out var star) || _e.Stats.TextForKey(mod.StatKey) is not { } lineText) return null;
        var key = mod.StatKey;
        var button = StarButton(star, itemClass, lineText, b => CycleLineStar(entry, itemClass, key, lineText, b, all));
        button.IsEnabled = !entry.Busy;
        all.Add((key, button));
        return button;
    }

    /// <summary>
    /// A click on a line's star: the next star (none, gold, silver), saved at once for every item of the class. No search starts.
    /// CLAUDE-CHOICE(star-marks-changed): a star that changes what this item's next search ticks redraws the page as a change to the item (its ticks then
    /// show what "Search again" will search, and the item says "changed: search again"); a star that changes nothing on this item only redraws the star |
    /// IMPLIES: the boxes he moved are kept through it (CommitTicks first), and the prices shown stay those of the last search.
    /// </summary>
    void CycleLineStar(CheckEntry entry, string itemClass, string key, string lineText, Button button, List<(string Key, Button Button)> all)
    {
        if (entry.Busy) return;
        var next = Stars.Next(button.Tag as string ?? Stars.None);
        CommitTicks(entry);
        var options = OptionsOf(entry) with { Add = null, Remove = null };
        var before = _e.Pricer.Planned(entry.Item, options).Keys.ToHashSet();
        // S2: the star the line shows with no entry of its own is written as no entry, so a full cycle is back to the catalogue's own state.
        var plain = _e.Pricer.StarWithoutEntry(entry.Item, OptionsOf(entry), key);
        if (SaveStar(itemClass, lineText, next, plain) is { } error)
        {
            ShowStarError(button, error);
            return;
        }
        var after = _e.Pricer.Planned(entry.Item, options).Keys.ToHashSet();
        if (!before.SetEquals(after))
        {
            MarkChanged(entry);
            return;
        }
        // Every star on the page as it now is (two lines of one stat, a hybrid's lines).
        var (_, now) = _e.Pricer.StarsOn(entry.Item, OptionsOf(entry));
        foreach (var (k, b) in all)
            if (now.TryGetValue(k, out var s) && _e.Stats.TextForKey(k) is { } t) StyleStar(b, s, itemClass, t);
    }

    /// <summary>
    /// "Accurate search", beside "Search again" (Dillon 12-06 10:00: "have a little button that's like accurate search"): ticks every gold and silver line of
    /// the item and searches.
    /// CLAUDE-CHOICE(accurate-adds-to-ticks): the lines he ticked by hand stay ticked, and a gold or silver line he unticked is ticked again | IMPLIES: a
    /// line with no star that he ticked is still searched; to leave a starred line out he unticks it after.
    /// CLAUDE-CHOICE(accurate-sticks-to-item): the item keeps accurate after it - its next "Search again" still ticks its silver lines (shown ticked, so
    /// "Search again" searches what is ticked) | IMPLIES: only a new check goes back to Settings' default.
    /// A starred line the settings' tier limit keeps out (CLAUDE-CHOICE(star-global-limit)) is not ticked by it.
    /// </summary>
    Button AccurateSearchButton(CheckEntry entry, IReadOnlyDictionary<string, string> stars, Action commit)
    {
        var button = new Button
        {
            Content = "Accurate search", IsEnabled = !entry.Busy, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Ticks every line of this item with a gold or a silver star (a line you ticked yourself stays ticked) and searches. "
                      + "Its next \"Search again\" keeps the silver lines.",
        };
        button.Click += async (_, _) =>
        {
            if (entry.Busy) return;
            commit();
            entry.Accurate = true;
            entry.SearchPressed = true;
            foreach (var (key, star) in stars)
                if (star is Stars.Gold or Stars.Silver) entry.Removed.Remove(key);
            Log.Info($"Price check, accurate search: {entry.Title}");
            await PriceEntryAsync(entry);
        };
        return button;
    }

    // ---- The affix picker ----

    /// <summary>
    /// The class whose stars the picker's rows show and set: the class being edited ("any Spear": Spear), else the one class all its bases are of; null
    /// (no stars) when there is none, or for an augment's, a corruption's or a pseudo modifier's picker.
    /// CLAUDE-CHOICE(picker-stars-prefix-suffix): stars only on prefixes and suffixes - an augment's or a corruption's line is never one of the item's own
    /// affixes, which are all a star can tick | IMPLIES: the augment, corruption and pseudo pickers show no stars.
    /// </summary>
    string? PickerStarClass(IReadOnlyList<string> bases, string? itemClass, string generation)
    {
        if (generation is not ("prefix" or "suffix")) return null;
        if (!string.IsNullOrWhiteSpace(itemClass)) return itemClass;
        var classes = bases.Select(b => _e.Names?.ItemClass(b)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return classes.Count == 1 ? classes[0] : null;
    }

    /// <summary>
    /// A modifier row's star in the picker: its stars.json entry for the class (a hybrid's by its whole text, as the picker shows it), else gold when the
    /// catalogue names the line for the class, else none.
    /// CLAUDE-CHOICE(picker-catalogue-gold): with no item to judge, a line notable-affixes.json names for the class shows gold whatever its tier limit, base
    /// or required lines | IMPLIES: the picker can show gold on a line the page leaves unticked on an item whose tier is below the catalogue's limit.
    /// </summary>
    Button? PickerStar(string itemClass, ModFamily family)
    {
        var text = family.TradeText;
        if (text.Length == 0 || family.Lines.Any(l => !l.Searchable)) return null;
        var plain = !family.IsHybrid && Stars.CatalogueNames(_e.Notable, itemClass, text) ? Stars.Gold : Stars.None;
        var star = Stars.Current().Of(itemClass, text) ?? plain;
        return StarButton(star, itemClass, family.Shown, b =>
        {
            var next = Stars.Next(b.Tag as string ?? Stars.None);
            // S2: the picker's own star with no entry (picker-catalogue-gold) is written as no entry.
            if (SaveStar(itemClass, text, next, plain) is { } error) ShowStarError(b, error);
            else StyleStar(b, next, itemClass, family.Shown);
        });
    }

    // ---- Settings: "Price check default" ----

    /// <summary>The row shows settings.json's choice whenever the Settings page is shown (MainWindow.xaml.cs's FillSettings is another team's file tonight).</summary>
    void CheckDefaultRow_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is not true) return;
        _fillingCheckDefault = true;
        try
        {
            var accurate = _e.Settings.Pricing.AccurateByDefault;
            CheckDefaultAccurate.IsChecked = accurate;
            CheckDefaultFavourite.IsChecked = !accurate;
        }
        finally { _fillingCheckDefault = false; }
    }

    /// <summary>
    /// His choice, saved in settings.json at once (pricing.checkDefault).
    /// CLAUDE-CHOICE(check-default-saves-at-once): the row saves when clicked rather than with the page's "Save" - its code cannot join SaveSettings_Click
    /// in MainWindow.xaml.cs tonight | IMPLIES: the other boxes he has typed in but not saved are not saved by it (settings.json gets the values saved
    /// before, with this one changed).
    /// </summary>
    void CheckDefault_Checked(object sender, RoutedEventArgs args)
    {
        if (_fillingCheckDefault) return;
        var choice = CheckDefaultAccurate.IsChecked == true ? PricingSettings.Accurate : PricingSettings.Favourite;
        if (string.Equals(_e.Settings.Pricing.CheckDefault, choice, StringComparison.OrdinalIgnoreCase)) return;
        _e.Settings.Pricing.CheckDefault = choice;
        try
        {
            _e.SaveSettings();
            Log.Info($"Settings: price check default -> {choice} search");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings", $"settings.json could not be written: {ex.Message}", ex);
        }
    }
}
