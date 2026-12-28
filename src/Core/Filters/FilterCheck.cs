using System.Text.RegularExpressions;

namespace PoE2PriceTool.Filters;

/// <summary>One drop that does not show as it should.</summary>
public sealed record FilterMiss(string Item, string? Rarity, int AreaLevel, int ItemLevel, int? Tier, string Wanted, string Got)
{
    public override string ToString() => $"{Item}{(Rarity == null ? "" : ", " + Rarity.ToLowerInvariant())}, area level {AreaLevel}, item level {ItemLevel}{(Tier is { } t ? $", tier {t}" : "")}: wanted {Wanted}, shows {Got}";
}

public sealed record FilterCheckResult(int Items, int Drops, int Settings, int MissCount, IReadOnlyList<FilterMiss> Misses, IReadOnlyList<string> Faults)
{
    public bool Right => MissCount == 0 && Faults.Count == 0;
    /// <summary>His settings that do not show as set, when they are all that is wrong: without them the filter can be saved. Empty when something else is.</summary>
    public IReadOnlyList<FilterWish> Failed { get; init; } = [];

    /// <summary>The words on the button that saves the rest: "Save without it", "Save without them".</summary>
    public string Without => Failed.Select(w => w.Item).Distinct().Count() == 1 ? "Save without it" : "Save without them";

    /// <summary>What is wrong in his words, not a rule's: which of his changes, or the first drop.</summary>
    public string Words => Faults.Count > 0 ? $"the game would refuse it: {Faults[0]}"
        : Failed.Count > 0 && Failed.Select(w => w.Item).Distinct().ToList() is var f ? $"{(f.Count == 1 ? "this change does" : "these changes do")} not come out right: {string.Join(", ", f.Take(4))}{(f.Count > 4 ? $" and {f.Count - 4} more" : "")}"
        : $"{MissCount:N0} drops do not show as set. First: {Misses[0]}";
}

