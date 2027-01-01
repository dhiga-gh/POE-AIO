using System.ComponentModel;
using System.Runtime.InteropServices;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Crafting;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The chaos roller's hands in the game (round 136): the real mouse and keys. Dillon 12-29 ~16:10 UTC: "Ideally, the app is doing the pressing on the chaos
/// orbs." Earlier (12-05): "I guess I don't super care if we're breaking GGG's rules around these macros. So, like, they're so softly enforced, I don't
/// think it matters, especially for something this light."
/// What it does, only while Path of Exile 2 is the window in front: asks him to point at his Chaos Orb stack and at the item (a Space press over each,
/// held back from the game); then the orb picked up once (the mouse to the stack, a right click), Shift put down and held for the whole run (round 143),
/// and each orb a left click on the item, so the orb stays on the cursor and the mouse stays on the item; and the item's copy - Ctrl+Alt+C
/// sent whole through SendInput, marked as the app's own copy (AltOverlayMode.Guard, as the Alt overlay's and the agent's are), so no copy of it opens
/// a price check or a trade search; the clipboard read on this thread.
/// HIS STOP: a low-level mouse hook (WH_MOUSE_LL) and a keyboard hook (WH_KEYBOARD_LL) of its own, on a thread of their own, in only while the roller runs:
/// while it rolls, any mouse move, click or wheel of his and any key of his (not sent by a program: LLMHF_INJECTED / LLKHF_INJECTED) stops it at once -
/// every input it sends asks first. No key or mouse button is ever left down: each one put down is let go in a finally, after any stop or exception.
/// CLAUDE-CHOICE(roller-own-hooks): the roller's hooks are its own, not GameKeyboard's shared one | IMPLIES: GameKeyboard's one list of keys to hold back
/// (the agent's hot mic and cancel keys) is never touched; for the roller's few minutes Windows runs one more keyboard hook and a mouse hook, both only
/// answering - each event a few comparisons, nothing written.
/// THREADS: Start, WaitForSpace, UseOrb, Copy and Wait on the roller's own thread (never the window's); the hooks on theirs; Stop from any thread.
/// BY HAND (round 148, IHandRollerHands, made with byHand): Dillon 12-31 23:50 UTC: "Could you build out a feature in for chaos spamming where I want to do
/// it manually, but what you do is that you control a shift button. So when I actually hit the mod, you basically unselect shift so that I can't click it
/// anymore." He picks the orb up and clicks the item himself; the app sends only Shift (held) and the copies, never a click or a mouse move. After each
/// of his left clicks on the game the app reads the item; his clicks and mouse moves over the game while it reads are held back, so no second orb lands
/// on a roll not yet read; on a hit Shift is let go first, then his left clicks over the game stay held back (WaitForHandHit).
/// </summary>
sealed class ChaosRollerHands : IRollerHands, IHandRollerHands, IDisposable
{
    /// <summary>What the hooks do with his input at this moment.</summary>
    enum Mode { Off, AskSpace, Rolling, ShowingHit, HandRolling, HandHit }

    /// <summary>
    /// CLAUDE-CHOICE(hand-idle-2min): by hand, a run with no click of his for 2 minutes ends, Shift let go | IMPLIES: Shift is never left held by a roller
    /// he walked away from.
    /// CLAUDE-CHOICE(hand-pointer-held-while-reading): while the app reads the roll after his click, his mouse moves over the game are held back too (the
    /// pointer stays on the item, so the copy is the item's), at most 5 s a click | IMPLIES: the pointer stands still about 0.4 s after each click; a
    /// read that takes longer lets it move again after 5 s (his clicks stay held back until the read ends or a key stops the run).
    /// </summary>
    const int HandIdleMs = 120_000, HandPointerHeldMs = 5000;

    /// <summary>
    /// CLAUDE-CHOICE(roller-input-waits): 60 ms between a mouse move and a click and between the clicks; a button held 30 ms; 15 ms between the copy's keys;
    /// the copy looked for up to 1 s | IMPLIES: one orb's moves and clicks take about a quarter of a second, with ChaosTimings' 250 ms after it about
    /// 0.6 s an orb, 50 orbs in about half a minute; a game frame (about 16 ms at 60 frames a second) sees every press and release.
    /// </summary>
    const int MoveGapMs = 60, ButtonHoldMs = 30, KeyGapMs = 15, CopyWaitMs = 1000;

    /// <summary>
    /// CLAUDE-CHOICE(roller-his-move-6px): a mouse move of his counts as his stop when it puts the pointer more than 6 dots from where the roller last put
    /// it (or from where his hand rested when it began) | IMPLIES: a hand resting on the mouse that twitches a dot or two does not stop it; a move of a
    /// finger's width does, before the next input.
    /// </summary>
    const int HisMoveDots = 6;

    const string NotTaken = "Windows did not take the mouse click (another program blocked it, or the game runs as administrator)";

