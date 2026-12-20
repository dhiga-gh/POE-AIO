using System.Globalization;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// The two prices an item gets from the listings its search read: the accurate price, from the ones about as good as it, and an undercut. Dillon 12-16
/// 15:26 UTC (his Khanda at 45 div, "Median of the 3 cheapest of 4 listed", with a worse and a better one counted in): "right now we're like averaging the
/// price across all of them, when really it's like it should be averaged across the about as good. Like maybe we even just need to list like two things here
/// of like an undercut, a accurate price, and then if you just did those two, that'd be good."
/// CLAUDE-CHOICE(accurate-price): the accurate price is the middle (median) of every listing read that is about as good as the item, by the groups its page
/// shows (ListingGrades.Grade) - the middle, as the prices were before, so one listing at ten times the rest does not move it as it would an average. The
/// cheapest one is left out only when there are three or more and it is under half of the next (often bait), where until now the cheapest of four or more
/// always was | IMPLIES: the worse and better ones no longer count; with two, the price is halfway between them.
/// CLAUDE-CHOICE(none-as-good): with none about as good, the price is the old pick over all of them (CurrencyRates.PricePick) but never above the cheapest
/// better one, and its words say so ("none about as good: ...") | IMPLIES: such a price is a guess between the worse and the better ones.
/// RETIRED round 74 for none-at-least: Dillon 12-18 06:49 UTC ("the pricing keeps being wrong ... because you keep just ignoring the tiers") and 06:5x
/// ("this for reference is a div not 4.75 chaos so its drastically off") - a price from listings below his tier is the price he says is wrong.
/// CLAUDE-CHOICE(none-at-least): with none about as good, the price is AT LEAST the dearest listing read (AtLeast): the site lists them cheapest first, so
/// every listing as good as his costs that or more; never above the cheapest better one, and then not "at least" | IMPLIES: his ring with nothing as good
/// in the 30 cheapest reads "at least" the 30th's price, not the middle of the 5 cheapest worse ones; a stash tab's run (10 read) the same from its 10.
/// CLAUDE-CHOICE(undercut-price): the undercut goes under the cheapest listing that is as good as the item or better - a better one for less would sell
/// first - by one of its own currency, or 5% when that is less; a better one at under half of the accurate price is taken as bait | IMPLIES: 45 div gives
/// 44, 3 div gives 2.85; a worse listing for less is not undercut. With none as good, there is an undercut only when it is not above the accurate price.
/// </summary>
public static partial class TwoPrices
{
    /// <summary>How many listings about as good a price check looks for before it stops reading more (ItemPricer.RunAsync, as-good-pages).</summary>
    public const int AsGoodWanted = 3;

    /// <summary>A cheapest listing under this share of the next one is taken as bait.</summary>
    const double BaitShare = 0.5;

    /// <summary>The most an undercut goes under the listing, as a share of its price (else one of its currency).</summary>
    const double UndercutShare = 0.05;

    /// <summary>The priced listings about as good as the item, counted.</summary>
    public static int AsGoodCount(IEnumerable<ListingGrades.Graded> graded, Engine e)
    {
        var about = ListingGrades.About(e.Settings);
        return graded.Count(g => Priced(g) && g.Group == about);
    }

    static bool Priced(ListingGrades.Graded g) => g.Ex is { } ex && ex > 0 && double.IsFinite(ex);

    /// <summary>A search's result with its two prices and the words of how they were found, in place of the pick over every listing.</summary>
    public static PriceResult Put(PriceResult result, TradeItem item, Engine e, PriceOptions o) =>
        result.Kind is "similar" or "unique" && result.Listings.Count > 0 ? From(result, ListingGrades.Grade(result, item, e, o), e) : result;

    /// <summary>The same from listings already graded (the command line's check of the logged price checks).</summary>
    public static PriceResult From(PriceResult result, IEnumerable<ListingGrades.Graded> graded, Engine e)
    {
        var about = ListingGrades.About(e.Settings);
        var priced = graded.Where(Priced).OrderBy(g => g.Ex).ToList();
        if (priced.Count == 0) return result; // "N listed, none priced in a known currency"
        var guard = e.Settings.Pricing.SkipCheapest > 0;
        var good = priced.Where(g => g.Group == about).ToList();
        var (kept, bait) = WithoutBait(good.Count > 0 ? good : priced, guard);
        double accurate;
        string words;
        var atLeast = false;
        if (good.Count > 0)
        {
            accurate = Median(kept);
            words = $"median of {kept.Count} about as good of {result.Listed} listed";
        }
        else
        {
            // none-at-least: the dearest one read (priced is cheapest first), bait or not.
            accurate = priced[^1].Ex!.Value;
            atLeast = true;
            words = $"none about as good: at least the dearest of {priced.Count} cheapest of {result.Listed} listed";
            if (kept.FirstOrDefault(g => g.Group == ListingGrades.Better) is { } better && better.Ex < accurate)
            {
                accurate = better.Ex!.Value;
                atLeast = false;
                words = $"none about as good: {CheapestBetter} of {result.Listed} listed";
            }
        }
        var left = string.Join(", ", new[] { bait is null ? "" : "1 far cheaper one", result.Left }.Where(x => x.Length > 0));
        var (undercut, of) = Undercut(kept, priced, accurate, good.Count > 0, e);
        // A check run's fixture has its words in Detail alone.
        var compared = result.Compared.Length > 0 ? "compared: " + result.Compared : Split(result.Detail).Compared;
        return result with
        {
            Ex = accurate, AsGood = good.Count > 0 ? kept.Count : 0, Undercut = undercut, UndercutOf = of, AtLeast = atLeast,
            Detail = $"{words}{(left.Length > 0 ? $" ({left} left out)" : "")} - {compared}",
        };
    }

