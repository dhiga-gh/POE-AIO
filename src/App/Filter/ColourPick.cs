using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PoE2PriceTool.App.Filter;

/// <summary>Any colour by hand: a square for how strong and how light, a strip for the hue, one for how solid, the colours already in use, and its code.</summary>
public sealed class ColourPick : Border
{
    const double Wide = 248, High = 150;
    double _h, _s, _v, _a;
    readonly Border _square, _hue, _solid;
    readonly Ellipse _dot = Knob(14);
    readonly Rectangle _hueAt = Bar(), _solidAt = Bar();
    readonly Rectangle _light = new() { RadiusX = 10, RadiusY = 10, IsHitTestVisible = false }, _solidFill = new() { RadiusX = 8, RadiusY = 8, IsHitTestVisible = false };
    readonly TextBox _code;
    bool _writing;

    /// <summary>The colour under his hand, as it moves.</summary>
    public event Action<Color>? Trying;

    public Color Colour => At(_h, _s, _v, _a);

    public ColourPick(Color now, IReadOnlyList<Color> used)
    {
        (Background, BorderBrush) = ((Brush)Application.Current.FindResource("Surface"), (Brush)Application.Current.FindResource("OutlineStrong"));
        (BorderThickness, CornerRadius, Padding) = (new Thickness(1), new CornerRadius(18), new Thickness(14));
        Read(now);
        var white = new Rectangle { RadiusX = 10, RadiusY = 10, IsHitTestVisible = false, Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) };
        var black = new Rectangle { RadiusX = 10, RadiusY = 10, IsHitTestVisible = false, Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) };
        _square = new Border { Width = Wide, Height = High, Background = Brushes.Transparent, Cursor = Cursors.Cross, Child = new Grid { Children = { _light, white, black, new Canvas { Children = { _dot } } } } };
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(At(i * 60 % 360, 1, 1, 1), i / 6.0));
        _hue = new Border { Width = Wide, Height = 16, Margin = new Thickness(0, 12, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new Grid { Children = { new Rectangle { RadiusX = 8, RadiusY = 8, Fill = rainbow, IsHitTestVisible = false }, new Canvas { Children = { _hueAt } } } } };
        _solid = new Border { Width = Wide, Height = 16, Margin = new Thickness(0, 10, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "How solid it is", Child = new Grid { Children = { new Rectangle { RadiusX = 8, RadiusY = 8, Fill = new SolidColorBrush(Color.FromRgb(0x30, 0x32, 0x3C)), IsHitTestVisible = false }, _solidFill, new Canvas { Children = { _solidAt } } } } };
        Drag(_square, p => (_s, _v) = (p.X / Wide, 1 - p.Y / High));
        Drag(_hue, p => _h = Math.Min(359.9, p.X / Wide * 360));
        Drag(_solid, p => _a = p.X / Wide);

        var s = new StackPanel { Children = { _square, _hue, _solid } };
        if (used.Count > 0)
        {
            var mine = new WrapPanel { Width = Wide, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var c in used)
            {
                var b = new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush(c), BorderBrush = (Brush)Application.Current.FindResource("OutlineStrong"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
                b.MouseLeftButtonUp += (_, _) => { Read(c); Moved(); };
                mine.Children.Add(b);
            }
            s.Children.Add(mine);
        }
        _code = new TextBox { Style = (Style)Application.Current.FindResource("NumberBox"), Width = 120, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), ToolTip = "Its code, as web colours are written" };
        _code.TextChanged += (_, _) =>
        {
            var t = _code.Text.Trim().TrimStart('#');
            if (_writing || t.Length != 6 || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return;
            Read(Color.FromArgb((byte)Math.Round(_a * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            Draw(writeCode: false);
            Trying?.Invoke(Colour);
        };
        s.Children.Add(_code);
        Child = s;
        Draw();
    }

    static Ellipse Knob(double size) => new() { Width = size, Height = size, Stroke = Brushes.White, StrokeThickness = 2, Fill = Brushes.Transparent, IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.8 } };
    static Rectangle Bar() => new() { Width = 6, Height = 20, RadiusX = 3, RadiusY = 3, Fill = Brushes.White, IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.8 } };

    void Drag(Border on, Action<Point> set)
    {
        on.MouseLeftButtonDown += (_, e) => { on.CaptureMouse(); To(e); };
        on.MouseMove += (_, e) => { if (on.IsMouseCaptured) To(e); };
        on.MouseLeftButtonUp += (_, _) => on.ReleaseMouseCapture();

        void To(MouseEventArgs e)
        {
            var p = e.GetPosition(on);
            set(new Point(Math.Clamp(p.X, 0, on.Width), Math.Clamp(p.Y, 0, on.Height)));
            Moved();
        }
    }

    void Moved()
    {
        Draw();
        Trying?.Invoke(Colour);
    }

    void Draw(bool writeCode = true)
    {
        _light.Fill = new SolidColorBrush(At(_h, 1, 1, 1));
        Canvas.SetLeft(_dot, _s * Wide - 7);
        Canvas.SetTop(_dot, (1 - _v) * High - 7);
        Canvas.SetLeft(_hueAt, _h / 360 * Wide - 3);
        Canvas.SetTop(_hueAt, -2);
        var c = Colour;
        _solidFill.Fill = new LinearGradientBrush(Color.FromArgb(0, c.R, c.G, c.B), Color.FromRgb(c.R, c.G, c.B), 0);
        Canvas.SetLeft(_solidAt, _a * Wide - 3);
        Canvas.SetTop(_solidAt, -2);
        if (!writeCode) return;
        _writing = true;
        _code.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        _writing = false;
    }

    void Read(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        // A grey has no hue of its own: the strip stays where it was.
        if (d > 0) _h = (max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4) * 60;
        (_s, _v, _a) = (max == 0 ? 0 : d / max, max, c.A / 255.0);
    }

    static Color At(double h, double s, double v, double a)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = ((int)(h / 60) % 6) switch { 0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x) };
        static byte B(double n) => (byte)Math.Round(Math.Clamp(n, 0, 1) * 255);
        return Color.FromArgb(B(a), B(r + m), B(g + m), B(b + m));
    }
}
