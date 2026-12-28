using System.Text;

namespace PoE2PriceTool.Filters;

/// <summary>
/// Puts what he set into the filter he started from, as rules of the app's own: the middle of the three he asked for (12-17 03:03 UTC: "from like what we do from
/// setting it to what is processed to what is actually put in the filter"). Settings with the same shelf, place and limits become one rule. Each stands just
/// before the first rule that decides those drops today.
/// CLAUDE-CHOICE(own-rule-place): not at the top of the file, so the rules above it keep their say - a piece with extra sockets, quality over 20% or two
/// corruptions still falls with its louder label | IMPLIES: an item put on Hidden still shows when it falls in one of those special states.
/// A bracket's own look is a copy of each rule of that bracket with his lines in it, just before the rule it copies. Nothing of the filter he started from is
/// changed or taken out.
/// </summary>
public static class FilterBuilder
{
    /// <summary>The first line of every file the app writes; a file without it is never written over.</summary>
    public const string Mark = "# POE AIO LOOT FILTER";

    sealed record Group(int At, int Order, FilterPlace? Place, string? Rarity, string Limits, FilterShelf Shelf, string Actions, string Base, bool Gear);

    /// <summary>The filter with everything in its bracket and every bracket on; BracketOff.Into is the pass after it.</summary>
    /// <param name="off">How many brackets he hid, for the count in the file's first lines.</param>
    public static FilterFile Build(FilterFile start, FilterItems items, IReadOnlyCollection<FilterWish> wishes, string name, FilterStyles? looks = null, LevelBorders? borders = null, int off = 0)
    {
        var sim = new FilterSim(start);
        var styles = looks ?? FilterStyles.None;
        var common = new Dictionary<(FilterKind, string?, FilterPlace), FilterRule?>();
        var groups = new Dictionary<Group, List<string>>();
        foreach (var same in wishes.GroupBy(w => (w.Item, w.Rarity)))
        {
            if (!items.ByName.TryGetValue(same.Key.Item, out var item)) continue;
            var both = same.ToList();
            // The same setting in both places is one rule without an area level.
            var together = both.Count == 2 && both[0].Shelf != FilterShelf.AsIs && both[0] with { Place = FilterPlace.Maps } == both[1] with { Place = FilterPlace.Maps };
            foreach (var w in together ? both.Take(1) : both)
            {
                if (w.MinLevel is { } floor) AddFloor(item, w, floor, together ? null : w.Place);
                if (w.Parts is { Count: > 0 }) AddParts(item, w, !w.OnlyParts && w.Shelf != FilterShelf.AsIs ? WholeAt(item, w, together ? null : w.Place) : null);
                if (w.OnlyParts) continue;
                if (w.Shelf == FilterShelf.AsIs) ShowFrom(item, w); else Add(item, w, together ? null : w.Place);
            }
        }

        // NeverSink's crafting section (FilterCrafting, his 12-18 words: "I don't know that we even need the section that filter blade automatically sets up
        // for it"): before each of its rules, a hide rule in that rule's own conditions for the white and magic bases it shows that he never set - an
        // exceptional piece passes it (Put's guard) - so the section shows only what he set.
        var setKeys = wishes.Select(w => w.Key).ToHashSet();
        foreach (var rule in start.Rules.Where(FilterCrafting.Is))
        {
            var limits = FilterCrafting.Limits(rule);
            foreach (var item in items.All.Where(i => i.ByRarity))
                foreach (var rarity in FilterCrafting.Rarities)
                    if (item.Rarities.Contains(rarity[0]) && !FilterCrafting.Set(setKeys, item, rarity) && sim.Fits(rule, item, rarity))
                        Put(new Group(rule.Index, FilterCrafting.Order, null, rarity, limits, FilterShelf.Hidden, "", "", false), item.Name);
        }

        // NeverSink's tier 4 and 5 rules for gear (FilterLowBases, his 12-22 words: "I don't want to see a required level 62 chess piece in tier 4"): before each
        // of them, a hide rule in that rule's own conditions for the magic and rare weapon and armour bases under the line that he never set - an exceptional piece
        // passes it (Put's guard) - so a lower base he did not ask for no longer shows for its tier alone.
        if ((borders ?? LevelBorders.Off).LowerBasesBelow is { } below)
        {
            var lines = FilterLowBases.Lines(items, below);
            foreach (var rule in start.Rules.Where(FilterLowBases.Is))
            {
                var limits = FilterCrafting.Limits(rule);
                foreach (var item in items.All.Where(i => FilterLowBases.Under(lines, i)))
                    foreach (var rarity in FilterLowBases.Rarities)
                        if (item.Rarities.Contains(rarity[0]) && !FilterCrafting.Set(setKeys, item, rarity) && sim.Fits(rule, item, rarity))
                            Put(new Group(rule.Index, FilterLowBases.Order, null, rarity, limits, FilterShelf.Hidden, "", "", false), item.Name);
            }
        }

        // Weapon bases under the weapon line (FilterLowBases.WeaponLine, round 111, his 12-23 words: "I do not want to see them even if they are tier 4 or tier 5"):
        // magic and rare in maps, a hide rule for each before the first rule that decides any of its drops (in maps or the campaign, so before every group of the
        // app's for it, his own settings' included) - an exceptional piece passes it (Put's guard).
        if ((borders ?? LevelBorders.Off).WeaponBasesBelow is { } weaponBelow)
        {
            var weaponLines = FilterLowBases.WeaponLines(items, weaponBelow);
            foreach (var item in items.All.Where(i => FilterLowBases.UnderWeaponLine(weaponLines, i)))
                foreach (var rarity in FilterLowBases.Rarities)
                {
                    if (!item.Rarities.Contains(rarity[0])) continue;
                    var drops = FilterDrops.Ordinary(item, rarity, FilterPlace.Maps).Concat(FilterDrops.Ordinary(item, rarity, FilterPlace.Campaign)).ToList();
                    if (drops.Count == 0) continue;
                    Put(new Group(drops.Min(d => sim.Show(d).By?.Index ?? start.Rules.Count), FilterLowBases.WeaponOrder, FilterPlace.Maps, rarity, "", FilterShelf.Hidden, "", "", false), item.Name);
                }
        }

        // A base's minimum item level (FilterWish.MinLevel, his 12-18 05:06 words): below it hidden, before every rule that decides any drop of the base - its parts
        // and its own groups included - so nothing set for it shows there. An exceptional piece passes it (Put's guard) and falls as it would without it.
        void AddFloor(FilterItem item, FilterWish w, int floor, FilterPlace? place)
        {
            var drops = FilterDrops.SetFor(item, w.Rarity).SelectMany(r => place is { } p ? FilterDrops.Ordinary(item, r, p) : FilterDrops.Ordinary(item, r, FilterPlace.Maps).Concat(FilterDrops.Ordinary(item, r, FilterPlace.Campaign))).ToList();
            if (!drops.Any(w.Floors)) return;
            var at = drops.Min(d => sim.Show(d).By?.Index ?? start.Rules.Count);
            Put(new Group(at, -200, place, w.Rarity, $"ItemLevel < {floor}\n", FilterShelf.Hidden, "", Named(item), false), item.Name);
        }

        // The parts split out of a base (FilterPart, his T142 = A: "a part wins for the drops it covers"): a group each, in the parts' order, before every rule
        // that decides a drop it covers and before the base's own groups. A base set in a bracket has its groups at one place (Add), and the parts stand there
        // too, as the upper half of a split did, unless a drop they cover is decided earlier; a base with only parts has them before the first rule deciding
        // one of their drops; a base "as the filter has it" (whose groups stand at several places) before the first rule deciding any of its drops.
        void AddParts(FilterItem item, FilterWish w, int? whole)
        {
            var drops = FilterDrops.SetFor(item, w.Rarity).SelectMany(r => FilterDrops.Ordinary(item, r, w.Place)).ToList();
            if (drops.Count == 0) return;
            var covered = drops.Where(d => w.Parts!.Any(p => p.Covers(d))).ToList();
            if (covered.Count == 0) return;
            var first = covered.Min(d => sim.Show(d).By?.Index ?? start.Rules.Count);
            var at = w.OnlyParts ? first : whole is { } wa ? Math.Min(wa, first) : drops.Min(d => sim.Show(d).By?.Index ?? start.Rules.Count);
            var gear = item.ByRarity && w.Rarity is "Normal" or "Magic";
            var named = Named(item);
            for (var i = 0; i < w.Parts!.Count; i++)
            {
                var p = w.Parts[i];
                if (!drops.Any(p.Covers)) continue;
                var look = p.Shelf == FilterShelf.Hidden ? "" : Lines(Look(item, w.Rarity, p.Shelf, FilterShelves.Actions(start, item.Kind, w.Rarity, p.Shelf)), item, w.Rarity, at);
                var limits = (p.FromLevel is { } l ? $"ItemLevel >= {l}\n" : "") + (p.FromTier is { } t ? $"UnidentifiedItemTier >= {t}\n" : "");
                Put(new Group(at, i - 100, w.Place, w.Rarity, limits, p.Shelf, look, named, gear && p.Shelf != FilterShelf.Hidden), item.Name);
            }
        }

        // Where Add puts a setting's groups: before the first rule deciding a drop it takes; null when it takes none.
        int? WholeAt(FilterItem item, FilterWish w, FilterPlace? place) => AddDrops(item, w, place) is { Count: > 0 } d ? SetAt(item, w.Shelf, d) : null;

        // Before the first rule deciding one of the drops - and, for an item the filter splits by stack, before the first rule that puts a stack of it in a quieter
        // bracket than his. Round 122, Dillon 12-28 03:17 UTC: "Why does my loop filter hide multiple simulacrum splinters that drop at once when it's not being
        // hidden?" The drops are single ones, so his Good for the splinters stood after NeverSink's rules for 2, 4, 8 and 20 of them: a stack of 2 to 7 kept
        // NeverSink's Fine look, and his Fine bracket of currency being hidden hid it while a single splinter showed.
        // CLAUDE-CHOICE(stack-not-quieter): a stack takes his bracket where NeverSink would put it in a quieter one; a stack NeverSink puts in a louder bracket, or
        // the same one, keeps NeverSink's own look | IMPLIES: 2 to 7 splinters show as his Good, 8 and more as NeverSink's purple labels as today; an item put on
        // Hidden is left as it was (its big stacks still show, as bracket-off-louder says).
        int SetAt(FilterItem item, FilterShelf shelf, List<FilterDrop> drops)
        {
            var at = drops.Min(x => sim.Show(x).By?.Index ?? start.Rules.Count);
            if (shelf >= FilterShelf.Hidden) return at;
            var sizes = drops.Select(x => x.Rarity).Distinct().SelectMany(r => sim.RulesOf(item, r)).SelectMany(r => r.Conditions)
                .Where(c => c.Key == "StackSize" && !double.IsNaN(c.Number)).SelectMany(c => new[] { (int)c.Number - 1, (int)c.Number, (int)c.Number + 1 })
                .Where(n => n >= 2).ToHashSet();
            foreach (var x in drops)
                foreach (var n in sizes)
                    if (sim.Show(x with { Stack = n }) is { By: { } r } look && r.Index < at && FilterShelves.Of(look) > shelf) at = r.Index;
            return at;
        }

        // The drops a setting in a bracket takes (Add): in its limits, in the lower half of a split put in a bracket, or every drop when it hides what is below.
        List<FilterDrop> AddDrops(FilterItem item, FilterWish w, FilterPlace? place)
        {
            var below = w.IsSplit ? w.Below : null;
            return FilterDrops.SetFor(item, w.Rarity).SelectMany(r => place is { } p ? FilterDrops.Ordinary(item, r, p) : FilterDrops.Ordinary(item, r, FilterPlace.Maps).Concat(FilterDrops.Ordinary(item, r, FilterPlace.Campaign)))
                .Where(d => w.HideBelow || InScope(w, d) || below is not (null or FilterShelf.AsIs) && InLower(w, d)).ToList();
        }

        // A split base (FilterSplit): the upper half is the setting's own group, "ItemLevel >= L"; the lower half a group of its own, "ItemLevel < L", with its
        // bracket's look, or hidden, or left as the filter has it. Both stand at the same place, before the rule that decides any of their drops; what is hidden
        // below the tier stays in the hide group after them.
        void Add(FilterItem item, FilterWish w, FilterPlace? place)
        {
            var limited = w.FromLevel != null || w.FromTier != null;
            var below = w.IsSplit ? w.Below : null;
            var rarities = FilterDrops.SetFor(item, w.Rarity);
            var drops = AddDrops(item, w, place);
            // A tablet or relic also falls as a unique, which is set on the Uniques page: the rule names the rarities it is for.
            var ruled = w.Rarity ?? (item.Rarities.Contains('U') ? string.Join(' ', rarities) : null);
            if (drops.Count == 0) return;   // it cannot fall there
            var at = SetAt(item, w.Shelf, drops);
            var gear = item.ByRarity && w.Rarity is "Normal" or "Magic";
            var named = Named(item);
            if (w.Shelf != FilterShelf.Hidden || limited || !w.HideBelow)
            {
                var look = w.Shelf == FilterShelf.Hidden ? "" : Lines(Look(item, w.Rarity, w.Shelf, FilterShelves.Actions(start, item.Kind, w.Rarity, w.Shelf)), item, w.Rarity, at);
                Put(new Group(at, 0, place, ruled, Limits(w), w.Shelf, look, named, gear && w.Shelf != FilterShelf.Hidden), item.Name);
            }
            if (below is { } b and not (FilterShelf.AsIs or FilterShelf.Hidden))
                Put(new Group(at, 0, place, ruled, LowerLimits(w), b, Lines(Look(item, w.Rarity, b, FilterShelves.Actions(start, item.Kind, w.Rarity, b)), item, w.Rarity, at), named, gear), item.Name);
            if (below == FilterShelf.Hidden && !w.HideBelow) Put(new Group(at, 1, place, ruled, LowerLimits(w), FilterShelf.Hidden, "", named, false), item.Name);
            // When the lower half is as the filter has it: from his own level (a setting from a level, split), what is missing there shows, as ShowFrom shows it;
            // below his level and below the tier hidden when he hid them.
            if (below == FilterShelf.AsIs)
            {
                if (w.BelowFrom != null) Missing(item, w, d => InLower(w, d), LowerLimits(w));
                if (w.HideBelow && w.FromTier is { } t) Put(new Group(at, 1, place, ruled, $"UnidentifiedItemTier < {t}\n", FilterShelf.Hidden, "", named, false), item.Name);
                if (w.HideBelow && w.BelowFrom is { } f) Put(new Group(at, 1, place, ruled, $"ItemLevel < {f}\n", FilterShelf.Hidden, "", named, false), item.Name);
            }
            else if (limited && w.HideBelow) Put(new Group(at, 1, place, ruled, "", FilterShelf.Hidden, "", named, false), item.Name);
        }

        // Gear by tier or item level (Dillon 12-17 03:42 UTC: "I don't want to see these in rares unless they're tier 5"): what shows today past the limit keeps
        // its look; only what is missing there gets a rule that shows it, and what shows below it a rule that hides it.
        void ShowFrom(FilterItem item, FilterWish w)
        {
            var drops = FilterDrops.Ordinary(item, w.Rarity, w.Place).Select(d => (Drop: d, Look: sim.Show(d))).ToList();
            Missing(item, w, d => InScope(w, d), Limits(w));
            if (w.IsSplit)
            {
                // The lower half of a split base: its bracket's look, or hidden where it shows, or left as it is; below the tier hidden where it shows.
                var lower = drops.Where(d => InLower(w, d.Drop)).ToList();
                if (w.Below is FilterShelf.Hidden)
                {
                    if (lower.Where(d => d.Look.Shown).ToList() is { Count: > 0 } seen)
                        Put(new Group(seen.Min(d => d.Look.By?.Index ?? start.Rules.Count), 1, w.Place, w.Rarity, LowerLimits(w), FilterShelf.Hidden, "", "", false), item.Name);
                }
                else if (w.Below is { } b and not FilterShelf.AsIs && lower.Count > 0)
                {
                    var at = lower.Min(d => d.Look.By?.Index ?? start.Rules.Count);
                    Put(new Group(at, 0, w.Place, w.Rarity, LowerLimits(w), b, Lines(Look(item, w.Rarity, b, FilterShelves.Actions(start, item.Kind, w.Rarity, b)), item, w.Rarity, at), "", w.Rarity is "Normal" or "Magic"), item.Name);
                }
                else if (w.Below == FilterShelf.AsIs && w.BelowFrom != null) Missing(item, w, d => InLower(w, d), LowerLimits(w));
                if (w.HideBelow && w.FromTier is { } t && drops.Where(d => d.Drop.Tier < t && d.Look.Shown).ToList() is { Count: > 0 } under)
                    Put(new Group(under.Min(d => d.Look.By?.Index ?? start.Rules.Count), 1, w.Place, w.Rarity, $"UnidentifiedItemTier < {t}\n", FilterShelf.Hidden, "", "", false), item.Name);
                if (w.HideBelow && w.BelowFrom is { } f && drops.Where(d => d.Drop.ItemLevel < f && d.Look.Shown).ToList() is { Count: > 0 } low)
                    Put(new Group(low.Min(d => d.Look.By?.Index ?? start.Rules.Count), 1, w.Place, w.Rarity, $"ItemLevel < {f}\n", FilterShelf.Hidden, "", "", false), item.Name);
                return;
            }
            if (!w.HideBelow) return;
            foreach (var (below, outside) in Below(w))
                if (drops.Where(d => outside(d.Drop) && d.Look.Shown).ToList() is { Count: > 0 } extra)
                    Put(new Group(extra.Min(d => d.Look.By?.Index ?? start.Rules.Count), 1, w.Place, w.Rarity, below, FilterShelf.Hidden, "", "", false), item.Name);
        }

        // What is missing in one band of a base set "as the filter has it" (or, split, its lower half from his level): shown with the look of the rule that gives
        // most of its shown drops theirs, up to where what already shows begins; what already shows keeps its own look.
        void Missing(FilterItem item, FilterWish w, Func<FilterDrop, bool> band, string limits)
        {
            var drops = FilterDrops.Ordinary(item, w.Rarity, w.Place).Select(d => (Drop: d, Look: sim.Show(d))).ToList();
            var missing = drops.Where(d => band(d.Drop) && !d.Look.Shown).ToList();
            if (missing.Count == 0) return;
            var at = missing.Min(d => d.Look.By?.Index ?? start.Rules.Count);
            var rule = drops.Where(d => d.Look is { Shown: true, By: not null }).GroupBy(d => d.Look.By!).MaxBy(g => g.Count())?.Key ?? Common(item, w.Rarity, w.Place);
            var shelf = rule == null ? FilterShelf.Good : FilterShelves.Of(rule);
            var look = Look(item, w.Rarity, shelf, rule == null ? FilterShelves.Actions(start, item.Kind, w.Rarity, shelf) : FilterShelves.Of(rule.Actions));
            Put(new Group(at, 0, w.Place, w.Rarity, limits + Above(drops, missing), shelf, Lines(look, item, w.Rarity, at), "", w.Rarity is "Normal" or "Magic"), item.Name);
        }

        // The rule that gives most pieces of this kind and rarity their look, for a base the filter never shows.
        FilterRule? Common(FilterItem item, string? rarity, FilterPlace place)
        {
            if (common.TryGetValue((item.Kind, rarity, place), out var kept)) return kept;
            return common[(item.Kind, rarity, place)] = items.Of(item.Kind).Where(i => rarity == null || i.Rarities.Contains(rarity[0]))
                .SelectMany(i => FilterDrops.Ordinary(i, rarity, place)).Select(d => sim.Show(d))
                .Where(l => l is { Shown: true, By: not null } && FilterShelves.Of(l) != FilterShelf.New).GroupBy(l => l.By!).MaxBy(g => g.Count())?.Key;
        }

        IReadOnlyDictionary<string, string> Look(FilterItem item, string? rarity, FilterShelf shelf, IReadOnlyDictionary<string, string> actions)
        {
            var (kind, r) = FilterStyles.Group(item, rarity);
            return styles.Over(actions, kind, r, shelf);
        }

        string Lines(IReadOnlyDictionary<string, string> look, FilterItem item, string? rarity, int at) => ActionLines(sim, look, item, rarity, at);

        void Put(Group g, string item)
        {
            // An exceptional piece passes the app's hide rules (Dillon 12-17 23:58 UTC: "So if an item's exceptional, especially exceptional sockets, you should always show it.").
            if (g.Shelf == FilterShelf.Hidden && items.ByName.TryGetValue(item, out var it)) g = g with { Limits = g.Limits + FilterExceptional.Guard(it, g.Rarity) };
            if (!groups.TryGetValue(g, out var list)) groups[g] = list = [];
            if (!list.Contains(item)) list.Add(item);
        }

        var nl = start.NewLine;
        var at = groups.GroupBy(g => g.Key.At).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Key.Order).ThenBy(x => x.Key.Rarity == null).ThenBy(x => x.Key.Shelf).ToList());
        var copies = Styled(start, items, sim, styles);
        var count = wishes.Count + styles.Count + off;
        var heads = start.Rules.ToDictionary(r => r.FirstLine, r => r.Index);
        // A superior piece follows its bracket (FilterSuperior, Dillon 12-18: "Exceptionals, yes, but superiors, no."): the rules that show gear for its quality
        // alone are written switched off.
        var superior = FilterSuperior.Rules(start, items);
        var offLines = start.Rules.Where(r => superior.Contains(r.Index)).SelectMany(r => Enumerable.Range(r.FirstLine, r.LastLine - r.FirstLine + 1)).ToHashSet();
        var text = new StringBuilder();
        text.Append(Mark).Append(nl)
            .Append($"# Made by POE AIO from \"{start.Name}\" with {count} setting{(count == 1 ? "" : "s")} of yours. Change it on the app's Loot filter page: this file is written again at every save.").Append(nl)
            .Append("# Built on NeverSink's filter (github.com/NeverSinkDev/NeverSink-Filter-for-PoE2, MIT licence, Copyright NeverSink); its own header follows.").Append(nl).Append(nl);
        for (var i = 0; i < start.Lines.Count; i++)
        {
            if (heads.TryGetValue(i, out var rule))
            {
                if (at.TryGetValue(rule, out var here)) foreach (var g in here) Write(g.Key, g.Value);
                foreach (var line in copies.GetValueOrDefault(rule) ?? []) text.Append(line).Append(nl);
            }
            var own = start.Lines[i].TrimEnd('\r');
            if (offLines.Contains(i) && own.Length > 0) own = "#" + own + (heads.ContainsKey(i) ? FilterSuperior.Note : "");
            text.Append(own);
            if (i < start.Lines.Count - 1) text.Append(nl);
        }
        if (at.TryGetValue(start.Rules.Count, out var last)) { text.Append(nl); foreach (var g in last) Write(g.Key, g.Value); }
        return (borders ?? LevelBorders.Off).Into(FilterFile.Parse(name, text.ToString()), items);

        void Write(Group g, List<string> names)
        {
            text.Append(Head(g.Order == FilterCrafting.Order
                ? $"{names.Count} crafting base{(names.Count == 1 ? "" : "s")} you never set, left out of NeverSink's crafting section"
                : g.Order == FilterLowBases.Order
                ? $"{names.Count} lower base{(names.Count == 1 ? "" : "s")} you never set, left out of NeverSink's tier 4 and 5 rules"
                : g.Order == FilterLowBases.WeaponOrder
                ? $"{names.Count} weapon base{(names.Count == 1 ? "" : "s")} under your weapon line, hidden in maps at every tier"
                : $"{g.Shelf}, {names.Count} item{(names.Count == 1 ? "" : "s")}", g.Shelf)).Append(nl);
            void Line(string s) => text.Append('\t').Append(s).Append(nl);
            // Round 125, T173 answered A (Dillon 12-28 17:15 UTC: "Yeah, that's fine. T173."): a corrupted (or mirrored) normal or magic piece of a base he set
            // takes his bracket's look, as an uncorrupted one does. This REMOVES round 9x's CLAUDE-CHOICE own-rule-corrupted, which wrote "Mirrored False" and
            // "Corrupted False" into these rules and so left those pieces to the rules after them - his own hide for the rest of the base hid them (the 12-28
            // audit: 3,672 corrupted magic drops in maps quieter than his setting, e.g. a magic Fanatic Bow set Fine from tier 2 hidden when corrupted).
            // Below his tier nothing changes: his hide rule for the rest of the base already takes corrupted pieces.
            // CLAUDE'S READING (not his words): "that's fine" is his yes to the recommended A.
            foreach (var s in g.Limits.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Line(s);
            if (g.Place is { } p) Line(p == FilterPlace.Maps ? "AreaLevel >= 65" : "AreaLevel <= 64");
            if (g.Rarity != null) Line("Rarity " + g.Rarity);
            foreach (var s in g.Base.Length > 0 ? g.Base.Split('\n') : [Names(names)]) Line(s);
            foreach (var s in g.Actions.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Line(s);
            text.Append(nl);
        }
    }

    static string Head(string words, FilterShelf shelf) =>
        $"{(shelf == FilterShelf.Hidden ? "Hide" : "Show")} # POE AIO: {words} $type->{FilterShelves.OwnType} $tier->{shelf.ToString().ToLowerInvariant()}";

    static string Names(IEnumerable<string> names) => "BaseType == " + Quoted(names.Distinct().Order(StringComparer.Ordinal));
    internal static string Quoted(IEnumerable<string> names) => string.Join(' ', names.Select(n => $"\"{n}\""));

    /// <summary>
    /// The copies that carry his bracket looks, by the rule each stands before: the rule's own conditions, narrowed to the bracket's kind (and rarity) where the
    /// rule decides others too. Every rule of the bracket gets one, the big stacks and the odd states with it.
    /// </summary>
    static Dictionary<int, List<string>> Styled(FilterFile start, FilterItems items, FilterSim sim, FilterStyles styles)
    {
        var made = new Dictionary<int, List<string>>();
        if (styles.Count == 0) return made;
        // What each rule can decide, by bracket.
        var reach = new SortedDictionary<int, Dictionary<(FilterKind Kind, string? Rarity), List<FilterItem>>>();
        foreach (var item in items.All)
            foreach (var rarity in FilterDrops.Rarities(item))
                foreach (var r in sim.RulesOf(item, rarity).Where(r => !r.Continues && !r.Hides))
                {
                    if (!reach.TryGetValue(r.Index, out var of)) reach[r.Index] = of = [];
                    var group = FilterStyles.Group(item, rarity);
                    if (!of.TryGetValue(group, out var list)) of[group] = list = [];
                    list.Add(item);
                }
        foreach (var style in styles.All)
            foreach (var (index, of) in reach)
            {
                var rule = start.Rules[index];
                if (FilterShelves.Of(rule) != style.Shelf || !of.TryGetValue((style.Kind, style.Rarity), out var list)) continue;
                // How the copy is kept to this bracket: uniques by their rarity alone, gear and Waystones by class, the rest by name.
                var others = of.Keys.Any(k => k.Kind != style.Kind);
                var by = !others || style.Kind == FilterKind.Uniques ? null : style.Rarity != null || style.Kind == FilterKind.Waystones ? "Class" : "BaseType";
                var rarity = style.Rarity != null && of.Keys.Any(k => k.Rarity != style.Rarity);
                var lines = new List<string> { Head($"the look of {FilterItem.KindName(style.Kind)}{(style.Rarity is { } x && style.Kind != FilterKind.Uniques ? ", " + x.ToLowerInvariant() : "")}, {style.Shelf}", style.Shelf) };
                foreach (var c in rule.Conditions) if (c.Key != by && !(rarity && c.Key == "Rarity")) lines.Add("\t" + Written(c));
                if (rarity) lines.Add("\tRarity " + style.Rarity);
                if (by == "Class") lines.Add("\tClass == " + Quoted(list.Select(i => i.Class).Distinct().Order(StringComparer.Ordinal)));
                // An uncut gem's level is a line of its own; its name in a filter has none.
                if (by == "BaseType") lines.Add("\t" + (style.Kind == FilterKind.UncutGems ? "BaseType " + Quoted(list.Select(Short).Distinct().Order(StringComparer.Ordinal)) : Names(list.Select(i => i.Name))));
                foreach (var (word, value) in styles.Over(rule.Actions, style.Kind, style.Rarity, style.Shelf)) lines.Add("\t" + (value.Length == 0 ? word : $"{word} {value}"));
                lines.Add("");
                if (!made.TryGetValue(index, out var here)) made[index] = here = [];
                here.AddRange(lines);
            }
        return made;
    }

    internal static string Short(FilterItem i) => i.Name.IndexOf(" (", StringComparison.Ordinal) is > 0 and var at ? i.Name[..at] : i.Name;

    /// <summary>A condition as a filter writes it: names in quotes, numbers and words bare.</summary>
    internal static string Written(FilterCondition c) =>
        $"{c.Key} {(c.Op.Length > 0 ? c.Op + " " : "")}{(c.Key is "BaseType" or "Class" or "HasExplicitMod" ? Quoted(c.Values) : string.Join(' ', c.Values))}";

    static string Limits(FilterWish w) => (w.FromLevel is { } l ? $"ItemLevel >= {l}\n" : "") + (w.FromTier is { } t ? $"UnidentifiedItemTier >= {t}\n" : "");

    static IEnumerable<(string Line, Func<FilterDrop, bool> Outside)> Below(FilterWish w)
    {
        if (w.FromLevel is { } l) yield return ($"ItemLevel < {l}\n", d => d.ItemLevel < l);
        if (w.FromTier is { } t) yield return ($"UnidentifiedItemTier < {t}\n", d => d.Tier < t);
    }

    /// <summary>Up to where the missing ones go, so what already shows above them keeps its own look: "ItemLevel &lt; 82", "UnidentifiedItemTier &lt; 3".</summary>
    static string Above(List<(FilterDrop Drop, FilterLook Look)> all, List<(FilterDrop Drop, FilterLook Look)> missing)
    {
        var level = missing.Max(d => d.Drop.ItemLevel);
        var next = all.Select(d => d.Drop.ItemLevel).Where(l => l > level).DefaultIfEmpty(0).Min();
        var tier = missing.Max(d => d.Drop.Tier);
        return (next > 0 ? $"ItemLevel < {next}\n" : "") + (tier is { } t && all.Any(d => d.Drop.Tier > t) ? $"UnidentifiedItemTier <= {t}\n" : "");
    }

    /// <summary>The lines naming an item that its base name alone does not: an uncut gem by its level, a Waystone by its tier, as NeverSink names them. Empty for
    /// every other, whose names stand together in one list.</summary>
    static string Named(FilterItem i) => i.GemLevel is { } g ? $"GemLevel {g}\nBaseType \"{Short(i)}\""
        : i.WaystoneTier is { } w ? $"WaystoneTier {w}\nClass == \"Waystones\"" : "";

    static string ActionLines(FilterSim sim, IReadOnlyDictionary<string, string> look, FilterItem item, string? rarity, int at)
    {
        var a = new Dictionary<string, string>(look, StringComparer.Ordinal);
        // A decorator above may have lit a beam or an icon already; a shelf without one says so.
        foreach (var r in FilterDrops.SetFor(item, rarity).SelectMany(x => sim.RulesOf(item, x)).Distinct().Where(r => r.Continues && r.Index < at))
        {
            if (r.Actions.ContainsKey("PlayEffect")) a.TryAdd("PlayEffect", "None");
            if (r.Actions.ContainsKey("MinimapIcon")) a.TryAdd("MinimapIcon", "-1");
        }
        return string.Join('\n', a.Select(x => x.Value.Length == 0 ? x.Key : $"{x.Key} {x.Value}"));
    }

    /// <summary>A setting's limits hold for a drop.</summary>
    public static bool InScope(FilterWish w, FilterDrop d) => (w.FromLevel is not { } l || d.ItemLevel >= l) && (w.FromTier is not { } t || d.Tier >= t);

    /// <summary>A drop lies in the lower half of a split base: below its item level, from the lower half's own level (when it has one) and its tier (when it has
    /// one) up.</summary>
    public static bool InLower(FilterWish w, FilterDrop d) => w.IsSplit && d.ItemLevel < w.FromLevel && (w.BelowFrom is not { } f || d.ItemLevel >= f) && (w.FromTier is not { } t || d.Tier >= t);

    /// <summary>The lower half's limits: "ItemLevel &lt; 82", from its own level ("ItemLevel >= 75") when it has one, and the tier as the upper half has it.</summary>
    static string LowerLimits(FilterWish w) => $"ItemLevel < {w.FromLevel}\n" + (w.BelowFrom is { } f ? $"ItemLevel >= {f}\n" : "") + (w.FromTier is { } t ? $"UnidentifiedItemTier >= {t}\n" : "");
}

