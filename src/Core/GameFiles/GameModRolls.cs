using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// data/game/bases.json for the readers that need only the bases (where a modifier rolls, a base's attributes): the game-data reader's set when it has
/// one (GameData.Current), else the file read from disk through GameData.ReadFile (so a file of another format is skipped as every reader skips it) -
/// read again only when the file's time changes. Null when there is no file or it does not read (GameData.ReadFile logs why).
/// </summary>
public static class GameBasesSource
{
    static readonly object Gate = new();
    static BasesFile? _disk;
    static DateTime _diskStamp;
    static long _lookedAt = long.MinValue;

    /// <summary>
    /// CLAUDE-CHOICE(bases-file-looked-at-2s): the file's time is looked at again at most every 2 seconds | IMPLIES: a card's words cost no file look
    /// (every modifier's words in a loop: no 16,911 looks at the disk); a new bases.json is seen within 2 seconds.
    /// </summary>
    static readonly long LookEveryMs = 2000;

    public static BasesFile? Get()
    {
        if (GameData.Current?.Bases is { } current) return current;
        var file = GameData.FileOf("bases");
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (_lookedAt != long.MinValue && now - _lookedAt < LookEveryMs) return _disk;
            _lookedAt = now;
            DateTime stamp;
            try { stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return _disk; }
            if (stamp == _diskStamp) return _disk;
            _diskStamp = stamp;
            return _disk = stamp == DateTime.MinValue ? null : GameData.ReadFile<BasesFile>(file);
        }
    }
}

/// <summary>An item class a modifier can roll on: the game's class id ("Bow") and shown name ("Bows"), how many of the class's bases it rolls on (Bases)
/// of how many the class has (OfBases), and which of them in words when not all ("Int, Str/Dex/Int bases", "not Str bases", "Emerald", "7 of 13 bases";
/// "" when all - rolls-which-words).
/// CLAUDE-CHOICE(rolls-on-which-field): the record carries a fifth field, Which, the words for a part of a class, beside the four the brief names |
/// IMPLIES: a card can show the mark without working it out again.</summary>
public sealed record RollsOnClass(string ItemClass, string ClassName, int Bases, int OfBases, string Which);

/// <summary>Where one spawn list rolls in one domain: the classes and their words (GameModRolls.Words).</summary>
public sealed record ModRolls(IReadOnlyList<RollsOnClass> Classes, string Words);

/// <summary>
/// Where a modifier rolls, in words, for the Compendium's modifier cards (Dillon 12-06 16:48: "I'd also love to be able to see the weighting. Well, the
/// weighting all says weight 1. I see it there on the right, but that's not, like, I'd like to see it on the actual tiles first off, but there's also
/// that the information there is wrong. It's not weight 1. There's weird text around the weighting too, like the one-handed weighting, it says, sort of
/// thing."). VERIFIED 12-06: the game's files hold only weight 1 (it can roll there) or 0 (it cannot) in every modifier's spawn list, so the useful
/// words are where it rolls. A modifier's spawn list (modifiers.json "spawn", [tag, weight] in the game's order) is read as the game reads it: for each
/// base, the first tag in the list the base carries decides; a base that carries none of them never rolls it. Which classes a modifier's domain can
/// reach, and when the "default" tag counts, are the Compendium's own rule (DomainsOf, DefaultCounts).
/// Every base of data/game/bases.json is looked at, grouped first by its distinct tag set (5,072 bases, 641 tag sets on 12-06); the answer for each
/// (domain, spawn list) is kept, as many modifiers share one list (Prewarm fills them all in the background).
/// Thread-safe.
/// </summary>
public static class GameModRolls
{
    /// <summary>The bases grouped by tag set, for one BasesFile (rebuilt when the game-data reader's set or the file on disk is another), and the
    /// answers worked out on it.</summary>
    sealed class Index
    {
        public required BasesFile Source { get; init; }
        /// <summary>Each distinct tag set and its bases' names (one per row) by (class id, attributes).</summary>
        public required List<(HashSet<string> Tags, Dictionary<(string Class, BaseAttributes Attr), List<string>> Rows)> Groups { get; init; }
        /// <summary>Every class's bases by attributes (all tag sets), for OfBases and the marks.</summary>
        public required Dictionary<string, Dictionary<BaseAttributes, int>> ClassTotals { get; init; }
        public required Dictionary<string, string> ClassNames { get; init; }
        /// <summary>The rows left out (LeftOut classes, special and unique-only rows), for the check line.</summary>
        public required int RowsLeftOut { get; init; }
        public ConcurrentDictionary<string, ModRolls> Answers { get; } = new(StringComparer.Ordinal);
    }

