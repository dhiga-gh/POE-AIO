using System.IO;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// Claude's check runs only (TestMode): POE2PT_TREE_ROUND=59 with POE2PT_TREE_CHECK=&lt;folder&gt;, POE2PT_TREE_BUILDS (a check folder, never his BuildPlanner),
/// POE2PT_POB_BUILDS (a check folder of Path of Building builds) and POE2PT_IMPORT_CODE=&lt;a file holding a code&gt; walks round 59: weapon set 3 on the mouse, the
/// weapon sets highlighted and where their points are, and the importer from its window to the files it writes.
/// </summary>
public partial class CompendiumView
{
    async Task RunTreeCheck59Async(string folder)
    {
        string Env(string name, string other) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : other;
        await TreeStep("buildList");
        await TreeStep("level", new { level = 92 });
        await TreeStep("wsp", new { value = 24 });
        // 1. a .build with two sets: the sets' buttons, one lit, the list of where its points are, a row hovered and clicked
        await TreeStep("buildLoad", new { file = Env("POE2PT_TREE_BUILD_FILE", "Duelist_Bleed.build") });
        await TreeStep("points");
        await TreeStep("branches");
        await TreeStep("setButton", new { set = 1 });
        await TreePicture(folder, "t59_1_set1_lit");
        await TreeStep("place", new { row = 0, hover = true });
        await TreePicture(folder, "t59_2_place_hover");
        await TreeStep("place", new { row = 0, click = true });
        await TreeStep("trayLeave");
        await TreePicture(folder, "t59_3_place_near");
        await TreeStep("setButton", new { set = 0 });
        await TreePicture(folder, "t59_4_all_sets");
        await TreeStep("setButton", new { set = 0 });
        await TreeStep("tray", new { open = false });
        // 2. the third set by hand: Shift + click takes nothing before Manifold Master, then a path on set 3; a Weapon Mastery for it
        await TreeStep("class", new { cls = "Duelist", asc = "Duelist1" });
        await TreeStep("reset");
        var far = await TreeStep("nearestFree", new { kind = "notable", ws = 1 });
        await TreeStep("focusBetween", new { id = (string?)far?["id"] });
        await TreeStep("mouse", new { id = (string?)far?["id"], shift = true });
        var master = await TreeStep("byName", new { name = "Manifold Master", asc = "Duelist1" });
        await TreeStep("focusAsc");
        await TreeStep("mouse", new { id = (string?)master?["id"] });
        await TreeStep("points");
        await TreeStep("focusBetween", new { id = (string?)far?["id"] });
        await TreeStep("mouse", new { id = (string?)far?["id"], shift = true });
        var ruin = await TreeStep("byName", new { name = "Weapon Mastery: Ruin", asc = "Duelist1" });
        await TreeStep("focusAsc");
        await TreeStep("mouse", new { id = (string?)ruin?["id"], shift = true });
        await TreeStep("hover", new { id = (string?)ruin?["id"] });
        await TreeStep("tipText");
        await TreePicture(folder, "t59_5_mastery");
        await TreeStep("unhover");
        await TreeStep("points");
        await TreeStep("setButton", new { set = 3 });
        await TreePicture(folder, "t59_6_set3_lit");
        await TreeStep("setButton", new { set = 3 });
        await TreeStep("buildSave", new { name = "Check third set" });
        await TreeStep("reset");
        await TreeStep("buildLoad", new { file = "Check_third_set.build" });
        await TreeStep("points");
        await TreeStep("tray", new { open = false });
        // 3. the importer: a code, its cards, one tree shown with a set lit, two written, the question before writing over
        var code = Env("POE2PT_IMPORT_CODE", "");
        await TreeStep("import", new { open = true });
        await TreePicture(folder, "t59_7_import_empty");
        if (File.Exists(code))
        {
            await TreeStep("import", new { text = await File.ReadAllTextAsync(code), name = "" });
            await TreePicture(folder, "t59_8_import_read");
            await TreeStep("import", new { details = true });
            await TreePicture(folder, "t59_9_import_details");
            await TreeStep("import", new { light = 3, row = 1 });
            await TreeStep("points");
            await TreePicture(folder, "t59_10_import_shown");
            await TreeStep("import", new { open = true, name = "Check import" });
            await TreeStep("import", new { go = true });
            await TreePicture(folder, "t59_11_import_written");
            await TreeStep("import", new { go = true });
            await TreePicture(folder, "t59_12_import_asks");
            await TreeStep("import", new { go = true });
        }
        if (Environment.GetEnvironmentVariable("POE2PT_IMPORT_SAVED") is { Length: > 0 } saved)
        {
            await TreeStep("import", new { file = saved });
            await TreePicture(folder, "t59_13_import_saved");
        }
        await TreeStep("import", new { text = "https://www.example.com/some/guide", name = "" });
        await TreeStep("import", new { text = "not a code at all", name = "" });
        await TreePicture(folder, "t59_14_import_refused");
        await TreeStep("import", new { close = true });
        await TreeStep("buildList");
        Log.Info("Tree check: done");
    }
}
