namespace PoE2PriceTool.GameFiles;

/// <summary>
/// What the game's tables say about modifiers, for the item classes in his scope: every modifier entry (a mod of the Mods table, or an augment's row
/// of SoulCoreStats) with its lines' text, and per item class the rules that put entries in poe2db's groups. This is what data/cache/game-mods.json
/// holds; the groups themselves are worked out from it when asked (GameModCatalogue), per class or per base.
/// </summary>
public sealed class GameModData
{
    public int Format { get; set; }
    /// <summary>The game's index (size and time), the schema's hash and the text files' times: a different key means the game (or a text file) changed.</summary>
    public string Key { get; set; } = "";
    public string Schema { get; set; } = "";
    public DateTime BuiltUtc { get; set; }
    /// <summary>Tables whose rows no longer fit the schema when this was built: their part is the last good cache's (GAME TABLE CHANGED).</summary>
    public List<string> TablesKept { get; set; } = [];
    public List<GameEntry> Entries { get; set; } = [];
    public List<GameClass> Classes { get; set; } = [];
    /// <summary>The text renderer's check on this build: lines whose numbers were put back from the game's values, and how many came out as RePoE's.</summary>
    public int RenderChecked { get; set; }
    public int RenderEqual { get; set; }
    /// <summary>How long the build took, ms (opening the index, reading the tables, the .it files, the lines' text), for the log.</summary>
    public Dictionary<string, long> Timing { get; set; } = [];
    /// <summary>Each group's rows summed over every class in scope (GameMods.GroupRows), worked out once when built: what the next build is compared
    /// with (GAME DATA SHRANK), and the launch's counts without working the groups out again. Null in a cache written before it was kept.</summary>
    public Dictionary<string, int>? GroupRows { get; set; }
    /// <summary>The parts whose tables changed when there was no earlier cache to keep them from: empty in this build, so it is never cached.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<string> PartsNotRead { get; set; } = [];
}

/// <summary>
/// One modifier entry. Gen: the game's generation type (1 prefix, 2 suffix, 3 unique - Orb of Sacrifice's upgrades, 5 corrupted), 0 for an augment's row.
/// Domain: the game's mod domain (1 item, 28 desecrated; GameModRules.Domain*), 0 for an augment's row. Spawn: the game's spawn tags and weights in
/// order (the first tag a base has decides). Min / Max: each stat's roll, the game's own numbers.
/// </summary>
public sealed class GameEntry
{
    public string Id { get; set; } = "";
    public int Domain { get; set; }
    public int Gen { get; set; }
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public string Type { get; set; } = "";
    public string[] SpawnTags { get; set; } = [];
    public int[] SpawnWeights { get; set; } = [];
    public string[] ImplicitTags { get; set; } = [];
    public bool EssenceOnly { get; set; }
    /// <summary>True for an augment the game marks socket-bound (SoulCores.IsSocketBound): once socketed it cannot be replaced or taken out, so its socket
    /// holds no rune (Net.TradeItem.OpenSockets). An augment's or a bonded line's row only.</summary>
    public bool SocketBound { get; set; }
    public string[] Stats { get; set; } = [];
    public int[] Min { get; set; } = [];
    public int[] Max { get; set; } = [];
    public List<GameLine> Lines { get; set; } = [];

    /// <summary>The game's rule: the first spawn tag the base has decides, and the mod can roll when its weight is above 0.</summary>
    public bool Spawns(IReadOnlyCollection<string> tags)
    {
        for (var i = 0; i < SpawnTags.Length; i++)
            if (tags.Contains(SpawnTags[i])) return i < SpawnWeights.Length && SpawnWeights[i] > 0;
        return false;
    }

    /// <summary>True when one of its spawn tags is this tag with a weight above 0.</summary>
    public bool HasTag(string tag)
    {
        for (var i = 0; i < SpawnTags.Length; i++)
            if (SpawnTags[i] == tag && i < SpawnWeights.Length && SpawnWeights[i] > 0) return true;
        return false;
    }
}

/// <summary>One base of a class with its tags (BaseItemTypes.Tags and its .it file chain's, as the game reads them).</summary>
public sealed record GameBase(string Name, string[] Tags);

/// <summary>A soul core that adds a tag to the item (warping_rune_add_item_tag_N -> Expedition2WarpingRuneStatToTag), and its name - the group's name.</summary>
public sealed record SoulCoreTag(string Tag, string Name);

/// <summary>An essence's outcome on a class: the mod's id, the essence's name, and whether it is a Perfect Essence or an Alloy (Essences.Tier 1 or 2).</summary>
public sealed record EssenceRef(string Mod, string Essence, bool Perfect);

/// <summary>One item class in his scope and the rules for its groups, each from the tables named.</summary>
public sealed class GameClass
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<GameBase> Bases { get; set; } = [];
    /// <summary>A bone (AbyssBenchTicketTypes with no tag) is usable on the class: Desecrated Modifiers.</summary>
    public bool Desecrated { get; set; }
    /// <summary>The tags a bone adds (AbyssBenchTicketTypes.Tag - the Altered Collarbone's breach_desecration): Otherworldly.</summary>
    public string[] OtherworldlyTags { get; set; } = [];
    /// <summary>genesis_tree_minion / genesis_tree_caster when the Genesis Tree's subtree named for the class unlocks them (Brequel*).</summary>
    public string[] GenesisTags { get; set; } = [];
    public List<SoulCoreTag> SoulCoreTags { get; set; } = [];
    public List<EssenceRef> Essences { get; set; } = [];
    /// <summary>Entry ids of the augments (SoulCoreStats.Stats) and the bonded lines (SoulCoreStats.BondedStats) the class can take.</summary>
    public List<string> Augments { get; set; } = [];
    public List<string> Bonded { get; set; } = [];
}