    static readonly object Gate = new();
    static volatile Index? _index;

    static Index? Current()
    {
        var bases = GameBasesSource.Get();
        if (bases is null) return null;
        var index = _index;
        if (index != null && ReferenceEquals(index.Source, bases)) return index;
        lock (Gate)
        {
            if (_index != null && ReferenceEquals(_index.Source, bases)) return _index;
            return _index = Build(bases);
        }
    }

    /// <summary>
    /// The classes never named as somewhere a modifier rolls, though the game's files hold bases for them.
    /// CLAUDE-CHOICE(rolls-classes-left-out): the classes Dillon said do not exist (12-05 22:43: "Axes, flails, and claws don't exist": Claw, One Hand
    /// Axe, Two Hand Axe, Flail) and HiddenItem (the shop's "Hidden Item" placeholders, tagged not_for_sale, some of which carry weapon or armour tags);
    /// bucklers stay (they exist - 12-05 22:20 left them off "New item" only because "no one uses these") | IMPLIES: "Adds # to # Physical Damage"
    /// reads "Bows, Daggers, One Hand Maces, One Hand Swords, Spears", without classes he cannot craft on; a class added to the game later shows at once.
    /// </summary>
    static readonly HashSet<string> LeftOut = new(StringComparer.OrdinalIgnoreCase) { "Claw", "One Hand Axe", "Two Hand Axe", "Flail", "HiddenItem" };

    /// <summary>True for a class never named as a place a modifier rolls (rolls-classes-left-out).</summary>
    public static bool IsLeftOutClass(string? classId) => classId is not null && LeftOut.Contains(classId);

    /// <summary>
    /// A base name the game keeps as a placeholder, not a base to make: it starts with "[DNT" ("[DNT] Venerable Defender", the 24 "[DNT]" rows of
    /// FourDagger1-8Endgame, FourOneHandSword...Endgame, FourTwoHandSword...Endgame). One rule for the places a modifier rolls (IsSpecialRow) and the
    /// crafting page's base lists (BaseChoice.Order).
    /// CLAUDE-CHOICE(dnt-names-out): a base whose name starts with "[DNT" ("do not translate", the game's mark for unfinished rows) is never a place a
    /// modifier rolls, never in a class's "of N", and never offered in a base list - though RePoE marks them released | IMPLIES: "Daggers" counts its
    /// 13 real bases, not 21; such a base, if the game ever names it properly, shows by its new name.
    /// </summary>
    public static bool IsPlaceholderName(string? name) => name is not null && name.StartsWith("[DNT", StringComparison.OrdinalIgnoreCase);

