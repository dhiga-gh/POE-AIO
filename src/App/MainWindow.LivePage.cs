using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using PoE2PriceTool.Live;

namespace PoE2PriceTool.App;

/// <summary>
/// Live searches opened by the trade site's own page in the app's browser, as the page's "Activate Live Search" button opens them - used only once the
/// site has refused the app's own connection (LiveSearchService.RunAsync). Dillon 12-12 08:42 UTC: "its still refused fix it".
/// CLAUDE-CHOICE(live-through-page): the page opens the same address with his sign-in as the browser holds it, and hands each message to the app; the
/// listings' details, Travel and Whisper go through the page too, still counted by the request guard | IMPLIES: loading another page in the trade site's
/// tab ends these connections; they are opened again when that page has loaded.
/// </summary>
public partial class MainWindow
{
    /// <summary>What waits on the page: a live search's messages or one request's answer, by its number.</summary>
    readonly Dictionary<string, Action<JsonObject>> _pageCalls = [];
    int _pageCallNumber;

    void HookLivePage(CoreWebView2 core)
    {
        core.WebMessageReceived += (_, a) =>
        {
            try
            {
                if (!IsTradePage(a.Source) || JsonNode.Parse(a.WebMessageAsJson) is not JsonObject o || (string?)o["poeaio"] is not { } id) return;
                if (_pageCalls.TryGetValue(id, out var take)) take(o);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { } // a message of the page's own
        };
        // Another page in this tab: what the old page held open is gone and will never answer.
        core.ContentLoading += (_, _) => EndPageCalls("another page loaded in the trade site's tab");
        core.ProcessFailed += (_, _) => EndPageCalls("the trade site's page stopped");
    }

    void EndPageCalls(string why)
    {
        foreach (var take in _pageCalls.Values.ToList()) take(new JsonObject { ["k"] = "gone", ["why"] = why });
    }

    /// <summary>The trade site's page, or a check run's blank one (LivePageCheckAsync: its stand-in site is on this PC).</summary>
    bool IsTradePage(string? address) =>
        TestMode ? address?.StartsWith("about:", StringComparison.Ordinal) == true
        : Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host == "www.pathofexile.com";

    CoreWebView2 LivePageCore() =>
        _siteBrowser?.CoreWebView2 is { } core && IsTradePage(core.Source) ? core : throw new IOException("the trade site's page is not loaded");

    /// <summary>One live search through the page: told when it opens, each message handed on in order; ends by an exception saying why it closed.</summary>
    async Task LivePageSocketAsync(string url, Action opened, Func<string, Task> onText, CancellationToken ct)
    {
        var mail = Channel.CreateUnbounded<JsonObject>();
        var id = await Dispatcher.InvokeAsync(async () =>
        {
            var core = LivePageCore();
            var n = $"live{++_pageCallNumber}";
            _pageCalls[n] = o => mail.Writer.TryWrite(o);
            await core.ExecuteScriptAsync($$"""
                (() => {
                  const id = {{JsonSerializer.Serialize(n)}}, post = o => chrome.webview.postMessage({ poeaio: id, ...o });
                  try {
                    const all = window.__poeaioLive ??= new Map(), s = new WebSocket({{JsonSerializer.Serialize(url)}});
                    all.set(id, s);
                    s.onopen = () => post({ k: 'open' });
                    s.onmessage = e => post({ k: 'msg', text: String(e.data) });
                    s.onclose = e => { all.delete(id); post({ k: 'close', code: e.code, why: e.reason }); };
                  } catch (e) { post({ k: 'close', code: 0, why: String(e) }); }
                })()
                """);
            return n;
        }).Task.Unwrap();
        var open = false;
        try
        {
            await foreach (var o in mail.Reader.ReadAllAsync(ct))
                switch ((string?)o["k"])
                {
                    case "open": open = true; opened(); break;
                    case "msg": await onText((string?)o["text"] ?? ""); break;
                    case "gone": throw new IOException((string?)o["why"]);
                    case "close" when !open:
                        throw new LivePageRefusedException($"closed before it opened, code {o["code"]} {(string?)o["why"]}".Trim() + await PageSignInNoteAsync(ct));
                    case "close": throw new IOException($"closed by the site: {o["code"]} {(string?)o["why"]}".Trim());
                }
        }
        finally
        {
            await Dispatcher.InvokeAsync(async () =>
            {
                _pageCalls.Remove(id);
                try { if (_siteBrowser?.CoreWebView2 is { } core) await core.ExecuteScriptAsync($"window.__poeaioLive?.get({JsonSerializer.Serialize(id)})?.close()"); }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
            }).Task.Unwrap();
        }
    }

    string? _pageSignInNote;

    /// <summary>
    /// For the log, once per app start, when the page itself is refused: whether the page holds a sign-in and whether the site's account address takes
    /// the session cookie (its status only; nothing of the sign-in or the account is read into the app).
    /// </summary>
    async Task<string> PageSignInNoteAsync(CancellationToken ct)
    {
        if (TestMode) return "";
        if (_pageSignInNote is not null) return _pageSignInNote;
        _pageSignInNote = "";
        try
        {
            var page = await Dispatcher.InvokeAsync(() => LivePageCore().ExecuteScriptAsync(
                "(() => `the page's own sign-in: ${localStorage.getItem('__POESESSION') ? 'yes' : 'no'}, sign-in tokens in its cookies: ${(document.cookie.match(/POETOKEN=/g) || []).length}`)()")).Task.Unwrap();
            using var answer = await PageRequestAsync("GET", "https://www.pathofexile.com/api/profile", null, null, ct);
            _pageSignInNote = $" ({JsonSerializer.Deserialize<string>(page)}; the account address answers HTTP {(int)answer.StatusCode})";
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _pageSignInNote = $" (the page's sign-in could not be read: {ex.Message})"; }
        return _pageSignInNote;
    }

    /// <summary>One request sent by the trade site's page, its answer as the app's own requests give it (status, headers, text).</summary>
    async Task<HttpResponseMessage> PageRequestAsync(string method, string url, string? body, string? contentType, CancellationToken ct)
    {
        var done = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = await Dispatcher.InvokeAsync(async () =>
        {
            var core = LivePageCore();
            var n = $"ask{++_pageCallNumber}";
            _pageCalls[n] = o => done.TrySetResult(o);
            var what = JsonSerializer.Serialize(new { n, url, method, body, contentType });
            await core.ExecuteScriptAsync($$"""
                (async () => {
                  const q = {{what}}, post = o => chrome.webview.postMessage({ poeaio: q.n, ...o });
                  try {
                    const headers = { 'X-Requested-With': 'XMLHttpRequest' };
                    if (q.contentType) headers['Content-Type'] = q.contentType;
                    const r = await fetch(q.url, { method: q.method, headers, body: q.body ?? undefined });
                    post({ k: 'answer', status: r.status, headers: Object.fromEntries(r.headers), text: await r.text() });
                  } catch (e) { post({ k: 'gone', why: String(e) }); }
                })()
                """);
            return n;
        }).Task.Unwrap();
        try
        {
            var o = await done.Task.WaitAsync(ct);
            if ((string?)o["k"] != "answer") throw new HttpRequestException("through the trade site's page: " + (string?)o["why"]);
            var r = new HttpResponseMessage((HttpStatusCode)(int)o["status"]!) { Content = new StringContent((string?)o["text"] ?? "") };
            if (o["headers"] is JsonObject headers)
                foreach (var (name, value) in headers) r.Headers.TryAddWithoutValidation(name, (string?)value); // the request limits' headers are read by the guard
            return r;
        }
        finally { await Dispatcher.InvokeAsync(() => _pageCalls.Remove(id)); }
    }

    /// <summary>The app's signed-in requests sent through the page: an HttpClient on this, so the request guard counts and holds them as it does its own.</summary>
    sealed class LivePageHandler(MainWindow window) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // The sign-in cookie the app would have sent is left out: the browser adds its own.
            var body = request.Content is { } c ? await c.ReadAsStringAsync(ct) : null;
            return await window.PageRequestAsync(request.Method.Method, request.RequestUri!.AbsoluteUri, body, request.Content?.Headers.ContentType?.ToString(), ct);
        }
    }

    /// <summary>
    /// Claude's check runs only (POE2PT_LIVE_PAGE_CHECK=1): a stand-in site on this PC that refuses the app's own connection with HTTP 401 and takes the
    /// page's (it sends an Origin of its own), then one live search through LiveSearchService to see it turn "live" through the page and drop when the page
    /// ends it. Nothing is sent to the trade site.
    /// </summary>
    async Task LivePageCheckAsync()
    {
        using var listener = new HttpListener();
        var port = 47613;
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        int refused = 0, taken = 0;
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                var c = await listener.GetContextAsync();
                if (!c.Request.IsWebSocketRequest)
                {
                    c.Response.Headers["Access-Control-Allow-Origin"] = "*"; c.Response.Headers["Access-Control-Allow-Headers"] = "*";
                    c.Response.Headers["Access-Control-Expose-Headers"] = "*"; c.Response.Headers["X-Rate-Limit-Policy"] = "stand-in";
                    var text = System.Text.Encoding.UTF8.GetBytes($"{c.Request.HttpMethod} {await new StreamReader(c.Request.InputStream).ReadToEndAsync()}");
                    await c.Response.OutputStream.WriteAsync(text); c.Response.Close();
                    continue;
                }
                if (c.Request.Headers["Origin"] == "https://www.pathofexile.com") { refused++; c.Response.StatusCode = 401; c.Response.Close(); continue; }
                taken++;
                var s = (await c.AcceptWebSocketAsync(null)).WebSocket;
                await s.SendAsync("{\"auth\":true}"u8.ToArray(), WebSocketMessageType.Text, true, default);
                await Task.Delay(3000);
                await s.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "stand-in restart", default);
            }
        });
        await _browserReady!;
        while (_siteBrowser?.CoreWebView2?.Source != "about:blank") await Task.Delay(200);
        var live = new LiveSearchService(_e)
        {
            SaveChanges = false, Session = () => Task.FromResult<string?>("POESESSID=stand-in"), SocketSite = $"ws://localhost:{port}",
            PageSocket = LivePageSocketAsync, PageClient = new HttpClient(new LivePageHandler(this)),
        };
        var seen = new List<string>();
        live.Changed += r => { lock (seen) if (seen.Count == 0 || seen[^1] != r.Status) seen.Add(r.Status); };
        var run = live.Add("https://www.pathofexile.com/trade2/search/poe2/Standard/standIn123", "page check");
        await Task.Delay(10_000);
        using var answer = await live.PageClient.PostAsync($"http://localhost:{port}/ask", new StringContent("{\"token\":\"x\"}", System.Text.Encoding.UTF8, "application/json"));
        Log.Info($"Live page check: refused {refused}, taken through the page {taken}; statuses: {string.Join(" > ", seen)}; a request through the page: HTTP " +
                 $"{(int)answer.StatusCode} \"{await answer.Content.ReadAsStringAsync()}\", limit header {(answer.Headers.Contains("X-Rate-Limit-Policy") ? "read" : "MISSING")}");
        if (run is not null) live.Stop(run);
        await Task.Delay(500);
        Log.Info($"Live page check: after the stop {_pageCalls.Count} page calls left (0 expected)");
        listener.Stop();
    }
}
