using System.Diagnostics;
using System.Runtime.InteropServices;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Game;

/// <summary>
/// The real mouse, Ctrl+C and clipboard for a read of his Waystone page (WaystonePage.Sweep, round 60), and the picture of the game it looks for the page on.
/// Dillon 12-17 00:46 UTC: "can we write a script to go and use my mouse to copy them all". It moves the mouse and sends Ctrl+C: no click and no other key.
/// Started by his press of the app's read button, or the one over the game, alone (MainWindow.WaystonePage.cs), never by a check run. Round 64: the open page may
/// be his tablets or his shop too (PageFinder).
/// DPI: it runs on its own thread, which is told to count real screen dots (per monitor), so the game's window, the picture and the mouse share one measure
/// at any Windows scale and on any screen.
/// </summary>
sealed class PageHands : IPageHands
{
    /// <summary>What a run ended with: the look at the screen, the read (null when the page was not found), a problem in words, his clipboard's text before.</summary>
    public sealed record Outcome(PageFound Look, PageRead? Read, string? Problem, string? ClipboardBefore)
    {
        /// <summary>The tab as it was just before the mouse went over it: which tier and page were open (round 61, so the overlay knows the page again).</summary>
        public TabSight? Sight => Look.Sight;
    }

    readonly IntPtr _game;
    readonly int _left, _top;
    readonly CancellationToken _ct;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    bool _escape;

    PageHands(IntPtr game, int left, int top, CancellationToken ct)
    {
        (_game, _left, _top, _ct) = (game, left, top, ct);
        GetAsyncKeyState(VkEscape); // a press of before the read does not count
    }

    /// <summary>Finds the open page and reads it, on a thread of its own. The game must have been asked to the front just before. wanted: the page whose button in
    /// the game was pressed, null for whichever is open. progress: the slots done, all of them, the items copied. size: how many slots a copied item takes
    /// (asked in the shop alone).</summary>
    public static Task<Outcome> RunAsync(IntPtr game, PageKind? wanted, Action<int, int, int> progress, Func<string, (int W, int H)?> size, CancellationToken ct)
    {
        var done = new TaskCompletionSource<Outcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(Run(game, wanted, progress, size, ct)); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Waystone page" };
        thread.Start();
        return done.Task;
    }

    static Outcome Run(IntPtr game, PageKind? wanted, Action<int, int, int> progress, Func<string, (int W, int H)?> size, CancellationToken ct)
    {
        ScreenGrab.PerMonitorThread();
        var none = PageFound.NotLooked;
        timeBeginPeriod(1); // the waits of a few ms are that long, not Windows' 15
        try
        {
            var wait = Stopwatch.StartNew();
            while (!GameWindow.IsForeground(game) && wait.ElapsedMilliseconds < 1500) Thread.Sleep(20);
            if (!GameWindow.IsForeground(game)) return new Outcome(none, null, "Windows did not bring the game to the front. Try again; if it happens again, click the game once first.", null);
            Thread.Sleep(350); // the game draws its window again at full speed
            // His hand comes to rest after the click that started it (round 61: the button is on the game itself now), or the read would stop at once as "moved".
            GetCursorPos(out var hand);
            for (int still = 0, waited = 0; still < 150 && waited < 1500 && !ct.IsCancellationRequested; waited += 25)
            {
                Thread.Sleep(25);
                GetCursorPos(out var now);
                still = now.X == hand.X && now.Y == hand.Y ? still + 25 : 0;
                hand = now;
            }
            if (GameWindow.ClientRectPx(game) is not { } rect) return new Outcome(none, null, "The game's window is minimized. Open it with the page showing, then try again.", null);
            int left = (int)rect.X, top = (int)rect.Y, height = (int)rect.Height, width = (int)Math.Min(rect.Width, Math.Ceiling(rect.Height * WaystonePage.PanelWidth));
            GetCursorPos(out var cursor);

            // Up to three looks; before the second the mouse is put beside the panel when it rests on it, as its own item box would cover the slots. After a
            // press in the app's window that is done before the first one too: the window may lie over the game, with a slot under the mouse.
            var look = none;
            using var grab = new ScreenGrab();
            for (var n = 0; n < 3 && look.Grid is null && !ct.IsCancellationRequested; n++)
            {
                var over = GetCursorPos(out var at) && at.X >= left && at.X < left + width && at.Y >= top && at.Y < top + height;
                if (over && (n > 0 || wanted is null)) SetCursorPos(Math.Min(left + width + height / 20, left + (int)rect.Width - 2), top + height / 2);
                if (n > 0 || over && wanted is null) Thread.Sleep(350);
                look = PageFinder.Find(grab.Take(left, top, width, height), height, wanted);
            }
            if (look.Grid is not { } grid)
            {
                SetCursorPos(cursor.X, cursor.Y);
                return new Outcome(look, null, null, null);
            }

            var before = ReadClipboard();
            var hands = new PageHands(game, left, top, ct);
            // Round 80: on an ordinary tab, as in the shop, an item of several slots is copied once.
            var read = WaystonePage.Sweep(grid, hands, (slots, copied) => progress(slots, grid.Filled.Count, copied), PageLayout.Of(look.Kind).Sized ? size : null);
            if (read.Stop != PageStop.MouseMoved) SetCursorPos(cursor.X, cursor.Y);
            return new Outcome(look, read, null, before);
        }
        finally { timeEndPeriod(1); }
    }

    public bool InFront => GameWindow.IsForeground(_game);
    public bool StopAsked => _ct.IsCancellationRequested || (_escape |= (GetAsyncKeyState(VkEscape) & 0x8001) != 0);
    public (int X, int Y)? Cursor => GetCursorPos(out var p) ? (p.X - _left, p.Y - _top) : null;
    public uint ClipboardCount => GameCopy.ClipboardSequence();
    public bool SendCopy() => GameCopy.SendCtrlC();
    public string? ClipboardText() => ReadClipboard();
    public void Wait(int ms) => Thread.Sleep(ms);
    public TimeSpan Now => _clock.Elapsed;

    /// <summary>The mouse put there, then one dot further through SendInput, so the game gets a mouse move as from the mouse itself.</summary>
    public void MoveTo(int x, int y)
    {
        SetCursorPos(_left + x, _top + y);
        INPUT[] move = [new INPUT { Type = 0, Mi = new MOUSEINPUT { Dx = 1, Dy = 0, Flags = MouseEventFMove } }];
        SendInput(1, move, Marshal.SizeOf<INPUT>());
    }

    /// <summary>The clipboard's text, or null when it has none or another program holds it at this moment.</summary>
    static string? ReadClipboard()
    {
        if (!OpenClipboard(IntPtr.Zero)) return null;
        try
        {
            var data = GetClipboardData(CfUnicodeText);
            if (data == IntPtr.Zero) return null;
            var at = GlobalLock(data);
            if (at == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(at); }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    // ---- Win32 ----

    const int VkEscape = 0x1B;
    const uint MouseEventFMove = 0x0001, CfUnicodeText = 13;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public MOUSEINPUT Mi; } // the mouse's is the biggest of the union, so the size is Windows' own

    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
}
