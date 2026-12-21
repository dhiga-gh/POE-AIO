namespace PoE2PriceTool.Pricing;

/// <summary>
/// The Waystones' price table (round 73). Dillon 12-18 06:12 UTC: "I thought the whole point was we're pulling these tables so that we wouldn't need to do
/// individual pulls of the Waystones. Like, is there not a way for us to like do more generic pulls for it all and then just ballpark it using that at
/// different combinations? And then that way we can have like one set for a period of time?" - and 12-17 00:42 UTC: "do searches on those to get the
/// baseline price of them to then price check a tab, so you don't have to individually look up the price of each one of them."
/// Round 61's search for each Waystone by its own numbers (CLAUDE-CHOICE waystone-own-numbers, WaystonesExact.cs) went against those words: on his 12-17
/// 23:08 page it made 22 of the 30 searches (his log). Now a page's Waystones are priced from the table's searches alone; one Waystone he checks himself
/// on the Price check page still gets its own search, as it lists what it was compared with.
/// VERIFIED 12-18 offline on that page's 30 searches (a copy of data/waystone-prices.json): the step each Waystone is in priced 10 of the 22 within half to
/// double of its own search; the ones it missed by most were the combinations - Effectiveness 31 with Item Rarity 52 (262 ex, its step 5 ex), Pack Size 32
/// and 35 (84 and 48 ex, its step 3 ex), Monster Rarity 41 with Pack Size 22 (36 ex, its step 3 ex). So the table holds those combinations, Pack Size too.
/// CLAUDE-CHOICE(waystone-table): the table's searches, each for a tier and up - no number asked; his Monster Rarity steps 30, 40, 50, 60 with 65, 70 and 80;
/// Effectiveness 30 and 40; Item Rarity 30, 50 and 60; Pack Size 20 and 30; Monster Rarity 40, 50 and 60 each with Effectiveness 30, with Item Rarity 50,
/// with Pack Size 20 and with Pack Size 30; Effectiveness 30 with Item Rarity 50 and with Pack Size 20; Item Rarity 50 with Pack Size 20; Item Rarity 30 with
/// Pack Size 30 | IMPLIES: 31 searches a tier at most (32 since round 75); a page makes only the ones just under one of its Waystones (CellsUnder) and his steps alone (the
/// card's list), and every page uses them for FreshFor - a second page within it takes few searches or none.
/// CLAUDE-CHOICE(waystone-table-20): each search fetches its 20 cheapest, two requests against the fetch limit | IMPLIES: more of them are as good as a
/// Waystone above the search's foot, so more Waystones get a price from listings as good as they are.
/// CLAUDE-CHOICE(waystone-from-table): a Waystone's price is the median of the cheapest listings the table found that are at least as good on all four
/// numbers, taken only from the searches it is at least as good as (their cheapest that are as good as it are its own cheapest, in order), with 5 of them;
/// with fewer, it is at least what the dearest search under it goes for, and says "at least" | IMPLIES: a Waystone well above its search's foot is
/// priced low, as "at least": VERIFIED 12-16 on the site, Monster Rarity 45 with Effectiveness 30 went for 33 chaos and its step (40+, 30+) for 18.
/// </summary>
public sealed partial class WaystonePricer
{
    // Round 75 (Dillon 12-18 ~07:40 UTC, a Hate Carving of Monster Rarity 67, Effectiveness 29, Pack Size 7 priced 4 chaos, its own search 30: "we're like off by
    // like 26C right on this ... Did we properly build the table?"). VERIFIED offline on a copy of his table as it stood at 00:29 local: Effectiveness 29 is
    // under the table's step of 30 and Pack Size 7 under 20, so only Monster Rarity alone was under it; none of those searches' cheapest listings has
    // Effectiveness 29 (0 or 13), so it was "at least" Monster Rarity 60+'s 4 chaos. The 979 listings in his saved searches show where the numbers fall:
    // Effectiveness 13-16, 26-32 and 39-44 (one, two, three modifiers), Pack Size gaps at 20, 27 and 40-41 - the step of 30 cut the middle band of
    // Effectiveness, where 177 of its 236 listings sit under 30.
    // CLAUDE-CHOICE(waystone-steps-at-band-feet): the table's Effectiveness steps are 26 and 39 (were 30 and 40), its Pack Size steps 20, 27 and 42 (were 20
    // and 30); his Monster Rarity steps and the Item Rarity ones stay | IMPLIES: offline (each search's 20 cheapest taken from the saved listings, leaving a
    // Waystone's own search out) 37 of 75 of his searched Waystones within half to double of their own search (34 before), his Hate Carving at least 37 chaos
    // against its own 30; the good Waystones of three numbers still come out as a low "at least" (T144).
    /// <summary>How many listings each search fetches (waystone-table-20).</summary>
    const int FetchEach = 20;

