using PoE2PriceTool.Net;

namespace PoE2PriceTool.Stash;

/// <summary>What one slot of the open page shows: nothing in it, a Waystone, or something of the game's over it (an item's own box), so it cannot be told.</summary>
public enum SlotSeen : byte { Empty, Filled, Covered }

/// <summary>Where the page's grid is, as dots of a game 1440 high (the game sizes its panels by its height alone): the first slot's corner, a slot's size.</summary>
public readonly record struct TabPlace(double X, double Y, double Pitch)
{
    /// <summary>MEASURED in his game 12-16 (log.txt, both reads of round 60): "slot 64.63 at 57.8, 456.7 (a height of 1440)".</summary>
    public static readonly TabPlace InGame = new(57.8, 456.7, 64.63);
    public static TabPlace Of(PageGrid grid, int gameHeight) => new(grid.X * 1440.0 / gameHeight, grid.Y * 1440.0 / gameHeight, grid.Pitch * 1440.0 / gameHeight);
}

/// <summary>
/// One look at the open Waystones tab. Tier (1 to 16) and Page (1 to 6): the ones picked in the game, 0 when they cannot be told. Boxes: how many of the 16
/// tier boxes above the grid were seen. ButtonFree / StepFree: nothing of the game's lies over the empty places right and left of the page numbers, where
/// the overlay's button and its price step go. Place: where the grid was, found within a few dots of where it was expected.
/// Round 64: Kind, the page it is; on the Tablets page Tier is the kind of tablet picked (1 to 9, left to right), in the shop both are 0 and Boxes is 1 when its
/// title was seen. Means: each slot's brightness; PickedX: where the shop's open tab stands among its tabs (0: not seen), in dots from the grid's corner.
/// </summary>
public sealed record TabSight(TabPlace Place, int Tier, int Page, IReadOnlyList<SlotSeen> Slots, int Boxes, bool ButtonFree, bool StepFree, string Said)
{
    public PageKind Kind { get; init; } = PageKind.Waystones;
    public IReadOnlyList<double> Means { get; init; } = [];
    public double PickedX { get; init; }
    /// <summary>The shop: how alike what stands where its title would be is to it, 0 to 1.</summary>
    public double Title { get; init; }
    /// <summary>Round 65: how bright each stretch of line is (right of each slot, then under each; 0: not seen as a line), the boxes' edges and the page numbers'
    /// grounds above the grid: what a later look is held against, to tell what an item's own box lies over.</summary>
    internal double[] Lit { get; init; } = [];
    internal double[] Edges { get; init; } = [];
    internal double[] Grounds { get; init; } = [];
    /// <summary>Something of the game's (an item's own box) lies over a part of the page, or over what stands above it.</summary>
    public bool Box { get; init; }
    /// <summary>It lies over the tiers (the kinds) or the page numbers, so which page is picked is not told by this look: Tier or Page is 0.</summary>
    public bool HeadHidden { get; init; }
    /// <summary>The mouse is on the page's slots: what lies over the page then is the box of the item under it.</summary>
    public bool Hovered { get; init; }
    /// <summary>The mouse was pressed above the grid since the picked page was last told: while it is hidden, it may be another one.</summary>
    public bool Pressed { get; init; }

    /// <summary>What stands above the grid says it is this page: asked for when the page comes up, as an item's own box may lie over it later.</summary>
    public bool Header => Kind == PageKind.Shop ? Boxes > 0 : Boxes >= PageLayout.Of(Kind).BoxesNeeded;

    /// <summary>
    /// The page's grid for the read: its slots, the ones that seem filled, and the ones plainly empty, which need no try.
    /// Round 87 - Dillon 12-20: "Like the one when I have like a regular tab open, it just like only checks the things that actually have cells in it, and it
    /// doesn't get stuck on these blank cells. Can we update the older ones to be whatever the new one is, so that way it's faster?" A Waystone page passes
    /// its plainly empty slots by too (before: every slot was tried, 75 ms each - his page of 60 Waystones took 6.9 s, about 4 s of it on the 36 empty ones).
    /// </summary>
    public PageGrid GridAt(int gameHeight)
    {
        var s = gameHeight / 1440.0;
        return new PageGrid(Place.X * s, Place.Y * s, Place.Pitch * s, Slots.Select(x => x != SlotSeen.Empty).ToList())
        {
            Empty = Slots.Select((x, i) => x == SlotSeen.Empty && Means[i] < WaystoneTabEye.Nothing).ToList(),
        };
    }
}

/// <summary>
/// Sees on the screen whether his Waystones tab is open, on which tier and page, and what lies in each slot - quickly enough to look several times a second
/// (round 61, the overlay in the game). Dillon 12-17 02:00 UTC: "Can you build an overlay for in-game? Put a button on the actual Waystone tab with the
/// purpose of just highlighting them in-game, so that way you can, it's easier to find them."
/// WaystonePage.Find looks for the grid anywhere on the picture (a tenth of a second); this one knows where the grid is and only checks that it is there.
/// The overlay's own rings and button are on the screen it looks at: what it looks at lies outside them (RingInset, the places Button and Step).
/// MEASURED on his picture of 12-17 (dots at a height of 1440): a picked tier's box has a lower edge of 187 where the others have 99; the picked page's
/// number has a ground of 79 where the others have 62; a slot with a Waystone 39 in its middle, an empty one 4.
/// </summary>
public static class WaystoneTabEye
{
    const int Columns = WaystonePage.Columns;

    /// <summary>A slot this dark in its middle has nothing in it: MEASURED on his three pictures, an empty one is 3 to 4, a filled one 39 and up.</summary>
    public const double Nothing = 8;

    /// <summary>The part of the game's picture a look needs, in its own dots (from its top left corner): what stands above the grid to the last row, the grid's
    /// width. more: dots added all round, for a first look whose page may lie a little elsewhere.</summary>
    public static (int X, int Y, int W, int H) Region(TabPlace p, int gameHeight, PageLayout? layout = null, double more = 0)
    {
        var (s, l) = (gameHeight / 1440.0, layout ?? PageLayout.Waystones);
        int x = Math.Max(0, (int)((p.X - 24 - more) * s)), y = Math.Max(0, (int)((p.Y - l.Above * p.Pitch - more) * s));
        return (x, y, (int)Math.Ceiling((p.X + (Columns + 0.4) * p.Pitch + more) * s) - x, (int)Math.Ceiling((p.Y + (l.Rows + 0.3) * p.Pitch + more) * s) - y);
    }

