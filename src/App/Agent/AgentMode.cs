using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;

namespace PoE2PriceTool.App.Agent;

/// <summary>How long each step of one question took (the check's and the log's numbers).</summary>
public sealed record AgentTurn(string Heard, string Answer, IReadOnlyList<string> Tools, string? Error, double AudioSeconds, TimeSpan PressToText,
    TimeSpan Transcribe, TimeSpan TextToAnswer, TimeSpan? ModelFetch, string EndedBy)
{
    /// <summary>The seconds of silence cut after his last word before the read (trim-trailing-silence, T72).</summary>
    public double TrimmedSeconds { get; init; }
    /// <summary>The model that answered ("haiku", "opus"; "" = Claude Code's default), and the one that handed it over when it was handed (T69).</summary>
    public string Model { get; init; } = "";
    public string? HandedBy { get; init; }
    /// <summary>"reading" or "answering" when the question was cancelled there (T74), else null.</summary>
    public string? CancelledWhile { get; init; }
}

/// <summary>
/// The agent in the app. Dillon 12-06 17:33: "it'd be great to have an agent like in terminal in the app ... press like, I don't know, F12 sort of thing or
/// some key. And then the result of it is that it opens the mic so you can talk to the agent." / 17:59 UTC: "Ideally, I wish the hotkey mic would work when the
/// game's not in front as well ... I'm playing the game. Don't want to go ahead and change the screen because I don't want to click off the game, but I want
/// to open the mic sort of thing to get the MCP to do it. So it needs to work even when I'm not selected on it."
/// The hot mic key (the app's one key hook, GameKeyboard - it only watches, never takes focus) -> the mic (AgentMic) until a second press or silence ->
/// Whisper on this PC (AgentWhisper) -> Claude Code on his plan (ClaudeAgent) with the app's tools (AgentPipe, AgentTools) -> the panel over the game
/// (AgentPanel). Nothing here brings the app's window forward.
/// CLAUDE-CHOICE(agent-press-while-working): a press while a question is being read or answered is not a new question - the panel says which it is still
/// doing and that the press started nothing | IMPLIES: one question at a time; the answer to the first always shows.
/// His words (12-07 06:2x UTC): "it does say press F9 again in order to end the conversation, sort of thing. But I did press it, and I think what's
/// happening maybe is that it already detected the end. And then I started a new one, and then it got stuck." The panel now says what happens: once the
/// end of his speech is heard it says it is reading (with the seconds so far), and a press then says it started nothing.
/// THREADS: created, started, stopped and pressed on the window's thread; the hook's keys and the mic's end are marshalled to it.
/// </summary>
public sealed class AgentMode : IDisposable
{
    enum State { Idle, Listening, Fetching, Reading, Answering }

    readonly Dispatcher _ui;
    readonly Engine _e;
    readonly bool _test;
    readonly AgentPipe _pipe;
    readonly AgentToolRegistry _tools;
    readonly ClaudeAgent _claude = new();
    readonly AgentWhisper _whisper = new();
    readonly CancellationTokenSource _stop = new();
    GameKeyboard? _keys;
    bool _watching;
    HotMicKey? _cancelKey;
    /// <summary>The question running now (T74): cancelled by the cancel key or the panel's Cancel; null between questions.</summary>
    CancellationTokenSource? _turn;
    /// <summary>What cancelled the question running ("Ctrl+F9", "the panel's Cancel"), null while it is not cancelled.</summary>
    string? _cancelledBy;
    /// <summary>The panel's "Cancelling..." shown for the question running (the window's thread only).</summary>
    bool _cancellingShown;
    Task? _preload;
    AgentMic? _mic;
    AgentPanel? _panel;
    HotMicKey? _key;
    State _stateNow;
    /// <summary>What the agent is doing now; every change also sets or clears the "in use" mark an update looks at (MarkInUse).</summary>
    State _state
    {
        get => _stateNow;
        set
        {
            _stateNow = value;
            MarkInUse(value != State.Idle);
        }
    }

    /// <summary>
    /// Held while the agent listens, reads or answers: a named event Windows shows to other programs, with this copy's process number in its name.
    /// Dillon 12-12 22:30 UTC: "It's crashing over and over again after I spoke to it using F9. Fix it." VERIFIED from the log: no crash - the update
    /// script asked the app to close while he talked to the agent (his question was cut off), and again after each reopening. tools\update-app.ps1 asks
    /// once, and never while this mark is there.
    /// </summary>
    EventWaitHandle? _inUse;

    /// <summary>The mark's name: tools\update-app.ps1 looks for the same one.</summary>
    internal static string InUseName(int processId) => $@"Local\PoE2PriceTool.App.AgentInUse.{processId}";

    void MarkInUse(bool inUse)
    {
        if (inUse == (_inUse is not null)) return;
        if (!inUse)
        {
            _inUse?.Dispose();
            _inUse = null;
            return;
        }
        try { _inUse = new EventWaitHandle(true, EventResetMode.ManualReset, InUseName(Environment.ProcessId)); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            Log.Warn("Agent: the in-use mark was not set (" + ex.Message + "); an update goes by the log's lines instead.");
        }
    }

    Stopwatch _sincePress = new();
    DispatcherTimer? _readingTick;
    Stopwatch _reading = new();
    bool _pressedWhileBusy;
    double _readingAudio;
    string _fetchLine = "";

    public AgentMode(Dispatcher ui, Engine e, AgentToolRegistry tools, bool testMode)
    {
        _ui = ui;
        _e = e;
        _test = testMode;
        _pipe = new AgentPipe(tools, ui);
        _tools = tools;
        _claude.RefuseToolCalls = _tools.RefuseCalls; // agent-cancel-refuses-late-tools
        _claude.AcceptToolCalls = _tools.AcceptCalls;
    }

    public string PipeName => _pipe.Name;
    internal AgentWhisper Whisper => _whisper;
    internal AgentPanel Panel
    {
        get
        {
            if (_panel is null)
            {
                _panel = new AgentPanel { OffScreen = _test };
                _panel.CancelPressed += () => Cancel("the panel's Cancel");
            }
            return _panel;
        }
    }

