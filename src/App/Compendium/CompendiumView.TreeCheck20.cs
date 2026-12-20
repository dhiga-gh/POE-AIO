using System.IO;
using System.Text.Json.Nodes;
using PoE2PriceTool.App.SkillTree;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// Claude's check runs only (TestMode): POE2PT_TREE_ROUND=20 with POE2PT_TREE_CHECK=&lt;folder&gt; walks round 20 instead of the whole tree check - the
/// class and points from a sample log (POE2PT_TREE_LOG), a hand pick holding, Sanguimancy free, weapon sets by the mouse with the legend and the
/// tray, Ctrl+Z / Ctrl+Y, a .build loaded from the check's own build folder (POE2PT_TREE_BUILDS - never his BuildPlanner) and saved again,
/// compared byte for byte with the copy it came from (POE2PT_TREE_BUILD_ORIGINAL). The file's author is never logged.
/// </summary>
public partial class CompendiumView
{
    async Task RunTreeCheck20Async(string folder)
    {
        // T107 + T109: the sample log's last level-up line names the class; its rewards are the points.
        await TreeStep("pickerState");
        await TreeStep("points");
        await TreeStep("zoomStart", new { scale = 0.3 });
        await TreePicture(folder, "tree_20_class_and_points_from_log");

        // T107: his own pick holds until the log's bracket changes; a name the tree does not show changes nothing.
        await TreeStep("handPick", new { cls = "Witch" });
        await TreeStep("character", new { cls = "Deadeye" });
        await TreeStep("character", new { cls = "Blood Mage" });
        await TreeStep("character", new { cls = "Marauder" });

        // T110: Sanguimancy costs no ascendancy point; Ctrl+Z takes it back.
        await TreeStep("reset");
        if (await TreeStep("byName", new { name = "Sanguimancy", asc = "Witch2" }) is { } sang && sang["id"] is JsonNode sid)
        {
            await TreeStep("click", new { id = (string?)sid });
            await TreeStep("counts");
            await TreeStep("key", new { key = "z", ctrl = true });
        }

        // T108: weapon sets by the mouse - middle click, Ctrl+Alt+click, Ctrl+click, Alt+middle click; a keystone refused; the same click again removes.
        await TreeStep("class", new { cls = "Witch", asc = "" });
        await TreeStep("reset");
        var taken = new List<string>();
        async Task<string?> Take(int ws, object how)
        {
            var near = await TreeStep("nearestFree", new { kind = "notable", ws, not = taken });
            if (near?["id"] is not JsonNode id) return null;
            taken.Add((string)id!);
            await TreeStep("mouse", Merge(how, (string)id!));
            return (string)id!;
        }
        static object Merge(object how, string id) => how switch
        {
            "middle" => new { id, button = 1 },
            "ctrlalt" => new { id, button = 0, ctrl = true, alt = true },
            "ctrl" => new { id, button = 0, ctrl = true },
            "altmiddle" => new { id, button = 1, alt = true },
            "altleft" => new { id, button = 0, alt = true }, // T114: Alt + left click is weapon set 2
            _ => new { id, button = 0 },
        };
        await Take(1, "middle");
        await Take(2, "ctrlalt");
        await Take(2, "altleft");
        await Take(1, "ctrl");
        var last = await Take(2, "altmiddle");
        await Take(0, "plain");
        if (await TreeStep("nearestFree", new { kind = "keystone", ws = 0 }) is { } key && key["id"] is JsonNode kid)
            await TreeStep("mouse", new { id = (string?)kid, button = 0, ctrl = true });
        await TreeStep("points");
        await TreeStep("zoomStart", new { scale = 0.2 });
        await TreeStep("unhover");
        await TreePicture(folder, "tree_21_weapon_sets_legend");
        await TreeStep("tray", new { open = true });
        await Task.Delay(500); // the tray's slide (0.25 s)
        await TreeStep("trayText");
        await TreePicture(folder, "tree_22_tray_weapon_sets");
        await TreeStep("tray", new { open = false });
        if (last is not null)
        {
            await TreeStep("mouse", new { id = last, button = 1, alt = true }); // the same click again: removed
            await TreeStep("key", new { key = "z", ctrl = true });               // back
            await TreeStep("key", new { key = "y", ctrl = true });               // removed again
            await TreeStep("key", new { key = "Z", ctrl = true, shift = true }); // nothing left to redo
            await TreeStep("key", new { key = "z", ctrl = true });
        }

        // T106: a .build from the check's folder, loaded; Ctrl+Z / Ctrl+Y over the load; saved again over itself (asked first) and compared byte for
        // byte; a new name saved, then saved again and the question cancelled.
        await TreeStep("buildList");
        var file = Environment.GetEnvironmentVariable("POE2PT_TREE_BUILD_FILE");
        if (file is { Length: > 0 })
        {
            var loaded = await TreeStep("buildLoad", new { file });
            await TreeStep("fit");
            await TreePicture(folder, "tree_23_build_loaded");
            await TreeStep("zoomStart", new { scale = 0.16 });
            await TreeStep("tray", new { open = true });
            await Task.Delay(500);
            await TreeStep("trayText", new { end = true });
            await TreePicture(folder, "tree_24_build_tray_skills");
            await TreeStep("tray", new { open = false });
            await TreeStep("key", new { key = "z", ctrl = true });
            await TreeStep("key", new { key = "y", ctrl = true });
            var name = (string?)loaded?["name"];
            var first = await TreeStep("buildSave", new { name });
            if ((bool?)first?["exists"] == true)
            {
                await TreePicture(folder, "tree_25_overwrite_question");
                await TreeStep("confirm", new { overwrite = true });
            }
            var path = Path.Combine(BuildFolder, file);
            if (Environment.GetEnvironmentVariable("POE2PT_TREE_BUILD_ORIGINAL") is { Length: > 0 } original && File.Exists(original) && File.Exists(path))
            {
                // T115: a file loaded in the older "Build" layout is saved in GGG's layout (no wrapper), so the check is now that everything in its
                // Build object came back the same, field for field and in order, with nothing at the top but GGG's fields.
                var savedNode = TreeBuildFiles.Read(path) as JsonObject;
                var origNode = TreeBuildFiles.Read(original) as JsonObject;
                var origBuild = origNode?["Build"] as JsonObject ?? origNode;
                Log.Info($"Tree check: {file} saved again over itself - no \"Build\" wrapper: {savedNode is not null && savedNode["Build"] is null}, " +
                         $"name at the top: {(string?)savedNode?["name"] is { Length: > 0 }}, its Build object field for field the loaded one's: " +
                         $"{savedNode is not null && origBuild is not null && savedNode.ToJsonString() == origBuild.ToJsonString()} ({new FileInfo(path).Length:N0} bytes)");
            }

            await TreeStep("buildSave", new { name = "Check new build" });
            var made = Path.Combine(BuildFolder, "Check_new_build.build");
            if (File.Exists(made) && TreeBuildFiles.Read(made) is JsonObject inner) // T115: GGG's layout, the Build object at the top
                Log.Info($"Tree check: Check_new_build.build - top keys {string.Join(",", inner.Select(p => p.Key))}, " +
                         $"name \"{(string?)inner["name"]}\", ascendancy {(string?)inner["ascendancy"]}, {(inner["passives"] as JsonArray)?.Count} passives " +
                         $"({(inner["passives"] as JsonArray)?.Count(p => p is JsonObject)} on weapon sets), skills kept: {(inner["skills"] as JsonArray)?.Count}, " +
                         $"author the loaded file's: {(string?)inner["author"] == ReadAuthor(path)}");
            var stamp = File.Exists(made) ? File.GetLastWriteTimeUtc(made) : default;
            var again = await TreeStep("buildSave", new { name = "Check new build" });
            if ((bool?)again?["exists"] == true) await TreeStep("confirm", new { overwrite = false });
            Log.Info($"Tree check: Check_new_build.build untouched after Cancel: {File.Exists(made) && File.GetLastWriteTimeUtc(made) == stamp}");
        }
        Log.Info("Tree check: done");
    }

    /// <summary>The author field of a .build, for a comparison only - never logged.</summary>
    static string? ReadAuthor(string path) => (TreeBuildFiles.Read(path) is JsonObject o ? o["Build"] as JsonObject ?? o : null)?["author"] is JsonValue v ? (string?)v : null;
}
