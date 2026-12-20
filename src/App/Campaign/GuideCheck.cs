using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// Claude's check of the guide's reading (a test run only): PoE2PriceTool.App.exe --guide-check &lt;rounds&gt; &lt;out folder&gt;. It reads the guide's
/// four pages with <see cref="GuideLoader.LoadAsync"/> - the player's own reader, each round a new hidden browser as each start of the app makes one -
/// with <see cref="GuideLoader.Trace"/> on, and writes guide-check.txt: every page's navigation events, the guide script's answers, and at a timeout the
/// network requests still open. No main window, no one-copy check, no clipboard, no trade site (the reader answers every pathofexile.com request itself
/// and navigates only to mobalytics.gg). Run it with POE2PT_CONFIG / POE2PT_DATA pointing at copies (the browser profile and log.txt go to the data
/// folder) and without the check runs' WebView2 proxy, so the pages can load. Exit code 0 when every page of every round was read.
/// Found by it (12-07): see ITEMS.md T26.
/// </summary>
static class GuideCheck
{
    /// <summary>App.OnStartup's arguments: with --guide-check the check starts and true comes back (the app then starts nothing else).</summary>
    internal static bool StartIfAsked(string[] args)
    {
        // --guide-check-missing <out folder>: campaign mode's reading of the acts still missing (CampaignMode.ReadMissingLater), run with the pages
        // unreachable (the check runs' WebView2 proxy): the first reading fails, then exactly three later readings a minute apart, and no fourth.
        var missingAt = Array.IndexOf(args, "--guide-check-missing");
        if (missingAt >= 0)
        {
            if (missingAt + 1 >= args.Length)
            {
                Console.Error.WriteLine("usage: PoE2PriceTool.App.exe --guide-check-missing <out folder>");
                Environment.Exit(2);
            }
            var dir = args[missingAt + 1];
            var missing = new Thread(() => Environment.Exit(RunMissing(dir))) { Name = "Guide check (missing acts)" };
            missing.SetApartmentState(ApartmentState.STA);
            missing.Start();
            return true;
        }
        var at = Array.IndexOf(args, "--guide-check");
        if (at < 0) return false;
        var rounds = 0;
        if (at + 2 >= args.Length || !int.TryParse(args[at + 1], out rounds) || rounds < 1)
        {
            Console.Error.WriteLine("usage: PoE2PriceTool.App.exe --guide-check <rounds> <out folder>");
            Environment.Exit(2);
        }
        var outDir = args[at + 2];
        var thread = new Thread(() => Environment.Exit(Run(rounds, outDir))) { Name = "Guide check" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return true;
    }

    static int Run(int rounds, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        var gate = new object();
        var clock = Stopwatch.StartNew();
        void Line(string text)
        {
            lock (gate) report.AppendLine($"{clock.Elapsed.TotalSeconds,7:0.0} s  {text}");
        }
        var result = 1;
        try
        {
            var ui = Dispatcher.CurrentDispatcher;
            ui.BeginInvoke(async () =>
            {
                try
                {
                    GuideLoader.Trace = Line;
                    var missed = 0;
                    for (var round = 1; round <= rounds; round++)
                    {
                        Line($"ROUND {round} of {rounds} - a new hidden browser");
                        var started = clock.Elapsed;
                        var guide = await GuideLoader.LoadAsync();
                        missed += guide.Failures.Count;
                        Line($"ROUND {round}: {guide.Acts.Count} of {GuideLoader.Pages.Count} acts in {(clock.Elapsed - started).TotalSeconds:0.0} s" +
                             (guide.Failures.Count > 0
                                 ? " - not read: " + string.Join("; ", guide.Failures.OrderBy(f => f.Key).Select(f => $"act {f.Key} ({f.Value})"))
                                 : ""));
                    }
                    Line(missed == 0 ? $"PASS every page read in all {rounds} rounds" : $"FAIL {missed} page(s) not read in {rounds} rounds");
                    result = missed == 0 ? 0 : 1;
                }
                catch (Exception ex) { Line("FAIL the check stopped: " + ex); }
                finally
                {
                    GuideLoader.Trace = null;
                    ui.InvokeShutdown();
                }
            });
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            Line("FAIL the check did not start: " + ex);
        }
        string text;
        lock (gate) text = report.ToString();
        File.WriteAllText(Path.Combine(outDir, "guide-check.txt"), text);
        Console.WriteLine(text);
        return result;
    }

    /// <summary>The missing acts' later readings: GuideTask once (it fails with the pages unreachable), then the later readings counted as campaign mode
    /// raises them (GuideRead, counted after the first reading's own), 75 s more watched after the third. PASS: three, each 55-90 s after the one before, every act still missing, no fourth.</summary>
    static int RunMissing(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        var clock = Stopwatch.StartNew();
        void Line(string text) => report.AppendLine($"{clock.Elapsed.TotalSeconds,7:0.0} s  {text}");
        var result = 1;
        try
        {
            var ui = Dispatcher.CurrentDispatcher;
            ui.BeginInvoke(async () =>
            {
                var times = new List<double>();
                var last = (Guide?)null;
                void Again(Guide g)
                {
                    times.Add(clock.Elapsed.TotalSeconds);
                    last = g;
                    Line($"a later reading ended ({times.Count}): {g.Acts.Count} of {GuideLoader.Pages.Count} acts, still missing {g.Failures.Count}");
                }
                CampaignMode.GuideReadingChanged += () => Line($"reading: {CampaignMode.GuideReading ?? "(ended)"}" +
                                                                (CampaignMode.MissingReadWaiting ? " - a later reading waits" : ""));
                try
                {
                    var first = await CampaignMode.GuideTask();
                    Line($"the first reading ended: {first.Acts.Count} of {GuideLoader.Pages.Count} acts; a later reading waits: {CampaignMode.MissingReadWaiting}");
                    // Counted from here: GuideRead is raised by every reading that ends, the first one too.
                    CampaignMode.GuideRead += Again;
                    var until = clock.Elapsed + TimeSpan.FromSeconds(330);
                    while (times.Count < 3 && clock.Elapsed < until) await Task.Delay(1000);
                    Line($"three later readings seen: {times.Count == 3}; watching 75 s more for a fourth");
                    await Task.Delay(TimeSpan.FromSeconds(75));
                    var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToList();
                    var firstGap = times.Count > 0 ? times[0] : 0;
                    Line($"later readings: {times.Count}; their times: {string.Join(", ", times.Select(t => $"{t:0.0} s"))}; a later reading still waits: {CampaignMode.MissingReadWaiting}");
                    var ok = times.Count == 3 && gaps.All(g => g is >= 55 and <= 90) && last is { Acts.Count: 0 } && !CampaignMode.MissingReadWaiting
                             && first.Acts.Count == 0;
                    Line(ok ? "PASS three later readings a minute apart, then none" : "FAIL the later readings are not as expected");
                    result = ok ? 0 : 1;
                }
                catch (Exception ex) { Line("FAIL the check stopped: " + ex); }
                finally { ui.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            Line("FAIL the check did not start: " + ex);
        }
        File.WriteAllText(Path.Combine(outDir, "guide-check-missing.txt"), report.ToString());
        Console.WriteLine(report.ToString());
        return result;
    }
}
