using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Theme;

/// <summary>
/// The window's background: the approved aurora (version C) and dot grid, drawn behind every page (Aurora.xaml). Its motion runs here, so it can be held
/// to a few frames a second and held still when asked: the app sits beside the game all day (review of screen 0, finding 4: an animation at the
/// display's full rate cost 14-17% of one core with the window idle, against 0.3% without it).
/// TM18, Dillon 12-06 16:48: "the Aurora doesn't move. We talked about the Aurora wanting to move. I'd love to get it to be moving, but then also a
/// background option that just like stops the animation for performance reasons, like performance mode would be great, just in case it does cause lag."
/// FOUND in the code before this change: the drift was paused whenever the window was not the active one (CLAUDE-CHOICE aurora-pause, now gone) - so
/// beside the game, with the game active, it never moved - and when it did run it slid about 16 px a second; it wrapped (every 120 s and 160 s) onto
/// a wave and colours that do not repeat at the wrap, so it jumped (his 12-06 17:1x: "It would just like instantly change to a different place in the
/// screen"); and, VERIFIED in a check run's log of the waves' places, a storyboard keeps to the clock, so when the app's own thread is busy (1.8 s while
/// the app starts) the waves hop on by the time missed (about 100 px) when it frees.
/// CLAUDE-CHOICE(aurora-back-and-forth): each wave slides 1,800 px one way and back (wave A 50 s a way, wave B 65 s the other way), eased at the
/// turns, and swells (its crests rise and fall about the window's bottom, 9 s and 11 s); nothing wraps, so nothing jumps | IMPLIES: the waves keep
/// their approved shape and colours; the motion is a calm sway (about 36 px a second on average, near 57 at the fastest) rather than an endless slide.
/// CLAUDE-CHOICE(aurora-own-clock): the motion keeps its own time, advanced by at most a fifth of a second a frame, instead of a storyboard on the
/// wall clock | IMPLIES: when the app's thread is held up (loading, a big page) the waves wait and carry on from where they were - never a hop; the
/// motion runs a little behind the wall clock after such a wait, which nobody can see.
/// CLAUDE-CHOICE(aurora-frame-rate): 12 frames a second - a step is at most about 5 px of a band blurred over 60 px, which reads as smooth | IMPLIES:
/// the cost is measured in the round 13 report (CPU % of one core, Performance mode off and on).
/// CLAUDE-CHOICE(aurora-runs-inactive): it moves whether the window is active or not (he looks at it beside the game) while Settings' "Stay active when
/// not clicked" is on (T67, on by default); it holds still while the window is minimized and in Performance mode (Held) | IMPLIES: beside the game, with
/// the game in front, the background still moves and costs its share of a core (measured in the round 13 and round 17 reports); Performance mode is how he
/// stops it.
/// T67 (Dillon 12-07 16:1x UTC: "My PC is pretty good so I dont really care if POE AIO stays active even when I dont click on it. but we should make it a
/// setting that does this"): with "Stay active when not clicked" off, the waves also hold still while another window is the active one
/// (PauseWhenInactive) and move on from where they were when the app is clicked again.
/// </summary>
public partial class Aurora : System.Windows.Controls.UserControl
{
    const int FramesPerSecond = 12;
    const double MostSecondsAFrame = 0.2;
    readonly DispatcherTimer _frame;
    readonly Stopwatch _wall = new();
    double _time; // the motion's own seconds
    Window? _window;
    bool _held;
    bool _pauseWhenInactive;

