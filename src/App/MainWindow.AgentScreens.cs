using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.App.Compendium;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Config;
using PoE2PriceTool.Monitoring;
using PoE2PriceTool.Net;
using static PoE2PriceTool.App.Agent.AgentTools;

namespace PoE2PriceTool.App;

/// <summary>
/// The agent's screen tools: what he asks for by voice done on the app's own pages, the way his clicks do it. Dillon 12-06 17:50 UTC: "The scope for
/// the MCP in my eyes would be something like changes different tabs for you. It can like do a price check for you. It can like build a item search. It
/// can move an item from item search to price monitor. It can stop price monitors. It can move a item search to a live search. It can like switch tabs
/// for you in here. So if I'm like go to campaign act 3, the Grellwood sort of thing. Pull up modifiers, find me this thing, create a project for a T1
/// physical ring with 30% elemental resistance. Like, that's what I want it to be able to do. Can you ID this stash tab sort of thing? All of that
/// information essentially in the system. Find me this skill gem as well, search in the compendium."
/// Every page change goes through Pages.SelectedItem (AgentShowPage) - the one way the window switches pages - and every Compendium sub-tab through
/// its own pill, so the switching animation (D-85, the UI session's UAN12: "the switching between things needs the animation") applies to them when it
/// lands. Each tool runs on the window's thread. In a check run (TestMode) a tool that would copy, search, start a monitor or a live search, or write a
/// file answers what it would do with "a check run: nothing was sent" and only shows the page.
/// </summary>
public partial class MainWindow
{
    const string AgentCheckNote = "a check run: nothing was sent";

    /// <summary>The Settings pop-up waiting for him to come back to the app (settings-waits-for-the-app), or null.</summary>
    EventHandler? _settingsOnReturn;

    /// <summary>The last search item_search made (its league, id and name), for search_to_monitor and search_to_live.</summary>
    (string League, string Id, string Name)? _agentSearch;

    /// <summary>A tool's work on the window's thread.</summary>
    Task<string> OnUi(Func<Task<string>> work, CancellationToken ct) => Dispatcher.InvokeAsync(work, DispatcherPriority.Normal, ct).Task.Unwrap();

    /// <summary>The page shown, as a click on its tab shows it.</summary>
    void AgentShowPage(TabItem page)
    {
        if (!ReferenceEquals(Pages.SelectedItem, page)) Pages.SelectedItem = page;
    }

    /// <summary>The Crafting bases page's tab (it has no name of its own in the XAML): the tab its root is on.</summary>
    TabItem CraftingTab
    {
        get
        {
            DependencyObject? at = CraftingRoot;
            while (at is not null and not TabItem) at = LogicalTreeHelper.GetParent(at);
            return at as TabItem ?? throw new AgentToolException("The Crafting bases page was not found.");
        }
    }

    /// <summary>The page the window shows, by its tab's name ("Price check", "Item search", a live search's name), and Settings when it is open over it.</summary>
    internal string AgentPageName()
    {
        var name = "?";
        if (Pages.SelectedItem is TabItem t)
        {
            var live = _liveTabs.FirstOrDefault(kv => ReferenceEquals(kv.Value.Tab, t)).Key;
            name = t.Header as string ?? (live is not null ? "live search: " + live.Spec.Name : t.Name);
        }
        return SettingsLayer.Visibility == Visibility.Visible ? name + " (Settings open over it)" : name;
    }

    /// <summary>The window's part of the agent's tools (AgentToolContext.AddScreenTools).</summary>
    void AddAgentScreenTools(AgentToolRegistry r)
    {
        r.Add(SwitchTabTool());
        r.Add(OpenCompendiumTool());
        r.Add(PriceCheckTool());
        r.Add(ItemSearchTool());
        r.Add(SearchToMonitorTool());
        r.Add(SearchToLiveTool());
        r.Add(StopMonitorsTool());
        r.Add(CraftingProjectTool());
        r.Add(PriceStashTabTool());
        r.Add(SearchListingsTool());
    }

    // ---- switch_tab ----

    /// <summary>
    /// CLAUDE-CHOICE(switch-tab-settings-left-open): a page asked for while the Settings pop-up is open is shown under it, and the pop-up is left open
    /// (the answer says so) | IMPLIES: what he was typing in Settings is never thrown away by the agent; he closes it himself.
    /// CLAUDE-CHOICE(settings-waits-for-the-app): while the game is in front, Settings (whose pop-up takes the keyboard's focus) opens only when he comes
    /// back to the app - no tool focuses or brings up a window over the game (Dillon 12-06 17:59 UTC: "Don't want to go ahead and change the screen
    /// because I don't want to click off the game") | IMPLIES: "open settings" while he plays answers that it opens when he is back in the app.
    /// CLAUDE-CHOICE(settings-wait-2-minutes): the waiting Settings opens only if he comes back to the app within 2 minutes of asking; later it is
    /// dropped | IMPLIES: an "open settings" from an hour ago never pops up when he next clicks into the app.
    /// </summary>
    AgentTool SwitchTabTool() => new("switch_tab",
        "Shows one of the app's pages: price_check, stash_tabs, crafting_bases, item_search, buy_maps (Waystones by pool hits, tablets by lines), price_monitor, loot_filter, compendium, settings (the Settings pop-up), " +
        "or live_search (one live search's own tab, by name).",
        Schema(("page", "enum:price_check|stash_tabs|crafting_bases|item_search|buy_maps|price_monitor|loot_filter|compendium|settings|live_search", "The page"),
               ("name", "string", "live_search: the live search's name")),
        (args, ct) => OnUi(async () =>
        {
            var page = Str(args, "page") ?? throw new AgentToolException("page names the page.");
            switch (page)
            {
                case "settings":
                    if (!TestMode && GameWindow.GameInFront())
                    {
                        if (_settingsOnReturn is { } waiting) Activated -= waiting;
                        var until = DateTime.Now + TimeSpan.FromMinutes(2);
                        void OpenOnReturn(object? sender, EventArgs e)
                        {
                            Activated -= OpenOnReturn;
                            _settingsOnReturn = null;
                            if (DateTime.Now <= until) OpenSettings();
                        }
                        _settingsOnReturn = OpenOnReturn;
                        Activated += OpenOnReturn;
                        return Json(new { shown = AgentPageName(), note = "the game is in front: Settings opens if he comes back to the app within 2 minutes (nothing takes the game's focus)" });
                    }
                    OpenSettings();
                    return Json(new { shown = "Settings (the pop-up over the page)" });
                case "live_search":
                    var runs = _live?.Runs.ToList() ?? [];
                    var name = Str(args, "name") ?? throw new AgentToolException("live_search needs the live search's name.");
                    var run = CompendiumView.FindLoose(runs, name, x => x.Spec.Name)
                              ?? throw new AgentToolException($"No live search \"{name}\" (live searches: {(runs.Count == 0 ? "none" : string.Join(", ", runs.Select(x => x.Spec.Name)))}).");
                    ShowLiveTab(run);
                    break;
                default:
                    AgentShowPage(page switch
                    {
                        "price_check" => PriceCheckPage,
                        "stash_tabs" => StashPage,
                        "crafting_bases" => CraftingTab,
                        "item_search" => LivePage,
                        "buy_maps" => BuyPage,
                        "price_monitor" => MonitorPage,
                        "loot_filter" => FilterPage,
                        "compendium" => CompendiumPage,
                        _ => throw new AgentToolException("page is price_check, stash_tabs, crafting_bases, item_search, buy_maps, price_monitor, loot_filter, compendium, settings or live_search."),
                    });
                    break;
            }
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            return Json(new { shown = AgentPageName() });
        }, ct));

