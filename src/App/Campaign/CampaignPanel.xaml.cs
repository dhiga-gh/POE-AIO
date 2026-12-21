using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Theme;

namespace PoE2PriceTool.App.Campaign;

/// <summary>What the panel shows for the zone he is in (CampaignMode builds it from the game's log and the guide).</summary>
/// <param name="Key">The zone's identity (its area code and name): a new key is a new zone (pictures back to the first, the main notes).</param>
/// <param name="Name">The zone's name as the game's log writes it.</param>
/// <param name="MonsterLevel">The zone's monster level (the log's area level).</param>
/// <param name="YouLevel">His character's level (the log's last level-up line).</param>
/// <param name="Head">"Act 1 · zone 2 of 15" (the guide's order), or "Act 1", or "".</param>
/// <param name="Zone">The guide's zone, or null.</param>
/// <param name="Next">"Next: Mud Burrow · monster level 3", or null.</param>
/// <param name="Message">Shown in the notes' place when there are no notes: the guide loading, failed, or without this zone.</param>
/// <param name="Credit">The guide page's credit (All notes' foot).</param>
/// <param name="Warning">A warning the open panel shows above its notes (the game run as administrator, GameElevationWatch), or null.</param>
public sealed record ZoneView(string Key, string Name, int? MonsterLevel, int? YouLevel, string Head, GuideZone? Zone, string? Next, string? Message,
    string? Credit, string? Warning = null);

/// <summary>
/// Campaign mode's panel over the game (design 13): along the top of the game's window, left of the game's own top-right text (since 12-07, T25 - his
/// words 06:2x UTC: "it's not over top of like the top right there. Like, it just needs to slide to the left and sit across the top."). Open: the zone,
/// its monster level against his and what EXP its monsters give (T33), the guide's layout pictures (arrows cycle them), its main notes (scrolling, T35),
/// "Next: ...", "All notes" and "Fold"; folded: the zone and the levels on one line. It opens for <see cref="OpenOnEnter"/> on entering a new zone, then
/// folds; F3 (CampaignMode) shows or folds it.
/// The window is topmost, borderless and transparent, with no taskbar or Alt+Tab entry (WS_EX_TOOLWINDOW), and never takes focus (WS_EX_NOACTIVATE,
/// ShowActivated false): the game stays the window in front. Clicks pass through it (WS_EX_TRANSPARENT) except over its buttons and notes that scroll:
/// the cursor is polled ~20 times a second while it shows (~60 while the cursor is inside the panel's window) and the style switched as it moves. It shows only while the game's window is in front.
/// THREADS: a window - every member on its own thread.
/// </summary>
public partial class CampaignPanel : Window
{
    /// <summary>CLAUDE-CHOICE(open-on-enter) (design 13): about 8 seconds open on entering a new zone, then it folds | IMPLIES: a glance at the layout
    /// and the main notes as he walks in; F3 opens it again for as long as he wants.</summary>
    public static readonly TimeSpan OpenOnEnter = TimeSpan.FromSeconds(8);

    // The pane's place at 1080p (T25, 12-07; design 13 had right 24, top 96 - under the game's zone name): its right edge GameRight in from the game's
    // right edge, its top GameTop down; the pad round the pane for its shadow (CampaignPanel.xaml's Pad margin).
    // CLAUDE-CHOICE(panel-left-of-game-text): one right edge for both panes, 300 in from the game's right edge at 1080p (400 at 1440p), scaled with
    // the game's height as the game's own UI is. Measured on his own picture of his game's top right (12-07 06:23 UTC, r13\pictures_1207\
    // 062348_attachment_1.webp: native 1440p, its right edge on the game's; px in from the right at 1080p = his 1440p px / (4/3)): the zone's name
    // starts 112 in, "Monster Level" 151, the league lines about 198 (by eye - they are behind his old pane; y about 82-150), the quest list from
    // about y 188 down with its widest line here starting 259 in (its bullet) | IMPLIES: the folded pane (above the quest list) clears the league
    // lines by about 100; the open pane, which drops past the list's top, clears that widest line by about 40; a quest line starting more than 300
    // in reaches under the open pane; the panes do not move sideways between folded and open; at 1080p the open pane spans x 1180-1620 and the
    // folded one 1200-1620, nearer his "move it over just a little bit" than the stand-in's 380; the left part can still meet the hovered monster's
    // life bar at the top middle (about x 660-1260 at 1080p).
    // CLAUDE-CHOICE(panel-top-edge): the pane's top 8 below the game's top at 1080p ("sit across the top") | IMPLIES: the window's shadow pad reaches
    // 8 above the game's top (transparent, clicks pass); the open pane has 88 more of the game's height below it than at 96.
    internal const double GameRight = 300;
    const double DesignHeight = 1080, GameTop = 8, PadTop = 16, PadRight = 48;
    // CLAUDE-CHOICE(poll-20hz): the game's place and the cursor are looked at every 50 ms while campaign mode is on | IMPLIES: the panel follows a moved
    // game window and the click-through switches within a twentieth of a second; a few cheap Windows calls each time.
    static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(50);
    // CLAUDE-CHOICE(poll-fast-inside): every 16 ms while the cursor is inside the panel's window (the pane and its shadow pad), back to 50 ms when it
    // leaves | IMPLIES: a quick click on Fold or a picture arrow right after the cursor came over the panel reaches the button, not the game (the window
    // is larger than its buttons, so the faster poll has started before the cursor reaches one); about three times the Windows calls only while the
    // cursor is over it.
    static readonly TimeSpan PollFast = TimeSpan.FromMilliseconds(16);
    // CLAUDE-CHOICE(main-notes-scroll) (T35, replaces main-note-lines - each main note was cut at 6 lines with "..."): the main notes show whole, in
    // one area that scrolls with the wheel and is at most as high as two cut main notes were (each its label and 6 lines in its bubble, about 290 at
    // 1080p), with or without a picture; All notes is as it was | IMPLIES: the open panel stays about the height it had (his T25: "It's kind of over
    // things"), and he reads past the old cut with the wheel instead of All notes; the area where a click lands on the panel, not the game, is at most
    // that high and only while the notes scroll.
    const double NoteLineHeight = 17.2; // 12.5 text, leading-snug (1.375)
    const int MainNoteLines = 6;
    // One cut main note as it was drawn: 10 above it, its 10-point label (about 13.3), 4, then the bubble (6 lines, 6 + 6 padding, 1 + 1 border).
    const double MainNotesHeight = 2 * (10 + 13.3 + 4 + MainNoteLines * NoteLineHeight + 12 + 2);
    // CLAUDE-CHOICE(notes-clear-top) (UL15-2, the UI lead 12-07: "10 px of clear space above both scroll areas (the picture frame's own 10), so a
    // scrolled line is cut in clear space and never against the badge or the picture"): both notes areas sit 10 below what is above them
    // (CampaignPanel.xaml), their first note's own 10 above is left out and their highest is 10 less (main notes 279, All notes 530 / 780) | IMPLIES:
    // unscrolled, the panel is drawn as before, to the pixel (the same 10 above the first label, the same height); scrolled, a line is cut 10 below
    // the badge or the picture, the cut in clear space.
    internal const double NotesClearTop = 10;

