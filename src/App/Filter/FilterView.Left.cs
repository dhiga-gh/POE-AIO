using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The left card: which filter this is and what becomes of what he changes. Dillon 12-17 06:53 UTC: "I don't know what filter you're editing right now for the
/// game. I don't know if you're making a new filter. It doesn't really say what the name of it is, or if you're making a new one, or how exactly the changes I'm
/// doing work." So: its name, to change by clicking it; the file it is made from; his other filters and a new one behind one button; and at the bottom the three
/// steps from a click here to the game, each with where he is in it. What he changed is listed on the right (ShowChanges).
/// </summary>
public partial class FilterView
{
    void ShowLeft()
    {
        var (ed, plan) = (Editor, Editor.Plan);
        var type = ed.Start?.Header("TYPE")?.Trim();
        NameButton.Content = ed.Name;
        MadeFrom.Text = $"made from {FilterEditor.Stem(ed.Source!.Name)}" + (type is { Length: > 2 } t ? $" ({Plain(t)})" : "");
        var uses = ed.GameUsesOurs;
        InGameDot.Fill = (Brush)FindResource(uses ? "Live" : "OnSurfaceFaint");
        InGameWords.Text = uses ? "in the game" : "not in the game";
        InGame.ToolTip = uses ? "The game is set to this filter." : ed.GameUsesName() is { } other ? $"The game is set to \"{other}\"." : "The game has no item filter picked.";

        var mine = plan.Wishes.Select(w => w.Rarity == "Unique" ? FilterKind.Uniques : ed.Items!.ByName.GetValueOrDefault(w.Item)?.Kind).Concat(plan.Styles.Select(s => (FilterKind?)s.Kind)).Concat(plan.Off.Select(o => (FilterKind?)o.Kind)).ToHashSet();
        foreach (var k in _kinds.Where(k => k.Kind != null))
        {
            k.Count = ed.Items!.Of(k.Kind!.Value).Count(i => i.Drops).ToString();
            k.MineShown = mine.Contains(k.Kind) ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowLeftDots();
        if (Kinds.SelectedItem is not KindRow r || r.Kind != _kind) { _filling = true; Kinds.SelectedItem = _kinds.First(k => k.Kind == _kind); _filling = false; Kinds.ScrollIntoView(Kinds.SelectedItem); }

        UndoButton.IsEnabled = plan.Steps.Count > 0;
        UndoButton.ToolTip = plan.Steps.Count > 0 ? "Take back: " + plan.Steps[^1].Words : null;
        SaveButton.IsEnabled = !_saving && ed.Check is not { Right: false };
        ShowLabels();
        ShowSteps(uses);
    }

    // ---- from a click here to the game ----

    bool _low;

    void ShowSteps(bool uses)
    {
        var (ed, plan) = (Editor, Editor.Plan);
        StepsPanel.Children.Clear();
        // One click can set white, magic and rare at once: what is counted is his changes, as the list on the right has them. A copy has settings and no changes yet.
        var (n, steps) = (plan.Count, plan.Steps.Count);
        if (!_low) StepsPanel.Children.Add(Step(1, "Change it here", steps > 0 ? (steps == 50 ? "50 changes and more" : $"{Counted(steps, "change")} of yours") + ", see the list" : n > 0 ? $"{Counted(n, "setting")} of yours in it"
            : ed.Borders.On ? "Only the borders by item level so far" : "Nothing changed yet", n > 0, null, steps > 0 ? ShowChanges : null));
        var since = plan.SavedAt is { } at ? plan.Steps.Count(s => s.At > at) : 0;
        var (words, colour) = ed.Check switch
        {
            null => ("Checking it...", null),
            { Right: false } c => ("Cannot be saved, " + c.Words, "VerdictWorse"),
            _ when plan.SavedAs == null => ("Not saved yet", "VerdictEven"),
            _ when ed.Unsaved => (since > 0 ? $"{Counted(since, "change")} not saved yet" : "Changed since the last save", "VerdictEven"),
            _ => ("Saved " + When(plan.SavedAt!.Value), null),
        };
        var saved = plan.SavedAs != null && !ed.Unsaved;
        if (_low) { StepsPanel.Children.Add(Words(words, "SmallText", 0, colour)); AddWithout(0); return; }
        StepsPanel.Children.Add(Step(2, "Save it to the game's folder", words, saved && ed.Check is { Right: true }, colour, null));
        AddWithout(28);
        // CLAUDE-CHOICE(filter-step-load): the app cannot see whether the game has loaded the newest save, so it says what to do there | IMPLIES: the third tick
        // means the game is set to this file, not that he pressed its reload.
        StepsPanel.Children.Add(Step(3, "Load it in the game", uses ? "It is on this one. After a save: Options, UI, and load it again."
            : plan.SavedAs == null ? "After the save: Options, UI, pick it" : (ed.GameUsesName() is { } other ? $"It is on \"{other}\" now. " : "") + "Options, UI, pick this one", uses && saved, null, null));
    }

    /// <summary>When some of his changes do not come out right: the button that saves everything else (12-17 21:01 UTC: "I don't know how to fix it").</summary>
    void AddWithout(double left)
    {
        if (Editor.Check is not { Failed.Count: > 0 } check) return;
        var b = Link(check.Without, async () => await SaveAsync(without: true), "Puts back what does not come out right, as the filter had it, and saves everything else. Undo takes that back.");
        b.Margin = new Thickness(left, 6, 0, 0);
        StepsPanel.Children.Add(b);
    }

    static string Counted(int n, string what) => $"{n:N0} {what}{(n == 1 ? "" : "s")}";
    static string When(DateTime at) => at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One of the three steps: a number, or a tick once it is done, what it is, and where he is in it.</summary>
    UIElement Step(int number, string title, string words, bool done, string? colour, Action? click)
    {
        var g = new Grid { Margin = new Thickness(0, number == 1 ? 0 : 9, 0, 0), Background = Brushes.Transparent };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var mark = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        mark.Children.Add(new Ellipse { Stroke = (Brush)FindResource(done ? "VerdictBetter" : "OutlineStrong"), StrokeThickness = 1 });
        mark.Children.Add(new TextBlock
        {
            Text = done ? "\uE73E" : $"{number}", FontSize = done ? 9 : 10.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource(done ? "VerdictBetter" : "OnSurfaceMuted"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        if (done) ((TextBlock)mark.Children[1]).FontFamily = (FontFamily)FindResource("IconFont");
        g.Children.Add(mark);
        var s = new StackPanel();
        Grid.SetColumn(s, 1);
        s.Children.Add(Words(title, "LabelText"));
        var line = Words(words, "SmallText", 1, colour);
        line.FontWeight = FontWeights.Normal;
        s.Children.Add(line);
        g.Children.Add(s);
        if (click != null)
        {
            g.Cursor = Cursors.Hand;
            g.ToolTip = "Show what you changed";
            g.MouseEnter += (_, _) => line.Foreground = (Brush)FindResource("OnSurface");
            g.MouseLeave += (_, _) => line.Foreground = (Brush)FindResource(colour ?? "OnSurfaceMuted");
            g.MouseLeftButtonUp += (_, _) => click();
        }
        return g;
    }

    // ---- what he changed, newest first ----

    /// <summary>He asked for the list: it stays open in a narrow window, where the right side is else folded away.</summary>
    bool _changes;

    void ShowChanges()
    {
        ClearPicked();
        (_look, _changes) = (null, true);
        ShowSide();
        Motion.Switched(ChangesPanel, "filter-side", "changes");
    }

    void FillChanges()
    {
        var plan = Editor.Plan;
        ChangesPanel.Children.Clear();
        ChangesPanel.Children.Add(Words("Your changes", "TitleSmText"));
        ChangesPanel.Children.Add(Words(IsTable ? "Click a base to see its label in each rarity." : "Click an item to see its label and why it shows or not. Click a bracket's label to change its colours and its sound.", "MutedText", 4));
        var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var savedShown = false;
        for (var i = plan.Steps.Count - 1; i >= 0; i--)
        {
            var step = plan.Steps[i];
            if (!savedShown && plan.SavedAt is { } at && step.At <= at) { savedShown = true; list.Children.Add(SavedLine(at)); }
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 1), MinHeight = 28 };
            if (i == plan.Steps.Count - 1)
            {
                var undo = Link("Undo", async () => await Editor.UndoAsync(), "Take this one back");
                (undo.VerticalAlignment, undo.Margin) = (VerticalAlignment.Center, new Thickness(10, 0, 0, 0));
                DockPanel.SetDock(undo, Dock.Right);
                row.Children.Add(undo);
            }
            var when = Words(When(step.At), "SmallText", 0, "OnSurfaceFaint");
            (when.FontWeight, when.VerticalAlignment, when.Margin) = (FontWeights.Normal, VerticalAlignment.Center, new Thickness(10, 0, 0, 0));
            DockPanel.SetDock(when, Dock.Right);
            row.Children.Add(when);
            var words = Words(step.Words, "LabelText");
            (words.FontWeight, words.VerticalAlignment) = (FontWeights.Normal, VerticalAlignment.Center);
            row.Children.Add(words);
            list.Children.Add(row);
        }
        ChangesPanel.Children.Add(list);
    }

    /// <summary>Between the changes the last saved file has and those it does not have yet.</summary>
    UIElement SavedLine(DateTime at)
    {
        var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var words = Words($"saved {When(at)}", "SmallText", 0, "OnSurfaceMuted");
        (words.FontWeight, words.Margin) = (FontWeights.Normal, new Thickness(0, 0, 10, 0));
        DockPanel.SetDock(words, Dock.Left);
        d.Children.Add(words);
        d.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Outline"), VerticalAlignment = VerticalAlignment.Center });
        return d;
    }

    async void Undo_Click(object sender, RoutedEventArgs e) => await Editor.UndoAsync();

    async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

    bool _saving;

    async Task SaveAsync(bool without = false)
    {
        // The button stays off until the save is done: ShowLeft, run each time the filter is made again, had turned it back on while a save still waited for that
        // (12-19 10:52:44, three saves at once).
        if (_saving) return;
        _saving = true;
        SaveButton.IsEnabled = false;
        // CLAUDE-CHOICE(filter-save-waiting-words): a save that has to wait for the filter to be made says so at once | IMPLIES: a press is seen to have worked
        // in the seconds the filter takes to be made and checked (13 s at 10:52), instead of nothing happening.
        if (!Editor.Settled.IsCompleted) Say("Saving as soon as the filter is made and checked...");
        try
        {
            var (saved, left) = without ? await Editor.SaveWithoutFailedAsync() : (await Editor.SaveAsync(), []);
            var name = FilterEditor.Stem(saved.Name);
            Say($"Saved as \"{name}\"{(left.Count > 0 ? $", without {string.Join(", ", left)}" : "")}. " + (Editor.GameUsesOurs ? "In the game: Options, then UI, and load the item filter again." : $"In the game: Options, then UI, scroll down to the item filter and pick \"{name}\". The filter it was made from is unchanged.")
                + (saved.Sounds.Count > 0 ? $" {Counted(saved.Sounds.Count, "sound file")} put beside it." : "")
                + (saved.Missing.Count > 0 ? $" The game refuses a filter that names a sound file it cannot find, so these sounds were left out of the saved file (their labels show as set, without the sound): {string.Join(", ", saved.Missing)}. Put the file in your filter folder and save again to have it." : ""));
        }
        catch (FilterException ex) { Say(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Loot filter", "the filter was not saved", ex);
            Say("Not saved: " + ex.Message);
        }
        finally { _saving = false; ShowLeft(); }
    }

    // ---- its name ----

    void Name_Click(object sender, RoutedEventArgs e)
    {
        if (Editor.Start == null) return;
        NameBox.Text = Editor.Name;
        (NameButton.Visibility, NameBox.Visibility, NameProblem.Visibility) = (Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; _ = KeepNameAsync(); }
        else if (e.Key == Key.Escape) { e.Handled = true; CloseName(); }
    }

    /// <summary>Clicking elsewhere keeps the new name, as it does on a file.</summary>
    void NameBox_Left(object sender, KeyboardFocusChangedEventArgs e) => _ = KeepNameAsync();

    void CloseName() => (NameBox.Visibility, NameProblem.Visibility, NameButton.Visibility) = (Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible);

    bool _renaming;

    /// <summary>The name he typed, kept; why it cannot be one stands under the box.</summary>
    async Task KeepNameAsync()
    {
        if (_renaming || NameBox.Visibility != Visibility.Visible) return;
        _renaming = true;
        try
        {
            var note = await Editor.RenameAsync(NameBox.Text);
            CloseName();
            ShowLeft();
            // What was said of the last save named the old name.
            if (note.Length > 0) Say(note); else AskAnswer.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is FilterException or IOException or UnauthorizedAccessException)
        {
            if (ex is not FilterException) Log.Error("Loot filter", "the filter was not renamed", ex);
            (NameProblem.Text, NameProblem.Visibility) = (ex.Message, Visibility.Visible);
        }
        finally { _renaming = false; }
    }

    // ---- his filters, and a new one ----

    void Filters_Click(object sender, RoutedEventArgs e)
    {
        FillFilters();
        FiltersPopup.IsOpen = true;
    }

    void FillFilters()
    {
        FiltersPanel.Children.Clear();
        FiltersPanel.Children.Add(Label("YOUR FILTERS", 2));
        var mine = new StackPanel();
        foreach (var m in Editor.Mine())
            mine.Children.Add(ListRow(m.Name, $"from {m.From}, {(m.Settings == 0 ? "nothing set yet" : Counted(m.Settings, "setting"))}{(m.InGame ? ", in the game" : m.SavedAt == null ? ", not saved yet" : "")}", m.Open, async () =>
            {
                FiltersPopup.IsOpen = false;
                if (!m.Open) await SwitchAsync(() => OpenAsync(m.Key));
            }));
        FiltersPanel.Children.Add(Scrolled(mine, 190));

        FiltersPanel.Children.Add(Label("A NEW ONE", 12));
        var name = new TextBox { MaxLength = 80, ToolTip = "Its name, also in the game's list" };
        var hint = new TextBlock { Text = "Its name", Style = (Style)FindResource("LabelText"), FontWeight = FontWeights.Normal, Foreground = (Brush)FindResource("OnSurfaceFaint"), Margin = new Thickness(17, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        name.TextChanged += (_, _) => hint.Visibility = name.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FiltersPanel.Children.Add(new Grid { Children = { name, hint } });
        FiltersPanel.Children.Add(Words("made from", "SmallText", 10));
        var from = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        string? source = null;
        FillFrom();
        FiltersPanel.Children.Add(Scrolled(from, 170));
        var problem = Words("", "SmallText", 6, "VerdictWorse");
        problem.Visibility = Visibility.Collapsed;
        FiltersPanel.Children.Add(problem);
        var make = new Button { Content = "Make it", Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        make.Click += async (_, _) => await MakeAsync();
        name.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await MakeAsync(); } };
        FiltersPanel.Children.Add(make);

        void FillFrom()
        {
            from.Children.Clear();
            var n = Editor.Plan.Count;
            from.Children.Add(ListRow(FilterEditor.Stem(Editor.Name), n == 0 ? "a copy of the one you are editing" : $"a copy of the one you are editing, with {(n == 1 ? "its setting" : $"its {n:N0} settings")}", source == null, () => { source = null; FillFrom(); }));
            foreach (var s in Editor.Sources())
                from.Children.Add(ListRow(FilterEditor.Stem(s.Name), s.Online ? "the one you follow online" : "the file as it is", source == s.Name, () => { source = s.Name; FillFrom(); }));
        }

        async Task MakeAsync()
        {
            make.IsEnabled = false;
            try
            {
                await SwitchAsync(() => Editor.NewAsync(name.Text, source));
                FiltersPopup.IsOpen = false;
            }
            catch (Exception ex) when (ex is FilterException or IOException or UnauthorizedAccessException)
            {
                if (ex is not FilterException) Log.Error("Loot filter", "the new filter was not made", ex);
                (problem.Text, problem.Visibility) = (ex.Message, Visibility.Visible);
            }
            finally { make.IsEnabled = true; }
        }
    }

    /// <summary>Another filter on the page: nothing picked or open of the last one stays on screen.</summary>
    public async Task SwitchAsync(Func<Task> to)
    {
        ClearPicked();
        (_look, _changes) = (null, false);
        CloseName();
        AskAnswer.Visibility = Visibility.Collapsed;
        await to();
    }

    TextBlock Label(string text, double top) => new() { Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(4, top, 0, 6) };
    static ScrollViewer Scrolled(UIElement list, double high) => new() { Content = list, MaxHeight = high, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    /// <summary>A line of a list to click: a name and what it is.</summary>
    Button ListRow(string name, string words, bool picked, Action click)
    {
        var s = new StackPanel();
        var title = Words(name, "LabelText");
        (title.TextWrapping, title.TextTrimming, title.FontWeight) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, picked ? FontWeights.SemiBold : FontWeights.Medium);
        s.Children.Add(title);
        var line = Words(words, "SmallText", 1, "OnSurfaceFaint");
        line.FontWeight = FontWeights.Normal;
        s.Children.Add(line);
        var b = new Button
        {
            Content = s, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(11, 6, 11, 7), Margin = new Thickness(0, 0, 4, 3), ToolTip = name,
            Background = picked ? (Brush)FindResource("PickedFill") : Brushes.Transparent, BorderBrush = picked ? (Brush)FindResource("PickedRim") : Brushes.Transparent,
        };
        b.Click += (_, _) => click();
        return b;
    }
}
