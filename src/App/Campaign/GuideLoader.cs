using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// Reads the campaign guide's four act pages (Dillon 12-06 09:30, his links: "https://mobalytics.gg/poe-2/guides/campaign-layout-act-1,
/// https://mobalytics.gg/poe-2/guides/campaign-layout-act-2, https://mobalytics.gg/poe-2/guides/campaign-layout-act-2,
/// https://mobalytics.gg/poe-2/profile/lolcohol/guides/layout-guide-act-4" - his second act-2 link was act 3's page, campaign-layout-act-3, found on the
/// site 12-06) in a hidden browser, and turns them into a <see cref="Guide"/>.
/// The pages refuse plain HTTP requests (Cloudflare's bot check, HTTP 403 - research 12-06), so a real browser (WebView2, Microsoft's Edge control)
/// loads them; each page holds its guide as JSON in window.__PRELOADED_STATE__, which <see cref="ExtractScript"/> reads (shape: <see cref="GuideParser"/>).
/// CLAUDE-CHOICE(guide-own-profile): the browser runs in a profile of its own (data\webview2-guide), in private mode, never the live search's profile |
/// IMPLIES: no pathofexile.com session is anywhere near the guide's pages; nothing the pages set (cookies, cache) outlives the read.
/// CLAUDE-CHOICE(loader-closes-after): the hidden browser is closed once the four pages are read | IMPLIES: it costs memory only while it reads (about
/// 20 s); the pictures are fetched separately when shown (<see cref="GuidePictures"/>).
/// THREADS: <see cref="LoadAsync"/> runs on a window thread (WebView2 needs one) and awaits without blocking it.
/// </summary>
public static class GuideLoader
{
    /// <summary>The guide's pages, act by act.</summary>
    public static readonly IReadOnlyList<(int Act, string Url)> Pages =
    [
        (1, "https://mobalytics.gg/poe-2/guides/campaign-layout-act-1"),
        (2, "https://mobalytics.gg/poe-2/guides/campaign-layout-act-2"),
        (3, "https://mobalytics.gg/poe-2/guides/campaign-layout-act-3"),
        (4, "https://mobalytics.gg/poe-2/profile/lolcohol/guides/layout-guide-act-4"),
    ];

    // CLAUDE-CHOICE(page-timeout): a page has 60 s to load and hand over its guide | IMPLIES: a page that is slow (or stuck on the site's bot check) for
    // longer counts as not read; campaign mode runs on with the log's data and says so.
    static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Claude's guide check only (<see cref="GuideCheck"/>, --guide-check): when set, each step of every page's read is handed to it - the browser's
    /// navigation events, each run of the guide script, and at a page's timeout the network requests still open. Never set in the player's app.
    /// </summary>
    internal static Action<string>? Trace;
    static Func<string>? _openRequests;

    /// <summary>The browser profile the guide's pages are read in (never the live search's, <see cref="Paths.BrowserDir"/>).</summary>
    public static string ProfileDir => Paths.Data("webview2-guide");

    /// <summary>
    /// The script run in each page: finds the guide document in window.__PRELOADED_STATE__ (the object whose content list has the "root" block), walks
    /// its blocks from "root" in the page's order, and hands back each rich-text widget's title and blocks (heading / paragraph with a bold flag / list
    /// items, and the pictures in each) as JSON - or {"error": ...} while the page has no guide yet (the site's bot check still showing).
    /// </summary>
    public const string ExtractScript = """
(() => {
  const st = window.__PRELOADED_STATE__;
  if (!st) return JSON.stringify({ error: 'no __PRELOADED_STATE__' });
  let doc = null;
  const seen = new Set();
  (function find(v, depth) {
    if (doc || !v || typeof v !== 'object' || depth > 16 || seen.has(v)) return;
    seen.add(v);
    if (Array.isArray(v.content) && v.content.some(c => c && c.id === 'root' && c.data && Array.isArray(c.data.childrenIds))) { doc = v; return; }
    for (const k of Object.keys(v)) find(v[k], depth + 1);
  })(st, 0);
  if (!doc) return JSON.stringify({ error: 'no guide document in __PRELOADED_STATE__' });
  const byId = {};
  for (const c of doc.content) if (c && c.id) byId[c.id] = c;
  const order = [];
  (function walk(id, depth) {
    const c = byId[id]; if (!c || depth > 24) return;
    order.push(c);
    for (const k of ((c.data && c.data.childrenIds) || [])) walk(k, depth + 1);
  })('root', 0);
  const text = n => !n ? '' : n.type === 'text' ? (n.text || '') : n.type === 'linebreak' ? '\n' : n.type === 'image' ? '' : (n.children || []).map(text).join('');
  const runs = (n, out) => { if (!n) return out; if (n.type === 'text' && (n.text || '').trim()) out.push(n); for (const c of (n.children || [])) runs(c, out); return out; };
  const bold = n => { const r = runs(n, []); return r.length > 0 && r.every(t => (t.format & 1) === 1); };
  const imgs = (n, out) => { if (!n) return out; if (n.type === 'image' && n.src) out.push(n.src); for (const c of (n.children || [])) imgs(c, out); return out; };
  const list = n => {
    const items = [];
    for (const c of (n.children || [])) {
      if (c.type !== 'listitem') continue;
      const nested = (c.children || []).filter(x => x.type === 'list');
      const t = text({ children: (c.children || []).filter(x => x.type !== 'list') }).trim();
      if (t) items.push(t);
      for (const l of nested) for (const s of list(l)) items.push('- ' + s);
    }
    return items;
  };
  const widgets = [];
  for (const c of order) {
    if (!/RichText/.test(c.__typename || '')) continue;
    let content = c.data && c.data.contentV2;
    if (typeof content === 'string') { try { content = JSON.parse(content); } catch (e) { content = null; } }
    const blocks = [];
    for (const n of ((content && content.root && content.root.children) || [])) {
      const b = { k: n.type === 'heading' ? 'h' : n.type === 'list' ? 'list' : 'p', imgs: imgs(n, []) };
      if (b.k === 'list') { b.items = list(n); b.ordered = n.listType === 'number'; }
      else { b.text = text(n).trim(); b.bold = bold(n); if (b.k === 'h') b.tag = n.tag || ''; }
      blocks.push(b);
    }
    widgets.push({ title: (c.data && c.data.title) || '', blocks });
  }
  return JSON.stringify({ name: (doc.data && doc.data.name) || '', author: (doc.author && doc.author.name) || '', updatedAt: doc.updatedAt || '', widgets });
})()
""";

