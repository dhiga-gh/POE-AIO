using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Threading;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.App.Game;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 17 part H's check (Claude's check runs only: TestMode and POE2PT_AGENT_CHECK_H=1), his T85 ("Control F9 is not working" / "The app seemed to
/// basically freeze when the MCP was running" / "it feels like Haiku processed it really quickly, and then the actual running of the MCP took it longer
/// than expected"): written to data/agent-check/checkH.json, then the window closes.
/// - The window thread's stall: a probe on a thread of its own posts an empty item to the window's thread at Input priority (what his clicks and keys
///   get) every 10 ms and records how late it ran; the longest lateness during a tool is the tool's stall.
/// - The tools as Claude Code calls them: the stand-in claude (POE2PT_AGENT_STUB, a file named *stub*) calls the app's tool through the app's MCP
///   relay; Ctrl+F9 is given to the hook's own handler on a pool thread (as GameKeyboard raises it) while the window is stalled, and the time from the
///   key to the job's processes all ended, and to the panel's "Cancelled", is measured. Then the same tools called directly (as the pipe calls them).
/// - Claude Code kept open against started for each question: the stand-in's start delayed (POE2PT_STUB_START_MS), three questions each way.
/// Claude Code is never started; the mic is never opened; nothing reaches the trade site (TestMode tools plan only).
/// </summary>
public partial class MainWindow
{
    /// <summary>The window thread's lateness, measured from a thread of its own (Claude's check runs only).</summary>
    sealed class StallProbe : IDisposable
    {
        readonly Dispatcher _ui;
        readonly CancellationTokenSource _stop = new();
        readonly object _gate = new();
        double _max;
        int _over100, _count;
        long _postedAt; // Stopwatch timestamp of the probe waiting now, 0 when none waits
        long _resetAt = Stopwatch.GetTimestamp();
        readonly List<string> _stalls = [];

        public StallProbe(Dispatcher ui)
        {
            _ui = ui;
            new Thread(Loop) { IsBackground = true, Name = "Check H stall probe" }.Start();
        }

        void Loop()
        {
            while (!_stop.IsCancellationRequested)
            {
                var at = Stopwatch.GetTimestamp();
                Volatile.Write(ref _postedAt, at);
                try { _ui.InvokeAsync(() => { }, DispatcherPriority.Input).Task.Wait(_stop.Token); }
                catch (Exception) { return; }
                Volatile.Write(ref _postedAt, 0);
                var ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                lock (_gate)
                {
                    _count++;
                    if (ms > _max) _max = ms;
                    if (ms > 100) _over100++;
                    if (ms > 60 && _stalls.Count < 12) _stalls.Add($"{(at - _resetAt) * 1000.0 / Stopwatch.Frequency:0}+{ms:0}");
                }
                Thread.Sleep(10);
            }
        }

        /// <summary>How long the probe waiting now has waited (the window busy that long), 0 when none waits.</summary>
        public double PendingMs => Volatile.Read(ref _postedAt) is var at and > 0 ? Stopwatch.GetElapsedTime(at).TotalMilliseconds : 0;

        public void Reset()
        {
            lock (_gate)
            {
                (_max, _over100, _count) = (0, 0, 0);
                _stalls.Clear();
                _resetAt = Stopwatch.GetTimestamp();
            }
        }

        public (double MaxMs, int Over100, int Count) Read()
        {
            lock (_gate) return (Math.Max(_max, PendingMs), _over100, _count);
        }

        /// <summary>The stalls over 60 ms since the reset, "start ms+length ms".</summary>
        public string Stalls { get { lock (_gate) return string.Join(" ", _stalls); } }

        public void Dispose() => _stop.Cancel();
    }

    async Task AgentCheckHAsync(AgentToolRegistry tools)
    {
        if (!TestMode || _agent is not { } agent) return;
        var outDir = Paths.Data("agent-check");
        Directory.CreateDirectory(outDir);
        var report = new JsonObject { ["started"] = DateTime.Now.ToString("s"), ["keepsOpen"] = ClaudeAgent.KeepsOpen };
        var stub = Environment.GetEnvironmentVariable("POE2PT_AGENT_STUB") ?? "";
        var a = _e.Settings.Agent;
        using var probe = new StallProbe(Dispatcher);
        try
        {
            if (stub.Length == 0 || !File.Exists(stub) || !Path.GetFileName(stub).Contains("stub", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("POE2PT_AGENT_STUB must name the check's stand-in claude (a file named *stub*): the check never starts Claude Code.");
            a.ClaudePath = stub;
            Width = 1920;
            Height = 1080;
            var wait = Stopwatch.StartNew();
            // The held set (his default, Load everything at start) only when the load at start runs in this check run (POE2PT_PRELOAD_RUN=1).
            var held = Environment.GetEnvironmentVariable("POE2PT_PRELOAD_RUN") == "1";
            while ((_e.Stats is null || _e.Names is null || held && PoE2PriceTool.GameFiles.GameData.Current is null) && wait.Elapsed < TimeSpan.FromSeconds(120)) await Task.Delay(500);
            // POE2PT_AGENT_H_PARTS: the parts to run (cancel, direct, held, kept, t86, speech, names, timing, idle, th3), all when not set.
            var parts = (Environment.GetEnvironmentVariable("POE2PT_AGENT_H_PARTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            bool Part(string name) => parts.Length == 0 || parts.Contains(name);
            report["parts"] = parts.Length == 0 ? "all" : string.Join(", ", parts);
            report["listsReady"] = $"after {wait.Elapsed.TotalSeconds:0.0} s (stats {_e.Stats is not null}, names {_e.Names is not null}, game data held {PoE2PriceTool.GameFiles.GameData.Current is not null})";
            await Task.Delay(3000);
            agent.ReadKeysForCheck();
            probe.Reset();
            await Task.Delay(2000);
            var idle = probe.Read();
            report["idleBaseline"] = $"the window thread's longest stall over 2 s idle: {idle.MaxMs:0} ms ({idle.Count} probes, {idle.Over100} over 100 ms)";
            var stubStarts = Path.Combine(outDir, "stubH_starts.jsonl");
            File.Delete(stubStarts);
            Environment.SetEnvironmentVariable("POE2PT_STUB_STARTS", stubStarts);
            var stubLog = Path.Combine(outDir, "stubH_calls.jsonl");
            File.Delete(stubLog);
            Environment.SetEnvironmentVariable("POE2PT_STUB_LOG", stubLog);

            // ---- 1. Ctrl+F9 during his T85 tool (the Compendium's first open), the stand-in calling it through the relay ----
            // POE2PT_AGENT_H_FIRST=modifiers: the first open lands on the Modifiers sub-tab (the page's own first sub-tab) instead of his campaign ask.
            var ogham = Environment.GetEnvironmentVariable("POE2PT_AGENT_H_FIRST") == "modifiers"
                ? "{\"section\":\"modifiers\"}" : "{\"section\":\"campaign\",\"pick\":\"Ogham Village\"}";
            report["firstOpen"] = ogham + (PoE2PriceTool.GameFiles.GameData.Current is not null ? ", the held set (made at the start)" : ", no held set (read at the open)");
            if (Part("cancel")) report["cancel_firstOpen"] = await CancelDuringToolAsync(agent, probe, "open_compendium", ogham,
                "Can you pull me up the settings for Ogham Village in the compendium?", "H_panel_cancel_firstOpen.png");
            // ---- 2. the same ask answered (no cancel): the question's time, the tool's, the stall ----
            if (Part("cancel")) report["asked_secondOpen"] = await AskWithToolAsync(agent, probe, "open_compendium", ogham, "Pull up Ogham Village in the compendium.");

            // ---- 3. the tools called directly, as the pipe calls them (a pool thread): each one's time and the window's longest stall ----
            var direct = new JsonArray();
            if (Part("direct"))
            foreach (var (name, args) in new (string, string)[]
                     {
                         ("open_compendium", "{\"section\":\"modifiers\",\"group\":\"Rings\",\"search\":\"physical\",\"pick\":\"Physical Damage\"}"),
                         ("open_compendium", "{\"section\":\"modifiers\",\"group\":\"Body Armours\"}"),
                         ("open_compendium", "{\"section\":\"uniques\",\"search\":\"kulemak\"}"),
                         ("open_compendium", "{\"section\":\"skills\",\"search\":\"fireball\",\"pick\":\"Fireball\"}"),
                         ("open_compendium", "{\"section\":\"skills\",\"group\":\"Bows\"}"),
                         ("open_compendium", "{\"section\":\"campaign\",\"act\":3,\"pick\":\"Grellwood\"}"),
                         ("switch_tab", "{\"page\":\"price_check\"}"), ("switch_tab", "{\"page\":\"item_search\"}"), ("switch_tab", "{\"page\":\"stash_tabs\"}"),
                         ("switch_tab", "{\"page\":\"crafting_bases\"}"), ("switch_tab", "{\"page\":\"price_monitor\"}"), ("switch_tab", "{\"page\":\"compendium\"}"),
                         ("compendium_search", "{\"kind\":\"modifiers\",\"text\":\"physical damage\",\"item_class\":\"Spears\",\"limit\":5}"),
                         ("compendium_search", "{\"kind\":\"uniques\",\"text\":\"kulemak\",\"limit\":2}"),
                         ("prices_and_meters", "{}"), ("settings_get", "{}"), ("monitor_status", "{}"), ("recent_checks", "{\"count\":5}"),
                         ("price_check_new_item", "{\"item_class\":\"Crossbow\",\"lines\":[{\"text\":\"Adds # to # Physical Damage\",\"tier\":1}],\"physical_dps\":700}"),
                         ("item_search", "{\"item_class\":\"Ring\",\"rarity\":\"rare\",\"lines\":[{\"text\":\"Adds # to # Physical Damage to Attacks\",\"tier\":1}]}"),
                         ("price_check", "{\"source\":\"recent\"}"),
                     })
            {
                probe.Reset();
                var sw = Stopwatch.StartNew();
                var (text, error) = await Task.Run(() => tools.CallAsync(name, (JsonObject)JsonNode.Parse(args)!, CancellationToken.None));
                var ms = sw.Elapsed.TotalMilliseconds;
                await Task.Delay(400); // the layout and drawing after the answer count too
                var s = probe.Read();
                direct.Add($"{name} {args}: {ms:0} ms, the window's longest stall {s.MaxMs:0} ms ({s.Over100} probes over 100 ms; {probe.Stalls}){(error ? " ERROR" : "")}: " +
                           (text.Length > 160 ? text[..160] + "..." : text));
            }
            report["direct"] = direct;

            // ---- 3b. (12-11) open_compendium's new sections - keywords, regex, skill_tree, filterblade (POE2PT_AGENT_H_PARTS=tabs31) ----
            if (Part("tabs31"))
            {
                var tabs = new JsonArray();
                foreach (var args in new[]
                         {
                             "{\"section\":\"keywords\",\"pick\":\"Blood-Soaked\"}", "{\"section\":\"keywords\",\"search\":\"stance\"}",
                             "{\"section\":\"regex\",\"pick\":\"movement speed boots\"}", "{\"section\":\"regex\",\"pick\":\"no such regex\"}",
                             "{\"section\":\"skill_tree\"}", "{\"section\":\"filterblade\",\"search\":\"x\"}", "{\"section\":\"bogus\"}",
                         })
                {
                    var (text, error) = await Task.Run(() => tools.CallAsync("open_compendium", (JsonObject)JsonNode.Parse(args)!, CancellationToken.None));
                    await Task.Delay(400);
                    tabs.Add($"{args}: {(error ? "ERROR " : "")}{text}");
                }
                report["tabs31"] = tabs;
            }

            // ---- 4. Ctrl+F9 while the window is held 3 s (his PC's freeze simulated: this PC's longest tool stall is under 1 s), the old route (to the
            //         window's thread, as before part H) and the new one (OnKeyDown), each twice ----
            var heldWindow = new JsonObject();
            if (Part("held"))
                for (var round = 1; round <= 2; round++)
                    foreach (var oldRoute in new[] { true, false })
                        heldWindow[$"{(oldRoute ? "oldRoute" : "newRoute")}_{round}"] = await CancelWhileWindowHeldAsync(agent, oldRoute, 3000);
            report["cancel_windowHeld3s"] = heldWindow;

            // ---- 5. Claude Code kept open against started for each question (the stand-in's start delayed) ----
            if (Part("kept"))
            {
            var startMs = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_AGENT_H_START_MS"), out var sm) ? sm : 4000;
            Environment.SetEnvironmentVariable("POE2PT_STUB_START_MS", startMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "answer");
            var kept = new JsonObject { ["stubStartDelay"] = $"{startMs} ms (the stand-in waits that long before its first init line, once per process)" };
            foreach (var keep in new[] { true, false })
            {
                ClaudeAgent.KeepOpenForCheck = keep;
                agent.EndClaudeForCheck();
                var startsBefore = File.Exists(stubStarts) ? File.ReadAllLines(stubStarts).Count(l => l.Contains("\"mode\"", StringComparison.Ordinal)) : 0;
                var times = new JsonArray();
                double total = 0;
                for (var i = 1; i <= 3; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var turn = await agent.AskTextForCheckAsync($"What is a divine worth in exalts? (question {i})");
                    total += sw.Elapsed.TotalSeconds;
                    times.Add($"question {i}: {sw.Elapsed.TotalSeconds:0.00} s - {turn.Answer}{turn.Error}");
                }
                var starts = (File.Exists(stubStarts) ? File.ReadAllLines(stubStarts).Count(l => l.Contains("\"mode\"", StringComparison.Ordinal)) : 0) - startsBefore;
                kept[keep ? "keptOpen" : "startedEachTime"] = new JsonObject
                {
                    ["questions"] = times, ["average"] = $"{total / 3:0.00} s a question", ["processStarts"] = starts,
                    ["available"] = keep && !ClaudeAgent.KeepsOpen ? "this build has no kept-open Claude Code: started each time" : null,
                };
            }
            ClaudeAgent.KeepOpenForCheck = true;
            Environment.SetEnvironmentVariable("POE2PT_STUB_START_MS", null);
            kept["logLines"] = new JsonArray([.. AgentTools.TailLines(Paths.Data("log.txt"), 300, 2_000_000)
                .Where(l => l.Contains("started in", StringComparison.Ordinal) || l.Contains("Claude Code kept open", StringComparison.Ordinal)).TakeLast(8).Select(l => (JsonNode)l)]);
            report["keptOpen"] = kept;
            agent.EndClaudeForCheck();
            }

            // ---- 6. T86: Claude Code started with the app, against started by the first question (the WAV read by Whisper, then the answer) ----
            if (Part("t86") && Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK_WAV") is { Length: > 0 } wav && File.Exists(wav))
            {
                var t86Delay = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_AGENT_H_T86_START_MS"), out var td) ? td : 8000;
                Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "answer");
                Environment.SetEnvironmentVariable("POE2PT_STUB_NO_HANDOFF", "1"); // the quick model answers (a hand-over is the item-search model's start, measured apart)
                Environment.SetEnvironmentVariable("POE2PT_STUB_START_MS", t86Delay.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var samples = ReadWav(wav);
                var t86 = new JsonObject { ["stubStartDelay"] = $"{t86Delay} ms (the lead's cold start measured 8.1 s; his log 16.7 s)" };
                await agent.AnswerAsync(samples, "the check's WAV", Stopwatch.StartNew(), askClaude: false); // Whisper loaded first: not what is compared
                for (var round = 1; round <= 2; round++)
                    foreach (var early in new[] { false, true })
                    {
                        agent.EndClaudeForCheck();
                        string? startLine = null;
                        if (early)
                        {
                            probe.Reset();
                            var sw0 = Stopwatch.StartNew();
                            AgentMode.WarmInCheck = true;
                            var ok = await agent.StartWithAppForCheck();
                            AgentMode.WarmInCheck = false; // no warm start after the question (it would race the next round's end)
                            var startedAfter = sw0.Elapsed.TotalSeconds;
                            await Task.Delay(t86Delay + 2000); // he asks after Claude Code's start has ended
                            var st = probe.Read();
                            startLine = $"started with the app: {ok} after {startedAfter:0.0} s (the lists, 5 s, the sign-in asked); the window's longest stall from the " +
                                        $"start through the wait: {st.MaxMs:0} ms ({st.Over100} probes over 100 ms)";
                        }
                        var sw = Stopwatch.StartNew();
                        var turn = await agent.AnswerAsync(samples, "the check's WAV", Stopwatch.StartNew(), askClaude: true);
                        t86[$"{(early ? "startedWithTheApp" : "startedByTheQuestion")}_{round}"] = (startLine is null ? "" : startLine + "; ") +
                            $"the WAV's end to the answer {sw.Elapsed.TotalSeconds:0.00} s (Whisper's read {turn.Transcribe.TotalSeconds:0.00} s, the answer " +
                            $"{turn.TextToAnswer.TotalSeconds:0.00} s): \"{turn.Heard}\" -> {turn.Answer}{turn.Error}";
                    }
                agent.EndClaudeForCheck();
                Environment.SetEnvironmentVariable("POE2PT_STUB_START_MS", null);
                Environment.SetEnvironmentVariable("POE2PT_STUB_NO_HANDOFF", null);
                t86["relayAtStart"] = new JsonArray([.. (File.Exists(stubStarts) ? File.ReadAllLines(stubStarts) : []).Where(l => l.Contains("relayListed", StringComparison.Ordinal)).TakeLast(3).Select(l => (JsonNode)l)]);
                t86["logLines"] = new JsonArray([.. AgentTools.TailLines(Paths.Data("log.txt"), 300, 2_000_000)
                    .Where(l => l.Contains("started in", StringComparison.Ordinal) || l.Contains("ahead of", StringComparison.Ordinal) || l.Contains("kept open ended", StringComparison.Ordinal))
                    .TakeLast(12).Select(l => (JsonNode)l)]);
                report["t86"] = t86;
            }
            else report["t86"] = "no POE2PT_AGENT_CHECK_WAV: not measured";

            // ---- 7. T85 B, his first press (5.8 s heard, 5.0 s cut, 0.8 s read in 24.36 s, no words): the mic's speech test and the trim's ----
            if (Part("speech") && Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK_WAV") is { Length: > 0 } wav7 && File.Exists(wav7))
                report["b_speechTest"] = await SpeechTestForCheckAsync(agent, ReadWav(wav7));

            // ---- 8. T87: misheard names through the real tools (the stand-in through the relay, then directly) ----
            if (Part("names")) report["t87_names"] = await NamesForCheckAsync(agent, tools, stubLog);

            // ---- 9. agent-tool-timing: each step of a tool call through the relay (the log line his app writes too) ----
            if (Part("timing"))
            {
                var timing = new JsonArray();
                foreach (var (tool, args) in new[]
                         {
                             ("switch_tab", "{\"page\":\"price_check\"}"), ("open_compendium", "{\"section\":\"campaign\",\"pick\":\"Deshar\"}"),
                             ("switch_tab", "{\"page\":\"crafting_bases\"}"), ("open_compendium", "{\"section\":\"skills\",\"group\":\"Bows\"}"),
                             ("switch_tab", "{\"page\":\"item_search\"}"), ("open_compendium", "{\"section\":\"modifiers\",\"group\":\"Body Armours\"}"),
                         })
                {
                    var asked = await AskWithToolAsync(agent, probe, tool, args, "Show it.");
                    await Task.Delay(2500); // the timing line is written at the first frame after the answer
                    timing.Add($"{tool} {args}: question {asked["question"]?.GetValue<string>()[..12]}; {AgentToolTiming.LastForCheck}");
                }
                report["toolTiming"] = timing;
            }

            // ---- 10. round 17 H2: (d) agent-start-low-priority - the started-ahead stand-in and its relay, idle and answering; (e) the idle restart
            //          (shortened by POE2PT_AGENT_H_IDLE_MS) waits while a question runs ----
            if (Part("idle")) report["h2_priorityAndIdle"] = await PriorityAndIdleForCheckAsync(agent);

            // ---- 11. round 17 TH3: cancel then ask, three rounds, and a fourth whose restart gives no init line (the start watchdog) ----
            if (Part("th3")) report["th3_cancelThenAsk"] = await CancelThenAskForCheckAsync(agent, stubLog);
        }
        catch (Exception ex)
        {
            report["failed"] = ex.ToString();
            Log.Error("agent check H", "the check stopped", ex);
        }
        AgentToolRegistry.CallForCheck = null;
        AgentMode.WarmInCheck = false;
        ClaudeAgent.IdleEndForCheck = null;
        foreach (var v in new[] { "POE2PT_STUB_MODE", "POE2PT_STUB_TOOL", "POE2PT_STUB_ARGS", "POE2PT_STUB_PIDS", "POE2PT_STUB_STARTS", "POE2PT_STUB_LOG", "POE2PT_STUB_START_MS", "POE2PT_STUB_NO_HANDOFF", "POE2PT_STUB_ANSWER_MS" })
            Environment.SetEnvironmentVariable(v, null);
        report["ended"] = DateTime.Now.ToString("s");
        await File.WriteAllTextAsync(Path.Combine(outDir, "checkH.json"), report.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        Close();
    }

    /// <summary>
    /// T85 B: crossbow.wav at 0, -15 and -25 dB, alone and after a loud 0.3 s start (a tone at about 0.14 RMS standing for a click or the mic's
    /// opening), then 6 s of a quiet room: the mic's own test (SpeechEnd fed in 100 ms buffers, as NAudio gives them) - whether it heard speech, its last
    /// loud frame, when and why it ended - against the trim's cut, and the read (with agent-untrimmed-retry). Then the first read after the model's load
    /// against the second, for the whole question and for a 0.8 s piece.
    /// </summary>
    async Task<JsonObject> SpeechTestForCheckAsync(AgentMode agent, float[] speech)
    {
        var result = new JsonObject();
        var rng = new Random(17);
        float[] Quiet(double s) => [.. Enumerable.Range(0, (int)(s * AgentMic.SampleRate)).Select(_ => (float)((rng.NextDouble() - 0.5) * 0.002))];
        float[] Loud() => [.. Enumerable.Range(0, AgentMic.SampleRate * 3 / 10).Select(i => (float)(0.2 * Math.Sin(i * 0.3)))];
        static double Rms(ReadOnlySpan<float> s) { double sum = 0; foreach (var x in s) sum += x * (double)x; return Math.Sqrt(sum / Math.Max(1, s.Length)); }
        var frame = AgentMic.SampleRate * 30 / 1000;
        var loudest = Enumerable.Range(0, speech.Length / frame).Select(i => Rms(speech.AsSpan(i * frame, frame))).OrderDescending().ToList();
        result["wavLevel"] = $"crossbow.wav's 30 ms frames: the loudest {loudest[0]:0.000} RMS, the median of its louder half {loudest[loudest.Count / 4]:0.000}; " +
                             $"speech is a frame {SpeechEnd.AboveRoom}x the room's level (the quietest frame of the last {SpeechEnd.RoomWindow} s, at least {SpeechEnd.QuietestRoom} RMS: mic-level-from-room)";
        var speechEnd = (Enumerable.Range(0, speech.Length / frame).LastOrDefault(i => Rms(speech.AsSpan(i * frame, frame)) > 0.01) + 1) * frame / (double)AgentMic.SampleRate;
        var cases = new JsonArray();
        foreach (var db in new[] { 0, -15, -25 })
            foreach (var start in new[] { false, true })
            {
                var g = (float)Math.Pow(10, db / 20.0);
                float[] said = [.. (start ? Loud() : []), .. Quiet(0.2), .. speech.Select(x => x * g), .. Quiet(6)];
                var mic = new SpeechEnd();
                string? why = null;
                var at = 0;
                for (; at < said.Length && why is null; at += 1600) why = mic.Feed(said.AsSpan(at, Math.Min(1600, said.Length - at)));
                var recorded = said[..Math.Min(at, said.Length)];
                var (trimmed, cut) = SpeechEnd.TrimTrailingSilence(recorded);
                var read = await agent.AnswerAsync(recorded, "the check", Stopwatch.StartNew(), askClaude: false);
                cases.Add($"{db} dB{(start ? ", after a loud 0.3 s start" : "")}: the mic heard speech {mic.HeardSpeech}, its last loud frame at {mic.LastLoudEnd:0.00} s, " +
                          $"it ended at {recorded.Length / (double)AgentMic.SampleRate:0.0} s ({why ?? "the recording's end"}); the trim cut {cut:0.00} s and kept " +
                          $"{trimmed.Length / (double)AgentMic.SampleRate:0.00} s; read {agent.LastReadAs} in {read.Transcribe.TotalSeconds:0.00} s: \"{read.Heard}\"{(read.Error is { } e ? " ERROR " + e : "")}");
            }
        // His pattern: a quiet room, his first 0.3 s of speech at the WAV's level, the rest at -25 dB (under the speech level), then the quiet room.
        {
            var firstLoud = Enumerable.Range(0, speech.Length / frame).FirstOrDefault(i => Rms(speech.AsSpan(i * frame, frame)) > 0.048) * frame; // 0.048: part H's own pick (4x the old fixed 0.012)
            var loudTo = Math.Min(speech.Length, firstLoud + AgentMic.SampleRate * 3 / 10);
            var g = (float)Math.Pow(10, -25 / 20.0);
            float[] said = [.. Quiet(0.5), .. speech[..loudTo], .. speech[loudTo..].Select(x => x * g), .. Quiet(6)];
            var mic = new SpeechEnd();
            string? why = null;
            var at = 0;
            for (; at < said.Length && why is null; at += 1600) why = mic.Feed(said.AsSpan(at, Math.Min(1600, said.Length - at)));
            var recorded = said[..Math.Min(at, said.Length)];
            var (trimmed, cut) = SpeechEnd.TrimTrailingSilence(recorded);
            var read = await agent.AnswerAsync(recorded, "the check", Stopwatch.StartNew(), askClaude: false);
            cases.Add($"his pattern (0.5 s quiet, 0.3 s of speech at 0 dB, the rest at -25 dB): the mic heard speech {mic.HeardSpeech}, its last loud frame at " +
                      $"{mic.LastLoudEnd:0.00} s, it ended at {recorded.Length / (double)AgentMic.SampleRate:0.0} s ({why ?? "the recording's end"}); the trim cut {cut:0.00} s " +
                      $"and kept {trimmed.Length / (double)AgentMic.SampleRate:0.00} s; read {agent.LastReadAs} in {read.Transcribe.TotalSeconds:0.00} s: \"{read.Heard}\"" +
                      $"; the room's level at the end {mic.RoomLevel:0.00000} RMS; the WAV's speech ends at {0.5 + speechEnd:0.00} s (its last 30 ms frame over 0.01 RMS at full level), " +
                      $"the mic ended {recorded.Length / (double)AgentMic.SampleRate - (0.5 + speechEnd):0.00} s after it" +
                      (read.Error is { } e ? " ERROR " + e : ""));
        }
        // Round 17 H2 (mic-level-from-room): (b) speech then true silence, (c) speech then a steady room noise - the mic should stop 5.5 s after the
        // speech and never run to the longest a question can be (60 s); 62 s of each after the speech, so a mic that never stops shows it.
        {
            float[] Zeros(double sec) => new float[(int)(sec * AgentMic.SampleRate)];
            float[] Hum(double sec, double rmsLevel, int offset) => [.. Enumerable.Range(offset, (int)(sec * AgentMic.SampleRate)).Select(i => (float)(rmsLevel * Math.Sqrt(2) * Math.Sin(2 * Math.PI * 100 * i / AgentMic.SampleRate)))];
            float[] Noise(double sec, double rmsLevel) => [.. Enumerable.Range(0, (int)(sec * AgentMic.SampleRate)).Select(_ => (float)((rng.NextDouble() * 2 - 1) * rmsLevel * Math.Sqrt(3)))];
            static float[] Mix(float[] a, float[] b) => [.. a.Select((x, i) => x + (i < b.Length ? b[i] : 0f))];
            var lead = 0.5;
            var total = lead + speech.Length / (double)AgentMic.SampleRate + 62;
            foreach (var (label, said) in new (string, float[])[]
                     {
                         ("(b) speech then true silence (digital zeros before and after)", [.. Zeros(lead), .. speech, .. Zeros(62)]),
                         ("(c) a 100 Hz hum at 0.02 RMS (-34 dBFS, over the old fixed 0.012) before, under and after the speech", Mix([.. Zeros(lead), .. speech, .. Zeros(62)], Hum(total, 0.02, 0))),
                         ("(c) a steady noise at 0.01 RMS (-40 dBFS) before, under and after the speech", Mix([.. Zeros(lead), .. speech, .. Zeros(62)], Noise(total, 0.01))),
                         ("(c) a quiet room, then a 100 Hz hum at 0.02 RMS starting at the speech's end (a fan coming on)",
                             [.. Quiet(lead), .. speech[..((int)(speechEnd * AgentMic.SampleRate))], .. Mix(speech[((int)(speechEnd * AgentMic.SampleRate))..], Hum(62, 0.02, 0)), .. Hum(62, 0.02, speech.Length - (int)(speechEnd * AgentMic.SampleRate))]),
                     })
            {
                var mic = new SpeechEnd();
                string? why = null;
                var at = 0;
                for (; at < said.Length && why is null; at += 1600) why = mic.Feed(said.AsSpan(at, Math.Min(1600, said.Length - at)));
                var recorded = said[..Math.Min(at, said.Length)];
                var endedAt = recorded.Length / (double)AgentMic.SampleRate;
                var (trimmed, cut) = SpeechEnd.TrimTrailingSilence(recorded);
                var read = await agent.AnswerAsync(recorded, "the check", Stopwatch.StartNew(), askClaude: false);
                cases.Add($"{label}: the mic heard speech {mic.HeardSpeech}, its last loud frame at {mic.LastLoudEnd:0.00} s, it ended at {endedAt:0.0} s ({why ?? "the recording's end"}), " +
                          $"{endedAt - (lead + speechEnd):0.00} s after the speech's end at {lead + speechEnd:0.00} s; the room's level at the end {mic.RoomLevel:0.00000} RMS; the trim cut " +
                          $"{cut:0.00} s and kept {trimmed.Length / (double)AgentMic.SampleRate:0.00} s; read {agent.LastReadAs} in {read.Transcribe.TotalSeconds:0.00} s: \"{read.Heard}\"" +
                          (read.Error is { } e ? " ERROR " + e : ""));
            }
        }
        // A short question (its first 2.5 s, then the quiet room until the mic stops): read untrimmed by agent-untrimmed-when-mostly-cut, against
        // the same audio as the trim would have cut it (read as given) - what the rule costs a short question.
        {
            float[] said = [.. Quiet(0.3), .. speech[..Math.Min(speech.Length, (int)(2.5 * AgentMic.SampleRate))], .. Quiet(6)];
            var mic = new SpeechEnd();
            string? why = null;
            var at = 0;
            for (; at < said.Length && why is null; at += 1600) why = mic.Feed(said.AsSpan(at, Math.Min(1600, said.Length - at)));
            var recorded = said[..Math.Min(at, said.Length)];
            var (trimmed, cut) = SpeechEnd.TrimTrailingSilence(recorded);
            var whole = await agent.AnswerAsync(recorded, "the check", Stopwatch.StartNew(), askClaude: false);
            var wholeAs = agent.LastReadAs;
            var asCut = await agent.AnswerAsync(trimmed, "the check", Stopwatch.StartNew(), askClaude: false, trim: false);
            cases.Add($"a short question ({recorded.Length / (double)AgentMic.SampleRate:0.0} s heard, the trim would cut {cut:0.00} s): read {wholeAs} in " +
                      $"{whole.Transcribe.TotalSeconds:0.00} s \"{whole.Heard}\"; as the trim would have cut it ({trimmed.Length / (double)AgentMic.SampleRate:0.00} s) in " +
                      $"{asCut.Transcribe.TotalSeconds:0.00} s \"{asCut.Heard}\"");
        }
        // agent-whisper-hints-current-act: the hints when he is in an act-2 zone (a check has no game log), and the question read with them.
        AgentMode.AreaForCheck = "G2_1";
        var hinted = await agent.AnswerAsync(speech, "the check", Stopwatch.StartNew(), askClaude: false);
        result["hintsInAct2"] = $"read in {hinted.Transcribe.TotalSeconds:0.00} s: \"{hinted.Heard}\"; the hints begin: {agent.LastPromptForCheck[..Math.Min(420, agent.LastPromptForCheck.Length)]}";
        AgentMode.AreaForCheck = null;
        result["cases"] = cases;
        result["retryLines"] = new JsonArray([.. AgentTools.TailLines(Paths.Data("log.txt"), 200, 2_000_000)
            .Where(l => l.Contains("untrimmed", StringComparison.Ordinal)).TakeLast(6).Select(l => (JsonNode)l)]);
        // The first read after the model's load against the second (his 0.8 s read took 24.36 s; his earlier first reads after a load took 5.0-5.3 s).
        var piece = speech[..Math.Min(speech.Length, (int)(0.8 * AgentMic.SampleRate))];
        var reads = new JsonArray();
        foreach (var (label, samples) in new[] { ("the whole question", speech), ("a 0.8 s piece", piece) })
        {
            agent.Whisper.UnloadForCheck();
            if (agent.PreloadForCheck() is { } preload) await preload;
            for (var i = 1; i <= 2; i++)
            {
                var r = await agent.AnswerAsync(samples, "the check", Stopwatch.StartNew(), askClaude: false, trim: false);
                reads.Add($"{label}, read {i} after the load: {r.Transcribe.TotalSeconds:0.00} s ({agent.Whisper.LastRead?.CpuBusy:0}% PC busy): \"{r.Heard}\"");
            }
        }
        result["firstReadAfterLoad"] = reads;
        return result;
    }

    /// <summary>Each process in the agent's job now (the kept-open Claude Code's tree when no other question runs): id, name, priority class.</summary>
    static string JobTreeForCheck()
    {
        var parts = new List<string>();
        foreach (var id in AgentJob.ProcessIdsForCheck())
        {
            try { using var p = Process.GetProcessById(id); parts.Add($"{id} {p.ProcessName} {p.PriorityClass}"); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { parts.Add($"{id} (ended)"); }
        }
        return parts.Count == 0 ? "no process in the job" : string.Join("; ", parts);
    }

    /// <summary>
    /// Round 17 H2: (d) the stand-in started with the app (agent-start-low-priority): its tree's priority classes idle, then while it answers a slow
    /// question (agent-normal-while-answering: normal then), and after a quick answer (below normal again); (e) with the idle end shortened to
    /// POE2PT_AGENT_H_IDLE_MS (4 s when not set), the slow question
    /// held for 2.5 idle ends - the kept-open process must stay the same - then cancelled; then no question for 2.5 idle ends - an idle restart must
    /// come, its tree below normal too.
    /// </summary>
    async Task<JsonObject> PriorityAndIdleForCheckAsync(AgentMode agent)
    {
        var r = new JsonObject();
        var idleMs = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_AGENT_H_IDLE_MS"), out var im) && im > 0 ? im : 4000;
        var pidFile = Path.Combine(Paths.Data("agent-check"), "stubH2_pids.txt");
        File.Delete(pidFile);
        agent.EndClaudeForCheck();
        await Task.Delay(1500);
        ClaudeAgent.IdleEndForCheck = TimeSpan.FromMilliseconds(idleMs);
        // The stand-in reads its mode at its start: slow (a question answered after 120 s, a child of its own started for it).
        Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "slow");
        Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", pidFile);
        Environment.SetEnvironmentVariable("POE2PT_STUB_START_MS", null);
        AgentMode.WarmInCheck = true;
        try
        {
            r["idleEnd"] = $"{idleMs} ms (ClaudeAgent.IdleEndForCheck; his app: 60 min)";
            var sw = Stopwatch.StartNew();
            var ok = await agent.StartWithAppForCheck();
            await Task.Delay(2000); // the relay started and its tools listed
            var a = agent.KeptClaudeForCheck;
            r["d_startedWithTheApp"] = $"started {ok} after {sw.Elapsed.TotalSeconds:0.0} s, kept-open {a?.Pid} (ahead {a?.Prestarted}); the job: {JobTreeForCheck()}";

            // (d) while answering, (e) the restart put off: the slow question on the started-ahead process.
            var asking = agent.AskTextForCheckAsync("Price my whole stash, every tab.");
            var w = Stopwatch.StartNew();
            while (!File.Exists(pidFile) && w.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(50);
            await Task.Delay(300);
            r["d_whileAnswering"] = $"the stand-in's pids {(File.Exists(pidFile) ? File.ReadAllText(pidFile) : "none written")}; the job: {JobTreeForCheck()}";
            var held = Stopwatch.StartNew();
            var seen = new List<string>();
            while (held.Elapsed.TotalMilliseconds < idleMs * 2.5)
            {
                var k = agent.KeptClaudeForCheck;
                var label = k is { } kk ? kk.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";
                if (seen.Count == 0 || seen[^1] != label) seen.Add(label);
                await Task.Delay(200);
            }
            r["e_duringTheQuestion"] = $"held {held.Elapsed.TotalSeconds:0.0} s ({held.Elapsed.TotalMilliseconds / idleMs:0.0} idle ends): the kept-open process seen {string.Join(" -> ", seen)} " +
                                       $"({(seen.Count == 1 && seen[0] == a?.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) ? "the same, never restarted" : "CHANGED")})";
            agent.CancelForCheck();
            var turn = await asking;
            r["e_questionEnded"] = turn.CancelledWhile is { } cw ? $"cancelled while {cw}" : $"NOT CANCELLED ({turn.Answer}{turn.Error})";

            // (e) no question: the idle restart comes (and keeps coming, one each idle end).
            var after = agent.KeptClaudeForCheck;
            var quiet = Stopwatch.StartNew();
            var restarts = new List<string>();
            var last = after?.Pid;
            string? tree = null;
            while (quiet.Elapsed.TotalMilliseconds < idleMs * 2.5 + 3000)
            {
                var k = agent.KeptClaudeForCheck;
                if (k is { } kk && kk.Pid != last)
                {
                    restarts.Add($"{kk.Pid} at {quiet.Elapsed.TotalSeconds:0.0} s (ahead {kk.Prestarted})");
                    last = kk.Pid;
                    await Task.Delay(1500); // its relay started
                    tree ??= JobTreeForCheck();
                }
                await Task.Delay(100);
            }
            r["e_noQuestion"] = $"after the question {after?.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none open"}; then over {quiet.Elapsed.TotalSeconds:0.0} s with no question: " +
                                (restarts.Count == 0 ? "NO RESTART" : string.Join(", ", restarts));
            r["d_restartedInTheBackground"] = tree ?? "no restart seen";

            // agent-normal-while-answering (the lead's edit): a question answered on a started-ahead process, then its tree below normal again while it
            // waits. The stand-in reads its mode at its start, so the next idle restart is waited for in "answer" mode.
            Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "answer");
            var waitNew = Stopwatch.StartNew();
            var before = agent.KeptClaudeForCheck?.Pid;
            while (agent.KeptClaudeForCheck?.Pid == before && waitNew.Elapsed.TotalMilliseconds < idleMs * 2 + 3000) await Task.Delay(100);
            await Task.Delay(1500); // its relay started
            var onPid = agent.KeptClaudeForCheck?.Pid;
            var quick = await agent.AskTextForCheckAsync("What is a divine orb worth?");
            r["d_afterAnAnswer"] = $"asked on {onPid} (a restart in answer mode), {(quick.Error is { } qe ? "error: " + qe : "answered")}; then the job: {JobTreeForCheck()}";
        }
        finally
        {
            AgentMode.WarmInCheck = false;
            await Task.Delay(idleMs + 1500); // the idle end armed now comes and ends it, with no restart (WarmInCheck off)
            ClaudeAgent.IdleEndForCheck = null;
            agent.EndClaudeForCheck();
            Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", null);
            Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", null);
        }
        r["logLines"] = new JsonArray([.. AgentTools.TailLines(Paths.Data("log.txt"), 300, 2_000_000)
            .Where(l => l.Contains("kept open ended", StringComparison.Ordinal) || l.Contains("ahead of", StringComparison.Ordinal) || l.Contains("priority", StringComparison.Ordinal))
            .TakeLast(14).Select(l => (JsonNode)l)]);
        return r;
    }

    /// <summary>Round 17 TH3's check: the log written since <paramref name="from"/> (its length then), read shared.</summary>
    static string LogSinceForCheck(long from)
    {
        try
        {
            using var fs = new FileStream(Paths.Data("log.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < from) from = 0;
            fs.Seek(from, SeekOrigin.Begin);
            using var sr = new StreamReader(fs);
            return sr.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    static long LogLengthForCheck()
    {
        try { return new FileInfo(Paths.Data("log.txt")).Length; }
        catch (IOException) { return 0; }
    }

    /// <summary>The priority class of one process ("ended" when it is gone).</summary>
    static string PriorityOfForCheck(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.PriorityClass.ToString(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return "ended"; }
    }

    /// <summary>
    /// Round 17 TH3 (his 14:17-14:20 log; his decision 12-07 21:25 UTC: "Okay, let's make it just 30 idle minutes then, not a cancel as well." / "To be
    /// honest, I'd rather be 60 idle minutes."), under the run's processor load (the app and one busy loop on one core, started by the run script):
    /// A. cancel then ask, three times, on ONE Claude Code (the stand-in started ahead): a slow answer ([slowtool], [slowtext], [slowtool]) cancelled by
    ///    Ctrl+F9 through the hook's handler, then a plain question - each question's pid and session (the stand-in's log), Ctrl+F9 to the panel's
    ///    Cancelled, the interrupt to its control_response, the next question's init and answer; EndAll calls and job refusals counted.
    /// B. the fallback once: the stand-in ignores the interrupt and makes one more tool call (switch_tab to stash_tabs) - refused, the page unchanged.
    /// C. the 60-minute restart shortened (IdleEndForCheck 4 s), three times: each restart in the job, its tree while it answers, its init and answer.
    /// D. the start watchdog: the started-ahead stand-in in noinit mode - its stop at 20 s, the question answered on a new process.
    /// </summary>
    async Task<JsonObject> CancelThenAskForCheckAsync(AgentMode agent, string stubLog)
    {
        var r = new JsonObject();
        var from = LogLengthForCheck();
        var endAllBefore = AgentJob.EndAllCountForCheck;
        Environment.SetEnvironmentVariable("POE2PT_STUB_START_MS", null);
        Environment.SetEnvironmentVariable("POE2PT_STUB_NO_HANDOFF", "1");
        Environment.SetEnvironmentVariable("POE2PT_STUB_ANSWER_MS", null);
        Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "answer");
        Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", null);
        ClaudeAgent.KeepOpenForCheck = true;
        AgentMode.WarmInCheck = true;
        string[] StubLines() => File.Exists(stubLog) ? File.ReadAllLines(stubLog) : [];
        JsonNode? StubLineFor(string marker) => StubLines().Where(l => l.Contains(marker, StringComparison.Ordinal) && l.Contains("\"question\"", StringComparison.Ordinal))
            .Select(l => JsonNode.Parse(l)).LastOrDefault();
        string Who(string marker) => StubLineFor(marker) is { } n ? $"pid {n["pid"]}, session {n["session"]}" : "NOT ASKED (no stand-in line)";
        var ctrlF9 = new GameKeyEvent(Key.F9, KeyInterop.VirtualKeyFromKey(Key.F9), true, false, ModifierKeys.Control, false, 0);
        static string LastStartLine(string text) => text.Split('\n').LastOrDefault(l => l.Contains("started in", StringComparison.Ordinal))?.Trim() ?? "-";
        try
        {
            agent.EndClaudeForCheck(); // an earlier part's stand-in (another mode) is not reused
            await Task.Delay(500);
            r["startedAhead"] = await agent.StartWithAppForCheck(); // the stand-in's sign-in asked, one started ahead (WarmInCheck)
            await Task.Delay(1500);
            r["A_process"] = $"{agent.KeptClaudeForCheck?.Pid} (ahead {agent.KeptClaudeForCheck?.Prestarted}); the job: {JobTreeForCheck()}";
            // ---- A ----
            var a = new JsonObject();
            var pids = new HashSet<string>();
            for (var round = 1; round <= 3; round++)
            {
                var line = new JsonObject();
                var kind = round == 2 ? "[slowtext]" : "[slowtool]";
                var mark = $"th3-A{round}c";
                var roundFrom = LogLengthForCheck();
                ClaudeAgent.LastInterruptForCheck = null;
                var asking = agent.AskTextForCheckAsync($"Tell me to the Shark Compendium. {kind} ({mark})");
                var w = Stopwatch.StartNew();
                while (StubLineFor(mark) is null && w.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(50);
                await Task.Delay(700); // it answers now (the tool waiting, or the text streaming)
                var key = Stopwatch.StartNew();
                await Task.Run(() => agent.HookKeyForCheck(ctrlF9)); // the hook's handler on a pool thread, as GameKeyboard raises it
                var cancelled = await asking;
                var toPanel = key.Elapsed.TotalMilliseconds;
                var iw = Stopwatch.StartNew();
                while ((ClaudeAgent.LastInterruptForCheck is null || !ClaudeAgent.LastInterruptForCheck.Contains("result", StringComparison.Ordinal)) && iw.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
                line["cancelledQuestion"] = $"{kind}: {Who(mark)}; Ctrl+F9 to the panel's Cancelled {toPanel:0} ms ({cancelled.CancelledWhile ?? "NOT CANCELLED: " + cancelled.Answer + cancelled.Error}); " +
                                            $"{ClaudeAgent.LastInterruptForCheck ?? "no interrupt account within 10 s"}";
                var next = $"th3-A{round}n";
                var q = Stopwatch.StartNew();
                var turn = await agent.AskTextForCheckAsync($"Reply with the single word three. ({next})");
                line["nextQuestion"] = $"{Who(next)}; {(turn.Error is null ? "answered" : "ERROR")} in {q.Elapsed.TotalSeconds:0.00} s: {turn.Answer}{turn.Error}; {LastStartLine(LogSinceForCheck(roundFrom))}";
                foreach (var m in new[] { mark, next })
                    if (StubLineFor(m) is { } n) pids.Add($"{n["pid"]}/{n["session"]}");
                a[$"round{round}"] = line;
            }
            var aText = LogSinceForCheck(from);
            a["pidAndSessionSeen"] = $"{string.Join(", ", pids)} - {(pids.Count == 1 ? "ONE process and session for all six questions" : "MORE THAN ONE")}";
            a["endAllCalls"] = AgentJob.EndAllCountForCheck - endAllBefore;
            a["jobRefusals"] = aText.Split('\n').Count(l => l.Contains("was not put in the app's job", StringComparison.Ordinal));
            r["A_cancelThenAsk"] = a;

            // ---- B. the fallback ----
            {
                var b = new JsonObject();
                var bFrom = LogLengthForCheck();
                var pidBefore = agent.KeptClaudeForCheck?.Pid;
                var pageBefore = AgentPageName();
                var asking = agent.AskTextForCheckAsync("Tell me to the Shark Compendium. [slowtool] [ignoreint] (th3-Bc)");
                var w = Stopwatch.StartNew();
                while (StubLineFor("th3-Bc") is null && w.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(50);
                await Task.Delay(700);
                var key = Stopwatch.StartNew();
                await Task.Run(() => agent.HookKeyForCheck(ctrlF9));
                var cancelled = await asking;
                b["cancelled"] = $"{cancelled.CancelledWhile ?? "NOT CANCELLED"} {key.Elapsed.TotalMilliseconds:0} ms after Ctrl+F9";
                string? late = null;
                while (late is null && w.Elapsed < TimeSpan.FromSeconds(40))
                {
                    late = StubLines().LastOrDefault(l => l.Contains("lateToolAfterIgnoredInterrupt", StringComparison.Ordinal) && l.Contains("th3-Bc", StringComparison.Ordinal));
                    await Task.Delay(100);
                }
                await Task.Delay(500);
                b["lateToolCall"] = late is null ? "NOT MADE" : JsonNode.Parse(late)?["lateToolAfterIgnoredInterrupt"]?.ToJsonString();
                b["page"] = $"before {pageBefore}, after {AgentPageName()} ({(pageBefore == AgentPageName() ? "unchanged" : "CHANGED")})";
                var q = Stopwatch.StartNew();
                var turn = await agent.AskTextForCheckAsync("Reply with the single word four. (th3-Bn)");
                b["nextQuestion"] = $"{Who("th3-Bn")} (before the fallback {pidBefore}); {(turn.Error is null ? "answered" : "ERROR")} in {q.Elapsed.TotalSeconds:0.00} s: {turn.Answer}{turn.Error}";
                b["logLines"] = new JsonArray([.. LogSinceForCheck(bFrom).Split('\n').Where(l => l.Contains("interrupt", StringComparison.Ordinal) || l.Contains("refused", StringComparison.Ordinal)
                    || l.Contains("cancelled answer", StringComparison.Ordinal)).Select(l => (JsonNode)l.Trim())]);
                r["B_fallback"] = b;
            }

            // ---- C. the 60-minute restart, shortened ----
            {
                var c = new JsonObject();
                var cFrom = LogLengthForCheck();
                var endAllC = AgentJob.EndAllCountForCheck;
                ClaudeAgent.IdleEndForCheck = TimeSpan.FromSeconds(4);
                Environment.SetEnvironmentVariable("POE2PT_STUB_ANSWER_MS", "2500"); // the restarted stand-ins answer 2.5 s after their init line
                await agent.AskTextForCheckAsync("Reply with the single word five. (th3-C0)"); // its end arms the shortened idle end
                var last = agent.KeptClaudeForCheck?.Pid;
                for (var round = 1; round <= 3; round++)
                {
                    var line = new JsonObject();
                    var roundFrom = LogLengthForCheck();
                    var w = Stopwatch.StartNew();
                    while ((agent.KeptClaudeForCheck?.Pid ?? last) == last && w.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(50);
                    var k = agent.KeptClaudeForCheck;
                    await Task.Delay(1200); // its relay started
                    line["restart"] = k is { } kk && kk.Pid != last
                        ? $"{kk.Pid} (ahead {kk.Prestarted}) after {w.Elapsed.TotalSeconds:0.0} s; in the job: {(AgentJob.ProcessIdsForCheck().Contains(kk.Pid) ? "yes" : "NO")}; its own priority {PriorityOfForCheck(kk.Pid)}; the job: {JobTreeForCheck()}"
                        : "NO RESTART within 30 s";
                    last = k?.Pid ?? last;
                    var mark = $"th3-C{round}";
                    var q = Stopwatch.StartNew();
                    var asking = agent.AskTextForCheckAsync($"What is a divine worth? ({mark})");
                    string? during = null;
                    while (!asking.IsCompleted && q.Elapsed < TimeSpan.FromSeconds(60))
                    {
                        if (StubLineFor(mark) is not null)
                        {
                            await Task.Delay(1000);
                            during = $"at {q.Elapsed.TotalSeconds:0.0} s, its own priority {(k is { } k2 ? PriorityOfForCheck(k2.Pid) : "-")}; the job: {JobTreeForCheck()}";
                            break;
                        }
                        await Task.Delay(30);
                    }
                    var turn = await asking;
                    line["whileAnswering"] = during ?? "NOT SEEN";
                    var text = LogSinceForCheck(roundFrom);
                    line["answer"] = $"{Who(mark)}; {(turn.Error is null ? "answered" : "ERROR")} in {q.Elapsed.TotalSeconds:0.00} s: {turn.Answer}{turn.Error}; {LastStartLine(text)}";
                    line["watchdogStops"] = text.Split('\n').Count(l => l.Contains("no init line from Claude Code", StringComparison.Ordinal));
                    c[$"restart{round}"] = line;
                }
                var cText = LogSinceForCheck(cFrom);
                c["jobRefusals"] = cText.Split('\n').Count(l => l.Contains("was not put in the app's job", StringComparison.Ordinal));
                c["endAllCalls"] = $"{AgentJob.EndAllCountForCheck - endAllC} (one for each idle end)";
                c["logLines"] = new JsonArray([.. cText.Split('\n').Where(l => l.Contains("kept open ended", StringComparison.Ordinal) || l.Contains("ahead of", StringComparison.Ordinal))
                    .TakeLast(10).Select(l => (JsonNode)l.Trim())]);
                ClaudeAgent.IdleEndForCheck = null;
                Environment.SetEnvironmentVariable("POE2PT_STUB_ANSWER_MS", null);
                r["C_idleRestart"] = c;
            }

            // ---- D. the start watchdog ----
            {
                var d = new JsonObject();
                var dFrom = LogLengthForCheck();
                agent.EndClaudeForCheck();
                Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "noinit");
                await agent.StartWithAppForCheck();
                var stuck = agent.KeptClaudeForCheck;
                await Task.Delay(1500);
                Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "answer"); // the process the watchdog starts answers
                var q = Stopwatch.StartNew();
                var asking = agent.AskTextForCheckAsync("Take me to Deshar Compendium. (th3-D)");
                string? picture = null;
                while (!asking.IsCompleted && q.Elapsed < TimeSpan.FromSeconds(60))
                {
                    if (picture is null && LogSinceForCheck(dFrom).Contains("no init line from Claude Code", StringComparison.Ordinal))
                    {
                        await Task.Delay(300);
                        picture = "H_panel_th3_watchdog.png";
                        agent.Panel.SavePicture(Path.Combine(Paths.Data("agent-check"), picture));
                    }
                    await Task.Delay(50);
                }
                var turn = await asking;
                var text = LogSinceForCheck(dFrom);
                d["question"] = $"{(turn.Error is null ? "answered" : "ERROR")} in {q.Elapsed.TotalSeconds:0.0} s: {turn.Answer}{turn.Error}; the stuck one {stuck?.Pid} (ahead {stuck?.Prestarted}), " +
                                $"answered on {agent.KeptClaudeForCheck?.Pid}; the stand-in's lines for it: {string.Join(" | ", StubLines().Where(l => l.Contains("th3-D", StringComparison.Ordinal)).Select(l => $"pid {JsonNode.Parse(l)?["pid"]} mode {JsonNode.Parse(l)?["mode"]}"))}";
                d["picture"] = picture ?? "NOT TAKEN (no watchdog line seen)";
                d["logLines"] = new JsonArray([.. text.Split('\n').Where(l => l.Contains("init line", StringComparison.Ordinal) || l.Contains("sent again", StringComparison.Ordinal)
                    || l.Contains("kept open", StringComparison.Ordinal) || l.Contains("app's job", StringComparison.Ordinal)).Select(l => (JsonNode)(l.Length > 900 ? l[..900] + "..." : l.Trim()))]);
                r["D_watchdog"] = d;
            }
        }
        finally
        {
            AgentMode.WarmInCheck = false;
            ClaudeAgent.IdleEndForCheck = null;
            agent.EndClaudeForCheck();
            foreach (var v in new[] { "POE2PT_STUB_MODE", "POE2PT_STUB_PIDS", "POE2PT_STUB_ANSWER_MS", "POE2PT_STUB_NO_HANDOFF" })
                Environment.SetEnvironmentVariable(v, null);
        }
        r["jobRefusalsInThePart"] = LogSinceForCheck(from).Split('\n').Count(l => l.Contains("was not put in the app's job", StringComparison.Ordinal));
        return r;
    }

    /// <summary>T87: his two names (Dushar for Deshar, Glenwood for The Grelwood) asked through the stand-in and the relay, then the tools called directly,
    /// with a word near two or more names (Ogam) and a unique misheard (Grip of Kulemack).</summary>
    async Task<JsonObject> NamesForCheckAsync(AgentMode agent, AgentToolRegistry tools, string stubLog)
    {
        var result = new JsonObject();
        foreach (var (tool, args, question) in new[]
                 {
                     ("open_compendium", "{\"section\":\"campaign\",\"pick\":\"Dushar\"}", "Can you take me to the Compendium for Dushar?"),
                     ("open_compendium", "{\"section\":\"campaign\",\"pick\":\"Glenwood\"}", "Can you take me to the Compendium for the Glenwood?"),
                 })
        {
            var asked = await AskWithToolAsync(agent, null, tool, args, question);
            var last = File.Exists(stubLog) ? File.ReadAllLines(stubLog).LastOrDefault() ?? "" : "";
            asked["relayAnswer"] = JsonNode.Parse(last)?["calls"]?[0]?["answer"]?.GetValue<string>() ?? last;
            result[$"relay {args}"] = asked;
        }
        foreach (var (name, args) in new (string, string)[]
                 {
                     ("compendium_search", "{\"kind\":\"zones\",\"text\":\"Dushar\"}"), ("compendium_search", "{\"kind\":\"zones\",\"text\":\"Glenwood\"}"),
                     ("compendium_search", "{\"kind\":\"zones\",\"text\":\"Ogam\"}"), ("open_compendium", "{\"section\":\"campaign\",\"pick\":\"Ogam\"}"),
                     ("compendium_search", "{\"kind\":\"uniques\",\"text\":\"Grip of Kulemack\",\"limit\":1}"),
                     ("compendium_search", "{\"kind\":\"zones\",\"text\":\"Grelwood\"}"),
                     // The fresh check's S1: exact names of another act than the one shown, both ways (each opens that zone exactly).
                     ("open_compendium", "{\"section\":\"campaign\",\"act\":2,\"pick\":\"The Galai Gates\"}"),
                     ("open_compendium", "{\"section\":\"campaign\",\"act\":6,\"pick\":\"The Halani Gates\"}"),
                     ("open_compendium", "{\"section\":\"campaign\",\"act\":3,\"pick\":\"Holten\"}"),
                     ("open_compendium", "{\"section\":\"campaign\",\"act\":6,\"pick\":\"The Molten Vault\"}"),
                     ("open_compendium", "{\"section\":\"campaign\",\"act\":3,\"pick\":\"Dushar\"}"),
                     // F2: no test, map or Boss Rush area by closeness; m2: a gem's name misheard.
                     ("compendium_search", "{\"kind\":\"zones\",\"text\":\"the boss\"}"), ("compendium_search", "{\"kind\":\"zones\",\"text\":\"Desert\"}"),
                     ("compendium_search", "{\"kind\":\"skills\",\"text\":\"Firebal\",\"limit\":1}"),
                     ("open_compendium", "{\"section\":\"skills\",\"group\":\"Bows\",\"pick\":\"Firebal\"}"),
                 })
        {
            var (text, error) = await tools.CallAsync(name, (JsonObject)JsonNode.Parse(args)!, CancellationToken.None);
            result[$"direct {name} {args}"] = $"{(error ? "ERROR " : "")}{(text.Length > 600 ? text[..600] + "..." : text)}";
        }
        return result;
    }

    static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>
    /// Ctrl+F9 while the window's thread is held (his PC's freeze simulated: a check-only Thread.Sleep on it): the stand-in's slow mode asked (it
    /// answers only after 120 s); once it runs, the window is held <paramref name="holdMs"/> and 300 ms into the hold the key comes - by the old route
    /// (handed to the window's thread, as before part H) or the new one (the hook's handler, OnKeyDown). Measured from the key: the stand-in and its
    /// child ended, and the panel's "Cancelled" (the question's end on the window's thread).
    /// </summary>
    async Task<JsonObject> CancelWhileWindowHeldAsync(AgentMode agent, bool oldRoute, int holdMs)
    {
        var pidFile = Path.Combine(Paths.Data("agent-check"), "stubH_pids.txt");
        File.Delete(pidFile);
        Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "slow");
        Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", pidFile);
        agent.EndClaudeForCheck();
        long keyAt = 0;
        var asking = agent.AskTextForCheckAsync("Price my whole stash, every tab.");
        var ui = Dispatcher;
        var fired = Task.Run(() =>
        {
            var w = Stopwatch.StartNew();
            while (!File.Exists(pidFile) && w.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(20);
            Thread.Sleep(300);
            var ids = File.Exists(pidFile) ? File.ReadAllText(pidFile).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList() : [];
            ui.BeginInvoke(DispatcherPriority.Normal, () => Thread.Sleep(holdMs)); // the window held
            Thread.Sleep(300);
            Volatile.Write(ref keyAt, Stopwatch.GetTimestamp());
            var key = Stopwatch.StartNew();
            if (oldRoute) agent.OldCancelRouteForCheck();
            else agent.HookKeyForCheck(new GameKeyEvent(Key.F9, KeyInterop.VirtualKeyFromKey(Key.F9), true, false, ModifierKeys.Control, false, 0));
            var handler = key.Elapsed.TotalMilliseconds;
            // Round 17 TH3 (agent-cancel-keeps-session): the kept-open stand-in is not ended by a cancel - the wait ends at the question's end too.
            while (ids.Count > 0 && ids.Any(Alive) && !asking.IsCompleted && key.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(2);
            return (Handler: handler, Ended: key.Elapsed.TotalMilliseconds, Ids: string.Join(",", ids));
        });
        var turn = await asking;
        var panelMs = Volatile.Read(ref keyAt) is var k and > 0 ? Stopwatch.GetElapsedTime(k).TotalMilliseconds : -1;
        var f = await fired;
        Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", null);
        return new JsonObject
        {
            ["cancelledWhile"] = turn.CancelledWhile ?? $"NOT CANCELLED ({turn.Answer}{turn.Error})",
            ["keyHandlerTook"] = $"{f.Handler:0.0} ms",
            ["keyToJobEnded"] = $"{f.Ended:0} ms (the stand-in {f.Ids} ended; the window held {holdMs} ms from 300 ms before the key)",
            ["keyToPanelCancelled"] = $"{panelMs:0} ms",
            ["standInAfter"] = f.Ids.Length == 0 ? "-" : f.Ids.Split(',').Select(int.Parse).Any(Alive) ? $"{f.Ids} still running (agent-cancel-keeps-session)" : $"{f.Ids} ended",
        };
    }

    /// <summary>The stand-in set to call one tool through the relay for the next question (a new process, so it reads the mode).</summary>
    static void StubToolForCheck(AgentMode agent, string tool, string args, string? pids)
    {
        Environment.SetEnvironmentVariable("POE2PT_STUB_MODE", "tool");
        Environment.SetEnvironmentVariable("POE2PT_STUB_TOOL", tool);
        Environment.SetEnvironmentVariable("POE2PT_STUB_ARGS", args);
        Environment.SetEnvironmentVariable("POE2PT_STUB_PIDS", pids);
        agent.EndClaudeForCheck();
    }

    /// <summary>A question whose answer calls the tool through the relay (no cancel): the question's time, the tool's, the window's longest stall.</summary>
    async Task<JsonObject> AskWithToolAsync(AgentMode agent, StallProbe? probe, string tool, string args, string question)
    {
        StubToolForCheck(agent, tool, args, null);
        TimeSpan? callTook = null;
        AgentToolRegistry.CallForCheck = (n, took) => { if (n == tool && took is { } t) callTook = t; };
        probe?.Reset();
        var sw = Stopwatch.StartNew();
        var turn = await agent.AskTextForCheckAsync(question);
        var askMs = sw.Elapsed.TotalMilliseconds;
        await Task.Delay(400);
        var s = probe?.Read() ?? (0, 0, 0);
        return new JsonObject
        {
            ["question"] = $"{askMs:0} ms (asked to the panel's answer): {turn.Answer}{turn.Error}",
            ["tool"] = callTook is { } c ? $"{tool} took {c.TotalMilliseconds:0} ms in the app" : "the tool was not called",
            ["stall"] = $"the window's longest stall {s.MaxMs:0} ms ({s.Over100} probes over 100 ms; stalls over 60 ms at start+length: {probe?.Stalls})",
            ["page"] = AgentPageName(),
        };
    }

    /// <summary>
    /// A question whose answer calls the tool through the relay; once the call has started and the window has been stalled 150 ms (or 5 s passed),
    /// Ctrl+F9 is given to the hook's handler on a pool thread. Measured from the key: the handler's own time, every process of the job ended (polled
    /// every 2 ms), the panel's "Cancelled" (the question's end on the window's thread); and the tool's time and the window's longest stall.
    /// </summary>
    async Task<JsonObject> CancelDuringToolAsync(AgentMode agent, StallProbe probe, string tool, string args, string question, string picture)
    {
        var outDir = Paths.Data("agent-check");
        var pidFile = Path.Combine(outDir, "stubH_pids.txt");
        File.Delete(pidFile);
        StubToolForCheck(agent, tool, args, pidFile);
        var started = new TaskCompletionSource();
        TimeSpan? callTook = null;
        AgentToolRegistry.CallForCheck = (n, took) =>
        {
            if (n != tool) return;
            if (took is { } t) callTook = t;
            else started.TrySetResult();
        };
        probe.Reset();
        long keyAt = 0;
        var asking = agent.AskTextForCheckAsync(question);
        var fired = Task.Run(() =>
        {
            if (!started.Task.Wait(TimeSpan.FromSeconds(60))) return (Stalled: -1.0, Handler: -1.0, JobEnded: -1.0, Pids: "", Alive: "");
            var w = Stopwatch.StartNew();
            // The fresh check's M4: pressed as the tool's call starts (its stall now comes after the answer, so waiting for one missed the question).
            var stalled = probe.PendingMs;
            var pids = AgentJob.ProcessIdsForCheck();
            var stubPids = File.Exists(pidFile) ? File.ReadAllText(pidFile) : "";
            Volatile.Write(ref keyAt, Stopwatch.GetTimestamp());
            var key = Stopwatch.StartNew();
            agent.HookKeyForCheck(new GameKeyEvent(Key.F9, KeyInterop.VirtualKeyFromKey(Key.F9), true, false, ModifierKeys.Control, false, 0));
            var handler = key.Elapsed.TotalMilliseconds;
            var stubIds = stubPids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
            // Round 17 TH3 (agent-cancel-keeps-session): the kept-open stand-in is not ended by a cancel - the wait ends at the question's end too.
            while ((stubIds.Count > 0 ? stubIds.Any(Alive) : AgentJob.ProcessIdsForCheck().Count > 0) && !asking.IsCompleted && key.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(2);
            var ended = key.Elapsed.TotalMilliseconds;
            return (Stalled: stalled, Handler: handler, JobEnded: ended, Pids: string.Join(",", pids) + (stubPids.Length > 0 ? $" (the stand-in and its relay: {stubPids})" : ""), Alive: "");
        });
        var turn = await asking;
        var panelMs = Volatile.Read(ref keyAt) is var k and > 0 ? Stopwatch.GetElapsedTime(k).TotalMilliseconds : -1;
        var f = await fired;
        var w2 = Stopwatch.StartNew();
        while (callTook is null && w2.Elapsed < TimeSpan.FromSeconds(60)) await Task.Delay(100);
        await Task.Delay(400);
        var s = probe.Read();
        agent.Panel.SavePicture(Path.Combine(outDir, picture));
        return new JsonObject
        {
            ["cancelledWhile"] = turn.CancelledWhile ?? $"NOT CANCELLED (the question ended: {turn.Answer}{turn.Error})",
            ["keyCameWhenTheWindowWasStalled"] = $"{f.Stalled:0} ms",
            ["hookHandlerTook"] = $"{f.Handler:0.0} ms (the hook's thread held that long)",
            ["keyToJobEnded"] = $"{f.JobEnded:0} ms (the stand-in and its relay ended)",
            ["keyToPanelCancelled"] = $"{panelMs:0} ms",
            ["jobProcessesAtTheKey"] = f.Pids,
            ["jobProcessesAfter"] = string.Join(",", AgentJob.ProcessIdsForCheck()),
            ["standInAfter"] = f.Pids.Length == 0 ? "-" : $"{(AgentJob.ProcessIdsForCheck().Count > 0 ? "the job still holds the stand-in (agent-cancel-keeps-session)" : "the job is empty")}; the interrupt: {ClaudeAgent.LastInterruptForCheck ?? "-"}",
            ["tool"] = callTook is { } c ? $"{tool} took {c.TotalMilliseconds:0} ms in the app" : "the tool did not end within 60 s",
            ["stall"] = $"the window's longest stall {s.MaxMs:0} ms ({s.Over100} probes over 100 ms; stalls over 60 ms at start+length: {probe.Stalls})",
            ["page"] = AgentPageName(),
            ["picture"] = picture,
        };
    }
}
