using Microsoft.Web.WebView2.Core;
using PoE2PriceTool.Live;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 113 - Dillon 12-23: "I'm still hearing the ding of a real live search before I'm seeing it show up in the app. So there's another delay there for
/// sure." Each trade site view the app makes (HookBrowser: the trade site's tab, each search tab's browser, a New search tab) hands its network events to a
/// PageTimes (src/Core/Live/PageTimes.cs: what is read and what is written), whose lines go to the log beside the app's own live search times.
/// CLAUDE-CHOICE(page-times-in-his-app): it runs in his app, not only in a check, because the delay is only seen there; it reads the browser's events and
/// writes times only | IMPLIES: the browser reports each request of those pages to the app (each looked at and dropped unless it is a live message or a
/// fetch just after one). Check runs skip it: their browsers stay at about:blank.
/// </summary>
public partial class MainWindow
{
    async void WatchPageTimes(CoreWebView2 core)
    {
        if (TestMode) return;
        var times = new PageTimes(id => _live?.Runs.FirstOrDefault(r => r.Spec.SearchId == id)?.Spec.Name, () => _live?.ThroughPage == true);
        try
        {
            core.GetDevToolsProtocolEventReceiver("Network.webSocketCreated").DevToolsProtocolEventReceived += (_, e) => times.SocketCreated(e.ParameterObjectAsJson);
            core.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (times.FrameReceived(e.ParameterObjectAsJson, DateTime.Now) is { } line) Log.Info(line);
            };
            core.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent").DevToolsProtocolEventReceived += (_, e) => times.RequestSent(e.ParameterObjectAsJson, DateTime.Now);
            core.GetDevToolsProtocolEventReceiver("Network.loadingFinished").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (times.RequestEnded(e.ParameterObjectAsJson, DateTime.Now) is { } line) Log.Info(line);
            };
            core.GetDevToolsProtocolEventReceiver("Network.loadingFailed").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (times.RequestEnded(e.ParameterObjectAsJson, DateTime.Now, failed: true) is { } line) Log.Info(line);
            };
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
        }
        catch (Exception ex) { Log.Warn($"Trade page times: not watched in this browser ({ex.GetType().Name}: {ex.Message})"); }
    }
}
