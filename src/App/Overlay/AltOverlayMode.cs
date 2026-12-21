using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Overlay;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The Alt overlay (Dillon 12-06 09:30): "it takes a look at the item's eye level [item level] ... and then it determines like how good of a tier is
/// this, like is this like the best it could have dropped, like where is it? ... an icon that indicates if it's like a low roll, mid roll, or high roll
/// ... And then this UI would pop up when you press Alt. On the item."
/// On: GameKeyboard watches the keys (it never holds one back). Alt held alone for <see cref="AltHoldDelay"/> while Path of Exile 2 is the window in front
/// sends ONE Ctrl+C (GameCopy) while Alt stays held, so the game makes its advanced copy (Ctrl+Alt+C) of the item under the pointer - GGG's rule, one
/// read per key press by hand: it is never sent again while Alt stays held. The clipboard's change is waited for (<see cref="ClipboardWait"/>); an item
/// is checked (TierCheck) and the panel (AltOverlay) shows beside the pointer; anything else shows nothing. Letting go of Alt hides the panel.
/// The price check skips exactly the clipboard change the overlay's copy made (<see cref="IsOwnCopy"/>, by the clipboard's change count - OwnCopyGuard;
/// MainWindow.PriceCheck.cs's clipboard handler), so it costs no trade search; any later change is his and is priced.
/// Off: the hook is out, nothing is sent.
/// WHERE IT STOPPED (Dillon 12-07 01:35 UTC: "did we end up building the like hold alt for like the overlay inside a game? Because that also didn't work
/// when I tested it out."): every Alt press that shows nothing writes one DETAIL line to log.txt naming the step it stopped at (<see cref="Stopped"/>) -
/// never the clipboard's text, at most its length and whether it starts "Item Class:"; one line per press, never per key repeat.
/// THREADS: created, started and stopped on the app's window thread; the keys come on GameKeyboard's thread and are marshalled to it (BeginInvoke only,
/// so GameKeyboard.Stop never waits on a handler that waits on the window).
/// </summary>
public sealed class AltOverlayMode : IDisposable
{
    /// <summary>
    /// CLAUDE-CHOICE(alt-hold-delay): Alt held alone for 150 ms before the copy is sent | IMPLIES: a quick Alt tap, or Alt+Tab / Alt+F4 / Alt+Enter / any
    /// Alt+key whose key comes within the 150 ms, never copies (that key cancels it); Alt held longer over the game has already sent its one Ctrl+C (the
    /// game copies the item under the pointer), and a key pressed after that only hides the panel. The panel shows about 150 ms + the game's copy after
    /// Alt goes down.
    /// </summary>
    public static readonly TimeSpan AltHoldDelay = TimeSpan.FromMilliseconds(150);
    /// <summary>
    /// CLAUDE-CHOICE(clipboard-wait): the game's copy is waited for up to 400 ms (the clipboard's change count looked at every 15 ms) | IMPLIES: Alt over
    /// no item (the game copies nothing) gives up after 400 ms and shows nothing; a copy that lands later is not shown.
    /// </summary>
    public static readonly TimeSpan ClipboardWait = TimeSpan.FromMilliseconds(400);
    /// <summary>
    /// CLAUDE-CHOICE(own-copy-by-count): the price check skips the one clipboard change the overlay's copy made, told by the clipboard's change count
    /// (OwnCopyGuard), not a 1 s window on the clock | IMPLIES: the overlay's copy is never priced however long the window's thread was busy; his own
    /// Ctrl+Alt+C done Alt-first (Alt held, then Ctrl+C) is a later change and is priced, however soon it comes.
    /// </summary>
    public static OwnCopyGuard Guard { get; } = new();

    /// <summary>The exclusive-fullscreen warning: looked at at the switch-on and again for each new game process, said once per game process
    /// (CLAUDE-CHOICE(fullscreen-said-per-game), GameDisplay.cs).</summary>
    static readonly FullscreenNotice Fullscreen = new();

