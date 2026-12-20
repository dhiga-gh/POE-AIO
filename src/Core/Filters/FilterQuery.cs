namespace PoE2PriceTool.Filters;

/// <summary>
/// Which items he means (Dillon 12-17 03:07 UTC: "So like all sword, two-ended swords, like with a required level of 72 or higher, for example"): each part
/// narrows the list, a part left out asks nothing.
/// </summary>
public sealed record FilterQuery
{
    /// <summary>Item classes or kinds in words: "two-handed swords", "boots", "essences", "shields"; several split by commas.</summary>
    public string? What { get; init; }
    /// <summary>Words in the item's name.</summary>
    public string? Name { get; init; }
    /// <summary>Items by name, exactly or nearly.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];
    public int? LevelFrom { get; init; }
    public int? LevelTo { get; init; }
    /// <summary>"armour", "evasion", "energy shield", or two of them joined by "+": a piece with those defences and no other.</summary>
    public string? Defence { get; init; }
    /// <summary>Worth at least / at most this much, in exalts.</summary>
    public double? PriceFrom { get; init; }
    public double? PriceTo { get; init; }

    public bool Empty => string.IsNullOrEmpty(What) && string.IsNullOrEmpty(Name) && Names.Count == 0 && LevelFrom == null && LevelTo == null && string.IsNullOrEmpty(Defence)
        && PriceFrom == null && PriceTo == null;
}

/// <summary>What a query found, and what of it could not be answered: a word the app knows no class for, a name no item has, items without a price.</summary>
public sealed record FilterFound(IReadOnlyList<FilterItem> Items, IReadOnlyList<string> NotKnown, IReadOnlyList<string> NoPrice);

public static class FilterFinder
{
    /// <summary>Words for more than one class, or that the game's class names do not hold.</summary>
    static readonly Dictionary<string, string[]> Groups = new(StringComparer.Ordinal)
    {
        ["shield"] = ["Tower Shields", "Targes", "Crest Shields", "Bucklers"],
        ["focus"] = ["Foci"], ["foci"] = ["Foci"], ["chest"] = ["Body Armours"], ["body armour"] = ["Body Armours"], ["chest armour"] = ["Body Armours"],
        ["body armor"] = ["Body Armours"], ["robe"] = ["Body Armours"], ["helm"] = ["Helmets"], ["staff"] = ["Staves"], ["stave"] = ["Staves"],
        ["quarterstaff"] = ["Quarterstaves"], ["quarterstave"] = ["Quarterstaves"], ["tablet"] = ["Tablet"], ["map"] = ["Waystones"],
        ["flask"] = ["Life Flasks", "Mana Flasks"],
        ["two hand weapon"] = ["Two Hand Swords", "Two Hand Maces", "Bows", "Crossbows", "Quarterstaves", "Staves", "Talismans"],
        ["one hand weapon"] = ["One Hand Swords", "One Hand Maces", "Daggers", "Spears", "Wands", "Sceptres", "Traps"],
        ["martial weapon"] = ["One Hand Swords", "Two Hand Swords", "One Hand Maces", "Two Hand Maces", "Daggers", "Spears", "Bows", "Crossbows", "Quarterstaves", "Talismans"],
        ["caster weapon"] = ["Wands", "Sceptres", "Staves"],
    };

    static readonly Dictionary<string, FilterKind> Kinds = new(StringComparer.Ordinal)
    {
        ["currency"] = FilterKind.Currency, ["currencie"] = FilterKind.Currency, ["orb"] = FilterKind.Currency, ["essence"] = FilterKind.Essences,
        ["catalyst"] = FilterKind.Catalysts, ["emotion"] = FilterKind.Catalysts, ["catalysts and emotion"] = FilterKind.Catalysts,
        ["distilled emotion"] = FilterKind.Catalysts, ["omen"] = FilterKind.Omens, ["rune"] = FilterKind.Runes, ["soul core"] = FilterKind.Runes,
        ["runes and soul core"] = FilterKind.Runes, ["augment"] = FilterKind.Runes, ["uncut gem"] = FilterKind.UncutGems, ["lineage gem"] = FilterKind.LineageGems,
        ["lineage support"] = FilterKind.LineageGems, ["waystones and tablet"] = FilterKind.Waystones, ["key"] = FilterKind.Keys, ["fragment"] = FilterKind.Keys,
        ["keys and fragment"] = FilterKind.Keys, ["flasks and charm"] = FilterKind.Flasks, ["jewel"] = FilterKind.Jewels, ["weapon"] = FilterKind.Weapons,
        ["armour"] = FilterKind.Armour, ["armor"] = FilterKind.Armour, ["jewellery"] = FilterKind.Jewellery, ["jewelry"] = FilterKind.Jewellery,
        ["rings, amulets, belt"] = FilterKind.Jewellery, ["unique"] = FilterKind.Uniques,
    };

