using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.CastleWar;

namespace PoE2PriceTool.App.Overlay;

/// <summary>The marks and arrows over the Atlas (CastleOverlayArt): over the game's whole picture, every click going through to the game, never the focus.</summary>
public sealed class CastleMarks : Window
{
    readonly Canvas _canvas = new();
    Rect _at;

    public CastleMarks()
    {
        Title = "POE AIO - Castle marks";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (-32000, -32000);
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "AppFont");
        Content = _canvas;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            CastleNative.SetWindowLong(hwnd, CastleNative.GwlExStyle, CastleNative.GetWindowLong(hwnd, CastleNative.GwlExStyle) | CastleNative.WsExToolWindow | CastleNative.WsExNoActivate | CastleNative.WsExTransparent | CastleNative.WsExLayered);
        };
    }

    /// <summary>Lays the window over the game's picture (in this window's units).</summary>
    public void PlaceOver(Rect game)
    {
        if (Math.Abs(game.X - _at.X) < 0.5 && Math.Abs(game.Y - _at.Y) < 0.5 && Math.Abs(game.Width - _at.Width) < 0.5 && Math.Abs(game.Height - _at.Height) < 0.5) return;
        _at = game;
        (Left, Top, Width, Height) = (game.X, game.Y, game.Width, game.Height);
    }

    public (int OnScreen, int Arrows) Draw(CastleMap map, Castle mine, Point anchor, double square, int? target, Func<int, string?> nameOf) =>
        CastleOverlayArt.Draw(_canvas, new Size(_at.Width, _at.Height), map, mine, anchor, square, target, nameOf);

    public void Clear() => _canvas.Children.Clear();
}

