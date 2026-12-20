using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PoE2PriceTool.Pricing;
using Shapes = System.Windows.Shapes;

namespace PoE2PriceTool.App;

/// <summary>
/// The price history pop-up of a header tile. Dillon 12-14: "Can we build in a feature where if you click on one of the top cells, it gives you like a bit
/// of a longer history for it all? Like you can see a trend, like a trend graph for that thing to see how it's been rising." / "Maybe we can add a little
/// button, like in the top right corner of these cells, with a little like chart icon that pulls up the chart, like a little pop-up with an animation. Can
/// we do a fun animation too, where like the line draws itself when you click it?" / "Would love on the little pop-up too to have the different time
/// scales. So like by week, by hour, and by day."
/// The points are Engine.History's (PriceHistory: each hourly pull's price; a day the mean of its hours, a week of its days), in the currency the tile's
/// figure is in.
/// THE LOOK (the chart guide's line chart; the theme's tokens): one indigo line (AccentIndigo, 2 px, round joins) over a 10% wash of it, hairline
/// gridlines, the value at the line's end, a crosshair and a tooltip that follow the pointer; the line draws itself from left to right when the pop-up
/// opens and when the scale changes (0.9 s, easing out; none when the app's motion is limited); Hour, Day and Week in the header's glass switch, Table
/// beside them shows the same points as rows.
/// CLAUDE-CHOICE(history-spans): Hour shows the last 48 hours, Day the last 30 days, Week the last 26 weeks | IMPLIES: the Hour view is two days of
/// hourly points, though seven are kept.
/// </summary>
public partial class MainWindow
{
    enum HistoryScale { Hour, Day, Week }

    /// <summary>CLAUDE-CHOICE(history-scale-kept): the pop-up opens on Hour; a scale picked stays for the next pop-up while the app runs.</summary>
    HistoryScale _historyScale = HistoryScale.Hour;

    sealed record HistoryDot(DateTime Local, double Value, bool Partial, int Hours);

    void HeaderHistory_Click(object sender, RoutedEventArgs args)
    {
        args.Handled = true;
        if (sender is not FrameworkElement { DataContext: HeaderTile tile }) return;
        var id = _e.Rates.ByName(tile.Name)?.Id ?? _e.Names?.Id(tile.Name);
        if (id is null) { StatusText.Text = $"No price history for {tile.Name}: the exchange has no id for it."; return; }
        OpenPriceHistory(tile.Name, id, tile.Currency);
    }

    /// <summary>The points of one scale, oldest first, in the currency (one of it in that currency at each point's own rate).</summary>
    static List<HistoryDot> HistoryDots(PriceHistory history, string id, string currency, HistoryScale scale)
    {
        var raw = scale switch { HistoryScale.Day => history.Daily(id), HistoryScale.Week => history.Weekly(id), _ => history.Hourly(id) };
        var from = scale switch
        {
            HistoryScale.Day => DateTime.Today.AddDays(-30),
            HistoryScale.Week => DateTime.Today.AddDays(-7 * 26),
            _ => DateTime.Now.AddHours(-48),
        };
        var dots = new List<HistoryDot>();
        foreach (var p in raw)
        {
            if (p.Local < from) continue;
            var per = currency switch { "divine" => p.DivineEx, "chaos" => p.ChaosEx, _ => 1 };
            if (!double.IsFinite(per) || per <= 0) continue;
            var v = p.Ex / per;
            if (double.IsFinite(v) && v > 0) dots.Add(new HistoryDot(p.Local, v, p.Partial, p.Hours));
        }
        return dots;
    }

