namespace PoE2PriceTool.Overlay;

/// <summary>One island rumour the Atlas shows over Uncharted Waters before a Logbook is used: its words, the zone it means, what is inside and its grade.</summary>
public sealed record Rumour(string Words, string Zone, string Inside, string Grade, string Why)
{
    /// <summary>The words' letters only, lower case ("Somethin' fishy..." is "somethinfishy"): what a read is matched against.</summary>
    public string Key { get; } = LogbookRumours.Letters(Words);

    /// <summary>How many words the rumour's start has ("Origin of the fall..." has 4).</summary>
    public int WordCount { get; } = Words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
}

/// <summary>
/// The 20 island rumours and how good each is, for the Logbook rumours overlay (round 118). Dillon 12-27 22:41 UTC: "Can we build an overlay that tells
/// you what the bonuses are from said thing and whether or not they're good for optimal expeditioning inside of this game?"; 23:18: "Can you find online
/// about the rumors which one of those are actually I'm looking for or good? I don't know which ones are good. Fallen Stars probably sounds good."
/// The words, zones, what is inside and the grades are ConquestCapped's 1.0 rumour tier list (updated 12 Dec 2026, read 12-27):
/// https://conquestcapped.com/guides/path-of-exile-2/expedition-tier-list/ and its Logbooks page. It rates by "Remnant quality, free regions, boss drops
/// and rarity first, experience and gold last", and says it is "an early-league list" to be checked again once prices settle.
/// CLAUDE-CHOICE(rumour-grades-conquestcapped): the grades are that list's, the only 1.0 list that grades all 20 (cfnboost 12-24 names the same top picks;
/// aoeah's list is from 0.5) | IMPLIES: his own view of a rumour replaces its grade when he says; the list's own caveat (an early-league list) stands.
/// CLAUDE-CHOICE(rumour-zones-two-sources): "Bleak and awful..." is the Barren Atoll (strongboxes) and "Somethin' fishy..." the Bleached Shoals (clams), as
/// ConquestCapped and vhpg have them; poe2wiki has the two the other way round | IMPLIES: if the game shows otherwise, the two zones swap here.
/// </summary>
public static class LogbookRumours
{
    public const string Source = "ConquestCapped's 1.0 rumour tier list (12 Dec)";

    public static readonly IReadOnlyList<Rumour> All =
    [
        new("Fallen stars...", "Moor of Fallen Skies", "Grand Expedition with buffed Remnants, one with 10 runes", "S", "the best Remnant rumour"),
        new("Unknown ruins...", "Exhumed Ruins", "Grand Expedition with three leylines: blast all three for a free region", "S", "the Logbook pays for itself"),
        new("Origin of the fall...", "Obscure Island", "Olroth and his Shattered Triskelion", "S", "the item for the Aberration"),
        new("End of the circle...", "Sprawling Jungle", "Medved, the Fallen Seer", "A", "a boss worth farming"),
        new("Endless cliffs", "Craggy Peninsula", "Maps and Grand Expeditions with more item rarity and extra Rogue Exiles", "A", "more rarity"),
        new("Sulphite!", "Scorched Cay", "More item rarity and a hidden boss you can free", "A", "more rarity"),
        new("Bleak and awful...", "Barren Atoll", "Several extra Strongboxes, buried and in a Smuggler's Den", "A", "extra Strongboxes"),
        new("Reflective waters...", "The Fractured Lake", "Unique map with a special ring base at the end", "A", "a special ring base"),
        new("A good fellow...", "Moment of Zen", "Unique map: the Nameless Seer grants a random unique", "A", "a free unique"),
        new("Crazed Chieftain...", "The Jade Isles", "Map boss with a chance at Rakiata's Flow; the map can be failed on death", "A", "a chance at Rakiata's Flow"),
        new("Cold as ice...", "Frigid Bluffs", "Vaal relics add old Expedition buffs; bosses frozen in ice", "B", "good with a strong build"),
        new("Somethin' fishy...", "Bleached Shoals", "Clam chests with Pearlescent Amulets", "B", "if the amulets sell"),
        new("Warm but risky...", "Grazed Prairie", "Azmeri wisps, experience, Beyond and hoards", "B", "a fine all-round zone"),
        new("It's dry at least...", "Sloughed Gully", "Woodman's Locker chests behind stronger monsters", "B", "fine"),
        new("Nothin' to drink...", "Stagnant Basin", "Oil derricks with large explosions", "B", "fine, nothing special"),
        new("All that glitters...", "Castaway", "Unique map with a huge amount of gold", "B", "when you need gold"),
        new("The last to fall...", "Mournful Cliffside", "Vorana: for the quest, later only if her drops sell", "C", "rarely worth it after the quest"),
        new("Wild roaming free...", "Lush Isle", "More experience, Coalesced Corruption and totems", "C", "for levelling, weak for profit"),
        new("Almost paradise.", "Untainted Paradise", "Extra experience but no item drops", "C", "only for experience"),
        new("Stardrinker...", "Secluded Temple", "Uhtred, small chance at the Drained Mana Rune", "D", "rarely worth the Logbook"),
    ];

