namespace PoE2PriceTool.Data;

/// <summary>
/// What New item marks on a weapon base: what its base is built for, beside the other bases of its class.
/// Dillon 12-12 21:48 UTC, with a picture of New item's crossbows: "This needs to show the implicit damage range of the crossbow as well. Maybe you can
/// add like a little icon for which one is the best and the ones that are the highest crit." and, right after: "like if we can give it like a bit of a
/// range of like high base damage, low attack speed, high crit, like those 3 icons."
/// </summary>
public static class WeaponMarks
{
    /// <summary>
    /// A base's marks and what they were judged against. DamageOver: its average hit over the usual one of its class's bases near its level (1.4 = 40%
    /// more); UsualSpeed / UsualCrit: the class's middle attack speed and critical hit chance. MostDps: no other base of the class has more damage per
    /// second.
    /// </summary>
    public sealed record Marks(bool HighDamage, bool LowSpeed, bool HighCrit, bool MostDps, double DamageOver, double UsualSpeed, double UsualCrit)
    {
        public bool Any => HighDamage || LowSpeed || HighCrit;
    }

    // CLAUDE-CHOICE(weapon-marks-rule): his three icons, each judged inside its own class (a crossbow against crossbows). High base damage: its average
    // hit (every damage type, (min + max) / 2) is 10% or more above the middle one of the class's bases within 10 levels of it (3 or more of them), as
    // base damage grows with the level and a plain "highest" would mark only the last bases. Low attack speed: 5% or more below the class's middle
    // speed. High crit: 10% or more above the class's middle critical hit chance. "Middle" is the median | IMPLIES: 1.0's crossbows: damage Infernal,
    // Stout, Trarthan ...; crit Elegant and Piercing (8.5%), Dedalian (7%); slow Extravagant, Stout, Trarthan ...; a base can carry two or three; a base
    // with none is an ordinary one of its class.
    const double DamageAbove = 1.10, SpeedBelow = 0.95, CritAbove = 1.10;
    const int NearLevels = 10, NearBases = 3;

    /// <summary>
    /// The marks of these bases, by base name; a base with no weapon numbers (armour, jewellery, wands, RePoE's list) has none.
    /// CLAUDE-CHOICE(weapon-marks-twins-apart): the Runeforged and Runemastered twins are judged among themselves, as New item lists them apart (its
    /// Runeforged button) | IMPLIES: a plain base's marks do not move with the twins, which are stronger copies of it.
    /// </summary>
    public static IReadOnlyDictionary<string, Marks> Of(IEnumerable<EquipmentBases.Base> bases)
    {
        var all = new Dictionary<string, Marks>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in bases.Where(b => b.Weapon is { AverageHit: > 0 })
                     .GroupBy(b => (b.ItemClass.ToLowerInvariant(), Twin: NewItemChoice.PlainName(b.Name) != b.Name)))
        {
            var list = group.ToList();
            var speed = Middle(list.Select(b => b.Weapon!.AttacksPerSecond));
            var crit = Middle(list.Select(b => b.Weapon!.Crit));
            var most = list.Max(b => b.Weapon!.Dps);
            foreach (var b in list)
            {
                var w = b.Weapon!;
                var near = list.Where(o => !ReferenceEquals(o, b) && Math.Abs(o.RequiredLevel - b.RequiredLevel) <= NearLevels).Select(o => o.Weapon!.AverageHit).ToList();
                var over = near.Count >= NearBases ? w.AverageHit / Middle(near) : 1;
                all[b.Name] = new Marks(over >= DamageAbove, w.AttacksPerSecond <= speed * SpeedBelow, w.Crit >= crit * CritAbove && crit > 0, w.Dps >= most, over, speed, crit);
            }
        }
        return all;
    }

    static double Middle(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }
}
