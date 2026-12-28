using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// The rest of filter-check (round 63): hidden brackets over a whole filter, caster bases moved between brackets, the game's voices and FilterBlade's sound files,
/// and his filters by name - made, copied, renamed, saved, undone - in a folder of the check's own with a settings file that says which filter the game uses.
/// </summary>
static class FilterCheckMore
{
    public static async Task RunAsync(FilterFile file, FilterItems items, GameDataSet data, Action<bool, string> say, Func<string, List<FilterWish>, List<FilterStyle>?, LevelBorders?, List<BracketOff>?, FilterFile> build)
    {
        // ---- which caster bases there are ----
        foreach (var c in new[] { "Wands", "Sceptres", "Staves" })
        {
            var all = items.Of(FilterKind.Weapons).Where(i => i.Class == c).ToList();
            Console.WriteLine($"     {c}: {string.Join(", ", all.Where(i => i.Drops).Select(i => $"{i.Name} {i.DropLevel} ({i.Grants})"))}; not in the game: {string.Join(", ", all.Where(i => !i.Drops).Select(i => i.Name))}");
            say(all.Count(i => i.Drops) >= 7 && all.Where(i => i.Drops).All(i => i.Grants.Length > 0 && i.ByBracket), $"{c}: every base that falls names the skill it grants");
        }

        // ---- brackets switched off ----
        var off = new List<BracketOff> { new(FilterKind.Currency, null, null, FilterShelf.Good, FilterPlace.Maps) };
        var one = build("Good of currency hidden in maps", [], null, null, off);
        var (was, now) = (new FilterSim(file), new FilterSim(one));
        var good = items.Of(FilterKind.Currency).Where(i => FilterShelves.Of(was.Show(FilterDrops.Typical(i, null, FilterPlace.Maps))) == FilterShelf.Good).ToList();
        say(good.Count > 0 && good.All(i => !now.Show(FilterDrops.Typical(i, null, FilterPlace.Maps)).Shown && now.Show(FilterDrops.Typical(i, null, FilterPlace.Campaign)).SameAs(was.Show(FilterDrops.Typical(i, null, FilterPlace.Campaign)))),
            $"its {good.Count} items show nothing in maps and fall as before in the campaign");
        off.Add(off[0] with { Place = FilterPlace.Campaign });
        build("the same in both places", [], null, null, off);
        var every = new List<BracketOff>();
        foreach (var k in Enum.GetValues<FilterKind>().Where(k => k is not (FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Jewels or FilterKind.Flasks or FilterKind.Other)))
            foreach (var s in FilterShelves.Choices.Where(s => s != FilterShelf.Hidden))
                foreach (var p in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                    every.Add(new(k, null, k == FilterKind.Uniques ? "Unique" : null, s, p));
        foreach (var c in new[] { "Wands", "Sceptres", "Staves" })
            foreach (var r in new[] { "Normal", "Magic", "Rare" })
                foreach (var s in FilterShelves.Choices.Where(s => s != FilterShelf.Hidden))
                    foreach (var p in new[] { FilterPlace.Maps, FilterPlace.Campaign })
                        every.Add(new(FilterKind.Weapons, c, r, s, p));
        for (var i = 0; i < 6; i++) build($"hidden brackets, sample {i + 1}", [], null, i % 2 == 0 ? new LevelBorders() : null, every.Where((_, n) => n * 7919 % 6 == i).ToList());
        var none = new FilterSim(build($"all {every.Count} brackets hidden", [], null, null, every));
        say(items.Of(FilterKind.Currency).Where(i => i.Drops).All(i => none.Show(FilterDrops.Typical(i, null, FilterPlace.Maps)) is var l && (!l.Shown || FilterShelves.Of(l) == FilterShelf.New)), "then no orb shows in maps but the ones no rule names");
        build("the uniques' Great alone", [], null, new LevelBorders(), [new(FilterKind.Uniques, null, "Unique", FilterShelf.Great, FilterPlace.Maps)]);

        // ---- stacks (round 122, Dillon 12-28: "Why does my loop filter hide multiple simulacrum splinters that drop at once when it's not being hidden?") ----
        // Every item without a rarity that the filter splits by stack, put in Good in maps with Fine, Small and Quiet of its kind hidden there: no stack of it
        // shows quieter than Good or is hidden, and a stack NeverSink puts in a louder bracket keeps its own look.
        int[] Stacks(FilterItem i) => was.RulesOf(i, null).SelectMany(r => r.Conditions).Where(c => c.Key == "StackSize" && !double.IsNaN(c.Number))
            .SelectMany(c => new[] { (int)c.Number - 1, (int)c.Number, (int)c.Number + 1 }).Where(x => x >= 1).Append(1).Distinct().Order().ToArray();
        var stackable = items.All.Where(i => i.Drops && i.Name != "Gold" && FilterDrops.Rarities(i).All(r => r == null) && Stacks(i).Length > 1).ToList();
        var quiet = stackable.Select(i => i.Kind).Distinct().SelectMany(k => new[] { FilterShelf.Fine, FilterShelf.Small, FilterShelf.Quiet }.Select(s => new BracketOff(k, null, null, s, FilterPlace.Maps))).ToList();
        var stacks = new FilterSim(build($"{stackable.Count} stacked items in Good, their quieter brackets hidden in maps",
            stackable.Select(i => new FilterWish(i.Name, null, FilterPlace.Maps, FilterShelf.Good)).ToList(), null, null, quiet));
        var (stackLow, stackLouder, stackKept) = (new List<string>(), 0, 0);
        foreach (var i in stackable)
            foreach (var s in Stacks(i))
            {
                var d = FilterDrops.Typical(i, null, FilterPlace.Maps) with { Stack = s };
                var (before, after) = (was.Show(d), stacks.Show(d));
                if (!after.Shown || FilterShelves.Of(after) > FilterShelf.Good) stackLow.Add($"{i.Name} x{s}");
                if (before.Shown && FilterShelves.Of(before) < FilterShelf.Good) { stackLouder++; if (after.SameAs(before)) stackKept++; }
            }
        Console.WriteLine($"     stacks quieter than Good or hidden: {(stackLow.Count == 0 ? "none" : string.Join(", ", stackLow.Take(12)) + (stackLow.Count > 12 ? $" and {stackLow.Count - 12} more" : ""))}");
        say(stackable.Any(i => i.Name == "Simulacrum Splinter") && stackLow.Count == 0,
            $"no stack of the {stackable.Count} stacked items in Good shows quieter than Good or is hidden (Simulacrum Splinter among them)");
        say(stackLouder > 0 && stackKept == stackLouder, $"the {stackLouder} stacks NeverSink puts in a louder bracket keep their own look ({stackKept} do)");

        // ---- casters between brackets ----
        var caster = new List<FilterWish>();
        var n = 0;
        foreach (var i in items.Of(FilterKind.Weapons).Where(i => i.ByBracket && i.Drops))
            foreach (var r in i.RaritiesInBrackets)
            {
                var shelf = FilterShelves.Choices[n++ % FilterShelves.Choices.Length];
                caster.Add(new(i.Name, r, n % 3 == 0 ? FilterPlace.Campaign : FilterPlace.Maps, shelf)
                {
                    FromLevel = n % 5 == 0 && n % 3 != 0 && r == "Normal" && shelf != FilterShelf.Hidden ? 81 : null, HideBelow = n % 5 == 0 && n % 3 != 0 && r == "Normal" && shelf != FilterShelf.Hidden,
                    FromTier = n % 4 == 0 && n % 3 != 0 && r == "Rare" && shelf != FilterShelf.Hidden ? 4 : null,
                });
            }
        build($"{caster.Count} caster bases over the brackets", caster, null, new LevelBorders(), null);
        build("the same with three of their brackets hidden", caster, null, new LevelBorders(),
            [new(FilterKind.Weapons, "Wands", "Normal", FilterShelf.Good, FilterPlace.Maps), new(FilterKind.Weapons, "Wands", "Magic", FilterShelf.Good, FilterPlace.Maps), new(FilterKind.Weapons, "Staves", "Rare", FilterShelf.Jackpot, FilterPlace.Campaign)]);

        // ---- a unique of something that has no rarity on the page ----
        var odd = items.Of(FilterKind.Uniques).Where(i => i.Drops && !i.ByRarity).ToList();
        Console.WriteLine($"     uniques on bases without a rarity of their own: {string.Join(", ", odd.Select(i => $"{i.Name} ({i.Class})"))}");
        if (odd.Count > 0) build($"the unique {odd[0].Name} by itself, and its base", [new(odd[0].Name, "Unique", FilterPlace.Maps, FilterShelf.Jackpot), new(odd[0].Name, null, FilterPlace.Maps, FilterShelf.Quiet)], [new(FilterKind.Uniques, "Unique", FilterShelf.Jackpot, FilterStyles.Sound(3, null, 300))], null, null);

        // ---- sounds ----
        var looks = FilterStyles.Voices.Select((v, i) => new FilterStyle(i < 5 ? FilterKind.Currency : FilterKind.Omens, null, FilterShelves.Choices[i % 5], FilterStyles.Sound(v.Number, null, 200 + i))).ToList();
        var voiced = build("the game's ten voices", [], looks, null, null);
        say(FilterStyles.Voices.All(v => voiced.Text.Contains($"PlayAlertSound {v.Word} ", StringComparison.Ordinal)), "each written by its own word");
        say(FilterStyles.Voices.All(v => FilterStyles.ReadSound($"{v.Word} 250") == (v.Number, null, 250)), "and read back as its number");
        say(FilterChecker.Faults(FilterFile.Parse("x", "Show\n\tPlayAlertSound ShNothing 300\n\tPlayAlertSoundPositional 17 300\n"), items.Names).Count == 2, "a voice or number the game does not have is a fault");
        say(FilterSounds.Voices.Count == 20 && FilterSounds.Voices[0].Files.Count == 9, $"{FilterSounds.Voices.Sum(v => v.Files.Count)} sound files of {FilterSounds.Voices.Count} voices listed");
        say(FilterSounds.Voices[0].Files.All(f => FilterSounds.PathOf("C:/nowhere", f.File) is { } p && new FileInfo(p).Length > 10000), "FilterBlade's own nine lie beside the app");
        Console.WriteLine($"     in words: {FilterShelves.Words(new FilterLook { Sound = "ShDivine 300", Effect = "Red" })}; {FilterShelves.Words(new FilterLook { Sound = "\"Maven_moan1.ogg\" 300" })}; {FilterShelves.Words(new FilterLook { Sound = "\"oh-baby-a-triple.mp3\" 300" })}; {FilterShelves.Words(new FilterLook { Sound = "6 300" })}");

