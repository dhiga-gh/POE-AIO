using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// A drop's label as the filter colours it: text, border, background and size read off the look. A colour the filter leaves out is the game's own for that
/// rarity. The game's lettering (Fontin) is not on this PC, so the label is set in a near one.
/// </summary>
public sealed class DropLabel : Border
{
    public static readonly DependencyProperty LookProperty = Register(nameof(Look), typeof(FilterLook), null);
    public static readonly DependencyProperty WordsProperty = Register(nameof(Words), typeof(string), "");
    public static readonly DependencyProperty RarityProperty = Register(nameof(Rarity), typeof(string), null);
    public static readonly DependencyProperty ScaleProperty = Register(nameof(Scale), typeof(double), 0.42);

    static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(DropLabel), new PropertyMetadata(value, (d, _) => ((DropLabel)d).Draw()));

    public FilterLook? Look { get => (FilterLook?)GetValue(LookProperty); set => SetValue(LookProperty, value); }
    public string Words { get => (string)GetValue(WordsProperty); set => SetValue(WordsProperty, value); }
    /// <summary>"Normal" to "Unique"; anything else takes currency's colour.</summary>
    public string? Rarity { get => (string?)GetValue(RarityProperty); set => SetValue(RarityProperty, value); }
    /// <summary>Pixels here for one of the filter's font size (18 to 45, 32 when it sets none).</summary>
    public double Scale { get => (double)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    readonly TextBlock _text = new() { FontFamily = new FontFamily("Fontin SmallCaps, Palatino Linotype, Georgia"), TextTrimming = TextTrimming.CharacterEllipsis };

    public DropLabel()
    {
        Typography.SetCapitals(_text, FontCapitals.SmallCaps);
        Child = _text;
        SnapsToDevicePixels = true;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>The game's own text colour for a drop the filter gives none.</summary>
    static Color Plain(string? rarity) => rarity switch
    {
        "Normal" => Color.FromRgb(200, 200, 200), "Magic" => Color.FromRgb(136, 136, 255), "Rare" => Color.FromRgb(255, 255, 119),
        "Unique" => Color.FromRgb(175, 96, 37), _ => Color.FromRgb(170, 158, 130),
    };

    public static Color? ColourOf(string? s) => FilterStyles.ReadColour(s) is { } c ? Color.FromArgb(c.A, c.R, c.G, c.B) : null;

    static Brush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    void Draw()
    {
        var look = Look;
        _text.Text = Words;
        var size = look?.Font ?? 32;
        _text.FontSize = Math.Max(9, size * Scale);
        Padding = new Thickness(size * Scale * 0.5, 0, size * Scale * 0.5, size * Scale * 0.08);
        if (look is { Shown: false })
        {
            // Nothing lies on the ground: the words only, in the page's faint colour.
            _text.Foreground = Solid(Color.FromRgb(0x62, 0x65, 0x6F));
            (Background, BorderBrush, BorderThickness) = (Brushes.Transparent, Solid(Color.FromArgb(0x29, 255, 255, 255)), new Thickness(1));
            return;
        }
        _text.Foreground = Solid(ColourOf(look?.Text) ?? Plain(Rarity));
        Background = Solid(ColourOf(look?.Back) ?? Color.FromArgb(240, 0, 0, 0));
        BorderBrush = ColourOf(look?.Border) is { } b ? Solid(b) : Brushes.Transparent;
        BorderThickness = new Thickness(Math.Max(1, Math.Round(size * Scale * 0.07)));
    }
}

/// <summary>The game's colours and shapes for beams and map icons, as the page draws them.</summary>
public static class DropMarks
{
    public static Color Colour(string? name) => name switch
    {
        "Red" => Color.FromRgb(235, 64, 52), "Green" => Color.FromRgb(74, 200, 90), "Blue" => Color.FromRgb(70, 120, 255), "Brown" => Color.FromRgb(160, 105, 60),
        "White" => Color.FromRgb(240, 240, 240), "Yellow" => Color.FromRgb(250, 220, 70), "Cyan" => Color.FromRgb(80, 220, 230), "Grey" => Color.FromRgb(140, 140, 145),
        "Orange" => Color.FromRgb(245, 150, 50), "Pink" => Color.FromRgb(245, 130, 200), "Purple" => Color.FromRgb(165, 90, 240), _ => Colors.Transparent,
    };

    /// <summary>A map icon's outline in a 24 x 24 box.</summary>
    public static Geometry Shape(string? name) => Geometry.Parse(name switch
    {
        "Diamond" => "M12,2 L22,12 L12,22 L2,12 Z",
        "Hexagon" => "M7,3 L17,3 L22,12 L17,21 L7,21 L2,12 Z",
        "Square" => "M4,4 L20,4 L20,20 L4,20 Z",
        "Star" => "M12,1.5 L15,8.8 L22.5,9.3 L16.8,14.2 L18.6,21.8 L12,17.7 L5.4,21.8 L7.2,14.2 L1.5,9.3 L9,8.8 Z",
        "Triangle" => "M12,3 L22,21 L2,21 Z",
        "Cross" => "M9,2 L15,2 L15,9 L22,9 L22,15 L15,15 L15,22 L9,22 L9,15 L2,15 L2,9 L9,9 Z",
        "Moon" => "M15,2 A10,10 0 1 0 21,17 A9,9 0 0 1 15,2 Z",
        "Raindrop" => "M12,2 C15,8 19,11 19,15.5 A7,7 0 0 1 5,15.5 C5,11 9,8 12,2 Z",
        "Kite" => "M12,2 L19,9 L12,22 L5,9 Z",
        "Pentagon" => "M12,2 L22,9.5 L18,21 L6,21 L2,9.5 Z",
        "UpsideDownHouse" => "M3,3 L21,3 L21,13 L12,22 L3,13 Z",
        _ => "M12,3 A9,9 0 1 1 11.99,3 Z",
    });

    public static string ShapeName(string shape) => shape == "UpsideDownHouse" ? "House" : shape;

    /// <summary>"0 Red Star": how big it is on the map (0 the biggest), its colour and shape; null for none.</summary>
    public static (int Size, string Colour, string Shape)? ReadIcon(string? s) =>
        s?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } p && int.TryParse(p[0], out var size) && size >= 0 ? (size, p[1], p[2]) : null;

    /// <summary>"Red" or "Red Temp": the beam's colour, and whether it only flashes as the item falls; null for none.</summary>
    public static (string Colour, bool Flash)? ReadBeam(string? s) =>
        s?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } p && p[0] != "None" ? (p[0], p.Length > 1) : null;

    public static Path Icon(string shape, Color colour, double size) => new()
    {
        Data = Shape(shape), Fill = new SolidColorBrush(colour), Stroke = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), StrokeThickness = 1.5, Stretch = Stretch.Uniform,
        Width = size, Height = size, IsHitTestVisible = false,
    };
}

