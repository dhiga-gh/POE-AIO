using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Overlay;

/// <summary>What the button and the price step show. Title and Sub: the button's two lines. On: the highlight is on. Again: the page is read, so it can be
/// read again. Step: the price step's two lines, null when there is none; Picked: they name a line picked in the app, and the right end takes it off.
/// CanDismiss: the x is there (not while a page is read or priced: a press on the button stops that). Away: put away on this page, the eye alone.</summary>
public sealed record BarView(string Title, string Sub, bool On = false, bool Again = false, (string Title, string Sub)? Step = null, bool Picked = false, bool CanDown = false, bool CanUp = false)
{
    public bool CanDismiss { get; init; }
    public bool Away { get; init; }
    public static readonly BarView PutAway = new("", "") { Away = true };
}

/// <summary>
/// The button on the game's Waystones tab and the price step beside it (WaystoneBar.xaml). It takes clicks and never the focus: the game stays the window in
/// front (WS_EX_NOACTIVATE), and a click beside its panes goes to the game, as nothing is drawn there.
/// Round 64: the same on the Tablets page, and in his shop right of "Earnings (Remove-only)", above his tabs, with no step (PageLayout.Button, Step).
/// </summary>
public partial class WaystoneBar : Window
{
    IntPtr _hwnd;
    Rect _over;
    BarView? _shown;
    PageLayout? _layout;

    /// <summary>The button; the round arrow (read the page again); the price step down and up (up is the x while a line of the app's card is picked); the x that
    /// puts the overlay away on this page, and the eye that brings it back.</summary>
    public event Action? MainPressed, AgainPressed, DownPressed, UpPressed, DismissPressed, BackPressed;

