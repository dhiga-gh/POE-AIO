using System.Diagnostics;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

/// <summary>
/// game-data's checks of what the Compendium and the crafting page read (Dillon 12-06 16:48), from data/game, RePoE's cached base list and config only -
/// no game, no request:
///   rolls &lt;mod id&gt; [...] [--all]   where each modifier rolls (GameModRolls): its spawn list, each class with its bases' count, the words, the time
///                               taken; --all: every modifier of modifiers.json worked out ahead (Prewarm), the distinct lists and the time
///   attributes                  every armour base's (Helmet, Body Armour, Gloves, Boots, Shield) attributes from its requirements against its own
///                               attribute tag in bases.json: the count that agree and every one that does not; then BaseChoice.AttributesOf on a few names
///   favourites [--star &lt;base&gt;] [--unstar &lt;base&gt;]   the favourites (BaseChoice) and the Ring and Helmet lists in their order; --star / --unstar
///                               change one and save base-favourites.json (the only thing any of these checks writes)
///   unique-base &lt;name&gt; [...]  TradeItemList.UniqueBaseType from data/cache/trade-items.json, or why there is none
/// </summary>
static class GameDataChecks
{
    public static int Run(string[] args) => args[0] switch
    {
        "rolls" => Rolls(args.Skip(1).ToArray()),
        "attributes" => Attributes(),
        "favourites" => Favourites(args.Skip(1).ToArray()),
        _ => UniqueBase(args.Skip(1).ToArray()),
    };

