using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using PoE2PriceTool.Updates;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 92 - the Update button in the title bar. Dillon 12-20 UTC: "Okay, can you build something out so that there's like a refresh button, it just
/// pulls from the GitHub." It shows only in a git copy taken from GitHub (GitUpdates.FindRepo); its words say where the copy stands (GitUpdates.Check).
/// When GitHub has updates, a press closes the app and starts tools/friend/pull-update.ps1, which pulls them, builds and opens the app again; the
/// result is shown on the next start (data/update-result.json).
/// Round 121 - an update Claude's updater (tools\update-app.ps1) waits to put in shows on the button too. Dillon 12-28 02:27 UTC: "I pressed the button
/// to like check for the update, and it wasn't there. So why should I have to leave the app open? Like, why can't I just update through the GitHub?"
/// VERIFIED 12-28 (GitUpdates.Check, pull-update.ps1): his copy is the folder Claude works and pushes from, so it always matches GitHub and the button
/// said "Up to date" while the program he runs was older; his updates go in through update-app.ps1, which waited for 5 quiet minutes.
/// </summary>
public partial class MainWindow
{
    string? _updateRepo;
    GitUpdates.State? _updateState;
    string? _lastUpdateWords;
    DispatcherTimer? _updateTimer;
    bool _updateBusy;
    DispatcherTimer? _waitingTimer;
    string? _waitingRound;

    void StartUpdates()
    {
        // A check (TestMode) asks only the scratch copy named by POE2PT_UPDATES_REPO: git is never run on the real copy in a check, and a check's
        // press never closes the app.
        _updateRepo = TestMode
            ? (Environment.GetEnvironmentVariable("POE2PT_UPDATES_REPO") is { Length: > 0 } r ? r : null)
            : GitUpdates.FindRepo(AppContext.BaseDirectory);
        ShowLastUpdate();
        // CLAUDE-CHOICE(update-waiting-look): the note of a waiting update (data\update-waiting.json) is looked for at the start and every 15 seconds - a
        // file's presence, nothing sent anywhere | IMPLIES: the button lights within 15 s of Claude starting an update, and goes back within 15 s of it
        // ending.
        LookForWaitingUpdate();
        _waitingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _waitingTimer.Tick += (_, _) => LookForWaitingUpdate();
        _waitingTimer.Start();
        if (_updateRepo is null) return;
        _ = CheckUpdatesAsync(fetch: true, log: true);
        // CLAUDE-CHOICE(update-look-hourly): GitHub is asked at the start and then once an hour (a fetch, no download of the program until pressed) |
        // IMPLIES: an update pushed while the app runs shows on the button within the hour, or at once on a press.
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _updateTimer.Tick += async (_, _) => await CheckUpdatesAsync(fetch: true, log: false);
        _updateTimer.Start();
    }

    async Task CheckUpdatesAsync(bool fetch, bool log)
    {
        if (_updateRepo is not { } repo || _updateBusy) return;
        _updateBusy = true;
        try
        {
            var before = _updateState?.Kind;
            var state = await Task.Run(() => GitUpdates.Check(repo, fetch));
            _updateState = state;
            ShowUpdateState(state);
            if (log || before != state.Kind) Log.Info("Updates: " + state.Words + (state.Head is { } h ? $" (this copy: {h})" : ""));
        }
        catch (Exception ex) { Log.Error("updates", "the copy was not compared with GitHub", ex); }
        finally { _updateBusy = false; }
    }