    readonly Dispatcher _ui;
    readonly Engine _e;
    readonly Outside _out;
    readonly bool _forCheck;
    readonly object _gate = new();
    GameKeyboard? _keys;
    AltOverlay? _panel;
    bool _altDown, _armed, _sendRefusedSaid, _watching;
    int _press; // goes up on every Alt press, Alt release and cancelling key: a copy in flight for an older press shows nothing
    int _altPress; // the number of the Alt press now held (or last held)
    readonly HashSet<int> _said = []; // presses whose one line is written (or that showed the panel)
    int _otherPresses; // Alt presses with another program in front since the last such line
    long _otherLineAt = long.MinValue;

    public AltOverlayMode(Dispatcher ui, Engine e) : this(ui, e, new Outside(), false) { }

    AltOverlayMode(Dispatcher ui, Engine e, Outside outside, bool forCheck)
    {
        _ui = ui;
        _e = e;
        _out = outside;
        _forCheck = forCheck;
    }

    /// <summary>
    /// The check's overlay: switched on without a hook (a keyboard object never started, no elevation watch), its panel made, everything it asks of
    /// Windows and the game answered by <paramref name="outside"/> - no clipboard, no keys, no game. Its keys are fed by <see cref="OnKeyDown"/> /
    /// <see cref="OnKeyUp"/>. Call on the window thread.
    /// </summary>
    internal static AltOverlayMode ForCheck(Dispatcher ui, Engine e, Outside outside) =>
        new(ui, e, outside, true) { _keys = new GameKeyboard(), _panel = new AltOverlay() };

    /// <summary>The panel (for the check).</summary>
    internal AltOverlay? PanelForCheck => _panel;

    /// <summary>
    /// What the overlay asks of Windows and the game, each one a stand-in in the check (AltOverlayCheck: no clipboard read, no key sent, no game).
    /// </summary>
    internal sealed class Outside
    {
        public Func<bool> GameInFront { get; init; } = GameWindow.GameInFront;
        public Func<IntPtr> FindGame { get; init; } = GameWindow.Find;
        public Func<IntPtr, bool> IsForeground { get; init; } = GameWindow.IsForeground;
        public Func<IntPtr> Foreground { get; init; } = GameWindow.Foreground;
        public Func<IntPtr, string> ProcessName { get; init; } = GameWindow.ProcessName;
        public Func<uint> ClipboardSequence { get; init; } = GameCopy.ClipboardSequence;
        public Func<bool> SendCtrlC { get; init; } = GameCopy.SendCtrlC;
        public Func<Task<string?>> ReadText { get; init; } = ReadClipboardAsync;
        public Func<IntPtr, Rect?> ClientRectPx { get; init; } = GameWindow.ClientRectPx;
        public Action<string> Detail { get; init; } = Log.Detail;
        /// <summary>The clock for the other-programs line's minute (Environment.TickCount64, ms).</summary>
        public Func<long> NowMs { get; init; } = static () => Environment.TickCount64;
    }

    public bool Running => _keys != null;

    /// <summary>Whether the clipboard change at this count is the overlay's own copy: the price check's clipboard handler skips it (the guard).</summary>
    public static bool IsOwnCopy(uint clipboardCount) => Guard.IsOwn(clipboardCount, Environment.TickCount64);

