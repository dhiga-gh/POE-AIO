using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App.Buy;

/// <summary>
/// The Buy maps page's check (round 98; a check run only, never in his app): Search is pressed on made-up listings instead of the trade site - POE2PT_BUY_FIXTURE
/// names a file of fetch answers ("result" entries) - and the page's own query is written to the log (and to POE2PT_BUY_QUERY_OUT when set), so a query can
/// be tried on the site by hand with the Cli. POE2PT_BUY_CHECK sets the page: "view=tablets;kind=Breach;rarity=rare;full=1;lines=stat_1:40,stat_2;uncommon=1;match=any"
/// or "view=waystones;tier=15;hits=0,2,0,0;totals=0,0,20,0;rarity=rare;corrupted=false", and "sort=&lt;column header&gt;" sorts the listings by it (down); "held=1" (round 129) marks the result held back.
/// </summary>
public partial class BuyView
{
    List<Listing>? _fixture;
    bool _checkHeld; // round 129: "held=1" - the result as if the fetching stopped for the monitors' share (the note it gets)

    BuyResult CheckResult(JsonObject query, Func<Listing, bool> keep, string sellers, IReadOnlyList<int> site, IReadOnlyList<int> here)
    {
        var json = query.ToJsonString();
        Log.Info("BUY PAGE QUERY: " + json);
        if (Environment.GetEnvironmentVariable("POE2PT_BUY_QUERY_OUT") is { Length: > 0 } outFile) File.WriteAllText(outFile, json);
        _fixture ??= LoadFixture();
        var shown = _fixture.Where(keep).ToList();
        return new BuyResult("Standard", new SearchResult("", _fixture.Count, [.. _fixture.Select(l => l.Id)]), shown, sellers) { Fetched = _fixture.Count, SiteCounted = site, HereCounted = here, HeldBack = _checkHeld };
    }

