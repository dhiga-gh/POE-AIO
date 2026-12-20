using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Windows.Input;

namespace PoE2PriceTool.App.Game;

/// <summary>One key going down or up, with whether Path of Exile 2 was the window in front when it did.</summary>
/// <param name="Key">The key (WPF's Key for the virtual-key code).</param>
/// <param name="VirtualKey">The Windows virtual-key code.</param>
/// <param name="GameInFront">Path of Exile 2's window was the foreground window when the key came (<see cref="GameWindow.IsGame"/> of
/// <see cref="GameKeyEvent.Foreground"/>) - decided off the hook's thread, just before <see cref="GameKeyboard.KeyDown"/> / <see cref="GameKeyboard.KeyUp"/>
/// run; always false in <see cref="GameKeyboard.KeyDownInHook"/>, which must not need it.</param>
/// <param name="Repeat">A key-down that Windows repeats while the key is held (it was already down).</param>
/// <param name="Modifiers">Ctrl, Alt, Shift and Windows held at the time, by Windows' own key state (GetAsyncKeyState) when the key came.</param>
/// <param name="Injected">Sent by a program (SendInput), not typed.</param>
/// <param name="ClipboardCount">The clipboard's change count (GetClipboardSequenceNumber) when the key came - before the key reached the game, so a copy
/// the key makes comes after it (the Alt overlay tells its own copy from his Ctrl+C by it).</param>
public readonly record struct GameKeyEvent(Key Key, int VirtualKey, bool GameInFront, bool Repeat, ModifierKeys Modifiers, bool Injected, uint ClipboardCount)
{
    /// <summary>The window in front when the key came (GetForegroundWindow, taken in the hook: a handle, nothing looked up), or IntPtr.Zero.</summary>
    public IntPtr Foreground { get; init; }
}

/// <summary>
/// One low-level keyboard hook (WH_KEYBOARD_LL) for everything that listens to keys over the game: campaign mode's F3 (CLAUDE-CHOICE(campaign-key),
/// design 13), the Alt overlay (Dillon 12-06 09:30: "this UI would pop up when you press Alt. On the item") and the agent's hot mic key. Every key goes on
/// to the game (and every other program) exactly as before - the hook only watches - but for the one key a user asks it to keep (<see cref="Keep"/>: the
/// agent's hot mic key), which it holds back.
/// THREADS: the hook lives on a thread of its own with its own message loop, so a busy window thread never delays anyone's typing (Windows silently
/// takes out a low-level hook that answers too slowly - LowLevelHooksTimeout); each key is put in a queue and <see cref="KeyDown"/> / <see cref="KeyUp"/>
/// are raised from a second background thread, in order. A handler that touches a window marshals to it (Dispatcher.BeginInvoke). An exception in a
/// handler is logged.
/// CHEAP HOOK (Dillon 12-07 01:35 UTC: "did we end up building the like hold alt for like the overlay inside a game? Because that also didn't work when
/// I tested it out."): the callback takes the window in front as a handle with the key and nothing more; whether it is Path of Exile 2's
/// (GameKeyEvent.GameInFront, a look that reads the window's process the first time) is decided on the raising thread, so a first look at a new game
/// window never runs inside the hook.
/// PUT IN AGAIN (Dillon 12-07 02:00 UTC: "i did have the app open before is this maybe an issue of poe2 needing to be open first? and if so can we fix
/// that so it doesnt matter"): a hook Windows took out comes back - the hook is put in again whenever Path of Exile 2's window comes to the front
/// (GameForegroundWatch), when a new game process is seen (GameWindow.NewGameProcess) and on a timer (<see cref="ReinstallEvery"/>): on the hook's
/// thread, the new hook in and the old one out back to back, no message handled between, so no key is lost or seen twice; the keys held stay known.
/// ONE HOOK: campaign mode and the Alt overlay share <see cref="Shared"/> (<see cref="Acquire"/> / <see cref="Release"/>): the hook goes in with the
/// first user and comes out with the last.
/// </summary>
public sealed class GameKeyboard : IDisposable
{
    // CLAUDE-CHOICE(one-shared-hook): one GameKeyboard for the app, counted by its users (campaign mode, the Alt overlay); each user adds its own
    // KeyDown / KeyUp handlers and takes them off before it lets go | IMPLIES: with both on, Windows runs one watching hook, not two; the hook comes out
    // only when the last of them is switched off.
    /// <summary>The app's one keyboard hook (started and stopped through <see cref="Acquire"/> / <see cref="Release"/>, never directly).</summary>
    public static GameKeyboard Shared { get; } = new();

