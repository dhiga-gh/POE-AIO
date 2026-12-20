using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace PoE2PriceTool.App;

/// <summary>
/// TM19, Dillon 12-06 16:48: "can we change this heading? Like this white line across everything, which is like the POE2 price tool. Like, can we just
/// put like something that matches the actual app a bit more with like rounded edges and all that?" - the main window and every pop-up Dialog() makes
/// lose Windows' white title bar: the app's own top band is the title bar (drag to move, double-click to maximise or restore, right-click for Windows'
/// window menu, the round minimise / maximise / close buttons in MainWindow.xaml), the corners are rounded, and Windows' resizing and snapping stay.
/// CLAUDE-CHOICE(chrome-windowchrome): WPF's WindowChrome with no caption of its own (CaptionHeight 0) takes the title bar away and keeps Windows'
/// resize border, snapping and the window's own frame; the drag is handed to Windows as a drag of a real title bar (WM_NCLBUTTONDOWN / HTCAPTION) once
/// the pointer moves | IMPLIES: snapping to the screen's edges and sides, dragging a maximised window down to restore it, Win+arrows and Alt+Space all
/// work as before; Windows 11's snap layouts menu over the maximise button does not show (Win+Z still opens it).
/// CLAUDE-CHOICE(chrome-dwm-corners): the corners are Windows 11's own rounded corners (DwmSetWindowAttribute DWMWA_WINDOW_CORNER_PREFERENCE = round),
/// with Windows' shadow, and Windows' 1 px edge drawn in a dark outline colour (DWMWA_BORDER_COLOR), not a rounded border of the app's own drawing |
/// IMPLIES: no see-through window (AllowsTransparency), which would draw the whole window, the moving aurora included, through a slower path and lose
/// Windows' resize and snap; the corners are Windows' radius (8 px), smaller than the cards' 20 px; on Windows 10 the corners stay square.
/// </summary>
public partial class MainWindow
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out ChromePoint point);
    [StructLayout(LayoutKind.Sequential)] struct ChromePoint { public int X, Y; }

    const int DwmCornerPreference = 33, DwmCornerRound = 2, DwmBorderColor = 34;
    const int WmNcLButtonDown = 0xA1, HtCaption = 2;
    const int SmCxSizeFrame = 32, SmCySizeFrame = 33, SmCxPaddedBorder = 92;
    /// <summary>Windows' 1 px window edge: #2E3038 (the Outline over the canvas), as a COLORREF (0x00BBGGRR).</summary>
    const int ChromeEdgeColour = 0x0038302E;
    /// <summary>
    /// CLAUDE-CHOICE(dialog-drag-height): a pop-up is dragged by its top 72 px (its 24 px margin and its 40 px header row, the mock-ups' pop-ups) where
    /// nothing there takes the click (a button, a box) | IMPLIES: the pop-ups' own close X, side switch and search box work as before.
    /// </summary>
    const double DialogDragHeight = 72;

    /// <summary>The main window's title bar: WindowChrome, the corners, the drag, the maximised fit. Called once from the constructor.</summary>
    void SetUpWindowChrome()
    {
        WindowChrome.SetWindowChrome(this, NewChrome());
        SourceInitialized += (_, _) => RoundCorners(this);
        StateChanged += (_, _) =>
        {
            FitMaximized(this);
            var max = WindowState == WindowState.Maximized;
            MaximizeButton.Content = max ? "" : "";
            MaximizeButton.ToolTip = max ? "Restore" : "Maximise";
        };
        DpiChanged += (_, _) => FitMaximized(this);
        TitleDrag.Watch(this, InTitleBar, maximiseOnDoubleClick: true);
        MouseRightButtonUp += (_, e) =>
        {
            if (!InTitleBar(e)) return;
            e.Handled = true;
            var dpi = VisualTreeHelper.GetDpi(this);
            var screen = PointToScreen(e.GetPosition(this));
            SystemCommands.ShowSystemMenu(this, new Point(screen.X / dpi.DpiScaleX, screen.Y / dpi.DpiScaleY));
        };
        Loaded += (_, _) => AuroraCheckShots(); // check runs only (TestMode is set after the constructor, so read at Loaded)
        Loaded += (_, _) => AnimCheckShots(); // check runs only: pictures mid-motion (MainWindow.AnimShot.cs)
    }

    /// <summary>
    /// The title bar is the header's first row (TitleBarRow, with the window buttons beside it) and the window's edge above it; a press there that no
    /// control took (the header's buttons and boxes take their own) moves the window. The Settings card never starts a drag.
    /// </summary>
    bool InTitleBar(MouseEventArgs e)
    {
        if (!TitleBarRow.IsVisible) return false;
        var y = e.GetPosition(TitleBarRow).Y;
        if (y >= TitleBarRow.ActualHeight) return false;
        return e.OriginalSource is not DependencyObject source || !IsUnder(source, SettingsCard);
    }

    static bool IsUnder(DependencyObject element, DependencyObject parent)
    {
        for (var at = element; at != null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (ReferenceEquals(at, parent)) return true;
        return false;
    }

    void WindowMinimize_Click(object sender, RoutedEventArgs args) => SystemCommands.MinimizeWindow(this);

    void WindowMaximize_Click(object sender, RoutedEventArgs args)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    void WindowClose_Click(object sender, RoutedEventArgs args) => Close();

    /// <summary>
    /// A pop-up made by Dialog(): no white title bar, rounded corners, moved by dragging its top (DialogDragHeight), resized at its edges as before. A
    /// pop-up whose content draws no close X of its own ("Prices across the top", "New monitor") gets a row at its top with its title and the round X,
    /// so nothing loses its title or its close.
    /// CLAUDE-CHOICE(dialog-title-row): that row is added only where the pop-up has no X of its own (found by the X glyph, U+E711, on a button in its
    /// content) | IMPLIES: the picker, the outcome editor, New item and Price check the tabs look as they did, without the white bar above them.
    /// </summary>
    void DialogChrome(Window win)
    {
        WindowChrome.SetWindowChrome(win, NewChrome());
        win.SourceInitialized += (_, _) =>
        {
            RoundCorners(win);
            if (win.Content is FrameworkElement content && !HasCloseX(content)) AddTitleRow(win, content);
        };
        win.StateChanged += (_, _) => FitMaximized(win);
        TitleDrag.Watch(win, e => e.GetPosition(win).Y < DialogDragHeight, maximiseOnDoubleClick: false);
    }

    static WindowChrome NewChrome() => new()
    {
        CaptionHeight = 0, // the app's own rows are the title bar (TitleDrag), so no part of the window is Windows' caption
        ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
        GlassFrameThickness = new Thickness(0),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
    };

    static void RoundCorners(Window win)
    {
        var hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd == IntPtr.Zero) return;
        // Windows 11 (build 22000) and later; Windows 10 answers with an error and keeps square corners (nothing to do).
        var round = DwmCornerRound;
        DwmSetWindowAttribute(hwnd, DwmCornerPreference, ref round, sizeof(int));
        var edge = ChromeEdgeColour;
        DwmSetWindowAttribute(hwnd, DwmBorderColor, ref edge, sizeof(int));
    }

    /// <summary>
    /// A maximised window without Windows' frame still reaches past the screen by the frame's width on every side; the window's border keeps its content
    /// on the screen then (0 otherwise).
    /// </summary>
    static void FitMaximized(Window win)
    {
        if (win.WindowState != WindowState.Maximized)
        {
            win.BorderThickness = new Thickness(0);
            return;
        }
        var dpi = VisualTreeHelper.GetDpi(win);
        var at = (uint)Math.Round(96 * dpi.DpiScaleX);
        double x = GetSystemMetricsForDpi(SmCxSizeFrame, at) + GetSystemMetricsForDpi(SmCxPaddedBorder, at);
        double y = GetSystemMetricsForDpi(SmCySizeFrame, at) + GetSystemMetricsForDpi(SmCxPaddedBorder, at);
        win.BorderThickness = new Thickness(x / dpi.DpiScaleX, y / dpi.DpiScaleY, x / dpi.DpiScaleX, y / dpi.DpiScaleY);
    }

    static bool HasCloseX(DependencyObject at)
    {
        if (at is Button { Content: string text } && text == "") return true;
        foreach (var child in LogicalTreeHelper.GetChildren(at))
            if (child is DependencyObject d && HasCloseX(d)) return true;
        return false;
    }

    /// <summary>The title and the round X above a pop-up's own content (CLAUDE-CHOICE(dialog-title-row)), in the content's own side margins.</summary>
    void AddTitleRow(Window win, FrameworkElement content)
    {
        var row = new DockPanel { Margin = new Thickness(Math.Max(content.Margin.Left, 12), 12, Math.Max(content.Margin.Right, 12), 0) };
        var close = new Button
        {
            Content = "", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Close (as Cancel)",
        };
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        row.Children.Add(new TextBlock
        {
            Text = win.Title, Style = (Style)FindResource("TitleSmText"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var shell = new DockPanel { Background = Brushes.Transparent }; // a face, so the check pictures (SaveWindowPicture) draw it at its full size
        DockPanel.SetDock(row, Dock.Top);
        win.Content = null;
        shell.Children.Add(row);
        shell.Children.Add(content);
        win.Content = shell;
        // CLAUDE-CHOICE(title-row-grows-window): a pop-up of a set height grows by the row's height (at most to the screen's work area), so its own content
        // keeps all the room it was laid out for (the check's F6: "Update a base to another item", 640 x 330, lost about 17 px) | IMPLIES: those pop-ups
        // open a little taller than their code says; one sized to its content (SizeToContent) needs nothing.
        if (win.SizeToContent is SizeToContent.Manual or SizeToContent.Width && !double.IsNaN(win.Height))
        {
            row.Measure(new Size(double.IsNaN(win.Width) ? double.PositiveInfinity : win.Width, double.PositiveInfinity));
            var grow = row.DesiredSize.Height;
            win.Height = Math.Min(win.Height + grow, SystemParameters.WorkArea.Height);
            if (win.MinHeight > 0) win.MinHeight = Math.Min(win.MinHeight + grow, win.Height);
        }
    }

    /// <summary>
    /// Moves a window by its own rows: a press that no control took, where the window says its title bar is, hands the drag to Windows once the pointer
    /// has moved a few pixels (so a click or a double-click never starts one); a double-click maximises or restores the main window.
    /// </summary>
    sealed class TitleDrag
    {
        readonly Window _win;
        readonly Func<MouseEventArgs, bool> _inTitleBar;
        readonly bool _maximise;
        Point? _pressedAt;

        TitleDrag(Window win, Func<MouseEventArgs, bool> inTitleBar, bool maximise) => (_win, _inTitleBar, _maximise) = (win, inTitleBar, maximise);

        public static void Watch(Window win, Func<MouseEventArgs, bool> inTitleBar, bool maximiseOnDoubleClick)
        {
            var drag = new TitleDrag(win, inTitleBar, maximiseOnDoubleClick);
            win.MouseLeftButtonDown += drag.Down;
            win.MouseMove += drag.Move;
            win.MouseLeftButtonUp += (_, _) => drag._pressedAt = null;
        }

        void Down(object sender, MouseButtonEventArgs e)
        {
            _pressedAt = null;
            if (!_inTitleBar(e)) return;
            e.Handled = true;
            if (e.ClickCount == 2 && _maximise)
            {
                if (_win.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(_win);
                else if (_win.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip) SystemCommands.MaximizeWindow(_win);
                return;
            }
            if (e.ClickCount == 1) _pressedAt = e.GetPosition(_win);
        }

        void Move(object sender, MouseEventArgs e)
        {
            if (_pressedAt is not { } from) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                _pressedAt = null;
                return;
            }
            var now = e.GetPosition(_win);
            if (Math.Abs(now.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _pressedAt = null;
            var hwnd = new WindowInteropHelper(_win).Handle;
            GetCursorPos(out var cursor);
            ReleaseCapture();
            SendMessage(hwnd, WmNcLButtonDown, (IntPtr)HtCaption, (IntPtr)((cursor.Y << 16) | (cursor.X & 0xFFFF)));
        }
    }

    // ---- Claude's check runs only ----

    /// <summary>
    /// CLAUDE-CHOICE(aurora-check-shots): Claude's check runs only (TestMode) - POE2PT_AURORA_SHOTS=<folder> saves the window's drawing (as --shot draws
    /// it) at the seconds after the start listed in POE2PT_AURORA_AT (say "40,50"), and logs where the aurora's waves are every half second (Aurora.Where)
    /// with the largest step between two logs, to show it moves and never jumps | IMPLIES: the player's app never has TestMode; nothing is saved but the
    /// pictures and log lines.
    /// </summary>
    void AuroraCheckShots()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_AURORA_SHOTS") is not { Length: > 0 } dir) return;
        var start = DateTime.UtcNow;
        var times = (Environment.GetEnvironmentVariable("POE2PT_AURORA_AT") ?? "40,50").Split(',')
            .Select(t => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : -1)
            .Where(s => s >= 0).OrderBy(s => s).ToList();
        double? lastA = null, lastB = null;
        double biggestA = 0, biggestB = 0;
        var log = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        log.Tick += (_, _) =>
        {
            var seconds = (DateTime.UtcNow - start).TotalSeconds;
            var where = Backdrop.Where();
            var parts = where.Split(' ');
            if (double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a)
                && double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b))
            {
                if (lastA is { } la) biggestA = Math.Max(biggestA, Math.Abs(a - la));
                if (lastB is { } lb) biggestB = Math.Max(biggestB, Math.Abs(b - lb));
                (lastA, lastB) = (a, b);
            }
            Log.Info($"Aurora check {seconds:0.0} s: {where} (largest step in half a second so far: A {biggestA:0.0} px, B {biggestB:0.0} px)");
            while (times.Count > 0 && seconds >= times[0])
            {
                var at = times[0];
                times.RemoveAt(0);
                var dpi = VisualTreeHelper.GetDpi(this);
                var bitmap = new RenderTargetBitmap((int)Math.Round(Root.ActualWidth * dpi.DpiScaleX), (int)Math.Round(Root.ActualHeight * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(Root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"aurora_{at:0}s.png");
                using (var file = File.Create(path)) encoder.Save(file);
                Log.Info($"Aurora check picture: {path} ({where})");
            }
        };
        log.Start();
    }
}
