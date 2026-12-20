using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Campaign;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// Campaign mode (Dillon 12-06 09:30): "you turn on campaign mode and it would start doing it. So it need to be a toggleable thing in the game" / "as
/// you're going through the campaign, I'd want to like cycle through and like show you all this information about the zone you're in, like what sort of
/// things drop here, what are some tips and tricks to like navigate it a bit better, just have that pop up as you're sort of entering the zones" /
/// "I also don't know if you can track what player level I am without me having to like open up a window to do it. Versus like zone level".
/// On: the game's log is followed (Core's GameLog: the zone, its monster level, his level), the guide's four pages are read once per app run
/// (GuideLoader), F3 is listened for (GameKeyboard) and the panel (CampaignPanel) shows over the game while it is in front. Off: all of it stops.
/// CLAUDE-CHOICE(campaign-key) (design 13): F3 while the game is in front shows or folds the panel; campaign mode itself is switched on in the app |
/// IMPLIES: F3 never switches campaign mode on or off, and the game still gets the F3 key.
/// THREADS: created, started and stopped on a window thread (the app's); the log's and the keys' events are marshalled to it.
/// </summary>
public sealed class CampaignMode : IDisposable
{
    static readonly object GuideGate = new();
    static Task<Guide>? _guideTask; // once per app run (CLAUDE-CHOICE(guide-in-memory))
    static CancellationTokenSource? _guideStop;
    static DispatcherTimer? _missingTimer;
    static int _missingReads;

    /// <summary>
    /// What the guide's reading is doing now ("Reading the guide's act 2 (2 of 4) ..."), null when no reading runs. <see cref="GuideReadingChanged"/>
    /// is raised on the reading's window thread whenever it changes; the panel and the Compendium's Campaign tab show it (his 12-07 06:2x UTC: "Or give
    /// you like a status bar of like it loading. I mean, it has to do that as well, because right now it just kind of looks like it's broken.").
    /// </summary>
    internal static string? GuideReading { get; private set; }
    internal static event Action? GuideReadingChanged;

    /// <summary>A reading ended (not stopped): the guide with all it holds - the load at start's, campaign mode's, the Campaign tab's, or a later one of
    /// the acts still missing (<see cref="ReadMissingLater"/>). Raised on the reading's window thread; the panel and the Compendium take it, so neither
    /// keeps an older guide with fewer acts.</summary>
    internal static event Action<Guide>? GuideRead;

    /// <summary>The acts still missing wait for their reading a minute later.</summary>
    internal static bool MissingReadWaiting => _missingTimer is { IsEnabled: true };

    readonly Dispatcher _ui;
    readonly string? _gameFolder;
    readonly string? _logFile;   // the check's sample log, else the game's
    readonly Rect? _standIn;     // the check's stand-in for the game
    readonly ZoneLevels _levels = new();
    readonly Dictionary<string, GuideZone> _byCode = new(StringComparer.Ordinal);
    readonly DispatcherTimer _nameWait;
    GameLog? _log;
    GameKeyboard? _keys;
    CampaignPanel? _panel;
    CancellationTokenSource? _cts;
    Guide? _guide;
    CampaignState _state = CampaignState.Empty;
    string? _openedKey;
    string? _logMessage;
    bool _watching;                 // this mode took the elevation watch (released only then)
    readonly bool _watchInCheck;    // the check's mode takes the watch as his game's does
    readonly Action? _failBeforeWatch; // the check's stand-in for a start that throws before the watch is taken
    readonly Guide? _checkGuide;    // the two-logs check's stand-in guide (no web page read)
    string? _loggedZone;            // the last zone written to log.txt (one DETAIL line per zone the panel shows)

    /// <summary>Campaign mode for his game: the game found as Settings says (GameInstall.Find), its log, the F3 key.</summary>
    public CampaignMode(Dispatcher ui, string? gameFolderSetting) : this(ui, gameFolderSetting, null, null) { }

