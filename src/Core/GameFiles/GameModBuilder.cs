using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// Builds GameModData from the game's tables, by the rules the research agent found and checked against poe2db on 12-06 (291 of 306 group counts equal
/// over 35 pages; the 15 others are poe2db listing mods the game's first-match spawn rule excludes - the game is followed, not poe2db). Its rules are
/// those of its comparison script (scratchpad tools/compare.js), one for one.
/// </summary>
public static partial class GameModBuilder
{
    /// <summary>
    /// His scope, 12-06 07:18: every item class on poe2db's Modifiers page except "liquid emotions, expedition logbooks ... corrupted ... Strongbox,
    /// relics, waystones, inscribed, ultimatum, desecrated modifiers ... Clause ... One-handed axes ... Flails ... Two-handed axes ... Don't look at
    /// jewels yet ... don't look at the relics, flasks, or tablets"; "Two-handed sword, no, you have to keep those."
    /// CLAUDE-CHOICE(scope-charms-out): Charms (the game's class UtilityFlask) are left out with the flasks, and the research's 24 classes are the list
    /// | IMPLIES: if he counts charms apart from flasks, they are one line to add here.
    /// </summary>
    public static readonly string[] Scope =
    [
        "Amulet", "Ring", "Belt", "Bow", "Warstaff", "Focus", "Wand", "Two Hand Sword", "Quiver", "Sceptre", "Spear", "Crossbow", "Staff", "Dagger",
        "One Hand Sword", "One Hand Mace", "Two Hand Mace", "Talisman", "Buckler", "Shield", "Body Armour", "Helmet", "Gloves", "Boots",
        // CLAUDE-CHOICE(shield-classes-1.0): 1.0 split "Shield" into these three (Data.ShieldClasses); "Shield" stays for game files before 1.0.
        "TowerShield", "Targe", "CrestShield",
    ];

    /// <summary>
    /// The game's mod domains used here. CLAUDE-CHOICE(domain-numbers): a fixed table of ours - the schema's ModDomains list is PoE1's, so its names do
    /// not fit PoE2's numbers; 1 and 28 are the numbers whose mods equal poe2db's item and desecrated pages (the research, 12-06) | IMPLIES: if a
    /// patch renumbers the domains, the groups empty out and the GAME DATA line's counts show it.
    /// </summary>
    public const int DomainItem = 1, DomainDesecrated = 28;

    /// <summary>
    /// The conquerors' "of Blood" suffixes of 1.0, added by a Bloodvial (Komaki's "Your Sand Disks are Vampiric" ...). Dillon 12-22 01:31 UTC: "t167 your
    /// sand disks are vampiric is missing along with other komaki modifiers"; 12-21 21:36 UTC: "also were missing the new mods from 1.0 on gear".
    /// CLAUDE-CHOICE(domain-bloodmark): 30, the number data/game/modifiers.json names "bloodmark" (its 70 rows are these suffixes, 12-22) | IMPLIES: if
    /// a patch renumbers it, the conquerors' groups empty out and the GAME DATA line's counts show it.
    /// </summary>
    public const int DomainBloodmark = 30;
    public const int GenPrefix = 1, GenSuffix = 2, GenUnique = 3, GenCorrupted = 5;

    /// <summary>The tables of each part, for GAME TABLE CHANGED: a part whose table no longer fits the schema is the last good cache's.</summary>
    static readonly string[] Core = ["Mods", "ModType", "Tags", "Stats", "BaseItemTypes", "ItemClasses"];
    static readonly string[] BonePart = ["AbyssBenchTicketTypes"];
    static readonly string[] GenesisPart = ["BrequelPassiveSubTrees", "BrequelTreePassiveUnlocks", "PassiveSkills"];
    static readonly string[] SoulTagPart = ["SoulCores", "SoulCoreStats", "SoulCoreStatCategories", "Expedition2WarpingRuneStatToTag"];
    static readonly string[] EssencePart = ["Essences", "EssenceMods", "EssenceTargetItemCategories"];
    static readonly string[] AugmentPart = ["SoulCores", "SoulCoreStats", "SoulCoreStatCategories"];
    const string BoneWhat = "the bones (Desecrated, Otherworldly)", GenesisWhat = "the Genesis Tree", SoulWhat = "the soul cores' tags (Thrud's Might ...)",
        EssenceWhat = "the essences", AugmentWhat = "the augments and bonded lines";

