using System.Globalization;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

/// <summary>
/// The overlay under an item's own box (round 65). Dillon 12-17 14:42 UTC: "The overlay goes away when I hover over one of these. And then the other thing is,
/// can we have like a dismiss overlay button? But it just dismisses it for this page."
/// pages-check with a fourth picture, his of a hovered tablet (a game 1440 high, its left top corner the game's): the box on it, see-through as the game draws
/// it, is laid over his three pages at every row, in several sizes; the looks then go through the watch as in the game. POE2PT_HOVER_OUT=folder: some of
/// them written there as gray pictures, for the overlay's own check.
/// </summary>
static partial class WaystoneCheck
{
    /// <summary>MEASURED on that picture: where its box lies, how high its name plate is (nothing shows through that), and how much of what is under the rest is left.</summary>
    const int BoxTop = 90, BoxBottom = 487, BoxWidth = 1021, PlateHeight = 77;
    const double Through = 0.19;

    /// <summary>The picture with an item's box over it, as wide and as high as asked: cut from the middle of his, its lines of text again and again.</summary>
    static GrayImage Boxed(GrayImage page, GrayImage hover, int left, int bottom, int width, int height)
    {
        int top = bottom - height, from = (BoxWidth - width) / 2, body = BoxBottom - BoxTop - PlateHeight;
        return Changed(page, (x, y, v) =>
        {
            if (x < left || x >= left + width || y < top || y >= bottom) return v;
            var plate = y - top < PlateHeight;
            var s = hover.Pixels[(plate ? BoxTop + y - top : BoxTop + PlateHeight + (y - top - PlateHeight) % body) * hover.Width + from + x - left];
            return plate ? s : (byte)Math.Max(s, v * Through);
        });
    }