    /// <summary>One form for a class's words: "Two-Handed Swords" and "two hand sword" are both "two hand sword".</summary>
    static string Plain(string s)
    {
        var words = s.ToLowerInvariant().Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w switch { "handed" or "hander" or "handers" or "ended" => "hand", "2h" => "two hand", "1h" => "one hand", _ => w }).ToList();
        if (words.Count > 0 && words[^1] is { Length: > 2 } last && last.EndsWith('s') && !last.EndsWith("ss", StringComparison.Ordinal)) words[^1] = last[..^1];
        return string.Join(' ', words);
    }

    /// <summary>The items a word for a class or a kind means, or null when the app knows none.</summary>
    static IEnumerable<FilterItem>? OfWord(FilterItems items, string word)
    {
        var w = Plain(word);
        if (w.Length == 0) return null;
        if (w.EndsWith(" base", StringComparison.Ordinal)) w = w[..^5];
        if (Groups.TryGetValue(w, out var classes)) return items.All.Where(i => classes.Contains(i.Class));
        if (Kinds.TryGetValue(w, out var kind)) return items.Of(kind);
        var all = items.All.Select(i => i.Class).Distinct().ToList();
        var fit = all.Where(c => Plain(c) == w).ToList();
        if (fit.Count == 0) fit = all.Where(c => $" {Plain(c)} ".Contains($" {w} ", StringComparison.Ordinal)).ToList();
        return fit.Count == 0 ? null : items.All.Where(i => fit.Contains(i.Class));
    }

    static string Loose(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>An item by its name as he or a listing says it: exactly, then in any case, a unique's name for its base, then the only one holding the words.</summary>
    public static FilterItem? ByName(FilterItems items, string name)
    {
        name = name.Trim();
        if (items.ByName.TryGetValue(name, out var exact)) return exact;
        if (items.All.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } same) return same;
        var ofUnique = items.Uniques.FirstOrDefault(u => u.Value.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))).Key;
        if (ofUnique != null) return items.ByName.GetValueOrDefault(ofUnique);
        var l = Loose(name);
        if (l.Length < 3) return null;
        if (items.All.FirstOrDefault(i => Loose(i.Name) == l || Loose(i.Name) + "s" == l) is { } loose) return loose;
        var holding = items.All.Where(i => Loose(i.Name).Contains(l, StringComparison.Ordinal)).Take(2).ToList();
        return holding.Count == 1 ? holding[0] : null;
    }

    public static FilterFound Find(FilterItems items, FilterQuery q, Func<FilterItem, double?>? price = null)
    {
        var unknown = new List<string>();
        var noPrice = new List<string>();
        IEnumerable<FilterItem> list = items.All;
        if (q.What is { Length: > 0 } what)
        {
            var any = new List<FilterItem>();
            foreach (var word in what.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (OfWord(items, word) is { } of) any.AddRange(of); else unknown.Add(word);
            list = any.Distinct();
        }
        if (q.Names.Count > 0)
        {
            var named = new List<FilterItem>();
            foreach (var n in q.Names) if (ByName(items, n) is { } i) named.Add(i); else unknown.Add(n);
            list = q.What is { Length: > 0 } ? list.Intersect(named) : named.Distinct();
        }
        if (q.Name is { Length: > 0 } text)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            list = list.Where(i => words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || i.Class.Contains(w, StringComparison.OrdinalIgnoreCase)
                || items.Uniques.GetValueOrDefault(i.Name)?.Any(u => u.Contains(w, StringComparison.OrdinalIgnoreCase)) == true));
        }
        if (q.LevelFrom is { } from) list = list.Where(i => i.ByRarity && i.DropLevel >= from);
        if (q.LevelTo is { } to) list = list.Where(i => i.ByRarity && i.DropLevel <= to);
        if (q.Defence is { Length: > 0 } defence)
        {
            var d = defence.ToLowerInvariant();
            bool ar = d.Contains("armour") || d.Contains("armor"), ev = d.Contains("evasion"), es = d.Contains("energy");
            list = list.Where(i => i.Kind == FilterKind.Armour && i.Armour > 0 == ar && i.Evasion > 0 == ev && i.EnergyShield > 0 == es);
        }
        if (q.PriceFrom != null || q.PriceTo != null)
        {
            var priced = new List<FilterItem>();
            foreach (var i in list)
                if (price?.Invoke(i) is not { } ex) noPrice.Add(i.Name);
                else if ((q.PriceFrom is not { } a || ex >= a) && (q.PriceTo is not { } b || ex <= b)) priced.Add(i);
            list = priced;
        }
        return new FilterFound(list.OrderByDescending(i => i.ByRarity ? i.DropLevel : 0).ToList(), unknown, noPrice);
    }
}
