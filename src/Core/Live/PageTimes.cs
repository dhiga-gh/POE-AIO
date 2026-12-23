using System.Text.Json;

namespace PoE2PriceTool.Live;

/// <summary>
/// Round 113 - Dillon 12-23 (after round 112): "I hear you, but I'm still hearing the ding of a real live search before I'm seeing it show up in the app.
/// So there's another delay there for sure. It's not just the travel. The travel obviously has issues, but I'm hearing dings from the live search and then
/// afterwards seeing the live search in the app function."
/// The trade site's own live search, open in the app's browser, timed from the browser's own network events (the DevTools ones, which the app reads as the
/// campaign guide's loader does): when its live message comes - the moment its page plays the ding (VERIFIED 12-23 from the site's code: on the message
/// it calls notify, which plays its sound, before it fetches anything) - and when its fetch of the find answers. The lines go to the log in milliseconds,
/// beside the app's own (LiveSearchService.FindTimes: its message, its fetch split into the request limiter's wait and the site's answer; the app's
/// ShowLiveHit: when its card and sound came), so a find shows which side was later and at which step.
/// Nothing is sent and no script runs in the page; no message text, address, token or name is written - times, the count of finds and the search's
/// name or id only. One per browser view; every call comes on the window's thread, in the order the browser reports.
/// The times are the browser's own (its event clock set against its wall clock by a request's "wallTime"), so a busy window thread does not move them;
/// before the first request is seen they are the app's clock when the event reached it, and the line says so.
/// CLAUDE-CHOICE(page-times-fetch-window): the page's fetches are timed only when they go out within 20 s after one of its live messages | IMPLIES: an
/// ordinary search's result pages are not logged, unless one is loaded in those 20 s.
/// </summary>
public sealed class PageTimes(Func<string, string?> nameOf, Func<bool> throughPage)
{
    public static readonly TimeSpan FetchWindow = TimeSpan.FromSeconds(20);
    readonly Dictionary<string, string> _sockets = [];
    readonly Dictionary<string, DateTime> _fetches = [];
    double? _offset; // the browser's wall clock (Unix seconds) minus its event clock (seconds)
    DateTime _lastLive = DateTime.MinValue;

    /// <summary>Network.webSocketCreated: a live search's connection, named by its search (the app's name for it when the app runs the same search).</summary>
    public void SocketCreated(string json)
    {
        if (!json.Contains("/api/trade2/live/", StringComparison.Ordinal)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var url = Str(r, "url");
            var cut = url.IndexOfAny(['?', '#']);
            var search = (cut >= 0 ? url[..cut] : url).TrimEnd('/').Split('/')[^1];
            _sockets[Str(r, "requestId")] = nameOf(search) is { } name ? $"\"{name}\" (the app runs this search too)" : $"search {search}";
        }
        catch (JsonException) { }
    }

    /// <summary>Network.webSocketFrameReceived: a live message with finds ("count" above 0, as the page dings on) gives a log line; anything else null.</summary>
    public string? FrameReceived(string json, DateTime now)
    {
        if (!json.Contains("count", StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (!r.TryGetProperty("response", out var resp) || resp.ValueKind != JsonValueKind.Object) return null;
            using var msg = JsonDocument.Parse(Str(resp, "payloadData"));
            if (msg.RootElement.ValueKind != JsonValueKind.Object || !msg.RootElement.TryGetProperty("count", out var c)
                || !c.TryGetInt32(out var count) || count <= 0) return null;
            _lastLive = now;
            var who = _sockets.TryGetValue(Str(r, "requestId"), out var s) ? s : "a live search it opened before the app watched";
            return $"Trade page (the app's browser): live message for {who} at {When(r, now)} - its ding; {count} find{(count == 1 ? "" : "s")}"
                + (throughPage() ? " (the app's own searches also go through this page now)" : "");
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Network.requestWillBeSent: sets the clocks; a fetch of finds within 20 s of a live message is timed.</summary>
    public void RequestSent(string json, DateTime now)
    {
        var fetch = json.Contains("/api/trade2/fetch/", StringComparison.Ordinal);
        if (!fetch && _offset is not null) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("wallTime", out var w) && w.TryGetDouble(out var wall) && r.TryGetProperty("timestamp", out var ts) && ts.TryGetDouble(out var t))
                _offset = wall - t;
            if (fetch && now - _lastLive < FetchWindow) _fetches[Str(r, "requestId")] = At(r, now);
        }
        catch (JsonException) { }
    }

    /// <summary>Network.loadingFinished or loadingFailed: a timed fetch's answer gives a log line; anything else null.</summary>
    public string? RequestEnded(string json, DateTime now, bool failed = false)
    {
        if (_fetches.Count == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (!_fetches.Remove(Str(r, "requestId"), out var sent)) return null;
            var at = At(r, now);
            return $"Trade page (the app's browser): its fetch of the find {(failed ? "failed" : "answered")} at {When(r, now)}, {Math.Max(0, (at - sent).TotalMilliseconds):0} ms "
                + $"after it went out at {sent:HH:mm:ss.fff}";
        }
        catch (JsonException) { return null; }
    }

    DateTime At(JsonElement r, DateTime now) =>
        _offset is { } o && r.TryGetProperty("timestamp", out var ts) && ts.TryGetDouble(out var t)
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round((o + t) * 1000)).LocalDateTime : now;

    string When(JsonElement r, DateTime now) => $"{At(r, now):HH:mm:ss.fff}{(_offset is null ? " (the app's clock: no request seen yet)" : "")}";

    static string Str(JsonElement r, string key) => r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
