using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 56, the price check's "Exact" button and the totals' slider. Dillon 12-16 05:41 UTC, with a unique's price check (its lines asked at "17.1+%",
/// "175.5+", "82.8+%" of 19, 195 and 92): "We need a function for exact or higher on this. There's specific mods that the exact number that I put in there
/// is where all the value is. So if you're doing a range, it's going to be wrong. So maybe on the right, we can put like a little exact button by the
/// pencil. And then also I'd love for pseudo mods to also get the slider like we give in other things."
/// What the search does with them: PriceOptions.Exact and PriceOptions.TotalValues (ItemPricer.cs).
/// Round 154: the Exact button is in each line's small menu, with the OR groups (below). Dillon 01-02 (round 154): "I'd love to build in a way to do ORs.
/// Like my thought maybe is like to have a little OR button. I don't know if it makes sense to like add like a pop-up menu for like we can maybe bundle it
/// with exact. So like exact and OR are like under a separate menu that we can save some space. And then my thought is that like it does nested. So then it
/// basically like maybe the line becomes OR, and then it puts the current one as like a sort of indented one to it. Maybe we change the color on it as well.
/// And then you can keep adding more ORs for it."
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// The "Exact" button of one line or total, beside its pencil: on, the search asks its whole number or higher, else 90% of it as before.
    /// CLAUDE-CHOICE(exact-waits-for-search): a press marks the item changed and searches nothing by itself, as a number changed with the pencil does |
    /// IMPLIES: he can press several and send one search with "Search again".
    /// CLAUDE-CHOICE(exact-ticks-line): pressing it on a line that is not ticked ticks the line too (a resistance line then searched on its own, beside its
    /// total) | IMPLIES: an unticked line's button never shows on, as nothing of it is searched; ticked back, it is exact again if it was.
    /// CLAUDE-CHOICE(exact-per-check): kept with this check while the app runs; a fresh copy starts with none (but a total's, kept with the total's own
    /// tick, hand-total-kept-by-item) | IMPLIES: copying another item never starts with an exact line.
    /// `changed`: what the page does after the press (true: the press ticked the line).
    /// </summary>
    Button ExactButton(CheckEntry entry, string key, double value, CheckBox box, Action<bool> changed)
    {
        var button = new Button
        {
            Content = "Exact", FontSize = 11, Height = 22, MinHeight = 0, MinWidth = 0, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(4, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = !entry.Busy && box.IsEnabled, Tag = "exact",
        };
        var number = value.ToString("0.##", CultureInfo.InvariantCulture);
        void Draw()
        {
            var on = box.IsChecked == true && entry.Exact.Contains(key);
            // The rarity switch's two looks: the one in use white, the other quiet with a thin rim.
            button.Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button));
            button.Background = on ? CheckBrush("Primary") : Brushes.Transparent;
            button.BorderBrush = on ? CheckBrush("Primary") : CheckBrush("Outline");
            button.Foreground = on ? CheckBrush("OnPrimary") : Muted();
            button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            button.ToolTip = on
                ? $"On: the search asks for {number} or {(value < 0 ? "further below" : "higher")}. Press to go back to about {_e.Settings.Pricing.SimilarPercent}% of it."
                : $"Ask for {number} or {(value < 0 ? "further below" : "higher")}, in place of about {_e.Settings.Pricing.SimilarPercent}% of it. \"Search again\" then uses it.";
        }
        Draw();
        box.Checked += (_, _) => Draw();
        box.Unchecked += (_, _) => Draw();
        button.Click += (_, _) =>
        {
            if (entry.Busy || !box.IsEnabled) return;
            var ticked = box.IsChecked == true;
            if (ticked && entry.Exact.Contains(key)) entry.Exact.Remove(key);
            else entry.Exact.Add(key);
            if (!ticked) box.IsChecked = true;
            Draw();
            Log.Info($"Price check, exact {(entry.Exact.Contains(key) ? "on" : "off")}: {entry.Title}: {key} at {number}");
            changed(!ticked);
        };
        return button;
    }

    // ---- Round 154: each line's menu (Exact and OR) and its OR groups ----

    /// <summary>Check runs only (ExactLinesCheck): each menu's Exact press, so POE2PT_EXACT_CLICK presses the n-th one without opening a pop-up.</summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, Action> _menuExact = new();

    /// <summary>
    /// The line's small menu in place of its "Exact" chip (Dillon 01-02 (round 154): "So like exact and OR are like under a separate menu that we can save
    /// some space."): pressed, a small pop-up (LineMenuContent) holds Exact and the OR choices. key: the line's tick key (a total's "pseudo_total_life");
    /// value: the number Exact asks; box: the row's tick box (a line in an OR group has none: a box of its own that is always ticked); group: the OR group
    /// the line is in, or null; orWhy: why the line cannot go in an OR group, or null.
    /// CLAUDE-CHOICE(or-menu-glyph): the icon font's chevron down (U+E70D) on a quiet button the height of the chip it replaces | IMPLIES: the row's end
    /// reads "tier chip, menu, ✎, ✕"; the price's "⋯" (MoreButton) keeps its own glyph, so the two are told apart.
    /// </summary>
    Button LineMenuButton(CheckEntry entry, string key, double? value, CheckBox box, Action<bool> exactChanged, OrLines? group, string? orWhy)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = "\uE70D", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center },
            Height = 22, Width = 26, MinHeight = 0, MinWidth = 0, Padding = new Thickness(0), Margin = new Thickness(4, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = !entry.Busy, Tag = "line-menu",
            ToolTip = group is null ? "Exact, and OR: search it as one of an OR group - any one of the group's lines."
                : "Exact, and taking it out of its OR group.",
        };
        if (value is { } number)
            _menuExact.AddOrUpdate(button, () => ExactButton(entry, key, number, box, exactChanged)
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        button.Click += (_, _) =>
        {
            if (entry.Busy) return;
            var content = LineMenuContent(entry, key, value, box, exactChanged, group, orWhy);
            var popup = new Popup
            {
                PlacementTarget = button, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true, Child = content,
            };
            content.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => popup.IsOpen = false));
            Theme.Motion.SetPopupFade(popup, true); // fades in and out on the shared timings, as MoreButton's (popup-fade-shared)
            popup.IsOpen = true;
        };
        return button;
    }

    /// <summary>
    /// The menu's pop-up, in the app's raised surface as MoreButton's: "Exact" (the chip's own button and words, ExactButton), then "Make an OR group" on a
    /// line in none or "Take out of the OR group" on a line in one, then "Add to the OR group with ..." for each other group of the item.
    /// </summary>
    Border LineMenuContent(CheckEntry entry, string key, double? value, CheckBox box, Action<bool> exactChanged, OrLines? group, string? orWhy)
    {
        var list = new StackPanel { Margin = new Thickness(8), MinWidth = 250 };
        Button Item(string words, string tip, bool on, Action click)
        {
            var b = new Button
            {
                Content = words, ToolTip = tip, IsEnabled = on && !entry.Busy, Height = 30, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6),
            };
            ToolTipService.SetShowOnDisabled(b, true);
            b.Click += (_, _) => click();
            return b;
        }
        if (value is { } number)
        {
            var exact = ExactButton(entry, key, number, box, exactChanged);
            exact.Height = 30;
            exact.FontSize = 12.5;
            exact.Padding = new Thickness(12, 0, 12, 0);
            exact.Margin = new Thickness(0, 0, 0, 6);
            exact.HorizontalAlignment = HorizontalAlignment.Stretch;
            exact.HorizontalContentAlignment = HorizontalAlignment.Left;
            list.Children.Add(exact);
        }
        else list.Children.Add(Item("Exact", "This line has no number to ask exactly.", false, () => { }));
        // CLAUDE-CHOICE(or-menu-words): "Make an OR group" / "Take out of the OR group" / "Add to the OR group with <the group's first line>", as the
        // lead's design names them | IMPLIES: a line in a group can move to another group with "Add to ..." (it leaves its own).
        if (group is null)
            list.Children.Add(Item("Make an OR group", orWhy ?? "This line becomes an OR group, the line in it: \"Search again\" asks for any one of the group's lines (a count"
                                                         + " group, at least 1), each at its own floor. Add more lines to it with \"+ Or another line\" or from their menus.",
                orWhy is null, () => MakeOrGroup(entry, key)));
        else
            list.Children.Add(Item("Take out of the OR group", "The line goes back to being a plain line, ticked as the group was; a group with no line left is gone.",
                true, () => TakeOutOfOrGroup(entry, key)));
        foreach (var other in entry.OrGroups.Where(g => !ReferenceEquals(g, group)))
            list.Children.Add(Item($"Add to the OR group with {OrShort(entry, other)}",
                orWhy ?? (group is null ? "The line joins that OR group: searched as any one of its lines, not on its own." : "The line leaves its OR group and joins that one."),
                orWhy is null, () => JoinOrGroup(entry, other, key)));
        ((FrameworkElement)list.Children[^1]).Margin = new Thickness(0);
        return new Border
        {
            Background = CheckBrush("SurfaceRaised"), BorderBrush = CheckBrush("OutlineStrong"), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusLg"), Child = list,
        };
    }

    /// <summary>
    /// The small mark of a line whose Exact is on, beside its tier chip, so the state is not hidden in the menu.
    /// CLAUDE-CHOICE(exact-mark): the word "Exact" in the muted small text, no button look, shown while the line is ticked (or in an OR group) and Exact
    /// is on | IMPLIES: the row is a word wider while it is on; the menu's "Exact" shows it on too.
    /// </summary>
    TextBlock ExactMark(CheckEntry entry, string key, CheckBox box)
    {
        var mark = new TextBlock
        {
            Text = "Exact", FontSize = 11, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
            ToolTip = "Exact is on: the search asks this number or higher (the menu beside it turns it off).",
        };
        void Show() => mark.Visibility = box.IsChecked == true && entry.Exact.Contains(key) ? Visibility.Visible : Visibility.Collapsed;
        box.Checked += (_, _) => Show();
        box.Unchecked += (_, _) => Show();
        Show();
        return mark;
    }

    /// <summary>How far an OR group's lines are indented under its head.
    /// CLAUDE-CHOICE(or-indent): 22 px, about one tick box and its gap | IMPLIES: a group's lines start about where a plain line's words do.</summary>
    const double OrIndent = 22;

    /// <summary>Check runs only (POE2PT_OR_STEPS "menu="): a line's menu laid open in the page under its row, as the pop-up shows it.</summary>
    static void LayMenuOpen(Border holder, Border content)
    {
        var row = holder.Child;
        holder.Child = null;
        content.Margin = new Thickness(0, 6, 0, 4);
        content.HorizontalAlignment = HorizontalAlignment.Right;
        holder.Child = new StackPanel { Children = { row, content } };
    }

    /// <summary>The OR group a line is in, by its tick key, or null.</summary>
    static OrLines? OrGroupOf(CheckEntry entry, string key) => entry.OrGroups.FirstOrDefault(g => g.Keys.Contains(key));

    /// <summary>Why a line cannot go in an OR group (the menu's OR choices are off, with these words), or null.</summary>
    static string? OrWhy(ItemMod mod) =>
        mod.StatId is null ? "This line is not on the trade site's stat list, so it cannot be searched in an OR group."
        : ItemPricer.IsFlatAny(mod) ? "Your \"any one flat damage\" line is an OR of its own already (any one of its elements), so it cannot go in another."
        : null;

    /// <summary>The words a total's menu gives for its OR choices (they are off).
    /// CLAUDE-CHOICE(or-no-totals): a pseudo total's row has the menu too, its OR choices off | IMPLIES: a total is never in an OR group; its lines can be.</summary>
    const string OrWhyTotal = "A pseudo total cannot go in an OR group: tick it to search it, or put the lines it adds up in a group.";

    /// <summary>A group's name in the menu: its first line's words, cut short.</summary>
    static string OrShort(CheckEntry entry, OrLines group)
    {
        var text = group.Keys.Count == 0 ? "" : entry.Item.Mods.FirstOrDefault(m => m.StatId != null && NotableMatcher.TickKey(m) == group.Keys[0])?.Text ?? group.Keys[0];
        return text.Length > 44 ? text[..42].TrimEnd() + "..." : text;
    }

    /// <summary>A line taken out of a group, or a group broken up: the line back as a plain line, ticked as its group was.
    /// CLAUDE-CHOICE(or-out-keeps-tick): a line out of a ticked group is ticked, out of an unticked group unticked | IMPLIES: breaking a group up never
    /// drops a line he was searching.</summary>
    static void PlainAgain(CheckEntry entry, string key, bool ticked)
    {
        if (ticked) { entry.Added.Add(key); entry.Removed.Remove(key); }
        else { entry.Removed.Add(key); entry.Added.Remove(key); }
    }

    /// <summary>"Make an OR group": the line's place becomes a group with the line in it, ticked.
    /// CLAUDE-CHOICE(or-starts-ticked): a new group's box starts ticked | IMPLIES: "Search again" searches it at once; he unticks it to leave it out.</summary>
    void MakeOrGroup(CheckEntry entry, string key)
    {
        if (entry.Busy) return;
        CommitTicks(entry);
        foreach (var g in entry.OrGroups) g.Keys.Remove(key);
        entry.OrGroups.RemoveAll(g => g.Keys.Count == 0);
        entry.OrGroups.Add(new OrLines { Keys = { key } });
        Log.Info($"Price check, OR group made: {entry.Title}: {OrShort(entry, entry.OrGroups[^1])}");
        MarkChanged(entry);
    }

    /// <summary>"Add to the OR group with ...": the line joins that group, leaving any other it was in (a group left with no line is gone).</summary>
    void JoinOrGroup(CheckEntry entry, OrLines group, string key, bool redraw = true)
    {
        if (entry.Busy || !entry.OrGroups.Contains(group)) return;
        if (redraw) CommitTicks(entry);
        foreach (var g in entry.OrGroups.Where(g => !ReferenceEquals(g, group))) g.Keys.Remove(key);
        entry.OrGroups.RemoveAll(g => g.Keys.Count == 0);
        if (!group.Keys.Contains(key)) group.Keys.Add(key);
        Log.Info($"Price check, line added to the OR group with {OrShort(entry, group)}: {entry.Title}: {key} ({group.Keys.Count} lines)");
        if (redraw) MarkChanged(entry);
    }

    /// <summary>"Take out of the OR group": the line back where it was, plain (PlainAgain); the last line taken out ends the group.</summary>
    void TakeOutOfOrGroup(CheckEntry entry, string key)
    {
        if (entry.Busy || OrGroupOf(entry, key) is not { } group) return;
        CommitTicks(entry);
        group.Keys.Remove(key);
        if (group.Keys.Count == 0) entry.OrGroups.Remove(group);
        PlainAgain(entry, key, group.Ticked);
        Log.Info($"Price check, line taken out of its OR group: {entry.Title}: {key}");
        MarkChanged(entry);
    }

    /// <summary>The group's ✕: broken up, its lines plain again where they were (PlainAgain).</summary>
    void BreakOrGroup(CheckEntry entry, OrLines group)
    {
        if (entry.Busy || !entry.OrGroups.Remove(group)) return;
        CommitTicks(entry);
        foreach (var key in group.Keys) PlainAgain(entry, key, group.Ticked);
        Log.Info($"Price check, OR group broken up: {entry.Title}: {group.Keys.Count} lines plain again");
        MarkChanged(entry);
    }

    /// <summary>The group's own box: ticked, "Search again" asks any one of its lines; unticked, the group sends nothing.</summary>
    void SetOrTicked(CheckEntry entry, OrLines group, bool on)
    {
        if (entry.Busy || group.Ticked == on) return;
        CommitTicks(entry);
        group.Ticked = on;
        Log.Info($"Price check, OR group {(on ? "ticked" : "unticked")}: {entry.Title}: {OrShort(entry, group)}");
        MarkChanged(entry);
    }

    /// <summary>A group's lines no longer on the item (✕, a line changed to another stat) leave it; a group with none left is gone. Before each draw.</summary>
    static void PruneOrGroups(CheckEntry entry)
    {
        if (entry.OrGroups.Count == 0) return;
        var on = entry.Item.Mods.Where(m => m.StatId != null).Select(NotableMatcher.TickKey).ToHashSet(StringComparer.Ordinal);
        foreach (var g in entry.OrGroups) g.Keys.RemoveAll(k => !on.Contains(k));
        entry.OrGroups.RemoveAll(g => g.Keys.Count == 0);
    }

    /// <summary>
    /// "+ Or another line" at the group's foot: the price check's affix picker (as "+ Add prefixes" opens it, its switch on Prefixes, Suffixes shown by the
    /// switch), each pick put on the item as a line "added by you" in this group (AddToOrGroup).
    /// CLAUDE-CHOICE(or-picker-opens-prefixes): it opens on the Prefixes side, the switch takes him to Suffixes (or augments, corruptions, pseudo lines) |
    /// IMPLIES: the picker's title reads "Add prefixes" until he switches.
    /// </summary>
    void OpenOrPicker(CheckEntry entry, OrLines group)
    {
        var item = entry.Item;
        var target = CheckTarget(entry);
        target.Add = w => AddToOrGroup(entry, group, w);
        var side = CheckSideWhy(entry, "prefix") is null ? "prefix" : "suffix";
        ShowAffixPicker(AffixPickMode.Values, item.BaseType, [item.BaseType], side, JudgedItemLevel(entry), _ => false, _ => false, null, out var why, target);
        if (why != null) Log.Warn($"Price check, OR group's picker not opened: {why}");
    }

    /// <summary>
    /// A pick of "+ Or another line": a modifier's tier put on the item as his added lines are (PickedMods, AddPickedLines), its lines in the group; a
    /// modifier the item has already ("✓ on the item") joins the group as it is; an augment, a corruption or a pseudo line as the item's own picker adds it
    /// (AddToCheck), then in the group.
    /// CLAUDE-CHOICE(or-pick-any-slot): a prefix or a suffix goes in the group whether or not its side's slots are full (the group's lines are choices, not
    /// all on one item) | IMPLIES: the heading counts them as his added lines ("PREFIXES 4 OF 3"), and the page's over-slots note says so.
    /// CLAUDE-CHOICE(or-pick-joins-had): a pick of a modifier the item has joins that line to the group, its number as it is | IMPLIES: a pick never
    /// replaces the item's own line from this picker.
    /// </summary>
    PickDone AddToOrGroup(CheckEntry entry, OrLines group, PickWhat w)
    {
        if (!entry.OrGroups.Contains(group)) return new(false, "That OR group is gone (broken up or emptied): close the picker and make the group again.");
        if (w.Replacing is { StatId: not null } had && entry.Item.Mods.Contains(had))
        {
            JoinOrGroup(entry, group, NotableMatcher.TickKey(had));
            return new(true, $"In the OR group: {had.Text} (on the item already)", entry.Item.Mods.IndexOf(had));
        }
        if (w.Pseudo is not null) return new(false, OrWhyTotal);
        if (w.Family is not { } family || w.Tier is not { } tier || IsSlotless(family.Generation))
        {
            var before = entry.Item.Mods.ToHashSet();
            var done = AddToCheck(entry, w);
            var added = entry.Item.Mods.Where(m => !before.Contains(m) && m.StatId != null).ToList();
            if (!done.Added || added.Count == 0) return done;
            foreach (var m in added) JoinOrGroup(entry, group, NotableMatcher.TickKey(m), redraw: false);
            MarkChanged(entry);
            return done with { Words = done.Words + " - in the OR group" };
        }
        var mods = PickedMods(family, tier);
        foreach (var m in mods.Where(m => m.StatId != null)) JoinOrGroup(entry, group, NotableMatcher.TickKey(m), redraw: false);
        AddPickedLines(entry, mods, (tier.Number > 0 ? $"added by you: T{tier.Number}" : "added by you") + ", in an OR group");
        return new(true, $"Added to the OR group: {string.Join(" / ", mods.Select(m => m.Text))} - click it on the left to move it on a slider", entry.Item.Mods.IndexOf(mods[0]));
    }

    /// <summary>Check runs only: the POE2PT_OR_STEPS hook is spent; the line whose menu is laid open in the page (the picture of the menu), or null.</summary>
    bool _orStepsDone;
    string? _orMenuLaid;

    /// <summary>
    /// CLAUDE-CHOICE(or-check-hook): Claude's check runs only (TestMode) - POE2PT_OR_STEPS="make=&lt;tick key&gt;;add=&lt;group n&gt;:&lt;tick key&gt;;menu=&lt;tick key&gt;"
    /// (also "untick=&lt;group n&gt;", "out=&lt;tick key&gt;", "break=&lt;group n&gt;", "pick=&lt;group n&gt;" - its "+ Or another line", the picker driven by
    /// POE2PT_PICKER_ROW / _TIER / _ADD and closed after POE2PT_PICKER_CLOSE seconds; "view" - the first group scrolled into view; groups counted from 1)
    /// does each step once, in order, the first time a
    /// check that is not busy is drawn, as the menu's choices do; "menu" lays that line's menu open in the page under its row (a check run cannot show a
    /// pop-up), for the picture. Each step and then what the next search asks are logged | IMPLIES: the player's app never has TestMode, so it never runs;
    /// nothing is searched (a check run does not press "Search again").
    /// </summary>
    void OrStepsHook(CheckEntry entry)
    {
        if (!TestMode || _orStepsDone || entry.Busy || Environment.GetEnvironmentVariable("POE2PT_OR_STEPS") is not { Length: > 0 } steps) return;
        _orStepsDone = true;
        Dispatcher.BeginInvoke(() =>
        {
            OrLines? Group(string n) => int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) && k >= 1 && k <= entry.OrGroups.Count ? entry.OrGroups[k - 1] : null;
            foreach (var step in steps.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var at = step.IndexOf('=');
                var (name, arg) = at > 0 ? (step[..at], step[(at + 1)..]) : (step, "");
                var onItem = entry.Item.Mods.Any(m => m.StatId != null && NotableMatcher.TickKey(m) == arg.Split(':')[^1]);
                switch (name)
                {
                    case "make" when onItem: MakeOrGroup(entry, arg); break;
                    case "add" when arg.Split(':') is [var n, var key] && Group(n) is { } g && onItem: JoinOrGroup(entry, g, key); break;
                    case "untick" when Group(arg) is { } g: SetOrTicked(entry, g, false); break;
                    case "out" when onItem: TakeOutOfOrGroup(entry, arg); break;
                    case "break" when Group(arg) is { } g: BreakOrGroup(entry, g); break;
                    // "pick=<group n>": that group's "+ Or another line" pressed - the picker opens, POE2PT_PICKER_ROW / _TIER / _ADD pick in it as they do
                    // in any picker, and it closes itself after POE2PT_PICKER_CLOSE seconds (10 when not set), so the steps after it go on.
                    case "pick" when Group(arg) is { } g:
                        var closeIn = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PICKER_CLOSE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cs) && cs > 0 ? cs : 10;
                        var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(closeIn) };
                        closer.Tick += (_, _) =>
                        {
                            closer.Stop();
                            foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => !ReferenceEquals(w, this)).ToList()) w.Close();
                        };
                        closer.Start();
                        OpenOrPicker(entry, g);
                        break;
                    // "view": once the steps are done and the page drawn again, the first OR group scrolled into view (for the picture).
                    case "view":
                        Dispatcher.BeginInvoke(() =>
                        {
                            Border? Find(DependencyObject at)
                            {
                                for (var c = 0; c < VisualTreeHelper.GetChildrenCount(at); c++)
                                {
                                    var child = VisualTreeHelper.GetChild(at, c);
                                    if (child is Border b && Theme.Motion.GetRowKey(b) is { } rk && rk.StartsWith("or|", StringComparison.Ordinal)) return b;
                                    if (Find(child) is { } found) return found;
                                }
                                return null;
                            }
                            var first = Find(CheckDetail);
                            first?.BringIntoView();
                            Log.Info($"Check run: OR step \"view\": {(first is null ? "no OR group on the page" : "the first OR group brought into view")}");
                        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                        break;
                    case "menu" when onItem:
                        _orMenuLaid = arg;
                        if (ReferenceEquals(CheckList.SelectedItem, entry)) ShowCheck(entry);
                        break;
                    default: Log.Info($"Check run: OR step \"{step}\" not done (no such line or group on {entry.Title})"); continue;
                }
                Log.Info($"Check run: OR step \"{step}\" done; the groups: {(entry.OrGroups.Count == 0 ? "none" : string.Join("; ", entry.OrGroups.Select((g, i) => $"{i + 1} {(g.Ticked ? "ticked" : "unticked")} [{string.Join(", ", g.Keys)}]")))}");
            }
            var next = _e.Pricer.PlannedQuery(entry.Item, OptionsOf(entry) with { Normalized = true });
            Log.Info($"Check run: after the OR steps the next search asks: {next.What} | its stat groups: {next.Query?["query"]?["stats"]?.ToJsonString() ?? "none"}");
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>The number "Exact" asks for a line: every line of the item with its tick key added up, as the search adds them.</summary>
    static double ExactNumber(TradeItem item, ItemMod mod)
    {
        var key = NotableMatcher.TickKey(mod);
        var same = item.Mods.Where(m => m.StatId != null && m.Value is not null && m.Kind is "explicit" or "fractured" or "desecrated" or "crafted" && NotableMatcher.TickKey(m) == key).ToList();
        return same.Contains(mod) ? same.Sum(m => m.Value!.Value) : mod.Value ?? 0;
    }

    /// <summary>A total of the page as a pseudo line of its number, for its slider (LineLadders' pseudo-slider-range) and its click.</summary>
    static ItemMod TotalLine(ItemPricer.TotalOffer offer) => new()
    {
        Kind = "pseudo", StatId = offer.Id, Text = offer.Text.Replace("#", offer.Value.ToString("0.##", CultureInfo.InvariantCulture)),
    };

    /// <summary>The value editor under a total's row: the same box and slider, Set and Cancel a line gets.</summary>
    void OpenTotalEditor(CheckEntry entry, ItemPricer.TotalOffer offer, FrameworkElement row)
    {
        var line = TotalLine(offer);
        OpenValueEditor(row, width => NumberEditor(line.Text, LineLadders(line, [entry.Item.BaseType], null), width), text =>
        {
            if (NumberOf(text) is not { } value || value <= 0) return "The number must be above 0.";
            SetTotalValue(entry, offer, value);
            return null;
        });
    }

    /// <summary>
    /// His own number for a total, kept with its tick.
    /// CLAUDE-CHOICE(total-set-ticks): setting it ticks the total, so "Search again" asks it in place of its lines; set back to his lines' own sum, it is the
    /// item's own total again | IMPLIES: he never has to tick it as well; the item's lines keep their numbers.
    /// </summary>
    void SetTotalValue(CheckEntry entry, ItemPricer.TotalOffer offer, double value)
    {
        if (entry.Busy) return;
        if (_shownTicks is { } shown && shown.Entry == entry) shown.Commit(); // the ticks as they stand, as "Search again" takes them
        if (Math.Abs(value - offer.Sum) < 0.05) entry.TotalValues.Remove(offer.Id);
        else entry.TotalValues[offer.Id] = value;
        entry.Totals.Add(offer.Id);
        entry.TotalsOff.Remove(offer.Id);
        RememberTotals(entry);
        Log.Info($"Price check, pseudo total set: {entry.Title}: {offer.Text.Replace("#", value.ToString("0.##", CultureInfo.InvariantCulture))} (its lines add up to {offer.Sum.ToString("0.##", CultureInfo.InvariantCulture)})");
        MarkChanged(entry);
    }

    /// <summary>Check runs only (TestMode): POE2PT_EXACT_CLICK=&lt;n&gt;[,&lt;m&gt;...] presses the n-th Exact button on the selected check's page, then each
    /// further one (the page is drawn again after each), and logs what the next search will ask.</summary>
    async void ExactLinesCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_EXACT_CLICK") is not { Length: > 0 } asked) return;
        for (var waited = 0; waited < 60 && _checks.Count == 0; waited++) await Task.Delay(1000);
        await Task.Delay(2500);
        // Round 154: the Exact buttons are in the lines' menus, so each menu that has one is pressed through it (_menuExact), no pop-up opened.
        List<Action> Buttons()
        {
            var found = new List<Action>();
            void Under(DependencyObject at)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                    if (VisualTreeHelper.GetChild(at, i) is Button { Tag: "line-menu" } hit) { if (_menuExact.TryGetValue(hit, out var press)) found.Add(press); }
                    else Under(VisualTreeHelper.GetChild(at, i));
            }
            Under(CheckDetail);
            return found;
        }
        foreach (var part in asked.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var buttons = Buttons();
            var n = int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? k : 0;
            if (n < 1 || n > buttons.Count) { Log.Info($"Check run: no Exact button {part} (the page has {buttons.Count})"); continue; }
            buttons[n - 1]();
            await Task.Delay(800);
            if (CheckList.SelectedItem is CheckEntry entry)
                Log.Info($"Check run: Exact button {n} of {buttons.Count} pressed; the next search asks: {_e.Pricer.PlannedQuery(entry.Item, OptionsOf(entry) with { Normalized = true }).What}");
        }
    }
}

/// <summary>
/// Round 154: one OR group of a check's page (PriceOptions.Or, ItemPricer.OrParts): its lines by tick key, the first the line it was made from (the group is
/// drawn in that line's place), and its own box. Kept with the check (CheckEntry.OrGroups) while the app runs, as its ticks and Exact presses are; a new copy
/// of an item starts with none.
/// </summary>
public sealed class OrLines
{
    public List<string> Keys { get; } = [];
    public bool Ticked { get; set; } = true;
}