    /// <summary>The part of the picture the shop's title lies in, for a look at the title alone.</summary>
    public static (int X, int Y, int W, int H) TitleRegion(TabPlace p, int gameHeight, double playX, double playY)
    {
        var s = gameHeight / 1440.0;
        int x = Math.Max(0, (int)((p.X + TitleMark.X - playX - 4) * s)), y = Math.Max(0, (int)((p.Y + TitleMark.Y - playY - 4) * s));
        return (x, y, (int)Math.Ceiling((p.X + TitleMark.X + 2 * TitleMark.Width + playX + 4) * s) - x, (int)Math.Ceiling((p.Y + TitleMark.Y + 2 * TitleMark.Height + playY + 4) * s) - y);
    }

    /// <summary>Whether the shop's title is on the picture. (atX, atY): the picture's corner in the game's picture.</summary>
    public static bool TitleSeen(GrayImage g, int atX, int atY, TabPlace p, int gameHeight, double playX, double playY) =>
        g.Pixels.Length > 0 && TitleMark.Find(g, atX, atY, p, gameHeight, playX, playY).Alike >= TitleMark.Least;

    /// <summary>A thin strip through one row of the grid: enough to say whether the tab may be open at all.</summary>
    public static (int X, int Y, int W, int H) Strip(TabPlace p, int gameHeight, int row)
    {
        var s = gameHeight / 1440.0;
        var x = Math.Max(0, (int)((p.X - 12) * s));
        return (x, (int)((p.Y + (row + 0.4) * p.Pitch) * s), (int)Math.Ceiling((p.X + (Columns + 0.2) * p.Pitch) * s) - x, Math.Max(8, (int)(12 * s)));
    }

    /// <summary>The one strip that runs through a row of every page's grid (the Waystones, the tablets, the shop), whichever is open.</summary>
    public static (int X, int Y, int W, int H) AnyStrip(int gameHeight, bool lower)
    {
        var s = gameHeight / 1440.0;
        var x = (int)(8 * s);
        return (x, (int)((lower ? 862 : 600) * s), (int)Math.Ceiling(880 * s) - x, Math.Max(8, (int)(12 * s)));
    }

    /// <summary>Whether a strip shows the lines between the 12 columns. (atX, atY): the strip's corner in the game's picture. least: how many of the 11 (an item
    /// more than a slot wide hides some, in the shop); play: how far they may lie from their place, in dots.</summary>
    public static bool MayBeOpen(GrayImage strip, int atX, int atY, TabPlace p, int gameHeight, int least = 8, double play = Play)
    {
        if (strip.Pixels.Length == 0) return false;
        var e = new Eye(strip, atX, atY, gameHeight);
        for (var dx = -play; dx <= play; dx += 0.5)
        {
            var seen = 0;
            for (var k = 1; k < Columns; k++)
                if (e.Down(p.X + dx + k * p.Pitch, atY / e.S, (atY + strip.Height) / e.S) >= 0.6) seen++;
            if (seen >= least) return true;
        }
        return false;
    }

    /// <summary>How far from the expected place the grid is looked for, in dots.</summary>
    const double Play = 4;

    /// <summary>The share of the stretches of line between the slots that must be seen for the tab to be open, of those running down and of those running
    /// across alike: an item's box hides many of them. MEASURED on his picture: the page shows all of them; the game's own picture beside it a fifth at
    /// most of one of the two kinds, noise a tenth. In the shop an item of 2 x 4 slots hides three quarters of its lines across, so a sixth is enough there:
    /// its title says which page it is, and half of that where the title is seen.</summary>
    const double LeastLines = 0.3, LeastLinesShop = 1 / 6.0, LeastLinesTitled = 1 / 12.0;

