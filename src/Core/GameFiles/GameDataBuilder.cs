using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// Builds the Compendium's five data sets from the game's own files, in one pass over one open index (GameData runs it and writes the files). The
/// tables, columns and rules are the game-data spec's (scratchpad game_data_spec.md, 12-06), each read through GameTables / DatTable (read-only,
/// shared) and every text through GameStatTexts. Dillon 12-06 10:04: "pretty much everything else I'd love to pull from the game, like the list of
/// uniques, and like the lists of modifiers and all that, all of it, the tags that are on them."
/// A data set whose tables no longer fit the schema (or cannot be read) is not built - its last file stays (GameData), and the run says so.
/// </summary>
public static partial class GameDataBuilder
{
    /// <summary>
    /// The game's mod domains and generation types by number (the spec's table 1.4, every one of the 16,911 mods' numbers checked against RePoE's
    /// names). CLAUDE-CHOICE(domain-names): a fixed table in the code (the schema's ModDomains / ModGenerationType enums are PoE1's); a number not in it
    /// shows as "domain n" / "generation n" | IMPLIES: a patch that adds a domain shows its mods as "domain n" until a line is added here.
    /// CLAUDE-CHOICE(domain-names-1.0): 1.0 put two new domains at 29-30 and moved every later one up by two (checked 12-11 by the same mod ids in the
    /// 0.5 and 1.0 data: expedition_relic 29->31, sentinel 31->33, memory_line 32->34, tablet 34->36, ultimatum_key 35->37, vault_key 36->38,
    /// incursion_limb 37->39); 1-28 did not move. The table is 1.0's numbering only - no 0.5 game is left to read. The new names: 29 "reforged" (the
    /// ReforgedPrefix/Suffix placeholders, no lines), 30 "bloodmark" (the Conquerors' reforging mods - the game's own word, "Cannot have more than 1
    /// Bloodmark modifier."), 40 "assassin_coin" (Prospero's Coin, the game's class AssassinCoin) | IMPLIES: a patch that moves them again mislabels
    /// them until this table is checked again (the release-day run's "domain n" lines show a new number, not a moved one).
    /// </summary>
    public static readonly Dictionary<int, string> DomainNames = new()
    {
        [1] = "item", [2] = "flask", [3] = "monster", [4] = "chest", [5] = "strongbox", [6] = "area", [8] = "sanctum_relic", [10] = "crafted", [11] = "misc",
        [12] = "atlas", [13] = "leaguestone", [15] = "map_device", [16] = "dummy", [18] = "delve_area", [19] = "synthesis_a", [20] = "synthesis_globals",
        [21] = "synthesis_bonus", [22] = "affliction_jewel", [23] = "heist_area", [24] = "heist_npc", [25] = "heist_trinket", [27] = "veiled",
        [28] = "desecrated", [29] = "reforged", [30] = "bloodmark", [31] = "expedition_relic", [33] = "sentinel", [34] = "memory_line", [36] = "tablet",
        [37] = "ultimatum_key", [38] = "vault_key", [39] = "incursion_limb", [40] = "assassin_coin",
    };

    public static readonly Dictionary<int, string> GenerationNames = new()
    {
        [1] = "prefix", [2] = "suffix", [3] = "unique", [4] = "nemesis", [5] = "corrupted", [6] = "bloodlines", [7] = "torment", [8] = "tempest",
        [9] = "talisman", [11] = "essence", [13] = "bestiary", [14] = "delve_area", [15] = "synthesis_a", [16] = "synthesis_globals",
        [17] = "synthesis_bonus", [18] = "blight", [20] = "monster_affliction", [23] = "expedition_logbook", [26] = "scourge_gimmick", [33] = "instilled",
        [34] = "azmeri_empowered_monster",
    };

    /// <summary>
    /// Which stat description file words which domain's mods. CLAUDE-CHOICE(description-file-per-domain): the spec's verified mapping - monster 3,
    /// area 6 and map_device 15, tablet 34, sanctum_relic 8 to their own files, every other domain to stat_descriptions.csd | IMPLIES: chest, atlas,
    /// sentinel and heist mods (the spec's untested HYPOTHESIS files) are worded by stat_descriptions.csd, and their stats it lacks are hiddenStats.
    /// </summary>
    static string DescriptionFile(int domain) => "data/statdescriptions/" + domain switch
    {
        3 => "monster_stat_descriptions",
        6 or 15 => "map_stat_descriptions",
        34 => "tablet_stat_descriptions",
        8 => "sanctum_relic_stat_descriptions",
        _ => "stat_descriptions",
    } + ".csd";

    /// <summary>
    /// CLAUDE-CHOICE(ivi-prefix-read): ItemVisualIdentity may be wider in the game than in the schema (992 against 968 bytes a row today); only its Id
    /// and DDSFile (its first columns) are read | IMPLIES: if a patch moves those columns, the art paths read wrong until the schema catches up - the
    /// TABLE FITS line names the table as wider every run.
    /// </summary>
    static readonly HashSet<string> AllowWider = new(StringComparer.Ordinal) { "ItemVisualIdentity" };

    /// <summary>What one run built: each set (null when not built, with why in NotBuilt), its counts, the check lines and the timings.</summary>
    public sealed class Result
    {
        public ModifiersFile? Modifiers { get; set; }
        public BasesFile? Bases { get; set; }
        public UniquesFile? Uniques { get; set; }
        public SkillsFile? Skills { get; set; }
        public AreasFile? Areas { get; set; }
        public KeywordsFile? Keywords { get; set; }
        public Dictionary<string, string> NotBuilt { get; } = [];
        public Dictionary<string, Dictionary<string, int>> Counts { get; } = [];
        public List<string> Checks { get; } = [];
        public Dictionary<string, long> TimingsMs { get; } = [];
        /// <summary>stat_descriptions.csd as this run parsed it (or was given it), for GameFileBuilds.Share; the caller drops it after sharing, so the
        /// parse is freed with the build.</summary>
        public GameStatTexts? StatTexts { get; set; }
    }

    /// <summary>A table that no longer fits the schema, or is not in the game: the data set that needs it is not built.</summary>
    sealed class TableChangedException(string message) : Exception(message);

    /// <summary>The tables of one run, each read once and shared by the builders; which fit and which do not.</summary>
    sealed class Tables(GameTables t)
    {
        readonly Dictionary<string, DatTable?> _read = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> _why = new(StringComparer.Ordinal);
        public GameTables Game => t;
        public List<string> Wider { get; } = [];

        /// <summary>A table the set cannot do without: throws TableChangedException when it does not fit or is not there.</summary>
        public DatTable Need(string name) => Opt(name) ?? throw new TableChangedException($"GAME TABLE CHANGED: {name} ({_why[name]})");

