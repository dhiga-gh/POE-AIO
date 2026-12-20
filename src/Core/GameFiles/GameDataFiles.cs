using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoE2PriceTool.GameFiles;

// The shapes of data/game/*.json, the Compendium's data (Dillon 12-06 09:47: "being filled by like a JSON sort of thing. That way, it's easy for us to
// update."). Written by GameDataBuilder through GameData; read back by GameData.LoadAsync.
// CLAUDE-CHOICE(game-data-shapes): the file names and shapes the game-data spec proposes (scratchpad game_data_spec.md 1.5, 2.3, 3.3, 4.3), camelCase,
// every file with a "format" number | IMPLIES: the Compendium reads these classes; a change of shape bumps GameData.Format and rebuilds the files.

/// <summary>The JSON options every data/game file is written and read with.</summary>
public static class GameDataJson
{
    /// <summary>
    /// CLAUDE-CHOICE(game-data-json-relaxed): written unindented with relaxed escaping, so "+", "&lt;" and quotes stay as they are | IMPLIES: the files
    /// read as plain text in an editor (one long line each); they are never put in a web page as they are.
    /// </summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        Converters = { new TagWeightConverter() },
    };
}

/// <summary>A tag and its weight, written as the spec's pair: ["body_armour", 1].</summary>
public readonly record struct TagWeight(string Tag, int Weight);

sealed class TagWeightConverter : JsonConverter<TagWeight>
{
    public override TagWeight Read(ref Utf8JsonReader r, Type typeToConvert, JsonSerializerOptions options)
    {
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("a tag weight is [tag, weight]");
        r.Read();
        var tag = r.GetString() ?? "";
        r.Read();
        var w = r.GetInt32();
        r.Read();
        if (r.TokenType != JsonTokenType.EndArray) throw new JsonException("a tag weight is [tag, weight]");
        return new TagWeight(tag, w);
    }

    public override void Write(Utf8JsonWriter w, TagWeight value, JsonSerializerOptions options)
    {
        w.WriteStartArray();
        w.WriteStringValue(value.Tag);
        w.WriteNumberValue(value.Weight);
        w.WriteEndArray();
    }
}

// ---- modifiers.json -----------------------------------------------------------------------------------------------------------------------------

public sealed class ModifiersFile
{
    public int Format { get; set; }
    /// <summary>The game's domain numbers and their names (the spec's table 1.4).</summary>
    public Dictionary<string, string> Domains { get; set; } = [];
    public Dictionary<string, string> GenerationTypes { get; set; } = [];
    /// <summary>Every tag a mod names (its own, the ones it adds, its spawn and generation tags) and the game's shown name ("" = a hidden tag).</summary>
    public List<TagInfo> Tags { get; set; } = [];
    public List<ModInfo> Mods { get; set; } = [];
}

public sealed record TagInfo(string Id, string Shown);

public sealed class ModInfo
{
    public string Id { get; set; } = "";
    /// <summary>The affix name ("Hale"); empty for uniques' and implicits' mods.</summary>
    public string Name { get; set; } = "";
    public string Domain { get; set; } = "";
    public string Generation { get; set; } = "";
    /// <summary>ModType.Name (RePoE's "type").</summary>
    public string Type { get; set; } = "";
    /// <summary>ModFamily ids (RePoE's "groups").</summary>
    public List<string> Families { get; set; } = [];
    /// <summary>The item level the mod needs; MaxLevel its ceiling.</summary>
    public int Level { get; set; }
    public int MaxLevel { get; set; }
    /// <summary>The mod's own tags (Mods.ImplicitTags: attack, physical, life ...).</summary>
    public List<string> Tags { get; set; } = [];
    /// <summary>Tags the mod adds to its item (Mods.Tags).</summary>
    public List<string> AddsTags { get; set; } = [];
    public bool EssenceOnly { get; set; }
    /// <summary>Spawn weights by tag, in the game's order: the first tag the base has decides.</summary>
    public List<TagWeight> Spawn { get; set; } = [];
    /// <summary>Mods.GenerationWeight_*: empty in every mod today (kept so a patch that fills it is seen).</summary>
    public List<TagWeight> GenerationWeights { get; set; } = [];
    /// <summary>Any spawn weight above 0.</summary>
    public bool Rolls { get; set; }
    public List<StatRoll> Stats { get; set; } = [];
    /// <summary>The lines as the game words them, plain; Markup the same with the game's keyword markup.</summary>
    public List<string> Lines { get; set; } = [];
    public List<string> Markup { get; set; } = [];
    /// <summary>Stats no description shows (hidden effects), kept so they are never lost.</summary>
    public List<string> HiddenStats { get; set; } = [];
    /// <summary>Why a line is marked ("unknown handler x", "lookup y not mapped"); empty otherwise.</summary>
    public string Note { get; set; } = "";
}

