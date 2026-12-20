using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// Claude's check of campaign mode (a test run only): PoE2PriceTool.App.exe --campaign-check &lt;sample log&gt; &lt;out folder&gt;. It never opens the app's
/// window, never reads the clipboard and never contacts the trade site: it reads the guide's four pages (mobalytics.gg only), follows a copy of the sample
/// log in the out folder, writes The Riverbank, Clearfell and The Grelwood into it as the game would, and saves pictures of the panel (open, its second
/// layout, All notes, folded) drawn over a stand-in of the game, as design 13's pictures are, with a check.txt of every step. Run it with POE2PT_CONFIG /
/// POE2PT_DATA pointing at copies (the guide's browser profile and log.txt go to the data folder).
/// CLAUDE-CHOICE(check-entry-in-app-start): the check's switch is read by App.OnStartup's argument handling (it was a module initializer) | IMPLIES:
/// the check starts before the one-copy check and before any main window, engine or trade site; it runs on a window thread of its own, the app's
/// thread stays idle (no window), and the process exits when the check ends.
/// </summary>
static partial class CampaignCheck
{
    /// <summary>App.OnStartup's arguments: with --campaign-check the check starts and true comes back (the app then starts nothing else).</summary>
    internal static bool StartIfAsked(string[] args)
    {
        var at = Array.IndexOf(args, "--campaign-check");
        if (at < 0) return false;
        if (at + 2 >= args.Length)
        {
            Console.Error.WriteLine("usage: PoE2PriceTool.App.exe --campaign-check <sample log> <out folder> | --campaign-check --two-logs <out folder>");
            Environment.Exit(2);
        }
        // --two-logs: the game's two logs in a stand-in game folder, written as the game writes them, and the panel's measure of a never-shown window
        // (CampaignCheck.TwoLogs.cs) - no web page is read (a stand-in guide), so it runs with the check runs' proxy.
        var twoLogs = args[at + 1] == "--two-logs";
        var thread = new Thread(() => Environment.Exit(twoLogs ? Run(null, args[at + 2]) : Run(args[at + 1], args[at + 2]))) { Name = "Campaign check" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return true;
    }

    static int Run(string? sampleLog, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        var result = 1;
        try
        {
            var ui = Dispatcher.CurrentDispatcher;
            ui.BeginInvoke(async () =>
            {
                try { result = await (sampleLog is null ? TwoLogsCheckAsync(ui, outDir, report) : CheckAsync(ui, sampleLog, outDir, report)) ? 0 : 1; }
                catch (Exception ex) { report.AppendLine("FAIL the check stopped: " + ex); }
                finally { ui.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            report.AppendLine("FAIL the check did not start: " + ex);
        }
        File.WriteAllText(Path.Combine(outDir, "check.txt"), report.ToString());
        Console.WriteLine(report.ToString());
        return result;
    }

    static async Task<bool> CheckAsync(Dispatcher ui, string sampleLog, string outDir, StringBuilder report)
    {
        var ok = true;
        void Line(bool pass, string text)
        {
            ok &= pass;
            report.AppendLine($"{(pass ? "OK  " : "FAIL")} {text}");
        }
        report.AppendLine($"campaign check {DateTime.Now:yyyy-MM-dd HH:mm:ss}, sample log {sampleLog}, data {Paths.DataDir}");

        // The shared pieces, as far as they can be seen without the game.
        Line(true, $"GameWindow.Find: {(GameWindow.Find() == IntPtr.Zero ? "Path of Exile 2 is not running" : "the game's window found")}; game in front: {GameWindow.GameInFront()}");
        Line(true, $"GameDisplay.ExclusiveFullscreen: {GameDisplay.ExclusiveFullscreen()?.ToString() ?? "no setting found"} ({GameDisplay.ConfigFile})");
        // GameKeyboard's one shared hook, counted by its users - the count checked on stand-ins (no hook is put over his desktop by a check).
        int starts = 0, stops = 0;
        var use = new SharedUse(() => starts++, () => stops++);
        use.Acquire(); // campaign mode on
        use.Acquire(); // the Alt overlay on
        var bothOn = (starts, stops, use.Users);
        use.Release(); // campaign mode off
        var oneOn = (starts, stops, use.Users);
        use.Release(); // the Alt overlay off
        use.Release(); // one Release too many: nothing
        Line(bothOn == (1, 0, 2) && oneOn == (1, 0, 1) && (starts, stops, use.Users) == (1, 1, 0),
            $"GameKeyboard's one shared hook: two users -> started {bothOn.Item1}x, {bothOn.Item3} users; one off -> stopped {oneOn.Item2}x; both off -> " +
            $"started {starts}x, stopped {stops}x, {use.Users} users (expected 1/0/2, 1/0/1, 1/1/0); the real hook is not put in by the check");
        var failing = new SharedUse(() => throw new System.ComponentModel.Win32Exception(5, "refused"), () => { });
        try { failing.Acquire(); } catch (System.ComponentModel.Win32Exception) { }
        Line(failing.Users == 0, $"a hook Windows refuses is not counted: {failing.Users} users (expected 0)");

        // N2: the game run as administrator, looked at without keys (GameElevationWatch's decision, fed numbers): asked once per game process, said once,
        // shown while that game is the one found.
        var notice = new ElevationNotice();
        var asked = 0;
        bool? Elevated(bool? v) { asked++; return v; }
        var n1 = notice.See(10, () => Elevated(true), false);
        var n2 = notice.See(10, () => Elevated(true), false);
        var showing1 = notice.Showing;
        var n3 = notice.See(0, () => Elevated(null), false);
        var n4 = notice.See(10, () => Elevated(true), false);
        var n5 = notice.See(11, () => Elevated(false), false);
        var n6 = notice.See(12, () => Elevated(true), true);
        Line(n1 == (true, true) && n2 == (false, false) && showing1 && n3 == (false, true) && n4 == (false, true) && n5 == (false, true) && n6 == (false, false)
             && asked == 3,
            $"the elevated game (N2), no keys needed: game 10 elevated -> said, shown {n1}; looked at again {n2} (asked once); game gone {n3}; game 10 back -> " +
            $"shown, not said again {n4}; game 11 not elevated {n5}; this app elevated too {n6}; {asked} elevation reads (expected 3: none for no game, none when this app is elevated)");

        // The log: a copy of the sample, followed as the game's would be.
        var log = Path.Combine(outDir, "Client.txt");
        File.Copy(sampleLog, log, overwrite: true);
        var mode = CampaignMode.ForCheck(ui, log, new Rect(-21920, 0, 1920, 1080));
        mode.Start();
        // Switched off and on again at once, while the guide's first reading is still under way (T2-3): the stopped reading is not handed out again.
        var stopped = CampaignMode.GuideTask();
        mode.Stop();
        mode.Start();
        var panel = mode.Panel!;

        var guideTask = CampaignMode.GuideTask();
        Line(guideTask != stopped && !stopped.IsCompletedSuccessfully,
            "switched off and on at once: a fresh reading of the guide, not the stopped one (which is ending)");
        var finished = await Task.WhenAny(guideTask, Task.Delay(TimeSpan.FromMinutes(4)));
        if (finished != guideTask) Line(false, "the guide was not read within 4 minutes");
        else
        {
            var guide = await guideTask;
            Line(guide.Acts.Count == 4 && guide.Failures.Count == 0,
                $"the guide: {guide.Acts.Count} acts read, {guide.Zones.Count} zones, {guide.Zones.Sum(z => z.Pictures.Count)} pictures" +
                (guide.Failures.Count > 0 ? "; NOT READ: " + string.Join("; ", guide.Failures.Select(f => $"act {f.Key}: {f.Value}")) : ""));
            // What the pages held (names and section titles only - the guide's text stays in memory, CLAUDE-CHOICE(guide-in-memory)).
            var shape = new StringBuilder();
            foreach (var act in guide.Acts)
            {
                shape.AppendLine($"Act {act.Act}: \"{act.Title}\" by {act.Author}, updated {act.UpdatedAt}, {act.Zones.Count} zones ({act.Url})");
                foreach (var z in act.Zones)
                    shape.AppendLine($"  {z.Number,2}. {z.Name}{(z.Aliases.Count > 0 ? $" (also {string.Join(", ", z.Aliases)})" : "")}: " +
                                     $"{z.Pictures.Count(p => p.Kind == GuidePicture.Layout)} layout, {z.Pictures.Count(p => p.Kind == GuidePicture.Clue)} clue pictures; " +
                                     $"confidence {z.Confidence ?? "-"}; sections: {string.Join(" | ", z.Sections.Select(s => $"{s.Title} ({s.Lines.Count})"))}");
            }
            File.WriteAllText(Path.Combine(outDir, "guide_shape.txt"), shape.ToString());
            Line(true, "the guide's shape (zones, pictures, section titles): guide_shape.txt");
        }
        await WaitFor(() => mode.LoadedGuide != null, 10);
        Line(mode.LoadedGuide is { Failures.Count: 0, Acts.Count: 4 },
            $"campaign mode, switched on again, holds the fresh reading: {mode.LoadedGuide?.Acts.Count ?? 0} acts, {mode.LoadedGuide?.Failures.Count ?? -1} failures " +
            "(the panel never says \"could not be read\" for the stopped one)");

        // The Riverbank: not one of the guide's zones (its act 1 starts at Clearfell) - the log's zone and levels, "no notes", then it folds by itself.
        Append(log, "Generating level 1 area \"G1_1\" with seed 1608264788", "[SCENE] Set Source [The Riverbank]", ": sudo_zap (Sorceress) is now level 2");
        var riverbank = await WaitFor(() => panel.View.Name == "The Riverbank" && panel.View.YouLevel == 2 && panel.IsOpen, 10);
        Line(riverbank, $"The Riverbank: entered in the log, the panel opened by itself - \"{panel.View.Head}\", monster level {panel.View.MonsterLevel}, " +
                        $"you {panel.View.YouLevel}, notes: \"{panel.View.Message}\"");
        Save(panel, outDir, "1_riverbank_open.png", "The Riverbank", 1, report);
        var opened = DateTime.UtcNow;
        var folded = await WaitFor(() => !panel.IsOpen, 12);
        Line(folded, $"The Riverbank: folded by itself after {(DateTime.UtcNow - opened).TotalSeconds:0.0} s (open-on-enter: {CampaignPanel.OpenOnEnter.TotalSeconds:0} s)");
        Save(panel, outDir, "2_riverbank_folded.png", "The Riverbank", 1, report);

        // Clearfell: the guide's act 1 zone 1 - two layout pictures, its Points of Interest and Suggested Route, its next zone.
        Append(log, "Generating level 2 area \"G1_2\" with seed 99887766", "[SCENE] Set Source [Clearfell]", ": sudo_zap (Sorceress) is now level 3");
        var clearfell = await WaitFor(() => panel.View.Name == "Clearfell" && panel.View.YouLevel == 3 && panel.IsOpen, 10);
        panel.KeepOpen(); // as a click on the panel does, so the pictures below are taken open
        Line(clearfell && panel.View.Zone != null, $"Clearfell: \"{panel.View.Head}\", monster level {panel.View.MonsterLevel}, you {panel.View.YouLevel}, " +
                        $"band {CampaignPanel.Band(panel.View.MonsterLevel, panel.View.YouLevel)?.Text ?? "-"}, {panel.View.Zone?.Pictures.Count ?? 0} pictures, " +
                        $"sections {string.Join(" | ", panel.View.Zone?.Sections.Select(s => s.Title) ?? Enumerable.Empty<string>())}; main notes " +
                        $"{string.Join(" | ", panel.View.Zone is { } cz ? CampaignPanel.MainSections(cz).Select(s => s.Title) : Enumerable.Empty<string>())}; \"{panel.View.Next}\"");
        await WaitFor(() => panel.PictureShown || panel.PictureFailed, 30);
        Line(panel.PictureShown, $"Clearfell's first layout picture: {panel.PictureState}");
        Save(panel, outDir, "3_clearfell_open.png", "Clearfell", 2, report);
        panel.StepPicture(1);
        await WaitFor(() => panel.PictureShown || panel.PictureFailed, 30);
        Line(panel.PictureShown, $"Clearfell's second picture (the right arrow): {panel.PictureState}");
        Save(panel, outDir, "4_clearfell_layout_2.png", "Clearfell", 2, report);
        panel.ShowAllNotes(true);
        Save(panel, outDir, "5_clearfell_all_notes.png", "Clearfell", 2, report);
        panel.ToggleOpen(); // F3
        Line(!panel.IsOpen, "Clearfell: F3 (the panel's toggle) folded it");
        Save(panel, outDir, "6_clearfell_folded.png", "Clearfell", 2, report);

        // The Grelwood: entered at level 3 against monster level 5 - 2 under, full EXP (threshold 3, T33); its layout clue pictures.
        Append(log, "Generating level 5 area \"G1_4\" with seed 55443322", "[SCENE] Set Source [The Grelwood]");
        var grelwood = await WaitFor(() => panel.View.Name == "The Grelwood" && panel.IsOpen, 10);
        panel.KeepOpen();
        Line(grelwood && CampaignPanel.Band(panel.View.MonsterLevel, panel.View.YouLevel)?.Text == "full EXP",
            $"The Grelwood: \"{panel.View.Head}\", band {CampaignPanel.Band(panel.View.MonsterLevel, panel.View.YouLevel)?.Text ?? "-"}, pictures " +
            $"{string.Join(", ", panel.View.Zone?.Pictures.Select(p => p.Kind) ?? Enumerable.Empty<string>())}");
        await WaitFor(() => panel.PictureShown || panel.PictureFailed, 30);
        Save(panel, outDir, "7_grelwood_2_under.png", "The Grelwood", 5, report);

        // N2: the game found elevated (a stand-in): the open panel shows why F3 is silent, as its first note.
        GameElevationWatch.ShowForCheck = true;
        panel.KeepOpen();
        var warned = await WaitFor(() => panel.View.Warning != null && panel.WarningShown, 5);
        Line(warned, $"the game run as administrator (stand-in): the open panel's first note says so - \"{panel.View.Warning}\"");
        Save(panel, outDir, "8_game_elevated.png", "The Grelwood", 5, report);
        GameElevationWatch.ShowForCheck = null;
        var cleared = await WaitFor(() => panel.View.Warning == null && !panel.WarningShown, 5);
        Line(cleared, "the game no longer elevated: the note is gone");

        mode.Stop();
        Line(!mode.Running, "campaign mode switched off: the panel closed, the log reader stopped");

        // The elevation watch is released only by a mode that took it: with the Alt overlay's watch held, a campaign start that throws before taking it,
        // then its stop, leaves the overlay's watch looking; a start that takes it gives it back. (No key hook: the check's modes never put one in.)
        var watchLog = Path.Combine(outDir, "Client_watch.txt");
        File.Copy(sampleLog, watchLog, overwrite: true);
        GameElevationWatch.Acquire(ui); // the Alt overlay's
        var held = GameElevationWatch.StateForCheck;
        var failingStart = CampaignMode.ForWatchCheck(ui, watchLog, new Rect(-21920, 0, 1920, 1080), () => throw new InvalidOperationException("a start that fails (stand-in)"));
        var threw = false;
        try { failingStart.Start(); } catch (InvalidOperationException) { threw = true; }
        failingStart.Stop();
        var afterFailed = GameElevationWatch.StateForCheck;
        var working = CampaignMode.ForWatchCheck(ui, watchLog, new Rect(-21920, 0, 1920, 1080), null);
        working.Start();
        var during = GameElevationWatch.StateForCheck;
        working.Stop();
        working.Stop(); // a second stop changes nothing
        var afterWorking = GameElevationWatch.StateForCheck;
        GameElevationWatch.Release(); // the Alt overlay off
        var end = GameElevationWatch.StateForCheck;
        Line(threw && held == (1, true) && afterFailed == (1, true) && during == (2, true) && afterWorking == (1, true) && end == (0, false),
            $"the elevation watch: the overlay's held {held}; a campaign start that threw ({threw}) before taking it, then its stop -> {afterFailed} (the " +
            $"overlay's still looking); a campaign start that took it {during}, its two stops -> {afterWorking}; the overlay off -> {end} " +
            "(expected (1, True), (1, True), (2, True), (1, True), (0, False))");

        PanelChecks(outDir, report, Line);
        return ok;
    }

    /// <summary>
    /// 12-07 (T25, T33, T35): the panel's place, its EXP badge and its notes scrolling - a panel of its own over a stand-in game with a stand-in zone
    /// (no web page, no log), so these lines run with the network shut.
    /// </summary>
    static void PanelChecks(string outDir, StringBuilder report, Action<bool, string> Line)
    {
        // T33: the badge from his picture's formula in his wording (12-07 07:26 UTC: "1 under EXP floor with X penalty") - expected values worked out
        // apart from the app (the penalty (1 - share) x 100 rounded); the colour by the share (exp-colours: 90-99% muted, 50-89% amber, under 50% red).
        var cases = new (int You, int Monster, string Text, string Key)[]
        {
            (3, 5, "full EXP", "VerdictBetter"), (10, 10, "full EXP", "VerdictBetter"),
            (24, 28, "full EXP", "VerdictBetter"), (24, 29, "1 under EXP floor - 4% penalty", "OnSurfaceMuted"),
            (24, 30, "2 under EXP floor - 21% penalty", "VerdictEven"), (24, 31, "3 under EXP floor - 43% penalty", "VerdictEven"),
            (24, 32, "4 under EXP floor - 62% penalty", "VerdictWorse"),
            (24, 20, "full EXP", "VerdictBetter"), (24, 18, "2 over EXP ceiling - 21% penalty", "VerdictEven"),
            (32, 37, "full EXP", "VerdictBetter"), (40, 45, "full EXP", "VerdictBetter"), (40, 48, "3 under EXP floor - 32% penalty", "VerdictEven"),
            (60, 66, "full EXP", "VerdictBetter"), (60, 52, "2 over EXP ceiling - 10% penalty", "OnSurfaceMuted"),
            (60, 70, "4 under EXP floor - 41% penalty", "VerdictEven"), (70, 80, "3 under EXP floor - ~22% penalty", "VerdictEven"),
        };
        foreach (var (you, monster, text, key) in cases)
        {
            var band = CampaignPanel.Band(monster, you);
            Line(band == (text, key),
                $"EXP badge: you {you}, monsters {monster} (threshold {CampaignPanel.ExpThreshold(you)}, share {CampaignPanel.ExpShare(you, monster):0.0000}) -> " +
                $"\"{band?.Text}\" {band?.Key} (expected \"{text}\" {key})");
        }
        Line(CampaignPanel.ExpThreshold(24) == 4 && CampaignPanel.Band(null, 24) is null && CampaignPanel.Band(5, null) is null,
            $"his picture's example: level 24 -> threshold {CampaignPanel.ExpThreshold(24)} (expected 4, \"full EXP from monsters level 24-28\"); " +
            "no badge while a level is unknown");
        // His picture's rough penalties beside the formula's at level 24 (1 to 4 levels past the threshold) - shown, not judged ("Very Roughly").
        var rough = string.Join(", ", Enumerable.Range(1, 4).Select(past => $"{past} past: {(1 - CampaignPanel.ExpShare(24, 28 + past)) * 100:0.0}%"));
        Line(true, $"the formula's penalty at level 24: {rough} (his picture, very roughly: 1 level 5-10%, 2-3 levels 20-50%, 4+ levels 60+%)");

        // T25 and T35: a panel of its own over a 1920 x 1080 stand-in game.
        var game = new Size(1920, 1080);
        var panel = new CampaignPanel { StandInGame = new Rect(-21920, 0, game.Width, game.Height) };
        panel.StartTracking();
        static GuideSection Section(string title, int lines) => new(title, Enumerable.Range(1, lines)
            .Select(i => $"• A stand-in line {i} of the guide's notes, long enough to wrap onto a second line in the panel.").ToList());
        const string name = "A stand-in zone with a long name";
        var zone = new GuideZone(2, 3, name, [], null, [], [Section("Points of Interest", 12), Section("Suggested Route", 6), Section("Layout Clues", 3)]);
        panel.ShowZone(new ZoneView("check|long", name, 30, 24, "Act 2 · zone 3 of 15 (stand-in)", zone, "Next: another stand-in zone · monster level 31",
            null, null));
        panel.OpenForAWhile(); // as on entering a new zone
        var pane = panel.PaneIn(game);
        var right = game.Width - CampaignPanel.GameRight;
        var (cornerLeft, questLeft) = Save(panel, outDir, "9_standin_open.png", name, 30, report);
        var openPlaces = panel.BadgePlaces();
        Line(Math.Abs(pane.Right - right) < 0.5 && questLeft - pane.Right >= 20 && pane.Bottom > QuestTop && Math.Abs(pane.Top - 8) < 0.5
             && Math.Abs(pane.Width - 440) < 0.5 && !openPlaces.OpenInline && openPlaces.OpenName >= openPlaces.OpenNameWhole - 0.5,
            $"open, the new place (T25): the pane at x {pane.Left:0}-{pane.Right:0} ({pane.Width:0} wide), y {pane.Top:0}-{pane.Bottom:0}; it reaches below the " +
            $"quest list's top (y {QuestTop:0}) and clears its widest line (from x {questLeft:0}, his picture's) by {questLeft - pane.Right:0}; badge " +
            $"\"{CampaignPanel.Band(30, 24)?.Text}\" {(openPlaces.OpenInline ? "on the zone's line" : "on a line of its own")}, the levels " +
            $"{(openPlaces.OpenLevelsInline ? "beside the name" : "under it")}, the name's room {openPlaces.OpenName:0} for its whole {openPlaces.OpenNameWhole:0} " +
            $"(expected the pane's right edge at {right:0}, at least 20 clear of that line, its top at 8, 440 wide; the badge on a line of its own, as the " +
            "whole name does not fit beside it - UL15-3; the name whole)");
        var (area, offset, scrollable) = panel.NotesState();
        var middle = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        var shadow = new Point(10, 10);
        var head = new Point(100, 40); // the head row ("CAMPAIGN MODE") is y 31-51 in the window at 1080p: pad 16, border 1, padding 14
        Line(scrollable > 0 && offset == 0 && Math.Abs(area.Height - 279) < 2 && !panel.TakesMouseAt(middle) && !panel.TakesMouseAt(shadow)
             && !panel.TakesMouseAt(head),
            $"opened by itself (a new zone), the main notes whole (18 lines: Points of Interest 12, Suggested Route 6): their area {area.Height:0} high, " +
            $"{scrollable:0} more to scroll, at {offset:0}; the panel takes the mouse over them {panel.TakesMouseAt(middle)}, over its shadow " +
            $"{panel.TakesMouseAt(shadow)}, over its head row {panel.TakesMouseAt(head)} (expected about 279 high - two main notes cut at 6 lines, as the " +
            "panel was, less the 10 of clear space above them since UL15-2 - more to scroll, False, False, False: opened by itself, only its buttons " +
            "take a click)");
        var pendingBefore = panel.FoldPending;
        panel.WheelNotes(3); // a wheel turn sent to it as if it reached the panel (on his game it does not: the notes pass the mouse through)
        Line(pendingBefore && panel.FoldPending,
            $"opened by itself, a wheel turn on its notes: the fold timer running before {pendingBefore}, after {panel.FoldPending} (expected True, True: " +
            "the wheel cannot hold it open)");

        // F3: folded, then opened by F3 - the notes that scroll take the wheel, and the panel stays open.
        panel.ToggleOpen();
        panel.ToggleOpen();
        (area, offset, scrollable) = panel.NotesState();
        middle = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        Line(panel.IsOpen && offset == 0 && scrollable > 0 && panel.TakesMouseAt(middle) && !panel.TakesMouseAt(shadow) && !panel.TakesMouseAt(head)
             && !panel.FoldPending,
            $"opened by F3: the notes at {offset:0}, {scrollable:0} more to scroll; the panel takes the mouse over them {panel.TakesMouseAt(middle)}, over its " +
            $"shadow {panel.TakesMouseAt(shadow)}, over its head row {panel.TakesMouseAt(head)}; fold timer {panel.FoldPending} (expected True, False, " +
            "False; no timer)");
        panel.WheelNotes(3);
        var (_, scrolled, _) = panel.NotesState();
        Line(scrolled > 0 && panel.IsOpen && !panel.FoldPending,
            $"opened by F3, the wheel, 3 notches down over the notes: scrolled to {scrolled:0}; open {panel.IsOpen}, fold timer {panel.FoldPending} " +
            "(expected more than 0, True, False)");
        var clear = panel.NotesClearAbove();
        Line(scrolled > 0 && Math.Abs(clear - CampaignPanel.NotesClearTop) < 0.5,
            $"UL15-2, the notes scrolled to {scrolled:0}: their area starts {clear:0.#} below the zone's line and its badge (expected " +
            $"{CampaignPanel.NotesClearTop:0}: a line scrolled up is cut in that clear space, not against the badge - picture 10)");
        Save(panel, outDir, "10_standin_notes_scrolled.png", name, 30, report);
        panel.ShowAllNotes(true);
        var (allArea, allOffset, allScrollable) = panel.NotesState();
        Line(allOffset == 0 && panel.TakesMouseAt(new Point(allArea.X + allArea.Width / 2, allArea.Y + allArea.Height / 2)) == allScrollable > 0.5,
            $"opened by F3, All notes: at the top ({allOffset:0}), {allScrollable:0} more to scroll; takes the mouse over them only if they scroll");
        panel.ShowAllNotes(false);

        // Notes that fit, still opened by F3: the game keeps the mouse there.
        var shortZone = new GuideZone(2, 4, "A short stand-in zone", [], null, [], [Section("Points of Interest", 2)]);
        panel.ShowZone(new ZoneView("check|short", "A short stand-in zone", 31, 24, "Act 2 · zone 4 of 15 (stand-in)", shortZone, null, null, null));
        var (shortArea, _, shortScrollable) = panel.NotesState();
        var overShort = panel.TakesMouseAt(new Point(shortArea.X + shortArea.Width / 2, shortArea.Y + shortArea.Height / 2));
        Line(shortScrollable <= 0.5 && !overShort,
            $"opened by F3, notes that fit (2 lines): {shortScrollable:0} to scroll; the panel takes the mouse over them {overShort} (expected False - clicks " +
            "go to the game)");

        panel.SetOpen(false);
        var folded = panel.PaneIn(game);
        (cornerLeft, questLeft) = Save(panel, outDir, "11_standin_folded.png", "A short stand-in zone", 31, report);
        var (needed, room) = panel.FoldedRoom();
        var foldedInline = panel.BadgePlaces().FoldedInline;
        Line(Math.Abs(folded.Right - right) < 0.5 && folded.Right < cornerLeft && folded.Bottom < QuestTop && Math.Abs(folded.Top - 8) < 0.5
             && Math.Abs(folded.Width - 420) < 0.5 && needed <= room + 0.5,
            $"folded, the new place: the pane at x {folded.Left:0}-{folded.Right:0} ({folded.Width:0} wide), y {folded.Top:0}-{folded.Bottom:0}; it clears the " +
            $"zone's name, \"Monster Level\" and the league lines (from x {cornerLeft:0}, his picture's) by {cornerLeft - folded.Right:0} and ends above the quest " +
            $"list (y {QuestTop:0}); badge \"{CampaignPanel.Band(31, 24)?.Text}\" {(foldedInline ? "on the zone's line" : "on a line of its own")}; the zone's " +
            $"line needs {needed:0} of {room:0} (expected the same right edge as open, {right:0}; top 8, 420 wide, the line fitting)");
        panel.Close();

        // The same at 2560 x 1440 (his game's size): the place scales with the game's height.
        var big = new Size(2560, 1440);
        var s = big.Height / 1080;
        var panel1440 = new CampaignPanel { StandInGame = new Rect(-21920, 0, big.Width, big.Height) };
        panel1440.StartTracking();
        panel1440.ShowZone(new ZoneView("check|long", name, 30, 24, "Act 2 · zone 3 of 15 (stand-in)", zone, "Next: another stand-in zone · monster level 31",
            null, null));
        panel1440.OpenForAWhile();
        var open1440 = panel1440.PaneIn(big);
        var (notes1440, _, _) = panel1440.NotesState();
        var notesAt = new Rect(open1440.Left + (notes1440.X - 48 * s), open1440.Top + (notes1440.Y - 16 * s), notes1440.Width, notes1440.Height);
        panel1440.SetOpen(false);
        var folded1440 = panel1440.PaneIn(big);
        Line(Math.Abs(open1440.Right - (big.Width - CampaignPanel.GameRight * s)) < 1 && Math.Abs(open1440.Top - 8 * s) < 1 && Math.Abs(open1440.Width - 440 * s) < 1
             && Math.Abs(folded1440.Width - 420 * s) < 1 && Math.Abs(folded1440.Right - open1440.Right) < 0.5,
            $"at 2560 x 1440: open pane x {open1440.Left:0}-{open1440.Right:0}, y {open1440.Top:0}-{open1440.Bottom:0} (its notes x {notesAt.Left:0}-" +
            $"{notesAt.Right:0}, y {notesAt.Top:0}-{notesAt.Bottom:0}); folded x {folded1440.Left:0}-{folded1440.Right:0}, y {folded1440.Top:0}-" +
            $"{folded1440.Bottom:0} (expected right edge {big.Width - CampaignPanel.GameRight * s:0}, top {8 * s:0.0}, 440 / 420 x {s:0.000} wide)");
        panel1440.Close();

        ZoneNameChecks(outDir, report, Line);
    }

    /// <summary>
    /// UL15-3 (the UI lead 12-07: "on the open panel, the badge goes to its own line whenever the whole name does not fit beside it ... Then the name is
    /// cut only when it is wider than the whole line"): every campaign zone of data/game/areas.json on the open panel, at its own monster level and
    /// yours the same ("full EXP"), counted - its name cut or whole, where the badge and the levels sit; then pictures of two long names and a short one.
    /// </summary>
    static void ZoneNameChecks(string outDir, StringBuilder report, Action<bool, string> Line)
    {
        var file = PoE2PriceTool.GameFiles.GameData.FileOf("areas");
        PoE2PriceTool.GameFiles.AreasFile? areas = null;
        try
        {
            areas = System.Text.Json.JsonSerializer.Deserialize<PoE2PriceTool.GameFiles.AreasFile>(File.ReadAllText(file),
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            report.AppendLine($"     {file} not read: {ex.Message}");
        }
        var zones = (areas?.Areas ?? []).Where(a => a.Campaign && !a.Hideout && a.Name.Length > 0)
            .GroupBy(a => a.Name, StringComparer.Ordinal).Select(g => g.First()).ToList();
        if (zones.Count == 0)
        {
            Line(false, $"UL15-3, the zone names: no campaign zone read from {file}");
            return;
        }
        var game = new Size(1920, 1080);
        var panel = new CampaignPanel { StandInGame = new Rect(-21920, 0, game.Width, game.Height) };
        panel.StartTracking();
        var notes = new GuideZone(1, 1, "stand-in", [], null, [], [new GuideSection("Points of Interest", ["• A stand-in line of the guide's notes."])]);
        void Show(PoE2PriceTool.GameFiles.AreaInfo a, int you)
        {
            panel.ShowZone(new ZoneView("check|area|" + a.Id + "|" + you, a.Name, a.Level, you, $"Act {a.Act} (stand-in)", notes with { Name = a.Name },
                null, null, null));
            panel.SetOpen(true);
        }
        var room = CampaignPanel.OpenLineRoom;
        var rows = new List<(string Name, double Whole, double Drawn, bool Badge, bool Levels)>();
        foreach (var a in zones)
        {
            Show(a, a.Level);
            var p = panel.BadgePlaces();
            rows.Add((a.Name, p.OpenNameWhole, p.OpenName, p.OpenInline, p.OpenLevelsInline));
        }
        var cut = rows.Where(r => r.Whole > r.Drawn + 0.5).ToList();
        var wider = rows.Where(r => r.Whole > room + 0.5).ToList();
        static string Names(IEnumerable<(string Name, double Whole, double Drawn, bool Badge, bool Levels)> some) =>
            string.Join(", ", some.Select(r => $"{r.Name} {r.Whole:0}")) is { Length: > 0 } t ? t : "none";
        static string Place((string Name, double Whole, double Drawn, bool Badge, bool Levels) r) =>
            r.Badge ? "badge beside" : r.Levels ? "badge under" : "levels and badge under";
        Line(cut.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(wider.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal)),
            $"UL15-3, the open panel's zone names: {rows.Count} campaign zones of {file} (monster level = yours, \"full EXP\"): {cut.Count} cut - " +
            $"{Names(cut)}; {wider.Count} wider than the whole line ({room:0}) - {Names(wider)}; the badge beside the name {rows.Count(r => r.Badge)}, " +
            $"on a line of its own with the levels beside the name {rows.Count(r => !r.Badge && r.Levels)}, the levels and the badge under the name " +
            $"{rows.Count(r => !r.Levels)}; the widest: " +
            string.Join(", ", rows.OrderByDescending(r => r.Whole).Take(8).Select(r => $"{r.Name} {r.Whole:0} ({Place(r)})")) +
            " (expected: cut only the names wider than the whole line)");

        // The pictures: two long names (the badge under them, the name whole) and a short one (the badge beside it), at the zones' own levels.
        var shortest = zones.Where(a => a.Level >= 10 && !a.Town).OrderBy(a => a.Name.Length).First();
        foreach (var (zoneName, by, picture, wantInline) in new[]
                 {
                     ("Mausoleum of the Praetor", 0, "12_long_name_mausoleum.png", false),
                     ("The Dreadnought's Wake", -6, "13_long_name_dreadnought.png", false),
                     (shortest.Name, 0, "14_short_name.png", true),
                 })
        {
            if (zones.FirstOrDefault(a => a.Name == zoneName) is not { } a)
            {
                Line(false, $"UL15-3 picture: {zoneName} is not a campaign zone of {file}");
                continue;
            }
            var you = a.Level + by; // 0: "full EXP"; -6: a penalty badge, the longer one
            Show(a, you);
            var p = panel.BadgePlaces();
            Save(panel, outDir, picture, a.Name, a.Level, report);
            Line(p.OpenInline == wantInline && p.OpenName >= p.OpenNameWhole - 0.5,
                $"UL15-3, {a.Name} (monster level {a.Level}, you {you}): badge \"{CampaignPanel.Band(a.Level, you)?.Text}\" " +
                $"{(p.OpenInline ? "beside the name" : "on a line of its own")}, the levels {(p.OpenLevelsInline ? "beside the name" : "under it")}; " +
                $"the name's room {p.OpenName:0} for its whole {p.OpenNameWhole:0} (expected the badge {(wantInline ? "beside it" : "on a line of its own")}, " +
                $"the name whole) - picture {picture}");
        }
        panel.Close();
    }

    /// <summary>Lines added to the log as the game writes them (its time, then the message).</summary>
    static void Append(string log, params string[] messages)
    {
        using var stream = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        using var writer = new StreamWriter(stream);
        var n = 900000000L + DateTime.Now.Ticks % 1000000;
        foreach (var m in messages)
            writer.WriteLine($"{DateTime.Now:yyyy/MM/dd HH:mm:ss} {n++} abcdef [INFO Client 36300] {m}");
    }

    static async Task<bool> WaitFor(Func<bool> condition, double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            await Task.Delay(100);
        }
        return condition();
    }

    /// <summary>
    /// The game's top-right text in the stand-in, at 1080p, from his own picture of his game (12-07 06:23 UTC, r13\pictures_1207\
    /// 062348_attachment_1.webp: native 1440p, its right edge on the game's; measured on the file, / (4/3)): px in from the game's right edge where
    /// each starts, where they end, and their tops.
    /// </summary>
    const double ZoneIn = 112, MonsterIn = 151, LeagueIn = 198, CornerEndIn = 14, QuestWidestIn = 259, QuestEndIn = 43, QuestTop = 188;

    /// <summary>The panel drawn over a stand-in of the game (as design 13's pictures are: 1920 x 1080, the game's own zone corner at the top right; since
    /// 12-07 drawn as his picture shows it, with its quest list). Gives back where the corner's text (zone name, "Monster Level", the league lines)
    /// starts and where the quest list's widest line starts (their leftmost x).</summary>
    static (double Corner, double Quest) Save(CampaignPanel panel, string outDir, string file, string zone, int monsterLevel, StringBuilder report)
    {
        double cornerLeft = double.MaxValue, questLeft = double.MaxValue;
        var shot = panel.Snapshot();
        var at = panel.PlaceIn(new Size(1920, 1080));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(Color.FromRgb(0x1C, 0x21, 0x19), Color.FromRgb(0x0E, 0x11, 0x0D), 70);
            dc.DrawRectangle(background, null, new Rect(0, 0, 1920, 1080));
            Glow(dc, 576, 756, 900, 520, Color.FromArgb(0x8C, 70, 82, 52));
            Glow(dc, 1440, 378, 700, 500, Color.FromArgb(0x8C, 60, 58, 44));
            Glow(dc, 1056, 918, 500, 300, Color.FromArgb(0xB3, 38, 52, 40));
            var serif = new Typeface(new FontFamily("Georgia"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var sans = new Typeface("Segoe UI");
            // Each font size is set so his picture's own line spans its measured width; the zone's name is drawn at "Jungle Ruins"' size.
            double FitSize(string reference, double inFrom, double inTo) =>
                20 * (inFrom - inTo) / new FormattedText(reference, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, serif, 20, Brushes.White, 1.0).Width;
            var gold = Color.FromRgb(0xC8, 0x8A, 0x4A);
            double Corner(string text, double size, Color colour, double top) => cornerLeft = Math.Min(cornerLeft, DrawRight(dc, text, serif, size, colour, 1920 - CornerEndIn, top));
            Corner(zone, FitSize("Jungle Ruins", ZoneIn, CornerEndIn), gold, 28);
            Corner($"Monster Level: {monsterLevel}", FitSize("Monster Level: 34", MonsterIn, CornerEndIn), gold, 50);
            var league = FitSize("Forbidden Rites League", LeagueIn, CornerEndIn);
            Corner("Forbidden Rites League", league, Color.FromRgb(0x8C, 0x83, 0x6D), 80);
            Corner("A second league line", league, Color.FromRgb(0x8C, 0x83, 0x6D), 103);
            Corner("A third league line", league, Color.FromRgb(0x8C, 0x83, 0x6D), 126);
            // The quest list, from y 188, its lines where his picture has them; its widest line ("Complete Rituals in these areas:") starts 259 in.
            const string widest = "\u25C2 Complete the stand-in rites in these areas:";
            var objective = FitSize(widest, QuestWidestIn, QuestEndIn);
            var title = objective * 1.12;
            var titleColour = Color.FromRgb(0xD8, 0xA0, 0x7A);
            var lineColour = Color.FromRgb(0xE6, 0xE1, 0xD6);
            foreach (var (text, isTitle, top) in new (string, bool, double)[]
                     {
                         ("A stand-in quest", true, 188), ("\u25C2 Travel to a stand-in zone", false, 216), ("Another stand-in quest", true, 241),
                         ("\u25C2 Search for a stand-in vault", false, 269), ("A third stand-in quest", true, 295), ("\u25C2 Travel to a stand-in bog", false, 322),
                         ("Stand-in rites", true, 346), ("A fourth stand-in quest", true, 370), (widest, false, 399), ("\u25C2 A stand-in marsh", false, 416),
                         ("\u25C2 A stand-in ruin", false, 433), ("\u25C2 Stand-in wetlands", false, 450), ("A fifth stand-in quest", true, 492), (widest, false, 518),
                     })
            {
                var x = DrawRight(dc, text, serif, isTitle ? title : objective, isTitle ? titleColour : lineColour, 1920 - QuestEndIn, top);
                questLeft = Math.Min(questLeft, x);
            }
            dc.DrawImage(shot, new Rect(at.X, at.Y, shot.PixelWidth, shot.PixelHeight));
            var label = new FormattedText("a stand-in for the game - the panel is drawn over the real one (Claude's check)", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, sans, 11, new SolidColorBrush(Color.FromRgb(0x9A, 0x9D, 0xAB)), 1.0);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), null, new Rect(24, 1040, label.Width + 24, 22), 11, 11);
            dc.DrawText(label, new Point(36, 1043));
        }
        var bitmap = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = Path.Combine(outDir, file);
        using (var stream = File.Create(path)) encoder.Save(stream);
        // The panel alone too, at its own size (for a close look).
        var alone = new PngBitmapEncoder();
        alone.Frames.Add(BitmapFrame.Create(shot));
        using (var stream = File.Create(Path.Combine(outDir, Path.GetFileNameWithoutExtension(file) + "_panel.png"))) alone.Save(stream);
        report.AppendLine($"     picture {path} (panel {shot.PixelWidth} x {shot.PixelHeight} at {at.X:0},{at.Y:0}; {(panel.IsOpen ? "open" : "folded")})");
        return (cornerLeft, questLeft);
    }

    static void Glow(DrawingContext dc, double x, double y, double rx, double ry, Color colour)
    {
        var brush = new RadialGradientBrush(colour, Color.FromArgb(0, colour.R, colour.G, colour.B));
        brush.GradientStops[1].Offset = 0.7;
        dc.DrawEllipse(brush, null, new Point(x, y), rx, ry);
    }

    static double DrawRight(DrawingContext dc, string text, Typeface face, double size, Color colour, double right, double top)
    {
        var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, new SolidColorBrush(colour), 1.0);
        dc.DrawText(t, new Point(right - t.Width, top));
        return right - t.Width;
    }
}
