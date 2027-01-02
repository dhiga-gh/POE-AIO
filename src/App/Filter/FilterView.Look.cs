using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// A bracket's look and sound, changed by clicking and heard at once. Dillon 12-17 03:42 UTC: "And then being able to configure the sound that happens for the
/// brackets too is important, as well as how they look is very important." Only what he changes is kept; the rest stays the filter's own.
/// </summary>
public partial class FilterView
{
    /// <summary>The bracket whose look is open; its rarity may be EveryRarity: a change is then made for white, magic and rare alike.</summary>
    (FilterKind Kind, string? Rarity, FilterShelf Shelf)? _look;
    (FilterKind Kind, string? Rarity, FilterShelf Shelf)? _lookShown;
    /// <summary>The same change for every kind of loot. CLAUDE-CHOICE(look-one-kind): off until he ticks it | IMPLIES: a new Great sound for currency leaves runes as they are.</summary>
    bool _everyKind;
    DropScene? _scene;
    ColourPick? _colour;

    void ShelfLook_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShelfRow { LookFixed: false } row) OpenLook(_kind, Rarity, row.Shelf);
    }

    void OpenLook(FilterKind kind, string? rarity, FilterShelf shelf)
    {
        _look = (kind, rarity, shelf);
        ShowSide();
        Motion.Switched(LookPanel, "filter-look", _look);
    }

    void CloseLook()
    {
        _look = null;
        ShowSide();
    }

    /// <summary>Changes lines of the bracket's look: a filter's word and its value, null to leave the line out.</summary>
    Task SetLook(string words, Dictionary<string, string?> set)
    {
        if (_look is not { } at) return Task.CompletedTask;
        var kinds = _everyKind && at.Rarity == null ? Loot : [at.Kind];
        var looks = kinds.SelectMany(k => Each(at.Rarity).Select(r =>
        {
            var all = new Dictionary<string, string?>(Editor.StyleOf(k, r, at.Shelf)?.Set ?? [], StringComparer.Ordinal);
            foreach (var (w, v) in set) all[w] = v;
            return new FilterStyle(k, r, at.Shelf, all);
        })).ToList();
        return Apply($"{(kinds.Count() > 1 ? "All loot" : FilterItem.KindName(at.Kind) + (at.Rarity is null or "Unique" or EveryRarity ? "" : $", {Word(at.Rarity).ToLowerInvariant()}"))}, {at.Shelf}: {words}", [], looks);
    }

    /// <summary>The bracket's look as it is now, with lines tried over it.</summary>
    FilterLook LookNow(Dictionary<string, string?>? tried = null)
    {
        var at = _look!.Value;
        var one = One(at.Rarity);
        var actions = new Dictionary<string, string>(new FilterStyles(Editor.Plan.Styles).Over(FilterShelves.Actions(Editor.Start!, at.Kind, one, at.Shelf), at.Kind, one, at.Shelf), StringComparer.Ordinal);
        foreach (var (w, v) in tried ?? []) if (v == null) actions.Remove(w); else actions[w] = v;
        return AsItFalls(new FilterLook
        {
            Text = actions.GetValueOrDefault("SetTextColor"), Border = actions.GetValueOrDefault("SetBorderColor"), Back = actions.GetValueOrDefault("SetBackgroundColor"),
            Font = int.TryParse(actions.GetValueOrDefault("SetFontSize"), out var f) ? f : null, Effect = actions.GetValueOrDefault("PlayEffect"), Icon = actions.GetValueOrDefault("MinimapIcon"),
            Sound = actions.GetValueOrDefault("CustomAlertSound") ?? actions.GetValueOrDefault("CustomAlertSoundOptional") ?? actions.GetValueOrDefault("PlayAlertSound") ?? actions.GetValueOrDefault("PlayAlertSoundPositional"),
        }, one);
    }

    /// <summary>Plays a filter's sound line; one of FilterBlade's voices is fetched first when it is not on this PC yet.</summary>
    async Task PlayAsync(string? sound)
    {
        if (!await FetchAsync(FilterStyles.ReadSound(sound).File)) return;
        if (await AlertSounds.PlayAsync(sound, Editor.Folder, _host!.GameFolder(), _host.Test) is { } problem) Say(problem);
    }

    /// <summary>Gets a sound FilterBlade offers, so it can be played here and put beside the filter when he saves; false: it could not be had, and he was told.
    /// Never in a check run.</summary>
    async Task<bool> FetchAsync(string? file)
    {
        if (file == null || _host!.Test || FilterSounds.Of(file) == null || FilterSounds.PathOf(Editor.Folder, file) != null) return true;
        try
        {
            await FilterSounds.GetAsync(Editor.Folder, file);
            return true;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error("Loot filter", $"the sound {file} was not fetched", ex);
            Say($"\"{FilterSounds.NameOf(file)}\" could not be fetched from FilterBlade: {ex.Message}");
            return false;
        }
    }

    string SampleWords => _look is not { } at ? "" : at.Kind switch
    {
        _ when _gearPicked is { } g => g.Name,
        _ when _picked.Count > 0 && at.Kind == _kind => _picked[0].Item.Name,
        FilterKind.Uniques => "Heavy Belt", FilterKind.Weapons when !InBrackets => "Khanda",
        _ => _rows.FirstOrDefault(r => r.Shelf == at.Shelf)?.Tiles.FirstOrDefault()?.Item.Name ?? at.Shelf.ToString(),
    };

    void ShowLook()
    {
        var at = _look!.Value;
        var fresh = _lookShown != at;
        _lookShown = at;
        // Redrawn after every change but with the list where it was, so a second click lands where the first did.
        var scroll = fresh ? 0 : LookSide.VerticalOffset;
        LookPanel.Children.Clear();
        var look = LookNow();
        var one = One(at.Rarity);
        var styled = Each(at.Rarity).Any(r => Editor.StyleOf(at.Kind, r, at.Shelf) != null);

        // what it is, and the way back
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var back = new Button { Style = (Style)FindResource("IconButton"), Content = "", Width = 32, Height = 32, FontSize = 11, Margin = new Thickness(0, 0, 11, 0), ToolTip = "Back" };
        back.Click += (_, _) => CloseLook();
        head.Children.Add(back);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Words(at.Shelf.ToString(), "TitleSmText"));
        title.Children.Add(Words(at.Rarity switch
        {
            null or "Unique" => FilterItem.KindName(at.Kind),
            EveryRarity => $"{FilterItem.KindName(at.Kind)}, white, magic and rare",
            _ => $"{Word(at.Rarity)} {FilterItem.KindName(at.Kind).ToLowerInvariant()}",
        }, "SmallText"));
        head.Children.Add(title);
        LookPanel.Children.Add(head);

        _scene = new DropScene();
        _scene.Show(look, SampleWords, one);
        LookPanel.Children.Add(_scene);
        // A bracket's look is one for the whole kind, whatever class is on screen: said where he changes it.
        if (InBrackets && at.Kind == _kind) LookPanel.Children.Add(Words($"Every base on the {FilterItem.KindName(_kind)} page in this bracket looks and sounds like this.", "SmallText", 8, "OnSurfaceFaint"));

        // sound
        LookPanel.Children.Add(Heading("SOUND"));
        // What is on screen comes from the look as it was drawn; what a click writes comes from SoundNow(), the plan as it is at that moment: the panel is drawn
        // again only when the filter is made again, a second or two later, and a loudness moved before that wrote the sound from before back (round 152).
        var (number, file, volume) = FilterStyles.ReadSound(look.Sound);
        var sounds = new WrapPanel();
        sounds.Children.Add(Choice("none", number == null && file == null, 52, async () => await SetLook("no sound", FilterStyles.Sound(null, null, SoundNow().Volume))));
        for (var i = 1; i <= FilterStyles.Sounds; i++)
        {
            var n = i;
            sounds.Children.Add(Choice($"{n}", number == n, 32, async () =>
            {
                var set = FilterStyles.Sound(n, null, SoundNow().Volume);
                _ = PlayAsync(set["PlayAlertSound"]);
                await SetLook($"sound {n}", set);
            }));
        }
        LookPanel.Children.Add(sounds);
        var line = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
        var play = new Button { Style = (Style)FindResource("IconButton"), Content = "", Width = 34, Height = 34, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Hear it", IsEnabled = look.Sound != null };
        play.Click += (_, _) => _ = PlayAsync(LookNow().Sound);
        DockPanel.SetDock(play, Dock.Right);
        line.Children.Add(play);
        line.Children.Add(VoiceButton(number, file));
        LookPanel.Children.Add(line);
        if (file != null && FilterSounds.PathOf(Editor.Folder, file) == null)
            LookPanel.Children.Add(Words(FilterSounds.Of(file) is { Voice: not FilterSounds.Own } ? "It is not on this PC yet. Play it once and it is fetched from FilterBlade." : $"It plays \"{file}\", which is not in your filter folder.", "SmallText", 6, "VerdictEven"));
        if (look.Sound != null)
            LookPanel.Children.Add(Slide("Loudness", 0, 300, volume, v => $"{v / 3.0:0}%", _ => { }, async v =>
            {
                var (n, f, _) = SoundNow();
                var set = FilterStyles.Sound(n, f, (int)v);
                _ = PlayAsync(set["CustomAlertSound"] ?? set["PlayAlertSound"]);
                await SetLook($"loudness {v / 3.0:0}%", set);
            }));

        // the label
        LookPanel.Children.Add(Heading("LABEL"));
        var colours = new UniformGrid { Columns = 3 };
        colours.Children.Add(Swatch("Text", "SetTextColor", look.Text));
        colours.Children.Add(BorderByLevel(one) ? ByLevel() : Swatch("Border", "SetBorderColor", look.Border));
        colours.Children.Add(Swatch("Background", "SetBackgroundColor", look.Back));
        LookPanel.Children.Add(colours);
        LookPanel.Children.Add(Slide("Size", 18, 45, look.Font ?? 32, v => $"{v:0}", v => _scene!.Show(LookNow(new() { ["SetFontSize"] = $"{v:0}" }), SampleWords, one),
            async v => await SetLook($"size {v:0}", new() { ["SetFontSize"] = $"{v:0}" })));

        // the beam
        var beam = DropMarks.ReadBeam(look.Effect);
        LookPanel.Children.Add(Heading("BEAM"));
        LookPanel.Children.Add(Dots(beam?.Colour, async c => await SetLook(c == null ? "no beam" : $"{c.ToLowerInvariant()} beam", new() { ["PlayEffect"] = c == null ? "None" : c + (beam?.Flash == true ? " Temp" : "") })));
        if (beam is { } now)
        {
            var flash = new CheckBox { Content = "Only as it falls", IsChecked = now.Flash, Margin = new Thickness(2, 6, 0, 0), ToolTip = "The beam flashes once instead of standing there" };
            flash.Click += async (_, _) => await SetLook(flash.IsChecked == true ? "beam only as it falls" : "standing beam", new() { ["PlayEffect"] = (DropMarks.ReadBeam(LookNow().Effect)?.Colour ?? now.Colour) + (flash.IsChecked == true ? " Temp" : "") });
            LookPanel.Children.Add(flash);
        }

        // the map icon
        var icon = DropMarks.ReadIcon(look.Icon);
        var (size, colour, shape) = icon ?? (1, "Yellow", "Circle");
        LookPanel.Children.Add(Heading("ICON ON THE MAP"));
        LookPanel.Children.Add(Dots(icon?.Colour, async c => await SetLook(c == null ? "no map icon" : $"{c.ToLowerInvariant()} map icon", new() { ["MinimapIcon"] = c == null ? "-1" : $"{size} {c} {shape}" })));
        if (icon != null)
        {
            var shapes = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var s in FilterStyles.Shapes)
            {
                var b = Choice(DropMarks.Icon(s, DropMarks.Colour(colour), 17), s == shape, 32, async () =>
                {
                    var (z, c, _) = DropMarks.ReadIcon(LookNow().Icon) ?? (size, colour, shape);
                    await SetLook($"{DropMarks.ShapeName(s).ToLowerInvariant()} on the map", new() { ["MinimapIcon"] = $"{z} {c} {s}" });
                }, white: false);
                b.ToolTip = DropMarks.ShapeName(s);
                shapes.Children.Add(b);
            }
            LookPanel.Children.Add(shapes);
            var sizes = new WrapPanel { Margin = new Thickness(0, 1, 0, 0) };
            foreach (var (n, w) in new[] { (0, "large"), (1, "medium"), (2, "small") }) sizes.Children.Add(Choice(w, size == n, 70, async () =>
            {
                var (_, c, s) = DropMarks.ReadIcon(LookNow().Icon) ?? (size, colour, shape);
                await SetLook($"{w} map icon", new() { ["MinimapIcon"] = $"{n} {c} {s}" });
            }));
            LookPanel.Children.Add(sizes);
        }

        if (at.Rarity == null)
        {
            var every = new CheckBox { Content = $"Change {at.Shelf} for every kind of loot", IsChecked = _everyKind, Margin = new Thickness(2, 20, 0, 0) };
            every.Click += (_, _) => _everyKind = every.IsChecked == true;
            LookPanel.Children.Add(every);
        }
        if (styled)
        {
            var reset = Link("Back to the filter's own look", async () => await Apply($"{at.Shelf}: the filter's own look", [], Each(at.Rarity).Select(r => new FilterStyle(at.Kind, r, at.Shelf, [])).ToList()));
            reset.Margin = new Thickness(0, 14, 0, 4);
            LookPanel.Children.Add(reset);
        }
        LookSide.UpdateLayout();
        LookSide.ScrollToVerticalOffset(scroll);
    }

    // ---- voices and sound files ----

    /// <summary>The sound in words when it is a voice or a file, and the way to one.</summary>
    Button VoiceButton(int? number, string? file)
    {
        var named = file != null ? FilterSounds.NameOf(file) : number is > FilterStyles.Sounds ? "The game's voice, " + FilterStyles.Voices.First(v => v.Number == number).Says : null;
        var content = new DockPanel();
        var chevron = new TextBlock { Text = "\uE70D", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) };
        DockPanel.SetDock(chevron, Dock.Right);
        content.Children.Add(chevron);
        content.Children.Add(new TextBlock { Text = named ?? "Voices and sound files", TextTrimming = TextTrimming.CharacterEllipsis });
        var b = new Button
        {
            Content = content, Height = 34, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0), FontSize = 12.5, FontWeight = named != null ? FontWeights.SemiBold : FontWeights.Medium,
            ToolTip = named, Background = (Brush)FindResource(named != null ? "PickedFill" : "BubbleFill"), BorderBrush = (Brush)FindResource(named != null ? "PickedRim" : "Outline"),
        };
        b.Click += (_, _) =>
        {
            var popup = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true };
            // T166 (his pick A: "the small pop-ups and the overlays fade in and out"): on the shared timings; SoundPick has its own opaque Surface fill.
            Motion.SetPopupFade(popup, true);
            var (n, f, _) = SoundNow();
            popup.Child = Voices(n, f, () => popup.IsOpen = false);
            popup.IsOpen = true;
        };
        return b;
    }

    /// <summary>The pick itself: hears one, or takes one for the open bracket and closes.</summary>
    SoundPick Voices(int? number, string? file, Action done)
    {
        var pick = new SoundPick(number, file, AlertSounds.Files(Editor.Folder));
        pick.Hear += s => _ = PlayAsync(LineOf(s));
        pick.Take += async s =>
        {
            done();
            if (!await FetchAsync(s.File)) return;
            _ = PlayAsync(LineOf(s));
            await SetLook(s.File != null ? FilterSounds.NameOf(s.File) : FilterStyles.SoundName(s.Number!.Value), FilterStyles.Sound(s.Number, s.File, SoundNow().Volume));
        };
        return pick;

        string LineOf(SoundPick.Sound s) => FilterStyles.Sound(s.Number, s.File, SoundNow().Volume) is var set && set["CustomAlertSound"] is { } mine ? mine : set["PlayAlertSound"]!;
    }

    /// <summary>The open bracket's sound as the plan has it now (the panel on screen can be a change behind): its number or file, and its loudness.</summary>
    (int? Number, string? File, int Volume) SoundNow() => FilterStyles.ReadSound(_look == null ? null : LookNow().Sound);

    // ---- the pieces ----

    Button Choice(object content, bool on, double width, Func<Task> click, bool white = true)
    {
        var b = new Button
        {
            Content = content, Width = width, Height = 32, Padding = new Thickness(0), Margin = new Thickness(0, 0, 5, 5), FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium,
            Background = on ? white ? (Brush)FindResource("Primary") : (Brush)FindResource("PickedFill") : (Brush)FindResource("BubbleFill"), BorderBrush = on ? white ? (Brush)FindResource("Primary") : (Brush)FindResource("PickedRim") : (Brush)FindResource("Outline"),
        };
        if (on && white) b.Foreground = (Brush)FindResource("OnPrimary");
        b.Click += async (_, _) => await click();
        return b;
    }

    /// <summary>None and the game's colours, as dots.</summary>
    WrapPanel Dots(string? picked, Func<string?, Task> set)
    {
        var p = new WrapPanel();
        p.Children.Add(Choice("none", picked == null, 52, () => set(null)));
        foreach (var c in FilterStyles.Colours)
        {
            var dot = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 5, 5), Cursor = Cursors.Hand, ToolTip = c, Background = Brushes.Transparent, BorderThickness = new Thickness(2),
                BorderBrush = c == picked ? Brushes.White : Brushes.Transparent, Child = new Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(DropMarks.Colour(c)) },
            };
            dot.MouseLeftButtonUp += async (_, _) => await set(c);
            p.Children.Add(dot);
        }
        return p;
    }

    /// <summary>A bar with its name and value: shown while it moves, set when it is let go.</summary>
    Grid Slide(string name, double from, double to, double value, Func<double, string> words, Action<double> trying, Func<double, Task> set)
    {
        var g = new Grid { Margin = new Thickness(2, 10, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        var label = Words(name, "LabelText", 0, "OnSurfaceMuted");
        label.VerticalAlignment = VerticalAlignment.Center;
        var s = new Slider { Style = (Style)FindResource("Bar"), Minimum = from, Maximum = to, Value = value, SmallChange = (to - from) / 30, LargeChange = (to - from) / 10, VerticalAlignment = VerticalAlignment.Center };
        var v = Words(words(value), "LabelText");
        (v.HorizontalAlignment, v.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
        Grid.SetColumn(s, 1);
        Grid.SetColumn(v, 2);
        g.Children.Add(label);
        g.Children.Add(s);
        g.Children.Add(v);
        s.ValueChanged += (_, _) => { v.Text = words(s.Value); trying(Math.Round(s.Value)); };
        var last = Math.Round(value);
        async void Done() { var now = Math.Round(s.Value); if (now == last) return; last = now; await set(now); }
        s.PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(Done);
        s.KeyUp += (_, _) => Done();
        return g;
    }

    /// <summary>One of the label's colours: click to change it.</summary>
    UIElement Swatch(string name, string word, string? value)
    {
        var now = DropLabel.ColourOf(value) ?? (word == "SetBackgroundColor" ? Color.FromArgb(240, 0, 0, 0) : word == "SetBorderColor" ? Colors.Transparent : Color.FromRgb(200, 200, 200));
        var chip = new Border { Height = 30, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(now), BorderBrush = (Brush)FindResource("OutlineStrong"), BorderThickness = new Thickness(1) };
        var s = new StackPanel { Margin = new Thickness(0, 0, 8, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = $"Change the {name.ToLowerInvariant()} colour" };
        s.Children.Add(chip);
        var label = Words(value == null ? $"{name} (the game's)" : name, "SmallText", 4);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(label);
        s.MouseLeftButtonUp += (_, _) =>
        {
            _colour = new ColourPick(now, Used());
            var popup = new Popup { PlacementTarget = chip, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true, Child = _colour };
            // T166 (his pick A): on the shared timings; ColourPick has its own opaque Surface fill.
            Motion.SetPopupFade(popup, true);
            var picked = now;
            _colour.Trying += c =>
            {
                picked = c;
                chip.Background = new SolidColorBrush(c);
                if (_look is { } at) _scene?.Show(LookNow(new() { [word] = FilterStyles.Colour(c.R, c.G, c.B, c.A) }), SampleWords, One(at.Rarity));
            };
            popup.Closed += async (_, _) =>
            {
                _colour = null;
                if (picked != now) await SetLook($"{name.ToLowerInvariant()} colour", new() { [word] = FilterStyles.Colour(picked.R, picked.G, picked.B, picked.A) });
            };
            popup.IsOpen = true;
        };
        return s;
    }

    /// <summary>In the border's place while the item level has it: its four colours.</summary>
    StackPanel ByLevel()
    {
        var four = new UniformGrid { Columns = 4, Height = 30 };
        foreach (var (_, _, colour) in Editor.Borders.Steps) four.Children.Add(new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(1, 0, 1, 0), Background = new SolidColorBrush(DropLabel.ColourOf(colour) ?? Colors.Gray) });
        var s = new StackPanel { Margin = new Thickness(0, 0, 8, 0), Background = Brushes.Transparent, ToolTip = "In maps the border says the item level; its colours are under the gear list. In the campaign this bracket has a border of its own." };
        s.Children.Add(four);
        var label = Words("Border by level", "SmallText", 4);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(label);
        return s;
    }

    /// <summary>The colours his filter's labels already use, to pick again.</summary>
    List<Color> Used() => PutChoices().Where(s => s != FilterShelf.Hidden).Select(s => Editor.LookOf(_look!.Value.Kind, One(_look.Value.Rarity), s)).SelectMany(l => new[] { l.Back, l.Text, l.Border })
        .Select(DropLabel.ColourOf).OfType<Color>().Distinct().Take(16).ToList();
}
