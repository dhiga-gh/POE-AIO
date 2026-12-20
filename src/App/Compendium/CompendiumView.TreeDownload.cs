using System.Windows.Threading;
using PoE2PriceTool.App.SkillTree;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Skill tree sub-tab's side of the tree download (T93, TreeStore.Download.cs): what the page says about it (the source line, and while there is
/// no tree what is going on), its "Check now", and the look every 10 minutes while the sub-tab is open.
/// </summary>
public partial class CompendiumView
{
    /// <summary>
    /// CLAUDE-CHOICE(tree-poll-10min): GitHub is asked every 10 minutes while the Skill tree sub-tab is on screen (and at the app's start, and on
    /// Check now) | IMPLIES: a tree published while the sub-tab is open appears within about 10 minutes; at most about 8 of GitHub's 60 requests an
    /// hour; with the sub-tab closed only the app's start looks.
    /// </summary>
    static readonly TimeSpan TreeLookEvery = TimeSpan.FromMinutes(10);

    DispatcherTimer? _treeLookTimer;
    bool _treeWatching;

    bool TreeBusy => TreeStore.Busy;

    /// <summary>Where the drawn tree came from (T116: the one the page draws, which may be the older one) and what the download is doing.</summary>
    string TreeStatusLine()
    {
        var line = TreeStore.Label(_treeShown ?? TreeStore.Newest());
        var status = TreeStatusSuffix();
        return status.Length > 0 ? line + " - " + status : line;
    }

    /// <summary>What the download is doing, else what went wrong, else "" (the page adds it to the drawn tree's own line).</summary>
    static string TreeStatusSuffix() => TreeStore.Activity ?? TreeStore.Problem ?? "";

    static string TreeEmptyMessage() =>
        TreeStore.Activity is { } doing ? doing + "..."
        : TreeStore.Problem is { } problem ? "No tree yet: " + problem + ". Check now tries again."
        : TreeStore.Enabled ? "No tree yet: GGG's tree is downloaded from GitHub (grindinggear/poe2-skilltree-export) as soon as it is published."
        : "No tree yet, and this run does not look on GitHub.";

    void TreeVisibleChanged(bool shown)
    {
        if (!_treeWatching)
        {
            _treeWatching = true;
            TreeStore.Changed += () => Dispatcher.BeginInvoke(SendTreeInfo);
        }
        if (_treeLookTimer is null)
        {
            _treeLookTimer = new DispatcherTimer { Interval = TreeLookEvery };
            _treeLookTimer.Tick += (_, _) => _ = TreeStore.CheckAsync("the 10-minute look while the Skill tree is open");
        }
        if (shown && !_treeLookTimer.IsEnabled) _treeLookTimer.Start();
        else if (!shown) _treeLookTimer.Stop();
        if (shown) SendTreeInfo();
    }

    void TreeCheckNow() => _ = TreeStore.CheckAsync("Check now");
}
