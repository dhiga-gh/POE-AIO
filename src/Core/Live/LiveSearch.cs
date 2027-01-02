using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.Net;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace PoE2PriceTool.Live;

/// <summary>One saved live search (config/live-searches.json): its name, league and the trade site's search id.</summary>
public sealed class LiveSearchSpec
{
    public string Name { get; set; } = "";
    public string League { get; set; } = "";
    public string SearchId { get; set; } = "";
    /// <summary>Running; a search he stops stays stopped after a restart.</summary>
    public bool On { get; set; } = true;
    /// <summary>
    /// The search's "Auto travel" switch - Dillon 12-06 01:15: "We also need the way to like quickly indicate whether you want to automatically teleport
    /// or if you'd rather just normally teleport sort of thing"; his T5 = (a), 01:40: "With your pick around T5." On: the first new listing with a Travel
    /// to Hideout is travelled to by itself. Off: nothing travels by itself; each ping has its Travel button.
    /// Dillon 12-06 03:26: "Auto travel should be unchecked by default." (this CHANGES T5's default, which was on): off for a new search, and a saved
    /// search with no autoTravel in its JSON reads as off (the property's starting value); a saved value is kept as written.
    /// CLAUDE-CHOICE(auto-travel-kept): the switch keeps what he set across Stop/Start and restarts (saved here), rather than turning on again at each Start.
    /// </summary>
    public bool AutoTravel { get; set; } = false;
}

public sealed class LiveSearchList
{
    public List<LiveSearchSpec> Searches { get; set; } = [];
}

/// <summary>A live search as the window shows it.</summary>
public sealed class LiveRun
{
    public required LiveSearchSpec Spec { get; init; }
    public string Status { get; set; } = "stopped";
    public int Found { get; set; }
    public DateTime? LastFound { get; set; }
    /// <summary>Started (connected, connecting or waiting to try again); false once stopped.</summary>
    public bool Running => Cts != null;
    internal CancellationTokenSource? Cts;
    /// <summary>The last error written to the log for this search, so a retry that fails the same way is not logged again each time.</summary>
    internal string? LastError;
    /// <summary>
    /// Why this tab's automatic travel and whispers are paused (signed out, the game not running), or null - the re-check's M1; cleared by one of his
    /// own presses that goes through, or by switching Auto travel (auto-pause-after-refusal).
    /// </summary>
    public string? AutoPaused { get; internal set; }
    /// <summary>The listings this tab already travelled to or whispered by itself: never again by itself (the re-check's M2); his own press still works.</summary>
    internal HashSet<string> AutoActed { get; } = [];
    string? _sellers;
    /// <summary>The sellers the search looks for (its query's status), read once from its id: "Instant buyout", "In person (online in league)" ...</summary>
    public string Sellers => _sellers ??= LiveSearchService.SellersOf(Spec.SearchId);
}

/// <summary>One listing a live search found, and what happened with its Travel to Hideout (it changes when he presses Travel on its card).</summary>
public sealed class LiveHit(LiveRun run, Listing listing, DateTime at, string travel)
{
    public LiveRun Run { get; } = run;
    public Listing Listing { get; } = listing;
    public DateTime At { get; } = at;
    public string Travel { get; internal set; } = travel;
    /// <summary>What his last Make offer did ("offer copied ..."); "" before any (an instant buyout find's, D-95).</summary>
    public string Offer { get; internal set; } = "";
    /// <summary>His Travel click is being sent.</summary>
    public bool Sending { get; internal set; }
    public bool CanTravel => Listing.HideoutToken.Length > 0;
    /// <summary>An in person listing the site gave a Direct Whisper token for, its seller online (no Travel to Hideout on it): its Whisper button.</summary>
    public bool CanWhisper => CanWhisperTo(Listing);
    /// <summary>An in person listing with no Direct Whisper (no token, or the seller offline) but the site's whisper text: its Copy whisper button.</summary>
    public bool CanCopyWhisper => !CanTravel && !CanWhisper && Listing.Whisper.Length > 0;
    /// <summary>
    /// A Whisper find whose whisper did not go (refused, not sent, failed, no answer) - its card also offers Copy whisper (the fresh check's F4: a token
    /// the site no longer takes - the source says tokens last 300 s - leaves no other way to reach the seller).
    /// </summary>
    public bool WhisperTrouble => CanWhisper && !Sending && Travel.Length > 0 && !Travel.StartsWith("in person", StringComparison.Ordinal)
                                  && !Travel.StartsWith("whispered", StringComparison.Ordinal) && !Travel.StartsWith("sending", StringComparison.Ordinal)
                                  && !Travel.StartsWith("not whispered by itself", StringComparison.Ordinal);

    /// <summary>
    /// A listing the site's Direct Whisper is offered for: in person (no hideout token), with a whisper token, its seller online.
    /// CLAUDE-CHOICE(whisper-online-only): a seller marked offline (listing.account.online null or missing) gets Copy whisper, not Whisper - the source,
    /// poe2-oracle's whisper.rs, says the site offers no Direct Whisper to an offline seller | IMPLIES: a search set to "Any" sellers shows Copy whisper on
    /// an offline seller's find; an online or away seller's has Whisper.
    /// </summary>
    public static bool CanWhisperTo(Listing l) => l.HideoutToken.Length == 0 && l.WhisperToken.Length > 0 && l.SellerOnline;
}

sealed class LiveAuthException() : Exception("the site refused the session");

/// <summary>The trade site's own page could not open the live search either (the browser does not say the HTTP status); the message holds what is known.</summary>
public sealed class LivePageRefusedException(string what) : Exception(what);

/// <summary>
/// The trade site's live searches, run by the app itself - Dillon 12-06 00:16: "we could just rebuild a live search without the browser. That'd also
/// be ideal" / "you would sign in, like you would authenticate". One websocket per search at wss://www.pathofexile.com/api/trade2/live/poe2/{league}/{id}
/// (VERIFIED 12-05 in the code of four open tools), signed in with his session from the app's browser page. Each new listing is fetched and shown, and,
/// while the search's Auto travel is on, the first with a Travel to Hideout token is travelled to at once - his 00:16: "can we like cause that just to
/// happen automatically rather than having to like make it be a setting, like auto travel to hideout sort of thing? Yeah, that's completely fine with me
/// too."; his 01:15 "a way to teleport to them" is TravelNowAsync, a ping's own Travel button.
/// VERIFIED in his first test (12-06 01:07-01:27 UTC): {"auth":true}, then {"result": token} messages, the token fetched, and the first listing
/// travelled to - "the auto teleport is totally working".
/// </summary>
public sealed partial class LiveSearchService(Engine e)
{
    const string Site = "https://www.pathofexile.com";
    readonly List<LiveRun> _runs = [];
    /// <summary>The gap's start: the last travel that happened or is going (under _travelLock).</summary>
    DateTime _lastTravelUtc = DateTime.MinValue;
    /// <summary>The last travel that happened, and how many travels are going: when the last one going did not happen, the gap goes back to the last
    /// that did (two that overlap and both fail leave no gap behind).</summary>
    DateTime _lastTravelledUtc = DateTime.MinValue;
    /// <summary>What started the gap ("travel" or "whisper") and what the last action that happened was, for the line of a find held back by it.</summary>
    string _gapKind = "travel", _doneKind = "travel";
    int _travelsGoing;
    readonly object _travelLock = new();
    TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// CLAUDE-CHOICE(travel-cooldown): no second travel within 15 seconds of the last, so a burst of pings does not move him from hideout to hideout.
    /// </summary>
    public static readonly TimeSpan TravelCooldown = TimeSpan.FromSeconds(15);

    /// <summary>
    /// CLAUDE-CHOICE(manual-travel-timeout): his Travel click gives up after 30 s (the site's request limit can hold a request back); a travel that late
    /// would land him on a listing likely sold, and the card says why it did not go.
    /// </summary>
    public static readonly TimeSpan ManualTravelWait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// His trade site sign-in as a Cookie header's text ("POESESSID=...; POETOKEN=..."), read from the app's browser each time a search connects; the app
    /// never writes it anywhere and sends it to pathofexile.com only.
    /// </summary>
    public Func<Task<string?>>? Session { get; set; }

    /// <summary>
    /// A live search opened by the trade site's own page in the app's browser (the app's MainWindow.LivePage.cs): the address, told when it opens, each
    /// message in order; it ends by an exception. Null on the command line.
    /// </summary>
    public Func<string, Action, Func<string, Task>, CancellationToken, Task>? PageSocket { get; set; }
    /// <summary>The signed-in requests' client while the live searches go through the page: the page sends them, the request guard still counts them.</summary>
    public HttpClient? PageClient { get; set; }
    /// <summary>Where the live searches connect; another address only in Claude's check run with a stand-in site.</summary>
    public string SocketSite { get; init; } = "wss://www.pathofexile.com";
    /// <summary>Set once the site refused the app's own connection, for as long as the app runs: every live search then goes through the page.</summary>
    volatile bool _throughPage;
    HttpClient SignedClient => _throughPage && PageClient is { } page ? page : Http.SignedIn;
    /// <summary>The live searches go through the trade site's page now (round 113's page times say so: the page's sockets are then the app's too).</summary>
    public bool ThroughPage => _throughPage;

