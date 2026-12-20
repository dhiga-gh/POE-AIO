namespace PoE2PriceTool.Filters;

/// <summary>One item as it falls: the base and what a filter can see of it.</summary>
public sealed record FilterDrop(FilterItem Item, string? Rarity = null)
{
    public int AreaLevel { get; init; } = 79;
    public int ItemLevel { get; init; } = 79;
    /// <summary>The unidentified tier a magic or rare piece of gear falls with (1 to 5); null for anything else.</summary>
    public int? Tier { get; init; }
    public int Quality { get; init; }
    public int Sockets { get; init; }
    public int Stack { get; init; } = 1;
    public bool Identified { get; init; }
    public bool Corrupted { get; init; }
}

/// <summary>What a drop shows: the label, its sound, beam and map icon, and the rule that decided it.</summary>
public sealed class FilterLook
{
    public bool Shown { get; init; } = true;
    public string? Text { get; init; }
    public string? Border { get; init; }
    public string? Back { get; init; }
    public int? Font { get; init; }
    public string? Sound { get; init; }
    public string? Effect { get; init; }
    public string? Icon { get; init; }
    /// <summary>The rule that decided it; null when no rule matched (the game then shows the plain label).</summary>
    public FilterRule? By { get; init; }

    /// <summary>The same to the eye and ear: shown or not, the colours, the size, the sound, the beam and the icon.</summary>
    public bool SameAs(FilterLook o) => Shown == o.Shown && (!Shown || Same(Text, o.Text) && Same(Border, o.Border) && Same(Back, o.Back) && Font == o.Font
        && Sound == o.Sound && Same(Effect, o.Effect) && Same(Icon, o.Icon));

    /// <summary>The same label with another border.</summary>
    public FilterLook WithBorder(string colour) => new() { Shown = Shown, Text = Text, Border = colour, Back = Back, Font = Font, Sound = Sound, Effect = Effect, Icon = Icon, By = By };
    internal bool BorderIs(string colour) => Same(Border, colour);
    internal bool BackIs(string colour) => Same(Back, colour);

    static bool Same(string? a, string? b) => Norm(a) == Norm(b);
    /// <summary>"255 0 0" is "255 0 0 255"; no effect is none.</summary>
    static string? Norm(string? s) => s == null || s == "None" || s.StartsWith("-1", StringComparison.Ordinal) ? null
        : s.Split(' ') is { Length: 3 } c && c.All(x => int.TryParse(x, out _)) ? s + " 255" : s;

    internal static FilterLook From(IReadOnlyDictionary<string, string> a, bool shown, FilterRule? by) => new()
    {
        Shown = shown, By = by,
        Text = a.GetValueOrDefault("SetTextColor"), Border = a.GetValueOrDefault("SetBorderColor"), Back = a.GetValueOrDefault("SetBackgroundColor"),
        Font = int.TryParse(a.GetValueOrDefault("SetFontSize"), out var f) ? f : null,
        Sound = a.GetValueOrDefault("CustomAlertSound") ?? a.GetValueOrDefault("CustomAlertSoundOptional") ?? a.GetValueOrDefault("PlayAlertSound"),
        Effect = a.GetValueOrDefault("PlayEffect"), Icon = a.GetValueOrDefault("MinimapIcon"),
    };

    /// <summary>A rule's own look, whether or not it is switched on.</summary>
    public static FilterLook Of(FilterRule r) => From(r.Actions, !r.Hides, r);
}

/// <summary>
/// The game's filter, played: the first rule that fits a drop decides it, a rule with Continue styles it and the next ones still count. Dillon 12-17 03:03 UTC:
/// "if I'm trying to figure out where things show up and where things don't show up, there's no way for me to do that. Of like, oh, is this built right?"
/// The item's fixed sides (name, class, rarity, size, defences, gem and Waystone level) are matched once and kept, so a whole file is dropped through in a
/// second or two.
/// </summary>
public sealed class FilterSim(FilterFile file)
{
    static readonly string[] Rarities = ["Normal", "Magic", "Rare", "Unique"];
    /// <summary>The conditions that change from one drop of an item to the next.</summary>
    static readonly HashSet<string> Moving = new(StringComparer.Ordinal)
    {
        "AreaLevel", "ItemLevel", "Quality", "Sockets", "StackSize", "Corrupted", "TwiceCorrupted", "Mirrored", "Identified", "HasExplicitMod", "AnyEnchantment",
        "UnidentifiedItemTier", "AlwaysShow", "IsVaalUnique", "HasVaalUniqueMod",
    };

    readonly Dictionary<(FilterItem, string?), (FilterRule Rule, FilterCondition[] Left)[]> _fits = [];
    readonly FilterRule[] _on = file.Rules.Where(r => r.On).ToArray();
    /// <summary>Words the app does not know, so a rule holding one is taken as not matching; the check names them.</summary>
    public HashSet<string> Unknown { get; } = new(StringComparer.Ordinal);

    public FilterFile File { get; } = file;

