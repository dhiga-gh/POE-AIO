using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The animation pass's check pictures (Claude's check runs only - TestMode; the player's app never has it).
/// CLAUDE-CHOICE(anim-check-shots): POE2PT_ANIM_SHOT=&lt;kind&gt;[:&lt;ms&gt;] makes one motion at POE2PT_ANIM_AT seconds after the window loads (50 unless
/// set) and pictures it `ms` after it starts (90 unless set) - every animation running then is held at that moment (Theme.Motion.CaptureNext), drawn, and
/// let go; the pictures go to POE2PT_ANIM_DIR as anim_&lt;kind&gt;_before.png, anim_&lt;kind&gt;_&lt;ms&gt;ms.png (anim_..._perf.png in Performance mode, where
/// no motion runs and the picture is the end at once) and anim_&lt;kind&gt;_end.png. The kinds:
///   tab          the page after the one shown is selected (UAN1: the page's fade and slide, the underline's slide);
///   popup        Settings opens (UAN2: the backdrop dims in, the card grows);
///   dialog       "Prices across the top" opens (UAN2 for Dialog()'s pop-ups), and is closed after its pictures;
///   dialogclose  the same pop-up opens, rests, and closes - the picture is its fading picture (popup-close-ghost);
///   list         the price check shown is drawn again with its listings forgotten (UAN5) - needs POE2PT_CHECK_FIXTURE;
///   number       the header switch goes to its next way (UAN7: the tiles' figures cross-fade);
///   stashredraw  (the stash page, POE2PT_STASH_FIXTURE) the tabs list drawn again keeping its tab - nothing may slide (fix F1);
///   stashswitch  (the same) the next tab picked - the stash card slides as before (F1's control);
///   idle         (no picture) nothing done - the motions running 8 s after, as busy and pulse log them (their baseline)
///   busy         (no picture) the price check shown is drawn as "Pricing ..." (the waiting bar) for 1.5 s, then with its price again - for the CPU line
///                after a price arrives (fix F2) - needs POE2PT_CHECK_FIXTURE;
///   pulse        (no picture) the first search tab's live dots pulse, 2 s later the window is minimised (the CPU line while minimised, fix F3) and 10 s
///                after the trigger restored (the pulse running again is logged);
///   lineadd      (POE2PT_CHECK_FIXTURE) a made-up "+60 total maximum Life" line added to the check shown, as "+ Add pseudo lines" adds one (T166:
///                the new line grows in, slides 10 px and is lit);
///   linechange   (the same) the check's first numbered line of its own given one more, through his line edit (ApplyLineEdit; T166: the line is lit);
///   linegone     (the same) the check's first line with a ✕ taken off, through its ✕ (RemoveOwnLine; T166: the line folds away);
///   checkswitch  (the same) the next check in the list picked (T166: the check slides in from its side);
///   browser      Item search is selected and 0.5 s and 1.5 s later the browser's own window (its HWND, where Windows draws it) and BrowserHost are read
///                and logged with the difference in px (fix F4).
/// The trigger runs in its own turn of the window's thread, 0.25 s after the "before" picture (the fix G1: the picture is not in the motion's turn);
/// POE2PT_ANIM_SAME_TURN=1 puts it back in the picture's turn (the earlier hook, to show the difference). Every trigger logs the first four frames after
/// it: how long after the trigger each was drawn and where the running motions' clocks stood.
/// | IMPLIES: nothing is saved but the pictures and log lines; nothing is searched (the pop-ups are only opened and closed).
/// </summary>
public partial class MainWindow
{
    void AnimCheckShots()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_ANIM_SHOT") is not { Length: > 0 } ask) return;
        var parts = ask.Split(':');
        var kind = parts[0].Trim().ToLowerInvariant();
        var ms = parts.Length > 1 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 90;
        var at = double.TryParse(Environment.GetEnvironmentVariable("POE2PT_ANIM_AT"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var a) ? a : 50;
        var dir = Environment.GetEnvironmentVariable("POE2PT_ANIM_DIR") is { Length: > 0 } d ? d : Path.Combine(Path.GetTempPath(), "poe2pt_anim");
        var sameTurn = Environment.GetEnvironmentVariable("POE2PT_ANIM_SAME_TURN") == "1";
        var pictured = kind is not ("busy" or "pulse" or "browser" or "idle");
        Directory.CreateDirectory(dir);
        var perf = Theme.Motion.Limited ? "_perf" : "";
        string FileFor(string what) => Path.Combine(dir, $"anim_{kind}_{what}.png");
        if (kind == "browser" && Environment.GetEnvironmentVariable("POE2PT_ANIM_BROWSER_SLIDE") == "1") Theme.Motion.CheckSlideBrowser = true; // R4
        if (kind == "cardreopen")
        {
            // R1: a Compendium card picked, then closed with its X, before the "before" picture; the trigger opens the same card again.
            After(at - 3, () => Pages.SelectedItem = CompendiumPage);
            After(at - 2, () => Log.Info($"Animation check cardreopen: picked \"{(CompendiumPage.Content as Compendium.CompendiumView)?.CheckReopenStep(0)}\""));
            After(at - 1, () => Log.Info($"Animation check cardreopen: {(CompendiumPage.Content as Compendium.CompendiumView)?.CheckReopenStep(1)}"));
        }
        After(at, () =>
        {
            if (pictured) AnimPicture(this, FileFor("before" + perf));
            if (sameTurn) Trigger();
            else After(0.25, Trigger, relative: true);
        });

        void Trigger()
        {
            var taken = false;
            var motionKind = kind switch { "dialog" => "popup", "dialogclose" => "popout", "stashredraw" or "stashswitch" or "cardreopen" or "checkswitch" => "switch", "lineadd" => "expand", "linechange" => "lit", "linegone" => "fold", _ => kind };
            if (pictured)
                Theme.Motion.CaptureNext(motionKind, ms, (moved, held) =>
                {
                    taken = true;
                    var win = moved as Window ?? Window.GetWindow(moved);
                    AnimPicture(win is null || ReferenceEquals(win, this) ? this : (Visual)win, FileFor($"{ms:0}ms{perf}"));
                    Log.Info($"Animation check {kind}: pictured {ms:0} ms in, {held} animations held at that moment ({moved.GetType().Name} moved): {Theme.Motion.LiveClockTimes()}");
                });
            LogFrames(kind);
            Window? dialog = null;
            switch (kind)
            {
                case "tab":
                    var from = Pages.SelectedIndex;
                    for (var i = 1; i < Pages.Items.Count; i++)
                        if (Pages.Items[(from + i) % Pages.Items.Count] is TabItem { Visibility: Visibility.Visible, IsEnabled: true } next)
                        {
                            Log.Info($"Animation check tab: page {from} -> {Pages.Items.IndexOf(next)}");
                            Pages.SelectedItem = next;
                            break;
                        }
                    break;
                case "popup":
                    OpenSettings();
                    break;
                case "dialog" or "dialogclose":
                    // The pop-up is modal: opened after this tick, so the timers below keep running in its loop.
                    EventManager.RegisterClassHandler(typeof(Window), LoadedEvent, new RoutedEventHandler((s, _) =>
                    {
                        if (s is Window w && w.Title == "Prices across the top") dialog = w;
                    }));
                    if (kind == "dialogclose") Theme.Motion.CaptureNext("never", 0, (_, _) => { }); // the opening is not the picture
                    Dispatcher.BeginInvoke(() => EditPrices_Click(this, new RoutedEventArgs()));
                    if (kind == "dialogclose")
                        After(0.8, () =>
                        {
                            Theme.Motion.CaptureNext("popout", ms, (moved, held) =>
                            {
                                taken = true;
                                AnimPicture(moved as Window ?? (Visual)this, FileFor($"{ms:0}ms{perf}"));
                                Log.Info($"Animation check dialogclose: the closing picture {ms:0} ms in, {held} animations held");
                            });
                            dialog?.Close();
                        }, relative: true);
                    break;
                case "list":
                    Theme.Motion.Forget("check listings");
                    var shown = CheckList.SelectedItem;
                    CheckList.SelectedItem = null;
                    CheckList.SelectedItem = shown;
                    Log.Info($"Animation check list: the check shown drawn again ({(shown is null ? "none shown - set POE2PT_CHECK_FIXTURE" : "listings forgotten")})");
                    break;
                case "number":
                    var way = HeaderViewPerButton.FontWeight == FontWeights.SemiBold ? HeaderViewRatioButton : HeaderViewPerButton;
                    HeaderView_Click(way, new RoutedEventArgs());
                    break;
                case "busy":
                    if (CheckList.SelectedItem is not CheckEntry entry)
                    {
                        Log.Info("Animation check busy: no check shown - set POE2PT_CHECK_FIXTURE");
                        break;
                    }
                    entry.Busy = true;
                    ShowCheckPrice(entry);
                    Log.Info("Animation check busy: \"Pricing ...\" shown with its waiting bar");
                    After(1.5, () =>
                    {
                        entry.Busy = false;
                        ShowCheckPrice(entry);
                        Log.Info("Animation check busy: the price shown again (the waiting bar gone from the window)");
                    }, relative: true);
                    LogMotionState(kind);
                    break;
                case "pulse":
                    if (_liveTabs.Values.FirstOrDefault() is not { } t)
                    {
                        Log.Info("Animation check pulse: no search tab (live-searches.json needs one)");
                        break;
                    }
                    Theme.Motion.Pulse(true, t.Dot, t.HeaderDot);
                    Log.Info($"Animation check pulse: \"{t.Run.Spec.Name}\"'s dots pulsing");
                    After(2, () =>
                    {
                        WindowState = WindowState.Minimized;
                        Log.Info($"Animation check pulse: the window minimised ({WindowState})");
                    }, relative: true);
                    LogMotionState(kind);
                    After(10, () => // F3: restored, the pulse starts again
                    {
                        WindowState = WindowState.Normal;
                        After(0.5, () => Log.Info($"Animation check pulse: the window restored ({WindowState}): {Theme.Motion.LoopCounts()}"), relative: true);
                    }, relative: true);
                    break;
                case "stashredraw":
                    Log.Info($"Animation check stashredraw: the tabs list drawn again, \"{(TabList.SelectedItem as TabRow)?.Tab.Name}\" kept (F1: nothing should slide)");
                    ShowTabs(keepSelection: true);
                    break;
                case "stashswitch":
                    if (TabList.Items.Count > 1) TabList.SelectedIndex = (TabList.SelectedIndex + 1) % TabList.Items.Count;
                    Log.Info($"Animation check stashswitch: another tab picked, \"{(TabList.SelectedItem as TabRow)?.Tab.Name}\" (the slide F1 keeps)");
                    break;
                case "cardreopen":
                    Log.Info($"Animation check cardreopen: the same card opened again, \"{(CompendiumPage.Content as Compendium.CompendiumView)?.CheckReopenStep(2)}\" (R1: it slides in)");
                    break;
                case "lineadd" or "linechange" or "linegone":
                    if (CheckList.SelectedItem is not CheckEntry shownEntry)
                    {
                        Log.Info($"Animation check {kind}: no check shown - set POE2PT_CHECK_FIXTURE");
                        break;
                    }
                    if (kind == "lineadd")
                    {
                        var added = new ItemMod { Kind = "pseudo", Text = "+60 total maximum Life", StatId = "pseudo.pseudo_total_life", ByYou = true };
                        shownEntry.Item.Mods.Add(added);
                        shownEntry.Added.Add(NotableMatcher.TickKey(added));
                        MarkChanged(shownEntry);
                        Log.Info($"Animation check lineadd: \"{added.Text}\" added");
                    }
                    else if (kind == "linechange" && shownEntry.Item.Mods.FirstOrDefault(m => m is { StatId: not null, ByYou: false } && System.Text.RegularExpressions.Regex.IsMatch(m.Text, @"\d")) is { } numbered)
                    {
                        var more = new System.Text.RegularExpressions.Regex(@"\d+").Replace(numbered.Text, n => (int.Parse(n.Value) + 1).ToString(), 1);
                        ApplyLineEdit(shownEntry, numbered, more);
                        Log.Info($"Animation check linechange: \"{numbered.Text}\" -> \"{more}\"");
                    }
                    else if (kind == "linegone" && shownEntry.Item.Mods.FirstOrDefault(m => !m.ByYou && CanTakeOff(shownEntry.Item, m)) is { } off)
                    {
                        RemoveOwnLine(shownEntry, off);
                        Log.Info($"Animation check linegone: \"{off.Text}\" taken off");
                    }
                    else Log.Info($"Animation check {kind}: no line of the check shown to do it to");
                    break;
                case "checkswitch":
                    if (CheckList.Items.Count > 1) CheckList.SelectedIndex = (CheckList.SelectedIndex + 1) % CheckList.Items.Count;
                    Log.Info($"Animation check checkswitch: check {CheckList.SelectedIndex} of {CheckList.Items.Count} picked");
                    break;
                case "idle":
                    LogMotionState(kind); // nothing done: what runs by itself (F2 / F3's baseline)
                    break;
                case "browser":
                    Pages.SelectedItem = LivePage;
                    foreach (var later in new[] { 0.1, 0.5, 1.5 }) // 0.1 s: while the page still fades in (180 ms)
                        After(later, () => LogBrowserPlace(later), relative: true);
                    break;
            }
            if (!pictured) return;
            // Performance mode (or a motion that did not start): the picture at the same moment, to show there is no in-between frame.
            // R2 (the re-check): the deadline is at least 0.6 s, and waits on (up to 2 s more) while a motion still waits for its first draw or its picture is
            // not yet taken - a Dialog()'s first layout can take 300 ms; then the end picture, 0.6 s later.
            var waited = 0;
            void Deadline()
            {
                if (taken) { EndPicture(); return; }
                if ((Theme.Motion.StartsWaiting > 0 || Theme.Motion.CaptureWaiting) && waited++ < 20)
                {
                    After(0.1, Deadline, relative: true);
                    return;
                }
                var win = dialog is { IsLoaded: true } ? dialog : null;
                AnimPicture(win is null ? this : (Visual)win, FileFor($"{ms:0}ms{perf}"));
                Log.Info($"Animation check {kind}: no motion ran (Performance mode {(Theme.Motion.Limited ? "on" : "off")}) - pictured as it is; Motion's clocks: {Theme.Motion.LiveClockTimes()}");
                EndPicture();
            }
            void EndPicture() => After(0.6, () =>
            {
                AnimPicture(dialog is { IsLoaded: true } ? dialog : (Visual)this, FileFor("end" + perf));
                if (kind == "dialog") dialog?.Close();
            }, relative: true);
            After((kind == "dialogclose" ? 0.8 : 0) + Math.Max(0.6, ms / 1000 + 0.3), Deadline, relative: true);
        }
    }