    /// <summary>The page as it is on the picture, or null when its grid is not there. (atX, atY): the picture's corner in the game's picture. layout: which page
    /// is looked for (his Waystones tab when not said); play: how far from the expected place, in dots.
    /// clean (round 65): the page as it was seen a moment ago with nothing over it. Dillon 12-17 14:42 UTC: "The overlay goes away when I hover over one of
    /// these." An item's own box is see-through - MEASURED on his picture of a hovered tablet: what lies under it keeps a fifth of its brightness - so the
    /// lines, the kinds and the numbers under it were still seen, its text was taken for the picked kind (another page: the rings went), and the tablets under
    /// it for empty slots (gone: three lost their rings for good). Held against the clean look, what got that dim is under the box and says nothing.</summary>
    public static TabSight? Look(GrayImage g, int atX, int atY, TabPlace expected, int gameHeight, PageLayout? layout = null, (double X, double Y)? play = null, TabSight? clean = null)
    {
        if (g.Pixels.Length == 0) return null;
        var l = layout ?? PageLayout.Waystones;
        var Rows = l.Rows;
        var (playX, playY) = play ?? (Play, Play);
        var e = new Eye(g, atX, atY, gameHeight);
        var title = (Alike: 0.0, Dx: 0.0, Dy: 0.0);
        if (l.Kind == PageKind.Shop)
        {
            title = TitleMark.Find(g, atX, atY, expected, gameHeight, playX, playY);
            // The title's place says where the grid is, to a dot or two.
            if (title.Alike >= TitleMark.Least) (expected, playX, playY) = (expected with { X = expected.X + title.Dx, Y = expected.Y + title.Dy }, Math.Min(playX, 3), Math.Min(playY, 3));
        }
        // Where it is exactly: the lines between the columns, then those between the rows, a few dots either way; the middle of the places that do equally well.
        var pitch = expected.Pitch;
        static double Middle(double play, Func<double, double> clear)
        {
            var all = new List<(double At, double Sum)>();
            for (var d = -play; d <= play; d += 0.25) all.Add((d, clear(d)));
            var most = all.Max(a => a.Sum);
            var top = all.FindIndex(a => a.Sum >= most - 1e-9);
            var last = top;
            while (last + 1 < all.Count && all[last + 1].Sum >= most * 0.97) last++;
            while (top > 0 && all[top - 1].Sum >= most * 0.97) top--;
            return (all[top].At + all[last].At) / 2;
        }
        if (clean is not null && (clean.Kind != l.Kind || clean.Lit.Length == 0)) clean = null;
        if (clean is not null) (expected, playX, playY) = (clean.Place, 0, 0); // an open page does not move
        var bestX = expected.X + Middle(playX, dx => Enumerable.Range(1, Columns - 1).Sum(k => e.Down(expected.X + dx + k * pitch, expected.Y + 0.2 * pitch, expected.Y + (Rows - 0.2) * pitch, 4)));
        var bestY = expected.Y + Middle(playY, dy => Enumerable.Range(1, Rows - 1).Sum(k => e.Across(expected.Y + dy + k * pitch, bestX + 0.2 * pitch, bestX + (Columns - 0.2) * pitch, 4)));

        // Every stretch of line between two slots, seen or not.
        // Each stretch's brightness, 0 when no line is seen there: the one on the slot's right, then (from Under on) the one under it.
        var Under = Rows * Columns;
        var lit = new double[2 * Under];
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Columns; c++)
            {
                if (c < Columns - 1 && e.Down(bestX + (c + 1) * pitch, bestY + (r + 0.12) * pitch, bestY + (r + 0.88) * pitch, out var bright) >= LineSeen) lit[r * Columns + c] = bright;
                if (e.Across(bestY + (r + 1) * pitch, bestX + (c + 0.12) * pitch, bestX + (c + 0.88) * pitch, out bright) >= LineSeen) lit[Under + r * Columns + c] = bright;
            }
        // What a stretch is held against: itself on the clean look; without one, the brightest of its own line (a box as wide as the page dims a whole line
        // across, so that says little; one running down is seldom hidden from end to end).
        var held = clean?.Lit ?? OwnLines(lit, Rows);
        bool Was(int i) => held[i] > 0;
        bool Clear(int i) => lit[i] > 0 && lit[i] >= held[i] * (clean is null ? DimmedByLine : Dimmed) && (clean is null || lit[i] <= held[i] * Brighter);
        int down = Enumerable.Range(0, Under).Count(Clear), across = Enumerable.Range(Under, Under - Columns).Count(Clear); // the last row's own line is the grid's end
        int AllDown = Rows * (Columns - 1), AllAcross = (Rows - 1) * Columns;
        var least = !l.Sized ? LeastLines : title.Alike >= TitleMark.Least ? LeastLinesTitled : LeastLinesShop; // round 80: an ordinary tab as the shop with no title

        // The tier boxes: two rows of 8, each with a bright lower edge over a dark line; the picked one's edge is twice as bright. The 9 kinds of tablet stand
        // in one row, their edges as bright against each other.
        var unit = pitch / l.Measured;
        var boxes = 0;
        var edges = new double[l.Boxes];
        for (var i = 0; i < edges.Length; i++)
        {
            var (x, y) = l.Kind == PageKind.Tablets ? (bestX + (56 + 82.75 * i) * unit, bestY - 81.5 * unit) : (bestX + (60 + 93.5 * (i % 8)) * unit, bestY + (i < 8 ? -189 : -102) * unit);
            edges[i] = e.Brightest(x - 25 * unit, y + 3 * unit, x + 25 * unit, y + 8 * unit);
            var dark = e.Darkest(x - 25 * unit, y + 6 * unit, x + 25 * unit, y + 11 * unit);
            if (edges[i] >= dark * 2 + 25) boxes++; // under an item's box an edge is 18 over 1
        }
        if ((down < AllDown * least || across < AllAcross * least) && !(clean is not null && OneStands())) return null;

        // A wide box over a low slot hides nearly all of the page, but never the row of the slot it belongs to: one row with the line under it, or one column with
        // the line beside it, that is as it was is enough for a page that was open. (The line under it, or else the boxes above the grid, tell it from another page
        // whose columns stand alike.)
        bool OneStands()
        {
            bool Stands(IEnumerable<int> line)
            {
                int was = 0, now = 0;
                foreach (var i in line.Where(Was)) { was++; if (Clear(i)) now++; }
                return now >= 4 && now >= was * 0.6;
            }
            return Enumerable.Range(0, Rows).Any(r => Stands(Enumerable.Range(r * Columns, Columns - 1)) && (l.Boxes > 0 && boxes >= l.BoxesNeeded || Stands(Enumerable.Range(Under + r * Columns, Columns))))
                || Enumerable.Range(0, Columns).Any(c => Stands(Enumerable.Range(0, Rows).Select(r => Under + r * Columns + c)) && Stands(Enumerable.Range(0, Rows).Select(r => r * Columns + Math.Max(0, c - 1))));
        }

