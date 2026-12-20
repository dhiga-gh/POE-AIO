using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using PoE2PriceTool.Campaign;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// T109, the Skill tree's points from the game's log (Dillon 12-10 06:1x: "if you are able to see like how many of the quest points we have, let's go
/// ahead and do that" / "they're not called quest points, they're called weapon set points"): the quest Passive Skill Points and the Weapon Set
/// Passive Skill Points the character being played was given (Core's GameLogPoints), read on a background thread - his log is 246 MB, so the
/// window never waits: the first read goes backwards from the end and stops at the character's start, later reads take only what the game added.
/// The page gets the two counts only - never the character's name.
/// CLAUDE-CHOICE(log-points-refresh): read when the sub-tab opens, at each level-up line and every 15 s while the sub-tab shows | IMPLIES: a quest
/// reward shows within 15 s; nothing is read while another page or sub-tab shows.
/// </summary>
public partial class CompendiumView
{
    string? _treeGameFolder;
    GameLogPoints? _treePoints;
    string? _treePointsFile;
    bool _treePointsBusy;
    DispatcherTimer? _treePointsTimer;

    /// <summary>The sub-tab shown or hidden: the class offered to the page again (it picks it unless he picked by hand) and the 15 s reads on or off.</summary>
    void TreeLogShown(bool shown)
    {
        if (!shown) { _treePointsTimer?.Stop(); return; }
        if (_treePointsTimer is null)
        {
            _treePointsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _treePointsTimer.Tick += (_, _) => RefreshTreePoints();
        }
        _treePointsTimer.Start();
        PostTree(new { type = "character", cls = _treeClass });
        RefreshTreePoints();
    }

    /// <summary>The log the points are read from: the check's sample, or the game's Client.txt / LatestClient.txt (whichever was written last).</summary>
    string? TreePointsLog() => _treeLogPath ?? (_treeGameFolder is { } game ? GameLog.LogFileIn(game) : null);

    /// <summary>Reads the points on a background thread (one read at a time) and tells the page when they changed.</summary>
    void RefreshTreePoints()
    {
        if (_treePointsBusy || TreePointsLog() is not { } file) return;
        _treePointsBusy = true;
        var before = file == _treePointsFile ? _treePoints : null; // another file (LatestClient.txt): counted whole again
        var first = before is null;
        _ = Task.Run<(GameLogPoints? now, long ms, string? error)>(() =>
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var now = before is null ? GameLogPoints.Scan(file) : GameLogPoints.Update(file, before);
                return (now, watch.ElapsedMilliseconds, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (null, watch.ElapsedMilliseconds, ex.Message);
            }
        }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _treePointsBusy = false;
            var (now, ms, error) = t.Result;
            if (now is null)
            {
                if (first) Log.Warn($"Skill tree: the game's log was not read for the quest points ({error}).");
                return;
            }
            var changed = _treePoints is null || now.PassivePoints != _treePoints.PassivePoints || now.WeaponSetPoints != _treePoints.WeaponSetPoints || now.Known != _treePoints.Known;
            _treePoints = now;
            _treePointsFile = file;
            if (first || changed)
                Log.Info(now.Known
                    ? $"Skill tree: the game's log read for the quest points - {now.PassivePoints} Passive Skill Points ({now.PassiveLines} rewards), " +
                      $"{now.WeaponSetPoints} Weapon Set Passive Skill Points ({now.WeaponSetLines} rewards) for the character played last " +
                      $"({now.BytesRead / 1048576.0:0.0} MB read in {ms} ms)"
                    : $"Skill tree: the game's log has no level-up line yet, so no quest points are counted ({now.BytesRead / 1048576.0:0.0} MB read in {ms} ms).");
            if (changed) SendTreePoints();
        }), TaskScheduler.Default);
    }

    /// <summary>The counts to the page: null while the log has not been read or names no character.</summary>
    void SendTreePoints() =>
        PostTree(new
        {
            type = "points",
            passive = _treePoints is { Known: true } p ? p.PassivePoints : (int?)null,
            weaponSet = _treePoints is { Known: true } w ? w.WeaponSetPoints : (int?)null,
        });
}
