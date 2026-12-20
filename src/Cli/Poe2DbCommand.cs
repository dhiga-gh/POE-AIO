using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using PoE2PriceTool;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Poe2Db;

/// <summary>
/// game-data's poe2db commands (Dillon 12-06 17:33, D-81: "let's make the crawler and let's pull from PUE2DB ... I do want to be a good guest on their
/// site"):
///   game-data weights &lt;mod id&gt;          the tier's poe2db weight per class page (data/cache/poe2db-weights.json; no request)
///   game-data poe2db-crawl [--all] [--cap n]  the crawler: pages last checked over 7 days ago (--all: every page) read again, one at a time, 3 s
///                                           apart, then the weights built again; each request printed
///   game-data poe2db-compare [--all]        the launch-day check: poe2db's saved pages against data/game (counts first, then up to 40 lines of each
///                                           kind; --all every line; no request)
///   game-data poe2db-check                  Claude's check of the crawler's answers (refusals, stops remembered, 404, robots.txt, redirects, the lock,
///                                           gzip, stops kept within 7 days) through a fake handler - no request leaves the machine; only with POE2PT_DATA set to a scratch copy under
///                                           the system's temp folder (never the repo's data folder), every file it touches put back when it ends
/// </summary>
static class Poe2DbCommand
{
    public static readonly string[] Commands = ["weights", "poe2db-crawl", "poe2db-compare", "poe2db-check"];

    public static async Task<int> Run(string[] args)
    {
        switch (args[0])
        {
            case "weights":
                return Weights(args.Length > 1 ? args[1] : "");
            case "poe2db-crawl":
                {
                    var cap = Array.IndexOf(args, "--cap") is var ci && ci >= 0 && ci + 1 < args.Length && int.TryParse(args[ci + 1], out var n) ? n : Poe2DbSite.CapPerRun;
                    var age = args.Contains("--all") ? TimeSpan.Zero : Poe2DbSite.RefreshAge;
                    Console.WriteLine($"poe2db.tw, as \"{Poe2DbSite.UserAgent}\": pages last checked over {age.TotalDays:0} days ago asked again, one at a time, " +
                                      $"{Poe2DbSite.Pace.TotalSeconds:0} s apart, at most {cap} requests; pages kept in {Poe2DbSite.Folder}");
                    var crawl = await Poe2DbSite.CrawlAsync(age, cap, Console.WriteLine);
                    Console.WriteLine(crawl.Summary);
                    var (written, line) = ModWeights.Rebuild();
                    Console.WriteLine(line + (written ? $" -> {ModWeights.FilePath}" : ""));
                    if (ModWeights.Current?.Counts is { UnmatchedSample.Count: > 0 } c)
                    {
                        Console.WriteLine("unmatched poe2db tiers (first 40):");
                        foreach (var u in c.UnmatchedSample) Console.WriteLine("  " + u);
                    }
                    return crawl.Stopped is null && crawl.Skipped is null && written ? 0 : 1;
                }
            case "poe2db-compare":
                return Compare(args.Contains("--all"));
            case "poe2db-check":
                return await Check();
        }
        return 1;
    }

