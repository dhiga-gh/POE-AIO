using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>
/// A tab of his shop on the Stash tabs page, and his tablets' page beside it (round 64). Dillon 12-17 06:25 UTC: "In your shop, I just want to check whether things
/// are priced properly. So I want the Waystone screen grab kind of thing to also work here." 06:27: "This is my shop panel, like for my merchant."
/// The tab is read as a Waystone page is (MainWindow.WaystonePage.cs); every item is priced (since round 115 with every number at 100% of its own, ShopRunOptions)
/// and held against what he asks for it (AskingPrices). The "Asking prices" card lists the ones that are off, and the same ones are marked in the game (Overlay/MainWindow.WaystoneOverlay.cs).
/// </summary>
public partial class MainWindow
{
    // ---------- pricing ----------

    /// <summary>The choices an item is priced with from the tab, the Price check page's own defaults (right-click-as-check).</summary>
    PriceOptions ShopOptions() => new(MatchBase: _e.Settings.Pricing.ThisBaseOnly ? true : null, Accurate: _e.Settings.Pricing.AccurateByDefault, OneItem: true);

    /// <summary>An item's price as a press on the Price check page gives it: the prices Settings sets, the accurate one of them kept. ownId: its own listing, left out.</summary>
    async Task<PriceResult> PriceAsCheckedAsync(TradeItem item, string? ownId, CancellationToken ct)
    {
        var options = ShopOptions();
        var found = new Dictionary<string, PriceResult>();
        foreach (var price in PricesToRun(_e.Settings.Pricing.CheckPrices))
        {
            if (found.Count > 0 && found.Values.First().Kind != "similar") break;
            found[price] = await _e.Pricer.PriceAsync(item, ct, ownId, OptionsFor(options, price));
        }
        return found.GetValueOrDefault("normalized") is { Kind: not "error" } normalized ? normalized
            : new[] { "floor", "normalized", "asIs" }.Select(found.GetValueOrDefault).FirstOrDefault(r => r is { Kind: not "error" }) ?? found.Values.First();
    }

    /// <summary>
    /// The choices an item of his shop is priced with (round 115): the Price check page's defaults (ShopOptions), with every line at its own roll (AsIs) and
    /// every figure, total and unique key line at 100% of his (PriceOptions.Percent) - one search. Dillon 12-24 17:06 UTC: "when I have it read this page of
    /// my shop, separately, it pretty sure it's using like 90% of the items roles. It should check 100% of the roles. It for that check specifically. That
    /// one's really inaccurate." 17:07: "I should say specifically, it's when I was checking items, the waystones seem okay."
    /// </summary>
    PriceOptions ShopRunOptions() => ShopOptions() with { AsIs = true, Normalized = false, Percent = ShopPercent };

    /// <summary>The share of his roll the read of his shop asks of every line and figure (round 115, his "It should check 100% of the roles").</summary>
    const int ShopPercent = 100;

    /// <summary>An item of his shop priced as the shop's read prices it (ShopRunOptions): one search. ownId: its own listing, left out.</summary>
    Task<PriceResult> PriceShopItemAsync(TradeItem item, string? ownId, CancellationToken ct) => _e.Pricer.PriceAsync(item, ct, ownId, ShopRunOptions());

    /// <summary>
    /// How a run prices an item of his shop; null for his Waystones and tablets, which have their own price lists, and for other tabs' items.
    /// CLAUDE-CHOICE(shop-as-price-check): not by the quicker way of a public tab's run (the notable lines alone) | IMPLIES: an item takes one search and up to
    /// three fetches.
    /// Round 115 CHANGES this choice (it was "as the Price check page", the normalized price at similarPercent, 90%): every line, figure and total at 100%
    /// of his own (ShopRunOptions), his 12-24 17:06 words above; his Waystones and tablets as before (17:07: "the waystones seem okay") | IMPLIES: the price
    /// beside his own asking price is no longer the one the Price check page gives the same item (that one still asks 90%); a shop item with nothing
    /// listed at every number in full is searched again with fewer lines, as any first price is (drop-on-empty).
    /// </summary>
    Task<PriceResult>? ShopPrices(PricedItem item, HashSet<PricedItem> inShop, CancellationToken ct) =>
        !inShop.Contains(item) || _e.Waystones.Prices(item.Listing.Item, PriceOptions.Default) || _e.Tablets.Prices(item.Listing.Item, PriceOptions.Default) ? null
            : PriceShopItemAsync(item.Listing.Item, null, ct);

