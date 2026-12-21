using System.Windows;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.CastleWar;

namespace PoE2PriceTool.App;

/// <summary>
/// The castle arrows over the Atlas. Dillon 12-20 00:54 UTC: "is there an overlay in game that you can put in there to like direct me towards where the other
/// keeps should be? And we can put like a setting"; 00:59: "let's just start on the overlay in the map page ... just get going on it, and we'll do some
/// revisions after we get a chance."
/// How it works: the Castle war page's switch (castle-war.json "overlay") puts a small bar at the top of the game. "Mark your castle" covers the game for one
/// click: he clicks his castle on the Atlas, and from that point and the size of a square every castle is placed (CastleOverlayArt). While he drags the
/// Atlas with the left button the marks move with the pointer. "Set the size" is a second click, on a castle the bar names, which measures a square on his
/// own screen.
/// Round 86 - Dillon 12-20 02:13 UTC: "basically I did a map and then it's like I have to repin it every time"; 02:14: "right now I'm just trying to path
/// towards a city or a castle. So, but it just doesn't remember from the last time I was on there where we are." At the mark a picture of his castle and
/// of the Atlas's row of tabs is kept (CastleSightWatch, data/castle-war/mark.bin). About three times a second the screen is looked at: the row tells the
/// Atlas from a map (off the Atlas the marks hide and his drags - walking - are not followed), and the castle, where it should be on the screen, is found
/// again and the marks set by it; after a map, a restart or a lost place it is looked for over the whole screen.
/// CLAUDE-CHOICE(castle-follow-the-pointer): the marks follow the pointer while the left button is held over the game - the pointer's place and the button
/// are read (GetCursorPos, GetAsyncKeyState); nothing is sent to the game and its memory is never read | IMPLIES: HYPOTHESIS that the Atlas moves with the
/// pointer one to one; a glide after the button is let go is put right by the next look while his castle is on the screen. Since round 86 only on the
/// Atlas, once the castle's picture is kept.
/// CLAUDE-CHOICE(castle-overlay-game-in-front): the bar shows while the game is the window in front | IMPLIES: on any screen of the game while the switch is
/// on, until the x; the marks only on the Atlas (round 86).
/// CLAUDE-CHOICE(castle-hide-while-lost): while his castle is not where the marks say (3 looks in a row, about a second - a big tooltip over it, the Atlas
/// zoomed or moved by something other than a drag), the marks hide and the bar says it is looking for it | IMPLIES: no marks in a wrong place; with his
/// castle off the screen the marks are trusted to the drags, and come back after a map where they were.
/// Round 91 - Dillon 12-20 (round 90 in game): "It's not working again. I'm trying to mark a castle that clearly is the wrong distance, and then also it's
/// just jumping all over the page." VERIFIED (data/castle-war/mark.bin, looked at): the castle's picture kept at the mark was the game's own tooltip (the
/// castle's name, faction and holder), because his pointer rests on the castle when he clicks it; once the pointer moved the tooltip went, the castle was
/// "not where the marks put it", and the looks over the whole screen took other places that looked a little like text (HYPOTHESIS from his screenshot:
/// the chat lines at the bottom left) - the marks went there. Now: the screen is kept the moment "Mark your castle" is pressed (the marks hidden, his
/// pointer on the bar) and the castle is cut from that picture where he clicks; the Atlas is left only when its tabs fall below 0.35 and is back only
/// at 0.6; a find moves the marks only when no other place nearby looks nearly as alike; and a miss while his pointer is over his castle does not count
/// (the game's tooltip is over it).
/// Never in a check run (TestMode): it looks at the screen and the pointer.
/// </summary>
public partial class MainWindow
{
    CastleMarks? _castleMarks;
    CastleBar? _castleBar;
    CastlePick? _castlePickWindow;
    DispatcherTimer? _castleTick;
    /// <summary>His castle on the game's picture, in its pixels from the picture's corner; null until he marks it.</summary>
    Point? _castleAnchor;
    int _castleMarkFor = -1;
    Point? _castleDragLast;
    bool _castleMarksHidden, _castleDirty = true;
    DateTime _castleDrawnAt, _castleReadAt, _castleBarAt;

