using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace PoE2PriceTool.App.Theme;

/// <summary>
/// The design's "full" radius (RadiusFull, 999 - a pill, rounded-full in the mock-ups) as WPF should draw it: a pill whose ends are half circles.
/// WPF scales a corner radius larger than its box down on each axis apart, so a 200 x 40 button with radius 999 became an oval and a 40-high row with
/// a combo box got pointed ends (the price tool session's review U1, finding 6). Every Border whose four radii are 500 or more is kept, whenever its
/// size changes, at half its smaller side - the buttons, chips, pills and rows the shared look and the screens draw with RadiusFull or 999, in every
/// window, with no change to any of them.
/// CLAUDE-CHOICE(pill-corners): one class handler on Border's SizeChanged, registered when the app's assembly loads, the 500 mark telling a pill from
/// a rounded card (cards use 8-28) | IMPLIES: a Border given 500 or more on purpose for another shape becomes a pill too; a trigger that later sets
/// such a Border's radius to a small value is overridden at its next size change (none in the app's styles does).
/// </summary>
static class PillCorners
{
    static readonly DependencyProperty IsPillProperty =
        DependencyProperty.RegisterAttached("IsPill", typeof(bool), typeof(PillCorners), new PropertyMetadata(false));

#pragma warning disable CA2255 // The app's own assembly: the handler must be in place before the first window lays out.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register() =>
        EventManager.RegisterClassHandler(typeof(Border), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnSizeChanged));

    static void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is not Border b) return;
        var r = b.CornerRadius;
        var pill = (bool)b.GetValue(IsPillProperty) || (r.TopLeft >= 500 && r.TopRight >= 500 && r.BottomRight >= 500 && r.BottomLeft >= 500);
        if (!pill) return;
        b.SetValue(IsPillProperty, true);
        var half = Math.Max(0, Math.Min(b.ActualWidth, b.ActualHeight) / 2);
        if (Math.Abs(r.TopLeft - half) > 0.01 || Math.Abs(r.BottomRight - half) > 0.01) b.CornerRadius = new CornerRadius(half);
    }
}
