using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// T70, the agent's item search through the price check. Dillon 12-07 16:4x UTC: "when I asked it to search for an item, ideally they use the price
/// check, just as a note. It also lied to me and said that there's no place to put in DPS. It's not true. It might have a better time if it uses the
/// price check just because it's more like in-app controls." (His log 09:43:57-09:44:01: three item_search calls, two with a "Physical DPS" line, then
/// "I couldn't add the 700 DPS filter because the tool doesn't accept a DPS line".)
/// price_check_new_item does what his clicks do on the Price check page: New item (a base, or an item class's base with This base only off; its rarity
/// and item level), each line added as the picker adds one (AddPickedLines: his own lines, ticked), the At least boxes typed (CheckEntry.FigureBoxes, as
/// the page's boxes write them), then Search again (PriceEntryAsync). In Claude's check runs (TestMode) nothing is searched: the answer gives the item
/// made and each search it would send (ItemPricer.PlannedQuery - built only).
/// </summary>
public partial class MainWindow
{
    /// <summary>The tool's At least arguments and the page's boxes they fill (ItemPricer.FigureFilters' keys).</summary>
    static readonly (string Arg, string Key)[] AgentAtLeast =
        [("dps", "dps"), ("physical_dps", "pdps"), ("elemental_dps", "edps"), ("armour", "ar"), ("evasion", "ev"), ("energy_shield", "es")];

    static readonly Regex AgentNumbers = new(@"(?<![A-Za-z#])\d+(\.\d+)?", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    AgentTool PriceCheckNewItemTool()
    {
        var schema = AgentTools.Schema(
            ("base_type", "string", "One base (\"Siege Crossbow\"); leave out to give item_class"),
            ("item_class", "string", "The item class (\"Crossbow\", \"Ring\", \"Body Armour\") - any base of it is searched (This base only off)"),
            ("rarity", "enum:normal|magic|rare", "The rarity (rare when not given)"),
            ("item_level", "integer", "Search items of at least this item level (left out: any item level)"),
            ("this_base_only", "boolean", "Search only the item's own base (with base_type; true when not given)"),
            ("dps", "number", "At least this damage per second (a weapon's DPS box)"),
            ("physical_dps", "number", "At least this physical damage per second (a weapon's Physical DPS box)"),
            ("elemental_dps", "number", "At least this elemental damage per second (a weapon's Elemental DPS box)"),
            ("armour", "number", "At least this Armour (an armour piece's box)"),
            ("evasion", "number", "At least this Evasion (an armour piece's box)"),
            ("energy_shield", "number", "At least this Energy Shield (an armour piece's box)"));
        ((JsonObject)schema["properties"]!)["lines"] = new JsonObject
        {
            ["type"] = "array",
            ["description"] = "The item's lines, each as the trade site words it - with its numbers (\"+80 to maximum Life\", \"Adds 20 to 35 Physical " +
                              "Damage\") or with # and a tier (\"Adds # to # Physical Damage\", tier 1). Damage per second and defences are not lines: " +
                              "they are the At least boxes above.",
            ["items"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["text"] = new JsonObject { ["type"] = "string" },
                    ["tier"] = new JsonObject { ["type"] = "integer", ["description"] = "The line at this tier's lowest roll (1 = T1)" },
                    ["total"] = new JsonObject { ["type"] = "boolean", ["description"] = "One of the trade site's totals (pseudo), e.g. +#% total Elemental Resistance, with its number" },
                },
                ["required"] = new JsonArray("text"),
                ["additionalProperties"] = false,
            },
        };
        return new AgentTool("price_check_new_item",
            "The way to search for an item he describes: makes a New item on the Price check page as he would by hand - a base or an item class, rarity, " +
            "item level, its lines with values or tiers, and the page's At least boxes (DPS, Physical DPS, Elemental DPS on a weapon; Armour, Evasion, " +
            "Energy Shield on an armour piece) - then searches it (Search again) and answers its price, how many are listed and the search's link. " +
            "search_to_monitor and search_to_live take its search on.",
            schema,
            (args, ct) => OnUi(() => PriceCheckNewItemAsync(args), ct));
    }

