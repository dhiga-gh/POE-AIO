using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The FilterBlade sub-tab (T95). Dillon 12-10 03:1x: "inside the compendium, I wanted to put just like a web panel to link to specifically
/// https://www.filterblade.xyz/?game=Poe2 this filter blade site. Like, we don't really need much functionality around it. Basically, I just want it
/// to, like, you player to be able to log in here and then manage their filter blades through this, so that way they don't have to have a new
/// browser up ... Essentially just an iframed browser panel like we've done for the trade site. Ideally, it's taking up like the full width ... Also
/// under the compendium."
/// A browser on the trade site's profile (MainWindow.TradeBrowserEnvironmentAsync, filterblade-shares-trade-profile), made the first time the sub-tab
/// is shown (never at the app's start) and kept after; Back, Forward, Reload and Open in your browser at its top right and nothing else. Sign-in
/// pop-ups open in a small window of the app on the same profile and close when the page closes them.
/// CLAUDE-CHOICE(filterblade-downloads-default): a filter FilterBlade gives as a download goes where the browser puts downloads (his Downloads
/// folder), with the browser's own download bubble | IMPLIES: the app does not copy it into the game's filter folder; he moves it (or uses
/// FilterBlade's own sync to his account).
/// </summary>
public partial class CompendiumView
{
    const string FilterBladeHome = "https://www.filterblade.xyz/?game=Poe2";

    WebView2? _filterBlade;
    Task? _filterBladeStart;
    CoreWebView2Environment? _filterBladeEnv;
    bool _filterBladeFailed;

    void FilterBladeShown() => _filterBladeStart ??= StartFilterBladeAsync();

