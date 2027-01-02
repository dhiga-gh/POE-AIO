using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>An item's price. Kind: "currency" (the exchange's rate), "waystone" (a Waystone's baseline: WaystonePricer), "tablet" (a full tablet by its lines: TabletPricer),
/// "not-full" (a tablet with uses spent: never priced), "unique" (the same unique's listings), "similar" (listings of the same kind
/// with what makes this one worth something), "skipped" (nothing notable on it), "error". Detail says what was compared. The rest is filled in
/// for a price found by a trade search.</summary>
public sealed record PriceResult(string Kind, double? Ex, int Listed, string Detail)
{
    /// <summary>The stat keys of the lines its search used, after any step-down - the price check's ticks (Dillon 12-06 01:18: "you do want to
    /// check the boxes that are actually being used here").</summary>
    public IReadOnlyList<string> Used { get; init; } = [];
    /// <summary>The stat keys of the lines the step-down left out (none listed with every line).</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];
    /// <summary>True when its search kept to the item's base, false for any base of its class; null when no such search was made (a unique is
    /// always its own base). Dillon 12-06 01:24: "if you want to search for specifically this base, or if you want to search for any base".</summary>
    public bool? MatchBase { get; init; }
    /// <summary>The league and the trade site's id of the search that gave the price, for its "Open search" button (Dillon 12-06 01:18: "a button
    /// for open and search sort of thing"); "" when there was none.</summary>
    public string League { get; init; } = "";
    public string SearchId { get; init; } = "";
    /// <summary>The listings that search fetched (its own and his account's left out) - the price check's listings column, no extra request.</summary>
    public IReadOnlyList<Listing> Listings { get; init; } = [];
    /// <summary>What the listings are measured on against the item (his T6 (a)): the lines its search compared, and its damage or defences.</summary>
    public IReadOnlyList<Measure> Measures { get; init; } = [];
    /// <summary>Every search the price made, the step-down's included, for the record of the check.</summary>
    public IReadOnlyList<SearchLog> Searches { get; init; } = [];

    // ---- The two prices (round 58, TwoPrices). Dillon 12-16 15:26 UTC: "it should be averaged across the about as good. Like maybe we even just need to
    // list like two things here of like an undercut, a accurate price, and then if you just did those two, that'd be good." Ex is the accurate price. ----

    /// <summary>The undercut price, in exalts: a little under the cheapest listing as good as the item or better; null when none of those is listed.</summary>
    public double? Undercut { get; init; }
    /// <summary>What the undercut price goes under ("the cheapest as good, 45 div"), or why there is none; "" for a price no search gave.</summary>
    public string UndercutOf { get; init; } = "";
    /// <summary>The price is only the least it is worth: none, or too few, alike are listed (a tablet; round 64).</summary>
    public bool AtLeast { get; init; }
    /// <summary>How many priced listings about as good as the item the accurate price is the middle of; 0 when none was found (Detail then says what it is from).</summary>
    public int AsGood { get; init; }
    /// <summary>The listings the search's comparison left out ("its own listing, 2 of yours") and what it compared, for Detail's words (TwoPrices.Put).</summary>
    internal string Left { get; init; } = "";
    internal string Compared { get; init; } = "";
}

/// <summary>One trade search, as the record of a price check keeps it: the query sent, the site's id for it, how many it listed and how many were
/// fetched; Cached when the same query was already made in this refresh (nothing sent); Error when the site refused it.</summary>
public sealed record SearchLog(string League, string Id, JsonObject Query, int Total, int Fetched, bool Cached = false, string Error = "")
{
    public string Link => Id.Length == 0 ? "" : $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(League)}/{Id}";
}

/// <summary>
/// One thing listings are measured on against the item (his T6 (a), 12-06 01:40: "I approve your pick here for T6 as well"): a compared line - its
/// stat keys, each with how much a point of it counts (a resistance total adds several lines, all elemental resistances three times) - or a
/// figure: "dps", "ar", "ev", "es". AnyKind: the line counts in whatever kind it is (a unique's key lines), else only as one of the item's own affixes.
/// Pseudo: the trade site's total the measure is ("pseudo.pseudo_total_elemental_resistance"), when it is one - a total he ticked or a search term he
/// added (Dillon 12-06 05:09: "total chaos resistance as a search term"); an item with his search term for it counts at the term's own value.
/// Kind: a corruption's or an augment's line ("enchant", "rune") - only the item's lines of that kind count on it, so a listing's explicit line of the
/// same stat is never read as the corruption (T58, Dillon 12-07 16:0x UTC: "it showed me items that do not have that corruption"). "skill": a granted
/// skill's line (round 153), measured on the listing's line of that skill - its level.
/// </summary>
public sealed record Measure(string Name, IReadOnlyDictionary<string, double> Keys, string Figure = "", bool AnyKind = false, string Pseudo = "", string Kind = "")
{
    /// <summary>His own number for a total, set on its slider (PriceOptions.TotalValues): the listings are measured against it, not his lines' sum.
    /// Round 89: also the number in a figure's "At least" box (PriceOptions.Figures) - Dillon 12-20 04:11 UTC: "I've already selected the numbers I want
    /// to compare it against."</summary>
    public double? Set { get; init; }

    /// <summary>Round 89, a figure only: how both sides' figure is counted (ListingGrades.Value) - "site": with their runes, at 20% quality, as the trade
    /// site shows it; "bare": without runes, at 20% quality; "iron": a Greater Iron Rune in each socket, at 20% quality; "": as Settings' "ignore runes"
    /// and the page's Iron Runes switch say (as before round 89).</summary>
    public string Basis { get; init; } = "";

    /// <summary>
    /// Round 154, an OR group he made on the page (PriceOptions.Or): the group's lines, each as it would be measured alone - the group is one measure, and a
    /// listing is judged on the best of them it has (ListingGrades.Grade). A line his item does not have a number for carries the floor it is searched at
    /// as its Set. Dillon 01-02 (round 154): "I'd love to build in a way to do ORs."
    /// </summary>
    public IReadOnlyList<Measure>? AnyOf { get; init; }
}

/// <summary>One line of a priced item, for the record of the check and the page: whether its search used it, and why or why not.</summary>
public sealed record LineReport(string Text, string Kind, string StatKey, int? Tier, bool Used, string Why, string Only = "");

/// <summary>What a price check with given choices will search, before it runs: its kind ("similar", "unique"; another kind makes no search), the
/// stat keys of its lines and whether it keeps to the item's base. OwnFigures: the item's own figures its search asks for by default (each at
/// similarPercent of it), by filter name ("pdps", "es") - the starting values of the item's total boxes; null when it makes no such search.</summary>
public sealed record PlannedSearch(string Kind, IReadOnlyList<string> Keys, bool? MatchBase, IReadOnlyDictionary<string, double>? OwnFigures = null)
{
    /// <summary>Its "not" group (T56, PriceOptions.NotOtherGold), null when it has none.</summary>
    public NotGroup? Not { get; init; }
    /// <summary>What its listings will be measured on (its parts' measures, then its figures), for the command line's query check.</summary>
    public IReadOnlyList<Measure> Measures { get; init; } = [];
}

/// <summary>One line of a search's "not" group (T56): its explicit id, its text, the lowest gold tier it is barred from, and that tier's lowest roll (Min)
/// - or, for a line the site counts below 0, its roll nearest 0 (Max: at most).</summary>
public sealed record NotLine(string StatId, string Text, int Tier, double? Min, double? Max);

/// <summary>A search's "not" group (T56): its lines; Unknown: gold lines left out because their tiers on this base are not known; Capped: gold lines left
/// out past the cap (NotGroupCap).</summary>
public sealed record NotGroup(IReadOnlyList<NotLine> Lines, IReadOnlyList<string> Unknown, IReadOnlyList<string> Capped);

/// <summary>One notable line found on an item: what it is, the id the comparison searches, its tier, the least a compared item must have,
/// its value, and the trade-site total it is compared through (Pseudo, Times) when it has one.</summary>
/// OwnKind: an augment's or a corruption's line he added (NotableMatcher.HandAdded), searched by its own "rune." or "enchant." id; or the item's own
/// augment, corruption or granted skill (its "skill." id, round 153).
/// AtMost: Floor is the most a compared item may have - a line below 0 in the site's numbers ("-10% increased X"), better the further below (F5).
/// Exact: he pressed "Exact" on it, so Floor is its own whole number (PriceOptions.Exact).
public sealed record MatchedAffix(string Text, string StatId, int Tier, double? Floor, bool MatchBase, double? Value = null, string? Pseudo = null, double Times = 1,
    bool OwnKind = false, bool AtMost = false, bool Exact = false);

