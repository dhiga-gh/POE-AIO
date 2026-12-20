using System.Globalization;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.Stash;

/// <summary>How an item's asking price stands beside what it goes for.</summary>
public enum AskVerdict { NoAsk, NotCompared, Right, TooLow, TooHigh }

/// <summary>An item's asking price beside its price, both in exalts. To: what to ask instead (too low, too high). Said: the verdict in words.</summary>
public sealed record Asking(AskVerdict Verdict, double? Ask, double? To, string Said);

/// <summary>
/// His shop's asking prices against the trade site's (round 64). Dillon 12-17 06:25 UTC: "In your shop, I just want to check whether things are priced
/// properly. So I want the Waystone screen grab kind of thing to also work here."
/// CLAUDE-CHOICE(ask-band): an asking price is right from a fifth under the lower of the item's two prices (undercut and accurate) to a quarter over the higher
/// one; outside that it is too low or too high, and the price to ask is the accurate one | IMPLIES: 12 or 18 chaos for an item at 14 to 15 is right, 10 is
/// too low and 20 too high. A difference of less than one exalted orb counts as right.
/// CLAUDE-CHOICE(ask-at-least): an item whose price is only "at least" (none or few alike are listed), asked for more than that, is "not compared", never "too
/// high" | IMPLIES: a rare good one he prices high by his own judgement is left alone; asked for less than it is worth at least, it is "too low".
/// CLAUDE-CHOICE(ask-nothing-notable): an item the price check finds nothing notable on has no price to compare with: "not compared" | IMPLIES: it is
/// neither marked in the game nor counted as right.
/// </summary>
public static partial class AskingPrices
{
    const double Under = 0.8, Over = 1.25, LeastEx = 1;

    [GeneratedRegex(@"~(?:b/o|price)\s+(?<amount>\d+(?:[.,]\d+)?)(?:/(?<per>\d+(?:[.,]\d+)?))?\s+(?<currency>[A-Za-z][\w-]*)", RegexOptions.IgnoreCase)] private static partial Regex NotePrice();

    /// <summary>The price a copied item's note sets ("~b/o 14 divine", "~price 400 exalted", "~price 1/2 divine"); null for another note or none.</summary>
    public static Price? InNote(string? note)
    {
        if (note is null || NotePrice().Match(note) is not { Success: true } m) return null;
        static double? Number(string s) => double.TryParse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        if (Number(m.Groups["amount"].Value) is not { } amount) return null;
        if (m.Groups["per"].Success) { if (Number(m.Groups["per"].Value) is not { } per) return null; amount /= per; }
        return new Price(amount, m.Groups["currency"].Value.ToLowerInvariant(), m.Value.StartsWith("~b/o", StringComparison.OrdinalIgnoreCase) ? "~b/o" : "~price");
    }

    /// <summary>How an item's asking price stands; its own price is the one it has now.</summary>
    public static Asking Of(PricedItem item, Engine e)
    {
        if (item.Listing.Price is not { } asked) return new Asking(AskVerdict.NoAsk, null, null, "no asking price read");
        var ask = e.ToExalted(asked);
        if (ask is not > 0) return new Asking(AskVerdict.NoAsk, null, null, $"asks {asked.Amount:0.##} {asked.Currency}, which has no rate");
        var asks = $"asks {e.Format(ask)}";
        if (item.Price is not { Ex: > 0 and { } ex } p)
            return new Asking(AskVerdict.NotCompared, ask, null, item.Price is null ? $"{asks}, not priced yet"
                : WhyNone(item.Price) is { Length: > 0 } why ? $"{asks}; {why}" : asks);
        var (lo, hi) = p.Undercut is > 0 and { } under ? (Math.Min(under, ex), Math.Max(under, ex)) : (ex, ex);
        if (ask < lo * Under && lo - ask >= LeastEx) return new Asking(AskVerdict.TooLow, ask, ex, $"{asks}, worth {(p.AtLeast ? "at least " : "")}{e.Format(ex)}");
        if (ask > hi * Over && ask - hi >= LeastEx)
            return p.AtLeast ? new Asking(AskVerdict.NotCompared, ask, null, $"{asks}; worth at least {e.Format(ex)}, too few alike are listed to say more")
                : new Asking(AskVerdict.TooHigh, ask, ex, $"{asks}, goes for {e.Format(ex)}");
        return new Asking(AskVerdict.Right, ask, null, $"{asks}, goes for {e.Format(ex)}");
    }

    static string WhyNone(PriceResult p) => p.Kind switch
    {
        "not-full" => p.Detail, "skipped" => "nothing notable on it, so not compared", "error" => "its price check failed", _ => p.Listed == 0 ? "none alike is listed" : "no price found",
    };

    /// <summary>A shop's items by verdict: the worst first (the furthest from the right price, as a share of it), then the rest as they lie.</summary>
    public static IReadOnlyList<(PricedItem Item, Asking Asking)> All(StashTab shop, Engine e) =>
        shop.Items.Select(i => (Item: i, Asking: Of(i, e)))
            .OrderBy(x => x.Asking.Verdict switch { AskVerdict.TooLow => 0, AskVerdict.TooHigh => 1, AskVerdict.Right => 2, AskVerdict.NotCompared => 3, _ => 4 })
            .ThenByDescending(x => x.Asking is { To: { } to, Ask: { } ask } ? Math.Abs(to - ask) : 0).ToList();

    /// <summary>Whether most of the shop's items came without an asking price in their copy, so his own listings on the trade site are needed.</summary>
    public static bool NeedsOwnListings(StashTab shop) => shop.Items.Count > 0 && shop.Items.Count(i => i.Listing.Price is null) * 2 > shop.Items.Count;

    static string Who(TradeItem i) => $"{i.Rarity}|{i.Name}|{i.BaseType}|{i.TypeLine}";

    /// <summary>
    /// The asking prices of the shop's items from his own listings on the trade site (PublicTabReader.ReadAsync), for the items whose copy gave none. The tab
    /// is the one whose items lie where the shop's do; an item there takes the price at its place, any other the price of the only listing of its name.
    /// Returns how many got one.
    /// </summary>
    public static int Take(StashTab shop, IReadOnlyList<StashTab> own)
    {
        var open = shop.Items.Where(i => i.Listing.Price is null).ToList();
        if (open.Count == 0) return 0;
        var listings = own.SelectMany(t => t.Items.Select(i => i.Listing)).Where(l => l.Price is not null).ToList();
        bool There(Listing l, PricedItem i) => l.X == i.Listing.X && l.Y == i.Listing.Y && Who(l.Item) == Who(i.Listing.Item);
        var tab = own.Select(t => (t.Name, There: t.Items.Count(x => shop.Items.Any(i => There(x.Listing, i))))).OrderByDescending(t => t.There).FirstOrDefault();
        var took = 0;
        foreach (var item in open)
        {
            var found = tab.There > 0 ? listings.FirstOrDefault(l => l.StashName == tab.Name && There(l, item)) : null;
            if (found is null && item.Listing.Item.Name.Length > 0 && listings.Where(l => Who(l.Item) == Who(item.Listing.Item)).ToList() is [var only]) found = only;
            if (found is null) continue;
            item.Listing = Priced(item.Listing, found.Price);
            took++;
        }
        return took;
    }

    static Listing Priced(Listing l, Price? price) => new() { Id = l.Id, StashName = l.StashName, X = l.X, Y = l.Y, Item = l.Item, Price = price };
}
