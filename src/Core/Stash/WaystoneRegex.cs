using System.Globalization;
using System.Text;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.Stash;

/// <summary>What a Waystone must have for the regex to keep it: each number "at least", null for any.</summary>
public sealed record WaystoneRegexWants
{
    public int? ItemRarity { get; init; }
    public int? MonsterRarity { get; init; }
    public int? Effectiveness { get; init; }
    public int? PackSize { get; init; }
    public int? DropChance { get; init; }
    /// <summary>The Waystone's tier, from and to (1 to 16); null for no limit on that side.</summary>
    public int? TierFrom { get; init; }
    public int? TierTo { get; init; }
    /// <summary>The Waystone's own rarity: the ones ticked; none ticked, or all three, is any.</summary>
    public bool Normal { get; init; }
    public bool Magic { get; init; }
    public bool Rare { get; init; }
    /// <summary>null either; true corrupted ones only; false uncorrupted ones only.</summary>
    public bool? Corrupted { get; init; }
}

/// <summary>
/// The Waystone regex builder (Dillon 12-18 15:21 UTC): "And then another function I want to build into the regex I want the regex to show or like have a
/// waystone builder. So like we have an internal regex here where I can like build a regex for like a search bar, and you just set like how much item rarity,
/// how much efficiency, all of these, or effectiveness, or whatever it's called. Like you set all of those, and then it just gives you a regex you can copy and
/// paste. Like I want magic rarity, all of that."
/// Each number line of a Waystone ("Item Rarity: +45% (augmented)", "Monster Rarity: +67%", "Monster Effectiveness: +29%", "Pack Size: +7%", "Waystone Drop
/// Chance: +85%") is found by a few letters that line alone has, then its number before the "%"; every term stands in its own quotes, side by side, and the
/// game's search keeps a Waystone only when every term finds it.
/// SOURCE: the anchors ("m rar", "r rar", "r ef", "k s", "p c", "y: ", "corr") and the "at least" number patterns are poe2.re's (github.com/veiset/poe2.re:
/// src/pages/waystone/WaystoneResult.ts and src/lib/GenerateNumberRegex.ts, read 12-18); the 250-character limit is the one that site warns of.
/// CLAUDE'S READING (not his words): "efficiency" is Monster Effectiveness; "magic rarity" is read both ways and both are here - Monster Rarity's number (his
/// three numbers of 08:09: "monster rarity, item rarity, and effectiveness") and the Waystone's own rarity, Magic among Normal, Magic and Rare.
/// CLAUDE-CHOICE(waystone-regex-terms): the five number lines, the tier, the Waystone's rarity and corrupted or not; Revives and the modifiers to avoid are
/// left out | IMPLIES: a regex against a modifier is typed by hand on a card.
/// CLAUDE-CHOICE(waystone-regex-tier): the tier is found on the name line ("Waystone (Tier 15)") as "tier 15)", so tier 1 never finds tier 15 | IMPLIES: a
/// tier limit adds a term of about 20 characters.
/// </summary>
public static class WaystoneRegex
{
    /// <summary>The longest text the game's search box takes.</summary>
    public const int GameLimit = 250;

    /// <summary>The regex for these wants; empty when nothing is set.</summary>
    public static string Of(WaystoneRegexWants w)
    {
        var terms = new List<string>();
        if (Rarity(w) is { } rarity) terms.Add(rarity);
        if (Tier(w.TierFrom, w.TierTo) is { } tier) terms.Add(tier);
        Add(terms, "m rar", w.ItemRarity);
        Add(terms, "r rar", w.MonsterRarity);
        Add(terms, "r ef", w.Effectiveness);
        Add(terms, "k s", w.PackSize);
        Add(terms, "p c", w.DropChance);
        if (w.Corrupted is { } c) terms.Add(c ? "corr" : "!corr");
        return string.Join(' ', terms);
    }

    /// <summary>
    /// The regex for a Buy maps Waystone search (round 103). Dillon 12-22 00:01 UTC, of the Waystone page: "can we also provide a regex? Like just, I don't
    /// know, if you can just fill it in my copy, like in my clipboard sort of thing, so that I can paste it in and see if any other maps that are in there
    /// match it. So like that's when I press travel to hide out from here."
    /// Its tier and up, its rarity, corrupted or not (room for another modifier asks not corrupted), and for each pool the greater of the total asked and
    /// the least the hits asked add (WaystonePools.LeastTotal): a regex finds a Waystone's numbers, not its modifiers.
    /// CLAUDE'S READING (not his words): "match it" is the search he travelled from, so the regex keeps the seller's other Waystones that meet it.
    /// CLAUDE-CHOICE(buy-regex-hits-as-least): asked hits become the least total those hits can add | IMPLIES: every Waystone with the hits asked is kept,
    /// and so is one with fewer hits whose numbers reach as high; "Total hits" (all four pools together) is not in the regex.
    /// </summary>
    public static WaystoneRegexWants ForBuy(WaystoneBuyAsk a)
    {
        int? Least(int i)
        {
            var total = i < a.Totals.Count ? a.Totals[i] : 0;
            var hits = i < a.Hits.Count ? a.Hits[i] : 0;
            var n = Math.Max(total, WaystonePools.LeastTotal(i, hits));
            return n > 0 ? n : null;
        }
        return new WaystoneRegexWants
        {
            TierFrom = a.Tier > 1 ? a.Tier : null,
            Magic = a.Rarity == "magic",
            Rare = a.Rarity == "rare",
            Corrupted = a.Corrupted switch { "true" => true, "false" => false, _ => null },
            MonsterRarity = Least(0),
            Effectiveness = Least(1),
            ItemRarity = Least(2),
            PackSize = Least(3),
        };
    }

