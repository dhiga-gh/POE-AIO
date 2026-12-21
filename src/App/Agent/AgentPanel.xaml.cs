using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Theme;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// The agent's panel over the game: "Listening", what it heard, then the answer and what it did; it fades a few seconds after the answer. It takes no
/// clicks and no focus (WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW, as the Alt overlay), so the game keeps the keyboard.
/// CLAUDE-CHOICE(agent-panel-place): the top centre of the game's window, 6% of its height down (the screen's work area when the game is not found) |
/// IMPLIES: it sits over the game's top bar area, away from the life and mana globes and the item under the pointer.
/// CLAUDE-CHOICE(agent-panel-fade): the answer stays 8 s (and 1 s more per 60 characters past 120), then fades out; "didn't catch that" and errors
/// stay 4 s / 10 s | IMPLIES: a long answer has time to be read; nothing has to be closed by hand.
/// T166 (his pick A of 12-21 21:36 UTC, whose list said "the agent panel and the stray timings moved onto the shared ones, all obeying Performance
/// mode"): the panel's face (Pane) fades in when it appears (Motion.Appear, MotionPopInMs) and out when its time is up (Motion.Hide, MotionPopOutMs), on the
/// app's one curve; in Performance mode it comes and goes at once. Before, it showed at once and faded out over its own 0.6 s, straight (never stopped).
/// THREADS: a window - every member on its own thread.
/// </summary>
public partial class AgentPanel : Window
{
    readonly DispatcherTimer _fade;
    IntPtr _hwnd;

    /// <summary>Claude's check runs: the panel is placed off the screen (its pictures are taken with <see cref="SavePicture"/>).</summary>
    public bool OffScreen { get; init; }

