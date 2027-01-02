using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.Net;

public sealed record SearchResult(string Id, int Total, List<string> Ids)
{
    /// <summary>Round 150: the site's own "complexity" of the answered search (null when it gave none).</summary>
    public int? Complexity { get; init; }
}

/// <summary>Round 150: his trade site sign-in as a Cookie header's text and the client that sends it (LiveSearchService.SignedAsync) - sent to
/// pathofexile.com only, never written anywhere.</summary>
public sealed record SignedSend(string Session, HttpClient Client);

public sealed class TradeException(string message) : Exception(message);

/// <summary>
/// The PoE2 trade site (pathofexile.com/trade2): the same search and fetch its web page uses. Dillon 12-05 20:37: "yeah it absolutely
/// can use the trade site search and it should do so." Every request goes through the guard.
/// </summary>
public sealed class TradeClient(RequestGuard guard)
{
    const string Site = "https://www.pathofexile.com";

    /// <summary>The site's lookup data - leagues, stats, static, items, filters - cached on disk (12 hours unless maxAge says otherwise).</summary>
    public async Task<JsonDocument> DataAsync(string kind, CancellationToken ct = default, TimeSpan? maxAge = null)
    {
        var file = Paths.EnsureParent(Paths.Data("cache", $"trade-{kind}.json"));
        // N1 (CHK3): a cache copy that does not read (cut short, a stray byte) counts as no copy - the site is asked, as when there is none.
        if (File.Exists(file) && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow - (maxAge ?? TimeSpan.FromHours(12)) && await ReadCacheAsync(file, kind, ct) is { } fresh)
            return fresh;
        try
        {
            var (doc, notWritten) = await FetchAsync(kind, file, ct);
            if (notWritten != null) Log.Warn($"trade data/{kind}: the answer is used but its cache file {file} was not written ({notWritten}).");
            return doc;
        }
        // An answer that never came (HttpClient's own timeout, not the caller's cancel) falls back the same way as a refused connection (T 12-06, as
        // ExchangeClient.RecentAsync does): a network that hangs at the app's start no longer stops the start when a copy is on disk.
        catch (Exception ex) when ((ex is TradeException or HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested) && File.Exists(file))
        {
            // A copy that does not read either: the failure stands, as with no copy.
            if (await ReadCacheAsync(file, kind, ct) is not { } cached) throw;
            Log.Warn($"trade data/{kind} not refreshed ({ex.Message}); using the copy from {File.GetLastWriteTime(file):g}.");
            return cached;
        }
    }

    /// <summary>
    /// One request for a data list, its answer written over the cache copy (DataAsync's request, without its fall-back to the copy). NotWritten: why the
    /// cache file was not written (null when it was) - the answer is still returned. usable (the release-day re-read): the answer read by its real
    /// reader, a count of what it holds; 0 (or a reader that throws on its shape) throws TradeException "the answer read as 0 ..." before anything is
    /// written.
    /// </summary>
    async Task<(JsonDocument Doc, string? NotWritten)> FetchAsync(string kind, string file, CancellationToken ct, Func<JsonDocument, int>? usable = null,
        string things = "")
    {
        using var resp = await guard.SendAsync(Policies.TradeData, () => new HttpRequestMessage(HttpMethod.Get, $"{Site}/api/trade2/data/{kind}"), ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new TradeException($"trade data/{kind}: HTTP {(int)resp.StatusCode}");
        var doc = Parse(text, $"data/{kind}", resp);
        if (usable != null)
        {
            int count;
            try { count = usable(doc); }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or JsonException or FormatException) { count = 0; }
            if (count <= 0)
            {
                doc.Dispose();
                throw new TradeException($"the answer read as 0 {things}");
            }
        }
        // R7 (the T1b review): a cache file that cannot be written (locked, no access) does not lose the answer - it is used, the write logged.
        // N1 (CHK3): written whole through a file of its own, then moved over the copy, and never cancelled part way (the caller's time limit counts
        // for the request only) - a cache copy is never left cut short.
        var tmp = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            await File.WriteAllTextAsync(tmp, text, CancellationToken.None);
            File.Move(tmp, file, true);
            return (doc, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (Exception) { }
            return (doc, ex.Message);
        }
    }

    /// <summary>
    /// The release-day re-read (SourceRefresh): one request for a data list (stats, items ...), whatever its copy's age, the answer written over the copy
    /// only when its reader finds more than 0 things in it (usable: the count; things: their word, "stats"). Null when the copy was replaced, else why
    /// not - the copy in the data folder is then left as it was ("the answer read as 0 stats", "could not write &lt;file&gt;: ..."). Never falls back and never
    /// logs: the caller says so in one line. The caller's cancel (its time limit) is thrown.
    /// CLAUDE-CHOICE(refresh-usable-count): a refreshed list replaces its copy only when its own reader (StatIndex.Parse, TradeItemList.From) finds more
    /// than 0 entries in it | IMPLIES: an empty or wrongly shaped answer from a busy site never replaces a good copy; a list the site really emptied is
    /// never taken by the re-read.
    /// </summary>
    public async Task<string?> RefreshDataAsync(string kind, Func<JsonDocument, int> usable, string things, CancellationToken ct = default)
    {
        var file = Paths.EnsureParent(Paths.Data("cache", $"trade-{kind}.json"));
        try
        {
            var (doc, notWritten) = await FetchAsync(kind, file, ct, usable, things);
            doc.Dispose();
            return notWritten is null ? null : $"could not write {file}: {notWritten.TrimEnd('.')}";
        }
        catch (Exception ex) when (ex is TradeException or HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            return ex.Message;
        }
    }

