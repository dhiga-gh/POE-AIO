using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace PoE2PriceTool.App.Game;

/// <summary>
/// The game's window: finding Path of Exile 2's window, whether it is the foreground window, and where it is on the screen. Shared by everything drawn
/// over the game - campaign mode's panel (Dillon 12-06 09:30: "having these images appear when you're in those zones") and the Alt overlay ("this UI
/// would pop up when you press Alt. On the item").
/// The game's window has the class "POEWindowClass" (Path of Exile 1 uses the same class), and its process is one of <see cref="ProcessNames"/>.
/// THREADS: every member is safe from any thread; nothing here blocks for long - but the first look at a new window of the game's class reads its process
/// (<see cref="IsGame"/>), so it is never asked inside the keyboard hook's callback (GameKeyboard decides GameInFront off the hook's thread).
/// DPI: rectangles are in this process's screen pixels (the space GetClientRect / ClientToScreen give it), and <see cref="ToDips"/> turns them into a
/// WPF window's units with that window's own transform (before its first show, the DPI of the monitor the rectangle is on), so a panel lines up with
/// the game at any Windows scale.
/// </summary>
public static class GameWindow
{
    /// <summary>The game window's class (both Path of Exile games use it).</summary>
    public const string WindowClass = "POEWindowClass";

    /// <summary>The game's process names (without .exe): the standalone client, Steam's, and the Korean client's _KG builds of each.</summary>
    public static readonly IReadOnlyList<string> ProcessNames =
    [
        "PathOfExile", "PathOfExile_x64", "PathOfExileSteam", "PathOfExile_x64Steam",
        "PathOfExile_KG", "PathOfExile_x64_KG", "PathOfExileSteam_KG", "PathOfExile_x64Steam_KG",
    ];

    static readonly HashSet<string> Names = new(ProcessNames, StringComparer.OrdinalIgnoreCase);
    static readonly object Gate = new();
    // The last window found to be the game, and windows found NOT to be it (a Path of Exile 1 window has the same class), so the question asked for
    // every key (off the keyboard hook's thread) is a pointer compare almost every time.
    static IntPtr _game;
    static uint _gamePid;
    static readonly HashSet<IntPtr> NotGame = [];

    /// <summary>
    /// Raised with the game's process id when a window is found to be Path of Exile 2's in a process not seen as the game just before (the game started,
    /// or started again, after this app): what was read about the game before it ran is looked at again (GameKeyboard puts its hook in again, the Alt
    /// overlay looks at the game's display mode again). Raised outside the lock, on the thread that looked (never the keyboard hook's); a handler must be
    /// quick and must not throw.
    /// </summary>
    public static event Action<uint>? NewGameProcess;

    /// <summary>The game's window, or IntPtr.Zero when Path of Exile 2 is not running (or has no window yet).</summary>
    public static IntPtr Find()
    {
        lock (Gate)
            if (_game != IntPtr.Zero && IsWindow(_game)) return _game;
        var hwnd = IntPtr.Zero;
        while ((hwnd = FindWindowEx(IntPtr.Zero, hwnd, WindowClass, null)) != IntPtr.Zero)
            if (IsGame(hwnd)) return hwnd;
        return IntPtr.Zero;
    }

    /// <summary>The window in front (GetForegroundWindow).</summary>
    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>Whether this window is the one in front.</summary>
    public static bool IsForeground(IntPtr hwnd) => hwnd != IntPtr.Zero && GetForegroundWindow() == hwnd;

    /// <summary>Whether Path of Exile 2's window is the one in front. Cheap: a pointer compare when the game was seen before.</summary>
    public static bool GameInFront() => IsGame(GetForegroundWindow());

