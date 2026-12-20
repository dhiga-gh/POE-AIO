using System.Windows;
using PoE2PriceTool.App.Overlay;

namespace PoE2PriceTool.App;

/// <summary>
/// The Alt overlay's place in the app window: Settings' "Alt overlay over the game" box (saved in config/overlay.json), the overlay started at launch
/// from the price check's start (MainWindow.PriceCheck.cs, OnSourceInitialized: one call) and stopped when the window closes, and the price check's
/// guard against the overlay's own copy (AltOverlayCopied).
/// </summary>
public partial class MainWindow
{
    AltOverlayMode? _altOverlay;

    /// <summary>
    /// At launch (one call from OnSourceInitialized, where the clipboard listener is set up): the Settings box ticked as overlay.json was left, the
    /// overlay started when it is on, and stopped when the window closes.
    /// CLAUDE-CHOICE(test-runs-no-overlay): Claude's check runs (TestMode) show the box but never start the overlay, from the file or the box | IMPLIES: a
    /// check run beside his app never puts a key hook over his game or sends a key; the overlay's own check is --overlay-check (AltOverlayCheck.cs).
    /// </summary>
    void StartAltOverlay()
    {
        var saved = OverlayConfig.Load();
        AltOverlayBox.IsChecked = saved.On;
        Closed += (_, _) => StopAltOverlay();
        if (saved.On && !TestMode) StartAltOverlayMode();
    }

    /// <summary>
    /// The Settings box: saved in overlay.json, then the overlay started or stopped.
    /// CLAUDE-CHOICE(overlay-saves-at-once): a click saves it at once, not with Settings' "Save" button (as campaign mode's switch and "Price check
    /// default" do) | IMPLIES: the overlay goes on or off with the click.
    /// CLAUDE-CHOICE(test-click-writes-nothing): in a check run (TestMode) a click on the box writes nothing and starts nothing | IMPLIES: a check that
    /// clicks it never changes his overlay.json (the box shows the click; the next real launch shows the saved state).
    /// </summary>
    void AltOverlayBox_Click(object sender, RoutedEventArgs args)
    {
        if (TestMode) return;
        var on = AltOverlayBox.IsChecked == true;
        SaveOverlays(c => c.On = on, "Alt overlay", on); // the Waystone overlay's switch in the same file stays as it is (round 61)
        if (on) StartAltOverlayMode();
        else StopAltOverlay();
    }

    void StartAltOverlayMode()
    {
        if (_altOverlay?.Running == true) return;
        _altOverlay = new AltOverlayMode(Dispatcher, _e);
        _altOverlay.Start();
    }

    void StopAltOverlay()
    {
        _altOverlay?.Stop();
        _altOverlay = null;
    }

    /// <summary>
    /// The clipboard as it is now is the Alt overlay's own copy (by the clipboard's change count - OwnCopyGuard, CLAUDE-CHOICE(own-copy-by-count)): the
    /// price check does not price it. Any change after the overlay's is his and is priced.
    /// </summary>
    static bool AltOverlayCopied() => AltOverlayMode.IsOwnCopy(GameCopy.ClipboardSequence());
}