    readonly DispatcherTimer _poll = new() { Interval = PollEvery };
    readonly DispatcherTimer _fold = new() { Interval = OpenOnEnter };
    IntPtr _hwnd;
    ZoneView _view = new("", "No zone yet", null, null, "", null, null, "Waiting for the game's log to say which zone you are in.", null);
    Rect? _game;
    double _scale = 1;
    int _picture, _pictureLoad;
    bool _open, _allNotes, _clickThrough;
    bool _byF3; // open because he pressed F3 (not opened by itself on a new zone): only then do the notes take the mouse
    // T166: shown over the game (its face appeared, Motion.Appear), and its face fading out (Motion.Hide) as the game left the front.
    bool _overGame, _fadingOut;

    /// <summary>The check's stand-in for the game (a rectangle in this window's units, always "in front"); null in his game.</summary>
    public Rect? StandInGame { get; set; }

    public bool IsOpen => _open;
    /// <summary>The open panel drew the view's warning as its first note (for the check).</summary>
    internal bool WarningShown { get; private set; }

    public CampaignPanel()
    {
        InitializeComponent();
        if (Application.Current is not { } app || app.Dispatcher.Thread != Thread.CurrentThread) LoadOwnLook();
        UseSharedLook();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(_hwnd, GwlExStyle, GetWindowLong(_hwnd, GwlExStyle) | WsExToolWindow | WsExNoActivate | WsExTransparent);
            _clickThrough = true;
        };
        new WindowInteropHelper(this).EnsureHandle();
        _poll.Tick += (_, _) => Track();
        _fold.Tick += (_, _) =>
        {
            _fold.Stop();
            SetOpen(false);
        };
        PictureGrid.SizeChanged += (_, e) => PictureGrid.Clip = new RectangleGeometry(new Rect(e.NewSize), 11, 11);
        SizeChanged += (_, _) => Place();
        Closed += (_, _) =>
        {
            _poll.Stop();
            _fold.Stop();
        };
        SetOpen(false);
        Draw();
    }

    /// <summary>Starts following the game (its place, whether it is in front, the cursor). The panel shows itself when the game is in front.</summary>
    public void StartTracking()
    {
        _poll.Start();
        Track();
    }

    /// <summary>Shows a zone. A new zone (a new key) starts at its first picture and its main notes; the open or folded state stays.</summary>
    public void ShowZone(ZoneView view)
    {
        var newZone = view.Key != _view.Key;
        _view = view;
        if (newZone)
        {
            _picture = 0;
            _allNotes = false;
        }
        Draw();
        // The notes keep their place while the same zone is redrawn (a level-up, the warning, the guide's message); a new zone starts at the top.
        if (newZone) NotesToTop();
    }

    /// <summary>Opens for <see cref="OpenOnEnter"/>, then folds (a new zone entered).</summary>
    public void OpenForAWhile()
    {
        SetOpen(true);
        _fold.Stop();
        _fold.Start();
    }

    /// <summary>F3: open when folded, folded when open (and an open one stays open, the timer stopped).</summary>
    public void ToggleOpen()
    {
        _fold.Stop();
        var open = !_open;
        SetOpen(open);
        _byF3 = open;
    }

    /// <summary>Opens or folds (the check's pictures; "Fold"; OpenForAWhile). Not F3's: the notes then take no click (CLAUDE-CHOICE(wheel-only-when-f3-open)).</summary>
    public void SetOpen(bool open)
    {
        _open = open;
        _byF3 = false;
        if (!open) _allNotes = false;
        OpenPart.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        FoldedPart.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        // Design 13: open 440 wide, radius 18, padding 14; folded (13b) 420 wide, radius 16, padding 14 x 10 (a long EXP badge takes a line of its own,
        // CLAUDE-CHOICE(badge-own-line)).
        Frame.Width = open ? 440 : 420;
        var radius = new CornerRadius(open ? 18 : 16);
        Fill.CornerRadius = Sheen.CornerRadius = Frame.CornerRadius = radius;
        Frame.Padding = open ? new Thickness(14) : new Thickness(14, 10, 14, 10);
        DrawNotes();
        NotesToTop();
    }

    /// <summary>All notes shown (the check's picture of them).</summary>
    public void ShowAllNotes(bool all)
    {
        _allNotes = all;
        DrawNotes();
        NotesToTop();
    }

    void NotesToTop()
    {
        NotesScroll.ScrollToTop();
        AllNotesScroll.ScrollToTop();
    }

    // ---------- following the game ----------

    void Track()
    {
        Rect? game = null;
        if (StandInGame is { } stand) game = stand;
        else
        {
            var hwnd = GameWindow.Find();
            if (hwnd != IntPtr.Zero && GameWindow.IsForeground(hwnd) && GameWindow.ClientRectPx(hwnd) is { } px) game = GameToDips(px);
        }
        if (game is not { } g)
        {
            // Not in front (or minimised, or not running): nothing shows. T166 (his pick A of 12-21 21:36 UTC: "the small pop-ups and the overlays fade in
            // and out"): the face fades out (Motion.Hide, MotionPopOutMs; at once in Performance mode) and the window is hidden when the fade ends. The
            // window lets every click through from the first moment of the fade, so a click there reaches what is in front, not the fading panel.
            // CLAUDE-CHOICE(campaign-panel-fade): the panel fades in when the game comes in front (MotionPopInMs, 160 ms, after its first frame) and out
            // when it leaves (MotionPopOutMs, 120 ms); opening and folding it (F3, a new zone, Fold) do not fade it | IMPLIES: after Alt+Tab away from the
            // game the panel lingers 120 ms over the window he went to, taking no clicks; back in the game it fades in where it sits.
            if (_overGame)
            {
                _overGame = false;
                _fadingOut = true;
                SetClickThrough(true);
                Motion.Hide(Root, () =>
                {
                    _fadingOut = false;
                    if (IsVisible) Hide(); // not when it was closed during the fade (switched off): a closed window cannot be hidden
                });
            }
            else if (IsVisible && !_fadingOut) Hide();
            SetPollFast(false);
            return;
        }
        // A panel shown off the screen only to be measured (GameToDips) appears over the game here, faded in as one shown from hidden.
        if (!_overGame || !IsVisible)
        {
            _overGame = true;
            _fadingOut = false;
            Motion.Appear(Root);
        }
        if (!IsVisible) Show();
        Fit(g);
        if (StandInGame is null) UpdateClickThrough();
    }

    /// <summary>
    /// The game's drawing area (screen pixels) in this window's units. WPF gives a window its PresentationSource - the transform GameWindow.ToDips needs -
    /// only at its first Show (EnsureHandle in the constructor makes the handle alone), so for a panel never shown ToDips said null, Track took that as
    /// "the game is not in front" and hid the panel again, every 50 ms: the panel never showed over his game (12-06: his game in front, the panel's
    /// window not visible and still at -32000, -32000 through his whole play; the check's stand-in game never went this way).
    /// CLAUDE-CHOICE(show-offscreen-first): a panel never shown is shown once where it waits (-32000, -32000, off every screen) before it is measured
    /// against the game | IMPLIES: nothing flashes over the game; Fit then puts it in its place as before.
    /// Since 12-07 (the fork's tv patch) GameWindow.ToDips no longer gives null for a window never shown (it uses the monitor's DPI), so this first Show
    /// is no longer needed for the measure; it is kept as it is harmless.
    /// </summary>
    internal Rect? GameToDips(Rect px)
    {
        if (PresentationSource.FromVisual(this) is null) Show();
        return GameWindow.ToDips(px, this);
    }

    /// <summary>
    /// Sizes the panel to the game and puts it in its place.
    /// CLAUDE-CHOICE(panel-scale-game-height): the design's 1080p sizes are scaled by the game's height / 1080 (the game's own UI scales the same way) |
    /// IMPLIES: at 4K the panel is twice the design's pixels, the same share of the game; under the game's own zone name at any resolution.
    /// </summary>
    void Fit(Rect game)
    {
        _game = game;
        var s = Math.Max(0.5, game.Height / DesignHeight);
        if (Math.Abs(s - _scale) > 0.0005)
        {
            _scale = s;
            Scale.ScaleX = Scale.ScaleY = s;
        }
        Place();
    }

    void Place()
    {
        if (_game is not { } g || ActualWidth <= 0) return;
        // The pane's right edge GameRight in from the game's right edge, its top GameTop down (the window's pad holds the shadow).
        var left = g.Right - ActualWidth + (PadRight - GameRight) * _scale;
        var top = g.Top + (GameTop - PadTop) * _scale;
        if (Math.Abs(Left - left) > 0.25) Left = left;
        if (Math.Abs(Top - top) > 0.25) Top = top;
    }

    /// <summary>Clicks pass through except while the cursor is over a button (or notes that scroll, so the wheel reaches them).</summary>
    void UpdateClickThrough()
    {
        bool over = false, inside = false;
        if (IsVisible && GameWindow.CursorPx() is { } px && PresentationSource.FromVisual(this) != null)
        {
            var p = PointFromScreen(px);
            inside = p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight;
            over = inside && TakesMouseAt(p);
        }
        SetClickThrough(!over);
        SetPollFast(inside);
    }

    /// <summary>Whether the panel takes the mouse at this point of its window (else the game gets it).</summary>
    internal bool TakesMouseAt(Point p) => InputHitTest(p) is DependencyObject hit && Interactive(hit);

    /// <summary>The poll's pace: fast while the cursor is inside the panel's window (CLAUDE-CHOICE(poll-fast-inside)).</summary>
    void SetPollFast(bool fast)
    {
        var every = fast ? PollFast : PollEvery;
        if (_poll.Interval != every) _poll.Interval = every;
    }

    /// <summary>
    /// A button, or notes with more than shows.
    /// CLAUDE-CHOICE(wheel-only-when-f3-open) (T35; his words 12-07 06:2x UTC: "But with the F3, some of them have like a show more. I'd love to be
    /// able to scroll as well when it's like not showing more"): the panel takes the mouse over its notes (main or All notes) only while he opened it
    /// with F3 and they have more than shows; opened by itself on a new zone, only its buttons take a click, as before 12-07 | IMPLIES: in the 8 s the
    /// panel is open on a new zone (its notes beside his character at 1440p) every click and wheel over it but its buttons goes to the game; with F3
    /// open, over notes that scroll a click lands on the panel (Windows gives a window all of the mouse at a point or none of it) and does nothing;
    /// notes that fit, the pictures, the zone line and the folded panel never take a click. The wheel reaches the panel as Windows sends it to the
    /// window under the cursor (its "scroll inactive windows" setting, on by default) - the panel is never activated.
    /// </summary>
    bool Interactive(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is ScrollViewer { Tag: "interactive" } notes) return _byF3 && notes.ScrollableHeight > 0.5;
            if (d is ButtonBase || d is FrameworkElement { Tag: "interactive" }) return true;
            d = d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    void SetClickThrough(bool on)
    {
        if (on == _clickThrough || _hwnd == IntPtr.Zero) return;
        _clickThrough = on;
        var style = GetWindowLong(_hwnd, GwlExStyle);
        SetWindowLong(_hwnd, GwlExStyle, on ? style | WsExTransparent : style & ~WsExTransparent);
    }

    // ---------- drawing ----------

    void Draw()
    {
        HeadText.Text = _view.Head;
        ZoneName.Text = ZoneNameFolded.Text = _view.Name;
        ZoneName.ToolTip = ZoneNameFolded.ToolTip = _view.Name;
        FillLevels(LevelsOpen);
        FillLevels(LevelsFolded);
        FillBadge(BadgeOpen);
        FillBadge(BadgeFolded);
        FitBadges();
        NextText.Text = _view.Next ?? "";
        DrawPicture();
        DrawNotes();
    }

    // Inside the panes (design 13: open 440, folded 420; padding 14 each side, a 1 border): the room for one line.
    const double OpenLine = 440 - 28 - 2, FoldedLine = 420 - 28 - 2;
    // CLAUDE-CHOICE(badge-own-line): folded, the EXP badge sits on the zone's line while the zone's name keeps at least 100 there (17 points), or its
    // whole width if less; else the badge goes to a line of its own under it, left-aligned. Open (since UL15-3, 12-07 - the UI lead: "on the open
    // panel, the badge goes to its own line whenever the whole name does not fit beside it ... Then the name is cut only when it is wider than the
    // whole line"): the badge stays on the zone's line only while the whole name fits beside the levels and the badge | IMPLIES: folded, his longer
    // badge ("1 under EXP floor - 4% penalty") never cuts the name to a few letters nor "F3 opens" off (the folded strip about 20 taller with it);
    // open, a name is never cut to make room for the badge - 17 of the 98 campaign zones' names at full EXP (the campaign check's count, 12-07:
    // Mausoleum of the Praetor, The Dreadnought's Wake ...) put the badge on the line under them, the open panel about 20 taller there.
    // CLAUDE-CHOICE(levels-follow-badge): open, when the whole name does not fit beside the levels either ("Monster level 30 · You 24", about 156
    // with its margin), the levels go to the line under it too, the badge after them | IMPLIES: the name has the whole line (410 at 1080p) and is cut
    // only when wider than that - U's "wider than the whole line"; at their own levels no campaign zone needs it (the check, 12-07: 0 of 98 - the
    // widest, Mausoleum of the Praetor, 262, is a level 8 zone), the stand-in's long name does; the levels then sit under the name, not beside it.
    const double FoldedNameMin = 100;

    /// <summary>
    /// The badge on the zone's line or on a line of its own (CLAUDE-CHOICE(badge-own-line)), and the folded name's room.
    /// CLAUDE-CHOICE(folded-name-shrinks): a longer folded zone name is cut with "..." (at most design 13b's 170) rather than "F3 opens" or the badge
    /// being cut off at the pane's edge | IMPLIES: the badge and "F3 opens" always show; the whole name is in the game's own top-right text (the folded
    /// panel lets every click through, so its tooltip never shows) and on the open panel, where it has more room.
    /// </summary>
    void FitBadges()
    {
        var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
        // Folded: name, levels, badge, "F3 opens" on one line of 390.
        ZoneNameFolded.MaxWidth = 170;
        foreach (var e in new FrameworkElement[] { ZoneNameFolded, LevelsFolded, BadgeFolded, FoldedOpens }) e.Measure(any);
        var room = FoldedLine - LevelsFolded.DesiredSize.Width - FoldedOpens.DesiredSize.Width;
        var badge = BadgeFolded.Visibility == Visibility.Visible ? BadgeFolded.DesiredSize.Width - BadgeFolded.Margin.Left + 6 : 0; // with its inline margin
        var inline = room - badge >= Math.Min(ZoneNameFolded.DesiredSize.Width, FoldedNameMin);
        PlaceBadge(BadgeFolded, inline, 5, new Thickness(6, 1, 0, 0));
        ZoneNameFolded.MaxWidth = Math.Clamp(Math.Floor(inline ? room - badge : room), 60, 170);
        // Open: the name's column takes what the levels and the badge leave of 410 - the whole name, or the badge (and then the levels) go under it.
        ZoneName.Measure(any);
        LevelsOpen.Measure(any);
        BadgeOpen.Measure(any);
        var name = ZoneName.DesiredSize.Width;
        var levels = LevelsOpen.DesiredSize.Width - LevelsOpen.Margin.Left - LevelsOpen.Margin.Right; // without its margin, which moves with it
        var openBadge = BadgeOpen.Visibility == Visibility.Visible ? BadgeOpen.DesiredSize.Width - BadgeOpen.Margin.Left - BadgeOpen.Margin.Right + 6 : 0;
        var levelsInline = OpenLine - (levels + 10) >= name;
        var badgeInline = levelsInline && OpenLine - (levels + 10) - openBadge >= name;
        PlaceBadge(BadgeOpen, badgeInline, 3, new Thickness(6, 0, 0, 2));
        Grid.SetRow(LevelsOpen, levelsInline ? 0 : 1);
        Grid.SetColumn(LevelsOpen, levelsInline ? 1 : 0);
        Grid.SetColumnSpan(LevelsOpen, levelsInline ? 1 : 3);
        LevelsOpen.HorizontalAlignment = levelsInline ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        LevelsOpen.Margin = levelsInline ? new Thickness(10, 0, 0, 2) : new Thickness(0, 5, 0, 1);
        if (!levelsInline) BadgeOpen.Margin = new Thickness(levels + 10, 5, 0, 0); // after the levels on the line under the name
    }

    /// <summary>The badge in its line's third column (inline, with that margin) or on the second row from the first column, left-aligned.</summary>
    static void PlaceBadge(Border badge, bool inline, int columns, Thickness inlineMargin)
    {
        Grid.SetRow(badge, inline ? 0 : 1);
        Grid.SetColumn(badge, inline ? 2 : 0);
        Grid.SetColumnSpan(badge, inline ? 1 : columns);
        badge.HorizontalAlignment = inline ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        badge.Margin = inline ? inlineMargin : new Thickness(0, 5, 0, 0);
    }

    /// <summary>"Monster level 2 · You 3" (numbers bold).</summary>
    void FillLevels(StackPanel host)
    {
        host.Children.Clear();
        var muted = Look("OnSurfaceMuted");
        host.Children.Add(Text("Monster level", 12, muted));
        host.Children.Add(Text(_view.MonsterLevel?.ToString() ?? "–", 12, null, FontWeights.Bold, 6));
        host.Children.Add(Text("·", 12, Look("OnSurfaceFaint"), null, 6));
        host.Children.Add(Text("You", 12, muted, null, 6));
        host.Children.Add(Text(_view.YouLevel?.ToString() ?? "–", 12, null, FontWeights.Bold, 6));
    }

    /// <summary>The EXP badge's pill in its place (collapsed while a level is not known).</summary>
    void FillBadge(Border host)
    {
        host.Child = null;
        host.Visibility = Visibility.Collapsed;
        if (Band(_view.MonsterLevel, _view.YouLevel) is not { } band) return;
        var colour = Look(band.Key) is SolidColorBrush b ? b.Color : Colors.White;
        host.Child = new Border
        {
            Padding = new Thickness(7, 1, 7, 1), CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromArgb(0x26, colour.R, colour.G, colour.B)),
            Child = new TextBlock { Text = band.Text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(colour) },
        };
        host.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// The level badge: the zone's monster level against his, and what EXP the zone's monsters give him (T33, since 12-07; it replaces the bands
    /// CLAUDE-CHOICE(level-bands) and (level-over)). His words 12-07 06:2x UTC: "right now it's telling me I'm 5 under, but that's actually not a problem
    /// for this zone ... because of the EXP formula I just sent you around EXP thresholds and what you have to beat, because it does depend on what level
    /// you are." The formula is his picture's (<see cref="ExpShare"/>). The wording is his (12-07 07:26 UTC): "Just want to make sure it actually says
    /// like your like I don't know, 1 under EXP floor with X penalty. Is sort of what it should say. Just want to make sure we know that it should be in
    /// the formula, like what the penalty is too." - "full EXP" within the threshold; past it "1 under EXP floor - 4% penalty" (the levels past the
    /// threshold, the formula's penalty (1 - share) x 100 rounded).
    /// CLAUDE-CHOICE(exp-over-wording): monsters past the threshold below his level read "N over EXP ceiling - X% penalty" (his words name only the
    /// "under" side) | IMPLIES: a zone far below him reads as a cap he is over, with the same penalty from the formula (CLAUDE-CHOICE(exp-both-sides)).
    /// CLAUDE-CHOICE(exp-colours): full EXP green (VerdictBetter); 90-99% no colour (OnSurfaceMuted, as the levels); 50-89% amber (VerdictEven); under
    /// 50% red (VerdictWorse), by the share's percent (100 - the penalty) | IMPLIES: a few percent lost is not flagged (he: "that's actually not a problem for this zone");
    /// amber is "this zone costs real EXP", red "half or more of it is lost" (his picture, very roughly: 1 level 5-10%, 2-3 levels 20-50%, 4+ 60+%).
    /// CLAUDE-CHOICE(level-unknown): no pill while either level is not known (the log has no level-up line yet) | IMPLIES: "You –" until he levels once
    /// after the log starts, or the last 8 MB of the log hold a level-up.
    /// The badge reads the same open and folded; both panes keep design 13's widths (open 440, folded 420); the two levels stay beside the zone's name.
    /// </summary>
    public static (string Text, string Key)? Band(int? monster, int? you)
    {
        if (monster is not { } m || you is not { } y) return null;
        var share = ExpShare(y, m);
        if (share >= 1) return ("full EXP", "VerdictBetter");
        // CLAUDE-CHOICE(exp-above-65): above level 65 (his picture gives the multiplier "up to level 65" only) the same threshold and multiplier are
        // used, the penalty marked "~" ("1 under EXP floor - ~22% penalty") | IMPLIES: past the campaign's levels the badge still reads full / a
        // penalty, shown as a rough one; no other penalty above 65 is counted.
        var penalty = Math.Max(1, (int)Math.Round((1 - share) * 100, MidpointRounding.AwayFromZero));
        var percent = 100 - penalty;
        var past = Math.Abs(m - y) - ExpThreshold(y);
        var text = $"{past} {(m > y ? "under EXP floor" : "over EXP ceiling")} - {(y > ExpFormulaMaxLevel ? "~" : "")}{penalty}% penalty";
        return (text, percent >= 90 ? "OnSurfaceMuted" : percent >= 50 ? "VerdictEven" : "VerdictWorse");
    }

    /// <summary>The highest level his picture's multiplier is given for ("Up to level 65").</summary>
    public const int ExpFormulaMaxLevel = 65;

    /// <summary>His picture's threshold: "Threshold = 3 + 1 per 16 player levels. Example: Level 24 -> Threshold = 4 levels (full EXP from monsters level
    /// 24-28)." - full EXP while the monsters are within this many levels of his, above or below.</summary>
    public static int ExpThreshold(int you) => 3 + Math.Max(0, you) / 16;

    /// <summary>
    /// The share of a monster's base EXP he gets (1 = full), from his picture (12-07): "Your EXP is reduced when fighting monsters far from your level.
    /// Threshold = 3 + 1 per 16 player levels." ... "Up to level 65, the following multiplier determines the percentage of a monster's base EXP that you
    /// receive: ((playerLevel + 5) / (playerLevel + 5 + effectiveDifference^(2.5)))^(1.3)". effectiveDifference = |monster - you| - threshold (the
    /// items file's reading, T33: the difference counted past the threshold; 0 or less is full EXP).
    /// CLAUDE-CHOICE(exp-both-sides): the threshold counts on both sides - monsters that many levels below him give full EXP too, and past it the same
    /// multiplier - as Path of Exile 1's documented formula does; his picture's example names only the side above ("24-28") | IMPLIES: a zone far
    /// below him reads "EXP N%" as one far above does; if the game spares the side below, the badge shows a loss that is not there.
    /// </summary>
    public static double ExpShare(int you, int monster)
    {
        var effective = Math.Abs(monster - you) - ExpThreshold(you);
        if (effective <= 0) return 1;
        var l = you + 5.0;
        return Math.Pow(l / (l + Math.Pow(effective, 2.5)), 1.3);
    }

    void DrawPicture()
    {
        var pictures = _view.Zone?.Pictures ?? [];
        if (pictures.Count == 0)
        {
            // CLAUDE-CHOICE(no-pictures-no-frame): a zone without pictures (or not in the guide) has no picture frame | IMPLIES: the open panel is
            // shorter there; nothing empty is shown.
            PictureFrame.Visibility = Visibility.Collapsed;
            Picture.Source = null;
            return;
        }
        PictureFrame.Visibility = Visibility.Visible;
        _picture = Math.Clamp(_picture, 0, pictures.Count - 1);
        var picture = pictures[_picture];
        var sameKind = pictures.Where(p => p.Kind == picture.Kind).ToList();
        PictureChip.Text = $"{picture.Kind} {sameKind.IndexOf(picture) + 1} of {sameKind.Count}";
        // CLAUDE-CHOICE(arrows-stop-at-ends) (design 13: the left arrow faint on the first): the arrows step through the zone's pictures in the guide's
        // order and stop at the first and last (that arrow faint) | IMPLIES: no wrap-around; one picture, no arrows.
        PrevButton.Visibility = NextButton.Visibility = pictures.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PrevButton.IsEnabled = _picture > 0;
        NextButton.IsEnabled = _picture < pictures.Count - 1;
        _ = LoadPictureAsync(picture.Url, ++_pictureLoad);
    }

    async Task LoadPictureAsync(string url, int load)
    {
        Picture.Source = null;
        PictureStatus.Text = "Loading the guide's picture ...";
        try
        {
            var image = await GuidePictures.GetAsync(url);
            if (load != _pictureLoad) return;
            Picture.Source = image;
            PictureStatus.Text = "";
        }
        catch (Exception ex)
        {
            if (load != _pictureLoad) return;
            PictureStatus.Text = $"The guide's picture did not load ({ex.Message}).";
            Log.Warn($"Campaign mode: a picture of {_view.Name} did not load ({ex.Message}): {url}");
        }
    }

    /// <summary>
    /// The notes: the main ones whole (open; they scroll, CLAUDE-CHOICE(main-notes-scroll)), or every section in a scrolling list (All notes), or
    /// the message in their place.
    /// CLAUDE-CHOICE(notes-max-height): the All notes list is at most 540 high under a picture (790 without) at 1080p, its 10 of clear space above
    /// included (notes-clear-top) | IMPLIES: the open panel stays
    /// inside the game's height (8 down since 12-07, about 110 to spare); longer notes scroll with the wheel.
    /// </summary>
    void DrawNotes()
    {
        FillNotes();
        // notes-clear-top: the areas' own 10 above (CampaignPanel.xaml) stands in for the first note's.
        foreach (var list in new[] { Notes, AllNotes })
            if (list.Children.Count > 0 && list.Children[0] is FrameworkElement first)
                first.Margin = new Thickness(first.Margin.Left, 0, first.Margin.Right, first.Margin.Bottom);
    }

    void FillNotes()
    {
        Notes.Children.Clear();
        AllNotes.Children.Clear();
        var zone = _view.Zone;
        IReadOnlyList<GuideSection> main = zone is null ? [] : MainSections(zone);
        var more = zone != null && zone.Sections.Count > main.Count;
        // CLAUDE-CHOICE(all-notes-only-when-more): "All notes" shows only when the guide has notes beyond the main ones | IMPLIES: no button that
        // would change nothing.
        AllNotesButton.Visibility = more || _allNotes ? Visibility.Visible : Visibility.Collapsed;
        AllNotesButton.Content = _allNotes ? "Fewer notes" : "All notes";
        WarningShown = false;
        if (!_open) return;

        // CLAUDE-CHOICE(warning-first-note): a warning (the game run as administrator) is the open panel's first note, above the guide's, in the main
        // notes view | IMPLIES: he sees it each time the panel opens on a new zone; All notes and the folded line do not repeat it.
        if (_view.Warning is { Length: > 0 } warning && !_allNotes)
        {
            Notes.Children.Add(Note("This app cannot read the game's keys", warning));
            WarningShown = true;
        }
        NotesScroll.MaxHeight = MainNotesHeight - NotesClearTop;
        if (zone is null || zone.Sections.Count == 0)
        {
            AllNotesScroll.Visibility = Visibility.Collapsed;
            NotesScroll.Visibility = Visibility.Visible;
            Notes.Children.Add(Note("Notes", _view.Message ?? "The guide has no notes for this zone."));
            return;
        }
        if (!_allNotes)
        {
            AllNotesScroll.Visibility = Visibility.Collapsed;
            NotesScroll.Visibility = Visibility.Visible;
            foreach (var section in main) Notes.Children.Add(Note(section.Title, section.Text));
            return;
        }
        NotesScroll.Visibility = Visibility.Collapsed;
        AllNotesScroll.Visibility = Visibility.Visible;
        AllNotesScroll.MaxHeight = (zone.Pictures.Count > 0 ? 540 : 790) - NotesClearTop;
        if (zone.Confidence is { Length: > 0 } confidence)
            AllNotes.Children.Add(Text("Confidence: " + confidence, 11, Look("OnSurfaceMuted"), null, 0, new Thickness(0, 10, 0, 0)));
        foreach (var section in zone.Sections) AllNotes.Children.Add(Note(section.Title, section.Text));
        if (_view.Credit is { Length: > 0 } credit)
        {
            var line = Text(credit, 11, Look("OnSurfaceFaint"), null, 0, new Thickness(0, 10, 0, 0));
            line.TextWrapping = TextWrapping.Wrap;
            AllNotes.Children.Add(line);
        }
    }

    /// <summary>
    /// The sections the open panel shows (design 13: "Points of interest, Route, Drops here").
    /// CLAUDE-CHOICE(main-sections): the guide's Points of Interest (or Goals), its Route, and a drops / rewards section when it has one, in that order;
    /// with fewer than two of those, its first other sections (in the guide's order) fill up to two | IMPLIES: the guide has no "drops" sections on its
    /// four pages (12-06) - what drops (boss rewards, gems) sits in its Points of Interest; every section is under All notes.
    /// </summary>
    public static IReadOnlyList<GuideSection> MainSections(GuideZone zone)
    {
        var picked = new List<GuideSection>();
        void Take(params string[][] tries)
        {
            foreach (var words in tries)
            {
                var found = zone.Sections.FirstOrDefault(s => !picked.Contains(s) && words.Any(w => s.Title.Contains(w, StringComparison.OrdinalIgnoreCase)));
                if (found is null) continue;
                picked.Add(found);
                return;
            }
        }
        Take(["interest"], ["goal"]);
        Take(["route"], ["exit"]);
        Take(["drop", "reward", "loot"]);
        if (picked.Count >= 2) return picked;
        foreach (var other in zone.Sections)
        {
            if (picked.Count >= 2) break;
            if (!picked.Contains(other)) picked.Add(other);
        }
        // With fillers, all in the guide's order.
        return picked.OrderBy(s => IndexOf(zone.Sections, s)).ToList();
    }

    static int IndexOf(IReadOnlyList<GuideSection> list, GuideSection section)
    {
        for (var i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], section)) return i;
        return int.MaxValue;
    }

    /// <summary>A note: its label (10, capitals, faint) and its bubble (radius 10, padding 10,6; 12.5 text).</summary>
    FrameworkElement Note(string title, string text)
    {
        var body = new TextBlock
        {
            Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = NoteLineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        panel.Children.Add(Text(title.ToUpperInvariant(), 10, Look("OnSurfaceFaint")));
        panel.Children.Add(new Border
        {
            Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Background = Look("BubbleFill"), BorderBrush = Look("BubbleRing"), Child = body,
        });
        return panel;
    }

    static TextBlock Text(string text, double size, Brush? colour, FontWeight? weight = null, double left = 0, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, Margin = margin ?? new Thickness(left, 0, 0, 0) };
        if (colour != null) t.Foreground = colour;
        if (weight is { } w) t.FontWeight = w;
        return t;
    }

    Brush Look(string key) => TryFindResource(key) as Brush ?? Brushes.White;

    // ---------- the shared look ----------

    /// <summary>
    /// The shared look's keys this panel uses (Theme/Tokens.xaml, by DynamicResource). The theme is being changed tonight (a key was renamed while this
    /// was built), so a key the app does not have falls back to the design's value here and is written to the log once - a renamed key never stops the
    /// panel from opening.
    /// </summary>
    void UseSharedLook()
    {
        var keys = new (string Key, object Fallback)[]
        {
            ("AppFont", new FontFamily("Segoe UI Variable Text, Segoe UI")),
            ("OnSurface", Solid(0xEC, 0xED, 0xF2)), ("OnSurfaceMuted", Solid(0x9A, 0x9D, 0xAB)), ("OnSurfaceFaint", Solid(0x62, 0x65, 0x6F)),
            ("Live", Solid(0x4A, 0xDE, 0x9A)), ("VerdictBetter", Solid(0x4A, 0xDE, 0x9A)), ("VerdictEven", Solid(0xE7, 0xC5, 0x5B)),
            ("VerdictWorse", Solid(0xF2, 0x71, 0x6B)), ("BubbleFill", Solid(0xFF, 0xFF, 0xFF, 0x09)), ("BubbleRing", Solid(0xFF, 0xFF, 0xFF, 0x12)),
        };
        var missing = new List<string>();
        foreach (var (key, fallback) in keys)
        {
            if (TryFindResource(key) != null) continue;
            Resources[key] = fallback;
            missing.Add(key);
        }
        if (missing.Count > 0) Log.Warn($"Campaign mode: the app's look has no {string.Join(", ", missing)}; the panel uses design 13's values for them.");
    }

    /// <summary>
    /// A panel made on a thread other than the app's (the check's) loads its own copy of the shared look (Theme/Tokens.xaml and Controls.xaml, as
    /// App.xaml merges them): the app's resources belong to the app's thread.
    /// </summary>
    void LoadOwnLook()
    {
        foreach (var part in new[] { "Theme/Tokens.xaml", "Theme/Controls.xaml" })
        {
            try { Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/PoE2PriceTool.App;component/{part}") }); }
            catch (Exception ex) { Log.Warn($"Campaign mode: the panel did not load the app's {part} ({ex.Message}); it uses design 13's values."); }
        }
    }

    static SolidColorBrush Solid(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    // ---------- the buttons ----------

    // CLAUDE-CHOICE(click-keeps-open): a click on any of the panel's buttons stops the fold timer, so a panel he is using stays open | IMPLIES: Fold or
    // F3 folds it then.

    void Prev_Click(object sender, RoutedEventArgs e)
    {
        _fold.Stop();
        if (_picture <= 0) return;
        _picture--;
        DrawPicture();
    }

    void Next_Click(object sender, RoutedEventArgs e)
    {
        _fold.Stop();
        _picture++;
        DrawPicture();
    }

    void AllNotes_Click(object sender, RoutedEventArgs e)
    {
        _fold.Stop();
        _allNotes = !_allNotes;
        DrawNotes();
        NotesToTop();
    }

    // CLAUDE-CHOICE(wheel-keeps-open) (T35): on the panel F3 opened, the wheel over the notes stops the fold timer, as a click on a button does; on
    // the one opened by itself on a new zone it never does (the wheel does not reach it there, CLAUDE-CHOICE(wheel-only-when-f3-open), and this
    // guard holds if one did) | IMPLIES: the auto-opened panel always folds after its 8 s unless a button is clicked; F3 or Fold folds an F3 one.
    void Notes_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (_byF3) _fold.Stop();
    }

    void Fold_Click(object sender, RoutedEventArgs e)
    {
        _fold.Stop();
        SetOpen(false);
    }

    // ---------- for the check (CampaignCheck; nothing in the app calls these) ----------

    internal ZoneView View => _view;
    internal bool PictureShown => PictureFrame.Visibility == Visibility.Visible && Picture.Source != null;
    internal bool PictureFailed => PictureStatus.Text.StartsWith("The guide's picture did not load", StringComparison.Ordinal);
    internal string PictureState => PictureShown
        ? $"shown, {PictureChip.Text}, {(Picture.Source as BitmapSource)?.PixelWidth} x {(Picture.Source as BitmapSource)?.PixelHeight} px"
        : PictureFrame.Visibility != Visibility.Visible ? "no picture frame" : PictureStatus.Text;

    /// <summary>What a click on the panel does to its fold timer (stops it).</summary>
    internal void KeepOpen() => _fold.Stop();

    /// <summary>The fold timer is running (the panel will fold by itself).</summary>
    internal bool FoldPending => _fold.IsEnabled;

    /// <summary>The notes showing now (main or All notes): their scroll area, in this window's units, and how far they scroll.</summary>
    internal (Rect Area, double Offset, double Scrollable) NotesState()
    {
        UpdateLayout();
        var scroll = AllNotesScroll.Visibility == Visibility.Visible ? AllNotesScroll : NotesScroll;
        if (scroll.Visibility != Visibility.Visible || scroll.ActualHeight <= 0) return (Rect.Empty, 0, 0);
        var area = scroll.TransformToAncestor(this).TransformBounds(new Rect(0, 0, scroll.ActualWidth, scroll.ActualHeight));
        return (area, scroll.VerticalOffset, scroll.ScrollableHeight);
    }

    /// <summary>The wheel turned over the notes' middle by this many notches (down is positive), routed as WPF routes the game's wheel: the preview
    /// to the window, then the wheel to the element under the point.</summary>
    internal void WheelNotes(int notches)
    {
        var (area, _, _) = NotesState();
        if (area.IsEmpty) return;
        var target = InputHitTest(new Point(area.X + area.Width / 2, area.Y + area.Height / 2)) as UIElement ?? NotesScroll;
        for (var notch = 0; notch < Math.Abs(notches); notch++)
        {
            foreach (var routed in new[] { System.Windows.Input.Mouse.PreviewMouseWheelEvent, System.Windows.Input.Mouse.MouseWheelEvent })
            {
                target.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount,
                    notches > 0 ? -120 : 120) { RoutedEvent = routed });
            }
            UpdateLayout();
        }
    }

    /// <summary>The folded line: the width its pieces want (the zone's name, the levels and badge, "F3 opens", with their margins) and the room inside
    /// the folded pane.</summary>
    internal (double Needed, double Room) FoldedRoom()
    {
        UpdateLayout();
        var needed = FoldedPart.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 0).Sum(c => c.DesiredSize.Width);
        var room = Frame.Width - Frame.Padding.Left - Frame.Padding.Right - Frame.BorderThickness.Left - Frame.BorderThickness.Right;
        return (needed, room);
    }

    /// <summary>Where the EXP badges sit (true: on the zone's line), whether the open panel's levels are on the zone's line, the open zone name's drawn
    /// width and its whole width (a TextBlock of its font measured with no limit: wider than drawn means cut with "...").</summary>
    internal (bool OpenInline, bool FoldedInline, double OpenName, bool OpenLevelsInline, double OpenNameWhole) BadgePlaces()
    {
        UpdateLayout();
        var probe = new TextBlock
        {
            Text = ZoneName.Text, FontFamily = ZoneName.FontFamily, FontSize = ZoneName.FontSize, FontWeight = ZoneName.FontWeight, FontStyle = ZoneName.FontStyle,
            FontStretch = ZoneName.FontStretch,
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return (Grid.GetRow(BadgeOpen) == 0, Grid.GetRow(BadgeFolded) == 0, ZoneName.ActualWidth, Grid.GetRow(LevelsOpen) == 0, probe.DesiredSize.Width);
    }

    /// <summary>The room inside the open pane for one line (410 at 1080p, design 13).</summary>
    internal static double OpenLineRoom => OpenLine;

    /// <summary>The clear space between the notes' area and what is above it (the zone's line with its badge, or the picture) - UL15-2.</summary>
    internal double NotesClearAbove()
    {
        UpdateLayout();
        var scroll = AllNotesScroll.Visibility == Visibility.Visible ? AllNotesScroll : NotesScroll;
        FrameworkElement above = PictureFrame.Visibility == Visibility.Visible ? PictureFrame : ZoneLine;
        if (scroll.Visibility != Visibility.Visible || !OpenPart.IsVisible) return double.NaN;
        var top = scroll.TransformToAncestor(this).Transform(new Point(0, 0)).Y;
        var bottom = above.TransformToAncestor(this).Transform(new Point(0, above.ActualHeight)).Y;
        return (top - bottom) / _scale;
    }

    /// <summary>Where the pane itself (not its shadow pad) sits over a game of this size.</summary>
    internal Rect PaneIn(Size game)
    {
        UpdateLayout();
        var at = PlaceIn(game);
        return new Rect(at.X + Pad.Margin.Left * _scale, at.Y + Pad.Margin.Top * _scale, Frame.ActualWidth * _scale, Frame.ActualHeight * _scale);
    }

    /// <summary>The arrows: the next (1) or previous (-1) picture.</summary>
    internal void StepPicture(int by)
    {
        if (by > 0) Next_Click(this, new RoutedEventArgs());
        else Prev_Click(this, new RoutedEventArgs());
    }

    // ---------- pictures of the panel (the check) ----------

    /// <summary>The panel as drawn now, at 96 dpi (1 = the design's 1080p pixels when the scale is 1): for the check's pictures.</summary>
    public BitmapSource Snapshot()
    {
        // CLAUDE-CHOICE(check-picture-at-rest): a picture taken while the face fades in (the check takes its first right after StartTracking) is of the face
        // at rest - the fade's hold or the fade itself is let go for it; one taken while it fades out is as drawn | IMPLIES: the check's pictures of the
        // panel are whole, as before T166; Claude's check runs only.
        if (!_fadingOut) Root.BeginAnimation(OpacityProperty, null);
        UpdateLayout();
        var w = Math.Max(1, (int)Math.Ceiling(Root.ActualWidth * _scale));
        var h = Math.Max(1, (int)Math.Ceiling(Root.ActualHeight * _scale));
        var visual = new DrawingVisual();
        // The brush's view is Root's own rectangle (its shadow pad included), stretched to the scaled size.
        var brush = new VisualBrush(Root)
        {
            Viewbox = new Rect(0, 0, Root.ActualWidth, Root.ActualHeight), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill,
        };
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Where the pane's window sits over a game of this width (the check draws the panel into a stand-in of the game at this place).</summary>
    public Point PlaceIn(Size game) => new(game.Width - ActualWidth + (PadRight - GameRight) * _scale, (GameTop - PadTop) * _scale);

    // ---------- Win32 ----------

    const int GwlExStyle = -20;
    const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
