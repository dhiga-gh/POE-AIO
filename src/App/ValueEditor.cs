using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace PoE2PriceTool.App;

/// <summary>One segment of the value editor's ladder: a tier's name ("T7"), the range it rolls (Lo..Hi), whether the item's level allows it (drawn dashed
/// when not; the handle goes there all the same), and the words over its segment when the mouse rests on it (null = none).</summary>
public sealed record LadderTier(string Name, double Lo, double Hi, bool Allowed = true, string? Note = null);

/// <summary>
/// The app's one value editor: a number box he types in, and to its right the tier ladder (USL3, his pick). Dillon 12-06 ~17:5x: "I'd love to have the
/// ability to hand enter numbers, but then having the slider to the right of it, pretty much across the board in the app"; after the first slider: "we
/// have this nice frosted glass look with Aurora, and we're just doing this like solid color, like clunky looking slider" / "instead of like it being
/// like a circle, to make it like a rounded rectangle, and then it just said the number you're trying to put in there"; of the takes: "Personally, I like
/// USL3. The only note, again, is just that what does this look like on the screen? Because there's not that much space for it."
/// THE LOOK (design/mockups/16e_header_tiles_theme.png, its bottom half - Dillon 12-06: "Yeah, those look better. Let's go with those."), from the
/// app's Tokens.xaml brushes: the track is the line's tiers as faint glass segments (Glass, white 6%, under a white 8% ring, 3 px apart, 10 px tall),
/// worst on the left to best on the right (his "it goes T8 to T1"); the tier the value is in lit with ProgressFill (teal, indigo, violet - the aurora on
/// the selection only); tiers above the item level dashed with no fill, and the handle reaches them too (Dillon 12-12 20:40 UTC, of a level 72 crossbow's
/// physical damage whose handle stopped at T3: "I can't take this above tier 3. You need to fix this."); the tiers' names under the segments (10 px), the
/// current one bright (all of them only where each segment is at least 24 px wide, else the current one alone); the handle a dark glass pill 18 px tall
/// in a 1 px ProgressFill ring holding the number (11.5 px bold; his "shrink the size of the little bubble"); the box a 48 x 30 pill on the left.
/// Two kinds: a value (each segment spans its tier's range; dragging past a tier's top moves into the next tier, the number following), and a tier
/// floor (`tierMode`: each segment one step; the value is the segment's place, 0 = the leftmost; the box and the handle say it as the caller's words).
/// Typing a number moves the handle (a number outside every range is kept as typed - the handle stops at the end). Changing: every move. Committed: once
/// the value is settled - the handle let go, an arrow key, Enter in the box, or the box left.
/// WHERE IT IS USED (the round 13 check's F7): every number that belongs to a modifier line - an affix's, a total of affixes' (a pseudo modifier's "at
/// least"), an augment's or a corruption's - is set with this control wherever the app sets it (the price check's ✎ line editor and its picker's
/// sliders, the crafting base builder's and outcome editor's line sliders and their pickers). Numbers that are not a modifier line's stay plain number
/// boxes: the item level, the sockets, the defences' and figures' "at least" boxes, the live search's price boxes.
/// CLAUDE-CHOICE(value-editor-scope): "across the board" read as every modifier line's number; the item level, sockets, figures and prices keep
/// plain boxes (they have no tiers to draw a ladder from) | IMPLIES: those boxes look as before; a later wish for a slider on them is a new control.
/// CLAUDE-CHOICE(ladder-above-level-reachable): the handle, its drag and the arrow keys go to the last tier whatever the item level; a tier above it
/// keeps its dashed ring and says the level it needs when the mouse rests on it, its name in the other names' gray (it was nearly black, which read as
/// locked) | IMPLIES: the ladder agrees with the picker, whose gray tiers "can still be chosen" (tier-above-level-dim); a search can ask for a roll his own
/// item could never have - which is the point: what a better one sells for.
/// </summary>
public sealed class ValueEditor : Grid
{
    const double Gap = 3, SegHeight = 10, HandleHeight = 18, MinNameWidth = 24;
    readonly IReadOnlyList<LadderTier> _tiers;
    readonly bool _tierMode;
    readonly int _decimals;
    readonly double _step;
    readonly Func<double, string> _format, _thumb;
    readonly Func<string, double?> _parse;
    readonly Canvas _canvas = new() { Background = Brushes.Transparent, Height = HandleHeight + 16, ClipToBounds = false, Focusable = true, Cursor = Cursors.Hand };
    readonly List<Rectangle> _segments = [];
    readonly List<TextBlock> _names = [];
    readonly Border _handle;
    readonly TextBlock _handleText;
    bool _dragging, _setting, _moved;
    double _grab, _pressX;
    double _committed;
    // True when the tiers' numbers rise from the worst (left) to the best (right); false for a family whose numbers fall as its tiers get better.
    readonly bool _rising;
    // The theme's brushes (Tokens.xaml), looked up once (F6): the aurora, the glass, the rings, the names' colours.
    readonly Brush _aurora, _glass, _ring, _nameOn, _nameOff;
    static readonly Brush LitRing = Frozen(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

    /// <summary>The box he types in (the shared NumberBox).</summary>
    public TextBox Box { get; }
    /// <summary>The ladder (it takes the keyboard's arrows).</summary>
    public FrameworkElement Ladder => _canvas;
    /// <summary>The value as it stands: a number, or (a tier floor) the segment's place.</summary>
    public double Value { get; private set; }
    /// <summary>False while the box holds something that is not a number.</summary>
    public bool Valid { get; private set; } = true;
    public event Action<double>? Changing;
    public event Action<double>? Committed;

    public ValueEditor(IReadOnlyList<LadderTier> tiers, int decimals, double value, bool tierMode = false, Func<double, string>? format = null,
        Func<string, double?>? parse = null, Func<double, string>? thumb = null, double boxWidth = 48, double ladderWidth = double.NaN)
    {
        _tiers = tiers.Count > 0 ? tiers : [new LadderTier("", 0, 1)];
        _tierMode = tierMode;
        _decimals = tierMode ? 0 : Math.Clamp(decimals, 0, 2);
        _step = tierMode ? 1 : Math.Pow(10, -_decimals);
        var pattern = _decimals == 0 ? "0" : "0." + new string('#', _decimals);
        _format = format ?? (v => v.ToString(pattern, CultureInfo.InvariantCulture));
        _parse = parse ?? (s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
        _thumb = thumb ?? _format;
        Value = value;
        _committed = value;
        _rising = (_tiers[^1].Lo + _tiers[^1].Hi) >= (_tiers[0].Lo + _tiers[0].Hi) && (_tiers.Count > 1 || _tiers[0].Hi >= _tiers[0].Lo);
        _aurora = Res("ProgressFill", Brushes.MediumPurple);
        _glass = Res("Glass", Brushes.Transparent);
        _ring = Res("Outline", Brushes.Gray); // 16e: the segments' white 8% ring
        _nameOn = Res("OnSurface", Brushes.White);
        _nameOff = Res("OnSurfaceFaint", Brushes.Gray); // 16e: the names #62656F, those above the item level too (ladder-above-level-reachable)

        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(ladderWidth) ? new GridLength(1, GridUnitType.Star) : new GridLength(ladderWidth) });

        Box = new TextBox { Width = boxWidth, Text = _format(value), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 0) };
        if (Application.Current?.TryFindResource("NumberBox") is Style numberBox) Box.Style = numberBox;
        // 16e: the box a 48 x 30 pill, its number 14 px semibold.
        Box.Height = 30;
        Box.MinHeight = 0;
        Box.Padding = new Thickness(4, 0, 4, 0);
        Box.VerticalContentAlignment = VerticalAlignment.Center;
        Box.FontSize = 14;
        Box.FontWeight = FontWeights.SemiBold;
        Children.Add(Box);