    // Round 86: the looks for his castle (CastleSightWatch).
    CastleSightWatch? _castleSight;
    CastleMarkStore.Kept? _castleKept;
    int _sightStamp, _sightAsks, _castleMisses, _castleTakeFor = -1;
    bool _sightBusy, _sightAskedNear, _sightAskedAnywhere, _castleTaking, _castleLost, _castleOffAtlas, _castleBackOnAtlas, _castleFirstLook, _castleTooNearEdge;
    DateTime _sightAskedAt, _sightAnywhereAt;
    Rect _sightGameAtAsk;
    /// <summary>Every move of the pointer with the left button held over the game, added up (followed or not): a find is moved on by the moves since its look.</summary>
    Vector _castleDragSum, _sightDragSumAtAsk;
    /// <summary>The marks' place at the last look that saw the Atlas: back to it when a look finds a map (the drags since were his walking).</summary>
    Point? _castleAnchorOnAtlas;
    /// <summary>Round 91: "Mark your castle" pressed - the screen is being kept before the pick window opens (the Hold's stamp, for the Take after his click).</summary>
    bool _castleHolding;
    int _castleHeldStamp;
    DateTime _castleHoldAt;

    /// <summary>At launch (after the Waystone overlay): on when the page's switch was left on. Never in a check run.</summary>
    void StartCastleOverlay()
    {
        if (TestMode) return;
        Closed += (_, _) => StopCastleOverlay();
        if (CastleWarState.Config.Overlay) StartCastleOverlayNow();
    }

    /// <summary>The Castle war page's switch.</summary>
    public void CastleOverlaySwitch(bool on)
    {
        if (TestMode) return;
        if (on) StartCastleOverlayNow();
        else StopCastleOverlay();
    }

    void StartCastleOverlayNow()
    {
        if (_castleTick != null) return;
        _castleMarks = new CastleMarks();
        _castleBar = new CastleBar();
        _castleBar.MarkPressed += () => BeginCastlePick(sizing: false);
        _castleBar.SizePressed += () => BeginCastlePick(sizing: true);
        _castleBar.HidePressed += () => { _castleMarksHidden = !_castleMarksHidden; _castleDirty = true; };
        _castleBar.OffPressed += () =>
        {
            CastleWarState.Config.Overlay = false;
            StopCastleOverlay();
            CastleWarState.Save();
        };
        CastleWarState.Changed += OnCastleWarChanged;
        _castleSight = new CastleSightWatch();
        _castleSight.Start();
        _castleKept = CastleMarkStore.Load();
        (_castleLost, _castleOffAtlas, _castleBackOnAtlas, _castleTaking, _sightBusy, _castleMisses) = (false, false, false, false, false, 0);
        if (_castleKept is not null)
        {
            _castleMarkFor = _castleKept.Index;
            Log.Info($"Castle arrows: the picture of #{_castleKept.Index} kept from the last mark; it is looked for on the screen.");
        }
        // CLAUDE-CHOICE(castle-overlay-60-looks): the pointer is read about 60 times a second while the switch is on | IMPLIES: a drag moves the marks as
        // smoothly as the game's own frames, for a few dozen microseconds of the app's time a look.
        _castleTick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _castleTick.Tick += (_, _) => CastleTick();
        _castleTick.Start();
        _castleReadAt = DateTime.UtcNow;
        _ = CastleWarState.RefreshAsync(force: false, fixture: null);
        Log.Info("Castle arrows on: a bar at the top of the game; marks once his castle is marked on the screen.");
    }

    void StopCastleOverlay()
    {
        if (_castleTick is null) return;
        _castleTick.Stop();
        _castleTick = null;
        CastleWarState.Changed -= OnCastleWarChanged;
        _castlePickWindow?.Close();
        _castleMarks?.Close();
        _castleBar?.HideFaded(_castleBar.Close); // T166: the bar fades out when the arrows are switched off (castle-bar-fade)
        _castleSight?.Dispose();
        (_castlePickWindow, _castleMarks, _castleBar, _castleSight) = (null, null, null, null);
        (_castleAnchor, _castleDragLast, _castleMarkFor) = (null, null, -1);
        (_castleHolding, _castleHeldStamp) = (false, 0);
        Log.Info("Castle arrows off.");
    }