    /// <summary>The tabs of his shop whose asking prices were looked up among his own listings since they were read.</summary>
    readonly HashSet<StashTab> _asksRead = [];

    /// <summary>
    /// Whether a tab of his shop still needs his own listings from the trade site for its asking prices.
    /// CLAUDE-CHOICE(shop-asks-from-the-copy): the asking price is the one in the copied text ("Note: ~b/o 14 divine"); when most copies carry none, it comes from
    /// his own listings, found by his account name as "Load my public tabs" finds them | IMPLIES: the fallback sees only what the trade site lists by now.
    /// </summary>
    bool NeedsAsks(StashTab tab) =>
        tab.ShopPage && !_asksRead.Contains(tab) && AskingPrices.NeedsOwnListings(tab) && !string.IsNullOrWhiteSpace(_e.Settings.AccountName);

    /// <summary>His asking prices from his own listings, for the tabs that need them. When they cannot be read the note says so and the pricing goes on.</summary>
    async Task ReadAsksAsync(IReadOnlyList<StashTab> tabs, CancellationToken ct)
    {
        var shops = tabs.Where(NeedsAsks).ToList();
        if (shops.Count == 0) return;
        PriceProgressTitle.Text = "Reading your asking prices from the trade site";
        PriceProgressText.Text = "The game's copies carry none";
        try
        {
            var own = await _e.Reader.ReadAsync(_e.Settings.AccountName, null, ct);
            foreach (var shop in shops)
            {
                var took = AskingPrices.Take(shop, own);
                _asksRead.Add(shop);
                Log.Info($"{shop.Name}: {took} of {shop.Items.Count} asking prices from his own listings ({own.Sum(t => t.Items.Count)} listed), as the copies carry none");
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            PageNote($"Your asking prices were not read from the trade site: {ex.Message.TrimEnd('.')}.");
            Log.Error("stash", "Reading his own listings for the shop's asking prices failed: " + ex.Message, ex);
        }
    }

    /// <summary>A page just read: its prices got. A tab of his shop read again, whose items kept their prices, needs at most what he asks for them now.</summary>
    async Task PricePageAsync(StashTab page, bool saidGo = false)
    {
        if (page.Items.Any(i => i.Price is null))
        {
            await RunStashPricingAsync([page], page.Name, saidGo);
            return;
        }
        if (NeedsAsks(page) && _work == null)
        {
            (_work, _stopBy) = (new CancellationTokenSource(), null);
            (_waystoneRun, _pricesAt) = (true, default);
            StashBusy(PriceTabsButton);
            PriceProgress.Maximum = 1;
            PriceProgress.Value = 0;
            PriceProgressPanel.Visibility = Visibility.Visible;
            ShowTabOverlay();
            try { await ReadAsksAsync([page], _work.Token); }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Stopped.";
                Log.Info($"Reading the asking prices of {page.Name} stopped by {_stopBy ?? "a stop with no name"}."); // round 68d
            }
            finally
            {
                _work = null;
                _waystoneRun = false;
                PriceProgressPanel.Visibility = Visibility.Collapsed;
                StashIdle();
            }
        }
        LogPage(page);
        ShowTabs(keepSelection: true);
        ShowTabOverlay();
    }

