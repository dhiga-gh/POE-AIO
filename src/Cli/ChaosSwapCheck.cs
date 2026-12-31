using System.Globalization;
using PoE2PriceTool;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

/// <summary>
/// chaos-swap-check (round 146, Dillon 12-31 22:40 UTC: "Sadly, the orb can't put back on the modifier. It just took off."): the crafting odds of one
/// Chaos Orb on made-up rare Massive Mitts (item level 80) making "+2 to Level of all Melee Skills" - no config file read or written, no request sent.
/// 1. with his Empyrean Grasp's three lines on it (Armour%, Lightning and Cold Resistance): the one taken off and the two staying are all out of the draw,
///    so the line's chance is +2 Melee's weight over the whole pool less the three (poe2db: 250 of 140,200 - 21,000 = 1 in 477; 1 in 505 before round 146);
/// 2. with nothing known on it (one other modifier counted, its kind not known): nothing is left out, 250 of 140,200 (1 in 561), as before.
/// The expected numbers are worked out here from the same weights, so a re-read of poe2db's weights moves both sides alike.
/// </summary>
static class ChaosSwapCheck
{
    public static int Run(Engine e)
    {
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static string F(double? v) => v is { } x ? x.ToString("0.0000000", CultureInfo.InvariantCulture) : "-";
        for (var i = 0; i < 600 && GameMods.Current is null; i++) Thread.Sleep(100);
        CraftOdds.Warm();
        if (GameMods.Current is null || ModWeights.Current is null)
        {
            Console.WriteLine($"WRONG the game's modifiers ({GameMods.Current is not null}) or poe2db's weights ({ModWeights.Current is not null}) are not read: the odds not checked");
            return 1;
        }
        static CraftingBase Mitts(params (string Text, string Gen)[] lines) => new()
        {
            Name = "made-up Massive Mitts", BaseType = "Massive Mitts", ItemClass = "Gloves", Attributes = "Str", Rarity = "rare", MinItemLevel = 80,
            Affixes = [.. lines.Select(l => new AffixSpec { Text = l.Text, Generation = l.Gen })],
        };
        var melee = new CraftOutcome
        {
            Case = "best", Rarity = "rare",
            Affixes = [new AffixSpec { Text = "+# to Level of all Melee Skills", UpToTier = 1, Generation = "suffix", Uses = ["Chaos Orb"] }],
        };
        LineOdds? Line(CraftingBase b)
        {
            var r = CraftOdds.Work(b, melee, null, e.Rates);
            foreach (var n in r.Notes.Where(n => !n.Contains("poe2db has not estimated", StringComparison.Ordinal))) Console.WriteLine($"      note: {n}");
            return r.Lines.FirstOrDefault(l => l.Index == 0);
        }
        var hisChance = Line(Mitts(("#% increased Armour", "prefix"), ("+#% to Lightning Resistance", "suffix"), ("+#% to Cold Resistance", "suffix")))?.Chance;
        var plainChance = Line(Mitts())?.Chance;
        // +2 Melee's own weight (poe2db's Gloves_str page): the whole draw is that over the chance, so the two draws' difference is what is left out.
        var hit = ModWeights.Weight("GlobalMeleeSkillGemLevel2", "Gloves", "str");
        Console.WriteLine($"      +2 Melee weight {hit}; nothing known on it: {F(plainChance)} (1 in {1 / (plainChance ?? double.NaN):0.0}); Empyrean Grasp's lines: {F(hisChance)} (1 in {1 / (hisChance ?? double.NaN):0.0})");
        if (hisChance is not > 0 || plainChance is not > 0 || hit is not > 0)
        {
            Console.WriteLine("WRONG no chance for the melee line, or no weight for +2 Melee");
            return 1;
        }
        var whole = hit.Value / plainChance.Value;
        var left = hit.Value / hisChance.Value;
        Console.WriteLine($"      whole draw {whole:#,0}; with his lines {left:#,0}; left out {whole - left:#,0}");
        Check($"nothing known on it: the whole draw is the gloves' whole pool, 140,200 and the borrowed estimates (it is {whole:#,0})", whole > 140000 && whole < 150000);
        Check($"his three lines are all out of the draw - the one taken off too: {whole - left:#,0} left out, three kinds of 7,000 (21,000), not two (14,000)", Math.Abs(whole - left - 21000) < 1);
        Console.WriteLine(bad == 0 ? "CHAOS SWAP CHECK: all OK" : $"CHAOS SWAP CHECK: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