public sealed record StatRoll(string Id, int Min, int Max);

// ---- bases.json ---------------------------------------------------------------------------------------------------------------------------------

public sealed class BasesFile
{
    public int Format { get; set; }
    public List<ClassInfo> Classes { get; set; } = [];
    public List<BaseInfo> Bases { get; set; } = [];
}

public sealed record ClassInfo(string Id, string Name, string Category);

public sealed class BaseInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>ItemClasses.Id ("Ring").</summary>
    public string Class { get; set; } = "";
    public int DropLevel { get; set; }
    /// <summary>BaseItemTypes.Tags and the .it file chain's tags, minus remove_tag, distinct (as GameModBuilder reads them).</summary>
    public List<string> Tags { get; set; } = [];
    public List<string> Implicits { get; set; } = [];
    public List<string> ImplicitLines { get; set; } = [];
    public string Art { get; set; } = "";
    public Requirements Requirements { get; set; } = new(0, 0, 0);
    /// <summary>A weapon base's own damage, critical hit chance and attack speed (WeaponTypes); null for a base that has none (armour, wands, gems).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WeaponInfo? Weapon { get; set; }
}

public sealed record Requirements(int Str, int Dex, int Int);

/// <summary>One damage type of a weapon base: its kind as the game words it ("Physical", "Fire", "Cold", "Lightning", "Chaos") and its range.</summary>
public sealed record BaseDamage(string Kind, int Min, int Max);

/// <summary>
/// A weapon base's own numbers (Dillon 12-12 21:48 UTC: "This needs to show the implicit damage range of the crossbow as well."): its damage by type,
/// its critical hit chance in percent, the time of one attack and a crossbow's reload time in milliseconds (0: none).
/// </summary>
public sealed record WeaponInfo(List<BaseDamage> Damage, double Crit, int AttackMs, int ReloadMs)
{
    [JsonIgnore] public int Min => Damage.Sum(d => d.Min);
    [JsonIgnore] public int Max => Damage.Sum(d => d.Max);
    [JsonIgnore] public double AverageHit => (Min + Max) / 2.0;
    [JsonIgnore] public double AttacksPerSecond => AttackMs > 0 ? 1000.0 / AttackMs : 0;
    /// <summary>The average hit times the attacks a second, as the trade site counts a weapon's damage per second (a crossbow's reload not counted).</summary>
    [JsonIgnore] public double Dps => AverageHit * AttacksPerSecond;
}

// ---- uniques.json -------------------------------------------------------------------------------------------------------------------------------

public sealed class UniquesFile
{
    public int Format { get; set; }
    public UniquesSource Source { get; set; } = new("", "");
    public List<UniqueInfo> Uniques { get; set; } = [];
}

public sealed record UniquesSource(string Mods, string Game);

