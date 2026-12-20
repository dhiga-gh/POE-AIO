using System.Text.Json.Nodes;
using PoE2PriceTool.Pricing;

/// <summary>
/// waystones-trace [file] (round 76): his tracer counted (data/waystone-trace.jsonl, WaystoneTrace) - how the Waystones were priced, corrupted ones apart, and
/// for those that had a search of their own how near the table alone came (within half to double). Dillon 12-18 08:31 UTC: "as long as we put like a tracer
/// on, we can keep track of the data." Reads only; sends nothing.
/// </summary>
static partial class WaystoneCheck
{
    public static int Trace(string? file)
    {
        file ??= WaystoneTrace.FileName;
        if (!File.Exists(file)) { Console.WriteLine($"no tracer lines yet ({file})"); return 0; }
        var lines = File.ReadAllLines(file).Where(l => l.Length > 0).Select(l => JsonNode.Parse(l)!).ToList();
        if (lines.Count == 0) { Console.WriteLine("the tracer file is empty"); return 0; }
        bool Corrupted(JsonNode l) => l["corrupted"]?.GetValue<bool?>() == true;
        Console.WriteLine($"{lines.Count} Waystones traced, {(string?)lines[0]["at"]} to {(string?)lines[^1]["at"]}");
        foreach (var g in lines.GroupBy(l => (string?)l["how"] ?? "?").OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Key}: {g.Count()} ({g.Count(Corrupted)} corrupted)");
        var own = lines.Where(l => (string?)l["how"] == "own search" && (double?)l["ex"] is > 0 && (double?)l["tableEx"] is > 0).ToList();
        foreach (var c in own.GroupBy(Corrupted))
        {
            var near = c.Count(l => (double)l["tableEx"]! >= (double)l["ex"]! / 2 && (double)l["tableEx"]! <= (double)l["ex"]! * 2);
            Console.WriteLine($"  own search against the table alone, {(c.Key ? "corrupted" : "not corrupted")}: {near} of {c.Count()} within half to double");
        }
        return 0;
    }
}
