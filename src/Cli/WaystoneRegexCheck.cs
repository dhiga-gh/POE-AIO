using System.Text.RegularExpressions;
using PoE2PriceTool.Stash;

/// <summary>
/// waystone-regex-check (round 78, the Waystone regex builder of his 12-18 15:21 UTC words): the regexes WaystoneRegex makes, run against Waystone texts as
/// the game copies them, through Claude's model of the game's search box. Reads and writes nothing.
/// CLAUDE'S READING (not his words, and not the game's own code): the model - the terms are split at spaces outside quotes; each is a regex found anywhere in
/// the item's text, upper and lower case alike, "." never passing a line's end; a leading "!" keeps what the term does not find; every term must hold.
/// </summary>
static class WaystoneRegexCheck
{
    static int _bad;

    static void Say(bool ok, string what)
    {
        if (!ok) _bad++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    /// <summary>The game's search as modelled above.</summary>
    internal static bool Keeps(string regex, string text)
    {
        foreach (Match m in Regex.Matches(regex, "\"([^\"]*)\"|(\\S+)"))
        {
            var term = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            var not = term.StartsWith('!');
            if (not) term = term[1..];
            if (term.Length == 0) continue;
            if (Regex.IsMatch(text, term, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) == not) return false;
        }
        return true;
    }

    /// <summary>A Waystone as the game copies it (his tier 15 Hate Carving's layout, 12-18; a number of 0 leaves its line out, as the game does).</summary>
    static string Text(int tier = 15, string rarity = "Rare", int itemRarity = 0, int monsterRarity = 67, int effectiveness = 29, int packSize = 7, int drop = 85,
        bool corrupted = true)
    {
        var lines = new List<string> { "Item Class: Waystones", "Rarity: " + rarity };
        if (rarity == "Rare") lines.Add("Hate Carving");
        lines.Add($"Waystone (Tier {tier})");
        lines.Add("--------");
        lines.Add("Monster Level: 79");
        lines.Add("Revives Available: 0 (augmented)");
        if (packSize > 0) lines.Add($"Pack Size: +{packSize}% (augmented)");
        if (itemRarity > 0) lines.Add($"Item Rarity: +{itemRarity}% (augmented)");
        if (monsterRarity > 0) lines.Add($"Monster Rarity: +{monsterRarity}% (augmented)");
        if (effectiveness > 0) lines.Add($"Monster Effectiveness: +{effectiveness}% (augmented)");
        if (drop > 0) lines.Add($"Waystone Drop Chance: +{drop}% (augmented)");
        lines.AddRange(["--------", "Item Level: 81", "--------",
            "Monsters deal 16% of Damage as Extra Fire", "Monsters have 92% increased Stun Buildup", "23% more Monster Life", "17% increased Monster Damage",
            "Monsters Break Armour equal to 25% of Physical Damage dealt", "Monsters have 33% chance to Poison on Hit",
            "Monsters have 30% increased Attack, Cast and Movement Speed", "Area has 35% increased number of Rare Monsters", "Players have 40% reduced Maximum Recovery Rate",
            "--------", "Can be used in a Map Device, allowing you to enter a Map. Waystones can only be used once."]);
        if (corrupted) lines.AddRange(["--------", "Corrupted"]);
        return string.Join("\n", lines);
    }

    public static int Run()
    {
        // 1. "At least n" against every number from 0 to 400 on the Item Rarity line.
        var wrong = new List<string>();
        for (var n = 1; n <= 300; n++)
        {
            var regex = WaystoneRegex.Of(new WaystoneRegexWants { ItemRarity = n });
            for (var v = 0; v <= 400; v++)
                if (Keeps(regex, Text(itemRarity: v, monsterRarity: 0, effectiveness: 0, packSize: 0, drop: 0)) != v >= n && wrong.Count < 8) wrong.Add($"at least {n}, a Waystone of {v}: {regex}");
        }
        Say(wrong.Count == 0, $"\"at least\" on 300 minimums against Waystones of 0 to 400 (120,300 pairs){(wrong.Count > 0 ? ": " + string.Join(" | ", wrong) : "")}");

        // 2. Each line's few letters find that line alone: one more than its own number is never found through another line's bigger number.
        var all = Text(itemRarity: 20, monsterRarity: 67, effectiveness: 29, packSize: 7, drop: 85);
        foreach (var (name, own, make) in new (string, int, Func<int, WaystoneRegexWants>)[]
        {
            ("Item Rarity", 20, n => new() { ItemRarity = n }), ("Monster Rarity", 67, n => new() { MonsterRarity = n }), ("Monster Effectiveness", 29, n => new() { Effectiveness = n }),
            ("Pack Size", 7, n => new() { PackSize = n }), ("Waystone Drop Chance", 85, n => new() { DropChance = n }),
        })
        {
            var at = WaystoneRegex.Of(make(own));
            var over = WaystoneRegex.Of(make(own + 1));
            Say(Keeps(at, all) && !Keeps(over, all), $"{name} {own}: \"{own}+\" keeps it, \"{own + 1}+\" does not ({over})");
        }
        // A line the Waystone does not have is never found in its modifiers (each modifier has a number and a "%").
        var bare = Text(itemRarity: 0, monsterRarity: 0, effectiveness: 0, packSize: 0, drop: 0);
        foreach (var (name, w) in new (string, WaystoneRegexWants)[]
        {
            ("Item Rarity", new() { ItemRarity = 1 }), ("Monster Rarity", new() { MonsterRarity = 1 }), ("Monster Effectiveness", new() { Effectiveness = 1 }),
            ("Pack Size", new() { PackSize = 1 }), ("Waystone Drop Chance", new() { DropChance = 1 }),
        })
            Say(!Keeps(WaystoneRegex.Of(w), bare), $"no {name} line: \"1+\" finds nothing in the 9 modifiers ({WaystoneRegex.Of(w)})");

        // 3. Tiers: every range against every tier.
        wrong.Clear();
        for (var lo = 1; lo <= 16; lo++)
            for (var hi = lo; hi <= 16; hi++)
            {
                var regex = WaystoneRegex.Of(new WaystoneRegexWants { TierFrom = lo, TierTo = hi });
                for (var t = 1; t <= 16; t++)
                    if (Keeps(regex, Text(tier: t)) != (t >= lo && t <= hi) && wrong.Count < 8) wrong.Add($"tiers {lo}-{hi}, tier {t}: {regex}");
            }
        Say(wrong.Count == 0, $"tier ranges: all 136 against tiers 1 to 16{(wrong.Count > 0 ? ": " + string.Join(" | ", wrong) : "")}");

        // 4. The Waystone's rarity, corrupted or not.
        foreach (var (pick, rarity) in new[] { ("Normal", "Normal"), ("Magic", "Magic"), ("Rare", "Rare") })
        {
            var w = new WaystoneRegexWants { Normal = pick == "Normal", Magic = pick == "Magic", Rare = pick == "Rare" };
            var regex = WaystoneRegex.Of(w);
            var kept = new[] { "Normal", "Magic", "Rare" }.Where(r => Keeps(regex, Text(rarity: r))).ToList();
            Say(kept.SequenceEqual([rarity]), $"rarity {pick} ({regex}) keeps {string.Join(", ", kept)}");
        }
        var corr = WaystoneRegex.Of(new WaystoneRegexWants { Corrupted = true });
        var uncorr = WaystoneRegex.Of(new WaystoneRegexWants { Corrupted = false });
        Say(Keeps(corr, Text(corrupted: true)) && !Keeps(corr, Text(corrupted: false)) && Keeps(uncorr, Text(corrupted: false)) && !Keeps(uncorr, Text(corrupted: true)),
            $"corrupted ({corr}) and not corrupted ({uncorr})");

        // 5. His Hate Carving (tier 15, rare, Monster Rarity 67, Effectiveness 29, Pack Size 7, Drop Chance 85, corrupted), every term at once.
        var hate = Text();
        var fits = new WaystoneRegexWants { MonsterRarity = 60, Effectiveness = 25, PackSize = 5, DropChance = 80, TierFrom = 15, TierTo = 16, Rare = true, Corrupted = true };
        var full = WaystoneRegex.Of(fits);
        Say(Keeps(full, hate), $"the Hate Carving is kept by {full} ({full.Length} characters)");
        foreach (var (what, w) in new (string, WaystoneRegexWants)[]
        {
            ("Monster Rarity 70+", fits with { MonsterRarity = 70 }), ("Item Rarity 1+", fits with { ItemRarity = 1 }), ("tier 16", fits with { TierFrom = 16 }),
            ("magic", fits with { Rare = false, Magic = true }), ("not corrupted", fits with { Corrupted = false }),
        })
            Say(!Keeps(WaystoneRegex.Of(w), hate), $"... and not with {what}");

        // 6. Everything set at once stays inside the game's 250 characters.
        var most = WaystoneRegex.Of(new WaystoneRegexWants { ItemRarity = 45, MonsterRarity = 45, Effectiveness = 45, PackSize = 45, DropChance = 145, TierFrom = 7, TierTo = 16, Magic = true, Corrupted = false });
        Say(most.Length <= WaystoneRegex.GameLimit, $"every box set: {most.Length} characters ({most})");
        Say(WaystoneRegex.Of(new WaystoneRegexWants()) == "" && WaystoneRegex.Of(new WaystoneRegexWants { TierFrom = 1, TierTo = 16, Normal = true, Magic = true, Rare = true }) == "",
            "nothing set, or every tier and rarity: no regex (every Waystone kept)");
        Say(WaystoneRegex.Title(fits) == "Waystones: T15-16, rare, Monster Rarity 60+, Effectiveness 25+, Pack Size 5+, Drop Chance 80+, corrupted", "a card's title: " + WaystoneRegex.Title(fits));

        Console.WriteLine(_bad == 0 ? "waystone-regex-check: all ok" : $"waystone-regex-check: {_bad} FAILED");
        return _bad == 0 ? 0 : 1;
    }
}
