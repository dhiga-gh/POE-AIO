using System.Text.Json.Nodes;
using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-uniques &lt;filter&gt; (round 70): what the Loot filter's Uniques page button "Price hidden uniques" would search on this filter as it stands - the
/// uniques on the bases whose unique drops show nowhere in maps, one search each, and the search itself. No search is made.
/// filter-uniques made-up: writes MADE-UP prices for every unique that drops into the data copy's filter-unique-prices.json, so a check picture of the page
/// shows prices; on a copy of the data folder only (POE2PT_DATA), and every price it writes has "made-up" as its search id. A check fixture, never a price.
/// </summary>
static class FilterUniquesCommand
{
    static int _bad;

    static void Say(bool ok, string what)
    {
        if (!ok) _bad++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    public static int Run(string[] args, Engine e)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: on a copy of the data folder only."); return 1; }
        if (args.Length == 0) { Console.WriteLine("filter-uniques <filter> | filter-uniques made-up"); return 1; }
        _bad = 0;
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        var all = items.Of(FilterKind.Uniques).SelectMany(i => items.Uniques[i.Name]).Distinct(StringComparer.Ordinal).ToList();
        if (args is ["made-up"]) return MadeUp(e, all);
        var left = (data.Uniques?.Uniques ?? []).Where(u => u.Drops).Select(u => u.Name).Distinct(StringComparer.Ordinal).Except(all, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        Console.WriteLine($"     uniques that drop but are on no base of the page: {left.Count}: {string.Join(", ", left.Select(u => u + (PoE2PriceTool.Data.TradeItemList.Cached()?.UniqueBasesOf(u) is { Count: > 0 } b ? $" (trade: {string.Join("/", b)})" : " (not on the trade list)")))}");

        var file = FilterFile.Load(args[0]);
        var sim = new FilterSim(file);
        var hidden = FilterUniquePrices.Hidden(sim, items);
        var bases = hidden.Select(h => h.Base).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var shown = items.Of(FilterKind.Uniques).Where(i => !bases.Contains(i.Name)).ToList();
        Console.WriteLine($"     {file.Header("TYPE")}: {items.Of(FilterKind.Uniques).Count()} unique bases, {all.Count} uniques; hidden in maps: {bases.Count} bases, {hidden.Count} uniques");
        Console.WriteLine("     hidden: " + string.Join(", ", hidden.Take(40).Select(h => $"{h.Unique} ({h.Base})")) + (hidden.Count > 40 ? $" ... and {hidden.Count - 40} more" : ""));
        Say(bases.All(b => !FilterWhen.Of(sim, items.ByName[b], "Unique", FilterPlace.Maps).Shows) && shown.All(i => FilterWhen.Of(sim, i, "Unique", FilterPlace.Maps).Shows),
            $"the {bases.Count} bases are hidden in maps and the other {shown.Count} show there");
        Say(hidden.Select(h => h.Unique).Distinct(StringComparer.Ordinal).Count() == hidden.Count, "each unique is searched once");
        Say(bases.All(b => items.Uniques[b].All(u => hidden.Any(h => h.Unique == u))), "every unique on a hidden base is searched");
        Say(shown.All(i => items.Uniques[i.Name].All(u => hidden.All(h => h.Unique != u) || items.Uniques.Any(x => bases.Contains(x.Key) && x.Value.Contains(u)))),
            "no unique only on shown bases is searched");

        var one = hidden.Select(h => h.Unique).FirstOrDefault(u => e.TradeItems?.UniqueBasesOf(u) is [_]) ?? hidden.Select(h => h.Unique).FirstOrDefault() ?? all[0];
        var q = FilterUniquePrices.QueryFor(e, one);
        Console.WriteLine($"     the search of {one}: {q.ToJsonString()}");
        Say(Str(q, "query", "name") == one && Str(q, "query", "filters", "misc_filters", "filters", "corrupted", "option") == "false" && Str(q, "sort", "price") == "asc"
            && Str(q, "query", "status", "option") == e.Settings.Pricing.SellersForChecks, "the search: by name, not corrupted, the cheapest first, the Sellers setting");
        var minutes = Math.Max(5, Math.Round(hidden.Count / (30 * (1 - PoE2PriceTool.Monitoring.MonitorService.Reserve)) * 5 / 5.0) * 5);
        Console.WriteLine($"     one press: {hidden.Count} searches, about {minutes:0} minutes, leaving {PoE2PriceTool.Monitoring.MonitorService.Reserve:P0} of the limit free");
        Console.WriteLine(_bad == 0 ? "filter-uniques: all ok" : $"filter-uniques: {_bad} FAIL");
        return _bad == 0 ? 0 : 1;
    }

    static string? Str(JsonNode? n, params string[] path)
    {
        foreach (var p in path) n = n?[p];
        return n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }

    /// <summary>CHECK FIXTURE: made-up prices for every unique, steady from its name, some under 5 chaos and some over; never a real price.</summary>
    static int MadeUp(Engine e, List<string> all)
    {
        var now = DateTime.UtcNow;
        var uniques = new JsonObject();
        foreach (var u in all)
        {
            var h = (uint)u.Aggregate(17, (a, c) => unchecked(a * 31 + c));
            double? ex = (h % 7) switch { 0 => null, 1 => 0.02, 2 => 0.05, 3 => 0.3, 4 => 2.5, 5 => 40, _ => 900 };
            uniques[u] = new JsonObject
            {
                ["Ex"] = ex, ["Listed"] = ex == null ? 0 : (int)(h % 90) + 10, ["Used"] = ex == null ? 0 : 7, ["AtUtc"] = now, ["SearchId"] = "made-up", ["Error"] = "",
            };
        }
        var file = new JsonObject { ["League"] = e.Settings.League, ["DoneUtc"] = now, ["StartedUtc"] = now.AddMinutes(-80), ["Uniques"] = uniques };
        File.WriteAllText(FilterUniquePrices.FilePath, file.ToJsonString());
        var read = new FilterUniquePrices(e);
        var back = all.Count(u => read.PriceOf(u) is { SearchId: "made-up" });
        Say(back == all.Count, $"MADE-UP prices for {all.Count} uniques written to the data copy's {Path.GetFileName(FilterUniquePrices.FilePath)} and read back by the page's reader: {back}");
        Say(read.Unfinished == null && read.FromUtc is { } from && Math.Abs((from - now).TotalSeconds) < 2, "read as a press that ran through, priced now");
        Console.WriteLine(_bad == 0 ? "filter-uniques made-up: all ok" : $"filter-uniques made-up: {_bad} FAIL");
        return _bad == 0 ? 0 : 1;
    }
}