    CampaignMode(Dispatcher ui, string? gameFolder, string? logFile, Rect? standIn, bool watchInCheck = false, Action? failBeforeWatch = null,
        Guide? checkGuide = null)
    {
        _ui = ui;
        _gameFolder = gameFolder;
        _logFile = logFile;
        _standIn = standIn;
        _watchInCheck = watchInCheck;
        _failBeforeWatch = failBeforeWatch;
        _checkGuide = checkGuide;
        // CLAUDE-CHOICE(name-wait): a zone whose name has not come 3 s after it was entered shows by its area code | IMPLIES: the panel never shows the
        // last zone's name for a new one; a name line that comes later replaces the code.
        _nameWait = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromSeconds(3) };
        _nameWait.Tick += (_, _) => NameWaitOver();
    }

    /// <summary>The check's campaign mode: a sample log instead of the game's, a stand-in rectangle for the game (always in front), no key hook.</summary>
    internal static CampaignMode ForCheck(Dispatcher ui, string logFile, Rect standIn) => new(ui, null, logFile, standIn);

    /// <summary>The check's mode that takes the elevation watch as his game's does (no key hook), and may throw at start just before taking it.</summary>
    internal static CampaignMode ForWatchCheck(Dispatcher ui, string logFile, Rect standIn, Action? failBeforeWatch) =>
        new(ui, null, logFile, standIn, watchInCheck: true, failBeforeWatch);

    /// <summary>The two-logs check's mode: a stand-in game folder (its logs\Client.txt and logs\LatestClient.txt, read as his game's are), a stand-in
    /// rectangle for the game, a stand-in guide (no web page read), no key hook.</summary>
    internal static CampaignMode ForGameFolderCheck(Dispatcher ui, string gameFolder, Rect standIn, Guide guide) =>
        new(ui, gameFolder, null, standIn, checkGuide: guide);

    public bool Running => _panel != null;
    internal CampaignPanel? Panel => _panel;
    internal Guide? LoadedGuide => _guide;
    internal GameLog? Reader => _log;

    /// <summary>Switches campaign mode on. Does nothing when it is on.</summary>
    public void Start()
    {
        if (_panel != null) return;
        _cts = new CancellationTokenSource();
        _state = CampaignState.Empty;
        _openedKey = null;
        _logMessage = null;
        _loggedZone = null;
        _byCode.Clear();

        // A panel cannot be drawn over exclusive fullscreen: said once, on switching on (the status line shows the log's line).
        if (_standIn is null && GameDisplay.ExclusiveFullscreen() == true)
            Log.Warn("Campaign mode: Path of Exile 2 is set to exclusive fullscreen, where nothing can be drawn over it - set the game's display mode " +
                     $"to windowed fullscreen to see the panel ({GameDisplay.ConfigFile}).");

        _panel = new CampaignPanel { StandInGame = _standIn };
        _panel.ShowZone(View());
        _panel.StartTracking();

        var logPath = _logFile ?? (GameInstall.Find(_gameFolder) is { } game ? GameLog.LogFileIn(game.Folder) : null);
        _log = _logFile != null ? new GameLog(_logFile) : GameLog.ForGame(_gameFolder);
        if (_log is null)
        {
            _logMessage = "The game's folder was not found, so its log cannot be read - set the game folder in Settings.";
            _panel.ShowZone(View());
        }
        else
        {
            _log.AreaEntered += s => _ui.BeginInvoke(() => OnArea(s, named: false));
            _log.AreaNamed += s => _ui.BeginInvoke(() => OnArea(s, named: true));
            _log.LevelChanged += s => _ui.BeginInvoke(() => OnLevel(s));
            _log.Start();
        }
        var token = _cts.Token;
        _ = _levels.ScanAsync(logPath, token).ContinueWith(_ => _ui.BeginInvoke(() => { if (!token.IsCancellationRequested) Redraw(); }), TaskScheduler.Default);

        if (_standIn is null)
        {
            // The app's one keyboard hook, shared with the Alt overlay (GameKeyboard.Acquire, CLAUDE-CHOICE(one-shared-hook)).
            try
            {
                _keys = GameKeyboard.Acquire();
                _keys.KeyDown += OnKey;
            }
            catch (Win32Exception ex)
            {
                _keys = null;
                Log.Warn($"Campaign mode: F3 will not show or fold the panel - Windows refused the keyboard hook ({ex.Message}).");
            }
        }

        // A game run as administrator keeps its keys (F3) from the hook: looked at without keys, said once per game process, and shown on the panel.
        _failBeforeWatch?.Invoke();
        GameElevationWatch.Changed += Redraw;
        if ((_standIn is null || _watchInCheck) && !_watching)
        {
            GameElevationWatch.Acquire(_ui);
            _watching = true;
        }

        GuideReadingChanged += OnGuideReading;
        GuideRead += OnGuideRead;
        _ = UseGuideAsync(token);
        Log.Info("Campaign mode on: the panel shows over Path of Exile 2 while it is in front; F3 shows or folds it.");
    }

    /// <summary>Switches campaign mode off: the panel closes, the log reader and the key hook stop. Never throws.</summary>
    public void Stop()
    {
        if (_panel is null) return;
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        _nameWait.Stop();
        _log?.Stop();
        _log = null;
        if (_keys != null)
        {
            _keys.KeyDown -= OnKey;
            GameKeyboard.Release();
            _keys = null;
        }
        GameElevationWatch.Changed -= Redraw;
        GuideReadingChanged -= OnGuideReading;
        GuideRead -= OnGuideRead;
        // Released only when this mode took it (a start that threw before taking it must not stop the Alt overlay's).
        if (_watching)
        {
            GameElevationWatch.Release();
            _watching = false;
        }
        StopGuideReading();
        try { _panel.Close(); } catch (InvalidOperationException) { }
        _panel = null;
        Log.Info("Campaign mode off.");
    }

    public void Dispose() => Stop();

    /// <summary>
    /// The guide, read once per app run; acts that failed are read again the next time it is asked for (campaign mode switched on, the Compendium's
    /// Campaign tab) and by themselves a minute later (ReadMissingLater, up to 3 times). A reading being stopped (campaign mode
    /// switched off, and on again before the hidden browser finished closing) is not handed out: a fresh reading starts after it ends.
    /// CLAUDE-CHOICE(guide-read-after-the-stopped-one): the fresh reading waits for the stopped one to end, then reads only what that one did not | IMPLIES:
    /// never two hidden browsers on the guide's profile at once; switching off and on quickly still reads the guide (no "could not be read" until the next
    /// switch); the panel says "Reading the guide's notes ..." a moment longer.
    /// </summary>
    internal static Task<Guide> GuideTask()
    {
        lock (GuideGate)
        {
            if (_guideTask is { IsCompleted: false } running)
            {
                if (_guideStop is { IsCancellationRequested: false }) return running;
                _guideStop = new CancellationTokenSource();
                _guideTask = ReadAfterStoppedAsync(running, _guideStop.Token);
                return _guideTask;
            }
            Guide? before = _guideTask is { IsCompletedSuccessfully: true } done ? done.Result : null;
            if (before is { Failures.Count: 0 }) return _guideTask!;
            _guideStop = new CancellationTokenSource();
            _guideTask = ReadGuideAsync(before, _guideStop.Token);
            return _guideTask;
        }
    }

    /// <summary>A fresh reading after a stopped one has ended: what that one read (when it finished before the stop took hold) is kept. Stays on the
    /// calling window thread (no ConfigureAwait(false)): GuideLoader's hidden browser needs it.</summary>
    static async Task<Guide> ReadAfterStoppedAsync(Task<Guide> stopped, CancellationToken ct)
    {
        Guide? before = null;
        try { before = await stopped; }
        catch (Exception) { } // cancelled or failed: everything is read again
        if (before is { Failures.Count: 0 }) return before;
        ct.ThrowIfCancellationRequested();
        return await ReadGuideAsync(before, ct);
    }

    /// <summary>
    /// A reading still going when campaign mode is switched off (or the app closes) is stopped, and its hidden browser closed.
    /// CLAUDE-CHOICE(stop-stops-reading): switching off stops a reading under way; the next switch-on reads the pages again | IMPLIES: the app never
    /// stays open in the background for a hidden browser after its window closed.
    /// </summary>
    static void StopGuideReading()
    {
        lock (GuideGate)
        {
            if (_guideTask is { IsCompleted: false }) try { _guideStop?.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    static async Task<Guide> ReadGuideAsync(Guide? before, CancellationToken ct)
    {
        var pages = GuideLoader.Pages.Where(p => before is null || before.Failures.ContainsKey(p.Act)).ToList();
        Guide read;
        try { read = await GuideLoader.LoadAsync(pages, new ReportNow(SetReading), ct); }
        finally { SetReading(null); }
        var guide = before is null ? read : new Guide([.. before.Acts, .. read.Acts], read.Failures);
        if (ct.IsCancellationRequested) return guide;
        if (guide.Failures.Count > 0) ReadMissingLater();
        try { GuideRead?.Invoke(guide); }
        catch (Exception ex) { Log.Error("campaign mode", "the guide's new reading was not shown", ex); }
        return guide;
    }

    static void SetReading(string? now)
    {
        if (GuideReading == now) return;
        GuideReading = now;
        // A shower's error never fails an act's reading (the reader's progress report runs inside its try for that act).
        try { GuideReadingChanged?.Invoke(); }
        catch (Exception ex) { Log.Error("campaign mode", "the guide's reading was not shown", ex); }
    }

    /// <summary>The reader's progress handed on at once, on the reading's own thread (Progress&lt;T&gt; would post it later - after the reading's end
    /// had already cleared it).</summary>
    sealed class ReportNow(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    /// <summary>
    /// CLAUDE-CHOICE(guide-missing-read-again): acts still missing after a reading (both of the reader's tries failed: no connection, the site down) are
    /// read again by themselves a minute later, up to 3 times in an app run | IMPLIES: a guide read at start with the PC offline fills in once the
    /// connection is back, with no switching off and on (his 12-07 06:2x UTC: "if we have load on, it should load it all ... It should load it all,
    /// especially if you turn campaign mode on, it has to load all this."); the panel and the Compendium get the fuller guide (GuideRead); switching
    /// campaign mode off does not stop a later reading waiting for its minute (it serves the load at start and the Compendium too; a reading under way is
    /// stopped as before, stop-stops-reading). VERIFIED 12-07 (--guide-check-missing, pages unreachable): later readings at 72, 133 and 195 s, none after.
    /// </summary>
    static void ReadMissingLater()
    {
        if (_missingReads >= 3 || MissingReadWaiting) return;
        _missingReads++;
        if (_missingTimer is null)
        {
            _missingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            _missingTimer.Tick += MissingTick;
        }
        _missingTimer.Start();
    }

    static async void MissingTick(object? sender, EventArgs e)
    {
        _missingTimer?.Stop();
        var which = _missingReads; // a failed reading schedules the next one (and counts it) before this line's log
        try
        {
            var guide = await GuideTask();
            Log.Info($"Campaign mode: the guide's missing acts read again ({which} of 3) - {guide.Acts.Count} of {GuideLoader.Pages.Count} acts" +
                     (guide.Failures.Count > 0 ? "; still missing: " + string.Join("; ", guide.Failures.OrderBy(f => f.Key).Select(f => $"act {f.Key} ({f.Value})")) : "."));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("campaign mode", "the guide's missing acts were not read again", ex); }
    }

    void OnGuideReading() => _ui.BeginInvoke(() =>
    {
        // Only while it has no guide for the zone shown: the reading's words are the panel's message then.
        if (_panel != null) Redraw();
    });

    void OnGuideRead(Guide guide) => _ui.BeginInvoke(() =>
    {
        if (_panel is null || _checkGuide != null) return;
        _guide = guide;
        _byCode.Clear();
        Redraw();
    });

    async Task UseGuideAsync(CancellationToken token)
    {
        Guide guide;
        if (_checkGuide != null) guide = _checkGuide;
        else
        {
            try { guide = await GuideTask(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                Log.Error("campaign mode", "the guide was not read", ex);
                guide = new Guide([], GuideLoader.Pages.ToDictionary(p => p.Act, _ => ex.Message));
            }
        }
        if (token.IsCancellationRequested || _panel is null) return;
        _guide = guide;
        _byCode.Clear();
        if (guide.Failures.Count > 0)
            Log.Warn("Campaign mode: the guide could not be read for " +
                     string.Join("; ", guide.Failures.OrderBy(f => f.Key).Select(f => $"act {f.Key} ({f.Value})")) +
                     " - the zone and the levels still come from the game's log.");
        else Log.Info($"Campaign mode: the guide is read - {guide.Zones.Count} zones in {guide.Acts.Count} acts.");
        Redraw();
    }

    // ---------- the game's log ----------

    void OnArea(CampaignState state, bool named)
    {
        if (_panel is null) return;
        _state = state;
        if (state.AreaName is null)
        {
            // Entered; the name comes on its own line about a second later (or the code shows after 3 s).
            _nameWait.Stop();
            _nameWait.Start();
            return;
        }
        _nameWait.Stop();
        if (state.AreaLevel is { } level && !state.IsTown) _levels.Record(state.AreaName, level);
        Show(open: true);
    }

    void NameWaitOver()
    {
        _nameWait.Stop();
        if (_panel is null || _state.AreaName != null || _state.AreaCode is null) return;
        Show(open: true);
    }

    void OnLevel(CampaignState state)
    {
        if (_panel is null) return;
        _state = _state with { CharacterName = state.CharacterName, CharacterClass = state.CharacterClass, Level = state.Level, LevelAt = state.LevelAt };
        // Between a zone's entry and its name the panel keeps the last zone; the new level shows with the new zone.
        if (!_nameWait.IsEnabled) Redraw();
    }

    void Redraw() => Show(open: false);

    static string? Warning() => GameElevationWatch.GameElevated ? GameElevationWatch.Message : null;

    /// <summary>
    /// Shows the zone; with open, a zone it has not opened for yet opens for a few seconds (design 13).
    /// CLAUDE-CHOICE(town-quiet): in a town or hideout (the log's seed 1) the panel does not open by itself; it shows the town folded | IMPLIES: no
    /// 8 seconds of "no notes" every time he goes to town.
    /// CLAUDE-CHOICE(open-new-zone-only): it opens only for a zone other than the last one it opened for | IMPLIES: back from town into the same zone,
    /// it stays folded; at switch-on it opens for the zone the log says he is in.
    /// </summary>
    void Show(bool open)
    {
        if (_panel is null) return;
        var view = View();
        _panel.ShowZone(view);
        LogZone(view);
        if (open && !_state.IsTown && _state.AreaCode != null && view.Key != _openedKey)
        {
            _openedKey = view.Key;
            _panel.OpenForAWhile();
        }
    }

    /// <summary>
    /// One DETAIL line in log.txt per zone the panel shows - "Campaign mode: zone G1_12 Freythorn -> guide act 1 zone 10" or "... -> not in the guide" -
    /// so his own log says what the panel did (12-06: it had no line after "the guide is read", and nothing showed what happened).
    /// CLAUDE-CHOICE(zone-log-line): a line when the zone (its code and name) or its match in the guide changes - the guide's arrival after a zone shows
    /// writes the zone again with its match; a level-up, a redraw or the same zone entered again straight after itself writes nothing | IMPLIES: one line
    /// per zone entered (a zone, its town and back are three lines).
    /// </summary>
    void LogZone(ZoneView view)
    {
        if (_state.AreaCode is null && _state.AreaName is null) return;
        var match = view.Zone is { } z ? $"guide act {z.Act} zone {z.Number}"
            : _guide is null ? "not in the guide (the guide is not read yet)"
            : _guide.Acts.Count == 0 ? "not in the guide (the guide could not be read)"
            : _state.IsTown ? "not in the guide (a town or hideout)"
            : "not in the guide";
        var line = $"Campaign mode: zone {_state.AreaCode ?? "-"} {_state.AreaName ?? "(no name yet)"} -> {match}";
        if (line == _loggedZone) return;
        _loggedZone = line;
        Log.Detail(line);
    }

    ZoneView View()
    {
        var s = _state;
        if (s.AreaCode is null && s.AreaName is null)
            return new ZoneView("", "No zone yet", null, s.Level, "", null, null,
                _logMessage ?? "Waiting for the game's log to say which zone you are in.", null, Warning());
        var name = s.AreaName ?? s.AreaCode!;
        // The zone's identity: its code and name (back in the same zone after town, the panel keeps its picture and does not open again).
        var key = $"{s.AreaCode}|{name}";
        var zone = _guide is not null && s.AreaName is not null ? Resolve(s.AreaName, s.AreaCode) : null;
        var actOfCode = ActOf(s.AreaCode);
        string head = "", message;
        string? next = null, credit = null;
        if (zone != null && _guide!.ActOf(zone) is { } act)
        {
            head = $"Act {zone.Act} · zone {zone.Number} of {act.Zones.Count}";
            if (_guide.Next(zone) is { } after)
            {
                var level = _levels.Of(after.Name) ?? after.Aliases.Select(_levels.Of).FirstOrDefault(l => l != null);
                next = $"Next: {after.Name}" + (level is { } l ? $" · monster level {l}" : "");
            }
            DateTime.TryParse(act.UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var updated);
            credit = $"From \"{act.Title}\" by {act.Author} on Mobalytics" + (updated == default ? "." : $", updated {updated:yyyy-MM-dd}.");
            message = "";
        }
        else
        {
            if (actOfCode is { } a) head = $"Act {a}";
            message = _logMessage
                      ?? (_guide is null ? GuideReading ?? "Reading the guide's notes ..."
                          : actOfCode is { } failedAct && _guide.Failures.TryGetValue(failedAct, out var why)
                              ? GuideReading ?? $"The guide's act {failedAct} could not be read ({why}) - " +
                                (MissingReadWaiting ? "it is read again in a minute; " : "") + "the zone and the levels come from the game's log."
                          : _guide.Acts.Count == 0 && _guide.Failures.Count > 0
                              ? GuideReading ?? $"The guide could not be read ({_guide.Failures.Values.First()}) - " +
                                (MissingReadWaiting ? "it is read again in a minute; " : "") + "the zone and the levels come from the game's log."
                          : s.IsTown ? "A town or hideout: the guide has no notes for it."
                          : "The guide has no notes for this zone.");
        }
        return new ZoneView(key, name, s.AreaLevel, s.Level, head, zone, next, message, credit, Warning());
    }

    /// <summary>
    /// The guide's zone for the log's zone name: matched by name (Guide.Matches); when several zones answer to it (the Ogham Manor's three floors), each
    /// new area code takes the next of them that no other code has taken.
    /// </summary>
    GuideZone? Resolve(string name, string? code)
    {
        if (_guide is null) return null;
        if (code != null && _byCode.TryGetValue(code, out var known) && _guide.Matches(name).Contains(known)) return known;
        var matches = _guide.Matches(name);
        if (matches.Count == 0) return null;
        var pick = matches[0];
        if (matches.Count > 1 && code != null)
        {
            var taken = _byCode.Values.ToHashSet();
            pick = matches.FirstOrDefault(m => !taken.Contains(m)) ?? matches[^1];
        }
        if (code != null) _byCode[code] = pick;
        return pick;
    }

    static readonly Regex ActCode = new(@"^G(?<act>\d+)_", RegexOptions.CultureInvariant);

    /// <summary>The act from the area's code ("G1_2" is act 1), or null (maps, hideouts).</summary>
    static int? ActOf(string? code) =>
        code != null && ActCode.Match(code) is { Success: true } m && int.TryParse(m.Groups["act"].Value, out var act) ? act : null;

    // ---------- F3 ----------

    void OnKey(GameKeyEvent e)
    {
        // CLAUDE-CHOICE(f3-plain): F3 alone (no Ctrl, Alt, Shift or Windows key), a first press (not the repeat of a held key), while the game is in
        // front | IMPLIES: F3 in another program never touches the panel; the game still gets the key.
        if (e.Key != Key.F3 || !e.GameInFront || e.Repeat || e.Modifiers != ModifierKeys.None) return;
        _ui.BeginInvoke(() => _panel?.ToggleOpen());
    }
}
