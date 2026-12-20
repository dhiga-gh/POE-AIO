using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PoE2PriceTool;

/// <summary>
/// Where Path of Exile 2 is installed, so the app can read the item and currency pictures from the game's own files. Dillon 12-06 06:29 (to the UI
/// lead): "let's ideally use those images. Like you can pass over to the other agent that we're going to need to probably locate the game files just so
/// that we can load those images up"; 06:22: "That way we can just like point the tool at the game and then pull all the images we need" / "I'm planning
/// on giving this to one friend" - so it is found on any PC: the folder Settings names, else Steam (every library in libraryfolders.vdf), the Epic
/// launcher's manifests and the standalone client.
/// Kind: "bundles" (Steam and Epic: Bundles2\_.index.bin, read with LibBundle3) or "ggpk" (the standalone client: Content.ggpk, read with
/// LibBundledGGPK3). The app only reads; it never changes a game file.
/// </summary>
public sealed record GameInstall(string Folder, string Kind, string Source)
{
    public const string Bundles = "bundles", Ggpk = "ggpk";
    const string GameName = "Path of Exile 2";

    /// <summary>The game in this folder, or null when the folder holds neither Bundles2\_.index.bin nor Content.ggpk.</summary>
    public static GameInstall? At(string folder, string source)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try
        {
            var dir = Path.GetFullPath(folder.Trim().Trim('"'));
            if (File.Exists(Path.Combine(dir, "Bundles2", "_.index.bin"))) return new(dir, Bundles, source);
            if (File.Exists(Path.Combine(dir, "Content.ggpk"))) return new(dir, Ggpk, source);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// The game: the folder Settings names when it names one (null when that folder is not the game - his choice stands, nothing else is looked at),
    /// else the first one found. CLAUDE-CHOICE(game-search-order): Steam, then Epic, then the standalone client - Steam first, as his own install is
    /// Steam's (VERIFIED 12-06: C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2, Bundles2\_.index.bin).
    /// </summary>
    public static GameInstall? Find(string? setting)
    {
        if (!string.IsNullOrWhiteSpace(setting)) return At(setting, "Settings");
        return SteamFolders().Select(f => At(f, "Steam")).FirstOrDefault(g => g != null)
            ?? EpicFolders().Select(f => At(f, "Epic")).FirstOrDefault(g => g != null)
            ?? StandaloneFolders().Select(f => At(f, "the standalone client")).FirstOrDefault(g => g != null);
    }

    /// <summary>Steam's "Path of Exile 2" folder in each of its libraries: Steam's own folder (the registry, else Program Files), then every
    /// library libraryfolders.vdf lists.</summary>
    static List<string> SteamFolders()
    {
        var roots = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string user) roots.Add(user);
            if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) is string machine) roots.Add(machine);
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        var libraries = new List<string>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libraries.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            try
            {
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return libraries.Distinct(StringComparer.OrdinalIgnoreCase).Select(l => Path.Combine(l, "steamapps", "common", GameName)).ToList();
    }

    /// <summary>The install folder of every Epic launcher manifest whose game is Path of Exile 2.</summary>
    static List<string> EpicFolders()
    {
        var found = new List<string>();
        var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        try
        {
            if (!Directory.Exists(manifests)) return found;
            foreach (var file in Directory.GetFiles(manifests, "*.item"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var r = doc.RootElement;
                    if (r.TryGetProperty("DisplayName", out var name) && name.GetString() is { } n && n.Contains(GameName, StringComparison.OrdinalIgnoreCase)
                        && r.TryGetProperty("InstallLocation", out var at) && at.GetString() is { Length: > 0 } location)
                        found.Add(location);
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    }

    /// <summary>The standalone client's folder: its own registry key, the uninstall list's entry, then the installer's default folders.</summary>
    static List<string> StandaloneFolders()
    {
        var found = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\GrindingGearGames\Path of Exile 2", "InstallLocation", null) is string own) found.Add(own);
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                foreach (var key in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var list = hive.OpenSubKey(key);
                    if (list is null) continue;
                    foreach (var sub in list.GetSubKeyNames())
                    {
                        using var app = list.OpenSubKey(sub);
                        if (app?.GetValue("DisplayName") is string n && n.Equals(GameName, StringComparison.OrdinalIgnoreCase)
                            && app.GetValue("InstallLocation") is string { Length: > 0 } at)
                            found.Add(at);
                    }
                }
        }
        found.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Grinding Gear Games", GameName));
        found.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Grinding Gear Games", GameName));
        return found;
    }

    public override string ToString() => $"{Folder} ({Source}; {(Kind == Bundles ? @"Bundles2\_.index.bin" : "Content.ggpk")})";
}