    public AgentPanel()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(_hwnd, GwlExStyle, GetWindowLong(_hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate | WsExTransparent | WsExLayered);
        };
        new WindowInteropHelper(this).EnsureHandle();
        _fade = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _fade.Tick += (_, _) => FadeOut();
    }

    /// <summary>
    /// CLAUDE-CHOICE(agent-listening-line): "Listening... it stops when you stop talking (or press F9)" - was "(press F9 again to stop)" | IMPLIES: the line
    /// says both ways listening ends (mic-stop, AgentMic.cs), so he need not press; once the end is heard the line becomes the reading line (AgentMode).
    /// </summary>
    public void ShowListening(string key) => Show($"Listening... it stops when you stop talking (or press {key})", null, null, null, stay: null);

    public void ShowState(string state) => Show(state, HeardText.Visibility == Visibility.Visible ? HeardText.Text : null, null, null, stay: null);

    public void ShowHeard(string heard) => Show("Thinking...", $"“{heard}”", null, null, stay: null);

    public void ShowStep(string did) => Show(StateText.Text, HeardText.Visibility == Visibility.Visible ? HeardText.Text : null, null, did, stay: null);

    public void ShowAnswer(string answer, IReadOnlyList<string> tools)
    {
        var stay = TimeSpan.FromSeconds(8 + Math.Max(0, answer.Length - 120) / 60.0);
        Show("Agent", HeardText.Visibility == Visibility.Visible ? HeardText.Text : null, answer,
            tools.Count > 0 ? "Used " + string.Join(", ", tools.Distinct()) : null, stay);
    }

    /// <summary>T74: the question was cancelled - "Cancelled" and what stopped; it stays 4 s, as a note.</summary>
    public void ShowCancelled(string words) => Show("Cancelled", HeardText.Visibility == Visibility.Visible ? HeardText.Text : null, words, null, TimeSpan.FromSeconds(4));

    /// <summary>The panel's Cancel button was pressed (on the panel's thread).</summary>
    public event Action? CancelPressed;

    /// <summary>
    /// T74: while a question runs the Cancel button shows ("Cancel (Ctrl+F9)"); the panel stays click-through but over that button.
    /// CLAUDE-CHOICE(agent-panel-cancel-only-clickable) (replaces agent-panel-clickable-while-busy, round 17 fix pass F6): while listening, reading or
    /// answering, the cursor is read every 50 ms and the panel takes clicks (WS_EX_TRANSPARENT lifted) only while it is over the Cancel button; it is
    /// never activated (WS_EX_NOACTIVATE kept); the reading stops between questions | IMPLIES: a click anywhere else on the panel reaches the game under
    /// it, as between questions; a click within 50 ms of the cursor reaching the button may still pass through to the game.
    /// </summary>
    public void SetBusy(bool busy, string? cancelKey = null)
    {
        CancelButton.Content = cancelKey is { Length: > 0 } k ? $"Cancel ({k})" : "Cancel";
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        IsHitTestVisible = busy;
        SetClickable(false);
        if (busy)
        {
            _cursorWatch ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) =>
            {
                if (GetCursorPos(out var p)) ApplyHitTest(new Point(p.X, p.Y));
            }, Dispatcher);
            _cursorWatch.Start();
        }
        else _cursorWatch?.Stop();
    }

    DispatcherTimer? _cursorWatch;

    /// <summary>The panel takes clicks when this screen point (physical pixels, as the cursor reads) is over the Cancel button, else lets them through;
    /// true when over it.</summary>
    internal bool ApplyHitTest(Point screenPx)
    {
        var over = CancelButtonScreenRect() is { } r && r.Contains(screenPx);
        SetClickable(over);
        return over;
    }

    /// <summary>The Cancel button on the screen in physical pixels (PointToScreen), or null when it is not shown.</summary>
    internal Rect? CancelButtonScreenRect()
    {
        if (CancelButton.Visibility != Visibility.Visible || !CancelButton.IsVisible || PresentationSource.FromVisual(CancelButton) is null) return null;
        var a = CancelButton.PointToScreen(new Point(0, 0));
        var b = CancelButton.PointToScreen(new Point(CancelButton.ActualWidth, CancelButton.ActualHeight));
        return new Rect(a, b);
    }

    void SetClickable(bool on)
    {
        if (_hwnd == IntPtr.Zero) return;
        var style = GetWindowLong(_hwnd, GwlExStyle);
        var want = on ? style & ~WsExTransparent : style | WsExTransparent;
        if (want != style) SetWindowLong(_hwnd, GwlExStyle, want);
    }

    /// <summary>Claude's check: whether the window lets clicks through now (WS_EX_TRANSPARENT set).</summary>
    internal bool ClickThroughForCheck => _hwnd != IntPtr.Zero && (GetWindowLong(_hwnd, GwlExStyle) & WsExTransparent) != 0;

    void CancelButton_Click(object sender, RoutedEventArgs e) => CancelPressed?.Invoke();

    /// <summary>Claude's check: the Cancel button pressed as a click presses it (its automation peer - no mouse input is sent).</summary>
    internal void PressCancelForCheck()
    {
        if (CancelButton.Visibility == Visibility.Visible)
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(CancelButton).GetPattern(
                System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();
    }

    public void ShowNote(string note, bool error) =>
        Show(error ? "Agent - a problem" : "Agent", HeardText.Visibility == Visibility.Visible ? HeardText.Text : null, note, null,
            TimeSpan.FromSeconds(error ? 10 : 4));

    void Show(string state, string? heard, string? answer, string? did, TimeSpan? stay)
    {
        StateText.Text = state;
        Set(HeardText, heard);
        Set(AnswerText, answer);
        Set(DidText, did);
        // T166: the face fades in when the panel appears - from hidden, or called back while it fades out (a new question within the fade). The face is made
        // visible before Place, which measures it.
        // CLAUDE-CHOICE(agent-panel-refill-still): a panel already up (Listening -> Thinking -> a step -> the answer) is only filled again, never faded
        // again | IMPLIES: it fades in once per question and out once when its time is up; a line that changes under it changes at once.
        if (!IsVisible || _fadingOut || Pane.Visibility != Visibility.Visible)
        {
            _fadingOut = false;
            Motion.Appear(Pane);
            UnpinHitTest();
        }
        Place();
        if (!IsVisible) Show();
        _fade.Stop();
        if (stay is { } s)
        {
            _fade.Interval = s;
            _fade.Start();
        }
    }

    static void Set(System.Windows.Controls.TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = text is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A fade-out of the face is under way (FadeOut); a Show meanwhile calls it back (Motion.Appear), and then the window stays.</summary>
    bool _fadingOut;

    /// <summary>
    /// The panel's time is up: its face fades out (Motion.Hide, MotionPopOutMs; at once in Performance mode) and the window is hidden when the fade ends, as
    /// it was after the old 0.6 s fade. A Show during the fade brings the face back and the window is not hidden.
    /// </summary>
    void FadeOut()
    {
        _fade.Stop();
        if (_fadingOut) return;
        _fadingOut = true;
        Motion.Hide(Pane, () =>
        {
            _fadingOut = false;
            UnpinHitTest();
            if (IsVisible) Hide(); // not when it was closed during the fade (switched off): a closed window cannot be hidden
        });
    }

    /// <summary>
    /// The face follows the window's IsHitTestVisible again (it has no value of its own in the XAML): the window is not hit-testable between questions, and
    /// SetBusy makes it so only while a question runs, so the Cancel button must take its clicks from the window. Motion.Hide and Appear now put back the
    /// face's own value (none); this is kept as a second guard.
    /// </summary>
    void UnpinHitTest() => Pane.ClearValue(IsHitTestVisibleProperty);

    void Place()
    {
        Pane.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Pane.DesiredSize;
        if (OffScreen)
        {
            Left = -32000;
            Top = -32000;
            return;
        }
        var area = SystemParameters.WorkArea;
        if (GameWindow.ClientRectPx(GameWindow.Find()) is { } px && GameWindow.ToDips(px, this) is { } game) area = game;
        Left = area.Left + (area.Width - size.Width) / 2;
        Top = area.Top + area.Height * 0.06;
    }

    /// <summary>A picture of the panel as it shows now (Claude's check).</summary>
    public void SavePicture(string path)
    {
        // CLAUDE-CHOICE(check-picture-at-rest): a picture taken while the face fades in (the check takes one right after ShowListening) is of the face at
        // rest - the fade's hold or the fade itself is let go for the picture (a fade not yet begun still plays after it); one taken while it fades out is
        // as drawn | IMPLIES: the check's pictures of the panel are whole, as before the fade moved onto the face (the old fade was the window's, which a
        // picture of the face never saw); Claude's check runs only, the player's app never calls it.
        if (!_fadingOut) Pane.BeginAnimation(OpacityProperty, null);
        Pane.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Pane.Arrange(new Rect(Pane.DesiredSize));
        var w = Math.Max(1, (int)Math.Ceiling(Pane.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(Pane.ActualHeight));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Pane);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        encoder.Save(file);
    }

    // ---- Win32 ----

    const int GwlExStyle = -20;
    const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [StructLayout(LayoutKind.Sequential)] struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out CursorPoint point);
}