    /// <summary>A base id's last part naming a unique ("FourShieldStrDexUnique1VerisiumUnique3", "FourBowUnique1").</summary>
    static readonly Regex UniqueId = new(@"Unique\d+|Demigod", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// A base row that is no place a modifier rolls: one the game's own tags mark not_for_sale or demigods (the Golden demigod pieces, Golden Hoop, the
    /// Fishing Rod, the Keyblade, the Energy Blades ...), one with a placeholder name (IsPlaceholderName: "[DNT] ..."), and one whose id names a unique (…Unique1, …VerisiumUnique3: the bases the game keeps for
    /// one unique) or a demigod piece (FourBodyDemigod "Golden Plate", FourShieldDemigod "Golden Shield" ...: the Golden pieces without the tags).
    /// CLAUDE-CHOICE(rolls-special-rows-out): such rows count neither as places nor in a class's "of N" | IMPLIES: an evasion modifier no longer reads
    /// "Shields (some bases)" because of Golden Flame; HYPOTHESIS, strongly supported by the ids (RePoE marks the older Golden pieces unique_only), that an
    /// id with "Unique&lt;n&gt;" or "Demigod" is a base only a unique uses - the Runemastered rows go with it (the count is printed by "game-data rolls").
    /// Public so the Compendium's class lists can use the same rule (CompendiumIndex.cs today lists Golden Flame under Shields; not changed here).
    /// </summary>
    public static bool IsSpecialRow(BaseInfo b)
    {
        if (IsPlaceholderName(b.Name)) return true;
        foreach (var t in b.Tags ?? [])
            if (t is "not_for_sale" or "demigods") return true;
        var id = b.Id ?? "";
        var last = id[(id.LastIndexOf('/') + 1)..];
        return UniqueId.IsMatch(last);
    }

    static Index Build(BasesFile file)
    {
        var groups = new Dictionary<string, (HashSet<string> Tags, Dictionary<(string, BaseAttributes), List<string>> Rows)>(StringComparer.Ordinal);
        var totals = new Dictionary<string, Dictionary<BaseAttributes, int>>(StringComparer.Ordinal);
        var leftOut = 0;
        foreach (var b in file.Bases ?? [])
        {
            // A row with no class (a hand-edited or damaged file) is skipped, never thrown on.
            if (b?.Class is not { Length: > 0 } cls) continue;
            if (LeftOut.Contains(cls) || IsSpecialRow(b)) { leftOut++; continue; }
            var tags = (b.Tags ?? []).Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToArray();
            var key = string.Join("|", tags);
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = (new HashSet<string>(tags, StringComparer.Ordinal), new Dictionary<(string, BaseAttributes), List<string>>());
            // One rule with the crafting page's attributes (BaseChoice.AttributesOfBase: the armour tag first, the requirements when there is none).
            var attr = BaseChoice.AttributesOfBase(b);
            if (!g.Rows.TryGetValue((cls, attr), out var rows)) g.Rows[(cls, attr)] = rows = [];
            rows.Add(b.Name ?? "");
            if (!totals.TryGetValue(cls, out var t)) totals[cls] = t = [];
            t[attr] = t.GetValueOrDefault(attr) + 1;
        }
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in file.Classes ?? [])
            if (c is { Id.Length: > 0, Name.Length: > 0 }) names.TryAdd(c.Id, c.Name);
        return new Index { Source = file, Groups = groups.Values.ToList(), ClassTotals = totals, ClassNames = names, RowsLeftOut = leftOut };
    }

    /// <summary>The game's shown name for a class id from bases.json ("Warstaff" -> "Quarterstaves"); the id itself when the file names none.</summary>
    public static string ClassName(string classId) => Current()?.ClassNames.GetValueOrDefault(classId) ?? classId;

    /// <summary>The base rows left out of the places and the totals (LeftOut classes, Special rows); -1 when bases.json is not there.</summary>
    public static int RowsLeftOut => Current()?.RowsLeftOut ?? -1;

    /// <summary>
    /// The domains a class's modifiers come from - the Compendium's rule, word for word (App/Compendium/CompendiumIndex.cs DomainsOf,
    /// CLAUDE-CHOICE(compendium-class-domains)): flasks and charms (LifeFlask, ManaFlask, UtilityFlask) take "flask", jewels "misc", waystones (Map)
    /// "area", every other class "item"; "desecrated" is added to each. Kept here in Core so the Compendium's index can call it later instead of its own
    /// copy (that folder is being reworked by the UI session; it is not changed here).
    /// CLAUDE-CHOICE(bloodmark-domain): 1.0's "bloodmark" domain (the Conquerors' Bloodvial reforging mods, 70 in the 1.0 data, Dillon 12-11: "these come
    /// with new modifier pools id love to get pulled these are called bloodforged modifiers") is added to every class that takes "item" - their spawn
    /// tags are gear tags (ring, amulet, helmet, body_armour, gloves, boots, belt, weapon kinds) with "default 0", none on jewels, flasks or waystones.
    /// </summary>
    /// CLAUDE-CHOICE(assassin-coin-domain): 1.0's Prospero's Coin (class AssassinCoin, two bases tagged only "default") takes its own domain
    /// "assassin_coin" (353 mods, AssassinCoin* ids, weighted by "default"), so it gets a Compendium page of its own as any new item class does.
    /// </summary>
    public static IReadOnlyList<string> DomainsOf(string classId) => classId switch
    {
        "LifeFlask" or "ManaFlask" or "UtilityFlask" => ["flask", "desecrated"],
        "Jewel" => ["misc", "desecrated"],
        "Map" => ["area", "desecrated"],
        "AssassinCoin" => ["assassin_coin"],
        _ => ["item", "desecrated", "bloodmark"],
    };

