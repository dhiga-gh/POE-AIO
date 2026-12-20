using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>One base in one rarity: what each step of its bar shows. The line above the table holds the same for every base under it.</summary>
public sealed class GearCell(IReadOnlyList<FilterItem> items, string rarity, FilterPlace place)
{
    public IReadOnlyList<FilterItem> Items { get; } = items;
    public string Rarity { get; } = rarity;
    public FilterPlace Place { get; } = place;
    public IReadOnlyList<GearStep> Steps { get; } = FilterGear.Steps(items[0], rarity, place);
    public GearShow[] Shows { get; private set; } = [];
    /// <summary>He set it himself.</summary>
    public bool Mine { get; private set; }
    /// <summary>The words on a bar of one step ("up to 40"), and the bar's tooltip.</summary>
    public string Words { get; private set; } = "";
    public string Tip { get; private set; } = "";

    public event Action? Changed;

    public void Set(GearShow[] shows, bool mine, string words = "", string tip = "")
    {
        (Shows, Mine, Words, Tip) = (shows, mine, words, tip);
        Changed?.Invoke();
    }

    /// <summary>The bar as it will be, drawn at once; the finished filter says the same a moment later.</summary>
    public void Expect(int? from) => Set(Steps.Select((_, i) => i < Shows.Length && Shows[i] == GearShow.Never ? GearShow.Never : from is { } f && i >= f ? GearShow.On : GearShow.Off).ToArray(),
        true, "", Tip);
}

/// <summary>
/// A cell's bar: one block per step, lit in the rarity's colour from the step it shows from. CLAUDE-CHOICE(gear-bar-lit): lit is shown, dark is not, half-lit is
/// some of it (NeverSink's item level 82 rings) | IMPLIES: a row reads without words; the words are in the tooltip and beside the picked base.
/// The last block is "none" (Dillon 12-17 04:54 UTC: "We also need a none button. You've added an any button, but we need a none button."): outlined, not lit,
/// when nothing of it shows, and a little apart, so it never reads as a tier above 5.
/// </summary>
public sealed class GearBar : FrameworkElement
{
    public static readonly DependencyProperty CellProperty = DependencyProperty.Register(nameof(Cell), typeof(GearCell), typeof(GearBar),
        new PropertyMetadata(null, (d, e) => ((GearBar)d).Cell_Changed(e)));
    public GearCell? Cell { get => (GearCell?)GetValue(CellProperty); set => SetValue(CellProperty, value); }

    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    const double Gap = 2, Apart = 7;
    int _hover = -1;

    public GearBar()
    {
        Height = 26;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        // Redrawn only while it is on the page: a cell outlives the rows that show it.
        Unloaded += (_, _) => { if (Cell is { } c) c.Changed -= Redraw; };
        Loaded += (_, _) => { if (Cell is { } c) { c.Changed -= Redraw; c.Changed += Redraw; Redraw(); } };
    }

