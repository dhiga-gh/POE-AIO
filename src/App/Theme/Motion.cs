using System.Collections;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Theme;

/// <summary>
/// THE ANIMATION PASS (his 12-06 18:11 UTC: "the app is very rigid because like switching between tabs doesn't have like animation sliding things, like the
/// little pop-ups that occur. Like when you hover over these, like click on things, it's very rigid because there's not animations built into it. So we do
/// want to do an animation pass just to make it look a bit more smooth."; the approved plan design/ANIMATION_PLAN_U.md, UAN1-UAN12, board D-85: "Yeah, that
/// looks good."). The shared pieces every screen turns on in one line, so every place moves the same way; the durations and the curve are Motion.xaml's.
/// What each piece is for (the plan's labels):
///   UAN1 / UAN12  Switch (a TabControl, set by the theme's TabControl style) - whoever changes the page (his click, a live search hit, the agent's command,
///                 any code that sets Pages.SelectedItem) - and Switched(...) for a switch inside a page (the Compendium's sub-tabs and card detail, the stash
///                 tabs, the Item search's browser tabs).
///   UAN2          PopIn(Window) for every pop-up Dialog() makes, PopIn(card, backdrop) / Hide / Settle for Settings over the window.
///   UAN3 / UAN4   Ease (a template part's fill, rim, text colour or opacity eases to the value its triggers set), Press (a button's face dips to 97%).
///   UAN5          RiseNew (rows that are new fade and rise 4 px, 20 ms apart; rows seen before never move), RiseIn (one new thing: a live find).
///   UAN6          ExpandIn (the space grows and the content fades in), Reveal (content that changes in a fixed place grows and fades in).
///   UAN7          NumberChanged / NumberKey (the old number fades out as the new one fades in).
///   UAN8          TipFade (every tooltip and hover card fades in, by the theme's ToolTip style), GrowOnOpen (the stash's hover box grows in).
///   UAN9          GlideCanvas (the value editor's handle glides to a typed number).
///   UAN10         Pulse (the live dot's slow pulse) and Waiting (the waiting bar's breath, set by the theme's ProgressBar) - repeating motions that run only
///                 while on screen and their window is not minimised (Loop).
/// CLAUDE-CHOICE(motion-render-only): every piece moves RenderTransform and Opacity only (no layout each frame), but ExpandIn, which grows a height once,
/// for 160 ms, because "the space grows" (UAN6) | IMPLIES: a page switch, a hover, a rise or a pop-up costs the GPU a few frames and the layout nothing; an
/// editor opening under a line lays its section out again for 160 ms.
/// CLAUDE-CHOICE(motion-never-waits): a value shown is the real one at once and nothing waits for a motion to end - a page's content, a list's rows, a
/// number and a pop-up's content are there from the start, only their look held for the first frame (motion-starts-after-draw) and then drawn fading or
/// moving in; a closing pop-up closes at once and a picture of it fades over the window (a click lands on what is under it); Settings goes at once for the
/// mouse and the keyboard and its picture fades, and the browser it hid comes back when the fade ends | IMPLIES: no click, key or search is held back by
/// an animation; nothing runs while nothing moves (every animation ends by itself; only the live dot's pulse and the waiting bar's breath repeat, and only
/// while they are on screen in a window that is not minimised).
/// CLAUDE-CHOICE(motion-windows-setting): Performance mode is the one switch (his 19:20 UTC words); Windows' own "Animation effects" setting does not turn
/// the app's motion off | IMPLIES: with Windows' animations off the app still moves unless Performance mode is on; Windows' own window open and close
/// animations still follow Windows' setting.
/// </summary>
public static class Motion
{
    // ===================================================================== the switch, the times, the curve

    /// <summary>
    /// Performance mode (Settings.PerformanceMode, set through Aurora.Held - every place the app applies the setting already sets Held): on, UAN1-UAN9 and
    /// UAN12 change at once; UAN10 (the waiting bar, the live dot's pulse) keeps moving - it tells him something. His 19:20 UTC: "Yeah, I think in
    /// performance mode, it should also like limit the animations as well."
    /// </summary>
    public static bool Limited { get; set; }

    /// <summary>The durations (ms) and the shifts, read once from Motion.xaml (merged into the app by Controls.xaml); the numbers here stand in outside the app.</summary>
    static class Times
    {
        static readonly Dictionary<string, double> Read = [];

        static double Get(string key, double fallback)
        {
            if (Read.TryGetValue(key, out var v)) return v;
            v = Application.Current?.TryFindResource(key) is double d ? d : fallback;
            Read[key] = v;
            return v;
        }

        public static double Switch => Get("MotionSwitchMs", 180);
        public static double SwitchShift => Get("MotionSwitchShift", 10);
        public static double PopIn => Get("MotionPopInMs", 160);
        public static double PopOut => Get("MotionPopOutMs", 120);
        public static double PopScale => Get("MotionPopScale", 0.97);
        public static double Hover => Get("MotionHoverMs", 120);
        public static double Press => Get("MotionPressMs", 80);
        public static double PressScale => Get("MotionPressScale", 0.97);
        public static double Select => Get("MotionSelectMs", 150);
        public static double Rise => Get("MotionRiseMs", 180);
        public static double RiseGap => Get("MotionRiseGapMs", 20);
        public static double RiseShift => Get("MotionRiseShift", 4);
        public static double Expand => Get("MotionExpandMs", 160);
        public static double Expander => Get("MotionExpanderMs", 200);
        public static double Number => Get("MotionNumberMs", 250);
        public static double Tip => Get("MotionTipMs", 100);
        public static double Glide => Get("MotionGlideMs", 150);
        public static double Pulse => Get("MotionPulseMs", 1100);
        public static double Lit => Get("MotionLitMs", 900);
    }

    /// <summary>
    /// CLAUDE-CHOICE(rise-stagger-cap): rows rise 20 ms apart up to the tenth; later rows start with the tenth | IMPLIES: a list of 100 new rows is in within
    /// 380 ms, not 2 s; the stagger reads on the first rows, where the eye is.
    /// </summary>
    const int RiseStaggerCap = 10;

    static IEasingFunction? _curve;

    /// <summary>The one curve (Motion.xaml's MotionEase: ease-out, no bounce, no overshoot).</summary>
    static IEasingFunction Curve
    {
        get
        {
            if (_curve != null) return _curve;
            var ease = (EasingFunctionBase?)(Application.Current?.TryFindResource("MotionEase") as EasingFunctionBase)?.Clone() ?? new CubicEase { EasingMode = EasingMode.EaseOut };
            if (ease.CanFreeze) ease.Freeze();
            return _curve = ease;
        }
    }

    static Duration D(double ms) => new(TimeSpan.FromMilliseconds(Math.Max(0, ms)));

    static DoubleAnimation Fade(double? from, double? to, double ms, FillBehavior fill = FillBehavior.Stop) =>
        new() { From = from, To = to, Duration = D(ms), EasingFunction = Curve, FillBehavior = fill };

    // ===================================================================== running an animation (one place, so a check run can stop the clock)

    /// <summary>Every finite animation running now (a check run's picture stops them at a moment: CaptureNext).</summary>
    static readonly Dictionary<AnimationClock, string> Live = [];

    /// <summary>Check runs' log only: the repeating motions (UAN10's loops) running now, of all wished on.</summary>
    public static string LoopCounts()
    {
        int on = 0, running = 0;
        foreach (var weak in LoopList)
            if (weak.TryGetTarget(out var el) && Loops.TryGetValue(el, out var state))
            {
                if (state.On) on++;
                if (state.Running) running++;
            }
        return $"{running} of {on} loops wished on running";
    }

    /// <summary>
    /// Check runs' log only: each running motion's clock - its kind, what it moves, and its time in ms from its start ("-" for one made but not yet ticked)
    /// - or "none" (R11: a picture that says "no motion ran" names any clock of another kind).
    /// </summary>
    public static string LiveClockTimes() =>
        Live.Count == 0 ? "none" : string.Join(", ", Live.Select(c => $"{c.Value} {(c.Key.CurrentTime is { } t ? t.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : "-")}"));

    /// <summary>Check runs only: motions asked for and waiting for their first draw (AfterDraw), so a picture's deadline waits for them (R2).</summary>
    public static int StartsWaiting { get; private set; }

    /// <summary>Check runs only: a picture asked for (CaptureNext) and not yet taken.</summary>
    public static bool CaptureWaiting => _shot != null || _drawing > 0;

    static int _drawing;

    static string Named(object target) => target is FrameworkElement { Name: { Length: > 0 } n } ? $"{target.GetType().Name}:{n}" : target.GetType().Name;

    static AnimationClock Run(IAnimatable target, DependencyProperty dp, AnimationTimeline animation, string kind, Action? done = null)
    {
        var clock = animation.CreateClock();
        Live[clock] = $"{kind} {Named(target)}";
        clock.Completed += (_, _) =>
        {
            Live.Remove(clock);
            done?.Invoke();
        };
        target.ApplyAnimationClock(dp, clock, HandoffBehavior.SnapshotAndReplace);
        Started(kind, target, clock);
        return clock;
    }

    /// <summary>The scale and the shift Motion moves an element by (one TransformGroup of its own, made the first time).</summary>
    sealed class Parts(TransformGroup group, ScaleTransform scale, TranslateTransform shift)
    {
        public readonly TransformGroup Group = group;
        public readonly ScaleTransform Scale = scale;
        public readonly TranslateTransform Shift = shift;
    }

    static readonly ConditionalWeakTable<UIElement, Parts> Ours = new();

    /// <summary>
    /// The element's scale and shift; null when it already has a transform of someone else's (then only its opacity moves).
    /// The scale is about the element's middle (origin), unless the caller sets another.
    /// </summary>
    static Parts? PartsOf(UIElement el)
    {
        if (Ours.TryGetValue(el, out var p) && ReferenceEquals(el.RenderTransform, p.Group)) return p;
        var now = el.RenderTransform;
        if (now != null && !ReferenceEquals(now, Transform.Identity) && !(now is MatrixTransform { IsFrozen: true } m && m.Matrix.IsIdentity)) return null;
        var scale = new ScaleTransform();
        var shift = new TranslateTransform();
        var group = new TransformGroup { Children = { scale, shift } };
        el.RenderTransform = group;
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        p = new Parts(group, scale, shift);
        Ours.AddOrUpdate(el, p);
        return p;
    }

    /// <summary>Loaded (on screen in a window) - a FrameworkElement's own word; any other element, by being visible.</summary>
    static bool IsUp(UIElement el) => el is FrameworkElement f ? f.IsLoaded : el.IsVisible;

    static double BaseOpacity(UIElement el) => el.GetAnimationBaseValue(UIElement.OpacityProperty) is double d ? d : 1;

    // ---- G1: a motion that brings something in starts after the first layout and draw

    /// <summary>
    /// The start values of a motion held from now until it starts (a zero-length animation that keeps its value), so nothing shows its end look first.
    /// </summary>
    sealed class Pending
    {
        readonly List<(IAnimatable Target, DependencyProperty Dp)> _held = [];

        /// <summary>What to put back when the hold is let go without the motion (Performance mode turned on meanwhile: R8, ExpandIn's clip).</summary>
        public Action? OnRelease;

        public void Hold(IAnimatable target, DependencyProperty dp, double value)
        {
            target.BeginAnimation(dp, new DoubleAnimation(value, value, D(0)) { FillBehavior = FillBehavior.HoldEnd });
            _held.Add((target, dp));
        }

        public void Release()
        {
            foreach (var (target, dp) in _held) target.BeginAnimation(dp, null);
            OnRelease?.Invoke();
        }
    }

