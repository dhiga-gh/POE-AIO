namespace PoE2PriceTool.Filters;

/// <summary>
/// How loud a drop is, from loudest to not shown. NeverSink's tier letters in plain words: s, a, b, c, d, e, hidden, and "restex", what no rule names yet.
/// CLAUDE-CHOICE(shelf-names): drawn for him 12-17 (design/mockups/62_filter_1) as Jackpot, Great, Good, Fine, Hidden and New; Small (d) and Quiet (e)
/// stand between Fine and Hidden in the filters that show those tiers | IMPLIES: two filters differ in which shelves are in use, never in a shelf's name.
/// </summary>
/// <remarks>
/// AsIs is no shelf of its own: shown, with the look the filter already gives it (gear, where the tiers decide and not the shelf).
/// Round 139, Dillon 12-29 21:01 UTC: "Can we introduce a tier for the loop filter that's above? The highest currency tier? Like jackpot's great, but we kind of
/// need one above it, because really a couple of these should make more noise than a div. Honestly, if there's a way in the currency screen to like or just like
/// on any of the screens to add another tier to it, like any of the loot ones. We don't do it for the gear ones, but that'd be great. I kind of want to add a
/// couple different tiers." Grand, Mythic and Mirror stand above Jackpot, loudest first, so the order of the values is still the order of loudness (a value
/// less than another is louder).
/// CLAUDE-CHOICE(louder-brackets): three louder brackets, named Grand, Mythic and Mirror, added one at a time on a page of loot or uniques (Grand first, just
/// above Jackpot), never on a page of gear | IMPLIES: a fourth needs another value here; a name of his own for one needs a rename this round does not have.
/// </remarks>
public enum FilterShelf { Mirror, Mythic, Grand, Jackpot, Great, Good, Fine, Small, Quiet, Hidden, New, AsIs }

/// <summary>A shelf of a drop, and the look a shelf gives, both read from the filter file itself: his colours and his sounds stay his.</summary>
public static class FilterShelves
{
    /// <summary>Those he can put an item on, on every page; the louder ones (Louder) are his to add on a page of loot.</summary>
    public static readonly FilterShelf[] Choices = [FilterShelf.Jackpot, FilterShelf.Great, FilterShelf.Good, FilterShelf.Fine, FilterShelf.Small, FilterShelf.Quiet, FilterShelf.Hidden];

    /// <summary>The louder brackets above Jackpot, in the order they are added: Grand first, then Mythic, then Mirror at the top.</summary>
    public static readonly FilterShelf[] Louder = [FilterShelf.Grand, FilterShelf.Mythic, FilterShelf.Mirror];

    /// <summary>Every bracket an item can lie in, the louder ones first.</summary>
    public static readonly FilterShelf[] All = [FilterShelf.Mirror, FilterShelf.Mythic, FilterShelf.Grand, .. Choices];

    /// <summary>One of the brackets above Jackpot.</summary>
    public static bool IsLouder(FilterShelf shelf) => shelf < FilterShelf.Jackpot;

    static readonly string[] Letters = ["s", "a", "b", "c", "d", "e"];

    /// <summary>The tag the app's own rules carry, so a saved filter read back says which shelf each is.</summary>
    public const string OwnType = "poe-aio";

    /// <summary>
    /// The shelf a drop is on. A rule with a tier letter is that letter's; any other by its loudness: the biggest map icon with a red beam is Great, the
    /// biggest otherwise Good, a smaller one with a sound Fine, a beam alone Small, a plain label Quiet.
    /// CLAUDE-CHOICE(shelf-by-loudness): for gear, gems and Waystones, whose rules have no letters | IMPLIES: it only names what is there; nothing in the file
    /// changes from it.
    /// </summary>
    public static FilterShelf Of(FilterLook look) => !look.Shown ? FilterShelf.Hidden : look.By is { } r ? Of(r) : FilterShelf.New;

