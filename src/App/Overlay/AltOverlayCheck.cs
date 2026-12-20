using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Overlay;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// Claude's check of the Alt overlay (a test run only): PoE2PriceTool.App.exe --overlay-check &lt;copied-item .txt file or folder&gt; &lt;out folder&gt;. It
/// never opens the app's window, never starts the key hook, never sends a key and never reads or writes the clipboard: each copied-item text file is read
/// as the overlay reads the clipboard's text (CopiedItemParser, TierCheck), the panel is filled and shown beside a stand-in pointer over a stand-in of the
/// game (off the screen), and pictures of it are saved (RenderTargetBitmap) - at 1080p, flipped at the game's right edge, and at 4K - with a check.txt
/// of every step. The engine loads its tables from the data folder's cache: run it with POE2PT_CONFIG / POE2PT_DATA pointing at copies and the network
/// shut (HTTPS_PROXY=http://127.0.0.1:9), so nothing reaches the trade site.
/// CLAUDE-CHOICE(check-entry-in-app-start): the check's switch is read by App.OnStartup's argument handling (it was a module initializer), and the
/// check runs on the app's own window thread with the app's own look (App.xaml's resources) | IMPLIES: the check never creates the main window, so no
/// TestMode window, clipboard listener or browser is involved; the process exits when the check ends.
/// </summary>
static class AltOverlayCheck
{
    /// <summary>App.OnStartup's arguments: with --overlay-check the check is queued on the app's thread and true comes back (the app starts nothing else).</summary>
    internal static bool StartIfAsked(string[] args)
    {
        var at = Array.IndexOf(args, "--overlay-check");
        if (at < 0) return false;
        if (at + 2 >= args.Length)
        {
            Console.Error.WriteLine("usage: PoE2PriceTool.App.exe --overlay-check <copied-item .txt file or folder> <out folder>");
            Environment.Exit(2);
        }
        // The panel's closing must not end the app (ShutdownMode OnMainWindowClose would take the first window, the panel, for the main one).
        if (Application.Current is { } app) app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            // Whatever goes wrong, the check ends with a code (the app marks an error on its thread handled, and nothing else would end the process).
            var code = 1;
            try { code = await RunAsync(args[at + 1], args[at + 2]); }
            catch (Exception ex) { Console.Error.WriteLine("the overlay check stopped: " + ex); }
            finally { Environment.Exit(code); }
        });
        return true;
    }

    static async Task<int> RunAsync(string items, string outDir)
    {
        try { Directory.CreateDirectory(outDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"the overlay check's out folder was not made ({ex.Message})");
            return 4;
        }
        var report = new StringBuilder();
        var result = 1;
        try { result = await CheckAsync(items, outDir, report) ? 0 : 1; }
        catch (Exception ex) { report.AppendLine("FAIL the check stopped: " + ex); }
        finally
        {
            if (Application.Current is { } app)
                foreach (Window w in app.Windows.Cast<Window>().ToList()) w.Close();
        }
        Console.WriteLine(report.ToString());
        try { File.WriteAllText(Path.Combine(outDir, "check.txt"), report.ToString()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"the overlay check's check.txt was not written ({ex.Message})");
            return 4;
        }
        return result;
    }

    static async Task<bool> CheckAsync(string items, string outDir, StringBuilder report)
    {
        var ok = true;
        void Line(bool pass, string text)
        {
            ok &= pass;
            report.AppendLine($"{(pass ? "OK  " : "FAIL")} {text}");
        }
        report.AppendLine($"alt overlay check {DateTime.Now:yyyy-MM-dd HH:mm:ss}, items {items}, config {Paths.ConfigDir}, data {Paths.DataDir}");
        report.AppendLine("     no key hook started, no key sent, the clipboard neither read nor written (the files stand in for the game's copy)");

        // The engine's tables (item names, trade stats, RePoE's tiers), from the data folder's cache; the rest of its start needs the network and may fail.
        var e = new Engine();
        try { await e.StartAsync(); }
        catch (Exception ex) { report.AppendLine($"NOTE the engine's start stopped after its tables ({ex.GetType().Name}: {ex.Message.Split('\n')[0]})"); }
        var loaded = e.Names != null && e.Stats != null && e.ModTiers != null;
        Line(loaded, $"the engine's tables: item names {(e.Names != null ? "loaded" : "NOT loaded")}, trade stats {(e.Stats != null ? "loaded" : "NOT loaded")}, " +
                     $"RePoE's tiers {(e.ModTiers != null ? "loaded" : "NOT loaded")}");

        // The guard the price check asks (OwnCopyGuard): the clipboard's change counts fed in as numbers - the clipboard itself is never touched.
        GuardLines(Line);

        // A panel never shown, measured against the game (the cause of "it didn't work", 12-07), the keyboard hook's cheap step and its putting in again,
        // and each "where it stopped" line - all on stand-ins: no hook, no key sent, no clipboard, no game. After GuardLines: its presses leave the
        // guard's waits open, which GuardLines' N3 must not see.
        report.AppendLine("     the hook, the panel's first measure and the where-it-stopped lines: stand-ins only (no hook put in, no key sent, no clipboard)");
        string? itemText = null;
        if (File.Exists(items)) itemText = File.ReadAllText(items);
        else if (Directory.Exists(items) && Directory.GetFiles(items, "*.txt").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } f0)
            itemText = File.ReadAllText(f0);
        UnshownPanelLines(Line);
        await HookLinesAsync(Line);
        DecisionLines(Line);
        await StopLinesAsync(e, itemText, Line, report);

        // Placement, as numbers: right of the pointer, flipped left at the game's right edge, kept inside the game.
        var g1080 = new Rect(0, 0, 1920, 1080);
        var pane = new Size(420, 300);
        var right = AltOverlay.Place(new Point(700, 300), pane, g1080, 1);
        var flipped = AltOverlay.Place(new Point(1700, 300), pane, g1080, 1);
        var low = AltOverlay.Place(new Point(700, 1000), pane, g1080, 1);
        Line(right == new Point(724, 276), $"placement: pointer (700,300), pane 420 x 300 at 1080p -> ({right.X},{right.Y}) - right of the pointer");
        Line(flipped == new Point(1256, 276), $"placement: pointer (1700,300) -> ({flipped.X},{flipped.Y}) - flipped to its left (no room on the right)");
        Line(low == new Point(724, 780), $"placement: pointer (700,1000) -> ({low.X},{low.Y}) - moved up to stay inside the game");

        // Not an item: nothing shown.
        Line(CopiedItemParser.Parse("just some text he copied") is null, "a copied text that is not an item: not read as one, so the panel shows nothing");

        string[] files = File.Exists(items) ? [items]
            : Directory.Exists(items) ? Directory.GetFiles(items, "*.txt").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
        Line(files.Length > 0, $"{files.Length} copied-item files");
        var panel = new AltOverlay();
        var styles = panel.Styles();
        Line(styles is { ToolWindow: true, NoActivate: true, Transparent: true, Layered: true },
            $"the panel's window styles: tool window (no taskbar / Alt+Tab) {styles.ToolWindow}, never activated {styles.NoActivate}, click-through " +
            $"{styles.Transparent}, layered {styles.Layered}; ShowActivated {panel.ShowActivated}, Topmost {panel.Topmost}, ShowInTaskbar {panel.ShowInTaskbar}");

        // The stand-in game is off every screen (as CampaignCheck's): the panel really shows, nobody sees it.
        const double Off = -24000;
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var copied = CopiedItemParser.Parse(File.ReadAllText(file));
            if (copied is null)
            {
                Line(false, $"{name}: not read as an item");
                continue;
            }
            var r = TierCheck.Check(copied, e);
            panel.ShowItem(r, copied.Rarity);
            report.AppendLine($"ITEM {name}: {(copied.Name.Length > 0 ? copied.Name + ", " : "")}{r.BaseType} | {copied.Rarity} | item level {r.ItemLevel} | " +
                              $"{(r.Advanced ? "advanced copy" : "plain copy")}{(r.Note.Length > 0 ? " | " + r.Note : "")}");
            foreach (var m in r.Mods)
                report.AppendLine($"     {m.Kind,-10} {m.Generation,-6} {m.Status,-9} T{m.Tier?.ToString() ?? "-",-3} best T{m.BestTier?.ToString() ?? "-",-3} roll {m.Roll,-4} " +
                                  $"{string.Join(" / ", m.Lines.Select(l => $"{l.Text} [{l.TierRange}]"))}{(m.Reason.Length > 0 ? "  -- " + m.Reason : "")}");
            Line(panel.Drawn.Bars + panel.Drawn.Reasons == r.Mods.Count,
                $"{name}: the panel drew {panel.Drawn.Bars} lines with roll bars and {panel.Drawn.Reasons} with their reason in their place ({r.Mods.Count} modifiers)");
            await Shot(panel, outDir, $"{name}_1080", new Rect(Off, 0, 1920, 1080), new Point(700, 320), report);
        }

        // The helmet (or the first file) again: flipped at the right edge at 1080p, and at 4K (the game's UI scale 2).
        var first = files.FirstOrDefault(f => Path.GetFileName(f).StartsWith("helmet", StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault();
        if (first != null && CopiedItemParser.Parse(File.ReadAllText(first)) is { } item)
        {
            var name = Path.GetFileNameWithoutExtension(first);
            panel.ShowItem(TierCheck.Check(item, e), item.Rarity);
            var flip = await Shot(panel, outDir, $"{name}_1080_flipped", new Rect(Off, 0, 1920, 1080), new Point(1760, 420), report);
            Line(flip.Right <= 1760 - 24 + 0.5 && flip.Left >= 0, $"{name}: pointer at (1760,420) - the pane is left of the pointer, inside the game ({flip.Left:0},{flip.Top:0} to {flip.Right:0},{flip.Bottom:0})");
            var k4 = await Shot(panel, outDir, $"{name}_4k", new Rect(Off, 0, 3840, 2160), new Point(1400, 640), report);
            Line(Math.Abs(panel.PanelScale - 2) < 1e-9 && Math.Abs(k4.Left - (1400 + 48)) < 0.5,
                $"{name} at 4K: scale {panel.PanelScale:0.##} (the game's height / 1080), the pane {k4.Width:0} x {k4.Height:0} at ({k4.Left:0},{k4.Top:0}) - 48 px right of the pointer");
        }
        panel.Close();
        return ok;
    }

    /// <summary>
    /// The price check's guard against the overlay's own copy, by the clipboard's change count (OwnCopyGuard, fed numbers and times - no clipboard): the
    /// overlay's copy is skipped however late the handler runs, and a later change - his own Ctrl+Alt+C done Alt-first - is priced.
    /// </summary>
    static void GuardLines(Action<bool, string> line)
    {
        const long T = 1_000_000;
        var wait = (long)OwnCopyGuard.WaitFor.TotalMilliseconds;

        // The overlay's copy lands (count 100 -> 101), the overlay reads it; the handler runs 1.5 s later (the old 1 s window had closed by then).
        var g = new OwnCopyGuard();
        var before = g.IsOwn(100, T);
        var c1 = g.Mark(100, T);
        g.Settle(c1, 101);
        g.Settle(c1, 101);
        var own = g.IsOwn(101, T + 1500);
        var his = g.IsOwn(102, T + 1600); // he then holds Alt and presses Ctrl+C himself: a later change
        var ownAgain = g.IsOwn(101, T + 60_000);
        line(!before && own && !his && ownAgain,
            $"the price check's guard: before any copy {before}; the overlay's copy (count 101) when the handler runs 1.5 s late {own}; his own Ctrl+Alt+C " +
            $"right after (count 102) {his}; count 101 a minute later {ownAgain} (expected False, True, False, True)");

        // N1: a second Alt hold's copy is marked before the handler for the first copy runs - the first copy keeps its range.
        g = new OwnCopyGuard();
        c1 = g.Mark(100, T);
        g.Settle(c1, 101);
        g.Mark(101, T + 300);
        var firstKept = g.IsOwn(101, T + 400);
        line(firstKept, $"the guard (N1): Mark(100), Settle(101), Mark(101) - the first copy (count 101) still skipped {firstKept} (expected True)");

        // N1, the window's thread busy across two Alt holds: neither copy was seen by the overlay's wait; both handlers run late and read the count as it is
        // then (the second copy's, 102); the first copy's own count asked after that; then his own copy.
        g = new OwnCopyGuard();
        g.Mark(100, T);          // first hold; its copy lands (101) unseen
        g.Mark(101, T + 500);    // second hold; its copy lands (102) unseen
        var h1 = g.IsOwn(102, T + 1800);
        var h2 = g.IsOwn(102, T + 1810);
        var first = g.IsOwn(101, T + 1820);
        var after = g.IsOwn(103, T + 1900);
        line(h1 && h2 && first && !after,
            $"the guard (N1), busy window thread across two Alt holds: both late handlers (count 102) skipped {h1}, {h2}; the first copy (101) skipped {first}; " +
            $"his next change (103) skipped {after} (expected True, True, True, False)");

        // The handler runs before the overlay's wait has seen the change: the first change after the mark is claimed as the overlay's; the next is his.
        g = new OwnCopyGuard();
        var c2 = g.Mark(200, T);
        var claimed = g.IsOwn(201, T + 20);
        g.Settle(c2, 201);
        var next = g.IsOwn(202, T + 30);
        line(claimed && !next, $"the guard, the handler first: the first change after the mark {claimed}, the next {next} (expected True, False)");

        // The game's copy lands late (a stutter, past the overlay's 400 ms wait, before the guard's wait ends): skipped; a change after it is his.
        g = new OwnCopyGuard();
        g.Mark(300, T);
        var late = g.IsOwn(301, T + 1200);
        var later = g.IsOwn(302, T + 1300);
        line(late && !later, $"the guard, a late game copy at 1.2 s: skipped {late}; the change after it skipped {later} (expected True, False)");

        // His Ctrl+C after the overlay's copy landed, the overlay's settle having already counted his change: cut back to his key's count.
        g = new OwnCopyGuard();
        var c5 = g.Mark(500, T);
        g.Settle(c5, 501);
        g.Settle(c5, 502); // the read saw his copy too
        g.EndWait(501);    // his key came at count 501 (after the overlay's copy, before his)
        var cut = (g.IsOwn(501, T + 50), g.IsOwn(502, T + 60));
        line(cut == (true, false), $"the guard, his Ctrl+C after the overlay's settle: the overlay's copy skipped {cut.Item1}, his {cut.Item2} (expected True, False)");

        // A copy key not sent claims nothing; no copy within the wait claims nothing.
        g = new OwnCopyGuard();
        g.Drop(g.Mark(600, T));
        var dropped = g.IsOwn(601, T + 10);
        g.Mark(700, T);
        var expired = g.IsOwn(701, T + wait + 1);
        line(!dropped && !expired, $"the guard: a copy key not sent - the next change skipped {dropped}; no copy within {OwnCopyGuard.WaitFor.TotalSeconds:0} s - " +
                                   $"a change after that skipped {expired} (expected False, False)");

        // N3: Alt over nothing (no copy comes), then his own Ctrl+C, fed through GameKeyboard's in-hook step as the hook's callback does (no hook put in):
        // the guard has his key before the callback returns, so the handler that runs next prices his copy. The overlay's own sent Ctrl+C is not his.
        var keys = new GameKeyboard(); // never started
        keys.KeyDownInHook += AltOverlayMode.HisCopyKey;
        var guard = AltOverlayMode.Guard;
        var now = Environment.TickCount64;
        guard.Mark(4_000_000_000, now);
        keys.Report(true, new GameKeyEvent(Key.C, 0x43, true, false, ModifierKeys.Control | ModifierKeys.Alt, Injected: true, 4_000_000_000));
        var injected = AltOverlayMode.IsOwnCopy(4_000_000_001);
        guard.Mark(4_000_000_001, now);
        keys.Report(true, new GameKeyEvent(Key.C, 0x43, true, false, ModifierKeys.Control | ModifierKeys.Alt, Injected: false, 4_000_000_001));
        var hisCopy = AltOverlayMode.IsOwnCopy(4_000_000_002);
        keys.KeyDownInHook -= AltOverlayMode.HisCopyKey;
        line(injected && !hisCopy,
            $"the guard (N3), keys through the hook's own step: the overlay's sent Ctrl+C leaves its copy skipped {injected}; his typed Ctrl+C right after an " +
            $"Alt over nothing - his copy skipped {hisCopy}, decided before any handler could run (expected True, False)");
    }

    /// <summary>
    /// The cause of 12-07 (Dillon 12-07 01:35 UTC: "did we end up building the like hold alt for like the overlay inside a game? Because that also
    /// didn't work when I tested it out."): a panel made as the overlay makes it (its handle made, never shown) has no PresentationSource, and
    /// GameWindow.ToDips said null for it - so the overlay stopped before its only Show. Now ToDips measures it by the monitor's DPI.
    /// </summary>
    static void UnshownPanelLines(Action<bool, string> line)
    {
        var fresh = new AltOverlay();
        var source = PresentationSource.FromVisual(fresh) != null;
        var game = new Rect(0, 0, 1920, 1080);
        var dips = GameWindow.ToDips(game, fresh);
        var dpi = GameWindow.MonitorDpi(game);
        line(!source && dips is { Width: > 0, Height: > 0 } && !fresh.IsVisible,
            $"a panel made as the overlay makes it, never shown: PresentationSource {(source ? "present" : "none")}; GameWindow.ToDips(the game 1920 x 1080 px) -> " +
            $"{dips?.ToString(CultureInfo.InvariantCulture) ?? "null"} (the monitor's DPI {dpi?.ToString() ?? "unknown"}); the panel still not shown {!fresh.IsVisible} " +
            "(expected none, a rectangle, True - before the fix ToDips said null here and the overlay never reached its Show)");
        fresh.Close();
    }

    /// <summary>
    /// GameKeyboard, fed keys as its hook's callback feeds them (HookKey) with stand-ins for the window in front and the key state - no hook is put in:
    /// whether the game was in front is decided off the "hook's" thread (a slow first look at a new game window never holds up the hook); the swap that puts
    /// the hook in again; one key event seen through both hooks during a swap reported once; the kept key's state kept across it.
    /// </summary>
    static async Task HookLinesAsync(Action<bool, string> line)
    {
        IntPtr game = 0x1111, other = 0x2222, newGame = 0x3333;
        var hookThread = Environment.CurrentManagedThreadId;
        var lookedOnHook = 0;
        var kb = new GameKeyboard
        {
            KeyHeldNow = _ => false,
            ClipboardCountNow = () => 7,
            IsGameWindow = h =>
            {
                if (Environment.CurrentManagedThreadId == hookThread) Interlocked.Increment(ref lookedOnHook);
                if (h == newGame) Thread.Sleep(300); // a first look at a new window: its process read (slow, as at the game's start)
                return h == game || h == newGame;
            },
        };
        var raised = new ConcurrentQueue<GameKeyEvent>();
        var inHook = new ConcurrentQueue<bool>();
        kb.KeyDown += raised.Enqueue;
        kb.KeyDownInHook += k => inHook.Enqueue(k.GameInFront);
        kb.StartRaiserForCheck();
        var clock = Stopwatch.StartNew();
        kb.HookKey(0x100, 0x41, 0, 1000, game);    // A, the game in front
        kb.HookKey(0x100, 0x42, 0, 1001, other);   // B, another program in front
        kb.HookKey(0x100, 0x43, 0, 1002, newGame); // C, a game window never seen (its first look is slow)
        var inHookMs = clock.Elapsed.TotalMilliseconds;
        await WaitFor(() => raised.Count >= 3, 5);
        kb.Stop();
        var fronts = string.Join(", ", raised.Select(k => $"{k.Key} {k.GameInFront}"));
        line(raised.Count == 3 && fronts == "A True, B False, C True" && inHookMs < 100 && lookedOnHook == 0 && inHook.All(f => !f),
            $"the hook's step, off-hook decision: GameInFront raised {fronts} (expected A True, B False, C True); the three keys' hook steps took {inHookMs:0.0} ms " +
            $"with a 300 ms first look behind them (expected under 100); looks on the hook's thread {lookedOnHook} (expected 0); in-hook handlers saw " +
            $"GameInFront {string.Join("/", inHook)} (never decided in the hook)");

        // The swap on stand-ins: new in, then old out; Windows refusing a new one leaves the old; an old one Windows had taken out is said.
        var order = new List<string>();
        var s1 = GameKeyboard.Swap(1, () => { order.Add("in 2"); return 2; }, h => { order.Add($"out {h}"); return true; });
        var s2 = GameKeyboard.Swap(2, () => { order.Add("in 3"); return 3; }, h => { order.Add($"out {h}"); return false; });
        var s3 = GameKeyboard.Swap(3, () => { order.Add("in refused"); return 0; }, h => { order.Add($"out {h}"); return true; });
        line(s1 is { Hook: 2, Swapped: true, OldGone: false } && s2 is { Hook: 3, Swapped: true, OldGone: true } && s3 is { Hook: 3, Swapped: false }
             && string.Join(", ", order) == "in 2, out 1, in 3, out 2, in refused",
            $"the hook put in again (stand-ins): {string.Join(", ", order)}; hooks {s1.Hook}, {s2.Hook} (old already gone {s2.OldGone}), refused -> keeps {s3.Hook} " +
            "(expected in 2, out 1, in 3, out 2, in refused; 2, 3 True, 3)");

        // What a put-in-again writes (fed numbers and a clock): nothing for an ordinary one, a line at once when the old hook was already gone or a new
        // one refused, and one summary line an hour.
        var rlog = new ReinstallLog();
        const long H = 3_600_000;
        var quiet = Enumerable.Range(0, 240).Sum(i => rlog.Next("its timer", true, true, false, 0, 1_000 + i * 15_000L).Count); // an hour less 15 s
        var front = rlog.Next("Path of Exile 2's window came to the front", false, true, false, 0, 1_000 + 3_590_000).Count;
        var gone = rlog.Next("its timer", true, true, true, 1404, 1_000 + 3_595_000);
        var refused = rlog.Next("its timer", true, false, false, 8, 1_000 + 3_598_000);
        var summary = rlog.Next("its timer", true, true, false, 0, 1_000 + H);
        var after = rlog.Next("its timer", true, true, false, 0, 1_000 + H + 15_000).Count;
        line(quiet == 0 && front == 0 && gone.Count == 1 && gone[0].Contains("already gone (error 1404)") && refused.Count == 1 && summary.Count == 1
             && summary[0].Contains("put in again 243 time(s) (242 on its 15 s timer, 1 for the game") && summary[0].Contains("already gone 1 time(s)")
             && summary[0].Contains("refused a new one 1 time(s)") && after == 0,
            $"the put-in-again's log lines: 240 timer swaps over an hour and the game coming to the front -> {quiet + front} lines; the old one already gone -> " +
            $"\"{string.Join(" | ", gone)}\"; a new one refused -> {refused.Count} line; at the hour -> \"{string.Join(" | ", summary)}\"; 15 s later {after} " +
            "(expected 0, the gone line, 1, the summary, 0)");

        // Across a swap: the hot mic key held back (F9) - down, the same event again through the old hook, a repeat, up; then A twice through both hooks.
        var kb2 = new GameKeyboard { KeyHeldNow = _ => false, ClipboardCountNow = () => 0, IsGameWindow = _ => true };
        kb2.Keep(0x78, ModifierKeys.None);
        var downs = new ConcurrentQueue<GameKeyEvent>();
        var ups = new ConcurrentQueue<GameKeyEvent>();
        kb2.KeyDown += downs.Enqueue;
        kb2.KeyUp += ups.Enqueue;
        kb2.StartRaiserForCheck();
        var k1 = kb2.HookKey(0x100, 0x78, 0, 2000, game);
        GameKeyboard.Swap(5, () => 6, _ => true); // the hook's thread swaps between two keys: the keyboard's record of held keys is not touched
        var k2 = kb2.HookKey(0x100, 0x78, 0, 2000, game); // the same event, seen through the old hook
        var k3 = kb2.HookKey(0x100, 0x78, 0, 2033, game); // Windows' repeat
        var k4 = kb2.HookKey(0x101, 0x78, 0, 2100, game); // up
        var a1 = kb2.HookKey(0x100, 0x41, 0, 2200, game);
        var a2 = kb2.HookKey(0x100, 0x41, 0, 2200, game);
        await WaitFor(() => downs.Count >= 3 && ups.Count >= 1, 5);
        await Task.Delay(100);
        kb2.Stop();
        var f9 = downs.Where(k => k.VirtualKey == 0x78).Select(k => k.Repeat ? "repeat" : "down").ToList();
        line(k1 && k2 && k3 && k4 && !a1 && !a2 && string.Join(",", f9) == "down,repeat" && ups.Count == 1 && downs.Count(k => k.VirtualKey == 0x41) == 1,
            $"across a swap: F9 (kept) down {k1}, the same event again {k2}, repeat {k3}, up {k4} held back; raised F9 {string.Join(", ", f9)}, {ups.Count} up; " +
            $"A seen through both hooks raised {downs.Count(k => k.VirtualKey == 0x41)} time(s), passed on {!a1}/{!a2} " +
            "(expected all four held back; down, repeat; 1 up; A once, passed both times)");
    }

    /// <summary>What is remembered from before the game ran: only a definite "not the game", and the fullscreen warning looked at again per game process.</summary>
    static void DecisionLines(Action<bool, string> line)
    {
        var poe1 = GameWindow.NotGameIsDefinite("PathOfExile", @"C:\Games\Path of Exile\PathOfExile.exe", "Path of Exile");
        var noPath = GameWindow.NotGameIsDefinite("PathOfExileSteam", null, "Path of Exile 2");
        var noName = GameWindow.NotGameIsDefinite(null, @"C:\x\PathOfExileSteam.exe", "Path of Exile 2");
        var noTitle = GameWindow.NotGameIsDefinite("PathOfExileSteam", @"C:\x\PathOfExileSteam.exe", "");
        line(poe1 && !noPath && !noName && !noTitle,
            $"\"not the game\" remembered only when definite: a PoE1 window read whole {poe1}; its path unread {noPath}; its name unread {noName}; no title yet " +
            $"{noTitle} (expected True, False, False, False)");

        var notice = new FullscreenNotice();
        var reads = 0;
        bool? Read(bool? v) { reads++; return v; }
        var atStart = notice.Say(0, () => Read(false));    // switched on, no game, windowed
        var game1 = notice.Say(41, () => Read(true));      // the game starts after the app, set to exclusive fullscreen
        var game1Again = notice.Say(41, () => Read(true)); // the same game again (switched off and on)
        var game2 = notice.Say(42, () => Read(true));      // the game started again
        line(!atStart && game1 && !game1Again && game2 && reads == 3,
            $"the exclusive-fullscreen warning: at the switch-on, windowed {atStart}; a game started after the app, exclusive {game1}; the same game again " +
            $"{game1Again}; the game started again {game2}; {reads} reads of the game's settings (expected False, True, False, True; 3)");
    }

    /// <summary>
    /// Every Alt press that shows nothing writes one line naming where it stopped (AltOverlayMode's handlers driven with stand-ins: no hook, no key sent,
    /// no clipboard read, no game) - and the press that shows writes its "lines judged" line, its panel measured through GameWindow.ToDips on a panel
    /// never shown before.
    /// </summary>
    static async Task StopLinesAsync(Engine e, string? itemText, Action<bool, string> line, StringBuilder report)
    {
        IntPtr game = 0x1111, other = 0x2222, unjudged = 0x4444;
        long clock = 5_000_000;
        var lines = new List<string>();
        bool front = true, sendTaken = true, copies = true;
        uint clipboard = 3_000_000_000;
        string? text = null;
        Rect? area = new Rect(-24000, 0, 1920, 1080);
        var outside = new AltOverlayMode.Outside
        {
            GameInFront = () => front,
            FindGame = () => game,
            IsForeground = h => front && h == game,
            Foreground = () => front ? game : other,
            ProcessName = h => h == game || h == unjudged ? "PathOfExileSteam" : h == other ? "explorer" : "no window",
            NowMs = () => clock,
            ClipboardSequence = () => clipboard,
            SendCtrlC = () =>
            {
                if (sendTaken && copies) clipboard++;
                return sendTaken;
            },
            ReadText = () => Task.FromResult(text),
            ClientRectPx = _ => area,
            Detail = l => { lock (lines) lines.Add(l); },
        };
        var mode = AltOverlayMode.ForCheck(Dispatcher.CurrentDispatcher, e, outside);
        GameKeyEvent KeyOf(Key k, int vk, bool repeat = false, ModifierKeys mods = ModifierKeys.None) =>
            new(k, vk, front, repeat, mods, false, clipboard) { Foreground = front ? game : other };
        void AltDown(ModifierKeys mods = ModifierKeys.None) => mode.OnKeyDown(KeyOf(Key.LeftAlt, 0xA4, mods: mods));
        void AltRepeat() => mode.OnKeyDown(KeyOf(Key.LeftAlt, 0xA4, repeat: true));
        void AltUp() => mode.OnKeyUp(KeyOf(Key.LeftAlt, 0xA4));
        const string Secret = "NOT-HIS-TEXT-MARKER";

        async Task Press(string name, string expect, Func<Task> act, Func<bool>? also = null)
        {
            int before;
            lock (lines) before = lines.Count;
            await act();
            await Task.Delay(250);
            List<string> mine;
            lock (lines) mine = lines.Skip(before).ToList();
            var pass = mine.Count == 1 && mine[0].Contains(expect, StringComparison.Ordinal) && !mine[0].Contains(Secret, StringComparison.Ordinal)
                       && (also?.Invoke() ?? true);
            line(pass, $"{name}: {mine.Count} line(s) - {string.Join(" | ", mine.Select(l => $"\"{l}\""))} (expected one, with \"{expect}\")");
        }

        await Press("Alt with another program in front (and Windows' repeats), the first", "(in front: explorer) - 1 such press(es) with another program", async () =>
        {
            front = false;
            AltDown();
            AltRepeat();
            AltRepeat();
            await Task.Delay(300);
            AltUp();
            front = true;
        });
        // Two more presses with another program in front within the minute: counted, nothing written; the next past the minute says all three.
        int quietBefore;
        lock (lines) quietBefore = lines.Count;
        for (var i = 0; i < 2; i++)
        {
            front = false;
            clock += 5_000;
            AltDown();
            AltUp();
            front = true;
        }
        await Task.Delay(250);
        int quiet;
        lock (lines) quiet = lines.Count - quietBefore;
        line(quiet == 0, $"two more Alt presses with another program in front within the minute: {quiet} line(s) (expected 0 - counted for the next line)");
        await Press("Alt with another program in front, past the minute", "(in front: explorer) - 3 such press(es) with another program", async () =>
        {
            front = false;
            clock += 61_000;
            AltDown();
            AltUp();
            front = true;
            await Task.Delay(50);
        });
        // A Path of Exile process in front whose window was not judged Path of Exile 2's: a line every press, never folded in.
        for (var i = 0; i < 2; i++)
            await Press($"Alt over a Path of Exile process's window not judged the game, press {i + 1}", "(in front: PathOfExileSteam - a Path of Exile process", async () =>
            {
                mode.OnKeyDown(new GameKeyEvent(Key.LeftAlt, 0xA4, false, false, ModifierKeys.None, false, clipboard) { Foreground = unjudged });
                await Task.Delay(50);
                mode.OnKeyUp(new GameKeyEvent(Key.LeftAlt, 0xA4, false, false, ModifierKeys.None, false, clipboard) { Foreground = unjudged });
            });
        await Press("Ctrl+Alt over the game", "Alt held, but Ctrl was held with it", async () =>
        {
            AltDown(ModifierKeys.Control);
            await Task.Delay(300);
            AltUp();
        });
        await Press("an Alt tap", "Alt was let go within 150 ms (a tap)", async () =>
        {
            AltDown();
            await Task.Delay(40);
            AltUp();
            await Task.Delay(300);
        });
        await Press("Alt+Tab in the game", "another key (Tab) went down within 150 ms of Alt", async () =>
        {
            AltDown();
            await Task.Delay(40);
            mode.OnKeyDown(KeyOf(Key.Tab, 0x09));
            mode.OnKeyUp(KeyOf(Key.Tab, 0x09));
            await Task.Delay(300);
            AltUp();
        });
        await Press("the game left the front within the hold", "Path of Exile 2 was no longer the window in front 150 ms after Alt (in front: explorer)", async () =>
        {
            AltDown();
            front = false;
            await Task.Delay(350);
            front = true;
            AltUp();
        });
        await Press("the copy key refused by Windows", "Windows did not take the copy key", async () =>
        {
            sendTaken = false;
            AltDown();
            await Task.Delay(500);
            AltUp();
            sendTaken = true;
        });
        await Press("Alt over nothing", "no copy came from the game within 400 ms (the clipboard did not change)", async () =>
        {
            copies = false;
            AltDown();
            await Task.Delay(900);
            AltUp();
            copies = true;
        });
        var notItem = Secret + " a line he copied himself";
        await Press("a copy that is not an item", $"the copy was not an item ({notItem.Length} characters, not starting \"Item Class:\")", async () =>
        {
            text = notItem;
            AltDown();
            await Task.Delay(600);
            AltUp();
        });
        if (itemText is null)
        {
            line(false, "no copied-item file for the last two presses");
            mode.Stop();
            return;
        }
        await Press("the game's window with no area", "the panel could not be placed (the game's window has no area", async () =>
        {
            text = itemText;
            area = null;
            AltDown();
            await Task.Delay(900);
            AltUp();
            area = new Rect(-24000, 0, 1920, 1080);
        });
        var shown = false;
        var sourceBefore = true;
        Rect pane = default;
        await Press("Alt over an item, the panel never shown before (measured through GameWindow.ToDips)", "lines judged", async () =>
        {
            var panel = mode.PanelForCheck!;
            sourceBefore = PresentationSource.FromVisual(panel) != null;
            AltDown();
            AltRepeat();
            await WaitFor(() => panel.IsVisible, 3);
            AltRepeat();
            await Task.Delay(200);
            shown = panel.IsVisible;
            pane = panel.PaneAt;
            AltUp();
            await Task.Delay(200);
        }, () => !sourceBefore && shown && pane.Width > 0);
        report.AppendLine($"     that panel before the press: PresentationSource {(sourceBefore ? "present" : "none")}; it showed {shown}, its pane at " +
                          $"{pane.ToString(CultureInfo.InvariantCulture)} (the stand-in game at -24000 px, in this window's units)");
        mode.Stop();
    }

    static async Task<bool> WaitFor(Func<bool> condition, double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            await Task.Delay(25);
        }
        return condition();
    }

    /// <summary>The panel shown beside the pointer over a stand-in of the game; a picture of the game with it (and one of the panel alone) saved. Returns the
    /// pane's place inside the game.</summary>
    static async Task<Rect> Shot(AltOverlay panel, string outDir, string file, Rect game, Point pointerInGame, StringBuilder report)
    {
        var pointer = new Point(game.Left + pointerInGame.X, game.Top + pointerInGame.Y);
        panel.ShowBeside(game, pointer);
        await Task.Delay(150); // the window's first frame
        var shot = panel.Snapshot();
        var paneInGame = new Rect(panel.PaneAt.X - game.Left, panel.PaneAt.Y - game.Top, panel.PaneAt.Width, panel.PaneAt.Height);
        var windowInGame = new Point(panel.Left - game.Left, panel.Top - game.Top);
        var (w, h) = ((int)game.Width, (int)game.Height);
        var s = game.Height / 1080;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1C, 0x21, 0x19), Color.FromRgb(0x0E, 0x11, 0x0D), 70), null, new Rect(0, 0, w, h));
            Glow(dc, 0.30 * w, 0.70 * h, 900 * s, 520 * s, Color.FromArgb(0x8C, 70, 82, 52));
            Glow(dc, 0.75 * w, 0.35 * h, 700 * s, 500 * s, Color.FromArgb(0x8C, 60, 58, 44));
            // The item under the pointer (a stand-in: the game draws the real one, and its own item text, which the overlay does not cover the pointer of).
            var cell = 26 * s; // one inventory cell (about 52 at 1080p) round the pointer
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xCC, 0x20, 0x1C, 0x14)), new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0xD9, 0xD0, 0x70)), 1.5 * s),
                new Rect(pointerInGame.X - cell, pointerInGame.Y - cell, cell * 2, cell * 2), 4 * s, 4 * s);
            dc.DrawImage(shot, new Rect(windowInGame.X, windowInGame.Y, shot.PixelWidth, shot.PixelHeight));
            // The pointer.
            var arrow = new StreamGeometry();
            using (var g = arrow.Open())
            {
                g.BeginFigure(pointerInGame, true, true);
                g.LineTo(new Point(pointerInGame.X, pointerInGame.Y + 22 * s), true, false);
                g.LineTo(new Point(pointerInGame.X + 6 * s, pointerInGame.Y + 17 * s), true, false);
                g.LineTo(new Point(pointerInGame.X + 15 * s, pointerInGame.Y + 16 * s), true, false);
            }
            dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.2 * s), arrow);
            var label = new FormattedText("a stand-in for the game and the item under the pointer - the panel is drawn over the real one (Claude's check)",
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11 * s, new SolidColorBrush(Color.FromRgb(0x9A, 0x9D, 0xAB)), 1.0);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), null, new Rect(24 * s, h - 40 * s, label.Width + 24 * s, 22 * s), 11 * s, 11 * s);
            dc.DrawText(label, new Point(36 * s, h - 37 * s));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var path = Path.Combine(outDir, file + ".png");
        Save(bitmap, path);
        Save(shot, Path.Combine(outDir, file + "_panel.png"));
        report.AppendLine($"     picture {path} (game {w} x {h}, pointer {pointerInGame.X:0},{pointerInGame.Y:0}, pane {paneInGame.Width:0} x {paneInGame.Height:0} " +
                          $"at {paneInGame.X:0},{paneInGame.Y:0}, scale {panel.PanelScale:0.##}; shown {panel.IsVisible})");
        panel.Hide();
        return paneInGame;
    }

    static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    static void Glow(DrawingContext dc, double x, double y, double rx, double ry, Color colour)
    {
        var brush = new RadialGradientBrush(colour, Color.FromArgb(0, colour.R, colour.G, colour.B));
        brush.GradientStops[1].Offset = 0.7;
        dc.DrawEllipse(brush, null, new Point(x, y), rx, ry);
    }
}