    // ---- open_compendium ----

    AgentTool OpenCompendiumTool() => new("open_compendium",
        "Opens the Compendium page at a section and shows what was asked: campaign (an act, a zone by name), modifiers (an item class's modifiers, a " +
        "search, a modifier card opened), uniques (a group, a search, a unique opened), skills (a kind or group such as 'Bows', a search, a gem opened), " +
        "keywords (a search, or a keyword by name: shown first, its definition said), regex (his saved regexes: a search, or one picked by its title is " +
        "copied to the clipboard as a click on it does), skill_tree and filterblade (their tab shown; web pages, no search or pick). " +
        "Says what is on screen. Use compendium_search to read the data itself.",
        Schema(("section", "enum:campaign|modifiers|uniques|skills|keywords|regex|skill_tree|filterblade", "The Compendium's section"),
               ("group", "string", "modifiers: the item class ('Rings'); uniques: the group; skills: the gem kind or a group ('Bows', 'Uncut Support Gem (Level 3)')"),
               ("search", "string", "Words for the section's search box (left out: the box is emptied)"),
               ("pick", "string", "The card to open (a modifier, a unique, a gem, a keyword), in campaign the zone, in regex the title of the regex to copy"),
               ("act", "integer", "campaign: the act")),
        (args, ct) => OnUi(async () =>
        {
            var section = Str(args, "section")?.ToLowerInvariant() ?? throw new AgentToolException("section is campaign, modifiers, uniques, skills, keywords, regex, skill_tree or filterblade.");
            AgentShowPage(CompendiumPage);
            if (CompendiumPage.Content is not CompendiumView view) throw new AgentToolException("The Compendium page is not there.");
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            var shown = await view.ShowForAgentAsync(section, Str(args, "group"), Str(args, "search"), Str(args, "pick"), Int(args, "act"));
            return Json(new { shown, page = AgentPageName() });
        }, ct));

    // ---- price_check ----