    static void Hovers(string[] args)
    {
        GrayImage Read(int i) => new(File.ReadAllBytes(args[i]), int.Parse(args[i + 1], CultureInfo.InvariantCulture), int.Parse(args[i + 2], CultureInfo.InvariantCulture));
        GrayImage Game(int i, int dx, int dy) { var g = Read(i); return Moved(Cut(g, 0, 0, Math.Min(g.Width, 893), g.Height), dx, dy); }
        var hover = Read(9);
        var folder = Environment.GetEnvironmentVariable("POE2PT_HOVER_OUT");
        TabSight? See(GrayImage g, PageLayout l, int height, TabSight? clean = null)
        {
            var r = WaystoneTabEye.Region(l.InGame, height, l, Math.Max(l.Play.X, l.Play.Y));
            return WaystoneTabEye.Look(Cut(g, r.X, r.Y, r.W, r.H), r.X, r.Y, l.InGame, height, l, l.Play, clean);
        }
        static string Map(TabSight t) => string.Join(" ", Enumerable.Range(0, t.Slots.Count / 12).Select(r => new string(Enumerable.Range(0, 12).Select(c => t.Slots[r * 12 + c] switch { SlotSeen.Filled => '#', SlotSeen.Covered => '?', _ => '.' }).ToArray())));

        var his = See(hover, PageLayout.Tablets, 1440)!;
        Say("his hovered tablet, with no look before it: no other kind is taken for picked", his is { Tier: 0, Page: 0, HeadHidden: false, Box: true } or { Tier: 5, HeadHidden: false, Box: true }, $"{his.Said}; {Map(his)}");

        foreach (var (l, page) in new[] { (PageLayout.Waystones, Game(0, 5, 0)), (PageLayout.Tablets, Game(3, 13, 57)), (PageLayout.Shop, Game(6, 3, 4)) })
            foreach (var by in new[] { 1.0, 1.5 })
            {
                var height = (int)(1440 * by);
                var bare = See(page.Scaled(by), l, height)!;
                int boxes = 0, gone = 0, unknown = 0, shownUnder = 0, hiddenBeside = 0, lost = 0, counted = 0, told = 0, buttons = 0, all = 0, faint = 0;
                var first = new Dictionary<string, string>();
                for (var row = 0; row < l.Rows; row++)
                    foreach (var column in new[] { 0, 5, 11 })
                        foreach (var (w, h) in new[] { (1021, 397), (1021, 270), (700, 330), (1021, 560), (560, 700) })
                        {
                            if (by > 1 && (column != 5 || h is 270 or 330)) continue;
                            // Where the game puts it: its foot on the item's slot, its middle over the item, inside the screen. One too high for that lies under the slot.
                            double slotTop = bare.Place.Y + row * bare.Place.Pitch, middle = bare.Place.X + (column + 0.5) * bare.Place.Pitch;
                            int left = (int)Math.Max(0, middle - w / 2.0), bottom = slotTop - h >= 0 ? (int)slotTop : (int)(slotTop + bare.Place.Pitch) + h;
                            var look = See(Boxed(page, hover, left, bottom, w, h).Scaled(by), l, height, bare);
                            boxes++;
                            var name = $"{l.Kind} {height} row {row + 1} column {column + 1}, a box {w} x {h}";
                            if (look is null) { gone++; first.TryAdd("gone", $"{name}: the page is not seen"); continue; }
                            if (look.Tier > 0 && look.Tier != bare.Tier || look.Page > 0 && look.Page != bare.Page) { told++; first.TryAdd("told", $"{name}: {look.Said}"); }

                            var watch = new WaystoneTabWatch();
                            var tab = new StashTab { Name = "read", Page = l.Kind };
                            tab.Items.AddRange(Enumerable.Range(0, l.Slots).Where(i => bare.Slots[i] == SlotSeen.Filled).Select(i => new PricedItem { Listing = new Listing { Id = $"page:{i}", X = i % 12, Y = i / 12, Item = new TradeItem() } }));
                            watch.See(bare);
                            if (l.Kind == PageKind.Shop) watch.AddShop(tab, bare);
                            else watch.Add(bare.Tier, bare.Page, tab, l.Kind);
                            var before = watch.See(bare);
                            var state = before;
                            for (var i = 0; i < 6; i++) state = watch.See(look with { Hovered = true });
                            if (state.Known is null) { unknown++; first.TryAdd("unknown", $"{name}: not known again, {look.Said}"); continue; }
                            for (var i = 0; i < l.Slots; i++)
                            {
                                double x = bare.Place.X + i % 12 * bare.Place.Pitch, y = bare.Place.Y + i / 12 * bare.Place.Pitch, p = bare.Place.Pitch;
                                double under = Math.Max(0, Math.Min(x + p, left + w) - Math.Max(x, left)) * Math.Max(0, Math.Min(y + p, bottom) - Math.Max(y, bottom - h)) / (p * p);
                                if (under >= 0.9 && before.Shown[i]) all++;
                                if (under >= 0.9 && state.Shown[i]) { shownUnder++; first.TryAdd("shownUnder", $"{name}: a ring under the box at {i % 12 + 1}, {i / 12 + 1}; {Map(look)}"); }
                                if (before.Shown[i] && !state.Shown[i] && !state.Under[i]) { faint++; first.TryAdd("faint", $"{name}: the ring at {i % 12 + 1}, {i / 12 + 1} is neither shown nor faint; {Map(look)}"); }
                                if (under == 0 && before.Shown[i] && !state.Shown[i]) { hiddenBeside++; first.TryAdd("hiddenBeside", $"{name}: no ring at {i % 12 + 1}, {i / 12 + 1}, where no box is; {Map(look)}"); }
                            }
                            if (state.Unread != before.Unread) { counted++; first.TryAdd("counted", $"{name}: {state.Unread} new"); }
                            var place = (X: bare.Place.X + l.Button.X, Y: bare.Place.Y + l.Button.Y);
                            var over = left < place.X + l.Button.W && left + w > place.X && bottom - h < place.Y + l.Button.H + 12 && bottom > place.Y; // to the line under it, which says whether its place is free
                            if (!over && !look.ButtonFree) { buttons++; first.TryAdd("buttons", $"{name}: the button is taken for covered"); }
                            var after = watch.See(bare);
                            if (!after.Shown.SequenceEqual(before.Shown) || after.Unread != before.Unread) { lost++; first.TryAdd("lost", $"{name}: after the box {after.Shown.Count(s => s)} of {before.Shown.Count(s => s)} rings, {after.Unread} new"); }
                            if (folder is not null && by == 1 && w == 1021 && (row, column, h) is (2, 0, 397) or (4, 5, 397) or (1, 0, 270))
                                File.WriteAllBytes(Path.Combine(folder, $"{l.Kind}_{row + 1}_{column + 1}_{page.Width}x{page.Height}.gray"), Boxed(page, hover, left, bottom, w, h).Pixels);
                        }
                Say($"{l.Kind}, {height} high, {boxes} item boxes over it", gone + unknown + (shownUnder * 500 > all ? shownUnder : 0) + hiddenBeside + faint + lost + counted + told + buttons == 0,
                    $"the page not seen {gone}, not known {unknown}, another tier or page {told}; rings under a box {shownUnder} of {all} (one in 500 may pass: text just where a line was), missing beside one {hiddenBeside}, gone altogether {faint}; after it lost {lost}, new {counted}; button wrongly hidden {buttons}" + string.Concat(first.Select(f => "\n       " + f.Key + " - " + f.Value)));
                // The page closed while the mouse was on it, or another one in its place: never the page as it was.
                var none = new[] { ("noise", Noise(893, 1440)), ("black", Changed(Noise(893, 1440), (_, _, _) => 0)), ("the Waystones", Game(0, 5, 0)), ("the tablets", Game(3, 13, 57)), ("the shop", Game(6, 3, 4)) }
                    .Where(n => (l.Kind, n.Item1) is not ((PageKind.Waystones, "the Waystones") or (PageKind.Tablets, "the tablets") or (PageKind.Shop, "the shop")))
                    .Select(n => (Name: n.Item1, Look: See(n.Item2.Scaled(by), l, height, bare))).Where(n => n.Look is not null).ToList();
                Say($"{l.Kind}, {height} high: closed under the mouse", none.Count == 0, none.Count == 0 ? "not seen any more" : string.Join(" / ", none.Select(n => $"{n.Name}: {n.Look!.Said}")));
            }
    }