    /// <summary>Round 150: his session and the signed-in requests' client, for a Buy maps search sent as him (TradeClient.SearchAsync); null with no
    /// session in the app's browser. The session is read fresh each time, as a live search reads it, and never kept.</summary>
    public async Task<SignedSend?> SignedAsync()
    {
        string? session = null;
        try { session = Session is null ? null : await Session(); } catch { }
        return session is null ? null : new SignedSend(session, SignedClient);
    }

    public event Action<LiveRun>? Changed;
    public event Action<LiveHit>? Found;
    /// <summary>A ping's Travel text changed (his Travel click was sent, went or was refused).</summary>
    public event Action<LiveHit>? HitChanged;

    public IReadOnlyList<LiveRun> Runs => _runs;

    /// <summary>
    /// Why live-searches.json was not read (a mistake in it), or null. VERIFIED 12-06 (T's round 11 check runs): ConfigStore.Load throws on a mistake,
    /// and that throw stopped the window's whole start part-way - no price monitor started, the start page not shown, nothing logged but a status line.
    /// CLAUDE-CHOICE(live-file-mistake-kept): with a mistake in it, no saved search is loaded, the rest of the app starts, and the file is never written
    /// over until it reads again | IMPLIES: a search made in that sitting is not kept (said in the log); his file stays exactly as he left it.
    /// </summary>
    public string? LoadError { get; private set; }

    public void Load()
    {
        _runs.Clear();
        LoadError = null;
        try
        {
            foreach (var s in ConfigStore.Load<LiveSearchList>("live-searches.json").Searches ?? []) _runs.Add(new LiveRun { Spec = s });
        }
        catch (InvalidDataException ex)
        {
            LoadError = ex.Message; // ConfigStore.Load logged the mistake
        }
    }

    /// <summary>False for the command line's check, so it never touches his saved searches.</summary>
    public bool SaveChanges { get; init; } = true;

    void Save()
    {
        if (!SaveChanges) return;
        if (LoadError != null)
        {
            Log.Warn($"live-searches.json not saved: it has a mistake ({LoadError}) - correct it and restart the app; until then a search made now is not kept.");
            return;
        }
        ConfigStore.Save("live-searches.json", new LiveSearchList { Searches = _runs.Select(r => r.Spec).ToList() });
    }

    // A search id is letters, digits, _ and - (VERIFIED 12-06: the site now hands out long ids such as "H4sIAAAA...R_r3ak85...").
    [GeneratedRegex(@"trade2/search/poe2/([^/?#]+)/([A-Za-z0-9_-]+)")] private static partial Regex Link();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{5,}$")] private static partial Regex BareId();

    /// <summary>The league and search id of a trade site link (".../trade2/search/poe2/{league}/{id}") or a bare search id (the league in Settings); null if neither.</summary>
    public (string League, string Id)? ParseSearch(string linkOrId)
    {
        if (Link().Match(linkOrId) is { Success: true } m) return (Uri.UnescapeDataString(m.Groups[1].Value), m.Groups[2].Value);
        var bare = linkOrId.Trim();
        return BareId().IsMatch(bare) ? (e.Settings.League, bare) : null;
    }

    /// <summary>A search from a trade site link (".../trade2/search/poe2/{league}/{id}") or a bare search id (the league in Settings). Null if neither.</summary>
    public LiveRun? Add(string linkOrId, string name) => ParseSearch(linkOrId) is { } s ? AddSearch(s.League, s.Id, name) : null;

    /// <summary>
    /// The sellers a search can look for - the site's own status options (VERIFIED 12-06 from its filter list, data/cache/trade-filters.json):
    /// "available" Instant Buyout and In Person, "securable" Instant Buyout, "onlineleague" In Person (Online in League), "online" In Person (Online),
    /// "any" Any. Dillon 12-06 03:26: "There's like instant buyout, and there's in person, and there's instant buy and in person. Little note is we
    /// should have that configurable when we're setting these up."
    /// </summary>
    public static string SellersLabel(string? option) => option switch
    {
        "available" => "Instant buyout and in person",
        "securable" => "Instant buyout",
        "onlineleague" => "In person (online in league)",
        "online" => "In person (online)",
        "any" => "Any",
        null or "" => "not set in the search",
        _ => option,
    };

    /// <summary>The status option written in a search's query; null when the query has none.</summary>
    static string? StatusOption(JsonObject query) =>
        query["status"] is JsonObject status && status["option"] is JsonValue v && v.TryGetValue<string>(out var option) ? option : null;

    /// <summary>The sellers a search id looks for, as a label; "unknown" for an id the app cannot read (the site's older short ids).</summary>
    public static string SellersOf(string searchId)
    {
        try { return SellersLabel(StatusOption(PoE2PriceTool.Monitoring.MonitorService.DecodeQuery(searchId))); }
        catch (FormatException) { return "unknown (the search id cannot be read)"; }
    }

    /// <summary>
    /// A live search for a search, with the sellers he chose when setting it up (null = as the search has it). When they differ from the search's own
    /// status, the id is read back into its query (MonitorService.DecodeQuery), the query's status.option set, and one search made on the site for the new
    /// id - the live search runs on that id. Throws FormatException for an id that cannot be read, TradeException or HttpRequestException when the
    /// search fails. A new search is saved and started; one already in the list (the same league and id) is returned as it is.
    /// </summary>
    public async Task<LiveRun> AddAsync(string league, string searchId, string name, string? sellers, CancellationToken ct = default)
    {
        var id = searchId;
        if (!string.IsNullOrEmpty(sellers))
        {
            var query = PoE2PriceTool.Monitoring.MonitorService.DecodeQuery(searchId);
            var had = StatusOption(query);
            if (had != sellers)
            {
                query["status"] = new JsonObject { ["option"] = sellers };
                // As the price monitor sends a decoded query (VERIFIED 12-06 by the lead): {"query": ..., "sort": {"price": "asc"}}.
                var body = new JsonObject { ["query"] = query, ["sort"] = new JsonObject { ["price"] = "asc" } };
                var result = await e.Trade.SearchAsync(league, body, ct);
                if (string.IsNullOrEmpty(result.Id)) throw new TradeException("the trade site gave no search id for it");
                Log.Info($"Live search: sellers {SellersLabel(had)} -> {SellersLabel(sellers)}, search {searchId} -> {result.Id}");
                id = result.Id;
            }
        }
        return AddSearch(league, id, name);
    }

    LiveRun AddSearch(string league, string id, string name)
    {
        if (_runs.FirstOrDefault(r => r.Spec.SearchId == id && r.Spec.League == league) is { } had) return had;
        var run = new LiveRun { Spec = new LiveSearchSpec { Name = name.Length > 0 ? name : $"Search {_runs.Count + 1}", League = league, SearchId = id } };
        _runs.Add(run);
        Save();
        Start(run);
        return run;
    }

    public void Remove(LiveRun run)
    {
        Stop(run);
        _runs.Remove(run);
        Save();
        Changed?.Invoke(run);
    }

    public void Start(LiveRun run)
    {
        if (run.Cts != null) return;
        run.Spec.On = true;
        Save();
        run.Cts = new CancellationTokenSource();
        _ = RunAsync(run, run.Cts.Token);
    }

    public void Stop(LiveRun run)
    {
        run.Spec.On = false;
        Save();
        run.Cts?.Cancel();
        run.Cts = null;
        Set(run, "stopped");
    }

    /// <summary>The search's Auto travel switch (saved with the search).</summary>
    public void SetAutoTravel(LiveRun run, bool on)
    {
        if (run.Spec.AutoTravel == on) return;
        run.Spec.AutoTravel = on;
        run.AutoPaused = null; // auto-pause-after-refusal: switching Auto travel ends a pause
        Save();
        Log.Info($"Live search {run.Spec.Name}: auto travel {(on ? "on" : "off")}");
        Changed?.Invoke(run);
    }