    /// <summary>
    /// CLAUDE-CHOICE(price-check-hovered): "do a price check for you" while he plays prices the item under his mouse in the game: the app sends the game
    /// Ctrl+C (as the Alt overlay sends its copy) only when the game is in front, and the copy is priced as every copy is (the clipboard's listener) |
    /// IMPLIES: the agent puts one key press into the game; with the game not in front nothing is sent and the answer says so.
    /// CLAUDE-CHOICE(price-check-wait): the answer waits for the price (up to 3 minutes); past the tools' 45 s deadline (AgentToolRegistry) the call
    /// answers "still working" and job_status gives its answer when the price is in | IMPLIES: a slow search is still finished and shown, and the model is
    /// never left waiting past the relay's 60 s.
    /// </summary>
    AgentTool PriceCheckTool() => new("price_check",
        "Price checks an item, as a copy in the game does, and shows it on the Price check page. source: hovered (the default: the item under his mouse " +
        "in the game - the app sends the game Ctrl+C), recent (a check already in the list priced again, n = 1 the newest), text (the item's text as the " +
        "game copies it). recent_checks reads the prices. price: false only READS the item - its lines, their tiers (prefix or suffix, the best tier " +
        "its base can have at its item level) and its item level - with no search, not priced and the page left as it is: use it to know his item " +
        "before comparing listings with it (search_listings, recent_checks with listings: true).",
        Schema(("source", "enum:hovered|recent|text", "Which item"), ("n", "integer", "recent: which check (1 = the newest)"),
               ("text", "string", "text: the item's text as the game copies it"),
               ("price", "boolean", "false: read the item only (no search, not priced); left out: priced")),
        (args, ct) => OnUi(async () =>
        {
            if (Bool(args, "price") == false) return await AgentReadItemAsync(args, ct);
            var source = Str(args, "source")?.ToLowerInvariant() ?? "hovered";
            AgentShowPage(PriceCheckPage);
            switch (source)
            {
                case "hovered":
                {
                    if (TestMode)
                        return Json(new { wouldDo = "Ctrl+C sent to the game over the item under the mouse, the copy priced as any copy is", page = AgentPageName(), note = AgentCheckNote });
                    if (!GameWindow.GameInFront()) throw new AgentToolException("Path of Exile 2 is not in front, so no copy was sent: hover the item in the game and ask again.");
                    var before = _checks.FirstOrDefault();
                    var sequence = GameCopy.ClipboardSequence();
                    if (!GameCopy.SendCtrlC()) throw new AgentToolException("Windows did not take the Ctrl+C (another program blocked the keys).");
                    var wait = Stopwatch.StartNew();
                    while (ReferenceEquals(_checks.FirstOrDefault(), before) && wait.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(100, ct);
                    if (ReferenceEquals(_checks.FirstOrDefault(), before))
                        throw new AgentToolException(GameCopy.ClipboardSequence() == sequence
                            ? "No copy came from the game: the mouse may not be over an item (or the game runs as administrator and drops the keys)."
                            : "The game's copy was not an item the app prices.");
                    return await AgentCheckAnswerAsync(_checks[0], ct);
                }
                case "recent":
                {
                    var n = Int(args, "n") ?? 1;
                    var entry = _checks.ElementAtOrDefault(n - 1) ?? throw new AgentToolException($"There {(_checks.Count == 1 ? "is 1 check" : $"are {_checks.Count} checks")} in the list.");
                    CheckList.SelectedItem = entry;
                    if (TestMode) return Json(new { item = entry.Title, wouldDo = "priced again (trade searches)", page = AgentPageName(), note = AgentCheckNote });
                    entry.SearchPressed = true; // asked to price it again: as a press on "Search again"
                    await PriceEntryAsync(entry);
                    return await AgentCheckAnswerAsync(entry, ct);
                }
                case "text":
                {
                    var text = Str(args, "text") ?? throw new AgentToolException("text needs the item's text.");
                    if (!CopiedItemParser.LooksLikeItem(text)) throw new AgentToolException("That text is not a PoE2 item as the game copies it (Item Class:, Rarity:, its name ...).");
                    if (TestMode) return Json(new { wouldDo = "the text read and priced as a copy is", page = AgentPageName(), note = AgentCheckNote });
                    var before = _checks.FirstOrDefault();
                    await CopiedTextAsync(text);
                    if (ReferenceEquals(_checks.FirstOrDefault(), before)) throw new AgentToolException("The text was not read as an item (or the same text was checked a moment ago).");
                    return await AgentCheckAnswerAsync(_checks[0], ct);
                }
                default: throw new AgentToolException("source is hovered, recent or text.");
            }
        }, ct));

    /// <summary>price-check-wait: the check's item and whether it is priced yet.</summary>
    async Task<string> AgentCheckAnswerAsync(CheckEntry entry, CancellationToken ct)
    {
        CheckList.SelectedItem = entry;
        var wait = Stopwatch.StartNew();
        while (entry.Busy && wait.Elapsed < TimeSpan.FromMinutes(3)) await Task.Delay(250, ct);
        return Json(new
        {
            item = entry.Title,
            priced = !entry.Busy,
            page = AgentPageName(),
            note = entry.Busy ? "still pricing: recent_checks reads its prices when it is done" : "recent_checks reads its prices",
        });
    }

    // ---- item_search ----

    /// <summary>
    /// CLAUDE-CHOICE(item-search-one-search): item_search makes the search on the trade site through the request guard - one search, plus the tier
    /// floors' own searches for a line given as "tier N or better", as the Crafting bases page's pricing makes them - and opens its result in the Item
    /// search page's browser | IMPLIES: each ask costs trade searches from the same budget as Ctrl+C; the search is the trade site's own, so search_to_monitor
    /// and search_to_live take it as they take a search he made in the browser.
    /// CLAUDE-CHOICE(item-search-room-first): the request guard is asked first (RoomAt) for room for all its searches; with no room now it answers when
    /// there is ("room at HH:mm") and nothing is searched or queued | IMPLIES: an item_search never waits behind the limit, so the model never sees a
    /// timeout and asks a second time.
    /// </summary>
    AgentTool ItemSearchTool() => new("item_search",
        "Builds a trade search for an item (a base or item class, rarity, item level, lines each 'tier N or better' or 'at least'), makes it on the trade " +
        "site (one search, plus one per 'tier N' line to find its floor) and opens it on the Item search page. search_to_monitor / search_to_live take it on.",
        ItemSpecSchema("search"),
        (args, ct) => OnUi(async () =>
        {
            var b = ReadItemSpec(args, _e, "");
            if (b.Name.Length == 0) b.Name = AgentName(b);
            AgentShowPage(LivePage);
            var need = 1 + b.Affixes.Count(a => a.UpToTier is < 99 && a.Min is null);
            var room = _e.Guard.RoomAt(Policies.Search, need, 0).AtUtc;
            var roomNow = room <= DateTime.UtcNow.AddSeconds(5);
            if (TestMode)
                return Json(new { wouldSearch = AgentTools.Describe(b), searches = need, roomNow, page = AgentPageName(), note = AgentCheckNote });
            if (!roomNow)
                throw new AgentToolException($"The trade site's search limit has no room for this now ({need} search{(need == 1 ? "" : "es")}): room at {room.ToLocalTime():HH:mm}. Nothing was searched or queued.");
            var league = _e.Settings.League;
            SearchResult result;
            try
            {
                var query = await _e.BaseTracker.BuildQueryAsync(b, ct);
                result = await _e.Trade.SearchAsync(league, query, ct);
            }
            catch (Exception ex) when (ex is TradeException or InvalidOperationException or System.Net.Http.HttpRequestException)
            {
                throw new AgentToolException("The search was not made: " + ex.Message);
            }
            _agentSearch = (league, result.Id, b.Name);
            OpenSearchInBrowser(league, result.Id);
            Log.Info($"Agent: item search \"{b.Name}\" ({AgentTools.Describe(b)}): {result.Total} listed, search {result.Id}.");
            return Json(new { searched = AgentTools.Describe(b), name = b.Name, listed = result.Total, link = SearchUrl(league, result.Id), page = AgentPageName() });
        }, ct));

    /// <summary>
    /// CLAUDE-CHOICE(agent-default-name): a search or a project given no name is named after what it asks ("Ring, rare: ..."), cut to 60 characters |
    /// IMPLIES: the Crafting bases list and the monitors show the agent's entries by what they search.
    /// </summary>
    static string AgentName(CraftingBase b)
    {
        var text = AgentTools.Describe(b);
        return text.Length <= 60 ? text : text[..57] + "...";
    }

    // ---- search_to_monitor / search_to_live ----

    /// <summary>
    /// The search a "move it" tool takes. CLAUDE-CHOICE(agent-search-which): a link or id he gives; else the search open in the Item search page's
    /// browser (where item_search opens its own); else the last item_search | IMPLIES: "monitor this" after he browsed to another search on the page
    /// takes the one on screen. Its name: the one given, else item_search's name for that search, else the page's own name for it.
    /// </summary>
    (string League, string Id, string? Name) AgentSearchFor(JsonObject args)
    {
        if (Str(args, "search") is { } given)
        {
            var parsed = _live?.ParseSearch(given) ?? _monitors?.ParseSearch(given)
                         ?? throw new AgentToolException("That is not a trade search link (.../trade2/search/poe2/<league>/<id>) or a search id.");
            return (parsed.League, parsed.Id, _agentSearch is { } a && a.Id == parsed.Id ? a.Name : null);
        }
        if (BrowserSearch() is { } open) return (open.League, open.Id, _agentSearch is { } a && a.Id == open.Id ? a.Name : null);
        if (_agentSearch is { } last) return (last.League, last.Id, last.Name);
        throw new AgentToolException("No search: make one with item_search, open one on the Item search page, or give its link.");
    }

    AgentTool SearchToMonitorTool() => new("search_to_monitor",
        "Makes a price monitor of a trade search (it re-runs every N minutes while the app is open and tracks the price): the search given, else the one " +
        "open on the Item search page, else the last item_search. Shows the Price monitor page.",
        Schema(("search", "string", "A trade search link or id (left out: the one on the Item search page)"), ("name", "string", "The monitor's name"),
               ("minutes", "integer", "How often it runs (left out: the page's choice, 30 unless he picked another)")),
        (args, ct) => OnUi(async () =>
        {
            var s = AgentSearchFor(args);
            var name = Str(args, "name") ?? s.Name ?? "";
            AgentShowPage(MonitorPage);
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            // As the Item search page's Create price monitor: a search already monitored is said so and not started again (Add would restart a stopped one).
            if (_monitors?.Runs.FirstOrDefault(r => r.Spec.SearchId == s.Id && r.Spec.League == s.League) is { } had)
                throw new AgentToolException($"Already a price monitor: \"{had.Spec.Name}\"{(had.Spec.On ? "" : " (stopped)")} - see the Price monitor page.");
            if (TestMode) return Json(new { wouldMonitor = SearchUrl(s.League, s.Id), name, page = AgentPageName(), note = AgentCheckNote });
            // keepNameBox: a name he is typing in the page's Name box is left as it is.
            var run = AddMonitor(SearchUrl(s.League, s.Id), name, keepNameBox: true) ?? throw new AgentToolException(MonitorAddNote.Text);
            string? minutesNote = null;
            if (Int(args, "minutes") is { } minutes && minutes >= 1 && minutes != run.Spec.IntervalMinutes)
            {
                SetMonitorInterval(run, minutes);
                if (run.Spec.IntervalMinutes != minutes)
                    minutesNote = $"its first run had started, so it runs every {run.Spec.IntervalMinutes} minutes: ask again for every {minutes} once that run is done";
            }
            return Json(new { monitor = run.Spec.Name, everyMinutes = run.Spec.IntervalMinutes, note = minutesNote, page = AgentPageName() });
        }, ct));

    AgentTool SearchToLiveTool() => new("search_to_live",
        "Makes a trade search a live search (new listings come in as they are listed; its own tab at the top): the search given, else the one open on the " +
        "Item search page, else the last item_search.",
        Schema(("search", "string", "A trade search link or id (left out: the one on the Item search page)"), ("name", "string", "The live search's name"),
               ("sellers", "enum:available|securable|onlineleague|online|any", "Which sellers (left out: as the search has it)")),
        (args, ct) => OnUi(async () =>
        {
            var s = AgentSearchFor(args);
            var sellers = Str(args, "sellers");
            var name = Str(args, "name") ?? s.Name ?? (LiveSummaryOf(s.Id) is { Readable: true } summary ? summary.Auto : "");
            if (TestMode)
            {
                AgentShowPage(LivePage);
                return Json(new { wouldGoLive = SearchUrl(s.League, s.Id), name, sellers = sellers ?? "as the search has it", page = AgentPageName(), note = AgentCheckNote });
            }
            var run = await MakeLiveAsync(s.League, s.Id, name, sellers, null);
            if (run is null)
            {
                AgentShowPage(LivePage);
                throw new AgentToolException(LiveAddNote.Text);
            }
            return Json(new { live = run.Spec.Name, sellers = run.Sellers, page = AgentPageName() });
        }, ct));

    // ---- stop_monitors ----

    /// <summary>
    /// CLAUDE-CHOICE(stop-monitors-needs-a-name): stop_monitors stops the running monitors whose names hold the words given, or every running one only
    /// with all: true | IMPLIES: a misheard name never stops every monitor; a stopped monitor stays in the list, stopped, and starts again from its page.
    /// </summary>
    AgentTool StopMonitorsTool() => new("stop_monitors",
        "Stops price monitors: those whose name holds the words given, or every running one with all: true. They stay in the list, stopped.",
        Schema(("name", "string", "Words of the monitor's name"), ("all", "boolean", "Every running monitor")),
        (args, ct) => OnUi(async () =>
        {
            AgentShowPage(MonitorPage);
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if (_monitors is null) throw new AgentToolException("The monitors are not running (monitors.json was not read).");
            var on = _monitors.Runs.Where(x => x.Spec.On).ToList();
            var name = Str(args, "name");
            List<MonitorRun> chosen;
            if (name is { Length: > 0 }) chosen = on.Where(x => x.Spec.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } held
                ? held : CompendiumView.FindLoose(on, name, x => x.Spec.Name) is { } loose ? [loose] : [];
            else if (Bool(args, "all") == true) chosen = on;
            else throw new AgentToolException("Give the monitor's name, or all: true to stop every running monitor.");
            if (chosen.Count == 0)
                throw new AgentToolException($"No running monitor {(name is null ? "" : $"named \"{name}\" ")}(running: {(on.Count == 0 ? "none" : string.Join(", ", on.Select(x => x.Spec.Name)))}).");
            var names = chosen.Select(x => x.Spec.Name).ToList();
            if (TestMode) return Json(new { wouldStop = names, page = AgentPageName(), note = AgentCheckNote });
            foreach (var run in chosen) _monitors.Stop(run);
            ShowMonitors();
            Log.Info($"Agent: monitors stopped - {string.Join(", ", names)}.");
            return Json(new { stopped = names, stillRunning = _monitors.Runs.Where(x => x.Spec.On).Select(x => x.Spec.Name).ToList(), page = AgentPageName() });
        }, ct));

