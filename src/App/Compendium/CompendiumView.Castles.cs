using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.CastleWar;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Castle war sub-tab. Dillon 12-20 00:59 UTC: "let's just start on the overlay in the map page. You can throw the map page in the compendium. And yeah,
/// just get going on it, and we'll do some revisions after we get a chance." 00:59: "I also want to see the relative strength of what I'm pathing towards, so
/// that I know what I'm doing." 00:3x: "I'm just trying to path towards things, but I can't actually see it. Like, I don't know what number any of these castles
/// are, what their name is."
/// The map: every castle of GGG's list on its square, x to the right and y up as his Atlas (his T157 checks: picture A), a circle in its faction's colour sized
/// by its commanders, a ring round it as full as GGG's relative strength, its number in it and its commanders under it; the links between castles (dashed
/// grey where two factions meet: the front). Drag to move, the wheel to zoom, a click picks a castle. On the right: the picked castle's card - its
/// commanders against his, how intact, who holds it, which way and how far from his castle, the way there along the links - and the nearest castles of the
/// other factions.
/// CLAUDE-CHOICE(castle-page-first-view): the first open shows the whole map; "Your castle" zooms to his | IMPLIES: he sees where the war is before his corner.
/// CLAUDE-CHOICE(castle-owner-shown): the picked castle's card names who holds it, as the game's own hover does (his 12-20 words named castles by their
/// holders) | IMPLIES: holders' names are shown in his app only - never logged, never in the app's copy of the list (data/castle-war), and Claude's check
/// pictures use a made-up list.
/// </summary>
public partial class CompendiumView
{
    int? _castlePick;
    double _cs = 24;          // dots per square
    Point _co;                // where square 0,0 is on the canvas
    bool _cPlaced;
    Point? _cDown;
    Point _cLast;
    bool _cDragged;
    DispatcherTimer? _castleTimer;
    readonly HashSet<int> _castleFound = [];
    readonly Canvas _cWorld = new() { IsHitTestVisible = false };
    readonly TranslateTransform _cPan = new();
    bool _castleHooked, _castleChecked;

