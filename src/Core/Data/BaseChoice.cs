using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Data;

/// <summary>A base's attributes: the ones its requirements name (a Str/Int body armour, a Dex helmet).</summary>
[Flags]
public enum BaseAttributes { None = 0, Str = 1, Dex = 2, Int = 4 }

/// <summary>config/base-favourites.json: the bases starred, by name.
/// CLAUDE-CHOICE(favourites-file-shape): an object with one list, "favourites", of base names (as stars.json has one list) | IMPLIES: another field
/// can be added beside the list later; a base is starred by its name whatever its class (the game's base names are one per class).</summary>
public sealed class BaseFavouritesFile
{
    public List<string>? Favourites { get; set; } = [];
}

/// <summary>
/// The base lists' order and his favourites, for the crafting page's bases and every class's list (Dillon 12-06 16:48: "Next thing is that these bases
/// should be in alphabetical order. Right now they're not in alphabetical order. I'd love to put in sections here if possible. Like there are just some
/// rings that are better than the other ones. So like specifically the rings that are better are like the prismatic and gold rings and the amethyst
/// rings. M, N, E, M, O, N, I, C rings are also good. And then vitalic rings are also good, and breach rings refined breach rings are good. But it'd be
/// good to have like a common, I don't know, I'll call it common, but like if we get favorites to this too, so they appear at the top, but otherwise
/// appears in alphabetical order, maybe would be ideal. And then the person can go ahead and save those rings. But that goes for all the things in all
/// these categories, like weapons too." ... "But for a like jewelry specifically, I think it's better if it's alphabetical." ... "And then also like it's
/// probably better if it goes like highest level to lowest level, just because like this level 1 things you're not really looking at anymore. It kind of
/// goes for everything. Like weapons too, you'd want like the highest required level ones first, because they're the ones that you're going to be making
/// the most. Again, with the favoriting system would be ideal.").
/// And a base's attributes (16:48: "One note as well for armor is that it'd probably be helpful if you could select like the base, like int dex, strength
/// sort of thing. ... Like is a freebooter cap index or is it which?"), from the game's own bases.json (12-06 10:04: "pretty much everything else I'd
/// love to pull from the game").
/// Thread-safe: every member may be called from any thread.
/// </summary>
public static class BaseChoice
{
    public const string FileName = "base-favourites.json";

    /// <summary>His seven rings (16:48), the favourites while config/base-favourites.json does not exist. All seven are bases in data/game/bases.json
    /// (VERIFIED 12-06).</summary>
    public static readonly IReadOnlyList<string> Default =
        ["Prismatic Ring", "Gold Ring", "Amethyst Ring", "Mnemonic Ring", "Vitalic Ring", "Breach Ring", "Refined Breach Ring"];

    /// <summary>The classes listed A-Z by name ("for a like jewelry specifically, I think it's better if it's alphabetical"); every other class goes by
    /// required level, highest first ("It kind of goes for everything").
    /// CLAUDE-CHOICE(belts-are-jewellery): Belt counts as jewellery with Ring and Amulet (his words name rings; the crafting page's own Jewellery button
    /// already holds Ring, Amulet, Belt) | IMPLIES: belts sort A-Z with rings and amulets, not by required level.</summary>
    static readonly HashSet<string> Jewellery = new(StringComparer.OrdinalIgnoreCase) { "Ring", "Amulet", "Belt" };

    static readonly object Gate = new();
    /// <summary>The favourites in the order they were starred (the file's order); swapped whole under Gate, read without it.</summary>
    static volatile IReadOnlyList<string>? _list;
    static volatile HashSet<string>? _set;

    /// <summary>Why base-favourites.json was not read (a mistake in it, or it could not be read), or null. While set, his seven rings are the favourites,
    /// a star click is refused (SetFavourite throws) and the file is never written over.
    /// CLAUDE-CHOICE(favourites-file-mistake-kept): as stars.json (Stars.Set): a file with a mistake is never written over and a star click is refused
    /// with the reason until it is corrected and the app restarted | IMPLIES: his hand edit is never lost to a click; the star can say why it did not
    /// change.</summary>
    public static string? LoadError { get; private set; }

    /// <summary>
    /// CLAUDE-CHOICE(favourites-read-once): the file is read once per run, at the first look | IMPLIES: a hand edit of base-favourites.json counts at the
    /// app's next start; a star click counts at once.
    /// </summary>
    static (IReadOnlyList<string> List, HashSet<string> Set) State()
    {
        var list = _list;
        var set = _set;
        if (list != null && set != null) return (list, set);
        lock (Gate)
        {
            if (_list == null || _set == null) Read();
            return (_list!, _set!);
        }
    }

