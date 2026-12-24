using System.Net;
using System.Text.Json;

namespace PoE2PriceTool.Net;

/// <summary>The request policies the guard keeps apart. The first three are the trade site's own names for them.</summary>
public static class Policies
{
    public const string Search = "trade-search-request-limit";
    public const string Fetch = "trade-fetch-request-limit";
    public const string Exchange = "trade-exchange-request-limit";
    public const string TradeData = "trade-data";
    public const string CurrencyExchange = "currency-exchange-history";
    public const string Web = "web";
    /// <summary>The trade site's whisper endpoint, which also sends its "Travel to Hideout" (12-06).</summary>
    public const string Whisper = "trade-whisper-request-limit";
}

/// <summary>
/// Every request to GGG goes through here. Each policy is kept one request under every limit the site reports, so the app never
/// gets locked out. Dillon 12-05 20:37: "if you exceed the trade site request limit you get blocked out for like 5 minutes or
/// somethign so its best not to exceed it." The check that makes a break visible: a 429, or a lockout the site reports, is
/// logged as "GUARD BREACH" - that line should never print.
/// </summary>
public sealed class RequestGuard
{
    /// <summary>Stay this many requests under every maximum. CLAUDE-CHOICE(guard-margin): one.</summary>
    public const int Margin = 1;

    public sealed record Rule(int MaxHits, int PeriodSec, int PenaltySec)
    {
        public int Allowed => Math.Max(1, MaxHits - Margin);
    }

    public sealed record RuleStatus(int Used, int Allowed, int PeriodSec);

    public sealed record PolicyStatus(string Policy, IReadOnlyList<RuleStatus> Rules, DateTime? NextFreeUtc, DateTime? LockedUntilUtc, int Waiting);

    /// <summary>When a background run's requests fit (RoomAt): AtUtc, and the limit that holds them until then (null when nothing does).</summary>
    public sealed record Room(DateTime AtUtc, RoomLimit? HeldBy);

    /// <summary>The limit that holds a background run: its window's requests used, the background share of it, all the site allows (Allowed), the
    /// window, and how many requests the run needs (Need). Lockout: the site itself locked the policy (PeriodSec 0).</summary>
    public sealed record RoomLimit(string Policy, int Used, int Share, int Allowed, int PeriodSec, bool Lockout, int Need = 1);

    sealed class Policy
    {
        public required string Name;
        public List<Rule> Rules = [];
        public List<DateTime> Hits = [];
        public DateTime LockedUntil = DateTime.MinValue;
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Waiting;
    }

    // The trade site's limits as it reported them on 12-05 (its X-Rate-Limit-Ip headers). Whatever the site reports later replaces them.
    static readonly Dictionary<string, string> Defaults = new()
    {
        [Policies.Search] = "5:10:60,15:60:300,30:300:1800,600:21600:3600",
        [Policies.Fetch] = "12:4:10,16:12:300,50:300:300,1000:21600:1800",
        [Policies.Exchange] = "5:10:60,15:60:300,30:300:1800", // CLAUDE-CHOICE(exchange-default): the search limits until the site reports its own
        [Policies.TradeData] = "5:10:60",                       // CLAUDE-CHOICE(data-default): until the data endpoints report limits
        [Policies.CurrencyExchange] = "2:1:0",                  // CLAUDE-CHOICE(cx-default): GGG's exchange history sends no limits; two a second
        [Policies.Web] = "8:1:0",                               // icons and the RePoE file
        [Policies.Whisper] = "2:10:60",                         // CLAUDE-CHOICE(whisper-default): two travels per 10 s until the site reports its limits
    };

    readonly Dictionary<string, Policy> _policies = [];
    readonly object _lock = new();
    readonly string _file = Paths.Data("guard.json");

    /// <summary>Raised whenever a request waits, goes out or comes back, so a window can show the guard's state.</summary>
    public event Action? Changed;

    public RequestGuard() => Load();

    /// <summary>
    /// The share of every limit that requests made inside InBackground leave free for the rest of the app; 0 outside it.
    /// CLAUDE-CHOICE(monitor-reserve): a price monitor's runs leave 40% of every search and fetch limit free - a monitor's request waits, outside the
    /// queue, while more than 60% of any window is used, so a price check's or a live search ping's request never waits behind it. Why (VERIFIED 12-06
    /// from guard.json): the site allows 1,000 fetches in 6 hours and a monitor run takes up to 10, so a monitor every minute (Dillon 12-06 03:26: "maybe
    /// just for our testing here, we can do every minute") would use them all within two hours, and every live search ping needs a fetch.
    /// </summary>
    static readonly AsyncLocal<double> BackgroundShare = new();

