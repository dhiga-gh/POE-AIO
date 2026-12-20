using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace PoE2PriceTool.App;

/// <summary>
/// T57 (Dillon 12-07 16:0x UTC: "I was selected into POE2 then moused over the AIO and then tried to scroll listings and it was very laggy"): Claude's
/// measurement of that scroll, check runs only (TestMode) with POE2PT_SCROLL_CHECK=&lt;out file&gt;. The window is never activated (the check runs'
/// --offscreen, or with POE2PT_SCROLL_EDGE one pixel column on a display under every other window); the wheel steps are scripted - a MouseWheel event raised on the price check's listings, never sent input. The plan
/// (POE2PT_SCROLL_PLAN, phases split by ';', each "kind:aurora:throttle[:stay]") runs POE2PT_SCROLL_ROUNDS times, interleaved, each phase
/// POE2PT_SCROLL_SECONDS long with a step every POE2PT_SCROLL_STEP_MS: kind idle | scroll; aurora as | moving | held | hidden | noblur; throttle as |
/// system | off | on (power throttling of the process's execution speed); stay as | on | off (the Settings switch "stays active when not clicked",
/// through the app's own MainWindow.ApplyStayActive). Each phase writes one JSON line: the frames' intervals (scroll phases only - a frame handler is
/// attached for them), the steps made, the UI thread's and the other threads' CPU time (the render thread is among the others) and the process's GPU
/// time from the "GPU Engine" counters (read only). Then the window closes.
/// CLAUDE-CHOICE(scroll-check-hook): a check-run hook in its own file, started from App.xaml.cs | IMPLIES: his app (never TestMode) never runs it.
/// </summary>
static class ScrollCheck
{
    public static void StartIfAsked(MainWindow window)
    {
        if (!window.TestMode || Environment.GetEnvironmentVariable("POE2PT_SCROLL_CHECK") is not { Length: > 0 } outFile) return;
        _ = RunAsync(window, outFile);
    }

    static int Env(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;

    static async Task RunAsync(MainWindow w, string outFile)
    {
        var plan = (Environment.GetEnvironmentVariable("POE2PT_SCROLL_PLAN") ?? "idle:moving:as;idle:held:as;scroll:moving:as;scroll:held:as")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rounds = Env("POE2PT_SCROLL_ROUNDS", 3);
        var seconds = Env("POE2PT_SCROLL_SECONDS", 6);
        var stepMs = Env("POE2PT_SCROLL_STEP_MS", 33);
        var startWait = Env("POE2PT_SCROLL_START_S", 20);
        void Write(object line) => File.AppendAllText(outFile, JsonSerializer.Serialize(line) + Environment.NewLine);

        // the fixture's listings drawn (POE2PT_CHECK_FIXTURE), then a quiet start (the start's loading is over)
        var waited = Stopwatch.StartNew();
        if (Environment.GetEnvironmentVariable("POE2PT_CHECK_FIXTURE") is { Length: > 0 })
            while (w.CheckListings.Children.Count < 3 && waited.Elapsed.TotalSeconds < 120) await Task.Delay(500);
        await Task.Delay(TimeSpan.FromSeconds(startWait));
        if (w.CheckListings.Parent is not ScrollViewer viewer)
        {
            Write(new { error = "the listings have no ScrollViewer" });
            w.Close();
            return;
        }
        // POE2PT_SCROLL_EDGE=<x>: the window moved so that only its right-most pixel column is on a display, at x (screen pixels), and put under every
        // other window - never activated. VERIFIED (round 17): a window wholly off every display is drawn in software - the process's GPU 3D time did not
        // move in a 3 s scroll - which is not his case; on a display's edge it is drawn by the GPU, as his is.
        // CLAUDE-CHOICE(scroll-check-edge): the measured window has one pixel column on a display, under every other window, never activated | IMPLIES:
        // the measurement is of GPU drawing as in his app; nothing shows over his game (at most that one column of the left display, under his windows).
        if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_SCROLL_EDGE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var edgeX)
            && PresentationSource.FromVisual(w) is System.Windows.Interop.HwndSource source && GetWindowRect(source.Handle, out var rect))
        {
            SetWindowPos(source.Handle, new IntPtr(1) /* HWND_BOTTOM */, edgeX - (rect.Right - rect.Left) + 1, 0, 0, 0, 0x0001 | 0x0010 /* NOSIZE | NOACTIVATE */);
            await Task.Delay(3000);
            // POE2PT_SCROLL_PRINT=<png>: the window as the GPU drew it (PrintWindow, the window on the display's edge), to compare the aurora's look
            // POE2PT_SCROLL_PRINT_AT=<s>: the waves held where they are at the motion's second s first (9: wave A at its largest swell, 1.2)
            if (double.TryParse(Environment.GetEnvironmentVariable("POE2PT_SCROLL_PRINT_AT"), NumberStyles.Float, CultureInfo.InvariantCulture, out var printAt))
            {
                w.Backdrop.Held = true;
                w.Backdrop.ShowAtForCheck(printAt);
                await Task.Delay(1500);
            }
            if (Environment.GetEnvironmentVariable("POE2PT_SCROLL_PRINT") is { Length: > 0 } print) PrintTo(source.Handle, print);
        }
        var aurora = w.Backdrop;
        var blurA = aurora.WaveA.Effect;
        var blurB = aurora.WaveB.Effect;
        Write(new { start = DateTime.UtcNow.ToString("O"), listings = w.CheckListings.Children.Count, scrollable = viewer.ScrollableHeight, viewport = viewer.ViewportHeight,
            window = $"{w.ActualWidth}x{w.ActualHeight}", active = w.IsActive, tier = RenderCapability.Tier >> 16, place = WindowPlace(w),
            foreground = GetForegroundWindow() == (PresentationSource.FromVisual(w) as System.Windows.Interop.HwndSource)?.Handle, plan, rounds, seconds, stepMs });

