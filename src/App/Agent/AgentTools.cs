using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using PoE2PriceTool.Monitoring;

namespace PoE2PriceTool.App.Agent;

/// <summary>One tool the agent offers Claude Code (through the MCP relay): its name, what it does, its arguments' JSON schema and what it runs.</summary>
public sealed record AgentTool(string Name, string Description, JsonObject InputSchema, Func<JsonObject, CancellationToken, Task<string>> Run);

/// <summary>A tool's answer that is a refusal or a mistake in its arguments (said to Claude Code as an error, not logged as one).</summary>
public sealed class AgentToolException(string message) : Exception(message);

/// <summary>
/// What the tools read and call: the app's engine, its window thread, its price monitors, and the window's part of a settings change.
/// </summary>
public sealed class AgentToolContext
{
    public required Engine Engine { get; init; }
    /// <summary>The window's thread: tools that read what the window owns (the header, the monitors, the settings) run on it.</summary>
    public required Dispatcher Ui { get; init; }
    public required Func<MonitorService?> Monitors { get; init; }
    /// <summary>Claude's check runs: settings_set changes nothing.</summary>
    public required bool TestMode { get; init; }
    /// <summary>The window's redraw after settings_set changed these settings ("league", "pricesIn" ...); called on the window thread.</summary>
    public required Func<IReadOnlyList<string>, Task> SettingsApplied { get; init; }
    /// <summary>The window's part after json_update changed a config file (its name): the engine reads it again and the pages that show it redraw.</summary>
    public Func<string, Task>? ConfigChanged { get; init; }
    /// <summary>The screen tools (part 2), added by the window (MainWindow.AgentScreens.cs); null without a window.</summary>
    public Action<AgentToolRegistry>? AddScreenTools { get; init; }
    /// <summary>data_refresh built data/game again: the window's Compendium page builds its index again from the new set (on the window thread).</summary>
    public Func<PoE2PriceTool.GameFiles.GameDataSet, Task>? GameDataChanged { get; init; }
    /// <summary>recent_checks with listings: true - the window's newest checks (how many) with the listings each compared against his item and the Price
    /// check page's verdicts (MainWindow.AgentScreens.cs); null without a window.</summary>
    public Func<int, CancellationToken, Task<string>>? CheckListings { get; init; }
}

/// <summary>
/// The agent's tools, by name. Dillon 12-06 17:33: "It can like open up pages for you. So maybe a bit like an MCP. And then also it can like make changes to
/// itself, like update JSONs, refresh from like rerun the crawler, recheck for new files." The tools he listed (17:50 UTC) come in two parts: part 1 (here) reads
/// Core's data and the existing services and touches no screen; part 2 (AddScreenTools, below) adds the screen tools after the UI session's round.
/// THREADS: CallAsync is safe from any thread (the pipe's); each tool hops to the window thread itself when it reads what the window owns.
/// </summary>
public sealed class AgentToolRegistry
{
    readonly Dictionary<string, AgentTool> _tools = new(StringComparer.Ordinal);

    public void Add(AgentTool tool) => _tools[tool.Name] = tool;

    public IReadOnlyCollection<AgentTool> All => _tools.Values;

