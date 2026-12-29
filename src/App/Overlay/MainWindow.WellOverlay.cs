using System.Windows;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Overlay;

namespace PoE2PriceTool.App;

/// <summary>
/// The desecration tiers overlay over the Well of Souls. Dillon 12-29 ~05:45 UTC: "I would love to get like a feature as well to do an overlay for what
/// tier desecrations are. Like, for example, here, knowing what tier these are so I don't have to go look them up would be great." - with a picture of the
/// game's "The Well of Souls" window (the item in the middle, three options under it, a Confirm button).
/// How: when the pointer rests over the game, the game's picture is read with Windows' text reader (WellWatch); when "The Well of Souls" is in it, the
/// options under it are matched to their modifiers and tiers (WellOfSouls) and the panel (WellPanel) stands each one's tier on its row, beside it.
/// CLAUDE-CHOICE(well-look-on-rest): a look when the pointer has rested 0.3 s, as the Logbook overlay's first; while the panel is up, again every 1.5 s
/// of the same rest; looks at least 0.5 s apart | IMPLIES: while the pointer moves nothing is read; every rest over the game anywhere is one read of
/// the whole picture at 0.75 (the Logbook overlay reads only its row of tabs off the Atlas) - HYPOTHESIS that this costs no frame in the game (a thread
/// below normal priority; the time of each look is in the log's first line of a read).
/// CLAUDE-CHOICE(well-panel-goes): the panel goes when two looks in a row do not see the title, or the game leaves the front | IMPLIES: a look that
/// misreads the title once leaves the panel up; the Logbook panel's rule.
/// Never in a check run (TestMode): it looks at the screen and the pointer.
/// </summary>
public partial class MainWindow
{
    WellWatch? _wellWatch;
    WellPanel? _wellPanel;
    DispatcherTimer? _wellTick;
    int _wellStamp, _wellRestLooks, _wellMisses;
    bool _wellBusy, _wellWhyLogged;
    Point? _wellRestAt;
    DateTime _wellRestSince, _wellAskedAt;
    string _wellLogged = "";

    /// <summary>
    /// CLAUDE-CHOICE(well-last-copy-10min): the last copied item counts as the item in the Well for 10 minutes after its copy | IMPLIES: a Ctrl+C of the
    /// item before putting it in names its class (and base); a copy from earlier in the session changes nothing.
    /// </summary>
    static readonly TimeSpan WellCopyRecent = TimeSpan.FromMinutes(10);

    /// <summary>At launch (from StartLogbookOverlay): the Settings box as overlay.json was left, and the overlay when it is on. In a check run only the
    /// panel's picture when POE2PT_WELL_SHOT asks for it.</summary>
    void StartWellOverlay()
    {
        WellOverlayBox.IsChecked = OverlayConfig.Load().Wells;
        if (TestMode)
        {
            if (Environment.GetEnvironmentVariable("POE2PT_WELL_SHOT") is { Length: > 0 } shot) WellShotCheck(shot);
            return;
        }
        Closed += (_, _) => StopWellOverlay();
        if (WellOverlayBox.IsChecked == true) StartWellOverlayNow();
    }

    /// <summary>The Settings box: saved at once, as the other overlays' (overlay-saves-at-once); a check run's click writes and starts nothing.</summary>
    void WellOverlayBox_Click(object sender, RoutedEventArgs args)
    {
        if (TestMode) return;
        var on = WellOverlayBox.IsChecked == true;
        SaveOverlays(c => c.Wells = on, "Desecration tiers overlay", on);
        if (on) StartWellOverlayNow();
        else StopWellOverlay();
    }

    void StartWellOverlayNow()
    {
        if (_wellTick != null) return;
        _wellPanel = new WellPanel();
        _wellWatch = new WellWatch(_e);
        _wellWatch.Start();
        (_wellBusy, _wellRestAt, _wellMisses, _wellLogged) = (false, null, 0, "");
        _wellTick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _wellTick.Tick += (_, _) => WellTick();
        _wellTick.Start();
        Log.Info("Desecration tiers overlay on: the Well of Souls' options are read when the pointer rests over the game.");
    }

    void StopWellOverlay()
    {
        if (_wellTick is null) return;
        _wellTick.Stop();
        _wellTick = null;
        _wellWatch?.Dispose();
        _wellPanel?.Close();
        (_wellWatch, _wellPanel) = (null, null);
        Log.Info("Desecration tiers overlay off.");
    }