        // A slot: something over it when hardly any of its lines is seen; else its middle says whether a Waystone is in it.
        var means = new double[Rows * Columns];
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Columns; c++)
                means[r * Columns + c] = e.Mean(bestX + (c + 0.25) * pitch, bestY + (r + 0.22) * pitch, bestX + (c + 0.75) * pitch, bestY + (r + 0.66) * pitch);
        var slots = new SlotSeen[Rows * Columns];
        double brightest = 0;
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Columns; c++)
            {
                int sides = 0, clear = 0, dim = 0;
                // Held against a clean look, only the lines that were there then count: in the shop an item's own picture hides the lines inside it.
                void Side(int i, bool isBeside)
                {
                    if (clean is not null && !Was(i)) return;
                    sides++;
                    if (Clear(i)) clear++;
                    if (isBeside && (clean is not null || lit[i] > 0) && !Clear(i)) dim++;
                }
                if (c > 0) Side(r * Columns + c - 1, true);
                if (c < Columns - 1) Side(r * Columns + c, true);
                if (r > 0) Side(Under + (r - 1) * Columns + c, false);
                if (r < Rows - 1) Side(Under + r * Columns + c, false);
                // With no clean look to hold it against, only a dark slot without its lines counts as covered in the shop (a page that was read is told by its
                // slots' brightness then, WaystoneTabWatch).
                // (Half of them is the slot in a corner of the box, when a line beside it is one of the hidden.)
                // One of them, and it looks nothing like before: text over a line may pass for the line.
                var other = clean is not null && clean.Means[r * Columns + c] is var before && (means[r * Columns + c] < before * 0.6 || means[r * Columns + c] > before * Brighter + 5);
                if ((clear * 2 < sides || clear * 2 == sides && (dim > 0 || other) || clear < sides && dim > 0 && other || dim == 2) && (clean is not null || !l.Sized || means[r * Columns + c] < 12)) slots[r * Columns + c] = SlotSeen.Covered;
                else brightest = Math.Max(brightest, means[r * Columns + c]);
            }
        for (var i = 0; i < slots.Length; i++)
            if (slots[i] != SlotSeen.Covered)
                slots[i] = l.Sized ? means[i] >= 12 ? SlotSeen.Filled : SlotSeen.Empty : means[i] >= 15 && means[i] >= brightest * 0.35 ? SlotSeen.Filled : SlotSeen.Empty;

        // Held against the clean look, either none of them has changed or two have (the one picked before and the one picked now), and each is as bright as one of
        // them was: anything else is an item's box, or its text, over some of them, and then none is believed.
        static bool Hidden(double[] now, double[]? then, double by) => then is { Length: > 0 }
            && (now.Where((b, i) => Math.Abs(b - then[i]) > then[i] * by + 2).Count() is not (0 or 2) || now.Min() < then.Min() * 0.8 || now.Max() > then.Max() * 1.2);
        var tiersHidden = Hidden(edges, clean?.Edges, 0.15);
        var tier = l.Boxes == 0 || tiersHidden ? 0 : Picked(edges, 1.35, boxes >= l.BoxesNeeded);
        // The page numbers 1 to 6: their ground beside the figure, the picked one's brighter. One that something lies over is left out.
        var grounds = new double[6];
        for (var i = 0; i < 6 && l.Numbers is { } at; i++)
        {
            var x = bestX + (at.X + at.By * i) * unit;
            grounds[i] = (e.Mean(x - 25 * unit, bestY - 39 * unit, x - 13 * unit, bestY - 18 * unit) + e.Mean(x + 13 * unit, bestY - 39 * unit, x + 25 * unit, bestY - 18 * unit)) / 2;
        }
        var numbersHidden = l.Numbers is not null && Hidden(grounds, clean?.Grounds, 0.1);
        var page = l.Numbers is null || numbersHidden ? 0 : Picked(grounds, 1.1, true);

        // The grid's frame runs under both empty places (in the shop, the line above his tabs): where it is hidden, something of the game's lies there.
        bool Free((double X, double Y, double W, double H) at)
        {
            int n = 0, clear = 0;
            for (var x = at.X + 2; x < at.X + at.W - 2; x += 2, n++)
                if (e.Brightest(bestX + x * unit, bestY + l.FrameBright.From * unit, bestX + (x + 1) * unit, bestY + l.FrameBright.To * unit)
                    >= e.Darkest(bestX + x * unit, bestY + l.FrameDark.From * unit, bestX + (x + 1) * unit, bestY + l.FrameDark.To * unit) + 25) clear++;
            return clear >= n * 0.8;
        }
        var filled = slots.Count(s => s == SlotSeen.Filled);
        // Round 82: an ordinary tab's own tab is looked for as the shop's (HYPOTHESIS: his stash's tabs stand above the grid as the shop's do; none seen: 0).
        var pickedX = l.Sized ? PickedTab() : 0;
        var header = l.Kind switch
        {
            PageKind.Shop => $"the title {title.Alike:0.00}, its open tab at {pickedX:0}", PageKind.Stash => $"an ordinary tab, its open tab at {pickedX:0}", PageKind.Tablets => $"{boxes} of 9 kinds; kind {tier}, page {page}", _ => $"{boxes} of 16 tier boxes; tier {tier}, page {page}",
        };
        // Round 82: no line of an ordinary tab is known to run under the button's place (stash-tab-button-place): it is taken as free, and an item's box shows by
        // the slots it covers alone.
        bool buttonFree = l.Kind == PageKind.Stash || Free(l.Button), stepFree = l.Step is { } step && Free(step);
        return new TabSight(new TabPlace(bestX, bestY, pitch), tier, page, slots, l.Kind == PageKind.Shop ? title.Alike >= TitleMark.Least ? 1 : 0 : boxes, buttonFree, stepFree,
            $"grid at {bestX:0.0}, {bestY:0.0}; {down} of {AllDown} lines down, {across} of {AllAcross} across, {header}; {filled} filled, {slots.Count(s => s == SlotSeen.Covered)} covered")
        {
            Kind = l.Kind, Means = means, PickedX = pickedX, Title = title.Alike, Lit = lit, Edges = edges, Grounds = grounds, HeadHidden = tiersHidden || numbersHidden,
            Box = tiersHidden || numbersHidden || !buttonFree || l.Step is not null && !stepFree || slots.Contains(SlotSeen.Covered),
        };

        // The shop's open tab: the others fade out towards the grid, it stays bright down to it. MEASURED on his picture, 4 dots above the grid: 97 to 102, the
        // others 31 to 44. Its middle, 0 when none stands out.
        double PickedTab()
        {
            var row = e.Row(bestY - 5.5 * unit, bestY - 3.5 * unit, bestX, bestX + Columns * pitch);
            if (row.Length == 0) return 0;
            var bright = Math.Max(55, row.Order().ElementAt(row.Length / 2) * 1.7);
            int run = 0, longest = 0, end = 0;
            for (var i = 0; i < row.Length; i++)
            {
                run = row[i] >= bright ? run + 1 : 0;
                if (run > longest) (longest, end) = (run, i);
            }
            var width = longest / e.S;
            return width is < 25 or > 260 ? 0 : (end - longest / 2.0) / e.S;
        }
    }

    /// <summary>A stretch of line counts as seen from this share of its length on: on his picture every one shows 0.7 or more, noise 0.5.</summary>
    const double LineSeen = 0.6;

    /// <summary>A line this much darker than it was has something over it. MEASURED: under an item's box 0.2 of it is left, beside a tablet or a Waystone 0.7.</summary>
    const double Dimmed = 0.45, DimmedByLine = 0.3, Brighter = 1.8;

    /// <summary>For each stretch the brightest of the line it is a part of (a line down runs through every row, one across through every column).</summary>
    static double[] OwnLines(double[] lit, int rows)
    {
        var under = rows * Columns;
        var most = new double[lit.Length];
        for (var c = 0; c < Columns; c++)
        {
            var best = Enumerable.Range(0, rows).Max(r => lit[r * Columns + c]);
            for (var r = 0; r < rows; r++) most[r * Columns + c] = best;
        }
        for (var r = 0; r < rows; r++)
        {
            var best = Enumerable.Range(0, Columns).Max(c => lit[under + r * Columns + c]);
            for (var c = 0; c < Columns; c++) most[under + r * Columns + c] = best;
        }
        return most;
    }

    /// <summary>The one that stands out (counted from 1), 0 when none does: brighter than the next by this much, two others at least being as they should
    /// (one that is far darker than the brightest is covered by something and left out).</summary>
    static int Picked(double[] values, double by, bool clear)
    {
        if (!clear) return 0;
        var top = Array.IndexOf(values, values.Max());
        var others = values.Where((v, i) => i != top && v >= values[top] * 0.4).Order().ToList();
        return others.Count >= 2 && values[top] >= 20 && values[top] >= others[^1] * by ? top + 1 : 0;
    }

    /// <summary>How far inside its slot a ring must stay, in dots: the eye looks this close to the lines between the slots, and a window's place on the
    /// screen is rounded to a whole dot.</summary>
    public static double RingInset(int gameHeight) => Math.Max(5.5, (Eye.SideOf(gameHeight / 1440.0) + 2.5) / (gameHeight / 1440.0));

    /// <summary>The picture, asked by places given as dots of a game 1440 high.</summary>
    sealed class Eye(GrayImage g, int atX, int atY, int gameHeight)
    {
        public readonly double S = gameHeight / 1440.0;
        readonly int _side = SideOf(gameHeight / 1440.0);
        readonly byte[] _p = g.Pixels;
        readonly int _w = g.Width, _h = g.Height;
        const int Over = 4;

        /// <summary>How far beside a line the ground is looked at, in the picture's dots.</summary>
        public static int SideOf(double s) => Math.Max(3, (int)Math.Round(3.5 * s));

        /// <summary>The share of a stretch along which a thin line runs down: a dot or its neighbour brighter than the ground on both sides (as WaystonePage.Find).
        /// step: every n-th dot along it.</summary>
        public double Down(double x, double from, double to, int step = 1)
        {
            int a = Math.Clamp((int)Math.Round(from * S) - atY, 0, _h), b = Math.Clamp((int)Math.Round(to * S) - atY, 0, _h);
            if (b <= a) return 0;
            var middle = (int)Math.Round(x * S) - atX;
            var best = 0;
            for (var i = middle - 1; i <= middle + 1; i++)
            {
                if (i - _side < 0 || i + _side - 1 >= _w) continue;
                var n = 0;
                for (int y = a, o = a * _w + i; y < b; y += step, o += step * _w)
                    if (Math.Max(_p[o - 1], _p[o]) >= Math.Max(_p[o - _side], _p[o + _side - 1]) + Over) n++;
                best = Math.Max(best, n);
            }
            return best / (double)((b - a + step - 1) / step);
        }

        /// <summary>bright: how bright the line is along at least two thirds of it, on the brightest of the three rows of dots it may be on: the text of an item's
        /// box over a part of it does not make it brighter.</summary>
        public double Down(double x, double from, double to, out double bright)
        {
            int a = Math.Clamp((int)Math.Round(from * S) - atY, 0, _h), b = Math.Clamp((int)Math.Round(to * S) - atY, 0, _h);
            var middle = (int)Math.Round(x * S) - atX;
            bright = 0;
            for (var i = Math.Max(middle - 1, 0); i <= Math.Min(middle + 1, _w - 1) && b > a; i++) bright = Math.Max(bright, MostOf(a * _w + i, b - a, _w));
            return Down(x, from, to);
        }

        readonly byte[] _dots = new byte[512];

        /// <summary>The brightness that two thirds of these dots have at least.</summary>
        byte MostOf(int from, int many, int step)
        {
            many = Math.Min(many, _dots.Length);
            for (int i = 0, o = from; i < many; i++, o += step) _dots[i] = _p[o];
            Array.Sort(_dots, 0, many);
            return _dots[many / 3];
        }

        public double Across(double y, double from, double to, int step = 1)
        {
            int a = Math.Clamp((int)Math.Round(from * S) - atX, 0, _w), b = Math.Clamp((int)Math.Round(to * S) - atX, 0, _w);
            if (b <= a) return 0;
            var middle = (int)Math.Round(y * S) - atY;
            var best = 0;
            for (var i = middle - 1; i <= middle + 1; i++)
            {
                if (i - _side < 0 || i + _side - 1 >= _h) continue;
                var n = 0;
                for (int x = a, o = i * _w + a; x < b; x += step, o += step)
                    if (Math.Max(_p[o - _w], _p[o]) >= Math.Max(_p[o - _side * _w], _p[o + (_side - 1) * _w]) + Over) n++;
                best = Math.Max(best, n);
            }
            return best / (double)((b - a + step - 1) / step);
        }

        public double Across(double y, double from, double to, out double bright)
        {
            int a = Math.Clamp((int)Math.Round(from * S) - atX, 0, _w), b = Math.Clamp((int)Math.Round(to * S) - atX, 0, _w);
            var middle = (int)Math.Round(y * S) - atY;
            bright = 0;
            for (var i = Math.Max(middle - 1, 0); i <= Math.Min(middle + 1, _h - 1) && b > a; i++) bright = Math.Max(bright, MostOf(i * _w + a, b - a, 1));
            return Across(y, from, to);
        }

        (int X0, int Y0, int X1, int Y1) Box(double x0, double y0, double x1, double y1)
        {
            int a = (int)Math.Round(x0 * S) - atX, b = (int)Math.Round(y0 * S) - atY, c = (int)Math.Round(x1 * S) - atX, d = (int)Math.Round(y1 * S) - atY;
            return (Math.Max(0, a), Math.Max(0, b), Math.Min(_w, Math.Max(c, a + 1)), Math.Min(_h, Math.Max(d, b + 1)));
        }

        public double Mean(double x0, double y0, double x1, double y1)
        {
            var (a, b, c, d) = Box(x0, y0, x1, y1);
            long sum = 0;
            for (var y = b; y < d; y++)
                for (var x = a; x < c; x++) sum += _p[y * _w + x];
            return c > a && d > b ? sum / (double)((c - a) * (d - b)) : 0;
        }

        /// <summary>The brightness along a row (each the average of the rows between y0 and y1), in the picture's dots.</summary>
        public double[] Row(double y0, double y1, double x0, double x1)
        {
            var (a, b, c, d) = Box(x0, y0, x1, y1);
            if (c <= a || d <= b) return [];
            var row = new double[c - a];
            for (var x = a; x < c; x++)
            {
                var sum = 0;
                for (var y = b; y < d; y++) sum += _p[y * _w + x];
                row[x - a] = sum / (double)(d - b);
            }
            return row;
        }

        /// <summary>The brightest (darkest) of the rows of dots in a box, each as its average.</summary>
        public double Brightest(double x0, double y0, double x1, double y1) => RowsOf(x0, y0, x1, y1).DefaultIfEmpty(0).Max();
        public double Darkest(double x0, double y0, double x1, double y1) => RowsOf(x0, y0, x1, y1).DefaultIfEmpty(255).Min();

        IEnumerable<double> RowsOf(double x0, double y0, double x1, double y1)
        {
            var (a, b, c, d) = Box(x0, y0, x1, y1);
            for (var y = b; y < d && c > a; y++)
            {
                var sum = 0;
                for (var x = a; x < c; x++) sum += _p[y * _w + x];
                yield return sum / (double)(c - a);
            }
        }
    }
}