    static readonly Brush GridFaint = Frozen(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF));
    static readonly Brush GridFive = Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    static readonly Brush FrontLink = Frozen(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
    static readonly Brush Gap = Frozen(Color.FromRgb(0x0A, 0x0B, 0x0F));
    static readonly Brush IntactRing = Frozen(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
    static readonly Brush IntactEmpty = Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
    static readonly Brush Picked = Frozen(Colors.White);
    static readonly Brush Route = Frozen(Color.FromRgb(0x6F, 0x7C, 0xFF));
    static readonly Brush Found = Frozen(Color.FromRgb(0xE7, 0xC5, 0x5B));
    static readonly Brush ScreenBox = Frozen(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    void CastlesShown()
    {
        if (!_castleHooked)
        {
            _castleHooked = true;
            CastleWarState.Changed += OnCastlesChanged;
            _cWorld.RenderTransform = _cPan;
            CastleCanvas.Children.Add(_cWorld);
        }
        SourceText.Text = "GGG's own list of the war's castles (web.poecdn.com)\nread when shown, and every 5 minutes while it is";
        _castleTimer ??= MakeCastleTimer();
        _castleTimer.Start();
        ShowCastleOverlayButton();
        DrawCastles();
        ShowCastleSide();
        _ = CastleWarState.RefreshAsync(force: false, CastleFixture());
        CastleCheck();
    }

    void CastlesHidden() => _castleTimer?.Stop();

    DispatcherTimer MakeCastleTimer()
    {
        // CLAUDE-CHOICE(castle-page-reread-5-min): every 5 minutes while the page is shown | IMPLIES: a page left open reads GGG's list 12 times an hour, one
        // small request each (about 60 KB); none while it is closed.
        var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        t.Tick += (_, _) => _ = CastleWarState.RefreshAsync(force: false, CastleFixture());
        return t;
    }

    /// <summary>POE2PT_CASTLES_FIXTURE, Claude's check runs only: a made-up list read in place of GGG's (no request).</summary>
    string? CastleFixture() => TestMode ? Environment.GetEnvironmentVariable("POE2PT_CASTLES_FIXTURE") : null;

    void OnCastlesChanged()
    {
        ShowCastleOverlayButton();
        if (_sub != Castles) return;
        DrawCastles();
        ShowCastleSide();
        CastleCheck();
    }

    void ShowCastleOverlayButton() =>
        CastleOverlayButton.Content = CastleWarState.Config.Overlay ? "Arrows over the Atlas: on" : "Arrows over the Atlas: off";

    // ---------- the map ----------

    Point AtOf(Castle c) => new(c.X * _cs, -c.Y * _cs); // in the world layer (its corner is square 0,0)

    double RadiusOf(Castle c) => CastleLook.Radius(c.Commanders) * Math.Clamp(_cs / 26, 0.75, 1.5);

    void PlaceCastleView(CastleMap map, Castle? centre)
    {
        var w = CastleCanvas.ActualWidth;
        var h = CastleCanvas.ActualHeight;
        if (w < 20 || h < 20 || map.Castles.Count == 0) return;
        if (centre is null)
        {
            double x0 = map.Castles.Min(c => c.X) - 1.5, x1 = map.Castles.Max(c => c.X) + 1.5, y0 = map.Castles.Min(c => c.Y) - 1.5, y1 = map.Castles.Max(c => c.Y) + 1.5;
            _cs = Math.Clamp(Math.Min(w / (x1 - x0), h / (y1 - y0)), 6, 140);
            _co = new Point(w / 2 - (x0 + x1) / 2 * _cs, h / 2 + (y0 + y1) / 2 * _cs);
        }
        else
        {
            _cs = Math.Max(_cs, 46);
            _co = new Point(w / 2 - centre.X * _cs, h / 2 + centre.Y * _cs);
        }
        _cPlaced = true;
    }

    void DrawCastles()
    {
        var map = CastleWarState.Map;
        CastleNote.Text = map is not null ? ""
            : CastleWarState.Reading ? "Reading GGG's list of the war's castles..."
            : CastleWarState.Error is { } error ? "GGG's list of castles was not read: " + error + "\nPress Read again in a moment."
            : "The castles show once GGG's list is read.";
        ShowCastleFoot(map);
        ShowCastleLegend(map);
        _cWorld.Children.Clear();
        if (map is null || CastleCanvas.ActualWidth < 20) return;
        if (!_cPlaced) PlaceCastleView(map, null);
        _cPan.X = _co.X;
        _cPan.Y = _co.Y;
        var cfg = CastleWarState.Config;
        var mine = cfg.MineOn(map);
        var pick = _castlePick is { } p ? map[p] : null;
        var target = cfg.Target is { } t ? map[t] : null;

        // The squares: a faint line between every two, a stronger one every 5 (a castle sits in the middle of its square).
        int gx0 = map.Castles.Min(c => c.X) - 2, gx1 = map.Castles.Max(c => c.X) + 2, gy0 = map.Castles.Min(c => c.Y) - 2, gy1 = map.Castles.Max(c => c.Y) + 2;
        if (_cs >= 9)
        {
            var faint = new StreamGeometry();
            var five = new StreamGeometry();
            using (var a = faint.Open())
            using (var b = five.Open())
            {
                for (var x = gx0; x <= gx1; x++)
                {
                    var ctx = x % 5 == 0 ? b : a;
                    ctx.BeginFigure(new Point((x - 0.5) * _cs, -(gy1 + 0.5) * _cs), false, false);
                    ctx.LineTo(new Point((x - 0.5) * _cs, -(gy0 - 0.5) * _cs), true, false);
                }
                for (var y = gy0; y <= gy1; y++)
                {
                    var ctx = y % 5 == 0 ? b : a;
                    ctx.BeginFigure(new Point((gx0 - 0.5) * _cs, -(y - 0.5) * _cs), false, false);
                    ctx.LineTo(new Point((gx1 + 0.5) * _cs, -(y - 0.5) * _cs), true, false);
                }
            }
            faint.Freeze();
            five.Freeze();
            _cWorld.Children.Add(new Path { Data = faint, Stroke = GridFaint, StrokeThickness = 1 });
            _cWorld.Children.Add(new Path { Data = five, Stroke = GridFive, StrokeThickness = 1 });
        }

        // The links: in the faction's colour between two of one faction, dashed grey where two factions meet.
        var byFaction = new Dictionary<string, StreamGeometry>();
        var front = new StreamGeometry();
        var fronts = front.Open();
        var opened = new Dictionary<string, StreamGeometryContext>();
        foreach (var a in map.Castles)
            foreach (var b in map.Neighbours(a))
            {
                if (b.Index < a.Index) continue;
                StreamGeometryContext ctx;
                if (a.Faction != b.Faction) ctx = fronts;
                else if (opened.TryGetValue(a.Faction, out var have)) ctx = have;
                else
                {
                    var g = byFaction[a.Faction] = new StreamGeometry();
                    ctx = opened[a.Faction] = g.Open();
                }
                ctx.BeginFigure(AtOf(a), false, false);
                ctx.LineTo(AtOf(b), true, false);
            }
        fronts.Close();
        foreach (var ctx in opened.Values) ctx.Close();
        foreach (var (faction, g) in byFaction) _cWorld.Children.Add(new Path { Data = g, Stroke = CastleLook.Faded(faction, 0x80), StrokeThickness = 1.6 });
        _cWorld.Children.Add(new Path { Data = front, Stroke = FrontLink, StrokeThickness = 1.4, StrokeDashArray = [4, 3] });

        // About one of his screens round his castle, at the Atlas's widest zoom (castle-square-default).
        if (mine is not null)
        {
            var across = 1 / (cfg.Square ?? CastleWarConfig.DefaultSquare);
            // CLAUDE-CHOICE(castle-screen-16-9): his screen taken as 16:9 | IMPLIES: on a wider screen the box is shorter than what he sees.
            var (bw, bh) = (across * _cs, across * 9 / 16 * _cs);
            var at = AtOf(mine);
            var box = new Rectangle { Width = bw, Height = bh, Stroke = ScreenBox, StrokeThickness = 1, StrokeDashArray = [6, 4], RadiusX = 4, RadiusY = 4 };
            Canvas.SetLeft(box, at.X - bw / 2);
            Canvas.SetTop(box, at.Y - bh / 2);
            _cWorld.Children.Add(box);
            if (_cs >= 28) // CLAUDE-CHOICE(castle-labels-from-28px): the whole map (about 20 px a square) left these labels on top of each other | IMPLIES: zoom in to read names
                AddText(_cWorld, "About one screen of your Atlas", at.X - bw / 2 + 6, at.Y - bh / 2 + 3, 10.5, FindBrush("OnSurfaceMuted"), TextAlignment.Left, 260);
        }

        // The way from his castle to the picked one (and to the one he is heading for).
        if (mine is not null && target is not null && target.Index != mine.Index && target.Index != pick?.Index)
            AddRoute(map, mine, target, 3, 0.55, [5, 3]);
        if (mine is not null && pick is not null && pick.Index != mine.Index)
            AddRoute(map, mine, pick, 4, 0.9, null);

        foreach (var c in map.Castles) AddCastleMark(c, mine, pick, target);
    }

    void AddRoute(CastleMap map, Castle from, Castle to, double thick, double opacity, DoubleCollection? dash)
    {
        if (map.Route(from.Index, to.Index) is not { Count: > 1 } way) return;
        var line = new Polyline { Stroke = Route, StrokeThickness = thick, Opacity = opacity, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        if (dash is not null) line.StrokeDashArray = dash;
        foreach (var c in way) line.Points.Add(AtOf(c));
        _cWorld.Children.Add(line);
    }

    void AddCastleMark(Castle c, Castle? mine, Castle? pick, Castle? target)
    {
        var at = AtOf(c);
        var mineHere = mine?.Index == c.Index;
        // CLAUDE-CHOICE(castle-yours-stands-out): his castle is never smaller than a circle its number fits in, with a gold ring of its own -
        // the check's picture showed it as a 7-pixel dot at 0 commanders. | IMPLIES: his castle is the easiest one to find on the map.
        var r = mineHere ? Math.Max(RadiusOf(c), 9) : RadiusOf(c);
        var cfg = CastleWarState.Config;
        if (mineHere) AddRing(at, r + 5.5, FindBrush("VerdictEven"), 2.5);
        if (_castleFound.Contains(c.Index)) AddRing(at, r + 6, Found, 2);
        if (target?.Index == c.Index) AddRing(at, r + 9, Route, 2.5, [3, 2]);
        if (pick?.Index == c.Index) AddRing(at, r + 6.5, Picked, 2);
        // The ring round it: as full as GGG's relative strength (HYPOTHESIS: how whole it is).
        AddRing(at, r + 3, IntactEmpty, 2);
        var share = Math.Clamp(c.Strength, 0, 1);
        if (share >= 0.999) AddRing(at, r + 3, IntactRing, 2);
        else if (share > 0.001) _cWorld.Children.Add(new Path { Data = Arc(at, r + 3, share), Stroke = IntactRing, StrokeThickness = 2 });
        var dot = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = CastleLook.BrushOf(c.Faction), Stroke = Gap, StrokeThickness = 1.5 };
        Canvas.SetLeft(dot, at.X - r);
        Canvas.SetTop(dot, at.Y - r);
        _cWorld.Children.Add(dot);
        var number = c.Index.ToString(CultureInfo.InvariantCulture);
        if (r >= 8) AddText(_cWorld, number, at.X - 20, at.Y - 7.5, 10.5, Gap, TextAlignment.Center, 40, FontWeights.Bold);
        else AddText(_cWorld, number, at.X + r + 4, at.Y - 7, 10, FindBrush("OnSurface"), TextAlignment.Left, 40, FontWeights.SemiBold);
        var name = cfg.NameOf(c.Index);
        var big = _cs >= 16 || mineHere || pick?.Index == c.Index;
        if (big) AddText(_cWorld, CastleLook.Count(c.Commanders), at.X - 40, at.Y + r + 4, 10, FindBrush("OnSurfaceMuted"), TextAlignment.Center, 80);
        if (name is not null && (_cs >= 28 || pick?.Index == c.Index) || mineHere)
            AddText(_cWorld, (mineHere ? "You: " : "") + (name ?? "#" + number), at.X - 90, at.Y - r - (mineHere ? 26 : 19), 11, FindBrush(mineHere ? "VerdictEven" : "OnSurface"), TextAlignment.Center, 180, FontWeights.SemiBold);
    }

    void AddRing(Point at, double radius, Brush brush, double thick, DoubleCollection? dash = null)
    {
        var ring = new Ellipse { Width = 2 * radius, Height = 2 * radius, Stroke = brush, StrokeThickness = thick };
        if (dash is not null) ring.StrokeDashArray = dash;
        Canvas.SetLeft(ring, at.X - radius);
        Canvas.SetTop(ring, at.Y - radius);
        _cWorld.Children.Add(ring);
    }

    /// <summary>An arc round a point from the top, clockwise, this share of the circle.</summary>
    static Geometry Arc(Point at, double radius, double share)
    {
        var angle = share * 2 * Math.PI;
        var start = new Point(at.X, at.Y - radius);
        var end = new Point(at.X + radius * Math.Sin(angle), at.Y - radius * Math.Cos(angle));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(radius, radius), 0, share > 0.5, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    static void AddText(Panel to, string text, double left, double top, double size, Brush ink, TextAlignment align, double width, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, Foreground = ink, TextAlignment = align, Width = width, FontWeight = weight ?? FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        Canvas.SetLeft(t, left);
        Canvas.SetTop(t, top);
        to.Children.Add(t);
    }

    Brush FindBrush(string key) => (Brush)FindResource(key);

    void ShowCastleFoot(CastleMap? map)
    {
        if (map is null) { CastleFoot.Text = ""; return; }
        var local = CultureInfo.CurrentCulture;
        var updated = map.Updated is { } u ? $"GGG's list updated {u.ToLocalTime().ToString("HH:mm", local)}" : "GGG's list";
        var read = map.FromCache ? $"the app's copy from {map.ReadAt.ToLocalTime().ToString("MM-dd HH:mm", local)} (GGG's list not read yet)" : $"read {map.ReadAt.ToLocalTime().ToString("HH:mm", local)}";
        var failed = CastleWarState.Error is { } e ? $" · the last read failed: {e}" : CastleWarState.Reading ? " · reading again..." : "";
        CastleFoot.Text = $"{updated} · {read} · {map.Castles.Count} castles{failed}. Squares as your Atlas shows them: right is right, up is up. " +
                          "The circle grows with the castle's commanders (the number under it); the ring round it is GGG's relative strength. Drag to move, the wheel to zoom, click a castle.";
    }

    void ShowCastleLegend(CastleMap? map)
    {
        CastleLegend.Children.Clear();
        CastleLegend.Children.Add(new TextBlock { Text = "CASTLE WAR", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        if (map is null) return;
        foreach (var g in map.Castles.GroupBy(c => c.Faction).OrderBy(g => g.Key == "Ezomyte" ? 0 : g.Key == "Maraketh" ? 1 : g.Key == "Karui" ? 2 : 3))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = CastleLook.BrushOf(g.Key), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = $"{g.Key} {g.Count()}", Style = (Style)FindResource("SmallText"), VerticalAlignment = VerticalAlignment.Center });
            row.ToolTip = $"{g.Key}: {g.Count()} castles, {CastleLook.Count(g.Sum(c => c.Commanders))} commanders";
            CastleLegend.Children.Add(row);
        }
    }

    // ---------- moving, zooming, picking ----------

    void CastleCanvas_Down(object sender, MouseButtonEventArgs e)
    {
        _cDown = _cLast = e.GetPosition(CastleCanvas);
        _cDragged = false;
        CastleCanvas.CaptureMouse();
    }

    void CastleCanvas_Move(object sender, MouseEventArgs e)
    {
        if (_cDown is not { } down || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(CastleCanvas);
        if (!_cDragged && (p - down).Length < 4) return;
        _cDragged = true;
        _co += p - _cLast;
        _cLast = p;
        (_cPan.X, _cPan.Y) = (_co.X, _co.Y);
    }

    void CastleCanvas_Up(object sender, MouseButtonEventArgs e)
    {
        CastleCanvas.ReleaseMouseCapture();
        if (_cDown is { } down && !_cDragged) PickCastleAt(down);
        _cDown = null;
    }

    void CastleCanvas_Wheel(object sender, MouseWheelEventArgs e)
    {
        var p = e.GetPosition(CastleCanvas);
        var to = Math.Clamp(_cs * (e.Delta > 0 ? 1.2 : 1 / 1.2), 6, 140);
        var f = to / _cs;
        _co = new Point(p.X - (p.X - _co.X) * f, p.Y - (p.Y - _co.Y) * f);
        _cs = to;
        _cPlaced = true;
        DrawCastles();
        e.Handled = true;
    }

    void CastleCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_sub != Castles) return;
        if (!_cPlaced && CastleWarState.Map is { } map) PlaceCastleView(map, null);
        DrawCastles();
        CastleCheck();
    }

    void PickCastleAt(Point onCanvas)
    {
        if (CastleWarState.Map is not { } map) return;
        var q = onCanvas - _co;
        Castle? best = null;
        var bestD = double.MaxValue;
        foreach (var c in map.Castles)
        {
            var d = (new Point(q.X, q.Y) - AtOf(c)).Length;
            if (d < bestD && d <= RadiusOf(c) + 8) (best, bestD) = (c, d);
        }
        PickCastle(best?.Index);
    }

    void PickCastle(int? index)
    {
        _castlePick = index;
        DrawCastles();
        ShowCastleSide();
    }

    void CastleFit_Click(object sender, RoutedEventArgs e)
    {
        if (CastleWarState.Map is not { } map) return;
        PlaceCastleView(map, null);
        DrawCastles();
    }

    void CastleCentre_Click(object sender, RoutedEventArgs e)
    {
        if (CastleWarState.Map is not { } map) return;
        var at = CastleWarState.Config.MineOn(map) ?? (_castlePick is { } p ? map[p] : null);
        if (at is null) { CastleNote.Text = "No castle of yours is known yet: click yours on the map, then \"This is my castle\"."; return; }
        PlaceCastleView(map, at);
        DrawCastles();
    }

    void CastleRefresh_Click(object sender, RoutedEventArgs e) => _ = CastleWarState.RefreshAsync(force: true, CastleFixture());

    void CastleOverlay_Click(object sender, RoutedEventArgs e)
    {
        var cfg = CastleWarState.Config;
        cfg.Overlay = !cfg.Overlay;
        if (TestMode) CastleWarState.ChangedOnly(); // a check run writes and starts nothing
        else
        {
            CastleWarState.Save();
            (Window.GetWindow(this) as MainWindow)?.CastleOverlaySwitch(cfg.Overlay);
        }
        ShowCastleOverlayButton();
    }

    void ApplyCastleSearch()
    {
        _castleFound.Clear();
        var words = SearchWords(Castles);
        if (CastleWarState.Map is { } map && words.Length > 0)
        {
            var cfg = CastleWarState.Config;
            foreach (var c in map.Castles)
            {
                var text = $"#{c.Index} {c.Index} {cfg.NameOf(c.Index)} {c.Faction} {c.Owner}".ToLowerInvariant();
                if (words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase))) _castleFound.Add(c.Index);
            }
            if (_castleFound.Count > 0)
            {
                var first = map.Castles.Where(c => _castleFound.Contains(c.Index)).OrderBy(c => c.Index).First();
                _castlePick = first.Index;
            }
        }
        DrawCastles();
        ShowCastleSide();
    }

    // ---------- the card on the right ----------

    void ShowCastleSide()
    {
        var side = CastleSide;
        side.Children.Clear();
        var map = CastleWarState.Map;
        if (map is null) { side.Children.Add(Muted("The castles show here once GGG's list is read.")); return; }
        var cfg = CastleWarState.Config;
        var mine = cfg.MineOn(map);
        var c = _castlePick is { } p ? map[p] : mine;
        if (c is null)
        {
            side.Children.Add(Label("PICK A CASTLE"));
            side.Children.Add(Muted("Click a castle on the map. On yours, press \"This is my castle\": the way to other castles, and the arrows over the Atlas, start from it." +
                                    (map.His.Any() ? "" : " (No castle is held by the account name in Settings.)")));
        }
        else CastleCard(side, map, c, mine, cfg);
        Nearest(side, map, mine ?? c, cfg);
    }

    void CastleCard(StackPanel side, CastleMap map, Castle c, Castle? mine, CastleWarConfig cfg)
    {
        var isMine = mine?.Index == c.Index;
        side.Children.Add(Label(isMine ? "YOUR CASTLE" : "CASTLE"));
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        head.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = CastleLook.BrushOf(c.Faction), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        var name = cfg.NameOf(c.Index);
        head.Children.Add(new TextBlock { Text = $"#{c.Index}  {name ?? "Name not known yet"}", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = FindBrush(name is null ? "OnSurfaceMuted" : "OnSurface"), TextWrapping = TextWrapping.Wrap });
        side.Children.Add(head);
        var what = c.Faction + (c.Yours ? " · held by you" : "") + (map.FrontLine(c) ? " · on the front: linked to another faction" : "");
        side.Children.Add(Muted(what, new Thickness(20, 0, 0, 10)));

        // The two numbers he asked for: how many hold it, and how intact it is.
        var nums = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        nums.ColumnDefinitions.Add(new ColumnDefinition());
        nums.ColumnDefinitions.Add(new ColumnDefinition());
        var them = Figure("Commanders", CastleLook.Count(c.Commanders),
            mine is null || isMine ? "the castle's defenders" : $"yours has {CastleLook.Count(mine.Commanders)}" + (mine.Commanders > 0 ? $" · {c.Commanders / (double)mine.Commanders:0.#}x yours" : ""));
        var whole = Figure("Intact", CastleLook.Intact(c.Strength), "GGG's relative strength");
        whole.ToolTip = CastleLook.IntactTip;
        Grid.SetColumn(whole, 1);
        nums.Children.Add(them);
        nums.Children.Add(whole);
        side.Children.Add(nums);
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 0, 0, 12), ToolTip = CastleLook.IntactTip };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = IntactEmpty });
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = CastleLook.BrushOf(c.Faction), HorizontalAlignment = HorizontalAlignment.Left });
        bar.SizeChanged += (_, e) => ((Border)bar.Children[1]).Width = e.NewSize.Width * Math.Clamp(c.Strength, 0, 1);
        side.Children.Add(bar);

        if (c.Owner is { Length: > 0 } owner) side.Children.Add(Line("Held by", owner));
        if (c.Captured is { } taken) side.Children.Add(Line("Taken", taken.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.CurrentCulture)));
        if (c.Flags.Count > 0) side.Children.Add(Line("Now", string.Join(", ", c.Flags.Select(CastleLook.FlagText))));
        if (mine is not null && !isMine)
        {
            var squares = CastleMap.Squares(mine, c);
            var screens = squares * (cfg.Square ?? CastleWarConfig.DefaultSquare);
            side.Children.Add(Line("From yours", $"{CastleMap.Direction(mine, c)} · {squares:0.0} squares, about {screens:0.#} of your screens across"));
            if (map.Route(mine.Index, c.Index) is { Count: > 1 } way)
            {
                side.Children.Add(Line("The way", $"{way.Count - 1} {(way.Count == 2 ? "link" : "links")} along the map's lines"));
                var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
                foreach (var (hop, i) in way.Select((h, i) => (h, i)))
                {
                    if (i > 0) chips.Children.Add(new TextBlock { Text = "›", Foreground = FindBrush("OnSurfaceFaint"), Margin = new Thickness(3, 3, 3, 0) });
                    chips.Children.Add(Chip(hop, i == 0 ? "you" : CastleLook.Count(hop.Commanders)));
                }
                side.Children.Add(chips);
                if (way.Skip(1).MaxBy(h => h.Commanders) is { } strongest && way.Count > 2)
                    side.Children.Add(Muted($"The most commanders on the way: #{strongest.Index} with {CastleLook.Count(strongest.Commanders)}.", new Thickness(0, 0, 0, 6)));
            }
            else side.Children.Add(Line("The way", "no links join it to yours"));
        }
        var links = map.Neighbours(c).ToList();
        if (links.Count > 0)
        {
            side.Children.Add(Muted("Linked to", new Thickness(0, 4, 0, 2)));
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var n in links) chips.Children.Add(Chip(n, CastleLook.Count(n.Commanders)));
            side.Children.Add(chips);
        }

        // What he can do with it.
        var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        if (!isMine) buttons.Children.Add(SmallButton("This is my castle", () => { cfg.Mine = c.Index; SaveCastles(); }));
        var heading = cfg.Target == c.Index;
        if (!isMine)
            buttons.Children.Add(SmallButton(heading ? "Stop heading for it" : "Head for it", () => { cfg.Target = heading ? null : c.Index; SaveCastles(); },
                "The arrows over the Atlas point to it, and the map draws the way there"));
        side.Children.Add(buttons);
        var nameRow = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var box = new TextBox { Text = cfg.Names.GetValueOrDefault(c.Index) ?? name ?? "", Padding = new Thickness(10, 5, 10, 5), ToolTip = "The name the game shows for this castle" };
        var save = SmallButton("Save name", () =>
        {
            var typed = box.Text.Trim();
            if (typed.Length == 0 || typed == CastleNames.Seen.GetValueOrDefault(c.Index)) cfg.Names.Remove(c.Index);
            else cfg.Names[c.Index] = typed;
            SaveCastles();
        });
        save.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(save, Dock.Right);
        nameRow.Children.Add(save);
        nameRow.Children.Add(box);
        side.Children.Add(nameRow);
    }

    /// <summary>
    /// The castles of the other factions nearest to his (or to the picked one when his is not known), the shortest way along the links first.
    /// CLAUDE-CHOICE(castle-nearest-8): eight, by the squares along the links | IMPLIES: a castle close in a straight line but far along the links comes later.
    /// </summary>
    void Nearest(StackPanel side, CastleMap map, Castle? from, CastleWarConfig cfg)
    {
        if (from is null) return;
        side.Children.Add(Label("NEAREST CASTLES OF THE OTHER FACTIONS"));
        var near = map.Castles.Where(c => c.Faction != from.Faction)
            .Select(c => (c, Way: map.Route(from.Index, c.Index)))
            .Select(x => (x.c, Squares: x.Way is { Count: > 1 } w ? w.Zip(w.Skip(1), CastleMap.Squares).Sum() : 999 + CastleMap.Squares(from, x.c), Links: x.Way?.Count - 1))
            .OrderBy(x => x.Squares).Take(8).ToList();
        if (near.Count == 0) { side.Children.Add(Muted("None.")); return; }
        foreach (var (c, _, links) in near)
        {
            var row = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand };
            var g = new DockPanel();
            var right = new TextBlock { Text = $"{CastleLook.Count(c.Commanders)} · {CastleLook.Intact(c.Strength)}", Foreground = FindBrush("OnSurface"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            g.Children.Add(right);
            g.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = CastleLook.BrushOf(c.Faction), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = $"#{c.Index}  {cfg.NameOf(c.Index) ?? c.Faction}", Foreground = FindBrush("OnSurface"), TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = $"{CastleMap.Direction(from, c)} · {(links is { } l ? $"{l} {(l == 1 ? "link" : "links")}" : "not linked")}", FontSize = 11, Foreground = FindBrush("OnSurfaceMuted") });
            g.Children.Add(text);
            row.Content = g;
            row.ToolTip = $"#{c.Index} {c.Faction}: {CastleLook.Count(c.Commanders)} commanders, {CastleLook.Intact(c.Strength)} intact";
            var index = c.Index;
            row.Click += (_, _) => PickCastle(index);
            side.Children.Add(row);
        }
    }

    void SaveCastles()
    {
        if (TestMode) CastleWarState.ChangedOnly();
        else CastleWarState.Save();
    }

    Border Chip(Castle c, string sub)
    {
        var b = new Border { CornerRadius = new CornerRadius(8), Background = FindBrush("Glass"), BorderBrush = CastleLook.Faded(c.Faction, 0x90), BorderThickness = new Thickness(1), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand };
        b.Child = new TextBlock { Text = $"#{c.Index} · {sub}", FontSize = 11.5, Foreground = FindBrush("OnSurface") };
        b.ToolTip = $"#{c.Index} {CastleWarState.Config.NameOf(c.Index) ?? ""} {c.Faction}: {CastleLook.Count(c.Commanders)} commanders, {CastleLook.Intact(c.Strength)} intact";
        var index = c.Index;
        b.MouseLeftButtonUp += (_, _) => PickCastle(index);
        return b;
    }

    StackPanel Figure(string label, string value, string sub)
    {
        var s = new StackPanel();
        s.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("SmallText") });
        s.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = FindBrush("OnSurface") });
        s.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = FindBrush("OnSurfaceMuted"), TextWrapping = TextWrapping.Wrap });
        return s;
    }

    DockPanel Line(string label, string value)
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var l = new TextBlock { Text = label, Width = 92, Foreground = FindBrush("OnSurfaceMuted"), FontSize = 12.5 };
        d.Children.Add(l);
        d.Children.Add(new TextBlock { Text = value, Foreground = FindBrush("OnSurface"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
        return d;
    }

    TextBlock Label(string text) => new() { Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 4, 0, 8) };

    TextBlock Muted(string text, Thickness? margin = null) =>
        new() { Text = text, Foreground = FindBrush("OnSurfaceMuted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0, 0, 0, 8) };

    Button SmallButton(string text, Action click, string? tip = null)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("CompactButton"), Margin = new Thickness(0, 0, 8, 6), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    // ---------- Claude's check runs ----------

    /// <summary>
    /// POE2PT_CASTLES_CHECK, Claude's check runs only (TestMode), with POE2PT_CASTLES_FIXTURE (a made-up list): "mine=26;pick=2;target=75;view=mine;
    /// search=garukhan;overlay=C:\...\png" - his castle, the castle picked, the one headed for, the view (fit or mine), a search, and the arrows over the
    /// Atlas drawn into a picture of a made-up 2560 x 1440 game with his castle in the middle. Nothing is saved; no window is put over the screen.
    /// </summary>
    void CastleCheck()
    {
        if (!TestMode || _castleChecked || CastleWarState.Map is not { } map || CastleCanvas.ActualWidth < 20) return;
        if (Environment.GetEnvironmentVariable("POE2PT_CASTLES_CHECK") is not { Length: > 0 } request) return;
        _castleChecked = true;
        var cfg = CastleWarState.Config;
        string? overlayPicture = null;
        string? chooserPicture = null;
        string? sight = null;
        foreach (var part in request.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.IndexOf('=');
            var (key, value) = at > 0 ? (part[..at].ToLowerInvariant(), part[(at + 1)..]) : (part.ToLowerInvariant(), "");
            int? n = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
            switch (key)
            {
                case "mine": cfg.Mine = n; break;
                case "pick": _castlePick = n; break;
                case "target": cfg.Target = n; break;
                case "view": if (value == "mine" && cfg.MineOn(map) is { } m) PlaceCastleView(map, m); else PlaceCastleView(map, null); break;
                case "zoom": if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z)) _cs = z; break;
                case "search": _searches[Castles] = value; _settingSearch = true; SearchBox.Text = value; _settingSearch = false; break;
                case "overlay": overlayPicture = value; break;
                case "chooser": chooserPicture = value; break;
                case "sight": sight = value; break;
            }
        }
        if (_searches.GetValueOrDefault(Castles) is { Length: > 0 }) ApplyCastleSearch();
        DrawCastles();
        ShowCastleSide();
        var mine = cfg.MineOn(map);
        Log.Info($"Castle war check: {map.Castles.Count} castles, his {mine?.Index.ToString(CultureInfo.InvariantCulture) ?? "none"}, picked {_castlePick?.ToString(CultureInfo.InvariantCulture) ?? "none"}, " +
                 $"heading {cfg.Target?.ToString(CultureInfo.InvariantCulture) ?? "none"}, found {_castleFound.Count}, the way: " +
                 (mine is not null && _castlePick is { } pk && map.Route(mine.Index, pk) is { } way ? string.Join(" > ", way.Select(w => w.Index)) : "none"));
        if (overlayPicture is { Length: > 0 } && mine is not null)
        {
            var size = new Size(2560, 1440);
            var at = new Point(size.Width / 2, size.Height / 2);
            var drawn = CastleOverlayArt.RenderCheck(overlayPicture, size, map, mine, at, CastleWarConfig.DefaultSquare * size.Width, cfg.Target, cfg.NameOf);
            Log.Info($"Castle war check: the arrows over the Atlas drawn into {System.IO.Path.GetFileName(overlayPicture)}: {drawn}");
        }
        if (sight is { Length: > 0 }) foreach (var one in sight.Split('|')) SightCheck(one);
        if (chooserPicture is { Length: > 0 })
        {
            // The list "Mark your castle" opens when no castle is set, then the line after picking #26 (round 84).
            var choices = map.Castles.Where(c => cfg.NameOf(c.Index) is not null).OrderBy(c => c.Index).Select(c => (c.Index, $"#{c.Index} {cfg.NameOf(c.Index)}")).ToList();
            string? Line(int i) => map[i] is { } c ? $"Now click the middle of #{c.Index} {cfg.NameOf(c.Index) ?? c.Faction} on the Atlas. Esc or a right click stops." : null;
            var size = new Size(2560, 1440);
            CastlePick.RenderCheck(chooserPicture, size, choices, Line, null);
            var after = System.IO.Path.ChangeExtension(chooserPicture, null) + "_chosen.png";
            CastlePick.RenderCheck(after, size, choices, Line, 26);
            Log.Info($"Castle war check: the pick list drawn into {System.IO.Path.GetFileName(chooserPicture)} ({choices.Count} named castles) and after picking #26 into {System.IO.Path.GetFileName(after)}; #120 typed: {(Line(120) is null ? "refused" : "taken")}");
        }
    }

    /// <summary>
    /// Claude's check runs only (TestMode): "sight=A,B,x,y,side,scaleB[,nearX,nearY,near]" - a piece of picture A (side x side round x,y) looked for in picture
    /// B, B first scaled by scaleB (his screenshots came at two sizes). Logs where it was found, how alike, the best other place and the time taken.
    /// "row,A,B,scaleB": the Atlas's row of tabs from A looked for in B. "store,A": the overlay's kept picture written and read back (round 86).
    /// </summary>
    static void SightCheck(string request)
    {
        var p = request.Split(',');
        static PoE2PriceTool.Stash.GrayImage Load(string file, double scale)
        {
            using var stream = System.IO.File.OpenRead(file);
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            System.Windows.Media.Imaging.BitmapSource src = frame;
            if (Math.Abs(scale - 1) > 1e-6) src = new System.Windows.Media.Imaging.TransformedBitmap(src, new ScaleTransform(scale, scale));
            var gray = new System.Windows.Media.Imaging.FormatConvertedBitmap(src, PixelFormats.Gray8, null, 0);
            var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
            gray.CopyPixels(pixels, gray.PixelWidth, 0);
            return new PoE2PriceTool.Stash.GrayImage(pixels, gray.PixelWidth, gray.PixelHeight);
        }
        try
        {
            double D(int i) => double.Parse(p[i], CultureInfo.InvariantCulture);
            if (p[0] == "store")
            {
                // "store,A": the castle's picture and the tabs from picture A kept the way the overlay keeps them (the check's own data folder), read back.
                var whole = Load(p[1], 1);
                var r = CastleSight.AtlasRow(whole.Width, whole.Height);
                var kept = new PoE2PriceTool.App.Overlay.CastleMarkStore.Kept(26, whole.Width, whole.Height, CastleSight.Cut(whole, 910, 540, 168)!, CastleSight.CutRect(whole, r.X, r.Y, r.W, r.H)!);
                PoE2PriceTool.App.Overlay.CastleMarkStore.Save(kept);
                var back = PoE2PriceTool.App.Overlay.CastleMarkStore.Load();
                var same = back is not null && back.Index == 26 && back.GameWidth == whole.Width && back.GameHeight == whole.Height
                           && back.Patch.Pixels.AsSpan().SequenceEqual(kept.Patch.Pixels) && back.Row.Pixels.AsSpan().SequenceEqual(kept.Row.Pixels)
                           && back.Patch.Width == kept.Patch.Width && back.Row.Width == kept.Row.Width;
                PoE2PriceTool.App.Overlay.CastleMarkStore.Forget();
                Log.Info($"Castle sight check: the picture kept and read back the same: {same} ({kept.Patch.Width}x{kept.Patch.Height} and {kept.Row.Width}x{kept.Row.Height}); after Forget: {(PoE2PriceTool.App.Overlay.CastleMarkStore.Load() is null ? "gone" : "still there")}");
                return;
            }
            if (p[0] == "row")
            {
                // "row,A,B,scaleB": the Atlas's row of tabs from picture A (the whole game) looked for in picture B (round 86's Atlas look).
                var whole = Load(p[1], 1);
                var other = Load(p[2], D(3));
                var r = CastleSight.AtlasRow(whole.Width, whole.Height);
                var row = CastleSight.CutRect(whole, r.X, r.Y, r.W, r.H);
                if (row is null) { Log.Info("Castle sight check: the row does not fit in picture A"); return; }
                var t = System.Diagnostics.Stopwatch.StartNew();
                var f = CastleSight.Find(other, row);
                Log.Info(f is { } g
                    ? $"Castle sight check: the tabs of {System.IO.Path.GetFileName(p[1])} ({r.W}x{r.H} at {r.X},{r.Y}) in {System.IO.Path.GetFileName(p[2])} x{D(3)}: best at {g.X:0},{g.Y:0}, alike {g.Score:0.000} (coarse {g.Coarse:0.000}), counted as the Atlas: {g.Score >= CastleSight.AtlasAlike}, {t.Elapsed.TotalMilliseconds:0.0} ms"
                    : $"Castle sight check: the tabs not looked for in {System.IO.Path.GetFileName(p[2])}");
                return;
            }
            var a = Load(p[0], 1);
            var b = Load(p[1], D(5));
            var patch = CastleSight.Cut(a, (int)D(2), (int)D(3), (int)D(4));
            if (patch is null) { Log.Info("Castle sight check: the piece does not fit in picture A"); return; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var edges = p.Length is 7 or 10 && p[^1] == "edges";
            var seen = p.Length >= 9 ? CastleSight.Find(b, patch, D(6), D(7), D(8), edges) : CastleSight.Find(b, patch, edges: edges);
            var ms = clock.Elapsed.TotalMilliseconds;
            Log.Info(seen is { } s
                ? $"Castle sight check: A {a.Width}x{a.Height}, B {b.Width}x{b.Height}, {(edges ? "edges, " : "")}piece {patch.Width} round {D(2)},{D(3)}: found at {s.X:0},{s.Y:0}, alike {s.Score:0.000} (coarse {s.Coarse:0.000}, best other place {s.Next:0.000}), believed near: {CastleSight.NearOk(s)} (moves the marks: {CastleSight.NearSure(s)}), anywhere: {CastleSight.AnyOk(s)}, {ms:0.0} ms"
                : $"Castle sight check: not found ({ms:0.0} ms)");
        }
        catch (Exception e) { Log.Info("Castle sight check failed: " + e.Message); }
    }
}
