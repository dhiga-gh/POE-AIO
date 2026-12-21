using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>
/// His Waystones on the Stash tabs page (round 60). Dillon 12-17 00:42 UTC: "Can you build a Waystone pricer? ... do searches on those to get the baseline
/// price of them to then price check a tab, so you don't have to individually look up the price of each one of them." 00:46: "i cant make my waystone tab
/// public so can we write a script to go and use my mouse to copy them all" / "it would be all on a given page" / "like this one page".
/// "Read my Waystone page" reads the page open in the game (PageHands, WaystonePage), puts it among the tabs and prices it from the groups' searches
/// (WaystonePricer) and, round 61, the Waystones' own numbers (WaystonesExact.cs); the "Waystone prices" card on the right lists the prices while a page is shown.
/// Round 64: the same press reads whichever of his pages is open - Waystones, tablets (Dillon 12-17 06:31 UTC: "whatever one I have open is the one I want you
/// to price check") or a tab of his shop (06:25: "I want the Waystone screen grab kind of thing to also work here"; MainWindow.ShopPage.cs has its asking prices).
/// CLAUDE-CHOICE(one-read-button): one button in the app for the three, named "Read the page open in game"; which one it is, the app sees | IMPLIES: the button he
/// knows as "Read my Waystone page" has another name.
/// </summary>
public partial class MainWindow
{
    const string ReadPageText = "Read the page open in game";

    /// <summary>True while a page is read: the read's own copies are not price checks.</summary>
    bool _readingPage;
    /// <summary>The clipboard's count as the last read left it: the news of that state comes after the read is over.</summary>
    uint _pageReadCount;

    /// <summary>Whether what is on the clipboard now was put there by a read of his Waystone page.</summary>
    bool PageReadCopied() => _readingPage || _pageReadCount != 0 && GameCopy.ClipboardSequence() == _pageReadCount;

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>
    /// "Read the page open in game": the game comes to the front, the open page is found and each slot copied; then the page is a tab here and is priced.
    /// CLAUDE-CHOICE(waystone-page-prices-at-once): a page read to its end is priced straight away - the window naming the searches first when any are
    /// needed, none when every price is at hand | IMPLIES: one press for both; his "load versus check are like two separate things" stays so for the
    /// public tabs, whose check takes a search an item.
    /// CLAUDE-CHOICE(waystone-page-clipboard-back): the text he had on the clipboard is put back after the read | IMPLIES: a picture he had copied is not.
    /// </summary>
    async void ReadPage_Click(object sender, RoutedEventArgs args)
    {
        if (_work != null)
        {
            StopWork("the app's \"Read the page open in game\" button");
            return;
        }
        if (await ReadPageAsync(null) is { } whole) await PricePageAsync(whole);
    }

    /// <summary>In a few words why the last read gave no whole page, for the game's own button (its full words are the note's).</summary>
    string _pageStopWords = "";

    /// <summary>The page open in the game, read and put among the tabs; null when it was not read to its end (the note says why). fromGame: started by the
    /// button on this page in the game (round 61), so the game is in front already and stays there; null: by the app's own button.</summary>
    async Task<StashTab?> ReadPageAsync(PageKind? wanted)
    {
        var fromGame = wanted is not null;
        PageNote(null);
        _pageStopWords = "the app says why";
        if (_e.Stats is null || _e.Names is null)
        {
            PageNote("The app is still starting. Try again in a few seconds.");
            _pageStopWords = "the app is still starting";
            return null;
        }
        if (TestMode) return null; // a check run never touches the game, the mouse or the clipboard
        var game = GameWindow.Find();
        if (game == IntPtr.Zero)
        {
            PageNote("Path of Exile 2 is not open. Open your Waystones, your tablets, your shop or a stash tab in the game, then press the button again.");
            return null;
        }
        if (GameWindow.ProcessElevated(game) == true && !GameWindow.ThisProcessElevated())
        {
            PageNote("The game runs as administrator, so Windows keeps this app's Ctrl+C from it. Start the game without administrator rights, or this app with them.");
            return null;
        }
        (_work, _stopBy) = (new CancellationTokenSource(), null);
        StashBusy(ReadPageButton);
        PriceProgressTitle.Text = "Looking for the open page";
        PriceProgressText.Text = "Move the mouse or press Esc to stop";
        PriceProgress.Maximum = PageLayout.Of(wanted ?? PageKind.Waystones).Slots;
        PriceProgress.Value = 0;
        PriceProgressPanel.Visibility = Visibility.Visible;
        StashTab? whole = null;
        _readingPage = true;
        _pageReadAt = default;
        if (_tabWatcher != null) _tabWatcher.Paused = true; // no looks while the mouse goes over the page; the rings are off so the game shows as it is
        ShowTabOverlay();
        try
        {
            if (!fromGame) SetForegroundWindow(game);
            var found = await PageHands.RunAsync(game, wanted, (slots, all, copied) => Dispatcher.BeginInvoke(() =>
            {
                PriceProgress.Maximum = all;
                PriceProgress.Value = slots;
                PriceProgressTitle.Text = $"Reading the page: {slots} of {all} slots";
                PriceProgressText.Text = $"{copied} copied · move the mouse or press Esc to stop";
                _pageReadAt = (slots, all);
                ShowTabOverlay();
            }), text => WaystonePage.SizeOf(text, _e), _work.Token);
            if (found.ClipboardBefore is { } mine)
                try { System.Windows.Clipboard.SetDataObject(mine, true); }
                catch (Exception ex) when (ex is COMException or ExternalException) { Log.Warn($"Page read: the clipboard's text was not put back ({ex.Message.TrimEnd('.')})."); }
            whole = TakePage(found);
        }
        catch (Exception ex)
        {
            PageNote("Reading the page failed: " + ex.Message);
            Log.Error("stash", "Reading the open page failed: " + ex.Message, ex);
        }
        finally
        {
            _pageReadCount = GameCopy.ClipboardSequence();
            _readingPage = false;
            _work = null;
            PriceProgressPanel.Visibility = Visibility.Collapsed;
            StashIdle();
            if (_tabWatcher != null) _tabWatcher.Paused = false;
            if (!fromGame) ComeForward();
            ShowTabOverlay();
        }
        return whole;
    }