    static int Weights(string id)
    {
        if (id.Length == 0) { Console.WriteLine("usage: game-data weights <mod id>"); return 1; }
        if (ModWeights.Current is not { } w) { Console.WriteLine($"no weights: {ModWeights.FilePath} not there (game-data poe2db-crawl reads them)"); return 1; }
        Console.WriteLine($"{ModWeights.Credit}; pages last checked {w.ReadUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
        var byPage = ModWeights.WeightsOf(id);
        if (byPage.Count == 0) { Console.WriteLine($"{id}: no weight on any of the {w.Pages.Count} class pages"); return 1; }
        Console.WriteLine($"{id}: on {byPage.Count} class page(s)");
        foreach (var p in w.Pages.Where(p => byPage.ContainsKey(p.Page)))
        {
            var v = byPage[p.Page];
            Console.WriteLine($"  {p.Page,-28} {p.ItemClass,-16} {(p.Attr.Length > 0 ? p.Attr : p.BaseName.Length > 0 ? p.BaseName : "-"),-16} {v,6}{(ModWeights.IsEstimate(v) ? "" : "  (not estimated by poe2db)")}");
        }
        foreach (var cls in w.Pages.Where(p => byPage.ContainsKey(p.Page)).Select(p => p.ItemClass).Distinct())
            Console.WriteLine($"  Weight(\"{id}\", \"{cls}\") = {ModWeights.Weight(id, cls)?.ToString(CultureInfo.InvariantCulture) ?? "null (its estimates differ, or none)"}");
        return 0;
    }

    static int Compare(bool all)
    {
        var set = GameData.Read();
        if (set?.Modifiers is not { } mods || set.Bases is not { } bases) { Console.WriteLine("no data/game/modifiers.json or bases.json (game-data builds them)"); return 1; }
        var r = Poe2DbCompare.Run(mods, bases);
        if (r.Pages == 0) { Console.WriteLine($"no saved poe2db pages in {Poe2DbSite.Folder} (game-data poe2db-crawl reads them)"); return 1; }
        Console.WriteLine("poe2db.tw (saved pages) against data/game (the game's own files):");
        foreach (var l in r.CountLines()) Console.WriteLine("  " + l);
        foreach (var kind in new[] { Poe2DbCompare.PoeHas, Poe2DbCompare.OursHas, Poe2DbCompare.Differs })
        {
            var lines = r.Diffs.Where(d => d.Kind == kind).ToList();
            Console.WriteLine($"{kind}: {lines.Count:N0} line(s){(!all && lines.Count > 40 ? " (the first 40; --all for every line)" : "")}");
            foreach (var d in all ? lines : lines.Take(40)) Console.WriteLine($"  {d.Where}: {d.What}");
        }
        return 0;
    }

    // ---- poe2db-check: the crawler's answers through a fake handler -------------------------------------------------------------------------------

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(answer(request));
        }
    }

    const string GoodPage = "<html><script>new ModsView({\"opt\":{\"ItemClassesCode\":\"Bow\"},\"normal\":[]});</script></html>";
    const string Robots = "User-agent: *\nDisallow: /*/marked\n";

    static HttpResponseMessage Answer(HttpStatusCode code, string body = "", Action<HttpResponseMessage>? more = null)
    {
        var r = new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "text/html") };
        more?.Invoke(r);
        return r;
    }

    /// <summary>The repo's own data folder (beside the config folder that holds settings.json, above the running program), or null.</summary>
    static string? RepoDataDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "config", "settings.json"))) return Path.Combine(dir.FullName, "data");
        return null;
    }

    static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));

    static async Task<int> Check()
    {
        var data = Full(Paths.DataDir);
        var temp = Full(Path.GetTempPath());
        var underTemp = data.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        var isRepo = RepoDataDir() is { } repo && string.Equals(Full(repo), data, StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("POE2PT_DATA")) || !underTemp || isRepo || !Directory.Exists(Poe2DbSite.Folder) ||
            Poe2DbSite.ClassPages().Count < 2)
        {
            Console.WriteLine($"poe2db-check runs only with POE2PT_DATA set to a scratch copy under {temp} (not the repo's data folder) that holds saved poe2db " +
                              $"pages; this data folder: {data}");
            return 1;
        }
        // Every file the check touches is put back when it ends: the folder's files read now, written back (and new ones removed) at the end.
        var before = Directory.GetFiles(Poe2DbSite.Folder).ToDictionary(p => p, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
        try { return await CheckCases(); }
        finally
        {
            foreach (var p in Directory.GetFiles(Poe2DbSite.Folder).Where(p => !before.ContainsKey(p))) File.Delete(p);
            foreach (var (p, bytes) in before)
                if (!File.Exists(p) || !File.ReadAllBytes(p).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(p, bytes);
            Console.WriteLine($"put back: the {before.Count} files of {Poe2DbSite.Folder} as they were before the check");
        }
    }

    static async Task<int> CheckCases()
    {
        Console.WriteLine($"poe2db-check in {Paths.DataDir} - every answer from a fake handler, no request leaves the machine (3 s pace kept)");
        var pages = Poe2DbSite.ClassPages();
        string a = pages[0], b = pages[1];
        var wrong = 0;
        void Expect(string what, bool ok, string detail) { if (!ok) wrong++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what} - {detail}"); }
        void ClearStop() { var f = Path.Combine(Poe2DbSite.Folder, "stopped.json"); if (File.Exists(f)) File.Delete(f); }
        void Stale(string page)
        {
            var f = Path.Combine(Poe2DbSite.Folder, page + ".meta.json");
            var m = Poe2DbSite.MetaOf(page) ?? new Poe2DbSite.PageMeta(Poe2DbSite.UrlOf(page), default, default, "", "", 0, 0);
            File.WriteAllText(f, JsonSerializer.Serialize(m with { CheckedUtc = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc) }));
        }
        async Task<(Poe2DbSite.CrawlResult R, Fake F)> Run(Func<HttpRequestMessage, HttpResponseMessage> answer)
        {
            var fake = new Fake(answer);
            Poe2DbSite.UseHandlerForChecks(fake);
            return (await Poe2DbSite.CrawlAsync(Poe2DbSite.RefreshAge), fake);
        }
        Func<HttpRequestMessage, HttpResponseMessage> With(Func<string, HttpResponseMessage?> page) => req =>
            req.RequestUri!.AbsolutePath == "/robots.txt" ? Answer(HttpStatusCode.OK, Robots) : page(req.RequestUri.AbsolutePath) ?? Answer(HttpStatusCode.OK, GoodPage);
        TimeSpan? Until() => Poe2DbSite.StopInForce() is { } n ? n.UntilUtc - DateTime.UtcNow : null;

        // 1. A 429 stops the run; its Retry-After is the wait.
        ClearStop(); Stale(a); Stale(b);
        var (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.TooManyRequests, "", x => x.Headers.RetryAfter = new(TimeSpan.FromSeconds(120))) : null));
        Expect("429 stops the run", r.Stopped?.Contains("HTTP 429") == true && f.Asked.Count == 2, $"{r.Stopped}; {f.Asked.Count} asked");
        Expect("a shorter Retry-After never shortens a refusal's 24 h", Until() is { } u1 && Math.Abs(u1.TotalHours - 24) < 0.1, $"{Until()?.TotalHours:0.0} h left");
        // 2. The stop is remembered: the next run asks nothing.
        (r, f) = await Run(With(_ => null));
        Expect("a remembered stop skips the next run", r.Skipped?.StartsWith("not asked until") == true && f.Asked.Count == 0, $"{r.Skipped}; {f.Asked.Count} asked");
        // 2b. A stop dated in the future, or one with a wait over 7 days, is ignored (and said).
        var stopFile = Path.Combine(Poe2DbSite.Folder, "stopped.json");
        File.WriteAllText(stopFile, JsonSerializer.Serialize(new Poe2DbSite.StopNote("check", DateTime.UtcNow, DateTime.MaxValue)));
        Expect("a stop until 9999 is ignored", Poe2DbSite.StopInForce(out var ig1) is null && ig1?.Contains("9999-12-31") == true, ig1 ?? "honoured");
        File.WriteAllText(stopFile, JsonSerializer.Serialize(new Poe2DbSite.StopNote("check", DateTime.UtcNow.AddDays(30), DateTime.UtcNow.AddDays(30.5))));
        Expect("a stop dated in the future is ignored", Poe2DbSite.StopInForce(out var ig2) is null && ig2?.Contains("in the future") == true, ig2 ?? "honoured");
        // 2c. A Retry-After of 2147483647 s counts as 7 days; a longer one than the wait lengthens a 5xx's hour.
        ClearStop();
        (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.TooManyRequests, "", x => x.Headers.RetryAfter = new(TimeSpan.FromSeconds(int.MaxValue))) : null));
        Expect("Retry-After capped at 7 days", Until() is { } u2 && Math.Abs(u2.TotalDays - 7) < 0.01 && r.Stopped?.Contains($"{DateTime.Now.AddDays(7):yyyy}-") == true,
            $"{Until()?.TotalDays:0.00} days left; {r.Stopped}");
        ClearStop();
        (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.BadGateway, "", x => x.Headers.RetryAfter = new(TimeSpan.FromHours(2))) : null));
        Expect("a longer Retry-After lengthens a 5xx's hour", Until() is { } u2b && Math.Abs(u2b.TotalHours - 2) < 0.05, $"{Until()?.TotalHours:0.00} h left");
        // 3. A 503 stops for an hour.
        ClearStop();
        (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.ServiceUnavailable) : null));
        Expect("503 stops for 1 h", r.Stopped != null && Until() is { } u3 && Math.Abs(u3.TotalMinutes - 60) < 2, $"{r.Stopped}; {Until()?.TotalMinutes:0} min left");
        // 4. A 200 without the page's data, holding a challenge word: a bot check, 24 h.
        ClearStop();
        (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.OK, "<html><div class=\"captcha\"></div></html>") : null));
        Expect("a challenge page stops for 24 h", r.Stopped?.Contains("bot check") == true && Until() is { } u4 && Math.Abs(u4.TotalHours - 24) < 0.1,
            $"{r.Stopped}; {Until()?.TotalHours:0.0} h left; kept: {File.Exists(Path.Combine(Poe2DbSite.Folder, "_stopped.html.gz"))}");
        // 5. A 404 is checked (not asked again before its age), the old copy kept, and the run goes on.
        ClearStop(); Stale(a); Stale(b);
        var before = File.Exists(Poe2DbSite.PageFile(a)) ? new FileInfo(Poe2DbSite.PageFile(a)).Length : -1;
        (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.NotFound) : null));
        Expect("404 checked, the run goes on", r.Stopped is null && r.Failed == 1 && r.Written == 1 && Poe2DbSite.MetaOf(a) is { Status: 404 } m5 &&
            m5.CheckedUtc > DateTime.UtcNow.AddMinutes(-2) && (before < 0 || new FileInfo(Poe2DbSite.PageFile(a)).Length == before), $"{r.Summary}");
        (r, f) = await Run(With(_ => null));
        Expect("the 404 page is not asked again", f.Asked.Count == 0, $"{f.Asked.Count} asked");
        // 6. robots.txt 404 means no rules.
        Stale(a);
        (r, f) = await Run(req => req.RequestUri!.AbsolutePath == "/robots.txt" ? Answer(HttpStatusCode.NotFound) : Answer(HttpStatusCode.OK, GoodPage));
        Expect("robots.txt 404 = allow", r.Written == 1 && r.Stopped is null, r.Summary);
        // 7. A page robots.txt disallows is not asked, and not asked again.
        Stale(a);
        (r, f) = await Run(req => req.RequestUri!.AbsolutePath == "/robots.txt" ? Answer(HttpStatusCode.OK, $"User-agent: *\nDisallow: /us/{a}\n") : Answer(HttpStatusCode.OK, GoodPage));
        Expect("a disallowed page is not asked", r.Disallowed == 1 && f.Asked.Count == 1 && Poe2DbSite.MetaOf(a)?.Status == -1, $"{r.Summary}; asked {string.Join(", ", f.Asked)}");
        (r, f) = await Run(With(_ => null));
        Expect("... nor at the next run", f.Asked.Count == 0, $"{f.Asked.Count} asked");
        // 8. Our own group in robots.txt, matched by the exact product token; a "poe" group does not apply.
        var rules = Poe2DbSite.Robots.Parse("User-agent: poe\nDisallow: /\n\nUser-agent: poe2pricetool\nDisallow: /us/X\nCrawl-delay: 5\n\nUser-agent: *\nDisallow: /us/Y\n", Poe2DbSite.UserAgent);
        Expect("robots.txt groups", rules.Allowed("/us/Y") && !rules.Allowed("/us/X") && rules.CrawlDelay == TimeSpan.FromSeconds(5), $"Y {rules.Allowed("/us/Y")}, X {rules.Allowed("/us/X")}, delay {rules.CrawlDelay}");
        // 9. A redirect is not followed.
        Stale(a);
        (r, f) = await Run(With(p => p == $"/us/{a}" ? Answer(HttpStatusCode.MovedPermanently, "", x => x.Headers.Location = new Uri("https://example.invalid/")) : null));
        Expect("a redirect is not followed", r.Failed == 1 && f.Asked.All(u => u.StartsWith(Poe2DbSite.Host, StringComparison.Ordinal)), $"{r.Summary}; asked {string.Join(", ", f.Asked)}");
        // 10. A network error stops the run for an hour.
        ClearStop(); Stale(a); Stale(b);
        (r, f) = await Run(req => req.RequestUri!.AbsolutePath == "/robots.txt" ? Answer(HttpStatusCode.OK, Robots) : throw new HttpRequestException("connection refused (check)"));
        Expect("a network error stops for 1 h", r.Stopped?.Contains("HttpRequestException") == true && f.Asked.Count == 2 && Until() is { } u10 && Math.Abs(u10.TotalMinutes - 60) < 2,
            $"{r.Stopped}; {f.Asked.Count} asked");
        // 11. Another process's lock: the run is skipped.
        ClearStop();
        using (new FileStream(Path.Combine(Poe2DbSite.Folder, "crawl.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            (r, f) = await Run(With(_ => null));
            Expect("crawl.lock held: skipped", r.Skipped?.Contains("another process") == true && f.Asked.Count == 0, $"{r.Skipped}");
        }
        // 12. A gzip answer: unpacked, and the bytes counted as they crossed the wire.
        ClearStop(); Stale(a); Stale(b);
        var big = GoodPage.Replace("</html>", new string(' ', 20000) + "</html>");
        (r, f) = await Run(With(p =>
        {
            var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(Encoding.UTF8.GetBytes(big));
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(ms.ToArray()) };
            resp.Content.Headers.ContentEncoding.Add("gzip");
            return resp;
        }));
        Expect("gzip unpacked, wire bytes counted", r.Written == 2 && r.Bytes < big.Length && Poe2DbSite.ReadPage(a) == big, $"{r.Bytes} bytes for 2 pages of {big.Length:N0}");
        Console.WriteLine(wrong == 0 ? "ALL OK" : $"{wrong} WRONG");
        return wrong == 0 ? 0 : 1;
    }
}