    async Task<string> PriceCheckNewItemAsync(JsonObject args)
    {
        if (_e.Stats is null || _e.Names is null) throw new AgentToolException("The app is still starting (the trade site's lists are not read yet).");
        var baseType = AgentTools.Str(args, "base_type") ?? "";
        var itemClass = AgentTools.Str(args, "item_class") ?? "";
        if (baseType.Length == 0 && itemClass.Length == 0) throw new AgentToolException("Give base_type or item_class.");

        // New item: the base he picks. CLAUDE-CHOICE(agent-new-item-class-base): an item class alone makes its highest base (by drop level) with This base
        // only off, so any base of the class is searched | IMPLIES: the item shows that base's picture and name on the page; its search is the class's.
        var classOnly = baseType.Length == 0;
        if (!classOnly)
        {
            if (_e.Names.ItemClass(baseType) is null && !_e.BaseKnown(baseType))
                throw new AgentToolException($"\"{baseType}\" is not a base the app knows; give the base's exact name, or leave it out and give item_class.");
        }
        else
        {
            var category = _e.CategoryFor(itemClass)
                           ?? throw new AgentToolException($"\"{itemClass}\" is not an item class the trade site knows (\"Crossbow\", \"Ring\", \"Body Armour\" ...).");
            var bases = await EquipmentBases.LoadAsync();
            baseType = bases.Where(b => _e.CategoryFor(b.ItemClass) == category).OrderBy(b => b.DropLevel).LastOrDefault()?.Name
                       ?? throw new AgentToolException($"The app's base list has no {itemClass} yet (it is read at the start); give base_type.");
        }
        var rarityWord = AgentTools.Str(args, "rarity")?.ToLowerInvariant() ?? "rare";
        if (rarityWord is not ("normal" or "magic" or "rare")) throw new AgentToolException("rarity is normal, magic or rare (a unique is priced with price_check).");
        var rarity = char.ToUpperInvariant(rarityWord[0]) + rarityWord[1..];
        var level = AgentTools.Int(args, "item_level");
        if (level is < 1 or > 100) throw new AgentToolException("item_level is 1 to 100.");
        var item = new TradeItem
        {
            TypeLine = baseType, BaseType = baseType, Rarity = rarity, FrameType = FrameOf(rarity),
            ItemLevel = level ?? Math.Clamp(_e.Settings.Pricing.NewItemLevel, 1, 100), BaseArt = EquipmentBases.ArtFor(baseType) ?? "",
        };
        // CLAUDE-CHOICE(agent-new-item-level): an item level given ticks the item level box (searched "at least" it); none leaves it unticked (any item
        // level), as New item starts | IMPLIES: "a crossbow with 700 physical DPS" finds crossbows of any item level.
        // He asked the agent to price it, so it is searched as a press on "Search again" is (SearchPressed), a plain base too.
        var entry = new CheckEntry { Item = item, Made = true, OwnItem = true, ItemLevelTicked = level is not null, SearchPressed = true };
        if (classOnly) { entry.MatchBase = false; entry.MadeAny = true; }
        else if (AgentTools.Bool(args, "this_base_only") is { } only) entry.MatchBase = only;

        // The lines, each as the picker adds one: an explicit line with its tier (RePoE's table for the base: by the value given, or the tier's lowest
        // roll), a total as a pseudo line "at least" its number.
        var mods = new List<ItemMod>();
        var lineWords = new List<string>();
        var tags = _e.Names.Tags(baseType);
        foreach (var node in args["lines"] as JsonArray ?? [])
        {
            if (node is not JsonObject line || AgentTools.Str(line, "text") is not { } given) throw new AgentToolException("Each line needs its text.");
            var hashText = AgentNumbers.Replace(given, "#");
            var tierAsked = AgentTools.Int(line, "tier");
            var hasNumbers = AgentNumbers.IsMatch(given);
            if (AgentTools.Bool(line, "total") == true || _e.Stats.ExplicitId(hashText) is null)
            {
                var pseudo = _e.Stats.IdsFor(StatIndex.Normalize(hashText))?.FirstOrDefault(id => id.StartsWith("pseudo.", StringComparison.Ordinal));
                if (pseudo is null)
                    throw new AgentToolException($"The trade site has no line \"{hashText}\": word it as the site does (compendium_search finds a modifier's words). " +
                                                 "Damage per second, armour, evasion and energy shield are the At least boxes (dps, physical_dps, elemental_dps, armour, evasion, energy_shield), not lines.");
                if (!hasNumbers) throw new AgentToolException($"\"{given}\" is a total: give it with its number (\"+30% total Elemental Resistance\").");
                mods.Add(new ItemMod { Kind = "pseudo", Text = given, StatId = pseudo, ByYou = true });
                lineWords.Add($"{given} (a total, at least)");
                continue;
            }
            // Round 120: a wand's, staff's or focus's "more Spell Damage" is its own class's stat (StatIndex class-same-words).
            var statId = _e.Stats.ExplicitId(hashText, _e.Names.ItemClass(baseType))!;
            var statKey = statId[(statId.IndexOf('.') + 1)..];
            ModTiers.Tier? tier = null;
            string text;
            if (tierAsked is { } n)
            {
                tier = tags is null ? null : _e.ModTiers?.TierNumbered(tags, baseType, statKey, n);
                if (tier is null) throw new AgentToolException($"\"{hashText}\" has no tier {n} on {baseType} in the app's tier table.");
                // CLAUDE-CHOICE(agent-tier-line-lowest): a line given by its tier is put on the item at that tier's lowest roll (the trade site's number for
                // the line: a two-number line "Adds # to #" gets that number in both places) | IMPLIES: as the picker's quick add puts a tier on.
                var floor = tier!.Min.ToString("0.##", CultureInfo.InvariantCulture);
                text = hasNumbers ? given : hashText.Replace("#", floor, StringComparison.Ordinal);
            }
            else if (hasNumbers) text = given;
            else throw new AgentToolException($"\"{given}\": give the line with its numbers, or with # and a tier.");
            var probe = new ItemMod { Text = text };
            if (tier is null && tags is not null && probe.Value is { } value && _e.ModTiers?.TierForValue(tags, baseType, statKey, value) is { } found)
                tier = _e.ModTiers.TierNumbered(tags, baseType, statKey, found);
            var side = tier?.Generation == "prefix" ? "P" : tier?.Generation == "suffix" ? "S" : "";
            var modTier = tier is { } t
                ? new ModTier(t.Name, side + t.Number.ToString(CultureInfo.InvariantCulture), t.Number, t.Generation == "prefix", t.Level, t.Min, t.Max)
                : new ModTier("", "", 0, false, null, null, null);
            mods.Add(new ItemMod { Kind = "explicit", Text = text, StatId = statId, Tiers = [modTier], ByYou = true });
            lineWords.Add($"{text} ({(tier is { } tt ? $"T{tt.Number}" : "tier not found")})");
        }

        // The At least boxes the page shows for this item (AddFigureBoxes): DPS ones on an attack weapon, defence ones on an armour piece.
        var cls = _e.ClassOf(item) ?? itemClass;
        var weapon = !SpellWeaponClasses.Contains(cls) && AttackWeaponClasses.Contains(cls);
        var armour = ArmourPieceClasses.Contains(cls);
        var boxes = new List<string>();
        foreach (var (arg, key) in AgentAtLeast)
        {
            if (args[arg] is not JsonValue v || !v.TryGetValue<double>(out var least)) continue;
            var label = ItemPricer.FigureFilters.First(f => f.Key == key).Label;
            if (key is "dps" or "pdps" or "edps" ? !weapon : !armour)
                throw new AgentToolException($"A {cls} has no {label} box on the Price check page: DPS, Physical DPS and Elemental DPS are on attack weapons; " +
                                             "Armour, Evasion and Energy Shield on armour pieces.");
            if (!double.IsFinite(least) || least < 0) throw new AgentToolException($"{arg} is a number of 0 or more.");
            entry.FigureBoxes[key] = least;
            boxes.Add($"{label} {least.ToString("0.#", CultureInfo.InvariantCulture)}");
        }
        if (mods.Count == 0 && boxes.Count == 0) throw new AgentToolException("Give at least one line or one At least box: a base alone is \"nothing notable\" and is not searched.");

        // New item made and shown, its lines added and its boxes filled - then Search again.
        FillMadeFigures(entry); // round 115b: a made weapon's damage from its base; its lines added below work it out again (MarkChanged)
        _checks.Insert(0, entry);
        AgentShowPage(PriceCheckPage);
        CheckList.SelectedItem = entry;
        if (mods.Count > 0) AddPickedLines(entry, mods, "added by the agent (price_check_new_item)");
        entry.Dirty = true;
        entry.Show(_e.Format);
        ShowCheck(entry);
        var made = new
        {
            item = $"{baseType} ({rarity.ToLowerInvariant()}, {(level is { } l ? $"item level {l}+" : "any item level")})",
            searched = classOnly ? $"any base of {cls}" : entry.MatchBase == false ? $"any base of {cls}" : $"{baseType} only",
            lines = lineWords,
            atLeast = boxes,
        };
        Log.Info($"Agent: price check New item {made.item}: {string.Join(", ", lineWords)}{(boxes.Count > 0 ? "; at least " + string.Join(", ", boxes) : "")}.");
        if (TestMode)
        {
            var options = OptionsOf(entry);
            var planned = PricesToRun((_e.Settings.Pricing.CheckPrices ?? []).Concat(entry.ExtraPrices)).Select(price =>
            {
                var (kind, query, what) = _e.Pricer.PlannedQuery(entry.Item, OptionsFor(options, price));
                return new { price, kind, compares = what, query = query?.ToJsonString() };
            }).ToList();
            entry.Floor = new PriceResult("skipped", null, 0, "check run: not searched");
            entry.Dirty = false;
            entry.Show(_e.Format);
            ShowCheck(entry);
            return AgentTools.Json(new { made, wouldSearch = planned, page = AgentPageName(), note = AgentCheckNote });
        }
        await PriceEntryAsync(entry);
        var shown = entry.Shown;
        if (shown is { SearchId.Length: > 0 }) _agentSearch = (shown.League, shown.SearchId, entry.Title);
        return AgentTools.Json(new
        {
            made,
            price = entry.Prices,
            listed = shown?.Listed,
            compared = shown?.Detail,
            link = shown is { SearchId.Length: > 0 } ? SearchUrl(shown.League, shown.SearchId) : null,
            page = AgentPageName(),
        });
    }
}
