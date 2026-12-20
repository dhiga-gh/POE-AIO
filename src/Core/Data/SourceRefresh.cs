using System.Globalization;
using System.Text.Json;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>
/// The release-day re-read's other sources (the command line's game-data; Dillon 12-06 10:04: "on release day we're going to probably spend an hour like
/// running this"): RePoE's two files (base_items, mods), Path of Building 2's unique files and the trade site's stats and items lists, asked for again
/// whatever their copies' age.
/// CLAUDE-CHOICE(re-read-refreshes-sources): the release-day re-read run also asks RePoE's two files, Path of Building 2's unique files (a listing, one
/// request a file and the licence) and the trade site's stats and items lists again (maxAge 0, one request each otherwise) | IMPLIES: the 7-day RePoE
/// and Path of Building 2 caches do not hold yesterday's data through launch (the uniques build reads his Path of Building 2 first when one is found).
/// Offline, or when a site refuses, each source that was not refreshed keeps its copy in data/cache and says so in one line; the run goes on - nothing
/// here throws but the caller's own cancel.
/// </summary>
public static class SourceRefresh
{
    /// <summary>One source's outcome: its name, whether a new copy was written, and the line that says so.</summary>
    public sealed record Outcome(string Source, bool Refreshed, string Line);

    /// <summary>
    /// CLAUDE-CHOICE(refresh-time-limit): each source gets 30 s from its request to its copy written (a guard waiting for room counts in it) | IMPLIES: a
    /// site that hangs costs the re-read at most 2 minutes, then "no answer within 30 s" and the cached copy stands; a slow line that needs longer for
    /// RePoE's 9 MB mods file keeps the cached copy until a later re-read.
    /// </summary>
    public static readonly TimeSpan PerSource = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The five sources, one request each (Path of Building 2's unique files: a listing, one a file and the licence), one after another (RePoE through the guard's web policy, the trade site through its trade-data policy).
    /// askTrade false: the trade site's two lists are not asked (one line says why: tradeSkipped). Never throws for a site's sake; the caller's cancel
    /// stops it.
    /// </summary>
    public static async Task<List<Outcome>> AllAsync(RequestGuard guard, TradeClient trade, bool askTrade = true, string tradeSkipped = "",
        CancellationToken ct = default, TimeSpan? poe2dbAge = null)
    {
        var list = new List<Outcome>
        {
            await Guarded("RePoE base_items.min.json", ItemNames.CacheFile, guard, Policies.Web, ct, t => RePoEAsync(guard, "RePoE base_items.min.json",
                ItemNames.Url, ItemNames.CacheFile, "bases", async (f, c) => (await ItemNames.ReadAsync(f, c, useArt: false)).Count, t)),
            await Guarded("RePoE mods.min.json", ModsFile, guard, Policies.Web, ct, t => RePoEAsync(guard, "RePoE mods.min.json", ModTiers.Url, ModsFile,
                "modifiers", async (f, c) =>
                {
                    // N2 (the P3 re-check): the mod tables keep only mods with a trade id, so with no trade-stats copy a good answer would read as 0 -
                    // then the file's own modifier entries are counted.
                    // CLAUDE-CHOICE(mods-check-without-stats): with no data/cache/trade-stats.json, a new RePoE mods file counts as usable when it holds
                    // more than 0 entries with a "domain" | IMPLIES: on a first run with no stats copy, the mods file is taken on its shape alone.
                    if (StatIndex.FromFile(Paths.Data("cache", "trade-stats.json")) is not { } stats) return await ModEntriesAsync(f, c);
                    var tiers = await ModTiers.ReadAsync(f, stats, c);
                    return tiers.Count + tiers.CatalogueCount;
                }, t)),
            // Path of Building 2's unique files (his yes, T16 12-06): the folder listed and every file fetched again (one listing, one request a file and
            // the licence, through the guard's web policy as RePoE's), moved over data/cache/pob2-uniques only when they read as more than 0 uniques.
            await Guarded(Pob2Source, Pob2Uniques.ListFile, guard, Policies.Web, ct, t => Pob2Async(guard, t)),
        };
        if (!askTrade)
        {
            list.Add(new Outcome("trade site's lists", false, $"trade site's lists: not asked - {tradeSkipped}"));
            list.Add(await GameFiles.ModWeights.RefreshOutcomeAsync(ct, poe2dbAge)); // poe2db.tw's pages, last (about 5 minutes; ModWeights, Poe2DbSite)
            return list;
        }
        list.Add(await Guarded("trade site's stats list", TradeFile("stats"), guard, Policies.TradeData, ct,
            t => TradeAsync(trade, "stats", "stats", doc => StatIndex.Parse(doc).Count, t)));
        list.Add(await Guarded("trade site's items list", TradeFile("items"), guard, Policies.TradeData, ct,
            t => TradeAsync(trade, "items", "base types", doc => TradeItemList.From(doc, DateTime.Now).Types.Count, t)));
        list.Add(await GameFiles.ModWeights.RefreshOutcomeAsync(ct, poe2dbAge)); // poe2db.tw's pages, last (about 5 minutes; ModWeights, Poe2DbSite)
        return list;
    }

    static string ModsFile => Paths.Data("cache", "repoe-mods.min.json");

    const string Pob2Source = "Path of Building 2's unique files";

