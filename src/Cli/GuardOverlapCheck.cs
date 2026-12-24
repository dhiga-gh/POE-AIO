using System.Diagnostics;
using System.Net;
using PoE2PriceTool.Net;

/// <summary>
/// guard-overlap-check (round 115): the request guard against a made-up slow site in memory - no request leaves the machine, and the policies are made-up
/// names, so his own counts are never touched (the guard's file goes to POE2PT_DATA, which must be set to a scratch folder). Dillon 12-24 17:05 UTC,
/// answering T170: "it's just when you're doing a manual search, it should still keep you below the total limit, but it should keep you below, but it
/// should push it through because it sits below the limit anyways. But it should push it through". Checks: his request is sent while a background one
/// waits for its answer; requests of one policy overlap; the count never goes past the limit less one, the made-up site never answers 429; a background
/// request still leaves its share free.
/// </summary>
static class GuardOverlapCheck
{
    /// <summary>A made-up trade site: answers after `delayMs`, with the limits of `rules` ("3:2:5") and its own count of the requests it got in each window;
    /// a request past a limit is answered 429, as the site does.</summary>
    sealed class FakeSite(int delayMs, string? rules) : HttpMessageHandler
    {
        public readonly List<(string Name, double SentMs)> Sent = [];
        public int TooMany;
        readonly List<DateTime> _arrived = [];
        readonly Stopwatch _clock = Stopwatch.StartNew();
        public double Now => _clock.Elapsed.TotalMilliseconds;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var name = request.RequestUri?.AbsolutePath.Trim('/') ?? "";
            string? state = null;
            var over = false;
            lock (Sent)
            {
                Sent.Add((name, Now));
                var now = DateTime.UtcNow;
                _arrived.Add(now);
                if (rules is not null)
                {
                    var parts = new List<string>();
                    foreach (var rule in rules.Split(','))
                    {
                        var f = rule.Split(':');
                        int max = int.Parse(f[0]), period = int.Parse(f[1]);
                        var count = _arrived.Count(t => t > now.AddSeconds(-period));
                        if (count > max) over = true;
                        parts.Add($"{count}:{period}:0");
                    }
                    state = string.Join(",", parts);
                }
                if (over) TooMany++;
            }
            await Task.Delay(delayMs, ct);
            var answer = new HttpResponseMessage(over ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK) { Content = new StringContent("{}") };
            if (rules is not null)
            {
                answer.Headers.TryAddWithoutValidation("X-Rate-Limit-Rules", "Ip");
                answer.Headers.TryAddWithoutValidation("X-Rate-Limit-Ip", rules);
                answer.Headers.TryAddWithoutValidation("X-Rate-Limit-Ip-State", state);
            }
            if (over) answer.Headers.TryAddWithoutValidation("Retry-After", "1");
            return answer;
        }
    }

    public static async Task<int> RunAsync()
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 })
        {
            Console.WriteLine("guard-overlap-check: not run - POE2PT_DATA is not set, and the guard writes guard.json in the data folder (set it to a scratch folder)");
            return 2;
        }
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static HttpRequestMessage Req(string name) => new(HttpMethod.Get, $"http://check.invalid/{name}");
        var guard = new RequestGuard();
        var run = DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // 1. His request while a background one waits 3 s for its answer (the 12-23 site took 4-9 s): sent at once, not after that answer.
        {
            var site = new FakeSite(3000, null);
            var client = new HttpClient(site);
            var policy = "check-his-" + run; // the default limits, 5 in 10 s (4 allowed; a background request's share 2)
            var background = RequestGuard.InBackground(0.4, () => guard.SendAsync(policy, () => Req("background"), default, client));
            await Task.Delay(100);
            var his = guard.SendAsync(policy, () => Req("his"), default, client);
            await Task.WhenAll(background, his);
            var b = site.Sent.First(s => s.Name == "background").SentMs;
            var h = site.Sent.First(s => s.Name == "his").SentMs;
            Check($"his search sent {h - b:0} ms after the background one, while that one waited 3000 ms for its answer (sent at once: under 1000 ms)", h - b < 1000);
        }

        // 2. Requests of one policy overlap: three at once, each answered after 1.5 s, all sent within 0.5 s (one at a time took 4.5 s).
        {
            var site = new FakeSite(1500, null);
            var client = new HttpClient(site);
            var policy = "check-three-" + run;
            var clock = Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(1, 3).Select(i => guard.SendAsync(policy, () => Req($"r{i}"), default, client)));
            var spread = site.Sent.Max(s => s.SentMs) - site.Sent.Min(s => s.SentMs);
            Check($"three requests sent within {spread:0} ms of each other (under 500), all answered in {clock.ElapsedMilliseconds} ms (under 2500; one at a time 4500)", spread < 500 && clock.ElapsedMilliseconds < 2500);
        }

        // 3. Still kept under the limit: the site allows 3 in 2 s (the guard 2); six at once, answered at once.
        {
            var site = new FakeSite(50, "3:2:5");
            var client = new HttpClient(site);
            var policy = "check-limit-" + run;
            await guard.SendAsync(policy, () => Req("teach"), default, client); // its first answer tells the guard the site's limits
            await Task.Delay(2300);
            var from = site.Sent.Count;
            var clock = Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(1, 6).Select(i => guard.SendAsync(policy, () => Req($"burst{i}"), default, client)));
            var times = site.Sent.Skip(from).Select(s => s.SentMs).OrderBy(t => t).ToList();
            var most = times.Max(t => times.Count(u => u >= t && u < t + 2000));
            Check($"six requests at a limit of 3 in 2 s: at most {most} in any 2 s (the guard's 2), the made-up site answered 429 {site.TooMany} times (0), took {clock.ElapsedMilliseconds} ms (about 4500: 2 now, 2 after 2 s, 2 after 4 s)",
                most <= 2 && site.TooMany == 0 && clock.ElapsedMilliseconds is > 3500 and < 7000);
        }

        // 4. A background request still leaves its share free: at 3 in 2 s (2 allowed, a background share of 1), with one request in the window a
        //    background request waits for the window and his goes at once.
        {
            var site = new FakeSite(50, "3:2:5");
            var client = new HttpClient(site);
            var policy = "check-share-" + run;
            await guard.SendAsync(policy, () => Req("teach"), default, client);
            await Task.Delay(2300);
            await guard.SendAsync(policy, () => Req("first"), default, client);
            var background = RequestGuard.InBackground(0.4, () => guard.SendAsync(policy, () => Req("background"), default, client));
            await Task.Delay(100);
            var his = guard.SendAsync(policy, () => Req("his"), default, client);
            await Task.WhenAll(background, his);
            var first = site.Sent.First(s => s.Name == "first").SentMs;
            var b = site.Sent.First(s => s.Name == "background").SentMs;
            var h = site.Sent.First(s => s.Name == "his").SentMs;
            Check($"background share kept: his sent {h - first:0} ms after the first (at once, under 600), the background one {b - first:0} ms after it (waited for the window, over 1900)",
                h - first < 600 && b - first > 1900 && site.TooMany == 0);
        }

        var breach = guard.Status().Where(s => s.Policy.EndsWith(run, StringComparison.Ordinal)).Any(s => s.LockedUntilUtc > DateTime.UtcNow);
        Check($"no made-up policy locked out at the end (a 429 would lock it)", !breach);
        Console.WriteLine(bad == 0 ? "guard-overlap-check: all OK" : $"guard-overlap-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
