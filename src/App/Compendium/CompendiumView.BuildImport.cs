using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using PoE2PriceTool.App.SkillTree;
using PoE2PriceTool.Builds;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The build importer's app side (Dillon 12-16 21:02 UTC: "I want to build a build importer to import your build directly into the game"): reads what the page's
/// window was given - a Path of Building code or link, a build Path of Building saved on this PC, a file - with Core's PobCode / PobBuild, sends its parts to the
/// page (SkillTree\web\build-import.js), and writes the .build files the page makes into the game's BuildPlanner folder. An existing file is written over only
/// when the page says he said so. A build's account and character names are neither read nor logged; a link is logged by its site only.
/// </summary>
public partial class CompendiumView
{
    static readonly JsonSerializerOptions ImportJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static (SkillsFile? From, GemBook Book)? _gemBook;
    static readonly object GemGate = new();

    /// <summary>Path of Building (PoE2)'s own folder of saved builds. Claude's check runs (TestMode) never read his: POE2PT_POB_BUILDS, or none.</summary>
    string? PobFolder
    {
        get
        {
            var folder = TestMode ? Environment.GetEnvironmentVariable("POE2PT_POB_BUILDS")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Path of Building (PoE2)", "Builds");
            return folder is { Length: > 0 } && Directory.Exists(folder) ? Path.GetFullPath(folder) : null;
        }
    }

    /// <summary>The game's gems (the held game data, else data/game's files), made once per set. Not on the window's thread: the files are 26 MB.</summary>
    static GemBook Gems()
    {
        lock (GemGate)
        {
            var now = GameData.Current?.Skills;
            if (_gemBook is { } kept && (now is null || ReferenceEquals(kept.From, now))) return kept.Book;
            now ??= GameData.Read()?.Skills;
            var book = new GemBook(now);
            if (book.Count > 0) _gemBook = (now, book);
            return book;
        }
    }

    /// <summary>The gems' names by the last part of their id, for the Summary's list of a .build's skills.</summary>
    async void SendGemNames()
    {
        try
        {
            var names = await Task.Run(() => Gems().All.ToDictionary(g => GemBook.Last(g.Id).ToLowerInvariant(), g => g.Name));
            if (names.Count > 0) PostTree(new { type = "gems", names });
        }
        catch (Exception ex) { Log.Warn($"Skill tree: the gems' names were not read ({ex.Message})."); }
    }

