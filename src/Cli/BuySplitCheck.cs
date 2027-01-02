using System.Text.Json.Nodes;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// buy-split-check (round 150): the Buy maps page's Waystone search against a made-up trade site that scores a search as the real one has since 12-29 (his
/// log: the search's filters 50, an "and" group 5 + 5 a line, a count group 10 + 5 a line) and refuses one over its limit with the site's own words.
/// Dillon 01-02 01:43 UTC: "I'm pretty certain that the waystone buying feature is bugged, and because I searched for waystones and it says there are
/// none, when in reality there are waystones im looking at the trade site." No engine, no file, no request: the searches are made-up.
/// </summary>
static class BuySplitCheck
{
    const int Rarity = 0, Effectiveness = 1, ItemRarity = 2, PackSize = 3;

    public static async Task<int> RunAsync()
    {
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static WaystoneBuyAsk Ask(int rarity = 0, int effectiveness = 0, int itemRarity = 0, int pack = 0, int totalHits = 0, bool room = false) =>
            new(15, "rare", "", [rarity, effectiveness, itemRarity, pack], [0, 0, 0, 0], totalHits, room);

        // The made-up site: its score of the query itself (not the app's estimate), its limits, and whether it takes the session as signed in.
        static int Score(JsonObject q)
        {
            var score = 50;
            if (q["query"]?["stats"] is JsonArray groups)
                foreach (var g in groups)
                {
                    var lines = (g?["filters"] as JsonArray)?.Count ?? 0;
                    score += (string?)g?["type"] == "count" ? 10 + 5 * lines : 5 + 5 * lines;
                }
            return score;
        }
        static string Groups(JsonObject q) => q["query"]?["stats"] is JsonArray groups && groups.Count > 0
            ? string.Join(", ", groups.Select(g => $"{g?["type"]} {(g?["filters"] as JsonArray)?.Count ?? 0}")) : "no stat groups";

        var sent = new List<(string Groups, bool Signed, int Estimate, int Score)>();
        MapBuyer.WaystoneTry Site(int notSignedLimit, int signedLimit, bool takesSession = true) => (q, site, here, signed, retried, estimate) =>
        {
            var score = Score(q);
            sent.Add((Groups(q), signed, estimate, score));
            var asSigned = signed && takesSession;
            if (score > (asSigned ? signedLimit : notSignedLimit))
                throw new TradeException("trade search: Query is too complex. Please reduce the amount of filters used." + (asSigned ? "" : "\nLogging in will increase this limit.") + " (HTTP 400)");
            return Task.FromResult(new BuyResult("Standard", new SearchResult("made-up-search", 100000, []) { Complexity = score }, [], "securable")
            { SiteCounted = site, HereCounted = here, Retried = retried, SignedIn = signed });
        };
        string Sent() => string.Join(" | ", sent.Select(s => $"{s.Groups}{(s.Signed ? " signed" : "")} ({s.Score})"));
        bool EstimatesRight() => sent.All(s => s.Estimate == s.Score);
        async Task<BuyResult?> Search(WaystoneBuyAsk a, bool signed, MapBuyer.SiteLimit notSigned, MapBuyer.SiteLimit signedLimit, MapBuyer.WaystoneTry site)
        {
            sent.Clear();
            try { return await MapBuyer.WaystonesAsync(a, "securable", signed, notSigned, signedLimit, site); }
            catch (TradeException) { return null; }
        }

        // 1. The model against the numbers in his log (12-30 to 01-01).
        Check($"the estimate of \"and 1\" alone is 60, as the site answered ({MapBuyer.Complexity(Ask(totalHits: 1), [], true)})", MapBuyer.Complexity(Ask(totalHits: 1), [], true) == 60);
        Check($"\"count 5, and 1\" (Rarity and the modifier count) is 95, as answered 12-30 ({MapBuyer.Complexity(Ask(rarity: 2, totalHits: 3), [Rarity], true)})",
            MapBuyer.Complexity(Ask(rarity: 2, totalHits: 3), [Rarity], true) == 95);
        var his = Ask(pack: 2);
        Check($"his 17:39 search, \"count 10, and 1\" (Pack Size and the modifier count), is 120 by the estimate - over what the site takes not signed in ({MapBuyer.Complexity(his, [PackSize], true)})",
            MapBuyer.Complexity(his, [PackSize], true) == 120);

        // 2. His search, not signed in, on a site whose limit is 105: Pack Size alone first (the modifier count says nothing more with every pool on the
        //    site), then Pack Size counted here with the modifier count - never the old order (the count kept, the pool dropped, first).
        var notSigned = new MapBuyer.SiteLimit(115, 100);
        var signedIn = new MapBuyer.SiteLimit(200, 100);
        var r = await Search(his, false, notSigned, signedIn, Site(105, 200));
        Check($"not signed in, site limit 105: sent {Sent()}", Sent() == "count 10 (110) | and 1 (60)");
        Check($"  ... Pack Size counted here after one refusal ({(r is null ? "refused" : $"here {string.Join(",", r.HereCounted)}, tries again {r.Retried}")}), each estimate the made-up site's own score ({EstimatesRight()})",
            r is { Retried: 1 } && r.HereCounted.SequenceEqual([PackSize]) && r.SiteCounted.Count == 0 && EstimatesRight());
        Check($"  ... the limit learned: planned at {notSigned.Plan} after the refusal of 110 (lowest refused {notSigned.LowestRefused}), the answer at 60 keeps the highest answered {notSigned.HighestAnswered}",
            notSigned.Plan == 105 && notSigned.LowestRefused == 110 && notSigned.HighestAnswered == 100);
        r = await Search(his, false, notSigned, signedIn, Site(105, 200));
        Check($"  ... the same search again plans to the learned limit: one search, Pack Size counted here at once: sent {Sent()}", Sent() == "and 1 (60)" && r is { Retried: 0 });

        // 3. Signed in: the site takes the bigger search, Pack Size is counted by the site.
        r = await Search(his, true, new MapBuyer.SiteLimit(115, 100), signedIn, Site(105, 200));
        Check($"signed in, site limit 200: sent {Sent()}; Pack Size counted by the site ({(r is null ? "refused" : $"site {string.Join(",", r.SiteCounted)}, here {r.HereCounted.Count}")})",
            Sent() == "count 10 signed (110)" && r is { Retried: 0, SignedIn: true } && r.SiteCounted.SequenceEqual([PackSize]) && r.HereCounted.Count == 0);
        Check($"  ... the signed-in limit raised by the answer: highest answered {signedIn.HighestAnswered}, planned at {signedIn.Plan}", signedIn.HighestAnswered == 110 && signedIn.Plan == 200);
        Check($"  ... the page's summary now plans to the signed-in limit (the last search went signed in: {MapBuyer.LastSigned})", MapBuyer.LastSigned);

        // 4. A session the site does not take ("Logging in will increase this limit" to a search sent signed in): planned as not signed in from there.
        var fresh = new MapBuyer.SiteLimit(115, 100);
        r = await Search(his, true, fresh, new MapBuyer.SiteLimit(200, 100), Site(105, 200, takesSession: false));
        Check($"a session the site does not take: sent {Sent()}", Sent() == "count 10 signed (110) | and 1 (60)");
        Check($"  ... the try again goes not signed in and teaches the not-signed-in limit ({fresh.Plan}); the page is told it was not signed in ({r?.SignedIn})",
            fresh.Plan == 105 && r is { SignedIn: false, Retried: 1 });

        // 5. Total hits asked (the modifier count goes first): on a refusal the count is dropped before a pool - the pool stays on the site.
        var totals = Ask(rarity: 2, effectiveness: 1, totalHits: 5);
        r = await Search(totals, false, new MapBuyer.SiteLimit(115, 100), signedIn, Site(90, 200));
        Check($"Rarity 2, Effectiveness 1, 5 hits in all, site limit 90: sent {Sent()}", Sent() == "count 5, and 1 (95) | count 5 (85)");
        Check($"  ... Rarity kept on the site, Effectiveness and the 5 hits in all checked here ({(r is null ? "refused" : $"site {string.Join(",", r.SiteCounted)}, here {string.Join(",", r.HereCounted)}")})",
            r is not null && r.SiteCounted.SequenceEqual([Rarity]) && r.HereCounted.SequenceEqual([Effectiveness]) && MapBuyer.KeepFor(totals, r.HereCounted) is not null);

        // 6. Room asked: the modifier counts stay (how many modifiers a Waystone can take is the site's alone); the pool goes here instead.
        var room = Ask(rarity: 1, room: true);
        r = await Search(room, false, new MapBuyer.SiteLimit(115, 100), signedIn, Site(90, 200));
        Check($"Rarity 1 and room for another modifier, site limit 90: sent {Sent()}", Sent() == "count 5, and 2 (100) | and 2 (65)");
        Check($"  ... Rarity counted here, the counts kept ({(r is null ? "refused" : $"here {string.Join(",", r.HereCounted)}")})", r is not null && r.HereCounted.SequenceEqual([Rarity]));

        // 7. A site that takes nothing: three tries again at most, then the site's refusal goes to the page.
        r = await Search(his, false, new MapBuyer.SiteLimit(115, 100), signedIn, Site(40, 40));
        Check($"a site that refuses everything: sent {Sent()}; the refusal reaches the page ({(r is null ? "yes" : "no")})",
            Sent() == "count 10 (110) | and 1 (60) | no stat groups (50)" && r is null);

        // 8. Every pool on the site: no modifier count is added (it says nothing the pools do not); with a pool counted here it is, when it fits.
        var both = MapBuyer.SplitPools(Ask(rarity: 2, effectiveness: 2), 200);
        var split = MapBuyer.SplitPools(Ask(rarity: 2, effectiveness: 2), 115);
        Check($"Rarity 2 and Effectiveness 2 at 200: both on the site, no count ({string.Join(",", both.Site)}, counts {both.Counts}); at 115: Rarity on the site, Effectiveness here, the count with it ({string.Join(",", split.Site)} / {string.Join(",", split.Here)}, counts {split.Counts})",
            both.Site.SequenceEqual([Rarity, Effectiveness]) && !both.Counts && split.Site.SequenceEqual([Rarity]) && split.Here.SequenceEqual([Effectiveness]) && split.Counts);

        Console.WriteLine(bad == 0 ? "buy-split-check: all OK" : $"buy-split-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