    /// <summary>The Genesis Tree's passive stats that unlock its minion and caster modifiers, and the tag those mods spawn by.</summary>
    static readonly Dictionary<string, string> GenesisStats = new()
    {
        ["brequel_reward_enable_minion_modifiers"] = "genesis_tree_minion",
        ["brequel_reward_enable_caster_modifiers"] = "genesis_tree_caster",
    };

    /// <summary>
    /// The command line's check of GAME TABLE CHANGED (game-mods --pretend-changed A,B): these tables are treated as no longer fitting the schema, so the
    /// last good cache's parts are shown to stand in. Empty in the app (nothing sets it there); a build with it set is not written to the cache.
    /// </summary>
    public static IReadOnlyCollection<string> PretendChanged { get; set; } = [];

    /// <summary>
    /// The command line's check of GAME DATA SHRANK (game-mods --pretend-empty Desecrated): the build leaves out every desecrated-domain mod, as a
    /// patch that moved the domain off 28 would, so the shrink check against the last cache can be seen. Empty in the app (nothing sets it there); a
    /// build with it set is never written to the cache, --accept or not.
    /// </summary>
    public static IReadOnlyCollection<string> PretendEmpty { get; set; } = [];

    [GeneratedRegex("socket_info\\s*=\\s*\"([^\"]*)\"")] private static partial Regex SocketInfo();

    sealed record RawMod(string Id, int Domain, int Gen, string Name, int Level, string Type, string[] SpawnTags, int[] SpawnWeights, string[] ImplicitTags,
        bool EssenceOnly, string[] Stats, int[] Min, int[] Max);

    /// <summary>Reads the tables and builds the data. last: the last good cache, whose parts stand in for tables that no longer fit.</summary>
    public static GameModData Build(GameTables t, GameModTexts texts, GameModData? last)
    {
        var timing = new Dictionary<string, long>();
        var sw = Stopwatch.StartNew();
        var changed = new List<string>();
        var tables = new Dictionary<string, DatTable?>();
        DatTable? Get(string name)
        {
            if (tables.TryGetValue(name, out var known)) return known;
            DatTable? tb = null;
            try
            {
                tb = t.Table(name);
                if (PretendChanged.Contains(name))
                {
                    Log.Warn($"GAME TABLE CHANGED: {name} (pretended by the command line's --pretend-changed)");
                    tb = null;
                }
                else if (!tb.Fits)
                {
                    Log.Warn($"GAME TABLE CHANGED: {name} (a row is {tb.Width} bytes in the game, {tb.SchemaWidth} in the schema {t.SchemaVersion}; a newer schema is needed: " +
                             $"put the new schema.min.json at {GameTables.PatchSchemaFile})");
                    tb = null;
                }
            }
            // An IOException (a bundle locked or missing - GameFileNotReadException) is not caught here: not read this time, never a changed table.
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or KeyNotFoundException)
            {
                Log.Warn($"GAME TABLE CHANGED: {name} ({ex.Message})");
                tb = null;
            }
            if (tb is null && !changed.Contains(name)) changed.Add(name);
            tables[name] = tb;
            return tb;
        }

        foreach (var name in Core) Get(name);
        if (Core.Any(changed.Contains))
        {
            if (last is null) throw new InvalidDataException($"the game's core tables ({string.Join(", ", Core.Where(changed.Contains))}) no longer fit the schema, and there is no earlier game data; " +
                                                             $"a newer schema is needed: put the new schema.min.json at {GameTables.PatchSchemaFile}");
            last.TablesKept = changed.ToList();
            return last;
        }
        var mods = Get("Mods")!;
        var tagIds = Strings(Get("Tags")!, "Id");
        var statIds = Strings(Get("Stats")!, "Id");
        var typeNames = Strings(Get("ModType")!, "Name");
        var bit = Get("BaseItemTypes")!;
        var classes = Get("ItemClasses")!;
        timing["tables"] = sw.ElapsedMilliseconds;

