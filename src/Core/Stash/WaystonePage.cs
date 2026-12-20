using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.Stash;

/// <summary>A picture as brightness only, 0 to 255, row after row: the game's left part as it is on the screen.</summary>
public sealed record GrayImage(byte[] Pixels, int Width, int Height)
{
    /// <summary>The picture at another size: each new dot is the average of the ones it covers.</summary>
    public GrayImage Scaled(double by)
    {
        if (Math.Abs(by - 1) < 1e-6) return this;
        int w = Math.Max(1, (int)Math.Round(Width * by)), h = Math.Max(1, (int)Math.Round(Height * by));
        // Across first, then down; each new dot covers [i / by, (i + 1) / by) of the old ones, the end ones in part.
        var across = new float[w * Height];
        for (var x = 0; x < w; x++)
        {
            double from = x / by, to = Math.Min(Width, (x + 1) / by);
            for (var y = 0; y < Height; y++)
            {
                double sum = 0, weight = 0;
                for (var i = (int)from; i < Width && i < to; i++)
                {
                    var part = Math.Min(to, i + 1) - Math.Max(from, i);
                    sum += part * Pixels[y * Width + i];
                    weight += part;
                }
                across[y * w + x] = weight > 0 ? (float)(sum / weight) : 0;
            }
        }
        var made = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            double from = y / by, to = Math.Min(Height, (y + 1) / by);
            for (var x = 0; x < w; x++)
            {
                double sum = 0, weight = 0;
                for (var i = (int)from; i < Height && i < to; i++)
                {
                    var part = Math.Min(to, i + 1) - Math.Max(from, i);
                    sum += part * across[i * w + x];
                    weight += part;
                }
                made[y * w + x] = weight > 0 ? (byte)Math.Clamp(Math.Round(sum / weight), 0, 255) : (byte)0;
            }
        }
        return new GrayImage(made, w, h);
    }

    /// <summary>Nearly all of it black: the screen was not given (a game in exclusive full screen).</summary>
    public bool IsBlack => Pixels.Length == 0 || Pixels.Count(p => p > 8) < Pixels.Length / 200;
}

/// <summary>Where the page's grid is, in dots of the game's own picture (its top left corner is 0, 0): the first slot's corner and a slot's size. Filled says,
/// slot by slot (row after row), whether something seems to lie in it; its length gives the rows. Empty: the slots plainly empty, which the read passes by;
/// null: every slot is tried.</summary>
public sealed record PageGrid(double X, double Y, double Pitch, IReadOnlyList<bool> Filled)
{
    public IReadOnlyList<bool>? Empty { get; init; }
    public int Rows => Filled.Count / WaystonePage.Columns;
    public (int X, int Y) Centre(int column, int row) => ((int)Math.Round(X + (column + 0.5) * Pitch), (int)Math.Round(Y + (row + 0.5) * Pitch));
    public bool FilledAt(int column, int row) => Filled[row * WaystonePage.Columns + column];
}

/// <summary>A look at the screen: the grid, or why there is none (for the log), and how clear its lines were (1: every line whole).</summary>
public sealed record PageLook(PageGrid? Grid, string Said);

/// <summary>One slot's copied text.</summary>
public sealed record PageCopy(int Column, int Row, string Text);

public enum PageStop { None, MouseMoved, Escape, GameNotInFront, NothingCopied, KeysRefused }

/// <summary>A read of the page: what was copied, the slots that seem filled but gave nothing, why it stopped early, how long it took.</summary>
public sealed record PageRead(IReadOnlyList<PageCopy> Copies, IReadOnlyList<(int Column, int Row)> Missed, PageStop Stop, TimeSpan Took);

/// <summary>
/// The mouse, the keyboard and the clipboard, as a page's read uses them: the real ones are the app's (src/App/Game/PageHands.cs), a check's are made up
/// (src/Cli/WaystoneCheck.cs). There is no click and no other key in it, so a read cannot move or use an item.
/// </summary>
public interface IPageHands
{
    /// <summary>The game's window is the one in front.</summary>
    bool InFront { get; }
    /// <summary>He pressed Esc since the read began.</summary>
    bool StopAsked { get; }
    /// <summary>Where the mouse is, in dots of the game's picture; null when Windows does not say.</summary>
    (int X, int Y)? Cursor { get; }
    void MoveTo(int x, int y);
    /// <summary>Goes up whenever anything is put on the clipboard.</summary>
    uint ClipboardCount { get; }
    /// <summary>One Ctrl+C; false when Windows did not take it.</summary>
    bool SendCopy();
    /// <summary>The clipboard's text; null when it has none or another program holds it.</summary>
    string? ClipboardText();
    void Wait(int ms);
    /// <summary>The time since the read began.</summary>
    TimeSpan Now { get; }
}

