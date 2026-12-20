using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.App.Game;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 17 group F's check (Claude's check runs only: TestMode and POE2PT_AGENT_CHECK_F=1): T69 the command lines and the model split, T70 the price
/// check's New item tool, T71 the speech model's load at the start, T72 the trim, T73 the panel without Claude Code and signed out, T74 the cancel key
/// and the panel's Cancel, T75 the efforts - written to data/agent-check/checkF.json with pictures beside it, then the window closes.
/// Claude Code is never started: POE2PT_AGENT_STUB names the check's stand-in (a file whose name holds "stub"); the check refuses to run without it. The
/// mic is never opened (WAV files: POE2PT_AGENT_CHECK_WAV); nothing reaches the trade site (TestMode tools plan only).
/// </summary>
public partial class MainWindow
{
    async Task AgentCheckFAsync(AgentToolRegistry tools)
    {
        if (!TestMode || _agent is not { } agent) return;
        var outDir = Paths.Data("agent-check");
        Directory.CreateDirectory(outDir);
        var report = new JsonObject { ["started"] = DateTime.Now.ToString("s") };
        var stub = Environment.GetEnvironmentVariable("POE2PT_AGENT_STUB") ?? "";
        var a = _e.Settings.Agent;
        try
        {
            if (stub.Length == 0 || !File.Exists(stub) || !Path.GetFileName(stub).Contains("stub", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("POE2PT_AGENT_STUB must name the check's stand-in claude (a file named *stub*): the check never starts Claude Code.");
            a.ClaudePath = stub;
            Width = 1920;
            Height = 1080;
            var wait = Stopwatch.StartNew();
            while ((_e.Stats is null || _e.Names is null) && wait.Elapsed < TimeSpan.FromSeconds(120)) await Task.Delay(500);
            report["listsReady"] = $"after {wait.Elapsed.TotalSeconds:0.0} s (stats {_e.Stats is not null}, names {_e.Names is not null})";
            // The stand-in reads its mode when its process starts: since part H keeps Claude Code open, a new mode ends the one kept open.
            void Stub(string mode)
            {
                Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", mode);
                agent.EndClaudeForCheck();
            }
            string Pic(string name)
            {
                var path = Path.Combine(outDir, name);
                SaveWindowPicture(this, path);
                return path;
            }
            string PanelPic(string name)
            {
                var path = Path.Combine(outDir, name);
                agent.Panel.SavePicture(path);
                return path;
            }
            // ---- F1: Claude Code's sign-in is asked only when Settings opens (the stand-in counts its "auth status" runs) ----
            var authLog = Environment.GetEnvironmentVariable("POE2PT_STUB_AUTH_LOG") ?? "";
            int AuthRuns() => authLog.Length > 0 && File.Exists(authLog) ? File.ReadAllLines(authLog).Length : 0;
            var f1 = new JsonObject { ["claudePathAtStart"] = PoE2PriceTool.Config.ConfigStore.Load<PoE2PriceTool.Config.Settings>("settings.json").Agent.ClaudePath };
            await Task.Delay(1500);
            f1["afterStart"] = AuthRuns();
            ReloadConfig_Click(this, new RoutedEventArgs());
            a = _e.Settings.Agent; // Reload read settings.json into a new object
            await Task.Delay(1500);
            f1["afterReload"] = AuthRuns();
            await AgentSettingsAppliedAsync(["pricesIn"]);
            await Task.Delay(1500);
            f1["afterSettingsSet"] = AuthRuns();
            a.ClaudePath = stub;
            OpenSettings();
            OpenSettings(); // a second open while it is open does nothing
            await Task.Delay(2000);
            f1["afterOneSettingsOpen"] = AuthRuns();
            AgentCheckSignIn_Click(this, new RoutedEventArgs());
            AgentCheckSignIn_Click(this, new RoutedEventArgs()); // pressed twice at once: one ask
            await Task.Delay(2000);
            f1["afterCheckAgainPressedTwice"] = AuthRuns();
            CloseSettings();
            await Task.Delay(400);
            report["f1_signInAsks"] = f1;

            List<string> LogLines(params string[] having) =>
                [.. AgentTools.TailLines(Paths.Data("log.txt"), 400, 2_000_000).Where(l => having.Any(h => l.Contains(h, StringComparison.Ordinal))).TakeLast(14)];

            // ---- T69 / T75: the command lines (no process started) ----
            static JsonArray Args(IReadOnlyList<string> args)
            {
                var shown = new JsonArray();
                for (var i = 0; i < args.Count; i++)
                    shown.Add(args[i] is { Length: > 160 } longArg ? $"{longArg[..160]}... ({longArg.Length} chars)" : args[i]);
                return shown;
            }
            report["t69_commandLine_commands"] = Args(ClaudeAgent.ArgumentsForCheck(AgentModel.Commands(a), resume: true));
            report["t69_commandLine_itemSearch"] = Args(ClaudeAgent.ArgumentsForCheck(AgentModel.ItemSearch(a), resume: true));
            report["t69_rulesInCommandsPrompt"] = ClaudeAgent.Instructions(AgentModel.Commands(a)).Contains(ClaudeAgent.HandOffTool, StringComparison.Ordinal);
            report["t70_priceCheckInPrompt"] = ClaudeAgent.Instructions(AgentModel.Commands(a)).Contains("price_check_new_item", StringComparison.Ordinal);

            // ---- the Settings rows: saved, read back, an old settings.json read ----
            var settingsCheck = new JsonObject();
            OpenSettings();
            await Task.Delay(600);
            AgentSettingsCard.BringIntoView();
            await Task.Delay(600);
            settingsCheck["picture_as_loaded"] = Pic("F_settings_agent_defaults.png");
            settingsCheck["shown_as_loaded"] = $"talk {AgentTalkKeyBox.Text}, cancel {AgentCancelKeyBox.Text}, commands {AgentCommandModelBox.Text} / {AgentCommandEffortBox.Text}, " +
                                               $"item searches {AgentSearchModelBox.Text} / {AgentSearchEffortBox.Text}; Claude Code: {AgentClaudeStatus.Text}";
            AgentCommandModelBox.Text = "sonnet";
            AgentCommandEffortBox.SelectedIndex = Array.IndexOf(AgentEfforts, "medium");
            AgentSearchEffortBox.SelectedIndex = Array.IndexOf(AgentEfforts, "high");
            AgentCancelKeyBox.Text = "ctrl+f10";
            SaveSettings_Click(this, new RoutedEventArgs());
            await Task.Delay(800);
            var back = PoE2PriceTool.Config.ConfigStore.Load<PoE2PriceTool.Config.Settings>("settings.json").Agent;
            settingsCheck["saved_then_read_back"] = $"commandModel {back.CommandModel}, commandEffort {back.CommandEffort}, searchModel {back.SearchModel}, " +
                                                    $"searchEffort {back.SearchEffort}, cancelKey {back.CancelKey}, hotMicKey {back.HotMicKey}";
            // Put back as they were (the defaults), saved again.
            OpenSettings();
            await Task.Delay(400);
            AgentCommandModelBox.Text = "haiku";
            AgentCommandEffortBox.SelectedIndex = Array.IndexOf(AgentEfforts, "low");
            AgentSearchEffortBox.SelectedIndex = Array.IndexOf(AgentEfforts, "medium");
            AgentCancelKeyBox.Text = "Ctrl+F9";
            SaveSettings_Click(this, new RoutedEventArgs());
            await Task.Delay(800);
            back = PoE2PriceTool.Config.ConfigStore.Load<PoE2PriceTool.Config.Settings>("settings.json").Agent;
            settingsCheck["put_back_read_back"] = $"commandModel {back.CommandModel}, commandEffort {back.CommandEffort}, searchModel {back.SearchModel}, " +
                                                  $"searchEffort {back.SearchEffort}, cancelKey {back.CancelKey}";
            // An old settings.json (its "agent" as before round 17): the new rows take their defaults.
            File.WriteAllText(Paths.Config("settings-before-round17-check.json"),
                "{\"agent\":{\"hotMicKey\":\"F9\",\"micDevice\":\"\",\"whisperModel\":\"small.en\",\"claudePath\":\"\",\"claudeModel\":\"\"}}");
            var old = PoE2PriceTool.Config.ConfigStore.Load<PoE2PriceTool.Config.Settings>("settings-before-round17-check.json").Agent;
            File.Delete(Paths.Config("settings-before-round17-check.json"));
            settingsCheck["old_file_reads"] = $"commandModel {old.CommandModel}, commandEffort {old.CommandEffort}, searchModel {old.SearchModel}, " +
                                              $"searchEffort {old.SearchEffort}, cancelKey {old.CancelKey}, hotMicKey {old.HotMicKey}";
            // A cancel key the same as the talk key is refused.
            OpenSettings();
            await Task.Delay(400);
            AgentCancelKeyBox.Text = "F9";
            settingsCheck["same_keys_refused"] = AgentSettingsProblem() ?? "NOT REFUSED";
            CloseSettings();
            report["settings"] = settingsCheck;
            a.ClaudePath = stub; // Save read the box (the stub's path) back into it; as it was

            // ---- T69: the model split and each answer's log line (the stand-in claude) ----
            var stubLog = Path.Combine(outDir, "stub_calls.jsonl");
            File.Delete(stubLog);
            Environment.SetEnvironmentVariable("POE2PT_STUB_LOG", stubLog);
            Stub("answer");
            var split = new JsonObject();
            var t = Stopwatch.StartNew();
            var turn = await agent.AskTextForCheckAsync("What is a divine worth in exalts right now?");
            split["command"] = $"{t.Elapsed.TotalSeconds:0.0} s, answered by {turn.Model} (handed by {turn.HandedBy ?? "nobody"}): {turn.Answer}{turn.Error}";
            split["picture_command"] = PanelPic("F_panel_command_answer.png");
            t.Restart();
            turn = await agent.AskTextForCheckAsync("Find me a crossbow with tier one flat physical damage and at least 700 physical DPS.");
            split["itemSearch"] = $"{t.Elapsed.TotalSeconds:0.0} s, answered by {turn.Model} (handed by {turn.HandedBy ?? "nobody"}): {turn.Answer}{turn.Error}";
            split["picture_itemSearch"] = PanelPic("F_panel_item_search_answer.png");
            split["stubCalls"] = new JsonArray([.. (File.Exists(stubLog) ? File.ReadAllLines(stubLog) : []).Select(l => (JsonNode)l)]);
            split["logLines"] = new JsonArray([.. LogLines("Agent answered", "handed the question", "started in").Select(l => (JsonNode)l)]);
            report["t69_split"] = split;

            // ---- T75 / F3: an effort level refused - asked again once without it (only before any start or tool), then not sent again ----
            List<string> StubCalls() => File.Exists(stubLog) ? [.. File.ReadAllLines(stubLog)] : [];
            static string Brief(string line)
            {
                var o = JsonNode.Parse(line)!;
                return $"{o["model"]}, effort '{o["effort"]}'";
            }
            var refusal = new JsonObject();
            File.Delete(stubLog);
            Stub("refuse-effort");
            turn = await agent.AskTextForCheckAsync("Open the Compendium.");
            refusal["q1_turn"] = $"{turn.Model}: {turn.Answer}{turn.Error}";
            refusal["q1_starts"] = new JsonArray([.. StubCalls().Select(l => (JsonNode)Brief(l))]);
            File.Delete(stubLog);
            turn = await agent.AskTextForCheckAsync("Open the Compendium again.");
            refusal["q2_turn"] = $"{turn.Model}: {turn.Answer}{turn.Error}";
            refusal["q2_starts"] = new JsonArray([.. StubCalls().Select(l => (JsonNode)Brief(l))]);
            refusal["remembered"] = string.Join("; ", ClaudeAgent.EffortRefused.Select(kv => $"{kv.Key}: {kv.Value.Effort} - {kv.Value.Message}"));
            OpenSettings();
            await Task.Delay(500);
            AgentSettingsCard.BringIntoView();
            await Task.Delay(500);
            refusal["row"] = AgentCommandNote.Text;
            refusal["picture"] = Pic("F_settings_agent_effort_refused.png");
            // Only the effort changed (low -> medium): the refusal note is cleared; then put back.
            AgentCommandEffortBox.SelectedIndex = Array.IndexOf(AgentEfforts, "medium");
            SaveSettings_Click(this, new RoutedEventArgs());
            await Task.Delay(800);
            refusal["afterEffortOnlyChanged"] = ClaudeAgent.EffortRefused.ContainsKey("haiku") ? "STILL REMEMBERED" : "cleared";
            OpenSettings();
            await Task.Delay(400);
            AgentCommandEffortBox.SelectedIndex = Array.IndexOf(AgentEfforts, "low");
            SaveSettings_Click(this, new RoutedEventArgs());
            await Task.Delay(800);
            a.ClaudePath = stub;
            // A refusal after a tool call: not asked again.
            ClaudeAgent.EffortRefused.Clear();
            File.Delete(stubLog);
            Stub("refuse-after-tool");
            turn = await agent.AskTextForCheckAsync("Show the price check.");
            refusal["afterTool_turn"] = $"{turn.Model}: {turn.Answer}{turn.Error}";
            refusal["afterTool_starts"] = new JsonArray([.. StubCalls().Select(l => (JsonNode)Brief(l))]);
            ClaudeAgent.EffortRefused.Clear();
            report["t75_f3_refused"] = refusal;

            // ---- F2: the hand-over never repeats a search (the stand-in calls the app's tools through its relay) ----
            var f2 = new JsonObject();
            foreach (var order in new[] { "mixed-a", "mixed-b" })
            {
                File.Delete(stubLog);
                Stub(order);
                tools.ClearCountsForCheck();
                turn = await agent.AskTextForCheckAsync("Find me a crossbow with tier one flat physical damage.");
                f2[order == "mixed-a" ? "itemSearchThenHandOver" : "handOverThenItemSearch"] = new JsonObject
                {
                    ["turn"] = $"{turn.Model} (handed by {turn.HandedBy ?? "nobody"}): {turn.Answer}{turn.Error}",
                    ["toolCounts"] = string.Join("; ", tools.CountsForCheck().Select(kv => $"{kv.Key}: {kv.Value}")),
                    ["stubTurns"] = new JsonArray([.. StubCalls().Select(l => (JsonNode)l)]),
                };
            }
            report["f2_handOver"] = f2;

            // ---- T73: Claude Code not found, and not signed in ----
            var t73 = new JsonObject();
            a.ClaudePath = Path.Combine(Path.GetDirectoryName(stub)!, "no-such-folder", "claude-stub-missing.exe");
            turn = await agent.AskTextForCheckAsync("What is a divine worth?");
            t73["notFound_panel"] = turn.Error;
            t73["notFound_picture"] = PanelPic("F_panel_claude_not_found.png");
            OpenSettings();
            await Task.Delay(500);
            AgentSettingsCard.BringIntoView();
            await Task.Delay(500);
            t73["notFound_settingsRow"] = AgentClaudeStatus.Text;
            t73["notFound_settingsPicture"] = Pic("F_settings_agent_claude_not_found.png");
            CloseSettings();
            a.ClaudePath = stub;
            Stub("signedout");
            turn = await agent.AskTextForCheckAsync("What is a divine worth?");
            t73["notSignedIn_panel"] = turn.Error;
            t73["notSignedIn_picture"] = PanelPic("F_panel_claude_not_signed_in.png");
            OpenSettings();
            await Task.Delay(1500);
            AgentSettingsCard.BringIntoView();
            await Task.Delay(500);
            t73["notSignedIn_settingsRow"] = AgentClaudeStatus.Text;
            t73["notSignedIn_settingsPicture"] = Pic("F_settings_agent_claude_not_signed_in.png");
            CloseSettings();
            report["t73"] = t73;

            // ---- T74: the keys (the hook's own test, no key sent), the cancel while Claude answers (Job object) and while reading ----
            var t74 = new JsonObject();
            GameKeyEvent K(Key key, ModifierKeys mods, bool repeat = false) => new(key, KeyInterop.VirtualKeyFromKey(key), true, repeat, mods, false, 0);
            t74["keys"] = new JsonObject
            {
                ["F9"] = agent.RouteForCheck(K(Key.F9, ModifierKeys.None)),
                ["F9 held (repeat)"] = agent.RouteForCheck(K(Key.F9, ModifierKeys.None, true)),
                ["Ctrl+F9"] = agent.RouteForCheck(K(Key.F9, ModifierKeys.Control)),
                ["Ctrl+F9 held (repeat)"] = agent.RouteForCheck(K(Key.F9, ModifierKeys.Control, true)),
                ["Ctrl+Shift+F9"] = agent.RouteForCheck(K(Key.F9, ModifierKeys.Control | ModifierKeys.Shift)),
                ["Shift+F9"] = agent.RouteForCheck(K(Key.F9, ModifierKeys.Shift)),
                ["F10"] = agent.RouteForCheck(K(Key.F10, ModifierKeys.None)),
            };
            foreach (var (label, byButton) in new[] { ("cancelKey_whileAnswering", false), ("panelButton_whileAnswering", true) })
            {
                var pidFile = Path.Combine(outDir, "stub_pids.txt");
                File.Delete(pidFile);
                Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", pidFile);
                Stub("slow");
                var running = agent.AskTextForCheckAsync("Price my whole stash, every tab.");
                var w = Stopwatch.StartNew();
                while (!File.Exists(pidFile) && w.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(200);
                await Task.Delay(500);
                var stubPids = File.Exists(pidFile) ? File.ReadAllText(pidFile).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList() : [];
                var jobPids = AgentJob.ProcessIdsForCheck();
                if (!byButton && agent.Panel.CancelButtonScreenRect() is { } button)
                {
                    // F6: the panel's hit test at points inside and outside the Cancel button (physical pixels at the panel's DPI) - no mouse input.
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(agent.Panel);
                    var hits = new JsonArray { $"the panel's DPI {dpi.PixelsPerInchX:0} (scale {dpi.DpiScaleX:0.##}); the Cancel button at {button.X:0},{button.Y:0} {button.Width:0}x{button.Height:0} px; " +
                                               $"idle-in-question style: {(agent.Panel.ClickThroughForCheck ? "click-through" : "takes clicks")}" };
                    foreach (var (where, point) in new[]
                             {
                                 ("the button's centre", new Point(button.X + button.Width / 2, button.Y + button.Height / 2)),
                                 ("the button's top-left pixel", new Point(button.X + 0.5, button.Y + 0.5)),
                                 ("just left of the button", new Point(button.X - 4, button.Y + button.Height / 2)),
                                 ("the panel's text, left", new Point(button.X - 300, button.Y + 20)),
                                 ("back on the button", new Point(button.X + button.Width / 2, button.Y + button.Height / 2)),
                                 ("below the button", new Point(button.X + button.Width / 2, button.Bottom + 6)),
                             })
                    {
                        var over = agent.Panel.ApplyHitTest(point);
                        hits.Add($"{where} ({point.X:0},{point.Y:0}): over {over}, {(agent.Panel.ClickThroughForCheck ? "click-through (WS_EX_TRANSPARENT on)" : "takes clicks (WS_EX_TRANSPARENT off)")}");
                    }
                    t74["f6_panelHitTest"] = hits;
                }
                agent.Panel.SavePicture(Path.Combine(outDir, $"F_panel_{label}_before.png"));
                var c = Stopwatch.StartNew();
                if (byButton) agent.Panel.PressCancelForCheck();
                else agent.CancelForCheck();
                var cancelled = await running;
                var took = c.Elapsed;
                await Task.Delay(800);
                static bool Alive(int pid)
                {
                    try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
                    catch (ArgumentException) { return false; }
                }
                t74[label] = new JsonObject
                {
                    ["cancelledWhile"] = cancelled.CancelledWhile,
                    ["endedAfter"] = $"{took.TotalSeconds:0.00} s",
                    ["jobProcessesBefore"] = string.Join(",", jobPids),
                    ["stubAndItsChild"] = string.Join(",", stubPids),
                    ["aliveAfter"] = string.Join(",", stubPids.Concat(jobPids).Distinct().Where(Alive)) is { Length: > 0 } alive ? "STILL RUNNING: " + alive : "none",
                    ["jobProcessesAfter"] = string.Join(",", AgentJob.ProcessIdsForCheck()),
                    ["picture"] = PanelPic($"F_panel_{label}_cancelled.png"),
                };
            }
            Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", null);
            t74["f6_afterQuestion"] = agent.Panel.ClickThroughForCheck ? "click-through" : "TAKES CLICKS";
            // F7: the keys the hook holds back from the game, with the settings' talk and cancel keys kept as the agent keeps them (a probe, no hook).
            var probe = new GameKeyboard();
            if (HotMicKey.Parse(a.HotMicKey, out _) is { } talkKey) AgentMode.KeepKeys(probe, talkKey, HotMicKey.Parse(a.CancelKey, out _));
            var kept = new JsonObject();
            foreach (var (label, key, mods, down, injected) in new (string, Key, ModifierKeys, bool, bool)[]
                     {
                         ("F9 down", Key.F9, ModifierKeys.None, true, false), ("F9 up", Key.F9, ModifierKeys.None, false, false),
                         ("Ctrl+F9 down", Key.F9, ModifierKeys.Control, true, false), ("Ctrl+F9 repeat", Key.F9, ModifierKeys.Control, true, false),
                         ("Ctrl+F9 up", Key.F9, ModifierKeys.Control, false, false),
                         ("Shift+F9 down", Key.F9, ModifierKeys.Shift, true, false), ("Shift+F9 up", Key.F9, ModifierKeys.Shift, false, false),
                         ("Ctrl+Shift+F9 down", Key.F9, ModifierKeys.Control | ModifierKeys.Shift, true, false), ("its up", Key.F9, ModifierKeys.Control | ModifierKeys.Shift, false, false),
                         ("Ctrl+F9 sent by a program", Key.F9, ModifierKeys.Control, true, true), ("its up ", Key.F9, ModifierKeys.Control, false, true),
                         ("Ctrl+F10 down", Key.F10, ModifierKeys.Control, true, false),
                     })
                kept[label] = probe.KeepsKey(down, KeyInterop.VirtualKeyFromKey(key), mods, injected) ? "kept back" : "passed on";
            t74["f7_keptFromTheGame"] = kept;
            // F9b: an effort value not in the list is shown and saved back as it is.
            var f9b = new JsonObject();
            File.WriteAllText(Paths.Config("settings-effort-check.json"), "{\"agent\":{\"commandEffort\":\"xhigh\",\"searchEffort\":\"ultra\"}}");
            var oldEfforts = PoE2PriceTool.Config.ConfigStore.Load<PoE2PriceTool.Config.Settings>("settings-effort-check.json").Agent;
            File.Delete(Paths.Config("settings-effort-check.json"));
            f9b["fileReads"] = $"commandEffort {oldEfforts.CommandEffort}, searchEffort {oldEfforts.SearchEffort}";
            (a.CommandEffort, a.SearchEffort) = (oldEfforts.CommandEffort, oldEfforts.SearchEffort);
            FillAgentSettings();
            f9b["shown"] = $"{AgentCommandEffortBox.SelectedItem} / {AgentSearchEffortBox.SelectedItem}";
            ReadAgentSettings();
            f9b["readBack"] = $"commandEffort {a.CommandEffort}, searchEffort {a.SearchEffort}";
            (a.CommandEffort, a.SearchEffort) = ("low", "medium");
            FillAgentSettings();
            report["f9b_effortKept"] = f9b;

            // ---- the WAV: T72's trim, T74's cancel while reading, T71's load at the start ----
            if (Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK_WAV") is { Length: > 0 } wav && File.Exists(wav))
            {
                var speech = ReadWav(wav);
                // 5 s of a quiet room after his words (a headset's noise, about -60 dBFS), as the mic hears it before it stops.
                var rng = new Random(17);
                var samples = speech.Concat(Enumerable.Range(0, 5 * AgentMic.SampleRate).Select(_ => (float)((rng.NextDouble() - 0.5) * 0.002))).ToArray();
                var end = new SpeechEnd();
                string? endsBy = null;
                var endsAt = 0.0;
                for (var at = 0; at < samples.Length && endsBy is null; at += 800)
                {
                    endsBy = end.Feed(samples.AsSpan(at, Math.Min(800, samples.Length - at)));
                    endsAt = Math.Min(samples.Length, at + 800) / (double)AgentMic.SampleRate;
                }
                var (trimmed, cut) = SpeechEnd.TrimTrailingSilence(samples);
                var t72 = new JsonObject
                {
                    ["wav"] = wav,
                    ["seconds"] = $"{speech.Length / (double)AgentMic.SampleRate:0.00} s of speech + 5.00 s of quiet = {samples.Length / (double)AgentMic.SampleRate:0.00} s",
                    ["micWouldEnd"] = endsBy is null ? $"not within the {samples.Length / (double)AgentMic.SampleRate:0.0} s (the silence needed is {SpeechEnd.SilenceAfterSpeech} s)" : $"{endsBy} at {endsAt:0.00} s",
                    ["lastLoudEnd"] = $"{end.LastLoudEnd:0.00} s",
                    ["trim"] = $"{cut:0.00} s cut, {trimmed.Length / (double)AgentMic.SampleRate:0.00} s read",
                    ["longest"] = $"{SpeechEnd.Longest} s",
                };
                // T71: the load at the start, three times (let go between), the window's thread watched for a hold-up.
                var loads = new JsonArray();
                for (var i = 0; i < 3; i++)
                {
                    agent.Whisper.UnloadForCheck();
                    await Task.Delay(500);
                    var gap = TimeSpan.Zero;
                    var last = Stopwatch.StartNew();
                    var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) =>
                    {
                        if (last.Elapsed > gap) gap = last.Elapsed;
                        last.Restart();
                    }, Dispatcher);
                    tick.Start();
                    var before = AgentWhisper.PrivateBytes();
                    var sw = Stopwatch.StartNew();
                    if (agent.PreloadForCheck() is { } preload) await preload;
                    tick.Stop();
                    loads.Add($"ready after {sw.Elapsed.TotalSeconds:0.00} s (Whisper's load {agent.Whisper.LastLoad?.Load.TotalSeconds:0.00} s), the window's thread's longest wait " +
                              $"{gap.TotalMilliseconds:0} ms (a 50 ms timer), private memory {before / 1_000_000} -> {AgentWhisper.PrivateBytes() / 1_000_000} MB");
                }
                report["t71_loadAtStart"] = loads;
                // T72: the reads with and without the trim, alternately, three each.
                var reads = new JsonArray();
                for (var i = 0; i < 3; i++)
                    foreach (var trim in new[] { true, false })
                    {
                        var read = await agent.AnswerAsync(samples, "the check's WAV", Stopwatch.StartNew(), askClaude: false, trim: trim);
                        reads.Add($"{(trim ? "trimmed  " : "untrimmed")}: {read.AudioSeconds - read.TrimmedSeconds:0.00} s read in {read.Transcribe.TotalSeconds:0.00} s " +
                                  $"({agent.Whisper.LastRead?.CpuBusy:0}% PC busy): \"{read.Heard}\"");
                    }
                t72["reads"] = reads;
                // F11: the read limit grows with the question; with a stand-in floor of 2 s the 6.3 s question gets 4x its length.
                AgentWhisper.ReadLimitForCheck = TimeSpan.FromSeconds(2);
                var limited = await agent.AnswerAsync(samples, "the check's WAV", Stopwatch.StartNew(), askClaude: false);
                t72["f11_readLimit"] = $"limits with the 120 s floor: 10 s of speech {120}, 60 s {4 * 60} s (ReadLimitFor: {AgentWhisper.ReadLimitFor(10).TotalSeconds:0} with the stand-in floor); " +
                                       $"with a stand-in floor of 2 s, a {limited.AudioSeconds - limited.TrimmedSeconds:0.00} s read was given {agent.Whisper.LastReadLimit?.TotalSeconds:0.0} s and " +
                                       $"{(limited.Error is null ? $"ended in {limited.Transcribe.TotalSeconds:0.00} s: \"{limited.Heard}\"" : "was stopped: " + limited.Error)}";
                AgentWhisper.ReadLimitForCheck = null;
                t72["f11_readLimitFor"] = $"10 s -> {AgentWhisper.ReadLimitFor(10).TotalSeconds:0} s, 30 s -> {AgentWhisper.ReadLimitFor(30).TotalSeconds:0} s, 60 s -> {AgentWhisper.ReadLimitFor(60).TotalSeconds:0} s";
                report["t72"] = t72;
                // T74: the cancel key while reading.
                agent.Whisper.UnloadForCheck();
                var reading = agent.AnswerAsync(samples, "the check's WAV", Stopwatch.StartNew(), askClaude: false);
                await Task.Delay(1500);
                var cr = Stopwatch.StartNew();
                agent.CancelForCheck();
                var readCancelled = await reading;
                t74["cancelKey_whileReading"] = $"cancelled while {readCancelled.CancelledWhile ?? "NOT CANCELLED"}, stopped {cr.Elapsed.TotalSeconds:0.00} s after the key; heard \"{readCancelled.Heard}\"";
                t74["cancelKey_whileReading_picture"] = PanelPic("F_panel_cancelled_while_reading.png");
            }
            else report["wav"] = "no POE2PT_AGENT_CHECK_WAV: T71, T72 and the cancel while reading were not run";
            report["t74"] = t74;

            // ---- T70: the price check's New item, planned (nothing searched) ----
            // Round 17 TH3 (agent-cancel-refuses-late-tools): t74's cancels leave the tools refused until a question is sent to Claude Code. These direct
            // calls stand for a new question's calls, so the tools are taken again first (his app has no direct calls: only the pipe calls them).
            tools.AcceptCalls();
            var t70 = new JsonArray();
            foreach (var args in new[]
                     {
                         "{\"item_class\":\"Crossbow\",\"lines\":[{\"text\":\"Adds # to # Physical Damage\",\"tier\":1}],\"physical_dps\":700}",
                         "{\"item_class\":\"Crossbow\",\"physical_dps\":700}",
                         "{\"item_class\":\"Crossbow\",\"lines\":[{\"text\":\"Physical DPS\",\"min\":700}]}",
                         "{\"item_class\":\"Crossbow\",\"armour\":500}",
                         "{\"item_class\":\"Helmet\",\"lines\":[{\"text\":\"+80 to maximum Life\"},{\"text\":\"+30% total Elemental Resistance\",\"total\":true}],\"energy_shield\":400}",
                     })
            {
                var sw = Stopwatch.StartNew();
                var (text, error) = await tools.CallAsync("price_check_new_item", (JsonObject)JsonNode.Parse(args)!, CancellationToken.None);
                t70.Add(new JsonObject { ["args"] = args, ["ms"] = Math.Round(sw.Elapsed.TotalMilliseconds), ["error"] = error, ["answer"] = text });
            }
            await Task.Delay(800);
            report["t70"] = t70;
            report["t70_picture"] = Pic("F_price_check_new_item.png");
        }
        catch (Exception ex)
        {
            report["failed"] = ex.ToString();
            Log.Error("agent check F", "the check stopped", ex);
        }
        Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", null);
        report["ended"] = DateTime.Now.ToString("s");
        await File.WriteAllTextAsync(Path.Combine(outDir, "checkF.json"), report.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        Close();
    }
}
