using System.Globalization;
using System.Numerics;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.Bases;

/// <summary>Where an outcome's line comes from: already on the base, made by the currency it names, or nothing named yet.</summary>
public enum LineSource { OnBase, Made, NotSaid }

/// <summary>
/// One modifier of an outcome (a hybrid's lines are one). Index: its first line's place in CraftOutcome.Affixes, Count: how many lines it is. Chance: one
/// use of what it names makes it, with the modifiers made before it on the item (1 = certain; null = not known, Why says the reason). Why: why the
/// chance is null or 0. Pool: "1,000 of 31,400" - its weight and everything the currency could have added then (null when there is no one such pool).
/// </summary>
public sealed record LineOdds(int Index, int Count, LineSource Source, double? Chance, string Why, (double Hit, double All)? Pool);

/// <summary>
/// One step on the way to an outcome: the currencies used together (Uses), the lines it makes (Lines: places in LineOdds), how many times it is used at
/// most (Times), the chance it makes all of them (null = not known) and the chance the try gets this far (Reach). Kind: what put it there; Key: what
/// his own order names it by (CraftOutcome.Order; "" for one the app added, which goes where it is needed).
/// </summary>
public sealed record StepOdds(IReadOnlyList<string> Uses, IReadOnlyList<int> Lines, int Times, double? Chance, double Reach, StepKind Kind, string Key);

/// <summary>What put a step there: a line names its currency; every try uses it and no line names it; this case uses it and no line names it; the app added
/// it, for the item must be Magic or Rare by the next step.</summary>
public enum StepKind { Line, EveryTry, Case, Added }

/// <summary>
/// An outcome's odds and what it costs to hit. Chance: one try makes every line (null while a line has no currency or its odds are not known). Known: the
/// chance of the lines that are known (when Chance is null). Own: what this case uses on top of what every try uses, OwnEx its price. HitEx: one try
/// that makes it, everything counted. ExpectedEx: what it costs on average until a try makes it. Unpriced: own currency the exchange has no price for
/// (left out of the costs). Notes: what the numbers rest on, in words.
/// </summary>
public sealed record CaseOdds(double? Chance, double? Known, IReadOnlyList<LineOdds> Lines, IReadOnlyList<StepOdds> Steps, IReadOnlyList<AttemptLine> Own, double OwnEx,
    double HitEx, double? ExpectedEx, IReadOnlyList<string> Unpriced, IReadOnlyList<string> Notes)
{
    /// <summary>Tries until one makes it, on average.</summary>
    public double? Tries => Chance is > 0 and { } c ? 1 / c : null;
}

/// <summary>
/// The odds that a try on a crafting base makes an outcome. Dillon 12-15 17:45: "I want you to say what currency you're using to get this modifier ... we're
/// not saying what currency we're being used to get it, so we can't do a calculation on the actual odds of this occurring. Right? We have the weightings".
///
/// How it works them out: the item starts as the base (its own lines on it), then every step runs on it in crafting order - each modifier the currency
/// could add, at this item level, on a side with room, of a kind not on the item yet, weighed by poe2db's estimate. Every way the item can look after a
/// step is kept with its chance, so "cold then life" and "life then cold" both count.
///
/// CLAUDE-CHOICE(odds-one-pool): prefixes and suffixes are drawn from one pool by weight (how the community's crafting calculators do it; the game's
/// files do not say) | IMPLIES: an Exalted Orb on an item with room on both sides lands on the side with more weight more often.
/// CLAUDE-CHOICE(odds-floor-keeps-best): "except if a specific Modifier type would be excluded entirely" (the game's words on Minimum Modifier Level)
/// is read as: a modifier whose every tier is below the orb's level stays in with its highest tier | IMPLIES: a Perfect Exalted Orb still adds such a
/// modifier, at its best tier only.
/// CLAUDE-CHOICE(odds-no-weight-left-out): a modifier poe2db has no estimate for is left out of the pool and named in the notes | IMPLIES: the chances
/// shown are a little high by its missing share (5 of a ring's 203 tiers: cast speed).
/// CLAUDE-CHOICE(odds-order): steps run by what they need (Normal, then Magic, then Rare items), then in the lines' own order, a currency no line names
/// after the lines' of its kind; lines naming the same currency are one step, in any order | IMPLIES: he never has to sort the lines, and may: his own
/// order (CraftOutcome.Order) goes first.
/// CLAUDE-CHOICE(odds-extra-steps): a currency no line names (every try's, or the case's own) that adds a modifier is a step too: it adds a random one,
/// which takes a place and leaves the pool (or is a wanted one, by luck) | IMPLIES: a Regal Orb on top makes the lines after it a little likelier or
/// harder, as in the game. One that takes modifiers off (Chaos Orb, Annulment) and that no line names stays a cost only, and a note says so.
/// CLAUDE-CHOICE(odds-missing-upgrade): a line whose currency needs a Magic or a Rare item, with nothing before it that makes it one, gets an Orb of
/// Transmutation or a Regal Orb before it (its random modifier and its price counted), named in the notes | IMPLIES: his gloves' Greater Exalted Orb on a
/// Magic base has odds instead of "cannot"; putting the orb he really uses on the case replaces it.
/// CLAUDE-CHOICE(odds-stop-on-miss): a try stops at the first step that misses, so a case's own currency is paid only when the steps before it hit |
/// IMPLIES: the cost until it hits is lower than "one full try times the tries".
/// CLAUDE-CHOICE(odds-removal-one-other): an Annulment, Chaos Orb or Perfect essence on an item with nothing else known on it counts one other modifier
/// there (the one it is used to take off) | IMPLIES: exact on a Magic item, the lowest chance on a Rare one with more unwanted modifiers.
/// </summary>
public static class CraftOdds
{
    // ------------------------------------------------------------------ the data

    static Dictionary<string, string>? _families;
    static readonly object Gate = new();

    sealed class SlimMods { public List<SlimMod> Mods { get; set; } = []; }
    sealed class SlimMod { public string Id { get; set; } = ""; public List<string> Families { get; set; } = []; }