    void OnCastleWarChanged() => _castleDirty = true;

    /// <summary>The kept picture when it is his castle's and the game's picture is the size it was at the mark (null otherwise: the marks follow drags only).</summary>
    CastleMarkStore.Kept? KeptFor(Castle? mine, Rect gamePx) =>
        _castleKept is { } k && mine is not null && k.Index == mine.Index && k.GameWidth == (int)gamePx.Width && k.GameHeight == (int)gamePx.Height ? k : null;

    void CastleTick()
    {
        if (_castleMarks is null || _castleBar is null) return;
        var hwnd = GameWindow.Find();
        var picking = _castlePickWindow is not null;
        if (GameWindow.ClientRectPx(hwnd) is not { } gamePx || !(picking || GameWindow.IsForeground(hwnd)))
        {
            _castleBar.HideFaded();
            if (_castleMarks.IsVisible) _castleMarks.Hide();
            _castleDragLast = null;
            if (_castleHolding) (_castleHolding, _castleHeldStamp, _sightBusy) = (false, 0, false); // the game left the front before the pick opened
            return;
        }
        if (_castleBar.ShowFaded()) _castleDirty = true;
        if (GameWindow.ToDips(gamePx, _castleBar) is not { } game) return;
        _castleBar.PlaceOver(game);
        if (DateTime.UtcNow - _castleReadAt > TimeSpan.FromMinutes(5))
        {
            _castleReadAt = DateTime.UtcNow;
            _ = CastleWarState.RefreshAsync(force: false, fixture: null);
        }
        var map = CastleWarState.Map;
        var cfg = CastleWarState.Config;
        var mine = map is null ? null : cfg.MineOn(map);
        if (mine is not null && _castleAnchor is not null && _castleMarkFor != mine.Index) (_castleAnchor, _castleDirty) = (null, true); // another castle picked: marked again
        var buttonDown = (CastleNative.GetAsyncKeyState(CastleNative.VkLButton) & 0x8000) != 0;

        // What the last look saw.
        if (_castleTaking && DateTime.UtcNow - _sightAskedAt > TimeSpan.FromSeconds(3))
        {
            (_castleTaking, _sightBusy, _castleKept, _castleDirty) = (false, false, null, true);
            Log.Info("Castle arrows: the castle's picture was not taken in time; the marks follow drags only until it is marked again.");
        }
        if (_castleHolding && DateTime.UtcNow - _castleHoldAt > TimeSpan.FromMilliseconds(700))
        {
            // The screen before the pick was not read in time: the pick opens anyway, and the castle's picture is taken after his click as before round 91.
            (_castleHolding, _castleHeldStamp, _sightBusy) = (false, 0, false);
            Log.Info("Castle arrows: the screen was not read before the pick in time; the castle's picture is taken after the click.");
            OpenCastlePick(sizing: false);
        }
        // His pointer on the game's picture (for a look's miss: over his castle the game's tooltip covers it).
        Point? pointer = CastleNative.GetCursorPos(out var at0) ? new Point(at0.X - gamePx.X, at0.Y - gamePx.Y) : null;
        if (_castleSight?.TakeAnswer() is { } answer) OnCastleSight(answer, buttonDown, pointer);
        var kept = KeptFor(mine, gamePx);
        var waiting = kept is not null && (_castleLost || _castleOffAtlas);

        // Follow his drag of the Atlas (on the Atlas, while his castle's place is known).
        var dragging = false;
        if (!picking && buttonDown && CastleNative.GetCursorPos(out var cur))
        {
            var p = new Point(cur.X, cur.Y);
            if (gamePx.Contains(p) && !_castleBar.Holds(p))
            {
                dragging = true;
                if (_castleDragLast is { } last && p != last)
                {
                    _castleDragSum += p - last;
                    if (_castleAnchor is { } anchor && !waiting && !_castleTaking)
                    {
                        _castleAnchor = anchor + (p - last);
                        _castleDirty = true;
                    }
                }
                _castleDragLast = p;
            }
            else _castleDragLast = null;
        }
        else _castleDragLast = null;

        if (kept is not null && !picking && !_castleTaking && !_castleHolding) AskCastleSight(kept, gamePx, (cfg.Square ?? CastleWarConfig.DefaultSquare) * gamePx.Width);

        if (_castleDirty || DateTime.UtcNow - _castleBarAt > TimeSpan.FromMilliseconds(500))
        {
            _castleBarAt = DateTime.UtcNow;
            ShowCastleBar(map, mine, cfg, kept is not null);
        }

        var showMarks = map is not null && mine is not null && _castleAnchor is not null && !_castleMarksHidden && !picking && !_castleTaking && !_castleHolding && !waiting;
        if (!showMarks)
        {
            if (_castleMarks.IsVisible) _castleMarks.Hide();
            return;
        }
        if (!_castleMarks.IsVisible) { _castleMarks.Show(); _castleDirty = true; }
        _castleMarks.PlaceOver(game);
        if (!_castleDirty || dragging && DateTime.UtcNow - _castleDrawnAt < TimeSpan.FromMilliseconds(30)) return;
        _castleDirty = false;
        _castleDrawnAt = DateTime.UtcNow;
        var k = game.Width / gamePx.Width;
        var a = _castleAnchor!.Value;
        _castleMarks.Draw(map!, mine!, new Point(a.X * k, a.Y * k), (cfg.Square ?? CastleWarConfig.DefaultSquare) * game.Width, cfg.Target, cfg.NameOf);
    }