    static int Rolls(string[] ids)
    {
        var file = GameData.FileOf("modifiers");
        if (!File.Exists(file)) { Console.WriteLine($"no {file}"); return 1; }
        var sw = Stopwatch.StartNew();
        ModifiersFile? mods;
        using (var s = GameTables.OpenShared(file)) mods = JsonSerializer.Deserialize<ModifiersFile>(s, GameDataJson.Options);
        if (mods is null) { Console.WriteLine($"{file} read as nothing"); return 1; }
        var byId = mods.Mods.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Console.WriteLine($"modifiers.json read in {sw.ElapsedMilliseconds} ms ({mods.Mods.Count} mods)");
        sw.Restart();
        var left = GameModRolls.RowsLeftOut;
        Console.WriteLine($"bases.json read and grouped in {sw.ElapsedMilliseconds} ms (bases.json: {GameBasesSource.Get()?.Bases.Count ?? 0} bases; {left} rows " +
                          "left out: the classes that do not exist, not_for_sale / demigods rows and unique-only ids)");
        if (ids.Contains("--all"))
        {
            sw.Restart();
            var distinct = GameModRolls.Prewarm(mods.Mods);
            Console.WriteLine($"Prewarm: {mods.Mods.Count} modifiers, {distinct} distinct (domain, spawn list), {sw.ElapsedMilliseconds} ms");
            sw.Restart();
            var named = mods.Mods.Count(m => GameModRolls.Words(m).Length > 0);
            Console.WriteLine($"then every modifier's words from the cache: {sw.ElapsedMilliseconds} ms ({named} modifiers roll on some class)");
            ids = ids.Where(i => i != "--all").ToArray();
        }
        var code = 0;
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var mod)) { Console.WriteLine($"{id}: not in modifiers.json"); code = 1; continue; }
            sw.Restart();
            var rolls = GameModRolls.Of(mod);
            var (on, words) = (rolls.Classes, rolls.Words);
            var ms = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine();
            Console.WriteLine($"{id} ({mod.Domain} {mod.Generation}): {string.Join(" / ", mod.Lines)}");
            Console.WriteLine($"  spawn: {string.Join(", ", mod.Spawn.Select(x => $"{x.Tag} {x.Weight}"))}");
            foreach (var c in on) Console.WriteLine($"  {c.ClassName,-22} {c.Bases,4} of {c.OfBases,4} bases{(c.Which.Length > 0 ? "  (" + c.Which + ")" : "")}");
            Console.WriteLine($"  words: {(words.Length > 0 ? words : "(rolls nowhere)")}");
            Console.WriteLine($"  {ms:0.000} ms");
        }
        return code;
    }

    static readonly string[] ArmourClasses = ["Helmet", "Body Armour", "Gloves", "Boots", "Shield", "TowerShield", "Targe", "CrestShield"];   // CLAUDE-CHOICE(shield-classes-1.0)

    static int Attributes()
    {
        if (GameBasesSource.Get() is not { } file) { Console.WriteLine("no data/game/bases.json"); return 1; }
        int n = 0, agree = 0, tagFills = 0, neither = 0;
        var mismatch = new List<string>();
        var noTag = new List<string>();
        foreach (var b in file.Bases.Where(b => b is not null && ArmourClasses.Contains(b.Class)))
        {
            n++;
            var req = BaseChoice.FromRequirements(b.Requirements);
            var tag = BaseChoice.FromTags(b.Tags);
            var line = $"{b.Name} [{b.Class}] requirements {Words(req)}, tag {Words(tag)} ({b.Id.Split('/').Last()})";
            if (tag == BaseAttributes.None)
            {
                if (req == BaseAttributes.None) neither++;
                noTag.Add(line);
            }
            else if (req == tag) agree++;
            else if (req == BaseAttributes.None) tagFills++;
            else mismatch.Add(line);
        }
        Console.WriteLine($"armour bases in bases.json: {n}; requirements agree with the base's attribute tag: {agree}; no requirement (the tag gives it): " +
                          $"{tagFills}; no attribute tag: {noTag.Count} ({neither} with no requirement either); DISAGREE: {mismatch.Count}");
        foreach (var l in mismatch) Console.WriteLine("  DISAGREE " + l);
        foreach (var l in noTag) Console.WriteLine("  no tag   " + l);
        Console.WriteLine();
        // F5: AttributesOf (the crafting page) gives every armour row with an attribute tag its tag's group, as the modifier cards' marks do.
        var differ = file.Bases.Where(b => b is not null && ArmourClasses.Contains(b.Class) && BaseChoice.FromTags(b.Tags) != BaseAttributes.None
                                           && BaseChoice.AttributesOf(b.Name) != BaseChoice.FromTags(b.Tags)).ToList();
        Console.WriteLine($"AttributesOf against the row's own tag, on the {n - noTag.Count} armour rows with one: {n - noTag.Count - differ.Count} agree, " +
                          $"{differ.Count} differ{(differ.Count > 0 ? ": " + string.Join("; ", differ.Select(b => $"{b.Name} ({b.Id.Split('/').Last()})")) : "")}");
        var split = file.Bases.Where(b => b is { Name.Length: > 0 }).GroupBy(b => b.Name).Where(g => g.Select(BaseChoice.AttributesOfBase).Distinct().Count() > 1).Select(g => g.Key).ToList();
        Console.WriteLine($"names whose rows still differ under the one rule: {split.Count}{(split.Count > 0 ? " (" + string.Join(", ", split) + ")" : "")}");
        foreach (var name in new[] { "Freebooter Cap", "Rusted Cuirass", "Twig Circlet", "Runeforged Grasping Mail", "Runemastered Crucible Tower Shield",
                     "Runeforged Exquisite Vest",
                     "Hardwood Targe", "Prismatic Ring", "Golden Plate", "Not A Base" })
            Console.WriteLine($"AttributesOf(\"{name}\") = {Words(BaseChoice.AttributesOf(name))}");
        return BaseChoice.AttributesOf("Freebooter Cap") == BaseAttributes.Dex ? 0 : 1;
    }

    static string Words(BaseAttributes a) => a == BaseAttributes.None ? "(none)" : BaseChoice.AttributeWords(a);

    static int Favourites(string[] args)
    {
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i] is "--star" or "--unstar")
            {
                try
                {
                    BaseChoice.SetFavourite(args[i + 1], args[i] == "--star");
                    Console.WriteLine($"{(args[i] == "--star" ? "starred" : "unstarred")} {args[i + 1]} -> {Paths.Config(BaseChoice.FileName)}");
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"REFUSED {args[i]} {args[i + 1]}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        Console.WriteLine($"{BaseChoice.FileName}: {(File.Exists(Paths.Config(BaseChoice.FileName)) ? "there" : "not there (his seven rings)")}" +
                          (BaseChoice.LoadError is { } e ? $"; NOT READ: {e}" : ""));
        Console.WriteLine($"favourites ({BaseChoice.Favourites.Count}): {string.Join(", ", BaseChoice.Favourites)}");
        var bases = EquipmentBases.Load();
        if (bases.Count == 0) { Console.WriteLine("no RePoE base list in data/cache"); return 1; }
        foreach (var (cls, top) in new[] { ("Ring", 99), ("Helmet", 14), ("Bow", 8) })
        {
            var ordered = BaseChoice.Order(bases.Where(b => b.ItemClass == cls));
            Console.WriteLine();
            Console.WriteLine($"{cls} ({ordered.Count} bases), first {Math.Min(top, ordered.Count)}:");
            foreach (var b in ordered.Take(top))
                Console.WriteLine($"  {(BaseChoice.IsFavourite(b.Name) ? "*" : " ")} {b.Name,-32} level {b.RequiredLevel,3}  {BaseChoice.AttributeWords(BaseChoice.AttributesOf(b.Name))}");
        }
        // order-mixed-classes: amulets given before rings - the favourites first, then the amulets (in the order given: first), then the rings.
        var mixed = BaseChoice.Order(bases.Where(b => b.ItemClass == "Amulet").Concat(bases.Where(b => b.ItemClass == "Ring")));
        var rest = mixed.SkipWhile(b => BaseChoice.IsFavourite(b.Name)).ToList();
        // N4: each part A-Z inside (the favourites, the amulets, the rings), the amulets before the rings, and no [DNT] placeholder offered.
        static bool AToZ(IEnumerable<EquipmentBases.Base> part) =>
            part.Zip(part.Skip(1)).All(p => StringComparer.OrdinalIgnoreCase.Compare(p.First.Name, p.Second.Name) <= 0);
        var favs = mixed.Take(mixed.Count - rest.Count).ToList();
        var amulets = rest.TakeWhile(b => b.ItemClass == "Amulet").ToList();
        var rings = rest.Skip(amulets.Count).ToList();
        var amuletsFirst = rest.Count > 0 && amulets.Count == rest.Count(b => b.ItemClass == "Amulet") && rings.All(b => b.ItemClass == "Ring")
                           && AToZ(favs) && AToZ(amulets) && AToZ(rings) && !mixed.Any(b => GameModRolls.IsPlaceholderName(b.Name));
        var dnt = bases.Count(b => GameModRolls.IsPlaceholderName(b.Name));
        var offered = BaseChoice.Order(bases).Count;
        Console.WriteLine($"[DNT] placeholders in RePoE's offered list: {dnt}; Order over every class keeps {offered} of {bases.Count} " +
                          $"({(offered == bases.Count - dnt ? "PASS" : "FAIL")}: every placeholder left out)");
        amuletsFirst &= offered == bases.Count - dnt;
        Console.WriteLine();
        Console.WriteLine($"Amulets then Rings given together: {(amuletsFirst ? "PASS" : "FAIL")} - favourites first ({favs.Count}, A-Z), then " +
                          $"{amulets.Count} amulets A-Z, then {rings.Count} rings A-Z: " +
                          string.Join(", ", mixed.Take(10).Select(b => b.Name)) + " ...");
        return amuletsFirst ? 0 : 1;
    }

    static int UniqueBase(string[] names)
    {
        var file = Paths.Data("cache", "trade-items.json");
        Console.WriteLine($"{file}: {(File.Exists(file) ? $"there ({new FileInfo(file).Length:N0} bytes, {File.GetLastWriteTime(file):g})" : "NOT THERE - every answer is null")}");
        foreach (var name in names)
            Console.WriteLine($"UniqueBaseType(\"{name}\") = {TradeItemList.UniqueBaseType(name) ?? "null"}");
        return 0;
    }
}
