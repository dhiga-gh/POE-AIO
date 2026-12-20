namespace PoE2PriceTool.Stash;

/// <summary>
/// The pages of the game that are read with the mouse (round 64). Waystones: a page of his Waystones tab (round 60). Tablets: the open page of his Fragments
/// tab's Tablets - Dillon 12-17 06:31 UTC: "There's different tabs, but whatever one I have open is the one I want you to price check." Shop: the open tab of
/// his own Merchant panel - 06:25: "In your shop, I just want to check whether things are priced properly. So I want the Waystone screen grab kind of thing to
/// also work here." None: a public tab read from the trade site. Stash (round 80): an ordinary stash tab of 12 x 12 slots - Dillon 12-19 19:27 UTC: "it failed
/// just because I moved them all into a tab to make it easier for you to price check like multiple. So we need to be able to support that. Just like a regular
/// tab. We don't support quads, but like a regular tab would be good."
/// </summary>
public enum PageKind : byte { None, Waystones, Tablets, Shop, Stash }

/// <summary>
/// Where a page's parts are, in dots of a game 1440 high, from its first slot's corner at the slot size Measured. Boxes: the boxes above the grid that tell the page
/// from another (16 tiers, 9 kinds of tablet); the shop has none, its title "MERCHANT" does it (TitleMark). Button: the empty place the overlay's button goes
/// to; Step: the one its price step goes to, null for none. FrameBright and FrameDark: the rows (from, to) of the thin line that runs under (the shop: below)
/// both places, and of the dark beside it: where the line is hidden, something of the game's lies over the place.
/// </summary>
public sealed record PageLayout(PageKind Kind, int Rows, TabPlace InGame, double Measured, double Above)
{
    public int Slots => WaystonePage.Columns * Rows;
    public int Boxes { get; init; }
    /// <summary>How many of the boxes must be seen for the page to be this one.</summary>
    public int BoxesNeeded { get; init; }
    public (double X, double Y, double W, double H) Button { get; init; }
    public (double X, double Y, double W, double H)? Step { get; init; }
    public (double From, double To) FrameBright { get; init; }
    public (double From, double To) FrameDark { get; init; }
    /// <summary>The first page number's middle and the way to the next; null where there are none.</summary>
    public (double X, double By)? Numbers { get; init; }
    /// <summary>How far from InGame the page may be found, in dots, at the first look (InGame was measured in his game, or on his pictures only).</summary>
    public (double X, double Y) Play { get; init; } = (4, 4);

    /// <summary>MEASURED on his picture of 12-17 and in his game (log.txt, round 60). On the picture the numbers run from 209 to 675 and the grid's frame from 37
    /// to 847.</summary>
    public static readonly PageLayout Waystones = new(PageKind.Waystones, 8, TabPlace.InGame, 64.75, 4.2)
    {
        Boxes = 16, BoxesNeeded = 12, Button = (630, -61, 159, 46), Step = (-9, -61, 152, 46), FrameBright = (-12, -8), FrameDark = (-8.5, -5), Numbers = (188, 80.2),
    };

    /// <summary>MEASURED on his picture of 12-17 06:31 UTC (the Tablets page: 9 kinds in a row, the page numbers, 12 x 8 slots); where the page is in the game was
    /// worked out from the picture's place on the screen, so the first look allows 14 dots up and down.</summary>
    public static readonly PageLayout Tablets = new(PageKind.Tablets, 8, new TabPlace(58, 428, 64.65), 64.65, 1.9)
    {
        Boxes = 9, BoxesNeeded = 7, Button = (630, -61, 159, 46), Step = (-9, -61, 152, 46), FrameBright = (-9.5, -6), FrameDark = (-5.5, -2.5), Numbers = (190, 80), Play = (7, 14),
    };

    /// <summary>MEASURED on his picture of 12-17 06:25 UTC (the Merchant panel: its title, "Shop" and "Earnings", his tabs, 12 x 12 slots). The button goes right of
    /// "Earnings (Remove-only)", above his tabs.</summary>
    public static readonly PageLayout Shop = new(PageKind.Shop, 12, new TabPlace(23, 214.5, 70.15), 70.15, 2.2)
    {
        Button = (632, -96, 189, 42), FrameBright = (-50.5, -47), FrameDark = (-53.5, -50), Play = (7, 14),
    };

