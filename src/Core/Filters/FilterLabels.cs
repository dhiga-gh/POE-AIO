using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Filters;

/// <summary>
/// Two settings over the whole filter (round 71). Dillon 12-18 03:52 UTC: "We need to build something in to scale the actual item box sizes, like globally. And then
/// we need to build something in to scale the how small of a gold pile you're willing to see."
/// The size: every label at a share of the size the filter gives it. The gold: the smallest pile shown, in maps and in the campaign; none is the filter's own
/// (NeverSink's: 650 in maps, from 100 to 400 by area level in the campaign).
/// CLAUDE-CHOICE(labels-every-filter): both are kept beside the borders by item level, the same over every filter he works on | IMPLIES: a filter he makes next
/// gets them too.
/// CLAUDE-CHOICE(labels-at-save): both are put into the file the game reads when it is saved, as the missing sounds are (FilterSounds.ForGame), and not into the
/// file the page checks | IMPLIES: the page's labels show the filter's own sizes; the brackets, the check and his settings are untouched by them.
/// </summary>
public sealed partial record FilterLabels
{
    /// <summary>The share of the filter's own size, in percent: 100 is the filter's own.</summary>
    public int Size { get; init; } = 100;
    /// <summary>The smallest pile of gold shown in maps; null: as the filter has it.</summary>
    public int? GoldMaps { get; init; }
    /// <summary>The smallest pile of gold shown in the campaign; null: as the filter has it.</summary>
    public int? GoldCampaign { get; init; }

    [JsonIgnore] public bool Changes => Size != 100 || GoldMaps != null || GoldCampaign != null;

    // CLAUDE-CHOICE(label-size-range): from 18 to 45, the smallest and largest NeverSink's filter uses, and 32 for a label the filter gives no size (the game's
    // own) | IMPLIES: labels already at 45 grow no more, so a larger share mostly lifts the small ones; a smaller share takes the large ones down to 18 at most.
    public const int Smallest = 18, Largest = 45, GameSize = 32;
    // CLAUDE-CHOICE(label-size-steps): 60% to 150% in steps of 10 | IMPLIES: 60% takes a 45 label to 27, 150% lifts an 18 label to 27.
    public static readonly int[] Sizes = [60, 70, 80, 90, 100, 110, 120, 130, 140, 150];

    public int Scale(int size) => Size == 100 ? size : Math.Clamp((int)Math.Round(size * Size / 100.0, MidpointRounding.AwayFromZero), Smallest, Largest);

    public int? GoldIn(FilterPlace place) => place == FilterPlace.Maps ? GoldMaps : GoldCampaign;

    public static readonly int[] MapAreas = [.. Enumerable.Range(65, 20)];
    public static readonly int[] CampaignAreas = [.. Enumerable.Range(1, 64)];
    public static int[] Areas(FilterPlace place) => place == FilterPlace.Maps ? MapAreas : CampaignAreas;
    static string Where(FilterPlace place) => place == FilterPlace.Maps ? "AreaLevel >= 65" : "AreaLevel <= 64";

    /// <summary>A pile of gold as it falls: "Gold" is no item on the page (FilterItems), so it is made here.</summary>
    public static readonly FilterItem GoldItem = new("Gold", "Stackable Currency", 1, "", 1, 1, 0, 0, 0, true);
    public static FilterDrop Gold(int stack, int area) => new(GoldItem) { AreaLevel = area, ItemLevel = area, Stack = stack };

    /// <summary>The pile sizes a filter can tell apart: every number its gold rules name, one each side, and the ends.</summary>
    public static IReadOnlyList<int> Piles(FilterFile f, params int?[] more)
    {
        var piles = new SortedSet<int> { 1, 1_000_000 };
        foreach (var r in f.Rules)
            if (r.Condition("BaseType") is { } b && b.Values.Contains("Gold") && r.Condition("StackSize") is { } s && !double.IsNaN(s.Number))
                foreach (var n in new[] { (int)s.Number - 1, (int)s.Number, (int)s.Number + 1 }) if (n >= 1) piles.Add(n);
        foreach (var m in more) if (m is { } n) { piles.Add(n); if (n > 1) piles.Add(n - 1); }
        return [.. piles];
    }