public sealed class UniqueInfo
{
    public string Name { get; set; } = "";
    /// <summary>ItemVisualIdentity.Id without its trailing "_": one per row (names repeat - Grip of Kulemak x5).</summary>
    public string Key { get; set; } = "";
    /// <summary>The unique collection's category: UniqueStashTypes.Id and its shown name.</summary>
    public string StashType { get; set; } = "";
    public string StashName { get; set; } = "";
    /// <summary>The base's item class: empty until a source of base types is added (not in the game files).</summary>
    public string Class { get; set; } = "";
    public string Art { get; set; } = "";
    public string Flavour { get; set; } = "";
    /// <summary>UniqueStashLayout.ShowIfEmptyChallengeLeague (HYPOTHESIS, strongly supported: false = no longer drops).</summary>
    public bool Drops { get; set; }
    public bool AlternateArt { get; set; }
    public int GoldPrice { get; set; }
    /// <summary>UniqueOrigins -> Origin.Format ("Vaal {0}"), or null.</summary>
    public string? Origin { get; set; }
    /// <summary>The base type's name: empty - not in the game files.</summary>
    public string Base { get; set; } = "";
    public int? RequiredLevel { get; set; }
    public List<UniqueMod> Implicits { get; set; } = [];
    public List<UniqueMod> Mods { get; set; } = [];
    public List<string> Variants { get; set; } = [];
    /// <summary>The variants Path of Building shows first: its "Selected Variant" lines (several for a unique with alternate picks, Mageblood), else the
    /// last variant; and the last version. Empty when the unique has no variants.</summary>
    public List<string> SelectedVariants { get; set; } = [];
    /// <summary>Where the mods came from: "pob2", "learned", or "" (not known).</summary>
    public string ModsFrom { get; set; } = "";
    /// <summary>What the game files do not hold for this unique.</summary>
    public string Note { get; set; } = "";
    /// <summary>A page for what the card does not show (UniqueLinks: Grip of Kulemak's possible modifiers on poe2db), or null.</summary>
    public UniqueLink? Link { get; set; }
}

/// <summary>A link on a unique's card: its text and the page it opens.</summary>
public sealed record UniqueLink(string Text, string Url);

public sealed class UniqueMod
{
    public string Id { get; set; } = "";
    public int Level { get; set; }
    public List<string> Lines { get; set; } = [];
    /// <summary>The variant (and version) names the line belongs to; empty: every one.</summary>
    public List<string> Variants { get; set; } = [];
    /// <summary>"game": worded from the game's own modifier (Id; its lines with their ranges, as the Modifiers page shows them; empty Lines - hidden
    /// stats only); "pob2": Path of Building 2's own text, kept as it is (Id: the modifier id the game's files lack, or "" for a plain text line).</summary>
    public string From { get; set; } = "";
}

// ---- skills.json --------------------------------------------------------------------------------------------------------------------------------

public sealed class SkillsFile
{
    public int Format { get; set; }
    public List<GemTagInfo> GemTags { get; set; } = [];
    public List<GemInfo> Gems { get; set; } = [];
}

/// <summary>A gem tag: its id and shown name ("" = hidden: strength, grants_active_skill ...).</summary>
public sealed record GemTagInfo(string Id, string Name);