/// <summary>A page that was read, as the overlay knows it again: which page it is, the tier and page it was on (a tablet's kind and page), its tab, and which of
/// its items have left since. read: the page as the read's own picture showed it - the shop has no numbers, so its tabs are told by that.</summary>
public sealed class KnownPage(int tier, int page, StashTab tab, PageKind kind = PageKind.Waystones, TabSight? read = null)
{
    public PageKind Kind { get; } = kind;
    public int Tier { get; } = tier;
    public int Page { get; } = page;
    public StashTab Tab { get; } = tab;
    internal readonly bool[] Had = SlotsOf(tab, PageLayout.Of(kind).Rows);
    internal readonly bool[] Gone = new bool[PageLayout.Of(kind).Slots];
    internal readonly int[] Emptied = new int[PageLayout.Of(kind).Slots];
    /// <summary>The shop: each slot's brightness when it was read, and where its tab stood among the others.</summary>
    internal readonly double[] Bright = read?.Means is { Count: > 0 } m ? [.. m] : new double[PageLayout.Of(kind).Slots];
    internal double PickedX { get; } = read?.PickedX ?? 0;
    internal int Unread;

    static bool[] SlotsOf(StashTab tab, int rows)
    {
        var had = new bool[WaystonePage.Columns * rows];
        foreach (var l in tab.Items.Select(i => i.Listing))
            for (var y = l.Y; y < l.Y + l.Item.H; y++)
                for (var x = l.X; x < l.X + l.Item.W; x++)
                    if (x is >= 0 and < WaystonePage.Columns && y >= 0 && y < rows) had[y * WaystonePage.Columns + x] = true;
        return had;
    }

