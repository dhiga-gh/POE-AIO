using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoE2PriceTool.CastleWar;

/// <summary>
/// config/castle-war.json, written by the app (the Castle war page and its overlay), never by hand: which castle is his, the castle he is heading for, the
/// names he gave castles, whether the arrows over the Atlas are on, and how big a square is on his screen.
/// Dillon 12-20 00:54 UTC: "is there an overlay in game that you can put in there to like direct me towards where the other keeps should be? And we can put
/// like a setting, and then you can build the map in there."
/// </summary>
public sealed class CastleWarConfig
{
    public const string FileName = "castle-war.json";

    /// <summary>His castle, picked on the page; null: the one his account holds (the newest taken), else none.</summary>
    public int? Mine { get; set; }

    /// <summary>The castle he is heading for: the overlay's big arrow points to it and the page draws the way there.</summary>
    public int? Target { get; set; }

    /// <summary>Names he typed for castles, by their number (over the names known from his own looks, <see cref="CastleNames.Seen"/>).</summary>
    public Dictionary<int, string> Names { get; set; } = [];

    /// <summary>The arrows over the Atlas are on (the page's switch).
    /// CLAUDE-CHOICE(castle-overlay-default-off): off until he turns it on - it draws over the whole game | IMPLIES: nothing shows over the game from this
    /// until the page's switch is pressed; once on, it is on again at the next start.</summary>
    public bool Overlay { get; set; }

    /// <summary>One square of the Atlas, as a share of the game window's width, once he has set it on the overlay ("Set the size"); null: <see cref="DefaultSquare"/>.</summary>
    public double? Square { get; set; }

    /// <summary>
    /// CLAUDE-CHOICE(castle-square-default): 0.215 of the game's width - castle 55 lay about 1,300 px left of castle 26 (3 squares) on his 2,000 px wide
    /// screenshot of 12-20, at the Atlas's widest zoom (his 00:2x words: "I can't zoom out more than this") | IMPLIES: HYPOTHESIS until he sets the size on
    /// his own screen; zoomed in, the marks are too close together until the size is set again.
    /// </summary>
    public const double DefaultSquare = 0.215;

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public const string Header =
        "// The castle war (Conquerors of Wraeclast): written by the app's Castle war page (Compendium) and its arrows over the Atlas - not edited by hand.\n" +
        "//   mine: your castle's number (none: the one your account holds); target: the castle you are heading for; names: names you gave castles;\n" +
        "//   overlay: the arrows over the Atlas are on; square: one Atlas square as a share of the game window's width (set on the overlay).\n";

    public static CastleWarConfig Load()
    {
        var path = Paths.Config(FileName);
        try
        {
            if (!File.Exists(path)) return new CastleWarConfig();
            return JsonSerializer.Deserialize<CastleWarConfig>(File.ReadAllText(path), Options) ?? new CastleWarConfig();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"{FileName} was not read ({ex.Message}); the castle war starts with nothing picked.");
            return new CastleWarConfig();
        }
    }

    /// <summary>Writes the file whole. Never throws: a failure is logged and the choice lasts until the app closes.</summary>
    public void Save()
    {
        var path = Paths.Config(FileName);
        try
        {
            File.WriteAllText(path + ".tmp", Header + JsonSerializer.Serialize(this, Options) + "\n");
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{FileName} was not saved ({ex.Message}).");
        }
    }

    /// <summary>His castle on this map: the one picked, else the newest his account holds.</summary>
    public Castle? MineOn(CastleMap map) =>
        Mine is { } m && map[m] is { } picked ? picked : map.His.OrderByDescending(c => c.Captured ?? DateTimeOffset.MinValue).FirstOrDefault();

    /// <summary>The castle's name: his, else one seen, else null.</summary>
    public string? NameOf(int index) => Names.TryGetValue(index, out var n) && n.Length > 0 ? n : CastleNames.Seen.GetValueOrDefault(index);
}

