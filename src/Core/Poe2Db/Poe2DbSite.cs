using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Poe2Db;

/// <summary>
/// A small, polite crawler for poe2db.tw (Dillon 12-06 17:33, D-81: "let's make the crawler and let's pull from PUE2DB ... I do want to be a good guest
/// on their site. Like, let's not spam them. Honestly, like I'd rather us do like ethical crawling here. Like we can just copy down the pages. I mean,
/// the big one for me is like the modifiers and the bases."; 17:3x on why poe2db: "I trust POE2DB exclusively for this kind of stuff").
/// The pages: poe2db's Modifiers index, then every item-class page it links to its Modifiers Calc ("#ModifiersCalc": one per class and armour attribute
/// type, and one per base for jewels, relics and tablets). Each class page holds both the class's modifier tiers (the inline ModsView JSON, with poe2db's
/// weights) and its bases (level, attributes, implicits); everything is parsed locally from the saved pages (Poe2DbPages).
/// CLAUDE-CHOICE(poe2db-bases-from-class-pages): the bases are read from each class page's base tab, not from a page per base | IMPLIES: about 80
/// requests read both the modifiers and the bases; a base's own page (its full text, its drop sources) is never asked.
/// Every page is kept whole, gzip-compressed, in data/cache/poe2db/&lt;page&gt;.html.gz with &lt;page&gt;.meta.json (its URL, when it was read and last
/// checked, the answer's status). One request at a time across every process (crawl.lock held for the run, the last request's time in last-request.txt),
/// Pace apart (or robots.txt's Crawl-delay when longer), a timeout each, robots.txt obeyed, CapPerRun requests a run; a page checked within the age asked
/// for is skipped, so a run cut short goes on where it stopped. The first refusal (403, 429, a bot check), timeout, network error or 5xx stops the run,
/// and the stop is remembered (stopped.json) so no run asks again before its time. Nothing is ever tried around a refusal. Requests carry only the
/// generic User-Agent below - nothing of his.
/// </summary>
public static class Poe2DbSite
{
    public const string Host = "https://poe2db.tw";
    public const string UserAgent = "PoE2PriceTool/0.1";
    public const string IndexPage = "Modifiers";

    /// <summary>CLAUDE-CHOICE(poe2db-pace): 3 s from the end of one answer to the next request (D-81's brief: "at least 3 s apart"), across processes |
    /// IMPLIES: a full read of the 79 pages and robots.txt takes about 4.6 minutes (VERIFIED 12-06: 82 requests, 3.47 s each with the pace).</summary>
    public static readonly TimeSpan Pace = TimeSpan.FromSeconds(3);

    /// <summary>CLAUDE-CHOICE(poe2db-timeout): 30 s per page, SourceRefresh's limit per source | IMPLIES: a page that hangs stops the run (its old copy
    /// kept), and no run asks again for an hour.</summary>
    public static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(30);

    /// <summary>CLAUDE-CHOICE(poe2db-refresh-age): a page is asked again when it was last checked over 7 days ago (RePoE's cache age) | IMPLIES:
    /// between patches poe2db sees this app about once a week, about 80 requests (poe2db sends no ETag or Last-Modified - VERIFIED 12-06, 0 of 79 pages
    /// - so every re-read is a full read, about 31 MB).</summary>
    public static readonly TimeSpan RefreshAge = TimeSpan.FromDays(7);

    /// <summary>CLAUDE-CHOICE(poe2db-release-day-age): the release-day re-read (SourceRefresh) asks a page again only when its last check is over 1 hour
    /// old | IMPLIES: several game-data runs within an hour of release read poe2db once; a run an hour later reads it all again.</summary>
    public static readonly TimeSpan ReleaseDayAge = TimeSpan.FromHours(1);

    /// <summary>CLAUDE-CHOICE(poe2db-cap): at most 120 requests a run (the 78 class pages, the index and robots.txt fit, with room for poe2db adding
    /// classes) | IMPLIES: a run never reads more than about 45 MB; past the cap the next run goes on.</summary>
    public const int CapPerRun = 120;

    /// <summary>CLAUDE-CHOICE(poe2db-stop-waits): after a refusal (403, 429, a bot check, an answer without the page's data) no run asks again for 24 h;
    /// after a timeout, a network error or a 5xx for 1 h; a longer Retry-After lengthens either wait, never shortens it | IMPLIES: the app's start and the release-day
    /// re-read say "not asked until ..." until then; deleting data/cache/poe2db/stopped.json lifts it by hand.</summary>
    public static readonly TimeSpan RefusedWait = TimeSpan.FromHours(24), TroubleWait = TimeSpan.FromHours(1), MaxWait = TimeSpan.FromDays(7);