    static readonly SharedUse Users = new(() => Shared.Start(), () => Shared.Stop());

    /// <summary>
    /// One more user of <see cref="Shared"/>: the hook goes in with the first. Throws Win32Exception when Windows refuses the hook (the user is then not
    /// counted, and must not call Release). Call Release once for each Acquire that returned.
    /// </summary>
    public static GameKeyboard Acquire()
    {
        Users.Acquire();
        return Shared;
    }

    /// <summary>One user fewer: the hook comes out with the last. Never throws.</summary>
    public static void Release() => Users.Release();

    public event Action<GameKeyEvent>? KeyDown;
    public event Action<GameKeyEvent>? KeyUp;
    /// <summary>
    /// A key going down, raised INSIDE the hook's callback, on the hook's thread, before the key reaches the game (and before <see cref="KeyDown"/>).
    /// Only for a few microseconds of work that must be in before anything the key causes (the Alt overlay's guard noting his Ctrl+C): never block,
    /// never touch a window - Windows drops a low-level hook that answers too slowly. An exception is logged.
    /// </summary>
    public event Action<GameKeyEvent>? KeyDownInHook;

    /// <summary>
    /// CLAUDE-CHOICE(hook-timer): besides the game coming to the front and a new game process, the hook is put in again every 15 s while it is in, the
    /// game running or not; a put-in-again writes a line only when it found the old hook already gone (Windows had taken it out) or Windows refused a
    /// new one, and at most one summary line an hour gives the counts (<see cref="ReinstallLog"/>) | IMPLIES: a hook Windows took out while the game
    /// stayed in front (or under the agent's hot mic key outside the game) is back within 15 s and said at once; Windows is asked for a new hook
    /// 4 times a minute (and each time the game comes to the front), and log.txt gets about one line an hour while nothing was taken out.
    /// </summary>
    public static readonly TimeSpan ReinstallEvery = TimeSpan.FromSeconds(15);

    /// <summary>Whether a window is Path of Exile 2's - GameWindow.IsGame; the check puts a stand-in here. Asked on the raising thread, never in the hook.</summary>
    internal Func<IntPtr, bool> IsGameWindow { get; set; } = GameWindow.IsGame;
    /// <summary>Whether a key is held by Windows' own state (GetAsyncKeyState); the check puts a stand-in here.</summary>
    internal Func<int, bool> KeyHeldNow { get; set; } = static vk => (GetAsyncKeyState(vk) & 0x8000) != 0;
    /// <summary>The clipboard's change count (GetClipboardSequenceNumber - a number, the clipboard is not read); the check puts a stand-in here.</summary>
    internal Func<uint> ClipboardCountNow { get; set; } = GetClipboardSequenceNumber;

    readonly object _gate = new();
    Thread? _hookThread;
    uint _hookThreadId;
    Channel<(bool Down, GameKeyEvent Key)>? _queue;
    Task? _raiser;
    HookProc? _proc; // held so the delegate Windows calls is never collected
    GameForegroundWatch? _watch;
    // The hook's thread only: the last key event seen (to tell one event seen through both hooks while the hook is put in again) and what was answered.
    (int Message, uint Vk, uint Flags, uint Time)? _lastKey;
    bool _lastKept;
    // A put-in-again asked for and not yet done (several asks before the hook's thread gets to it are one), and the timer's line's counts.
    readonly object _reinstallGate = new();
    (string Reason, bool Timer)? _reinstall;
    readonly ReinstallLog _reinstallLog = new(); // the hook's thread only
    readonly HashSet<int> _down = [];
    /// <summary>The keys to hold back (<see cref="Keep"/>, <see cref="KeepKeys"/>), or null; set from the window thread, read on the hook's.</summary>
    volatile KeptKey[]? _kept;
    /// <summary>Keys whose key-down was held back, so their repeats and their key-up are held back too (the hook's thread only).</summary>
    readonly HashSet<int> _keptDown = [];

