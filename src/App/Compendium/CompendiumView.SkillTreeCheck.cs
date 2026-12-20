using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// Claude's check runs only (TestMode): POE2PT_TREE_CHECK=&lt;folder&gt; opens the Skill tree sub-tab at once and, once the tree is drawn, walks it - the
/// whole tree, a class start with its icons, a hover, a path preview, an allocated path, the search, the ascendancy, the points turning amber -
/// saving a picture of the page for each (CoreWebView2.CapturePreviewAsync) and timing pan frames. POE2PT_FILTERBLADE_CHECK=1 opens the FilterBlade
/// sub-tab. The player's app never reads either.
/// CLAUDE-CHOICE(tree-check-hook): the steps are messages to the page, answered by the page only when the app's 'init' said testMode | IMPLIES: a
/// player's page ignores them.
/// </summary>
public partial class CompendiumView
{
    void ApplyWebCheckRequest()
    {
        if (!TestMode) return;
        if (Environment.GetEnvironmentVariable("POE2PT_TREE_CHECK") is { Length: > 0 }) TabTree.IsChecked = true;
        else if (Environment.GetEnvironmentVariable("POE2PT_FILTERBLADE_CHECK") == "1") TabFilterBlade.IsChecked = true;
        else if (Environment.GetEnvironmentVariable("POE2PT_CASTLES_CHECK") is { Length: > 0 }) TabCastles.IsChecked = true; // CompendiumView.Castles.cs
    }

    int _treeCheckId;
    bool _treeCheckRan;