    /// <summary>The item read in this slot is still there, as far as was seen.</summary>
    public bool Holds(int slot) => Had[slot] && !Gone[slot];
}

/// <summary>
/// What the overlay shows for a look. Open: the page is there. Known: the page open now, when it was read. Shown: the slots whose own item is in sight now
/// (a ring may be drawn). Unread: items in slots that were empty when the page was read (in the shop: such slots, as an item may take several).
/// </summary>
public sealed record TabState(bool Open, TabSight? Sight, int Tier, int Page, KnownPage? Known, IReadOnlyList<bool> Shown, int Unread)
{
    public static readonly TabState Closed = new(false, null, 0, 0, null, [], 0);
    public PageKind Kind => Sight?.Kind ?? PageKind.None;
    /// <summary>The slots whose own item is still there, as far as is known, under the box of the item the mouse is on: it shows through, and so may its ring.</summary>
    public IReadOnlyList<bool> Under { get; init; } = [];
    /// <summary>Where his shop's open tab stands among its tabs, as last seen (an item's box may lie over them now).</summary>
    public double ShopAt { get; init; }
}

/// <summary>
/// Follows the looks, one after the other, and says which read page is open and which of its items are in sight (round 61). Not thread safe: one thread.
/// CLAUDE-CHOICE(tab-watch-by-tier-and-page): a read page is known again by the tier and the page number picked in the game (the kind of tablet and the page
/// number, round 64), and by at least half of its Waystones still being there | IMPLIES: rings never show on another tier or page; a page he has mostly
/// emptied must be read again.
/// CLAUDE-CHOICE(tab-watch-gone-stays-gone): a Waystone whose slot was seen empty twice running is gone for good, whatever lies there later | IMPLIES: a
/// new Waystone put in a sold one's slot gets no ring until the page is read again; one he takes out and puts back loses its ring too.
/// CLAUDE-CHOICE(shop-tab-known-again): a tab of his shop has no number, so it is known again by where its name stands among the tabs and by its filled slots
/// (at least half of what was read still there, and most of what is there read) | IMPLIES: when he scrolls his tabs sideways the open one counts as not read
/// until it is scrolled back; marks never show on a tab beside it.
/// </summary>
public sealed class WaystoneTabWatch
{
    readonly Dictionary<(PageKind Kind, int Tier, int Page), KnownPage> _pages = [];
    readonly List<KnownPage> _shops = [];
    bool _open;
    PageKind _kind;
    int _tier, _page;
    (int Tier, int Page) _next;
    KnownPage? _shop, _nextShop;
    double _shopAt;

    /// <summary>A page just read, on this tier and page of the game's tab; it takes the place of an earlier read of them, and is not put away any more.</summary>
    public KnownPage Add(int tier, int page, StashTab tab, PageKind kind = PageKind.Waystones)
    {
        _dismissed.Remove((kind, tier, page));
        return _pages[(kind, tier, page)] = new KnownPage(tier, page, tab, kind);
    }