    /// <summary>Clean gridline values over a range: 1, 2, 2.5 or 5 times a power of ten, about four steps.</summary>
    static (double Lo, double Hi, double Step) NiceRange(double min, double max)
    {
        if (max <= min)
        {
            var pad = Math.Abs(max) * 0.05;
            if (pad == 0) pad = 1;
            (min, max) = (min - pad, max + pad);
        }
        var raw = (max - min) / 4;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var f = raw / mag;
        var step = (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * mag;
        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    static string HistoryWhen(DateTime t, HistoryScale scale, bool partial) => scale switch
    {
        HistoryScale.Day => t.ToString("ddd MMM d", CultureInfo.InvariantCulture) + (partial ? " (today so far)" : ""),
        HistoryScale.Week => "week of " + t.ToString("MMM d", CultureInfo.InvariantCulture) + (partial ? " (so far)" : ""),
        _ => t.ToString("ddd MMM d, HH:mm", CultureInfo.InvariantCulture),
    };

    /// <summary>The longest step between two points of a scale that counts as the next one (the line breaks past it).</summary>
    static TimeSpan StepGap(HistoryScale scale) => scale switch { HistoryScale.Day => TimeSpan.FromDays(1.6), HistoryScale.Week => TimeSpan.FromDays(7 * 1.6), _ => TimeSpan.FromHours(1.6) };

    /// <summary>"from the hour before", or where points are missing between the two, "since Mon Dec 14, 12:00".</summary>
    static string StepFrom(HistoryDot was, HistoryDot now, HistoryScale scale) =>
        now.Local - was.Local > StepGap(scale) ? "since " + HistoryWhen(was.Local, scale, false) : $"from the {StepWord(scale)} before";

    static string StepWord(HistoryScale scale) => scale switch { HistoryScale.Day => "day", HistoryScale.Week => "week", _ => "hour" };

    /// <summary>"▲ 2.8%" / "▼ 1.1%" / "0%", and its colour (the header's trend-look).</summary>
    (string Text, Brush Colour) ChangeText(double was, double now)
    {
        var change = now / was - 1;
        var size = Math.Abs(change) * 100;
        if (size < 0.05) return ("0%", (Brush)FindResource("OnSurfaceMuted"));
        var text = (change > 0 ? "▲ " : "▼ ") + size.ToString(size >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "%";
        return (text, (Brush)FindResource(change > 0 ? "VerdictBetter" : "VerdictWorse"));
    }

    /// <summary>The pop-up of one item's prices: a currency's (the exchange's pulls), or with `unique` one of the title bar's uniques' (TrackedUniques, round
    /// 52: "And then we want to track it over time too, see if it's going up, how fast it's going up."), which also says how fast its price moves.</summary>
    void OpenPriceHistory(string name, string id, string currency, bool unique = false)
    {
        PriceHistory Saved() => unique ? _e.TrackedUniques.History : _e.History;
        var word = CurrencyRates.Word(currency);
        var win = Dialog($"Price history - {name}", 880, 580);
        var accent = (Brush)FindResource("AccentIndigo");
        var accentColour = ((SolidColorBrush)accent).Color;
        var surface = (Brush)FindResource("Surface");
        var faint = (Brush)FindResource("OnSurfaceFaint");
        var muted = (Brush)FindResource("OnSurfaceMuted");
        var ink = (Brush)FindResource("OnSurface");
        var hair = (Brush)FindResource("Line");

        var root = new Grid { Margin = new Thickness(22, 16, 22, 14) };
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            root.RowDefinitions.Add(new RowDefinition { Height = h });

        // The head: the item's picture and name, and on the right the latest price, its change over the view, the view's high and low.
        var art = new Image { Tag = name, Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
        art.Loaded += HeaderNamedArt_Loaded;
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Text(name, 17, ink, FontWeights.SemiBold));
        title.Children.Add(Text($"price of one{(unique ? ", not corrupted" : "")}, in {CurrencyRates.Word(currency) switch { "ex" => "exalted orbs", "div" => "divine orbs", _ => "chaos orbs" }}", 12, muted));
        var nowValue = Text("", 26, ink, FontWeights.Bold);
        var nowArt = new Image { Tag = CurrencyArt(currency), Width = 22, Height = 22, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        nowArt.Loaded += HeaderNamedArt_Loaded;
        var heroTop = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { nowValue, nowArt } };
        var overChange = Text("", 13, muted, FontWeights.SemiBold);
        var overWords = Text("", 12, muted, margin: new Thickness(6, 1, 0, 0));
        var heroBottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { overChange, overWords } };
        var hero = new StackPanel { Children = { heroTop, heroBottom } };
        var paceText = Text("", 12, muted, margin: new Thickness(0, 2, 0, 0));
        paceText.HorizontalAlignment = HorizontalAlignment.Right;
        if (unique) hero.Children.Add(paceText);
        DockPanel.SetDock(hero, Dock.Right);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Children = { hero, art, title } };
        root.Children.Add(head);

        // The scales, in the header's glass switch (WayButton: the chosen one SemiBold under the aurora), and Table at the right.
        var wayStyle = (Style)HeaderBand.FindResource("WayButton"); // the header band's own style (MainWindow.xaml)
        Button Way(string text, string tip) => new() { Content = text, Style = wayStyle, Width = 74, Margin = new Thickness(0, 0, 2, 0), ToolTip = tip };
        var hourButton = Way("Hour", unique ? "A point an hour: each hour's search, the last 48 hours" : "A point an hour: each hourly pull's price, the last 48 hours");
        var dayButton = Way("Day", "A point a day: the mean of its hours, the last 30 days (today so far)");
        var weekButton = Way("Week", "A point a week, Monday to Sunday: the mean of its days (this week so far)");
        var tableButton = Way("Table", "The same points as rows, newest first");
        tableButton.Width = 70;
        Border Glass(UIElement child) => new()
        {
            CornerRadius = new CornerRadius(12), Background = (Brush)FindResource("GlassFill"), BorderBrush = (Brush)FindResource("GlassRim"),
            BorderThickness = new Thickness(1), Padding = new Thickness(3), Child = child,
        };
        var scales = Glass(new StackPanel { Orientation = Orientation.Horizontal, Children = { hourButton, dayButton, weekButton } });
        var tableBox = Glass(tableButton);
        DockPanel.SetDock(tableBox, Dock.Right);
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = false, Children = { tableBox, scales } };
        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

        // The chart (drawn in Draw), the table in its place when Table is on, and a line when there are no points.
        var chart = new Canvas { ClipToBounds = true, Background = Brushes.Transparent, MinHeight = 260 };
        var rows = new StackPanel();
        var table = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        var empty = Text("", 13, muted);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.TextAlignment = TextAlignment.Center;
        var plot = new Border
        {
            CornerRadius = new CornerRadius(14), Background = (Brush)FindResource("GlassFill"), BorderBrush = (Brush)FindResource("GlassRim"),
            BorderThickness = new Thickness(1), Padding = new Thickness(8, 10, 8, 6), Child = new Grid { Children = { chart, table, empty } },
        };
        Grid.SetRow(plot, 2);
        root.Children.Add(plot);

        var foot = Text("", 11.5, faint, margin: new Thickness(2, 10, 0, 0));
        foot.TextWrapping = TextWrapping.Wrap;
        Grid.SetRow(foot, 3);
        root.Children.Add(foot);
        win.Content = root;

        // The hover layer: a crosshair, a dot and a tooltip, kept over the drawing (Draw adds them last).
        var cross = new Shapes.Line { Stroke = (Brush)FindResource("OutlineStrong"), StrokeThickness = 1, Visibility = Visibility.Hidden, IsHitTestVisible = false };
        var hoverDot = new Shapes.Ellipse { Width = 11, Height = 11, Fill = accent, Stroke = surface, StrokeThickness = 2, Visibility = Visibility.Hidden, IsHitTestVisible = false };
        var tipValue = Text("", 13, ink, FontWeights.SemiBold);
        var tipWhen = Text("", 11.5, muted);
        var tipChange = Text("", 11.5, muted);
        var tip = new Border
        {
            Background = (Brush)FindResource("SurfaceRaised"), BorderBrush = (Brush)FindResource("GlassRim"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 7), Visibility = Visibility.Hidden, IsHitTestVisible = false,
            Child = new StackPanel { Children = { tipValue, tipWhen, tipChange } },
        };

        List<HistoryDot> dots = [];
        Func<DateTime, double> xOf = _ => 0;
        Func<double, double> yOf = _ => 0;
        var scale = _historyScale;
        var tableOn = false;

        void ShowScale()
        {
            foreach (var (b, s) in new[] { (hourButton, HistoryScale.Hour), (dayButton, HistoryScale.Day), (weekButton, HistoryScale.Week) })
                b.FontWeight = s == scale ? FontWeights.SemiBold : FontWeights.Normal;
            tableButton.FontWeight = tableOn ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void Draw(bool animate)
        {
            var history = Saved();
            dots = HistoryDots(history, id, currency, scale);
            ShowScale();
            var filling = !unique && _e.HistoryFilling ? " Filling in the earlier hours from GGG's exchange history now." : "";
            foot.Text = (unique
                ? $"Each point: one trade search an hour while the app is open - the median of {_e.Settings.Pricing.SampleSize} of the cheapest not corrupted ones listed" +
                  $"{(_e.Settings.Pricing.SkipCheapest > 0 ? $", the {(_e.Settings.Pricing.SkipCheapest == 1 ? "very cheapest" : $"{_e.Settings.Pricing.SkipCheapest} cheapest")} left out" : "")}, at any rolls; a day is the mean of "
                : "Each point: what it traded at on the Currency Exchange in the hour to then, in the market it trades most in (the hours before too when fewer than 10 traded); a day is the mean of ") +
                        $"its hours, a week the mean of its days. Saved back to {(history.First is { } first ? first.ToString("MMM d", CultureInfo.InvariantCulture) : "now")}." + filling;
            // The head's numbers: the latest point, its change since the view's first, the high and the low.
            if (dots.Count > 0)
            {
                var last = dots[^1];
                nowValue.Text = Figure(last.Value);
                if (dots.Count > 1)
                {
                    var (text, colour) = ChangeText(dots[0].Value, last.Value);
                    overChange.Text = text;
                    overChange.Foreground = colour;
                    var span = last.Local - dots[0].Local;
                    var over = scale switch
                    {
                        HistoryScale.Day => Count(span.TotalDays, "day"),
                        HistoryScale.Week => Count(span.TotalDays / 7, "week"),
                        _ => Count(span.TotalHours, "hour"),
                    };
                    static string Count(double v, string unit) => Math.Max(1, (int)Math.Round(v)) is var n && n == 1 ? $"over 1 {unit}" : $"over {n} {unit}s";
                    overWords.Text = $"{over}  ·  high {Figure(dots.Max(d => d.Value))}  ·  low {Figure(dots.Min(d => d.Value))}";
                }
                else { overChange.Text = ""; overWords.Text = $"one {StepWord(scale)} saved so far"; }
            }
            else { nowValue.Text = ""; overChange.Text = ""; overWords.Text = ""; }
            if (unique) (paceText.Text, paceText.Foreground) = PaceText(dots.Select(d => (d.Local, d.Value)).ToList(), word, share: true);

            // The table: newest first, each with its change from the one before.
            rows.Children.Clear();
            for (var i = dots.Count - 1; i >= 0; i--)
            {
                var d = dots[i];
                var row = new DockPanel { Height = 26, Margin = new Thickness(6, 0, 6, 0) };
                var when = Text(HistoryWhen(d.Local, scale, d.Partial), 12.5, muted);
                when.Width = 250;
                when.VerticalAlignment = VerticalAlignment.Center;
                var value = Text($"{Figure(d.Value)} {word}", 12.5, ink, FontWeights.SemiBold);
                value.Width = 140;
                value.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(when);
                row.Children.Add(value);
                if (i > 0 && ChangeText(dots[i - 1].Value, d.Value) is var (ct, cc))
                    row.Children.Add(new TextBlock { Text = $"{ct} {StepFrom(dots[i - 1], d, scale)}", FontSize = 12.5, Foreground = cc, VerticalAlignment = VerticalAlignment.Center });
                rows.Children.Add(row);
            }

            empty.Text = dots.Count > 0 ? "" : $"No {StepWord(scale)}ly prices saved for it yet." + (!unique && _e.HistoryFilling ? "\nFilling in from GGG's exchange history now..." : "");
            table.Visibility = tableOn ? Visibility.Visible : Visibility.Collapsed;
            chart.Visibility = tableOn ? Visibility.Collapsed : Visibility.Visible;

            chart.Children.Clear();
            double w = chart.ActualWidth, h = chart.ActualHeight;
            const double left = 62, right = 78, top = 14, bottom = 26;
            double pw = w - left - right, ph = h - top - bottom;
            if (dots.Count == 0 || pw < 60 || ph < 60) return;

            var (lo, hi, step) = NiceRange(dots.Min(d => d.Value), dots.Max(d => d.Value));
            var t0 = dots[0].Local;
            var span2 = Math.Max(1, (dots[^1].Local - t0).TotalSeconds);
            xOf = t => dots.Count == 1 ? left + pw / 2 : left + (t - t0).TotalSeconds / span2 * pw;
            yOf = v => top + (hi - v) / (hi - lo) * ph;

            // Gridlines and their values (hairlines, the theme's line colour; the values in muted text).
            for (var v = lo; v <= hi + step / 2; v += step)
            {
                var y = Math.Round(yOf(v)) + 0.5;
                chart.Children.Add(new Shapes.Line { X1 = left, X2 = left + pw, Y1 = y, Y2 = y, Stroke = hair, StrokeThickness = 1 });
                var label = Text(Figure(v), 11, muted);
                label.Width = left - 12;
                label.TextAlignment = TextAlignment.Right;
                Canvas.SetLeft(label, 0);
                Canvas.SetTop(label, y - 8);
                chart.Children.Add(label);
            }
            // The times along the bottom: up to six, at least 80 px apart.
            var lastLabelX = double.NegativeInfinity;
            DateTime? lastDay = null;
            var picks = dots.Count == 1 ? [0] : Enumerable.Range(0, 6).Select(k => (int)Math.Round(k * (dots.Count - 1) / 5.0)).Distinct();
            foreach (var i in picks)
            {
                var x = xOf(dots[i].Local);
                if (x - lastLabelX < 80) continue;
                var t = dots[i].Local;
                var text = scale == HistoryScale.Hour
                    ? (lastDay != t.Date ? t.ToString("MMM d HH:mm", CultureInfo.InvariantCulture) : t.ToString("HH:mm", CultureInfo.InvariantCulture))
                    : t.ToString("MMM d", CultureInfo.InvariantCulture);
                lastDay = t.Date;
                var label = Text(text, 11, muted);
                label.Width = 90;
                label.TextAlignment = TextAlignment.Center;
                Canvas.SetLeft(label, Math.Clamp(x - 45, 0, w - 90));
                Canvas.SetTop(label, top + ph + 7);
                chart.Children.Add(label);
                lastLabelX = x;
            }

            // The line and its wash, broken where points are missing (the app was closed and GGG's history was not reached).
            var data = new Canvas { Width = w, Height = h, IsHitTestVisible = false };
            var gap = StepGap(scale);
            var wash = new LinearGradientBrush(Color.FromArgb(46, accentColour.R, accentColour.G, accentColour.B), Color.FromArgb(5, accentColour.R, accentColour.G, accentColour.B), 90);
            var segment = new List<HistoryDot>();
            void Flush()
            {
                if (segment.Count == 1)
                {
                    var dot = new Shapes.Ellipse { Width = 6, Height = 6, Fill = accent };
                    Canvas.SetLeft(dot, xOf(segment[0].Local) - 3);
                    Canvas.SetTop(dot, yOf(segment[0].Value) - 3);
                    data.Children.Add(dot);
                }
                else if (segment.Count > 1)
                {
                    var area = new Shapes.Polygon { Fill = wash };
                    area.Points.Add(new Point(xOf(segment[0].Local), top + ph));
                    foreach (var d in segment) area.Points.Add(new Point(xOf(d.Local), yOf(d.Value)));
                    area.Points.Add(new Point(xOf(segment[^1].Local), top + ph));
                    data.Children.Add(area);
                    var line = new Shapes.Polyline
                    {
                        Stroke = accent, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    };
                    foreach (var d in segment) line.Points.Add(new Point(xOf(d.Local), yOf(d.Value)));
                    data.Children.Add(line);
                }
                segment.Clear();
            }
            foreach (var d in dots)
            {
                if (segment.Count > 0 && d.Local - segment[^1].Local > gap) Flush();
                segment.Add(d);
            }
            Flush();
            chart.Children.Add(data);

            // The end: a dot ringed in the surface colour (hollow while the day or week is still running) and its value beside it.
            var end = dots[^1];
            var endDot = new Shapes.Ellipse
            {
                Width = 11, Height = 11, Fill = end.Partial ? surface : accent, Stroke = end.Partial ? accent : surface, StrokeThickness = 2, IsHitTestVisible = false,
            };
            Canvas.SetLeft(endDot, xOf(end.Local) - 5.5);
            Canvas.SetTop(endDot, yOf(end.Value) - 5.5);
            var endLabel = new StackPanel { IsHitTestVisible = false };
            endLabel.Children.Add(Text(Figure(end.Value), 12.5, ink, FontWeights.SemiBold));
            if (end.Partial) endLabel.Children.Add(Text("so far", 10.5, muted));
            Canvas.SetLeft(endLabel, xOf(end.Local) + 10);
            Canvas.SetTop(endLabel, yOf(end.Value) - 9);
            chart.Children.Add(endDot);
            chart.Children.Add(endLabel);
            foreach (var e in new UIElement[] { cross, hoverDot, tip }) chart.Children.Add(e);

            // The line draws itself: the drawing's clip opens from the left edge to the right (Dillon 12-14: "where like the line draws itself when you click it").
            // CLAUDE-CHOICE(history-draw-ms): 900 ms, easing out; the end dot and its value fade in as the line reaches them | IMPLIES: none of it when
            // the app's motion is limited (Motion.Limited) or in a check run's still picture.
            if (animate && !Theme.Motion.Limited)
            {
                var clip = new RectangleGeometry(new Rect(0, 0, left, h));
                data.Clip = clip;
                clip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(new Rect(0, 0, left, h), new Rect(0, 0, w, h), TimeSpan.FromMilliseconds(900))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
                foreach (var e in new UIElement[] { endDot, endLabel })
                {
                    e.Opacity = 0;
                    e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(700) });
                }
            }
        }