public sealed class GemInfo
{
    /// <summary>BaseItemTypes.Id ("Metadata/Items/Gem/SkillGemFireball"): names repeat, ids do not.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>"active", "support" or "meta" (the base's item class).</summary>
    public string Kind { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    /// <summary>"str", "dex", "int" (SkillGems.GemColour 1 / 2 / 3), else "".</summary>
    public string Colour { get; set; } = "";
    public Requirements Attributes { get; set; } = new(0, 0, 0);
    public int MinLevel { get; set; }
    public int Tier { get; set; }
    /// <summary>Cut from an uncut gem (SkillGems.CraftingLevel above 0).</summary>
    public bool Craftable { get; set; }
    public bool Lineage { get; set; }
    public SkillInfo? Skill { get; set; }
    public string SupportText { get; set; } = "";
    public string SupportTextMarkup { get; set; } = "";
    /// <summary>A support's families (SupportGemFamily.Text) and a lineage support's flavour text.</summary>
    public List<string> Families { get; set; } = [];
    public string Flavour { get; set; } = "";
    public List<GemLevel> Levels { get; set; } = [];
    public int MaxLevel { get; set; }

    // Format 2 (12-06, Dillon 16:48: "These skills, we need to say where their source is from. ... we need to show like the detail of the skills, like
    // their damage and like what their tooltip says. ... under skill gems, for example, it shows something like the weapon type ... And then support
    // gems, we need to care about what level of support gem can make them, and that's how they should be grouped.")

    /// <summary>The uncut gem level it is cut from (SkillGems.CraftingLevel; 0 = not cut from an uncut gem - UncutNote says why).</summary>
    public int UncutLevel { get; set; }
    /// <summary>The uncut gem's name for a support ("Uncut Support Gem (Level 3)", UncutGemTiers); "" for active and meta gems (UncutNote).</summary>
    public string UncutGem { get; set; } = "";
    /// <summary>What the files say, or do not, about the uncut gem; "" when UncutGem names it.</summary>
    public string UncutNote { get; set; } = "";
    /// <summary>The gem cutting window's groups it is listed under (SkillGems.CraftingTypes -> SkillCraftingData.Name: "Bow", "Elemental", "Spear" ...).</summary>
    public List<string> CraftingTypes { get; set; } = [];
    /// <summary>The weapon classes the skill needs (ItemClasses.Id, as bases.json's Class: "Bow", "Crossbow", "Spear", "Warstaff", "One Hand Mace" ...):
    /// an active skill's ActiveSkills.WeaponRequirements, a support's GrantedEffects.SupportWeaponRestrictions. Empty: no weapon restriction.</summary>
    public List<string> WeaponTypes { get; set; } = [];
    /// <summary>The game's own words for the restriction when it has them ("Any Melee Martial Weapon"), else "".</summary>
    public string WeaponText { get; set; } = "";
    /// <summary>Where the skill comes from, each as the game's files say: kind "gem", "base", "passive", "mod", "weapon" or "shapeshift".</summary>
    public List<SkillSource> Sources { get; set; } = [];
    /// <summary>"" when Sources has one; else what the files do not say.</summary>
    public string SourceNote { get; set; } = "";
}

/// <summary>
/// One source of a skill. Kind and its Names / Detail:
///   "gem"        Names: the uncut gem it is cut from (empty for a lineage support); Detail: how ("cut from an uncut gem of level 3", "lineage support")
///   "base"       Names: the base items that grant it (ItemInherentSkills); Detail: their item classes ("Wand", "Staff"), and for a base listing several skills
///                "Lament Amulet lists 37 skills" (whether it grants all or one: not in the files)
///   "passive"    Names: the passive skills that grant it (PassiveSkills.GrantedSkill); Detail: their ascendancies, "" for the main tree
///   "mod"        Names: the modifiers that grant it (ModGrantedSkills: Mods.Id); Detail: those modifiers' lines (which unique has them: not in the files)
///   "weapon"     Names: the weapon classes whose default attack it is (CharacterMeleeSkills); Detail: ""
///   "shapeshift" Names: the forms whose basic skill it is (CharacterShapeShiftBasicSkills -> ShapeShiftForms.Name); Detail: ""
/// </summary>
public sealed record SkillSource(string Kind, List<string> Names, string Detail);

public sealed class SkillInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string DescriptionMarkup { get; set; } = "";
    public string Short { get; set; } = "";
    public int CastTimeMs { get; set; }
}

/// <summary>A gem level: the character level it needs (HYPOTHESIS: ItemExperiencePerLevel.Level) and its costs at that level; from format 2 its
/// tooltip at that level, in the game's words: Props the property lines ("Cost: 6 Mana", "Cast Time: 1.10s", "Attack Damage: 80% of base", "Critical Hit Chance: 9.00%"), Lines
/// the stat lines ("Deals 1 to 13 Lightning Damage", "Chains 5 times"), Label the main stat set's label when it has one ("Arrow"), Sets the other
/// stat sets and granted skills, each with its label (absent when there are none).</summary>
public sealed record GemLevel(int Level, int RequiredLevel, int[] Cost)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Label { get; set; }
    public List<string> Props { get; set; } = [];
    public List<string> Lines { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<GemStatSet>? Sets { get; set; }
}

/// <summary>Another stat set of a skill at a level (GrantedEffects.AdditionalStatSets: Lightning Arrow's "Beam"), or a skill the gem also grants
/// (GemEffects.AdditionalGrantedEffects: a minion's attack, Blasphemy's aura) - its label ("" when the files give none), property lines and stat lines.</summary>
public sealed record GemStatSet(string Label, List<string> Props, List<string> Lines);

// ---- areas.json ---------------------------------------------------------------------------------------------------------------------------------

public sealed class AreasFile
{
    public int Format { get; set; }
    public List<ActInfo> Acts { get; set; } = [];
    public List<AreaInfo> Areas { get; set; } = [];
}

public sealed record ActInfo(int Number, string Title, string Town, string Description);