/// <summary>
/// The small bar at the top of the game while the arrows are on: what to do next, "Mark your castle", "Set the size", hide or show the marks, and the x that
/// turns the arrows off. It takes clicks and never the focus (WS_EX_NOACTIVATE): the game stays the window in front.
/// CLAUDE-CHOICE(castle-bar-top-middle): the bar sits at the top middle of the game | IMPLIES: if the game shows something there, he says and it moves.
/// </summary>
public sealed class CastleBar : Window
{
    readonly TextBlock _title = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold };
    readonly TextBlock _sub = new() { FontSize = 11 };
    readonly Button _mark, _size, _hide, _off;
    readonly ScaleTransform _scale = new(1, 1);
    readonly Border _face;
    Rect _over;
    /// <summary>A fade-out of the face is under way (HideFaded); ShowFaded meanwhile calls it back, and then the window stays.</summary>
    bool _fadingOut;

    public event Action? MarkPressed, SizePressed, HidePressed, OffPressed;

    /// <summary>
    /// T166 (his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays fade in and out"): the bar appears - the window shown when hidden and its face
    /// faded in (Motion.Appear, MotionPopInMs; at once in Performance mode). Nothing when it is already up (the 16 ms tick can call it on every look); false
    /// then, true when it appeared now.
    /// CLAUDE-CHOICE(castle-bar-fade): the bar fades in when the game comes in front and out when it leaves (MotionPopOutMs, 120 ms) or the arrows are
    /// switched off; the marks over the Atlas (redrawn as he drags) and the pick come and go at once as before | IMPLIES: after Alt+Tab away from the
    /// game the bar lingers 120 ms over the window he went to, taking no clicks; the bar never moves his mouse.
    /// </summary>
    public bool ShowFaded()
    {
        if (IsVisible && !_fadingOut && _face.Visibility == Visibility.Visible) return false;
        _fadingOut = false;
        // The face made visible before the window is shown, so its first layout has the face's size (the castle bar is centred on its own width).
        Motion.Appear(_face);
        if (!IsVisible) Show();
        return true;
    }

    /// <summary>
    /// The bar goes: its face stops taking clicks at once and fades out (Motion.Hide, MotionPopOutMs; at once in Performance mode), then the window is hidden
    /// and <paramref name="then"/> runs (the arrows switched off: Close). Nothing more when it is already going, but a <paramref name="then"/> is still run
    /// at its end; when it is hidden, <paramref name="then"/> runs at once.
    /// </summary>
    public void HideFaded(Action? then = null)
    {
        if (!IsVisible)
        {
            then?.Invoke();
            return;
        }
        if (_fadingOut && then is null) return;
        _fadingOut = true;
        Motion.Hide(_face, () =>
        {
            _fadingOut = false;
            if (IsVisible) Hide(); // not when it was closed during the fade (switched off): a closed window cannot be hidden
            then?.Invoke();
        });
    }

    public CastleBar()
    {
        Title = "POE AIO - Castle arrows";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (-32000, -32000);
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "AppFont");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        _sub.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
        _mark = Make("Mark your castle", () => MarkPressed?.Invoke(), "Click your castle on the game's screen: the marks start from it");
        _size = Make("Set the size", () => SizePressed?.Invoke(), "Click a second castle: the marks then match your zoom");
        _hide = Make("Hide marks", () => HidePressed?.Invoke(), "Hide or show the marks (the bar stays)");
        _off = Make("\uE711", () => OffPressed?.Invoke(), "Turn the castle arrows off (the Castle war page turns them on again)");
        _off.SetResourceReference(FontFamilyProperty, "IconFont");
        _off.FontSize = 10;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MaxWidth = 380 };
        words.Children.Add(_title);
        words.Children.Add(_sub);
        _title.TextTrimming = _sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(words);
        foreach (var b in new[] { _mark, _size, _hide, _off }) row.Children.Add(b);
        Content = _face = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x0E, 0x0F, 0x14)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(2), Child = row, LayoutTransform = _scale,
        };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            CastleNative.SetWindowLong(hwnd, CastleNative.GwlExStyle, CastleNative.GetWindowLong(hwnd, CastleNative.GwlExStyle) | CastleNative.WsExToolWindow | CastleNative.WsExNoActivate);
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (msg != CastleNative.WmMouseActivate) return IntPtr.Zero;
                handled = true;
                return new IntPtr(CastleNative.MaNoActivate);
            });
        };
    }

    static Button Make(string text, Action click, string tip)
    {
        var b = new Button { Content = text, Focusable = false, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(2), ToolTip = tip, Cursor = Cursors.Hand };
        b.Click += (_, _) => click();
        return b;
    }

    public void Show(string title, string sub, bool canSize, bool hidden)
    {
        _title.Text = title;
        _sub.Text = sub;
        _sub.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _size.IsEnabled = canSize;
        _hide.Content = hidden ? "Show marks" : "Hide marks";
    }

    /// <summary>Puts the bar at the top middle of the game's picture (this window's units), sized with the game's height (dots of a game 1440 high).</summary>
    public void PlaceOver(Rect game)
    {
        var u = game.Height / 1440.0;
        if (Math.Abs(_scale.ScaleX - u) > 1e-3) _scale.ScaleX = _scale.ScaleY = u;
        var w = ActualWidth > 0 ? ActualWidth : 600 * u;
        var at = new Rect(game.X + (game.Width - w) / 2, game.Y + 14 * u, w, 1);
        if (Math.Abs(at.X - _over.X) < 0.75 && Math.Abs(at.Y - _over.Y) < 0.75) return;
        _over = at;
        (Left, Top) = (at.X, at.Y);
    }

    /// <summary>Whether the screen point (pixels) is over the bar.</summary>
    public bool Holds(Point screenPx)
    {
        if (!IsVisible || PresentationSource.FromVisual(this) is null) return false;
        var tl = PointToScreen(new Point(0, 0));
        var br = PointToScreen(new Point(ActualWidth, ActualHeight));
        return screenPx.X >= tl.X && screenPx.X <= br.X && screenPx.Y >= tl.Y && screenPx.Y <= br.Y;
    }

    /// <summary>Where the bar is, in screen dots (null while hidden): the looks at the Atlas's tabs leave it out.</summary>
    public Rect? ScreenPx()
    {
        if (!IsVisible || PresentationSource.FromVisual(this) is null) return null;
        var tl = PointToScreen(new Point(0, 0));
        var br = PointToScreen(new Point(ActualWidth, ActualHeight));
        return new Rect(tl, br);
    }
}

