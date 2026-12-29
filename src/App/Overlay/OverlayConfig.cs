using System.IO;
using System.Text.Json;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// config/overlay.json: whether the Alt overlay is on - Settings' "Alt overlay over the game" box writes it, and the app starts the overlay at launch when
/// it is on. Dillon 12-06 09:30: "this UI would pop up when you press Alt. On the item."
/// CLAUDE-CHOICE(overlay-default-on): on when the file is not there or cannot be read - he asked for the overlay | IMPLIES: a first start (or a copy
/// with no overlay.json) listens for Alt over the game at once; Settings switches it off.
/// </summary>
public sealed class OverlayConfig
{
    public const string FileName = "overlay.json";

    /// <summary>On: Alt held alone over the game copies the item under the pointer once (Ctrl+Alt+C) and the panel shows beside it. Off: no key hook,
    /// nothing sent to the game.</summary>
    public bool On { get; set; } = true;

    /// <summary>On: while his Waystones tab is open in the game, the button beside its page numbers is there (round 61, MainWindow.WaystoneOverlay.cs). Off:
    /// the screen is not looked at.
    /// CLAUDE-CHOICE(waystone-overlay-default-on): on when the file does not say - he asked for it | IMPLIES: it is there from the first start on.</summary>
    public bool Waystones { get; set; } = true;

    /// <summary>On: on the Atlas the Logbook rumours panel reads the Uncharted Waters rumours and grades them (round 118, MainWindow.LogbookOverlay.cs). Off: the
    /// screen is not read for it.
    /// CLAUDE-CHOICE(logbook-overlay-default-on): on when the file does not say - he asked for it | IMPLIES: from the first start with round 118 the screen
    /// is read when the pointer rests over the game (the row of tabs only, off the Atlas); Settings switches it off.</summary>
    public bool Logbooks { get; set; } = true;

    /// <summary>On: over the game's Well of Souls window, each revealed option's tier and range is shown beside it (MainWindow.WellOverlay.cs; Dillon 12-29
    /// ~05:45 UTC: "I would love to get like a feature as well to do an overlay for what tier desecrations are"). Off: the screen is not read for it.
    /// CLAUDE-CHOICE(well-overlay-default-on): on when the file does not say - he asked for it | IMPLIES: from the first start with it the screen is read
    /// (the whole picture at 0.75) when the pointer rests over the game; Settings switches it off.</summary>
    public bool Wells { get; set; } = true;

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    /// <summary>The lines written above the JSON every time the app saves the file (other comments are not kept).</summary>
    public const string Header =
        "// What the app shows over the game. The Alt overlay: on or off. Settings' \"Alt overlay over the game\" box writes this file; the app starts the overlay at launch when it is on.\n" +
        "// Dillon 12-06 09:30: \"this UI would pop up when you press Alt. On the item.\"\n" +
        "//   on   true: Alt held alone over Path of Exile 2 copies the item under the pointer once (the game's Ctrl+Alt+C) and the panel shows each line's tier\n" +
        "//        against the best its item level allows, and a low / mid / high roll mark, until Alt is let go;\n" +
        "//        false: no key hook, nothing is sent to the game.\n" +
        "//   waystones   true: while the Waystones tab is open in the game, a button beside its page numbers highlights the Waystones worth picking out\n" +
        "//        (Dillon 12-17 02:00 UTC: \"Put a button on the actual Waystone tab\"; Settings' \"Waystone button over the game\"); false: no button.\n" +
        "//   logbooks   true: on the Atlas, the Uncharted Waters rumours (with a Logbook in the inventory) are read from the screen and graded in a panel\n" +
        "//        (Dillon 12-27 22:41 UTC: \"Can we build an overlay that tells you what the bonuses are from said thing\"; Settings' \"Logbook rumours over the Atlas\");\n" +
        "//        false: the screen is not read for it.\n" +
        "//   wells   true: over the Well of Souls window, each revealed desecrated option's tier and range is shown beside it, read from the screen\n" +
        "//        (Dillon 12-29: \"I would love to get like a feature as well to do an overlay for what tier desecrations are\");\n" +
        "//        Settings' \"Desecration tiers over the Well of Souls\"; false: the screen is not read for it.\n";

    /// <summary>The saved switch; on when the file is not there, on with a warning when it has a mistake.</summary>
    public static OverlayConfig Load()
    {
        var path = Paths.Config(FileName);
        try
        {
            if (!File.Exists(path)) return new OverlayConfig();
            return JsonSerializer.Deserialize<OverlayConfig>(File.ReadAllText(path), Options) ?? new OverlayConfig();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{FileName} was not read ({ex.Message}); the Alt overlay starts on.");
            return new OverlayConfig();
        }
    }

    /// <summary>Writes the file whole (its header comment, then the JSON). Throws IOException / UnauthorizedAccessException when it cannot.</summary>
    public void Save()
    {
        var path = Paths.Config(FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, Header + JsonSerializer.Serialize(this, Options) + "\n");
        File.Move(temp, path, overwrite: true);
    }
}
