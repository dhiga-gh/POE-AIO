using System.Globalization;

namespace PoE2PriceTool.Filters;

/// <summary>One of the game's voice lines for filters: its number on the page, its word in a filter, what it says.</summary>
public sealed record GameVoice(int Number, string Word, string Says)
{
    /// <summary>Its name in the game's sound bank: "SH22Divine".</summary>
    public string InBank => "SH22" + Word[2..];
}

/// <summary>His bracket looks, laid over a filter's rules: only the lines he changed, the rest as the filter has them.</summary>
public sealed class FilterStyles(IEnumerable<FilterStyle> styles)
{
    public static readonly FilterStyles None = new([]);

    readonly Dictionary<(FilterKind, string?, FilterShelf), FilterStyle> _by = styles.Where(s => s.Set.Count > 0).ToDictionary(s => s.Key);

    public int Count => _by.Count;
    public IEnumerable<FilterStyle> All => _by.Values;

    /// <summary>The bracket an item belongs to: its kind, for gear with its rarity; every unique is one kind, whatever its base.</summary>
    public static (FilterKind Kind, string? Rarity) Group(FilterItem item, string? rarity) =>
        rarity == "Unique" ? (FilterKind.Uniques, rarity) : (item.Kind, item.ByRarity ? rarity : null);

    /// <summary>A rule's lines with his changes over them.</summary>
    public IReadOnlyDictionary<string, string> Over(IReadOnlyDictionary<string, string> actions, FilterKind kind, string? rarity, FilterShelf shelf)
    {
        if (!_by.TryGetValue((kind, rarity, shelf), out var s)) return actions;
        var a = new Dictionary<string, string>(actions, StringComparer.Ordinal);
        foreach (var (word, value) in s.Set) if (value == null) a.Remove(word); else a[word] = value;
        return a;
    }

    public IReadOnlyDictionary<string, string> Over(FilterRule rule, FilterItem item, string? rarity)
    {
        var (kind, r) = Group(item, rarity);
        return Over(rule.Actions, kind, r, FilterShelves.Of(rule));
    }

    // ---- what a look can be set to ----

    /// <summary>The words for a drop's sound; only one of them may stand in a rule.</summary>
    static readonly string[] SoundWords = ["PlayAlertSound", "PlayAlertSoundPositional", "CustomAlertSound", "CustomAlertSoundOptional"];

    /// <summary>The colours the game knows for a beam and a map icon.</summary>
    public static readonly string[] Colours = ["Red", "Green", "Blue", "Brown", "White", "Yellow", "Cyan", "Grey", "Orange", "Pink", "Purple"];
    public static readonly string[] Shapes = ["Circle", "Diamond", "Hexagon", "Square", "Star", "Triangle", "Cross", "Moon", "Raindrop", "Kite", "Pentagon", "UpsideDownHouse"];
    /// <summary>The game's own alert sounds, 1 to 16.</summary>
    public const int Sounds = 16;

    /// <summary>
    /// The voice lines the game has for filters beside its sixteen sounds, numbered on from them as FilterBlade numbers them: the word a filter names each by,
    /// what it says, and the sound's name in the game's own sound bank. All ten stand in the game's table of sounds (read 12-17).
    /// </summary>
    public static readonly IReadOnlyList<GameVoice> Voices =
    [
        new(17, "ShAlchemy", "Orb of Alchemy"), new(18, "ShBlessed", "Blessed Orb"), new(19, "ShChaos", "Chaos Orb"), new(20, "ShFusing", "Orb of Fusing"), new(21, "ShGeneral", "Orb of immense power"),
        new(22, "ShRegal", "Regal Orb"), new(23, "ShVaal", "Vaal Orb"), new(24, "ShDivine", "Divine Orb"), new(25, "ShExalted", "Exalted Orb"), new(26, "ShMirror", "Mirror of Kalandra"),
    ];

    /// <summary>A sound the game has under this number or word.</summary>
    public static bool IsGameSound(string word) => int.TryParse(word, out var n) ? n is >= 1 and <= Sounds : Voices.Any(v => v.Word == word);
    /// <summary>What a sound by number is called: "sound 6", "voice "Divine Orb"".</summary>
    public static string SoundName(int number) => Voices.FirstOrDefault(v => v.Number == number) is { } v ? $"voice \"{v.Says}\"" : $"sound {number}";

    /// <summary>The game's sound by number (17 and up: a voice), or a sound file in the filter folder; null: none. Volume 0 to 300, the game's range.</summary>
    public static Dictionary<string, string?> Sound(int? number, string? file, int volume)
    {
        var set = SoundWords.ToDictionary(w => w, _ => (string?)null);
        volume = Math.Clamp(volume, 0, 300);
        if (file != null) set["CustomAlertSound"] = $"\"{file}\" {volume}";
        else if (number is { } n) set["PlayAlertSound"] = $"{Voices.FirstOrDefault(v => v.Number == n)?.Word ?? Math.Clamp(n, 1, Sounds).ToString(CultureInfo.InvariantCulture)} {volume}";
        return set;
    }

    /// <summary>A sound line read back: the game's number or his file, and the volume.</summary>
    public static (int? Number, string? File, int Volume) ReadSound(string? sound)
    {
        if (string.IsNullOrWhiteSpace(sound)) return (null, null, 300);
        if (sound.StartsWith('"') && sound.IndexOf('"', 1) is > 0 and var end)
            return (null, sound[1..end], int.TryParse(sound[(end + 1)..].Trim(), out var v) ? v : 300);
        var p = sound.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return (int.TryParse(p[0], out var n) ? n : Voices.FirstOrDefault(x => x.Word == p[0])?.Number, null, p.Length > 1 && int.TryParse(p[1], out var w) ? w : 100);
    }

    /// <summary>"255 0 0 255" as red, green, blue and how solid; null when there is none.</summary>
    public static (byte R, byte G, byte B, byte A)? ReadColour(string? s)
    {
        var p = s?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p is not { Length: >= 3 } || !p.Take(4).All(x => byte.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))) return null;
        return (byte.Parse(p[0]), byte.Parse(p[1]), byte.Parse(p[2]), p.Length > 3 ? byte.Parse(p[3]) : (byte)255);
    }

    public static string Colour(byte r, byte g, byte b, byte a = 255) => $"{r} {g} {b} {a}";
}