        // Every mod, decoded once.
        sw.Restart();
        string[] StatCols = ["Stat1", "Stat2", "Stat3", "Stat4", "Stat5", "Stat6", "Stat7", "Stat8"];
        var raw = new RawMod[mods.Rows];
        for (var r = 0; r < mods.Rows; r++)
        {
            var st = new List<string>(); var mn = new List<int>(); var mx = new List<int>();
            foreach (var col in StatCols)
            {
                if (mods.Ref(r, col) is not { } s || s >= statIds.Length) continue;
                var (a, b) = mods.Interval(r, col + "Value");
                st.Add(statIds[s]); mn.Add(a); mx.Add(b);
            }
            raw[r] = new RawMod(mods.Str(r, "Id"), mods.Enum(r, "Domain") ?? -1, mods.Enum(r, "GenerationType") ?? -1, mods.Str(r, "Name"), mods.I32(r, "Level"),
                mods.Ref(r, "ModType") is { } ty && ty < typeNames.Length ? typeNames[ty] : "",
                mods.Refs(r, "SpawnWeight_Tags").Select(i => Tag(tagIds, i)).ToArray(), mods.I32s(r, "SpawnWeight_Values"),
                mods.Refs(r, "ImplicitTags").Select(i => Tag(tagIds, i)).ToArray(), mods.Bool(r, mods.Named("IsEssenceOnlyModifier", "IsUnscalable")), st.ToArray(), mn.ToArray(), mx.ToArray());
        }
        var byId = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < raw.Length; i++) byId.TryAdd(raw[i].Id, i);
        timing["mods"] = sw.ElapsedMilliseconds;

        // The bases of each class in scope, with their tags (BaseItemTypes.Tags + the .it chain), and each .it file's text.
        sw.Restart();
        var itFiles = new Dictionary<string, (string? Extends, string[] Tags, string[] Remove, string Text)>(StringComparer.OrdinalIgnoreCase);
        (string? Extends, string[] Tags, string[] Remove, string Text) It(string path)
        {
            if (itFiles.TryGetValue(path, out var known)) return known;
            var rawIt = t.ReadFile(path + ".it");
            if (rawIt is null) return itFiles[path] = (null, [], [], "");
            var text = rawIt.Length >= 2 && rawIt[0] == 0xFF && rawIt[1] == 0xFE ? Encoding.Unicode.GetString(rawIt, 2, rawIt.Length - 2) : Encoding.UTF8.GetString(rawIt);
            string? ext = null; var tags = new List<string>(); var removed = new List<string>();
            foreach (var line0 in text.Split('\n'))
            {
                var line = line0.Trim();
                if (line.StartsWith("extends ", StringComparison.Ordinal)) ext = line[8..].Trim().Trim('"');
                else if (line.StartsWith("tag ", StringComparison.Ordinal) || line.StartsWith("tag=", StringComparison.Ordinal)) tags.Add(line[(line.IndexOf('=') + 1)..].Trim().Trim('"'));
                else if (line.StartsWith("remove_tag", StringComparison.Ordinal)) removed.Add(line[(line.IndexOf('=') + 1)..].Trim().Trim('"'));
            }
            return itFiles[path] = (ext is "nothing" ? null : ext, tags.ToArray(), removed.ToArray(), text);
        }
        List<string> ChainTags(string? p)
        {
            var outTags = new List<string>(); var rm = new HashSet<string>();
            for (var guard = 0; p != null && guard < 32; guard++)
            {
                var f = It(p);
                outTags.AddRange(f.Tags);
                foreach (var x in f.Remove) rm.Add(x);
                p = f.Extends;
            }
            return outTags.Where(x => !rm.Contains(x)).ToList();
        }
        string? Socket(string? p)
        {
            for (var guard = 0; p != null && guard < 32; guard++)
            {
                var f = It(p);
                var m = SocketInfo().Match(f.Text);
                if (m.Success) return m.Groups[1].Value;
                p = f.Extends;
            }
            return null;
        }

        var classIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < classes.Rows; i++) classIndex.TryAdd(classes.Str(i, "Id"), i);
        var baseName = new string[bit.Rows];
        var gameClasses = new List<GameClass>();
        var classTags = new Dictionary<int, List<string>>();
        var classSocket = new Dictionary<int, string?>();
        var basesByClass = new Dictionary<int, List<int>>();
        for (var b = 0; b < bit.Rows; b++)
        {
            baseName[b] = bit.Str(b, "Name");
            if (bit.Ref(b, "ItemClass") is { } ci) (basesByClass.TryGetValue(ci, out var l) ? l : basesByClass[ci] = []).Add(b);
        }
        foreach (var id in Scope)
        {
            if (!classIndex.TryGetValue(id, out var ci))
            {
                // The one class before 1.0 and the three since: only the side the game's files do not have is missing, and that is no news.
                var otherSide = id == "Shield" ? PoE2PriceTool.Data.ShieldClasses.Split.Any(classIndex.ContainsKey)
                    : PoE2PriceTool.Data.ShieldClasses.Split.Contains(id) && classIndex.ContainsKey("Shield");
                if (!otherSide) Log.Warn($"Game data: the item class \"{id}\" is not in the game's ItemClasses");
                continue;
            }
            var gc = new GameClass { Id = id, Name = classes.Str(ci, "Name") };
            var first = true;
            foreach (var b in basesByClass.GetValueOrDefault(ci) ?? [])
            {
                var bid = bit.Str(b, "Id");
                if (!bid.StartsWith("Metadata/Items/", StringComparison.Ordinal)) continue;
                var inherits = bit.Str(b, "InheritsFrom");
                var chain = ChainTags(inherits);
                if (first)
                {
                    // compare.js's classTags / socketInfo: the class's first base's .it chain.
                    classTags[ci] = chain;
                    classSocket[ci] = Socket(inherits);
                    first = false;
                }
                var own = bit.Refs(b, "Tags").Select(i => Tag(tagIds, i));
                gc.Bases.Add(new GameBase(baseName[b], own.Concat(chain).Distinct().ToArray()));
            }
            gameClasses.Add(gc);
        }
        timing["bases"] = sw.ElapsedMilliseconds;

        // The parts: each from its own tables; a part whose table no longer fits is the last good cache's.
        sw.Restart();
        var need = new HashSet<string>(StringComparer.Ordinal);   // essence outcome mods: entries even with no spawn weight
        var augmentEntries = new List<GameEntry>();
        bool Part(string[] partTables, string what, Action fill)
        {
            foreach (var n in partTables) Get(n);
            if (partTables.Any(changed.Contains)) return false;
            try { fill(); return true; }
            catch (Exception ex) when (ex is InvalidDataException or KeyNotFoundException or IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                Log.Warn($"GAME TABLE CHANGED: {what} not read ({ex.Message})");
                foreach (var n in partTables) if (!changed.Contains(n)) changed.Add(n);
                return false;
            }
        }
        int Ci(GameClass c) => classIndex[c.Id];

        var boneOk = Part(BonePart, BoneWhat, () =>
        {
            var tk = Get("AbyssBenchTicketTypes")!;
            foreach (var c in gameClasses)
            {
                var other = new List<string>();
                for (var r = 0; r < tk.Rows; r++)
                {
                    if (!tk.Refs(r, "UsableOnItemClasses").Contains(Ci(c))) continue;
                    if (tk.Ref(r, "Tag") is { } tg) other.Add(Tag(tagIds, tg));
                    else c.Desecrated = true;
                }
                c.OtherworldlyTags = other.Distinct().ToArray();
            }
        });
        var genesisOk = Part(GenesisPart, GenesisWhat, () =>
        {
            var sub = Get("BrequelPassiveSubTrees")!; var unl = Get("BrequelTreePassiveUnlocks")!; var ps = Get("PassiveSkills")!;
            var byTree = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (var u = 0; u < unl.Rows; u++)
            {
                if (unl.Ref(u, "Passive") is not { } p || unl.Ref(u, "Tree") is not { } tr) continue;
                foreach (var s in ps.Refs(p, "Stats"))
                    if (s < statIds.Length && GenesisStats.TryGetValue(statIds[s], out var tag))
                        (byTree.TryGetValue(sub.Str(tr, "Id"), out var set) ? set : byTree[sub.Str(tr, "Id")] = []).Add(tag);
            }
            // HYPOTHESIS (the research's): the subtree is named for the class, plural ("Rings", "Belts") - its name equals ItemClasses.Name.
            foreach (var c in gameClasses) c.GenesisTags = byTree.TryGetValue(c.Name, out var tags) ? tags.OrderBy(x => x).ToArray() : [];
        });
        var soulOk = Part(SoulTagPart, SoulWhat, () =>
        {
            var sc = Get("SoulCores")!; var scs = Get("SoulCoreStats")!; var cat = Get("SoulCoreStatCategories")!; var warp = Get("Expedition2WarpingRuneStatToTag")!;
            var warpTag = new Dictionary<int, string>();
            for (var w = 0; w < warp.Rows; w++)
                if (warp.Ref(w, "Stat") is { } s && warp.Ref(w, "Tag") is { } tg) warpTag[s] = Tag(tagIds, tg);
            foreach (var c in gameClasses)
            {
                var list = new List<SoulCoreTag>();
                for (var r = 0; r < scs.Rows; r++)
                    foreach (var s in scs.Refs(r, "Stats"))
                    {
                        if (!warpTag.TryGetValue(s, out var tag) || scs.Ref(r, "StatCategory") is not { } k) continue;
                        if (!CategoryFits(cat, k, Ci(c), classTags.GetValueOrDefault(Ci(c)) ?? [], classSocket.GetValueOrDefault(Ci(c)), c.Id, game: true)) continue;
                        list.RemoveAll(x => x.Tag == tag);   // compare.js keeps the last row's name per tag
                        list.Add(new SoulCoreTag(tag, CoreName(sc, scs, r, bit, baseName)));
                    }
                c.SoulCoreTags = list;
            }
        });
        var essenceOk = Part(EssencePart, EssenceWhat, () =>
        {
            var es = Get("Essences")!; var em = Get("EssenceMods")!; var tc = Get("EssenceTargetItemCategories")!;
            foreach (var c in gameClasses)
            {
                var list = new List<EssenceRef>();
                for (var r = 0; r < em.Rows; r++)
                {
                    if (em.Ref(r, "TargetItemCategory") is not { } k || !tc.Refs(k, "ItemClasses").Contains(Ci(c)) || em.Ref(r, "Essence") is not { } e) continue;
                    var outs = em.Refs(r, "OutcomeMods");
                    if (outs.Length == 0) outs = em.Ref(r, "Mod") is { } m1 ? [m1] : em.Ref(r, "DisplayMod") is { } m2 ? [m2] : [];
                    var name = es.Ref(e, "BaseItemType") is { } eb && eb < baseName.Length ? baseName[eb] : "";
                    var perfect = es.I32(e, "Tier") >= 1;
                    foreach (var m in outs)
                        if (m < raw.Length)
                        {
                            list.Add(new EssenceRef(raw[m].Id, name, perfect));
                            need.Add(raw[m].Id);
                        }
                }
                c.Essences = list;
            }
        });
        var augmentOk = Part(AugmentPart, AugmentWhat, () =>
        {
            var sc = Get("SoulCores")!; var scs = Get("SoulCoreStats")!; var cat = Get("SoulCoreStatCategories")!;
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            var rowEntry = new Dictionary<(int Row, bool Bonded), string>();
            for (var r = 0; r < scs.Rows; r++)
                foreach (var bonded in new[] { false, true })
                {
                    var st = scs.Refs(r, bonded ? "BondedStats" : "Stats");
                    if (st.Length == 0) continue;
                    var values = scs.I32s(r, bonded ? "BondedStatsValues" : "StatsValues");
                    var name = CoreName(sc, scs, r, bit, baseName);
                    var category = scs.Ref(r, "StatCategory") is { } k ? cat.Str(k, "Id") : "";
                    var id = $"{(bonded ? "Bonded" : "Augment")}:{name}:{category}";
                    var n = ids[id] = ids.GetValueOrDefault(id) + 1;
                    if (n > 1) id += ":" + n;
                    var stats = st.Where(s => s < statIds.Length).Select(s => statIds[s]).ToArray();
                    var v = stats.Select((_, i) => i < values.Length ? values[i] : 0).ToArray();
                    augmentEntries.Add(new GameEntry
                    {
                        Id = id, Name = name, Level = scs.Ref(r, "SoulCore") is { } core ? sc.I32(core, "RequiredLevel") : 0, Type = category,
                        Stats = stats, Min = v, Max = v, SocketBound = scs.Ref(r, "SoulCore") is { } boundCore && sc.Bool(boundCore, "IsSocketBound"),
                    });
                    rowEntry[(r, bonded)] = id;
                }
            foreach (var c in gameClasses)
            {
                c.Augments.Clear(); c.Bonded.Clear();
                foreach (var ((r, bonded), id) in rowEntry)
                {
                    if (scs.Ref(r, "StatCategory") is not { } k) continue;
                    if (!CategoryFits(cat, k, Ci(c), classTags.GetValueOrDefault(Ci(c)) ?? [], classSocket.GetValueOrDefault(Ci(c)), c.Id, game: false)) continue;
                    (bonded ? c.Bonded : c.Augments).Add(id);
                }
            }
        });
        timing["parts"] = sw.ElapsedMilliseconds;

        // The entries: every item or desecrated mod that can roll somewhere (a weight above 0), Orb of Sacrifice's upgrades, the essences' outcomes,
        // and the augments' rows - each with its lines' text.
        sw.Restart();
        var entries = new List<GameEntry>();
        foreach (var m in raw)
        {
            var keep = need.Contains(m.Id) || m.SpawnWeights.Any(w => w > 0) && m.Domain switch
            {
                DomainItem => m.Gen is GenPrefix or GenSuffix or GenCorrupted || m.Gen == GenUnique && IsSacrifice(m, raw, byId),
                DomainDesecrated => m.Gen is GenPrefix or GenSuffix,
                DomainBloodmark => m.Gen is GenPrefix or GenSuffix,
                _ => false,
            };
            if (!keep) continue;
            entries.Add(new GameEntry
            {
                Id = m.Id, Domain = m.Domain, Gen = m.Gen, Name = m.Name, Level = m.Level, Type = m.Type, SpawnTags = m.SpawnTags, SpawnWeights = m.SpawnWeights,
                ImplicitTags = m.ImplicitTags, EssenceOnly = m.EssenceOnly, Stats = m.Stats, Min = m.Min, Max = m.Max,
                Lines = texts.LinesFor(m.Id, m.Stats, m.Min, m.Max),
            });
        }
        foreach (var a in augmentEntries)
        {
            a.Lines = texts.LinesFor(null, a.Stats, a.Min, a.Max);
            entries.Add(a);
        }
        if (PretendEmpty.Contains("Desecrated", StringComparer.OrdinalIgnoreCase))
        {
            var n = entries.RemoveAll(e => e.Domain == DomainDesecrated);
            Log.Warn($"Game data: {n} desecrated-domain mods left out (pretended by the command line's --pretend-empty Desecrated)");
        }
        timing["texts"] = sw.ElapsedMilliseconds;

        var data = new GameModData
        {
            Schema = t.SchemaVersion, BuiltUtc = DateTime.UtcNow, Entries = entries, Classes = gameClasses, TablesKept = changed.ToList(),
            RenderChecked = texts.RenderChecked, RenderEqual = texts.RenderEqual, Timing = timing,
        };
        // Parts whose tables no longer fit: the last good cache's, with the entries they name - or, with no earlier cache, named as not read (the
        // build is then not cached, so the next launch reads the tables again).
        if (last is null)
            foreach (var (ok, what) in new[] { (boneOk, BoneWhat), (genesisOk, GenesisWhat), (soulOk, SoulWhat), (essenceOk, EssenceWhat), (augmentOk, AugmentWhat) })
                if (!ok) data.PartsNotRead.Add(what);
        if (last != null && changed.Count > 0)
        {
            var have = entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            var lastEntries = last.Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
            void Bring(IEnumerable<string> ids)
            {
                foreach (var id in ids)
                    if (have.Add(id) && lastEntries.TryGetValue(id, out var e)) entries.Add(e);
            }
            foreach (var c in gameClasses)
            {
                if (last.Classes.FirstOrDefault(x => x.Id == c.Id) is not { } old) continue;
                if (!boneOk) { c.Desecrated = old.Desecrated; c.OtherworldlyTags = old.OtherworldlyTags; }
                if (!genesisOk) c.GenesisTags = old.GenesisTags;
                if (!soulOk) c.SoulCoreTags = old.SoulCoreTags;
                if (!essenceOk) { c.Essences = old.Essences; Bring(old.Essences.Select(x => x.Mod)); }
                if (!augmentOk) { c.Augments = old.Augments; c.Bonded = old.Bonded; Bring(old.Augments.Concat(old.Bonded)); }
            }
        }
        return data;
    }

    /// <summary>Orb of Sacrifice's upgrades: the item domain's unique-generation mods tagged upgraded_corruption_mod, except those whose "Corruption..."
    /// partner lives in another domain (the 7 jewel ones, domain 11) - compare.js's corruption_upgrade.</summary>
    static bool IsSacrifice(RawMod m, RawMod[] raw, Dictionary<string, int> byId)
    {
        if (!m.ImplicitTags.Contains("upgraded_corruption_mod")) return false;
        var at = m.Id.IndexOf("CorruptionUpgrade", StringComparison.Ordinal);
        if (at < 0) return true;
        var partner = m.Id[..at] + "Corruption" + m.Id[(at + "CorruptionUpgrade".Length)..];
        return !byId.TryGetValue(partner, out var p) || raw[p].Domain == DomainItem;
    }

    /// <summary>
    /// Does a SoulCoreStatCategories row cover this class? Its own class list, else (three categories list none - HYPOTHESIS, the research's reading,
    /// from the class's .it tags): "All" = every class whose .it socket_info does not start "0:" (jewellery and quivers have no rune sockets);
    /// "Martial Weapon" = classes tagged weapon, not Wand / Staff / Sceptre; "Armour" = classes tagged armour.
    /// game: the soul cores' tag groups (Thrud's Might ...) read every category starting "Martial" so - compare.js's 'game' reading, whose counts were
    /// compared; the augments themselves read only "Martial Weapon" so - its 'poe2db' reading, whose counts equal poe2db's.
    /// </summary>
    static bool CategoryFits(DatTable cat, int k, int ci, List<string> tags, string? socket, string classId, bool game)
    {
        if (cat.Refs(k, "TargetItemClasses").Contains(ci)) return true;
        var id = cat.Str(k, "Id");
        if (id == "All") return !(socket ?? "0:").StartsWith("0:", StringComparison.Ordinal);
        if (game ? id.StartsWith("Martial", StringComparison.Ordinal) : id == "Martial Weapon")
            return tags.Contains("weapon") && !CasterClasses.Contains(classId);
        if (id == "Armour") return tags.Contains("armour");
        return false;
    }

    static readonly string[] CasterClasses = ["Wand", "Staff", "Sceptre"];

    static string CoreName(DatTable sc, DatTable scs, int row, DatTable bit, string[] baseName) =>
        scs.Ref(row, "SoulCore") is { } core && sc.Ref(core, "BaseItemType") is { } b && b < baseName.Length ? baseName[b] : "";

    static string Tag(string[] tagIds, int i) => i < tagIds.Length ? tagIds[i] : "";

    static string[] Strings(DatTable t, string col)
    {
        var a = new string[t.Rows];
        for (var i = 0; i < t.Rows; i++) a[i] = t.Str(i, col);
        return a;
    }
}