    readonly IntPtr _game;
    readonly bool _byHand;
    // By hand: his click on the game passed and its roll not yet read (set by the hooks at his button's release, cleared by ClickRead), and since when.
    volatile bool _reading;
    long _readingSince;
    readonly ManualResetEventSlim _click = new(false);
    // The hooks' thread only (by hand): his left button's down was held back, so its up is too; or it was passed over the game.
    bool _leftHeld, _leftPassed;
    readonly ManualResetEventSlim _stopped = new(false);
    readonly ManualResetEventSlim _space = new(false);
    readonly ManualResetEventSlim _dismissed = new(false);
    volatile Mode _mode = Mode.Off;
    volatile bool _stop, _escape;
    volatile string? _stopWhy;
    int _anchorX, _anchorY, _spaceX, _spaceY;
    // The hooks' thread only: the keys whose key-down was held back, so their key-up is too.
    readonly HashSet<uint> _keptDown = [];
    // The roller's thread only: the buttons and keys it has put down and not yet let go.
    readonly HashSet<uint> _buttonsDown = [];
    readonly List<ushort> _keysDown = [];
    // The roller's thread only: Shift put down by the roller and held across the orbs and copies (round 143), let go at the run's end or his stop.
    bool _shiftDown, _saidHisShift;
    // The roller's thread only (round 149): Alt put down by the roller after the orb's pickup and held across the clicks and copies, so the game shows the
    // item's tiers; let go before each pickup, before the orb is put back, at the run's end and at his stop.
    bool _altDown;
    readonly object _inputGate = new();
    Thread? _hookThread;
    uint _hookThreadId;
    HookProc? _keyProc, _mouseProc; // held so the delegates Windows calls are never collected

    public (int X, int Y) Orb { get; set; }
    public (int X, int Y) Item { get; set; }

    /// <summary>A Chaos Orb is on the cursor: the right click on the stack was sent and the orb not put back since (Shift is held through the run, which keeps
    /// it there).</summary>
    public bool OrbOnCursor { get; private set; }

    /// <summary>The stack ran dry with Shift held: the game took the last orb off the cursor itself.</summary>
    public void OrbsUsedUp() => OrbOnCursor = false;

    /// <summary>
    /// The run went over to round 140's way - each orb picked up from the stack and clicked on the item without Shift - and why (null while Shift is held).
    /// CLAUDE-CHOICE(roller-each-orb-fallback): CHANGED round 144 - a copy that did not come with Shift held, or an orb with Shift held that left the item
    /// unchanged, lets Shift go for that one orb only: the next orb is picked up again and Shift held again; only the third such miss in a run sends the
    /// rest of it to round 140's way (his runs at 10:49 and 10:56: 37 and 47 orbs, both a HIT) | IMPLIES: one missed copy no longer ends the Shift
    /// clicking (his 12:06 and 12:07 runs: Shift held for 2 and 6 rolls, then round 140's way for the rest); a game that never takes Shift costs three
    /// orbs' extra waits, then runs as round 140 did. Round 143 sent the whole rest of the run to round 140's way at the first miss.
    /// </summary>
    public string? EachOrbWhy { get; private set; }

    /// <summary>This run's copies that came only at a second or third press with Shift held, and its orbs for which Shift was let go (a miss).</summary>
    public int CopyPressedAgain { get; private set; }
    public int ShiftMisses { get; private set; }

    const int ShiftMissesAllowed = 3;

    /// <summary>
    /// CLAUDE-CHOICE(roller-copy-again): with Shift held, a copy that has not come 500 ms after its press is pressed again, Shift still down - three presses
    /// in all - before the miss lets Shift go | IMPLIES: a copy the game drops now and then (HYPOTHESIS: the game, or another program holding the
    /// clipboard, missed the press - his 12:06 and 12:07 runs each lost one after 2 and 6 good ones) costs about half a second, not the Shift clicking; a
    /// late copy of an earlier press is still the roller's own (each press is marked).
    /// </summary>
    const int ShiftCopyPresses = 3, ShiftCopyWaitMs = 500;

    /// <summary>Shift let go for this orb (the orb goes with it): the next orb is picked up again with Shift held - or, at the third miss in a run, every
    /// orb from here is round 140's way.</summary>
    void ShiftMiss(string why)
    {
        ShiftMisses++;
        LetGoOfShift();
        OrbOnCursor = false;
        if (ShiftMisses >= ShiftMissesAllowed)
        {
            EachOrbWhy = $"{why}, {ShiftMisses} times this run";
            Log.Info($"Chaos roller: {EachOrbWhy} - each orb is picked up from the stack from here (Shift let go).");
        }
        else Log.Info($"Chaos roller: {why} - Shift let go for this orb; the next orb is picked up again with Shift held (miss {ShiftMisses} of {ShiftMissesAllowed}).");
    }

    /// <summary>The hands for the game's window; byHand: he clicks the orbs himself, the app holds Shift (IHandRollerHands).</summary>
    public ChaosRollerHands(IntPtr game, bool byHand = false) => (_game, _byHand) = (game, byHand);

    public bool StopAsked => _stop;

    /// <summary>Why it was stopped ("you moved the mouse", "you pressed a key" ...), or null.</summary>
    public string? StopWhy => _stopWhy;

    /// <summary>Stops it (any thread): no more input from the roller; its waits end at once.</summary>
    public void Stop(string why)
    {
        if (_stop) return;
        _stopWhy = why;
        _stop = true;
        _stopped.Set();
        _space.Set();
        _click.Set();
    }

