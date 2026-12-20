using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PoE2PriceTool.App.SkillTree;
using PoE2PriceTool.Campaign;
using PoE2PriceTool.Config;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Skill tree sub-tab (T94, Dillon 12-10 02:54-02:55: "ideally we're able to draw and like sort of map migrate through the skill tree" / "look at
/// the icons and like hover over" / "click through the nodes like were allocating points, and, and it needs to see like what level you are at the
/// top"): a browser of its own showing the page in SkillTree\web (shipped with the app), which draws GGG's tree from data\skilltree\&lt;tag&gt;.
/// CLAUDE-CHOICE(tree-in-compendium): the tree is a Compendium sub-tab after Skills, the pane's whole width (no class list) - read from his
/// FilterBlade words "Also under the compendium" | IMPLIES: no new top tab; the Compendium's head row (title, sub-tabs) stays above it.
/// CLAUDE-CHOICE(tree-in-webview2): drawn by a web page on a canvas in WebView2, not by WPF - GGG's pictures are WebP sheets the browser draws
/// natively | IMPLIES: one more browser process while the sub-tab has been opened (made on its first showing, never at the app's start).
/// </summary>
public partial class CompendiumView
{
    const string TreeAppHost = "tree-app.poe2pt", TreeDataHost = "tree-data.poe2pt";

    WebView2? _treeWeb;
    Task? _treeStart;
    bool _treePageReady;
    GameLog? _treeLog;
    int? _treeLevel;
    string? _treeClass;      // T107: the bracket of the log's last level-up line ("Witch", "Blood Mage") - never the character's name
    string? _treeLogPath;    // the log read for the level, the class and the quest points (T109)
    JsonObject? _treeBuilds;
    readonly DispatcherTimer _treeSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly Dictionary<int, TaskCompletionSource<JsonNode?>> _treeCheckWaits = [];
    TreeStore.Installed? _treeShown;

    /// <summary>The sub-tab shown: the browser started the first time, the level reader started, the tree looked for.</summary>
    void TreeShown()
    {
        _treeStart ??= StartTreeAsync();
        StartTreeLevel();
        TreeVisibleChanged(true); // T93's 10-minute look while the page is open (TreeStore.Download.cs)
        TreeLogShown(true);       // T107 / T109: the class offered again, the quest points read again (CompendiumView.TreePoints.cs)
    }

    /// <summary>Another sub-tab shown.</summary>
    void TreeHidden()
    {
        TreeVisibleChanged(false);
        TreeLogShown(false);
    }

    /// <summary>"Tree 0.5.2 from GGG, downloaded ..." for the head row's source line.</summary>
    string TreeSourceText() => TreeStatusLine();

    async Task StartTreeAsync()
    {
        try
        {
            var web = Path.Combine(AppContext.BaseDirectory, "SkillTree", "web");
            if (!File.Exists(Path.Combine(web, "index.html")))
            {
                TreeNote.Text = "The skill tree's page is missing from the app's folder (SkillTree\\web\\index.html).";
                return;
            }
            Directory.CreateDirectory(TreeStore.Root);
            // CLAUDE-CHOICE(tree-browser-profile): the tree's browser has a profile of its own, data\webview2-tree (a new temporary one per check run),
            // never the trade site's | IMPLIES: the page never sees his sign-in; its cache (about 15 MB of GGG's pictures) lives in the data folder.
            var profile = TestMode ? MainWindow.NewCheckBrowserFolder() : Paths.Data("webview2-tree");
            var env = await CoreWebView2Environment.CreateAsync(null, profile);
            var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x0B, 0x0C, 0x10) };
            TreeHost.Child = view;
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false; // the wheel zooms the tree, never the page
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.SetVirtualHostNameToFolderMapping(TreeAppHost, web, CoreWebView2HostResourceAccessKind.Allow);
            // CLAUDE-CHOICE(tree-host-parent): the data host is data\skilltree itself and the page asks for <tag>/data.json | IMPLIES: a newer tree
            // is drawn without a new mapping; the page can read any tree kept there, and nothing outside it.
            core.SetVirtualHostNameToFolderMapping(TreeDataHost, TreeStore.Root, CoreWebView2HostResourceAccessKind.Allow);
            // Navigation stays on the page's own two hosts: a link or a new window anywhere else is refused.
            core.NavigationStarting += (_, a) =>
            {
                if (a.Uri.StartsWith($"https://{TreeAppHost}/", StringComparison.OrdinalIgnoreCase)) return;
                a.Cancel = true;
                Log.Info("Skill tree: the page stays on its own (" + a.Uri + " not opened).");
            };
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.WebMessageReceived += (_, a) => OnTreeMessage(a.WebMessageAsJson);
            core.ProcessFailed += (_, a) => Log.Warn($"Skill tree: the page's browser stopped ({a.ProcessFailedKind}) - open the sub-tab again to restart it.");
            _treeWeb = view;
            _treeSaveTimer.Tick += (_, _) => { _treeSaveTimer.Stop(); SaveTreeBuilds(); };
            Dispatcher.ShutdownStarted += (_, _) => { if (_treeSaveTimer.IsEnabled) { _treeSaveTimer.Stop(); SaveTreeBuilds(); } _treeLog?.Stop(); };
            TreeNote.Visibility = Visibility.Collapsed;
            core.Navigate($"https://{TreeAppHost}/index.html");
        }
        catch (Exception ex)
        {
            TreeNote.Text = "The skill tree could not start its browser: " + ex.Message;
            TreeNote.Visibility = Visibility.Visible;
            Log.Error("Skill tree", "the tree's browser (WebView2) did not start", ex);
        }
    }

    void PostTree(object message)
    {
        if (_treeWeb?.CoreWebView2 is not { } core || !_treePageReady) return;
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(message)); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    void OnTreeMessage(string json)
    {
        JsonNode? m;
        try { m = JsonNode.Parse(json); }
        catch (JsonException) { return; }
        switch ((string?)m?["type"])
        {
            case "ready":
                _treePageReady = true;
                _treeBuilds = TreeBuilds.Load();
                PostTree(new { type = "init", testMode = TestMode, saved = _treeBuilds });
                SendTreeInfo();
                PostTree(new { type = "level", level = _treeLevel });
                PostTree(new { type = "character", cls = _treeClass });
                SendTreePoints();
                SendBuildList();
                SendGemNames();
                break;
            case "save":
                if (_treeBuilds is null || m!["key"] is not JsonValue key || m["nodes"] is not JsonArray nodes) break;
                int? weaponSet = m["weaponSetPoints"] is JsonValue q && q.TryGetValue<int>(out var wp) ? wp : null;
                TreeBuilds.Apply(_treeBuilds, (string)key!, (JsonArray)nodes.DeepClone(), m["last"], weaponSet);
                _treeSaveTimer.Stop();
                _treeSaveTimer.Start();
                break;
            case "drawn":
                Log.Info($"Skill tree: {m!["tag"]} drawn - {m["nodes"]} nodes, {m["edges"]} links; first draw {m["totalMs"]} ms (data.json {m["fetchMs"]} ms, " +
                         $"graph {m["buildMs"]} ms, pictures {m["sheetsMs"]} ms, layout {m["prepareMs"]} ms, the frame {m["drawMs"]} ms)" +
                         (m["missingSheets"] is JsonArray { Count: > 0 } missing ? "; pictures not read: " + missing.ToJsonString() : ""));
                // T116: the tree drawn may be an older one he picked; the source line names it
                _treeShown = TreeStore.All().FirstOrDefault(t => t.Tag == (string?)m["tag"]) ?? _treeShown;
                if (_sub == Tree) SourceText.Text = TreeStatusLine();
                if (TestMode) _ = RunTreeCheckAsync();
                break;
            case "buildList":
                SendBuildList();
                break;
            case "buildLoad":
                LoadBuildFile((string?)m!["file"]);
                break;
            case "buildBrowse":
                BrowseBuildFile();
                break;
            case "buildSave":
                SaveBuildFile((string?)m!["name"], (string?)m["text"], m["overwrite"] is JsonValue ow && ow.TryGetValue<bool>(out var yes) && yes);
                break;
            case "buildLoaded":
                Log.Info($"Skill tree: {(string?)m!["file"]} loaded - {m["nodes"]} nodes ({m["weaponSet1"]} on weapon set 1, {m["weaponSet2"]} on weapon set 2, {m["weaponSet3"]} on weapon set 3), " +
                         $"{m["skills"]} skills; ids not in this tree: {(m["missing"] is JsonArray { Count: > 0 } gone ? gone.ToJsonString() : "none")}" +
                         (m["notConnected"] is JsonValue nc && nc.TryGetValue<int>(out var n) && n > 0 ? $"; {n} not connected (left out)" : ""));
                break;
            // The build importer (CompendiumView.BuildImport.cs)
            case "importList":
                SendImportList();
                break;
            case "importText":
                ImportText((string?)m!["text"], (string?)m["name"]);
                break;
            case "importFile":
                ImportSavedBuild((string?)m!["file"]);
                break;
            case "importBrowse":
                BrowseImport();
                break;
            case "importWrite":
                WriteImport(m!["files"] as JsonArray, m["overwrite"] is JsonValue over && over.TryGetValue<bool>(out var write) && write);
                break;
            case "checkNow":
                TreeCheckNow();
                break;
            case "escape":
                TreeEscape(); // T97: Esc in the page leaves full screen
                break;
            case "error":
                Log.Warn("Skill tree: " + (string?)m!["text"]);
                break;
            case "checkDone":
                if (m!["id"] is JsonValue idValue && idValue.TryGetValue<int>(out var id) && _treeCheckWaits.Remove(id, out var wait))
                    wait.TrySetResult(m["result"]?.DeepClone());
                break;
        }
    }

    /// <summary>
    /// The trees kept, newest first, and the line saying where the drawn one came from and what the download is doing. T116 (Dillon 12-10 16:06
    /// UTC: "we need a way to shuffle between this 0.5 tree and then the 1.0 tree"): the page picks which to draw (the newest, or the one he picked
    /// while no newer one has come) and says so in its "drawn" message; tag and base stay the newest's for a page that reads only them.
    /// </summary>
    void SendTreeInfo()
    {
        var all = TreeStore.All();
        var newest = all.FirstOrDefault();
        if (_treeShown is null || !all.Any(t => t.Tag == _treeShown.Tag)) _treeShown = newest;
        string BaseOf(TreeStore.Installed t) => $"https://{TreeDataHost}/{Uri.EscapeDataString(t.Tag)}/";
        PostTree(new
        {
            type = "tree",
            tag = newest?.Tag,
            @base = newest is null ? null : BaseOf(newest),
            label = TreeStatusLine(),
            status = TreeStatusSuffix(),
            message = newest is null ? TreeEmptyMessage() : "",
            busy = TreeBusy,
            trees = all.Select(t => new { tag = t.Tag, @base = BaseOf(t), label = TreeStore.Label(t) }).ToList(),
        });
        if (_sub == Tree) SourceText.Text = TreeStatusLine();
    }

    /// <summary>
    /// The written builds: config\skill-tree.json. A check run never writes it unless POE2PT_TREE_SAVE=1 (the check of the save itself).
    /// </summary>
    void SaveTreeBuilds()
    {
        if (_treeBuilds is null) return;
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_TREE_SAVE") != "1") return;
        try { TreeBuilds.Save(_treeBuilds); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Skill tree", $"the build was not saved to {TreeBuilds.FileName}", ex);
        }
    }

    /// <summary>
    /// The level at the top: read from the game's log as campaign mode reads it (Core's GameLog and its LevelChanged), with a reader of the tree's own,
    /// so campaign mode is not turned on. Only the level and the class are passed to the page - never the character's name.
    /// Claude's check runs (TestMode) never read his game's log: POE2PT_TREE_LOG=<a sample log> reads that file, POE2PT_TREE_LEVEL=<n> gives a level.
    /// </summary>
    void StartTreeLevel()
    {
        if (_treeLog is not null || _treeLevelAsked) return;
        _treeLevelAsked = true;
        try
        {
            if (TestMode)
            {
                if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_TREE_LEVEL"), out var level)) _treeLevel = level;
                if (Environment.GetEnvironmentVariable("POE2PT_TREE_LOG") is { Length: > 0 } sample) { _treeLog = new GameLog(sample); _treeLogPath = sample; }
            }
            else
            {
                string? folder = null;
                try { folder = ConfigStore.Load<Settings>("settings.json").GameFolder; }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
                // GameLog.ForGame says "Campaign mode: ..." when the game is not found, so the tree looks first and says it in its own words.
                if (GameInstall.Find(folder) is not { } game)
                    Log.Info("Skill tree: the game's folder was not found, so the level is not read (Settings' game folder).");
                else
                {
                    _treeLog = GameLog.ForGame(folder);
                    _treeGameFolder = game.Folder; // its log file (Client.txt or LatestClient.txt) is picked again at each read of the points
                }
            }
            if (_treeLog is null) return;
            _treeLog.LevelChanged += state => Dispatcher.BeginInvoke(() =>
            {
                _treeLevel = state.Level;
                PostTree(new { type = "level", level = _treeLevel });
                // T107: the class or ascendancy in the line's brackets - the page picks it when it knows it (never the name: CharacterName is not read)
                if (state.CharacterClass != _treeClass)
                {
                    _treeClass = state.CharacterClass;
                    PostTree(new { type = "character", cls = _treeClass });
                }
                RefreshTreePoints(); // a level-up: the quest points read again (only the log's new end)
            });
            _treeLog.Start();
            RefreshTreePoints();
        }
        catch (Exception ex)
        {
            Log.Error("Skill tree", "the game's log was not read for the level", ex);
        }
    }
    bool _treeLevelAsked;
}
