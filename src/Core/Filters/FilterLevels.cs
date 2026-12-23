namespace PoE2PriceTool.Filters;

/// <summary>
/// The border of gear in maps says its item level. Dillon 12-17 04:55 UTC: "I'd like to standardize like item level from like a visual perspective. Like, can we
/// give item level 82, 81, and 79 their own like border color, and then everything below that has the same border color? This is for the in maps. This kind of
/// goes across the board. You can just pick a color as long as it's different than the background. ... Don't make it dynamically different than the background."
/// CLAUDE-CHOICE(level-border-colours): orange, pink, green and grey, the same four on every label; each stands well clear of every label background NeverSink
/// gives gear | IMPLIES: the border says nothing else any more on gear in maps (NeverSink's red border on corrupted rares, teal on good bases).
/// CLAUDE-CHOICE(level-border-80): 80 counts as 79, and 83 and up as 82 | IMPLIES: "at least": the border says which modifiers can roll.
/// CLAUDE-CHOICE(level-border-gear): weapons, armour, rings, amulets, belts, flasks, charms and jewels, in white, magic and rare | IMPLIES: uniques keep their
/// own border (their item level opens nothing), and so does everything that is not gear.
/// </summary>
public sealed record LevelBorders
{
    public static readonly LevelBorders Off = new() { On = false };

    public bool On { get; init; } = true;
    public string At82 { get; init; } = "255 125 0 255";
    public string At81 { get; init; } = "255 80 200 255";
    public string At79 { get; init; } = "70 230 90 255";
    public string Below { get; init; } = "150 150 150 255";

    /// <summary>The line under which a magic or rare weapon or armour base he never set is hidden at unidentified tier 4 and 5 in maps (FilterLowBases, his
    /// 12-22 words); null: off. Kept here because every build and every check is handed these (the same saved "borders"); a plan saved before it gets the 65.
    /// Written even when null (round 111): loot-filter.json leaves nulls out, and a line left out comes back on at the next start, so "off" never stuck.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public int? LowerBasesBelow { get; init; } = FilterLowBases.Line;

    /// <summary>The weapon line (FilterLowBases.WeaponLine, round 111, his 12-23 words): a magic or rare weapon base under it, but wands, staves and sceptres, is
    /// hidden in maps at every tier, his own settings included; null: off, written as null so it stays off. A plan saved before it gets the 70.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public int? WeaponBasesBelow { get; init; } = FilterLowBases.WeaponLine;

    /// <summary>The steps from the best down: the item level one starts at, the one it ends at, its colour.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<(int? From, int? To, string Colour)> Steps => [(82, null, At82), (81, 81, At81), (79, 80, At79), (null, 78, Below)];

    public string Of(int itemLevel) => itemLevel >= 82 ? At82 : itemLevel >= 81 ? At81 : itemLevel >= 79 ? At79 : Below;

    /// <summary>The same with one colour changed: 82, 81, 79, or null for everything lower.</summary>
    public LevelBorders With(int? from, string colour) => from switch { 82 => this with { At82 = colour }, 81 => this with { At81 = colour }, 79 => this with { At79 = colour }, _ => this with { Below = colour } };

    public static bool Counts(FilterItem item, string? rarity) => item.ByRarity && rarity is "Normal" or "Magic" or "Rare";
    public bool Counts(FilterItem item, string? rarity, FilterPlace place) => On && place == FilterPlace.Maps && Counts(item, rarity);

