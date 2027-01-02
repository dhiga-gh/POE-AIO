using System.Globalization;
using System.Text.Json.Nodes;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// The four pools a Waystone's modifiers add to (round 98, the buy page). Dillon 12-21 17:32 UTC: "I want to build a UI specifically for looking to buy
/// waystones and tablets. For the waystones, I want it to be based on like how many hits to each of the pools. That we use, like, that get hit. So like this
/// has 2 effectiveness rolls, 1 rarity roll, whatever, and you can sort for it that way."
/// The pools are the four numbers the Waystone pricer goes by (Monster Rarity, Monster Effectiveness, Item Rarity, Pack Size). VERIFIED 12-21 in the game's
/// files (data/game/modifiers.json, domain "area", every prefix and suffix that spawns): each of the 32 Waystone modifiers adds to exactly one of the four
/// (its "...% more Effectiveness / Rarity of Items / Pack size / Magic and Rare Monsters" line) besides the Waystones found every one adds; their trade lines
/// are the site's explicit stats by the modifier's first line (data/cache/trade-stats.json). VERIFIED on a copied Waystone: Lightning (Pack Size 8), Chaos and
/// Recovery Rate (Item Rarity 15 + 15) and Stun Threshold (Effectiveness 13) give "Item Rarity: +30%, Pack Size: +8%, Monster Effectiveness: +13%".
/// CLAUDE'S READING (not his words): "a hit" is one modifier of the pool on the Waystone, whatever its roll.
/// </summary>
public static class WaystonePools
{
    /// <summary>A pool: its name as the Waystone says it, the pricer's figure for it (WaystoneStats.Figures), and its modifiers' trade stats.</summary>
    public sealed record Pool(string Name, string Short, string Figure, IReadOnlyList<string> Keys);

    public static readonly IReadOnlyList<Pool> All =
    [
        // "25% more Magic and Rare Monsters" (the Waystone's "Monster Rarity", the site's map_rare_monsters).
        new("Monster Rarity", "Rarity", "waystone-rarity", [
            "stat_1890519597", // increased Monster Damage
            "stat_95249895", // more Monster Life
            "stat_2539290279", // Monsters are Armoured
            "stat_1879340377", // Monsters Break Armour
            "stat_337935900", // Monsters take reduced Extra Damage from Critical Hits
        ]),
        // "Monsters have 16% more Effectiveness".
        new("Monster Effectiveness", "Effectiveness", "waystone-effectiveness", [
            "stat_92381065", // Extra Fire
            "stat_2506820610", // chance to inflict Bleeding
            "stat_4101943684", // increased Stun Threshold (with Ailment Threshold: one modifier)
            "stat_115425161", // increased Stun Buildup
            "stat_2029171424", // periodically Cursed with Enfeeble
            "stat_133340941", // patches of Ignited Ground
        ]),
        // "14% more Rarity of Items found in this Area".
        new("Item Rarity", "Item Rarity", "waystone-iir", [
            "stat_211727", // Extra Cold
            "stat_2200661314", // Extra Chaos
            "stat_1054098949", // Monster Elemental Resistances
            "stat_2887760183", // Life as Extra maximum Energy Shield
            "stat_3877264671", // increased Elemental Ailment Application
            "stat_554690751", // periodically Cursed with Elemental Weakness
            "stat_349586058", // patches of Chilled Ground
            "stat_1898978455", // Penetrates Elemental Resistances
            "stat_4181072906", // less Recovery Rate of Life and Energy Shield
            "stat_941368244", // less Cooldown Recovery Rate
            "stat_3796523155", // less effect of Curses on Monsters
        ]),
        // "8% more Pack size".
        new("Pack Size", "Pack Size", "waystone-pack", [
            "stat_512071314", // Extra Lightning
            "stat_3909654181", // increased Attack, Cast and Movement Speed
            "stat_2753083623", // increased Critical Hit Chance (with Critical Damage Bonus: one modifier)
            "stat_2570249991", // Monsters are Evasive
            "stat_95221307", // chance to Poison on Hit
            "stat_1588049749", // increased Accuracy Rating
            "stat_1629357380", // periodically Cursed with Temporal Chains
            "stat_3477720557", // patches of Shocked Ground
            "stat_3376488707", // maximum Player Resistances
            "stat_2549889921", // reduced Flask Charges
        ]),
    ];

    static readonly Dictionary<string, int> PoolOf = All.SelectMany((p, i) => p.Keys.Select(k => (k, i))).ToDictionary(x => x.k, x => x.i, StringComparer.Ordinal);

    /// <summary>The pool a modifier's trade stat adds to (0 to 3, All's order); -1 for any other line.</summary>
    public static int PoolIndex(string statKey) => PoolOf.GetValueOrDefault(statKey, -1);

    /// <summary>How many of its modifiers add to each pool (All's order): each modifier once, by its trade stat.</summary>
    public static int[] HitsOf(TradeItem item)
    {
        var hits = new int[All.Count];
        foreach (var key in item.Mods.Where(m => m.Kind is not ("implicit" or "pseudo" or "enchant" or "rune")).Select(m => m.StatKey).Distinct(StringComparer.Ordinal))
            if (PoolIndex(key) is var i and >= 0) hits[i]++;
        return hits;
    }

    /// <summary>
    /// The game's stat of each pool's own line on a Waystone modifier ("25% more Magic and Rare Monsters", "Monsters have 16% more Effectiveness", "14% more
    /// Rarity of Items found in this Area", "8% more Pack size"), All's order. VERIFIED 12-21 in data/game/modifiers.json (domain area, the prefixes and
    /// suffixes that roll, 108 rows): every row has exactly one of the four, and by modifier family they are 5, 6, 11 and 10 - All's lists.
    /// </summary>
    static readonly string[] PoolStats =
    [
        "map_number_of_magic_and_rare_packs_+%_final_and_rare_monster_modifiers_chance_+%_final_from_map",
        "map_monster_potency_+%_final_from_map",
        "map_item_drop_rarity_+%_final_from_map",
        "map_pack_size_+%_final_from_map",
    ];

    static readonly object LeastGate = new();
    static int[][]? _least;

