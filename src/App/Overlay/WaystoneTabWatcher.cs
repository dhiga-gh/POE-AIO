using System.Diagnostics;
using System.Runtime.InteropServices;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Campaign;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// Looks at the screen while Path of Exile 2 is the window in front, and says when his Waystones tab is open and what it shows (WaystoneTabEye). Round 61,
/// Dillon 12-17 02:00 UTC: "Put a button on the actual Waystone tab with the purpose of just highlighting them in-game". Round 64: the same for the Tablets page
/// and his shop's panel (06:25: "I want the Waystone screen grab kind of thing to also work here"; 06:31, the tablets: "the same thing").
/// It only looks: no key, no mouse, no hook, nothing read from the game's memory, and no picture is kept.
/// CLAUDE-CHOICE(tab-watch-pace): while the tab is not open, a strip 12 dots high is looked at every 300 ms, and the whole tab only when the strip shows its
/// lines; while it is open the strip is looked at every 120 ms, and the whole tab when his mouse moved or a button of it is down (a page turned, a Waystone
/// taken, an item's box shown), when the strip no longer shows the lines, and otherwise every 600 ms; with another window in front nothing is | IMPLIES: the
/// button comes up within about a third of a second of the tab opening, the rings go within about an eighth of it closing, and the looks take about 3 % of
/// one processor core in a town, 10 % with the tab open and 20 % while the mouse moves over it (measured: a strip 9 ms, the tab 32 ms, the game 2160 high).
/// CLAUDE-CHOICE(shop-by-its-title): the one strip runs through a row of every page; lines at the shop's slot size (a stash tab's too) have its title
/// "MERCHANT" looked for, and so has every fifth look, as big items hide its lines; a shop whose title is not seen for 3 s is taken for closed | IMPLIES: the
/// shop's marks never stand on an ordinary stash tab for longer than that; while an item's box covers the title for more than 3 s the marks go until it is seen.
/// Round 82, Dillon 12-19 23:35 UTC: "Can we also add an overlay for this? Just to see, like, in game how much they're costing for like the relevant ones."
/// CLAUDE-CHOICE(stash-tab-by-no-title): lines at that size with no "MERCHANT" over them, and no item's box on them, are an ordinary tab; an ordinary tab whose
/// title is then seen is a tab of his shop | IMPLIES: his shop opened with an item's box over its title is taken for an ordinary tab for a look, and shows no
/// marks of either until the title is seen; a 12 x 12 tab of any kind (a guild's too) gets the button.
/// CLAUDE-CHOICE(tab-watch-under-a-box): round 65 - his mouse on an item brings up the game's box over half of the page: the page is held against the last look
/// with nothing over it (WaystoneTabEye.Look, clean), and is closed only when two looks running do not see it | IMPLIES: the marks the box does not lie over
/// stay as they are, those under it stay faintly (WaystoneRings); a tab closed with the mouse on it keeps its marks an eighth of a second longer.
/// CLAUDE-CHOICE(tab-watch-in-towns): the game's log says where he is, and away from towns and hideouts (where the stash is) the screen is looked at once in
/// 3 s | IMPLIES: in a map next to nothing is done; a stash somewhere the log does not call a town gets its button within 3 s.
/// THREADS: the looking is on its own thread, below normal priority; Seen is raised on it, for the overlay to bring to the window's thread. Never started
/// in a check run.
/// </summary>
sealed class WaystoneTabWatcher : IDisposable
{
    const int ClosedMs = 300, OpenMs = 120, WholeEvery = 5, ElsewhereMs = 3000, NoTitleMs = 3000;

    /// <summary>Where each page was found when it last came up, for a game this high: looked for close by from then on (PageLayout.Play is for the first look).
    /// Round 82: an ordinary tab read in the app is put here too (KnowPlace, from the window's thread).</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<PageKind, (int GameHeight, TabPlace Place)> _places = new();
    readonly Stopwatch _sinceTitle = Stopwatch.StartNew();
    /// <summary>The open page as last seen with nothing over it, in a game this wide and high; null: not yet, or no page is open.</summary>
    (TabSight Sight, int Width, int Height)? _clean;
    /// <summary>Looks running with something over the page and the mouse beside it.</summary>
    int _boxes;
    /// <summary>The mouse was pressed off the page's slots since its tiers and numbers were last seen free.</summary>
    bool _pressed;
    readonly ManualResetEvent _stop = new(false);
    readonly Action<TabSight?> _seen;
    readonly Func<GameLog?> _log;
    readonly Func<WatchEyes> _eyes;
    volatile bool _paused;
    Thread? _thread;

