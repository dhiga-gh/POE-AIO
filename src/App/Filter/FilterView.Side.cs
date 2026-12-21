using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PoE2PriceTool.App.Theme;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The right card: the picked item - what it looks like on the ground in maps and in the campaign, why, and where it can go - or a bracket's look (.Look), else
/// what he changed so far (.Left).
/// Dillon 12-17 03:03 UTC: "if I'm trying to figure out where things show up and where things don't show up, there's no way for me to do that."
/// </summary>
public partial class FilterView
{
    string _sideKey = "";

    void ShowSide()
    {
        FitSides();
        var look = _look != null;
        var item = !look && (_gearPicked != null || _picked.Count > 0);
        LookSide.Visibility = look ? Visibility.Visible : Visibility.Collapsed;
        ItemSide.Visibility = item ? Visibility.Visible : Visibility.Collapsed;
        EmptySide.Visibility = !look && !item ? Visibility.Visible : Visibility.Collapsed;
        ChangesSide.Visibility = Visibility.Collapsed;
        if (look || item) _changes = false;
        if (look) { ShowLook(); return; }
        _lookShown = null;
        if (!item || Editor.Proposal != null)
        {
            (ItemSide.Visibility, EmptySide.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            EmptyWords.Text = Editor.Proposal != null ? "Apply it, then change single items by hand where you want them different. Undo takes it all back." : IsTable ? "Click a base to see its label in each rarity, and to change how it looks." : "Click an item to see its label, why it shows or not, and to move it.\n\nClick a bracket's label to change its colours and its sound.";
            _sideKey = "";
            if (Editor.Proposal != null || Editor.Plan.Steps.Count == 0) return;
            FillChanges();
            (ChangesSide.Visibility, EmptySide.Visibility) = (Visibility.Visible, Visibility.Collapsed);
            return;
        }
        ItemPanel.Children.Clear();
        if (_gearPicked is { } g) ShowGearItem(g); else ShowLootItem();
        var key = string.Join('|', PickedNames());
        if (key != _sideKey) { _sideKey = key; ItemSide.ScrollToTop(); Motion.Switched(ItemPanel, "filter-side", key); }
    }

    // ---- small pieces ----

    TextBlock Words(string text, string style, double top = 0, string? colour = null, double? size = null)
    {
        var t = new TextBlock { Text = text, Style = (Style)FindResource(style), Margin = new Thickness(0, top, 0, 0), TextWrapping = TextWrapping.Wrap };
        if (colour != null) t.Foreground = (Brush)FindResource(colour);
        if (size is { } s) t.FontSize = s;
        return t;
    }

    TextBlock Heading(string text) => new() { Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(2, 15, 0, 6) };
    Border Box(UIElement child, Thickness? pad = null) => new() { Style = (Style)FindResource("Bubble"), Padding = pad ?? new Thickness(13, 10, 13, 10), Child = child, Margin = new Thickness(0, 0, 0, 6) };

    /// <summary>A line of text that does something when clicked.</summary>
    Button Link(string text, Action click, string? tip = null)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("CompactButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(11, 4, 11, 4), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Picture, name and what it is.</summary>
    UIElement Title(FilterItem item, string name, string words, string? unique)
    {
        var d = new DockPanel();
        var image = new Image { Width = 46, Height = 46 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var frame = new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(14), Background = (Brush)FindResource("BubbleFill"), BorderBrush = (Brush)FindResource("Outline"), BorderThickness = new Thickness(1), Child = image, Margin = new Thickness(0, 0, 14, 0) };
        _ = Fill();
        d.Children.Add(frame);
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(Words(name, "TitleSmText"));
        if (words.Length > 0) s.Children.Add(Words(words, "MutedText", 2));
        d.Children.Add(s);
        return d;

        async Task Fill() => image.Source = await ArtAsync(item, unique);
    }

    /// <summary>A unique that drops on the base: its own picture (the base's when the game has none for it) and its name.</summary>
    UIElement UniqueRow(FilterItem item, string unique, bool gap)
    {
        var d = new DockPanel { Margin = new Thickness(0, gap ? 6 : 0, 0, 0) };
        var image = new Image { Width = 34, Height = 34, Margin = new Thickness(0, 0, 11, 0) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        d.Children.Add(image);
        // Round 70: its price, once the Uniques page's button has searched it.
        if (UniquePrices?.PriceOf(unique) is { } p)
        {
            var price = Words(p.Ex is { } ex ? _host!.Format(ex) : p.Error.Length > 0 ? "not searched" : "none listed", "SmallText", 0, p.Ex == null ? "OnSurfaceFaint" : null);
            (price.VerticalAlignment, price.Margin, price.ToolTip) = (VerticalAlignment.Center, new Thickness(10, 0, 0, 0), UniqueTip(unique, p));
            DockPanel.SetDock(price, Dock.Right);
            d.Children.Add(price);
        }
        var name = Words(unique, "BodyText", 0, "RarityUnique");
        name.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(name);
        _ = Fill();
        return d;

        async Task Fill() => image.Source = await ArtAsync(item, unique);
    }

    // ---- an item on a shelf ----

    void ShowLootItem()
    {
        var (ed, sim) = (Editor, Editor.Sim!);
        var t = _picked[0];
        if (_picked.Count == 1 && t is BaseTile)
        {
            ItemPanel.Children.Add(Title(t.Item, t.Name, $"level {t.Item.DropLevel}" + (t.Item.Grants.Length > 0 ? $", grants {t.Item.Grants}" : ""), null));
            ItemPanel.Children.Add(Heading($"ON THE GROUND, {PlaceWords.ToUpperInvariant()}"));
            foreach (var p in t.Parts) ItemPanel.Children.Add(BaseBox(t.Item, p.Rarity!));
        }
        else if (_picked.Count == 1)
        {
            var on = UniquesOn(t.Item);
            ItemPanel.Children.Add(Title(t.Item, t.Name, on.Length > 0 ? $"{on.Length} unique{(on.Length == 1 ? " drops" : "s drop")} on this base" : t.Ex > 0 ? _host!.Format(t.Ex) : FilterItem.KindName(t.Item.Kind), t.UniqueArt));
            if (on.Length > 0)
            {
                // Dillon 12-17 (T138): "So on like the right panel, it would show you all the uniques that drop onto that base."
                ItemPanel.Children.Add(Heading(on.Length == 1 ? "THE UNIQUE ON IT" : "THE UNIQUES ON IT"));
                var list = new StackPanel();
                foreach (var u in on) list.Children.Add(UniqueRow(t.Item, u, list.Children.Count > 0));
                // Hidden in maps with no price yet: the button that prices it.
                if (on.All(u => UniquePrices?.PriceOf(u) == null) && UniquePrices != null && !FilterWhen.Of(sim, t.Item, "Unique", FilterPlace.Maps).Shows)
                    list.Children.Add(Words("Hidden in maps and not priced yet: \"Price hidden uniques\" above searches what each sells for.", "SmallText", 8, "OnSurfaceFaint"));
                ItemPanel.Children.Add(Box(list, new Thickness(12, 8, 12, 8)));
            }
            ItemPanel.Children.Add(Heading("ON THE GROUND"));
            var ground = new StackPanel();
            foreach (var place in new[] { FilterPlace.Maps, FilterPlace.Campaign })
            {
                var w = FilterWhen.Of(sim, t.Item, t.Rarity, place);
                var row = new Grid { Margin = new Thickness(0, place == FilterPlace.Maps ? 0 : 9, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(Words(place == FilterPlace.Maps ? "In maps" : "In the campaign", "MutedText"));
                var right = new StackPanel();
                Grid.SetColumn(right, 1);
                if (w.Shows) right.Children.Add(new DropLabel { Look = w.Look, Words = t.Item.Name, Rarity = t.Rarity, MaxWidth = 220 });
                right.Children.Add(Words(!w.Shows ? w.Words : w.Words == "always" ? FilterShelves.Words(w.Look) : $"{w.Words}, {FilterShelves.Words(w.Look)}", "SmallText", w.Shows ? 4 : 1, w.Shows ? null : "VerdictWorse"));
                row.Children.Add(right);
                ground.Children.Add(row);
            }
            ItemPanel.Children.Add(Box(ground, new Thickness(14, 12, 12, 12)));
            ItemPanel.Children.Add(Heading("WHY"));
            ItemPanel.Children.Add(Box(Words(Why(t.Item, t.Rarity, _place), "MutedText")));
        }
        else
        {
            ItemPanel.Children.Add(Words($"{_picked.Count} items", "TitleSmText"));
            ItemPanel.Children.Add(Words(string.Join(", ", _picked.Select(p => p.Name)), "MutedText", 4));
        }

        var one = One(t.Rarity);
        ItemPanel.Children.Add(Heading($"MOVE {(InBrackets && _rarity != EveryRarity ? $"THE {Word(_rarity).ToUpperInvariant()} ONE{(_picked.Count == 1 ? "" : "S")}" : _picked.Count == 1 ? "IT" : "THEM")} TO, {PlaceWords.ToUpperInvariant()}"));
        foreach (var shelf in FilterShelves.Choices)
        {
            var here = _picked.All(p => !p.Moves(shelf).Any());
            var row = new DockPanel();
            if (here) { var now = Words(_picked.Count == 1 ? "it is here now" : "they are here now", "SmallText"); now.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(now, Dock.Right); row.Children.Add(now); }
            row.Children.Add(new DropLabel { Look = AsItFalls(ed.LookOf(_kind, one, shelf), one), Words = shelf.ToString(), Rarity = one, Scale = 0.36, Opacity = shelf != FilterShelf.Hidden && IsOff(shelf) ? 0.4 : 1 });
            var b = new Button
            {
                Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Height = 33, Padding = new Thickness(11, 0, 13, 0), Margin = new Thickness(0, 0, 0, 4),
                Background = (Brush)FindResource(here ? "PickedFill" : "BubbleFill"), BorderBrush = (Brush)FindResource(here ? "PickedRim" : "BubbleRing"),
            };
            b.Click += async (_, _) => await PutAsync([.. _picked], shelf);
            ItemPanel.Children.Add(b);
        }
        if (_picked.Where(p => p.Mine).ToList() is { Count: > 0 } mine)
        {
            var back = Link("Put back as the filter has it", async () => await PutBackAsync(mine));
            back.Margin = new Thickness(0, 6, 0, 0);
            ItemPanel.Children.Add(back);
        }
    }

    /// <summary>A wand, sceptre or staff in one rarity: its label, from where it shows, and the bar that sets that.</summary>
    Border BaseBox(FilterItem item, string rarity)
    {
        var (ed, sim) = (Editor, Editor.Sim!);
        var (w, lies) = (FilterWhen.Of(sim, item, rarity, _place), FilterWhen.Of(ed.Placed!, item, rarity, _place));
        var hidden = lies.Shows && !w.Shows;
        var s = new StackPanel();
        var top = new DockPanel();
        var when = Words(hidden ? $"hidden with {FilterShelves.Of(lies.Look)}" : w.Words, "LabelText", 0, w.Shows ? null : "VerdictWorse");
        (when.HorizontalAlignment, when.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
        DockPanel.SetDock(when, Dock.Right);
        top.Children.Add(when);
        top.Children.Add(Words(Word(rarity), "LabelText", 0, "OnSurfaceMuted"));
        s.Children.Add(top);
        if (lies.Shows)
        {
            s.Children.Add(new DropLabel { Look = lies.Look, Words = item.Name, Rarity = rarity, MaxWidth = 250, Margin = new Thickness(0, 7, 0, 0), Opacity = hidden ? 0.4 : 1 });
            s.Children.Add(Words((FilterShelves.Of(lies.Look) is var shelf && shelf == FilterShelf.New ? "" : $"{shelf}: ") + FilterShelves.Words(lies.Look), "SmallText", 4, "OnSurfaceFaint"));
        }
        var cell = new GearCell([item], rarity, _place);
        var shows = FilterGear.Shows(ed.Placed!, item, rarity, _place);
        cell.Set(shows, ed.WishOf(item.Name, rarity, _place) != null, "", $"Lit is shown; click where the {Word(rarity).ToLowerInvariant()} ones start" + Never(cell, shows));
        var bar = new GearBar { Cell = cell, Margin = new Thickness(0, 9, 0, 3) };
        bar.MouseLeftButtonDown += async (_, e) => { e.Handled = true; await SetGearAsync([item], rarity, bar.StepAt(e.GetPosition(bar))); };
        s.Children.Add(bar);
        return Box(s, new Thickness(14, 10, 12, 10));
    }

    /// <summary>Why a drop shows or not, in the filter's own terms.</summary>
    public string Why(FilterItem item, string? rarity, FilterPlace place)
    {
        var lies = Editor.Placed!.Show(FilterDrops.Typical(item, rarity, place));
        if (BracketOff.Hides(Editor.Plan.Off, item, rarity, place, lies)) return $"It is in {FilterShelves.Of(lies)}, a bracket you hid. Click the eye beside {FilterShelves.Of(lies)} to show it again.";
        if (Editor.WishOf(item.Name, rarity, place) != null) return "You set it.";
        var look = Editor.Sim!.Show(FilterDrops.Typical(item, rarity, place));
        if (look.By is not { } by) return "No rule of your filter names it, so the game shows its plain label. It may be newer than your filter.";
        if (look.Shown) return $"Your filter's rule \"{RuleWords(by)}\" shows it.";
        if (Editor.Start!.Rules.FirstOrDefault(r => !r.On && !r.Hides && r.Condition("BaseType") is { } c && c.Values.Contains(item.Name)) is { } off)
            return $"The rule that would show it, \"{RuleWords(off)}\", is switched off in the filter you started from.";
        return $"Your filter's rule \"{RuleWords(by)}\" hides it.";
    }

    /// <summary>NeverSink's tag in words: "currency->omen", "c" as "currency, omen, tier C".</summary>
    static string RuleWords(FilterRule r) => r.Type.Length == 0 ? $"line {r.FirstLine + 1}"
        : r.Type.Replace("->", ", ") + (r.Tier.Length == 0 ? "" : r.Tier.Length == 1 ? $", tier {r.Tier.ToUpperInvariant()}" : r.Tier == "restex" ? ", not sorted yet" : $", {r.Tier}");

    // ---- a base of gear ----

    void ShowGearItem(GearRow g)
    {
        var (ed, sim, item) = (Editor, Editor.Sim!, g.Item);
        var defence = string.Join(", ", new[] { (item.Armour, "armour"), (item.Evasion, "evasion"), (item.EnergyShield, "energy shield") }.Where(d => d.Item1 > 0).Select(d => $"{d.Item1} {d.Item2}"));
        ItemPanel.Children.Add(Title(item, item.Name, $"{g.Level}{(defence.Length > 0 ? ", " + defence : "")}", null));
        ItemPanel.Children.Add(Heading($"ON THE GROUND, {PlaceWords.ToUpperInvariant()}"));
        foreach (var rarity in item.RaritiesShown)
        {
            var w = FilterWhen.Of(sim, item, rarity, _place);
            var wish = ed.WishOf(item.Name, rarity, _place);
            var shelf = FilterShelves.Of(w.Look);
            var s = new StackPanel();
            var top = new DockPanel();
            var when = Words(w.Words, "LabelText", 0, w.Shows ? null : "VerdictWorse");
            (when.HorizontalAlignment, when.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
            DockPanel.SetDock(when, Dock.Right);
            top.Children.Add(when);
            top.Children.Add(Words(Word(rarity), "LabelText", 0, "OnSurfaceMuted"));
            s.Children.Add(top);
            if (w.Shows)
            {
                var (kind, group) = FilterStyles.Group(item, rarity);
                var label = new DropLabel { Look = w.Look, Words = item.Name, Rarity = rarity, MaxWidth = 250, Margin = new Thickness(0, 7, 0, 0) };
                s.Children.Add(label);
                s.Children.Add(Words(FilterShelves.Words(w.Look), "SmallText", 4, "OnSurfaceFaint"));
                var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                // CLAUDE-CHOICE(gear-look-of-bracket): the look belongs to the bracket, so a change is seen on every base of that rarity in it; the button says so
                // | IMPLIES: one sword of its own look is put in a louder bracket instead ("Stand out").
                if (shelf is not (FilterShelf.New or FilterShelf.AsIs))
                {
                    var edit = Link("Look and sound", () => OpenLook(kind, group, shelf), $"Changes it for all {(rarity == "Unique" ? "uniques" : $"{Word(rarity).ToLowerInvariant()} {FilterItem.KindName(item.Kind).ToLowerInvariant()}")} with this look");
                    edit.Margin = new Thickness(0, 0, 6, 0);
                    tools.Children.Add(edit);
                }
                tools.Children.Add(StandOut(g, rarity, wish));
                s.Children.Add(tools);
            }
            if (rarity == "Unique" && g.Uniques.Count > 0) s.Children.Add(Words(string.Join(", ", g.Uniques), "SmallText", 6));
            if (wish != null)
            {
                var back = Link("Put back as the filter has it", async () => await Apply($"{Word(rarity)} {item.Name} back as the filter has it", [new FilterChange(item.Name, rarity, _place, null)]));
                back.Margin = new Thickness(0, 8, 0, 0);
                s.Children.Add(back);
            }
            ItemPanel.Children.Add(Box(s, new Thickness(14, 10, 12, 11)));
        }
    }

    /// <summary>Puts one base in a louder or quieter bracket, its item level or tier kept.</summary>
    Button StandOut(GearRow g, string rarity, FilterWish? wish)
    {
        var own = wish is { Shelf: not (FilterShelf.AsIs or FilterShelf.Hidden) };
        var b = Link(own ? $"In {wish!.Shelf}" : "Stand out", () => { });
        b.ToolTip = "Give this one base another bracket's look";
        b.Click += (_, _) =>
        {
            Popup? popup = null;
            var list = Brackets(g, rarity, wish, () => popup!.IsOpen = false);
            popup = new Popup
            {
                PlacementTarget = b, Placement = PlacementMode.Bottom, VerticalOffset = 5, StaysOpen = false, AllowsTransparency = true,
                Child = new Border { Background = (Brush)FindResource("Surface"), BorderBrush = (Brush)FindResource("OutlineStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(6), MinWidth = 190, Child = list },
            };
            // T166 (his pick A: "the small pop-ups and the overlays fade in and out"): on the shared timings; its Border has its own opaque Surface fill.
            Motion.SetPopupFade(popup, true);
            popup.IsOpen = true;
        };
        return b;
    }

    /// <summary>The brackets one base can be put in, each drawn as it looks for that rarity.</summary>
    StackPanel Brackets(GearRow g, string rarity, FilterWish? wish, Action done)
    {
        var list = new StackPanel();
        var (kind, group) = FilterStyles.Group(g.Item, rarity);
        foreach (var shelf in FilterShelves.Choices.Where(s => s != FilterShelf.Hidden).Append(FilterShelf.AsIs))
        {
            UIElement content = shelf == FilterShelf.AsIs ? Words("The filter's own look", "LabelText") : new DropLabel { Look = AsItFalls(Editor.LookOf(kind, group, shelf), rarity), Words = shelf.ToString(), Rarity = rarity, Scale = 0.36 };
            var c = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 3), Padding = new Thickness(10, 6, 10, 6), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent };
            c.Click += async (_, _) =>
            {
                done();
                await Apply(shelf == FilterShelf.AsIs ? $"{Word(rarity)} {g.Name} with the filter's own look" : $"{Word(rarity)} {g.Name} to {shelf} {PlaceWords}", [new FilterChange(g.Name, rarity, _place, WishTo(g.Item, rarity, shelf))]);
            };
            list.Children.Add(c);
        }
        return list;
    }
}