        // The crosshair finds the nearest point to the pointer; the tooltip gives its value, when, and its change from the point before.
        chart.MouseMove += (_, e) => HoverAt(e.GetPosition(chart).X);
        void HoverAt(double px)
        {
            if (dots.Count == 0) return;
            var i = Enumerable.Range(0, dots.Count).MinBy(k => Math.Abs(xOf(dots[k].Local) - px));
            var d = dots[i];
            double x = xOf(d.Local), y = yOf(d.Value);
            cross.X1 = cross.X2 = Math.Round(x) + 0.5;
            cross.Y1 = 14;
            cross.Y2 = chart.ActualHeight - 26;
            Canvas.SetLeft(hoverDot, x - 5.5);
            Canvas.SetTop(hoverDot, y - 5.5);
            tipValue.Text = $"{Figure(d.Value)} {word}";
            tipWhen.Text = HistoryWhen(d.Local, scale, d.Partial);
            if (i > 0)
            {
                var (text, colour) = ChangeText(dots[i - 1].Value, d.Value);
                tipChange.Text = $"{text} {StepFrom(dots[i - 1], d, scale)}";
                tipChange.Foreground = colour;
                tipChange.Visibility = Visibility.Visible;
            }
            else tipChange.Visibility = Visibility.Collapsed;
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var tx = x + 14 + tip.DesiredSize.Width > chart.ActualWidth ? x - 14 - tip.DesiredSize.Width : x + 14;
            Canvas.SetLeft(tip, tx);
            Canvas.SetTop(tip, Math.Clamp(y - tip.DesiredSize.Height - 10, 0, Math.Max(0, chart.ActualHeight - tip.DesiredSize.Height)));
            cross.Visibility = hoverDot.Visibility = tip.Visibility = Visibility.Visible;
        }
        chart.MouseLeave += (_, _) => cross.Visibility = hoverDot.Visibility = tip.Visibility = Visibility.Hidden;