    /// <summary>A key and the modifiers held with it, to hold back.</summary>
    sealed record KeptKey(int VirtualKey, ModifierKeys Modifiers);

    /// <summary>
    /// Holds this key back from every other program while the hook is in: when it goes down typed with exactly these modifiers held, its key-down, its
    /// repeats and its key-up are still raised here (<see cref="KeyDown"/> / <see cref="KeyUp"/>) but not passed on. Null lets every key pass again.
    /// CLAUDE-CHOICE(hot-mic-key-kept): the agent's hot mic key is held back from the game and every other program (the hook answers 1 for it); every other
    /// key, the hot mic key with other modifiers, and a key a program sends (SendInput) pass as before | IMPLIES: a key he maps that the game also uses
    /// does only the hot mic; the Alt overlay's own Ctrl+C and the game's keys are untouched; a key let go after the hook came out reaches the game as a
    /// key-up only.
    /// </summary>
    public void Keep(int? virtualKey, ModifierKeys modifiers) => _kept = virtualKey is { } vk ? [new KeptKey(vk, modifiers)] : null;

    /// <summary>
    /// Holds each of these keys back as <see cref="Keep"/> holds one (round 17 group F, T74: the agent's cancel key beside its talk key); an empty list
    /// lets every key pass again.
    /// </summary>
    public void KeepKeys(IReadOnlyList<(int VirtualKey, ModifierKeys Modifiers)> keys) =>
        _kept = keys.Count == 0 ? null : [.. keys.Select(k => new KeptKey(k.VirtualKey, k.Modifiers))];

    /// <summary>
    /// Whether the hook holds this key back (on the hook's thread, before the key is passed on; a few comparisons, nothing more - Windows drops a low-level
    /// hook that answers slowly). Internal so the check can ask it without a hook.
    /// </summary>
    internal bool KeepsKey(bool down, int virtualKey, ModifierKeys modifiers, bool injected)
    {
        if (!down) return _keptDown.Remove(virtualKey);
        if (_keptDown.Contains(virtualKey)) return true; // a repeat of a key held back
        if (injected || _kept is not { } kept || !Array.Exists(kept, k => k.VirtualKey == virtualKey && k.Modifiers == modifiers)) return false;
        _keptDown.Add(virtualKey);
        return true;
    }

    public bool Running { get { lock (_gate) return _hookThread != null; } }