/// <summary>
/// "Built right" (Dillon 12-17 03:03 UTC: "Of like, oh, is this built right? Is this not built right?"): every item dropped through the finished file and through
/// the one it started from, in maps and in the campaign, at every level and unidentified tier. What he set shows as he set it; everything else shows exactly as
/// before. Then the file itself: every line one the game knows, every name one the game has - a single unknown name makes the game refuse the whole file.
/// </summary>
public static partial class FilterChecker
{
    public static FilterCheckResult Run(FilterFile start, FilterFile made, FilterItems items, IReadOnlyCollection<FilterWish> wishes, FilterStyles? looks = null, CancellationToken ct = default, LevelBorders? borders = null,
        Func<FilterItem, string?, FilterPlace, IEnumerable<FilterDrop>>? dropsOf = null, int keep = 40)
    {
        // dropsOf and keep: the audit (round 123, filter-audit) checks more drops than the ordinary ones and keeps every miss; the app leaves both as they are.
        dropsOf ??= FilterDrops.Ordinary;
        var levels = borders ?? LevelBorders.Off;
        var styles = looks ?? FilterStyles.None;
        var before = new FilterSim(start);
        var after = new FilterSim(made);
        var set = wishes.ToDictionary(w => w.Key);
        var setKeys = set.Keys.ToHashSet();
        var crafting = FilterCrafting.Rules(start);
        var lowRules = FilterLowBases.Rules(start);
        var lowLines = levels.LowerBasesBelow is { } below ? FilterLowBases.Lines(items, below) : null;
        var weaponLines = levels.WeaponBasesBelow is { } weaponBelow ? FilterLowBases.WeaponLines(items, weaponBelow) : null;
        var misses = new List<FilterMiss>();
        var failed = new HashSet<FilterWish>();
        int drops = 0, missed = 0, others = 0;
        foreach (var item in items.All)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var rarity in FilterDrops.Rarities(item))
                foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                {
                    // What has no rarity on the page is set for all of them but unique: a unique of it (a tablet's) is set by itself, on the Uniques page.
                    var raw = set.GetValueOrDefault((item.Name, item.ByRarity || rarity == "Unique" ? rarity : null, place))
                        ?? (!item.ByRarity && set.GetValueOrDefault((item.Name, null, place)) is { } plain && FilterDrops.SetFor(item, null).Contains(rarity) ? plain : null);
                    // A setting of parts alone (FilterPart) leaves the rest of the base as the filter has it.
                    var wish = raw is { OnlyParts: true } ? null : raw;
                    var (kind, group) = FilterStyles.Group(item, raw?.Rarity ?? (item.ByRarity ? rarity : null));
                    var look = wish == null ? null : styles.Over(FilterShelves.Actions(start, item.Kind, wish.Rarity, wish.Shelf), kind, group, wish.Shelf);
                    // A split base's lower half (FilterSplit): the look of its own bracket.
                    var lowerLook = wish is { IsSplit: true, Below: { } b } ? styles.Over(FilterShelves.Actions(start, item.Kind, wish.Rarity, b), kind, group, b) : null;
                    // As it was, with the look he gave its bracket and, on gear in maps, the border of its item level.
                    var byLevel = levels.Counts(item, rarity, place);
                    FilterLook Before(FilterDrop d)
                    {
                        var was = before.Show(d, styles.Count == 0 ? null : r => styles.Over(r, item, rarity));
                        return byLevel ? was.WithBorder(levels.Of(d.ItemLevel)) : was;
                    }
                    foreach (var d in dropsOf(item, rarity, place))
                    {
                        drops++;
                        var now = after.Show(d);
                        string? wanted = null;
                        var part = raw?.PartOf(d);
                        var floored = raw?.Floors(d) == true;
                        // Under the base's minimum item level (his 12-18 05:06 words): not shown, whatever else is set for it.
                        // A weapon base under the weapon line (FilterLowBases.WeaponLine, round 111, his 12-23 words): magic and rare not shown in maps, whatever he
                        // set for it (an exceptional piece is checked below).
                        if (place == FilterPlace.Maps && rarity is "Magic" or "Rare" && FilterLowBases.UnderWeaponLine(weaponLines, item))
                        { if (now.Shown) wanted = $"not shown (a weapon base under your weapon line, level {weaponLines![item.Class]})"; }
                        else if (floored) { if (now.Shown) wanted = $"not shown (below item level {raw!.MinLevel})"; }
                        // A part split out of the base wins for the drops it covers (his T142 = A): shown in its bracket with that bracket's look, or not shown.
                        else if (part != null)
                        {
                            var partLook = styles.Over(FilterShelves.Actions(start, item.Kind, raw!.Rarity, part.Shelf), kind, group, part.Shelf);
                            if (!Shows(now, part.Shelf, partLook, byLevel)) wanted = part.Shelf == FilterShelf.Hidden ? $"not shown (a part: {part.Words})" : $"{part.Shelf} (a part: {part.Words})";
                        }
                        // As the filter has it from a level: shown, with its own look where it showed. A split base's lower half from his own level too.
                        else if (wish is { Shelf: FilterShelf.AsIs } && FilterBuilder.InScope(wish, d) || wish is { Below: FilterShelf.AsIs, BelowFrom: not null } && FilterBuilder.InLower(wish, d))
                        {
                            if (!now.Shown) wanted = "shown";
                            // Already shown: the same look, unless one of the app's own rules had to show it together with ones that were missing.
                            else if (now.By?.Type != FilterShelves.OwnType && Before(d) is { Shown: true } kept && !kept.SameAs(now)) wanted = "as before";
                        }
                        else if (wish != null && FilterBuilder.InScope(wish, d))
                        {
                            if (!Shows(now, wish.Shelf, look!, byLevel)) wanted = wish.Shelf.ToString();
                        }
                        // Below the level a split base is at: hidden (an exceptional piece still shows, checked below), in its bracket, or as before.
                        else if (wish != null && FilterBuilder.InLower(wish, d) && wish.Below is { } lower and not FilterShelf.AsIs)
                        {
                            if (!Shows(now, lower, lowerLook!, byLevel)) wanted = lower == FilterShelf.Hidden ? "not shown" : $"{lower} below item level {wish.FromLevel}";
                        }
                        else if (wish is { HideBelow: true } && !FilterBuilder.InLower(wish, d)) { if (now.Shown) wanted = "not shown"; }
                        // A white or magic base he never set that NeverSink's crafting section showed (FilterCrafting, his 12-18 words): not shown.
                        else if (raw == null && rarity is "Normal" or "Magic" && item.ByRarity && !FilterCrafting.Set(setKeys, item, rarity)
                            && before.Show(d).By is { } decider && crafting.Contains(decider.Index))
                        { if (now.Shown) wanted = "not shown (a crafting base you never set)"; }
                        // A magic or rare base under the line he never set that NeverSink's tier 4 and 5 rules showed (FilterLowBases, his 12-22 words): not shown.
                        else if (raw == null && lowLines != null && rarity is "Magic" or "Rare" && FilterLowBases.Under(lowLines, item) && !FilterCrafting.Set(setKeys, item, rarity)
                            && before.Show(d).By is { } tierRule && lowRules.Contains(tierRule.Index))
                        { if (now.Shown) wanted = $"not shown (a lower base you never set, under level {lowLines[item.Class]})"; }
                        else if (Before(d) is var was && !was.SameAs(now)) wanted = was.Shown ? "as before" : "not shown, as before";
                        if (wanted == null && byLevel && now.Shown && !now.BorderIs(levels.Of(d.ItemLevel))) wanted = $"the border of item level {d.ItemLevel}";
                        if (wanted == null) continue;
                        missed++;
                        if (part != null || floored) failed.Add(raw!); else if (wish == null) others++; else failed.Add(wish);
                        if (misses.Count < keep)
                            misses.Add(new FilterMiss(item.Name, rarity, d.AreaLevel, d.ItemLevel, d.Tier, wanted, now.Shown ? $"{FilterShelves.Of(now)} ({now.By?.Tag ?? "no rule"})" : $"nothing ({now.By?.Tag})"));
                    }
                }
        }
        // Exceptional gear always shows (Dillon 12-17: "So if an item's exceptional, especially exceptional sockets, you should always show it."): a piece with
        // more sockets than its base can roll, or quality over 20, that the filter it started from shows, still shows - whatever he set for its base.
        // CLAUDE-CHOICE(exceptional-check-against-start): checked against the filter it started from, which shows them (NeverSink's [[0300]] Exceptional Items)
        // | IMPLIES: a filter made from one with no such rules is not refused for it.
        foreach (var d in Exceptional(items))
        {
            drops++;
            if (!before.Show(d).Shown || after.Show(d) is { Shown: true }) continue;
            missed++;
            others++;
            if (misses.Count < keep) misses.Add(new FilterMiss(d.Item.Name, d.Rarity, d.AreaLevel, d.ItemLevel, d.Tier, d.Sockets > 0 ? $"shown: {d.Sockets} sockets is exceptional" : $"shown: quality {d.Quality} is exceptional", $"nothing ({after.Show(d).By?.Tag})"));
        }
        var faults = Faults(made, items.Names);
        return new FilterCheckResult(items.All.Count, drops, wishes.Count + styles.Count, missed, misses, faults) { Failed = others == 0 && faults.Count == 0 ? [.. failed] : [] };
    }

    /// <summary>
    /// The same for a filter with brackets switched off: the filter before that pass checked as above, then every item dropped through both. A drop in a bracket
    /// that is off shows nothing; every other shows exactly as it did.
    /// </summary>
    public static FilterCheckResult Run(FilterFile start, FilterFile shown, FilterFile made, FilterItems items, IReadOnlyCollection<FilterWish> wishes, FilterStyles? looks, LevelBorders? borders,
        IReadOnlyCollection<BracketOff> off, CancellationToken ct = default, Func<FilterItem, string?, FilterPlace, IEnumerable<FilterDrop>>? dropsOf = null, int keep = 40)
    {
        var first = Run(start, shown, items, wishes, looks, ct, borders, dropsOf, keep);
        dropsOf ??= FilterDrops.Ordinary;
        if (off.Count == 0 && ReferenceEquals(shown, made)) return first;
        var (before, after) = (new FilterSim(shown), new FilterSim(made));
        var misses = first.Misses.ToList();
        var (drops, missed) = (first.Drops, first.MissCount);
        foreach (var item in items.All)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var rarity in FilterDrops.Rarities(item))
            {
                // No rule of that pass can decide it, and none of its brackets is off: the rules it falls through are the same ones as before.
                if (!off.Any(o => o.Holds(item, rarity)) && !after.RulesOf(item, rarity).Any(r => r.Type == BracketOff.OwnType)) continue;
                foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                    foreach (var d in dropsOf(item, rarity, place))
                    {
                        drops++;
                        var (was, now) = (before.Show(d), after.Show(d));
                        var wanted = BracketOff.Hides(off, item, rarity, place, was) ? now.Shown ? "hidden with its bracket" : null : was.SameAs(now) ? null : "as before its bracket was hidden";
                        if (wanted == null) continue;
                        missed++;
                        if (misses.Count < keep) misses.Add(new FilterMiss(item.Name, rarity, d.AreaLevel, d.ItemLevel, d.Tier, wanted, now.Shown ? $"{FilterShelves.Of(now)} ({now.By?.Tag ?? "no rule"})" : $"nothing ({now.By?.Tag})"));
                    }
            }
        }
        // Exceptional pieces show with their bracket hidden too (Dillon 12-17: "if an item's exceptional, especially exceptional sockets, you should always show it").
        var started = new FilterSim(start);
        foreach (var d in Exceptional(items))
        {
            drops++;
            if (!started.Show(d).Shown || after.Show(d) is { Shown: true }) continue;
            missed++;
            if (misses.Count < keep) misses.Add(new FilterMiss(d.Item.Name, d.Rarity, d.AreaLevel, d.ItemLevel, d.Tier, d.Sockets > 0 ? $"shown: {d.Sockets} sockets is exceptional" : $"shown: quality {d.Quality} is exceptional", $"nothing ({after.Show(d).By?.Tag})"));
        }
        // Exceptional pieces in the look of their base's bracket (FilterExceptionalLooks: his T141 = A, and 12-18 04:38 UTC "make exceptioonal sockets red
        // backgrounds"), at every level and tier.
        var (lookDrops, lookMissed, lookMisses) = FilterExceptionalLooks.Check(made, items, ct);
        drops += lookDrops;
        missed += lookMissed;
        foreach (var m in lookMisses) if (misses.Count < keep) misses.Add(m);
        var faults = Faults(made, items.Names);
        return new FilterCheckResult(first.Items, drops, first.Settings + off.Count, missed, misses, faults) { Failed = missed == first.MissCount && faults.Count == 0 ? first.Failed : [] };
    }


    /// <summary>Exceptional gear: every base, white, magic and rare, uncorrupted, with one socket more than it rolls or with quality 21, in maps and in the campaign.</summary>
    public static IEnumerable<FilterDrop> Exceptional(FilterItems items)
    {
        foreach (var item in items.All.Where(i => i.ByRarity && i.Drops))
            foreach (var rarity in FilterDrops.Rarities(item).Where(r => r is "Normal" or "Magic" or "Rare"))
                foreach (var (area, level) in new[] { (79, Math.Max(79, Math.Min(item.DropLevel, 84))), (Math.Clamp(item.DropLevel, 1, 64), Math.Clamp(item.DropLevel, 1, 64)) })
                {
                    if (item.DropLevel > level) continue;
                    var tier = item.HasTiers && rarity != "Normal" ? 3 : (int?)null;
                    // Sockets only for the classes NeverSink's rules count them on: a quiver or a ring has none.
                    if (FilterExceptional.Sockets(item) is { } sockets)
                        yield return new FilterDrop(item, rarity) { AreaLevel = area, ItemLevel = level, Tier = tier, Sockets = sockets };
                    yield return new FilterDrop(item, rarity) { AreaLevel = area, ItemLevel = level, Tier = tier, Quality = FilterExceptional.Quality };
                }
    }

    static bool Shows(FilterLook now, FilterShelf shelf, IReadOnlyDictionary<string, string> look, bool borderByLevel)
    {
        if (shelf == FilterShelf.Hidden) return !now.Shown;
        if (!now.Shown || now.By?.Type != FilterShelves.OwnType || !now.By.Tier.Equals(shelf.ToString(), StringComparison.OrdinalIgnoreCase)) return false;
        return look.All(a => borderByLevel && a.Key == "SetBorderColor" || now.By.Actions.GetValueOrDefault(a.Key) == a.Value);
    }

    static readonly HashSet<string> Numbers = new(StringComparer.Ordinal)
    {
        "AreaLevel", "ItemLevel", "DropLevel", "Quality", "StackSize", "Width", "Height", "GemLevel", "WaystoneTier", "BaseArmour", "BaseEvasion", "BaseEnergyShield",
        "UnidentifiedItemTier", "Sockets",
    };
    static readonly HashSet<string> YesNo = new(StringComparer.Ordinal)
    {
        "Corrupted", "Mirrored", "Identified", "TwiceCorrupted", "AnyEnchantment", "AlwaysShow", "IsVaalUnique", "HasVaalUniqueMod",
    };

    [GeneratedRegex(@"^\d+ \d+ \d+( \d+)?$")] private static partial Regex Colour();
    [GeneratedRegex(@"^(-1|[012] \w+ \w+)$")] private static partial Regex Icon();
    [GeneratedRegex(@"^\w+( Temp)?$")] private static partial Regex Effect();
    [GeneratedRegex(@"^(\d+|\w+)( \d+)?$")] private static partial Regex Sound();
    [GeneratedRegex("^\"[^\"]+\"( \\d+)?$")] private static partial Regex OwnSound();

    /// <summary>What the game would refuse: the active rules' words, values and names.</summary>
    public static List<string> Faults(FilterFile f, IReadOnlySet<string> names)
    {
        var faults = new List<string>();
        foreach (var r in f.Rules.Where(r => r.On))
        {
            foreach (var c in r.Conditions)
            {
                var where = $"line {r.FirstLine + 1} ({r.Tag})";
                if (c.Values.Length == 0) faults.Add($"{where}: {c.Key} has no value");
                else if (Numbers.Contains(c.Key)) { if (double.IsNaN(c.Number)) faults.Add($"{where}: {c.Key} {c.Values[0]} is not a number"); }
                else if (YesNo.Contains(c.Key)) { if (!bool.TryParse(c.Values[0], out _)) faults.Add($"{where}: {c.Key} {c.Values[0]} is not True or False"); }
                else if (c.Key == "BaseType")
                {
        // Dillon 12-18 03:26 UTC: "the one I'm currently using is final campaign 1.0". That file names "Fist of Kalguur" and "Fragments of the Past" with ==
        // (the game spells them "Fist Of Kalguur", "Fragments Of The Past"), and the game loads it; it refused his POE AIO file at line 4631, after the same
        // names at line 2892. CLAUDE-CHOICE(base-names-any-case): a name is the game's when it matches one of the game's in any case | IMPLIES: only a name the
        // game has under no case is reported as one it would refuse.
                    foreach (var v in c.Values)
                        if (c.Op == "==" ? !FilterNames.InGame(v, names) : !names.Any(n => n.Contains(v, StringComparison.OrdinalIgnoreCase))) faults.Add($"{where}: no item in the game is named \"{v}\"");
                }
                else if (c.Key is not ("Class" or "Rarity" or "HasExplicitMod")) faults.Add($"{where}: {c.Key} is no word the app knows");
            }
            foreach (var (word, value) in r.Actions)
                if (!(word switch
                    {
                        "SetTextColor" or "SetBorderColor" or "SetBackgroundColor" => Colour().IsMatch(value),
                        "SetFontSize" => int.TryParse(value, out _),
                        "PlayAlertSound" or "PlayAlertSoundPositional" => Sound().Match(value) is { Success: true } m && FilterStyles.IsGameSound(m.Groups[1].Value),
                        "CustomAlertSound" or "CustomAlertSoundOptional" => OwnSound().IsMatch(value),
                        "PlayEffect" => Effect().IsMatch(value),
                        "MinimapIcon" => Icon().IsMatch(value),
                        _ => value.Length == 0 || bool.TryParse(value, out _),
                    })) faults.Add($"line {r.FirstLine + 1} ({r.Tag}): {word} {value} is not written as the game reads it");
        }
        return faults;
    }
}
