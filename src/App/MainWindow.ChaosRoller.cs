using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.App.Overlay;
using PoE2PriceTool.Crafting;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.App;

/// <summary>
/// The chaos roller (round 136). Dillon 12-29 06:27 UTC: "I would love to build a feature to chaos slam bases while I have regular chaos orbs that stops on
/// a specific mod. Walk me through this." 06:44 UTC: "maybe what you do is after control seeing an item, they're like under after the 3 dots, there's like
/// the option to chaos spam item, and then the dialog comes up that you're talking about here. Press start. Like then like the little overlay pops up."
/// ~16:10 UTC: "Ideally, the app is doing the pressing on the chaos orbs."
/// How: the price check's "⋯ &gt; Chaos spam this item" opens the dialog - the modifiers the item's base can roll (the affix picker's own list, GatherSide),
/// each with a tick and "T{n} or better", any one or all of them, and how many orbs at most; Start closes it and opens the panel over the game
/// (ChaosRollerPanel), which asks him to point at his Chaos Orbs and at the item (a Space press over each); then the roller's own thread uses one orb at a
/// time and reads the item's advanced copy after each (ChaosRollerHands, the loop Core ChaosRollLoop) until the target is met, the orbs run out, the
/// limit is reached or he moves the mouse or presses a key. On a hit: a sound and the red STOP panel, up until his next key or click.
/// BY HAND (round 148), the dialog's second choice. Dillon 12-31 23:50 UTC: "Could you build out a feature in for chaos spamming where I want to do it
/// manually, but what you do is that you control a shift button. So when I actually hit the mod, you basically unselect shift so that I can't click it
/// anymore." He picks his Chaos Orb up (a right click on the stack, no Shift), hovers the item and presses Space; the app reads the item, holds Shift,
/// reads the item after each of his clicks (ChaosHandLoop) and on a hit lets go of Shift at once and holds back his left clicks on the game until he
/// right-clicks or presses a key.
/// Never in a check run (TestMode): there only the dialog's and the panel's pictures when POE2PT_ROLLER_SHOT asks for them.
/// </summary>
public partial class MainWindow
{
    /// <summary>One run of the roller: its hands in the game, its panel, what it stops on; ByHand: he clicks, the app holds Shift (round 148).</summary>
    sealed record ChaosSession(ChaosRollerHands Hands, ChaosRollerPanel Panel, ChaosTarget Target, int Limit, IntPtr Game, string Item, bool ByHand = false);

    ChaosSession? _chaos;

    /// <summary>
    /// CLAUDE-CHOICE(roller-default-limit): "Stop after 50 orbs" until he changes it in the dialog | IMPLIES: a run he leaves alone spends at most 50 Chaos
    /// Orbs (about half a minute of rolling).
    /// </summary>
    const int ChaosDefaultLimit = 50;

    /// <summary>
    /// CLAUDE-CHOICE(roller-end-shown-5s): a run that ends without a hit leaves its last state on the panel 5 s, then the panel fades | IMPLIES: "Stopped
    /// by you" or "did not change" can be read, and the panel is gone without a click.
    /// </summary>
    static readonly TimeSpan ChaosEndShown = TimeSpan.FromSeconds(5);

    /// <summary>At launch (from OnSourceInitialized): a running roller is stopped when the app closes. In a check run only the pictures POE2PT_ROLLER_SHOT
    /// asks for, once the app's data is in.</summary>
    void StartChaosRoller()
    {
        if (TestMode)
        {
            if (Environment.GetEnvironmentVariable("POE2PT_ROLLER_SHOT") is { Length: > 0 } shot) ChaosShotCheckWhenReady(shot);
            return;
        }
        Closed += (_, _) => _chaos?.Hands.Stop("the app closed");
    }