    /// <summary>The smallest pile shown at an area level; null when none is.</summary>
    public static int? SmallestShown(FilterSim sim, IReadOnlyList<int> piles, int area) => piles.Cast<int?>().FirstOrDefault(p => sim.Show(Gold(p!.Value, area)).Shown);

    /// <summary>The filter's own smallest pile in a place, in words: "650", or "100 to 400 by area level".</summary>
    public static string OwnWords(FilterFile f, FilterSim sim, FilterPlace place)
    {
        var piles = Piles(f);
        var own = Areas(place).Select(a => SmallestShown(sim, piles, a)).ToList();
        if (own.All(o => o == null)) return "none shown";
        var shown = own.OfType<int>().ToList();
        return shown.Min() == shown.Max() ? $"{shown.Min():N0}" : $"{shown.Min():N0} to {shown.Max():N0} by area level";
    }

    [GeneratedRegex(@"^(\s*#?\s*SetFontSize\s+)(\d+)(.*)$")] private static partial Regex FontLine();

    /// <summary>
    /// The file the game reads: every label size at the share, the piles under the smallest hidden, and - where the filter hides piles from it - those shown with
    /// the look of its own smallest. The rules of the file are kept as they are; the gold rules and the size rule are put before them.
    /// </summary>
    public FilterFile Into(FilterFile made)
    {
        if (!Changes) return made;
        var sim = new FilterSim(made);
        var lines = made.Lines.Select(l => l.TrimEnd('\r')).ToList();
        var nl = made.NewLine;

        // Piles from his smallest that the filter hides: shown, just before the first rule that hides them, with the look of the smallest pile it shows there.
        var shows = new List<(int Line, List<string> Rule)>();
        foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
        {
            if (GoldIn(place) is not { } n) continue;
            var piles = Piles(made, n);
            var hiders = Areas(place).Select(a => sim.Show(Gold(n, a))).Where(l => !l.Shown && l.By != null).Select(l => l.By!).ToList();
            if (hiders.Count == 0) continue;
            var smallest = Areas(place).Select(a => (Area: a, Pile: SmallestShown(sim, piles, a))).Where(x => x.Pile != null).OrderBy(x => x.Pile).ThenByDescending(x => x.Area).FirstOrDefault();
            var look = smallest.Pile is { } p ? sim.Show(Gold(p, smallest.Area)).By : null;
            var rule = new List<string>
            {
                $"Show # POE AIO: gold piles from {n} {(place == FilterPlace.Maps ? "in maps" : "in the campaign")} $type->{FilterShelves.OwnType}->gold $tier->from",
                "\t" + Where(place), $"\tStackSize >= {n}", "\tBaseType == \"Gold\"",
            };
            foreach (var (word, value) in look?.Actions ?? new Dictionary<string, string>()) if (word != "Continue") rule.Add($"\t{word} {value}".TrimEnd());
            rule.Add("");
            shows.Add((hiders.Min(h => h.FirstLine), rule));
        }
        foreach (var (at, rule) in shows.OrderByDescending(s => s.Line)) lines.InsertRange(at, rule);

        // Every size at the share.
        if (Size != 100)
            for (var i = 0; i < lines.Count; i++)
                if (FontLine().Match(lines[i]) is { Success: true } m && int.TryParse(m.Groups[2].Value, out var size))
                    lines[i] = m.Groups[1].Value + Scale(size) + m.Groups[3].Value;

        // Before every rule: the piles under his smallest hidden, then the size a label has when the filter gives it none.
        var top = new List<string>();
        foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
            if (GoldIn(place) is { } n)
                top.AddRange([$"Hide # POE AIO: gold piles under {n} {(place == FilterPlace.Maps ? "in maps" : "in the campaign")} $type->{FilterShelves.OwnType}->gold $tier->under",
                    "\t" + Where(place), $"\tStackSize < {n}", "\tBaseType == \"Gold\"", ""]);
        if (Size != 100)
            top.AddRange([$"Show # POE AIO: every label at {Size}% of the filter's own size $type->{FilterShelves.OwnType}->labels $tier->size",
                $"\tSetFontSize {Scale(GameSize)}", "\tContinue", ""]);
        var first = lines.FindIndex(l => Regex.IsMatch(l, @"^#?(Show|Hide)\b"));
        lines.InsertRange(first < 0 ? lines.Count : first, top);
        return FilterFile.Parse(made.Name, string.Join(nl, lines));
    }
}