    /// <summary>Round 80: true inside InBackground - the Waystone and tablet tables' background searches say "(background)" in the log, so the updater
    /// (tools/update-app.ps1, Test-Pricing) waits only for a page or tab being priced. VERIFIED 12-19 from his log: the Waystone table's rolling refresh logs
    /// a "Waystones, tier 15 and up, ..." line about every 2 minutes, the same words as a page's searches, so the save fix's update waited from 11:19 on.</summary>
    public static bool InBackgroundNow => BackgroundShare.Value > 0;

    /// <summary>Runs work as background requests: each request it makes leaves `reserve` (0 to 1) of every limit free. The caller's own requests are not affected.</summary>
    public static async Task<T> InBackground<T>(double reserve, Func<Task<T>> work)
    {
        BackgroundShare.Value = Math.Clamp(reserve, 0, 0.9);
        return await work();
    }

    public async Task<HttpResponseMessage> SendAsync(string policyName, Func<HttpRequestMessage> makeRequest, CancellationToken ct = default, HttpClient? client = null)
    {
        var p = Get(policyName);
        Interlocked.Increment(ref p.Waiting);
        var counted = true;
        var released = false;
        Changed?.Invoke();
        try { await EnterAsync(p, BackgroundShare.Value, ct); }
        catch
        {
            Interlocked.Decrement(ref p.Waiting);
            Changed?.Invoke();
            throw;
        }
        try
        {
            while (true)
            {
                TimeSpan wait;
                lock (_lock) wait = WaitNeeded(p, DateTime.UtcNow);
                if (wait <= TimeSpan.Zero) break;
                Changed?.Invoke();
                await Task.Delay(wait, ct);
            }
            lock (_lock) p.Hits.Add(DateTime.UtcNow);
            Interlocked.Decrement(ref p.Waiting);
            counted = false;
            // Round 115: the queue is given back as soon as the request is counted, before it is sent - the next request no longer waits for this one's
            // answer (the site took 4-9 s an answer on 12-23), only for room under the limit. Dillon 12-24 17:05 UTC, answering T170: "it's just when
            // you're doing a manual search, it should still keep you below the total limit, but it should keep you below, but it should push it through
            // because it sits below the limit anyways. But it should push it through". VERIFIED from this code before the change: the queue (p.Gate) was
            // held until the answer came, so his own search waited behind every background search already sent.
            // CLAUDE-CHOICE(guard-release-at-count): every request of a policy is counted when it is sent, as before, and the count still stops at the
            // site's limit less one (Margin); a background request still leaves its share free (monitor-reserve) | IMPLIES: requests of one policy can be
            // on the way at the same time; the site's own count is read from each answer as before (ReadHeaders), and ours, counted at the send, is never
            // below it for our own requests.
            p.Gate.Release();
            released = true;
            Save();
            Changed?.Invoke();

            var response = await (client ?? Http.Client).SendAsync(makeRequest(), ct);
            ReadHeaders(p, response);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
                lock (_lock) p.LockedUntil = Max(p.LockedUntil, DateTime.UtcNow + retry);
                Log.Warn($"GUARD BREACH: {p.Name} answered 429 Too Many Requests - locked out for {retry.TotalSeconds:0} s. The guard should never let this happen.");
                Save();
            }
            Changed?.Invoke();
            return response;
        }
        finally
        {
            if (counted) Interlocked.Decrement(ref p.Waiting);
            if (!released) p.Gate.Release();
        }
    }

    /// <summary>
    /// Takes the policy's queue. A background request (reserve above 0) first waits outside the queue until its reserve is free, and gives its place
    /// up again if the reserve was taken meanwhile - so it never holds up the requests queued behind it.
    /// </summary>
    async Task EnterAsync(Policy p, double reserve, CancellationToken ct)
    {
        while (true)
        {
            while (reserve > 0)
            {
                TimeSpan wait;
                lock (_lock) wait = WaitNeeded(p, DateTime.UtcNow, reserve);
                if (wait <= TimeSpan.Zero) break;
                Changed?.Invoke();
                await Task.Delay(wait, ct);
            }
            await p.Gate.WaitAsync(ct);
            if (reserve <= 0) return;
            bool free;
            lock (_lock) free = WaitNeeded(p, DateTime.UtcNow, reserve) <= TimeSpan.Zero;
            if (free) return;
            p.Gate.Release();
        }
    }

    /// <summary>
    /// When `count` more requests of a policy fit under each of its limits less `reserve` of it (a price monitor's share, monitor-reserve): now when
    /// they fit already. A limit that allows fewer than `count` in its window is left out (the run is paced through it); the site's 4- and 12-second
    /// limits can still give a wait of seconds, which the monitor leaves to the guard (RoomSlackSec); the long ones (1,000 fetches in 6 hours) can hold
    /// a run for minutes or hours, so a monitor asks this before it searches. Dillon 12-06 08:28: "the
    /// bars need to be moving all the time if it's not actually doing anything at this moment because it's not meant to search this point."
    /// </summary>
    public Room RoomAt(string policyName, int count, double reserve)
    {
        var p = Get(policyName);
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            var at = now;
            RoomLimit? heldBy = null;
            if (p.LockedUntil > now)
            {
                at = p.LockedUntil;
                heldBy = new RoomLimit(p.Name, 0, 0, 0, 0, Lockout: true, Need: count);
            }
            foreach (var r in p.Rules)
            {
                var share = AllowedFor(r, reserve);
                if (share < count) continue;
                var inWindow = p.Hits.Where(h => h > now.AddSeconds(-r.PeriodSec)).OrderBy(h => h).ToList();
                // The oldest requests that must leave the window before `count` more keep it at or under the share.
                var over = inWindow.Count - (share - count);
                if (over <= 0) continue;
                var free = inWindow[over - 1].AddSeconds(r.PeriodSec).AddMilliseconds(250);
                if (free <= at) continue;
                at = free;
                heldBy = new RoomLimit(p.Name, inWindow.Count, share, r.Allowed, r.PeriodSec, Lockout: false, Need: count);
            }
            return new Room(at, heldBy);
        }
    }

    /// <summary>How many requests a rule's window allows: all it allows (Allowed), or a background request's share - `reserve` of it left free (at least 1).</summary>
    static int AllowedFor(Rule r, double reserve) => ShareOf(r.Allowed, reserve);

    /// <summary>A background share of a window that allows `allowed`: `reserve` of it left free, at least 1 (599 of 999 for a price monitor).</summary>
    public static int ShareOf(int allowed, double reserve) => reserve <= 0 ? allowed : Math.Max(1, allowed - (int)Math.Ceiling(allowed * reserve));

    public IReadOnlyList<PolicyStatus> Status()
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            return _policies.Values.Select(p =>
            {
                var wait = WaitNeeded(p, now);
                return new PolicyStatus(p.Name,
                    p.Rules.Select(r => new RuleStatus(p.Hits.Count(h => h > now.AddSeconds(-r.PeriodSec)), r.Allowed, r.PeriodSec)).ToList(),
                    wait > TimeSpan.Zero ? now + wait : null,
                    p.LockedUntil > now ? p.LockedUntil : null,
                    p.Waiting);
            }).ToList();
        }
    }

    Policy Get(string name)
    {
        lock (_lock)
        {
            if (_policies.TryGetValue(name, out var p)) return p;
            p = new Policy { Name = name, Rules = ParseRules(Defaults.GetValueOrDefault(name, "5:10:60")) };
            _policies[name] = p;
            return p;
        }
    }

    /// <summary>How long until one more request keeps every rule at or under its allowed count - less the reserve's share of it for a background
    /// request (at least 1). Call under _lock.</summary>
    static TimeSpan WaitNeeded(Policy p, DateTime now, double reserve = 0)
    {
        if (p.LockedUntil > now) return p.LockedUntil - now;
        var longest = p.Rules.Count == 0 ? 0 : p.Rules.Max(r => r.PeriodSec);
        p.Hits.RemoveAll(h => h < now.AddSeconds(-longest - 1));
        var wait = TimeSpan.Zero;
        foreach (var r in p.Rules)
        {
            var allowed = AllowedFor(r, reserve);
            var from = now.AddSeconds(-r.PeriodSec);
            var inWindow = p.Hits.Where(h => h > from).OrderBy(h => h).ToList();
            if (inWindow.Count < allowed) continue;
            var leaving = inWindow[inWindow.Count - allowed];
            var until = leaving.AddSeconds(r.PeriodSec).AddMilliseconds(250) - now;
            if (until > wait) wait = until;
        }
        return wait;
    }

    void ReadHeaders(Policy p, HttpResponseMessage r)
    {
        if (!r.Headers.TryGetValues("X-Rate-Limit-Rules", out var rulesHeader)) return;
        var ruleNames = string.Join(",", rulesHeader).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            var rules = new List<Rule>();
            foreach (var name in ruleNames)
                if (r.Headers.TryGetValues($"X-Rate-Limit-{name}", out var v)) rules.AddRange(ParseRules(string.Join(",", v)));
            if (rules.Count > 0) p.Rules = rules.DistinctBy(x => (x.MaxHits, x.PeriodSec)).ToList();

            foreach (var name in ruleNames)
            {
                if (!r.Headers.TryGetValues($"X-Rate-Limit-{name}-State", out var v)) continue;
                var states = new List<(int Hits, int Period, int Penalty)>();
                foreach (var part in string.Join(",", v).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var f = part.Split(':');
                    if (f.Length < 3 || !int.TryParse(f[0], out var hits) || !int.TryParse(f[1], out var period) || !int.TryParse(f[2], out var penalty)) continue;
                    states.Add((hits, period, penalty));
                }
                // Requests this app did not make (another program on this IP, the app's own browser page, another copy) are counted only in the windows
                // the site reports them for: shortest window first, and what a longer window adds is stamped at the start of the window just shorter,
                // so it fills the longer window and never a shorter one. That is as late as those requests can have been, so they stay counted as long
                // as they really count. VERIFIED 12-06: stamped "now", the site's 6-hour count of the day's earlier searches (about 120) filled the
                // 5-minute window and held every search for 5 minutes.
                var shorter = 0;
                foreach (var (hits, period, penalty) in states.OrderBy(s => s.Period))
                {
                    if (penalty > 0)
                    {
                        p.LockedUntil = Max(p.LockedUntil, now.AddSeconds(penalty));
                        Log.Warn($"GUARD BREACH: {p.Name} reports a lockout of {penalty} s ({hits} requests in {period} s, rule {name}).");
                    }
                    var ours = p.Hits.Count(h => h > now.AddSeconds(-period));
                    var at = shorter == 0 ? now : now.AddSeconds(-shorter);
                    for (var i = ours; i < hits; i++) p.Hits.Add(at);
                    shorter = period;
                }
            }
        }
        Save();
    }

    static List<Rule> ParseRules(string text)
    {
        var rules = new List<Rule>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var f = part.Split(':');
            if (f.Length >= 3 && int.TryParse(f[0], out var max) && int.TryParse(f[1], out var period) && int.TryParse(f[2], out var penalty))
                rules.Add(new Rule(max, period, penalty));
        }
        return rules;
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    sealed record Saved(string Rules, List<DateTime> Hits, DateTime LockedUntil);

    /// <summary>guard.json is written by one thread at a time; a Save that finds a write going leaves it to that writer (it writes again after,
    /// with the newest state), so a request never waits on the file.</summary>
    readonly Lock _fileLock = new();
    int _savePending;

    /// <summary>
    /// CLAUDE-CHOICE(guard-one-writer): requests from several threads (a price monitor's runs work on the thread pool) can save at once; the writes are
    /// serialized without a wait - a Save marks the state as to be written, and whichever thread holds the file writes until nothing is left to write.
    /// </summary>
    void Save()
    {
        Interlocked.Exchange(ref _savePending, 1);
        while (Volatile.Read(ref _savePending) == 1 && _fileLock.TryEnter())
        {
            try
            {
                if (Interlocked.Exchange(ref _savePending, 0) == 1) WriteFile();
            }
            finally { _fileLock.Exit(); }
        }
    }

    void WriteFile()
    {
        try
        {
            Dictionary<string, Saved> data;
            lock (_lock)
                data = _policies.Values.ToDictionary(p => p.Name,
                    p => new Saved(string.Join(",", p.Rules.Select(r => $"{r.MaxHits}:{r.PeriodSec}:{r.PenaltySec}")), [.. p.Hits], p.LockedUntil));
            File.WriteAllText(_file, JsonSerializer.Serialize(data));
        }
        catch (IOException) { }
    }

    // The request log survives a restart, so a restart cannot reset the windows and break a limit.
    void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var data = JsonSerializer.Deserialize<Dictionary<string, Saved>>(File.ReadAllText(_file));
            if (data == null) return;
            var now = DateTime.UtcNow;
            foreach (var (name, s) in data)
            {
                var rules = ParseRules(s.Rules);
                var longest = rules.Count == 0 ? 0 : rules.Max(r => r.PeriodSec);
                _policies[name] = new Policy
                {
                    Name = name,
                    Rules = rules.Count > 0 ? rules : ParseRules(Defaults.GetValueOrDefault(name, "5:10:60")),
                    Hits = s.Hits.Where(h => h > now.AddSeconds(-longest - 1)).ToList(),
                    LockedUntil = s.LockedUntil,
                };
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            Log.Warn($"guard.json unreadable, starting with an empty request log: {ex.Message}");
        }
    }
}

/// <summary>The one HTTP client. A plain name for the app as its User-Agent, no contact details.</summary>
public static class Http
{
    public const string UserAgent = "PoE2PriceTool/0.1";
    public static readonly HttpClient Client = Create(useCookies: true);
    /// <summary>For requests made as him (signed in): no cookie jar, so the session cookie set on each request is the one sent - and it is never stored.</summary>
    public static readonly HttpClient SignedIn = Create(useCookies: false);

    static HttpClient Create(bool useCookies)
    {
        var handler = new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(10), UseCookies = useCookies };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }
}