    /// <summary>
    /// The next look, when the last is back.
    /// CLAUDE-CHOICE(castle-sight-looks): a look about every 0.3 s while the game is in front: the Atlas's tabs, and his castle within half a square (at
    /// least the picture's size) of where the marks put it while that is on the screen; over the whole screen at most every 0.6 s while its place is not
    /// known (after a restart, a lost place, back on the Atlas); off the Atlas only the tabs (round 91; before it, the castle every 2 s there too) | IMPLIES: a few
    /// milliseconds of one core a look near it, a few dozen over the whole screen, on a thread below normal priority; a castle found more than half a
    /// square from where the marks put it is lost, then found over the whole screen.
    /// </summary>
    void AskCastleSight(CastleMarkStore.Kept kept, Rect gamePx, double squarePx)
    {
        var now = DateTime.UtcNow;
        if (_castleSight is null || _sightBusy && now - _sightAskedAt < TimeSpan.FromSeconds(2)) return;
        if (now - _sightAskedAt < TimeSpan.FromMilliseconds(300)) return;
        var side = kept.Patch.Width;
        var margin = side / 2 + CastleSight.Coarse;
        var onScreen = _castleAnchor is { } a && a.X >= margin && a.Y >= margin && a.X <= gamePx.Width - margin && a.Y <= gamePx.Height - margin;
        var placeUnknown = _castleAnchor is null || _castleLost || _castleBackOnAtlas;
        // Round 91: off the Atlas only the tabs are looked at - a castle "seen" there is never it (castle-atlas-gone-0.35, CastleSight.cs).
        var anywhere = !_castleOffAtlas && placeUnknown && now - _sightAnywhereAt >= TimeSpan.FromMilliseconds(600);
        var near = !_castleOffAtlas && !anywhere && !placeUnknown && onScreen;
        (int, int, int, int)? bar = _castleBar?.ScreenPx() is { } b
            ? ((int)Math.Floor(b.X - gamePx.X), (int)Math.Floor(b.Y - gamePx.Y), (int)Math.Ceiling(b.Width) + 1, (int)Math.Ceiling(b.Height) + 1)
            : null;
        (int, int)? nearAt = near ? ((int)Math.Round(_castleAnchor!.Value.X), (int)Math.Round(_castleAnchor.Value.Y)) : null;
        _castleSight.Post(new CastleSightWatch.Ask(++_sightStamp, gamePx, null, side, anywhere || near ? kept.Patch : null, kept.Row, nearAt,
            (int)Math.Max(side, 0.5 * squarePx), anywhere, bar));
        _sightAsks++;
        (_sightBusy, _sightAskedAt, _sightDragSumAtAsk, _sightAskedNear, _sightAskedAnywhere, _sightGameAtAsk) = (true, now, _castleDragSum, near, anywhere, gamePx);
        if (anywhere) _sightAnywhereAt = now;
    }

