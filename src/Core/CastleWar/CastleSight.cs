using PoE2PriceTool.Stash;

namespace PoE2PriceTool.CastleWar;

/// <summary>
/// Finds his marked castle on the game's screen by the picture taken when he marked it, so the arrows over the Atlas find their place again by themselves.
/// Dillon 12-20 (round 85 in game, after a map): "basically I did a map and then it's like I have to repin it every time" / "right now I'm just trying to
/// path towards a city or a castle. So, but it just doesn't remember from the last time I was on there where we are."
/// How: normalised cross-correlation (the brightness pattern compared, whatever the lighting's overall level), first on the screen shrunk 8 times over
/// everywhere (or near where the castle should be), then on the screen shrunk 2 times round the best place.
/// CLAUDE-CHOICE(castle-sight-by-picture): the castle is found by the picture of it and the ground round it taken at the mark | IMPLIES: HYPOTHESIS that the
/// Atlas draws the castle and its ground the same way each time at the same zoom; at another zoom it is not found until he marks it again.
/// </summary>
public static class CastleSight
{
    public const int Coarse = 8, Fine = 2;

    /// <summary>
    /// When a find is believed. Tested 12-20 on his three Atlas screenshots (156, 157 and 155, the castle at three places, 1.7 hours and a map apart, from
    /// pictures made smaller and stored as webp): the right place scored 0.53 to 0.72 on the finer look and up to 0.77 on the coarse one, the best other
    /// place up to 0.71 on the coarse look; his live screen (no webp, the same size as at the mark) is expected to score higher.
    /// CLAUDE-CHOICE(castle-sight-thresholds): near where it should be, finer 0.45 and coarse 0.5; anywhere on the screen, coarse 0.6 with the best other
    /// place at least 0.08 below and finer 0.45 | IMPLIES: a castle covered by a big tooltip, or the Atlas zoomed, is not found, and the marks wait; a second
    /// place that looks nearly the same is never taken for it when searched everywhere. (Replaced by round 91's numbers below.)
    /// Round 91 (Dillon 12-20, round 90 in game: "it's just jumping all over the page"): his log showed the castle's picture "found again" over the whole
    /// screen at 0.46 to 0.84 with the best other place 0.52 to 0.63 - the picture was the game's tooltip text, so places that looked nearly as alike were
    /// taken one after another. CLAUDE-CHOICE(castle-sight-thresholds-2): near, finer 0.5 and coarse 0.55, and the marks are moved by a near find only
    /// when the best other place round it is at least 0.06 below; anywhere, coarse 0.65 with the best other place at least 0.1 below and finer 0.55 (on his webp screenshots of 12-19 the four right finds of
    /// Weylin Stronghold scored finer 0.55 to 0.67, coarse 0.73 to 0.78, best other place 0.10 to 0.32 below: all four kept; at finer 0.6 two were lost) |
    /// IMPLIES: a find that is not clearly the one place leaves the marks where they are (or hidden while lost) rather than moving them; HYPOTHESIS that
    /// his castle, now pictured without the tooltip, scores above these on his live screen - the "found again" lines carry the scores to check it.
    /// </summary>
    public const double NearFine = 0.5, NearCoarse = 0.55, NearMargin = 0.06, AnyCoarse = 0.65, AnyMargin = 0.1, AnyFine = 0.55, NotWorthAFinerLook = 0.45;

    /// <summary>A find near where the castle should be (it counts as seen: not a miss).</summary>
    public static bool NearOk(Seen? s) => s is { } v && v.Score >= NearFine && v.Coarse >= NearCoarse;

    /// <summary>A near find sure enough to move the marks to it: no other place round it nearly as alike.</summary>
    public static bool NearSure(Seen? s) => NearOk(s) && s is { } v && v.Coarse - v.Next >= NearMargin;

    /// <summary>A find anywhere on the screen.</summary>
    public static bool AnyOk(Seen? s) => s is { } v && v.Coarse >= AnyCoarse && v.Coarse - v.Next >= AnyMargin && v.Score >= AnyFine;