    /// <summary>The tools as MCP lists them: name, description, inputSchema.</summary>
    public JsonArray ListJson() =>
        new([.. _tools.Values.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name,
            ["description"] = t.Description,
            ["inputSchema"] = t.InputSchema.DeepClone(),
        })]);

    /// <summary>
    /// The longest a call is answered in. CLAUDE-CHOICE(tool-deadline-45s): a call not done in 45 s answers "still working" with a job number and runs on
    /// as a job (job_status gives its answer) | IMPLIES: the relay's 60 s limit is never reached, so the model never sees a timeout and asks a second time
    /// for something still running (a second search).
    /// </summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(45);

    /// <summary>Runs a tool: its text, and whether it is an error. Never throws (a tool that fails is logged and answered as an error). A call past the
    /// Deadline - counted from when Claude Code made the call: `waited` (the relay says how long the call waited before it reached the pipe) plus the
    /// time from here - answers "still working" and goes on as a job.</summary>
    public async Task<(string Text, bool Error)> CallAsync(string name, JsonObject args, CancellationToken ct, TimeSpan waited = default)
    {
        if (!_tools.TryGetValue(name, out var tool)) return ($"The price tool has no tool named \"{name}\".", true);
        CancellationToken refused;
        lock (_turnGate)
        {
            if (_refusing)
            {
                Count(name + " refused (the question was cancelled)");
                Log.Info($"Agent: {name} refused - he cancelled the question (agent-cancel-refuses-late-tools); nothing was done.");
                return (CancelledAnswer, true);
            }
            refused = _calls.Token;
        }
        var key = Canonical(args);
        if (Gate(name, key) is { } answer) return answer;
        Log.Detail($"Agent tool {name} {args.ToJsonString()}");
        var took = System.Diagnostics.Stopwatch.StartNew();
        CallForCheck?.Invoke(name, null);
        // Not disposed here: a call past the Deadline goes on as a job with this token (the app's stop and the cancel still reach it).
        var callCt = CancellationTokenSource.CreateLinkedTokenSource(ct, refused);
        var running = RunAsync(tool, name, args, callCt.Token);
        var left = Deadline - waited;
        var done = await Task.WhenAny(running, Task.Delay(left > TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1), CancellationToken.None));
        var result = done == running ? await running : (AgentTools.AdoptJob(name, running), false);
        if (refused.IsCancellationRequested)
        {
            // agent-cancel-refuses-late-tools: a call running at the cancel was stopped (its token); what it answered is not given to Claude Code.
            Count(name + " stopped (the question was cancelled)");
            Log.Info($"Agent: {name} stopped - he cancelled the question while it ran (agent-cancel-refuses-late-tools).");
            result = (CancelledAnswer, true);
        }
        CallForCheck?.Invoke(name, took.Elapsed);
        Ran(name, args.ToJsonString(), key, result);
        return result;
    }

    /// <summary>Claude's check runs only (round 17 part H, MainWindow.AgentCheckH.cs): told when a call starts (null) and ends (its time), on the
    /// pipe's thread. Nothing sets it in his app.</summary>
    internal static Action<string, TimeSpan?>? CallForCheck;

    // ---- one question's tools (round 17 fix pass, F2) ----

    /// <summary>
    /// The tools that make trade-site searches: one of them called again with the same arguments within one question is answered with its first answer.
    /// </summary>
    static readonly HashSet<string> SearchingTools = new(StringComparer.Ordinal) { "item_search", "price_check_new_item", "price_check", "search_listings" };

    readonly object _turnGate = new();
    bool _inQuestion, _handedOff;

    /// <summary>
    /// Round 17 TH3. CLAUDE-CHOICE(agent-cancel-refuses-late-tools) - the lead session's, 12-07 21:4x UTC: from a cancel (Ctrl+F9 or the panel's
    /// Cancel while Claude Code answers) until the next question is sent to Claude Code, every tool call is answered "cancelled" and not run, and a
    /// call running at the cancel has its work stopped (its token) and is answered "cancelled" - whether Claude Code took the interrupt or not |
    /// IMPLIES: a page switch, a search or a settings change Claude Code asks for after his Ctrl+F9 never happens (VERIFIED by the lead on the real
    /// Claude Code: its MCP call was still running after the interrupt); a tool's work already done before the cancel stays done, and a tool that
    /// does not watch its token may still finish its step in the app (its answer is dropped).
    /// </summary>
    bool _refusing;
    CancellationTokenSource _calls = new();
    const string CancelledAnswer = "Cancelled: the player cancelled this question, so this tool did nothing. Stop now and wait for his next question.";

    /// <summary>agent-cancel-refuses-late-tools: the cancel - tool calls refused, the running ones stopped. Any thread.</summary>
    public void RefuseCalls()
    {
        CancellationTokenSource running;
        lock (_turnGate)
        {
            if (_refusing) return;
            _refusing = true;
            running = _calls;
        }
        try { running.Cancel(); }
        catch (AggregateException ex) { Log.Error("agent", "a tool's stop after the cancel failed", ex); }
    }

    /// <summary>agent-cancel-refuses-late-tools: the next question is sent - tool calls run again. Any thread.</summary>
    public void AcceptCalls()
    {
        lock (_turnGate)
        {
            if (!_refusing) return;
            _refusing = false;
            _calls = new CancellationTokenSource(); // the cancelled one is left to the collector (a call may still hold its token)
        }
    }

    /// <summary>Claude's check runs only: tool calls are refused now (a cancel and no question sent since).</summary>
    internal bool RefusingForCheck { get { lock (_turnGate) return _refusing; } }
    readonly List<(string Name, string Args, string Key, string Result, bool Error)> _question = [], _turn = [];
    readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    /// <summary>
    /// His words (12-07): going over the trade site's request limit locks him out for about 5 minutes - so one question never runs a trade search twice.
    /// CLAUDE-CHOICE(agent-handover-no-repeat): while a question runs, (1) once the commands model has called hand_to_search_model, every other tool it
    /// calls in that turn is refused ("handed to the search model") and not run; (2) a searching tool (item_search, price_check_new_item, price_check,
    /// search_listings) called again with the same arguments in the same question - by either model - answers the first call's answer and is not run;
    /// (3) the question handed to the item-search model names the tools the commands model ran before handing over, with a short result, and says a search
    /// already run is not to be run again (AgentMode.HandOverQuestion) | IMPLIES: a hand-over never repeats a search the quick model already made, and the
    /// quick model's tool calls after its hand-over do nothing; a search with other arguments (another line, another number) still runs - that one is
    /// left to the rule in the question's words. Tools called with no question running (Claude's checks call them directly) are not gated.
    /// </summary>
    (string Text, bool Error)? Gate(string name, string key)
    {
        lock (_turnGate)
        {
            if (!_inQuestion) return null;
            if (name == ClaudeAgent.HandOffTool)
            {
                _handedOff = true;
                return null;
            }
            if (_handedOff)
            {
                Count(name + " refused (after the hand-over)");
                Log.Info($"Agent: {name} refused - the quick model had handed the question to the search model.");
                return ("Handed to the search model: this tool was not run. End your turn now, with no text.", true);
            }
            if (SearchingTools.Contains(name) && _question.FirstOrDefault(r => r.Name == name && r.Key == key && !r.Error) is { Name: not null } done)
            {
                Count(name + " answered again without running (same arguments, same question)");
                Log.Info($"Agent: {name} not run again - the same search already ran for this question; its answer is given again.");
                return ("Already run for this question, so not run again (the trade site's limit). Its answer: " + done.Result, false);
            }
            return null;
        }
    }

    void Ran(string name, string args, string key, (string Text, bool Error) result)
    {
        lock (_turnGate)
        {
            Count(name + " ran");
            if (!_inQuestion) return;
            _question.Add((name, args, key, result.Text, result.Error));
            _turn.Add((name, args, key, result.Text, result.Error));
        }
    }

    void Count(string what) => _counts[what] = _counts.GetValueOrDefault(what) + 1;

    /// <summary>A question begins (AgentMode): its tools are gated until EndQuestion.</summary>
    public void BeginQuestion()
    {
        lock (_turnGate)
        {
            _inQuestion = true;
            _handedOff = false;
            _question.Clear();
            _turn.Clear();
        }
    }

    /// <summary>One model's turn begins within the question (the commands model's, then the item-search model's after a hand-over).</summary>
    public void BeginTurn()
    {
        lock (_turnGate)
        {
            _handedOff = false;
            _turn.Clear();
        }
    }

    public void EndQuestion()
    {
        lock (_turnGate)
        {
            _inQuestion = false;
            _handedOff = false;
        }
    }

    /// <summary>The tools that ran in this turn (not the hand-over), with their arguments and answers.</summary>
    public IReadOnlyList<(string Name, string Args, string Result, bool Error)> RanThisTurn()
    {
        lock (_turnGate) return [.. _turn.Where(r => r.Name != ClaudeAgent.HandOffTool).Select(r => (r.Name, r.Args, r.Result, r.Error))];
    }

    /// <summary>Claude's check: how many times each tool ran, was refused or was answered again.</summary>
    internal IReadOnlyDictionary<string, int> CountsForCheck()
    {
        lock (_turnGate) return new Dictionary<string, int>(_counts);
    }

    internal void ClearCountsForCheck()
    {
        lock (_turnGate) _counts.Clear();
    }

    /// <summary>The arguments as one text whatever the order of their names (two models may write them in another order).</summary>
    static string Canonical(JsonNode? node) => node switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
        null => "null",
        _ => node.ToJsonString(),
    };

    static async Task<(string Text, bool Error)> RunAsync(AgentTool tool, string name, JsonObject args, CancellationToken ct)
    {
        try { return (await tool.Run(args, ct), false); }
        catch (AgentToolException ex) { return (ex.Message, true); }
        catch (OperationCanceledException) { return ($"{name} was stopped.", true); }
        catch (Exception ex)
        {
            Log.Error("agent", $"the tool {name} failed", ex, new { args = args.ToJsonString() });
            return ($"{name} failed: {ex.Message}", true);
        }
    }
}