/// <summary>
/// The open page of his Waystones tab, read with the mouse (round 60). Dillon 12-17 00:46 UTC: "Small note i cant make my waystone tab public so can we
/// write a script to go and use my mouse to copy them all" / "it would be all on a given page" / "like this one page" (his picture: tier XV, page 1).
/// His earlier words on it: 12-05 20:00 "push a button and get like it just mouses over everything and then just runs it on the side"; 20:25 "I guess I
/// don't super care if we're breaking GGG's rules around these macros."
/// Find looks for the page's 12 x 8 grid on a picture of the game; Sweep puts the mouse on each slot and copies it with Ctrl+C; ToTab makes a stash tab.
/// CLAUDE-CHOICE(waystone-page-open-only): the one page that is open is read; no tier and no page number is clicked | IMPLIES: his tier XV has 6 pages, so
/// he opens each and presses the button again; each is a tab of its own.
/// CLAUDE-CHOICE(waystone-page-seen-first): the mouse moves only once the page's grid is seen on the screen | IMPLIES: with another tab open nothing is
/// moved or copied, and the app says the page was not found.
/// </summary>
public static class WaystonePage
{
    public const int Columns = 12, Rows = 8;

    // ---------- finding the grid ----------

    /// <summary>The share of the game's height, from its left edge, the stash panel takes: the part of the screen that is looked at.</summary>
    public const double PanelWidth = 0.62;

    // MEASURED on his picture of 12-17 (the game at a height of 1440): the first slot's corner at 53, 457, a slot 64.75 wide and high, thin bright lines
    // between the slots. The game sizes its panels by its height alone, so a slot is 64.75 / 1440 of any height; 5% either way is looked at.
    const int Height = 1440;
    const double Pitch = 64.75, PitchPlay = 3.25;