    /// <summary>The hooks in, on their own thread. Throws Win32Exception when Windows refuses one.</summary>
    public void Start()
    {
        var ready = new ManualResetEventSlim();
        Exception? failed = null;
        var thread = new Thread(() => RunHooks(ready, e => failed = e)) { IsBackground = true, Name = "Chaos roller hooks" };
        _hookThread = thread;
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
        if (failed is not null)
        {
            _hookThread = null;
            throw failed;
        }
    }

    /// <summary>
    /// Waits for his Space over the game (held back from it) and gives where the pointer was; null when he pressed Esc (escape true), it was stopped, or
    /// no Space came in time.
    /// CLAUDE-CHOICE(roller-ask-2min): each Space is waited for up to 2 minutes | IMPLIES: a roller left asking ends on its own, its hooks out.
    /// </summary>
    public (int X, int Y)? WaitForSpace(out bool escape)
    {
        escape = false;
        if (_stop) return null;
        _space.Reset();
        _escape = false;
        _mode = Mode.AskSpace;
        var came = !_stop && _space.Wait(TimeSpan.FromMinutes(2));
        _mode = Mode.Off;
        escape = _escape;
        if (!came || _stop || _escape) return null;
        return (Volatile.Read(ref _spaceX), Volatile.Read(ref _spaceY));
    }

    /// <summary>His hand still (the pointer unmoved 300 ms, at most 3 s), then his moves and keys stop it from here on.</summary>
    public void BeginRolling()
    {
        GetCursorPos(out var hand);
        for (int still = 0, waited = 0; still < 300 && waited < 3000 && !_stop; waited += 25)
        {
            Thread.Sleep(25);
            GetCursorPos(out var now);
            still = now.X == hand.X && now.Y == hand.Y ? still + 25 : 0;
            hand = now;
        }
        SetAnchor(hand.X, hand.Y);
        _mode = Mode.Rolling;
    }

    /// <summary>
    /// The HIT panel's wait: until his next key or click anywhere (passed on as it is), or it was stopped.
    /// CLAUDE-CHOICE(roller-hit-dismiss): the red STOP panel stays until his next key press or mouse click, anywhere - the key or click still reaches the game
    /// or the program it was meant for; moving the mouse alone does not end it | IMPLIES: the hooks stay in until then.
    /// </summary>
    public void WaitForDismiss()
    {
        _dismissed.Reset();
        _mode = Mode.ShowingHit;
        WaitHandle.WaitAny([_dismissed.WaitHandle, _stopped.WaitHandle]);
        _mode = Mode.Off;
    }

    public bool InFront => GameWindow.IsForeground(_game);

    // ---------- IHandRollerHands (by hand, round 148) ----------

    /// <summary>After his Space over the item: his clicks and keys are watched from here; his clicks over the game are held back until Shift is held
    /// (HoldShift), so no orb lands before the item's start is read.</summary>
    public void BeginByHand()
    {
        Volatile.Write(ref _readingSince, Environment.TickCount64);
        _reading = true;
        _click.Reset();
        _mode = Mode.HandRolling;
    }

    /// <summary>Shift put down and held; his next click on the game is passed and read.</summary>
    public bool HoldShift(out string? problem)
    {
        if (!Ready(out problem)) return false;
        if (!PressShift())
        {
            if (!_stop) problem = "Windows did not take the Shift key (another program blocked it, or the game runs as administrator)";
            return false;
        }
        _reading = false;
        return true;
    }

    /// <summary>Waits for his next left click on the game (passed to it; the hooks then hold his next clicks back until ClickRead). False at his stop (why
    /// null), when the game leaves the front, or after 2 minutes with no click.</summary>
    public bool WaitForClick(out string? why)
    {
        why = null;
        var since = Environment.TickCount64;
        while (!_stop)
        {
            if (!InFront)
            {
                why = "Path of Exile 2 was no longer the window in front";
                return false;
            }
            if (_click.Wait(250))
            {
                _click.Reset();
                return !_stop;
            }
            if (Environment.TickCount64 - since >= HandIdleMs)
            {
                why = "no click for 2 minutes";
                return false;
            }
        }
        return false;
    }

    /// <summary>The last click's roll is read: his next click reaches the game.</summary>
    public void ClickRead() => _reading = false;

    /// <summary>
    /// By hand, after a hit (Shift let go already): his left clicks over the game are held back until he right-clicks or presses a key (both reach the
    /// game), or the roller is stopped.
    /// CLAUDE-CHOICE(hand-hit-holds-clicks): after a hit his left clicks on the game are held back - with no time limit - until his right click or a key
    /// press | IMPLIES: with Shift let go a Chaos Orb may still be on the cursor (HYPOTHESIS: letting go of Shift does not drop it), and one more left
    /// click would use it on the item and roll the hit away; his right click (the game's way to put the orb back) or any key ends the hold; clicks in
    /// other windows are never held.
    /// </summary>
    public void WaitForHandHit()
    {
        _dismissed.Reset();
        _mode = Mode.HandHit;
        WaitHandle.WaitAny([_dismissed.WaitHandle, _stopped.WaitHandle]);
        _mode = Mode.Off;
    }

    // ---------- IRollerHands ----------

