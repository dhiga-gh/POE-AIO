using System.Text.Json;

namespace PoE2PriceTool.Net;

public sealed record Market(string League, string A, string B, double VolumeA, double VolumeB);

public sealed record HourDigest(long HourUnix, List<Market> Markets)
{
    public DateTime EndUtc => DateTimeOffset.FromUnixTimeSeconds(HourUnix + 3600).UtcDateTime;
}

/// <summary>
/// GGG's Currency Exchange history (official API, public, no login): one digest per finished hour with every currency pair traded in it.
/// Dillon 12-05 20:25: "nah option 1 gggs currency exchaneg history works best." The current hour is never served.
/// </summary>
public sealed class ExchangeClient(RequestGuard guard)
{
    const string Url = "https://web.poecdn.com/api/currency-exchange/poe2/";

    public static long LastFinishedHour(DateTime utcNow) => new DateTimeOffset(utcNow).ToUnixTimeSeconds() / 3600 * 3600 - 3600;

    /// <summary>
    /// The hours before now, newest first. A finished hour never changes, so each is cached on disk once.
    /// When the site cannot be reached, the hours already cached are used and the caller goes on (logged once): VERIFIED 12-06 (the UI session's check
    /// runs, network shut): once the newest cached hour was over an hour old, the first fetch threw and the app's whole start failed ("Start failed:
    /// No connection could be made") - his own app would not have started offline either. Trade data and RePoE already fall back the same way.
    /// CLAUDE-CHOICE(rates-offline-cached): after the first failed fetch no other hour is asked for in that refresh (the cached ones are still read); a
    /// cached hour that does not read as JSON is skipped and logged | IMPLIES: offline, the rates come from the hours cached in the last 2 days (the
    /// header's "as of" time shows how old); the next hourly refresh tries the site again.
    /// </summary>
    public async Task<List<HourDigest>> RecentAsync(int hours, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Prune();
        var newest = LastFinishedHour(DateTime.UtcNow);
        var list = new List<HourDigest>();
        Exception? offline = null;
        for (var i = 0; i < hours; i++)
        {
            var hour = newest - i * 3600L;
            if (i % 6 == 0) progress?.Report($"Currency Exchange history: hour {i + 1} of {hours}");
            if (offline != null && !File.Exists(Paths.Data("cache", "cx", $"{hour}.json"))) continue;
            try
            {
                if (await HourAsync(hour, ct) is { } digest) list.Add(digest);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or IOException)
            {
                offline ??= ex;
            }
            catch (JsonException ex)
            {
                Log.Warn($"Currency Exchange history for {DateTimeOffset.FromUnixTimeSeconds(hour).LocalDateTime:g}: its copy does not read as JSON ({ex.Message}); that hour is left out.");
            }
        }
        if (offline != null)
            Log.Warn($"Currency Exchange history not refreshed ({offline.Message}); using the {list.Count} of {hours} hours cached"
                + (list.Count > 0 ? $", the newest ending {list[0].EndUtc.ToLocalTime():g}." : "."));
        return list;
    }

    /// <summary>The hours before now, newest first, from the copies in data/cache/cx only - no request (the release-day re-read's learned check: which
    /// learned currencies the exchange now trades). A copy that does not read as JSON is left out (logged).</summary>
    public async Task<List<HourDigest>> CachedAsync(int hours, CancellationToken ct = default)
    {
        var newest = LastFinishedHour(DateTime.UtcNow);
        var list = new List<HourDigest>();
        for (var i = 0; i < hours; i++)
        {
            var hour = newest - i * 3600L;
            if (!File.Exists(Paths.Data("cache", "cx", $"{hour}.json"))) continue;
            try
            {
                if (await HourAsync(hour, ct) is { } digest) list.Add(digest);
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                Log.Warn($"Currency Exchange history for {DateTimeOffset.FromUnixTimeSeconds(hour).LocalDateTime:g}: its copy does not read ({ex.Message}); that hour is left out.");
            }
        }
        return list;
    }

    /// <summary>One finished hour: from its copy in data/cache/cx, else from GGG, its copy kept unless <paramref name="keep"/> is false (the price
    /// history's fill of hours older than the 2 days the cache keeps: about 1.6 MB each, never written).</summary>
    public async Task<HourDigest?> HourAsync(long hourUnix, CancellationToken ct = default, bool keep = true)
    {
        var file = keep ? Paths.EnsureParent(Paths.Data("cache", "cx", $"{hourUnix}.json")) : Paths.Data("cache", "cx", $"{hourUnix}.json");
        string text;
        if (File.Exists(file)) text = await File.ReadAllTextAsync(file, ct);
        else
        {
            using var resp = await guard.SendAsync(Policies.CurrencyExchange, () => new HttpRequestMessage(HttpMethod.Get, Url + hourUnix), ct);
            if (!resp.IsSuccessStatusCode)
            {
                Log.Warn($"Currency Exchange history for {DateTimeOffset.FromUnixTimeSeconds(hourUnix).LocalDateTime:g}: HTTP {(int)resp.StatusCode}");
                return null;
            }
            text = await resp.Content.ReadAsStringAsync(ct);
        }

        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        // The stream's end: next_change_id equal to the hour asked for means that hour is not finished; nothing to cache or use.
        if (root.TryGetProperty("next_change_id", out var next) && next.ValueKind == JsonValueKind.Number && next.GetInt64() <= hourUnix) return null;
        if (keep && !File.Exists(file)) await File.WriteAllTextAsync(file, text, ct);

        var markets = new List<Market>();
        if (root.TryGetProperty("markets", out var ms) && ms.ValueKind == JsonValueKind.Array)
            foreach (var m in ms.EnumerateArray())
            {
                if (!m.TryGetProperty("market_pair", out var pair) || pair.GetArrayLength() != 2) continue;
                var a = pair[0].GetString() ?? "";
                var b = pair[1].GetString() ?? "";
                m.TryGetProperty("volume_traded", out var vol);
                markets.Add(new Market(J.Str(m, "league"), a, b, J.Num(vol, a) ?? 0, J.Num(vol, b) ?? 0));
            }
        return new HourDigest(hourUnix, markets);
    }

    static void Prune()
    {
        var dir = Paths.Data("cache", "cx");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
            if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2))
                try { File.Delete(f); } catch (IOException) { }
    }
}