    /// <param name="seen">Called with every look at the open tab, and once with null when it is gone.</param>
    /// <param name="log">The game's log, for where he is (made on the watch's own thread); null when the game's folder is not found: looked at as in a town.</param>
    /// <param name="eyes">The check's pictures (WaystoneTabWatcherCheck); null: the real screen and mouse.</param>
    public WaystoneTabWatcher(Action<TabSight?> seen, Func<GameLog?> log, Func<WatchEyes>? eyes = null) => (_seen, _log, _eyes) = (seen, log, eyes ?? (() => new WatchEyes()));

    /// <summary>Where a page was found by a read in the app, in a game this high (the place in 1440 dots): the watch looks for it there from now on.</summary>
    public void KnowPlace(PageKind kind, int gameHeight, TabPlace place) => _places[kind] = (gameHeight, place);

    /// <summary>No looks while this is set (the page is being read with the mouse).</summary>
    public bool Paused { get => _paused; set => _paused = value; }

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Waystone tab watch", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(500);
        _thread = null;
    }

    void Run()
    {
        ScreenGrab.PerMonitorThread();
        using var grab = _eyes();
        GameLog? log = null;
        try
        {
            log = _log();
            log?.Start();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Warn("Waystone overlay: the game's log is not read (" + ex.Message.TrimEnd('.') + "), so the screen is looked at as in a town wherever he is."); }
        using var _ = log;
        var sinceLook = Stopwatch.StartNew();
        var open = PageKind.None;
        int tick = 0, wholeAt = 0;
        var mouse = (X: 0, Y: 0, Down: false);
        var (wasOver, missed) = (false, false);
        long looks = 0, took = 0;
        var failed = false;
        while (!_stop.WaitOne(open != PageKind.None ? OpenMs : ClosedMs))
        {
            try
            {
                if (_paused)
                {
                    _sinceTitle.Restart();
                    continue;
                }
                TabSight? sight = null;
                var over = false; // the mouse is on one of the page's slots
                var game = grab.Game();
                if (open == PageKind.None && sinceLook.ElapsedMilliseconds < ElsewhereMs && log?.State is { AreaCode: not null, IsTown: false }) continue;
                if (game is { } rect)
                {
                    sinceLook.Restart();
                    var from = Stopwatch.GetTimestamp();
                    if (open != PageKind.None)
                    {
                        var now = grab.Mouse();
                        if (now.X != mouse.X || now.Y != mouse.Y || now.Down) wholeAt = tick + 2; // this look and the next, as the game draws what a click did
                        mouse = now;
                        over = OverSlots(now.X - rect.X, now.Y - rect.Y, rect.Height, open);
                        _pressed |= now.Down && !(over && wasOver);
                        wasOver = over;
                        if (tick >= wholeAt && tick % WholeEvery != 0 && StillThere(grab, rect.X, rect.Y, rect.Width, rect.Height, open, ++tick)) continue; // as it was
                    }
                    sight = open == PageKind.None ? LookForAny(grab, rect.X, rect.Y, rect.Width, rect.Height, ++tick)
                        : LookAgain(grab, rect.X, rect.Y, rect.Width, rect.Height, open, over);
                    tick++;
                    // An item's box comes up over a tenth of a second: one look that sees nothing is not yet a closed page.
                    if (sight is null && over && !missed && open != PageKind.None)
                    {
                        (missed, wholeAt) = (true, tick + 2);
                        continue;
                    }
                    missed = false;
                    took += Stopwatch.GetTimestamp() - from;
                    looks++;
                }
                if (_paused || _stop.WaitOne(0)) continue;
                var kind = sight?.Kind ?? PageKind.None;
                if (sight is not null && open == PageKind.None)
                    Log.Detail($"Waystone overlay: {kind} is open ({sight.Said}; {looks} looks before, {took * 1000.0 / Stopwatch.Frequency / Math.Max(1, looks):0.0} ms each)");
                if (sight is not null || open != PageKind.None) _seen(sight);
                if (sight is null && open != PageKind.None) Log.Detail($"Waystone overlay: {open} is no longer seen{(game is not null ? "" : " (another window is in front)")}{(over ? ", the mouse on it" : "")}");
                if (kind != open) (looks, took, wasOver) = (0, 0, false);
                if (kind == PageKind.None) (_clean, _pressed) = (null, false);
                open = kind;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!failed) Log.Error("overlay", "Waystone overlay: a look at the screen failed: " + ex.Message, ex);
                failed = true; // said once
            }
        }
    }

    /// <summary>No page is open: a strip that runs through a row of every page's grid (another row each time, so an item's box over one does not hide them all),
    /// then the pages whose lines it shows. Only one with what belongs above its grid counts.</summary>
    TabSight? LookForAny(WatchEyes grab, int left, int top, int width, int height, int tick)
    {
        if (height < 600) return null;
        var s = WaystoneTabEye.AnyStrip(height, lower: tick % 2 == 0);
        if (s.X + s.W > width) return null;
        var strip = grab.Take(left + s.X, top + s.Y, s.W, s.H); // looked at for both before the next picture takes its place
        bool pages = WaystoneTabEye.MayBeOpen(strip, s.X, s.Y, PageLayout.Waystones.InGame, height, 8, PageLayout.Tablets.Play.X),
            shop = WaystoneTabEye.MayBeOpen(strip, s.X, s.Y, PageLayout.Shop.InGame, height, 4, PageLayout.Shop.Play.X);
        if (pages)
            foreach (var layout in new[] { PageLayout.Waystones, PageLayout.Tablets })
                if (LookAt(grab, left, top, width, height, layout) is { Header: true } sight) return Found(sight, width, height);
        if (!shop && tick % WholeEvery != 0) return null;
        if (TitleShows(grab, left, top, width, height)) return LookAt(grab, left, top, width, height, PageLayout.Shop) is { Header: true } his ? Found(his, width, height) : null;
        // Round 82: the same lines with no title over them are an ordinary tab (stash-tab-by-no-title).
        return shop && LookAt(grab, left, top, width, height, PageLayout.Stash) is { Box: false } tab ? Found(tab, width, height) : null;
    }

    TabSight Found(TabSight sight, int width, int height)
    {
        (_clean, _pressed) = (sight.Box ? null : (sight, width, height), false);
        _places[sight.Kind] = (height, sight.Place);
        _sinceTitle.Restart();
        return sight;
    }

    /// <summary>This page was open at the last look: the whole of it again. over: the mouse is on its slots, so an item's box may lie over any part of it.</summary>
    TabSight? LookAgain(WatchEyes grab, int left, int top, int width, int height, PageKind open, bool over)
    {
        var clean = over && _clean is { } c && c.Width == width && c.Height == height ? c.Sight : null;
        // Another page at the same spot (the Waystones after the tablets) shows no lines where this one's were: the next look finds it.
        if (LookAt(grab, left, top, width, height, PageLayout.Of(open), clean) is not { } sight) return null;
        // With the mouse beside the page its box is still there for a look or two; what stays longer is the page as it is now.
        _boxes = sight.Box && !over ? _boxes + 1 : 0;
        if (!sight.Box || _boxes >= 3) _clean = (sight, width, height);
        if (!sight.HeadHidden) _pressed = false;
        else if (_pressed) sight = sight with { Pressed = true };
        if (over) sight = sight with { Hovered = true };
        // Round 82: an ordinary tab with the shop's title over it is the shop: the next look finds it as that.
        if (open == PageKind.Stash) return TitleShows(grab, left, top, width, height) ? null : sight;
        if (open != PageKind.Shop) return sight;
        // With the mouse on an item its box may hide the title for as long as he reads it; no other tab can come up there without the page being gone first.
        if (sight.Header || over) _sinceTitle.Restart();
        return _sinceTitle.ElapsedMilliseconds > NoTitleMs ? null : sight;
    }

    /// <summary>Whether this place of the game's picture (real dots) is on the open page's slots.</summary>
    bool OverSlots(double x, double y, int height, PageKind open)
    {
        var layout = PageLayout.Of(open);
        var (place, s) = (Expected(layout, height).Place, height / 1440.0);
        return x / s >= place.X && x / s < place.X + WaystonePage.Columns * place.Pitch && y / s >= place.Y && y / s < place.Y + layout.Rows * place.Pitch;
    }

    /// <summary>Where the page is expected, and how far from there it may be: close by once it was found in a game this high.</summary>
    (TabPlace Place, (double X, double Y) Play) Expected(PageLayout layout, int height) =>
        _places.TryGetValue(layout.Kind, out var known) && known.GameHeight == height ? (known.Place, (4, 4)) : (layout.InGame, layout.Play);

    TabSight? LookAt(WatchEyes grab, int left, int top, int width, int height, PageLayout layout, TabSight? clean = null)
    {
        var (place, play) = Expected(layout, height);
        var r = WaystoneTabEye.Region(place, height, layout, Math.Max(play.X, play.Y));
        return r.X + r.W > width ? null : WaystoneTabEye.Look(grab.Take(left + r.X, top + r.Y, r.W, r.H), r.X, r.Y, place, height, layout, play, clean);
    }

    bool TitleShows(WatchEyes grab, int left, int top, int width, int height)
    {
        var (place, play) = Expected(PageLayout.Shop, height);
        var r = WaystoneTabEye.TitleRegion(place, height, play.X, play.Y);
        return r.X + r.W <= width && WaystoneTabEye.TitleSeen(grab.Take(left + r.X, top + r.Y, r.W, r.H), r.X, r.Y, place, height, play.X, play.Y);
    }

    /// <summary>A quick look that says the open page still is: one row's lines; the shop's title.</summary>
    bool StillThere(WatchEyes grab, int left, int top, int width, int height, PageKind open, int tick)
    {
        if (open == PageKind.Shop)
        {
            if (!TitleShows(grab, left, top, width, height)) return false;
            _sinceTitle.Restart();
            return true;
        }
        var (place, _) = Expected(PageLayout.Of(open), height);
        var s = WaystoneTabEye.Strip(place, height, tick % 2 == 0 ? 1 : 6);
        return s.X + s.W <= width && WaystoneTabEye.MayBeOpen(grab.Take(left + s.X, top + s.Y, s.W, s.H), s.X, s.Y, place, height);
    }

    /// <summary>For the check: how long the looks take on this computer, at the given size of the game: the strip while no page is open (with the title's look), and
    /// each page. The screen's picture is measured and thrown away.</summary>
    internal static IReadOnlyList<(string What, double Ms)> TimeForCheck(int gameHeight)
    {
        var times = new List<(string, double)>();
        var thread = new Thread(() =>
        {
            ScreenGrab.PerMonitorThread();
            using var grab = new WatchEyes();
            using var watch = new WaystoneTabWatcher(_ => { }, () => null);
            void Of(string what, Action look)
            {
                look();
                var clock = Stopwatch.StartNew();
                for (var i = 0; i < 20; i++) look();
                times.Add((what, clock.Elapsed.TotalMilliseconds / 20));
            }
            var tick = 0;
            // Round 82: what the screen shows now decides how much the look does (the strip alone, or the pages' looks and the title's too): said beside its time.
            var st = WaystoneTabEye.AnyStrip(gameHeight, lower: true);
            var strip = grab.Take(st.X, st.Y, st.W, st.H);
            bool pages = WaystoneTabEye.MayBeOpen(strip, st.X, st.Y, PageLayout.Waystones.InGame, gameHeight, 8, PageLayout.Tablets.Play.X),
                tab = WaystoneTabEye.MayBeOpen(strip, st.X, st.Y, PageLayout.Shop.InGame, gameHeight, 4, PageLayout.Shop.Play.X),
                titled = watch.TitleShows(grab, 0, 0, gameHeight * 16 / 9, gameHeight);
            Of($"no page open (the screen now: {(pages ? "" : "no ")}lines of a page, {(tab ? "" : "no ")}lines of a 12 x 12 tab, {(titled ? "the" : "no")} shop's title)", () => watch.LookForAny(grab, 0, 0, gameHeight * 16 / 9, gameHeight, ++tick));
            Of("the shop's title", () => watch.TitleShows(grab, 0, 0, gameHeight * 16 / 9, gameHeight));
            foreach (var layout in PageLayout.All.Append(PageLayout.Stash))
            {
                Of($"{layout.Kind}, the first look", () => watch.LookAt(grab, 0, 0, gameHeight * 16 / 9, gameHeight, layout));
                watch._places[layout.Kind] = (gameHeight, layout.InGame);
                Of($"{layout.Kind}", () => watch.LookAt(grab, 0, 0, gameHeight * 16 / 9, gameHeight, layout));
            }
        });
        thread.Start();
        thread.Join();
        return times;
    }
}

/// <summary>What the watch sees: the game's window while it is in front, the mouse, and parts of the screen. The check puts pictures in their place.</summary>
class WatchEyes : IDisposable
{
    readonly ScreenGrab _screen = new();

    /// <summary>Where the game's picture lies on the screen; null while another window is in front.</summary>
    public virtual (int X, int Y, int Width, int Height)? Game()
    {
        var game = GameWindow.Foreground();
        return GameWindow.IsGame(game) && GameWindow.ClientRectPx(game) is { } r ? ((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height) : null;
    }

    public virtual (int X, int Y, bool Down) Mouse()
    {
        GetCursorPos(out var at);
        return (at.X, at.Y, (GetAsyncKeyState(VkLButton) & 0x8001) != 0);
    }

    public virtual GrayImage Take(int left, int top, int width, int height) => _screen.Take(left, top, width, height);

    public void Dispose() => _screen.Dispose();

    const int VkLButton = 1;
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT at);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
}
