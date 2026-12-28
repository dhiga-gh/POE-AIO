using System.Collections.Concurrent;
using System.Text.Json;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>
/// The equipment bases an item can be made from on the price check page's "New item" (Dillon 12-06 03:27: "To be honest, doing like new item on price
/// check and then just giving you the button to open it as like a live search might also work. That we don't have to have two different menus that do
/// the live search."). Read from RePoE's base_items.min.json, the copy ItemNames already keeps in the data folder's cache - no download of its own.
/// </summary>
public static class EquipmentBases
{
    /// <summary>One base: its name, its item class as RePoE names it, the level it starts dropping at, and the character level it requires (RePoE's
    /// requirements.level; 0 when it has none). Dillon 12-06 05:09: "When note doesn't say drops from level 79, it should say that required level blank".</summary>
    public sealed record Base(string Name, string ItemClass, int DropLevel, int RequiredLevel)
    {
        /// <summary>The base's implicit lines as the game's files write them ("Gain (8-12) Life per enemy killed"); empty from RePoE's list (Dillon 12-11
        /// 15:51 UTC: "can we make it show the implicits on the bases too on the right section when selecting the base").</summary>
        public IReadOnlyList<string> Implicits { get; init; } = [];
        /// <summary>A weapon base's own damage, critical hit chance and attack speed from the game's files; null from RePoE's list and for a base that has
        /// none (Dillon 12-12 21:48 UTC: "This needs to show the implicit damage range of the crossbow as well.").</summary>
        public WeaponInfo? Weapon { get; init; }
    }

