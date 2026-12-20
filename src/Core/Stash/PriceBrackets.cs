namespace PoE2PriceTool.Stash;

/// <summary>
/// The price brackets of the Stash tabs page's right-hand card (round 82, in the Notable card's place). Dillon 12-19 23:35 UTC: "And then the right side of
/// the thing is pretty useless, the notable section. If we want to do like different price brackets, that's probably better."
/// CLAUDE-CHOICE(stash-brackets-edges): five brackets set by his notable price (Settings): 5 times it and up, 2 to 5 times, 1 to 2 times, half of it to it,
/// and under half; each edge is the 1-2-5 number nearest to it in his "Prices in" currency | IMPLIES: at his 22.2 chaos the brackets are 100 chaos and up,
/// 50 to 100, 20 to 50, 10 to 20 and under 10; a new notable price or another "Prices in" currency moves them; two edges that round alike make one bracket
/// fewer.
/// </summary>
public static class PriceBrackets
{
    /// <summary>The brackets' lower edges in exalts, the dearest first; the last is 0 (under the one before). unitEx: exalts in one of his "Prices in"
    /// currency.</summary>
    public static IReadOnlyList<double> Edges(double notableEx, double unitEx)
    {
        if (!(unitEx > 0) || !double.IsFinite(unitEx)) unitEx = 1;
        var edges = new List<double>();
        foreach (var times in new[] { 5, 2, 1, 0.5 })
        {
            var at = Nice(notableEx * times / unitEx) * unitEx;
            if (at > 0 && (edges.Count == 0 || at < edges[^1] * (1 - 1e-9))) edges.Add(at);
        }
        edges.Add(0);
        return edges;
    }

    /// <summary>The 1-2-5 number nearest to v, as a share of it (44.4 gives 50, 22.2 gives 20, 111 gives 100, 11.1 gives 10); 0 for nothing.</summary>
    public static double Nice(double v)
    {
        if (!(v > 0) || !double.IsFinite(v)) return 0;
        var decade = Math.Pow(10, Math.Floor(Math.Log10(v)));
        return new[] { 1.0, 2, 5, 10 }.Select(m => m * decade).MinBy(c => Math.Abs(Math.Log(c / v)));
    }

    /// <summary>The bracket a price lies in: 0 the dearest.</summary>
    public static int Of(IReadOnlyList<double> edges, double ex)
    {
        for (var i = 0; i < edges.Count - 1; i++)
            if (ex >= edges[i] * (1 - 1e-9)) return i;
        return edges.Count - 1;
    }
}
