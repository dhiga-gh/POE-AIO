using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.GameArt;
using PoE2PriceTool.Live;
using PoE2PriceTool.Monitoring;

namespace PoE2PriceTool.App;

/// <summary>
/// One price monitor in its list. Its lines change in place (PropertyChanged) while a run goes, so the list is not rebuilt under his clicks.
/// </summary>
public sealed class MonitorRow(MonitorRun run) : INotifyPropertyChanged
{
    public MonitorRun Run { get; } = run;
    public string Name { get; private set; } = "";
    /// <summary>The first letter of its name, in the item's square (monitor-art-stand-in).</summary>
    public string Letter { get; private set; } = "";
    /// <summary>The ring of the item's square: its items' rarity colour (the latest run's first listing).</summary>
    public Brush? Rim { get; private set; }
    /// <summary>Running (the "on" pill) or stopped ("off").</summary>
    public bool On { get; private set; }
    public Visibility OnVisibility => On ? Visibility.Visible : Visibility.Collapsed;
    public Visibility OffVisibility => On ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>What it searches for, in short (MonitorService.ShortSettings).</summary>
    public string Settings { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string Info { get; private set; } = "";
    /// <summary>What its run is doing, under the loading bar.</summary>
    public string Activity { get; private set; } = "";
    public bool Busy { get; private set; }
    public Visibility BusyVisibility => Busy ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// The item's picture from the game's files (GameArtImages), null until it comes - the row's square shows it over the letter. NEEDS the row template
    /// in MainWindow.xaml to bind it (an Image bound to Picture in the square, the letter bound to LetterVisibility); without that the letter stays.
    /// </summary>
    public ImageSource? Picture { get; private set; }
    public Visibility LetterVisibility => Picture is null ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>Which listing's picture the row asked for (MonItemArtKey); a picture that comes for another is not shown.</summary>
    internal string ArtKey = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetPicture(ImageSource? picture)
    {
        if (ReferenceEquals(Picture, picture)) return;
        Picture = picture;
        Raise(nameof(Picture));
        Raise(nameof(LetterVisibility));
    }

    /// <summary>The first letter or digit of a name, in capitals ("?" when it has none).</summary>
    public static string LetterOf(string name) => name.FirstOrDefault(char.IsLetterOrDigit) is var c && c != default ? char.ToUpperInvariant(c).ToString() : "?";

    public void Set(string name, Brush rim, bool on, string settings, string status, string info, bool busy, string activity)
    {
        Change(Name, name, v => Name = v, nameof(Name));
        Change(Letter, LetterOf(name), v => Letter = v, nameof(Letter));
        Change(Settings, settings, v => Settings = v, nameof(Settings));
        Change(Status, status, v => Status = v, nameof(Status));
        Change(Info, info, v => Info = v, nameof(Info));
        Change(Activity, activity, v => Activity = v, nameof(Activity));
        if (!ReferenceEquals(Rim, rim))
        {
            Rim = rim;
            Raise(nameof(Rim));
        }
        if (On != on)
        {
            On = on;
            Raise(nameof(On));
            Raise(nameof(OnVisibility));
            Raise(nameof(OffVisibility));
        }
        if (Busy != busy)
        {
            Busy = busy;
            Raise(nameof(Busy));
            Raise(nameof(BusyVisibility));
        }
    }

    void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    void Change(string old, string value, Action<string> set, string property)
    {
        if (old == value) return;
        set(value);
        Raise(property);
    }
}

/// <summary>
/// The Price monitor page. Dillon 12-06 02:32: "Adding to the tools, I would love to do like a screening search on something. And what it would do is it
/// would like run the search, and then it would catalog the items that are there, and then it would run the search again ... it's every 30 minutes or
/// every 60 minutes. And then it takes note of which ones left and which ones stayed. And if like prices dropped on some of them." / "Then we could
/// like keep track of what items are actually selling for. This would be like its own tab, like price monitor, maybe is what we call it."
/// The searches run in MonitorService (Core), off the window's thread; this page adds them, lists them and shows the selected one.
/// Drawn in the approved look (design/mockups/07_price_monitor.png; Dillon 12-06: "Otherwise, this looks good."): the page's TabItem in MainWindow.xaml
/// holds both cards and the chosen monitor's header; this file draws the rest of the right card.
/// </summary>
public partial class MainWindow
{
    MonitorService? _monitors;

    /// <summary>The detail's loading line, updated in place as the selected monitor's run goes (Progressed).</summary>
    TextBlock? _monitorActivity;
    MonitorRun? _monitorActivityRun;
    /// <summary>The detail's bar while the shown monitor's run goes: it fills by the listings fetched (and moves on its own only while it searches).</summary>
    ProgressBar? _monitorBar;

    /// <summary>Each search's "Searches for" lines (SearchText), read off the window's thread; Named false until the site's lists were there.</summary>
    readonly Dictionary<string, (IReadOnlyList<SearchLine> Lines, bool Named)> _monitorSearchLines = [];
    readonly HashSet<string> _monitorDescribing = [];
    readonly Dictionary<string, string> _monitorShortSettings = [];