    /// <summary>
    /// The least a pool's line on a Waystone reads with this many of its modifiers (round 103, the regex a Travel to hideout copies): the smallest amounts its
    /// modifier families add, one per family (a Waystone holds one modifier of a family), summed. From the game's files 12-21: Monster Rarity 18, 18, 19 ...
    /// (2 hits at least 36%), Effectiveness 13, 13, 13 ... (26%), Item Rarity 10, 11, 12 ... (21%), Pack Size 6, 7, 7 ... (13%). 0 for no hits, or while the
    /// game's files are not read.
    /// </summary>
    public static int LeastTotal(int pool, int hits)
    {
        if (hits <= 0 || pool < 0 || pool >= PoolStats.Length || Least() is not { } least) return 0;
        return least[pool].Take(hits).Sum();
    }

    static int[][]? Least()
    {
        lock (LeastGate)
        {
            if (_least is not null) return _least;
            if ((GameData.Current?.Modifiers ?? GameData.Read()?.Modifiers) is not { } mods) return null;
            var byFamily = PoolStats.Select(_ => new Dictionary<string, int>(StringComparer.Ordinal)).ToArray();
            foreach (var m in mods.Mods)
            {
                if (m.Domain != "area" || m.Generation is not ("prefix" or "suffix") || !m.Rolls) continue;
                var family = string.Join('+', m.Families);
                foreach (var s in m.Stats)
                    if (Array.IndexOf(PoolStats, s.Id) is var i and >= 0)
                        byFamily[i][family] = byFamily[i].TryGetValue(family, out var had) ? Math.Min(had, s.Min) : s.Min;
            }
            // a file without them (a patch that renames a stat) gives no floor rather than a wrong one
            if (byFamily.Any(d => d.Count == 0)) return null;
            return _least = [.. byFamily.Select(d => d.Values.Order().ToArray())];
        }
    }
}

/// <summary>A Waystone buy search: its tier and up, its rarity ("" any, "magic", "rare"), corrupted ("" either, "true", "false"), and for each pool (All's
/// order) the least hits and the least total ("Item Rarity: +30%"); 0 asks for none. Round 99: TotalHits, the least hits of all four pools together;
/// Room, a Waystone that can still take another modifier (not corrupted, a modifier slot empty); Sellers, the site's status ("securable" instant
/// buyout, "onlineleague" in person; "" the settings' own).</summary>
public sealed record WaystoneBuyAsk(int Tier, string Rarity, string Corrupted, IReadOnlyList<int> Hits, IReadOnlyList<int> Totals, int TotalHits = 0, bool Room = false,
    string Sellers = "");

/// <summary>A line a tablet of a kind can roll (round 98): its trade stat, prefix or suffix, its rolls from the worst to the best (none when the site's line has
/// no number; a "reduced" line is the site's negative number, so its best is the lowest), how the game writes it, its kind ("" any tablet). Hypothesis: the
/// game's line has no words of its own and the trade line is Claude's match by meaning; ByHand: matched by meaning, not by the words.</summary>
public sealed record TabletPoolLine(string Key, bool Prefix, double? Worst, double? Best, string Words, string Kind, bool Hypothesis = false, bool ByHand = false)
{
    /// <summary>One of his lines (T153, TabletPricer.TableLines): the buy page's common section.</summary>
    public bool Common => TabletPricer.TableLine(Key) is not null;
    public bool HasNumber => Worst is not null && Best is not null;
    public bool Reduced => Best < Worst;
}

/// <summary>
/// The lines each kind of tablet can roll (round 98, the buy page's tablet search). Dillon 12-21 17:32 UTC: "And then the other thing I wanted to build was a
/// tablet searching feature. For that one, there's so many modifiers in the pool, but only so many actually apply to the tablets, that I want you to select
/// what tablet you're looking for. And then the the common prefixes of like monster rarity, rare monsters, item rarity, and then the specific suffixes that
/// we've put together. You should be able to select any like prefix and suffix, but if you want to build like a common and uncommon section, that'd be
/// helpful."
/// Every non-unique tablet modifier of the game's files (data/game/modifiers.json, domain "tablet", 86 of them, 12-21): 25 roll on any tablet (the game's
/// "default"), the rest only on their kind (its spawn tag: tower_augment_breach ...; Temple is "incursion", Overseer "map_boss"); Irradiated has only the 25.
/// 53 are matched to the site's line by their words (GameData's Loose, as a copied tablet is); 33 lines whose words the game hides, or that the site says
/// another way, are matched by meaning (ByHand) - 7 of them HYPOTHESIS (Hypothesis). His lines (T153) are the common section, the rest the uncommon.
/// CLAUDE'S READING (not his words): "the specific suffixes that we've put together" are his T153 lines (TabletPricer.TableLines), which hold his prefixes too.
/// Written by $S/r110/tablet_cs.js from the game's files; the rolls of his lines are TableLines' own.
/// </summary>
public static class TabletPool
{
    /// <summary>The kinds, as the page offers them; a kind's base is "<kind> Tablet".</summary>
    public static readonly IReadOnlyList<string> Kinds = ["Breach", "Delirium", "Ritual", "Abyss", "Overseer", "Temple", "Expedition", "Irradiated"];

    public static string BaseOf(string kind) => kind + " Tablet";

    /// <summary>The lines a kind of tablet can roll: the 25 of any tablet and its own.</summary>
    public static IReadOnlyList<TabletPoolLine> LinesFor(string kind) => [.. All.Where(l => l.Kind.Length == 0 || l.Kind == kind)];

