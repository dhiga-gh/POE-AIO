using System.IO;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// Claude's check runs only (TestMode): POE2PT_TREE_ROUND=22 with POE2PT_TREE_CHECK=&lt;folder&gt; walks T116's tree half on a check copy holding two
/// trees (the 0.5 tree and a made-up newer one): the version picker, Show changes (the inking, the count, the legend), the hover's Changed / New
/// banner with a Changed node's older lines, each version keeping its own build, and the box off again. Never his data folder.
/// </summary>
public partial class CompendiumView
{
    async Task RunTreeCheck22Async(string folder)
    {
        var cls = Environment.GetEnvironmentVariable("POE2PT_TREE_CLASS") ?? "Witch";
        var asc = Environment.GetEnvironmentVariable("POE2PT_TREE_ASC") ?? "Witch1";
        var start = await TreeStep("versions");
        var newest = (string?)(start?["trees"] as JsonArray)?.FirstOrDefault();
        var older = (string?)(start?["trees"] as JsonArray)?.Skip(1).FirstOrDefault();
        await TreeStep("class", new { cls, asc });

        // Show changes on: the whole tree inked, the count beside the box, the legend's two colours.
        await TreeStep("showChanges", new { on = true });
        await TreeStep("fit");
        await TreeStep("unhover");
        await TreePicture(folder, "t116_1_changes_whole");

        // The hover's banner: a Changed node (with its lines in the older tree), then a New one.
        if (await TreeStep("changedNode", new { kind = "changed" }) is { } changed && changed["id"] is JsonNode cid)
        {
            await TreeStep("focusNode", new { id = (string?)cid, scale = 0.45 });
            await TreeStep("hover", new { id = (string?)cid });
            await TreeStep("tipText");
            await TreePicture(folder, "t116_2_hover_changed");
        }
        if (await TreeStep("changedNode", new { kind = "new" }) is { } fresh && fresh["id"] is JsonNode fid)
        {
            await TreeStep("focusNode", new { id = (string?)fid, scale = 0.45 });
            await TreeStep("hover", new { id = (string?)fid });
            await TreeStep("tipText");
            await TreePicture(folder, "t116_3_hover_new");
        }
        await TreeStep("unhover");

        // A build on the newest tree: two notables taken near the start.
        await TreeStep("reset");
        var taken = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var near = await TreeStep("nearestFree", new { kind = "notable", ws = 0, not = taken });
            if (near?["id"] is not JsonNode id) break;
            taken.Add((string)id!);
            await TreeStep("mouse", new { id = (string)id!, button = 0 });
        }
        await TreeStep("counts");
        var onNewest = await TreeStep("versions");

        // The older tree: its own build (none taken on it in this run), Show changes greyed (nothing older to compare with).
        if (older is not null)
        {
            await TreeStep("version", new { tag = older });
            await TreeStep("versions");
            await TreeStep("zoomStart", new { scale = 0.3 });
            await TreePicture(folder, "t116_4_tree_older");
        }

        // Back to the newest: the build taken above comes back, and the inking with it (the box is still ticked).
        if (newest is not null)
        {
            var back = await TreeStep("version", new { tag = newest });
            var before = onNewest?["alloc"]?.ToJsonString();
            var after = back?["alloc"]?.ToJsonString();
            Log.Info($"Tree check: the newest tree's build back after the switch, node for node: {before is not null && before == after} " +
                     $"({(onNewest?["alloc"] as JsonArray)?.Count} nodes before, {(back?["alloc"] as JsonArray)?.Count} after)");
            await TreeStep("zoomStart", new { scale = 0.3 });
            await TreePicture(folder, "t116_5_back_to_newest");
        }
        await TreeStep("versions");

        // The box off: no inking, no count, and the hover box as before (no banner).
        await TreeStep("showChanges", new { on = false });
        if (taken.Count > 0)
        {
            await TreeStep("hover", new { id = taken[0] });
            await TreeStep("tipText");
            await TreeStep("unhover");
        }
        Log.Info("Tree check: done");
    }
}