    /// <summary>
    /// One orb on the item. The first orb of a run: the mouse to the stack and a right click (the orb on the cursor), Shift down, then to the item. Every
    /// orb: a left click on the item, Shift still down - so the orb stays on the cursor and the next orb is the item clicked again.
    /// Dillon 12-30 17:57 UTC: "With the chaos spamming, it probably makes more sense to just hold shift sort of thing, and then you do the clicking. That
    /// way you can like, you don't have to go back and forth, clicking one, clicking the other, clicking one, clicking the other. You can just like hold
    /// shift and just keep clicking." And 18:53 UTC, after round 141 let Shift go between the clicks: "You're shift clicking, just hold shift. And then
    /// click."
    /// CLAUDE-CHOICE(roller-shift-held-run): Shift goes down once, after the orb is picked up, and stays down through every click and every copy (the copy is
    /// then Ctrl+Alt+C with Shift held) until the run ends, his stop, or the fallback (EachOrbWhy) | IMPLIES: one right click a run, the mouse stays on the
    /// item, about 0.35 s an orb; HYPOTHESIS (not yet seen in his game): the game copies the item with Shift held - if it does not, the first copy after the
    /// first orb waits 1 s and the run goes over to round 140's way. SUPERSEDES roller-shift-held (round 141: Shift up between the clicks - his run at 11:49
    /// showed the second click did nothing).
    /// </summary>
    public bool UseOrb(out string? problem)
    {
        problem = null;
        try
        {
            if (!Ready(out problem)) return false;
            if (!OrbOnCursor)
            {
                LetGoOfShift(); // the stack is right-clicked without Shift (a Shift click on it is the game's "unstack")
                LetGoOfAlt(); // and without Alt (round 149)
                if ((GetAsyncKeyState(VkShift) & 0x8000) != 0)
                {
                    // His own Shift held at the pickup (his 11:52 run: the orb's click did nothing): let go for the game, once, before the right click.
                    lock (_inputGate) if (!_stop) Send(Key(VkShift, true));
                    if (!_saidHisShift) Log.Info("Chaos roller: Shift was held (not by the app) at the orb's pickup - let go for it; the app holds Shift itself.");
                    _saidHisShift = true;
                }
                MoveTo(Orb);
                if (!Pause(MoveGapMs, out problem)) return false;
                var right = Click(RightDown, RightUp);
                if (right > 0) OrbOnCursor = true;
                if (right == 0 && !_stop) problem = NotTaken;
                if (right < 2 || !Pause(MoveGapMs, out problem)) return false;
                if (EachOrbWhy is null)
                {
                    if (!PressShift())
                    {
                        if (!_stop) problem = "Windows did not take the Shift key (another program blocked it, or the game runs as administrator)";
                        return false;
                    }
                    if (!Pause(KeyGapMs, out problem)) return false;
                }
                if (!PressAlt())
                {
                    if (!_stop) problem = "Windows did not take the Alt key (another program blocked it, or the game runs as administrator)";
                    return false;
                }
                if (!Pause(KeyGapMs, out problem)) return false;
            }
            if (!GetCursorPos(out var p) || Math.Abs(p.X - Item.X) > 2 || Math.Abs(p.Y - Item.Y) > 2)
            {
                MoveTo(Item);
                if (!Pause(MoveGapMs, out problem)) return false;
            }
            var left = Click(LeftDown, LeftUp);
            if (left == 0 && !_stop) problem = NotTaken;
            if (left > 0 && !_shiftDown) OrbOnCursor = false; // round 140's way: the click without Shift used the orb up
            return left == 2;
        }
        finally { ReleaseAll(shiftToo: _stop); } // Shift stays down for the next orb, let go at once after his stop
    }

    /// <summary>
    /// An orb with Shift held left the item unchanged: the orb was likely no longer on the cursor. Shift let go, the orb picked up again (a miss, see
    /// ShiftMiss); false when the run already picks each orb up (the loop then ends the run as unchanged).
    /// </summary>
    public bool TakeOrbAgain()
    {
        if (EachOrbWhy is not null) return false;
        ShiftMiss("an orb clicked with Shift held left the item unchanged");
        return true;
    }

    /// <summary>The run's end (any end, his stop too): Shift and Alt let go, if the roller holds them - letting go is the one input sent after his stop.</summary>
    public void EndRun()
    {
        try
        {
            LetGoOfShift();
            LetGoOfAlt();
        }
        catch (Exception ex) { Log.Error("ChaosRoller", "Shift or Alt was not let go", ex); }
    }