    /// <summary>A tab of his shop, or (round 82) an ordinary tab of his stash, just read, as the read's picture showed it.</summary>
    public KnownPage AddShop(StashTab tab, TabSight read)
    {
        var kind = read.Kind == PageKind.Stash ? PageKind.Stash : PageKind.Shop;
        var made = new KnownPage(0, 0, tab, kind, read);
        _shops.Add(made);
        _dismissedShops.RemoveAll(x => x.Kind == kind && Math.Abs(x.At - read.PickedX) <= SameTab);
        if (_open && _kind == kind) _shop = _nextShop = made;
        return made;
    }

    /// <summary>Forgets the pages whose tab is not among these any more (a page read again takes the place of its earlier tab).</summary>
    public void Keep(IReadOnlyCollection<StashTab> tabs)
    {
        foreach (var key in _pages.Where(p => !tabs.Contains(p.Value.Tab)).Select(p => p.Key).ToList()) _pages.Remove(key);
        _shops.RemoveAll(p => !tabs.Contains(p.Tab));
        if (_shop is { } s && !_shops.Contains(s)) _shop = _nextShop = null;
    }

    public TabState See(TabSight? sight)
    {
        // Another page than the one that was open comes up as if from closed.
        if (_open && sight is not null && sight.Kind != _kind) Close();
        // What stands above the grid is asked for only when the page comes up: later an item's own box may lie over it.
        if (sight is null || !_open && !sight.Header)
        {
            Close();
            return TabState.Closed;
        }
        var first = !_open;
        (_open, _kind) = (true, sight.Kind);
        // Round 82: an ordinary tab is known again as a tab of his shop is, by where its tab stands and by its filled slots.
        if (sight.Kind is PageKind.Shop or PageKind.Stash) return SeeShop(sight, first);
        // Round 65: which page is picked is hidden by an item's box, and the mouse was pressed up there since it was last seen: it may be another one.
        if (sight is { HeadHidden: true, Pressed: true }) return new TabState(true, sight, _tier, _page, null, [], 0);
        // Another tier or page than before must be seen twice running; until then no page is known, so no ring stands on the wrong one.
        var now = (Tier: sight.Tier > 0 ? sight.Tier : _tier, Page: sight.Page > 0 ? sight.Page : _page);
        var settled = now == (_tier, _page) || (_tier, _page) == default || now == _next;
        _next = now;
        if (settled) (_tier, _page) = now;
        var known = settled ? _pages.GetValueOrDefault((_kind, now.Tier, now.Page)) : null;
        if (known is null) return new TabState(true, sight, _tier, _page, null, [], 0);

        int there = 0, inSight = 0;
        for (var i = 0; i < sight.Slots.Count; i++)
        {
            if (!known.Holds(i) || sight.Slots[i] == SlotSeen.Covered || BesideCovered(sight.Slots, i)) continue;
            inSight++;
            if (sight.Slots[i] == SlotSeen.Filled) there++;
        }
        if (there * 2 < inSight) return new TabState(true, sight, _tier, _page, null, [], 0);

        var shown = new bool[sight.Slots.Count];
        var under = new bool[sight.Slots.Count];
        var unread = 0;
        for (var i = 0; i < shown.Length; i++)
        {
            if (sight.Slots[i] == SlotSeen.Covered)
            {
                under[i] = sight.Hovered && known.Holds(i);
                continue;
            }
            var filled = sight.Slots[i] == SlotSeen.Filled;
            var beside = BesideCovered(sight.Slots, i); // the edge of an item's box may run through it: what it looks like says nothing for good
            if (known.Holds(i))
            {
                if (filled) known.Emptied[i] = 0;
                else if (!beside && ++known.Emptied[i] >= 2) known.Gone[i] = true;
                shown[i] = filled;
            }
            else if (filled && !beside) unread++;
        }
        // What is new under an item's box cannot be counted: the number stands until the box is gone.
        if (!sight.Box) known.Unread = unread;
        return new TabState(true, sight, _tier, _page, known, shown, known.Unread) { Under = under };
    }

    static bool BesideCovered(IReadOnlyList<SlotSeen> slots, int at)
    {
        int r = at / WaystonePage.Columns, c = at % WaystonePage.Columns, rows = slots.Count / WaystonePage.Columns;
        for (var y = Math.Max(0, r - 1); y <= Math.Min(rows - 1, r + 1); y++)
            for (var x = Math.Max(0, c - 1); x <= Math.Min(WaystonePage.Columns - 1, c + 1); x++)
                if (slots[y * WaystonePage.Columns + x] == SlotSeen.Covered) return true;
        return false;
    }

    // ---------- round 65: a page he does not want the overlay on ----------

    readonly HashSet<(PageKind Kind, int Tier, int Page)> _dismissed = [];
    /// <summary>His shop's tabs (and an ordinary tab, round 82) have no number: told by where their name stands among the tabs.</summary>
    readonly List<(PageKind Kind, double At)> _dismissedShops = [];

    static bool Sized(PageKind kind) => kind is PageKind.Shop or PageKind.Stash;

    /// <summary>
    /// He put the overlay away on this page. Dillon 12-17 14:42 UTC: "can we have like a dismiss overlay button? But it just dismisses it for this page."
    /// CLAUDE-CHOICE(dismiss-until-brought-back): "this page" is the tier (the kind of tablet) and the page number, or the tab of his shop; it stays away there
    /// until he presses the small eye left in its place, reads the page again, or the app closes | IMPLIES: opening his stash again does not bring it back.
    /// </summary>
    public void Dismiss(TabState at)
    {
        if (!at.Open || Dismissed(at)) return;
        if (Sized(at.Kind)) _dismissedShops.Add((at.Kind, at.ShopAt));
        else _dismissed.Add((at.Kind, at.Tier, at.Page));
    }

    public bool Dismissed(TabState at) => at.Open && (Sized(at.Kind) ? _dismissedShops.Any(x => x.Kind == at.Kind && Math.Abs(x.At - at.ShopAt) <= SameTab) : _dismissed.Contains((at.Kind, at.Tier, at.Page)));

    public void BringBack(TabState at)
    {
        if (!at.Open) return;
        if (Sized(at.Kind)) _dismissedShops.RemoveAll(x => x.Kind == at.Kind && Math.Abs(x.At - at.ShopAt) <= SameTab);
        else _dismissed.Remove((at.Kind, at.Tier, at.Page));
    }

