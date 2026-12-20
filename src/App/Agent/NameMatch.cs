using System.Globalization;
using System.Text;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// T87, Dillon 12-07 19:1x UTC: "I asked it to go to Deshar, but it interpreted me as Dushar. and then it couldn't find it." / "compares it against like
/// the library of words that we have in here of like the different acts as well as like item names and all that, like the objects sort of thing, and
/// find something." A name the speech model misheard, matched to the app's own names by spelling and by sound: two known algorithms (rules card 8g) -
/// the optimal-string-alignment Damerau-Levenshtein distance (spelling) and American Soundex keys (sound), each word's key.
/// CLAUDE-CHOICE(agent-names-closest): a name's likeness is 1 - (edit distance / the longer length), over the whole name (a leading "The" left out:
/// "Glenwood" against "Grelwood") and over its words in a row as many as were said (that part times (words said / the name's words)^0.25), plus 0.15
/// when every word sounds alike (same Soundex keys); a name is taken as meant when
/// its likeness is at least 0.7 and at least 0.1 above the next name's; otherwise the names at 0.5 or more, best first (at most 3), go back to the model
/// to ask him | IMPLIES: "Dushar" opens Deshar and "Glenwood" The Grelwood without asking; a word near two names ("Ogam" near the three Ogham zones) is
/// asked back with those names; a name near nothing is said to be not found, as before.
/// THREADS: any (no state).
/// </summary>
public static class NameMatch
{
    public const double Taken = 0.7, Margin = 0.1, Listed = 0.5;

    /// <summary>The name clearly meant (agent-names-closest), or null.</summary>
    public static T? Best<T>(IEnumerable<T> items, string said, Func<T, string> name) where T : class
    {
        // The next name is the next *other* name: the game files hold some names twice (areas.json: Deshar is G2_8 and G2_8a).
        var ranked = Ranked(items, said, name).ToList();
        if (ranked.Count == 0 || ranked[0].Score < Taken) return null;
        var first = name(ranked[0].Item);
        var next = ranked.FirstOrDefault(r => !string.Equals(name(r.Item), first, StringComparison.OrdinalIgnoreCase));
        return next.Item is null || ranked[0].Score - next.Score >= Margin ? ranked[0].Item : null;
    }

    /// <summary>The closest names (at most <paramref name="count"/>, likeness 0.5 or more), best first.</summary>
    public static List<string> Closest<T>(IEnumerable<T> items, string said, Func<T, string> name, int count = 3) =>
        [.. Ranked(items, said, name).Where(r => r.Score >= Listed).Select(r => name(r.Item)).Distinct(StringComparer.OrdinalIgnoreCase).Take(count)];

    static IEnumerable<(T Item, double Score)> Ranked<T>(IEnumerable<T> items, string said, Func<T, string> name) =>
        items.Select(i => (Item: i, Score: Likeness(said, name(i)))).Where(r => r.Score > 0).OrderByDescending(r => r.Score);

    /// <summary>How alike what he said and a name are, 0 to 1.15 (agent-names-closest).</summary>
    public static double Likeness(string said, string name)
    {
        var s = Words(said);
        var n = Words(name);
        if (s.Count == 0 || n.Count == 0) return 0;
        var spoken = string.Join(' ', s);
        var whole = Similar(spoken, string.Join(' ', n)) + (SoundAlike(s, n) ? 0.15 : 0);
        if (s.Count >= n.Count) return whole;
        // The words said against as many of the name's words in a row; such a part counts for less the more words the name has beyond it
        // ((said / name words)^0.25: "Dushar" is Deshar before The Spires of Deshar).
        var part = 0.0;
        for (var at = 0; at + s.Count <= n.Count; at++)
        {
            var window = n.Skip(at).Take(s.Count).ToList();
            part = Math.Max(part, Similar(spoken, string.Join(' ', window)) + (SoundAlike(s, window) ? 0.15 : 0));
        }
        return Math.Max(whole, part * Math.Pow(s.Count / (double)n.Count, 0.25));
    }

    /// <summary>Every word sounds alike, in order (the same Soundex keys), and is spelled at least half alike.</summary>
    static bool SoundAlike(List<string> a, List<string> b) =>
        a.Count == b.Count && a.Zip(b).All(p => Soundex(p.First) == Soundex(p.Second) && Similar(p.First, p.Second) >= Listed);

    static double Similar(string a, string b) => a.Length == 0 || b.Length == 0 ? 0 : 1 - Distance(a, b) / (double)Math.Max(a.Length, b.Length);

    /// <summary>Lower-case words of letters and digits, a leading "the" left out.</summary>
    static List<string> Words(string text)
    {
        var words = new List<string>();
        var b = new StringBuilder();
        foreach (var c in text.ToLower(CultureInfo.InvariantCulture) + " ")
        {
            if (char.IsLetterOrDigit(c)) b.Append(c);
            else if (c != '\'' && b.Length > 0)
            {
                words.Add(b.ToString());
                b.Clear();
            }
        }
        if (words.Count > 1 && words[0] == "the") words.RemoveAt(0);
        return words;
    }

    /// <summary>The optimal-string-alignment Damerau-Levenshtein distance (insertions, deletions, substitutions and swaps of two neighbours).</summary>
    public static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    /// <summary>American Soundex: the first letter and three digits ("deshar" and "dushar" are both D260).</summary>
    public static string Soundex(string word)
    {
        var letters = word.Where(char.IsLetter).Select(char.ToUpperInvariant).ToArray();
        if (letters.Length == 0) return "";
        static char Code(char c) => c switch
        {
            'B' or 'F' or 'P' or 'V' => '1',
            'C' or 'G' or 'J' or 'K' or 'Q' or 'S' or 'X' or 'Z' => '2',
            'D' or 'T' => '3',
            'L' => '4',
            'M' or 'N' => '5',
            'R' => '6',
            'H' or 'W' => 'h', // no code, and does not part two letters of one code
            _ => '0', // a vowel: no code, but parts two letters of one code
        };
        var key = new StringBuilder().Append(letters[0]);
        var last = Code(letters[0]);
        foreach (var c in letters.Skip(1))
        {
            var code = Code(c);
            if (code == 'h') continue;
            if (code != '0' && code != last) key.Append(code);
            last = code;
            if (key.Length == 4) break;
        }
        return key.ToString().PadRight(4, '0');
    }
}
