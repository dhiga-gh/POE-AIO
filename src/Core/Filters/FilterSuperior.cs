namespace PoE2PriceTool.Filters;

/// <summary>
/// The filter's rules that show a piece of gear for its quality alone (round 71). Dillon 12-18 (his screenshot of a Superior Dark Blade in a map): "it looks
/// like you're just displaying superior items. But should not be happening. Exceptionals, yes, but superiors, no. Like especially shouldn't ignore the filter
/// for a superior." NeverSink's filter shows white, magic and rare armour with any quality in maps, and white and magic weapons, armour and flasks with any
/// quality in the campaign, for the quality currency they salvage into ($type->...->salvagable); it shows charms of quality 18 and flasks over quality 10 at the
/// top item levels too. A superior piece is quality 1 to 20; an exceptional one (quality 21 and up, or a socket more) is shown by rules of its own
/// (FilterExceptional), which this leaves alone.
/// CLAUDE-CHOICE(superior-follows-bracket): a rule that shows gear only from a quality between 1 and 20 is switched off in the made file, in maps and the
/// campaign alike, so a superior piece shows where its plain one shows, in the same look | IMPLIES: the salvage rules, the top-quality charms and the
/// top-level quality flasks show nothing of their own; a piece he sets to a bracket shows in it at any quality; a rule that only restyles (Continue) stays.
/// </summary>
public static class FilterSuperior
{
    /// <summary>The note the made file puts at the end of such a rule's first line.</summary>
    public const string Note = " (off in POE AIO: a superior piece shows as its bracket shows it)";

    public static IReadOnlySet<int> Rules(FilterFile f, FilterItems items)
    {
        var gear = items.All.Where(i => i.ByRarity).Select(i => i.Class).ToHashSet(StringComparer.Ordinal);
        var gearNames = items.All.Where(i => i.ByRarity).Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        var off = new HashSet<int>();
        foreach (var r in f.Rules)
        {
            if (!r.On || r.Hides || r.Continues) continue;
            if (r.Condition("Quality") is not { } q || double.IsNaN(q.Number)) continue;
            // Quality 0 does not show it, and some quality from 1 to 20 does.
            if (FilterSim.Compare(0, q.Op, q.Number) || !Enumerable.Range(1, 20).Any(n => FilterSim.Compare(n, q.Op, q.Number))) continue;
            if (r.Condition("Rarity") is { } rarity && !rarity.Values.Any(v => v is "Normal" or "Magic" or "Rare")) continue;
            if (r.Condition("Class") is { } cls ? !cls.Values.Any(gear.Contains) : r.Condition("BaseType") is { } b && !b.Values.Any(gearNames.Contains)) continue;
            off.Add(r.Index);
        }
        return off;
    }
}
