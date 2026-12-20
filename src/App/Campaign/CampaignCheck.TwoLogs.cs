using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Campaign;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// Claude's check of campaign mode as his game runs it (12-06, his words 01:28 UTC: "the swapping through the zones isn't occurring when I have it in
/// campaign mode"): PoE2PriceTool.App.exe --campaign-check --two-logs &lt;out folder&gt;.
///   1. The panel's measure of the game against a window never shown (the cause found 12-06: his panel's window never showed over his game).
///   2. A stand-in game folder (Bundles2\_.index.bin, logs\Client.txt, logs\LatestClient.txt) read as his game's is (GameLog.ForGame): an earlier session
///      in both files, then the game's start - Client.txt appended to, LatestClient.txt made anew - and his own zone, scene and level lines (a made-up
///      character name) written to both files, line by line, in the same second, with LatestClient.txt's time 0.5 ms later on every other line (as
///      measured on his game), the "(null)" then name pairs and the "(unknown)" lines; then Client.txt going quiet while LatestClient.txt goes on.
/// A stand-in guide (act 1 zone names only, no web page) and a stand-in rectangle for the game (no panel over his game, no key hook). Every step in
/// check.txt; the DETAIL lines campaign mode wrote to log.txt (the data folder's) are copied into it.
/// </summary>
static partial class CampaignCheck
{
    const string Who = "Testchar"; // a made-up character