    /// <summary>
    /// The Atlas's row of tabs (ACT 1 ... ENDGAME) at the top middle of the game: the place in a game picture of w x h dots. On his screenshot 156 (the whole
    /// game, 2000 x 1134) the tabs are 712 to 1320 across and 60 to 88 down; the overlay's bar sits above them (12 to 42 down).
    /// CLAUDE-CHOICE(castle-atlas-by-its-tabs): the Atlas is told from a map by that row looking as it did when he marked his castle (0.05 to 0.08 of the
    /// height down, 0.32 of the height either side of the middle) | IMPLIES: HYPOTHESIS that the row is the same on every visit of the Atlas and absent
    /// in maps, towns and hideouts; a tooltip over the row for a moment counts as not the Atlas, unless his castle is seen.
    /// </summary>
    public static (int X, int Y, int W, int H) AtlasRow(int w, int h)
    {
        int half = (int)Math.Round(0.32 * h), top = (int)Math.Round(0.05 * h), bottom = (int)Math.Round(0.08 * h);
        int left = Math.Max(0, w / 2 - half), right = Math.Min(w, w / 2 + half);
        return (left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>CLAUDE-CHOICE(castle-atlas-alike-0.6): the row counts as the Atlas's at a likeness of 0.6 | IMPLIES: HYPOTHESIS, to be checked on his log
    /// ("Castle arrows: ... the tabs alike N" lines).</summary>
    public const double AtlasAlike = 0.6;

    /// <summary>
    /// Round 91 - his log of 12-20 (11:51 to 11:55 his time) on the Atlas: the tabs dipped to 0.48 to 0.60 for a second or a few (the map shows between and
    /// round the tabs, so dragging it changes the row), and each dip hid the marks and looked for the castle again; off the Atlas (in a map) the row read
    /// -0.11 to 0.15 (12-19 21:37 to 21:39, 12-20 11:53 and 11:54).
    /// CLAUDE-CHOICE(castle-atlas-gone-0.35): the Atlas is left when the row falls below 0.35, and it is back only when the row is 0.6 again (a castle "seen"
    /// with the row below that is not taken for the Atlas - his log of 12-19 21:37 to 21:39 has 30 such finds in a map) | IMPLIES: a dip to 0.35-0.6 on
    /// the Atlas leaves the marks shown; a screen whose top middle looks a little like the tabs (0.35 or more) right after the Atlas keeps the marks until
    /// his castle is missed three times (about a second), then they hide.
    /// </summary>
    public const double AtlasGone = 0.35;

    /// <summary>A part of the picture (null when it does not lie wholly inside).</summary>
    public static GrayImage? CutRect(GrayImage image, int left, int top, int w, int h)
    {
        if (w <= 0 || h <= 0 || left < 0 || top < 0 || left + w > image.Width || top + h > image.Height) return null;
        var pixels = new byte[w * h];
        for (var y = 0; y < h; y++) Array.Copy(image.Pixels, (top + y) * image.Width + left, pixels, y * w, w);
        return new GrayImage(pixels, w, h);
    }

    /// <summary>
    /// How alike two pictures of the same size are, dot for dot (normalised cross-correlation, -1 to 1), leaving out the dots inside skip (its place in
    /// these pictures); 0 when the sizes differ or either is flat.
    /// </summary>
    public static double Alike(GrayImage a, GrayImage b, (int X, int Y, int W, int H)? skip = null)
    {
        if (a.Width != b.Width || a.Height != b.Height || a.Width == 0 || a.Height == 0) return 0;
        double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
        long n = 0;
        for (var y = 0; y < a.Height; y++)
            for (var x = 0; x < a.Width; x++)
            {
                if (skip is { } s && x >= s.X && x < s.X + s.W && y >= s.Y && y < s.Y + s.H) continue;
                var i = y * a.Width + x;
                double va = a.Pixels[i], vb = b.Pixels[i];
                sa += va; sb += vb; saa += va * va; sbb += vb * vb; sab += va * vb;
                n++;
            }
        if (n == 0) return 0;
        double va2 = saa - sa * sa / n, vb2 = sbb - sb * sb / n;
        if (va2 < n || vb2 < n) return 0;
        return (sab - sa * sb / n) / Math.Sqrt(va2 * vb2);
    }

    /// <summary>Where it was found: the patch's middle in the screen picture's dots, how alike there on the finer look (1 is the same), how alike on the
    /// coarse look, and the best other place's likeness on the coarse look (a second place that looks nearly as alike makes the find unsure).</summary>
    public readonly record struct Seen(double X, double Y, double Score, double Coarse, double Next);

    /// <summary>A square piece of the picture centred on (cx, cy); null when it does not lie wholly inside.</summary>
    public static GrayImage? Cut(GrayImage image, int cx, int cy, int side)
    {
        int left = cx - side / 2, top = cy - side / 2;
        if (side <= 0 || left < 0 || top < 0 || left + side > image.Width || top + side > image.Height) return null;
        var pixels = new byte[side * side];
        for (var y = 0; y < side; y++) Array.Copy(image.Pixels, (top + y) * image.Width + left, pixels, y * side, side);
        return new GrayImage(pixels, side, side);
    }

    /// <summary>The picture shrunk by a whole factor: each new dot the mean of k x k (the ragged right and bottom edges left off).</summary>
    public static GrayImage Shrink(GrayImage image, int k)
    {
        if (k <= 1) return image;
        int w = image.Width / k, h = image.Height / k;
        var pixels = new byte[Math.Max(0, w * h)];
        var sums = new int[Math.Max(0, w)];
        var src = image.Pixels;
        var area = k * k;
        for (var y = 0; y < h; y++)
        {
            Array.Clear(sums);
            for (var dy = 0; dy < k; dy++)
            {
                var row = (y * k + dy) * image.Width;
                for (var x = 0; x < w; x++)
                {
                    var at = row + x * k;
                    var s = 0;
                    for (var dx = 0; dx < k; dx++) s += src[at + dx];
                    sums[x] += s;
                }
            }
            for (var x = 0; x < w; x++) pixels[y * w + x] = (byte)(sums[x] / area);
        }
        return new GrayImage(pixels, w, h);
    }

    /// <summary>
    /// Where the patch is in the screen picture (both at full size, the same scale). With near: only within that many dots of (nx, ny), the place the castle
    /// should be. Null when the screen is too small or flat.
    /// </summary>
    public static Seen? Find(GrayImage screen, GrayImage patch, double nx = 0, double ny = 0, double near = 0, bool edges = false)
    {
        var sc = Shrink(screen, Coarse);
        var pc = Shrink(patch, Coarse);
        if (edges) (sc, pc) = (Edges(sc), Edges(pc));
        if (pc.Width < 4 || sc.Width < pc.Width || sc.Height < pc.Height) return null;
        int x0 = 0, y0 = 0, x1 = sc.Width - pc.Width, y1 = sc.Height - pc.Height;
        if (near > 0)
        {
            // The top-left corners whose middle lies within near of (nx, ny).
            var r = near / Coarse;
            var (cx, cy) = (nx / Coarse - pc.Width / 2.0, ny / Coarse - pc.Height / 2.0);
            (x0, y0) = (Math.Max(x0, (int)Math.Floor(cx - r)), Math.Max(y0, (int)Math.Floor(cy - r)));
            (x1, y1) = (Math.Min(x1, (int)Math.Ceiling(cx + r)), Math.Min(y1, (int)Math.Ceiling(cy + r)));
            if (x0 > x1 || y0 > y1) return null;
        }
        var scores = Scores(sc, pc, x0, y0, x1, y1);
        if (scores is null || scores.Length == 0) return null;
        // The best, and the best at least half a patch away from it (a second castle that looks the same shows there).
        int bx = -1, by = -1;
        var best = double.MinValue;
        int sw = x1 - x0 + 1;
        for (var i = 0; i < scores.Length; i++)
            if (scores[i] > best) (best, bx, by) = (scores[i], x0 + i % sw, y0 + i / sw);
        var next = double.MinValue;
        var apart = Math.Max(2, pc.Width / 2);
        for (var i = 0; i < scores.Length; i++)
        {
            int x = x0 + i % sw, y = y0 + i / sw;
            if (Math.Abs(x - bx) >= apart || Math.Abs(y - by) >= apart) next = Math.Max(next, scores[i]);
        }
        // Nothing like it anywhere: the finer look is not worth its time.
        if (best < NotWorthAFinerLook) return new Seen((bx + pc.Width / 2.0) * Coarse, (by + pc.Height / 2.0) * Coarse, best, best, next == double.MinValue ? 0 : next);
        // Finer, round the best place: only that part of the screen is made 2 times smaller (the whole of it costs a few milliseconds a look).
        var pf = Shrink(patch, Fine);
        var k = Coarse / Fine;
        int rx = Math.Max(0, (bx - 2) * Coarse), ry = Math.Max(0, (by - 2) * Coarse);
        int rw = Math.Min(screen.Width - rx, patch.Width + 4 * Coarse), rh = Math.Min(screen.Height - ry, patch.Height + 4 * Coarse);
        var part = CutRect(screen, rx, ry, rw, rh);
        double fineBest = best;
        double fx = bx * k, fy = by * k;
        if (part is not null)
        {
            var sf = Shrink(part, Fine);
            var pfl = pf;
            if (edges) (sf, pfl) = (Edges(sf), Edges(pf));
            int fx1 = sf.Width - pfl.Width, fy1 = sf.Height - pfl.Height;
            if (fx1 >= 0 && fy1 >= 0 && Scores(sf, pfl, 0, 0, fx1, fy1) is { Length: > 0 } fine)
            {
                fineBest = double.MinValue;
                var fw = fx1 + 1;
                for (var i = 0; i < fine.Length; i++)
                    if (fine[i] > fineBest) (fineBest, fx, fy) = (fine[i], rx / (double)Fine + i % fw, ry / (double)Fine + i / fw);
            }
        }
        return new Seen(fx * Fine + patch.Width / 2.0, fy * Fine + patch.Height / 2.0, fineBest, best, next == double.MinValue ? 0 : next);
    }

    /// <summary>How sharply the brightness changes at each dot (the outlines), the same size; the edge dots 0.</summary>
    public static GrayImage Edges(GrayImage image)
    {
        int w = image.Width, h = image.Height;
        var src = image.Pixels;
        var pixels = new byte[w * h];
        for (var y = 1; y < h - 1; y++)
            for (var x = 1; x < w - 1; x++)
            {
                var i = y * w + x;
                var g = Math.Abs(src[i + 1] - src[i - 1]) + Math.Abs(src[i + w] - src[i - w]);
                pixels[i] = (byte)Math.Min(255, g);
            }
        return new GrayImage(pixels, w, h);
    }

    /// <summary>The likeness (normalised cross-correlation, -1 to 1) of the patch with the screen at each top-left corner in [x0, x1] x [y0, y1].</summary>
    static double[]? Scores(GrayImage screen, GrayImage patch, int x0, int y0, int x1, int y1)
    {
        int pw = patch.Width, ph = patch.Height, n = pw * ph;
        double pMean = 0;
        foreach (var b in patch.Pixels) pMean += b;
        pMean /= n;
        var pz = new double[n];
        double pVar = 0;
        for (var i = 0; i < n; i++) { pz[i] = patch.Pixels[i] - pMean; pVar += pz[i] * pz[i]; }
        if (pVar < n) return null; // a flat patch: nothing to find it by
        // Running sums of the screen and its squares for each window's mean and spread.
        int w = screen.Width, h = screen.Height;
        var sum = new long[(w + 1) * (h + 1)];
        var sq = new long[(w + 1) * (h + 1)];
        for (var y = 0; y < h; y++)
        {
            long rs = 0, rq = 0;
            for (var x = 0; x < w; x++)
            {
                int v = screen.Pixels[y * w + x];
                rs += v; rq += v * v;
                sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + rs;
                sq[(y + 1) * (w + 1) + x + 1] = sq[y * (w + 1) + x + 1] + rq;
            }
        }
        long Box(long[] a, int x, int y) => a[(y + ph) * (w + 1) + x + pw] - a[y * (w + 1) + x + pw] - a[(y + ph) * (w + 1) + x] + a[y * (w + 1) + x];
        var outW = x1 - x0 + 1;
        var scores = new double[outW * (y1 - y0 + 1)];
        var px = screen.Pixels;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                double s = Box(sum, x, y), q = Box(sq, x, y);
                var sVar = q - s * s / n;
                if (sVar < n) { scores[(y - y0) * outW + x - x0] = 0; continue; }
                double cross = 0;
                for (var yy = 0; yy < ph; yy++)
                {
                    var row = (y + yy) * w + x;
                    var prow = yy * pw;
                    for (var xx = 0; xx < pw; xx++) cross += pz[prow + xx] * px[row + xx];
                }
                scores[(y - y0) * outW + x - x0] = cross / Math.Sqrt(pVar * sVar);
            }
        return scores;
    }
}