    /// <summary>Switches the overlay on: the key hook goes in. Does nothing when it is on.</summary>
    public void Start()
    {
        if (_keys != null) return;
        // The panel cannot be drawn over exclusive fullscreen: looked at now and again whenever a new game process is seen (a game started after the app).
        GameWindow.NewGameProcess += OnNewGameProcess;
        SayFullscreen(GameWindow.ProcessId(GameWindow.Find()));
        _panel ??= new AltOverlay();
        // The app's one keyboard hook, shared with campaign mode (GameKeyboard.Acquire, CLAUDE-CHOICE(one-shared-hook)).
        GameKeyboard keys;
        try { keys = GameKeyboard.Acquire(); }
        catch (Win32Exception ex)
        {
            GameWindow.NewGameProcess -= OnNewGameProcess;
            Log.Warn($"Alt overlay: Windows refused the keyboard hook ({ex.Message}); Alt over the game shows nothing.");
            return;
        }
        keys.KeyDownInHook += HisCopyKey;
        keys.KeyDown += OnKeyDown;
        keys.KeyUp += OnKeyUp;
        _keys = keys;
        // A game run as administrator keeps its keys from the hook (it still goes in): looked at without keys (GameElevationWatch), said once per game
        // process. Taken only with the hook, so a refused start leaves nothing to release.
        if (!_watching)
        {
            GameElevationWatch.Acquire(_ui);
            _watching = true;
        }
        Log.Info("Alt overlay on: Alt held over an item in Path of Exile 2 shows each line's tier against the best its item level allows.");
    }

    /// <summary>Switches the overlay off: the hook comes out, the panel closes. Never throws.</summary>
    public void Stop()
    {
        var keys = _keys;
        _keys = null;
        GameWindow.NewGameProcess -= OnNewGameProcess;
        lock (_gate)
        {
            _altDown = _armed = false;
            _press++;
        }
        if (_watching)
        {
            GameElevationWatch.Release();
            _watching = false;
        }
        if (keys != null)
        {
            keys.KeyDownInHook -= HisCopyKey;
            keys.KeyDown -= OnKeyDown;
            keys.KeyUp -= OnKeyUp;
            if (!_forCheck) GameKeyboard.Release();
        }
        if (_panel != null)
        {
            try { _panel.Close(); } catch (InvalidOperationException) { }
            _panel = null;
        }
        if (keys != null && !_forCheck) Log.Info("Alt overlay off.");
    }

    /// <summary>A new game process was seen (GameWindow.NewGameProcess, on the thread that looked): what was read about the game before it ran is looked
    /// at again - its display mode, and the copy key's refusal is said again for it.</summary>
    void OnNewGameProcess(uint pid)
    {
        SayFullscreen(pid);
        _ui.BeginInvoke(() => _sendRefusedSaid = false);
    }

    static void SayFullscreen(uint pid)
    {
        if (Fullscreen.Say(pid, GameDisplay.ExclusiveFullscreen))
            Log.Warn("Alt overlay: Path of Exile 2 is set to exclusive fullscreen, where nothing can be drawn over it - set the game's display mode to " +
                     $"windowed fullscreen to see the panel ({GameDisplay.ConfigFile}).");
    }

    // ---------- where a press stopped ----------

    /// <summary>
    /// The one line for an Alt press that shows nothing, naming where it stopped (log.txt, DETAIL). Only the first stop of a press is written - a later
    /// one for the same press, or one for a press that showed, says nothing. Never the clipboard's text.
    /// CLAUDE-CHOICE(stop-lines-every-press): every Alt press over the game that shows nothing writes its line - the game judged in front at the key,
    /// or a Path of Exile process in front that was not judged Path of Exile 2's - an Alt tap and Alt+Tab in the game included | IMPLIES: log.txt gets a
    /// DETAIL line for each such press, never what was typed; the window's status line never shows them. Presses with another program in front:
    /// <see cref="OtherProgram"/>.
    /// </summary>
    void Stopped(int press, string where)
    {
        if (!Say(press)) return;
        _out.Detail("Alt overlay: " + where);
    }

    /// <summary>Marks the press as said; false when it already was.</summary>
    bool Say(int press)
    {
        lock (_gate)
        {
            if (!_said.Add(press)) return false;
            if (_said.Count > 64) _said.RemoveWhere(p => p < press - 32);
            return true;
        }
    }

