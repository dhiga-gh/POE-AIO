namespace PoE2PriceTool.Filters;

/// <summary>
/// An exceptional piece looks like its base's bracket. Dillon 12-18 04:15 UTC: "items that are put in higher gear brackets should have different looking
/// exceptionals. Like a exceptional dueling wand should be worth more." His T141 = A (12-18, "looks good for T141 and T142"): a base in Jackpot, Great, Good,
/// Fine or Small gives its exceptional pieces that bracket's own look with the exceptional teal border; a base in Quiet or Hidden keeps the exceptional look
/// of the filter he started from. And 04:38: "sorry exceptional socket and exeptional quality are different and should be visibly different make
/// exceptioonal sockets red backgrounds".
/// The last pass over a finished filter, after the brackets that are off are hidden (BracketOff), so a base whose bracket is off counts as hidden. Each rule
/// that shows a plain piece of gear in a loud bracket gets copies, narrowed to those bases and that rarity, with "Sockets >= n" (the count FilterExceptional
/// says is one more than the class rolls) or "Quality >= 21", set just before the first rule that decides any exceptional piece - NeverSink's [[0300]]
/// Exceptional Items and the exotic bases above them. Each copy carries every line the plain piece's label gets - the rule's own and what the rules with
/// Continue before it add (NeverSink's decorators further down the file) - so the exceptional piece has its plain piece's look, whatever stands between.
/// Where an earlier rule hides or quiets some drops that the copied rule would take, or a decorator gives some of them another look, the copy is cut to the
/// item levels, tiers and places it decides. Nothing already in the file is taken out; NeverSink's own oversocket rules get the red background.
/// CLAUDE-CHOICE(exceptional-sockets-first): the socket copies stand before the quality ones | IMPLIES: a piece with both an extra socket and 21% quality
/// has the red background.
/// </summary>
public static class FilterExceptionalLooks
{
    /// <summary>The tag its rules carry in the file.</summary>
    public const string OwnType = FilterShelves.OwnType + "->exceptional";

    /// <summary>
    /// CLAUDE-CHOICE(exceptional-border-teal): NeverSink's exceptional teal, 0 240 190, as drawn for T141 | IMPLIES: in maps it takes the place of the border
    /// that says the item level, on exceptional pieces only.
    /// </summary>
    public const string Border = "0 240 190 255";

    /// <summary>
    /// CLAUDE-CHOICE(exceptional-sockets-red): 170 0 0, a strong red, well clear of NeverSink's dark red Great background (65 0 0), and dark enough that
    /// NeverSink's teal exceptional text still reads on it | IMPLIES: an exceptional piece by sockets reads as red on the ground whatever its bracket.
    /// </summary>
    public const string Red = "170 0 0 255";

    /// <summary>The brackets whose exceptional pieces take their look (T141 = A).</summary>
    public static readonly IReadOnlySet<FilterShelf> Loud = new HashSet<FilterShelf> { FilterShelf.Mirror, FilterShelf.Mythic, FilterShelf.Grand, FilterShelf.Jackpot, FilterShelf.Great, FilterShelf.Good, FilterShelf.Fine, FilterShelf.Small };

    static readonly string[] Rarities = ["Normal", "Magic", "Rare"];
    static readonly FilterPlace[] Places = [FilterPlace.Maps, FilterPlace.Campaign];

    /// <summary>Is a plain drop shown in a loud bracket?</summary>
    public static bool IsLoud(FilterLook plain) => plain.Shown && plain.By != null && Loud.Contains(FilterShelves.Of(plain));

    /// <summary>The gear whose exceptional pieces are looked at: every base that falls, white, magic and rare.</summary>
    public static IEnumerable<(FilterItem Item, string Rarity)> Gear(FilterItems items) =>
        items.All.Where(i => i.ByRarity && i.Drops).SelectMany(i => FilterDrops.Rarities(i).OfType<string>().Where(r => Rarities.Contains(r)).Select(r => (i, r)));

    /// <summary>The exceptional piece of a plain drop: by sockets (the count that is exceptional for its class) or, with null, by quality.</summary>
    public static FilterDrop Of(FilterDrop plain, int? sockets) => sockets is { } s ? plain with { Sockets = s } : plain with { Quality = FilterExceptional.Quality };

    /// <summary>The kinds of exceptional piece a base has: by sockets when its class rolls them, and by quality.</summary>
    public static IEnumerable<int?> Kinds(FilterItem item) => FilterExceptional.Sockets(item) is { } s ? [s, null] : [null];

