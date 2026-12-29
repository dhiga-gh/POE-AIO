using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The chaos roller's small panel over the game (round 136; the walkthrough Dillon read on 12-29: "a small panel over the game shows the target, orbs used
/// so far, and what happened ... on a hit, a sound and a red STOP panel"): the target, the orbs used, the last roll's lines and the state line. Every click
/// goes through to the game and it never takes the focus (WS_EX_TRANSPARENT, WS_EX_NOACTIVATE), as the desecration tiers panel (WellPanel).
/// CLAUDE-CHOICE(roller-panel-fades): it fades in and out like the other overlays (T166, his pick A of 12-21 21:36 UTC: "the small pop-ups and the
/// overlays fade in and out") | IMPLIES: at once in Performance mode.
/// CLAUDE-CHOICE(roller-panel-top-middle): it stands at the top middle of the game, 4% of its height down | IMPLIES: it covers neither the inventory (the
/// game's right side) nor the stash (its left side), where the orbs and the item are; it may cover the top of the game's own windows' titles.
/// CLAUDE-CHOICE(roller-panel-look): the Logbook and Well panels' dark face (0xE0 over the game) with the theme's G2 rim (GlassRim); on a HIT the face is
/// a deep red with the theme's VerdictWorse rim and a large STOP | IMPLIES: the overlays' own look; the hit reads at a glance over a bright game.
/// </summary>
public sealed class ChaosRollerPanel : Window
{
    /// <summary>What the panel shows. Orbs: used so far, of Limit. Lines: the last roll's lines ("no match"). Hit: the red STOP face.</summary>
    public sealed record State(string Target, int Orbs, int Limit, string Lines, string Line, bool Hit = false, bool Ended = false);

    readonly TextBlock _head = new() { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Text = "CHAOS ROLLER" };
    readonly TextBlock _stop = new() { FontSize = 34, FontWeight = FontWeights.Bold, Text = "STOP", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 2) };
    readonly TextBlock _target = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBlock _orbs = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _lines = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    readonly TextBlock _line = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly Border _face;
    readonly ScaleTransform _scale = new(1, 1);
    bool _fadingOut;

    public ChaosRollerPanel()
    {
        Title = "POE AIO - Chaos roller";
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
        _face = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 10, 16, 12), Width = 380, LayoutTransform = _scale,
            Child = new StackPanel { Children = { _head, _stop, _target, _orbs, _lines, _line } },
        };
        Content = _face;
        Paint(false);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            CastleNative.SetWindowLong(hwnd, CastleNative.GwlExStyle, CastleNative.GetWindowLong(hwnd, CastleNative.GwlExStyle) | CastleNative.WsExToolWindow
                | CastleNative.WsExNoActivate | CastleNative.WsExTransparent | CastleNative.WsExLayered);
        };
    }

    void Paint(bool hit)
    {
        _face.Background = new SolidColorBrush(hit ? Color.FromArgb(0xF0, 0x5C, 0x14, 0x16) : Color.FromArgb(0xE0, 0x0E, 0x0F, 0x14));
        _face.SetResourceReference(Border.BorderBrushProperty, hit ? "VerdictWorse" : "GlassRim");
        _head.SetResourceReference(TextBlock.ForegroundProperty, hit ? "OnSurface" : "OnSurfaceMuted");
        _stop.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        _target.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        _orbs.SetResourceReference(TextBlock.ForegroundProperty, hit ? "OnSurface" : "OnSurfaceMuted");
        _lines.SetResourceReference(TextBlock.ForegroundProperty, hit ? "OnSurface" : "OnSurfaceMuted");
        _line.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        _stop.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The state shown (the window's thread).</summary>
    public void Show(State s)
    {
        Paint(s.Hit);
        _target.Text = s.Target;
        _orbs.Text = $"Orbs used: {s.Orbs} of {s.Limit}";
        _lines.Text = $"Last roll: {s.Lines}";
        _line.Text = s.Line;
    }

    /// <summary>Shown and faded in when hidden.</summary>
    public void ShowFaded()
    {
        if (IsVisible && !_fadingOut && _face.Visibility == Visibility.Visible) return;
        _fadingOut = false;
        Motion.Appear(_face);
        if (!IsVisible) Show();
    }

    /// <summary>Faded out, then hidden; then done (when given) runs.</summary>
    public void HideFaded(Action? done = null)
    {
        if (!IsVisible || _fadingOut)
        {
            if (!IsVisible) done?.Invoke();
            return;
        }
        _fadingOut = true;
        Motion.Hide(_face, () =>
        {
            _fadingOut = false;
            if (IsVisible) Hide();
            done?.Invoke();
        });
    }

    /// <summary>At the game's top middle: game is the game's place in this window's units; the panel grows with the game's height (its units are dots of
    /// a game 1440 high, as the other overlays').</summary>
    public void PlaceOver(Rect game)
    {
        var u = game.Height / 1440.0;
        if (Math.Abs(_scale.ScaleX - u) > 1e-3) _scale.ScaleX = _scale.ScaleY = u;
        var width = ActualWidth > 0 ? ActualWidth : _face.Width * u;
        (Left, Top) = (game.X + (game.Width - width) / 2, game.Y + game.Height * 0.04);
    }

    /// <summary>Claude's check runs only: the panel for a made-up state drawn into a picture over a dark stand-in game, never shown.</summary>
    public static void RenderCheck(string file, State state)
    {
        var panel = new ChaosRollerPanel();
        panel.Show(state);
        var face = (UIElement)panel.Content;
        panel.Content = null;
        var root = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x12, 0x10, 0x0E)) };
        if (Application.Current?.TryFindResource("AppFont") is FontFamily font) TextElement.SetFontFamily(root, font);
        if (face is FrameworkElement fe) fe.Margin = new Thickness(24);
        root.Children.Add(face);
        SavePicture(root, file);
        panel.Close();
    }

    /// <summary>An element laid out at its own size and written as a PNG (the check pictures).</summary>
    internal static void SavePicture(FrameworkElement root, string file, Size? size = null)
    {
        var at = size ?? new Size(double.PositiveInfinity, double.PositiveInfinity);
        root.Measure(at);
        var want = size ?? root.DesiredSize;
        root.Arrange(new Rect(0, 0, Math.Ceiling(want.Width), Math.Ceiling(want.Height)));
        root.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(want.Width), (int)Math.Ceiling(want.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(file);
        png.Save(stream);
    }
}
