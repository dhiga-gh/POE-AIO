using PoE2PriceTool.Config;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.Bases;

/// <summary>One line of an attempt: how many of an item it uses, and one's price in exalts from the Currency Exchange (null: the exchange has none).</summary>
public sealed record AttemptLine(string Name, int Count, double? EachEx)
{
    public double? TotalEx => EachEx is { } each ? each * Count : null;
}

/// <summary>
/// The cost of one attempt on a crafting base: its lines, the base's own price when it is counted, and the total in exalts, chaos and divines
/// (Chaos and Divine null while the exchange has no price for them). BaseMissing: the base is counted but has no price yet, so it is left out.
/// </summary>
public sealed record AttemptTotal(double? BaseEx, bool BaseCounted, bool BaseMissing, IReadOnlyList<AttemptLine> Lines, double Ex, double? Chaos, double? Divine)
{
    /// <summary>The lines left out of the total: the exchange has no price for them.</summary>
    public IEnumerable<AttemptLine> Unpriced => Lines.Where(l => l.EachEx is null);

    /// <summary>Nothing counted and nothing left out: the attempt is empty.</summary>
    public bool IsEmpty => Lines.Count == 0 && !BaseCounted;

    /// <summary>At least one part of the attempt has a price, so the total means something.</summary>
    public bool AnyPriced => Lines.Any(l => l.EachEx is not null) || BaseCounted && !BaseMissing;
}

/// <summary>An outcome against the attempt: what it sells for minus the attempt's total, in exalts, chaos and divines (null where there is no price).</summary>
public sealed record OutcomeDifference(double Ex, double? Chaos, double? Divine);

/// <summary>
/// The cost of an attempt on a crafting base. Dillon 12-06 03:26: "Something I'd like to do as well as a note is like setting up like a pricing
/// calculator, like how much is it going to cost you to do an attempt here sort of thing. So then when you click it, you can like maybe so you can click
/// like, oh, I'm going to have to use a null and a perfect augmentation, so that adds to the price here, and you can figure out what the total price is in
/// exalts, chaos, or divines." 12-05 23:27: "So like we have to think about the input cost of it. So let's say we have something with like a rare with 4
/// lines ... And then let's say that's going for like 2 exalts. Then we add up the price of a null." - the base's own price plus what is used on it.
/// </summary>
public static class AttemptCost
{
    /// <summary>
    /// The crafting currencies offered as one-click buttons (the page shows only those the exchange prices).
    /// CLAUDE-CHOICE(attempt-common-list): Transmutation, Augmentation, Regal, Exalted and Chaos each with its Greater and Perfect forms, then Alchemy,
    /// Annulment, Divine, Vaal and Fracturing - the lead's list; omens, bones and essences come from the search over every priced item.
    /// </summary>
    public static readonly IReadOnlyList<string> Common =
    [
        "Orb of Transmutation", "Greater Orb of Transmutation", "Perfect Orb of Transmutation",
        "Orb of Augmentation", "Greater Orb of Augmentation", "Perfect Orb of Augmentation",
        "Regal Orb", "Greater Regal Orb", "Perfect Regal Orb",
        "Exalted Orb", "Greater Exalted Orb", "Perfect Exalted Orb",
        "Chaos Orb", "Greater Chaos Orb", "Perfect Chaos Orb",
        "Orb of Alchemy", "Orb of Annulment", "Divine Orb", "Vaal Orb", "Fracturing Orb",
    ];

    /// <summary>An item's exchange price by its name: the item names' own id first, else the first priced item of that name.</summary>
    public static Rate? Find(CurrencyRates rates, string name) =>
        rates.ByName(name) ?? rates.All.Values.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>One's price in exalts, or null when the exchange has no usable price.</summary>
    public static double? EachEx(CurrencyRates rates, string name) => Find(rates, name)?.Ex is { } ex && double.IsFinite(ex) && ex > 0 ? ex : null;

    /// <summary>
    /// The attempt's total: each line at its exchange price, plus the base's own price (its last refresh) when CountBasePrice is on.
    /// CLAUDE-CHOICE(attempt-unpriced-out): a line the exchange has no price for, and a counted base with no price yet, are left out of the total (the
    /// page says which), so the total is never a guess.
    /// </summary>
    public static AttemptTotal Work(CraftingBase b, double? baseEx, CurrencyRates rates)
    {
        var lines = b.Attempt.Where(a => a.Count > 0 && a.Name.Length > 0).Select(a => new AttemptLine(a.Name, a.Count, EachEx(rates, a.Name))).ToList();
        var ex = lines.Sum(l => l.TotalEx ?? 0);
        var baseMissing = b.CountBasePrice && baseEx is null;
        if (b.CountBasePrice && baseEx is { } be) ex += be;
        var (chaos, divine) = InChaosAndDivines(ex, rates);
        return new AttemptTotal(baseEx, b.CountBasePrice, baseMissing, lines, ex, chaos, divine);
    }

    /// <summary>An amount of exalts in chaos and in divines at the exchange's rates (null where the exchange has no price).</summary>
    public static (double? Chaos, double? Divine) InChaosAndDivines(double ex, CurrencyRates rates)
    {
        var chaosEx = rates.ById(CurrencyRates.ChaosId)?.Ex;
        var divEx = rates.DivineEx;
        return (chaosEx is { } c && double.IsFinite(c) && c > 0 ? ex / c : null, double.IsFinite(divEx) && divEx > 0 ? ex / divEx : null);
    }

    /// <summary>
    /// What an outcome sells for minus the attempt's total (Dillon 12-06 04:33: "And then you can calculate the difference"); null when the outcome has
    /// no price, or nothing in the attempt has one.
    /// CLAUDE-CHOICE(difference-needs-attempt): with nothing in the attempt priced there is no difference (it would only repeat the sale price).
    /// </summary>
    public static OutcomeDifference? Difference(double? sellsForEx, AttemptTotal attempt, CurrencyRates rates)
    {
        if (sellsForEx is not { } sells || !attempt.AnyPriced) return null;
        var ex = sells - attempt.Ex;
        var (chaos, divine) = InChaosAndDivines(ex, rates);
        return new OutcomeDifference(ex, chaos, divine);
    }
}
