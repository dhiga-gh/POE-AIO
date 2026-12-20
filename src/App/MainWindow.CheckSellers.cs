using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.Live;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The price check's sellers switch (round 54). Dillon 12-16 01:40 UTC: "I need a setting for price check that sets whether its instant buyout or in
/// person"; and after round 54 put it on the price check page as well: "The setting needs to be in the cog in the top right." A row of Settings' Price check
/// card (settings.json pricing.checkSellers), and nowhere else since round 55.
/// CLAUDE-CHOICE(check-sellers-both-kept): "Both" beside his two, the starting value, as every check asked before | IMPLIES: nothing changes until he picks.
/// It is the crafting bases' and their outcomes' too, since round 57 - Dillon 12-16 07:17 UTC: "it's showing in-person buyouts, but my settings say it
/// should just be showing instant buyouts." (It was the price check's alone before, CLAUDE-CHOICE(check-sellers-scope), retired.)
/// CLAUDE-CHOICE(belts-keep-both-sellers): the title bar's Headhunter and Mageblood prices still ask both kinds of seller (pricing.status), a price
/// monitor still asks "any" (T79) | IMPLIES: the belts' charts stay one series of one kind.
/// CLAUDE-CHOICE(check-sellers-in-person-league): "In person" is the site's "In Person (Online in League)", as the live search setup's In person is |
/// IMPLIES: a seller online in another league is not found.
/// CLAUDE-CHOICE(check-sellers-saves-at-once): a click saves it at once and sends no search; a price made with other sellers says so over its figure, and
/// "Search again" makes it with these, as after a tick.
/// </summary>
public partial class MainWindow
{
    static readonly (string Label, string Option, string Tip)[] CheckSellerChoices =
    [
        ("Both", "available", "Instant buyout and in person listings alike."),
        ("Instant buyout", "securable", "Only listings you can buy yourself: Travel to hideout, no whisper."),
        ("In person", "onlineleague", "Only listings whose seller trades with you (a whisper), the seller online in your league."),
    ];

    /// <summary>Drawn each time Settings comes into view (so a settings.json read again shows).</summary>
    void CheckSellersHost_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true) DrawCheckSellers();
    }

    /// <summary>The pill of three, the one in use white - the rarity switch's look (RaritySwitch).</summary>
    void DrawCheckSellers()
    {
        if (_e is null) return;
        var now = _e.Settings.Pricing.SellersForChecks;
        var parts = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, option, tip) in CheckSellerChoices)
        {
            var on = option == now;
            var button = new Button
            {
                Content = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Height = 24, MinHeight = 0, MinWidth = 0, Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0), ToolTip = tip + " Saved at once; the next price check, \"Search again\" and \"Refresh bases\" use it.",
                Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button)),
                Background = on ? CheckBrush("Primary") : Brushes.Transparent, BorderBrush = on ? CheckBrush("Primary") : Brushes.Transparent,
                Foreground = on ? CheckBrush("OnPrimary") : Muted(),
            };
            button.Click += (_, _) => SetCheckSellers(option);
            parts.Children.Add(button);
        }
        SettingsSellersSwitch.Child = parts;
    }

    /// <summary>His pick: in use and saved at once, the switch drawn again, and the shown check's price says when it was made with other sellers.</summary>
    void SetCheckSellers(string option)
    {
        if (_e.Settings.Pricing.SellersForChecks == option) return;
        _e.Settings.Pricing.CheckSellers = option;
        try
        {
            _e.SaveSettings();
            Log.Info($"Settings: price check sellers -> {LiveSearchService.SellersLabel(option)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings", $"settings.json could not be written, so the price check's sellers hold until the app closes: {ex.Message}", ex);
        }
        DrawCheckSellers();
        if (CheckList.SelectedItem is CheckEntry shown) ShowCheckPrice(shown);
        // The crafting bases' prices made with the other sellers are not these sellers' prices: those bases read "not priced" until refreshed.
        RedrawBaseRows();
        if (_craftingBuilt) ShowAttempt();
    }

    /// <summary>"instant buyout", "in person" or "both kinds of" when a price was made with other sellers than the switch says now; null when they agree or it
    /// made no trade search.</summary>
    string? OtherSellers(PriceResult price) =>
        price.Searches.Count > 0 && ItemPricer.SellersOf(price.Searches[^1].Query) is { } had && had != _e.Settings.Pricing.SellersForChecks
            ? had switch { "securable" => "instant buyout", "onlineleague" or "online" => "in person", _ => "both kinds of" } : null;

    /// <summary>Check runs only (TestMode): POE2PT_SELLERS_CLICK=&lt;label&gt; presses the switch once the window is up, and logs what it changed.</summary>
    async void CheckSellersCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_SELLERS_CLICK") is not { Length: > 0 } label) return;
        await Task.Delay(9000);
        var button = (SettingsSellersSwitch.Child as StackPanel)?.Children.OfType<Button>().FirstOrDefault(b => (string)b.Content == label);
        button?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Log.Info($"Check run: sellers \"{label}\" {(button is null ? "not found" : "pressed")}: in use {_e.Settings.Pricing.SellersForChecks}");
    }
}
