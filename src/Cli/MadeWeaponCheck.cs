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
        Console.WriteLine(bad == 0 ? "made-weapon-check: all OK" : $"made-weapon-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