    /// <summary>
    /// The orb off the cursor at the end of a run the roller ended itself (a hit, the limit, an item that stopped changing): Shift let go, then a right click
    /// where the item is. False when it was not sent (his stop, or the game not in front): the orb is then still on the cursor.
    /// CLAUDE-CHOICE(roller-orb-put-back): the app right-clicks once over the item to put the orb back, never after his own stop | IMPLIES: his next left
    /// click on the item does not use one more orb (and roll a hit away); HYPOTHESIS (not yet seen in his game): a right click with a currency on the
    /// cursor puts it back, as in the game's own help ("Right click this item then left click ..."), and a right click on a rare item does nothing else
    /// (his 11:49 runs: the item stayed where it was).
    /// </summary>
    public bool PutOrbBack(out string? problem)
    {
        problem = null;
        try
        {
            LetGoOfShift();
            LetGoOfAlt();
            if (!OrbOnCursor) return true;
            if (!Pause(KeyGapMs * 2, out problem)) return false;
            if (!GetCursorPos(out var p) || Math.Abs(p.X - Item.X) > 2 || Math.Abs(p.Y - Item.Y) > 2)
            {
                MoveTo(Item);
                if (!Pause(MoveGapMs, out problem)) return false;
            }
            var right = Click(RightDown, RightUp);
            if (right == 2) OrbOnCursor = false;
            else if (right == 0 && !_stop) problem = NotTaken;
            return right == 2;
        }
        finally { ReleaseAll(); }
    }

    /// <summary>The item's copy (Ctrl+Alt+C with the pointer over it). By hand: the copy of what is under his pointer, where it is - the app never moves
    /// his mouse.</summary>
    public string? Copy(out string? problem) => CopyCore(_byHand ? null : Item, out problem);

    /// <summary>The copy of whatever is under the given place: the mouse put there when it is not, then Ctrl+Alt+C, marked as the app's own copy.</summary>
    public string? CopyAt((int X, int Y) at, out string? problem) => CopyCore(at, out problem);

    /// <summary>The copy: at a place (the mouse put there when it is not), or under the pointer where it is (at null, by hand). By hand a copy that did
    /// not come with Shift held is no copy (null): Shift stays down, the loop does not count the click.</summary>
    string? CopyCore((int X, int Y)? place, out string? problem)
    {
        problem = null;
        try
        {
            if (!Ready(out problem)) return null;
            if (place is { } at && (!GetCursorPos(out var p) || Math.Abs(p.X - at.X) > 2 || Math.Abs(p.Y - at.Y) > 2))
            {
                MoveTo(at);
                if (!Pause(MoveGapMs, out problem)) return null;
            }
            var before = GameCopy.ClipboardSequence();
            var held = _shiftDown;
            var copy = 0;
            var landed = before;
            for (var press = 1; press <= (held ? ShiftCopyPresses : 1); press++)
            {
                // Each press marked as the roller's own: a late copy of an earlier press is still the roller's, never a price check.
                copy = AltOverlayMode.Guard.Mark(before, Environment.TickCount64);
                if (!SendCopyKeys())
                {
                    AltOverlayMode.Guard.Drop(copy); // nothing (or not the whole press) was sent: the next change is not the roller's
                    if (!_stop) problem = "Windows did not take the copy keys (another program blocked them, or the game runs as administrator)";
                    return null;
                }
                var wait = held ? ShiftCopyWaitMs : CopyWaitMs;
                for (var waited = 0; GameCopy.ClipboardSequence() == before && waited < wait; waited += 15) Thread.Sleep(15);
                landed = GameCopy.ClipboardSequence();
                if (landed != before)
                {
                    if (press > 1) CopyPressedAgain++;
                    break;
                }
                if (!Ready(out problem)) return null;
            }
            if (landed == before && held && _shiftDown && !_stop && place is { } again)
            {
                // No copy at three presses with Shift held: Shift let go for this orb (the orb goes with it), the copy asked again without it.
                ShiftMiss($"the game made no copy with Shift held ({ShiftCopyPresses} presses)");
                if (!Pause(MoveGapMs, out problem)) return null;
                return CopyCore(again, out problem);
            }
            if (landed == before) return null; // no copy: the guard keeps waiting for a late one (OwnCopyGuard.WaitFor)
            AltOverlayMode.Guard.Settle(copy, landed);
            var text = ReadClipboard();
            AltOverlayMode.Guard.Settle(copy, GameCopy.ClipboardSequence()); // the game's copy is whole once read: every count up to here is the roller's
            return text;
        }
        finally { ReleaseAll(shiftToo: _stop); } // Shift stays down for the next orb, let go at once after his stop
    }

    public void Wait(int ms)
    {
        if (ms > 0) _stopped.Wait(ms);
    }

    bool Ready(out string? problem)
    {
        problem = null;
        if (_stop) return false;
        if (!InFront)
        {
            problem = "Path of Exile 2 was no longer the window in front";
            return false;
        }
        return true;
    }

    /// <summary>A wait that ends at his stop; false when it was stopped or the game left the front.</summary>
    bool Pause(int ms, out string? problem)
    {
        Wait(ms);
        return Ready(out problem);
    }

    // ---------- the input ----------

    /// <summary>The pointer put there (SetCursorPos), then moved one dot through SendInput, so the game gets a mouse move as from the mouse itself (PageHands'
    /// way); the place is noted first, so the hook never takes the roller's own move for his.</summary>
    void MoveTo((int X, int Y) at)
    {
        SetAnchor(at.X + 1, at.Y);
        SetCursorPos(at.X, at.Y);
        Send(new INPUT { Type = InputMouse, U = new InputUnion { Mi = new MOUSEINPUT { Dx = 1, Dy = 0, Flags = MouseEventFMove } } });
    }