    /// <summary>The overlay put away on one page, and brought back.</summary>
    static void Dismissals()
    {
        TabSight Page(PageKind kind, int tier, int page, double pickedX = 0, bool box = false, bool pressed = false) =>
            new(PageLayout.Of(kind).InGame, tier, page, Enumerable.Repeat(SlotSeen.Filled, PageLayout.Of(kind).Slots).ToList(), 16, true, true, "")
            { Kind = kind, PickedX = pickedX, Box = box, HeadHidden = box, Pressed = pressed, Means = Enumerable.Repeat(60.0, PageLayout.Of(kind).Slots).ToList() };
        var watch = new WaystoneTabWatch();
        TabState Open(TabSight sight) { watch.See(sight); return watch.See(sight); }
        StashTab Tab(string name, PageKind kind) { var t = new StashTab { Name = name, Page = kind }; t.Items.Add(new PricedItem { Listing = new Listing { X = 0, Y = 0, Item = new TradeItem() } }); return t; }

        var here = Open(Page(PageKind.Tablets, 5, 1));
        var asOpen = watch.Dismissed(here);
        watch.Dismiss(here);
        var away = watch.Dismissed(here);
        var under = watch.Dismissed(Open(Page(PageKind.Tablets, 0, 0, box: true)));
        var next = watch.Dismissed(Open(Page(PageKind.Tablets, 5, 2)));
        var other = watch.Dismissed(Open(Page(PageKind.Tablets, 6, 1)));
        var waystones = watch.Dismissed(Open(Page(PageKind.Waystones, 5, 1)));
        watch.See(null);
        var again = watch.Dismissed(Open(Page(PageKind.Tablets, 5, 1)));
        Say("dismissed: this page alone, under an item's box and after closing too", !asOpen && away && under && !next && !other && !waystones && again, $"this {away}, under a box {under}, page 2 {next}, another kind {other}, the Waystones {waystones}, opened again {again}");
        watch.BringBack(Open(Page(PageKind.Tablets, 5, 1)));
        var back = !watch.Dismissed(Open(Page(PageKind.Tablets, 5, 1)));
        watch.Dismiss(Open(Page(PageKind.Tablets, 5, 1)));
        watch.Add(5, 1, Tab("read", PageKind.Tablets), PageKind.Tablets);
        Say("brought back: by its button, and by a read of the page", back && !watch.Dismissed(Open(Page(PageKind.Tablets, 5, 1))), $"{back}, {!watch.Dismissed(Open(Page(PageKind.Tablets, 5, 1)))}");

        var shop = Open(Page(PageKind.Shop, 0, 0, 280));
        watch.Dismiss(shop);
        var tab = watch.Dismissed(Open(Page(PageKind.Shop, 0, 0, 281)));
        var boxed = watch.Dismissed(Open(Page(PageKind.Shop, 0, 0, 0, box: true)));
        var second = watch.Dismissed(Open(Page(PageKind.Shop, 0, 0, 400)));
        watch.AddShop(Tab("shop", PageKind.Shop), Page(PageKind.Shop, 0, 0, 280));
        Say("dismissed: one tab of his shop", tab && boxed && !second && !watch.Dismissed(Open(Page(PageKind.Shop, 0, 0, 280))), $"this {tab}, under a box {boxed}, the next tab {second}, read again {watch.Dismissed(Open(Page(PageKind.Shop, 0, 0, 280)))}");

        // Another kind clicked, the mouse then on an item at once: the kinds are under its box, so which one is open is not known until they are seen.
        watch.Add(5, 1, Tab("read", PageKind.Tablets), PageKind.Tablets);
        var known = Open(Page(PageKind.Tablets, 5, 1)).Known is not null;
        var hovered = Open(Page(PageKind.Tablets, 0, 0, box: true)).Known is not null;
        var clicked = Open(Page(PageKind.Tablets, 0, 0, box: true, pressed: true)).Known is null;
        var seen = Open(Page(PageKind.Tablets, 6, 1)).Known is null;
        Say("a box over the kinds: the page stays, but not after a click up there", known && hovered && clicked && seen, $"{known}, {hovered}, {clicked}, {seen}");
    }
}
