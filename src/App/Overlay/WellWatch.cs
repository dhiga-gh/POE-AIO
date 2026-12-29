using System.Diagnostics;
using System.Windows;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Overlay;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The desecration tiers overlay's reads of the screen (Dillon 12-29 ~05:45 UTC: "I would love to get like a feature as well to do an overlay for what tier
/// desecrations are"), on a thread of its own below normal priority, as the Logbook overlay's RumourWatch: the whole game's picture is read smaller with
/// Windows' text reader to find "The Well of Souls", and only when it is there the band under the title is read at full size and its options matched
/// (WellOfSouls.LookAt). Only the screen is read (BitBlt); nothing is sent to the game and its memory is never read.
/// CLAUDE-CHOICE(well-read-keeps-matches-only): of a read only the options matched to a modifier are kept and logged, never the other text read |
/// IMPLIES: chat lines, his character's name and other players' names on the screen are read by Windows for that moment and dropped; no read is
/// written anywhere.
/// CLAUDE-CHOICE(well-watch-own-thread): a thread and a reader of its own, not the Logbook overlay's | IMPLIES: with both overlays on, a rest of the
/// pointer can be read twice (the Logbook's only on the Atlas, past its row of tabs); the Logbook overlay's reads are as they were.
/// </summary>
sealed class WellWatch : IDisposable
{
    /// <summary>A look at the game's picture (GamePx, screen dots). Blank: the panel's own place in the game's picture (its dots), painted out before the
    /// read. PreferClass / PreferBase: the last copied item's class and base when it is recent.</summary>
    public sealed record Ask(int Stamp, Rect GamePx, Rect? Blank, string? PreferClass, string? PreferBase);

    /// <summary>The look (null when it failed: Why says it once) and its time.</summary>
    public sealed record Answer(int Stamp, Rect GamePx, WellOfSouls.Look? Look, double Ms, string Why = "")
    {
        public bool Failed => Look is null || Look.Failed;
    }

    /// <summary>CLAUDE-CHOICE(well-read-2s): a read given up after 2 seconds, as the Logbook overlay's | IMPLIES: a slow read is dropped and the next rest
    /// of the pointer reads again.</summary>
    static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    readonly WellOfSouls _matcher;
    readonly AutoResetEvent _wake = new(false);
    readonly ManualResetEvent _stop = new(false);
    Thread? _thread;
    Ask? _ask;
    Answer? _answer;

    public WellWatch(Engine e) => _matcher = new WellOfSouls(e);

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Well of Souls tiers", Priority = ThreadPriority.BelowNormal };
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
        using var grab = new ScreenGrab();
        var ocr = WindowsOcrLines.TryCreate(out var why);
        try
        {
            var handles = new WaitHandle[] { _stop, _wake };
            while (WaitHandle.WaitAny(handles) == 1)
            {
                if (Interlocked.Exchange(ref _ask, null) is not { } ask) continue;
                var clock = Stopwatch.StartNew();
                if (ocr is null)
                {
                    Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, ask.GamePx, null, 0, why));
                    continue;
                }
                try
                {
                    var g = ask.GamePx;
                    var whole = grab.Take((int)g.X, (int)g.Y, (int)g.Width, (int)g.Height);
                    if (whole.Width == 0)
                    {
                        Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, g, null, clock.Elapsed.TotalMilliseconds, "Windows gave no picture of the game"));
                        continue;
                    }
                    (int, int, int, int)? blank = ask.Blank is { } b ? ((int)b.X, (int)b.Y, (int)Math.Ceiling(b.Width), (int)Math.Ceiling(b.Height)) : null;
                    var look = _matcher.LookAt(whole, part => ocr.ReadLines(part, ReadTimeout), blank, ask.PreferClass, ask.PreferBase);
                    Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, g, look, clock.Elapsed.TotalMilliseconds, look.Failed ? "a read of the screen failed or took over 2 s" : ""));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Interlocked.Exchange(ref _answer, new Answer(ask.Stamp, ask.GamePx, null, clock.Elapsed.TotalMilliseconds, ex.Message.TrimEnd('.')));
                }
            }
        }
        finally { ocr?.Dispose(); }
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(2500);
        _thread = null;
    }
}
