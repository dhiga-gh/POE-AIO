using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>
/// Names for GGG's internal item ids (the Currency Exchange names items by them) and each base's item class, from RePoE's PoE2 export
/// (repoe-fork.github.io/poe2: a community copy of the game's data, checked 12-05 to name the exchange's ids). Cached for 7 days.
/// </summary>
public sealed class ItemNames
{
    internal const string Url = "https://repoe-fork.github.io/poe2/base_items.min.json";
    internal static string CacheFile => Paths.Data("cache", "repoe-base_items.min.json");
    readonly Dictionary<string, string> _idToName = [];
    readonly Dictionary<string, string> _nameToId = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _nameToClass = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string[]> _nameToTags = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (int W, int H)> _nameToSize = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The slots a base takes in a stash tab, as RePoE's list has it; null when it does not know the base.</summary>
    public (int W, int H)? SizeOf(string baseName) => _nameToSize.TryGetValue(baseName, out var size) ? size : null;

    // Release day (Dillon 12-06 09:48: "we go ahead and copy an item with a base type you don't recognize ... I still want everything to function"):
    // the names come in layers. RePoE's (the dictionaries above, read once at start) and three more, each an immutable snapshot swapped whole, as the
    // game's files are read on a worker thread (GameMods.Ready) and the trade site's list is refreshed while a check runs.
    // CLAUDE-CHOICE(lookup-order): game files first, then RePoE, then the trade site's lists, then learned-from-copies | IMPLIES: where the game's files
    // and RePoE disagree on a base's class or tags, the game's files win (his 10:04: "everything ... I'd love to pull from the game"); a learned entry is
    // only ever a last resort.
    sealed record GameBaseRow(string Class, string[]? Tags, string Id);
    sealed record GameLayer(IReadOnlyDictionary<string, GameBaseRow> Bases, IReadOnlyDictionary<string, string> IdToName,
        IReadOnlyDictionary<string, string> ClassIdByName, IReadOnlyDictionary<string, string> ClassNameById);
    static readonly GameLayer NoGame = new(new Dictionary<string, GameBaseRow>(), new Dictionary<string, string>(), new Dictionary<string, string>(),
        new Dictionary<string, string>());
    volatile GameLayer _game = NoGame;
    volatile IReadOnlyDictionary<string, string> _learned = new Dictionary<string, string>();
    volatile IReadOnlySet<string>? _tradeTypes;

    /// <summary>A base's tags ("weapon", "mace", "two_hand_weapon" ...): which mods can roll on it (RePoE's spawn weights name them). The game's
    /// files' tags first (lookup-order); a base learned from a copy has none - no tags are guessed for a new base.</summary>
    public IReadOnlyList<string>? Tags(string baseName) =>
        _game.Bases.GetValueOrDefault(baseName)?.Tags is { } game ? game : _nameToTags.GetValueOrDefault(baseName);

    public string? Name(string id) => _idToName.GetValueOrDefault(id) ?? _game.IdToName.GetValueOrDefault(id);
    public string? Id(string name) => _game.Bases.GetValueOrDefault(name) is { Id.Length: > 0 } g ? g.Id : _nameToId.GetValueOrDefault(name);
    /// <summary>A base's item class: the game's files, else RePoE, else learned from an earlier copy (lookup-order). The trade site's list names no class.</summary>
    public string? ItemClass(string baseName) =>
        _game.Bases.GetValueOrDefault(baseName)?.Class ?? _nameToClass.GetValueOrDefault(baseName) ?? _learned.GetValueOrDefault(baseName);
    public int Count => _idToName.Count;

    /// <summary>Which layer knows a base: "game files", "RePoE", "trade site", "learned", or null when none does (lookup-order).</summary>
    public string? SourceOf(string baseName) =>
        baseName.Length == 0 ? null
        : _game.Bases.ContainsKey(baseName) ? "game files"
        : _nameToClass.ContainsKey(baseName) ? "RePoE"
        : _tradeTypes?.Contains(baseName) == true ? "trade site"
        : _learned.ContainsKey(baseName) ? "learned"
        : null;

    /// <summary>The game's class id for a class's name or id as the game's files have it ("Spears" -> "Spear", "Quarterstaves" -> "Warstaff"), or null.</summary>
    public string? GameClassId(string classText) => _game.ClassIdByName.GetValueOrDefault(classText);