    /// <summary>The shelf a rule is, by its own lines: what the decorators above it add does not move it.</summary>
    public static FilterShelf Of(FilterRule r)
    {
        if (r.Hides) return FilterShelf.Hidden;
        if (r.Tier == "restex") return FilterShelf.New;
        if ((r.Type == OwnType || r.Type == FilterExceptionalLooks.OwnType) && Enum.TryParse<FilterShelf>(r.Tier, true, out var own)) return own;
        if (Array.IndexOf(Letters, r.Tier) is >= 0 and var at) return (FilterShelf)(at + (int)FilterShelf.Jackpot);
        var look = FilterLook.Of(r);
        if (look.Sound is { } s && s.StartsWith("6 ", StringComparison.Ordinal)) return FilterShelf.Jackpot;
        var icon = look.Icon is { } i && i[0] != '-' ? i[0] - '0' : 9;
        var beam = look.Effect is { } e && e != "None";
        return icon == 0 ? look.Effect?.StartsWith("Red", StringComparison.Ordinal) == true ? FilterShelf.Great : FilterShelf.Good
            : look.Sound != null && icon <= 2 ? FilterShelf.Fine : beam || icon <= 2 || look.Sound != null ? FilterShelf.Small : FilterShelf.Quiet;
    }

    /// <summary>The rules of NeverSink's whose look a shelf takes, per kind, in the shelves' order from Jackpot to Quiet; "" is the plain label.</summary>
    static string[] Models(FilterKind kind, string? rarity) => kind switch
    {
        FilterKind.Essences => Tier("currency->essence"),
        FilterKind.Catalysts => Tier("currency->catalysts"),
        FilterKind.Omens => Tier("currency->omen"),
        FilterKind.Runes => Tier("sockets->general"),
        FilterKind.Keys => Tier("fragments->generic"),
        FilterKind.LineageGems => Tier("gems->lineage"),
        _ when rarity == "Unique" => ["uniques/t1", "uniques/t2", "uniques/multispecialhigh", "uniques/t3", "uniques/hideable", ""],
        // CLAUDE-CHOICE(gear-shelf-looks): a piece of gear takes NeverSink's own gear looks (the red craft base, the green tier-5 piece, the yellow craft base)
        // rather than currency's white and orange labels, so it reads as gear on the ground | IMPLIES: his rarity colours stay where a look sets no text colour.
        FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Jewels or FilterKind.Flasks =>
            ["chancing/chances", "endgame->normalcraft->economy/group1t1", "ut->rare/gear5a", "endgame->normalcraft->economy/group1t2", "endgame->jewellery/jt1", ""],
        _ => Tier("currency"),
    };

    static string[] Tier(string type) => Letters.Select(l => $"{type}/{l}").ToArray();

    /// <summary>NeverSink's default looks (12-17's files), for a filter that has none of these rules.</summary>
    static readonly Dictionary<string, string>[] Plain =
    [
        Look("255 0 0 255", "255 0 0 255", "255 255 255 255", "Red", "0 Red Star", "6 300"),
        Look("255 255 255 255", "255 255 255 255", "245 105 90 255", "Red", "0 Red Circle", "1 300"),
        Look("0 0 0 255", "0 0 0 255", "245 105 90 255", "Yellow", "1 Yellow Circle", "2 300"),
        Look("0 0 0 255", "0 0 0 255", "245 139 87 255", "White", "1 Yellow Circle", "2 300"),
        Look("0 0 0 255", "0 0 0 255", "240 180 100 255", "White", "2 White Circle", null),
        [],
    ];

