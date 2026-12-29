using System.Globalization;
using System.Text.Json.Nodes;
using PoE2PriceTool;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// flat-count-check (round 132): his "any one flat damage" pseudo line (ItemPricer.FlatAnyOn / FlatAnyLine / FlatAnyPart) on made-up items. Dillon 12-29
/// 05:35 UTC: "Can we also make it so that we can do like create our own pseudo mod that does like a count 1 on all flat damage? So like it would do like T2
/// flat fire, T2 flat cold, T2 flat lightning, T2 flat physical. ... it's doing another search bracket with count 1 on all of these."
/// For rare gloves with a T2 "Adds # to # Cold damage to Attacks" line, a rare ring with no flat damage line and a rare one hand sword (the weapon's local
/// lines): the query the price check would send with the line ticked has one "count" group with min 1; one filter per element that has the tier on the
/// base; each filter's min is that tier's lowest roll as the site compares an "Adds # to #" line (the average of the two numbers - here read from RePoE's
/// tier table on its own, ModTiers.TiersFor, not through the code under test); the "and" group is the one the item has without the line; with the line
/// unticked there is no count group. Each query is built (ItemPricer.PlannedQuery), never sent: the check makes no trade request (the engine's start is
/// every engine command's). Exit 1 on any FAIL.
/// </summary>
static class FlatCountCheck
{
    /// <summary>The elements in his order, with the trade site's words of the "to Attacks" line and of the weapon's local line (written here on their own,
    /// as data/cache/trade-stats.json has them, so the check does not read the code's list).</summary>
    static readonly (string Element, string Attacks, string Local)[] Elements =
    [
        ("Fire", "Adds # to # Fire damage to Attacks", "Adds # to # Fire Damage"),
        ("Cold", "Adds # to # Cold damage to Attacks", "Adds # to # Cold Damage"),
        ("Lightning", "Adds # to # Lightning damage to Attacks", "Adds # to # Lightning Damage"),
        ("Physical", "Adds # to # Physical Damage to Attacks", "Adds # to # Physical Damage"),
    ];

