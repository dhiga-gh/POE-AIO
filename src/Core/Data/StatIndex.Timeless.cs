namespace PoE2PriceTool.Data;

/// <summary>
/// A timeless jewel's conquering line: the copy writes it as two lines or three ("Remembrancing 862(100-8000) songworthy deeds by the line of
/// Medved(Vorana-Olroth)", "Passives in radius are Conquered by the Kalguur"), and the site's stat list as one stat per conqueror, every one a choice of
/// one stat: explicit.stat_3418580811|21 Vorana, |22 Medved, |23 Olroth (the Kalguur's three), |24 to |28 the Abyssals' five (Amanamu, Kulemak, Kurgal,
/// Tecrod, Ulaman; their line has a third, "Desecration makes this item unstable") - VERIFIED in data/cache/trade-stats.json, 12-29.
/// Dillon 12-29 16:03 UTC, with his picture of the trade site's search (a Count group, at least 1, of the three Kalguur lines, each 862 to 862, and four
/// Heroic Tragedies found): "Make it so that when you search a timeless jewel, it does effectively the search it did here, where it searches like for when
/// it's searching the heroic tragedies, it searches Olroth, Metamed, and Varana, and just doesn't count one of them. And then what we care about is
/// searching the seed. That's all we care about."
/// CLAUDE'S READING (not his words): "Metamed" and "Varana" are Medved and Vorana, the site's words; "just doesn't count one of them" is the Count group
/// needing any one of them, as his picture's Count 1 has it.
/// </summary>
public sealed partial class StatIndex
{
    /// <summary>The words every conquering line's stat has (its second line, lower case as Normalize writes it).</summary>
    const string ConqueredWords = "passives in radius are conquered by";

    /// <summary>True when the stat (its key, "stat_3418580811|22") is a timeless jewel's conquering line.</summary>
    public bool IsTimeless(string statKey) => TextForKey(statKey) is { } text && Normalize(text).Contains(ConqueredWords, StringComparison.Ordinal);

    /// <summary>
    /// Every conqueror's id of the same timeless jewel as this stat (its key), with the conqueror's name: the site's explicit stats whose words are this
    /// one's but for the first line's last word (the name), in the site's order. Empty when the stat is no conquering line.
    /// CLAUDE-CHOICE(timeless-choices-by-words): the conquerors are found by the words (the same line but the name), not by a list of names kept in the app
    /// | IMPLIES: a timeless jewel the site adds later, or a conqueror it adds, is searched the same way once the stat list has it; the Kalguur's three and
    /// the Abyssals' five never mix (their words differ).
    /// </summary>
    public IReadOnlyList<(string Id, string Name)> TimelessChoices(string statKey)
    {
        if (TextForKey(statKey) is not { } text || !Normalize(text).Contains(ConqueredWords, StringComparison.Ordinal)) return [];
        var want = Normalize(WithoutName(text));
        return [.. _explicit.Where(x => Normalize(x.Text).Contains(ConqueredWords, StringComparison.Ordinal) && Normalize(WithoutName(x.Text)) == want)
            .Select(x => (x.Id, NameOf(x.Text))).DistinctBy(x => x.Id)];
    }

    static string FirstLine(string text) => text.Split('\n')[0];

    /// <summary>The conqueror's name: the first line's last word ("Remembrancing # songworthy deeds by the line of Vorana" -> "Vorana").</summary>
    public static string NameOf(string text) => FirstLine(text).TrimEnd().Split(' ')[^1];

    /// <summary>The words without the conqueror's name (the first line's last word).</summary>
    static string WithoutName(string text)
    {
        var line = FirstLine(text);
        var first = line.TrimEnd();
        var cut = first.LastIndexOf(' ');
        return (cut > 0 ? first[..cut] : first) + text[line.Length..];
    }
}