    /// <summary>How the last question was read: trimmed, untrimmed (and why), or trimmed then untrimmed (the check's line).</summary>
    internal string LastReadAs => _lastReadAs;

    /// <summary>Claude's check runs only: the speech model's hints the last read was given.</summary>
    internal string LastPromptForCheck { get; private set; } = "";
    string _lastReadAs = "";

    /// <summary>The last question's timings (the check).</summary>
    internal AgentTurn? LastTurn { get; private set; }

    static int _turnNumber;

    /// <summary>The hot mic turn the agent is on (1 = the first since the app started): a tool that must wait for his answer in a later turn (price_stash_tab's
    /// go after its estimate) compares it.</summary>
    internal static int TurnNumber => Volatile.Read(ref _turnNumber);

    /// <summary>A new hot mic turn starts (AnswerAsync; Claude's check runs call it to stand for one).</summary>
    internal static void BeginTurn() => Interlocked.Increment(ref _turnNumber);

    /// <summary>
    /// Starts the agent: the tool pipe, and - not in Claude's check runs - the hot mic key on the app's key hook.
    /// CLAUDE-CHOICE(test-runs-no-hot-mic): Claude's check runs (TestMode) never put the key hook in and never open the mic; their check feeds a WAV file
    /// instead (MainWindow.Agent.cs) | IMPLIES: a check beside his app never listens to his keys or his mic.
    /// </summary>
    public void Start()
    {
        _pipe.Start();
        if (_test) return;
        ApplySettings();
        _ = StartClaudeWithAppAsync();
    }

    /// <summary>Claude Code answered or said it is signed in during this app run (a fresh kept-open process may be started ahead of a question).</summary>
    volatile bool _claudeSignedIn;

    /// <summary>Claude's check runs only: WarmClaude runs in a check run too (part H's measure of T86); off, a check run never starts Claude ahead.</summary>
    internal static bool WarmInCheck;

    /// <summary>
    /// T86, Dillon 12-07 18:24 UTC: "Also, maybe just Claude Code can just start when you open the app instead of having it load the first time you ask a
    /// question." VERIFIED by the lead 18:3x UTC (one real haiku process, nothing sent for 15 s): only local events came (no init line, nothing reached the
    /// model); the question sent after it had its init line 126 ms later and its answer 2.8 s later.
    /// CLAUDE-CHOICE(agent-start-with-app): once the app's own loading is done (the engine's lists in, and the Compendium's data when Load everything at
    /// start is on; at most 3 minutes), then 5 s more, with a hot mic key set, Claude Code's sign-in is asked once ("claude auth status") and, when it is found and signed in,
    /// the commands model's Claude Code is started with nothing sent, waiting for his first question; when it cannot start, the first question starts
    /// it as before | IMPLIES: one Claude Code process (with the app's MCP relay it starts) is in memory for the whole session from the app's start, and
    /// one "claude auth status" runs at each start (F1's rule - asked only when Settings opens - is about the Settings page and is kept there); his first
    /// question no longer waits for Claude Code's start, nothing is sent to Claude before he asks, and a PC busy at the app's start gets Claude Code's
    /// start (the 16.7 s of his log) then rather than at the question.
    /// </summary>
    async Task<bool> StartClaudeWithAppAsync()
    {
        try
        {
            var wait = Stopwatch.StartNew();
            while ((_e.Stats is null || _e.Names is null || (_e.Settings.LoadAllAtStart && PoE2PriceTool.GameFiles.GameData.Current is null))
                   && wait.Elapsed < TimeSpan.FromMinutes(3))
                await Task.Delay(1000, _stop.Token);
            await Task.Delay(TimeSpan.FromSeconds(5), _stop.Token);
            if (_key is null && !_test) return false; // no hot mic key: no question can come
            var path = _e.Settings.Agent.ClaudePath;
            if (ClaudeAgent.FindClaude(path) is null) return false;
            var signIn = await ClaudeAgent.SignInAsync(path, _stop.Token);
            if (signIn.Error is not null || !signIn.LoggedIn)
            {
                Log.Info("Agent: Claude Code was not started with the app (" + (signIn.Error ?? "not signed in") + "); the first question starts it.");
                return false;
            }
            _claudeSignedIn = true;
            return await WarmClaudeAsync("the app's start");
        }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>
    /// A fresh kept-open Claude Code for the commands model, started in the background with nothing sent, when Claude Code is known to be signed in and
    /// none is open for the settings (claude-kept-open-fresh-after-end, claude-kept-open-idle-60min, agent-start-with-app). Never throws.
    /// </summary>
    Task<bool> WarmClaudeAsync(string why)
    {
        if ((_test && !WarmInCheck) || !_claudeSignedIn || _stop.IsCancellationRequested) return Task.FromResult(false);
        var settings = _e.Settings.Agent;
        var model = AgentModel.Commands(settings);
        return Task.Run(async () =>
        {
            var had = _claude.HasKeptOpen;
            if (!await _claude.WarmAsync(_pipe.Name, settings, model, withoutProxy: _test, _stop.Token)) return false;
            if (!had) Log.Info($"Agent: Claude Code ({model}) started ahead of the next question ({why}).");
            _claude.TouchIdle(() => _ = WarmClaudeAsync($"{ClaudeAgent.IdleEnd.TotalMinutes:0} minutes with no question"));
            return true;
        });
    }

    /// <summary>After a question: the kept-open Claude Code's idle end counted from now, or - when the question ended it (a cancel, an error, a
    /// hand-over) - a fresh one started ahead of the next question (claude-kept-open-fresh-after-end).</summary>
    void KeepClaudeWarm(string why)
    {
        if (_claude.HasKeptOpen) _claude.TouchIdle(() => _ = WarmClaudeAsync($"{ClaudeAgent.IdleEnd.TotalMinutes:0} minutes with no question"));
        else _ = WarmClaudeAsync(why);
    }

    /// <summary>Claude's check (part H, T86): the start with the app as his app runs it (the stand-in's sign-in asked), with WarmInCheck on.</summary>
    internal Task<bool> StartWithAppForCheck() => _test && WarmInCheck ? StartClaudeWithAppAsync() : Task.FromResult(false);

    /// <summary>
    /// The agent's settings read again (the Settings page's Save calls this, MainWindow.xaml.cs): the hot mic key parsed anew, the key hook put in or taken
    /// out with it. The mic, Whisper's model and the claude command are read at each question already.
    /// </summary>
    public void ApplySettings()
    {
        if (_test) return;
        _key = HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out var problem);
        if (problem is not null) Log.Warn("Agent: " + problem + "; the hot mic is off until it is set again.");
        _cancelKey = HotMicKey.Parse(_e.Settings.Agent.CancelKey, out var cancelProblem);
        if (cancelProblem is not null) Log.Warn("Agent: the cancel key: " + cancelProblem + "; the panel's Cancel button still cancels.");
        if (_key is null)
        {
            Unhook();
            return;
        }
        // T71: the speech model read in the background now, so his first question does not wait for it.
        _ = PreloadSpeechModel();
        _ = WarmClaudeAsync("the settings were applied"); // a new model, effort or path: a fresh Claude Code for them (nothing when the same)
        if (_keys is not null)
        {
            KeepKeys(_keys, _key, _cancelKey);
            Log.Info($"Agent: press {_key} anywhere to talk to the agent.");
            return;
        }
        try
        {
            _keys = GameKeyboard.Acquire();
            _keys.KeyDown += OnKeyDown;
            // price_check with price: false marks its Ctrl+C as the overlay's own copy (OwnCopyGuard): his own Ctrl+C typed meanwhile must end that
            // wait even with the Alt overlay off, so it is priced. A second subscriber beside the overlay's is harmless (EndWait at the same count
            // twice: the second finds the wait already closed).
            _keys.KeyDownInHook += PoE2PriceTool.App.Overlay.AltOverlayMode.HisCopyKey;
            KeepKeys(_keys, _key, _cancelKey);
        }
        catch (Win32Exception ex)
        {
            _keys = null;
            Log.Error("agent", "the hot mic key could not be listened for (Windows refused the key hook)", ex);
            return;
        }
        // A game run as administrator keeps its keys from this app's hook (UIPI): the watch logs it once, as for the Alt overlay.
        GameElevationWatch.Changed += OnElevationChanged;
        GameElevationWatch.Acquire(_ui);
        _watching = true;
        OnElevationChanged();
        Log.Info($"Agent: press {_key} anywhere to talk to the agent.");
    }