    /// <summary>Is this one of NeverSink's rules for a piece with a socket more than its base rolls (oversockt2s2, chancingoversocket3, ...)?</summary>
    public static bool IsOversocket(FilterRule r) => r.On && !r.Hides && r.Type.Contains("exceptional", StringComparison.Ordinal)
        && r.Conditions.Any(c => c.Key == "Sockets" && c.Op is ">=" or ">");

    /// <summary>The text colour a label keeps on the red background: its own, or white where its own would not read on red.</summary>
    public static string TextOnRed(string? text, string rarity)
    {
        var own = text ?? rarity switch { "Magic" => "136 136 255 255", "Rare" => "255 255 119 255", _ => "200 200 200 255" };
        // CLAUDE-CHOICE(exceptional-red-text): a text colour under 4.5 to 1 against the red (WCAG's level for normal text) becomes white | IMPLIES: red, dark and
        // blue (magic) text turn white on an exceptional socket piece; white, yellow and teal text stay.
        return Contrast(own, Red) < 4.5 ? "255 255 255 255" : own;
    }

    static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static double Luminance(string colour)
    {
        var c = colour.Split(' ').Take(3).Select(v => int.TryParse(v, out var n) ? n / 255.0 : 0).Select(v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)).ToArray();
        return c.Length < 3 ? 0 : 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
    }

    /// <summary>Where a copy holds: item levels, tiers and places, each bound only where it cuts something off.</summary>
    readonly record struct Box(int? AreaFrom, int? AreaTo, int? LevelFrom, int? LevelTo, int? TierFrom, int? TierTo)
    {
        public bool Holds(FilterDrop d) => (AreaFrom is not { } af || d.AreaLevel >= af) && (AreaTo is not { } at || d.AreaLevel <= at)
            && (LevelFrom is not { } lf || d.ItemLevel >= lf) && (LevelTo is not { } lt || d.ItemLevel <= lt)
            && (TierFrom is not { } tf || d.Tier is { } t1 && t1 >= tf) && (TierTo is not { } tt || d.Tier is { } t2 && t2 <= tt);

        public string Lines => (AreaFrom is { } af ? $"AreaLevel >= {af}\n" : "") + (AreaTo is { } at ? $"AreaLevel <= {at}\n" : "")
            + (LevelFrom is { } lf ? $"ItemLevel >= {lf}\n" : "") + (LevelTo is { } lt ? $"ItemLevel <= {lt}\n" : "")
            + (TierFrom is { } tf ? $"UnidentifiedItemTier >= {tf}\n" : "") + (TierTo is { } tt ? $"UnidentifiedItemTier <= {tt}\n" : "");

        /// <summary>The smallest box around what a rule decides, bound only where the base falls outside it.</summary>
        public static Box Around(IReadOnlyCollection<FilterDrop> mine, IReadOnlyCollection<FilterDrop> all, bool? maps)
        {
            int? Cut(Func<FilterDrop, int?> of, bool low)
            {
                var m = mine.Select(of).OfType<int>().ToList();
                var a = all.Select(of).OfType<int>().ToList();
                if (m.Count == 0 || a.Count == 0) return null;
                return low ? m.Min() > a.Min() ? m.Min() : null : m.Max() < a.Max() ? m.Max() : null;
            }
            var anyMaps = all.Any(d => d.AreaLevel >= 65);
            var anyCampaign = all.Any(d => d.AreaLevel <= 64);
            var inMaps = maps ?? mine.All(d => d.AreaLevel >= 65);
            var inCampaign = maps is { } m2 ? !m2 : mine.All(d => d.AreaLevel <= 64);
            return new Box(inMaps && anyCampaign ? 65 : null, inCampaign && anyMaps ? 64 : null,
                Cut(d => d.ItemLevel, true), Cut(d => d.ItemLevel, false), Cut(d => d.Tier, true), Cut(d => d.Tier, false));
        }
    }

    /// <summary>
    /// The copies' bounds for one base under one rule: none when nothing quiet lies in the rule's reach; else one box, or one per place; null when neither
    /// keeps the quiet drops out (that base's exceptional pieces then keep the look they had).
    /// </summary>
    static List<Box>? Bounds(List<FilterDrop> mine, List<FilterDrop> quiet, List<FilterDrop> all)
    {
        if (quiet.Count == 0) return [default];
        var one = Box.Around(mine, all, null);
        if (!quiet.Any(one.Holds)) return [one];
        var split = mine.GroupBy(d => d.AreaLevel >= 65).Select(g => Box.Around([.. g], all, g.Key)).ToList();
        return quiet.Any(q => split.Any(b => b.Holds(q))) ? null : split;
    }

    /// <summary>The lines of a label but its border, which every copy sets to the exceptional teal.</summary>
    static string Key(Dictionary<string, string> lines) => string.Join("\n", lines.Where(l => l.Key != "SetBorderColor").OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => l.Key + " " + l.Value));

    /// <summary>What the pass did: the copies written, the bases left with the look they had, NeverSink's oversocket rules turned red.</summary>
    public sealed record Result(FilterFile File, int Copies, int Kept, int Red);

    public static FilterFile Into(FilterFile made, FilterItems items) => Run(made, items).File;

    public static Result Run(FilterFile made, FilterItems items)
    {
        var sim = new FilterSim(made);
        var copies = new List<(FilterRule Rule, int? Sockets, string Rarity, Box Box, FilterItem Item, string Key, Dictionary<string, string> Lines)>();
        var first = int.MaxValue;
        var kept = 0;
        foreach (var (item, rarity) in Gear(items))
        {
            var plain = Places.SelectMany(p => FilterDrops.Ordinary(item, rarity, p)).Select(d => (Drop: d, Look: sim.Show(d))).ToList();
            // The first rule that decides an exceptional piece of it, as the file stands: the copies go above it.
            foreach (var sockets in Kinds(item))
                foreach (var (d, _) in plain)
                    if (sim.Show(Of(d, sockets)).By is { } by && by.FirstLine < first) first = by.FirstLine;
            var all = plain.Select(p => p.Drop).ToList();
            foreach (var rule in plain.Where(p => IsLoud(p.Look)).Select(p => p.Look.By!).Distinct())
            {
                var mine = plain.Where(p => p.Look.By == rule).Select(p => (p.Drop, Lines: sim.LinesOf(p.Drop))).Select(m => (m.Drop, m.Lines, Key: Key(m.Lines))).ToList();
                // Drops the rule would take but an earlier rule hides or quiets: the copy must leave them to the exceptional look they have.
                var quiet = plain.Where(p => !IsLoud(p.Look) && sim.Takes(rule, p.Drop)).Select(p => p.Drop).ToList();
                // One copy for each look the rule's drops end up with (a decorator may give the top item levels another text colour).
                foreach (var part in mine.GroupBy(m => m.Key))
                {
                    var others = quiet.Concat(mine.Where(m => m.Key != part.Key).Select(m => m.Drop)).ToList();
                    if (Bounds([.. part.Select(m => m.Drop)], others, all) is not { } boxes) { kept++; continue; }
                    first = Math.Min(first, rule.FirstLine);
                    foreach (var box in boxes)
                        foreach (var sockets in Kinds(item))
                            copies.Add((rule, sockets, rarity, box, item, part.Key, part.First().Lines));
                }
            }
        }
        var written = new List<string>();
        var count = 0;
        foreach (var g in copies.GroupBy(c => (c.Rule, c.Sockets, c.Rarity, c.Box, c.Key)).OrderBy(g => g.Key.Sockets == null).ThenBy(g => g.Key.Rule.FirstLine)
            .ThenBy(g => g.Key.Rarity, StringComparer.Ordinal).ThenBy(g => g.Key.Box.Lines, StringComparer.Ordinal).ThenBy(g => g.Key.Key, StringComparer.Ordinal))
        {
            var (rule, sockets, rarity, box, _) = g.Key;
            var shelf = FilterShelves.Of(rule);
            var what = sockets is { } s ? $"{s} sockets" : $"quality {FilterExceptional.Quality}+";
            written.Add($"Show # POE AIO: exceptional ({what}), {rarity.ToLowerInvariant()}, in the look of {shelf} $type->{OwnType} $tier->{shelf.ToString().ToLowerInvariant()}");
            foreach (var c in rule.Conditions)
                if (c.Key is not ("BaseType" or "Class" or "Rarity" or "Quality" or "Sockets" or "Corrupted")) written.Add("\t" + FilterBuilder.Written(c));
            written.Add("\tCorrupted False");
            foreach (var line in box.Lines.Split('\n', StringSplitOptions.RemoveEmptyEntries)) written.Add("\t" + line);
            written.Add(sockets is { } n ? $"\tSockets >= {n}" : $"\tQuality >= {FilterExceptional.Quality}");
            written.Add("\tRarity " + rarity);
            written.Add("\tBaseType == " + FilterBuilder.Quoted(g.Select(c => c.Item.Name).Distinct().Order(StringComparer.Ordinal)));
            var actions = new Dictionary<string, string>(g.First().Lines, StringComparer.Ordinal);
            actions["SetBorderColor"] = Border;
            if (sockets != null)
            {
                actions["SetBackgroundColor"] = Red;
                actions["SetTextColor"] = TextOnRed(actions.GetValueOrDefault("SetTextColor"), rarity);
            }
            foreach (var (k, v) in actions) written.Add($"\t{k} {v}".TrimEnd());
            written.Add("");
            count++;
        }
        // NeverSink's oversocket rules: the red background on every exceptional piece by sockets, also where its base's bracket is quiet or hidden.
        var red = made.Rules.Where(IsOversocket).ToList();
        var redAt = red.ToDictionary(r => r.FirstLine);
        var lines = new List<string>(made.Lines.Count + written.Count + red.Count);
        FilterRule? inRed = null;
        for (var i = 0; i < made.Lines.Count; i++)
        {
            if (i == first && written.Count > 0) lines.AddRange(written);
            var line = made.Lines[i].TrimEnd('\r');
            if (redAt.TryGetValue(i, out var r)) inRed = r;
            if (inRed != null && i > inRed.FirstLine && i <= inRed.LastLine)
            {
                var body = line.Trim();
                if (body.StartsWith("SetBackgroundColor", StringComparison.Ordinal)) line = "\tSetBackgroundColor " + Red;
                else if (body.StartsWith("SetTextColor", StringComparison.Ordinal)) line = "\tSetTextColor " + TextOnRed(inRed.Actions["SetTextColor"], "Rare");
            }
            lines.Add(line);
            if (inRed != null && i == inRed.LastLine)
            {
                if (!inRed.Actions.ContainsKey("SetBackgroundColor")) lines.Add("\tSetBackgroundColor " + Red);
                inRed = null;
            }
        }
        return new Result(FilterFile.Parse(made.Name, string.Join(made.NewLine, lines)), count, kept, red.Count);
    }

    /// <summary>
    /// "Built right" for the pass: every exceptional piece of every base, at every level and tier, in maps and in the campaign. One whose plain piece shows in a
    /// loud bracket shows with that rule's look, the teal border and, by sockets, the red background; any other is decided by no copy, and by sockets on one of
    /// NeverSink's oversocket rules has the red background.
    /// </summary>
    public static (int Drops, int Missed, List<FilterMiss> Misses) Check(FilterFile made, FilterItems items, CancellationToken ct = default)
    {
        var sim = new FilterSim(made);
        var misses = new List<FilterMiss>();
        int drops = 0, missed = 0;
        foreach (var (item, rarity) in Gear(items))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var place in Places)
                foreach (var d in FilterDrops.Ordinary(item, rarity, place))
                {
                    var plain = sim.Show(d);
                    var loud = IsLoud(plain);
                    foreach (var sockets in Kinds(item))
                    {
                        drops++;
                        var x = Of(d, sockets);
                        var now = sim.Show(x);
                        string? wanted = null;
                        if (loud)
                        {
                            var back = sockets != null ? Red : plain.Back;
                            var text = sockets != null ? TextOnRed(plain.Text, rarity) : plain.Text;
                            var like = new FilterLook { Shown = true, Text = text, Border = Border, Back = back, Font = plain.Font, Sound = plain.Sound, Effect = plain.Effect, Icon = plain.Icon };
                            if (now.By?.Type != OwnType || !now.SameAs(like)) wanted = $"the look of {FilterShelves.Of(plain)} with the exceptional border{(sockets != null ? " on red" : "")}";
                        }
                        else if (now.By?.Type == OwnType) wanted = $"the exceptional look it had (its plain piece is {FilterShelves.Of(plain)})";
                        else if (sockets != null && now.By is { } by && IsOversocket(by) && !now.BackIs(Red)) wanted = "the red background";
                        if (wanted == null) continue;
                        missed++;
                        if (misses.Count < 40)
                            misses.Add(new FilterMiss(item.Name, rarity, x.AreaLevel, x.ItemLevel, x.Tier, $"{(sockets is { } s ? $"{s} sockets" : "quality 21")}: {wanted}",
                                now.Shown ? $"{FilterShelves.Of(now)} ({now.By?.Tag ?? "no rule"})" : $"nothing ({now.By?.Tag})"));
                    }
                }
        }
        return (drops, missed, misses);
    }
}
