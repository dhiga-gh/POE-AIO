using System.Runtime.InteropServices;

namespace PoE2PriceTool.App.Game;

/// <summary>
/// Which window comes to the front, seen without the keyboard hook: an out-of-context WinEvent hook on EVENT_SYSTEM_FOREGROUND (Windows queues those to
/// this thread and does not take them out for a slow answer, as it silently takes out a low-level keyboard hook that answers too slowly), and a timer,
/// both on a thread of their own with its own message loop. GameKeyboard puts its key hook in again by them (Dillon 12-07 02:00 UTC: "i did have the app
/// open before is this maybe an issue of poe2 needing to be open first? and if so can we fix that so it doesnt matter").
/// THREADS: <c>foreground</c> and <c>tick</c> are called on the watch's own thread, one at a time; they may take a moment (a first look at a window
/// reads its process) - nothing but the watch waits on them, never the keyboard hook. An exception in them is logged.
/// </summary>
internal sealed class GameForegroundWatch : IDisposable
{
    readonly Action<IntPtr> _foreground;
    readonly Action _tick;
    readonly TimeSpan _every;
    readonly object _gate = new();
    Thread? _thread;
    uint _threadId;
    WinEventProc? _proc; // held so the delegate Windows calls is never collected

    /// <param name="foreground">A window came to the front (its handle).</param>
    /// <param name="tick">The timer, every <paramref name="every"/>.</param>
    public GameForegroundWatch(Action<IntPtr> foreground, Action tick, TimeSpan every)
    {
        _foreground = foreground;
        _tick = tick;
        _every = every;
    }

    /// <summary>Starts watching. Does nothing when it watches. Never throws: a WinEvent hook Windows refuses is logged and the timer still runs.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_thread != null) return;
            var ready = new ManualResetEventSlim();
            var thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Game foreground watch" };
            _thread = thread;
            thread.Start();
            ready.Wait(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Stops watching; waits up to 2 s for its thread. Never throws.</summary>
    public void Stop()
    {
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            _thread = null;
            if (thread != null && _threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            _threadId = 0;
        }
        if (thread != null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(2));
    }

    public void Dispose() => Stop();

    void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _proc = OnWinEvent;
        var hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _proc, 0, 0, WineventOutOfContext | WineventSkipOwnProcess);
        if (hook == IntPtr.Zero)
            Log.Warn("Game keyboard: Windows refused the foreground watch (SetWinEventHook), so the key hook is put in again only on its timer " +
                     $"(every {_every.TotalSeconds:0} s) and when a new Path of Exile 2 process is seen.");
        var timer = SetTimer(IntPtr.Zero, IntPtr.Zero, (uint)Math.Max(1000, _every.TotalMilliseconds), IntPtr.Zero);
        ready.Set();
        try
        {
            // WM_TIMER for a timer of no window comes to this thread's queue with no window; the WinEvent calls come through DispatchMessage.
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WmTimer)
                {
                    Safely(_tick, "the timer");
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        finally
        {
            if (timer != IntPtr.Zero) KillTimer(IntPtr.Zero, timer);
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        }
    }

    void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint time)
    {
        if (eventType != EventSystemForeground || idObject != ObjidWindow || hwnd == IntPtr.Zero) return;
        Safely(() => _foreground(hwnd), "a window coming to the front");
    }

    static void Safely(Action a, string what)
    {
        try { a(); }
        catch (Exception ex) { Log.Error("GameForegroundWatch", $"{what} was not handled", ex); }
    }

    // ---- Win32 ----

    const uint EventSystemForeground = 0x0003, WineventOutOfContext = 0x0000, WineventSkipOwnProcess = 0x0002;
    const int ObjidWindow = 0;
    const uint WmQuit = 0x0012, WmTimer = 0x0113;

    delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int ptX, ptY; }

    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr hwnd, IntPtr id);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