    public Aurora()
    {
        InitializeComponent();
        _frame = new DispatcherTimer(DispatcherPriority.Render, Dispatcher) { Interval = TimeSpan.FromSeconds(1.0 / FramesPerSecond) };
        _frame.Tick += (_, _) => Step();
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Performance mode (Settings.PerformanceMode): true holds the waves still where they are; false lets them move again.</summary>
    public bool Held
    {
        get => _held;
        set
        {
            _held = value;
            // UAN11 (his 12-06 19:20 UTC: "Yeah, I think in performance mode, it should also like limit the animations as well."): the same switch limits the
            // app's motion (Theme/Motion.cs). CLAUDE-CHOICE(motion-follows-held): set here, where every place that applies Performance mode already sets
            // Held (the start, Save, Reload) | IMPLIES: no screen needs a line of its own for it; a change by hand in settings.json counts at Reload as before.
            Motion.Limited = value;
            Apply();
        }
    }

    /// <summary>T67, "Stay active when not clicked" off (Settings.StayActive false): true holds the waves still while another window is the active one.</summary>
    public bool PauseWhenInactive
    {
        get => _pauseWhenInactive;
        set
        {
            _pauseWhenInactive = value;
            Apply();
        }
    }

    /// <summary>For Claude's check runs only (ScrollCheck, TestMode): the waves shown as they are at the motion's second <paramref name="seconds"/>
    /// (held still with Held), so a picture of the look can be taken at any place of the sway - say 9 s, wave A at its largest swell (1.2).</summary>
    internal void ShowAtForCheck(double seconds)
    {
        _time = seconds;
        Show();
    }

    /// <summary>For Claude's check runs: where the waves are now (the two drifts in px, the two swells) and the motion's own time.</summary>
    public string Where() => string.Format(CultureInfo.InvariantCulture, "driftA {0:0.0} driftB {1:0.0} swellA {2:0.000} swellB {3:0.000} t {4:0.00}",
        DriftA.X, DriftB.X, SwellA.ScaleY, SwellB.ScaleY, _time);

    /// <summary>
    /// One eased sway: from <paramref name="from"/> to <paramref name="to"/> in <paramref name="seconds"/>, and back in as many, for ever (a sine ease
    /// in and out each way, so it slows to a stop at each turn and has no corner anywhere).
    /// </summary>
    static double Sway(double t, double from, double to, double seconds) => from + (to - from) * (0.5 - 0.5 * Math.Cos(Math.PI * t / seconds));

    void Show()
    {
        // the sideways sway: 60 px inside each end of the 3,840 px wave, so its blurred ends never show in the window
        DriftA.X = Sway(_time, -60, -1860, 50);
        DriftB.X = Sway(_time, -1860, -60, 65);
        // the swell: the crests rise and fall (stretched about the window's bottom)
        SwellA.ScaleY = Sway(_time, 0.9, 1.2, 9);
        SwellB.ScaleY = Sway(_time, 1.15, 0.88, 11);
        LayerB.Opacity = Sway(_time, 0.3, 0.5, 20); // on the cached layer, so the breathing never draws the blur again
    }

    void Step()
    {
        var seconds = _wall.Elapsed.TotalSeconds;
        _wall.Restart();
        _time += Math.Min(seconds, MostSecondsAFrame);
        Show();
    }

    void Start()
    {
        Show();
        _window = Window.GetWindow(this);
        if (_window != null)
        {
            _window.StateChanged += StateChanged;
            _window.Activated += StateChanged;
            _window.Deactivated += StateChanged;
        }
        Apply();
    }

    /// <summary>Moving unless held (Performance mode), the window is minimized, or - with PauseWhenInactive (T67's switch off) - another window is the
    /// active one; held, the waves stay where they are.</summary>
    void Apply()
    {
        var move = !_held && _window != null && _window.WindowState != WindowState.Minimized && IsLoaded && (!_pauseWhenInactive || _window.IsActive);
        if (move == _frame.IsEnabled) return;
        if (move)
        {
            _wall.Restart();
            _frame.Start();
        }
        else
        {
            _frame.Stop();
            _wall.Stop();
        }
    }

    void StateChanged(object? sender, EventArgs args) => Apply();

    void Stop()
    {
        if (_window != null)
        {
            _window.StateChanged -= StateChanged;
            _window.Activated -= StateChanged;
            _window.Deactivated -= StateChanged;
            _window = null;
        }
        _frame.Stop();
    }
}
