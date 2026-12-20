using System.Text.Json.Nodes;
using PoE2PriceTool;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// tablets-look searches.json --send [--every seconds]: real trade searches of tablets, to see what their price goes by (round 63). The file: [{"name", "type":
/// "Breach Tablet", "rarity": "rare", "uses": 10, "stats": {"explicit.stat_...": 9}, "count": 3}]; uses 0 asks nothing of the uses; "count" asks for that
/// many of the stats instead of all. It prints how many are listed and the ten cheapest with their uses and lines; no seller. One search every 20 s
/// (--every), on a copy of the data folder only.
/// </summary>
static class TabletLookCommand
{
    public static async Task<int> Run(string[] args, Engine e)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: on a copy of the data folder only."); return 1; }
        var every = Array.IndexOf(args, "--every") is >= 0 and var at ? int.Parse(args[at + 1]) : 20;
        var first = true;
        foreach (var look in JsonNode.Parse(File.ReadAllText(args[0]))!.AsArray())
        {
            static JsonObject Min(JsonNode? v) => new() { ["min"] = v?.DeepClone() };
            var groups = new JsonArray();
            if ((int?)look!["uses"] is { } uses and > 0)
                groups.Add(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray(new JsonObject { ["id"] = "pseudo.pseudo_number_of_uses_remaining", ["value"] = Min(uses) }) });
            if (look["stats"] is JsonObject stats)
            {
                var filters = new JsonArray();
                foreach (var (id, min) in stats) filters.Add(min is null ? new JsonObject { ["id"] = id } : new JsonObject { ["id"] = id, ["value"] = Min(min) });
                var group = new JsonObject { ["type"] = look["count"] is null ? "and" : "count", ["filters"] = filters };
                if (look["count"] is { } n) group["value"] = Min(n);
                groups.Add(group);
            }
            var type = new JsonObject { ["category"] = new JsonObject { ["option"] = "map.tablet" } };
            if (look["rarity"] is { } rarity) type["rarity"] = new JsonObject { ["option"] = rarity.DeepClone() };
            var query = new JsonObject
            {
                ["query"] = new JsonObject
                {
                    ["status"] = new JsonObject { ["option"] = e.Settings.Pricing.SellersForChecks },
                    ["filters"] = new JsonObject
                    {
                        ["type_filters"] = new JsonObject { ["filters"] = type },
                        ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["collapse"] = new JsonObject { ["option"] = "true" } } },
                    },
                    ["stats"] = groups,
                },
                ["sort"] = new JsonObject { ["price"] = "asc" },
            };
            if (look["type"] is { } baseType) query["query"]!["type"] = baseType.DeepClone();
            if (!args.Contains("--send")) { Console.WriteLine("not sent: " + query.ToJsonString()); continue; }
            if (!first) await Task.Delay(TimeSpan.FromSeconds(every));
            first = false;
            try
            {
                var found = await e.Trade.SearchAsync(e.Settings.League, query);
                var items = found.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(found, found.Ids.Take(10));
                var prices = items.Where(l => l.Price is not null).Select(l => e.ToExalted(l.Price!)).OfType<double>().Order().ToList();
                var (ex, used) = PricePick.Pick(prices, e.Settings.Pricing.SkipCheapest, e.Settings.Pricing.SampleSize);
                Console.WriteLine($"LOOK {look["name"]}: {e.Format(ex)} (median of {used}), {found.Total} listed");
                foreach (var l in items)
                    Console.WriteLine($"   {(l.Price is null ? "no price" : e.Format(e.ToExalted(l.Price))),-12} {l.Item.BaseType} {l.Item.Rarity} ilvl {l.Item.ItemLevel}{(l.Item.Corrupted ? " corrupted" : "")} | "
                                      + string.Join(" ; ", l.Item.Mods.Select(m => $"[{m.Kind} {m.StatId}] {m.Text.Replace("\n", " / ")}")));
            }
            catch (TradeException ex) { Console.WriteLine($"LOOK {look["name"]}: refused - {ex.Message}"); }
        }
        return 0;
    }
}
