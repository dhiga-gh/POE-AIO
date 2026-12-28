using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Overlay;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The Logbook rumours panel over the Atlas (round 118): the rumours read on the Uncharted Waters icon he rested on, gathered over every look, each with
/// its zone, what is inside and its grade, and a line on whether the region is worth a Logbook. Every click goes through to the game and it never takes the
/// focus (WS_EX_TRANSPARENT, WS_EX_NOACTIVATE), so it is never in his way.
/// CLAUDE-CHOICE(rumour-panel-left): the panel sits at the game's left edge, a fifth of the way down | IMPLIES: it covers a strip of the Atlas's left side;
/// if it hides something he needs there, he says and it moves.
/// CLAUDE-CHOICE(rumour-panel-fades): it fades in and out like the other overlays (T166, his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays
/// fade in and out") | IMPLIES: at once in Performance mode.
/// </summary>
public sealed class RumourPanel : Window
{
    readonly StackPanel _rows = new();
    readonly TextBlock _title = new() { Text = "Logbook rumours", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
    readonly TextBlock _looks = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock _verdict = new() { FontSize = 12, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) };
    readonly TextBlock _foot = new() { FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly ScaleTransform _scale = new(1, 1);
    readonly Border _face;
    Rect _over;
    bool _fadingOut;

    public RumourPanel()
    {
        Title = "POE AIO - Logbook rumours";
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
        Content = _face = Face();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            CastleNative.SetWindowLong(hwnd, CastleNative.GwlExStyle, CastleNative.GetWindowLong(hwnd, CastleNative.GwlExStyle) | CastleNative.WsExToolWindow
                | CastleNative.WsExNoActivate | CastleNative.WsExTransparent | CastleNative.WsExLayered);
        };
    }

    Border Face()
    {
        _title.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        _looks.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
        _verdict.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        _foot.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceFaint");
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_title);
        Grid.SetColumn(_looks, 1);
        head.Children.Add(_looks);
        var body = new StackPanel { Width = 380 };
        body.Children.Add(head);
        body.Children.Add(_verdict);
        body.Children.Add(_rows);
        body.Children.Add(_foot);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x0E, 0x0F, 0x14)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Child = body, LayoutTransform = _scale,
        };
    }

    /// <summary>The theme's colour for a grade: S gold, A green, B blue, C muted, D red.</summary>
    static string GradeKey(string grade) => grade switch
    {
        "S" => "BaseGold",
        "A" => "VerdictBetter",
        "B" => "AccentBlue",
        "C" => "OnSurfaceMuted",
        _ => "VerdictWorse",
    };

    /// <summary>
    /// The verdict line from the best grade read on the icon.
    /// CLAUDE-CHOICE(rumour-verdict-by-best): S "worth a Logbook", A "good", B and below "weak so far" with the hint to look again | IMPLIES: one S rumour
    /// makes the region worth it, as ConquestCapped's Logbooks page says of Fallen stars ("the best Remnant rumour"); the rest of the region's zones count
    /// for nothing in the line.
    /// </summary>
    public static string Verdict(RumourLog.Node node)
    {
        var best = node.Rumours.FirstOrDefault();
        if (best.Rumour is null) return "";
        return best.Rumour.Grade switch
        {
            "S" => $"Worth a Logbook: {best.Rumour.Words.TrimEnd('.', '!')} ({best.Rumour.Why}).",
            "A" => $"Good: {best.Rumour.Words.TrimEnd('.', '!')} ({best.Rumour.Why}).",
            _ => "Weak so far. Take the Logbook out and put it back (or switch a Saga) to see the other rumours here.",
        };
    }

    /// <summary>The icon's rumours drawn in the panel.</summary>
    public void Show(RumourLog.Node node)
    {
        _looks.Text = node.Looks == 1 ? "1 look" : $"{node.Looks} looks";
        _verdict.Text = Verdict(node);
        _verdict.SetResourceReference(TextBlock.ForegroundProperty, node.Rumours.FirstOrDefault().Rumour is { } top ? GradeKey(top.Grade) : "OnSurface");
        _rows.Children.Clear();
        foreach (var (r, count, looks) in node.Rumours) _rows.Children.Add(Row(r, count, looks, node.Looks));
        _foot.Text = $"Three show at a time; each look adds the ones not seen yet. Grades: {LogbookRumours.Source}.";
    }

    static UIElement Row(Rumour r, int count, int looks, int allLooks)
    {
        var grade = new TextBlock { Text = r.Grade, FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        grade.SetResourceReference(TextBlock.ForegroundProperty, GradeKey(r.Grade));
        var chip = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Child = grade,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0),
        };
        var name = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Inlines.Add(new Run(r.Words.TrimEnd('.')));
        var zone = new Run("  " + r.Zone) { FontSize = 11, FontWeight = FontWeights.Normal };
        zone.SetResourceReference(TextElement.ForegroundProperty, "OnSurfaceMuted");
        name.Inlines.Add(zone);
        name.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        var inside = new TextBlock { Text = r.Inside, FontSize = 11, TextWrapping = TextWrapping.Wrap };
        inside.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
        var words = new StackPanel();
        words.Children.Add(name);
        words.Children.Add(inside);
        var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(chip);
        Grid.SetColumn(words, 1);
        row.Children.Add(words);
        // How often it was read: twice in one look (a zone shown twice), or in fewer looks than the icon had (it hid behind the other three in the rest).
        var note = count > 1 ? $"x{count}" : allLooks > 1 && looks < allLooks ? $"{looks} of {allLooks}" : "";
        if (note.Length > 0)
        {
            var seen = new TextBlock { Text = note, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 2, 0, 0) };
            seen.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceFaint");
            Grid.SetColumn(seen, 2);
            row.Children.Add(seen);
        }
        return row;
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

    /// <summary>At the game's left edge, a fifth of the way down (this window's units), sized with the game's height (dots of a game 1440 high).</summary>
    public void PlaceOver(Rect game)
    {
        var u = game.Height / 1440.0;
        if (Math.Abs(_scale.ScaleX - u) > 1e-3) _scale.ScaleX = _scale.ScaleY = u;
        var at = new Rect(game.X + 24 * u, game.Y + 0.2 * game.Height, 1, 1);
        if (Math.Abs(at.X - _over.X) < 0.75 && Math.Abs(at.Y - _over.Y) < 0.75) return;
        _over = at;
        (Left, Top) = (at.X, at.Y);
    }

    /// <summary>Claude's check runs only: the panel for <paramref name="node"/> drawn into a picture over a dark stand-in game, never shown.</summary>
    public static void RenderCheck(string file, RumourLog.Node node)
    {
        var panel = new RumourPanel();
        panel.Show(node);
        var face = (UIElement)panel.Content;
        panel.Content = null;
        var size = new Size(460, 0);
        var root = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x12, 0x10, 0x0E)) };
        if (Application.Current?.TryFindResource("AppFont") is FontFamily font) TextElement.SetFontFamily(root, font);
        if (face is FrameworkElement fe) fe.Margin = new Thickness(24);
        root.Children.Add(face);
        root.Measure(new Size(size.Width, double.PositiveInfinity));
        var h = Math.Ceiling(root.DesiredSize.Height);
        root.Arrange(new Rect(0, 0, size.Width, h));
        root.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(file);
        png.Save(stream);
        panel.Close();
    }
}