    /// <summary>One button down and up: 0 when nothing was sent (stopped first, or Windows did not take the down), 1 when it was clicked but stopped
    /// meanwhile, 2 when clicked. The up is always sent once the down was.</summary>
    int Click(uint down, uint up)
    {
        lock (_inputGate)
        {
            if (_stop) return 0;
            if (!Send(new INPUT { Type = InputMouse, U = new InputUnion { Mi = new MOUSEINPUT { Flags = down } } })) return 0;
            _buttonsDown.Add(up);
            Thread.Sleep(ButtonHoldMs);
            if (Send(new INPUT { Type = InputMouse, U = new InputUnion { Mi = new MOUSEINPUT { Flags = up } } })) _buttonsDown.Remove(up);
            return _stop ? 1 : 2;
        }
    }

    /// <summary>Shift put down and held (noted, so the run's end, his stop or Dispose lets it go); false when he stopped it first or Windows did not take it.</summary>
    bool PressShift()
    {
        lock (_inputGate)
        {
            if (_shiftDown) return true;
            if (_stop) return false;
            if (!Send(Key(VkShift, false))) return false;
            _shiftDown = true;
            return true;
        }
    }

    /// <summary>Shift let go, if the roller holds it (after his stop too: no key is left down).</summary>
    public void LetGoOfShift()
    {
        lock (_inputGate)
        {
            if (_shiftDown && Send(Key(VkShift, true))) _shiftDown = false;
        }
    }

    /// <summary>
    /// Alt put down and held (round 149; noted, so the run's end, his stop or Dispose lets it go); false when he stopped it first or Windows did not take it.
    /// Dillon 01-01 00:21 UTC: "For the auto chaos spam, can we also make it hold alt so I can see the tiers?"
    /// CLAUDE-CHOICE(roller-alt-held-run): Alt goes down after the orb's pickup (after Shift) and stays down through every click and copy; it is let go before
    /// each pickup, before the orb is put back, at the run's end and at his stop | IMPLIES: the game shows the item's modifier tiers while the app rolls;
    /// the copy is then Ctrl+C with Alt already down (the game still gets Ctrl+Alt+C); the app's own Alt overlay never sees it (it passes over sent keys);
    /// HYPOTHESIS (not yet seen in his game): an orb's click with Shift and Alt held lands as with Shift alone - if not, the round 144 misses send the run
    /// to round 140's way and then the item stops changing.
    /// </summary>
    bool PressAlt()
    {
        lock (_inputGate)
        {
            if (_altDown) return true;
            if (_stop) return false;
            if (!Send(Key(VkMenu, false))) return false;
            _altDown = true;
            return true;
        }
    }

    /// <summary>Alt let go, if the roller holds it (after his stop too).</summary>
    void LetGoOfAlt()
    {
        lock (_inputGate)
        {
            if (_altDown && Send(Key(VkMenu, true))) _altDown = false;
        }
    }

    /// <summary>Ctrl down, Alt down, C down, C up, Alt up, Ctrl up - each on its own, 15 ms apart; false when Windows did not take one or he stopped it
    /// before C went down (the keys put down are let go by ReleaseAll).</summary>
    bool SendCopyKeys()
    {
        lock (_inputGate) return SendCopyKeysNow();
    }

    bool SendCopyKeysNow()
    {
        foreach (var vk in _altDown ? new[] { VkControl, VkC } : new[] { VkControl, VkMenu, VkC }) // Alt held (round 149): not pressed or let go again
        {
            if (_stop) return false;
            if (!Send(Key(vk, false))) return false;
            _keysDown.Add(vk);
            Thread.Sleep(KeyGapMs);
        }
        for (var i = _keysDown.Count - 1; i >= 0; i--)
        {
            if (!Send(Key(_keysDown[i], true))) return false;
            _keysDown.RemoveAt(i);
            Thread.Sleep(KeyGapMs);
        }
        return true;
    }

    /// <summary>Every button and key the roller put down and has not let go, let go (after any stop, a refused input or an exception); the held Shift too
    /// when shiftToo.</summary>
    void ReleaseAll(bool shiftToo = false)
    {
        lock (_inputGate) ReleaseAllNow(shiftToo);
    }

    void ReleaseAllNow(bool shiftToo)
    {
        foreach (var up in _buttonsDown.ToList())
            if (Send(new INPUT { Type = InputMouse, U = new InputUnion { Mi = new MOUSEINPUT { Flags = up } } })) _buttonsDown.Remove(up);
        for (var i = _keysDown.Count - 1; i >= 0; i--)
            if (Send(Key(_keysDown[i], true))) _keysDown.RemoveAt(i);
        if (shiftToo && _shiftDown && Send(Key(VkShift, true))) _shiftDown = false;
        if (shiftToo && _altDown && Send(Key(VkMenu, true))) _altDown = false;
    }

    static bool Send(INPUT input) => SendInput(1, [input], Marshal.SizeOf<INPUT>()) == 1;

    static INPUT Key(ushort vk, bool up) => new()
    {
        Type = InputKeyboard,
        U = new InputUnion { Ki = new KEYBDINPUT { Vk = vk, Scan = (ushort)MapVirtualKey(vk, 0), Flags = up ? KeyEventFKeyUp : 0 } },
    };

    void SetAnchor(int x, int y)
    {
        Volatile.Write(ref _anchorX, x);
        Volatile.Write(ref _anchorY, y);
    }

