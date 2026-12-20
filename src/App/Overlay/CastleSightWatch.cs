using System.Diagnostics;
using System.IO;
using System.Windows;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.CastleWar;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The looks at the game's screen for his marked castle (CastleSight), on a thread of its own, below normal priority, so the window's thread never waits on
/// them. The overlay posts one ask at a time and picks the answer up on a later tick. Only the screen is read (BitBlt, as the Waystone overlay does);
/// nothing is sent to the game and its memory is never read.
/// </summary>
sealed class CastleSightWatch : IDisposable
{
    /// <summary>
    /// Take: the castle's picture round Take (side x side) and the Atlas's row of tabs, from the game's picture. Else a look: the row compared with Row (Bar,
    /// the overlay's own bar, left out), and the castle looked for (Patch) near Near within Radius, or everywhere with Anywhere. All places in the game's
    /// picture's dots, from its top left corner (GamePx).
    /// Round 91 - Hold: the whole game's picture kept on this thread (the screen just before the pick window opens, his pointer on the bar); a Take with
    /// HeldStamp the same as that Hold's Stamp cuts the castle and the tabs from it instead of the screen after his click.
    /// </summary>
    public sealed record Ask(int Stamp, Rect GamePx, (int X, int Y)? Take, int Side, GrayImage? Patch, GrayImage? Row,
        (int X, int Y)? Near, int Radius, bool Anywhere, (int X, int Y, int W, int H)? Bar, bool Hold = false, int HeldStamp = 0);

    /// <summary>Taken: the pictures (null when the castle was too near the edge). Row: how alike the tabs were (NaN when not compared). Seen: the castle's
    /// find, in the game's picture's dots (null when not looked for or nothing found). Held: the answer to a Hold (FromHeld: a Take cut from that picture).</summary>
    public sealed record Answer(int Stamp, GrayImage? TakenPatch, GrayImage? TakenRow, double Row, CastleSight.Seen? Seen, double Ms, bool Held = false,
        bool FromHeld = false);

    readonly AutoResetEvent _wake = new(false);
    readonly ManualResetEvent _stop = new(false);
    Thread? _thread;
    Ask? _ask;
    Answer? _answer;
    bool _warned;
    /// <summary>Round 91: the game's picture from before the pick (a copy: the grab reuses its memory), and the Hold that took it. Only this thread uses them.</summary>
    GrayImage? _held;
    int _heldStamp;

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Castle sight", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Post(Ask ask)
    {
        Volatile.Write(ref _ask, ask);
        _wake.Set();
    }

    public Answer? TakeAnswer() => Interlocked.Exchange(ref _answer, null);

    void Run()
    {
        ScreenGrab.PerMonitorThread();
        // Two grabs: the row and the castle's part are different sizes, and each grab keeps its memory for its own size.
        using var rowGrab = new ScreenGrab();
        using var grab = new ScreenGrab();
        var handles = new WaitHandle[] { _stop, _wake };
        while (WaitHandle.WaitAny(handles) == 1)
        {
            if (Interlocked.Exchange(ref _ask, null) is not { } ask) continue;
            var clock = Stopwatch.StartNew();
            try
            {
                // The pick window's last frame gone from the screen before the castle's picture is taken (a stop ends the wait) - not needed when it is cut
                // from the picture held from before the pick. Before a Hold, the marks' hiding reaches the screen.
                if (ask.Take is not null && !HeldFor(ask) && _stop.WaitOne(150)) break;
                if (ask.Hold && _stop.WaitOne(60)) break;
                Interlocked.Exchange(ref _answer, Look(ask, rowGrab, grab, clock));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!_warned) Log.Warn("Castle arrows: a look at the screen failed (" + ex.Message.TrimEnd('.') + ").");
                _warned = true;
                Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, null, null, double.NaN, null, clock.Elapsed.TotalMilliseconds));
            }
        }
    }

    /// <summary>The held picture is the one this Take asks for, and the game is still that size.</summary>
    bool HeldFor(Ask ask) =>
        ask.HeldStamp != 0 && _held is { } h && _heldStamp == ask.HeldStamp && h.Width == (int)ask.GamePx.Width && h.Height == (int)ask.GamePx.Height;

    Answer Look(Ask ask, ScreenGrab rowGrab, ScreenGrab grab, Stopwatch clock)
    {
        var g = ask.GamePx;
        int gx = (int)g.X, gy = (int)g.Y, gw = (int)g.Width, gh = (int)g.Height;
        var row = CastleSight.AtlasRow(gw, gh);
        if (ask.Hold)
        {
            // Round 91 - Dillon 12-20 (round 90 in game): "I'm trying to mark a castle that clearly is the wrong distance, and then also it's just jumping
            // all over the page." The picture taken after his click held the game's own tooltip (his pointer rests on the castle), not the castle: the
            // screen is kept now, before the pick window opens, and the castle is cut from it at his click.
            var whole = grab.Take(gx, gy, gw, gh);
            (_held, _heldStamp) = whole.Width == 0 ? (null, 0) : (new GrayImage((byte[])whole.Pixels.Clone(), whole.Width, whole.Height), ask.Stamp);
            return new Answer(ask.Stamp, null, null, double.NaN, null, clock.Elapsed.TotalMilliseconds, Held: _held is not null);
        }
        if (ask.Take is { } at)
        {
            var fromHeld = HeldFor(ask);
            var screen = fromHeld ? _held! : grab.Take(gx, gy, gw, gh);
            (_held, _heldStamp) = (null, 0);
            if (screen.Width == 0) return new Answer(ask.Stamp, null, null, double.NaN, null, clock.Elapsed.TotalMilliseconds);
            var patch = CastleSight.Cut(screen, at.X, at.Y, ask.Side);
            var rowPicture = CastleSight.CutRect(screen, row.X, row.Y, row.W, row.H);
            return new Answer(ask.Stamp, patch, rowPicture, double.NaN, null, clock.Elapsed.TotalMilliseconds, FromHeld: fromHeld);
        }
        var alike = double.NaN;
        if (ask.Row is { } kept && kept.Width == row.W && kept.Height == row.H)
        {
            var now = rowGrab.Take(gx + row.X, gy + row.Y, row.W, row.H);
            (int, int, int, int)? skip = ask.Bar is { } b ? (b.X - row.X, b.Y - row.Y, b.W, b.H) : null;
            if (now.Width > 0) alike = CastleSight.Alike(now, kept, skip);
        }
        CastleSight.Seen? seen = null;
        if (ask.Patch is { } p)
        {
            if (ask.Anywhere)
            {
                var screen = grab.Take(gx, gy, gw, gh);
                if (screen.Width > 0) seen = CastleSight.Find(screen, p);
            }
            else if (ask.Near is { } n)
            {
                // Only the part round where it should be.
                var reach = ask.Radius + p.Width / 2 + CastleSight.Coarse * 2;
                int left = Math.Max(0, n.X - reach), top = Math.Max(0, n.Y - reach);
                int right = Math.Min(gw, n.X + reach), bottom = Math.Min(gh, n.Y + reach);
                if (right - left >= p.Width && bottom - top >= p.Height)
                {
                    var part = grab.Take(gx + left, gy + top, right - left, bottom - top);
                    if (part.Width > 0 && CastleSight.Find(part, p, n.X - left, n.Y - top, ask.Radius) is { } s)
                        seen = s with { X = s.X + left, Y = s.Y + top };
                }
            }
        }
        return new Answer(ask.Stamp, null, null, alike, seen, clock.Elapsed.TotalMilliseconds);
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(500);
        _thread = null;
    }
}