    /// <summary>A read's outcome: the page among the tabs and shown, and in words what went wrong. Returns the page when it was read to its end.</summary>
    StashTab? TakePage(PageHands.Outcome found)
    {
        if (found.Problem is { } problem)
        {
            PageNote(problem);
            _pageStopWords = "the game is not in front";
            Log.Warn("Page read: " + problem);
            return null;
        }
        if (found.Read is not { } read)
        {
            // Round 80: an ordinary tab is read too; a quad tab is not (Dillon 12-19 19:27 UTC: "We don't support quads, but like a regular tab would be good.").
            PageNote(found.Look.Said.EndsWith("black", StringComparison.Ordinal)
                ? "The game's picture could not be read. Set the game's display mode to Windowed Fullscreen, then press the button again."
                : found.Look.Said.EndsWith(WaystonePage.QuadWords, StringComparison.Ordinal)
                ? "This is a quad tab, which is not read, so nothing was copied. Put the items in an ordinary tab, then press the button again."
                : "No page to read was found on the screen, so nothing was copied. Open a page of your Waystones or tablets, a tab of your shop or an ordinary stash tab (not a quad tab), with nothing over it, then press the button again.");
            _pageStopWords = "the page was not found";
            Log.Warn($"No page to read found: {found.Look.Said}");
            return null;
        }
        var page = read.Copies.Count > 0 ? AddPage(read.Copies, found.Look.Kind, out var left) : null;
        var kind = page?.Page ?? found.Look.Kind;
        left = page is null ? read.Copies.Count : read.Copies.Count - page.Items.Count;
        // Round 61: the overlay knows the page again by the tier and page number that were open; they are the tab's own as the watch last saw it when the
        // read's picture did not tell them.
        // Round 64: a tablet page by the kind of tablet picked; a tab of his shop has no number, so it is known again by how it looked (WaystoneTabWatch).
        if (page is not null)
        {
            _tabWatch.Keep(_tabs);
            var (tier, number) = found.Sight is { Tier: > 0, Page: > 0 } sight ? (sight.Tier, sight.Page) : _tabState.Kind == kind ? (_tabState.Tier, _tabState.Page) : (0, 0);
            if (kind is PageKind.Shop or PageKind.Stash && found.Sight is { } shop)
            {
                // Round 82: an ordinary tab is known again as a tab of his shop is, and the watch looks for it where this read found it (stash-tab-first-look-play).
                _tabWatch.AddShop(page, shop);
                if (kind == PageKind.Stash && GameWindow.ClientRectPx(GameWindow.Find()) is { } px) _tabWatcher?.KnowPlace(kind, (int)px.Height, shop.Place);
            }
            else if (tier > 0 && number > 0) _tabWatch.Add(tier, number, page, kind);
            Log.Info($"Waystone overlay: {page.Name} is {(kind switch { PageKind.Shop => "a tab of his shop", PageKind.Stash => found.Sight is null ? "an ordinary tab, not seen well enough for the overlay to know it again" : "an ordinary tab, known again by its slots", _ => $"{(kind == PageKind.Tablets ? "kind" : "tier")} {tier}, page {number} of the game's tab" })} ({found.Sight?.Said ?? "not seen on the read's picture"})");
        }
        _pageStopWords = read.Stop switch
        {
            PageStop.MouseMoved => "the mouse moved",
            PageStop.Escape => "stopped",
            PageStop.GameNotInFront => "the game is not in front",
            PageStop.NothingCopied => "the game gave no copy",
            PageStop.KeysRefused => "Windows took no Ctrl+C",
            _ => page is null ? "the page is empty" : "",
        };
        var stopped = read.Stop switch
        {
            PageStop.MouseMoved => "Stopped, because the mouse moved.",
            PageStop.Escape => "Stopped.",
            PageStop.GameNotInFront => "Stopped, because the game was not in front any more.",
            PageStop.NothingCopied => $"The game gave no copy for the first {PageLayout.Word(kind, 2)}, so the read stopped. Close the chat box if it is open, then press the button again.",
            PageStop.KeysRefused => "Windows did not take the Ctrl+C, so the read stopped.",
            _ => "",
        };
        Log.Info($"Page read: {read.Copies.Count} copied ({left} of them no {PageLayout.Word(kind, 2)}), {read.Missed.Count} slots gave nothing, stop {read.Stop}, {read.Took.TotalSeconds:0.0} s; {found.Look.Said}"
            + (page is { ShopPage: true } ? $"; {page.Items.Count(i => i.Listing.Price is not null)} of {page.Items.Count} copies carry an asking price" : ""));
        var said = new List<string>();
        if (stopped.Length > 0) said.Add(stopped);
        if (read.Stop is PageStop.MouseMoved or PageStop.Escape or PageStop.GameNotInFront && page is not null)
            said.Add($"{page.Items.Count} {PageLayout.Word(kind, page.Items.Count)} {(page.Items.Count == 1 ? "was" : "were")} read: press \"Price check this tab\" for those, or the button to read the page again.");
        if (read.Stop == PageStop.None && page is null) said.Add("The page is empty.");
        if (read.Stop == PageStop.None && read.Missed.Count > 0)
            said.Add($"{read.Missed.Count} slot{(read.Missed.Count == 1 ? "" : "s")} gave no copy ({string.Join(", ", read.Missed.Take(6).Select(m => $"column {m.Column + 1} row {m.Row + 1}"))}{(read.Missed.Count > 6 ? " ..." : "")}).");
        if (left > 0) said.Add($"{left} item{(left == 1 ? $" is no {PageLayout.Word(kind, 1)} and was" : $"s are no {PageLayout.Word(kind, 2)} and were")} left out.");
        PageNote(said.Count > 0 ? string.Join(" ", said) : null);
        return read.Stop == PageStop.None ? page : null;
    }