    void Cell_Changed(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is GearCell old) old.Changed -= Redraw;
        if (e.NewValue is GearCell now) { now.Changed -= Redraw; now.Changed += Redraw; }
        Redraw();
    }

    void Redraw()
    {
        ToolTip = Cell is { Tip.Length: > 0 } c ? c.Tip : null;
        InvalidateVisual();
    }

    static Color Tint(string rarity) => rarity switch
    {
        "Magic" => Color.FromRgb(0x88, 0x88, 0xFF), "Rare" => Color.FromRgb(0xFF, 0xFF, 0x77), "Unique" => Color.FromRgb(0xE0, 0x84, 0x45), _ => Color.FromRgb(0xDC, 0xDC, 0xE0),
    };

    double NoneWide => ActualWidth < 170 ? 31 : 36;
    /// <summary>What a press there sets: shown from this step up, or null on "none".</summary>
    public int? StepAt(Point p) => At(p.X) is var i && i < (Cell?.Steps.Count ?? 0) ? i : null;

    int At(double x)
    {
        if (Cell is not { Steps.Count: > 0 } c) return 0;
        var steps = ActualWidth - NoneWide - Apart;
        return x >= steps + Apart / 2 ? c.Steps.Count : Math.Clamp((int)(x / (steps / c.Steps.Count)), 0, c.Steps.Count - 1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (At(e.GetPosition(this).X) is var at && at != _hover) { _hover = at; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Cell is not { } cell || cell.Steps.Count == 0 || ActualWidth < 8) return;
        var n = cell.Steps.Count;
        var wide = (ActualWidth - NoneWide - Apart - Gap * (n - 1)) / n;
        var tint = Tint(cell.Rarity);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var i = 0; i < n; i++)
        {
            var show = i < cell.Shows.Length ? cell.Shows[i] : GearShow.Off;
            var r = new Rect(i * (wide + Gap), 0, wide, ActualHeight);
            var hover = i == _hover && show != GearShow.Never;
            Color fill = show switch
            {
                // Dillon 12-17 03:42 UTC of the first drawing: "I'm already a bit overwhelmed looking at it" - lit is a quiet tint, not the game's full colour.
                GearShow.On => Color.FromArgb((byte)(hover ? 0x86 : 0x62), tint.R, tint.G, tint.B),
                GearShow.Some => Color.FromArgb((byte)(hover ? 0x3A : 0x20), tint.R, tint.G, tint.B),
                // CLAUDE-CHOICE(gear-never-dark): a step the base never drops in has no fill and its label nearly out, so it reads as not there | IMPLIES: a level 79
                // base set from 79 lights 79, 81 and 82 only; a press on a dark step still sets that step, which for this base is the same as its first lit one.
                GearShow.Never => Colors.Transparent,
                _ => Color.FromArgb((byte)(hover ? 0x24 : 0x0C), 255, 255, 255),
            };
            dc.DrawGeometry(new SolidColorBrush(fill), null, Round(r, n == 1 ? 8 : i == 0 ? 8 : 3, n == 1 ? 8 : i == n - 1 ? 8 : 3));
            var label = cell.Steps[i].Label;
            if (n == 1) label = cell.Words.Length > 0 ? cell.Words : show switch { GearShow.On => "shown", GearShow.Some => "partly", _ => "shown" };
            var ink = show switch
            {
                GearShow.On => Color.FromRgb(0xF6, 0xF7, 0xFB), GearShow.Some => Color.FromRgb(0xA8, 0xAB, 0xB8), GearShow.Never => Color.FromRgb(0x3A, 0x3C, 0x45),
                _ => hover ? Color.FromRgb(0x9A, 0x9D, 0xAB) : Color.FromRgb(0x62, 0x65, 0x6F),
            };
            Write(label, ink, r);
        }
        var none = new Rect(ActualWidth - NoneWide, 0, NoneWide, ActualHeight);
        var nothing = cell.Shows.Length > 0 && cell.Shows.All(s => s is GearShow.Off or GearShow.Never);
        var over = _hover == n;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(over ? 0x24 : nothing ? 0x14 : 0x0C), 255, 255, 255)), nothing ? new Pen(new SolidColorBrush(Color.FromRgb(0x9A, 0x9D, 0xAB)), 1) : null,
            nothing ? new Rect(none.X + .5, .5, none.Width - 1, none.Height - 1) : none, 8, 8);
        Write("none", nothing ? Color.FromRgb(0xF6, 0xF7, 0xFB) : over ? Color.FromRgb(0x9A, 0x9D, 0xAB) : Color.FromRgb(0x62, 0x65, 0x6F), none);

        void Write(string words, Color ink, Rect r)
        {
            var text = new FormattedText(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, r.Width < 22 ? 10 : 11, new SolidColorBrush(ink), dpi) { MaxTextWidth = Math.Max(8, r.Width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
            dc.DrawText(text, new Point(r.X + .5, (ActualHeight - text.Height) / 2));
        }
        // His own settings carry the app's accent under the bar.
        if (cell.Mine) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x6F, 0x7C, 0xFF)), null, new Rect(0, ActualHeight + 2, ActualWidth, 2), 1, 1);
    }

    static Geometry Round(Rect r, double left, double right)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(r.Left + left, r.Top), true, true);
            c.LineTo(new Point(r.Right - right, r.Top), false, false);
            c.ArcTo(new Point(r.Right, r.Top + right), new Size(right, right), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(r.Right, r.Bottom - right), false, false);
            c.ArcTo(new Point(r.Right - right, r.Bottom), new Size(right, right), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(r.Left + left, r.Bottom), false, false);
            c.ArcTo(new Point(r.Left, r.Bottom - left), new Size(left, left), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(r.Left, r.Top + left), false, false);
            c.ArcTo(new Point(r.Left + left, r.Top), new Size(left, left), 0, false, SweepDirection.Clockwise, false, false);
        }
        g.Freeze();
        return g;
    }
}
