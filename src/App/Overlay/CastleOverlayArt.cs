using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PoE2PriceTool.CastleWar;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// What the arrows over the Atlas draw (Dillon 12-20 00:54 UTC: "is there an overlay in game that you can put in there to like direct me towards where the
/// other keeps should be?"; 00:3x: "I'm just trying to path towards things, but I can't actually see it ... So kind of just expanding into black"; 00:59: "I
/// also want to see the relative strength of what I'm pathing towards"). From his castle's place on the screen and the size of one square:
/// - a ring and a label on every castle that lies on the screen, even in the black - its number, its name when known, its commanders and how intact it is;
/// - at the screen's edge, an arrow to each castle near but off the screen, with its number, commanders and how far it is;
/// - the castle he is heading for: a bigger arrow in the app's accent colour, and the way there along the links drawn across the screen.
/// CLAUDE-CHOICE(castle-overlay-ring-size): a ring 0.13 of a square across its radius | IMPLIES: HYPOTHESIS that the game's castle picture is about a quarter
/// of a square wide; he says if the rings are too big or small.
/// CLAUDE-CHOICE(castle-overlay-arrows-near): arrows to castles within 9 squares of the screen's middle, at most 14, his castle and his heading always |
/// IMPLIES: castles far across the map get no arrow until he moves toward them; the Compendium page shows them all.
/// Sizes are dots of a game 1440 high, scaled with the game's height (as the other overlays).
/// </summary>
public static class CastleOverlayArt
{
    static readonly Brush Pane = Frozen(Color.FromArgb(0xE0, 0x0E, 0x0F, 0x14));
    static readonly Brush Rim = Frozen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    static readonly Brush Ink = Frozen(Color.FromRgb(0xEC, 0xED, 0xF2));
    static readonly Brush Muted = Frozen(Color.FromRgb(0x9A, 0x9D, 0xAB));
    static readonly Brush Accent = Frozen(Color.FromRgb(0x6F, 0x7C, 0xFF));
    static readonly Brush Dark = Frozen(Color.FromArgb(0xC0, 0x00, 0x00, 0x00));
    static readonly Brush YouInk = Frozen(Color.FromRgb(0xE7, 0xC5, 0x5B));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Draws the marks into the canvas (its size: the game's picture, in its own units). anchor: his castle's middle there; square: one Atlas square
    /// there. Returns how many castles got a mark on the screen and how many an arrow.</summary>
    public static (int OnScreen, int Arrows) Draw(Canvas canvas, Size size, CastleMap map, Castle mine, Point anchor, double square, int? target, Func<int, string?> nameOf)
    {
        canvas.Children.Clear();
        if (square <= 0 || size.Width <= 0 || size.Height <= 0) return (0, 0);
        var u = size.Height / 1440.0;
        Point At(Castle c) => new(anchor.X + (c.X - mine.X) * square, anchor.Y - (c.Y - mine.Y) * square);
        var view = new Rect(size);
        var middle = new Point(size.Width / 2, size.Height / 2);
        var (mx, my) = (mine.X + (middle.X - anchor.X) / square, mine.Y - (middle.Y - anchor.Y) / square); // the square under the screen's middle
        var heading = target is { } t && t != mine.Index ? map[t] : null;
        // Dillon 12-20 (round 84 in game): "It's a bit overwhelming because there's so many like dots on the map ... if I mark a castle as heading for it,
        // can we only show that one? That way I'm not, like, seeing a billion things on screen?"
        // CLAUDE-CHOICE(castle-heading-only-nothing-else): while he heads for a castle only that castle is drawn - its ring and label on the screen, or its
        // arrow at the edge - not his own castle's ring nor the dashed way there | IMPLIES: to see them all again, "Stop heading for it" on the page.
        var only = heading is not null;

        // The way to his heading, along the links, across the screen (only when everything is shown).
        if (!only && heading is not null && map.Route(mine.Index, heading.Index) is { Count: > 1 } way)
        {
            var line = new Polyline { Stroke = Accent, StrokeThickness = 4 * u, Opacity = 0.8, StrokeLineJoin = PenLineJoin.Round, StrokeDashArray = [3, 2] };
            foreach (var c in way) line.Points.Add(At(c));
            canvas.Children.Add(line);
        }

        // The castles on the screen.
        var onScreen = 0;
        var ring = 0.13 * square;
        foreach (var c in map.Castles)
        {
            if (only && c.Index != heading!.Index) continue;
            var p = At(c);
            if (!view.Contains(p)) continue;
            onScreen++;
            var isMine = c.Index == mine.Index;
            var isHeading = c.Index == heading?.Index;
            AddCircle(canvas, p, ring + 2 * u, Dark, 7 * u);
            AddCircle(canvas, p, ring, isMine ? YouInk : isHeading ? Accent : CastleLook.BrushOf(c.Faction), (isHeading ? 5 : 3.5) * u);
            var name = nameOf(c.Index);
            var title = isMine ? $"YOU · #{c.Index}{(name is null ? "" : " " + name)}" : $"#{c.Index} {name ?? c.Faction}";
            var sub = $"{CastleLook.Count(c.Commanders)} commanders · {CastleLook.Intact(c.Strength)}" + (isMine ? "" : $" · {c.Faction}");
            var pill = Pill(title, sub, isMine ? YouInk : isHeading ? Accent : CastleLook.BrushOf(c.Faction), u);
            Place(canvas, pill, new Point(p.X, p.Y + ring + 8 * u), u, centreTop: true);
        }

        // Arrows at the edge to the castles near but off the screen.
        var edge = new Rect(view.X + 60 * u, view.Y + 60 * u, Math.Max(1, view.Width - 120 * u), Math.Max(1, view.Height - 120 * u));
        var near = map.Castles
            .Where(c => !view.Contains(At(c)))
            .Select(c => (c, Squares: Math.Sqrt((c.X - mx) * (c.X - mx) + (c.Y - my) * (c.Y - my))))
            .Where(x => only ? x.c.Index == heading!.Index : x.c.Index == mine.Index || x.Squares <= 9)
            .OrderBy(x => x.c.Index == heading?.Index ? -2 : x.c.Index == mine.Index ? -1 : x.Squares)
            .Take(14).ToList();
        var taken = new List<Rect>();
        foreach (var (c, squares) in near)
        {
            var p = At(c);
            var dir = p - middle;
            if (dir.Length < 1e-6) continue;
            var tx = dir.X > 0 ? (edge.Right - middle.X) / dir.X : dir.X < 0 ? (edge.Left - middle.X) / dir.X : double.MaxValue;
            var ty = dir.Y > 0 ? (edge.Bottom - middle.Y) / dir.Y : dir.Y < 0 ? (edge.Top - middle.Y) / dir.Y : double.MaxValue;
            var e = middle + dir * Math.Min(tx, ty);
            var n = dir / dir.Length;
            var across = new Vector(-n.Y, n.X);
            var isHeading = c.Index == heading?.Index;
            var isMine = c.Index == mine.Index;
            var big = isHeading ? 1.6 : 1.0;
            var fill = isHeading ? Accent : isMine ? YouInk : CastleLook.BrushOf(c.Faction);
            var arrow = new Polygon
            {
                Points = [e + n * 22 * u * big, e - n * 8 * u * big + across * 13 * u * big, e - n * 8 * u * big - across * 13 * u * big],
                Fill = fill, Stroke = Dark, StrokeThickness = 2 * u, StrokeLineJoin = PenLineJoin.Round,
            };
            canvas.Children.Add(arrow);
            var name = nameOf(c.Index);
            var title = isMine ? $"YOU · #{c.Index}" : isHeading ? $"Heading: #{c.Index} {name ?? c.Faction}" : $"#{c.Index} {name ?? c.Faction}";
            var sub = $"{CastleLook.Count(c.Commanders)} commanders · {CastleLook.Intact(c.Strength)} · {squares:0.#} sq";
            var pill = Pill(title, sub, fill, u);
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var w = pill.DesiredSize.Width;
            var h = pill.DesiredSize.Height;
            var at = e - n * (34 * u * big + Math.Abs(n.X) * w / 2 + Math.Abs(n.Y) * h / 2);
            // Labels that would lie on one another are moved along the edge.
            var box = new Rect(at.X - w / 2, at.Y - h / 2, w, h);
            for (var i = 1; i <= 6 && taken.Any(r => r.IntersectsWith(box)); i++)
            {
                var step = across * (h + 6 * u) * (i % 2 == 1 ? (i + 1) / 2 : -(i / 2));
                box = new Rect(at.X + step.X - w / 2, at.Y + step.Y - h / 2, w, h);
            }
            taken.Add(box);
            Canvas.SetLeft(pill, box.X);
            Canvas.SetTop(pill, box.Y);
            canvas.Children.Add(pill);
        }
        return (onScreen, near.Count);
    }

    static void AddCircle(Canvas canvas, Point at, double radius, Brush stroke, double thick)
    {
        var e = new Ellipse { Width = 2 * radius, Height = 2 * radius, Stroke = stroke, StrokeThickness = thick };
        Canvas.SetLeft(e, at.X - radius);
        Canvas.SetTop(e, at.Y - radius);
        canvas.Children.Add(e);
    }

    static Border Pill(string title, string sub, Brush mark, double u)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontSize = 15 * u, FontWeight = FontWeights.SemiBold, Foreground = Ink });
        text.Children.Add(new TextBlock { Text = sub, FontSize = 12.5 * u, Foreground = Muted });
        var row = new DockPanel();
        var dot = new Ellipse { Width = 9 * u, Height = 9 * u, Fill = mark, Margin = new Thickness(0, 0, 7 * u, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(text);
        return new Border { Background = Pane, BorderBrush = Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8 * u), Padding = new Thickness(9 * u, 4 * u, 10 * u, 5 * u), Child = row };
    }

    static void Place(Canvas canvas, Border pill, Point at, double u, bool centreTop)
    {
        pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(pill, at.X - pill.DesiredSize.Width / 2);
        Canvas.SetTop(pill, centreTop ? at.Y : at.Y - pill.DesiredSize.Height / 2);
        canvas.Children.Add(pill);
    }

    /// <summary>Claude's check runs only (CompendiumView.Castles.cs, POE2PT_CASTLES_CHECK overlay=): the marks over a made-up dark game picture, grey diamonds
    /// standing for the game's own castles, written as a PNG. No window is shown.</summary>
    public static string RenderCheck(string file, Size size, CastleMap map, Castle mine, Point anchor, double square, int? target, Func<int, string?> nameOf)
    {
        var root = new Grid { Width = size.Width, Height = size.Height, Background = Frozen(Color.FromRgb(0x12, 0x10, 0x0E)) };
        if (Application.Current?.TryFindResource("AppFont") is FontFamily font) TextElement.SetFontFamily(root, font);
        var game = new Canvas { Width = size.Width, Height = size.Height };
        var stand = Frozen(Color.FromRgb(0x55, 0x52, 0x4C));
        foreach (var c in map.Castles)
        {
            var p = new Point(anchor.X + (c.X - mine.X) * square, anchor.Y - (c.Y - mine.Y) * square);
            if (!new Rect(size).Contains(p)) continue;
            var d = 0.08 * square;
            game.Children.Add(new Polygon { Points = [new(p.X, p.Y - d), new(p.X + d, p.Y), new(p.X, p.Y + d), new(p.X - d, p.Y)], Fill = stand });
        }
        var marks = new Canvas { Width = size.Width, Height = size.Height };
        root.Children.Add(game);
        root.Children.Add(marks);
        var (onScreen, arrows) = Draw(marks, size, map, mine, anchor, square, target, nameOf);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(file)) png.Save(stream);
        return $"{onScreen} castles marked on the screen, {arrows} arrows";
    }
}