    /// <summary>
    /// G1 (the lead's check of the merged build: Settings' pop-in was over before it was drawn - 0 animations held at 60 ms): `start` runs at the second frame
    /// the window draws from now (or after 250 ms, whichever comes first), so the first layout and draw of what appears (a pop-up's first open, a page's
    /// first visit) and any work done before it in the same turn are behind it; until then the start values are held.
    /// CLAUDE-CHOICE(motion-starts-after-draw): an appearing motion's clock starts once its first frame is drawn, not when it is asked for | IMPLIES: the
    /// thing shows its start look (faded, small or shifted) for one more frame - about 16 ms - and then moves its whole 160-180 ms however slow its first
    /// layout was; a value shown is still the real one from the start (only its look is held); Performance mode lets the held values go at that moment.
    /// </summary>
    static void AfterDraw(Pending pending, Action start)
    {
        var frames = 0;
        var begun = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        StartsWaiting++;
        void Go()
        {
            if (begun) return;
            begun = true;
            StartsWaiting--;
            CompositionTarget.Rendering -= OnFrame;
            timer.Stop();
            if (Limited) pending.Release();
            else start();
        }
        void OnFrame(object? sender, EventArgs e)
        {
            if (++frames >= 2) Go();
        }
        timer.Tick += (_, _) => Go();
        CompositionTarget.Rendering += OnFrame;
        timer.Start();
    }

    /// <summary>One appearing motion: each part's start value held now, and all of them run together after the first draw (AfterDraw); `done` when the first ends.</summary>
    static void Begin(string kind, Action? done, params (IAnimatable Target, DependencyProperty Dp, double From, Func<AnimationTimeline> Make)[] parts)
    {
        var pending = new Pending();
        foreach (var part in parts) pending.Hold(part.Target, part.Dp, part.From);
        AfterDraw(pending, () =>
        {
            for (var i = 0; i < parts.Length; i++) Run(parts[i].Target, parts[i].Dp, parts[i].Make(), kind, i == 0 ? done : null);
        });
    }

    /// <summary>Fades an element in to its own opacity (FillBehavior Stop: at the end it is its own value again, untouched).</summary>
    static void FadeIn(UIElement el, double ms, string kind, Action? done = null) =>
        Begin(kind, done, (el, UIElement.OpacityProperty, 0, () => Fade(0, null, ms)));

    /// <summary>Fades in and grows from 97% (a pop-up, a hover box, content revealed in place).</summary>
    static void Grow(UIElement el, double ms, string kind, bool fade = true, Point? origin = null)
    {
        var s = Times.PopScale;
        var p = PartsOf(el);
        if (p != null && origin is { } o) el.RenderTransformOrigin = o;
        List<(IAnimatable, DependencyProperty, double, Func<AnimationTimeline>)> parts = [];
        if (fade) parts.Add((el, UIElement.OpacityProperty, 0, () => Fade(0, null, ms)));
        if (p != null)
        {
            parts.Add((p.Scale, ScaleTransform.ScaleXProperty, s, () => Fade(s, null, ms)));
            parts.Add((p.Scale, ScaleTransform.ScaleYProperty, s, () => Fade(s, null, ms)));
        }
        if (parts.Count > 0) Begin(kind, null, [.. parts]);
    }

    /// <summary>
    /// Fades in while moving from `dir` x 10 px to its place (UAN1's motion: dir 1 from the right, -1 from the left); `shift` false: the fade alone.
    /// </summary>
    static void SlideIn(UIElement el, int dir, string kind, bool shift = true)
    {
        var p = shift ? PartsOf(el) : null;
        if (p is null) Begin(kind, null, (el, UIElement.OpacityProperty, 0, () => Fade(0, null, Times.Switch)));
        else
            Begin(kind, null, (el, UIElement.OpacityProperty, 0, () => Fade(0, null, Times.Switch)),
                (p.Shift, TranslateTransform.XProperty, dir * Times.SwitchShift, () => Fade(dir * Times.SwitchShift, null, Times.Switch)));
    }

    // ===================================================================== UAN1 / UAN12: switches between views

