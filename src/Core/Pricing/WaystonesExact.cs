using System.Globalization;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>A listing a Waystone search gave: its id, price in exalts and numbers. Kept with the search, so a later Waystone can be measured against it.</summary>
public readonly record struct WaystoneSeen(string Id, double Ex, WaystoneGroup Numbers);

/// <summary>
/// A Waystone priced by its own numbers (round 61). Dillon 12-17 02:2x UTC, about his last page: "a lot of these waystones here, I think should be worth more
/// than what you're saying they are. And I want you to put in the exact values for the waystone modifiers to see why they are coming out low. Like one of
/// these is like 50% rarity on it. One of these is 45% rarity, 30% effectiveness."
/// VERIFIED 12-16 on the trade site (tier 15 and up, instant buyout; chaos): Monster Rarity 45 with Effectiveness 30 is 33, its step (40+, 30+) 18; with Pack
/// Size 10 as well it is 60. Rarity 62, Effectiveness 13, Item Rarity 30 is 13 and with its Pack Size 14 the cheapest ask 20, its step (60+, 30+) 9. Rarity 67
/// is 7, its step 4. So a step's cheapest listings sit at the step's foot, and the numbers under 30 and the pack size were not asked at all.
/// The steps stay: they are the card's list, they price the cheap ones, and they say which Waystones are worth a search of their own.
/// CLAUDE-CHOICE(waystone-own-numbers, since round 73 only for one he checks himself): a Waystone is searched with at least its own Monster Rarity, Effectiveness, Item Rarity and Pack Size | IMPLIES: its
/// price is what the cheapest ones at least as good on all four go for; the Waystone Drop Chance is not asked (it follows the other numbers).
/// RETIRED round 73 - was CLAUDE-CHOICE(waystone-own-when-it-matters): no search of its own when the listings at hand already settle it: five or more at least as good on all four
/// numbers that go for under a tenth of his notable price, or for at most a quarter more than the dearest search it is at least as good as | IMPLIES: the
/// cheap ones of a page take no search each, and one Waystone's search settles others like it.
/// CLAUDE-CHOICE(waystone-own-few): with fewer than 6 priced listings as good as it, its Pack Size is left out; its price is that search's, or the cheapest
/// ask among the 3 to 5 that are as good on all four when that is more | IMPLIES: one or two asking prices never set a price.
/// Round 73 (his 12-18 06:12 UTC words, WaystonesTable.cs): a page's Waystones get no search of their own any more - they are priced from the price table's
/// searches (waystone-from-table). waystone-own-when-it-matters is gone with it.
/// CLAUDE-CHOICE(waystone-own-on-ask): one Waystone he checks himself on the Price check page still gets its own search (with the two above) | IMPLIES: that
/// page lists the listings it was compared with, one search a check.
/// </summary>
public sealed partial class WaystonePricer
{
    const int EnoughAsGood = 5, EnoughOwn = 6;

    /// <summary>
    /// Round 94: a Waystone the price table prices at a fair share of his notable price or more gets its own search as well. Dillon 12-21 00:13 UTC: "steel
    /// order was also just wrong it read it at 11 then after a search was 15 thats a fairly notable price 11 chaos" / "it should probably check in that case".
    /// (The trace: a tier 16 Waystone of Effectiveness 41, Item Rarity 12, Pack Size 15 had 7 of the table's listings as good as it, so the table priced it,
    /// 12 chaos at 12.8 exalts a chaos; its own search 8 minutes later said 15.5.)
    /// CLAUDE-CHOICE(waystone-own-when-notable-ish): the share is 40% of his notable price | IMPLIES: at his 1 divine (24.5 chaos on 12-21) a table price of 9.8
    /// chaos or more is checked by its own search; the window before a run counts those searches (ExactAbout); one searched stays priced by it while fresh.
    /// </summary>
    public const double OwnShareOfNotable = 0.4;

    /// <summary>A table price worth checking by its own search (waystone-own-when-notable-ish).</summary>
    bool WorthOwn(WaystonePrice p) => p.Search is null && p.Ex is { } ex && e.ThresholdEx > 0 && ex >= e.ThresholdEx * OwnShareOfNotable;

    public static WaystoneGroup Exact(WaystoneStats s) => new(s.Tier, s.MonsterRarity, s.Effectiveness, s.ItemRarity, s.PackSize);

