using System.Text.Json;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.GameArt;

/// <summary>
/// Names to art paths read from the game's own tables: a skill's icon (ActiveSkills: DisplayedName -> Icon_DDSFile, e.g. "Mana Drain" for Lifesprig's
/// "Grants Skill: Level 4 Mana Drain") kept in data/cache/skill-icons.json, and a unique's art (UniqueStashLayout: Words.Text -> ItemVisualIdentity.DDSFile)
/// kept in data/cache/unique-art.json. Both carry the game index's stamp (<see cref="GameFileBuilds.Stamp"/>, its size and time) and are built again
/// in the next open of the index once the game's files change - when the game data (data/game) is rebuilt too.
/// </summary>
public static class GameArtNames
{
    /// <summary>2: the maps carry support gems' icons too (T117), so a map written before them is built again once.</summary>
    public const int Format = 2;

    /// <summary>A support gem's icon sits in the skill map under this word and its gem name ("support: Ablation"), apart from the skills' names.</summary>
    public const string SupportKey = "support: ";

    sealed class NamesFile
    {
        public int Format { get; set; }
        public string Stamp { get; set; } = "";
        public DateTime BuiltUtc { get; set; }
        public string Table { get; set; } = "";
        public Dictionary<string, string> Art { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    static readonly object Lock = new();
    static NamesFile? _skills, _uniques;
    static Task<bool>? _building;
    static DateTime _nextTry;
    static int _failures;

    public static string SkillIconsFile => Paths.Data("cache", "skill-icons.json");
    public static string UniqueArtFile => Paths.Data("cache", "unique-art.json");

    /// <summary>A skill's icon path (the one form, e.g. "art/2dart/skillicons/manadrainweaponskill.dds") from the map on disk; null when the skill is not
    /// in it or the map is not built yet - which starts its build in the background (<see cref="SkillIconAsync"/> waits for it).</summary>
    public static string? SkillIcon(string? skillName) => Lookup(skillName, skills: true, out _);

    /// <summary>A unique's art path by its name ("Lifesprig"), as <see cref="SkillIcon"/>.</summary>
    public static string? UniqueArt(string? uniqueName) => Lookup(uniqueName, skills: false, out _);

    public static async Task<string?> SkillIconAsync(string? skillName)
    {
        var p = Lookup(skillName, skills: true, out var building);
        if (p != null || building is null) return p;
        await building;
        return Lookup(skillName, skills: true, out _);
    }

    /// <summary>A support gem's own icon by its gem name (SupportGems.Icon, T117), as <see cref="SkillIconAsync"/>.</summary>
    public static Task<string?> SupportIconAsync(string? gemName) =>
        string.IsNullOrWhiteSpace(gemName) ? Task.FromResult<string?>(null) : SkillIconAsync(SupportKey + gemName.Trim());

    public static async Task<string?> UniqueArtAsync(string? uniqueName)
    {
        var p = Lookup(uniqueName, skills: false, out var building);
        if (p != null || building is null) return p;
        await building;
        return Lookup(uniqueName, skills: false, out _);
    }

    /// <summary>The skill map's count of names (0 when not built), for the command line.</summary>
    public static int SkillCount { get { lock (Lock) return _skills?.Art.Count ?? 0; } }
    public static int UniqueCount { get { lock (Lock) return _uniques?.Art.Count ?? 0; } }

    /// <summary>Every name and path in a map (loading or building it first), for the command line's samples.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> AllAsync(bool skills)
    {
        Lookup("", skills, out var building);
        if (building != null) await building;
        lock (Lock) return new Dictionary<string, string>((skills ? _skills : _uniques)?.Art ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    static string? Lookup(string? name, bool skills, out Task<bool>? building)
    {
        building = null;
        lock (Lock)
        {
            _skills ??= Read(SkillIconsFile);
            _uniques ??= Read(UniqueArtFile);
        }
        var stamp = CurrentStamp();
        lock (Lock)
        {
            var map = skills ? _skills : _uniques;
            var stale = map is null || stamp != null && map.Stamp != stamp;
            // CLAUDE-CHOICE(names-retry-wait): a build that failed (no game for now, a table the schema no longer fits, the index not opened) is tried again
            // after 5, 10, 20, 40, then every 60 minutes (the reader's back-off), never at every ask; a build that succeeds resets it | IMPLIES: skill icons
            // and unique art come back within the wait once the cause passes, without a restart; an old schema on patch day costs one ~2 s open at those
            // times, its error's stack logged once and then one line.
            if (stale && stamp != null && (_building != null || DateTime.UtcNow >= _nextTry))
            {
                building = _building ??= GameArtFiles.WithTables(Build).ContinueWith(t =>
                {
                    lock (Lock)
                    {
                        _building = null;
                        _failures = t.Result ? 0 : _failures + 1;
                        _nextTry = t.Result ? default : DateTime.UtcNow.AddMinutes(Math.Min(60, 5 << Math.Min(_failures - 1, 4)));
                    }
                    return t.Result;
                }, TaskScheduler.Default);
            }
            // CLAUDE-CHOICE(names-stale-still-used): a map of older game files is still answered from while the new one is built | IMPLIES: right after
            // a patch a renamed skill may show no icon (or a moved one an old path, whose picture then is not found) until the build ends, seconds later.
            if (string.IsNullOrWhiteSpace(name) || map is null) return null;
            return map.Art.TryGetValue(name.Trim(), out var p) ? p : null;
        }
    }

    static string? CurrentStamp()
    {
        try { return GameArtFiles.Game is { Kind: GameInstall.Bundles } g ? GameFileBuilds.Stamp(g) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    static NamesFile? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var s = GameTables.OpenShared(file);
            var f = JsonSerializer.Deserialize<NamesFile>(s);
            if (f is null || f.Format != Format) return null;
            f.Art = new Dictionary<string, string>(f.Art, StringComparer.OrdinalIgnoreCase);
            return f;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Both maps from the open tables, written to the cache (whole, then moved in place).</summary>
    static void Build(GameTables t, GameInstall game)
    {
        var stamp = GameFileBuilds.Stamp(game);
        var skills = new NamesFile { Format = Format, Stamp = stamp, BuiltUtc = DateTime.UtcNow, Table = "ActiveSkills.DisplayedName -> Icon_DDSFile" };
        var active = t.Table("ActiveSkills");
        for (var r = 0; r < active.Rows; r++)
        {
            var name = active.Str(r, "DisplayedName").Trim();
            var icon = GameArtPaths.Normalize(active.Str(r, "Icon_DDSFile"));
            // CLAUDE-CHOICE(skill-icon-first-row): a name several rows share takes the first row's icon that has one | IMPLIES: a skill shown under the
            // same name in two forms (a weapon's and a gem's) shows the earlier row's icon.
            if (name.Length == 0 || icon is null || name.StartsWith('[')) continue;
            skills.Art.TryAdd(name, icon);
        }
        var supports = SupportIcons(t, skills.Art);
        var uniques = new NamesFile { Format = Format, Stamp = stamp, BuiltUtc = DateTime.UtcNow, Table = "UniqueStashLayout: Words.Text -> ItemVisualIdentity.DDSFile" };
        var layout = t.Table("UniqueStashLayout");
        var words = t.Table("Words");
        var visual = t.Table("ItemVisualIdentity");
        // CLAUDE-CHOICE(unique-art-not-alternate): the unique's own rows first, its alternate art rows only for a name with no other | IMPLIES: a
        // unique shows its usual picture, never a league's alternate one.
        foreach (var alternate in new[] { false, true })
            for (var r = 0; r < layout.Rows; r++)
            {
                if (layout.Bool(r, "IsAlternateArt") != alternate) continue;
                if (layout.Ref(r, "WordsKey") is not { } w || w >= words.Rows || layout.Ref(r, "ItemVisualIdentityKey") is not { } v || v >= visual.Rows) continue;
                var name = words.Str(w, "Text").Trim();
                var art = GameArtPaths.Normalize(visual.Str(v, "DDSFile"));
                if (name.Length == 0 || art is null) continue;
                uniques.Art.TryAdd(name, art);
            }
        Write(SkillIconsFile, skills);
        Write(UniqueArtFile, uniques);
        lock (Lock)
        {
            _skills = skills;
            _uniques = uniques;
        }
        Log.Detail($"Game art: skill icons {skills.Art.Count - supports} of {active.Rows} active skills, {supports} support gem icons, unique art {uniques.Art.Count} of {layout.Rows} stash rows - " +
                   $"{SkillIconsFile}, {UniqueArtFile}");
    }

    /// <summary>
    /// T117 (Dillon 12-10 18:43 UTC: "seperately a lot of the images on the suppoort gems are not loaded"): each support gem's own icon -
    /// SupportGems.Icon, by the gem's name (SupportGems.SkillGem -> SkillGems.BaseItemType -> BaseItemTypes.Name) - put in the skill map under
    /// <see cref="SupportKey"/>. A table that is not there or no longer fits the schema leaves the supports out and the rest of the map as it is.
    /// Returns how many were added.
    /// </summary>
    static int SupportIcons(GameTables t, Dictionary<string, string> art)
    {
        try
        {
            var supports = t.Table("SupportGems");
            var gems = t.Table("SkillGems");
            var bases = t.Table("BaseItemTypes");
            if (!supports.Fits || !gems.Fits) { Log.Warn("Game art: SupportGems or SkillGems no longer fits the schema - support gems keep the stand-in"); return 0; }
            var added = 0;
            for (var r = 0; r < supports.Rows; r++)
            {
                var icon = GameArtPaths.Normalize(supports.Str(r, "Icon"));
                if (icon is null || supports.Ref(r, "SkillGem") is not { } g || g >= gems.Rows || gems.Ref(g, "BaseItemType") is not { } b || b >= bases.Rows) continue;
                var name = bases.Str(b, "Name").Trim();
                if (name.Length > 0 && art.TryAdd(SupportKey + name, icon)) added++;
            }
            return added;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn($"Game art: support gem icons not read ({ex.Message.TrimEnd('.')}) - support gems keep the stand-in");
            return 0;
        }
    }

    static void Write(string file, NamesFile f)
    {
        var tmp = $"{Paths.EnsureParent(file)}.{Environment.ProcessId}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(f, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }
}
