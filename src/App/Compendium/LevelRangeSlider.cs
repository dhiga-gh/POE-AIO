using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The item level range over the Modifiers rows (round 79, T152 design 1; his 12-19 17:04 UTC words: "if you look with the modifiers in POE2DB, you can
/// set like minimum eye level and maximum eye level so that you can try and narrow down mods"): a track with two knobs, the part between them in the
/// progress colours (teal to indigo to violet), each knob white with an indigo ring. A drag moves the nearer knob; Changed is raised as it moves.
/// </summary>
public sealed class LevelRangeSlider : FrameworkElement
{
    const double Knob = 15, Pad = 8, Track = 4;
    int _min = 1, _max = 100, _low = 1, _high = 100;
    bool? _draggingLow; // true the low knob, false the high one, null none

    public int Low => _low;
    public int High => _high;
    public event EventHandler? Changed;

    public LevelRangeSlider()
    {
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
    }

    /// <summary>Sets the range's ends and the knobs (no Changed raised).</summary>
    public void Set(int min, int max, int low, int high)
    {
        _min = min;
        _max = Math.Max(min + 1, max);
        _low = Math.Clamp(low, _min, _max);
        _high = Math.Clamp(high, _low, _max);
        InvalidateVisual();
    }

    double XOf(int value) => Pad + (ActualWidth - 2 * Pad) * (value - _min) / (double)(_max - _min);
    int ValueAt(double x) => (int)Math.Round(_min + Math.Clamp((x - Pad) / Math.Max(1, ActualWidth - 2 * Pad), 0, 1) * (_max - _min));

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 220 : Math.Min(available.Width, 220), 22);

    protected override void OnRender(DrawingContext dc)
    {
        var y = ActualHeight / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // the whole strip takes the mouse
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), null,
            new Rect(Pad, y - Track / 2, Math.Max(0, ActualWidth - 2 * Pad), Track), Track / 2, Track / 2);
        var fill = TryFindResource("ProgressFill") as Brush ?? Brushes.SlateBlue;
        double a = XOf(_low), b = XOf(_high);
        if (b > a) dc.DrawRoundedRectangle(fill, null, new Rect(a, y - Track / 2, b - a, Track), Track / 2, Track / 2);
        var ring = new Pen(TryFindResource("AccentIndigo") as Brush ?? Brushes.SlateBlue, 2);
        foreach (var x in new[] { a, b })
            dc.DrawEllipse(Brushes.White, ring, new Point(x, y), Knob / 2 - 1, Knob / 2 - 1);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var x = e.GetPosition(this).X;
        // the nearer knob; on one spot, the side the press is on
        double a = XOf(_low), b = XOf(_high);
        _draggingLow = Math.Abs(x - a) < Math.Abs(x - b) || (Math.Abs(x - a) == Math.Abs(x - b) && x < a);
        CaptureMouse();
        MoveTo(x);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_draggingLow is not null && IsMouseCaptured) MoveTo(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _draggingLow = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _draggingLow = null;

    void MoveTo(double x)
    {
        var v = ValueAt(x);
        int low = _low, high = _high;
        if (_draggingLow == true) low = Math.Min(v, _high);
        else high = Math.Max(v, _low);
        if (low == _low && high == _high) return;
        _low = low;
        _high = high;
        InvalidateVisual();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