    /// <summary>
    /// Why the item cannot be chaos rolled, or null when it can.
    /// CLAUDE-CHOICE(roller-which-items): "Chaos spam this item" is offered for an item copied from the game (not a New item or a listing) that is rare,
    /// identified, not corrupted or mirrored, of a class whose bases are crafted on (EquipmentBases.IsGear: weapons, armour, offhands, jewellery, jewels,
    /// flasks) | IMPLIES: a unique, magic, normal, currency or corrupted item has no such entry under its "⋯".
    /// </summary>
    string? ChaosRollWhyNot(CheckEntry entry)
    {
        if (entry.Copied is not { } c || entry.Made) return "it was not copied from the game";
        if (!c.Rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase)) return "it is not rare";
        if (!c.Identified || c.Corrupted || c.Mirrored) return "it is unidentified, corrupted or mirrored";
        var cls = _e.Names?.ItemClass(entry.Item.BaseType) ?? _e.ClassOf(entry.Item);
        return cls is { Length: > 0 } && EquipmentBases.IsGear(cls) ? null : "it is not a piece of equipment";
    }

    bool CanChaosRoll(CheckEntry entry) => ChaosRollWhyNot(entry) is null;

    /// <summary>The "⋯" list's entry (MoreButton), as Send to crafting bases' button.</summary>
    Button ChaosRollButton(CheckEntry entry)
    {
        var button = new Button
        {
            Content = "Chaos spam this item", Height = 32, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 6), FontSize = 13,
            IsEnabled = !entry.Busy && _chaos is null,
            ToolTip = "Picks the modifiers to stop on, then the app uses your Chaos Orbs on this item one at a time in the game, reading the item after each, " +
                      "until it has them. Move the mouse or press a key to stop it. Or you click the orbs yourself: the app holds Shift, reads the item after " +
                      "each of your clicks and lets go of Shift on a hit.",
        };
        button.Click += (_, _) => OpenChaosRoller(entry);
        return button;
    }

    // ---------- the dialog ----------

    /// <summary>The dialog's pieces: its root, its rows, and what it asks.</summary>
    sealed class ChaosForm
    {
        public required FrameworkElement Root;
        public required Button Start, Cancel;
        public required RadioButton All;
        /// <summary>"I click them - the app holds Shift and lets go of it on a hit" (round 148); unticked: the app clicks the orbs.</summary>
        public required RadioButton ByHand;
        public required TextBox LimitBox;
        public required TextBox Search;
        public List<(ModFamily Family, CheckBox Tick, ComboBox Tier, FrameworkElement Row)> Rows = [];

        public int? Limit => int.TryParse(LimitBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 9999 ? n : null;

        public ChaosTarget Target => new(
            // An augment's group's row says its group ("#% increased Critical Hit Chance (Kolr's Hunt)"): two rows of one stat are told apart in the log.
            [.. Rows.Where(r => r.Tick.IsChecked == true).Select(r => ChaosWanted.Of(r.Family, r.Tier.SelectedItem is ComboBoxItem { Tag: int n } ? n : 1,
                IsBaseGroup(r.Family) ? null : $"{r.Family.Shown} ({(r.Family.Group.EndsWith(" Prefix", StringComparison.Ordinal) || r.Family.Group.EndsWith(" Suffix", StringComparison.Ordinal) ? r.Family.Group[..^7] : r.Family.Group)})"))],
            All.IsChecked == true);
    }

    void OpenChaosRoller(CheckEntry entry)
    {
        if (_chaos is not null)
        {
            StatusText.Text = "Chaos roller: one is running already - move the mouse or press a key in the game to stop it first.";
            return;
        }
        if (ChaosRollWhyNot(entry) is { } whyNot)
        {
            Log.Info($"Chaos roller: not offered for {entry.Title} - {whyNot}.");
            return;
        }
        var item = entry.Item;
        var cls = _e.Names?.ItemClass(item.BaseType) ?? _e.ClassOf(item);
        var opened = ChaosAugmentGroups(item);
        if (opened.Count > 0) Log.Info($"Chaos roller: {entry.Title} can also roll {string.Join(", ", opened.Where(g => g.EndsWith(" Prefix", StringComparison.Ordinal)).Select(g => g[..^7]))} modifiers (an augment in it).");
        if (ChaosDialog(item.Name, item.BaseType, JudgedItemLevel(entry), cls, out var why, opened) is not { } form)
        {
            StatusText.Text = $"Chaos roller: {why}";
            Log.Warn($"Chaos roller: the dialog was not opened for {entry.Title} - {why}");
            return;
        }
        var area = SystemParameters.WorkArea;
        var win = Dialog("Chaos spam this item", Math.Min(760, area.Width - 40), Math.Min(860, area.Height - 40));
        win.Content = form.Root;
        form.Cancel.Click += (_, _) => win.Close();
        form.Start.Click += (_, _) =>
        {
            if (form.Limit is not { } limit || form.Target.Wanted.Count == 0) return;
            var target = form.Target;
            var byHand = form.ByHand.IsChecked == true;
            win.Close();
            StartChaosRoll(entry, target, limit, byHand);
        };
        win.Loaded += (_, _) => form.Search.Focus();
        win.ShowDialog();
    }

    /// <summary>
    /// The dialog's content for a base: the item's name and base, a search box, the modifiers the base can roll in two groups (Prefixes, Suffixes), each a
    /// tick, its words and "T{n} or better", Any one / All of them, "Stop after N orbs", Cancel and Start. Null with why when the base's modifiers are not
    /// known. The modifiers are the affix picker's (GatherSide: the game's files, else RePoE's catalogue).
    /// CLAUDE-CHOICE(roller-base-mods-only): only the base's own modifiers are listed - a Chaos Orb rolls neither desecrated nor essence modifiers, nor the
    /// game's other groups (Thrud's Might and the like) | IMPLIES: a modifier only an omen or a bone gives is not offered.
    /// CHANGED round 142 (Dillon 12-30, on his Plague Caress with Kolr's Hunt in it: "You're missing mods. I don't see +2 to projectile skills in here."):
    /// a soul-core group an augment in the item opens (alsoGroups, from ChaosAugmentGroups: "Kolr's Hunt Prefix" / "Kolr's Hunt Suffix") is listed too,
    /// each of its rows marked with the group's name - with that augment socketed a Chaos Orb rolls its modifiers like the base's own.
    /// CLAUDE-CHOICE(roller-default-tier): each modifier's tier starts at the best its tier list allows at the item's level (T1 when the item level is not
    /// known); a tier above the item's level is listed, marked with the level it needs | IMPLIES: ticking a line asks for the best it can roll on this item
    /// at once; he lowers it in its list.
    /// CLAUDE-CHOICE(roller-unsearchable-blocked): a modifier with a line the trade site has no stat for is shown gray and cannot be ticked | IMPLIES: the
    /// roller judges lines by their trade stats, so such a line could never be found.
    /// </summary>
    ChaosForm? ChaosDialog(string name, string baseType, int? itemLevel, string? itemClass, out string? why, IReadOnlySet<string>? alsoGroups = null)
    {
        why = null;
        var sides = new List<(string Title, List<PickRow> Rows)>();
        foreach (var (gen, title) in new[] { ("prefix", "PREFIXES"), ("suffix", "SUFFIXES") })
        {
            if (GatherSide(AffixPickMode.Values, baseType, [baseType], gen, _ => false, _ => false, null, itemClass, out var sideWhy) is not { } side)
            {
                why = sideWhy;
                continue;
            }
            var rows = side.Rows.Where(r => r.Family is { } f && f.Kind is ModKinds.Regular or ModKinds.Hybrid
                                            && (!side.FromGame || IsBaseGroup(f) || alsoGroups?.Contains(f.Group) == true)).ToList();
            sides.Add((title, rows));
        }
        if (sides.Sum(s => s.Rows.Count) == 0)
        {
            why ??= $"no modifiers are known for {baseType}";
            return null;
        }

        var root = new DockPanel { Margin = new Thickness(24) };
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock { Text = "Chaos spam this item", Style = (Style)FindResource("Headline") });
        var named = name.Length > 0 && name != baseType ? $"{name}, {baseType}" : baseType;
        head.Children.Add(Text($"{named}{(itemLevel is { } il ? $" - item level {il}" : "")}", 13, Muted(), margin: new Thickness(0, 4, 0, 0)));
        head.Children.Add(Text("Tick what to stop on. The app clicks the orbs: after Start, point at your Chaos Orbs and press Space, then at the item and press " +
                               "Space; the app then uses one orb at a time, holding Alt so the game shows the tiers - move the mouse or press a key to stop it. Or you click " +
                               "them: after Start, right-click a Chaos Orb, hover the item and press Space; the app holds Shift, reads the item after each of your " +
                               "clicks and lets go of Shift on a hit - any key stops it.", 12, Muted(), margin: new Thickness(0, 6, 0, 0)));
        ((TextBlock)head.Children[^1]).TextWrapping = TextWrapping.Wrap;
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var searchBox = new TextBox { MinHeight = 38 };
        var placeholder = new TextBlock
        {
            Text = "Find a modifier (life, resistance, speed ...)", Foreground = (Brush)FindResource("OnSurfaceFaint"), FontSize = 12, Margin = new Thickness(14, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
        var search = new Grid { Margin = new Thickness(0, 0, 0, 10), Children = { searchBox, placeholder } };
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);

        // The foot: Any one / All of them, the limit, what it stops on, Cancel and Start.
        var any = new RadioButton { Content = "Any one of them", GroupName = "ChaosJoin", IsChecked = true, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        var all = new RadioButton { Content = "All of them", GroupName = "ChaosJoin", VerticalAlignment = VerticalAlignment.Center };
        var limitBox = new TextBox { Text = ChaosDefaultLimit.ToString(CultureInfo.InvariantCulture), Width = 70, MinHeight = 34, Margin = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        if (TryFindResource("NumberBox") is Style numberBox) limitBox.Style = numberBox;
        var joinRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { any, all } };
        // Round 148: who clicks the orbs. CLAUDE-CHOICE(hand-choice-default-app): "The app clicks the orbs" stays ticked at each opening (T176 B, his
        // 12-29 "Ideally, the app is doing the pressing on the chaos orbs") | IMPLIES: by hand is his tick each time; the dialog does not remember it.
        var appClicks = new RadioButton { Content = "The app clicks the orbs", GroupName = "ChaosWho", IsChecked = true, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        var byHand = new RadioButton { Content = "I click them - the app holds Shift and lets go of it on a hit", GroupName = "ChaosWho", VerticalAlignment = VerticalAlignment.Center };
        var whoRow = new WrapPanel { Orientation = Orientation.Horizontal, Children = { appClicks, byHand } };
        var limitRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0),
            Children = { Text("Stop after", 13, TextColour()), limitBox, Text("orbs", 13, TextColour()) },
        };
        foreach (var t in limitRow.Children.OfType<TextBlock>()) t.VerticalAlignment = VerticalAlignment.Center;
        var summary = Text("", 12, Muted(), margin: new Thickness(0, 10, 0, 0));
        summary.TextWrapping = TextWrapping.Wrap;
        var cancel = new Button { Content = "Cancel", MinHeight = 40, Padding = new Thickness(22, 0, 22, 0), IsCancel = true };
        var start = new Button { Content = "Start", Style = (Style)FindResource("PrimaryButton"), MinHeight = 40, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(10, 0, 0, 0), IsEnabled = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { cancel, start } };
        var foot = new StackPanel { Children = { whoRow, joinRow, limitRow, summary, buttons } };
        whoRow.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        var list = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list };
        root.Children.Add(new Border { Style = (Style)FindResource("Section"), Padding = new Thickness(12, 8, 12, 8), Child = scroll });

        var form = new ChaosForm { Root = root, Start = start, Cancel = cancel, All = all, ByHand = byHand, LimitBox = limitBox, Search = searchBox };
        void Changed()
        {
            var target = form.Target;
            var limit = form.Limit;
            start.IsEnabled = target.Wanted.Count > 0 && limit is not null;
            summary.Text = target.Wanted.Count == 0 ? "Tick at least one modifier."
                : limit is null ? "The number of orbs is a whole number from 1 to 9999."
                : byHand.IsChecked == true ? $"You click: Shift is let go on {target.Describe} - or after {limit} orb{(limit == 1 ? "" : "s")} changed the item."
                : $"Stops on: {target.Describe} - or after {limit} orb{(limit == 1 ? "" : "s")}.";
        }
        var headers = new List<(TextBlock Header, List<FrameworkElement> Rows)>();
        foreach (var (title, rows) in sides)
        {
            var header = new TextBlock { Text = title, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(2, list.Children.Count == 0 ? 4 : 14, 0, 6) };
            list.Children.Add(header);
            var shown = new List<FrameworkElement>();
            foreach (var r in rows)
            {
                var f = r.Family!;
                var words = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                words.Inlines.Add(new System.Windows.Documents.Run(f.Shown) { Foreground = TextColour() });
                var marks = r.Marks.Replace(f.Generation == "prefix" ? "prefix" : "suffix", "").Trim(' ', '·');
                if (marks.Length > 0) words.Inlines.Add(new System.Windows.Documents.Run($"   {marks}") { Foreground = Muted(), FontSize = 11 });
                var tick = new CheckBox { Content = words, IsEnabled = r.Blocked.Length == 0, VerticalAlignment = VerticalAlignment.Center, ToolTip = r.Blocked.Length > 0 ? $"Cannot be looked for: {r.Blocked}" : null };
                var tier = new ComboBox { Width = 190, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsEnabled = r.Blocked.Length == 0 };
                var best = f.Tiers.Where(t => t.Number > 0 && (itemLevel is not { } lvl || t.Level <= lvl)).Select(t => (int?)t.Number).Min() ?? f.Tiers.Where(t => t.Number > 0).Select(t => (int?)t.Number).Min() ?? 1;
                foreach (var t in f.Tiers.Where(t => t.Number > 0).OrderBy(t => t.Number))
                {
                    var above = itemLevel is { } needs && t.Level > needs;
                    var option = new ComboBoxItem
                    {
                        Content = $"T{t.Number} or better{(above ? $"  (item level {t.Level})" : "")}", Tag = t.Number,
                        ToolTip = $"{t.Text} - {(t.Name.Length > 0 ? t.Name + ", " : "")}item level {t.Level}",
                    };
                    if (above) option.Foreground = (Brush)FindResource("OnSurfaceFaint");
                    tier.Items.Add(option);
                    if (t.Number == best) tier.SelectedItem = option;
                }
                if (tier.SelectedItem is null && tier.Items.Count > 0) tier.SelectedIndex = 0;
                tick.Checked += (_, _) => Changed();
                tick.Unchecked += (_, _) => Changed();
                tier.SelectionChanged += (_, _) => Changed();
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
                DockPanel.SetDock(tier, Dock.Right);
                row.Children.Add(tier);
                row.Children.Add(tick);
                var bubble = new Border { Style = (Style)FindResource("Bubble"), Child = row, Tag = f.Shown, Margin = new Thickness(0, 0, 0, 4) };
                list.Children.Add(bubble);
                shown.Add(bubble);
                form.Rows.Add((f, tick, tier, bubble));
            }
            headers.Add((header, shown));
        }
        any.Checked += (_, _) => Changed();
        all.Checked += (_, _) => Changed();
        appClicks.Checked += (_, _) => Changed();
        byHand.Checked += (_, _) => Changed();
        limitBox.TextChanged += (_, _) => Changed();
        searchBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var query = searchBox.Text.Trim();
            foreach (var (header, rows) in headers)
            {
                var seen = false;
                foreach (var row in rows)
                {
                    var match = query.Length == 0 || ((string)row.Tag).Contains(query, StringComparison.OrdinalIgnoreCase);
                    row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                    seen |= match;
                }
                header.Visibility = seen ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        searchBox.KeyDown += (_, a) =>
        {
            if (a.Key == Key.Enter && start.IsEnabled) start.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        };
        Changed();
        return form;
    }

    // ---------- the run ----------

    /// <summary>
    /// Start: the hooks in, the panel up, the game asked to the front, the run on a thread of its own.
    /// CLAUDE-CHOICE(roller-game-to-front): Start asks Windows to bring Path of Exile 2 to the front (his press of Start lets the app do so) | IMPLIES: he
    /// does not have to click the game first; a click on the game to bring it forward is not needed and would not stop anything (the roller has not
    /// begun rolling then).
    /// </summary>
    void StartChaosRoll(CheckEntry entry, ChaosTarget target, int limit, bool byHand = false)
    {
        var game = GameWindow.Find();
        if (game == IntPtr.Zero || GameWindow.ClientRectPx(game) is null)
        {
            StatusText.Text = "Chaos roller: Path of Exile 2 is not running, or its window is minimized - open it with the item and your Chaos Orbs showing, then press Start again.";
            Log.Warn("Chaos roller: not started - Path of Exile 2's window was not found (or it is minimized).");
            return;
        }
        var hands = new ChaosRollerHands(game, byHand);
        try { hands.Start(); }
        catch (Win32Exception ex)
        {
            StatusText.Text = $"Chaos roller: not started - Windows refused the mouse and key watch it needs ({ex.Message}).";
            Log.Error("ChaosRoller", "the hooks were refused", ex);
            return;
        }
        var title = entry.Item.Name.Length > 0 && entry.Item.Name != entry.Item.BaseType ? $"{entry.Item.Name} ({entry.Item.BaseType})" : entry.Item.BaseType;
        var s = new ChaosSession(hands, new ChaosRollerPanel(), target, limit, game, title, byHand);
        _chaos = s;
        Log.Info($"Chaos roller started on {title}{(byHand ? " (by hand: he clicks, the app holds Shift)" : "")}: stops on {target.Describe}, at most {limit} orb{(limit == 1 ? "" : "s")}.");
        ChaosShow(s, new ChaosRollerPanel.State(target.Describe, 0, limit, "-", byHand ? ChaosHandAsk : "Hover your Chaos Orbs and press Space (Esc cancels)"));
        CastleNative.SetForegroundWindow(game);
        var baseType = entry.Item.BaseType;
        new Thread(() => ChaosRun(s, baseType)) { IsBackground = true, Name = "Chaos roller" }.Start();
    }

    /// <summary>The panel shows a state, over the game (any thread; it is marshalled to the window's).</summary>
    void ChaosShow(ChaosSession s, ChaosRollerPanel.State state) => Dispatcher.BeginInvoke(() =>
    {
        s.Panel.Show(state);
        if (GameWindow.ClientRectPx(s.Game) is { } px && GameWindow.ToDips(px, s.Panel) is { } game) s.Panel.PlaceOver(game);
        s.Panel.ShowFaded();
        s.Panel.UpdateLayout();
        if (GameWindow.ClientRectPx(s.Game) is { } px2 && GameWindow.ToDips(px2, s.Panel) is { } game2) s.Panel.PlaceOver(game2);
    });

    /// <summary>The run itself, on the roller's thread: the orb stack and the item pointed at, then the loop; then the end shown and the hooks out.</summary>
    void ChaosRun(ChaosSession s, string baseType)
    {
        ScreenGrab.PerMonitorThread(); // the pointer's places, the game and the hooks in one measure: real screen dots
        timeBeginPeriodChaos(1); // the waits of a few ms are that long, not Windows' 15
        var hands = s.Hands;
        var orbs = 0;
        var last = "-";
        string words;
        var hit = false;
        try
        {
            words = s.ByHand ? ChaosRollByHand(s, baseType, ref orbs, ref last, out hit) : ChaosPrepareAndRoll(s, baseType, ref orbs, ref last, out hit);
        }
        catch (Exception ex)
        {
            Log.Error("ChaosRoller", "the roller stopped on an error", ex);
            words = "Stopped on an error (see log.txt)";
        }
        finally { timeEndPeriodChaos(1); }
        try
        {
            Log.Info($"Chaos roller stopped: {words}; {orbs} orb{(orbs == 1 ? "" : "s")} used on {s.Item}.");
            ChaosShow(s, new ChaosRollerPanel.State(s.Target.Describe, orbs, s.Limit, last, words, Hit: hit, Ended: true));
            if (hit)
            {
                // CLAUDE-CHOICE(roller-hit-sound): Windows' Exclamation sound, the live search's find sound | IMPLIES: no setting for it; muted when Windows' sounds are.
                System.Media.SystemSounds.Exclamation.Play();
                if (s.ByHand) hands.WaitForHandHit(); // his left clicks on the game held back until his right click or a key
                else hands.WaitForDismiss();
            }
            else
            {
                hands.Dispose(); // the hooks out at once: nothing waits for his input while the last state shows
                Thread.Sleep(ChaosEndShown);
            }
        }
        finally
        {
            hands.Dispose();
            Dispatcher.BeginInvoke(() =>
            {
                s.Panel.HideFaded(() => s.Panel.Close());
                if (ReferenceEquals(_chaos, s)) _chaos = null;
            });
        }
    }

    /// <summary>
    /// The asking and the loop; the words the run ended with (hit: the target was met), the orbs used and the last roll's lines.
    /// CLAUDE-CHOICE(roller-reads-orb-stack): after his first Space the stack under the pointer is copied (one Ctrl+Alt+C over it, marked as the app's own):
    /// anything but Chaos Orbs (ChaosOrbStack.Names) stops it before any click, and its stack size is the most orbs the run uses | IMPLIES: one more copy
    /// at the start; a wrong currency under the pointer is never used; the run stops before a click with an empty cursor (which would pick the item up).
    /// </summary>
    string ChaosPrepareAndRoll(ChaosSession s, string baseType, ref int orbs, ref string last, out bool hit)
    {
        hit = false;
        var hands = s.Hands;
        var state = new ChaosRollerPanel.State(s.Target.Describe, 0, s.Limit, "-", "");
        string NotGiven(bool escape) => escape ? "Cancelled (Esc)" : hands.StopAsked ? $"Stopped ({hands.StopWhy ?? "by the app"})" : "No Space came within 2 minutes - cancelled";

        if (hands.WaitForSpace(out var esc) is not { } orb) return NotGiven(esc);
        hands.Orb = orb;
        ChaosShow(s, state with { Line = "Reading the stack under the mouse ..." });
        var orbText = hands.CopyAt(orb, out var problem);
        if (ChaosOrbStack.Read(orbText) is not { } stack)
            return problem is not null ? $"Stopped: {problem}"
                : orbText is null ? "No copy came from under the mouse - point at your Chaos Orbs and start again"
                : "That is not a stack of Chaos Orbs - nothing was clicked";
        Log.Info($"Chaos roller: the stack under the mouse is {stack.Name} x{stack.Stack}.");
        ChaosShow(s, state with { Line = $"{stack.Name} x{stack.Stack}. Now hover the item and press Space" });
        if (hands.WaitForSpace(out esc) is not { } item) return NotGiven(esc);
        hands.Item = item;
        ChaosShow(s, state with { Line = "Rolling - move the mouse or press a key to stop" });
        hands.BeginRolling();

        var loop = new ChaosRollLoop(s.Target, s.Limit, text => ChaosMatchOnWindow(s.Target, text));
        var lines = "-";
        loop.Rolled += step =>
        {
            lines = step.Match.Lines;
            // Only the wanted lines found (ChaosMatch.Lines), never the item's other text.
            Log.Info(step.Orbs == 0 ? $"Chaos roller: the item at the start - {step.Match.Lines}."
                : $"Chaos roller: roll {step.Orbs}: {(step.Match.Hit ? "HIT" : "no hit")} - {step.Match.Lines}.");
            ChaosShow(s, state with { Orbs = step.Orbs, Lines = step.Match.Lines, Line = step.Match.Hit ? "HIT" : "Rolling - move the mouse or press a key to stop" });
        };
        var end = loop.Run(hands, baseType, stack.Stack);
        orbs = end.Orbs;
        last = end.Last?.Lines ?? lines;
        hit = end.Why == ChaosStop.Hit;
        var words = end.Words;
        if (end.Why == ChaosStop.Stopped && hands.StopWhy is { } why)
            words = words.Replace("Stopped by you", why.StartsWith("you ", StringComparison.Ordinal) ? $"Stopped by you ({why})" : $"Stopped ({why})");
        // Round 143: Shift is held for the whole run, so the orb stays on the cursor between rolls; at the end Shift is let go (after his stop too - the one
        // input sent after it), then the orb put back - by the app when it ended the run itself, by him after his own stop. The stack used up took the last
        // orb off the cursor already.
        hands.EndRun();
        var shiftNote = $"copies pressed again {hands.CopyPressedAgain}, Shift let go for {hands.ShiftMisses} orb{(hands.ShiftMisses == 1 ? "" : "s")}";
        if (hands.EachOrbWhy is { } each) Log.Info($"Chaos roller: this run went over to picking each orb up from the stack ({each}; {shiftNote}).");
        else if (end.Orbs > 0) Log.Info($"Chaos roller: Shift was held for the whole run ({shiftNote}).");
        if (end.Why == ChaosStop.OutOfOrbs) hands.OrbsUsedUp();
        if (hands.OrbOnCursor)
        {
            string? backProblem = null;
            var putBack = end.Why != ChaosStop.Stopped && !hands.StopAsked && hands.PutOrbBack(out backProblem);
            Log.Info(putBack ? "Chaos roller: the orb put back with a right click on the item."
                : $"Chaos roller: the orb left on the cursor ({(end.Why == ChaosStop.Stopped || hands.StopAsked ? "his stop" : backProblem ?? "the right click was not sent")}).");
            words += putBack ? " - the Chaos Orb put back (right-clicked)"
                : " - a Chaos Orb is still on your cursor: right-click to put it back before you click the item";
        }
        return words;
    }

    /// <summary>The by-hand run's first line on the panel: his orb picked up first, without Shift (a Shift click on a stack is the game's "unstack").</summary>
    const string ChaosHandAsk = "Right-click your Chaos Orb to pick it up, then hover the item and press Space (Esc cancels)";

    /// <summary>The by-hand run's line while he clicks.</summary>
    const string ChaosHandRolling = "Click the item - the app holds Shift and reads each roll (clicks while it reads are held back). Any key stops";

    /// <summary>
    /// By hand (round 148): his Space over the item, then the loop (Core ChaosHandLoop) - the item read, Shift held, the item read after each of his clicks,
    /// Shift let go on a hit or at the limit. The words the run ended with (hit: the target was met), the orbs that changed the item and the last roll's
    /// lines. The app sends no click here: the orb on the cursor at the end is his to put back (a right click).
    /// </summary>
    string ChaosRollByHand(ChaosSession s, string baseType, ref int orbs, ref string last, out bool hit)
    {
        hit = false;
        var hands = s.Hands;
        var state = new ChaosRollerPanel.State(s.Target.Describe, 0, s.Limit, "-", "");
        if (hands.WaitForSpace(out var esc) is not { } item)
            return esc ? "Cancelled (Esc)" : hands.StopAsked ? $"Stopped ({hands.StopWhy ?? "by the app"})" : "No Space came within 2 minutes - cancelled";
        hands.Item = item;
        hands.BeginByHand();
        ChaosShow(s, state with { Line = "Reading the item under the mouse ..." });

        var loop = new ChaosHandLoop(s.Target, s.Limit, text => ChaosMatchOnWindow(s.Target, text));
        var lines = "-";
        var changed = 0;
        loop.Rolled += step =>
        {
            (lines, changed) = (step.Match.Lines, step.Orbs);
            // Only the wanted lines found (ChaosMatch.Lines), never the item's other text.
            Log.Info(step.Orbs == 0 ? $"Chaos roller (by hand): the item at the start - {step.Match.Lines}; Shift held from here."
                : $"Chaos roller (by hand): roll {step.Orbs}: {(step.Match.Hit ? "HIT - Shift let go" : "no hit")} - {step.Match.Lines}.");
            ChaosShow(s, state with { Orbs = step.Orbs, Lines = step.Match.Lines, Line = step.Match.Hit ? "HIT - Shift let go" : ChaosHandRolling });
        };
        loop.Skipped += why =>
        {
            Log.Info($"Chaos roller (by hand): a click not counted - {why}.");
            ChaosShow(s, state with { Orbs = changed, Lines = lines, Line = $"Not counted: {why}. {ChaosHandRolling}" });
        };
        var end = loop.Run(hands, baseType);
        orbs = end.Orbs;
        last = end.Last?.Lines ?? lines;
        hit = end.Why == ChaosStop.Hit;
        var words = end.Words;
        if (end.Why == ChaosStop.Stopped && hands.StopWhy is { } why)
            words = words.Replace("Stopped by you", why.StartsWith("you ", StringComparison.Ordinal) ? $"Stopped by you ({why})" : $"Stopped ({why})");
        if (end.Orbs > 0 || loop.SkippedClicks > 0)
            Log.Info($"Chaos roller (by hand): {end.Orbs} click{(end.Orbs == 1 ? "" : "s")} changed the item, {loop.SkippedClicks} not counted; copies pressed again {hands.CopyPressedAgain}.");
        if (hit) words += ". Your left clicks on the game are held back until you right-click (put the Chaos Orb back) or press a key";
        else if (end.Orbs > 0 || loop.SkippedClicks > 0) words += ". If a Chaos Orb is still on your cursor, right-click to put it back";
        return words;
    }

    /// <summary>
    /// The game's soul-core groups an augment in the item opens ("Kolr's Hunt Prefix", "Kolr's Hunt Suffix"): each "Can roll &lt;Word&gt; modifiers" line of
    /// the item (its rune's line) matched to its class's soul-core tag of that word - marksman, decay, berserking, destruction, soul, chronomancy, the six
    /// the game's files and the trade site's rune stats name alike. Empty when the item has none, or its base is not in the game's files.
    /// Dillon 12-30: "You're missing mods. I don't see +2 to projectile skills in here." - his Plague Caress (Sirenscale Gloves) holds Kolr's Hunt ("Can
    /// roll Marksman modifiers (rune)" in his copy), and +1 / +2 to Level of all Projectile Skills on gloves are Marksman suffixes only.
    /// </summary>
    static HashSet<string> ChaosAugmentGroups(PoE2PriceTool.Net.TradeItem item)
    {
        var groups = new HashSet<string>(StringComparer.Ordinal);
        if (GameFiles.GameMods.Current?.Base(item.BaseType) is not { } found) return groups;
        foreach (var m in item.Mods)
        {
            var hit = CanRollLine.Match(m.Text.Trim());
            if (!hit.Success) continue;
            foreach (var sc in found.Class.SoulCoreTags.Where(s => s.Tag.Equals(hit.Groups[1].Value, StringComparison.OrdinalIgnoreCase)))
            {
                groups.Add(sc.Name + " Prefix");
                groups.Add(sc.Name + " Suffix");
            }
        }
        return groups;
    }

    static readonly System.Text.RegularExpressions.Regex CanRollLine = new(@"^Can roll (\w+) modifiers(?: \(rune\))?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A copy judged on the window's thread (the engine's lookups are the window's), from the roller's thread.</summary>
    ChaosMatch ChaosMatchOnWindow(ChaosTarget target, string text)
    {
        try { return Dispatcher.Invoke(() => target.Match(text, _e)); }
        catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException or InvalidOperationException)
        {
            return ChaosMatch.NotRead("the app was closing");
        }
    }

    // ---------- Claude's check runs only (TestMode): the pictures ----------

    /// <summary>POE2PT_ROLLER_SHOT = "dialog=&lt;file.png&gt;;gloves=&lt;file.png&gt;;panel=&lt;file.png&gt;;hit=&lt;file.png&gt;" (any of the four): drawn once the app's data is in
    /// (the dialog lists the base's modifiers), at most 3 minutes after the start.</summary>
    void ChaosShotCheckWhenReady(string spec)
    {
        var since = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            // The gloves picture needs the game's own groups too (GameMods: the soul-core groups an augment opens), which load a few seconds later.
            var ready = _e.ModTiers is not null && _e.Names is not null && _e.Stats is not null
                        && (!spec.Contains("gloves=", StringComparison.Ordinal) || GameFiles.GameMods.Current is not null);
            if (!ready && DateTime.UtcNow - since < TimeSpan.FromMinutes(3)) return;
            timer.Stop();
            try { ChaosShotCheck(spec); }
            catch (Exception ex) { Log.Error("ChaosRoller", "a check picture was not drawn", ex); }
        };
        timer.Start();
    }

    /// <summary>The pictures: the dialog for a made-up rare Sapphire Ring (item level 82) with life and fire resistance ticked; the panel rolling; the red
    /// STOP panel - made-up states, no window over the game, no input sent.</summary>
    void ChaosShotCheck(string spec)
    {
        foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.IndexOf('=');
            if (at <= 0)
            {
                Log.Warn($"Chaos roller check: \"{part}\" is not kind=file (dialog, panel or hit).");
                continue;
            }
            var (kind, file) = (part[..at].Trim().ToLowerInvariant(), part[(at + 1)..].Trim());
            const string target = "+# to maximum Life T2+, +#% to Fire Resistance T3+ - any one";
            switch (kind)
            {
                case "dialog":
                {
                    if (ChaosDialog("Gale Coil", "Sapphire Ring", 82, _e.Names?.ItemClass("Sapphire Ring"), out var why) is not { } form)
                    {
                        Log.Warn($"Chaos roller check: the dialog was not drawn - {why}");
                        continue;
                    }
                    foreach (var r in form.Rows.Where(r => r.Family.Lines.Count == 1 && r.Family.Lines[0].Searchable
                                 && r.Family.Lines[0].StatKey is "stat_3299347043" or "stat_3372524247"))
                        r.Tick.IsChecked = true;
                    var frame = new Border { Background = (Brush)FindResource("Bg"), Child = form.Root };
                    if (TryFindResource("AppFont") is FontFamily font) System.Windows.Documents.TextElement.SetFontFamily(frame, font);
                    ChaosRollerPanel.SavePicture(frame, file, new Size(760, 860));
                    break;
                }
                case "gloves":
                {
                    // Round 142: made-up rare Sirenscale Gloves (item level 81) with "Can roll Marksman modifiers" (Kolr's Hunt), the search at "level";
                    // the log line names the rows each way (with the rune line and without it).
                    var made = new PoE2PriceTool.Net.TradeItem { Name = "Made Grip", BaseType = "Sirenscale Gloves", Rarity = "Rare", ItemLevel = 81,
                        Mods = [new PoE2PriceTool.Net.ItemMod { Kind = "rune", Text = "Can roll Marksman modifiers" }] };
                    var cls = _e.Names?.ItemClass("Sirenscale Gloves");
                    var opened = ChaosAugmentGroups(made);
                    if (ChaosDialog(made.Name, made.BaseType, 81, cls, out var why, opened) is not { } form
                        || ChaosDialog(made.Name, made.BaseType, 81, cls, out _) is not { } plain)
                    {
                        Log.Warn($"Chaos roller check: the gloves dialog was not drawn - {why}");
                        continue;
                    }
                    static string LevelRows(ChaosForm f) => string.Join("; ", f.Rows.Where(r => r.Family.Shown.Contains("Level of all", StringComparison.Ordinal))
                        .Select(r => $"{r.Family.Shown} [{r.Family.Group}, T1..T{r.Family.Tiers.Count}]"));
                    Log.Info($"Chaos roller check: gloves opened groups {string.Join(", ", opened)}; with the rune line {form.Rows.Count} rows, level rows: {LevelRows(form)}" +
                             $" | without it {plain.Rows.Count} rows, level rows: {LevelRows(plain)}.");
                    form.Search.Text = "level";
                    var frame = new Border { Background = (Brush)FindResource("Bg"), Child = form.Root };
                    if (TryFindResource("AppFont") is FontFamily font) System.Windows.Documents.TextElement.SetFontFamily(frame, font);
                    ChaosRollerPanel.SavePicture(frame, file, new Size(760, 860));
                    break;
                }
                case "panel":
                    ChaosRollerPanel.RenderCheck(file, new ChaosRollerPanel.State(target, 17, 50, "no match (+64 to maximum Life (T4), not T2)",
                        "Rolling - move the mouse or press a key to stop"));
                    break;
                case "hit":
                    ChaosRollerPanel.RenderCheck(file, new ChaosRollerPanel.State(target, 23, 50, "+118 to maximum Life (T2)", "HIT: +118 to maximum Life (T2)",
                        Hit: true, Ended: true));
                    break;
                // Round 148, by hand: the dialog with "I click them" ticked, the panel while he clicks, and its red STOP panel.
                case "handdialog":
                {
                    if (ChaosDialog("Gale Coil", "Sapphire Ring", 82, _e.Names?.ItemClass("Sapphire Ring"), out var why) is not { } form)
                    {
                        Log.Warn($"Chaos roller check: the dialog was not drawn - {why}");
                        continue;
                    }
                    foreach (var r in form.Rows.Where(r => r.Family.Lines.Count == 1 && r.Family.Lines[0].Searchable
                                 && r.Family.Lines[0].StatKey is "stat_3299347043" or "stat_3372524247"))
                        r.Tick.IsChecked = true;
                    form.ByHand.IsChecked = true;
                    var frame = new Border { Background = (Brush)FindResource("Bg"), Child = form.Root };
                    if (TryFindResource("AppFont") is FontFamily font) System.Windows.Documents.TextElement.SetFontFamily(frame, font);
                    ChaosRollerPanel.SavePicture(frame, file, new Size(760, 860));
                    break;
                }
                case "handpanel":
                    ChaosRollerPanel.RenderCheck(file, new ChaosRollerPanel.State(target, 9, 50, "no match (+64 to maximum Life (T4), not T2)", ChaosHandRolling));
                    break;
                case "handhit":
                    ChaosRollerPanel.RenderCheck(file, new ChaosRollerPanel.State(target, 12, 50, "+118 to maximum Life (T2)",
                        "HIT: +118 to maximum Life (T2) - Shift let go. Your left clicks on the game are held back until you right-click (put the Chaos Orb back) or press a key",
                        Hit: true, Ended: true));
                    break;
                default:
                    Log.Warn($"Chaos roller check: \"{kind}\" is not dialog, gloves, panel, hit, handdialog, handpanel or handhit.");
                    continue;
            }
            Log.Info($"Chaos roller check: the {kind} drawn into {System.IO.Path.GetFileName(file)}.");
        }
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] static extern uint timeBeginPeriodChaos(uint ms);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] static extern uint timeEndPeriodChaos(uint ms);
}
