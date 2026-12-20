using System.Windows.Threading;

namespace PoE2PriceTool.App.Game;

/// <summary>
/// Whether Path of Exile 2 runs as administrator while this app does not, looked at WITHOUT key events: Windows keeps an elevated window's keys from a
/// non-elevated app's low-level hook (UIPI), so then the Alt overlay never sees Alt and campaign mode's F3 goes silent - a check made on a key would never
/// run. While campaign mode or the Alt overlay is on (each takes it with <see cref="Acquire"/> / <see cref="Release"/>, counted as the key hook is), the
/// game's window is looked at every <see cref="Every"/>; a game process found elevated is logged once (the status line shows it) and
/// <see cref="GameElevated"/> / <see cref="Changed"/> let campaign mode's panel show it.
/// THREADS: the window thread's (Acquire / Release / the timer / Changed all on it).
/// </summary>
public static class GameElevationWatch
{
    /// <summary>
    /// CLAUDE-CHOICE(elevation-every-5s): the game's window is looked at every 5 s while either mode is on; one process's elevation is asked once |
    /// IMPLIES: a game started as administrator is said within about 5 s of its window showing; per look, a window search (cached) and nothing more for a
    /// process already asked.
    /// </summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(5);

    /// <summary>The log's line (and the panel's note).</summary>
    public const string Message = "Path of Exile 2 runs as administrator and this app does not, so Windows keeps the game's keys from it: the Alt overlay " +
                                  "cannot copy items and F3 cannot fold campaign mode's panel (the zone and levels still come from the game's log). Run the " +
                                  "price tool as administrator too, or the game without it.";

    static readonly ElevationNotice Notice = new();
    static readonly Lazy<bool> SelfElevated = new(GameWindow.ThisProcessElevated);
    static readonly SharedUse Users = new(StartTimer, StopTimer);

    /// <summary>How many users hold it, and whether it is looking (for the check).</summary>
    internal static (int Users, bool Looking) StateForCheck => (Users.Users, _timer != null);
    static Dispatcher? _ui;
    static DispatcherTimer? _timer;

    /// <summary>Raised on the window thread when <see cref="GameElevated"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>The game's process (the one last found) runs elevated and this app does not.</summary>
    public static bool GameElevated => ShowForCheck ?? Notice.Showing;

    /// <summary>The campaign check's stand-in for an elevated game (null: the real look); setting it raises <see cref="Changed"/>.</summary>
    internal static bool? ShowForCheck
    {
        get => _showForCheck;
        set
        {
            _showForCheck = value;
            Changed?.Invoke();
        }
    }
    static bool? _showForCheck;

    /// <summary>One more user (campaign mode, the Alt overlay): the looking starts with the first, on the given window thread.</summary>
    public static void Acquire(Dispatcher ui)
    {
        _ui ??= ui;
        Users.Acquire();
    }

    /// <summary>One user fewer: the looking stops with the last. Never throws.</summary>
    public static void Release() => Users.Release();

    static void StartTimer()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, _ui ?? Dispatcher.CurrentDispatcher) { Interval = Every };
        _timer.Tick += (_, _) => CheckNow();
        _timer.Start();
        _timer.Dispatcher.BeginInvoke(new Action(CheckNow), DispatcherPriority.Background);
    }

    static void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    static void CheckNow()
    {
        try
        {
            var game = GameWindow.Find();
            var (say, changed) = Notice.See(GameWindow.ProcessId(game), () => GameWindow.ProcessElevated(game), SelfElevated.Value);
            if (say) Log.Warn(Message);
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("GameElevationWatch", "the game's elevation was not read", ex); }
    }
}

/// <summary>
/// The decision behind <see cref="GameElevationWatch"/>, in plain numbers for the check: a new game process is asked once; it shows while the game found
/// is elevated and this app is not; it is said once per game process.
/// </summary>
internal sealed class ElevationNotice
{
    readonly HashSet<uint> _said = [];
    uint _pid;

    public bool Showing { get; private set; }

    /// <summary>The game's process now (0: none). Returns whether to log it, and whether <see cref="Showing"/> changed.</summary>
    public (bool Say, bool Changed) See(uint pid, Func<bool?> elevated, bool selfElevated)
    {
        if (pid == _pid) return (false, false);
        _pid = pid;
        var show = pid != 0 && !selfElevated && elevated() == true;
        var changed = show != Showing;
        Showing = show;
        return (show && _said.Add(pid), changed);
    }
}