    public WaystoneBar()
    {
        InitializeComponent();
        LayOut(PageLayout.Waystones);
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(_hwnd, GwlExStyle, GetWindowLong(_hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate);
            HwndSource.FromHwnd(_hwnd)?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (msg != WmMouseActivate) return IntPtr.Zero;
                handled = true;
                return new IntPtr(MaNoActivate);
            });
        };
    }

    /// <summary>The panes at this page's empty places, from the left one's corner on.</summary>
    void LayOut(PageLayout layout)
    {
        if (ReferenceEquals(layout, _layout)) return;
        _layout = layout;
        _over = default;
        var left = Corner(layout).X;
        Root.Width = layout.Button.X + layout.Button.W - left;
        Root.Height = layout.Button.H;
        Canvas.SetLeft(StepPane, 0);
        Canvas.SetLeft(ButtonPane, layout.Button.X - left);
        Canvas.SetLeft(AwayPane, layout.Button.X - left + layout.Button.W - AwayPane.Width);
        ButtonPane.Width = layout.Button.W;
        ButtonPane.Height = layout.Button.H - 4;
        ShowStep(_stepFree);
    }

    /// <summary>Where the window's corner is on the page, in dots from the grid's corner.</summary>
    static (double X, double Y) Corner(PageLayout layout) => layout.Step is { } step ? (step.X, step.Y) : (layout.Button.X, layout.Button.Y);

    public void Show(BarView v)
    {
        if (v == _shown) return;
        _shown = v;
        MainTitle.Text = v.Title;
        MainSub.Text = v.Sub;
        MainSub.Visibility = v.Sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        OnFill.Visibility = OnLine.Visibility = v.On ? Visibility.Visible : Visibility.Collapsed;
        AgainButton.Visibility = v.Again ? Visibility.Visible : Visibility.Collapsed;
        DismissButton.Visibility = v.CanDismiss ? Visibility.Visible : Visibility.Collapsed;
        // Each line ends before the button at its end.
        MainTitle.Margin = new Thickness(0, 0, v.CanDismiss ? 24 : 0, 0);
        MainSub.Margin = new Thickness(0, 0, v.Again ? 24 : 0, 0);
        ButtonPane.Visibility = v.Away ? Visibility.Collapsed : Visibility.Visible;
        AwayPane.Visibility = v.Away ? Visibility.Visible : Visibility.Collapsed;
        StepPane.Tag = v.Step is not null;
        StepTitle.Text = v.Step?.Title ?? "";
        StepSub.Text = v.Step?.Sub ?? "";
        DownButton.Visibility = v.Picked ? Visibility.Collapsed : Visibility.Visible;
        DownButton.IsEnabled = v.CanDown;
        UpButton.IsEnabled = v.Picked || v.CanUp;
        UpGlyph.Text = v.Picked ? "" : "";
        ShowStep(_stepFree);
    }

    bool _stepFree = true;

    /// <summary>Under the box of an item in the game: the panes as faint as the page is there (WaystoneRings.Faint).</summary>
    public void Dim(bool button, bool step)
    {
        // (The eye left on a page that is put away is as faint as it ever is: gone under the box.)
        (ButtonPane.Opacity, StepPane.Opacity, AwayPane.IsEnabled) = (button ? WaystoneRings.Faint : 1, step ? WaystoneRings.Faint : 1, !button);
    }

    /// <summary>Whether the price step may be seen: something of the game's may lie over its place.</summary>
    public void ShowStep(bool free)
    {
        _stepFree = free;
        StepPane.Visibility = free && StepPane.Tag is true && _layout?.Step is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Puts the panes in the page's empty places (beside the page numbers; in the shop above his tabs). game: the game's picture in this window's units;
    /// place: the grid, in dots of a game 1440 high.</summary>
    public void PlaceOver(Rect game, TabPlace place, PageLayout layout)
    {
        LayOut(layout);
        var u = game.Height / 1440.0;
        var unit = u * place.Pitch / layout.Measured;
        var corner = Corner(layout);
        var at = new Rect(game.X + place.X * u + corner.X * unit, game.Y + place.Y * u + corner.Y * unit, unit, unit);
        if (Math.Abs(at.X - _over.X) < 0.75 && Math.Abs(at.Y - _over.Y) < 0.75 && Math.Abs(at.Width - _over.Width) < 1e-3) return; // as it stands: no jitter between looks
        _over = at;
        Scale.ScaleX = Scale.ScaleY = unit;
        (Left, Top) = (at.X, at.Y);
    }

    /// <summary>A fade-out of the panes is under way (HideFaded); ShowFaded meanwhile calls it back, and then the window stays.</summary>
    bool _fadingOut;

    /// <summary>
    /// T166 (his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays fade in and out"): the bar appears - the window shown when hidden and its
    /// panes (Root) faded in (Motion.Appear, MotionPopInMs; at once in Performance mode). Nothing when it is already up, so it can be called on every look.
    /// CLAUDE-CHOICE(waystone-bar-fade): the bar fades in when it appears (a page opened, a box of the game's gone from over its place) and out when it goes
    /// (MotionPopOutMs, 120 ms) | IMPLIES: under an item's box the bar fades out over the box for 120 ms instead of vanishing, taking no clicks then; its
    /// faint look under a box (Dim) is as before.
    /// </summary>
    public void ShowFaded()
    {
        if (IsVisible && !_fadingOut && Root.Visibility == Visibility.Visible) return;
        _fadingOut = false;
        Motion.Appear(Root);
        if (!IsVisible) Show();
    }

    /// <summary>The bar goes: its panes stop taking clicks at once and fade out (Motion.Hide, MotionPopOutMs; at once in Performance mode), then the window is
    /// hidden. Nothing when it is hidden or already going, so it can be called on every look.</summary>
    public void HideFaded()
    {
        if (_fadingOut || !IsVisible) return;
        _fadingOut = true;
        Motion.Hide(Root, () =>
        {
            _fadingOut = false;
            if (IsVisible) Hide(); // not when it was closed during the fade (switched off): a closed window cannot be hidden
        });
    }

    void Main_Click(object sender, RoutedEventArgs args) => MainPressed?.Invoke();
    void Again_Click(object sender, RoutedEventArgs args) => AgainPressed?.Invoke();
    void Down_Click(object sender, RoutedEventArgs args) => DownPressed?.Invoke();
    void Up_Click(object sender, RoutedEventArgs args) => UpPressed?.Invoke();
    void Dismiss_Click(object sender, RoutedEventArgs args) => DismissPressed?.Invoke();
    void Back_Click(object sender, RoutedEventArgs args) => BackPressed?.Invoke();

    const int GwlExStyle = -20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000, WmMouseActivate = 0x21, MaNoActivate = 3;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