/// <summary>
/// His castle's picture kept between launches (data/castle-war/mark.bin): which castle, how big the game's picture was, the castle with the ground round it,
/// and the Atlas's row of tabs, as brightness. Dillon 12-20: "it just doesn't remember from the last time I was on there where we are."
/// </summary>
static class CastleMarkStore
{
    // CLAUDE-CHOICE(castle-old-pictures-dropped): round 91 writes "CWM3"; a "CWM2" picture (rounds 86-90, taken after his click, with the game's tooltip
    // over the castle) is not used | IMPLIES: after round 91 goes in he presses "Mark your castle" once; until then the marks follow drags only.
    const int Magic = 0x334D5743, Before91 = 0x324D5743; // "CWM3", "CWM2"

    static string FilePath => Paths.Data("castle-war", "mark.bin");

    public sealed record Kept(int Index, int GameWidth, int GameHeight, GrayImage Patch, GrayImage Row);

    public static Kept? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            using var r = new BinaryReader(File.OpenRead(FilePath));
            var magic = r.ReadInt32();
            if (magic == Before91)
                Log.Info("Castle arrows: the castle's picture kept before round 91 is not used (it held the game's tooltip, not the castle); press Mark your castle once.");
            if (magic != Magic) return null;
            int index = r.ReadInt32(), gw = r.ReadInt32(), gh = r.ReadInt32();
            var patch = ReadPicture(r);
            var row = ReadPicture(r);
            return patch is null || row is null ? null : new Kept(index, gw, gh, patch, row);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    static GrayImage? ReadPicture(BinaryReader r)
    {
        int w = r.ReadInt32(), h = r.ReadInt32();
        if (w <= 0 || h <= 0 || w > 4096 || h > 1024) return null;
        var pixels = r.ReadBytes(w * h);
        return pixels.Length == w * h ? new GrayImage(pixels, w, h) : null;
    }

    public static void Save(Kept kept)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            using var w = new BinaryWriter(File.Create(FilePath));
            w.Write(Magic);
            w.Write(kept.Index);
            w.Write(kept.GameWidth);
            w.Write(kept.GameHeight);
            foreach (var p in new[] { kept.Patch, kept.Row })
            {
                w.Write(p.Width);
                w.Write(p.Height);
                w.Write(p.Pixels);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Castle arrows: the castle's picture was not kept (" + ex.Message.TrimEnd('.') + ")."); }
    }

    /// <summary>The kept picture is no longer his castle's (a new mark too near the edge of the screen): the file goes, so it is not looked for after a restart.</summary>
    public static void Forget()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Castle arrows: the old castle picture was not removed (" + ex.Message.TrimEnd('.') + ")."); }
    }
}
