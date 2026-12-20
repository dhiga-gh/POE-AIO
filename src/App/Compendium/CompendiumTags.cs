using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PoE2PriceTool.App.Compendium;

// The Compendium's coloured tags (TM14, Dillon 12-06 16:48: "What I'm not seeing here in the modifiers section is the tags ... Increased fire damage has
// a oh, I see it here. It's on the left. Can we color these instead?"). A tag belongs to one family; each family has one of the app's token colours
// (Theme\Tokens.xaml) - the chip's words in that colour on a 16% tint of it. Modifiers' tags (modifiers.json) and gems' tags (skills.json) share it.

/// <summary>A tag as a chip shows it: its words and its colour family ("" = no family: the plain Glass chip).</summary>
public sealed record TagChip(string Text, string Family)
{
    /// <summary>No tooltip (the card's "+N" chip, MoreChip, has one); here so the chips' shared tooltip binding finds it (F9 of the fresh check).</summary>
    public string? Tip => null;
}

public static class TagColours
{
    // CLAUDE-CHOICE(compendium-tag-families): one colour per tag family, from the app's tokens - physical RarityNormal (grey), fire VerdictWorse (red),
    // cold CurrencyDivine (ice blue), lightning RarityRare (yellow), chaos AccentViolet, elemental and resistance AccentTeal, attack RarityUnique
    // (orange), caster and spell AccentIndigo, defences CurrencyChaos (tan), life VerdictBetter (green), mana RarityMagic, speed BaseGold, critical
    // VerdictEven (amber, its own - F7 of the round's check: not white), attribute CurrencyExalted, minion AccentBlue; every other tag (damage, resource, ailment, curse, gem ...) the plain chip |
    // IMPLIES: an elemental resistance reads in its element's colour (fire_resistance red), "resistance" alone teal; sixteen token colours for sixteen
    // families, so a few sit near each other (speed / critical / lightning, caster / minion).
    static readonly Dictionary<string, string> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["physical"] = "physical", ["physical_damage"] = "physical", ["bleed"] = "physical",
        ["fire"] = "fire", ["fire_resistance"] = "fire",
        ["cold"] = "cold", ["cold_resistance"] = "cold",
        ["lightning"] = "lightning", ["lightning_resistance"] = "lightning",
        ["chaos"] = "chaos", ["chaos_damage"] = "chaos", ["chaos_resistance"] = "chaos", ["poison"] = "chaos",
        ["elemental"] = "elemental", ["elemental_damage"] = "elemental", ["elemental_resistance"] = "elemental",
        ["resistance"] = "resistance",
        ["attack"] = "attack", ["frenzy_charge"] = "attack", ["melee"] = "attack", ["bow"] = "attack",
        ["caster"] = "caster", ["caster_damage"] = "caster", ["caster_speed"] = "caster", ["caster_critical"] = "caster", ["power_charge"] = "caster",
        ["spell"] = "caster",
        ["defences"] = "defences", ["armour"] = "defences", ["evasion"] = "defences", ["energy_shield"] = "defences", ["block"] = "defences",
        ["endurance_charge"] = "defences",
        ["life"] = "life", ["flat_life_regen"] = "life", ["life_flask"] = "life",
        ["mana"] = "mana",
        ["speed"] = "speed",
        ["critical"] = "critical",
        ["attribute"] = "attribute",
        ["minion"] = "minion", ["minion_damage"] = "minion", ["minion_speed"] = "minion", ["minion_resistance"] = "minion",
    };

    static readonly Dictionary<string, string> Tokens = new(StringComparer.Ordinal)
    {
        ["physical"] = "RarityNormal", ["fire"] = "VerdictWorse", ["cold"] = "CurrencyDivine", ["lightning"] = "RarityRare", ["chaos"] = "AccentViolet",
        ["elemental"] = "AccentTeal", ["resistance"] = "AccentTeal", ["attack"] = "RarityUnique", ["caster"] = "AccentIndigo", ["defences"] = "CurrencyChaos",
        ["life"] = "VerdictBetter", ["mana"] = "RarityMagic", ["speed"] = "BaseGold", ["critical"] = "VerdictEven", ["attribute"] = "CurrencyExalted",
        ["minion"] = "AccentBlue",
        // UCM2 (Dillon 12-06 22:03 UTC: "they have like Amamamu and like other Abyssal Lord tags. Can we make sure those are on there?").
        // CLAUDE-CHOICE(compendium-lord-colours): each Abyssal Lord a token colour of his own, away from the elements' (fire red, cold ice blue,
        // lightning yellow, elemental teal) - Amanamu RarityUnique (orange), Kurgal AccentIndigo, Ulaman VerdictBetter (green), the three
        // attribute-like hues his modifiers lean to (strength, intelligence, dexterity) - and a lord's chip carries a ring of its colour, which no
        // other chip has | IMPLIES: a lord shares his hue with a tag family (attack orange, caster indigo, life green), told apart by the ring and
        // the capitalised name; a lord the game adds later has a plain chip until he gets a colour here.
        ["lord-amanamu"] = "RarityUnique", ["lord-kurgal"] = "AccentIndigo", ["lord-ulaman"] = "VerdictBetter",
        // CLAUDE-CHOICE(compendium-bloodvial-colours): 1.0's four Bloodvials (Dillon 12-11: "Bloodvial of Eldra ... new modifier pools id love to get
        // pulled") get a lord's ringed chip each, in theme tokens only: Komaki VerdictWorse (blood red), Eldra CurrencyExalted, Rithva BaseGold, Sevira
        // AccentViolet | IMPLIES: Komaki's red is the fire family's hue, told apart by the ring and the capitalised name.
        ["lord-komaki"] = "VerdictWorse", ["lord-eldra"] = "CurrencyExalted", ["lord-rithva"] = "BaseGold", ["lord-sevira"] = "AccentViolet",
    };

    /// <summary>The tag's colour family ("" when it has none).</summary>
    public static string FamilyOf(string tag) => IsLord(tag) ? "lord-" + tag.ToLowerInvariant() : Families.GetValueOrDefault(tag) ?? "";

    /// <summary>An Abyssal Lord's tag (CompendiumIndex.LordsOf puts his name, capitalised, among a card's tags; the game's own tags are lower case).</summary>
    public static bool IsLord(string tag) => tag.Length > 0 && char.IsUpper(tag[0]);

    /// <summary>
    /// CLAUDE-CHOICE(compendium-hidden-mod-tags): the game's bookkeeping tags are not shown as chips (they stay in the search) - the ones ending "_mod"
    /// (unveiled_mod, amanamu_mod ...), the herrings, and the abyss / heart jewel sets | IMPLIES: a card's chips are the tags a player reads; a search
    /// for "unveiled" still finds those mods.
    /// </summary>
    public static bool IsShown(string tag) =>
        !(tag.EndsWith("_mod", StringComparison.Ordinal) || tag.Contains("herring", StringComparison.Ordinal) || tag.StartsWith("historic_", StringComparison.Ordinal)
          || tag.StartsWith("heart_unique", StringComparison.Ordinal) || tag.StartsWith("kulemak", StringComparison.Ordinal) || tag.StartsWith("watcher_", StringComparison.Ordinal)
          || tag.StartsWith("strongbox", StringComparison.Ordinal) || tag == "chaos_warband");

    /// <summary>A modifier tag as words: "elemental_damage" -> "elemental damage".</summary>
    public static string Words(string tag) => tag.Replace('_', ' ');

    /// <summary>A modifier's tags as chips: the shown ones, their words, coloured by family.</summary>
    public static List<TagChip> ModChips(IEnumerable<string> tags) => tags.Where(IsShown).Select(t => new TagChip(Words(t), FamilyOf(t))).ToList();

    static readonly Dictionary<string, (Brush Fore, Brush Back, Brush Ring)> Cache = new(StringComparer.Ordinal);

    /// <summary>The family's brushes (window's thread: they are read from the app's resources and frozen once).</summary>
    internal static (Brush Fore, Brush Back, Brush Ring)? BrushesOf(string? family)
    {
        if (family is not { Length: > 0 } || !Tokens.TryGetValue(family, out var key)) return null;
        if (Cache.TryGetValue(family, out var hit)) return hit;
        if (Application.Current?.TryFindResource(key) is not SolidColorBrush token) return null;
        var back = new SolidColorBrush(token.Color) { Opacity = 0.16 };
        var ring = new SolidColorBrush(token.Color) { Opacity = 0.55 };
        back.Freeze();
        ring.Freeze();
        var made = ((Brush)token, (Brush)back, (Brush)ring);
        Cache[family] = made;
        return made;
    }

    /// <summary>A family -> its words' brush (the plain chip's muted words when it has none).</summary>
    public static readonly IValueConverter Fore = new Pick(b => b.Fore, "OnSurfaceMuted");
    /// <summary>A family -> its chip's 16% tint (Glass when it has none).</summary>
    public static readonly IValueConverter Back = new Pick(b => b.Back, "Glass");
    /// <summary>A family -> a 55% ring (a picked filter chip's border; the indigo ring when it has none).</summary>
    public static readonly IValueConverter Ring = new Pick(b => b.Ring, "AccentIndigo");
    /// <summary>A family -> the chip's own ring: a lord's colour for a lord (compendium-lord-colours), none for any other chip.</summary>
    public static readonly IValueConverter Edge = new LordEdge();

    sealed class LordEdge : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string f && f.StartsWith("lord-", StringComparison.Ordinal) && BrushesOf(f) is { } b ? b.Ring : Brushes.Transparent;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }

    sealed class Pick(Func<(Brush Fore, Brush Back, Brush Ring), Brush> pick, string fallback) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            BrushesOf(value as string) is { } b ? pick(b) : Application.Current?.TryFindResource(fallback) ?? Brushes.Transparent;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