    public void Stop()
    {
        Unhook();
        try { _stop.Cancel(); } catch (ObjectDisposedException) { }
        _claude.EndKeptOpen("the app closes", endJob: true);
        _mic?.Dispose();
        _mic = null;
        _pipe.Dispose();
        StopReadingTick();
        _whisper.Dispose();
        _panel?.Close();
        _panel = null;
    }

    void Unhook()
    {
        if (_keys is { } keys)
        {
            keys.KeyDown -= OnKeyDown;
            keys.KeyDownInHook -= PoE2PriceTool.App.Overlay.AltOverlayMode.HisCopyKey;
            keys.Keep(null, default);
            GameKeyboard.Release();
            _keys = null;
        }
        if (_watching)
        {
            GameElevationWatch.Changed -= OnElevationChanged;
            GameElevationWatch.Release();
            _watching = false;
        }
    }

    public void Dispose() => Stop();

    /// <summary>The hot mic key held back from the game and every other program (CLAUDE-CHOICE(hot-mic-key-kept), GameKeyboard.Keep).</summary>
    internal static void KeepKey(GameKeyboard keys, HotMicKey key) => keys.Keep(System.Windows.Input.KeyInterop.VirtualKeyFromKey(key.Key), key.Modifiers);

    /// <summary>
    /// The talk key and the cancel key held back from the game and every other program, each with exactly its own modifiers (GameKeyboard.KeepKeys).
    /// CLAUDE-CHOICE(cancel-key-kept): the cancel key (Ctrl+F9) is held back under the same conditions as the talk key (hot-mic-key-kept): while the
    /// hook is in, typed (not sent by a program), with exactly its modifiers | IMPLIES: Ctrl+F9 never reaches the game or another program while the
    /// agent is on, even between questions (when it cancels nothing); F9 with other modifiers still passes.
    /// </summary>
    internal static void KeepKeys(GameKeyboard keys, HotMicKey talk, HotMicKey? cancel) =>
        keys.KeepKeys([.. new[] { talk, cancel }.OfType<HotMicKey>().Select(k => (System.Windows.Input.KeyInterop.VirtualKeyFromKey(k.Key), k.Modifiers))]);

    /// <summary>The app's key hook hears no key while a game run as administrator is in front (Windows keeps them from it), so the hot mic key is silent then.</summary>
    public const string ElevatedMessage = "Path of Exile 2 runs as administrator and this app does not, so Windows keeps the game's keys from it: the hot mic " +
                                          "key cannot be heard while the game is in front. Run the price tool as administrator too, or the game without it.";

    /// <summary>The game's elevation changed (the window thread): the hot mic's own line in the log and a note on the panel, once each time it becomes so.</summary>
    void OnElevationChanged()
    {
        if (!GameElevationWatch.GameElevated) return;
        Log.Warn("Agent: " + ElevatedMessage);
        Panel.ShowNote(ElevatedMessage, error: true);
    }