    /// <summary>
    /// Whether the window is Path of Exile 2's: the game's class, one of the game's process names, and PoE2 rather than PoE1.
    /// CLAUDE-CHOICE(poe2-by-title-or-folder): PoE2 is told from PoE1 by the window's title starting "Path of Exile 2", or else the process's folder
    /// containing "Path of Exile 2" | IMPLIES: a PoE1 window (title "Path of Exile", its own folder) is never taken for the game; a PoE2 client
    /// installed in a folder of another name, with a changed title, would not be found.
    /// </summary>
    public static bool IsGame(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        lock (Gate)
        {
            if (hwnd == _game) return IsWindow(hwnd);
            if (NotGame.Contains(hwnd)) return false;
        }
        var cls = new StringBuilder(64);
        if (GetClassName(hwnd, cls, cls.Capacity) == 0 || cls.ToString() != WindowClass) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        var (name, path) = ProcessOf(pid);
        var title = Title(hwnd);
        var isGame = name != null && Names.Contains(name)
                     && (title.StartsWith("Path of Exile 2", StringComparison.OrdinalIgnoreCase)
                         || (path?.Contains("Path of Exile 2", StringComparison.OrdinalIgnoreCase) ?? false));
        var newProcess = false;
        lock (Gate)
        {
            if (isGame)
            {
                _game = hwnd;
                NotGame.Remove(hwnd);
                if (pid != 0 && pid != _gamePid)
                {
                    _gamePid = pid;
                    newProcess = true;
                }
            }
            // CLAUDE-CHOICE(not-game-cache): a window of the game's class that is not PoE2 is remembered (up to 64) | IMPLIES: a PoE1 window is checked
            // once, not on every key; the list starts again past 64 (handles are reused by Windows).
            // Only a definite answer is remembered (Dillon 12-07 02:00 UTC: "can we fix that so it doesnt matter" - whether the game or the app started
            // first): a look that could not read the process's name AND its path is asked again next time.
            // CLAUDE-CHOICE(not-game-needs-title): a window with no title yet is not remembered either | IMPLIES: a game window caught in its first
            // moments (before its title is set) is looked at again on the next key; a PoE1 window always has its title, so it is still asked once.
            else if (NotGameIsDefinite(name, path, title))
            {
                if (NotGame.Count > 64) NotGame.Clear();
                NotGame.Add(hwnd);
            }
        }
        if (newProcess) NewGameProcess?.Invoke(pid);
        return isGame;
    }

    /// <summary>Whether a look that found a window of the game's class NOT to be Path of Exile 2 may be remembered: its process's name and path were
    /// read, and it has a title. Internal for the check.</summary>
    internal static bool NotGameIsDefinite(string? name, string? path, string title) => name != null && path != null && title.Length > 0;

