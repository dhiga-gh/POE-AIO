using System.Text.Json.Nodes;
using PoE2PriceTool.Config;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Bases;

public sealed record BaseResult(CraftingBase Base, double? Ex, int Listed, string Detail, DateTime AtUtc)
{
    /// <summary>The trade search's id (its query, gzip and base64url), for the log - so what was searched can be read back.</summary>
    public string? SearchId { get; init; }
}

/// <summary>
/// The crafting-base tracker: one trade search per base in crafting-bases.json. Dillon 12-05 20:01: "rings with specific mods on them
/// of like certain tiers and above, that we can do like a little refresh button and get like pricing for these"; 20:55: "we could do
/// this with a JSON file". A tier becomes a minimum roll through the tier table (learned from the site's own listings).
/// </summary>
public sealed class BaseTracker(Engine e)
{
    public async Task<List<BaseResult>> RefreshAsync(IProgress<BaseResult>? progress = null, CancellationToken ct = default)
    {
        var results = new List<BaseResult>();
        // A copy of the list: the window can add or take out a base while a refresh runs.
        foreach (var b in e.Bases.Bases.ToList())
        {
            ct.ThrowIfCancellationRequested();
            var r = await PriceOneAsync(b, ct);
            results.Add(r);
            progress?.Report(r);
            // Each of its outcomes after it, one search each (Dillon 12-06 04:33: "and then we can put them all at pricing"). An outcome's result
            // carries the base OutcomeSearch made for it.
            foreach (var o in b.Outcomes.ToList())
            {
                ct.ThrowIfCancellationRequested();
                var priced = await PriceOneAsync(OutcomeSearch(b, o), ct);
                results.Add(priced);
                progress?.Report(priced);
            }
        }
        return results;
    }

    /// <summary>How many searches RefreshAsync makes: one per base and one per outcome (more while the tier table learns a tier's lowest roll).</summary>
    public static int SearchCount(CraftingBases bases) => bases.Bases.Sum(b => 1 + b.Outcomes.Count);

    /// <summary>
    /// An outcome as a base to search - its own item, every line required ("and"), no socket minimum - so it is priced the way a base is (Dillon 12-06
    /// 04:33: "I can say what I want to make, and we can see how much that costs or how much that sells for"). Its class is the crafting base's when it
    /// names none; its name is "(base) - (case) case", which History records it under.
    /// CLAUDE-CHOICE(outcome-no-sockets): an outcome asks no socket minimum (the brief's outcome fields do not include one).
    /// </summary>
    public static CraftingBase OutcomeSearch(CraftingBase b, CraftOutcome o) => new()
    {
        Name = $"{b.Name} - {o.Case} case",
        BaseType = o.BaseType,
        ItemClass = o.ItemClass.Length > 0 ? o.ItemClass : b.ItemClass,
        Attributes = OutcomeAttributes(b, o),
        Rarity = o.Rarity,
        MinItemLevel = o.MinItemLevel,
        Affixes = o.Affixes,
        Join = "and",
    };

    /// <summary>The attributes an outcome's item is of: the crafting base's, when the outcome names no base of its own and is of the same class (crafting
    /// does not change what an item is); else null.</summary>
    public static string? OutcomeAttributes(CraftingBase b, CraftOutcome o) =>
        b.BaseType.Length == 0 && o.BaseType.Length == 0 && (o.ItemClass.Length == 0 || o.ItemClass.Equals(b.ItemClass, StringComparison.OrdinalIgnoreCase)) ? b.Attributes : null;

