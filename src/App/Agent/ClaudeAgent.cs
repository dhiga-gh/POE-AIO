using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.App.Agent;

/// <summary>Something Claude Code did while answering, as it streams: a tool it called ("tool"), a piece of its answer ("text").</summary>
public sealed record AgentStep(string Kind, string Text);

/// <summary>A finished turn: the answer's text, the tools it called, its conversation id, how long Claude Code took, and the error when it failed.</summary>
public sealed record AgentReply(string Text, IReadOnlyList<string> Tools, string? SessionId, TimeSpan Took, string? Error, double? CostUsd)
{
    /// <summary>The model and effort the turn ran with ("haiku", "low"; "" = Claude Code's default) - each answer's log line names them (T69, T75).</summary>
    public string Model { get; init; } = "";
    public string Effort { get; init; } = "";
    /// <summary>T71: from the process's start to Claude Code's init line (its start: the program, its settings and the app's MCP relay), and to its
    /// first tool call or text; null when it never came.</summary>
    public TimeSpan? Started { get; init; }
    public TimeSpan? FirstStep { get; init; }
    /// <summary>Round 17 TH3: the turn was stopped by the start watchdog (agent-start-watchdog-20s) - no init line in time; asked again once.</summary>
    public bool WatchdogStopped { get; init; }
}

/// <summary>
/// Which model a turn goes to (T69): the commands model every question goes to first, or the item-search model a question is handed to; each with its
/// effort (T75). Model "" = Claude Code's default; Effort "" = the model's default (no --effort).
/// </summary>
public sealed record AgentModel(string Model, string Effort, bool Search)
{
    public static AgentModel Commands(Config.AgentSettings s) => new(s.CommandModel.Trim(), s.CommandEffort.Trim(), false);
    public static AgentModel ItemSearch(Config.AgentSettings s) => new(s.SearchModel.Trim(), s.SearchEffort.Trim(), true);
    /// <summary>"haiku, effort low" - for the log and the panel.</summary>
    public override string ToString() => $"{(Model.Length > 0 ? Model : "Claude Code's default model")}{(Effort.Length > 0 ? ", effort " + Effort : "")}";
}

/// <summary>Claude Code's sign-in (claude auth status): signed in or not, how (claude.ai or the Console), the plan; Error when the command did not run.</summary>
public sealed record ClaudeSignIn(bool LoggedIn, string Method, string Plan, string? Error);

/// <summary>
/// Claude Code (the claude command, on his own plan), run by the app headless for each thing he asks. Dillon 12-06 17:50 UTC, T20 (a): "I think ideally A,
/// because then we have to separately get API credits, and you might as well just run it on your own plan." / "we'd have to add like in settings, like a
/// Claude login sort of thing." The app never handles his credentials: sign-in is Claude Code's own (<see cref="SignInAsync"/>, <see cref="StartSignIn"/>).
/// Each turn is "claude -p" with stream-json output, the app's MCP relay as its only MCP server and the app's tools as its only tools; one conversation is
/// kept across turns (--session-id for the first, --resume after).
/// Since round 17 part H (T85, his "it was still relatively slow"; his log: 16.7 s from Claude Code's start to its init line): the commands model's
/// Claude Code is kept open between questions with --input-format stream-json (each question one user message; Kept, KeptFor), and started ahead of
/// the first question (WarmAsync, T86); a question handed to the item-search model still runs in a process of its own (claude-kept-open-commands-only).
/// CLAUDE-CHOICE(claude-per-turn): the item-search model's turns (and every turn in a check run with KeepOpenForCheck off) run in a process of their
/// own, resuming the conversation | IMPLIES: a question handed to the item-search model pays Claude Code's start (his log: 16.7-50.9 s on his busy PC)
/// on top of the quick model's answer; nothing of that process stays in memory after it.
/// CLAUDE-CHOICE(claude-conversation-per-run): one conversation per app run (a new one at each start) | IMPLIES: he can refer back to what he asked
/// earlier in the session; after a restart the agent starts fresh; the conversation grows all session, so each later question re-reads it on his plan.
/// THREADS: AskAsync from any thread, one at a time (a lock).
/// </summary>
public sealed class ClaudeAgent
{
    /// <summary>The MCP server's name in Claude Code: its tools are "mcp__poe2pt__&lt;tool&gt;".</summary>
    public const string ServerName = "poe2pt";

