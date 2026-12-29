using System.Diagnostics;
using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-check &lt;filter&gt; [out.filter] (round 62): the loot filter engine on a copy of a filter - read and written back byte for byte, the shelves it finds, his
/// sentence of 12-17 03:07 ("all sword, two-ended swords, like with a required level of 72 or higher") set and built, every item dropped through the result,
/// and the renamed items put right. Writes only to the out file it is given.
/// </summary>
static class FilterCheckCommand
{
    static int _bad;

    static void Say(bool ok, string what)
    {
        if (!ok) _bad++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    public static int Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: on a copy of the data folder only."); return 1; }
        _bad = 0;
        var text = File.ReadAllText(args[0]);
        var file = FilterFile.Load(args[0]);
        Say(file.Text == text, $"read and written back the same: {file.Lines.Count} lines, {file.Rules.Count} rules, {file.Rules.Count(r => !r.On)} of them off, {file.Header("TYPE")}, version {file.Header("VERSION")}");
        var data = GameData.Read();
        var renames = FilterNames.Update(data?.Bases);
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var items = new FilterItems(data.Bases, data.Uniques, renames, PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } trade ? trade.HasType : null,
            PoE2PriceTool.Data.TradeItemList.Cached() is { Types.Count: > 0 } listed ? listed.UniqueBasesOf : null);
        Console.WriteLine($"     {items.All.Count} items, {items.Uniques.Count} bases with a unique; kinds: {string.Join(", ", Enum.GetValues<FilterKind>().Select(k => $"{FilterItem.KindName(k)} {items.Of(k).Count()}"))}");
        Console.WriteLine($"     other: {string.Join(", ", items.Of(FilterKind.Other).Select(i => i.Name))}");
        var faults = FilterChecker.Faults(file, items.Names);
        Say(faults.Count == 0, $"nothing in it the game would refuse{string.Join("", faults.Take(6).Select(x => "\n       " + x))}");