    /// <summary>The name of the window's process (without .exe), "no window" for none, "unknown" when Windows does not say. For the log's lines; reads the
    /// process, so never inside the keyboard hook.</summary>
    public static string ProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "no window";
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == 0 ? "unknown" : ProcessOf(pid).Name ?? "unknown";
    }

    /// <summary>The game's drawing area (its client rectangle) in screen pixels, or null when the window is gone or minimised.</summary>
    public static Rect? ClientRectPx(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd)) return null;
        if (!GetClientRect(hwnd, out var r)) return null;
        var topLeft = new POINT { X = r.Left, Y = r.Top };
        if (!ClientToScreen(hwnd, ref topLeft)) return null;
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        return w <= 0 || h <= 0 ? null : new Rect(topLeft.X, topLeft.Y, w, h);
    }

    /// <summary>
    /// A rectangle in screen pixels turned into a WPF window's units (its own DPI transform). A window never shown has no PresentationSource yet (WPF
    /// makes it at the first Show; EnsureHandle makes only the handle), so before, this said null for it - and a panel that is shown only once it is
    /// measured (the Alt overlay's ShowBeside, campaign mode's panel) never showed: Dillon 12-07 01:35 UTC: "did we end up building the like hold alt for
    /// like the overlay inside a game? Because that also didn't work when I tested it out."
    /// CLAUDE-CHOICE(todips-monitor-dpi): a window with no PresentationSource yet is converted with the DPI of the monitor the rectangle is on
    /// (MonitorFromRect, the nearest one; GetDpiForMonitor's effective DPI, which Windows gives as this process's DPI awareness sees it) - 96 / that
    /// DPI on both axes | IMPLIES: the first measure of a panel over the game uses the game's monitor's scale, the one WPF gives the panel once it is
    /// there; null only when Windows names no monitor's DPI (then 96, Windows' 100%, is NOT assumed).
    /// </summary>
    public static Rect? ToDips(Rect px, Visual window)
    {
        if (PresentationSource.FromVisual(window)?.CompositionTarget is { } target)
        {
            var m = target.TransformFromDevice;
            return new Rect(m.Transform(px.TopLeft), m.Transform(px.BottomRight));
        }
        if (MonitorDpi(px) is not { } dpi) return null;
        var s = 96.0 / dpi;
        return new Rect(px.X * s, px.Y * s, px.Width * s, px.Height * s);
    }

    /// <summary>The effective DPI of the monitor a rectangle (screen pixels) is on, or the nearest one; null when Windows does not say.</summary>
    internal static uint? MonitorDpi(Rect px)
    {
        var r = new RECT
        {
            Left = (int)Math.Floor(px.Left), Top = (int)Math.Floor(px.Top),
            Right = (int)Math.Ceiling(px.Right), Bottom = (int)Math.Ceiling(px.Bottom),
        };
        if (r.Right <= r.Left) r.Right = r.Left + 1;
        if (r.Bottom <= r.Top) r.Bottom = r.Top + 1;
        var monitor = MonitorFromRect(ref r, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return null;
        try { return GetDpiForMonitor(monitor, MdtEffectiveDpi, out var x, out _) == 0 && x > 0 ? x : null; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>The cursor in screen pixels (GetCursorPos), or null.</summary>
    public static Point? CursorPx() => GetCursorPos(out var p) ? new Point(p.X, p.Y) : null;

    /// <summary>
    /// Whether the window's process runs elevated (as administrator): true, false, or null when Windows does not say (no window, the process gone).
    /// CLAUDE-CHOICE(token-refused-is-elevated): the process opens but its token is refused (access denied) - counted as elevated | IMPLIES: from a
    /// non-elevated app an elevated process of the same user refuses its token, while a non-elevated one of the same user never does; another user's
    /// game (never his case) would read as elevated too.
    /// </summary>
    public static bool? ProcessElevated(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid == 0) return null;
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try { return Elevated(process); }
        finally { CloseHandle(process); }
    }

    /// <summary>The window's process id (0 when there is none).</summary>
    public static uint ProcessId(IntPtr hwnd) => hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out var pid) != 0 ? pid : 0;

    /// <summary>Whether this app runs elevated (as administrator).</summary>
    public static bool ThisProcessElevated() => Elevated(GetCurrentProcess()) == true;

    static bool? Elevated(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token))
            return Marshal.GetLastWin32Error() == ErrorAccessDenied ? true : null;
        try
        {
            return GetTokenInformation(token, TokenElevationClass, out var elevation, sizeof(int), out _) ? elevation != 0 : null;
        }
        finally { CloseHandle(token); }
    }

    static string Title(IntPtr hwnd)
    {
        var length = GetWindowTextLength(hwnd);
        if (length <= 0) return "";
        var text = new StringBuilder(length + 1);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    /// <summary>The process's name and its exe's full path (null where Windows refuses: another user's process, a protected one).</summary>
    static (string? Name, string? Path) ProcessOf(uint pid)
    {
        string? name = null, path = null;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var buffer = new StringBuilder(1024);
                var size = buffer.Capacity;
                if (QueryFullProcessImageName(handle, 0, buffer, ref size)) path = buffer.ToString(0, size);
            }
            finally { CloseHandle(handle); }
        }
        return (name, path);
    }

    // ---- Win32 ----

    const uint ProcessQueryLimitedInformation = 0x1000, TokenQuery = 0x0008;
    const int TokenElevationClass = 20, ErrorAccessDenied = 5; // TOKEN_INFORMATION_CLASS.TokenElevation

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
    const uint MonitorDefaultToNearest = 2;
    const int MdtEffectiveDpi = 0;
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
}
