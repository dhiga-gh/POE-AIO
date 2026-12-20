using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// What item_search and crafting_project are given: an item described the way the Crafting bases page describes one (Config.CraftingBase) - a base or
/// an item class, the rarity, the item level, and its lines, each "this tier or better" or "at least this much". Dillon 12-06 17:50: "create a project for
/// a T1 physical ring with 30% elemental resistance".
/// </summary>
public static partial class AgentTools
{
    /// <summary>The arguments' schema for an item: name, base_type, item_class, rarity, min_item_level, join and lines.</summary>
    internal static JsonObject ItemSpecSchema(string what, params (string Name, string Type, string Description)[] more)
    {
        var schema = Schema([
            ("name", "string", $"The {what}'s name (as it is listed)"),
            ("base_type", "string", "One base (\"Sapphire Ring\"); leave out for any base of item_class"),
            ("item_class", "string", "The item class (\"Ring\", \"Body Armour\", \"Two Hand Mace\")"),
            ("rarity", "enum:normal|magic|rare|any", "The rarity (any when not given)"),
            ("min_item_level", "integer", "The least item level"),
            ("join", "enum:and|or", "and: every line must be on the item (the default); or: at least one"),
            .. more]);
        ((JsonObject)schema["properties"]!)["lines"] = new JsonObject
        {
            ["type"] = "array",
            ["description"] = "The item's lines, each as the trade site words it with # for numbers (\"#% increased Physical Damage\", \"+#% total Elemental " +
                              "Resistance\"); compendium_search finds a modifier's words",
            ["items"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["text"] = new JsonObject { ["type"] = "string" },
                    ["tier"] = new JsonObject { ["type"] = "integer", ["description"] = "This tier or better (1 = T1 only)" },
                    ["min"] = new JsonObject { ["type"] = "number", ["description"] = "At least this much" },
                    ["total"] = new JsonObject { ["type"] = "boolean", ["description"] = "One of the trade site's totals (pseudo), e.g. total elemental resistance" },
                },
                ["required"] = new JsonArray("text"),
                ["additionalProperties"] = false,
            },
        };
        return schema;
    }

    static readonly Regex Numbers = new(@"(?<![A-Za-z#])\d+(\.\d+)?", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// The item as a CraftingBase, every line checked against the trade site's stat list (the app's copy; no request).
    /// CLAUDE-CHOICE(spec-line-numbers): a line given with numbers ("+30% to all Elemental Resistances") is searched by its words with # for the numbers,
    /// and its first number is its least roll unless a tier or a min is given | IMPLIES: "30% elemental resistance" asks at least 30; a range ("10 to 20")
    /// asks at least its first number.
    /// CLAUDE-CHOICE(spec-defaults): rarity "any" and "and" between lines unless given; a line with neither tier nor min asks only that the line is there |
    /// IMPLIES: "a ring with life" finds any ring with any life roll.
    /// </summary>
    internal static CraftingBase ReadItemSpec(JsonObject args, Engine e, string defaultName)
    {
        if (e.Stats is null || e.Names is null) throw new AgentToolException("The app is still starting (the trade site's lists are not read yet).");
        var baseType = Str(args, "base_type") ?? "";
        var itemClass = Str(args, "item_class") ?? "";
        if (baseType.Length > 0 && e.Names.ItemClass(baseType) is null && !e.BaseKnown(baseType))
            throw new AgentToolException($"\"{baseType}\" is not a base the app knows; give the base's exact name or leave it out and give item_class.");
        if (baseType.Length == 0 && itemClass.Length == 0) throw new AgentToolException("Give base_type or item_class.");
        // Engine.CategoryFor reads "Ring" and "Rings", "Two Hand Mace" and "Two-Handed Mace" alike.
        if (itemClass.Length > 0 && e.CategoryFor(itemClass) is null)
            throw new AgentToolException($"\"{itemClass}\" is not an item class the trade site knows (\"Ring\", \"Body Armour\", \"Bow\" ...).");
        var rarity = Str(args, "rarity")?.ToLowerInvariant() ?? "any";
        if (rarity is not ("normal" or "magic" or "rare" or "any")) throw new AgentToolException("rarity is normal, magic, rare or any.");
        var join = Str(args, "join")?.ToLowerInvariant() ?? "and";
        if (join is not ("and" or "or")) throw new AgentToolException("join is and or or.");

        var affixes = new List<AffixSpec>();
        foreach (var node in args["lines"] as JsonArray ?? [])
        {
            if (node is not JsonObject line || Str(line, "text") is not { } given) throw new AgentToolException("Each line needs its text.");
            var text = Numbers.Replace(given, "#");
            var first = Numbers.Match(given) is { Success: true } m ? double.Parse(m.Value, CultureInfo.InvariantCulture) : (double?)null;
            var tier = Int(line, "tier");
            double? min = line["min"] is JsonValue v && v.TryGetValue<double>(out var mv) ? mv : null;
            if (min is null && tier is null) min = first;
            var total = Bool(line, "total") == true;
            var norm = StatIndex.Normalize(text);
            var ids = e.Stats.IdsFor(norm) ?? [];
            string? pseudo = null;
            if (total || e.Stats.ExplicitId(text) is null)
            {
                pseudo = ids.FirstOrDefault(id => id.StartsWith("pseudo.", StringComparison.Ordinal));
                if (total && pseudo is null) throw new AgentToolException($"\"{given}\" is not one of the trade site's totals.");
            }
            if (e.Stats.ExplicitId(text) is null && pseudo is null && !ids.Any(id => id.StartsWith("desecrated.", StringComparison.Ordinal)))
                throw new AgentToolException($"The trade site has no line \"{text}\": word it as the site does, with # for numbers (compendium_search finds a modifier's words).");
            affixes.Add(new AffixSpec { Text = text, UpToTier = tier, Min = min, Pseudo = pseudo, Generation = pseudo is null ? "" : "pseudo" });
        }
        if (affixes.Count == 0 && baseType.Length == 0) throw new AgentToolException("Give at least one line, or a base.");
        return new CraftingBase
        {
            Name = Str(args, "name") ?? defaultName,
            BaseType = baseType,
            ItemClass = itemClass,
            Rarity = rarity,
            MinItemLevel = Int(args, "min_item_level") ?? 0,
            Join = join,
            Affixes = affixes,
        };
    }

    /// <summary>A CraftingBase in a few words, for an answer: "Ring, rare: Adds # to # Physical Damage to Attacks T1, +#% total Elemental Resistance 30+".</summary>
    internal static string Describe(CraftingBase b) =>
        $"{(b.BaseType.Length > 0 ? b.BaseType : (b.Attributes is { } of ? of + " " : "") + b.ItemClass)}{(b.Rarity != "any" ? ", " + b.Rarity : "")}{(b.MinItemLevel > 0 ? $", item level {b.MinItemLevel}+" : "")}" +
        (b.Affixes.Count > 0 ? ": " + string.Join(b.Join == "or" ? " or " : ", ", b.Affixes.Select(a => a.Text +
            (a.UpToTier is { } t ? $" T{t}" + (t > 1 ? " or better" : "") : "") + (a.Min is { } m ? $" {m.ToString(CultureInfo.InvariantCulture)}+" : ""))) : "");
}