    List<WaystoneSearch> At(int tier, DateTime oldest)
    {
        Load();
        lock (_lock) return _searches.Values.Where(s => s.League == e.Settings.League && s.Sellers == Sellers && s.Group.Tier == tier && s.AtUtc >= oldest).ToList();
    }

    /// <summary>A Waystone's price from what is at hand: its own search (one he checked himself), else (round 73) the price table's searches under it
    /// (waystone-from-table); null while a table search just under it is not at hand. oldest: only searches made after it count (else those still fresh).
    /// tableOnly (round 76): the table's price alone, as if it had no search of its own (the tracer's comparison, WaystoneTrace).</summary>
    public WaystonePrice? Settled(WaystoneStats stats, DateTime? oldest = null, bool tableOnly = false, bool withoutOwn = false)
    {
        var own = Wanted(stats); // round 76: its Pack Size left out while it is not counted (waystone-pack-size-t147)
        var since = oldest ?? DateTime.UtcNow - FreshFor;
        if (!tableOnly && Known(own) is { } mine && mine.AtUtc >= since && Own(stats, mine, since) is { } price) return price;
        if (!TableReady(stats, since)) return null;
        // Only the searches it is at least as good as: their cheapest that are as good as it are its own cheapest, in order (a search of its own would
        // list each of them, and none cheaper).
        // withoutOwn (round 77, the tracer): its own search left out too, so the line says what the table alone gives (in round 76 the table's answer counted
        // the own search's listings, and always came out the same as it).
        var under = At(stats.Tier, since).Where(s => own.AtLeast(s.Group) && !(withoutOwn && s.Group == own)).ToList();
        var dearest = under.Select(s => Price(s.Group)).OfType<WaystonePrice>().Where(p => p.Ex is not null).MaxBy(p => p.Ex);
        if (dearest is null) return null;
        var asGood = under.SelectMany(s => s.Seen ?? []).Where(x => x.Numbers.AtLeast(own with { Tier = x.Numbers.Tier }) && x.Numbers.Tier >= own.Tier)
            .DistinctBy(x => x.Id).Select(x => x.Ex).Order().ToList();
        if (asGood.Count >= EnoughAsGood && PricePick.Pick(asGood, e.Settings.Pricing.SkipCheapest, e.Settings.Pricing.SampleSize) is { Ex: { } most } pick)
            return new WaystonePrice(own, Math.Max(most, dearest.Ex!.Value), pick.Used, null, dearest.From, dearest.FromSearch)
            {
                Asks = asGood, Said = $"median of {pick.Used} of the {asGood.Count} cheapest the price table found that are at least as good on {ComparedWords} ({own.Words})",
            };
        var listed = dearest.FromSearch.Listed;
        return new WaystonePrice(own, dearest.Ex, dearest.Used, null, dearest.From, dearest.FromSearch)
        {
            AtLeast = true,
            Said = $"at least what {dearest.From.Words} go for (median of {dearest.Used} cheapest of {listed} listed): {(asGood.Count == 0 ? "none" : $"only {asGood.Count}")} "
                + $"of the price table's listings {(asGood.Count == 1 ? "is" : "are")} as good on {ComparedWords} ({own.Words})",
        };
    }

    /// <summary>The price from its own search: with enough listed their median, else with its Pack Size left out (waystone-own-few); null when that one is not
    /// at hand.</summary>
    WaystonePrice? Own(WaystoneStats stats, WaystoneSearch own, DateTime since)
    {
        var g = own.Group;
        if (own.Cheapest.Count >= EnoughOwn)
        {
            var (ex, used) = Pick(own);
            return new WaystonePrice(g, ex, used, own, g, own);
        }
        var wider = Wider(stats, g, since);
        if (wider?.Ex is not { } least) return null;
        var ask = own.Cheapest.Count >= 3 ? Undercut(own.Cheapest).First : null;
        if (ask > least)
            return new WaystonePrice(g, ask, own.Cheapest.Count, own, g, own) { Said = $"the cheapest of only {own.Listed} listed ({string.Join(", ", own.Cheapest.Select(x => e.Format(x)))})" };
        return new WaystonePrice(g, least, wider.Used, own, wider.From, wider.FromSearch);
    }