/// <summary>Part 1's tools (the brief's list): prices_and_meters, recent_checks, monitor_status, compendium_search, campaign_state, app_log, settings_get,
/// settings_set. None reaches the trade site; settings_set's league change prices the header again through the app's own path (RequestGuard).</summary>
public static partial class AgentTools
{
    static readonly JsonSerializerOptions Out = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AgentToolRegistry Create(AgentToolContext c)
    {
        var r = new AgentToolRegistry();
        r.Add(PricesAndMeters(c));
        r.Add(RecentChecks(c));
        r.Add(MonitorStatus(c));
        r.Add(CompendiumSearch());
        r.Add(CampaignStateTool(c));
        r.Add(AppLog());
        r.Add(SettingsGet(c));
        r.Add(SettingsSet(c));
        // Part 2 (Dillon 12-06 17:50 UTC): the tools that change the app's data, then the window's screen tools.
        r.Add(JsonUpdate(c));
        r.Add(CrawlerRun(c));
        r.Add(DataRefresh(c));
        r.Add(JobStatus());
        r.Add(HandToSearchModel());
        c.AddScreenTools?.Invoke(r);
        return r;
    }

    /// <summary>
    /// T69 (Dillon 12-07 16:4x UTC: "only really like the item search could probably needed to be done in Opus"): the commands model hands a question
    /// over with this tool (its rules: ClaudeAgent.CommandsRules). The tool itself only answers; the app sees the call in Claude Code's stream when the
    /// turn ends and asks the same question again with the item-search model (AgentMode.AskClaudeAsync).
    /// CLAUDE-CHOICE(agent-model-split): every question goes to the commands model first; an item search made from his description is handed to the
    /// item-search model, which the app asks the same question again, in the same conversation | IMPLIES: a handed-over question costs the commands
    /// model's short turn before the larger model's answer; the conversation holds the question twice (once per model).
    /// </summary>
    static AgentTool HandToSearchModel() => new(ClaudeAgent.HandOffTool,
        "Hands this question to the item-search model (a larger model). Call it once, as your only action, when your rules say a question needs it " +
        "(an item search he describes, which item to buy, a project or monitor from a described item, a described loot filter change, a question needing " +
        "more than three tool calls); " +
        "then end your turn with no text. The app asks the item-search model the same question.",
        Schema(("why", "string", "In a few words, why it needs the item-search model")),
        (args, _) => Task.FromResult("Handed over: the item-search model answers this question now. End your turn now, with no text."));

