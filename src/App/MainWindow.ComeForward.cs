using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PoE2PriceTool.App;

/// <summary>
/// A price check brings the window to the front. Dillon 12-14: "Can you make it so that when I price check it comes to the front" / "like if its behind
/// a window".
/// HOW: the window is put above every other ordinary window (made topmost for a moment, then ordinary again - Windows lets a program reorder its own
/// windows at any time) without being activated, so the keyboard stays where it was. Windows refuses to hand the keyboard to a program in the
/// background (it blinks the taskbar instead), and the game must keep it for the next Ctrl+C.
/// CLAUDE-CHOICE(front-keeps-keyboard): the window comes up in front but the game (or whatever he was in) keeps the keyboard | IMPLIES: the next Ctrl+C
/// in the game works at once; a click on the app is needed to type in it.
/// CLAUDE-CHOICE(front-not-minimized): a minimized window stays minimized | IMPLIES: minimizing the app keeps it out of the way while pricing; his words
/// name a window behind another one.
/// CLAUDE-CHOICE(front-every-copy): every copied item does it, with no switch in Settings | IMPLIES: an app on the game's own screen covers the game
/// until the game is clicked.
/// </summary>
public partial class MainWindow
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr hwnd);

    static readonly IntPtr HwndTopmost = new(-1), HwndNotTopmost = new(-2), HwndBottom = new(1);
    const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;

    /// <summary>The window above every ordinary window, the keyboard left where it is (front-keeps-keyboard); nothing when minimized.</summary>
    void ComeForward()
    {
        if (WindowState == WindowState.Minimized) return; // front-not-minimized
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        const uint flags = SwpNoSize | SwpNoMove | SwpNoActivate;
        if (!SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, flags) || !SetWindowPos(handle, HwndNotTopmost, 0, 0, 0, 0, flags))
            Log.Warn($"Price check: the window could not be brought to the front (Windows error {Marshal.GetLastWin32Error()}).");
    }

    /// <summary>How many visible ordinary (not always-on-top) windows are above this one: 0 when it is in front of them all.</summary>
    int OrdinaryWindowsAbove()
    {
        var mine = new WindowInteropHelper(this).Handle;
        var above = 0;
        for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero && h != mine; h = GetWindow(h, 2 /* GW_HWNDNEXT */))
            if (IsWindowVisible(h) && (GetWindowLong(h, -20 /* GWL_EXSTYLE */) & 0x8 /* WS_EX_TOPMOST */) == 0) above++;
        return above;
    }

    /// <summary>
    /// Check runs only (TestMode, POE2PT_FRONT_CHECK set): the window (off the screen) is sent behind every other window, then brought forward as a
    /// copy brings it, and logged ("COME FORWARD CHECK:") - the ordinary windows above it before and after, and whether the keyboard's window stayed
    /// the same.
    /// </summary>
    void ComeForwardCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_FRONT_CHECK") is not { Length: > 0 }) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowPos(handle, HwndBottom, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
            var keyboard = GetForegroundWindow();
            var before = OrdinaryWindowsAbove();
            ComeForward();
            var after = OrdinaryWindowsAbove();
            var kept = GetForegroundWindow() == keyboard;
            Log.Info($"COME FORWARD CHECK: ordinary windows above it: {before} before, {after} after; the keyboard's window {(kept ? "unchanged" : "CHANGED")} " +
                     $"({(keyboard == handle ? "it was this window" : "another program's")}) - {(after == 0 && before > 0 && kept ? "PASS" : "FAIL")}");
        };
        timer.Start();
    }
}