public sealed class AreaInfo
{
    /// <summary>WorldAreas.Id: the code the game's log writes ("G1_2").</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Act { get; set; }
    /// <summary>The table's base area level (the live level is the log's - P12).</summary>
    public int Level { get; set; }
    public bool Town { get; set; }
    public bool Hideout { get; set; }
    public bool Waypoint { get; set; }
    public bool Map { get; set; }
    public bool UniqueMap { get; set; }
    public bool Campaign { get; set; }
    public List<string> Tags { get; set; } = [];
}

// ---- keywords.json ------------------------------------------------------------------------------------------------------------------------------

/// <summary>The game's keyword pop-ups (KeywordPopups): the words a modifier's or a skill's markup names ("[KeystoneChaosIncarnate|Chaos Incarnate]"),
/// each with the definition the game shows when the word is hovered (his 12-11 15:20-15:21 UTC asks: keywords in the side windows, and a Keywords tab).</summary>
public sealed class KeywordsFile
{
    public int Format { get; set; }
    public List<KeywordInfo> Keywords { get; set; } = [];
}

public sealed class KeywordInfo
{
    /// <summary>KeywordPopups.Id: the id the markup names ("KeystoneChaosIncarnate", "BloodSoaked", "Attack").</summary>
    public string Id { get; set; } = "";
    /// <summary>The word as the game shows it, markup taken out.</summary>
    public string Term { get; set; } = "";
    /// <summary>The definition, markup taken out.</summary>
    public string Definition { get; set; } = "";
    /// <summary>The definition as the game writes it, with its own keyword markup (the words it names have pop-ups of their own).</summary>
    public string DefinitionMarkup { get; set; } = "";
}

// ---- manifest.json ------------------------------------------------------------------------------------------------------------------------------

public sealed class GameDataManifest
{
    public int Format { get; set; }
    /// <summary>The game's index, the schema and this app's build: a different key means the files are built again.</summary>
    public string Key { get; set; } = "";
    public DateTime BuiltUtc { get; set; }
    public long GameIndexBytes { get; set; }
    public DateTime GameIndexWriteUtc { get; set; }
    public string Schema { get; set; } = "";
    public string SchemaFile { get; set; } = "";
    public string SchemaSha256 { get; set; } = "";
    /// <summary>Per file (modifiers, bases, uniques, skills, areas): its counts; "rows" is the one the shrink guard compares.</summary>
    public Dictionary<string, Dictionary<string, int>> Counts { get; set; } = [];
    /// <summary>Per file: its size in bytes as written (absent when it was not written this time).</summary>
    public Dictionary<string, long> Bytes { get; set; } = [];
    public Dictionary<string, long> TimingsMs { get; set; } = [];
    /// <summary>The check lines (TABLE FITS, RENDER CHECK, UNKNOWN HANDLERS, NO DESCRIPTION, UNIQUES, AREAS, GAME DATA SHRANK, NOT BUILT).</summary>
    public List<string> Checks { get; set; } = [];
    /// <summary>The key this build was made for, written whether or not every set was (Key is then empty): the start-up check
    /// (GameData.CheckAtStartAsync) builds only when the game's key is another. Empty in a manifest written before 12-06's fixes.</summary>
    public string BuiltKey { get; set; } = "";
    /// <summary>Each set held back by GAME DATA SHRANK (its last file stays): its rows in that file and in this build - the Compendium's accept line.</summary>
    public Dictionary<string, ShrankRows> Shrank { get; set; } = [];
    /// <summary>Each shrunk set he chose to keep (the Compendium's "Keep the old file", GameData.KeepAsync): its rows and the game-files key he kept
    /// it for - not built over, not asked again, until the game's files change (another key).</summary>
    public Dictionary<string, KeptRows> Kept { get; set; } = [];
}

/// <summary>A set's rows in its last file (Was) and in the build held back (Now).</summary>
public sealed record ShrankRows(int Was, int Now);

/// <summary>A shrunk set kept: its rows in its last file (Was) and in the build not written (Now), and the key of the game's files it was kept for.</summary>
public sealed record KeptRows(int Was, int Now, string Key);

/// <summary>The six data sets and their manifest, as GameData.LoadAsync returns them. A set is null when its file is not there (or not read).</summary>
public sealed record GameDataSet(GameDataManifest? Manifest, ModifiersFile? Modifiers, BasesFile? Bases, UniquesFile? Uniques, SkillsFile? Skills, AreasFile? Areas,
    KeywordsFile? Keywords = null);