    static void Read()
    {
        var path = Paths.Config(FileName);
        List<string> names;
        if (!File.Exists(path)) names = [.. Default];
        else
        {
            try
            {
                names = (ConfigStore.Load<BaseFavouritesFile>(FileName).Favourites ?? [])
                    .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // ConfigStore.Load logged a mistake; an unreadable file is said here.
                if (ex is not InvalidDataException) Log.Warn($"{FileName} could not be read ({ex.Message}); his seven rings are the favourites this run.");
                LoadError = ex.Message;
                names = [.. Default];
            }
        }
        Swap(names);
    }

    static void Swap(List<string> names)
    {
        _set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        _list = names.AsReadOnly();
    }

    /// <summary>The favourite bases' names, in the order they were starred.</summary>
    public static IReadOnlyCollection<string> Favourites => State().List;

    public static bool IsFavourite(string baseName) => !string.IsNullOrEmpty(baseName) && State().Set.Contains(baseName.Trim());

    /// <summary>
    /// Stars (on) or unstars a base of any class and saves base-favourites.json at once (through ConfigStore, as settings.json is). As Stars.Set: throws
    /// InvalidDataException while the file's read failed (LoadError), and IOException / UnauthorizedAccessException when the file cannot be written -
    /// the favourites in memory then stay as they were, so the star shows what is saved and the page can say why.
    /// </summary>
    public static void SetFavourite(string baseName, bool on)
    {
        if (string.IsNullOrWhiteSpace(baseName)) return;
        var name = baseName.Trim();
        lock (Gate)
        {
            var (list, set) = State();
            if (set.Contains(name) == on) return;
            if (LoadError != null)
                throw new InvalidDataException($"{FileName} was not changed, because its last read failed ({LoadError}). Correct the file and restart the app.");
            List<string> names = on ? [.. list, name] : list.Where(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            ConfigStore.Save(FileName, new BaseFavouritesFile { Favourites = names });
            Swap(names);
        }
    }

    /// <summary>
    /// The bases in the lists' order, without the game's placeholder bases ("[DNT] ...": GameModRolls.IsPlaceholderName, CLAUDE-CHOICE(dnt-names-out)):
    /// favourites first, then the rest; in each part a jewellery base (Ring, Amulet, Belt) A-Z by name, every other base
    /// by required level, highest first, then A-Z by name.
    /// CLAUDE-CHOICE(order-mixed-classes): a list of several classes keeps them apart inside each part, in the order each class first appears in the
    /// list given | IMPLIES: a one-class list (the crafting page's) is ordered only by the rules above; an "all classes" list keeps its classes grouped
    /// under the favourites.
    /// CLAUDE-CHOICE(order-name-compare): names compare A-Z ignoring case, by character code (as EquipmentBases sorts) | IMPLIES: the same order on every
    /// machine whatever its language settings.
    /// </summary>
    public static IReadOnlyList<EquipmentBases.Base> Order(IEnumerable<EquipmentBases.Base> bases)
    {
        var all = bases.Where(b => b is not null && !GameModRolls.IsPlaceholderName(b.Name)).ToList();
        var set = State().Set;
        var classRank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in all) classRank.TryAdd(b.ItemClass, classRank.Count);
        return all
            .OrderBy(b => set.Contains(b.Name) ? 0 : 1)
            .ThenBy(b => classRank[b.ItemClass])
            .ThenByDescending(b => Jewellery.Contains(b.ItemClass) ? 0 : b.RequiredLevel)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---- attributes -------------------------------------------------------------------------------------------------------------------------------

    static readonly object AttrGate = new();
    sealed record AttrMap(BasesFile Source, Dictionary<string, BaseAttributes> ByName);
    static volatile AttrMap? _attrs;

    /// <summary>The attributes of AttributeWords' words ("Str", "Dex/Int"), null for none or anything else.</summary>
    public static BaseAttributes? ParseAttributes(string? words)
    {
        var a = BaseAttributes.None;
        foreach (var w in (words ?? "").Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            a |= w.ToLowerInvariant() switch { "str" => BaseAttributes.Str, "dex" => BaseAttributes.Dex, "int" => BaseAttributes.Int, _ => 0 };
        return a == BaseAttributes.None ? null : a;
    }

    /// <summary>The game's tag on an armour base of these attributes ("str_dex_armour"), as GameModCatalogue.Kinds names the kinds.</summary>
    public static string TagOf(BaseAttributes a) => AttributeWords(a).ToLowerInvariant().Replace('/', '_') + "_armour";

    /// <summary>The seven groups in the order the pages list them: one attribute, then two, then all three.</summary>
    public static readonly IReadOnlyList<BaseAttributes> Groups =
    [
        BaseAttributes.Str, BaseAttributes.Dex, BaseAttributes.Int, BaseAttributes.Str | BaseAttributes.Dex, BaseAttributes.Str | BaseAttributes.Int,
        BaseAttributes.Dex | BaseAttributes.Int, BaseAttributes.Str | BaseAttributes.Dex | BaseAttributes.Int,
    ];

    /// <summary>"Str", "Dex", "Int", "Str/Dex", "Str/Int", "Dex/Int", "Str/Dex/Int"; "" for none.</summary>
    public static string AttributeWords(BaseAttributes a) =>
        string.Join("/", new[] { (BaseAttributes.Str, "Str"), (BaseAttributes.Dex, "Dex"), (BaseAttributes.Int, "Int") }.Where(x => a.HasFlag(x.Item1)).Select(x => x.Item2));

    /// <summary>The attributes a base's requirements name (strength, dexterity, intelligence above 0).</summary>
    public static BaseAttributes FromRequirements(Requirements? r) =>
        r is null ? BaseAttributes.None
        : (r.Str > 0 ? BaseAttributes.Str : 0) | (r.Dex > 0 ? BaseAttributes.Dex : 0) | (r.Int > 0 ? BaseAttributes.Int : 0);

    /// <summary>The attributes a base's armour or shield tag names (str_armour, dex_int_armour, str_dex_shield ...); None when it has none.</summary>
    public static BaseAttributes FromTags(IEnumerable<string>? tags)
    {
        var a = BaseAttributes.None;
        foreach (var t in tags ?? [])
        {
            if (t is null) continue;
            var stem = t.EndsWith("_armour", StringComparison.Ordinal) ? t[..^7] : t.EndsWith("_shield", StringComparison.Ordinal) ? t[..^7] : null;
            if (stem is null) continue;
            var parts = stem.Split('_');
            if (parts.Length == 0 || parts.Any(p => p is not ("str" or "dex" or "int"))) continue;
            foreach (var p in parts) a |= p switch { "str" => BaseAttributes.Str, "dex" => BaseAttributes.Dex, _ => BaseAttributes.Int };
        }
        return a;
    }

    /// <summary>
    /// One base's attributes - one rule for the crafting page's choice and the modifier cards' marks (GameModRolls): its armour or shield tag's
    /// (str_armour, dex_int_armour, str_dex_shield ...), its requirements when it has no such tag (weapons: a bow's Dex).
    /// CLAUDE-CHOICE(attributes-tag-first): the game's own armour tag first, the requirements only without one | IMPLIES: the 41 armour bases with no
    /// attribute requirement (12-06: Rusted Cuirass, Twig Circlet ...) show their group (Rusted Cuirass: Str), the 13 rows whose requirements differ from
    /// their tag (Runeforged Exquisite Vest: requirements Dex/Int, tag dex_armour) show the tag's (Dex) - so a "(Dex bases)" card and the Dex choice
    /// agree; a base with neither (the Golden demigod pieces, a ring) shows none.
    /// </summary>
    public static BaseAttributes AttributesOfBase(BaseInfo b)
    {
        var t = FromTags(b.Tags);
        return t != BaseAttributes.None ? t : FromRequirements(b.Requirements);
    }

    /// <summary>
    /// A base's attributes by name, from the game's own data/game/bases.json; None when the base is not there (or the file is not).
    /// CLAUDE-CHOICE(attributes-name-repeated): a name the game gives several rows takes their attributes (AttributesOfBase) when they agree, else the
    /// first row's | IMPLIES: the five names whose rows' requirements differ (12-06: Runeforged Grasping Mail ... all Runeforged / Runemastered) share
    /// one armour tag, so they agree under AttributesOfBase; "game-data attributes" prints any name whose rows still differ.
    /// </summary>
    public static BaseAttributes AttributesOf(string baseName)
    {
        if (string.IsNullOrWhiteSpace(baseName)) return BaseAttributes.None;
        var map = AttributeMap();
        return map != null && map.TryGetValue(baseName.Trim(), out var a) ? a : BaseAttributes.None;
    }

    static Dictionary<string, BaseAttributes>? AttributeMap()
    {
        var file = GameBasesSource.Get();
        if (file is null) return null;
        if (_attrs is { } c && ReferenceEquals(c.Source, file)) return c.ByName;
        lock (AttrGate)
        {
            if (_attrs is { } c2 && ReferenceEquals(c2.Source, file)) return c2.ByName;
            var map = new Dictionary<string, BaseAttributes>(StringComparer.OrdinalIgnoreCase);
            // A row with no name (a hand-edited or damaged file) is skipped, never thrown on.
            foreach (var g in (file.Bases ?? []).Where(b => b is { Name.Length: > 0 }).GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase))
                map[g.Key] = g.Select(AttributesOfBase).First();
            _attrs = new AttrMap(file, map);
            return map;
        }
    }
}