    /// <summary>
    /// The saved monitors are read and listed; each one that is on starts (its first run when its interval has passed since its last recorded run).
    /// Check runs (TestMode) list them and read their data files but never start one, so a check never searches.
    /// </summary>
    void StartMonitors()
    {
        _monitors = new MonitorService(_e) { SoldKept = MonitorSoldCards };
        try { _monitors.Load(); }
        catch (Exception ex)
        {
            MonitorAddNote.Text = "monitors.json was not read: " + ex.Message;
            Log.Error("price monitor", "monitors.json was not read", ex);
            _monitors = null;
            return;
        }
        if (TestMode) Dispatcher.BeginInvoke(StartMonitorPageChecks, System.Windows.Threading.DispatcherPriority.ApplicationIdle); // T60 / T66a checks
        // Both come from the thread pool (a monitor's runs work there); the page is drawn on the window's thread.
        _monitors.Changed += run => Dispatcher.InvokeAsync(() => MonitorChanged(run));
        _monitors.Progressed += run => Dispatcher.InvokeAsync(() => ShowMonitorProgress(run));
        // The game's pictures are asked for only while the page is on screen (MonArt); when it comes up, the rows and the detail ask for theirs.
        Pages.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, Pages) && MonitorOnScreen) ShowMonitors();
        };
        ShowMonitors();
        if (TestMode)
        {
            foreach (var run in _monitors.Runs) _ = LoadMonitorHistoryAsync(run);
            // CLAUDE-CHOICE(monitor-sold-check-hook): Claude's check runs only - POE2PT_MONITOR_SOLD_CHECK=1 writes one "SOLD CHECK" line per monitor to the
            // log: its data file folded run by run through the running monitor's update (WithRun) against the read from the file's end
            // (MonitorService.CheckRecentSold), off the window's thread; nothing is searched or written. | IMPLIES: the player's app never has TestMode.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_SOLD_CHECK") == "1")
                foreach (var run in _monitors.Runs)
                {
                    var (name, path) = (run.Spec.Name, MonitorService.FileFor(run.Spec));
                    _ = Task.Run(() =>
                    {
                        try { Log.Info($"SOLD CHECK {name}: {MonitorService.CheckRecentSold(path, MonitorSoldCards)}"); }
                        catch (Exception ex) { Log.Error("price monitor", $"SOLD CHECK {name}: failed", ex); }
                    });
                }
            // CLAUDE-CHOICE(monitor-history-files-check): Claude's check runs only - POE2PT_MONITOR_HISTORY_FILES=<folder> reads every .jsonl monitor file in
            // that folder as the app reads a monitor's record, with the listings' histories, off the window's thread, and writes one "HISTORY FILE" line per
            // file: runs read, lines not read, listings tracked, how many have a history, the longest, the trend, and the read timed as before and with the
            // histories (MonitorService.CheckHistoryFile) - counts only, no seller; nothing is searched or written. | IMPLIES: the player's app never has TestMode.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_HISTORY_FILES") is { Length: > 0 } historyFolder)
                _ = Task.Run(() =>
                {
                    Func<string, double, double?> rate = (currency, amount) => _e.ToExalted(new PoE2PriceTool.Net.Price(amount, currency, ""));
                    foreach (var file in Directory.GetFiles(historyFolder, "*.jsonl").Order(StringComparer.Ordinal))
                    {
                        try { Log.Info($"HISTORY FILE {Path.GetFileName(file)} ({new FileInfo(file).Length / 1024} KB): {MonitorService.CheckHistoryFile(file, rate)}"); }
                        catch (Exception ex) { Log.Error("price monitor", $"HISTORY FILE {Path.GetFileName(file)}: failed", ex); }
                    }
                    Log.Info("HISTORY FILES done");
                });
            // CLAUDE-CHOICE(monitor-live-check-hook): Claude's check runs only - POE2PT_MONITOR_LIVE_CHECK=1 writes "LIVE CHECK" lines per monitor: its file's
            // runs but the last read as the app reads them, the last added as a run adds it, against the whole file read (MonitorService.CheckLiveFold),
            // off the window's thread; nothing is searched or written. | IMPLIES: the player's app never has TestMode.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_LIVE_CHECK") == "1")
                foreach (var run in _monitors.Runs)
                {
                    var (name, path) = (run.Spec.Name, MonitorService.FileFor(run.Spec));
                    _ = Task.Run(() =>
                    {
                        Func<string, double, double?> rate = (currency, amount) => _e.ToExalted(new PoE2PriceTool.Net.Price(amount, currency, ""));
                        try { foreach (var line in MonitorService.CheckLiveFold(path, rate)) Log.Info($"LIVE CHECK {name}: {line}"); }
                        catch (Exception ex) { Log.Error("price monitor", $"LIVE CHECK {name}: failed", ex); }
                    });
                }
            // CLAUDE-CHOICE(monitor-reread-check-hook): Claude's check runs only - POE2PT_MONITOR_REREAD_CHECK=1 writes "REREAD CHECK" lines: a made-up
            // monitor run four times through the run's own path with the trade site's answers from stand-ins (MonitorService.CheckRereadAsync, T52) -
            // a listing repriced on its own id read and shown "repriced lower", its first-seen time and history kept - off the window's thread; no request,
            // only the check's own file in the check's data folder written. | IMPLIES: the player's app never has TestMode.
            // It writes a monitor file in the data folder, so it runs only with POE2PT_DATA set (a check copy), never in his data folder.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_REREAD_CHECK") == "1" && Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 })
                Log.Warn("REREAD CHECK not run: POE2PT_DATA is not set, and the check writes a monitor file in the data folder (set it to a copy).");
            else if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_REREAD_CHECK") == "1")
                _ = Task.Run(async () =>
                {
                    try
                    {
                        Func<string, double, double?> rate = (currency, amount) => _e.ToExalted(new PoE2PriceTool.Net.Price(amount, currency, ""));
                        var (lines, track, same, different) = await MonitorService.CheckRereadAsync(_e, rate);
                        foreach (var line in lines) Log.Info($"REREAD CHECK {line}");
                        // The page's pill word for listing 01's change (MonChangeWord, as its card draws it).
                        var step = track is { Steps.Count: > 1 } t ? t.Steps[^1] : null;
                        var pill = step is null ? "no change" : MonChangeWord(step.Kind == MonitorComparison.Dropped, step.SameId);
                        var ok = pill == "repriced lower";
                        if (ok) same++;
                        else different++;
                        Log.Info($"REREAD CHECK listing 01's pill: app \"{pill}\"  |  expected \"repriced lower\"  ->  {(ok ? "SAME" : "DIFFERENT")}");
                        Log.Info($"REREAD CHECK done: {same} SAME, {different} DIFFERENT");
                    }
                    catch (Exception ex) { Log.Error("price monitor", "REREAD CHECK failed", ex); }
                });
            // CLAUDE-CHOICE(monitor-t78-check-hook): Claude's check runs only - POE2PT_MONITOR_T78_CHECK=1 writes "T78 CHECK" lines, "T80 CHECK" lines (the offline filter: CheckOfflineAsync) (gone for 6 h, then
            // sold; sold prices in their own currency: MonitorService.CheckGoneSold) and "T79 CHECK" lines (every monitor's run asks sellers "any"; the
            // first "any" run is a baseline: CheckAnySellersAsync, its search and fetch stand-ins, no request; with POE2PT_DATA set only, as it writes
            // its own monitor files there); POE2PT_MONITOR_T78_FILES=<folder> writes one "T78 FILE" line of counts per .jsonl file in it - no seller,
            // no item name. Off the window's thread. | IMPLIES: the player's app never has TestMode.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_T78_CHECK") == "1")
                _ = Task.Run(async () =>
                {
                    try { foreach (var line in MonitorService.CheckGoneSold()) Log.Info($"T78 CHECK {line}"); }
                    catch (Exception ex) { Log.Error("price monitor", "T78 CHECK failed", ex); }
                    if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 })
                    {
                        Log.Warn("T79 CHECK not run: POE2PT_DATA is not set, and the check writes monitor files in the data folder (set it to a copy).");
                        return;
                    }
                    try { foreach (var line in await MonitorService.CheckAnySellersAsync(_e)) Log.Info($"T79 CHECK {line}"); }
                    catch (Exception ex) { Log.Error("price monitor", "T79 CHECK failed", ex); }
                    try { foreach (var line in await MonitorService.CheckOfflineAsync(_e)) Log.Info($"T80 CHECK {line}"); }
                    catch (Exception ex) { Log.Error("price monitor", "T80 CHECK failed", ex); }
                });
            // F6's check (TestMode only): POE2PT_MONITOR_DAYS_CHECK=1 sets the first monitor's offline days to 14 through its box's handler, reads
            // monitors.json again with a new service, then sets 7 back - "T80 DAYS CHECK" lines. It writes the check copy's monitors.json only.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_DAYS_CHECK") == "1" && _monitors.Runs.FirstOrDefault() is { } daysRun)
                Dispatcher.BeginInvoke(() =>
                {
                    int Reloaded()
                    {
                        var again = new MonitorService(_e);
                        again.Load();
                        return again.Runs.FirstOrDefault(x => x.Spec.SearchId == daysRun.Spec.SearchId && x.Spec.League == daysRun.Spec.League)?.Spec.OfflineDays ?? -1;
                    }
                    var before = daysRun.Spec.OfflineDays;
                    SetMonitorOfflineDays(daysRun, 14);
                    var at14 = Reloaded();
                    SetMonitorOfflineDays(daysRun, before);
                    var back = Reloaded();
                    var ok = at14 == 14 && back == before;
                    Log.Info($"T80 DAYS CHECK {daysRun.Spec.Name}: app {before} -> set 14, read again {at14}; set {before} back, read again {back}  |  expected 14, then {before}  ->  {(ok ? "SAME" : "DIFFERENT")}");
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_T78_FILES") is { Length: > 0 } t78Folder)
                _ = Task.Run(() =>
                {
                    Func<string, double, double?> rate = (currency, amount) => _e.ToExalted(new PoE2PriceTool.Net.Price(amount, currency, ""));
                    foreach (var file in Directory.GetFiles(t78Folder, "*.jsonl").Order(StringComparer.Ordinal))
                    {
                        try { Log.Info($"T78 FILE {Path.GetFileName(file)}: {MonitorService.CheckFileGoneSold(file, rate)}"); }
                        catch (Exception ex) { Log.Error("price monitor", $"T78 FILE {Path.GetFileName(file)}: failed", ex); }
                    }
                    Log.Info("T78 FILES done");
                });
            // CLAUDE-CHOICE(monitor-new-check-hook): Claude's check runs only - POE2PT_MONITOR_NEW=1 opens the "New monitor" window (its builder is the
            // Crafting bases page's, LayOutForm) for POE2PT_DIALOG_SHOTS to picture; it closes by itself after 6 s, before OK, so nothing is searched.
            // | IMPLIES: the player's app never has TestMode.
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_NEW") == "1")
                Dispatcher.BeginInvoke(() =>
                {
                    var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                    closer.Tick += (_, _) =>
                    {
                        closer.Stop();
                        foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
                    };
                    closer.Start();
                    // T80's check picture: with POE2PT_MONITOR_NEW_END=1 the window's form is scrolled to its end after 3 s, so its "(closing)" picture
                    // shows the interval and the offline days at the form's bottom.
                    if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_NEW_END") == "1")
                    {
                        var scroller = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                        scroller.Tick += (_, _) =>
                        {
                            scroller.Stop();
                            static IEnumerable<DependencyObject> Below(DependencyObject at)
                            {
                                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                                {
                                    var child = VisualTreeHelper.GetChild(at, i);
                                    yield return child;
                                    foreach (var deeper in Below(child)) yield return deeper;
                                }
                            }
                            foreach (var w in OwnedWindows.OfType<Window>())
                                foreach (var scroll in Below(w).OfType<ScrollViewer>()) scroll.ScrollToEnd();
                        };
                        scroller.Start();
                    }
                    MonitorNew_Click(this, new RoutedEventArgs());
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        else _monitors.StartSaved();
    }

    async Task LoadMonitorHistoryAsync(MonitorRun run)
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await (_monitors?.LoadHistoryAsync(run) ?? Task.CompletedTask);
            if (TestMode) Log.Info($"MONITOR READ {run.Spec.Name}: its record read in {clock.ElapsedMilliseconds} ms ({run.History.Counts().Tracks} listings tracked)");
            ShowMonitors();
        }
        catch (Exception ex)
        {
            Log.Error("price monitor", $"{run.Spec.Name}: its data file was not read", ex, new { monitor = run.Spec.Name, league = run.Spec.League, searchId = run.Spec.SearchId });
        }
    }

    /// <summary>A brush of the design (Theme/Tokens.xaml) or of the page's own see-through ones (monitor-local-brushes, the TabItem's resources).</summary>
    Brush MonBrush(string key) => (Brush)MonitorPage.FindResource(key);

    /// <summary>
    /// The intervals offered, in minutes. Dillon 12-06 03:26: "can we set it up instead where it's something like we just give more time options, like
    /// every 5 minutes? And then maybe just for our testing here, we can do every minute, and I'll turn it off afterwards" (his 02:32 "every 30 minutes
    /// or every 60 minutes" stay among them).
    /// CLAUDE-CHOICE(monitor-intervals): 1, 5, 10, 15, 30 and 60 minutes, 30 chosen at the start, the same list when adding and for each monitor;
    /// monitors.json can still hold any whole minutes from 1 (a monitor saved with another shows its own as an extra choice).
    /// </summary>
    static readonly int[] MonitorIntervals = [1, 5, 10, 15, 30, 60];
    const int MonitorDefaultMinutes = 30;

    static string MinutesText(int m) => m == 1 ? "1 minute" : $"{m} minutes";

    /// <summary>Fills an interval box with the choices (and "extra", when it is not one of them), the given minutes selected.</summary>
    static void FillIntervalBox(ComboBox box, int selected)
    {
        box.Items.Clear();
        foreach (var m in MonitorIntervals.Append(selected).Distinct().Order())
        {
            var option = new ComboBoxItem { Content = MinutesText(m), Tag = m };
            box.Items.Add(option);
            if (m == selected) box.SelectedItem = option;
        }
    }

    /// <summary>The add area's interval box (its two XAML items replaced by the choices); called once, after InitializeComponent.</summary>
    void FillMonitorIntervals() => FillIntervalBox(MonitorEveryBox, MonitorDefaultMinutes);

    /// <summary>The add area's interval choice.</summary>
    int MonitorMinutes() => (MonitorEveryBox.SelectedItem as ComboBoxItem)?.Tag is int m ? m : MonitorDefaultMinutes;

    /// <summary>
    /// A monitor's interval changed from its side of the page; saved to monitors.json, and a running monitor's next run counted from its last run by
    /// the new interval.
    /// CLAUDE-CHOICE(monitor-interval-change): the change restarts a running monitor's timer (Stop, then Start - both save monitors.json); a stopped
    /// one stays stopped (Stop again only saves). While a run is going, its box is greyed out, so a change never cuts a run short.
    /// </summary>
    /// <summary>F6: the monitor's offline-days box (its side of the page).</summary>
    ComboBox MonitorDaysBox(MonitorRun r)
    {
        var box = new ComboBox { IsEnabled = !r.Busy,
            ToolTip = "An in-person listing whose seller is offline and that was listed more than this many days ago is left out: never counted as gone or sold (saved in monitors.json)." };
        foreach (var d in new[] { MonitorSpec.DefaultOfflineDays, 14, 30 }.Append(r.Spec.OfflineDays).Distinct().Order())
            box.Items.Add(new ComboBoxItem { Content = $"{d} days", Tag = d, IsSelected = d == r.Spec.OfflineDays });
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: int d }) SetMonitorOfflineDays(r, d);
        };
        return box;
    }

    /// <summary>F6: a monitor's offline days set from its box, saved at once.</summary>
    void SetMonitorOfflineDays(MonitorRun run, int days)
    {
        if (_monitors is null || run.Spec.OfflineDays == days) return;
        _monitors.SetOfflineDays(run, days);
        MonitorAddNote.Text = $"\"{run.Spec.Name}\" leaves out offline sellers' in-person listings older than {days} days from its next run.";
    }

    void SetMonitorInterval(MonitorRun run, int minutes)
    {
        if (_monitors is null || run.Busy || run.Spec.IntervalMinutes == minutes) return;
        run.Spec.IntervalMinutes = minutes;
        var wasRunning = run.Running;
        if (wasRunning)
        {
            _monitors.Stop(run);
            _monitors.Start(run);
        }
        else if (!run.Spec.On) _monitors.Stop(run); // a stopped monitor: Stop again only saves monitors.json
        // else: on but never started (a check run, TestMode) - the new interval stays in memory, so a check never turns his monitor off
        Log.Info($"Price monitor {run.Spec.Name}: every {minutes} minutes now");
        MonitorAddNote.Text = $"\"{run.Spec.Name}\" now runs every {MinutesText(minutes)}{(wasRunning ? "" : " when it is started")}.";
    }

    static string MonWhen(DateTime? utc)
    {
        if (utc is not { } u) return "none yet";
        var local = u.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("HH:mm") : local.ToString("ddd HH:mm");
    }

    static string MonNext(MonitorRun r) =>
        !r.Running ? "-"
        : MonWaiting(r) is { } room ? $"{MonWhen(room.AtUtc)} (waiting for room)"
        : r.NextRunUtc is { } next && next > DateTime.UtcNow ? MonWhen(next) : "now";

    /// <summary>The monitor's wait for room while it is still ahead; a wait whose time has passed is not shown (the timer is about to run it, or - a
    /// monitor that is off - Run now can go again).</summary>
    static PoE2PriceTool.Net.RequestGuard.Room? MonWaiting(MonitorRun r) => r.RoomWait is { } w && w.AtUtc > DateTime.UtcNow ? w : null;

    /// <summary>
    /// A monitor waiting for room, in full - Dillon 12-06 08:28: "it's telling me that like the life sprig here is the request guard is pacing them. Is
    /// this true for this one? I'm looking at the totals in the bottom right. I'm not seeing that we're close to it". The time only, no "in N minutes":
    /// the line is drawn once and would go stale.
    /// </summary>
    static string MonRoomLine(MonitorRun r, PoE2PriceTool.Net.RequestGuard.Room room) =>
        $"Waiting for room until {MonWhen(room.AtUtc)}: {MonitorService.RoomWhy(room)}. " +
        (r.Running ? "It runs by itself then." : "It is off: press Run now again after then, or Start it.");

    /// <summary>A search's settings in short, worked once per search id.</summary>
    string MonitorShort(MonitorRun r)
    {
        if (_monitors is null) return "";
        if (!_monitorShortSettings.TryGetValue(r.Spec.SearchId, out var s))
            _monitorShortSettings[r.Spec.SearchId] = s = _monitors.ShortSettings(r.Spec.SearchId);
        return s;
    }

    /// <summary>
    /// A row in the list as 07 draws it: the name with its on / off pill, "every 30 min · last run 23:08 · next run 23:38", then what the latest run
    /// found; the bar and its line while a run goes.
    /// </summary>
    void UpdateMonitorRow(MonitorRow row)
    {
        var r = row.Run;
        var (latest, comparison, _) = r.State;
        var status = $"every {r.Spec.IntervalMinutes} min  ·  last run {MonWhen(latest?.Time)}  ·  next run {MonNext(r)}";
        string info;
        if (latest is not { } rec) info = r.HistoryLoaded || !r.Running ? "no run yet" : "reading its record ...";
        else if (comparison is not { } c) info = $"{rec.Total} listed  ·  first run: {rec.Listings.Count} catalogued";
        else info = $"{rec.Total} listed  ·  latest: {c.Count(MonitorComparison.Gone)} gone, {c.Count(MonitorComparison.Dropped)} relisted lower, " +
                    $"{c.Count(MonitorComparison.Raised)} relisted higher";
        if (r.LastError != null) info += "  ·  the last run failed";
        if (!r.Busy && MonWaiting(r) is { } room) info += $"  ·  waiting for room until {MonWhen(room.AtUtc)}";
        var busy = r.Busy;
        row.Set(r.Spec.Name, MonRarity(MonRarityOf(latest), rim: true), r.Running, MonitorShort(r), status, info, busy, busy ? r.Activity ?? "running ..." : "");
        // The row's picture: its latest run's first listing's (as its ring's rarity); kept while that listing's art is the same.
        if (latest?.Listings.FirstOrDefault() is { } first)
        {
            var key = MonItemArtKey(first, MonitorItem(first));
            if (key != row.ArtKey)
            {
                row.ArtKey = key;
                row.SetPicture(null);
            }
            if (row.Picture is null)
                MonItemArt(first, row.SetPicture, () => row.ArtKey == key && MonitorList.ItemsSource is List<MonitorRow> shown && shown.Contains(row));
        }
        else if (row.ArtKey.Length > 0)
        {
            row.ArtKey = "";
            row.SetPicture(null);
        }
    }

    /// <summary>The list, kept to the same selection, and the selected monitor's side (after his own actions: add, start, stop, remove, Run now).</summary>
    void ShowMonitors()
    {
        ShowMonitorRows();
        RedrawMonitorDetail();
    }

    /// <summary>A monitor changed (from its run, off the window's thread): its row; the detail only when it is the one shown.</summary>
    void MonitorChanged(MonitorRun run)
    {
        ClearMonitorWaitNoteIfRan(run); // T66a
        if (ShowMonitorRows() || run == SelectedMonitor) RedrawMonitorDetail();
    }

    /// <summary>The list's rows: updated in place when they are the same monitors; true when the list was built again (a monitor added or removed).</summary>
    bool ShowMonitorRows()
    {
        if (_monitors is null) return false;
        MonitorCountText.Text = $"MONITORS  ·  {_monitors.Runs.Count}";
        var selected = SelectedMonitor;
        if (MonitorList.ItemsSource is List<MonitorRow> had && had.Select(x => x.Run).SequenceEqual(_monitors.Runs))
        {
            foreach (var row in had) UpdateMonitorRow(row);
            return false;
        }
        var rows = _monitors.Runs.Select(r => new MonitorRow(r)).ToList();
        foreach (var row in rows) UpdateMonitorRow(row);
        MonitorList.ItemsSource = rows;
        Theme.Motion.RiseNew(MonitorList, "monitor list", x => ((MonitorRow)x).Run); // T166: a monitor added rises in; the ones it had stay still
        MonitorList.SelectedItem = rows.FirstOrDefault(x => x.Run == selected) ?? rows.FirstOrDefault();
        return true;
    }

    /// <summary>The detail's interval box, and whether a redraw waits for its dropdown to close.</summary>
    ComboBox? _monitorEvery;
    bool _monitorDetailPending;

    /// <summary>
    /// The detail drawn again - but never while its interval box's dropdown is open under his click: then it waits until the dropdown closes.
    /// </summary>
    void RedrawMonitorDetail()
    {
        if (_monitorEvery is { IsDropDownOpen: true })
        {
            _monitorDetailPending = true;
            return;
        }
        ShowMonitorDetail();
    }

    /// <summary>A run's loading line moved on: its row and, when it is the one shown, the detail's line - nothing else is redrawn.</summary>
    void ShowMonitorProgress(MonitorRun run)
    {
        if (MonitorList.ItemsSource is List<MonitorRow> rows && rows.FirstOrDefault(x => x.Run == run) is { } row) UpdateMonitorRow(row);
        if (_monitorActivity is { } line && _monitorActivityRun == run && run.Busy)
        {
            line.Text = run.Activity ?? "running ...";
            if (_monitorBar is { } bar) FillMonitorBar(bar, run);
        }
    }

    void SelectMonitor(MonitorRun run)
    {
        ShowMonitors();
        if (MonitorList.ItemsSource is IEnumerable<MonitorRow> rows && rows.FirstOrDefault(x => x.Run == run) is { } row) MonitorList.SelectedItem = row;
    }

    /// <summary>The run's bar: filled by the listings fetched while it fetches; moving on its own only while it reads, searches or writes (seconds).</summary>
    static void FillMonitorBar(ProgressBar bar, MonitorRun r)
    {
        bar.IsIndeterminate = r.FetchOf == 0;
        bar.Maximum = Math.Max(1, r.FetchOf);
        bar.Value = Math.Min(r.FetchDone, bar.Maximum);
    }

    MonitorRun? SelectedMonitor => (MonitorList.SelectedItem as MonitorRow)?.Run;

    void MonitorList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        ShowMonitorDetail();
        // T166 (his pick A; UAN12): another monitor picked - its detail and change cards slide in from its side in the list (the same one redrawn moves nothing).
        Theme.Motion.Switched(MonitorDetailBody, "monitor detail", SelectedMonitor, MonitorList.SelectedIndex, closed: SelectedMonitor is null);
    }

    /// <summary>
    /// The selected monitor - Dillon 12-06 06:50: "we should probably put the generic statistics at the top instead for it all, just so you can see it as
    /// a whole" / "they need to show what the settings are as well". As 07 draws it: the header (its square, name, on / off, league, since, runs, last
    /// and next run, its interval and buttons); the loading bar while a run goes; side by side what it searches for and what they sell for; the latest
    /// run's line; then the changes - the latest sold (kept from run to run) and the latest run's relisted higher - as cards that fill the card down to
    /// its bottom.
    /// </summary>
    void ShowMonitorDetail()
    {
        var drawClock = System.Diagnostics.Stopwatch.StartNew();
        _monitorCardFigures.Clear();
        var d = MonitorDetail.Children;
        d.Clear();
        MonitorChanges.Content = null;
        MonitorEverySlot.Content = null;
        MonitorDaysSlot.Content = null;
        _monitorActivity = null;
        _monitorActivityRun = null;
        _monitorBar = null;
        _monitorEvery = null;
        _monitorDetailPending = false;
        // A new drawing: a picture asked for by the one before is not put into it (MonArt's stillWanted), and the header's square shows its letter again
        // until its picture is there.
        var gen = ++_monitorDetailGen;
        MonitorHeadIcon.Child = MonitorHeadLetter;
        var r = SelectedMonitor;
        MonitorRunNowButton.IsEnabled = r is { Busy: false };
        MonitorOpenButton.IsEnabled = r != null;
        MonitorStartStopButton.IsEnabled = r != null;
        MonitorRemoveButton.IsEnabled = r != null;
        MonitorStartStopButton.Content = r is { Running: true } ? "Stop" : "Start";
        // No monitor chosen: no "Every" box beside the greyed buttons (review U2 finding 6).
        MonitorEveryPill.Visibility = r is null ? Visibility.Collapsed : Visibility.Visible;
        MonitorDaysPill.Visibility = MonitorEveryPill.Visibility;
        if (r is null)
        {
            MonitorHeadTitle.Text = "No monitor yet";
            MonitorHeadTitle.ToolTip = null;
            MonitorHeadSub.Text = "";
            MonitorHeadSub.ToolTip = null;
            MonitorHeadLetter.Text = "";
            MonitorHeadIcon.BorderBrush = MonBrush("OutlineStrong");
            MonitorHeadOn.Visibility = Visibility.Collapsed;
            MonitorHeadOff.Visibility = Visibility.Collapsed;
            ShowMonitorTrend(null);
            // A mistake in monitors.json (MonitorService.LoadError, the price tool session's round 4 item): the file was skipped and is never written over.
            MonitorChanges.Content = _monitors?.LoadError is { } mistake
                ? MonText($"monitors.json has a mistake: {mistake} - correct it and restart; until then nothing new is kept.", 13, MonBrush("VerdictWorse"))
                : MonText("Make a new one, add the search open in the browser, or paste a trade search link on the left.", 13, MonBrush("OnSurfaceMuted"));
            return;
        }
        var (latest, comparison, summary) = r.State;

        // The header: the item's square, the name and its on / off pill, then the league, since when, the runs and the run times.
        var rarity = MonRarityOf(latest);
        MonitorHeadIcon.BorderBrush = MonRarity(rarity, rim: true);
        MonitorHeadLetter.Text = MonitorRow.LetterOf(r.Spec.Name);
        MonitorHeadLetter.Foreground = MonRarity(rarity, rim: false);
        if (latest?.Listings.FirstOrDefault() is { } headListing)
            MonItemArt(headListing, img => MonitorHeadIcon.Child = MonArtImage(img, 3), () => gen == _monitorDetailGen);
        MonitorHeadTitle.Text = r.Spec.Name;
        MonitorHeadTitle.ToolTip = r.Spec.Name;
        MonitorHeadOn.Visibility = r.Running ? Visibility.Visible : Visibility.Collapsed;
        MonitorHeadOff.Visibility = r.Running ? Visibility.Collapsed : Visibility.Visible;
        var since = summary.Since is { } s ? s.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "-";
        MonitorHeadSub.Text = $"{r.Spec.League}  ·  since {since}  ·  {summary.Runs} run{(summary.Runs == 1 ? "" : "s")}  ·  last run {MonWhen(latest?.Time)}  ·  next run {MonNext(r)}";
        MonitorHeadSub.ToolTip = $"{MonitorHeadSub.Text}\nsearch {r.Spec.SearchId}";

        ShowMonitorTrend(r);

        // His 03:26 "more time options": each monitor's own interval, changed here (the add area's box sets a new one's).
        var every = new ComboBox { IsEnabled = !r.Busy, ToolTip = "How often this monitor runs (saved in monitors.json)" };
        FillIntervalBox(every, r.Spec.IntervalMinutes);
        var shown = r;
        every.SelectionChanged += (_, _) =>
        {
            if (every.SelectedItem is ComboBoxItem { Tag: int m }) SetMonitorInterval(shown, m);
        };
        // A redraw that came while its dropdown was open is done once it closes (after his pick has gone through).
        every.DropDownClosed += (_, _) =>
        {
            if (_monitorEvery == every && _monitorDetailPending) Dispatcher.InvokeAsync(RedrawMonitorDetail);
        };
        _monitorEvery = every;
        MonitorEverySlot.Content = every;
        // T80 (fix pass F6), his "maybe make it a configurable thing for the monitor": this monitor's offline days, beside its interval, saved in
        // monitors.json at once (MonitorService.SetOfflineDays).
        // CLAUDE-CHOICE(monitor-days-box-on-page): the New monitor window's 7 / 14 / 30, plus the monitor's own number when monitors.json has another
        // | IMPLIES: his 7 monitors (7 days each) can be set to 14 or 30 here; the "Searches for" box says the days.
        MonitorDaysSlot.Content = MonitorDaysBox(r);

        // His 06:50 "we need to put a little loading bar or something to show that it's not just stalled and broken".
        // His 08:28 "the bars need to be moving all the time if it's not actually doing anything at this moment because it's not meant to search this
        // point" - CLAUDE'S READING: a bar only while a run is going (it fills by the listings fetched); a monitor waiting for room has no bar, only the
        // line saying until when and why.
        if (r.Busy)
        {
            _monitorBar = new ProgressBar { Height = 6, Margin = new Thickness(0, 0, 0, 4) };
            FillMonitorBar(_monitorBar, r);
            d.Add(_monitorBar);
            _monitorActivity = MonText(r.Activity ?? "running ...", 11, MonBrush("OnSurfaceMuted"), margin: new Thickness(0, 0, 0, 10));
            _monitorActivityRun = r;
            d.Add(_monitorActivity);
        }
        else if (MonWaiting(r) is { } room) d.Add(MonNote(MonRoomLine(r, room), MonBrush("OnSurfaceMuted")));
        if (r.LastError != null)
            d.Add(MonNote($"The last run failed at {MonWhen(r.LastErrorUtc)}: {r.LastError}. It is tried again at the next interval (errors.jsonl in the data folder has the detail).",
                MonBrush("VerdictWorse")));

        // What it searches for (1 part), and what they sell for (2 parts), side by side at the top.
        var top = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        var searches = MonitorSearchesFor(r);
        searches.Margin = new Thickness(0, 0, 6, 0);
        var stats = MonitorStatistics(latest, summary);
        stats.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(stats, 1);
        top.Children.Add(searches);
        top.Children.Add(stats);
        d.Add(top);

        // Check runs only (monitor-changes-fixture): the run of its history with the most changes, so the change cards can be pictured.
        string? runTitle = null;
        if (MonitorShowChangesFixture && MonitorBusiestRun(r) is { } busiest)
        {
            (latest, comparison) = (busiest.Record, busiest.Comparison);
            runTitle = $"Check run: run {busiest.Index} of {busiest.Runs}, {MonWhen(busiest.Record.Time)} (the most changes)";
        }

        if (latest is not { } rec)
        {
            MonitorChanges.Content = MonText(r.Busy ? "The first run is going: see the line above." : r.Running ? "No run yet: the first comes at the next run time above." : "No run yet: Start it, or Run now.",
                13, MonBrush("OnSurfaceMuted"));
            return;
        }
        if (comparison is not { } c)
        {
            MonitorChanges.Content = MonText($"First run at {MonWhen(rec.Time)}: {rec.Listings.Count} listings catalogued ({rec.Total} listed). Changes show from the next run.",
                13, MonBrush("OnSurface"));
            return;
        }

        // His 06:50: "Ideally, we're just showing ones that have disappeared and what they disappeared at, or if they like got relisted higher. So we're
        // not, if they're basically the same, then we shouldn't really change it."
        d.Add(MonitorRunLine(rec, c, summary, runTitle));
        // T78: a gone card is "sold" once it stayed away 6 h to the latest run - the monitor's own latest, also when the check run shows an older run.
        MonitorChanges.Content = MonitorChangeCards(rec, c, r.RecentSold, r.History, r.State.Latest?.Time ?? rec.Time);
        MonitorMoveCheck(r);
        MonitorDrawTiming(r, drawClock);
        // CLAUDE-CHOICE(monitor-scroll-check): Claude's check runs only (TestMode) - POE2PT_MONITOR_SCROLL=end scrolls the detail's scroll area to its
        // bottom once it is laid out, so a picture shows the last sold cards | IMPLIES: the player's app never has TestMode; nothing else changes.
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_MONITOR_SCROLL") == "end")
        {
            // Tried every half second for 15 s: the page may not be shown (no scroll area yet) or not laid out (nothing to scroll) when this is drawn.
            var tries = 0;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (_, _) =>
            {
                DependencyObject? at = MonitorChanges;
                while (at != null && at is not ScrollViewer) at = VisualTreeHelper.GetParent(at);
                if (at is ScrollViewer { ScrollableHeight: > 0 } scroll) scroll.ScrollToEnd();
                if (++tries >= 30) timer.Stop();
            };
            timer.Start();
        }
    }

    /// <summary>
    /// CLAUDE-CHOICE(monitor-changes-fixture): Claude's check runs only (TestMode) - POE2PT_MONITOR_SHOW_CHANGES=1 makes the chosen monitor's detail show
    /// the run of its data file with the most changes (gone + relisted lower + relisted higher; the lower since round 16) instead of the latest, its line saying which run, so the change cards can
    /// be pictured (review U2 finding 2). The file is read and compared off the window's thread, as LoadHistoryAsync reads it (each run folded into the
    /// memory before the next is compared, MonitorService.Compare); the header, the list and the statistics stay the latest run's; nothing is searched
    /// or written. | IMPLIES: the player's app never has TestMode, so it never shows an older run as the latest.
    /// </summary>
    bool MonitorShowChangesFixture => TestMode && Environment.GetEnvironmentVariable("POE2PT_MONITOR_SHOW_CHANGES") == "1";

    readonly Dictionary<MonitorRun, (MonitorRecord Record, MonitorComparison Comparison, int Index, int Runs)?> _monitorBusiest = [];
    readonly HashSet<MonitorRun> _monitorBusiestReading = [];

    /// <summary>The monitor's run with the most changes once read (null until then, or when it has none); the first ask starts the read.</summary>
    (MonitorRecord Record, MonitorComparison Comparison, int Index, int Runs)? MonitorBusiestRun(MonitorRun r)
    {
        if (_monitorBusiest.TryGetValue(r, out var known)) return known;
        if (_monitorBusiestReading.Add(r)) _ = ReadMonitorBusiestAsync(r);
        return null;
    }

    async Task ReadMonitorBusiestAsync(MonitorRun r)
    {
        try
        {
            var path = MonitorService.FileFor(r.Spec);
            var found = await Task.Run(() => BusiestRunIn(path, (currency, amount) => _e.ToExalted(new PoE2PriceTool.Net.Price(amount, currency, ""))));
            _monitorBusiest[r] = found;
            if (found != null && r == SelectedMonitor) RedrawMonitorDetail();
        }
        catch (Exception ex)
        {
            _monitorBusiest[r] = null;
            Log.Error("price monitor", "check run: the run with the most changes was not read", ex, new { monitor = r.Spec.Name });
        }
        finally { _monitorBusiestReading.Remove(r); }
    }

    /// <summary>Every recorded run compared with the one before it (as MonitorService.ReadHistory compares them); the one with the most gone and
    /// relisted lower or higher listings, its place (1 = the first run) and how many runs the file holds.</summary>
    static (MonitorRecord Record, MonitorComparison Comparison, int Index, int Runs)? BusiestRunIn(string path, Func<string, double, double?> rateNow)
    {
        if (!File.Exists(path)) return null;
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
        var memory = new MonitorMemory();
        MonitorRecord? previous = null;
        (MonitorRecord Record, MonitorComparison Comparison, int Index)? best = null;
        int most = 0, index = 0;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            MonitorRecord? record;
            try { record = JsonSerializer.Deserialize<MonitorRecord>(line, json); }
            catch (JsonException) { continue; }
            if (record is null) continue;
            index++;
            if (previous != null)
            {
                memory.Fold(previous);
                var c = MonitorService.Compare(previous, record, memory, rateNow);
                var changes = c.Count(MonitorComparison.Gone) + c.Count(MonitorComparison.Dropped) + c.Count(MonitorComparison.Raised);
                if (changes > most)
                {
                    most = changes;
                    best = (record, c, index);
                }
            }
            previous = record;
        }
        return best is { } b ? (b.Record, b.Comparison, b.Index, index) : null;
    }

    /// <summary>
    /// The latest run's line (07): "Latest run, 23:08", "3 gone · 2 relisted or repriced lower · 1 relisted or repriced higher", then the kinds not shown as cards on one faint line; the legend of
    /// the item marks on the right.
    /// CLAUDE-CHOICE(other-counts-line): the kinds no longer shown keep their counts on one small line, so the run's whole result is still there.
    /// CLAUDE-CHOICE(monitor-run-notes-in-tooltip): the comparison's own notes (which two runs, how many fetched, at which rates a gone listing's exalts
    /// are, what "gone" can mean) and the "kept its id" count (his "we can test it too", 12-06) are in the line's tooltip, as 07 has no room for them.
    /// | IMPLIES: they show on hover only; the "kept its id" line under the cards is gone.
    /// </summary>
    DockPanel MonitorRunLine(MonitorRecord rec, MonitorComparison c, MonitorSummary summary, string? title = null)
    {
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var legend = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        foreach (var (glyph, brush, label) in MonStateKinds)
        {
            var mark = MonGlyph(glyph, 11, MonBrush(brush));
            mark.Margin = new Thickness(legend.Children.Count == 0 ? 0 : 12, 0, 4, 0);
            legend.Children.Add(mark);
            legend.Children.Add(MonText(label, 11, MonBrush("OnSurfaceMuted"), FontWeights.Medium));
        }
        DockPanel.SetDock(legend, Dock.Right);
        line.Children.Add(legend);

        var also = $"also: {c.Count(MonitorComparison.New)} new, " +
                   (c.Count(MonitorComparison.Baseline) > 0 ? $"{c.Count(MonitorComparison.Baseline)} first seen when the sellers became any (not new), " : "") +
                   (c.Count(MonitorComparison.LeftOut) > 0 ? $"{c.Count(MonitorComparison.LeftOut)} left out (seller offline, listed long ago: not gone), " : "") +
                   $"{c.Count(MonitorComparison.Stayed)} the same price, " +
                   $"{c.BackCount} came back{(c.BackAfterGoneCount > 0 ? $" ({c.BackAfterGoneCount} counted gone before: not sales)" : "")}, " +
                   $"{c.Count(MonitorComparison.TakenDown)} taken down by their seller (all of one seller's, {MonitorService.SellerLeftMin} or more), " +
                   $"{c.Count(MonitorComparison.NotSeen)} not seen (at the edge of the 100 cheapest)";
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new System.Windows.Documents.Run(title ?? $"Latest run, {MonWhen(rec.Time)}")
            { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = MonBrush("OnSurface") });
        text.Inlines.Add(new System.Windows.Documents.Run($"    {c.Count(MonitorComparison.Gone)} gone  ·  {c.Count(MonitorComparison.Dropped)} relisted or repriced lower  ·  " +
                                                          $"{c.Count(MonitorComparison.Raised)} relisted or repriced higher")
            { FontSize = 13, FontWeight = FontWeights.Medium, Foreground = MonBrush("VerdictEven") });
        text.Inlines.Add(new System.Windows.Documents.Run("    " + also) { FontSize = 11, Foreground = MonBrush("OnSurfaceFaint") });
        // T52: a run since 12-07 reads every listing (Held written); a run of T15 (b) said how many were already known; an older one only how many.
        var fetched = rec.Held is not null ? $"the cheapest {rec.Returned}: {MonitorService.FetchedText(rec)}"
            : rec.Fetched is { } f ? $"the cheapest {rec.Returned}: {f} fetched, {rec.Listings.Count - f} already known"
            : $"{rec.Listings.Count} fetched (the cheapest {rec.Returned})";
        text.ToolTip = string.Join("\n", new[]
        {
            $"The run at {MonWhen(rec.Time)} against the run at {MonWhen(c.Previous.Time)}  ·  {rec.Total} listed, {fetched}.",
            $"Gone: {MonitorService.GoneMeaning(rec)}.",
            "A gone listing's exalts are at the rates of the run that last saw it; a relisted one's change against its first price at the latest run's.",
            char.ToUpperInvariant(also[0]) + also[1..] + ".",
            $"{MonitorService.KeptIdText(summary.KeptId, summary.Matched)} since it started (listings are matched by their lines and seller; this counts how many of them kept their listing id).",
        });
        line.Children.Add(text);
        return line;
    }

    /// <summary>
    /// What the monitor searches for - his 06:50 "they need to show what the settings are as well, like what you actually set on the actual price
    /// monitors": the search's own lines (SearchText, as the live search tabs' "Searching for"): its item, sellers, every filter group (category, rarity,
    /// item level ...) and every stat filter with its values. Read off the window's thread the first time, then kept.
    /// CLAUDE-CHOICE(monitor-search-lines): the first 7 lines in the section (the item's in the label size, stat lines in the modifier colour, the rest
    /// muted), then "+ n more"; every line, with the league, in its tooltip. | IMPLIES: a long search shows its first 7 lines until hovered.
    /// </summary>
    Border MonitorSearchesFor(MonitorRun r)
    {
        var panel = new StackPanel();
        panel.Children.Add(MonLabel("Searches for", new Thickness(0, 0, 0, 6)));
        var id = r.Spec.SearchId;
        var known = _monitorSearchLines.TryGetValue(id, out var had);
        if (!known || !had.Named) _ = DescribeMonitorSearchAsync(id);
        if (!known)
        {
            panel.Children.Add(MonText("reading the search ...", 12, MonBrush("OnSurfaceMuted")));
            return MonSection(panel);
        }
        // T79: every monitor's run asks sellers "any" whatever the search id has (MonitorService.QueryOf), so its sellers line says so.
        // CLAUDE-CHOICE(monitor-sellers-line): the search's own sellers line is replaced by "Sellers: any - in person or instant buyout, online or
        // offline", in the same place | IMPLIES: the box no longer shows what the search id itself asked (Open search on the site still opens it as it was).
        var searchLines = had.Lines.Select(l => l.Part == "sellers" && l.Text.StartsWith("Sellers: ", StringComparison.Ordinal) ? l with { Text = MonitorSellersLine } : l).ToList();
        // T80: what the monitor leaves out, under the sellers line (its days are the monitor's own, set in the New monitor window).
        // F7: the "Any item" line stays when the search has no lines; the left-out line goes after the sellers line, else at the end.
        if (searchLines.Count == 0) searchLines.Add(new SearchLine("Any item (the search sets no filters)", "item"));
        var sellersAt = searchLines.FindIndex(l => l.Part == "sellers");
        searchLines.Insert(sellersAt >= 0 ? sellersAt + 1 : searchLines.Count, new SearchLine(MonitorService.LeftOutText(r.Spec.OfflineDays), "sellers"));
        IReadOnlyList<SearchLine> lines = searchLines;
        const int shown = 7;
        foreach (var l in lines.Take(shown))
        {
            var (size, brush, weight) = l.Part switch
            {
                "item" => (13.0, "OnSurface", FontWeights.Medium),
                "stats" when !l.Heading => (12.0, "Mod", FontWeights.Normal),
                _ when l.Heading => (11.0, "OnSurfaceMuted", FontWeights.SemiBold),
                "sellers" => (11.0, "OnSurfaceMuted", FontWeights.Medium),
                _ => (12.0, "OnSurfaceMuted", FontWeights.Normal),
            };
            var t = MonText(l.Text, size, MonBrush(l.Off ? "OnSurfaceFaint" : brush), weight,
                new Thickness(l.Heading || l.Part is "item" or "sellers" ? 0 : 10, l.Heading ? 4 : 1, 0, 0));
            panel.Children.Add(t);
        }
        if (lines.Count > shown) panel.Children.Add(MonText($"+ {lines.Count - shown} more (hover for every line)", 11, MonBrush("OnSurfaceFaint"), margin: new Thickness(0, 3, 0, 0)));
        panel.ToolTip = "League: " + r.Spec.League + "\n" + SearchText.AsText(searchLines);
        if (TestMode) _monitorSellersShown = string.Join(" / ", lines.Where(l => l.Part == "sellers").Select(l => l.Text)); // F8: for the checks only
        return MonSection(panel);
    }

    /// <summary>The "Searches for" box's sellers line for every monitor (T79, monitor-sellers-line).</summary>
    const string MonitorSellersLine = "Sellers: " + MonitorService.AnySellersText;

    /// <summary>The sellers line the "Searches for" box drew last (Claude's checks read it).</summary>
    string _monitorSellersShown = "";

    /// <summary>The search's lines worked on the thread pool (the first read of the site's stat list is a large file); the detail is drawn again after.</summary>
    async Task DescribeMonitorSearchAsync(string searchId)
    {
        if (!_monitorDescribing.Add(searchId)) return;
        try
        {
            var (lines, named) = await Task.Run(() => SearchText.Describe(searchId));
            var was = _monitorSearchLines.TryGetValue(searchId, out var had);
            _monitorSearchLines[searchId] = (lines, named);
            if (!was || had.Named != named) RedrawMonitorDetail();
        }
        catch (Exception ex)
        {
            Log.Error("price monitor", "what a monitor searches for could not be read", ex, new { searchId });
        }
        finally { _monitorDescribing.Remove(searchId); }
    }

    /// <summary>
    /// The statistics - his 06:50 "So like how much are they going for, average sale price, all of that, putting it in there": how many sold (gone and
    /// stayed away 6 h - MonitorMemory.StayedAway; one gone less than that is "gone", not counted yet, T78; one that came back within 6 hours is not a
    /// sale - MonitorSummary), the average, median, lowest and highest of their last prices, how many sell a day, and what the cheapest are listed at now.
    /// T78 (12-07): the figures are in the listings' own currency (MonitorSummary.Figures, sold-figures-currency) - a 600 div listing reads 600 div; they
    /// were its exalts at the rates of the run that last saw it written out at the engine's rate of today (Engine.Format), so 600 div read 606 div.
    /// CLAUDE-CHOICE(cheapest-now): the first 5 priced listings of the latest run in the site's order (the run sorts by price), each in its own currency.
    /// </summary>
    Border MonitorStatistics(MonitorRecord? latest, MonitorSummary s)
    {
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var figures = s.Figures();
        var rule = "sold = left and stayed away 6 h+" +
                   (s.Waiting > 0 ? $"  ·  {s.Waiting} gone less than 6 h: not counted yet" : "") +
                   (s.FalseSales > 0 ? $"  ·  {s.FalseSales} more came back within 6 h: not sales" : "") +
                   (figures is { NoRate: > 0 } f0 ? $"  ·  {f0.NoRate} with no rate into {PoE2PriceTool.Pricing.CurrencyRates.Word(f0.Currency)} left out of the prices" : "");
        var note = MonText(rule, 11, MonBrush("OnSurfaceFaint"));
        note.TextWrapping = TextWrapping.NoWrap;
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        note.ToolTip = rule;
        note.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(note, Dock.Right);
        head.Children.Add(note);
        head.Children.Add(MonLabel($"What they sell for  ·  {s.Sold} sold since it started", new Thickness(0)));
        panel.Children.Add(head);

        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5 };
        void Tile(string label, double? amount, string currency, string? plain = null)
        {
            var value = new TextBlock { Margin = new Thickness(0, 2, 0, 0) };
            if (plain != null) value.Inlines.Add(new System.Windows.Documents.Run(plain) { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = MonBrush("OnSurface") });
            else if (amount is not { } v) value.Inlines.Add(new System.Windows.Documents.Run("-") { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = MonBrush("OnSurfaceFaint") });
            else
            {
                // The number large, its currency's short word small ("600 div"), both in that currency's colour - in the listings' own currency, never
                // written out at today's rate.
                var brush = ListedBrush(currency);
                value.Inlines.Add(new System.Windows.Documents.Run(MonitorService.Num(v)) { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = brush });
                value.Inlines.Add(new System.Windows.Documents.Run(" " + PoE2PriceTool.Pricing.CurrencyRates.Word(currency)) { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = brush });
            }
            tiles.Children.Add(new Border
            {
                BorderBrush = MonBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"),
                Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(tiles.Children.Count == 0 ? 0 : 4, 0, tiles.Children.Count == 4 ? 0 : 4, 0),
                Child = new StackPanel { Children = { MonText(label, 10.5, MonBrush("OnSurfaceMuted")), value } },
            });
        }
        var main = figures?.Currency ?? "";
        Tile("Average", figures?.Mean, main);
        Tile("Median", figures?.Median, main);
        Tile("Lowest", figures?.Lowest.Amount, figures?.Lowest.Currency ?? "");
        Tile("Highest", figures?.Highest.Amount, figures?.Highest.Currency ?? "");
        if (TestMode) // F8: for the checks only
            _monitorSoldFigures = figures is null ? "none"
            : $"{figures.Count} sold, in {figures.Currency}: average {MonitorService.Num(figures.Mean)}, median {MonitorService.Num(figures.Median)}, " +
              $"lowest {MonitorService.Num(figures.Lowest.Amount ?? 0)} {figures.Lowest.Currency}, highest {MonitorService.Num(figures.Highest.Amount ?? 0)} {figures.Highest.Currency}, no rate {figures.NoRate}";
        // CLAUDE-CHOICE(sold-a-day): 07's "Sold a day" is the listings sold since it started divided by the days from its first run to its latest run, shown
        // with "~" once those runs are an hour or more apart ("-" before) | IMPLIES: a monitor stopped for a while still counts the stopped time as
        // days in which nothing sold. Since T78 the listings sold are those that stayed away 6 h.
        var perDay = s.Since is { } first && latest is { } last && (last.Time - first).TotalHours >= 1
            ? "~" + MonitorService.Num(s.Sold / (last.Time - first).TotalDays) : "-";
        Tile("Sold a day", null, "", perDay);
        if (figures is null)
            tiles.ToolTip = "No sales yet: a listing counts as sold when it is gone from one run to the next and stays away 6 hours" +
                            (s.Waiting > 0 ? $" ({s.Waiting} gone less than 6 h so far)." : ".");
        else if (figures.NoRate > 0 || s.SoldListings.Any(l => !string.Equals(l.Currency, figures.Currency, StringComparison.OrdinalIgnoreCase)))
            tiles.ToolTip = $"Average and median in {PoE2PriceTool.Pricing.CurrencyRates.Word(figures.Currency)}, the currency most of them sold in; one in another currency " +
                            "counts at the rates of the run that last saw it. Lowest and highest: those listings' own prices.";
        panel.Children.Add(tiles);

        var cheapRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var cheapLabel = MonText("Cheapest listed now", 11, MonBrush("OnSurfaceMuted"), FontWeights.Medium, new Thickness(0, 0, 10, 0));
        cheapLabel.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(cheapLabel, Dock.Left);
        cheapRow.Children.Add(cheapLabel);
        if (latest is { } rec)
        {
            var cheapest = rec.Listings.Where(l => l.Amount is not null).Take(5).ToList();
            if (cheapest.Count > 0)
            {
                var chips = new WrapPanel();
                // CLAUDE-CHOICE(monitor-currency-icons-where): the currency's icon goes on these chips, before the number, as 07 draws them; the cards'
                // prices and the statistics' figures stay text, as 07 draws those | IMPLIES: a card's price shows no icon.
                // CLAUDE-CHOICE(monitor-cheapest-number-alone): with the currency's icon the chip reads the number alone ("10"), as 07 and 06 draw it (the
                // round 3 check's item 5); while the icon has not come, or for a currency with none, it keeps the short words ("10 ex"), as Item search's
                // find-price-orb does | IMPLIES: the currency's name is in the icon and the chip's hover once the icon is there.
                // T42, his 12-07 words: "And then there's like cheapest listed now on this screen. I'd love to be able to actually push the orb icons and
                // have it like pull that up inside of like the item search for it all." Each chip is a button: a click opens the monitor's search on the
                // Item search page (MonitorOpenListing).
                // CLAUDE-CHOICE(monitor-cheapest-chip-pressable): the chip is the app's own glass pill button (Controls.xaml's Button style: the same glass
                // fill, rim and round ends the Chip had, the hand cursor, the fill lit 6% -> 10% and the rim brighter on hover, a dip on press, the
                // keyboard's focus ring), at the Chip's padding (10,3) and gap (6) | IMPLIES: at rest the chips look as before; under the mouse they light
                // as every pill button in the app does, and Tab can reach them.
                var place = 0;
                foreach (var l in cheapest)
                {
                    var at = ++place;
                    var price = MonText(MonShortPrice(l), 11, ListedBrush(l.Currency), FontWeights.SemiBold);
                    var chip = new Button
                    {
                        Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0),
                        // The short words, as on the cards ("10 ex"; the price tool session's round 3, item 7) until the icon comes; the full price on the
                        // chip's hover.
                        Content = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Children =
                            {
                                MonCurrencyIcon(l.Currency, () => { if (l.Amount is { } a) price.Text = MonitorService.Num(a); }),
                                price,
                            },
                        },
                        ToolTip = MonCheapestChipTip(rec, l, at),
                    };
                    chip.Click += (_, _) => MonitorOpenListing(rec, l, at);
                    chips.Children.Add(chip);
                }
                MonitorChipClickFixture(chips);
                cheapRow.Children.Add(chips);
                cheapRow.ToolTip = $"the cheapest {_e.Format(cheapest[0].Ex)}  ·  {rec.Total} listed  ·  at {MonWhen(rec.Time)}";
            }
            else cheapRow.Children.Add(MonText($"nothing priced listed at {MonWhen(rec.Time)} ({rec.Total} listed)", 11, MonBrush("OnSurfaceFaint")));
        }
        else cheapRow.Children.Add(MonText("after the first run", 11, MonBrush("OnSurfaceFaint")));
        panel.Children.Add(cheapRow);
        return MonSection(panel);
    }

    /// <summary>
    /// A "Cheapest listed now" chip's hover: its full price and seller, what a click opens, and where the listing was in the latest run.
    /// CLAUDE-CHOICE(monitor-cheapest-chip-tip): the hover names the listing (price, seller, its place among the cheapest at the latest run) and says the
    /// click opens the monitor's search on Item search, cheapest first, where it shows at or near that place unless it sold or cheaper ones came since
    /// | IMPLIES: he knows which row to look for before he clicks; the chip's hover is two lines now (it was the price alone).
    /// </summary>
    static string MonCheapestChipTip(MonitorRecord rec, MonitorListing l, int place) =>
        l.PriceText + (l.Account.Length > 0 ? "  ·  " + l.Account : "") + $"  ·  #{place} of the cheapest at {MonWhen(rec.Time)}\n" +
        "Click: open this monitor's search on Item search, cheapest first (the trade site's order). This listing shows at or near that place unless it " +
        "has sold or cheaper ones were listed since.";

    /// <summary>
    /// A "Cheapest listed now" chip pressed (T42): the monitor's search opened on the Item search page with Item search's own OpenSearchInBrowser
    /// (MainWindow.LiveSearch.cs), which brings that page up and shows the search in the page's browser - its saved search's own tab when Item search has
    /// the same search saved, the trade site's page otherwise. The click asks nothing of the site itself; the browser loads the search page as Item
    /// search's "Open search" does. The league and search id are the latest run's (the record keeps the monitor's own).
    /// CLAUDE-CHOICE(monitor-chip-opens-search): the click opens the monitor's whole search, which the site lists cheapest first as the monitor's run
    /// sorted it; the listing itself is not singled out in the page (the trade site has no address for one listing, and marking its row would need a
    /// script run in Item search's browser - MainWindow.LiveSearch.cs, another coder's file) | IMPLIES: he sees the search's results with the clicked
    /// listing at or near its place (#1 to #5); a listing sold since is not there, and cheaper ones listed since come above it.
    /// </summary>
    void MonitorOpenListing(MonitorRecord rec, MonitorListing l, int place)
    {
        var where = RunOf((rec.League, rec.SearchId)) is { } saved ? $"its saved search's tab \"{saved.Spec.Name}\"" : "the trade site's page";
        var line = $"MONITOR CHIP CLICK {rec.Monitor}: chip #{place} ({l.PriceText}, listing {l.Id}) -> page \"{LivePage.Header}\", league \"{rec.League}\", " +
                   $"search {rec.SearchId}, in the page's browser ({where}): {SearchUrl(rec.League, rec.SearchId)}";
        // CLAUDE-CHOICE(monitor-chip-click-check): in Claude's check runs (TestMode) a chip's click writes this line to the log and the page's note and
        // opens nothing, so a check never loads the trade site | IMPLIES: the player's app never has TestMode; his click always opens the search.
        if (TestMode)
        {
            Log.Info(line + "  (check run: not opened)");
            MonitorAddNote.Text = "Check run: " + line;
            return;
        }
        OpenSearchInBrowser(rec.League, rec.SearchId);
    }

    /// <summary>
    /// CLAUDE-CHOICE(monitor-chip-click-fixture): Claude's check runs only (TestMode) - POE2PT_MONITOR_CHIP_CLICK=&lt;n&gt; presses the n-th "Cheapest listed
    /// now" chip once, the first time the chips are drawn, as a mouse click does (its Click event), so the check line shows what it would open; nothing is
    /// opened (monitor-chip-click-check) | IMPLIES: the player's app never has TestMode.
    /// </summary>
    void MonitorChipClickFixture(Panel chips)
    {
        if (!TestMode || _monitorChipClicked || Environment.GetEnvironmentVariable("POE2PT_MONITOR_CHIP_CLICK") is not { } v
            || !int.TryParse(v, out var n) || n < 1 || n > chips.Children.Count || chips.Children[n - 1] is not Button chip) return;
        _monitorChipClicked = true;
        Dispatcher.BeginInvoke(() => chip.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, chip)),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    bool _monitorChipClicked;

    // ---------- the change cards: each the whole item, as on Item search's finds ----------

    /// <summary>
    /// One listing's item, read back from what the run recorded (MonitorListing.Lines: the head line "base | name | item level | rarity | corrupted |
    /// quality | rune sockets", then each mod line as "kind: text").
    /// </summary>
    sealed record MonitorItemView(string Base, string Name, int ItemLevel, string Rarity, bool Corrupted, int Quality, int Sockets,
        List<(string Kind, string Text)> Mods, List<string> GrantedSkills, bool SkillsKnown);

    /// <summary>
    /// The item a card shows, from its listing's lines (MonitorService.LinesOf wrote them) and the full display Core records with them since 12-06
    /// (MonitorListing.GrantedSkills, Sides, Required*, Socketed).
    /// CLAUDE-CHOICE(monitor-new-fields-known): a listing "carries the new fields" when any of them holds something - its Icon above all, which every
    /// listing fetched since Core's change has (the trade site gives every item a picture); the data file leaves an empty field out, so a record
    /// written before them cannot be told apart otherwise | IMPLIES: the Granted skill cell says "none" for a newer listing with no skill, and "not
    /// recorded" for an older one (and for a newer one the site sent with no picture and nothing else - none seen).
    /// </summary>
    static bool MonCarriesNewFields(MonitorListing l) =>
        l.Icon.Length > 0 || l.BaseArt.Length > 0 || l.GrantedSkills.Count > 0 || l.Sides.Count > 0 || l.Socketed.Count > 0
        || l.RequiredLevel > 0 || l.RequiredStr > 0 || l.RequiredDex > 0 || l.RequiredInt > 0;

    static MonitorItemView MonitorItem(MonitorListing l)
    {
        var head = l.Lines.Count > 0 ? l.Lines[0].Split(" | ") : Array.Empty<string>();
        static int Number(string s) => Regex.Match(s, @"-?\d+") is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : 0;
        var mods = l.Lines.Skip(1).Select(line =>
        {
            var at = line.IndexOf(": ", StringComparison.Ordinal);
            return at < 0 ? ("explicit", line) : (line[..at], line[(at + 2)..]);
        }).ToList();
        var skills = l.GrantedSkills.ToList();
        var known = MonCarriesNewFields(l);
        return head.Length == 7
            ? new MonitorItemView(head[0], head[1], Number(head[2]), head[3], head[4] == "corrupted", Number(head[5]), Number(head[6]), mods, skills, known)
            : new MonitorItemView(l.Name, "", 0, "", false, 0, 0, mods, skills, known);
    }

    /// <summary>The rarity of a run's items, for the squares' rings: its first listing's ("" with none).</summary>
    static string MonRarityOf(MonitorRecord? rec) => rec?.Listings.Count > 0 ? MonitorItem(rec.Listings[0]).Rarity : "";

    /// <summary>A rarity's colour (the design's RarityNormal / Magic / Rare / Unique): a name's colour, or a square's ring (rim); anything else plain.</summary>
    Brush MonRarity(string rarity, bool rim) => rarity switch
    {
        "Normal" => MonBrush("RarityNormal"),
        "Magic" => MonBrush("RarityMagic"),
        "Rare" => MonBrush("RarityRare"),
        "Unique" => MonBrush("RarityUnique"),
        _ => rim ? MonBrush("OutlineStrong") : MonBrush("OnSurface"),
    };

    /// <summary>
    /// The item marks as the Stash tabs legend draws them: corrupted, fractured, crafted (his 12-06: "we need to know if an item is corrupted, crafted, or
    /// fractured. ... I'd kind of prefer icons.") - Windows' icon font, as StashMark (stash-mark-glyphs).
    /// </summary>
    static readonly (string Glyph, string Brush, string Label)[] MonStateKinds =
        [("", "VerdictWorse", "Corrupted"), ("", "VerdictEven", "Fractured"), ("", "Mod", "Crafted")];

    static List<(string Glyph, string Brush, string Label)> MonStates(MonitorItemView item)
    {
        var states = new List<(string, string, string)>();
        if (item.Corrupted) states.Add(MonStateKinds[0]);
        if (item.Mods.Any(m => m.Kind == "fractured")) states.Add(MonStateKinds[1]);
        if (item.Mods.Any(m => m.Kind == "crafted")) states.Add(MonStateKinds[2]);
        return states;
    }

    // ---------- the game's pictures (GameArtImages, the owner's art reader) ----------

    /// <summary>The Price monitor page is the one shown: pictures are asked for only then (the first ask opens the game's index, 2-3 s and near 0.9 GB).</summary>
    bool MonitorOnScreen => Pages.SelectedItem == MonitorPage;

    /// <summary>Counts the detail's drawings: a picture that comes after the detail was drawn again is not put into the old drawing.</summary>
    int _monitorDetailGen;

    /// <summary>
    /// Pictures that came for this page, by what was asked (an item's art, a skill, a currency), so a redraw shows them at once instead of the stand-in.
    /// CLAUDE-CHOICE(monitor-art-kept): the last 400 kept (the oldest let go first); an ask that came back with no picture is not asked again for
    /// MonArtAskAgain (below) | IMPLIES: a picture missing for a passing cause shows within minutes of it passing, without a restart.
    /// </summary>
    readonly Dictionary<string, ImageSource> _monArt = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> _monArtOrder = new();
    /// <summary>An ask that came back with no picture, and when it may be asked again (MonArtAskAgain after the miss).</summary>
    readonly Dictionary<string, DateTime> _monArtMissing = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// How long an ask that came back with no picture waits before it is asked again (the round 3 check's item 2: the reader's back-off and its
    /// 10-minute retries came back as "no picture" too, and were remembered for the whole sitting). The reader (GameArtImages / GameArtFiles) answers
    /// null alike for "the game has no such picture" and for a failure that may pass, so this page cannot tell them apart without a change in Core
    /// (GameArtFiles keeps the difference to itself, RetryAfter); every miss is asked again after the reader's retry time instead.
    /// CLAUDE-CHOICE(monitor-art-ask-again): 5 minutes - the reader's shortest wait (its back-off's first step and its look for a game not found;
    /// a picture that failed waits 10) | IMPLIES: a picture the game lacks is asked again at most every 5 minutes while the page redraws it, each such ask
    /// answered at once by the reader from its own memory of the failure (no open of the game's files); one that failed for a passing cause shows at
    /// the first redraw after the reader tries it again.
    /// </summary>
    static readonly TimeSpan MonArtAskAgain = TimeSpan.FromMinutes(5);
    readonly Dictionary<string, List<(Action<ImageSource> Apply, Func<bool> StillWanted)>> _monArtWaiting = new(StringComparer.OrdinalIgnoreCase);
    const int MonArtKept = 400;

    /// <summary>
    /// A picture put in place: at once when this page or the reader holds it (cached), else - only while the page is on screen - asked for (load, off
    /// the window's thread) and put in place when it comes back, on the window's thread, if the element is still wanted (stillWanted: still on screen
    /// and still for that listing). Until then, and when there is none, the element keeps its stand-in. Asks for the same key share one load.
    /// </summary>
    void MonArt(string key, Func<ImageSource?> cached, Func<Task<ImageSource?>> load, Action<ImageSource> apply, Func<bool> stillWanted)
    {
        if (key.Length == 0) return;
        if (_monArtMissing.TryGetValue(key, out var missedAt))
        {
            if (DateTime.UtcNow - missedAt < MonArtAskAgain) return;
            _monArtMissing.Remove(key);
        }
        if (_monArt.TryGetValue(key, out var kept))
        {
            apply(kept);
            return;
        }
        if (cached() is { } now)
        {
            MonArtKeep(key, now);
            apply(now);
            return;
        }
        if (!MonitorOnScreen) return;
        if (_monArtWaiting.TryGetValue(key, out var waiting))
        {
            waiting.Add((apply, stillWanted));
            return;
        }
        _monArtWaiting[key] = [(apply, stillWanted)];
        _ = Load();

        async Task Load()
        {
            ImageSource? picture = null;
            try { picture = await load(); } // awaited on the window's thread: the reader works elsewhere and the frozen picture comes back here
            catch (Exception ex) { Log.Error("price monitor", "a picture from the game files was not read", ex, new { key }); }
            var asked = _monArtWaiting.Remove(key, out var list) ? list : new List<(Action<ImageSource> Apply, Func<bool> StillWanted)>();
            if (picture is null)
            {
                _monArtMissing[key] = DateTime.UtcNow;
                return;
            }
            MonArtKeep(key, picture);
            foreach (var (put, wanted) in asked)
                if (wanted() && MonitorOnScreen) put(picture);
        }
    }

    void MonArtKeep(string key, ImageSource picture)
    {
        if (!_monArt.TryAdd(key, picture)) return;
        _monArtOrder.Enqueue(key);
        while (_monArtOrder.Count > MonArtKept) _monArt.Remove(_monArtOrder.Dequeue());
    }

    /// <summary>A picture in a square, scaled down smoothly.</summary>
    static Image MonArtImage(ImageSource picture, double margin)
    {
        var image = new Image { Source = picture, Stretch = Stretch.Uniform, Margin = new Thickness(margin) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    /// <summary>What a listing's picture is asked by: its icon URL, its base art, its name and base (a picture that comes for another key is not shown).</summary>
    static string MonItemArtKey(MonitorListing l, MonitorItemView item) => $"item:{l.Icon}|{l.BaseArt}|{item.Rarity}|{item.Name}|{item.Base}";

    /// <summary>
    /// A listing's picture (the item squares: list rows, the header, the cards).
    /// CLAUDE-CHOICE(monitor-item-art-order): the listing's icon URL first (the exact art, uniques included - decoded as text, nothing fetched), else its
    /// base art (.dds), else - an older record with neither - a unique's art by its name, else the base's art by the base's name (the head line's
    /// base, or the listing's name) | IMPLIES: an older record's unique shows the unique's art, and any other its base's.
    /// </summary>
    void MonItemArt(MonitorListing l, Action<ImageSource> apply, Func<bool> stillWanted)
    {
        var item = MonitorItem(l);
        var baseName = item.Base.Length > 0 ? item.Base : l.Name;
        MonArt(MonItemArtKey(l, item),
            () => GameArtImages.Cached(GameArtPaths.FromIcon(l.Icon)) ?? GameArtImages.Cached(l.BaseArt.Length > 0 ? l.BaseArt : null)
                  ?? (l.Icon.Length == 0 && l.BaseArt.Length == 0 && item.Rarity != "Unique" ? GameArtImages.Cached(GameArtPaths.ForName(baseName)) : null),
            async () =>
            {
                if (l.Icon.Length > 0 && await GameArtImages.ForIconAsync(l.Icon) is { } fromIcon) return fromIcon;
                if (l.BaseArt.Length > 0 && await GameArtImages.GetAsync(l.BaseArt) is { } fromBase) return fromBase;
                if (item.Rarity == "Unique" && item.Name.Length > 0 && await GameArtImages.ForUniqueAsync(item.Name) is { } unique) return unique;
                return await GameArtImages.ForNameAsync(baseName);
            },
            apply, stillWanted);
    }

    /// <summary>
    /// The trade site's currency ids to the game's names, for the currency icons on the price chips (GameArtImages.ForNameAsync).
    /// CLAUDE-CHOICE(monitor-currency-names): a short list in this file - the site's own id to name list is read by the engine (Engine's
    /// _tradeCurrencyNames, from the site's static data) but not offered outside it; a currency not in this list shows no icon | IMPLIES: a public
    /// accessor in Core for those names would replace this list and cover every currency.
    /// </summary>
    static readonly Dictionary<string, string> MonCurrencyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["exalted"] = "Exalted Orb", ["divine"] = "Divine Orb", ["chaos"] = "Chaos Orb", ["alch"] = "Orb of Alchemy", ["annul"] = "Orb of Annulment",
        ["regal"] = "Regal Orb", ["vaal"] = "Vaal Orb", ["transmute"] = "Orb of Transmutation", ["aug"] = "Orb of Augmentation", ["chance"] = "Orb of Chance",
        ["mirror"] = "Mirror of Kalandra", ["gcp"] = "Gemcutter's Prism", ["bauble"] = "Glassblower's Bauble", ["wisdom"] = "Scroll of Wisdom",
        ["artificers"] = "Artificer's Orb",
    };

    /// <summary>A currency's small icon for a price chip: hidden until its picture comes (and when there is none), so a chip without one has no gap;
    /// shown (optional) runs when the picture is put in, on the window's thread.</summary>
    Image MonCurrencyIcon(string currency, Action? shown = null)
    {
        var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        if (MonCurrencyNames.TryGetValue(currency, out var name))
        {
            var gen = _monitorDetailGen;
            MonArt("currency:" + name, () => GameArtImages.Cached(GameArtPaths.ForName(name)), () => GameArtImages.ForNameAsync(name),
                picture =>
                {
                    icon.Source = picture;
                    icon.Visibility = Visibility.Visible;
                    shown?.Invoke();
                },
                () => gen == _monitorDetailGen);
        }
        return icon;
    }

    /// <summary>
    /// A mod line's side: "P", "S", "PS" (a line made of both), "" when it has none or was not recorded - the listing's own Sides, aligned by position
    /// with its mod lines (index i = Lines[i + 1], as MonitorItem reads them; MonitorListing.SideAt).
    /// </summary>
    static string MonitorLineSide(MonitorListing listing, int index) => listing.SideAt(index);

    /// <summary>"Level 4 Mana Drain" -> ("Mana Drain", 4); a skill written without a level keeps its whole text.</summary>
    static (string Name, int? Level) SkillParts(string granted) =>
        MonSkillLevel().Match(granted.Trim()) is { Success: true } m
            ? (m.Groups[2].Value.Trim(), int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            : (granted.Trim(), null);

    [GeneratedRegex(@"^Level\s+(\d+)\s+(.+)$")] private static partial Regex MonSkillLevel();

    /// <summary>The cards to a row (07), monitor-cards-four-a-row.</summary>
    const int MonitorCardsPerRow = 4;

    /// <summary>
    /// How many sold cards show - his 12-07 01:34 UTC "keeping them there basically as long as it's running sort of thing. Or at least until we like
    /// fill up the screen. So there's always like ones you can see."
    /// CLAUDE'S READING (the coordinator's, 12-07): his first reading is the one he prefers - every sale stays while the monitor runs, newest first; four
    /// (one row, which fills the card area) is only the "at least" floor. After a restart the cards are rebuilt from the end of the data file, up to the
    /// same number.
    /// CLAUDE-CHOICE(monitor-sold-cards-kept): at most 24 - six rows of the four-column grid; the card area scrolls below the first row. The monitor
    /// keeps only these (MonitorService.SoldKept), and the read from the end of its data file stops at 24 | IMPLIES: a 25th sale pushes out the oldest;
    /// one that comes back (a false sale) leaves 23 until the next sale or the next start of the app, which reads the file again.
    /// </summary>
    const int MonitorSoldCards = 6 * MonitorCardsPerRow;

    /// <summary>
    /// The cards, four to a row (07): the latest sold listings, kept from run to run (MonitorRun.RecentSold - a run where nothing went leaves them
    /// showing), and the latest run's relisted higher, in one list. One row fills the card down to its bottom (the cards' grid is the scroll viewer's
    /// content, which is stretched to its height); more rows scroll at their own height.
    /// His 12-06 06:50 words for what the page shows: "Ideally, we're just showing ones that have disappeared and what they disappeared at, or if they
    /// like got relisted higher. So we're not, if they're basically the same, then we shouldn't really change it."
    /// CLAUDE-CHOICE(monitor-cards-four-a-row): always four columns, so a run with one or two changes keeps 07's card width | IMPLIES: a run with fewer
    /// than four leaves the rest of the row empty.
    /// CLAUDE-CHOICE(monitor-cards-newest-first): one list, newest first by the time of the run each card comes from - a sold card its own run's (the run
    /// that found it gone), a relisted lower or higher card the latest run's; within one run the sold cards come first, then the relisted lower, then the
    /// relisted higher (round 16 put the lower between them). The relisted cards stay the latest run's only (not kept from run to run), as the higher
    /// ones were; the cap of 24 counts the sold cards only | IMPLIES: a fresh relisting or sale is on top and older sales follow; a run that relisted
    /// nothing shows no relisted card. Replaces monitor-raised-in-their-place.
    /// CLAUDE-CHOICE(monitor-check-run-sold): the check run's fixture (monitor-changes-fixture) shows the same sold cards; it changes the run line and the
    /// relisted cards to its busiest run's (placed by that run's time) | IMPLIES: its pictures show the sold cards as the player sees them.
    /// A lowered listing that then sells is ONE card, the sold one, with its history (the brief's item 4): a relisted card whose listing has a sold card
    /// shown is left out (only the check run's busiest run can show both).
    /// </summary>
    UIElement MonitorChangeCards(MonitorRecord rec, MonitorComparison c, IReadOnlyList<MonitorSold> sold, MonitorHistory history, DateTime latestRun)
    {
        // CLAUDE-CHOICE(left-at-its-rates): a gone listing's exalts are at the rates of the run that last saw it (when it sold) - the same figure the
        // statistics count, next to its own price.
        // CLAUDE-CHOICE(raised-includes-back): a listing that came back (not in the run before, seen within 6 hours) at a higher or lower price than its last
        // sighting is shown here too - it was relisted; its card says so.
        // UAN5: change cards not shown before rise in - a sold card by the run that found it gone, so it rises once and stays still in the runs after.
        var shownSold = sold.Take(MonitorSoldCards).ToList();
        var soldTracks = shownSold.Select(s => history.Find(s.Listing)?.Identity).OfType<string>().ToHashSet();
        var ordered = shownSold
            .Select(s => (Time: s.GoneAt, Rank: 0, Make: (Func<Border>)(() => MonitorSoldCard(s, history, latestRun)), Key: $"{s.GoneAt:O} {MonitorComparison.Gone} {s.Listing.Id}"))
            .Concat(c.Changes.Where(ch => ch.Kind is MonitorComparison.Dropped or MonitorComparison.Raised && ch.Now != null && ch.Before != null)
                .Where(ch => history.Find(ch.Now!) is not { } t || !soldTracks.Contains(t.Identity))
                .Select(ch => (Time: rec.Time, Rank: ch.Kind == MonitorComparison.Dropped ? 1 : 2, Make: (Func<Border>)(() => MonitorRelistedCard(ch, c, rec, history)),
                    Key: $"{rec.Time:O} {ch.Kind} {ch.Now?.Id ?? ch.Before?.Id}")))
            .OrderByDescending(x => x.Time).ThenBy(x => x.Rank) // stable: each kind keeps its own order within a run
            .ToList();
        var cards = ordered.Select(x => x.Make()).ToList();
        if (cards.Count == 0)
            return MonText("Nothing gone or sold since it started, and nothing relisted lower or higher in the latest run.", 13, MonBrush("OnSurfaceMuted"));
        Theme.Motion.RiseNew("monitor changes", cards, ordered.Select(x => (object?)x.Key));
        const int perRow = MonitorCardsPerRow;
        Grid Row(IReadOnlyList<Border> some)
        {
            var g = new Grid();
            for (var i = 0; i < perRow; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < some.Count; i++)
            {
                some[i].Margin = new Thickness(i == 0 ? 0 : 6, 0, i == perRow - 1 ? 0 : 6, 0);
                Grid.SetColumn(some[i], i);
                g.Children.Add(some[i]);
            }
            return g;
        }
        if (cards.Count <= perRow) return Row(cards);
        var stack = new StackPanel();
        foreach (var chunk in cards.Chunk(perRow))
        {
            var row = Row(chunk);
            row.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(row);
        }
        return stack;
    }

    /// <summary>
    /// A listed price with the trade site's short word, as 07 writes it on a card ("12 ex -> 15 ex"; review U2 finding 5): CurrencyRates.Word - "ex",
    /// "div", and any other currency's own id ("chaos"). The cards' tooltips keep the full PriceText.
    /// </summary>
    static string MonShortPrice(MonitorListing l) =>
        l.Amount is { } a ? $"{MonitorService.Num(a)} {PoE2PriceTool.Pricing.CurrencyRates.Word(l.Currency)}" : "no price";

    /// <summary>
    /// A sold card: when it went (the run that found it gone) and how long it was seen; what it finally sold for - its last listed price - with the price
    /// it started at before it when it was relisted ("250 div → 233 div", his 07:35 "if it disappears it says what it finally sold for") and the change;
    /// its seller and every line in the tooltip; a click shows its history.
    /// T78 (12-07): its price is the listing's own, in its own currency ("600 div") - the "N div when it left" line (its exalts written out at today's
    /// rate, which read 606 div for his 600 div listing) is gone.
    /// CLAUDE-CHOICE(monitor-no-left-note): the card shows no second figure of its price; its exalts at the rates of the run that last saw it stay in
    /// its tooltip | IMPLIES: with the header's "Prices in" on chaos, a card still reads "600 div", never its worth in chaos.
    /// </summary>
    Border MonitorSoldCard(MonitorSold s, MonitorHistory history, DateTime latestRun)
    {
        var b = s.Listing;
        var track = history.Find(b);
        var relists = track?.ChangesUpTo(s.LastSeenAt) ?? 0;
        var first = track?.FirstStep;
        var startedElsewhere = first is not null && MonStepPrice(first) != MonShortPrice(b);
        var price = startedElsewhere ? $"{MonStepPrice(first!)} → {MonShortPrice(b)}" : MonShortPrice(b);
        // Both prices at the rates of the run that last saw it (one-set-of-rates), as a relisted card uses its run's; never today's rate.
        var change = startedElsewhere ? track!.ChangeFromFirst(b, history.RatesAt(s.LastSeenAt)) : null;
        var changeNote = change is { } ch ? MonSigned(ch.Amount, ch.Currency) + (ch.Percent is { } p ? $"  ({MonPct(p)})" : "") : "";
        // T78: "sold" once it stayed away 6 h to the latest run (MonitorMemory.StayedAway), "gone" before.
        var sold = MonitorMemory.StayedAway(s.GoneAt, latestRun);
        var word = sold ? "sold" : "gone";
        _monitorCardFigures.Add(new MonCardFigures(b.Account, word, price, change?.Amount, change?.Currency ?? "", relists, track?.Steps.Count ?? 0));
        var seen = MonitorService.SeenFor(b, s.LastSeenAt);
        // CLAUDE-CHOICE(monitor-pill-sold), changed by T78: the pill says "sold" once the listing stayed away 6 hours (the page's rule), "gone" before
        // it, its tooltip saying which and until when | IMPLIES: a listing taken down rather than sold also reads "sold" after 6 hours unless it comes
        // back (the tooltip says what "gone" can mean). Replaces gone-pill-word.
        // CLAUDE-CHOICE(monitor-gone-look): a gone card has the sold card's fill and rim and a quiet grey pill (the page's badge colours), a sold card
        // keeps its green pill | IMPLIES: the green "sold" is only on listings counted as sold.
        // CLAUDE-CHOICE(monitor-sold-when): the card's line says "gone by" the time of the run that found it gone, then how long it was seen ("gone by
        // 23:08  ·  seen for 2 h (20:38 to 22:38)") | IMPLIES: it went between the run that last saw it and that time; the site does not say when.
        var goneBy = MonWhenDated(s.GoneAt);
        // The relist count first: the line is cut at the card's width, and the whole of it is in its tooltip.
        var when = (relists > 0 ? $"{MonRelistedTimes(relists)}  ·  " : "") + $"gone by {goneBy}  ·  {seen}";
        var soldAt = MonWhenDated(s.GoneAt + MonitorMemory.BackWindow);
        return MonitorCard(b, word, word,
            sold
                ? $"Sold: gone from the run at {goneBy} ({s.Meaning}) and stayed away 6 hours. The statistics count it."
                : $"Gone from the run at {goneBy} ({s.Meaning}): not counted as sold yet - it counts once it stays away 6 hours (a run after {soldAt}); one that comes back before is not a sale.",
            when, price, ListedBrush(b.Currency), "",
            $"finally listed at {b.PriceText}" + (startedElsewhere ? $", first seen at {MonStepPrice(first!)}" : "") +
            (b.Ex is { } leftEx ? $"  ({MonitorService.Num(leftEx)} ex at the rates of the run that last saw it)" : "") + $"\ngone by {goneBy}  ·  {seen}  ·  seller {b.Account}" +
            (track is null ? "" : "\nClick: its history since the monitor first saw it.") + $"\n\n{string.Join("\n", b.Lines)}",
            track, changeNote, change is { } c1 ? MonMoveBrush(c1.Amount) : null, s.GoneAt);
    }

    /// <summary>
    /// A sold card's run time: "16:43" today, else with its date, "12-06 16:43" - a card read back after a restart can be days old.
    /// CLAUDE-CHOICE(monitor-sold-date): the date as month-day, as the header's "since 12-06 09:43" writes it | IMPLIES: no year; a card from another
    /// year reads like this year's (a monitor keeps only the latest 24).
    /// </summary>
    static string MonWhenDated(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("HH:mm", CultureInfo.InvariantCulture) : local.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A relisted card, lower or higher - his 07:41: "then I want the card to say like plus 10 as well, so you can see it went up by 10, or you can see like
    /// minus 20, and then it has like the little relisted lower" / "Then we compare it to the original price ... relisted 3 times. And then the change."
    /// The pill says this run's change (lower or higher, a new listing id or the same); the price goes from the price it was first seen at to its price
    /// now, the change under it in its own currency, against that first price; the line above says how many times it was relisted (every price change
    /// seen, new id or same - CLAUDE'S READING, confirmed) and since when it is followed. A click shows its history.
    /// CLAUDE-CHOICE(raised-up-percent), changed in round 16: the percent is against the first price too (it was against the sighting before), beside the
    /// change | IMPLIES: a listing raised then lowered reads "relisted lower" with a "+" change when it is still above its first price.
    /// </summary>
    Border MonitorRelistedCard(MonitorChange ch, MonitorComparison c, MonitorRecord rec, MonitorHistory history)
    {
        var (n, b) = (ch.Now!, ch.Before!);
        var lower = ch.Kind == MonitorComparison.Dropped;
        var track = history.Find(n);
        var relists = Math.Max(1, track?.ChangesUpTo(rec.Time) ?? 1);
        var firstPrice = track is { } t0 ? MonStepPrice(t0.FirstStep) : MonShortPrice(b);
        var firstSeen = track?.FirstStep.Time ?? n.FirstSeen;
        // With no track (not met), the change is against the sighting it was compared with.
        var change = track?.ChangeFromFirst(n, c.Rates)
                     ?? (n.Amount is { } na && b.Amount is { } ba && string.Equals(n.Currency, b.Currency, StringComparison.OrdinalIgnoreCase)
                         ? (na - ba, n.Currency, ba != 0 ? (na / ba - 1) * 100 : (double?)null) : null);
        var pill = MonChangeWord(lower, ch.SameId);
        var price = $"{firstPrice} → {MonShortPrice(n)}";
        var changeNote = change is { } chg ? MonSigned(chg.Amount, chg.Currency) + (chg.Percent is { } p ? $"  ({MonPct(p)})" : "") : "";
        _monitorCardFigures.Add(new MonCardFigures(n.Account, pill, price, change?.Amount, change?.Currency ?? "", relists, track?.Steps.Count ?? 0));
        var (exB, exN) = (c.Rates.Ex(b), c.Rates.Ex(n));
        var more = $"{(ch.SameId ? "same listing id" : "new listing id")}  ·  seller {n.Account}  ·  followed since {MonWhenDated(firstSeen)}" +
                   (ch.Back ? $"  ·  not in the run before: against its last sighting at {MonWhen(ch.BackFrom)}{(ch.AfterGone ? " (it had been counted gone: not a sale)" : "")}" : "");
        return MonitorCard(n, lower ? "lowered" : "raised", pill, $"{pill}: {more}", $"{MonRelistedTimes(relists)}  ·  since {MonWhenDated(firstSeen)}", price,
            ListedBrush(n.Currency), "",
            $"first seen at {firstPrice}; this run {b.PriceText}  ->  {n.PriceText}   ({_e.Format(exB)} -> {_e.Format(exN)} at the latest run's rates)\n{more}" +
            (track is null ? "" : "\nClick: its history since the monitor first saw it.") + $"\n\n{string.Join("\n", n.Lines)}",
            track, changeNote, change is { } c1 ? MonMoveBrush(c1.Amount) : null, null);
    }

    /// <summary>
    /// One change's card, the whole item as the hover card (Tooltip, MainWindow.xaml.cs) and Item search's finds draw it - his 12-06 "they can have up to
    /// like 6 ... augments and all that should be displayed, and same things as before": the change's pill and when; the item's square with its marks,
    /// its name and base in its rarity's colour, the seller, the corrupted / fractured / crafted chips and the price; item level, quality and sockets;
    /// the Augments, Granted skill and Implicit / corruption cells; then its lines, bigger, filling the card down to its bottom ("there shouldn't be this
    /// like empty space here at the bottom").
    /// look: "sold", "raised" or "lowered" (the pill's and the card's colours). changeNote: the change against the first price, in changeBrush, under the
    /// price. track: the listing's history - a click on the card turns it to its history and back (monitor-history-view); goneBy: when it was counted sold.
    /// </summary>
    Border MonitorCard(MonitorListing l, string look, string pill, string pillTip, string when, string price, Brush priceBrush, string priceNote, string tip,
        MonitorTrack? track = null, string changeNote = "", Brush? changeBrush = null, DateTime? goneBy = null)
    {
        var item = MonitorItem(l);
        var muted = MonBrush("OnSurfaceMuted");
        var faint = MonBrush("OnSurfaceFaint");
        var outline = MonBrush("Outline");
        var modBrush = MonBrush("Mod");
        var onSurface = MonBrush("OnSurface");
        var radiusMd = (CornerRadius)FindResource("RadiusMd");
        var states = MonStates(item);
        var grid = new Grid();
        for (var i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var itemParts = new List<UIElement>(); // rows 2 to 4: the item, which the history takes the place of
        void Put(UIElement e, int row)
        {
            Grid.SetRow(e, row);
            grid.Children.Add(e);
            if (row >= 2) itemParts.Add(e);
        }

        // 0: the change's pill and when.
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var tag = look switch
        {
            "raised" => MonPill(pill, "MonEvenFill", "MonEvenRim", "VerdictEven"),
            "lowered" => MonPillOf(pill, MonLowered(0x26), MonLowered(0x66), MonBrush("AccentTeal")),
            "gone" => MonPillOf(pill, MonBrush("MonBadgeBack"), MonBrush("Outline"), MonBrush("OnSurfaceMuted")), // monitor-gone-look
            _ => MonPill(pill, "MonLiveFill", "MonLiveRim", "VerdictBetter"),
        };
        tag.ToolTip = pillTip;
        tag.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(tag, Dock.Left);
        top.Children.Add(tag);
        var whenText = MonText(when, 11, faint);
        whenText.TextWrapping = TextWrapping.NoWrap;
        whenText.TextTrimming = TextTrimming.CharacterEllipsis;
        whenText.VerticalAlignment = VerticalAlignment.Center;
        whenText.ToolTip = when;
        top.Children.Add(whenText);
        Put(top, 0);

        // 1: the square, the name, the seller and the marks; the price on the right.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var priceBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        priceBox.Children.Add(new TextBlock
        {
            Text = price, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = priceBrush, HorizontalAlignment = HorizontalAlignment.Right,
        });
        if (changeNote.Length > 0)
        {
            var changeText = MonText(changeNote, 13, changeBrush ?? onSurface, FontWeights.SemiBold);
            changeText.HorizontalAlignment = HorizontalAlignment.Right;
            priceBox.Children.Add(changeText);
        }
        if (priceNote.Length > 0)
        {
            var noteText = MonText(priceNote, 11, faint);
            noteText.HorizontalAlignment = HorizontalAlignment.Right;
            priceBox.Children.Add(noteText);
        }
        DockPanel.SetDock(priceBox, Dock.Right);
        head.Children.Add(priceBox);
        var square = MonItemSquare(l, item, states);
        square.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(square, Dock.Left);
        head.Children.Add(square);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var rarityText = MonRarity(item.Rarity, rim: false);
        if (item.Name.Length > 0)
        {
            title.Inlines.Add(new System.Windows.Documents.Run(item.Name) { FontWeight = FontWeights.SemiBold, Foreground = rarityText });
            // The base in grey after the name in its rarity's colour, as 06 now draws it (round 3, item 12).
            title.Inlines.Add(new System.Windows.Documents.Run(" " + item.Base) { Foreground = muted });
        }
        else title.Inlines.Add(new System.Windows.Documents.Run(l.Name) { FontWeight = FontWeights.SemiBold, Foreground = rarityText });
        names.Children.Add(title);
        names.Children.Add(MonText(l.Account, 11, muted));
        if (states.Count > 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            foreach (var (glyph, brush, label) in states)
            {
                var fore = MonBrush(brush);
                var mark = MonGlyph(glyph, 10, fore);
                mark.Margin = new Thickness(0, 0, 4, 0);
                chips.Children.Add(new Border
                {
                    Background = MonBrush("MonBadgeBack"), BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 4, 0),
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, MonText(label, 10, fore) } },
                });
            }
            names.Children.Add(chips);
        }
        head.Children.Add(names);
        Put(head, 1);

        // 2: item level, quality, sockets, and what it requires (07's four cells).
        // CLAUDE-CHOICE(monitor-requires-when-known): the "Requires" cell ("Level 11, 21 Int") shows when any of the listing's RequiredLevel / Str / Dex /
        // Int is above 0 | IMPLIES: an older record (which never recorded them) and an item that requires nothing show three cells, not four.
        var needs = new List<string>();
        if (l.RequiredLevel > 0) needs.Add($"Level {l.RequiredLevel}");
        if (l.RequiredStr > 0) needs.Add($"{l.RequiredStr} Str");
        if (l.RequiredDex > 0) needs.Add($"{l.RequiredDex} Dex");
        if (l.RequiredInt > 0) needs.Add($"{l.RequiredInt} Int");
        var figures = new Grid();
        foreach (var w in needs.Count > 0 ? new[] { 0.9, 0.8, 0.9, 1.3 } : new[] { 0.9, 0.8, 0.9 })
            figures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        void Figure(int col, UIElement label, UIElement value)
        {
            var cell = new StackPanel { Children = { label, value } };
            Grid.SetColumn(cell, col);
            figures.Children.Add(cell);
        }
        Figure(0, MonText("Item level", 10, muted), MonText(item.ItemLevel > 0 ? item.ItemLevel.ToString(CultureInfo.InvariantCulture) : "-", 14, onSurface, FontWeights.SemiBold));
        Figure(1, MonText("Quality", 10, muted), MonText($"{item.Quality}%", 14, item.Quality > 0 ? onSurface : faint, FontWeights.SemiBold));
        var socketsLabel = new TextBlock { FontSize = 10, Foreground = muted };
        socketsLabel.Inlines.Add(new System.Windows.Documents.Run("Sockets "));
        socketsLabel.Inlines.Add(new System.Windows.Documents.Run(item.Sockets.ToString(CultureInfo.InvariantCulture)) { Foreground = onSurface });
        UIElement socketsValue;
        if (item.Sockets == 0) socketsValue = MonText("none", 10, faint, margin: new Thickness(0, 3, 0, 0));
        else
        {
            // CLAUDE-CHOICE(monitor-socket-rings): one ring per socket, filled teal (AccentTeal, as 07 draws a filled socket - round 3, item 10) when the
            // listing's Socketed has a rune or soul core in that socket (the k-th entry, as the hover card reads TradeItem.Socketed), its name in the
            // ring's tooltip | IMPLIES: an older record, which never recorded Socketed, shows every ring empty; its Augments cell still lists the rune lines.
            var rings = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            var teal = MonBrush("AccentTeal");
            for (var k = 0; k < item.Sockets; k++)
            {
                var inIt = k < l.Socketed.Count ? l.Socketed[k].Name : "";
                rings.Children.Add(new Border
                {
                    Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderBrush = inIt.Length > 0 ? teal : MonBrush("OutlineStrong"),
                    BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 3, 0), Background = inIt.Length > 0 ? teal : Brushes.Transparent,
                    ToolTip = inIt.Length > 0 ? inIt : l.Socketed.Count > 0 ? "empty" : "not recorded",
                });
            }
            socketsValue = rings;
        }
        Figure(2, socketsLabel, socketsValue);
        if (needs.Count > 0)
        {
            var requires = MonText(string.Join(", ", needs), 11, onSurface, FontWeights.Medium, new Thickness(0, 2, 0, 0));
            Figure(3, MonText("Requires", 10, muted), requires);
        }
        Put(new Border
        {
            BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = radiusMd, Padding = new Thickness(10, 4, 10, 5),
            Margin = new Thickness(0, 0, 0, 8), Child = figures,
        }, 2);

        // 3: Augments, Granted skill, Implicit / corruption - "none" when the item has none.
        var cells = new StackPanel();
        TextBlock CellLine(string label)
        {
            var t = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
            t.Inlines.Add(new System.Windows.Documents.Run(label.ToUpperInvariant() + "  ") { FontSize = 9.5, FontWeight = FontWeights.Medium, Foreground = muted });
            return t;
        }
        void Lines(TextBlock t, IEnumerable<(string Text, Brush Brush)> lines) => Entries(t, lines.Select(x => new[] { x }));
        // Entries split by "; ", each entry's parts by a space (a rune's name in teal, then what it gives).
        void Entries(TextBlock t, IEnumerable<(string Text, Brush Brush)[]> entries)
        {
            var any = false;
            foreach (var parts in entries)
            {
                if (any) t.Inlines.Add(new System.Windows.Documents.Run("; ") { Foreground = faint });
                for (var p = 0; p < parts.Length; p++)
                    t.Inlines.Add(new System.Windows.Documents.Run((p > 0 ? " " : "") + parts[p].Text) { Foreground = parts[p].Brush });
                any = true;
            }
            if (!any) t.Inlines.Add(new System.Windows.Documents.Run("none") { Foreground = faint });
        }
        // His 12-06: "the sockets say what is in them in the Augments cell" - each socketed rune or soul core by name (07's teal) with the lines it gives,
        // then the empty sockets and an anointment.
        // CLAUDE-CHOICE(monitor-augments-from-sockets): when the listing recorded its sockets (Socketed), the cell is built from them; a socket's lines
        // are its own (MonitorSocket.Lines), and when none of them carry lines the item's rune lines follow the names. An older record (no Socketed)
        // lists the item's rune lines as before. | IMPLIES: the item's rune lines are not repeated when the sockets carry their own.
        var anointments = item.Mods.Where(m => m.Kind == "enchant" && m.Text.StartsWith("Allocates ", StringComparison.Ordinal)).Select(m => m.Text).ToList();
        var augments = CellLine("Augments");
        var augmentEntries = new List<(string Text, Brush Brush)[]>();
        (string, Brush)[] One(string text, Brush brush) => [(text, brush)];
        var runeLines = item.Mods.Where(m => m.Kind == "rune" && !BondedHidden(m.Text)).Select(m => One(m.Text, modBrush));
        var filled = l.Socketed.Where(s => s.Name.Length > 0).Select(Unbonded).ToList(); // T83: bonded lines hidden unless Settings shows them
        if (filled.Count > 0)
        {
            // A socket's name and what it gives are one entry ("Desert Rune +12% to Fire Resistance", as 07).
            var teal = MonBrush("AccentTeal");
            foreach (var s in filled)
                augmentEntries.Add(s.Lines.Count > 0 ? [(s.Name, teal), (string.Join(", ", s.Lines), modBrush)] : [(s.Name, teal)]);
            if (filled.All(s => s.Lines.Count == 0)) augmentEntries.AddRange(runeLines);
        }
        else augmentEntries.AddRange(runeLines);
        var empty = l.Socketed.Count > 0 ? Math.Max(0, item.Sockets - filled.Count) : 0;
        if (empty > 0) augmentEntries.Add(One($"{empty} socket{(empty == 1 ? "" : "s")} empty", faint));
        augmentEntries.AddRange(anointments.Select(a => One(a, modBrush)));
        Entries(augments, augmentEntries);
        cells.Children.Add(augments);
        cells.Children.Add(MonSkillCell(item));
        // CLAUDE-CHOICE(monitor-enchant-lines): a corrupted item's enchant lines other than an anointment are its corruption (in the corrupted colour), as
        // the hover card reads them; an uncorrupted item's other enchants are shown here too, in the modifier colour, so no line is left out.
        var implicitLine = CellLine("Implicit / corruption");
        Lines(implicitLine, item.Mods.Where(m => m.Kind == "implicit").Select(m => (m.Text, modBrush))
            .Concat(item.Mods.Where(m => m.Kind == "enchant" && !anointments.Contains(m.Text)).Select(m => (m.Text, item.Corrupted ? MonBrush("VerdictWorse") : modBrush))));
        cells.Children.Add(implicitLine);
        Put(new Border
        {
            BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = radiusMd, Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 0, 8), Child = cells,
        }, 3);

        // 4: its lines, filling the rest of the card. A unique's under "Unique modifiers"; a rare's or magic item's split into prefixes and suffixes when
        // listing recorded its lines' sides (MonitorListing.Sides, Core since 12-06), else under "Modifiers" (an older record).
        // His 12-06 (DESIGN.md "PRICE MONITOR"): "a rare's lines split into prefixes and suffixes as everywhere else".
        // The side is taken by the line's place among ALL mod lines (Sides is aligned with Lines[1..]), before the implicit / enchant / rune lines are
        // set aside.
        var affixes = item.Mods.Select((m, i) => (m.Kind, m.Text, Side: MonitorLineSide(l, i)))
            .Where(x => x.Kind is not ("implicit" or "enchant" or "rune")).ToList();
        int? slots = item.Rarity switch { "Rare" => 3, "Magic" => 1, _ => null };
        UIElement modsArea;
        if (slots is { } n && l.Sides.Count > 0)
        {
            // CLAUDE-CHOICE(monitor-hybrid-under-prefixes): a "PS" line (one made of a prefix and a suffix) is shown under Prefixes with "(prefix and
            // suffix)" after it, and counted in both sides' "n of 3" (it fills a slot of each) | IMPLIES: Prefixes and Suffixes can add up to more than
            // the lines shown.
            // CLAUDE-CHOICE(monitor-unsided-lines): an affix line with no side (the site gave no tier) goes under a third group, "Modifiers", as the hover
            // card does; Prefixes and Suffixes always show, "none" when empty (07 and the hover card) | IMPLIES: a rare with an unsided line shows
            // three groups, each a third of the height.
            var prefixes = affixes.Where(x => x.Side is "P" or "PS").Select(x => (x.Kind, x.Side == "PS" ? x.Text + "  (prefix and suffix)" : x.Text)).ToList();
            var suffixes = affixes.Where(x => x.Side == "S").Select(x => (x.Kind, x.Text)).ToList();
            var unsided = affixes.Where(x => x.Side is not ("P" or "S" or "PS")).Select(x => (x.Kind, x.Text)).ToList();
            var prefixCount = affixes.Count(x => x.Side is "P" or "PS");
            var suffixCount = affixes.Count(x => x.Side is "S" or "PS");
            var groups = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Rows = unsided.Count > 0 ? 3 : 2 };
            groups.Children.Add(MonModGroup($"Prefixes {prefixCount} of {n}", prefixes, new Thickness(0, 0, 0, 4)));
            groups.Children.Add(MonModGroup($"Suffixes {suffixCount} of {n}", suffixes, new Thickness(0, 4, 0, unsided.Count > 0 ? 4 : 0)));
            if (unsided.Count > 0) groups.Children.Add(MonModGroup($"Modifiers {unsided.Count}", unsided, new Thickness(0, 4, 0, 0)));
            modsArea = groups;
        }
        else modsArea = MonModGroup($"{(item.Rarity == "Unique" ? "Unique modifiers" : "Modifiers")} {affixes.Count}",
            affixes.Select(x => (x.Kind, x.Text)).ToList(), new Thickness(0));
        Put(modsArea, 4);

        var card = new Border
        {
            Background = look switch { "raised" => MonBrush("MonRaisedCardFill"), "lowered" => MonLowered(0x0D), _ => MonBrush("MonGoneCardFill") },
            BorderBrush = look switch { "raised" => MonBrush("MonRaisedCardRim"), "lowered" => MonLowered(0x80), _ => MonBrush("Outline") },
            BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusLg"), Padding = new Thickness(12), Child = grid, ToolTip = tip,
        };
        if (track is { } t)
        {
            // His 07:41 "Maybe if you click it, it will show you the full history sort of thing" (monitor-history-view).
            var historyView = MonHistoryView(t, goneBy, look == "sold");
            Grid.SetRow(historyView, 2);
            Grid.SetRowSpan(historyView, 3);
            grid.Children.Add(historyView);
            void Show(bool open)
            {
                historyView.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                foreach (var part in itemParts) part.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            }
            if (MonitorHistoryOpenFixture(l)) _monitorOpenHistories.Add(t.Identity);
            Show(_monitorOpenHistories.Contains(t.Identity));
            card.Cursor = System.Windows.Input.Cursors.Hand;
            card.MouseLeftButtonUp += (_, e) =>
            {
                var open = !_monitorOpenHistories.Remove(t.Identity);
                if (open) _monitorOpenHistories.Add(t.Identity);
                Show(open);
                e.Handled = true;
            };
        }
        return card;
    }

    /// <summary>
    /// The item's square: its picture from the game's files (MonItemArt) in its rarity's ring, its marks (corrupted, fractured, crafted) on small badges
    /// at its top right.
    /// CLAUDE-CHOICE(monitor-art-stand-in): the name's first letter stands in until the picture comes, and stays when the game's files have none (or
    /// the game is not found) | IMPLIES: a square can show a letter for a moment (the first picture of a session opens the game's index, 2-3 s).
    /// </summary>
    FrameworkElement MonItemSquare(MonitorListing l, MonitorItemView item, List<(string Glyph, string Brush, string Label)> states)
    {
        var g = new Grid { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Center };
        var frame = new Border
        {
            CornerRadius = (CornerRadius)FindResource("RadiusMd"), Background = MonBrush("Canvas"), BorderBrush = MonRarity(item.Rarity, rim: true),
            BorderThickness = new Thickness(2),
            Child = new TextBlock
            {
                Text = MonitorRow.LetterOf(item.Name.Length > 0 ? item.Name : l.Name), FontSize = 17, FontWeight = FontWeights.SemiBold,
                Foreground = MonRarity(item.Rarity, rim: false), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        g.Children.Add(frame);
        var gen = _monitorDetailGen;
        MonItemArt(l, picture => frame.Child = MonArtImage(picture, 2), () => gen == _monitorDetailGen);
        if (states.Count > 0)
        {
            var badges = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -8, -8, 0),
            };
            foreach (var (glyph, brush, label) in states)
                badges.Children.Add(new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = MonBrush("Canvas"), BorderBrush = MonBrush("OutlineStrong"),
                    BorderThickness = new Thickness(1), Margin = new Thickness(2, 0, 0, 0), ToolTip = label, Child = MonGlyph(glyph, 10, MonBrush(brush)),
                });
            g.Children.Add(badges);
        }
        return g;
    }

    /// <summary>
    /// The Granted skill cell - his 12-06: "some items have like levels to them ... they have a skill with like a specific, like wands have this, where
    /// they have like a specific skill on them and then levels on that skill": the skill's icon (GameArtImages.ForSkillAsync, the stand-in square until it comes), its name and a
    /// "level n" pill; "none" when the item has none; "not recorded" for a listing recorded before Core kept them (monitor-new-fields-known).
    /// </summary>
    WrapPanel MonSkillCell(MonitorItemView item)
    {
        var cell = new WrapPanel { Margin = new Thickness(0, 1, 0, 1) };
        var label = MonText("GRANTED SKILL  ", 9.5, MonBrush("OnSurfaceMuted"), FontWeights.Medium);
        label.VerticalAlignment = VerticalAlignment.Center;
        cell.Children.Add(label);
        if (!item.SkillsKnown || item.GrantedSkills.Count == 0)
        {
            var none = MonText(item.SkillsKnown ? "none" : "not recorded", 11, MonBrush("OnSurfaceFaint"));
            none.VerticalAlignment = VerticalAlignment.Center;
            if (!item.SkillsKnown) none.ToolTip = "This listing was recorded before the monitor kept granted skills (it is from an older run).";
            cell.Children.Add(none);
            return cell;
        }
        foreach (var granted in item.GrantedSkills)
        {
            var (name, level) = SkillParts(granted);
            // His 12-06: "there should be like icons for those skills ... We should pull in the icon for them" - the skill's own icon from the game's
            // files (GameArtImages.ForSkillAsync); the stand-in square (Glass fill, Outline ring, the skill's first letter) until it comes, or when the
            // game has none.
            var icon = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = MonBrush("Glass"), BorderBrush = MonBrush("Outline"),
                BorderThickness = new Thickness(1), ToolTip = name,
                Child = new TextBlock
                {
                    Text = MonitorRow.LetterOf(name), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = MonBrush("OnSurfaceMuted"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var gen = _monitorDetailGen;
            MonArt("skill:" + name, () => null, () => GameArtImages.ForSkillAsync(name),
                picture =>
                {
                    icon.Background = Brushes.Transparent;
                    icon.BorderBrush = MonBrush("OutlineStrong");
                    icon.Child = MonArtImage(picture, 0);
                },
                () => gen == _monitorDetailGen);
            icon.Margin = new Thickness(0, 0, 5, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(icon);
            var skillName = MonText(name, 11, MonBrush("OnSurface"), FontWeights.Medium, new Thickness(0, 0, 5, 0));
            skillName.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(skillName);
            if (level is { } lv)
            {
                var pill = MonPill($"level {lv}", "MonSkillFill", "MonSkillRim", "OnSurface", 10.5);
                pill.Margin = new Thickness(0, 0, 8, 0);
                cell.Children.Add(pill);
            }
        }
        return cell;
    }

    /// <summary>
    /// A group of an item's lines: its heading ("UNIQUE MODIFIERS 4", counting only the lines drawn here - implicit, enchant and rune lines are in the
    /// cells above), then the lines in one box - his "their lines bigger" (07's 13.5).
    /// CLAUDE-CHOICE(monitor-lines-top): the lines sit at the top of their box at their own height; the box itself still reaches the card's bottom, so
    /// the cards keep filling the page (his "these tiles in the right section can just go all the way down") | IMPLIES: a card with few lines has an
    /// empty box below them, not lines spread over a box as tall as its neighbour's (round 3, item 11).
    /// </summary>
    DockPanel MonModGroup(string heading, List<(string Kind, string Text)> lines, Thickness margin)
    {
        var group = new DockPanel { Margin = margin };
        var title = MonText(heading.ToUpperInvariant(), 10, MonBrush("OnSurfaceMuted"), FontWeights.Medium, new Thickness(4, 0, 4, 3));
        DockPanel.SetDock(title, Dock.Top);
        group.Children.Add(title);
        var outline = MonBrush("Outline");
        var rows = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        if (lines.Count == 0) rows.Children.Add(MonText("none", 13.5, MonBrush("OnSurfaceFaint"), margin: new Thickness(10, 6, 10, 6)));
        for (var k = 0; k < lines.Count; k++)
        {
            var (kind, text) = lines[k];
            var row = new DockPanel();
            var (glyph, brush) = kind == "fractured" ? (MonStateKinds[1].Glyph, MonStateKinds[1].Brush) : kind == "crafted" ? (MonStateKinds[2].Glyph, MonStateKinds[2].Brush) : ("", "");
            if (glyph.Length > 0)
            {
                var sign = MonGlyph(glyph, 11, MonBrush(brush));
                sign.Margin = new Thickness(6, 0, 0, 0);
                sign.ToolTip = kind;
                DockPanel.SetDock(sign, Dock.Right);
                row.Children.Add(sign);
            }
            var shown = kind is "explicit" or "fractured" or "crafted" ? text : $"{text}  ({kind})";
            var line = MonText(shown, 13.5, MonBrush("Mod"));
            line.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(line);
            rows.Children.Add(new Border
            {
                BorderBrush = outline, BorderThickness = new Thickness(0, k == 0 ? 0 : 1, 0, 0), Padding = new Thickness(10, 5, 10, 5), Child = row,
            });
        }
        group.Children.Add(new Border
        {
            BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), Child = rows,
        });
        return group;
    }

    // ---------- small pieces of the page's look ----------

    static TextBlock MonText(string text, double size, Brush brush, FontWeight? weight = null, Thickness? margin = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
        Margin = margin ?? new Thickness(0),
    };

    /// <summary>A section's heading in the design's small capitals.</summary>
    TextBlock MonLabel(string text, Thickness margin) => MonText(text.ToUpperInvariant(), 10.5, MonBrush("OnSurfaceMuted"), FontWeights.Medium, margin);

    /// <summary>A section inside the card (the shared Section style), 07's padding.</summary>
    Border MonSection(UIElement child) => new() { Style = (Style)FindResource("Section"), Padding = new Thickness(16, 12, 16, 12), Child = child };

    /// <summary>A note above the sections (a wait for room, a failed run) in a faint bubble.</summary>
    Border MonNote(string text, Brush brush) => new()
    {
        Style = (Style)FindResource("Bubble"), Margin = new Thickness(0, 0, 0, 10), Child = MonText(text, 12, brush),
    };

    /// <summary>A small rounded label in the page's see-through colours.</summary>
    Border MonPill(string text, string fill, string rim, string fore, double size = 11) => MonPillOf(text, MonBrush(fill), MonBrush(rim), MonBrush(fore), size);

    /// <summary>The same pill from brushes (the lowered pill's teal is made in code, monitor-lowered-colour).</summary>
    static Border MonPillOf(string text, Brush fill, Brush rim, Brush fore, double size = 11) => new()
    {
        Background = fill, BorderBrush = rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
        Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = fore },
    };

    TextBlock MonGlyph(string glyph, double size, Brush brush) => new()
    {
        Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = size, Foreground = brush,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    // ---------- adding, and the buttons ----------

    /// <summary>A monitor added from the page; the note says what happened. Its first run starts on the thread pool, so the window stays free. Returns the
    /// monitor added (or the one of that search already in the list), null when none was (the note says why): the Item search page's "Create price
    /// monitor" says it on its own page (TM11).</summary>
    MonitorRun? AddMonitor(string linkOrId, string name, bool keepNameBox = false)
    {
        // CLAUDE-CHOICE(monitor-name-cleared): the Name box is emptied by every add, whether it worked or not, and when the paste-link fold closes
        // (review U2 finding 7) - the box stays folded away as 07 draws it | IMPLIES: a name is never carried, unseen, to a later add; after a refused
        // link its name is typed again.
        // keepNameBox: the Item search page's Create price monitor, whose name is not this box's - the box is left as he typed it (the fresh check's F4).
        if (!keepNameBox) MonitorNameBox.Text = "";
        if (_monitors is null)
        {
            MonitorAddNote.Text = "The monitors are not running (monitors.json was not read).";
            return null;
        }
        // T60's check: a check run never starts a monitor's timer, so no first run can reach the trade site (start: false); the monitor is left "on but
        // never started", as every saved monitor is in a check run (StartMonitors).
        // CLAUDE-CHOICE(check-run-never-starts-monitor): in check runs only (TestMode) MonitorService.Add is told not to start the monitor | IMPLIES: his
        // app is unchanged (TestMode never in it); a check's monitor shows "off" and has no run.
        if (_monitors.Add(linkOrId, name, MonitorMinutes(), out var why, start: !TestMode) is not { } run)
        {
            MonitorAddNote.Text = why;
            return null;
        }
        if (TestMode)
        {
            Log.Info($"Check run: \"{run.Spec.Name}\" added, its timer not started (running {run.Running}) - a check run never runs a monitor.");
            if (!run.HistoryLoaded) _ = LoadMonitorHistoryAsync(run); // its record read, as the timer's first step would (and StartMonitors does in a check run)
        }
        MonitorAddNote.Text = $"\"{run.Spec.Name}\" runs every {run.Spec.IntervalMinutes} minutes while the app is open.";
        SelectMonitor(run);
        return run;
    }

    /// <summary>The search open in the browser, read as Create live search reads it.</summary>
    void MonitorFromBrowser_Click(object sender, RoutedEventArgs args) => MonitorFromOpenSearch(MonitorNameBox.Text.Trim());

    /// <summary>
    /// The one way a monitor is made of the search open in the Item search page's browser: this page's "Monitor the open item search" and the Item
    /// search page's "Create price monitor" (Dillon 12-06 16:48: "a button that says create price monitor ... you should be able to do it from the item
    /// search page"). This page's note says what happened; null when no monitor was added.
    /// </summary>
    MonitorRun? MonitorFromOpenSearch(string name, bool keepNameBox = false)
    {
        // A check run's browser never leaves about:blank, so T60's check stands a made-up search in for the browser's (TestMode only, CheckOpenSearch).
        var source = CheckOpenSearch ?? _browser?.CoreWebView2?.Source ?? _browser?.Source?.ToString();
        if (string.IsNullOrEmpty(source))
        {
            MonitorAddNote.Text = "The browser is not running yet.";
            return null;
        }
        if (_monitors?.ParseSearch(source) is null || !source.Contains("/trade2/search/", StringComparison.Ordinal))
        {
            MonitorAddNote.Text = "The page open in the browser (Item search page) is not a trade search yet: set its filters and press Search there, then come back.";
            return null;
        }
        return AddMonitor(source, name, keepNameBox);
    }

    /// <summary>07's "or paste a trade search link": opens (or folds away) the link box, its Add and the Name box (monitor-paste-link-folds).</summary>
    void MonitorPasteLink_Click(object sender, RoutedEventArgs args)
    {
        var open = MonitorLinkPanel.Visibility != Visibility.Visible;
        MonitorLinkPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) MonitorLinkBox.Focus();
        else MonitorNameBox.Text = ""; // monitor-name-cleared: a folded-away name is never used

    }

    void MonitorAddLink_Click(object sender, RoutedEventArgs args)
    {
        AddMonitor(MonitorLinkBox.Text.Trim(), MonitorNameBox.Text.Trim());
        if (MonitorAddNote.Text.StartsWith('"')) MonitorLinkBox.Text = "";
    }

    /// <summary>
    /// The price check's "Monitor" button: a monitor of that price's search, named after the item and which price it is.
    /// CLAUDE-CHOICE(monitor-from-check-shows-page): the Price monitor page comes up with the new monitor selected; its interval is the page's choice (30
    /// minutes unless he picked another), changed afterwards on the monitor's side of the page.
    /// </summary>
    public void MonitorFromPriceCheck(string league, string searchId, string item, string priceTitle)
    {
        Pages.SelectedItem = MonitorPage;
        AddMonitor($"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{searchId}", $"{item} - {MonitorPriceName(priceTitle)}");
    }

    /// <summary>The price card's title, short: "as is", "normalized", "tier floor".</summary>
    static string MonitorPriceName(string title) =>
        title.StartsWith("Normalized", StringComparison.Ordinal) ? "normalized"
        : title.StartsWith("At its tiers", StringComparison.Ordinal) ? "tier floor"
        : title.ToLowerInvariant();

    /// <summary>Run now: the run works on the thread pool (the window stays free); a run of this monitor already going means none is started.</summary>
    async void MonitorRunNow_Click(object sender, RoutedEventArgs args)
    {
        if (_monitors is null || SelectedMonitor is not { } run) return;
        var monitors = _monitors;
        MonitorRunNowButton.IsEnabled = false;
        try
        {
            // Null: a run of it is going, or its timer's run went while Run now waited for the record to be read (RunOnceAsync).
            // A wait for room is said even when an earlier run failed (the failure has its own note in the detail).
            if (await Task.Run(() => monitors.RunNowAsync(run)) is null)
            {
                if (MonWaiting(run) is { } room) SetMonitorWaitNote(run, room);
                else if (run.LastError is null)
                    MonitorAddNote.Text = run.Busy ? $"\"{run.Spec.Name}\" is already running." : $"\"{run.Spec.Name}\" just ran (its timer's run went first).";
            }
        }
        catch (Exception ex)
        {
            Log.Error("price monitor", $"{run.Spec.Name}: Run now failed", ex, new { monitor = run.Spec.Name, league = run.Spec.League, searchId = run.Spec.SearchId });
        }
        ShowMonitors();
    }

    void MonitorOpen_Click(object sender, RoutedEventArgs args)
    {
        if (SelectedMonitor is { } run) OpenSearchInBrowser(run.Spec.League, run.Spec.SearchId);
    }

    void MonitorStartStop_Click(object sender, RoutedEventArgs args)
    {
        if (_monitors is null || SelectedMonitor is not { } run) return;
        if (run.Running) _monitors.Stop(run);
        else _monitors.Start(run);
        ShowMonitors();
    }

    void MonitorRemove_Click(object sender, RoutedEventArgs args)
    {
        if (_monitors is null || SelectedMonitor is not { } run) return;
        _monitors.Remove(run);
        MonitorAddNote.Text = $"\"{run.Spec.Name}\" removed; its record stays in the data folder (monitor).";
        ShowMonitors();
    }

    // ---------- T60: Create price monitor opens the page ----------

    /// <summary>
    /// The Price monitor page brought up with this monitor selected - T60, Dillon 12-07 15:48 UTC: "when you press create price monitor on the item search,
    /// it should open up the price monitor with that new item search just created." The Item search page's Create price monitor calls it; a note, when
    /// given, goes under the page's add buttons.
    /// </summary>
    void ShowMonitorPage(MonitorRun run, string? note = null)
    {
        Pages.SelectedItem = MonitorPage;
        SelectMonitor(run);
        if (note is not null) MonitorAddNote.Text = note;
        if (TestMode)
            Log.Info($"MONITOR CREATE CHECK page: {(MonitorOnScreen ? "Price monitor" : "NOT the Price monitor")}, selected \"{SelectedMonitor?.Spec.Name ?? "none"}\" " +
                     $"(the monitor made: \"{run.Spec.Name}\" -> {(SelectedMonitor == run ? "SAME" : "DIFFERENT")})");
    }

    // ---------- T66a: Run now's "did not run yet" note goes when the monitor runs or its wait ends ----------

    /// <summary>
    /// Run now's note while the monitor waits for room ("did not run yet. Waiting for room until 08:42 ..."), its monitor and that monitor's last attempt
    /// then. T66a (his picture at 08:48, read by the lead session): the note stayed after the monitor ran - VERIFIED by reading: the note is the left
    /// pane's MonitorAddNote, written only by his own actions (add, Run now, an interval, remove), and a run's Changed redraws the rows and the detail
    /// only, so nothing took it away.
    /// </summary>
    (MonitorRun Run, string Text, DateTime? Attempt)? _monitorWaitNote;
    System.Windows.Threading.DispatcherTimer? _monitorWaitNoteTimer;

    /// <summary>Run now's note for a monitor waiting for room; it goes by itself once the wait's time has passed (a second after).</summary>
    void SetMonitorWaitNote(MonitorRun run, PoE2PriceTool.Net.RequestGuard.Room room)
    {
        var text = $"\"{run.Spec.Name}\" did not run yet. {MonRoomLine(run, room)}";
        MonitorAddNote.Text = text;
        _monitorWaitNote = (run, text, run.LastAttemptUtc);
        _monitorWaitNoteTimer?.Stop();
        var left = room.AtUtc - DateTime.UtcNow + TimeSpan.FromSeconds(1);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = left > TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_monitorWaitNoteTimer != timer) return;
            // CLAUDE-CHOICE(wait-note-gone-at-wait-end): at the wait's end the note goes even when the monitor is waiting again (the site's share still
            // used) | IMPLIES: the monitor's row and detail say the new wait; the note under the add buttons never shows a time that has passed.
            ClearMonitorWaitNote("its wait ended");
            // The row's and the detail's own "waiting for room until" lines are drawn again too (a monitor that is off gets no Changed at that time).
            if (MonitorOnScreen) ShowMonitors();
        };
        _monitorWaitNoteTimer = timer;
        timer.Start();
    }

    /// <summary>A monitor changed: Run now's note about it goes when it ran or is running - a run started (Busy), a new attempt, or the wait is no
    /// longer its own (Start and Stop end a wait).</summary>
    void ClearMonitorWaitNoteIfRan(MonitorRun run)
    {
        if (_monitorWaitNote is not { } note || note.Run != run) return;
        if (run.Busy || run.LastAttemptUtc != note.Attempt) ClearMonitorWaitNote("it ran");
        else if (run.RoomWait is null) ClearMonitorWaitNote("its wait ended");
    }

    /// <summary>
    /// The note taken away.
    /// CLAUDE-CHOICE(wait-note-cleared-empty): the place is left empty (no "ran at" line: the row and the header say the last run) | IMPLIES: a note
    /// of his own later action (an add, a remove) that replaced it stays as it is.
    /// </summary>
    void ClearMonitorWaitNote(string why)
    {
        if (_monitorWaitNote is not { } note) return;
        _monitorWaitNote = null;
        _monitorWaitNoteTimer?.Stop();
        _monitorWaitNoteTimer = null;
        var shown = MonitorAddNote.Text == note.Text;
        if (shown) MonitorAddNote.Text = "";
        if (TestMode) Log.Info($"WAIT NOTE \"{note.Run.Spec.Name}\": {why} - {(shown ? "its note cleared" : "another note had replaced it, left as it is")}");
    }

    // ---------- Claude's checks of T60 and T66a (TestMode only) ----------

    /// <summary>T60's check: a made-up trade search link stood in for the browser's (whose check-run page is about:blank); null in his app.</summary>
    string? _monitorCheckSearch;
    string? CheckOpenSearch => TestMode ? _monitorCheckSearch : null;

    /// <summary>
    /// CLAUDE-CHOICE(monitor-page-check-hooks): Claude's check runs only (TestMode) -
    /// POE2PT_MONITOR_CREATE_CHECK=1 (T60): the Item search page shown, a made-up search (a Siphoning Wand search, its id made here) stood in for the
    /// browser's (in BrowserSearch and MonitorFromOpenSearch), Create price monitor pressed (its own Click), then "MONITOR CREATE CHECK" lines: the
    /// branch taken (made, or - a second run on the same config copy - already a monitor), the page on screen, the monitor selected, and after 8 s
    /// that its first run never started. POE2PT_MONITOR_WAIT_NOTE_CHECK=1 (T66a): "WAIT NOTE CHECK" lines - Run now's note for a made-up monitor
    /// (never in the list, never started) shown, then a stand-in run (its Busy and last attempt set by reflection, as a run sets them) through the
    /// page's own Changed handler; a 3-second made-up wait left to end; another note that replaced the note left alone. No request, nothing saved
    /// but the check's own copy of monitors.json (T60's monitor). | IMPLIES: the player's app never has TestMode.
    /// </summary>
    async void StartMonitorPageChecks()
    {
        if (!TestMode) return;
        try
        {
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_CREATE_CHECK") == "1") await MonitorCreateCheckAsync();
            if (Environment.GetEnvironmentVariable("POE2PT_MONITOR_WAIT_NOTE_CHECK") == "1") await MonitorWaitNoteCheckAsync();
        }
        catch (Exception ex) { Log.Error("price monitor", "the monitor page's check failed", ex); }
    }

    /// <summary>A search id as the site makes them: the query, gzip-compressed and base64url-encoded (MonitorService.DecodeQuery reads it back).</summary>
    static string CheckSearchId(string query)
    {
        using var packed = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(System.Text.Encoding.UTF8.GetBytes(query));
        return Convert.ToBase64String(packed.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    async Task MonitorCreateCheckAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        Pages.SelectedItem = LivePage;
        var id = CheckSearchId("""{"status":{"option":"securable"},"type":"Siphoning Wand","stats":[{"type":"and","filters":[]}],"filters":{"type_filters":{"filters":{"rarity":{"option":"rare"}}}}}""");
        _monitorCheckSearch = SearchUrl(_e.Settings.League, id);
        // A second check run on the same config copy finds the search already monitored (the "had" branch, create-monitor-existing-shown).
        var count = _monitors?.Runs.Count ?? 0;
        var had = _monitors?.Runs.Any(r => r.Spec.SearchId == id) == true;
        Log.Info($"MONITOR CREATE CHECK before: page {(Pages.SelectedItem == LivePage ? "Item search" : "NOT Item search")}, {count} monitors, " +
                 $"the made-up search {id[..12]}... stood in for the browser's ({(had ? "already a monitor of it: the press should show it" : "no monitor of it yet: the press should make one")})");
        LiveCreateMonitor_Click(this, new RoutedEventArgs());
        _monitorCheckSearch = null;
        var made = _monitors?.Runs.FirstOrDefault(r => r.Spec.SearchId == id);
        var countAfter = _monitors?.Runs.Count ?? 0;
        var branchOk = made is not null && (had
            ? countAfter == count && LiveAddNote.Text.StartsWith("Already a price monitor", StringComparison.Ordinal)
            : countAfter == count + 1 && LiveAddNote.Text.StartsWith("Price monitor \"", StringComparison.Ordinal));
        Log.Info($"MONITOR CREATE CHECK after: {(made is null ? "NO monitor" : $"\"{made.Spec.Name}\" {(had ? "already there, not added again" : "made")}")}, {countAfter} monitors; " +
                 $"the Item search note: \"{LiveAddNote.Text}\"; the page's note: \"{MonitorAddNote.Text}\"  ->  {(branchOk ? "SAME" : "DIFFERENT")}");
        await Task.Delay(TimeSpan.FromSeconds(8));
        if (made is null) return;
        var held = !made.Running && !made.Busy && made.LastAttemptUtc is null && made.State.Latest is null;
        Log.Info($"MONITOR CREATE CHECK 8 s later: page {(MonitorOnScreen ? "Price monitor" : "NOT the Price monitor")}, selected \"{SelectedMonitor?.Spec.Name ?? "none"}\"; " +
                 $"its first run: {(held ? "not started (not running, no attempt, no record) -> SAME" : $"STARTED (running {made.Running}, busy {made.Busy}, attempt {made.LastAttemptUtc}) -> DIFFERENT")}");
    }

    async Task MonitorWaitNoteCheckAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        // A stand-in for what a run sets on its monitor (internal to Core's MonitorRun; set here by reflection, in this check only).
        static void Set(MonitorRun r, string property, object? value) => typeof(MonitorRun).GetProperty(property)!.SetValue(r, value);
        var (same, different) = (0, 0);
        void Line(string step, bool expectShown)
        {
            var text = MonitorAddNote.Text;
            var shown = text.Contains("did not run yet", StringComparison.Ordinal);
            if (shown == expectShown) same++;
            else different++;
            Log.Info($"WAIT NOTE CHECK {step}: the note \"{text}\"  |  expected {(expectShown ? "shown" : "gone")}  ->  {(shown == expectShown ? "SAME" : "DIFFERENT")}");
        }
        var madeUp = new MonitorRun { Spec = new MonitorSpec { Name = "Check: made-up monitor", League = _e.Settings.League, SearchId = "check-made-up", IntervalMinutes = 30 } };

        // 1. Run now found no room until a minute from now; then the run happens (as the timer's run at that time: Busy, a new attempt, the wait gone).
        var room = new PoE2PriceTool.Net.RequestGuard.Room(DateTime.UtcNow.AddMinutes(1), null);
        Set(madeUp, nameof(MonitorRun.RoomWait), room);
        SetMonitorWaitNote(madeUp, room);
        Line("1 Run now waits for room", expectShown: true);
        MonitorChanged(madeUp); // a Changed that is not a run (a redraw): the note stays
        Line("1 a redraw before the run", expectShown: true);
        Set(madeUp, nameof(MonitorRun.RoomWait), null);
        Set(madeUp, nameof(MonitorRun.Busy), true);
        Set(madeUp, nameof(MonitorRun.LastAttemptUtc), DateTime.UtcNow);
        MonitorChanged(madeUp);
        Line("1 after the run started", expectShown: false);
        Set(madeUp, nameof(MonitorRun.Busy), false);

        // 2. A 3-second wait, nothing runs: the note goes when the wait ends (its timer, a second after).
        room = new PoE2PriceTool.Net.RequestGuard.Room(DateTime.UtcNow.AddSeconds(3), null);
        Set(madeUp, nameof(MonitorRun.RoomWait), room);
        SetMonitorWaitNote(madeUp, room);
        Line("2 Run now waits 3 s for room", expectShown: true);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Line("2 halfway through the wait", expectShown: true);
        await Task.Delay(TimeSpan.FromSeconds(4));
        Line("2 after the wait ended", expectShown: false);

        // 3. A note of his own later action replaced it: left as it is when the wait ends.
        room = new PoE2PriceTool.Net.RequestGuard.Room(DateTime.UtcNow.AddSeconds(2), null);
        Set(madeUp, nameof(MonitorRun.RoomWait), room);
        SetMonitorWaitNote(madeUp, room);
        Line("3 Run now waits 2 s for room", expectShown: true);
        const string other = "\"Check: another monitor\" removed; its record stays in the data folder (monitor).";
        MonitorAddNote.Text = other;
        await Task.Delay(TimeSpan.FromSeconds(4));
        var kept = MonitorAddNote.Text == other;
        if (kept) same++;
        else different++;
        Log.Info($"WAIT NOTE CHECK 3 after the wait ended: the note \"{MonitorAddNote.Text}\"  |  expected the other note kept  ->  {(kept ? "SAME" : "DIFFERENT")}");
        MonitorAddNote.Text = "";
        Log.Info($"WAIT NOTE CHECK done: {same} SAME, {different} DIFFERENT");
    }
}
