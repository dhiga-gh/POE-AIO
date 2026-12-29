using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The desecration tiers panel beside the Well of Souls (Dillon 12-29 ~05:45 UTC: "knowing what tier these are so I don't have to go look them up would be
/// great"): one small chip per option read, on the row of that option, with its tier and range ("T2 of 9 &#183; 16&#8211;20 to 25&#8211;31"), and a
/// heading naming the item class. Every click goes through to the game and it never takes the focus (WS_EX_TRANSPARENT, WS_EX_NOACTIVATE), as the Logbook
/// rumours panel.
/// CLAUDE-CHOICE(well-panel-right-of-text): the chips stand just right of the widest of the title and the options' text (a line's height past it), not
/// right of the window's frame | IMPLIES: the window's frame is not read, so the chips may sit over its right part - HYPOTHESIS that nothing he needs to
/// read is there; when the chips would leave the game they stand at its right edge.
/// CLAUDE-CHOICE(well-panel-fades): it fades in and out like the other overlays (T166, his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays
/// fade in and out") | IMPLIES: at once in Performance mode.
/// CLAUDE-CHOICE(well-panel-dark-chips): each chip is the Logbook panel's dark face (0xE0 over the game) with the theme's G2 rim (GlassRim), not the G2
/// pane's 60% fill | IMPLIES: the words read over a bright part of the game; the look is the overlays' own, not the window's glass.
/// </summary>
public sealed class WellPanel : Window
{
    /// <summary>A chip's height and the heading's, in the panel's own units (dots of a game 1440 high).</summary>
    const double ChipH = 26, CaptionH = 20;

    readonly Grid _rows = new();
    readonly TextBlock _caption = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top, Height = CaptionH };
    readonly ScaleTransform _scale = new(1, 1);
    readonly Grid _face;
    IReadOnlyList<Row> _shown = [];
    double _leftPx;
    Rect _over;
    double _laidAt = 1;
    bool _fadingOut;

    /// <summary>One option's chip: its middle (game dots from the game's top), its words, and whether it was matched.</summary>
    public sealed record Row(double CenterYPx, string Text, bool Found);

    public WellPanel()
    {
        Title = "POE AIO - Desecration tiers";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (-32000, -32000);
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "AppFont");
        _caption.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
        _face = new Grid { LayoutTransform = _scale };
        _face.Children.Add(_rows);
        Content = _face;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            CastleNative.SetWindowLong(hwnd, CastleNative.GwlExStyle, CastleNative.GetWindowLong(hwnd, CastleNative.GwlExStyle) | CastleNative.WsExToolWindow
                | CastleNative.WsExNoActivate | CastleNative.WsExTransparent | CastleNative.WsExLayered);
        };
    }

    /// <summary>The options' chips (rows top to bottom), left of them at leftPx (game dots from the game's left), under the heading.</summary>
    public void Show(string caption, IReadOnlyList<Row> rows, double leftPx)
    {
        _leftPx = leftPx;
        _over = default; // placed again at the next PlaceOver
        if (caption == _caption.Text && rows.SequenceEqual(_shown)) return;
        _shown = rows;
        _caption.Text = caption;
        Lay(_laidAt);
    }

    /// <summary>The chips laid one under another as far apart as their options are (k: this window's units per game dot over the panel's scale).</summary>
    void Lay(double k)
    {
        _rows.Children.Clear();
        _rows.Children.Add(_caption);
        if (_shown.Count == 0) return;
        var first = _shown[0].CenterYPx;
        var bottom = 0.0;
        foreach (var r in _shown)
        {
            // A chip never overlaps the one above it (two options closer together than a chip is high).
            var top = Math.Max(bottom, CaptionH + (r.CenterYPx - first) * k);
            _rows.Children.Add(Chip(r, top));
            bottom = top + ChipH + 2;
        }
    }

    static Border Chip(Row r, double top)
    {
        var text = new TextBlock { Text = r.Text, FontSize = 12, FontWeight = r.Found ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, r.Found ? "OnSurface" : "OnSurfaceFaint");
        var chip = new Border
        {
            Height = ChipH, Margin = new Thickness(0, top, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x0E, 0x0F, 0x14)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 0, 10, 0), Child = text,
        };
        chip.SetResourceReference(Border.BorderBrushProperty, "GlassRim");
        return chip;
    }

    /// <summary>Shown and faded in when hidden; false when it was already up.</summary>
    public bool ShowFaded()
    {
        if (IsVisible && !_fadingOut && _face.Visibility == Visibility.Visible) return false;
        _fadingOut = false;
        Motion.Appear(_face);
        if (!IsVisible) Show();
        return true;
    }

    /// <summary>Faded out, then hidden.</summary>
    public void HideFaded()
    {
        if (!IsVisible || _fadingOut) return;
        _fadingOut = true;
        Motion.Hide(_face, () =>
        {
            _fadingOut = false;
            if (IsVisible) Hide();
        });
    }

    /// <summary>
    /// Beside the options: game is the game's place in this window's units, gamePx in screen dots. The panel grows with the game's height (its units are
    /// dots of a game 1440 high, as the Logbook panel's), and its first chip stands on the first option's row.
    /// </summary>
    public void PlaceOver(Rect game, Rect gamePx)
    {
        if (_shown.Count == 0 || gamePx.Width <= 0) return;
        var u = game.Height / 1440.0;
        var perDot = game.Width / gamePx.Width;
        var k = perDot / u;
        if (Math.Abs(_scale.ScaleX - u) > 1e-3) _scale.ScaleX = _scale.ScaleY = u;
        var at = new Rect(game.X + _leftPx * perDot, game.Y + _shown[0].CenterYPx * perDot - (CaptionH + ChipH / 2) * u, 1, 1);
        if (ActualWidth > 0 && at.X + ActualWidth > game.Right) at.X = Math.Max(game.X, game.Right - ActualWidth);
        if (Math.Abs(at.X - _over.X) < 0.75 && Math.Abs(at.Y - _over.Y) < 0.75 && Math.Abs(k - _laidAt) < 1e-3) return;
        if (Math.Abs(k - _laidAt) >= 1e-3)
        {
            _laidAt = k;
            Lay(k);
        }
        _over = at;
        (Left, Top) = (at.X, at.Y);
    }

    /// <summary>Where the panel is in the game's picture (game dots from its top left), a little larger; null while it is hidden.</summary>
    public Rect? PlaceInGame(Rect game, Rect gamePx)
    {
        if (!IsVisible || ActualWidth <= 0 || game.Width <= 0) return null;
        var perDot = gamePx.Width / game.Width;
        return new Rect((Left - game.X) * perDot - 8, (Top - game.Y) * perDot - 8, ActualWidth * perDot + 16, ActualHeight * perDot + 16);
    }

    /// <summary>Claude's check runs only: the panel for made-up rows drawn into a picture over a dark stand-in game, never shown.</summary>
    public static void RenderCheck(string file, string caption, IReadOnlyList<Row> rows)
    {
        var panel = new WellPanel();
        panel.Show(caption, rows, 0);
        var face = (UIElement)panel.Content;
        panel.Content = null;
        var root = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x12, 0x10, 0x0E)) };
        if (Application.Current?.TryFindResource("AppFont") is FontFamily font) TextElement.SetFontFamily(root, font);
        if (face is FrameworkElement fe) fe.Margin = new Thickness(24);
        root.Children.Add(face);
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = root.DesiredSize;
        root.Arrange(new Rect(0, 0, Math.Ceiling(size.Width), Math.Ceiling(size.Height)));
        root.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(file);
        png.Save(stream);
        panel.Close();
    }
}