    /// <summary>
    /// An Alt press with a program in front that is not a Path of Exile process: counted, and said at most once a minute.
    /// CLAUDE-CHOICE(stop-lines-other-programs): Alt with another program in front writes at most one line a minute, naming that press's program and
    /// how many such presses came since the last such line | IMPLIES: Alt+Tab and Alt in his browser or Discord never fill log.txt (at most 60 lines an
    /// hour); a press over a window of the game's own process names is never folded in - it gets its line each time.
    /// </summary>
    void OtherProgram(int press, string program)
    {
        var now = _out.NowMs();
        int count;
        lock (_gate)
        {
            _otherPresses++;
            if (_otherLineAt != long.MinValue && now - _otherLineAt < 60_000)
            {
                _said.Add(press); // counted: this press says nothing more
                return;
            }
            count = _otherPresses;
            _otherPresses = 0;
            _otherLineAt = now;
        }
        Stopped(press, $"Alt held, but Path of Exile 2 was not the window in front (in front: {program}) - {count} such press(es) with another program " +
                       "in front since the last such line (said at most once a minute)");
    }

    /// <summary>The program in front, for a line: its process's name (read here, off the hook's thread).</summary>
    string InFront(IntPtr hwnd) => _out.ProcessName(hwnd);

    static string Held(ModifierKeys m) => string.Join(" and ",
        new[] { (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Windows, "the Windows key") }
            .Where(x => (m & x.Item1) != 0).Select(x => x.Item2));

    public void Dispose() => Stop();

    // ---------- the keys (GameKeyboard's thread) ----------

    static bool IsAlt(int vk) => vk is 0x12 or 0xA4 or 0xA5; // VK_MENU, VK_LMENU, VK_RMENU

    /// <summary>
    /// Inside the hook's callback (GameKeyboard.KeyDownInHook), before the key reaches the game: his own Ctrl+C typed on the keyboard (in the game or
    /// anywhere) ends the guard's waits at the clipboard's count of that moment, so the copy it makes is his whatever runs first - the price check's
    /// handler can never see that change before this is in. Keys sent by a program (the overlay's own Ctrl+C) are not his.
    /// </summary>
    internal static void HisCopyKey(GameKeyEvent e)
    {
        if (!e.Injected && e.VirtualKey == 0x43 && (e.Modifiers & ModifierKeys.Control) != 0) Guard.EndWait(e.ClipboardCount);
    }

    /// <summary>A key going down (GameKeyboard's raising thread; the check calls it directly).</summary>
    internal void OnKeyDown(GameKeyEvent e)
    {
        // Keys sent by a program (the overlay's own Ctrl+C among them) are not his presses.
        if (e.Injected) return;
        if (IsAlt(e.VirtualKey))
        {
            // Windows repeats a held key: one press is one copy at most (and one line at most).
            if (e.Repeat) return;
            int press, superseded = 0;
            var others = e.Modifiers & ~ModifierKeys.Alt;
            lock (_gate)
            {
                if (_armed) superseded = _altPress;
                _altDown = true;
                press = ++_press;
                _altPress = press;
                // Alt alone: no Ctrl, Shift or Windows key held with it (AltGr comes as Ctrl + Alt, so it never copies).
                _armed = e.GameInFront && others == ModifierKeys.None;
            }
            if (superseded != 0) Stopped(superseded, "the other Alt key went down within the hold, so no copy was sent for the first");
            if (!e.GameInFront)
            {
                var program = InFront(e.Foreground);
                if (GameWindow.ProcessNames.Contains(program, StringComparer.OrdinalIgnoreCase))
                    Stopped(press, $"Alt held, but Path of Exile 2 was not the window in front (in front: {program} - a Path of Exile process, but its " +
                                   "window was not judged Path of Exile 2's)");
                else OtherProgram(press, program);
                return;
            }
            if (others != ModifierKeys.None)
            {
                Stopped(press, $"Alt held, but {Held(others)} was held with it (only Alt alone copies; AltGr comes as Ctrl and Alt)");
                return;
            }
            _ = ArmAsync(press);
            return;
        }
        // CLAUDE-CHOICE(held-keys-repeat): a key held from before Alt (a movement key) repeating is not a new press and cancels nothing; a new press of any
        // other key while Alt is down cancels a copy not yet sent and hides the panel | IMPLIES: Alt+Tab, Alt+F4, Alt+Enter and any Alt+key copy nothing
        // when the key comes within AltHoldDelay (150 ms) of Alt; later, the overlay's one copy has already been sent and the key only hides the panel;
        // walking with a key held does not stop the overlay.
        if (e.Repeat) return;
        var cancelled = 0;
        lock (_gate)
        {
            if (!_altDown) return;
            if (_armed) cancelled = _altPress;
            _armed = false;
            _press++;
        }
        if (cancelled != 0)
            Stopped(cancelled, $"another key ({e.Key}) went down within {AltHoldDelay.TotalMilliseconds:0} ms of Alt, so no copy was sent (Alt+Tab, Alt+F4 and the like)");
        _ui.BeginInvoke(HidePanel);
    }