    /// <summary>The grades best first.</summary>
    public const string Grades = "SABCD";

    /// <summary>A grade's place, best first (S 0 ... D 4; anything else last).</summary>
    public static int Rank(string grade) => Grades.IndexOf(grade, StringComparison.Ordinal) is var i and >= 0 ? i : Grades.Length;

    /// <summary>
    /// CLAUDE-CHOICE(rumour-match-0.8): a rumour is read where the read's letters, run together across words, hold its start with at most one letter in
    /// five changed, missing or added (rounded down: "Sulphite!" one, "Fallen stars..." two) - where Windows splits or joins the words does not matter |
    /// IMPLIES: HYPOTHESIS that Windows reads the game's pop-up that well - tested only on made-up pictures until his screenshot of the pop-up; letters
    /// this near a rumour's in other words on the screen would be read as it (none on his two Atlas screenshots).
    /// Round 118's check, 12-27: on a made-up pop-up drawn at one place of his Atlas, a part's read missed "Fallen stars..." while matching words one by
    /// one; reading the letters run together is the change that followed.
    /// </summary>
    public const double MatchAt = 0.8;

    /// <summary>The rumours in a read of the screen, each with how many times it shows (a rumoured zone can show twice), in the order the list has them.</summary>
    public static IReadOnlyList<(Rumour Rumour, int Count)> Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var letters = Letters(text);
        var found = new List<(Rumour, int)>();
        foreach (var r in All)
            if (CountNear(letters, r.Key, Allowed(r.Key.Length)) is var count and > 0) found.Add((r, count));
        return found;
    }

    /// <summary>The letters a rumour's start may have wrong: one in five, rounded down.</summary>
    public static int Allowed(int length) => (int)Math.Floor(length * (1 - MatchAt) + 1e-9);

    /// <summary>How many times <paramref name="key"/> shows in <paramref name="text"/> with at most <paramref name="k"/> letters changed, missing or
    /// added (Sellers' search: the edit distance with a free start anywhere in the text); two showings never share their letters.</summary>
    public static int CountNear(string text, string key, int k)
    {
        var m = key.Length;
        if (m == 0 || text.Length < m - k) return 0;
        var col = new int[m + 1];
        for (var i = 0; i <= m; i++) col[i] = i;
        int count = 0, blockedTo = -1;
        for (var j = 0; j < text.Length; j++)
        {
            var diag = col[0];
            col[0] = 0;
            for (var i = 1; i <= m; i++)
            {
                var up = col[i];
                col[i] = Math.Min(Math.Min(col[i - 1] + 1, up + 1), diag + (key[i - 1] == text[j] ? 0 : 1));
                diag = up;
            }
            if (col[m] > k || j <= blockedTo) continue;
            count++;
            blockedTo = j + Math.Max(k, m / 2); // the same showing ends at the next few letters too; the next one cannot end before m - k on
        }
        return count;
    }

    /// <summary>
    /// The parts of a game picture read one by one (round 118's check, 12-27: Windows' reader gave the made-up pop-up's three rumours word for word from
    /// its box alone, but none from the whole 2560 x 1440 picture of his Atlas with the box drawn on it, and two at 0.75 of the size - a big, busy
    /// picture loses text; at 1920 x 1080 the whole picture gave all three).
    /// CLAUDE-CHOICE(rumour-read-in-tiles): 0.75 x 0.6 of the game's height each, overlapping by 0.25 and 0.15 of it (2560 x 1440: 4 across, 2 down) |
    /// IMPLIES: a pop-up up to 0.25 of the height wide and 0.15 high lies whole in one part wherever it is; a read costs 8 reads of the parts.
    /// </summary>
    public static IReadOnlyList<(int X, int Y, int W, int H)> Tiles(int w, int h)
    {
        int tw = Math.Min(w, (int)Math.Round(0.75 * h)), th = Math.Min(h, (int)Math.Round(0.6 * h));
        int ox = (int)Math.Round(0.25 * h), oy = (int)Math.Round(0.15 * h);
        int cols = tw >= w ? 1 : (int)Math.Ceiling((double)(w - tw) / Math.Max(1, tw - ox)) + 1;
        int rows = th >= h ? 1 : (int)Math.Ceiling((double)(h - th) / Math.Max(1, th - oy)) + 1;
        var tiles = new List<(int, int, int, int)>();
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
                tiles.Add((cols == 1 ? 0 : (int)Math.Round((double)(w - tw) * c / (cols - 1)), rows == 1 ? 0 : (int)Math.Round((double)(h - th) * r / (rows - 1)), tw, th));
        return tiles;
    }

    /// <summary>The rumours in a game picture read part by part (Tiles), each with the most times one part showed it (the parts overlap, so a rumour
    /// read in two parts is one rumour). Words: how many words the parts read in all; Failed: parts whose read failed.</summary>
    public static IReadOnlyList<(Rumour Rumour, int Count)> FindInTiles(PoE2PriceTool.Stash.GrayImage picture, Func<PoE2PriceTool.Stash.GrayImage, string?> read,
        out int words, out int failed)
    {
        (words, failed) = (0, 0);
        var best = new Dictionary<Rumour, int>();
        foreach (var (x, y, w, h) in Tiles(picture.Width, picture.Height))
        {
            if (PoE2PriceTool.CastleWar.CastleSight.CutRect(picture, x, y, w, h) is not { } part) continue;
            var text = read(part);
            if (text is null) { failed++; continue; }
            words += text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            foreach (var (r, count) in Find(text)) best[r] = Math.Max(best.GetValueOrDefault(r), count);
        }
        return All.Where(best.ContainsKey).Select(r => (r, best[r])).ToList();
    }

    /// <summary>A word's letters only, lower case (an apostrophe or full stop dropped).</summary>
    public static string Letters(string s)
    {
        Span<char> keep = s.Length <= 256 ? stackalloc char[s.Length] : new char[s.Length];
        var n = 0;
        foreach (var c in s)
            if (char.IsLetter(c)) keep[n++] = char.ToLowerInvariant(c);
        return new string(keep[..n]);
    }

    /// <summary>How alike two strings are: 1 less the letters to change (Levenshtein) over the longer one's length.</summary>
    public static double Alike(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        if (Math.Abs(a.Length - b.Length) > Math.Max(a.Length, b.Length) * (1 - MatchAt) + 1) return 0;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return 1 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }

    /// <summary>
    /// The Atlas's row of tabs (ACT 1 ... ACT 6, ENDGAME, top middle of the game), and whether a read of it says the Atlas is up. On his screenshots 156 and 160
    /// (12-19 and 12-20, the whole game) Windows read "Acr 1 Acr2 ACT 3 ACT 4 Acr 5 ACT 6 ENDGAME" and "ACT 1 ACT 2 ACT 3 ACT 4 ACT 5 ACT 6 , ENDGAME".
    /// CLAUDE-CHOICE(rumour-atlas-by-tabs): the Atlas is up when ENDGAME is read, or ACT (or Acr) twice | IMPLIES: the whole screen is read only on the
    /// Atlas, so in maps and towns each rest of the pointer costs a read of the row only (a few milliseconds); with the inventory open over ENDGAME the
    /// ACTs still count.
    /// </summary>
    public static (int X, int Y, int W, int H) TabRow(int w, int h)
    {
        // CLAUDE-CHOICE(rumour-tab-row-band): 0.04 to 0.09 of the height down, 0.32 of the height either side of the middle (the castle arrows' row,
        // CastleSight.AtlasRow, a little taller) - the band read on his screenshots 156 and 160 | IMPLIES: a game window of another shape is read the same.
        int half = (int)Math.Round(0.32 * h), top = (int)Math.Round(0.04 * h), bottom = (int)Math.Round(0.09 * h);
        int left = Math.Max(0, w / 2 - half), right = Math.Min(w, w / 2 + half);
        return (left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>Whether a read of the row of tabs (TabRow) says the Atlas is up: see TabRow.</summary>
    public static bool AtlasTabs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var acts = 0;
        foreach (var w in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Letters))
        {
            if (Alike(w, "endgame") >= 0.7) return true;
            if (w.StartsWith("act", StringComparison.Ordinal) || w.StartsWith("acr", StringComparison.Ordinal)) acts++;
        }
        return acts >= 2;
    }
}