        for (var round = 1; round <= rounds; round++)
            foreach (var phase in plan)
            {
                var parts = phase.Split(':');
                var kind = parts[0];
                var look = parts.Length > 1 ? parts[1] : "as";
                var throttle = parts.Length > 2 ? parts[2] : "as";
                var stay = parts.Length > 3 ? parts[3] : "as";
                // the phase's settings
                if (stay is "on" or "off") StayActiveForCheck(w, stay == "on");
                if (look != "as")
                {
                    aurora.Visibility = look == "hidden" ? Visibility.Hidden : Visibility.Visible;
                    aurora.WaveA.Effect = look == "noblur" ? null : blurA;
                    aurora.WaveB.Effect = look == "noblur" ? null : blurB;
                    aurora.Held = look is "held" or "hidden";
                }
                if (throttle != "as") ThrottleForCheck(throttle);
                viewer.ScrollToVerticalOffset(0);
                await Task.Delay(1500); // settle

                var frames = new List<double>();
                TimeSpan? lastFrame = null;
                void OnFrame(object? s, EventArgs e)
                {
                    var at = ((RenderingEventArgs)e).RenderingTime;
                    if (lastFrame is { } last && at != last) frames.Add((at - last).TotalMilliseconds);
                    if (lastFrame != at) lastFrame = at;
                }
                var where0 = aurora.Where();
                var gpu0 = GpuMs();
                var ui0 = UiThreadMs();
                var all0 = Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;
                var t0 = DateTime.UtcNow;
                var clock = Stopwatch.StartNew();
                var steps = 0;
                var planned = 0;
                var moved = 0.0;
                var down = true;
                var stepGaps = new List<double>();
                if (kind == "scroll")
                {
                    CompositionTarget.Rendering += OnFrame;
                    var done = new TaskCompletionSource();
                    var lastStep = Stopwatch.StartNew();
                    var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(stepMs) };
                    timer.Tick += (_, _) =>
                    {
                        if (clock.Elapsed.TotalSeconds >= seconds) { timer.Stop(); done.TrySetResult(); return; }
                        stepGaps.Add(lastStep.Elapsed.TotalMilliseconds);
                        lastStep.Restart();
                        if (down && viewer.VerticalOffset >= viewer.ScrollableHeight - 1) down = false;
                        else if (!down && viewer.VerticalOffset <= 0) down = true;
                        var before = viewer.VerticalOffset;
                        viewer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, down ? -120 : 120) { RoutedEvent = UIElement.MouseWheelEvent, Source = viewer });
                        viewer.UpdateLayout();
                        moved += Math.Abs(viewer.VerticalOffset - before);
                        steps++;
                    };
                    timer.Start();
                    await done.Task;
                    CompositionTarget.Rendering -= OnFrame;
                    planned = (int)(seconds * 1000.0 / stepMs);
                }
                else await Task.Delay(TimeSpan.FromSeconds(seconds));
                var wall = clock.Elapsed.TotalMilliseconds;
                var gpu1 = GpuMs();
                var ui = UiThreadMs() - ui0;
                var all = Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds - all0;
                frames.Sort();
                stepGaps.Sort();
                double Pct(List<double> list, double p) => list.Count == 0 ? 0 : list[Math.Min(list.Count - 1, (int)Math.Floor(p * list.Count))];
                Write(new
                {
                    round, phase, kind, look, throttle, stay, where0, where1 = aurora.Where(), gpuSeen = _gpuNote, at = t0.ToString("O"), wallMs = Math.Round(wall),
                    steps, planned, movedPx = Math.Round(moved), stepGapMedian = Math.Round(Pct(stepGaps, 0.5), 1), stepGapP95 = Math.Round(Pct(stepGaps, 0.95), 1),
                    stepGapMax = Math.Round(stepGaps.Count == 0 ? 0 : stepGaps[^1], 1),
                    frames = frames.Count, frameMedian = Math.Round(Pct(frames, 0.5), 1), frameP95 = Math.Round(Pct(frames, 0.95), 1),
                    frameMax = Math.Round(frames.Count == 0 ? 0 : frames[^1], 1), framesOver25 = frames.Count(f => f > 25), framesOver50 = frames.Count(f => f > 50),
                    uiCpuMs = Math.Round(ui), otherCpuMs = Math.Round(all - ui), cpuCorePct = Math.Round(100 * all / wall, 2),
                    gpu3dMs = Math.Round(gpu1.ThreeD - gpu0.ThreeD), gpuAllMs = Math.Round(gpu1.All - gpu0.All),
                    gpu3dPct = Math.Round(100 * (gpu1.ThreeD - gpu0.ThreeD) / wall, 2), gpuMsPerStep = steps == 0 ? 0 : Math.Round((gpu1.ThreeD - gpu0.ThreeD) / steps, 3),
                });
            }
        aurora.WaveA.Effect = blurA;
        aurora.WaveB.Effect = blurB;
        Write(new { end = DateTime.UtcNow.ToString("O") });
        w.Close();
    }

    /// <summary>The Settings switch's own path, when the build has it (round 17, T67).</summary>
    static void StayActiveForCheck(MainWindow w, bool on)
    {
        ThrottleForCheck(on ? "off" : "system");
        w.ApplyStayActive(on);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    static void PrintTo(IntPtr hwnd, string path)
    {
        GetWindowRect(hwnd, out var r);
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, r.Right - r.Left, r.Bottom - r.Top);
        var old = SelectObject(dc, bitmap);
        PrintWindow(hwnd, dc, 2 /* PW_RENDERFULLCONTENT */);
        SelectObject(dc, old);
        try
        {
            var picture = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using var file = File.Create(path);
            encoder.Save(file);
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    static string WindowPlace(Window w) =>
        PresentationSource.FromVisual(w) is System.Windows.Interop.HwndSource s && GetWindowRect(s.Handle, out var r) ? $"{r.Left},{r.Top} to {r.Right},{r.Bottom}" : "?";

    // ---- power throttling (execution speed), for the check's "throttle": the app's own PowerThrottling ----

    static void ThrottleForCheck(string how) => PowerThrottling.Set(how switch { "off" => PowerThrottling.Mode.Off, "on" => PowerThrottling.Mode.On, _ => PowerThrottling.Mode.System });

    // ---- the UI thread's CPU time ----

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

    static double UiThreadMs() => GetThreadTimes(GetCurrentThread(), out _, out _, out var k, out var u) ? (k + u) / 10_000.0 : 0;

    // ---- the process's GPU time: the "GPU Engine" counters' Running Time (100 ns units), read only ----

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetRawCounterArray(IntPtr counter, ref uint bufferSize, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Sequential)]
    struct RawCounter { public uint Status; public uint TimeLow; public uint TimeHigh; public long First; public long Second; public uint Multi; }

    [StructLayout(LayoutKind.Sequential)]
    struct RawItem { public IntPtr Name; public RawCounter Raw; }

    static string _gpuNote = "";

    static (double ThreeD, double All) GpuMs()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out var query) is var open and not 0) { _gpuNote = $"open {open:X}"; return (0, 0); }
        try
        {
            if (PdhAddEnglishCounter(query, @"\GPU Engine(*)\Running Time", IntPtr.Zero, out var counter) != 0) return (0, 0);
            if (PdhCollectQueryData(query) is var col and not 0) { _gpuNote = $"collect {col:X}"; return (0, 0); }
            uint size = 0;
            var first = PdhGetRawCounterArray(counter, ref size, out _, IntPtr.Zero);
            if (size == 0) { _gpuNote = $"size 0 ({first:X})"; return (0, 0); }
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetRawCounterArray(counter, ref size, out var count, buffer) is var get and not 0) { _gpuNote = $"get {get:X}"; return (0, 0); }
                var me = $"pid_{Environment.ProcessId}_";
                var mine = 0;
                double threeD = 0, all = 0;
                var itemSize = Marshal.SizeOf<RawItem>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<RawItem>(buffer + i * itemSize);
                    var name = Marshal.PtrToStringUni(item.Name) ?? "";
                    if (!name.StartsWith(me, StringComparison.Ordinal)) continue;
                    mine++;
                    var ms = item.Raw.First / 10_000.0;
                    all += ms;
                    if (name.EndsWith("engtype_3D", StringComparison.Ordinal)) threeD += ms;
                }
                _gpuNote = $"{count} engines, {mine} of them this process's";
                return (threeD, all);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { PdhCloseQuery(query); }
    }
}
