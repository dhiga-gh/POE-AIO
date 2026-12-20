using System.Globalization;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

/// <summary>
/// craft-odds [file] [--makers] [--query]: the odds and costs of every outcome in a crafting-bases.json (config's own without a file), as the Crafting
/// bases page shows them (CraftOdds): each line's chance and the pool it is drawn from, the steps, the case's chance, what it costs until it hits, and what
/// the numbers rest on. --query: instead, the trade search each base and outcome would send (nothing is sent). --makers: for every line, the currencies that can make it, each with its chance. Reads files only; no trade request.
/// </summary>
static class CraftOddsCommand
{
    public static int Run(string[] args, Engine e)
    {
        var file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        CraftingBases bases;
        if (file is null) bases = e.Bases;
        else
        {
            if (!File.Exists(file)) { Console.WriteLine($"no file {file}"); return 1; }
            bases = JsonSerializer.Deserialize<CraftingBases>(File.ReadAllText(file), ConfigStore.Options) ?? new();
        }
        for (var i = 0; i < 600 && GameMods.Current is null; i++) Thread.Sleep(100);
        var read = System.Diagnostics.Stopwatch.StartNew();
        var warm = CraftOdds.Warm();
        Console.WriteLine($"CRAFT ODDS: {bases.Bases.Count} bases | groups read {warm} in {read.ElapsedMilliseconds} ms | weights read {ModWeights.ReadUtc:yyyy-MM-dd}");
        foreach (var b in bases.Bases)
        {
            if (args.Contains("--query"))
            {
                foreach (var one in b.Outcomes.Select(o => BaseTracker.OutcomeSearch(b, o)).Prepend(b))
                    Console.WriteLine($"QUERY {one.Name}\n{e.BaseTracker.BuildQueryAsync(one, CancellationToken.None).GetAwaiter().GetResult().ToJsonString()}");
                continue;
            }
            Console.WriteLine($"BASE {b.Name} | {(b.BaseType.Length > 0 ? b.BaseType : "any " + b.ItemClass)} | {b.Rarity} | every try: {string.Join(", ", b.Attempt.Select(a => $"{a.Count}x {a.Name}"))}");
            foreach (var o in b.Outcomes)
            {
                var time = System.Diagnostics.Stopwatch.StartNew();
                var r = CraftOdds.Work(b, o, null, e.Rates);
                time.Stop();
                Console.WriteLine($"  CASE {o.Case} | chance {Raw(r.Chance)} = {CraftOdds.Percent(r.Chance)}{(r.Tries is { } t ? $", {CraftOdds.OneIn(t)}" : "")} | known part {Raw(r.Known)} | own {r.OwnEx:0.##} ex" +
                                  $" | a try that makes it {r.HitEx:0.##} ex | until it hits {(r.ExpectedEx is { } x ? $"{x:0.##} ex" : "-")} | {time.ElapsedMilliseconds} ms");
                foreach (var l in r.Lines)
                    Console.WriteLine($"    {Raw(l.Chance),-12} {l.Source,-8} {string.Join(" / ", o.Affixes.Skip(l.Index).Take(l.Count).Select(a => a.Text + (a.UpToTier is { } u ? $" T{u}" : "") + (a.Min is { } m ? $" {m.ToString(CultureInfo.InvariantCulture)}+" : "")))}" +
                                      $"  <- {string.Join(" + ", o.Affixes[l.Index].Uses ?? [])}{(l.Pool is { } p ? $"  [{p.Hit:#,0.#} of {p.All:#,0.#}]" : "")}{(l.Why.Length > 0 ? $"  ({l.Why})" : "")}");
                foreach (var s in r.Steps) Console.WriteLine($"    step [{s.Kind}] {string.Join(" + ", s.Uses)} x{s.Times}: lines {string.Join(",", s.Lines)} chance {Raw(s.Chance)} reached {Raw(s.Reach)}");
                foreach (var n in r.Notes) Console.WriteLine($"    note: {n}");
                if (r.Unpriced.Count > 0) Console.WriteLine($"    no price: {string.Join(", ", r.Unpriced)}");
                if (!args.Contains("--makers")) continue;
                foreach (var l in r.Lines)
                {
                    time.Restart();
                    var makers = CraftOdds.MakersOf(b, o, l.Index, e.Rates);
                    Console.WriteLine($"    makers of {o.Affixes[l.Index].Text} ({time.ElapsedMilliseconds} ms): " +
                                      string.Join("; ", makers.Select(m => $"{m.Name} {CraftOdds.Percent(m.Chance)}{(m.EachEx is { } ex ? $" {ex:0.##} ex" : "")}{(m.Why.Length > 0 ? $" ({m.Why})" : "")}")));
                }
            }
        }
        return 0;
    }

    static string Raw(double? v) => v is { } x ? x.ToString("0.000000", CultureInfo.InvariantCulture) : "-";
}
