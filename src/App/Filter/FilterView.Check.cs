using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// Claude's check runs only (TestMode, POE2PT_FILTER_PAGE): the page worked by a list of steps, without his mouse, then pictured by --shot. Steps are split
/// by ";": kind=Weapons, class=Bows, level=65, rarity=Normal, eye=Good, rename=..., new=name[|file], open=name, filters, changes, sounds[=voice], place=campaign, find=omen, pick=Divine Orb[,more], drag=Exalted Orb>Small, hold=Exalted Orb>Small (left
/// in the air), pop=Dueling Wand[/Magic] (its pop-up, laid in the panel for the picture: a pop-up is a window of its own), part=Dueling Wand/Magic,Rare/82/4/Jackpot
/// (the pop-up's chips and "Split it out"; - for any level or tier), unpart=Dueling Wand/Magic/82/4 (a part's x), floor=Dueling Wand/81 (the Min item level
/// box; floor=all/81 the box above the column, floor=Dueling Wand/- takes it away), put=Dueling Wand/82+ T4-5>Good (a part's tile dragged; put=Dueling Wand>Good
/// the whole base's; put=Temple Maul/upper>Jackpot a half of a split base), gear=Khanda/Rare/4, look=Great, sound=5, pickloud=file.mp3|150 (a file taken, then Loudness moved before the redraw), set=SetFontSize 45, colour, picker=Great, tick=Orb of Chance, add, propose, yes, undo, save, say=...
/// </summary>
public partial class FilterView
{
    /// <summary>One of the agent's tools called as Claude Code calls it ("tool=filter_items {json}"): its answer goes to the log.</summary>
    internal Func<string, string, Task<string>>? ToolForCheck;

    internal async Task CheckAsync(string script)
    {
        if (_host is not { Test: true }) return;
        try
        {
            while (!_opened || Editor.Sim == null) { if (Editor.Problem is { } p) { Log.Info("FILTER check: " + p); return; } await Task.Delay(100); }
            foreach (var step in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var sw = Stopwatch.StartNew();
                var (word, value) = step.Split('=', 2) is [var a, var b] ? (a, b) : (step, "");
                await StepAsync(word, value);
                await Editor.WaitAsync();
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                Log.Info($"FILTER check: {step} in {sw.ElapsedMilliseconds} ms; {Editor.Plan.Wishes.Count} settings, {Editor.Plan.Styles.Count} looks, " +
                         $"check {(Editor.Check is { } c ? c.Right ? "right" : $"WRONG ({c.MissCount} misses, {c.Faults.Count} faults)" : "not run")}; {OnScreen()}");
            }
        }
        catch (Exception ex) { Log.Error("FILTER check", "stopped", ex); }
    }

