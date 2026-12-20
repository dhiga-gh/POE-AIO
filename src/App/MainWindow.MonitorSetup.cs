using System.Windows;
using System.Windows.Controls;

namespace PoE2PriceTool.App;

/// <summary>
/// The Price monitor's "New monitor": the item set up with the crafting base builder's own controls (LayOutForm, DrawForm, FormToBase in
/// MainWindow.Crafting.cs), then searched once and monitored. Dillon 12-06 06:50: "I'm going to go to the price monitor and try and do it there. Monitor
/// the search open in the browser. This should probably just be the settings instead, like inside of, like ideally this is the same thing as the build a
/// crafting base kind of thing. So you can set it."
/// </summary>
public partial class MainWindow
{
    /// <summary>The open "New monitor" window's builder (null when none is open), drawn again when RePoE's base list comes in.</summary>
    BuilderForm? _monitorForm;

    /// <summary>
    /// "New monitor": a window with the builder's controls, the monitor's name and how often it runs. OK builds the trade search as a crafting base's is
    /// built (BaseTracker.BuildQueryAsync), sends it once through the app's TradeClient (the request guard, like every search), and adds a monitor of the
    /// search id it answers with (MonitorService.Add, as the page's other ways of adding one do). A search that fails leaves the window open and says why.
    /// </summary>
    void MonitorNew_Click(object sender, RoutedEventArgs args)
    {
        if (_monitorForm != null) return;
        var f = new BuilderForm();
        var win = Dialog("New monitor - the item to search for", 560, 860);
        f.Owner = win;
        f.Hint.Foreground = VerdictRed;
        // What one OK costs, said where he presses it (the app waits its turn when the site's limit is near).
        const string spends = "What OK spends: one trade search for the item (plus a few while a tier's least roll is learned, for a tier the app has not seen yet), then the monitor's first run starts at once - one more search and up to 10 fetches.";
        var root = new DockPanel { Margin = new Thickness(12) };
        var intro = Text("Set up the item as the crafting base builder does: the item, its base, up to three prefixes and three suffixes (each at a tier " +
                         "or better), the pseudo modifiers, the rarity and the least item level. OK searches for it and monitors that search - its 100 " +
                         "cheapest, run again at the interval chosen below. " + spends, 12, Muted(), margin: new Thickness(0, 0, 0, 8));
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);