    /// <summary>
    /// One base priced by itself: its search (plus the tier table's searches for a tier it has not learned yet), the 10 cheapest fetched, the price picked
    /// from them. The Crafting bases page prices a base the moment it is added or its search changes; Refresh prices them all, one by one, this way.
    /// </summary>
    public async Task<BaseResult> PriceOneAsync(CraftingBase b, CancellationToken ct = default)
    {
        try
        {
            var query = await BuildQueryAsync(b, ct);
            var search = await e.Trade.SearchAsync(e.Settings.League, query, ct);
            var listings = search.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(search, search.Ids.Take(10), ct);
            foreach (var l in listings) e.LearnTiers(l.Item);
            var (ex, used) = e.PickPrice(listings);
            History.Append("base", b.Name, ex, search.Total);
            return new BaseResult(b, ex, search.Total, ex is null ? $"{search.Total} listed" : $"median of {used} cheapest of {search.Total} listed", DateTime.UtcNow)
            {
                SearchId = search.Id,
            };
        }
        catch (Exception ex) when (ex is TradeException or InvalidOperationException)
        {
            return new BaseResult(b, null, 0, ex.Message, DateTime.UtcNow);
        }
        // Round 8: a file that cannot be read (RePoE's base list for a class's tier ladder, Engine.EquipmentAsync) fails this base only, not the Refresh.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn($"Crafting base \"{b.Name}\" not priced: {ex.GetType().Name}: {ex.Message}");
            return new BaseResult(b, null, 0, ex.Message, DateTime.UtcNow);
        }
    }

    /// <summary>True when the base's affixes are joined by "or" (Dillon 12-06 03:26: "select in the middle like and or"); anything else is "and".</summary>
    public static bool IsOr(CraftingBase b) => string.Equals(b.Join, "or", StringComparison.OrdinalIgnoreCase);

    public async Task<JsonObject> BuildQueryAsync(CraftingBase b, CancellationToken ct)
    {
        var itemClass = b.ItemClass.Length > 0 ? b.ItemClass : e.Names.ItemClass(b.BaseType) ?? "";
        var category = itemClass.Length > 0 ? e.CategoryFor(itemClass) : null;
        if (b.BaseType.Length == 0 && category == null)
            throw new InvalidOperationException($"{b.Name}: give a baseType, or an itemClass the trade site knows.");

        var typeFilters = new JsonObject();
        if (category != null) typeFilters["category"] = new JsonObject { ["option"] = category };
        if (b.Rarity is "normal" or "magic" or "rare") typeFilters["rarity"] = new JsonObject { ["option"] = b.Rarity };
        if (b.MinItemLevel > 0) typeFilters["ilvl"] = new JsonObject { ["min"] = b.MinItemLevel };

        var statFilters = new JsonArray();
        foreach (var a in OncePerModifier(b))
        {
            // An augment's or a corruption's line (Dillon 12-06 07:18: "add augments and add corruptions") by its own kind's id - "rune." or "enchant." -
            // never through the explicit filter, which does not find those lines; at least its own tier's lowest roll (the picker writes Min).
            if (OwnKindId(a) is { } ownId)
            {
                statFilters.Add(new JsonObject { ["id"] = ownId, ["value"] = a.Min is { } ownLeast ? new JsonObject { ["min"] = ownLeast } : new JsonObject() });
                continue;
            }
            // One of the trade site's totals (the affix picker's "Totals (pseudo)"): searched as its pseudo id, at least the line's Min. Dillon 12-06 05:09:
            // "total elemental resistance is important. Things like that, total chaos resistance as a search term."
            if (PseudoId(a) is { } pseudoId)
            {
                statFilters.Add(new JsonObject { ["id"] = pseudoId, ["value"] = a.Min is { } least ? new JsonObject { ["min"] = least } : new JsonObject() });
                continue;
            }
            // CLAUDE-CHOICE(desecrated-only-stat): a stat the site has only as desecrated (a bone's line the picker offers) is searched by its desecrated id
            // | IMPLIES: its "tier or better" floor comes from the tier table under that id.
            // Round 117: a weapon's line with a "(Local)" twin on the site searches the twin, as a copied weapon's does (CopiedItemReader.StatFor) - a base
            // saved before it with "#% increased Critical Hit Chance" searches the weapon's own crit stat (Dillon 12-27, StatIndex local-same-words).
            // Round 120: a wand's, staff's or focus's "more Spell Damage" searches its own class's stat (StatIndex class-same-words).
            var id = (PoE2PriceTool.Clipboard.CopiedItemReader.IsWeaponClass(itemClass) ? e.Stats.LocalExplicitId(a.Text) : null)
                     ?? e.Stats.ExplicitId(a.Text, itemClass)
                     ?? Data.StatIndex.ForItem(e.Stats.IdsFor(Data.StatIndex.Normalize(a.Text)), itemClass)?.FirstOrDefault(x => x.StartsWith("desecrated.", StringComparison.Ordinal))
                     ?? throw new InvalidOperationException($"{b.Name}: the trade site has no stat \"{a.Text}\".");
            // A line that carries its own least roll (a hybrid's or a desecrated modifier's line, CLAUDE-CHOICE(hybrid-tier-floor) in the picker) is
            // searched at it; any other "tier N or better" at Engine.TierFloorAsync's floor (RePoE's one-line ladder, the learned table only without one).
            Engine.TierBound? floor = a.Min is { } own ? new Engine.TierBound(own, false) : null;
            if (floor is null && a.UpToTier is { } tier && tier < 99)
            {
                var tierTypeFilters = category != null ? new JsonObject { ["category"] = new JsonObject { ["option"] = category } } : new JsonObject();
                floor = await e.TierFloorAsync(itemClass, b.BaseType, id, tier, a.Generation, tierTypeFilters, ct);
            }
            // A line the site counts below 0 ("reduced", CLAUDE-CHOICE(negative-floor-at-most) in Engine) is asked at most its bound, any other at least.
            statFilters.Add(new JsonObject
            {
                ["id"] = id,
                ["value"] = floor is { } f ? new JsonObject { [f.AtMost ? "max" : "min"] = f.Value } : new JsonObject(),
            });
        }

        var filters = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = typeFilters } };
        if (b.MinSockets > 0)
            filters["equipment_filters"] = new JsonObject { ["filters"] = new JsonObject { ["rune_sockets"] = new JsonObject { ["min"] = b.MinSockets } } };
        // The attribute picked for "any" base of a class. Dillon 12-16 07:15 UTC: "Selected strength, but you've gone ahead and shown me strength and int
        // gloves. Like, this was my search that I looked up here, so you need to fix this."
        // CLAUDE-CHOICE(attributes-by-requirements): the site has no filter for an armour's kind, so it is asked by what the item requires: each picked
        // attribute at least 1, each other at most 0 (VERIFIED 12-16 on gloves: 933 listed and the 10 read all Str; 0 listed with no requirement at all) |
        // IMPLIES: an item whose requirement was taken off by a modifier is not found; a base picked by name is searched by its name alone.
        if (b.BaseType.Length == 0 && Data.BaseChoice.ParseAttributes(b.Attributes) is { } wanted)
        {
            JsonObject Asked(Data.BaseAttributes one) => wanted.HasFlag(one) ? new JsonObject { ["min"] = 1 } : new JsonObject { ["max"] = 0 };
            filters["req_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject { ["str"] = Asked(Data.BaseAttributes.Str), ["dex"] = Asked(Data.BaseAttributes.Dex), ["int"] = Asked(Data.BaseAttributes.Int) },
            };
        }
        // A corruption's line on it (Dillon 12-06 07:18: "add corruptions to it so we can look at those"): the item is corrupted, so the search asks for
        // corrupted items only. CLAUDE-CHOICE(corruption-asks-corrupted): the site's "Corrupted: Yes" filter beside the line's own enchant filter | IMPLIES:
        // a base with no corruption line still finds corrupted and uncorrupted items alike, as before.
        // CLAUDE-CHOICE(corrupted-filter-and-only): only when its lines are joined by "and"; with "or" the corruption's own enchant filter holds only on a
        // corrupted item already, so its other lines still find uncorrupted items.
        if (!IsOr(b) && b.Affixes.Any(a => a.Generation == "corrupted"))
            filters["misc_filters"] = new JsonObject { ["filters"] = new JsonObject { ["corrupted"] = new JsonObject { ["option"] = "true" } } };
        var q = new JsonObject
        {
            // The Sellers setting. Dillon 12-16 07:17 UTC, of a crafting base's search: "it's showing in-person buyouts, but my settings say it should
            // just be showing instant buyouts."
            ["status"] = new JsonObject { ["option"] = e.Settings.Pricing.SellersForChecks },
            ["filters"] = filters,
        };
        if (b.BaseType.Length > 0) q["type"] = b.BaseType;
        // CLAUDE-CHOICE(same-stat-summed): with "and", two lines of one stat (the base's one-line modifier and a hybrid's line of the same stat) are one
        // filter at the sum of their floors, as the site compares the item's total of a stat - Dillon 12-06 05:09 of his Vortex Spire's two spell damage
        // lines: "We should search just for 96%. We shouldn't be forced to search for a different version of that". With "or" each line stays its own.
        if (!IsOr(b)) statFilters = SumSameStat(statFilters);
        // "and": every line must be there. "or" with two or more lines: the trade site's count group, at least one of them - each line keeps its own
        // tier floor (Dillon 12-06 03:26: "and then you can like select in the middle like and or").
        if (statFilters.Count > 0)
            q["stats"] = new JsonArray(IsOr(b) && statFilters.Count > 1
                ? new JsonObject { ["type"] = "count", ["filters"] = statFilters, ["value"] = new JsonObject { ["min"] = 1 } }
                : new JsonObject { ["type"] = "and", ["filters"] = statFilters });
        return new JsonObject { ["query"] = q, ["sort"] = new JsonObject { ["price"] = "asc" } };

        // The filters with one id put together, in the order each id first comes: the minimums added, and the maximums (a filter with none adds nothing;
        // none at all = none).
        static JsonArray SumSameStat(JsonArray filters)
        {
            var merged = new List<(string Id, double? Min, double? Max)>();
            foreach (var node in filters)
            {
                var id = node!["id"]!.GetValue<string>();
                var min = node["value"]?["min"]?.GetValue<double>();
                var max = node["value"]?["max"]?.GetValue<double>();
                var at = merged.FindIndex(m => m.Id == id);
                if (at < 0) merged.Add((id, min, max));
                else merged[at] = (id, min is { } more ? (merged[at].Min ?? 0) + more : merged[at].Min, max is { } most ? (merged[at].Max ?? 0) + most : merged[at].Max);
            }
            return new JsonArray([.. merged.Select(m =>
            {
                var value = new JsonObject();
                if (m.Min is { } least) value["min"] = least;
                if (m.Max is { } top) value["max"] = top;
                return (JsonNode)new JsonObject { ["id"] = m.Id, ["value"] = value };
            })]);
        }

        // Round 8: the saved best case of his Magic Akoyan Spear (crafting-bases.json) holds "#% increased Physical Damage" T1 and "# to Level of all Melee
        // Skills" T1 twice each, so the sum above asked 340 (2 x 170). One modifier cannot be on an item twice: a one-line line (no Min, no total) repeated
        // with the same text and side is one requirement. A hybrid's line (it carries its Min) beside the one-line modifier of its stat still adds up.
        // CLAUDE-CHOICE(one-line-once-best-tier): repeated at different tiers, the best tier asked is kept (the stricter) | IMPLIES: a line put in twice by
        // mistake at T1 and T3 asks T1.
        IEnumerable<AffixSpec> OncePerModifier(CraftingBase cb)
        {
            var kept = new List<AffixSpec>();
            foreach (var a in cb.Affixes)
            {
                var oneLine = a.Min is null && a.Pseudo is null;
                var at = oneLine
                    ? kept.FindIndex(k => k.Min is null && k.Pseudo is null && (k.Generation ?? "") == (a.Generation ?? "")
                                          && Data.StatIndex.Normalize(k.Text) == Data.StatIndex.Normalize(a.Text))
                    : -1;
                if (at < 0) { kept.Add(a); continue; }
                if ((a.UpToTier ?? 99) < (kept[at].UpToTier ?? 99)) kept[at] = a;
                Log.Info($"Crafting base \"{cb.Name}\": \"{a.Text}\" is in it twice; searched once (a modifier is on an item once).");
            }
            return kept;
        }

        // An augment's line searches its "rune." id, a corruption's its "enchant." id: the one the picker wrote (StatId), else the site's id of that kind for
        // the text; null for any other line.
        string? OwnKindId(AffixSpec a)
        {
            // Round 153: a granted skill's line sent from the price check (MainWindow.CreateBase, NotableMatcher.SkillLines) searches its own "skill." id,
            // at least its level as the price check asked it.
            if (a.StatId is { } skillId && skillId.StartsWith(PoE2PriceTool.Pricing.NotableMatcher.SkillIdPrefix, StringComparison.Ordinal) && e.Stats.HasId(skillId))
                return skillId;
            var prefix = a.Generation switch { "augment" => "rune.", "corrupted" => "enchant.", _ => null };
            if (prefix is null) return null;
            if (a.StatId is { } given && given.StartsWith(prefix, StringComparison.Ordinal) && e.Stats.HasId(given)) return given;
            return e.Stats.IdsFor(Data.StatIndex.Normalize(a.Text))?.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.Ordinal))
                   ?? (a.StatId is { Length: > 0 } any && e.Stats.HasId(any) ? any
                       : throw new InvalidOperationException($"{b.Name}: the trade site has no {(prefix == "rune." ? "augment" : "corruption")} stat \"{a.Text}\"."));
        }

        // A line is a total when it names a pseudo id whose text is the line's own (the picker writes Pseudo so; "#% increased Movement Speed" is both an
        // explicit and a pseudo text, so the text alone cannot say), or when its text is a stat the site has only as a total.
        string? PseudoId(AffixSpec a)
        {
            var want = Data.StatIndex.Normalize(a.Text);
            if (a.Pseudo is { } p && p.StartsWith("pseudo.", StringComparison.Ordinal) && e.Stats.HasId(p)
                && e.Stats.TextForKey(p[(p.IndexOf('.') + 1)..]) is { } text && Data.StatIndex.Normalize(text) == want)
                return p;
            return e.Stats.ExplicitId(a.Text) is null ? e.Stats.IdsFor(want)?.FirstOrDefault(x => x.StartsWith("pseudo.", StringComparison.Ordinal)) : null;
        }
    }
}

/// <summary>Every refresh's prices, one JSON line each, in history.jsonl in the data folder - for trends. CLAUDE-CHOICE(history).</summary>
public static class History
{
    static readonly object Gate = new();

    public static void Append(string kind, string key, double? ex, int listed)
    {
        var line = System.Text.Json.JsonSerializer.Serialize(new { at = DateTime.UtcNow, kind, key, ex, listed });
        lock (Gate)
            try { File.AppendAllText(Paths.Data("history.jsonl"), line + "\n"); }
            catch (IOException) { }
    }
}