    public static string Folder => Paths.Data("cache", "poe2db");
    static string LockFile => Path.Combine(Folder, "crawl.lock");
    static string LastRequestFile => Path.Combine(Folder, "last-request.txt");
    static string StopFile => Path.Combine(Folder, "stopped.json");

    /// <summary>A saved page's record: where it came from, when it was read (FetchedUtc) and last asked (CheckedUtc), the site's validators, the last
    /// answer's status (-1: robots.txt disallows it, not asked).</summary>
    public sealed record PageMeta(string Url, DateTime FetchedUtc, DateTime CheckedUtc, string ETag, string LastModified, long Bytes, int Status);

    /// <summary>A remembered stop: why, when, and the time before which no run asks again.</summary>
    public sealed record StopNote(string Reason, DateTime AtUtc, DateTime UntilUtc);

    /// <summary>One run's numbers and lines: requests sent, bytes received over the wire, pages written / unchanged (304) / skipped as fresh / not
    /// asked (robots.txt) / failed (a 3xx or 4xx: checked, the old copy kept); why it stopped early (Stopped) or did not run (Skipped).</summary>
    public sealed class CrawlResult
    {
        public int Requests, Written, NotModified, Fresh, Disallowed, Failed;
        public long Bytes;
        public TimeSpan Elapsed;
        public string? Stopped, Skipped;
        public List<string> ClassPages = [];
        public List<string> Lines = [];
        public string Summary => Skipped is { } s
            ? $"poe2db crawl: not run - {s}"
            : $"poe2db crawl: {Requests} request(s), {Bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes over the wire, {Elapsed.TotalSeconds:0.0} s; " +
              $"{Written} page(s) written, {NotModified} unchanged (304), {Fresh} fresh (skipped), {Disallowed} not asked (robots.txt), {Failed} failed; " +
              $"{ClassPages.Count} class pages known" + (Stopped is null ? "" : $" - STOPPED: {Stopped}");
    }

    static HttpClient Http = MakeClient(null);
    static readonly SemaphoreSlim OneRun = new(1, 1);