        var animateFirst = !(TestMode && Environment.GetEnvironmentVariable("POE2PT_HISTORY_OPEN") is { Length: > 0 });
        var drawn = false;
        chart.SizeChanged += (_, _) => { Draw(animate: !drawn && animateFirst); drawn = true; };
        void Pick(HistoryScale s) { scale = _historyScale = s; Draw(animate: !tableOn); }
        hourButton.Click += (_, _) => Pick(HistoryScale.Hour);
        dayButton.Click += (_, _) => Pick(HistoryScale.Day);
        weekButton.Click += (_, _) => Pick(HistoryScale.Week);
        tableButton.Click += (_, _) => { tableOn = !tableOn; Draw(animate: !tableOn); };

        // New points (the fill finishing, the next hourly pull) draw it again, the line drawing itself only when it had none before.
        void Changed() => Dispatcher.BeginInvoke(() => { var had = dots.Count; Draw(animate: had == 0 && !tableOn); });
        if (unique)
        {
            _e.TrackedUniques.Changed += Changed;
            win.Closed += (_, _) => _e.TrackedUniques.Changed -= Changed;
        }
        else
        {
            _e.HistoryChanged += Changed;
            win.Closed += (_, _) => _e.HistoryChanged -= Changed;
        }
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        Log.Info($"Price history opened: {name} ({scale}, in {word}).");
        if (TestMode) HistoryCheck(win, name, () => dots, s => Pick(s), () => { tableOn = !tableOn; Draw(false); }, f => HoverAt(chart.ActualWidth * f));
        win.Show();
    }

    /// <summary>
    /// How fast a run of prices moves (TrackedUniques.PaceOf), in words and the trend's colour: "rising about 6.5 div a day", with its share of the price
    /// when asked; "steady" under half a percent a day.
    /// </summary>
    (string Text, Brush Colour) PaceText(IReadOnlyList<(DateTime At, double Value)> points, string word, bool share)
    {
        var muted = (Brush)FindResource("OnSurfaceMuted");
        if (TrackedUniques.PaceOf(points) is not { } pace) return ("too early to say how fast it moves", muted);
        var part = Math.Abs(pace.ShareAday) * 100;
        if (part < 0.5) return ("steady: under 0.5% a day", muted);
        return ($"{(pace.PerDay > 0 ? "rising" : "falling")} about {Figure(Math.Abs(pace.PerDay))} {word} a day" +
                (share ? $" ({part.ToString(part >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture)}% a day)" : ""),
            (Brush)FindResource(pace.PerDay > 0 ? "VerdictBetter" : "VerdictWorse"));
    }

    bool _historyCheckOpened;

    /// <summary>Check runs only (TestMode, from ShowHeader): opens the pop-up of the tile POE2PT_HISTORY_OPEN names, once.</summary>
    void OpenHistoryForCheck(IEnumerable<HeaderTile> tiles)
    {
        if (_historyCheckOpened || Environment.GetEnvironmentVariable("POE2PT_HISTORY_OPEN") is not { Length: > 0 } want) return;
        if (TrackedUniques.Names.Contains(want))
        {
            _historyCheckOpened = true;
            Dispatcher.BeginInvoke(() => OpenPriceHistory(want, TrackedUniques.IdOf(want), "divine", unique: true), DispatcherPriority.ApplicationIdle);
            return;
        }
        if (tiles.FirstOrDefault(t => string.Equals(t.Name, want, StringComparison.OrdinalIgnoreCase)) is not { } tile) return;
        var id = _e.Rates.ByName(tile.Name)?.Id ?? _e.Names?.Id(tile.Name);
        if (id is null) return;
        _historyCheckOpened = true;
        Dispatcher.BeginInvoke(() => OpenPriceHistory(tile.Name, id, tile.Currency), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Check runs only (TestMode): POE2PT_HISTORY_OPEN="&lt;item&gt;" opens that tile's pop-up once the header shows (ShowHeader); with
    /// POE2PT_DIALOG_SHOTS set, a picture mid-way through the line drawing itself, then one of each scale and of the table, each logged
    /// ("PRICE HISTORY CHECK:"), then it closes.
    /// </summary>
    void HistoryCheck(Window win, string name, Func<List<HistoryDot>> dots, Action<HistoryScale> pick, Action toggleTable, Action<double> hover)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DIALOG_SHOTS") is not { Length: > 0 } dir) return;
        string FileFor(string what) => Path.Combine(dir, string.Concat($"Price history - {name} ({what})".Split(Path.GetInvalidFileNameChars())) + ".png");
        void Report(string what)
        {
            var d = dots();
            Log.Info($"PRICE HISTORY CHECK: {name} {what}: {d.Count} points" + (d.Count > 0
                ? $", {d[0].Local:MMM d HH:mm} {Figure(d[0].Value)} .. {d[^1].Local:MMM d HH:mm} {Figure(d[^1].Value)}{(d[^1].Partial ? " (so far)" : "")}, " +
                  $"low {Figure(d.Min(x => x.Value))}, high {Figure(d.Max(x => x.Value))}" : ""));
        }
        var steps = new List<(int Ms, Action Do)>
        {
            (2500, () => { pick(HistoryScale.Hour); }),
            (2850, () => SaveWindowPicture(win, FileFor("Hour, drawing"))),
            (4500, () => { SaveWindowPicture(win, FileFor("Hour")); Report("Hour"); hover(0.55); }),
            (4800, () => { SaveWindowPicture(win, FileFor("Hour, hover")); pick(HistoryScale.Day); }),
            (6500, () => { SaveWindowPicture(win, FileFor("Day")); Report("Day"); pick(HistoryScale.Week); }),
            (8200, () => { SaveWindowPicture(win, FileFor("Week")); Report("Week"); pick(HistoryScale.Hour); toggleTable(); }),
            (9100, () => { SaveWindowPicture(win, FileFor("Table")); win.Close(); }),
        };
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        var next = 0;
        // waits for the history's fill first (up to 90 s), so the pictures show every point the copy's cache gives
        var ready = DateTime.MinValue;
        timer.Tick += (_, _) =>
        {
            if (ready == DateTime.MinValue)
            {
                if (_e.HistoryFilling && DateTime.UtcNow - started < TimeSpan.FromSeconds(90)) return;
                ready = DateTime.UtcNow;
            }
            var ms = (DateTime.UtcNow - ready).TotalMilliseconds;
            while (next < steps.Count && ms >= steps[next].Ms) steps[next++].Do();
            if (next >= steps.Count) timer.Stop();
        };
        timer.Start();
    }
}