/// <summary>An item's notable lines, most important first (the order of notable-affixes.json), and whether its defences are compared.</summary>
public sealed record NotableMatch(List<MatchedAffix> Affixes, bool CompareDefences)
{
    public int Count => Affixes.Count;
    /// <summary>Why each item line a catalogue line names was left out, by stat key ("tier ? (needs T2 or better)", "below the least roll 2" ...),
    /// for the record of a check (Dillon 12-06 01:27: "track the errors that happen so that we can resolve them easier").</summary>
    public IReadOnlyDictionary<string, string> Skipped { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// How lines are judged in one match. AsIs: compared at the item's own rolls rather than its tiers' lowest rolls (Dillon 12-05 22:46: "the price as
/// is ... the price within at the lowest version of that like tier bracket"). BestAllowed: the best tier (the site's numbering) a line's stat can
/// have at this item's level, or null when not known - used when Settings.Judge is "itemlevel" (his T2: "best tier allowed"). ByHand: a line he
/// ticked himself, which no tier limit or least roll keeps out. Normalized: compared at similarPercent (90%) of the item's own rolls (Dillon 12-06
/// 02:18: "you're going to do like a normalized version of it where you're lowering the values by 10% sort of thing"); exclusive with AsIs.
/// CLAUDE-CHOICE(normalized-exclusive): nothing refuses both set at once; AsIs is read first, so both set is "as is".
/// </summary>
/// Exact: the tick keys he pressed "Exact" on (PriceOptions.Exact): such a line is compared at its own full number, whatever the price.
public sealed record MatchOptions(bool AsIs = false, Func<string, int?>? BestAllowed = null, bool ByHand = false, bool Normalized = false,
    IReadOnlySet<string>? Exact = null);

/// <summary>
/// A price check's choices: compared at the item's own rolls (AsIs) or at its tiers' lowest rolls; lines he ticks in (Add) or out (Remove), by stat
/// key; this base only or any base of its class (MatchBase; null = as the catalogue says). Dillon 12-05 22:46: "the price as is ... the price within
/// at the lowest version of that like tier bracket" / "add additional modifiers to it to see if that makes a difference"; 12-06 01:24: "There needs to
/// be a box on the price checking as well, indicating which, if you want to search for specifically this base, or if you want to search for any base".
/// Normalized: each line at similarPercent (90%) of the item's own roll, the third price (his 22:46: "the price as is, the price normalized, the price
/// within at the lowest version of that like tier bracket"); exclusive with AsIs (see MatchOptions).
/// Totals: the trade site's totals he ticked on the item's page, by pseudo id - each searched in place of the lines it adds up (Dillon 12-06 05:12:
/// "having like just boxes you can select on this screen specifically. Like by Apocalypse Salvation to just automatically search for total elemental
/// resistance rather than to search for the resistances individually").
/// MinItemLevel: the searches ask "item level at least" this (a made item with its item level ticked); AnyItemLevel: its item level plays no part
/// (unticked). Dillon 12-06 05:09: "Can you add a checkbox to the left of it to see if it even, like, maybe it's grayed out, and then if you check the
/// checkbox, it even checks item level? ... Because sometimes you don't care".
/// Pressed: he pressed "Search again" (or "Accurate search", or asked the agent to price it), so an item with nothing notable on it is searched by its base
/// at the rarity and item level its page shows, and its ticked lines are searched as they are - none is left out when nothing is listed
/// (pressed-keeps-lines). Dillon 12-12 19:24 his time (a made Ritual Dagger, Normal, the page saying "Nothing notable"): "this wont
/// search i created a magic search adn tehn switched to normal and now it wont search". A copy or a stash item is still not searched by itself.
/// LevelAsked: he ticked that item level himself, so it makes an item with nothing notable on it searched, as a number he types in a box does (by its
/// base alone). Dillon 12-12 (a normal Sleek Jacket copied in the game): "I can't set eye level on the items that I search. Like there's nothing for me
/// to do it here, and that's all that matters with the thing that I have up, so you need to fix it."
/// Figures: the item's total boxes he changed on its page, by the trade site's filter name (ItemPricer.FigureFilters: "dps", "pdps", "edps", "ar",
/// "ev", "es") - a number is searched "at least" it, as typed; null is a box he emptied, which asks nothing. A figure not in it is searched as before.
/// Dillon 12-06: "Like a lot of times when I'm searching for weapons, I'm searching for like $700 DPS weapon sort of thing" / "I want to show me a
/// helmet with crit chance and above 400 energy shield".
/// Accurate: the item's silver-starred lines are searched too, besides its gold ones (config/stars.json, Stars). Dillon 12-06 10:00: "a gold star is like
/// always include this one by default, and then a silver star, which is like, I'll call it like accurate search." False (the "favourite search"): the
/// gold lines alone - the catalogue's and his gold stars.
/// NotOtherGold: the search gets a "not" group of every gold line for the item's class it does not already have (T56, ItemPricer.NotGroupFor). Dillon
/// 12-07 15:48 UTC: "my thought, honestly, is just to have a button to like to our search append a like not all of the gold star stats other than the
/// ones that you've already selected. And then rather than the player having to add all of them, you can just like click it."
/// TotalsOff: the resistance totals he unticked on the item's page, by pseudo id (T81 fix pass F3): such a total is not searched, and its lines are not
/// searched one by one either.
/// Rarity: the rarity the search is kept to - "normal", "magic", "rare" or "any" (normal, magic and rare together); null, the item's own. Dillon 12-12 11:01
/// UTC: "it is currently comparing rare item against magic items. There's no way to change what rarity you're locking this to. So what I want to get added
/// for the price check is like ... a little slider kind of thing of like normal magic rare for it, because otherwise it's not going to work."
/// CLAUDE-CHOICE(own-rarity-default): until he picks one, a search keeps to the item's own rarity (it asked "any non-unique" before) - on the price check,
/// the stash tabs and everything built from them | IMPLIES: a magic item is priced against magic items only, a rare against rares only.
/// ResOwn: the resistance lines he ticked to search on their own (res-line-own): each is its own filter, beside any total, and asks no total itself.
/// Dillon 12-13 his time (a Topaz Ring, its "+35(31-35)% to Lightning Resistance" box dead beside the ticked "+65% total Elemental Resistance"): "you have made it un selectable for if i do actually want that lighting res to be part of the search it can flip once but after that if the user resets it it shoudl not".
/// OneItem (round 58): one item he asked the price of himself - a price check, a right click on a stash item - not a stash tabs' "Price check" run. Every
/// line with his gold star is then searched from the first check, kept out only by Settings' tier limit (star-global-limit), and more than the ten cheapest
/// are read when few of them are about as good (as-good-pages). Dillon 12-16 15:26 UTC, his Khanda's gold-starred "126% increased Physical Damage" unticked
/// as "gold star, but T4 (best at item level 81 is T2)": "How come it doesn't search my gold stars when I like price check an item? I have to check the
/// boxes myself. That's the whole point of the gold stars." And his 12-07 17:27 UTC (T76): "the gold would only apply to whatever you set this to. So like
/// if this is set to T3, then the only golds, like if you have a T4 gold star, it's not going to apply in the thing because it's T4 sort of thing."
/// CLAUDE-CHOICE(stash-run-keeps-best-tier): a stash tabs' run still asks a starred line to be the best tier its item level allows, under "Item level", as
/// before | IMPLIES: a tab full of items with a low-tier gold line is not searched item by item (each search counts towards the site's limit); a right
/// click on one of them prices it with its gold lines.
/// </summary>
public sealed record PriceOptions(bool AsIs = false, IReadOnlySet<string>? Add = null, IReadOnlySet<string>? Remove = null, bool? MatchBase = null,
    bool Normalized = false, IReadOnlySet<string>? Totals = null, int? MinItemLevel = null, bool AnyItemLevel = false,
    IReadOnlyDictionary<string, double?>? Figures = null, bool Accurate = false, bool NotOtherGold = false, IReadOnlySet<string>? TotalsOff = null,
    string? Rarity = null, bool LevelAsked = false, bool Pressed = false, IReadOnlySet<string>? ResOwn = null, bool IronRunes = false,
    IReadOnlySet<string>? Exact = null, IReadOnlyDictionary<string, double>? TotalValues = null, bool OneItem = false, int? Percent = null,
    IReadOnlyList<OrGroup>? Or = null)
{
    /// <summary>
    /// Percent (round 115): the share of his item's own number every compared figure (damage, defences), total and unique key line asks, in place of
    /// settings' similarPercent; null keeps similarPercent. With AsIs its lines ask their own rolls too, so 100 asks every number in full. Set only by
    /// the read of his shop's page (MainWindow.ShopPage.cs, ShopRunOptions). Dillon 12-24 17:06 UTC: "when I have it read this page of my shop,
    /// separately, it pretty sure it's using like 90% of the items roles. It should check 100% of the roles. It for that check specifically. That one's
    /// really inaccurate." 17:07: "it's when I was checking items, the waystones seem okay."
    /// </summary>
    public double Share(Settings s) => (Percent ?? s.Pricing.SimilarPercent) / 100.0;

    /// <summary>
    /// Exact (round 56): the lines and totals he pressed "Exact" on, by tick key (NotableMatcher.TickKey; a total's "pseudo_total_life"). Dillon 12-16 05:41
    /// UTC, with a unique's price check whose lines were asked at 90%: "We need a function for exact or higher on this. There's specific mods that the exact
    /// number that I put in there is where all the value is. So if you're doing a range, it's going to be wrong."
    /// CLAUDE-CHOICE(exact-every-price): such a line asks its whole number or higher in every price (as is, normalized, tier floor, a unique's key line's own
    /// share), and a line below 0 at most its own number | IMPLIES: the other lines keep their 90%; a listing a point below his number is not found.
    /// TotalValues: his own number for a total the page offers, by pseudo id ("like we give in other things": its slider) - asked in place of the sum of his
    /// lines, at 90% (Exact: in full), and the listings are measured against it.
    /// </summary>
    public bool IsExact(string key) => Exact?.Contains(key) == true;
    // IronRunes: his item and every listing counted as if each rune socket held a Greater Iron Rune (RuneAdjust.WithIronRunes). Dillon 12-15 00:31 UTC:
    // "Can you add a button to price check with full iron runes as well?" / "It just calculates it as though it had the greater iron runes in it in it."
    public static readonly PriceOptions Default = new();

    /// <summary>
    /// Or (round 154): his OR groups on the page, each by its lines' tick keys (NotableMatcher.TickKey). Dillon 01-02 (round 154): "I'd love to build in a
    /// way to do ORs ... it basically like maybe the line becomes OR, and then it puts the current one as like a sort of indented one to it ... And then you
    /// can keep adding more ORs for it." A ticked group is searched as one "count" group, at least one of its lines (ItemPricer.OrParts), beside the "and"
    /// group; an unticked one sends nothing. WithOrKeys puts the groups' lines into the ticks, so the rest of the pricing reads them as it reads any line.
    /// </summary>
    /// <remarks>
    /// CLAUDE-CHOICE(or-lines-ticked-own): a ticked group's lines are ticked (Add) and searched on their own (ResOwn), never folded into a resistance total;
    /// an unticked group's lines are unticked (Remove) | IMPLIES: a resistance line in a group is asked by its own stat inside the count group, and the
    /// total of its resistances is asked only by the lines outside the group.
    /// </remarks>
    public PriceOptions WithOrKeys()
    {
        if (Or is not { Count: > 0 } groups) return this;
        var on = groups.Where(g => g.Ticked).SelectMany(g => g.Keys).ToHashSet(StringComparer.Ordinal);
        var off = groups.Where(g => !g.Ticked).SelectMany(g => g.Keys).Where(k => !on.Contains(k)).ToHashSet(StringComparer.Ordinal);
        var add = new HashSet<string>(Add ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        add.UnionWith(on);
        add.ExceptWith(off);
        var remove = new HashSet<string>(Remove ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        remove.ExceptWith(on);
        remove.UnionWith(off);
        var own = new HashSet<string>(ResOwn ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        own.UnionWith(on);
        own.ExceptWith(off);
        return this with { Add = add.Count > 0 ? add : null, Remove = remove.Count > 0 ? remove : null, ResOwn = own.Count > 0 ? own : null };
    }

    /// <summary>The OR group (round 154) a tick key is in, ticked or not; null when it is in none.</summary>
    public OrGroup? OrGroupOf(string key) => Or?.FirstOrDefault(g => g.Keys.Contains(key));
}

/// <summary>One OR group of the price check page (round 154, PriceOptions.Or): its lines by tick key, the first the line it was made from; Ticked, its own
/// box on the page - ticked, searched as "any one of these" (a count group, at least 1); unticked, left out, as any line he unticks.</summary>
public sealed record OrGroup(IReadOnlyList<string> Keys, bool Ticked = true);

/// <summary>Which of an item's affixes are notable, by notable-affixes.json. Dillon 12-05 20:55: "there's only so many affixes actually worth
/// looking for that influence price" / "The base is important too"; 21:26: "only look at like T1, T2 affixes".</summary>
public static class NotableMatcher
{
    public static NotableMatch Match(NotableAffixes notable, Settings settings, TradeItem item, string? itemClass, StatIndex stats, MatchOptions? options = null)
    {
        var o = options ?? new MatchOptions();
        var found = new List<MatchedAffix>();
        var why = new Dictionary<string, string>();
        var compareDefences = true;
        var hybrids = HybridMods(item);
        foreach (var entry in notable.Items)
        {
            if (!Covers(entry, item, itemClass)) continue;
            if (!entry.CompareDefences) compareDefences = false;
            var all = entry.RequireOneOf.Concat(entry.RequireAll).Concat(entry.Affixes).ToList();
            // Dillon 12-05, wands: "if it doesn't have this mod, it's not worth anything" - without one of these, nothing in the entry counts.
            var required = entry.RequireOneOf.SelectMany(s => Lines(entry, s, settings, item, stats, hybrids, o, why)).ToList();
            if (entry.RequireOneOf.Count > 0 && required.Count == 0)
            {
                Unmet(all, settings, item, stats, why, $"the {entry.Name} entry counts only with one of its required lines, and none counted");
                continue;
            }
            // Dillon 12-05, foci: "you have the 2 of those together" - every one of these, or nothing in the entry counts.
            var together = entry.RequireAll.Select(s => Lines(entry, s, settings, item, stats, hybrids, o, why)).ToList();
            if (together.Any(t => t.Count == 0))
            {
                Unmet(all, settings, item, stats, why, $"the {entry.Name} entry counts only with all of its required lines together, and not all counted");
                continue;
            }
            found.AddRange(required);
            found.AddRange(together.SelectMany(t => t));
            foreach (var spec in entry.Affixes) found.AddRange(Lines(entry, spec, settings, item, stats, hybrids, o, why));
        }
        var distinct = found.DistinctBy(m => m.StatId).ToList();
        foreach (var m in distinct) why.Remove(m.StatId[(m.StatId.IndexOf('.') + 1)..]);
        return new NotableMatch(distinct, compareDefences) { Skipped = why };
    }

    /// <summary>The reason for an entry's lines on the item when the entry's required lines are not there; a line keeps a reason it already has.</summary>
    static void Unmet(IEnumerable<AffixSpec> specs, Settings settings, TradeItem item, StatIndex stats, Dictionary<string, string> why, string reason)
    {
        foreach (var spec in specs)
        {
            var want = StatIndex.Normalize(spec.Text);
            foreach (var mod in item.Mods)
                if (Counts(mod, settings) && mod.StatId != null && stats.TextForKey(mod.StatKey) is { } text && StatIndex.Normalize(text) == want)
                    why.TryAdd(mod.StatKey, reason);
        }
    }

    /// <summary>
    /// One line of the item compared on its own (a line he ticks to add to a search, Dillon 12-05 22:46: "add additional modifiers to it to see if
    /// that makes a difference"): its search id and floor, as a catalogue line would have them. Null when the item has no such line.
    /// CLAUDE-CHOICE(ticked-any-tier): a line he ticks is searched whatever its tier (settings.json's upToTier and the "Item level" button do not
    /// keep it out) - the box he ticked shows the lines the search used (12-06 01:18), so a ticked line that was not searched would untick itself.
    /// </summary>
    public static MatchedAffix? Single(TradeItem item, string statKey, Settings settings, StatIndex stats, bool asIs, bool normalized = false, IReadOnlySet<string>? exact = null)
    {
        var mods = item.Mods.Where(m => Counts(m, settings) && m.StatKey == statKey && m.StatId != null).ToList();
        if (mods.Count == 0 || stats.TextForKey(statKey) is not { } text) return null;
        var spec = new AffixSpec { Text = text };
        var entry = new NotableItem { Name = "added by hand" };
        return Lines(entry, spec, settings, item, stats, HybridMods(item), new MatchOptions(asIs, ByHand: true, Normalized: normalized, Exact: exact)).FirstOrDefault();
    }

    /// <summary>
    /// A unique's implicit line he ticked (6a, group D's checker: a made unique's implicits had no box and were never searched; Counts counts affix lines
    /// only): searched by its own "implicit." id, at its own value as is, similarPercent (90%) of it otherwise (the tier-floor price too: a unique's line has
    /// no tier floor), never more than it has; a line below 0 at most (F5). Null when the item is no unique or has no such implicit the site lists.
    /// CLAUDE-CHOICE(unique-implicit-box): every unique's implicit lines get a box (copied, stash and made uniques alike), unticked unless its search uses
    /// it (a key line of unique-lines.json that is an implicit) | IMPLIES: a ticked implicit is searched and measured on the listings' implicits only; a key
    /// line he unticks keeps its box, so "Search again" keeps it out (6c).
    /// </summary>
    public static MatchedAffix? UniqueImplicit(TradeItem item, string statKey, Settings settings, StatIndex stats, bool asIs, bool normalized, IReadOnlySet<string>? exact = null)
    {
        var full = exact?.Contains(statKey) == true;
        if (item.Rarity != "Unique" || item.Mods.FirstOrDefault(m => m.Kind == "implicit" && m.StatKey == statKey && m.StatId != null) is not { Value: { } v } mod) return null;
        var id = stats.HasId("implicit." + statKey) ? "implicit." + statKey : mod.StatId!.StartsWith("implicit.", StringComparison.Ordinal) ? mod.StatId : null;
        if (id is null) return null;
        var pct = settings.Pricing.SimilarPercent / 100.0;
        var text = stats.TextForKey(statKey) ?? mod.Text;
        if (v < 0) return new MatchedAffix(text, id, NoTier, asIs || full ? v : Math.Max(v, v * pct), false, v, AtMost: true, Exact: full);
        return new MatchedAffix(text, id, NoTier, asIs || full ? v : Math.Min(v, v * pct), false, v, Exact: full);
    }

    /// <summary>
    /// One line of the item with a gold or silver star (config/stars.json) that the catalogue did not give: judged as a catalogue line with no tier limit,
    /// least roll or pure-only of its own. Null when the item has no such line, or the judging keeps it out (`why` then says why).
    /// CLAUDE-CHOICE(star-global-limit): a starred line has no tier floor of its own; Settings' tier limit (upToTier, "what counts") keeps it out under both
    /// "Item level" and "Open" - his T76: "the gold would only apply to whatever you set this to" | IMPLIES: with upToTier 2 a gold-starred T4 line is not
    /// ticked, with "every tier" it is. Until round 58 "Item level" also asked it to be the best tier its item level allows; only a stash tabs' run still
    /// does (PriceOptions.OneItem, stash-run-keeps-best-tier): the caller passes BestAllowed there, and none for one item he asked about.
    /// </summary>
    public static MatchedAffix? Starred(TradeItem item, string statKey, string star, Settings settings, StatIndex stats, MatchOptions o, Dictionary<string, string>? why)
    {
        if (!item.Mods.Any(m => Counts(m, settings) && m.StatKey == statKey && m.StatId != null) || stats.TextForKey(statKey) is not { } text) return null;
        var entry = new NotableItem { Name = $"{star} star" };
        return Lines(entry, new AffixSpec { Text = text }, settings, item, stats, HybridMods(item), o with { ByHand = false }, why).FirstOrDefault();
    }

    /// <summary>
    /// An augment's or a corruption's line he added on the price check page (Dillon 12-06 07:18: "it almost needs like add augments and add corruptions
    /// to it so we can look at those"): kind "rune" or "enchant", added by him.
    /// CLAUDE-CHOICE(added-augment-searched): such a line is searched even while settings.json's ignoreRunes is on (his 12-05 21:26 "runes are not
    /// looked at when pricing" is about the runes an item comes with; one he adds is his what-if) | IMPLIES: a copied item's own runes and enchants are
    /// still not counted.
    /// </summary>
    public static bool IsHandAdded(ItemMod mod) => mod.ByYou && mod.Kind is "rune" or "enchant" && mod.StatId != null;

    /// <summary>
    /// A corruption's or an augment's line the item has itself - copied in the game, from a stash tab, or made - not one he added (T58, Dillon 12-07 16:0x
    /// UTC: "i was testing with the vile robe which is corrupted and then it showed me items that do not have that corruption"): an enchant that is not an
    /// anointment ("Allocates ...") or a rune line, with a trade id. Its box on the page is ticked and unticked by its own id (TickKey), as his own are.
    /// </summary>
    /// Round 153: a skill the item grants is one more of these (kind "skill", SkillLines), searched by the site's "skill." id - Dillon 01-02 (round 153),
    /// of a rare amulet's "Grants Skill: Level 18 Cast on Minion Death": "Some items have skills and it's variable. You've noted the skill here, but you
    /// haven't made it so that I can search for it."
    public static bool IsOwnKindLine(ItemMod mod) =>
        !mod.ByYou && mod.StatId != null
        && (mod.Kind is "rune" or "skill" || (mod.Kind == "enchant" && !mod.Text.StartsWith("Allocates ", StringComparison.Ordinal)));

    /// <summary>
    /// The key a line is ticked and unticked by (PriceOptions.Add / Remove, PriceResult.Used, the page's boxes): its stat key ("stat_3372524247"), but
    /// for an augment's or a corruption's line - one he added, or the item's own (IsOwnKindLine, T58) - its own id ("enchant.stat_3372524247"): the
    /// lead's round 9 fix: adding one never re-ticks an explicit line of the stat he unticked, and unticking that explicit line never unticks his augment.
    /// A granted skill's line the same: its own id ("skill.cast_on_minion_death").
    /// </summary>
    public static string TickKey(ItemMod mod) => IsHandAdded(mod) || IsOwnKindLine(mod) ? mod.StatId! : mod.StatKey;

    /// <summary>The tick key of a compared line by its search id: its own id for a rune's, an enchant's or a granted skill's ("rune.stat_...",
    /// "skill.mana_drain"), else its stat key.</summary>
    public static string TickKeyOf(string statId) =>
        statId.StartsWith("rune.", StringComparison.Ordinal) || statId.StartsWith("enchant.", StringComparison.Ordinal) || statId.StartsWith(SkillIdPrefix, StringComparison.Ordinal)
            ? statId : statId[(statId.IndexOf('.') + 1)..];

    /// <summary>The trade site's ids of its "Skill" group ("skill.cast_on_minion_death": "Grants Skill: Level # Cast on Minion Death").</summary>
    public const string SkillIdPrefix = "skill.";

    /// <summary>The words a granted skill's line starts with, as the game and the site write it; CopiedItem.GrantedSkills and TradeItem.GrantedSkills
    /// hold the rest ("Level 18 Cast on Minion Death").</summary>
    public const string GrantsSkillWords = "Grants Skill: ";

    /// <summary>
    /// The item's granted skills as lines of their own, kind "skill" (round 153): "Grants Skill: Level 18 Cast on Minion Death", searched by the site's id
    /// for the words with the number made # ("Grants Skill: Level # Cast on Minion Death" -> "skill.cast_on_minion_death"), so the line's value is the
    /// skill's level and a search asks "this skill at level N or more". A skill the site's list does not hold gets no id: it stays a plain line with no
    /// box. skills: the words after "Grants Skill: " (CopiedItem.GrantedSkills, TradeItem.GrantedSkills).
    /// CLAUDE-CHOICE(skill-first-id): a skill whose words the site lists under two ids (two "Lightning Bolt" entries) is searched by the first the stat
    /// index gives (the site's own order) | IMPLIES: the other id's listings are not found by a ticked skill line, and are not measured on it.
    /// </summary>
    public static List<ItemMod> SkillLines(IEnumerable<string> skills, StatIndex? stats)
    {
        var lines = new List<ItemMod>();
        foreach (var skill in skills)
        {
            var text = GrantsSkillWords + skill.Trim();
            var id = stats?.IdsFor(StatIndex.Pattern(text))?.FirstOrDefault(x => x.StartsWith(SkillIdPrefix, StringComparison.Ordinal));
            lines.Add(new ItemMod { Kind = "skill", Text = text, StatId = id });
        }
        return lines;
    }

    /// <summary>
    /// A trade listing's granted skills put on it as lines (SkillLines), once - the listing then has the same skill line his copied item has, so a ticked
    /// skill line is measured level against level (Measure.Kind "skill"). Done where the listings come in with the stat index at hand: the price check's
    /// searches (ItemPricer.RunAsync) and the check runs' fixtures. Nothing when the item has no granted skill or has its skill lines already.
    /// </summary>
    public static void AddSkillLines(TradeItem item, StatIndex? stats)
    {
        if (stats is null || item.GrantedSkills.Count == 0 || item.Mods.Any(m => m.Kind == "skill")) return;
        item.Mods.AddRange(SkillLines(item.GrantedSkills, stats));
    }

    /// <summary>
    /// The item's corruption and augment lines its search holds, each by its own id ("rune." / "enchant."):
    /// - each one he added (IsHandAdded), unless he unticked it: at least its tier's lowest roll (as is: its own value; normalized: similarPercent of it),
    ///   never more than it has - as before;
    /// - the item's own (IsOwnKindLine, T58: "Give them a tick box like his other lines: ticked, searched by their enchant / rune ids at the normalized
    ///   value" - the lead's brief): its corruption unless he unticked it, an augment only when he ticked it.
    /// CLAUDE-CHOICE(own-corruption-ticked): the item's own corruption starts ticked - his Vile Robe's search found listings without its corruption - and
    /// its own augments start unticked (his 12-05 21:26 "runes are not looked at when pricing", settings.json's ignoreRunes) | IMPLIES: a corrupted item
    /// he copies (and a stash item's price) is compared with corrupted listings that have its corruption; it is the last of the item's line parts, so a
    /// search that finds nothing (drop-on-empty, from the last part, at most two) leaves out first any total the catalogue compares lines through (the
    /// resistances, which come after it), then the corruption; a corruption alone never makes a "nothing notable" item searched (MakePlan).
    /// CLAUDE-CHOICE(own-kind-normalized): the item's own corruption or augment asks similarPercent (90%) of its value in the normalized and the tier-floor
    /// prices alike (the brief's "at the normalized value"), its own value in the "as is" price; a line below 0 asks "at most" that (-9 for -10, F5) |
    /// IMPLIES: no tier floor is looked up for it.
    /// Round 153: the item's granted skill (kind "skill") as its own augment: searched only while he has it ticked, by its level, the same floor.
    /// CLAUDE-CHOICE(own-skill-unticked): a granted skill's line starts unticked | IMPLIES: no price changes until he ticks it.
    /// </summary>
    public static IEnumerable<MatchedAffix> HandAdded(TradeItem item, Settings settings, StatIndex stats, PriceOptions o)
    {
        var pct = settings.Pricing.SimilarPercent / 100.0;
        foreach (var mod in item.Mods.Where(m => IsHandAdded(m) || IsOwnKindLine(m)).DistinctBy(m => m.StatId))
        {
            var key = TickKey(mod);
            if (o.Remove?.Contains(key) == true) continue;
            var own = IsOwnKindLine(mod);
            if (own && mod.Kind is "rune" or "skill" && o.Add?.Contains(key) != true) continue;
            var text = stats.TextForKey(mod.StatKey) ?? mod.Text;
            var full = o.IsExact(key);
            // F5: a line below 0 in the site's numbers ("-10% increased X") is better the further below 0, so it asks "at most" (as Engine's
            // negative-floor-at-most): its own value as is; similarPercent of it otherwise (-9 for -10); a line he added at its tier floor price its
            // tiers' rolls nearest 0 - never less than it has, so the item itself is found.
            if (mod.Value is < 0 and var below)
            {
                double most = o.AsIs || full ? below
                    : own || o.Normalized || mod.Tiers.Count == 0 || mod.Tiers.Any(t => t.Min is not < 0 || t.Max is not < 0) ? below * pct
                    : mod.Tiers.Sum(t => Math.Max(t.Min!.Value, t.Max!.Value));
                if (most < below) most = below;
                yield return new MatchedAffix(text, mod.StatId!, mod.BestTier ?? NoTier, most, false, mod.Value, OwnKind: true, AtMost: true, Exact: full);
                continue;
            }
            var floor = o.AsIs || full ? mod.Value : own || o.Normalized ? mod.Value * pct : mod.TierFloor ?? mod.Value * pct;
            if (floor is { } over && mod.Value is { } has && over > has) floor = has;
            yield return new MatchedAffix(text, mod.StatId!, mod.BestTier ?? NoTier, floor, false, mod.Value, OwnKind: true, Exact: full && floor is not null);
        }
    }

    /// <summary>The stat ids of the item's own corruptions its search holds without his tick (own-corruption-ticked): they never make an item searched alone.</summary>
    public static HashSet<string> OwnByDefault(TradeItem item, PriceOptions o) =>
        item.Mods.Where(m => IsOwnKindLine(m) && m.Kind == "enchant" && o.Add?.Contains(m.StatId!) != true).Select(m => m.StatId!).ToHashSet(StringComparer.Ordinal);

    /// <summary>True when a catalogue entry covers this item (its class and base).</summary>
    public static bool Covers(NotableItem entry, TradeItem item, string? itemClass)
    {
        var classes = entry.ItemClasses.Append(entry.ItemClass).Where(c => c.Length > 0).ToList();
        var classOk = classes.Count == 0 || (itemClass != null && classes.Any(c => PoE2PriceTool.Data.ShieldClasses.Covers(c, itemClass)));   // shield-classes-1.0
        var baseOk = entry.Bases.Count == 0 || entry.Bases.Any(b => b.Equals(item.BaseType, StringComparison.OrdinalIgnoreCase));
        return classOk && baseOk;
    }

    /// <summary>
    /// The mods that give more than one line on this item - hybrids ("Emissary's" P5 gives both "increased Spirit" and "to maximum Mana"). The
    /// trade site names each line's mods; a hybrid shows with the same name and tier on two lines (checked 12-05 on live sceptres and bows).
    /// </summary>
    static HashSet<string> HybridMods(TradeItem item) =>
        item.Mods.SelectMany(m => m.Tiers.Where(t => t.Name.Length > 0 && t.Tier.Length > 0).Select(t => (Key: $"{t.Name}|{t.Tier}", Line: m)))
            .GroupBy(x => x.Key).Where(g => g.Select(x => x.Line).Distinct().Count() > 1).Select(g => g.Key).ToHashSet();

    /// <summary>
    /// The lines that are the item's own affixes (Dillon 12-05 20:55: "only so many affixes are notable"): explicit, fractured, desecrated and
    /// crafted lines, all of which the site's explicit filter finds (fractured and crafted checked 12-05). An implicit comes with the base, an
    /// enchant or a rune is put in afterwards; the 12-05 live test counted two quivers' implicits (critical hit chance, attack speed), searched
    /// them as affixes, and found 1 and 18 listings where the base's own line would not have narrowed the search at all.
    /// </summary>
    static readonly HashSet<string> AffixKinds = ["explicit", "fractured", "desecrated", "crafted"];

    /// <summary>True when the line can count: one of the item's own affixes, or a rune while runes are counted.</summary>
    public static bool Counts(ItemMod mod, Settings settings) =>
        AffixKinds.Contains(mod.Kind) || (!settings.IgnoreRunes && mod.Kind == "rune"); // his 21:26: runes are not looked at when pricing

    /// <summary>The id a comparison searches for this line: an affix through the explicit filter, anything else (a rune, with runes counted) its own.</summary>
    static string SearchId(ItemMod mod, string text, StatIndex stats) =>
        !AffixKinds.Contains(mod.Kind) ? mod.StatId!
        : stats.HasId("explicit." + mod.StatKey) ? "explicit." + mod.StatKey : stats.ExplicitId(text) ?? mod.StatId!;

    static readonly HashSet<string> Warned = [];

    /// <summary>
    /// A catalogue line written as the global stat when the item's own line is the local one can never match ("#% increased Armour" on shields,
    /// whose armour line is "#% increased Armour (Local)" - found in the 12-05 live test). The first item that shows it logs a warning.
    /// </summary>
    static void WarnGlobalForLocal(NotableItem entry, AffixSpec spec, TradeItem item, StatIndex stats)
    {
        var want = StatIndex.Normalize(spec.Text);
        if (want.EndsWith("(local)")) return;
        foreach (var mod in item.Mods)
            if (AffixKinds.Contains(mod.Kind) && mod.StatId != null && stats.TextForKey(mod.StatKey) is { } text && StatIndex.Normalize(text) == want + " (local)")
            {
                lock (Warned) if (!Warned.Add($"{entry.Name}|{spec.Text}")) return;
                Log.Warn($"notable-affixes.json, {entry.Name}: \"{spec.Text}\" is the global stat and never matches this item's \"{text}\" - write \"{spec.Text} (Local)\"");
                return;
            }
    }

    /// <summary>The item's lines a catalogue line names that count, as notable lines. `why` (when given) gets the reason for each line left out.</summary>
    static List<MatchedAffix> Lines(NotableItem entry, AffixSpec spec, Settings settings, TradeItem item, StatIndex stats, HashSet<string> hybrids, MatchOptions o,
        Dictionary<string, string>? why = null)
    {
        // The affix's own tier limit, else the entry's, never past the global one.
        var upTo = Math.Min(spec.UpToTier ?? entry.UpToTier ?? 99, settings.UpToTier);
        var want = StatIndex.Normalize(spec.Text);
        var any = false;
        var lines = new List<(string SearchId, int Tier, double? Floor, double? Value, string StatKey, double? Judged)>();
        foreach (var mod in item.Mods)
        {
            if (!Counts(mod, settings)) continue;
            if (mod.StatId is null || stats.TextForKey(mod.StatKey) is not { } text || StatIndex.Normalize(text) != want) continue;
            any = true;
            var tiers = mod.Tiers.Where(t => t.Number > 0).ToList();
            // The value a catalogue least roll is checked against: the line's, or under pureOnly its pure parts' own.
            var judged = mod.Value;
            // Dillon 12-05: "not the hybrid roll that also has accuracy" - a pure-only line counts through its pure mod; a line from hybrids alone does not.
            if (spec.PureOnly && tiers.Count > 0)
            {
                var pure = Enumerable.Range(0, mod.Tiers.Count)
                    .Where(k => mod.Tiers[k].Number > 0 && !hybrids.Contains($"{mod.Tiers[k].Name}|{mod.Tiers[k].Tier}")).ToList();
                if (pure.Count == 0)
                {
                    why?.TryAdd(mod.StatKey, "hybrid (his: not the hybrid roll)");
                    continue;
                }
                // A line merged from a copy with a hybrid's part in it (Merge identical lines, his 12-06 06:50): its least roll is checked on its pure
                // parts' own values. CLAUDE-CHOICE(pure-min-site-line): a listing's line the site merged gives no parts' values, so its whole value, as before.
                if (pure.Count < tiers.Count && PoE2PriceTool.Clipboard.CopiedItemReader.PartValues(mod) is { } parts && parts.Count == mod.Tiers.Count)
                    judged = pure.Sum(k => parts[k] ?? 0);
                tiers = pure.Select(k => mod.Tiers[k]).ToList();
            }
            // A line with no tier number (a crafted "S0" or "P0" line) counts only while no tier limit applies.
            var tier = tiers.Count > 0 ? tiers.Min(t => t.Number) : NoTier;
            // The least a compared item must have: the line's tier floor ("this tier or better"), never more than the line itself has. The 12-05
            // live test's wand rolled 27% with its own tier listed from 28% (why is not known), so its search could not find the wand itself.
            // As is: the line's own roll (Dillon 12-05 22:46: "the price as is"). Normalized: similarPercent of the line's own roll (Dillon 12-06
            // 02:18: "a normalized version of it where you're lowering the values by 10% sort of thing").
            var full = o.Exact?.Contains(TickKey(mod)) == true;
            var floor = o.AsIs || full ? mod.Value
                : o.Normalized ? mod.Value * settings.Pricing.SimilarPercent / 100.0
                : mod.TierFloor ?? mod.Value * settings.Pricing.SimilarPercent / 100.0;
            if (floor is { } over && mod.Value is { } has && over > has) floor = has;
            // CLAUDE-CHOICE(explicit-below-zero-at-most): an affix line below 0 in the site's numbers ("-15% increased Attribute Requirements", a reduced
            // line - copied, or picked since round 41) is better the further below 0, so its filter is "at most", as F5 does for corruptions: its own
            // value as is; similarPercent of it normalized or with no tier range below 0; else its tiers' rolls nearest 0 - never less than it has |
            // IMPLIES: "-15" finds -15 to -35 where it found -15 and up (Dillon 12-13: "they are always the positive version not the negative"). A unique's
            // line keeps "at least" its worst roll (new-item-unique-line-value: every roll found).
            if (mod.Value is < 0 and var below && item.Rarity != "Unique")
            {
                floor = o.AsIs || full ? below
                    : o.Normalized || mod.Tiers.Count == 0 || mod.Tiers.Any(t => t.Min is not < 0 || t.Max is not < 0) ? below * settings.Pricing.SimilarPercent / 100.0
                    : mod.Tiers.Sum(t => Math.Max(t.Min!.Value, t.Max!.Value));
                if (floor < below) floor = below;
            }
            lines.Add((SearchId(mod, text, stats), tier, floor, mod.Value, mod.StatKey, judged));
        }
        if (!any) WarnGlobalForLocal(entry, spec, item, stats);

        // Two lines of one stat count as one, their sum - a desecrated line beside an explicit one (a 12-05 shield: 30% and 124% increased Armour).
        // The site's filter compares the sum (VERIFIED 12-05: shields with 108% + 42% and 40% + 110% increased Armour were found by "150+"). The best of
        // the lines decides the tier; the floor is the lines' floors added up.
        var found = new List<MatchedAffix>();
        foreach (var g in lines.GroupBy(l => l.SearchId))
        {
            var tier = g.Min(l => l.Tier);
            var key = g.First().StatKey;
            // The "Item level" button (his T2, 12-05 23:27: "best tier allowed"): the line counts when its tier is the best its item's level allows -
            // in place of the catalogue's fixed tiers and least rolls. CLAUDE-CHOICE(itemlevel-min): a least roll in the catalogue ("min": 2) gives
            // way too, as it names a top tier. A stat whose best tier at this level is not known yet is judged as with "Open".
            var best = settings.Judge == "itemlevel" && tier != NoTier ? o.BestAllowed?.Invoke(key) : null;
            double? value = g.Any(l => l.Value is not null) ? g.Sum(l => l.Value ?? 0) : null;
            double? judgedValue = g.Any(l => l.Judged is not null) ? g.Sum(l => l.Judged ?? 0) : null;
            if (o.ByHand) { } // he ticked it: no limit keeps it out
            else if (best is { } top)
            {
                if (tier > top)
                {
                    why?.TryAdd(key, $"{TierLabel(tier)} (best at item level {item.ItemLevel} is T{top})");
                    continue;
                }
            }
            else
            {
                if (tier > upTo)
                {
                    why?.TryAdd(key, $"{TierLabel(tier)} (needs T{upTo} or better)");
                    continue;
                }
                if (spec.Min is { } least && (judgedValue ?? 0) < least)
                {
                    why?.TryAdd(key, $"below the least roll {least.ToString("0.##", CultureInfo.InvariantCulture)}");
                    continue;
                }
            }
            double? floor = g.Any(l => l.Floor is not null) ? g.Sum(l => l.Floor ?? 0) : null;
            var atMost = value is < 0 && item.Rarity != "Unique"; // explicit-below-zero-at-most
            if (best is null && !o.ByHand && !atMost && spec.Min is { } atLeast && floor is { } f && f < atLeast) floor = atLeast;
            found.Add(new MatchedAffix(spec.Text, g.Key, tier, floor, entry.MatchBase, value, spec.Pseudo, spec.Times, AtMost: atMost,
                Exact: floor is not null && o.Exact?.Contains(TickKeyOf(g.Key)) == true));
        }
        return found;
    }

    /// <summary>The tier given to a line the site names no tier for.</summary>
    public const int NoTier = 99;

    /// <summary>"T2", or "no tier" for a line without one.</summary>
    public static string TierName(int tier) => tier >= NoTier ? "no tier" : $"T{tier}";

    /// <summary>"T2", or "tier ?" for a line whose tier is not known - as the price check page shows it.</summary>
    static string TierLabel(int tier) => tier >= NoTier ? "tier ?" : $"T{tier}";
}

/// <summary>
/// The listings a price fetched, each measured against the item and put in one of three groups. Dillon 12-06 01:22: "I'd also love to see on the right
/// side of the price check window, like the different listings, so I can kind of pan through them. You could break them up by different sections of
/// like worse than yours, around as good as yours within like 10%, and then better than yours." What a listing is measured on stays his T6 (a),
/// approved 12-06 01:40: the compared lines (same-stat lines summed), each resistance total, and the figures (damage for a weapon, defences for
/// armour). How it is judged is his 12-06 02:18 answer (T7), in place of T6's averaged percent: "the app should compare your item to the items
/// searched. And if they're worse than yours, it should flag them. If it's as good as yours, it should flag them, as in like, as good within the 10%
/// sort of thing, or like 5% maybe. And then the better than should just be like, they have better tiers than you, but specifically better numbers
/// ... maybe it has 2 better important lines than yours, but 1 worse important line. I would consider that better than yours." Each measure is
/// "better" above the item's value by more than the band (settings.json asGoodPercent), "worse" below it by more, "as good" otherwise; a listing with
/// more better measures than worse is "Better than yours".
/// Modifier lines by their tiers (round 50, Dillon 12-15 18:30 UTC, with a Khanda's T3 "150% increased Physical Damage" grouped About as good against his
/// T2 155%): "you've put ones that are about as good based on their number, but not based on their tier. So the problem here is that about as good is not
/// actually about as good because it's a whole tier bracket below it. So we need to adjust this so that, like, for something to be about as good, it needs
/// to at least have the same tier as the ones that you've... Like, I don't even want to say the ones that you've checked, though, because it's not actually
/// true. Like, I just don't want it to, like if I've checked a thing, I don't want to see ones that are about as good, especially if I've only checked one
/// modifier. Like, if I've checked 2 modifiers and, like, one modifier is lower and, like, a tier below, then it's, like, about as good. But if I've
/// checked one modifier and I'm searching it, or, like your calculation for as good is based on numbers, and it needs to be based on tiers." So a modifier
/// line is "better" at a higher tier than his, "as good" at the same tier whatever its roll, "worse" a tier or more below (tier-verdict, Grade);
/// figures and totals, which have no tier, keep the band.
/// CLAUDE-CHOICE(worse-needs-most): "Worse than yours" when the listing's worse measures outnumber its better and as-good ones together (his two
/// checked lines, one a tier below, are About as good; his one checked line a tier below is Worse) | IMPLIES: until round 50 one more worse than
/// better was enough - 3 lines with 1 worse and 2 as good were Worse, now About as good.
/// CLAUDE-CHOICE(listing-groups): a listing neither Better nor Worse goes in "About as good", so a listing with nothing to measure (no compared line or
/// figure on the item) goes there too.
/// CLAUDE-CHOICE(grade-tie): a tie of better and worse measures (1 better and 1 worse, say) is "About as good", not better or worse.
/// </summary>
public static class ListingGrades
{
    public const string Worse = "Worse than yours";
    public const string Better = "Better than yours";

    /// <summary>"About as good (same tier, or within 5%)", with the band from settings.json's asGoodPercent (tier-verdict: a modifier line by its tier,
    /// a figure or a total by the band).</summary>
    public static string About(Settings settings) => $"About as good (same tier, or within {settings.Pricing.AsGoodPercent.ToString(CultureInfo.InvariantCulture)}%)";

    /// <summary>One measure's verdict: theirs beside yours.</summary>
    public const string BetterVerdict = "better", AsGoodVerdict = "as good", WorseVerdict = "worse";

    /// <summary>One measure on one listing: its value beside the item's, and its verdict ("better", "as good", "worse"; "" when not judged).
    /// TierTheirs / TierYours: the tiers a modifier line was judged by (tier-verdict); null when the row was judged by its number.</summary>
    public sealed record Row(Measure Measure, double? Theirs, double? Yours, string Verdict)
    {
        public int? TierTheirs { get; init; }
        public int? TierYours { get; init; }
        /// <summary>True when the row's verdict came from the two tiers, not the numbers.</summary>
        public bool ByTier => TierTheirs is not null && TierYours is not null;
        /// <summary>Round 154, an OR group's row (Measure.AnyOf): the line of the group it was judged on - the best of them the listing has; null on any
        /// other row.</summary>
        public Measure? Via { get; init; }
    }

    /// <summary>A listing with its price in exalted orbs, each measure, how many measures are better, as good and worse than the item's, and its group.
    /// GoldTheirs / GoldYours: how many gold-star lines the listing and the item have (T54; -1 when the stars cannot be read - no class); ExtraGold: the
    /// listing's gold lines the item has no gold line of ("Adds 5 to 9 Fire damage to Attacks (T2)"), named on its card when they put it in Better.</summary>
    public sealed record Graded(Listing Listing, double? Ex, IReadOnlyList<Row> Rows, int BetterCount, int AsGoodCount, int WorseCount, string Group)
    {
        public int GoldTheirs { get; init; } = -1;
        public int GoldYours { get; init; } = -1;
        public IReadOnlyList<string> ExtraGold { get; init; } = [];
        /// <summary>True when the listing is in Better than yours for its gold lines alone (its measures would have put it elsewhere).</summary>
        public bool BetterByGold { get; init; }
        /// <summary>A weapon's total damage per second against yours, in percent (12 = 12% more); null on anything its damage does not decide
        /// (weapon-dps-decides).</summary>
        public double? DpsChange { get; init; }
        /// <summary>Round 74 (gold-tier-miss): his gold-star lines, and the lines and totals he pressed Exact on, that the listing falls below his tier on,
        /// each as its card names it ("Adds # to # Physical Damage to Attacks: T3, yours T2"); empty when it reaches his tier on all of them.</summary>
        public IReadOnlyList<string> BelowYourTier { get; init; } = [];
    }

    /// <summary>The measure that decides a weapon's group (weapon-dps-decides).</summary>
    public const string TotalDpsName = "damage per second";

    /// <summary>The silver-star count's measure on every listing card (T55): "silver-star lines N" beside "yours M".</summary>
    public const string SilverMeasureName = "silver-star lines";

    /// <summary>
    /// The item's gold and silver lines for the listings' comparison: each star's stat keys, with the line's text and tier. Null when the item's class is
    /// not known (no star can be read).
    /// Gold (T54, and T76 as Dillon decided it 12-07 17:2x UTC: "the gold would only apply to whatever you set this to. So like if this is set to T3, then
    /// the only golds, like if you have a T4 gold star, it's not going to apply"): the lines his price check ticks gold, through the same code
    /// (ItemPricer.Match, not accurate) - the catalogue's lines at their own tier limit, his gold stars (stars.json), none past settings.json's upToTier
    /// (Settings' "Only count affixes of this tier or better"), judged by the "Item level" button too when it is on.
    /// Silver (T55): the page's silver star buttons (ItemPricer.StarsOn).
    /// res-total-follows-stars (fix pass 2; Dillon 12-07 19:42 UTC: "it's basically checking, do they have 78 resistances? And also, does it have these
    /// specific resistances"): a resistance line is never a gold line on its own, on his side or the listing's - the resistance total stands in for it
    /// (its measure row on the card judges the amount).
    /// CLAUDE-CHOICE(total-one-gold): each resistance total counts as ONE gold line - on his side when his search asks it (ItemPricer.AskedResistanceTotals:
    /// a gold or ticked resistance line, or his tick on the total), on a listing's when any of its gold lines adds to it | IMPLIES: his ring (life + the
    /// elemental total) has 2 gold lines and a listing with life and two gold resistances has 2, not 3: a listing whose only extra gold lines are
    /// resistances is no longer Better by gold; a listing with resistances when his search asks no total still has one gold line more than him for them.
    /// CLAUDE-CHOICE(silver-unchanged): the silver count (T55) still counts a silver resistance line by itself | IMPLIES: his "+15% to all Elemental
    /// Resistances" silver star still adds 1 to his silver count; only the gold counts go through the totals.
    /// yours: his item (its search's totals); false, a listing.
    /// CLAUDE-CHOICE(gold-counts-same-lines): since round 58 his starred lines are searched whatever their tier (PriceOptions.OneItem), so they count as gold
    /// on his side, and a listing's line of the same stat counts too (shared); a listing's other gold lines still count only at the best tier its item level
    /// allows, under "Item level" | IMPLIES: a listing with the same gold lines as his has the same count, never Better for a line he has too; a low-tier
    /// extra gold line does not make it Better.
    /// </summary>
    static Dictionary<string, List<(string Key, string Text)>>? ByStar(TradeItem item, Engine e, PriceOptions o, bool yours = false, IReadOnlySet<string>? shared = null)
    {
        var (itemClass, stars) = e.Pricer.StarsOn(item, o);
        if (itemClass is null) return null;
        string Line(string key)
        {
            var mod = item.Mods.First(m => m.StatId != null && m.StatKey == key && NotableMatcher.Counts(m, e.Settings));
            return mod.Text + (mod.BestTier is { } t ? $" (T{t})" : "");
        }
        var gold = e.Pricer.Match(item, o with { Accurate = false, Exact = null }).Affixes
            .Select(m => NotableMatcher.TickKeyOf(m.StatId)).Where(k => !k.Contains('.')).Concat(shared ?? Enumerable.Empty<string>()).Distinct()
            .Where(k => item.Mods.Any(m => m.StatId != null && m.StatKey == k && NotableMatcher.Counts(m, e.Settings))).Select(k => (k, Line(k))).ToList();
        var silver = stars.Where(x => x.Value == Stars.Silver).Select(x => (x.Key, Line(x.Key))).ToList();
        // The resistance lines leave the gold lines; each resistance total in their place counts once (total-one-gold), named with the side's own sum.
        // A unique keeps its lines (unique-keeps-lines: its search asks no total).
        var totals = item.Rarity == "Unique" ? [] : e.Pricer.ResistanceTotalsKnown();
        var goldKeys = gold.Select(x => x.Item1).ToHashSet(StringComparer.Ordinal);
        gold = gold.Where(x => totals.All(t => !t.Weights.ContainsKey(x.Item1))).ToList();
        var asked = yours ? e.Pricer.AskedResistanceTotals(item, o) : null;
        foreach (var t in totals)
            // A listing whose defences and resistances count together (BlockOf) has its total as his side does, whatever its lines' tiers.
            if (asked?.Contains(t.Id) ?? (goldKeys.Any(t.Weights.ContainsKey) || e.Pricer.BlockAsks(item, t.Id)))
                gold.Add((t.Key, t.Name.Replace("#", (e.Pricer.ResistanceSum(item, t.Id) ?? 0).ToString("0.#", CultureInfo.InvariantCulture))));
        return new Dictionary<string, List<(string Key, string Text)>> { [Stars.Gold] = gold, [Stars.Silver] = silver };
    }

    /// <summary>An item's value on a measure: a line's rolls summed (each times its weight in a total), or the figure; null when it has none.
    /// The figures are the numbers the search compares: without runes and at the site's quality (RuneAdjust.AsSite), as in MakePlan.
    /// A pseudo modifier counts an item's implicit too, as the trade site does (Dillon 12-12 11:01 UTC: "We also need to take a look at if there is implicits
    /// because the trade site factors those in") - on his side and the listings' alike.</summary>
    public static double? Value(Measure m, TradeItem item, Settings settings, bool ironRunes = false)
    {
        // Round 154: an OR group's value is its first line's the item has (the group's lines are judged one by one in Grade, not added up).
        if (m.AnyOf is { Count: > 0 } any) return any.Select(x => Value(x, item, settings, ironRunes)).FirstOrDefault(v => v is not null);
        if (m.Figure.Length > 0)
        {
            if (WaystoneStats.Figure(item, m.Figure) is { } number) return number > 0 ? number : null; // round 60: a Waystone's three numbers
            // Round 89: a figure he picked a number for is counted on that number's basis, his item and every listing alike (Measure.Basis).
            var n = m.Basis switch
            {
                "site" => RuneAdjust.AsSite(item, false),
                "bare" => RuneAdjust.AsSite(item, true),
                "iron" => RuneAdjust.AsSite(item, true, true),
                _ => RuneAdjust.AsSite(item, settings.IgnoreRunes, ironRunes),
            };
            double? v = m.Figure switch
            {
                "dps" => n.Dps, "pdps" => n.Pdps, "edps" => n.Edps, "ar" => n.Armour, "ev" => n.Evasion, "es" => n.EnergyShield, _ => null,
            };
            return v is > 0 ? v : null;
        }
        if (m.Pseudo.Length > 0)
        {
            // His search term for this total counts at its own value (a what-if the item's lines need not add up to).
            if (item.Mods.FirstOrDefault(x => x.Kind == "pseudo" && x.StatId == m.Pseudo) is { Value: { } own }) return own;
            // A total whose lines the app does not know (not one of ItemPricer's offered totals) is shown but not judged.
            if (m.Keys.Count == 0) return null;
        }
        var mods = item.Mods.Where(x => x.StatId != null && m.Keys.ContainsKey(x.StatKey) && Counted(m, x, settings)).ToList();
        return mods.Count == 0 ? null : mods.Sum(x => (x.Value ?? 0) * m.Keys[x.StatKey]);
    }

    /// <summary>Whether a line of the measure's stat counts on it (Value): the measure's own kind, or the lines the price check counts.</summary>
    static bool Counted(Measure m, ItemMod x, Settings settings) =>
        m.Kind.Length > 0 ? x.Kind == m.Kind
        : m.AnyKind ? !(settings.IgnoreRunes && x.Kind == "rune")
        : NotableMatcher.Counts(x, settings) || (m.Pseudo.Length > 0 && x.Kind == "implicit");

    /// <summary>A measure that is one modifier line: one stat at its own value, not a figure and not a total.</summary>
    static bool IsLine(Measure m) => m.AnyOf is null && m.Figure.Length == 0 && m.Pseudo.Length == 0 && m.Keys.Count == 1 && m.Keys.Values.First() == 1;

    /// <summary>
    /// The tier a side's modifier line is judged at (tier-verdict), or null: the measure is not one modifier line, the side has no affix line of it, or no
    /// tier is known for it. ladder: the stat's tiers on his base, best first (ModTiers.TiersFor), or null.
    /// CLAUDE-CHOICE(tier-stated-first): a line made by one modifier whose tier the site or the copy names (the card's badge) counts at that tier, when that
    /// modifier is on the stat's own ladder (its name is one of the ladder's) or its name is not known | IMPLIES: the Khanda's "150% increased Physical
    /// Damage" counts at the T3 its card shows, his 155% at his T2.
    /// CLAUDE-CHOICE(tier-by-bracket): a line made by two modifiers (merged or summed), or by a hybrid ("Dictator's": up to 79% increased Physical Damage
    /// and Accuracy, its own family's T1), counts at the bracket its value falls in on the stat's own ladder for his base - the best tier whose least roll
    /// it reaches; below the lowest tier, one past it | IMPLIES: a hybrid's T1 79% counts as T6 (65-84) against a pure T2, not as T1; two lines summed
    /// past the top tier's range count as T1.
    /// </summary>
    static int? TierOn(Measure m, TradeItem item, Settings settings, bool ironRunes, IReadOnlyList<ModTiers.Tier>? ladder)
    {
        if (!IsLine(m) || Value(m, item, settings, ironRunes) is not { } value || value <= 0) return null;
        var key = m.Keys.Keys.First();
        var mods = item.Mods.Where(x => x.StatId != null && x.StatKey == key && Counted(m, x, settings)).ToList();
        if (mods.Count == 0 || mods.Any(x => x.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted"))) return null;
        if (mods is [{ Tiers: [{ Number: > 0 } stated] }]
            && (stated.Name.Length == 0 || ladder is null || ladder.Any(t => string.Equals(t.Name, stated.Name, StringComparison.OrdinalIgnoreCase))))
            return stated.Number;
        if (ladder is not { Count: > 0 }) return null;
        foreach (var t in ladder.OrderBy(t => t.Number))
            if (value >= Math.Min(t.Min, t.Max) - 0.01) return t.Number;
        return ladder.Max(t => t.Number) + 1;
    }

    /// <summary>The key a measure goes by in his stars and his Exact presses: a line's stat key ("stat_3032590688"), a total's own key
    /// ("pseudo_total_elemental_resistance"); null for a figure (damage per second, armour) or a measure of several lines that is not a total.</summary>
    /// CLAUDE-CHOICE(or-group-no-tier-miss): an OR group (round 154) goes by no key, so it never puts a listing below his tier (gold-tier-miss), though one of
    /// its lines is gold or Exact | IMPLIES: a listing with the group's other line is not "below your tier" on the line it does not have.
    static string? KeyOf(Measure m) =>
        m.AnyOf is not null || m.Figure.Length > 0 ? null : m.Pseudo.Length > 0 ? m.Pseudo[(m.Pseudo.IndexOf('.') + 1)..] : m.Keys.Count == 1 ? m.Keys.Keys.First() : null;

    /// <summary>
    /// The least a total must reach to be of his lines' tiers (gold-tier-miss): each of his lines in it at its tier's least roll on the stat's ladder for
    /// his base, times its weight in the total. Null when a line of it has no tier known (an implicit, a line no ladder knows): the total is then judged by
    /// its band verdict.
    /// CLAUDE-CHOICE(total-tier-floor): a resistance total standing in for his gold resistance lines is of his tier when it reaches the sum of those lines'
    /// tiers' least rolls - his ring's +37% Cold Resistance (T2, 36-40) asks a total of 36 | IMPLIES: a listing's 35 from one line, or from two lower lines,
    /// is below his tier; 36 to 40 is his tier even where the 5% band shows the row "worse" (a 36 against his 40).
    /// CLAUDE-CHOICE(floor-from-the-copy): a line's least roll is the range the game printed on his copied item ("+26(26-30)% to Fire Resistance") when
    /// it has one, the ladder's only when it has none (a made item) | IMPLIES: VERIFIED on the Gale Ward fixture - the ladder's "Tier 4" fire and lightning
    /// resistance start at 31 where his copy says 26, which asked 62 of a 56 total.
    /// </summary>
    static double? TierFloor(Measure m, TradeItem item, Settings settings, IReadOnlyList<string>? tags, Engine e)
    {
        if (m.Keys.Count == 0 || tags is null || e.ModTiers is null) return null;
        var mods = item.Mods.Where(x => x.StatId != null && m.Keys.ContainsKey(x.StatKey) && Counted(m, x, settings)).ToList();
        if (mods.Count == 0) return null;
        double sum = 0;
        foreach (var x in mods)
        {
            if (x.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted") || x.Tiers is not [{ Number: > 0 } stated]) return null;
            if (stated.Min is { } least)
            {
                sum += Math.Min(least, stated.Max ?? least) * m.Keys[x.StatKey];
                continue;
            }
            var ladder = e.ModTiers.TiersFor(tags, item.BaseType, x.StatKey);
            var tier = ladder?.FirstOrDefault(t => stated.Name.Length > 0 && string.Equals(t.Name, stated.Name, StringComparison.OrdinalIgnoreCase))
                       ?? ladder?.FirstOrDefault(t => t.Number == stated.Number);
            if (tier is null) return null;
            sum += Math.Min(tier.Min, tier.Max) * m.Keys[x.StatKey];
        }
        return sum;
    }

    /// <summary>
    /// One measure's verdict, band a share (0.05 for 5%): "better" when theirs is above yours x (1 + band), "worse" when below yours x (1 - band),
    /// "as good" otherwise.
    /// CLAUDE-CHOICE(missing-line): a listing without the measured line or figure counts as 0 on it (so "worse"); a measure the item itself has no
    /// value on (none, or 0) is shown but not judged.
    /// </summary>
    public static string Verdict(double? theirs, double? yours, double band)
    {
        if (yours is not { } y || y <= 0) return "";
        var t = theirs ?? 0;
        return t > y * (1 + band) ? BetterVerdict : t < y * (1 - band) ? WorseVerdict : AsGoodVerdict;
    }

    /// <summary>yourOptions: the item's price choices, so its gold and silver lines are counted as its page's stars show them (F10: a made item with its item
    /// level unticked); null, the defaults. A listing's lines are judged at its own item level.</summary>
    public static List<Graded> Grade(PriceResult result, TradeItem item, Engine e, PriceOptions? yourOptions = null)
    {
        var s = e.Settings;
        var band = s.Pricing.AsGoodPercent / 100.0;
        var about = About(s);
        // With Greater Iron Runes (PriceOptions.IronRunes), his item and each listing alike, so they are compared like with like (iron-runes-both-sides).
        var iron = yourOptions?.IronRunes == true;
        var yours = result.Measures.Select(m => (Measure: m, Value: m.Set ?? Value(m, item, s, iron))).ToList();
        // Dillon 12-12 11:01 UTC: "for weapons, DPS is like everything. So when we're saying items are better than yours, it doesn't really matter if their
        // individual rows are better than yours. Which one has the higher DPS is kind of the bigger deal with it all. What that DPS is made up of, how much
        // physical and how much elemental is important, but ultimately speaking, it has to have that."
        // CLAUDE-CHOICE(weapon-dps-decides): on a weapon with attack damage the total damage per second alone puts a listing in its group - above yours by
        // more than the band, Better; below by more, Worse; within it, About as good. Its other rows (physical, elemental, each line, the silver count) and
        // its gold lines are still shown with their verdicts but never move it | IMPLIES: a listing with more gold-star lines and less damage is Worse than
        // yours; a wand or a staff (no attack damage), and a weapon whose damage boxes he emptied, are grouped by their rows as before.
        var mineDps = item.IsWeapon ? RuneAdjust.AsSite(item, s.IgnoreRunes, iron).Dps : 0;
        var byDps = mineDps > 0 && yours.Any(y => y.Measure.Figure is "dps" or "pdps" or "edps");
        if (byDps && yours.All(y => y.Measure.Figure != "dps"))
        {
            // Round 89 (Dillon 12-20 04:11 UTC: "I've already selected the numbers I want to compare it against."): with a number picked in his Physical
            // DPS or Elemental DPS box and none in his DPS box, the total that decides the group is his boxes' numbers added up - the item's own on the
            // same basis where a box is not set - and the listings' totals are counted on that basis too.
            // CLAUDE-CHOICE(total-from-boxes): his total is his physical box (or his item's physical on the boxes' basis) plus his elemental box (or his
            // item's elemental on it) | IMPLIES: a 606 physical box on his maul (with runes, 20%) and its 61 elemental make a 667 total, as his DPS box shows.
            var basis = yours.Where(y => y.Measure.Figure is "pdps" or "edps" && y.Measure.Basis.Length > 0).Select(y => y.Measure.Basis).FirstOrDefault() ?? "";
            var total = new Measure(TotalDpsName, new Dictionary<string, double>(), "dps") { Basis = basis };
            var totalMine = mineDps;
            if (yours.Any(y => y.Measure.Figure is "pdps" or "edps" && y.Measure.Set is not null))
            {
                double Part(string figure) => yours.FirstOrDefault(y => y.Measure.Figure == figure).Value
                                              ?? Value(new Measure("", new Dictionary<string, double>(), figure) { Basis = basis }, item, s, iron) ?? 0;
                totalMine = Part("pdps") + Part("edps");
            }
            else if (basis.Length > 0) totalMine = Value(total, item, s, iron) ?? mineDps;
            yours.Insert(0, (total, totalMine));
        }
        // The total that decides the group, as its row shows it: his DPS box when he set one (DpsChange is measured from it).
        if (byDps && yours.FirstOrDefault(y => y.Measure?.Figure == "dps").Value is { } shownDps && shownDps > 0) mineDps = shownDps;
        // Searched as a normal item (searched-as-normal), its stars are no part of the comparison: the listings have no modifiers.
        // Round 60: a Waystone's listings are grouped by its three numbers alone (Dillon 12-17 00:42 UTC: "the rest of them don't matter"); round 64: a
        // tablet's by its lines, none of which has a star.
        var mineStars = result.Kind is "waystone" or "tablet" || ItemPricer.AsNormal(item, yourOptions ?? PriceOptions.Default) ? null : ByStar(item, e, yourOptions ?? PriceOptions.Default, yours: true);
        var silver = new Measure(SilverMeasureName, new Dictionary<string, double>());
        // The gold lines his item has because it is priced by itself, which the listings' lines of the same stats count beside (gold-counts-same-lines).
        var sharedGold = mineStars is not null && yourOptions?.OneItem == true ? mineStars[Stars.Gold].Select(x => x.Key).ToHashSet(StringComparer.Ordinal) : null;
        // tier-verdict (Dillon 12-15 18:30 UTC, in the summary above): each modifier line's tier on his side, and the stat's ladder on his base - one
        // yardstick for him and every listing.
        var tags = e.Names.Tags(item.BaseType);
        var ladders = yours.Select(y => IsLine(y.Measure) && tags != null && e.ModTiers != null
            ? e.ModTiers.TiersFor(tags, item.BaseType, y.Measure.Keys.Keys.First()) : null).ToList();
        var yourTiers = yours.Select((y, i) => TierOn(y.Measure, item, s, iron, ladders[i])).ToList();
        // gold-tier-miss, round 74 (Dillon 12-18 06:49 UTC: "You're allowing things that are as good as mine, especially when I'm clicking exact, to be not
        // of the same tier. ... if what you're averaging is pushing something into a different tier, that's relevant. So if you're going to put something
        // as good as mine, and it's a gold star thing, it needs to be of that tier."): the measures a listing must reach his tier on - his gold-star lines
        // (the card's gold, ByStar), the resistance totals standing in for his gold resistance lines, and every line or total he pressed Exact on.
        // CLAUDE'S READING (not his words): "a gold star thing" is one of his gold-star lines; "of that tier" is a tier as good as his or better.
        var goldKeys = mineStars?[Stars.Gold].Select(x => x.Key).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        var mustReach = yours.Select(y => KeyOf(y.Measure) is { } k && (goldKeys.Contains(k) || yourOptions?.IsExact(k) == true)).ToList();
        var floors = yours.Select((y, i) => mustReach[i] && !IsLine(y.Measure) ? TierFloor(y.Measure, item, s, tags, e) : null).ToList();
        // Round 154: an OR group's lines, each with his number (its Set - the floor it is searched at - when his item has none), its ladder and his tier, as
        // the line would be measured alone; null for a measure that is no OR group.
        var anyOf = yours.Select(y => y.Measure.AnyOf?.Select(x =>
        {
            var ladder = IsLine(x) && tags != null && e.ModTiers != null ? e.ModTiers.TiersFor(tags, item.BaseType, x.Keys.Keys.First()) : null;
            return (Measure: x, Mine: x.Set ?? Value(x, item, s, iron), Ladder: ladder, Tier: TierOn(x, item, s, iron, ladder));
        }).ToList()).ToList();
        // One line's row on one listing: by the band, or by the two tiers when both are known.
        Row Judged(Measure m, double? mine, int? yourTier, IReadOnlyList<ModTiers.Tier>? ladder, TradeItem listing)
        {
            var theirs = Value(m, listing, s, iron);
            var verdict = Verdict(theirs, mine, band);
            // CLAUDE-CHOICE(no-tier-by-number): a line whose tier is not known on one side (a line the site names no tier for and no ladder knows, an
            // implicit) is judged by its number within the band as before; a listing without the line is still worse (missing-line) | IMPLIES: only
            // the lines with a tier on both sides change verdict in round 50.
            if (verdict.Length > 0 && theirs is > 0 && yourTier is { } ty && TierOn(m, listing, s, iron, ladder) is { } tt)
                return new Row(m, theirs, mine, tt < ty ? BetterVerdict : tt > ty ? WorseVerdict : AsGoodVerdict) { TierTheirs = tt, TierYours = ty };
            return new Row(m, theirs, mine, verdict);
        }
        static int Rank(string verdict) => verdict switch { BetterVerdict => 3, AsGoodVerdict => 2, WorseVerdict => 1, _ => 0 };
        var graded = new List<Graded>();
        foreach (var l in result.Listings)
        {
            var rows = new List<Row>();
            for (var i = 0; i < yours.Count; i++)
            {
                var (m, mine) = yours[i];
                if (anyOf[i] is { Count: > 0 } lines)
                {
                    // Round 154 (the lead's design from Dillon 01-02's "I'd love to build in a way to do ORs"): the group is one measure, judged on the best of
                    // its lines the listing has, each judged as that line alone; a listing with none of them is worse on it (missing-line).
                    // CLAUDE-CHOICE(or-best-first-on-tie): of two lines with the same verdict, the one the listing has, then the group's first | IMPLIES: the
                    // card names the line it was judged on, the earlier one of the group when both are as good.
                    var best = lines.Select(x => Judged(x.Measure, x.Mine, x.Tier, x.Ladder, l.Item)).OrderByDescending(r => Rank(r.Verdict))
                        .ThenByDescending(r => r.Theirs is > 0).First();
                    rows.Add(best with { Measure = m, Via = best.Measure });
                    continue;
                }
                rows.Add(Judged(m, mine, yourTiers[i], ladders[i], l.Item));
            }
            // T55 (Dillon 12-07 15:48 UTC: "maybe like I think the idea of it just maybe counting how many silver star stats, so like that becomes one of the
            // elements that can be better or worse"): the silver-star lines counted, more better, fewer worse, the same as good - shown, never searched.
            // CLAUDE-CHOICE(silver-count-exact): the count is judged by more or fewer, not by the asGoodPercent band (a count of 1 against 2 is worse, and
            // 0 against 0 as good) | IMPLIES: an item with no silver line makes every listing with one "better" on this measure.
            var theirStars = mineStars is null ? null : ByStar(l.Item, e, PriceOptions.Default, shared: sharedGold);
            if (mineStars is not null && theirStars is not null)
            {
                double theirSilver = theirStars[Stars.Silver].Count, mySilver = mineStars[Stars.Silver].Count;
                rows.Add(new Row(silver, theirSilver, mySilver, theirSilver > mySilver ? BetterVerdict : theirSilver < mySilver ? WorseVerdict : AsGoodVerdict));
            }
            var better = rows.Count(r => r.Verdict == BetterVerdict);
            var asGood = rows.Count(r => r.Verdict == AsGoodVerdict);
            var worse = rows.Count(r => r.Verdict == WorseVerdict);
            // worse-needs-most (the summary above). CLAUDE-CHOICE(silver-even-holds-nothing): the silver-star count's "as good" (the same count - 0 against 0
            // most often) does not hold a listing out of Worse; its better and worse count as before | IMPLIES: his one checked line a tier below is Worse
            // with the silver row beside it, as his "if I've only checked one modifier" asks.
            var holding = rows.Count(r => r.Verdict == AsGoodVerdict && !ReferenceEquals(r.Measure, silver));
            var group = better > worse ? Better : worse > better + holding ? Worse : about;
            var dpsRow = byDps ? rows.FirstOrDefault(r => r.Measure.Figure == "dps") : null;
            if (dpsRow is not null) group = dpsRow.Verdict == BetterVerdict ? Better : dpsRow.Verdict == WorseVerdict ? Worse : about;
            // gold-tier-miss: a line judged by its tier is below his when its tier is lower; a total with a tier floor when it is under the floor; any other
            // one (no tier known on a side, a missing line) when its verdict is worse.
            var below = new List<string>();
            for (var i = 0; i < yours.Count; i++)
            {
                if (!mustReach[i] || yours[i].Value is not { } mineValue || mineValue <= 0) continue;
                var r = rows[i];
                if (r.ByTier ? r.TierTheirs > r.TierYours : floors[i] is { } floor ? (r.Theirs ?? 0) < floor - 0.01 : r.Verdict == WorseVerdict)
                    below.Add(r.ByTier ? $"{r.Measure.Name}: T{r.TierTheirs}, yours T{r.TierYours}"
                        : floors[i] is { } f ? $"{r.Measure.Name}: {Num(r.Theirs)}, your tier from {Num(f)}"
                        : $"{r.Measure.Name}: {Num(r.Theirs)}, yours {Num(r.Yours)}");
            }
            // CLAUDE-CHOICE(gold-tier-miss-wins): below his tier on any of them puts the listing in Worse than yours, whatever its other rows (round 50's
            // worse-needs-most and his 12-15 "if I've checked 2 modifiers and, like, one modifier is lower and, like, a tier below, then it's, like, about as
            // good" now hold only for lines that are neither gold nor Exact) and whatever its gold-star count; a weapon whose damage per second is better by
            // more than the band stays Better (weapon-dps-decides) | IMPLIES: his ring's listing with a T3 "Adds 10 to 19" is Worse though its resistance is
            // as good and it has a silver line more; a listing with an extra gold line and one of his a tier below is Worse, not Better.
            if (below.Count > 0 && dpsRow?.Verdict != BetterVerdict) group = Worse;
            // T54 (Dillon 12-07 15:48 UTC: "items that also possess more gold star modifiers should also be put as better than yours"): more gold-star lines
            // than the item is Better than yours whatever its other measures; its card names the gold lines the item has no gold line of.
            int goldTheirs = -1, goldYours = -1;
            List<string> extra = [];
            var byGold = false;
            if (mineStars is not null && theirStars is not null)
            {
                goldTheirs = theirStars[Stars.Gold].Count;
                goldYours = mineStars[Stars.Gold].Count;
                var mineKeys = mineStars[Stars.Gold].Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
                extra = theirStars[Stars.Gold].Where(x => !mineKeys.Contains(x.Key)).Select(x => x.Text).ToList();
                if (goldTheirs > goldYours && dpsRow is null && below.Count == 0)
                {
                    byGold = group != Better;
                    group = Better;
                }
            }
            graded.Add(new Graded(l, l.Price is { } price ? e.ToExalted(price) : null, rows, better, asGood, worse, group)
            {
                GoldTheirs = goldTheirs, GoldYours = goldYours, ExtraGold = extra, BetterByGold = byGold,
                DpsChange = dpsRow is null ? null : ((dpsRow.Theirs ?? 0) / mineDps - 1) * 100,
                BelowYourTier = below,
            });
        }
        return graded;
    }

    static string Num(double? v) => v is { } x ? x.ToString("0.##", CultureInfo.InvariantCulture) : "none";
}

/// <summary>
/// An item's numbers without its runes. Dillon 12-05 21:26: runes "that like boost armor plus 20% ... or like give resistances, and I want to make
/// sure we're not looking at that when we're pricing items". A rune's "#% increased X" adds to the item's own local "increased X", and quality multiplies
/// apart from both: VERIFIED 12-12 on his own copies - Vile Robe 889 energy shield at 20% quality, 151% own + 36% rune, +87, gives its base's 171 only so;
/// Engraved Crossbow 85-255 at 9% quality, 160% own, gives its base's 30-90 only so (quality added to the increases gave 31.6-94.8). So without the rune the
/// number is value x (100 + own) / (100 + own + rune); until then quality was added in with the increases.
/// A rune's "Adds # to # (Fire|Cold|Lightning) Damage" comes off elemental damage per second at the weapon's attack speed.
/// </summary>
public static partial class RuneAdjust
{
    public sealed record Numbers(double? Pdps, double? Edps, double? Armour, double? Evasion, double? EnergyShield)
    {
        public double Dps => (Pdps ?? 0) + (Edps ?? 0);
    }

    [GeneratedRegex(@"^Adds .* (Fire|Cold|Lightning) Damage", RegexOptions.IgnoreCase)] private static partial Regex AddedElemental();

    /// <summary>A line that raises the item's own damage or defences: "71% increased Armour", "36% increased Armour, Evasion and Energy Shield", "121%
    /// increased Physical Damage" - not "20% increased Energy Shield Recharge Rate".</summary>
    [GeneratedRegex(@"^[+-]?[\d.]+% increased (?<what>Physical Damage|(?:(?:Armour|Evasion Rating|Evasion|Energy Shield)(?:, and |, | and |$))+)$", RegexOptions.IgnoreCase)]
    private static partial Regex LocalIncrease();

    static double Increased(IEnumerable<ItemMod> mods, string what) =>
        mods.Where(m => LocalIncrease().Match(m.Text) is { Success: true } x && x.Groups["what"].Value.Contains(what, StringComparison.OrdinalIgnoreCase)).Sum(m => m.Value ?? 0);

    /// <summary>The item's own affix lines (its runes, implicits and enchants apart).</summary>
    static List<ItemMod> OwnLines(TradeItem item) => item.Mods.Where(m => m.Kind is "explicit" or "fractured" or "desecrated" or "crafted").ToList();

    /// <summary>
    /// The quality the trade site counts an item's figures at: its filters say of Armour, Evasion and Energy Shield "Includes base value, local modifiers, and
    /// maximum quality" (VERIFIED 12-12, data/cache/trade-filters.json - the site's own words; and Woe Corona, 576 in the game, 691 on the site).
    /// CLAUDE-CHOICE(site-quality): 20%, or the item's own when it is higher; a corrupted or mirrored item keeps its own, as no quality can be added to it
    /// (how Exiled Exchange 2 counts them too) | HYPOTHESIS for physical damage, which the filter list says nothing about: counted the same way, as Exiled
    /// Exchange 2 does.
    /// </summary>
    static int SiteQuality(TradeItem item) => item.Corrupted || item.Mirrored ? item.Quality : Math.Max(20, item.Quality);

    /// <summary>
    /// The item's numbers as the trade site counts them, so his item and a listing are compared like with like: a listing's (and a stash item's) are the
    /// site's already (TradeItem.SiteFigures); a copied item's are raised from its own quality to the site's. Elemental damage has no quality in it.
    /// CLAUDE-CHOICE(site-figures): the search, the "At least" boxes' starting numbers and the listing cards use these; the item's own page still shows what
    /// the game shows | IMPLIES: a copied 1180 armour at no quality is searched and compared as 1416 (90% of it: 1274), where it was searched as 1062 and found
    /// items worse than it.
    /// </summary>
    public static Numbers AsSite(TradeItem item, bool withoutRunes, bool ironRunes = false)
    {
        var n = ironRunes ? WithIronRunes(item) : Of(item, withoutRunes);
        var more = (100.0 + SiteQuality(item)) / (100 + item.Quality);
        return !RaisedToSite(item) ? n : n with { Pdps = n.Pdps * more, Armour = n.Armour * more, Evasion = n.Evasion * more, EnergyShield = n.EnergyShield * more };
    }

    /// <summary>True when the site counts this copied item's physical damage and defences higher than its copy shows them (its quality is below 20%).</summary>
    public static bool RaisedToSite(TradeItem item) => !item.SiteFigures && SiteQuality(item) > item.Quality;

    /// <summary>A line that adds damage to a weapon's hits: "Adds 10 to 18 Physical Damage", "Adds 3 to 51 Lightning Damage".</summary>
    [GeneratedRegex(@"^Adds (?<lo>[\d.]+) to (?<hi>[\d.]+) (?<kind>Physical|Fire|Cold|Lightning|Chaos) Damage$", RegexOptions.IgnoreCase)] private static partial Regex AddedDamage();

    /// <summary>A weapon's own attack speed line: "12% increased Attack Speed".</summary>
    [GeneratedRegex(@"^\+?(?<v>[\d.]+)% increased Attack Speed$", RegexOptions.IgnoreCase)] private static partial Regex LocalAttackSpeed();

    /// <summary>
    /// A made weapon's damage per second, physical and elemental, as a copy of it would show them (round 115b): its base's damage (the game's files,
    /// WeaponInfo) with the damage its lines add, its physical hit times its own "increased Physical Damage" and, apart, its quality (as Of counts them),
    /// every part times its base's attacks a second raised by its "increased Attack Speed". Dillon 12-25 his time: "also i hand made anitem and dps phys
    /// dps and ele dps didnt get filled out can we makenit do that".
    /// Worked out as Path of Building (PoE2) works out a weapon (Classes/Item.lua, its weaponData - Dillon 12-25: "might be some insigh in path of
    /// building" / "on how calc"): each damage type's low and high end rounded after its increases, the attacks a second rounded to 2 places, each
    /// type's damage per second (low + high) / 2 x attacks a second.
    /// CLAUDE-CHOICE(made-weapon-figures): every line of the item counts (affixes, implicit, runes, corruption), as the game counts a weapon's own
    /// lines; a weapon's local "increased Fire / Cold / Lightning / Elemental Damage" (PoB's LocalFireDamage ...) is not counted | IMPLIES: the site's
    /// 20% quality is added after, as for a copy (AsSite). Null: no base numbers known, or no attacks a second.
    /// </summary>
    public static (double? Dps, double? Pdps, double? Edps, double Aps)? MadeWeapon(TradeItem item, PoE2PriceTool.GameFiles.WeaponInfo? weapon)
    {
        if (weapon is null || weapon.AttacksPerSecond <= 0) return null;
        var lines = item.Mods.Where(m => m.Kind != "pseudo").ToList();
        var added = lines.Select(m => AddedDamage().Match(m.Text)).Where(x => x.Success).ToList();
        var speed = lines.Select(m => LocalAttackSpeed().Match(m.Text)).Where(x => x.Success).Sum(x => double.Parse(x.Groups["v"].Value, CultureInfo.InvariantCulture));
        var aps = Math.Round(weapon.AttacksPerSecond * (1 + speed / 100), 2, MidpointRounding.AwayFromZero);
        var physicalMore = (1 + Increased(lines, "Physical Damage") / 100) * (1 + item.Quality / 100.0);
        double? pdps = null, edps = null, chaos = null;
        foreach (var kind in new[] { "Physical", "Fire", "Cold", "Lightning", "Chaos" })
        {
            double lo = weapon.Damage.Where(d => d.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)).Sum(d => d.Min), hi = weapon.Damage.Where(d => d.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)).Sum(d => d.Max);
            foreach (var x in added.Where(x => x.Groups["kind"].Value.Equals(kind, StringComparison.OrdinalIgnoreCase)))
            {
                lo += double.Parse(x.Groups["lo"].Value, CultureInfo.InvariantCulture);
                hi += double.Parse(x.Groups["hi"].Value, CultureInfo.InvariantCulture);
            }
            var more = kind == "Physical" ? physicalMore : 1;
            lo = Math.Round(lo * more, MidpointRounding.AwayFromZero);
            hi = Math.Round(hi * more, MidpointRounding.AwayFromZero);
            if (lo <= 0 || hi <= 0) continue;
            var perSecond = (lo + hi) / 2 * aps;
            if (kind == "Physical") pdps = perSecond;
            else if (kind == "Chaos") chaos = perSecond;
            else edps = (edps ?? 0) + perSecond;
        }
        double? dps = pdps is null && edps is null && chaos is null ? null : (pdps ?? 0) + (edps ?? 0) + (chaos ?? 0);
        return (dps, pdps, edps, aps);
    }

    /// <summary>
    /// A copied weapon's damage per second, physical and elemental, and its attacks a second, after he changes its lines on the price check (round 119).
    /// Dillon 12-28 00:08 UTC: "I swapped the attack speed numbers on this item that I copied, and then when I did so, it didn't change the DPS, even
    /// though the DPS would have changed because I lowered the attack speed. Can we fix this? So that it properly reflects it with the stats, instead of
    /// just using the one that was copied."
    /// `before` is the item as it was before his first change (the numbers its copy showed, the lines it had then), `now` the item with his lines.
    /// When the game's files' base (`known`) gives the copy's own numbers from its copied lines (MadeWeapon), the new numbers are MadeWeapon's from his
    /// lines - each end rounded as Path of Building does. Otherwise the base is worked back from the copy, as switch-base-figures does: its physical hit
    /// over its own multiplier, less the physical damage its lines add; its elemental and chaos hits less theirs; its attacks a second over its own
    /// speed increase. His lines are then put on that base.
    /// CLAUDE-CHOICE(copied-weapon-lines): the lines counted are MadeWeapon's - added damage, local increased Physical Damage, local increased Attack
    /// Speed, quality - and a weapon's local increased Fire / Cold / Lightning damage stays as copied | IMPLIES: changing such a line leaves elemental
    /// damage as it was; lines as copied give the copy's own numbers back. Null: no attacks a second.
    /// </summary>
    public static (double? Dps, double? Pdps, double? Edps, double Aps)? WeaponAfterLines(TradeItem before, TradeItem now, PoE2PriceTool.GameFiles.WeaponInfo? known)
    {
        if (before.AttacksPerSecond <= 0) return null;
        static bool Near(double? a, double? b) => a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 0.01;
        if (known is not null && MadeWeapon(before, known) is { } fromFiles && Near(fromFiles.Pdps, before.Pdps) && Near(fromFiles.Edps, before.Edps)
            && Math.Abs(fromFiles.Aps - before.AttacksPerSecond) < 0.005)
            return MadeWeapon(now, known);
        static List<ItemMod> Lines(TradeItem i) => i.Mods.Where(m => m.Kind != "pseudo").ToList();
        static double Speed(List<ItemMod> lines) =>
            lines.Select(m => LocalAttackSpeed().Match(m.Text)).Where(x => x.Success).Sum(x => double.Parse(x.Groups["v"].Value, CultureInfo.InvariantCulture));
        static double Added(List<ItemMod> lines, Func<string, bool> kind) =>
            lines.Select(m => AddedDamage().Match(m.Text)).Where(x => x.Success && kind(x.Groups["kind"].Value))
                .Sum(x => (double.Parse(x.Groups["lo"].Value, CultureInfo.InvariantCulture) + double.Parse(x.Groups["hi"].Value, CultureInfo.InvariantCulture)) / 2);
        static bool Physical(string k) => k.Equals("Physical", StringComparison.OrdinalIgnoreCase);
        static bool Chaos(string k) => k.Equals("Chaos", StringComparison.OrdinalIgnoreCase);
        static bool Elemental(string k) => !Physical(k) && !Chaos(k);
        var was = Lines(before);
        var next = Lines(now);
        var aps = Math.Round(before.AttacksPerSecond / (1 + Speed(was) / 100) * (1 + Speed(next) / 100), 2, MidpointRounding.AwayFromZero);
        var multiplierWas = (1 + Increased(was, "Physical Damage") / 100) * (1 + before.Quality / 100.0);
        var multiplierNow = (1 + Increased(next, "Physical Damage") / 100) * (1 + now.Quality / 100.0);
        var physicalBase = Math.Max(0, (before.Pdps ?? 0) / before.AttacksPerSecond / multiplierWas - Added(was, Physical));
        var physicalHit = (physicalBase + Added(next, Physical)) * multiplierNow;
        var elementalHit = Math.Max(0, (before.Edps ?? 0) / before.AttacksPerSecond - Added(was, Elemental)) + Added(next, Elemental);
        var chaosWas = before.Dps is { } all ? Math.Max(0, all - (before.Pdps ?? 0) - (before.Edps ?? 0)) : 0;
        var chaosHit = Math.Max(0, chaosWas / before.AttacksPerSecond - Added(was, Chaos)) + Added(next, Chaos);
        double? pdps = physicalHit > 0 ? physicalHit * aps : null, edps = elementalHit > 0 ? elementalHit * aps : null;
        var chaos = chaosHit * aps;
        double? dps = pdps is null && edps is null && chaos <= 0 ? null : (pdps ?? 0) + (edps ?? 0) + chaos;
        return (dps, pdps, edps, aps);
    }

    /// <summary>A flat defence line of the item's own: "+194 to Armour", "+28 to maximum Energy Shield".</summary>
    [GeneratedRegex(@"^\+?[\d.]+ to (?:maximum )?(?<what>Armour|Evasion Rating|Energy Shield)$", RegexOptions.IgnoreCase)] private static partial Regex LocalFlat();

    /// <summary>
    /// How much the item's own modifiers raise its defences over its base's, in percent: the base's is worked back from the number, its quality and its own
    /// lines (the app's copy of the bases is a patch behind), the average of the defences its base has. 0 when it has none.
    /// </summary>
    public static double DefenceRaise(TradeItem item)
    {
        var own = OwnLines(item);
        var n = Of(item, true);
        var quality = 1 + (item.SiteFigures ? SiteQuality(item) : item.Quality) / 100.0;
        var raises = new List<double>();
        foreach (var (value, increased, flat) in new[] { (n.Armour, "Armour", "Armour"), (n.Evasion, "Evasion", "Evasion Rating"), (n.EnergyShield, "Energy Shield", "Energy Shield") })
        {
            if (value is not { } v || v <= 0) continue;
            var plain = v / quality;
            var added = own.Where(m => LocalFlat().Match(m.Text) is { Success: true } x && x.Groups["what"].Value.Equals(flat, StringComparison.OrdinalIgnoreCase)).Sum(m => m.Value ?? 0);
            var ofBase = plain / (1 + Increased(own, increased) / 100) - added;
            if (ofBase >= 5) raises.Add(plain / ofBase - 1); // less: a defence its base does not have, given by a line alone
        }
        return raises.Count == 0 ? 0 : raises.Average() * 100;
    }

    /// <summary>
    /// An Iron Rune's "increased Physical Damage" on a martial weapon, by its tier (VERIFIED 12-05, RePoE's augments: Lesser 14, normal 16, Greater 18,
    /// Perfect 20). Dillon 12-05 22:46: "I want to evaluate like if I threw in 2 iron runes sort of thing."
    /// </summary>
    public static readonly IReadOnlyDictionary<string, double> IronRunePhysical = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["lesser"] = 14, ["normal"] = 16, ["greater"] = 18, ["perfect"] = 20,
    };

    /// <summary>
    /// A weapon's physical damage per second with `count` Iron Runes in place of the runes it has: its numbers without runes, then each Iron Rune's
    /// increased physical damage added to its own local increase (its quality multiplies apart, as in Of).
    /// </summary>
    public static double? PdpsWithIronRunes(TradeItem item, int count, double percent)
    {
        if (Of(item, true).Pdps is not { } pdps || pdps <= 0) return null;
        var other = Increased(OwnLines(item), "Physical Damage");
        return pdps * (100 + other + count * percent) / (100 + other);
    }

    /// <summary>
    /// What a Greater Iron Rune gives, the same on a martial weapon ("18% increased Physical Damage") and on armour ("18% increased Armour, Evasion and
    /// Energy Shield"): VERIFIED 12-15 in the 1.0 game files (data/cache/game-mods.json, built 12-14: Augment:Greater Iron Rune:Martial Weapon and
    /// :Armour); his Dire Fend's rune line is the same 18%. On a wand or a staff it gives Spell Damage, which no searched figure holds.
    /// </summary>
    public const double GreaterIronRune = 18;

    /// <summary>The item class of a base, for an item that carries no class of its own (a trade site listing, a stash item): Engine sets it once the item
    /// names are read (Engine.ClassOf). Null: only an item's own ItemClass is known.</summary>
    public static Func<string, string?>? ClassOfBase { get; set; }

    /// <summary>The item's class in lower case, for the socket counts: the one given, else the item's own, else its base's (ClassOfBase); "" when none is known.</summary>
    static string ClassWords(TradeItem item, string? itemClass) =>
        (itemClass is { Length: > 0 } given ? given : item.ItemClass.Length > 0 ? item.ItemClass : ClassOfBase?.Invoke(item.BaseType) ?? "").Trim().ToLowerInvariant();

    /// <summary>
    /// The sockets Artificer's Orbs can give an item of this class (socket-limits, below): 2 for a body armour or a two-handed weapon, 1 for another weapon
    /// or armour piece; null for a class that takes none, or none known.
    /// </summary>
    static int? OrbSockets(TradeItem item, string c)
    {
        if (c.Length == 0) return null;
        string[] none = ["ring", "amulet", "belt", "quiver", "jewel", "flask", "charm", "relic", "tablet", "waystone", "currency", "gem"];
        if (none.Any(c.Contains)) return null;
        string[] armour = ["body armour", "helmet", "glove", "boot", "shield", "buckler", "focus", "foci"];
        if (!item.IsWeapon && !armour.Any(c.Contains)) return null;
        string[] twoHand = ["two hand", "bow", "crossbow", "quarterstaff", "quarterstaves", "staff", "staves", "talisman", "body armour"];
        return twoHand.Any(c.Contains) ? 2 : 1;
    }

    /// <summary>
    /// The most rune sockets an item of this class can be given on the page (moved here from the price check page, MainWindow.PriceCheckEdit.cs, in round
    /// 115, so the pricing can count them too). Dillon 12-21 08:35 UTC: "there's not a place to add sockets on items that
    /// have sockets. So like I just copied a sword and I want to add some sockets to it ... To be honest, you should know how many sockets something can
    /// have. So ideally, it just remains an option, even if it at the moment doesn't have any sockets."
    /// The game's files the app reads (ItemClasses, bases.json, RePoE's base items) hold no socket limit, so the limit is by class:
    /// CLAUDE-CHOICE(socket-limits): body armours and two-handed weapons (bows, crossbows, quarterstaves, staves, talismans and the two-hand swords, axes
    /// and maces) 2, the other weapons and armour pieces 1, each with one more allowed for a corruption's or an exceptional base's extra socket (his
    /// logged copies show quarterstaves and crossbows with 3, sceptres and boots with 2); rings, amulets, belts, quivers, jewels, flasks and charms 0 |
    /// IMPLIES: a two-hand sword goes up to 3, a one-hand sword up to 2; an item that has more already keeps them.
    /// </summary>
    public static int SocketLimit(TradeItem item, string? itemClass = null)
    {
        var c = ClassWords(item, itemClass);
        if (c.Length == 0) return 0;
        return OrbSockets(item, c) is { } orbs ? Math.Max(item.Sockets, orbs + 1) : Math.Max(0, item.Sockets);
    }

    /// <summary>
    /// The rune sockets the Greater Iron Rune price fills (round 115): as many as Artificer's Orbs can give the item's class (OrbSockets), or its own when it
    /// has more, less the ones a socket-bound augment holds. Dillon 12-24 17:05 UTC: "Right now, I have to put in artificer orbs in an item in order for it
    /// to search with potentially runes going in it. Like, we know how many augmentation slots each item has. Can we make it so that that's there and I
    /// don't have to put in artificers to figure it out?"
    /// CLAUDE-CHOICE(iron-runes-orb-sockets): the class's Artificer's Orb count (2 or 1), not the one more a corruption or an exceptional base can add
    /// (socket-limits); a corrupted or mirrored item keeps its own sockets, as nothing can be added to it; a count he set on the page (the socket stepper,
    /// TradeItem.SocketsSet) is his. Round 115 CHANGES iron-runes-own-sockets (round 45: "full" was the sockets the item has, not the most its base could
    /// get) | IMPLIES: a body armour with no sockets is priced with 2 Greater Iron Runes, a one-hand sword with 1; every listing is counted the same way, by
    /// its class, so a listing with fewer sockets than its class can take is counted with as many; the search still asks for no sockets.
    /// </summary>
    public static int IronRuneSockets(TradeItem item, string? itemClass = null) =>
        item.SocketsSet || item.Corrupted || item.Mirrored ? item.OpenSockets : Math.Max(0, RuneSockets(item, itemClass) - item.BoundSockets);

    /// <summary>
    /// The rune sockets the item is counted with (round 115b): its own, or as many as Artificer's Orbs can give its class when it has fewer
    /// (iron-runes-orb-sockets); a corrupted or mirrored item, or a count he set on the page, its own. IronRuneSockets is this less the socket-bound
    /// ones; the price check's augment picker counts its open sockets from it (MainWindow.AugmentsOn).
    /// </summary>
    public static int RuneSockets(TradeItem item, string? itemClass = null) =>
        item.SocketsSet || item.Corrupted || item.Mirrored ? item.Sockets
            : OrbSockets(item, ClassWords(item, itemClass)) is { } orbs ? Math.Max(item.Sockets, orbs) : item.Sockets;

    /// <summary>
    /// Where the Greater Iron Rune price puts its runes, in words: "each of its 2 sockets", "its free socket", "each of the 2 sockets Artificer's Orbs
    /// give it", "each of 2 sockets (1 its own, 1 more from an Artificer's Orb)".
    /// </summary>
    public static string IronSocketWords(TradeItem item, string? itemClass = null)
    {
        var count = IronRuneSockets(item, itemClass);
        var own = item.OpenSockets;
        var added = Math.Max(0, count - own);
        if (added == 0)
            return item.BoundSockets > 0 ? count == 1 ? "its free socket" : $"each of its {count} free sockets" : count == 1 ? "its one socket" : $"each of its {count} sockets";
        if (own == 0) return count == 1 ? "the socket an Artificer's Orb gives it" : $"each of the {count} sockets Artificer's Orbs give it";
        return $"each of {count} sockets ({own} its own, {added} more from {(added == 1 ? "an Artificer's Orb" : "Artificer's Orbs")})";
    }

    /// <summary>
    /// The item's numbers as if each of its rune sockets held a Greater Iron Rune (Dillon 12-15 00:31 UTC: "It just calculates it as though it had the
    /// greater iron runes in it in it."): its numbers without its runes (Of), then each rune's 18% added to its own local increase - quality multiplies
    /// apart, as in Of. A listing is counted the same way.
    /// CLAUDE-CHOICE(iron-runes-own-sockets): "full" is the sockets the item has, not the most its base could get, less the ones a socket-bound augment
    /// holds (TradeItem.OpenSockets, round 58) | IMPLIES: a 1-socket shield gets one rune; a listing with more sockets is counted with more.
    /// Round 115 CHANGES it: the sockets are IronRuneSockets (iron-runes-orb-sockets) - with no sockets of its own, the ones Artificer's Orbs can give it.
    /// </summary>
    public static Numbers WithIronRunes(TradeItem item)
    {
        var n = Of(item, true);
        var count = IronRuneSockets(item);
        if (count == 0) return n;
        var own = OwnLines(item);
        double? Add(double? value, string what)
        {
            if (value is not { } v || v <= 0) return value;
            var other = Increased(own, what);
            return v * (100 + other + count * GreaterIronRune) / (100 + other);
        }
        return n with
        {
            Pdps = Add(n.Pdps, "Physical Damage"), Armour = Add(n.Armour, "Armour"), Evasion = Add(n.Evasion, "Evasion"), EnergyShield = Add(n.EnergyShield, "Energy Shield"),
        };
    }

    /// <summary>True when Greater Iron Runes change a figure the search compares: the item has rune sockets, or its class can be given them (IronRuneSockets,
    /// round 115), and physical damage or a defence.</summary>
    public static bool IronRunesChange(TradeItem item) =>
        IronRuneSockets(item) > 0 && Of(item, true) is var n && (n.Pdps is > 0 || n.Armour is > 0 || n.Evasion is > 0 || n.EnergyShield is > 0);

    public static Numbers Of(TradeItem item, bool withoutRunes)
    {
        var runes = withoutRunes ? item.Mods.Where(m => m.Kind == "rune").ToList() : [];
        if (runes.Count == 0) return new Numbers(item.Pdps, item.Edps, item.Armour, item.Evasion, item.EnergyShield);
        var own = OwnLines(item);
        double? Scale(double? value, string what)
        {
            if (value is null) return null;
            var rune = Increased(runes, what);
            if (rune == 0) return value;
            var other = Increased(own, what);
            return value * (100 + other) / (100 + other + rune);
        }
        var addedElemental = runes.Where(m => AddedElemental().IsMatch(m.Text)).Sum(m => m.Value ?? 0) * item.AttacksPerSecond;
        return new Numbers(
            Scale(item.Pdps, "Physical Damage"),
            item.Edps is { } edps ? Math.Max(0, edps - addedElemental) : null,
            Scale(item.Armour, "Armour"),
            Scale(item.Evasion, "Evasion"),
            Scale(item.EnergyShield, "Energy Shield"));
    }
}

/// <summary>
/// Prices one item. Anything the Currency Exchange trades: its rate. A unique: the same unique's listings (with its key lines from
/// unique-lines.json, when listed). Anything else is searched only if something on it matters - a notable affix, enough sockets, or weapon
/// damage - against listings of the same class (or base) with that much or more. The rest is catalogued with no search.
/// Prices are found fresh on every refresh (Dillon 12-05 21:26: "it just needs to reset each time because they're going to be drastically
/// different depending on how old the league is"); within one refresh an identical search is made once.
/// </summary>
public sealed class ItemPricer(Engine e)
{
    /// <summary>
    /// CLAUDE-CHOICE(drop-on-empty): a comparison that finds no listing is tried again without its least important line - the lowest in
    /// notable-affixes.json - at most twice, and the result says which lines were left out. An item with several of his lines is the one most
    /// likely to have no exact match (Dillon 12-05: "These are even better if they are in pairs").
    /// CLAUDE-CHOICE(pressed-keeps-lines): a search he pressed ("Search again with the ticked lines", PriceOptions.Pressed) is never stepped down: it
    /// searches every ticked line, and when nothing is listed it says so and asks him to untick one. Dillon 12-13 10:29 his time (a rare Bloodstone
    /// Amulet; only his own listing had all four ticked lines, so Life and then Rarity were dropped and came back unticked): "it keeps unselecting my
    /// mods when i press search why". The page still ticks exactly the lines its search used (Dillon 12-06 01:18: "you do want to check the boxes
    /// that are actually being used here"), now the same lines he ticked | IMPLIES: a pressed search with nothing listed shows no price, where the
    /// step-down showed the nearest; the first price on a copy still steps down.
    /// </summary>
    const int MaxDrops = 2;

    /// <summary>Whether a search that came back with this result is tried again without its last line (drop-on-empty, pressed-keeps-lines).</summary>
    public static bool StepsDown(PriceResult result, int linesLeft, int dropped, bool pressed) =>
        !pressed && result.Kind != "error" && result.Listed == 0 && linesLeft > 1 && dropped < MaxDrops;

    /// <summary>The words added to a pressed search that found nothing with every ticked line (pressed-keeps-lines).</summary>
    public const string NoneWithEveryTicked = "none listed with every ticked line - untick one to widen the search";

    readonly Dictionary<string, PriceResult> _thisRefresh = [];

    /// <summary>One part of a search: its stat filter, how it reads, the stat keys of the item's lines it covers, and what listings are measured on for it.
    /// OwnLeast: what a listing's own lines must add up to without its runes, on a total the site counts runes in (the function of that name).
    /// Group: Filter is a whole stat group of its own (round 132's "count" group of FlatAnyPart), sent beside the "and" group, not inside it (StatGroups).</summary>
    sealed record Part(JsonObject Filter, string What, IReadOnlyList<string> Keys, Measure Measure, double? OwnLeast = null, bool Group = false);

    /// <summary>How an item is priced: at once (Now), or by a search built from its parts, most important first; whether the search keeps to the
    /// item's base, and the figures (damage, defences) listings are measured on besides the parts.</summary>
    sealed record Plan(PriceResult? Now, string Kind, Func<IReadOnlyList<Part>, JsonObject>? Build, List<Part> Parts, string What,
        bool? MatchBase = null, List<Measure>? Figures = null, Dictionary<string, double>? OwnFigures = null, NotGroup? Not = null);

    public void BeginRefresh() => _thisRefresh.Clear();

    /// <summary>True when pricing this item needs no trade search. A Waystone needs none while the listings at hand settle it (WaystonePricer.Settled).</summary>
    public bool IsFree(TradeItem item) => IsFree(item, PriceOptions.Default);

    /// <summary>The same for a price with these choices (round 64: his shop's items are priced as the Price check page prices them).</summary>
    public bool IsFree(TradeItem item, PriceOptions o) => e.Waystones.Prices(item, o)
        ? e.Waystones.Settled(WaystoneStats.Of(item)!) is not null
        : e.Tablets.Prices(item, o) ? e.Tablets.IsFree(item, table: !o.OneItem) // round 80: a page's or tab's tablets by the table
        : MakePlan(item, o).Build is null;

    /// <summary>
    /// The item's notable lines. anyItemLevel: a made item whose item level he left unticked (PriceOptions.AnyItemLevel).
    /// CLAUDE-CHOICE(unticked-level-judging): with its item level unticked, the "Item level" button judges a made item's lines as if every tier could
    /// roll on it (the best tier allowed at item level 100, so every line is at or below it) - his "sometimes you don't care" read as "no item level
    /// keeps a line out".
    /// accurate: the silver-starred lines count too (PriceOptions.Accurate).
    /// oneItem: his starred lines follow Settings' tier limit alone (PriceOptions.OneItem, star-global-limit).
    /// The stars (config/stars.json) change the catalogue's lines: a line whose star for the item's class is "none" - or "silver" while not accurate - is
    /// taken out; a gold line (a silver one too, accurate) the catalogue did not give is added (NotableMatcher.Starred).
    /// CLAUDE-CHOICE(catalogue-is-gold): a line with no entry in stars.json is gold when the catalogue gives it on this item - his catalogue is the gold
    /// stars he "gave you ... earlier" (Dillon 12-06 10:00) | IMPLIES: "favourite search" with an empty stars.json searches exactly what it did before.
    /// CLAUDE-CHOICE(stars-everywhere): the stars count wherever the catalogue does (the price check, a stash item's price, the stash tabs' "Price check"
    /// run, the command line), the silver ones only where a price check asks for accurate | IMPLIES: a gold star can make a stash item searched that was
    /// "nothing notable" before.
    /// </summary>
    public NotableMatch Match(TradeItem item, bool asIs = false, bool normalized = false, bool anyItemLevel = false, bool accurate = false, IReadOnlySet<string>? exact = null,
        bool oneItem = false)
    {
        var itemClass = e.ClassOf(item);
        var options = MatchOptionsFor(item, asIs, normalized, anyItemLevel) with { Exact = exact };
        var raw = NotableMatcher.Match(e.Notable, e.Settings, item, itemClass, e.Stats, options);
        var book = Stars.Current();
        if (book.IsEmpty || itemClass is null) return raw;
        var why = new Dictionary<string, string>(raw.Skipped);
        var kept = new List<MatchedAffix>();
        foreach (var m in raw.Affixes)
        {
            var key = StatKeyOf(m.StatId);
            var star = EntryStar(book, itemClass, item, key);
            if (star == Stars.None || (star == Stars.Silver && !accurate))
            {
                why[key] = star == Stars.None ? "no star (stars.json: none)" : "a silver star: Accurate search adds it";
                continue;
            }
            kept.Add(m);
        }
        foreach (var key in item.Mods.Where(x => NotableMatcher.Counts(x, e.Settings) && x.StatId != null).Select(x => x.StatKey).Distinct())
        {
            if (kept.Any(m => StatKeyOf(m.StatId) == key)) continue;
            var star = EntryStar(book, itemClass, item, key);
            if (star != Stars.Gold && !(accurate && star == Stars.Silver)) continue;
            var lineWhy = new Dictionary<string, string>();
            if (NotableMatcher.Starred(item, key, star, e.Settings, e.Stats, oneItem ? options with { BestAllowed = null } : options, lineWhy) is { } added)
            {
                kept.Add(added);
                why.Remove(key);
            }
            else if (lineWhy.TryGetValue(key, out var reason)) why[key] = $"{star} star, but {reason}";
        }
        return raw with { Affixes = kept.DistinctBy(m => m.StatId).ToList(), Skipped = why };
    }

    /// <summary>The item's notable lines with a price's choices.</summary>
    public NotableMatch Match(TradeItem item, PriceOptions o) => Match(item, o.AsIs, o.Normalized, o.AnyItemLevel, o.Accurate, o.Exact, o.OneItem);

    MatchOptions MatchOptionsFor(TradeItem item, bool asIs, bool normalized, bool anyItemLevel)
    {
        var level = anyItemLevel ? AnyItemLevel : item.ItemLevel;
        var itemClass = e.ClassOf(item);
        int? Best(string statKey) => e.BestAllowed(item.BaseType, statKey, level, itemClass);
        return new MatchOptions(asIs, Best, Normalized: normalized);
    }

    /// <summary>
    /// The star stars.json gives one of the item's lines for its class, null when it gives none: the line's own entry, else the entry of a hybrid whose
    /// every line is on the item.
    /// CLAUDE-CHOICE(hybrid-star-on-item): a hybrid's star (set in the affix picker, by its whole text) counts for each of its lines on an item that has all
    /// of them, unless the line has an entry of its own | IMPLIES: an item with both lines from two separate one-line mods takes the hybrid's star too
    /// (a plain Ctrl+C cannot tell them apart).
    /// </summary>
    string? EntryStar(StarBook book, string? itemClass, TradeItem item, string statKey, bool ownEntry = true)
    {
        if (e.Stats.TextForKey(statKey) is not { } text) return null;
        if (ownEntry && book.Of(itemClass, text) is { } own) return own;
        var hybrids = book.HybridsOf(itemClass);
        if (hybrids.Count == 0) return null;
        var key = ModCategories.Key(text);
        var onItem = item.Mods.Where(x => NotableMatcher.Counts(x, e.Settings) && x.StatId != null)
            .Select(x => e.Stats.TextForKey(x.StatKey)).OfType<string>().Select(ModCategories.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (parts, star) in hybrids)
            if (parts.Contains(key) && parts.All(onItem.Contains)) return star;
        return null;
    }

    /// <summary>
    /// The star each of the item's lines that can count has, by stat key, for the price check page's star buttons: its stars.json entry, else gold when
    /// the catalogue gives it on this item (CLAUDE-CHOICE(catalogue-is-gold), at Match), else none. ItemClass: the class the stars are kept for (null
    /// when the item's class is not known: no star can be set).
    /// </summary>
    public (string? ItemClass, IReadOnlyDictionary<string, string> Stars) StarsOn(TradeItem item, PriceOptions o)
    {
        var itemClass = e.ClassOf(item);
        var stars = new Dictionary<string, string>(StringComparer.Ordinal);
        if (itemClass is null) return (null, stars);
        var catalogue = NotableMatcher.Match(e.Notable, e.Settings, item, itemClass, e.Stats, MatchOptionsFor(item, o.AsIs, o.Normalized, o.AnyItemLevel))
            .Affixes.Select(m => StatKeyOf(m.StatId)).ToHashSet(StringComparer.Ordinal);
        var book = Stars.Current();
        foreach (var mod in item.Mods)
            if (NotableMatcher.Counts(mod, e.Settings) && mod.StatId != null && !stars.ContainsKey(mod.StatKey))
                stars[mod.StatKey] = EntryStar(book, itemClass, item, mod.StatKey) ?? (catalogue.Contains(mod.StatKey) ? Stars.Gold : Stars.None);
        return (itemClass, stars);
    }

    /// <summary>
    /// The star one of the item's lines would show with no stars.json entry of its own (StarsOn without the line's entry): a hybrid's star that covers it,
    /// else gold when the catalogue gives it on this item, else none. The page's star click writes no entry when its next star is this one (S2).
    /// </summary>
    public string StarWithoutEntry(TradeItem item, PriceOptions o, string statKey)
    {
        var itemClass = e.ClassOf(item);
        if (itemClass is null) return Stars.None;
        if (EntryStar(Stars.Current(), itemClass, item, statKey, ownEntry: false) is { } hybrid) return hybrid;
        return NotableMatcher.Match(e.Notable, e.Settings, item, itemClass, e.Stats, MatchOptionsFor(item, o.AsIs, o.Normalized, o.AnyItemLevel))
            .Affixes.Any(m => StatKeyOf(m.StatId) == statKey) ? Stars.Gold : Stars.None;
    }

    Rate? ExchangeRate(TradeItem item) =>
        item.Rarity is "Unique" or "Rare" or "Magic" ? null : e.Rates.ByName(item.TypeLine) ?? e.Rates.ByName(item.BaseType);

    /// <summary>Prices an item; ownListingId is the item's own listing, when it has one, which its comparison leaves out.</summary>
    public async Task<PriceResult> PriceAsync(TradeItem item, CancellationToken ct = default, string? ownListingId = null, PriceOptions? options = null)
    {
        var o = options ?? PriceOptions.Default;
        // Round 60: a Waystone's price is its group's baseline (Monster Rarity, Effectiveness, Item Rarity), not its modifiers'.
        // CLAUDE-CHOICE(waystone-everywhere): also on a single price check (Ctrl+C) and a public tab's Waystones | IMPLIES: lines he ticks by hand on the
        // Price check page are searched as for any item.
        if (e.Waystones.Prices(item, o)) return await e.Waystones.PriceAsync(item, ct, o.OneItem);
        // Round 64: a tablet's price is what full ones with its lines go for (TabletPricer).
        // CLAUDE-CHOICE(tablet-everywhere): also on a single price check (Ctrl+C) and a public tab's tablets | IMPLIES: lines he ticks by hand on the Price check
        // page are searched as for any item, full ones only.
        if (e.Tablets.Prices(item, o)) return await e.Tablets.PriceAsync(item, ct, o.OneItem);
        var plan = MakePlan(item, o);
        return plan.Now ?? await SearchPriceAsync(item, o, plan, ownListingId, ct);
    }

    /// <summary>What a price check with these choices will search, before it runs - the ticks shown while it prices (Dillon 12-06 01:18: "you need
    /// to check the boxes that you included").</summary>
    public PlannedSearch Planned(TradeItem item, PriceOptions o)
    {
        if (e.Waystones.Prices(item, o)) return new PlannedSearch("waystone", [], null);
        if (e.Tablets.Prices(item, o))
            return new PlannedSearch(TabletStats.IsSpent(item) ? "not-full" : "tablet", [], null);
        var plan = MakePlan(item, o);
        return plan.Build is null
            ? new PlannedSearch(plan.Kind, [], null)
            : new PlannedSearch(plan.Kind, plan.Parts.SelectMany(p => p.Keys).Distinct().ToList(), plan.MatchBase, plan.OwnFigures)
            {
                Not = plan.Not, Measures = plan.Parts.Select(p => p.Measure).Concat(plan.Figures ?? []).ToList(),
            };
    }

    /// <summary>The trade query a price check with these choices sends first (every part, before any is dropped) and what it says it compares; null
    /// when it needs no search. Builds the query only - nothing is sent (the command line's "query" check).</summary>
    public (string Kind, JsonObject? Query, string What) PlannedQuery(TradeItem item, PriceOptions o)
    {
        var plan = MakePlan(item, o);
        return (plan.Kind, plan.Build?.Invoke(plan.Parts),
            string.Join("; ", new[] { plan.What }.Concat(plan.Parts.Select(p => p.What)).Where(w => w.Length > 0)));
    }

    /// <summary>The lines a price check compares, as the catalogue picks them (with "as is", normalized or tier floors) and his ticks change them.</summary>
    public List<MatchedAffix> ComparedLines(TradeItem item, PriceOptions o)
    {
        o = o.WithOrKeys(); // round 154: an OR group's lines as their group's box has them
        var lines = Match(item, o).Affixes.Where(m => o.Remove is null || !o.Remove.Contains(NotableMatcher.TickKeyOf(m.StatId))).ToList();
        // res-line-own: his own resistance line leaves the catalogue's total it was counted in, and is compared as itself.
        if (o.ResOwn is { Count: > 0 } ownRes) lines.RemoveAll(m => m.Pseudo is not null && ownRes.Contains(StatKeyOf(m.StatId)));
        if ((o.Add ?? Enumerable.Empty<string>()).Concat(o.ResOwn ?? Enumerable.Empty<string>()).Distinct().ToList() is { Count: > 0 } add)
            foreach (var key in add)
                if (lines.All(m => StatKeyOf(m.StatId) != key) && NotableMatcher.Single(item, key, e.Settings, e.Stats, o.AsIs, o.Normalized, o.Exact) is { } added) lines.Add(added);
        // His augments and corruptions (NotableMatcher.HandAdded), each by its own id, beside any line of the same stat.
        foreach (var hand in NotableMatcher.HandAdded(item, e.Settings, e.Stats, o))
            if (lines.All(m => m.StatId != hand.StatId)) lines.Add(hand);
        // Searched as a normal item, its own modifiers are no part of the search (searched-as-normal).
        if (AsNormal(item, o)) lines.RemoveAll(m => !m.OwnKind);
        return lines;
    }

    /// <summary>The rarity a search keeps to, as the trade site's filter names it: his pick (PriceOptions.Rarity), else the item's own; "nonunique" for any.</summary>
    public static string SearchedRarity(TradeItem item, PriceOptions o) => o.Rarity switch
    {
        "normal" or "magic" or "rare" => o.Rarity,
        "any" => "nonunique",
        _ => item.Rarity switch { "Normal" => "normal", "Magic" => "magic", "Rare" => "rare", _ => "nonunique" },
    };

    /// <summary>
    /// A copied or stash item's item level box put into its search: ticked (or left as it starts, StartsWithLevel), the search asks "item level at least"
    /// its number - his, or the item's own until he types one; unticked, it asks none. The item itself keeps its own level, which its tiers are judged by.
    /// </summary>
    public PriceOptions WithLevel(TradeItem item, PriceOptions o, bool? ticked, int? typed) => o with
    {
        MinItemLevel = ticked ?? StartsWithLevel(item, o) ? typed ?? (item.ItemLevel > 0 ? item.ItemLevel : null) : null,
        LevelAsked = ticked == true,
    };

    /// <summary>
    /// CLAUDE-CHOICE(level-starts-on-normal): the item level box starts ticked, at the item's own level, when a piece of gear is searched as a normal item
    /// (his 12-12: "that's all that matters with the thing that I have up"), and unticked on a magic or rare search | IMPLIES: a normal base's price is of
    /// bases of its level or higher, not of any level; a magic or rare item's search is as before until he ticks it. The stash tabs' estimates are
    /// unchanged (they ask no item level).
    /// CLAUDE-CHOICE(level-gear-only): gear = the classes New item makes bases of (EquipmentBases) | IMPLIES: a waystone, a tablet or a relic starts unticked.
    /// </summary>
    public bool StartsWithLevel(TradeItem item, PriceOptions o) =>
        item.ItemLevel > 0 && SearchedRarity(item, o) == "normal" && e.ClassOf(item) is { } c && EquipmentBases.IsGear(c);

    /// <summary>
    /// True when a magic or rare item is searched as a normal one (his pick).
    /// CLAUDE-CHOICE(searched-as-normal): a normal item has no modifiers, so its lines, their totals and the damage and defences they give stay out of that
    /// search; it asks the base, and whatever he typed in a box or added as a pseudo modifier | IMPLIES: "Normal" on a rare prices its plain base.
    /// </summary>
    /// A normal item that carries a line he added (a made item turned Normal after a line was put on it) is searched the same way: no normal item has the line,
    /// so a search asking it finds nothing (12-12 19:23, the made Ritual Dagger turned Normal with its "135% increased Physical Damage").
    /// CLAUDE-CHOICE(normal-holds-added-lines): his added line stays on the page, greyed and held as on a rare searched as Normal, until he takes it off or picks
    /// Magic or Rare | IMPLIES: a copied normal item's own lines are searched as before (only lines he added are held).
    public static bool AsNormal(TradeItem item, PriceOptions o) => SearchedRarity(item, o) == "normal"
        && (item.Rarity is "Magic" or "Rare" || (item.Rarity == "Normal" && item.Mods.Any(m => m.ByYou && m.Kind is "explicit" or "fractured" or "desecrated" or "crafted")));

    /// <summary>A defensive item's two sums: how much its own modifiers raise its defences over its base, in percent, and its elemental and chaos resistances.</summary>
    public sealed record DefenceBlock(double Raised, double Resistances)
    {
        public double Score => Raised + Resistances;
    }

    /// <summary>
    /// The defences and resistances of an item whose catalogue entry counts them (notable-affixes.json "countDefences"), null for any other. Dillon 12-12 11:18
    /// UTC, of two body armours in his tab: "they're being ignored because you're under the belief there's like nothing valuable about them. I mean, inherently
    /// for defense, like a high total of defenses plus resistances is what makes a defensive body armor valuable."
    /// The cause (VERIFIED in the code and his settings.json): a line counts only at the best tier its item level allows ("Item level"), and an armour piece's
    /// own defences never counted by themselves, as a weapon's damage does.
    /// CLAUDE-CHOICE(defence-block-classes): body armours, by those words, and shields, by his 12-05 22:20 "The most important thing with shields is just high
    /// armor ... plus resistances are what people want" | IMPLIES: helmets, gloves and boots are judged by their lines as before ("countDefences" in the file
    /// turns it on for any entry).
    /// </summary>
    public DefenceBlock? BlockOf(TradeItem item)
    {
        if (item.Rarity is not ("Magic" or "Rare") || !item.HasDefences) return null;
        var itemClass = e.ClassOf(item);
        if (!e.Notable.Items.Any(x => x.CountDefences && NotableMatcher.Covers(x, item, itemClass))) return null;
        return new DefenceBlock(RuneAdjust.DefenceRaise(item), ResistanceTotals.Sum(id => ResistanceSum(item, id) ?? 0));
    }

    /// <summary>True when an item searched for its defences and resistances together asks this resistance total.</summary>
    public bool BlockAsks(TradeItem item, string totalId) => DefencesMatter(item, PriceOptions.Default) && ResistanceSum(item, totalId) is > 0;

    /// <summary>True when the item's defences and resistances together make it worth a search (Settings.DefenceBlockFloor).</summary>
    bool DefencesMatter(TradeItem item, PriceOptions o) => !AsNormal(item, o) && BlockOf(item) is { } block && block.Score >= e.Settings.DefenceBlockFloor;

    /// <summary>
    /// Each of the item's lines and what became of it in its price: used by the search, or left out and why ("tier ? (needs T2 or better)", "not in
    /// the catalogue for Wand", "hybrid (his: not the hybrid roll)", "below the least roll 2" ...). For the record of each check (Dillon 12-06 01:27:
    /// "track the errors that happen so that we can resolve them easier") and the price check page. One report per line, in the item's order.
    /// Any of the three prices can be null (settings.json's checkPrices runs only those listed); the first that ran - tier floor, normalized, as is -
    /// says the item's kind, as the price check runs them in that order.
    /// </summary>
    public List<LineReport> Report(TradeItem item, PriceOptions o, PriceResult? floor, PriceResult? asIs = null, PriceResult? normalized = null)
    {
        o = o.WithOrKeys(); // round 154: an OR group's lines as their group's box has them
        var itemClass = e.ClassOf(item);
        var match = Match(item, o);
        var catalogue = match.Affixes.Select(m => StatKeyOf(m.StatId)).ToHashSet();
        // The lines searched inside a total he ticked, with the total's name (Dillon 12-06 05:12: "search for total elemental resistance rather than to
        // search for the resistances individually").
        // T81: a resistance line searched inside its resistance total says so ("in the pseudo total (+#% total Elemental Resistance), in place of the line").
        var inTotal = new Dictionary<string, string>();
        foreach (var (t, ticked) in AskedTotals(item, o, ComparedLines(item, o)))
            foreach (var key in Weights(t).Keys.Where(k => o.ResOwn?.Contains(k) != true)) // res-line-own: searched on its own
                inTotal.TryAdd(key, ticked ? $"in the pseudo modifier you ticked ({TotalWords(t.Id)})" : $"in the pseudo total ({TotalWords(t.Id)}), in place of the line");
        // F3: a resistance line left out with the total he unticked says so.
        var offTotal = new Dictionary<string, string>();
        foreach (var t in TotalsLeftOff(item, o))
            foreach (var key in Weights(t).Keys) offTotal.TryAdd(key, $"its pseudo total ({TotalWords(t.Id)}) is unticked - resistances are searched only as their totals");
        // The first price that did not fail (one added on the page can fail after the first worked), else the first.
        var primary = new[] { floor, normalized, asIs }.FirstOrDefault(r => r is { Kind: not "error" }) ?? floor ?? normalized ?? asIs;
        var ran = new[] { (Name: "tier-floor", Result: floor), (Name: "normalized", Result: normalized), (Name: "as-is", Result: asIs) }
            .Where(x => x.Result is { Kind: not "error" }).Select(x => (x.Name, Used: x.Result!.Used.ToHashSet())).ToList();
        var leftOut = new[] { floor, normalized, asIs }.Where(r => r is not null).SelectMany(r => r!.LeftOut).ToHashSet();
        var covered = e.Notable.Items.Any(x => NotableMatcher.Covers(x, item, itemClass));
        var cls = itemClass ?? "this item's class";
        var unique = primary?.Kind == "unique";
        var asNormal = AsNormal(item, o);
        // His stars (config/stars.json) for the reasons: a line searched by its star says so.
        var book = Stars.Current();
        string? StarOf(string key) => itemClass is null || book.IsEmpty ? null : EntryStar(book, itemClass, item, key);
        var list = new List<LineReport>();
        foreach (var mod in item.Mods)
        {
            var key = NotableMatcher.TickKey(mod);
            var used = key.Length > 0 && ran.Any(r => r.Used.Contains(key));
            string why, only = "";
            if (used)
            {
                // A line he added by hand on the page (Dillon 12-06 03:26: "what if it also had 30% fire res") is searched as one he ticked.
                // Round 154: a line of a ticked OR group is searched in its group, any one of its lines.
                why = o.OrGroupOf(key) is { Ticked: true } inOr ? $"in an OR group: any one of its {inOr.Keys.Count} line{(inOr.Keys.Count == 1 ? "" : "s")} (count 1)"
                    : mod.ByYou ? (mod.Kind == "pseudo" ? "a pseudo modifier you added" : "added by you")
                    // T58: the item's own corruption (ticked from the start, own-corruption-ticked) or an augment he ticked, by its own id.
                    // Round 153: its granted skill, ticked by him (own-skill-unticked), by its skill id and level.
                    : NotableMatcher.IsOwnKindLine(mod) ? (mod.Kind == "rune" ? "its augment, ticked by you (searched by its rune id)"
                        : mod.Kind == "skill" ? "its granted skill, ticked by you (searched by its skill id and level)"
                        : o.Add?.Contains(key) == true ? "its corruption, ticked by you (searched by its enchant id)" : "its corruption (searched by its enchant id)")
                    : !unique && inTotal.TryGetValue(key, out var total) ? total
                    : o.ResOwn?.Contains(key) == true ? "ticked by you: searched on its own, beside any total"
                    : o.Add?.Contains(key) == true ? "ticked by you" : unique && TimelessWhy(mod) is { } seedWhy ? seedWhy
                    : unique ? "a key line of this unique (unique-lines.json)"
                    : StarOf(key) is Stars.Gold or Stars.Silver ? $"a {StarOf(key)} star (stars.json)" : "in the catalogue";
                // A line only some of the searches used says which ("tier-floor search only", "tier-floor and normalized searches only").
                var users = ran.Where(r => r.Used.Contains(key)).Select(r => r.Name).ToList();
                if (ran.Count > 1 && users.Count < ran.Count) only = $"{string.Join(" and ", users)} search{(users.Count == 1 ? "" : "es")} only";
            }
            // A line the site's stat list does not have (release day): once the lists were asked for again, it says so and when.
            // res-total-follows-stars: a resistance line whose total the search asked is searched through it, never on its own.
            else if (!unique && primary is { Kind: "similar" } && inTotal.TryGetValue(key, out var through)) why = through;
            else if (mod.StatId is null)
                why = e.TradeListsCheckedAt is { } checkedAt ? $"new: not on the trade site's stat list (checked {checkedAt:HH:mm})" : "not found among the trade site's stats";
            else if (primary is null) why = "not priced yet";
            else if (primary.Kind == "currency") why = "priced by the Currency Exchange";
            else if (primary.Kind == "waystone") why = "not part of a Waystone's price - tick it to search it";
            else if (primary.Kind == "tablet") why = TabletStats.UsesIn(mod.Text) is null ? "searched with the tablet's other lines - tick lines to choose them yourself" : "every search asks for a full tablet";
            else if (primary.Kind == "not-full") why = "a tablet with some uses spent is not priced";
            else if (primary.Kind == "error") why = "the price check failed";
            else if (leftOut.Contains(key)) why = "left out: none listed with every line";
            else if (asNormal && !unique && NotableMatcher.Counts(mod, e.Settings)) why = "left out: normal items are searched, and they have no modifiers";
            // F4 (round 17's fix pass): a unique made in New item has its key lines unticked by Make it, not by him.
            // CLAUDE-CHOICE(made-line-reason): a made unique's line (NewItemChoice.IsMadeLine) left out says "not ticked when made - tick it to search it",
            // also after he ticks it and unticks it again (the reasons do not know who moved a box last) | IMPLIES: on a made unique "unticked by you" never
            // shows; a line he changed with ✎ is no longer the made line and reads as before.
            else if (!unique && offTotal.TryGetValue(key, out var off)) why = off;
            else if (o.OrGroupOf(key) is { Ticked: false }) why = "in an OR group you unticked"; // round 154
            else if (o.Remove?.Contains(key) == true) why = NewItemChoice.IsMadeLine(mod) ? "not ticked when made - tick it to search it" : "unticked by you";
            else if (mod.Kind == "pseudo") why = "a pseudo modifier: this kind of price makes no search it can go in";
            // T58: the item's own augment (unticked from the start) or a corruption not searched (its item was not searched).
            else if (NotableMatcher.IsOwnKindLine(mod) && !NotableMatcher.Counts(mod, e.Settings))
                why = mod.Kind == "rune" ? "an augment: tick it to search it by its rune id"
                    : mod.Kind == "skill" ? "a granted skill: tick it to search it by its skill id and level"
                    : "a corruption: tick it to search it by its enchant id";
            else if (!NotableMatcher.Counts(mod, e.Settings) && !NotableMatcher.IsHandAdded(mod))
                why = mod.Kind switch
                {
                    "rune" => "a rune (runes are not counted)",
                    "implicit" => "an implicit (only the item's own affixes count)",
                    "enchant" => "an enchant (only the item's own affixes count)",
                    _ => $"a {mod.Kind} line (only the item's own affixes count)",
                };
            else if (unique) why = "a unique is compared by its key lines (unique-lines.json); tick it to add it";
            else if (match.Skipped.TryGetValue(key, out var skipped)) why = skipped;
            else if (!o.Accurate && StarOf(key) == Stars.Silver) why = "a silver star: Accurate search adds it";
            else if (catalogue.Contains(key)) why = "in the catalogue, but not in the search";
            else if (!covered) why = $"no catalogue entry for {cls}";
            else why = $"not in the catalogue for {cls}";
            // The tier the line was judged by: the catalogue match's (a pure-only line's pure part, for a merged line with a hybrid's part in it), else its best.
            var judged = match.Affixes.FirstOrDefault(m => StatKeyOf(m.StatId) == key) is { Tier: < NotableMatcher.NoTier } matched ? matched.Tier : mod.BestTier;
            list.Add(new LineReport(mod.Text, mod.Kind, key, judged, used, why, only));
        }
        return list;
    }

    static string StatKeyOf(string statId) => statId[(statId.IndexOf('.') + 1)..];

    static readonly IReadOnlyDictionary<string, double> NoKeys = new Dictionary<string, double>();

    /// <summary>
    /// The damage a weapon's search compares: physical and elemental damage per second, each when it is enough of the weapon's damage. MakePlan's
    /// search and Figures' measures both read it, so a listing is measured on exactly the damage it was searched by.
    /// CLAUDE-CHOICE(damage-split): physical and elemental damage each count when they are a quarter of the weapon's damage or more.
    /// </summary>
    static (bool Physical, bool Elemental) DamageSplit(RuneAdjust.Numbers n) =>
        (n.Pdps is > 0 && n.Pdps >= n.Dps * 0.25, n.Edps is > 0 && n.Edps >= n.Dps * 0.25);

    /// <summary>
    /// The figures listings are measured on (his T6 (a)): a weapon's damage, each defence the item has for armour. Dillon 12-06 02:18: "I think it's
    /// easier on weapons too, because weapons have like a single number which describes their DPS and their physical DPS sort of thing."
    /// CLAUDE-CHOICE(weapon-figures): a weapon is measured on its physical and its elemental damage per second, each only when its search compares it
    /// (DamageSplit), both without runes as the search has them (RuneAdjust.AsSite); on its total damage per second only when neither counts. Its total
    /// damage per second decides each listing's group whichever of them it is measured on (ListingGrades.Grade, weapon-dps-decides).
    /// CLAUDE-CHOICE(listing-defences): defences count only when the search compared them - not for a catalogue entry with "compareDefences": false
    /// (Dillon 12-05, gloves: "it's less important to have high armor on the gloves"). A unique's damage and defences always count, though its search
    /// compares only its key lines (its copies differ in little else).
    /// CLAUDE-CHOICE(boxes-measured): the item's total boxes he changed (PriceOptions.Figures) change the measures as they change the search - a box he
    /// typed in is measured on, a box he emptied is not | IMPLIES: since round 89 every listing is judged against the box's number (Measure.Set), a made
    /// item's too (before it, a made item's listings were shown but not judged: it had no figure of its own to judge against).
    /// </summary>
    static List<Measure> Figures(TradeItem item, RuneAdjust.Numbers n, bool defences, IReadOnlyDictionary<string, double?>? boxes = null)
    {
        var list = new List<Measure>();
        if (item.IsWeapon)
        {
            var (physical, elemental) = DamageSplit(n);
            if (physical) list.Add(new Measure("physical damage per second", NoKeys, "pdps"));
            if (elemental) list.Add(new Measure("elemental damage per second", NoKeys, "edps"));
            if (!physical && !elemental && n.Dps > 0) list.Add(new Measure("damage per second", NoKeys, "dps"));
        }
        if (defences)
        {
            if (n.Armour is > 0) list.Add(new Measure("armour", NoKeys, "ar"));
            if (n.Evasion is > 0) list.Add(new Measure("evasion", NoKeys, "ev"));
            if (n.EnergyShield is > 0) list.Add(new Measure("energy shield", NoKeys, "es"));
        }
        foreach (var (key, typed) in boxes ?? new Dictionary<string, double?>())
        {
            if (FigureFilters.All(f => f.Key != key)) continue;
            list.RemoveAll(m => m.Figure == key);
            // Round 89 (Dillon 12-20 04:11 UTC: "Oh, I've selected it with runes and quality. I've done that already. ... I've already selected the
            // numbers I want to compare it against."): the listings are measured against his box's number, counted as that number is (BoxBasis).
            if (typed is { } least) list.Add(new Measure(FigureMeasureName(key), NoKeys, key) { Set = least, Basis = BoxBasis(item, key, least) });
        }
        // CLAUDE-CHOICE(rows-follow-box-basis): a damage figure with no box of its own is counted on the basis of his damage box (DPS first, then
        // Physical, then Elemental), and a defence one on his defence box's, so a card's rows are counted alike | IMPLIES: with only his DPS box set "with
        // its runes", the Physical DPS row shows his 606 and each listing's physical with its runes, not his 533 without them.
        foreach (var family in new[] { new[] { "dps", "pdps", "edps" }, new[] { "ar", "ev", "es" } })
        {
            var basis = family.Select(k => list.FirstOrDefault(m => m.Figure == k && m.Set is not null)?.Basis).FirstOrDefault(b => b is { Length: > 0 });
            if (basis is null) continue;
            for (var i = 0; i < list.Count; i++)
                if (family.Contains(list[i].Figure) && list[i].Set is null) list[i] = list[i] with { Basis = basis };
        }
        return list;
    }

    /// <summary>
    /// Round 89: what a number in a figure's "At least" box counts - the button above the box it is (FigureNumbers on the price check page):
    /// "site", the item at 20% quality with its runes (the trade site's own count); "bare", at 20% quality without runes; "iron", with a Greater Iron Rune
    /// in each socket; "" when the item's number is the same with and without its runes (Settings' "ignore runes" then decides, as before round 89).
    /// CLAUDE-CHOICE(box-typed-site): a number that is none of the buttons' (typed by hand) is the trade site's own count, with runes at 20% quality - the
    /// count the search's "at least" filter is matched on | IMPLIES: a typed 650 Physical DPS compares each listing's physical with its runes to 650.
    /// CLAUDE-CHOICE(box-basis-by-number): the basis is told by the number, not by which button was clicked (the page keeps the number only) | IMPLIES: a
    /// number typed by hand that is the same as a button's (rounded) counts as that button's.
    /// </summary>
    public static string BoxBasis(TradeItem item, string key, double number)
    {
        double? Pick(RuneAdjust.Numbers n) => key switch
        {
            "dps" => n.Dps > 0 ? n.Dps : null, "pdps" => n.Pdps, "edps" => n.Edps, "ar" => n.Armour, "ev" => n.Evasion, "es" => n.EnergyShield, _ => null,
        };
        bool Is(RuneAdjust.Numbers n) => Pick(n) is { } v && v > 0 && Math.Abs(v - number) <= 0.5;
        bool withRunes = Is(RuneAdjust.AsSite(item, false)), without = Is(RuneAdjust.AsSite(item, true));
        if (withRunes && without) return "";
        if (withRunes) return "site";
        if (without) return "bare";
        if (RuneAdjust.IronRuneSockets(item) > 0 && Is(RuneAdjust.AsSite(item, true, true))) return "iron";
        return "site";
    }

    /// <summary>
    /// The item's totals the price check page offers as "at least" boxes (Dillon 12-06: "there's no like DPS, physical DPS. Elemental DPS, boxes" /
    /// "Similarly for like armor, boots, and armor energy shield, anything like defense wise"), each by the trade site's own equipment filter name - the
    /// names this pricer already searches a copied item's damage and defences by (pdps, edps, ar, ev, es, in MakePlan) and the listings' own figures
    /// (Models.cs, extended.dps ...); "dps" is the site's "Damage per Second" filter (the cached trade-filters.json lists dps, pdps, edps, ar, ev, es
    /// in its equipment_filters). Key and the box's label.
    /// </summary>
    public static readonly (string Key, string Label)[] FigureFilters =
        [("dps", "DPS"), ("pdps", "Physical DPS"), ("edps", "Elemental DPS"), ("ar", "Armour"), ("ev", "Evasion"), ("es", "Energy Shield")];

    /// <summary>
    /// A socket count he set on the price check page (TradeItem.SocketsSet) is searched: at least that many sockets a rune can go in (the site's
    /// "rune_sockets", as a rare's 2 sockets are searched). Dillon 12-23 05:09 UTC, his Blood Price raised from 1 socket to 2: "I added a socket and it did
    /// nothing. The thing it took me to only had one socket." Before, a unique's search asked only for his typed boxes (UniqueBoxes), and a rare's only from
    /// Config.SocketsImportantAt (2) sockets.
    /// CLAUDE-CHOICE(sockets-he-set-searched): only a count he set is searched on a unique, a copied unique's own sockets are not (as before), and a count he
    /// set is searched as "at least" whatever it is, on a rare too, also under SocketsImportantAt | IMPLIES: a unique copied with 1 socket finds listings with
    /// any number until he touches the stepper; a count he lowers (2 to 1) finds listings with 1 or more; set to 0 nothing about sockets is asked; a rare
    /// with nothing notable on it and a count he set is searched as a rare with 2 sockets always was (its own figures asked too, not its base alone).
    /// </summary>
    static bool SocketsAsked(TradeItem item) => item.SocketsSet && item.OpenSockets > 0;

    /// <summary>The search's words for its sockets (the line under the price).</summary>
    static string SocketsWhat(TradeItem item) => $"{item.OpenSockets}+ sockets{(item.BoundSockets > 0 ? " free for runes" : "")}";

    /// <summary>
    /// A unique's "at least" boxes he typed a number in (PriceOptions.Figures, the site's filter names only), as the site's equipment filters for its
    /// search and the words its result says. Dillon 12-07 02:05: "if in order for me to search the evasion rating of this, like really I have to select
    /// all the evasion rating mods. When really I'd love to just be able to click the evasion sort of on it ... It's more just like the armor that
    /// doesn't have it for it all. So having it sort of appear like the weapon, I guess, would work."
    /// CLAUDE-CHOICE(unique-box-as-typed): a unique's box searches the number he typed as the site's "at least" (as box-as-typed on a similar item); a
    /// box left empty asks nothing, so a unique he types nothing in is searched exactly as before | IMPLIES: the boxes are no parts - drop-on-empty
    /// never leaves one out, as it never leaves out a similar item's figures.
    /// </summary>
    static (JsonObject Equipment, List<string> What) UniqueBoxes(PriceOptions o)
    {
        var equipment = new JsonObject();
        var what = new List<string>();
        foreach (var (key, _) in FigureFilters)
            if (o.Figures?.TryGetValue(key, out var typed) == true && typed is { } least)
            {
                equipment[key] = Min(least);
                what.Add($"{FigureMeasureName(key)} {least.ToString("0.#", CultureInfo.InvariantCulture)}+ (your box)");
            }
        return (equipment, what);
    }

    /// <summary>A unique's typed boxes only (UniqueBoxes): its measures add a figure he typed and never take one out.</summary>
    static IReadOnlyDictionary<string, double?>? TypedBoxes(PriceOptions o) =>
        o.Figures?.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    /// <summary>A figure's name as its measure and its search say it ("physical damage per second", "energy shield").</summary>
    static string FigureMeasureName(string key) => key switch
    {
        "dps" => "damage per second", "pdps" => "physical damage per second", "edps" => "elemental damage per second",
        "ar" => "armour", "ev" => "evasion", "es" => "energy shield", _ => key,
    };

    /// <summary>
    /// A notable line as one stat filter: at least its floor ("this tier or better", or its own roll as is).
    /// CLAUDE-CHOICE(own-kind-measured): an augment's or corruption's line (OwnKind - one he added, or the item's own, T58: "measured on the listing cards"
    /// - the lead's brief) is measured on the listings' lines of its own kind only (Measure.Kind), and judged as the other lines are | IMPLIES: it counts in
    /// "N better · N as good · N worse" and the groups (it was shown and not judged before, hand-added-not-measured); a listing without that corruption is
    /// "worse" on it.
    /// </summary>
    static Part LinePart(MatchedAffix m)
    {
        var key = StatKeyOf(m.StatId);
        // The line's own kind when it is searched as that kind: his augment or corruption, or a unique's implicit (6a) - measured on that kind only.
        var idKind = m.StatId[..m.StatId.IndexOf('.')];
        var byKind = m.OwnKind || idKind == "implicit";
        var word = idKind switch { "enchant" => "corruption", "rune" => "augment", "skill" => "granted skill", _ => idKind };
        // F5: a line below 0 asks "at most" (rounded up to 0.1, so its own value is found).
        var value = m.Floor is not { } floor ? new JsonObject() : m.AtMost ? new JsonObject { ["max"] = Math.Ceiling(floor * 10) / 10 } : m.Exact ? MinWhole(floor) : Min(floor);
        var shown = m.Floor is { } f ? m.AtMost ? "≤" + f.ToString("0.#", CultureInfo.InvariantCulture) : f.ToString("0.#", CultureInfo.InvariantCulture) + "+" : "#";
        return new Part(new JsonObject { ["id"] = m.StatId, ["value"] = value },
            $"{m.Text.Replace("#", shown)} ({NotableMatcher.TierName(m.Tier)}{(byKind ? ", " + word : "")}{(m.Exact ? $"; {(m.AtMost ? "exact or further below" : ExactWords)}" : "")})",
            // His augment's or corruption's part, and a rune's line the catalogue counts (runes counted), are ticked by their own id (NotableMatcher.TickKey).
            [NotableMatcher.TickKeyOf(m.StatId)],
            byKind
                ? new Measure($"{m.Text} ({word})", new Dictionary<string, double> { [key] = 1 }, Kind: idKind)
                : new Measure(m.Text, new Dictionary<string, double> { [key] = 1 }));
    }

    /// <summary>
    /// True when the item has a corruption its search holds (Dillon 12-06 07:18: "add corruptions to it so we can look at those"; T58): the item is then
    /// corrupted, and its search asks for corrupted items only (CorruptedFilter).
    /// CLAUDE-CHOICE(corruption-asks-corrupted): a corruption he added, or the item's own while ticked (T58), makes the search ask "Corrupted: Yes" - on a
    /// corrupted item only (F6: an uncorrupted item's own enchant that is not an anointment never asks it; a corruption he adds makes the item corrupted) |
    /// IMPLIES: a copied corrupted item whose corruption he unticked is compared with corrupted and uncorrupted items alike, as before.
    /// </summary>
    bool AsksCorrupted(TradeItem item, PriceOptions o) =>
        item.Corrupted && NotableMatcher.HandAdded(item, e.Settings, e.Stats, o).Any(m => m.StatId.StartsWith("enchant.", StringComparison.Ordinal));

    /// <summary>
    /// The parts in the order they are kept when a search finds nothing (drop-on-empty drops the last): every part of a line he added by hand first
    /// (an augment or corruption he added, or a line "added by you" of any kind), then the rest in their own order.
    /// CLAUDE-CHOICE(hand-added-kept-longest): a line he added by hand is dropped last, after the catalogue's and the unique's key lines - the purpose of
    /// his-totals-first | IMPLIES: a line he only ticked (not added) keeps its place among the catalogue's.
    /// </summary>
    static List<Part> HisLinesFirst(TradeItem item, IEnumerable<Part> parts)
    {
        var his = item.Mods.Where(m => m.ByYou && m.Kind != "pseudo").Select(NotableMatcher.TickKey).ToHashSet();
        var list = parts.ToList();
        return [.. list.Where(p => p.Keys.Any(his.Contains)), .. list.Where(p => !p.Keys.Any(his.Contains))];
    }

    /// <summary>The trade site's "Corrupted: Yes" filter group.</summary>
    static JsonObject CorruptedFilter() => new() { ["filters"] = new JsonObject { ["corrupted"] = new JsonObject { ["option"] = "true" } } };

    /// <summary>
    /// A unique's misc filters: "Corrupted: Yes" and, when a cultivated line is searched, "Cultivated Vaal Unique: Yes" (the site's misc filter
    /// "mutated", data/cache/trade-filters.json); null for neither. Dillon 12-21 08:35 UTC: "I want to be able to support uniques with cultivated
    /// modifiers."
    /// CLAUDE-CHOICE(cultivated-search-filter): the cultivated filter goes in only when a searched line is one of the item's cultivated lines; with none
    /// ticked the search takes cultivated and plain copies alike | IMPLIES: unticking every cultivated line compares it with uncultivated copies too.
    /// </summary>
    static JsonObject? UniqueMisc(bool corrupted, bool cultivated)
    {
        if (!corrupted && !cultivated) return null;
        var f = new JsonObject();
        if (corrupted) f["corrupted"] = new JsonObject { ["option"] = "true" };
        if (cultivated) f["mutated"] = new JsonObject { ["option"] = "true" };
        return new JsonObject { ["filters"] = f };
    }

    /// <summary>True when one of the search's lines is a cultivated line of the item (ItemMod.Cultivated).</summary>
    static bool AsksCultivated(TradeItem item, IEnumerable<Part> parts)
    {
        var keys = item.Mods.Where(m => m.Cultivated && m.StatId != null).Select(m => m.StatKey).ToHashSet(StringComparer.Ordinal);
        return keys.Count > 0 && parts.Any(p => p.Keys.Any(keys.Contains));
    }

    /// <summary>The stats a resistance total adds up, each with its weight: every catalogue line compared through it, and the item's own.</summary>
    Dictionary<string, double> TotalKeys(string pseudo, IEnumerable<MatchedAffix> own, PriceOptions o)
    {
        var keys = new Dictionary<string, double>();
        foreach (var entry in e.Notable.Items)
            foreach (var spec in entry.RequireOneOf.Concat(entry.RequireAll).Concat(entry.Affixes))
                if (spec.Pseudo == pseudo && e.Stats.ExplicitId(spec.Text) is { } id) keys.TryAdd(StatKeyOf(id), spec.Times);
        foreach (var m in own) keys.TryAdd(StatKeyOf(m.StatId), m.Times);
        if (o.Remove is { } removed) foreach (var key in removed) keys.Remove(key);
        return keys;
    }

    // ---- The trade site's totals (pseudo stats) on the price check page ----

    /// <summary>The item level a made item with its item level unticked is judged at (CLAUDE-CHOICE(unticked-level-judging), at Match).</summary>
    const int AnyItemLevel = 100;

    /// <summary>One of the trade site's totals: its pseudo id, what it replaces ("each resistance"), and the explicit lines it adds up, each with how much
    /// a point of it counts.</summary>
    sealed record TotalDef(string Id, string Instead, (string Text, double Times)[] Lines);

    /// <summary>
    /// The totals offered as boxes on the item's page (Dillon 12-06 05:12: "having like just boxes you can select on this screen specifically"; 05:09:
    /// "the ones that are typically important are like total elemental resistance is important. Things like that, total chaos resistance as a search
    /// term"). From trade-stats.json's "pseudo" group.
    /// CLAUDE-CHOICE(totals-offered): total Elemental Resistance, total Chaos Resistance, total maximum Life, total maximum Mana, and the totals to
    /// Strength, Dexterity and Intelligence - the sums an item's own lines make; the site's counts ("# Prefix Modifiers" ...), "total Resistance" (chaos
    /// in it), "all Attributes", Energy Shield (local on armour) and movement speed are not offered as boxes (his search terms can still name them).
    /// CLAUDE-CHOICE(totals-weights): HYPOTHESIS until a search shows it - the site counts "to all Elemental Resistances" three times in the elemental
    /// total (as notable-affixes.json already has it), a two-resistance line ("to Fire and Chaos Resistances") once in each of its totals, and "to all
    /// Attributes" or a two-attribute line once in each attribute's total.
    /// </summary>
    static readonly TotalDef[] PseudoTotals =
    [
        new("pseudo.pseudo_total_elemental_resistance", "each resistance",
        [
            ("#% to Fire Resistance", 1), ("#% to Cold Resistance", 1), ("#% to Lightning Resistance", 1), ("#% to all Elemental Resistances", 3),
            ("#% to Fire and Chaos Resistances", 1), ("#% to Cold and Chaos Resistances", 1), ("#% to Lightning and Chaos Resistances", 1),
        ]),
        new("pseudo.pseudo_total_chaos_resistance", "each chaos resistance line",
        [
            ("#% to Chaos Resistance", 1), ("#% to Fire and Chaos Resistances", 1), ("#% to Cold and Chaos Resistances", 1), ("#% to Lightning and Chaos Resistances", 1),
        ]),
        new("pseudo.pseudo_total_life", "each life line", [("# to maximum Life", 1)]),
        new("pseudo.pseudo_total_mana", "each mana line", [("# to maximum Mana", 1)]),
        new("pseudo.pseudo_total_strength", "each Strength line",
            [("# to Strength", 1), ("# to all Attributes", 1), ("# to Strength and Dexterity", 1), ("# to Strength and Intelligence", 1)]),
        new("pseudo.pseudo_total_dexterity", "each Dexterity line",
            [("# to Dexterity", 1), ("# to all Attributes", 1), ("# to Strength and Dexterity", 1), ("# to Dexterity and Intelligence", 1)]),
        new("pseudo.pseudo_total_intelligence", "each Intelligence line",
            [("# to Intelligence", 1), ("# to all Attributes", 1), ("# to Strength and Intelligence", 1), ("# to Dexterity and Intelligence", 1)]),
    ];

    /// <summary>A total's lines and how much a point of each counts, or null for a total the app does not add up itself - the crafting odds read which
    /// single modifiers reach "+#% total Elemental Resistance" from it (CraftOdds).</summary>
    public static IReadOnlyList<(string Text, double Times)>? TotalParts(string pseudoId) => PseudoTotals.FirstOrDefault(t => t.Id == pseudoId)?.Lines;

    /// <summary>One total the item's lines add up to, for its box on the page: its id, its text ("+#% total Elemental Resistance"), what it replaces, the
    /// item's sum on it (its own rolls) and how many of its lines make it. Keys: the stat keys of the lines its search carries (its affix lines and the
    /// implicit lines the site counts with them - AskedLines); Resistance: one of the resistance totals T81 always searches in place of their lines.
    /// FromImplicit: how much of the sum its implicit gives.</summary>
    public sealed record TotalOffer(string Id, string Text, string Instead, double Sum, int Lines, IReadOnlyList<string> Keys, bool Resistance, double FromImplicit = 0)
    {
        /// <summary>His own number for it (its slider, PriceOptions.TotalValues); null while it is his lines' sum.</summary>
        public double? Set { get; init; }
        /// <summary>The number its row shows and its search asks from.</summary>
        public double Value => Set ?? Sum;
        /// <summary>Its tick key, the one "Exact" goes by ("pseudo_total_life").</summary>
        public string Key => StatKeyOf(Id);
    }

    /// <summary>
    /// T81 (Dillon 12-07 18:1x UTC: "for resistances, when we're doing searches on them, can we always do like the pseudo line for it?"): the totals a
    /// resistance line is always searched through, in place of the line itself.
    /// CLAUDE-CHOICE(chaos-own-total): a chaos resistance line goes to the site's total Chaos Resistance ("+#% total to Chaos Resistance"), not into its
    /// "total Resistance" with the elemental ones | IMPLIES: an item with elemental and chaos resistance asks two totals, each at its own sum, so chaos
    /// never stands in for missing elemental resistance (or the other way round); a "Fire and Chaos" line counts once in each.
    /// </summary>
    static readonly HashSet<string> ResistanceTotals = new(StringComparer.Ordinal)
    {
        "pseudo.pseudo_total_elemental_resistance", "pseudo.pseudo_total_chaos_resistance",
    };

    /// <summary>A total's stats, by stat key, each with how much a point of it counts.</summary>
    Dictionary<string, double> Weights(TotalDef t)
    {
        var w = new Dictionary<string, double>();
        foreach (var (text, times) in t.Lines)
            if (e.Stats.ExplicitId(text) is { } id) w.TryAdd(StatKeyOf(id), times);
        return w;
    }

    string TotalName(string id) => e.Stats.TextForKey(StatKeyOf(id)) ?? id;

    /// <summary>A total's name in a line's reason, without its number: "total Elemental Resistance".</summary>
    string TotalWords(string id) => TotalName(id).Replace("+#% ", "").Replace("+# ", "").Replace("# ", "");

    /// <summary>
    /// The item's affix lines a total adds up, each with its weight: its own affixes (and runes while runes count). Its implicit's are ImplicitLines; every
    /// total is the two together.
    /// CLAUDE-CHOICE(totals-own-lines): an enchant or a rune (with runes ignored) adds nothing to the item's total, as no such line counts in its price.
    /// T82: a line he unticked counts too. The cause of his ring's "+33% total Elemental Resistance" (checks.jsonl, 11:09:34 local: "unticked":
    /// ["stat_3299347043","stat_2901986750"], "totals": ["pseudo.pseudo_total_elemental_resistance"]): this filter left out the "+15% to all Elemental
    /// Resistances" line he had unticked, so only the 33% lightning line was summed.
    /// CLAUDE-CHOICE(total-counts-every-line): a total always sums every line of the item it adds up, whatever his line ticks | IMPLIES: unticking a
    /// resistance line never lowers the total (the item has the line); it takes the whole total out of the search (F3, AskedTotals / TotalOff).
    /// </summary>
    List<(ItemMod Mod, double Times)> TotalLines(TradeItem item, Dictionary<string, double> weights) =>
        item.Mods.Where(m => m.StatId != null && m.Value is not null && NotableMatcher.Counts(m, e.Settings) && weights.ContainsKey(m.StatKey))
            .Select(m => (Mod: m, Times: weights[m.StatKey])).ToList();

    /// <summary>
    /// The item's implicit lines a total adds up, each with its weight - the trade site's totals count a listing's implicit too. VERIFIED by his record,
    /// not by a site request: his checks.jsonl, 12-07 08:39:31 local (Honour Knuckle, Topaz Ring), searched "total Elemental Resistance at least 70.2"
    /// and its 10 cheapest listings had affix totals of 42 to 59 - each made 70.2 only with its Topaz Ring implicit (20-30% lightning) counted.
    /// Dillon 12-12 11:01 UTC: "you're miscalculating elemental resistances because you are just looking at the modifiers. We also need to take a look at if
    /// there is implicits because the trade site factors those in. So when we're looking at a ring with an implicit resistance on it, for example, that
    /// doesn't evaluate it properly." So the row, the search and the listing cards all count it, on his item and theirs.
    /// CLAUDE-CHOICE(implicit-counts-own-line): the implicit still has its own line in the item's box (his 12-07 18:1x "I'd like that separate"), and the row
    /// says how much of its sum the implicit gives | IMPLIES: this changes the 12-07 row, which showed the affixes' sum alone.
    /// </summary>
    List<(ItemMod Mod, double Times)> ImplicitLines(TradeItem item, Dictionary<string, double> weights) =>
        item.Mods.Where(m => m.Kind == "implicit" && m.StatId != null && m.Value is not null && weights.ContainsKey(m.StatKey))
            .Select(m => (Mod: m, Times: weights[m.StatKey])).ToList();

    /// <summary>
    /// The totals the item's lines add up to, for the boxes on its page.
    /// CLAUDE-CHOICE(totals-one-line): a box shows when one or more of the item's lines adds to the total (a single resistance searched as the elemental
    /// total finds items whose resistance is on another element too); not for a total he already added as a search term of his own.
    /// </summary>
    public List<TotalOffer> TotalsOn(TradeItem item, PriceOptions o)
    {
        var list = new List<TotalOffer>();
        foreach (var t in PseudoTotals)
        {
            if (!e.Stats.HasId(t.Id) || item.Mods.Any(m => m.Kind == "pseudo" && m.StatId == t.Id)) continue;
            var weights = Weights(t);
            var implicits = ImplicitLines(item, weights);
            var lines = TotalLines(item, weights).Concat(implicits).ToList();
            if (lines.Count == 0) continue;
            list.Add(new TotalOffer(t.Id, TotalName(t.Id), t.Instead, SumOf(lines), lines.Count, lines.Select(x => x.Mod.StatKey).Distinct().ToList(),
                ResistanceTotals.Contains(t.Id), SumOf(implicits)) { Set = o.TotalValues is { } his && his.TryGetValue(t.Id, out var number) ? number : null });
        }
        return list;
    }

    static double SumOf(IEnumerable<(ItemMod Mod, double Times)> lines) => lines.Sum(x => x.Mod.Value!.Value * x.Times);

    /// <summary>The totals he ticked that this item can search: offered ones, not his own search term's.</summary>
    IEnumerable<TotalDef> TickedTotals(TradeItem item, PriceOptions o) =>
        o.Totals is not { Count: > 0 } ticked ? []
        : PseudoTotals.Where(t => ticked.Contains(t.Id) && !item.Mods.Any(m => m.Kind == "pseudo" && m.StatId == t.Id));

    /// <summary>
    /// The totals a similar-item search asks, each with whether he ticked it: the ones he ticked, then (T81) each resistance total any line of the search
    /// adds up - the catalogue's, a star's or one he ticked by hand; not his augment's or corruption's own line (T58: searched by its own id), and not a
    /// total he added as a search term of his own (the term is searched instead).
    /// CLAUDE-CHOICE(unique-keeps-lines): a unique's search (its name, its key lines from unique-lines.json) keeps its resistance lines as its own
    /// lines; T81's totals are for similar-item searches (and so Search again, Open search, the monitors, live searches and New item built from them)
    /// | IMPLIES: a unique whose key line is a resistance is still compared on that line's share of its roll, as before.
    /// F1 (fix pass): a line of an asked resistance total that another resistance total also adds up ("+15% to Fire and Chaos Resistances") asks that
    /// total too, so the line counts once in each (chaos-own-total).
    /// F3 (fix pass): a resistance total is not asked while he has its box unticked (o.TotalsOff).
    /// res-total-follows-stars (fix pass 2, the lead's reading of Dillon 12-07 19:42 UTC: "they were both still tagged as gold star ... it's basically
    /// checking, do they have 78 resistances? And also, does it have these specific resistances"): a gold-starred or ticked resistance line (in
    /// compared: the catalogue's gold lines, his gold stars, his ticks; silver ones with Accurate search) asks its total; with none of them, only his
    /// own tick on the total (o.Totals) asks it.
    /// A defensive item searched for its defences and resistances together (DefencesMatter) asks every resistance total it has, whatever its lines' tiers.
    /// </summary>
    List<(TotalDef Def, bool Ticked)> AskedTotals(TradeItem item, PriceOptions o, List<MatchedAffix> compared)
    {
        if (AsNormal(item, o)) return []; // searched-as-normal
        var block = DefencesMatter(item, o);
        var list = TickedTotals(item, o).Where(t => !ResistanceTotals.Contains(t.Id) || !TotalOff(item, t, o)).Select(t => (Def: t, Ticked: true)).ToList();
        bool Open(TotalDef t) => ResistanceTotals.Contains(t.Id) && list.All(x => x.Def.Id != t.Id) && e.Stats.HasId(t.Id)
                                 && !item.Mods.Any(m => m.Kind == "pseudo" && m.StatId == t.Id) && !TotalOff(item, t, o);
        foreach (var t in PseudoTotals.Where(Open))
        {
            var weights = Weights(t);
            // res-line-own: a resistance line he ticked to search on its own asks no total.
            if (compared.Any(m => !m.OwnKind && weights.ContainsKey(StatKeyOf(m.StatId)) && o.ResOwn?.Contains(StatKeyOf(m.StatId)) != true)
                || (block && ResistanceSum(item, t.Id) is > 0)) list.Add((t, false));
        }
        // F1: a line two resistance totals share brings the second in (repeated until nothing more comes in; two totals today).
        for (var more = true; more;)
        {
            more = false;
            var askedRes = list.Where(x => ResistanceTotals.Contains(x.Def.Id)).SelectMany(x => Weights(x.Def).Keys).ToHashSet();
            foreach (var t in PseudoTotals.Where(Open).ToList())
                if (TotalLines(item, Weights(t)).Any(x => askedRes.Contains(x.Mod.StatKey))) { list.Add((t, false)); more = true; }
        }
        return list;
    }

    /// <summary>
    /// F3: a resistance total he has unticked - its box (TotalsOff).
    /// res-total-follows-stars: a resistance line's own box is no search term (the total stands in for it), so unticking a line no longer turns its total
    /// off; the total's box does.
    /// </summary>
    static bool TotalOff(TradeItem item, TotalDef t, PriceOptions o) => o.TotalsOff?.Contains(t.Id) == true;

    /// <summary>One of the resistance totals T81 searches in place of its lines: its pseudo id, its name ("+#% total Elemental Resistance"), the stat
    /// keys of the lines it adds up (each line's weight), and its tick key ("pseudo_total_elemental_resistance" - the key its search part is used by).</summary>
    public sealed record ResistanceTotal(string Id, string Name, IReadOnlyDictionary<string, double> Weights, string Key);

    /// <summary>The resistance totals the site lists (T81), for the listing cards' gold counts (ListingGrades.ByStar).</summary>
    public List<ResistanceTotal> ResistanceTotalsKnown() =>
        PseudoTotals.Where(t => ResistanceTotals.Contains(t.Id) && e.Stats.HasId(t.Id)).Select(t => new ResistanceTotal(t.Id, TotalName(t.Id), Weights(t), StatKeyOf(t.Id))).ToList();

    /// <summary>The resistance totals a similar-item search of this item with these choices asks (T81), by pseudo id - for his side of the gold counts.</summary>
    public HashSet<string> AskedResistanceTotals(TradeItem item, PriceOptions o) =>
        AskedTotals(item, o, ComparedLines(item, o)).Where(x => ResistanceTotals.Contains(x.Def.Id)).Select(x => x.Def.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>An item's sum on one resistance total (the row's number: its affixes and its implicit, all elemental x 3), null when no line of it adds to it.</summary>
    public double? ResistanceSum(TradeItem item, string id) =>
        PseudoTotals.FirstOrDefault(t => t.Id == id) is { } t && Weights(t) is var w && TotalLines(item, w).Concat(ImplicitLines(item, w)).ToList() is { Count: > 0 } lines
            ? SumOf(lines) : null;

    /// <summary>The resistance totals the search leaves out because he unticked them (F3), for the lines' reasons on the page.</summary>
    List<TotalDef> TotalsLeftOff(TradeItem item, PriceOptions o) =>
        PseudoTotals.Where(t => ResistanceTotals.Contains(t.Id) && e.Stats.HasId(t.Id) && ResistanceSum(item, t.Id) is not null && TotalOff(item, t, o)).ToList();

    /// <summary>
    /// A total as one stat filter, in place of the lines it adds up (ticked: he ticked it; else T81's resistance total): the item's affixes (TotalLines) and
    /// its implicit (ImplicitLines) at their own rolls in "as is", 90% of them (similarPercent) in the normalized price, their lowest rolls in the tier-floor
    /// price - each line never more than it has, as a single line's floor (Lines). Null when no line of the item adds to it. Its measure (the listings' rows)
    /// is the same sum on both sides, as the row on the page shows it.
    /// Its keys (what PriceResult.Used records, and so which boxes the page ticks): a resistance total's own tick key ("pseudo_total_elemental_resistance")
    /// - res-total-follows-stars: the page shows the total ticked, not its lines as search terms of their own (until fix pass 2 the keys were the lines',
    /// so the resistance lines' boxes showed ticked beside the total: this return, MainWindow.PriceCheck.cs "var ticked = priced ? ... Used" and
    /// AddLine's "IsChecked = ticked.Contains(key)"); any other total keeps its lines' keys, as before.
    /// CLAUDE-CHOICE(res-total-price-modes): T81's resistance total is priced as a ticked total is (as is, normalized, tier floors) - the catalogue's
    /// total asked 90% of the item's sum in all three before | IMPLIES: the as-is search asks the full sum, the tier-floor search the tiers' lowest rolls.
    /// CLAUDE-CHOICE(total-with-implicit): the implicit counts as the affixes do, on his base or any other (12-12, at ImplicitLines; until then the search asked
    /// only its lowest roll, and nothing off his base) | IMPLIES: his ring of 33% fire with a 28% cold implicit is a 61: the normalized search asks 54.9, and a
    /// ring with no resistance implicit needs that much from its affixes alone.
    /// </summary>
    Part? TotalPart(TradeItem item, TotalDef t, PriceOptions o, double pct, bool ticked)
    {
        var weights = Weights(t);
        var own = TotalLines(item, weights);
        var implicits = ImplicitLines(item, weights);
        if (own.Count + implicits.Count == 0) return null;
        // An implicit's lowest roll is its copy's range ("+30(20-30)%" -> 20).
        static double? Lowest(ItemMod m) => m.Kind == "implicit" ? m.Tiers.Select(x => x.Min).Where(x => x is not null).Min() : m.TierFloor;
        var exact = o.IsExact(StatKeyOf(t.Id));
        double Least(ItemMod m)
        {
            var v = m.Value!.Value;
            var f = o.AsIs || exact ? v : o.Normalized ? v * pct : Lowest(m) ?? v * pct;
            return Math.Min(f, v);
        }
        static string F(double x) => x.ToString("0.#", CultureInfo.InvariantCulture);
        var affixes = own.Sum(x => Least(x.Mod) * x.Times);
        var implicitPart = implicits.Sum(x => Least(x.Mod) * x.Times);
        // CLAUDE-CHOICE(total-set-number): a total he set on its slider asks 90% of his number (all of it as is, or with "Exact"), the tier-floor price 90%
        // too - a number of his has no tier whose lowest roll it could take, as term-floor | IMPLIES: it behaves as a line whose number he changed.
        double? set = o.TotalValues is { } his && his.TryGetValue(t.Id, out var number) ? number : null;
        var sum = set is { } n ? o.AsIs || exact ? n : n * pct : affixes + implicitPart;
        var name = TotalName(t.Id);
        var counted = set is not null ? "your number; " : implicits.Count == 0 ? "" : own.Count == 0 ? "its implicit; " : $"its affixes {F(affixes)} + its implicit {F(implicitPart)}; ";
        var ownLeast = OwnLeast(item, weights, sum);
        return new Part(new JsonObject { ["id"] = t.Id, ["value"] = exact ? MinWhole(sum) : Min(sum) },
            $"{name.Replace("#", F(sum) + "+")} ({counted}{(ticked ? "the pseudo modifier, ticked by you" : "in place of each resistance line")}{(exact ? $"; {ExactWords}" : "")}{(ownLeast is null ? "" : "; runes not counted")})",
            ResistanceTotals.Contains(t.Id) ? [StatKeyOf(t.Id)] : own.Concat(implicits).Select(x => x.Mod.StatKey).Distinct().ToList(),
            new Measure(name, weights, Pseudo: t.Id) { Set = set }, ownLeast);
    }

    /// <summary>
    /// A search term he added (a "pseudo" line, Dillon 12-06 05:09: "total chaos resistance as a search term") as one stat filter on its own pseudo id,
    /// unless he unticked it: at its value in "as is", at similarPercent (90%) of it otherwise.
    /// CLAUDE-CHOICE(term-floor): the tier-floor price asks 90% of a search term too - a total has no tier whose lowest roll it could take.
    /// </summary>
    Part? TermPart(TradeItem item, ItemMod mod, PriceOptions o, double pct)
    {
        if (mod.Kind != "pseudo" || mod.StatId is null || IsFlatAny(mod) || mod.Value is not { } v || o.Remove?.Contains(mod.StatKey) == true) return null;
        var exact = o.IsExact(mod.StatKey);
        var least = o.AsIs || exact ? v : v * pct;
        var name = e.Stats.TextForKey(mod.StatKey) ?? mod.Text;
        var def = PseudoTotals.FirstOrDefault(t => t.Id == mod.StatId);
        var keys = def is null ? new Dictionary<string, double>() : Weights(def);
        var what = name.Contains('#') ? name.Replace("#", least.ToString("0.#", CultureInfo.InvariantCulture) + "+") : mod.Text;
        // The listings' own lines are checked on a total the app knows the lines of (OwnLeast); any other is the site's own number.
        var ownLeast = OwnLeast(item, keys, least);
        return new Part(new JsonObject { ["id"] = mod.StatId, ["value"] = exact ? MinWhole(least) : Min(least) }, $"{what} (a pseudo modifier you added{(exact ? $"; {ExactWords}" : "")}{(ownLeast is null ? "" : "; runes not counted")})", [mod.StatKey],
            new Measure(name, keys, Pseudo: mod.StatId), ownLeast);
    }

    // ---- Round 132: "any one flat damage" - his own pseudo line, searched as a count group ----
    // Dillon 12-29 05:35 UTC (rare gloves with "Adds 16(16-20) to 25(25-31) Cold damage to Attacks", T2): "Can we also make it so that we can do like create
    // our own pseudo mod that does like a count 1 on all flat damage? So like it would do like T2 flat fire, T2 flat cold, T2 flat lightning, T2 flat
    // physical. That way we can compare it against the other ones, and what it's doing is it's doing another search bracket with count 1 on all of these."

    /// <summary>The line's own id: no trade site stat, the app's. It is searched as a "count" group of the site's flat damage stats (FlatAnyPart), never
    /// by this id.</summary>
    public const string FlatAnyId = "pseudo.app_any_flat_damage";

    // Round 135, two versions. Dillon 12-29: "maybe we just need two, one that includes physical and one that doesn't include physical. Because then if I
    // have like searching for something with fizz and any one elemental, it's gonna fail essentially." ("fizz": physical.)
    /// <summary>The elemental version's own id (Fire, Cold and Lightning, no Physical), searched as its own count group the same way (FlatAnyPart).</summary>
    public const string FlatAnyElementalId = "pseudo.app_any_flat_elemental";

    /// <summary>
    /// The tier asked when the item has no flat damage line of the family.
    /// CLAUDE-CHOICE(flat-any-default-tier): T2, his example | IMPLIES: a ring with no flat damage line is offered "any one flat damage, T2 or better".
    /// </summary>
    public const int FlatAnyDefaultTier = 2;

    /// <summary>True for his "any one flat damage" line (FlatAnyLine), either version.</summary>
    public static bool IsFlatAny(ItemMod mod) => mod.Kind == "pseudo" && mod.StatId is FlatAnyId or FlatAnyElementalId;

    /// <summary>True for the elemental version (Fire, Cold or Lightning; no Physical).</summary>
    public static bool IsFlatAnyElemental(ItemMod mod) => mod.Kind == "pseudo" && mod.StatId == FlatAnyElementalId;

    /// <summary>The four elements in the order he named them, each with the trade site's words for its "to Attacks" line (gloves, rings, amulets, quivers)
    /// and its weapon line (local: "Adds # to # Fire Damage"), as data/cache/trade-stats.json writes them; their ids are read from the site's stat list.</summary>
    static readonly (string Element, string Attacks, string Local)[] FlatElements =
    [
        ("Fire", "Adds # to # Fire damage to Attacks", "Adds # to # Fire Damage"),
        ("Cold", "Adds # to # Cold damage to Attacks", "Adds # to # Cold Damage"),
        ("Lightning", "Adds # to # Lightning damage to Attacks", "Adds # to # Lightning Damage"),
        ("Physical", "Adds # to # Physical Damage to Attacks", "Adds # to # Physical Damage"),
    ];

    /// <summary>One filter of the count group: its element, its explicit id, the tier's lowest roll as the site compares it (the average of the two
    /// numbers, Engine.SiteRange), and the tier's line at that roll ("Adds 16 to 25 Cold damage to Attacks").</summary>
    public sealed record FlatAnyFilter(string Element, string StatId, double Least, string AtLowest);

    /// <summary>What the line asks on an item: the tier, whether it is the weapon (local) family, a filter per element that has the tier on the item's
    /// base, and the elements left out (no such tier, or the element does not roll there). Elemental: the version without Physical (round 135).
    /// FamilyKeys: the stat keys of all four elements' lines of the family the base rolls, whichever version - the lines the page offers to swap for
    /// the line (round 135).</summary>
    public sealed record FlatAnyOffer(int Tier, bool Local, IReadOnlyList<FlatAnyFilter> Filters, IReadOnlyList<string> Missing, bool Elemental,
        IReadOnlySet<string> FamilyKeys)
    {
        /// <summary>"damage to Attacks" or "damage on the weapon".</summary>
        public string DamageWords => Local ? "damage on the weapon" : "damage to Attacks";
        /// <summary>"Fire, Cold or Lightning" - the elements the line asks, in his order.</summary>
        public string ElementWords => OrWords(Filters.Select(f => f.Element).ToList());
    }

    /// <summary>"Fire, Cold, Lightning or Physical".</summary>
    static string OrWords(IReadOnlyList<string> words) =>
        words.Count <= 1 ? string.Join("", words) : string.Join(", ", words.Take(words.Count - 1)) + " or " + words[^1];

    /// <summary>
    /// The "any one flat damage" line on this item, or null when its base rolls no flat damage (RePoE's one-line ladders, Ladder) or no element has the
    /// tier. tier: the line's own (FlatAnyLine keeps it on its tier chip); null works it out from the item.
    /// CLAUDE-CHOICE(flat-any-family): the family is the one the item's base rolls more elements of - "to Attacks" (gloves, rings, amulets, quivers) or the
    /// weapon's local lines; a tie goes to the local lines on a weapon, to "to Attacks" on anything else | IMPLIES: the family comes from the mod data
    /// (RePoE's spawn weights for the base), never a list of classes; a base that rolls neither is offered nothing.
    /// CLAUDE-CHOICE(flat-any-tier): the tier is the best (lowest-numbered) tier among the item's affix lines of the family (his own added lines too), else
    /// FlatAnyDefaultTier | IMPLIES: his gloves' T2 cold makes the line "T2 or better"; the tier is kept on the line once added (FlatAnyLine), so changing
    /// the cold line later does not move it.
    /// CLAUDE-CHOICE(flat-any-own-base): each element's tier is read on the item's own base (as not-floor-own-base), also for a search of any base of its
    /// class | IMPLIES: on another base of the class the same tier could start a little higher or lower (VERIFIED in RePoE's mods file: the four gloves
    /// and ring families have the same 9 tiers on every base checked).
    /// elemental (round 135): the version without Physical - its filters, its left-out elements and its words are Fire, Cold and Lightning only.
    /// CLAUDE-CHOICE(flat-any-version-family): the family (to Attacks or the weapon's local lines) is still chosen by all four elements, for both versions
    /// | IMPLIES: the two versions of one item always search the same family; only Physical's filter differs.
    /// CLAUDE-CHOICE(flat-any-version-tier): with no tier given, the elemental version takes the best tier among the item's Fire, Cold and Lightning lines
    /// only (the physical version among all four, as before) | IMPLIES: his gloves' T1 physical does not make the elemental version "T1 or better".
    /// </summary>
    public FlatAnyOffer? FlatAnyOn(TradeItem item, int? tier = null, bool elemental = false)
    {
        if (e.Stats is null) return null;
        var itemClass = e.ClassOf(item);
        List<(string Element, string? Id, IReadOnlyList<ModTiers.Tier>? Ladder)> Family(bool onWeapon) =>
            FlatElements.Select(f => e.Stats.ExplicitId(onWeapon ? f.Local : f.Attacks, itemClass) is { } id
                ? (f.Element, (string?)id, Ladder(item.BaseType, StatKeyOf(id))) : (f.Element, null, null)).ToList();
        static int Rolled(List<(string Element, string? Id, IReadOnlyList<ModTiers.Tier>? Ladder)> f) => f.Count(x => x.Ladder is { Count: > 0 });
        var attacks = Family(false);
        var weapon = Family(true);
        var local = Rolled(weapon) > Rolled(attacks) || (Rolled(weapon) == Rolled(attacks) && item.IsWeapon);
        var family = local ? weapon : attacks;
        if (Rolled(family) == 0) return null;
        var familyKeys = family.Where(x => x.Id is not null).Select(x => StatKeyOf(x.Id!)).ToHashSet(StringComparer.Ordinal);
        var asked = elemental ? family.Where(x => x.Element != "Physical").ToList() : family;
        var keys = asked.Where(x => x.Id is not null).Select(x => StatKeyOf(x.Id!)).ToHashSet(StringComparer.Ordinal);
        var n = tier ?? item.Mods.Where(m => m.Kind is "explicit" or "fractured" or "desecrated" or "crafted" && m.StatId != null && keys.Contains(m.StatKey))
            .Select(m => m.BestTier).Min() ?? FlatAnyDefaultTier;
        var filters = new List<FlatAnyFilter>();
        var missing = new List<string>();
        foreach (var (element, id, ladder) in asked)
        {
            // An element with no such tier on the base is left out of the group (the lead's brief: "simply leave that element out of the group, and say so").
            if (id is null || ladder?.FirstOrDefault(x => x.Number == n) is not { } t || Engine.SiteRange(t) is not { } range) { missing.Add(element); continue; }
            filters.Add(new FlatAnyFilter(element, id, range.Lo, ModTiers.AtRoll(t.Text, true)));
        }
        return filters.Count == 0 ? null : new FlatAnyOffer(n, local, filters, missing, elemental, familyKeys);
    }

    /// <summary>
    /// The line as he adds it: a pseudo line "added by you" with the app's id (FlatAnyId) and its tier on its tier chip (its one ModTier, no side).
    /// CLAUDE-CHOICE(flat-any-words): "Any one of flat Fire, Cold, Lightning or Physical damage to Attacks, this tier or better", the tier on the line's chip
    /// ("T2"), the elements left out after it ("- no Lightning at this tier") | IMPLIES: the words hold no number, so the line has no pencil slider and no
    /// "Exact" button (both are for a line with a number); the floors are in the search's "compared:" words (FlatAnyPart).
    /// The elemental version (offer.Elemental, round 135) has its own id (FlatAnyElementalId) and names Fire, Cold and Lightning only.
    /// side (round 135): "P" or "S" when the line takes the place of one of the item's flat damage lines (the price check's swap) - its tier then reads
    /// "P2" / "S2", so the page draws it in that section and counts it as the slot it took; "" (as round 132) for a line added in no slot.
    /// </summary>
    public static ItemMod FlatAnyLine(FlatAnyOffer offer, string side = "") => new()
    {
        Kind = "pseudo", StatId = offer.Elemental ? FlatAnyElementalId : FlatAnyId, ByYou = true,
        Text = $"Any one of flat {offer.ElementWords} {offer.DamageWords}, this tier or better"
               + (offer.Missing.Count > 0 ? $" - no {OrWords(offer.Missing)} at this tier" : ""),
        Tiers = [new ModTier("", side is "P" or "S" ? side + offer.Tier.ToString(CultureInfo.InvariantCulture) : "", offer.Tier, side == "P", null, null, null)],
    };

    /// <summary>
    /// His "any one flat damage" line as its own stat group, unless he unticked it: { "type": "count", "value": { "min": 1 }, "filters": [ each element at
    /// least its tier's lowest roll ] } - the shape the tablets' and Waystones' count groups have (Tablets.cs, MapBuying.cs) - beside the search's "and"
    /// group (StatGroups). His own flat damage line stays a line of its own: he unticks it himself to compare.
    /// CLAUDE-CHOICE(flat-any-floor-every-price): every price (as is, normalized, tier floor) asks each element's tier lowest roll, rounded down to 0.1 so
    /// that roll itself is found (MinWhole) | IMPLIES: the line asks the same in all three prices; similarPercent does not scale it.
    /// CLAUDE-CHOICE(flat-any-explicit-ids): each element by its explicit id only (the site's explicit filter finds fractured and crafted lines too,
    /// AffixKinds) | IMPLIES: 4 filters at most in the group; whether the site takes the group beside the item's other lines unsigned is HYPOTHESIS (it
    /// refused every search with a weight group, 15 of 15, the smallest 4 filters - OwnLeast's note).
    /// CLAUDE-CHOICE(flat-any-measure): the listings are measured on the elements' flat damage added up (each line's average, as the site counts it), his
    /// item's the same way | IMPLIES: a listing's card row reads "flat damage to attacks, fire, cold, lightning, physical added up"; a listing with T2 fire beside his T2 cold is "better" or
    /// "worse" by the two averages, not "as good".
    /// </summary>
    Part? FlatAnyPart(TradeItem item, ItemMod mod, PriceOptions o)
    {
        if (!IsFlatAny(mod) || o.Remove?.Contains(mod.StatKey) == true) return null;
        if (FlatAnyOn(item, mod.BestTier, IsFlatAnyElemental(mod)) is not { } offer) return null;
        var group = new JsonObject
        {
            ["type"] = "count",
            ["value"] = new JsonObject { ["min"] = 1 },
            ["filters"] = new JsonArray(offer.Filters.Select(f => (JsonNode)new JsonObject { ["id"] = f.StatId, ["value"] = MinWhole(f.Least) }).ToArray()),
        };
        static string F(double v) => (Math.Floor(v * 10 + 1e-6) / 10).ToString("0.#", CultureInfo.InvariantCulture);
        var elements = OrWords(offer.Filters.Select(f => f.Element.ToLowerInvariant()).ToList());
        var floors = string.Join(", ", offer.Filters.Select(f => $"{f.Element.ToLowerInvariant()} {F(f.Least)}+"));
        var left = offer.Missing.Count > 0 ? $"; no {OrWords(offer.Missing.Select(x => x.ToLowerInvariant()).ToList())} at T{offer.Tier} on this base" : "";
        var what = $"any one of flat {elements} {offer.DamageWords.ToLowerInvariant()} at T{offer.Tier} or better ({floors}{left}; a pseudo modifier you added)";
        var keys = offer.Filters.ToDictionary(f => StatKeyOf(f.StatId), _ => 1.0);
        var measure = $"flat {offer.DamageWords.ToLowerInvariant()}, {string.Join(", ", offer.Filters.Select(f => f.Element.ToLowerInvariant()))} added up";
        return new Part(group, what, [mod.StatKey], new Measure(measure, keys), Group: true);
    }

    /// <summary>
    /// A timeless jewel's seed as its own stat group (StatIndex.TimelessChoices): { "type": "count", "value": { "min": 1 }, "filters": [ every conqueror's
    /// line of the jewel, each the seed exactly (min and max) ] } - the search of his picture, Dillon 12-29 16:03 UTC: "it searches Olroth, Metamed, and
    /// Varana, and just doesn't count one of them. And then what we care about is searching the seed. That's all we care about." Null when the line is no
    /// conquering line, has no seed, or he unticked it.
    /// CLAUDE-CHOICE(timeless-seed-exact): the seed is asked exactly, its own number as min and max, in every price (as is, normalized, tier floor) - his
    /// picture's 862 to 862; similarPercent and Exact do not touch it | IMPLIES: a jewel of another seed is never compared, however close its number.
    /// CLAUDE-CHOICE(timeless-seed-measure): the listings are measured on the seed (each one's conquering line, whichever conqueror, and the stat's plain key
    /// for a listing whose line the site gives without its choice) | IMPLIES: every listing the search finds is "as good" on it.
    /// </summary>
    Part? TimelessPart(ItemMod mod, PriceOptions o)
    {
        if (mod.StatId is null || mod.Value is not { } value || o.Remove?.Contains(mod.StatKey) == true) return null;
        var choices = e.Stats.TimelessChoices(mod.StatKey);
        if (choices.Count == 0) return null;
        var seed = (int)Math.Round(value);
        var group = new JsonObject
        {
            ["type"] = "count",
            ["value"] = new JsonObject { ["min"] = 1 },
            ["filters"] = new JsonArray(choices.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["value"] = new JsonObject { ["min"] = seed, ["max"] = seed } }).ToArray()),
        };
        var keys = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (id, _) in choices) { keys[StatKeyOf(id)] = 1; keys[StatKeyOf(id).Split('|')[0]] = 1; }
        var names = OrWords(choices.Select(c => c.Name).ToList());
        return new Part(group, $"seed {seed} by any of {names} (a timeless jewel: its seed only)", [mod.StatKey], new Measure($"seed (any of {names})", keys, AnyKind: true), Group: true);
    }

    /// <summary>The page's words for a timeless jewel's seed line he searches (TimelessPart), or null when the line is no conquering line.</summary>
    string? TimelessWhy(ItemMod mod) => e.Stats.TimelessChoices(mod.StatKey) is { Count: > 0 } choices
        ? $"its seed, by any of {OrWords(choices.Select(c => c.Name).ToList())} (a timeless jewel is searched by its seed only)" : null;

    /// <summary>
    /// Round 154: each of his ticked OR groups (PriceOptions.Or) as one stat group of its own - { "type": "count", "value": { "min": 1 }, "filters": [ each
    /// line's filter as that line would be asked alone - its floor, its Exact ] } - round 132's count group (FlatAnyPart), sent beside the "and" group
    /// (StatGroups); its lines' own parts leave the search's other parts, so none is asked twice. Dillon 01-02 (round 154): "I'd love to build in a way to
    /// do ORs ... And then you can keep adding more ORs for it." A group none of whose lines has a part (none searchable) sends nothing; an unticked group
    /// has no part (WithOrKeys unticks its lines).
    /// A line's part is in a group when every key it covers is one of the group's; a part that is a group itself (the any-one flat damage line, a timeless
    /// seed) or a total checked without its runes (OwnLeast) never is.
    /// CLAUDE-CHOICE(or-group-place): the group's part takes the place of its first line's part among the search's parts | IMPLIES: a search that finds
    /// nothing (drop-on-empty) drops the group whole when it is last, never one of its lines.
    /// CLAUDE-CHOICE(or-group-measure): the listings are measured on the group as one measure named "any one of: <its lines>" (Measure.AnyOf), each line as
    /// it would be measured alone; a line whose number his item does not have is measured against the floor it is searched at | IMPLIES: the card shows one
    /// row for the group, with the line it was judged on.
    /// </summary>
    List<Part> OrParts(TradeItem item, List<Part> parts, PriceOptions o)
    {
        if (o.Or is not { Count: > 0 } groups) return parts;
        var result = parts.ToList();
        foreach (var g in groups.Where(g => g.Ticked))
        {
            var keys = g.Keys.ToList();
            var members = result.Where(p => !p.Group && p.OwnLeast is null && p.Keys.Count > 0 && p.Keys.All(keys.Contains)).ToList();
            if (members.Count == 0) continue;
            var at = members.Min(result.IndexOf);
            members = members.OrderBy(p => p.Keys.Min(keys.IndexOf)).ToList();
            var lines = members.Select(p => ListingGrades.Value(p.Measure, item, e.Settings) is not null ? p.Measure
                : p.Measure with { Set = p.Filter["value"]?["min"]?.GetValue<double>() ?? p.Filter["value"]?["max"]?.GetValue<double>() }).ToList();
            var filter = new JsonObject
            {
                ["type"] = "count",
                ["value"] = new JsonObject { ["min"] = 1 },
                ["filters"] = new JsonArray(members.Select(p => (JsonNode)p.Filter.DeepClone()).ToArray()),
            };
            var measureKeys = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var p in members) foreach (var k in p.Measure.Keys.Keys) measureKeys.TryAdd(k, 1);
            var measure = new Measure($"any one of: {string.Join(" / ", lines.Select(x => x.Name))}", measureKeys) { AnyOf = lines };
            var what = $"any one of these {members.Count} (an OR group, count 1): {string.Join(" / ", members.Select(p => p.What))}";
            foreach (var p in members) result.Remove(p);
            result.Insert(Math.Min(at, result.Count), new Part(filter, what, members.SelectMany(p => p.Keys).Distinct().ToList(), measure, Group: true));
        }
        return result;
    }

    Plan MakePlan(TradeItem item, PriceOptions o)
    {
        o = o.WithOrKeys(); // round 154: his OR groups' lines ticked (or unticked) as their groups are, then made one count group each (OrParts)
        var s = e.Settings;
        var pct = o.Share(s); // similarPercent, or the shop read's 100 (PriceOptions.Percent, round 115)
        // His search terms (the pseudo lines he added) go in any search, a unique's too; his "any one flat damage" line (round 132) as its count group.
        var termParts = item.Mods.Select(m => TermPart(item, m, o, pct) ?? FlatAnyPart(item, m, o)).OfType<Part>().ToList();
        if (ExchangeRate(item) is { } rate)
            return new Plan(new PriceResult("currency", rate.Ex * item.StackSize, 0, $"Currency Exchange: {e.Format(rate.Ex)} each, last {rate.Hours} h"), "currency", null, [], "");
        // A currency item the exchange has no rate for (release day: a new currency's exchange id has no name yet).
        // CLAUDE-CHOICE(new-currency-trade-search): a currency item (Rarity: Currency) with no exchange rate that no list knows is searched on the trade
        // site by its type (one search, the median as for items) when the site lists it, with the note "not on the Currency Exchange list yet"; otherwise
        // "not on the Currency Exchange or the trade site's list yet" (never "no attack damage") | IMPLIES: until the re-read gives its exchange id, its
        // price is from listings.
        // CLAUDE-CHOICE(known-currency-no-rate): a currency the game's files or RePoE know but the exchange has no rate for is not searched (as before:
        // no request), its reason now "no Currency Exchange trades in the last 24 hours" | IMPLIES: a stash tab of rare currencies makes no new searches.
        if (item.Rarity == "Currency")
        {
            var currencyName = item.BaseType.Length > 0 ? item.BaseType : item.TypeLine;
            // R8 (the T1b review): the notes say what is true - with no rates loaded (offline) the exchange said nothing about this currency.
            var noRates = e.Rates.All.Count <= 1;
            var exchange = noRates ? "the Currency Exchange rates did not load" : $"{currencyName} is not on the Currency Exchange list yet";
            if (e.BaseKnown(currencyName))
                return new Plan(new PriceResult("skipped", null, 0, noRates ? $"the Currency Exchange rates did not load, so {currencyName} has no price"
                    : $"no Currency Exchange trades of {currencyName} in the last 24 hours"), "skipped", null, [], "");
            if (!e.BaseListed(currencyName))
                return new Plan(new PriceResult("skipped", null, 0, $"{exchange}; {e.NotListedNote(currencyName)}"), "skipped", null, [], "");
            return new Plan(null, "similar", parts => Query(q =>
            {
                q["type"] = currencyName;
                if (parts.Count > 0) q["stats"] = StatGroups(parts);
            }), [.. termParts], $"{currencyName} ({exchange.Replace(currencyName + " is ", "")})", true);
        }

        var n = RuneAdjust.AsSite(item, s.IgnoreRunes, o.IronRunes);
        // A unique the trade site does not list yet cannot be searched by its name.
        // CLAUDE-CHOICE(new-unique-search): its base's uniques (type + rarity unique) when the site lists the base, else its class's uniques by category,
        // with any lines he ticks; the note says "the trade site does not list Stormcaller's Promise yet - uniques on Voltaic Spear searched" | IMPLIES:
        // the price is a range across uniques until the site lists it; nothing of his unique-lines.json is written by the app.
        if (item.Rarity == "Unique" && item.Name.Length > 0 && !e.UniqueListed(item.Name, item.BaseType)
            && (e.BaseListed(item.BaseType) || (e.ClassOf(item) is { } uniqueClass && e.CategoryFor(uniqueClass) != null)))
        {
            var byBase = e.BaseListed(item.BaseType);
            var uniqueCategory = byBase ? null : e.CategoryFor(e.ClassOf(item)!);
            var newParts = new List<Part>();
            if (o.Add is { } addNew)
                foreach (var key in addNew)
                    if ((NotableMatcher.Single(item, key, s, e.Stats, o.AsIs, o.Normalized, o.Exact) ?? NotableMatcher.UniqueImplicit(item, key, s, e.Stats, o.AsIs, o.Normalized, o.Exact)) is { } added)
                        newParts.Add(LinePart(added));
            newParts.AddRange(termParts);
            foreach (var hand in NotableMatcher.HandAdded(item, s, e.Stats, o))
                if (newParts.All(p => p.Filter["id"]?.GetValue<string>() != hand.StatId)) newParts.Add(LinePart(hand));
            newParts = OrParts(item, newParts, o); // round 154
            var newCorrupted = AsksCorrupted(item, o);
            var on = byBase ? item.BaseType : e.ClassOf(item)!;
            // His "at least" boxes (UniqueBoxes), on a unique the site does not list yet as on a listed one.
            var (newEquipment, newBoxWhat) = UniqueBoxes(o);
            if (SocketsAsked(item)) { newEquipment["rune_sockets"] = Min(item.OpenSockets); newBoxWhat.Add(SocketsWhat(item)); }
            if (o.MinItemLevel is { } newLevel) newBoxWhat.Add($"item level {newLevel}+");
            return new Plan(null, "unique", parts => Query(q =>
            {
                if (byBase) q["type"] = item.BaseType;
                var typeFilters = new JsonObject { ["rarity"] = new JsonObject { ["option"] = "unique" } };
                if (uniqueCategory != null) typeFilters["category"] = new JsonObject { ["option"] = uniqueCategory };
                if (o.MinItemLevel is { } newAtLeast) typeFilters["ilvl"] = new JsonObject { ["min"] = newAtLeast };
                var filters = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = typeFilters } };
                if (newEquipment.Count > 0) filters["equipment_filters"] = new JsonObject { ["filters"] = newEquipment.DeepClone() };
                if (UniqueMisc(newCorrupted, AsksCultivated(item, parts)) is { } newMisc) filters["misc_filters"] = newMisc;
                q["filters"] = filters;
                if (parts.Count > 0) q["stats"] = StatGroups(parts);
            }), newParts, string.Join("; ", new[] { $"{e.NotListedNote(item.Name, unique: true)} - uniques on {on} searched" + (newCorrupted ? "; corrupted" : "")
                + (AsksCultivated(item, newParts) ? "; cultivated" : "") }
                .Concat(newBoxWhat)), null, Figures(item, n, defences: true, TypedBoxes(o)));
        }
        if (item.Rarity == "Unique" && item.Name.Length > 0)
        {
            // A timeless jewel is searched by its seed alone, by any conqueror (TimelessPart), in place of the unique's key lines; his ticks still add
            // lines, and with the seed unticked it is searched by its name alone, as before.
            var seed = item.Mods.Select(m => TimelessPart(m, o)).OfType<Part>().FirstOrDefault();
            var timeless = item.Mods.Any(m => m.StatId != null && e.Stats.IsTimeless(m.StatKey));
            // His ticks change a unique's search too (12-06 01:18): a key line he unticks is left out, a line he ticks is added to the same-unique search.
            List<Part> keyParts = timeless ? (seed is null ? [] : [seed]) : UniqueLineFilters(item, o);
            var uniqueParts = keyParts.Where(p => o.Remove is null || !p.Keys.Any(o.Remove.Contains)).ToList();
            if (o.Add is { } add)
                foreach (var key in add)
                    if (uniqueParts.All(p => !p.Keys.Contains(key))
                        && (NotableMatcher.Single(item, key, s, e.Stats, o.AsIs, o.Normalized, o.Exact) ?? NotableMatcher.UniqueImplicit(item, key, s, e.Stats, o.AsIs, o.Normalized, o.Exact)) is { } added)
                        uniqueParts.Add(LinePart(added));
            uniqueParts.AddRange(termParts);
            // His augments and corruptions go in a unique's search too.
            foreach (var hand in NotableMatcher.HandAdded(item, s, e.Stats, o))
                if (uniqueParts.All(p => p.Filter["id"]?.GetValue<string>() != hand.StatId)) uniqueParts.Add(LinePart(hand));
            uniqueParts = HisLinesFirst(item, uniqueParts);
            // The seed is kept longest when a search finds nothing (drop-on-empty drops the last part).
            if (seed is not null && uniqueParts.Remove(seed)) uniqueParts.Insert(0, seed);
            uniqueParts = OrParts(item, uniqueParts, o); // round 154
            var uniqueCorrupted = AsksCorrupted(item, o);
            // His "at least" boxes (UniqueBoxes): the site's equipment filters beside the name, as a similar item's figures are searched.
            var (uniqueEquipment, uniqueBoxWhat) = UniqueBoxes(o);
            if (SocketsAsked(item)) { uniqueEquipment["rune_sockets"] = Min(item.OpenSockets); uniqueBoxWhat.Add(SocketsWhat(item)); }
            if (o.MinItemLevel is { } uniqueLevel) uniqueBoxWhat.Add($"item level {uniqueLevel}+");
            return new Plan(null, "unique", parts => Query(q =>
            {
                q["name"] = item.Name;
                q["type"] = item.BaseType;
                var filters = new JsonObject();
                if (o.MinItemLevel is { } uniqueAtLeast)
                    filters["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["ilvl"] = new JsonObject { ["min"] = uniqueAtLeast } } };
                if (uniqueEquipment.Count > 0) filters["equipment_filters"] = new JsonObject { ["filters"] = uniqueEquipment.DeepClone() };
                if (UniqueMisc(uniqueCorrupted, AsksCultivated(item, parts)) is { } uniqueMisc) filters["misc_filters"] = uniqueMisc;
                if (filters.Count > 0) q["filters"] = filters;
                if (parts.Count > 0) q["stats"] = StatGroups(parts);
                FullTabletsOnly(item, q);
            }), uniqueParts, string.Join("; ", new[] { "same unique" + (uniqueCorrupted ? "; corrupted" : "") + (AsksCultivated(item, uniqueParts) ? "; cultivated" : "") }.Concat(uniqueBoxWhat)), null,
                Figures(item, n, defences: true, TypedBoxes(o)));
        }

        var matchedAll = Match(item, o);
        var compared = ComparedLines(item, o);
        // The totals he ticked replace the lines they add up (Dillon 12-06 05:12: "search for total elemental resistance rather than to search for the
        // resistances individually"), and a catalogue total of the same id; so does a search term of his own on a catalogue total's id.
        // T81: a resistance line in the search is asked as its resistance total (AskedTotals), never on its own beside it.
        var asked = AskedTotals(item, o, compared);
        var totalParts = asked.Where(x => x.Ticked).Select(x => (x.Def.Id, Part: TotalPart(item, x.Def, o, pct, true))).Where(x => x.Part is not null).ToList();
        var resParts = asked.Where(x => !x.Ticked).Select(x => (x.Def.Id, Part: TotalPart(item, x.Def, o, pct, false))).Where(x => x.Part is not null).ToList();
        // Every stat an asked total adds up leaves the line-by-line search; a resistance line never is searched on its own (T81) - asked as its total, or
        // left out with the total he unticked (F3), or carried by his own search term on it.
        var inTotals = totalParts.Concat(resParts).SelectMany(x => x.Part!.Keys).ToHashSet();
        foreach (var t in PseudoTotals.Where(t => ResistanceTotals.Contains(t.Id)))
            inTotals.UnionWith(Weights(t).Keys);
        // CLAUDE-CHOICE(res-line-own): a resistance line he ticked after the page folded it into its total is searched on its own, beside the total -
        // the first price still folds every resistance line into its total, as fix pass 2 does. Dillon 12-13 his time (a Topaz Ring, its "+35(31-35)% to Lightning Resistance" box dead beside the ticked "+65% total Elemental Resistance"): "you have made it un selectable for if i do actually want that lighting res to be part of the search it can flip once but after that if the user resets it it shoudl not" | IMPLIES: this CHANGES fix pass 2's "a
        // resistance line is never searched on its own" for a line he ticks; a line he unticks again folds back; a click on a line no longer ticks its total.
        if (o.ResOwn is { Count: > 0 } ownRes) inTotals.ExceptWith(ownRes);
        var replaced = totalParts.Concat(resParts).Select(x => x.Id).Concat(item.Mods.Where(m => m.Kind == "pseudo" && m.StatId != null).Select(m => m.StatId!)).ToHashSet();
        var matched = matchedAll with
        {
            // His augment or corruption keeps its own filter beside a total he ticked (it is no line the total adds up - the lead's round 9 fix).
            Affixes = compared.Where(m => (m.OwnKind || !inTotals.Contains(StatKeyOf(m.StatId))) && !(m.Pseudo is { } pseudoId && replaced.Contains(pseudoId))).ToList(),
        };
        // Only the sockets a rune can go in (OpenSockets), as the filter they are searched by counts them.
        var openSockets = item.OpenSockets;
        var socketsMatter = s.SocketsImportantAt > 0 && openSockets >= s.SocketsImportantAt || SocketsAsked(item);
        var rarity = SearchedRarity(item, o);
        var asNormal = AsNormal(item, o);
        var weaponMatters = item.IsWeapon && n.Dps >= s.WeaponDpsFloor && !asNormal;
        // A body armour's or shield's defences and resistances together (Dillon 12-12, at BlockOf), as a weapon's damage.
        var block = BlockOf(item);
        var defencesMatter = DefencesMatter(item, o);
        // His total boxes (PriceOptions.Figures), the site's filter names only: a number he typed makes the item searchable, as a line does - a made
        // spear with no affixes and "DPS 700" is searched (Dillon 12-06: "oftentimes I like just skip filling out the prefixes and just start looking that way").
        var boxes = o.Figures?.Where(kv => FigureFilters.Any(f => f.Key == kv.Key)).ToList() ?? [];
        var boxAsks = boxes.Any(kv => kv.Value is not null);
        // An item that is searched only because a box asks (it would be "nothing notable" otherwise) searches the boxes alone: its own figures, which
        // its boxes show empty, are not added unseen (the round 11 review's finding 1: "Energy Shield 400" on a nothing-notable helmet also sent armour).
        // T58: the item's own corruption, ticked from the start (own-corruption-ticked), never makes an item searched alone - so a corrupted item with nothing
        // notable stays "nothing notable" (no request) unless he ticks it.
        var ownDefault = NotableMatcher.OwnByDefault(item, o);
        var onlyBoxes = matched.Affixes.All(m => ownDefault.Contains(m.StatId)) && totalParts.Count == 0 && resParts.Count == 0 && termParts.Count == 0 && !socketsMatter && !weaponMatters && !defencesMatter;
        var itemClass = e.ClassOf(item);
        var category = itemClass != null ? e.CategoryFor(itemClass) : null;
        // A base or class no list knows (release day) with nothing notable on it.
        // CLAUDE-CHOICE(new-thing-floor-search): an item of a new base or new class with nothing notable on it still gets one search, by its base alone
        // ("the base's floor"), in place of "nothing notable" | IMPLIES: one more search per such copy; a white or magic new base gets a price as a
        // crafting base.
        var newThing = !e.BaseKnown(item.BaseType) || (itemClass is { } nc && e.Names.GameClassId(nc) is null && !e.Names.RePoEClasses.Contains(nc));
        var floorSearch = onlyBoxes && !boxAsks && newThing && (e.BaseListed(item.BaseType) || category != null);
        // CLAUDE-CHOICE(rarity-pick-searches): a rarity he picked on an item with nothing notable on it searches its base at that rarity, in place of "nothing
        // notable"; the item's own rarity, unpicked, changes nothing there | IMPLIES: copying a white item still makes no search until he picks.
        // An item level he ticked does the same (LevelAsked).
        // His press on "Search again" does the same, whatever he picked (PriceOptions.Pressed).
        var baseAlone = onlyBoxes && !boxAsks && !floorSearch && (o.Rarity is not null || o.LevelAsked || o.Pressed);
        if (onlyBoxes && !boxAsks && !floorSearch && !baseAlone)
            return new Plan(new PriceResult("skipped", null, 0,
                $"nothing notable: no notable affix, {openSockets} {(item.BoundSockets > 0 ? "free " : "")}socket{(openSockets == 1 ? "" : "s")} (counts from {s.SocketsImportantAt}), "
                + (item.IsWeapon ? $"{n.Dps:0} damage per second (counts from {s.WeaponDpsFloor:0})"
                    : block is not null ? $"defences {block.Raised:0}% over its base + {block.Resistances:0}% resistances = {block.Score:0} (counts from {s.DefenceBlockFloor:0})"
                    : "no attack damage")), "skipped", null, [], "");

        // CLAUDE-CHOICE(jewel-charm-by-base): a jewel or a charm starts searched by its own base, as before 12-12 (a Ruby is not an Emerald, and each charm
        // does its own thing); his box now lets him search any | IMPLIES: a stash tab's jewels and charms are priced as they were.
        var startsByBase = itemClass is "Jewel" or "UtilityFlask";
        // His "This base only" box when he has set it (12-06 01:24), else as the catalogue says; with no trade category for the class, only the base can be searched.
        // The catalogue's say on the base counts for the lines a ticked total replaced too.
        var matchBase = category == null || floorSearch || (o.MatchBase ?? (baseAlone || asNormal || startsByBase || compared.Any(m => m.MatchBase)));
        // CLAUDE-CHOICE(new-base-search): "This base only" searches `type` only when the trade site's item list has the base; otherwise the search is by
        // category with the note "the trade site does not list Voltaic Spear yet - any Spear searched" | IMPLIES: a refreshed item list (3.3) is what
        // allows a base search.
        string? baseNote = null;
        if (matchBase && !e.BaseListed(item.BaseType))
        {
            if (category != null)
            {
                matchBase = false;
                baseNote = item.BaseType.Length == 0 ? $"base not recognised in the magic name - any {itemClass} searched"
                    : $"{e.NotListedNote(item.BaseType)} - any {itemClass} searched";
            }
            // CLAUDE-CHOICE(no-category-unlisted-base): a class with no trade category whose base the site's list (when the app has it) lacks, or a magic
            // name with no base found, has nothing the site could be searched by: no search, the reason said | IMPLIES: such an item shows "skipped"
            // until the site lists the base or the class gets a category; with no copy of the list, its base is searched as before.
            else if (item.BaseType.Length == 0 || e.TradeItems != null)
                return new Plan(new PriceResult("skipped", null, 0, item.BaseType.Length == 0
                    ? $"base not recognised in the magic name, and {itemClass ?? "its class"} has no trade category: nothing to search by"
                    : $"{e.NotListedNote(item.BaseType)}; and {itemClass ?? "its class"} has no trade category: nothing to search by"), "skipped", null, [], "");
        }
        // A whole class is named as the site's category names it: "any Trap", "any Quarterstaff", "any Shield" - not the game's "TrapTool", "Warstaff".
        var classWords = e.CategoryOptions.FirstOrDefault(x => x.Id == category).Text is { Length: > 0 } siteWords
            ? siteWords.StartsWith("Any ", StringComparison.Ordinal) ? "any " + siteWords[4..] : "any " + siteWords : itemClass;
        var what = new List<string> { matchBase ? item.BaseType : classWords ?? item.BaseType, rarity == "nonunique" ? "any rarity" : $"{rarity} items only" };
        if (asNormal) what.Add("without this item's modifiers");
        else if (baseAlone && item.Mods.Any(m => m.Kind != "pseudo")) what.Add("no line of it asked (nothing notable on this one)");
        if (floorSearch) what.Add("the base's floor (a new base or class, nothing notable on it)");
        if (baseNote != null) what.Add(baseNote);
        // Its item level ticked (Dillon 12-06 05:09: "if you check the checkbox, it even checks item level"; on every item since 12-12, WithLevel).
        if (o.MinItemLevel is { } minLevel) what.Add($"item level {minLevel}+");
        var corrupted = AsksCorrupted(item, o);
        if (corrupted) what.Add("corrupted");

        // The figures searched, in order: the item's own, each at similarPercent of it, as before; then his total boxes change them.
        var figures = new List<(string Key, double Least, string What)>();
        var own = new Dictionary<string, double>(StringComparer.Ordinal);
        void OwnFigure(string key, double value, string name)
        {
            // S3 (the T1a review): searched by his boxes alone, the item's own figures are neither searched nor shown as where a box starts (OwnFigures).
            if (onlyBoxes || asNormal) return;
            own[key] = value;
            figures.Add((key, value * pct, $"{name} {value * pct:0}+"));
        }
        if (item.IsWeapon)
        {
            // The damage-split rule (DamageSplit), the same one the listings are measured by (Figures).
            var (physical, elemental) = DamageSplit(n);
            if (physical) OwnFigure("pdps", n.Pdps ?? 0, "physical dps");
            if (elemental) OwnFigure("edps", n.Edps ?? 0, "elemental dps");
        }
        // An entry with compareDefences false leaves the item's defences out (Dillon 12-05, gloves: "it's less important to have high armor on the gloves").
        if (matched.CompareDefences)
        {
            if (n.Armour is > 0) OwnFigure("ar", n.Armour.Value, "armour");
            if (n.Evasion is > 0) OwnFigure("ev", n.Evasion.Value, "evasion");
            if (n.EnergyShield is > 0) OwnFigure("es", n.EnergyShield.Value, "energy shield");
        }
        // His boxes: a number replaces the item's own figure (or is added), searched as typed - not scaled to quality or to similarPercent
        // (the number is the site's own, at 20% quality: site-quality); an emptied box takes the figure out of the search.
        // CLAUDE-CHOICE(box-as-typed): a number he typed is the search's "at least" itself, in every price (as is, normalized, tier floor alike) | IMPLIES:
        // a box left as it started still searches similarPercent (90%) of the item's own figure, as before; retyping the same number changes nothing.
        foreach (var (key, typed) in boxes)
        {
            var at = figures.FindIndex(f => f.Key == key);
            if (typed is not { } least)
            {
                if (at >= 0) figures.RemoveAt(at);
                continue;
            }
            var figure = (key, least, $"{FigureMeasureName(key)} {least.ToString("0.#", CultureInfo.InvariantCulture)}+ (your box)");
            if (at >= 0) figures[at] = figure;
            else figures.Add(figure);
        }
        var equipment = new JsonObject();
        foreach (var (key, least, figureWhat) in figures)
        {
            equipment[key] = Min(least);
            what.Add(figureWhat);
        }
        // A copied item's own figure searched at the site's quality, above what its copy shows (RuneAdjust.AsSite); not a number he typed, nor elemental damage.
        if (RuneAdjust.RaisedToSite(item) && figures.Any(f => f.Key != "edps" && own.ContainsKey(f.Key) && boxes.All(b => b.Key != f.Key)))
            what.Add("counted at 20% quality, as the trade site counts them");
        // With Greater Iron Runes (PriceOptions.IronRunes): said whenever one of the item's own figures is searched.
        // CLAUDE-CHOICE(iron-runes-site-filter): the trade site filters each listing by its own figures, with the runes it has - so the search finds
        // listings whose own number reaches 90% of his with Greater Iron Runes, and the cards then count theirs with Greater Iron Runes too | IMPLIES: a
        // listing holding weaker runes (or none) can be left out by the site although Iron Runes would lift it to his number.
        if (o.IronRunes && RuneAdjust.IronRunesChange(item) && figures.Any(f => f.Key != "edps" && own.ContainsKey(f.Key) && boxes.All(b => b.Key != f.Key)))
            what.Add($"with a Greater Iron Rune in {RuneAdjust.IronSocketWords(item)} ({RuneAdjust.GreaterIronRune:0}% each)");
        if (socketsMatter) { equipment["rune_sockets"] = Min(openSockets); what.Add(SocketsWhat(item)); }

        // The notable lines, most important first. Lines compared through one of the site's totals (the resistances) make one part per total,
        // last: their sum on this item (all elemental resistances count three times in the elemental total) at the similar percent.
        // CLAUDE-CHOICE(his-totals-first): the totals he ticked and the search terms he added come first, as the most important parts - so a search that
        // finds nothing drops the catalogue's least important line before any of his (drop-on-empty drops the last part).
        var parts = new List<Part>();
        parts.AddRange(totalParts.Select(x => x.Part!));
        parts.AddRange(termParts);
        // His lines added by hand before the catalogue's (CLAUDE-CHOICE(hand-added-kept-longest)).
        parts.AddRange(HisLinesFirst(item, matched.Affixes.Where(m => m.Pseudo is null).Select(LinePart)));
        // T81's resistance totals where the catalogue's resistance total stood: after the lines, so a search that finds nothing drops them first, as before.
        parts.AddRange(resParts.Select(x => x.Part!));
        foreach (var total in matched.Affixes.Where(m => m.Pseudo is not null).GroupBy(m => m.Pseudo!))
        {
            var sum = total.Sum(m => (m.Value ?? 0) * m.Times * (m.Exact ? 1 : pct));
            var name = e.Stats.TextForKey(total.Key[(total.Key.IndexOf('.') + 1)..]) ?? total.Key;
            parts.Add(new Part(new JsonObject { ["id"] = total.Key, ["value"] = Min(sum) }, name.Replace("#", sum.ToString("0.#", CultureInfo.InvariantCulture) + "+"),
                total.Select(m => StatKeyOf(m.StatId)).Distinct().ToList(), new Measure(name, TotalKeys(total.Key, total, o))));
        }

        // Round 154: each of his ticked OR groups as one count group, in the place of its first line (OrParts).
        parts = OrParts(item, parts, o);
        // T56: the "not" group of the other gold lines (NotGroupFor), when he turned it on.
        var not = o.NotOtherGold ? NotGroupFor(item, itemClass, parts) : null;
        if (not is { Lines.Count: > 0 })
            what.Add($"none of {not.Lines.Count} other gold line{(not.Lines.Count == 1 ? "" : "s")} at their gold tiers"
                     + (not.Capped.Count > 0 ? $" ({not.Capped.Count} more left out: the cap of {NotGroupCap})" : ""));
        return new Plan(null, "similar", ps => Query(q =>
        {
            if (matchBase) q["type"] = item.BaseType;
            var typeFilters = new JsonObject { ["rarity"] = new JsonObject { ["option"] = rarity } };
            // The site's item level filter sits with the type filters (as BaseTracker's crafting bases search it).
            if (o.MinItemLevel is { } atLeast) typeFilters["ilvl"] = new JsonObject { ["min"] = atLeast };
            if (!matchBase && category != null) typeFilters["category"] = new JsonObject { ["option"] = category };
            var filters = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = typeFilters } };
            if (equipment.Count > 0) filters["equipment_filters"] = new JsonObject { ["filters"] = equipment.DeepClone() };
            if (corrupted) filters["misc_filters"] = CorruptedFilter();
            q["filters"] = filters;
            var stats = ps.Count > 0 ? StatGroups(ps) : new JsonArray();
            if (not is { Lines.Count: > 0 }) stats.Add(NotFilters(not));
            if (stats.Count > 0) q["stats"] = stats;
            FullTabletsOnly(item, q);
        }), parts, string.Join("; ", what), matchBase,
            asNormal ? Figures(item, new RuneAdjust.Numbers(null, null, null, null, null), false, o.Figures) : Figures(item, n, matched.CompareDefences, o.Figures), own, not);
    }

    /// <summary>A tablet's search by the lines he ticked asks for full ones too (Dillon 12-17 06:31 UTC: "when you're looking for results, make sure you're
    /// looking for ones that have full usages, because the ones that are semi are people trying to scam"). Any other item's is left as it is.</summary>
    static void FullTabletsOnly(TradeItem item, JsonObject q)
    {
        if (!TabletStats.IsTablet(item) || TabletStats.FullUses(item) is not (> 1 and var full)) return;
        if (q["stats"] is JsonArray stats) stats.Add(TabletPricer.UsesGroup(full));
        else q["stats"] = new JsonArray(TabletPricer.UsesGroup(full));
    }

    /// <summary>A named unique's key lines (unique-lines.json), each at its share of this copy's roll.</summary>
    List<Part> UniqueLineFilters(TradeItem item, PriceOptions o)
    {
        var spec = e.Uniques.Uniques.FirstOrDefault(u => u.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
        if (spec == null) return [];
        var parts = new List<Part>();
        foreach (var line in spec.Lines)
        {
            var want = StatIndex.Normalize(line.Text);
            var mod = item.Mods.FirstOrDefault(m => !(e.Settings.IgnoreRunes && m.Kind == "rune") && m.StatId != null
                                                    && e.Stats.TextForKey(m.StatKey) is { } text && StatIndex.Normalize(text) == want);
            if (mod?.Value is not { } value || mod.StatId is null) continue; // the line is not on this copy
            // CLAUDE-CHOICE(shop-share-over-line-percent): the shop read's 100 (PriceOptions.Percent, round 115) comes before a key line's own percent in
            // unique-lines.json | IMPLIES: a unique in his shop is compared with copies that roll every key line at least as high as his.
            var share = (o.Percent ?? line.Percent ?? e.Settings.Pricing.SimilarPercent) / 100.0;
            var id = e.Stats.HasId("explicit." + mod.StatKey) ? "explicit." + mod.StatKey : mod.StatId;
            // CLAUDE-CHOICE(unique-key-line-negative-floor): the share widens the floor downward whatever the value's sign - value less |value| x
            // (1 - share): 90% of +50 is 45 as before, and -20 (a "reduced" line the site counts as a negative "increased") gives -22, where value x
            // share gave -18 and missed the larger reductions (round 17's fix pass F1) | IMPLIES: a negative key line finds rolls a tenth past his own.
            var exact = o.IsExact(mod.StatKey);
            var least = exact ? value : value - Math.Abs(value) * (1 - share);
            parts.Add(new Part(new JsonObject { ["id"] = id, ["value"] = exact ? MinWhole(least) : Min(least) },
                $"{line.Text.Replace("#", least.ToString("0.#", CultureInfo.InvariantCulture) + "+")}{(exact ? $" ({ExactWords})" : "")}",
                [mod.StatKey], new Measure(line.Text, new Dictionary<string, double> { [mod.StatKey] = 1 }, AnyKind: true)));
        }
        return parts;
    }

    // ---- T56: the "not" group of the other gold lines ----

    /// <summary>
    /// CLAUDE-CHOICE(not-cap): at most 20 lines go in the "not" group, the catalogue's first (its order is most important first), then his gold stars'; the
    /// rest are named on the page and in the search's words as left out | IMPLIES: a class with more gold lines than that is not barred from the rest.
    /// The trade site's own limit on a search's filters is HYPOTHESIS (not found in this app's code or its copies of the site's lists; nothing was sent to
    /// find it): a search the site refuses as too large shows as the price's error, as any refused search does.
    /// </summary>
    public const int NotGroupCap = 20;

    /// <summary>
    /// T56 (Dillon 12-07 15:48 UTC: "it'd be great if we could have like a filter out gold star stat, like additional gold star stats, like as a button when
    /// we are converting it to like a monitor" / "My thought, honestly, is just to have a button to like to our search append a like not all of the gold
    /// star stats other than the ones that you've already selected"; the lead's reading he approved 16:0x, "t54-t56 looks good."): every gold line for the
    /// item's class the search does not already have, each barred from the lowest roll of its lowest gold tier up, so lower tiers of the line are still
    /// found. A gold line: the catalogue's lines for the item (notable-affixes.json, its entries covering the item's class and base) unless stars.json
    /// says "none" or "silver" for it, at the catalogue's tier limit (upToTier, never past settings.json's), and stars.json's gold lines for the class at
    /// settings.json's tier limit (CLAUDE-CHOICE(star-global-limit)).
    /// The search already has a line when one of its parts searches it, or a total it holds adds it up (a ticked total elemental resistance has each
    /// resistance); a corruption or an augment of the stat is not the line.
    /// CLAUDE-CHOICE(not-floor-own-base): each line's tiers are those it rolls on the item's own base (RePoE's one-line ladder, the longer side - as
    /// floor-side-unknown), for an "any base of its class" search too | IMPLIES: on another base of the class the line's tier can start a little higher
    /// or lower than the one barred.
    /// CLAUDE-CHOICE(not-unknown-left-out): a gold line whose tiers on the base are not known (RePoE's table not loaded, a base it does not know, or a stat
    /// the base does not roll on one line - an int robe's "#% increased Armour and Energy Shield") is left out of the group and named on the page | IMPLIES:
    /// it is never barred at every tier by mistake; on an "any base" search a base of the class that rolls it is not barred from it.
    /// CLAUDE-CHOICE(not-requires-ignored): a catalogue line counts whether or not its entry's required lines are on the item (the wand's "+# to Level of all
    /// Spell Skills") | IMPLIES: the group bars every line the catalogue names for the class, at its tier.
    /// T76 (Dillon 12-07 17:2x UTC: "the gold would only apply to whatever you set this to"): the lowest gold tier is settings.json's upToTier (Settings' "Only
    /// count affixes of this tier or better") or a line's own limit, as his gold ticks (Match) have it; 99, every tier: any roll of the line is barred.
    /// CLAUDE-CHOICE(not-group-open-limits): with the "Item level" button on, the group still bars each line from its tier limit (not from the best tier
    /// each listing's item level allows) | IMPLIES: a search with the group asks the same whichever judging button is lit.
    /// CLAUDE-CHOICE(not-similar-only): only an item compared with similar ones gets the group; a unique (compared by its key lines) or a currency item none
    /// | IMPLIES: the toggle (MainWindow.PriceCheck.cs) shows only on an item compared with similar ones.
    /// </summary>
    NotGroup NotGroupFor(TradeItem item, string? itemClass, IReadOnlyList<Part> parts)
    {
        var s = e.Settings;
        // A corruption's or an augment's part (its measure has a kind) is another line than the explicit one of its stat: it does not count as having it.
        var searched = parts.Where(p => p.Measure.Kind.Length == 0).SelectMany(p => p.Keys.Concat(p.Measure.Keys.Keys))
            .Select(k => k[(k.IndexOf('.') + 1)..]).ToHashSet(StringComparer.Ordinal);
        var book = Stars.Current();
        // By stat key, in order: the text, the lowest gold tier, the least roll.
        var gold = new Dictionary<string, (string Text, int UpTo, double? Least)>(StringComparer.Ordinal);
        var unknown = new List<string>();
        void Candidate(string text, int upTo, double? least, bool star)
        {
            // Round 120: a wand's, staff's or focus's "more Spell Damage" is its own class's stat (StatIndex class-same-words), as its searched line is.
            if (e.Stats.ExplicitId(text, itemClass) is not { } id)
            {
                var label = text + " (not on the trade site's stat list)";
                if (!unknown.Contains(label)) unknown.Add(label);
                return;
            }
            var key = StatKeyOf(id);
            // A gold star widens a catalogue line to settings.json's tier limit (as Match adds a starred line its catalogue tier left out).
            if (gold.TryGetValue(key, out var had)) { if (star) gold[key] = (had.Text, Math.Max(had.UpTo, upTo), null); }
            else gold[key] = (text, upTo, least);
        }
        foreach (var entry in e.Notable.Items.Where(x => NotableMatcher.Covers(x, item, itemClass)))
            foreach (var spec in entry.RequireOneOf.Concat(entry.RequireAll).Concat(entry.Affixes))
            {
                var star = book.Of(itemClass, spec.Text);
                if (star is not null && star != Stars.Gold) continue; // stars.json: "none" or "silver" for this class
                Candidate(spec.Text, Math.Min(spec.UpToTier ?? entry.UpToTier ?? 99, s.UpToTier), spec.Min, false);
            }
        foreach (var text in book.StarredOf(itemClass, Stars.Gold)) Candidate(text, s.UpToTier, null, true);

        var lines = new List<NotLine>();
        var capped = new List<string>();
        foreach (var (key, (text, upTo, least)) in gold)
        {
            if (searched.Contains(key)) continue;
            if (Ladder(item.BaseType, key) is not { Count: > 0 } ladder)
            {
                unknown.Add(text);
                continue;
            }
            // The lowest gold tier: the tier limit's own, or (a limit past the ladder - no limit) the ladder's last, any roll of the line.
            var t = ladder.FirstOrDefault(x => x.Number == upTo) ?? (upTo > ladder.Count ? ladder[^1] : null);
            if (t is null || Engine.SiteRange(t) is not { } range)
            {
                unknown.Add(text);
                continue;
            }
            if (lines.Count >= NotGroupCap)
            {
                capped.Add(text);
                continue;
            }
            var id = e.Stats.ExplicitId(text, itemClass)!;
            // A tier below 0 in the site's numbers ("reduced") is barred at most its roll nearest 0 (as negative-floor-at-most); else at least its lowest roll.
            if (range.Hi < 0) lines.Add(new NotLine(id, text, t.Number, null, range.Hi));
            else lines.Add(new NotLine(id, text, t.Number, Math.Max(range.Lo, least ?? range.Lo), null));
        }
        return new NotGroup(lines, unknown, capped);
    }

    /// <summary>A stat's one-line ladder on a base (RePoE's, best tier first): the longer of its prefix and suffix ladders, the prefix one on a tie; null when
    /// RePoE's table is not loaded, the base has no tags, or the stat does not roll on it.</summary>
    IReadOnlyList<ModTiers.Tier>? Ladder(string baseType, string statKey)
    {
        if (e.ModTiers is not { } table || e.Names?.Tags(baseType) is not { } tags) return null;
        var prefix = table.AffixesFor(tags, baseType, "prefix").FirstOrDefault(a => a.StatKey == statKey)?.Tiers;
        var suffix = table.AffixesFor(tags, baseType, "suffix").FirstOrDefault(a => a.StatKey == statKey)?.Tiers;
        return prefix is { Count: > 0 } && (suffix is not { Count: > 0 } || prefix.Count >= suffix.Count) ? prefix : suffix is { Count: > 0 } ? suffix : null;
    }

    /// <summary>The trade site's "not" stat group for these lines: each at least its gold tier's lowest roll (rounded down to 0.1, so the tier's lowest roll
    /// itself is barred), or at most (a line below 0).</summary>
    static JsonObject NotFilters(NotGroup g) => new()
    {
        ["type"] = "not",
        ["filters"] = new JsonArray(g.Lines.Select(l => (JsonNode)new JsonObject
        {
            ["id"] = l.StatId,
            ["value"] = l.Max is { } most ? new JsonObject { ["max"] = Math.Ceiling(most * 10) / 10 }
                : l.Min is { } least ? new JsonObject { ["min"] = Math.Floor(least * 10) / 10 } : new JsonObject(),
        }).ToArray()),
    };

    JsonObject Query(Action<JsonObject> fill)
    {
        // Round 54: the price check's own sellers (PricingSettings.CheckSellers), not the bases' Status.
        var q = new JsonObject { ["status"] = new JsonObject { ["option"] = e.Settings.Pricing.SellersForChecks } };
        fill(q);
        return new JsonObject { ["query"] = q, ["sort"] = new JsonObject { ["price"] = "asc" } };
    }

    /// <summary>The sellers a price's search asked for (its status option), or null when it has none.</summary>
    public static string? SellersOf(JsonObject? query) =>
        (query?["query"] as JsonObject ?? query)?["status"] is JsonObject s && s["option"] is JsonValue v && v.TryGetValue<string>(out var option) ? option : null;

    /// <summary>"; instant buyout sellers only" after what a price compared, for a search that left one kind of seller out; "" for both.</summary>
    static string SellersSaid(JsonObject query) => SellersOf(query) switch
    {
        "securable" => "; instant buyout sellers only",
        "onlineleague" or "online" => "; in person sellers only",
        _ => "",
    };

    static JsonObject Min(double value) => new() { ["min"] = Math.Round(value, 1) };

    /// <summary>What an "Exact" line's words say in a search's "compared:" line.</summary>
    public const string ExactWords = "exact or higher";

    /// <summary>An "Exact" line's least: its whole number, rounded down to 0.1 so the item itself is always found (Min rounds to the nearest).</summary>
    static JsonObject MinWhole(double value) => new() { ["min"] = Math.Floor(value * 10 + 1e-6) / 10 };

    /// <summary>The search's stat groups: one "and" group of the parts' filters, each copied; then each part that is a whole group of its own (Part.Group,
    /// round 132's "count" group), copied, after it. No "and" group when every part is a group of its own.</summary>
    static JsonArray StatGroups(IReadOnlyCollection<Part> parts)
    {
        var plain = parts.Where(p => !p.Group).ToList();
        var groups = plain.Count > 0 ? And(plain.Select(p => p.Filter)) : new JsonArray();
        foreach (var p in parts.Where(p => p.Group)) groups.Add(p.Filter.DeepClone());
        return groups;
    }

    /// <summary>
    /// What a listing's own lines must add up to on a total, its runes left out, or null when the site's own total already counts no rune. The search
    /// asks the site's pseudo total, which counts a listing's runes; a listing whose own lines do not reach the same number is left out here (RunAsync,
    /// ReachesOwn). Dillon 12-14 (his time 18:4x): "you are factoring in runes into res totals which i told you not to do"; his 12-05 21:26: "there's
    /// runes that like boost armor plus 20%, for example, or like give resistances, and I want to make sure we're not looking at that when we're pricing
    /// items, because that's going to skew it all".
    /// Rounds 45b and 46 asked the site itself for the sum without runes (a "weight" group of the explicit lines, as Path of Building 2 does). Dillon
    /// 12-15 18:04 his time, his Agony Road (boots): "this is broken again" - "Query is too complex. Please reduce the amount of filters used. Logging in
    /// will increase this limit." VERIFIED on his check log (data\checks.jsonl, 795 checks): every search with a weight group was refused, 15 of 15, the
    /// smallest one of 4 filters and nothing else; every search without one was answered, up to 5 filters, the site's pseudo totals among them. So the
    /// site takes no weighted sum from a search that is not signed in, and none is sent.
    /// CLAUDE-CHOICE(total-own-checked): the site's total is searched and the app leaves out the listings that reach it only with a rune (or an
    /// enchantment) | IMPLIES: the same listings as a sum without runes would give, as the site's total is never below it; the trade site's own page of
    /// the search still shows the ones left out. On 86 past searches of armour they were 58 of 699 listings.
    /// An item that cannot hold a rune needs no check: VERIFIED in the 1.0 game files, the Artificer's Orb "Adds an [Augment] Socket to a Martial Weapon,
    /// wand, staff or Armour" - no ring, amulet, belt, jewel or charm (TakesRunes).
    /// </summary>
    double? OwnLeast(TradeItem item, Dictionary<string, double> weights, double least) =>
        e.Settings.IgnoreRunes && weights.Count > 0 && TakesRunes(item) ? Math.Round(least, 1) : null;

    /// <summary>Whether a listing's own lines reach every total asked of them (OwnLeast), counted as its card's row counts them (ListingGrades.Value).</summary>
    public static bool ReachesOwn(TradeItem listing, IReadOnlyList<(Measure Measure, double Least)> own, Settings settings) =>
        own.All(x => (ListingGrades.Value(x.Measure, listing, settings) ?? 0) >= x.Least - 0.001);

    /// <summary>
    /// CLAUDE-CHOICE(own-check-pages): while a total is checked by the app, the next 10 listings are fetched too when fewer are left than the price needs
    /// (Settings' "skip the cheapest" and sample size: 6), up to the 30 cheapest | IMPLIES: one request more on about 1 armour search in 30.
    /// </summary>
    const int OwnCheckPages = 3;

    /// <summary>
    /// Whether an item (and so the listings it is compared with, of its class) can hold a rune or another augment: the Artificer's Orb adds an augment
    /// socket "to a Martial Weapon, wand, staff or Armour" (the 1.0 game files) - an item with sockets, damage or defences, or a wand, staff, sceptre or
    /// focus. A ring, amulet, belt, jewel, charm, quiver or flask cannot.
    /// </summary>
    bool TakesRunes(TradeItem item) =>
        item.Sockets > 0 || item.IsWeapon || item.HasDefences || e.ClassOf(item) is { } c && RuneClasses.Contains(c);

    static readonly HashSet<string> RuneClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Wand", "Staff", "Sceptre", "Focus", "Warstaff", "Quarterstaff", "Helmet", "Body Armour", "Gloves", "Boots", "Shield", "Buckler",
    };

    /// <summary>One "and" group of the filters; each is copied, as a filter can sit in one query only.</summary>
    static JsonArray And(IEnumerable<JsonObject> filters) =>
        new(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray(filters.Select(f => f.DeepClone()).ToArray()) });