    // Round 76 (Dillon 12-18 08:23 UTC: "is there just no way to do like this kind of cache searching like I want to do, where we're pulling like numbers, so
    // we're not researching the same numbers over and again? ... I don't want to just like pull the table on search, because then it's like it already takes
    // forever to run this search, and uses up all of our bandwidth." / "I do want them to care about the numbers. I want to accurately price the waystones, but
    // I also don't want it to use up all of our API searches on waystones." His go, 08:31 UTC: "Okay, let's go ahead and do that. I like your suggestion here."
    // The suggestion he took: searches only at the feet of the roll bands, each Waystone priced by its own numbers from the listings the searches found
    // (never from the cell it falls in), the table filled in the background (WaystonesBackground.cs) with never more than half of a limit; and his 08:31
    // "in the case that they're out of the range, it sounds like we'll just do an individual search for them" (WaystonesExact.cs, waystone-outlier-own).
    // The round 73 table of 32 searches (Cells) and its CellsUnder of several searches are gone with it.
    // CLAUDE-CHOICE(waystone-band-feet): a search asks for the foot of the roll band each number falls in - Monster Rarity 18, 23, 30, 36, 40, 48, 50, 55, 60,
    // 66 and 78 (his 30, 40, 50 and 60 among them), Effectiveness 13, 26 and 39, Item Rarity 10, 21, 34 and 50, Pack Size 20, 27 and 40 | IMPLIES: a finer
    // step finds the same listings (VERIFIED 12-18 on the 979 listings of his saved searches: Effectiveness rolls 13-16, 26-32 and 39-44, Monster Rarity
    // 18-19, 23-25, 30, 36-37, 40-44, 48, 50, 55, 59-62, 65-67, 70, 78-85); the table holds only the combinations a Waystone was seen in (106 for tier 15
    // with Pack Size left out, 148 with it, from those listings).
    // Rounds 76-94: Pack Size was neither searched nor compared (waystone-pack-size-t147), on his 12-18 08:09 UTC words "We actively kind of don't want pack
    // size, to be completely honest with you. So it's not like a bad thing to have pack size. It's just, it's bad because it takes away from those other three,
    // and those are the only three things that people look for."
    // Round 95: it is counted. Dillon 12-21 00:23 UTC, with his sales history (three tier 15 Waystones sold for 3 chaos each): "Are we sure about the pricing
    // on some of these? ... these seem better than what the app said to price at"; VERIFIED 12-21 ~00:45 UTC on the trade site (instant buyout): at least as
    // good on all four numbers they ask 13, 20 and 10 chaos (median of 5; 81, 76 and 381 listed), where the app had said 4 each - its listings as good on
    // the three numbers had no Pack Size, or 7 to 10. His go, 00:39 UTC: "ok can we build the fix then for the pricing issue", and 00:40: "then commit it to
    // github".
    public static readonly bool PackSizeCounted = true;
    public static readonly IReadOnlyList<int> RarityFeet = [18, 23, 30, 36, 40, 48, 50, 55, 60, 66, 78];
    public static readonly IReadOnlyList<int> EffectivenessFeet = [13, 26, 39];
    public static readonly IReadOnlyList<int> ItemRarityFeet = [10, 21, 34, 50];
    // CLAUDE-CHOICE(waystone-pack-feet): the table's Pack Size steps are 6, 13, 20 and 30 (were 20, 27 and 40, never used while Pack Size was not counted) -
    // VERIFIED 12-21 on the 8,403 listings in his saved searches (tier 15 and up): Pack Size rolls 6-10, 13-19, 20-28 and 30-31, none at 11-12 or 29
    // | IMPLIES: the table grows from about 169 cells to 373 for tier 15 and from 100 to 119 for tier 16 (the combinations seen), so the background takes
    // about twice as long to fill and refreshes each cell as often (every 12 hours, one search every 1-2 minutes); a Waystone of Pack Size 6-10 is
    // priced apart from one with none.
    public static readonly IReadOnlyList<int> PackFeet = [6, 13, 20, 30];