    static readonly IReadOnlyList<TabletPoolLine> All =
    [
        // Any tablet (the game's "default" lines).
        new("stat_2306002879", true, 8, 12, "(8-12)% increased Rarity of Items found in Map", "", ByHand: true), // MapDroppedItemRarityIncrease
        new("stat_4142653832", true, 15, 20, "Map has (15-20)% increased Monster Rarity", "", ByHand: true), // MapMonsterRarityIncrease
        new("stat_3793155082", true, 25, 35, "Map has (25-35)% increased number of Rare Monsters", "", ByHand: true), // MapRarePackIncrease
        new("stat_2065500219", true, 10, 15, "Monsters have (10-15)% increased Effectiveness", "", ByHand: true), // MapMonsterEffectiveness
        new("stat_57434274", true, 12, 18, "(12-18)% increased Experience gain", ""), // MapExperienceGainIncrease
        new("stat_1133965702", true, 25, 35, "(25-35)% increased Gold found in this Area", ""), // MapDroppedGoldIncrease
        new("stat_2017682521", true, 5, 7, "(5-7)% increased Pack Size in Map", "", ByHand: true), // MapPackSizeIncrease
        new("stat_231864447", true, null, null, "Area contains (2-3) additional Rare Chests", "", ByHand: true), // MapRareChestCount
        new("stat_358129101", true, null, null, "Area contains 1 additional Azmeri Spirit", ""), // MapAdditionalAzmeriWisp
        new("stat_2839545956", true, null, null, "Area contains a Summoning Circle", ""), // MapAdditionalStoneCircle
        new("stat_395808938", true, null, null, "Area contains an additional Essence", ""), // MapAdditionalEssence
        new("stat_3550168289", true, null, null, "Area is inhabited by 1 additional Rogue Exile", ""), // MapAdditionalExile
        new("stat_3873704640", true, 30, 40, "Map has (30-40)% increased Magic Monsters", "", ByHand: true), // MapMagicPackIncrease
        new("stat_2777224821", false, 30, 40, "(30-40)% increased Quantity of Waystones found in Map", "", ByHand: true), // MapDroppedMapsIncrease
        new("stat_588512487", false, null, null, "Map has 1 additional random Modifier", ""), // MapAdditionalModifier
        new("stat_3371085671", false, null, null, "Unique Monsters have 1 additional Rare Modifier", ""), // MapAdditionalUniqueMonsterModifier
        new("stat_1468737867", false, null, null, "Area contains an additional Shrine", ""), // MapAdditionalShrine
        new("stat_3240183538", false, null, null, "Area contains an additional Strongbox", ""), // MapAdditionalStrongbox
        new("stat_267210597", false, 70, 100, "Area has (70-100)% increased chance to contain a Summoning Circle", ""), // MapStoneCircleChance
        new("stat_3815617979", false, 70, 100, "Area has (70-100)% increased chance to contain Azmeri Spirits", ""), // MapAdditionalSpiritChance
        new("stat_1825943485", false, 70, 100, "Area has (70-100)% increased chance to contain Essences", ""), // MapAdditionalEssenceChance
        new("stat_1352729973", false, 70, 100, "Area has (70-100)% increased chance to contain Rogue Exiles", ""), // MapAdditionalExileChance
        new("stat_689816330", false, 70, 100, "Area has (70-100)% increased chance to contain Shrines", ""), // MapAdditionalShrineChance
        new("stat_4279535856", false, 70, 100, "Area has (70-100)% increased chance to contain Strongboxes", ""), // MapAdditionalStrongboxChance
        // Abyss.
        new("stat_243380454", false, 2, 3, "(2-3) additional Rare Monsters are spawned from Abysses", "Abyss"), // AbyssRareMonsterIncrease
        new("stat_2789248444", false, 20, 30, "(20-30)% increased chance for Abyssal monsters in Map to have Abyssal Modifiers", "Abyss", ByHand: true), // AbyssExtraModifiers
        new("stat_1710200734", false, 20, 30, "(20-30)% increased chance for Desecrated Currency from Abysses in Map", "Abyss", ByHand: true), // AbyssExtraTickets
        new("stat_4256531808", false, null, null, "Abyss Pits in Area are twice as likely to have Rewards", "Abyss"), // AbyssIncreasedRewards
        new("stat_664606484", false, 8, 12, "Abyssal Monsters have (8-12)% increased Effectiveness for each closed Pit, up to 100%", "Abyss", ByHand: true), // AbyssEffectivenessPerChasm
        new("stat_2722831300", false, 10, 20, "Abysses in Area have (10-20)% increased chance to lead to an Abyssal Depths", "Abyss"), // AbyssDepthsChance
        new("stat_944630113", false, 20, 30, "Abysses spawn (20-30)% increased Monsters", "Abyss"), // AbyssMonsterIncrease
        new("stat_1070816711", false, null, null, "Area contains an additional Abyss", "Abyss"), // AbyssAdditionalChance
        new("stat_2890355696", false, 20, 40, "Area has (20-40)% chance to contain four additional Abysses", "Abyss"), // Abyss4AdditionalChance
        // Breach.
        new("stat_2778285247", false, 30, 60, "(30-60)% increased Quantity of Hiveblood found in Map", "Breach", ByHand: true), // BreachHivebloodQuantity
        new("stat_2895378479", false, 5, 20, "(5-20)% increased Effectiveness of Rare Breach Monsters in Map", "Breach", ByHand: true), // BreachRareMonsterPotency
        new("stat_3762913035", false, 1, 2, "Unstable Breaches in Map spawn an additional Rare Monster when Stabilised", "Breach", ByHand: true), // BreachAdditionalRares
        new("stat_472809816", false, 30, 60, "(30-60)% increased Quantity of Wombgifts found in Map", "Breach", ByHand: true), // BreachWombgiftQuantity
        new("stat_1210760818", false, 5, 15, "Breaches have (5-15)% increased Monster density", "Breach"), // BreachMonsterQuantity
        new("stat_2433436306", false, 20, 50, "Unstable Breaches in Map have (20-50)% increased chance to contain Vruun, Marshal of Xesht", "Breach", Hypothesis: true, ByHand: true), // BreachBossChance
        new("stat_2889272422", false, 10, 30, "Wombgifts have (10-30)% chance to drop one Level higher in Map", "Breach", ByHand: true), // BreachWombgiftLevelChance
        // Delirium.
        new("stat_3836551197", false, 15, 30, "(15-30)% increased Stack size of Simulacrum Splinters found in Area", "Delirium"), // DeliriumMonsterSplinterIncrease
        new("stat_3962960008", false, 15, 30, "Delirium Encounters in Area are (15-30)% more likely to spawn Unique Bosses", "Delirium"), // DeliriumBossChance
        new("stat_1769611692", false, 15, 30, "Delirium Fog in Area applies (15-30)% increased Deliriousness to Players", "Delirium"), // DeliriumDifficultyIncrease
        new("stat_551040294", false, 15, 30, "Delirium Fog in Area spawns (15-30)% increased Fracturing Mirrors", "Delirium"), // DeliriumDoodadsIncrease
        new("stat_900933517", false, 12, 26, "Delirium Fog in Map spawns (12-26)% increased Mirror Shards", "Delirium", Hypothesis: true, ByHand: true), // DeliriumAdditionalShardsChance
        new("stat_3350944114", false, -20, -30, "Delirium Fog in Area dissipates (20-30)% slower", "Delirium", Hypothesis: true, ByHand: true), // DeliriumFogPersistence
        new("stat_3226351972", false, 6, 12, "Delirium Fog in Area lasts (6-12) additional seconds before dissipating", "Delirium"), // DeliriumFogDissipationDelayNew
        new("stat_3465791711", false, 15, 30, "Delirium Monsters in Area have (15-30)% increased Pack Size", "Delirium"), // DeliriumPackSizeIncrease
        new("stat_2323782229", false, null, null, "Slaying Rare Monsters in Area pauses the Delirium Mirror Timer for (3-5) seconds", "Delirium", ByHand: true), // DeliriumRareMonsterPause
        // Expedition.
        new("stat_2905096233", false, 15, 25, "(15-25)% increased Expedition Monster Rarity in Map", "Expedition", ByHand: true), // ExpeditionIncreasedMonsterRarity
        new("stat_1083387327", false, 15, 25, "(15-25)% increased Quantity of Expedition Logbooks dropped by Runic Monsters", "Expedition"), // ExpeditionLogbookIncrease
        new("stat_3039133122", false, 5, 10, "(5-10)% increased Expedition Explosive Area of Effect in Map", "Expedition", ByHand: true), // ExpeditionExplosionRadius
        new("stat_1640965354", false, 15, 25, "Area contains (15-25)% increased number of Runic Monster Markers", "Expedition"), // ExpeditionRunicMonsters
        new("stat_1183698646", false, null, null, "Expeditions contain 1 Additional Boss encased in ice in Map", "Expedition", ByHand: true), // ExpeditionFrozenBosses
        new("stat_1109460697", false, null, null, "Expeditions contain 1 Additional Verisium Sentry in Map", "Expedition", Hypothesis: true, ByHand: true), // ExpeditionAdditionalSentinels
        new("stat_181823691", false, null, null, "Expeditions contain 1 buried Strongbox in Map", "Expedition", ByHand: true), // ExpeditionBuriedStrongboxes
        new("stat_2852112245", false, null, null, "Expeditions contain 1 Vaal Relic in Map", "Expedition", ByHand: true), // ExpeditionVaalRemnants
        new("stat_3653794255", false, 30, 40, "Expeditions have +(30-40)% Surpassing chance to contain an additional Verisium Remnant", "Expedition", ByHand: true), // ExpeditionChanceForVerisiumRemnant
        new("stat_779964546", false, 30, 40, "Expeditions have +(30-40)% Surpassing chance to Duplicate Runic Monsters in Map", "Expedition", Hypothesis: true, ByHand: true), // ExpeditionChanceForTwinnedElites
        new("stat_3520418269", false, 15, 25, "Monsters from Verisium Remnants drop (15-25)% increased Verisium", "Expedition"), // ExpeditionIncreasedVerisium
        new("stat_3963944561", false, null, null, "The first unearthed Runic Monster will be a Rare Monster in Map", "Expedition", ByHand: true), // ExpeditionUnearthedRares
        new("stat_3871299443", false, 25, 35, "Verisium Remnants have +(25-35)% chance to add an additional Runic Modifier in Map", "Expedition", Hypothesis: true, ByHand: true), // Expedition2RunicModPassoverChance
        // Overseer.
        new("stat_3119172063", false, 13, 20, "(13-20)% increased Quantity of Items dropped by Map Bosses", "Overseer"), // MapBossQuantity
        new("stat_1457896329", false, 18, 30, "(18-30)% increased Quantity of Waystones dropped by Map Bosses", "Overseer", ByHand: true), // MapBossWaystoneChance
        new("stat_4255069232", false, 35, 60, "(35-60)% increased Rarity of Items dropped by Map Bosses", "Overseer"), // MapBossRarity
        new("stat_3042527515", false, null, null, "Areas with Map Powerful Map Bosses contain (1-2) additional Shrines", "Overseer", ByHand: true), // MapBossAdditionalShrine
        new("stat_775597083", false, null, null, "Areas with Powerful Map Bosses contain (1-2) additional Azmeri Spirits", "Overseer", ByHand: true), // MapBossAdditionalSpirit
        new("stat_2162684861", false, null, null, "Areas with Powerful Map Bosses contain (1-2) additional Essences", "Overseer", ByHand: true), // MapBossAdditionalEssence
        new("stat_3040603554", false, null, null, "Areas with Powerful Map Bosses contain (1-2) additional Strongboxes", "Overseer", ByHand: true), // MapBossAdditionalStrongbox
        new("stat_3860150265", false, 40, 80, "Map Bosses grant (40-80)% increased Experience", "Overseer"), // MapBossExperience
        // Ritual.
        new("stat_159726667", false, 18, 30, "Monsters Sacrificed at Ritual Altars in Area grant (18-30)% increased Tribute", "Ritual"), // RitualTributeIncrease
        new("stat_2282052746", false, -20, -30, "Rerolling Favours at Ritual Altars in Area costs (20-30)% reduced Tribute", "Ritual", ByHand: true), // RitualRerollCostIncrease
        new("stat_120737942", false, 1, 3, "Ritual Altars in Area allow rerolling Favours (1-3) additional times", "Ritual", ByHand: true), // RitualAdditionalReroll
        new("stat_4219853180", false, 35, 70, "Ritual Favours in Area have (35-70)% increased chance to be Omens", "Ritual"), // RitualOmenChance
        new("stat_1345835998", false, -20, -30, "Deferring Favours at Ritual Altars in Area costs (20-30)% reduced Tribute", "Ritual", ByHand: true), // RitualDeferCostIncrease
        new("stat_28208665", false, 25, 40, "Favours Deferred at Ritual Altars in Area reappear (25-40)% sooner", "Ritual"), // RitualDeferSpeed
        new("stat_937291386", false, 3, 6, "Favours Rerolled at Ritual Altars in Area have (3-6)% chance to cost no Tribute", "Ritual"), // RitualChanceForNoCost
        new("stat_3979184174", false, 25, 40, "Revived Monsters from Ritual Altars in Area have (25-40)% increased chance to be Rare", "Ritual"), // RitualMagicMonsters
        new("stat_1031644647", false, 35, 70, "Revived Monsters from Ritual Altars in Area have (35-70)% increased chance to be Magic", "Ritual"), // RitualRareMonsters
        // Temple.
        new("stat_3937291366", false, 10, 25, "(10-25)% chance to add a Vaal Beacon Unique Monster to the Map", "Temple", ByHand: true), // IncursionBossChance
        new("stat_1940774881", false, 5, 10, "(5-10)% chance to gain an additional Crystal from Vaal Beacons in Map", "Temple", ByHand: true), // IncursionTokenChance
        new("stat_890040946", false, 10, 30, "(10-30)% increased Pack Size for Monsters around Vaal Beacons in Map", "Temple", ByHand: true), // IncursionPackSize
        new("stat_632698321", false, 25, 50, "(25-50)% increased chance Vaal Beacons summon additional Monsters in Map", "Temple", Hypothesis: true, ByHand: true), // IncursionSecondaryEncounters
        new("stat_1359775981", false, 30, 60, "(30-60)% chance for an extra packs of Monsters around Vaal Beacons in Map", "Temple", ByHand: true), // IncursionExtraPacksChance
        new("stat_2514439422", false, 30, 60, "(30-60)% increased chance Vaal Beacon Chests are Rare in Map", "Temple", ByHand: true), // IncursionRareChestChance
        new("stat_3294218801", false, null, null, "1 extra pack of Monsters around Vaal Beacons in Map", "Temple", ByHand: true), // IncursionExtraPacks
    ];
}