    /// <summary>The search, stepping down when nothing is listed; the result carries the lines its last search used and every search made.</summary>
    async Task<PriceResult> SearchPriceAsync(TradeItem item, PriceOptions o, Plan plan, string? ownListingId, CancellationToken ct)
    {
        var pressed = o.Pressed;
        var parts = plan.Parts.ToList();
        var leftOut = new List<Part>();
        var searches = new List<SearchLog>();
        while (true)
        {
            var what = string.Join("; ", new[] { plan.What }.Concat(parts.Select(p => p.What)).Where(w => w.Length > 0));
            var own = parts.Where(p => p.OwnLeast is not null).Select(p => (p.Measure, p.OwnLeast!.Value)).ToList();
            var measures = parts.Select(p => p.Measure).Concat(plan.Figures ?? []).ToList();
            // The listings read so far that are about as good as his, for one item he asked about (as-good-pages).
            Func<IReadOnlyList<Listing>, int>? asGood = o.OneItem
                ? read => TwoPrices.AsGoodCount(ListingGrades.Grade(new PriceResult(plan.Kind, null, read.Count, "") { Listings = read, Measures = measures }, item, e, o), e) : null;
            var result = await RunAsync(plan.Kind, plan.Build!(parts), what, own, ownListingId, asGood, ct);
            searches.AddRange(result.Searches);
            if (StepsDown(result, parts.Count, leftOut.Count, pressed))
            {
                leftOut.Insert(0, parts[^1]);
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            var used = parts.SelectMany(p => p.Keys).Distinct().ToList();
            var final = result with
            {
                Used = used,
                LeftOut = leftOut.SelectMany(p => p.Keys).Where(k => !used.Contains(k)).Distinct().ToList(),
                MatchBase = plan.MatchBase,
                Measures = measures,
                Searches = searches,
            };
            final = TwoPrices.Put(final, item, e, o);
            // pressed-keeps-lines: his own press with nothing listed says so, every ticked line still ticked.
            if (pressed && result.Kind != "error" && result.Listed == 0 && parts.Count > 1) return final with { Detail = $"{final.Detail} - {NoneWithEveryTicked}" };
            return leftOut.Count == 0 ? final : final with { Detail = $"{final.Detail} - none listed with every line; left out: {string.Join(", ", leftOut.Select(p => p.What))}" };
        }
    }

    /// <summary>
    /// One comparison search: the median of the cheapest listings it finds. Made once per refresh for the same query.
    /// CLAUDE-CHOICE(own-listings-out): the item's own listing and every listing of his account (Settings) are left out of its comparison - an
    /// item in his public tab is on the trade site, so its own search finds it, and alone it would be priced at his own asking price (the 12-05
    /// live test priced a wand at its own 150 div, 1 of 1 listed). With them out, a search left with nothing drops its last line as before.
    /// own: the totals a listing's own lines must reach without its runes (OwnLeast); the ones that do not are left out too.
    /// asGood: how many of the listings read so far are about as good as the item, for one item he asked about; null, only the first ten are read.
    /// CLAUDE-CHOICE(as-good-pages): while fewer than TwoPrices.AsGoodWanted (3) are, the next ten cheapest are read too, up to OwnCheckPages pages (30) |
    /// IMPLIES: a price check can take one or two more listing requests (no more searches); a stash tabs' run reads ten, as before.
    /// </summary>
    async Task<PriceResult> RunAsync(string kind, JsonObject query, string what, IReadOnlyList<(Measure Measure, double Least)> own, string? ownListingId,
        Func<IReadOnlyList<Listing>, int>? asGood, CancellationToken ct)
    {
        var league = e.Settings.League;
        var key = league + "|" + ownListingId + "|" + string.Join(",", own.Select(x => $"{x.Measure.Pseudo}>{x.Least.ToString(CultureInfo.InvariantCulture)}")) + "|" + query.ToJsonString();
        if (_thisRefresh.TryGetValue(key, out var known)) return known with { Searches = known.Searches.Select(x => x with { Cached = true }).ToList() };
        PriceResult result;
        try
        {
            var search = await e.Trade.SearchAsync(league, query, ct);
            var account = e.Settings.AccountName.Trim();
            bool Own(Listing l) => l.Id == ownListingId;
            bool Mine(Listing l) => account.Length > 0 && string.Equals(l.Account, account, StringComparison.OrdinalIgnoreCase);
            bool Reaches(Listing l) => ReachesOwn(l.Item, own, e.Settings);
            var fetched = new List<Listing>();
            for (var page = 0; page < (own.Count > 0 || asGood is not null ? OwnCheckPages : 1) && page * 10 < search.Ids.Count; page++)
            {
                var read = await e.Trade.FetchAsync(search, search.Ids.Skip(page * 10).Take(10), ct);
                // Round 153: each listing's granted skills as lines (NotableMatcher.AddSkillLines), before any of them is measured, so a ticked skill
                // line is compared with the listing's own level of that skill.
                foreach (var listing in read) NotableMatcher.AddSkillLines(listing.Item, e.Stats);
                fetched.AddRange(read);
                var like = fetched.Where(l => !Own(l) && !Mine(l) && Reaches(l)).ToList();
                if ((own.Count == 0 || like.Count >= e.Settings.Pricing.SkipCheapest + e.Settings.Pricing.SampleSize)
                    && (asGood is null || asGood(like) >= TwoPrices.AsGoodWanted)) break;
            }
            var listings = fetched.Where(l => !Own(l) && !Mine(l) && Reaches(l)).ToList();
            var outOwn = fetched.Count(Own);
            var outMine = fetched.Count(l => !Own(l) && Mine(l));
            var outRunes = fetched.Count - outOwn - outMine - listings.Count;
            if (outRunes > 0) Log.Detail($"Price check: {outRunes} of the {fetched.Count} cheapest listings reach the total only with their runes: left out");
            var total = Math.Max(0, search.Total - outOwn - outMine - outRunes);
            var (ex, used) = e.PickPrice(listings);
            var left = string.Join(", ", new[] { outOwn > 0 ? "its own listing" : "", outMine > 0 ? $"{outMine} of yours" : "",
                outRunes > 0 ? $"{outRunes} that only reach{(outRunes == 1 ? "es" : "")} the total with runes" : "" }.Where(x => x.Length > 0));
            result = new PriceResult(kind, ex, total,
                (total == 0 ? "none listed" : listings.Count == 0 ? $"none of the {fetched.Count} cheapest of {search.Total} listed is like yours"
                    : ex is null ? $"{total} listed, none priced in a known currency" : $"median of {used} cheapest of {total} listed")
                + (left.Length > 0 ? $" ({left} left out)" : "") + $" - compared: {what}{SellersSaid(query)}")
            {
                League = league,
                SearchId = search.Id,
                Left = left,
                Compared = $"{what}{SellersSaid(query)}",
                Listings = listings,
                Searches = [new SearchLog(league, search.Id, query, search.Total, fetched.Count)],
            };
        }
        catch (TradeException ex)
        {
            result = new PriceResult("error", null, 0, ex.Message) { League = league, Searches = [new SearchLog(league, "", query, 0, 0, Error: ex.Message)] };
        }
        _thisRefresh[key] = result;
        return result;
    }
}