    /// <summary>The listings, cheapest first, without a cheapest one that is far under the next (accurate-price).</summary>
    static (List<ListingGrades.Graded> Kept, ListingGrades.Graded? Bait) WithoutBait(List<ListingGrades.Graded> sorted, bool guard) =>
        guard && sorted.Count >= 3 && sorted[0].Ex < sorted[1].Ex * BaitShare ? (sorted.Skip(1).ToList(), sorted[0]) : (sorted, null);

    static double Median(List<ListingGrades.Graded> sorted)
    {
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid].Ex!.Value : (sorted[mid - 1].Ex!.Value + sorted[mid].Ex!.Value) / 2;
    }

    /// <summary>The undercut price and what it goes under (undercut-price). kept: the listings the accurate price is from; priced: every one with a price.</summary>
    static (double? Ex, string Of) Undercut(List<ListingGrades.Graded> kept, List<ListingGrades.Graded> priced, double accurate, bool anyGood, Engine e)
    {
        var rivals = (anyGood ? kept.Concat(priced.Where(g => g.Group == ListingGrades.Better && g.Ex >= accurate * BaitShare)) : kept.Where(g => g.Group == ListingGrades.Better))
            .OrderBy(g => g.Ex).ToList();
        if (rivals.Count == 0) return (null, "nothing as good or better is listed");
        var first = rivals[0];
        var ex = first.Ex!.Value;
        var one = first.Listing.Price is { Amount: > 0 } p ? ex / p.Amount : ex; // one of its currency, in exalts
        var under = ex - Math.Min(one, ex * UndercutShare);
        var better = first.Group == ListingGrades.Better;
        if (!anyGood && under > accurate) return (null, $"none as good is listed; the cheapest better one is {Asked(first, e)}");
        return (under, $"under the cheapest {(better ? "better one" : "as good")}, {Asked(first, e)}");
    }

    /// <summary>A listing's price as its seller wrote it, in the page's short words ("45 div").</summary>
    static string Asked(ListingGrades.Graded g, Engine e) =>
        g.Listing.Price is { } p ? $"{p.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {Word(p.Currency)}" : e.Format(g.Ex);

    static string Word(string currency) => currency switch { "exalted" => "ex", "divine" => "div", _ => currency };

    /// <summary>
    /// A price's Detail split for the page: "median of 3 about as good of 4 listed (its own listing left out) - compared: ..." -> ("Median of the 3 about as
    /// good", "of 4 listed (its own listing left out)", "compared: ..."); a detail of another form is all "compared" (shown whole under the figure).
    /// </summary>
    public static (string Median, string Listed, string Compared) Split(string detail)
    {
        var m = DetailForm().Match(detail);
        if (!m.Success) return ("", "", detail);
        var listed = int.TryParse(m.Groups["listed"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n.ToString("N0", CultureInfo.InvariantCulture) : m.Groups["listed"].Value;
        var count = m.Groups["count"].Value;
        var none = m.Groups["none"].Success;
        var median = m.Groups["better"].Success ? "None about as good: " + CheapestBetter
            : m.Groups["least"].Success ? $"At least: none about as good in the {count} cheapest, the dearest of them"
            : m.Groups["what"].Value == "cheapest" ? $"{(none ? "None about as good: median" : "Median")} of the {count} cheapest"
            : count == "1" ? "The 1 about as good" : $"Median of the {count} about as good";
        return (median, $"of {listed} listed{m.Groups["left"].Value}", m.Groups["rest"].Value.Trim());
    }

    /// <summary>What the price is when it was capped at the cheapest better one (none-as-good).</summary>
    const string CheapestBetter = "the cheapest better one";

    [GeneratedRegex(@"^(?<none>none about as good: )?(?:median of (?<count>\d+) (?<what>cheapest|about as good)|(?<least>at least the dearest of (?<count>\d+) cheapest)|(?<better>" + CheapestBetter + @")) of (?<listed>\d+) listed(?<left> \([^)]*left out\))?(?:\s*-\s*(?<rest>.*))?$",
        RegexOptions.Singleline)]
    private static partial Regex DetailForm();
}