    /// <summary>
    /// The hook's key-down (its own thread): the hot mic key is handed to the window thread; the cancel key ends the question's work at once on a pool
    /// thread (CancelNow) and is handed to the window thread for the panel. Round 17 TH3 (agent-cancel-keeps-session): while the kept-open Claude Code
    /// answers, "ends the question's work" is its interrupt and the tools refused - no process is killed.
    /// </summary>
    void OnKeyDown(GameKeyEvent e)
    {
        switch (Route(e, _key, _cancelKey))
        {
            case "talk": _ui.BeginInvoke(Press); break;
            case "cancel":
                var by = _cancelKey!.ToString();
                // The question the key was pressed in: a cancel that reaches the window after that question ended never touches the next one.
                var asked = Volatile.Read(ref _asked);
                // A pool thread ends the work, so neither the window's thread nor this one (which raises every key to the app) waits for the kill.
                ThreadPool.QueueUserWorkItem(_ => CancelNow(by, asked));
                _ui.BeginInvoke(() => Cancel(by, asked));
                break;
        }
    }

    /// <summary>Guards _turn, _cancelledBy and _asked between the window's thread and the hook's (CancelNow).</summary>
    readonly object _cancelGate = new();

    /// <summary>Which question the agent is on: one more at each question's end (Done), so a cancel carries the question it was pressed in.</summary>
    int _asked;

    /// <summary>
    /// T85, Dillon 12-07 18:1x UTC: "Control F9 is not working" / "The app seemed to basically freeze when the MCP was running". FOUND (part H's check,
    /// MainWindow.AgentCheckH.cs): the cancel key reached the question only through the window's thread (BeginInvoke), so while a tool's work held that
    /// thread the cancel waited behind it - and a question that ended meanwhile found nothing to cancel. Now the question's cancel is fired here, on a
    /// pool thread: Claude Code's process and every process it started end through the agent's Job object (ClaudeAgent's token registration,
    /// AgentJob.EndAll) without waiting for the window; the panel's "Cancelled" follows when the window is free (Cancel, AnswerAsync's catch).
    /// Listening, and the moment before a question's cancel exists, are left to the window's thread (Cancel) as before.
    /// THREADS: any.
    /// </summary>
    void CancelNow(string by, int asked)
    {
        CancellationTokenSource? turn;
        lock (_cancelGate)
        {
            if (_asked != asked || _turn is null || _cancelledBy is not null) return;
            _cancelledBy = by;
            turn = _turn;
        }
        Log.Info($"Agent: {by} - the question's work ended off the window's thread (the window not waited for).");
        EndWork(turn);
    }

    /// <summary>A question's cancel fired (its token's registrations: Claude Code's processes killed, the job ended, the read stopped). Any thread.</summary>
    static void EndWork(CancellationTokenSource turn)
    {
        try { turn.Cancel(); }
        catch (ObjectDisposedException) { } // the question ended meanwhile
        catch (AggregateException ex) { Log.Error("agent", "the cancel's clean-up failed", ex); }
    }

    /// <summary>
    /// What a key-down is: "cancel" (the cancel key, T74), "talk" (the hot mic key) or null. Each matches only its own modifiers exactly
    /// (HotMicKey.Matches), so Ctrl+F9 is never also F9: it cancels and never talks, starts or stops. The same test the hook's keys go through and the
    /// check's (RouteForCheck).
    /// </summary>
    static string? Route(GameKeyEvent e, HotMicKey? talk, HotMicKey? cancel) =>
        cancel?.Matches(e) == true ? "cancel" : talk?.Matches(e) == true ? "talk" : null;

    /// <summary>
    /// T74, Dillon 12-07 17:0x UTC: "I'd love to have a way to cancel what you just asked for, just in case like you ask it for something and you're like,
    /// actually, never mind, I don't need it." The question running is stopped where it is: the mic closed, the speech model's fetch or the read
    /// stopped, or Claude Code's process and every process it started ended through the agent's Job object (ClaudeAgent, AgentJob.EndAll). The panel
    /// says "Cancelled". What the agent already did stays done (a page it opened, a search it made). Between questions it does nothing.
    /// CLAUDE-CHOICE(agent-cancel-while-listening): the cancel key also works while listening - the mic closes and nothing is read | IMPLIES: a question
    /// he regrets mid-sentence is dropped without waiting for the read.
    /// </summary>
    internal void Cancel(string by, int? asked = null)
    {
        // A cancel pressed in a question that has ended since (the window was busy until after it): nothing to cancel, and never the next question.
        if (asked is { } a && a != Volatile.Read(ref _asked)) return;
        switch (_state)
        {
            case State.Listening:
            {
                var mic = _mic;
                _mic = null;
                try { mic?.Dispose(); }
                catch (Exception ex) { Log.Error("agent", "the mic was not let go cleanly", ex); }
                Log.Info($"Agent: cancelled ({by}) while listening, after {_sincePress.Elapsed.TotalSeconds:0.0} s; nothing was read.");
                _state = State.Idle;
                lock (_cancelGate) _asked++; // this question ended here (no Done)
                Panel.SetBusy(false);
                Panel.ShowCancelled("Stopped listening: nothing was read or asked.");
                return;
            }
            case State.Fetching or State.Reading or State.Answering:
                // A press in the moment between the end of his speech and the read's start (no question's cancel yet) waits for it.
                if (_turn is null)
                {
                    var now = asked ?? Volatile.Read(ref _asked);
                    _ui.BeginInvoke(DispatcherPriority.Background, () => Cancel(by, now));
                    return;
                }
                // The cancel key's press has already ended the work from the hook's thread (CancelNow); here the panel says so.
                bool first;
                lock (_cancelGate)
                {
                    first = _cancelledBy is null;
                    if (first) _cancelledBy = by;
                }
                if (_cancellingShown) return;
                _cancellingShown = true;
                Panel.ShowState("Cancelling...");
                // AnswerAsync's catch says "Cancelled" once the work has stopped; the kill runs on a pool thread, never holding the window.
                if (first) ThreadPool.QueueUserWorkItem(t => EndWork((CancellationTokenSource)t!), _turn);
                return;
        }
    }