    /// <summary>Its price with the Pack Size left out, or its step's when that has too few too.</summary>
    WaystonePrice? Wider(WaystoneStats stats, WaystoneGroup g, DateTime since)
    {
        var bare = g with { PackSize = 0 };
        if (g.PackSize > 0 && !(Known(bare) is { } k && k.AtUtc >= since)) return null;
        if (Known(bare) is { } b && b.AtUtc >= since && b.Cheapest.Count >= EnoughOwn)
        {
            var (ex, used) = Pick(b);
            return new WaystonePrice(bare, ex, used, b, bare, b);
        }
        return Price(Foot(stats)); // round 76: the cell it falls in (was its round 60 step's price)
    }

    /// <summary>A Waystone's price, with the searches it still needs: (round 73) the price table's searches just under it when they are not at hand, and
    /// none of its own (waystone-from-table). ownSearch: its own search, and the wider ones when few are listed (one Waystone he asked about himself,
    /// waystone-own-on-ask).</summary>
    public async Task<WaystonePrice> PriceAsync(WaystoneStats stats, CancellationToken ct, bool ownSearch = false, DateTime? since = null)
    {
        var oldest = since ?? DateTime.UtcNow - FreshFor;
        if (!ownSearch)
        {
            if (Settled(stats, oldest) is { AtLeast: false } settled && !WorthOwn(settled)) return settled;
            // Round 76: the cell it falls in, searched when it is not at hand (the background table has it at hand most times, WaystonesBackground.cs).
            foreach (var cell in CellsUnder(stats).Prepend(new WaystoneGroup(stats.Tier, 0, 0, 0)).Distinct())
                if (!(Known(cell) is { } known && known.AtUtc >= oldest)) await SearchAsync(cell, ct, fresh: true);
            if (Settled(stats, oldest) is { AtLeast: false } table && !WorthOwn(table)) return table;
            // CLAUDE-CHOICE(waystone-outlier-own): with fewer than 5 of the table's listings as good on its own numbers it gets its own search (his 12-18
            // 08:31 UTC: "in the case that they're out of the range, it sounds like we'll just do an individual search for them") | IMPLIES: a page's rare
            // combinations cost a search each when it is priced (the window counts them first, ExactAbout); a common one costs none.
        }
        async Task<WaystoneSearch> Search(WaystoneGroup g) => await SearchAsync(g, ct, fresh: !(Known(g) is { } k && k.AtUtc >= oldest));
        var exact = Wanted(stats);
        var own = await Search(exact);
        if (own.Cheapest.Count < EnoughOwn)
        {
            var bare = exact with { PackSize = 0 };
            var wider = exact.PackSize > 0 ? await Search(bare) : own;
            if (wider.Cheapest.Count < EnoughOwn) await Search(Foot(stats));
        }
        return Own(stats, own, oldest) ?? Settled(stats, oldest, tableOnly: true) ?? await PriceAsync(Foot(stats), ct);
    }

    /// <summary>The different Waystones of a page by their own numbers, the dearest steps first, as they are searched.</summary>
    public IReadOnlyList<WaystoneStats> ExactFor(IEnumerable<WaystoneStats> page) =>
        page.DistinctBy(Exact).OrderByDescending(s => Price(WaystoneGroup.Of(s))?.Ex ?? 0).ThenByDescending(s => s.MonsterRarity + 2 * s.Effectiveness + s.ItemRarity + s.PackSize).ToList();

    /// <summary>About how many of them need a search of their own (round 76, waystone-outlier-own): those the table at hand prices only "at least", or
    /// (round 94) at 40% of his notable price or more, and with no fresh search of their own. One whose cell is not at hand yet is not counted (the table
    /// may settle it).</summary>
    public int ExactAbout(IEnumerable<WaystoneStats> page) =>
        page.DistinctBy(Wanted).Count(s => !(Known(Wanted(s)) is { } k && DateTime.UtcNow - k.AtUtc < FreshFor) && Settled(s, tableOnly: true) is { } p && (p.AtLeast || WorthOwn(p)));

    /// <summary>Every Waystone's price read from the price table, one after another, after its searches (PrepareAsync); each is reported when it is done.</summary>
    public async Task PrepareExactAsync(IReadOnlyList<WaystoneStats> page, IProgress<(WaystoneStats Stats, WaystonePrice Price)>? progress, CancellationToken ct, DateTime? since = null)
    {
        foreach (var s in page)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((s, await PriceAsync(s, ct, since: since)));
        }
    }

    static WaystoneSeen? SeenOf(Listing l, double? ex) => ex is { } price && price > 0 && double.IsFinite(price) && WaystoneStats.Of(l.Item) is { } s ? new WaystoneSeen(l.Id, price, Exact(s)) : null;
}
