using PoE2PriceTool;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Overlay;

/// <summary>
/// tier-check &lt;file&gt;: the in-game overlay's tier check (TierCheck) on an item copied in the game, saved to a file - one row per modifier line: its
/// tier and the tier's range, the best tier this base can have at the item's level, how far below that it is, the roll's third, and the item level its
/// tier needs. Makes no trade search (RePoE's table and the trade site's stat list, as the engine loaded them).
/// </summary>
static class TierCheckCommand
{
    public static int Run(string[] args, Engine e)
    {
        if (args.Length == 0) { Console.WriteLine("tier-check <file with a copied item text>"); return 1; }
        if (!File.Exists(args[0])) { Console.WriteLine($"no file {args[0]}"); return 1; }
        var text = File.ReadAllText(args[0]);
        if (CopiedItemParser.Parse(text) is not { } copied) { Console.WriteLine("not read as an item: nothing checked"); return 1; }
        var r = TierCheck.Check(copied, e);
        Console.WriteLine($"ITEM {(copied.Name.Length > 0 ? copied.Name + ", " : "")}{copied.TypeLine} | base {r.BaseType} | {r.ItemClass} | {copied.Rarity} | item level {r.ItemLevel} | " +
                          (r.Advanced ? "advanced copy" : "plain copy") + (r.Note.Length > 0 ? $" | {r.Note}" : ""));
        Console.WriteLine($"  {"kind",-10} {"side",-6} {"tier",-6} {"range",-15} {"best@" + r.ItemLevel,-8} {"below",-5} {"roll",-4} {"needs",-5} line");
        int judged = 0, unknown = 0, listed = 0;
        foreach (var m in r.Mods)
        {
            switch (m.Status)
            {
                case TierStatus.Judged: judged++; break;
                case TierStatus.Unknown: unknown++; break;
                default: listed++; break;
            }
            for (var i = 0; i < m.Lines.Count; i++)
            {
                var l = m.Lines[i];
                if (i > 0)
                {
                    // A hybrid's further lines: the modifier's verdict is on its first line.
                    Console.WriteLine($"  {"",-10} {"",-6} {"",-6} {l.TierRange,-15} {"",-8} {"",-5} {"",-4} {"",-5} {l.Text}   (same modifier)");
                    continue;
                }
                if (m.Status == TierStatus.Judged)
                {
                    var tier = $"T{m.Tier}/{m.TierCount}";
                    var best = m.BestTier is { } b ? $"T{b}" : "?";
                    var below = m.Below?.ToString() ?? "?";
                    Console.WriteLine($"  {m.Kind,-10} {m.Generation,-6} {tier,-6} {l.TierRange,-15} {best,-8} {below,-5} {Roll(m.Roll),-4} {m.TierLevel,-5} {l.Text}" +
                                      $"   [{m.Name}; {m.How}{(m.Reason.Length > 0 ? "; " + m.Reason : "")}]");
                }
                else
                {
                    var what = m.Status == TierStatus.NotJudged ? "not judged" : "tier unknown";
                    var roll = m.Roll == RollPlace.None ? "" : $" (roll {Roll(m.Roll)} by the copy's range)";
                    Console.WriteLine($"  {m.Kind,-10} {m.Generation,-6} {"-",-6} {l.TierRange,-15} {"-",-8} {"-",-5} {Roll(m.Roll),-4} {"-",-5} {l.Text}   [{what}: {m.Reason}{roll}]");
                }
            }
        }
        Console.WriteLine($"TIER CHECK: {r.Mods.Count} modifiers - {judged} judged, {unknown} tier unknown, {listed} listed only");
        return 0;
    }

    static string Roll(RollPlace p) => p switch { RollPlace.Low => "low", RollPlace.Mid => "mid", RollPlace.High => "high", _ => "-" };
}