    /// <summary>Looks for the page's grid on a picture of the game's left part. gameHeight: the height of the whole game picture, in the same dots.</summary>
    public static PageLook Find(GrayImage picture, int gameHeight)
    {
        if (picture.IsBlack) return new PageLook(null, "the picture of the game is black");
        var scale = Height / (double)gameHeight;
        var g = picture.Scaled(scale);
        if (g.Width < (Columns + 1) * Pitch || g.Height < 16 * Pitch) return new PageLook(null, $"the picture is too small ({picture.Width} x {picture.Height} of a game {gameHeight} high)");

        var (w, h) = (g.Width, g.Height);
        var (down, across) = LineSums(g);
        // The best of the line's own dot and the ones beside it, as a line falls between two dots.
        double Down(double at, double from, double to) => Share(down, at, from, to, w, h);
        double Across(double at, double from, double to) => Share(across, at, from, to, h, w);

        // The columns first, on a stretch of rows that lies inside the grid wherever it begins: the 11 lines between the 12 columns.
        double bestX = 0, bestPitch = 0, bestColumns = -1;
        for (var pitch = Pitch - PitchPlay; pitch <= Pitch + PitchPlay; pitch += 0.125)
            for (var x0 = 0.5 * pitch; x0 <= 1.15 * pitch; x0 += 0.5)
            {
                double sum = 0;
                for (var k = 1; k < Columns; k++) sum += Down(x0 + k * pitch, 8.4 * Pitch, 14.2 * Pitch);
                if (sum <= bestColumns) continue;
                (bestX, bestPitch, bestColumns) = (x0, pitch, sum);
            }
        var columnsSeen = Enumerable.Range(1, Columns - 1).Count(k => Down(bestX + k * bestPitch, 8.4 * Pitch, 14.2 * Pitch) >= Clear);

        // Then the rows: the 7 lines between the 8 rows, and the column lines running through every row (so a grid one row off does not pass).
        double bestY = 0, bestRows = -1, bestThrough = 0;
        for (var y0 = 6.2 * bestPitch; y0 <= 8.4 * bestPitch && y0 + Rows * bestPitch < h; y0 += 0.5)
        {
            double sum = 0, through = 1;
            for (var k = 1; k < Rows; k++) sum += Across(y0 + k * bestPitch, bestX, bestX + Columns * bestPitch);
            for (var r = 0; r < Rows; r++)
            {
                double row = 0;
                for (var k = 1; k < Columns; k++) row += Down(bestX + k * bestPitch, y0 + (r + 0.12) * bestPitch, y0 + (r + 0.88) * bestPitch);
                through = Math.Min(through, row / (Columns - 1));
            }
            if (sum / (Rows - 1) + through <= bestRows) continue;
            (bestY, bestRows, bestThrough) = (y0, sum / (Rows - 1) + through, through);
        }
        var rowsSeen = Enumerable.Range(1, Rows - 1).Count(k => Across(bestY + k * bestPitch, bestX, bestX + Columns * bestPitch) >= Clear);
        // ... and the row lines running through every column, so a grid one column off does not pass either.
        var bestDown = Enumerable.Range(0, Columns).Min(c => Enumerable.Range(1, Rows - 1).Average(k => Across(bestY + k * bestPitch, bestX + (c + 0.12) * bestPitch, bestX + (c + 0.88) * bestPitch)));
        // A grid of half the size (a quad tab) has lines through the middle of each slot too.
        var halves = Enumerable.Range(0, Columns).Average(k => Down(bestX + (k + 0.5) * bestPitch, 8.4 * Pitch, 14.2 * Pitch));

        var said = $"slot {bestPitch:0.00} at {bestX:0.0}, {bestY:0.0} (a height of {Height}); lines seen: {columnsSeen} of {Columns - 1} columns, {rowsSeen} of {Rows - 1} rows, the faintest row {bestThrough:0.00} and column {bestDown:0.00}, half slots {halves:0.00}";
        if (columnsSeen < Columns - 2 || rowsSeen < Rows - 2 || bestThrough < 0.5 || bestDown < 0.5 || halves >= Clear) return new PageLook(null, said);

        // A slot with something in it is brighter in its middle than an empty one (39 against 4 on his picture).
        var means = new double[Columns * Rows];
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Columns; c++)
            {
                double sum = 0;
                var n = 0;
                for (var y = (int)(bestY + (r + 0.2) * bestPitch); y < bestY + (r + 0.8) * bestPitch; y++)
                    for (var x = (int)(bestX + (c + 0.2) * bestPitch); x < bestX + (c + 0.8) * bestPitch; x++, n++) sum += g.Pixels[y * w + x];
                means[r * Columns + c] = sum / Math.Max(1, n);
            }
        var brightest = means.Max();
        var filled = means.Select(m => m >= 15 && m >= brightest * 0.35).ToList();
        return new PageLook(new PageGrid(bestX / scale, bestY / scale, bestPitch / scale, filled), $"{said}; {filled.Count(f => f)} slots seem filled");
    }

    /// <summary>Where a thin line runs down (or across): a dot or its neighbour brighter than the dots 3 and 4 away on both sides. Summed up from the top (from the
    /// left), so the share of a stretch that is line is two look-ups.</summary>
    static (int[,] Down, int[,] Across) LineSums(GrayImage g)
    {
        const int Over = 4;
        var (w, h) = (g.Width, g.Height);
        var down = new int[w, h + 1];
        var across = new int[h, w + 1];
        for (var x = 0; x < w; x++)
            for (var y = 0; y < h; y++)
                down[x, y + 1] = down[x, y] + (x >= 4 && x + 3 < w
                    && Math.Max(g.Pixels[y * w + x - 1], g.Pixels[y * w + x]) >= Math.Max(g.Pixels[y * w + x - 4], g.Pixels[y * w + x + 3]) + Over ? 1 : 0);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                across[y, x + 1] = across[y, x] + (y >= 4 && y + 3 < h
                    && Math.Max(g.Pixels[(y - 1) * w + x], g.Pixels[y * w + x]) >= Math.Max(g.Pixels[(y - 4) * w + x], g.Pixels[(y + 3) * w + x]) + Over ? 1 : 0);
        return (down, across);
    }

    /// <summary>The share of a line that must be seen for it to count: a slot line shows 0.9, the pictures between them at most 0.5 (his picture).</summary>
    const double Clear = 0.7;

    // ---------- round 80: an ordinary stash tab ----------

    /// <summary>What a look's words say when the grid found has lines through the middle of its slots.</summary>
    public const string QuadWords = "a quad tab";

    /// <summary>
    /// Looks for an ordinary stash tab's grid of 12 x 12 slots (round 80). Dillon 12-19 19:27 UTC: "Okay, it failed just because I moved them all into a tab to make
    /// it easier for you to price check like multiple. So we need to be able to support that. Just like a regular tab. We don't support quads, but like a regular
    /// tab would be good."
    /// VERIFIED in his log 12-19 12:26:08 (his tab of tablets, three presses): the shop's look found its 12 columns of 70.15 at 22.4 (121 of 132 lines down) but only
    /// 49 of 132 lines across, looking for the rows within 14 dots of the shop's 214.5: the tab's rows lie elsewhere. So the rows are looked for down a wide stretch.
    /// CLAUDE-CHOICE(stash-tab-rows-anywhere): the grid's top is looked for from 140 to 340 dots of a game 1440 high and its left side from 6 to 50 (its slot: see
    /// stash-tab-slot-size) | IMPLIES: a tab inside a folder or not is found alike; a grid that starts outside those is not.
    /// CLAUDE-CHOICE(stash-tab-lines-hidden): 9 of the 11 lines each way must be seen, as items of several slots hide the lines inside them (the Waystone page asks
    /// 10) | IMPLIES: a tab packed with big items may not be found; one of tablets, rings or currency is.
    /// CLAUDE-CHOICE(stash-tab-no-quads): a grid with lines through the middle of its slots (a quad tab: 24 x 24 of half the size) is not read, and the note says so.
    /// </summary>
    public static PageLook FindStash(GrayImage picture, int gameHeight)
    {
        if (picture.IsBlack) return new PageLook(null, "the picture of the game is black");
        const int Side = 12;
        const double P = 70.15, Top = 140, Bottom = 340, Left = 6, Right = 50, Least = 0.35;
        var scale = Height / (double)gameHeight;
        var g = picture.Scaled(scale);
        if (g.Width < Left + Side * P + 8 || g.Height < Bottom + Side * P + 4) return new PageLook(null, $"the picture is too small ({picture.Width} x {picture.Height} of a game {gameHeight} high)");
        var (w, h) = (g.Width, g.Height);
        var (down, across) = LineSums(g);
        double Down(double at, double from, double to) => Share(down, at, from, to, w, h);
        double Across(double at, double from, double to) => Share(across, at, from, to, h, w);
        // A stretch down that lies inside the grid wherever its top is.
        const double From = Bottom + 0.2 * P, To = Top + (Side - 0.2) * P;

        // CLAUDE-CHOICE(stash-tab-slot-size): the slot is the shop's, 70.15 of a game 1440 high, not looked for - the game sizes its panels by its height alone, and
        // the shop's look at that size saw 121 of the 132 stretches of line down on his tab (12-19) | IMPLIES: the place is found to a dot; a picture of the game
        // drawn at another size is not read (the Waystone page looks for its size, as its picture's was measured).
        // The game's lines are a few dots thick, so many places fit about as well: the middle of those that do (as WaystoneTabEye.Look).
        static double Middle(double from, double to, double step, Func<double, double> score)
        {
            var all = new List<(double At, double Score)>();
            for (var at = from; at <= to; at += step) all.Add((at, score(at)));
            if (all.Count == 0) return double.NaN;
            var most = all.Max(a => a.Score);
            var top = all.FindIndex(a => a.Score >= most - 1e-9);
            var last = top;
            while (last + 1 < all.Count && all[last + 1].Score >= most * 0.97) last++;
            while (top > 0 && all[top - 1].Score >= most * 0.97) top--;
            return (all[top].At + all[last].At) / 2;
        }
        const double bestPitch = P;
        var bestX = Middle(Left, Math.Min(Right, w - 4 - Side * P), 0.25, x0 => Enumerable.Range(1, Side - 1).Sum(k => Down(x0 + k * P, From, To)));
        if (double.IsNaN(bestX)) return new PageLook(null, "no room for a grid of 12 columns");
        var columnsSeen = Enumerable.Range(1, Side - 1).Count(k => Down(bestX + k * bestPitch, From, To) >= Clear);

        // The rows: the 11 lines between the 12 rows, and the column lines running through every row - a grid one row off has a row outside it, where they are not.
        double Through(double y0)
        {
            var through = 1.0;
            for (var r = 0; r < Side; r++)
            {
                double row = 0;
                for (var k = 1; k < Side; k++) row += Down(bestX + k * P, y0 + (r + 0.12) * P, y0 + (r + 0.88) * P);
                through = Math.Min(through, row / (Side - 1));
            }
            return through;
        }
        var bestY = Middle(Top, Math.Min(Bottom, h - 1 - Side * P), 0.25,
            y0 => Enumerable.Range(1, Side - 1).Average(k => Across(y0 + k * P, bestX, bestX + Side * P)) + Through(y0));
        if (double.IsNaN(bestY)) return new PageLook(null, "no room for a grid of 12 rows");
        var bestThrough = Through(bestY);
        var rowsSeen = Enumerable.Range(1, Side - 1).Count(k => Across(bestY + k * bestPitch, bestX, bestX + Side * bestPitch) >= Clear);
        // ... the row lines running through every column, so a grid one column off does not pass either; and a quad tab's lines through the slots' middles.
        var bestDown = Enumerable.Range(0, Side).Min(c => Enumerable.Range(1, Side - 1).Average(k => Across(bestY + k * bestPitch, bestX + (c + 0.12) * bestPitch, bestX + (c + 0.88) * bestPitch)));
        var halves = Enumerable.Range(0, Side).Average(k => Down(bestX + (k + 0.5) * bestPitch, bestY + 0.2 * bestPitch, bestY + (Side - 0.2) * bestPitch));
        var halvesAcross = Enumerable.Range(0, Side).Average(k => Across(bestY + (k + 0.5) * bestPitch, bestX + 0.2 * bestPitch, bestX + (Side - 0.2) * bestPitch));

        var said = $"slot {bestPitch:0.00} at {bestX:0.0}, {bestY:0.0} (a height of {Height}); lines seen: {columnsSeen} of {Side - 1} columns, {rowsSeen} of {Side - 1} rows, the faintest row {bestThrough:0.00} and column {bestDown:0.00}, half slots {halves:0.00} and {halvesAcross:0.00}";
        if (columnsSeen < Side - 3 || rowsSeen < Side - 3 || bestThrough < Least || bestDown < Least) return new PageLook(null, said);
        if (halves >= Clear && halvesAcross >= Clear) return new PageLook(null, $"{said}: {QuadWords}");

        var means = new double[Side * Side];
        for (var r = 0; r < Side; r++)
            for (var c = 0; c < Side; c++)
            {
                double sum = 0;
                var n = 0;
                for (var y = (int)(bestY + (r + 0.2) * bestPitch); y < bestY + (r + 0.8) * bestPitch; y++)
                    for (var x = (int)(bestX + (c + 0.2) * bestPitch); x < bestX + (c + 0.8) * bestPitch; x++, n++) sum += g.Pixels[y * w + x];
                means[r * Side + c] = sum / Math.Max(1, n);
            }
        var filled = means.Select(m => m >= 12).ToList();
        return new PageLook(new PageGrid(bestX / scale, bestY / scale, bestPitch / scale, filled), $"{said}; {filled.Count(f => f)} slots seem filled");
    }

    static double Share(int[,] sums, double at, double from, double to, int lines, int length)
    {
        int a = Math.Clamp((int)Math.Round(from), 0, length), b = Math.Clamp((int)Math.Round(to), 0, length);
        if (b <= a) return 0;
        var best = 0;
        var middle = (int)Math.Round(at);
        for (var i = middle - 1; i <= middle + 1; i++)
            if (i >= 0 && i < lines) best = Math.Max(best, sums[i, b] - sums[i, a]);
        return best / (double)(b - a);
    }

    // ---------- reading the slots ----------

    // MEASURED 12-06 in his log (the Alt overlay's copies): the game answers a Ctrl+C in 43 to 57 ms.
    // CLAUDE-CHOICE(waystone-page-pace): 35 ms on the slot (a little more each time the game turns out to have seen the mouse late), then up to 130 ms for
    // the copy; a slot that seems filled and gave none is copied once more and waited for up to 1.2 s with the mouse still on it, so a late answer is never
    // taken for the next slot's, and tried again at the end | IMPLIES: a full page takes about 10 seconds; an empty slot is tried too (130 ms), so one that
    // only looks empty is not lost.
    const int Rest = 35, RestMore = 15, RestMost = 110, Answer = 130, SecondAnswer = 1200, LastRest = 120;

    /// <summary>Round 77: how long a slot that looks empty waits for its copy (130 ms before). Dillon 12-18 15:17 UTC: "This is like when with the cursor, when
    /// it's hovering over a blank space, it takes such a considerable amount longer because it's waiting for a pop-up. But we can make it a bit faster, I think,
    /// because the pop-up's pretty instant." (his page of one Waystone took 16.2 s, 95 slots tried at about 170 ms each).
    /// CLAUDE-CHOICE(waystone-empty-wait): 75 ms, as the game answers a Ctrl+C in 43 to 57 ms (MEASURED 12-06) | IMPLIES: a page of one Waystone takes about
    /// 11 seconds where it took 16; a Waystone in a slot that only looks empty and answers later than 75 ms is not copied.
    /// Round 87: a slot plainly empty (darker than WaystoneTabEye.Nothing) is passed by on every page, the Waystone page too (PageFinder); this wait is left
    /// for a slot that seems empty but is not plainly so.</summary>
    const int EmptyAnswer = 75;

    /// <summary>How far the mouse may be from where it was put, as a share of a slot, before the read stops: he is using it. Less than half, so after a small
    /// nudge it still rests on the slot being copied.</summary>
    const double Nudge = 0.4;

    /// <summary>
    /// Puts the mouse on each slot, to the right on one row and back on the next, and copies what is there. It stops when he moves the mouse, presses
    /// Esc, or the game's window is not the one in front, and when the first three slots that seem filled give nothing.
    /// size (round 64, the shop): how many slots the copied item takes, null when that is not known. The slots are then read from the left in every row, so
    /// an item is copied at its first slot and its others are passed by; one of unknown size is told by the same text beside or above it.
    /// </summary>
    public static PageRead Sweep(PageGrid grid, IPageHands hands, Action<int, int>? progress = null, Func<string, (int W, int H)?>? size = null)
    {
        var copies = new Dictionary<(int Column, int Row), string>();
        var texts = new Dictionary<(int Column, int Row), string>();
        var lies = new HashSet<(int Column, int Row)>(); // the other slots of items already copied
        var missed = new List<(int Column, int Row)>();
        (int X, int Y)? put = null;
        var stop = PageStop.None;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var settle = Rest;
        var nudge = grid.Pitch * Nudge;

        bool Stopped()
        {
            if (stop != PageStop.None) return true;
            if (hands.StopAsked) stop = PageStop.Escape;
            else if (!hands.InFront) stop = PageStop.GameNotInFront;
            else if (put is { } p && hands.Cursor is { } c && (Math.Abs(c.X - p.X) > nudge || Math.Abs(c.Y - p.Y) > nudge)) stop = PageStop.MouseMoved;
            return stop != PageStop.None;
        }

        // One Ctrl+C and its answer: the text on the clipboard once its count has gone past "since".
        string? Copy(uint since, int wait)
        {
            if (!hands.SendCopy()) { stop = PageStop.KeysRefused; return null; }
            var until = hands.Now + TimeSpan.FromMilliseconds(wait);
            while (hands.Now < until)
            {
                hands.Wait(4);
                if (hands.ClipboardCount != since && hands.ClipboardText() is { Length: > 0 } text) return text;
            }
            return null;
        }

        string? Read((int Column, int Row) slot, int rest, int answer, int second)
        {
            var at = grid.Centre(slot.Column, slot.Row);
            hands.MoveTo(at.X, at.Y);
            put = at;
            hands.Wait(rest);
            if (Stopped()) return null;
            var since = hands.ClipboardCount;
            var text = Copy(since, answer);
            if (text is null && second > 0 && !Stopped()) text = Copy(since, second);
            // A text an earlier slot gave: the game had not yet seen the mouse on this one, or an answer came late, or two Waystones are alike - copied
            // again after a longer rest, and then it counts.
            if (text is not null && seen.Contains(text) && !Stopped())
            {
                hands.Wait(80);
                text = Copy(hands.ClipboardCount, SecondAnswer);
                if (text is not null && !seen.Contains(text)) settle = Math.Min(RestMost, settle + RestMore);
            }
            if (text is not null) seen.Add(text);
            return text;
        }

        // Whether the text is the item beside or above, reaching into this slot; a new item's other slots are kept.
        bool Same((int Column, int Row) slot, string text)
        {
            if (size is null) return false;
            var takes = size(text);
            texts[slot] = text;
            if (takes != (1, 1) && (texts.GetValueOrDefault((slot.Column - 1, slot.Row)) == text || texts.GetValueOrDefault((slot.Column, slot.Row - 1)) == text)) return true;
            if (takes is { } s)
                for (var y = 0; y < s.H; y++)
                    for (var x = 0; x < s.W; x++) lies.Add((slot.Column + x, slot.Row + y));
            return false;
        }

        var slots = Enumerable.Range(0, grid.Rows).SelectMany(r => Enumerable.Range(0, Columns).Select(c => (Column: size is not null || r % 2 == 0 ? c : Columns - 1 - c, Row: r))).ToList();
        var done = 0;
        foreach (var slot in slots)
        {
            if (Stopped()) break;
            if (lies.Contains(slot) || grid.Empty is { } empty && empty[slot.Row * Columns + slot.Column])
            {
                progress?.Invoke(++done, copies.Count);
                continue;
            }
            var filled = grid.FilledAt(slot.Column, slot.Row);
            var text = Read(slot, settle, filled ? Answer : EmptyAnswer, filled ? SecondAnswer : 0);
            if (stop != PageStop.None) break;
            if (text is not null && !Same(slot, text)) copies[slot] = text;
            else if (text is null && filled) missed.Add(slot);
            if (copies.Count == 0 && missed.Count >= 3) stop = PageStop.NothingCopied;
            progress?.Invoke(++done, copies.Count);
        }
        foreach (var slot in missed.ToList())
        {
            if (Stopped()) break;
            if (lies.Contains(slot)) { missed.Remove(slot); continue; }
            if (Read(slot, LastRest, SecondAnswer, 0) is not { } text || stop != PageStop.None) continue;
            if (!Same(slot, text)) copies[slot] = text;
            missed.Remove(slot);
        }
        return new PageRead(copies.OrderBy(c => c.Key.Row).ThenBy(c => c.Key.Column).Select(c => new PageCopy(c.Key.Column, c.Key.Row, c.Value)).ToList(), missed, stop, hands.Now);
    }

    // ---------- the tab ----------

    /// <summary>Which page the copies come from, by what most of them are: a page of Waystones and one of tablets look alike but for what stands above the grid.
    /// The shop stays the shop, whatever lies in it.</summary>
    public static PageKind KindOf(IReadOnlyList<PageCopy> copies, PageKind seen)
    {
        if (seen is PageKind.Shop or PageKind.Stash) return seen; // round 80: an ordinary tab stays one, whatever lies in it (its 12 rows)
        var tablets = copies.Count(c => TabletStats.IsTabletCopy(c.Text));
        return tablets * 2 > copies.Count ? PageKind.Tablets : seen == PageKind.Tablets && tablets == 0 && copies.Count > 0 ? PageKind.Waystones : seen;
    }

    /// <summary>The slots an item takes, from its copied text (the read of the shop asks it); null when its base is not known. Safe on any thread: it only
    /// looks names up.</summary>
    public static (int W, int H)? SizeOf(string copy, Engine e) =>
        CopiedItemParser.LooksLikeItem(copy) && CopiedItemParser.Parse(copy) is { } c ? CopiedItemReader.SizeOf(c, e) : null;

    /// <summary>The copies as a stash tab of this page, each item at its slot, not priced; Left: the copies that do not belong there (they are left out: on a
    /// Waystone page anything else, on a tablet page too, in the shop and an ordinary tab only what is no item).</summary>
    public static (StashTab Tab, int Left) ToTab(IReadOnlyList<PageCopy> copies, Engine e, PageKind kind)
    {
        if (kind == PageKind.Waystones) return ToTab(copies, e);
        var items = copies.Where(c => CopiedItemParser.LooksLikeItem(c.Text)).Select(c => (Copy: c, Parsed: CopiedItemParser.Parse(c.Text))).Where(x => x.Parsed is not null)
            .Select(x => (x.Copy, CopiedItemReader.ToTradeItem(x.Parsed!, e).Item)).Where(x => kind is PageKind.Shop or PageKind.Stash || TabletStats.IsTablet(x.Item)).ToList();
        var types = items.Select(i => i.Item.BaseType).Distinct().ToList();
        // CLAUDE-CHOICE(stash-tab-name): an ordinary tab is named by what lies in it - "Breach Tablets" when all are one kind of tablet, "Tablets" for several kinds,
        // "Waystones" for Waystones alone, else "Stash tab" | IMPLIES: his tab of tablets reads as tablets, as his Tablets page does; a second one is "Tablets · 2".
        var name = kind switch
        {
            PageKind.Shop => "Shop",
            PageKind.Stash when items.Count > 0 && items.All(i => TabletStats.IsTablet(i.Item)) => types.Count == 1 ? types[0] + "s" : "Tablets",
            PageKind.Stash when items.Count > 0 && items.All(i => WaystoneStats.TierOf(i.Item) is not null) => "Waystones",
            PageKind.Stash => "Stash tab",
            _ => types.Count == 1 ? types[0] + "s" : "Tablets", // "Breach Tablets"
        };
        var tab = new StashTab { Name = name, Page = kind };
        tab.Items.AddRange(items.Select(i => new PricedItem
        {
            Listing = new Listing { Id = $"page:{i.Copy.Row * Columns + i.Copy.Column}", StashName = name, X = i.Copy.Column, Y = i.Copy.Row, Item = i.Item, Price = AskingPrices.InNote(i.Item.Note) },
        }));
        return (tab, copies.Count - items.Count);
    }

    /// <summary>The copied Waystones as a stash tab, each at its slot, not priced; Left: the copies that are not Waystones (they are left out).</summary>
    public static (StashTab Tab, int Left) ToTab(IReadOnlyList<PageCopy> copies, Engine e)
    {
        var items = new List<(PageCopy Copy, TradeItem Item, int Tier)>();
        var left = 0;
        foreach (var copy in copies)
        {
            if (CopiedItemParser.LooksLikeItem(copy.Text) && CopiedItemParser.Parse(copy.Text) is { } parsed
                && CopiedItemReader.ToTradeItem(parsed, e).Item is var item && WaystoneStats.TierOf(item) is { } tier) items.Add((copy, item, tier));
            else left++;
        }
        var tiers = items.Select(i => i.Tier).Distinct().Order().ToList();
        var name = tiers.Count switch { 0 => "Waystones", 1 => $"Waystones T{tiers[0]}", _ => $"Waystones T{tiers[0]}-{tiers[^1]}" };
        var tab = new StashTab { Name = name, WaystonePage = true };
        tab.Items.AddRange(items.Select(i => new PricedItem
        {
            Listing = new Listing { Id = $"page:{i.Copy.Row * Columns + i.Copy.Column}", StashName = name, X = i.Copy.Column, Y = i.Copy.Row, Item = i.Item },
        }));
        return (tab, left);
    }

    /// <summary>How long a price found for an item of his shop is kept for the tab's next read.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(3);

    /// <summary>What an item on a page is known by, to tell the same page read again: its name, its numbers and its lines (not its asking price, which he may
    /// have changed since).</summary>
    static string Mark(TradeItem it) => $"{it.Name}|{it.TypeLine}|{string.Join("|", it.Properties)}|{string.Join("|", it.Mods.Select(m => m.Text))}";

    /// <summary>
    /// The tabs with a page just read among them: in the place of the page it is a new read of, else after the other pages, before his public tabs.
    /// CLAUDE-CHOICE(waystone-page-again): a page with at least half of its Waystones on a page read before takes that page's place and name; any other is
    /// kept beside it as "Waystones T15 · 2" | IMPLIES: reading a page again after he sold a few updates it; pages 1 to 6 of a tier stand side by side.
    /// CLAUDE-CHOICE(shop-read-again-keeps-prices): a tab of his shop read again keeps the prices found for its items in the last 3 hours (KeepFor), as a Waystone's
    /// and a tablet's searches are kept | IMPLIES: after he changes an asking price in the game, reading the tab again takes no search; "Price check this tab"
    /// prices every item anew.
    /// </summary>
    public static (List<StashTab> Tabs, StashTab Page) Put(IReadOnlyList<StashTab> tabs, StashTab read)
    {
        var marks = read.Items.Select(i => Mark(i.Listing.Item)).ToHashSet(StringComparer.Ordinal);
        var same = tabs.FirstOrDefault(t => t.Page == read.Page && t.Items.Count > 0
            && t.Items.Count(i => marks.Contains(Mark(i.Listing.Item))) * 2 >= Math.Min(t.Items.Count, read.Items.Count));
        var taken = tabs.Where(t => !ReferenceEquals(t, same)).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var name = same?.Name ?? read.Name;
        for (var n = 2; taken.Contains(name); n++) name = $"{read.Name} · {n}";
        var page = new StashTab { Name = name, Page = read.Page };
        page.Items.AddRange(read.Items.Select(i => new PricedItem
        {
            Listing = new Listing { Id = i.Listing.Id, StashName = name, X = i.Listing.X, Y = i.Listing.Y, Item = i.Listing.Item, Price = i.Listing.Price },
        }));
        if (read.Page == PageKind.Shop && same is not null)
        {
            var before = same.Items.Where(i => i.Price is { Kind: not "error" } && DateTime.UtcNow - i.PricedAt < KeepFor).ToList();
            foreach (var item in page.Items)
            {
                var mark = Mark(item.Listing.Item);
                if (before.Where(i => Mark(i.Listing.Item) == mark).MinBy(i => i.Listing.X == item.Listing.X && i.Listing.Y == item.Listing.Y ? 0 : 1) is { } was) item.Keep(was);
            }
        }
        var made = tabs.ToList();
        var at = same is null ? made.FindLastIndex(t => t.ReadPage) + 1 : made.IndexOf(same);
        if (same is not null) made.RemoveAt(at);
        made.Insert(at, page);
        return (made, page);
    }
}