    void WellTick()
    {
        if (_wellWatch is null || _wellPanel is null) return;
        var hwnd = GameWindow.Find();
        if (GameWindow.ClientRectPx(hwnd) is not { } gamePx || !GameWindow.IsForeground(hwnd))
        {
            _wellPanel.HideFaded();
            _wellRestAt = null;
            if (_wellWatch.TakeAnswer() is not null) _wellBusy = false;
            return;
        }
        var now = DateTime.UtcNow;
        if (_wellWatch.TakeAnswer() is { } answer)
        {
            _wellBusy = false;
            OnWellAnswer(answer);
        }
        if (_wellBusy && now - _wellAskedAt > TimeSpan.FromSeconds(5)) _wellBusy = false; // an answer lost: ask again at the next rest
        var game = GameWindow.ToDips(gamePx, _wellPanel);
        if (_wellPanel.IsVisible && game is { } g) _wellPanel.PlaceOver(g, gamePx);
        if (GameWindow.CursorPx() is not { } at || !gamePx.Contains(at)) return;
        if (_wellRestAt is not { } rest || Math.Abs(at.X - rest.X) > 6 || Math.Abs(at.Y - rest.Y) > 6)
        {
            (_wellRestAt, _wellRestSince, _wellRestLooks) = (at, now, 0);
            return;
        }
        var still = (now - _wellRestSince).TotalSeconds;
        var due = _wellRestLooks == 0 ? 0.3 : _wellPanel.IsVisible ? 0.3 + 1.5 * _wellRestLooks : double.MaxValue;
        if (_wellBusy || still < due || now - _wellAskedAt < TimeSpan.FromMilliseconds(500)) return;
        (_wellBusy, _wellAskedAt) = (true, now);
        _wellRestLooks++;
        // CLAUDE-CHOICE(well-blank-own-panel): the panel's own place (and 8 dots round it) is painted black in the picture before it is read | IMPLIES:
        // its chips, which stand on the options' rows, are never read into an option's line by Windows' reader; whatever of the game is under them is
        // not read either.
        var blank = game is { } shownOver ? _wellPanel.PlaceInGame(shownOver, gamePx) : null;
        var (cls, baseType) = WellLastCopy(now);
        _wellWatch.Post(new WellWatch.Ask(++_wellStamp, gamePx, blank, cls, baseType));
    }

    /// <summary>The last copied item's class and base, when it was copied in the last 10 minutes and is the newest on the price check page.</summary>
    (string? Class, string? Base) WellLastCopy(DateTime now)
    {
        if (now - _lastClipAt > WellCopyRecent || _checks.Count == 0 || _checks[0] is not { Copied: not null } entry) return (null, null);
        return (_e.ClassOf(entry.Item), entry.Item.BaseType.Length > 0 ? entry.Item.BaseType : null);
    }

    void OnWellAnswer(WellWatch.Answer a)
    {
        if (_wellPanel is null) return;
        if (a.Failed)
        {
            if (!_wellWhyLogged) Log.Warn($"Desecration tiers overlay: the screen was not read ({a.Why}).");
            _wellWhyLogged = true;
            return;
        }
        var look = a.Look!;
        var found = look.Read.Options.Where(o => o.Fits.Count > 0).ToList();
        if (!look.Seen || found.Count == 0)
        {
            // The title seen with nothing matched under it (the options not revealed yet) counts as not seen for the panel.
            if (++_wellMisses >= 2) _wellPanel.HideFaded();
            return;
        }
        _wellMisses = 0;
        var title = look.Title!;
        var u = a.GamePx.Height / 1440.0;
        // Just right of the widest of the title and the options, a line's height past it.
        var left = Math.Max(title.Right, found.Max(o => o.Right)) + 24 * u;
        var rows = found.Select(o => new WellPanel.Row(o.CenterY, WellOfSouls.Describe(o), true)).ToList();
        _wellPanel.Show(WellOfSouls.Caption(look.Read), rows, left);
        if (GameWindow.ToDips(a.GamePx, _wellPanel) is { } game) _wellPanel.PlaceOver(game, a.GamePx);
        _wellPanel.ShowFaded();
        // Logged once per set of options read: the modifiers' lines (the game's words for the options, never anything else on the screen) and their tiers.
        var said = string.Join("; ", found.Select(o => $"{string.Join(" / ", o.Lines)} -> {WellOfSouls.Describe(o)}"));
        if (said == _wellLogged) return;
        _wellLogged = said;
        Log.Info($"Desecration tiers: {found.Count} option(s) on the Well of Souls read in {a.Ms:0} ms ({WellOfSouls.Caption(look.Read)}): {said}.");
    }

    /// <summary>Claude's check runs only (TestMode, POE2PT_WELL_SHOT = where the picture is written): the panel drawn for his picture's three options with
    /// the tiers RePoE's data gives them on gloves (12-29) - made-up rows, no screen read.</summary>
    static void WellShotCheck(string shot)
    {
        WellPanel.RenderCheck(shot, "Gloves",
        [
            new(0, "T2 of 9 \u00B7 16\u201320 to 25\u201331", true),
            new(64, "T4 of 6 \u00B7 21\u201326 / 20\u201325", true),
            new(128, "T3 of 9 \u00B7 100\u2013119", true),
        ]);
        Log.Info($"Well check: the panel drawn into {System.IO.Path.GetFileName(shot)}.");
    }
}