    /// <summary>Whether a weight reached through the "default" tag counts in this domain - the Compendium's rule (CompendiumIndex.cs,
    /// CLAUDE-CHOICE(compendium-default-weight)): it does in the flask, misc, area and assassin_coin domains (their modifiers are weighted by "default"),
    /// not in the item domain (seven jewel corruption modifiers carry "default 1").</summary>
    public static bool DefaultCounts(string domain) => domain is "flask" or "misc" or "area" or "assassin_coin";

    static string Key(IReadOnlyList<TagWeight> spawn, string domain)
    {
        var sb = new StringBuilder(domain).Append('\n');
        foreach (var sw in spawn) sb.Append(sw.Tag).Append(' ').Append(sw.Weight).Append(';');
        return sb.ToString();
    }

    /// <summary>
    /// Where a spawn list rolls for a modifier of this domain ("item" when not given): the classes its domain reaches (DomainsOf) whose bases the list
    /// gives a weight above 0 - a weight through "default" only where DefaultCounts - each with how many of its bases, A-Z, and the words. Empty when
    /// bases.json is not there or nothing rolls (a monster's, an area's or a league's modifier reaches no item class: no words).
    /// Kept per (domain, spawn list) until bases.json changes.
    /// CLAUDE-CHOICE(rolls-classes-a-z): the classes come A-Z by their shown name | IMPLIES: "Bows, One Hand Maces, Quivers" whatever the spawn
    /// list's own order.
    /// </summary>
    public static ModRolls Of(IReadOnlyList<TagWeight> spawn, string domain = "item")
    {
        if (spawn.Count == 0 || Current() is not { } index) return new ModRolls([], "");
        return index.Answers.GetOrAdd(Key(spawn, domain), _ => Work(index, spawn, domain));
    }

    /// <summary>Of for a modifier of modifiers.json (its spawn list and domain).</summary>
    public static ModRolls Of(ModInfo mod) => Of(mod.Spawn ?? [], mod.Domain ?? "");

    /// <summary>The classes alone (Of(...).Classes).</summary>
    public static IReadOnlyList<RollsOnClass> RollsOn(IReadOnlyList<TagWeight> spawn, string domain = "item") => Of(spawn, domain).Classes;

    /// <summary>The words alone: "Bows, One Hand Maces, Quivers"; a class it rolls on only part of says which ("Body Armours (Int, Str/Dex/Int
    /// bases)"); "" when it rolls on no class.</summary>
    public static string Words(IReadOnlyList<TagWeight> spawn, string domain = "item") => Of(spawn, domain).Words;

    public static string Words(ModInfo mod) => Of(mod).Words;