/// <summary>The drops an item is checked with: every way it ordinarily falls, in maps and in the campaign.</summary>
public static class FilterDrops
{
    static readonly int[] MapLevels = [65, 68, 70, 72, 74, 75, 76, 78, 79, 80, 81, 82, 83, 84];
    static readonly int[] CampaignLevels = [1, 3, 5, 8, 11, 14, 16, 20, 24, 28, 32, 36, 40, 44, 48, 52, 56, 60, 62, 64];

    /// <summary>The rarity a kind without a rarity of its own on the page is played with: Waystones, tablets and relics fall normal or magic, currency has
    /// none.</summary>
    public static string? RarityOf(FilterItem i) => i.Class switch { "Waystones" => "Normal", "Tablet" or "Relics" or "Expedition Logbook" => "Magic", _ => null };

    /// <summary>The rarities an item is checked in: all it has, whatever the page shows.</summary>
    public static IEnumerable<string?> Rarities(FilterItem i) => i.ByRarity || RarityOf(i) != null
        ? FilterItem.AllRarities.Where(r => i.Rarities.Contains(r[0])).DefaultIfEmpty(RarityOf(i)) : [null];

    /// <summary>
    /// The rarities one setting is for: its own, or for what has none on the page every one it falls in but unique.
    /// CLAUDE-CHOICE(tablet-uniques-apart): a tablet or relic moved on its page moves its normal, magic and rare ones; its uniques lie on the Uniques page, as every
    /// unique does | IMPLIES: an Overseer Tablet put in Small, or hidden, leaves a unique one showing as before.
    /// </summary>
    public static IReadOnlyList<string?> SetFor(FilterItem i, string? rarity) => rarity != null ? [rarity] : Rarities(i).Where(r => r != "Unique").ToArray() is { Length: > 0 } own ? own : Rarities(i).ToArray();