    static List<Listing> LoadFixture()
    {
        if (Environment.GetEnvironmentVariable("POE2PT_BUY_FIXTURE") is not { Length: > 0 } file || !File.Exists(file)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var arr = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement : doc.RootElement.GetProperty("result");
        return [.. arr.EnumerateArray().Select(Listing.Parse).OfType<Listing>()];
    }

    /// <summary>Sets the page as the script says, presses Search, sorts, and writes what it shows.</summary>
    public async Task CheckAsync(string script)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var set = script.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        string Get(string k) => set.GetValueOrDefault(k, "");
        _checkHeld = Get("held") == "1";
        void Pick(Panel pills, string tag) { if (pills.Children.OfType<RadioButton>().FirstOrDefault(r => (r.Tag as string ?? "") == tag) is { } r) r.IsChecked = true; }
        // round 99: "sellers=onlineleague" (in person), "total=5" (all pools' hits), "room=1" (room for another modifier)
        if (set.ContainsKey("sellers")) Pick(Sellers, Get("sellers"));
        if (Get("view") == "tablets")
        {
            PickTablets.IsChecked = true;
            if (KindPanel.Children.OfType<RadioButton>().FirstOrDefault(r => (string)r.Tag == Get("kind")) is { } kind) kind.IsChecked = true;
            if (set.ContainsKey("rarity")) Pick(TabRarity, Get("rarity"));
            if (set.ContainsKey("full")) FullUses.IsChecked = Get("full") == "1";
            if (set.ContainsKey("match")) Pick(TabMatch, Get("match") == "any" ? "any" : ""); // round 125: "match=any" - the Or
            if (Get("uncommon") == "1") { _uncommonOpen = true; BuildLines(); }
            FrameworkElement? shown = null;
            foreach (var part in Get("lines").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = part.Split(':');
                if (!_lines.TryGetValue(bits[0], out var line)) { Log.Warn($"BUY PAGE CHECK: {bits[0]} is not a line of a {_kind} tablet"); continue; }
                line.Tick.IsChecked = true;
                if (bits.Length > 1 && line.Min is { } min) min.Text = bits[1];
                shown = line.Tick;
            }
            if (shown is not null) { await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); shown.BringIntoView(); } // the picture shows the ticked line
            // round 99: "scroll=uncommon" - the picture shows the uncommon lines' heading (his "white on white" picture was of it)
            if (Get("scroll") == "uncommon" && LinesPanel.Children.OfType<ToggleButton>().FirstOrDefault() is { } head)
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                head.BringIntoView(new Rect(0, 0, head.ActualWidth, head.ActualHeight + 260));
            }
        }
        else
        {
            PickWaystones.IsChecked = true;
            if (int.TryParse(Get("tier"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tier)) { _tier = tier; TierText.Text = Get("tier"); }
            var hits = Get("hits").Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < hits.Length && i < _hits.Length; i++) _hits[i] = int.Parse(hits[i], CultureInfo.InvariantCulture);
            var totals = Get("totals").Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < totals.Length && i < _totals.Length; i++) _totals[i].Text = totals[i] == "0" ? "" : totals[i];
            if (set.ContainsKey("rarity")) Pick(WayRarity, Get("rarity"));
            if (set.ContainsKey("corrupted")) Pick(WayCorrupted, Get("corrupted"));
            if (int.TryParse(Get("total"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var total)) _totalHits = total;
            if (Get("room") == "1") RoomBox.IsChecked = true;
            ShowPips();
            ShowSummary();
        }
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Search_Click(this, new RoutedEventArgs());
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var grid = Tablets ? TabletGrid : WaystoneGrid;
        if (Get("sort") is { Length: > 0 } header && grid.Columns.FirstOrDefault(c => string.Equals(c.Header as string, header, StringComparison.OrdinalIgnoreCase)) is { } column)
        {
            grid.Items.SortDescriptions.Clear();
            grid.Items.SortDescriptions.Add(new SortDescription(column.SortMemberPath, ListSortDirection.Descending));
            column.SortDirection = ListSortDirection.Descending;
        }
        await Task.Delay(1500); // the listings' pictures come in as they are made
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var pictures = grid.Items.OfType<BuyRow>().Count(r => r.Art is not null);
        var rows = grid.Items.Cast<object>().Take(12).Select(r => r switch
        {
            WaystoneRow w => $"{w.Asked} [{w.Pool0.Hits},{w.Pool1.Hits},{w.Pool2.Hits},{w.Pool3.Hits}] {w.Pool0.Total}/{w.Pool1.Total}/{w.Pool2.Total}/{w.Pool3.Total}",
            TabletRow t => $"{t.Asked} {t.Sub} lit {t.LitCount}/{t.Lines.Count}",
            _ => "?",
        });
        var split = _result is { } res && !Tablets ? $" Site counted: {Names(res.SiteCounted)}; here: {Names(res.HereCounted)}." : "";
        var first = grid.Items.OfType<BuyRow>().FirstOrDefault();
        Log.Info($"BUY PAGE CHECK: {(Tablets ? $"{_kind} tablets" : "Waystones")}, asked: {AskSummary.Text} {ResultCount.Text}.{split} Pictures: page {_artFound} of {_artAsked}, "
                 + $"listings {pictures} of {grid.Items.Count}; buy button {(first is null ? "none" : $"'{first.ActWords}', on {first.CanAct}")}. Note: {ResultNote.Text} Rows: {string.Join(" | ", rows)}");
        // round 103: the regex a Travel to hideout would copy (never copied in a check run) and the live search's name and what its tooltip says
        Log.Info($"BUY PAGE CHECK REGEX: {TravelRegex ?? "none"} ({TravelRegex?.Length ?? 0} characters). Live search name: \"{_resultName}\"; "
                 + $"button on {LiveButton.IsEnabled} (off in a check run); its tooltip: {LiveButton.ToolTip}");
    }
}