/// <summary>A buy search's answer: its league, the site's search, how many it lists, and the listings fetched so far (the cheapest first, his own left out).
/// Round 99: Sellers, the status it asked ("securable" instant buyout: its listings take Travel to hideout; else Whisper); SiteCounted and HereCounted, the
/// pools (WaystonePools.All's order) whose hits the site counted and those counted here on the fetched listings (the site refuses a search past its
/// complexity, MapBuyer.MostComplexity); Retried, how many times the site said "too complex" before it answered.</summary>
public sealed record BuyResult(string League, SearchResult Search, List<Listing> Listings, string Sellers = "")
{
    /// <summary>How many of the search's ids are fetched so far.</summary>
    public int Fetched { get; set; }
    /// <summary>Which fetched listings are shown (none: every one).</summary>
    public Func<Listing, bool>? Keep { get; init; }
    public IReadOnlyList<int> SiteCounted { get; init; } = [];
    public IReadOnlyList<int> HereCounted { get; init; } = [];
    public int Retried { get; init; }
    /// <summary>Round 150: the search went with his sign-in (the site takes bigger searches then).</summary>
    public bool SignedIn { get; init; }
    /// <summary>Some asked hits are counted here, on the fetched listings: fewer may show than are listed.</summary>
    public bool Dropped => HereCounted.Count > 0;
    /// <summary>Round 129: the last press's own fetching stopped after its first 10 because the monitors' share had no room (buy-extra-fetch-share), before
    /// ShowAtLeast showed - the page says so, as the log did.</summary>
    public bool HeldBack { get; set; }
    /// <summary>Instant buyout listings (Travel to hideout); else in person (Whisper).</summary>
    public bool Instant => Sellers == "securable";
}