/// <summary>A drop as it lies in the game: the label on dark ground, its beam behind it, its icon as the map shows it.</summary>
public sealed class DropScene : Grid
{
    readonly Rectangle _beam = new() { Width = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 42), IsHitTestVisible = false };
    readonly DropLabel _label = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 30), Scale = 0.5 };
    readonly Border _map = new()
    {
        Width = 58, Height = 58, CornerRadius = new CornerRadius(10), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Background = new SolidColorBrush(Color.FromArgb(0x80, 0x18, 0x1B, 0x26)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 255, 255, 255)), BorderThickness = new Thickness(1),
        ToolTip = "Its icon on the game's map",
    };

    public DropScene()
    {
        Height = 148;
        ClipToBounds = true;
        Children.Add(new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)),
            Background = new RadialGradientBrush(Color.FromRgb(0x2A, 0x27, 0x24), Color.FromRgb(0x10, 0x0F, 0x10)) { Center = new Point(0.5, 0.8), GradientOrigin = new Point(0.5, 0.8), RadiusX = 0.75, RadiusY = 0.9 },
        });
        Children.Add(_beam);
        Children.Add(_label);
        Children.Add(_map);
    }

    public void Show(FilterLook look, string words, string? rarity)
    {
        (_label.Look, _label.Words, _label.Rarity) = (look, words, rarity);
        var beam = DropMarks.ReadBeam(look.Effect);
        _beam.Visibility = beam == null ? Visibility.Collapsed : Visibility.Visible;
        if (beam is { } b)
        {
            var c = DropMarks.Colour(b.Colour);
            var across = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            across.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0));
            across.GradientStops.Add(new GradientStop(Color.FromArgb(0xD8, c.R, c.G, c.B), 0.5));
            across.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
            _beam.Fill = across;
            var up = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0) };
            up.GradientStops.Add(new GradientStop(Colors.Black, 0));
            up.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(b.Flash ? 0 : 0x50), 0, 0, 0), b.Flash ? 0.7 : 1));
            _beam.OpacityMask = up;
        }
        _map.Child = DropMarks.ReadIcon(look.Icon) is { } i
            ? new Grid { Children = { DropMarks.Icon(i.Shape, DropMarks.Colour(i.Colour), i.Size switch { 0 => 34, 1 => 25, _ => 17 }) } }
            : new TextBlock { Text = "no icon", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0x62, 0x65, 0x6F)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
}