    /// <summary>
    /// Works out every distinct (domain, spawn list) of these modifiers ahead, so a card never waits: for the Compendium's index build or the start-up
    /// preload, on a background thread. Returns how many distinct lists there were. Stops early (no throw) when cancelled.
    /// </summary>
    public static int Prewarm(IEnumerable<ModInfo> mods, CancellationToken ct = default)
    {
        if (Current() is not { } index) return 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in mods)
        {
            if (ct.IsCancellationRequested) break;
            if (m?.Spawn is not { Count: > 0 } spawn) continue;
            var domain = m.Domain ?? "";
            var key = Key(spawn, domain);
            if (seen.Add(key)) index.Answers.GetOrAdd(key, _ => Work(index, spawn, domain));
        }
        return seen.Count;
    }

    static ModRolls Work(Index index, IReadOnlyList<TagWeight> spawn, string domain)
    {
        var defaultCounts = DefaultCounts(domain);
        var rolling = new Dictionary<string, Dictionary<BaseAttributes, int>>(StringComparer.Ordinal);
        var rollingNames = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (tags, rowsBy) in index.Groups)
        {
            var decides = -1;
            for (var i = 0; i < spawn.Count; i++)
                if (tags.Contains(spawn[i].Tag)) { decides = i; break; }
            if (decides < 0 || spawn[decides].Weight <= 0 || spawn[decides].Tag == "default" && !defaultCounts) continue;
            foreach (var ((cls, attr), rows) in rowsBy)
            {
                if (!DomainsOf(cls).Contains(domain)) continue;
                if (!rolling.TryGetValue(cls, out var byAttr)) rolling[cls] = byAttr = [];
                byAttr[attr] = byAttr.GetValueOrDefault(attr) + rows.Count;
                if (!rollingNames.TryGetValue(cls, out var names)) rollingNames[cls] = names = [];
                names.AddRange(rows);
            }
        }
        var list = new List<RollsOnClass>(rolling.Count);
        foreach (var (cls, byAttr) in rolling)
        {
            var all = index.ClassTotals.GetValueOrDefault(cls) ?? [];
            var of = all.Values.Sum();
            var n = byAttr.Values.Sum();
            list.Add(new RollsOnClass(cls, index.ClassNames.GetValueOrDefault(cls) ?? cls, n, of, n >= of ? "" : Which(byAttr, all, rollingNames[cls])));
        }
        var sorted = list.OrderBy(r => r.ClassName, StringComparer.OrdinalIgnoreCase).ToList();
        return new ModRolls(sorted, string.Join(", ", sorted.Select(c => c.Which.Length == 0 ? c.ClassName : $"{c.ClassName} ({c.Which})")));
    }

    /// <summary>Attribute groups in the order they are named: one attribute, then two, then all three (Str, Dex, Int, Str/Dex, Str/Int, Dex/Int,
    /// Str/Dex/Int).</summary>
    static readonly BaseAttributes[] GroupOrder =
    [
        BaseAttributes.Str, BaseAttributes.Dex, BaseAttributes.Int,
        BaseAttributes.Str | BaseAttributes.Dex, BaseAttributes.Str | BaseAttributes.Int, BaseAttributes.Dex | BaseAttributes.Int,
        BaseAttributes.Str | BaseAttributes.Dex | BaseAttributes.Int,
    ];

    /// <summary>
    /// The words for the part of a class a modifier rolls on.
    /// CLAUDE-CHOICE(rolls-which-words): an attribute mark only when the attribute groups of the rolling bases (bases with no attribute not counted)
    /// differ from the class's and at least one group rolls: the groups that roll, named ("Int, Str/Dex/Int bases"), a group only some of whose bases
    /// roll named "some X" ("Int, some Str/Int bases"), or - when every group rolls whole or not at all and it is shorter - the groups that do not
    /// ("not Str bases"). Otherwise (the same groups as the class, or no attributed base rolls) the rolling bases by name when there are at most 4
    /// distinct names, A-Z ("Jewels (Emerald)"), else "7 of 13 bases" | IMPLIES: an armour card answers his "is a freebooter cap index or is it which?";
    /// a wand modifier that skips some wands (every wand is Int) reads "Wands (7 of 13 bases)", not "some Int bases"; the mark never says "some bases".
    /// </summary>
    static string Which(Dictionary<BaseAttributes, int> rolling, Dictionary<BaseAttributes, int> all, List<string> rollingNames)
    {
        var rollingGroups = GroupOrder.Where(g => rolling.GetValueOrDefault(g) > 0).ToList();
        var classGroups = GroupOrder.Where(g => all.GetValueOrDefault(g) > 0).ToList();
        if (rollingGroups.Count == 0 || rollingGroups.SequenceEqual(classGroups))
        {
            var names = rollingNames.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            return names.Count is > 0 and <= 4 ? string.Join(", ", names) : $"{rolling.Values.Sum()} of {all.Values.Sum()} bases";
        }
        var on = new List<string>();
        var off = new List<string>();
        var partial = false;
        foreach (var g in GroupOrder)
        {
            var have = all.GetValueOrDefault(g);
            if (have == 0) continue;
            var rolls = rolling.GetValueOrDefault(g);
            var words = BaseChoice.AttributeWords(g);
            if (rolls == 0) off.Add(words);
            else if (rolls < have) { on.Add("some " + words); partial = true; }
            else on.Add(words);
        }
        var named = string.Join(", ", on) + " bases";
        if (partial || off.Count == 0) return named;
        var not = "not " + string.Join(", ", off) + " bases";
        return not.Length < named.Length ? not : named;
    }
}