    /// <summary>Round 80: an ordinary stash tab, 12 x 12 slots of the shop's size. Its place is found on each read (WaystonePage.FindStash); this one is where his
    /// tab of tablets was on 12-19, as near as his log tells (the shop's look: "grid at 22.4, 227.3", its rows not all seen). Nothing stands above it to know it by.
    /// Round 82 (Dillon 12-19 23:35 UTC: "Can we also add an overlay for this? Just to see, like, in game how much they're costing for like the relevant ones."):
    /// the overlay in the game looks for it too - where lines of the shop's slot size stand and the shop's title "MERCHANT" does not - and knows a read one again
    /// as it knows a tab of his shop (WaystoneTabWatch). It is not among All, as nothing but the title tells it from the shop.
    /// CLAUDE-CHOICE(stash-tab-button-place): the button stands where the shop's does, above the tabs, as the stash panel is drawn like the Merchant panel
    /// (HYPOTHESIS: no picture of his stash panel has been seen) | IMPLIES: the button may lie over the stash's own tab names; it is drawn even when the line
    /// under its place is not seen (MainWindow.ShowTabOverlay).
    /// CLAUDE-CHOICE(stash-tab-first-look-play): the first look allows 7 dots across and 14 up and down, as the shop's; a tab read before is looked for where
    /// it was read (WaystoneTabWatcher.KnowPlace) | IMPLIES: a tab drawn further from 227 than that, never read, gets no button until it is read in the app.</summary>
    public static readonly PageLayout Stash = new(PageKind.Stash, 12, new TabPlace(22.4, 227.3, 70.15), 70.15, 2.2)
    {
        Button = (632, -96, 189, 42), FrameBright = (-50.5, -47), FrameDark = (-53.5, -50), Play = (7, 14),
    };

    /// <summary>Items of any size lie in it (the shop, an ordinary tab): an item may take several slots and hide the lines inside it.</summary>
    public bool Sized => Kind is PageKind.Shop or PageKind.Stash;

    public static readonly IReadOnlyList<PageLayout> All = [Waystones, Tablets, Shop];
    public static PageLayout Of(PageKind kind) => kind switch { PageKind.Tablets => Tablets, PageKind.Shop => Shop, PageKind.Stash => Stash, _ => Waystones };

    /// <summary>What an item on the page is called, for what he reads.</summary>
    public static string Word(PageKind kind, int count) => (kind, count) switch
    {
        (PageKind.Waystones, 1) => "Waystone", (PageKind.Waystones, _) => "Waystones", (PageKind.Tablets, 1) => "tablet", (PageKind.Tablets, _) => "tablets", (_, 1) => "item", _ => "items",
    };
}

/// <summary>
/// The Merchant panel's title, as it is on his picture of 12-17: 86 x 17 dots of brightness at half the size of a game 1440 high. The shop's grid lies where an
/// ordinary stash tab's could (a tab inside a folder), so the title says which of the two it is. MEASURED: alike with itself 1.00, with "STASH" at most 0.16.
/// </summary>
static class TitleMark
{
    public const int Width = 86, Height = 17;
    /// <summary>Its corner, in dots from the grid's corner.</summary>
    public const double X = 334, Y = -138;
    public const double Least = 0.6;

    static readonly double[] Mark = Normal(Convert.FromBase64String("i5p3k6mhqpSWn6SssrCxuL6YWWZxeoGGbpmZpZV4Sm5jQVF/e7WgkI+SmZaUrrOWgZeWmpiVYkxKdWpgmqCsubmLgYRnaYtjTY2nk7Cgjamqv7q4x+GUpJmpsay9rKaosauxsb3Tw6mvkq6mk5SQp6qgvZSXeHJ5sLDO2MaVo6uuqKq4qruir6ydw7qqnIpfc7Ggo6S6oIyWkK2eo6WrwbOkrLGjrLCqo6u6wsK60sXGzK3EzsHFtLbA1bm1u8K5xre1xM+8xcTGwcnIub7M2tPRy8TJu9G8zNTa3cO91tLFwLPXt7q0uqq3rK2dqbO3yaysvrK1rqO1sKy1t6G6raii29nb5NrQRsTd3MfJydDYXJq8x8LT19zR393Y1NLg4eLD19je3ejX19/aztLT0t3Z2djev8Td2NjKycrQ1L61rKqutcPAtbq3prjIv7S0t77Lzru0paLp6+Pd3dMjY+vf3dfK28YQmdnf4tjn5+3h2dnUyunq1+bn3u7p4d3j4+jk6N3b3d3n3uLP3M/F1trX3tfZ0MbLxL61v77Sw8PIx8i3tsHM0s/Pzbu/vuTj6+bl3wILzN/s2uHhbQJ+5NatRDtlXkbTiSlfdUae5+Hh5s9qWmNkSTV4pk05p9zk2Icpe9bf1tzToGnQvtDCny+0vrjK0506WrYeWV9FSVxVLsPG4tzn5uK9ARFd5+7t69cgFFfg5+BLK97hoeS8AZnjeAG16+nYJ5DW4d3mcHvYSy3h5OXgwQKY497U2NdCD7fTzMCnAiGzz9jQ1TqDrpLEwjpIzMl70Lji2t7q57MrZQvH6eLkfWI9Se/q7VMt4Njl6cEBmdLOAafl6GRn5uDn2u7UrtRMLOXk6ebCAprk3NXVrjUacODOu6IhNhmz1MvbPIPb0cbBOEbHy9LPruTt4OPfm0LFAWPj4s4lv0lA7PDrUySxtI3juACb4ssZ2d/bEaLm4+Lj4trc5FUfmp2ZnYgBn+nn3dpnh3Alzc/LsynQOBm00NE4j9HPycQ6R9vXvsjI7O3Y2+CCTtdGDcrclFbeXS/p4OlRIaGCTOC8Akp3N5vn57sBm9Dc49/W3eXlUSSxs7SlmQKf4d3X1haTgwKT0dK1Kti9ORyn1UiNwsTFyjpHxtW+zcTf2+DS3GNn4KgDadMpueCFEePi4lIq2tnG0bsCepUcaODS1xBexNrY2tXd3ORRKt3s4d+/AZ7b3tiMOZWVMzfPyrUT1si/PhKoSorNvca/NUbOv8rFwNnO0tDaRY/L0zYOfkPc1pUBz97dTiraw9nQtwGR078SdcnCVhC71d7V0N2o5lMr4OLf5LgBmOTU2i2W2NqeAZ3JsAHT38+6RRAvh8e9usc0RcXGzMC808S+y8wvkMq7nAEDpNzUogCu39BKFL6kg7OnAo/JypgKaM67PxN5ucvLYYTdUSvf39vesgGP3eCIJcfUucYiOM2xA+HJyr+2TgKHvL2irjE/r7m8xb7Q0MzGxxKFv8y1SzHI1NGoAVLcplZLSFdbxoFRYK/Kx5E4XJ/Jo0ZEaGix161lS4zd4MyFT26utG9apr3Fx2xIe3NDdbzOurLBYpu5r6iTQ0l8usHIxMi9qNGJamOqraSwq827rLRkZ2+3v8zBsLbMz9TAwKmzw8nFxdLQz87W4N3c1tPSxs3T4tPXx8e/x8C/xLfHw7q2wsfMwsjLzb7AtrKvtK2svLa5uq+rlaWArKyxvamXk6bL0qCp282MZoafppeUmquktrenoaarrrW3x83Bzc3T19TKvbWvvbjIuMDLysrX1My+w8DFwcTLqJ6sqa6vra25q6+5ucqyvLK9ssKMm3eJk6KafoGdwNi2lqq0o2d/fo2MmoGIiZCpjHmHrcvN1NHR3dDCx83Gx8++wLTEy9PO6bfdw9fWxsPM3NLDxa+atrStusGtzqC7ubvAvbmv0cK4vw=="), 0, Width);