    /// <summary>Puts the hook in. Does nothing when it is in. Throws Win32Exception when Windows refuses the hook.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_hookThread != null) return;
            _down.Clear();
            _keptDown.Clear();
            _lastKey = null;
            var queue = Channel.CreateUnbounded<(bool, GameKeyEvent)>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            _queue = queue;
            _raiser = Task.Run(() => RaiseAsync(queue.Reader));
            var ready = new ManualResetEventSlim();
            Exception? failed = null;
            var thread = new Thread(() => Run(ready, e => failed = e)) { IsBackground = true, Name = "Game keyboard hook" };
            _hookThread = thread;
            thread.Start();
            ready.Wait(TimeSpan.FromSeconds(5));
            if (failed != null)
            {
                _hookThread = null;
                queue.Writer.TryComplete();
                throw failed;
            }
            GameWindow.NewGameProcess += OnNewGameProcess;
            _watch = new GameForegroundWatch(OnForeground, () => Reinstall("its timer", timer: true), ReinstallEvery);
            _watch.Start();
        }
    }

    /// <summary>The check's start: the raising thread and its queue, no hook (nothing is put over his desktop by a check). Stop ends it.</summary>
    internal void StartRaiserForCheck()
    {
        lock (_gate)
        {
            if (_hookThread != null) return;
            var queue = Channel.CreateUnbounded<(bool, GameKeyEvent)>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            _queue = queue;
            _raiser = Task.Run(() => RaiseAsync(queue.Reader));
        }
    }

    /// <summary>Takes the hook out and stops raising events; waits up to 2 s for its threads. Never throws.</summary>
    public void Stop()
    {
        Thread? thread;
        GameForegroundWatch? watch;
        lock (_gate)
        {
            GameWindow.NewGameProcess -= OnNewGameProcess;
            watch = _watch;
            _watch = null;
            thread = _hookThread;
            _hookThread = null;
            if (thread != null && _hookThreadId != 0) PostThreadMessage(_hookThreadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            _hookThreadId = 0;
            _queue?.Writer.TryComplete();
        }
        watch?.Stop();
        if (thread != null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(2));
        try { _raiser?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        lock (_reinstallGate) _reinstall = null;
    }

    public void Dispose() => Stop();

    void Run(ManualResetEventSlim ready, Action<Exception> fail)
    {
        _hookThreadId = GetCurrentThreadId();
        _proc = HookCallback;
        var hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
        {
            fail(new Win32Exception(Marshal.GetLastWin32Error(), "the keyboard hook was refused by Windows"));
            ready.Set();
            return;
        }
        ready.Set();
        try
        {
            // The hook's calls come through this thread's message loop; WM_QUIT (Stop) ends it. A put-in-again (Reinstall) comes as a message of its own
            // and is done here, between two keys: the new hook in, then the old one out, no message handled between.
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WmReinstall)
                {
                    hook = PutInAgain(hook);
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        finally
        {
            UnhookWindowsHookEx(hook);
        }
    }

    // ---------- putting the hook in again ----------

    /// <summary>
    /// Asks for the hook to be put in again (any thread; quick - a message to the hook's thread). Asks that come before the hook's thread gets to the first
    /// are one (the first's reason is logged). Does nothing while the hook is out.
    /// </summary>
    internal void Reinstall(string reason, bool timer = false)
    {
        uint threadId;
        lock (_gate) threadId = _hookThread != null ? _hookThreadId : 0;
        if (threadId == 0) return;
        lock (_reinstallGate)
        {
            if (_reinstall != null) return;
            _reinstall = (reason, timer);
        }
        if (!PostThreadMessage(threadId, WmReinstall, IntPtr.Zero, IntPtr.Zero))
            lock (_reinstallGate) _reinstall = null;
    }

    /// <summary>A window came to the front (GameForegroundWatch's thread - a first look at it may read its process; never the hook's). When that look
    /// found a new game process, GameWindow.NewGameProcess has already asked, with that reason, and this ask is one with it.</summary>
    void OnForeground(IntPtr hwnd)
    {
        if (GameWindow.IsGame(hwnd)) Reinstall("Path of Exile 2's window came to the front");
    }

    /// <summary>GameWindow found the game in a process it had not seen as the game (any thread but the hook's).</summary>
    void OnNewGameProcess(uint pid) => Reinstall($"a new Path of Exile 2 process ({pid}) was seen");

    /// <summary>On the hook's thread, between two keys: the new hook in, the old one out (<see cref="Swap"/>); its log line written off this thread.</summary>
    IntPtr PutInAgain(IntPtr old)
    {
        (string Reason, bool Timer)? ask;
        lock (_reinstallGate)
        {
            ask = _reinstall;
            _reinstall = null;
        }
        if (ask is not { } a) return old;
        var swap = Swap(old, () => SetWindowsHookEx(WhKeyboardLl, _proc!, GetModuleHandle(null), 0), UnhookWindowsHookEx);
        var lines = _reinstallLog.Next(a.Reason, a.Timer, swap.Swapped, swap.OldGone, swap.Error, Environment.TickCount64);
        // Never written on the hook's thread: a slow disk would hold up every key.
        if (lines.Count > 0)
            Task.Run(() =>
            {
                foreach (var l in lines) Log.Detail(l);
            });
        return swap.Hook;
    }

    /// <summary>
    /// The swap itself: the new hook in, then the old one out, back to back; the old one stays when Windows refuses a new one. OldGone: Windows no longer
    /// knew the old one (it had taken it out - UnhookWindowsHookEx failed). Internal and static so the check can run it on stand-ins.
    /// </summary>
    internal static (IntPtr Hook, bool Swapped, bool OldGone, int Error) Swap(IntPtr old, Func<IntPtr> install, Func<IntPtr, bool> remove)
    {
        var next = install();
        if (next == IntPtr.Zero) return (old, false, false, Marshal.GetLastWin32Error());
        if (old == IntPtr.Zero) return (next, true, true, 0);
        var removed = remove(old);
        return (next, true, !removed, removed ? 0 : Marshal.GetLastWin32Error());
    }

    IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        // Passed on (CallNextHookEx below) - the game gets every key as before - but for the key kept (Keep), answered 1 so no program gets it.
        var keep = false;
        if (code >= 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                keep = HookKey((int)wParam, data.vkCode, data.flags, data.time, GetForegroundWindow());
            }
            catch (Exception ex)
            {
                Log.Error("GameKeyboard", "a key was not read", ex);
            }
        }
        return keep ? (IntPtr)1 : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>
    /// The hook's own step for one key, inside its callback - only cheap work: the window in front comes as a handle (whether it is the game is decided off
    /// this thread, RaiseAsync). Returns whether the key is held back (<see cref="Keep"/>). Internal so the check can feed it a key without a hook.
    /// CLAUDE-CHOICE(swap-duplicate-guard): the same key event twice in a row (its message, key, flags and Windows' time stamp all the same) is one event
    /// seen through both the new and the old hook while the hook is put in again - reported once, held back or passed as the first was | IMPLIES: no key
    /// is raised twice by a put-in-again; two real key events never share all four (a key's down and up differ, and Windows stamps each with its time).
    /// </summary>
    internal bool HookKey(int message, uint vkCode, uint flags, uint time, IntPtr foreground)
    {
        var down = message is WmKeyDown or WmSysKeyDown;
        var up = message is WmKeyUp or WmSysKeyUp;
        if (!down && !up) return false;
        var stamp = (message, vkCode, flags, time);
        if (_lastKey == stamp) return _lastKept;
        _lastKey = stamp;
        var vk = (int)vkCode;
        // A repeat: the key is already down by Windows' own state (a low-level hook runs before Windows records this event), so a key-up this hook never
        // saw (the lock screen, a secure desktop) does not make the next press read as a repeat.
        // A key held back is not in Windows' key state at all, so its repeats are known by the hook's own record of it (_keptDown).
        var repeat = down && _down.Contains(vk) && (KeyHeldNow(vk) || _keptDown.Contains(vk));
        if (down) _down.Add(vk);
        else _down.Remove(vk);
        var e = new GameKeyEvent(KeyInterop.KeyFromVirtualKey(vk), vk, false, repeat, Modifiers(), (flags & LlkhfInjected) != 0, ClipboardCountNow())
        {
            Foreground = foreground,
        };
        var keep = KeepsKey(down, vk, e.Modifiers, e.Injected);
        _lastKept = keep;
        Report(down, e);
        return keep;
    }

    /// <summary>One key from the hook's callback: <see cref="KeyDownInHook"/> at once (a key-down), then queued for <see cref="KeyDown"/> / <see cref="KeyUp"/>.
    /// Internal so the check can feed it a key without a hook.</summary>
    internal void Report(bool down, GameKeyEvent e)
    {
        if (down && KeyDownInHook is { } now)
        {
            try { now(e); }
            catch (Exception ex) { Log.Error("GameKeyboard", "a key down in-hook handler threw", ex, new { key = e.Key.ToString() }); }
        }
        _queue?.Writer.TryWrite((down, e));
    }

    /// <summary>
    /// Ctrl, Alt, Shift and Windows held, by Windows' own key state (GetAsyncKeyState), not by the key-downs this hook saw: a key let go on the lock
    /// screen or another secure desktop (Win+L, Ctrl+Alt+Del, a UAC prompt) never reaches the hook, and read from what it saw it would stay "held"
    /// (every F3 after Win+L read as Win+F3). A low-level hook runs before Windows records the key being reported, so a modifier's own key-down does not
    /// count itself (the Alt overlay asks for "no other modifier" on Alt's key-down).
    /// </summary>
    ModifierKeys Modifiers()
    {
        var held = KeyHeldNow;
        var m = ModifierKeys.None;
        if (held(0x11)) m |= ModifierKeys.Control; // VK_CONTROL: either Ctrl
        if (held(0x12)) m |= ModifierKeys.Alt;     // VK_MENU: either Alt
        if (held(0x10)) m |= ModifierKeys.Shift;   // VK_SHIFT: either Shift
        if (held(0x5B) || held(0x5C)) m |= ModifierKeys.Windows;
        return m;
    }

    async Task RaiseAsync(ChannelReader<(bool Down, GameKeyEvent Key)> reader)
    {
        try
        {
            await foreach (var (down, raw) in reader.ReadAllAsync())
            {
                var handlers = down ? KeyDown : KeyUp;
                if (handlers is null) continue;
                // Whether the game was in front when the key came, from the window the hook took with it - decided here, off the hook's thread.
                bool inFront;
                try { inFront = raw.Foreground != IntPtr.Zero && IsGameWindow(raw.Foreground); }
                catch (Exception ex)
                {
                    Log.Error("GameKeyboard", "the window in front was not read", ex);
                    inFront = false;
                }
                var key = raw with { GameInFront = inFront };
                foreach (var h in handlers.GetInvocationList().Cast<Action<GameKeyEvent>>())
                {
                    try { h(key); }
                    catch (Exception ex) { Log.Error("GameKeyboard", $"a key {(down ? "down" : "up")} handler threw", ex, new { key = key.Key.ToString() }); }
                }
            }
        }
        catch (Exception ex) when (ex is ChannelClosedException or OperationCanceledException) { }
    }

    // ---- Win32 ----

    const int WhKeyboardLl = 13;
    const int WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
    const uint WmQuit = 0x0012, WmReinstall = 0x8000 + 0x47; // WM_APP + 0x47: put the hook in again
    const uint LlkhfInjected = 0x10;

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int ptX, ptY; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}

/// <summary>
/// What the hook's putting in again writes to log.txt (CLAUDE-CHOICE(hook-timer)): a line at once only for news - the old hook was already gone (Windows
/// had taken it out) or Windows refused a new one - and at most one summary line every <see cref="SummaryEvery"/> with the counts since the last.
/// THREADS: one thread's (the hook's); the check feeds it numbers and a clock.
/// </summary>
internal sealed class ReinstallLog
{
    public static readonly TimeSpan SummaryEvery = TimeSpan.FromHours(1);
    long _since = long.MinValue;
    int _timer, _other, _gone, _refused;

    /// <summary>One put-in-again: the lines to write now (none, the news, the hour's summary, or both).</summary>
    public IReadOnlyList<string> Next(string reason, bool timer, bool swapped, bool oldGone, int error, long nowMs)
    {
        if (_since == long.MinValue) _since = nowMs;
        var lines = new List<string>();
        if (!swapped)
        {
            _refused++;
            lines.Add($"Game keyboard: the key hook was not put in again ({reason}) - Windows refused a new one (error {error}); the old one stays.");
        }
        else
        {
            if (timer) _timer++;
            else _other++;
            if (oldGone)
            {
                _gone++;
                lines.Add($"Game keyboard: the key hook put in again ({reason}) found the old one already gone (error {error}) - Windows had taken it out; " +
                          "the new one is in.");
            }
        }
        if (nowMs - _since >= (long)SummaryEvery.TotalMilliseconds)
        {
            lines.Add($"Game keyboard: in the last {(nowMs - _since) / 60_000.0:0} min the key hook was put in again {_timer + _other} time(s) ({_timer} on its " +
                      $"{GameKeyboard.ReinstallEvery.TotalSeconds:0} s timer, {_other} for the game coming to the front or a new game process); the old one was " +
                      $"already gone {_gone} time(s); Windows refused a new one {_refused} time(s).");
            _since = nowMs;
            _timer = _other = _gone = _refused = 0;
        }
        return lines;
    }
}

/// <summary>
/// Something shared, started by its first user and stopped by its last (GameKeyboard's one hook). Start runs inside the count's lock, so a start and a
/// stop never overlap; a start that throws leaves the count as it was. THREADS: safe from any thread.
/// </summary>
internal sealed class SharedUse(Action start, Action stop)
{
    readonly object _gate = new();
    int _users;

    public int Users { get { lock (_gate) return _users; } }

    public void Acquire()
    {
        lock (_gate)
        {
            if (_users == 0) start();
            _users++;
        }
    }

    /// <summary>One user fewer; the last stops it. A Release with no user left does nothing. Never throws (a stop that throws is logged).</summary>
    public void Release()
    {
        lock (_gate)
        {
            if (_users == 0) return;
            if (--_users > 0) return;
            try { stop(); }
            catch (Exception ex) { Log.Error("GameKeyboard", "the shared hook did not stop cleanly", ex); }
        }
    }
}
