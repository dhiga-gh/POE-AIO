using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using PoE2PriceTool.App.SkillTree;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// T106, .build files on the Skill tree sub-tab (Dillon 12-10 06:1x: "ideally it's putting it in the right place for you too, so that you don't have
/// to do anything to load it. It just like places it in where GGG wants it. And then it'd be great too if you could like load your .build files in
/// here."): the page's picker lists the game's BuildPlanner folder (SkillTree\TreeBuildFiles.cs), Browse opens any .build, Save writes one there.
/// The page reads and makes the file's JSON (tree-logic.js fromBuild / toBuild); the file's "author" is passed through and never logged.
/// </summary>
public partial class CompendiumView
{
    string BuildFolder => TreeBuildFiles.Folder(TestMode);

    /// <summary>The picker's list: the folder's .build files, newest first.</summary>
    void SendBuildList()
    {
        var folder = BuildFolder;
        var files = TreeBuildFiles.List(folder).Select(f => new { file = f.File, name = Path.GetFileNameWithoutExtension(f.File).Replace('_', ' ') }).ToArray();
        PostTree(new { type = "buildList", files, folderFound = Directory.Exists(folder) });
    }

    /// <summary>A file of the folder picked in the page's list.</summary>
    void LoadBuildFile(string? file)
    {
        if (TreeBuildFiles.InFolder(BuildFolder, file) is not { } path)
        {
            PostTree(new { type = "buildData", file, error = "not a .build file name" });
            return;
        }
        SendBuildData(path);
    }

    /// <summary>Browse: any .build file on the PC (opened in the game's folder). A check run never opens the dialog.</summary>
    void BrowseBuildFile()
    {
        if (TestMode) { Log.Info("Skill tree: Browse is not opened in a check run."); return; }
        var folder = BuildFolder;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Load a .build file",
            Filter = "Path of Exile 2 builds (*.build)|*.build|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) SendBuildData(dialog.FileName);
    }

    void SendBuildData(string path)
    {
        var file = Path.GetFileName(path);
        try
        {
            var text = TreeBuildFiles.ReadText(path);
            PostTree(new { type = "buildData", file, text });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Skill tree: {file} was not read ({ex.Message}).");
            PostTree(new { type = "buildData", file, error = ex is JsonException ? "not a .build file (" + ex.Message + ")" : ex.Message });
        }
    }

    /// <summary>
    /// Save: the page's .build JSON written into the folder under the name's file (TreeBuildFiles.FileNameFor). An existing file is written only
    /// when the page says so (it asks him first: the answer "exists").
    /// </summary>
    void SaveBuildFile(string? name, string? text, bool overwrite)
    {
        var fileName = TreeBuildFiles.FileNameFor(name);
        JsonNode? build = null;
        try { if (text is { Length: > 0 }) build = TreeBuildFiles.Parse(text); }
        catch (JsonException) { }
        if (fileName is null || build is not JsonObject)
        {
            PostTree(new { type = "buildSaved", ok = false, error = fileName is null ? "Type a name for the build first." : "The page sent no build." });
            return;
        }
        var path = Path.Combine(BuildFolder, fileName);
        if (File.Exists(path) && !overwrite)
        {
            PostTree(new { type = "buildSaved", ok = false, exists = true, file = fileName, name });
            return;
        }
        try
        {
            TreeBuildFiles.Write(path, build);
            Log.Info($"Skill tree: {fileName} saved to the game's build folder{(TestMode ? " (the check's own folder)" : "")} - " +
                     $"{(build["passives"] as JsonArray)?.Count ?? 0} passives."); // T115: GGG's layout, the Build object at the top
            PostTree(new { type = "buildSaved", ok = true, file = fileName, name });
            SendBuildList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Skill tree", $"{fileName} was not saved", ex);
            PostTree(new { type = "buildSaved", ok = false, error = ex.Message, file = fileName });
        }
    }
}