    /// <summary>A key going up (GameKeyboard's raising thread; the check calls it directly).</summary>
    internal void OnKeyUp(GameKeyEvent e)
    {
        if (e.Injected || !IsAlt(e.VirtualKey)) return;
        var tapped = 0;
        lock (_gate)
        {
            if (_armed) tapped = _altPress;
            _altDown = _armed = false;
            _press++;
        }
        if (tapped != 0) Stopped(tapped, $"Alt was let go within {AltHoldDelay.TotalMilliseconds:0} ms (a tap), so no copy was sent");
        _ui.BeginInvoke(HidePanel);
    }

    async Task ArmAsync(int press)
    {
        await Task.Delay(AltHoldDelay).ConfigureAwait(false);
        lock (_gate)
        {
            // Let go, another key or the overlay switched off within the hold: its line was written there (or the overlay is off).
            if (press != _press || !_armed || !_altDown) return;
            _armed = false; // one copy per press
        }
        if (!_out.GameInFront())
        {
            Stopped(press, $"Path of Exile 2 was no longer the window in front {AltHoldDelay.TotalMilliseconds:0} ms after Alt (in front: {InFront(_out.Foreground())})");
            return;
        }
        _ = _ui.BeginInvoke(async () =>
        {
            try { await CopyAndShowAsync(press); }
            catch (Exception ex)
            {
                Log.Error("Alt overlay", "the item was not read or shown", ex);
                Stopped(press, $"the item was not read or shown - an error ({ex.GetType().Name}), in errors.jsonl");
            }
        });
    }

    bool StillHeld(int press)
    {
        lock (_gate) return press == _press && _altDown;
    }

    // T166: the panel fades out as it goes (AltOverlay.HideFaded; at once in Performance mode).
    void HidePanel() => _panel?.HideFaded();

    // ---------- the copy and the panel (the window's thread) ----------

