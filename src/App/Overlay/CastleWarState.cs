using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using PoE2PriceTool.CastleWar;
using PoE2PriceTool.Config;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The castle war's one list and his choices, shared by the Compendium's Castle war page and the arrows over the Atlas (Dillon 12-20 00:59 UTC: "let's just
/// start on the overlay in the map page"). Everything here is used on the window's thread; <see cref="Changed"/> is raised there.
/// </summary>
public static class CastleWarState
{
    /// <summary>The last list read, or the app's copy of it until GGG's is read; null when there is neither.</summary>
    public static CastleMap? Map { get; private set; }

    /// <summary>His castle, his heading, names and switches (config/castle-war.json).</summary>
    public static CastleWarConfig Config { get; } = CastleWarConfig.Load();

    /// <summary>Why the last read failed, null when it worked (or none was made).</summary>
    public static string? Error { get; private set; }

    public static bool Reading => _reading is { IsCompleted: false };

    /// <summary>The list or a choice changed (or a read started): what shows them draws again.</summary>
    public static event Action? Changed;

    static Task? _reading;

    /// <summary>Reads GGG's list unless the one held is fresh (<see cref="CastleWarList.Fresh"/>); one read at a time. fixture: Claude's check runs only.</summary>
    public static Task RefreshAsync(bool force, string? fixture)
    {
        if (Map is null)
        {
            Map = CastleWarList.LoadCopy();
            if (Map is not null) Changed?.Invoke();
        }
        if (_reading is { IsCompleted: false }) return _reading;
        if (!force && Map is { FromCache: false } held && DateTimeOffset.UtcNow - held.ReadAt < CastleWarList.Fresh) return Task.CompletedTask;
        return _reading = ReadAsync(fixture);
    }

    static async Task ReadAsync(string? fixture)
    {
        Changed?.Invoke(); // "reading"
        string? account = null;
        try { account = ConfigStore.Load<Settings>("settings.json").AccountName; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { /* no account: no castle is marked his */ }
        try
        {
            Map = await Task.Run(() => CastleWarList.ReadAsync(account, fixture, CancellationToken.None));
            Error = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            Log.Warn($"Castle war: GGG's list was not read ({ex.Message}).");
        }
        Changed?.Invoke();
    }

    /// <summary>Keeps his choices (castle-war.json) and tells what shows them.</summary>
    public static void Save()
    {
        Config.Save();
        Changed?.Invoke();
    }

    /// <summary>The same as <see cref="Save"/> without writing the file (Claude's check runs: the choices last until the app closes).</summary>
    public static void ChangedOnly() => Changed?.Invoke();
}

/// <summary>
/// How a castle is drawn, on the page and over the Atlas: its faction's colour, its size by its commanders.
/// CLAUDE-CHOICE(castle-faction-colours): Ezomyte blue #4F8FE0, Maraketh gold #C2962E, Karui red #D0524A, others grey - the factions' colours as the fan maps and
/// GGG's art use them, the gold darkened until the three pass the colour-blind check (dataviz validate_palette, dark, 12-20) | IMPLIES: every castle also
/// carries its faction's name in its card and tooltip, so the colour is never the only sign.
/// CLAUDE-CHOICE(castle-size-by-commanders): a castle's circle grows with the log of its commanders (5 dots at none, 9 at 28, 14 at 1,000, 17 at 13,000) |
/// IMPLIES: 13,000 does not look 450 times 28; the number itself is under each castle.
/// </summary>
public static class CastleLook
{
    public static Color ColorOf(string faction) => faction switch
    {
        "Ezomyte" => Color.FromRgb(0x4F, 0x8F, 0xE0),
        "Maraketh" => Color.FromRgb(0xC2, 0x96, 0x2E),
        "Karui" => Color.FromRgb(0xD0, 0x52, 0x4A),
        _ => Color.FromRgb(0x8A, 0x8F, 0x98),
    };

    static readonly Dictionary<string, Brush> Brushes = [];

    public static Brush BrushOf(string faction)
    {
        if (Brushes.TryGetValue(faction, out var b)) return b;
        var made = new SolidColorBrush(ColorOf(faction));
        made.Freeze();
        return Brushes[faction] = made;
    }

    public static Brush Faded(string faction, byte alpha)
    {
        var c = ColorOf(faction);
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static double Radius(int commanders) => 5 + 3 * Math.Log10(1 + Math.Max(0, commanders));

    /// <summary>"100%" - GGG's relative_strength as a share (HYPOTHESIS: how whole the castle is).</summary>
    public static string Intact(double strength) => Math.Round(Math.Clamp(strength, 0, 1) * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    public static string Count(int n) => n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Under attack" from GGG's "UnderAttack".</summary>
    public static string FlagText(string flag) =>
        System.Text.RegularExpressions.Regex.Replace(flag, "(?<=[a-z])(?=[A-Z])", " ") is var s && s.Length > 1 ? s[0] + s[1..].ToLowerInvariant() : s;

    public const string IntactTip =
        "GGG's \"relative strength\" of the castle, from 0 to 1. It reads 1 on most castles whatever their commanders (on 12-20, castle 18 with 13,056 " +
        "commanders and castle 2 with 28 both read 1), so it is not how big the castle is - the commanders are. HYPOTHESIS: how whole the castle is.";
}