        // The ladder: its segments, their names under them, the handle over them.
        _canvas.Margin = new Thickness(10, 6, 2, 0); // the segments level with the box's middle (16e)
        _canvas.MinWidth = 120;
        SetColumn(_canvas, 1);
        Children.Add(_canvas);
        foreach (var t in _tiers)
        {
            var seg = new Rectangle { Height = SegHeight, RadiusX = 2, RadiusY = 2, StrokeThickness = 1 };
            if (!t.Allowed) seg.StrokeDashArray = [3, 2];
            if (t.Note != null) seg.ToolTip = t.Note;
            _segments.Add(seg);
            _canvas.Children.Add(seg);
            var name = new TextBlock { Text = t.Name, FontSize = 10, TextAlignment = TextAlignment.Center, ToolTip = t.Note };
            _names.Add(name);
            _canvas.Children.Add(name);
        }
        _handleText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = _nameOn, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        // 16e: the handle a dark glass pill (the surface at 92%, top to bottom) in a 1 px ProgressFill ring - the aurora on the selection only.
        var dark = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        dark.GradientStops.Add(new GradientStop(Color.FromArgb(0xEB, 0x1D, 0x1F, 0x26), 0));
        dark.GradientStops.Add(new GradientStop(Color.FromArgb(0xEB, 0x15, 0x16, 0x1D), 1));
        dark.Freeze();
        _handle = new Border
        {
            Height = HandleHeight, MinWidth = 26, CornerRadius = new CornerRadius(6), Background = dark, Padding = new Thickness(6, 0, 6, 0),
            BorderBrush = _aurora, BorderThickness = new Thickness(1), Child = _handleText,
        };
        _canvas.Children.Add(_handle);

