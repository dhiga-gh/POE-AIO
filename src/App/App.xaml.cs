using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace PoE2PriceTool.App;

public partial class App : Application
{
    /// <summary>Held while this copy runs: the one copy of the app (see OnStartup).</summary>
    Mutex? _oneCopy;

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    const int Restore = 9; // SW_RESTORE

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // The game's file readers' library (LibGGPK3) loads from the app's folder whatever the deps.json says - before any page asks for a picture.
        PoE2PriceTool.GameFiles.LibGgpkLoader.Ensure();
        // Every error is logged with what led to it (Dillon 12-06 01:27: "track the errors that happen so that we can resolve them easier").
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("app", "unhandled error on the window's thread", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("app", "unhandled error, the app is closing", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("app", "an error in background work that nothing waited for", args.Exception);
            args.SetObserved();
        };

        // --snapshot <file.png>: draw the window off-screen into a picture and close. --sample: fill a pretend tab with live listings.
        // --page <0-6>: open that page first (0 price check, 1 stash tabs, 2 crafting bases - refreshed first, 3 live search, 4 price monitor,
        // 5 compendium, 6 settings - the Compendium tab, 12-06, moved Settings from 5 to 6).
        // --shot <file.png> [--shot-after <s>]: a picture of the window as the screen shows it (the browser included) after s seconds (20), then close.
        // --copy <file.txt>: price the file's text as if it had been copied in the game.
        // --offscreen --quit-after <s>: run unseen and close after s seconds.
        // The three check runs (--snapshot, --shot, --offscreen) never listen to the clipboard and never start saved live searches, so a check Claude
        // runs beside his copy never prices his Ctrl+C a second time and never travels him (TestMode).
        // --campaign-check <sample log> <out folder> / --overlay-check <copied-item file or folder> <out folder>: Claude's checks of campaign mode and the
        // Alt overlay (Campaign/CampaignCheck.cs, Overlay/AltOverlayCheck.cs) - no main window, no one-copy check, no engine start; each ends the process.
        // --guide-check <rounds> <out folder>: Claude's check of the guide's reading (Campaign/GuideCheck.cs) - the same: only the guide's hidden browser.
        if (Campaign.CampaignCheck.StartIfAsked(e.Args) || Overlay.AltOverlayCheck.StartIfAsked(e.Args) || Campaign.GuideCheck.StartIfAsked(e.Args)) return;
        string? snapshot = null, copy = null, shot = null;
        var shotAfter = 20;
        var sample = false;
        var offscreen = false;
        int? page = null, quitAfter = null;
        for (var i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i] == "--snapshot" && i + 1 < e.Args.Length) snapshot = e.Args[++i];
            else if (e.Args[i] == "--sample") sample = true;
            else if (e.Args[i] == "--offscreen") offscreen = true;
            else if (e.Args[i] == "--copy" && i + 1 < e.Args.Length) copy = e.Args[++i];
            else if (e.Args[i] == "--page" && i + 1 < e.Args.Length && int.TryParse(e.Args[++i], out var p)) page = p;
            else if (e.Args[i] == "--shot" && i + 1 < e.Args.Length) shot = e.Args[++i];
            else if (e.Args[i] == "--shot-after" && i + 1 < e.Args.Length && int.TryParse(e.Args[++i], out var a)) shotAfter = a;
            else if (e.Args[i] == "--quit-after" && i + 1 < e.Args.Length && int.TryParse(e.Args[++i], out var q)) quitAfter = q;
        }
        var test = snapshot != null || shot != null || offscreen;

        // One copy at a time. VERIFIED 12-06: two copies ran at once, priced every Ctrl+C twice and each counted the other's searches as a stranger's,
        // which held its searches back. CLAUDE-CHOICE(one-copy): a second start brings the running copy's window to the front and closes.
        if (!test)
        {
            _oneCopy = new Mutex(true, @"Local\PoE2PriceTool.App.OneCopy", out var first);
            if (!first)
            {
                BringRunningCopyForward();
                Shutdown();
                return;
            }
        }

        var window = new MainWindow { SnapshotPath = snapshot, SampleTab = sample, StartPage = page, CopyFile = copy, ShotPath = shot, ShotAfter = shotAfter, TestMode = test };
        if (quitAfter is { } seconds)
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
            timer.Start();
        }
        if (snapshot != null || offscreen)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = 0;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            // POE2PT_WINDOW_SIZE=1500x850 (check runs only): the window at that size, to see a page where there is less room
            if (Environment.GetEnvironmentVariable("POE2PT_WINDOW_SIZE")?.Split('x') is [var w, var h] && double.TryParse(w, out var wide) && double.TryParse(h, out var high))
            {
                window.WindowState = WindowState.Normal;
                (window.Width, window.Height) = (wide, high);
            }
        }
        window.Show();
        // T57: the scroll measurement, check runs only with POE2PT_SCROLL_CHECK set (ScrollCheck.cs)
        if (test) ScrollCheck.StartIfAsked(window);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_oneCopy != null)
        {
            try { _oneCopy.ReleaseMutex(); } catch (ApplicationException) { }
            _oneCopy.Dispose();
        }
        base.OnExit(e);
    }

    static void BringRunningCopyForward()
    {
        var me = Environment.ProcessId;
        foreach (var other in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
        {
            if (other.Id == me || other.MainWindowHandle == IntPtr.Zero) continue;
            ShowWindow(other.MainWindowHandle, Restore);
            SetForegroundWindow(other.MainWindowHandle);
            return;
        }
    }
}