    /// <summary>
    /// T71: the speech model loaded in the background (AgentWhisper.PreloadAsync) when it is on disk; once per app run. Null when there is nothing to load.
    /// </summary>
    Task? PreloadSpeechModel()
    {
        if (_preload is not null) return _preload;
        var model = AgentWhisper.Find(_e.Settings.Agent.WhisperModel);
        if (model is null || AgentWhisper.ModelFile(model) is not { } file) return null; // fetched and loaded at the first press, as before
        return _preload = _whisper.PreloadAsync(file, _stop.Token);
    }

    /// <summary>The hot mic key: listen; while listening, stop and ask; while reading or answering, say so and start nothing.</summary>
    void Press()
    {
        switch (_state)
        {
            case State.Idle: StartListening(); break;
            case State.Listening: _ = FinishListeningAsync("the key pressed again"); break;
            case State.Fetching:
                _pressedWhileBusy = true;
                ShowFetching(_fetchLine);
                break;
            case State.Reading:
                _pressedWhileBusy = true;
                ShowReading();
                break;
            case State.Answering:
                _pressedWhileBusy = true;
                Panel.ShowState(AnsweringLine());
                break;
        }
    }

    string KeyName => _key?.ToString() ?? HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out _)?.ToString() ?? "the hot mic key";

    /// <summary>
    /// The panel's line while Whisper reads: the seconds so far, a word when it is slow, and - after a press - that the press started nothing.
    /// CLAUDE-CHOICE(agent-reading-line): "Reading what you said... N s", "(slower than usual)" once it has taken twice the question's length (at least
    /// 10 s), and after a press "- <key> starts nothing until this answer shows" | IMPLIES: a long read shows it is still going rather than looking stuck;
    /// a second press is answered on the panel at once.
    /// </summary>
    void ShowReading()
    {
        var s = (int)_reading.Elapsed.TotalSeconds;
        var line = $"Reading what you said... {s} s";
        if (s >= Math.Max(10, 2 * _readingAudio)) line += " (slower than usual)";
        if (_pressedWhileBusy) line += $" - {KeyName} starts nothing until this answer shows{CancelWords}";
        Panel.ShowState(line);
    }

    /// <summary>The panel's line while the speech model is fetched (first use only), with the press note after a press.</summary>
    void ShowFetching(string line)
    {
        _fetchLine = line;
        Panel.ShowState(_pressedWhileBusy ? $"{line} - {KeyName} starts nothing until this answer shows{CancelWords}" : line);
    }

    string AnsweringLine() => $"Still answering your last question - {KeyName} starts nothing until the answer shows{CancelWords}";

    /// <summary>
    /// CLAUDE-CHOICE(agent-busy-line-names-cancel): the "starts nothing" lines end with "(Ctrl+F9 cancels)" | IMPLIES: a second F9 while it works tells
    /// him how to cancel; nothing else in the line changes.
    /// </summary>
    string CancelWords => CancelKeyName is { } c ? $" ({c} cancels)" : "";

    /// <summary>The cancel key's name ("Ctrl+F9"), null when none is set.</summary>
    string? CancelKeyName => (_cancelKey ?? HotMicKey.Parse(_e.Settings.Agent.CancelKey, out _))?.ToString();

    /// <summary>
    /// Reading starts: the panel's reading line, once a second. The seconds count from the first call of a read, and again from the end of a first-use
    /// fetch (so the fetch's time is not read as a slow read); a press made during the fetch is still said.
    /// </summary>
    void StartReadingTick()
    {
        if (_state == State.Reading && _readingTick?.IsEnabled == true) return;
        if (_state != State.Reading)
        {
            if (_state != State.Fetching) _pressedWhileBusy = false;
            _state = State.Reading;
            _reading = Stopwatch.StartNew();
        }
        ShowReading();
        _readingTick ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => { if (_state == State.Reading) ShowReading(); }, _ui);
        _readingTick.Start();
    }

    void StopReadingTick() => _readingTick?.Stop();

    /// <summary>The zone he is in, read from the game's log while he speaks (agent-whisper-hints-current-act); null until read.</summary>
    Task<string?>? _whereAt;

    /// <summary>Claude's check runs only: the zone the speech model's hints start from (a check has no game log).</summary>
    internal static string? AreaForCheck;

    void StartListening()
    {
        var gameFolder = _e.Settings.GameFolder;
        _whereAt = Task.Run(() => AgentTools.CurrentAreaCode(gameFolder));
        _state = State.Listening;
        _sincePress = Stopwatch.StartNew();
        Panel.ShowListening(_key?.ToString() ?? "the key");
        Panel.SetBusy(true, CancelKeyName);
        var mic = new AgentMic();
        mic.Ended += why => _ui.BeginInvoke(() => _ = FinishListeningAsync(why));
        try { mic.Start(_e.Settings.Agent.MicDevice); }
        catch (Exception ex)
        {
            Log.Error("agent", "the mic did not open", ex);
            Panel.SetBusy(false);
            Panel.ShowNote("The mic did not open: " + ex.Message, error: true);
            _state = State.Idle;
            return;
        }
        _mic = mic;
        Log.Info($"Agent: listening ({KeyName} pressed).");
    }

    async Task FinishListeningAsync(string why)
    {
        if (_state != State.Listening || _mic is not { } mic) return;
        _mic = null;
        float[] samples;
        try
        {
            // The end is heard: the panel stops saying to press the key again before the mic is even closed.
            StartReadingTick();
            samples = mic.Stop();
        }
        catch (Exception ex)
        {
            // Never left counting "Reading what you said..." with every press starting nothing (the fresh check's F2): the turn ends, and says why.
            Log.Error("agent", "the mic did not close", ex);
            Panel.ShowNote("The mic did not close: " + ex.Message, error: true);
            Done(new("", "", [], ex.Message, 0, _sincePress.Elapsed, default, default, null, why));
            return;
        }
        finally
        {
            try { mic.Dispose(); }
            catch (Exception ex) { Log.Error("agent", "the mic was not let go cleanly", ex); }
        }
        await AnswerAsync(samples, why, _sincePress);
    }

    /// <summary>One question, from the samples heard: Whisper's text, then Claude Code's answer, each shown on the panel. On the window's thread.
    /// <paramref name="trim"/>: the silence after his last word cut first (trim-trailing-silence) - false only in the check's read without it.</summary>
    internal async Task<AgentTurn> AnswerAsync(float[] samples, string endedBy, Stopwatch sincePress, bool askClaude = true, bool trim = true)
    {
        var audio = samples.Length / (double)AgentMic.SampleRate;
        var cut = 0.0;
        var whole = samples;
        if (trim)
        {
            (samples, cut) = SpeechEnd.TrimTrailingSilence(samples);
            // The fresh check's S2 (his pattern: the trim kept "...tier 1 flat." of a longer question).
            // CLAUDE-CHOICE(agent-untrimmed-when-mostly-cut): when the trim would cut more than it keeps, the question is read untrimmed instead (one
            // read, never two) | IMPLIES: a question shorter than the mic's 5.5 s silence wait (most short commands) is read with its silence -
            // about a second more per read (measured: 6.3 s read in 3.4-4.0 s trimmed, 11.5 s in 4.8-5.1 s untrimmed) - and a question whose words
            // the speech level missed is read whole; longer questions keep the trim's saving.
            if (cut > audio - cut)
            {
                Log.Detail($"Agent: the trim would cut {cut:0.0} s and keep {audio - cut:0.0} s - more cut than kept, so the {audio:0.0} s heard are read untrimmed");
                samples = whole;
                cut = 0;
                _lastReadAs = "untrimmed (the trim would have cut more than it kept)";
            }
            else if (cut > 0)
            {
                Log.Detail($"Agent: {cut:0.0} s of silence after the last word cut before the read ({audio:0.0} s heard, {audio - cut:0.0} s read)");
                _lastReadAs = "trimmed";
            }
            else _lastReadAs = "whole (nothing to trim)";
        }
        else _lastReadAs = "untrimmed (no trim asked)";
        _readingAudio = audio - cut;
        var ct = BeginQuestion();
        StartReadingTick();
        BeginTurn();
        TimeSpan? fetchTook = null;
        var transcribe = new Stopwatch();
        try
        {
            var model = AgentWhisper.Find(_e.Settings.Agent.WhisperModel);
            if (model is null)
            {
                Panel.ShowNote($"The speech model \"{_e.Settings.Agent.WhisperModel}\" is not one the app knows (small.en).", error: true);
                return Done(new("", "", [], "unknown speech model", audio, sincePress.Elapsed, default, default, null, endedBy));
            }
            var file = AgentWhisper.ModelFile(model);
            if (file is null)
            {
                StopReadingTick();
                _state = State.Fetching;
                ShowFetching("Fetching the speech model (first use only)...");
                var fetch = Stopwatch.StartNew();
                var shown = -1;
                file = await AgentWhisper.EnsureModelAsync(model, new Progress<(long Done, long Of)>(p =>
                {
                    var pct = (int)(p.Done * 100 / Math.Max(1, p.Of));
                    if (pct == shown) return;
                    shown = pct;
                    if (_state == State.Fetching) ShowFetching($"Fetching the speech model (first use only): {pct}% of {p.Of / 1_000_000} MB");
                }), ct);
                fetchTook = fetch.Elapsed;
            }
            StartReadingTick();
            var area = _test ? AreaForCheck : _whereAt is { IsCompletedSuccessfully: true } where ? where.Result : null;
            var prompt = AgentWhisper.Prompt(_e, area);
            if (_test) LastPromptForCheck = prompt;
            transcribe.Start();
            var heard = await Task.Run(() => _whisper.TranscribeAsync(file, samples, prompt, ct), ct);
            // T85 B (his first press of 12-07 12:04 his time: 5.0 s of 5.8 s cut, 0.8 s read, no words): the speech test that ends the mic and the trim's
            // (SpeechEnd, one absolute level) took his words for silence after a loud start.
            // CLAUDE-CHOICE(agent-untrimmed-retry): a trimmed read that gives no words is read once more untrimmed (all he said) before "Didn't catch
            // that" | IMPLIES: a question spoken under the speech level is still read, at the cost of a second read (seconds on a busy PC) only when the
            // first gave nothing; a press with nothing said reads twice before saying so.
            if (heard.Length == 0 && cut > 0)
            {
                Log.Info($"Agent: the trimmed read ({audio - cut:0.0} s) gave no words; the {audio:0.0} s heard are read untrimmed once.");
                _readingAudio = audio;
                heard = await Task.Run(() => _whisper.TranscribeAsync(file, whole, prompt, ct), ct);
                if (heard.Length > 0) cut = 0;
                _lastReadAs = "trimmed, then untrimmed (the trimmed read gave no words)";
            }
            transcribe.Stop();
            StopReadingTick();
            _state = State.Answering;
            var pressToText = sincePress.Elapsed;
            if (heard.Length == 0)
            {
                Panel.ShowNote("Didn't catch that.", error: false);
                return Done(new("", "", [], null, audio, pressToText, transcribe.Elapsed, default, fetchTook, endedBy) { TrimmedSeconds = cut });
            }
            Log.Detail($"Agent heard: {heard}");
            Panel.ShowHeard(heard);
            if (_pressedWhileBusy) Panel.ShowState(AnsweringLine());
            if (!askClaude) return Done(new(heard, "", [], null, audio, pressToText, transcribe.Elapsed, default, fetchTook, endedBy) { TrimmedSeconds = cut });
            var answered = await AskClaudeAsync(heard, ct);
            return Done(answered with
            {
                AudioSeconds = audio, PressToText = pressToText, Transcribe = transcribe.Elapsed, ModelFetch = fetchTook, EndedBy = endedBy, TrimmedSeconds = cut,
            });
        }
        catch (Exception ex) when (_cancelledBy is not null)
        {
            // T74: cancelled - the read, the fetch or Claude Code stopped (whatever the stopped work threw).
            var where = _state == State.Answering ? "answering" : "reading";
            return Done(Cancelled(where, ex) with { AudioSeconds = audio, PressToText = sincePress.Elapsed, Transcribe = transcribe.Elapsed, ModelFetch = fetchTook, EndedBy = endedBy });
        }
        catch (AgentWhisper.ReadTooLongException ex)
        {
            Log.Warn("Agent: " + ex.Message + ".");
            Panel.ShowNote(char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..] + ".", error: true);
            return Done(new("", "", [], ex.Message, audio, sincePress.Elapsed, default, default, fetchTook, endedBy));
        }
        catch (OperationCanceledException)
        {
            return Done(new("", "", [], "stopped", audio, sincePress.Elapsed, default, default, fetchTook, endedBy));
        }
        catch (Exception ex)
        {
            Log.Error("agent", "a question was not answered", ex);
            Panel.ShowNote("Something went wrong: " + ex.Message, error: true);
            return Done(new("", "", [], ex.Message, audio, sincePress.Elapsed, default, default, fetchTook, endedBy));
        }
    }

    /// <summary>A question begins (T74): its own cancel, under the app's stop; the panel's Cancel button shown.</summary>
    CancellationToken BeginQuestion()
    {
        lock (_cancelGate)
        {
            _turn?.Dispose();
            _turn = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _cancelledBy = null;
        }
        _cancellingShown = false;
        _tools.BeginQuestion(); // F2: this question's tools gated (agent-handover-no-repeat)
        Panel.SetBusy(true, CancelKeyName);
        return _turn.Token;
    }

    /// <summary>The panel's and the log's "Cancelled" (T74).</summary>
    AgentTurn Cancelled(string where, Exception stopped)
    {
        var words = where == "answering"
            ? "Claude Code was stopped. Anything it already did stays done."
            : "Stopped reading what you said: nothing was asked.";
        Log.Info($"Agent: cancelled ({_cancelledBy}) while {where} ({stopped.GetType().Name}); {words}");
        Panel.ShowCancelled(words);
        return new("", "", [], "cancelled", 0, default, default, default, null, "") { CancelledWhile = where };
    }

    /// <summary>
    /// Claude Code's answer to what he said (T69): the commands model first; when it hands the question over (hand_to_search_model), the same question
    /// again to the item-search model in the same conversation. Each answer's log line names its model. The panel shows the answer, or the problem.
    /// </summary>
    async Task<AgentTurn> AskClaudeAsync(string heard, CancellationToken ct)
    {
        var settings = _e.Settings.Agent;
        var took = Stopwatch.StartNew();
        // Round 17 TH3: a "restart" step is the start watchdog's (agent-start-watchdog-20s, ClaudeAgent): the panel says Claude Code was started again.
        void Step(AgentStep step) => _ui.BeginInvoke(() =>
        {
            if (step.Kind == "tool" && step.Text != ClaudeAgent.HandOffTool) Panel.ShowStep("Using " + step.Text + "...");
            else if (step.Kind == "restart") Panel.ShowStep(step.Text);
        });
        var first = AgentModel.Commands(settings);
        _tools.BeginTurn();
        var reply = await Task.Run(() => _claude.AskAsync(heard, _pipe.Name, settings, first, Step, withoutProxy: _test, ct), ct);
        LogAnswer(reply);
        string? handedBy = null;
        if (reply.Error is null && reply.Tools.Contains(ClaudeAgent.HandOffTool))
        {
            var search = AgentModel.ItemSearch(settings);
            handedBy = reply.Model;
            Log.Info($"Agent: {first} handed the question to {search} after {reply.Took.TotalSeconds:0.0} s.");
            Panel.ShowStep($"Handing your item search to {(search.Model.Length > 0 ? search.Model : "the item-search model")}...");
            var handed = HandOverQuestion(heard, _tools.RanThisTurn());
            _tools.BeginTurn();
            reply = await Task.Run(() => _claude.AskAsync(handed, _pipe.Name, settings, search, Step, withoutProxy: _test, ct), ct);
            LogAnswer(reply);
        }
        if (reply.Error is null) _claudeSignedIn = true;
        else if (reply.Error == ClaudeAgent.NotSignedInMessage) _claudeSignedIn = false;
        var tools = reply.Tools.Where(t => t != ClaudeAgent.HandOffTool).ToList();
        if (reply.Error is { } error) Panel.ShowNote(error, error: true);
        else Panel.ShowAnswer(reply.Text, tools);
        return new(heard, reply.Text, tools, reply.Error, 0, default, default, took.Elapsed, null, "") { Model = reply.Model, HandedBy = handedBy };
    }

    /// <summary>
    /// The question as the item-search model is asked it (F2, agent-handover-no-repeat): his words, and - when the commands model ran tools before handing
    /// over - what ran, each with a short answer, and that a search already run is not to be run again.
    /// </summary>
    internal static string HandOverQuestion(string heard, IReadOnlyList<(string Name, string Args, string Result, bool Error)> ran)
    {
        if (ran.Count == 0) return heard;
        static string Short(string t) => t.Length > 300 ? t[..300] + "..." : t;
        return heard + "\n\n(The app: before handing this question over, the quick model already ran " +
               string.Join("; ", ran.Select(r => $"{r.Name} {r.Args} -> {(r.Error ? "error: " : "")}{Short(r.Result)}")) +
               ". A search already run is not to be run again: use its answer.)";
    }

    /// <summary>Each answer's log line, naming its model and effort (T69, T75).</summary>
    static void LogAnswer(AgentReply r) =>
        Log.Detail($"Agent answered in {r.Took.TotalSeconds:0.0} s with {new AgentModel(r.Model, r.Effort, false)} ({string.Join(", ", r.Tools)}): " +
                   (r.Error is { } e ? "ERROR " + e : r.Text));

    /// <summary>
    /// A question typed on a page (the Loot filter's bar; Dillon 12-17 03:07 UTC: "I'd love to describe to you what I'm doing"), answered as a spoken one is
    /// after it was read; what the page shows goes with it, so "these" and "this one" mean something. Returns the answer, or why there is none.
    /// </summary>
    internal async Task<string> AskTypedAsync(string words, string onScreen)
    {
        if (_state != State.Idle) return AnsweringLine() + ".";
        var ct = BeginQuestion();
        _pressedWhileBusy = false;
        _state = State.Answering;
        Panel.ShowHeard(words);
        AgentTurn turn;
        try { turn = Done(await AskClaudeAsync(words + "\n\n(The app: he typed this on " + onScreen + ".)", ct)); }
        catch (Exception ex) when (_cancelledBy is not null) { turn = Done(Cancelled("answering", ex)); }
        catch (Exception ex)
        {
            Log.Error("agent", "a typed question was not answered", ex);
            Panel.ShowNote("Something went wrong: " + ex.Message, error: true);
            turn = Done(new(words, "", [], ex.Message, 0, default, default, default, null, ""));
        }
        return turn.Error ?? turn.Answer;
    }

    /// <summary>
    /// Claude's check runs only: a question as text, answered as a spoken one is after Whisper (the panel, the model split, the cancel) - with the check's
    /// stand-in claude only (its path set by the check).
    /// </summary>
    internal async Task<AgentTurn> AskTextForCheckAsync(string heard)
    {
        if (!_test) throw new InvalidOperationException("check runs only");
        var ct = BeginQuestion();
        BeginTurn();
        _state = State.Answering;
        Panel.ShowHeard(heard);
        try { return Done(await AskClaudeAsync(heard, ct)); }
        catch (Exception ex) when (_cancelledBy is not null) { return Done(Cancelled("answering", ex)); }
    }

    /// <summary>Claude's check: the speech model's load at the start (T71), as ApplySettings starts it when the hot mic key is set.</summary>
    internal Task? PreloadForCheck()
    {
        if (!_test) return null;
        _preload = null;
        return PreloadSpeechModel();
    }

    /// <summary>Claude's check: what a key-down does with the settings' talk and cancel keys (the hook's own test, Route) - no key is sent.</summary>
    internal string RouteForCheck(GameKeyEvent e) =>
        _test ? Route(e, HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out _), HotMicKey.Parse(_e.Settings.Agent.CancelKey, out _)) ?? "nothing" : "";

    /// <summary>Claude's check: the cancel key's press while a question runs, as the hook hands it to the window thread.</summary>
    internal void CancelForCheck() { if (_test) Cancel(HotMicKey.Parse(_e.Settings.Agent.CancelKey, out _)?.ToString() ?? "the cancel key"); }

    /// <summary>Claude's check (part H): the talk and cancel keys read from the settings as ApplySettings reads them in his app (a check run never puts
    /// the hook in), so HookKeyForCheck routes a key as his app does.</summary>
    internal void ReadKeysForCheck()
    {
        if (!_test) return;
        _key = HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out _);
        _cancelKey = HotMicKey.Parse(_e.Settings.Agent.CancelKey, out _);
    }

    /// <summary>Claude's check (part H): a key-down given to the hook's own handler (OnKeyDown) on the calling thread - a pool thread stands for the
    /// hook's raising thread (GameKeyboard raises KeyDown on a background thread). No key is sent anywhere.</summary>
    internal void HookKeyForCheck(GameKeyEvent e) { if (_test) OnKeyDown(e); }

    /// <summary>Claude's check (part H): the cancel key as the hook handed it before part H - to the window's thread only (BeginInvoke) - to measure
    /// the old route beside the new one in one run.</summary>
    internal void OldCancelRouteForCheck()
    {
        if (!_test) return;
        var asked = Volatile.Read(ref _asked);
        _ui.BeginInvoke(() => CancelOldRouteForCheck(asked));
    }

    void CancelOldRouteForCheck(int asked)
    {
        if (asked != _asked) return;
        // As Cancel did before part H: the question's cancel fired here, on the window's thread.
        if (_state is not (State.Fetching or State.Reading or State.Answering) || _turn is null) return;
        lock (_cancelGate)
        {
            if (_cancelledBy is not null) return;
            _cancelledBy = "Ctrl+F9 (the old route)";
        }
        _cancellingShown = true;
        Panel.ShowState("Cancelling...");
        EndWork(_turn);
    }

    /// <summary>Claude's check: the Claude Code kept open (if any) ended, so the next question starts one with the stand-in's new mode.</summary>
    internal void EndClaudeForCheck() { if (_test) _claude.EndKeptOpen("the check changed the stand-in's mode"); }

    /// <summary>Claude's check: the kept-open Claude Code's process id and whether it was started ahead (agent-start-low-priority), null when none.</summary>
    internal (int Pid, bool Prestarted)? KeptClaudeForCheck => _test ? _claude.KeptForCheck : null;

    AgentTurn Done(AgentTurn turn)
    {
        StopReadingTick();
        _state = State.Idle;
        lock (_cancelGate)
        {
            _cancelledBy = null;
            _turn?.Dispose();
            _turn = null;
            _asked++;
        }
        _cancellingShown = false;
        _tools.EndQuestion();
        Panel.SetBusy(false);
        KeepClaudeWarm("the last question ended its Claude Code");
        LastTurn = turn;
        return turn;
    }

    /// <summary>Claude's check: a key event through the same test the hook's keys go through (the setting's key, parsed as at Start).</summary>
    internal bool KeyMatchesForCheck(GameKeyEvent e) =>
        _test && HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out _) is { } key && key.Matches(e);

    /// <summary>Claude's check: the hot mic key pressed (as the hook's key-down hands it to the window thread) - to see the panel while a question is read.</summary>
    internal void PressForCheck()
    {
        // Only while fetching, reading or answering: a press when idle would open the mic, which a check never does (test-runs-no-hot-mic).
        if (_test && _state is State.Fetching or State.Reading or State.Answering) Press();
    }

    /// <summary>Claude's check: the panel's "Listening" as a press shows it.</summary>
    internal void ShowListeningForCheck()
    {
        if (!_test) return;
        _state = State.Listening;
        Panel.ShowListening(HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out _)?.ToString() ?? "the key");
    }
}
