using System.Globalization;
using PoE2PriceTool.Bases;
using PoE2PriceTool.GameFiles;

/// <summary>
/// bone-odds-check (round 116): on made-up numbers only, no file read or written and no request sent -
/// 1. the Well of Souls' pick (CraftOdds.PickOfThree) against a hand-worked case and against a simulation of the draw as poe2wiki tells it (three
///    options by weight, never one modifier type twice, one of them exclusive when one can roll);
/// 2. the weights the Compendium and the crafting odds show (ModWeights.ShownIn) on made-up poe2db pages: a class's own estimate, one borrowed from the
///    nearest kind of item, a tie, a class poe2db splits, a modifier the class does not have, and one no page estimates;
/// 3. the bones' table (CraftCurrencies): which classes each is used on, the Gnawed bones' highest item level and the Ancient ones' Minimum Modifier Level.
/// </summary>
static class BoneOddsCheck
{
    public static int Run()
    {
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static string F(double v) => v.ToString("0.000000", CultureInfo.InvariantCulture);

        // 1a. Hand-worked: A (weight 1, always the wanted one), B (1), C (2); two drawn. A is missed only by B then C (1/4 x 2/3) or C then B (2/4 x 1/2):
        // 5/12, so the pick is the wanted one 7/12 of the time.
        {
            var units = new List<(double, double[])> { (1, [1.0]), (1, [0.0]), (2, [0.0]) };
            var two = CraftOdds.PickOfThree(units, 2, [0.0]);
            Check($"pick of two from A1 B1 C2, A wanted: {F(two[0])} (7/12 = {F(7.0 / 12)}), none {F(two[1])}", Math.Abs(two[0] - 7.0 / 12) < 1e-12 && Math.Abs(two[1] - 5.0 / 12) < 1e-12);
            var three = CraftOdds.PickOfThree(units, 3, [0.0]);
            Check($"pick of three from three units: A always offered ({F(three[0])})", Math.Abs(three[0] - 1) < 1e-12);
            var excl = CraftOdds.PickOfThree(units, 2, [0.25]);
            Check($"an exclusive option wanted 1 in 4 beside them: {F(excl[0])} (1 - 5/12 x 3/4 = {F(1 - 5.0 / 12 * 0.75)})", Math.Abs(excl[0] - (1 - 5.0 / 12 * 0.75)) < 1e-12);
        }
        // 1b. Two wanted modifiers: the pick takes the first one offered. A unit wanted 0 half its tiers, another wanted 1: the chances add up to 1.
        {
            var units = new List<(double, double[])> { (300, [0.5, 0.0]), (200, [0.0, 1.0]), (500, [0.0, 0.0]), (1000, [0.0, 0.0]), (250, [0.0, 0.0]) };
            var p = CraftOdds.PickOfThree(units, 3, [0.0, 0.0]);
            Check($"two wanted modifiers: {F(p[0])} + {F(p[1])} + none {F(p[2])} = {F(p.Sum())}", Math.Abs(p.Sum() - 1) < 1e-12);
            // The simulation: the game's draw, one option at a time, by weight, never a unit twice; a unit's option is wanted by its tiers' share.
            var rng = new Random(116);
            const int runs = 400_000;
            var got = new double[3];
            for (var r = 0; r < runs; r++)
            {
                var left = Enumerable.Range(0, units.Count).ToList();
                var offered = new List<int>();
                for (var d = 0; d < 3 && left.Count > 0; d++)
                {
                    var total = left.Sum(u => units[u].Item1);
                    var x = rng.NextDouble() * total;
                    var at = 0;
                    while (at < left.Count - 1 && (x -= units[left[at]].Item1) >= 0) at++;
                    var u = left[at];
                    left.RemoveAt(at);
                    var y = rng.NextDouble();
                    offered.Add(y < units[u].Item2[0] ? 0 : y < units[u].Item2[0] + units[u].Item2[1] ? 1 : 2);
                }
                got[offered.Min()]++;
            }
            for (var i = 0; i < 3; i++)
            {
                var sim = got[i] / runs;
                var sigma = Math.Sqrt(p[i] * (1 - p[i]) / runs);
                Check($"simulation of {runs:N0} picks, outcome {(i < 2 ? $"wanted {i}" : "none")}: worked {F(p[i])}, simulated {F(sim)} (within 4 sigma = {F(4 * sigma)})", Math.Abs(sim - p[i]) <= 4 * sigma + 1e-9);
            }
        }

        // 2. The weights shown, on made-up poe2db pages.
        {
            var now = DateTime.UtcNow;
            ModWeights.PageInfo Page(string page, string cls, string attr = "") => new(page, "https://example.invalid/" + page, cls, attr, "", now, now, 10, 10);
            var w = new ModWeights.WeightsFile
            {
                Format = ModWeights.Format,
                Pages = [Page("Daggers", "Dagger"), Page("Two_Hand_Swords", "Two Hand Sword"), Page("Quarterstaves", "Warstaff"), Page("Talismans", "Talisman"),
                         Page("Gloves", "Gloves"), Page("Body_Armours_str", "Body Armour", "str"), Page("Body_Armours_dex", "Body Armour", "dex")],
                Weights = new()
                {
                    ["OwnDagger"] = new() { ["Daggers"] = 500, ["Two_Hand_Swords"] = 1 },
                    ["Borrow"] = new() { ["Two_Hand_Swords"] = 1, ["Quarterstaves"] = 750, ["Gloves"] = 1000 },
                    ["Tie"] = new() { ["Two_Hand_Swords"] = 1, ["Quarterstaves"] = 750, ["Talismans"] = 500 },
                    ["Split"] = new() { ["Body_Armours_str"] = 1000, ["Body_Armours_dex"] = 800 },
                    ["NotOnSwords"] = new() { ["Daggers"] = 400 },
                    ["NoneAnywhere"] = new() { ["Two_Hand_Swords"] = 1, ["Daggers"] = 1 },
                },
            };
            var own = ModWeights.ShownIn(w, "OwnDagger", "Dagger");
            Check($"a class's own estimate: {own.Weight} borrowed {own.Borrowed}", own is { Weight: 500, Borrowed: false });
            var kin = ModWeights.ShownIn(w, "Borrow", "Two Hand Sword");
            Check($"not estimated on Two Hand Swords: borrowed from the same group (Quarterstaves 750, not Gloves 1,000): {kin.Weight} from \"{kin.From}\" borrowed {kin.Borrowed}",
                kin is { Weight: 750, Borrowed: true } && kin.From.Contains("Quarterstaves 750", StringComparison.Ordinal));
            var tie = ModWeights.ShownIn(w, "Tie", "Two Hand Sword");
            Check($"a tie in the group (750 and 500): the lower, {tie.Weight}", tie is { Weight: 500, Borrowed: true });
            var split = ModWeights.ShownIn(w, "Split", "Body Armour");
            Check($"a split class with no attribute, its pages differ (1,000 and 800): {split.Weight}, its own (borrowed {split.Borrowed})", split is { Weight: 800, Borrowed: false });
            var str = ModWeights.ShownIn(w, "Split", "Body Armour", "str");
            Check($"the same with the attribute str: its own page's {str.Weight}", str is { Weight: 1000, Borrowed: false });
            var not = ModWeights.ShownIn(w, "NotOnSwords", "Two Hand Sword");
            Check($"a modifier poe2db does not list on the class: no weight ({not.Weight?.ToString(CultureInfo.InvariantCulture) ?? "none"})", not.Weight is null);
            var none = ModWeights.ShownIn(w, "NoneAnywhere", "Two Hand Sword");
            Check($"no page estimates it: poe2db's 1, not borrowed ({none.Weight}, {none.Borrowed})", none is { Weight: 1, Borrowed: false });
        }

        // 3. The bones, as the game's AbyssBenchTicketTypes table has them (read 12-25).
        {
            var gnawed = CraftCurrencies.Of("Gnawed Jawbone");
            var ancient = CraftCurrencies.Of("Ancient Jawbone");
            Check($"Gnawed Jawbone: desecrates ({gnawed.Does}), item level {gnawed.MaxLevel} or below", gnawed is { Does: CraftDoes.Desecrate, MaxLevel: 64, Floor: 0 });
            Check($"Ancient Jawbone: Minimum Modifier Level {ancient.Floor}, any item level", ancient is { Does: CraftDoes.Desecrate, Floor: 40, MaxLevel: 0 });
            Check("Jawbones on Two Hand Swords and Quivers, not on Gloves", CraftCurrencies.BonesFor("Two Hand Sword").Contains("Preserved Jawbone")
                && CraftCurrencies.BonesFor("Quiver").Contains("Ancient Jawbone") && !CraftCurrencies.BonesFor("Gloves").Any(b => b.EndsWith("Jawbone", StringComparison.Ordinal)));
            Check("Ribs on Gloves and Foci, Collarbones on Rings", CraftCurrencies.BonesFor("Gloves").Contains("Ancient Rib") && CraftCurrencies.BonesFor("Focus").Contains("Gnawed Rib")
                && CraftCurrencies.BonesFor("Ring").Contains("Preserved Collarbone"));
            Check("the Altered Collarbone is still not known (its otherworldly chance)", CraftCurrencies.Of("Altered Collarbone").Does == CraftDoes.Unknown);
            Check("Omen of Dextral Necromancy: only suffixes on a bone", CraftCurrencies.Of("Omen of Dextral Necromancy") is { Omen: OmenDoes.Suffixes, For: [CraftDoes.Desecrate] });
            Check("Omen of Abyssal Echoes: the three once more", CraftCurrencies.Of("Omen of Abyssal Echoes") is { Omen: OmenDoes.Reroll });
            Check("Omen of the Blackblooded: Kurgal's", CraftCurrencies.LordOf(CraftCurrencies.Of("Omen of the Blackblooded").Omen) == "Kurgal");
        }

        Console.WriteLine(bad == 0 ? "bone-odds-check: all OK" : $"bone-odds-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