    /// <summary>
    /// CLAUDE-CHOICE(poe2db-no-redirects): redirects are not followed (a 3xx is said and the page's old copy kept) | IMPLIES: the crawler never reaches
    /// another host through poe2db; a page poe2db moves needs its new name from the index.
    /// </summary>
    static HttpClient MakeClient(HttpMessageHandler? handler)
    {
        var http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            UseCookies = false,
        }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        http.DefaultRequestHeaders.AcceptEncoding.ParseAdd("gzip");
        http.DefaultRequestHeaders.AcceptEncoding.ParseAdd("br");
        return http;
    }

    /// <summary>Claude's checks only (the command line's game-data poe2db-check, run on a scratch data folder): every answer comes from this handler,
    /// nothing reaches the network. Never called by the app.</summary>
    public static void UseHandlerForChecks(HttpMessageHandler handler) => Http = MakeClient(handler);

    public static string PageFile(string page) => Path.Combine(Folder, Safe(page) + ".html.gz");
    static string MetaFile(string page) => Path.Combine(Folder, Safe(page) + ".meta.json");
    static string Safe(string page) => string.Concat(page.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'));
    public static string UrlOf(string page) => $"{Host}/us/{page}";

    /// <summary>A saved page's record, or null when there is none (or it cannot be read just now).</summary>
    public static PageMeta? MetaOf(string page)
    {
        try { return File.Exists(MetaFile(page)) ? JsonSerializer.Deserialize<PageMeta>(File.ReadAllText(MetaFile(page))) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A saved page's HTML, or null when there is none.</summary>
    public static string? ReadPage(string page)
    {
        try
        {
            if (!File.Exists(PageFile(page))) return null;
            using var gz = new GZipStream(File.OpenRead(PageFile(page)), CompressionMode.Decompress);
            using var reader = new StreamReader(gz, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The class pages the saved index links to its Modifiers Calc (in the index's order), or an empty list with no saved index.</summary>
    public static List<string> ClassPages() => ReadPage(IndexPage) is { } html ? Poe2DbPages.ClassPageLinks(html) : [];

    /// <summary>The remembered stop still in force, or null.</summary>
    public static StopNote? StopInForce() => StopInForce(out _);

    /// <summary>The remembered stop still in force, or null; ignored: why a note in stopped.json is not honoured (a start in the future - a clock set
    /// back - or a wait over MaxWait), else null.</summary>
    public static StopNote? StopInForce(out string? ignored)
    {
        ignored = null;
        try
        {
            if (!File.Exists(StopFile) || JsonSerializer.Deserialize<StopNote>(File.ReadAllText(StopFile)) is not { } n) return null;
            var now = DateTime.UtcNow;
            if (n.AtUtc > now + TimeSpan.FromMinutes(5)) { ignored = $"stopped.json ignored: its stop is dated {Stamp(n.AtUtc)}, in the future"; return null; }
            if (n.UntilUtc - n.AtUtc > MaxWait + TimeSpan.FromMinutes(1))
            {
                ignored = $"stopped.json ignored: its wait, to {Stamp(n.UntilUtc)}, is over {MaxWait.TotalDays:0} days";
                return null;
            }
            return n.UntilUtc > now ? n : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentOutOfRangeException) { return null; }
    }

    static string Stamp(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// One run: the index, then each class page the index links, one request at a time (robots.txt first, before the run's first page request); a page
    /// checked within maxAge is skipped. Not run while a remembered stop is in force or another process crawls (Skipped says which). Lines go to line
    /// (the command line) and log.txt. Never throws but for the caller's cancel. ageOf (round 116): a class page's own age instead of maxAge (ModWeights'
    /// pages with no estimate yet, weights-unestimated-daily); the index keeps maxAge.
    /// </summary>
    public static async Task<CrawlResult> CrawlAsync(TimeSpan maxAge, int cap = CapPerRun, Action<string>? line = null, CancellationToken ct = default,
        Func<string, TimeSpan>? ageOf = null)
    {
        var r = new CrawlResult();
        var sw = Stopwatch.StartNew();
        void Say(string s) { r.Lines.Add(s); line?.Invoke(s); Log.Detail("poe2db: " + s); }
        await OneRun.WaitAsync(ct);
        FileStream? held = null;
        try
        {
            try { Directory.CreateDirectory(Folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { r.Skipped = $"{Folder} not made ({ex.Message.TrimEnd('.')})"; return r; }
            var stop = StopInForce(out var ignored);
            if (ignored != null) Say(ignored);
            if (stop != null)
            {
                r.Skipped = $"not asked until {Stamp(stop.UntilUtc)} (stopped {Stamp(stop.AtUtc)}: {stop.Reason})";
                return r;
            }
            try { held = new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException) { r.Skipped = "another process is crawling poe2db (data/cache/poe2db/crawl.lock held) - this run skipped"; return r; }
            catch (UnauthorizedAccessException ex) { r.Skipped = $"crawl.lock not taken ({ex.Message.TrimEnd('.')})"; return r; }

            var gate = new RobotsGate();
            if (!await PageAsync(IndexPage, maxAge, gate, html => Poe2DbPages.ClassPageLinks(html).Count > 0, cap, r, Say, ct)) return r;
            r.ClassPages = ClassPages();
            if (r.ClassPages.Count == 0) { Stop(r, Say, "the saved index links no class page", null, RefusedWait); return r; }
            foreach (var page in r.ClassPages)
                if (!await PageAsync(page, ageOf?.Invoke(page) ?? maxAge, gate, Poe2DbPages.HasModsView, cap, r, Say, ct)) return r;
            return r;
        }
        finally
        {
            held?.Dispose();
            r.Elapsed = sw.Elapsed;
            Log.Info(r.Summary);
            OneRun.Release();
        }
    }

    /// <summary>
    /// The run stopped: said, and remembered (stopped.json). The wait is the kind's (24 h after a refusal, 1 h after trouble); a longer Retry-After
    /// lengthens it, never shortens it, up to MaxWait.
    /// CLAUDE-CHOICE(poe2db-retry-after-cap): a Retry-After counts up to 7 days, and stopped.json with a longer wait (or a stop dated in the future) is
    /// ignored and said | IMPLIES: no answer and no clock change can block the crawler for longer than a week; a site that asks for longer is asked
    /// again after 7 days, once, and stops again if it still refuses.
    /// </summary>
    static void Stop(CrawlResult r, Action<string> say, string why, TimeSpan? retryAfter, TimeSpan wait)
    {
        var now = DateTime.UtcNow;
        var asked = retryAfter is { } ra && ra > TimeSpan.Zero ? (ra < MaxWait ? ra : MaxWait) : TimeSpan.Zero;
        var until = now + (asked > wait ? asked : wait);
        r.Stopped = $"{why} - the run stops, the copies kept; not asked again before {Stamp(until)}";
        say(r.Stopped);
        try { File.WriteAllText(StopFile, JsonSerializer.Serialize(new StopNote(why, now, until))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"poe2db: {StopFile} not written ({ex.Message})"); }
    }

    sealed class RobotsGate { public Robots.Rules? Rules; }

    /// <summary>One page: skipped when fresh, else asked and saved when its answer is usable. False stops the run (r.Stopped says why).</summary>
    static async Task<bool> PageAsync(string page, TimeSpan maxAge, RobotsGate gate, Func<string, bool> usable, int cap, CrawlResult r,
        Action<string> say, CancellationToken ct)
    {
        var meta = MetaOf(page);
        if (meta != null && meta.CheckedUtc > DateTime.UtcNow - maxAge) { r.Fresh++; return true; }
        var path = $"/us/{page}";
        if (r.Requests >= cap) { r.Stopped = $"the cap of {cap} requests a run reached - the next run goes on from {page}"; say(r.Stopped); return false; }
        // robots.txt: asked once a run, before the run's first page request (none when every page is fresh), as the rules must be today's.
        // CLAUDE-CHOICE(poe2db-robots-each-run): robots.txt is read again at each run that asks a page, never cached; a 4xx answer means no rules (the
        // standard's "allow"), a 5xx or no answer stops the run | IMPLIES: one extra small request a run; a rule poe2db adds is obeyed from the next run.
        if (gate.Rules is null)
        {
            var robots = await GetAsync("/robots.txt", null, r, say, ct);
            if (r.Stopped != null) return false;
            if (robots is null) return false;
            if (robots.Status == HttpStatusCode.OK) gate.Rules = Robots.Parse(robots.Body ?? "", UserAgent);
            else if ((int)robots.Status is >= 400 and < 500) { gate.Rules = Robots.Parse("", UserAgent); say($"robots.txt: HTTP {(int)robots.Status} - no rules"); }
            else { Stop(r, say, $"robots.txt: HTTP {(int)robots.Status}", null, TroubleWait); return false; }
        }
        var now = DateTime.UtcNow;
        if (!gate.Rules.Allowed(path))
        {
            say($"{page}: not asked (robots.txt disallows {path})");
            WriteMeta(page, (meta ?? new PageMeta(UrlOf(page), default, now, "", "", 0, -1)) with { CheckedUtc = now, Status = -1 });
            r.Disallowed++;
            return true;
        }
        var answer = await GetAsync(path, meta, r, say, ct, gate.Rules.CrawlDelay);
        if (r.Stopped != null || answer is null) return false;
        now = DateTime.UtcNow;
        if (answer.Status == HttpStatusCode.NotModified && meta != null)
        {
            WriteMeta(page, meta with { CheckedUtc = now, Status = 304, ETag = answer.ETag ?? meta.ETag, LastModified = answer.LastModified ?? meta.LastModified });
            r.NotModified++;
            return true;
        }
        if (answer.Status != HttpStatusCode.OK || answer.Body is null)
        {
            // A 3xx (not followed) or a 4xx: checked, so it is not asked again before its age; the old copy stays.
            say($"{page}: HTTP {(int)answer.Status}{(answer.Location is { } loc ? $" to {loc} (not followed)" : "")} - " +
                (meta is { FetchedUtc.Ticks: > 0 } ? "the copy from " + meta.FetchedUtc.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + " kept" : "no copy"));
            WriteMeta(page, (meta ?? new PageMeta(UrlOf(page), default, now, "", "", 0, 0)) with { CheckedUtc = now, Status = (int)answer.Status });
            r.Failed++;
            return true;
        }
        if (!usable(answer.Body))
        {
            // CLAUDE-CHOICE(poe2db-unusable-stops): a 200 answer without what the page always holds (the index's class links, a class page's ModsView)
            // stops the run as a refusal does | IMPLIES: a changed site or an unrecognised block page costs one request, never 80.
            var why = $"{page}: the answer ({answer.Body.Length:N0} chars) does not hold the page's data" +
                      (ChallengeSign(answer.Body) is { } sign ? $", a bot check (\"{sign}\" in it; nothing is tried around it)" : "") + "; kept in _stopped.html.gz";
            KeepStopped(path, answer.Body);
            Stop(r, say, why, null, RefusedWait);
            return false;
        }
        var tmp = $"{PageFile(page)}.{Environment.ProcessId}.tmp";
        try
        {
            await using (var fs = File.Create(tmp))
            await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
                await gz.WriteAsync(Encoding.UTF8.GetBytes(answer.Body), ct);
            File.Move(tmp, PageFile(page), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            say($"{page}: not saved ({ex.Message.TrimEnd('.')})");
            r.Failed++;
            return true;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception dx) when (dx is IOException or UnauthorizedAccessException) { }
        }
        WriteMeta(page, new PageMeta(UrlOf(page), now, now, answer.ETag ?? "", answer.LastModified ?? "", answer.Bytes, 200));
        r.Written++;
        return true;
    }

    static void WriteMeta(string page, PageMeta meta)
    {
        try { File.WriteAllText(MetaFile(page), JsonSerializer.Serialize(meta)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"poe2db: {MetaFile(page)} not written ({ex.Message})"); }
    }

    sealed record Answer(HttpStatusCode Status, string? Body, long Bytes, string? ETag, string? LastModified, string? Location);

    /// <summary>The last request's time across processes: the later of this process's and last-request.txt's.</summary>
    static DateTime _lastAnswerUtc = DateTime.MinValue;
    static DateTime LastAnswerUtc()
    {
        var last = _lastAnswerUtc;
        try
        {
            if (File.Exists(LastRequestFile) && long.TryParse(File.ReadAllText(LastRequestFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
                && ticks > last.Ticks && ticks <= DateTime.MaxValue.Ticks)
                last = new DateTime(ticks, DateTimeKind.Utc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return last;
    }

    static void MarkAnswer()
    {
        _lastAnswerUtc = DateTime.UtcNow;
        try { File.WriteAllText(LastRequestFile, _lastAnswerUtc.Ticks.ToString(CultureInfo.InvariantCulture)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>One request, after the pace since the last answer (any process). A refusal, a 5xx, a timeout or a network error stops the run
    /// (r.Stopped) and returns null.</summary>
    static async Task<Answer?> GetAsync(string path, PageMeta? meta, CrawlResult r, Action<string> say, CancellationToken ct, TimeSpan? crawlDelay = null)
    {
        var pace = crawlDelay is { } cd && cd > Pace ? cd : Pace;
        var wait = LastAnswerUtc() + pace - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait < pace ? wait : pace, ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, Host + path);
        if (meta is { ETag.Length: > 0 }) req.Headers.TryAddWithoutValidation("If-None-Match", meta.ETag);
        if (meta is { LastModified.Length: > 0 }) req.Headers.TryAddWithoutValidation("If-Modified-Since", meta.LastModified);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(PageTimeout);
        var sw = Stopwatch.StartNew();
        r.Requests++;
        try
        {
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var wire = await resp.Content.ReadAsByteArrayAsync(limit.Token);
            r.Bytes += wire.Length;
            var body = Decode(wire, resp.Content.Headers.ContentEncoding);
            var etag = resp.Headers.ETag?.ToString();
            var lastModified = resp.Content.Headers.LastModified?.ToString("R", CultureInfo.InvariantCulture);
            say($"GET {path}: HTTP {(int)resp.StatusCode}, {wire.Length:N0} bytes over the wire ({Encoding.UTF8.GetByteCount(body):N0} unpacked), {sw.ElapsedMilliseconds} ms");
            var retryAfter = resp.Headers.RetryAfter is { } ra ? ra.Delta ?? (ra.Date is { } d ? d - DateTimeOffset.UtcNow : null) : null;
            var code = (int)resp.StatusCode;
            var sign = ChallengeSign(body);
            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests || code >= 500 && sign != null)
            {
                KeepStopped(path, body);
                Stop(r, say, $"{path}: HTTP {code}" + (sign != null ? $", a bot check (\"{sign}\" in the answer)" : "") +
                             (retryAfter is { } w ? $", Retry-After {w.TotalSeconds:0} s" : "") + " - nothing is tried around it", retryAfter, RefusedWait);
                return null;
            }
            if (code >= 500)
            {
                Stop(r, say, $"{path}: HTTP {code}" + (retryAfter is { } w ? $", Retry-After {w.TotalSeconds:0} s" : ""), retryAfter, TroubleWait);
                return null;
            }
            return new Answer(resp.StatusCode, body, wire.Length, etag, lastModified, resp.Headers.Location?.ToString());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Stop(r, say, $"GET {path}: no answer within {PageTimeout.TotalSeconds:0} s", null, TroubleWait);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
        {
            Stop(r, say, $"GET {path}: {ex.GetType().Name}: {ex.Message.TrimEnd('.')}", null, TroubleWait);
            return null;
        }
        finally { MarkAnswer(); }
    }

    /// <summary>The answer's text, unpacked by its Content-Encoding (gzip or br, the two asked for).</summary>
    static string Decode(byte[] wire, ICollection<string> encodings)
    {
        if (encodings.Count == 0) return Encoding.UTF8.GetString(wire);
        Stream s = new MemoryStream(wire);
        foreach (var enc in encodings.Reverse())
            s = enc.ToLowerInvariant() switch
            {
                "gzip" => new GZipStream(s, CompressionMode.Decompress),
                "br" => new BrotliStream(s, CompressionMode.Decompress),
                "identity" => s,
                _ => throw new InvalidDataException($"an encoding not asked for: {enc}"),
            };
        using var reader = new StreamReader(s, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// A challenge / captcha page's sign in an answer, or null. Read in an answer that lacks the page's data, or with a 403 / 429 / 5xx, never in a good
    /// page: VERIFIED 12-06, the Quivers page (HTTP 200, 231,307 bytes) holds "turnstile" in its own content (a unique quiver's art,
    /// PerandusTurnstile.webp), and stopped the first full read on it.
    /// </summary>
    static string? ChallengeSign(string body)
    {
        string[] signs = ["challenge-platform", "cf_chl", "cf-chl", "captcha", "<title>Just a moment", "Attention Required", "turnstile"];
        return signs.FirstOrDefault(s => body.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The answer that stopped a run, kept whole (data/cache/poe2db/_stopped.html.gz) so what came back can be read.</summary>
    static void KeepStopped(string path, string body)
    {
        try
        {
            using var gz = new GZipStream(File.Create(Path.Combine(Folder, "_stopped.html.gz")), CompressionLevel.Optimal);
            gz.Write(Encoding.UTF8.GetBytes($"<!-- {Host}{path} at {DateTime.UtcNow:u} -->\n{body}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>robots.txt's rules for this agent (RFC 9309): the group naming its product token, else the "*" group; Allow / Disallow with * and $, the
    /// longest match winning (Allow on a tie); Crawl-delay kept.</summary>
    public static class Robots
    {
        public sealed record Rules(Func<string, bool> Allowed, TimeSpan? CrawlDelay);

        public static Rules Parse(string text, string agent)
        {
            var groups = new List<(List<string> Agents, List<(bool Allow, string Pattern)> Rules, double? Delay)>();
            var current = -1;
            var lastWasAgent = false;
            foreach (var raw in text.Split('\n'))
            {
                var s = raw.Split('#')[0].Trim();
                var colon = s.IndexOf(':');
                if (colon < 0) continue;
                var key = s[..colon].Trim().ToLowerInvariant();
                var value = s[(colon + 1)..].Trim();
                if (key == "user-agent")
                {
                    if (!lastWasAgent || current < 0) { groups.Add(([], [], null)); current = groups.Count - 1; }
                    groups[current].Agents.Add(value.ToLowerInvariant());
                    lastWasAgent = true;
                    continue;
                }
                lastWasAgent = false;
                if (current < 0) continue;
                if (key is "allow" or "disallow" && value.Length > 0) groups[current].Rules.Add((key == "allow", value));
                else if (key == "crawl-delay" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var secs) && secs is > 0 and < 3600)
                    groups[current] = groups[current] with { Delay = secs };
            }
            var token = agent.Split('/')[0].ToLowerInvariant();
            var mine = groups.FirstOrDefault(g => g.Agents.Contains(token));
            if (mine.Rules is null) mine = groups.FirstOrDefault(g => g.Agents.Contains("*"));
            var rules = mine.Rules ?? [];
            return new Rules(path =>
            {
                var best = rules.Where(x => Matches(x.Pattern, path)).OrderByDescending(x => x.Pattern.Length).ThenByDescending(x => x.Allow)
                                .Select(x => (bool?)x.Allow).FirstOrDefault();
                return best ?? true;
            }, mine.Delay is { } dl ? TimeSpan.FromSeconds(dl) : null);
        }

        static bool Matches(string pattern, string path)
        {
            var end = pattern.EndsWith('$');
            var rx = "^" + string.Join(".*", (end ? pattern[..^1] : pattern).Split('*').Select(Regex.Escape)) + (end ? "$" : "");
            return Regex.IsMatch(path, rx);
        }
    }
}