    async Task CopyAndShowAsync(int press)
    {
        if (_keys is null || _panel is null)
        {
            Stopped(press, "the overlay was switched off before the copy was sent");
            return;
        }
        if (!StillHeld(press))
        {
            Stopped(press, "Alt was let go (or another key went down) before the copy was sent");
            return;
        }
        var game = _out.FindGame();
        if (game == IntPtr.Zero)
        {
            Stopped(press, "Path of Exile 2's window was not found when the copy was to be sent");
            return;
        }
        if (!_out.IsForeground(game))
        {
            Stopped(press, $"Path of Exile 2 was no longer the window in front when the copy was to be sent (in front: {InFront(_out.Foreground())})");
            return;
        }

        var before = _out.ClipboardSequence();
        // CLAUDE-CHOICE(clipboard-kept-as-copied): the game's copy stays on the clipboard; what was there before is not put back | IMPLIES: after Alt over
        // an item, a paste pastes that item's text (as after his own Ctrl+C); putting the old text back would be a second clipboard write each time.
        var copy = Guard.Mark(before, Environment.TickCount64);
        if (!_out.SendCtrlC())
        {
            var error = Marshal.GetLastWin32Error();
            Guard.Drop(copy); // nothing was sent: the next change is not the overlay's
            if (!_sendRefusedSaid)
            {
                _sendRefusedSaid = true;
                Log.Warn($"Alt overlay: Windows did not take the copy key (SendInput, error {error}) - is Path of Exile 2 running as " +
                         "administrator and this app not? Then the overlay cannot copy the item.");
            }
            Stopped(press, $"Windows did not take the copy key (SendInput, error {error})");
            return;
        }
        var waited = Stopwatch.StartNew();
        while (_out.ClipboardSequence() == before && waited.Elapsed < ClipboardWait) await Task.Delay(15);
        var landed = _out.ClipboardSequence();
        if (landed == before)
        {
            // Nothing copied: no item under the pointer (a game run as administrator never gets this far - its keys never reach the hook; that is
            // GameElevationWatch's). The guard keeps waiting for a late copy (OwnCopyGuard.WaitFor).
            Stopped(press, $"no copy came from the game within {ClipboardWait.TotalMilliseconds:0} ms (the clipboard did not change) - no item under the pointer?");
            return;
        }
        Guard.Settle(copy, landed);
        // Alt let go / another key pressed meanwhile: nothing shows.
        if (!StillHeld(press))
        {
            Stopped(press, "Alt was let go (or another key went down) before the game's copy was read");
            return;
        }

        var text = await _out.ReadText();
        Guard.Settle(copy, _out.ClipboardSequence()); // the game's copy is whole once its text is read: every count up to here is the overlay's
        if (text is null)
        {
            Stopped(press, "the clipboard held no text after the game's copy");
            return;
        }
        if (CopiedItemParser.Parse(text) is not { } copied)
        {
            // Never the text itself (it can be anything of his): its length and whether it starts as the game's item copy does.
            var itemClass = text.TrimStart().StartsWith("Item Class:", StringComparison.Ordinal);
            Stopped(press, $"the copy was not an item ({text.Length} characters, {(itemClass ? "starting" : "not starting")} \"Item Class:\")");
            return;
        }
        var result = TierCheck.Check(copied, _e);
        if (_panel is null)
        {
            Stopped(press, "the overlay was switched off before the panel showed");
            return;
        }
        if (!StillHeld(press))
        {
            Stopped(press, "Alt was let go (or another key went down) before the panel showed");
            return;
        }
        if (_out.ClientRectPx(game) is not { } px)
        {
            Stopped(press, "the panel could not be placed (the game's window has no area - minimised or gone)");
            return;
        }
        if (GameWindow.ToDips(px, _panel) is not { } area)
        {
            Stopped(press, "the panel could not be placed (the panel's window has no screen yet)");
            return;
        }
        var pointer = GameWindow.CursorPx() is { } c && GameWindow.ToDips(new Rect(c, c), _panel) is { } at
            ? at.TopLeft
            : new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
        _panel.ShowItem(result, copied.Rarity);
        _panel.ShowBeside(area, pointer);
        Say(press); // it showed: no stop line for it
        _out.Detail($"Alt overlay: {(copied.Name.Length > 0 ? copied.Name + ", " : "")}{result.BaseType}, item level {result.ItemLevel}: " +
                    $"{result.Mods.Count(m => m.Status == TierStatus.Judged)} of {result.Mods.Count} lines judged, {waited.ElapsedMilliseconds} ms for the game's copy");
    }

    /// <summary>The clipboard's text (null when it holds none); another program holding the clipboard for a moment is tried again twice.</summary>
    static async Task<string?> ReadClipboardAsync()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return global::System.Windows.Clipboard.ContainsText() ? global::System.Windows.Clipboard.GetText() : null;
            }
            catch (COMException) { await Task.Delay(30); }
        }
        return null;
    }
}
