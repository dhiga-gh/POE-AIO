using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Overlay;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>
/// The Logbook rumours overlay over the Atlas (round 118). Dillon 12-27 22:41 UTC: "So there exists, when you put a logbook inside of a expedition, it gives
/// you a bunch of notes on what exactly like this rumors about the logbook you're putting in. Can we build an overlay that tells you what the bonuses are
/// from said thing and whether or not they're good for optimal expeditioning inside of this game?"; 22:42: "oftentimes you have to like put in the logbook,
/// take out the logbook, put in the logbook, take out the logbook to do it. So ideally it just keeps track of that too."
/// How: with a Logbook in the inventory, resting the pointer on an Uncharted Waters icon shows up to three Island Rumours in the game's own pop-up. When the
/// pointer rests over the game, the Atlas's row of tabs is read (RumourWatch); on the Atlas the whole game's picture is read with Windows' text reader and
/// the rumours in it are matched; every rumour read on that icon is kept (RumourLog) and the panel (RumourPanel) shows them with their grades.
/// CLAUDE-CHOICE(rumour-look-on-rest): a look when the pointer has rested 0.3 s (the screen read part by part), and on the Atlas a second at 1.2 s of the
/// same rest (the whole screen at 0.75 in one read, RumourWatch.SmallerBy), at least 0.5 s apart |
/// IMPLIES: while the pointer moves nothing is read; HYPOTHESIS that the game's pop-up is up within 1.2 s of resting on the icon.
/// CLAUDE-CHOICE(rumour-atlas-60s): once the Atlas is seen (or a rumour read), the whole picture is read at each rest for the next 60 s even when the row
/// of tabs is not read (the inventory open over ENDGAME, a tooltip) | IMPLIES: for a minute after leaving the Atlas, rests in a map are read whole too.
/// CLAUDE-CHOICE(rumour-panel-stays-on-atlas): the panel stays up while the Atlas is up, and goes when two looks in a row do not see the Atlas, or the game
/// leaves the front | IMPLIES: while he moves the Logbook in his inventory the last icon's rumours stay in sight.
/// Never in a check run (TestMode): it looks at the screen and the pointer.
/// </summary>
public partial class MainWindow
{
    RumourWatch? _rumourWatch;
    RumourPanel? _rumourPanel;
    DispatcherTimer? _rumourTick;
    readonly RumourLog _rumourLog = new();
    RumourLog.Node? _rumourShown;
    int _rumourStamp, _rumourRestLooks, _rumourAtlasMisses;
    bool _rumourBusy, _rumourRestCounted, _rumourWhyLogged;
    Point? _rumourRestAt;
    DateTime _rumourRestSince, _rumourAskedAt, _rumourAtlasUntil;
    (double X, double Y, double H) _rumourAskPlace;

    /// <summary>At launch (after the castle arrows): the Settings box as overlay.json was left, and the overlay when it is on. In a check run only its check.</summary>
    void StartLogbookOverlay()
    {
        StartWellOverlay(); // 12-29, the desecration tiers over the Well of Souls (Overlay/MainWindow.WellOverlay.cs): its Settings box; never in TestMode
        LogbookOverlayBox.IsChecked = OverlayConfig.Load().Logbooks;
        if (TestMode)
        {
            if (Environment.GetEnvironmentVariable("POE2PT_RUMOUR_CHECK") is { } ask) _ = RumourCheckAsync(ask);
            return;
        }
        Closed += (_, _) => StopLogbookOverlay();
        if (LogbookOverlayBox.IsChecked == true) StartLogbookOverlayNow();
    }

    /// <summary>The Settings box: saved at once, as the other overlays' (overlay-saves-at-once); a check run's click writes and starts nothing.</summary>
    void LogbookOverlayBox_Click(object sender, RoutedEventArgs args)
    {
        if (TestMode) return;
        var on = LogbookOverlayBox.IsChecked == true;
        SaveOverlays(c => c.Logbooks = on, "Logbook rumours overlay", on);
        if (on) StartLogbookOverlayNow();
        else StopLogbookOverlay();
    }

    void StartLogbookOverlayNow()
    {
        if (_rumourTick != null) return;
        _rumourPanel = new RumourPanel();
        _rumourWatch = new RumourWatch();
        _rumourWatch.Start();
        (_rumourBusy, _rumourRestAt, _rumourShown, _rumourAtlasMisses) = (false, null, null, 0);
        _rumourTick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _rumourTick.Tick += (_, _) => RumourTick();
        _rumourTick.Start();
        Log.Info("Logbook rumours overlay on: the Atlas's rumours are read when the pointer rests over the game.");
    }

