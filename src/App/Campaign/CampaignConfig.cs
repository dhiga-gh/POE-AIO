using System.IO;
using System.Text.Json;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// config/campaign.json: whether campaign mode is on - the "Campaign mode" switch in the app's top bar writes it, and the app starts campaign mode at
/// launch when it was left on. Dillon 12-06 09:30: "Like the thought would be you turn on campaign mode and it would start doing it. So it need to be a
/// toggleable thing in the game."
/// </summary>
public sealed class CampaignConfig
{
    public const string FileName = "campaign.json";

    /// <summary>On: the game's log is read and the panel shows over the game (F3 shows or folds it). Off: nothing shows, the log reader and the key hook
    /// stop.</summary>
    public bool On { get; set; }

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
        "// Campaign mode: on or off. The \"Campaign mode\" switch in the app's top bar writes this file; the app starts campaign mode at launch when it is on.\n" +
        "// Dillon 12-06 09:30: \"Like the thought would be you turn on campaign mode and it would start doing it. So it need to be a toggleable thing in the game.\"\n" +
        "//   on   true: the game's log is read, and the panel shows over the game while it is in front (F3 shows or folds it);\n" +
        "//        false: nothing shows, and the log reader and the key hook stop.\n";

    /// <summary>The saved switch; off when the file is not there or has a mistake (the mistake is logged).</summary>
    public static CampaignConfig Load()
    {
        var path = Paths.Config(FileName);
        try
        {
            if (!File.Exists(path)) return new CampaignConfig();
            return JsonSerializer.Deserialize<CampaignConfig>(File.ReadAllText(path), Options) ?? new CampaignConfig();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{FileName} was not read ({ex.Message}); campaign mode starts off.");
            return new CampaignConfig();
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
