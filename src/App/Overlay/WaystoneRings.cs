using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Overlay;

/// <summary>A highlighted Waystone: its slot (row after row), its price as a short label, in that price's colour, its currency's picture. Round 64: W and H, the
/// slots it takes (an item of his shop); Rim: the ring's colour, null for a notable item's own (in the shop: ask more, ask less).</summary>
public sealed record SlotRing(int Slot, string Label, Brush Ink, ImageSource? Icon, int W = 1, int H = 1, Brush? Rim = null);

/// <summary>
/// The rings round the highlighted Waystones, over the game's Waystones tab (round 61: "the purpose of just highlighting them in-game ... it's easier to find
/// them"). Clicks go through it to the game, it never takes the focus, and it lies over the grid alone.
/// CLAUDE-CHOICE(tab-ring-and-price): a ring inside the slot and the price at its foot; the other Waystones are left as they are | IMPLIES: the game's own
/// pictures stay readable; what is not ringed is not dimmed.
/// CLAUDE-CHOICE(tab-ring-inside): the ring stands a few dots inside its slot, with no glow | IMPLIES: the lines between the slots stay free, which the
/// looks at the tab need (WaystoneTabEye.RingInset) - they see this window too, and so do his screenshots.
/// </summary>
public sealed class WaystoneRings : Window
{
    readonly Canvas _canvas = new();
    readonly Dictionary<int, (Border Ring, SlotRing Of)> _rings = [];
    IReadOnlyList<SlotRing> _set = [];
    Rect _at;
    double _slot, _inset;

    /// <summary>
    /// How strong what lies under an item's own box is drawn (round 65).
    /// CLAUDE-CHOICE(tab-faint-under-a-box): a quarter, about what the game leaves of the page under its box (a fifth, measured) | IMPLIES: the overlay stays
    /// while he reads an item, as faint as the items round it, and the box's text stays readable.
    /// </summary>
    public const double Faint = 0.25;

    public WaystoneRings()
    {
        Title = "POE AIO - Waystone highlights";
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
            SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate | WsExTransparent);
        };
    }

    /// <summary>Lays the window over the grid. game: the game's picture in this window's units, gameHeight: its height in real dots.</summary>
    public void PlaceOver(Rect game, int gameHeight, TabPlace place, PageLayout layout)
    {
        var u = game.Height / 1440.0;
        var at = new Rect(game.X + place.X * u, game.Y + place.Y * u, WaystonePage.Columns * place.Pitch * u, layout.Rows * place.Pitch * u);
        if (Math.Abs(at.X - _at.X) < 0.75 && Math.Abs(at.Y - _at.Y) < 0.75 && Math.Abs(at.Width - _at.Width) < 0.75 && Math.Abs(at.Height - _at.Height) < 0.75) return; // as it stands
        _at = at;
        (Left, Top, Width, Height) = (at.X, at.Y, at.Width, at.Height);
        _slot = place.Pitch * u;
        _inset = WaystoneTabEye.RingInset(gameHeight) * u;
        Draw();
    }

    public void Show(IReadOnlyList<SlotRing> rings)
    {
        if (rings.SequenceEqual(_set)) return;
        _set = rings;
        Draw();
    }

    /// <summary>Only the rings whose Waystone is in sight: not one that was taken out, nor one the game shows something over (over any of an item's slots).</summary>
    public void InSight(TabState state)
    {
        foreach (var (slot, (ring, of)) in _rings)
        {
            bool shown = true, there = true;
            for (var y = 0; y < of.H; y++)
                for (var x = 0; x < of.W; x++)
                {
                    var i = slot + y * WaystonePage.Columns + x;
                    var here = i < state.Shown.Count && state.Shown[i];
                    shown &= here;
                    there &= here || i < state.Under.Count && state.Under[i];
                }
            var see = there ? Visibility.Visible : Visibility.Hidden;
            if (ring.Visibility != see) ring.Visibility = see;
            var light = shown ? 1 : Faint;
            if (ring.Opacity != light) ring.Opacity = light;
        }
    }

    /// <summary>A fade-out of the rings is under way (HideFaded); ShowFaded meanwhile calls it back, and then the window stays.</summary>
    bool _fadingOut;

    /// <summary>
    /// T166 (his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays fade in and out"): the rings appear as a whole - the window shown when
    /// hidden and its canvas faded in (Motion.Appear, MotionPopInMs; at once in Performance mode). Nothing when they are already up, so it can be called on
    /// every look. A ring that comes or goes while the rest stay (InSight, a new set) changes at once, as before.
    /// CLAUDE-CHOICE(waystone-rings-fade): the rings fade in together when the highlight comes on (his press, a page opened with it on) and out together
    /// when it goes (MotionPopOutMs, 120 ms) | IMPLIES: the rings come and go as one soft step; the looks at the tab, which see this window, read the lines
    /// between the slots, where no ring is drawn (RingInset), faded or not.
    /// </summary>
    public void ShowFaded()
    {
        if (IsVisible && !_fadingOut && _canvas.Visibility == Visibility.Visible) return;
        _fadingOut = false;
        Motion.Appear(_canvas);
        if (!IsVisible) Show();
    }

    /// <summary>The rings go: they fade out (Motion.Hide, MotionPopOutMs; at once in Performance mode), then the window is hidden. Nothing when it is
    /// hidden or already going, so it can be called on every look.</summary>
    public void HideFaded()
    {
        if (_fadingOut || !IsVisible) return;
        _fadingOut = true;
        Motion.Hide(_canvas, () =>
        {
            _fadingOut = false;
            if (IsVisible) Hide(); // not when it was closed during the fade (switched off): a closed window cannot be hidden
        });
    }

    void Draw()
    {
        _canvas.Children.Clear();
        _rings.Clear();
        if (_slot <= 0) return;
        var unit = _slot / 64.75;
        foreach (var r in _set)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (r.Icon is not null) label.Children.Add(new Image { Source = r.Icon, Width = 13 * unit, Height = 13 * unit, Margin = new Thickness(0, 0, 2.5 * unit, 0), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = r.Label, FontSize = 13.5 * unit, FontWeight = FontWeights.SemiBold, Foreground = r.Ink, VerticalAlignment = VerticalAlignment.Center });
            var ring = new Border
            {
                Width = r.W * _slot - 2 * _inset, Height = r.H * _slot - 2 * _inset, CornerRadius = new CornerRadius(5 * unit), BorderThickness = new Thickness(Math.Max(1.5, 2.75 * unit)),
                Child = new Border
                {
                    VerticalAlignment = VerticalAlignment.Bottom, Background = Ground, Padding = new Thickness(0, 0.5 * unit, 0, 1 * unit),
                    Child = new Viewbox { Child = label, StretchDirection = StretchDirection.DownOnly, Height = 18 * unit }, // a long label is drawn smaller, never cut
                    CornerRadius = new CornerRadius(0, 0, 2.5 * unit, 2.5 * unit),
                },
            };
            if (r.Rim is { } rim) ring.BorderBrush = rim;
            else ring.SetResourceReference(Border.BorderBrushProperty, "CurrencyDivine"); // the app's own colour for a notable item on a tab
            Canvas.SetLeft(ring, r.Slot % WaystonePage.Columns * _slot + _inset);
            Canvas.SetTop(ring, r.Slot / WaystonePage.Columns * _slot + _inset);
            _canvas.Children.Add(ring);
            _rings[r.Slot] = (ring, r);
        }
    }

    static readonly Brush Ground = Frozen(Color.FromArgb(0xE0, 0x0E, 0x0F, 0x14)); // the overlays' pane (AltOverlay.xaml)
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    const int GwlExStyle = -20, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