    /// <summary>The one drop a page's tile stands for: in maps at level 79, in the campaign at 40 or the level the base starts falling at.</summary>
    public static FilterDrop Typical(FilterItem item, string? rarity, FilterPlace place)
    {
        rarity ??= RarityOf(item);
        var level = place == FilterPlace.Maps ? 79 : item.ByRarity ? Math.Clamp(item.DropLevel, 1, 64) : 40;
        return new FilterDrop(item, rarity) { AreaLevel = level, ItemLevel = place == FilterPlace.Maps ? Math.Max(level, Math.Min(item.DropLevel, 84)) : level, Tier = item.HasTiers && rarity is "Magic" or "Rare" ? 3 : null };
    }

    public static IEnumerable<FilterDrop> Ordinary(FilterItem item, string? rarity, FilterPlace place)
    {
        rarity ??= RarityOf(item);
        var tiers = item.HasTiers && rarity is "Magic" or "Rare" ? place == FilterPlace.Maps ? [1, 2, 3, 4, 5] : new int?[] { 1, 3 } : [null];
        if (!item.HasTiers) tiers = [null];
        foreach (var level in place == FilterPlace.Maps ? MapLevels : CampaignLevels)
        {
            // What falls has at most the item level a monster there gives, and a base falls from its own drop level on.
            var falls = item.ByRarity ? Math.Max(level, place == FilterPlace.Maps ? Math.Min(item.DropLevel, 84) : level) : level;
            if (item.ByRarity && item.DropLevel > falls && place == FilterPlace.Campaign) continue;
            foreach (var t in tiers)
                yield return new FilterDrop(item, rarity) { AreaLevel = place == FilterPlace.Maps ? Math.Min(level, 82) : level, ItemLevel = falls, Tier = t };
        }
    }
}