    async Task StepAsync(string word, string value)
    {
        switch (word)
        {
            case "kind": ShowKindPage(Enum.Parse<FilterKind>(value)); break;
            case "class": foreach (RadioButton b in Classes.Children) if ((string)b.Tag == value) b.IsChecked = true; break;
            case "level": LevelBox.Text = value; break;
            case "rarity": foreach (var b in Under(RarityPick).OfType<RadioButton>()) if ((string)b.Tag == value) b.IsChecked = true; break;
            case "eye":
            {
                // Through the button itself, so its click is worked too.
                var eye = Under(Shelves).OfType<Button>().First(b => b.DataContext is ShelfRow r && r.Shelf.ToString() == value && b.ToolTip as string == r.EyeTip);
                eye.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(300);
                Log.Info($"FILTER check: {value} off: {IsOff(Enum.Parse<FilterShelf>(value))}; hidden brackets {Editor.Plan.Off.Count}");
                break;
            }
            case "rename": Name_Click(this, new RoutedEventArgs()); NameBox.Text = value; await KeepNameAsync(); Log.Info($"FILTER check: named \"{Editor.Name}\"{(NameProblem.Visibility == Visibility.Visible ? ", refused: " + NameProblem.Text : "")}"); break;
            case "naming": Name_Click(this, new RoutedEventArgs()); break;
            case "new": await SwitchAsync(() => Editor.NewAsync(value.Split('|')[0], value.Split('|') is [_, var file] ? file : null)); break;
            case "open": await SwitchAsync(() => OpenAsync(value)); break;
            case "changes": ShowChanges(); break;
            case "filters":
                // A pop-up is a window of its own, which the picture does not show: it is laid in the panel instead.
                FillFilters();
                FiltersPopup.Child = null;
                ClearPicked();
                (ChangesSide.Visibility, EmptySide.Visibility, ItemSide.Visibility) = (Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible);
                ItemPanel.Children.Clear();
                FiltersBox.HorizontalAlignment = HorizontalAlignment.Left;
                ItemPanel.Children.Add(FiltersBox);
                break;
            case "sounds":
            {
                var (number, file, _) = FilterStyles.ReadSound(LookNow().Sound);
                var pick = Voices(number, file, () => { });
                if (value.Length > 0) pick.Open(value);
                (pick.HorizontalAlignment, pick.Margin, pick.Width) = (HorizontalAlignment.Left, new Thickness(0, 12, 0, 0), 350);
                LookPanel.Children.Insert(2, pick);
                break;
            }
            case "voice": await PlayAsync(FilterStyles.Sound(int.Parse(value), null, 300)["PlayAlertSound"]); await SetLook($"sound {value}", FilterStyles.Sound(int.Parse(value), null, 300)); break;
            case "file": await PlayAsync(FilterStyles.Sound(null, value, 300)["CustomAlertSound"]); await SetLook($"sound {value}", FilterStyles.Sound(null, value, 300)); break;
            case "pickloud":
            {
                // Round 152, as he did it: a sound file taken, then the Loudness bar on screen moved before the panel is drawn again. The sound line the
                // bracket ends with goes to the log (before the fix it was the sound from before the pick).
                var (file, loud) = value.Split('|') is [var x, var y] ? (x, double.Parse(y, System.Globalization.CultureInfo.InvariantCulture)) : throw new FilterException("pickloud=<file>|<0-300>");
                var bar = Under(LookPanel).OfType<Slider>().First(s => s.Maximum == 300);
                var taking = SetLook(FilterSounds.NameOf(file), FilterStyles.Sound(null, file, FilterStyles.ReadSound(LookNow().Sound).Volume));
                bar.Value = loud;
                bar.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                await taking;
                await Editor.WaitAsync();
                Log.Info($"FILTER check: picked {file}, then loudness {loud}: the bracket's sound is {LookNow().Sound ?? "none"}");
                break;
            }
            case "place": (value == "campaign" ? PlaceCampaign : PlaceMaps).IsChecked = true; break;
            case "find": FindBox.Text = value; break;
            case "pick":
                ClearPicked();
                foreach (var t in Tiles(value)) { _picked.Add(t); t.Picked = true; }
                if (IsTable && _gear.FirstOrDefault(g => g.Name == value) is { } base1) PickGear(base1);
                _look = null;
                ShowSide();
                break;
            case "drag" or "hold":
            {
                var (from, to) = value.Split('>') is [var x, var y] ? (x, Enum.Parse<FilterShelf>(y)) : throw new FilterException("drag=<item>><bracket>");
                var tiles = Tiles(from).ToList();
                var at = Center(tiles[0]);
                ClearPicked();
                if (tiles.Count > 1) foreach (var t in tiles) Pick(t, add: true);
                StartDrag(tiles[0]);
                // As a hand would: in steps, so the edge scrolling and the bracket under it are worked too.
                // A bracket off the screen is reached as a hand reaches it: held at the list's edge until it comes by.
                var (top, high) = (ShelfScroll.TranslatePoint(new Point(0, 0), Page).Y, ShelfScroll.ActualHeight);
                for (var t = 0; t < 300 && (RowTop(to) < top || RowTop(to) + 40 > top + high); t++) { DragTo(new Point(at.X + 30, RowTop(to) < top ? top + 4 : top + high - 4)); await Task.Delay(20); }
                var end = new Point(at.X + 60, RowTop(to) + 34);
                for (var i = 1; i <= 12; i++) { DragTo(new Point(at.X + (end.X - at.X) * i / 12, at.Y + (end.Y - at.Y) * i / 12)); await Task.Delay(16); }
                Log.Info($"FILTER check: over {RowAt(end)?.Shelf.ToString() ?? "nothing"}");
                if (word == "hold") break;
                var row = RowAt(end);
                var moved = _dragged!;
                EndDrag();
                if (row != null) await PutAsync(moved, row.Shelf);
                break;
            }
            case "gear":
            {
                var parts = value.Split('/');
                var g = _gear.First(r => r.Name == parts[0]);
                var cell = g.Cells.First(c => c.Rarity == parts[1]);
                await SetGearAsync([g.Item], cell.Rarity, int.Parse(parts[2]) is >= 0 and var n ? n : null);
                break;
            }
            case "press":
            {
                // A press on a bar at a share of its width (0 to 1), through the bar's own hit test; "All" is the line above the table.
                var parts = value.Split('/');
                var cell = parts[0] == "All" ? Bars().First(b => b.Rarity == parts[1]).Bar.Cell! : _gear.First(r => r.Name == parts[0]).Cells.First(c => c.Rarity == parts[1]);
                var bar = Under(this).OfType<GearBar>().First(b => ReferenceEquals(b.Cell, cell));
                var step = bar.StepAt(new Point(bar.ActualWidth * double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture), 10));
                Log.Info($"FILTER check: the bar is {bar.ActualWidth:0} wide; the press is {(step is { } s ? cell.Steps[s].Label + " (step " + s + ")" : "none")}");
                await SetGearAsync(cell.Items, cell.Rarity, step);
                break;
            }
            case "lowerbases": await SetBorders($"lower bases {value}", Editor.Borders with { LowerBasesBelow = value == "off" ? null : int.Parse(value) }); break;
            case "weaponbases": await SetBorders($"weapon bases {value}", Editor.Borders with { WeaponBasesBelow = value == "off" ? null : int.Parse(value) }); break;
            case "borders": await SetBorders(value, value == "off" ? Editor.Borders with { On = false } : value == "on" ? Editor.Borders with { On = true } : Editor.Borders.With(int.Parse(value.Split('/')[0]), value.Split('/')[1])); break;
            case "labels":
            {
                // "size,smallest pile in maps,in the campaign", a "-" for the filter's own (round 71).
                var p = value.Split(',');
                await SetLabels($"labels {value}", new FilterLabels { Size = int.Parse(p[0]), GoldMaps = p[1] == "-" ? null : int.Parse(p[1]), GoldCampaign = p[2] == "-" ? null : int.Parse(p[2]) });
                break;
            }
            case "look": OpenLook(_kind, Rarity, Enum.Parse<FilterShelf>(value)); break;
            // Round 139: louder (the button over the brackets), unlouder=Grand (a louder bracket's bin).
            case "louder": LouderAdd_Click(this, new RoutedEventArgs()); await Task.Delay(300); Log.Info($"FILTER check: louder brackets on {_kind}: {string.Join(", ", Editor.LouderOf(_kind))}; the button {(LouderAdd.Visibility == Visibility.Visible ? $"says \"{LouderAdd.Content}\"" : "is not shown")}"); break;
            case "unlouder":
                if (_rows.FirstOrDefault(r => r.Shelf == Enum.Parse<FilterShelf>(value)) is { } bin) LouderRemove_Click(new Button { DataContext = bin }, new RoutedEventArgs());
                await Task.Delay(300);
                Log.Info($"FILTER check: louder brackets on {_kind}: {string.Join(", ", Editor.LouderOf(_kind))}; the page says \"{AskWords.Text}\"");
                break;
            case "sound": await PlayAsync($"{value} 300"); await SetLook($"sound {value}", FilterStyles.Sound(int.Parse(value), null, 300)); break;
            case "set": await SetLook(value, new() { [value.Split(' ')[0]] = value[(value.IndexOf(' ') + 1)..] }); break;
            case "scroll": await Task.Delay(50); LookSide.ScrollToVerticalOffset(double.Parse(value)); ItemSide.ScrollToVerticalOffset(double.Parse(value)); break;
            case "down": ShelfScroll.ScrollToVerticalOffset(double.Parse(value)); GearScroll.ScrollToVerticalOffset(double.Parse(value)); break;
            case "colour":
                // Pop-ups are windows of their own, which a picture of this window does not show: the picker is laid in the panel instead.
                LookPanel.Children.Insert(2, new ColourPick(System.Windows.Media.Color.FromRgb(220, 120, 40), Used()) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) });
                break;
            case "picker": OpenPicker(Enum.Parse<FilterShelf>(value)); break;
            case "tick": foreach (var r in _pickRows.Where(r => value.Split(',').Contains(r.Name))) r.Picked = true; CountPicks(); break;
            case "add": PickDone_Click(this, new RoutedEventArgs()); await Task.Delay(300); break;
            case "place-new": PlaceNew_Click(this, new RoutedEventArgs()); await Task.Delay(300); break;
            case "yes": await Editor.ApplyProposalAsync(); break;
            case "undo": await Editor.UndoAsync(); break;
            case "save": await SaveAsync(); break;
            case "saves":
            {
                // Save pressed while the filter is still being made, and pressed again each time the button can be pressed before that save is done (12-19 10:52:44:
                // three saves at once, the last two "Not saved: Could not find file ...saving.tmp"). Its value is a step that makes a change first, as "saves=eye:Good".
                if (value.Split(':', 2) is [var w, var v]) await StepAsync(w, v);
                var presses = new List<Task> { SaveAsync() };
                for (var i = 0; i < 600 && !presses[0].IsCompleted && presses.Count < 5; i++)
                {
                    await Task.Delay(50);
                    if (!presses[0].IsCompleted && SaveButton.IsEnabled) presses.Add(SaveAsync());
                    else if (!presses[0].IsCompleted && i % 20 == 0) Log.Info($"FILTER check: {i * 50} ms into the save, the button is off; the page says: {AskWords.Text}");
                }
                await Task.WhenAll(presses);
                Log.Info($"FILTER check: Save pressed {presses.Count} time(s) before the first save was done; the page says: {AskWords.Text}; saving.tmp left: {System.IO.File.Exists(Paths.Data("filters", "saving.tmp"))}");
                break;
            }
            case "without": await SaveAsync(without: true); break;
            case "say": Say(value); break;
            case "tool":
                var at0 = value.IndexOf(' ');
                Log.Info($"FILTER tool: {(at0 < 0 ? value : value[..at0])} -> {await ToolForCheck!(at0 < 0 ? value : value[..at0], at0 < 0 ? "{}" : value[(at0 + 1)..])}");
                break;
            case "ask": Say(await _host!.AskAsync(value, OnScreen())); Log.Info("FILTER asked: " + value + " -> " + AskWords.Text); break;
            case "standout":
            {
                // As "colour": a pop-up is a window of its own, so its list is laid in the panel for the picture.
                var parts = value.Split('/');
                var g = _gear.First(r => r.Name == parts[0]);
                PickGear(g);
                ItemPanel.Children.Insert(0, Brackets(g, parts[1], Editor.WishOf(g.Name, parts[1], _place), () => { }));
                break;
            }
            case "wait": await Task.Delay(int.Parse(value)); break;
            case "bars":
                // Each bar as drawn beside the same bar worked out again from the finished filter (round 68, the tiers that looked as if they jumped).
                foreach (var r in _gear.Where(r => value.Split(',').Contains(r.Name)))
                    foreach (var c in r.Cells)
                    {
                        var direct = FilterGear.Shows(new FilterSim(Editor.Made!), c.Items[0], c.Rarity, _place);
                        var bar = Under(this).OfType<GearBar>().FirstOrDefault(b => ReferenceEquals(b.Cell, c));
                        Log.Info($"FILTER bars: {r.Name} {c.Rarity}: drawn {string.Join(" ", c.Shows)}; made {string.Join(" ", direct)}; set {(Editor.WishOf(r.Name, c.Rarity, _place) is { } w ? $"tier {w.FromTier} level {w.FromLevel}" : "none")}; bar on screen {(bar == null ? "none" : bar.IsLoaded ? "loaded" : "not loaded")}");
                    }
                break;
            case "view": (value == "table" ? ViewTable : ViewBrackets).IsChecked = true; break;
            // The prices bar's button (a check run searches nothing: it only says what the button would search).
            case "prices": Log.Info($"FILTER check: the prices bar says \"{PricesWhen.Text}\", its button \"{PricesButton.Content}\" ({(PricesButton.IsEnabled ? "on" : "off")})"); Prices_Click(this, new RoutedEventArgs()); break;
            case "pop":
            {
                var (name, rarity) = value.Split('/') is [var n, var r] ? (n, r) : (value, null);
                var item = Editor.Items!.ByName.GetValueOrDefault(name) ?? throw new FilterException($"no base named {name}");
                StartPick(item, rarity == null ? null : [rarity]);
                (_popPart, _popOnly) = (null, null);
                // Over the page as the pop-up opens over it: a Popup is a window of its own, which a check never opens (it would show on his screen).
                foreach (var old in Page.Children.OfType<FrameworkElement>().Where(c => c.Tag as string == "check-pop").ToList()) Page.Children.Remove(old);
                var body = BasePopBody();
                body.Tag = "check-pop";
                (body.HorizontalAlignment, body.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
                Grid.SetColumnSpan(body, 99);
                Grid.SetRowSpan(body, 99);
                Panel.SetZIndex(body, 100);
                Page.Children.Add(body);
                Log.Info($"FILTER check: pop-up of {name}: {PartSentence(item, _pick)}");
                break;
            }
            // The pop-up as a right-click on a part's tile opens it: poptile=<base>/<level|->/<tier|->.
            case "poptile":
            {
                var bits = value.Split('/');
                if (bits.Length < 3) throw new FilterException("poptile=<base>/<level|->/<tier|->");
                var item = Editor.Items!.ByName.GetValueOrDefault(bits[0]) ?? throw new FilterException($"no base named {bits[0]}");
                int? Num(string s) => s == "-" ? null : int.Parse(s);
                var only = GearRarities(item).Where(r => Editor.PartsOf(item.Name, r, _place).Any(p => p.FromLevel == Num(bits[1]) && p.FromTier == Num(bits[2]))).ToList();
                if (only.Count == 0) throw new FilterException($"{item.Name} has no part {bits[1]}/{bits[2]}");
                StartPick(item, only);
                (_popPart, _popOnly) = (new FilterPart(Num(bits[1]), Num(bits[2]), FilterShelf.AsIs), only);
                CheckPop();
                Log.Info($"FILTER check: pop-up of {item.Name}'s tile {_popPart.Short} ({string.Join(",", only)})");
                break;
            }
            // A button of the pop-up drawn by pop or poptile, by its tag ("delete-tile-part", "delete-part Magic/81/4"): clicked as his click does, then drawn again.
            case "popclick":
            {
                var pop = Page.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.Tag as string == "check-pop") ?? throw new FilterException("no pop-up drawn");
                var button = Under(pop).OfType<Button>().FirstOrDefault(b => b.Tag as string == value) ?? throw new FilterException($"no button {value} in the pop-up");
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(300);
                await Editor.WaitAsync();
                _popItem = Editor.Items!.ByName[_popItem!.Name];
                CheckPop();
                Log.Info($"FILTER check: clicked {value}; {_popItem.Name}: {string.Join("; ", Editor.Plan.Wishes.Where(w => w.Item == _popItem.Name && w.Place == _place).Select(w => w.ToString()))}");
                break;
            }
            case "part" or "unpart":
            {
                var bits = value.Split('/');
                if (bits.Length < (word == "part" ? 5 : 4)) throw new FilterException("part=<base>/<rarities>/<level|->/<tier|->/<bracket> or unpart=<base>/<rarity>/<level|->/<tier|->");
                var item = Editor.Items!.ByName.GetValueOrDefault(bits[0]) ?? throw new FilterException($"no base named {bits[0]}");
                int? Num(string s) => s == "-" ? null : int.Parse(s);
                if (word == "part")
                {
                    StartPick(item, bits[1].Split(','));
                    (_pick.Level, _pick.Tier, _pick.Shelf) = (Num(bits[2]), Num(bits[3]), Enum.Parse<FilterShelf>(bits[4]));
                    Log.Info($"FILTER check: {PartSentence(item, _pick)}");
                    await SplitOutAsync(item);
                }
                else
                {
                    var part = Editor.PartsOf(item.Name, bits[1], _place).FirstOrDefault(p => p.FromLevel == Num(bits[2]) && p.FromTier == Num(bits[3])) ?? throw new FilterException($"{bits[1]} {item.Name} has no such part");
                    await RemovePartAsync(item, bits[1], part);
                }
                await Editor.WaitAsync();
                Log.Info($"FILTER check: {item.Name}: {string.Join("; ", Editor.Plan.Wishes.Where(w => w.Item == item.Name && w.Place == _place).Select(w => w.ToString()))}");
                break;
            }
            case "floor":
            {
                var (name, level) = value.Split('/') is [var n, var l] ? (n, l) : throw new FilterException("floor=<base>/<level|-> or floor=all/<level|->");
                var rows = name == "all" ? _gear : _gear.Where(r => r.Name == name).ToList();
                if (rows.Count == 0) throw new FilterException($"no base named {name} in the table");
                await SetFloorAsync(rows, level == "-" ? null : int.Parse(level), name == "all");
                await Editor.WaitAsync();
                Log.Info($"FILTER check: floors {string.Join("; ", rows.Take(6).Select(r => $"{r.Name} \"{r.Floor}\" ({r.PartsLine})"))}");
                break;
            }
            case "put":
            {
                var (what, to) = value.Split('>') is [var x, var y] ? (x, Enum.Parse<FilterShelf>(y)) : throw new FilterException("put=<base>[/<part>]>Good");
                var (name, which) = what.Split('/') is [var n, var h] ? (n, h) : (what, null);
                var tile = Tiles(name).OfType<BaseTile>().FirstOrDefault(t => which == null ? t.Part == null && t.SplitAt == null
                    : which is "upper" or "lower" ? t.SplitAt != null && t.Upper == (which == "upper") : t.Part?.Short == which) ?? throw new FilterException($"no tile {what} on screen");
                await PutAsync([tile], to);
                await Editor.WaitAsync();
                Log.Info($"FILTER check: {name}: {string.Join("; ", Editor.Plan.Wishes.Where(w => w.Item == name && w.Place == _place).Select(w => w.ToString()))}");
                break;
            }
            default: throw new FilterException($"no step \"{word}\"");
        }
    }

    IEnumerable<LootTile> Tiles(string names) => _rows.SelectMany(r => r.Tiles).Where(t => names.Split(',').Contains(t.Name));
    Point Center(LootTile t) => FrameOf(t) is { } f ? f.TranslatePoint(new Point(f.ActualWidth / 2, f.ActualHeight / 2), Page) : new Point(600, 400);
    FrameworkElement? FrameOf(LootTile t) => Under(Shelves).FirstOrDefault(e => ReferenceEquals(e.DataContext, t) && e is Border);
    double RowTop(FilterShelf shelf) => Shelves.ItemContainerGenerator.ContainerFromItem(_rows.First(r => r.Shelf == shelf)) is FrameworkElement f ? f.TranslatePoint(new Point(0, 0), Page).Y : 300;

    /// <summary>Draws the pop-up over the page, as it opens over it (a check never opens a Popup: it is a window of its own and would show on his screen).</summary>
    void CheckPop()
    {
        foreach (var old in Page.Children.OfType<FrameworkElement>().Where(c => c.Tag as string == "check-pop").ToList()) Page.Children.Remove(old);
        var body = BasePopBody();
        body.Tag = "check-pop";
        (body.HorizontalAlignment, body.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        Grid.SetColumnSpan(body, 99);
        Grid.SetRowSpan(body, 99);
        Panel.SetZIndex(body, 100);
        Page.Children.Add(body);
    }

    static IEnumerable<FrameworkElement> Under(DependencyObject at)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
            if (c is FrameworkElement f) yield return f;
            foreach (var x in Under(c)) yield return x;
        }
    }
}