/// <summary>
/// The one click that marks a castle on the game's screen: a see-through cover over the game, a cross for the pointer and a line saying what to click. The
/// click lands here, not in the game; Esc or a right click stops. It takes the focus for that moment (for Esc); the game is put in front again after.
/// </summary>
public sealed class CastlePick : Window
{
    public event Action<Point>? Picked;
    public event Action? Stopped;
    bool _done, _choosing;
    Action<int>? _choose;

    /// <summary>The castle picked from the list before the click (when the window was made with choices), else null.</summary>
    public int? Chosen { get; private set; }

    /// <summary>
    /// With <paramref name="choices"/>: first a list - which castle is he about to click (the named ones, or a number typed) - then the click.
    /// Dillon 12-20 (round 83 in game): "I press mark your castle. And so I click it. And then I don't understand what happens after that." - with no
    /// castle set the button did nothing.
    /// CLAUDE-CHOICE(castle-pick-from-list): when no castle is set, "Mark your castle" first asks which castle it is, from the castles with a name (his and the
    /// ones seen) or a typed number, and keeps that choice as his castle | IMPLIES: the bar alone sets everything up; the page's "This is my castle" still works.
    /// </summary>
    public CastlePick(Rect game, string hint, IReadOnlyList<(int Index, string Label)>? choices = null, Func<int, string?>? hintFor = null)
    {
        Title = "POE AIO - Mark a castle";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(0x01, 0, 0, 0)); // nearly nothing, but it takes the click
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (game.X, game.Y, game.Width, game.Height);
        Cursor = Cursors.Cross;
        SetResourceReference(FontFamilyProperty, "AppFont");
        var u = game.Height / 1440.0;
        var text = new TextBlock { Text = hint, FontSize = 17 * u, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 900 * u };
        text.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
        var hintBox = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 80 * u, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x0E, 0x0F, 0x14)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x6F, 0x7C, 0xFF)),
            BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(10 * u), Padding = new Thickness(16 * u, 10 * u, 16 * u, 10 * u), Child = text,
            IsHitTestVisible = false,
        };
        var grid = new Grid();
        grid.Children.Add(hintBox);
        if (choices is { Count: > 0 } || hintFor is not null)
        {
            _choosing = true;
            hintBox.Visibility = Visibility.Collapsed;
            var list = new StackPanel { MaxWidth = 900 * u };
            var ask = new TextBlock
            {
                Text = "Which castle are you about to click? The one in the middle of your Atlas - the castle you start from.", FontSize = 17 * u,
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8 * u),
            };
            ask.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
            list.Children.Add(ask);
            var error = new TextBlock { FontSize = 13 * u, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6 * u, 0, 0) };
            error.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
            void Choose(int index)
            {
                if (hintFor?.Invoke(index) is not { } line)
                {
                    error.Text = $"There is no castle #{index} in GGG's list (0 to 98).";
                    error.Visibility = Visibility.Visible;
                    return;
                }
                Chosen = index;
                _choosing = false;
                text.Text = line;
                ((UIElement)list.Parent).Visibility = Visibility.Collapsed;
                hintBox.Visibility = Visibility.Visible;
            }
            _choose = Choose;
            var buttons = new WrapPanel();
            foreach (var (index, label) in choices ?? [])
            {
                var b = new Button { Content = label, Padding = new Thickness(12 * u, 7 * u, 12 * u, 7 * u), Margin = new Thickness(0, 0, 6 * u, 6 * u), FontSize = 14 * u, Cursor = Cursors.Hand };
                b.Click += (_, _) => Choose(index);
                buttons.Children.Add(b);
            }
            list.Children.Add(buttons);
            var typed = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4 * u, 0, 0) };
            var or = new TextBlock { Text = "Or its number (the Castle war page shows them):", FontSize = 13.5 * u, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8 * u, 0) };
            or.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceMuted");
            var box = new TextBox { Width = 70 * u, FontSize = 14 * u, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6 * u, 4 * u, 6 * u, 4 * u) };
            var use = new Button { Content = "Use it", Padding = new Thickness(12 * u, 6 * u, 12 * u, 6 * u), Margin = new Thickness(6 * u, 0, 0, 0), FontSize = 14 * u, Cursor = Cursors.Hand };
            void UseTyped()
            {
                if (int.TryParse(box.Text.Trim().TrimStart('#'), out var n)) Choose(n);
                else { error.Text = "Type the castle's number, like 26."; error.Visibility = Visibility.Visible; }
            }
            use.Click += (_, _) => UseTyped();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { UseTyped(); e.Handled = true; } };
            typed.Children.Add(or);
            typed.Children.Add(box);
            typed.Children.Add(use);
            list.Children.Add(typed);
            list.Children.Add(error);
            var note = new TextBlock { Text = "Esc or a right click stops.", FontSize = 12 * u, Margin = new Thickness(0, 8 * u, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "OnSurfaceFaint");
            list.Children.Add(note);
            grid.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 80 * u, 0, 0),
                Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x0E, 0x0F, 0x14)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x6F, 0x7C, 0xFF)),
                BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(10 * u), Padding = new Thickness(18 * u, 14 * u, 18 * u, 14 * u), Child = list,
                Cursor = Cursors.Arrow,
            });
        }
        Content = grid;
        // T166 (his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays fade in and out"): the line and the list fade in as the pick opens
        // (Motion.Appear, MotionPopInMs; at once in Performance mode). The window takes his click from its first moment (its own near-nothing fill is not faded).
        // CLAUDE-CHOICE(castle-pick-closes-at-once): the pick fades in but closes at once, with no closing picture (not Motion.PopIn, whose fading picture of
        // the window would stay over the game for 120 ms) | IMPLIES: the castle's picture, cut from the screen once the pick has gone (round 86), never has a
        // fading line or list in it; the pick never moves his mouse.
        Loaded += (_, _) => Motion.Appear(grid);
        MouseLeftButtonDown += (_, e) =>
        {
            if (_done || _choosing) return;
            _done = true;
            var px = PointToScreen(e.GetPosition(this));
            Close();
            Picked?.Invoke(px);
        };
        MouseRightButtonDown += (_, _) => Stop();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Stop(); };
        Deactivated += (_, _) => Stop();
    }

    /// <summary>
    /// Claude's check runs only (the Castle war page's check, TestMode): the pick window's panel drawn into a picture over a dark stand-in game, never shown -
    /// the list first, and after <paramref name="chooseThen"/> the line that follows a choice.
    /// </summary>
    public static void RenderCheck(string file, Size size, IReadOnlyList<(int Index, string Label)> choices, Func<int, string?> hintFor, int? chooseThen)
    {
        var pick = new CastlePick(new Rect(size), "", choices, hintFor);
        if (chooseThen is { } n) pick._choose?.Invoke(n);
        var panel = (UIElement)pick.Content;
        pick.Content = null;
        var root = new Grid { Width = size.Width, Height = size.Height, Background = new SolidColorBrush(Color.FromRgb(0x12, 0x10, 0x0E)) };
        if (Application.Current?.TryFindResource("AppFont") is FontFamily font) TextElement.SetFontFamily(root, font);
        root.Children.Add(panel);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(file);
        png.Save(stream);
        pick.Close();
    }

    void Stop()
    {
        if (_done) return;
        _done = true;
        Close();
        Stopped?.Invoke();
    }
}

static class CastleNative
{
    public const int GwlExStyle = -20, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000, WmMouseActivate = 0x21, MaNoActivate = 3;
    public const int VkLButton = 0x01;
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
}
