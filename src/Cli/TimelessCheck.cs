using System.Text.Json.Nodes;
using PoE2PriceTool;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Pricing;

/// <summary>
/// timeless-check (round 137): a timeless jewel is searched by its seed, by any conqueror (CopiedItemReader.TimelessLine, StatIndex.TimelessChoices,
/// ItemPricer.TimelessPart). Dillon 12-29 16:03 UTC, his picture of the trade site's search: "Make it so that when you search a timeless jewel, it does
/// effectively the search it did here, where it searches like for when it's searching the heroic tragedies, it searches Olroth, Metamed, and Varana, and
/// just doesn't count one of them. And then what we care about is searching the seed. That's all we care about."
/// On made-up copies (an advanced Heroic Tragedy, a plain one, an advanced Undying Hate - every seed made up): the conquering line is read as one line
/// of the site's stat (the conqueror copied, the seed its number) and no line of it is left unmatched; the query the price check would send has the name,
/// the base and one stat group only - "count", at least 1, one filter per conqueror of that jewel (the ids written here on their own, as
/// data/cache/trade-stats.json has them on 12-29), each the seed as min and max; the normalized price asks the same; with the seed line unticked there is
/// no stat group. Each query is built (ItemPricer.PlannedQuery), never sent: the check makes no trade request. Exit 1 on any FAIL.
/// </summary>
static class TimelessCheck
{
    const string Kalguur = "explicit.stat_3418580811|";

    static string Copy(string name, string modLines, bool advanced) => string.Join("\n",
        "Item Class: Jewels", "Rarity: Unique", name, "Timeless Jewel", "--------",
        "Limited to: 1 Historic", "Radius: Very Large", "--------", "Item Level: 82", "--------",
        (advanced ? "{ Unique Modifier }\n" : "") + modLines, "--------",
        "A made-up line of flavour text for the check.", "--------",
        "Place into an allocated Jewel Socket on the Passive Skill Tree. Right click to remove from the Socket.");

    public static int Run(Engine e)
    {
        var bad = 0;
        void Say(string what, bool ok, string got) { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {what}: {got}"); if (!ok) bad++; }

        void Case(string title, string name, string text, int seed, string copiedId, string[] expected)
        {
            Console.WriteLine($"-- {title}");
            if (CopiedItemParser.Parse(text) is not { } copied) { Say("the copy reads as an item", false, "not an item"); return; }
            var read = CopiedItemReader.ToTradeItem(copied, e, e.Settings.Pricing.MergeIdenticalLines);
            var item = read.Item;
            var left = read.Unmatched.Where(u => u.Contains("Conquered", StringComparison.Ordinal) || u.Contains("songworthy", StringComparison.Ordinal)
                                                 || u.Contains("defilement", StringComparison.Ordinal) || u.Contains("Desecration", StringComparison.Ordinal)).ToList();
            Say("no line of the conquering line is left unmatched", left.Count == 0, left.Count == 0 ? "none" : string.Join(" | ", left));
            var seedLines = item.Mods.Where(m => m.StatId != null && expected.Contains(m.StatId)).ToList();
            Say("one line holds the stat, the conqueror copied, its seed", seedLines.Count == 1 && seedLines[0].StatId == copiedId && seedLines[0].Value == seed,
                string.Join(" | ", seedLines.Select(m => $"{m.StatId} = {m.Value} \"{m.Text.Replace("\n", " / ")}\"")) is { Length: > 0 } s ? s : "none");
            if (seedLines.Count != 1) return;
            var key = seedLines[0].StatKey;

            foreach (var (label, o) in new[] { ("as the page's first price", PriceOptions.Default), ("normalized", new PriceOptions(Normalized: true)) })
            {
                var (kind, q, what) = e.Pricer.PlannedQuery(item, o);
                Console.WriteLine($"   {label}: KIND {kind}; COMPARED {what}");
                Console.WriteLine($"   STATS (not sent) {q?["query"]?["stats"]?.ToJsonString() ?? "none"}");
                Say("searched by the unique's name and base", kind == "unique" && q?["query"]?["name"]?.GetValue<string>() == name
                    && q?["query"]?["type"]?.GetValue<string>() == "Timeless Jewel", $"{kind}, {q?["query"]?["name"]}, {q?["query"]?["type"]}");
                var groups = (q?["query"]?["stats"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
                var g = groups.FirstOrDefault();
                Say("one stat group only, a count of at least 1", groups.Count == 1 && g?["type"]?.GetValue<string>() == "count" && g?["value"]?["min"]?.ToJsonString() == "1",
                    $"{groups.Count} group(s): {string.Join(", ", groups.Select(x => $"{x["type"]} min {x["value"]?["min"]?.ToJsonString() ?? "-"}"))}");
                var filters = (g?["filters"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
                var ids = filters.Select(f => f["id"]?.GetValue<string>() ?? "").ToList();
                Say($"one filter per conqueror ({expected.Length})", ids.Count == expected.Length && expected.All(ids.Contains), string.Join(", ", ids));
                Say($"each the seed {seed} exactly", filters.Count > 0 && filters.All(f => f["value"]?["min"]?.ToJsonString() == seed.ToString() && f["value"]?["max"]?.ToJsonString() == seed.ToString()),
                    string.Join(", ", filters.Select(f => f["value"]?.ToJsonString())));
            }

            var (kindOff, qOff, whatOff) = e.Pricer.PlannedQuery(item, new PriceOptions(Remove: new HashSet<string> { key }));
            Say("with the seed unticked: the name alone, no stat group", kindOff == "unique" && qOff?["query"]?["stats"] is null, $"{kindOff}; {whatOff}; stats {qOff?["query"]?["stats"]?.ToJsonString() ?? "none"}");
        }

        string[] kalguur = [Kalguur + "21", Kalguur + "22", Kalguur + "23"];
        string[] abyssals = [Kalguur + "24", Kalguur + "25", Kalguur + "26", Kalguur + "27", Kalguur + "28"];
        Case("Heroic Tragedy, advanced copy (Ctrl+Alt+C), Medved, seed 4321 (made up)", "Heroic Tragedy", Copy("Heroic Tragedy",
            "Historic — Unscalable Value\nRemembrancing 4321(100-8000) songworthy deeds by the line of Medved(Vorana-Olroth)\nPassives in radius are Conquered by the Kalguur — Unscalable Value", true),
            4321, Kalguur + "22", kalguur);
        Case("Heroic Tragedy, plain copy (Ctrl+C), Vorana, seed 1234 (made up)", "Heroic Tragedy", Copy("Heroic Tragedy",
            "Historic\nRemembrancing 1234 songworthy deeds by the line of Vorana\nPassives in radius are Conquered by the Kalguur", false),
            1234, Kalguur + "21", kalguur);
        Case("Undying Hate, advanced copy, Kulemak, seed 12345 (made up)", "Undying Hate", Copy("Undying Hate",
            "Historic — Unscalable Value\nGlorifying the defilement of 12345(79-30977) souls in tribute to Kulemak(Amanamu-Ulaman)\nPassives in radius are Conquered by the Abyssals — Unscalable Value\nDesecration makes this item unstable — Unscalable Value", true),
            12345, Kalguur + "25", abyssals);

        Console.WriteLine(bad == 0 ? "timeless-check: all OK" : $"timeless-check: {bad} FAILED");
        return bad == 0 ? 0 : 1;
    }
}