    /// <summary>The window before a run, for tablets or a tab of his shop: what the searches are for, what needs none, and how it goes (ConfirmStashPricing).</summary>
    static (string Searches, string Free, string How) PageRunWords(IReadOnlyList<StashTab> tabs, StashPlan plan)
    {
        var shop = tabs.Any(t => t.ShopPage);
        // Round 80: an ordinary tab of tablets alone is told as the Tablets page is.
        var onlyTablets = tabs.All(t => t.TabletPage || t.Page == PageKind.Stash && t.Items.Count > 0 && t.Items.All(i => TabletStats.IsTablet(i.Listing.Item)));
        var parts = new List<string>();
        if (plan.GroupSearches > 0) parts.Add($"{plan.GroupSearches} for Waystones");
        if (plan.TabletSearches > 0 && !onlyTablets) parts.Add($"{plan.TabletSearches} for tablets");
        if (plan.ItemSearches > 0) parts.Add($"{plan.ItemSearches} for {(parts.Count > 0 ? "the other items" : "items")}");
        if (plan.OwnListings > 0) parts.Add("the rest for your asking prices");
        var settled = plan.Free.Count - plan.OpenTablets - plan.SpentTablets;
        var free = plan.SpentTablets == 0 ? onlyTablets ? "priced from the listings at hand"
                : plan.GroupSearches > 0 ? "priced from the Waystone price table, or nothing notable on them" : "nothing notable on them, or their price is at hand"
            : $"{plan.SpentTablets} not full, so not priced{(settled > 0 ? $"; {settled} priced already" : "")}";
        const string tabletsHow = "Only tablets with every use left are priced, and only listings with every use left count.";
        var how = onlyTablets
            ? "Searched: the cheapest of each kind and rarity, then the table's cells - a tablet's kind, rarity and which of your lines it has, each at any roll or at a high roll "
              + $"({TabletPricer.HighShare * 100:0}% of its range or more) - with fewer lines when too few are listed. Tablets with the same cell share its search. A tablet with one of your lines at "
              + $"{TabletPricer.OwnShare * 100:0}% of its range or more, or whose cell goes for your notable price or more, gets its own search by your lines on it, each from 90% of its roll. {tabletsHow} "
              + $"Each search also fetches its 10 cheapest, one request against the fetch limit. A cell is kept for {TabletPricer.CellsFreshFor.TotalHours:0} hours and a tablet's own search for "
              + $"{TabletPricer.FreshFor.TotalHours:0}, so the next page takes fewer searches."
            : (shop ? $"Each item is searched with every line, damage and defence at {ShopPercent}% of its own (one search; Waystones and tablets are priced their own way), then held against what you ask for it. " : "")
              + (plan.OwnListings > 0 ? "The game's copies carry no asking price, so yours are read from your own listings first. " : "")
              + (plan.TabletSearches + plan.SpentTablets > 0 ? tabletsHow + " " : "")
              + "The tool never sends a request past a limit: at the limit the run waits and prices the rest as room frees up.";
        return (onlyTablets ? "the cheapest of each kind, then the table's cells your tablets fall in" : parts.Count == 0 ? "every price is at hand" : string.Join(", ", parts), free, how);
    }

    // ---------- what is wrong ----------

    /// <summary>An item's mark when its asking price is off: up and the price to ask when it asks too little, down when too much; null when it is right or not compared.</summary>
    (string Arrow, Brush Ink, double To)? AskMark(PricedItem item) => AskingPrices.Of(item, _e) switch
    {
        { Verdict: AskVerdict.TooLow, To: { } to } => ("▲", StashRes("VerdictBetter"), AskRound(to)),
        { Verdict: AskVerdict.TooHigh, To: { } to } => ("▼", StashRes("VerdictWorse"), AskRound(to)),
        _ => null,
    };

    /// <summary>
    /// A price to ask, as one would set it: "33 chaos", not "32.6 chaos".
    /// CLAUDE-CHOICE(ask-rounded): whole from 10 up, one decimal from 1 up, in the currency prices are shown in | IMPLIES: it is up to a twentieth off the
    /// price it was found at, which the item's own line still says.
    /// </summary>
    double AskRound(double ex)
    {
        var per = _e.ExPer(_e.FormatUnit(ex)) ?? 1;
        var v = ex / per;
        return v >= 1 ? Math.Round(v, v >= 10 ? 0 : 1) * per : ex;
    }