    /// <summary>How alike the picture is to the title within the play, and how far (in dots) it lies from where it was looked for.</summary>
    public static (double Alike, double Dx, double Dy) Find(GrayImage g, int atX, int atY, TabPlace place, int gameHeight, double playX, double playY)
    {
        var s = gameHeight / 1440.0;
        // The part of the picture the title can be in, at half the size of a game 1440 high.
        int x0 = (int)Math.Floor((place.X + X - playX - 2) * s) - atX, y0 = (int)Math.Floor((place.Y + Y - playY - 2) * s) - atY;
        int x1 = (int)Math.Ceiling((place.X + X + 2 * Width + playX + 2) * s) - atX, y1 = (int)Math.Ceiling((place.Y + Y + 2 * Height + playY + 2) * s) - atY;
        (x0, y0, x1, y1) = (Math.Max(0, x0), Math.Max(0, y0), Math.Min(g.Width, x1), Math.Min(g.Height, y1));
        if (x1 - x0 < 2 * Width * s || y1 - y0 < 2 * Height * s) return (0, 0, 0);
        var cut = new byte[(x1 - x0) * (y1 - y0)];
        for (var y = y0; y < y1; y++) Array.Copy(g.Pixels, y * g.Width + x0, cut, (y - y0) * (x1 - x0), x1 - x0);
        var small = new GrayImage(cut, x1 - x0, y1 - y0).Scaled(0.5 / s);
        (double Alike, double Dx, double Dy) best = (0, 0, 0);
        for (var y = 0; y + Height <= small.Height; y++)
            for (var x = 0; x + Width <= small.Width; x++)
            {
                var here = Normal(small.Pixels, y * small.Width + x, small.Width);
                double sum = 0;
                for (var i = 0; i < Mark.Length; i++) sum += Mark[i] * here[i];
                if (sum > best.Alike) best = (sum, (x0 + atX) / s + 2 * x - place.X - X, (y0 + atY) / s + 2 * y - place.Y - Y);
            }
        return best;
    }

    /// <summary>The block's brightness less its average, at a length of 1 (nothing in it: all 0), so two blocks' product sum says how alike they are.</summary>
    static double[] Normal(byte[] p, int at, int stride)
    {
        var v = new double[Width * Height];
        double sum = 0;
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++) sum += v[y * Width + x] = p[at + y * stride + x];
        var mean = sum / v.Length;
        double square = 0;
        for (var i = 0; i < v.Length; i++) square += (v[i] -= mean) * v[i];
        if (square < v.Length * 16) return new double[v.Length]; // a flat ground
        var by = 1 / Math.Sqrt(square);
        for (var i = 0; i < v.Length; i++) v[i] *= by;
        return v;
    }
}
