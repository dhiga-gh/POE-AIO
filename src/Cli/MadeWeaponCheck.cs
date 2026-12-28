using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// made-weapon-check (round 115b): a made weapon's damage per second, physical and elemental (RuneAdjust.MadeWeapon), on made-up bases and lines, each
/// against the number worked out by hand the way Path of Building (PoE2) works out a weapon (Classes/Item.lua: each type's low and high end rounded
/// after its increases, the attacks a second rounded to 2 places). Dillon 12-25 his time: "also i hand made anitem and dps phys dps and ele dps didnt get
/// filled out can we makenit do that" / "might be some insigh in path of building" / "on how calc". No engine, no file, no request.
/// </summary>
static class MadeWeaponCheck
{
    public static int Run()
    {
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static bool Near(double? a, double? b) => a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 0.005;
        static ItemMod Line(string text, string kind = "explicit") => new() { Kind = kind, Text = text };
        static TradeItem Made(int quality, params ItemMod[] lines) => new()
        {
            ItemClass = "One Hand Maces", BaseType = "Made Up Mace", TypeLine = "Made Up Mace", Rarity = "Rare", Quality = quality, Mods = [.. lines],
        };
        static WeaponInfo Base(int attackMs, params (string Kind, int Min, int Max)[] damage) => new([.. damage.Select(d => new BaseDamage(d.Kind, d.Min, d.Max))], 5, attackMs, 0);
        void Weapon(string what, TradeItem item, WeaponInfo? weapon, (double? Dps, double? Pdps, double? Edps, double Aps)? expected)
        {
            var got = RuneAdjust.MadeWeapon(item, weapon);
            static string Words((double? Dps, double? Pdps, double? Edps, double Aps)? f) =>
                f is { } x ? $"{x.Pdps?.ToString("0.##") ?? "-"} physical, {x.Edps?.ToString("0.##") ?? "-"} elemental, {x.Dps?.ToString("0.##") ?? "-"} in all, {x.Aps:0.##} a second" : "none";
            var ok = got is null ? expected is null
                : expected is { } e && Near(got.Value.Dps, e.Dps) && Near(got.Value.Pdps, e.Pdps) && Near(got.Value.Edps, e.Edps) && Near(got.Value.Aps, e.Aps);
            Check($"{what}: {Words(got)} ({Words(expected)})", ok);
        }

        // 10-20 physical at 0.8 s: 1.25 a second, 10% faster = 1.375, rounded 1.38. Physical (10+5) x 1.6 = 24, (20+9) x 1.6 = 46.4 -> 46: 35 x 1.38 = 48.3.
        // Lightning 3-51: 27 x 1.38 = 37.26; fire 4-7 (a rune's): 5.5 x 1.38 = 7.59; elemental 44.85; in all 93.15.
        var mace = Base(800, ("Physical", 10, 20));
        Weapon("affixes, a rune and attack speed", Made(0, Line("Adds 5 to 9 Physical Damage"), Line("60% increased Physical Damage"), Line("10% increased Attack Speed"),
            Line("Adds 3 to 51 Lightning Damage"), Line("Adds 4 to 7 Fire Damage", "rune")), mace, (93.15, 48.3, 44.85, 1.38));
        // 30-50 at 1.5 s: 0.667 a second, rounded 0.67; 20% quality: 36 to 60, 48 x 0.67 = 32.16.
        Weapon("a base with no line, 20% quality", Made(20), Base(1500, ("Physical", 30, 50)), (32.16, 32.16, null, 0.67));
        // 1-3 at 1 s, 25% increased: 1.25 -> 1, 3.75 -> 4: 2.5 a second.
        Weapon("each end rounded after its increase", Made(0, Line("25% increased Physical Damage")), Base(1000, ("Physical", 1, 3)), (2.5, 2.5, null, 1));
        // A pseudo total is no line of the item's: left out. Chaos 10-20 at 1 s: 15 in all, none physical or elemental beyond the base's 10-20 physical (15).
        Weapon("chaos added, a pseudo total left out", Made(0, Line("Adds 10 to 20 Chaos Damage"), Line("Adds 100 to 200 Physical Damage", "pseudo")),
            Base(1000, ("Physical", 10, 20)), (30, 15, null, 1));
        // A base with elemental damage of its own (none physical): 5-15 cold at 1.25 s (0.8 a second): 8.
        Weapon("a base of elemental damage alone", Made(0), Base(1250, ("Cold", 5, 15)), (8, null, 8, 0.8));
        Weapon("no base numbers known", Made(0), null, null);
        Weapon("a base with no attack time", Made(0), Base(0, ("Physical", 10, 20)), null);
        // Round 119: a copied weapon's damage after its lines change (RuneAdjust.WeaponAfterLines). Dillon 12-28 00:08 UTC: "So that it properly
        // reflects it with the stats, instead of just using the one that was copied." The copy: the mace above (10-20 physical, 0.8 s) with 5-9 added,
        // 60% increased, 10% faster and 3-51 lightning: physical 24-46 (35) x 1.38 = 48.3, lightning 27 x 1.38 = 37.26, 85.56 in all.
        static TradeItem Copied((double? Dps, double? Pdps, double? Edps, double Aps) f, params ItemMod[] lines) => new()
        {
            ItemClass = "One Hand Maces", BaseType = "Made Up Mace", TypeLine = "Made Up Mace", Rarity = "Rare", Mods = [.. lines],
            Dps = f.Dps, Pdps = f.Pdps, Edps = f.Edps, AttacksPerSecond = f.Aps,
        };
        void After(string what, TradeItem before, TradeItem now, WeaponInfo? known, (double? Dps, double? Pdps, double? Edps, double Aps)? expected)
        {
            var got = RuneAdjust.WeaponAfterLines(before, now, known);
            static string Words((double? Dps, double? Pdps, double? Edps, double Aps)? f) =>
                f is { } x ? $"{x.Pdps?.ToString("0.####") ?? "-"} physical, {x.Edps?.ToString("0.####") ?? "-"} elemental, {x.Dps?.ToString("0.####") ?? "-"} in all, {x.Aps:0.##} a second" : "none";
            var ok = got is null ? expected is null
                : expected is { } e && Near(got.Value.Dps, e.Dps) && Near(got.Value.Pdps, e.Pdps) && Near(got.Value.Edps, e.Edps) && Near(got.Value.Aps, e.Aps);
            Check($"copied, {what}: {Words(got)} ({Words(expected)})", ok);
        }
        static ItemMod Flat() => Line("Adds 5 to 9 Physical Damage");
        static ItemMod Inc(int v) => Line($"{v}% increased Physical Damage");
        static ItemMod Speed(int v) => Line($"{v}% increased Attack Speed");
        static ItemMod Lightning(int hi) => Line($"Adds 3 to {hi} Lightning Damage");
        var copied = Copied((85.56, 48.3, 37.26, 1.38), Flat(), Inc(60), Speed(10), Lightning(51));
        // Attack speed 10% -> 8%: 1.25 x 1.08 = 1.35; 35 x 1.35 = 47.25, 27 x 1.35 = 36.45, 83.7. The same whether the base is known or worked back
        // (1.38 / 1.10 x 1.08 = 1.3549 -> 1.35; the hit 48.3 / 1.38 = 35 kept).
        After("attack speed lowered, base known", copied, Copied(default, Flat(), Inc(60), Speed(8), Lightning(51)), mace, (83.7, 47.25, 36.45, 1.35));
        After("attack speed lowered, base worked back", copied, Copied(default, Flat(), Inc(60), Speed(8), Lightning(51)), null, (83.7, 47.25, 36.45, 1.35));
        // 60% -> 40% increased, base known: 15 x 1.4 = 21, 29 x 1.4 = 40.6 -> 41: 31 x 1.38 = 42.78; 42.78 + 37.26 = 80.04.
        After("increased physical lowered, base known", copied, Copied(default, Flat(), Inc(40), Speed(10), Lightning(51)), mace, (80.04, 42.78, 37.26, 1.38));
        // Worked back: the base hit 35 / 1.6 - 7 = 14.875; (14.875 + 7) x 1.4 = 30.625 (no rounding of the ends); x 1.38 = 42.2625; 79.5225 in all.
        After("increased physical lowered, base worked back", copied, Copied(default, Flat(), Inc(40), Speed(10), Lightning(51)), null, (79.5225, 42.2625, 37.26, 1.38));
        // A base whose numbers do not give the copy's (12-20: 50.37 physical, not 48.3) is not used: worked back, as above.
        After("a base that does not fit the copy", copied, Copied(default, Flat(), Inc(40), Speed(10), Lightning(51)), Base(800, ("Physical", 12, 20)), (79.5225, 42.2625, 37.26, 1.38));
        After("lines as copied", copied, Copied(default, Flat(), Inc(60), Speed(10), Lightning(51)), null, (85.56, 48.3, 37.26, 1.38));
        // The added physical line taken off, base known: 10 x 1.6 = 16, 20 x 1.6 = 32: 24 x 1.38 = 33.12; 33.12 + 37.26 = 70.38.
        After("added physical taken off", copied, Copied(default, Inc(60), Speed(10), Lightning(51)), mace, (70.38, 33.12, 37.26, 1.38));
        // Lightning 3-51 -> 3-40, worked back: 27 - 27 + 21.5 = 21.5 x 1.38 = 29.67; 48.3 + 29.67 = 77.97.
        After("added lightning lowered", copied, Copied(default, Flat(), Inc(60), Speed(10), Lightning(40)), null, (77.97, 48.3, 29.67, 1.38));
        After("no attacks a second", Copied((10, 10, null, 0), Speed(10)), Copied(default, Speed(8)), null, null);
        Console.WriteLine(bad == 0 ? "made-weapon-check: all OK" : $"made-weapon-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