/// <summary>
/// The buy page's searches (round 98): a Waystone search by its pools' hits, a tablet search by its lines. Only made when he presses Search or Show more; each
/// goes through the trade site's pacing as every other search (RequestGuard).
/// CLAUDE-CHOICE(buy-fetch-10): a search fetches its 10 cheapest (one search and one fetch), Show more 10 more | IMPLIES: sorting by hits sorts those
/// fetched, not every listing the site has.
/// Round 114 - this CHANGES round 98's buy-fetch-40 (a search fetched its 40 cheapest: one search and four fetches). Dillon 12-24 02:13 UTC, a picture of
/// the page with "Fetches 49 / 49 per 5 min ... next in 112 s, 3 waiting" and a Travel press waiting: "why does this cost so many fetches it shouldnt its
/// essentially a trade search". VERIFIED in his log 19:10:17 to 19:12:46 local: 11 Search presses fetched 450 listings (45 fetches: ten of 40, one of 50)
/// and his three Travel presses one each, 48 of the 49 the site allowed in 5 minutes. VERIFIED in the trade site's own page (its code, unpacked 12-23):
/// it fetches the first 10 of a search's ids it has not fetched yet (`.slice(0,10)`) and 10 more as the list is scrolled.
/// Round 99, Dillon 12-21 18:54 UTC: "Immediately got an error, nothing is showing up on the waystone one." VERIFIED 12-21 (real searches, the log's
/// "trade search complexity" lines): the site gives an answered search a complexity of 10, plus 10 and one for each line of each count group (one group of
/// 6 lines: 26, of 11: 31, two of 5 and 6: 41); 52 (one group of all 32 Waystone lines) and 62 (his search: groups of 5, 6 and 11) were refused as "too
/// complex"; an "and" group of the two modifier counts below: 16. So a search's pools are split (SplitPools): the most telling ones the site counts while
/// the search stays at 41 or under, the rest are counted here on the fetched listings, which are then fetched until 10 show (ShowAtLeast).
/// Round 150: the site has scored searches higher since 12-29 (MapBuyer.SearchCost says how), and a search goes signed in when it can (MapBuyer.Signed).
/// </summary>
public sealed class MapBuyer(Engine e)
{
    public const int FetchEach = 10;

    /// <summary>
    /// CLAUDE-CHOICE(buy-fetch-until-10): when some of the asked hits are counted here, the page fetches 10 at a time until 10 listings show or 40 are
    /// fetched (at most 4 fetches a press) | IMPLIES: a search whose pools the site could not all count still shows a page of Waystones; a rarer ask
    /// may show fewer than 10 (Show more fetches on). Round 114: this CHANGES round 99's buy-fetch-until-20 (40 at a time until 20 showed or 120 were
    /// fetched, up to 12 fetches a press).
    /// CLAUDE-CHOICE(buy-extra-fetch-share): a press's fetches after its first are made only while the price monitors' share of the fetch limits has room
    /// (MonitorService.Reserve: 29 of 49 in 5 minutes), asked before each as the monitors ask (RoomSlackSec 15), and as background requests; without
    /// room the fetching stops there and the page shows what it has | IMPLIES: a Travel press or a live find always finds the fetches the page's
    /// automatic ones leave (in his picture the press waited for "next in 112 s"); a press of Search or Show more is still his and fetches its first 10
    /// at once.
    /// </summary>
    public const int ShowAtLeast = 10, FetchAtMost = 40;
    const int RoomSlackSec = 15;