    /// <summary>
    /// CLAUDE-CHOICE(claude-turn-timeout): a question not answered in 120 s is stopped | IMPLIES: a turn that hangs (no network, a tool waiting) ends with
    /// an error in the panel instead of holding the agent.
    /// </summary>
    static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The agent's instructions (they replace Claude Code's own coding prompt).
    /// CLAUDE-CHOICE(agent-system-prompt): short spoken-style answers, every fact from a tool, never a guessed price; he hears it on a panel over the game |
    /// IMPLIES: answers are one or two sentences; the UI session's panel shows them whole.
    /// </summary>
    const string BaseInstructions =
        "You are the voice assistant inside a Path of Exile 2 price tool. The player talks to you through a hot mic key while playing the game; your answer " +
        "shows for a few seconds in a small panel over the game. Answer in one or two short plain sentences: no markdown, no lists, no preamble. Use the " +
        "price tool's tools for every fact - prices and the trade site's request meters, the recent price checks, the price monitors, the game's data " +
        "(modifiers, uniques, skill gems, zones), the campaign progress, the app's log and settings - and never guess a price or a number. The words come " +
        "through speech to text and may mishear a game name: search with the closest spelling and answer with the name the tool returns. The tools also act " +
        "in the app for him: show a page (switch_tab), open the Compendium at a section, zone, modifier, unique or gem (open_compendium), price check the " +
        "item under his mouse or a recent check (price_check), make and search an item on the Price check page (price_check_new_item), build a trade " +
        "search on the Item search page (item_search) and move a search to a price monitor " +
        "(search_to_monitor) or a live search (search_to_live), stop price monitors (stop_monitors), create a crafting project (crafting_project), " +
        "price check one of his stash tabs (price_stash_tab), change one entry of his config files (json_update), rerun the poe2db crawler (crawler_run) " +
        "and refresh the game data (data_refresh). When a tool answers that it is still working with a job number, use job_status to follow it and never " +
        "call that tool again for the same thing. price_stash_tab first answers an estimate of the trade searches: tell him the estimate, and send go: " +
        "true only after he has heard it and said go in a later turn - never in the same turn as the estimate. If he asks for something no tool can do, " +
        "say so in one sentence. " + PriceCheckControls + LootFilter;

    /// <summary>
    /// T70, Dillon 12-07 16:4x UTC: "when I asked it to search for an item, ideally they use the price check" / "It also lied to me and said that
    /// there's no place to put in DPS. It's not true." The agent's item searches go through the Price check page's New item, and its controls are named,
    /// so it never says one is not there.
    /// </summary>
    const string PriceCheckControls =
        "For an item search he describes, use price_check_new_item: it makes a New item on the Price check page as he would by hand - its base or item " +
        "class, rarity and item level; its lines, each with its value or its tier; and the item's At least boxes: DPS, Physical DPS and Elemental DPS on " +
        "a weapon, Armour, Evasion and Energy Shield on an armour piece - and searches it (the page's Search again). The Price check page also has This " +
        "base only, a tick box on each line, Accurate search and Open search: never say one of these is not there. Use item_search only when he asks for " +
        "a search on the Item search page, or when price_check_new_item says it cannot word a line.";

    /// <summary>
    /// T134, Dillon 12-17 03:07 UTC: "I'd love to describe to you what I'm doing" - his loot filter edited in words; how it is done well is the skill that
    /// comes with the app (skills/loot-filter/SKILL.md), read with how_to only when it is needed, so every other question stays short.
    /// </summary>
    const string LootFilter =
        " His loot filter (which items show on the ground, how they look and sound) is on the Loot filter page: filter_items finds items and says how they show " +
        "and why, filter_state what he has set, filter_change sets which items show, filter_look how a bracket looks and sounds, filter_bracket hides a whole bracket or shows it again, filter_borders the border colours by item level, filter_step applies, undoes, " +
        "saves, renames, opens another filter or makes a new one. Before the first filter_change or filter_look of a conversation read how_to loot-filter.";

    /// <summary>
    /// T69, Dillon 12-07 17:0x UTC: "we just give Haiku some rules around like, yeah, when it needs to escalate to Opus." The commands model's rules for
    /// handing a question to the item-search model (hand_to_search_model, AgentTools.cs). Since 12-17 03:09 UTC, his "an ability for the agent that's in
    /// there, like the Opus one", a described loot filter change goes to the larger model too; his yes to it does not.
    /// CLAUDE-CHOICE(agent-escalate-rules): it hands over a described item search, a which-to-buy judgement, a crafting project or a price monitor made
    /// from a described item, and a question that needs more than three tool calls or that a tool could not do for a reason it cannot see; all else it
    /// answers itself | IMPLIES: a "find me a crossbow with 700 physical DPS" costs the quick model's hand-over turn (seconds) and then the larger model's
    /// whole answer; page switches, prices, checks of the item under his mouse, monitors and settings stay on the quick model.
    /// </summary>
    const string CommandsRules =
        " You are the quick model. Hand the question to the item-search model with hand_to_search_model - call it once, as your only action, then end " +
        "your turn with no text - when: (1) he asks to search for, price or find an item he describes rather than one he copied: a base or item class " +
        "with lines, numbers, tiers, DPS or defences (\"find me a crossbow with 700 physical DPS\", \"a T1 life ring with resistances\"); (2) he asks " +
        "which item or listing to buy, or which is the best value; (3) he asks for a crafting project or a price monitor made from an item he describes; " +
        "(4) he describes a change to his loot filter (\"hide all white bows under 70\", \"make the divine sound louder\"); (5) answering would take more than " +
        "three tool calls, or a tool answered that it could not do what he asked and you cannot see why. Answer " +
        "everything else yourself: switching pages, the Compendium, currency prices, his recent checks, price checking the item under his mouse, the " +
        "monitors, the settings, the log, the campaign, how an item shows in his loot filter (filter_items), and his yes, no, undo or save to a loot filter " +
        "change (filter_step).";

    const string SearchRules =
        " The quick model handed you this question because it needs an item search, a loot filter change or a judgement: answer it whole. Never call hand_to_search_model.";

    /// <summary>The instructions for a turn: the shared part, then the commands model's hand-over rules or the item-search model's note.</summary>
    internal static string Instructions(AgentModel model) => BaseInstructions + (model.Search ? SearchRules : CommandsRules);

    /// <summary>The tool the commands model hands a question over with (AgentTools.HandToSearchModel).</summary>
    public const string HandOffTool = "hand_to_search_model";

    /// <summary>
    /// T75: an effort level a model refused, by model ("haiku" -> the effort and Claude Code's words), for the Settings rows to say (this app run).
    /// VERIFIED 12-07 17:2x UTC by the lead (one tiny real call per model, these flags): "--model haiku --effort low" and "--model opus --effort medium"
    /// are both accepted, so a refusal is a stand-in's case today; it is kept cheap and safe for a later model or level.
    /// CLAUDE-CHOICE(agent-effort-refused): a turn refused for its --effort before Claude Code's init line and before any tool call is asked once more
    /// without it; a refusal after either is not asked again (the panel shows it); a model that refused is sent no --effort again while its row keeps
    /// that model and that effort (the row says so); changing the row's model or effort clears it | IMPLIES: a refused level costs one extra start once,
    /// never a second run of a question's tools; his questions then run at the model's own effort until he changes the row.
    /// </summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Effort, string Message)> EffortRefused = new(StringComparer.OrdinalIgnoreCase);

    readonly object _gate = new();
    readonly SemaphoreSlim _one = new(1, 1);
    string? _session;
    bool _sessionStarted;

    /// <summary>The claude command: the setting's path when it exists, else %USERPROFILE%\.local\bin\claude.exe (the native installer's), else claude on
    /// PATH, else npm's. Null when none is found.</summary>
    public static string? FindClaude(string setting)
    {
        if (setting.Trim().Length > 0) return File.Exists(setting.Trim()) ? setting.Trim() : null;
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        if (File.Exists(local)) return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in new[] { "claude.exe", "claude.cmd" })
            {
                try { if (File.Exists(Path.Combine(dir.Trim(), name))) return Path.Combine(dir.Trim(), name); }
                catch (ArgumentException) { }
            }
        var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd");
        return File.Exists(npm) ? npm : null;
    }

    /// <summary>
    /// T73 (Dillon 12-07 16:4x UTC: "I just want to make sure that when I give this to my friend, it's going to work. And then he can log in if he
    /// needs to"): what the panel says when Claude Code is not found.
    /// CLAUDE-CHOICE(agent-not-found-words): with a path set in Settings, that the path is wrong and where to fix it; with none, where the app looked and
    /// to install Claude Code and sign in to it, or set its path in Settings > Agent | IMPLIES: his friend reads on the panel what to do, without the log.
    /// </summary>
    public static string NotFoundMessage(string setting) => setting.Trim().Length > 0
        ? $"Claude Code was not found at the path set in Settings ({setting.Trim()}). Fix it in Settings > Agent > Claude Code, or empty it to find Claude Code by itself."
        : "Claude Code is not installed on this PC (claude was not found in %USERPROFILE%\\.local\\bin or on PATH). Install Claude Code and sign in to it, or set its path in Settings > Agent.";

    /// <summary>T73: what the panel says when Claude Code is not signed in (CLAUDE-CHOICE(agent-sign-in-check-on-failure), AskAsync).</summary>
    public const string NotSignedInMessage =
        "Claude Code is not signed in on this PC. Open Settings > Agent and press Sign in (Claude Code's own sign-in opens), then ask again.";

    /// <summary>The relay program built beside the app (src/Mcp).</summary>
    public static string RelayPath => Path.Combine(AppContext.BaseDirectory, "PoE2PriceTool.Mcp.exe");

    /// <summary>Claude Code's sign-in, from "claude auth status --json" (his e-mail is not read out of it). Never throws.</summary>
    public static async Task<ClaudeSignIn> SignInAsync(string claudeSetting, CancellationToken ct = default)
    {
        var claude = FindClaude(claudeSetting);
        if (claude is null) return new(false, "", "", "Claude Code is not installed (the claude command was not found).");
        try
        {
            var psi = new ProcessStartInfo(claude) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("auth");
            psi.ArgumentList.Add("status");
            psi.ArgumentList.Add("--json");
            using var p = Process.Start(psi)!;
            var output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            var o = JsonNode.Parse(output) as JsonObject;
            return new((bool?)o?["loggedIn"] ?? false, (string?)o?["authMethod"] ?? "", (string?)o?["subscriptionType"] ?? "", null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, "", "", "claude auth status did not run: " + ex.Message);
        }
    }

    /// <summary>Opens Claude Code's own sign-in ("claude auth login") in a window of its own, for the Settings page's "Claude sign-in" row. False when the
    /// claude command was not found.</summary>
    public static bool StartSignIn(string claudeSetting)
    {
        var claude = FindClaude(claudeSetting);
        if (claude is null) return false;
        var psi = new ProcessStartInfo(claude) { UseShellExecute = true };
        psi.ArgumentList.Add("auth");
        psi.ArgumentList.Add("login");
        Process.Start(psi)?.Dispose();
        return true;
    }

    // ---- Claude Code kept open between questions (round 17 part H, T85 / T86) ----

    /// <summary>
    /// One Claude Code process kept open for the commands model (stream-json in: each question one user message on its stdin; a "result" event ends
    /// each answer). VERIFIED by the lead 12-07 18:2x UTC on one real haiku process: the second question's init line came 49 ms after it was sent and
    /// its answer 2.6 s after, on the same process and session; 18:3x UTC: a process started with nothing sent wrote only local events (no init
    /// line, nothing to the model) until its question came.
    /// </summary>
    sealed class Kept
    {
        public required Process P { get; init; }
        public required string Key { get; init; }
        public required string Session { get; init; }
        public required Stopwatch Since { get; init; }
        public readonly StringBuilder Errors = new();
        /// <summary>Its stdout's lines, read all the time by a task of its own (so what it writes while it waits never fills the pipe); completed at its end.</summary>
        public readonly System.Threading.Channels.Channel<string> Lines = System.Threading.Channels.Channel.CreateUnbounded<string>(new() { SingleReader = true, SingleWriter = true });
        public int Questions;
        public bool Prestarted;
        /// <summary>Round 17 TH3: Windows put it in the app's job at its start (AgentJob.Add).</summary>
        public bool InJob;
        /// <summary>Round 17 TH3: started in place of a kept-open one that had ended by itself (a crash) - its first question is watched.</summary>
        public bool Replaced;
        /// <summary>agent-cancel-keeps-session: guards its stdin (a question, an interrupt) and TurnOpen.</summary>
        public readonly object StdinGate = new();
        /// <summary>A question was written and its "result" line has not come yet (set by the question's write, cleared by the stdout reader).</summary>
        public bool TurnOpen;
        /// <summary>The interrupt sent for the question running (its request_id), null when none was sent.</summary>
        public string? InterruptId;
        public long InterruptAt;
        public volatile bool InterruptTaken;
        /// <summary>Its control_response, when the question's own read took it before the cancel stopped that read (DrainAsync starts from it).</summary>
        public string? InterruptAnswer;
        /// <summary>A cancelled answer being read to its end (true when its "result" came); the next question waits for it.</summary>
        public Task<bool>? Drain;
    }

    /// <summary>
    /// agent-cancel-keeps-session (the lead session T's tag, Dillon 12-07 21:25 UTC: "Okay, let's make it just 30 idle minutes then, not a cancel as
    /// well."): Ctrl+F9 while the kept-open Claude Code answers writes Claude Code's interrupt on its stdin - one line,
    /// {"type":"control_request","request_id":...,"request":{"subtype":"interrupt"}} - and kills nothing: the same process and conversation take his next
    /// question. VERIFIED by the lead 12-07 21:3x UTC on the real Claude Code (haiku): a control_response "success" 5 ms after the interrupt, the running
    /// tool call's rejected tool_result, "[Request interrupted by user for tool use]", an error_during_execution result; the next question's init line
    /// came 24 ms after its send on the same session and process. The cancelled answer's remaining lines are read and dropped up to its result
    /// (DrainAsync); the next question is written only after it.
    /// CLAUDE-CHOICE(agent-interrupt-fallback-3s): when no control_response "success" for the interrupt has come 3 s after it, the log says Claude Code did
    /// not take it; the answer's remaining tool calls are refused anyway ("cancelled", agent-cancel-refuses-late-tools) and its text dropped, and the
    /// same Claude Code stays | IMPLIES: a Claude Code that ignores the interrupt runs its answer to the end with every tool refused, then takes the next
    /// question; one stuck for good is ended by the next question's wait for its end (StartWatchdog, 20 s) and a new one started for that question.
    /// </summary>
    static readonly TimeSpan InterruptAnswerWait = TimeSpan.FromSeconds(3);

    /// <summary>Claude's check runs only: the last interrupt's account (sent, its control_response, the cancelled answer's end).</summary>
    internal static string? LastInterruptForCheck;

    /// <summary>The interrupt written on the kept-open Claude Code's stdin while its question runs (a cancel). Nothing when its answer has ended or no
    /// question was written. Any thread (the cancel's).</summary>
    static void Interrupt(Kept k)
    {
        lock (k.StdinGate)
        {
            if (!k.TurnOpen || k.InterruptId is not null) return;
            var id = "poe2pt-interrupt-" + Guid.NewGuid().ToString("N");
            try
            {
                if (k.P.HasExited) return;
                k.P.StandardInput.Write(new JsonObject { ["type"] = "control_request", ["request_id"] = id, ["request"] = new JsonObject { ["subtype"] = "interrupt" } }.ToJsonString() + "\n");
                k.P.StandardInput.Flush();
                k.InterruptId = id;
                k.InterruptAt = Stopwatch.GetTimestamp();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                Log.Warn("Agent: the interrupt was not written to Claude Code (" + ex.Message + ").");
            }
        }
    }

    /// <summary>The cancelled answer's remaining lines read and dropped, up to its "result" (true) or the process's end (false); its interrupt's
    /// control_response logged, and the fallback's line when none came in InterruptAnswerWait.</summary>
    async Task<bool> DrainAsync(Kept k, string? id)
    {
        var refusedTools = 0;
        var since = id is null ? Stopwatch.GetTimestamp() : k.InterruptAt;
        using var noAnswer = id is null ? null : new Timer(_ =>
        {
            if (!k.InterruptTaken)
                Log.Warn($"Agent: Claude Code did not take the interrupt within {InterruptAnswerWait.TotalSeconds:0} s; its answer's tool calls are refused and its text " +
                         "dropped, and the same Claude Code stays open (agent-interrupt-fallback-3s).");
        }, null, InterruptAnswerWait, Timeout.InfiniteTimeSpan);
        string? taken = k.InterruptAnswer;
        try
        {
            while (true)
            {
                var line = await k.Lines.Reader.ReadAsync();
                JsonObject? o;
                try { o = JsonNode.Parse(line) as JsonObject; }
                catch (JsonException) { continue; }
                if (o is null) continue;
                var ms = Stopwatch.GetElapsedTime(since).TotalMilliseconds;
                switch ((string?)o["type"])
                {
                    case "control_response" when id is not null && o["response"] is JsonObject r && (string?)r["request_id"] == id:
                        k.InterruptTaken = (string?)r["subtype"] == "success";
                        taken = $"its control_response {(string?)r["subtype"]} {ms:0} ms after the interrupt";
                        break;
                    case "assistant" when o["message"] is JsonObject said && said["content"] is JsonArray content:
                        refusedTools += content.OfType<JsonObject>().Count(b => b["type"]?.ToString() == "tool_use");
                        break;
                    case "result":
                        var account = $"the interrupt: {(id is null ? "none sent (the answer had ended)" : taken ?? "no control_response")}; the cancelled answer's result ({(string?)o["subtype"]}) {ms:0} ms after it" +
                                      (refusedTools > 0 ? $"; {refusedTools} tool call{(refusedTools == 1 ? "" : "s")} after the interrupt (refused)" : "");
                        Log.Detail($"Agent: {account}; the same Claude Code (pid {k.P.Id}) waits for the next question.");
                        LastInterruptForCheck = account;
                        SetPriority(k.P, ProcessPriorityClass.BelowNormal); // agent-normal-while-answering: it waits below normal again
                        return true;
                }
            }
        }
        catch (System.Threading.Channels.ChannelClosedException)
        {
            LastInterruptForCheck = $"the interrupt: {taken ?? "no control_response"}; the process ended before the cancelled answer's result";
            return false;
        }
    }

    Kept? _kept;
    Timer? _idle;

    /// <summary>agent-cancel-refuses-late-tools (AgentMode sets these to the tool registry's RefuseCalls / AcceptCalls): a cancel refuses the answer's
    /// tool calls and stops one running; the next question's write accepts them again.</summary>
    internal Action? RefuseToolCalls { get; set; }
    internal Action? AcceptToolCalls { get; set; }

    /// <summary>
    /// claude-kept-open-idle-60min - his decision, Dillon 12-07 21:25 UTC: "Okay, let's make it just 30 idle minutes then, not a cancel as well." /
    /// "To be honest, I'd rather be 60 idle minutes." The kept-open Claude Code is ended after 60 minutes with no question (its job ended: AgentJob.EndAll),
    /// and a fresh one started in its place when Claude Code is known to be signed in (AgentMode.WarmClaude); a cancel never ends it
    /// (agent-cancel-keeps-session) | IMPLIES: one Claude Code process (and the MCP relay it starts) stays in memory all session; a fresh start costs the
    /// PC Claude Code's start (16.7 s at 100% busy on his PC, 4.8-8.1 s on the lead's) once every 60 minutes of not asking, never while he waits for an
    /// answer; the first question to it is watched by the start watchdog (agent-start-watchdog-20s).
    /// </summary>
    internal static TimeSpan IdleEnd => IdleEndForCheck ?? TimeSpan.FromMinutes(60);

    /// <summary>Claude's check runs only (TestMode, POE2PT_AGENT_H_IDLE_MS): a shortened idle end, to see the restart wait for a question running.</summary>
    internal static TimeSpan? IdleEndForCheck;

    /// <summary>Claude's check runs only: the kept-open Claude Code's process id, and whether it was started ahead of a question (null when none is open).</summary>
    internal (int Pid, bool Prestarted)? KeptForCheck
    {
        get { lock (_gate) return _kept is { P.HasExited: false } k ? (k.P.Id, k.Prestarted) : null; }
    }

    /// <summary>Claude's check runs only: false asks each question in a process of its own, as before part H (to measure both).</summary>
    internal static bool KeepOpenForCheck = true;

    /// <summary>This build keeps Claude Code open (the check's report says which it measured).</summary>
    internal static bool KeepsOpen => true;

    /// <summary>A Claude Code is open now, waiting for a question or answering one.</summary>
    public bool HasKeptOpen
    {
        get { lock (_gate) return _kept is { P.HasExited: false }; }
    }

    /// <summary>What a kept-open process was started for: a new process is started when any of these differs (the model, the effort, the claude
    /// command's path, the conversation, the pipe, the check's proxy).</summary>
    static string KeyOf(string claude, string pipe, AgentModel model, bool withoutProxy, string session) =>
        string.Join("|", claude, model.Model, model.Effort, pipe, withoutProxy, session);

    /// <summary>The kept-open Claude Code ended (its processes and the relay, through Kill of its tree); the next question or WarmAsync starts one.
    /// <paramref name="endJob"/> (the idle end, a crash, the start watchdog's stop, the app's close): its job ended too (AgentJob.EndAll - one question
    /// at a time, so the job holds only its processes), and the next process goes into a fresh job (agent-fresh-job-after-terminate).</summary>
    public void EndKeptOpen(string why, bool endJob = false)
    {
        Kept? k;
        lock (_gate)
        {
            k = _kept;
            _kept = null;
        }
        if (k is null) return;
        Log.Detail($"Agent: the Claude Code kept open ended ({why}) after {k.Questions} question{(k.Questions == 1 ? "" : "s")} and {k.Since.Elapsed.TotalMinutes:0.0} min.");
        if (endJob) AgentJob.EndAll();
        // MEASURED (part H's check, a busy PC): Kill(entireProcessTree) lists every process on the PC and took 6.2 s and 22.9 s on the window's thread -
        // so it runs on a pool thread and no caller waits for it (the job ends the processes at the app's exit in any case).
        _ = Task.Run(() =>
        {
            try { k.P.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            k.P.Dispose();
        });
    }

    /// <summary>
    /// T86, Dillon 12-07 18:24 UTC: "Also, maybe just Claude Code can just start when you open the app instead of having it load the first time you ask
    /// a question." The commands model's Claude Code started with nothing sent (it waits for his first question), unless one is open for these settings
    /// already. Waits for a question running to end first. False when none was started (the claude command or the relay not found). Never throws.
    /// </summary>
    public async Task<bool> WarmAsync(string pipe, Config.AgentSettings settings, AgentModel model, bool withoutProxy, CancellationToken ct)
    {
        var claude = FindClaude(settings.ClaudePath);
        if (claude is null || !File.Exists(RelayPath) || !KeepOpenForCheck) return false;
        if (model.Effort.Length > 0 && EffortRefused.TryGetValue(model.Model, out var known) && known.Effort == model.Effort) model = model with { Effort = "" };
        try { await _one.WaitAsync(ct); }
        catch (OperationCanceledException) { return false; }
        try
        {
            var kept = KeptFor(claude, pipe, model, withoutProxy, prestart: true);
            return kept is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Log.Warn("Agent: Claude Code was not started ahead of the first question (" + ex.Message + "); the first question starts it.");
            return false;
        }
        finally { _one.Release(); }
    }

    /// <summary>The kept-open process for these settings: the one open when it matches and is alive, else a new one (the old one ended). Under _one.</summary>
    Kept? KeptFor(string claude, string pipe, AgentModel model, bool withoutProxy, bool prestart)
    {
        string session;
        bool resume;
        lock (_gate)
        {
            _session ??= Guid.NewGuid().ToString();
            session = _session;
            resume = _sessionStarted;
        }
        var key = KeyOf(claude, pipe, model, withoutProxy, session);
        Kept? old;
        lock (_gate)
        {
            if (_kept is { } k && k.Key == key && !k.P.HasExited) return k;
            old = _kept;
        }
        var replaced = old is not null && old.P.HasExited;
        if (old is not null) EndKeptOpen(replaced ? "it had ended by itself" : "the model, effort, path or conversation changed", endJob: replaced);
        var work = Paths.Data("agent");
        Directory.CreateDirectory(work);
        var psi = NewStartInfo(claude, work);
        foreach (var a in Arguments(session, resume, pipe, model, work, stream: true)) psi.ArgumentList.Add(a);
        CleanEnvironment(psi.Environment, withoutProxy);
        var p = new Process { StartInfo = psi };
        var kept = new Kept { P = p, Key = key, Session = session, Since = Stopwatch.StartNew(), Prestarted = prestart, Replaced = replaced };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (kept.Errors)
                if (kept.Errors.Length < 20_000) kept.Errors.AppendLine(e.Data);
        };
        p.Start();
        // CLAUDE-CHOICE(agent-start-low-priority): a Claude Code started ahead of a question (with the app, T86, and each background restart:
        // claude-kept-open-idle-60min, claude-kept-open-fresh-after-end, the settings applied) runs at below-normal priority, set at once after its
        // start; the MCP relay it starts afterwards takes the priority from it (Windows gives a child the below-normal class of its parent) |
        // IMPLIES: the game keeps the processor while Claude Code starts (the 16.7 s of his log at 100% busy may take longer, with no one waiting on it);
        // a restart never comes while a question runs (TouchIdle puts it off).
        // CLAUDE-CHOICE(agent-normal-while-answering) - the lead session's, 12-07 20:4x UTC, in place of the coder's agent-low-priority-while-answering:
        // while it answers a question, the kept-open Claude Code and every process of its job run at normal priority (AgentJob.SetPriority, set just
        // before the question is sent, AskOnceAsync); once the answer is in and it stays open, below normal again while it waits; one started for a
        // question he is waiting on (none was open) starts at normal as before | IMPLIES: his wait for an answer is not slowed by the game at 100%;
        // while an answer runs, the game shares the processor with Claude Code and the relay; a cancelled or failed question ends the process anyway.
        if (prestart)
        {
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Log.Warn("Agent: Claude Code started ahead was not set below normal priority (" + ex.Message + ").");
            }
        }
        kept.InJob = AgentJob.Add(p);
        p.BeginErrorReadLine();
        _ = Task.Run(async () =>
        {
            try
            {
                while (await p.StandardOutput.ReadLineAsync() is { } line)
                {
                    // agent-cancel-keeps-session: an answer's "result" line closes its turn before anyone reads it (no interrupt is sent after it).
                    if (line.Contains("\"result\"", StringComparison.Ordinal) && IsResult(line))
                        lock (kept.StdinGate) kept.TurnOpen = false;
                    kept.Lines.Writer.TryWrite(line);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
            kept.Lines.Writer.TryComplete();
        });
        lock (_gate) _kept = kept;
        Log.Detail($"Agent: Claude Code ({model}) started {(prestart ? "ahead of the next question, nothing sent" : "for this question")} and kept open " +
                   $"({(resume ? "resuming" : "starting")} the conversation{(kept.InJob ? "" : "; NOT in the app's job")}).");
        return kept;
    }

    static bool IsResult(string line)
    {
        try { return (string?)(JsonNode.Parse(line) as JsonObject)?["type"] == "result"; }
        catch (JsonException) { return false; }
    }

    /// <summary>The idle end (claude-kept-open-idle-60min) counted again from now; <paramref name="onIdle"/> runs when it comes (AgentMode warms anew).</summary>
    public void TouchIdle(Action? onIdle)
    {
        lock (_gate)
        {
            _idle?.Dispose();
            _idle = new Timer(_ =>
            {
                // Never in the middle of a question: one running puts the idle end off again.
                if (!_one.Wait(0))
                {
                    TouchIdle(onIdle);
                    return;
                }
                try { EndKeptOpen($"no question for {IdleEnd.TotalMinutes:0} minutes", endJob: true); }
                finally { _one.Release(); }
                onIdle?.Invoke();
            }, null, IdleEnd, Timeout.InfiniteTimeSpan);
        }
    }

    static ProcessStartInfo NewStartInfo(string claude, string work) => new(claude)
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        WorkingDirectory = work, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
    };

    /// <summary>Starts a new conversation at the next question.</summary>
    public void NewConversation()
    {
        lock (_gate)
        {
            _session = null;
            _sessionStarted = false;
        }
    }

    /// <summary>
    /// One question to Claude Code: its answer, with each step streamed to <paramref name="onStep"/> as it comes (on a background thread). Never throws but
    /// for cancellation; a failure is in the reply's Error.
    /// A conversation Claude Code no longer takes ("Session ID ... is already in use" after a first turn that timed out, "No conversation found" after one
    /// that failed before it was saved) is started anew and the question asked once more.
    /// </summary>
    /// <param name="pipe">The app's tool pipe (AgentPipe.Name), given to the relay.</param>
    /// <param name="settings">The agent's settings (the claude command).</param>
    /// <param name="model">The model and effort of this turn (T69, T75).</param>
    /// <param name="withoutProxy">Claude's check runs: the check's shut proxy (HTTPS_PROXY) is not passed on, so Claude Code reaches its own service.</param>
    /// CLAUDE-CHOICE(agent-sign-in-check-on-failure): a turn that fails (not one stopped or timed out) asks Claude Code's sign-in ("claude auth status",
    /// no request to Claude) and, when it is not signed in, the panel says NotSignedInMessage in place of Claude Code's own words | IMPLIES: his friend is
    /// told to sign in through Settings whatever words Claude Code's version uses for it ("Not logged in · Please run /login" names a command the app has
    /// not); a failure for another reason shows Claude Code's own words as before.
    public async Task<AgentReply> AskAsync(string question, string pipe, Config.AgentSettings settings, AgentModel model, Action<AgentStep>? onStep, bool withoutProxy,
        CancellationToken ct)
    {
        var took = Stopwatch.StartNew();
        var claude = FindClaude(settings.ClaudePath);
        if (claude is null) return new("", [], null, took.Elapsed, NotFoundMessage(settings.ClaudePath), null) { Model = model.Model, Effort = model.Effort };
        if (!File.Exists(RelayPath)) return new("", [], null, took.Elapsed, $"The tool relay {Path.GetFileName(RelayPath)} is missing beside the app.", null);

        // A model that refused this effort (F3) is not sent it again.
        if (model.Effort.Length > 0 && EffortRefused.TryGetValue(model.Model, out var known) && known.Effort == model.Effort) model = model with { Effort = "" };
        await _one.WaitAsync(ct);
        try
        {
            var reply = await AskWatchedAsync(claude, question, pipe, model, onStep, withoutProxy, took, ct);
            if (reply.Error is { } e && (e.Contains("is already in use", StringComparison.OrdinalIgnoreCase) || e.Contains("No conversation found", StringComparison.OrdinalIgnoreCase)))
            {
                Log.Warn("Agent: Claude Code no longer takes this conversation (" + Last(e) + "); a new one is started.");
                NewConversation();
                reply = await AskOnceAsync(claude, question, pipe, model, onStep, withoutProxy, took, ct);
            }
            if (reply.Error is { } refused && model.Effort.Length > 0 && refused.Contains("effort", StringComparison.OrdinalIgnoreCase))
            {
                EffortRefused[model.Model] = (model.Effort, $"effort {model.Effort} refused: {Last(refused)}");
                // Asked again only when nothing of the question ran: no init line (Claude Code never started the turn) and no tool call.
                if (reply.Started is null && reply.Tools.Count == 0)
                {
                    Log.Warn($"Agent: {model} - Claude Code refused the effort level before starting ({Last(refused)}); the question is asked again at the model's own effort.");
                    reply = await AskOnceAsync(claude, question, pipe, model with { Effort = "" }, onStep, withoutProxy, took, ct);
                }
                else Log.Warn($"Agent: {model} - Claude Code refused the effort level after the turn had started ({Last(refused)}); not asked again, as its tools may have run.");
            }
            if (reply.Error is not null && !reply.Error.StartsWith("Claude Code did not answer within", StringComparison.Ordinal)
                && await SignInAsync(settings.ClaudePath, ct) is { Error: null, LoggedIn: false })
            {
                Log.Warn("Agent: Claude Code is not signed in (claude auth status); its answer was: " + Last(reply.Error));
                reply = reply with { Error = NotSignedInMessage };
            }
            return reply;
        }
        finally { _one.Release(); }
    }

    /// <summary>
    /// Round 17 TH3 (his 14:18:06 question: sent to the Claude Code started after his cancel, no init line, stopped after 120.1 s; why it gave none is
    /// not known). CLAUDE-CHOICE(agent-start-watchdog-20s) - the lead session T's list (d): when no init line has come 20 s after a question was sent,
    /// that process is stopped (its job ended and its tree killed), a new one is started at normal priority and the question is sent to it once more
    /// (once only: the second ask has no watchdog, only the 120 s timeout); the panel and the log say so | IMPLIES: a Claude Code that hangs before
    /// its turn costs him about 20 s and one more start instead of 120 s and an error; a question it stops never ran a tool (no init line came), so
    /// asking again repeats nothing.
    /// </summary>
    internal static readonly TimeSpan StartWatchdog = TimeSpan.FromSeconds(20);

    /// <summary>The words the start watchdog's stop puts in its reply's Error (never shown: the question is asked again).</summary>
    const string WatchdogError = "no init line from Claude Code within the start watchdog";

    async Task<AgentReply> AskWatchedAsync(string claude, string question, string pipe, AgentModel model, Action<AgentStep>? onStep, bool withoutProxy,
        Stopwatch took, CancellationToken ct)
    {
        var reply = await AskOnceAsync(claude, question, pipe, model, onStep, withoutProxy, took, ct, watchdog: true);
        if (!reply.WatchdogStopped) return reply;
        onStep?.Invoke(new("restart", $"Claude Code did not start answering in {StartWatchdog.TotalSeconds:0} s - a new one was started and your question sent again..."));
        var again = await AskOnceAsync(claude, question, pipe, model, onStep, withoutProxy, took, ct, watchdog: false);
        Log.Info($"Agent: the question sent again after the start watchdog's stop was {(again.Error is null ? "answered" : "not answered (" + Last(again.Error) + ")")} " +
                 $"{took.Elapsed.TotalSeconds:0.0} s after it was asked.");
        return again;
    }

    /// <summary>agent-priority-direct (the lead session T's list, b) with agent-normal-while-answering: the priority set through the job (the relay and
    /// every process in it) and on the kept-open Claude Code's own process too, so one Windows left out of the job is reached as well.</summary>
    static void SetPriority(Process p, ProcessPriorityClass priority)
    {
        AgentJob.SetPriority(priority);
        try
        {
            if (!p.HasExited && p.PriorityClass != priority) p.PriorityClass = priority;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Round 17 TH3 (e): whether the process was in the app's job (now, and at its start), for a timeout's or a watchdog stop's log line.</summary>
    static string InJobWords(bool? now, bool atStart) =>
        $"in the app's job {(now is { } n ? (n ? "yes" : "NO") : "unknown")} (at its start {(atStart ? "yes" : "NO")})";

    /// <summary>Round 17 TH3 (e): the last few lines of a process's stderr, for the log ("none" when it wrote nothing).</summary>
    static string LastLines(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).TakeLast(8).ToList();
        var joined = string.Join(" | ", lines);
        return lines.Count == 0 ? "none" : joined.Length > 800 ? joined[^800..] : joined;
    }

    async Task<AgentReply> AskOnceAsync(string claude, string question, string pipe, AgentModel model, Action<AgentStep>? onStep, bool withoutProxy,
        Stopwatch took, CancellationToken ct, bool watchdog = false)
    {
        // CLAUDE-CHOICE(claude-kept-open-commands-only): the commands model's Claude Code is kept open between questions; a question handed to the
        // item-search model is asked in a process of its own as before (resuming the conversation), and the kept-open one is ended first and started
        // again after it (AgentMode.WarmClaude) | IMPLIES: an item search pays Opus's start as today, and the next quick question finds a fresh Haiku
        // that has read the conversation with Opus's answer in it (a kept-open Haiku would not have seen it); two processes never hold one conversation.
        var keep = !model.Search && KeepOpenForCheck;
        if (!keep) EndKeptOpen(model.Search ? "the question is handed to the item-search model" : "the check asks each question in a process of its own");
        var turn = Stopwatch.StartNew();
        TimeSpan? started = null, firstStep = null;
        Kept? kept = null;
        Process p;
        Task<string>? errors = null;
        string session;
        var onProcess = 1;
        var prestarted = false;
        var inJobAtStart = true;
        var noWatch = false;
        if (keep)
        {
            kept = KeptFor(claude, pipe, model, withoutProxy, prestart: false)!;
            if (kept.Drain is { } drain)
            {
                // agent-cancel-keeps-session: the cancelled answer read to its end first, so none of its lines is taken for this question's.
                var waited = Stopwatch.StartNew();
                var ended = await Task.WhenAny(drain, Task.Delay(StartWatchdog, ct)) == drain && await drain;
                ct.ThrowIfCancellationRequested();
                kept.Drain = null;
                if (ended)
                {
                    if (waited.ElapsedMilliseconds > 50) Log.Detail($"Agent: the question waited {waited.Elapsed.TotalSeconds:0.0} s for the cancelled answer's end before it was sent.");
                }
                else
                {
                    // The backstop: a cancelled answer that never ends (an interrupt not taken and a turn stuck) - that Claude Code is stopped.
                    string errs;
                    lock (kept.Errors) errs = kept.Errors.ToString();
                    Log.Warn($"Agent: the cancelled answer had not ended {StartWatchdog.TotalSeconds:0} s after the next question came (pid {kept.P.Id}); that Claude Code " +
                             $"is stopped and the question sent to a new one at normal priority. {InJobWords(AgentJob.Contains(kept.P), kept.InJob)}; its last stderr lines: {LastLines(errs)}");
                    EndKeptOpen("its cancelled answer never ended", endJob: true);
                    kept = KeptFor(claude, pipe, model, withoutProxy, prestart: false)!;
                    noWatch = true; // this is the backstop's own restart (the 120 s timeout still holds)
                }
            }
            p = kept.P;
            session = kept.Session;
            onProcess = ++kept.Questions;
            prestarted = kept.Prestarted && onProcess == 1;
            inJobAtStart = kept.InJob;
        }
        else
        {
            bool resume;
            lock (_gate)
            {
                _session ??= Guid.NewGuid().ToString();
                session = _session;
                resume = _sessionStarted;
            }
            var work = Paths.Data("agent");
            Directory.CreateDirectory(work);
            var psi = NewStartInfo(claude, work);
            foreach (var a in Arguments(session, resume, pipe, model, work, stream: false)) psi.ArgumentList.Add(a);
            CleanEnvironment(psi.Environment, withoutProxy);
            p = new Process { StartInfo = psi };
            p.Start();
            inJobAtStart = AgentJob.Add(p);
        }

        // timeout: the question stopped - by its cancel (ct) or by the 120 s timer (turnTimer).
        using var turnTimer = new CancellationTokenSource(TurnTimeout);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, turnTimer.Token);
        // The token kills the process whatever the read is doing: a read of the pipe already waiting is not ended by the token alone. A cancel (T74, his
        // Ctrl+F9 or the panel's Cancel) ends a process of its own (the item-search model's) through the agent's Job object as well - Claude Code and
        // every process it started (the MCP relay); the kept-open Claude Code is never killed by a cancel: it gets the interrupt (agent-cancel-keeps-session),
        // and only the 120 s timer kills it. T85: the cancel key fires this from the hook's thread (AgentMode.CancelNow), so it never waits for the window's thread.
        // A cancel ends the job first (TerminateJobObject: every process in it at once), then the tree (Kill lists every process on the PC: seconds on
        // a busy one, measured in part H's check).
        // The fresh check's M1: this callback runs on the canceller's thread and the `using` below waits for it, so the tree kill (seconds on a busy
        // PC) is handed to a pool thread - nothing (the panel's "Cancelled", the question's end, the warm restart, the app's close) waits for it.
        // The job is ended for a timeout too (it holds only this question's processes: one question at a time); the tree kill, by the process's id
        // (the Process object may be disposed by then), is the fallback for a process Windows did not put in the job.
        var pid = p.Id;
        DateTime? startedAt; // a reused id is never another program: its start time differs
        try { startedAt = p.StartTime; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { startedAt = null; }
        bool? inJobAtEnd = null; // TH3 (e): read just before the job is ended (a timeout's log line)
        using var kill = (keep ? turnTimer.Token : timeout.Token).Register(() =>
        {
            inJobAtEnd = AgentJob.Contains(p);
            AgentJob.EndAll();
            _ = Task.Run(() =>
            {
                try
                {
                    using var again = Process.GetProcessById(pid);
                    if (again.StartTime == startedAt) again.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            });
        });
        // agent-cancel-refuses-late-tools and agent-cancel-keeps-session: the cancel refuses the answer's tool calls (one running stops) and, on the
        // kept-open Claude Code, writes the interrupt.
        using var cancelled = ct.Register(() =>
        {
            RefuseToolCalls?.Invoke();
            if (kept is { } k) Interrupt(k);
        });
        var written = false;
        var answer = new StringBuilder();
        var tools = new List<string>();
        string? result = null, error = null, sessionSeen = null;
        double? cost = null;
        var resultSeen = false;
        // agent-start-watchdog-20s: the read stops when no init line has come StartWatchdog after the send.
        // CLAUDE-CHOICE(agent-start-watchdog-scope): the watchdog watches a question sent to the kept-open Claude Code when it was open before the question
        // (started ahead - with the app, after the 60 idle minutes, after a hand-over or the settings applied - or asked before, as after a cancel), or
        // when it was started for the question in place of one that had ended by itself (a crash); a Claude Code started for the question with none open
        // before (his first question when the start with the app did not run), a hand-over's item-search process, the retry after a watchdog stop and the
        // backstop's restart for a cancelled answer that never ended are left to the 120 s timeout | IMPLIES: every restart that does happen (the 60-minute
        // one, a crash's) has its first question watched; a crash's replacement starts while he waits, so a start slower than 20 s (his log: 16.7 s at
        // 100% busy) is stopped once and started again; a question is never watched twice.
        var watched = watchdog && keep && !noWatch && (onProcess > 1 || prestarted || kept!.Replaced);
        using var read = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        async Task<string?> NextLineAsync()
        {
            if (!keep) return await p.StandardOutput.ReadLineAsync(read.Token);
            try { return await kept!.Lines.Reader.ReadAsync(read.Token); }
            catch (System.Threading.Channels.ChannelClosedException) { return null; }
        }
        try
        {
            if (keep)
            {
                // One user message, one line (stream-json input): the process stays open for the next question.
                SetPriority(p, ProcessPriorityClass.Normal); // agent-normal-while-answering, agent-priority-direct
                var message = new JsonObject
                {
                    ["type"] = "user",
                    ["message"] = new JsonObject { ["role"] = "user", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = question }) },
                };
                AcceptToolCalls?.Invoke(); // agent-cancel-refuses-late-tools: this question's tool calls run
                lock (kept!.StdinGate)
                {
                    timeout.Token.ThrowIfCancellationRequested(); // cancelled before it was sent: nothing to interrupt
                    kept.InterruptId = null;
                    kept.InterruptAnswer = null;
                    kept.InterruptTaken = false;
                    kept.TurnOpen = true;
                    written = true;
                    p.StandardInput.Write(message.ToJsonString() + "\n");
                    p.StandardInput.Flush();
                }
                if (watched) read.CancelAfter(StartWatchdog); // agent-start-watchdog-20s: counted from the question's send
            }
            else
            {
                errors = p.StandardError.ReadToEndAsync(CancellationToken.None);
                AcceptToolCalls?.Invoke(); // agent-cancel-refuses-late-tools: this question's tool calls run
                await p.StandardInput.WriteAsync(question);
                p.StandardInput.Close();
            }
            while (!resultSeen && await NextLineAsync() is { } line)
            {
                if (line.Trim().Length == 0) continue;
                JsonObject? o;
                try { o = JsonNode.Parse(line) as JsonObject; }
                catch (JsonException) { continue; }
                if (o is null) continue;
                sessionSeen = (string?)o["session_id"] ?? sessionSeen;
                var content = o["message"] is JsonObject message ? message["content"] as JsonArray : null;
                switch ((string?)o["type"])
                {
                    case "system" when (string?)o["subtype"] == "init":
                        started ??= turn.Elapsed;
                        if (watched) read.CancelAfter(Timeout.InfiniteTimeSpan); // the init line came: the watchdog is off
                        LogInitOnce(o);
                        break;
                    case "assistant" when content is not null:
                        foreach (var block in content.OfType<JsonObject>())
                        {
                            if ((string?)block["type"] == "tool_use" && (string?)block["name"] is { } tool)
                            {
                                firstStep ??= turn.Elapsed;
                                var shortName = tool.StartsWith($"mcp__{ServerName}__", StringComparison.Ordinal) ? tool[$"mcp__{ServerName}__".Length..] : tool;
                                tools.Add(shortName);
                                AgentToolTiming.SeenInStream(shortName); // agent-tool-timing
                                onStep?.Invoke(new("tool", shortName));
                            }
                            else if ((string?)block["type"] == "text" && (string?)block["text"] is { Length: > 0 } piece)
                            {
                                firstStep ??= turn.Elapsed;
                                answer.Append(piece);
                                onStep?.Invoke(new("text", piece));
                            }
                        }
                        break;
                    case "control_response" when keep && o["response"] is JsonObject said && (string?)said["request_id"] is { } rid && rid == kept!.InterruptId:
                        // The interrupt's answer, read here before the cancel stopped this read: kept for the drain's account.
                        kept.InterruptTaken = (string?)said["subtype"] == "success";
                        kept.InterruptAnswer = $"its control_response {(string?)said["subtype"]} {Stopwatch.GetElapsedTime(kept.InterruptAt).TotalMilliseconds:0} ms after the interrupt";
                        break;
                    case "result":
                        result = (string?)o["result"];
                        cost = (double?)o["total_cost_usd"];
                        if ((bool?)o["is_error"] == true || (string?)o["subtype"] is { } sub && sub != "success")
                            error = result is { Length: > 0 } ? result : (string?)o["subtype"] ?? "Claude Code reported an error";
                        // A kept-open process's answer ends at its result event (the process stays); a process of its own ends after it.
                        resultSeen = keep;
                        break;
                }
            }
            if (!keep) await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) { }
        catch (IOException) when (keep) { } // the kept-open process had ended: its stdin is closed (said below as ended without an answer)
        finally
        {
            // A conversation Claude Code has seen (its init line named it) is resumed next time, whatever became of this turn.
            if (sessionSeen is not null)
                lock (_gate)
                {
                    if (_session == session) _sessionStarted = true;
                }
        }
        LogStart(model, started, firstStep, turn.Elapsed, keep ? onProcess : 0, prestarted);
        if (watched && started is null && read.IsCancellationRequested && !timeout.IsCancellationRequested)
        {
            // agent-start-watchdog-20s: this process is stopped (the job holds only this question's processes), the caller asks again on a new one.
            var inJob = AgentJob.Contains(p);
            string errs;
            lock (kept!.Errors) errs = kept.Errors.ToString();
            Log.Warn($"Agent: no init line from Claude Code {StartWatchdog.TotalSeconds:0} s after the question was sent (question {onProcess} on it" +
                     $"{(prestarted ? ", started ahead of it" : "")}, open {kept.Since.Elapsed.TotalSeconds:0.0} s, pid {p.Id}); it is stopped and the question sent " +
                     $"once more to a new one at normal priority (agent-start-watchdog-20s). {InJobWords(inJob, kept.InJob)}; its last stderr lines: {LastLines(errs)}");
            EndKeptOpen($"no init line {StartWatchdog.TotalSeconds:0} s after the question (the start watchdog)", endJob: true);
            return new("", tools, null, took.Elapsed, WatchdogError, cost) { Model = model.Model, Effort = model.Effort, WatchdogStopped = true };
        }
        // CLAUDE-CHOICE(claude-kept-open-fresh-after-end): a kept-open process is ended after a timeout, an error or an answer that never came - never
        // after a cancel (agent-cancel-keeps-session) - (a fresh one is started for the next question, or ahead of it when Claude Code is known to be
        // signed in - AgentMode.WarmClaude) | IMPLIES: a question never lands in a process left half-way through another; a failed question costs the
        // next one nothing when the fresh start has had time to finish.
        var endKept = keep && (timeout.IsCancellationRequested || error is not null || result is null);
        if (timeout.IsCancellationRequested)
        {
            if (ct.IsCancellationRequested)
            {
                if (keep)
                {
                    // agent-cancel-keeps-session: nothing is killed and the conversation stays; the answer's text is dropped. A question written whose
                    // result was not read here (interrupted, or its result already in the pipe) is read to its end before the next one is sent.
                    string? id;
                    lock (kept!.StdinGate) id = kept.InterruptId;
                    if (written && !resultSeen)
                    {
                        kept.Drain = DrainAsync(kept, id);
                        Log.Detail($"Agent: cancelled - {(id is null ? "its answer had already ended (no interrupt)" : "the interrupt was written")} to the Claude Code kept open " +
                                   $"(pid {pid}, question {onProcess} on it); its answer is read to its end and dropped; the same process and conversation stay.");
                    }
                    else Log.Detail($"Agent: cancelled {(written ? "after its answer had ended" : "before the question was sent")} - no interrupt; the same Claude Code (pid {pid}) stays.");
                    if (id is null) LastInterruptForCheck = "no interrupt (no answer was running)";
                }
                else p.Dispose();
                throw new OperationCanceledException(ct);
            }
            // TH3 (e): what the stopped process wrote to stderr last, and whether the job held it - so a next time shows a cause.
            string lastErr;
            if (keep)
            {
                await Task.WhenAny(p.WaitForExitAsync(CancellationToken.None), Task.Delay(1000, CancellationToken.None));
                lock (kept!.Errors) lastErr = kept.Errors.ToString();
            }
            else lastErr = await Task.WhenAny(errors ?? Task.FromResult(""), Task.Delay(2000, CancellationToken.None)) is Task<string> { IsCompletedSuccessfully: true } done ? done.Result : "(not read: its stderr was still open)";
            Log.Warn($"Agent: Claude Code timed out after {TurnTimeout.TotalSeconds:0} s ({(started is null ? "no init line came" : "its init line came")}, pid {pid}); " +
                     $"{InJobWords(inJobAtEnd, inJobAtStart)}; its last stderr lines: {LastLines(lastErr)}");
            if (endKept) EndKeptOpen("the question timed out");
            if (!keep) p.Dispose();
            Log.Error("agent", $"Claude Code did not answer within {TurnTimeout.TotalSeconds:0} s and was stopped");
            return new(answer.ToString().Trim(), tools, sessionSeen, took.Elapsed, $"Claude Code did not answer within {TurnTimeout.TotalSeconds:0} s, so it was stopped.", cost)
            {
                Model = model.Model, Effort = model.Effort, Started = started, FirstStep = firstStep,
            };
        }
        string stderr;
        int? exit = null;
        if (keep)
        {
            if (result is null) await Task.WhenAny(p.WaitForExitAsync(CancellationToken.None), Task.Delay(2000, CancellationToken.None));
            lock (kept!.Errors) stderr = kept.Errors.ToString();
            if (p.HasExited) exit = p.ExitCode;
            if (endKept) EndKeptOpen(result is null ? "it ended without an answer" : "its answer was an error");
            else SetPriority(p, ProcessPriorityClass.BelowNormal); // agent-normal-while-answering, agent-priority-direct: it waits below normal again
        }
        else
        {
            stderr = await errors!;
            exit = p.ExitCode;
            p.Dispose();
        }
        if (result is null && error is null)
        {
            // An error printed before any init line (an id already in use, an unknown option) is in stderr or in a plain stdout line.
            error = $"Claude Code ended without an answer (exit {(exit is { } x ? x.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-")}){(stderr.Trim().Length > 0 ? ": " + Last(stderr) : "")}";
        }
        else if (error is null || sessionSeen is not null)
            lock (_gate)
            {
                if (_session == session) _sessionStarted = true;
            }
        if (error is not null) Log.Error("agent", "Claude Code's turn failed", null, new { error, exit, stderr = Last(stderr) });
        var text = (result ?? answer.ToString()).Trim();
        return new(text, tools, sessionSeen ?? session, took.Elapsed, error, cost) { Model = model.Model, Effort = model.Effort, Started = started, FirstStep = firstStep };
    }

    /// <summary>
    /// T71 (Dillon 12-07 16:4x UTC: "I wonder if we're just like not loading the library, or if like, the Claude agent's not open"): every turn's start
    /// in the log - from the process's start to Claude Code's init line, and to its first tool call or text - so whether keeping one Claude Code open
    /// between questions would save seconds can be read from his questions (before this, only the first question of a run logged its init line).
    /// T85: a question to the Claude Code kept open counts from when it was sent, and says which question on the process it was.
    /// </summary>
    static void LogStart(AgentModel model, TimeSpan? started, TimeSpan? firstStep, TimeSpan ended, int onProcess, bool prestarted) =>
        Log.Detail($"Agent: Claude Code ({model}) started in {(started is { } s ? $"{s.TotalSeconds:0.0} s" : "- (no init line)")} " +
                   (onProcess == 0 ? "(the process's start to its init line)"
                       : onProcess == 1 && !prestarted ? "(kept open: question 1 on it - the process's start to its init line)"
                       : $"(kept open: question {onProcess} on it{(prestarted ? ", started ahead of it" : "")} - the question sent to its init line)") +
                   $", first tool or text after {(firstStep is { } f ? $"{f.TotalSeconds:0.0} s" : "-")}, ended after {ended.TotalSeconds:0.0} s");

    static int _initLogged;

    /// <summary>Claude Code's init line, once per app run: the tools and MCP servers it loaded (only mcp__poe2pt__* is expected).</summary>
    static void LogInitOnce(JsonObject init)
    {
        if (Interlocked.Exchange(ref _initLogged, 1) != 0) return;
        var tools = (init["tools"] as JsonArray ?? []).Select(t => (string?)t).ToList();
        var servers = (init["mcp_servers"] as JsonArray ?? []).OfType<JsonObject>().Select(m => $"{(string?)m["name"]} ({(string?)m["status"]})").ToList();
        var others = tools.Where(t => t is null || !t.StartsWith($"mcp__{ServerName}__", StringComparison.Ordinal)).ToList();
        Log.Detail($"Agent: Claude Code loaded {tools.Count} tools ({string.Join(", ", tools)}) and MCP servers {string.Join(", ", servers)}");
        if (others.Count > 0) Log.Warn($"Agent: Claude Code loaded tools that are not the app's: {string.Join(", ", others)}.");
    }

    /// <summary>
    /// Claude Code's environment: the app's, without anything that would change whose account it runs on or how it behaves.
    /// CLAUDE-CHOICE(claude-clean-env): every ANTHROPIC_* variable (an API key, a token, another server), CLAUDECODE and every CLAUDE_CODE_* variable are
    /// taken out (CLAUDE_CONFIG_DIR, where its sign-in lives, is kept); CLAUDE_CODE_DISABLE_CLAUDE_MDS=1 is put in | IMPLIES: Claude Code always runs on
    /// the plan it is signed in with, on his PC and his friend's - an API key in the PC's environment is never used, and an app started from a Claude
    /// session runs its agent as one started from Explorer.
    /// CLAUDE-CHOICE(claude-no-project-memory): no CLAUDE.md file is read (CLAUDE_CODE_DISABLE_CLAUDE_MDS) | IMPLIES: a CLAUDE.md in a folder above the
    /// app's (the repo's, when it runs from it) never reaches the agent; its instructions are Instructions alone.
    /// </summary>
    static void CleanEnvironment(IDictionary<string, string?> env, bool withoutProxy)
    {
        foreach (var name in env.Keys.ToList())
            if (name.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("CLAUDE_CODE_", StringComparison.OrdinalIgnoreCase)
                || name.Equals("CLAUDECODE", StringComparison.OrdinalIgnoreCase))
                env.Remove(name);
        env["CLAUDE_CODE_DISABLE_CLAUDE_MDS"] = "1";
        if (withoutProxy)
            foreach (var name in env.Keys.Where(k => k.Equals("HTTPS_PROXY", StringComparison.OrdinalIgnoreCase) || k.Equals("HTTP_PROXY", StringComparison.OrdinalIgnoreCase)).ToList())
                env.Remove(name);
    }

    static string Last(string text) => text.Trim().Length > 400 ? text.Trim()[^400..] : text.Trim();

    /// <summary>
    /// The command line (claude 2.1.325's flags, from its --help).
    /// CLAUDE-CHOICE(claude-tools-only-the-apps): Claude Code's own tools are all off (--tools "": no shell, no file reading or editing, no web) and only
    /// the app's MCP server is loaded (--strict-mcp-config), its tools allowed (--allowedTools mcp__poe2pt) and anything else refused without a prompt
    /// (--permission-mode dontAsk, --permission-prompts none) | IMPLIES: the agent can only do what the app's tools do; "update JSONs" and "rerun the
    /// crawler" come as app tools in part 2, never as Claude Code editing files.
    /// CLAUDE-CHOICE(claude-no-user-setup): only local settings are read (--setting-sources local, in the agent's own folder data/agent, which has none),
    /// with hooks and auto-memory off and slash commands off | IMPLIES: his own Claude Code setup (hooks, plugins, skills, other MCP servers) never runs in
    /// the app's agent; his sign-in is still used.
    /// </summary>
    /// T85: stream: the kept-open process's input, "--input-format stream-json" (each question one user message on stdin; the lead's measure, 12-07
    /// 18:2x UTC, used these flags with it: -p --input-format stream-json --output-format stream-json --verbose).
    static IEnumerable<string> Arguments(string session, bool resume, string pipe, AgentModel model, string work, bool stream)
    {
        var mcp = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [ServerName] = new JsonObject { ["type"] = "stdio", ["command"] = RelayPath, ["args"] = new JsonArray("--pipe", pipe) },
            },
        };
        var claudeSettings = new JsonObject { ["disableAllHooks"] = true, ["autoMemoryEnabled"] = false };
        // Written as files in data/agent, so no JSON passes through a command line (claude.cmd, npm's, runs through cmd.exe, which would break it on
        // a folder name with & ^ or %).
        var mcpFile = Path.Combine(work, "mcp.json");
        var settingsFile = Path.Combine(work, "claude-settings.json");
        File.WriteAllText(mcpFile, mcp.ToJsonString());
        File.WriteAllText(settingsFile, claudeSettings.ToJsonString());
        string[] args =
        [
            "-p", "--output-format", "stream-json", "--verbose",
            resume ? "--resume" : "--session-id", session,
            "--mcp-config", mcpFile, "--strict-mcp-config",
            "--tools", "",
            "--allowedTools", "mcp__" + ServerName,
            "--permission-mode", "dontAsk", "--permission-prompts", "none",
            "--setting-sources", "local", "--settings", settingsFile,
            "--disable-slash-commands",
            "--system-prompt", Instructions(model),
        ];
        // T69: the turn's model; T75 (Dillon 12-07 17:0x UTC: "letting you set like your Haiku effort level and then setting your Opus effort level"):
        // its effort, "--effort <level>" (claude 2.1.325's --help: low, medium, high, xhigh, max).
        if (model.Model.Length > 0) args = [.. args, "--model", model.Model];
        if (model.Effort.Length > 0) args = [.. args, "--effort", model.Effort];
        if (stream) args = [args[0], "--input-format", "stream-json", .. args[1..]];
        return args;
    }

    /// <summary>Claude's check runs only: the command line a turn would run with (no process started; the two files are written in the check's data folder).</summary>
    internal static IReadOnlyList<string> ArgumentsForCheck(AgentModel model, bool resume) =>
        [.. Arguments("00000000-0000-0000-0000-000000000000", resume, "poe2pt-check", model, Paths.Data("agent"), stream: !model.Search)];
}