/// <summary>
/// What the overlay keeps while he checks Logbooks: each Uncharted Waters icon he rested on, and every rumour read there, across every look. Dillon 12-27
/// 22:42 UTC: "oftentimes you have to like put in the logbook, take out the logbook, put in the logbook, take out the logbook to do it. So ideally it just
/// keeps track of that too." Only three rumours show at a time where a region can hold more; what is in the inventory (and an active Saga) changes which
/// three, so each look can add new ones.
/// CLAUDE'S READING (not his words): "keeps track" is taken as gathering every rumour read on the same icon across his looks, so the list grows each time
/// he takes the Logbook out and puts it back.
/// CLAUDE-CHOICE(rumour-node-by-place): an icon is told by where the pointer rested, within 4% of the game's height of an earlier icon's place | IMPLIES:
/// after dragging the Atlas the same icon counts as a new one; two icons closer than that would be taken as one.
/// </summary>
public sealed class RumourLog
{
    public sealed class Node
    {
        public double X { get; init; }
        public double Y { get; init; }
        /// <summary>Each rumour read here, with the most times it showed in one look and in how many looks it was read.</summary>
        public Dictionary<Rumour, (int Count, int Looks)> Seen { get; } = [];
        /// <summary>The looks at this icon that read at least one rumour.</summary>
        public int Looks { get; set; }
        public DateTime Last { get; set; }
        /// <summary>The rumours already counted in the newest look (a second read in the same rest counts only what the first missed).</summary>
        internal HashSet<Rumour> ThisLook { get; } = [];

