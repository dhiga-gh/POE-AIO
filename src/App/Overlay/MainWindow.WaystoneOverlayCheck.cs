using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>
/// Check runs only (TestMode, POE2PT_TAB_OVERLAY=picture.gray|width|height|gameHeight|scale|out folder), after WaystonePageCheck's made-up page: the overlay on
/// the game's Waystones tab drawn over a saved picture of it, in each of its states, and the look at the tab made again on the picture with the overlay on it.
/// Round 64: the same for the Tablets page and his shop, by the made-up page's kind.
/// Round 65: POE2PT_TAB_HOVER=picture.gray, the same picture with an item's own box over it: the marks and the button as they are then, and the look again.
/// No overlay window is shown, and the screen, the game and the mouse are not touched.
/// </summary>
public partial class MainWindow
{
    async void WaystoneOverlayCheck(StashTab page)
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_TAB_OVERLAY")?.Split('|') is not [var file, var w0, var h0, var g0, var s0, var folder]) return;
        double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var picture = new GrayImage(File.ReadAllBytes(file), (int)Number(w0), (int)Number(h0)).Scaled(Number(s0));
        var gameHeight = (int)Math.Round(Number(g0) * Number(s0));
        Directory.CreateDirectory(folder);
        foreach (var i in page.Items.Where(i => i.Price?.Ex is not null)) StashCurrencyIcon(i.Price!.Ex!.Value);
        await Task.Delay(4000); // the currencies' pictures
        var found = PageFinder.Find(new GrayImage(picture.Pixels, picture.Width, picture.Height), gameHeight, page.Page);
        if (found.Sight is not { } bare) { Log.Warn($"WAYSTONE OVERLAY CHECK FAIL: the page is not on the picture ({found.Said})"); return; }
        var layout = PageLayout.Of(bare.Kind);
        var place = bare.Place;
        Log.Info($"WAYSTONE OVERLAY CHECK {(bare.Kind == page.Page ? "ok" : "FAIL")}: the picture: {bare.Kind}, {bare.Said}");