    /// <summary>
    /// The item classes offered. CLAUDE-CHOICE(new-item-classes): weapons, armour, offhands and jewellery; axes, flails and claws left out (Dillon 12-05
    /// 22:43: "Axes, flails, and claws don't exist"), bucklers left out (12-05 22:20: "Bucklers, no one uses these ... I kind of just want to leave them
    /// out"), jewels not offered (22:20: "let's just not even bother with jewels at this point"). Only bases RePoE marks "released".
    /// </summary>
    static readonly HashSet<string> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        "One Hand Sword", "Two Hand Sword", "One Hand Mace", "Two Hand Mace", "Spear", "Dagger", "Warstaff", "Wand", "Staff", "Bow", "Crossbow", "Sceptre",
        "TrapTool", "Talisman", "Shield", "Focus", "Quiver", "Helmet", "Body Armour", "Boots", "Gloves", "Ring", "Amulet", "Belt",
        "TowerShield", "Targe", "CrestShield",   // CLAUDE-CHOICE(shield-classes-1.0): for when RePoE names 1.0's classes (it still lists "Shield", 12-11)
    };

    /// <summary>True for a class whose bases are crafted on, so a normal one is worth what its item level is (ItemPricer.StartsWithLevel): the classes above, and
    /// those New item leaves out that the game still drops (bucklers, axes, flails, claws, jewels, charms).</summary>
    public static bool IsGear(string itemClass) => Classes.Contains(itemClass)
        || itemClass is "Buckler" or "One Hand Axe" or "Two Hand Axe" or "Flail" or "Claw" or "Jewel" or "UtilityFlask";

    static readonly object ArtLock = new();
    static Dictionary<string, (string Art, string Class)>? _art;

    /// <summary>
    /// The base's art in the game files, by base name: RePoE base_items' visual_identity.dds_file ("Ancestral Tiara" ->
    /// "Art/2DItems/Armours/Helmets/Basetypes/HelmetInt08.dds"; every one of the 5,496 bases in the cached copy has one, VERIFIED 12-06). For the
    /// price check's full item display (Dillon 12-06 06:52: "I'd rather just have the full item display"). Null when the name is not a base, or the
    /// cache file is not there yet. Any base RePoE lists, not only the ones offered above.
    /// CLAUDE-CHOICE(base-art-lazy): the app's start fills it as ItemNames.LoadAsync reads the cached file (UseArt), so a listing's parse never reads
    /// the file; without that (the Cli's parse-check starts no engine) it is read once, on the first ask; while the file is missing nothing is kept, so
    /// a later ask reads it once the app has downloaded it.
    /// A name RePoE lists twice takes a released base's art over an unreleased one's, as ItemNames does.
    /// </summary>
    public static string? ArtFor(string? baseName) => Entry(baseName)?.Art;

    /// <summary>The base's item class as RePoE names it ("Helmet", "Wand", "Two Hand Mace"), from the same table as ArtFor; null when not known. A
    /// listing's socketed rune keeps only the lines for this class (TradeItem.SocketsOf).</summary>
    public static string? ClassFor(string? baseName) => Entry(baseName)?.Class is { Length: > 0 } c ? c : null;

    static (string Art, string Class)? Entry(string? baseName)
    {
        if (string.IsNullOrEmpty(baseName)) return null;
        var art = _art;
        if (art is null)
            lock (ArtLock)
            {
                art = _art ??= LoadArt();
            }
        if (art != null && art.TryGetValue(baseName, out var e)) return e;
        return GameArt.TryGetValue(baseName, out var g) ? g : FileArt(baseName);
    }

    /// <summary>
    /// Round 126 (T174): an item neither RePoE's list nor New item knows (12-28: the new essences, Bat Idol, the new omens and Vision Runes on the Loot filter
    /// page) takes its art from the game's own files (data/game/bases.json), and no class (ClassFor stays RePoE's). VERIFIED 12-28: the page drew them blank.
    /// </summary>
    static (string Art, string Class)? FileArt(string name)
    {
        if (PoE2PriceTool.GameFiles.GameData.Current?.Bases is not { } bases) return null;
        var map = _fileArt;
        if (map == null || !ReferenceEquals(map.Of, bases))
            _fileArt = map = new FileArtMap(bases, bases.Bases.Where(b => b.Art.Length > 0 && b.Name.Length > 0).GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First().Art, StringComparer.OrdinalIgnoreCase));
        return map.Art.TryGetValue(name, out var art) ? (art, "") : null;
    }

    sealed record FileArtMap(BasesFile Of, Dictionary<string, string> Art);
    static FileArtMap? _fileArt;

    /// <summary>The art and class of the game files' bases RePoE does not list (1.0's new bases: Skinning Knife ...), kept as LoadGame reads them, so
    /// ArtFor and ClassFor know a base New item offers.</summary>
    static readonly ConcurrentDictionary<string, (string Art, string Class)> GameArt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// New item's bases from the game's own files (data/game/bases.json, the game-data reader's: the patch installed), of the offered classes (only
    /// null) or of these classes (New item's Other kind); RePoE's list (Load / LoadClasses) when that file is not there or holds no base.
    /// Dillon 12-11 15:51 UTC: "also seems like were missing daggers?" - RePoE's copy is 0.5's (13 daggers), the game's 1.0 files hold 24.
    /// CLAUDE-CHOICE(new-item-bases-1.0): New item lists the game files' bases; the Crafting page's builder and the tier check keep RePoE's list (their
    /// affixes come from RePoE's tags) | IMPLIES: a base new in 1.0 (Skinning Knife, Moon Dagger ...) is offered on New item, and its affixes come from
    /// the game's files as a copied item's do; the Crafting builder does not list it yet.
    /// CLAUDE-CHOICE(new-item-bases-1.0-rules): a name with "[" (unfinished) is never offered; a base the game tags not_for_sale is offered only when
    /// RePoE lists it released (the Golden demigod bases stay as before; Energy Blade, Keyblade, Ethereal Blade - skill-made - are not offered); a name
    /// the files hold twice in a class is offered once, the sellable row with the lowest drop level; the required level is the drop level (RePoE's two
    /// are equal for all 1,727 released item bases, VERIFIED 12-11); 1.0's shield classes (Tower Shield, Targe, Crest Shield) are offered, bucklers
    /// still not (his 12-05 22:20 words) | IMPLIES: the game files have no "released" flag, so a base the game holds but never drops would be offered -
    /// none was seen among the daggers (all 24 have drop levels).
    /// </summary>
    public static IReadOnlyList<Base> LoadGame(IReadOnlySet<string>? only = null)
    {
        var repoe = only is null ? Load() : LoadClasses(only);
        BasesFile? file;
        try { file = GameBasesSource.Get(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"The game files' bases not read: {ex.Message}; RePoE's list is offered");
            return repoe;
        }
        if (file is not { Bases.Count: > 0 }) return repoe;
        var released = repoe.Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<Base>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in file.Bases.Where(b => b is { Name.Length: > 0 } && !b.Name.Contains('[') && (only ?? Classes).Contains(b.Class))
                     .OrderBy(b => b.Tags.Contains("not_for_sale") ? 1 : 0).ThenBy(b => b.DropLevel))
        {
            if (b.Tags.Contains("not_for_sale") && !released.Contains(b.Name)) continue;
            if (!seen.Add(b.Name)) continue;
            list.Add(new Base(b.Name, b.Class, b.DropLevel, b.DropLevel) { Implicits = b.ImplicitLines, Weapon = b.Weapon });
            if (b.Art.Length > 0 && Entry(b.Name) is null) GameArt[b.Name] = (b.Art, b.Class);
        }
        if (list.Count == 0) return repoe;
        return list.OrderBy(b => b.ItemClass, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.DropLevel).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The art table built by ItemNames.LoadAsync as it reads the same file at the app's start, so a listing's parse never reads it again.</summary>
    internal static void UseArt(Dictionary<string, (string Art, string Class)> art)
    {
        lock (ArtLock) _art = art;
    }

    /// <summary>One base's entry into an art table: a released base's art wins over an unreleased one's of the same name. An entry that is not a JSON
    /// object is skipped, so one odd entry never fails the whole read.</summary>
    internal static void AddArt(Dictionary<string, (string Art, string Class)> art, HashSet<string> released, JsonElement b)
    {
        if (b.ValueKind != JsonValueKind.Object) return;
        var name = J.Str(b, "name");
        var dds = b.TryGetProperty("visual_identity", out var vi) ? J.Str(vi, "dds_file") : "";
        if (name.Length == 0 || dds.Length == 0) return;
        var isReleased = J.Str(b, "release_state") == "released";
        if (art.ContainsKey(name) && (!isReleased || released.Contains(name))) return;
        art[name] = (dds, J.Str(b, "item_class"));
        if (isReleased) released.Add(name);
    }

    static Dictionary<string, (string Art, string Class)>? LoadArt()
    {
        try
        {
            var file = Paths.Data("cache", "repoe-base_items.min.json");
            if (!File.Exists(file)) return null;
            using var stream = File.OpenRead(file);
            using var doc = JsonDocument.Parse(stream);
            var art = new Dictionary<string, (string Art, string Class)>(StringComparer.OrdinalIgnoreCase);
            var released = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject()) AddArt(art, released, prop.Value);
            return art;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Kept empty, so it is said once, not on every listing.
            Log.Warn($"Base art not read from RePoE's cached base list: {ex.Message}");
            return new Dictionary<string, (string Art, string Class)>();
        }
    }

    /// <summary>Every offered base, by class then drop level; empty when the cache file is not there yet (the app downloads it at start). The order is
    /// kept as it was, as the Crafting bases page lists them by drop level too.</summary>
    public static async Task<IReadOnlyList<Base>> LoadAsync(CancellationToken ct = default)
    {
        var file = Paths.Data("cache", "repoe-base_items.min.json");
        if (!File.Exists(file)) return [];
        await using var stream = File.OpenRead(file);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return From(doc);
    }

    /// <summary>LoadAsync read without waiting on anything (the tier check runs on the caller's thread: Engine.ClassFamilies); empty when the cache file
    /// is not there or does not read (logged).</summary>
    public static IReadOnlyList<Base> Load()
    {
        var file = Paths.Data("cache", "repoe-base_items.min.json");
        if (!File.Exists(file)) return [];
        try
        {
            using var stream = File.OpenRead(file);
            using var doc = JsonDocument.Parse(stream);
            return From(doc);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"RePoE's equipment bases not read from {file}: {ex.Message}");
            return [];
        }
    }

    /// <summary>
    /// The released bases of these classes, of any domain (a jewel's is "misc", a flask's "flask", a relic's "sanctum_relic"), as Load reads the offered
    /// ones - for New item's Other kind (Dillon 12-07 06:5x UTC: "Other could be things like jewels or something"; NewItemChoice.OtherClasses). Empty when
    /// the cache file is not there or does not read (logged).
    /// </summary>
    public static IReadOnlyList<Base> LoadClasses(IReadOnlySet<string> classes)
    {
        var file = Paths.Data("cache", "repoe-base_items.min.json");
        if (!File.Exists(file)) return [];
        try
        {
            using var stream = File.OpenRead(file);
            using var doc = JsonDocument.Parse(stream);
            return From(doc, classes);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"RePoE's bases of {string.Join(", ", classes)} not read from {file}: {ex.Message}");
            return [];
        }
    }

    static IReadOnlyList<Base> From(JsonDocument doc, IReadOnlySet<string>? only = null)
    {
        var list = new List<Base>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var b = prop.Value;
            if ((only is null && J.Str(b, "domain") != "item") || J.Str(b, "release_state") != "released") continue;
            var cls = J.Str(b, "item_class");
            var name = J.Str(b, "name");
            if (name.Length == 0 || !(only ?? Classes).Contains(cls) || !seen.Add(name)) continue;
            // requirements is an object ({"level": 78, "strength": 50 ...}) or null; J.Int gives 0 for anything else.
            var required = b.TryGetProperty("requirements", out var req) ? J.Int(req, "level") : 0;
            list.Add(new Base(name, cls, J.Int(b, "drop_level"), required));
        }
        return list.OrderBy(b => b.ItemClass, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.DropLevel).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