    async Task StartFilterBladeAsync()
    {
        if (Window.GetWindow(this) is not MainWindow main) return;
        try
        {
            FilterBladeNote.Text = "Opening FilterBlade...";
            var env = _filterBladeEnv = await main.TradeBrowserEnvironmentAsync();
            var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x0B, 0x0C, 0x10) };
            FilterBladeHost.Child = view;
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.NavigationCompleted += (_, a) => FilterBladeLoaded(a);
            core.HistoryChanged += (_, _) => ShowFilterBladeHistory();
            core.NewWindowRequested += OnFilterBladePopup;
            if (TestMode) GuardCheckRunBrowser(core, env, "FilterBlade");
            // T97: Esc leaves full screen while FilterBlade's page has the keys. CLAUDE-CHOICE(filterblade-escape-script): a small script added to
            // every page FilterBlade loads tells the app of an Esc keydown (and does nothing else) | IMPLIES: an Esc that also closes one of
            // FilterBlade's own dialogs leaves full screen too; FilterBlade's pages can send the app that one message and no other.
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "window.addEventListener('keydown', function (e) { if (e.key === 'Escape' && window.chrome && window.chrome.webview) window.chrome.webview.postMessage('poe2pt-escape'); }, true);");
            core.WebMessageReceived += (_, a) =>
            {
                string? text = null;
                try { text = a.TryGetWebMessageAsString(); } catch (ArgumentException) { }
                if (text == "poe2pt-escape") main.ExitCompendiumFullScreen();
            };
            _filterBlade = view;
            core.Navigate(FilterBladeHome);
            Log.Info("FilterBlade: opened at " + FilterBladeHome);
        }
        catch (Exception ex)
        {
            FilterBladeNote.Text = "FilterBlade's browser did not start: " + ex.Message;
            FilterBladeNote.Visibility = Visibility.Visible;
            Log.Error("FilterBlade", "the browser (WebView2) did not start", ex);
        }
    }

    /// <summary>
    /// A page finished: on a failure the browser's own error page is hidden and the note says FilterBlade could not be loaded (the browser draws over
    /// anything of the app's, so the note shows only with the browser hidden); Reload tries again.
    /// </summary>
    void FilterBladeLoaded(CoreWebView2NavigationCompletedEventArgs a)
    {
        ShowFilterBladeHistory();
        if (_filterBlade is null) return;
        if (a.IsSuccess)
        {
            _filterBladeFailed = false;
            _filterBlade.Visibility = Visibility.Visible;
            FilterBladeNote.Visibility = Visibility.Collapsed;
            return;
        }
        if (a.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return; // a page left for another
        _filterBladeFailed = true;
        _filterBlade.Visibility = Visibility.Hidden;
        var why = a.WebErrorStatus == CoreWebView2WebErrorStatus.Unknown ? "no answer from the site" : a.WebErrorStatus.ToString();
        FilterBladeNote.Text = $"FilterBlade could not be loaded ({why}): check the connection, then Reload.";
        FilterBladeNote.Visibility = Visibility.Visible;
        Log.Warn($"FilterBlade: {_filterBlade.CoreWebView2?.Source} was not loaded ({a.WebErrorStatus}).");
    }

    void ShowFilterBladeHistory()
    {
        var core = _filterBlade?.CoreWebView2;
        FilterBladeBack.IsEnabled = core?.CanGoBack == true;
        FilterBladeForward.IsEnabled = core?.CanGoForward == true;
    }

    /// <summary>
    /// A pop-up the page opens (a sign-in): a small window of the app on the same profile, given to the page as its new window (with a deferral, as
    /// the window's browser starts after the request); it closes when the page closes it (window.close()).
    /// </summary>
    async void OnFilterBladePopup(object? sender, CoreWebView2NewWindowRequestedEventArgs a)
    {
        if (TestMode)
        {
            a.Handled = true; // a check run never signs in
            Log.Info("Check run: FilterBlade's pop-up not opened (" + a.Uri + ").");
            return;
        }
        if (_filterBladeEnv is null) return;
        var deferral = a.GetDeferral();
        try
        {
            var features = a.WindowFeatures;
            // CLAUDE-CHOICE(filterblade-popup-size): a pop-up keeps the size the page asks for, else 520 x 720 | IMPLIES: a sign-in page that gives no
            // size opens as a tall narrow window over the app.
            var win = new Window
            {
                Title = "FilterBlade - sign in",
                Width = features.HasSize && features.Width > 200 ? features.Width : 520,
                Height = features.HasSize && features.Height > 200 ? features.Height : 720,
                Owner = Window.GetWindow(this),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0B, 0x0C, 0x10)),
            };
            var view = new WebView2();
            win.Content = view;
            win.Show();
            await view.EnsureCoreWebView2Async(_filterBladeEnv);
            var core = view.CoreWebView2;
            core.WindowCloseRequested += (_, _) => win.Close();
            core.DocumentTitleChanged += (_, _) => win.Title = core.DocumentTitle is { Length: > 0 } t ? t : "FilterBlade - sign in";
            core.NewWindowRequested += OnFilterBladePopup;
            win.Closed += (_, _) => view.Dispose();
            a.NewWindow = core;
            a.Handled = true;
        }
        catch (Exception ex)
        {
            Log.Error("FilterBlade", "a sign-in window did not open", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    void FilterBladeBack_Click(object sender, RoutedEventArgs e)
    {
        if (_filterBlade?.CoreWebView2 is { CanGoBack: true } core) core.GoBack();
    }

    void FilterBladeForward_Click(object sender, RoutedEventArgs e)
    {
        if (_filterBlade?.CoreWebView2 is { CanGoForward: true } core) core.GoForward();
    }

    void FilterBladeReload_Click(object sender, RoutedEventArgs e)
    {
        if (_filterBlade?.CoreWebView2 is not { } core) { _filterBladeStart = null; FilterBladeShown(); return; }
        FilterBladeNote.Text = "Opening FilterBlade...";
        if (_filterBladeFailed && !core.Source.StartsWith("https://www.filterblade.xyz", StringComparison.OrdinalIgnoreCase)) core.Navigate(FilterBladeHome);
        else core.Reload();
    }

    void FilterBladeOpen_Click(object sender, RoutedEventArgs e)
    {
        var url = _filterBlade?.CoreWebView2?.Source is { Length: > 0 } source && source.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? source : FilterBladeHome;
        if (TestMode) { Log.Info("Check run: Open in your browser not opened (" + url + ")."); return; }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("FilterBlade", "the page was not opened in the browser", ex); }
    }

    /// <summary>
    /// Claude's check runs only: nothing a check browser loads may reach pathofexile.com (the trade site, his sign-in's site) - every such request is
    /// answered 403 by the app, and said once in the log.
    /// </summary>
    static void GuardCheckRunBrowser(CoreWebView2 core, CoreWebView2Environment env, string what)
    {
        var said = false;
        core.AddWebResourceRequestedFilter("*://*.pathofexile.com/*", CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter("*://pathofexile.com/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, a) =>
        {
            a.Response = env.CreateWebResourceResponse(null, 403, "Blocked in a check run", "");
            if (!said) { said = true; Log.Info($"Check run: {what} asked pathofexile.com ({a.Request.Uri}) - refused, as every such request in this run."); }
        };
    }
}
