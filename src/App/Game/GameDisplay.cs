using System.IO;

namespace PoE2PriceTool.App.Game;

/// <summary>
/// The game's display mode, from its own settings file (Documents\My Games\Path of Exile 2\poe2_production_Config.ini, [DISPLAY]): nothing can be drawn
/// over the game while it runs in exclusive fullscreen (research 12-06: Exile UI reads the same file and refuses exclusive fullscreen), so campaign
/// mode and the Alt overlay say so when they are switched on. Read only; the file is never changed.
/// </summary>
public static class GameDisplay
{
    /// <summary>The game's settings file (in the Documents folder Windows reports, which follows a Documents folder moved to OneDrive).</summary>
    public static string ConfigFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2", "poe2_production_Config.ini");

    /// <summary>
    /// True when the game is set to exclusive fullscreen (fullscreen=true and borderless_windowed_fullscreen=false), false when it is windowed or
    /// windowed fullscreen, null when the file or the keys are not there (then nothing is said).
    /// CLAUDE-CHOICE(fullscreen-keys): exclusive = [DISPLAY] fullscreen=true with borderless_windowed_fullscreen not true | IMPLIES: the setting the game
    /// had when it last wrote the file - a change made in the game shows once the game saves it.
    /// </summary>
    public static bool? ExclusiveFullscreen()
    {
        try
        {
            var file = ConfigFile;
            if (!File.Exists(file)) return null;
            bool? fullscreen = null, borderless = null;
            var inDisplay = false;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var t = line.Trim();
                if (t.StartsWith('['))
                {
                    inDisplay = t.Equals("[DISPLAY]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inDisplay) continue;
                var eq = t.IndexOf('=');
                if (eq <= 0) continue;
                var key = t[..eq].Trim();
                var value = t[(eq + 1)..].Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                if (key.Equals("fullscreen", StringComparison.OrdinalIgnoreCase)) fullscreen = value;
                else if (key.Equals("borderless_windowed_fullscreen", StringComparison.OrdinalIgnoreCase)) borderless = value;
            }
            if (fullscreen is null) return null;
            return fullscreen == true && borderless != true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// When to say that the game is set to exclusive fullscreen: looked at again for each game process (Dillon 12-07 02:00 UTC: "i did have the app open
/// before is this maybe an issue of poe2 needing to be open first? and if so can we fix that so it doesnt matter"), said once per game process - so a
/// game started after the app, set to exclusive fullscreen, is said when it is first seen, not only at the switch-on.
/// CLAUDE-CHOICE(fullscreen-said-per-game): said at most once per game process (process 0: before any game was seen), and looked at again for one not
/// yet said | IMPLIES: a game started (or started again) after the app that is in exclusive fullscreen is said once when it is first seen; switching the
/// overlay off and on again while the same game runs does not repeat it.
/// THREADS: safe from any thread.
/// </summary>
internal sealed class FullscreenNotice
{
    readonly object _gate = new();
    readonly HashSet<uint> _said = [];

    /// <summary>The game's process now (0: none found). Reads the setting (<paramref name="exclusive"/>) unless this process was already said; true when
    /// to say it now.</summary>
    public bool Say(uint pid, Func<bool?> exclusive)
    {
        lock (_gate)
            if (_said.Contains(pid)) return false;
        if (exclusive() != true) return false;
        lock (_gate) return _said.Add(pid);
    }
}
