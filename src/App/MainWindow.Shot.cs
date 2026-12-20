using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PoE2PriceTool.App;

/// <summary>
/// --shot: a picture of the whole window as Windows draws it, the browser included (WPF's own snapshot cannot see the browser, which draws itself).
/// For checking the Live search page; the player never needs it.
/// </summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] struct WinRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out WinRect rect);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    const uint RenderFullContent = 2; // PW_RENDERFULLCONTENT: includes what the browser draws itself

    /// <summary>
    /// Claude's check runs only (TestMode), with POE2PT_DIALOG_SHOTS set to a folder: each window Dialog() makes is drawn into "(folder)/(its title).png"
    /// once it shows, and into "(its title) (closing).png" as it closes - a check copy's windows are off the screen, and the UI agent's mockups need
    /// pictures of them. The player's app never has TestMode.
    /// </summary>
    void WatchDialogForShots(Window win)
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_DIALOG_SHOTS") is not { Length: > 0 } dir) return;
        string FileFor(string suffix) => Path.Combine(dir, string.Concat(win.Title.Split(Path.GetInvalidFileNameChars())).Trim() + suffix + ".png");
        win.ContentRendered += (_, _) => win.Dispatcher.BeginInvoke(() => SaveWindowPicture(win, FileFor("")), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        win.Closing += (_, _) => SaveWindowPicture(win, FileFor(" (closing)"));
    }

    static void SaveWindowPicture(Window win, string path)
    {
        if (win.Content is not FrameworkElement root || root.ActualWidth < 1 || root.ActualHeight < 1) return;
        Theme.Motion.Finish(); // the animation pass: a pop-up pictured as it rests, not mid-way through its opening (check runs only)
        var dpi = VisualTreeHelper.GetDpi(root);
        double w = root.ActualWidth + root.Margin.Left + root.Margin.Right, h = root.ActualHeight + root.Margin.Top + root.Margin.Bottom;
        var picture = new DrawingVisual();
        using (var draw = picture.RenderOpen())
        {
            draw.DrawRectangle(win.Background, null, new Rect(0, 0, w, h));
            draw.DrawRectangle(new VisualBrush(root), null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Round(w * dpi.DpiScaleX), (int)Math.Round(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        encoder.Save(file);
        Log.Info($"Window picture: {path}");
    }

    /// <summary>The browsers (WebView2) under an element that are on screen, with some size.</summary>
    static IEnumerable<Microsoft.Web.WebView2.Wpf.WebView2> VisibleBrowsers(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Microsoft.Web.WebView2.Wpf.WebView2 { IsVisible: true, ActualWidth: > 1, ActualHeight: > 1 } view) { yield return view; continue; }
            if (child is UIElement { IsVisible: false }) continue;
            foreach (var inner in VisibleBrowsers(child)) yield return inner;
        }
    }

    void Shot(string path)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        GetWindowRect(hwnd, out var r);
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var old = SelectObject(dc, bitmap);
        var drawn = PrintWindow(hwnd, dc, RenderFullContent);
        SelectObject(dc, old);
        try
        {
            var windows = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            // Off screen, Windows draws only the browser; the window's own drawing comes from WPF, with the browser's part laid on top of it.
            var dpi = VisualTreeHelper.GetDpi(this);
            int px(double v, double scale) => (int)Math.Round(v * scale);
            var own = new RenderTargetBitmap(px(Root.ActualWidth, dpi.DpiScaleX), px(Root.ActualHeight, dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            own.Render(Root);
            var picture = new DrawingVisual();
            using (var draw = picture.RenderOpen())
            {
                draw.DrawImage(own, new Rect(0, 0, Root.ActualWidth, Root.ActualHeight));
                // Every browser on screen (round 18: the Compendium's Skill tree and FilterBlade pages too, not only the trade site's).
                foreach (var b in VisibleBrowsers(Root))
                {
                    var onScreen = b.PointToScreen(new Point(0, 0));
                    var area = new Int32Rect((int)onScreen.X - r.Left, (int)onScreen.Y - r.Top, px(b.ActualWidth, dpi.DpiScaleX), px(b.ActualHeight, dpi.DpiScaleY));
                    if (area.X >= 0 && area.Y >= 0 && area.X + area.Width <= width && area.Y + area.Height <= height)
                        draw.DrawImage(new CroppedBitmap(windows, area), new Rect(b.TranslatePoint(new Point(0, 0), Root), new Size(b.ActualWidth, b.ActualHeight)));
                }
            }
            var source = new RenderTargetBitmap(own.PixelWidth, own.PixelHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            source.Render(picture);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var file = File.Create(path);
            encoder.Save(file);
            Log.Info($"Shot: {path} ({width}x{height}, drawn by Windows: {drawn})");
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
