using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.App.Campaign;
using PoE2PriceTool.Config;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The header's own controls beyond the tiles: "Prices in" (the one currency every price in the tool shows in), the sets of top prices with their
/// arrows, and the "Edit prices" window that chooses them. Dillon 12-06 07:19: "I'd love to like make this top bar configurable for the different
/// currencies, and you can select them from a list."; 07:21: "It'd be great if there was like buttons maybe in the top left here, like where the little
/// cube is, to cycle between like the divine prices, the chaos prices, and the exalted prices. If you want to like click those to sort of shuffle, it
/// would shuffle it for like the whole tool, not just for like the top bar, but that would be the idea."; 07:41: "It would be great if there was like
/// across the top there, if we added a little section around just cycling between like different sets of the top currency. So like little arrows beside
/// hidden rights, like a left and a right one, then it would just shuffle to the next set. So if you want more than the displayed 8, you could have more."
/// Built plain in the app's current look; the UI lead restyles them (design/mockups/01e_*, 01f_*).
/// </summary>
public partial class MainWindow
{
    // ---------- Prices in ----------

    /// <summary>A "Prices in" button: every price in the tool in that currency (Engine.Format), saved in settings.json, everything on screen drawn again.</summary>
    void PricesIn_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string currency }) return;
        if (currency != _e.PricesIn)
        {
            _e.Settings.PricesIn = currency;
            _e.SaveSettings();
        }
        RedrawPrices();
        StatusText.Text = _e.ExPer(currency) is null
            ? $"Prices in {CurrencyRates.PayingName(currency)}: the exchange has no {currency} price yet, so prices show in exalts until it has."
            : $"Prices in {CurrencyRates.PayingName(currency)}, across the whole tool.";
    }

    /// <summary>
    /// The chosen "Prices in" orb button lit white, the others glass at 70% (01b's "PRICES IN" column: bg-primary for the chosen one, bg-surface-glass
    /// opacity-70 for the rest); the orbs' pictures are asked for here (LoadPricesInArtAsync) until all three have come.
    /// </summary>
    void ShowPricesIn()
    {
        var chosen = _e.PricesIn;
        foreach (var button in new[] { PricesInExaltedButton, PricesInDivineButton, PricesInChaosButton })
        {
            var on = button.Tag as string == chosen;
            button.Background = (Brush)FindResource(on ? "Primary" : "Glass");
            button.BorderBrush = (Brush)FindResource(on ? "Primary" : "Outline");
            button.Foreground = (Brush)FindResource(on ? "OnPrimary" : "Muted");
            button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            button.Opacity = on ? 1 : 0.7;
        }
        if (!_pricesInArtDone && !_pricesInArtAsking) _ = LoadPricesInArtAsync();
        ShowHeaderView(); // the switch above it says "Per" the chosen currency
    }

    bool _pricesInArtDone, _pricesInArtAsking;

    /// <summary>
    /// The three "Prices in" orbs from the game's own art (GameArtImages.ForNameAsync - nothing fetched); each button shows its short name ("Ex", "Div",
    /// "C") until its picture comes. A picture the game data cannot give yet is asked for again at the next ShowPricesIn (every redraw of the prices).
    /// </summary>
    async Task LoadPricesInArtAsync()
    {
        _pricesInArtAsking = true;
        var found = 0;
        foreach (var (name, art, letter) in new[]
                 {
                     ("Exalted Orb", PricesInExaltedArt, PricesInExaltedLetter), ("Divine Orb", PricesInDivineArt, PricesInDivineLetter),
                     ("Chaos Orb", PricesInChaosArt, PricesInChaosLetter),
                 })
        {
            if (art.Source != null)
            {
                found++;
                continue;
            }
            try
            {
                if (await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(name) is not { } picture) continue;
                art.Source = picture;
                letter.Visibility = Visibility.Collapsed;
                found++;
            }
            catch (Exception ex)
            {
                Log.Warn($"Header: the {name} picture was not read from the game's art: {ex.Message}");
            }
        }
        _pricesInArtDone = found == 3;
        _pricesInArtAsking = false;
    }

    /// <summary>
    /// A header tile's currency picture (the tile template's Image, on Loaded): the game's own art for the tile's name (GameArtImages.ForNameAsync -
    /// nothing fetched; a picture already read comes at once). The tile shows a faint empty frame until it comes, and keeps it when the game has none.
    /// </summary>
    async void HeaderTileArt_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Image { DataContext: HeaderTile tile } image || image.Source != null) return;
        try
        {
            if (await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(tile.Name) is not { } picture) return;
            if (!ReferenceEquals(image.DataContext, tile)) return; // the tile was drawn again for another item meanwhile
            image.Source = picture;
            if (image.Parent is Panel frame && frame.Children.Count > 0 && frame.Children[0] is Border standIn) standIn.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log.Warn($"Header: the {tile.Name} picture was not read from the game's art: {ex.Message}");
        }
    }

    /// <summary>
    /// Every price on screen drawn again in the chosen currency: the header, the notable threshold, the stash tabs (totals, notable list, the grid's
    /// labels), the price check list and the item shown, the crafting bases (list, attempt, outcomes, the attempt's search), the monitor shown and the
    /// live search pings. Nothing is searched again. Called by a "Prices in" click, by each refresh of the exchange's rates and by Settings' Reload.
    /// What he may be editing is never drawn again: on the Price check page only the price figures and the listings column are rewritten
    /// (RedrawCheckFigures) - his ticks, an open ✎ and its numbers stay; the crafting builder and the attempt's search box are not touched, the attempt
    /// search's chosen line is kept; the monitor's interval box waits until its dropdown closes (RedrawMonitorDetail).
    /// CLAUDE-CHOICE(details-as-priced): a price's "how it was priced" note (PriceResult.Detail, written by the pricer when it priced - "Currency
    /// Exchange: 12 ex each, last 6 h") keeps the currency it was written in until the item is priced again; the figures themselves follow at once.
    /// </summary>
    void RedrawPrices()
    {
        ShowPricesIn();
        ShowHeader();
        ShowThreshold();
        if (!Editing(NotableGrid)) RedrawStash();
        foreach (var entry in _checks) entry.Show(_e.Format);
        RedrawCheckFigures();
        if (!Editing(BasesGrid)) RedrawBaseRows();
        RefillAttemptSearch();
        RedrawMonitorDetail();
        RedrawLivePings();
    }

    /// <summary>
    /// The Price check page in the new currency: its listings column and its price foot drawn again (ShowCheckListings draws the foot too, since the
    /// 01l page - the old price cards and their tagged figures are gone); the rest of the page, his ticks and an open line editor, stays as it is.
    /// </summary>
    void RedrawCheckFigures()
    {
        if (CheckList.SelectedItem is not CheckEntry shown) return;
        ShowCheckListings(shown);
    }

    /// <summary>A grid with a cell open for typing is not redrawn under him (its rows would be replaced mid-edit); the next redraw catches it up.</summary>
    static bool Editing(DataGrid grid) => grid.Items is System.ComponentModel.IEditableCollectionView v && (v.IsEditingItem || v.IsAddingNew);

    /// <summary>The attempt's search list filled again (its prices), the line he had chosen in it still chosen and in view.</summary>
    void RefillAttemptSearch()
    {
        var chosen = (_attemptFound.SelectedItem as ListBoxItem)?.Tag as string;
        FillAttemptSearch();
        if (chosen is null) return;
        var again = _attemptFound.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag as string == chosen);
        if (again is null) return;
        _attemptFound.SelectedItem = again;
        _attemptFound.ScrollIntoView(again);
    }

    /// <summary>Each live search's pings made again (MakeLiveCard), in the same slots, so their worth line follows "Prices in".</summary>
    void RedrawLivePings()
    {
        foreach (var t in _liveTabs.Values)
            for (var i = 0; i < t.Hits.Length; i++)
            {
                if (t.Hits[i] is not { } hit) continue;
                var (content, travel, button) = MakeLiveCard(hit);
                t.Slots[i].Child = content;
                t.Shown[hit] = (travel, button);
            }
        foreach (var t in _liveTabs.Values) RedrawOlderFinds(t); // T41 (N4): the drawn older finds too
    }

    /// <summary>"exalted", "chaos" or "divine" when the rate is one of those three currencies itself, else "".</summary>
    static string OwnCurrency(Rate r) => r.Id switch
    {
        CurrencyRates.ExaltedId => "exalted",
        CurrencyRates.ChaosId => "chaos",
        CurrencyRates.DivineId => "divine",
        _ => "",
    };

    /// <summary>
    /// An amount on a header tile of rate r: its big price, its market rows, its note and its tooltip.
    /// CLAUDE-CHOICE(own-currency-tile): on the tile of a currency that the amount would be written in (the Divine Orb's tile in Divine, or in Exalted
    /// at a divine and up; a Chaos Orb tile in Chaos), the amount shows in exalts - "1 div" or "0.98 div" for a divine says nothing; the Divine Orb's tile
    /// was always "exalted orbs per divine".
    /// </summary>
    string PriceOf(Rate r, double ex) =>
        OwnCurrency(r) is { Length: > 0 } own && own != "exalted" && _e.FormatUnit(ex) == own ? _e.FormatIn(ex, "exalted") ?? _e.Format(ex) : _e.Format(ex);

    /// <summary>A tile's big price (PriceOf).</summary>
    string TilePrice(Rate r) => PriceOf(r, r.Ex);

    /// <summary>The Divine Orb's tile: what one divine costs, for reading the rest (PriceOf: in exalts where "div" would say nothing).</summary>
    HeaderTile DivineTile(Rate div, string name) =>
        new(name, TilePrice(div), "", "What one divine costs, for reading the rest.\n" + RateTip(div), CheapestLine(div), MarketRows(div));

    /// <summary>
    /// An amount of exalts in the two currencies its big figure (Engine.Format) is not written in, "  ·  " between them ("3,400 chaos   ·   45,000
    /// ex"), each "chaos: no price" while the exchange has none; signed adds "+" or "-". For the cost of an attempt and an outcome's difference - his
    /// 12-06 03:26 "you can figure out what the total price is in exalts, chaos, or divines" keeps all three there, each once (the big figure's
    /// currency is FormatUnit's: exalts while the chosen one has no rate).
    /// </summary>
    string OtherCurrencies(double ex, bool signed = false) =>
        string.Join("   ·   ", Engine.PriceCurrencies.Where(c => c != _e.FormatUnit(ex)).Select(c =>
            _e.FormatIn(Math.Abs(ex), c) is { } s ? (signed ? (ex < 0 ? "-" : "+") : ex < 0 ? "-" : "") + s : $"{CurrencyRates.PayingName(c)}: no price"));

    // ---------- the switch above "Prices in": Price, Per, Ratio ----------
    // Dillon 12-06: "above these little like prices icons to have like a switch which changes it from being like div to collarbone to being like how many
    // collarbones for a div sort of thing, or what the market ratio is ... what the clean trading ratio is. So if it's like 5 div to 60 collarbones sort of
    // thing, like just have you cycle between that". Then: "I don't love any of the like price per div ratio. I just don't think it looks very good with
    // like it written out like that. Also, this chaos as well needs to be displayed." - so nothing is written out: a price is its number and the
    // currency's picture, a trade is "[currency] 1 = 11.6 [item]"; all three "Prices in" currencies stay.

    enum HeaderView { Price, Per, Ratio }

    HeaderView _headerView = LoadHeaderView();

    /// <summary>
    /// CLAUDE-CHOICE(header-view-saved): the way is kept in data/header-view.txt ("price", "per" or "ratio"), as the stash zoom is, not in settings.json
    /// (Settings is the T session's Core file) | IMPLIES: it is the same after a restart; Settings' Reload does not touch it.
    /// </summary>
    static string HeaderViewFile => Paths.Data("header-view.txt");

    static HeaderView LoadHeaderView()
    {
        try
        {
            // Only "price", "per" or "ratio" (the check's F5: Enum.TryParse also takes "7" and "price,per", which light no way).
            if (File.Exists(HeaderViewFile) && File.ReadAllText(HeaderViewFile).Trim() is var text && !text.Contains(',')
                && Enum.TryParse<HeaderView>(text, ignoreCase: true, out var saved) && Enum.IsDefined(saved) && !char.IsDigit(text.FirstOrDefault())) return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The header's way of showing prices was not read ({ex.Message}); it starts at Price.");
        }
        return HeaderView.Price;
    }

    void HeaderView_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<HeaderView>(tag, ignoreCase: true, out var view) || !Enum.IsDefined(view)) return;
        if (view != _headerView)
        {
            _headerView = view;
            try { File.WriteAllText(Paths.EnsureParent(HeaderViewFile), view.ToString().ToLowerInvariant()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"The header's way of showing prices was not saved ({ex.Message}); it stays while the app runs.");
            }
        }
        ShowHeaderView();
        ShowHeader();
    }

    /// <summary>The chosen way lit in the indigo glass (WayButton lights a SemiBold button).
    /// CLAUDE-CHOICE(header-view-check): Claude's check runs only (TestMode) - POE2PT_PRICE_WAY=price|per|ratio starts in that way, nothing saved |
    /// IMPLIES: the player's app never has TestMode; a check run leaves the saved way (header-view.txt) as it was.</summary>
    void ShowHeaderView()
    {
        if (TestMode && !_headerViewChecked)
        {
            _headerViewChecked = true;
            if (Enum.TryParse<HeaderView>(Environment.GetEnvironmentVariable("POE2PT_PRICE_WAY"), ignoreCase: true, out var check) && Enum.IsDefined(check)) _headerView = check;
        }
        foreach (var (button, view) in new[] { (HeaderViewPriceButton, HeaderView.Price), (HeaderViewPerButton, HeaderView.Per), (HeaderViewRatioButton, HeaderView.Ratio) })
            button.FontWeight = view == _headerView ? FontWeights.SemiBold : FontWeights.Normal;
    }

    bool _headerViewChecked;

    static string CurrencyArt(string currency) => currency switch
    {
        "exalted" => "Exalted Orb",
        "divine" => "Divine Orb",
        "chaos" => "Chaos Orb",
        _ => "",
    };

    /// <summary>A number written as the tool writes every price (Engine's own figures: three digits, K and M), without the currency's word.</summary>
    string Figure(double v)
    {
        var text = _e.FormatIn(v, "exalted") ?? v.ToString("0.##", CultureInfo.InvariantCulture);
        var word = " " + Engine.PriceWord("exalted");
        return text.EndsWith(word, StringComparison.Ordinal) ? text[..^word.Length] : text;
    }

    /// <summary>
    /// A tile in the way the switch picked. Price: today's number, its currency's picture in place of its word (the currency PriceOf writes it in).
    /// Per: "[currency] 1 = 11.6 [item]", how many one of the chosen currency buys. Ratio: "[currency] 2 = 23 [item]", the clean trade (CleanTrade).
    /// The tile's name, gold line, three markets and tooltip are kept as they are (his "making them look better here, we're just getting rid of
    /// information, which is also not what I want").
    /// CLAUDE-CHOICE(view-own-currency): a tile of the chosen currency itself (the Divine Orb in Divine) trades against exalts, as its price is in
    /// exalts today (PriceOf) | IMPLIES: no "1 = 1" tile.
    /// </summary>
    HeaderTile InView(HeaderTile tile)
    {
        if (_e.Rates.ByName(tile.Name) is not { Ex: > 0 } r || !double.IsFinite(r.Ex)) return tile;
        var chosen = _e.ExPer(_e.PricesIn) is null ? "exalted" : _e.PricesIn;
        if (_headerView == HeaderView.Price)
            return TileUnit(r) is { } unit ? WithTrend(tile with { Figure = Figure(r.Ex / unit.Ex), TrailArt = CurrencyArt(unit.Currency) }, r, unit.Currency) : tile;
        var currency = OwnCurrency(r) == chosen ? (chosen == "exalted" ? "divine" : "exalted") : chosen;
        return WithTrend(InTrade(tile, r, currency), r, currency);
    }

    /// <summary>
    /// The change in a tile's price since the last pull (Dillon 12-14, of the header's tiles: "Can we update the app so that you can see the trend in pricing?
    /// At the top here, so like how much it's gone up percentage-wise since like the last pull."): one of it in the currency its figure is in, now against
    /// the pull an hour before (Engine.PreviousRates); null when either pull has no price for it or for that currency.
    /// CLAUDE-CHOICE(trend-in-shown-currency): the change is the figure's own currency's (a Divine Orb shown in chaos moves with the chaos too), so the
    /// percentage matches the number on the tile | IMPLIES: the same item shows a different change in exalts, chaos or divines when those moved.
    /// </summary>
    (double Was, double Now, DateTime WasAsOf)? TrendOf(Rate r, string currency)
    {
        if (_e.PreviousRates.ById(r.Id) is not { Ex: > 0 } was || !double.IsFinite(was.Ex)) return null;
        if (_e.ExPer(currency) is not { } nowPer || Engine.ExPer(_e.PreviousRates, currency) is not { } wasPer) return null;
        return (was.Ex / wasPer, r.Ex / nowPer, _e.PreviousRates.AsOfUtc);
    }

    /// <summary>
    /// A tile with its change since the last pull on the name line's right, and a first tooltip line saying it in words.
    /// CLAUDE-CHOICE(trend-look): "▲ 2.8%" in the green of a better verdict when its price went up, "▼ 1.1%" in the red when it went down, "0%" muted
    /// under 0.05%, one decimal under 10%, none from 10% - the way price sites show a change | IMPLIES: green means dearer, which for a buyer is the
    /// worse way.
    /// CLAUDE-CHOICE(trend-on-name-line): on the right of the line under the figure, where the item's name is; the name trims to the room left (its
    /// tooltip has it whole), so no tile is wider or taller | IMPLIES: a long name ("Perfect Orb of Augmentation") shows a few letters fewer.
    /// </summary>
    HeaderTile WithTrend(HeaderTile tile, Rate r, string currency)
    {
        tile = tile with { Currency = currency };
        if (TrendOf(r, currency) is not { } t || t.Was <= 0) return tile;
        var change = t.Now / t.Was - 1;
        var size = Math.Abs(change) * 100;
        var digits = size >= 10 ? "0" : "0.0";
        var flat = size < 0.05;
        var text = flat ? "0%" : (change > 0 ? "▲ " : "▼ ") + size.ToString(digits, CultureInfo.InvariantCulture) + "%";
        var word = CurrencyRates.Word(currency);
        var said = flat ? "No change" : (change > 0 ? "Up " : "Down ") + size.ToString(digits, CultureInfo.InvariantCulture) + "%";
        var line = $"{said} since the last pull (the hour to {t.WasAsOf.ToLocalTime():HH:mm}): {Figure(t.Was)} {word} each then, {Figure(t.Now)} {word} now.";
        return tile with
        {
            Change = text, Tip = line + "\n" + tile.Tip,
            ChangeColour = (Brush)FindResource(flat ? "OnSurfaceMuted" : change > 0 ? "VerdictBetter" : "VerdictWorse"),
        };
    }

    /// <summary>The Per orb and Ratio ways of a tile (InView): a trade in the given currency.</summary>
    HeaderTile InTrade(HeaderTile tile, Rate r, string currency)
    {
        if (_e.ExPer(currency) is not { } per) return tile;
        var price = r.Ex / per; // how many of the currency one costs
        // CLAUDE-CHOICE(per-orb-dear): an item dearer than one orb of the currency reads the other way round, "[currency] 49.8 = 1 [item]" (what one
        // costs, as a trade), not "1 = 0.0201" | IMPLIES: Per orb never shows a fraction of an item; on a dear item it reads as Price does, drawn as a trade.
        if (_headerView == HeaderView.Per)
            return tile with
            {
                Figure = price < 1 ? $"1 = {Figure(1 / price)}" : $"{Figure(price)} = 1", LeadArt = CurrencyArt(currency), TrailArt = tile.Name,
                Tip = (price < 1 ? $"One {CurrencyRates.Word(currency)} buys {Figure(1 / price)} of it.\n"
                    : $"One of it costs {Figure(price)} {CurrencyRates.Word(currency)}.\n") + tile.Tip,
            };
        var (pay, get, off) = CleanTrade(price);
        // The tooltip says what the rule did (the check's F4): the market's own rate, the same way round as the trade (a dear item: its price for 1; a
        // cheap one: how many one of the currency buys), and how far the trade is from it when nothing from 1 to 10 came within 1%.
        var word = CurrencyRates.Word(currency);
        var market = price < 1 ? $"the market's is 1 {word} for {Figure(1 / price)}" : $"the market's is {Figure(price)} {word} for 1";
        var near = off <= 0.01 ? "within 1% of it" : $"{off * 100:0.#}% from it - nothing from 1 to 10 {(price < 1 ? word : "of it")} comes within 1%";
        return tile with
        {
            // the tool's own figures ("13.5K", not "13,534"), so a long trade keeps the tile as wide as the others
            Figure = $"{Figure(pay)} = {Figure(get)}", LeadArt = CurrencyArt(currency), TrailArt = tile.Name,
            Tip = $"The clean trade: {pay:#,0} {word} for {get:#,0} of it; {market}, this {near}.\n" + tile.Tip,
        };
    }

    /// <summary>
    /// The clean trading ratio of an item that costs <paramref name="price"/> of a currency: the fewest of the currency, 1 to 10, whose number of items
    /// (rounded) is within 1% of the market's; 10 when none is. CLAUDE-CHOICE(clean-trade-dear): an item dearer than one of the currency is turned round
    /// - the fewest items, 1 to 10, whose price (rounded) is within 1% ("393 = 1" for a divine in exalts) | IMPLIES: never "1 = 0".
    /// Off is how far the trade is from the market (0.0098 = 0.98%); over 0.01 only when nothing from 1 to 10 came within 1% (the 10 fallback).
    /// </summary>
    static (double Pay, double Get, double Off) CleanTrade(double price)
    {
        static double Away(double a, double b) => Math.Abs(a - b) / b;
        if (price < 1)
        {
            var each = 1 / price;
            for (var pay = 1; pay <= 10; pay++)
                if (Math.Round(pay * each) is var get && get >= 1 && Away(get / pay, each) <= 0.01) return (pay, get, Away(get / pay, each));
            var most = Math.Max(1, Math.Round(10 * each));
            return (10, most, Away(most / 10, each));
        }
        for (var get = 1; get <= 10; get++)
            if (Math.Round(get * price) is var pay && pay >= 1 && Away(pay / get, price) <= 0.01) return (pay, get, Away(pay / get, price));
        var cost = Math.Max(1, Math.Round(10 * price));
        return (cost, 10, Away(cost / 10, price));
    }

    /// <summary>
    /// The currency a tile's price is written in today (PriceOf: the chosen one, divines for a big exalted price, exalts on a tile of the chosen
    /// currency itself) and one of it in exalts; null when the exchange has no rate for it.
    /// CLAUDE-CHOICE(rows-in-figure-unit): the three market rows' bare prices are in this same currency, the one whose picture follows the big figure |
    /// IMPLIES: a tile's four prices always compare side by side (today a row could be in exalts beside a big figure in divines, each with its word).
    /// </summary>
    (string Currency, double Ex)? TileUnit(Rate r)
    {
        var unit = OwnCurrency(r) is { Length: > 0 } own && own != "exalted" && _e.FormatUnit(r.Ex) == own ? "exalted" : _e.FormatUnit(r.Ex);
        return _e.ExPer(unit) is { } ex ? (unit, ex) : null;
    }

    // ---------- the quick rates in the title bar (round 48) ----------

    /// <summary>
    /// The other two of the three "Prices in" currencies, small, in the title bar's empty middle beside the sets' pill (Dillon 12-15 15:57 UTC: "So like
    /// if I have chaos selected, it should show me exalt, divine. If I have divine selected, to show me chaos, exalt. That's like little small things,
    /// just so it's not like taking up more vertical space ... And then it should be controlled by these settings we're setting here on the left.").
    /// Each is drawn as its tile would be in the way the switch picked (InView): Price "[Divine] 26.1 [Chaos]", Per orb "[Chaos] 26.1 = 1 [Divine]",
    /// Ratio "[Chaos] 26 = 1 [Divine]"; the tile's tooltip is on it. Drawn again with the header (ShowHeader: a "Prices in" click, the switch, a refresh).
    /// CLAUDE-CHOICE(quick-rates-price-lead): in Price the figure has the currency's own picture before it, where a tile has its name under it |
    /// IMPLIES: "[Divine] 26.1 [Chaos]" reads one divine costs 26.1 chaos.
    /// CLAUDE-CHOICE(quick-rates-order): exalted, divine, chaos (Engine.PriceCurrencies), the chosen one left out; while the chosen one has no exchange
    /// rate yet every price is in exalts, so the two shown are divine and chaos | IMPLIES: never the chosen currency against itself.
    /// CLAUDE-CHOICE(quick-rates-no-trend): no ▲ / ▼ beside them (his "little small things"); the change since the last pull is the tooltip's first
    /// line, as on a tile | IMPLIES: the tiles below still show their change.
    /// </summary>
    void ShowQuickRates()
    {
        QuickRates.Children.Clear();
        var chosen = _e.ExPer(_e.PricesIn) is null ? "exalted" : _e.PricesIn;
        var said = new List<string>();
        foreach (var currency in Engine.PriceCurrencies.Where(c => c != chosen))
        {
            var id = currency switch { "divine" => CurrencyRates.DivineId, "chaos" => CurrencyRates.ChaosId, _ => CurrencyRates.ExaltedId };
            if (_e.Rates.ById(id) is not { Ex: > 0 } r || !double.IsFinite(r.Ex)) continue;
            var name = CurrencyArt(currency);
            // the exalted orb is the exchange's own measure (one exalt each, no markets of its own): its tooltip says what its figure is instead
            var tip = currency == "exalted"
                ? $"What one exalted orb is worth in {CurrencyRates.PayingName(chosen)}: the {CurrencyArt(chosen)}'s own exchange price, turned round."
                : RateTip(r);
            var tile = InView(new HeaderTile(name, TilePrice(r), "", tip, "", []));
            var lead = tile.LeadArt.Length > 0 ? tile.LeadArt : name;
            var trail = tile.TrailArt;
            if (QuickRates.Children.Count > 0)
                QuickRates.Children.Add(new Border { Width = 1, Height = 16, Margin = new Thickness(10, 0, 10, 0), Background = (Brush)FindResource("Outline") });
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, ToolTip = tile.Tip, VerticalAlignment = VerticalAlignment.Center };
            chip.Children.Add(QuickRateArt(lead, new Thickness(0, 0, 5, 0)));
            chip.Children.Add(new TextBlock
            {
                Text = tile.Shown, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("OnSurface"), VerticalAlignment = VerticalAlignment.Center,
            });
            chip.Children.Add(QuickRateArt(trail, new Thickness(5, 0, 0, 0)));
            QuickRates.Children.Add(chip);
            said.Add($"[{lead}] {tile.Shown} [{trail}]");
        }
        QuickRatesPill.Visibility = QuickRates.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (TestMode && string.Join(" | ", said) is var line && line != _quickRatesLogged)
        {
            _quickRatesLogged = line;
            Log.Info($"QUICK RATES ({_headerView}, prices in {chosen}): {(line.Length > 0 ? line : "none - no rates yet")}");
        }
    }

    string _quickRatesLogged = "";

    // ---------- Headhunter and Mageblood (round 52) ----------

    /// <summary>
    /// The title bar's second pill: Headhunter's and Mageblood's price, not corrupted. Dillon 12-15 22:45 UTC: "keeping track of Headhunter and Mageblood
    /// uncorrupted prices? You would put them just beside the div and chaos pricing that you put at the top there. Refresh hourly along with the prices of
    /// the currencies. And then we want to track it over time too, see if it's going up, how fast it's going up." The figure is the newest saved hour's
    /// (TrackedUniques), in the "Prices in" currency, with its change; its tooltip says how fast it moves, and a click opens its price history.
    /// CLAUDE-CHOICE(uniques-change-day): the ▲ / ▼ is over 24 hours (until a day is saved: since the first price saved), not since the last pull as a
    /// tile's is | IMPLIES: five or so listings an hour jump about; a day says whether it is going up. The last hour's change is in the tooltip.
    /// CLAUDE-CHOICE(uniques-always-price): the Per orb and Ratio views leave it as a price.
    /// CLAUDE-CHOICE(uniques-stale): a price over 2 hours old (the app was closed, the searches fail) is drawn fainter, with its time in the tooltip.
    /// CLAUDE-CHOICE(uniques-no-room): where the title bar has no room for it all, the belts are drawn smaller, then their changes go, then the pill
    /// (HeaderSplitRow) | IMPLIES: it never adds a line, as the currencies' pill.
    /// </summary>
    void ShowTrackedUniques()
    {
        // Three ways, the widest that fits shows: the belts drawn 28 px wide (a belt's picture is twice as wide as high) with their changes; 18 px wide;
        // then without the changes.
        var ways = new[] { (Row: UniquesRow, Art: 28.0, Change: true), (Row: UniquesRowNarrow, Art: 18.0, Change: true), (Row: UniquesRowSmall, Art: 18.0, Change: false) };
        foreach (var way in ways) way.Row.Children.Clear();
        var said = new List<string>();
        foreach (var name in _e.TrackedUniques.On) // round 130: the ones switched on in Settings (Headhunter, Mageblood, Temporalis)
        {
            var id = TrackedUniques.IdOf(name);
            var saved = _e.TrackedUniques.History.Hourly(id);
            var look = _e.TrackedUniques.LastLook(name);
            string figure, unit = "", tip;
            var change = "";
            Brush? changeColour = null;
            var stale = false;
            if (saved.Count > 0)
            {
                var last = saved[^1];
                unit = _e.FormatUnit(last.Ex);
                var word = Engine.PriceWord(unit);
                var points = HistoryDots(_e.TrackedUniques.History, id, unit, HistoryScale.Hour).Select(d => (d.Local, d.Value)).ToList();
                if (points.Count == 0 || points[^1].Local != last.Local) points = [(last.Local, last.Ex / (_e.ExPer(unit) ?? 1))]; // over two days old
                var now = points[^1].Value;
                figure = Figure(now);
                stale = DateTime.Now - last.Local > TimeSpan.FromHours(2);
                var lines = new List<string>
                {
                    $"{name}, not corrupted: {figure} {word}" + string.Concat(Engine.PriceCurrencies.Where(c => c != unit)
                        .Select(c => c switch { "divine" => last.Ex / last.DivineEx, "chaos" => last.Ex / last.ChaosEx, _ => last.Ex } is var v && double.IsFinite(v)
                            ? $"  ·  {Figure(v)} {Engine.PriceWord(c)}" : "")),
                    look is { Ex: not null } l && l.AtUtc.ToLocalTime() is var at && at - last.Local < TimeSpan.FromHours(1)
                        ? $"The median of {l.Used} of the cheapest of {l.Listed:#,0} listed, searched {at:HH:mm}."
                        : $"The search of {last.Local.ToString(last.Local.Date == DateTime.Today ? "HH:mm" : "MMM d HH:mm", CultureInfo.InvariantCulture)}.",
                };
                if (look is { Error.Length: > 0 }) lines.Add($"The last search did not go through: {look.Error}");
                else if (look is { Ex: null } none && none.AtUtc.ToLocalTime() > last.Local.AddHours(1)) lines.Add(none.Listed == 0 ? "None is listed now." : "None listed now has a price in a known currency.");
                static string Long(TimeSpan over) => Math.Max(1, (int)Math.Round(over.TotalHours)) is var h && h == 1 ? "hour" : $"{h} hours";
                if (TrackedUniques.StepOver(points, TimeSpan.FromHours(1)) is { } hour)
                    lines.Add($"{ChangeText(hour.Was, hour.Now).Text} in the last hour");
                if (TrackedUniques.StepOver(points, TimeSpan.FromHours(24), orOldest: true) is { } day)
                {
                    (change, changeColour) = ChangeText(day.Was, day.Now);
                    lines.Add($"{change} in the last {Long(day.Over)}" + (day.Over < TimeSpan.FromHours(12) ? ", since the first price saved" : ""));
                }
                var lately = points.Where(p => last.Local - p.Local <= TimeSpan.FromHours(24.5)).ToList();
                lines.Add(PaceText(lately, word, share: true).Text is var pace ? char.ToUpperInvariant(pace[0]) + pace[1..] + "." : "");
                lines.Add("Click for its price history.");
                tip = string.Join("\n", lines);
            }
            else if (look is not null)
            {
                figure = look.Error.Length > 0 ? "-" : "none";
                tip = look.Error.Length > 0 ? $"{name}'s price is not in yet: {look.Error}\nIt is tried again within 10 minutes, or with Refresh."
                    : look.Listed == 0 ? $"No {name} that is not corrupted is listed now. It is looked for again every hour."
                    : $"{look.Listed:#,0} {name} listed, none priced in a currency the exchange has a rate for.";
            }
            else if (_e.TrackedUniques.Searching) (figure, tip) = ("...", $"{name}: the trade site is being searched for its price.");
            else continue;

            foreach (var (row, artWide, withChange) in ways)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var art = QuickRateArt(name, new Thickness(0, 0, 4, 0));
                art.Width = WideArt(name) ? artWide : 18; // round 130: a belt is twice as wide as high; Temporalis (a robe) is taller than wide
                content.Children.Add(art);
                content.Children.Add(new TextBlock
                {
                    Text = figure, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("OnSurface"), VerticalAlignment = VerticalAlignment.Center,
                });
                if (unit.Length > 0) content.Children.Add(QuickRateArt(CurrencyArt(unit), new Thickness(4, 0, 0, 0)));
                if (withChange && change.Length > 0)
                    content.Children.Add(new TextBlock
                    {
                        Text = change, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = changeColour, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    });
                if (stale) content.Opacity = 0.55;
                if (row.Children.Count > 0)
                    row.Children.Add(new Border { Width = 1, Height = 16, Margin = new Thickness(2, 0, 2, 0), Background = (Brush)FindResource("Outline") });
                var chip = new Button { Style = (Style)HeaderBand.FindResource("PillChip"), Content = content, ToolTip = tip };
                ToolTipService.SetShowDuration(chip, 60000);
                chip.Click += (_, _) => OpenPriceHistory(name, id, unit.Length > 0 ? unit : "divine", unique: true);
                row.Children.Add(chip);
            }
            said.Add($"[{name}] {figure} {(unit.Length > 0 ? Engine.PriceWord(unit) : "")} {change}{(stale ? " (old)" : "")}".TrimEnd() + " / " + tip.Replace("\n", " / "));
        }
        UniquesPill.Visibility = UniquesPillNarrow.Visibility = UniquesPillSmall.Visibility = UniquesRow.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (TestMode && string.Join(" | ", said) is var line && line != _uniquesLogged)
        {
            _uniquesLogged = line;
            Log.Info($"TRACKED UNIQUES: {(line.Length > 0 ? line : "none - nothing saved, no search made")}");
        }
    }

    /// <summary>The belts (Headhunter, Mageblood) are drawn wide; every other tracked unique in an 18 px square.</summary>
    static bool WideArt(string name) => name is "Headhunter" or "Mageblood";

    /// <summary>
    /// Round 130: the Settings pop-up's switches, one a tracked unique (TrackedUniques.All), on unless Settings.TrackedUniquesOff names it. Dillon 12-28:
    /// "I want you to add settings for which uniques we're tracking. So like Headhunter, Mageblood, and then I also wanted to add one for an uncorrupted
    /// temporalis. But then let's make it so you can toggle them in the settings." Save reads them back (SaveSettings_Click).
    /// </summary>
    void FillTrackedUniqueRows()
    {
        TrackedUniquesList.Children.Clear();
        foreach (var name in TrackedUniques.All)
        {
            if (TrackedUniquesList.Children.Count > 0) TrackedUniquesList.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Outline") });
            var bases = _e.TradeItems?.UniqueBasesOf(name) is { Count: > 0 } b ? string.Join(" or ", b) + ", " : "";
            var words = new StackPanel();
            var title = new TextBlock { Text = name, FontWeight = FontWeights.Medium };
            title.SetResourceReference(TextBlock.FontSizeProperty, "LabelMd");
            var sub = new TextBlock { Text = bases + "not corrupted", FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap };
            sub.SetResourceReference(TextBlock.FontSizeProperty, "LabelSm");
            sub.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
            words.Children.Add(title);
            words.Children.Add(sub);
            TrackedUniquesList.Children.Add(new CheckBox
            {
                Style = (Style)FindResource("SetToggleRow"), Tag = name, Content = words,
                IsChecked = !_e.Settings.TrackedUniquesOff.Contains(name, StringComparer.OrdinalIgnoreCase),
                ToolTip = $"On: the cheapest {name} that is not corrupted is searched once an hour and shown in the title bar, with its price history. Off: no search, and it leaves the title bar (the prices saved so far are kept).",
            });
        }
    }

    string _uniquesLogged = "";
    bool _uniquesListening;

    /// <summary>The tracked uniques' searches of this hour (those switched on in Settings), beside a look for new exchange prices (at start, every 10 minutes, Refresh); none in a check run.</summary>
    void RefreshTrackedUniques()
    {
        if (!_uniquesListening)
        {
            _uniquesListening = true;
            _e.TrackedUniques.Changed += () => Dispatcher.BeginInvoke(ShowTrackedUniques);
        }
        if (TestMode) return; // check runs make no trade searches: they show what their data copy has saved
        _ = _e.TrackedUniques.RefreshAsync();
        ShowTrackedUniques();
    }

    /// <summary>A quick rate's picture, the game's art for the name (HeaderNamedArt_Loaded); "" leaves it out.</summary>
    Image QuickRateArt(string name, Thickness margin)
    {
        var image = new Image { Tag = name, Width = 18, Height = 18, Margin = margin, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        image.Loaded += HeaderNamedArt_Loaded;
        return image;
    }

    /// <summary>A market's ratio with its currency's word taken out ("13.5 chaos : 1" -> "13.5 : 1"): the row shows the currency's picture instead.</summary>
    static string BareRatio(string ratio, string via) => ratio.Replace(" " + CurrencyRates.Word(via) + " :", " :", StringComparison.Ordinal);

    /// <summary>A picture beside a tile's figure, the game's art for the name in its Tag ("" = none: the picture stays out of the way).</summary>
    async void HeaderNamedArt_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Image image) return;
        var name = image.Tag as string ?? "";
        image.Visibility = name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (name.Length == 0 || image.Source != null) return;
        try
        {
            // a unique's picture is found by its own map (round 52: Headhunter and Mageblood), every other name's by the items'
            var found = TrackedUniques.All.Contains(name) ? PoE2PriceTool.App.Art.GameArtImages.ForUniqueAsync(name) : PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(name);
            if (await found is not { } picture) return;
            if (Equals(image.Tag, name)) image.Source = picture;
        }
        catch (Exception ex)
        {
            Log.Warn($"Header: the {name} picture was not read from the game's art: {ex.Message}");
        }
    }

    // ---------- the sets of top prices ----------

    /// <summary>The words between the arrows, as 01b's pill: "Prices: <b>Crafting</b> 1 of 3", the count faint; its tooltip lists every set.
    /// CLAUDE-CHOICE(set-arrows-one-set): with one set the arrows are greyed and the line still shows, so the feature can be found.</summary>
    void ShowHeaderSet()
    {
        var sets = _e.Header.Sets;
        var i = _e.Header.ShowingIndex;
        HeaderSetText.Inlines.Clear();
        HeaderSetText.Inlines.Add(new System.Windows.Documents.Run("Prices: "));
        HeaderSetText.Inlines.Add(new System.Windows.Documents.Run(HeaderConfig.NameOf(sets[i], i)) { FontWeight = FontWeights.SemiBold });
        HeaderSetText.Inlines.Add(new System.Windows.Documents.Run($" {i + 1} of {sets.Count}") { Foreground = (Brush)FindResource("OnSurfaceFaint") });
        HeaderSetText.ToolTip = string.Join("\n", sets.Select((s, k) => $"{k + 1}. {HeaderConfig.NameOf(s, k)}: {s.Items.Count} prices")) +
                                "\nThe arrows step through them; Edit prices adds, names and changes sets.";
        HeaderSetPrevButton.IsEnabled = sets.Count > 1;
        HeaderSetNextButton.IsEnabled = sets.Count > 1;
    }

    /// <summary>
    /// The arrows: the previous or the next set shows, and header.json keeps which (only its "showing" is written).
    /// CLAUDE-CHOICE(set-arrows-wrap): past the last set comes the first, and before the first the last - his "it would just shuffle to the next set".
    /// </summary>
    void HeaderSetStep_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var way)) return;
        try
        {
            _e.ReloadHeaderIfChanged(); // his hand edits first (header-stamp)
            _e.ShowHeaderSet(_e.Header.ShowingIndex + way);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "The set shown was not saved in header.json: " + ex.Message;
        }
        ShowHeader();
    }

    /// <summary>
    /// "Edit prices": every set of top prices - pick a set at the top, name it, tick what it shows from every item the Currency Exchange prices (a search
    /// box finds omens, essences, runes ...), order the ticked ones (up, down, take out); "+ New set" and "Remove this set". Done saves header.json (the rest
    /// of the file kept) and the header shows the set he was editing at once; Cancel changes nothing.
    /// CLAUDE-CHOICE(done-shows-edited): after Done the header shows the set open in the window when he pressed it, so he sees what he changed.
    /// CLAUDE-CHOICE(picker-not-on-exchange): an item in a set that the exchange has no trades of now stays in the list, ticked, marked "no trades now".
    /// </summary>
    void EditPrices_Click(object sender, RoutedEventArgs args)
    {
        // His hand edits to header.json since the app read it come in first (header-stamp, Engine.ReloadHeaderIfChanged).
        try
        {
            if (_e.ReloadHeaderIfChanged()) ShowHeader();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "header.json was not read, so Edit prices did not open: " + ex.Message;
            return;
        }
        var work = _e.Header.Sets.Select(s => new HeaderSet { Name = s.Name, Items = [.. s.Items] }).ToList();
        var editing = _e.Header.ShowingIndex;
        var priced = _e.Rates.All.Values.Where(r => r.Name != r.Id).DistinctBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        var names = priced.Keys
            .Concat(work.SelectMany(s => s.Items).Where(n => !priced.ContainsKey(n)).Distinct(StringComparer.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        // CLAUDE-CHOICE(price-grid-size): the window is 1320 x 860 (the New item pop-up's size), smaller when the screen's work area is, so the grid
        // shows three or four tiles a row | IMPLIES: a bigger window than the list had (980 x 700).
        var area = SystemParameters.WorkArea;
        var win = Dialog("Prices across the top", Math.Min(1320, area.Width - 40), Math.Min(860, area.Height - 40));
        var root = new DockPanel { Margin = new Thickness(12) };

        // The sets, the name box and the set buttons.
        var setButtons = new WrapPanel();
        var newSet = new Button { Content = "+ New set", Margin = new Thickness(0, 0, 6, 4), ToolTip = "A new, empty set after the last" };
        var removeSet = new Button { Content = "Remove this set", Margin = new Thickness(0, 0, 6, 4), ToolTip = "Take the set open here off the list (one set always stays)" };
        var nameBox = new TextBox { Width = 260, Margin = new Thickness(6, 0, 0, 0), ToolTip = "The set's name, shown between the header's arrows" };
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new DockPanel
        {
            Children = { Text("Set", 13, Muted(), margin: new Thickness(0, 3, 8, 0)), setButtons },
        });
        top.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0),
            Children = { Text("Name", 13, Muted(), margin: new Thickness(0, 3, 0, 0)), nameBox },
        });
        top.Children.Add(Text("Click an item to show its price in this set (click it again to take it out); the list on the right is their order across the " +
                              "top, left to right. The header's arrows step through the sets.", 12, Muted(), margin: new Thickness(0, 8, 0, 0)));
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        // Done, Cancel and the counts.
        var count = Text("", 12, Muted(), margin: new Thickness(0, 4, 12, 0));
        var hint = Text("", 12, VerdictRed, margin: new Thickness(0, 4, 12, 0));
        var done = new Button { Content = "Done", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0), IsCancel = true };
        cancel.Click += (_, _) => win.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { done, cancel } };
        DockPanel.SetDock(buttons, Dock.Right);
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { buttons, new StackPanel { Children = { count, hint } } } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        // Every item on the left (search and the grid of tiles); the set's order on the right.
        // Dillon 12-06: "if possible, I'd like to swap this out for a grid where it has like the icon and then the name. So they're like kind of
        // rectangles, which display all of their display like their name and then like an image of them and then their pricing." Each tile: the item's
        // picture from the game's art, its name, its price in the chosen currency ("Prices in"); a tile in the set is ringed indigo with a tick, and a
        // click puts it in the set or takes it out, as the tick did.
        // CLAUDE-CHOICE(price-grid-rows): the grid is drawn as rows of tiles in a list that makes only the rows in view (about 650 items), as many tiles a
        // row as fit at 200 px or more, sharing the row's width | IMPLIES: scrolling the 650 stays quick; a tile's picture is asked for when it comes into
        // view. CLAUDE-CHOICE(price-grid-order-list): the right side stays a list - it is the set's order, left to right across the top, with Up, Down and
        // Take out | IMPLIES: only the left side is a grid.
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8), ToolTip = "Words in the item's name (every word must be in it): any currency, omen, essence, rune ..." };
        var all = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Focusable = false,
            ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(PriceTileRow)) },
        };
        var rowTemplate = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        all.ItemContainerStyle = new Style(typeof(ListBoxItem))
        {
            Setters = { new Setter(TemplateProperty, rowTemplate), new Setter(FocusableProperty, false) },
        };
        VirtualizingPanel.SetIsVirtualizing(all, true);
        VirtualizingPanel.SetVirtualizationMode(all, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(all, ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(all, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(all, ScrollBarVisibility.Disabled);
        var left = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
        var searchRow = new DockPanel { Children = { Text("Find", 13, Muted(), margin: new Thickness(0, 3, 8, 0)), search } };
        DockPanel.SetDock(searchRow, Dock.Top);
        left.Children.Add(searchRow);
        left.Children.Add(all);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var order = DialogList();
        var up = new Button { Content = "Up", Margin = new Thickness(0, 0, 6, 0), ToolTip = "Move it one place to the left across the top" };
        var down = new Button { Content = "Down", Margin = new Thickness(0, 0, 6, 0), ToolTip = "Move it one place to the right across the top" };
        var takeOut = new Button { Content = "Take out", Margin = new Thickness(0), ToolTip = "Untick it: take it out of this set" };
        var orderButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { up, down, takeOut } };
        var orderTitle = Text("In this set, in order", 13, TextColour(), margin: new Thickness(0, 3, 0, 6));
        var right = new DockPanel();
        DockPanel.SetDock(orderTitle, Dock.Top);
        DockPanel.SetDock(orderButtons, Dock.Bottom);
        right.Children.Add(orderTitle);
        right.Children.Add(orderButtons);
        right.Children.Add(order);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        root.Children.Add(grid);
        win.Content = root;

        List<string> Items() => work[editing].Items;
        bool Ticked(string name) => Items().Contains(name, StringComparer.OrdinalIgnoreCase);

        void ShowCount() => count.Text = $"{Items().Count} in this set  ·  {work.Count} sets  ·  {priced.Count} items priced by the exchange";

        void DrawSets()
        {
            setButtons.Children.Clear();
            for (var k = 0; k < work.Count; k++)
            {
                var at = k;
                var on = k == editing;
                var b = new Button
                {
                    Content = HeaderConfig.NameOf(work[k], k), Margin = new Thickness(0, 0, 6, 4), Tag = k,
                    BorderBrush = on ? Gold : (Brush)FindResource("Line"), Foreground = on ? Gold : TextColour(), FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                };
                b.Click += (_, _) => OpenSet(at);
                setButtons.Children.Add(b);
            }
            setButtons.Children.Add(newSet);
            setButtons.Children.Add(removeSet);
            removeSet.IsEnabled = work.Count > 1;
        }

        // CLAUDE-CHOICE(price-grid-look): a tile is the approved G2 glass (GlassFill, GlassRim); one in the set has the aurora on it - the theme's
        // ProgressFill as its ring and, at 22%, its fill, with the tick badge in it (Dillon 12-06: "the selection should be more auroraed") | IMPLIES: the
        // header's selection and this grid's look the same.
        var pickedFill = ((Brush)FindResource("ProgressFill")).Clone();
        pickedFill.Opacity = 0.22;
        pickedFill.Freeze();
        // The tiles in view, by name, each with the way to draw it ticked or not (Take out un-ticks the one in view).
        var live = new Dictionary<string, Action<bool>>(StringComparer.OrdinalIgnoreCase);
        const double TileMinWidth = 200, TileGap = 8, TileHeight = 64;
        FrameworkElement MakeTile(string name)
        {
            Brush Res(string key) => (Brush)FindResource(key);
            var art = new Image { Width = 40, Height = 40, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            var standIn = new Border { CornerRadius = (CornerRadius)FindResource("RadiusSm"), BorderBrush = Res("Outline"), BorderThickness = new Thickness(1) };
            var picture = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Children = { standIn, art } };
            var has = priced.TryGetValue(name, out var r);
            var words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = name, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = Res("OnSurface"), TextWrapping = TextWrapping.Wrap,
                        TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34,
                    },
                    new TextBlock { Text = has ? _e.Format(r!.Ex) : "no trades now", FontSize = 11.5, Foreground = Res(has ? "OnSurfaceMuted" : "OnSurfaceFaint"), Margin = new Thickness(0, 2, 0, 0) },
                },
            };
            DockPanel.SetDock(picture, Dock.Left);
            var check = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Res("ProgressFill"), HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -4, 0),
                Child = new TextBlock
                {
                    Text = "\uE73E", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var tile = new Border
            {
                Height = TileHeight, Margin = new Thickness(0, 0, TileGap, TileGap), Padding = new Thickness(10, 8, 10, 8), CornerRadius = (CornerRadius)FindResource("RadiusMd"),
                BorderThickness = new Thickness(1), Cursor = System.Windows.Input.Cursors.Hand,
                Child = new Grid { Children = { new DockPanel { Children = { picture, words } }, check } },
            };
            void Look(bool ticked)
            {
                tile.BorderBrush = ticked ? Res("ProgressFill") : tile.IsMouseOver ? Res("OutlineStrong") : Res("GlassRim");
                tile.Background = ticked ? pickedFill : Res("GlassFill");
                check.Visibility = ticked ? Visibility.Visible : Visibility.Collapsed;
                tile.ToolTip = $"{name}\n" + (has ? $"{_e.Format(r!.Ex)} each" : "No Currency Exchange trades of it now") +
                               (ticked ? "\nIn this set - click to take it out" : "\nClick to put it in this set");
            }
            Look(Ticked(name));
            // A click is a press and a release on this same tile (the check's F8: a release alone - a press that began elsewhere - toggled it).
            var pressed = false;
            tile.MouseEnter += (_, _) => Look(Ticked(name));
            tile.MouseLeave += (_, _) =>
            {
                pressed = false;
                Look(Ticked(name));
            };
            tile.MouseLeftButtonDown += (_, _) => pressed = true;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (!pressed) return;
                pressed = false;
                if (Ticked(name)) Items().RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                else Items().Add(name);
                Look(Ticked(name));
                DrawOrder();
            };
            live[name] = Look;
            _ = ShowTileArt();
            return tile;

            async Task ShowTileArt()
            {
                try
                {
                    if (await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(name) is not { } source) return;
                    art.Source = source;
                    standIn.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex)
                {
                    Log.Warn($"Edit prices: the {name} picture was not read from the game's art: {ex.Message}");
                }
            }
        }

        var columns = 0;
        int Columns() => Math.Max(1, (int)((Math.Max(all.ActualWidth, 600) - SystemParameters.VerticalScrollBarWidth) / (TileMinWidth + TileGap)));
        // The grid's scroll bar (the ListBox's own ScrollViewer), found once it is drawn.
        ScrollViewer? Scroller()
        {
            DependencyObject? at = all;
            while (at is not null and not ScrollViewer)
                at = VisualTreeHelper.GetChildrenCount(at) > 0 ? VisualTreeHelper.GetChild(at, 0) : null;
            return at as ScrollViewer;
        }
        void Fill(bool keepPlace = false)
        {
            // CLAUDE-CHOICE(price-grid-keep-place): when a resize changes how many tiles a row holds, the item at the top of the view stays at the top (the
            // check's F8: the grid jumped back to its first row) | IMPLIES: a new search still starts at the top.
            var firstShown = 0;
            if (keepPlace && Scroller() is { } before && columns > 0)
                firstShown = (int)(before.VerticalOffset / (TileHeight + TileGap)) * columns;
            var words = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            columns = Columns();
            live.Clear();
            all.ItemsSource = names.Where(n => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .Chunk(columns).Select(row => new PriceTileRowData(row, columns, MakeTile)).ToList();
            if (keepPlace && firstShown > 0)
            {
                var offset = firstShown / columns * (TileHeight + TileGap);
                Dispatcher.BeginInvoke(() => Scroller()?.ScrollToVerticalOffset(offset), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
        all.SizeChanged += (_, _) =>
        {
            if (Columns() != columns) Fill(keepPlace: true);
        };

        void DrawOrder(int? select = null)
        {
            order.Items.Clear();
            var items = Items();
            for (var k = 0; k < items.Count; k++)
                order.Items.Add(new ListBoxItem
                {
                    Content = $"{k + 1}.  {items[k]}" + (priced.ContainsKey(items[k]) ? "" : "   (no trades now)"), Tag = k,
                    Foreground = TextColour(), Padding = new Thickness(4, 2, 4, 2),
                });
            if (select is { } s && s >= 0 && s < order.Items.Count) order.SelectedIndex = s;
            ShowCount();
        }

        var naming = false;
        void OpenSet(int k)
        {
            editing = k;
            naming = true;
            nameBox.Text = work[k].Name;
            naming = false;
            hint.Text = "";
            DrawSets();
            Fill();
            DrawOrder();
        }

        nameBox.TextChanged += (_, _) =>
        {
            if (naming) return;
            work[editing].Name = nameBox.Text;
            DrawSets();
        };
        search.TextChanged += (_, _) => Fill();
        newSet.Click += (_, _) =>
        {
            work.Add(new HeaderSet());
            OpenSet(work.Count - 1);
            nameBox.Focus();
        };
        removeSet.Click += (_, _) =>
        {
            if (work.Count <= 1) return;
            work.RemoveAt(editing);
            OpenSet(Math.Min(editing, work.Count - 1));
        };
        void Move(int by)
        {
            var k = order.SelectedIndex;
            if (k < 0 || k + by < 0 || k + by >= Items().Count) return;
            (Items()[k], Items()[k + by]) = (Items()[k + by], Items()[k]);
            DrawOrder(k + by);
        }
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(+1);
        takeOut.Click += (_, _) =>
        {
            var k = order.SelectedIndex;
            if (k < 0 || k >= Items().Count) return;
            var name = Items()[k];
            Items().RemoveAt(k);
            // Its tile un-ticked where it is, so the grid on the left keeps its place (no Fill).
            if (live.TryGetValue(name, out var look)) look(false);
            DrawOrder(Math.Min(k, Items().Count - 1));
        };
        done.Click += (_, _) =>
        {
            try
            {
                _e.SaveHeader(HeaderConfig.Of(work, editing));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                hint.Text = ex.Message;
                return;
            }
            win.Close();
            ShowHeader();
            var shownSet = _e.Header.ShowingIndex;
            StatusText.Text = $"Prices across the top saved: {_e.Header.Sets.Count} sets; showing {HeaderConfig.NameOf(_e.Header.Current, shownSet)}.";
        };

        OpenSet(editing);
        if (priced.Count == 0) hint.Text = "The exchange's prices are not in yet (they load at start, then hourly): only the items already in the sets are listed.";
        win.Loaded += (_, _) =>
        {
            search.Focus();
            // edit-prices-check-hook: POE2PT_EDIT_PRICES_FIND=<words> fills the search, so a picture shows tiles in the set (check runs only).
            if (TestMode && Environment.GetEnvironmentVariable("POE2PT_EDIT_PRICES_FIND") is { Length: > 0 } find) search.Text = find;
        };
        win.ShowDialog();
    }

    // ---------- the status line ----------

    bool _statusBarHooked;

    /// <summary>
    /// The status line's right side (01l's bottom line: "Fetches 458 / 999 per 6 h" and "Trade searches 307 / 599 per 6 h", each with a thin bar): drawn
    /// from GuardText whenever Tick (MainWindow.xaml.cs) writes it - GuardText itself stays hidden, so the request guard's words are worked out in one
    /// place only. Hooked once, when the status line is first shown.
    /// </summary>
    void StatusBar_Loaded(object sender, RoutedEventArgs args)
    {
        if (_statusBarHooked) return;
        _statusBarHooked = true;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))?.AddValueChanged(GuardText, (_, _) => ShowGuardMeters());
        ShowGuardMeters();
        // CLAUDE-CHOICE(header-width-check): Claude's check runs only (TestMode), with POE2PT_HEADER_WIDTH set: the window opens that many pixels wide, to
        // see the header in a narrower window | IMPLIES: nothing in his app (TestMode is never set there).
        if (TestMode && int.TryParse(Environment.GetEnvironmentVariable("POE2PT_HEADER_WIDTH"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) && width >= MinWidth)
            Width = width;
        // CLAUDE-CHOICE(edit-prices-check-hook): Claude's check runs only (TestMode) - POE2PT_EDIT_PRICES=1 opens Edit prices once the exchange's prices
        // are in (at most 90 s), for POE2PT_DIALOG_SHOTS to picture; it closes by itself after 12 s with nothing saved (Done is never pressed) | IMPLIES:
        // the player's app never has TestMode.
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_EDIT_PRICES") == "1") _ = OpenEditPricesForCheckAsync();
    }

    async Task OpenEditPricesForCheckAsync()
    {
        for (var waited = 0; waited < 90 && _e.Rates.All.Count == 0; waited++) await Task.Delay(1000);
        await Task.Delay(2000);
        var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        closer.Tick += (_, _) =>
        {
            closer.Stop();
            foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
        };
        closer.Start();
        Log.Info("Check run: Edit prices opens.");
        EditPrices_Click(this, new RoutedEventArgs());
    }

    /// <summary>
    /// One meter per limit GuardText names (Tick joins them with four spaces): its words, "458/999" written "458 / 999" as in 01b, then a 96 x 6 bar of
    /// the first count in it (the busiest window's used of allowed, teal to indigo). A limit with no count yet (the app has sent nothing) shows its words
    /// alone. The meters are made once and their words and bars changed after (Tick writes every second).
    /// CLAUDE-CHOICE(guard-meters-from-text): the meters read GuardText's words, not the request guard again | IMPLIES: a change to Tick's words (its
    /// "Fetches 313/999 per 6 h" form) changes what the meters show; the bar needs the "used/allowed" pair in it.
    /// </summary>
    void ShowGuardMeters()
    {
        var parts = System.Text.RegularExpressions.Regex.Split(GuardText.Text ?? "", @"\s{4,}").Where(p => p.Trim().Length > 0).ToList();
        while (GuardMeters.Children.Count > parts.Count) GuardMeters.Children.RemoveAt(GuardMeters.Children.Count - 1);
        for (var k = 0; k < parts.Count; k++)
        {
            if (k >= GuardMeters.Children.Count)
            {
                var meter = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(k == 0 ? 0 : 24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                meter.Children.Add(new TextBlock
                {
                    FontSize = (double)FindResource("LabelSm"), FontWeight = FontWeights.Medium, Foreground = (Brush)FindResource("OnSurfaceMuted"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                meter.Children.Add(new ProgressBar
                {
                    Width = 96, Height = 6, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Background = (Brush)FindResource("Glass"), IsHitTestVisible = false,
                });
                GuardMeters.Children.Add(meter);
            }
            var row = (StackPanel)GuardMeters.Children[k];
            var words = (TextBlock)row.Children[0];
            var bar = (ProgressBar)row.Children[1];
            words.Text = System.Text.RegularExpressions.Regex.Replace(parts[k].Trim(), @"(\d+)/(\d+)", "$1 / $2");
            var count = System.Text.RegularExpressions.Regex.Match(parts[k], @"(\d+)/(\d+)");
            if (count.Success && double.TryParse(count.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var allowed) && allowed > 0)
            {
                bar.Visibility = Visibility.Visible;
                bar.Maximum = allowed;
                bar.Value = Math.Min(allowed, double.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            else bar.Visibility = Visibility.Collapsed;
        }
    }

    // ---------- campaign mode ----------

    // Dillon 12-06 09:30: "Like the thought would be you turn on campaign mode and it would start doing it. So it need to be a toggleable thing in the
    // game." The switch sits in the top bar, before the league; it is saved in config/campaign.json and switches campaign mode (Campaign/CampaignMode.cs)
    // on and off. Off: nothing shows, the log reader and the key hook stop.
    CheckBox? _campaignToggle;
    CampaignMode? _campaign;

    /// <summary>
    /// "Campaign mode" in the top bar, left of the league; ticked as campaign.json was left, and campaign mode started then. Called from the window's
    /// Loaded (MainWindow.xaml.cs, the handler after the one that starts the app's StartAsync, inside a try/catch that logs): the app's start always runs
    /// first and is never stopped by campaign mode's, and the switch is there even when the trade site's start fails (campaign mode needs only the game's
    /// log and the guide's pages).
    /// CLAUDE-CHOICE(campaign-toggle-place): a tick box "Campaign mode" in the header's top row, before the league and the cog | IMPLIES: one click from
    /// any page; the UI lead may restyle it with the header.
    /// CLAUDE-CHOICE(test-runs-no-campaign): Claude's check runs (TestMode) show the switch but never start campaign mode from the saved file | IMPLIES:
    /// a check run beside his app never puts a second key hook or panel over his game.
    /// </summary>
    void AddCampaignToggle()
    {
        if (_campaignToggle != null) return;
        // The league sits in its pill (HeaderLeaguePill, the 01l header); the switch goes into the row before the pill.
        if (HeaderLeaguePill.Parent is not Panel row)
        {
            Log.Warn("Campaign mode: the header's league line was not found, so the Campaign mode switch is not shown (the header changed).");
            return;
        }
        _campaignToggle = new CheckBox
        {
            Content = "Campaign mode", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
            ToolTip = "Over Path of Exile 2 while it is in front: the zone you are in, its monster level against yours, and the campaign guide's layout " +
                      "pictures and notes (Mobalytics). It opens for a few seconds on entering a zone; F3 shows or folds it.",
        };
        row.Children.Insert(row.Children.IndexOf(HeaderLeaguePill), _campaignToggle);
        var saved = CampaignConfig.Load();
        _campaignToggle.IsChecked = saved.On;
        _campaignToggle.Click += CampaignToggle_Click;
        Closed += (_, _) => StopCampaign();
        if (saved.On && !TestMode) StartCampaign();
    }

    /// <summary>
    /// The switch: saved in campaign.json, then campaign mode started or stopped.
    /// CLAUDE-CHOICE(test-click-writes-nothing): in a check run (TestMode) a click on the switch writes nothing and starts nothing (as the Alt
    /// overlay's box) | IMPLIES: a check that clicks it never puts a second key hook or panel over his game, nor changes his campaign.json.
    /// </summary>
    void CampaignToggle_Click(object sender, RoutedEventArgs args)
    {
        if (TestMode) return;
        var on = _campaignToggle?.IsChecked == true;
        try { new CampaignConfig { On = on }.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Campaign mode: {CampaignConfig.FileName} was not saved ({ex.Message}); it is {(on ? "on" : "off")} until the app closes.");
        }
        if (on) StartCampaign();
        else StopCampaign();
    }

    void StartCampaign()
    {
        if (_campaign?.Running == true) return;
        // The game folder as Settings has it now (a changed folder counts from the next switch-on).
        _campaign = new CampaignMode(Dispatcher, _e.Settings.GameFolder);
        _campaign.Start();
    }

    void StopCampaign()
    {
        _campaign?.Stop();
        _campaign = null;
    }
}

/// <summary>
/// The header's price tiles laid out (the 01l top band): every tile as wide as the widest tile's words need, the row's width shared equally among as
/// many tiles as fit side by side (up to MaxTileWidth each), the rest wrapping to further rows; each row as high as its highest tile. At 1920 wide the
/// eight tiles of a set fill one row, as 01b's eight equal columns; a narrower window wraps them instead of cutting their words (DESIGN.md: "Don't let
/// text overflow its box").
/// </summary>
public sealed class HeaderTilePanel : Panel
{
    /// <summary>The space between tiles, across and down (01b: gap-sm, 8 px).</summary>
    public double Gap { get; set; } = 8;
    /// <summary>The widest a tile is drawn when few tiles share a wide row.</summary>
    public double MaxTileWidth { get; set; } = 300;

    double _need;

    (int Cols, double Tile) Fit(double width, int count)
    {
        var cols = Math.Clamp((int)Math.Floor((width + Gap) / (_need + Gap)), 1, count);
        var tile = Math.Max(_need, Math.Min((width - Gap * (cols - 1)) / cols, Math.Max(_need, MaxTileWidth)));
        return (cols, tile);
    }

    protected override Size MeasureOverride(Size available)
    {
        var n = InternalChildren.Count;
        if (n == 0) return default;
        _need = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _need = Math.Max(_need, child.DesiredSize.Width);
        }
        var width = double.IsInfinity(available.Width) ? n * _need + (n - 1) * Gap : available.Width;
        var (cols, tile) = Fit(width, n);
        double height = 0;
        for (var first = 0; first < n; first += cols)
        {
            double row = 0;
            for (var k = first; k < Math.Min(n, first + cols); k++)
            {
                InternalChildren[k].Measure(new Size(tile, double.PositiveInfinity));
                row = Math.Max(row, InternalChildren[k].DesiredSize.Height);
            }
            height += row + (first > 0 ? Gap : 0);
        }
        return new Size(cols * tile + (cols - 1) * Gap, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var n = InternalChildren.Count;
        if (n == 0) return final;
        var (cols, tile) = Fit(final.Width, n);
        double y = 0;
        for (var first = 0; first < n; first += cols)
        {
            double row = 0;
            for (var k = first; k < Math.Min(n, first + cols); k++) row = Math.Max(row, InternalChildren[k].DesiredSize.Height);
            if (cols >= n) row = Math.Max(row, final.Height); // one row: as high as the band (the "Prices in" column beside it), as 01b's self-stretch
            for (var k = first; k < Math.Min(n, first + cols); k++)
                InternalChildren[k].Arrange(new Rect((k - first) * (tile + Gap), y, tile, row));
            y += row + Gap;
        }
        return final;
    }
}

/// <summary>
/// The header's title bar (the 01l top band, row 1): the first child at the left and the second at the right on one line when both fit; when the window
/// is too narrow for both, the second goes on a line of its own under the first, still at the right - so nothing in the title bar is cut off.
/// </summary>
public sealed class HeaderSplitRow : Panel
{
    /// <summary>The least room kept between the two halves on one line (01b: gap-md, 12 px).</summary>
    public double Gap { get; set; } = 12;

    UIElement? Left => InternalChildren.Count > 0 ? InternalChildren[0] : null;
    UIElement? Right => InternalChildren.Count > 1 ? InternalChildren[1] : null;

    /// <summary>
    /// A third child, put just right of the left half (the header's quick rates, round 48). CLAUDE-CHOICE(quick-rates-room): it shows only where its
    /// line has room - beside the left half when all three fit on one line, or on the first line when the right half has already gone under; it never
    /// makes the row wrap or adds a line (his "just so it's not like taking up more vertical space") | IMPLIES: in a window too narrow even for the
    /// left half and it, the quick rates are left out, and the tiles below still have every price.
    /// </summary>
    UIElement? Middle => InternalChildren.Count > 2 ? InternalChildren[2] : null;

    /// <summary>
    /// The children after the third: one place, just right of the third, and the ways to fill it, the widest first (round 52: the uniques' prices with their
    /// changes, then without). The first that fits the room left on the line shows; none does: the place is left out, as the third child is.
    /// </summary>
    UIElement? Extra(double room) => InternalChildren.Cast<UIElement>().Skip(3)
        .FirstOrDefault(x => x.Visibility == Visibility.Visible && x.DesiredSize.Width > 0 && Gap + x.DesiredSize.Width <= room);

    /// <summary>The extra child's place on a line: from `x`, with `room` after it; the others are put out of sight.</summary>
    void ArrangeExtra(double x, double line, double room)
    {
        var shown = Extra(room);
        foreach (var child in InternalChildren.Cast<UIElement>().Skip(3))
            child.Arrange(child == shown ? new Rect(x + Gap, (line - child.DesiredSize.Height) / 2, child.DesiredSize.Width, child.DesiredSize.Height) : new Rect(-20000, 0, 0, 0));
    }

    bool OneLine(double width) => (Left?.DesiredSize.Width ?? 0) + Gap + (Right?.DesiredSize.Width ?? 0) <= width;

    /// <summary>
    /// The narrowest way to fill the extra place (0 when there is none to show). Dillon 12-21 08:35 UTC: "when I'm in 1080p mode, I lose the
    /// Headhunter and Mageblood at the top. They should be there."
    /// CLAUDE-CHOICE(belts-before-quick-rates): the quick rates (the third child) show only where the narrowest Headhunter and Mageblood pill still
    /// fits beside them; where both do not fit, the quick rates give way | IMPLIES: on a narrow line the exalt, divine and chaos quick figures are
    /// left out first - the price tiles below still have every one of them, and the belts are nowhere else on the page.
    /// </summary>
    double SmallestExtra => InternalChildren.Cast<UIElement>().Skip(3).Where(x => x.Visibility == Visibility.Visible && x.DesiredSize.Width > 0)
        .Select(x => Gap + x.DesiredSize.Width).DefaultIfEmpty(0).Min();

    bool MiddleFits(double width) => Middle is { Visibility: Visibility.Visible } m && m.DesiredSize.Width > 0
        && (Left?.DesiredSize.Width ?? 0) + Gap + m.DesiredSize.Width + Gap + (Right?.DesiredSize.Width ?? 0) + SmallestExtra <= width;

    /// <summary>The quick rates on the first line beside the left half, when the right half has gone under (belts-before-quick-rates kept).</summary>
    bool MiddleFitsAlone(double width) => Middle is { Visibility: Visibility.Visible } m && m.DesiredSize.Width > 0
        && (Left?.DesiredSize.Width ?? 0) + Gap + m.DesiredSize.Width + SmallestExtra <= width;

    protected override Size MeasureOverride(Size available)
    {
        var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Left?.Measure(any);
        Right?.Measure(any);
        Middle?.Measure(any);
        foreach (var extra in InternalChildren.Cast<UIElement>().Skip(3)) extra.Measure(any);
        Size l = Left?.DesiredSize ?? default, r = Right?.DesiredSize ?? default;
        var middle = MiddleFits(available.Width) ? Middle!.DesiredSize : default;
        var used = l.Width + Gap + r.Width + (middle.Width > 0 ? middle.Width + Gap : 0);
        var beside = Extra(available.Width - used) is { } more ? more.DesiredSize.Width + Gap : 0;
        return OneLine(available.Width)
            ? new Size(Math.Min(available.Width, used + beside),
                Math.Max(MinHeight, Math.Max(Math.Max(l.Height, r.Height), middle.Height)))
            : new Size(Math.Max(l.Width, r.Width), Math.Max(MinHeight, l.Height) + Gap + Math.Max(MinHeight, r.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        Size l = Left?.DesiredSize ?? default, r = Right?.DesiredSize ?? default;
        if (OneLine(final.Width))
        {
            var line = Math.Max(MinHeight, Math.Max(l.Height, r.Height));
            Left?.Arrange(new Rect(0, (line - l.Height) / 2, l.Width, l.Height));
            Right?.Arrange(new Rect(Math.Max(0, final.Width - r.Width), (line - r.Height) / 2, r.Width, r.Height));
            if (MiddleFits(final.Width) && Middle is { } m)
                m.Arrange(new Rect(l.Width + Gap, (line - m.DesiredSize.Height) / 2, m.DesiredSize.Width, m.DesiredSize.Height));
            else Middle?.Arrange(new Rect(-20000, 0, 0, 0)); // left out: no room on the line
            var taken = l.Width + (MiddleFits(final.Width) ? Gap + Middle!.DesiredSize.Width : 0);
            ArrangeExtra(taken, line, final.Width - taken - Gap - r.Width);
        }
        else
        {
            var first = Math.Max(MinHeight, l.Height);
            Left?.Arrange(new Rect(0, (first - l.Height) / 2, l.Width, l.Height));
            var second = Math.Max(MinHeight, r.Height);
            Right?.Arrange(new Rect(Math.Max(0, final.Width - r.Width), first + Gap + (second - r.Height) / 2, r.Width, r.Height));
            // the right half has gone under: the quick rates beside the left half on the first line when they fit there
            if (MiddleFitsAlone(final.Width) && Middle is { } m)
                m.Arrange(new Rect(l.Width + Gap, (first - m.DesiredSize.Height) / 2, m.DesiredSize.Width, m.DesiredSize.Height));
            else Middle?.Arrange(new Rect(-20000, 0, 0, 0)); // left out: no room on the first line either
            var taken = l.Width + (MiddleFitsAlone(final.Width) ? Gap + Middle!.DesiredSize.Width : 0);
            ArrangeExtra(taken, first, final.Width - taken);
        }
        return final;
    }
}

/// <summary>One row of the Edit prices grid: its items' names, how many tiles a row holds, and how a tile is made (EditPrices_Click).</summary>
sealed record PriceTileRowData(IReadOnlyList<string> Names, int Columns, Func<string, FrameworkElement> Make);

/// <summary>A row of the Edit prices grid, made again whenever the list gives it another row (only the rows in view exist: CLAUDE-CHOICE(price-grid-rows)).</summary>
public sealed class PriceTileRow : System.Windows.Controls.Primitives.UniformGrid
{
    public PriceTileRow()
    {
        Rows = 1;
        DataContextChanged += (_, _) =>
        {
            Children.Clear();
            if (DataContext is not PriceTileRowData row) return;
            Columns = row.Columns;
            foreach (var name in row.Names) Children.Add(row.Make(name));
        };
    }
}