    /// <summary>What a drop shows. styled: the lines a deciding rule has once his bracket looks are on it (the check's "as it should be").</summary>
    public FilterLook Show(FilterDrop d, Func<FilterRule, IReadOnlyDictionary<string, string>>? styled = null)
    {
        Dictionary<string, string>? a = null;
        foreach (var (rule, left) in Fitting(d.Item, d.Rarity))
        {
            var fits = true;
            foreach (var c in left) if (!Moves(c, d)) { fits = false; break; }
            if (!fits) continue;
            if (!rule.Continues && a == null && styled == null) return FilterLook.Of(rule);
            a ??= new(StringComparer.Ordinal);
            foreach (var (k, v) in rule.Continues || styled == null ? rule.Actions : styled(rule)) a[k] = v;
            if (!rule.Continues) return FilterLook.From(a, !rule.Hides, rule);
        }
        return FilterLook.From(a ?? [], true, null);
    }

    (FilterRule Rule, FilterCondition[] Left)[] Fitting(FilterItem item, string? rarity)
    {
        if (_fits.TryGetValue((item, rarity), out var kept)) return kept;
        var list = new List<(FilterRule, FilterCondition[])>();
        foreach (var r in _on)
            if (Fits(r, item, rarity))
                list.Add((r, r.Conditions.Where(c => Moving.Contains(c.Key)).ToArray()));
        return _fits[(item, rarity)] = list.ToArray();
    }

    /// <summary>The rule can decide this item in some state of it.</summary>
    internal bool Fits(FilterRule r, FilterItem item, string? rarity) => r.Conditions.All(c => Moving.Contains(c.Key) || Fixed(c, item, rarity));
    internal static bool Moves(string word) => Moving.Contains(word);

    /// <summary>Every line a drop's label gets: what the rules with Continue before its deciding rule add, then that rule's own; empty when none decides it.</summary>
    internal Dictionary<string, string> LinesOf(FilterDrop d)
    {
        var a = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rule, left) in Fitting(d.Item, d.Rarity))
        {
            var fits = true;
            foreach (var c in left) if (!Moves(c, d)) { fits = false; break; }
            if (!fits) continue;
            foreach (var (k, v) in rule.Actions) if (k != "Continue") a[k] = v;
            if (!rule.Continues) return a;
        }
        return a;
    }

    /// <summary>Does the rule take this drop, whatever stands above it?</summary>
    internal bool Takes(FilterRule r, FilterDrop d) => Fits(r, d.Item, d.Rarity) && r.Conditions.All(c => !Moving.Contains(c.Key) || Moves(c, d));

    /// <summary>The rules that can decide an item at all, in order - those with Continue too.</summary>
    public IEnumerable<FilterRule> RulesOf(FilterItem item, string? rarity) => Fitting(item, rarity).Select(f => f.Rule);

    bool Fixed(FilterCondition c, FilterItem i, string? rarity)
    {
        switch (c.Key)
        {
            case "BaseType": return Named(c, i.Name);
            case "Class": return Named(c, i.Class);
            case "Rarity":
                var at = Array.IndexOf(Rarities, rarity);
                if (at < 0) return false;
                return c.Op is "" or "=" or "==" ? c.Values.Contains(rarity) : Compare(at, c.Op, Array.IndexOf(Rarities, c.Values.FirstOrDefault()));
            case "DropLevel": return Compare(i.DropLevel, c.Op, c.Number);
            case "Width": return Compare(i.Width, c.Op, c.Number);
            case "Height": return Compare(i.Height, c.Op, c.Number);
            case "BaseArmour": return Compare(i.Armour, c.Op, c.Number);
            case "BaseEvasion": return Compare(i.Evasion, c.Op, c.Number);
            case "BaseEnergyShield": return Compare(i.EnergyShield, c.Op, c.Number);
            case "GemLevel": return i.GemLevel is { } g && Compare(g, c.Op, c.Number);
            case "WaystoneTier": return i.WaystoneTier is { } w && Compare(w, c.Op, c.Number);
            default: Unknown.Add(c.Key); return false;
        }
    }

    static bool Named(FilterCondition c, string name) => c.Op == "==" ? c.Set.Contains(name) : c.Values.Any(v => name.Contains(v, StringComparison.Ordinal));

    static bool Moves(FilterCondition c, FilterDrop d) => c.Key switch
    {
        "AreaLevel" => Compare(d.AreaLevel, c.Op, c.Number),
        "ItemLevel" => Compare(d.ItemLevel, c.Op, c.Number),
        "Quality" => Compare(d.Quality, c.Op, c.Number),
        "Sockets" => Compare(d.Sockets, c.Op, c.Number),
        "StackSize" => Compare(d.Stack, c.Op, c.Number),
        "UnidentifiedItemTier" => d.Tier is { } t && Compare(t, c.Op, c.Number),
        "Corrupted" => d.Corrupted == Yes(c),
        "Identified" => d.Identified == Yes(c),
        // An ordinary drop is none of these, and an unidentified one shows no modifiers.
        "HasExplicitMod" => false,
        _ => !Yes(c),
    };

    static bool Yes(FilterCondition c) => c.Values.Length == 0 || c.Values[0].Equals("True", StringComparison.OrdinalIgnoreCase);

    internal static bool Compare(double a, string op, double b) => op switch { ">=" => a >= b, "<=" => a <= b, ">" => a > b, "<" => a < b, "!" or "!=" => a != b, _ => a == b };
}