    /// <summary>
    /// Reads the pages (all four by default) one after another in one hidden browser. A page that fails is listed in <see cref="Guide.Failures"/> with
    /// why; the others still count. Never throws but for cancellation.
    /// </summary>
    public static async Task<Guide> LoadAsync(IEnumerable<(int Act, string Url)>? pages = null, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var acts = new List<GuideAct>();
        var failures = new Dictionary<int, string>();
        var todo = (pages ?? Pages).ToList();
        Window? host = null;
        WebView2? web = null;
        try
        {
            // The browser needs a window: one off the screen, never activated, not in the taskbar or Alt+Tab.
            host = new Window
            {
                Title = "POE AIO - campaign guide reader", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Focusable = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000, Top = -32000, Width = 1280, Height = 900,
            };
            host.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(host).Handle;
                SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate);
            };
            web = new WebView2();
            host.Content = web;
            host.Show();

            progress?.Report("Reading the guide's pages ...");
            var env = await CoreWebView2Environment.CreateAsync(null, ProfileDir);
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await web.EnsureCoreWebView2Async(env, options);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            // CLAUDE-CHOICE(loader-skips-media): the hidden browser loads no pictures, video or fonts (the guide's text is in the page's JSON) | IMPLIES:
            // reading a page costs its HTML and scripts only.
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Media);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Font);
            // The trade site is never contacted from here (a page linking to it loads nothing from it).
            core.AddWebResourceRequestedFilter("*pathofexile.com*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => e.Response = env.CreateWebResourceResponse(null, 204, "Not loaded", "");
            core.NavigationStarting += (_, e) =>
            {
                if (!Allowed(e.Uri)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            if (Trace is { } trace) await TraceBrowserAsync(core, trace);

            // CLAUDE-CHOICE(guide-act-read-twice): an act whose read failed is read once more, after the others, in the same browser | IMPLIES: a one-off
            // stall of the site costs that act a second read, not the act; an act that fails twice is listed as before, and campaign mode reads it again
            // later by itself (CampaignMode's guide-missing-read-again).
            for (var pass = 1; pass <= 2 && (pass == 1 || failures.Count > 0); pass++)
            {
                var these = pass == 1 ? todo : todo.Where(p => failures.ContainsKey(p.Act)).ToList();
                for (var i = 0; i < these.Count; i++)
                {
                    var (act, url) = these[i];
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        progress?.Report(pass == 1 ? $"Reading the guide's act {act} ({i + 1} of {these.Count}) ..." : $"Reading the guide's act {act} again ...");
                        Trace?.Invoke($"act {act}: reading {url}" + (pass == 1 ? "" : " (its second read)"));
                        var json = await ReadPageAsync(core, url, ct);
                        var parsed = GuideParser.Parse(act, url, json);
                        if (parsed.Zones.Count == 0) throw new InvalidDataException("the page held no zones");
                        acts.Add(parsed);
                        failures.Remove(act);
                        Log.Detail($"Campaign mode: the guide's act {act}: {parsed.Zones.Count} zones, {parsed.Zones.Sum(z => z.Pictures.Count)} pictures ({url}, updated {parsed.UpdatedAt})" +
                                   (pass == 1 ? "" : " - at its second read"));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        failures[act] = ex is OperationCanceledException ? "it did not load in time" : ex.Message;
                        Log.Error("campaign guide", $"the guide's act {act} page was not read" + (pass == 1 ? "" : " at its second read either"), ex, new { url });
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The browser itself did not start: every act not read yet fails with it.
            foreach (var (act, _) in todo)
                if (acts.All(a => a.Act != act)) failures.TryAdd(act, "the browser did not start: " + ex.Message);
            Log.Error("campaign guide", "the guide's browser (WebView2) did not start", ex);
        }
        finally
        {
            try { web?.Dispose(); } catch (Exception) { }
            try { host?.Close(); } catch (Exception) { }
        }
        return new Guide(acts, failures);
    }

    /// <summary>Only the guide's own site is navigated to (and its subdomains); anything else the pages try to open is refused.</summary>
    static bool Allowed(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == "about")
        && (u.Scheme == "about" || u.Host.Equals("mobalytics.gg", StringComparison.OrdinalIgnoreCase)
            || u.Host.EndsWith(".mobalytics.gg", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Navigates to the page and runs <see cref="ExtractScript"/> once a second, from the moment the page has its document, until it hands back the
    /// guide (the site's bot check may show first and reload into the page), for up to <see cref="PageTimeout"/>.
    /// CLAUDE-CHOICE(guide-read-at-dom-ready): the script first runs when this read's page has its document (DOMContentLoaded), not when the page has
    /// finished loading | IMPLIES: the guide - in the page's own HTML (window.__PRELOADED_STATE__) - is read as soon as it is there, and the page's
    /// pictures, scripts and trackers still loading no longer hold it. VERIFIED 12-07 (--guide-check, 4 rounds, 16 reads): the guide was there when the
    /// document was ready, 0.2-1.3 s after the read began, while the full load took 1.5-50.8 s; in his app the full load passed the 60 s limit once in
    /// each of four starts, and that act was lost though its guide was there (ITEMS.md T26). Only this read's own navigation counts: the page left
    /// loading is cancelled by the next read, and its late events are not this read's (a cancelled navigation has no HTTP status, read as "did not load").
    /// </summary>
    static async Task<string> ReadPageAsync(CoreWebView2 core, string url, CancellationToken ct)
    {
        var ready = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously); // null: the document is there; else why not
        ulong? ours = null;
        void Starting(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            // Not a redirect: a late redirect of the read before (the same page, at its second read) is that navigation's, not this one's.
            if (ours is null && !e.IsRedirected && e.Uri.StartsWith(url, StringComparison.OrdinalIgnoreCase)) ours = e.NavigationId;
        }
        var errorPage = false;
        void Loading(object? sender, CoreWebView2ContentLoadingEventArgs e)
        {
            if (e.NavigationId == ours && e.IsErrorPage) errorPage = true;
        }
        void DocumentReady(object? sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            // The browser's own error page (no connection) is not the page: its NavigationCompleted, with no HTTP status, ends the read at once.
            if (e.NavigationId == ours && !errorPage) ready.TrySetResult(null);
        }
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            // No answer at all (no connection, no such host): failed at once. An HTTP error page (the bot check answers 403) has a document: it is read
            // as a page, and its reload into the guide waited out.
            if (e.NavigationId == ours) ready.TrySetResult(!e.IsSuccess && e.HttpStatusCode == 0 ? e.WebErrorStatus.ToString() : null);
        }
        core.NavigationStarting += Starting;
        core.ContentLoading += Loading;
        core.DOMContentLoaded += DocumentReady;
        core.NavigationCompleted += Completed;
        var gotReady = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(PageTimeout);
            core.Navigate(url);
            var failed = await ready.Task.WaitAsync(timeout.Token);
            gotReady = true;
            Trace?.Invoke(failed is null ? "  the read's page has its document" : $"  the read's page did not load ({failed})");
            if (failed is not null) throw new IOException($"the page did not load ({failed})");
            var last = "";
            while (true)
            {
                // Only this act's page is read (a load that ended with no document of its own leaves the act before on show): the guide of the page
                // shown would be filed as this act's.
                if (!core.Source.StartsWith(url, StringComparison.OrdinalIgnoreCase))
                {
                    var shown = "another page is still shown: " + Short(core.Source);
                    if (shown != last) Trace?.Invoke($"  script not run: {shown}");
                    last = shown;
                    try { await Task.Delay(1000, timeout.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"no guide on the page after {PageTimeout.TotalSeconds:0} s ({last})"); }
                    continue;
                }
                var raw = await core.ExecuteScriptAsync(ExtractScript).WaitAsync(timeout.Token);
                var json = JsonSerializer.Deserialize<string>(raw) ?? "";
                using (var doc = JsonDocument.Parse(json))
                {
                    if (!doc.RootElement.TryGetProperty("error", out var error)) { Trace?.Invoke("  script: the guide is there"); return json; }
                    var now = error.GetString() ?? "";
                    if (now != last) Trace?.Invoke($"  script: no guide yet ({now})");
                    last = now;
                }
                try { await Task.Delay(1000, timeout.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    Trace?.Invoke($"  TIMED OUT: no guide on the page after {PageTimeout.TotalSeconds:0} s ({last}); requests still open: {_openRequests?.Invoke() ?? "(not tracked)"}");
                    throw new TimeoutException($"no guide on the page after {PageTimeout.TotalSeconds:0} s ({last})");
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Trace?.Invoke($"  TIMED OUT after {PageTimeout.TotalSeconds:0} s waiting for {(gotReady ? "the guide script's answer" : "the page's document")}; " +
                          $"requests still open: {_openRequests?.Invoke() ?? "(not tracked)"}");
            throw new TimeoutException($"the page did not load in {PageTimeout.TotalSeconds:0} s");
        }
        finally
        {
            core.NavigationStarting -= Starting;
            core.ContentLoading -= Loading;
            core.DOMContentLoaded -= DocumentReady;
            core.NavigationCompleted -= Completed;
        }
    }

    /// <summary>The guide check's view of the hidden browser (only with <see cref="Trace"/> set): its navigation events, a run of the guide script at
    /// each DOM ready (does the page hold the guide before its load completes?), a failed browser process, and every network request still open (the
    /// DevTools protocol's Network events), listed at a page's timeout.</summary>
    static async Task TraceBrowserAsync(CoreWebView2 core, Action<string> trace)
    {
        core.NavigationStarting += (_, e) => trace($"  navigation {e.NavigationId} starting: {Short(e.Uri)}");
        core.ContentLoading += (_, e) => trace($"  navigation {e.NavigationId} content loading{(e.IsErrorPage ? " (an error page)" : "")}");
        core.DOMContentLoaded += async (_, e) =>
        {
            trace($"  navigation {e.NavigationId} DOM ready");
            try
            {
                var raw = await core.ExecuteScriptAsync(ExtractScript);
                var json = JsonSerializer.Deserialize<string>(raw) ?? "";
                using var doc = JsonDocument.Parse(json);
                trace(doc.RootElement.TryGetProperty("error", out var err)
                    ? $"  at DOM ready: no guide yet ({err.GetString()})"
                    : $"  at DOM ready: the guide is there ({doc.RootElement.GetProperty("widgets").GetArrayLength()} widgets)");
            }
            catch (Exception ex) { trace($"  at DOM ready: the script did not run ({ex.GetType().Name}: {ex.Message})"); }
        };
        core.NavigationCompleted += (_, e) => trace($"  navigation {e.NavigationId} completed: success {e.IsSuccess}, HTTP {e.HttpStatusCode}, {e.WebErrorStatus}");
        core.ProcessFailed += (_, e) => trace($"  BROWSER PROCESS FAILED: {e.ProcessFailedKind}");
        var open = new Dictionary<string, (string Url, string Type, DateTime At)>();
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            core.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent").DevToolsProtocolEventReceived += (_, e) =>
            {
                using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
                var r = doc.RootElement;
                var id = r.TryGetProperty("requestId", out var i) ? i.GetString() ?? "" : "";
                var url = r.TryGetProperty("request", out var req) && req.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                var type = r.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                open[id] = (url, type, DateTime.Now);
            };
            void Ended(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
            {
                using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
                if (doc.RootElement.TryGetProperty("requestId", out var i)) open.Remove(i.GetString() ?? "");
            }
            core.GetDevToolsProtocolEventReceiver("Network.loadingFinished").DevToolsProtocolEventReceived += Ended;
            core.GetDevToolsProtocolEventReceiver("Network.loadingFailed").DevToolsProtocolEventReceived += Ended;
            _openRequests = () => open.Count == 0 ? "none" : $"{open.Count}" + string.Concat(open.Values.OrderBy(o => o.At)
                .Select(o => $"\n      open {(DateTime.Now - o.At).TotalSeconds:0.0} s: {o.Type} {Short(o.Url)}"));
        }
        catch (Exception ex) { trace($"  network tracking did not start ({ex.GetType().Name}: {ex.Message})"); }
    }

    /// <summary>A link without its query and fragment, at most 120 characters (the check's report never holds a query string).</summary>
    static string Short(string url)
    {
        var cut = url.IndexOfAny(['?', '#']);
        var s = cut >= 0 ? url[..cut] : url;
        return s.Length > 120 ? s[..117] + "..." : s;
    }

    const int GwlExStyle = -20;
    const int WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
