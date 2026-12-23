namespace PoE2PriceTool.Stash;

/// <summary>
/// The price brackets of the Stash tabs page's right-hand card (round 82, in the Notable card's place). Dillon 12-19 23:35 UTC: "And then the right side of
/// the thing is pretty useless, the notable section. If we want to do like different price brackets, that's probably better."
/// CLAUDE-CHOICE(stash-brackets-edges): five brackets set by his notable price (Settings): 5 times it and up, 2 to 5 times, 1 to 2 times, half of it to it,
/// and under half; each edge is the 1-2-5 number nearest to it in his "Prices in" currency | IMPLIES: at his 22.2 chaos the brackets are 100 chaos and up,
/// 50 to 100, 20 to 50, 10 to 20 and under 10; a new notable price or another "Prices in" currency moves them; two edges that round alike make one bracket
/// fewer.
/// Round 94, Dillon 12-20 23:52 UTC: "there needs to be more brackets for under 10 because they are like basically everything down to 3 chaos needs to be priced.
/// So maybe we can do like a 10, like a 9 to 5, and then 5 to 3, or 4 to 3, 4 and 3 would be good."
/// CLAUDE-CHOICE(stash-brackets-down-to-3): two more edges, a quarter of his notable price (the 1-2-5 number nearest) and 0.15 of it (the nearest of 1, 2, 3
/// and 5), so at his 22.2 chaos the brackets go on 10 to 20, 5 to 10, 3 to 5 and under 3 | IMPLIES: CLAUDE'S READING (not his words): his "9 to 5" is the
/// 5 to 10 bracket and his "4 and 3" the 3 to 5 bracket; the edges follow his notable price as the others do, so a dearer notable price moves them up too.
/// Round 110 (found 12-23): with the divine at 26.4 chaos, 0.15 of it is 3.96 chaos, whose nearest of 1, 2, 3 and 5 is 5 - the same as the edge above, so the
/// 3 to 5 bracket he asked for was gone ("5 to 10, under 5").
/// CLAUDE-CHOICE(stash-brackets-last-rounds-down): the last edge (0.15 of his notable price) rounds DOWN to 1, 2, 3 or 5 | IMPLIES: at a notable price of 20
/// to 33 chaos the last edge is 3 chaos; at 22.2 chaos as before; at 1 divine in divines a 0.1 divine edge comes back (0.15 rounds down to 0.1).
/// </summary>
public static class PriceBrackets
{
    /// <summary>The brackets' lower edges in exalts, the dearest first; the last is 0 (under the one before). unitEx: exalts in one of his "Prices in"
    /// currency.</summary>
    public static IReadOnlyList<double> Edges(double notableEx, double unitEx)
    {
        if (!(unitEx > 0) || !double.IsFinite(unitEx)) unitEx = 1;
        var edges = new List<double>();
        foreach (var (times, threes) in new[] { (5.0, false), (2, false), (1, false), (0.5, false), (0.25, false), (0.15, true) })
        {
            var at = Nice(notableEx * times / unitEx, threes, down: threes) * unitEx; // stash-brackets-last-rounds-down
            if (at > 0 && (edges.Count == 0 || at < edges[^1] * (1 - 1e-9))) edges.Add(at);
        }
        edges.Add(0);
        return edges;
    }

    /// <summary>The 1-2-5 number nearest to v, as a share of it (44.4 gives 50, 22.2 gives 20, 111 gives 100, 11.1 gives 10); 0 for nothing. threes: 3 may
    /// be picked too (3.33 gives 3). down: the largest at or under v instead (3.96 gives 3).</summary>
    public static double Nice(double v, bool threes = false, bool down = false)
    {
        if (!(v > 0) || !double.IsFinite(v)) return 0;
        var decade = Math.Pow(10, Math.Floor(Math.Log10(v)));
        var picks = (threes ? new[] { 1.0, 2, 3, 5, 10 } : new[] { 1.0, 2, 5, 10 }).Select(m => m * decade);
        return down ? picks.Where(c => c <= v * (1 + 1e-9)).DefaultIfEmpty(decade).Max() : picks.MinBy(c => Math.Abs(Math.Log(c / v)));
    }

    /// <summary>The bracket a price lies in: 0 the dearest.</summary>
    public static int Of(IReadOnlyList<double> edges, double ex)
    {
        for (var i = 0; i < edges.Count - 1; i++)
            if (ex >= edges[i] * (1 - 1e-9)) return i;
        return edges.Count - 1;
    }
}