        _canvas.SizeChanged += (_, _) => Draw();
        _handle.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) Draw();
        };
        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            _canvas.Focus();
            var x = e.GetPosition(_canvas).X;
            _pressX = x;
            // F8 (the round 13 check): a press on the handle takes hold of it at the middle of what it stands for - a value's place, a tier floor's
            // segment (its handle sits before it) - so a drag either way changes the tier at the same distance, and a press without a move changes
            // nothing (a value outside every range stays as it is). A press on the track moves the handle there at once.
            var onHandle = e.OriginalSource is DependencyObject source && (ReferenceEquals(source, _handle) || _handle.IsAncestorOf(source));
            _dragging = _canvas.CaptureMouse();
            if (onHandle)
            {
                _grab = (_tierMode ? SegmentLeft(SegmentOf(Value)) + SegmentWidth / 2 : XOf(Value)) - x;
                _moved = false;
            }
            else
            {
                _grab = 0;
                _moved = true;
                Move(ValueAt(x));
            }
            e.Handled = true;
        };
        _canvas.MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var x = e.GetPosition(_canvas).X;
            if (!_moved && Math.Abs(x - _pressX) < 3) return; // a press's own jitter is not a move
            _moved = true;
            Move(ValueAt(x + _grab));
        };
        _canvas.MouseLeftButtonUp += (_, _) =>
        {
            if (!_dragging) return;
            _dragging = false;
            _canvas.ReleaseMouseCapture();
            Commit();
        };
        _canvas.LostMouseCapture += (_, _) =>
        {
            if (!_dragging) return;
            _dragging = false;
            Commit();
        };
        _canvas.KeyDown += (_, e) =>
        {
            var by = e.Key switch { Key.Right or Key.Up => 1, Key.Left or Key.Down => -1, Key.PageUp => 10, Key.PageDown => -10, _ => 0 };
            if (by == 0) return;
            e.Handled = true;
            Move(Stepped(Value, by));
            Commit();
        };
        _canvas.GotKeyboardFocus += (_, _) => Draw();
        _canvas.LostKeyboardFocus += (_, _) => Draw();
        Box.TextChanged += (_, _) =>
        {
            if (_setting) return;
            if (_parse(Box.Text) is not { } typed)
            {
                Valid = false;
                return;
            }
            Valid = true;
            Value = typed;
            using var glide = Theme.Motion.GlideCanvas(_handle); // UAN9: the handle glides to the typed number (150 ms)
            Draw();
            Changing?.Invoke(Value);
        };
        Box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Commit();
        };
        Box.LostKeyboardFocus += (_, _) => Commit();
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.45;
    }

    /// <summary>A brush of the app's theme (Tokens.xaml), or the fallback outside the app.</summary>
    static Brush Res(string key, Brush fallback) => Application.Current?.TryFindResource(key) as Brush ?? fallback;

    static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>A tier's worse end (where its segment starts, on the left) and its better end, whichever way the family's numbers run.</summary>
    double Start(int i) => _rising ? Math.Min(_tiers[i].Lo, _tiers[i].Hi) : Math.Max(_tiers[i].Lo, _tiers[i].Hi);
    double End(int i) => _rising ? Math.Max(_tiers[i].Lo, _tiers[i].Hi) : Math.Min(_tiers[i].Lo, _tiers[i].Hi);
    /// <summary>True when a is better than b (further right on the ladder).</summary>
    bool Better(double a, double b) => _rising ? a > b : a < b;

    /// <summary>The value the handle moved to: the box written, the ladder drawn again, Changing told.</summary>
    void Move(double v)
    {
        v = _tierMode ? Math.Round(v) : Math.Round(v, _decimals);
        if (Math.Abs(v - Value) < _step / 2 && Valid) return;
        Value = v;
        Valid = true;
        _setting = true;
        Box.Text = _format(v);
        _setting = false;
        Draw();
        Changing?.Invoke(Value);
    }

    /// <summary>The value given to Committed, once it differs from the last one given.</summary>
    void Commit()
    {
        if (!Valid || Math.Abs(Value - _committed) < _step / 2) return;
        _committed = Value;
        Committed?.Invoke(Value);
    }

    /// <summary>The last segment, the best tier: the handle reaches it whatever the item level (ladder-above-level-reachable).</summary>
    int Last => _tiers.Count - 1;

    /// <summary>A check run only (TestMode, POE2PT_LINE_DRAG): the handle let go in the middle of the segment named so, as a drag there does (the same
    /// ValueAt, Move and Commit). False when there is no such segment.</summary>
    internal bool CheckDragTo(string tierName)
    {
        for (var i = 0; i < _tiers.Count; i++)
        {
            if (!_tiers[i].Name.Equals(tierName, StringComparison.OrdinalIgnoreCase)) continue;
            Move(ValueAt(SegmentLeft(i) + SegmentWidth / 2));
            Commit();
            return true;
        }
        return false;
    }

    double SegmentWidth => Math.Max(4, (_canvas.ActualWidth - Gap * (_tiers.Count - 1)) / _tiers.Count);
    double SegmentLeft(int i) => i * (SegmentWidth + Gap);

    /// <summary>The segment a value is in (the worse one when two tiers' ranges hold it, as ModTiers.TierForValue counts it), or -1.</summary>
    int SegmentOf(double v)
    {
        if (_tierMode) return (int)Math.Clamp(Math.Round(v), 0, _tiers.Count - 1);
        for (var i = 0; i < _tiers.Count; i++)
            if (v >= Math.Min(_tiers[i].Lo, _tiers[i].Hi) - _step / 2 && v <= Math.Max(_tiers[i].Lo, _tiers[i].Hi) + _step / 2) return i;
        return -1;
    }

    /// <summary>Where on the ladder a value sits (the handle's middle), the ranges read worse end to better end (F8: a family whose numbers fall too).</summary>
    double XOf(double v)
    {
        var w = SegmentWidth;
        if (_tierMode) return SegmentLeft(SegmentOf(v)) + w / 2;
        var i = SegmentOf(v);
        if (i < 0)
        {
            // Outside every range: worse than the first tier (the ladder's start), between two tiers (the gap), or past the last one's best roll.
            if (!Better(v, Start(0))) return SegmentLeft(0);
            var k = 0;
            for (var j = 0; j <= Last; j++)
                if (Better(v, End(j))) k = j;
            return k < Last && !Better(v, Start(k + 1)) ? SegmentLeft(k) + w + Gap / 2 : SegmentLeft(k) + w;
        }
        var span = End(i) - Start(i);
        return SegmentLeft(i) + (Math.Abs(span) < 1e-9 ? w / 2 : (v - Start(i)) / span * w);
    }

    /// <summary>The value a place on the ladder stands for: its segment (the nearest), and inside it the tier's range.</summary>
    double ValueAt(double x)
    {
        var w = SegmentWidth;
        // The segment whose middle is nearest: a tier floor changes tier half a segment and half a gap either side of its middle.
        var i = (int)Math.Clamp(Math.Floor((x + Gap / 2) / (w + Gap)), 0, Last);
        if (_tierMode) return i;
        var frac = Math.Clamp((x - SegmentLeft(i)) / w, 0, 1);
        return Start(i) + frac * (End(i) - Start(i));
    }

    /// <summary>A value an arrow key steps to: one step toward the better end (Right) or the worse (Left), or (a step past its tier's ends) the next
    /// tier's worse end or the last one's better end. A value outside every range moves one step its way (F8: Left never raises it).</summary>
    double Stepped(double v, int by)
    {
        if (_tierMode) return Math.Clamp(Math.Round(v) + Math.Sign(by) * Math.Max(1, Math.Abs(by) / 10), 0, Last);
        var next = Math.Round(v + by * _step * (_rising ? 1 : -1), _decimals);
        var at = SegmentOf(next);
        if (at >= 0) return next;
        var i = SegmentOf(v);
        if (i < 0) return next;
        if (by > 0) return i < Last ? Start(i + 1) : End(i);
        return i > 0 ? End(i - 1) : Start(0);
    }

    /// <summary>The ladder drawn for its width and the value: the segments (the value's lit), the names, the handle.</summary>
    void Draw()
    {
        if (_canvas.ActualWidth < 1) return;
        var w = SegmentWidth;
        var lit = SegmentOf(Value);
        var segTop = (HandleHeight - SegHeight) / 2;
        // 16e: a name under every segment (the handle's tier's bright and bold) - all of them where the widest fits its segment and a gap, else
        // the current one alone.
        var widest = 0.0;
        foreach (var n in _names)
        {
            n.FontWeight = FontWeights.SemiBold;
            n.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, n.DesiredSize.Width);
        }
        var showAll = widest <= w + Gap - 1 || w >= MinNameWidth;
        // The handle first: where it sits decides which lit segments it would hide.
        _handleText.Text = _thumb(Value);
        _handle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // Its width as laid out once it has been (its first measure can come before the app's font reaches it); SizeChanged draws again.
        var hw = Math.Max(_handle.ActualWidth, _handle.DesiredSize.Width);
        // CLAUDE-CHOICE(tier-floor-handle-before): a tier floor's handle sits just before its first accepted tier (its right edge at that segment's left),
        // so the accepted tiers lit to its right all show ("T2+" = T2 and T1 lit beside it) | IMPLIES: the handle covers the next worse tier, which is not
        // accepted.
        var handleLeft = _tierMode
            ? Math.Clamp(SegmentLeft(lit) - hw - 1, -2, Math.Max(-2, _canvas.ActualWidth - hw + 2))
            : Math.Clamp(XOf(Value) - hw / 2, -2, Math.Max(-2, _canvas.ActualWidth - hw + 2));
        // What is lit (16e, Dillon 12-06: "Yeah, those look better. Let's go with those."; the coordinator: "the SELECTION carries the aurora"): a tier
        // floor its accepted tiers - the handle's tier and every better one to its right ("any" every tier); a value its own tier alone, under the
        // handle - the worse tiers stay plain glass (the lead's look at the merged build: no progress-bar run; value-run-when-hidden is gone).
        bool Lit(int i) => _tierMode ? i >= lit : i == lit;
        for (var i = 0; i < _tiers.Count; i++)
        {
            var seg = _segments[i];
            seg.Width = w;
            Canvas.SetLeft(seg, SegmentLeft(i));
            Canvas.SetTop(seg, segTop);
            if (Lit(i))
            {
                // 16e: the selection in ProgressFill at about 58%, a 22% white ring.
                seg.Fill = _aurora;
                seg.Opacity = 0.58;
                seg.Stroke = LitRing;
            }
            else
            {
                seg.Opacity = 1;
                // 16e: faint glass - white 6% (Glass) under a white 8% ring (Outline); a tier above the item level no fill under the same ring, dashed.
                seg.Fill = _tiers[i].Allowed ? _glass : Brushes.Transparent;
                seg.Stroke = _ring;
            }
            var name = _names[i];
            var current = i == lit;
            name.Visibility = name.Text.Length > 0 && (showAll || current) ? Visibility.Visible : Visibility.Collapsed;
            // 16e: the names 10 px, the current one OnSurface, the others #62656F (those above the item level too, ladder-above-level-reachable).
            name.Foreground = current ? _nameOn : _nameOff;
            name.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
            name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var nameWidth = Math.Max(w, name.DesiredSize.Width);
            name.Width = nameWidth;
            Canvas.SetLeft(name, Math.Clamp(SegmentLeft(i) + w / 2 - nameWidth / 2, 0, Math.Max(0, _canvas.ActualWidth - nameWidth)));
            Canvas.SetTop(name, segTop + SegHeight + 4);
        }
        Canvas.SetLeft(_handle, handleLeft);
        Canvas.SetTop(_handle, 0);
        _handle.BorderThickness = new Thickness(_canvas.IsKeyboardFocused || _dragging ? 1.5 : 1); // the ring a little stronger while it is held or has the keys
    }
}