    static async Task<bool> TwoLogsCheckAsync(Dispatcher ui, string outDir, StringBuilder report)
    {
        var ok = true;
        void Line(bool pass, string text)
        {
            ok &= pass;
            report.AppendLine($"{(pass ? "OK  " : "FAIL")} {text}");
        }
        var started = DateTime.Now;
        report.AppendLine($"campaign two-logs check {started:yyyy-MM-dd HH:mm:ss}, data {Paths.DataDir}");

        // ---- 1. the panel's measure of the game, on a window never shown ----
        var probe = new CampaignPanel();
        var game = new Rect(0, 0, 1920, 1080);
        var sourceBefore = PresentationSource.FromVisual(probe) != null;
        var oldWay = GameWindow.ToDips(game, probe);
        // Since the fork's tv patch (12-07) GameWindow.ToDips itself converts a window with no PresentationSource yet by its monitor's DPI
        // (CLAUDE-CHOICE(todips-monitor-dpi)), so the null that hid this panel - and the Alt overlay's - is gone at its root; the check now expects a rectangle.
        Line(!sourceBefore && oldWay is { Width: > 0, Height: > 0 },
            $"a panel never shown (its handle made, as the panel's constructor does): PresentationSource {(sourceBefore ? "present" : "none")}, " +
            $"GameWindow.ToDips -> {(oldWay?.ToString() ?? "null")} - before the fix this was null, which Track took for \"the game is not in front\" " +
            "(expected none and a rectangle by the monitor's DPI - the cause, fixed in ToDips)");
        var newWay = probe.GameToDips(game);
        Line(newWay is { Width: > 0 } && probe.Left <= -30000 && probe.Top <= -30000,
            $"the panel's GameToDips (shown first where it waits): {newWay?.ToString() ?? "null"}, the window at {probe.Left:0},{probe.Top:0} " +
            "(expected a rectangle, the window still off every screen)");
        probe.Close();

        // ---- 2. the game's two logs ----
        var folder = Path.Combine(outDir, "game");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(Path.Combine(folder, "Bundles2"));
        Directory.CreateDirectory(Path.Combine(folder, "logs"));
        File.WriteAllBytes(Path.Combine(folder, "Bundles2", "_.index.bin"), []);
        var client = Path.Combine(folder, "logs", "Client.txt");
        var latest = Path.Combine(folder, "logs", "LatestClient.txt");

        // An earlier session in both (the game closed): Clearfell, a level-up, then the town - his log's own lines, earlier in the day.
        var earlier = DateTime.Now.AddHours(-1);
        var before = new StringBuilder();
        before.Append(Stamp(earlier.AddMinutes(-30))).Append(" ***** LOG FILE OPENING *****\r\n");
        for (var i = 0; i < 2000; i++) before.Append(GameLine(earlier.AddMinutes(-29), "[DEBUG Client 4242] an older line the reader passes over")); // older lines
        foreach (var m in new[]
                 {
                     "[DEBUG Client 4242] Generating level 2 area \"G1_2\" with seed 2614316607", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                     "[INFO Client 4242] [SCENE] Set Source [Clearfell]", $"[INFO Client 4242] : {Who} (Mercenary) is now level 3",
                     "[DEBUG Client 4242] Generating level 15 area \"G1_town\" with seed 1", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                     "[INFO Client 4242] [SCENE] Set Source [Clearfell Encampment]",
                 })
            before.Append(GameLine(earlier, m));
        File.WriteAllText(client, before.ToString());
        File.WriteAllText(latest, before.ToString());
        File.SetLastWriteTimeUtc(client, earlier.ToUniversalTime());
        File.SetLastWriteTimeUtc(latest, earlier.ToUniversalTime());

        var mode = CampaignMode.ForGameFolderCheck(ui, folder, new Rect(-21920, 0, 1920, 1080), StandInGuide());
        mode.Start();
        var panel = mode.Panel!;
        var recovered = await WaitFor(() => panel.View.Name == "Clearfell Encampment" && panel.View.YouLevel == 3, 10);
        Line(recovered && mode.Reader?.FilePath is { } f0 && Path.GetFileName(f0) == "Client.txt",
            $"switched on with the game closed: the reader opened {Path.GetFileName(mode.Reader?.FilePath ?? "-")} (both files written at the same time: " +
            $"Client.txt), the panel shows \"{panel.View.Name}\", you {panel.View.YouLevel} (expected Clearfell Encampment, 3)");

        // The game starts: Client.txt appended to, LatestClient.txt made anew; both held open as the game holds them, each line written to both.
        var lines = 0;
        var oldRulePicks = new List<string>();
        using (var c = new FileStream(client, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        using (var l = new FileStream(latest, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            void Write(params string[] messages)
            {
                foreach (var m in messages)
                {
                    var bytes = Encoding.UTF8.GetBytes(m.StartsWith("*****", StringComparison.Ordinal) ? $"{Stamp(DateTime.Now)} {m}\r\n" : GameLine(DateTime.Now, m));
                    c.Write(bytes);
                    c.Flush();
                    l.Write(bytes);
                    l.Flush();
                    // The same moment in both; LatestClient.txt 0.5 ms later on every other line (his game, 12-06: 5 of 153 looks).
                    var now = DateTime.UtcNow;
                    File.SetLastWriteTimeUtc(c.SafeFileHandle, now);
                    File.SetLastWriteTimeUtc(l.SafeFileHandle, lines++ % 2 == 0 ? now.AddTicks(5000) : now);
                    var pick = Path.GetFileName(GameLog.LogFileIn(folder) ?? "-");
                    if (oldRulePicks.Count == 0 || oldRulePicks[^1] != pick) oldRulePicks.Add(pick);
                }
            }

            async Task Zone(string expectName, int? expectYou, string? expectHead, params string[] messages)
            {
                Write(messages);
                var seen = await WaitFor(() => panel.View.Name == expectName && (expectYou is null || panel.View.YouLevel == expectYou)
                                               && (expectHead is null || panel.View.Head == expectHead), 8);
                Line(seen, $"{expectName}: the panel shows \"{panel.View.Name}\", \"{panel.View.Head}\", monster level {panel.View.MonsterLevel}, you " +
                           $"{panel.View.YouLevel}{(panel.View.Zone is { } z ? $", the guide's act {z.Act} zone {z.Number}" : ", not in the guide")}" +
                           $"{(expectHead is null ? "" : $" (expected \"{expectHead}\")")}; reading {Path.GetFileName(mode.Reader?.FilePath ?? "-")}");
            }

            Write("***** LOG FILE OPENING *****", "[INFO Client 4242] [SCENE] Set Source [(unknown)]");
            await Task.Delay(1500);
            Line(panel.View.Name == "Clearfell Encampment",
                $"the game's start, \"[SCENE] Set Source [(unknown)]\" with no zone: the panel shows \"{panel.View.Name}\" (expected Clearfell Encampment, " +
                "not \"(unknown)\")");

            await Zone("The Riverbank", 2, "Act 1",
                "[INFO Client 4242] [SCENE] Set Source [(null)]", "[DEBUG Client 4242] Generating level 1 area \"G1_1\" with seed 170213665",
                "[INFO Client 4242] [SCENE] Set Source [The Riverbank]", $"[INFO Client 4242] : {Who} (Mercenary) is now level 2");
            await Zone("Clearfell Encampment", 2, "Act 1",
                "[DEBUG Client 4242] Generating level 15 area \"G1_town\" with seed 1", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                "[INFO Client 4242] [SCENE] Set Source [Clearfell Encampment]");
            await Zone("Hunting Grounds", null, "Act 1 · zone 9 of 14",
                "[DEBUG Client 4242] Generating level 10 area \"G1_11\" with seed 1649326580", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                "[INFO Client 4242] [SCENE] Set Source [Hunting Grounds]");
            await Zone("Ogham Farmlands", null, "Act 1 · zone 11 of 14",
                "[DEBUG Client 4242] Generating level 12 area \"G1_13_1\" with seed 548039925", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                "[INFO Client 4242] [SCENE] Set Source [Ogham Farmlands]");
            await Zone("Freythorn", 11, "Act 1 · zone 10 of 14",
                "[DEBUG Client 4242] Generating level 11 area \"G1_12\" with seed 310027278", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                "[INFO Client 4242] [SCENE] Set Source [Freythorn]", $"[INFO Client 4242] : {Who} (Mercenary) is now level 11");

            // Back to character select: "(null)" then "(unknown)", no zone.
            Write("[INFO Client 4242] [SCENE] Set Source [(null)]", "[INFO Client 4242] [SCENE] Set Source [(unknown)]");
            var last = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(c.SafeFileHandle, last);
            File.SetLastWriteTimeUtc(l.SafeFileHandle, last.AddTicks(5000));
            // Two of the reader's 2 s looks, LatestClient.txt 0.5 ms newer the whole time.
            await Task.Delay(4500);
            var newest = Path.GetFileName(GameLog.LogFileIn(folder) ?? "-");
            Line(panel.View.Name == "Freythorn" && mode.Reader?.Switches == 0 && Path.GetFileName(mode.Reader?.FilePath ?? "") == "Client.txt",
                $"{lines} lines written to both files; \"the newer file\" (the old rule, LogFileIn) answered {string.Join(" -> ", oldRulePicks)} " +
                $"({oldRulePicks.Count - 1} changes; now {newest}); the reader stayed on {Path.GetFileName(mode.Reader?.FilePath ?? "-")}, " +
                $"{mode.Reader?.Switches} switches; back at character select the panel shows \"{panel.View.Name}\" (expected Freythorn, 0 switches)");

            // Client.txt goes quiet (last written 30 s ago) while LatestClient.txt goes on: the reader moves to LatestClient.txt.
            File.SetLastWriteTimeUtc(c.SafeFileHandle, DateTime.UtcNow.AddSeconds(-30));
            foreach (var m in new[]
                     {
                         "[DEBUG Client 4242] Generating level 14 area \"G1_14\" with seed 1260026857", "[INFO Client 4242] [SCENE] Set Source [(null)]",
                         "[INFO Client 4242] [SCENE] Set Source [The Manor Ramparts]",
                     })
            {
                l.Write(Encoding.UTF8.GetBytes(GameLine(DateTime.Now, m)));
                l.Flush();
                File.SetLastWriteTimeUtc(l.SafeFileHandle, DateTime.UtcNow);
            }
            var moved = await WaitFor(() => panel.View.Name == "The Manor Ramparts" && mode.Reader?.Switches == 1, 8);
            Line(moved && Path.GetFileName(mode.Reader?.FilePath ?? "") == "LatestClient.txt",
                $"Client.txt quiet for 30 s, The Manor Ramparts written to LatestClient.txt only: the reader on {Path.GetFileName(mode.Reader?.FilePath ?? "-")}, " +
                $"{mode.Reader?.Switches} switch; the panel shows \"{panel.View.Name}\", \"{panel.View.Head}\" (expected LatestClient.txt, 1, The Manor Ramparts)");
        }

        mode.Stop();
        Line(!mode.Running, "campaign mode switched off");

        // What campaign mode wrote to log.txt during the check (his own log will hold the same lines next time).
        var written = ReadLogSince(started).Where(s => s.Contains("Campaign mode:", StringComparison.Ordinal)).ToList();
        var zoneLines = written.Count(s => s.Contains("Campaign mode: zone ", StringComparison.Ordinal));
        Line(zoneLines >= 7 && written.Any(s => s.Contains("switched from Client.txt to LatestClient.txt", StringComparison.Ordinal))
             && written.Any(s => s.Contains("Campaign mode: reading the game's log", StringComparison.Ordinal))
             && !written.Any(s => s.Contains("(unknown)", StringComparison.Ordinal)),
            $"log.txt: {zoneLines} zone lines, the reader's first file and its one switch, no \"(unknown)\" (expected at least 7 zone lines):");
        foreach (var s in written) report.AppendLine("       " + s);
        return ok;
    }

    static string Stamp(DateTime t) => t.ToString("yyyy/MM/dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    static long _tick = 215000000;

    /// <summary>A line as the game writes it: its time, a tick count, an id, then the level and message.</summary>
    static string GameLine(DateTime t, string message) => $"{Stamp(t)} {_tick++} 7fbd1225 {message}\r\n";

    /// <summary>A stand-in for the guide's act 1 (names only; its own numbering, not the web page's): no web page is read.</summary>
    static Guide StandInGuide()
    {
        var names = new[]
        {
            "Clearfell", "Mud Burrow", "The Grelwood", "The Red Vale", "The Grim Tangle", "Cemetery of the Eternals", "Mausoleum of the Praetor",
            "Tomb of the Consort", "Hunting Grounds", "Freythorn", "Ogham Farmlands", "Ogham Village", "The Manor Ramparts", "Ogham Manor",
        };
        var zones = names.Select((n, i) => new GuideZone(1, i + 1, n, [], null, [], [new GuideSection("Points of Interest", ["(a stand-in guide)"])]))
            .ToList();
        return new Guide([new GuideAct(1, "about:blank", "Stand-in act 1", "the check", "2026-12-06T00:00:00Z", zones)], new Dictionary<int, string>());
    }

    /// <summary>log.txt's lines written since the check started (the data folder's, POE2PT_DATA).</summary>
    static List<string> ReadLogSince(DateTime since)
    {
        var path = Paths.Data("log.txt");
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var found = new List<string>();
        var from = since.AddSeconds(-1).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        while (reader.ReadLine() is { } line)
            if (line.Length >= 19 && string.CompareOrdinal(line, 0, from, 0, 19) >= 0) found.Add(line);
        return found;
    }
}