    void OnCastleSight(CastleSightWatch.Answer answer, bool buttonDown, Point? pointer)
    {
        if (answer.Stamp != _sightStamp) return;
        _sightBusy = false;
        if (answer.Held)
        {
            // Round 91: the screen before the pick is kept on the looking thread - now the pick window opens.
            if (_castleHolding)
            {
                _castleHolding = false;
                OpenCastlePick(sizing: false);
            }
            return;
        }
        if (_castleTaking)
        {
            _castleTaking = false;
            _castleDirty = true;
            var i = _castleTakeFor;
            if (answer.TakenPatch is { } patch && answer.TakenRow is { } row)
            {
                (_castleKept, _castleTooNearEdge) = (new CastleMarkStore.Kept(i, (int)_sightGameAtAsk.Width, (int)_sightGameAtAsk.Height, patch, row), false);
                CastleMarkStore.Save(_castleKept);
                (_castleLost, _castleOffAtlas, _castleBackOnAtlas, _castleMisses, _castleFirstLook, _castleAnchorOnAtlas) = (false, false, false, 0, true, _castleAnchor);
                Log.Info($"Castle arrows: the picture of #{i} kept ({patch.Width} dots square, {answer.Ms:0} ms, " +
                    $"{(answer.FromHeld ? "from the screen before the pick - no tooltip" : "from the screen after the click")}), to find it again after a map.");
            }
            else
            {
                (_castleKept, _castleTooNearEdge) = (null, true);
                CastleMarkStore.Forget();
                Log.Info($"Castle arrows: #{i} was too near the edge of the screen for its picture; the marks follow drags only until it is marked nearer the middle.");
            }
            return;
        }
        if (_castleKept is not { } kept) return;
        var seen = answer.Seen;
        var found = _sightAskedAnywhere ? CastleSight.AnyOk(seen) : _sightAskedNear && CastleSight.NearOk(seen);
        var rowSeen = answer.Row >= CastleSight.AtlasAlike; // false when not compared (NaN)
        var rowGone = answer.Row < CastleSight.AtlasGone;   // false when not compared (NaN)
        var still = _castleDragSum == _sightDragSumAtAsk && !buttonDown;
        // Round 91 (castle-atlas-gone-0.35): left at below 0.35, back only at 0.6 - a dip between leaves the marks; a castle "seen" off the Atlas is not it.
        if (_castleOffAtlas)
        {
            if (!rowSeen) return;
            _castleOffAtlas = false;
            _castleBackOnAtlas = !found;
            _castleDirty = true;
            Log.Info($"Castle arrows: the Atlas again (its tabs alike {answer.Row:0.00}{(found ? $", #{kept.Index} seen" : "")}).");
        }
        else if (rowGone)
        {
            _castleOffAtlas = true;
            _castleDirty = true;
            if (_castleAnchorOnAtlas is { } back) _castleAnchor = back; // the drags since the last look that saw the Atlas were not on it
            Log.Info($"Castle arrows: not the Atlas (its tabs alike {answer.Row:0.00}); the marks wait for it.");
            return;
        }
        // CLAUDE-CHOICE(castle-pointer-over-it): a look near his castle while his pointer is within the picture's side of where the marks put it neither moves
        // the marks nor counts as a miss - the game's tooltip for it is likely over it (round 91: his pointer rests on it right after the mark) | IMPLIES:
        // hovering his own castle never hides or moves the marks; a castle that really moved while the pointer sat on it is found once the pointer leaves.
        if (_sightAskedNear && pointer is { } q && _castleAnchor is { } a2 && (q - a2).Length < kept.Patch.Width) return;
        if (found && seen is { } s)
        {
            // Where it is now: where the look saw it, moved on by his drags since.
            var at = new Point(s.X, s.Y) + (_castleDragSum - _sightDragSumAtAsk);
            // Round 91: a near find moves the marks only when no other place round it looks nearly as alike (CastleSight.NearSure).
            var sure = _sightAskedAnywhere || CastleSight.NearSure(seen);
            if ((_sightAskedAnywhere || still || _castleAnchor is null) && sure)
            {
                var moved = _castleAnchor is { } was ? (at - was).Length : 0;
                if (_castleAnchor is null || moved > 1.5) _castleDirty = true;
                // CLAUDE-CHOICE(castle-log-big-moves): a find that moves the marks more than a fifth of the picture's side is logged with how far | IMPLIES:
                // a jump shows in data/log.txt with its scores (round 91: "it's just jumping all over the page").
                if (moved > kept.Patch.Width / 5.0)
                    Log.Info($"Castle arrows: #{kept.Index} {(_sightAskedAnywhere ? "found over the whole screen" : "found near")} {moved:0} dots from where the marks were " +
                        $"(alike {s.Score:0.00}, coarse {s.Coarse:0.00}, best other place {s.Next:0.00}).");
                (_castleAnchor, _castleMarkFor) = (at, kept.Index);
            }
            if (_castleFirstLook && _sightAskedNear)
            {
                _castleFirstLook = false;
                Log.Info($"Castle arrows: the first look after the mark found #{kept.Index} alike {s.Score:0.00} (coarse {s.Coarse:0.00}), its tabs alike {answer.Row:0.00}, {answer.Ms:0} ms.");
            }
            if (_castleLost)
            {
                _castleDirty = true;
                Log.Info($"Castle arrows: #{kept.Index} found again (alike {s.Score:0.00}, coarse {s.Coarse:0.00}, best other place {s.Next:0.00}, {answer.Ms:0} ms).");
            }
            (_castleLost, _castleMisses, _castleBackOnAtlas) = (false, 0, false);
        }
        else if (_sightAskedNear)
        {
            if (++_castleMisses >= 3 && !_castleLost)
            {
                (_castleLost, _castleDirty) = (true, true);
                Log.Info($"Castle arrows: #{kept.Index} not where the marks put it (alike {seen?.Score ?? 0:0.00}); the marks wait while it is looked for.");
            }
        }
        else if (_sightAskedAnywhere) _castleBackOnAtlas = false; // not on the screen: the marks stay where they were before the map
        if (_castleAnchor is not null && !_castleLost) _castleAnchorOnAtlas = _castleAnchor;
    }

    void ShowCastleBar(CastleMap? map, Castle? mine, CastleWarConfig cfg, bool watched)
    {
        string title, sub;
        var lookingFor = mine is null ? "" : $"#{mine.Index} {cfg.NameOf(mine.Index) ?? ""}".TrimEnd();
        if (map is null) (title, sub) = (CastleWarState.Reading ? "Castle arrows: reading GGG's list..." : "Castle arrows: GGG's list was not read", CastleWarState.Error ?? "");
        else if (mine is null) (title, sub) = ("Castle arrows: start with Mark your castle", "Pick the castle in the middle of your Atlas from the list, then click it");
        else if (_castleAnchor is null && watched) (title, sub) = ($"Castle arrows: looking for {lookingFor} on the screen", "Drag the Atlas until it shows - or press Mark your castle");
        else if (_castleAnchor is null) (title, sub) = ($"Castle arrows: mark {lookingFor}", "Press Mark your castle, then click its middle on the Atlas - the arrows start from it");
        else
        {
            var heading = cfg.Target is { } t && t != mine.Index ? map[t] : null;
            title = heading is not null
                ? $"Heading for #{heading.Index} {cfg.NameOf(heading.Index) ?? heading.Faction}: {CastleMap.Direction(mine, heading)}, {CastleLook.Count(heading.Commanders)} commanders"
                : $"#{mine.Index} marked · drag the Atlas and the marks follow";
            sub = watched && _castleOffAtlas ? "The marks come back on the Atlas"
                : watched && _castleLost ? $"Looking for {lookingFor} on the screen - drag the Atlas until it shows, or press Mark your castle"
                : !watched && _castleTooNearEdge ? "Mark your castle nearer the middle of the screen, so it is found again after a map"
                : cfg.Square is null ? "The size is a guess: press Set the size if the marks miss the castles"
                : watched ? "Found again by its picture after a map - zoomed in or out? Mark your castle again"
                : "Zoomed in or out, or the marks slid off? Mark your castle again";
        }
        _castleBar!.Show(title, sub, canSize: _castleAnchor is not null && mine is not null, hidden: _castleMarksHidden);
    }

    /// <summary>
    /// The side of the castle's picture kept at the mark.
    /// CLAUDE-CHOICE(castle-sight-piece): a square of 0.3 of a castle square round the castle (96 to 256 dots, in 8s) | IMPLIES: about 168 dots on a game
    /// 2560 wide - the castle and a little of its ground; on his screenshots 96 to 172 found it, 220 and more less well.
    /// </summary>
    static int SightSide(CastleWarConfig cfg, Rect gamePx)
    {
        var square = (cfg.Square ?? CastleWarConfig.DefaultSquare) * gamePx.Width;
        return Math.Clamp((int)Math.Round(0.3 * square / CastleSight.Coarse) * CastleSight.Coarse, 96, 256);
    }

    /// <summary>
    /// The bar's buttons. Round 91: for his castle the screen is kept first (the marks hidden, his pointer on the bar, so no tooltip of the game's over the
    /// castle), on the looking thread; the pick window opens when that is done (OnCastleSight), and the castle's picture is cut from it at his click.
    /// CLAUDE-CHOICE(castle-picture-before-the-pick): the picture of his castle comes from the screen as it was when he pressed "Mark your castle" | IMPLIES:
    /// the pick window shows about a tenth of a second later than before; the Atlas cannot move while the pick window is open (it takes the clicks), so
    /// the castle is where it was; anything the game animates in that moment is in the picture as it was then.
    /// </summary>
    void BeginCastlePick(bool sizing)
    {
        if (_castlePickWindow is not null || _castleBar is null || CastleWarState.Map is null || _castleHolding) return;
        if (sizing || _castleSight is null || GameWindow.ClientRectPx(GameWindow.Find()) is not { } gamePx)
        {
            OpenCastlePick(sizing);
            return;
        }
        _castleMarks?.Hide();
        (_castleHolding, _castleHoldAt, _sightBusy, _sightAskedAt) = (true, DateTime.UtcNow, true, DateTime.UtcNow);
        _castleHeldStamp = ++_sightStamp;
        _castleSight.Post(new CastleSightWatch.Ask(_castleHeldStamp, gamePx, null, 0, null, null, null, 0, false, null, Hold: true));
    }

    /// <summary>One click over the game: his castle (sizing false) or a second castle that measures a square (true).</summary>
    void OpenCastlePick(bool sizing)
    {
        if (_castlePickWindow is not null || _castleBar is null || CastleWarState.Map is not { } map) return;
        var cfg = CastleWarState.Config;
        var mine = cfg.MineOn(map);
        if (mine is null && sizing) return;
        var hwnd = GameWindow.Find();
        if (GameWindow.ClientRectPx(hwnd) is not { } gamePx || GameWindow.ToDips(gamePx, _castleBar) is not { } game) return;
        Castle? other = null;
        string hint;
        string ClickLine(Castle c) => $"Now click the middle of #{c.Index} {cfg.NameOf(c.Index) ?? c.Faction} on the Atlas. Esc or a right click stops.";
        IReadOnlyList<(int, string)>? choices = null;
        if (!sizing && mine is null)
        {
            // No castle yet (his account holds none, and none was picked on the page): the list first - the castles with a name, then a typed number.
            hint = "";
            choices = map.Castles.Where(c => cfg.NameOf(c.Index) is not null).OrderBy(c => c.Index)
                .Select(c => (c.Index, $"#{c.Index} {cfg.NameOf(c.Index)}")).ToList();
        }
        else if (!sizing) hint = ClickLine(mine!);
        else
        {
            if (_castleAnchor is not { } a || SizeCastle(map, mine!, a, gamePx, cfg) is not { } o) return;
            other = o;
            hint = $"Click the middle of #{o.Index} {cfg.NameOf(o.Index) ?? o.Faction}: {CastleMap.Direction(mine!, o)} of yours, {CastleLook.Count(o.Commanders)} commanders. Esc or a right click stops.";
        }
        var pick = _castlePickWindow = choices is null
            ? new CastlePick(game, hint)
            : new CastlePick(game, hint, choices, n => map[n] is { } c ? ClickLine(c) : null);
        pick.Picked += px =>
        {
            _castlePickWindow = null;
            var at = new Point(px.X - gamePx.X, px.Y - gamePx.Y);
            if (!sizing)
            {
                var index = mine?.Index ?? pick.Chosen;
                if (index is { } i)
                {
                    if (cfg.Mine != i)
                    {
                        cfg.Mine = i;
                        CastleWarState.Save();
                    }
                    (_castleAnchor, _castleMarkFor) = (at, i);
                    Log.Info($"Castle arrows: castle #{i} marked on the screen{(mine is null ? " (picked from the list, kept as his castle)" : "")}.");
                    // Round 86: the picture of it (and of the Atlas's tabs), taken once the pick window is gone; the marks wait for it.
                    if (_castleSight is not null)
                    {
                        (_castleTaking, _castleTakeFor, _sightBusy, _sightAskedAt, _sightGameAtAsk) = (true, i, true, DateTime.UtcNow, gamePx);
                        _castleSight.Post(new CastleSightWatch.Ask(++_sightStamp, gamePx, ((int)Math.Round(at.X), (int)Math.Round(at.Y)), SightSide(cfg, gamePx),
                            null, null, null, 0, false, null, HeldStamp: _castleHeldStamp));
                    }
                }
            }
            else if (_castleAnchor is { } anchor && other is not null && mine is not null)
            {
                var share = (at - anchor).Length / CastleMap.Squares(mine, other) / gamePx.Width;
                // CLAUDE-CHOICE(castle-size-sane): a size between 0.02 and 1.5 of the game's width is kept | IMPLIES: a click far off (or on his own castle)
                // is not kept; the old size stays.
                if (share is > 0.02 and < 1.5)
                {
                    cfg.Square = share;
                    CastleWarState.Save();
                    Log.Info($"Castle arrows: one square set to {share:0.###} of the game's width.");
                }
                else Log.Info($"Castle arrows: a square of {share:0.###} of the game's width was not kept.");
            }
            _castleDirty = true;
            _castleHeldStamp = 0;
            CastleNative.SetForegroundWindow(hwnd);
        };
        pick.Stopped += () =>
        {
            _castlePickWindow = null;
            _castleHeldStamp = 0;
            _castleDirty = true;
            CastleNative.SetForegroundWindow(hwnd);
        };
        pick.Show();
        pick.Activate();
    }

    /// <summary>
    /// The castle the size is measured on.
    /// CLAUDE-CHOICE(castle-size-reference): a castle at least 2 squares from his, on the screen by the size used now, one with a known name first, then the
    /// nearest | IMPLIES: from Weylin Stronghold that is Shakari Acropolis (3 left), which he has seen.
    /// </summary>
    static Castle? SizeCastle(CastleMap map, Castle mine, Point anchor, Rect gamePx, CastleWarConfig cfg)
    {
        var square = (cfg.Square ?? CastleWarConfig.DefaultSquare) * gamePx.Width;
        bool OnScreen(Castle c)
        {
            var x = anchor.X + (c.X - mine.X) * square;
            var y = anchor.Y - (c.Y - mine.Y) * square;
            return x > 0 && y > 0 && x < gamePx.Width && y < gamePx.Height;
        }
        return map.Castles.Where(c => c.Index != mine.Index && CastleMap.Squares(mine, c) >= 2)
            .OrderBy(c => OnScreen(c) ? 0 : 1).ThenBy(c => cfg.NameOf(c.Index) is null ? 1 : 0).ThenBy(c => CastleMap.Squares(mine, c)).FirstOrDefault();
    }
}
