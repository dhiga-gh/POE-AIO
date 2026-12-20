using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Pricing;

using PoE2PriceTool;

/// <summary>
/// waystones-look searches.json --send [--every seconds]: real trade searches of Waystones by exact numbers, to see what their price goes by (round 61, Dillon
/// 12-17 02:2x UTC: "I want you to put in the exact values for the waystone modifiers to see why they are coming out low"). The file: [{"name", "filters":
/// {"map_rare_monsters": 62, ...}, "corrupted": true}]; each filter is "at least". It prints how many are listed and the ten cheapest, with their numbers;
/// no seller. One search every 20 s (--every), on a copy of the data folder only.
/// </summary>
static partial class WaystoneLookCommand
{
    [GeneratedRegex(@"^(?<name>[A-Z][A-Za-z ]+): \+?(?<value>\d+)%?")] private static partial Regex Property();

    public static async Task<int> Run(string[] args, Engine e)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: on a copy of the data folder only."); return 1; }
        var looks = JsonNode.Parse(File.ReadAllText(args[0]))!.AsArray();
        var every = Array.IndexOf(args, "--every") is >= 0 and var at ? int.Parse(args[at + 1]) : 20;
        var first = true;
        foreach (var look in looks)
        {
            var group = new WaystoneGroup((int?)look!["tier"] ?? 15, 0, 0, 0);
            var query = e.Waystones.QueryFor(group);
            var filters = query["query"]!["filters"]!;
            foreach (var (key, value) in look["filters"]!.AsObject())
                filters["map_filters"]!["filters"]![key] = value is JsonObject range ? range.DeepClone() : new JsonObject { ["min"] = value!.DeepClone() };
            if (look["corrupted"] is { } corrupted)
                filters["misc_filters"] = new JsonObject { ["filters"] = new JsonObject { ["corrupted"] = new JsonObject { ["option"] = (bool)corrupted ? "true" : "false" } } };
            if (!args.Contains("--send")) { Console.WriteLine("not sent: " + query.ToJsonString()); continue; }
            if (!first) await Task.Delay(TimeSpan.FromSeconds(every));
            first = false;
            var found = await e.Trade.SearchAsync(e.Settings.League, query);
            var items = found.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(found, found.Ids.Take(10));
            var prices = items.Where(l => l.Price is not null).Select(l => e.ToExalted(l.Price!)).OfType<double>().Order().ToList();
            var (ex, used) = PricePick.Pick(prices, e.Settings.Pricing.SkipCheapest, e.Settings.Pricing.SampleSize);
            Console.WriteLine($"LOOK {look["name"]}: {e.Format(ex)} (median of {used}), {found.Total} listed");
            foreach (var l in items)
            {
                int N(string name) => l.Item.Properties.Select(p => Property().Match(p)).Where(m => m.Success && m.Groups["name"].Value == name).Select(m => int.Parse(m.Groups["value"].Value)).FirstOrDefault();
                Console.WriteLine($"   {(l.Price is null ? "no price" : e.Format(e.ToExalted(l.Price))),-12} rarity {N("Monster Rarity"),3}  effectiveness {N("Monster Effectiveness"),3}  item rarity {N("Item Rarity"),3}  pack {N("Pack Size"),3}  drop {N("Waystone Drop Chance"),3}  revives {N("Revives Available")}  {l.Item.BaseType}{(l.Item.Corrupted ? " corrupted" : "")}");
            }
        }
        return 0;
    }
}