        // CLAUDE-CHOICE(monitor-new-interval): the window's own interval box offers the page's choices (FillIntervalBox), starting at the one the page's
        // box has chosen.
        var every = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "How often the monitor runs (changed later on its side of the page)." };
        FillIntervalBox(every, MonitorMinutes());
        // T80, his 17:57 "maybe make it a configurable thing for the monitor. So the default is 14 days, but I mean, honestly, even 7 days could be the
        // default": the days after which an offline seller's in-person listing is left out (MonitorSpec.OfflineDays).
        // CLAUDE-CHOICE(monitor-offline-days-choices): 7 (the default, monitor-offline-days-7), 14 and 30, a box like the interval's | IMPLIES: any other
        // number is set in monitors.json only.
        var offline = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "An in-person listing whose seller is offline and that was listed more than this many days ago is left out: never counted as gone or sold." };
        foreach (var d in new[] { PoE2PriceTool.Monitoring.MonitorSpec.DefaultOfflineDays, 14, 30 })
            offline.Items.Add(new ComboBoxItem { Content = $"{d} days", Tag = d, IsSelected = d == PoE2PriceTool.Monitoring.MonitorSpec.DefaultOfflineDays });
        var status = Text("", 12, Muted(), margin: new Thickness(0, 4, 0, 0));
        // OK is the window's one white button (the shared look's PrimaryButton, Theme/Controls.xaml).
        var ok = new Button { Content = "OK", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("PrimaryButton"),
            ToolTip = spends };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0) };
        cancel.Click += (_, _) => win.Close();
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(f.Hint);
        bottom.Children.Add(status);
        bottom.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } });
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var body = new StackPanel();
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body });
        win.Content = root;
        LayOutForm(f, body.Children);
        body.Children.Add(Text("Every", 12, Muted(), margin: new Thickness(0, 10, 0, 3)));
        body.Children.Add(every);
        body.Children.Add(Text("Leave out offline sellers' in-person listings older than", 12, Muted(), margin: new Thickness(0, 10, 0, 3)));
        body.Children.Add(offline);

        // A window closed while its search waits or runs adds nothing.
        var cts = new CancellationTokenSource();
        win.Closed += (_, _) => cts.Cancel();
        string? searchedQuery = null, searchedId = null;
        var busy = false;
        ok.Click += async (_, _) =>
        {
            if (busy) return;
            f.Hint.Text = "";
            status.Text = "";
            if (_monitors is null)
            {
                f.Hint.Text = "The monitors are not running (monitors.json was not read).";
                return;
            }
            if (_e.Stats is null)
            {
                f.Hint.Text = "Still starting - try again in a moment.";
                return;
            }
            if (FormToBase(f, out var problem) is not { } spec)
            {
                f.Hint.Text = problem;
                return;
            }
            var minutes = every.SelectedItem is ComboBoxItem { Tag: int m } ? m : MonitorDefaultMinutes;
            var offlineDays = offline.SelectedItem is ComboBoxItem { Tag: int od } ? od : PoE2PriceTool.Monitoring.MonitorSpec.DefaultOfflineDays;
            busy = true;
            ok.IsEnabled = false;
            status.Text = "Searching the trade site (the app waits its turn if the site's limit is near) ...";
            try
            {
                var query = await _e.BaseTracker.BuildQueryAsync(spec, cts.Token);
                // T79: a monitor's search asks sellers "any" (in person or instant buyout, online or offline), whatever Settings' sellers are.
                // CLAUDE-CHOICE(monitor-new-asks-any): the New monitor window's one search is sent with "any" too, so the search id it keeps says what its
                // runs ask (each run sets "any" anyway, MonitorService.QueryOf); the window has no Sellers box to change | IMPLIES: its "Open search" on
                // the site shows offline sellers too.
                PoE2PriceTool.Monitoring.MonitorService.AskAnySellers(query);
                var text = query.ToJsonString();
                // CLAUDE-CHOICE(monitor-new-search-kept): OK again on the same search (after the monitor could not be added, say) uses the id it already
                // has, so one search is never sent twice.
                if (text != searchedQuery || searchedId is null)
                {
                    var search = await _e.Trade.SearchAsync(_e.Settings.League, query, cts.Token);
                    if (string.IsNullOrEmpty(search.Id))
                    {
                        f.Hint.Text = "The trade site gave no search id for it, so no monitor was added.";
                        return;
                    }
                    (searchedQuery, searchedId) = (text, search.Id);
                    Log.Info($"New monitor: searched for {Describe(spec)} - {search.Total} listed (search {search.Id})");
                }
                // The window closed while it searched: no monitor (the search itself was already spent).
                if (cts.IsCancellationRequested) return;
                // CLAUDE-CHOICE(monitor-new-add-direct): MonitorService.Add itself (what AddMonitor calls), so the window's own interval is used and a
                // refusal shows here with the window still open; the page's note and selection then as AddMonitor sets them.
                var link = $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(_e.Settings.League)}/{searchedId}";
                if (_monitors.Add(link, spec.Name, minutes, out var why, start: !TestMode, offlineDays: offlineDays) is not { } run) // a check run never starts a monitor (T-17A F3)
                {
                    f.Hint.Text = why;
                    return;
                }
                MonitorAddNote.Text = $"\"{run.Spec.Name}\" runs every {MinutesText(run.Spec.IntervalMinutes)} while the app is open.";
                SelectMonitor(run);
                win.Close();
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                // the window was closed: nothing added
            }
            catch (Exception ex)
            {
                f.Hint.Text = $"The search was not made, so no monitor was added: {ex.Message}";
                Log.Error("price monitor", "New monitor: the search failed: " + ex.Message, ex, new { spec.Name, spec.ItemClass, spec.BaseType, league = _e.Settings.League });
            }
            finally
            {
                busy = false;
                ok.IsEnabled = true;
                status.Text = "";
            }
        };

        _monitorForm = f;
        try
        {
            if (_builderBases is null) _ = LoadBuilderBasesAsync();
            DrawForm(f);
            win.ShowDialog();
        }
        finally
        {
            _monitorForm = null;
        }
    }
}