    // ---- part 2 ----

    /// <summary>
    /// Part 2: the tools that change a screen or the app's data - his 17:50 UTC list: "changes different tabs for you. It can like do a price
    /// check for you. It can like build a item search. It can move an item from item search to price monitor. It can stop price monitors. It can move a item
    /// search to a live search. It can like switch tabs ... go to campaign act 3, the Grellwood ... Pull up modifiers, find me this thing, create a project for
    /// a T1 physical ring with 30% elemental resistance ... Can you ID this stash tab ... Find me this skill gem as well, search in the compendium ... rerun
    /// crawler against PoE2DB. Go ahead and update JSONs, like check like path of building, or like update new data from path of building".
    /// The screen tools are the window's (MainWindow.AgentScreens.cs: switch_tab, open_compendium, price_check, item_search, search_to_monitor,
    /// search_to_live, stop_monitors, crafting_project, price_stash_tab), added through AgentToolContext.AddScreenTools; the data tools are
    /// AgentTools.Data.cs (json_update, crawler_run, data_refresh, job_status). One that reaches the trade site goes through the engine's own clients
    /// (RequestGuard); in Claude's check runs none sends anything.
    /// </summary>

    // ---- prices_and_meters ----

    static AgentTool PricesAndMeters(AgentToolContext c) => new("prices_and_meters",
        "The price tool's currency prices (the Currency Exchange's, as its header shows them: each in exalts, divines and chaos) and the trade site's " +
        "request meters (searches and fetches used per window, waits, locks). Pass items to price other exchange items by name. A divine's worth in exalts " +
        "is divineInExalts.",
        Schema(("items", "string[]", "Other exchange items to price, by name (\"Orb of Annulment\")")),
        async (args, ct) =>
        {
            var asked = StrList(args, "items");
            return await c.Ui.InvokeAsync(() =>
            {
                var e = c.Engine;
                var divine = e.ExPer("divine");
                var chaos = e.ExPer("chaos");
                object Price(string name)
                {
                    var rate = FindRate(e, name);
                    if (rate is null) return new { name, note = "the exchange has no price for it" };
                    return new
                    {
                        name = rate.Name,
                        exalts = Round(rate.Ex),
                        divines = divine is { } d ? Round(rate.Ex / d) : (double?)null,
                        chaos = chaos is { } ch ? Round(rate.Ex / ch) : (double?)null,
                        shown = e.Format(rate.Ex),
                        mostTradedAgainst = rate.Via,
                    };
                }
                var set = e.Header.Current;
                return Json(new
                {
                    league = e.Settings.League,
                    pricesIn = e.PricesIn,
                    divineInExalts = divine is { } dv ? Round(dv) : (double?)null,
                    chaosInExalts = chaos is { } cv ? Round(cv) : (double?)null,
                    asOf = e.Rates.AsOfUtc == default ? null : e.Rates.AsOfUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    from = "the Currency Exchange's newest finished hour of trades, in the market each item trades most in (the header's prices)",
                    header = new { set = Config.HeaderConfig.NameOf(set, e.Header.ShowingIndex), items = set.Items.Select(Price).ToList() },
                    asked = asked.Count > 0 ? asked.Select(Price).ToList() : null,
                    meters = e.Guard.Status().OrderBy(p => p.Policy, StringComparer.Ordinal).Select(p => new
                    {
                        policy = p.Policy,
                        used = p.Rules.Select(x => $"{x.Used}/{x.Allowed} per {x.PeriodSec} s").ToList(),
                        nextFreeInSeconds = p.NextFreeUtc is { } n ? Math.Max(0, Math.Round((n - DateTime.UtcNow).TotalSeconds)) : (double?)null,
                        lockedForSeconds = p.LockedUntilUtc is { } l ? Math.Max(0, Math.Round((l - DateTime.UtcNow).TotalSeconds)) : (double?)null,
                        waiting = p.Waiting > 0 ? p.Waiting : (int?)null,
                    }).ToList(),
                });
            }, DispatcherPriority.Normal, ct);
        });