    /// <summary>How many of a shop tab's items are of each verdict; seen: without the ones the game shows as gone (sold, or taken down).</summary>
    (int Low, int High, int Right, int NotCompared, int NoAsk) AskCounts(StashTab shop, KnownPage? seen = null)
    {
        var all = shop.Items.Where(i => seen is null || seen.Holds(i.Listing.Y * WaystonePage.Columns + i.Listing.X)).Select(i => AskingPrices.Of(i, _e).Verdict).ToList();
        int Of(AskVerdict v) => all.Count(x => x == v);
        return (Of(AskVerdict.TooLow), Of(AskVerdict.TooHigh), Of(AskVerdict.Right), Of(AskVerdict.NotCompared), Of(AskVerdict.NoAsk));
    }

    /// <summary>A shop tab's row in the list says how its asking prices stand, where another tab's says how many items are notable.</summary>
    string AskWords(StashTab shop) => AskCounts(shop) is var (low, high, right, _, _) && low + high > 0 ? WrongWords(low, high) : right > 0 ? "prices are right" : "no asking prices";

    /// <summary>"7 too low, 3 too high".</summary>
    static string WrongWords(int low, int high) => string.Join(", ", new[] { low > 0 ? $"{low} too low" : "", high > 0 ? $"{high} too high" : "" }.Where(x => x.Length > 0));

    // ---------- the "Asking prices" card ----------

    /// <summary>A row of the card: an item whose asking price is off.</summary>
    sealed record AskRow(StashTab Tab, PricedItem Item, ImageSource? Picture, Brush RarityBrush, Brush RarityText, string Name, string Base, string Said, string Where, string HowFull,
        string Arrow, string Price, Brush Ink, ImageSource? PriceIcon)
    {
        public override string ToString() => $"{Name}: {Said}"; // as NotableRow: Windows' accessibility asks a row for its name
    }

