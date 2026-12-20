namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// Claude's check runs only (TestMode): POE2PT_TREE_ROUND=39 with POE2PT_TREE_CHECK=&lt;folder&gt; and POE2PT_TREE_BUILDS / POE2PT_TREE_BUILD_FILE (a check
/// folder, never his BuildPlanner) loads a .build with weapon set nodes and pictures the Summary tray's two tabs (tree-tray-set-tabs, Dillon 12-13: "can I
/// get tabs here for the different weapon sets because the numbers are wrong because its filtering oout weapon set info").
/// </summary>
public partial class CompendiumView
{
    async Task RunTreeCheck39Async(string folder)
    {
        await TreeStep("buildList");
        var file = Environment.GetEnvironmentVariable("POE2PT_TREE_BUILD_FILE") ?? "Duelist_Bleed.build";
        await TreeStep("buildLoad", new { file });
        await TreeStep("fit");
        await TreeStep("tray", new { open = true });
        await Task.Delay(500);
        await TreeStep("trayTab", new { tab = 1 });
        await TreeStep("trayText");
        await TreePicture(folder, "t39_1_set1");
        await TreeStep("trayTab", new { tab = 2 });
        await TreeStep("trayText");
        await TreePicture(folder, "t39_2_set2");
        await TreeStep("trayTab", new { tab = 1 });
        await TreeStep("trayHead", new { key = "allDamage", hover = true });
        await TreePicture(folder, "t39_3_set1_hover");
        await TreeStep("trayLeave");
        Log.Info("Tree check: done");
    }
}