    static void Add(List<string> terms, string anchor, int? least)
    {
        if (least is { } n && AtLeast(n) is { Length: > 0 } number) terms.Add($"\"{anchor}.*{number}%\"");
    }

    /// <summary>
    /// A number of at least n as the characters before a "%": 40 is "([4-9].|\d..)" (40 to 99, or three digits), 45 "(4[5-9]|[5-9].|\d..)", 7 "([7-9]|\d..?)",
    /// 125 "(12[5-9]|1[3-9].|[2-9]..)". Empty for 0 or less (any number). Up to 999.
    /// </summary>
    public static string AtLeast(int n)
    {
        if (n <= 0) return "";
        if (n <= 9) return $"({Range(n, 9)}|\\d..?)";
        if (n <= 99)
        {
            var (d0, d1) = (n / 10, n % 10);
            var parts = new List<string> { d1 == 0 ? $"{Range(d0, 9)}." : $"{d0}{Range(d1, 9)}" };
            if (d1 != 0 && d0 < 9) parts.Add($"{Range(d0 + 1, 9)}.");
            parts.Add("\\d..");
            return "(" + string.Join('|', parts) + ")";
        }
        n = Math.Min(n, 999);
        var (a, b, c) = (n / 100, n / 10 % 10, n % 10);
        var three = new List<string> { c == 0 ? $"{a}{b}." : $"{a}{b}{Range(c, 9)}" };
        if (b < 9) three.Add($"{a}{Range(b + 1, 9)}.");
        if (a < 9) three.Add($"{Range(a + 1, 9)}..");
        return "(" + string.Join('|', three) + ")";
    }

    /// <summary>A digit range: "[4-9]", "9" alone, "[89]".</summary>
    static string Range(int from, int to) => from == to ? from.ToString(CultureInfo.InvariantCulture) : to == from + 1 ? $"[{from}{to}]" : $"[{from}-{to}]";

    /// <summary>The Waystone's own rarity, "y: m" for magic ones (the copied text's "Rarity: Magic"); null for any.</summary>
    static string? Rarity(WaystoneRegexWants w)
    {
        var letters = new List<char>();
        if (w.Normal) letters.Add('n');
        if (w.Magic) letters.Add('m');
        if (w.Rare) letters.Add('r');
        return letters.Count is 0 or 3 ? null : letters.Count == 1 ? $"\"y: {letters[0]}\"" : $"\"y: ({string.Join('|', letters)})\"";
    }

    /// <summary>"tier ([7-9]|1[0-6])\)": the tiers from and to on the name line; null when every tier is in.</summary>
    static string? Tier(int? from, int? to)
    {
        var (lo, hi) = (Math.Clamp(from ?? 1, 1, 16), Math.Clamp(to ?? 16, 1, 16));
        if (lo > hi) (lo, hi) = (hi, lo);
        if (lo == 1 && hi == 16) return null;
        var parts = new List<string>();
        if (lo <= 9) parts.Add(Range(lo, Math.Min(hi, 9)));
        if (hi >= 10) parts.Add("1" + Range(Math.Max(lo, 10) - 10, hi - 10));
        var inner = parts.Count == 1 ? parts[0] : "(" + string.Join('|', parts) + ")";
        return $"\"tier {inner}\\)\"";
    }

    /// <summary>A short name for a saved card: "Waystones: T15-16, magic, Item Rarity 40+, Monster Rarity 30+".</summary>
    public static string Title(WaystoneRegexWants w)
    {
        var words = new List<string>();
        if (w.TierFrom is not null || w.TierTo is not null)
        {
            var (lo, hi) = (Math.Clamp(w.TierFrom ?? 1, 1, 16), Math.Clamp(w.TierTo ?? 16, 1, 16));
            if (lo > hi) (lo, hi) = (hi, lo);
            if (lo != 1 || hi != 16) words.Add(lo == hi ? $"T{lo}" : $"T{lo}-{hi}");
        }
        var rarities = new[] { (w.Normal, "normal"), (w.Magic, "magic"), (w.Rare, "rare") }.Where(r => r.Item1).Select(r => r.Item2).ToList();
        if (rarities.Count is > 0 and < 3) words.Add(string.Join(" or ", rarities));
        void N(string name, int? v) { if (v is > 0) words.Add($"{name} {v}+"); }
        N("Item Rarity", w.ItemRarity);
        N("Monster Rarity", w.MonsterRarity);
        N("Effectiveness", w.Effectiveness);
        N("Pack Size", w.PackSize);
        N("Drop Chance", w.DropChance);
        if (w.Corrupted is { } c) words.Add(c ? "corrupted" : "not corrupted");
        return "Waystones: " + (words.Count == 0 ? "any" : string.Join(", ", words));
    }
}