    /// <summary>The builds Path of Building saved here, newest first.</summary>
    void SendImportList()
    {
        var files = new List<object>();
        if (PobFolder is { } folder)
        {
            try
            {
                files.AddRange(new DirectoryInfo(folder).EnumerateFiles("*.xml", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc).Take(300)
                    .Select(f => Path.GetRelativePath(folder, f.FullName)).Select(r => (object)new { file = r, name = r[..^4].Replace("\\", " / ") }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Build import: Path of Building's folder was not read ({ex.Message})."); }
        }
        PostTree(new { type = "importList", files });
    }

    /// <summary>One of them picked: a file inside that folder only.</summary>
    void ImportSavedBuild(string? file)
    {
        if (PobFolder is not { } folder || string.IsNullOrWhiteSpace(file)) return;
        var path = Path.GetFullPath(Path.Combine(folder, file));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return;
        ImportFile(path);
    }

    /// <summary>"Open a file...": a .build, Path of Building's .xml, or a text file holding a code. A check run never opens the dialog.</summary>
    void BrowseImport()
    {
        if (TestMode) { Log.Info("Build import: the file window is not opened in a check run."); return; }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import a build",
            Filter = "Builds (*.build;*.xml;*.txt)|*.build;*.xml;*.txt|All files (*.*)|*.*",
            InitialDirectory = PobFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) ImportFile(dialog.FileName);
    }

    void ImportFile(string path)
    {
        try
        {
            if (new FileInfo(path).Length > PobCode.MaxXml) throw new IOException("it is too big to be a build");
            ImportText(File.ReadAllText(path), Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PostTree(new { type = "importData", error = $"{Path.GetFileName(path)} was not read: {ex.Message}" });
        }
    }

    /// <summary>What was pasted, dropped or opened, read and sent to the page; every problem in words.</summary>
    async void ImportText(string? text, string? fileName)
    {
        var from = fileName is { Length: > 0 } ? fileName : "a pasted code";
        try
        {
            var kind = PobCode.KindOf(text);
            var t = (text ?? "").Trim().TrimStart('﻿');
            switch (kind)
            {
                case PobCode.Kind.Nothing:
                    throw new BuildImportException("There is nothing to read there.");
                case PobCode.Kind.BuildFile:
                    if (t.Length > TreeBuildFiles.MaxBytes) throw new BuildImportException("That is too big to be a .build file.");
                    try { TreeBuildFiles.Parse(t); }
                    catch (JsonException ex) { throw new BuildImportException("That is not a .build file: " + ex.Message); }
                    Log.Info($"Build import: a .build read from {(fileName is { Length: > 0 } ? fileName : "the paste")}.");
                    PostTree(new { type = "importData", kind = "build", text = t, from = fileName is { Length: > 0 } ? fileName : "a pasted .build", name = NameOf(fileName) });
                    return;
                case PobCode.Kind.Link:
                    from = PobCode.RawAddress(t).Host;
                    t = await PobCode.ReadLinkAsync(t);
                    kind = PobCode.Kind.Code;
                    break;
            }
            var build = await Task.Run(() =>
            {
                var gems = Gems();
                if (gems.Count == 0) throw new BuildImportException("The game's list of gems is not read yet (the app reads it from the game when it starts). Try again in a minute.");
                return PobBuild.Parse(kind == PobCode.Kind.Code ? PobCode.Decode(t) : t, gems);
            });
            Log.Info($"Build import: read from {from} - {build.Trees.Count} trees ({string.Join(", ", build.Trees.Select(x => $"{x.Nodes.Count} nodes, sets {string.Join("/", Enumerable.Range(1, 3).Select(k => x.Sets.GetValueOrDefault(k.ToString())?.Count ?? 0))}"))}), " +
                     $"{build.SkillSets.Count} skill sets, {build.GearSets.Count} item sets.");
            PostTree(new { type = "importData", kind = "pob", build = JsonSerializer.SerializeToNode(build, ImportJson), from, name = NameOf(fileName) });
        }
        catch (BuildImportException ex)
        {
            Log.Info($"Build import: not read from {from} - {ex.Message}");
            PostTree(new { type = "importData", error = ex.Message });
        }
        catch (Exception ex)
        {
            Log.Error("Build import", $"the build from {from} was not read", ex);
            PostTree(new { type = "importData", error = "The build could not be read: " + ex.Message });
        }

        static string NameOf(string? file) => file is { Length: > 0 } ? Path.GetFileNameWithoutExtension(file).Replace('_', ' ') : "";
    }

    /// <summary>The page's .build files written into the game's folder: all of them, or none while one is there already and he has not said to write over it.</summary>
    void WriteImport(JsonArray? files, bool overwrite)
    {
        var folder = BuildFolder;
        var done = new List<string>();
        try
        {
            var all = new List<(string File, JsonObject Build)>();
            foreach (var f in files ?? [])
            {
                if (TreeBuildFiles.FileNameFor((string?)f?["name"]) is not { } name) { PostTree(new { type = "importWritten", ok = false, error = "Type a name for the build first." }); return; }
                if (TreeBuildFiles.Parse((string?)f!["text"] ?? "") is not JsonObject build) continue;
                var alone = Path.GetFileNameWithoutExtension(name);
                for (var n = 2; all.Any(x => x.File.Equals(name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{alone}_{n}{TreeBuildFiles.Extension}"; // two names that make one file name
                all.Add((name, build));
            }
            if (all.Count == 0) { PostTree(new { type = "importWritten", ok = false, error = "The page sent no build." }); return; }
            if (!overwrite && all.Where(x => File.Exists(Path.Combine(folder, x.File))).Select(x => x.File).Distinct().ToList() is { Count: > 0 } exists)
            {
                PostTree(new { type = "importWritten", ok = false, exists });
                return;
            }
            foreach (var (name, build) in all)
            {
                TreeBuildFiles.Write(Path.Combine(folder, name), build);
                done.Add(name);
                int Count(string key) => (build[key] as JsonArray)?.Count ?? 0;
                int On(int k) => (build["passives"] as JsonArray)?.Count(p => p is JsonObject o && o["weapon_set"] is JsonValue v && v.TryGetValue<int>(out var n) && n == k) ?? 0;
                Log.Info($"Build import: {name} written to the game's build folder{(TestMode ? " (the check's own folder)" : "")} - {Count("passives")} passives " +
                         $"({On(1)} / {On(2)} / {On(3)} on weapon sets 1 / 2 / 3), {Count("skills")} skills, {Count("inventory_slots")} items.");
            }
            PostTree(new { type = "importWritten", ok = true, files = done });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error("Build import", "a build was not written", ex);
            PostTree(new { type = "importWritten", ok = false, error = ex.Message, files = done });
        }
        if (done.Count > 0) SendBuildList();
    }
}