    /// <summary>Each modifier's exclusion group (an item holds one modifier of a group), from data/game/modifiers.json; read once. Safe on any thread.</summary>
    public static bool Warm()
    {
        lock (Gate)
        {
            if (_families is not null) return true;
            try
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                if (GameData.Current?.Modifiers is { } held)
                    foreach (var m in held.Mods) map.TryAdd(m.Id, m.Families.Count > 0 ? string.Join("+", m.Families) : m.Type);
                else if (GameData.FileOf("modifiers") is { } file && File.Exists(file))
                {
                    using var stream = File.OpenRead(file);
                    foreach (var m in System.Text.Json.JsonSerializer.Deserialize<SlimMods>(stream, ConfigStore.Options)?.Mods ?? [])
                        if (m.Families.Count > 0) map.TryAdd(m.Id, string.Join("+", m.Families));
                }
                if (map.Count == 0) return false;
                _families = map;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                Log.Warn($"Crafting odds: the modifiers' groups not read ({ex.GetType().Name}: {ex.Message}).");
                return false;
            }
        }
    }

    /// <summary>True once Warm has read the groups (the window asks without waiting).</summary>
    public static bool Ready { get { lock (Gate) return _families is not null; } }

    sealed record Mod(GameEntry Entry, int Weight, int Tier);

    /// <summary>One kind of modifier on one side: an item holds one modifier of it.</summary>
    sealed class Unit
    {
        public required string Family { get; init; }
        public required int Side { get; init; } // 0 prefix, 1 suffix
        public List<Mod> Mods { get; } = [];
    }

    /// <summary>Everything orbs can add to a class with these tags, before item level: its units, and the modifiers poe2db has no estimate for.</summary>
    sealed class Pool
    {
        public required GameClass Class { get; init; }
        public required IReadOnlyList<string> Tags { get; init; }
        /// <summary>The base it is for ("" = any base of the class): its most catalyst quality (Omen of Catalysing Exaltation).</summary>
        public string BaseName { get; init; } = "";
        public List<Unit> Units { get; } = [];
        public List<GameEntry> NoWeight { get; } = [];
        /// <summary>Round 116: the modifiers whose weight is another class's poe2db estimate (ModWeights weight-borrow-kin), poe2db having none here.</summary>
        public List<GameEntry> Borrowed { get; } = [];
        public List<(EssenceRef Ref, GameEntry Entry, int Unit)> Essences { get; } = [];
        /// <summary>Round 116: the desecrated-domain modifiers a bone can give this class (no orb adds them; an item holds one), each with its tier.</summary>
        public List<(GameEntry Entry, int Tier)> Desecrated { get; } = [];
    }

    static readonly Dictionary<string, Pool> Pools = [];
    static object? _poolsOf;

    const int MaxUnits = 60; // a unit's place + 1 fits in 6 bits (State.Lines), 63 = "some kind not known"

    static Pool MakePool(GameModCatalogue mods, GameClass c, IReadOnlyList<string> tags, string baseName)
    {
        lock (Gate)
        {
            var source = (mods, ModWeights.Current, _families);
            if (!Equals(_poolsOf, source)) { Pools.Clear(); _poolsOf = source; }
            var key = c.Id + "|" + baseName + "|" + string.Join(",", tags);
            if (Pools.TryGetValue(key, out var had)) return had;
            var tagSet = tags.ToHashSet(StringComparer.Ordinal);
            var attr = ModWeights.AttrOf(tags);
            var pool = new Pool { Class = c, Tags = tags, BaseName = baseName };
            var byId = new Dictionary<string, GameEntry>(StringComparer.Ordinal);
            foreach (var e in mods.Data.Entries) byId.TryAdd(e.Id, e);
            int UnitOf(GameEntry e)
            {
                var family = _families!.GetValueOrDefault(e.Id) ?? e.Type;
                var side = e.Gen == GameModBuilder.GenSuffix ? 1 : 0;
                var at = pool.Units.FindIndex(u => u.Family == family && u.Side == side);
                if (at >= 0) return at;
                pool.Units.Add(new Unit { Family = family, Side = side });
                return pool.Units.Count - 1;
            }
            var rolls = mods.Data.Entries.Where(e => e.Domain == GameModBuilder.DomainItem && e.Gen is GameModBuilder.GenPrefix or GameModBuilder.GenSuffix
                                                     && e.Domain == GameModBuilder.DomainItem && !e.EssenceOnly && e.Spawns(tagSet)).ToList();
            // Tiers as the pickers number them (GameMods.Families): the entries with the same game stats, best first.
            foreach (var g in rolls.GroupBy(e => (e.Gen, string.Join(",", e.Stats.OrderBy(s => s, StringComparer.Ordinal)))))
            {
                var n = 0;
                foreach (var e in g.OrderByDescending(e => e.Level).ThenByDescending(e => e.Max.Sum(x => (double)Math.Abs(x))))
                {
                    n++;
                    // Round 116 (Dillon 12-25 19:47 UTC: "why on earth does crafting bases say not known ..."): the weight the Compendium shows - poe2db's
                    // own, or where it has not estimated the class yet the same modifier's estimate on the nearest kind of item (weight-borrow-kin).
                    var shown = ModWeights.WeightShown(e.Id, c.Id, attr, baseName.Length > 0 ? baseName : null);
                    if (shown.Borrowed && shown.IsEstimate) pool.Borrowed.Add(e);
                    if (shown.Weight is { } known && ModWeights.IsEstimate(known)) pool.Units[UnitOf(e)].Mods.Add(new Mod(e, known, n));
                    else { pool.NoWeight.Add(e); pool.Units[UnitOf(e)].Mods.Add(new Mod(e, 0, n)); }
                }
            }
            if (c.Desecrated)
                foreach (var g in mods.Data.Entries.Where(e => e.Domain == GameModBuilder.DomainDesecrated && e.Gen is GameModBuilder.GenPrefix or GameModBuilder.GenSuffix && e.Spawns(tagSet))
                             .GroupBy(e => (e.Gen, string.Join(",", e.Stats.OrderBy(s => s, StringComparer.Ordinal)))))
                {
                    var n = 0;
                    foreach (var e in g.OrderByDescending(e => e.Level).ThenByDescending(e => e.Max.Sum(x => (double)Math.Abs(x)))) pool.Desecrated.Add((e, ++n));
                }
            foreach (var essence in c.Essences.GroupBy(r => r.Essence))
            {
                var mine = essence.Select(r => (Ref: r, Entry: byId.GetValueOrDefault(r.Mod))).Where(x => x.Entry is not null).ToList();
                // An essence with a modifier per armour type (Enhancement: six) gives the one this base can roll.
                var fits = mine.Where(x => x.Entry!.Spawns(tagSet)).ToList();
                foreach (var x in fits.Count > 0 && fits.Count < mine.Count ? fits : mine) pool.Essences.Add((x.Ref, x.Entry!, UnitOf(x.Entry!)));
            }
            return Pools[key] = pool;
        }
    }

    // ------------------------------------------------------------------ the lines

    /// <summary>One modifier of the outcome: its lines, and which of the pool's modifiers are it (Share: 1, or the part of the roll that reaches it).</summary>
    sealed class Want
    {
        public required int Index { get; init; }
        public required List<AffixSpec> Specs { get; init; }
        public required Dictionary<GameEntry, double> Share { get; init; }
        public bool OnBase { get; set; }
        /// <summary>The side its modifiers are on, or the one the line names; 0 prefix, 1 suffix, -1 neither known.</summary>
        public int Side { get; set; } = -1;
        public List<string> Uses => Specs.FirstOrDefault(s => s.Uses is { Count: > 0 })?.Uses ?? [];
        public string Words => string.Join(" / ", Specs.Select(s => s.Text));
    }

    static string Key(string text) => StatIndex.Normalize(text).Replace(" (local)", "", StringComparison.Ordinal);

    static bool Slotless(AffixSpec a) => a.Generation is "augment" or "corrupted";

    static (double Low, double High, double Step) RollOf(GameLine l)
    {
        var low = new ItemMod { Text = ModTiers.AtRoll(l.Text, true) }.Value ?? double.NaN;
        var high = new ItemMod { Text = ModTiers.AtRoll(l.Text, false) }.Value ?? double.NaN;
        if (low > high) (low, high) = (high, low);
        var step = l.Text.Contains(" to ", StringComparison.Ordinal) && l.Text.StartsWith("Adds", StringComparison.Ordinal) ? 0.5 : l.Text.Contains('.') ? 0.1 : 1;
        return (low, high, step);
    }

    /// <summary>How much of a roll from low to high is at least "least": every value the roll can take counts the same.</summary>
    static double Reach(double low, double high, double step, double? least)
    {
        if (least is not { } min || min <= low + 1e-9) return 1;
        if (double.IsNaN(low) || double.IsNaN(high) || min > high + 1e-9) return 0;
        var all = Math.Round((high - low) / step) + 1;
        var reach = Math.Floor((high - min) / step + 1e-9) + 1;
        return Math.Clamp(reach / all, 0, 1);
    }

    /// <summary>The part of this modifier's rolls that is the wanted line(s): 0 when it is another modifier.</summary>
    static double ShareOf(List<AffixSpec> specs, GameEntry e, int tier, bool essence)
    {
        var a = specs[0];
        if (a.Pseudo is { } total || a.Generation == "pseudo")
        {
            if (ItemPricer.TotalParts(a.Pseudo ?? "") is not { } parts) return 0;
            double low = 0, high = 0, step = 1;
            var any = false;
            foreach (var l in e.Lines)
                if (parts.FirstOrDefault(p => Key(p.Text) == Key(l.TradeText)) is { Text: not null } part)
                {
                    var (lo, hi, st) = RollOf(l);
                    any = true;
                    (low, high, step) = (low + lo * part.Times, high + hi * part.Times, st * part.Times);
                }
            return any ? Reach(low, high, step, a.Min) : 0;
        }
        if (a.Generation is "prefix" or "suffix" && a.Generation != (e.Gen == GameModBuilder.GenSuffix ? "suffix" : "prefix")) return 0;
        // CLAUDE-CHOICE(odds-pure-modifier): a line on its own is the one-line modifier of that text, a hybrid's lines are that hybrid | IMPLIES: a
        // hybrid that happens to give enough of the same stat is not counted as having made the line.
        if (e.Lines.Count != specs.Count) return 0;
        var share = 1.0;
        for (var i = 0; i < specs.Count; i++)
        {
            if (Key(specs[i].Text) != Key(e.Lines[i].TradeText)) return 0;
            if (specs[i].Min is not { } least) continue;
            var (lo, hi, st) = RollOf(e.Lines[i]);
            share *= e.Lines[i].Negated ? 1 : Reach(lo, hi, st, least);
        }
        // The tier as the picker numbers it; a line with its own least roll is judged by that roll (its tier may be another group's).
        if (a.Min is null && a.UpToTier is { } upTo && upTo < 99 && tier > upTo && !essence) return 0;
        return share;
    }

    static List<Want> Wants(CraftOutcome o, Pool pool)
    {
        var list = new List<Want>();
        var all = pool.Units.SelectMany(u => u.Mods.Select(m => (m.Entry, m.Tier))).ToList();
        var inPool = all.Select(x => x.Entry).ToHashSet();
        // An essence's own modifier that no orb can add: its tier against the orbs' ladder is judged by its roll (no tier number of its own).
        foreach (var x in pool.Essences) if (inPool.Add(x.Entry)) all.Add((x.Entry, 0));
        // A bone's own modifiers (round 116): a line can be one of them.
        foreach (var x in pool.Desecrated) if (inPool.Add(x.Entry)) all.Add((x.Entry, x.Tier));
        for (var i = 0; i < o.Affixes.Count;)
        {
            var a = o.Affixes[i];
            var take = 1;
            if (!Slotless(a) && a.Generation != "pseudo" && a.Min is not null && a.UpToTier is not null)
                foreach (var n in all.Select(x => x.Entry.Lines.Count).Distinct().Where(n => n > 1).OrderDescending())
                {
                    if (i + n > o.Affixes.Count) continue;
                    var run = o.Affixes.GetRange(i, n);
                    if (run.Any(x => x.Min is null || x.UpToTier != a.UpToTier || x.Generation != a.Generation)) continue;
                    if (!all.Any(x => x.Entry.Lines.Count == n && run.Select((s, k) => Key(s.Text) == Key(x.Entry.Lines[k].TradeText)).All(ok => ok))) continue;
                    take = n;
                    break;
                }
            var specs = o.Affixes.GetRange(i, take);
            var share = new Dictionary<GameEntry, double>();
            foreach (var (e, tier) in all)
                if (ShareOf(specs, e, tier, tier == 0) is > 0 and var s) share.TryAdd(e, s);
            // An essence-only modifier beside an orbs' ladder of the same line: it counts when it rolls at least the wanted tier's lowest roll.
            if (specs is [{ Min: null, UpToTier: { } up and < 99 }] && all.Where(x => x.Tier == up && ShareOf(specs, x.Entry, x.Tier, false) > 0).Select(x => x.Entry).FirstOrDefault() is { } edge)
                foreach (var e in share.Keys.Where(e => all.Any(x => x.Entry == e && x.Tier == 0)).ToList())
                {
                    var (lo, hi, st) = RollOf(e.Lines[0]);
                    if (Reach(lo, hi, st, RollOf(edge.Lines[0]).Low) is > 0 and var s) share[e] = s; else share.Remove(e);
                }
            var sides = share.Keys.Select(e => e.Gen == GameModBuilder.GenSuffix ? 1 : 0).Distinct().ToList();
            var side = a.Generation switch { "prefix" => 0, "suffix" => 1, _ => sides.Count == 1 ? sides[0] : -1 };
            list.Add(new Want { Index = i, Specs = specs, Share = share, Side = side });
            i += take;
        }
        return list;
    }

    // ------------------------------------------------------------------ the item and the steps on it

    /// <summary>
    /// How the item looks: Junk - the unwanted kinds on it (a bit per unit); Lines - six bits per wanted modifier: 0 not on it, 63 on it with a kind not
    /// known, else its unit + 1; Suffix - a bit per wanted modifier whose kind is not known and that is a suffix; OtherP / OtherS - unwanted modifiers
    /// whose kind is not known; Locked - a bit per wanted modifier that is fractured; Rarity 1 normal, 2 magic, 3 rare, 0 not said; Bone - a bone has
    /// desecrated it ("Items with a desecrated modifier cannot be desecrated again", poe2wiki); Gone - the unit + 1 a Chaos Orb has just taken off (0 none),
    /// kept out of that orb's own draw and cleared by it.
    /// CLAUDE-CHOICE(bone-once-per-try): once a bone is used the item counts as desecrated for the rest of the try, even if a Chaos Orb or an Annulment
    /// may have taken that modifier off | IMPLIES: a case with two bones gets "cannot" on the second; the Omen of Light's way back is not counted.
    /// </summary>
    readonly record struct State(ulong Junk, ulong Lines, byte Suffix, byte OtherP, byte OtherS, byte Locked, byte Rarity, bool Bone = false, byte Gone = 0)
    {
        public int LineUnit(int i) => (int)(Lines >> (6 * i) & 63);
        public bool Has(int i) => LineUnit(i) != 0;
        public State With(int i, int unit) => this with { Lines = Lines & ~(63UL << (6 * i)) | (ulong)unit << (6 * i) };
    }

    sealed class Step
    {
        public required List<string> Uses { get; init; }
        public required List<CraftCurrency> Currencies { get; init; }
        public required List<CraftCurrency> Omens { get; init; }
        public List<int> Wants { get; } = [];
        public int Stage { get; init; }
        public int Adds { get; init; } = 1;
        public string NotKnown { get; init; } = "";
        public StepKind Kind { get; init; } = StepKind.Line;
        public int Times { get; set; } = 1;
        /// <summary>Round 138: the Omen of Catalysing Exaltation's - the modifiers with this tag are Times as likely when its Exalted Orb adds one.</summary>
        public (string Tag, double Times)? Boost { get; init; }
        public string Key => Kind switch { StepKind.Line => string.Join(" + ", Uses), StepKind.EveryTry => "every try: " + Uses[0], StepKind.Case => "case: " + Uses[0], _ => "" };
    }

    /// <summary>A step of one currency that no line names.</summary>
    static Step Loose(CraftCurrency c, int times, StepKind kind) => new() { Uses = [c.Name], Currencies = [c], Omens = [], Stage = Stage([c]), Kind = kind, Times = times };

    /// <summary>The rarities a currency can be used on: 1 Normal, 2 Magic, 3 Rare.</summary>
    static (int Least, int Most) UsedOn(CraftDoes does) => does switch
    {
        CraftDoes.ToMagic => (1, 1),
        CraftDoes.Alchemy => (1, 2),
        CraftDoes.AddToMagic or CraftDoes.MagicToRare or CraftDoes.Essence => (2, 2),
        CraftDoes.AddToRare or CraftDoes.Swap or CraftDoes.SwapForEssence or CraftDoes.Fracture or CraftDoes.Desecrate => (3, 3),
        CraftDoes.Remove => (2, 3),
        _ => (0, 3),
    };

    sealed class Run(Pool pool, List<Want> wants, int itemLevel)
    {
        public HashSet<string> Notes { get; } = [];
        /// <summary>Why ways of going on were lost (the currency could not be used), each with how much chance went there.</summary>
        public Dictionary<string, double> Lost { get; } = [];
        /// <summary>The last adding's average hit and whole weight per wanted modifier (for "1,000 of 31,400").</summary>
        public Dictionary<int, (double Hit, double All, double Times)> Weights { get; } = [];

        readonly Dictionary<(int Floor, int Open, string Boost), (double[][] Hit, double[] Other)> _tables = [];
        ulong _prefixUnits;

        public void Start() { for (var u = 0; u < pool.Units.Count; u++) if (pool.Units[u].Side == 0) _prefixUnits |= 1UL << u; }

        void Lose(string why, double chance) => Lost[why] = Lost.GetValueOrDefault(why) + chance;

        public bool Counts(GameEntry e) => itemLevel == 0 || e.Level <= itemLevel;

        /// <summary>Per unit: each wanted modifier's weight and the rest's, at a Minimum Modifier Level, with "open" the wanted modifiers not on the item;
        /// boost: the modifiers with its tag weigh Times as much (Omen of Catalysing Exaltation).</summary>
        (double[][] Hit, double[] Other) Table(int floor, int open, (string Tag, double Times)? boost = null)
        {
            var key = (floor, open, boost is { } bk ? bk.Tag + "*" + bk.Times.ToString("R", CultureInfo.InvariantCulture) : "");
            if (_tables.TryGetValue(key, out var had)) return had;
            var hit = new double[pool.Units.Count][];
            var rest = new double[pool.Units.Count];
            for (var u = 0; u < pool.Units.Count; u++)
            {
                hit[u] = new double[wants.Count];
                foreach (var type in pool.Units[u].Mods.Where(m => Counts(m.Entry)).GroupBy(m => m.Entry.Type))
                {
                    var can = type.Where(m => m.Entry.Level >= floor).ToList();
                    if (can.Count == 0) { var top = type.Max(m => m.Entry.Level); can = type.Where(m => m.Entry.Level == top).ToList(); }
                    foreach (var m in can)
                    {
                        double left = boost is { } b && m.Entry.ImplicitTags.Contains(b.Tag, StringComparer.Ordinal) ? m.Weight * b.Times : m.Weight;
                        for (var i = 0; i < wants.Count && left > 0; i++)
                        {
                            if ((open >> i & 1) == 0 || !wants[i].Share.TryGetValue(m.Entry, out var share)) continue;
                            hit[u][i] += left * share;
                            left -= left * share;
                        }
                        rest[u] += left;
                    }
                }
            }
            return _tables[key] = (hit, rest);
        }

        (int P, int S) Sides(State s)
        {
            int p = BitOperations.PopCount(s.Junk & _prefixUnits) + s.OtherP, x = BitOperations.PopCount(s.Junk & ~_prefixUnits) + s.OtherS;
            for (var i = 0; i < wants.Count; i++)
                if (s.LineUnit(i) is var u and not 0)
                    if (u == 63 ? (s.Suffix >> i & 1) == 1 : pool.Units[u - 1].Side == 1) x++; else p++;
            return (p, x);
        }

        ulong OnItem(State s)
        {
            var mask = s.Junk;
            for (var i = 0; i < wants.Count; i++) if (s.LineUnit(i) is var u and not 0 and not 63) mask |= 1UL << (u - 1);
            return mask;
        }

        static void Put(Dictionary<State, double> to, State s, double p) { if (p > 0) to[s] = to.GetValueOrDefault(s) + p; }

        static int Room(State s) => s.Rarity == 2 ? 1 : s.Rarity == 3 ? 3 : 0;

        /// <summary>One random modifier added: side 0 / 1 only that side, -1 either. must: without room the way is lost (else the item stays as it is).</summary>
        Dictionary<State, double> Add(Dictionary<State, double> from, int floor, int side, bool must, string name, (string Tag, double Times)? boost = null)
        {
            var to = new Dictionary<State, double>();
            foreach (var (s0, p) in from)
            {
                var s = s0 with { Gone = 0 };
                var (np, ns) = Sides(s);
                var room = Room(s);
                bool openP = np < room && side != 1, openS = ns < room && side != 0;
                var open = 0;
                for (var i = 0; i < wants.Count; i++) if (!s.Has(i)) open |= 1 << i;
                var (hit, rest) = Table(floor, open, boost);
                // Round 146, Dillon 12-31 22:40 UTC: "Sadly, the orb can't put back on the modifier. It just took off." - the kind a Chaos Orb has just
                // taken off is out of its draw, as the ones on the item are.
                var on = OnItem(s) | (s0.Gone > 0 ? 1UL << (s0.Gone - 1) : 0UL);
                double all = 0;
                for (var u = 0; u < pool.Units.Count; u++)
                    if ((on >> u & 1) == 0 && (pool.Units[u].Side == 1 ? openS : openP)) all += rest[u] + hit[u].Sum();
                if (all <= 0)
                {
                    if (!must) Put(to, s, p);
                    else Lose(openP || openS ? $"{name} has no modifier left to add" : side switch
                    {
                        0 => "there is no open prefix left for it",
                        1 => "there is no open suffix left for it",
                        _ => "the item is full by then",
                    }, p);
                    continue;
                }
                for (var i = 0; i < wants.Count; i++)
                {
                    if ((open >> i & 1) == 0) continue;
                    double mine = 0;
                    for (var u = 0; u < pool.Units.Count; u++)
                        if ((on >> u & 1) == 0 && (pool.Units[u].Side == 1 ? openS : openP)) mine += hit[u][i];
                    var (h, a, t) = Weights.GetValueOrDefault(i);
                    Weights[i] = (h + mine * p, a + all * p, t + p);
                }
                for (var u = 0; u < pool.Units.Count; u++)
                {
                    if ((on >> u & 1) == 1 || !(pool.Units[u].Side == 1 ? openS : openP)) continue;
                    if (rest[u] > 0) Put(to, s with { Junk = s.Junk | 1UL << u }, p * rest[u] / all);
                    for (var i = 0; i < wants.Count; i++)
                        if (hit[u][i] > 0) Put(to, s.With(i, u + 1), p * hit[u][i] / all);
                }
            }
            return to;
        }

        /// <summary>One modifier taken off at random: side 0 / 1 only that side, -1 either; unwanted: the one that goes is an unwanted one (Whittling);
        /// gone: the kind taken off is marked (State.Gone) for the Chaos Orb's own draw after it (a kind not known is not marked).</summary>
        Dictionary<State, double> Remove(Dictionary<State, double> from, Func<State, int> sideOf, bool unwanted, string name, bool gone = false)
        {
            var to = new Dictionary<State, double>();
            foreach (var (s0, p) in from)
            {
                var s = s0;
                var side = sideOf(s);
                bool P(int x) => side == -1 || side == x;
                var junk = new List<int>();
                for (var u = 0; u < pool.Units.Count; u++) if ((s.Junk >> u & 1) == 1 && P(pool.Units[u].Side)) junk.Add(u);
                int op = P(0) ? s.OtherP : 0, os = P(1) ? s.OtherS : 0;
                if (junk.Count + op + os == 0)
                {
                    // odds-removal-one-other: it is used to take something off, so one other modifier is on the item, where there is room for it.
                    var (np, ns) = Sides(s);
                    var room = Room(s);
                    var at = side >= 0 ? side : np < room && (np <= ns || ns >= room) ? 0 : 1;
                    if ((at == 0 ? np : ns) < room)
                    {
                        s = at == 0 ? s with { OtherP = (byte)(s.OtherP + 1) } : s with { OtherS = (byte)(s.OtherS + 1) };
                        if (at == 0) op = 1; else os = 1;
                        Notes.Add($"{name}: one other modifier is counted on the item, the one it is used to take off.");
                    }
                }
                var mine = new List<int>();
                if (!unwanted)
                    for (var i = 0; i < wants.Count; i++)
                        if (s.LineUnit(i) is var lu and not 0 && (s.Locked >> i & 1) == 0 && P(lu == 63 ? s.Suffix >> i & 1 : pool.Units[lu - 1].Side)) mine.Add(i);
                double n = junk.Count + op + os + mine.Count;
                if (n == 0) { Lose($"{name} has nothing to take off", p); continue; }
                foreach (var u in junk) Put(to, s with { Junk = s.Junk & ~(1UL << u), Gone = gone ? (byte)(u + 1) : (byte)0 }, p / n);
                if (op > 0) Put(to, s with { OtherP = (byte)(s.OtherP - 1) }, p * op / n);
                if (os > 0) Put(to, s with { OtherS = (byte)(s.OtherS - 1) }, p * os / n);
                foreach (var i in mine)
                    Put(to, s.With(i, 0) with { Suffix = (byte)(s.Suffix & ~(1 << i)), Gone = gone && s.LineUnit(i) is var lu and not 63 ? (byte)lu : (byte)0 }, p / n);
            }
            return to;
        }

        /// <summary>An essence's own modifier added (one of its modifiers for this class, each as likely as the other).</summary>
        Dictionary<State, double> AddEssence(Dictionary<State, double> from, string name, bool must)
        {
            var mine = pool.Essences.Where(x => x.Ref.Essence.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count > 1) Notes.Add($"{name} has {mine.Count} modifiers for {pool.Class.Name}: each is counted as likely as the others.");
            var to = new Dictionary<State, double>();
            foreach (var (s, p) in from)
            {
                var (np, ns) = Sides(s);
                var room = Room(s);
                var on = OnItem(s);
                var can = mine.Where(x => (on >> x.Unit & 1) == 0 && (pool.Units[x.Unit].Side == 1 ? ns : np) < room).ToList();
                if (can.Count == 0 && !must) { Put(to, s, p); continue; }
                if (can.Count == 0)
                {
                    Lose(mine.Any(x => (on >> x.Unit & 1) == 1) ? "the item already has a modifier of that kind" : $"there is no open {(mine.Count > 0 && pool.Units[mine[0].Unit].Side == 1 ? "suffix" : "prefix")} left for it", p);
                    continue;
                }
                foreach (var x in can)
                {
                    var left = p / can.Count;
                    for (var i = 0; i < wants.Count; i++)
                        if (!s.Has(i) && wants[i].Share.TryGetValue(x.Entry, out var share))
                        {
                            Put(to, s.With(i, x.Unit + 1), left * share);
                            left -= left * share;
                        }
                    Put(to, s with { Junk = s.Junk | 1UL << x.Unit }, left);
                }
            }
            return to;
        }

        readonly Dictionary<(int Floor, int Open, int Side, ulong On, string Lord), (double[] Pick, int[] Unit)?> _picks = [];

        int OpenOf(State s)
        {
            var open = 0;
            for (var i = 0; i < wants.Count; i++) if (!s.Has(i)) open |= 1 << i;
            return open;
        }

        /// <summary>The chance a bone's exclusive option is each wanted modifier (side t), or null when none can roll: its desecrated-domain modifiers at
        /// this item level, a Minimum Modifier Level kept as Table keeps it, only the lord's when an omen names one.</summary>
        double[]? Exclusive(int t, int floor, int open, string? lord)
        {
            var mine = pool.Desecrated.Where(x => (x.Entry.Gen == GameModBuilder.GenSuffix ? 1 : 0) == t && Counts(x.Entry)
                                                  && (lord is null || x.Entry.Name.Contains(lord, StringComparison.Ordinal) || x.Entry.Id.Contains(lord, StringComparison.Ordinal)))
                .GroupBy(x => x.Entry.Type)
                .SelectMany(g => g.Any(x => x.Entry.Level >= floor) ? g.Where(x => x.Entry.Level >= floor) : g.Where(x => x.Entry.Level == g.Max(y => y.Entry.Level)))
                .ToList();
            if (mine.Count == 0) return null;
            var e = new double[wants.Count];
            foreach (var x in mine)
            {
                // CLAUDE-CHOICE(bone-exclusive-even): every desecrated-domain modifier that can roll is as likely as the others - poe2wiki: "exclusive
                // modifiers appear to have uneven weights", and neither poe2db nor Craft of Exile publishes them (Craft of Exile writes 1 for all) |
                // IMPLIES: a wanted Ulaman line among 9 that can roll is offered 1 time in 9, though the game may favour some.
                var left = 1.0 / mine.Count;
                for (var i = 0; i < wants.Count && left > 0; i++)
                {
                    if ((open >> i & 1) == 0 || !wants[i].Share.TryGetValue(x.Entry, out var share)) continue;
                    e[i] += left * share;
                    left -= left * share;
                }
            }
            return e;
        }

        /// <summary>What the Well of Souls gives on side t (one bone's pick): Pick[i] the chance it is wanted modifier i, Pick[n] none is offered; Unit[i]
        /// the unit wanted modifier i is of (-1 when not one unit). Null when nothing can be offered there.</summary>
        (double[] Pick, int[] Unit)? Reveal(State s, int t, int floor, string? lord)
        {
            var open = OpenOf(s);
            var on = OnItem(s);
            var key = (floor, open, t, on, lord ?? "");
            if (_picks.TryGetValue(key, out var had)) return had;
            var (hit, rest) = Table(floor, open);
            var units = new List<(double Weight, double[] Hit)>();
            var unitOf = new int[wants.Count];
            Array.Fill(unitOf, -2);
            for (var u = 0; u < pool.Units.Count; u++)
            {
                if (pool.Units[u].Side != t || (on >> u & 1) == 1) continue;
                var w = rest[u] + hit[u].Sum();
                if (w <= 0) continue;
                units.Add((w, hit[u].Select(h => h / w).ToArray()));
                for (var i = 0; i < wants.Count; i++) if (hit[u][i] > 0) unitOf[i] = unitOf[i] == -2 ? u : -1;
            }
            var exclusive = Exclusive(t, floor, open, lord);
            if (units.Count == 0 && exclusive is null) return _picks[key] = null;
            // CLAUDE-CHOICE(bone-pick-two-and-one): poe2wiki's "At least one option is an exclusive desecrated modifier" (item level about 65 and up, one
            // existing for that type) is one of the three from the exclusive modifiers and two from the regular ones by poe2db's weights ("Regular
            // affixes appear to use their usual weights"); with no exclusive one that can roll, all three are regular | IMPLIES: a regular line on a
            // level 65+ item has two chances in the pick, not three.
            var pick = PickOfThree(units, exclusive is null ? 3 : 2, exclusive ?? new double[wants.Count]);
            for (var i = 0; i < wants.Count; i++) if (unitOf[i] == -2 || exclusive is { } x && x[i] > 0) unitOf[i] = -1;
            return _picks[key] = (pick, unitOf);
        }

        /// <summary>
        /// A bone (round 116): "Desecrates a Rare ..." - an Unrevealed modifier on one side, revealed at the Well of Souls as a pick of three, where the
        /// wanted one is taken when it is offered. side: an omen's (Necromancy), -1 either.
        /// CLAUDE-CHOICE(bone-side-even): with room on both sides each side is as likely (the game's files and the sites do not say how it picks) |
        /// IMPLIES: a wanted suffix on an item with room on both sides is offered half the time a Dextral Necromancy omen gives.
        /// CLAUDE-CHOICE(bone-full-takes-one): "if modifiers are full, a random modifier is also removed" (poe2wiki) - on a full item, or on the side an
        /// omen names when that side is full, a random modifier there goes first | IMPLIES: a bone on a full item can take off a line made before it,
        /// and that way is lost.
        /// CLAUDE-CHOICE(bone-lord-omen): an omen of a lord ("will guarantee a random Ulaman modifier") makes the pick's exclusive option that lord's, on a
        /// side where he has one; on a class that is not a weapon or jewellery it does nothing | IMPLIES: an Omen of the Sovereign makes a wanted
        /// Ulaman line likelier by the share the other two lords had.
        /// </summary>
        Dictionary<State, double> Desecrate(Dictionary<State, double> from, CraftCurrency c, int side, List<OmenDoes> omens, bool must)
        {
            var to = new Dictionary<State, double>();
            var echoes = omens.Contains(OmenDoes.Reroll);
            var lord = omens.Select(CraftCurrencies.LordOf).FirstOrDefault(x => x is not null);
            if (lord is not null && !CraftCurrencies.Weapons.Contains(pool.Class.Id) && !CraftCurrencies.Jewellery.Contains(pool.Class.Id))
            {
                Notes.Add($"The omen of {lord}'s modifier is for weapons and jewellery: on {pool.Class.Name} it changes nothing.");
                lord = null;
            }
            Notes.Add("Bones: the Well of Souls offers three modifiers of the side the Unrevealed one is on, and the wanted one is taken when offered. Regular ones are drawn"
                      + " by poe2db's weights; from item level 65 one of the three is a desecrated-only modifier (Ulaman's, Amanamu's, Kurgal's), each counted as likely"
                      + " as the others - no site publishes their weights. With room on both sides, each side is counted as likely.");
            foreach (var (s0, p0) in from)
            {
                if (s0.Bone)
                {
                    if (must) Lose("the item already has a desecrated modifier, and an item is desecrated once", p0); else Put(to, s0, p0);
                    continue;
                }
                var room = Room(s0);
                var (np, ns) = Sides(s0);
                var ways = new Dictionary<State, double> { [s0] = p0 };
                if (side switch { 0 => np >= room, 1 => ns >= room, _ => np >= room && ns >= room }) ways = Remove(ways, _ => side, false, c.Name);
                foreach (var (s, p) in ways)
                {
                    var (a, b) = Sides(s);
                    var sides = new List<int>();
                    if (side != 1 && a < room) sides.Add(0);
                    if (side != 0 && b < room) sides.Add(1);
                    if (lord is not null && sides.Where(t => Exclusive(t, c.Floor, OpenOf(s), lord) is not null).ToList() is { Count: > 0 } his) sides = his;
                    if (sides.Count == 0)
                    {
                        if (must) Lose(side switch { 0 => "there is no open prefix left for it", 1 => "there is no open suffix left for it", _ => "the item is full by then" }, p);
                        else Put(to, s, p);
                        continue;
                    }
                    foreach (var t in sides)
                    {
                        var q = p / sides.Count;
                        if (Reveal(s, t, c.Floor, lord) is not { } r)
                        {
                            if (must) Lose($"{c.Name} has no modifier left to give", q); else Put(to, s, q);
                            continue;
                        }
                        var none = r.Pick[wants.Count];
                        // Omen of Abyssal Echoes: "you can reroll the options once" - taken when the first three hold no wanted one.
                        var again = echoes ? 1 + none : 1;
                        for (var i = 0; i < wants.Count; i++)
                        {
                            if (r.Pick[i] <= 0) continue;
                            var made = s.With(i, r.Unit[i] >= 0 ? r.Unit[i] + 1 : 63) with { Bone = true };
                            if (r.Unit[i] < 0 && t == 1) made = made with { Suffix = (byte)(made.Suffix | 1 << i) };
                            Put(to, made, q * r.Pick[i] * again);
                        }
                        Put(to, (t == 1 ? s with { OtherS = (byte)(s.OtherS + 1) } : s with { OtherP = (byte)(s.OtherP + 1) }) with { Bone = true }, q * none * (echoes ? none : 1));
                    }
                }
            }
            return to;
        }

        /// <summary>Why this currency cannot be used on this item at all (its classes, its highest item level), or null.</summary>
        public string? NotOn(CraftCurrency c) =>
            c.Classes is { } on && !on.Contains(pool.Class.Id, StringComparer.OrdinalIgnoreCase) ? $"{c.Name} is not used on {pool.Class.Name}"
            : c.MaxLevel > 0 && itemLevel > c.MaxLevel ? $"{c.Name} is used on items of item level {c.MaxLevel} or below, and this one's is {itemLevel}"
            : null;

        static readonly string[] RarityWords = ["", "Normal", "Magic", "Rare"];

        Dictionary<State, double> Need(Dictionary<State, double> from, string name, byte becomes, Func<int, bool> can, string needs)
        {
            var to = new Dictionary<State, double>();
            foreach (var (s, p) in from)
                if (s.Rarity == 0 || can(s.Rarity)) Put(to, becomes > 0 ? s with { Rarity = becomes } : s, p);
                else Lose($"{name} needs a {needs} item, and it is {RarityWords[s.Rarity]} by then", p);
            return to;
        }

        /// <summary>
        /// A currency no line names, used "times" times: each adds its random modifier. An item it cannot be used on (its rarity, its level, no room) stays
        /// as it is; a way that loses a line made before it (an Alchemy) is lost.
        /// </summary>
        public Dictionary<State, double> Loose(Step step, Dictionary<State, double> dist, List<int> kept)
        {
            var c = step.Currencies[0];
            var (least, most) = UsedOn(c.Does);
            if (NotOn(c) is { } not)
            {
                if (dist.Count > 0) Notes.Add($"{not}: only its cost counts.");
                return dist;
            }
            for (var n = 0; n < step.Times; n++)
            {
                var stay = new Dictionary<State, double>();
                var go = new Dictionary<State, double>();
                var low = c.Floor > 0 && itemLevel > 0 && itemLevel < c.Floor && c.Does != CraftDoes.Desecrate;
                foreach (var (s, p) in dist) Put((s.Rarity == 0 || s.Rarity >= least && s.Rarity <= most) && !low ? go : stay, s, p);
                if (go.Count == 0)
                {
                    if (dist.Count > 0)
                        Notes.Add(low ? $"{c.Name} needs item level {c.Floor} or more: only its cost counts."
                            : $"{c.Name} cannot be used{(step.Times > 1 ? $" {step.Times} times" : "")}: the item is {RarityWords[dist.Keys.First().Rarity]} by then. Only its cost counts.");
                    return dist;
                }
                foreach (var (s, p) in Use(step, go, must: false))
                    if (kept.All(s.Has)) Put(stay, s, p); else Lose($"{c.Name} takes off a line made before it", p);
                dist = stay;
            }
            return dist;
        }

        /// <summary>One use of a step's currencies, in order, with its omens. must: without room for what it adds the way is lost (else the item stays as it is).</summary>
        public Dictionary<State, double> Use(Step step, Dictionary<State, double> dist, bool must = true)
        {
            foreach (var c in step.Currencies)
            {
                var omens = step.Omens.Where(o => o.For is { } f && f.Contains(c.Does)).Select(o => o.Omen).ToList();
                var side = omens.Contains(OmenDoes.Prefixes) ? 0 : omens.Contains(OmenDoes.Suffixes) ? 1 : -1;
                // A bone's Minimum Modifier Level only narrows its options (Table keeps one tier of each type): poe2wiki's Ancient Jawbone names no
                // lowest item level.
                if (c.Floor > 0 && itemLevel > 0 && itemLevel < c.Floor && c.Does != CraftDoes.Desecrate)
                {
                    foreach (var (_, p) in dist) Lose($"{c.Name} needs item level {c.Floor} or more", p);
                    return [];
                }
                if (NotOn(c) is { } not)
                {
                    foreach (var (_, p) in dist) Lose(not, p);
                    return [];
                }
                switch (c.Does)
                {
                    case CraftDoes.ToMagic:
                        dist = Add(Need(dist, c.Name, 2, r => r == 1, "Normal"), c.Floor, -1, must, c.Name);
                        break;
                    case CraftDoes.AddToMagic:
                        dist = Add(Need(dist, c.Name, 2, r => r == 2, "Magic"), c.Floor, -1, must, c.Name);
                        break;
                    case CraftDoes.MagicToRare:
                        dist = Add(Need(dist, c.Name, 3, r => r == 2, "Magic"), c.Floor, side, must, c.Name);
                        break;
                    case CraftDoes.Alchemy:
                    {
                        // "Upgrades a Normal or Magic item to a Rare item with 4 random modifiers" - and its current modifiers are not kept (the game's words).
                        var fresh = new Dictionary<State, double>();
                        foreach (var (_, p) in Need(dist, c.Name, 3, r => r is 1 or 2, "Normal or Magic")) Put(fresh, new State(0, 0, 0, 0, 0, 0, 3), p);
                        var most = omens.Contains(OmenDoes.MostPrefixes) ? 0 : omens.Contains(OmenDoes.MostSuffixes) ? 1 : -1;
                        for (var i = 0; i < 4; i++) fresh = Add(fresh, 0, most < 0 ? -1 : i < 3 ? most : 1 - most, true, c.Name);
                        dist = fresh;
                        break;
                    }
                    case CraftDoes.AddToRare:
                    {
                        // Round 138: "will consume all Catalyst Quality" - the first modifier it adds is the one made more likely, the quality being gone after.
                        // CLAUDE-CHOICE(catalyse-first-of-two): with Omen of Greater Exaltation too, only the first of the two is boosted | IMPLIES: if the
                        // game boosts both, the app's chance for the two-adding case is a little low.
                        var boost = omens.Contains(OmenDoes.Catalyse) ? step.Boost : null;
                        dist = Add(Need(dist, c.Name, 3, r => r == 3, "Rare"), c.Floor, side, must, c.Name, boost);
                        if (omens.Contains(OmenDoes.Two)) dist = Add(dist, c.Floor, side, false, c.Name);
                        break;
                    }
                    case CraftDoes.Swap:
                        if (omens.Contains(OmenDoes.Lowest)) Notes.Add("Omen of Whittling: the lowest level modifier is counted as an unwanted one.");
                        dist = Remove(Need(dist, c.Name, 3, r => r == 3, "Rare"), _ => side, omens.Contains(OmenDoes.Lowest), c.Name, gone: true);
                        dist = Add(dist, c.Floor, -1, true, c.Name);
                        break;
                    case CraftDoes.Remove:
                        dist = Remove(Need(dist, c.Name, 0, r => r is 2 or 3, "Magic or Rare"), _ => side, false, c.Name);
                        if (omens.Contains(OmenDoes.Two)) dist = Remove(dist, _ => side, false, c.Name);
                        break;
                    case CraftDoes.Essence:
                        dist = AddEssence(Need(dist, c.Name, 3, r => r == 2, "Magic"), c.Name, must);
                        break;
                    case CraftDoes.SwapForEssence:
                    {
                        // CLAUDE-CHOICE(odds-essence-makes-room): on a full side it takes the modifier off the side its own goes to (else it could not
                        // be added) | IMPLIES: a Perfect essence on an item with three suffixes never removes a prefix for a suffix.
                        var own = pool.Essences.Where(x => x.Ref.Essence.Equals(c.Name, StringComparison.OrdinalIgnoreCase)).Select(x => pool.Units[x.Unit].Side).Distinct().ToList();
                        dist = Need(dist, c.Name, 3, r => r == 3, "Rare");
                        dist = Remove(dist, s =>
                        {
                            if (side >= 0 || own.Count != 1) return side;
                            var (np, ns) = Sides(s);
                            return (own[0] == 1 ? ns : np) >= Room(s) ? own[0] : -1;
                        }, false, c.Name);
                        dist = AddEssence(dist, c.Name, true);
                        break;
                    }
                    case CraftDoes.Desecrate:
                        dist = Desecrate(Need(dist, c.Name, 3, r => r == 3, "Rare"), c, side, omens, must);
                        break;
                    case CraftDoes.Fracture:
                    {
                        var to = new Dictionary<State, double>();
                        foreach (var (s, p) in Need(dist, c.Name, 3, r => r == 3, "Rare"))
                        {
                            var (np, ns) = Sides(s);
                            if (np + ns < 4) { Lose($"{c.Name} needs 4 modifiers on the item, and {np + ns} are on it by then", p); continue; }
                            foreach (var i in step.Wants.Where(i => s.Has(i)))
                                Put(to, s with { Locked = (byte)(s.Locked | 1 << i) }, p / (np + ns));
                        }
                        dist = to;
                        break;
                    }
                }
            }
            return dist;
        }

        /// <summary>
        /// The step used up to "times" times, stopping when its lines are on the item; only the ways where they all are, and every line made before them
        /// ("kept": the base's and the earlier steps') still is, go on.
        /// </summary>
        public Dictionary<State, double> Make(Step step, Dictionary<State, double> dist, int times, List<int> kept)
        {
            var done = new Dictionary<State, double>();
            bool Has(State s) => step.Wants.All(s.Has) && kept.All(s.Has) && (!step.Currencies.Any(c => c.Does == CraftDoes.Fracture) || step.Wants.Any(i => (s.Locked >> i & 1) == 1));
            for (var n = 0; n < times; n++)
            {
                var go = new Dictionary<State, double>();
                foreach (var (s, p) in dist) if (Has(s)) Put(done, s, p); else Put(go, s, p);
                if (go.Count == 0) return done;
                dist = Use(step, go);
            }
            foreach (var (s, p) in dist) if (Has(s)) Put(done, s, p);
            return done;
        }
    }

    /// <summary>Why there can be no odds at all here, or null: no data read yet, a class or base the game's files do not name.</summary>
    static string? NoPool(CraftingBase b, CraftOutcome o, GameModCatalogue? mods, out Pool? pool, out string note)
    {
        pool = null;
        note = "";
        if (mods is null || !Ready) return "The game's modifiers are still being read.";
        if (ModWeights.Current is null) return "poe2db's weights are not read yet.";
        var baseName = o.BaseType.Length > 0 ? o.BaseType : o.ItemClass.Length == 0 || Same(o.ItemClass, b.ItemClass) ? b.BaseType : "";
        var cls = o.ItemClass.Length > 0 ? o.ItemClass : b.ItemClass;
        var named = baseName.Length > 0 ? mods.Base(baseName) : null;
        var c = named?.Class ?? (cls.Length > 0 ? mods.Class(cls) : null);
        if (c is null) return $"The modifier data does not cover {(cls.Length > 0 ? cls : baseName)}.";
        var from = b.BaseType.Length > 0 ? mods.Base(b.BaseType)?.Class : b.ItemClass.Length > 0 ? mods.Class(b.ItemClass) : null;
        if (from is not null && from.Id != c.Id) return $"This outcome is {c.Name}, the base is {from.Name}: no currency turns one into the other.";
        if (b.BaseType.Length > 0 && o.BaseType.Length > 0 && !Same(b.BaseType, o.BaseType)) return $"This outcome is on a {o.BaseType}, the base is a {b.BaseType}.";
        IReadOnlyList<string> tags;
        if (named is { } nb) tags = nb.Base.Tags;
        else
        {
            var kinds = mods.Kinds(c);
            if (kinds.Count == 0) return $"The modifier data has no base of {c.Name}.";
            // The odd base with no attribute (one pair of gloves, one shield) is not a kind of its own beside the others.
            if (kinds.Count > 1 && kinds.Any(k => k.Kind.Length > 0)) kinds = [.. kinds.Where(k => k.Kind.Length > 0)];
            if (BaseChoice.ParseAttributes(b.Attributes) is { } attr && kinds.Any(k => k.Kind.Length > 0))
            {
                var at = kinds.ToList().FindIndex(k => k.Kind == BaseChoice.TagOf(attr));
                if (at < 0) return $"The modifier data has no {BaseChoice.AttributeWords(attr)} base of {c.Name}.";
                tags = kinds[at].Tags;
            }
            else if (kinds.Count == 1) tags = kinds[0].Tags;
            else
            {
                // CLAUDE-CHOICE(odds-any-attribute): armour rolls other modifiers on each attribute type, so with none picked the odds are counted on the
                // first type (Str, Dex, Int, then the pairs) that can roll the most of the case's lines, and a note names it. It replaces
                // odds-any-armour-needs-base ("Pick a base type", no odds at all) - Dillon 12-16 07:21 UTC: "Why does everything say that its odds are not
                // known? We know the weighting of the mods and the eye level of the pools." | IMPLIES: a case on "any Gloves" shows Str gloves' odds
                // unless a line rolls on another type only.
                var order = BaseChoice.Groups.Select(BaseChoice.TagOf).ToList();
                var best = kinds.OrderBy(k => order.IndexOf(k.Kind) is var x and >= 0 ? x : 99)
                    .Select(k => (k.Tags, k.Kind, Rolls: Wants(o, MakePool(mods, c, k.Tags, "")).Count(w => w.Share.Count > 0))).MaxBy(k => k.Rolls);
                tags = best.Tags;
                var words = BaseChoice.Groups.FirstOrDefault(g => BaseChoice.TagOf(g) == best.Kind) is var g0 and not BaseAttributes.None ? BaseChoice.AttributeWords(g0) : best.Kind;
                note = $"No attribute is picked: counted on {words} {c.Name}. Each attribute rolls other modifiers; pick one on the base for its own odds.";
            }
        }
        pool = MakePool(mods, c, tags, baseName);
        return pool.Units.Count > MaxUnits ? $"{c.Name} have more kinds of modifier than the app counts." : null;
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    static int Stage(IReadOnlyList<CraftCurrency> list)
    {
        foreach (var c in list)
            switch (c.Does)
            {
                case CraftDoes.ToMagic: return 0;
                case CraftDoes.Alchemy: return 1;
                case CraftDoes.AddToMagic: return 2;
                case CraftDoes.MagicToRare or CraftDoes.Essence: return 3;
                case CraftDoes.AddToRare or CraftDoes.Swap or CraftDoes.SwapForEssence or CraftDoes.Desecrate: return 4;
            }
        return 5;
    }

    /// <summary>
    /// An outcome's odds and cost (the type's summary has how). baseEx: the base's own price, counted as the shared try counts it. mods: the catalogue
    /// (GameMods.Current when not given).
    /// </summary>
    public static CaseOdds Work(CraftingBase b, CraftOutcome o, double? baseEx, CurrencyRates rates, GameModCatalogue? mods = null)
    {
        var shared = AttemptCost.Work(b, baseEx, rates);
        var notes = new List<string>();
        if (NoPool(b, o, mods ?? GameMods.Current, out var pool, out var poolNote) is { } no || pool is null)
        {
            no = NoPool(b, o, mods ?? GameMods.Current, out _, out _) ?? "";
            var plain = o.Affixes.Select((a, i) => new LineOdds(i, 1, a.Uses is { Count: > 0 } ? LineSource.Made : LineSource.NotSaid, null, no, null)).ToList();
            var (own0, ownEx0, unpriced0, _, _) = Costs(b, o, [], rates);
            return new CaseOdds(null, null, plain, [], own0, ownEx0, shared.Ex + ownEx0, null, unpriced0, [no]);
        }

        // The item level the modifiers roll at: the higher of the base's and the outcome's least (both are on the item).
        var itemLevel = Math.Max(b.MinItemLevel, o.MinItemLevel);
        if (poolNote.Length > 0) notes.Add(poolNote);
        if (itemLevel == 0) notes.Add("No item level is set: every tier counts as able to roll.");
        var wants = Wants(o, pool);
        var run = new Run(pool, wants, itemLevel);
        run.Start();

        // The base's own lines, on the item from the start: the outcome's lines that are those, and the others as modifiers in the way.
        var start = new State(0, 0, 0, 0, 0, 0, b.Rarity switch { "normal" => 1, "magic" => 2, "rare" => 3, _ => 0 });
        var left = Wants(new CraftOutcome { Affixes = b.Affixes }, pool).Where(w => !Slotless(w.Specs[0])).ToList();
        for (var i = 0; i < wants.Count && i < 8; i++)
        {
            var w = wants[i];
            if (w.Uses.Count > 0 || Slotless(w.Specs[0])) continue;
            if (left.FirstOrDefault(x => Covers(x.Specs, w.Specs)) is not { } mine) continue;
            left.Remove(mine);
            w.OnBase = true;
            start = Place(start, i, mine, w.Side >= 0 ? w.Side : mine.Side);
        }
        if (!BaseTracker.IsOr(b))
            foreach (var x in left)
                if (UnitOf(x) is { } u) start = start with { Junk = start.Junk | 1UL << u };
                else if (x.Side == 1) start = start with { OtherS = (byte)(start.OtherS + 1) };
                else start = start with { OtherP = (byte)(start.OtherP + 1) };
        else if (left.Count > 0 && b.Affixes.Count > 1) notes.Add("The base asks for one of its lines (\"or\"): only the ones this outcome has are counted on it.");

        int? UnitOf(Want w)
        {
            // A bone's own modifiers are of no unit (an item holds one desecrated modifier): "kind not known".
            var units = w.Share.Keys.Where(e => e.Domain != GameModBuilder.DomainDesecrated)
                .Select(e => pool.Units.FindIndex(u => u.Mods.Any(m => m.Entry == e) || pool.Essences.Any(x => x.Entry == e && pool.Units[x.Unit] == u))).Distinct().ToList();
            return units is [var one] && one >= 0 ? one : null;
        }
        State Place(State s, int i, Want from, int side)
        {
            s = s.With(i, UnitOf(from) is { } u ? u + 1 : 63);
            return s.LineUnit(i) == 63 && side == 1 ? s with { Suffix = (byte)(s.Suffix | 1 << i) } : s;
        }

        // The steps: the lines naming the same currencies together, in the order the item needs them.
        var steps = new List<Step>();
        foreach (var (w, i) in wants.Select((w, i) => (w, i)).Take(8))
        {
            if (w.OnBase || w.Uses.Count == 0 || Slotless(w.Specs[0])) continue;
            var key = string.Join("|", w.Uses);
            if (steps.FirstOrDefault(s => string.Join("|", s.Uses) == key) is { } same) { same.Wants.Add(i); continue; }
            var all = w.Uses.Select(n => CraftCurrencies.Of(n, pool.Class)).ToList();
            var currencies = all.Where(c => c.Does is not (CraftDoes.Omen or CraftDoes.NoModifier)).ToList();
            var omens = all.Where(c => c.Does == CraftDoes.Omen).ToList();
            var why = all.FirstOrDefault(c => c.Does == CraftDoes.Unknown || c is { Does: CraftDoes.Omen, Omen: OmenDoes.NotKnown }) is { } bad ? $"{bad.Name}: {bad.Why}"
                : omens.FirstOrDefault(x => !currencies.Any(c => x.For!.Contains(c.Does))) is { } alone ? $"{alone.Name} changes {OmenOn(alone)}, which is not picked here"
                : !currencies.Any(c => c.Adds) ? (currencies.Count > 0 ? $"{currencies[0].Name} adds no modifier: pick the currency that makes this line too" : "No currency that adds a modifier is picked")
                : "";
            // Round 138: the Omen of Catalysing Exaltation reads the catalyst the line names (its quality's type) and the base's most quality.
            (string Tag, double Times)? boost = null;
            if (why.Length == 0 && omens.FirstOrDefault(x => x.Omen == OmenDoes.Catalyse) is { } catalysing)
            {
                var catalyst = w.Uses.Select(CraftCurrencies.CatalystOf).FirstOrDefault(x => x is not null);
                if (catalysing.Classes is { } on && !on.Contains(pool.Class.Id, StringComparer.OrdinalIgnoreCase))
                    why = $"{catalysing.Name}: catalyst quality is on rings and amulets, not {pool.Class.Name}";
                else if (catalyst is not { } cat) why = $"{catalysing.Name} needs the catalyst whose quality is on the item: pick one";
                else
                {
                    var quality = CraftCurrencies.MaxQuality(pool.BaseName);
                    var times = CraftCurrencies.CatalyseWeight(quality);
                    boost = (cat.Tag, times);
                    // CLAUDE-CHOICE(catalyse-catalyst-cost-one): the line's catalyst costs one a use | IMPLIES: filling the quality again after each use
                    // takes more on a high item level ring (how many is not in the game's files), so the cost a use is a little low.
                    notes.Add($"{catalysing.Name}: {cat.Name}'s {quality}% quality makes {cat.Words} modifiers {Times(times)} as likely on the modifier the " +
                              "Exalted Orb adds (poe2wiki: 5x at 20% quality, 7.5x at 40%; poe2db gives no number). One catalyst is counted a use: how many fill the quality again is not in the game's files.");
                }
            }
            var step = new Step
            {
                Uses = w.Uses, Currencies = currencies, Omens = omens, Stage = Stage(currencies), NotKnown = why, Boost = boost,
                Adds = currencies.Sum(c => c.Does switch { CraftDoes.Alchemy => 4, CraftDoes.AddToRare when omens.Any(x => x.Omen == OmenDoes.Two && x.For!.Contains(c.Does)) => 2, _ => c.Adds ? 1 : 0 }),
            };
            step.Wants.Add(i);
            steps.Add(step);
        }
        // What every try uses beyond what the lines need goes to the line that names exactly that currency: two Exalted Orbs on top are two chances.
        var need = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in steps)
        {
            s.Times = Math.Max(1, (int)Math.Ceiling(s.Wants.Count / (double)Math.Max(1, s.Adds)));
            foreach (var n in s.Uses) need[n] = need.GetValueOrDefault(n) + s.Times;
        }
        foreach (var a in b.Attempt.Where(a => a.Count > need.GetValueOrDefault(a.Name)))
            if (steps.FirstOrDefault(s => s.Uses.Count == 1 && Same(s.Uses[0], a.Name)) is { } at)
                at.Times += a.Count - need[a.Name];

        // The currencies no line names (odds-extra-steps): one that adds a modifier is a step; one that takes some off, or that the app has no odds for, is
        // a cost only (silent: the note).
        var silent = new List<string>();
        foreach (var (a, kind) in b.Attempt.Where(a => !need.ContainsKey(a.Name)).Select(a => (a, StepKind.EveryTry)).Concat((o.Extra ?? []).Select(a => (a, StepKind.Case))))
        {
            if (a.Count <= 0 || a.Name.Length == 0) continue;
            var c = CraftCurrencies.Of(a.Name, pool.Class);
            if (c.Does is CraftDoes.ToMagic or CraftDoes.Alchemy or CraftDoes.AddToMagic or CraftDoes.MagicToRare or CraftDoes.AddToRare or CraftDoes.Essence or CraftDoes.Desecrate) steps.Add(Loose(c, a.Count, kind));
            else if (c.Does is not (CraftDoes.NoModifier or CraftDoes.Omen)) silent.Add(c.Name);
        }
        steps = InOrder([.. steps.Select((s, i) => (s, i)).OrderBy(x => x.s.Stage).ThenBy(x => x.s.Kind == StepKind.Line ? 0 : 1).ThenBy(x => x.i).Select(x => x.s)], o.Order);
        steps = WithUpgrades(steps, start.Rarity, o, pool.Class, notes);

        var dist = new Dictionary<State, double> { [start] = 1 };
        var chances = new double?[wants.Count];
        var whys = new string[wants.Count];
        var pools = new (double, double)?[wants.Count];
        var found = new List<StepOdds>();
        double reach = 1, known = 1;
        var anyUnknown = false;
        // The lines a step must leave on the item: the base's own and every one made before it (a Chaos Orb or an Annulment can take one off again).
        var kept = Enumerable.Range(0, wants.Count).Where(i => start.Has(i)).ToList();
        var lastLine = steps.FindLastIndex(s => s.Kind == StepKind.Line);
        for (var k = 0; k < steps.Count; k++)
        {
            var step = steps[k];
            if (step.Kind != StepKind.Line)
            {
                found.Add(new StepOdds(step.Uses, [], step.Times, 1, reach, step.Kind, step.Key));
                // After the last line nothing it adds changes the case's lines: it is there, and paid for.
                if (k > lastLine && step.Currencies[0].Does != CraftDoes.Alchemy) continue;
                var had = dist.Values.Sum();
                var then = run.Loose(step, dist, kept);
                var stays = had > 0 ? Math.Min(then.Values.Sum() / had, 1) : 0;
                if (stays < 1 - 1e-9)
                {
                    found[^1] = found[^1] with { Chance = stays };
                    reach *= stays;
                    known *= stays;
                    if (run.Lost.Count > 0) notes.Add(Capital(run.Lost.MaxBy(x => x.Value).Key) + ".");
                }
                run.Lost.Clear();
                run.Weights.Clear();
                if (then.Count > 0) dist = then;
                continue;
            }
            var one = step.NotKnown.Length > 0 ? null : Once(step, dist);
            foreach (var i in step.Wants)
            {
                whys[i] = step.NotKnown;
                if (one is null) continue;
                var w = wants[i];
                // The chance of making it, so over the ways that do not have it by luck already (a random modifier of a step before).
                var (made, from) = (one, dist);
                if (dist.Keys.Any(s => s.Has(i)) && dist.Where(x => !x.Key.Has(i)).ToDictionary(x => x.Key, x => x.Value) is { Count: > 0 } without) (made, from) = (run.Use(step, without), without);
                var p = made.Where(x => x.Key.Has(i) && kept.All(x.Key.Has)).Sum(x => x.Value) / Math.Max(from.Values.Sum(), 1e-300);
                if (run.Weights.TryGetValue(i, out var ww) && ww.Times > 0 && step.Adds == 1 && step.Currencies is [{ Does: CraftDoes.ToMagic or CraftDoes.AddToMagic or CraftDoes.MagicToRare or CraftDoes.AddToRare }])
                    pools[i] = (ww.Hit / ww.Times, ww.All / ww.Times);
                if (p <= 0 && NoHit(w, step, run, pool, itemLevel) is var (why, unknown)) { whys[i] = why; chances[i] = unknown ? null : 0; }
                else chances[i] = Math.Min(p, 1);
            }
            run.Lost.Clear();
            run.Weights.Clear();
            var isKnown = step.Wants.All(i => chances[i] is not null);
            double? chance = null;
            if (isKnown)
            {
                var before = dist.Values.Sum();
                var after = before > 0 ? run.Make(step, dist, step.Times, kept) : [];
                // A line its currency cannot make is not made by luck either: the step is as it reads, "cannot".
                chance = before > 0 && step.Wants.All(i => chances[i] > 0) ? Math.Min(after.Values.Sum() / before, 1) : 0;
                found.Add(new StepOdds(step.Uses, step.Wants, step.Times, chance, reach, step.Kind, step.Key));
                reach *= chance.Value;
                known *= chance.Value;
                // Every line can be made alone but not all of them together (two of one kind, no room for both).
                if (chance == 0)
                    foreach (var i in step.Wants.Where(i => chances[i] > 0))
                        whys[i] = run.Lost.Count > 0 ? Capital(run.Lost.MaxBy(x => x.Value).Key) : "An item holds only one modifier of this kind";
                if (after.Count > 0 && chance > 0) { dist = after; kept.AddRange(step.Wants); continue; }
            }
            else
            {
                anyUnknown = true;
                found.Add(new StepOdds(step.Uses, step.Wants, step.Times, null, reach, step.Kind, step.Key));
            }
            // Its odds are not known, or it cannot be made: the steps after it are worked out as if its lines were on the item.
            var next = new Dictionary<State, double>();
            foreach (var (s0, p) in dist)
            {
                var s = s0;
                foreach (var i in step.Wants) s = Place(s, i, wants[i], wants[i].Side);
                if (step.Stage is 3 or 4 || step.Stage == 5 && s.Rarity == 0) s = s with { Rarity = 3 };
                next[s] = next.GetValueOrDefault(s) + p;
            }
            dist = next;
            kept.AddRange(step.Wants);
            run.Lost.Clear();
        }

        var lines = new List<LineOdds>();
        var missing = 0;
        for (var i = 0; i < wants.Count; i++)
        {
            var w = wants[i];
            if (w.OnBase) { lines.Add(new(w.Index, w.Specs.Count, LineSource.OnBase, 1, "", null)); continue; }
            if (w.Specs[0].Generation == "augment") { lines.Add(new(w.Index, w.Specs.Count, w.Uses.Count > 0 ? LineSource.Made : LineSource.OnBase, 1, "", null)); continue; }
            if (w.Uses.Count == 0 || i >= 8)
            {
                missing++;
                lines.Add(new(w.Index, w.Specs.Count, LineSource.NotSaid, null, "No currency picked yet", null));
                continue;
            }
            if (w.Specs[0].Generation == "corrupted")
            {
                anyUnknown = true;
                lines.Add(new(w.Index, w.Specs.Count, LineSource.Made, null, "A corruption's odds are not in the game's files", null));
                continue;
            }
            lines.Add(new(w.Index, w.Specs.Count, LineSource.Made, chances[i], whys[i] ?? "", pools[i]));
        }
        var prefixes = wants.Count(w => w.Side == 0 && !Slotless(w.Specs[0]));
        var suffixes = wants.Count(w => w.Side == 1 && !Slotless(w.Specs[0]));
        if (prefixes > 3 || suffixes > 3) notes.Add($"An item holds 3 prefixes and 3 suffixes; this outcome asks {prefixes} and {suffixes}.");

        double? total = missing > 0 || anyUnknown ? null : prefixes > 3 || suffixes > 3 ? 0 : known;
        notes.AddRange(run.Notes);
        if (silent.Count > 0) notes.Add($"No line names {string.Join(", ", silent)}: what {(silent.Count == 1 ? "it does" : "they do")} to the item is not in the odds, only the cost.");
        if (pool.Borrowed.Count > 0)
        {
            var kinds = pool.Borrowed.Select(e => e.Type).Distinct().Count();
            notes.Add($"poe2db has not estimated {pool.Class.Name} yet: {kinds} {(kinds == 1 ? "kind of modifier uses" : "kinds of modifier use")} the same modifier's poe2db estimate on the nearest kind of item (the Compendium shows them as ≈).");
        }
        if (pool.NoWeight.Count > 0)
            notes.Add($"poe2db has no estimate for {Names(pool.NoWeight)}: left out, so the chances are a little high.");
        var (own, ownEx, unpriced, perStep, atTheEnd) = Costs(b, o, steps, rates);
        double? expected = null;
        if (total is > 0 and { } chanceOfAll)
        {
            var perTry = shared.Ex;
            for (var i = 0; i < found.Count; i++) perTry += perStep[i] * found[i].Reach;
            expected = perTry / chanceOfAll + atTheEnd;
        }
        return new CaseOdds(total, known, lines, found, own, ownEx, shared.Ex + ownEx, expected, unpriced, notes);

        Dictionary<State, double>? Once(Step step, Dictionary<State, double> from)
        {
            run.Lost.Clear();
            run.Weights.Clear();
            return run.Use(step, from);
        }
    }

    /// <summary>The steps in his order (CraftOutcome.Order, by Key): the ones it names as he put them, each other one before the first that needs a later
    /// item than it does (Stage), else last.</summary>
    static List<Step> InOrder(List<Step> steps, List<string>? order)
    {
        if (order is not { Count: > 0 }) return steps;
        var list = order.Select(k => steps.FirstOrDefault(s => Same(s.Key, k))).OfType<Step>().Distinct().ToList();
        foreach (var s in steps.Where(s => !list.Contains(s)).ToList())
            list.Insert(list.FindIndex(x => x.Stage > s.Stage) is var at and >= 0 ? at : list.Count, s);
        return list;
    }

    /// <summary>The steps with the orb that is missing before one that needs a Magic or Rare item (odds-missing-upgrade), and a note when the item does not
    /// end as the case asks.</summary>
    static List<Step> WithUpgrades(List<Step> steps, byte rarity, CraftOutcome o, GameClass itemClass, List<string> notes)
    {
        var list = new List<Step>();
        int r = rarity;
        void Before(string orb, Step step, string needs)
        {
            list.Add(Loose(CraftCurrencies.Of(orb, itemClass), 1, StepKind.Added));
            notes.Add($"{orb} added before {step.Currencies[0].Name}: the item has to be {needs} by then. Add the one you use to change it.");
        }
        foreach (var s in steps)
        {
            if (s.Kind == StepKind.Line && s.NotKnown.Length == 0 && s.Currencies.Count > 0 && r > 0 && UsedOn(s.Currencies[0].Does).Least is var least && r < least)
            {
                if (r == 1) { Before("Orb of Transmutation", s, least == 2 ? "Magic" : "Rare"); r = 2; }
                if (r == 2 && least == 3) { Before("Regal Orb", s, "Rare"); r = 3; }
            }
            list.Add(s);
            foreach (var c in s.Currencies)
                if (r == 0 || UsedOn(c.Does) is var on && r >= on.Least && r <= on.Most)
                    r = c.Does switch { CraftDoes.ToMagic => 2, CraftDoes.MagicToRare or CraftDoes.Alchemy or CraftDoes.Essence or CraftDoes.AddToRare or CraftDoes.Swap or CraftDoes.SwapForEssence => 3, _ => r };
            if (s.Kind == StepKind.Line && s.NotKnown.Length > 0 && s.Stage is 3 or 4) r = 3;
        }
        if (r == 2 && o.Rarity == "rare" && list.Count > 0) notes.Add("The item is still Magic after the last step, and this case asks for a Rare one: add the orb that makes it Rare.");
        if (r == 3 && o.Rarity == "magic") notes.Add("The item is Rare after the last step, and this case asks for a Magic one.");
        return list;
    }

    /// <summary>Why a line's chance came out 0, in words, and whether it is really "not known" (poe2db has no weight for it).</summary>
    static (string Why, bool Unknown) NoHit(Want w, Step step, Run run, Pool pool, int itemLevel)
    {
        if (run.Lost.Count > 0) return (Capital(run.Lost.MaxBy(x => x.Value).Key), false);
        var maker = step.Currencies.Last(c => c.Adds);
        if (maker.Does is CraftDoes.Essence or CraftDoes.SwapForEssence)
        {
            var gives = pool.Essences.Where(x => x.Ref.Essence.Equals(maker.Name, StringComparison.OrdinalIgnoreCase)).Select(x => string.Join(" / ", x.Entry.Lines.Select(l => l.Text))).Distinct();
            return ($"{maker.Name} gives {string.Join(" or ", gives)}, not this line", false);
        }
        if (w.Specs[0].Pseudo is not null && ItemPricer.TotalParts(w.Specs[0].Pseudo!) is null) return ("The app cannot add this total up from single modifiers", true);
        var mods = pool.Units.SelectMany(u => u.Mods).Where(m => w.Share.ContainsKey(m.Entry)).ToList();
        var bone = pool.Desecrated.Where(x => w.Share.ContainsKey(x.Entry)).Select(x => x.Entry).ToList();
        if (maker.Does == CraftDoes.Desecrate)
        {
            var any = mods.Select(m => m.Entry).Concat(bone).ToList();
            if (any.Count == 0) return ($"{maker.Name} cannot give this line to {pool.Class.Name}", false);
            if (itemLevel > 0 && any.All(e => e.Level > itemLevel)) return ($"This needs item level {any.Min(e => e.Level)}; the item's is {itemLevel}", false);
            if (bone.Count == 0 && mods.All(m => m.Weight == 0)) return ("poe2db has no estimate for this modifier", true);
            return (w.Side switch { 0 => "There is no open prefix left for it", 1 => "There is no open suffix left for it", _ => "There is no room left for it" }, false);
        }
        if (mods.Count == 0 && bone.Count > 0) return ("Only a bone gives this line: it is a desecrated modifier", false);
        if (mods.Count == 0) return (w.Specs[0].Pseudo is not null ? "No single modifier reaches this total" : $"Orbs cannot add this line to {pool.Class.Name}", false);
        if (itemLevel > 0 && mods.All(m => m.Entry.Level > itemLevel)) return ($"This tier needs item level {mods.Min(m => m.Entry.Level)}; the item's is {itemLevel}", false);
        if (mods.All(m => m.Weight == 0)) return ("poe2db has no estimate for this modifier", true);
        return (w.Side switch { 0 => "There is no open prefix left for it", 1 => "There is no open suffix left for it", _ => "There is no room left for it" }, false);
    }

    /// <summary>
    /// The Well of Souls' pick (round 116), worked out exactly: "draws" options drawn by weight from the units, never one unit twice, and one exclusive
    /// option beside them (exclusive[i]: the chance it is wanted modifier i; all 0 for none). units[u].Hit[i]: the chance unit u's option is wanted
    /// modifier i (its tiers' share of its weight). The pick takes the first wanted modifier offered (the lowest i). Returns n + 1 chances: [i] the pick
    /// is wanted modifier i, [n] no wanted one is offered. At most 64 units.
    /// </summary>
    public static double[] PickOfThree(IReadOnlyList<(double Weight, double[] Hit)> units, int draws, double[] exclusive)
    {
        var n = exclusive.Length;
        if (units.Count > 64) throw new ArgumentException("at most 64 units", nameof(units));
        // c[u][i]: unit u's option is a wanted modifier before i. f[i]: no option is a wanted modifier before i.
        var c = new double[units.Count][];
        for (var u = 0; u < units.Count; u++)
        {
            c[u] = new double[n + 1];
            for (var i = 0; i < n; i++) c[u][i + 1] = c[u][i] + (i < units[u].Hit.Length ? units[u].Hit[i] : 0);
        }
        var f = new double[n + 1];
        var buf = new double[draws + 1][];
        for (var d = 0; d <= draws; d++) buf[d] = new double[n + 1];
        Array.Fill(buf[0], 1.0);
        void Go(int d, double rest, ulong used, double p)
        {
            var any = false;
            if (d < draws)
                for (var u = 0; u < units.Count; u++)
                {
                    if ((used >> u & 1) == 1 || units[u].Weight <= 0) continue;
                    any = true;
                    for (var i = 0; i <= n; i++) buf[d + 1][i] = buf[d][i] * (1 - c[u][i]);
                    Go(d + 1, rest - units[u].Weight, used | 1UL << u, p * units[u].Weight / rest);
                }
            if (!any) for (var i = 0; i <= n; i++) f[i] += p * buf[d][i];
        }
        Go(0, units.Sum(x => Math.Max(x.Weight, 0)), 0, 1);
        var before = 0.0;
        for (var i = 0; i <= n; i++)
        {
            f[i] *= 1 - before;
            if (i < n) before += exclusive[i];
        }
        var pick = new double[n + 1];
        for (var i = 0; i < n; i++) pick[i] = Math.Max(f[i] - f[i + 1], 0);
        pick[n] = f[n];
        return pick;
    }

    /// <summary>A base's line is the outcome's line: the same text(s), at least as good as the outcome asks.</summary>
    static bool Covers(List<AffixSpec> have, List<AffixSpec> want) =>
        have.Count == want.Count && have.Zip(want).All(x => StatIndex.Normalize(x.First.Text) == StatIndex.Normalize(x.Second.Text)
                                                            && (x.First.UpToTier ?? 99) <= (x.Second.UpToTier ?? 99)
                                                            && (x.Second.Min is not { } least || x.First.Min is { } has && has >= least));

    /// <summary>What the case uses on top of every try: what its steps use beyond the shared list, and its Extra. PerStep: each step's own part; AtTheEnd:
    /// the Extra that is no step (a Divine Orb ...), paid once on the item that hit.</summary>
    static (List<AttemptLine> Own, double Ex, List<string> Unpriced, double[] PerStep, double AtTheEnd) Costs(CraftingBase b, CraftOutcome o, List<Step> steps, CurrencyRates rates)
    {
        var have = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in b.Attempt) have[a.Name] = have.GetValueOrDefault(a.Name) + a.Count;
        var own = new List<(string Name, int Count)>();
        double Own(string name, int n)
        {
            var at = own.FindIndex(x => Same(x.Name, name));
            if (at >= 0) own[at] = (own[at].Name, own[at].Count + n); else own.Add((name, n));
            return n * (AttemptCost.EachEx(rates, name) ?? 0);
        }
        // With no odds worked out (steps empty) each line's own list still costs: one use per line naming it.
        var uses = steps.Count > 0 ? [.. steps.Select(s => (s.Uses, s.Times, s.Kind))]
            : o.Affixes.Where(a => a.Uses is { Count: > 0 }).GroupBy(a => string.Join("|", a.Uses!)).Select(g => (Uses: g.First().Uses!, Times: g.Count(), Kind: StepKind.Line)).ToList();
        var per = new double[uses.Count];
        for (var i = 0; i < uses.Count; i++)
            foreach (var n in uses[i].Uses)
            {
                if (uses[i].Kind == StepKind.EveryTry) continue; // in what every try costs already
                var want = uses[i].Times;
                var taken = uses[i].Kind == StepKind.Line ? Math.Min(have.GetValueOrDefault(n), want) : 0;
                if (taken > 0) have[n] -= taken;
                if (want - taken is > 0 and var more) per[i] += Own(n, more);
            }
        double end = 0;
        foreach (var x in o.Extra ?? [])
            if (x.Count > 0 && x.Name.Length > 0 && !steps.Any(s => s.Kind == StepKind.Case && Same(s.Uses[0], x.Name))) end += Own(x.Name, x.Count);
        var lines = own.Select(x => new AttemptLine(x.Name, x.Count, AttemptCost.EachEx(rates, x.Name))).ToList();
        return (lines, lines.Sum(l => l.TotalEx ?? 0), lines.Where(l => l.EachEx is null).Select(l => l.Name).ToList(), per, end);
    }

    static string OmenOn(CraftCurrency omen) => omen.For!.FirstOrDefault() switch
    {
        CraftDoes.AddToRare => "an Exalted Orb",
        CraftDoes.MagicToRare => "a Regal Orb",
        CraftDoes.Swap => "a Chaos Orb",
        CraftDoes.Remove => "an Orb of Annulment",
        CraftDoes.Alchemy => "an Orb of Alchemy",
        CraftDoes.Desecrate => "a bone",
        _ => "an Alloy, Perfect or Corrupted Essence",
    };

    static string Names(IEnumerable<GameEntry> entries)
    {
        var names = entries.Select(e => string.Join(" / ", e.Lines.Select(l => l.TradeText.Replace("#% increased ", "").Replace("#% ", "").Replace("# ", "").Replace("#", "")))).Distinct().ToList();
        return string.Join(", ", names.Take(4)) + (names.Count > 4 ? $" and {names.Count - 4} more" : "");
    }

    static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    // ------------------------------------------------------------------ for the pages

    /// <summary>A currency a line could name: the chance one use of it makes the line (null = not known), one's price, and why not when it cannot.</summary>
    public sealed record Maker(string Name, double? Chance, double? EachEx, string Why);

    /// <summary>"5x", "8.1x".</summary>
    static string Times(double x) => x.ToString("0.#", CultureInfo.InvariantCulture) + "x";

    /// <summary>
    /// Round 138: the ring and amulet catalysts whose quality makes this line's modifiers more likely with the Omen of Catalysing Exaltation (its modifiers
    /// carry the catalyst's tag), in CraftCurrencies.Catalysts' order; empty on another class, or when no catalyst's tag is on the line's modifiers.
    /// CLAUDE-CHOICE(catalyse-only-matching): only these are offered for the line | IMPLIES: a catalyst that would make other modifiers more likely (and this
    /// line less) is never offered; typed in the pop-up's search it still counts.
    /// </summary>
    public static List<string> CatalystsFor(CraftingBase b, CraftOutcome o, int line, GameModCatalogue? mods = null)
    {
        if (line < 0 || line >= o.Affixes.Count || NoPool(b, o, mods ?? GameMods.Current, out var pool, out _) is not null || pool is null) return [];
        if (CraftCurrencies.Of("Omen of Catalysing Exaltation").Classes is { } on && !on.Contains(pool.Class.Id, StringComparer.OrdinalIgnoreCase)) return [];
        var want = Wants(o, pool).FirstOrDefault(w => w.Index <= line && line < w.Index + w.Specs.Count);
        if (want is null) return [];
        var tags = want.Share.Keys.SelectMany(e => e.ImplicitTags).ToHashSet(StringComparer.Ordinal);
        return [.. CraftCurrencies.Catalysts.Where(c => tags.Contains(c.Tag)).Select(c => c.Name)];
    }

    /// <summary>
    /// Every currency that can make this line of the outcome, each with its chance as the outcome stands: the essences that give it for certain first,
    /// then the orbs, the best chance first. line: its place in CraftOutcome.Affixes.
    /// </summary>
    public static List<Maker> MakersOf(CraftingBase b, CraftOutcome o, int line, CurrencyRates rates, GameModCatalogue? mods = null)
    {
        if (line < 0 || line >= o.Affixes.Count || NoPool(b, o, mods ?? GameMods.Current, out var pool, out _) is not null || pool is null) return [];
        var want = Wants(o, pool).FirstOrDefault(w => w.Index <= line && line < w.Index + w.Specs.Count);
        if (want is null) return [];
        // Round 116: the bones used on the class are makers too (Gnawed, Preserved, Ancient).
        var names = pool.Essences.Where(x => want.Share.ContainsKey(x.Entry)).Select(x => x.Ref.Essence).Distinct().Concat(CraftCurrencies.Makers)
            .Concat(pool.Class.Desecrated ? CraftCurrencies.BonesFor(pool.Class.Id) : Enumerable.Empty<string>());
        var list = new List<Maker>();
        foreach (var name in names)
        {
            var probe = new CraftOutcome { Case = o.Case, BaseType = o.BaseType, ItemClass = o.ItemClass, Rarity = o.Rarity, MinItemLevel = o.MinItemLevel, Extra = o.Extra, Order = o.Order };
            for (var i = 0; i < o.Affixes.Count; i++)
            {
                var a = o.Affixes[i];
                var mine = i >= want.Index && i < want.Index + want.Specs.Count;
                probe.Affixes.Add(new AffixSpec
                {
                    Text = a.Text, UpToTier = a.UpToTier, Min = a.Min, PureOnly = a.PureOnly, Pseudo = a.Pseudo, Times = a.Times, Generation = a.Generation, StatId = a.StatId,
                    Uses = mine ? i == want.Index ? [name] : null : a.Uses,
                });
            }
            var odds = Work(b, probe, null, rates, mods).Lines.FirstOrDefault(l => l.Index == want.Index);
            if (odds is null) continue;
            list.Add(new Maker(name, odds.Chance, AttemptCost.EachEx(rates, name), odds.Why));
        }
        return [.. list.OrderByDescending(m => m.Chance ?? -1)];
    }

    /// <summary>A chance as the page writes it: "certain", "23%", "3.4%", "0.42%", "0.031%"; "not known" for none.</summary>
    public static string Percent(double? chance)
    {
        if (chance is not { } c) return "not known";
        if (c >= 0.9995) return "certain";
        var p = c * 100;
        if (p <= 0) return "0%";
        var digits = p >= 10 ? 0 : p >= 1 ? 1 : Math.Min(6, 1 - (int)Math.Floor(Math.Log10(p)));
        return Math.Round(p, digits).ToString("0." + new string('#', digits), CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>"1 in 32" (whole from 10 up, one decimal below).</summary>
    public static string OneIn(double tries) =>
        "1 in " + (tries >= 10 ? Math.Round(tries).ToString("#,0", CultureInfo.InvariantCulture) : Math.Round(tries, 1).ToString("0.#", CultureInfo.InvariantCulture));
}