    static Dictionary<string, string> Look(string text, string border, string back, string effect, string icon, string? sound)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SetTextColor"] = text, ["SetBorderColor"] = border, ["SetBackgroundColor"] = back, ["PlayEffect"] = effect, ["MinimapIcon"] = icon,
        };
        if (sound != null) d["PlayAlertSound"] = sound;
        return d;
    }

    /// <summary>What a shelf puts on the label of an item of this kind, as actions of a rule. Hidden has none.</summary>
    public static IReadOnlyDictionary<string, string> Actions(FilterFile file, FilterKind kind, string? rarity, FilterShelf shelf)
    {
        if (shelf is FilterShelf.Hidden or FilterShelf.New or FilterShelf.AsIs) return new Dictionary<string, string>();
        if (IsLouder(shelf)) return LouderLook(Actions(file, kind, rarity, FilterShelf.Jackpot), shelf);
        var at = (int)shelf - (int)FilterShelf.Jackpot;
        var model = Models(kind, rarity)[at];
        if (model.Length == 0) return new Dictionary<string, string>();
        var rule = Find(file, model) ?? (kind is FilterKind.Currency || rarity != null ? null : Find(file, $"currency/{Letters[at]}"));
        return rule == null ? Plain[at] : Of(rule.Actions);
    }

    /// <summary>
    /// A louder bracket's look: Jackpot's as the filter has it (its size and the rest), in colours, a beam, a map icon and a sound of its own, at the biggest
    /// size the game draws.
    /// CLAUDE-CHOICE(louder-looks): Grand white on red with a red beam, a big red diamond and FilterBlade's "6 - Very valuable" (a file the app has, put beside
    /// the filter at a save); Mythic white on purple, a purple beam and star, the game's voice "Orb of immense power"; Mirror dark on pale blue, a cyan beam
    /// and star, the game's voice "Mirror of Kalandra"; all at loudness 300 and size 45 | IMPLIES: each is changed on the page as every bracket is; nobody has
    /// heard the game's voices in his game yet.
    /// </summary>
    static Dictionary<string, string> LouderLook(IReadOnlyDictionary<string, string> jackpot, FilterShelf shelf)
    {
        var (text, border, back, beam, icon, sound) = shelf switch
        {
            FilterShelf.Grand => ("255 255 255 255", "255 255 255 255", "200 0 0 255", "Red", "0 Red Diamond", FilterStyles.Sound(null, "6veryvaluable.mp3", 300)),
            FilterShelf.Mythic => ("255 255 255 255", "255 210 255 255", "130 0 200 255", "Purple", "0 Purple Star", FilterStyles.Sound(21, null, 300)),
            _ => ("20 20 50 255", "255 255 255 255", "150 225 255 255", "Cyan", "0 Cyan Star", FilterStyles.Sound(26, null, 300)),
        };
        var a = new Dictionary<string, string>(jackpot, StringComparer.Ordinal)
        {
            ["SetTextColor"] = text, ["SetBorderColor"] = border, ["SetBackgroundColor"] = back, ["PlayEffect"] = beam, ["MinimapIcon"] = icon, ["SetFontSize"] = "45",
        };
        foreach (var (word, value) in sound) if (value == null) a.Remove(word); else a[word] = value;
        return a;
    }

    /// <summary>A rule's lines as another rule may take them over.</summary>
    internal static Dictionary<string, string> Of(IReadOnlyDictionary<string, string> actions) =>
        actions.Where(a => a.Key is not ("Continue" or "DisableDropSound")).ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);

    static FilterRule? Find(FilterFile file, string tag) => tag.Split('/') is { Length: 2 } p && file.Tagged(p[0], p[1]) is { } r && r.Actions.Keys.Any(k => k.StartsWith("Set", StringComparison.Ordinal)) ? r : null;

    public static FilterLook LookOf(FilterFile file, FilterKind kind, string? rarity, FilterShelf shelf, FilterStyles? styles = null) =>
        FilterLook.From(styles?.Over(Actions(file, kind, rarity, shelf), kind, rarity, shelf) ?? Actions(file, kind, rarity, shelf), shelf != FilterShelf.Hidden, null);

    /// <summary>A shelf's sound and beam in a few words ("loud sound, red beam").</summary>
    public static string Words(FilterLook look)
    {
        if (!look.Shown) return "nothing on the ground";
        var sound = look.Sound switch
        {
            null => null,
            var s => FilterStyles.ReadSound(s) is var (n, file, _) && file != null ? FilterSounds.NameOf(file) : n is { } at ? FilterStyles.SoundName(at) : "a sound",
        };
        var beam = look.Effect is null or "None" ? null : look.Effect.Split(' ') is { Length: > 1 } e ? $"{e[0].ToLowerInvariant()} flash" : look.Effect.ToLowerInvariant() + " beam";
        return (sound, beam) switch { (null, null) => "label only", (null, _) => beam!, (_, null) => sound!, _ => $"{sound}, {beam}" };
    }
}
