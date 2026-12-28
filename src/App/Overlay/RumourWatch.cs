using System.Diagnostics;
using System.Windows;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Overlay;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The Logbook rumours overlay's reads of the screen (round 118), on a thread of its own below normal priority, so the window's thread never waits on them:
/// the Atlas's row of tabs is read first (a few milliseconds), and only when it says the Atlas is up (or the overlay asks for the whole picture anyway) the
/// whole game's picture is read with Windows' text reader and matched against the 20 rumours. Only the screen is read (BitBlt, as the castle arrows do);
/// nothing is sent to the game and its memory is never read.
/// CLAUDE-CHOICE(rumour-read-keeps-matches-only): of a read only the rumours it matched are kept and logged, never the text read | IMPLIES: chat lines,
/// his character's name and other players' names on the screen are read by Windows for that moment and dropped; no read is written anywhere.
/// </summary>
sealed class RumourWatch : IDisposable
{
    /// <summary>A look at the game's picture (GamePx, screen dots). Whole: read the whole picture even when the row of tabs is not read as the Atlas's.
    /// Smaller: the second read of a rest - the whole picture at 0.75 of its size in one read, instead of part by part.</summary>
    public sealed record Ask(int Stamp, Rect GamePx, bool Whole, bool Smaller = false);

    /// <summary>
    /// CLAUDE-CHOICE(rumour-second-read-smaller): the second read of a rest is the whole picture at 0.75 of its size in one read | IMPLIES: the two reads of a
    /// rest see the screen two ways and the panel keeps what either finds. Round 118's check, 12-27: with a made-up pop-up drawn at one place of his Atlas
    /// at 2560 x 1440, the part that held it read "Island Rumours Somethin' fishy. Star" - the "Fallen stars..." line not read at all - while the whole
    /// picture at 0.75 read all three; at 0.5 it read none.
    /// </summary>
    public const double SmallerBy = 0.75;

    /// <summary>Atlas: the row of tabs was read as the Atlas's. Read: the whole picture was read. Found: the rumours in it. Ms: the look's time.
    /// Failed: Windows' reader could not be made or a read failed (Why says it once).</summary>
    public sealed record Answer(int Stamp, bool Atlas, bool Read, IReadOnlyList<(Rumour Rumour, int Count)> Found, double Ms, bool Failed, string Why = "");

    /// <summary>CLAUDE-CHOICE(rumour-read-2s): a read given up after 2 seconds | IMPLIES: a slow read is dropped and the next rest of the pointer reads again.</summary>
    static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    readonly AutoResetEvent _wake = new(false);
    readonly ManualResetEvent _stop = new(false);
    Thread? _thread;
    Ask? _ask;
    Answer? _answer;

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Logbook rumours", Priority = ThreadPriority.BelowNormal };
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
        using var rowGrab = new ScreenGrab();
        using var grab = new ScreenGrab();
        var ocr = WindowsOcr.TryCreate(out var why);
        try
        {
            var handles = new WaitHandle[] { _stop, _wake };
            while (WaitHandle.WaitAny(handles) == 1)
            {
                if (Interlocked.Exchange(ref _ask, null) is not { } ask) continue;
                var clock = Stopwatch.StartNew();
                if (ocr is null)
                {
                    Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, false, false, [], 0, true, why));
                    continue;
                }
                try { Interlocked.Exchange(ref _answer, Look(ask, ocr, rowGrab, grab, clock)); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, false, false, [], clock.Elapsed.TotalMilliseconds, true, ex.Message.TrimEnd('.')));
                }
            }
        }
        finally { ocr?.Dispose(); }
    }

    static Answer Look(Ask ask, WindowsOcr ocr, ScreenGrab rowGrab, ScreenGrab grab, Stopwatch clock)
    {
        var g = ask.GamePx;
        int gx = (int)g.X, gy = (int)g.Y, gw = (int)g.Width, gh = (int)g.Height;
        var row = LogbookRumours.TabRow(gw, gh);
        var rowPicture = rowGrab.Take(gx + row.X, gy + row.Y, row.W, row.H);
        var atlas = rowPicture.Width > 0 && LogbookRumours.AtlasTabs(ocr.Read(rowPicture, ReadTimeout));
        if (!atlas && !ask.Whole) return new Answer(ask.Stamp, false, false, [], clock.Elapsed.TotalMilliseconds, false);
        var whole = grab.Take(gx, gy, gw, gh);
        if (whole.Width == 0) return new Answer(ask.Stamp, atlas, false, [], clock.Elapsed.TotalMilliseconds, false);
        var failed = 0;
        var found = ask.Smaller ? Once(ocr, whole.Scaled(SmallerBy), ref failed) : LogbookRumours.FindInTiles(whole, part => ocr.Read(part, ReadTimeout), out _, out failed);
        if (failed > 0 && found.Count == 0) return new Answer(ask.Stamp, atlas, false, [], clock.Elapsed.TotalMilliseconds, true, $"{failed} read(s) of the screen failed or took over 2 s");
        return new Answer(ask.Stamp, atlas, true, found, clock.Elapsed.TotalMilliseconds, false);
    }

    static IReadOnlyList<(Rumour Rumour, int Count)> Once(WindowsOcr ocr, GrayImage picture, ref int failed)
    {
        var text = ocr.Read(picture, ReadTimeout);
        if (text is null) failed++;
        return LogbookRumours.Find(text);
    }

    /// <summary>Claude's check runs only: the same two reads on a picture from a file (the row of tabs, then the whole picture), with each read's time.</summary>
    public static (bool Atlas, IReadOnlyList<(Rumour Rumour, int Count)> Found, double RowMs, double WholeMs, int Words, string? Why, IReadOnlyList<(Rumour Rumour, int Count)> Parts,
        IReadOnlyList<(Rumour Rumour, int Count)> Smaller, double SmallerMs) LookAt(GrayImage picture)
    {
        using var ocr = WindowsOcr.TryCreate(out var why);
        if (ocr is null) return (false, [], 0, 0, 0, why, [], [], 0);
        var row = LogbookRumours.TabRow(picture.Width, picture.Height);
        var clock = Stopwatch.StartNew();
        var rowPicture = PoE2PriceTool.CastleWar.CastleSight.CutRect(picture, row.X, row.Y, row.W, row.H);
        var atlas = rowPicture is not null && LogbookRumours.AtlasTabs(ocr.Read(rowPicture, ReadTimeout));
        var rowMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var parts = LogbookRumours.FindInTiles(picture, part => ocr.Read(part, ReadTimeout), out var words, out var failed);
        var wholeMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var smaller = Once(ocr, picture.Scaled(SmallerBy), ref failed);
        var smallerMs = clock.Elapsed.TotalMilliseconds;
        var both = LogbookRumours.All.Select(r => (Rumour: r, Count: Math.Max(parts.FirstOrDefault(p => p.Rumour == r).Count, smaller.FirstOrDefault(p => p.Rumour == r).Count)))
            .Where(x => x.Count > 0).ToList();
        return (atlas, both, rowMs, wholeMs, words, failed > 0 ? $"{failed} read(s) failed" : null, parts, smaller, smallerMs);
    }

    /// <summary>Claude's check runs only: one read of a made-up picture, its words whole (never used on a picture of his screen).</summary>
    public static string ReadOnce(GrayImage picture)
    {
        using var ocr = WindowsOcr.TryCreate(out var why);
        return ocr?.Read(picture, ReadTimeout) ?? "(not read: " + why + ")";
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(2500);
        _thread = null;
    }
}