    /// <summary>
    /// An exchange price by name: the exact name, else the names that start with the words, else those that hold them, the most traded first.
    /// CLAUDE-CHOICE(agent-rate-by-name): a name that is not exact takes the most traded match ("divine" is the Divine Orb) | IMPLIES: a vague name
    /// prices the most traded item it fits; the answer names the item it priced.
    /// </summary>
    static Pricing.Rate? FindRate(Engine e, string name)
    {
        var n = name.Trim();
        if (n.Length == 0) return null;
        if (e.Rates.ByName(n) is { } exact) return exact;
        var named = e.Rates.All.Values.Where(r => r.Name != r.Id).ToList();
        return named.Where(r => r.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
               ?? named.Where(r => r.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase)).MaxBy(r => r.Units)
               ?? named.Where(r => r.Name.Contains(n, StringComparison.OrdinalIgnoreCase)).MaxBy(r => r.Units);
    }

    // ---- recent_checks ----

    static AgentTool RecentChecks(AgentToolContext c) => new("recent_checks",
        "His most recent price checks (data/checks.jsonl), newest first: the item (name, base, class, item level, rarity) and each price the check found, " +
        "with how many were listed and what was compared. With listings: true, the checks in the Price check page's list instead (this run of the app), " +
        "each with the listings it compared against his item - each listing's lines and price, and the page's verdict on each measured line and on " +
        "the whole listing (better, as good or worse than his). " + CompareHowTo,
        Schema(("count", "integer", "How many checks, newest first (1-20; 5 when not given, 1 with listings)"),
               ("listings", "boolean", "Each check's compared listings and their verdicts against his item (the page's list, this run of the app)")),
        async (args, ct) =>
        {
            // His 12-07 01:35 UTC question ("which item do you recommend ... like price to improvement ratio"): the check's listings, which only the
            // window's list holds (checks.jsonl keeps each listing's price, group and measures, not its lines).
            if (Bool(args, "listings") == true)
                return c.CheckListings is { } listed
                    ? await listed(Math.Clamp(Int(args, "count") ?? 1, 1, 20), ct)
                    : throw new AgentToolException("The checks' listings are the window's: there is no window in this run.");
            var count = Math.Clamp(Int(args, "count") ?? 5, 1, 20);
            var lines = await Task.Run(() => TailLines(Paths.Data("checks.jsonl"), count, 4_000_000), ct);
            var e = c.Engine;
            var checks = new List<object>();
            foreach (var line in Enumerable.Reverse(lines))
            {
                if (JsonNode.Parse(line) is not JsonObject o) continue;
                var item = o["item"] as JsonObject;
                var prices = new List<object>();
                if (o["result"] is JsonObject result)
                    foreach (var (kind, node) in result)
                        if (node is JsonObject p)
                            prices.Add(new
                            {
                                price = kind,
                                shown = p["ex"] is JsonValue v && v.TryGetValue<double>(out var ex) ? e.Format(ex) : "no price",
                                listed = (int?)p["listed"],
                                detail = (string?)p["detail"],
                            });
                checks.Add(new
                {
                    time = (string?)o["time"],
                    name = (string?)item?["name"],
                    baseType = (string?)item?["baseType"],
                    itemClass = (string?)item?["itemClass"],
                    itemLevel = (int?)item?["itemLevel"],
                    rarity = (string?)item?["rarity"],
                    prices,
                });
            }
            return Json(new { checks, note = checks.Count == 0 ? "no price check recorded yet" : null });
        });