    /// <summary>The cache copy of a data list, or null (logged) when it cannot be read or is not JSON.</summary>
    static async Task<JsonDocument?> ReadCacheAsync(string file, string kind, CancellationToken ct)
    {
        try { return JsonDocument.Parse(await File.ReadAllTextAsync(file, ct)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"trade data/{kind}: its cache copy {file} does not read ({ex.Message}); treated as no copy.");
            return null;
        }
    }

    /// <summary>The PoE2 leagues the trade site lists. Kept for an hour at most, so a new league shows up soon after it starts
    /// (Dillon 12-05 21:23: "it's going to change the second the new league comes out"); force = ask the site now.</summary>
    public async Task<List<string>> LeaguesAsync(CancellationToken ct = default, bool force = false)
    {
        using var doc = await DataAsync("leagues", ct, force ? TimeSpan.Zero : TimeSpan.FromHours(1));
        return doc.RootElement.GetProperty("result").EnumerateArray()
            .Where(l => J.Str(l, "realm") == "poe2")
            .Select(l => J.Str(l, "id")).Where(id => id.Length > 0).ToList();
    }

    /// <summary>A search; with `signed`, sent as him (his session, as the site's own page sends it when he is signed in) - round 150: the site takes
    /// bigger searches then ("Query is too complex ... Logging in will increase this limit").</summary>
    public async Task<SearchResult> SearchAsync(string league, JsonObject query, CancellationToken ct = default, SignedSend? signed = null)
    {
        var body = query.ToJsonString();
        var url = $"{Site}/api/trade2/search/poe2/{Uri.EscapeDataString(league)}";
        HttpRequestMessage Make()
        {
            var m = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (signed is not null)
            {
                m.Headers.Add("Cookie", signed.Session);
                m.Headers.Add("Origin", Site);
                m.Headers.Add("X-Requested-With", "XMLHttpRequest");
                m.Headers.Referrer = new Uri($"{Site}/trade2");
            }
            return m;
        }
        using var resp = await guard.SendAsync(Policies.Search, Make, ct, signed?.Client);
        var text = await resp.Content.ReadAsStringAsync(ct);
        using var doc = Parse(text, "search", resp);
        var root = doc.RootElement;
        // Round 46: the search's size in filters, and the site's own "complexity" of an answered search (its limit is lower when not signed in - the
        // "Query is too complex ... Logging in will increase this limit" Dillon met 12-15), so the limit can be read off the log.
        string Size()
        {
            var groups = query["query"]?["stats"] as JsonArray;
            return groups is null ? "no stat groups" : string.Join(", ", groups.Select(g => $"{g?["type"]} {(g?["filters"] as JsonArray)?.Count ?? 0}"));
        }
        if (root.TryGetProperty("error", out var err))
        {
            Log.Detail($"trade search refused: {J.Str(err, "message")} - its stat groups: {Size()}{(signed is null ? "" : " (sent signed in)")}");
            throw new TradeException($"trade search: {J.Str(err, "message")} (HTTP {(int)resp.StatusCode})");
        }
        if (!resp.IsSuccessStatusCode) throw new TradeException($"trade search: HTTP {(int)resp.StatusCode}");
        int? complexity = null;
        if (root.TryGetProperty("complexity", out var cx) && cx.ValueKind == JsonValueKind.Number)
        {
            Log.Detail($"trade search complexity {cx.GetRawText()} - its stat groups: {Size()}{(signed is null ? "" : " (sent signed in)")}");
            if (cx.TryGetInt32(out var n)) complexity = n;
        }
        var ids = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Array
            ? r.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
            : [];
        return new SearchResult(J.Str(root, "id"), J.Int(root, "total"), ids) { Complexity = complexity };
    }

    /// <summary>The listings behind a search's ids, ten to a request (the site's maximum).</summary>
    public async Task<List<Listing>> FetchAsync(SearchResult search, IEnumerable<string> ids, CancellationToken ct = default)
    {
        var all = new List<Listing>();
        foreach (var chunk in ids.Chunk(10))
        {
            using var resp = await guard.SendAsync(Policies.Fetch,
                () => new HttpRequestMessage(HttpMethod.Get, $"{Site}/api/trade2/fetch/{string.Join(",", chunk)}?query={search.Id}"), ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode) throw new TradeException($"trade fetch: HTTP {(int)resp.StatusCode}");
            RawDump.Save("fetch", text); // only when POE2PT_RAW_DUMP names a folder
            using var doc = Parse(text, "fetch", resp);
            if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array) continue;
            foreach (var r in result.EnumerateArray())
                if (r.ValueKind == JsonValueKind.Object && Listing.Parse(r) is { } listing) all.Add(listing);
        }
        return all;
    }

    static JsonDocument Parse(string text, string what, HttpResponseMessage resp)
    {
        try { return JsonDocument.Parse(text); }
        catch (JsonException) { throw new TradeException($"trade {what}: HTTP {(int)resp.StatusCode}, not JSON (the site may be down or asking for a browser check)"); }
    }
}