    void Close()
    {
        (_open, _tier, _page, _next) = (false, 0, 0, default);
        _shop = _nextShop = null;
        _shopAt = 0;
    }

    // ---------- his shop ----------

    /// <summary>The open tab's name stands where it did, to within this many dots: the same tab.</summary>
    const double SameTab = 8;

    /// <summary>Under this a slot of the shop holds nothing, or only an item's dark part; a slot this much darker than when it was read has an item's box over it.</summary>
    const double Dark = 12, Dimmed = 0.7;

    TabState SeeShop(TabSight sight, bool first)
    {
        var best = _shops.Where(p => p.Kind == sight.Kind).Select(p => (Page: p, Alike: Alike(p, sight, ReferenceEquals(p, _shop)))).Where(x => x.Alike > 0).OrderByDescending(x => x.Alike).FirstOrDefault().Page;
        // Another tab than before must be seen twice running, as a tier or a page.
        var settled = first || ReferenceEquals(best, _shop) || ReferenceEquals(best, _nextShop);
        _nextShop = best;
        if (settled) _shop = best;
        if (sight.PickedX > 0) _shopAt = sight.PickedX;
        if (!settled || best is not { } known) return new TabState(true, sight, 0, 0, null, [], 0) { ShopAt = _shopAt };

        var shown = new bool[sight.Slots.Count];
        var dim = new List<int>();
        int covered = 0, unread = 0;
        for (var i = 0; i < shown.Length; i++)
        {
            var mean = sight.Means[i];
            if (sight.Slots[i] == SlotSeen.Covered) covered++;
            else if (!known.Holds(i)) unread += mean >= Dark ? 1 : 0;
            else if (known.Bright[i] < Dark) shown[i] = true;
            else if (sight.Slots[i] == SlotSeen.Empty)
            {
                if (!BesideCovered(sight.Slots, i) && ++known.Emptied[i] >= 2) known.Gone[i] = true;
            }
            else
            {
                known.Emptied[i] = 0;
                if (mean < known.Bright[i] * Dimmed) dim.Add(i);
                else shown[i] = true;
            }
        }
        // One slot alone is no item's box: the mouse was on it when the page was read, and the game had lit it up.
        if (dim.Count == 1 && covered == 0)
        {
            known.Bright[dim[0]] = sight.Means[dim[0]];
            shown[dim[0]] = true;
            dim.Clear();
        }
        if (dim.Count + covered == 0 && !sight.Box) known.Unread = unread; // an item's box over empty slots looks like items in them
        var under = new bool[shown.Length];
        for (var i = 0; i < under.Length && sight.Hovered; i++) under[i] = known.Holds(i) && (sight.Slots[i] == SlotSeen.Covered || dim.Contains(i));
        return new TabState(true, sight, 0, 0, known, shown, known.Unread) { ShopAt = _shopAt, Under = under };
    }

    /// <summary>How much of a read tab is there now, 0 to 1; 0 when it is another one. open: it was the one open a moment ago, so an item's box may lie over it.</summary>
    static double Alike(KnownPage p, TabSight sight, bool open)
    {
        if (p.PickedX > 0 && sight.PickedX > 0 && Math.Abs(p.PickedX - sight.PickedX) > SameTab) return 0;
        int had = 0, now = 0, there = 0;
        for (var i = 0; i < sight.Slots.Count; i++)
        {
            if (sight.Slots[i] == SlotSeen.Covered) continue;
            var was = p.Holds(i) && p.Bright[i] >= Dark;
            var filled = sight.Means[i] >= Dark && !(p.Holds(i) && p.Bright[i] < Dark);
            if (was) had++;
            if (filled) now++;
            if (was && filled) there++;
        }
        return there == 0 || there * 2 < had || !open && there * 10 < now * 6 ? 0 : there / (double)Math.Max(had, now);
    }
}

/// <summary>The prices a page's Waystones have, as steps to highlight from: "33 chaos and up".</summary>
public static class HighlightSteps
{
    /// <summary>
    /// The page's price steps, the lowest first.
    /// CLAUDE-CHOICE(highlight-steps-of-a-fifth): prices within a fifth of each other are one step, named by the lowest (round 61: priced by their own numbers,
    /// a page has dozens of prices); his notable price always starts one | IMPLIES: a press of the step button changes what is ringed by a fifth or more.
    /// Round 110, Dillon 12-23 18:03 UTC: "Also, there should be a floor. Things worth less than like 1C or less shouldn't get highlighted on the lowest
    /// setting, just because that highlights everything." floorEx: a price at or under it starts no step and is in none (0: no floor).
    /// </summary>
    public static IReadOnlyList<double> Of(StashTab tab, double notableEx, double floorEx = 0)
    {
        var steps = new List<double>();
        foreach (var ex in tab.Items.Select(i => i.Price?.Ex).OfType<double>().Where(ex => ex > 0 && !AtOrUnder(ex, floorEx)).Select(ex => Math.Round(ex, 6)).Distinct().Order())
            if (steps.Count == 0 || ex > steps[^1] * 1.2 || ex >= notableEx - 1e-6 && steps[^1] < notableEx - 1e-6) steps.Add(ex);
        return steps;
    }

    /// <summary>
    /// The step it starts at.
    /// CLAUDE-CHOICE(highlight-from-notable): the lowest price at or above the price given; on a page with none that high, its best price |
    /// IMPLIES: a press always lights something up on a priced page. Round 88 (T161 = A): the overlay gives 0 for a Waystone or tablet page, so every priced
    /// one is ringed at the start, and his notable price (Settings) for an ordinary tab.
    /// </summary>
    public static int Start(IReadOnlyList<double> steps, double notableEx)
    {
        for (var i = 0; i < steps.Count; i++)
            if (steps[i] >= notableEx - 1e-6) return i;
        return steps.Count - 1;
    }

    /// <summary>Round 110: a price at or under the floor (none when the floor is 0), as "1C or less" in his words.</summary>
    public static bool AtOrUnder(double ex, double floorEx) => floorEx > 0 && ex <= floorEx * (1 + 1e-6);
}