    /// <summary>The first four frames after a trigger: when each was drawn after it, and the running motions' clocks then (the fix G1's evidence).</summary>
    static void LogFrames(string kind)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var frames = 0;
        void OnFrame(object? sender, EventArgs e)
        {
            Log.Info($"Animation check {kind}: frame {++frames} at {watch.Elapsed.TotalMilliseconds:0} ms after the trigger; motions' clocks: {Theme.Motion.LiveClockTimes()}");
            if (frames >= 4) CompositionTarget.Rendering -= OnFrame;
        }
        CompositionTarget.Rendering += OnFrame;
    }

    /// <summary>
    /// 8 s after the trigger (busy, pulse, idle: F2 / F3's evidence beside the CPU line): Motion's repeating motions wished on and running, Motion's
    /// clocks running, and the window's elements with an animation on them. (Not a frame count: a handler on CompositionTarget.Rendering itself makes WPF
    /// draw every frame - an earlier try counted 66 a second in every case, idle too.)
    /// </summary>
    void LogMotionState(string kind) =>
        After(8, () => Log.Info($"Animation check {kind}: 8 s after the trigger (window {WindowState}): {Theme.Motion.LoopCounts()}; Motion's clocks running: "
            + $"{Theme.Motion.LiveClockTimes()}; animated in the window now: {AnimatedNow(this)}"), relative: true);

    /// <summary>The elements of a tree with an animation on them now, by type and name (LogMotionState' log: what keeps WPF's clock ticking).</summary>
    static string AnimatedNow(DependencyObject root)
    {
        var found = new List<string>();
        void Walk(DependencyObject at)
        {
            if (at is UIElement { HasAnimatedProperties: true } el) found.Add(el.GetType().Name + (el is FrameworkElement { Name: { Length: > 0 } n } ? ":" + n : ""));
            if (at is not Visual and not System.Windows.Media.Media3D.Visual3D) return;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i));
        }
        Walk(root);
        return found.Count == 0 ? "none" : string.Join(", ", found.GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key));
    }

    /// <summary>Where Windows has the browser's own window and where BrowserHost is, on the screen, and the difference (the fix F4's check).</summary>
    void LogBrowserPlace(double seconds)
    {
        if (_browser is not { } view || view.Handle == IntPtr.Zero)
        {
            Log.Info($"Animation check browser at {seconds:0.0} s: no browser window yet");
            return;
        }
        GetWindowRect(view.Handle, out var r);
        var dpi = VisualTreeHelper.GetDpi(this);
        var host = BrowserHost.PointToScreen(new Point(BrowserHost.BorderThickness.Left, BrowserHost.BorderThickness.Top));
        var wpf = view.PointToScreen(new Point(0, 0));
        Log.Info($"Animation check browser at {seconds:0.0} s: its window at ({r.Left}, {r.Top}) {r.Right - r.Left} x {r.Bottom - r.Top} px; " +
                 $"BrowserHost's inside at ({host.X:0}, {host.Y:0}); the browser as WPF places it ({wpf.X:0}, {wpf.Y:0}); " +
                 $"difference window - BrowserHost ({r.Left - host.X:0}, {r.Top - host.Y:0}) px (dpi x{dpi.DpiScaleX:0.##})");
    }

    /// <summary>Runs `act` `seconds` after the window loaded (or, relative, after now).</summary>
    void After(double seconds, Action act, bool relative = false)
    {
        var start = relative ? DateTime.UtcNow : _animShotStart ??= DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if ((DateTime.UtcNow - start).TotalSeconds < seconds) return;
            timer.Stop();
            act();
        };
        timer.Start();
    }

    DateTime? _animShotStart;

    /// <summary>A picture of a window (or the main window's Root, the aurora included) as WPF draws it now.</summary>
    static void AnimPicture(Visual what, string path)
    {
        var size = what switch { Window w => new Size(w.ActualWidth, w.ActualHeight), FrameworkElement f => new Size(f.ActualWidth, f.ActualHeight), _ => new Size() };
        if (size.Width < 1 || size.Height < 1) return;
        var dpi = VisualTreeHelper.GetDpi(what);
        if (what is UIElement u) u.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Round(size.Width * dpi.DpiScaleX), (int)Math.Round(size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(what);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
        Log.Info($"Animation check picture: {path}");
    }
}