        /// <summary>The rumours read here, best grade first, then as often read.</summary>
        public IReadOnlyList<(Rumour Rumour, int Count, int Looks)> Rumours =>
            Seen.Select(kv => (kv.Key, kv.Value.Count, kv.Value.Looks)).OrderBy(r => LogbookRumours.Rank(r.Key.Grade)).ThenByDescending(r => r.Looks).ToList();

        /// <summary>The best grade read here ("" for none).</summary>
        public string Best => Seen.Count == 0 ? "" : Seen.Keys.MinBy(r => LogbookRumours.Rank(r.Grade))!.Grade;
    }

    /// <summary>CLAUDE-CHOICE(rumour-log-8-icons): the last 8 icons are kept | IMPLIES: a ninth drops the oldest; the app's restart clears them.</summary>
    public const int Kept = 8;
    public const double NearShare = 0.04;

    readonly List<Node> _nodes = [];

    public IReadOnlyList<Node> Nodes => _nodes;

    /// <summary>A look's rumours added to the icon at (x, y) (the game picture's dots; <paramref name="gameHeight"/> sets how near counts as the same icon).
    /// <paramref name="newLook"/>: the first read of a rest that found rumours (false: a second read in the same rest, which adds what the first missed
    /// without counting another look). Returns that icon, or null when the look read no rumour.</summary>
    public Node? Add(double x, double y, double gameHeight, IReadOnlyList<(Rumour Rumour, int Count)> found, DateTime now, bool newLook = true)
    {
        if (found.Count == 0) return null;
        var near = NearShare * gameHeight;
        var node = _nodes.Where(n => Math.Abs(n.X - x) <= near && Math.Abs(n.Y - y) <= near).MinBy(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y));
        if (node is null)
        {
            node = new Node { X = x, Y = y };
            _nodes.Add(node);
            if (_nodes.Count > Kept) _nodes.RemoveAt(0);
        }
        if (newLook || node.Looks == 0)
        {
            node.Looks++;
            node.ThisLook.Clear();
        }
        node.Last = now;
        foreach (var (r, count) in found)
        {
            var counted = !node.ThisLook.Add(r);
            node.Seen[r] = node.Seen.TryGetValue(r, out var had) ? (Math.Max(had.Count, count), had.Looks + (counted ? 0 : 1)) : (count, 1);
        }
        return node;
    }

    public void Clear() => _nodes.Clear();
}