/// <summary>
/// Castle names. GGG's list has none; a castle's name is two words of the game's Words table (the faction's word list 61 and the kind, list 62 - VERIFIED
/// 12-20), shown only in the game. The first four are the ones he read out in the game on 12-20 (00:2x-00:51 UTC), matched to the list by where they stand
/// and their commanders; the spellings are the game's words (he said "Wayland", "Shaqiri"; the word list has Weylin, Shakari).
/// The other 33 are the whole Ezomyte list from his two pictures of the game's castle list (12-20 21:40 UTC, "fill in names of castles pls"), matched to
/// GGG's list read at 21:40 UTC by Power and the Protected count: the game's Power is 91,000 + 819,000 x GGG's relative strength (all 33 within 2,300 of
/// his pictures, and every Protected count within 3 of GGG's commanders - VERIFIED 12-20 on all 33). Three pairs stood close
/// (Craiceann Acropolis / Hrimnor Keep, Varashta Rampart / Lani Hua Palace, Skothe Garrison / Greatwolf Garrison); each went the way that keeps the
/// pictures' order, which also fits the common drift of about 940 Power (HYPOTHESIS for the first and third pairs: the other way is off by the same
/// total for the first, and by 3,915 against 3,199 for the third; the second is VERIFIED, 7,088 against 1,918). The third pair is VERIFIED since 12-28: his
/// Maraketh list, in castle-number order, has Greatwolf Garrison at #93's place, so Skothe Garrison is #41.
/// CLAUDE-CHOICE(castle-names-stay): a castle keeps its name when another faction takes it | IMPLIES: if names changed with the holder, these would go wrong.
/// VERIFIED 12-28: nine castles of his 12-20 Ezomyte list (6, 7, 8, 10, 18, 35, 46, 65, 93) are Maraketh now and carry the same names in the game.
/// </summary>
public static class CastleNames
{
    public static readonly IReadOnlyDictionary<int, string> Seen = new Dictionary<int, string>
    {
        [26] = "Weylin Stronghold",
        [55] = "Shakari Acropolis",
        [75] = "Garukhan Keep",
        [48] = "Craiceann Refuge",
        // His pictures of the Ezomyte list, 12-20 21:40 UTC (by castle number).
        [0] = "Hinekora Hold",
        [6] = "Khatal Bastion",
        [7] = "Khatal Keep",
        [8] = "Weylin Bastion",
        [10] = "Hinekora Manor",
        [14] = "Greatwolf Refuge",
        [18] = "Valako Manor",
        [19] = "Craiceann Acropolis",
        [20] = "Varashta Manor",
        [33] = "Varashta Rampart",
        [34] = "Garukhan Hold",
        [35] = "Greatwolf Stronghold",
        [37] = "Ngamahu Stronghold",
        [39] = "Rashi Manor",
        [41] = "Skothe Garrison",
        [44] = "Lani Hua Stronghold",
        [46] = "Kitava Stronghold",
        [49] = "Rigwald Fortress",
        [54] = "Tawhoa Manor",
        [56] = "Rigwald Bastion",
        [60] = "Shakari Redoubt",
        [65] = "Ngamahu Hold",
        [69] = "Sione Manor",
        [71] = "Lundara Refuge",
        [72] = "Rongokurai Manor",
        [73] = "Gull Keep",
        [77] = "Ngamahu Manor",
        [80] = "Weylin Refuge",
        [86] = "Hrimnor Keep",
        [90] = "Solerai Redoubt",
        [93] = "Greatwolf Garrison",
        [94] = "Lani Hua Palace",
        [97] = "Khatal Redoubt",
        // His pictures of the Maraketh list, 12-28 (round 124, "can you update names"; GGG's list read 06:02 UTC). The game lists a faction's castles in
        // castle-number order (VERIFIED: the 10 castles named before - 6, 7, 8, 10, 18, 26, 35, 46, 65, 93 - stand where their numbers put them, the 36 rows
        // are GGG's 37 Maraketh castles without the destroyed #43, every Protected count within 14 of GGG's commanders, most within 3, and the four castles
        // under full Power within 900 of 82,000 + 738,000 x relative strength: the game's top Power is 820,000 now).
        [2] = "Solerai Manor",
        [4] = "Shakari Refuge",
        [5] = "Greatwolf Hold",
        // The first letters were under a stream overlay in his picture ("T...whoa Keep"); Tawhoa is the one word of list 61 that fits.
        [9] = "Tawhoa Keep",
        [13] = "Valako Stronghold",
        [22] = "Greatwolf Keep",
        [24] = "Skothe Bastion",
        [27] = "Rashi Bastion",
        [31] = "Halani Refuge",
        [36] = "Lundara Keep",
        [38] = "Rashi Hold",
        [40] = "Halani Stronghold",
        [42] = "Solerai Keep",
        [52] = "Fenumus Palace",
        [53] = "Greatwolf Palace",
        [67] = "Solerai Refuge",
        [74] = "Lundara Redoubt",
        [76] = "Ramako Fortress",
        [79] = "Hrimnor Rampart",
        [82] = "Asenath Hold",
        [83] = "Hinekora Redoubt",
        [84] = "Hrimnor Garrison",
        [85] = "Lani Hua Acropolis",
        [87] = "Tawhoa Redoubt",
        [88] = "Tukohama Palace",
        [96] = "Tasalio Palace",
        // His pictures of the Karui list, 12-28 20:20 UTC (round 128, "new castles"; GGG's list read 20:22 UTC, last_update 20:22:55). Castle-number order
        // again (VERIFIED: his 28 rows are GGG's 28 Karui castles one for one, the 9 named before - 0, 14, 40, 48, 55, 72, 75, 80, 90 - stand where their
        // numbers put them, every Protected count within 2 of GGG's commanders, the two blank ones have 0, and the six castles under full Power within
        // 1,400 of 160,000 + 1,440,000 x relative strength: the game's top Power is 1,600,000 now). The app's saved list of 16:03 UTC was already out of
        // date (17 and 61 were taken by Karui after it; 29, 34 and 57 were lost), so the names went by the fresh list.
        [3] = "Skothe Stronghold",
        [15] = "Shakari Bastion",
        [17] = "Tukohama Acropolis",
        [23] = "Ngamahu Palace",
        [28] = "Rigwald Palace",
        [30] = "Asenath Bastion",
        [47] = "Varashta Hold",
        [58] = "Halani Palace",
        [59] = "Varashta Keep",
        [61] = "Kitava Hold",
        [62] = "Asenath Keep",
        [63] = "Craiceann Hold",
        [64] = "Garukhan Garrison",
        [66] = "Greatwolf Acropolis",
        [68] = "Greatwolf Fortress",
        [70] = "Kitava Redoubt",
        [92] = "Craiceann Stronghold",
        [95] = "Varashta Bastion",
        [98] = "Skothe Fortress",
    };
}