    void StopLogbookOverlay()
    {
        if (_rumourTick is null) return;
        _rumourTick.Stop();
        _rumourTick = null;
        _rumourWatch?.Dispose();
        _rumourPanel?.Close();
        (_rumourWatch, _rumourPanel, _rumourShown) = (null, null, null);
        Log.Info("Logbook rumours overlay off.");
    }

    void RumourTick()
    {
        if (_rumourWatch is null || _rumourPanel is null) return;
        var hwnd = GameWindow.Find();
        if (GameWindow.ClientRectPx(hwnd) is not { } gamePx || !GameWindow.IsForeground(hwnd))
        {
            _rumourPanel.HideFaded();
            _rumourRestAt = null;
            if (_rumourWatch.TakeAnswer() is not null) _rumourBusy = false;
            return;
        }
        var now = DateTime.UtcNow;
        if (_rumourWatch.TakeAnswer() is { } answer)
        {
            _rumourBusy = false;
            OnRumourAnswer(answer, now);
        }
        if (_rumourBusy && now - _rumourAskedAt > TimeSpan.FromSeconds(5)) _rumourBusy = false; // an answer lost: ask again at the next rest
        if (_rumourPanel.IsVisible && GameWindow.ToDips(gamePx, _rumourPanel) is { } game) _rumourPanel.PlaceOver(game);
        if (GameWindow.CursorPx() is not { } at || !gamePx.Contains(at)) return;
        if (_rumourRestAt is not { } rest || Math.Abs(at.X - rest.X) > 6 || Math.Abs(at.Y - rest.Y) > 6)
        {
            (_rumourRestAt, _rumourRestSince, _rumourRestLooks, _rumourRestCounted) = (at, now, 0, false);
            return;
        }
        var still = (now - _rumourRestSince).TotalSeconds;
        var onAtlas = now < _rumourAtlasUntil;
        var due = _rumourRestLooks == 0 ? 0.3 : _rumourRestLooks == 1 && onAtlas ? 1.2 : double.MaxValue;
        if (_rumourBusy || still < due || now - _rumourAskedAt < TimeSpan.FromMilliseconds(500)) return;
        (_rumourBusy, _rumourAskedAt) = (true, now);
        _rumourRestLooks++;
        _rumourAskPlace = (at.X - gamePx.X, at.Y - gamePx.Y, gamePx.Height);
        _rumourWatch.Post(new RumourWatch.Ask(++_rumourStamp, gamePx, Whole: onAtlas, Smaller: _rumourRestLooks == 2));
    }

    void OnRumourAnswer(RumourWatch.Answer a, DateTime now)
    {
        if (a.Failed)
        {
            if (!_rumourWhyLogged) Log.Warn($"Logbook rumours overlay: the screen was not read ({a.Why}).");
            _rumourWhyLogged = true;
            return;
        }
        if (a.Atlas || a.Found.Count > 0)
        {
            (_rumourAtlasUntil, _rumourAtlasMisses) = (now + TimeSpan.FromSeconds(60), 0);
        }
        else if (++_rumourAtlasMisses >= 2)
        {
            _rumourPanel?.HideFaded();
            _rumourShown = null;
        }
        if (a.Found.Count == 0 || _rumourPanel is null) return;
        // A second read in the same rest adds what the first missed without counting another look.
        var node = _rumourLog.Add(_rumourAskPlace.X, _rumourAskPlace.Y, _rumourAskPlace.H, a.Found, now, newLook: !_rumourRestCounted);
        _rumourRestCounted = true;
        if (node is null) return;
        var changed = !ReferenceEquals(node, _rumourShown);
        _rumourShown = node;
        _rumourPanel.Show(node);
        _rumourPanel.ShowFaded();
        var names = string.Join(", ", a.Found.Select(f => f.Count > 1 ? $"{f.Rumour.Words} x{f.Count}" : f.Rumour.Words));
        Log.Info($"Logbook rumours: read {names} in {a.Ms:0} ms ({(changed ? "an icon not read before" : "the same icon")}: {node.Looks} look(s), {node.Seen.Count} rumour(s), best {node.Best}).");
    }