    // ---- monitor_status ----

    static AgentTool MonitorStatus(AgentToolContext c) => new("monitor_status",
        "His price monitors (read only): each one's name, whether it is on and running, how often it searches, its last and next run, its last error, how " +
        "many listings it saw and the median price of the ones that sold.",
        Schema(),
        async (_, ct) => await c.Ui.InvokeAsync(() =>
        {
            var m = c.Monitors();
            if (m is null) return Json(new { monitors = Array.Empty<object>(), note = "the price monitors have not started yet" });
            var e = c.Engine;
            return Json(new
            {
                monitors = m.Runs.Select(r => new
                {
                    name = r.Spec.Name,
                    on = r.Spec.On,
                    running = r.Running,
                    busy = r.Busy ? r.Activity ?? "searching" : null,
                    everyMinutes = r.Spec.IntervalMinutes,
                    lastRun = Local(r.LastRunUtc),
                    nextRun = Local(r.NextRunUtc),
                    waitingForRoomUntil = Local(r.RoomWait?.AtUtc),
                    lastError = r.LastError,
                    listedLastRun = r.Latest?.Total,
                    // T78: sold = stayed away 6 h (gone under 6 h is apart), its prices in the listings' own currency - never through today's rate.
                    soldSinceStart = r.Summary.Sold,
                    goneUnder6h = r.Summary.Waiting,
                    medianSold = r.Summary.Figures() is { } sf ? $"{PoE2PriceTool.Monitoring.MonitorService.Num(sf.Median)} {sf.Currency}" : null,
                }).ToList(),
                fileProblem = m.LoadError,
            });
        }, DispatcherPriority.Normal, ct));

    // ---- app_log ----

    /// <summary>
    /// CLAUDE-CHOICE(agent-what-leaves-the-pc): app_log sends Claude the last 5 errors' message and detail (not their stacks) and up to 100 log lines;
    /// campaign_state sends the character's name, class and level | IMPLIES: these reach Anthropic on his plan as any Claude Code question does - the
    /// errors' file paths name his Windows user; nothing reads his trade-site session (POESESSID) or account name.
    /// </summary>
    static AgentTool AppLog() => new("app_log",
        "The price tool's own log, errors first: the last errors (data/errors.jsonl, newest first), then the log's last lines (data/log.txt) with its " +
        "errors and warnings listed apart.",
        Schema(("lines", "integer", "How many of the log's last lines (5-100; 20 when not given)")),
        async (args, ct) =>
        {
            var n = Math.Clamp(Int(args, "lines") ?? 20, 5, 100);
            return await Task.Run(() =>
            {
                var errors = TailLines(Paths.Data("errors.jsonl"), 5, 2_000_000).AsEnumerable().Reverse()
                    .Select(l => JsonNode.Parse(l) as JsonObject).OfType<JsonObject>()
                    .Select(o => new { time = (string?)o["time"], where = (string?)o["where"], message = (string?)o["message"], detail = (string?)o["detail"] }).ToList();
                var log = TailLines(Paths.Data("log.txt"), n, 2_000_000);
                return Json(new
                {
                    lastErrors = errors,
                    errorLines = log.Where(l => l.Contains(" ERROR ", StringComparison.Ordinal)).ToList(),
                    warningLines = log.Where(l => l.Contains(" WARN ", StringComparison.Ordinal)).ToList(),
                    lastLines = log,
                });
            }, ct);
        });