    /// <summary>The clipboard's text (Win32, this thread), or null when it has none or another program held it at each of three tries.</summary>
    static string? ReadClipboard()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(40);
                continue;
            }
            try
            {
                var data = GetClipboardData(CfUnicodeText);
                if (data == IntPtr.Zero) return null;
                var at = GlobalLock(data);
                if (at == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUni(at); }
                finally { GlobalUnlock(data); }
            }
            finally { CloseClipboard(); }
        }
        return null;
    }

    // ---------- the hooks (their own thread) ----------

    void RunHooks(ManualResetEventSlim ready, Action<Exception> fail)
    {
        ScreenGrab.PerMonitorThread(); // GetCursorPos in real screen dots, as the hooks' own points are
        _hookThreadId = GetCurrentThreadId();
        _keyProc = KeyCallback;
        _mouseProc = MouseCallback;
        var module = GetModuleHandle(null);
        var keys = SetWindowsHookEx(WhKeyboardLl, _keyProc, module, 0);
        var mouse = keys == IntPtr.Zero ? IntPtr.Zero : SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        if (keys == IntPtr.Zero || mouse == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (keys != IntPtr.Zero) UnhookWindowsHookEx(keys);
            fail(new Win32Exception(error, "the chaos roller's mouse or keyboard hook was refused by Windows"));
            ready.Set();
            return;
        }
        ready.Set();
        try
        {
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        finally
        {
            UnhookWindowsHookEx(mouse);
            UnhookWindowsHookEx(keys);
        }
    }

    /// <summary>
    /// A key (the hooks' thread; a few comparisons, nothing more - Windows drops a low-level hook that answers slowly). Asking: his Space over the game is
    /// held back and taken, his Esc over the game held back and ends the asking. Rolling: any key of his stops it, held back (its key-up too).
    /// CLAUDE-CHOICE(roller-stop-key-kept): the key that stops the roll does not reach the game | IMPLIES: pressing I or Esc to stop does not also close his
    /// inventory or stash; a key held down from before it began still reaches the game when let go.
    /// </summary>
    IntPtr KeyCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        var keep = false;
        if (code >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var message = (int)wParam;
                var down = message is WmKeyDown or WmSysKeyDown;
                var injected = (k.flags & LlkhfInjected) != 0;
                if (!down) keep = _keptDown.Remove(k.vkCode);
                else if (_keptDown.Contains(k.vkCode)) keep = true; // a repeat of a key held back
                else if (!injected)
                {
                    switch (_mode)
                    {
                        case Mode.AskSpace when GetForegroundWindow() == _game && k.vkCode == VkSpace:
                            if (GetCursorPos(out var p))
                            {
                                Volatile.Write(ref _spaceX, p.X);
                                Volatile.Write(ref _spaceY, p.Y);
                            }
                            keep = true;
                            _space.Set();
                            break;
                        case Mode.AskSpace when GetForegroundWindow() == _game && k.vkCode == VkEscape:
                            _escape = true;
                            keep = true;
                            _space.Set();
                            break;
                        case Mode.Rolling when k.vkCode is VkShift or VkLShift or VkRShift:
                            // CLAUDE-CHOICE(roller-his-shift-passes): his own Shift while it rolls neither stops it nor is held back | IMPLIES: holding
                            // Shift himself as well does no harm (the app holds it already); every other key of his still stops it.
                            break;
                        case Mode.Rolling when k.vkCode is VkMenu or VkLMenu or VkRMenu:
                            // CLAUDE-CHOICE(roller-his-alt-held-back): round 149 - his own Alt while it rolls neither stops it nor reaches the game (the app
                            // holds Alt) | IMPLIES: pressing Alt to see the tiers does no harm; letting go of his Alt does not take the tiers off the item.
                            keep = true;
                            break;
                        case Mode.Rolling:
                            keep = true;
                            Stop("you pressed a key");
                            break;
                        case Mode.ShowingHit:
                            _dismissed.Set();
                            break;
                        case Mode.HandRolling or Mode.HandHit when k.vkCode is VkShift or VkLShift or VkRShift:
                            // CLAUDE-CHOICE(hand-his-shift-held-back): by hand, his own Shift is held back from the game - the game sees the app's Shift
                            // only | IMPLIES: at a hit the game sees Shift let go even while his finger is still on it; his Shift never stops the run.
                            keep = true;
                            break;
                        case Mode.HandRolling:
                            keep = true;
                            Stop("you pressed a key");
                            break;
                        case Mode.HandHit:
                            _dismissed.Set();
                            break;
                    }
                    if (keep) _keptDown.Add(k.vkCode);
                }
            }
            catch (Exception ex) { Task.Run(() => Log.Error("ChaosRoller", "a key was not read", ex)); }
        }
        return keep ? (IntPtr)1 : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>
    /// The mouse (the hooks' thread): while rolling, a move of his more than HisMoveDots from the roller's place, or any click or wheel of his, stops it;
    /// while the HIT panel shows, a click of his ends it.
    /// CLAUDE-CHOICE(roller-stop-click-passes): his mouse move or click that stops the roll still reaches the game (only a stopping key is held back) |
    /// IMPLIES: a click he makes to stop it also clicks in the game where the pointer is.
    /// </summary>
    IntPtr MouseCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _mode is Mode.HandRolling or Mode.HandHit)
        {
            var keep = false;
            try { keep = HandMouse(Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam), (int)wParam); }
            catch (Exception ex) { Task.Run(() => Log.Error("ChaosRoller", "a mouse event was not read", ex)); }
            return keep ? (IntPtr)1 : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }
        if (code >= 0 && _mode is Mode.Rolling or Mode.ShowingHit)
        {
            try
            {
                var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if ((m.flags & (LlmhfInjected | LlmhfLowerIlInjected)) == 0)
                {
                    var message = (int)wParam;
                    var press = message is WmLButtonDown or WmRButtonDown or WmMButtonDown or WmXButtonDown;
                    if (_mode == Mode.ShowingHit)
                    {
                        if (press) _dismissed.Set();
                    }
                    else if (message == WmMouseMove)
                    {
                        if (Math.Abs(m.pt.X - Volatile.Read(ref _anchorX)) > HisMoveDots || Math.Abs(m.pt.Y - Volatile.Read(ref _anchorY)) > HisMoveDots)
                            Stop("you moved the mouse");
                    }
                    else if (press || message is WmMouseWheel or WmMouseHWheel) Stop("you pressed a mouse button");
                }
            }
            catch (Exception ex) { Task.Run(() => Log.Error("ChaosRoller", "a mouse event was not read", ex)); }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>
    /// By hand (the hooks' thread): true when his mouse event is held back from the game. Only his own input (not injected) over the game, in front:
    /// - rolling, his left click passed (Shift held, the orb lands): at its release the roll is to be read - from then until ClickRead his left clicks and
    ///   (at most HandPointerHeldMs) his moves are held back, a held click's release too;
    /// - after a hit: his left clicks held back; his right click ends the hold (and reaches the game);
    /// - his right button, middle button and wheel always reach the game; after his stop (a key) nothing is held back but the release of a held click.
    /// </summary>
    bool HandMouse(MSLLHOOKSTRUCT m, int message)
    {
        if ((m.flags & (LlmhfInjected | LlmhfLowerIlInjected)) != 0) return false;
        if (message == WmLButtonUp)
        {
            if (_leftHeld)
            {
                _leftHeld = false;
                return true;
            }
            if (_leftPassed)
            {
                _leftPassed = false;
                if (_mode == Mode.HandRolling && !_stop)
                {
                    Volatile.Write(ref _readingSince, Environment.TickCount64);
                    _reading = true;
                    _click.Set();
                }
            }
            return false;
        }
        if (_stop) return false;
        var front = GetForegroundWindow() == _game;
        if (_mode == Mode.HandHit)
        {
            if (message == WmRButtonDown) _dismissed.Set();
            else if (message == WmLButtonDown && front)
            {
                _leftHeld = true;
                return true;
            }
            return false;
        }
        if (message == WmLButtonDown)
        {
            if (front && _reading)
            {
                _leftHeld = true;
                return true;
            }
            _leftPassed = front;
            return false;
        }
        return message == WmMouseMove && front && _reading && Environment.TickCount64 - Volatile.Read(ref _readingSince) < HandPointerHeldMs;
    }

    /// <summary>The hooks out and every wait ended; no key or button left down. Never throws.</summary>
    public void Dispose()
    {
        _mode = Mode.Off;
        _stopped.Set();
        _space.Set();
        _dismissed.Set();
        _click.Set();
        try { ReleaseAll(shiftToo: true); }
        catch (Exception ex) { Log.Error("ChaosRoller", "a key or button was not let go", ex); }
        if (_hookThread is { } t)
        {
            if (_hookThreadId != 0) PostThreadMessage(_hookThreadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            if (t != Thread.CurrentThread) t.Join(TimeSpan.FromSeconds(2));
            _hookThread = null;
        }
    }

    // ---- Win32 ----

    const int WhKeyboardLl = 13, WhMouseLl = 14;
    const int WmKeyDown = 0x0100, WmSysKeyDown = 0x0104;
    const int WmMouseMove = 0x0200, WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmRButtonDown = 0x0204, WmMButtonDown = 0x0207, WmMouseWheel = 0x020A, WmXButtonDown = 0x020B, WmMouseHWheel = 0x020E;
    const uint WmQuit = 0x0012, LlkhfInjected = 0x10, LlmhfInjected = 0x01, LlmhfLowerIlInjected = 0x02;
    const uint VkSpace = 0x20, VkEscape = 0x1B, VkLShift = 0xA0, VkRShift = 0xA1, VkLMenu = 0xA4, VkRMenu = 0xA5;
    const ushort VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkC = 0x43;
    const uint InputMouse = 0, InputKeyboard = 1, KeyEventFKeyUp = 0x0002, CfUnicodeText = 13;
    const uint MouseEventFMove = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010;

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int ptX, ptY; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public InputUnion U; }
    // The union is as big as its biggest member (MOUSEINPUT), so INPUT has Windows' size on 64-bit (40 bytes) and SendInput accepts it (GameCopy's way).
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT Mi; [FieldOffset(0)] public KEYBDINPUT Ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr ExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