    /// <summary>The label's border as the game shows it: the last line that sets one. So the four rules that give the colour by item level stand above the rules
    /// that decide a drop, and those that set a border of their own get a copy without it just before them, for gear in maps alone. NeverSink's own decorators
    /// work the same way (a rule with Continue, then rules that leave that line out). Nothing of the filter he started from is taken out.</summary>
    internal FilterFile Into(FilterFile made, FilterItems items)
    {
        if (!On) return made;
        var sim = new FilterSim(made);
        var reach = made.Rules.Where(r => r.On && !r.Hides && InMaps(r)).ToDictionary(r => r.Index, r => Of(sim, items, r));
        var gear = items.All.Where(i => i.ByRarity).Select(i => i.Class).Distinct().Order(StringComparer.Ordinal).ToList();
        var levels = new List<string>();
        foreach (var (from, to, colour) in Steps)
        {
            levels.Add($"Show # POE AIO: {(from == null ? $"below item level {to + 1}" : to == null ? $"item level {from} and up" : from == to ? $"item level {from}" : $"item level {from} and {to}")} $type->{FilterShelves.OwnType}->itemlevel $tier->{from?.ToString() ?? "below"}");
            levels.Add("\tAreaLevel >= 65");
            levels.Add("\tRarity Normal Magic Rare");
            levels.Add("\tClass == " + FilterBuilder.Quoted(gear));
            if (from is { } f) levels.Add($"\tItemLevel >= {f}");
            if (to is { } t) levels.Add($"\tItemLevel <= {t}");
            levels.Add("\tSetBorderColor " + colour);
            levels.Add("\tContinue");
            levels.Add("");
        }
        var heads = made.Rules.ToDictionary(r => r.FirstLine, r => r);
        var lines = new List<string>(made.Lines.Count + 2000);
        // The four stand before the first rule that decides gear, and again after every decorator that sets a border of its own.
        var due = true;
        foreach (var (line, i) in made.Lines.Select((l, i) => (l.TrimEnd('\r'), i)))
        {
            if (heads.TryGetValue(i, out var rule) && rule.On && reach.TryGetValue(rule.Index, out var of) && of.Rarities.Count > 0)
            {
                if (rule.Continues) due |= rule.Actions.ContainsKey("SetBorderColor");
                else
                {
                    if (due) lines.AddRange(levels);
                    due = false;
                    if (!rule.Actions.ContainsKey("SetBorderColor")) { lines.Add(line); continue; }
                    lines.Add(line + (line.Contains('#') ? " (its border by item level)" : " # its border by item level"));
                    foreach (var c in rule.Conditions)
                        if (!(of.OtherRarity && c.Key == "Rarity") && !(of.OtherClass && c.Key == "Class")) lines.Add("\t" + FilterBuilder.Written(c));
                    if (!OnlyMaps(rule)) lines.Add("\tAreaLevel >= 65");
                    if (of.OtherRarity) lines.Add("\tRarity " + string.Join(' ', FilterItem.AllRarities.Where(of.Rarities.Contains)));
                    if (of.OtherClass) lines.Add("\tClass == " + FilterBuilder.Quoted(of.Classes.Order(StringComparer.Ordinal)));
                    foreach (var (word, value) in rule.Actions) if (word != "SetBorderColor") lines.Add("\t" + (value.Length == 0 ? word : $"{word} {value}"));
                    lines.Add("");
                }
            }
            lines.Add(line);
        }
        if (due) lines.AddRange(["", .. levels]);
        return FilterFile.Parse(made.Name, string.Join(made.NewLine, lines));
    }

    /// <summary>What a rule can decide: the gear this is for, and whatever else it must go on deciding as before.</summary>
    internal sealed record Reach(HashSet<string> Rarities, HashSet<string> Classes, bool OtherRarity, bool OtherClass);

    /// <summary>Worked out once per rule and kept with the items: a change of his adds a rule or two, the filter's own hundreds stay the same.</summary>
    static Reach Of(FilterSim sim, FilterItems items, FilterRule r) =>
        items.Reached.GetOrAdd(string.Join('\n', r.Conditions.Where(c => !FilterSim.Moves(c.Key)).Select(FilterBuilder.Written)), _ =>
        {
            var (rarities, classes, otherRarity, otherClass) = (new HashSet<string>(), new HashSet<string>(), false, false);
            foreach (var item in items.All)
                foreach (var rarity in FilterDrops.Rarities(item))
                    if (sim.Fits(r, item, rarity))
                        if (Counts(item, rarity)) { rarities.Add(rarity!); classes.Add(item.Class); }
                        else if (item.ByRarity) otherRarity = true;
                        else otherClass = true;
            return new Reach(rarities, classes, otherRarity, otherClass);
        });

    static bool InMaps(FilterRule r) => Areas(r, 65, 100);
    static bool OnlyMaps(FilterRule r) => !Areas(r, 1, 64);
    /// <summary>The rule can decide a drop somewhere in these area levels.</summary>
    internal static bool Areas(FilterRule r, int from, int to)
    {
        var limits = r.Conditions.Where(c => c.Key == "AreaLevel").ToList();
        return limits.Count == 0 || Enumerable.Range(from, to - from + 1).Any(a => limits.All(c => FilterSim.Compare(a, c.Op, c.Number)));
    }
}
