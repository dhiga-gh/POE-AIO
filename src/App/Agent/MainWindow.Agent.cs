using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.App.Game;

namespace PoE2PriceTool.App;

/// <summary>
/// The agent's place in the app window: started at launch (one call from OnSourceInitialized, beside the Alt overlay's) and stopped when the window closes;
/// the window's part of the agent's settings_set (what it redraws); and Claude's check of the whole chain, fed a WAV file (TestMode only).
/// The agent's Settings rows since round 17 (Agent/MainWindow.AgentSettings.cs): the talk and cancel keys, Claude Code's path and sign-in, the two models
/// and their efforts; the mic and the speech model have no row yet (the UI session's part, with the panel's look, Agent/AgentPanel.xaml). The Settings
/// page's Save calls _agent.ApplySettings() (MainWindow.xaml.cs), so new keys take hold at once.
/// </summary>
public partial class MainWindow
{
    AgentMode? _agent;

    void StartAgent()
    {
        var tools = AgentTools.Create(new AgentToolContext
        {
            Engine = _e,
            Ui = Dispatcher,
            Monitors = () => _monitors,
            TestMode = TestMode,
            SettingsApplied = AgentSettingsAppliedAsync,
            ConfigChanged = AgentConfigChangedAsync,
            // T70: price_check_new_item beside the screen tools (Agent/MainWindow.AgentNewItem.cs).
            AddScreenTools = r =>
            {
                AddAgentScreenTools(r);
                r.Add(PriceCheckNewItemTool());
                AddFilterTools(r);
            },
            GameDataChanged = AgentGameDataChangedAsync,
            CheckListings = AgentCheckListingsAsync,
        });
        _agent = new AgentMode(Dispatcher, _e, tools, TestMode);
        if (TestMode) FilterPanel.ToolForCheck = async (name, args) => (await tools.CallAsync(name, (JsonObject)JsonNode.Parse(args)!, CancellationToken.None)).Text;
        Closed += (_, _) => _agent?.Stop();
        _agent.Start();
        // POE2PT_AGENT_CHECK=<a.wav>;<b.wav> (Claude's check runs only, TestMode): the chain fed those files instead of the mic; POE2PT_AGENT_CHECK_CLAUDE=1
        // also asks Claude Code (each WAV one question on his plan).
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK") is { Length: > 0 } wavs) _ = AgentCheckAsync(wavs, tools);
        // POE2PT_AGENT_CHECK_F=1 (Claude's check runs only): round 17 group F's check (Agent/MainWindow.AgentCheckF.cs), with a stand-in claude only.
        else if (TestMode && Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK_F") == "1") _ = AgentCheckFAsync(tools);
        // POE2PT_AGENT_CHECK_H=1 (Claude's check runs only): round 17 part H's check (Agent/MainWindow.AgentCheckH.cs) - the window's stalls during the
        // tools, Ctrl+F9 through the hook's handler during a tool, Claude Code kept open against started each time; a stand-in claude only.
        else if (TestMode && Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK_H") == "1") _ = AgentCheckHAsync(tools);
    }

    /// <summary>
    /// settings_set changed these: the window shows them as the Settings page's Save would - the page's boxes filled again, every price redrawn for a new
    /// "Prices in", and for a new league its tabs and bases cleared and the header priced for it (through the engine, so the request guard counts it).
    /// </summary>
    async Task AgentSettingsAppliedAsync(IReadOnlyList<string> changed)
    {
        FillSettings();
        if (changed.Contains("pricesIn"))
        {
            RedrawPrices();
            ShowPricesIn();
        }
        if (changed.Contains("league"))
        {
            ShowLeague();
            _tabs = [];
            ShowTabs();
            BasesGrid.ItemsSource = null;
            await CheckLeaguesAsync(force: false);
            await RefreshHeaderAsync();
        }
        StatusText.Text = $"The agent changed {string.Join(", ", changed)}.";
    }

    // ---------- Claude's check (TestMode only) ----------

    /// <summary>
    /// The whole chain, fed WAV files: the key's match, every tool called directly, the relay's MCP handshake (the relay started as Claude Code starts it),
    /// then per WAV: Whisper's text (the model fetched first when it is not there) and - with POE2PT_AGENT_CHECK_CLAUDE=1 - Claude Code's answer, each timed;
    /// Whisper's memory; pictures of the panel. Written to data/agent-check/check.json; the window closes after.
    /// </summary>
    async Task AgentCheckAsync(string wavList, AgentToolRegistry tools)
    {
        if (!TestMode || _agent is not { } agent) return;
        var outDir = Paths.Data("agent-check");
        Directory.CreateDirectory(outDir);
        var report = new JsonObject { ["started"] = DateTime.Now.ToString("s") };
        try
        {
            // The engine's prices (from the data folder's cache; the check's network is shut).
            var wait = Stopwatch.StartNew();
            while (_e.Rates.All.Count == 0 && wait.Elapsed < TimeSpan.FromSeconds(90)) await Task.Delay(500);
            report["ratesReady"] = $"{_e.Rates.All.Count} prices after {wait.Elapsed.TotalSeconds:0.0} s";

            // The hot mic key's test, as the hook's key-downs go through it (the default, F9: one key, no modifier).
            GameKeyEvent F(Key key, ModifierKeys mods, bool repeat = false) => new(key, KeyInterop.VirtualKeyFromKey(key), true, repeat, mods, false, 0);
            report["key"] = new JsonObject
            {
                ["setting"] = _e.Settings.Agent.HotMicKey,
                ["f9"] = agent.KeyMatchesForCheck(F(Key.F9, ModifierKeys.None)),
                ["f9HeldRepeat"] = agent.KeyMatchesForCheck(F(Key.F9, ModifierKeys.None, repeat: true)),
                ["ctrlF9"] = agent.KeyMatchesForCheck(F(Key.F9, ModifierKeys.Control)),
                ["shiftF9"] = agent.KeyMatchesForCheck(F(Key.F9, ModifierKeys.Shift)),
                ["f12"] = agent.KeyMatchesForCheck(F(Key.F12, ModifierKeys.None)),
                ["ctrlF12"] = agent.KeyMatchesForCheck(F(Key.F12, ModifierKeys.Control)),
            };

            // Only the hot mic key is kept back from other programs: a keyboard object of its own, never started (no hook is put in), asked what the hook
            // would hold back for each key event in turn (down, repeat, up), with the hot mic key kept as the agent keeps it.
            var probe = new GameKeyboard();
            if (HotMicKey.Parse(_e.Settings.Agent.HotMicKey, out _) is { } hotKey) AgentMode.KeepKey(probe, hotKey);
            var kept = new JsonObject();
            foreach (var (label, key, mods, down, injected) in new (string, Key, ModifierKeys, bool, bool)[]
                     {
                         ("F9 down", Key.F9, ModifierKeys.None, true, false), ("F9 repeat", Key.F9, ModifierKeys.None, true, false),
                         ("F9 up", Key.F9, ModifierKeys.None, false, false), ("F9 down again", Key.F9, ModifierKeys.None, true, false),
                         ("F9 up again", Key.F9, ModifierKeys.None, false, false),
                         ("Ctrl+F9 down", Key.F9, ModifierKeys.Control, true, false), ("Ctrl+F9 up", Key.F9, ModifierKeys.Control, false, false),
                         ("Shift+F9 down", Key.F9, ModifierKeys.Shift, true, false), ("Shift+F9 up", Key.F9, ModifierKeys.Shift, false, false),
                         ("F9 sent by a program", Key.F9, ModifierKeys.None, true, true), ("its up", Key.F9, ModifierKeys.None, false, true),
                         ("F3 down (campaign mode)", Key.F3, ModifierKeys.None, true, false), ("F3 up", Key.F3, ModifierKeys.None, false, false),
                         ("Alt down (the overlay)", Key.LeftAlt, ModifierKeys.None, true, false), ("Alt up", Key.LeftAlt, ModifierKeys.None, false, false),
                         ("F12 down", Key.F12, ModifierKeys.None, true, false), ("A down", Key.A, ModifierKeys.None, true, false),
                         ("Ctrl+C down", Key.C, ModifierKeys.Control, true, false),
                     })
                kept[label] = probe.KeepsKey(down, KeyInterop.VirtualKeyFromKey(key), mods, injected) ? "kept back" : "passed on";
            report["keptKeys"] = kept;

            // Every tool, called as the pipe calls it.
            var direct = new JsonObject();
            foreach (var (name, args) in new (string, string)[]
                     {
                         ("prices_and_meters", "{\"items\":[\"Orb of Annulment\"]}"), ("recent_checks", "{\"count\":2}"), ("monitor_status", "{}"),
                         ("compendium_search", "{\"kind\":\"skills\",\"text\":\"fireball\"}"),
                         ("compendium_search", "{\"kind\":\"modifiers\",\"text\":\"physical damage\",\"item_class\":\"Spears\",\"limit\":2}"),
                         ("compendium_search", "{\"kind\":\"zones\",\"text\":\"grelwood\"}"), ("compendium_search", "{\"kind\":\"uniques\",\"text\":\"kulemak\",\"limit\":2}"),
                         ("compendium_search", "{\"kind\":\"skills\",\"weapon_type\":\"spear\",\"uncut_level\":5,\"limit\":3}"),
                         ("campaign_state", "{}"), ("app_log", "{\"lines\":5}"), ("settings_get", "{}"), ("settings_set", "{\"prices_in\":\"divine\"}"),
                     })
            {
                var t = Stopwatch.StartNew();
                var (text, error) = await tools.CallAsync(name, (JsonObject)JsonNode.Parse(args)!, CancellationToken.None);
                direct[$"{name} {args}"] = $"{(error ? "ERROR " : "")}{t.Elapsed.TotalMilliseconds:0} ms, {text.Length} chars: {(text.Length > 700 ? text[..700] + "..." : text)}";
            }
            report["tools"] = direct;

            // The agent's part 2 (Dillon 12-06 17:50 UTC): every new tool called as the pipe calls it, in this check run's TestMode - its answer, the page it
            // left the window on, and a picture of the window after each screen change (screen_NN_<tool>.png). The Settings pop-up is never pictured (it
            // shows his account name) and is closed again after.
            var screens = new JsonArray();
            var shot = 0;
            var lastPage = AgentPageName();
            byte[]? keptRecord = null;
            const string ring = "\"item_class\":\"Ring\",\"rarity\":\"rare\",\"lines\":[{\"text\":\"Adds # to # Physical Damage to Attacks\",\"tier\":1}," +
                                "{\"text\":\"+30% total Elemental Resistance\",\"total\":true}]";
            const string link = "https://www.pathofexile.com/trade2/search/poe2/Standard/Ab12Cd34";
            foreach (var (name, args) in new (string, string)[]
                     {
                         ("switch_tab", "{\"page\":\"stash_tabs\"}"), ("switch_tab", "{\"page\":\"crafting_bases\"}"), ("switch_tab", "{\"page\":\"item_search\"}"),
                         ("switch_tab", "{\"page\":\"price_monitor\"}"), ("switch_tab", "{\"page\":\"settings\"}"),
                         ("switch_tab", "{\"page\":\"live_search\",\"name\":\"no such search\"}"), ("switch_tab", "{\"page\":\"price_check\"}"),
                         ("open_compendium", "{\"section\":\"campaign\",\"act\":3,\"pick\":\"Grellwood\"}"),
                         ("open_compendium", "{\"section\":\"modifiers\",\"group\":\"Rings\",\"search\":\"physical\",\"pick\":\"Physical Damage\"}"),
                         ("open_compendium", "{\"section\":\"uniques\",\"search\":\"kulemak\"}"),
                         ("open_compendium", "{\"section\":\"skills\",\"search\":\"fireball\",\"pick\":\"Fireball\"}"),
                         ("open_compendium", "{\"section\":\"skills\",\"group\":\"Bows\"}"),
                         ("compendium_search", "{\"kind\":\"zones\",\"text\":\"grelwood\"}"),
                         ("compendium_search", "{\"kind\":\"uniques\",\"text\":\"grip of kulemak\",\"limit\":1}"),
                         ("price_check", "{}"), ("price_check", "{\"source\":\"recent\"}"),
                         ("price_check", "{\"source\":\"text\",\"text\":\"Item Class: Rings\\nRarity: Rare\\nGale Coil\\nSapphire Ring\\n--------\\nItem Level: 75\\n--------\\n+18% to Cold Resistance (implicit)\\n--------\\n+35% to Fire Resistance\\n+60 to maximum Life\"}"),
                         ("item_search", "{" + ring + "}"), ("item_search", "{\"item_class\":\"Ring\",\"lines\":[{\"text\":\"+30% to all fire stuff\"}]}"),
                         ("search_to_monitor", "{}"), ("search_to_monitor", "{\"search\":\"" + link + "\",\"name\":\"Agent check\",\"minutes\":15}"),
                         ("search_to_live", "{\"search\":\"" + link + "\",\"sellers\":\"available\"}"),
                         ("stop_monitors", "{}"), ("stop_monitors", "{\"all\":true}"),
                         ("crafting_project", "{\"name\":\"Agent check: T1 physical ring\"," + ring + "}"),
                         // F2: a go with no estimate, a go for another tab than the estimate's, a go in the same turn as the estimate, a go taken in a
                         // later turn, a go after 5 minutes - each but the fourth answers the estimate again (the fixture's tabs "1" and "Maps"); "#next-turn"
                         // stands for his next hot mic turn.
                         ("price_stash_tab", "{\"tab\":\"1\",\"go\":true}"), ("price_stash_tab", "{\"tab\":\"Maps\",\"go\":true}"),
                         ("price_stash_tab", "{\"tab\":\"Maps\",\"go\":true}"), ("#next-turn", "{}"), ("price_stash_tab", "{\"tab\":\"Maps\",\"go\":true}"),
                         ("price_stash_tab", "{\"tab\":\"Maps\"}"), ("#next-turn", "{}"), ("#age-stash-estimate", "{}"), ("price_stash_tab", "{\"tab\":\"Maps\",\"go\":true}"),
                         // F9: no tabs loaded and no go - nothing searched, the load included; then go in his next turn (the load, in a check run "would").
                         ("#unload-tabs", "{}"), ("price_stash_tab", "{\"tab\":\"1\"}"), ("#next-turn", "{}"), ("price_stash_tab", "{\"tab\":\"1\",\"go\":true}"),
                         // crawler-full-read-6-hours: a full read recorded a minute ago, then the crawler asked for: only pages over 7 days old, and when the
                         // next full read is allowed.
                         ("#full-read-now", "{}"), ("crawler_run", "{}"), ("data_refresh", "{\"what\":\"online_sources\"}"), ("#full-read-clear", "{}"),
                         ("json_update", "{\"file\":\"crafting-bases.json\",\"action\":\"add\",\"name\":\"Agent check base\",\"entry\":{\"itemClass\":\"Ring\",\"rarity\":\"rare\"}}"),
                         ("json_update", "{\"file\":\"crafting-bases.json\",\"action\":\"update\",\"name\":\"No such base\",\"entry\":{\"rarity\":\"magic\"}}"),
                         ("json_update", "{\"file\":\"crafting-bases.json\",\"action\":\"add\",\"name\":\"Agent check bad\",\"entry\":{\"colour\":\"red\"}}"),
                         ("json_update", "{\"file\":\"unique-lines.json\",\"action\":\"add\",\"name\":\"Agent check unique\",\"entry\":{\"lines\":[{\"text\":\"+# to maximum Life\"}]}}"),
                         // F5: an update of a notable-affixes entry that holds his quotes: the field changed in place, every note kept (the "comments" line);
                         // a field whose value holds notes is refused. F1: an entry with notes inside it is not taken out.
                         ("json_update", "{\"file\":\"notable-affixes.json\",\"action\":\"update\",\"name\":\"Attack weapons\",\"entry\":{\"itemClasses\":[\"Dagger\",\"One Hand Sword\",\"Two Hand Sword\",\"Bow\",\"Warstaff\",\"Crossbow\",\"TrapTool\",\"Talisman\",\"Spear\",\"One Hand Mace\",\"Two Hand Mace\",\"Sceptre\"],\"matchBase\":false}}"),
                         ("json_update", "{\"file\":\"notable-affixes.json\",\"action\":\"update\",\"name\":\"Attack weapons\",\"entry\":{\"affixes\":[]}}"),
                         ("json_update", "{\"file\":\"notable-affixes.json\",\"action\":\"remove\",\"name\":\"Gloves\"}"),
                         ("crawler_run", "{}"), ("data_refresh", "{\"what\":\"game_data\"}"), ("data_refresh", "{\"what\":\"online_sources\"}"), ("job_status", "{}"),
                     })
            {
                // The check's own steps between calls (TestMode): the last stash estimate made 6 minutes older; the loaded tabs dropped.
                if (name == "#next-turn")
                {
                    AgentMode.BeginTurn();
                    screens.Add(new JsonObject { ["step"] = $"his next hot mic turn (turn {AgentMode.TurnNumber})" });
                    continue;
                }
                if (name == "#full-read-now")
                {
                    // A record the check finds is kept and put back after (it never deletes a record it did not write).
                    keptRecord = File.Exists(Paths.Data("agent-crawler-full-read.txt")) ? File.ReadAllBytes(Paths.Data("agent-crawler-full-read.txt")) : null;
                    File.WriteAllText(Paths.Data("agent-crawler-full-read.txt"), DateTime.Now.AddMinutes(-1).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                    screens.Add(new JsonObject { ["step"] = "a full crawler read recorded a minute ago (the check's data folder)" });
                    continue;
                }
                if (name == "#full-read-clear")
                {
                    if (keptRecord is not null) File.WriteAllBytes(Paths.Data("agent-crawler-full-read.txt"), keptRecord);
                    else File.Delete(Paths.Data("agent-crawler-full-read.txt"));
                    screens.Add(new JsonObject { ["step"] = keptRecord is not null ? "the record found before the check put back as it was" : "the check's own record taken away (there was none before)" });
                    continue;
                }
                if (name == "#age-stash-estimate")
                {
                    AgeStashEstimateForCheck(TimeSpan.FromMinutes(6));
                    screens.Add(new JsonObject { ["step"] = "the last stash estimate made 6 minutes older" });
                    continue;
                }
                if (name == "#unload-tabs")
                {
                    _tabs = [];
                    ShowTabs();
                    screens.Add(new JsonObject { ["step"] = "the loaded tabs dropped (none loaded)" });
                    continue;
                }
                var searchesBefore = StashSearchLimits().SixHour?.Used;
                var t = Stopwatch.StartNew();
                var (text, error) = await tools.CallAsync(name, (JsonObject)JsonNode.Parse(args)!, CancellationToken.None);
                var ms = t.Elapsed.TotalMilliseconds;
                await Task.Delay(500);
                // A json_update's would-be file against the file as it is: his notes (every // line) still there, in order.
                string? comments = null;
                if (name == "json_update" && !error && JsonNode.Parse(args)?["file"]?.GetValue<string>() is { } edited
                    && File.Exists(Path.Combine(outDir, edited + ".would.json")))
                    comments = CommentsKept(File.ReadAllText(Paths.Config(edited)), File.ReadAllText(Path.Combine(outDir, edited + ".would.json")));
                var page = AgentPageName();
                string? picture = null;
                if ((page != lastPage || name is "switch_tab" or "open_compendium") && !page.Contains("Settings", StringComparison.Ordinal))
                {
                    picture = $"screen_{++shot:00}_{name}.png";
                    SaveWindowPicture(this, Path.Combine(outDir, picture));
                }
                lastPage = page;
                screens.Add(new JsonObject
                {
                    ["tool"] = name, ["args"] = args, ["ms"] = Math.Round(ms), ["error"] = error,
                    ["answer"] = text.Length > 900 ? text[..900] + "..." : text, ["page"] = page, ["picture"] = picture,
                    ["comments"] = comments,
                    ["searchesUsed"] = name == "price_stash_tab" ? $"{searchesBefore} -> {StashSearchLimits().SixHour?.Used} (the guard's 6-hour count)" : null,
                });
                if (page.Contains("Settings", StringComparison.Ordinal)) CloseSettings();
            }
            report["screenTools"] = screens;
            report["listingTools"] = await ListingToolsCheckAsync(tools);

            // F1: a removal beside his notes keeps them byte for byte - a plain entry put into his notable-affixes.json (its bytes in memory, never
            // written) next to a block of notes, then taken out by the agent's edit: the bytes must be the file's own again.
            var notable = File.ReadAllBytes(Paths.Config("notable-affixes.json"));
            var notableText = Encoding.UTF8.GetString(notable);
            const string plain = "{ \"name\": \"Agent check plain\", \"itemClasses\": [ \"Ring\" ] }";
            static bool IsPlain(JsonElement e) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("name", out var n) && n.GetString() == "Agent check plain";
            var f1 = new JsonObject();
            // Each place: the text there, and the same text with the plain entry put in.
            foreach (var (label, anchor, put) in new (string, string, string)[]
                     {
                         ("an entry just before the ARMOUR notes", "    },\n\n    // ---------------- ARMOUR", "    },\n    " + plain + ",\n\n    // ---------------- ARMOUR"),
                         ("an entry just after the ARMOUR notes", "    {\n      \"name\": \"Gloves\"", "    " + plain + ",\n    {\n      \"name\": \"Gloves\""),
                         ("an entry just before the OFFHANDS notes", "    },\n\n    // ---------------- OFFHANDS", "    },\n    " + plain + ",\n\n    // ---------------- OFFHANDS"),
                         ("the last entry", "    }\n  ]\n}", "    },\n    " + plain + "\n  ]\n}"),
                     })
            {
                var at = notableText.IndexOf(anchor, StringComparison.Ordinal);
                if (at < 0)
                {
                    f1[label] = "not tried: the file has no such place";
                    continue;
                }
                var with = notableText[..at] + put + notableText[(at + anchor.Length)..];
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(with);
                    var after = PoE2PriceTool.Config.JsonEntryEdit.Apply(bytes, "items", IsPlain, null, out _);
                    f1[label] = after.AsSpan().SequenceEqual(notable) ? "taken out: the file byte for byte as it was, every note kept"
                        : $"CHANGED: {after.Length} bytes against the file's {notable.Length}";
                }
                catch (Exception ex) { f1[label] = "FAILED: " + ex.Message; }
            }
            report["f1RemoveBesideNotes"] = f1;

            // F5: a field added after a last field whose line ends with a note: the comma after the value, the new field after the note.
            const string noted = "{\n  \"items\": [\n    {\n      \"name\": \"A\",\n      \"bases\": [ \"Ring\" ] // his note\n    }\n  ]\n}\n";
            const string wanted = "{\n  \"items\": [\n    {\n      \"name\": \"A\",\n      \"bases\": [ \"Ring\" ], // his note\n      \"matchBase\": true\n    }\n  ]\n}\n";
            try
            {
                var updated = Encoding.UTF8.GetString(PoE2PriceTool.Config.JsonEntryEdit.Update(Encoding.UTF8.GetBytes(noted), "items",
                    e => e.TryGetProperty("name", out var n) && n.GetString() == "A", [("matchBase", "true")], out _));
                report["f5FieldAfterANote"] = updated == wanted ? "the note stays on its field's line; the new field after it" : "DIFFERENT: " + updated;
            }
            catch (Exception ex) { report["f5FieldAfterANote"] = "FAILED: " + ex.Message; }
            // The same with a comma he left before the note ("value, // note"): no second comma, the new field after the note.
            const string notedComma = "{\n  \"items\": [\n    {\n      \"name\": \"A\",\n      \"bases\": [ \"Ring\" ], // his note\n    }\n  ]\n}\n";
            try
            {
                var updated = Encoding.UTF8.GetString(PoE2PriceTool.Config.JsonEntryEdit.Update(Encoding.UTF8.GetBytes(notedComma), "items",
                    e => e.TryGetProperty("name", out var n) && n.GetString() == "A", [("matchBase", "true")], out _));
                report["f5FieldAfterACommaAndNote"] = updated == wanted ? "one comma, the note on its field's line, the new field after it" : "DIFFERENT: " + updated;
            }
            catch (Exception ex) { report["f5FieldAfterACommaAndNote"] = "FAILED: " + ex.Message; }

            // The relay, started as Claude Code starts it, through the MCP handshake.
            report["relay"] = await RelayHandshakeAsync(agent.PipeName);

            // Each WAV through the chain.
            var askClaude = Environment.GetEnvironmentVariable("POE2PT_AGENT_CHECK_CLAUDE") == "1";
            if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_AGENT_WHISPER_THREADS"), out var threads) && threads > 0) AgentWhisper.ThreadsForCheck = threads;
            report["whisperThreads"] = AgentWhisper.ThreadsForCheck?.ToString() ?? "the app's own";
            AgentWhisper.NoRaiseForCheck = Environment.GetEnvironmentVariable("POE2PT_AGENT_WHISPER_PRIORITY") == "normal";
            if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_AGENT_WHISPER_LIMIT"), out var limitS) && limitS > 0) AgentWhisper.ReadLimitForCheck = TimeSpan.FromSeconds(limitS);
            report["whisperPriority"] = AgentWhisper.NoRaiseForCheck ? "left normal (POE2PT_AGENT_WHISPER_PRIORITY=normal)" : "the app's own";
            var turns = new JsonArray();
            var i = 0;
            foreach (var wav in wavList.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                i++;
                var samples = ReadWav(wav);
                var end = new SpeechEnd();
                string? endsBy = null;
                var endsAt = 0.0;
                for (var at = 0; at < samples.Length && endsBy is null; at += 800)
                {
                    endsBy = end.Feed(samples.AsSpan(at, Math.Min(800, samples.Length - at)));
                    endsAt = Math.Min(samples.Length, at + 800) / (double)AgentMic.SampleRate;
                }
                agent.ShowListeningForCheck();
                agent.Panel.SavePicture(Path.Combine(outDir, $"panel{i}_listening.png"));
                var memoryBefore = AgentWhisper.PrivateBytes();
                var press = Stopwatch.StartNew();
                // A turn that has not ended in 6 minutes is written as such, so the report is always written.
                var answering = agent.AnswerAsync(samples, endsBy ?? "the WAV's end", press, askClaude);
                // The panel while it reads, then after a press of the key meanwhile (it starts nothing).
                await Task.Delay(1200);
                agent.Panel.SavePicture(Path.Combine(outDir, $"panel{i}_reading.png"));
                agent.PressForCheck();
                await Task.Delay(300);
                agent.Panel.SavePicture(Path.Combine(outDir, $"panel{i}_reading_pressed.png"));
                if (await Task.WhenAny(answering, Task.Delay(TimeSpan.FromMinutes(6))) != answering)
                {
                    turns.Add(new JsonObject { ["wav"] = wav, ["error"] = "not answered within 6 minutes" });
                    break;
                }
                var turn = await answering;
                await Task.Delay(300);
                agent.Panel.SavePicture(Path.Combine(outDir, $"panel{i}_answer.png"));
                var load = agent.Whisper.LastLoad;
                turns.Add(new JsonObject
                {
                    ["wav"] = wav,
                    ["audioSeconds"] = Math.Round(turn.AudioSeconds, 2),
                    ["speechEnd"] = endsBy is null ? "not before the WAV's end" : $"{endsBy} at {endsAt:0.00} s",
                    ["heard"] = turn.Heard,
                    ["answer"] = turn.Answer,
                    ["tools"] = new JsonArray([.. turn.Tools.Select(t => (JsonNode)t)]),
                    ["error"] = turn.Error,
                    ["modelFetchSeconds"] = turn.ModelFetch is { } f ? Math.Round(f.TotalSeconds, 1) : null,
                    ["pressToTextSeconds"] = Math.Round(turn.PressToText.TotalSeconds, 2),
                    ["transcribeSeconds"] = Math.Round(turn.Transcribe.TotalSeconds, 2),
                    ["read"] = agent.Whisper.LastRead is { } r ? $"{r.Threads} threads, {(r.Raised ? "above normal" : "normal")} priority, the PC's processor " +
                                                                  $"{(r.CpuBusy is { } b ? $"{b:0}%" : "?")} busy over {r.Took.TotalSeconds:0.00} s, this app {r.OwnCpu:0}% of it" : null,
                    ["textToAnswerSeconds"] = askClaude ? Math.Round(turn.TextToAnswer.TotalSeconds, 2) : null,
                    ["whisperLoadSeconds"] = load is { } l ? Math.Round(l.Load.TotalSeconds, 2) : null,
                    ["privateMbBeforeLoad"] = load is { } l2 ? l2.Before / 1_000_000 : null,
                    ["privateMbAfterLoad"] = load is { } l3 ? l3.After / 1_000_000 : null,
                    ["privateMbBeforeTurn"] = memoryBefore / 1_000_000,
                    ["privateMbAfterTurn"] = AgentWhisper.PrivateBytes() / 1_000_000,
                });
            }
            report["turns"] = turns;
            var model = AgentWhisper.Find(_e.Settings.Agent.WhisperModel);
            if (model is not null && AgentWhisper.ModelFile(model) is { } file) report["model"] = $"{file} ({new FileInfo(file).Length:N0} bytes)";
            report["signIn"] = JsonSerializer.SerializeToNode(await ClaudeAgent.SignInAsync(_e.Settings.Agent.ClaudePath));
        }
        catch (Exception ex)
        {
            report["failed"] = ex.ToString();
            Log.Error("agent check", "the check stopped", ex);
        }
        report["ended"] = DateTime.Now.ToString("s");
        await File.WriteAllTextAsync(Path.Combine(outDir, "check.json"), report.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        Close();
    }

    /// <summary>
    /// The tools for his 12-07 01:35 UTC question ("which item do you recommend, sort of thing, like price to improvement ratio. If I did like a gear
    /// search."), called as the pipe calls them in this check run's TestMode - no trade-site request, no Ctrl+C - each answer written whole: search_listings
    /// (no search to read, a name nobody has, an id that cannot be read, then a readable id with the check's fixture listings, 15 taken up to 20 and 30),
    /// recent_checks with listings (none in the list, then a check of the fixture's: his ring against the fixture listings, graded by the page's own
    /// verdicts), price_check with price: false (hovered "would", the ring's text read, the fixture's check read). The fixture's sellers are made up.
    /// </summary>
    async Task<JsonArray> ListingToolsCheckAsync(AgentToolRegistry tools)
    {
        const string ringText = "Item Class: Rings\nRarity: Rare\nGale Coil\nSapphire Ring\n--------\nItem Level: 75\n--------\n+18% to Cold Resistance (implicit)\n" +
                                "--------\n+35% to Fire Resistance\n+60 to maximum Life";
        // A readable search id: {"query": {"status": {"option": "securable"}, "type": "Sapphire Ring", "stats": [... fire resistance at least 30]}},
        // gzip and base64url as the site's long ids are (MonitorService.DecodeQuery).
        const string fixtureId = "H4sIAAAAAAAACjWNWwrCMBQFtyLnO4iklcJdhn5Kkdhe9UJMYx5iCdm7RPHvwMxwCp6ZwwoqiMmkHNtafJLFgRB5ysFcLKMqpNUzCEfj_V0Cbw7iblDfLIJO5S8YN0PhKjZx-AGZQeC3tzJJ2rbg3HWD3ute9wMUXsZmbscPcaBuV-tYx1o_xShc-ZwAAAA";
        // Three listings as the trade site's fetch gives them (Listing.Parse reads them): a cheap one with better fire resistance and a little less life
        // (in person, a whisper); one for a divine with a fractured life line and a Travel to Hideout token (instant buyout); a corrupted one with a
        // desecrated line, a rune and no life.
        const string fixtureListings = """
            [
              {"id":"check-fx-1","listing":{"indexed":"2026-12-06T09:00:00Z","stash":{"name":"Sale","x":0,"y":0},"whisper":"@FixtureSellerOne Hi, I would like to buy your Storm Loop","account":{"name":"FixtureSellerOne#1111"},"price":{"type":"~price","amount":40,"currency":"exalted"}},
               "item":{"name":"Storm Loop","typeLine":"Sapphire Ring","baseType":"Sapphire Ring","rarity":"Rare","frameType":2,"ilvl":78,"identified":true,
                "implicitMods":[{"description":"+19% to [Resistances|Cold Resistance]","hash":"stat.implicit.stat_4220027924","mods":[]}],
                "explicitMods":[{"description":"+41% to [Resistances|Fire Resistance]","hash":"stat.explicit.stat_3372524247","mods":[{"name":"of the Volcano","tier":"S1","level":71,"magnitudes":[{"hash":"explicit.stat_3372524247","min":41,"max":45}]}]},
                                {"description":"+55 to maximum Life","hash":"stat.explicit.stat_3299347043","mods":[{"name":"Virile","tier":"P3","level":44,"magnitudes":[{"hash":"explicit.stat_3299347043","min":55,"max":69}]}]}]}},
              {"id":"check-fx-2","listing":{"indexed":"2026-12-05T18:30:00Z","stash":{"name":"Shop","x":2,"y":0},"hideout_token":"check-run-token","account":{"name":"FixtureSellerTwo#2222"},"price":{"type":"~b/o","amount":1,"currency":"divine"}},
               "item":{"name":"Rune Band","typeLine":"Sapphire Ring","baseType":"Sapphire Ring","rarity":"Rare","frameType":2,"ilvl":82,"identified":true,
                "implicitMods":[{"description":"+20% to [Resistances|Cold Resistance]","hash":"stat.implicit.stat_4220027924","mods":[]}],
                "fracturedMods":[{"description":"+70 to maximum Life","hash":"stat.fractured.stat_3299347043","mods":[{"name":"Rotund","tier":"P2","level":60,"magnitudes":[{"hash":"fractured.stat_3299347043","min":70,"max":84}]}]}],
                "explicitMods":[{"description":"+30% to [Resistances|Fire Resistance]","hash":"stat.explicit.stat_3372524247","mods":[{"name":"of the Kiln","tier":"S4","level":36,"magnitudes":[{"hash":"explicit.stat_3372524247","min":26,"max":30}]}]}]}},
              {"id":"check-fx-3","listing":{"indexed":"2026-12-04T12:00:00Z","stash":{"name":"Shop","x":4,"y":0},"whisper":"@FixtureSellerThree Hi, I would like to buy your Grim Twine","account":{"name":"FixtureSellerThree#3333"},"price":{"type":"~price","amount":15,"currency":"exalted"}},
               "item":{"name":"Grim Twine","typeLine":"Sapphire Ring","baseType":"Sapphire Ring","rarity":"Rare","frameType":2,"ilvl":80,"identified":true,"corrupted":true,
                "sockets":[{"group":0,"type":"rune"}],
                "implicitMods":[{"description":"+18% to [Resistances|Cold Resistance]","hash":"stat.implicit.stat_4220027924","mods":[]}],
                "explicitMods":[{"description":"+36% to [Resistances|Fire Resistance]","hash":"stat.explicit.stat_3372524247","mods":[{"name":"of the Furnace","tier":"S2","level":60,"magnitudes":[{"hash":"explicit.stat_3372524247","min":36,"max":40}]}]}],
                "desecratedMods":[{"description":"+12% to [Resistances|Lightning Resistance]","hash":"stat.desecrated.stat_1671376347","mods":[{"name":"","tier":"S7","level":1,"magnitudes":[{"hash":"desecrated.stat_1671376347","min":11,"max":15}]}]}]}}
            ]
            """;
        var listings = new List<PoE2PriceTool.Net.Listing>();
        using (var doc = JsonDocument.Parse(fixtureListings))
            foreach (var r in doc.RootElement.EnumerateArray())
                if (PoE2PriceTool.Net.Listing.Parse(r) is { } l) listings.Add(l);
        CheckEntry? fixtureCheck = null;
        var results = new JsonArray();
        foreach (var (name, args) in new (string, string)[]
                 {
                     ("search_listings", "{}"), ("search_listings", "{\"name\":\"no such search\"}"),
                     ("search_listings", "{\"search\":\"https://www.pathofexile.com/trade2/search/poe2/Standard/Ab12Cd34\"}"),
                     ("#listings-fixture", "{}"),
                     ("search_listings", "{\"search\":\"https://www.pathofexile.com/trade2/search/poe2/Standard/" + fixtureId + "\",\"count\":15}"),
                     ("search_listings", "{\"search\":\"" + fixtureId + "\",\"count\":30}"),
                     ("recent_checks", "{\"listings\":true}"),
                     ("#check-fixture", "{}"),
                     ("recent_checks", "{\"listings\":true}"),
                     ("price_check", "{\"price\":false}"),
                     ("price_check", "{\"source\":\"text\",\"price\":false,\"text\":" + JsonSerializer.Serialize(ringText) + "}"),
                     ("price_check", "{\"source\":\"recent\",\"price\":false}"),
                     ("#fixtures-clear", "{}"),
                 })
        {
            switch (name)
            {
                case "#listings-fixture":
                    SetListingsFixtureForCheck(listings);
                    results.Add(new JsonObject { ["step"] = $"the check's {listings.Count} fixture listings given to search_listings (TestMode: answered as if fetched)" });
                    continue;
                case "#check-fixture":
                {
                    // His ring as a copy (no tier lookup: it can search), its "normalized" price holding the fixture listings, measured on fire resistance
                    // and life - as the price check fixture (POE2PT_CHECK_FIXTURE) makes a check.
                    if (_e.Stats is null || _e.Names is null || PoE2PriceTool.Clipboard.CopiedItemParser.Parse(ringText) is not { } copied)
                    {
                        results.Add(new JsonObject { ["step"] = "the fixture's check NOT made: the app's data is not loaded" });
                        continue;
                    }
                    var read = PoE2PriceTool.Clipboard.CopiedItemReader.ToTradeItem(copied, _e, _e.Settings.Pricing.MergeIdenticalLines);
                    fixtureCheck = new CheckEntry { Copied = copied, Item = read.Item, Unmatched = read.Unmatched, Parts = read.Parts, OwnItem = true, TiersResolved = true };
                    fixtureCheck.Normalized = new PoE2PriceTool.Pricing.PriceResult("similar", null, listings.Count, "the check run's fixture")
                    {
                        MatchBase = true, League = _e.Settings.League, SearchId = "check-run-fixture", Listings = listings,
                        Measures =
                        [
                            new PoE2PriceTool.Pricing.Measure("+#% to Fire Resistance", new Dictionary<string, double> { ["stat_3372524247"] = 1 }),
                            new PoE2PriceTool.Pricing.Measure("+# to maximum Life", new Dictionary<string, double> { ["stat_3299347043"] = 1 }),
                        ],
                    };
                    _checks.Insert(0, fixtureCheck);
                    fixtureCheck.Show(_e.Format);
                    results.Add(new JsonObject { ["step"] = "a check of his ring put at the top of the Price check page's list, with the fixture listings as its normalized price's" });
                    continue;
                }
                case "#fixtures-clear":
                    SetListingsFixtureForCheck(null);
                    if (fixtureCheck is not null) _checks.Remove(fixtureCheck);
                    results.Add(new JsonObject { ["step"] = "the fixtures taken away (the list as it was)" });
                    continue;
            }
            var t = Stopwatch.StartNew();
            var (text, error) = await tools.CallAsync(name, (JsonObject)JsonNode.Parse(args)!, CancellationToken.None);
            results.Add(new JsonObject
            {
                ["tool"] = name, ["args"] = args.Length > 200 ? args[..200] + "..." : args, ["ms"] = Math.Round(t.Elapsed.TotalMilliseconds), ["error"] = error,
                ["answer"] = text.Length > 12_000 ? text[..12_000] + "..." : text, ["page"] = AgentPageName(),
            });
        }
        return results;
    }

    /// <summary>His notes (every // line) of the file as it is, found in the would-be file in the same order: "kept 40 of 40".</summary>
    static string CommentsKept(string before, string after)
    {
        var notes = before.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.TrimStart().StartsWith("//", StringComparison.Ordinal)).ToList();
        var lines = after.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int kept = 0, at = 0;
        foreach (var note in notes)
        {
            var found = lines.IndexOf(note, at);
            if (found < 0) continue;
            kept++;
            at = found + 1;
        }
        return $"kept {kept} of {notes.Count} note lines{(kept == notes.Count ? "" : " - NOTES LOST")}";
    }

    /// <summary>The relay program started as Claude Code starts it (its MCP config's command and args), through initialize, tools/list and one tools/call.</summary>
    static async Task<JsonObject> RelayHandshakeAsync(string pipe)
    {
        var result = new JsonObject();
        var t = Stopwatch.StartNew();
        var psi = new ProcessStartInfo(ClaudeAgent.RelayPath)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add("--pipe");
        psi.ArgumentList.Add(pipe);
        using var p = Process.Start(psi)!;
        AgentJob.Add(p);
        async Task<JsonObject?> Rpc(int id, string method, JsonObject? @params)
        {
            await p.StandardInput.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params ?? [] }.ToJsonString());
            await p.StandardInput.FlushAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (await p.StandardOutput.ReadLineAsync(cts.Token) is { } line)
                if (JsonNode.Parse(line) is JsonObject o && (int?)o["id"] == id) return o;
            return null;
        }
        try
        {
            var init = await Rpc(1, "initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "check", ["version"] = "1" },
            });
            result["initialize"] = $"{t.Elapsed.TotalMilliseconds:0} ms: server {init?["result"]?["serverInfo"]?.ToJsonString()}";
            await p.StandardInput.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }.ToJsonString());
            await p.StandardInput.FlushAsync();
            var list = await Rpc(2, "tools/list", null);
            result["tools"] = string.Join(", ", (list?["result"]?["tools"] as JsonArray ?? []).Select(x => (string?)x?["name"]));
            var call = await Rpc(3, "tools/call", new JsonObject { ["name"] = "prices_and_meters", ["arguments"] = new JsonObject() });
            var text = (string?)call?["result"]?["content"]?[0]?["text"] ?? call?.ToJsonString() ?? "no answer";
            result["call"] = $"{t.Elapsed.TotalMilliseconds:0} ms total: {(text.Length > 300 ? text[..300] + "..." : text)}";
        }
        catch (Exception ex) { result["failed"] = ex.Message; }
        finally
        {
            try { p.StandardInput.Close(); } catch (IOException) { }
            if (!p.WaitForExit(3000)) p.Kill();
            result["stderr"] = (await p.StandardError.ReadToEndAsync()).Trim();
        }
        return result;
    }

    /// <summary>A WAV file's samples as 16 kHz mono floats (16-bit PCM, any rate and channel count: channels averaged, the rate stepped linearly).</summary>
    static float[] ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int channels = 1, rate = AgentMic.SampleRate, bits = 16, at = 12;
        ReadOnlySpan<byte> data = default;
        while (at + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, at, 4);
            var size = BitConverter.ToInt32(bytes, at + 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(bytes, at + 10);
                rate = BitConverter.ToInt32(bytes, at + 12);
                bits = BitConverter.ToInt16(bytes, at + 22);
            }
            else if (id == "data") data = bytes.AsSpan(at + 8, Math.Min(size, bytes.Length - at - 8));
            at += 8 + size + (size & 1);
        }
        if (bits != 16) throw new InvalidDataException($"{path}: {bits}-bit, the check reads 16-bit PCM");
        var frames = data.Length / 2 / channels;
        var mono = new float[frames];
        for (var f = 0; f < frames; f++)
        {
            double sum = 0;
            for (var c = 0; c < channels; c++) sum += BitConverter.ToInt16(data.Slice((f * channels + c) * 2, 2)) / 32768.0;
            mono[f] = (float)(sum / channels);
        }
        if (rate == AgentMic.SampleRate) return mono;
        var outLength = (int)((long)frames * AgentMic.SampleRate / rate);
        var result = new float[outLength];
        for (var i = 0; i < outLength; i++)
        {
            var src = i * (double)rate / AgentMic.SampleRate;
            var j = (int)src;
            var frac = src - j;
            result[i] = (float)(mono[Math.Min(j, frames - 1)] * (1 - frac) + mono[Math.Min(j + 1, frames - 1)] * frac);
        }
        return result;
    }
}