        // ---- his filters by name ----
        if (Environment.GetEnvironmentVariable("POE2PT_CONFIG") is not { Length: > 0 }) { Console.WriteLine("     POE2PT_CONFIG is not set: his filters by name are not checked"); return; }
        var folder = Paths.Data("filter-check");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, file.Name), file.Text);
        File.WriteAllText(Path.Combine(folder, "Another.filter"), "Show\n\tBaseType == \"Divine Orb\"\n\tSetFontSize 45\n");
        var kept = File.Exists(FilterPlans.FilePath) ? File.ReadAllText(FilterPlans.FilePath) : null;
        try
        {
            void Uses(string f) => File.WriteAllText(Path.Combine(folder, "poe2_production_Config.ini"), $"[UI]\nitem_filter={f}\n");
            Uses(file.Name);
            var stem = FilterEditor.Stem(file.Name);
            // A settings file as the app wrote it before a filter could have a name.
            File.WriteAllText(FilterPlans.FilePath, $$$"""{"current":"{{{file.Name}}}","filters":{"{{{file.Name}}}":{"wishes":[{"item":"Chaos Orb","place":"maps","shelf":"jackpot","hideBelow":false }],"styles":[],"steps":[{"words":"Chaos Orb to Jackpot in maps","at":"2026-12-16T22:00:00","before":[{"item":"Chaos Orb","place":"maps" } ] } ] } },"borders":{"on":true } }""");
            var ed = new FilterEditor(folder, () => data);
            await ed.OpenAsync();
            await ed.WaitAsync();
            say(ed.Name == $"POE AIO - {stem}" && ed.Plan.Count == 1 && ed.Check is { Right: true } && ed.Unsaved, $"an older settings file opens as \"{ed.Name}\" with its {ed.Plan.Count} setting");
            var saved = await ed.SaveAsync();
            say(saved.Name == $"POE AIO - {stem}.filter" && File.Exists(Path.Combine(folder, saved.Name)) && !ed.Unsaved && ed.GameUsesName() == stem, $"saved as \"{saved.Name}\"; the game uses \"{ed.GameUsesName()}\"");
            // Three saves at once, as the three presses at 10:52:44 (12-19) that left two "Not saved" (saving.tmp): each in turn, nothing left beside the app.
            try
            {
                var three = await Task.WhenAll(ed.SaveAsync(), ed.SaveAsync(), ed.SaveAsync());
                say(three.All(s => s.Name == saved.Name) && !File.Exists(Paths.Data("filters", "saving.tmp")), "three saves at once: each goes through in turn, no saving.tmp left");
            }
            catch (Exception ex) { say(false, $"three saves at once: {ex.GetType().Name}: {ex.Message}"); }

            // Hidden whole, undone, hidden again.
            var hide = new BracketOff(FilterKind.Currency, null, null, FilterShelf.Great, FilterPlace.Maps);
            await ed.ApplyAsync("Great of Currency hidden in maps", [], off: [hide]);
            await ed.WaitAsync();
            var orb = items.Of(FilterKind.Currency).First(i => FilterShelves.Of(ed.Placed!.Show(FilterDrops.Typical(i, null, FilterPlace.Maps))) == FilterShelf.Great);
            say(ed.Check is { Right: true } && ed.IsOff(FilterKind.Currency, null, null, FilterShelf.Great, FilterPlace.Maps) && !ed.Sim!.Show(FilterDrops.Typical(orb, null, FilterPlace.Maps)).Shown, $"a hidden bracket: {orb.Name} keeps its place in Great and shows nothing");
            say(await ed.UndoAsync() == "Great of Currency hidden in maps" && ed.Plan.Off.Count == 0 && ed.Sim!.Show(FilterDrops.Typical(orb, null, FilterPlace.Maps)).Shown, "undone, it shows again");
            await ed.WaitAsync();
            say(!ed.Unsaved, "and the filter is the saved one again");
            await ed.ApplyAsync("Great of Currency hidden in maps", [], off: [hide]);
            await ed.WaitAsync();

            // A copy with everything he set, and a new one with nothing.
            await ed.NewAsync("Strict copy");
            await ed.WaitAsync();
            say(ed.Name == "Strict copy" && ed.Plan.Count == 2 && ed.Plan.Steps.Count == 0 && ed.Source!.Name == file.Name && ed.Unsaved && ed.Mine().Count == 2, $"a copy named \"{ed.Name}\" with {ed.Plan.Count} settings; his filters: {string.Join(", ", ed.Mine().Select(m => m.Name))}");
            await ed.NewAsync("Boss farming", "Another");
            await ed.WaitAsync();
            say(ed.Name == "Boss farming" && ed.Plan.Count == 0 && ed.Source!.Name == "Another.filter" && ed.Mine().Count == 3, $"a new one from another file: {ed.Start!.Rules.Count} rule");
            await ed.ApplyAsync("Mirror to Jackpot", [new("Mirror of Kalandra", null, FilterPlace.Maps, new("Mirror of Kalandra", null, FilterPlace.Maps, FilterShelf.Jackpot))], [new(FilterKind.Currency, null, FilterShelf.Jackpot, FilterStyles.Sound(null, "6veryvaluable.mp3", 300))]);
            var put = await ed.SaveAsync();
            say(put.Name == "Boss farming.filter" && put.Sounds.SequenceEqual(["6veryvaluable.mp3"]) && File.Exists(Path.Combine(folder, "6veryvaluable.mp3")), "saved with the sound file it names beside it");
            File.WriteAllText(Path.Combine(folder, "6veryvaluable.mp3"), "his own");
            await ed.ApplyAsync("Divine Orb to Great", [new("Divine Orb", null, FilterPlace.Maps, new("Divine Orb", null, FilterPlace.Maps, FilterShelf.Great))]);
            await ed.SaveAsync();
            say(File.ReadAllText(Path.Combine(folder, "6veryvaluable.mp3")) == "his own", "a sound file that is there is never written over");

            // Names.
            foreach (var (bad, why) in new[] { ("Strict copy", "his other filter's"), (stem, "a file that is not the app's"), ("a/b", "a sign no file can have"), ("  ", "nothing"), ("ends.", "a dot at the end") })
                say(await Refused(() => ed.RenameAsync(bad)), $"refused as a name: {why}");
            var note = await ed.RenameAsync("Bosses.filter");
            await ed.WaitAsync();
            say(note == "" && ed.Name == "Bosses" && File.Exists(Path.Combine(folder, "Bosses.filter")) && !File.Exists(Path.Combine(folder, "Boss farming.filter")) && !ed.Unsaved, "renamed: its file goes along and stays saved");
            Uses("Bosses.filter");
            note = await ed.RenameAsync("Bosses 2");
            await ed.WaitAsync();
            say(note.Length > 0 && File.Exists(Path.Combine(folder, "Bosses.filter")) && ed.Unsaved, $"renamed while the game uses it: the old file stays (\"{note}\")");
            await ed.SaveAsync();
            say(File.Exists(Path.Combine(folder, "Bosses 2.filter")) && !ed.GameUsesOurs && ed.GameUsesName() == "Bosses", "the save writes the new one; the game still uses the old");

            // Back to the first, as it was left.
            await ed.OpenAsync($"POE AIO - {stem}");
            await ed.WaitAsync();
            say(ed.Plan.Count == 2 && ed.Name == $"POE AIO - {stem}" && ed.Check is { Right: true } && ed.Plan.Off.Count == 1, "the first opens by its name with its settings");
            await ed.OpenAsync("Strict copy");
            say(ed.Name == "Strict copy" && ed.Sim != null, "and the copy");
            var again = new FilterEditor(folder, () => data);
            await again.OpenAsync();
            say(again.Name == "Strict copy" && again.Plan.Off.Count == 1 && again.Mine().Count == 3, "opened afresh: the one last worked on");
            say(await Refused(() => again.OpenAsync("No such filter")), "a name that is nothing is refused");
            say(File.ReadAllText(Path.Combine(folder, file.Name)) == file.Text, "the filter he started from is untouched");
            await again.WaitAsync();

            // Round 126 (T174, Dillon 12-28 17:15 UTC: "just place them into those tiers"): what NeverSink's newest kept filter places and this one does not
            // know yet is placed by itself, as one step, and only once.
            await again.OpenAsync($"POE AIO - {stem}");
            await again.WaitAsync();
            await again.LookUpstreamAsync(mayFetch: false);
            if (again.Upstream == null) Console.WriteLine("     no kept NeverSink filter of this type: placing by itself is not checked");
            else
            {
                var want = again.FromUpstream().Select(c => c.Item).Distinct().ToList();
                var steps = again.Plan.Steps.Count;
                var placed = await again.PlaceNewAsync();
                await again.WaitAsync();
                var second = await again.PlaceNewAsync();
                say(want.Count > 0 && placed.SequenceEqual(want) && again.FromUpstream().Count == 0 && second.Count == 0 && again.Plan.Steps.Count == steps + 1
                    && again.Plan.PlacedNew.SequenceEqual(want) && again.Check is { Right: true }, $"new items placed by themselves as NeverSink's newest has them, once: {FilterEditor.Listed(placed)}");
                var undone = await again.UndoAsync();
                await again.WaitAsync();
                var third = await again.PlaceNewAsync();
                say(undone != null && again.FromUpstream().Count > 0 && third.Count == 0, $"undone (\"{undone}\"): back on New, and not placed again by themselves");
            }
        }
        finally
        {
            if (kept != null) File.WriteAllText(FilterPlans.FilePath, kept); else File.Delete(FilterPlans.FilePath);
        }

        static async Task<bool> Refused(Func<Task> what)
        {
            try { await what(); return false; }
            catch (FilterException ex) { Console.WriteLine($"       \"{ex.Message}\""); return true; }
        }
    }
}