    /// <summary>Searches waiting to try again try at once (the browser finished loading a page, as it does after a sign-in).</summary>
    public void Wake() => Interlocked.Exchange(ref _wake, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    /// <summary>Waits, or less when woken; false once the search is stopped.</summary>
    async Task<bool> WaitAsync(TimeSpan wait, CancellationToken ct)
    {
        await Task.WhenAny(Task.Delay(wait, ct), _wake.Task);
        return !ct.IsCancellationRequested;
    }

    public void StartSaved()
    {
        foreach (var r in _runs.Where(r => r.Spec.On)) Start(r);
    }

    void Set(LiveRun run, string status)
    {
        if (run.Status != status) Log.Info($"Live search {run.Spec.Name}: {status}");
        run.Status = status;
        Changed?.Invoke(run);
    }

    /// <summary>
    /// A live search's error to the error log (Log.Error "live search") besides its status line.
    /// CLAUDE-CHOICE(live-error-once): a search that keeps failing the same way (a refused session every 30 s while he is signed out) is logged once,
    /// not at every retry; a new kind of failure, or the same one after the search was live again, is logged again.
    /// </summary>
    void Fail(LiveRun run, string what, Exception? ex)
    {
        if (run.LastError == what) return;
        run.LastError = what;
        Log.Error("live search", $"{run.Spec.Name}: {what}", ex, new { search = run.Spec.Name, league = run.Spec.League, searchId = run.Spec.SearchId });
    }

    async Task RunAsync(LiveRun run, CancellationToken ct)
    {
        // CLAUDE-CHOICE(live-retry): a dropped connection tries again after 5 s, doubling to 2 minutes; a refused sign-in after 30 s,
        // doubling to 10 minutes (12-12: the site's developer pages say too many 401 answers get a program restricted); at once on Wake().
        var retry = TimeSpan.FromSeconds(5);
        var refusedWait = TimeSpan.FromSeconds(30);
        while (!ct.IsCancellationRequested)
        {
            string? session = null;
            try { session = Session is null ? null : await Session(); } catch { }
            if (string.IsNullOrEmpty(session))
            {
                Set(run, "waiting for you to sign in (Item search page)");
                if (!await WaitAsync(TimeSpan.FromSeconds(10), ct)) break;
                continue;
            }
            using var ws = new ClientWebSocket();
            ws.Options.CollectHttpResponseDetails = true; // the handshake's HTTP status, to tell a refused session from a dropped line
            ws.Options.SetRequestHeader("Origin", Site);
            ws.Options.SetRequestHeader("User-Agent", Http.UserAgent);
            ws.Options.SetRequestHeader("Cookie", session);
            var wait = retry;
            var address = $"{SocketSite}/api/trade2/live/poe2/{Uri.EscapeDataString(run.Spec.League)}/{run.Spec.SearchId}";
            try
            {
                Set(run, "connecting");
                if (_throughPage && PageSocket is { } page)
                {
                    await page(address, () =>
                    {
                        Set(run, "connected, waiting for the site");
                        (retry, refusedWait) = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));
                    }, text => OnFrameAsync(run, text, session, ct), ct);
                    throw new IOException("the connection closed");
                }
                await ws.ConnectAsync(new Uri(address), ct);
                Set(run, "connected, waiting for the site");
                (retry, refusedWait) = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));
                await ReceiveAsync(run, ws, session, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (!_throughPage && PageSocket is not null
                                       && (ex is LiveAuthException || ws.HttpStatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
            {
                Log.Info($"Live search {run.Spec.Name}: the site refused the app's own connection (HTTP {(int)ws.HttpStatusCode}) - opening live searches through " +
                         "the trade site's page from now on");
                _throughPage = true;
                continue;
            }
            catch (LivePageRefusedException ex)
            {
                wait = refusedWait;
                refusedWait = TimeSpan.FromSeconds(Math.Min(refusedWait.TotalSeconds * 2, 600));
                const string what = "the site refused the live search, from its own page too";
                Fail(run, what, ex);
                Set(run, $"{what}; trying again in {(wait.TotalSeconds < 60 ? $"{wait.TotalSeconds:0} s" : $"{wait.TotalMinutes:0} min")}");
            }
            catch (Exception ex) when (ex is LiveAuthException || ws.HttpStatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                wait = refusedWait;
                refusedWait = TimeSpan.FromSeconds(Math.Min(refusedWait.TotalSeconds * 2, 600));
                var how = ex is LiveAuthException ? "refused your session" : $"refused the connection (HTTP {(int)ws.HttpStatusCode})";
                if (run.LastError != $"the site {how}") Log.Info($"Live search {run.Spec.Name}: {RefusalNote(ws, session)}");
                Fail(run, $"the site {how}", ex is LiveAuthException ? null : ex);
                Set(run, $"the site {how} - sign in again on the Item search page; trying again in {(wait.TotalSeconds < 60 ? $"{wait.TotalSeconds:0} s" : $"{wait.TotalMinutes:0} min")}");
            }
            catch (Exception ex)
            {
                wait = retry;
                retry = TimeSpan.FromSeconds(Math.Min(retry.TotalSeconds * 2, 120));
                Fail(run, $"dropped: {ex.Message}", ex);
                Set(run, $"dropped ({ex.Message}) - again in {wait.TotalSeconds:0} s");
            }
            if (!await WaitAsync(wait, ct)) break;
        }
    }

    /// <summary>What a refusal was an answer to, for the log: the sign-in cookies' names sent (never their values) and the site's reason headers.</summary>
    static string RefusalNote(ClientWebSocket ws, string session)
    {
        var sent = string.Join(", ", session.Split(';').Select(c => c.Split('=')[0].Trim()));
        var said = new[] { "www-authenticate", "cf-mitigated", "x-rate-limit-ip-state", "x-rate-limit-account-state", "retry-after", "content-type" }
            .Select(h => ws.HttpResponseHeaders?.TryGetValue(h, out var v) == true ? $"{h}: {string.Join(", ", v)}" : null).Where(h => h is not null);
        return $"refused with the cookies sent: {sent}; the site's answer: {string.Join("; ", said)}";
    }

    async Task ReceiveAsync(LiveRun run, ClientWebSocket ws, string session, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close)
                throw new IOException($"closed by the site: {ws.CloseStatus} {ws.CloseStatusDescription}".Trim());
            message.Write(buffer, 0, r.Count);
            if (!r.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.ToArray());
            message.SetLength(0);
            await OnFrameAsync(run, text, session, ct);
        }
        throw new IOException("the connection closed");
    }

    async Task OnFrameAsync(LiveRun run, string text, string session, CancellationToken ct)
    {
        // The site's live messages are logged (shortened) until his first pings show their form: HYPOTHESIS until then (12-06).
        Log.Info($"Live search {run.Spec.Name}: the site sent {(text.Length > 200 ? text[..200] + " ..." : text)}");
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.TryGetProperty("auth", out var auth))
        {
            if (auth.ValueKind == JsonValueKind.False) throw new LiveAuthException();
            run.LastError = null;
            Set(run, "live");
            return;
        }
        List<Listing> listings = [];
        var heard = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        var fetchClock = new FetchClock();
        if (root.TryGetProperty("result", out var token) && token.ValueKind == JsonValueKind.String)
            listings = await FetchSignedAsync($"{Site}/api/trade2/fetch/{token.GetString()}", session, ct, fetchClock);
        else if (root.TryGetProperty("new", out var ids) && ids.ValueKind == JsonValueKind.Array)
            foreach (var chunk in ids.EnumerateArray().Select(i => i.GetString() ?? "").Where(i => i.Length > 0).Chunk(10))
                listings.AddRange(await FetchSignedAsync($"{Site}/api/trade2/fetch/{string.Join(",", chunk)}?query={run.Spec.SearchId}", session, ct, fetchClock));
        if (listings.Count == 0) return;
        Log.Info($"Live search {run.Spec.Name}: {FindTimes(listings, heard, clock.ElapsedMilliseconds, fetchClock.WaitMs)}");

        run.Found += listings.Count;
        run.LastFound = DateTime.Now;
        Set(run, "live");
        await HandleFindsAsync(run, listings, session, ct);
    }

    /// <summary>
    /// Round 112 - Dillon 12-23 22:40: "Is there a delay on our live search feature? ... are we slow with this feature? Like, what's happening?" and
    /// 22:46: "I set up a live search inside of the item search, and this search we have, and it is delayed. I don't know if that's fixable, but the
    /// real live search is faster." The log line of a live message's finds: when the site's message came, how long the fetch after it took, and each
    /// find's listed time (the site's "indexed") with how long before the message that was - so a find that shows late says where the time went: the
    /// site telling the tool late, or the fetch. The site's own live page fetches each find after its message too (fetch/&lt;ids&gt;?query=, VERIFIED
    /// 12-23 from its cached code), so both make the same one request. No seller's name is written.
    /// </summary>
    /// <remarks>
    /// Round 113 - Dillon 12-23: "I'm still hearing the ding of a real live search before I'm seeing it show up in the app. So there's another delay
    /// there for sure." The message's time in milliseconds, and the fetch split into the request limiter's wait and the site's answer, to set beside
    /// the trade page's own times (the app's MainWindow.PageTimes.cs) and the card's (ShowLiveHit).
    /// </remarks>
    public static string FindTimes(IReadOnlyList<Listing> listings, DateTime heardUtc, long fetchMs, long waitMs)
    {
        string One(Listing l)
        {
            if (l.IndexedUtc is not { } at) return $"{l.Item.DisplayName} (no listed time)";
            var before = (heardUtc - at).TotalSeconds;
            return before >= 0 ? $"{l.Item.DisplayName} listed {at.ToLocalTime():HH:mm:ss} ({before:0} s before the message)"
                : $"{l.Item.DisplayName} listed {at.ToLocalTime():HH:mm:ss} ({-before:0} s after the message: the clocks differ)";
        }
        return $"{listings.Count} find{(listings.Count == 1 ? "" : "s")} - the site's message at {heardUtc.ToLocalTime():HH:mm:ss.fff}, fetched in {fetchMs} ms "
            + $"({waitMs} ms waiting for the request limiter, {Math.Max(0, fetchMs - waitMs)} ms for the site's answer); {string.Join("; ", listings.Select(One))}";
    }

    /// <summary>Round 113: a live message's fetches, timed - how long they waited for the request limiter before going out (FetchSignedAsync).</summary>
    sealed class FetchClock
    {
        public long WaitMs;
    }

    /// <summary>
    /// A frame's new listings, each shown (Found) with what the tool did for it: with the tab's Auto travel on, the first that can be acted on is - a
    /// buyout travelled to, or (with Settings' "Auto travel also whispers" on) an in person find whispered - and only the first.
    /// Dillon 12-07 (D-93, T24): "Yeah, I mean, just make it a whisper button. I don't think we need like a auto whisper sort of thing. Maybe Coop make
    /// it like a setting that auto teleport is also auto whispers. Otherwise, you have to directly whisper them. I put in the settings though, not next
    /// to it." - Settings.AutoWhisper, off to start.
    /// CLAUDE-CHOICE(auto-gap-shared): the automatic whisper keeps auto travel's own rules - the first find of a frame only, at most one automatic action
    /// every 15 s, the gap shared by travel and whisper (a whisper starts it, and a travel's gap holds a whisper back) | IMPLIES: a buyout pinging within
    /// 15 s of an automatic whisper is not travelled to by itself (its Travel button still works), and the other way round.
    /// </summary>
    async Task HandleFindsAsync(LiveRun run, IReadOnlyList<Listing> listings, string session, CancellationToken ct)
    {
        string? acted = null; // what the frame's automatic action was: "travel" or "whisper"
        foreach (var l in listings)
        {
            var steps = new List<string>(); // round 112: an automatic travel's requests and their times, for the log
            var autoWhisper = run.Spec.AutoTravel && e.Settings.AutoWhisper && LiveHit.CanWhisperTo(l);
            var again = l.Id.Length > 0 && run.AutoActed.Contains(l.Id);
            var travel = l.HideoutToken.Length == 0
                ? !autoWhisper ? InPersonText(l)
                  : run.AutoPaused is { } paused ? $"not whispered by itself: automatic actions are paused on this tab - {paused} - press Whisper"
                  : again ? "not whispered by itself: the tool already whispered this listing once - press Whisper"
                  : acted is not null ? $"not whispered by itself: {GapNote()} - press Whisper"
                  : await WhisperAsync(run, l, session, auto: true, ct)
                : !run.Spec.AutoTravel ? "auto travel is off - press Travel to hideout"
                : run.AutoPaused is { } pausedTravel ? $"not travelled: automatic actions are paused on this tab - {pausedTravel} - press Travel to hideout"
                : again ? "not travelled: the tool already travelled to this listing by itself - press Travel to hideout"
                : acted == "travel" ? "not travelled: already travelling to another"
                : acted is not null ? $"not travelled: {GapNote()}"
                : await TravelAsync(run, l, session, manual: false, ct, steps);
            if (steps.Count > 0) Log.Info($"Live search {run.Spec.Name}: automatic travel for {l.Item.DisplayName} - {travel} [{string.Join(", ", steps)}]");
            if (travel.StartsWith("travelling", StringComparison.Ordinal)) acted = "travel";
            else if (travel.StartsWith("whispered", StringComparison.Ordinal)) acted = "whisper";
            Found?.Invoke(new LiveHit(run, l, DateTime.Now, travel));
        }
    }

    /// <summary>
    /// Claude's command-line check only (travel-check): a stand-in for the whisper endpoint, so the automatic travel and whisper are checked with no
    /// request sent; null in the app, where it is never set.
    /// </summary>
    public Func<string, Task<(int Status, string Text)>>? WhisperEndpointStandIn { get; init; }

    /// <summary>
    /// Claude's command-line check only (travel-check, round 49): a stand-in for a price check listing's signed fetch (ListingActionAsync), given the
    /// fetch's address; null in the app, where it is never set.
    /// </summary>
    public Func<string, Task<List<Listing>>>? FetchStandIn { get; init; }

    /// <summary>
    /// Claude's command-line check only: a frame's new listings handled as a live search's are (HandleFindsAsync), answered by the stand-in. Refuses
    /// to run without one, so it can never send a request.
    /// </summary>
    public Task CheckFindsAsync(LiveRun run, IReadOnlyList<Listing> listings) =>
        WhisperEndpointStandIn is null ? throw new InvalidOperationException("CheckFindsAsync needs WhisperEndpointStandIn (a check, no request)")
            : HandleFindsAsync(run, listings, "stand-in-session", CancellationToken.None);

    /// <summary>
    /// His Travel click on a ping's card (Dillon 12-06 01:15: "It'd be great on this little side menu if there was a way to teleport to them" / "very
    /// clickable and ways for us to teleport to them"): the listing's hideout token, signed in with the browser's session as the automatic travel is. The
    /// ping's Travel text says what happened (HitChanged), and is returned. Works whether its search runs or not.
    /// CLAUDE-CHOICE(manual-travel-no-gap): his click is not held back by the 15 s gap that keeps automatic travel from moving him twice.
    /// </summary>
    public async Task<string> TravelNowAsync(LiveHit hit)
    {
        if (!hit.CanTravel || hit.Sending) return hit.Travel;
        hit.Sending = true;
        SetTravel(hit, "sending Travel to Hideout ...");
        // Round 112: the find's age at his press and each request's time, on the log line below (FindTimes says when the find came).
        var age = (DateTime.Now - hit.At).TotalSeconds;
        var steps = new List<string>();
        var clock = Stopwatch.StartNew();
        string text;
        try
        {
            string? session = null;
            try { session = Session is null ? null : await Session(); } catch { }
            if (string.IsNullOrEmpty(session))
            {
                text = "not travelled: no session - sign in on the Item search page";
                Log.Error("live search", $"{hit.Run.Spec.Name}: {text}", null, TravelContext(hit.Run, hit.Listing, manual: true));
            }
            else
            {
                using var cts = new CancellationTokenSource(ManualTravelWait);
                try { text = await PressTravelAsync(hit, session, steps, cts.Token); }
                catch (OperationCanceledException ex)
                {
                    text = $"travel: no answer in {ManualTravelWait.TotalSeconds:0} s - look in the game before pressing again";
                    Log.Error("live search", $"{hit.Run.Spec.Name}: {text}", ex, TravelContext(hit.Run, hit.Listing, manual: true));
                }
                catch (Exception ex)
                {
                    // Round 106: the fetch before the travel (PressTravelAsync) failed - the travel itself catches its own failures (TravelAsync).
                    text = $"travel failed: the listing was not fetched again ({ex.Message})";
                    Log.Error("live search", $"{hit.Run.Spec.Name}: {text}", ex, TravelContext(hit.Run, hit.Listing, manual: true));
                }
            }
        }
        finally { hit.Sending = false; }
        if (text.StartsWith("travelling", StringComparison.Ordinal)) EndPauses(hit.Run);
        SetTravel(hit, $"{text} (your click, {DateTime.Now:HH:mm:ss})");
        Log.Info($"Live search {hit.Run.Spec.Name}: Travel pressed for {hit.Listing.Item.DisplayName} - {text} [the find was {age:0} s old; "
            + $"{(steps.Count > 0 ? string.Join(", ", steps) + "; " : "")}{clock.ElapsedMilliseconds} ms in all]");
        return text;
    }

    /// <summary>
    /// Round 106 - Dillon 12-22 (a picture of his live search's finds, their Travel to hideout refused): "These items are available and I'm buying them,
    /// but the travel to hideout button's not working anymore." His press on a find's Travel fetches that listing again, signed in as he is now (the
    /// tab's search id in ?query=), and travels with the hideout token that fetch gives - as the price check's and the Buy page's buttons do
    /// (ListingActionAsync), whose travels went through on 12-21 and 12-22 while every press on a live find since 12-20 13:22 was refused. The find's
    /// own token came from the fetch made when it pinged, with the sign-in read when the tab connected (27 minutes to 6 hours before, for his 12-22
    /// presses), and a hideout token is said to last about 5 minutes after its fetch (woke-poe-trade's pull request 674) - HYPOTHESIS for why his
    /// presses 8 and 52 minutes after their finds were refused "Invalid query", and for the "Item no longer available" 10 s after a find: the site's
    /// words do not say which, and no press can be tried in a check.
    /// CLAUDE-CHOICE(live-travel-fetch-again): one signed fetch through the request guard before every press's travel | IMPLIES: a press is one request
    /// more; a find sold since says "gone" and sends no travel; a find with no listing id or no search id travels with its own token, as before.
    /// Automatic travel still uses the token of the find's own fetch, seconds old.
    /// </summary>
    async Task<string> PressTravelAsync(LiveHit hit, string session, List<string> steps, CancellationToken ct)
    {
        var search = hit.Run.Spec.SearchId;
        if (hit.Listing.Id.Length == 0 || search.Length == 0) return await TravelAsync(hit.Run, hit.Listing, session, manual: true, ct, steps);
        var clock = Stopwatch.StartNew();
        var fresh = await FetchAgainAsync(hit.Listing.Id, search, session, ct);
        steps.Add($"fetch again {clock.ElapsedMilliseconds} ms{(fresh is null ? " (gone)" : "")}");
        if (fresh is null) return "gone: the trade site no longer has this listing (sold or taken down)";
        if (fresh.HideoutToken.Length == 0) return "no Travel to Hideout on this listing now: fetched again, the site gave none (in person now, or it did not take your sign-in)";
        return await TravelAsync(hit.Run, fresh, session, manual: true, ct, steps);
    }

    /// <summary>
    /// One listing fetched again, signed in (round 49's fetch, round 106's press): its Travel to Hideout and Direct Whisper tokens as they are now; null
    /// when the site no longer has it.
    /// </summary>
    async Task<Listing?> FetchAgainAsync(string listingId, string searchId, string session, CancellationToken ct)
    {
        var url = $"{Site}/api/trade2/fetch/{Uri.EscapeDataString(listingId)}?query={Uri.EscapeDataString(searchId)}";
        return (await FetchSignedAsync(url, session, ct)).FirstOrDefault(l => l.Id == listingId);
    }

    /// <summary>
    /// Round 49 - Dillon 12-15 (his price check's listings): "can we put buttons on the listings here for travel to hideout and direct whisper?" His
    /// click on a price check listing's button: that one listing fetched again signed in as him - the price search is anonymous, and the site gives a
    /// listing's Travel to Hideout and Direct Whisper tokens only to a signed-in fetch (Listing.HideoutToken, WhisperToken) - then the site's Travel to
    /// Hideout (travel) or Direct Whisper, sent as a live search find's buttons send them (TravelAsync, WhisperAsync: the in demand yes, the request
    /// guard's whisper policy, the 15 s gap his click starts). Returns the line the listing shows, and the listing's whisper text when the app should
    /// put it on the clipboard (an in person seller with no Direct Whisper - offline - or a Direct Whisper that did not go: the live search's Copy
    /// whisper, done for him).
    /// CLAUDE-CHOICE(listing-act-signed-fetch): one signed fetch per click through the request guard's fetch policy, then one request to the whisper
    /// endpoint (more for an in demand travel: TravelAsync's yeses, round 112) | IMPLIES: a listing sold since the price check says "gone" and sends no travel.
    /// CLAUDE-CHOICE(listing-act-wrong-kind): Travel on an in person listing, or Whisper on an instant buyout one, sends nothing more and says which
    /// button the listing has | IMPLIES: the app never guesses which he meant.
    /// </summary>
    public async Task<(string Text, string? CopyWhisper)> ListingActionAsync(string searchId, Listing listing, bool travel)
    {
        var verb = travel ? "travelled" : "whispered";
        if (searchId.Length == 0 || listing.Id.Length == 0) return ($"not {verb}: this price has no trade search to fetch the listing from", null);
        string? session = null;
        try { session = Session is null ? null : await Session(); } catch { }
        if (string.IsNullOrEmpty(session))
        {
            Log.Info($"Price check listing {listing.Item.DisplayName}: {(travel ? "Travel" : "Whisper")} pressed - no session");
            return ($"not {verb}: no session - sign in on the Item search page", null);
        }
        using var cts = new CancellationTokenSource(ManualTravelWait);
        string text;
        string? copy = null;
        try
        {
            var url = $"{Site}/api/trade2/fetch/{Uri.EscapeDataString(listing.Id)}?query={Uri.EscapeDataString(searchId)}";
            var signed = (await FetchSignedAsync(url, session, cts.Token)).FirstOrDefault(l => l.Id == listing.Id);
            if (signed is null) text = "gone: the trade site no longer has this listing (sold or taken down)";
            else if (travel)
                text = signed.HideoutToken.Length > 0 ? await TravelAsync(null, signed, session, manual: true, cts.Token)
                    : "no Travel to Hideout on this listing: it is in person - press Whisper";
            else if (signed.HideoutToken.Length > 0) text = "no whisper on this listing: it is an instant buyout - press Travel to hideout";
            else if (LiveHit.CanWhisperTo(signed))
            {
                text = await WhisperAsync(null, signed, session, auto: false, cts.Token);
                if (!text.StartsWith("whispered", StringComparison.Ordinal) && signed.Whisper.Length > 0)
                    (text, copy) = (text + " - whisper copied instead: paste it in the game's chat", signed.Whisper);
            }
            else if (signed.Whisper.Length > 0)
                (text, copy) = ("whisper copied - the seller is offline (no Direct Whisper): paste it in the game's chat", signed.Whisper);
            else text = "no whisper on this listing";
        }
        catch (OperationCanceledException ex)
        {
            text = $"no answer in {ManualTravelWait.TotalSeconds:0} s - look in the game before pressing again";
            Log.Error("live search", $"price check: {text}", ex, TravelContext(null, listing, manual: true));
        }
        catch (Exception ex) when (ex is TradeException or HttpRequestException)
        {
            text = $"not {verb}: the listing was not fetched ({ex.Message})";
            Log.Error("live search", $"price check: {text}", ex, TravelContext(null, listing, manual: true));
        }
        if (text.StartsWith("travelling", StringComparison.Ordinal) || text.StartsWith("whispered", StringComparison.Ordinal)) EndPauses(null);
        Log.Info($"Price check listing {listing.Item.DisplayName}: {(travel ? "Travel" : "Whisper")} pressed - {text}");
        return (text, copy);
    }

    /// <summary>
    /// The line a new in person find starts with (no Travel to Hideout on it) when the tool does not whisper it by itself: its Whisper button, or its
    /// Copy whisper button, or neither.
    /// </summary>
    public static string InPersonText(Listing l) =>
        LiveHit.CanWhisperTo(l) ? "in person - press Whisper to send the seller your whisper"
        : l.WhisperToken.Length > 0 && l.Whisper.Length > 0 ? "in person - the seller is offline (no Direct Whisper): Copy whisper puts it on the clipboard"
        : l.Whisper.Length > 0 ? "in person - no Direct Whisper on this listing: Copy whisper puts it on the clipboard"
        : "no Travel to Hideout on this listing";

    /// <summary>
    /// His Whisper click on an in person find's card - Dillon 12-07 01:37 UTC: "But does it also support like direct whispers? Because it should support
    /// direct whispers." The trade site's Direct Whisper, as its button sends it: the listing's whisper token to the same whisper endpoint Travel uses,
    /// signed in as him (VERIFIED 12-07 by the research in one open-source tool's code, poe2-oracle's crates/trade-client/src/whisper.rs, which names
    /// PoE Overlay II's main.js as its source: {"token": whisper_token} to POST /api/trade2/whisper; HYPOTHESIS until his first press). The site then
    /// sends the listing's whisper ("@Seller Hi, I would like to buy ...") to the seller from his character - he must be signed in on the site and in
    /// the game. The find's line says what happened (HitChanged), and is returned. Works whether its search runs or not.
    /// CLAUDE-CHOICE(whisper-no-gap): a whisper neither waits for nor starts the 15 s travel gap (it does not move him) | IMPLIES: a Whisper right after a
    /// travel goes at once; the request guard's whisper limit (one limit for Travel and Whisper, the same endpoint) still spaces them.
    /// CLAUDE-CHOICE(whisper-no-continue): no second request with "continue" - the source sends "continue" only for a travel the site called in demand |
    /// IMPLIES: a whisper is one request; a "success": false answer is shown as not sent, not asked again.
    /// CLAUDE-CHOICE(whisper-timeout-as-travel): his Whisper gives up after the same 30 s as his Travel click (ManualTravelWait) | IMPLIES: the request
    /// may still have gone, so the line says to look in the game's chat before pressing again.
    /// </summary>
    public async Task<string> WhisperNowAsync(LiveHit hit)
    {
        if (!hit.CanWhisper || hit.Sending) return hit.Travel;
        hit.Sending = true;
        SetTravel(hit, "sending Direct Whisper ...");
        string text;
        try
        {
            string? session = null;
            try { session = Session is null ? null : await Session(); } catch { }
            if (string.IsNullOrEmpty(session))
            {
                text = "not whispered: no session - sign in on the Item search page";
                Log.Error("live search", $"{hit.Run.Spec.Name}: {text}", null, TravelContext(hit.Run, hit.Listing, manual: true));
            }
            else
            {
                using var cts = new CancellationTokenSource(ManualTravelWait);
                try { text = await WhisperAsync(hit.Run, hit.Listing, session, auto: false, cts.Token); }
                catch (OperationCanceledException ex)
                {
                    text = $"whisper: no answer in {ManualTravelWait.TotalSeconds:0} s - look in the game's chat before pressing again";
                    Log.Error("live search", $"{hit.Run.Spec.Name}: {text}", ex, TravelContext(hit.Run, hit.Listing, manual: true));
                }
            }
        }
        finally { hit.Sending = false; }
        if (text.StartsWith("whispered", StringComparison.Ordinal)) EndPauses(hit.Run);
        SetTravel(hit, $"{text} (your click, {DateTime.Now:HH:mm:ss})");
        Log.Info($"Live search {hit.Run.Spec.Name}: Whisper pressed for {hit.Listing.Item.DisplayName} - {text}");
        return text;
    }

    /// <summary>
    /// One Direct Whisper: the listing's whisper token to the whisper endpoint (the same request and guard policy as Travel), its answer read. auto: the
    /// tool's own (Settings' "Auto travel also whispers") - it keeps the shared 15 s gap (auto-gap-shared) and is never tried again by itself; his
    /// click does not touch the gap (whisper-no-gap).
    /// </summary>
    async Task<string> WhisperAsync(LiveRun? run, Listing l, string session, bool auto, CancellationToken ct)
    {
        DateTime? stamp = null;
        if (auto && (stamp = StartGap(manual: false, "whisper")) is null) return $"not whispered by itself: {GapNote()} - press Whisper";
        if (auto && l.Id.Length > 0) run?.AutoActed.Add(l.Id);
        var whispered = false;
        var by = auto ? " (by itself: Auto travel also whispers)" : "";
        try
        {
            var (status, text) = await SendWhisperEndpointAsync(JsonSerializer.Serialize(new { token = l.WhisperToken }), session, ct);
            var (answer, why) = ReadWhisper(status, text);
            if (auto && run is not null && answer != WhisperAnswer.Whispered && PauseReason(status, text) is { } pause) Pause(run, pause);
            if (answer == WhisperAnswer.Whispered)
            {
                whispered = true;
                return "whispered: the site sent your whisper to the seller" + by;
            }
            var refused = answer == WhisperAnswer.Refused ? $"whisper refused: {why}" : $"not whispered: {why}";
            Log.Error("live search", $"{RunName(run)}: {refused}{by}", null, TravelContext(run, l, manual: !auto));
            return refused + by;
        }
        // As TravelAsync: an HTTP timeout (a TaskCanceledException) is a failed whisper; only the 30 s wait or his stop (ct) passes through.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Error("live search", $"{RunName(run)}: whisper failed{by}", ex, TravelContext(run, l, manual: !auto));
            return "whisper failed: " + (ex is OperationCanceledException ? "the trade site did not answer in time" : ex.Message) + by;
        }
        finally
        {
            if (stamp is { } started) EndGap(started, whispered, "whisper");
        }
    }

    /// <summary>
    /// His Copy whisper click (an in person find with no Direct Whisper, or a Whisper that did not go): the app put the listing's whisper text on the
    /// clipboard, or could not (error: the clipboard was busy); the find's line says which (HitChanged). Nothing is sent anywhere.
    /// </summary>
    public void NoteWhisperCopy(LiveHit hit, string? error = null)
    {
        if (!hit.CanCopyWhisper && !hit.WhisperTrouble) return;
        SetTravel(hit, error is null ? $"whisper copied - paste it in the game's chat (your click, {DateTime.Now:HH:mm:ss})"
            : $"whisper not copied: {error} - press Copy whisper again");
        Log.Info($"Live search {hit.Run.Spec.Name}: Copy whisper pressed for {hit.Listing.Item.DisplayName}{(error is null ? "" : " - not copied: " + error)}");
    }

    // ---------- Make offer (D-95) ----------
    // Dillon 12-07 ~05:2x UTC (D-95): "I would love to have like a make offer button though for shops, like for ones that are travel to Hideout to try
    // and buy it, but you just put in the number that you want for it." / "it would say something along the lines of, I want to buy this. Would you take
    // blank? And blank, where blank is how much you're offering."
    // VERIFIED 12-07 by the research (poe2-oracle's crates/trade-client/src/whisper.rs 148-155 and 171-182: the whisper endpoint's body is the token,
    // and "continue" for a travel, nothing else; its test at 247 and its fixture fetch-signed-in.json 5-23: an instant buyout listing carries a
    // hideout_token and no whisper_token or whisper text): the site cannot send an offer, so the offer is always copied for the game's chat, never sent.

    /// <summary>
    /// The offer box's currencies - D-96: "the offer will always be like either exalts, divines, chaos, or alchemy"; alchemy only while Settings'
    /// "Alchemy in offers" is on.
    /// </summary>
    public static IReadOnlyList<string> OfferCurrencies(bool alchemy) => alchemy ? ["exalted", "divine", "chaos", "alchemy"] : ["exalted", "divine", "chaos"];

    /// <summary>The offer's starting currency: the listing's own price currency when it is one of those shown, else exalted (D-96, the lead's brief).</summary>
    public static string OfferDefaultCurrency(Listing l, bool alchemy)
    {
        var own = l.Price?.Currency switch { "alch" or "alchemy" => "alchemy", { } c => c, null => "" };
        return OfferCurrencies(alchemy).Contains(own) ? own : "exalted";
    }

    /// <summary>
    /// An offer's amount as he typed it: a number above 0; false otherwise, and Send stays off. The re-check's M5: a comma followed by exactly three
    /// digits, with no other decimal mark, is a thousands mark ("1,000" = 1000, "12,500,000"); otherwise one comma is the decimal mark ("2,5" = 2.5).
    /// CLAUDE-CHOICE(offer-amount-marks): a number with both a comma and a point ("1,000.5"), or a comma group that is not three digits after a first
    /// group of 1-3 (not starting with 0: "0,004" is 0.004), is a decimal comma when there is one comma, else not a number; an amount that shows as 0 at
    /// three decimals is not above 0 | IMPLIES: "1,000.5" keeps Send off; he types "1000.5".
    /// </summary>
    public static bool TryOfferAmount(string? text, out double amount)
    {
        amount = 0;
        var t = (text ?? "").Trim();
        if (t.Contains(','))
        {
            if (t.Contains('.')) return false;
            if (ThousandsMarks().IsMatch(t)) t = t.Replace(",", "");
            else if (t.Count(c => c == ',') == 1) t = t.Replace(',', '.');
            else return false;
        }
        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out amount)
               && double.IsFinite(amount) && Math.Round(amount, 3) > 0;
    }

    [GeneratedRegex(@"^[1-9][0-9]{0,2}(,[0-9]{3})+$")] private static partial Regex ThousandsMarks();

    /// <summary>An amount as the offer writes it: up to three decimals, trailing zeros dropped (0.004 stays 0.004).</summary>
    public static string OfferAmountText(double amount) => amount.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The re-check's M3: a listing with no character name gives an offer with no "@name" - pasted alone it would go to the open chat.</summary>
    public const string OfferNoCharacter = "no character name in this listing: paste the offer after @ and the seller's name";

    /// <summary>
    /// The offer's text, for the game's chat. CLAUDE-CHOICE(offer-wording): "@{seller's last character} Hi, I want to buy your {item} (stash tab "{tab}",
    /// position left {x+1}, top {y+1}). Would you take {amount} {currency}?" - his "I want to buy this" with "this" named from the listing's own fields,
    /// and his "Would you take blank?" as written; the position counted from 1 as the site's own whispers write it (x 3, y 3 = "left 4, top 4" in the
    /// research's fixture) | IMPLIES: with no character name known the text starts "Hi," and he whispers the seller's character himself.
    /// </summary>
    public static string OfferText(Listing l, double amount, string currency)
    {
        var to = l.SellerCharacter.Length > 0 ? $"@{l.SellerCharacter} " : "";
        var where = l.StashName.Length > 0 ? $" (stash tab \"{l.StashName}\", position left {l.X + 1}, top {l.Y + 1})" : "";
        var number = OfferAmountText(amount);
        var item = (l.Item.Name.Length > 0 ? l.Item.Name + " " : "") + l.Item.TypeLine; // as the site's whispers name it: "Storm Hide Swiftstalker Coat"
        return $"{to}Hi, I want to buy your {item}{where}. Would you take {number} {currency}?";
    }

    /// <summary>
    /// His Make offer was copied (error null) or not (the clipboard was busy): the find's offer line says so - never "sent" (the site cannot send it) -
    /// and, for a seller marked offline, that the offer may not reach them.
    /// </summary>
    public void NoteOffer(LiveHit hit, string? error = null)
    {
        if (!hit.CanTravel) return;
        hit.Offer = error is not null ? $"offer not copied: {error} - press Copy offer again"
            : $"offer copied - paste it in the game's chat ({DateTime.Now:HH:mm:ss})" +
              (hit.Listing.SellerOnline ? "" : " - the seller is offline: the offer may not reach them") +
              (hit.Listing.SellerCharacter.Length > 0 ? "" : " - " + OfferNoCharacter);
        HitChanged?.Invoke(hit);
        Log.Info($"Live search {hit.Run.Spec.Name}: Make offer for {hit.Listing.Item.DisplayName} - {hit.Offer}");
    }

    void SetTravel(LiveHit hit, string text)
    {
        hit.Travel = text;
        HitChanged?.Invoke(hit);
    }

    async Task<List<Listing>> FetchSignedAsync(string url, string session, CancellationToken ct, FetchClock? clock = null)
    {
        if (FetchStandIn is { } fetchStandIn) return await fetchStandIn(url); // the command line's check only: no request
        // Round 113: the request is made the moment the request guard lets it go (RequestGuard.SendAsync calls makeRequest after its waits), so the
        // time to that moment is the limiter's wait.
        var asked = Stopwatch.StartNew();
        using var resp = await e.Guard.SendAsync(Policies.Fetch, () =>
        {
            if (clock is not null) Interlocked.Add(ref clock.WaitMs, asked.ElapsedMilliseconds);
            return Signed(HttpMethod.Get, url, session);
        }, ct, SignedClient);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new TradeException($"live fetch: HTTP {(int)resp.StatusCode}");
        RawDump.Save("live-fetch", text); // only when POE2PT_RAW_DUMP names a folder
        using var doc = JsonDocument.Parse(text);
        var all = new List<Listing>();
        if (doc.RootElement.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Array)
            foreach (var r in result.EnumerateArray())
                if (r.ValueKind == JsonValueKind.Object && Listing.Parse(r) is { } listing) all.Add(listing);
        return all;
    }

    static object TravelContext(LiveRun? run, Listing l, bool manual) =>
        new { search = RunName(run), league = run?.Spec.League ?? "", listing = l.Id, seller = l.Account, item = l.Item.DisplayName, manual };

    /// <summary>The tab's name in the log, or "price check" for a price check listing's button (no tab, round 49).</summary>
    static string RunName(LiveRun? run) => run?.Spec.Name ?? "price check";

    /// <summary>
    /// The trade site's Travel to Hideout, as its button sends it: the listing's hideout token to its whisper endpoint, signed in as him. Automatic
    /// travel keeps the 15 s gap; his click (manual) does not wait for it.
    /// CLAUDE-CHOICE(manual-travel-starts-gap): his click also starts the 15 s gap, so a ping right after it does not move him away from the hideout he chose.
    /// </summary>
    async Task<string> TravelAsync(LiveRun? run, Listing l, string session, bool manual, CancellationToken ct, List<string>? steps = null)
    {
        if (StartGap(manual, "travel") is not { } stamp) return $"not travelled: {GapNote()}";
        if (!manual && l.Id.Length > 0) run?.AutoActed.Add(l.Id);
        void NotTravelled() => EndGap(stamp, happened: false, "travel");
        void Travelled() => EndGap(stamp, happened: true, "travel");
        var travelled = false;
        try
        {
            var clock = Stopwatch.StartNew();
            var (answer, why, pause, cont) = await SendTravelAsync(TravelBody(l.HideoutToken, null), session, ct);
            steps?.Add($"travel {clock.ElapsedMilliseconds} ms ({AnswerWord(answer)})");
            if (answer == TravelAnswer.InDemand)
            {
                // Dillon 12-06 09:01: "if like auto travel the hideout is on, then it needs to also say yes to this next dialog that occurs ... if we can
                // ignore it, we should ignore it and just travel straight there." And 12-06 17:16: "That goes for both button clicks. So like if you get
                // the second response of like item in demand sort of thing, then it should do it again."
                // CLAUDE-CHOICE(in-demand-yes-on-click): his own Travel click says yes too, at once | IMPLIES: the tool never stops to ask "in demand".
                // Round 112 - Dillon 12-23 22:40: "very frequently now I'm getting just travel refused, resource not found item, and it's just gone from the
                // trade site". The yes is sent as the site's own button sends it (VERIFIED 12-23 from the trade site's code, its newest bundle in the app
                // browser's cache): the in-demand answer is {"success": false, "continue": <a value>}, and "In demand. Teleport anyway?" sends the SAME
                // listing's hideout token with "continue": that value - "continue" only when the value is there. Before round 112 the tool sent
                // "continue": true (what the 12-06 research found in other tools), since round 106 with a token fetched again: 0 of 10 in-demand yeses in
                // his log went through, answered "Page reload is required". This CHANGES round 106's in-demand-fetch-again (removed: no fetch before
                // the yes). That the yes now goes through is HYPOTHESIS until his next in-demand press - no check can press for real.
                // CLAUDE-CHOICE(in-demand-yes-again): answered "in demand" again, the tool says yes again with the site's newest value, as the site's
                // button would be pressed again, up to 3 yeses in all | IMPLIES: an in-demand press is at most 4 requests to the whisper endpoint (its
                // limit is 15 a minute); the 4th "in demand" answer is shown as refused. The "continue" value is never written to the log.
                Log.Info($"Live search {RunName(run)}: {l.Item.DisplayName} is in demand - saying yes and travelling anyway");
                var yeses = 0;
                while (answer == TravelAnswer.InDemand && yeses < InDemandYeses)
                {
                    yeses++;
                    clock.Restart();
                    (answer, why, pause, cont) = await SendTravelAsync(TravelBody(l.HideoutToken, cont), session, ct);
                    steps?.Add($"yes {yeses} {clock.ElapsedMilliseconds} ms ({AnswerWord(answer)})");
                    if (answer == TravelAnswer.InDemand && yeses < InDemandYeses)
                        Log.Info($"Live search {RunName(run)}: {l.Item.DisplayName} still in demand after yes {yeses} - saying yes again");
                }
                if (answer == TravelAnswer.Travelling)
                {
                    travelled = true;
                    return $"travelling to the seller's hideout (the item was in demand: the tool said yes{(yeses > 1 ? $" {yeses} times" : "")})";
                }
                if (answer == TravelAnswer.InDemand) why = $"the site still answered \"in demand\" after {yeses} yeses";
            }
            if (answer == TravelAnswer.Travelling)
            {
                travelled = true;
                return "travelling to the seller's hideout";
            }
            if (!manual && run is not null && pause is not null) Pause(run, pause);
            var refused = $"travel refused: {why}";
            Log.Error("live search", $"{RunName(run)}: {refused}", null, TravelContext(run, l, manual));
            return refused;
        }
        // An HTTP timeout is a TaskCanceledException too: only his stop (ct) passes through; a timeout is a failed travel, so the frame's other listings
        // are still shown.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Error("live search", $"{RunName(run)}: travel failed", ex, TravelContext(run, l, manual));
            return "travel failed: " + (ex is OperationCanceledException ? "the trade site did not answer in time" : ex.Message);
        }
        finally
        {
            if (travelled) Travelled();
            else NotTravelled();
        }
    }

    /// <summary>
    /// The 15 s gap's start for an action (a travel, or the automatic whisper): null when it is automatic and an action came under 15 s ago; his click
    /// (manual) always starts it.
    /// </summary>
    DateTime? StartGap(bool manual, string kind)
    {
        lock (_travelLock)
        {
            if (!manual && DateTime.UtcNow - _lastTravelUtc < TravelCooldown) return null;
            _travelsGoing++;
            _gapKind = kind;
            return _lastTravelUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// The line of a find the gap held back - the re-check's M4: "an automatic whisper went out N s ago (one automatic action every 15 s)", or a travel.
    /// </summary>
    string GapNote()
    {
        lock (_travelLock)
        {
            var ago = Math.Max(0, (DateTime.UtcNow - _lastTravelUtc).TotalSeconds);
            return $"{(_gapKind == "whisper" ? "an automatic whisper" : "a travel")} went out {ago:0} s ago (one automatic action every {TravelCooldown.TotalSeconds:0} s)";
        }
    }

    /// <summary>
    /// Why an answer to an automatic travel or whisper pauses the tab's automatic actions, or null. CLAUDE-CHOICE(auto-pause-after-refusal): the answers
    /// that will keep coming for every find - signed out (HTTP 401, the site's code 8, HTTP 403 with its code 6, as ReadWhisper reads them) and the game
    /// not running (the site's message holding "in-game", as the research's "Your account must be in-game") - pause the tab until one of his own Travel
    /// or Whisper presses goes through (every tab's pause ends then: both causes are his, not the tab's) or he switches the tab's Auto travel; any other
    /// refusal (sold, in demand, the rate limit) does not | IMPLIES: after a sign-out nothing on that tab acts by itself until he presses once; the tab
    /// says why (MainWindow.LiveSearch.cs, AutoTravelNote).
    /// </summary>
    public static string? PauseReason(int status, string text)
    {
        const string signedOut = "signed out of the trade site - sign in again on the Item search page";
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind != JsonValueKind.Null)
            {
                var code = err.ValueKind == JsonValueKind.Object ? J.Int(err, "code") : 0;
                var message = err.ValueKind == JsonValueKind.Object ? J.Str(err, "message") : err.ValueKind == JsonValueKind.String ? err.GetString() ?? "" : "";
                if (status == 401 || code == 8 || (status == 403 && code == 6)) return signedOut;
                if (message.Contains("in-game", StringComparison.OrdinalIgnoreCase) || message.Contains("in game", StringComparison.OrdinalIgnoreCase))
                    return $"the game is not running (the site: {message})";
            }
        }
        catch (JsonException) { }
        return status == 401 ? signedOut : null;
    }

    void Pause(LiveRun run, string why)
    {
        if (run.AutoPaused == why) return;
        run.AutoPaused = why;
        Log.Warn($"Live search {run.Spec.Name}: automatic travel and whispers paused - {why}; a Travel or Whisper of yours that goes through, or switching Auto travel, starts them again");
        Changed?.Invoke(run);
    }

    /// <summary>One of his own presses went through: every tab's pause ends, the pressed find's tab first (auto-pause-after-refusal).</summary>
    void EndPauses(LiveRun? pressed)
    {
        foreach (var run in (pressed is null ? _runs : _runs.Prepend(pressed)).Distinct().Where(r => r.AutoPaused is not null).ToList())
        {
            run.AutoPaused = null;
            Log.Info($"Live search {run.Spec.Name}: automatic travel and whispers on again (your press went through)");
            Changed?.Invoke(run);
        }
    }

    /// <summary>
    /// The gap's end: an action that did not happen gives the gap back, so the next listing is not held back - once no other action is going, the gap
    /// starts again from the last that happened.
    /// </summary>
    void EndGap(DateTime stamp, bool happened, string kind)
    {
        lock (_travelLock)
        {
            if (happened)
            {
                _travelsGoing--;
                if (stamp > _lastTravelledUtc)
                {
                    _lastTravelledUtc = stamp;
                    _doneKind = kind;
                }
            }
            else if (--_travelsGoing == 0 && _lastTravelUtc > _lastTravelledUtc)
            {
                _lastTravelUtc = _lastTravelledUtc;
                _gapKind = _doneKind;
            }
        }
    }

    /// <summary>
    /// One request to the whisper endpoint (the site's Travel to Hideout), through the request guard, signed in as him; its answer read, and for an
    /// in-demand answer the site's "continue" value (ContinueOf) the yes sends back.
    /// </summary>
    async Task<(TravelAnswer Answer, string Why, string? Pause, string? Continue)> SendTravelAsync(string body, string session, CancellationToken ct)
    {
        var (status, text) = await SendWhisperEndpointAsync(body, session, ct);
        var (answer, why) = ReadTravel(status, text);
        return (answer, why, answer == TravelAnswer.Refused ? PauseReason(status, text) : null, answer == TravelAnswer.InDemand ? ContinueOf(text) : null);
    }

    /// <summary>The yeses an in-demand travel gets at most (round 112, CLAUDE-CHOICE(in-demand-yes-again) in TravelAsync).</summary>
    public const int InDemandYeses = 3;

    /// <summary>
    /// Round 112: an in-demand answer's "continue" value as the site sent it (its JSON text, kept whole), or null when there is none - missing, null,
    /// false, "" or 0, which the site's button does not send back (its code sends continue only when the value is truthy, VERIFIED 12-23).
    /// </summary>
    public static string? ContinueOf(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("continue", out var c)) return null;
            return c.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.False or JsonValueKind.Undefined => null,
                JsonValueKind.String when c.GetString() is null or "" => null,
                JsonValueKind.Number when c.TryGetDouble(out var d) && d == 0 => null,
                _ => c.GetRawText(),
            };
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Round 112: the Travel to Hideout request's body, as the site's button sends it - {"token": the listing's hideout token}, and on the yes to "in
    /// demand" also "continue" with the value the site's answer gave (its JSON text as it came), only when there is one.
    /// </summary>
    public static string TravelBody(string token, string? cont) =>
        cont is null ? JsonSerializer.Serialize(new { token }) : $"{{\"token\":{JsonSerializer.Serialize(token)},\"continue\":{cont}}}";

    static string AnswerWord(TravelAnswer answer) => answer switch
    {
        TravelAnswer.Travelling => "travelling",
        TravelAnswer.InDemand => "in demand",
        _ => "refused",
    };

    /// <summary>
    /// One request to the whisper endpoint - Travel to Hideout's and Direct Whisper's alike - through the request guard's one whisper policy (the site
    /// limits the endpoint, not the button), signed in as him; its status and text.
    /// </summary>
    async Task<(int Status, string Text)> SendWhisperEndpointAsync(string body, string session, CancellationToken ct)
    {
        if (WhisperEndpointStandIn is { } standIn) return await standIn(body); // the command line's check only: no request
        using var resp = await e.Guard.SendAsync(Policies.Whisper,
            () => Signed(HttpMethod.Post, $"{Site}/api/trade2/whisper", session, new StringContent(body, Encoding.UTF8, "application/json")), ct, SignedClient);
        return ((int)resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
    }

    /// <summary>What the whisper endpoint's answers mean for a Direct Whisper.</summary>
    public enum WhisperAnswer { Whispered, NotSent, SignedOut, Refused }

    /// <summary>
    /// The whisper endpoint's answer to a Direct Whisper (the source, poe2-oracle's whisper.rs: only "success": true is done):
    /// {"success": true} - sent; any other 2xx - not sent ({"success": false}: the site did not act; any other shape: not understood, never "sent", so
    /// no false "✓ whispered" leaves him waiting on a seller who never got it - the fresh check's F1); a refusal read as signed out - HTTP 401, or the
    /// site's code 8 (Unauthorized), or HTTP 403 with its code 6 (Forbidden), as the source reads them; any other "error" - refused with the site's own
    /// words and code (the game not running: "Your account must be in-game", the rate limit, a listing gone).
    /// CLAUDE-CHOICE(whisper-success-false): {"success": false} is "not sent" ("in demand" is a travel's only) and is never asked again | IMPLIES: the
    /// line reads "not whispered: ..." and he can press Whisper again or Copy whisper.
    /// No answer for "the seller is offline" is known (the site gives no Direct Whisper to an offline seller - whisper-online-only): if the site
    /// refuses one, its own words are shown.
    /// </summary>
    public static (WhisperAnswer Answer, string Why) ReadWhisper(int status, string text)
    {
        const string signedOut = "signed out of the trade site - sign in again on the Item search page";
        var ok = status is >= 200 and < 300;
        var notUnderstood = $"the site's answer was not understood (HTTP {status} {(text.Length > 60 ? text[..60] : text)})";
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var err) && err.ValueKind != JsonValueKind.Null)
                {
                    var code = err.ValueKind == JsonValueKind.Object ? J.Int(err, "code") : 0;
                    if (status == 401 || code == 8 || (status == 403 && code == 6)) return (WhisperAnswer.SignedOut, signedOut);
                    return (WhisperAnswer.Refused, ReadTravel(status, text).Why);
                }
                if (ok && root.TryGetProperty("success", out var success))
                {
                    if (success.ValueKind == JsonValueKind.True) return (WhisperAnswer.Whispered, "");
                    if (success.ValueKind == JsonValueKind.False)
                        return (WhisperAnswer.NotSent, "the site answered \"success\": false - it did not send the whisper (the seller may have gone, or the listing ended)");
                }
            }
        }
        catch (JsonException) { }
        if (ok) return (WhisperAnswer.NotSent, notUnderstood);
        if (status == 401) return (WhisperAnswer.SignedOut, signedOut);
        return (WhisperAnswer.Refused, ReadTravel(status, text).Why);
    }

    /// <summary>What the whisper endpoint's answers mean (VERIFIED 12-06 by the research, from open-source tools' code and the site's own request).</summary>
    public enum TravelAnswer { Travelling, InDemand, Refused }

    /// <summary>
    /// The whisper endpoint's answer: {"success": true} - travelling; {"success": false} with HTTP 200 - the item is in demand (the site's button then
    /// reads "In demand. Teleport anyway?"); {"error": {"code": 1, "message": "Item no longer available"}} and the like - refused, sometimes with HTTP
    /// 200. Before 12-06 any HTTP 2xx was read as travelling, so an in-demand answer said "travelling" while he stayed where he was.
    /// CLAUDE-CHOICE(travel-2xx-no-success): a 2xx JSON object with neither "success" nor an "error" object is read as travelling, as before; a 2xx
    /// answer that is not a JSON object (empty, an HTML page after a redirect - signed out) is not | IMPLIES: an object of a new shape is not called a
    /// refusal, but a page is never called a travel.
    /// Only "success": true is travelling and only "success": false is in demand; any other value of it is an answer not understood.
    /// </summary>
    public static (TravelAnswer Answer, string Why) ReadTravel(int status, string text)
    {
        var shown = text.Length > 160 ? text[..160] : text;
        var ok = status is >= 200 and < 300;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                // Any "error" but null is a refusal: an object with its message and code, or a bare value as it came.
                if (root.TryGetProperty("error", out var err) && err.ValueKind != JsonValueKind.Null)
                    return (TravelAnswer.Refused, err.ValueKind == JsonValueKind.Object
                        ? $"HTTP {status}: {J.Str(err, "message")} (code {J.Int(err, "code")})" : $"HTTP {status}: {err.GetRawText()}");
                if (ok && root.TryGetProperty("success", out var success))
                    return success.ValueKind switch
                    {
                        JsonValueKind.True => (TravelAnswer.Travelling, ""),
                        JsonValueKind.False => (TravelAnswer.InDemand, "the site answered \"in demand\""),
                        _ => (TravelAnswer.Refused, $"the site's answer was not understood: HTTP {status} {shown}"),
                    };
                if (ok) return (TravelAnswer.Travelling, "");
            }
        }
        catch (JsonException) { }
        return (TravelAnswer.Refused, ok ? $"the site's answer was not understood: HTTP {status} {shown}" : $"HTTP {status} {shown}");
    }

    static HttpRequestMessage Signed(HttpMethod method, string url, string session, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Add("Cookie", session);
        request.Headers.Add("Origin", Site);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        request.Headers.Referrer = new Uri($"{Site}/trade2");
        return request;
    }
}