    public static int Run(Engine e)
    {
        var bad = 0;
        void Say(string what, bool ok, string got) { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {what}: {got}"); if (!ok) bad++; }
        static string N(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "none";
        static double? Num(JsonNode? n) => n is null ? null : double.TryParse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        static List<JsonObject> Groups(JsonObject? q) => (q?["query"]?["stats"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        static string AndOf(JsonObject? q) => Groups(q).FirstOrDefault(g => g["type"]?.GetValue<string>() == "and")?.ToJsonString() ?? "none";
        static List<JsonObject> CountsOf(JsonObject? q) => Groups(q).Where(g => g["type"]?.GetValue<string>() == "count").ToList();

        if (e.ModTiers is null || e.Names is null)
        {
            Console.WriteLine("FAIL RePoE's mod tiers or the item names are not loaded (data/cache/repoe-mods.min.json): nothing to check");
            return 1;
        }

        void Case(string name, string baseType, string itemClass, List<ItemMod> own, int tier, bool local)
        {
            Console.WriteLine($"-- {name} ({baseType})");
            var item = new TradeItem { TypeLine = baseType, BaseType = baseType, ItemClass = itemClass, Rarity = "Rare", FrameType = 2, ItemLevel = 82, Mods = own };
            // His own lines ticked, as the page's boxes would send them (so the "and" group holds them), and the search normalized, as the page's first price.
            var ticked = own.Where(m => m.StatId != null).Select(m => m.StatKey).ToHashSet();
            var before = new PriceOptions(Add: ticked, Normalized: true);
            var offer = e.Pricer.FlatAnyOn(item);
            Say("the line is offered", offer is not null, offer is null ? "not offered" : $"T{offer.Tier}, {(offer.Local ? "the weapon's local lines" : "to Attacks")}, "
                + $"{offer.Filters.Count} elements{(offer.Missing.Count > 0 ? $", left out {string.Join(", ", offer.Missing)}" : "")}");
            if (offer is null) return;
            Say($"its tier is T{tier}", offer.Tier == tier, $"T{offer.Tier}");
            Say($"its family is {(local ? "local" : "to Attacks")}", offer.Local == local, offer.Local ? "local" : "to Attacks");
            var line = ItemPricer.FlatAnyLine(offer);
            Say("the line holds no number (no slider, no Exact) and its tier is on its chip", line.Value is null && line.BestTier == tier && line.ByYou && line.Kind == "pseudo",
                $"\"{line.Text}\", chip T{line.BestTier}");
            var withLine = new TradeItem
            {
                TypeLine = baseType, BaseType = baseType, ItemClass = itemClass, Rarity = "Rare", FrameType = 2, ItemLevel = 82, Mods = [.. own, line],
            };
            var on = before with { Add = new HashSet<string>(ticked) { line.StatKey } };
            var off = on with { Remove = new HashSet<string> { line.StatKey } };
            var (_, q0, _) = e.Pricer.PlannedQuery(item, before);
            var (kind, q1, what) = e.Pricer.PlannedQuery(withLine, on);
            var (_, q2, _) = e.Pricer.PlannedQuery(withLine, off);
            Console.WriteLine($"   KIND {kind}; COMPARED {what}");
            Console.WriteLine($"   STATS (not sent) {q1?["query"]?["stats"]?.ToJsonString() ?? "none"}");
            var counts = CountsOf(q1);
            var group = counts.FirstOrDefault();
            Say("the query has one count group with min 1", counts.Count == 1 && group?["value"]?["min"]?.ToJsonString() == "1",
                $"{counts.Count} count group(s), min {group?["value"]?["min"]?.ToJsonString() ?? "none"}");
            var filters = (group?["filters"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
            // What the tier is on this base, read from RePoE's tier table here (the average of the two lowest numbers: ModTiers.Tier.Min).
            var tags = e.Names.Tags(baseType);
            var expected = new List<(string Element, string Id, double Least, string Line)>();
            var notThere = new List<string>();
            foreach (var (element, attacks, localText) in Elements)
            {
                var id = e.Stats.ExplicitId(local ? localText : attacks, itemClass);
                var t = id is null || tags is null ? null : e.ModTiers!.TiersFor(tags, baseType, id[(id.IndexOf('.') + 1)..])?.FirstOrDefault(x => x.Number == tier);
                if (id is null || t is null) { notThere.Add(element); continue; }
                expected.Add((element, id, t.Min, t.Text));
            }
            Say($"one filter per element with a T{tier} on {baseType}", filters.Count == expected.Count && expected.All(x => filters.Any(f => f["id"]?.GetValue<string>() == x.Id)),
                $"{filters.Count} filters; expected {expected.Count} ({string.Join(", ", expected.Select(x => x.Element))}){(notThere.Count > 0 ? $"; no T{tier}: {string.Join(", ", notThere)}" : "")}");
            foreach (var x in expected)
            {
                var got = Num(filters.FirstOrDefault(f => f["id"]?.GetValue<string>() == x.Id)?["value"]?["min"]);
                var want = Math.Floor(x.Least * 10 + 1e-6) / 10;
                Say($"{x.Element} ({x.Id}) asks its T{tier} lowest roll", got is { } g && Math.Abs(g - want) < 0.001,
                    $"min {N(got)}; the tier \"{x.Line}\" lowest roll {N(x.Least)} (the average of its two lowest numbers)");
            }
            Say("the \"and\" group is the one without the line", AndOf(q1) == AndOf(q0), $"with the line {AndOf(q1)}; without {AndOf(q0)}");
            Say("the search names the group", what.Contains("any one of flat", StringComparison.Ordinal), what.Length > 160 ? what[..160] + " ..." : what);
            Say("the page ticks the line (the search's keys hold it)", e.Pricer.Planned(withLine, on).Keys.Contains(line.StatKey), line.StatKey);
            Say("unticked: no count group, the \"and\" group as without the line", CountsOf(q2).Count == 0 && AndOf(q2) == AndOf(q0),
                $"{CountsOf(q2).Count} count group(s); and group {AndOf(q2)}");
        }

        string? Id(string text) => e.Stats.ExplicitId(text);
        ItemMod Own(string text, string statText, int tier, double lo, double hi) =>
            new() { Kind = "explicit", Text = text, StatId = Id(statText), Tiers = [new ModTier("", "P" + tier, tier, true, null, lo, hi)] };

        // His gloves: "Adds 16(16-20) to 25(25-31) Cold damage to Attacks", T2 (the tier's range as averages: 20.5 to 25.5).
        Case("rare gloves with a T2 cold line", "Stocky Mitts", "Gloves",
            [Own("Adds 16 to 25 Cold damage to Attacks", "Adds # to # Cold damage to Attacks", 2, 20.5, 25.5)], 2, false);
        // A ring with no flat damage line: T2 (flat-any-default-tier); its life line ticked so it has an "and" group.
        Case("rare ring, no flat damage line", "Iron Ring", "Ring",
            [new ItemMod { Kind = "explicit", Text = "+60 to maximum Life", StatId = Id("+# to maximum Life"), Tiers = [new ModTier("", "P4", 4, true, null, 55, 69)] }], 2, false);
        // A weapon: its local lines (flat-any-family).
        Case("rare one hand sword, no flat damage line", "Shortsword", "One Hand Sword", [], 2, true);

        // The tier comes from the item's best flat damage line (flat-any-tier): T3 cold and T4 fire on gloves ask T3.
        var t3 = new TradeItem
        {
            TypeLine = "Stocky Mitts", BaseType = "Stocky Mitts", ItemClass = "Gloves", Rarity = "Rare", FrameType = 2, ItemLevel = 82,
            Mods = [Own("Adds 14 to 22 Cold damage to Attacks", "Adds # to # Cold damage to Attacks", 3, 14.5, 19.5), Own("Adds 10 to 20 Fire damage to Attacks", "Adds # to # Fire damage to Attacks", 4, 15, 20)],
        };
        Say("gloves with T3 cold and T4 fire: the line asks T3", e.Pricer.FlatAnyOn(t3)?.Tier == 3, $"T{e.Pricer.FlatAnyOn(t3)?.Tier.ToString() ?? "none"}");
        Console.WriteLine(bad == 0 ? "flat-count-check: all OK" : $"flat-count-check: {bad} FAILED");
        return bad == 0 ? 0 : 1;
    }
}
