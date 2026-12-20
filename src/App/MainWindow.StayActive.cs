namespace PoE2PriceTool.App;

/// <summary>
/// T67, Settings' "Stay active when not clicked" (Settings.StayActive). Dillon 12-07 16:1x UTC: "My PC is pretty good so I dont really care if POE AIO
/// stays active even when I dont click on it. but we should make it a setting that does this". On: Windows is told not to slow the app while the game
/// is the active window (PowerThrottling Off) and nothing pauses while the app is not the active window. Off: Windows decides (PowerThrottling System) and
/// the aurora holds still while another window is the active one. Performance mode (Aurora.Held) still stops the animations either way.
/// Applied where the settings are put in use: FillSettings (the start, Reload, Settings opening) and Save.
/// </summary>
public partial class MainWindow
{
    bool? _stayActiveApplied;
    bool _refusedForCheck;

    /// <summary>
    /// The switch put in use. The state counts as applied only once Windows took the request: a refused one (its error code logged) is asked again at
    /// the next Save, Reload or Settings opening.
    /// </summary>
    internal void ApplyStayActive(bool on)
    {
        Backdrop.PauseWhenInactive = !on;
        if (_stayActiveApplied == on) return;
        var mode = on ? PowerThrottling.Mode.Off : PowerThrottling.Mode.System;
        int error;
        bool done;
        // Claude's check runs only (TestMode) - POE2PT_THROTTLE_REFUSE=1: the first request stands as refused (code 5, ERROR_ACCESS_DENIED), and the
        // next ApplyStayActive is made at once, to show a refusal is logged with its code and asked again.
        var standIn = TestMode && !_refusedForCheck && Environment.GetEnvironmentVariable("POE2PT_THROTTLE_REFUSE") == "1";
        if (standIn)
        {
            _refusedForCheck = true;
            (done, error) = (false, 5);
        }
        else done = PowerThrottling.Set(mode, out error);
        if (done)
        {
            _stayActiveApplied = on;
            Log.Info(on
                ? "Stay active when not clicked: on - Windows is told not to slow the app while another window is the active one; the background keeps moving."
                : "Stay active when not clicked: off - Windows decides; the background holds still while another window is the active one.");
        }
        else
            Log.Warn($"Stay active when not clicked: {(on ? "on" : "off")} - Windows refused the power throttling request (error {error}{(standIn ? ", the check's stand-in" : "")}); "
                + "it is asked again at the next Save, Reload or Settings opening. The background " + (on ? "keeps moving." : "holds still while another window is the active one."));
        if (standIn)
            Dispatcher.BeginInvoke(() =>
            {
                Log.Info("Check run: the refused power throttling request is asked again (the next ApplyStayActive).");
                ApplyStayActive(on);
            }, System.Windows.Threading.DispatcherPriority.Background);
    }
}