    /// <summary>
    /// The card for a tab of his shop: the items whose asking price is off, the ones asking too little first, each list by how much is at stake; the rest are a count.
    /// CLAUDE-CHOICE(ask-card-wrong-only): the right ones are not listed | IMPLIES: an empty list, in words, is the good answer.
    /// </summary>
    void ShowAskCard(StashTab? tab)
    {
        var shop = tab is { ShopPage: true } ? tab : null;
        AskCard.Visibility = shop is null ? Visibility.Collapsed : Visibility.Visible;
        // CLAUDE-CHOICE(shop-no-notable-list): while a tab of his shop is shown the asking prices have the whole column, and the notable list is away ("I don't want
        // so many places referencing the same items") | IMPLIES: it is back with any other tab.
        NotableCard.Visibility = shop is null ? Visibility.Visible : Visibility.Collapsed;
        if (shop is null)
        {
            AskList.ItemsSource = null;
            return;
        }
        var rows = new List<AskRow>();
        foreach (var (item, asking) in AskingPrices.All(shop, _e))
        {
            if (AskMark(item) is not { } mark) continue;
            var it = item.Listing.Item;
            var named = it.Name.Length > 0;
            var detail = item.Price?.Detail ?? "";
            var cut = detail.IndexOf(" - compared:", StringComparison.Ordinal);
            rows.Add(new AskRow(shop, item, StashNotablePicture(item), RarityBrush(it, rim: true), RarityBrush(it, rim: false), named ? it.Name : it.TypeLine, named ? it.BaseType : "",
                asking.Said, $"column {item.Listing.X + 1}, row {item.Listing.Y + 1} · {(cut > 0 ? detail[..cut] : detail)}", item.Price is null ? "" : $"{item.Price.Kind}: {detail}",
                mark.Arrow, _e.Format(mark.To), mark.Ink, StashCurrencyIcon(mark.To)));
        }
        var keep = (AskList.SelectedItem as AskRow)?.Item;
        AskList.ItemsSource = rows;
        // T166: an item not shown before (by its place on the tab and its name) rises in; a redraw (its picture arriving) moves nothing.
        Theme.Motion.RiseNew(AskList, "shop asks", x => x is AskRow r ? $"{r.Item.Listing.X}|{r.Item.Listing.Y}|{r.Item.Listing.Item.TypeLine}" : null);
        AskList.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Item, keep));
        var (low, high, right, not, none) = AskCounts(shop);
        var priced = shop.Items.All(i => i.Price is not null);
        AskSub.Text = !priced && shop.PricedCount == 0 ? "not priced yet"
            : string.Join(", ", new[] { WrongWords(low, high), right > 0 ? $"{right} right" : "", not > 0 ? $"{not} not compared" : "", none > 0 ? $"{none} without a price" : "" }.Where(x => x.Length > 0));
        AskEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AskEmpty.Text = !priced ? "The items whose asking price is off are listed here once the tab is priced."
            : none == shop.Items.Count ? "No asking prices were read. The game's copies carried none" + (string.IsNullOrWhiteSpace(_e.Settings.AccountName)
                ? ", and your account name is not set in Settings, so your own listings could not be looked up."
                : _asksRead.Contains(shop) ? ", and none of these items is among your listings on the trade site." : ", and your listings on the trade site were not read.")
            : right == 0 ? "None of these items has a price to hold yours against."
            : "Every asking price here is about what the item goes for.";
        ShowHighlightRow();
    }

    /// <summary>A click on a row finds the item on the grid, as the notable list does (found-ring).</summary>
    void AskList_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        var context = args.OriginalSource switch
        {
            FrameworkElement fe => fe.DataContext,
            FrameworkContentElement fce => fce.DataContext,
            _ => null,
        };
        if (context is not AskRow row) return;
        _stashFound = row.Item;
        DrawTab(row.Tab);
        if (_stashBoxes.TryGetValue(row.Item, out var box)) Dispatcher.BeginInvoke(() => box.BringIntoView(), DispatcherPriority.Loaded);
    }

    // ---------- in the game ----------

    /// <summary>The button on a tab of his shop that is read and priced: how many asking prices are off, and the switch of their marks.</summary>
    BarView ShopBar(TabState s, StashTab shop)
    {
        var (low, high, right, not, none) = AskCounts(shop, s.Known);
        var wrong = low + high;
        var sub = s.Unread > 0 ? "new items, not read"
            : wrong > 0 ? WrongWords(low, high)
            : none == shop.Items.Count ? "the app says why"
            : not > 0 ? $"{right} right, {not} not compared" : $"all {right} checked";
        return new BarView(wrong > 0 ? $"{wrong} wrong price{(wrong == 1 ? "" : "s")}" : none == shop.Items.Count ? "No asking prices" : right == 0 ? "Nothing to compare" : "Prices are right", sub,
            On: _highlightOn && wrong > 0, Again: true);
    }

    /// <summary>The marks on his shop: the items whose asking price is off, ringed in the verdict's colour with the price to ask.</summary>
    List<SlotRing> ShopMarks(KnownPage page) => page.Tab.Items
        .Select(i => (Item: i, Slot: i.Listing.Y * WaystonePage.Columns + i.Listing.X, Mark: AskMark(i))).Where(x => x.Mark is not null && page.Holds(x.Slot))
        .Select(x =>
        {
            var (arrow, ink, to) = x.Mark!.Value;
            var (label, icon) = RingLabel(to);
            return new SlotRing(x.Slot, arrow + label, ink, icon, x.Item.Listing.Item.W, x.Item.Listing.Item.H, ink);
        }).ToList();

    /// <summary>A price as a mark on the game's page says it: "14" beside the currency's picture, "0.3c" for a small one.</summary>
    (string Label, ImageSource? Icon) RingLabel(double ex)
    {
        var (label, icon) = (Short(ex), StashCurrencyIcon(ex));
        if (label is ['0', '.', _, _, ..]) label = Math.Round(double.Parse(label[..^1], CultureInfo.InvariantCulture), 1).ToString("0.0", CultureInfo.InvariantCulture) + label[^1]; // "0.3c", not "0.286c"
        if (icon is not null && !label.StartsWith('<') && _e.FormatUnit(ex) is "divine" or "chaos") label = label.TrimEnd('c', 'd'); // the picture says the currency
        return (label, icon);
    }
}