    async Task<JsonNode?> TreeStep(string op, object? args = null)
    {
        var id = ++_treeCheckId;
        var wait = new TaskCompletionSource<JsonNode?>();
        _treeCheckWaits[id] = wait;
        PostTree(new { type = "check", id, op, args = args ?? new { } });
        var done = await Task.WhenAny(wait.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        if (done != wait.Task) { _treeCheckWaits.Remove(id); Log.Info($"Tree check: step {op} did not answer in 30 s"); return null; }
        var result = await wait.Task;
        Log.Info($"Tree check: {op} {JsonSerializer.Serialize(args ?? new { })} -> {result?.ToJsonString() ?? "done"}");
        return result;
    }

    async Task TreePicture(string folder, string name)
    {
        if (_treeWeb?.CoreWebView2 is not { } core) return;
        var path = Path.Combine(folder, name + ".png");
        try
        {
            using (var file = File.Create(path))
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
            Log.Info($"Tree check picture: {path} ({new FileInfo(path).Length:N0} bytes)");
        }
        catch (Exception ex)
        {
            Log.Error("Tree check", "the picture " + name + " was not taken", ex);
        }
    }

    async Task RunTreeCheckAsync()
    {
        if (!TestMode || _treeCheckRan || Environment.GetEnvironmentVariable("POE2PT_TREE_CHECK") is not { Length: > 0 } folder) return;
        _treeCheckRan = true;
        Directory.CreateDirectory(folder);
        var cls = Environment.GetEnvironmentVariable("POE2PT_TREE_CLASS") ?? "Witch";
        var asc = Environment.GetEnvironmentVariable("POE2PT_TREE_ASC") ?? "Witch1";
        try
        {
            if (Environment.GetEnvironmentVariable("POE2PT_TREE_ROUND") == "20") { await RunTreeCheck20Async(folder); return; } // CompendiumView.TreeCheck20.cs
            if (Environment.GetEnvironmentVariable("POE2PT_TREE_ROUND") == "22") { await RunTreeCheck22Async(folder); return; } // CompendiumView.TreeCheck22.cs (T116)
            if (Environment.GetEnvironmentVariable("POE2PT_TREE_ROUND") == "39") { await RunTreeCheck39Async(folder); return; } // CompendiumView.TreeCheck39.cs (set tabs)
            if (Environment.GetEnvironmentVariable("POE2PT_TREE_ROUND") == "59") { await RunTreeCheck59Async(folder); return; } // CompendiumView.TreeCheck59.cs (the third weapon set, the importer)
            await TreeStep("fit");
            await TreePicture(folder, "tree_1_whole");
            await TreeStep("timePan", new { frames = 120 });

            await TreeStep("class", new { cls, asc });
            await TreeStep("counts"); // what the build kept in skill-tree.json restored (with POE2PT_TREE_SAVE on an earlier run)
            await TreeStep("zoomStart", new { scale = 0.42 });
            await TreePicture(folder, "tree_2_class_start");
            await TreeStep("wheel", new { deltaY = -400 });
            await TreeStep("wheel", new { deltaY = 400 });
            await TreeStep("drag");
            await TreeStep("zoomStart", new { scale = 0.42 });
            await TreeStep("timePan", new { frames = 120 });

            // A hover on a notable near the start (its lines and its cost), then the path preview to the nearest keystone.
            var notable = await TreeStep("nearest", new { kind = "notable" });
            if (notable?["id"] is JsonNode nid)
            {
                await TreeStep("focusNode", new { id = (string?)nid, scale = 0.45 });
                await TreeStep("hover", new { id = (string?)nid });
                await TreePicture(folder, "tree_3_hover");
            }
            var keystone = await TreeStep("nearest", new { kind = "keystone" });
            if (keystone?["id"] is JsonNode kid)
            {
                await TreeStep("focusBetween", new { id = (string?)kid });
                await TreeStep("hover", new { id = (string?)kid });
                await TreePicture(folder, "tree_4_path_preview");
                await TreeStep("click", new { id = (string?)kid });
                await TreeStep("unhover");
                await TreePicture(folder, "tree_5_allocated");
                await TreeStep("counts");
                // A node in the middle of the path hovered: what removing it takes shows red.
                var middle = await TreeStep("middleOfPath", new { id = (string?)kid });
                if (middle?["id"] is JsonNode mid)
                {
                    await TreeStep("hover", new { id = (string?)mid });
                    await TreePicture(folder, "tree_6_remove_preview");
                    await TreeStep("unhover");
                }
            }

            await TreeStep("fit");
            await TreeStep("search", new { text = Environment.GetEnvironmentVariable("POE2PT_TREE_SEARCH") ?? "lightning damage" });
            await TreePicture(folder, "tree_7_search");
            await TreeStep("search", new { text = "" });

            var far = await TreeStep("farAscNotable");
            if (far?["id"] is JsonNode aid)
            {
                await TreeStep("click", new { id = (string?)aid });
                await TreeStep("focusAsc");
                await TreeStep("hover", new { id = (string?)aid });
                await TreePicture(folder, "tree_8_ascendancy");
                await TreeStep("unhover");
            }

            // The points against the level: amber when more are spent than the level gives.
            await TreeStep("level", new { level = 5 });
            await TreeStep("zoomStart", new { scale = 0.3 });
            await TreePicture(folder, "tree_9_points_over");
            await TreeStep("counts");
            await TreeStep("level", new { level = _treeLevel });
            await TreeStep("counts");

            // Round 19: the ascendancy in the middle on its art (T103/T100), Ranger's unnamed one gone (T101/T102), the whole tree, the tray (T98).
            await TreeStep("class", new { cls = "Ranger", asc = "Ranger1" });
            await TreeStep("focusAsc");
            await TreePicture(folder, "tree_10_ranger_deadeye");
            await TreeStep("class", new { cls = "Ranger", asc = "Ranger3" });
            await TreeStep("focusAsc");
            await TreePicture(folder, "tree_11_ranger_pathfinder");
            await TreeStep("fit");
            await TreePicture(folder, "tree_12_whole_pathfinder");
            await TreeStep("class", new { cls = "Ranger", asc = "" });
            await TreeStep("fit");
            await TreePicture(folder, "tree_13_whole_no_ascendancy");
            await TreeStep("class", new { cls = "Ranger", asc = "Ranger3" });
            await TreeStep("build", new { notables = 4 });
            await TreeStep("zoomStart", new { scale = 0.12 });
            await TreeStep("tray", new { open = true });
            await TreePicture(folder, "tree_14_tray_open");
            // T120: a headline opened and hovered - its lines in the hover box beside the tray, its nodes ringed on the tree (far out, then near).
            await TreeStep("trayHead", new { key = "allDamage", open = true, hover = true });
            await TreePicture(folder, "tree_14b_tray_headline_hover");
            await TreeStep("trayLeave");
            await TreeStep("focusAsc");
            await TreePicture(folder, "tree_15_tray_with_ascendancy");
            await TreeStep("trayHead", new { key = "allDamage", hover = true });
            await TreePicture(folder, "tree_15b_tray_headline_hover_near");
            await TreeStep("trayLeave");
            await TreeStep("traySection", new { name = "Other lines" });
            await TreePicture(folder, "tree_15c_tray_other_lines_closed");
            await TreeStep("traySection", new { name = "Other lines" });
            // T120: a node with a conditional line taken, its headline hovered - the conditional half in the hover box, its node ringed dashed.
            var cond = await TreeStep("takeConditional");
            if (cond?["id"] is JsonNode cid)
            {
                await TreeStep("focusBetween", new { id = (string?)cid });
                await TreeStep("trayHead", new { key = (string?)cond["key"], open = true, hover = true });
                await TreePicture(folder, "tree_15d_tray_conditional_hover");
                await TreeStep("trayLeave");
            }
            await TreeStep("tray", new { open = false });
            await TreePicture(folder, "tree_16_tray_folded");
            Log.Info("Tree check: done");
        }
        catch (Exception ex)
        {
            Log.Error("Tree check", "the check stopped part-way", ex);
        }
    }
}