        (GrayImage Seen, BitmapSource Shown) Drawn(TabState state, BarView? bar, List<SlotRing> rings, GrayImage? on = null)
        {
            on ??= picture;
            var game = new Rect(0, 0, gameHeight * 16 / 9.0, gameHeight);
            var all = new Canvas { Width = picture.Width, Height = picture.Height };
            TextElement.SetFontFamily(all, (FontFamily)FindResource("AppFont"));
            all.Children.Add(new Image { Source = BitmapSource.Create(on.Width, on.Height, 96, 96, PixelFormats.Gray8, null, on.Pixels, on.Width), Width = picture.Width, Height = picture.Height });
            void Put(Window window)
            {
                var content = (FrameworkElement)window.Content;
                window.Content = null;
                content.Resources.MergedDictionaries.Add(window.Resources);
                Canvas.SetLeft(content, Math.Round(window.Left));
                Canvas.SetTop(content, Math.Round(window.Top));
                all.Children.Add(content);
            }
            if (rings.Count > 0)
            {
                var ringWindow = new WaystoneRings();
                ringWindow.Show(rings);
                ringWindow.PlaceOver(game, gameHeight, state.Sight!.Place, layout);
                ringWindow.InSight(state);
                Put(ringWindow);
            }
            if (bar is not null)
            {
                var barWindow = new WaystoneBar();
                barWindow.Show(bar);
                barWindow.Dim(!state.Sight!.ButtonFree, !state.Sight.StepFree && layout.Step is not null);
                barWindow.PlaceOver(game, state.Sight!.Place, layout);
                Put(barWindow);
            }
            all.Measure(new Size(picture.Width, picture.Height));
            all.Arrange(new Rect(0, 0, picture.Width, picture.Height));
            all.UpdateLayout();
            var shot = new RenderTargetBitmap(picture.Width, picture.Height, 96, 96, PixelFormats.Pbgra32);
            shot.Render(all);
            var gray = new FormatConvertedBitmap(shot, PixelFormats.Bgr32, null, 0);
            var raw = new byte[picture.Width * picture.Height * 4];
            gray.CopyPixels(raw, picture.Width * 4, 0);
            var seen = new byte[picture.Width * picture.Height];
            for (int i = 0, o = 0; i < seen.Length; i++, o += 4) seen[i] = (byte)((raw[o] * 29 + raw[o + 1] * 150 + raw[o + 2] * 77) >> 8); // as ScreenGrab
            return (new GrayImage(seen, picture.Width, picture.Height), shot);
        }
        void State(string name, BarView bar, List<SlotRing> rings, TabState? state = null)
        {
            state ??= _tabState;
            var (seen, shown) = Drawn(state, bar, rings);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(shown));
            using (var f = File.Create(Path.Combine(folder, name + ".png"))) encoder.Save(f);
            var again = WaystoneTabEye.Look(seen, 0, 0, TabPlace.InGame with { X = place.X, Y = place.Y, Pitch = place.Pitch }, gameHeight, layout);
            var same = again is not null && again.Tier == bare.Tier && again.Page == bare.Page && again.ButtonFree && (again.StepFree || layout.Step is null) && again.Slots.SequenceEqual(bare.Slots);
            Log.Info($"WAYSTONE OVERLAY CHECK {(same ? "ok" : "FAIL")} {name}: \"{bar.Title}\" / \"{bar.Sub}\"{(bar.Step is { } st ? $", step \"{st.Title}\" / \"{st.Sub}\"" : "")}, {rings.Count} rings; the look again: {again?.Said ?? "not there"}");
        }

        var shop = page.ShopPage;
        _tabState = _tabWatch.See(bare);
        State("1_not_read", MakeBar(_tabState), []);
        _readingPage = true;
        _pageReadAt = shop ? (34, 144) : (34, 96);
        State("2_reading", MakeBar(_tabState), []);
        _readingPage = false;
        if (shop) _tabWatch.AddShop(page, bare);
        else _tabWatch.Add(bare.Tier, bare.Page, page, page.Page);
        _tabState = _tabWatch.See(bare);
        if (_tabState.Known is null) { Log.Warn("WAYSTONE OVERLAY CHECK FAIL: the page read is not known again"); return; }
        var prices = page.Items.Select(i => i.Price).ToList();
        foreach (var i in page.Items) i.Price = null;
        State("3_prices_to_get", MakeBar(_tabState), []);
        _waystoneRun = true;
        _pricesAt = shop ? (12, page.Items.Count) : page.TabletPage ? (3, page.Items.Count) : (104, 115);
        State("4_pricing", MakeBar(_tabState), []);
        // Round 68d: the run held by the trade site's limits says so, and a stopped run says it stopped.
        _checkWait = TimeSpan.FromSeconds(24.2);
        State("4b_trade_wait", MakeBar(_tabState), []);
        _checkWait = null;
        _waystoneRun = false;
        BarNote("Stopped", $"22 of {page.Items.Count} priced");
        State("4c_stopped", MakeBar(_tabState), []);
        _barNote = null;
        foreach (var (item, price) in page.Items.Zip(prices)) item.Price = price;
        State("5_off", MakeBar(_tabState), []);
        _highlightOn = true;
        State("6_on", MakeBar(_tabState), RingsOf(_tabState.Known!));
        if (shop)
        {
            // His asking prices put right: the button says so, and no mark is left.
            var asks = page.Items.Select(i => i.Listing).ToList();
            foreach (var i in page.Items)
                if (i.Price?.Ex is { } ex) i.Listing = new Net.Listing { Id = i.Listing.Id, StashName = i.Listing.StashName, X = i.Listing.X, Y = i.Listing.Y, Item = i.Listing.Item, Price = new Net.Price(ex, "exalted", "~b/o") };
            State("7_all_right", MakeBar(_tabState), RingsOf(_tabState.Known!));
            foreach (var i in page.Items) i.Listing = new Net.Listing { Id = i.Listing.Id, StashName = i.Listing.StashName, X = i.Listing.X, Y = i.Listing.Y, Item = i.Listing.Item };
            _asksRead.Add(page);
            State("8_no_asking_prices", MakeBar(_tabState), RingsOf(_tabState.Known!));
            foreach (var (i, was) in page.Items.Zip(asks)) i.Listing = was;
        }
        else
        {
            StepHighlight(page.TabletPage ? 1 : -1);
            StepHighlight(page.TabletPage ? 1 : -1);
            State("7_two_steps_on", MakeBar(_tabState), RingsOf(_tabState.Known!));
        }
        if (WaystoneList.ItemsSource is List<WaystoneLine> lines && lines.FirstOrDefault(l => l.Here is not "-" and not "1") is { } line)
        {
            _waystoneGroup = line.Group;
            State("8_picked_in_the_app", MakeBar(_tabState), RingsOf(_tabState.Known!));
            StepHighlight(1); // its x
            Log.Info($"WAYSTONE OVERLAY CHECK {(_waystoneGroup is null ? "ok" : "FAIL")} the x takes the picked line off");
        }
        if (!shop)
        {
            while (StepsOf(page).At > 0) StepHighlight(-1);
            var all = RingsOf(_tabState.Known!).Count;
            State("9_all", MakeBar(_tabState), RingsOf(_tabState.Known!));
            // Round 88 (T161 = A): with his notable price above most of the page, a Waystone or tablet page still starts with every priced one ringed, and an
            // ordinary tab starts at his notable price. The check copy has no divine rate, so its 1 divine counts as 1 exalt, under every price here: the
            // notable price is set to the page's dearest price for this line alone, and put back.
            _highlightFrom.Clear();
            if (HighlightSteps.Of(page, _e.ThresholdEx) is { Count: > 1 } priced)
            {
                var was = _e.Settings.NotableThreshold;
                _e.Settings.NotableThreshold = new() { Value = priced[^1], Currency = "exalted" };
                var (steps, at) = StepsOf(page);
                var ringed = RingsOf(_tabState.Known!).Count;
                var want = page.WaystonePage || page.TabletPage ? 0 : HighlightSteps.Start(steps, priced[^1]);
                SayOverlay(_tabState, bare, MakeBar(_tabState), ringed);
                Log.Info($"WAYSTONE OVERLAY CHECK {(at == want && (want > 0 || ringed == all) ? "ok" : "FAIL")} the start with his notable price at the page's dearest " +
                    $"({_e.Format(priced[^1])}): step {at} of {steps.Count} (expected {want}), {ringed} rings of the {all} priced; his log: {_overlaySaid}");
                _e.Settings.NotableThreshold = was;
                _overlaySaid = null;
            }
        }
        _highlightFrom.Clear();
        // Two taken out, one new, and an item's box over the middle.
        var slots = bare.Slots.ToArray();
        var had = Enumerable.Range(0, slots.Length).Where(_tabState.Known!.Holds).ToList();
        var free = Enumerable.Range(0, slots.Length).First(i => slots[i] == SlotSeen.Empty && !_tabState.Known!.Holds(i));
        (slots[had[0]], slots[had[1]], slots[free]) = (SlotSeen.Empty, SlotSeen.Empty, SlotSeen.Filled);
        var covered = had[^1];
        var means = bare.Means.ToArray();
        if (shop)
        {
            // In his shop a new item is counted only while nothing lies over the tab (an item's box over empty slots looks like items in them).
            (means[had[0]], means[had[1]], means[free]) = (3, 3, 60);
            var sold = bare with { Slots = slots.ToArray(), Means = means.ToArray() };
            _tabWatch.See(sold);
            _tabWatch.See(sold);
            means[covered] = 14;
        }
        slots[covered] = SlotSeen.Covered;
        var changed = bare with { Slots = slots, Means = means };
        _tabWatch.See(changed);
        _tabState = _tabWatch.See(changed);
        Log.Info($"WAYSTONE OVERLAY CHECK {(_tabState is { Unread: 1, Known: not null } && !_tabState.Shown[had[0]] && !_tabState.Shown[covered] && _tabState.Shown[had[2]] ? "ok" : "FAIL")} two taken out, one new, a box over the last: \"{MakeBar(_tabState).Title}\" / \"{MakeBar(_tabState).Sub}\", {_tabState.Shown.Count(x => x)} in sight");
        // Put away on this page, then back; and an item's own box over a part of it.
        if (shop) _tabWatch.AddShop(page, bare);
        else _tabWatch.Add(bare.Tier, bare.Page, page, page.Page);
        _tabWatch.See(null);
        _tabState = _tabWatch.See(bare);
        DismissPage(true);
        State("10_put_away", MakeBar(_tabState), []);
        var away = MakeBar(_tabState).Away;
        var row = (shop ? AskMarkSub : HighlightSub).Text;
        DismissPage(false);
        Log.Info($"WAYSTONE OVERLAY CHECK {(away && !MakeBar(_tabState).Away && MakeBar(_tabState).CanDismiss ? "ok" : "FAIL")} put away on this page, then back; the card said \"{row}\"");
        if (Environment.GetEnvironmentVariable("POE2PT_TAB_HOVER") is { Length: > 0 } hovered)
        {
            var boxed = new GrayImage(File.ReadAllBytes(hovered), (int)Number(w0), (int)Number(h0)).Scaled(Number(s0));
            var look = WaystoneTabEye.Look(boxed, 0, 0, place, gameHeight, layout, null, bare);
            if (look is null) { Log.Warn("WAYSTONE OVERLAY CHECK FAIL: the page is not seen under an item's box"); return; }
            look = look with { Hovered = true };
            var all = _tabState.Shown.Count(x => x);
            var s = _tabState = _tabWatch.See(look);
            _tabState = _tabWatch.See(look);
            var rings = s.Known is { } there ? RingsOf(there) : [];
            var (seen, shown) = Drawn(s, MakeBar(s), rings, boxed);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(shown));
            using (var f = File.Create(Path.Combine(folder, "11_an_items_box.png"))) encoder.Save(f);
            var again = WaystoneTabEye.Look(seen, 0, 0, place, gameHeight, layout, null, bare);
            var after = _tabWatch.See(bare);
            Log.Info($"WAYSTONE OVERLAY CHECK {(s.Known is not null && s.Unread == 0 && again is not null && again.Slots.SequenceEqual(look.Slots) && s.Shown.Count(x => x) + s.Under.Count(x => x) == all && after.Shown.Count(x => x) == all && after.Unread == 0 ? "ok" : "FAIL")} an item's box over it: {s.Shown.Count(x => x)} of {all} in sight, {s.Under.Count(x => x)} faint under it, {s.Unread} new, the button {(look.ButtonFree ? "free" : "faint under the box")}; with the marks on it: {again?.Said ?? "not there"}; the box gone: {after.Shown.Count(x => x)} in sight, {after.Unread} new");
            _tabState = after;
            foreach (var (ok, said) in await Task.Run(() => WaystoneTabWatcherCheck.Run(picture, boxed, gameHeight, bare).ToList()))
                Log.Info($"WAYSTONE OVERLAY CHECK {(ok ? "ok" : "FAIL")} the watch itself, {said}");
        }
        ShowHighlightRow();
        Log.Info($"WAYSTONE OVERLAY CHECK the card's switch: {(shop ? AskMarkBox : HighlightBox).IsChecked}, \"{(shop ? AskMarkSub : HighlightSub).Text}\"");
        Log.Info($"WAYSTONE OVERLAY CHECK a look at the screen, the game 2160 high: {string.Join(", ", WaystoneTabWatcher.TimeForCheck(2160).Select(x => $"{x.What} {x.Ms:0.0} ms"))}");
    }
}