    static async Task<Outcome> Pob2Async(RequestGuard guard, CancellationToken ct)
    {
        var f = await Pob2Uniques.FetchAsync(guard, ct);
        return f.Ok
            ? new Outcome(Pob2Source, true, $"{Pob2Source}: refreshed ({f.Uniques.ToString("N0", CultureInfo.InvariantCulture)} uniques in {f.Files} files, " +
                                            $"{f.Bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes, {f.Requests} requests" + (f.Why.Length > 0 ? $"; {f.Why}" : "") + ")")
            : new Outcome(Pob2Source, false, NotRefreshed(Pob2Source, Pob2Uniques.ListFile, $"{f.Why.TrimEnd('.')}, {f.Requests} requests"));
    }

    /// <summary>RePoE's mods file's own entries: the root's members that are objects with a "domain" (throws when the root is not an object).</summary>
    static async Task<int> ModEntriesAsync(string file, CancellationToken ct)
    {
        await using var stream = File.OpenRead(file);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.EnumerateObject().Count(p => p.Value.ValueKind == JsonValueKind.Object && J.Str(p.Value, "domain").Length > 0);
    }
    static string TradeFile(string kind) => Paths.Data("cache", $"trade-{kind}.json");

    /// <summary>
    /// One source under its time limit (PerSource), with a lockout the guard holds (guard.json: an earlier 429 or the site's own penalty) said at once
    /// instead of waited out, and anything unexpected said in its line instead of stopping the re-read.
    /// CLAUDE-CHOICE(refresh-lockout-said): a policy the guard holds locked is not asked and its line says until when | IMPLIES: the re-read never waits
    /// out a lockout in silence; the source is asked at the next re-read.
    /// </summary>
    static async Task<Outcome> Guarded(string source, string file, RequestGuard guard, string policy, CancellationToken ct,
        Func<CancellationToken, Task<Outcome>> work)
    {
        if (guard.Status().FirstOrDefault(p => p.Policy == policy)?.LockedUntilUtc is { } until && until > DateTime.UtcNow)
            return new Outcome(source, false, NotRefreshed(source, file,
                $"{(policy == Policies.TradeData ? "the trade site's" : "the guard's " + policy)} lockout until {until.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}"));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(PerSource);
        try { return await work(limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new Outcome(source, false, NotRefreshed(source, file, $"no answer within {PerSource.TotalSeconds:0} s"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Outcome(source, false, NotRefreshed(source, file, $"{ex.GetType().Name}: {ex.Message}"));
        }
    }

    /// <summary>
    /// One RePoE file asked for again: written through a file of this process's own, read by its real reader (count: what it holds - bases, modifiers),
    /// and moved over the copy only when that is more than 0 - a half, empty or wrongly shaped answer never replaces a good copy.
    /// CLAUDE-CHOICE(refresh-usable-count) as the trade site's lists (TradeClient.RefreshDataAsync) | IMPLIES: the same for RePoE's two files.
    /// </summary>
    static async Task<Outcome> RePoEAsync(RequestGuard guard, string source, string url, string file, string things,
        Func<string, CancellationToken, Task<int>> count, CancellationToken ct)
    {
        Paths.EnsureParent(file);
        var tmp = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            using (var resp = await guard.SendAsync(Policies.Web, () => new HttpRequestMessage(HttpMethod.Get, url), ct))
            {
                if (!resp.IsSuccessStatusCode) return new Outcome(source, false, NotRefreshed(source, file, $"HTTP {(int)resp.StatusCode}"));
                try
                {
                    await using var fs = File.Create(tmp);
                    await resp.Content.CopyToAsync(fs, ct);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && !IsNetwork(ex))
                {
                    return new Outcome(source, false, NotRefreshed(source, file, $"could not write {tmp}: {ex.Message.TrimEnd('.')}"));
                }
            }
            int n;
            try { n = await count(tmp, ct); }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { n = 0; }
            if (n <= 0) return new Outcome(source, false, NotRefreshed(source, file, $"the answer read as 0 {things}"));
            try { File.Move(tmp, file, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new Outcome(source, false, NotRefreshed(source, file, $"could not write {file}: {ex.Message.TrimEnd('.')}"));
            }
            return new Outcome(source, true, $"{source}: refreshed ({n.ToString("N0", CultureInfo.InvariantCulture)} {things}{Size(file)})");
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is IOException && IsNetwork(ex))
        {
            return new Outcome(source, false, NotRefreshed(source, file, ex.Message));
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception dx) when (dx is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>An IOException the connection raised while the answer was read (a reset), not one from the disk.</summary>
    static bool IsNetwork(Exception ex) => ex.InnerException is System.Net.Sockets.SocketException || ex is HttpIOException;

    static async Task<Outcome> TradeAsync(TradeClient trade, string kind, string things, Func<JsonDocument, int> usable, CancellationToken ct)
    {
        var source = $"trade site's {kind} list";
        var file = TradeFile(kind);
        return await trade.RefreshDataAsync(kind, usable, things, ct) is { } why
            ? new Outcome(source, false, NotRefreshed(source, file, why))
            : new Outcome(source, true, $"{source}: refreshed" + (Size(file) is { Length: > 0 } size ? $" ({size.TrimStart(',', ' ')})" : ""));
    }

    /// <summary>", 3,116,877 bytes" - or nothing when the file cannot be looked at just now (never stops the re-read).</summary>
    static string Size(string file)
    {
        try { return File.Exists(file) ? $", {new FileInfo(file).Length.ToString("N0", CultureInfo.InvariantCulture)} bytes" : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    static string NotRefreshed(string source, string file, string why)
    {
        string kept;
        try
        {
            kept = File.Exists(file) ? $"the cached copy from {File.GetLastWriteTime(file).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)} kept"
                                     : "no cached copy; the learned check goes without it";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept = "the cached copy kept"; }
        return $"{source}: not refreshed ({why.TrimEnd('.')}) - {kept}";
    }
}