    /// <summary>The round tools\update-app.ps1 waits to put in, from its note (data\update-waiting.json) while the script that wrote it still runs; else null.</summary>
    string? WaitingUpdate()
    {
        var path = Paths.Data("update-waiting.json");
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var round = doc.RootElement.GetProperty("round").GetString();
            var pid = doc.RootElement.GetProperty("pid").GetInt32();
            // A note left by a script that has ended (stopped, or the PC restarted) is not an update waiting. A check's made-up note names no script.
            if (!TestMode)
            {
                using var p = Process.GetProcessById(pid);
                if (p.HasExited || p.ProcessName is not ("powershell" or "pwsh")) return null;
            }
            return round is { Length: > 0 } ? round : "an update";
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or UnauthorizedAccessException
                                       or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    void LookForWaitingUpdate()
    {
        var round = WaitingUpdate();
        if (round == _waitingRound) return;
        _waitingRound = round;
        if (round is not null) Log.Info($"Updates: {round} waits to go in (tools\\update-app.ps1): the Update button takes it.");
        if (_updateState is { } s) ShowUpdateState(s);
        else if (round is not null) ShowWaitingUpdate(round);
        else UpdateButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>The button while an update waits: "Update", teal, its round in the tooltip.</summary>
    void ShowWaitingUpdate(string round)
    {
        UpdateButton.Visibility = Visibility.Visible;
        ShowUpdateCompact(false);
        UpdateText.Text = "Update";
        UpdateText.Foreground = (System.Windows.Media.Brush)FindResource("AccentTeal");
        UpdateGlyph.Foreground = UpdateText.Foreground;
        UpdateButton.ToolTip = $"An update is ready: {round}, the same as on GitHub.\nPress to put it in: POE AIO closes and opens again by itself in a few seconds."
                               + (_lastUpdateWords is { } last ? "\nThe last update: " + last : "");
    }

    void ShowUpdateState(GitUpdates.State s)
    {
        if (_waitingRound is { } waitingRound)
        {
            ShowWaitingUpdate(waitingRound);
            return;
        }
        if (s.Kind is GitUpdates.Kind.NoGit or GitUpdates.Kind.NotAGitCopy)
        {
            UpdateButton.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateButton.Visibility = Visibility.Visible;
        UpdateText.Text = s.Kind switch
        {
            GitUpdates.Kind.Behind or GitUpdates.Kind.OwnChanges => $"Update ({s.Behind})",
            GitUpdates.Kind.UpToDate => "Up to date",
            GitUpdates.Kind.Ahead => "Not on GitHub yet",
            _ => "Update",
        };
        // Dillon 12-21 08:35 UTC: "when I'm in 1080p mode, I lose the Headhunter and Mageblood at the top ... I think this became a problem when Up to
        // Date got introduced. So maybe we just like shrink that a little bit to sort of be smaller when there's no update."
        // CLAUDE-CHOICE(update-button-compact): with nothing to take (up to date, or this copy ahead of GitHub) the button is its mark alone - a check
        // mark (Segoe Fluent Icons E73E), the words in its tooltip; with updates waiting, or anything to say, it has its words again | IMPLIES: the
        // title bar is about 70 px narrower while up to date, room the Headhunter and Mageblood pill can take (HeaderSplitRow).
        var compact = s.Kind is GitUpdates.Kind.UpToDate or GitUpdates.Kind.Ahead;
        ShowUpdateCompact(compact);
        // CLAUDE-CHOICE(update-button-teal): the words turn the theme's teal while updates wait, muted otherwise | IMPLIES: no badge or pop-up.
        var waiting = s.Kind is GitUpdates.Kind.Behind;
        UpdateText.Foreground = (System.Windows.Media.Brush)FindResource(waiting ? "AccentTeal" : "OnSurfaceMuted");
        UpdateGlyph.Foreground = UpdateText.Foreground;
        var tip = new StringBuilder();
        tip.Append("Updates from GitHub: ").Append(s.Words).Append('.');
        switch (s.Kind)
        {
            case GitUpdates.Kind.Behind:
                tip.Append("\nPress to take them: POE AIO closes, takes them from GitHub, builds them (about a minute) and opens again.");
                break;
            case GitUpdates.Kind.OwnChanges:
                tip.Append("\nNot taken by the button, so this copy's own changes are not written over: ask Claude to take them (tools\\friend\\GIT_UPDATES.md).");
                break;
            case GitUpdates.Kind.Diverged:
                tip.Append("\nNot taken by the button: ask Claude (tools\\friend\\GIT_UPDATES.md).");
                break;
            default:
                tip.Append("\nPress to look again now (it also looks once an hour).");
                break;
        }
        if (s.Incoming.Count > 0) tip.Append("\nNew:\n- ").Append(string.Join("\n- ", s.Incoming));
        if (_lastUpdateWords is { } last) tip.Append("\nThe last update: ").Append(last);
        UpdateButton.ToolTip = tip.ToString();
    }

    /// <summary>The update button as its mark alone (update-button-compact), or its mark and words.</summary>
    void ShowUpdateCompact(bool compact)
    {
        UpdateText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        UpdateGlyph.Text = compact ? "\uE73E" : "\uE896";
        UpdateGlyph.Margin = compact ? new Thickness(0, 1, 0, 0) : new Thickness(0, 1, 6, 0);
        UpdateButton.Padding = compact ? new Thickness(10, 0, 10, 0) : new Thickness(12, 0, 12, 0);
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        // CLAUDE-CHOICE(update-takes-waiting-build): with an update waiting, the press takes it - the build Claude checked and pushed - rather than
        // building this folder again (Claude's edits in progress live in it) | IMPLIES: in his copy a press puts the newest round in at once and the app
        // opens again; a friend's git copy, with no update waiting, pulls from GitHub as before.
        if (WaitingUpdate() is { } round)
        {
            TakeWaitingUpdate(round);
            return;
        }
        if (_updateRepo is not { } repo || _updateBusy) return;
        ShowUpdateCompact(false);
        UpdateText.Text = "Looking...";
        await CheckUpdatesAsync(fetch: true, log: true);
        if (_updateState is not { Kind: GitUpdates.Kind.Behind } s)
        {
            StatusText.Text = "Updates from GitHub: " + (_updateState?.Words ?? "not known") + ".";
            return;
        }
        var exe = Environment.ProcessPath;
        var script = Path.Combine(repo, "tools", "friend", "pull-update.ps1");
        if (exe is null || !File.Exists(script))
        {
            StatusText.Text = "Not updated: tools\\friend\\pull-update.ps1 is not in this copy. Ask Claude to take the update (tools\\friend\\GIT_UPDATES.md).";
            return;
        }
        // The agent's tools (PoE2PriceTool.Mcp.exe) run from the app's own folder while Claude is open: the build cannot copy over them.
        var others = GitUpdates.OthersRunningFrom(AppContext.BaseDirectory, Environment.ProcessId);
        if (others.Count > 0)
        {
            StatusText.Text = $"Not updated: {string.Join(", ", others.Distinct())} runs from the app's folder (Claude uses the app's tools through it). Close Claude, then press Update again.";
            return;
        }
        var folder = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('\\', '/')).Parent?.Name;
        var config = folder is "Debug" or "Release" ? folder : "Release";
        if (TestMode)
        {
            StatusText.Text = $"(a check) Update pressed: {s.Behind} update(s); the app would close and run pull-update.ps1 -Config {config}.";
            return;
        }
        try
        {
            // A copy of the script runs, so the pull can change the script itself.
            var run = Paths.Data("pull-update.run.ps1");
            File.Copy(script, run, overwrite: true);
            var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, WorkingDirectory = repo };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", run, "-Repo", repo, "-Exe", exe, "-AppPid",
                         Environment.ProcessId.ToString(), "-Config", config, "-DataDir", Paths.DataDir })
                psi.ArgumentList.Add(a);
            Process.Start(psi);
            Log.Info($"Updates: closing to take {s.Behind} update(s) from GitHub (this copy: {s.Head}).");
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("updates", "the update did not start", ex);
            StatusText.Text = "Not updated: the update did not start (" + ex.Message + ").";
        }
    }

    /// <summary>The press with an update waiting: data\update-now.json says it was his press, then the app closes; update-app.ps1 copies the update in
    /// and opens the app again.</summary>
    void TakeWaitingUpdate(string round)
    {
        if (TestMode)
        {
            StatusText.Text = $"(a check) Update pressed: {round} waits; the app would write update-now.json and close.";
            return;
        }
        try
        {
            var press = new { pid = Environment.ProcessId, round, at = DateTime.Now.ToString("o") };
            File.WriteAllText(Paths.Data("update-now.json"), JsonSerializer.Serialize(press));
            Log.Info($"Updates: closing to take {round} (tools\\update-app.ps1 puts it in and opens the app again).");
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("updates", "the waiting update was not taken", ex);
            StatusText.Text = "Not updated: the press was not written (" + ex.Message + ").";
        }
    }

    /// <summary>What pull-update.ps1 wrote at the end of the last update: shown once in the status line, then kept as update-result.last.json.</summary>
    void ShowLastUpdate()
    {
        var path = Paths.Data("update-result.json");
        try
        {
            if (File.Exists(path))
            {
                using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
                    if (doc.RootElement.TryGetProperty("words", out var w) && w.GetString() is { Length: > 0 } words) _lastUpdateWords = words;
                File.Move(path, Paths.Data("update-result.last.json"), overwrite: true);
                if (_lastUpdateWords is { } shown)
                {
                    StatusText.Text = shown;
                    Log.Info("Updates: the last update said: " + shown);
                }
            }
            else if (File.Exists(Paths.Data("update-result.last.json")))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.Data("update-result.last.json")));
                if (doc.RootElement.TryGetProperty("words", out var w) && w.GetString() is { Length: > 0 } words) _lastUpdateWords = words;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn("Updates: the last update's result was not read: " + ex.Message);
        }
    }
}