    /// <summary>
    /// Round 150 - Dillon 01-02 01:43 UTC: "I'm pretty certain that the waystone buying feature is bugged, and because I searched for waystones and it says
    /// there are none, when in reality there are waystones im looking at the trade site." VERIFIED in his log 17:39:03 his time: the site refused "count
    /// 10, and 1" (the Pack Size pool and # Modifiers) as "too complex ... Logging in will increase this limit"; the try again dropped the pool, not the
    /// modifier count, and of the 40 cheapest of 100,000 Waystones fetched none had the Pack Size hits. VERIFIED in the same log: the site has scored searches
    /// higher since 12-29 - the same stat groups answered at 16 on 12-28 and 80 on 12-30 - so round 99's model (below 41) no longer held.
    /// The site's scores now (his log 12-30 to 01-01, Buy page searches): one "and" group of 1 line alone 60, "and 1, and n" 70 + 5n (n = 2, 3, 4), "count 5,
    /// and 1" 95. So: the search's own filters 50, an "and" group 5 + 5 a line, a count group 10 + 5 a line (one point: count 5).
    /// HYPOTHESIS: the totals boxes and the rarity add nothing of their own (the logged searches do not say which were set).
    /// </summary>
    public const int SearchCost = 50;
    public static int CountCost(int lines) => 10 + 5 * lines;
    public static int AndCost(int lines) => 5 + 5 * lines;

    /// <summary>
    /// The site's complexity limit as the page plans a search to it, one for searches sent signed in and one for the rest, learned as the searches go:
    /// an answered search's own number raises it to that; a refused one lowers it below the app's estimate of it.
    /// CLAUDE-CHOICE(buy-limit-not-signed-in-115): planned at 115 when not signed in - between the highest answered (100, "and 4, count 3", 12-30) and
    /// his refused search (120 by the estimate) | IMPLIES: a search of 105 to 115 is tried; if the site refuses it, it costs one search and the next is
    /// planned lower for as long as the app runs.
    /// CLAUDE-CHOICE(buy-limit-signed-in-200): planned at 200 when signed in - Path of Building 2's figure ("the trade site has a maximum complexity of 200
    /// for each query", TradeQueryGenerator.lua:1068), not seen on the site | IMPLIES: signed in, two pools of his or a pool and the counts go to the site
    /// at once; a lower real limit costs a refused search, then is learned.
    /// </summary>
    public sealed class SiteLimit(int plan, int highestAnswered)
    {
        public int Plan { get; private set; } = plan;
        public int HighestAnswered { get; private set; } = highestAnswered;
        public int? LowestRefused { get; private set; }
        public void Answered(int complexity)
        {
            HighestAnswered = Math.Max(HighestAnswered, complexity);
            Plan = Math.Max(Plan, complexity);
        }
        public void Refused(int estimate)
        {
            LowestRefused = Math.Min(LowestRefused ?? int.MaxValue, estimate);
            Plan = Math.Min(Plan, estimate - 5);
        }
    }

    /// <summary>The page's two limits, for as long as the app runs (the Buy page's searches run one at a time, on the window's thread).</summary>
    public static readonly SiteLimit NotSignedIn = new(115, 100), SignedIn = new(200, 100);
    /// <summary>Whether the last search went signed in (the summary above the Search button plans to that limit).</summary>
    public static bool LastSigned { get; private set; }

    /// <summary>Round 150: his sign-in for the page's Waystone searches (the window sets it from the live searches'; null on the command line).</summary>
    public Func<Task<SignedSend?>>? Signed { get; init; }

    string SellersOr(string asked) => asked.Length > 0 ? asked : e.Settings.Pricing.SellersForChecks;

    /// <summary>The least modifiers a Waystone asked for has: the total hits asked, or the pools' hits together when more (each modifier adds to one pool).</summary>
    public static int LeastModifiers(WaystoneBuyAsk a) => Math.Max(a.TotalHits, a.Hits.Sum());

    static int CountLines(WaystoneBuyAsk a) => (LeastModifiers(a) > 0 ? 1 : 0) + (a.Room ? 1 : 0);

    /// <summary>The app's estimate of a Waystone search's complexity with these pools on the site (and the modifier counts when `counts`).</summary>
    public static int Complexity(WaystoneBuyAsk a, IEnumerable<int> site, bool counts) =>
        SearchCost + site.Sum(i => CountCost(WaystonePools.All[i].Keys.Count)) + (counts && CountLines(a) > 0 ? AndCost(CountLines(a)) : 0);

    /// <summary>
    /// Which asked pools the site counts and which are counted here: the pools in the order that tells the most (hits asked over the pool's lines: 2 of
    /// Monster Rarity's 5 before 1 of Item Rarity's 11), each counted on the site while the search stays at the limit or under. The modifier counts
    /// (# Modifiers, # Empty Modifiers) go first when he asked for total hits or room, else after the pools only when a pool is counted here and there is
    /// room: round 150 - with every pool on the site, "# Modifiers at least the pools' hits" says nothing more (a modifier adds to one pool only).
    /// </summary>
    public static (List<int> Site, List<int> Here, bool Counts) SplitPools(WaystoneBuyAsk a) => SplitPools(a, (LastSigned ? SignedIn : NotSignedIn).Plan);

    public static (List<int> Site, List<int> Here, bool Counts) SplitPools(WaystoneBuyAsk a, int limit)
    {
        var asked = Enumerable.Range(0, Math.Min(a.Hits.Count, WaystonePools.All.Count)).Where(i => a.Hits[i] > 0)
            .OrderByDescending(i => (double)a.Hits[i] / WaystonePools.All[i].Keys.Count).ThenBy(i => WaystonePools.All[i].Keys.Count).ToList();
        var countLines = CountLines(a);
        var used = SearchCost;
        var counts = false;
        if (countLines > 0 && (a.Room || a.TotalHits > a.Hits.Sum())) { used += AndCost(countLines); counts = true; }
        List<int> site = [], here = [];
        foreach (var i in asked)
        {
            var cost = CountCost(WaystonePools.All[i].Keys.Count);
            if (used + cost <= limit) { site.Add(i); used += cost; } else here.Add(i);
        }
        if (!counts && countLines > 0 && here.Count > 0 && used + AndCost(countLines) <= limit) counts = true;
        return (site, here, counts);
    }

    /// <summary>The Waystone search: its tier and up, its rarity and corruption, at least the totals asked, a count group for each pool the site counts (at
    /// least the hits asked), and the modifier counts (at least LeastModifiers; one empty for Room) - the cheapest first, one listing a seller.</summary>
    public JsonObject WaystoneQuery(WaystoneBuyAsk a, IReadOnlyCollection<int>? sitePools = null, bool? modifierCounts = null)
    {
        var split = SplitPools(a);
        return WaystoneQuery(a, SellersOr(a.Sellers), sitePools ?? split.Site, modifierCounts ?? split.Counts);
    }