        /// <summary>A table the set can do without (its fields stay empty): null when it does not fit or is not there.</summary>
        public DatTable? Opt(string name)
        {
            if (_read.TryGetValue(name, out var known)) return known;
            DatTable? tb = null;
            try
            {
                tb = t.Table(name);
                if (!tb.Fits)
                {
                    if (AllowWider.Contains(name) && tb.Width > tb.SchemaWidth) Wider.Add($"{name} ({tb.Width} bytes a row in the game, {tb.SchemaWidth} in the schema; allowed)");
                    else
                    {
                        _why[name] = $"a row is {tb.Width} bytes in the game, {tb.SchemaWidth} in the schema {t.SchemaVersion}";
                        tb = null;
                    }
                }
            }
            // A locked bundle (GameFileNotReadException, an IOException) is not caught here: the set that asked is not built this time.
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or KeyNotFoundException)
            {
                _why[name] = ex.Message;
            }
            _read[name] = tb;
            return tb;
        }

        public int ReadCount => _read.Count;
        public int FitCount => _read.Values.Count(x => x != null);
        public IEnumerable<string> Changed => _why.Select(kv => $"{kv.Key} ({kv.Value})");
    }

    /// <summary>Builds every set from one open index. repoeMods: RePoE's mods file for the RENDER CHECK (null or missing: the check is not run).
    /// gameFolder: the game's folder, for the AREAS check's log codes. statTexts: stat_descriptions.csd already parsed from these game files (the
    /// modifier picker's build of the same sitting, GameFileBuilds), else null and it is read here. pob2: Path of Building 2's unique files as found
    /// before the gate (GameData), else null and they are found here without a fetch.</summary>
    public static Result Build(GameTables t, string? repoeMods, string? gameFolder, GameStatTexts? statTexts = null, Pob2Uniques.Found? pob2 = null)
    {
        var res = new Result();
        var tb = new Tables(t);
        var ctx = new Context(tb);
        if (statTexts != null) ctx.Seed(GameStatTexts.FilePath, statTexts);
        void Step(string name, Action build)
        {
            var sw = Stopwatch.StartNew();
            try { build(); }
            catch (Exception ex) when (ex is TableChangedException or GameFileNotReadException or InvalidDataException or KeyNotFoundException
                                           or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                res.NotBuilt[name] = ex is TableChangedException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            }
            res.TimingsMs[name] = sw.ElapsedMilliseconds;
        }
        Step("modifiers", () => res.Modifiers = Modifiers(ctx, res, repoeMods));
        Step("bases", () => res.Bases = Bases(ctx, res));
        Step("uniques", () => res.Uniques = Uniques(ctx, res, pob2));
        Step("skills", () => res.Skills = Skills(ctx, res));
        Step("areas", () => res.Areas = Areas(ctx, res, gameFolder));
        Step("keywords", () => res.Keywords = Keywords(ctx, res));
        res.Checks.Insert(0, $"TABLE FITS: {tb.FitCount} of {tb.ReadCount}" + (tb.Changed.Any() ? $"; GAME TABLE CHANGED: {string.Join("; ", tb.Changed)}" : "") +
                             (tb.Wider.Count > 0 ? $"; wider: {string.Join("; ", tb.Wider)}" : ""));
        foreach (var (name, why) in res.NotBuilt) res.Checks.Add($"NOT BUILT: {name} - {why}");
        res.StatTexts = ctx.Parsed(GameStatTexts.FilePath);
        return res;
    }

    /// <summary>What several sets share: the common tables decoded once, the stat description files, each mod's rendered lines.</summary>
    sealed class Context(Tables tables)
    {
        public Tables T { get; } = tables;
        readonly Dictionary<string, GameStatTexts?> _files = new(StringComparer.Ordinal);
        string[]? _tagIds, _statIds, _classIds, _classNames;
        Mod?[]? _mods;
        public Dictionary<string, int> Unknown { get; } = new(StringComparer.Ordinal);
        public HashSet<string> NoDescription { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ItemNoDescription { get; } = new(StringComparer.Ordinal);
        public HashSet<string> FilesMissing { get; } = new(StringComparer.Ordinal);

        public string[] TagIds => _tagIds ??= Strings(T.Need("Tags"), "Id");
        public string[] StatIds => _statIds ??= Strings(T.Need("Stats"), "Id");
        public string[] ClassIds => _classIds ??= Strings(T.Need("ItemClasses"), "Id");
        public string[] ClassNames => _classNames ??= Strings(T.Need("ItemClasses"), "Name");
        public string Tag(int i) => i < TagIds.Length ? TagIds[i] : "";

        /// <summary>The value -> name of the lookup handlers that can be named today (mod_value_to_item_class: ItemClasses' row).</summary>
        public string? Lookup(string handler, int v) => handler == "mod_value_to_item_class" && v >= 0 && v < ClassNames.Length ? ClassNames[v] : null;

        /// <summary>A description file parsed elsewhere from the same game files, used in place of reading it again.</summary>
        public void Seed(string file, GameStatTexts texts) => _files[file] = texts;

        /// <summary>A description file as this run has it (read or seeded), or null.</summary>
        public GameStatTexts? Parsed(string file) => _files.GetValueOrDefault(file);

        public GameStatTexts? Texts(string file)
        {
            if (!_files.ContainsKey(file) && GameStatTexts.LoadFile(T.Game, file, _files) is null) FilesMissing.Add(file);
            return _files.GetValueOrDefault(file);
        }

        /// <summary>A Mods row decoded and its lines rendered, once (the modifiers set and the bases' implicits share it).</summary>
        public Mod ModAt(int row)
        {
            var mods = T.Need("Mods");
            _mods ??= new Mod?[mods.Rows];
            if (_mods[row] is { } known) return known;
            var stats = new List<StatRoll>();
            for (var k = 1; k <= 8; k++)
            {
                if (mods.Ref(row, "Stat" + k) is not { } s || s >= StatIds.Length) continue;
                var (a, b) = mods.Interval(row, $"Stat{k}Value");
                stats.Add(new StatRoll(StatIds[s], a, b));
            }
            var domain = mods.Enum(row, "Domain") ?? -1;
            var file = DescriptionFile(domain);
            var texts = Texts(file);
            GameStatTexts.Rendered r;
            if (texts is null) r = new([], [], stats.Select(s => s.Id).ToList(), [$"the game's {file} not read"]);
            else r = texts.Render(stats.Select(s => s.Id).ToArray(), stats.Select(s => s.Min).ToArray(), stats.Select(s => s.Max).ToArray(), Lookup, Unknown);
            foreach (var h in r.Hidden)
            {
                NoDescription.Add(h);
                if (domain == 1) ItemNoDescription.Add(h);
            }
            return (_mods[row] = new Mod(mods.Str(row, "Id"), domain, mods.Enum(row, "GenerationType") ?? -1, stats, r))!;
        }
    }

    sealed record Mod(string Id, int Domain, int Gen, List<StatRoll> Stats, GameStatTexts.Rendered Text);

    // ---- (a) modifiers ------------------------------------------------------------------------------------------------------------------------------

    static ModifiersFile Modifiers(Context c, Result res, string? repoeMods)
    {
        var mods = c.T.Need("Mods");
        var tags = c.T.Need("Tags");
        var types = Strings(c.T.Need("ModType"), "Name");
        var families = Strings(c.T.Need("ModFamily"), "Id");
        var file = new ModifiersFile
        {
            Format = GameData.Format,
            Domains = DomainNames.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            GenerationTypes = GenerationNames.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        };
        var usedTags = new HashSet<int>();
        List<string> TagList(int[] rows)
        {
            usedTags.UnionWith(rows);
            return rows.Select(c.Tag).ToList();
        }
        List<TagWeight> Weights(int[] tagRows, int[] values)
        {
            usedTags.UnionWith(tagRows);
            return tagRows.Select((t, i) => new TagWeight(c.Tag(t), i < values.Length ? values[i] : 0)).ToList();
        }
        for (var r = 0; r < mods.Rows; r++)
        {
            var m = c.ModAt(r);
            var spawn = Weights(mods.Refs(r, "SpawnWeight_Tags"), mods.I32s(r, "SpawnWeight_Values"));
            file.Mods.Add(new ModInfo
            {
                Id = m.Id,
                Name = mods.Str(r, "Name"),
                Domain = DomainNames.TryGetValue(m.Domain, out var dn) ? dn : $"domain {m.Domain}",
                Generation = GenerationNames.TryGetValue(m.Gen, out var gn) ? gn : $"generation {m.Gen}",
                Type = mods.Ref(r, "ModType") is { } ty && ty < types.Length ? types[ty] : "",
                Families = mods.Refs(r, "Families").Where(f => f < families.Length).Select(f => families[f]).ToList(),
                Level = mods.I32(r, "Level"),
                MaxLevel = mods.I32(r, "MaxLevel"),
                Tags = TagList(mods.Refs(r, "ImplicitTags")),
                AddsTags = TagList(mods.Refs(r, "Tags")),
                EssenceOnly = mods.Bool(r, mods.Named("IsEssenceOnlyModifier", "IsUnscalable")),
                Spawn = spawn,
                GenerationWeights = Weights(mods.Refs(r, "GenerationWeight_Tags"), mods.I32s(r, "GenerationWeight_Values")),
                Rolls = spawn.Any(s => s.Weight > 0),
                Stats = m.Stats,
                Lines = m.Text.Lines,
                Markup = m.Text.Markup,
                HiddenStats = m.Text.Hidden,
                Note = string.Join("; ", m.Text.Notes.Distinct()),
            });
        }
        file.Tags = usedTags.Where(i => i < tags.Rows).Select(i => new TagInfo(c.Tag(i), tags.Str(i, "DisplayString"))).OrderBy(x => x.Id, StringComparer.Ordinal).ToList();

        var item = file.Mods.Where(m => m.Domain == "item").ToList();
        res.Counts["modifiers"] = new()
        {
            ["rows"] = file.Mods.Count,
            ["item"] = item.Count,
            ["itemPrefix"] = item.Count(m => m.Generation == "prefix"),
            ["itemSuffix"] = item.Count(m => m.Generation == "suffix"),
            ["itemUnique"] = item.Count(m => m.Generation == "unique"),
            ["itemCorrupted"] = item.Count(m => m.Generation == "corrupted"),
            ["desecrated"] = file.Mods.Count(m => m.Domain == "desecrated"),
            ["bloodmark"] = file.Mods.Count(m => m.Domain == "bloodmark"),
            ["rolls"] = file.Mods.Count(m => m.Rolls),
            ["withLines"] = file.Mods.Count(m => m.Lines.Count > 0),
            ["marked"] = file.Mods.Count(m => m.Note.Length > 0),
            ["tags"] = file.Tags.Count,
        };
        res.Checks.Add(RenderCheck(file, repoeMods));
        var unnamed = file.Mods.Where(m => m.Domain.StartsWith("domain ", StringComparison.Ordinal)).GroupBy(m => m.Domain).ToList();
        res.Checks.Add("UNNAMED DOMAINS: " + (unnamed.Count == 0 ? "none" : string.Join(", ", unnamed.Select(g => $"{g.Key} x {g.Count()} (e.g. {g.First().Id})"))));
        res.Checks.Add("UNKNOWN HANDLERS: " + (c.Unknown.Count == 0 ? "none" : string.Join(", ", c.Unknown.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x {kv.Value}"))));
        res.Checks.Add($"NO DESCRIPTION: {c.NoDescription.Count} stats, {c.ItemNoDescription.Count} of them on item-domain mods (listed in their mods' hiddenStats)" +
                       (c.FilesMissing.Count > 0 ? $"; FILES NOT IN THE GAME: {string.Join(", ", c.FilesMissing)}" : ""));
        return file;
    }

    /// <summary>
    /// RENDER CHECK: the item-domain mods' lines against RePoE's (made from the same files) - RePoE's high-low ranges put low-high and every line trimmed
    /// before comparing. Below 99% the first 20 that differ are named.
    /// </summary>
    static string RenderCheck(ModifiersFile file, string? repoeMods)
    {
        if (repoeMods is null || !File.Exists(repoeMods)) return "RENDER CHECK: not run (no RePoE mods file in data/cache)";
        try
        {
            using var s = GameTables.OpenShared(repoeMods);
            using var doc = JsonDocument.Parse(s);
            var root = doc.RootElement;
            static string Norm(IEnumerable<string> lines) => string.Join("\n", lines.Select(l => GameModTexts.AscendingRanges(l.Trim())).Where(l => l.Length > 0));
            int compared = 0, equal = 0;
            var differ = new List<string>();
            foreach (var m in file.Mods)
            {
                if (m.Domain != "item" || !root.TryGetProperty(m.Id, out var r) || !r.TryGetProperty("text", out var tx) || tx.ValueKind != JsonValueKind.String) continue;
                var want = Norm(ItemMod.StripMarkup(WebUtility.HtmlDecode(tx.GetString() ?? "")).Split('\n'));
                if (want.Length == 0) continue;
                compared++;
                var got = Norm(m.Lines);
                if (got == want) equal++;
                else if (differ.Count < 20) differ.Add($"{m.Id}: \"{got.Replace("\n", " | ")}\" against RePoE's \"{want.Replace("\n", " | ")}\"");
            }
            var line = $"RENDER CHECK: {equal} of {compared} item-domain mods equal RePoE's lines";
            return compared > 0 && equal < compared * 0.99 ? line + " - BELOW 99%; the first that differ: " + string.Join("; ", differ) : line;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return $"RENDER CHECK: not run (RePoE's mods file not read: {ex.Message})";
        }
    }

    // ---- bases ------------------------------------------------------------------------------------------------------------------------------------

    static BasesFile Bases(Context c, Result res)
    {
        var bit = c.T.Need("BaseItemTypes");
        var classes = c.T.Need("ItemClasses");
        var categories = c.T.Opt("ItemClassCategories");
        var ivi = c.T.Opt("ItemVisualIdentity");
        var reqs = c.T.Opt("AttributeRequirements");
        var req = new Dictionary<int, Requirements>();
        if (reqs != null)
            for (var r = 0; r < reqs.Rows; r++)
                if (reqs.Ref(r, "BaseItemType") is { } b) req[b] = new Requirements(reqs.I32(r, "ReqStr"), reqs.I32(r, "ReqDex"), reqs.I32(r, "ReqInt"));
        var modRows = c.T.Need("Mods").Rows;
        var weaponRows = WeaponRows(c, res);
        var it = new ItFiles(c.T.Game);
        var file = new BasesFile { Format = GameData.Format };
        var usedClasses = new SortedSet<int>();
        // CLAUDE-CHOICE(bases-scope): every base under Metadata/Items/ with a name (the spec's 5,072), not only the price tool's 24 classes | IMPLIES:
        // gems, currency, maps and quest items are bases here too; the Compendium filters by class.
        for (var b = 0; b < bit.Rows; b++)
        {
            var id = bit.Str(b, "Id");
            var name = bit.Str(b, "Name");
            if (!id.StartsWith("Metadata/Items/", StringComparison.Ordinal) || name.Length == 0) continue;
            var ci = bit.Ref(b, "ItemClass");
            if (ci is { } k && k < classes.Rows) usedClasses.Add(k);
            var implicits = bit.Refs(b, "Implicit_Mods").Where(m => m < modRows).Select(c.ModAt).ToList();
            file.Bases.Add(new BaseInfo
            {
                Id = id,
                Name = name,
                Class = ci is { } k2 && k2 < c.ClassIds.Length ? c.ClassIds[k2] : "",
                DropLevel = bit.I32(b, "DropLevel"),
                Tags = bit.Refs(b, "Tags").Select(c.Tag).Concat(it.ChainTags(bit.Str(b, "InheritsFrom"))).Distinct().ToList(),
                Implicits = implicits.Select(m => m.Id).ToList(),
                ImplicitLines = implicits.SelectMany(m => m.Text.Lines).ToList(),
                Art = ivi != null && bit.Ref(b, "ItemVisualIdentity") is { } v && v < ivi.Rows ? ivi.Str(v, "DDSFile") : "",
                Requirements = req.GetValueOrDefault(b) ?? new Requirements(0, 0, 0),
                Weapon = weaponRows.TryGetValue(b, out var w) ? WeaponOf(w, implicits) : null,
            });
        }
        foreach (var k in usedClasses)
            file.Classes.Add(new ClassInfo(classes.Str(k, "Id"), classes.Str(k, "Name"),
                categories != null && classes.Ref(k, "ItemClassCategory") is { } cat && cat < categories.Rows ? categories.Str(cat, "Text") : ""));
        res.Counts["bases"] = new()
        {
            ["rows"] = file.Bases.Count,
            ["classes"] = file.Classes.Count,
            ["withTags"] = file.Bases.Count(x => x.Tags.Count > 0),
            ["withImplicits"] = file.Bases.Count(x => x.Implicits.Count > 0),
            ["withWeapon"] = file.Bases.Count(x => x.Weapon is not null),
            ["itFiles"] = it.Count,
        };
        // CLASSES OUTSIDE THE SCOPE: a class of armour or weapon bases that the modifier catalogue's scope does not name - how 1.0's shield split was
        // found (12-11). CLAUDE-CHOICE(scope-check-known-out): axes, claws and flails (his 12-05 "Axes, flails, and claws don't exist") and traps (not
        // in his 12-06 scope) are the ones left out on purpose and are named apart.
        var knownOut = new HashSet<string>(["One Hand Axe", "Two Hand Axe", "Claw", "Flail", "TrapTool"], StringComparer.Ordinal);
        var scope = new HashSet<string>(GameModBuilder.Scope, StringComparer.Ordinal);
        var outside = file.Bases.Where(x => x.Class.Length > 0 && !scope.Contains(x.Class) && x.Tags.Any(t => t is "armour" or "weapon"))
            .GroupBy(x => x.Class).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        var news = outside.Where(g => !knownOut.Contains(g.Key)).ToList();
        res.Checks.Add("CLASSES OUTSIDE THE SCOPE: " + (news.Count == 0 ? "none new" : "NEW - " + string.Join(", ", news.Select(g => $"{g.Key} x {g.Count()} (e.g. {g.First().Name})")))
                       + $" (left out on purpose: {string.Join(", ", outside.Where(g => knownOut.Contains(g.Key)).Select(g => g.Key))})");
        return file;
    }

    /// <summary>WeaponTypes by base row: the damage, the critical hit chance (500 = 5%), the attack time and the reload time (ms). Empty, with a check
    /// line, when the table or a column of it is not there, so the bases are built without their weapon numbers.</summary>
    static Dictionary<int, (int Min, int Max, double Crit, int AttackMs, int ReloadMs)> WeaponRows(Context c, Result res)
    {
        var rows = new Dictionary<int, (int, int, double, int, int)>();
        if (c.T.Opt("WeaponTypes") is not { } t)
        {
            res.Checks.Add("WEAPON NUMBERS: none - the game's WeaponTypes table was not read");
            return rows;
        }
        try
        {
            for (var r = 0; r < t.Rows; r++)
                if (t.Ref(r, "BaseItemType") is { } b)
                    rows[b] = (t.I32(r, "DamageMin"), t.I32(r, "DamageMax"), t.I32(r, "CritChance") / 100.0, t.I32(r, "Speed"), t.I32(r, "ReloadTime"));
        }
        catch (KeyNotFoundException ex)
        {
            res.Checks.Add($"WEAPON NUMBERS: none - {ex.Message}");
            return [];
        }
        return rows;
    }

    /// <summary>
    /// A weapon base's numbers, its damage split by type: the table gives one range, and a base that deals another type carries a hidden implicit stat -
    /// a share of it ("local_weapon_implicit_hidden_%_base_damage_is_fire" 35: Infernal Crossbow) or damage added to it
    /// ("local_weapon_implicit_hidden_added_minimum_lightning_damage" 1, "..._maximum_..." 100: Bolting Quarterstaff).
    /// CLAUDE-CHOICE(base-damage-split): a share is taken rounded down and the rest stays physical, so the parts add up to the table's range (Path of
    /// Building 2 rounds both down: 11-45 and 11-45 of Striking Spear's old 23-91, here 12-46 and 11-45) | IMPLIES: a part can be 1 off the game's own box.
    /// Null for a row with no damage at all.
    /// </summary>
    static WeaponInfo? WeaponOf((int Min, int Max, double Crit, int AttackMs, int ReloadMs) w, List<Mod> implicits)
    {
        const string Share = "local_weapon_implicit_hidden_%_base_damage_is_", AddedMin = "local_weapon_implicit_hidden_added_minimum_", AddedMax = "local_weapon_implicit_hidden_added_maximum_";
        static string KindOf(string id, string start) => id[start.Length..] is var k && k.EndsWith("_damage", StringComparison.Ordinal) ? k[..^7] : k;
        var parts = new Dictionary<string, (int Min, int Max)>(StringComparer.Ordinal);
        void Add(string kind, int min, int max) => parts[kind] = (parts.GetValueOrDefault(kind).Min + min, parts.GetValueOrDefault(kind).Max + max);
        int restMin = w.Min, restMax = w.Max;
        foreach (var s in implicits.SelectMany(m => m.Stats))
        {
            if (s.Id.StartsWith(Share, StringComparison.Ordinal))
            {
                int min = Math.Min(restMin, w.Min * s.Min / 100), max = Math.Min(restMax, w.Max * s.Min / 100);
                restMin -= min;
                restMax -= max;
                Add(KindOf(s.Id, Share), min, max);
            }
            else if (s.Id.StartsWith(AddedMin, StringComparison.Ordinal)) Add(KindOf(s.Id, AddedMin), s.Min, 0);
            else if (s.Id.StartsWith(AddedMax, StringComparison.Ordinal)) Add(KindOf(s.Id, AddedMax), 0, s.Max);
        }
        var damage = new List<BaseDamage>();
        if (restMax > 0) damage.Add(new BaseDamage("Physical", restMin, restMax));
        foreach (var kind in new[] { "physical", "fire", "cold", "lightning", "chaos" })
            if (parts.TryGetValue(kind, out var p) && p.Max > 0) damage.Add(new BaseDamage(char.ToUpperInvariant(kind[0]) + kind[1..], p.Min, p.Max));
        return damage.Count == 0 ? null : new WeaponInfo(damage, w.Crit, w.AttackMs, w.ReloadMs);
    }

    /// <summary>The .it files of base types (UTF-16 text: extends / tag / remove_tag lines), read once each - GameModBuilder's reading, one for one.</summary>
    sealed class ItFiles(GameTables t)
    {
        readonly Dictionary<string, (string? Extends, string[] Tags, string[] Remove)> _files = new(StringComparer.OrdinalIgnoreCase);
        public int Count => _files.Count;

        (string? Extends, string[] Tags, string[] Remove) It(string path)
        {
            if (_files.TryGetValue(path, out var known)) return known;
            var raw = t.ReadFile(path + ".it");
            if (raw is null) return _files[path] = (null, [], []);
            var text = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? Encoding.Unicode.GetString(raw, 2, raw.Length - 2) : Encoding.UTF8.GetString(raw);
            string? ext = null;
            var tags = new List<string>();
            var removed = new List<string>();
            foreach (var line0 in text.Split('\n'))
            {
                var line = line0.Trim();
                if (line.StartsWith("extends ", StringComparison.Ordinal)) ext = line[8..].Trim().Trim('"');
                else if (line.StartsWith("tag ", StringComparison.Ordinal) || line.StartsWith("tag=", StringComparison.Ordinal)) tags.Add(line[(line.IndexOf('=') + 1)..].Trim().Trim('"'));
                else if (line.StartsWith("remove_tag", StringComparison.Ordinal)) removed.Add(line[(line.IndexOf('=') + 1)..].Trim().Trim('"'));
            }
            return _files[path] = (ext is "nothing" ? null : ext, tags.ToArray(), removed.ToArray());
        }

        public List<string> ChainTags(string? p)
        {
            var outTags = new List<string>();
            var rm = new HashSet<string>();
            for (var guard = 0; !string.IsNullOrEmpty(p) && guard < 32; guard++)
            {
                var f = It(p);
                outTags.AddRange(f.Tags);
                foreach (var x in f.Remove) rm.Add(x);
                p = f.Extends;
            }
            return outTags.Where(x => !rm.Contains(x)).ToList();
        }
    }

    // ---- (b) uniques ------------------------------------------------------------------------------------------------------------------------------

    const string UniqueNote = "base type and modifiers: not in the game files";

    static UniquesFile Uniques(Context c, Result res, Pob2Uniques.Found? pob2)
    {
        var layout = c.T.Need("UniqueStashLayout");
        var words = c.T.Need("Words");
        var types = c.T.Need("UniqueStashTypes");
        var ivi = c.T.Need("ItemVisualIdentity");
        var flavourTable = c.T.Opt("FlavourText");
        var gold = c.T.Opt("UniqueGoldPrices");
        var origins = c.T.Opt("UniqueOrigins");
        var origin = c.T.Opt("Origin");
        string Word(int? w) => w is { } i && i < words.Rows ? (words.Str(i, "Text2") is { Length: > 0 } shown ? shown : words.Str(i, "Text")) : "";
        var flavour = new Dictionary<string, string>(StringComparer.Ordinal);
        if (flavourTable != null)
            for (var r = 0; r < flavourTable.Rows; r++) flavour.TryAdd(flavourTable.Str(r, "Id").TrimEnd('_'), flavourTable.Str(r, "Text"));
        var price = new Dictionary<int, int>();
        if (gold != null)
            for (var r = 0; r < gold.Rows; r++)
                if (gold.Ref(r, "Name") is { } w) price.TryAdd(w, gold.I32(r, "Price"));
        var from = new Dictionary<int, string>();
        if (origins != null && origin != null)
            for (var r = 0; r < origins.Rows; r++)
                if (origins.Ref(r, "Unique") is { } w && origins.Ref(r, "Origin") is { } o && o < origin.Rows) from.TryAdd(w, origin.Str(o, "Format"));

        // What the game files hold (name, stash class, art, flavour, the still-dropping hint, gold price, origin) comes from them; base, class,
        // implicits, modifier lines and variants from Path of Building 2's unique files (his yes, T16 12-06: "Yeah, you're completely okay to download
        // them from Path of Building 2's unique files."), each modifier id worded by the game's own texts - FillFromPob2 (GameDataBuilder.Pob2.cs).
        var file = new UniquesFile { Format = GameData.Format, Source = new UniquesSource("", "UniqueStashLayout") };
        for (var r = 0; r < layout.Rows; r++)
        {
            var w = layout.Ref(r, "WordsKey");
            var v = layout.Ref(r, "ItemVisualIdentityKey") is { } vi && vi < ivi.Rows ? vi : -1;
            var key = v >= 0 ? ivi.Str(v, "Id").TrimEnd('_') : "";
            var st = layout.Ref(r, "UniqueStashTypesKey") is { } s && s < types.Rows ? s : -1;
            var name = Word(w);
            file.Uniques.Add(new UniqueInfo
            {
                Name = name,
                Key = key,
                StashType = st >= 0 ? types.Str(st, "Id") : "",
                StashName = st >= 0 ? types.Str(st, "Name") : "",
                Art = v >= 0 ? ivi.Str(v, "DDSFile") : "",
                Flavour = flavour.GetValueOrDefault(key) ?? "",
                Drops = layout.Bool(r, "ShowIfEmptyChallengeLeague"),
                AlternateArt = layout.Bool(r, "IsAlternateArt"),
                GoldPrice = w is { } wi ? price.GetValueOrDefault(wi) : 0,
                Origin = w is { } wo ? from.GetValueOrDefault(wo) : null,
                Note = UniqueNote,
                Link = UniqueLinks.For(name),
            });
        }
        var fromPob2 = FillFromPob2(c, res, file, pob2);
        var names = file.Uniques.Select(u => u.Name).Where(n => n.Length > 0).Distinct().Count();
        res.Counts["uniques"] = new()
        {
            ["rows"] = file.Uniques.Count,
            ["names"] = names,
            ["drops"] = file.Uniques.Count(u => u.Drops),
            ["withFlavour"] = file.Uniques.Count(u => u.Flavour.Length > 0),
            ["withGoldPrice"] = file.Uniques.Count(u => u.GoldPrice > 0),
            ["withOrigin"] = file.Uniques.Count(u => u.Origin != null),
            ["withMods"] = 0,
        };
        foreach (var (k, v) in fromPob2.Counts) res.Counts["uniques"][k] = v;
        res.Checks.Add($"UNIQUES: {file.Uniques.Count} in the game ({names} names, {file.Uniques.Count(u => u.Drops)} still dropping), " + fromPob2.Line);
        return file;
    }

    // ---- (c) skills -------------------------------------------------------------------------------------------------------------------------------

    static SkillsFile Skills(Context c, Result res)
    {
        var gems = c.T.Need("SkillGems");
        var bit = c.T.Need("BaseItemTypes");
        var effects = c.T.Need("GemEffects");
        var gemTags = c.T.Need("GemTags");
        var granted = c.T.Need("GrantedEffects");
        var active = c.T.Need("ActiveSkills");
        var exp = c.T.Opt("ItemExperiencePerLevel");
        var perLevel = c.T.Opt("GrantedEffectsPerLevel");
        var supports = c.T.Opt("SupportGems");
        var families = c.T.Opt("SupportGemFamily");
        var flavourTable = c.T.Opt("FlavourText");

        var levels = new Dictionary<int, List<(int Level, int Required)>>();
        if (exp != null)
            for (var r = 0; r < exp.Rows; r++)
                if (exp.Ref(r, "ItemExperienceType") is { } ty)
                    (levels.TryGetValue(ty, out var l) ? l : levels[ty] = []).Add((exp.I32(r, "ItemCurrentLevel"), exp.I32(r, "Level")));
        var cost = new Dictionary<(int Effect, int Level), int[]>();
        // Dillon 12-11 18:34 UTC: "can the levels on skills go all the way up to level 40" - ItemExperiencePerLevel stops at gem level 20 (what
        // experience reaches), while GrantedEffectsPerLevel and GrantedEffectStatSetsPerLevel hold rows to 40 (1.0, 12-11: 1,273 stat sets at GemLevel 40).
        var effectTop = new Dictionary<int, int>();
        if (perLevel != null)
            for (var r = 0; r < perLevel.Rows; r++)
                if (perLevel.Ref(r, "GrantedEffect") is { } ge)
                {
                    var levelAt = perLevel.I32(r, "Level");
                    cost.TryAdd((ge, levelAt), perLevel.I32s(r, "CostAmounts"));
                    effectTop[ge] = Math.Max(effectTop.GetValueOrDefault(ge), levelAt);
                }
        var support = new Dictionary<int, (bool Lineage, string Flavour, List<string> Families)>();
        if (supports != null)
            for (var r = 0; r < supports.Rows; r++)
            {
                if (supports.Ref(r, "SkillGem") is not { } g) continue;
                var fl = flavourTable != null && supports.Ref(r, "FlavourText") is { } f && f < flavourTable.Rows ? flavourTable.Str(f, "Text") : "";
                var fam = families != null ? supports.Refs(r, "Family").Where(x => x < families.Rows).Select(x => families.Str(x, "Text")).ToList() : [];
                support.TryAdd(g, (supports.Bool(r, "IsLineage"), fl, fam));
            }

        var file = new SkillsFile { Format = GameData.Format };
        var usedTags = new SortedSet<int>();
        // Format 2's reads never cost the file its format-1 fields: a failure in them (a renamed column, a locked bundle) leaves that gem - or, when
        // the tables themselves cannot be read, every gem - with its format-1 fields only, counted in the SKILL LINES check line.
        SkillTexts? st = null;
        var stFailed = "";
        try { st = new SkillTexts(c, gems, bit, granted, active); }
        catch (Exception ex) when (SkillTexts.IsReadFailure(ex)) { stFailed = $"{ex.GetType().Name}: {ex.Message}"; }
        for (var g = 0; g < gems.Rows; g++)
        {
            if (gems.Ref(g, "BaseItemType") is not { } b || b >= bit.Rows) continue;
            var name = bit.Str(b, "Name");
            // CLAUDE-CHOICE(skills-scope): gems named "[DNT...]", "Coming Soon" or nothing are left out (the spec's 1,075 of 1,191) | IMPLIES: a gem GGG
            // has not finished is not listed until it gets a real name.
            if (name.Length == 0 || name.StartsWith("[DNT", StringComparison.Ordinal) || name.Contains("Coming Soon", StringComparison.OrdinalIgnoreCase)) continue;
            var classId = bit.Ref(b, "ItemClass") is { } ci && ci < c.ClassIds.Length ? c.ClassIds[ci] : "";
            var effect = gems.Refs(g, "GemEffects").FirstOrDefault(-1);
            var tags = effect >= 0 && effect < effects.Rows ? effects.Refs(effect, "GemTags").Where(x => x < gemTags.Rows).ToArray() : [];
            usedTags.UnionWith(tags);
            var ge = effect >= 0 && effect < effects.Rows ? effects.Ref(effect, "GrantedEffect") : null;
            SkillInfo? skill = null;
            if (ge is { } gi && gi < granted.Rows && granted.Ref(gi, "ActiveSkill") is { } a && a < active.Rows)
            {
                var desc = active.Str(a, "Description");
                skill = new SkillInfo
                {
                    Id = active.Str(a, "Id"),
                    Name = active.Str(a, "DisplayedName"),
                    Description = ItemMod.StripMarkup(desc),
                    DescriptionMarkup = desc,
                    Short = ItemMod.StripMarkup(active.Str(a, "ShortDescription")),
                    CastTimeMs = granted.I32(gi, "CastTime"),
                };
            }
            var supportText = effect >= 0 && effect < effects.Rows ? effects.Str(effect, "SupportText") : "";
            var lv = gems.Ref(g, "ItemExperienceType") is { } xt && levels.TryGetValue(xt, out var ll) ? ll.OrderBy(x => x.Level).ToList() : [];
            // CLAUDE-CHOICE(gem-levels-to-40): a gem whose experience levels end at 20 gets levels 21 up to 40 where its granted effect has rows for them,
            // each with level 20's character level (as Path of Building 2 gives the levels past 20) | IMPLIES: levels 21-40 are the ones reached only
            // with "+ levels" (gear, passives, corruption); supports (1 level) and the gems of 6 levels keep what the experience table gives them.
            if (lv.Count > 0 && lv[^1].Level == 20 && ge is { } geTop && effectTop.TryGetValue(geTop, out var topLevel))
                for (var extra = 21; extra <= Math.Min(topLevel, 40); extra++) lv.Add((extra, lv[^1].Required));
            var sp = support.GetValueOrDefault(g);
            var colour = gems.I32(g, "GemColour");
            var kind = classId switch { "Active Skill Gem" => "active", "Support Skill Gem" => "support", "Meta Skill Gem" => "meta", _ => classId };
            var uncutLevel = gems.I32(g, "CraftingLevel");
            var gem = new GemInfo
            {
                Id = bit.Str(b, "Id"),
                Name = name,
                Kind = kind,
                Tags = tags.Select(x => gemTags.Str(x, "Id")).ToList(),
                // CLAUDE-CHOICE(gem-colour): GemColour 1 / 2 / 3 read as str / dex / int (red, green, blue), any other value "" | IMPLIES: a white gem shows no colour.
                Colour = colour switch { 1 => "str", 2 => "dex", 3 => "int", _ => "" },
                Attributes = new Requirements(gems.I32(g, "StrengthRequirementPercent"), gems.I32(g, "DexterityRequirementPercent"), gems.I32(g, "IntelligenceRequirementPercent")),
                MinLevel = gems.I32(g, "MinLevelReq"),
                Tier = gems.I32(g, "Tier"),
                Craftable = gems.I32(g, "CraftingLevel") > 0,
                Lineage = sp.Lineage,
                Skill = skill,
                SupportText = ItemMod.StripMarkup(supportText),
                SupportTextMarkup = supportText,
                Families = sp.Families ?? [],
                Flavour = sp.Flavour ?? "",
                Levels = lv.Select(x => new GemLevel(x.Level, x.Required, ge is { } e && cost.TryGetValue((e, x.Level), out var cs) ? cs : [])).ToList(),
                MaxLevel = lv.Count > 0 ? lv.Max(x => x.Level) : 0,
                UncutLevel = uncutLevel,
            };
            file.Gems.Add(gem);
            if (st is null) continue;
            try
            {
                // Format 2, every field made before any is set: a failure leaves the gem as format 1 had it.
                var uncutGem = kind == "support" && uncutLevel > 0 ? st.UncutSupport(uncutLevel) : "";
                var more = effect >= 0 && effect < effects.Rows ? effects.Refs(effect, "AdditionalGrantedEffects") : [];
                var (weapons, weaponText) = st.Weapons(ge, ge is { } gw && gw < granted.Rows ? granted.Ref(gw, "ActiveSkill") : null);
                var (sources, sourceNote) = st.Sources(g, uncutLevel, uncutGem, sp.Lineage);
                // CLAUDE-CHOICE(uncut-note): the uncut gem is named for supports only (Uncut Support Gems, UncutGemTiers); an active or meta gem's level
                // is given, its uncut gem not - whether it is an Uncut Skill Gem or an Uncut Spirit Gem sits only in an unnamed SkillGems column
                // (HYPOTHESIS: column _33, 1 on the persistent buffs and the spirit-reserving meta gems, all cut at level 4 or more) | IMPLIES: the
                // Skills page can group supports by their uncut gem, and active gems by their uncut level only.
                var uncutNote = uncutLevel > 0
                    ? kind == "support" ? (uncutGem.Length > 0 ? "" : $"level {uncutLevel}: no Uncut Support Gem of that level in UncutGemTiers")
                        : "an Uncut Skill Gem or Uncut Spirit Gem of this level: which of the two is not in a named column of the game's files"
                    : sp.Lineage ? "not cut from an uncut gem: a lineage support (it drops; where is not in the game's files)"
                    : sources.Count > 0 ? $"not cut from an uncut gem: granted ({string.Join(", ", sources.Select(s => s.Kind).Distinct())})"
                    : "not cut from an uncut gem (SkillGems.CraftingLevel 0); the game's files give no other way to get it";
                var crafting = st.CraftingTypes(g);
                // Each level's tooltip lines (SkillTexts.Level) beside the level, its character level and its costs (format 1's
                // skills-no-stat-lines-v1 left them out).
                var withLines = gem.Levels.Select(l => st.Level(l.Level, l.RequiredLevel, l.Cost, ge, more)).ToList();
                (gem.Levels, gem.UncutGem, gem.UncutNote, gem.CraftingTypes, gem.WeaponTypes, gem.WeaponText, gem.Sources, gem.SourceNote) =
                    (withLines, uncutGem, uncutNote, crafting, weapons, weaponText, sources, sourceNote);
            }
            catch (Exception ex) when (SkillTexts.IsReadFailure(ex)) { st.Failed(name, ex); }
        }
        file.GemTags = usedTags.Select(x => new GemTagInfo(gemTags.Str(x, "Id"), ItemMod.StripMarkup(gemTags.Str(x, "Name")))).ToList();
        res.Counts["skills"] = new()
        {
            ["rows"] = file.Gems.Count,
            ["tableRows"] = gems.Rows,
            ["active"] = file.Gems.Count(x => x.Kind == "active"),
            ["support"] = file.Gems.Count(x => x.Kind == "support"),
            ["meta"] = file.Gems.Count(x => x.Kind == "meta"),
            ["craftable"] = file.Gems.Count(x => x.Craftable),
            ["lineage"] = file.Gems.Count(x => x.Lineage),
            ["noDescription"] = file.Gems.Count(x => x.Kind != "support" && (x.Skill?.Description ?? "").Length == 0),
            ["gemTags"] = file.GemTags.Count,
            ["withLines"] = file.Gems.Count(x => x.Levels.Any(l => l.Lines.Count > 0 || l.Sets?.Any(s => s.Lines.Count > 0) == true)),
            ["lines"] = st?.Lines ?? 0,
            ["format2Failed"] = st?.FailedGems ?? file.Gems.Count,
            ["weaponTyped"] = file.Gems.Count(x => x.WeaponTypes.Count > 0),
            ["withUncutLevel"] = file.Gems.Count(x => x.UncutLevel > 0),
            ["supportsWithUncutGem"] = file.Gems.Count(x => x.Kind == "support" && x.UncutGem.Length > 0),
            ["sourceGem"] = file.Gems.Count(x => x.Sources.Any(s => s.Kind == "gem")),
            ["sourceBase"] = file.Gems.Count(x => x.Sources.Any(s => s.Kind == "base")),
            ["sourcePassive"] = file.Gems.Count(x => x.Sources.Any(s => s.Kind == "passive")),
            ["sourceMod"] = file.Gems.Count(x => x.Sources.Any(s => s.Kind == "mod")),
            ["sourceWeapon"] = file.Gems.Count(x => x.Sources.Any(s => s.Kind == "weapon")),
            ["sourceShapeshift"] = file.Gems.Count(x => x.Sources.Any(s => s.Kind == "shapeshift")),
            ["sourceNone"] = file.Gems.Count(x => x.Sources.Count == 0),
        };
        res.Checks.Add(st?.CheckLine() ?? $"SKILL LINES: NOT BUILT - every gem keeps its format-1 fields only (the skills' tables not read: {stFailed})");
        return file;
    }

    // ---- (d) world areas --------------------------------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"^(G\d+|P\d+)_")] private static partial Regex CampaignCode();
    [GeneratedRegex("Generating level \\d+ area \"([^\"]+)\"")] private static partial Regex LogArea();

    static AreasFile Areas(Context c, Result res, string? gameFolder)
    {
        var areas = c.T.Need("WorldAreas");
        var acts = c.T.Opt("Acts");
        var file = new AreasFile { Format = GameData.Format };
        for (var r = 0; r < areas.Rows; r++)
        {
            var id = areas.Str(r, "Id");
            var name = areas.Str(r, "Name");
            var act = areas.I32(r, "Act");
            file.Areas.Add(new AreaInfo
            {
                Id = id,
                Name = name,
                Act = act,
                Level = areas.I32(r, "AreaLevel"),
                Town = areas.Bool(r, "IsTown"),
                Hideout = areas.Bool(r, "IsHideout"),
                Waypoint = areas.Bool(r, "HasWaypoint"),
                Map = areas.Bool(r, "IsMapArea"),
                UniqueMap = areas.Bool(r, "IsUniqueMapArea"),
                // CLAUDE-CHOICE(campaign-scope): a campaign area's id starts G<n>_ or P<n>_, its act is 1-6, it is not a *_WorldMap and its name does not
                // start "[DNT" (the spec's 103) | IMPLIES: endgame, hideouts and old test areas are written too, with campaign false.
                Campaign = CampaignCode().IsMatch(id) && act is >= 1 and <= 6 && !id.EndsWith("_WorldMap", StringComparison.Ordinal) &&
                           !name.StartsWith("[DNT", StringComparison.Ordinal),
                Tags = areas.Refs(r, "Tags").Select(c.Tag).ToList(),
            });
        }
        if (acts != null)
            for (var r = 0; r < acts.Rows; r++)
            {
                var n = acts.I32(r, "ActNumber");
                var title = acts.Str(r, "UI_Title");
                file.Acts.Add(new ActInfo(n, title.Length > 0 ? title : $"Act {n}",
                    acts.Ref(r, "WorldAreaTown") is { } tw && tw < areas.Rows ? areas.Str(tw, "Id") : "", acts.Str(r, "Description")));
            }
        file.Acts.Sort((a, b) => a.Number.CompareTo(b.Number));
        var campaign = file.Areas.Where(a => a.Campaign).ToList();
        res.Counts["areas"] = new()
        {
            ["rows"] = file.Areas.Count,
            ["campaign"] = campaign.Count,
            ["campaignTowns"] = campaign.Count(a => a.Town),
            ["campaignWaypoints"] = campaign.Count(a => a.Waypoint),
            ["towns"] = file.Areas.Count(a => a.Town),
            ["hideouts"] = file.Areas.Count(a => a.Hideout),
            ["maps"] = file.Areas.Count(a => a.Map),
            ["acts"] = file.Acts.Count,
        };
        res.Checks.Add($"AREAS: {campaign.Count} campaign areas; " + LogCheck(gameFolder, file.Areas.Select(a => a.Id).ToHashSet(StringComparer.Ordinal)));
        return file;
    }

    // ---- (e) keywords ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups: each keyword's id (what the markup names), its word and its definition (his 12-11 asks: keywords in the side windows and a
    /// Keywords tab). A row with no id or no word is left out: on the 1.0 files (12-11) 252 rows have an id and no word - 214 point at an item and 37 at
    /// a modifier (the game's item and modifier pop-ups, not keywords) and 1 is a monster line.</summary>
    static KeywordsFile Keywords(Context c, Result res)
    {
        var table = c.T.Need("KeywordPopups");
        var file = new KeywordsFile { Format = GameData.Format };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int dup = 0, noWord = 0, itemPop = 0, modPop = 0;
        for (var r = 0; r < table.Rows; r++)
        {
            var id = table.Str(r, "Id").Trim();
            var term = ItemMod.StripMarkup(table.Str(r, "Term")).Trim();
            if (id.Length == 0 || term.Length == 0)
            {
                noWord++;
                if (table.Ref(r, "ItemReference") is not null) itemPop++;
                else if (table.Ref(r, "ModReference") is not null) modPop++;
                continue;
            }
            if (!seen.Add(id)) { dup++; continue; }
            var def = table.Str(r, "Definition").Trim();
            file.Keywords.Add(new KeywordInfo { Id = id, Term = term, Definition = ItemMod.StripMarkup(def).Trim(), DefinitionMarkup = def });
        }
        res.Counts["keywords"] = new()
        {
            ["rows"] = file.Keywords.Count,
            ["tableRows"] = table.Rows,
            ["noDefinition"] = file.Keywords.Count(k => k.Definition.Length == 0),
            ["duplicateIds"] = dup,
            ["noWord"] = noWord,
        };
        res.Checks.Add($"KEYWORDS: {file.Keywords.Count} of {table.Rows} rows; {file.Keywords.Count(k => k.Definition.Length == 0)} with no definition" +
                       (noWord > 0 ? $"; {noWord} with no id or word left out ({itemPop} item pop-ups, {modPop} modifier pop-ups, {noWord - itemPop - modPop} other)" : "") +
                       (dup > 0 ? $"; {dup} repeated ids left out" : ""));
        return file;
    }

    /// <summary>The area codes in the last 2,000 lines of the game's log (logs\Client.txt or LatestClient.txt, the later written) that WorldAreas does
    /// not have. Read-only and shared; the file is never written.</summary>
    static string LogCheck(string? gameFolder, HashSet<string> ids)
    {
        if (gameFolder is null) return "the game's log not read (no game folder)";
        string? log = null;
        var at = DateTime.MinValue;
        foreach (var n in new[] { "Client.txt", "LatestClient.txt" })
        {
            var f = new FileInfo(Path.Combine(gameFolder, "logs", n));
            if (f.Exists && (log is null || f.LastWriteTimeUtc > at)) (log, at) = (f.FullName, f.LastWriteTimeUtc);
        }
        if (log is null) return "the game's log not found";
        try
        {
            using var s = GameTables.OpenShared(log);
            // CLAUDE-CHOICE(log-tail-bytes): the last 2,000 lines are taken from the file's last 1 MB | IMPLIES: lines past 500 characters on average
            // make it fewer than 2,000 lines - the check reads what it got.
            var take = (int)Math.Min(s.Length, 1 << 20);
            s.Seek(-take, SeekOrigin.End);
            var buf = new byte[take];
            s.ReadExactly(buf);
            var lines = Encoding.UTF8.GetString(buf).Split('\n');
            var codes = lines.Skip(Math.Max(0, lines.Length - 2000)).Select(l => LogArea().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToList();
            var missing = codes.Where(x => !ids.Contains(x)).ToList();
            return $"log codes not in WorldAreas: {(missing.Count == 0 ? "none" : string.Join(", ", missing))} ({codes.Count} codes in the log's last {Math.Min(2000, lines.Length)} lines)";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"the game's log not read ({ex.Message})";
        }
    }

    static string[] Strings(DatTable t, string col)
    {
        var a = new string[t.Rows];
        for (var i = 0; i < t.Rows; i++) a[i] = t.Str(i, col);
        return a;
    }
}