    // ---- settings_get / settings_set ----

    static AgentTool SettingsGet(AgentToolContext c) => new("settings_get",
        "The price tool's settings the agent can read and change: the league, the currency prices are shown in (pricesIn), performance mode and " +
        "load-all-at-start; also the leagues the trade site lists and the agent's own settings (read only).",
        Schema(),
        async (_, ct) => await c.Ui.InvokeAsync(() =>
        {
            var s = c.Engine.Settings;
            return Json(new
            {
                league = s.League,
                leagues = c.Engine.Leagues,
                pricesIn = c.Engine.PricesIn,
                pricesInChoices = new[] { "exalted", "divine", "chaos" },
                performanceMode = s.PerformanceMode,
                loadAllAtStart = s.LoadAllAtStart,
                agent = new { hotMicKey = s.Agent.HotMicKey, micDevice = s.Agent.MicDevice.Length > 0 ? s.Agent.MicDevice : "Windows' default", whisperModel = s.Agent.WhisperModel },
            });
        }, DispatcherPriority.Normal, ct));

    /// <summary>
    /// settings_set: only the four settings the brief names. CLAUDE-CHOICE(agent-settings-set-saves): a change is saved to settings.json at once and the
    /// window redraws what it shows (MainWindow.Agent.cs) | IMPLIES: as the Settings page's Save does; the Settings page's boxes are filled again, so an edit
    /// he had open there and not saved is replaced.
    /// CLAUDE-CHOICE(agent-settings-league-listed): a league is changed only to one the trade site's list holds, and not while the list has not loaded |
    /// IMPLIES: a misheard league name ("Forbidden Rights") is refused, never saved; offline at the start, the agent cannot change the league.
    /// CLAUDE-CHOICE(agent-settings-test-runs): in Claude's check runs nothing is changed or saved; the answer says what would have changed | IMPLIES: a
    /// check never writes his settings.json.
    /// </summary>
    static AgentTool SettingsSet(AgentToolContext c) => new("settings_set",
        "Changes the price tool's settings: league (one the trade site lists), prices_in (exalted, divine or chaos: every price in the tool), " +
        "performance_mode (true stops the window's moving background), load_all_at_start (true reads the Compendium and its pictures at the app's start). " +
        "Saved at once.",
        Schema(("league", "string", "The league to price in"), ("prices_in", "enum:exalted|divine|chaos", "The currency every price is shown in"),
            ("performance_mode", "boolean", "Performance mode on or off"), ("load_all_at_start", "boolean", "Load all data at the app's start")),
        async (args, ct) =>
        {
            var league = Str(args, "league");
            var pricesIn = Str(args, "prices_in")?.ToLowerInvariant();
            var performance = Bool(args, "performance_mode");
            var loadAll = Bool(args, "load_all_at_start");
            if (league is null && pricesIn is null && performance is null && loadAll is null)
                throw new AgentToolException("Nothing to change: give league, prices_in, performance_mode or load_all_at_start.");
            var changed = await c.Ui.InvokeAsync(() =>
            {
                var e = c.Engine;
                var s = e.Settings;
                var before = (s.League, s.PricesIn, s.PerformanceMode, s.LoadAllAtStart);
                var list = new List<string>();
                if (league is not null)
                {
                    if (e.Leagues.Count == 0)
                        throw new AgentToolException("The trade site's league list has not loaded yet, so the league is not changed (try again once it has).");
                    var name = e.Leagues.FirstOrDefault(l => l.Equals(league.Trim(), StringComparison.OrdinalIgnoreCase))
                               ?? throw new AgentToolException($"\"{league}\" is not a league the trade site lists: {string.Join(", ", e.Leagues)}.");
                    if (name != s.League) { list.Add("league"); if (!c.TestMode) s.League = name; }
                }
                if (pricesIn is not null)
                {
                    if (pricesIn is not ("exalted" or "divine" or "chaos")) throw new AgentToolException("prices_in is exalted, divine or chaos.");
                    if (pricesIn != e.PricesIn) { list.Add("pricesIn"); if (!c.TestMode) s.PricesIn = pricesIn; }
                }
                if (performance is { } p && p != s.PerformanceMode) { list.Add("performanceMode"); if (!c.TestMode) s.PerformanceMode = p; }
                if (loadAll is { } a && a != s.LoadAllAtStart) { list.Add("loadAllAtStart"); if (!c.TestMode) s.LoadAllAtStart = a; }
                if (list.Count > 0 && !c.TestMode)
                {
                    try { e.SaveSettings(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Nothing half-changed: the settings in memory go back to what settings.json holds.
                        (s.League, s.PricesIn, s.PerformanceMode, s.LoadAllAtStart) = before;
                        throw new AgentToolException($"settings.json could not be saved ({ex.Message.TrimEnd('.')}), so nothing was changed.");
                    }
                }
                return list;
            }, DispatcherPriority.Normal, ct);
            if (c.TestMode) return Json(new { changed = Array.Empty<string>(), wouldChange = changed, note = "a check run: nothing was changed" });
            if (changed.Count > 0) await await c.Ui.InvokeAsync(() => c.SettingsApplied(changed), DispatcherPriority.Normal, ct);
            return Json(new
            {
                changed,
                note = changed.Count == 0 ? "already set so" : changed.Contains("performanceMode") || changed.Contains("loadAllAtStart")
                    ? "saved; performance mode and load-all-at-start take hold where the app reads them (load-all at the next start)" : "saved and in use",
            });
        });

    // ---- helpers ----

    internal static string Json(object value) => JsonSerializer.Serialize(value, value.GetType(), Out);

    internal static double Round(double v) => Math.Round(v, Math.Abs(v) >= 100 ? 0 : Math.Abs(v) >= 10 ? 1 : 3);

    static string? Local(DateTime? utc) => utc is { } u ? u.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;

    internal static string? Str(JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;

    internal static int? Int(JsonObject args, string name) =>
        args[name] is JsonValue v ? v.TryGetValue<int>(out var i) ? i : v.TryGetValue<double>(out var d) ? (int)d
            : v.TryGetValue<string>(out var s) && int.TryParse(s, CultureInfo.InvariantCulture, out var p) ? p : null : null;

    internal static bool? Bool(JsonObject args, string name) =>
        args[name] is JsonValue v ? v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<string>(out var s) && bool.TryParse(s, out var p) ? p : null : null;

    internal static List<string> StrList(JsonObject args, string name) => args[name] switch
    {
        JsonArray a => a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "").Where(s => s.Length > 0).ToList(),
        JsonValue v when v.TryGetValue<string>(out var one) && one.Trim().Length > 0 => [one.Trim()],
        _ => [],
    };

    /// <summary>
    /// A JSON schema for a tool's arguments. Each argument's type: "string", "integer", "boolean", "string[]", or "enum:a|b|c". None is required.
    /// </summary>
    internal static JsonObject Schema(params (string Name, string Type, string Description)[] args)
    {
        var props = new JsonObject();
        foreach (var (name, type, description) in args)
        {
            JsonObject p = type switch
            {
                "string[]" => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                _ when type.StartsWith("enum:", StringComparison.Ordinal) =>
                    new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. type[5..].Split('|').Select(x => (JsonNode)x)]) },
                _ => new JsonObject { ["type"] = type },
            };
            p["description"] = description;
            props[name] = p;
        }
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["additionalProperties"] = false };
    }

    /// <summary>A file's last lines (at most `count`), read from at most its last `maxBytes`, shared (the app may be writing it). Empty when it is not there.</summary>
    internal static List<string> TailLines(string path, int count, long maxBytes)
    {
        if (!File.Exists(path)) return [];
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var from = Math.Max(0, s.Length - maxBytes);
        s.Seek(from, SeekOrigin.Begin);
        using var reader = new StreamReader(s, Encoding.UTF8);
        var text = reader.ReadToEnd();
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (from > 0 && lines.Count > 0) lines.RemoveAt(0); // the first line read may be the end of a line cut in half
        return lines.Where(l => l.Trim().Length > 0).TakeLast(count).ToList();
    }
}