    // ---- crafting_project ----

    /// <summary>
    /// CLAUDE-CHOICE(project-is-crafting-base): his "create a project for a T1 physical ring with 30% elemental resistance" is a new entry on the
    /// Crafting bases page (the page's own kind of entry: what to search, then priced), added to crafting-bases.json through json_update's one-entry
    /// edit (the file backed up first, the rest of it kept as he wrote it) and priced at once as the page prices a base it adds | IMPLIES: a project is
    /// what the page calls a base; its attempt costs (the right card) are left for him to set on the page.
    /// </summary>
    AgentTool CraftingProjectTool() => new("crafting_project",
        "Creates a crafting project: a new entry on the Crafting bases page (an item to craft and price - base or item class, rarity, item level, lines " +
        "each 'tier N or better' or 'at least'), saved to crafting-bases.json and priced (trade searches). Shows the Crafting bases page.",
        ItemSpecSchema("project"),
        (args, ct) => OnUi(async () =>
        {
            var b = ReadItemSpec(args, _e, "");
            if (b.Name.Length == 0) b.Name = AgentName(b);
            var written = await EditEntryAsync("crafting-bases.json", "add", b.Name, ProjectEntry(b), TestMode, ct);
            AgentShowPage(CraftingTab);
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            EnsureCraftingPage();
            if (TestMode) return Json(new { wouldAdd = AgentTools.Describe(b), name = b.Name, file = JsonNode.Parse(written), page = AgentPageName(), note = AgentCheckNote });
            await AgentConfigChangedAsync("crafting-bases.json");
            var at = _e.Bases.Bases.FindIndex(x => string.Equals(x.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            if (at < 0) throw new AgentToolException("crafting-bases.json was written but the project did not read back from it.");
            RedrawBaseRows(at);
            _ = PriceBaseAsync(_e.Bases.Bases[at], "base", "made by the agent");
            return Json(new { added = AgentTools.Describe(b), name = b.Name, file = JsonNode.Parse(written), pricing = "being priced now: the Crafting bases page shows its price", page = AgentPageName() });
        }, ct));

    /// <summary>The project as crafting-bases.json writes an entry: only the fields that are not at their defaults (as the page's save trims them).</summary>
    static JsonObject ProjectEntry(CraftingBase b)
    {
        var entry = new JsonObject();
        if (b.BaseType.Length > 0) entry["baseType"] = b.BaseType;
        if (b.ItemClass.Length > 0) entry["itemClass"] = b.ItemClass;
        if (b.Attributes is { } of) entry["attributes"] = of;
        entry["rarity"] = b.Rarity;
        if (b.MinItemLevel > 0) entry["minItemLevel"] = b.MinItemLevel;
        if (b.Join == "or") entry["join"] = "or";
        var affixes = new JsonArray();
        foreach (var a in b.Affixes)
        {
            var line = new JsonObject { ["text"] = a.Text };
            if (a.UpToTier is { } t) line["upToTier"] = t;
            if (a.Min is { } m) line["min"] = m;
            if (a.Pseudo is { } p) line["pseudo"] = p;
            if (a.Generation.Length > 0) line["generation"] = a.Generation;
            affixes.Add(line);
        }
        entry["affixes"] = affixes;
        return entry;
    }

    // ---- price_stash_tab ----

    /// <summary>The last estimate price_stash_tab answered: the tab, the trade searches it said, when, whether it was the estimate of loading the tabs,
    /// the hot mic turn it was said in and whether it said the run passes a limit.</summary>
    internal sealed record AgentStashEstimate(string Tab, int Searches, DateTime At, bool Load, int Turn, bool Over);

    AgentStashEstimate? _agentStashEstimate;

    /// <summary>
    /// CLAUDE-CHOICE(stash-go-keeps-5-minutes): his go prices only after the tool's own estimate for that same tab, in a later hot mic turn than the
    /// estimate's (AgentMode.TurnNumber), within 5 minutes of it, and only while the run - worked out again at the go - needs no more searches than the
    /// estimate said and its verdict is no worse (said safe, now over a limit); any other go (no estimate, the same turn, another tab, an older one,
    /// more searches or a worse verdict now) answers the estimate again and searches nothing | IMPLIES: "price my dump tab, go ahead" first hears the
    /// number, and his go comes in a turn of its own; a go said more than 5 minutes after the estimate hears it again.
    /// </summary>
    static readonly TimeSpan StashEstimateKeeps = TimeSpan.FromMinutes(5);

    /// <summary>
    /// His decision (T23, 12-06 23:04 UTC): "ID this stash tab just means like check the items in the stash tab. Like ID being identify." - the tool is
    /// the Stash tabs page's "Price check this tab": every item in the tab priced, the notable ones marked.
    /// His rule for the page holds for the agent too (Dillon 12-06: "I would love for it to estimate the total like trade searches basically that are
    /// going to be a result of the action you're doing"): without go the tool answers the estimate - the page's window's own numbers (MakeStashEstimate)
    /// - and searches nothing, the load of his public tabs included; with go after that estimate (stash-go-keeps-5-minutes) it does what the estimate
    /// said, without the page's window.
    /// CLAUDE-CHOICE(stash-agent-load-is-asked): with no tabs loaded, the first answer says the tabs are not loaded and what loading them costs; his go
    /// loads them (the page's "Load my public tabs", trade searches by his account name) and answers the tab's own estimate; a second go prices it |
    /// IMPLIES: pricing a tab by voice right after the app starts takes three asks (the load's cost, the tab's estimate, go).
    /// </summary>
    AgentTool PriceStashTabTool() => new("price_stash_tab",
        "Price checks ('IDs') one of his public stash tabs on the Stash tabs page. Without go it searches NOTHING and answers the estimate (items, trade " +
        "searches, the 6-hour limits, how long; or, when his tabs are not loaded yet, what loading them costs): tell him, and call again with go: true " +
        "only after he says go. A go is taken only within 5 minutes of the estimate for that same tab.",
        Schema(("tab", "string", "The tab's name"), ("go", "boolean", "He said go to the estimate you told him")),
        (args, ct) => OnUi(async () =>
        {
            var tabName = Str(args, "tab") ?? throw new AgentToolException("tab names the stash tab.");
            var go = Bool(args, "go") == true;
            AgentShowPage(StashPage);
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            var turn = AgentMode.TurnNumber;
            string? GoRefused(string tab, bool load, int searches, bool over) =>
                !go ? null
                : _agentStashEstimate is not { } last ? "no estimate was given yet: here it is"
                : last.Load != load || !string.Equals(last.Tab, tab, StringComparison.OrdinalIgnoreCase) ? $"the last estimate was for {(last.Load ? "loading the tabs" : last.Tab)}, not this: here is this one's"
                : turn <= last.Turn ? "a go is taken only after he has heard the estimate, in a later turn: tell him this estimate"
                : DateTime.Now - last.At > StashEstimateKeeps ? $"the estimate is from {last.At:HH:mm}, over 5 minutes ago: here it is again"
                : searches > last.Searches ? $"it needs {searches} searches now, more than the {last.Searches} said: here is the new estimate"
                : over && !last.Over ? "it now passes a trade site limit, which the estimate he heard did not: here is the new estimate"
                : "";
            // Round 60: Waystone pages read with the mouse are not his public tabs; one of them named is priced, anything else has the public tabs read first.
            if (_tabs.All(t => t.ReadPage) && CompendiumView.FindLoose(_tabs, tabName, t => t.Name) is null)
            {
                if (GoRefused(tabName, load: true, 0, false) is not "")
                {
                    var why = GoRefused(tabName, load: true, 0, false);
                    _agentStashEstimate = new AgentStashEstimate(tabName, 0, DateTime.Now, Load: true, turn, false);
                    return Json(new
                    {
                        tab = tabName, loaded = false,
                        estimate = "his public tabs are not loaded: loading them reads every public tab by his account name on the trade site - one search (more " +
                                   "when they hold over 100 items: split by category) and one fetch per 10 items - and prices nothing",
                        goNotTaken = why,
                        next = "nothing was searched: tell him; call again with go: true only after he says go (the load, then this tab's own estimate)",
                        page = AgentPageName(),
                    });
                }
                _agentStashEstimate = null;
                if (TestMode) return Json(new { tab = tabName, wouldDo = "his public tabs loaded (trade searches by his account name), then the tab's estimate", page = AgentPageName(), note = AgentCheckNote });
                if (string.IsNullOrWhiteSpace(_e.Settings.AccountName)) throw new AgentToolException("No account name in Settings, so his public tabs cannot be read.");
                if (_work is null) LoadTabs_Click(LoadTabsButton, new RoutedEventArgs());
                var wait = Stopwatch.StartNew();
                while (_work is not null && wait.Elapsed < TimeSpan.FromMinutes(3)) await Task.Delay(250, ct);
                if (_work is not null) throw new AgentToolException("His public tabs are still loading (the Stash tabs page shows it): ask again in a moment.");
                if (_tabs.Count == 0) throw new AgentToolException("No public tabs were loaded: " + StatusText.Text);
                go = false; // the go was for the load; the tab's estimate comes next
            }
            var tab = CompendiumView.FindLoose(_tabs, tabName, t => t.Name)
                      ?? throw new AgentToolException($"No loaded tab \"{tabName}\" (tabs: {string.Join(", ", _tabs.Select(t => t.Name))}).");
            if (TabList.Items.OfType<TabRow>().FirstOrDefault(row => row.Tab == tab) is { } shown) TabList.SelectedItem = shown;
            var plan = MakeStashPlan([tab]);
            var est = MakeStashEstimate([tab], plan);
            if (GoRefused(tab.Name, load: false, plan.Searches, est.Over) is not "")
            {
                var why = GoRefused(tab.Name, load: false, plan.Searches, est.Over);
                _agentStashEstimate = new AgentStashEstimate(tab.Name, plan.Searches, DateTime.Now, Load: false, turn, est.Over);
                return Json(new
                {
                    tab = tab.Name, items = est.Items, tradeSearches = est.Searches, pricedWithoutSearch = est.Free, fetchesUpTo = est.Fetches,
                    takesAbout = est.Takes, pace = est.PaceNote.Replace("\u2060", ""), limit = est.Verdict, otherLimit = est.SecondLine, frees = est.Oldest.Length > 0 ? est.Oldest : null,
                    goNotTaken = why,
                    next = "nothing was searched: tell him the estimate; price it (go: true) only after he says go, within 5 minutes",
                    page = AgentPageName(),
                });
            }
            _agentStashEstimate = null;
            if (TestMode) return Json(new { tab = tab.Name, wouldPrice = $"{est.Items} items, {est.Searches} trade searches", page = AgentPageName(), note = AgentCheckNote });
            if (_work is not null) throw new AgentToolException("A stash job is already running (the Stash tabs page shows it).");
            _ = RunStashPricingAsync([tab], tab.Name, saidGo: true);
            Log.Info($"Agent: stash tab \"{tab.Name}\" priced after he said go ({est.Searches} trade searches estimated).");
            return Json(new { tab = tab.Name, pricing = true, tradeSearches = est.Searches, note = "the Stash tabs page shows its progress", page = AgentPageName() });
        }, ct));

    /// <summary>Claude's check runs only (TestMode): the last estimate made older, to see a late go answered with the estimate again.</summary>
    internal void AgeStashEstimateForCheck(TimeSpan by)
    {
        if (TestMode && _agentStashEstimate is { } e) _agentStashEstimate = e with { At = e.At - by };
    }

    /// <summary>The agent's data_refresh built data/game again: the Compendium page shows the new data (CompendiumView.ShowNewDataForAgentAsync).</summary>
    Task AgentGameDataChangedAsync(PoE2PriceTool.GameFiles.GameDataSet set) =>
        CompendiumPage.Content is CompendiumView view ? view.ShowNewDataForAgentAsync(set) : Task.CompletedTask;

    // ---- a file the agent changed ----

    /// <summary>
    /// json_update or crafting_project changed one of his files: the app reads it again and the window shows it, as after his own hand edit (the page's
    /// file-stamp checks).
    /// </summary>
    Task AgentConfigChangedAsync(string file)
    {
        try
        {
            if (file.Equals("crafting-bases.json", StringComparison.OrdinalIgnoreCase))
            {
                if (ReloadBasesIfChanged()) RedrawBaseRows();
            }
            else if (file.Equals(HeaderConfig.File, StringComparison.OrdinalIgnoreCase))
            {
                if (_e.ReloadHeaderIfChanged()) ShowHeader();
            }
            else _e.ReloadConfig();
            StatusText.Text = $"The agent changed {file}.";
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"The agent changed {file}, but it did not read back: {ex.Message}";
            Log.Error("agent", $"{file} did not read back after the agent's change", ex);
        }
        return Task.CompletedTask;
    }

    // ---- search_listings, recent_checks' listings, price_check's price: false ----
    // Dillon 12-07 01:35 UTC: "Does he have the ability to look at the data that's being pulled? And the reason I wonder that is because I want to know if
    // like I can ask him like which item do you recommend, sort of thing, like price to improvement ratio. If I did like a gear search."

    /// <summary>Claude's check runs only (TestMode): the listings search_listings answers as if fetched (the check's fixture), so its answer is checked
    /// without a request. Never set in the player's app.</summary>
    List<Listing>? _agentListingsFixture;

    internal void SetListingsFixtureForCheck(List<Listing>? listings)
    {
        if (TestMode) _agentListingsFixture = listings;
    }

    /// <summary>
    /// The search search_listings reads. CLAUDE-CHOICE(search-listings-which): a link or id he gives; else a live search's or a price monitor's search by
    /// its name (the live searches first); else the search open on the Item search page (where he does his gear searches and item_search opens its
    /// own); else the last item_search - the same order as search_to_monitor (the fresh check's M5) | IMPLIES: "the cheapest of this search" reads the
    /// search he is looking at on the page; the last item_search only when the page has none open.
    /// </summary>
    (string League, string Id, string? Name) AgentListingsSearchFor(JsonObject args)
    {
        if (Str(args, "search") is { } given)
        {
            // CLAUDE-CHOICE(search-listings-parse-unstarted): with neither the live searches nor the monitors started (a check run; a monitors.json that
            // did not read), the link is read by a MonitorService of its own (its parser alone: it loads and starts nothing) | IMPLIES: a link always
            // reads here; search_to_monitor / search_to_live still answer "not a trade search link" in that state (their code is left as it is).
            var parsed = _live?.ParseSearch(given) ?? _monitors?.ParseSearch(given) ?? new MonitorService(_e).ParseSearch(given)
                         ?? throw new AgentToolException("That is not a trade search link (.../trade2/search/poe2/<league>/<id>) or a search id.");
            return (parsed.League, parsed.Id, _agentSearch is { } a && a.Id == parsed.Id ? a.Name : null);
        }
        if (Str(args, "name") is { } name)
        {
            var lives = _live?.Runs ?? [];
            if (CompendiumView.FindLoose(lives, name, x => x.Spec.Name) is { } live)
                return (live.Spec.League.Length > 0 ? live.Spec.League : _e.Settings.League, live.Spec.SearchId, live.Spec.Name);
            var monitors = _monitors?.Runs ?? [];
            if (CompendiumView.FindLoose(monitors, name, x => x.Spec.Name) is { } monitor)
                return (monitor.Spec.League.Length > 0 ? monitor.Spec.League : _e.Settings.League, monitor.Spec.SearchId, monitor.Spec.Name);
            throw new AgentToolException($"No live search or price monitor \"{name}\" (live searches: {(lives.Count == 0 ? "none" : string.Join(", ", lives.Select(x => x.Spec.Name)))}; " +
                                         $"monitors: {(monitors.Count == 0 ? "none" : string.Join(", ", monitors.Select(x => x.Spec.Name)))}).");
        }
        if (BrowserSearch() is { } open) return (open.League, open.Id, _agentSearch is { } a2 && a2.Id == open.Id ? a2.Name : null);
        if (_agentSearch is { } last) return (last.League, last.Id, last.Name);
        throw new AgentToolException("No search: open one on the Item search page, make one with item_search, give its link, or name a live search or a price monitor.");
    }

    /// <summary>
    /// The cheapest listings of a trade search, each with its lines and price, for the agent to compare with his item. The app's own search and fetch
    /// (TradeClient, through the request guard) and its own listing reader (Listing.Parse) - the query read from the search's id and sent sorted by
    /// price, as the price monitor and the live search's remake send it.
    /// CLAUDE-CHOICE(search-listings-count): 10, 20 or 30, a number between taken up to the next ten (15 -> 20), 20 when not given | IMPLIES: each ask is
    /// one trade search and one fetch per ten listings.
    /// CLAUDE-CHOICE(search-listings-searches-again): the search is made again at each ask, also right after item_search made it | IMPLIES: the listings
    /// are the cheapest as of the ask; each ask costs its search from the same limits as a price check.
    /// CLAUDE-CHOICE(search-listings-room-first): as item_search, the request guard is asked first for room for the search and all its fetches; with no room
    /// it answers when there is ("room at HH:mm") and nothing is searched or queued | IMPLIES: the model never waits behind a limit and asks twice.
    /// CLAUDE-CHOICE(search-listings-own-left-out): his own listings (Settings' account name) are left out, as the price check leaves them out | IMPLIES:
    /// the answer can hold fewer listings than asked; it says how many were his.
    /// CLAUDE-CHOICE(search-listings-no-page): it only reads - the page shown stays as it is | IMPLIES: he sees the listings only in the agent's answer (or
    /// with item_search's page / the link it gives).
    /// </summary>
    AgentTool SearchListingsTool() => new("search_listings",
        "The cheapest listings of a trade search (cheapest first), 10, 20 or 30 (20 when not given): each one's name, base, item level, rarity, quality, " +
        "lines (kind - implicit, rune, desecrated, fractured ... - prefix or suffix, tier and the tier's roll range where the listing says), price (as " +
        "listed, in exalts, and as the app shows it), the seller's kind (instant buyout or in person - given only when the listing or the search says it, " +
        "else \"not said\") and when it was listed. The search: the one given (a link or id), else a live search's or a price monitor's by its name, else " +
        "the one open on the Item search page, else the last item_search. " +
        "One trade search and one fetch per 10 listings, from the same limits as a price check; with no room now it answers when there is and searches " +
        "nothing. " + CompareHowTo,
        Schema(("search", "string", "A trade search link or id (left out: by name, else the one open on the Item search page, else the last item_search)"),
               ("name", "string", "A live search's or a price monitor's name"),
               ("count", "integer", "How many listings: 10, 20 or 30 (20 when not given)")),
        (args, ct) => OnUi(async () =>
        {
            var s = AgentListingsSearchFor(args);
            var count = Math.Clamp(((Int(args, "count") ?? 20) + 9) / 10 * 10, 10, 30);
            JsonObject query;
            try { query = MonitorService.DecodeQuery(s.Id); }
            catch (FormatException ex) { throw new AgentToolException("The search cannot be read: " + ex.Message); }
            var sellers = SellersOption(query);
            var link = SearchUrl(s.League, s.Id);
            var fetches = count / 10;
            var room = new[] { _e.Guard.RoomAt(Policies.Search, 1, 0).AtUtc, _e.Guard.RoomAt(Policies.Fetch, fetches, 0).AtUtc }.Max();
            var roomNow = room <= DateTime.UtcNow.AddSeconds(5);
            if (TestMode)
                return Json(new
                {
                    wouldSearch = link, name = s.Name, count, searches = 1, fetchesUpTo = fetches, roomNow,
                    sellers = PoE2PriceTool.Live.LiveSearchService.SellersLabel(sellers), pricesIn = _e.PricesIn,
                    listings = _agentListingsFixture?.Take(count).Select(l => ListingJson(l, _e, sellers)).ToList(),
                    note = AgentCheckNote + (_agentListingsFixture is null ? "" : " - the listings are the check's fixture"),
                });
            if (!roomNow)
                throw new AgentToolException($"The trade site's limits have no room for this now (1 search and up to {fetches} fetch{(fetches == 1 ? "" : "es")}): " +
                                             $"room at {room.ToLocalTime():HH:mm}. Nothing was searched or queued.");
            SearchResult result;
            try
            {
                // As the price monitor and the live search's remake send a decoded query (VERIFIED 12-06 by the lead): {"query": ..., "sort": {"price": "asc"}}.
                result = await _e.Trade.SearchAsync(s.League, new JsonObject { ["query"] = query, ["sort"] = new JsonObject { ["price"] = "asc" } }, ct);
            }
            catch (Exception ex) when (ex is TradeException or InvalidOperationException or System.Net.Http.HttpRequestException)
            {
                throw new AgentToolException("The search was not made: " + ex.Message);
            }
            // Fetched ten at a time, one fetch per call as the price monitor fetches (FetchAsync's own chunk), so a later fetch that fails keeps the
            // listings already read: they are answered, with how many were not read and why (the fresh check's M4).
            var wanted = result.Ids.Take(count).ToList();
            var fetched = new List<Listing>();
            var read = 0;
            string? notRead = null;
            foreach (var chunk in wanted.Chunk(10))
            {
                try
                {
                    fetched.AddRange(await _e.Trade.FetchAsync(result, chunk, ct));
                    read += chunk.Length;
                }
                catch (Exception ex) when (ex is TradeException or InvalidOperationException or System.Net.Http.HttpRequestException)
                {
                    if (read == 0) throw new AgentToolException("The listings were not read: " + ex.Message);
                    notRead = $"{wanted.Count - read} of the {wanted.Count} asked for were not read ({ex.Message})";
                    break;
                }
            }
            var account = _e.Settings.AccountName.Trim();
            var listings = fetched.Where(l => account.Length == 0 || !string.Equals(l.Account, account, StringComparison.OrdinalIgnoreCase)).ToList();
            var mine = fetched.Count - listings.Count;
            Log.Info($"Agent: listings of search {s.Id}{(s.Name is null ? "" : $" (\"{s.Name}\")")}: {listings.Count} read of {result.Total} listed.");
            return Json(new
            {
                search = link, name = s.Name, listed = result.Total, shown = listings.Count,
                sellers = PoE2PriceTool.Live.LiveSearchService.SellersLabel(sellers), pricesIn = _e.PricesIn,
                divineInExalts = _e.ExPer("divine") is { } d ? Round(d) : (double?)null,
                listings = listings.Select(l => ListingJson(l, _e, sellers)).ToList(),
                note = string.Join("; ", new[] { mine > 0 ? $"{mine} of his own listings left out" : "", notRead ?? "" }.Where(x => x.Length > 0)) is { Length: > 0 } n ? n : null,
            });
        }, ct));

    /// <summary>
    /// recent_checks with listings: true - the Price check page's newest checks, each with the listings its price compared against his item and the
    /// page's own verdicts (ListingGrades, as the listings column groups them: better, as good or worse than his, and each measured line's verdict).
    /// CLAUDE-CHOICE(check-listings-this-run): the checks in the page's list (this run of the app), which keep their listings in memory; checks.jsonl
    /// keeps each listing's price, group and measures but not its lines, so older checks are not answered with listings and nothing new is stored |
    /// IMPLIES: after a restart he copies the item again (or the agent uses search_listings) to compare its listings.
    /// CLAUDE-CHOICE(check-listings-one): with listings: true and no count, the newest check alone | IMPLIES: "which of these" after a Ctrl+C reads that
    /// check; count asks for more (each up to 10 listings).
    /// </summary>
    Task<string> AgentCheckListingsAsync(int count, CancellationToken ct) => OnUi(() =>
    {
        var checks = _checks.Take(count).Select(entry =>
        {
            var source = ListingSource(entry);
            var which = source is null ? null
                : source.Kind == "unique" ? "same unique"
                : ReferenceEquals(source, entry.Normalized) ? "normalized"
                : ReferenceEquals(source, entry.AsIs) ? "as is"
                : "tier floor";
            var graded = source is { Kind: not "error", Listings.Count: > 0 } && !entry.Busy
                ? PoE2PriceTool.Pricing.ListingGrades.Grade(source, entry.Item, _e) : [];
            return new
            {
                time = entry.At.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                source = entry.Source,
                yourItem = ItemJson(entry.Item),
                prices = new[] { ("tier floor", entry.Floor), ("normalized", entry.Normalized), ("as is", entry.AsIs) }
                    .Where(x => x.Item2 is not null)
                    .Select(x => new
                    {
                        price = x.Item1,
                        shown = x.Item2!.Ex is { } ex ? _e.Format(ex) : "no price",
                        exalts = x.Item2.Ex is { } e2 ? Round(e2) : (double?)null,
                        undercut = x.Item2.Undercut is { } u2 ? _e.Format(u2) : null, undercutHow = x.Item2.UndercutOf.Length > 0 ? x.Item2.UndercutOf : null,
                        listed = x.Item2.Listed,
                        detail = x.Item2.Detail,
                    }).ToList(),
                listingsOf = which,
                measuredOn = source?.Measures.Select(m => m.Name).ToList(),
                asGoodWithin = $"{_e.Settings.Pricing.AsGoodPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)}%",
                listings = graded.Select(g => new
                {
                    verdict = g.Group == PoE2PriceTool.Pricing.ListingGrades.Better ? "better than his"
                        : g.Group == PoE2PriceTool.Pricing.ListingGrades.Worse ? "worse than his" : "about as good as his",
                    better = g.BetterCount, asGood = g.AsGoodCount, worse = g.WorseCount,
                    measures = g.Rows.Select(r => new
                    {
                        measure = r.Measure.Name,
                        theirs = r.Theirs is { } t ? Round(t) : (double?)null,
                        yours = r.Yours is { } y ? Round(y) : (double?)null,
                        verdict = r.Verdict.Length > 0 ? r.Verdict : "not judged (his item has none)",
                        // Round 50 (tier-verdict): a modifier line is judged by its tier against his, when both are known.
                        judgedBy = r.ByTier ? $"tier: T{r.TierTheirs} against his T{r.TierYours}" : "number",
                    }).ToList(),
                    listing = ListingJson(g.Listing, _e, null),
                }).ToList(),
                note = entry.Busy ? "still pricing: ask again when it is priced"
                    : graded.Count == 0 ? "this check compared no listings (its price made no trade search, or none were fetched)" : null,
            };
        }).ToList();
        return Task.FromResult(Json(new
        {
            checks, pricesIn = _e.PricesIn,
            note = checks.Count == 0 ? "no check in the Price check page's list (this run of the app): price_check prices one" : null,
        }));
    }, ct);

    /// <summary>
    /// price_check with price: false - his item read, never priced: no trade search, no new check in the list, the page left as it is.
    /// CLAUDE-CHOICE(read-item-own-copy): hovered sends the game the same Ctrl+C as price_check's hovered source (only with the game in front), marked as
    /// the Alt overlay marks its own copy (AltOverlayMode.Guard), so the clipboard's listener skips it and nothing is priced | IMPLIES: the agent puts one
    /// key press into the game, the copy stays on the clipboard (as after the overlay's), and the overlay's change to how it marks its copies changes this.
    /// CLAUDE-CHOICE(read-item-tiers): the tiers are the overlay's tier check (TierCheck: each modifier's tier, prefix or suffix, the best its base can
    /// have at its item level, where the roll sits), the lines also as the trade site names them | IMPLIES: a plain copy's tiers are worked out from the
    /// rolls (the check says how), an advanced copy's are the game's own.
    /// </summary>
    async Task<string> AgentReadItemAsync(JsonObject args, CancellationToken ct)
    {
        const string how = "read only: not priced, no trade search";
        switch (Str(args, "source")?.ToLowerInvariant() ?? "hovered")
        {
            case "hovered":
            {
                if (TestMode)
                    return Json(new { wouldDo = "Ctrl+C sent to the game over the item under the mouse (the copy marked as the app's own, so it is not priced); its lines, tiers and item level read", note = AgentCheckNote });
                if (!GameWindow.GameInFront()) throw new AgentToolException("Path of Exile 2 is not in front, so no copy was sent: hover the item in the game and ask again.");
                if (_e.Stats is null || _e.Names is null) throw new AgentToolException("The app's data is still loading: ask again in a moment.");
                var before = GameCopy.ClipboardSequence();
                var copy = AltOverlayMode.Guard.Mark(before, Environment.TickCount64);
                if (!GameCopy.SendCtrlC())
                {
                    AltOverlayMode.Guard.Drop(copy);
                    throw new AgentToolException("Windows did not take the Ctrl+C (another program blocked the keys).");
                }
                var wait = Stopwatch.StartNew();
                while (GameCopy.ClipboardSequence() == before && wait.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(30, ct);
                var landed = GameCopy.ClipboardSequence();
                if (landed == before)
                    throw new AgentToolException("No copy came from the game: the mouse may not be over an item (or the game runs as administrator and drops the keys).");
                AltOverlayMode.Guard.Settle(copy, landed);
                string? text = null;
                for (var attempt = 0; attempt < 3 && text is null; attempt++)
                {
                    try { text = global::System.Windows.Clipboard.ContainsText() ? global::System.Windows.Clipboard.GetText() : ""; }
                    catch (System.Runtime.InteropServices.COMException) { await Task.Delay(40, ct); } // another program holds the clipboard for a moment
                }
                AltOverlayMode.Guard.Settle(copy, GameCopy.ClipboardSequence()); // the game's copy is whole once read: every count up to here is the agent's
                if (text is null) throw new AgentToolException("The clipboard was busy (another program held it at each of three tries): ask again.");
                if (CopiedItemParser.Parse(text) is not { } copied) throw new AgentToolException("The game's copy was not an item.");
                Log.Info($"Agent: item read without pricing - {(copied.Name.Length > 0 ? copied.Name + ", " : "")}{copied.BaseType}, item level {copied.ItemLevel}.");
                return Json(new { item = CopiedItemJson(copied, _e), read = how });
            }
            case "text":
            {
                var text = Str(args, "text") ?? throw new AgentToolException("text needs the item's text.");
                if (CopiedItemParser.Parse(text) is not { } copied)
                    throw new AgentToolException("That text is not a PoE2 item as the game copies it (Item Class:, Rarity:, its name ...).");
                return Json(new { item = CopiedItemJson(copied, _e), read = how });
            }
            case "recent":
            {
                var n = Int(args, "n") ?? 1;
                var entry = _checks.ElementAtOrDefault(n - 1) ?? throw new AgentToolException($"There {(_checks.Count == 1 ? "is 1 check" : $"are {_checks.Count} checks")} in the list.");
                // A copy he has not changed on the page is read as the copy (its tiers by the tier check); else the item as the page holds it.
                var asCopied = entry.Copied is { } c && entry.ChangedFrom.Count == 0 && !entry.Item.Mods.Any(m => m.ByYou) ? c : null;
                return Json(new { item = asCopied is not null ? CopiedItemJson(asCopied, _e) : ItemJson(entry.Item), check = entry.Title, read = how });
            }
            default: throw new AgentToolException("source is hovered, recent or text.");
        }
    }
}
