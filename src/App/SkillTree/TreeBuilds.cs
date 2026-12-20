using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.App.SkillTree;

/// <summary>
/// The builds planned on the Skill tree sub-tab, kept in config\skill-tree.json: the allocated nodes per class + ascendancy ("Witch|Witch1"), the
/// class and ascendancy last shown and the Weapon set points box (T109; the round 18 "questPoints" key is left as it was and no longer read).
/// A node on a weapon set (T108) is kept as .build files keep it: { "id": "4739", "weapon_set": 1 }. His own file: the friend's package script takes only the four shared lists from
/// config, so this one never goes in it. Written by the app's window only; never by a check run unless POE2PT_TREE_SAVE=1 (a check of the save).
/// <code>{ "builds": { "Witch|Witch1": ["4739", { "id": "1755", "weapon_set": 2 }, ...] }, "last": { "cls": "Witch", "asc": "Witch1" }, "weaponSetPoints": 0 }</code>
/// </summary>
public static class TreeBuilds
{
    public const string FileName = "skill-tree.json";

    /// <summary>The file's contents as the page reads them (an empty set when there is no file or it cannot be read - said in the log).</summary>
    public static JsonObject Load()
    {
        var path = Paths.Config(FileName);
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject read)
            {
                if (read["builds"] is not JsonObject) read["builds"] = new JsonObject();
                return read;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"Skill tree: {FileName} was not read ({ex.Message}) - the builds start empty and the file is kept as it is until a build is changed.");
        }
        return new JsonObject { ["builds"] = new JsonObject(), ["weaponSetPoints"] = 0 };
    }

    /// <summary>One build changed: its nodes under its key, the last picked and the Weapon set points box (null: as it was).</summary>
    public static void Apply(JsonObject file, string key, JsonArray nodes, JsonNode? last, int? weaponSetPoints)
    {
        var builds = file["builds"] as JsonObject ?? new JsonObject();
        file["builds"] = builds;
        builds[key] = nodes;
        file["last"] = last?.DeepClone();
        if (weaponSetPoints is { } points) file["weaponSetPoints"] = points;
    }

    public static void Save(JsonObject file)
    {
        var path = Paths.Config(FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}