    /// <summary>
    /// Claude's check runs only (TestMode, POE2PT_RUMOUR_CHECK = picture files split by |, POE2PT_RUMOUR_SHOT = where the panel's picture is written):
    /// the matcher on made-up reads (letters misread as Windows does), the Atlas's row of tabs, the icon log across looks, Windows' reader on each picture
    /// (the rumours found, how long each read took and how many words it read - never the words), a made-up pop-up drawn onto the first picture at two game
    /// sizes, and the panel drawn for a made-up icon. The pictures are only read; nothing drawn on them is written.
    /// </summary>
    async Task RumourCheckAsync(string ask)
    {
        var bad = 0;
        void Expect(bool ok, string what)
        {
            if (!ok) bad++;
            Log.Info($"Rumour check: {(ok ? "OK  " : "FAIL")} {what}");
        }
        string Keys(IReadOnlyList<(Rumour Rumour, int Count)> f) => string.Join(" + ", f.Select(x => x.Count > 1 ? $"{x.Rumour.Words} x{x.Count}" : x.Rumour.Words));

        // 1. The matcher, on made-up reads: misread letters, joined and split words, a rumour twice, and lines that must not match.
        (string Read, string[] Want)[] reads =
        [
            ("Island Rumours Fallen stars... Unknown ruins... Origin of the fall...", ["Fallen stars...", "Unknown ruins...", "Origin of the fall..."]),
            ("Fa1len stars... Somethin'fishy... Its dry at Ieast...", ["Fallen stars...", "Somethin' fishy...", "It's dry at least..."]),
            ("Stardrlnker... Sulphlte! Endless c1iffs", ["Endless cliffs", "Sulphite!", "Stardrinker..."]),
            ("Bleak and awfu1... Nothin' to drink... Cold as ice...", ["Bleak and awful...", "Cold as ice...", "Nothin' to drink..."]),
            ("A good fellow... Reflective waters... Crazed Chieftain...", ["Reflective waters...", "A good fellow...", "Crazed Chieftain..."]),
            ("End of the circle... The last to fall... Wild roaming free...", ["End of the circle...", "The last to fall...", "Wild roaming free..."]),
            ("Almost paradise. All that glitters... Warm but risky...", ["Warm but risky...", "All that glitters...", "Almost paradise."]),
            ("Fallen stars... Fallen stars... Sulphite!", ["Fallen stars... x2", "Sulphite!"]),
            ("Vorana, Last to Fall Moor of Fallen Skies Untainted Paradise Medved, the Fallen Seer Exhumed Ruins", []),
            ("ACT 1 ACT 2 ENDGAME Waystone (Tier 15) Map Device Kingsmarch Ruins of Kingsmarch", []),
        ];
        foreach (var (read, want) in reads)
        {
            var got = Keys(LogbookRumours.Find(read));
            var expected = string.Join(" + ", LogbookRumours.All.SelectMany(r => want.Where(w => w == r.Words || w.StartsWith(r.Words + " x", StringComparison.Ordinal))));
            Expect(got == expected, $"read \"{read}\" -> [{got}]{(got == expected ? "" : $" (wanted [{expected}])")}");
        }

        // 2. The row of tabs, as Windows read it on his screenshots 156 and 160 and on two others that are not the Atlas.
        (string Row, bool Atlas)[] rows = [("Acr 1 Acr2 ACT 3 ACT 4 Acr 5 ACT 6 ENDGAME", true), ("ACT 1 ACT 2 ACT 3 ACT 4 ACT 5 ACT 6 , ENDGAME", true),
            ("ACT 1 ACT 2 ACT 3", true), ("STASH Highlighting 2 press to hide", false), ("31 = 1.22", false), ("", false)];
        foreach (var (row, atlas) in rows) Expect(LogbookRumours.AtlasTabs(row) == atlas, $"tabs \"{row}\" -> Atlas {atlas}");

        // 3. The icon log: two looks at one icon (the Logbook taken out and put back between), a second read in the same rest, then another icon.
        var log = new RumourLog();
        var t0 = DateTime.UtcNow;
        List<(Rumour, int)> Of(params string[] words) => words.Select(w => (LogbookRumours.All.First(r => r.Words == w), 1)).ToList();
        var first = log.Add(2000, 1100, 1440, Of("Bleak and awful...", "Stardrinker...", "Warm but risky..."), t0, newLook: true);
        var again = log.Add(2004, 1098, 1440, Of("Bleak and awful...", "Stardrinker...", "Warm but risky..."), t0, newLook: false);
        var second = log.Add(2010, 1095, 1440, Of("Fallen stars...", "Stardrinker...", "Cold as ice..."), t0.AddSeconds(8), newLook: true);
        var other = log.Add(600, 300, 1440, Of("Almost paradise."), t0.AddSeconds(20), newLook: true);
        Expect(ReferenceEquals(first, again) && ReferenceEquals(first, second) && first is { Looks: 2 } && first.Seen.Count == 5,
            $"one icon over two looks: {first?.Looks} looks, {first?.Seen.Count} rumours ({string.Join(", ", first?.Rumours.Select(r => $"{r.Rumour.Grade} {r.Rumour.Words} {r.Looks}/{first.Looks}") ?? [])})");
        Expect(first?.Best == "S" && RumourPanel.Verdict(first).StartsWith("Worth a Logbook", StringComparison.Ordinal), $"its verdict: {(first is null ? "" : RumourPanel.Verdict(first))}");
        Expect(other is not null && !ReferenceEquals(other, first) && log.Nodes.Count == 2 && other.Best == "C" && RumourPanel.Verdict(other).StartsWith("Weak so far", StringComparison.Ordinal),
            $"another icon: {log.Nodes.Count} icons, the second's best {other?.Best}");
        for (var i = 0; i < 9; i++) log.Add(100 + i * 200, 900, 1440, Of("Sulphite!"), t0.AddSeconds(30 + i), newLook: true);
        Expect(log.Nodes.Count == RumourLog.Kept && !log.Nodes.Contains(first!), $"the last {RumourLog.Kept} icons kept ({log.Nodes.Count})");

        // 4. Windows' reader on each picture: the row of tabs, the whole picture (the rumours found must be none on these), the time each read took.
        var files = ask.Split(['|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        GrayImage? firstPicture = null;
        foreach (var file in files)
        {
            if (!File.Exists(file)) { Expect(false, $"{Path.GetFileName(file)} not there"); continue; }
            var picture = LoadGray(file, null);
            firstPicture ??= picture;
            var r = await Task.Run(() => RumourWatch.LookAt(picture));
            Expect(r.Why is null && r.Found.Count == 0, $"{Path.GetFileName(file)} ({picture.Width}x{picture.Height}): Atlas {r.Atlas}, rumours [{Keys(r.Found)}], tabs {r.RowMs:0} ms, parts {r.WholeMs:0} ms ({r.Words} words), whole at {RumourWatch.SmallerBy} {r.SmallerMs:0} ms{(r.Why is null ? "" : ", " + r.Why)}");
        }

        // 5. A made-up pop-up (a dark box, "Island Rumours" and three rumours in a book face) drawn onto the first picture, at 2560 x 1440 and 1920 x 1080.
        if (firstPicture is not null && files.Length > 0)
        {
            foreach (var (w, h, text, fx, fy) in new[] { (2560, 1440, 20.0, 0.62, 0.55), (1920, 1080, 15.0, 0.62, 0.55), (2560, 1440, 20.0, 0.36, 0.33),
                         (2560, 1440, 20.0, 0.04, 0.82), (2560, 1440, 20.0, 0.84, 0.06), (1920, 1080, 15.0, 0.47, 0.5) })
            {
                var drawn = PopUpOn(files[0], w, h, text, ["Fallen stars...", "Somethin' fishy...", "Stardrinker..."], fx, fy);
                var r = await Task.Run(() => RumourWatch.LookAt(drawn));
                var got = Keys(r.Found);
                if (got != "Fallen stars... + Somethin' fishy... + Stardrinker...")
                {
                    // Why not: the made-up box read alone (only the made-up words are in it), and the whole picture read smaller.
                    var box = PopUpBox(w, h, text, 3, fx, fy);
                    var alone = PoE2PriceTool.CastleWar.CastleSight.CutRect(drawn, (int)box.X - 8, (int)box.Y - 8, (int)box.Width + 16, (int)box.Height + 16);
                    var boxRead = alone is null ? "(box off the picture)" : await Task.Run(() => RumourWatch.ReadOnce(alone));
                    Log.Info($"Rumour check: the made-up box at {w}x{h} read alone: \"{boxRead}\"");
                    // Each part that holds the whole box: only the words of its read that look like the made-up pop-up's own (never the rest: his screen).
                    string[] ours = ["island", "rumours", "fallen", "stars", "somethin", "fishy", "stardrinker", "fallenstars", "somethinfishy"];
                    foreach (var (tx, ty, tw, th) in LogbookRumours.Tiles(w, h).Where(t => t.X <= box.X - 8 && t.Y <= box.Y - 8 && t.X + t.W >= box.Right + 8 && t.Y + t.H >= box.Bottom + 8))
                    {
                        if (PoE2PriceTool.CastleWar.CastleSight.CutRect(drawn, tx, ty, tw, th) is not { } part) continue;
                        var partRead = await Task.Run(() => RumourWatch.ReadOnce(part));
                        var near = partRead.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                            .Where(t => ours.Any(o => LogbookRumours.Alike(LogbookRumours.Letters(t), o) >= 0.6)).ToList();
                        Log.Info($"Rumour check: the part at {tx},{ty} ({tw}x{th}) read the made-up words as: {string.Join(" ", near)}");
                    }
                    foreach (var by in new[] { 0.75, 0.5 })
                    {
                        var smaller = await Task.Run(() => RumourWatch.LookAt(drawn.Scaled(by)));
                        Log.Info($"Rumour check: the whole {w}x{h} picture read at {by:0.##}: rumours [{Keys(smaller.Found)}], whole {smaller.WholeMs:0} ms, {smaller.Words} words");
                    }
                }
                Expect(r.Atlas && got == "Fallen stars... + Somethin' fishy... + Stardrinker...",
                    $"made-up pop-up at {w}x{h} ({text:0} px words, at {fx:0.##}, {fy:0.##}): Atlas {r.Atlas}, rumours [{got}] (parts [{Keys(r.Parts)}] {r.WholeMs:0} ms, whole at {RumourWatch.SmallerBy} [{Keys(r.Smaller)}] {r.SmallerMs:0} ms), tabs {r.RowMs:0} ms");
            }
        }

        // 6. The panel for the made-up icon of part 3.
        if (Environment.GetEnvironmentVariable("POE2PT_RUMOUR_SHOT") is { Length: > 0 } shot && first is not null)
        {
            RumourPanel.RenderCheck(shot, first);
            Log.Info($"Rumour check: the panel drawn into {Path.GetFileName(shot)}.");
        }
        Log.Info($"Rumour check: {(bad == 0 ? "all OK" : $"{bad} FAILED")}.");
    }

    /// <summary>A picture file as brightness (optionally scaled to w x h first).</summary>
    static GrayImage LoadGray(string file, (int W, int H)? to)
    {
        using var stream = File.OpenRead(file);
        BitmapSource src = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        if (to is { } size) src = new TransformedBitmap(src, new ScaleTransform((double)size.W / src.PixelWidth, (double)size.H / src.PixelHeight));
        var gray = new FormatConvertedBitmap(src, PixelFormats.Gray8, null, 0);
        var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyPixels(pixels, gray.PixelWidth, 0);
        return new GrayImage(pixels, gray.PixelWidth, gray.PixelHeight);
    }

    static Rect PopUpBox(int w, int h, double textPx, int rumours, double fx, double fy) => new(w * fx, h * fy, textPx * 18, textPx * (2.2 + 1.6 * (rumours + 1)));

    /// <summary>Claude's check runs only: the picture scaled to w x h with a made-up rumour pop-up drawn on it, as brightness.</summary>
    static GrayImage PopUpOn(string file, int w, int h, double textPx, IReadOnlyList<string> rumours, double fx, double fy)
    {
        using var stream = File.OpenRead(file);
        BitmapSource src = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(src, new Rect(0, 0, w, h));
            var face = new Typeface(new FontFamily("Palatino Linotype"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var box = PopUpBox(w, h, textPx, rumours.Count, fx, fy);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xEE, 0x0C, 0x0A, 0x08)), new Pen(new SolidColorBrush(Color.FromRgb(0x6B, 0x5A, 0x3E)), 2), box);
            var lines = new List<string> { "Island Rumours" };
            lines.AddRange(rumours);
            for (var i = 0; i < lines.Count; i++)
            {
                var colour = i == 0 ? Color.FromRgb(0xD8, 0xC8, 0x9A) : Color.FromRgb(0xA8, 0xA0, 0x90);
                var line = new FormattedText(lines[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, textPx, new SolidColorBrush(colour), 1.0);
                dc.DrawText(line, new Point(box.X + textPx, box.Y + textPx + i * textPx * 1.6));
            }
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var gray = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
        var pixels = new byte[w * h];
        gray.CopyPixels(pixels, w, 0);
        return new GrayImage(pixels, w, h);
    }
}