    /// <summary>
    /// UAN1 / UAN12 on a TabControl (the theme's TabControl style sets it, so Pages has it): when the page changes - whoever changes it - the new page fades
    /// in moving 10 px from the side it came from, and the underline slides from the old tab to the new one (the template's MotionUnderline).
    /// His 12-06 21:2x UTC (UAN12): "when there's like a pop-up ... more like a live search hit. There's like the screen needs to flip over to it, or if I like
    /// insert an MCP command and it like flips over to it ... But like the switching between things needs the animation."
    /// CLAUDE-CHOICE(switch-any-cause): one motion for every switch, his click or the app's (a live find bringing its tab forward, the in-app agent, --page,
    /// a stash item opened in Price check) - read from the TabControl's own selection change, so nothing that switches pages needs a line of its own |
    /// IMPLIES: a page the app brings forward moves exactly as his click does; the hidden Settings page (which opens the pop-up and switches straight back)
    /// does not move the page at all.
    /// </summary>
    public static readonly DependencyProperty SwitchProperty =
        DependencyProperty.RegisterAttached("Switch", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnSwitchSet));

    public static bool GetSwitch(DependencyObject d) => (bool)d.GetValue(SwitchProperty);
    public static void SetSwitch(DependencyObject d, bool value) => d.SetValue(SwitchProperty, value);

    static void OnSwitchSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TabControl tabs) return;
        tabs.SelectionChanged -= TabsChanged;
        if (e.NewValue is true) tabs.SelectionChanged += TabsChanged;
    }

    static TabItem? TabOf(TabControl tabs, object? item) => item as TabItem ?? (item is null ? null : tabs.ItemContainerGenerator.ContainerFromItem(item) as TabItem);

    static void TabsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabControl tabs || !ReferenceEquals(e.OriginalSource, tabs) || e.RemovedItems.Count == 0 || e.AddedItems.Count == 0) return;
        if (TabOf(tabs, e.RemovedItems[0]) is not { } old || TabOf(tabs, e.AddedItems[0]) is not { } now) return;
        // CLAUDE-CHOICE(switch-hidden-tabs): a switch to or from a tab that is not shown (the empty Settings page, the live searches' bar) does not move |
        // IMPLIES: the cog's Settings pop-up and the page it leaves are not slid; the pop-up has its own motion (UAN2).
        if (old.Visibility != Visibility.Visible || now.Visibility != Visibility.Visible) return;
        if (Limited || !tabs.IsLoaded || !tabs.IsVisible) return;
        var dir = tabs.ItemContainerGenerator.IndexFromContainer(now) >= tabs.ItemContainerGenerator.IndexFromContainer(old) ? 1 : -1;
        // F4 (the fresh check): Windows draws the browser (WebView2) itself and places it only at a layout - a slide (a render transform) would leave it
        // where the first frame put it, 10 px off. CLAUDE-CHOICE(browser-page-no-slide): a page holding a browser on show (Item search) fades in without
        // the 10 px slide, and the browser itself shows at full opacity from the first frame (Windows draws it over the window; it cannot fade) | IMPLIES:
        // Item search's page fades in its own place while its browser is already there; every other page slides as before. R4 (the re-check), read with
        // the slide kept (POE2PT_ANIM_BROWSER_SLIDE=1, dataA/log.txt 19:15:34): the browser's window stayed where a mid-slide layout put it - 2 px off
        // BrowserHost at 0.5 s (window x -19469, BrowserHost -19471), in place only at 1.5 s - so the page with the browser keeps the fade alone.
        if (tabs.Template?.FindName("PART_SelectedContentHost", tabs) is UIElement host) SlideIn(host, dir, "tab", shift: CheckSlideBrowser || !HasBrowser(now.Content as DependencyObject));
        SlideUnderline(tabs, old, now);
    }

    /// <summary>Check runs only (POE2PT_ANIM_BROWSER_SLIDE=1, R4): the page with the browser slides as the others do, to read where its browser lands.</summary>
    public static bool CheckSlideBrowser { get; set; }

    /// <summary>True when a page holds a browser (an HwndHost: a window of its own that Windows draws) that is not hidden or collapsed.</summary>
    static bool HasBrowser(DependencyObject? at)
    {
        if (at is null || at is UIElement { Visibility: not Visibility.Visible }) return false;
        if (at is HwndHost) return true;
        foreach (var child in LogicalTreeHelper.GetChildren(at))
            if (child is DependencyObject d && HasBrowser(d)) return true;
        return false;
    }

    /// <summary>
    /// The active tab's underline slides (DESIGN.md: "the active tab's underline slides"): the TabControl template's MotionUnderline is drawn over the strip
    /// for the 180 ms, from where the old tab's line is (or where it is now, mid-slide) to the new tab's, which shows its own line once it lands.
    /// </summary>
    static void SlideUnderline(TabControl tabs, TabItem old, TabItem now)
    {
        if (tabs.Template?.FindName("MotionUnderline", tabs) is not FrameworkElement line || line.Parent is not Canvas layer) return;
        if (old.Template?.FindName("Underline", old) is not FrameworkElement a || now.Template?.FindName("Underline", now) is not FrameworkElement b) return;
        if (a.ActualWidth < 1 || b.ActualWidth < 1 || !layer.IsVisible) return;
        Rect from, to;
        try
        {
            from = line.HasAnimatedProperties && line.ActualWidth > 0
                ? line.TransformToVisual(layer).TransformBounds(new Rect(line.RenderSize))
                : a.TransformToVisual(layer).TransformBounds(new Rect(a.RenderSize));
            to = b.TransformToVisual(layer).TransformBounds(new Rect(b.RenderSize));
        }
        catch (InvalidOperationException)
        {
            return; // not in one tree (a tab being taken away)
        }
        if (to.Width < 1) return;
        line.Width = to.Width;
        line.Height = to.Height;
        Canvas.SetLeft(line, to.X);
        Canvas.SetTop(line, to.Y);
        if (PartsOf(line) is not { } p) return;
        line.RenderTransformOrigin = new Point(0, 0);
        var ms = Times.Switch;
        double dx = from.X - to.X, sx = from.Width / to.Width;
        // The sliding line shows only while it slides (its own opacity is 0); the new tab's line waits under it. Held at the old place until the page's
        // first frame is drawn, then slid with it (G1).
        Begin("tab", null,
            (p.Shift, TranslateTransform.XProperty, dx, () => Fade(dx, null, ms)),
            (p.Scale, ScaleTransform.ScaleXProperty, sx, () => Fade(sx, null, ms)),
            (line, UIElement.OpacityProperty, 1, () => new DoubleAnimation(1, 1, D(ms)) { FillBehavior = FillBehavior.Stop }),
            (b, UIElement.OpacityProperty, 0, () => new DoubleAnimation(0, 0, D(ms)) { FillBehavior = FillBehavior.Stop }));
    }

    /// <summary>The last key each group showed (Switched, Reveal): a value (a name, a number) as it is, an object only weakly (F9: a closed browser tab's
    /// window, a Compendium row, are not kept alive by it).</summary>
    sealed class LastShown(object key, int? index)
    {
        readonly object? _value = key is string || key.GetType().IsValueType ? key : null;
        readonly WeakReference? _object = key is string || key.GetType().IsValueType ? null : new WeakReference(key);
        public readonly int? Index = index;
        public bool Is(object key) => _value != null ? Equals(_value, key) : _object?.Target is { } o && Equals(o, key);
    }

    static readonly Dictionary<string, LastShown> Shown = [];

    /// <summary>
    /// True when `key` is a new one for the group (and remembers it). F1 (the fresh check): a null key (nothing shown for a moment - a list's ItemsSource
    /// reset clears its selection before it is picked again) is not remembered, so the same view picked again does not count as a switch.
    /// </summary>
    static bool NewKey(string group, object? key, int? index, bool closed, out int? lastIndex)
    {
        Shown.TryGetValue(group, out var last);
        lastIndex = last?.Index;
        if (key is null)
        {
            // R1 (the re-check): a view really closed (its element collapsed or hidden, or the caller says so - an emptied list) forgets what it showed,
            // so the same card or tab opened again slides in; a null while the view stays (a list's ItemsSource reset) is ignored (F1).
            if (closed) Shown.Remove(group);
            return false;
        }
        if (last != null && last.Is(key)) return false;
        Shown[group] = new LastShown(key, index);
        return true;
    }

    /// <summary>
    /// UAN12 inside a page: `el` now shows `key` (a sub-tab, a card's detail, a stash tab, a browser tab). When the key is another than the group's last, it
    /// fades in moving 10 px from the side it came from (by `index`: a higher one comes from the right; without indexes, from the right). The same key
    /// again (a redraw) moves nothing. A null key with the view closed (collapsed or hidden, or `closed`) forgets the last key; a null with it shown does not.
    /// </summary>
    public static void Switched(UIElement el, string group, object? key, int? index = null, bool? closed = null)
    {
        if (!NewKey(group, key, index, closed ?? el.Visibility != Visibility.Visible, out var lastIndex) || Limited || !el.IsVisible && !IsShowing(el)) return;
        var dir = index is { } i && lastIndex is { } j && i < j ? -1 : 1;
        SlideIn(el, dir, "switch");
    }

    /// <summary>
    /// UAN6 in a fixed place: `el` now shows `key` (the crafting page's outcome cases for the picked base); a new key fades it in, growing from 97%
    /// (160 ms); the same key again moves nothing.
    /// </summary>
    public static void Reveal(UIElement el, string group, object? key)
    {
        if (!NewKey(group, key, null, el.Visibility != Visibility.Visible, out _) || Limited) return;
        Grow(el, Times.Expand, "expand");
    }

    /// <summary>An element made visible this moment (Visibility Visible; IsVisible follows only after layout).</summary>
    static bool IsShowing(UIElement el) => el.Visibility == Visibility.Visible && el is FrameworkElement { Parent: UIElement { IsVisible: true } };

    // ===================================================================== UAN2: pop-ups

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    const int DwmTransitionsForceDisabled = 3, GwlExStyle = -20;
    const long WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;

    /// <summary>
    /// UAN2 for a pop-up window (every one Dialog() makes - the picker, the outcome editor, New item, the edit prices window, the price check of tabs, New
    /// monitor ...): it opens with a fade and a grow from 97% (160 ms); it closes at once and a picture of it fades over the window (120 ms).
    /// CLAUDE-CHOICE(popup-close-ghost): the closing fade is a click-through picture of the pop-up (a window of its own that takes no clicks and no focus),
    /// so the pop-up's result reaches the screen behind at once (motion-never-waits); Windows' own closing animation is turned off for that pop-up so the
    /// two do not fade together | IMPLIES: for 120 ms the pop-up's last look fades over the page while the page already takes clicks.
    /// CLAUDE-CHOICE(popup-open-content): the opening fade and grow are the pop-up's content inside its frame (Windows draws the frame and its shadow at once,
    /// with Windows' own opening animation when Windows has animations on) | IMPLIES: the dark frame shows from the first frame and the content grows into it.
    /// </summary>
    public static void PopIn(Window win)
    {
        win.Loaded += (_, _) =>
        {
            if (!Limited && win.Content is UIElement content) Grow(content, Times.PopIn, "popup");
        };
        Ghost? ghost = null;
        win.Closing += (_, e) =>
        {
            ghost = null;
            if (Limited || e.Cancel || !win.IsLoaded || win.WindowState == WindowState.Minimized || VisualTreeHelper.GetChildrenCount(win) == 0) return;
            if (VisualTreeHelper.GetChild(win, 0) is not FrameworkElement face || face.ActualWidth < 1) return;
            ghost = new Ghost(face, win.Left, win.Top, win.ActualWidth, win.ActualHeight, win.Owner, win.Background);
        };
        win.Closed += (_, _) =>
        {
            if (ghost is { } g) g.Show();
            ghost = null;
        };
        win.SourceInitialized += (_, _) =>
        {
            // The pop-up's own closing is the ghost's (popup-close-ghost); its opening keeps Windows' own animation.
            win.Closing += (_, e) =>
            {
                if (Limited || e.Cancel) return;
                var hwnd = new WindowInteropHelper(win).Handle;
                var off = 1;
                if (hwnd != IntPtr.Zero) DwmSetWindowAttribute(hwnd, DwmTransitionsForceDisabled, ref off, sizeof(int));
            };
        };
    }

    /// <summary>A closing pop-up's picture fading over the window (popup-close-ghost): drawn from the pop-up's own visuals, no clicks, no focus.</summary>
    sealed class Ghost(FrameworkElement face, double left, double top, double width, double height, Window? owner, Brush? back)
    {
        public void Show()
        {
            if (owner is { IsLoaded: false } || double.IsNaN(left) || double.IsNaN(top)) return;
            var picture = new VisualBrush(face)
            {
                Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, face.ActualWidth, face.ActualHeight),
            };
            var body = new Grid
            {
                IsHitTestVisible = false,
                // Windows 11's rounded corners (8 px) on the picture too.
                Clip = new RectangleGeometry(new Rect(0, 0, width, height), 8, 8),
                Children =
                {
                    new Rectangle { Fill = back ?? Brushes.Transparent },
                    new Rectangle { Fill = picture, Width = face.ActualWidth, Height = face.ActualHeight, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
                },
            };
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false,
                ResizeMode = ResizeMode.NoResize, Left = left, Top = top, Width = width, Height = height, Content = body, Focusable = false,
                Title = "",
            };
            if (owner != null) w.Owner = owner;
            w.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                var style = (long)GetWindowLongPtr(hwnd, GwlExStyle);
                SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)(style | WsExTransparent | WsExToolWindow | WsExNoActivate));
                var off = 1;
                DwmSetWindowAttribute(hwnd, DwmTransitionsForceDisabled, ref off, sizeof(int));
            };
            w.Show();
            Run(w, UIElement.OpacityProperty, new DoubleAnimation(1, 0, D(Times.PopOut)) { EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd }, "popout",
                () => w.Close());
        }
    }

    sealed class Hiding
    {
        public object HitTest = DependencyProperty.UnsetValue;
        public Action? Then;
    }

    static readonly ConditionalWeakTable<UIElement, Hiding> Hidings = new();

    /// <summary>Where the keyboard was before a pop-up over the window opened (F5: it goes back there when the pop-up closes).</summary>
    static readonly ConditionalWeakTable<UIElement, WeakReference<IInputElement>> FocusBefore = new();

    /// <summary>
    /// UAN2 for a pop-up over the window (Settings): its backdrop dims in (the layer fades in, 160 ms) while the card grows from 97%. A pop-up still fading
    /// out (Hide) is brought back at once. Where the keyboard was before it opened is remembered for Hide (F5).
    /// </summary>
    public static void PopIn(FrameworkElement card, UIElement? backdrop = null)
    {
        if (backdrop != null)
        {
            Unhide(backdrop);
            // R7: set or cleared at every open, so a close never sends the keyboard to an element from an earlier open.
            if (Keyboard.FocusedElement is { } focused && !(focused is DependencyObject d && (ReferenceEquals(d, backdrop) || backdrop.IsAncestorOf(d))))
                FocusBefore.AddOrUpdate(backdrop, new WeakReference<IInputElement>(focused));
            else FocusBefore.Remove(backdrop);
        }
        if (Limited) return;
        if (backdrop != null) FadeIn(backdrop, Times.PopIn, "popup");
        Grow(card, Times.PopIn, "popup", fade: backdrop is null);
    }

    /// <summary>
    /// UAN2's close for a pop-up over the window: it stops taking the mouse and the keyboard at once - the keyboard goes back to where it was before the
    /// pop-up opened, or to the window (F5: a quick Space or Enter must not reach a control of the closing pop-up) - and fades out (120 ms), then is
    /// collapsed and `then` runs (F5: what the pop-up hid, the browser, comes back when it has gone, not under its fade). In Performance mode, or when it is
    /// not on screen, all of it happens at once. Settle(el) finishes one still fading at once (before code asks whether it is open).
    /// </summary>
    public static void Hide(UIElement el, Action? then = null)
    {
        GiveBackKeyboard(el);
        if (Limited || !el.IsVisible)
        {
            Unhide(el);
            el.Visibility = Visibility.Collapsed;
            then?.Invoke();
            return;
        }
        if (Hidings.TryGetValue(el, out var already))
        {
            already.Then += then;
            return;
        }
        // Its own value (not the one its parent gives it), so a face in a window that takes no clicks at this moment takes them again later.
        var hiding = new Hiding { HitTest = el.ReadLocalValue(UIElement.IsHitTestVisibleProperty), Then = then };
        Hidings.AddOrUpdate(el, hiding);
        el.IsHitTestVisible = false;
        Run(el, UIElement.OpacityProperty, new DoubleAnimation { To = 0, Duration = D(Times.PopOut), EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd },
            "popout", () =>
            {
                if (!Hidings.TryGetValue(el, out var now) || !ReferenceEquals(now, hiding)) return;
                Collapse(el);
            });
    }

    /// <summary>
    /// T166 (his pick A of 12-21 21:36 UTC; its list: "the small pop-ups and the overlays fade in and out"): something that appears over the window or the
    /// game (an overlay's face, a panel) - a Hide of it still fading is called back, it is made visible and fades in (MotionPopInMs). Its close is Hide.
    /// Nothing moves in Performance mode.
    /// </summary>
    public static void Appear(UIElement el)
    {
        Unhide(el);
        el.Visibility = Visibility.Visible;
        if (!Limited) FadeIn(el, Times.PopIn, "popup");
    }

    /// <summary>
    /// T166 (his pick A: "the small pop-ups ... fade in and out"): set on a WPF Popup (theme:Motion.PopupFade="True", or SetPopupFade in code). It opens
    /// with its content fading in and growing from 97% (MotionPopInMs); when it closes, a picture of it fades where it was (MotionPopOutMs), the closing
    /// pop-up window's ghost (popup-close-ghost). WPF's own animation (PopupAnimation) is turned off for it and it is made able to fade (AllowsTransparency).
    /// Nothing moves in Performance mode.
    /// CLAUDE-CHOICE(popup-fade-shared): the small pop-ups move on the shared timings and the one curve and stop in Performance mode, in place of WPF's own
    /// fade (its own length, never stopped) | IMPLIES: a menu, a filter pop-up or a colour pick opens as the pop-up windows do; it closes at once for the
    /// mouse and keys (its picture takes no clicks).
    /// </summary>
    public static readonly DependencyProperty PopupFadeProperty =
        DependencyProperty.RegisterAttached("PopupFade", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPopupFadeSet));

    public static bool GetPopupFade(DependencyObject d) => (bool)d.GetValue(PopupFadeProperty);
    public static void SetPopupFade(DependencyObject d, bool value) => d.SetValue(PopupFadeProperty, value);

    static void OnPopupFadeSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup || e.NewValue is not true || e.OldValue is true) return;
        popup.PopupAnimation = PopupAnimation.None;
        popup.AllowsTransparency = true;
        Rect? place = null;
        popup.Opened += (_, _) =>
        {
            place = null;
            if (popup.Child is not FrameworkElement face) return;
            if (!Limited) Grow(face, Times.PopIn, "popup");
            // Where it is on screen, for its closing picture: read once it is laid out, from its untransformed layout (the grow is under way).
            face.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => place = ScreenPlace(face));
        };
        popup.Closed += (_, _) =>
        {
            if (Limited || place is not { } r || popup.Child is not FrameworkElement face || face.ActualWidth < 1) return;
            var owner = popup.PlacementTarget is { } t ? Window.GetWindow(t) : Window.GetWindow(popup);
            new Ghost(face, r.X, r.Y, r.Width, r.Height, owner, Brushes.Transparent).Show();
        };
    }

    /// <summary>An element's place on screen in device-independent units (its layout box, without its render transform), or null when it is not on one.</summary>
    static Rect? ScreenPlace(FrameworkElement el)
    {
        try
        {
            if (VisualTreeHelper.GetParent(el) is not UIElement root || PresentationSource.FromVisual(el) is not { CompositionTarget: { } target }) return null;
            var offset = VisualTreeHelper.GetOffset(el);
            var at = target.TransformFromDevice.Transform(root.PointToScreen(new Point(offset.X, offset.Y)));
            return new Rect(at.X, at.Y, el.ActualWidth, el.ActualHeight);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>A pop-up still fading out (Hide) is collapsed now (and its `then` run), so the code that asks whether it is open is told the truth.</summary>
    public static void Settle(UIElement el)
    {
        if (Hidings.TryGetValue(el, out _)) Collapse(el);
    }

    static void Collapse(UIElement el)
    {
        Hidings.TryGetValue(el, out var hiding);
        Unhide(el);
        el.Visibility = Visibility.Collapsed;
        hiding?.Then?.Invoke();
    }

    /// <summary>The keyboard taken out of a closing pop-up: back to where it was before it opened, else to the pop-up's window.</summary>
    static void GiveBackKeyboard(UIElement el)
    {
        if (!el.IsKeyboardFocusWithin) return;
        if (FocusBefore.TryGetValue(el, out var weak) && weak.TryGetTarget(out var before) && before is UIElement { IsVisible: true, Focusable: true } back
            && !el.IsAncestorOf(back) && Keyboard.Focus(back) == back) return;
        if (Window.GetWindow(el) is { } win)
        {
            FocusManager.SetFocusedElement(win, win);
            Keyboard.Focus(win);
        }
    }

    static void Unhide(UIElement el)
    {
        if (!Hidings.TryGetValue(el, out var hiding)) return;
        Hidings.Remove(el);
        PutBack(el, UIElement.IsHitTestVisibleProperty, hiding.HitTest);
        el.BeginAnimation(UIElement.OpacityProperty, null);
    }

    /// <summary>A value saved with ReadLocalValue put back as it was: set again, or cleared when the element had none of its own.</summary>
    static void PutBack(DependencyObject d, DependencyProperty dp, object own)
    {
        if (own == DependencyProperty.UnsetValue) d.ClearValue(dp);
        else d.SetValue(dp, own);
    }

    // ===================================================================== UAN3 / UAN4: hover and selection ease, the press

    /// <summary>
    /// UAN3 / UAN4: set on a template part ("Hover" 120 ms, "Select" 150 ms) - when its triggers change its fill, rim, text colour or opacity, the new value
    /// eases in from the old instead of snapping (the hover's 6% -> 10% fill and lit rim; a picked row's indigo; a tab's grey -> white text). The values
    /// stay the triggers' own; only the way there is drawn.
    /// CLAUDE-CHOICE(ease-by-value-change): the ease watches the part's values (any trigger, any code that sets them) rather than adding storyboards to each
    /// trigger | IMPLIES: a colour a page's code sets on a button (the Prices in orb turning white, a stash cell's ring) eases the same way; nothing
    /// changes for a part without the property.
    /// </summary>
    public static readonly DependencyProperty EaseProperty =
        DependencyProperty.RegisterAttached("Ease", typeof(string), typeof(Motion), new PropertyMetadata(null, OnEaseSet));

    public static string? GetEase(DependencyObject d) => (string?)d.GetValue(EaseProperty);
    public static void SetEase(DependencyObject d, string? value) => d.SetValue(EaseProperty, value);

    static readonly Dictionary<DependencyProperty, DependencyProperty> ShadowOf = [];
    static readonly Dictionary<DependencyProperty, DependencyProperty> RealOf = [];
    static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, object?>> Bases = new();

    /// <summary>A hidden copy of a property, bound to it, whose change says the property changed (and from what).</summary>
    static DependencyProperty Shadow(DependencyProperty real)
    {
        if (ShadowOf.TryGetValue(real, out var s)) return s;
        s = DependencyProperty.RegisterAttached($"Shadow{ShadowOf.Count}{real.OwnerType.Name}{real.Name}", typeof(object), typeof(Motion), new PropertyMetadata(null, OnShadow));
        ShadowOf[real] = s;
        RealOf[s] = real;
        return s;
    }

    static DependencyProperty[] Watched(DependencyObject d) => d switch
    {
        Border => [Border.BackgroundProperty, Border.BorderBrushProperty, UIElement.OpacityProperty],
        Control => [Control.BackgroundProperty, Control.BorderBrushProperty, Control.ForegroundProperty, UIElement.OpacityProperty],
        Panel => [Panel.BackgroundProperty, UIElement.OpacityProperty],
        Shape => [Shape.FillProperty, Shape.StrokeProperty, UIElement.OpacityProperty],
        TextBlock => [TextBlock.ForegroundProperty, UIElement.OpacityProperty],
        UIElement => [UIElement.OpacityProperty],
        _ => [],
    };

    static void OnEaseSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is string { Length: > 0 } || e.NewValue is not string { Length: > 0 }) return; // hooked once
        foreach (var real in Watched(d))
            BindingOperations.SetBinding(d, Shadow(real), new Binding { Source = d, Path = new PropertyPath(real), Mode = BindingMode.OneWay });
    }

    static bool Same(object? a, object? b) =>
        ReferenceEquals(a, b) || Equals(a, b) || a is SolidColorBrush x && b is SolidColorBrush y && x.Color == y.Color && x.Opacity.Equals(y.Opacity);

    static void OnShadow(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el || !RealOf.TryGetValue(e.Property, out var real)) return;
        var bases = Bases.GetOrCreateValue(el);
        var now = el.GetAnimationBaseValue(real);
        var had = bases.TryGetValue(real, out var before);
        bases[real] = now;
        // Not a change of its value (an animation's frame, or its end), the first reading, or nothing to show it on.
        if (!had || Same(before, now) || Limited || !IsUp(el) || !el.IsVisible || e.OldValue is null || Same(e.OldValue, now)) return;
        var ms = GetEase(el) == "Select" ? Times.Select : Times.Hover;
        AnimationTimeline? a = real == UIElement.OpacityProperty
            ? e.OldValue is double from ? Fade(from, null, ms) : null
            : e.OldValue is Brush brush ? new BrushTween { From = Frozen(brush), Easing = Curve, Duration = D(ms), FillBehavior = FillBehavior.Stop } : null;
        if (a != null) Run(el, real, a, "ease");
    }

    static Brush Frozen(Brush b)
    {
        if (b.IsFrozen) return b;
        var c = b.CloneCurrentValue();
        if (c.CanFreeze) c.Freeze();
        return c;
    }

    /// <summary>A brush easing to the property's own value: colours blend; a brush appearing from (or going to) nothing fades its opacity.</summary>
    sealed class BrushTween : AnimationTimeline
    {
        public static readonly DependencyProperty FromProperty = DependencyProperty.Register(nameof(From), typeof(Brush), typeof(BrushTween));
        public static readonly DependencyProperty EasingProperty = DependencyProperty.Register(nameof(Easing), typeof(IEasingFunction), typeof(BrushTween));

        public Brush? From
        {
            get => (Brush?)GetValue(FromProperty);
            set => SetValue(FromProperty, value);
        }

        public IEasingFunction? Easing
        {
            get => (IEasingFunction?)GetValue(EasingProperty);
            set => SetValue(EasingProperty, value);
        }

        public override Type TargetPropertyType => typeof(Brush);
        public override bool IsDestinationDefault => true;
        protected override Freezable CreateInstanceCore() => new BrushTween();

        public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
        {
            var t = animationClock.CurrentProgress ?? 1;
            if (Easing != null) t = Easing.Ease(t);
            return Mix(From ?? defaultOriginValue as Brush, defaultDestinationValue as Brush, t) ?? defaultDestinationValue;
        }
    }

    static Brush? Mix(Brush? a, Brush? b, double t)
    {
        if (b is null) return a;
        if (a is null || t >= 1) return b;
        if (t <= 0) return a;
        if (a is SolidColorBrush x && b is SolidColorBrush y)
        {
            var mixed = new SolidColorBrush(Blend(x.Color, x.Opacity, y.Color, y.Opacity, t));
            mixed.Freeze();
            return mixed;
        }
        if (a is SolidColorBrush { Color.A: 0 }) return Faded(b, t);
        if (b is SolidColorBrush { Color.A: 0 }) return Faded(a, 1 - t);
        return t < 0.5 ? a : b;
    }

    /// <summary>Two colours blended as they are drawn (each weighted by its alpha), so a fade from see-through white never passes through grey.</summary>
    static Color Blend(Color a, double ao, Color b, double bo, double t)
    {
        double af = a.A / 255.0 * ao, bf = b.A / 255.0 * bo;
        var alpha = af + (bf - af) * t;
        if (alpha <= 1e-6) return Color.FromArgb(0, b.R, b.G, b.B);
        byte C(byte ca, byte cb) => (byte)Math.Clamp(Math.Round((ca * af * (1 - t) + cb * bf * t) / alpha), 0, 255);
        return Color.FromArgb((byte)Math.Clamp(Math.Round(alpha * 255), 0, 255), C(a.R, b.R), C(a.G, b.G), C(a.B, b.B));
    }

    static Brush Faded(Brush b, double k)
    {
        var c = b.CloneCurrentValue();
        c.Opacity = b.Opacity * Math.Clamp(k, 0, 1);
        if (c.CanFreeze) c.Freeze();
        return c;
    }

    /// <summary>
    /// UAN4's press, set on a button template's face (the part under its content): while the button is pressed the face dips to 97% (80 ms) and comes back
    /// when it is let go (80 ms) - no bounce.
    /// CLAUDE-CHOICE(press-face-only): the face is scaled, not the button, so the button's own area for the click stays whole (a press at its very edge still
    /// clicks) | IMPLIES: the click happens on release as before, never later; a press shorter than 80 ms shows part of the dip.
    /// </summary>
    public static readonly DependencyProperty PressProperty =
        DependencyProperty.RegisterAttached("Press", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPressSet));

    public static bool GetPress(DependencyObject d) => (bool)d.GetValue(PressProperty);
    public static void SetPress(DependencyObject d, bool value) => d.SetValue(PressProperty, value);

    static readonly DependencyProperty PressedProperty =
        DependencyProperty.RegisterAttached("Pressed", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPressed));

    static void OnPressSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || e.OldValue is true) return;
        BindingOperations.SetBinding(d, PressedProperty, new Binding(nameof(ButtonBase.IsPressed)) { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent), Mode = BindingMode.OneWay });
    }

    static void OnPressed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el || !Ours.TryGetValue(el, out _) && (Limited || !IsUp(el))) return;
        if (PartsOf(el) is not { } p) return;
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        if (e.NewValue is true)
        {
            if (Limited || !IsUp(el)) return;
            var down = new DoubleAnimation { To = Times.PressScale, Duration = D(Times.Press), EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd };
            Run(p.Scale, ScaleTransform.ScaleXProperty, down, "press");
            Run(p.Scale, ScaleTransform.ScaleYProperty, down.Clone(), "press");
        }
        else
        {
            // Back from wherever it is to its own size (1), then the animation lets go.
            var up = new DoubleAnimation { To = 1, Duration = D(Limited ? 0 : Times.Press), EasingFunction = Curve, FillBehavior = FillBehavior.Stop };
            Run(p.Scale, ScaleTransform.ScaleXProperty, up, "press");
            Run(p.Scale, ScaleTransform.ScaleYProperty, up.Clone(), "press");
        }
    }

    // ===================================================================== T166: a part a trigger moves by its alignment glides

    /// <summary>
    /// T166 (his pick A of 12-21 21:36 UTC; its list: "the hover gaps"): set on a template part that a trigger moves by its alignment (an on/off switch's
    /// knob: left when off, right when on). When its HorizontalAlignment changes on screen, it glides from where it was to its new place (MotionSelectMs,
    /// the one curve) instead of jumping. Nothing moves in Performance mode, or while it is not on screen.
    /// CLAUDE-CHOICE(knob-glide): a switch's knob slides across in the same 150 ms its track's colour eases in | IMPLIES: every on/off switch that has it
    /// (Settings' rows, the live searches' switches) moves its knob; a switch drawn already on (a page opened) shows its knob in place.
    /// </summary>
    public static readonly DependencyProperty SlidePlaceProperty =
        DependencyProperty.RegisterAttached("SlidePlace", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnSlidePlaceSet));

    public static bool GetSlidePlace(DependencyObject d) => (bool)d.GetValue(SlidePlaceProperty);
    public static void SetSlidePlace(DependencyObject d, bool value) => d.SetValue(SlidePlaceProperty, value);

    /// <summary>The part's own HorizontalAlignment, followed (bound one way), so its change is seen whoever makes it.</summary>
    static readonly DependencyProperty AlignShadowProperty =
        DependencyProperty.RegisterAttached("AlignShadow", typeof(HorizontalAlignment), typeof(Motion), new PropertyMetadata(HorizontalAlignment.Stretch, OnAlignShadow));

    static void OnSlidePlaceSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || e.OldValue is true) return;
        BindingOperations.SetBinding(d, AlignShadowProperty, new Binding { Source = d, Path = new PropertyPath(FrameworkElement.HorizontalAlignmentProperty), Mode = BindingMode.OneWay });
    }

    static void OnAlignShadow(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || Limited || !el.IsLoaded || !el.IsVisible) return;
        // Where it is drawn now: its place in its parent and any glide still under way (a quick second click goes on from there).
        var before = VisualTreeHelper.GetOffset(el).X + (Ours.TryGetValue(el, out var had) && ReferenceEquals(el.RenderTransform, had.Group) ? had.Shift.X : 0);
        void Placed(object? sender, EventArgs args)
        {
            el.LayoutUpdated -= Placed;
            var dx = before - VisualTreeHelper.GetOffset(el).X;
            if (Math.Abs(dx) < 0.5 || Limited || PartsOf(el) is not { } p) return;
            Begin("knob", null, (p.Shift, TranslateTransform.XProperty, dx, () => Fade(dx, null, Times.Select)));
        }
        el.LayoutUpdated += Placed;
    }

    // ===================================================================== UAN5: new rows rise

    /// <summary>The live finds' "rise" and every new row's: it fades in and rises 4 px, `order` x 20 ms after the burst's first (rise-stagger-cap).</summary>
    static void Rise(UIElement el, int order, string kind)
    {
        if (Limited) return;
        var delay = Math.Min(order, RiseStaggerCap - 1) * Times.RiseGap;
        var total = delay + Times.Rise;
        var own = BaseOpacity(el);
        var shift = Times.RiseShift;
        if (PartsOf(el) is { } p)
            Begin(kind, null, (el, UIElement.OpacityProperty, 0, () => Keys(0, own, delay, total)),
                (p.Shift, TranslateTransform.YProperty, shift, () => Keys(shift, 0, delay, total)));
        else Begin(kind, null, (el, UIElement.OpacityProperty, 0, () => Keys(0, own, delay, total)));
    }

    /// <summary>Held at `from` until `delay`, then eased to `to` by `total` - a delayed row never shows before its turn.</summary>
    static DoubleAnimationUsingKeyFrames Keys(double from, double to, double delay, double total)
    {
        var a = new DoubleAnimationUsingKeyFrames { Duration = D(total), FillBehavior = FillBehavior.Stop };
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (delay > 0) a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(total)), Curve));
        return a;
    }

    static readonly Dictionary<string, int> Bursts = [];

    /// <summary>The place of the next row in this moment's burst of new rows of `group` (back to 0 once the window is idle).</summary>
    static int Burst(string group)
    {
        if (!Bursts.TryGetValue(group, out var n))
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Bursts.Remove(group));
        Bursts[group] = n + 1;
        return n;
    }

    /// <summary>UAN5 for one new thing (a live find landing in its place): it fades and rises in.</summary>
    public static void RiseIn(UIElement el) => Rise(el, Burst("one"), "list");

    static readonly Dictionary<string, HashSet<object>> Seen = [];

    static HashSet<object> SeenOf(string group)
    {
        if (!Seen.TryGetValue(group, out var seen)) Seen[group] = seen = [];
        if (seen.Count > 50_000) seen.Clear(); // a guard for a list that runs all day; a cleared list's next rows rise once
        return seen;
    }

    /// <summary>A key, or each of a list of keys (a row of cards is new when one of its cards is).</summary>
    static IEnumerable<object> KeysOf(object? key) =>
        key is null ? [] : key is IEnumerable many and not string ? many.Cast<object?>().Where(k => k != null).Select(k => k!) : [key];

    /// <summary>
    /// UAN5 for rows a screen's code builds (the price check's listings, the price monitor's change cards): each element with a key this group has never
    /// shown rises; a row shown before (a redraw of the same listings) does not move. His DESIGN.md line: "new rows (a live ping, a fresh listing) fade and
    /// rise 4px in". The keys are the rows' own (a listing's id), one per element, in order.
    /// CLAUDE-CHOICE(rise-only-new): "new" is a key this list has not shown since the app started | IMPLIES: a check's listings rise the first time it is
    /// opened and stay still when it is opened again or its prices are redrawn; a monitor's change cards rise once.
    /// </summary>
    public static void RiseNew(string group, IReadOnlyList<UIElement> rows, IEnumerable<object?> keys)
    {
        var seen = SeenOf(group);
        var i = 0;
        foreach (var key in keys)
        {
            if (i >= rows.Count) break;
            var fresh = false;
            foreach (var k in KeysOf(key)) fresh |= seen.Add(k);
            if (fresh) Rise(rows[i], Burst(group), "list");
            i++;
        }
    }

    /// <summary>Forgets what a list has shown (a check run's picture of a list rising: the next draw is all new).</summary>
    public static void Forget(string group) => Seen.Remove(group);

    /// <summary>
    /// UAN5 for a list bound to a collection (set in XAML: the recent price checks, the Item searches list): rows added to it rise; rows it had stay still.
    /// </summary>
    public static readonly DependencyProperty RiseNewProperty =
        DependencyProperty.RegisterAttached("RiseNew", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnRiseNewSet));

    public static bool GetRiseNew(DependencyObject d) => (bool)d.GetValue(RiseNewProperty);
    public static void SetRiseNew(DependencyObject d, bool value) => d.SetValue(RiseNewProperty, value);

    static void OnRiseNewSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl list || e.NewValue is not true || e.OldValue is true) return;
        var known = new HashSet<object>(list.Items.Cast<object>());
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (_, c) =>
        {
            List<object> fresh = [];
            switch (c.Action)
            {
                case NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace:
                    foreach (var item in c.NewItems ?? Array.Empty<object>())
                        if (item != null && known.Add(item)) fresh.Add(item);
                    if (c.OldItems != null && c.Action == NotifyCollectionChangedAction.Replace)
                        foreach (var item in c.OldItems) if (item != null) known.Remove(item);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    foreach (var item in c.OldItems ?? Array.Empty<object>()) if (item != null) known.Remove(item);
                    break;
                case NotifyCollectionChangedAction.Reset:
                    var now = new HashSet<object>(list.Items.Cast<object>());
                    fresh.AddRange(now.Where(x => !known.Contains(x)));
                    known = now;
                    break;
            }
            RiseContainers(list, fresh, "list:" + list.Name);
        };
    }

    /// <summary>
    /// UAN5 for a list whose rows are made again on every fill (the Compendium's rows of cards): call it after setting ItemsSource; a row rises when one of
    /// its keys (`key`: its cards) was not in the group's previous fill - so a re-cut for a new width, a narrower search or a fold moves nothing, and cards
    /// that come into the list (a wider search, a section opened, the first look) rise.
    /// </summary>
    public static void RiseNew(ItemsControl list, string group, Func<object, object?> key)
    {
        var before = RiseSets.GetValueOrDefault(group) ?? [];
        var all = new HashSet<object>();
        List<object> fresh = [];
        foreach (var item in list.Items)
        {
            if (item is null) continue;
            var isNew = false;
            foreach (var k in KeysOf(key(item)))
            {
                all.Add(k);
                if (!before.Contains(k)) isNew = true;
            }
            if (isNew) fresh.Add(item);
        }
        RiseSets[group] = all;
        RiseContainers(list, fresh, group);
    }

    static readonly Dictionary<string, HashSet<object>> RiseSets = [];

    static void RiseContainers(ItemsControl list, List<object> fresh, string group)
    {
        if (fresh.Count == 0 || Limited || !list.IsVisible) return;
        list.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            foreach (var item in fresh)
                if (list.ItemContainerGenerator.ContainerFromItem(item) is UIElement { IsVisible: true } row) Rise(row, Burst(group), "list");
        });
    }

    // ===================================================================== UAN6: things that open in place

    static readonly HashSet<string> Armed = [];

    /// <summary>The next ExpandIn of `group` plays (a place that is drawn again on every change opens with motion only when he opened it).</summary>
    public static void Arm(string group) => Armed.Add(group);

    /// <summary>Check runs only (POE2PT_ANIM_NO_INTOVIEW=1, R5): the grow's end does not bring into view - the picture of what the motion does without it.</summary>
    public static bool CheckNoIntoView { get; set; }

    /// <summary>Check runs' log only: a group armed and not yet taken by its motion (false once the motion has run, or was never armed).</summary>
    public static bool IsArmed(string group) => Armed.Contains(group);

    /// <summary>
    /// UAN6: an element just put in place (the price check's line editor, the picker's line detail) - the space grows to its height and its content fades
    /// in (160 ms). With a group, it plays only when Arm(group) was called since (the picker's pane is drawn again on every change).
    /// CLAUDE-CHOICE(expand-height-once): the height grows from 0 to the element's own once (layout for 160 ms), clipped while it grows | IMPLIES: what is
    /// under it moves down smoothly instead of jumping; at the end the element's height is its own again (it can grow later as before).
    /// `intoView`: brought into view at the end of the grow (only where the screen itself brings it into view when it opens: the picker's line detail).
    /// </summary>
    public static void ExpandIn(FrameworkElement el, string? group = null, bool intoView = false)
    {
        if (group != null && !Armed.Remove(group)) return;
        if (Limited) return;
        var pending = new Pending();
        pending.Hold(el, UIElement.OpacityProperty, 0);
        // F6 (the fresh check): what opened is brought into view again once it has its height - the screen's own BringIntoView ran while it was 0 high.
        // CLAUDE-CHOICE(expand-into-view): where the screen brings what opens into view itself (the picker's line detail, intoView), it is brought into
        // view again at the end of the grow (its scroll viewer scrolls the least that shows it whole) | IMPLIES: a picker line's sliders opened near the
        // bottom of the item pane are shown whole, as without the motion; the price check's line editor scrolls nothing, as before the pass (R5).
        void Grown()
        {
            if (intoView && !CheckNoIntoView) el.BringIntoView();
        }
        void Fade(Action? done) => Run(el, UIElement.OpacityProperty, Motion.Fade(0, null, Times.Expand), "expand", done);
        if (!double.IsNaN(el.Height))
        {
            AfterDraw(pending, () => Fade(Grown));
            return;
        }
        void GrowHeight(double height)
        {
            var clip = el.ClipToBounds;
            el.ClipToBounds = true;
            pending.OnRelease += () => el.ClipToBounds = clip; // R8: Performance mode turned on during the hold
            pending.Hold(el, FrameworkElement.HeightProperty, 0);
            AfterDraw(pending, () =>
            {
                Fade(null);
                Run(el, FrameworkElement.HeightProperty, new DoubleAnimation(0, height, D(Times.Expand)) { EasingFunction = Curve, FillBehavior = FillBehavior.Stop },
                    "expand", () =>
                    {
                        el.ClipToBounds = clip;
                        Grown();
                    });
            });
        }
        void Sized(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Height <= 0) return;
            el.SizeChanged -= Sized;
            GrowHeight(e.NewSize.Height);
        }
        if (el.IsLoaded && el.ActualHeight > 0) GrowHeight(el.ActualHeight);
        else el.SizeChanged += Sized;
    }

    /// <summary>
    /// UAN6's close (T166, his pick A of 12-21 21:36 UTC - "lets just do 1 roound" - whose list said "every fold and editor closes as smoothly as it
    /// opens"): the counterpart of ExpandIn. `el` stops taking clicks at once, its height and its top and bottom margins ease to 0 while its content fades
    /// out (160 ms, clipped), then `then` runs (the caller takes it away or collapses it). In Performance mode, or when it is not on screen, `then` runs at once.
    /// CLAUDE-CHOICE(expand-out-then): the element stays in its place, unclickable, while it closes, and the caller's change (taking it out, collapsing it)
    /// runs at the end | IMPLIES: what is under it moves up smoothly instead of jumping; only the closing look waits - anything the close carries (a value
    /// set, a search sent) is the caller's and happens at once (motion-never-waits).
    /// </summary>
    public static void ExpandOut(FrameworkElement el, Action? then = null)
    {
        if (Limited || !el.IsLoaded || !el.IsVisible || el.ActualHeight <= 0)
        {
            then?.Invoke();
            return;
        }
        var hit = el.ReadLocalValue(UIElement.IsHitTestVisibleProperty);
        var clip = el.ClipToBounds;
        el.IsHitTestVisible = false;
        el.ClipToBounds = true;
        var margin = el.GetAnimationBaseValue(FrameworkElement.MarginProperty) is Thickness t ? t : el.Margin;
        var ms = Times.Expand;
        Run(el, UIElement.OpacityProperty, Fade(null, 0, ms, FillBehavior.HoldEnd), "fold");
        Run(el, FrameworkElement.MarginProperty, new ThicknessAnimation(margin, new Thickness(margin.Left, 0, margin.Right, 0), D(ms)) { EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd }, "fold");
        Run(el, FrameworkElement.HeightProperty, new DoubleAnimation(el.ActualHeight, 0, D(ms)) { EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd }, "fold", () =>
        {
            then?.Invoke();
            // Its own look back, so an element collapsed (not taken away) opens as before the next time.
            el.BeginAnimation(FrameworkElement.HeightProperty, null);
            el.BeginAnimation(FrameworkElement.MarginProperty, null);
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.ClipToBounds = clip;
            PutBack(el, UIElement.IsHitTestVisibleProperty, hit);
        });
    }

    // ===================================================================== T166: a line that is new or changed lights for a moment

    /// <summary>
    /// T166 (his pick A; its list: "a new or changed line slides in and is lit for a moment"): a row's background washes in the theme's indigo and eases
    /// back to its own over MotionLitMs. A Border's background only (the price check's lines are Borders). A background set meanwhile (a total's tick
    /// shading its row) is kept. Nothing in Performance mode.
    /// CLAUDE-CHOICE(line-lit): the wash is the accent indigo (AccentIndigoColor) at 18% over the row's own fill, held for the first 15% of MotionLitMs and
    /// eased away by its end (900 ms) | IMPLIES: a line he added or changed glows faintly in the picked-row colour for under a second; a row with a fill of
    /// its own (a ticked total) glows over it and returns to it.
    /// </summary>
    public static void Lit(Border row)
    {
        if (Limited) return;
        var own = row.Background;
        var accent = Application.Current?.TryFindResource("AccentIndigoColor") is Color c ? c : Color.FromRgb(0x6F, 0x7C, 0xFF);
        var under = own is SolidColorBrush s ? s.Color : Color.FromArgb(0, accent.R, accent.G, accent.B);
        if (own is SolidColorBrush { Opacity: < 1 } faint) under.A = (byte)(under.A * faint.Opacity);
        const double wash = 0.18;
        double a0 = under.A / 255.0, a = wash + a0 * (1 - wash);
        byte Mix(byte top, byte bottom) => (byte)Math.Round(a <= 0 ? top : (top * wash + bottom * a0 * (1 - wash)) / a);
        var from = Color.FromArgb((byte)Math.Round(a * 255), Mix(accent.R, under.R), Mix(accent.G, under.G), Mix(accent.B, under.B));
        var to = own is SolidColorBrush ? under : Color.FromArgb(0, from.R, from.G, from.B);
        var brush = new SolidColorBrush(from);
        row.Background = brush;
        var ms = Times.Lit;
        var glow = new ColorAnimationUsingKeyFrames { Duration = D(ms), FillBehavior = FillBehavior.HoldEnd };
        glow.KeyFrames.Add(new DiscreteColorKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        glow.KeyFrames.Add(new DiscreteColorKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms * 0.15))));
        glow.KeyFrames.Add(new EasingColorKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), Curve));
        Run(brush, SolidColorBrush.ColorProperty, glow, "lit", () =>
        {
            if (ReferenceEquals(row.Background, brush)) row.Background = own ?? Brushes.Transparent;
        });
    }

    // ===================================================================== T166: rows of a screen that is drawn again whole (the price check's lines)

    /// <summary>
    /// A row's key on a screen drawn again whole on every change (the price check's lines, its line editor): RowsBefore and RowsAfter match the rows of two
    /// draws by it. Two rows of one key in a draw are told apart by their order ("key", "key#1", ...).
    /// </summary>
    public static readonly DependencyProperty RowKeyProperty =
        DependencyProperty.RegisterAttached("RowKey", typeof(string), typeof(Motion), new PropertyMetadata(null));

    public static string? GetRowKey(DependencyObject d) => (string?)d.GetValue(RowKeyProperty);
    public static void SetRowKey(DependencyObject d, string? value) => d.SetValue(RowKeyProperty, value);

    /// <summary>What a keyed row says (its words and numbers, who changed it): a row of the same key that says something else is a changed line (Lit).
    /// A keyed row with no look (the line editor) only grows in and folds away.</summary>
    public static readonly DependencyProperty RowLookProperty =
        DependencyProperty.RegisterAttached("RowLook", typeof(string), typeof(Motion), new PropertyMetadata(null));

    public static string? GetRowLook(DependencyObject d) => (string?)d.GetValue(RowLookProperty);
    public static void SetRowLook(DependencyObject d, string? value) => d.SetValue(RowLookProperty, value);

    /// <summary>One keyed row of a draw: where it sat (the keyed rows before and after it in its panel) and its height, for its fold if the next draw drops it.</summary>
    internal sealed class DrawnRow(string key, string? look, FrameworkElement row)
    {
        public readonly string Key = key;
        public readonly string? Look = look;
        public readonly FrameworkElement Row = row;
        public readonly double Height = row.ActualHeight;
        public string? Before, After;
    }

    /// <summary>The keyed rows of one draw of a screen, for whom it was drawn (RowsBefore), handed to RowsAfter.</summary>
    public sealed class DrawnRows
    {
        internal readonly object Owner;
        internal readonly List<DrawnRow> Rows = [];
        internal DrawnRows(object owner) => Owner = owner;
    }

    /// <summary>Whom a container's rows were last drawn for (RowsAfter): RowsBefore reads the rows only when the next draw is for the same owner.</summary>
    static readonly DependencyProperty DrawnForProperty =
        DependencyProperty.RegisterAttached("DrawnFor", typeof(object), typeof(Motion), new PropertyMetadata(null));

    /// <summary>Tag of a dropped row folding away in the new draw (RowsAfter): never counted as a row of a draw.</summary>
    const string GhostTag = "motion-ghost";

    static void CollectRows(DependencyObject at, DrawnRows into, Dictionary<string, int> seen)
    {
        if (at is not Panel panel)
        {
            if (at is Decorator { Child: { } child }) CollectRows(child, into, seen); // a Border and its kind (a Decorator is never a Control)
            return;
        }
        DrawnRow? last = null;
        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement el || el.Visibility == Visibility.Collapsed || el.Tag is GhostTag) continue;
            if (GetRowKey(el) is { Length: > 0 } key)
            {
                var n = seen.GetValueOrDefault(key);
                seen[key] = n + 1;
                var row = new DrawnRow(n == 0 ? key : $"{key}#{n}", GetRowLook(el), el) { Before = last?.Key };
                if (last != null) last.After = row.Key;
                into.Rows.Add(row);
                last = row;
                continue;
            }
            if (el is not Control) CollectRows(el, into, seen);
        }
    }

    /// <summary>
    /// T166: the keyed rows of a screen as drawn now (before it is cleared and drawn again for `owner` - the price check's entry). Null in Performance mode
    /// or off screen (then RowsAfter moves nothing).
    /// </summary>
    public static DrawnRows? RowsBefore(Panel container, object owner)
    {
        // Only the rows of a draw for the same owner (fix of round 102's first check: a check switch compared the last check's rows with the new
        // check's and lit, grew and folded rows on top of the switch's slide).
        if (Limited || !container.IsVisible || !Equals(container.GetValue(DrawnForProperty), owner)) return null;
        var drawn = new DrawnRows(owner);
        CollectRows(container, drawn, []);
        return drawn;
    }

    /// <summary>
    /// T166 (his pick A: "a new or changed line slides in and is lit for a moment, a removed one folds away"): the screen is drawn again for `owner`; against
    /// the draw before (RowsBefore, the same owner - another owner is a switch, Switched's), a row of a new key grows in (ExpandIn) moving 10 px in from
    /// the right, and lights when it has a look (Lit); a row whose look changed lights; a row of a key gone folds away where it was (its last look, its
    /// height easing to 0 as ExpandOut's) while the rows under it move up.
    /// CLAUDE-CHOICE(line-new-motion): a new line opens its space (160 ms), fades in and moves the 10 px a switch moves, from the right, then glows (line-lit) |
    /// IMPLIES: a line added in the picker, a pseudo line added, a line put back by Undo, a bonded line shown by a search all come in this way; the first
    /// draw of a check moves nothing (a switch: the page slides in instead).
    /// CLAUDE-CHOICE(line-gone-fold): a dropped row's last look stays in the new draw, under the row that was above it (else over the one that was below it),
    /// and folds away - clicks pass through it | IMPLIES: a line taken out with ✕, the editor closed by Set, fold where they were; a row whose neighbours
    /// are all gone too (a whole section dropped) goes at once.
    /// </summary>
    public static void RowsAfter(Panel container, DrawnRows? before, object owner)
    {
        container.SetValue(DrawnForProperty, owner);
        if (before is null || Limited || !Equals(before.Owner, owner)) return;
        var now = new DrawnRows(owner);
        CollectRows(container, now, []);
        var old = new Dictionary<string, DrawnRow>();
        foreach (var r in before.Rows) old.TryAdd(r.Key, r);
        var keys = new Dictionary<string, DrawnRow>();
        foreach (var r in now.Rows) keys.TryAdd(r.Key, r);
        foreach (var r in now.Rows)
        {
            if (!old.TryGetValue(r.Key, out var was))
            {
                ExpandIn(r.Row);
                if (PartsOf(r.Row) is { } p)
                {
                    var shift = Times.SwitchShift;
                    Begin("rows", null, (p.Shift, TranslateTransform.XProperty, shift, () => Fade(shift, null, Times.Expand)));
                }
                if (r.Look != null && r.Row is Border lit) Lit(lit);
            }
            else if (r.Look != was.Look && r.Look != null && r.Row is Border changed) Lit(changed);
        }
        foreach (var gone in before.Rows)
        {
            if (keys.ContainsKey(gone.Key) || gone.Height <= 0) continue;
            if (gone.Before is { } b && keys.TryGetValue(b, out var above) && above.Row.Parent is Panel abovePanel)
            {
                var at = abovePanel.Children.IndexOf(above.Row) + 1;
                while (at < abovePanel.Children.Count && abovePanel.Children[at] is FrameworkElement { Tag: GhostTag }) at++;
                FoldGhost(gone, abovePanel, at);
            }
            else if (gone.After is { } a && keys.TryGetValue(a, out var below) && below.Row.Parent is Panel belowPanel)
                FoldGhost(gone, belowPanel, belowPanel.Children.IndexOf(below.Row));
        }
    }

    /// <summary>A dropped row's last look put in the new draw at `at` of `into`, folding away (line-gone-fold); taken out at the end.</summary>
    static void FoldGhost(DrawnRow gone, Panel into, int at)
    {
        var row = gone.Row;
        // Out of its dropped panel (the old draw, no longer on screen) into a holder of its height that closes.
        switch (row.Parent)
        {
            case Panel p: p.Children.Remove(row); break;
            case Decorator d when ReferenceEquals(d.Child, row): d.Child = null; break;
            case null: break;
            default: return;
        }
        if (at < 0 || at > into.Children.Count) return;
        row.Height = gone.Height;
        row.VerticalAlignment = VerticalAlignment.Top;
        row.IsHitTestVisible = false;
        var ghost = new Border { Tag = GhostTag, Child = row, Height = gone.Height, ClipToBounds = true, IsHitTestVisible = false, Focusable = false };
        into.Children.Insert(at, ghost);
        void Away()
        {
            if (ghost.Parent is Panel holder) holder.Children.Remove(ghost);
            ghost.Child = null;
        }
        var pending = new Pending();
        pending.Hold(ghost, FrameworkElement.HeightProperty, gone.Height);
        pending.OnRelease += Away; // Performance mode turned on during the hold: gone at once
        AfterDraw(pending, () =>
        {
            var ms = Times.Expand;
            Run(ghost, UIElement.OpacityProperty, Fade(1, 0, ms, FillBehavior.HoldEnd), "fold");
            Run(ghost, FrameworkElement.HeightProperty, new DoubleAnimation(gone.Height, 0, D(ms)) { EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd }, "fold", Away);
        });
    }

    // ===================================================================== T111: the Compendium's expander

    static readonly ConditionalWeakTable<FrameworkElement, StrongBox<int>> FoldTurns = new();
    static readonly ConditionalWeakTable<FrameworkElement, StrongBox<double>> FoldHeights = new();

    /// <summary>
    /// T111 (Dillon 12-10 06:2x: "How much would it cost to add like a little animation as it expands from a credit token perspective? And if it's
    /// nominal, can you add it?"): a band of the window - the header, the page tabs, the status line - folds away (its height, margin and opacity
    /// ease to 0, then it is Collapsed) or comes back the same way, over MotionExpanderMs. Layout moves, never a transform: the browsers below are
    /// windows of their own (WPF's airspace), so they are resized with the space and never drawn over. Performance mode (Limited): at once.
    /// `done` runs when the band is in place; a fold turned back half-way goes back from where it is.
    /// CLAUDE-CHOICE(expander-motion): the bands fold their height, margin and opacity together, 200 ms on the app's one curve, while the window's
    /// own margins glide to 0 and back (Slide) | IMPLIES: the browsers under them are laid out again each frame for 200 ms (resized, never
    /// covered); the window itself never moves or changes size.
    /// </summary>
    public static void Fold(FrameworkElement el, bool show, Action? done = null)
    {
        var turn = FoldTurns.GetOrCreateValue(el);
        var mine = ++turn.Value;
        void Clear()
        {
            el.BeginAnimation(FrameworkElement.HeightProperty, null);
            el.BeginAnimation(FrameworkElement.MarginProperty, null);
            el.BeginAnimation(UIElement.OpacityProperty, null);
        }
        if (Limited || !el.IsLoaded)
        {
            Clear();
            el.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            done?.Invoke();
            return;
        }
        var moving = el.HasAnimatedProperties;
        var margin = el.GetAnimationBaseValue(FrameworkElement.MarginProperty) is Thickness t ? t : el.Margin;
        var height = FoldHeights.GetOrCreateValue(el);
        var own = el.GetAnimationBaseValue(FrameworkElement.HeightProperty) is double h ? h : double.NaN;
        if (!show)
        {
            if (el.Visibility != Visibility.Visible) { done?.Invoke(); return; }
            if (!moving) height.Value = el.ActualHeight;
        }
        else
        {
            el.Visibility = Visibility.Visible;
            if (height.Value <= 0 && double.IsNaN(own))
            {
                el.Measure(new Size(el.ActualWidth > 0 ? el.ActualWidth : double.PositiveInfinity, double.PositiveInfinity));
                height.Value = el.DesiredSize.Height - margin.Top - margin.Bottom;
            }
        }
        var full = double.IsNaN(own) ? height.Value : own;
        var flat = new Thickness(margin.Left, 0, margin.Right, 0);
        var clip = el.ClipToBounds;
        el.ClipToBounds = true;
        var ms = Times.Expander;
        // From where it is when a fold is turned back half-way; from the band's own size otherwise.
        Run(el, FrameworkElement.HeightProperty, new DoubleAnimation { From = moving ? null : (show ? 0 : full), To = show ? full : 0, Duration = D(ms), EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd },
            "expander", () =>
            {
                if (turn.Value != mine) return;
                el.ClipToBounds = clip;
                if (!show) el.Visibility = Visibility.Collapsed;
                Clear();
                done?.Invoke();
            });
        Run(el, FrameworkElement.MarginProperty, new ThicknessAnimation { From = moving ? null : (show ? flat : margin), To = show ? margin : flat, Duration = D(ms), EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd }, "expander");
        Run(el, UIElement.OpacityProperty, Fade(moving ? null : (show ? 0 : 1), show ? 1 : 0, ms, FillBehavior.HoldEnd), "expander");
    }

    /// <summary>T111: the element's margin glides to `to` with the expander's bands (at once in Performance mode); `to` is its own margin from the start.</summary>
    public static void Slide(FrameworkElement el, Thickness to)
    {
        var from = el.Margin; // where it is now (a glide turned back half-way goes on from there)
        el.Margin = to;
        if (Limited || !el.IsLoaded || from == to) { el.BeginAnimation(FrameworkElement.MarginProperty, null); return; }
        Run(el, FrameworkElement.MarginProperty, new ThicknessAnimation(from, to, D(Times.Expander)) { EasingFunction = Curve, FillBehavior = FillBehavior.Stop }, "expander");
    }

    // ===================================================================== UAN7: numbers that change

    static readonly Dictionary<string, string> NumbersByName = [];
    static readonly ConditionalWeakTable<object, StrongBox<string>> NumbersByObject = new();

    /// <summary>The text `key` showed last; `text` is remembered as its text now.</summary>
    static string? Remember(object key, string text)
    {
        string? before;
        if (key is string name)
        {
            NumbersByName.TryGetValue(name, out before);
            NumbersByName[name] = text;
            return before;
        }
        if (NumbersByObject.TryGetValue(key, out var box))
        {
            before = box.Value;
            box.Value = text;
            return before;
        }
        NumbersByObject.AddOrUpdate(key, new StrongBox<string>(text));
        return null;
    }

    /// <summary>
    /// UAN7: a number drawn for `key` (the price check's figure for its check; a header tile's big figure for its item): when it differs from the last one
    /// drawn for the key, the old number fades out where it was as the new one fades in (250 ms). The new number is the TextBlock's own from the first frame.
    /// </summary>
    public static void NumberChanged(TextBlock text, object? key)
    {
        if (key is null) return;
        var before = Remember(key, text.Text);
        if (before is null || before == text.Text || Limited) return;
        if (text.IsLoaded) CrossFade(text, before);
        else
        {
            void Loaded(object sender, RoutedEventArgs e)
            {
                text.Loaded -= Loaded;
                CrossFade(text, before);
            }
            text.Loaded += Loaded;
        }
    }

    /// <summary>UAN7 set in XAML on a number's TextBlock, its key bound to what it is the number of (a header tile's item name).</summary>
    public static readonly DependencyProperty NumberKeyProperty =
        DependencyProperty.RegisterAttached("NumberKey", typeof(object), typeof(Motion), new PropertyMetadata(null, OnNumberKeySet));

    public static object? GetNumberKey(DependencyObject d) => d.GetValue(NumberKeyProperty);
    public static void SetNumberKey(DependencyObject d, object? value) => d.SetValue(NumberKeyProperty, value);

    static readonly DependencyProperty NumberTextProperty =
        DependencyProperty.RegisterAttached("NumberText", typeof(string), typeof(Motion), new PropertyMetadata(null, OnNumberText));

    static void OnNumberKeySet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text || e.OldValue != null) return;
        text.Loaded += (_, _) => NumberChanged(text, GetNumberKey(text));
        BindingOperations.SetBinding(text, NumberTextProperty, new Binding(nameof(TextBlock.Text)) { Source = text, Mode = BindingMode.OneWay });
    }

    static void OnNumberText(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock { IsLoaded: true } text) NumberChanged(text, GetNumberKey(text));
    }

    static void CrossFade(TextBlock text, string old)
    {
        FadeIn(text, Times.Number, "number");
        if (AdornerLayer.GetAdornerLayer(text) is not { } layer) return;
        var ghost = new OldText(text, old);
        layer.Add(ghost);
        Run(ghost, UIElement.OpacityProperty, new DoubleAnimation(1, 0, D(Times.Number)) { EasingFunction = Curve, FillBehavior = FillBehavior.HoldEnd }, "number",
            () => layer.Remove(ghost));
    }

    /// <summary>The old number, drawn where the TextBlock is, in its font and colour, while it fades out (UAN7).</summary>
    sealed class OldText : Adorner
    {
        readonly TextBlock _old;

        public OldText(TextBlock shown, string text) : base(shown)
        {
            IsHitTestVisible = false;
            _old = new TextBlock
            {
                Text = text, FontFamily = shown.FontFamily, FontSize = shown.FontSize, FontWeight = shown.FontWeight, FontStyle = shown.FontStyle,
                FontStretch = shown.FontStretch, Foreground = shown.Foreground, TextAlignment = shown.TextAlignment, Padding = shown.Padding,
            };
            AddVisualChild(_old);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _old;

        protected override Size MeasureOverride(Size constraint)
        {
            _old.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var w = _old.DesiredSize.Width;
            var x = _old.TextAlignment == TextAlignment.Right ? AdornedElement.RenderSize.Width - w
                : _old.TextAlignment == TextAlignment.Center ? (AdornedElement.RenderSize.Width - w) / 2 : 0;
            _old.Arrange(new Rect(new Point(x, 0), new Size(w, Math.Max(_old.DesiredSize.Height, AdornedElement.RenderSize.Height))));
            return finalSize;
        }
    }

    // ===================================================================== UAN8: tooltips and hover cards

    /// <summary>UAN8: set by the theme's ToolTip style - every tooltip and hover card fades in (100 ms) once its wait is over.</summary>
    public static readonly DependencyProperty TipFadeProperty =
        DependencyProperty.RegisterAttached("TipFade", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnTipFadeSet));

    public static bool GetTipFade(DependencyObject d) => (bool)d.GetValue(TipFadeProperty);
    public static void SetTipFade(DependencyObject d, bool value) => d.SetValue(TipFadeProperty, value);

    static readonly DependencyProperty TipGrowProperty = DependencyProperty.RegisterAttached("TipGrow", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    /// <summary>UAN6 for the stash tab's hover box: it grows from 97% as it fades in (160 ms), from its top left (where it meets the item).</summary>
    public static void GrowOnOpen(ToolTip tip) => tip.SetValue(TipGrowProperty, true);

    static void OnTipFadeSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToolTip tip || e.NewValue is not true || e.OldValue is true) return;
        tip.Opened += (_, _) =>
        {
            if (Limited) return;
            if (tip.GetValue(TipGrowProperty) is true) Grow(tip, Times.Expand, "tip", origin: new Point(0, 0));
            else FadeIn(tip, Times.Tip, "tip");
        };
    }

    // ===================================================================== UAN9: the value editor's handle

    /// <summary>
    /// UAN9: `using var glide = Motion.GlideCanvas(handle);` before the code that moves a canvas child to a typed number - when the scope ends, the handle
    /// glides from where it was to its new place (150 ms). Its place (Canvas.Left) is the new one at once.
    /// </summary>
    public static IDisposable GlideCanvas(UIElement el) => new GlideScope(el, Canvas.GetLeft(el));

    sealed class GlideScope(UIElement el, double before) : IDisposable
    {
        public void Dispose()
        {
            var now = Canvas.GetLeft(el);
            if (Limited || double.IsNaN(before) || double.IsNaN(now) || Math.Abs(now - before) < 0.5 || el is FrameworkElement { IsLoaded: false }) return;
            if (PartsOf(el) is { } p) Run(p.Shift, TranslateTransform.XProperty, Fade(before - now, null, Times.Glide), "glide");
        }
    }

    // ===================================================================== UAN10: the live dot's pulse

    /// <summary>A repeating motion of UAN10 (the live dot's pulse, the waiting bar's breath): its wish (On) and whether it runs now.</summary>
    sealed class LoopState(Func<UIElement, AnimationTimeline> make)
    {
        public Func<UIElement, AnimationTimeline> Make = make;
        public bool On;
        public bool Running;
    }

    static readonly ConditionalWeakTable<UIElement, LoopState> Loops = new();
    static readonly List<WeakReference<UIElement>> LoopList = [];
    static readonly HashSet<Window> LoopWindows = [];

    /// <summary>
    /// A repeating motion wished on or off. It runs only while it is wished on, the element is on screen (visible, in a window) and its window is not
    /// minimised; it stops when any of those ends and starts again when they all hold (F2: a waiting bar taken out of the window stops; F3: a pulse stops
    /// while the window is minimised, as the aurora does).
    /// </summary>
    static void Loop(UIElement el, bool on, Func<UIElement, AnimationTimeline> make)
    {
        if (!Loops.TryGetValue(el, out var state))
        {
            if (!on) return;
            state = new LoopState(make);
            Loops.AddOrUpdate(el, state);
            LoopList.RemoveAll(w => !w.TryGetTarget(out _)); // R6: the handles of bars gone are dropped as each new one comes (one per price check)
            LoopList.Add(new WeakReference<UIElement>(el));
            el.IsVisibleChanged += (_, _) => LoopNow(el, state);
        }
        state.Make = make;
        state.On = on;
        LoopNow(el, state);
    }

    static void LoopNow(UIElement el, LoopState state)
    {
        var window = Window.GetWindow(el);
        if (window != null && LoopWindows.Add(window))
        {
            window.StateChanged += (_, _) => LoopsOf(window);
            window.Closed += (_, _) => LoopWindows.Remove(window);
        }
        var run = state.On && el.IsVisible && window is { WindowState: not WindowState.Minimized };
        if (run == state.Running) return;
        state.Running = run;
        el.BeginAnimation(UIElement.OpacityProperty, run ? state.Make(el) : null);
    }

    /// <summary>Every repeating motion of a window looked at again (it was minimised or restored).</summary>
    static void LoopsOf(Window window)
    {
        LoopList.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var weak in LoopList.ToList())
            if (weak.TryGetTarget(out var el) && Loops.TryGetValue(el, out var state) && ReferenceEquals(Window.GetWindow(el), window)) LoopNow(el, state);
    }

    /// <summary>
    /// UAN10: the live dot pulses slowly while `on` (a live search connected) and it is on screen (DESIGN.md: "the live dot pulses slowly"). It keeps
    /// pulsing in Performance mode - it says the search is live.
    /// CLAUDE-CHOICE(pulse-cost): its opacity from its own down to 40% and back, 1.1 s each way, drawn at 20 frames a second, only while the dot is on screen
    /// and its window is not minimised (F3: stopped while minimised, as the aurora is) | IMPLIES: with a live search on and the window open (beside the game
    /// or behind it), the window redraws the dot's few pixels 20 times a second; minimised, nothing runs for it (the CPU lines in the report).
    /// </summary>
    public static void Pulse(bool on, params UIElement[] dots)
    {
        foreach (var dot in dots) Loop(dot, on, PulseOf);
    }

    static AnimationTimeline PulseOf(UIElement dot)
    {
        var own = BaseOpacity(dot);
        var pulse = new DoubleAnimation(own, own * 0.4, D(Times.Pulse))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(pulse, 20);
        return pulse;
    }

    /// <summary>UAN10 set in XAML on a dot: it pulses while the bound value is true or above 0 (the Item searches list's live dot: its glow's strength).</summary>
    public static readonly DependencyProperty PulseProperty =
        DependencyProperty.RegisterAttached("Pulse", typeof(object), typeof(Motion), new PropertyMetadata(null, OnPulseSet));

    public static object? GetPulse(DependencyObject d) => d.GetValue(PulseProperty);
    public static void SetPulse(DependencyObject d, object? value) => d.SetValue(PulseProperty, value);

    static void OnPulseSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is UIElement dot) Pulse(e.NewValue is true || e.NewValue is double v && v > 0, dot);
    }

    /// <summary>
    /// UAN10, the waiting bar (DESIGN.md: "a thin indeterminate bar on the card that is waiting"): set on a ProgressBar template's indicator by the theme -
    /// while its bar is indeterminate it breathes (0.35 to 1 and back, 0.9 s each way, as the theme's storyboard did). F2 (the fresh check): the storyboard
    /// ran for ever once started, also after the bar left the window (the price check clears the card holding it when the price comes); now the breath runs
    /// only while the bar is on screen and its window is not minimised, and starts again if it comes back.
    /// CLAUDE-CHOICE(waiting-bar-loop): the theme's breath moved from a trigger storyboard to Motion's loop (Loop) | IMPLIES: every indeterminate bar of
    /// the app (the price check's waiting card, the Compendium's loading bar) stops when it is taken away, hidden or minimised; it looks as before.
    /// </summary>
    public static readonly DependencyProperty WaitingProperty =
        DependencyProperty.RegisterAttached("Waiting", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnWaitingSet));

    public static bool GetWaiting(DependencyObject d) => (bool)d.GetValue(WaitingProperty);
    public static void SetWaiting(DependencyObject d, bool value) => d.SetValue(WaitingProperty, value);

    static readonly DependencyProperty WaitingOnProperty =
        DependencyProperty.RegisterAttached("WaitingOn", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnWaitingOn));

    static void OnWaitingSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || e.OldValue is true) return;
        BindingOperations.SetBinding(d, WaitingOnProperty, new Binding(nameof(ProgressBar.IsIndeterminate))
            { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent), Mode = BindingMode.OneWay });
    }

    static void OnWaitingOn(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is UIElement part) Loop(part, e.NewValue is true, _ => new DoubleAnimation(0.35, 1, D(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
    }

    // ===================================================================== check runs only (TestMode): pictures mid-motion

    sealed class CheckShot(string kind, double ms, Action<UIElement, int> take)
    {
        public readonly string Kind = kind;
        public readonly double Ms = ms;
        public readonly Action<UIElement, int> Take = take;
        public bool Scheduled;
    }

    static CheckShot? _shot;

    /// <summary>
    /// Claude's check runs only (MainWindow.AnimShot.cs, POE2PT_ANIM_SHOT): the next motion of `kind` ("tab", "popup", "list", "number", ...) is stopped
    /// `ms` after it starts - every animation running then is held at that moment - and `take` is given the element it moves (to draw its window) and how
    /// many animations are held; then they all carry on. The player's app never calls it.
    /// </summary>
    public static void CaptureNext(string kind, double ms, Action<UIElement, int> take) => _shot = new CheckShot(kind, ms, take);

    static void Started(string kind, IAnimatable target, AnimationClock clock)
    {
        if (_shot is not { Scheduled: false } shot || shot.Kind != kind) return;
        // A motion of a brush (a line lit, T166) is pictured in the main window.
        if ((target as UIElement ?? Application.Current?.MainWindow) is not { } el) return;
        shot.Scheduled = true;
        // R2 (the re-check): a motion started after its first draw (AfterDraw) is made inside a frame and first ticked at the next; the picture waits for
        // that tick, and holds every clock made (also one not yet ticked), so it never finds "0 held".
        if (clock.CurrentTime is null)
        {
            EventHandler? ticked = null;
            ticked = (_, _) =>
            {
                clock.CurrentTimeInvalidated -= ticked;
                Take(shot, el);
            };
            clock.CurrentTimeInvalidated += ticked;
        }
        else Take(shot, el);
    }

    static void Take(CheckShot shot, UIElement el)
    {
        // R2: the clocks are stopped at once, at their first tick (a busy window can run the Background turn after a 160 ms motion has ended), and the
        // picture is drawn in that later turn, when the layout of the moment is done.
        _shot = null;
        var held = Live.Keys.ToList();
        foreach (var c in held)
        {
            c.Controller?.Pause();
            c.Controller?.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(shot.Ms), TimeSeekOrigin.BeginTime);
        }
        _drawing++;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try { shot.Take(el, held.Count); }
            finally
            {
                _drawing--;
                foreach (var c in held) c.Controller?.Resume();
            }
        });
    }

    /// <summary>Check runs only: every motion running now is put at its end (a pop-up's picture taken as it shows is the pop-up as it rests).</summary>
    public static void Finish()
    {
        foreach (var c in Live.Keys.ToList()) c.Controller?.SkipToFill();
    }
}