    /// <summary>The copies as a tab among the tabs, shown; null when none belongs there. seen: the page they were copied from, as it looked.</summary>
    StashTab? AddPage(IReadOnlyList<PageCopy> copies, PageKind seen, out int left)
    {
        (var read, left) = WaystonePage.ToTab(copies, _e, WaystonePage.KindOf(copies, seen));
        if (read.Items.Count == 0) return null;
        (_tabs, var page) = WaystonePage.Put(_tabs, read);
        _stashFound = null;
        _waystoneGroup = null;
        ShowTabs();
        TabList.SelectedItem = (TabList.ItemsSource as IEnumerable<TabRow>)?.FirstOrDefault(r => ReferenceEquals(r.Tab, page));
        StatusText.Text = $"Read {page.Items.Count} {PageLayout.Word(page.Page, page.Items.Count)} from the page open in the game.";
        return page;
    }

    /// <summary>The note shown is a pricing run's error: a run that gets through takes it away.</summary>
    bool _pageNoteIsRun;

    /// <summary>The line under the buttons that says why a page was not read, or not all of it, or why its pricing stopped; null hides it.</summary>
    void PageNote(string? text, bool ofRun = false)
    {
        _pageNoteIsRun = text is not null && ofRun;
        PageNoteText.Text = text ?? "";
        PageNoteBox.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is not null) StatusText.Text = text;
    }

    // ---------- the "Waystone prices" card ----------

    /// <summary>The group clicked on the card: its Waystones are ringed on the page.</summary>
    WaystoneGroup? _waystoneGroup;

    /// <summary>Round 73: a Waystone is on the card's line of the price table's search it is priced under (WaystonePricer.CellOf).</summary>
    bool InGroup(PricedItem item, WaystoneGroup group) => WaystoneStats.Of(item.Listing.Item) is { } s && _e.Waystones.CellOf(s) == group;

    /// <summary>A line of the card: a group's three steps, its price, how many of the page are in it. How: its search in words (the tooltip).</summary>
    sealed class WaystoneLine
    {
        public required WaystoneGroup Group { get; init; }
        public required string Rarity { get; init; }
        public required string Effectiveness { get; init; }
        public required string ItemRarity { get; init; }
        public required string Pack { get; init; }
        public required Brush PackInk { get; init; }
        public required Brush RarityInk { get; init; }
        public required Brush EffectivenessInk { get; init; }
        public required Brush ItemRarityInk { get; init; }
        public required string Price { get; init; }
        public required Brush PriceInk { get; init; }
        public ImageSource? PriceIcon { get; init; }
        public required string Here { get; init; }
        public required Brush HereInk { get; init; }
        public required string How { get; init; }
        public override string ToString() => $"{Group.Words}: {Price}, {Here} on this page";
    }

    /// <summary>
    /// The card, for the page shown: every group on it and his Monster Rarity steps alone ("30 and above ... that's like one search. And then anything
    /// that's 40 and above, 50 and above, 60 and above"), the dearest first. Hidden while no Waystone page is shown.
    /// CLAUDE-CHOICE(waystone-card-own-prices): a line with Waystones on the page shows what those go for by their own numbers ("33 - 60 chaos"), a line with
    /// none here what its search gave | IMPLIES: the step's own price is then in the line's tooltip.
    /// </summary>
    void ShowWaystoneCard(StashTab? tab)
    {
        var page = tab is { WaystonePage: true } ? tab : null;
        WaystoneCard.Visibility = page is null ? Visibility.Collapsed : Visibility.Visible;
        ShowAskCard(tab); // round 64: the same place, for his shop
        WaystoneCardRow.Height = tab is { WaystonePage: true } or { ShopPage: true } ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        NotableCardRow.Height = tab is { ShopPage: true } ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        if (page is null)
        {
            WaystoneList.ItemsSource = null;
            return;
        }
        var stats = page.Items.Select(i => WaystoneStats.Of(i.Listing.Item)).OfType<WaystoneStats>().ToList();
        var here = stats.GroupBy(_e.Waystones.CellOf).ToDictionary(g => g.Key, g => g.Count()); // round 73: by the price table's search each is under
        var own = page.Items.Select(i => (Stats: WaystoneStats.Of(i.Listing.Item), i.Price?.Ex)).Where(x => x is { Stats: not null, Ex: not null })
            .GroupBy(x => _e.Waystones.CellOf(x.Stats!)).ToDictionary(g => g.Key, g => (Low: g.Min(x => x.Ex!.Value), High: g.Max(x => x.Ex!.Value)));
        var groups = WaystonePricer.GroupsFor(stats).Where(g => g.Numbers > 0 || here.ContainsKey(g))
            .Select(g => (Group: g, Price: _e.Waystones.Price(g), Here: here.GetValueOrDefault(g), Own: own.TryGetValue(g, out var o) ? o : ((double Low, double High)?)null))
            .OrderByDescending(x => x.Own?.High ?? x.Price?.Ex ?? -1).ThenByDescending(x => x.Here).ThenByDescending(x => x.Group.MonsterRarity).ToList();
        var (ink, faint) = (StashRes("OnSurface"), StashRes("OnSurfaceFaint"));
        string Step(int step) => step > 0 ? $"{step}+" : "-";
        Brush StepInk(int step) => step > 0 ? ink : faint;
        var lines = groups.Select(x => new WaystoneLine
        {
            Group = x.Group,
            Rarity = Step(x.Group.MonsterRarity), RarityInk = StepInk(x.Group.MonsterRarity),
            Effectiveness = Step(x.Group.Effectiveness), EffectivenessInk = StepInk(x.Group.Effectiveness),
            ItemRarity = Step(x.Group.ItemRarity), ItemRarityInk = StepInk(x.Group.ItemRarity),
            Pack = Step(x.Group.PackSize), PackInk = StepInk(x.Group.PackSize),
            Price = x.Own is { } mine ? PriceRange(mine.Low, mine.High)
                : x.Price is null ? "not searched" : x.Price.Ex is { } ex ? (x.Price.From != x.Group && x.Price.Above is null ? "at least " : "") + _e.Format(ex) : "none listed",
            PriceInk = (x.Own?.High ?? x.Price?.Ex) is { } e1 ? PriceBrush(e1) : StashRes("OnSurfaceMuted"),
            PriceIcon = (x.Own?.High ?? x.Price?.Ex) is { } e2 ? StashCurrencyIcon(e2) : null,
            Here = x.Here > 0 ? x.Here.ToString(CultureInfo.InvariantCulture) : "-", HereInk = x.Here > 0 ? ink : faint,
            How = $"Tier {x.Group.Tier} and up, {x.Group.Words}" + (x.Price is null ? ": not searched yet" : ": " + _e.Waystones.Result(x.Price).Detail)
                + (x.Own is { } o1 ? $"\nYours, each by its own numbers from the price table: {PriceRange(o1.Low, o1.High)}" : "")
                + (x.Here > 0 ? $"\n{x.Here} on this page: click to ring {(x.Here == 1 ? "it" : "them")}" : "\nNone on this page"),
        }).ToList();
        WaystoneList.ItemsSource = lines;
        Theme.Motion.RiseNew(WaystoneList, "waystone groups", x => ((WaystoneLine)x).Group); // T166: a group not shown before rises in; a redraw moves nothing
        WaystoneList.SelectedItem = _waystoneGroup is { } ringed ? lines.FirstOrDefault(l => l.Group == ringed) : null;
        var times = groups.Select(x => x.Price?.FromSearch.AtUtc.ToLocalTime()).OfType<DateTime>().ToList();
        WaystoneSub.Text = times.Count == 0 ? "not searched yet"
            : $"searched {times.Min():HH:mm}{(times.Max() - times.Min() > TimeSpan.FromMinutes(1) ? $" to {times.Max():HH:mm}" : "")}, used for {WaystonePricer.FreshFor.TotalHours:0} hours";
        WaystoneAgainButton.IsEnabled = _work == null && times.Count > 0;
        ShowHighlightRow();
    }

    /// <summary>"33 chaos", or "33 - 60 chaos" when the two read differently.</summary>
    string PriceRange(double low, double high)
    {
        var (a, b) = (_e.Format(low), _e.Format(high));
        if (a == b) return b;
        var unit = b[(b.IndexOf(' ') + 1)..];
        return a.EndsWith(" " + unit, StringComparison.Ordinal) ? $"{a[..^(unit.Length + 1)]} - {b}" : $"{a} - {b}";
    }

    /// <summary>A priced page in the log, a line a Waystone: where it is, its numbers, its price, its step's and how it was found. Dillon 12-17 02:2x UTC
    /// looked for his Waystones there: "It should be in the AIO log, so take a look at it." Round 64: the same for tablets, and for his shop what he asks.</summary>
    void LogPage(StashTab page)
    {
        foreach (var i in page.Items.OrderByDescending(i => i.Price?.Ex ?? -1))
        {
            var it = i.Listing.Item;
            var at = $"column {i.Listing.X + 1} row {i.Listing.Y + 1}";
            if (page.ShopPage)
            {
                var asking = AskingPrices.Of(i, _e);
                Log.Detail($"{page.Name}, {at}: {it.DisplayName}: {asking.Said} ({asking.Verdict}) - {i.Price?.Kind}: {i.Price?.Detail}");
                continue;
            }
            if (TabletStats.IsTablet(it))
            {
                Log.Detail($"Tablet of {page.Name}, {at}: {it.Rarity} {it.DisplayName}, {TabletStats.UsesOf(it)} of {TabletStats.FullUses(it)} uses, {string.Join("; ", it.Mods.Where(m => TabletStats.UsesIn(m.Text) is null).Select(m => m.Text))}: "
                    + $"{_e.Format(i.Price?.Ex)}{(i.Price is { AtLeast: true } ? " or more" : "")} - {i.Price?.Detail}");
                continue;
            }
            if (WaystoneStats.Of(i.Listing.Item) is not { } s) continue;
            var step = _e.Waystones.CellOf(s); // round 73: the price table's search it is under
            Log.Detail($"Waystone of {page.Name}, column {i.Listing.X + 1} row {i.Listing.Y + 1}: tier {s.Tier}, Monster Rarity {s.MonsterRarity}, Effectiveness {s.Effectiveness}, "
                + $"Item Rarity {s.ItemRarity}, Pack Size {s.PackSize}: {_e.Format(i.Price?.Ex)} ({step.Words}: {_e.Format(_e.Waystones.Price(step)?.Ex)}) - {i.Price?.Detail}");
        }
    }

    /// <summary>A click on a line rings its Waystones on the page; a second click, or a line with none here, takes the rings off.</summary>
    void WaystoneList_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not WaystoneLine line) return;
        _waystoneGroup = _waystoneGroup == line.Group || line.Here == "-" ? null : line.Group;
        if (_waystoneGroup is not null && _bracketOn)
        {
            _bracketOn = false; // round 94: the line takes over from a lit bracket (stash-bracket-lit-every-page)
            ShowBracketSub();
        }
        if (TabList.SelectedItem is TabRow shown) DrawTab(shown.Tab);
        ShowHighlightRow();
        ShowTabOverlay(); // the game's own page rings the same ones
    }

    /// <summary>About how long this many searches take from now: when the trade site's limits let the last one out (each rule's count and period), at least
    /// two seconds each.</summary>
    double WaystoneSeconds(int searches, int? fetches = null)
    {
        double Out(string policy, int searches)
        {
            _e.Guard.RoomAt(policy, 1, 0); // makes the guard keep the policy, as GuardRules does
            var rules = _e.Guard.Status().FirstOrDefault(p => p.Policy == policy)?.Rules ?? [];
            return rules.Select(r => Math.Floor((r.Used + searches - 1) / (double)Math.Max(1, r.Allowed)) * r.PeriodSec).DefaultIfEmpty(0).Max();
        }
        return searches <= 0 ? 0 : Math.Max(searches * 2, Math.Max(Out(Policies.Search, searches), Out(Policies.Fetch, fetches ?? searches)));
    }

    /// <summary>What a price list searches, in words for the window before it: "Monster Rarity 30+, 40+, 50+ ... on their own, and the 17 combinations on the page".</summary>
    static string WaystoneWords(IReadOnlyList<WaystoneGroup> groups)
    {
        var alone = groups.Where(g => g.MonsterRarity > 0 && g.Numbers == 1).Select(g => g.MonsterRarity).Distinct().Order().ToList();
        var others = groups.Count(g => g.Numbers > 0 && !(g.MonsterRarity > 0 && g.Numbers == 1));
        // Round 73: the price table's searches just under your Waystones (WaystonePricer.CellsUnder), the Pack Size among them.
        return string.Join(", and ", new[]
        {
            alone.Count > 0 ? $"Monster Rarity {string.Join(", ", alone.Select(s => $"{s}+"))} on their own" : "",
            others > 0 ? $"the {others} search{(others == 1 ? "" : "es")} of the price table just under your Waystones (Monster Rarity, Effectiveness, Item Rarity and Pack Size, alone and together)" : "",
        }.Where(x => x.Length > 0)) is { Length: > 0 } words ? words : "the Waystones with no number asked";
    }

    /// <summary>
    /// The Waystones' price list searched, with the progress section: "Searching the Waystone prices: 5 of 23"; the card fills as the answers come. Then
    /// (round 61) the Waystones by their own numbers, the dearest first: "Your Waystones by their own numbers: 12 of 83"; each gets its price as it is found.
    /// Round 73: that second part searches nothing - each is priced from the price table (WaystonesTable.cs): "Pricing your Waystones from the table: 12 of 83".
    /// CLAUDE-CHOICE(waystone-stop-keeps): after a Stop or an error the Waystones whose price is already known get it, the rest stay unpriced | IMPLIES: the
    /// next press searches only what is missing.
    /// </summary>
    async Task SearchWaystonePricesAsync(IReadOnlyList<StashTab> tabs, StashPlan plan, string? tabName, CancellationToken ct)
    {
        var done = 0;
        var exactDone = 0;
        var from = DateTime.UtcNow;
        DateTime? since = plan.FreshWaystones ? from : null;
        IReadOnlyList<WaystoneStats> exact = plan.Exact;
        var paceLine = StashSearchLimits().PaceLine;
        var drawn = DateTime.MinValue;
        var mine = tabs.SelectMany(t => t.Items).Where(i => _e.Waystones.Prices(i.Listing.Item, PriceOptions.Default)).ToLookup(i => WaystoneStats.Of(i.Listing.Item)!);
        void Draw()
        {
            var onSteps = done < plan.Groups.Count;
            var left = !onSteps ? exact.Skip(exactDone).Count(s => _e.Waystones.Settled(s, since) is null)
                : (plan.FreshWaystones ? plan.Groups.Count - done : _e.Waystones.SearchesAtMost(plan.Groups.Skip(done))) + plan.ExactSearches;
            PriceProgress.Value = done + exactDone;
            _pricesAt = (done + exactDone, plan.Groups.Count + exact.Count);
            ShowTabOverlay();
            PriceProgressTitle.Text = onSteps ? $"Searching the Waystone prices: {done} of {plan.Groups.Count}" : $"Pricing your Waystones from the table: {exactDone} of {exact.Count}";
            PriceProgressText.Text = $"{(left <= 0 ? "nearly done" : WaystoneSeconds(left) is var s && s < 60 ? "under a minute left" : $"about {Math.Ceiling(s / 60):0} min left")} · {paceLine}";
        }
        PriceProgress.Maximum = plan.Groups.Count + exact.Count;
        Draw();
        try
        {
            await _e.Waystones.PrepareAsync(plan.Groups, new Progress<WaystonePrice>(_ =>
            {
                if (done >= plan.Groups.Count) return;
                done++;
                if (_work is null) return; // the run is over: its last words stand
                Draw();
                ShowWaystoneCard((TabList.SelectedItem as TabRow)?.Tab);
            }), ct, plan.FreshWaystones);
            done = plan.Groups.Count; // the last answers' news may come after this
            exact = _e.Waystones.ExactFor(plan.Exact); // the dearest first, now the steps' prices are known
            Draw();
            await _e.Waystones.PrepareExactAsync(exact, new Progress<(WaystoneStats Stats, WaystonePrice Price)>(x =>
            {
                if (_work is null || exactDone >= exact.Count) return;
                exactDone++;
                // Round 76: his tracer - a line a Waystone, with the table's price alone when it had a search of its own (WaystoneTrace).
                var table = x.Price.Search is { } own && own.Group == WaystonePricer.Wanted(x.Stats) ? _e.Waystones.Settled(x.Stats, since, tableOnly: true, withoutOwn: true) : null;
                foreach (var item in mine.Where(g => WaystonePricer.Exact(g.Key) == WaystonePricer.Exact(x.Stats)).SelectMany(g => g))
                {
                    SetStashPrice(item, _e.Waystones.Result(x.Price));
                    WaystoneTrace.Write(_e, item.Listing.Item, x.Stats, x.Price, table);
                }
                if (DateTime.UtcNow - drawn < TimeSpan.FromMilliseconds(400) && exactDone < exact.Count) return; // most need no search: many come at once
                drawn = DateTime.UtcNow;
                Draw();
                ShowTabs(keepSelection: true);
            }), ct, since);
        }
        catch
        {
            foreach (var item in mine.SelectMany(g => g).Where(i => i.Price is null))
                if (_e.Waystones.Settled(WaystoneStats.Of(item.Listing.Item)!) is { } known) SetStashPrice(item, _e.Waystones.Result(known));
            throw;
        }
    }

    CancellationTokenSource? _waystoneTable, _tabletTable;
    bool _tablesStopOnClose;

    /// <summary>
    /// Round 99: the two background table builds as their Settings switches say (Settings.WaystoneTableInBackground, TabletTableInBackground; his 12-21 18:54
    /// UTC "can we add in the settings like a place to toggle the auto tablet, like table build and the waystone table build?") - at the start and after
    /// Save: a build switched off is stopped at once, one switched on is started (its first search a minute after, as at the start). Never in a check run
    /// or a snapshot.
    /// </summary>
    void ApplyBackgroundTables()
    {
        if (TestMode || SnapshotPath != null) return;
        if (!_tablesStopOnClose)
        {
            _tablesStopOnClose = true;
            Closed += (_, _) => { _waystoneTable?.Cancel(); _tabletTable?.Cancel(); };
        }
        _waystoneTable = SwitchTable(_waystoneTable, _e.Settings.WaystoneTableInBackground, "Waystone", StartWaystoneTable);
        _tabletTable = SwitchTable(_tabletTable, _e.Settings.TabletTableInBackground, "tablet", StartTabletTable);
    }

    static CancellationTokenSource? SwitchTable(CancellationTokenSource? running, bool on, string what, Action<CancellationToken> start)
    {
        if (on == running is not null) return running;
        if (!on)
        {
            running!.Cancel();
            Log.Info($"The {what} table's background build: stopped (switched off in Settings).");
            return null;
        }
        var cts = new CancellationTokenSource();
        start(cts.Token);
        Log.Info($"The {what} table's background build: on (its first search in a minute).");
        return cts;
    }

    /// <summary>Round 76: the Waystone table filled in the background while the app is open (WaystonePricer.RunBackgroundAsync, WaystonesBackground.cs) -
    /// the cells of the Waystone pages read first. Never in a check run (StartAsync); round 99: only while its Settings switch is on.</summary>
    void StartWaystoneTable(CancellationToken ct)
    {
        IReadOnlyList<WaystoneStats> Pages()
        {
            try { return Dispatcher.Invoke(() => _tabs.Where(t => t.WaystonePage).SelectMany(t => t.Items).Select(i => WaystoneStats.Of(i.Listing.Item)).OfType<WaystoneStats>().ToList()); }
            catch (Exception) { return []; } // the window closing
        }
        _ = Task.Run(() => _e.Waystones.RunBackgroundAsync(Pages, ct));
    }

    /// <summary>Round 80: the tablet table's cells that his tabs use, searched again in the background over 12 hours (TabletPricer.RunBackgroundAsync,
    /// TabletsTable.cs) - the tablets of every tab open in the app, his shop's left out. Never in a check run; round 99: only while its Settings switch is on.</summary>
    void StartTabletTable(CancellationToken ct)
    {
        IReadOnlyList<TradeItem> Tablets()
        {
            try
            {
                return Dispatcher.Invoke(() => _tabs.Where(t => !t.ShopPage).SelectMany(t => t.Items).Select(i => i.Listing.Item)
                    .Where(i => _e.Tablets.Prices(i, PriceOptions.Default)).ToList());
            }
            catch (Exception) { return []; } // the window closing
        }
        _ = Task.Run(() => _e.Tablets.RunBackgroundAsync(Tablets, ct));
    }

    /// <summary>"Search again": every price on the card searched anew, after the window naming the searches.</summary>
    async void WaystoneAgain_Click(object sender, RoutedEventArgs args)
    {
        if (_work == null && TabList.SelectedItem is TabRow { Tab: { WaystonePage: true } page }) await RunStashPricingAsync([page], page.Name, freshWaystones: true);
    }

    /// <summary>Check runs only (TestMode, POE2PT_WAYSTONE_PAGE=file.json): a made-up page of copies ([{"column", "row", "text"}]) taken as a read's, and
    /// priced from the saved prices alone (WaystonePricer.Price) - the game, the mouse, the clipboard and the trade site are not touched.
    /// POE2PT_WAYSTONE_RING=n rings the card's n-th line; POE2PT_WAYSTONE_NOTE shows the note of a page not found; POE2PT_WAYSTONE_CONFIRM the window.</summary>
    void WaystonePageCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_PAGE") is not { Length: > 0 } file) return;
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        var copies = doc.RootElement.EnumerateArray().Select(x => new PageCopy(x.GetProperty("column").GetInt32(), x.GetProperty("row").GetInt32(), x.GetProperty("text").GetString() ?? "")).ToList();
        // Round 64: POE2PT_PAGE_KIND=Tablets or Shop; a copy's "ex" (with "undercut", "atLeast") is then the price it gets, made up.
        var kind = Enum.TryParse<PageKind>(Environment.GetEnvironmentVariable("POE2PT_PAGE_KIND"), out var named) ? named : PageKind.Waystones;
        if (AddPage(copies, kind, out var left) is not { } page) { Log.Warn("WAYSTONE PAGE CHECK: nothing of that page in the file"); return; }
        var plan = MakeStashPlan([page]);
        Log.Info($"WAYSTONE PAGE CHECK: {page.Name} ({page.Page}), {page.Items.Count} {PageLayout.Word(page.Page, 2)} ({left} other), {plan.Groups.Count} groups, at most {plan.GroupSearches} searches, {plan.TabletSearches} for tablets, {plan.Searches} in the window");
        if (Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_CONFIRM") is { Length: > 0 })
        {
            var fresh = MakeStashPlan([page], freshWaystones: true);
            Dispatcher.BeginInvoke(() => ConfirmStashPricing([page], page.Name, fresh), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            return;
        }
        // POE2PT_WAYSTONE_RUN: the page priced as the button's read prices it after his go - with the network shut off, the run's end on an error; with it
        // open, real searches for the groups not at hand.
        if (Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_RUN") is { Length: > 0 })
        {
            Dispatcher.BeginInvoke(async () =>
            {
                await RunStashPricingAsync([page], page.Name, saidGo: true);
                Log.Info($"WAYSTONE PAGE CHECK RUN: {page.PricedCount} of {page.Items.Count} priced, {_e.Format(page.TotalEx)}; status: {StatusText.Text}");
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            return;
        }
        foreach (var x in doc.RootElement.EnumerateArray())
        {
            double? Of(string name) => x.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : null;
            if (Of("ex") is { } worth && page.Items.FirstOrDefault(i => i.Listing.X == x.GetProperty("column").GetInt32() && i.Listing.Y == x.GetProperty("row").GetInt32()) is { } made)
                SetStashPrice(made, new PriceResult(kind == PageKind.Tablets ? "tablet" : "similar", worth, 12, "made up for the check") { Undercut = Of("undercut"), AtLeast = x.TryGetProperty("atLeast", out _) });
        }
        foreach (var item in page.Items.Where(i => i.Price is null && TabletStats.IsSpent(i.Listing.Item)))
            SetStashPrice(item, new PriceResult("not-full", null, 0, $"{TabletStats.SpentWords(item.Listing.Item)} left: only full tablets are priced"));
        foreach (var item in page.Items)
        {
            if (item.Price is not null || WaystoneStats.Of(item.Listing.Item) is not { } stats) continue;
            if ((_e.Waystones.Settled(stats, DateTime.UtcNow.AddDays(-30)) ?? _e.Waystones.Price(WaystoneGroup.Of(stats))) is not { } price) continue;
            SetStashPrice(item, _e.Waystones.Result(price));
        }
        ShowTabs(keepSelection: true);
        LogPage(page);
        WaystoneOverlayCheck(page); // with POE2PT_TAB_OVERLAY set (Overlay/MainWindow.WaystoneOverlayCheck.cs)
        if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_RING"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            && WaystoneList.ItemsSource is List<WaystoneLine> lines && n >= 1 && n <= lines.Count)
        {
            _waystoneGroup = lines[n - 1].Group;
            DrawTab(page);
        }
        if (Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_NOTE") is { Length: > 0 })
            TakePage(new PageHands.Outcome(PageFound.NotLooked with { Said = "a check run's look" }, null, null, null));
        Log.Info($"WAYSTONE PAGE CHECK: {page.PricedCount} priced, {_e.Format(page.TotalEx)}; {string.Join(" / ", (WaystoneList.ItemsSource as List<WaystoneLine> ?? []).Take(40))}");
        if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_WAYSTONE_HOVER"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(1500);
                UpdateLayout();
                ShowStashHoverForCheck(page.Items[Math.Clamp(h, 1, page.Items.Count) - 1]);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}