    static int FootOf(int value, IReadOnlyList<int> feet) => feet.LastOrDefault(f => f <= value);

    /// <summary>The table's search a Waystone falls in: each number at the foot of its roll band, in its tier and up (waystone-band-feet).</summary>
    public static WaystoneGroup Foot(WaystoneStats s) =>
        new(s.Tier, FootOf(s.MonsterRarity, RarityFeet), FootOf(s.Effectiveness, EffectivenessFeet), FootOf(s.ItemRarity, ItemRarityFeet), PackSizeCounted ? FootOf(s.PackSize, PackFeet) : 0);

    /// <summary>What a Waystone is compared on and searched by: its own numbers (round 95: its Pack Size too).</summary>
    public static WaystoneGroup Wanted(WaystoneStats s) => PackSizeCounted ? Exact(s) : Exact(s) with { PackSize = 0 };

    /// <summary>The numbers a Waystone is compared on, in words.</summary>
    public static string ComparedWords => PackSizeCounted ? "all four numbers" : "Monster Rarity, Effectiveness and Item Rarity";

    /// <summary>The table's searches for a tier: the one with no number asked, his Monster Rarity steps alone (Singles: the card's list), then the cell of
    /// every listing remembered in this league, the cells with the most listings first - the combinations Waystones are seen in.</summary>
    public IReadOnlyList<WaystoneGroup> Table(int tier)
    {
        Load();
        List<WaystoneSeen> seen;
        lock (_lock) seen = _searches.Values.Where(s => s.League == e.Settings.League).SelectMany(s => s.Seen ?? []).DistinctBy(x => x.Id).ToList();
        var cells = seen.Where(x => x.Numbers.Tier >= tier)
            .GroupBy(x => Foot(new WaystoneStats(tier, x.Numbers.MonsterRarity, x.Numbers.Effectiveness, x.Numbers.ItemRarity, x.Numbers.PackSize)))
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key.MonsterRarity + g.Key.Effectiveness + g.Key.ItemRarity + g.Key.PackSize).Select(g => g.Key);
        return Singles(tier).Prepend(new WaystoneGroup(tier, 0, 0, 0)).Concat(cells).Distinct().ToList();
    }

    /// <summary>The table's search just under a Waystone: the cell it falls in (round 76: one; it was every round 73 search it reached).</summary>
    public static IReadOnlyList<WaystoneGroup> CellsUnder(WaystoneStats s) => [Foot(s)];

    /// <summary>The table's searches the Waystones need: the cell each falls in, the most asked first.</summary>
    public static IReadOnlyList<WaystoneGroup> CellsFor(IEnumerable<WaystoneStats> waystones) =>
        waystones.Select(Foot).Distinct().OrderByDescending(g => g.MonsterRarity + g.Effectiveness + g.ItemRarity + g.PackSize).ToList();

    /// <summary>Whether the cell it falls in was searched since that time.</summary>
    bool TableReady(WaystoneStats s, DateTime since) => Known(Foot(s)) is { } k && k.AtUtc >= since;

    /// <summary>The card's line a Waystone counts on: the cell it falls in.</summary>
    public WaystoneGroup CellOf(WaystoneStats s) => Foot(s);
}
