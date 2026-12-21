using System.Text.RegularExpressions;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The cultivated modifiers - the Vaal unique modifiers a Vaal Cultivation Orb puts on a unique - as the modifier picker's families. Dillon 12-21 08:35 UTC:
/// "I want to be able to support uniques with cultivated modifiers. An example are these gloves." / "And then similar for the cultivated modifiers, we
/// have to be able to support it in this menu. When we're actually setting them up."
/// VERIFIED 12-21 in data/game/modifiers.json (the game's Mods table as the app writes it): 254 modifiers carry the tag "mutatedunique_vaal" (ids
/// "UniqueMutatedVaal..."), each with its lines and roll ranges ("(20-25)% increased amount of Life Leeched"); none has a spawn weight, and the game's
/// files hold no table of which unique takes which (Incursion2MutatedUniqueModsClient is one row, "OriginalMods": the modifiers that can be replaced).
/// CLAUDE-CHOICE(cultivated-all-offered): the picker offers every cultivated modifier on every unique, searchable by its words, as the game's files do
/// not say which a unique can have | IMPLIES: a modifier the item's unique cannot take can be added; the trade site then finds no listing with it.
/// CLAUDE-CHOICE(cultivated-one-range): each modifier is one family of one "tier" (number 0: the page and the picker call it "range") holding its own
/// roll range; two modifiers with the same words (Life Leeched 20-25 and 20-30) stay two | IMPLIES: the line's slider runs over that modifier's range.
/// </summary>
public static partial class CultivatedMods
{
    /// <summary>The game's tag on every Vaal unique modifier (modifiers.json "tags").</summary>
    public const string Tag = "mutatedunique_vaal";

    /// <summary>The picker's side for them, and their group's name.</summary>
    public const string Generation = "cultivated", Group = "Cultivated";

    static readonly object Gate = new();
    static IReadOnlyList<ModFamily>? _families;

    [GeneratedRegex(@"\(-?\d+(?:\.\d+)?--?\d+(?:\.\d+)?\)")] private static partial Regex Range();

    /// <summary>Every cultivated modifier as a family (empty until data/game/modifiers.json is read); read once.</summary>
    public static IReadOnlyList<ModFamily> Families()
    {
        lock (Gate)
        {
            if (_families is { Count: > 0 }) return _families;
            var mods = GameData.Current?.Modifiers ?? GameData.Read()?.Modifiers;
            if (mods is null) return [];
            var stats = GameMods.TradeStats;
            var list = new List<ModFamily>();
            foreach (var m in mods.Mods)
            {
                if (!m.Tags.Contains(Tag) || m.Lines.Count == 0 || m.Lines.Any(l => l.Length == 0)) continue;
                var lines = m.Lines.Select(l => Line(l, stats)).ToList();
                list.Add(new ModFamily($"{Group}|{Generation}|{m.Id}", ModKinds.Cultivated, Generation, lines, [new FamilyTier(0, Math.Max(1, m.Level), Group, m.Lines)])
                {
                    Group = Group,
                });
            }
            return _families = list;
        }
    }

    /// <summary>One line: the trade site's explicit id for its words (its range as "#"), else none - then the picker grays it ("no trade stat").</summary>
    static ModLine Line(string text, StatIndex? stats)
    {
        var hashed = Range().Replace(text, "#");
        var id = stats?.IdsFor(StatIndex.Pattern(hashed))?.FirstOrDefault(x => x.StartsWith("explicit.", StringComparison.Ordinal)) ?? "";
        var shown = id.Length > 0 && stats!.TextForKey(id[(id.IndexOf('.') + 1)..]) is { Length: > 0 } site ? site : HashNumbers(hashed);
        return new ModLine(id, shown) { Note = id.Length == 0 ? "no trade stat" : "" };
    }

    [GeneratedRegex(@"\d+(?:\.\d+)?")] private static partial Regex Number();

    static string HashNumbers(string text) => Number().Replace(text, "#");
}