        var sim = new FilterSim(file);
        foreach (var k in new[] { FilterKind.Currency, FilterKind.Essences, FilterKind.Catalysts, FilterKind.Omens, FilterKind.Runes, FilterKind.UncutGems, FilterKind.LineageGems, FilterKind.Waystones, FilterKind.Keys })
            foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                Console.WriteLine($"     {FilterItem.KindName(k)}, {place}: " + string.Join(", ", items.Of(k).GroupBy(i => FilterShelves.Of(sim.Show(FilterDrops.Typical(i, null, place)))).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        Say(sim.Unknown.Count == 0, "every condition word is known" + string.Join(", ", sim.Unknown));

        // His sentence.
        var swords = items.All.Where(i => i.Class == "Two Hand Swords" && i.DropLevel >= 72 && i.Rarities != "U").ToList();
        Say(swords.Count == 8, $"two-handed swords with a required level of 72 or higher: {string.Join(", ", swords.Select(i => $"{i.Name} {i.DropLevel}"))}");
        foreach (var i in swords)
            Console.WriteLine($"       {i.Name}: " + string.Join("; ", i.RaritiesShown.Select(r => $"{r} {FilterWhen.Of(sim, i, r, FilterPlace.Maps).Words}")));
        var wishes = swords.Select(i => new FilterWish(i.Name, "Normal", FilterPlace.Maps, FilterShelf.Great) { FromLevel = 79 }).ToList();
        Build("his sentence: normal ones from item level 79", wishes);

        // One of everything: a hidden orb shown, a shown one hidden, both places, a gem by level, a Waystone by tier, magic from a tier with the rest hidden, a unique.
        wishes.AddRange(
        [
            new("Exalted Orb", null, FilterPlace.Maps, FilterShelf.Good), new("Exalted Orb", null, FilterPlace.Campaign, FilterShelf.Good),
            new("Regal Orb", null, FilterPlace.Maps, FilterShelf.Good), new("Orb of Alchemy", null, FilterPlace.Maps, FilterShelf.Quiet),
            new("Chaos Orb", null, FilterPlace.Maps, FilterShelf.Hidden), new("Chaos Orb", null, FilterPlace.Campaign, FilterShelf.Jackpot),
            new("Uncut Skill Gem (Level 12)", null, FilterPlace.Maps, FilterShelf.Great), new("Waystone (Tier 3)", null, FilterPlace.Maps, FilterShelf.Hidden),
            new("Waystone (Tier 15)", null, FilterPlace.Maps, FilterShelf.Jackpot), new("Omen of Light", null, FilterPlace.Maps, FilterShelf.Jackpot),
            new("Khanda", "Magic", FilterPlace.Maps, FilterShelf.Good) { FromTier = 4, HideBelow = true }, new("Khanda", "Rare", FilterPlace.Maps, FilterShelf.Hidden),
            new("Khanda", "Unique", FilterPlace.Maps, FilterShelf.Quiet), new("Heavy Belt", "Normal", FilterPlace.Maps, FilterShelf.Hidden),
            new("Gold Ring", "Rare", FilterPlace.Maps, FilterShelf.Small), new("Gold Ring", "Rare", FilterPlace.Campaign, FilterShelf.Small),
            new("Ruby", "Magic", FilterPlace.Maps, FilterShelf.Hidden), new("Iron Rune", null, FilterPlace.Maps, FilterShelf.Great), new("Tattered Robe", "Normal", FilterPlace.Campaign, FilterShelf.Fine),
        ]);
        foreach (var w in wishes) if (!items.ByName.ContainsKey(w.Item)) Say(false, $"no item named {w.Item}");
        var made = Build($"{wishes.Count} settings of every sort", wishes);
        if (args.Length > 1) File.WriteAllText(args[1], made.Text);

        // Gear by tier and item level, each rarity of a base by itself (Dillon 12-17 03:42 UTC), in both places.
        var gear = new List<FilterWish>();
        foreach (var i in swords)
        {
            gear.Add(new(i.Name, "Normal", FilterPlace.Maps, FilterShelf.AsIs) { FromLevel = 79, HideBelow = true });
            gear.Add(new(i.Name, "Magic", FilterPlace.Maps, FilterShelf.AsIs) { FromTier = 1, HideBelow = true });
            gear.Add(new(i.Name, "Rare", FilterPlace.Maps, FilterShelf.AsIs) { FromTier = 5, HideBelow = true });
            gear.Add(new(i.Name, "Unique", FilterPlace.Maps, FilterShelf.AsIs));
        }
        gear.AddRange(
        [
            new("Gold Ring", "Rare", FilterPlace.Maps, FilterShelf.AsIs) { FromTier = 2, HideBelow = true }, new("Gold Ring", "Normal", FilterPlace.Maps, FilterShelf.AsIs),
            new("Heavy Belt", "Unique", FilterPlace.Maps, FilterShelf.Hidden), new("Heavy Belt", "Magic", FilterPlace.Maps, FilterShelf.AsIs) { FromTier = 4, HideBelow = true },
            new("Ruby", "Magic", FilterPlace.Maps, FilterShelf.AsIs), new("Tattered Robe", "Rare", FilterPlace.Campaign, FilterShelf.AsIs),
            new("Tattered Robe", "Magic", FilterPlace.Campaign, FilterShelf.AsIs), new("Tattered Robe", "Normal", FilterPlace.Maps, FilterShelf.AsIs) { FromLevel = 82, HideBelow = true },
        ]);
        foreach (var w in gear) if (!items.ByName.ContainsKey(w.Item)) Say(false, $"no item named {w.Item}");
        Build($"{gear.Count} pieces of gear by tier and item level", gear);

        // Brackets with a look and a sound of their own: every bracket of every kind in turn changed, then all of them at once with the settings above.
        var looks = new List<FilterStyle>();
        foreach (var k in Enum.GetValues<FilterKind>())
            foreach (var r in k is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Jewels or FilterKind.Flasks ? ["Normal", "Magic", "Rare"] : k == FilterKind.Uniques ? ["Unique"] : new string?[] { null })
                foreach (var shelf in FilterShelves.Choices.Where(x => x != FilterShelf.Hidden))
                {
                    var set = FilterStyles.Sound(looks.Count % 16 + 1, looks.Count % 5 == 0 ? "his own.mp3" : null, 10 + looks.Count);
                    set["SetTextColor"] = FilterStyles.Colour((byte)looks.Count, 10, 20);
                    set["SetFontSize"] = (32 + looks.Count % 14).ToString();
                    if (looks.Count % 3 == 0) { set["PlayEffect"] = "None"; set["MinimapIcon"] = "-1"; } else { set["PlayEffect"] = "Pink Temp"; set["MinimapIcon"] = "1 Cyan Moon"; }
                    looks.Add(new(k, r, shelf, set));
                }
        foreach (var l in looks.Take(8)) Build($"the look of {FilterItem.KindName(l.Kind)} {l.Rarity} {l.Shelf}", [], [l]);
        Build($"all {looks.Count} bracket looks", [], looks);
        var every = wishes.Where(w => gear.All(g => g.Key != w.Key)).Concat(gear).ToList();
        var full = Build($"all {looks.Count} bracket looks with {every.Count} settings", every, looks);
        if (args.Length > 1) File.WriteAllText(Path.ChangeExtension(args[1], ".looks.filter"), full.Text);

        // Round 139, the louder brackets above Jackpot (Dillon 12-29 21:01 UTC: "we kind of need one above it, because really a couple of these should make
        // more noise than a div"): NeverSink's letters still name the same brackets, each louder one has a look of its own, and an item put in one falls in it.
        var lettered = file.Rules.Where(r => r.Tier is "s" or "a" or "e" && r.Type != FilterShelves.OwnType && !r.Hides).ToList();
        Say(lettered.Count > 0 && lettered.All(r => FilterShelves.Of(r) == (r.Tier == "s" ? FilterShelf.Jackpot : r.Tier == "a" ? FilterShelf.Great : FilterShelf.Quiet)),
            $"NeverSink's letters s, a and e are still Jackpot, Great and Quiet ({lettered.Count} rules)");
        Say(FilterShelves.All.SequenceEqual(FilterShelves.All.Order()) && FilterShelves.All.Take(4).SequenceEqual([FilterShelf.Mirror, FilterShelf.Mythic, FilterShelf.Grand, FilterShelf.Jackpot]),
            "the brackets stand loudest first: " + string.Join(", ", FilterShelves.All));
        var jackpotLook = FilterShelves.Actions(file, FilterKind.Currency, null, FilterShelf.Jackpot);
        foreach (var louder in FilterShelves.Louder)
        {
            var a = FilterShelves.Actions(file, FilterKind.Currency, null, louder);
            Say(a.GetValueOrDefault("SetFontSize") == "45" && a.GetValueOrDefault("SetBackgroundColor") != jackpotLook.GetValueOrDefault("SetBackgroundColor")
                && (a.ContainsKey("PlayAlertSound") || a.ContainsKey("CustomAlertSound")) && a.GetValueOrDefault("PlayEffect") is { Length: > 0 },
                $"{louder} of currency has a look of its own: {string.Join("; ", a.Select(x => $"{x.Key} {x.Value}"))}");
        }
        var loud = new List<FilterWish>
        {
            new("Divine Orb", null, FilterPlace.Maps, FilterShelf.Grand), new("Mirror of Kalandra", null, FilterPlace.Maps, FilterShelf.Mirror),
            new("Omen of Light", null, FilterPlace.Maps, FilterShelf.Mythic), new("Divine Orb", null, FilterPlace.Campaign, FilterShelf.Mythic),
            new("Heavy Belt", "Unique", FilterPlace.Maps, FilterShelf.Grand), new("Exalted Orb", null, FilterPlace.Maps, FilterShelf.Jackpot),
        };
        var loudLook = new FilterStyle(FilterKind.Currency, null, FilterShelf.Grand, FilterStyles.Sound(7, null, 250));
        var loudMade = Build($"{loud.Count} items in the louder brackets, Grand's sound changed", loud, [loudLook]);
        var loudSim = new FilterSim(loudMade);
        FilterLook Drop(string name, FilterPlace place, string? rarity = null) => loudSim.Show(FilterDrops.Typical(items.ByName[name], rarity, place));
        var (divine, mirror, omen, campaign, belt, exalt) = (Drop("Divine Orb", FilterPlace.Maps), Drop("Mirror of Kalandra", FilterPlace.Maps), Drop("Omen of Light", FilterPlace.Maps),
            Drop("Divine Orb", FilterPlace.Campaign), Drop("Heavy Belt", FilterPlace.Maps, "Unique"), Drop("Exalted Orb", FilterPlace.Maps));
        Say(FilterShelves.Of(divine) == FilterShelf.Grand && FilterShelves.Of(mirror) == FilterShelf.Mirror && FilterShelves.Of(omen) == FilterShelf.Mythic
            && FilterShelves.Of(campaign) == FilterShelf.Mythic && FilterShelves.Of(belt) == FilterShelf.Grand && FilterShelves.Of(exalt) == FilterShelf.Jackpot,
            $"each falls in its bracket: Divine Orb {FilterShelves.Of(divine)} in maps and {FilterShelves.Of(campaign)} in the campaign, Mirror {FilterShelves.Of(mirror)}, Omen of Light {FilterShelves.Of(omen)}, a unique Heavy Belt {FilterShelves.Of(belt)}, Exalted Orb {FilterShelves.Of(exalt)}");
        Say(divine.Sound == "7 250" && mirror.Sound?.StartsWith("ShMirror", StringComparison.Ordinal) == true && omen.Sound?.StartsWith("ShGeneral", StringComparison.Ordinal) == true
            && divine.Effect?.StartsWith("Red", StringComparison.Ordinal) == true && mirror.Effect?.StartsWith("Cyan", StringComparison.Ordinal) == true,
            $"their sounds and beams: Divine Orb \"{divine.Sound}\" (his change) {divine.Effect}, Mirror \"{mirror.Sound}\" {mirror.Effect}, Omen of Light \"{omen.Sound}\" {omen.Effect}, the unique belt \"{belt.Sound}\"");
        var grandRule = loudMade.Rules.FirstOrDefault(r => r.Type == FilterShelves.OwnType && r.Tier == "grand");
        Say(grandRule != null && FilterShelves.Of(grandRule) == FilterShelf.Grand, $"a saved Grand rule reads back as Grand: line {grandRule?.FirstLine + 1}");
        if (args.Length > 1) File.WriteAllText(Path.ChangeExtension(args[1], ".louder.filter"), loudMade.Text);

        // Nothing set: the app's header is all that is new.
        Build("nothing set", []);

        // The borders by item level on gear in maps (Dillon 12-17 04:55 UTC), alone and over everything above, and each clear of the label it stands on.
        var levels = new LevelBorders();
        var bordered = Build("borders by item level", [], null, levels);
        Build("borders by item level, a second time", [], null, levels);
        var all = Build($"borders by item level over {looks.Count} bracket looks and {every.Count} settings", every, looks, levels);
        Console.WriteLine($"     {file.Rules.Count(r => r.On)} rules on in his file, {bordered.Rules.Count(r => r.On)} with the borders ({file.Text.Length / 1024} KB, {bordered.Text.Length / 1024} KB), {all.Rules.Count(r => r.On)} with everything");
        if (args.Length > 1) File.WriteAllText(Path.ChangeExtension(args[1], ".borders.filter"), bordered.Text);
        var dropped = new FilterSim(bordered);
        var near = items.All.Where(i => i.ByRarity).SelectMany(i => FilterDrops.Rarities(i).Where(r => LevelBorders.Counts(i, r)).SelectMany(r => FilterDrops.Ordinary(i, r, FilterPlace.Maps))).Select(d => dropped.Show(d))
            .Where(l => l.Shown).GroupBy(l => (l.Border, l.Back)).Select(g => (g.Key.Border, g.Key.Back, Far: Apart(g.Key.Border, g.Key.Back), Count: g.Count())).OrderBy(g => g.Far).ToList();
        Say(near.Count > 0 && near[0].Far >= 90, $"every border stands clear of its label: the nearest are {string.Join("; ", near.Take(4).Select(n => $"{n.Border} on {n.Back ?? "the game's own"} ({n.Far:0} of 255 apart, {n.Count} drops)"))}");

        // A base split in two by item level (Dillon 12-18 01:19 UTC: "82 for boots, 82 for all martial weapons, including talismans, and 81 for wands, staffs, and
        // scepters"): each half in a bracket of its own, the lower one hidden, or as the filter has it.
        FilterItem Base(string cls) => items.All.Where(i => i.Class == cls && i.Drops && FilterSplit.CanSplit(i, "Normal", FilterPlace.Maps)).OrderByDescending(i => i.DropLevel).First();
        var (mace, mace2, wand, staff, boots, gloves) = (Base("Two Hand Maces"), items.All.Where(i => i.Class == "Two Hand Maces" && i.Drops && FilterSplit.CanSplit(i, "Rare", FilterPlace.Maps)).OrderBy(i => i.DropLevel).First(),
            Base("Wands"), Base("Staves"), Base("Boots"), Base("Gloves"));
        var classes = new[] { "Boots", "Two Hand Maces", "One Hand Swords", "Talismans", "Bows", "Crossbows", "Spears", "Quarterstaves", "Daggers", "Wands", "Staves", "Sceptres", "Gloves", "Rings" };
        var at = classes.Select(c => (c, items.All.FirstOrDefault(x => x.Class == c) is { } it ? FilterSplit.LevelOf(it) : 0)).ToList();
        Say(at.All(x => x.Item2 == (x.c is "Wands" or "Staves" or "Sceptres" ? 81 : 82)), "split levels: " + string.Join(", ", at.Select(x => $"{x.c} {x.Item2}")));
        FilterWish Cut(FilterItem i, string r, FilterWish? w = null) => FilterSplit.Split(w, i, r, FilterPlace.Maps, FilterWhen.Of(sim, i, r, FilterPlace.Maps));
        var split = new List<FilterWish>
        {
            FilterSplit.Put(FilterSplit.Put(Cut(mace, "Normal"), true, FilterShelf.Jackpot), false, FilterShelf.Good),
            FilterSplit.Put(FilterSplit.Put(Cut(mace, "Magic"), true, FilterShelf.Great), false, FilterShelf.Hidden),
            FilterSplit.Put(Cut(mace, "Rare"), true, FilterShelf.Good),
            FilterSplit.Put(Cut(mace2, "Rare", new(mace2.Name, "Rare", FilterPlace.Maps, FilterShelf.Fine) { FromTier = 3, HideBelow = true }), false, FilterShelf.Small),
            FilterSplit.Put(Cut(wand, "Normal"), true, FilterShelf.Jackpot),
            FilterSplit.Put(Cut(wand, "Magic", new(wand.Name, "Magic", FilterPlace.Maps, FilterShelf.Quiet)), true, FilterShelf.Great),
            FilterSplit.Put(Cut(staff, "Rare"), false, FilterShelf.Hidden),
            Cut(boots, "Normal", new(boots.Name, "Normal", FilterPlace.Maps, FilterShelf.Good) { FromLevel = 75, HideBelow = true }),
            FilterSplit.Put(Cut(gloves, "Normal"), false, FilterShelf.Fine),
        };
        Console.WriteLine("     split: " + string.Join("; ", split.Select(w => w.ToString())));
        Say(split.All(w => w.IsSplit) && split[4].FromLevel == 81 && split[0].FromLevel == 82, "each split at its class's level");
        var cutMade = Build($"{split.Count} bases split by item level, their halves over the brackets", split);
        bool Ours(string op, int level) => cutMade.Rules.Any(r => r.On && r.Type == FilterShelves.OwnType && r.Conditions.Any(c => c.Key == "ItemLevel" && c.Op == op && c.Number == level));
        Say(Ours("<", 82) && Ours(">=", 82) && Ours("<", 81) && Ours(">=", 81), "the halves written as rules of their own by item level, 82 and 81");
        Build("the same with every bracket look and the borders by item level", split, looks, levels);
        Build("the same with the wands' Jackpot and the maces' Good hidden", split, null, levels,
            [new(FilterKind.Weapons, "Wands", "Normal", FilterShelf.Jackpot, FilterPlace.Maps), new(FilterKind.Weapons, "Two Hand Maces", "Normal", FilterShelf.Good, FilterPlace.Maps)]);
        Build("split bases with every other setting", every.Where(w => split.All(s => s.Key != w.Key)).Concat(split).ToList(), looks, levels);
        var joined = split.Select((w, n) => FilterSplit.Join(w, n % 2 == 0)).ToList();
        var whole = Cut(mace, "Normal");
        Say(FilterSplit.Join(whole, true) == (whole.Shelf == FilterShelf.Hidden ? new FilterWish(mace.Name, "Normal", FilterPlace.Maps, FilterShelf.Hidden) : null) && FilterSplit.Join(split[1], false) is { Shelf: FilterShelf.Hidden, FromLevel: null } && joined[0] is { Shelf: FilterShelf.Jackpot, IsSplit: false, FromLevel: null },
            "joined again: as the filter has it when nothing else is set, else in the clicked half's bracket");
        Build("the split bases joined again", joined.OfType<FilterWish>().ToList());
        // A base set from an item level and split: what showed from his level still shows, the lower half from his level (Claude's split-keeps-his-level).
        var leveled = new List<FilterWish>
        {
            new(boots.Name, "Normal", FilterPlace.Maps, FilterShelf.Good) { FromLevel = 75, HideBelow = true },
            new(boots.Name, "Magic", FilterPlace.Maps, FilterShelf.AsIs) { FromLevel = 75, HideBelow = true },
            new(boots.Name, "Rare", FilterPlace.Maps, FilterShelf.Good) { FromLevel = 84, HideBelow = true },
            new(gloves.Name, "Magic", FilterPlace.Maps, FilterShelf.Fine) { FromLevel = 70 },
            new(gloves.Name, "Rare", FilterPlace.Maps, FilterShelf.AsIs) { FromLevel = 72 },
        };
        var cutLeveled = leveled.Select(w => Cut(items.ByName[w.Item], w.Rarity!, w)).ToList();
        Console.WriteLine("     split from a level: " + string.Join("; ", cutLeveled.Select(w => w.ToString())));
        Say(cutLeveled[0] is { FromLevel: 82, BelowFrom: 75, Below: FilterShelf.Good } && cutLeveled[1] is { FromLevel: 82, BelowFrom: 75, Below: FilterShelf.AsIs } && cutLeveled[2] is { FromLevel: 84, BelowFrom: null, Below: FilterShelf.Hidden }
            && cutLeveled.Zip(leveled).Where((x, n) => n != 2).All(x => FilterSplit.Join(x.First, true) == x.Second) && FilterSplit.Join(cutLeveled[2], true) is { Shelf: FilterShelf.Good, FromLevel: null, IsSplit: false },
            "set from an item level and split: the lower half from his level, at his own level from 82 up; joined on the upper half as he set it, or (split at his own level) the whole base in its bracket");
        var (unsplit, cutSim) = (new FilterSim(Build("five bases set from an item level", leveled)), new FilterSim(Build("the same five split by item level", cutLeveled)));
        var moved = leveled.SelectMany(w => FilterDrops.Ordinary(items.ByName[w.Item], w.Rarity, FilterPlace.Maps)).Where(d => !unsplit.Show(d).SameAs(cutSim.Show(d))).ToList();
        Say(moved.Count == 0, $"a split alone changes nothing on the ground: {moved.Count} drops of the five show differently" + string.Concat(moved.Take(4).Select(d => $"; {d.Item.Name} {d.Rarity} item level {d.ItemLevel} tier {d.Tier}")));
        var lowerPut = cutLeveled.Select(w => FilterSplit.Put(FilterSplit.Put(w, true, FilterShelf.Jackpot), false, w.Below == FilterShelf.Hidden ? FilterShelf.Small : w.Below!.Value)).ToList();
        Build("the five split, the upper halves in Jackpot", lowerPut);

        FilterCheckMore.RunAsync(file, items, data, Say, (what, set, styled, borders, off) => Build(what, set, styled, borders, off)).GetAwaiter().GetResult();

        // The patch's renames, put into the file backwards and repaired.
        var old = file.Text;
        foreach (var (was, now) in renames) old = old.Replace($"\"{now}\"", $"\"{was}\"");
        old = old.Replace("\"Divine Orb\"", "\"Divine Orb\" \"Orb That Never Was\"");
        var broken = FilterFile.Parse("broken.filter", old);
        var names = FilterChecker.Faults(broken, items.Names).Count;
        var (put, fixes) = FilterNames.Repair(broken, items.Names, renames);
        Say(names > 0 && FilterChecker.Faults(put, items.Names).Count == 0 && put.Text == file.Text,
            $"the patch's renamed items: {names} names the game refuses before, none after, the file then the same as his: {string.Join(", ", fixes.Select(f => $"{f.Was} -> {f.Now ?? "taken out"} ({f.Times})"))}");
        Say(FilterNames.Repair(file, items.Names, renames).Fixes.Count == 0, "a file with nothing wrong is left alone");
        Console.WriteLine(_bad == 0 ? "filter-check: all ok" : $"filter-check: {_bad} FAILED");
        return _bad == 0 ? 0 : 1;

        static double Apart(string? a, string? b)
        {
            var (x, y) = (FilterStyles.ReadColour(a) ?? default, FilterStyles.ReadColour(b) ?? default);
            return new[] { Math.Abs(x.R - y.R), Math.Abs(x.G - y.G), Math.Abs(x.B - y.B) }.Max();
        }

        FilterFile Build(string what, List<FilterWish> set, List<FilterStyle>? looks = null, LevelBorders? borders = null, List<BracketOff>? off = null)
        {
            var clock = Stopwatch.StartNew();
            var styles = new FilterStyles(looks ?? []);
            var shown = FilterBuilder.Build(file, items, set, "POE AIO.filter", styles, borders, off?.Count ?? 0);
            var result = BracketOff.Into(shown, items, off ?? []);
            var took = clock.ElapsedMilliseconds;
            var own = result.Rules.Count(r => r.Type is FilterShelves.OwnType or BracketOff.OwnType);
            var check = FilterChecker.Run(file, shown, result, items, set, styles, borders, off ?? []);
            Say(check.Right, $"{what}: {own} rules of ours, {check.Drops} drops of {check.Items} items checked, {check.MissCount} wrong, built in {took} ms, checked in {clock.ElapsedMilliseconds - took} ms"
                + string.Join("", check.Misses.Take(12).Select(m => "\n       " + m)) + string.Join("", check.Faults.Take(6).Select(m => "\n       " + m)));
            return result;
        }
    }
}