    /// <summary>WaystoneQuery with the sellers, the site's pools and the counts given (round 150: the buy-split-check builds it with no engine).</summary>
    public static JsonObject WaystoneQuery(WaystoneBuyAsk a, string sellers, IReadOnlyCollection<int> pools, bool counts)
    {
        static JsonObject Min(int v) => new() { ["min"] = v };
        var map = new JsonObject { ["map_tier"] = Min(Math.Max(1, a.Tier)) };
        string[] totals = ["map_rare_monsters", "map_magic_monsters", "map_iir", "map_packsize"];
        for (var i = 0; i < totals.Length && i < a.Totals.Count; i++)
            if (a.Totals[i] > 0) map[totals[i]] = Min(a.Totals[i]);
        var type = new JsonObject { ["category"] = new JsonObject { ["option"] = "map.waystone" } };
        if (a.Rarity.Length > 0) type["rarity"] = new JsonObject { ["option"] = a.Rarity };
        var filters = new JsonObject
        {
            ["type_filters"] = new JsonObject { ["filters"] = type },
            ["map_filters"] = new JsonObject { ["filters"] = map },
            ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["collapse"] = new JsonObject { ["option"] = "true" } } },
        };
        // Room: a corrupted Waystone takes no new modifier, so room asks for one not corrupted.
        var corrupted = a.Room ? "false" : a.Corrupted;
        if (corrupted.Length > 0) filters["misc_filters"] = new JsonObject { ["filters"] = new JsonObject { ["corrupted"] = new JsonObject { ["option"] = corrupted } } };
        var q = new JsonObject { ["status"] = new JsonObject { ["option"] = sellers }, ["filters"] = filters };
        var stats = new JsonArray();
        foreach (var i in pools.Where(i => i < a.Hits.Count && a.Hits[i] > 0))
            stats.Add(new JsonObject
            {
                ["type"] = "count", ["value"] = Min(a.Hits[i]),
                ["filters"] = new JsonArray(WaystonePools.All[i].Keys.Select(k => (JsonNode)new JsonObject { ["id"] = "explicit." + k }).ToArray()),
            });
        if (counts)
        {
            // VERIFIED 12-21 (a real search: tier 15 and up, rare, not corrupted, at least 5 modifiers and at least 1 empty - Waystones listed): the site
            // counts both on Waystones (data/cache/trade-stats.json: "# Modifiers", "# Empty Modifiers").
            var every = new JsonArray();
            if (LeastModifiers(a) is var least and > 0) every.Add(new JsonObject { ["id"] = "pseudo.pseudo_number_of_affix_mods", ["value"] = Min(least) });
            if (a.Room) every.Add(new JsonObject { ["id"] = "pseudo.pseudo_number_of_empty_affix_mods", ["value"] = Min(1) });
            if (every.Count > 0) stats.Add(new JsonObject { ["type"] = "and", ["filters"] = every });
        }
        if (stats.Count > 0) q["stats"] = stats;
        return new JsonObject { ["query"] = q, ["sort"] = new JsonObject { ["price"] = "asc" } };
    }

    /// <summary>Whether a listing has the hits asked of these pools (those counted here) and the total hits asked.</summary>
    public static bool HasHits(TradeItem item, IReadOnlyList<int> hits, IEnumerable<int>? pools = null, int totalHits = 0)
    {
        var h = WaystonePools.HitsOf(item);
        var those = pools?.ToHashSet() ?? [.. Enumerable.Range(0, hits.Count)];
        return h.Sum() >= totalHits && hits.Select((n, i) => !those.Contains(i) || i >= h.Length || h[i] >= n).All(x => x);
    }

    /// <summary>The tablet search: full ones of its kind and rarity ("nonunique": magic or rare) with every line asked, as the tablet pricer asks
    /// (TabletPricer.QueryFor: a line at a number asks that or more, a "reduced" one that much reduced or more); round 99: of the sellers asked.</summary>
    public JsonObject TabletQuery(TabletAsk a, string sellers = "")
    {
        var j = e.Tablets.QueryFor(a);
        if (j["query"] is JsonObject q) q["status"] = new JsonObject { ["option"] = SellersOr(sellers) };
        return j;
    }

    /// <summary>One try of a Waystone search (the buy-split-check gives a made-up site instead): its query, the pools the site counts and those counted
    /// here, whether it goes signed in, which try it is and the app's estimate of its complexity.</summary>
    public delegate Task<BuyResult> WaystoneTry(JsonObject query, IReadOnlyList<int> site, IReadOnlyList<int> here, bool signed, int retried, int estimate);

    /// <summary>The Waystone search made now: signed in when the app's browser has his session (round 150), its pools split to that limit (SplitPools).
    /// When the site still says it is too complex it is made again with less, at most three times: first without the modifier counts (round 150: the
    /// total hits are checked here on every listing anyway; room for another modifier is the site's alone, so a search asking it keeps them), then with
    /// one site pool fewer (counted here instead, the counts back when they fit).</summary>
    public async Task<BuyResult> WaystonesAsync(WaystoneBuyAsk a, CancellationToken ct)
    {
        SignedSend? signed = null;
        if (Signed is { } read) try { signed = await read(); } catch { }
        var sellers = SellersOr(a.Sellers);
        return await WaystonesAsync(a, sellers, signed is not null, NotSignedIn, SignedIn,
            (q, site, here, asSigned, retried, estimate) => SearchAsync(q, KeepFor(a, here), ct, sellers, site, here, retried, asSigned ? signed : null, estimate));
    }

    // Room: a corrupted Waystone is never shown, whatever came back (the site's own filter asks it already; this holds it on the page as well)
    // Round 125, Dillon 12-28 (a picture of Tier 15+, Rarity 3+, Effectiveness 2+, Total hits 7+: "10,000 listed - 0 shown"): "Is this configuration
    // broken? Like I'm trying to use the 7 hits, but it's not working." VERIFIED in his log 10:26:11: the site was given Rarity and "# Modifiers at
    // least 7" (complexity 27) and listed 10,000; the total hits were then never checked on the listings - only Effectiveness was. The total hits are
    // now checked on every listing fetched as well, whatever the site was given: the site's modifier count is the site's, the pools' hits are ours.
    public static Func<Listing, bool>? KeepFor(WaystoneBuyAsk a, IReadOnlyList<int> herePools) =>
        herePools.Count > 0 || a.TotalHits > 0 || a.Room ? l => HasHits(l.Item, a.Hits, herePools, a.TotalHits) && !(a.Room && l.Item.Corrupted) : null;

    /// <summary>WaystonesAsync's steps with the try given and the limits given (the buy-split-check runs them against a made-up site, no request sent).</summary>
    public static async Task<BuyResult> WaystonesAsync(WaystoneBuyAsk a, string sellers, bool signed, SiteLimit notSigned, SiteLimit signedLimit, WaystoneTry attempt)
    {
        var limit = signed ? signedLimit : notSigned;
        LastSigned = signed;
        var (site, here, counts) = SplitPools(a, limit.Plan);
        for (var retried = 0; ; retried++)
        {
            var estimate = Complexity(a, site, counts);
            try
            {
                var r = await attempt(WaystoneQuery(a, sellers, site, counts), [.. site], [.. here], signed, retried, estimate);
                if (r.Search.Complexity is { } cx) limit.Answered(cx);
                return r;
            }
            catch (TradeException ex) when (ex.Message.Contains("complex", StringComparison.OrdinalIgnoreCase) && retried < 3 && (site.Count > 0 || (counts && !a.Room)))
            {
                var wasSigned = signed;
                // HYPOTHESIS: the site says "Logging in will increase this limit" only to a search it did not take as signed in (his 17:39 refusal, sent
                // not signed in, said it); a session it does not know is then planned as not signed in from here on.
                if (signed && ex.Message.Contains("Logging in", StringComparison.OrdinalIgnoreCase)) { signed = false; limit = notSigned; LastSigned = false; }
                limit.Refused(estimate);
                if (counts && !a.Room) counts = false;
                else
                {
                    here.Add(site[^1]);
                    site.RemoveAt(site.Count - 1);
                    counts = CountLines(a) > 0 && (a.Room || Complexity(a, site, true) <= limit.Plan);
                }
                Log.Info($"Buy page: the Waystone search was too complex for the site (try {retried + 1}, the app's estimate {estimate}{(wasSigned ? ", sent signed in" : "")}); "
                         + $"searching again with the site counting {(site.Count == 0 ? "no pool" : string.Join(", ", site.Select(i => WaystonePools.All[i].Short)))}"
                         + $"{(counts ? " and the modifiers" : "")} - planned to {limit.Plan}{(signed ? " signed in" : " not signed in")}.");
            }
        }
    }

    public Task<BuyResult> TabletsAsync(TabletAsk a, string sellers, CancellationToken ct) =>
        SearchAsync(TabletQuery(a, sellers), l => !TabletStats.IsSpent(l.Item), ct, SellersOr(sellers), [], [], 0);

    async Task<BuyResult> SearchAsync(JsonObject q, Func<Listing, bool>? keep, CancellationToken ct, string sellers, IReadOnlyList<int> site, IReadOnlyList<int> here,
        int retried, SignedSend? signed = null, int? estimate = null)
    {
        var league = e.Settings.League;
        var search = await e.Trade.SearchAsync(league, q, ct, signed);
        var r = new BuyResult(league, search, [], sellers) { Keep = keep, SiteCounted = site, HereCounted = here, Retried = retried, SignedIn = signed is not null };
        await MoreAsync(r, ct);
        Log.Info($"Buy page search: {search.Total} listed, {r.Listings.Count} of the {r.Fetched} fetched shown{(here.Count > 0 ? $" ({string.Join(", ", here.Select(i => WaystonePools.All[i].Short))} counted here)" : "")}"
                 + (estimate is { } est ? $"; complexity {search.Complexity?.ToString(CultureInfo.InvariantCulture) ?? "not given"} (the app's estimate {est}), {(signed is null ? "not signed in" : "sent signed in")}" : ""));
        return r;
    }

    /// <summary>The next 10 listings of a search (fewer at its end); his own and (a tablet's) spent ones left out. When hits are counted here, 10 more at a
    /// time until ShowAtLeast show or FetchAtMost are fetched (buy-fetch-until-10), the ones after the first only while the monitors' share has room
    /// (buy-extra-fetch-share).</summary>
    public Task MoreAsync(BuyResult r, CancellationToken ct) => MoreAsync(r, e.Settings.AccountName.Trim(), async (ids, extra, c) =>
    {
        if (!extra) return await e.Trade.FetchAsync(r.Search, ids, c);
        if (e.Guard.RoomAt(Policies.Fetch, 1, PoE2PriceTool.Monitoring.MonitorService.Reserve).AtUtc > DateTime.UtcNow.AddSeconds(RoomSlackSec))
        {
            Log.Info($"Buy page: {r.Listings.Count} shown of the {r.Fetched} fetched; no more fetched now - the fetches left are kept for Travel presses and live finds (press Show more for the next 10)");
            return null;
        }
        return await RequestGuard.InBackground(PoE2PriceTool.Monitoring.MonitorService.Reserve, () => e.Trade.FetchAsync(r.Search, ids, c));
    }, ct);

    /// <summary>MoreAsync's steps with the fetching given (the buy-fetch-check runs them on made-up listings, no request sent): `fetch` gets the ids and
    /// whether it is an automatic fetch after the press's first (extra); null from it stops the fetching.</summary>
    public static async Task MoreAsync(BuyResult r, string account, Func<List<string>, bool, CancellationToken, Task<List<Listing>?>> fetch, CancellationToken ct)
    {
        var shownBefore = r.Listings.Count;
        var fetchedBefore = r.Fetched;
        r.HeldBack = false;
        do
        {
            var ids = r.Search.Ids.Skip(r.Fetched).Take(FetchEach).ToList();
            if (ids.Count == 0) return;
            if (await fetch(ids, r.Fetched > fetchedBefore, ct) is not { } fetched) { r.HeldBack = r.Fetched > fetchedBefore; return; }
            r.Fetched += ids.Count;
            r.Listings.AddRange(fetched.Where(l => (account.Length == 0 || !string.Equals(l.Account, account, StringComparison.OrdinalIgnoreCase)) && (r.Keep?.Invoke(l) ?? true)));
        }
        while (r.Keep is not null && r.Listings.Count - shownBefore < ShowAtLeast && r.Fetched - fetchedBefore < FetchAtMost);
    }

    /// <summary>A listing's price in exalted orbs; null when it has none, or its currency is not known.</summary>
    public double? Ex(Listing l) => l.Price is null ? null : e.ToExalted(l.Price) is { } x && x > 0 && double.IsFinite(x) ? x : null;
}