    /// <summary>The game's own name for a class id ("Warstaff" -> "Quarterstaves", "TrapTool" -> the game's name), or null when the game's files are not
    /// loaded or do not name it - for what he reads, never the id.</summary>
    public string? GameClassName(string classId) => _game.ClassNameById.GetValueOrDefault(classId);

    /// <summary>Every class id RePoE's bases name ("Spear", "Body Armour" ...).</summary>
    public IReadOnlyCollection<string> RePoEClasses => _repoeClasses ??= _nameToClass.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
    HashSet<string>? _repoeClasses;

    /// <summary>
    /// The game's own bases and classes (Dillon 12-06 10:04: "pretty much everything else I'd love to pull from the game"): data/game/bases.json
    /// (GameData: every base with its class and tags, and every class) and game-mods.json (GameMods: the bases of the classes in his scope with their
    /// tags), the first filling what the second lacks. Either may be null. Swapped in whole.
    /// </summary>
    public void UseGame(PoE2PriceTool.GameFiles.GameModCatalogue? mods, PoE2PriceTool.GameFiles.BasesFile? bases)
    {
        var rows = new Dictionary<string, GameBaseRow>(StringComparer.OrdinalIgnoreCase);
        var ids = new Dictionary<string, string>();
        var classes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var classNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // R9 (the T1b review): about 90 names have more than one row in the game's files (Golden Visage: a not_for_sale/demigods row and the one that
        // drops; Runemastered Venerable Defender: three Shield rows and a Buckler). The first row no longer wins as it comes.
        // CLAUDE-CHOICE(game-row-pick): a released row (no not_for_sale, demigods or unreleased tag) beats one that is not; between rows alike in that, one
        // whose class is RePoE's class for the name beats one whose class is not; else the first stands (bases.json before game-mods.json) | IMPLIES: where
        // the game's own rows disagree with each other, RePoE breaks the tie; where every row agrees, the game's files still win over RePoE (lookup-order).
        // Round 127, Dillon 12-28, of a Faded Crisis Fragment copied 19:48 UTC and priced "Nothing notable": "Searching fragments is broken. This is not something that
        // you need to, this is something that's available in the exchange." VERIFIED: the game's files name it three times - Pinnacle/PinnacleKey2 (class
        // PinnacleKey_OLD, which has no name), Pinnacle/BurningMonolithKey2 (Pinnacle Keys) and a quest item - and the old row won, so its id found no
        // exchange price (the exchange trades BurningMonolithKey2). 35 names had a row in such a class beside a live one (the Crisis and Calamity
        // fragments, Origin and Sevira's keys, Head of the King, Breachstone, the invitations ...).
        // CLAUDE-CHOICE(game-row-live-class): a row whose class has a name, is not an "_OLD" class and is not a quest item beats every other row first |
        // IMPLIES: those 35 names take their live row's class and id (the exchange's, the trade site's); the rest is picked as before.
        bool Live(string cls) => classNames.TryGetValue(cls, out var named) && named.Length > 0 && !cls.EndsWith("_OLD", StringComparison.OrdinalIgnoreCase)
            && !cls.Equals("QuestItem", StringComparison.OrdinalIgnoreCase);
        int Rank(string name, string cls, IReadOnlyCollection<string> tags) =>
            (Live(cls) ? 4 : 0)
            + (tags.Any(t => t is "not_for_sale" or "demigods" or "unreleased") ? 0 : 2)
            + (_nameToClass.GetValueOrDefault(name) is { } repoe && repoe.Equals(cls, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        var ranks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        bool Take(string name, string cls, IReadOnlyCollection<string> tags)
        {
            var rank = Rank(name, cls, tags);
            if (ranks.TryGetValue(name, out var had) && had >= rank) return false;
            ranks[name] = rank;
            return true;
        }
        if (bases != null)
        {
            foreach (var c in bases.Classes)
            {
                if (c.Id.Length == 0) continue;
                classes.TryAdd(c.Id, c.Id);
                if (c.Name.Length > 0) classes.TryAdd(c.Name, c.Id);
                if (c.Name.Length > 0) classNames.TryAdd(c.Id, c.Name);
            }
            foreach (var b in bases.Bases)
            {
                if (b.Name.Length == 0 || b.Class.Length == 0) continue;
                if (b.Id.Length > 0) ids.TryAdd(b.Id, b.Name);
                if (Take(b.Name, b.Class, b.Tags)) rows[b.Name] = new GameBaseRow(b.Class, b.Tags.Count > 0 ? b.Tags.ToArray() : null, b.Id);
            }
        }
        if (mods != null)
            foreach (var c in mods.Classes)
            {
                if (c.Id.Length == 0) continue;
                classes.TryAdd(c.Id, c.Id);
                if (c.Name.Length > 0) classes.TryAdd(c.Name, c.Id);
                if (c.Name.Length > 0) classNames.TryAdd(c.Id, c.Name);
                foreach (var b in c.Bases)
                    if (b.Name.Length > 0 && Take(b.Name, c.Id, b.Tags)) rows[b.Name] = new GameBaseRow(c.Id, b.Tags.Length > 0 ? b.Tags : null, "");
            }
        _game = new GameLayer(rows, ids, classes, classNames);
    }

    /// <summary>The bases learned from copies (LearnedItems: base -> class, no tags), the last layer.</summary>
    public void UseLearned(IReadOnlyDictionary<string, string> baseToClass) =>
        _learned = new Dictionary<string, string>(baseToClass, StringComparer.OrdinalIgnoreCase);

    /// <summary>The trade site's own base types (its data/items list, TradeItemList), for BaseIn and SourceOf; null while the app has no copy of it.</summary>
    public void UseTradeTypes(IEnumerable<string>? types) =>
        _tradeTypes = types is null ? null : new HashSet<string>(types, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The base type inside a magic item's type line ("Tyrannical Tawhoan Greatclub of Radiance" -> "Tawhoan Greatclub"): the longest base name
    /// the line holds as whole words, over the game's files', RePoE's and the trade site's names. Null when none is found.
    /// R4 (the T1b review): a base learned from a copy counts only as the whole type line - a made-up "Sapphire Ring of the Fox" learned from one copy is
    /// never found inside "Glinting Sapphire Ring of the Fox".
    /// </summary>
    public string? BaseIn(string typeLine)
    {
        if (typeLine.Length == 0) return null;
        if (SourceOf(typeLine) != null) return typeLine;
        string? best = null;
        IEnumerable<string> names = _game.Bases.Keys.Concat(_nameToClass.Keys);
        if (_tradeTypes is { } trade) names = names.Concat(trade);
        foreach (var name in names)
        {
            if (best != null && name.Length <= best.Length) continue;
            var at = typeLine.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var end = at + name.Length;
            var wholeWords = (at == 0 || typeLine[at - 1] == ' ') && (end == typeLine.Length || typeLine[end] == ' ');
            if (wholeWords) best = name;
        }
        return best;
    }

    public static async Task<ItemNames> LoadAsync(RequestGuard guard, CancellationToken ct = default)
    {
        var file = Paths.EnsureParent(Paths.Data("cache", "repoe-base_items.min.json"));
        if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
        {
            try
            {
                using var resp = await guard.SendAsync(Policies.Web, () => new HttpRequestMessage(HttpMethod.Get, Url), ct);
                if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                var tmp = file + ".tmp";
                await using (var fs = File.Create(tmp)) await resp.Content.CopyToAsync(fs, ct);
                File.Move(tmp, file, true);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && File.Exists(file))
            {
                Log.Warn($"RePoE item names not refreshed ({ex.Message}); using the copy from {File.GetLastWriteTime(file):g}.");
            }
        }

        return await ReadAsync(file, ct);
    }

    /// <summary>
    /// RePoE's base list from its copy in the data folder only - no request, whatever its age (the release-day re-read's learned check, after it asked
    /// for the file itself: SourceRefresh). Null when the copy is not there or does not read (logged).
    /// </summary>
    public static async Task<ItemNames?> FromCacheAsync(CancellationToken ct = default)
    {
        var file = CacheFile;
        if (!File.Exists(file)) return null;
        try { return await ReadAsync(file, ct); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"RePoE item names not read from {file}: {ex.Message}");
            return null;
        }
    }

    /// <summary>RePoE's base list read into the names (and, with useArt, the bases' art table: EquipmentBases.UseArt). Throws when the file does not
    /// read as RePoE's base list - the release-day re-read's check of a new copy (SourceRefresh) reads it so, without useArt.</summary>
    internal static async Task<ItemNames> ReadAsync(string file, CancellationToken ct, bool useArt = true)
    {
        var names = new ItemNames();
        var released = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Each base's art (EquipmentBases.ArtFor), from this same read: the price check's full item display (Dillon 12-06 06:52: "I'd rather just have
        // the full item display").
        var art = new Dictionary<string, (string Art, string Class)>(StringComparer.OrdinalIgnoreCase);
        var artReleased = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var stream = File.OpenRead(file);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            EquipmentBases.AddArt(art, artReleased, prop.Value);
            var name = J.Str(prop.Value, "name");
            if (name.Length == 0) continue;
            var isReleased = J.Str(prop.Value, "release_state") != "unreleased";
            names._idToName[prop.Name] = name;
            if (!names._nameToId.ContainsKey(name) || (isReleased && !released.Contains(name)))
            {
                names._nameToId[name] = prop.Name;
                var cls = J.Str(prop.Value, "item_class");
                if (cls.Length > 0) names._nameToClass[name] = cls;
                if (J.Int(prop.Value, "inventory_width") is > 0 and var w && J.Int(prop.Value, "inventory_height") is > 0 and var h) names._nameToSize[name] = (w, h);
                if (prop.Value.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
                    names._nameToTags[name] = tags.EnumerateArray().Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToArray();
                if (isReleased) released.Add(name);
            }
        }
        if (useArt) EquipmentBases.UseArt(art);
        return names;
    }
}

/// <summary>The trade site's stat list: each stat's text with # for its numbers ("+# to maximum Life") and its ids per kind.</summary>
public sealed partial class StatIndex
{
    readonly Dictionary<string, List<string>> _idsByText = [];
    readonly Dictionary<string, string> _textByKey = [];
    readonly HashSet<string> _ids = [];
    readonly List<(string Id, string Text)> _explicit = [];
    readonly Lazy<Dictionary<string, List<string>>> _loose;

    StatIndex() => _loose = new(() =>
    {
        var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (id, text) in _explicit)
        {
            var loose = Loose(text);
            if (!found.TryGetValue(loose, out var list)) found[loose] = list = [];
            if (!list.Contains(id)) list.Add(id);
        }
        return found;
    });

    public int Count => _textByKey.Count;

    public static async Task<StatIndex> LoadAsync(TradeClient trade, CancellationToken ct = default, TimeSpan? maxAge = null)
    {
        using var doc = await trade.DataAsync("stats", ct, maxAge);
        return Parse(doc);
    }

    /// <summary>The stat list from the site's data/stats answer (LoadAsync; Engine.RefreshTradeListsAsync when a copy has a line no stat matched).</summary>
    public static StatIndex Parse(JsonDocument doc)
    {
        var index = new StatIndex();
        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
            foreach (var entry in group.GetProperty("entries").EnumerateArray())
            {
                var id = J.Str(entry, "id");
                var text = SiteText(id, J.Str(entry, "text"));
                if (id.Length == 0 || text.Length == 0) continue;
                var norm = Normalize(text);
                if (!index._idsByText.TryGetValue(norm, out var list)) index._idsByText[norm] = list = [];
                list.Add(id);
                index._ids.Add(id);
                if (id.StartsWith("explicit.", StringComparison.Ordinal)) index._explicit.Add((id, text));
                index._textByKey.TryAdd(id[(id.IndexOf('.') + 1)..], text);
            }
        return index;
    }

    /// <summary>
    /// Stats the site writes in the same words as another stat, where this one is a weapon's own (local) line: kept here as "<words> (Local)", as the site
    /// itself writes shield armour ("#% increased Armour (Local)"), so every place that already looks for a weapon line's "(local)" twin finds it.
    /// Dillon 12-27, the price check's search of a weapon: "You are using the wrong crit chance mod ... the non-local one to weapons ... So can we change
    /// it for weapons so we're searching the other crit chance mod?" VERIFIED 12-27 from his picture: the site lists "#% increased Critical Hit Chance" as
    /// stat_587431675 first (row 1), then "for Spells", "for Attacks", "Monsters have", then stat_2375316951 (row 5, the one he marked) - the same order as
    /// its stat list. The app took the first.
    /// CLAUDE-CHOICE(local-same-words): only this pair - the other explicit stats sharing words (Spirit, all Attributes, Experience gain, Charm Slot,
    /// keystones, map lines) are not weapon damage lines | IMPLIES: a weapon's crit chance line (copied, picked or saved on a crafting base) searches
    /// stat_2375316951; gloves, helmets, amulets, foci and quivers keep stat_587431675; the words show "(Local)" only where the site's own text would.
    /// </summary>
    static readonly HashSet<string> LocalSameWords = new(StringComparer.Ordinal) { "stat_2375316951" };

    /// <summary>The words a stat is kept under: the site's, with " (Local)" added for a stat in LocalSameWords.</summary>
    static string SiteText(string id, string text) =>
        text.Length > 0 && LocalSameWords.Contains(id[(id.IndexOf('.') + 1)..]) && !text.EndsWith(" (Local)", StringComparison.OrdinalIgnoreCase) ? text + " (Local)" : text;

    /// <summary>The explicit id of a line's "(Local)" twin, when the site has one ("#% increased Critical Hit Chance" -> stat_2375316951); else null.</summary>
    public string? LocalExplicitId(string text) =>
        Normalize(text).EndsWith("(local)", StringComparison.Ordinal) ? null : ExplicitId(text + " (Local)");

    /// <summary>
    /// Stats the site writes in the same words as others where each one rolls on one kind of item only: (its key, the item class as RePoE names it,
    /// the game's stat behind it). Dillon 12-28, a copied wand's "56% more Spell Damage" line: "You're also searching the wrong more spell damage
    /// mod." VERIFIED 12-28 from Path of Building's PoE2 data (Data/ModItem.lua's tradeHashes per modifier, Data/QueryMods.lua's item types per stat):
    /// the wand's MoreSpellDamageOnWeapon and its mana hybrid are stat_586295982 (Wand), the staff's MoreSpellDamageOnTwoHandWeapon stat_2886964002
    /// (Staff), the focus's MoreSpellDamageOnFocus stat_3217704906 (Focus); the unique wand's and staff's "more Spell Fire Damage" stat_1727490735 and
    /// stat_2819922232. The site lists stat_2886964002 first, and the app took the first for every item. The same check gives crit chance's pair
    /// (round 117, kept as "(Local)" above) and nothing else on a rolled line.
    /// CLAUDE-CHOICE(class-same-words): these five, from every explicit text the site lists more than once (36) checked against PoB2's data - Spirit's,
    /// Daze's and Runic Ward's pairs are an implicit or rune id against an explicit one, or the right one already first; keystones, maps and the rest
    /// have no class | IMPLIES: a wand's, staff's or focus's line (copied, picked, saved on a crafting base, or a game modifier's) searches its own
    /// class's stat; a new same-words stat needs adding here.
    /// </summary>
    static readonly (string Key, string ItemClass, string GameStat)[] ClassBound =
    [
        ("stat_586295982", "Wand", "wand_mod_all_spell_damage_+%_final"),
        ("stat_2886964002", "Staff", "staff_mod_all_spell_damage_+%_final"),
        ("stat_3217704906", "Focus", "foci_mod_all_spell_damage_+%_final"),
        ("stat_1727490735", "Wand", "wand_mod_fire_spell_damage_+%_final"),
        ("stat_2819922232", "Staff", "staff_mod_fire_spell_damage_+%_final"),
    ];

    static string KeyOf(string id) => id[(id.IndexOf('.') + 1)..];

    /// <summary>
    /// One text's ids (every kind) with the stat an item's line rolls put first, when the text is one of ClassBound's: the stat behind the line's game
    /// stat (gameStats: a game modifier's own), else the item class's. only: drop the class-bound stats of other items (a game modifier's line, whose
    /// stat is known). The ids as they were when neither picks one.
    /// </summary>
    public static IReadOnlyList<string>? ForItem(IReadOnlyList<string>? ids, string? itemClass, IEnumerable<string>? gameStats = null, bool only = false)
    {
        if (ids is not { Count: > 1 } || !ids.Any(id => Array.Exists(ClassBound, c => c.Key == KeyOf(id)))) return ids;
        string? want = null;
        foreach (var s in gameStats ?? Array.Empty<string>())
            if (Array.Find(ClassBound, c => c.GameStat == s) is { Key: { } k } && ids.Any(id => KeyOf(id) == k)) { want = k; break; }
        if (want is null && itemClass is { Length: > 0 })
            want = Array.Find(ClassBound, c => c.ItemClass.Equals(itemClass, StringComparison.OrdinalIgnoreCase) && ids.Any(id => KeyOf(id) == c.Key)).Key;
        if (want is null) return ids;
        var bound = ids.Where(id => KeyOf(id) == want).ToList();
        var rest = ids.Where(id => KeyOf(id) != want && !(only && Array.Exists(ClassBound, c => c.Key == KeyOf(id))));
        return [.. bound, .. rest];
    }

    /// <summary>ExplicitId for an item's line: a class-bound stat (ClassBound) of the item's class first.</summary>
    public string? ExplicitId(string text, string? itemClass) =>
        ForItem(_idsByText.GetValueOrDefault(Normalize(text)), itemClass)?.FirstOrDefault(id => id.StartsWith("explicit."));

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>Lower case, markup and "+" signs removed (the PoE2 trade site writes "# to maximum Life", a person may write "+# to ..."), single spaces.</summary>
    public static string Normalize(string text) => Spaces().Replace(ItemMod.StripMarkup(text).Replace("+", "").ToLowerInvariant(), " ").Trim();

    /// <summary>The text of a stat key ("stat_3299347043" -> "+# to maximum Life").</summary>
    public string? TextForKey(string statKey) => _textByKey.GetValueOrDefault(statKey);

    /// <summary>The explicit id the search filters on for a stat's text, or null if the site has none.</summary>
    public string? ExplicitId(string text) => _idsByText.GetValueOrDefault(Normalize(text))?.FirstOrDefault(id => id.StartsWith("explicit."));

    public bool Knows(string text) => _idsByText.ContainsKey(Normalize(text));

    [GeneratedRegex(@"[+-]?\d+(\.\d+)?")] private static partial Regex Numbers();

    /// <summary>A line as an item shows it, in the stat list's terms: numbers as # ("+165% increased Physical Damage" -> "#% increased physical damage").</summary>
    public static string Pattern(string line) => Normalize(Numbers().Replace(line, "#"));

    /// <summary>Every id the site has for a stat text in Pattern's terms (explicit, implicit, fractured, rune ... of one stat), or null.</summary>
    public IReadOnlyList<string>? IdsFor(string pattern) => _idsByText.GetValueOrDefault(pattern);

    [GeneratedRegex(@"\s*\([^)]*\)")] private static partial Regex Brackets();
    [GeneratedRegex(@"\b(this |your )?(areas?|maps?)\b")] private static partial Regex MapWords();
    [GeneratedRegex(@"\b(an|a|#) additional\b")] private static partial Regex Additional();
    [GeneratedRegex(@"\bcontains? an? (?!additional)")] private static partial Regex ContainsA();
    [GeneratedRegex(@"\b([a-z]+(?:x|ss)(?=es\b)|[a-z]{3,}[a-rt-z](?=s\b))e?s\b")] private static partial Regex Plurals();

    /// <summary>
    /// A map line's words with what varies taken out: "Map contains 2 additional Rare Chests", "Map contains an additional Rare Chest" and "Area contains an
    /// additional Rare Chest" are one (round 64). VERIFIED 12-17 with every tablet modifier of the game's files: the site's list holds only the one-of-it wording
    /// of seven of them ("an additional Rare Chest", "for 1 second"), and "(Gold Piles)" after the gold line's.
    /// </summary>
    public static string Loose(string line)
    {
        var s = MapWords().Replace(Brackets().Replace(Pattern(line), ""), "map");
        return Spaces().Replace(Plurals().Replace(ContainsA().Replace(Additional().Replace(s, "# additional"), "contains # additional "), "$1"), " ").Trim();
    }

    /// <summary>The explicit ids the site has for a tablet's line, whatever its number does to the words; null when it has none.</summary>
    public IReadOnlyList<string>? LooseIdsFor(string line) => _loose.Value.GetValueOrDefault(Loose(line));

    /// <summary>Every explicit id that says the same of a map as this one, itself first: an additional Shrine, Strongbox, Essence or Azmeri Spirit has two (an
    /// Overseer tablet's and the others').</summary>
    public IReadOnlyList<string> AlikeForMaps(string statKey)
    {
        var id = "explicit." + statKey;
        return [.. _explicit.Where(x => x.Id == id).Select(x => Loose(x.Text)).Where(t => t.Contains("map", StringComparison.Ordinal))
            .SelectMany(t => _loose.Value.GetValueOrDefault(t) ?? []).Prepend(id).Distinct()];
    }

    /// <summary>True when the site has this stat id ("explicit.stat_3299347043").</summary>
    public bool HasId(string id) => _ids.Contains(id);

    /// <summary>Stat texts holding the words, to help write the JSON files.</summary>
    public IEnumerable<string> Find(string words)
    {
        var w = Normalize(words);
        return _idsByText.Where(kv => kv.Key.Contains(w)).Select(kv => $"{_textByKey[kv.Value[0][(kv.Value[0].IndexOf('.') + 1)..]]}   [{string.Join(", ", kv.Value)}]").Take(60);
    }
}
