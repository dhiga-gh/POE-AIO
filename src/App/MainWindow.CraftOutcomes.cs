using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// The Crafting bases page's Outcomes card (round 51): the currency every try uses on top, then the best, middle and worst case side by side, each line
/// with the currency that makes it and its chance. Dillon 12-15 17:45 UTC: "when you're setting up your outcomes, you select your currency on top that
/// you're going to use, and then as like a general across all three, like the best case, middle case, and worst case, and then individually in like the
/// actual results, you can add more currency in there." / "I want you to say what currency you're using to get this modifier." T133 (21:54): "yeah lets
/// merge it t133" - the right-hand "Crafting ingredients" panel is gone, all it had is in the strip on top. The numbers are CraftOdds' (src/Core/Bases).
/// CLAUDE'S READING (not his words): the currencies on top are what every try uses; a line's own currency is spent only on the way to that case.
/// </summary>
public partial class MainWindow
{
    // ------------------------------------------------------------------ the odds, worked out off the window's thread

    /// <summary>The outcomes' odds by what they were worked out from (OddsKey); emptied when the exchange's prices, the game's modifiers or the weights change.</summary>
    readonly Dictionary<string, CaseOdds> _caseOdds = [];
    (object? Rates, object? Mods, object? Weights) _caseOddsOf;
    readonly HashSet<string> _caseOddsAsked = [];

    double? BaseEx(CraftingBase b) => _baseResults.GetValueOrDefault(SearchKey(b))?.Ex;

    static string OddsKey(CraftingBase b, CraftOutcome o, double? baseEx) => JsonSerializer.Serialize(
        new { b.BaseType, b.ItemClass, b.Attributes, b.Rarity, b.MinItemLevel, b.Join, b.Affixes, b.CountBasePrice, b.Attempt, Outcome = o, baseEx }, ConfigStore.Options);

    /// <summary>The outcome's odds when they are worked out, else null (NeedOdds works them out).</summary>
    CaseOdds? OddsOf(CraftingBase b, CraftOutcome o, double? baseEx)
    {
        (object? Rates, object? Mods, object? Weights) now = (_e.Rates, GameMods.Current, ModWeights.Current);
        if (!ReferenceEquals(now.Rates, _caseOddsOf.Rates) || !ReferenceEquals(now.Mods, _caseOddsOf.Mods) || !ReferenceEquals(now.Weights, _caseOddsOf.Weights) || _caseOdds.Count > 4000)
        {
            _caseOdds.Clear();
            _caseOddsAsked.Clear();
            _caseOddsOf = now;
        }
        return _caseOdds.GetValueOrDefault(OddsKey(b, o, baseEx));
    }

    /// <summary>The odds these outcomes still need, worked out off the window's thread (a case is 1 to 120 ms); `arrived` runs on the window's thread once
    /// they are in, only when there was something to work out.</summary>
    async void NeedOdds(IEnumerable<(CraftingBase Base, CraftOutcome Outcome)> of, Action arrived)
    {
        var missing = new List<(string Key, CraftingBase Base, CraftOutcome Outcome, double? BaseEx)>();
        foreach (var (b, o) in of)
        {
            var baseEx = BaseEx(b);
            if (OddsOf(b, o, baseEx) is not null) continue;
            var key = OddsKey(b, o, baseEx);
            if (_caseOddsAsked.Add(key)) missing.Add((key, CloneForOdds(b), CloneOutcome(o), baseEx));
        }
        if (missing.Count == 0) return;
        var rates = _e.Rates;
        var source = _caseOddsOf;
        try
        {
            var made = await Task.Run(() =>
            {
                CraftOdds.Warm();
                return missing.Select(x => (x.Key, Odds: CraftOdds.Work(x.Base, x.Outcome, x.BaseEx, rates))).ToList();
            });
            if (!Equals(source, _caseOddsOf)) return; // prices or modifiers changed meanwhile: the redraw that came with them asks again
            foreach (var (key, odds) in made) _caseOdds[key] = odds;
            arrived();
        }
        catch (Exception ex)
        {
            Log.Warn($"Crafting bases: the odds were not worked out ({ex.GetType().Name}: {ex.Message.TrimEnd('.')}).");
        }
    }

    /// <summary>A copy of what the odds read of a base (its lines, its try), so the page can change the base while they are worked out.</summary>
    static CraftingBase CloneForOdds(CraftingBase b) => new()
    {
        Name = b.Name, BaseType = b.BaseType, ItemClass = b.ItemClass, Attributes = b.Attributes, Rarity = b.Rarity, MinItemLevel = b.MinItemLevel, MinSockets = b.MinSockets, Join = b.Join,
        CountBasePrice = b.CountBasePrice, Affixes = b.Affixes.Select(CloneAffix).ToList(), Attempt = CloneItems(b.Attempt) ?? [],
    };

    static List<CraftingBase.AttemptItem>? CloneItems(List<CraftingBase.AttemptItem>? items) =>
        items?.Select(a => new CraftingBase.AttemptItem { Name = a.Name, Count = a.Count }).ToList();

    /// <summary>What a case costs when a try makes it: every try's currency and the base (total), plus what only this case uses.</summary>
    static AttemptTotal WithOwn(AttemptTotal total, CaseOdds? odds) =>
        odds is null || odds.Own.Count == 0 ? total : total with { Ex = total.Ex + odds.OwnEx, Lines = [.. total.Lines, .. odds.Own] };

    // ------------------------------------------------------------------ words

    /// <summary>A chance as a chip says it: "0.89% · 1 in 113".</summary>
    static string ChanceWords(double chance) =>
        chance >= 0.9995 ? "certain" : chance <= 0 ? "cannot be made" : $"{CraftOdds.Percent(chance)} · {CraftOdds.OneIn(1 / chance)}";

    /// <summary>The case's chance in words, and whether it is a number (bright), a "cannot" (red) or still missing something (faint).</summary>
    (string Words, Brush Colour) CaseChance(CaseOdds? odds)
    {
        if (odds is null) return ("odds ...", CraftRes("OnSurfaceFaint"));
        if (odds.Chance is { } c) return (ChanceWords(c), c <= 0 ? CraftRes("VerdictWorse") : CraftRes("OnSurface"));
        if (odds.Lines.Any(l => l.Chance is 0)) return ("cannot be made", CraftRes("VerdictWorse"));
        var missing = odds.Lines.Count(l => l.Source == LineSource.NotSaid && l.Why == "No currency picked yet");
        if (missing > 0) return ($"{missing} line{(missing == 1 ? "" : "s")} need{(missing == 1 ? "s" : "")} a currency", CraftRes("OnSurfaceMuted"));
        return (odds.Known is > 0 and < 0.9995 and { } known ? $"at most {CraftOdds.Percent(known)}" : "odds not known", CraftRes("OnSurfaceMuted"));
    }

    /// <summary>How the case's chance came about: its steps in order, what is not known and why, what the numbers rest on, and poe2db's credit.</summary>
    static string OddsTip(CaseOdds? odds, CraftOutcome o)
    {
        if (odds is null) return "Being worked out ...";
        string Words(int index) => LineWords(odds, o, index);
        var s = new List<string> { odds.Chance is { } c ? $"The chance that one try makes every line: {ChanceWords(c)}" : "The chance that one try makes every line is not known yet." };
        if (odds.Steps.Count > 0)
        {
            s.Add("");
            s.Add("Step by step, each with the ones before it made:");
            s.AddRange(odds.Steps.Select((step, i) =>
                $"{i + 1}. {string.Join(" + ", step.Uses)}{(step.Times > 1 ? $", up to {step.Times} times" : "")}: {StepWords(odds, o, step)}{(step.Lines.Count > 0 ? " - " + CraftOdds.Percent(step.Chance) : "")}"));
        }
        var whys = odds.Lines.Select((l, i) => (l, i)).Where(x => x.l.Why.Length > 0).Select(x => $"- {Words(x.i)}: {x.l.Why}").Distinct().ToList();
        if (whys.Count > 0 && odds.Notes.Count(n => whys.All(w => w.EndsWith(n, StringComparison.Ordinal))) == 0) s.AddRange(["", .. whys]);
        if (odds.Notes.Count > 0) s.AddRange(["", .. odds.Notes.Select(n => "- " + n)]);
        s.AddRange(["", ModWeights.Credit]);
        return string.Join("\n", s);
    }

    /// <summary>One of the case's modifiers in words, by its place in the odds' lines (a hybrid's lines together).</summary>
    static string LineWords(CaseOdds odds, CraftOutcome o, int index) => index < odds.Lines.Count
        ? string.Join(" / ", o.Affixes.Skip(odds.Lines[index].Index).Take(odds.Lines[index].Count).Select(a => CraftShown(a.Text))) : "";

    /// <summary>What a step does: the lines it makes, or - for a currency no line names - the random modifier it puts on the item.</summary>
    static string StepWords(CaseOdds odds, CraftOutcome o, StepOdds step) => step.Lines.Count > 0
        ? string.Join(" and ", step.Lines.Select(i => LineWords(odds, o, i)))
        : CraftCurrencies.Of(step.Uses[0]).Does switch
        {
            CraftDoes.Alchemy => "makes it Rare with 4 random modifiers",
            CraftDoes.ToMagic => "makes it Magic, with a random modifier",
            CraftDoes.MagicToRare => "makes it Rare, with a random modifier",
            CraftDoes.AddToMagic or CraftDoes.AddToRare => step.Times > 1 ? $"adds {step.Times} random modifiers" : "adds a random modifier",
            CraftDoes.Desecrate => "desecrates it: a modifier picked from three at the Well of Souls",
            _ => "puts its own modifier on it",
        } + (step.Kind == StepKind.Added ? " (added by the app)" : "");

    /// <summary>A currency's small picture (with its II or III); its name in small words when the game has none.</summary>
    FrameworkElement CurrencyPicture(string name, double size, double numeral = 8)
    {
        var picture = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        var host = new Grid { VerticalAlignment = VerticalAlignment.Center, ToolTip = name };
        host.Children.Add(WithNumeral(picture, name, numeral));
        ShowGameArt(EquipmentBases.ArtFor(name), p => picture.Source = p, none: () =>
        {
            host.Children.Clear();
            host.Children.Add(new TextBlock { Text = name, FontSize = 10, MaxWidth = 110, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center });
        });
        return host;
    }

    // ------------------------------------------------------------------ what every try uses (on top of the three cases)

    /// <summary>The strip's parts that change with the base selected.</summary>
    readonly Border _attemptButtons = new();
    readonly TextBox _attemptSearch = new();
    readonly ListBox _attemptFound = new() { MaxHeight = 300 };
    readonly Popup _attemptPopup = new() { Placement = PlacementMode.Bottom, StaysOpen = true, AllowsTransparency = true, VerticalOffset = 4 };
    readonly WrapPanel _attemptLines = new() { Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel _attemptTotal = new();
    readonly TextBlock _attemptHint = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 0, 0, 8) };

    /// <summary>The strip laid out once; ShowAttempt fills the parts that change.
    /// CLAUDE-CHOICE(try-strip): all the old panel had, in one strip across the Outcomes card - the currency tiles in one row, the search over every item the
    /// exchange prices over them, what a try uses as chips under them, the try's total on the right | IMPLIES: nothing scrolls inside it; on a narrow
    /// window the tiles and the chips take a second row and the cases get less height.</summary>
    void BuildTryStrip()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        grid.Children.Add(left);

        var head = new DockPanel { Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(new TextBlock
        {
            Text = "Outcomes", Style = (Style)FindResource("TitleSmText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-2, 0, 20, 0),
            ToolTip = "What you would make from this base in the best, middle and worst case: each priced by a trade search of its own (Search prices it now), each line with the " +
                      "currency that makes it and its chance.",
        });
        head.Children.Add(new TextBlock
        {
            Text = "EVERY TRY USES", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "What one try on the base selected uses, whatever it turns into: it counts in all three cases. A case's own currency goes on its lines below. " +
                      "Prices are the Currency Exchange's (hourly). It is saved with the base in crafting-bases.json.",
        });
        head.Children.Add(new TextBlock
        {
            Text = "counts in all three cases - click a currency to add one", FontSize = 11, Foreground = CraftRes("OnSurfaceFaint"), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        left.Children.Add(top);

        // The search box with its words in it while it is empty; its matches drop down under it.
        var placeholder = new TextBlock
        {
            Foreground = CraftRes("OnSurfaceFaint"), FontSize = 12, Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        placeholder.Inlines.Add(new System.Windows.Documents.Run("") { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11 });
        placeholder.Inlines.Add(new System.Windows.Documents.Run("   or find an essence, omen, bone ..."));
        _attemptSearch.MinHeight = 32;
        _attemptSearch.Padding = new Thickness(14, 4, 14, 4);
        _attemptSearch.ToolTip = "Any item the exchange prices: words in its name (every word must be in it). Enter or a click adds one.";
        var search = new Grid { Width = 330, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _attemptSearch, placeholder, _attemptPopup } };
        _attemptFound.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _attemptFound.Background = Brushes.Transparent;
        _attemptFound.BorderThickness = new Thickness(0);
        _attemptPopup.PlacementTarget = _attemptSearch;
        // T166 (his pick A: "the small pop-ups and the overlays fade in and out"): the matches open and close on the shared timings, in place of WPF's own
        // Fade (its own length, never stopped in Performance mode); the Border below has its own opaque Surface fill.
        Theme.Motion.SetPopupFade(_attemptPopup, true);
        _attemptPopup.Child = new Border
        {
            Background = CraftRes("Surface"), BorderBrush = CraftRes("OutlineStrong"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"),
            Padding = new Thickness(4), Width = 360, Child = _attemptFound,
        };
        DockPanel.SetDock(search, Dock.Right);
        top.Children.Add(search);
        top.Children.Add(head);
        left.Children.Add(_attemptButtons);
        left.Children.Add(_attemptLines);
        // poe2db's credit (its licence asks for it) where the odds are, under the total.
        var credit = Text(ModWeights.Credit, 9, CraftRes("OnSurfaceFaint"), margin: new Thickness(2, 6, 0, 0));
        credit.TextWrapping = TextWrapping.Wrap;
        credit.TextAlignment = TextAlignment.Right;
        credit.ToolTip = "The odds are worked out from poe2db's estimates of how often each modifier rolls; the game does not say its weights.";

        var total = new Border { Style = (Style)FindResource("Section"), Padding = new Thickness(18, 10, 18, 10), VerticalAlignment = VerticalAlignment.Top, Child = _attemptTotal };
        var side = new StackPanel { Children = { total, credit } };
        Grid.SetColumn(side, 1);
        grid.Children.Add(side);

        // What a change said, one line under the strip; gone when empty.
        var hintStyle = new Style(typeof(TextBlock));
        hintStyle.Triggers.Add(new Trigger { Property = TextBlock.TextProperty, Value = "", Setters = { new Setter(VisibilityProperty, Visibility.Collapsed) } });
        _attemptHint.Style = hintStyle;
        _attemptHint.Foreground = Muted();
        TryHost.Child = new StackPanel { Children = { grid, _attemptHint } };

        void Look(bool open) => _attemptPopup.IsOpen = open && _attemptFound.Items.Count > 0 && _attemptSearch.IsVisible;
        _attemptSearch.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _attemptSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            FillAttemptSearch();
            Look(_attemptSearch.Text.Trim().Length > 0);
        };
        _attemptSearch.KeyDown += (_, a) =>
        {
            if (a.Key == Key.Escape) _attemptSearch.Text = "";
            if (a.Key != Key.Enter) return;
            if (_attemptFound.SelectedItem is null && _attemptFound.Items.Count > 0) _attemptFound.SelectedIndex = 0;
            if (_attemptFound.SelectedItem is ListBoxItem { Tag: string name }) AddToAttempt(name);
        };
        _attemptSearch.GotKeyboardFocus += (_, _) => Look(_attemptSearch.Text.Trim().Length > 0);
        _attemptSearch.LostKeyboardFocus += (_, a) =>
        {
            if (a.NewFocus is not DependencyObject to || !_attemptFound.IsAncestorOf(to)) Look(false);
        };
        _attemptSearch.IsVisibleChanged += (_, _) => Look(false);
        Deactivated += (_, _) => Look(false);
        FillAttemptSearch();
    }

    /// <summary>The search's matches: every item the exchange prices whose name holds every word typed.</summary>
    void FillAttemptSearch()
    {
        if (!_craftingBuilt) return;
        _attemptFound.Items.Clear();
        foreach (var r in ExchangeItems(_attemptSearch.Text, 60))
        {
            var row = new ListBoxItem { Content = ExchangeItemWords(r), Tag = r.Name, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand };
            // CLAUDE-CHOICE(search-click-adds): one click on a match adds one, as a click on a tile does; the list stays open for the next | IMPLIES: the old
            // "Add one" button and the double click are gone.
            row.PreviewMouseLeftButtonUp += (_, a) =>
            {
                a.Handled = true;
                AddToAttempt(r.Name);
                _attemptSearch.Focus();
            };
            _attemptFound.Items.Add(row);
        }
    }

    /// <summary>Items the exchange prices, by words in their names.
    /// CLAUDE-CHOICE(attempt-search-60): the first 60 matches by name; an item named only by its internal id is not offered.</summary>
    List<Pricing.Rate> ExchangeItems(string typed, int most)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? [] : _e.Rates.All.Values
            .Where(r => r.Name != r.Id && words.All(w => r.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(r => r.Name).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Take(most).ToList();
    }

    DockPanel ExchangeItemWords(Pricing.Rate r)
    {
        var price = Text(_e.Format(r.Ex), 12, CurrencyBrush(r.Ex), FontWeights.Medium, new Thickness(10, 0, 0, 0));
        price.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(price, Dock.Right);
        var picture = CurrencyPicture(r.Name, 20);
        picture.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(picture, Dock.Left);
        return new DockPanel { Children = { price, picture, new TextBlock { Text = r.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } };
    }

    /// <summary>The currency tiles: a square per crafting currency the exchange prices, each its own picture, name and price on hover.
    /// His 12-06 03:26: "you can click like, oh, I'm going to have to use a null and a perfect augmentation".</summary>
    WrapPanel CurrencyTiles(double size, Action<string> click, string tip)
    {
        // CLAUDE-CHOICE(tile-no-picture-name): a currency the game has no picture for (or whose picture cannot be read) shows its name in small words
        // in its tile instead | IMPLIES: a tile is never left blank for good; the frame is empty only while its picture is on its way.
        var tiles = new WrapPanel { Margin = new Thickness(-2, 0, 0, 0) };
        var tileStyle = (Style)TryHost.FindResource("CraftTile");
        foreach (var name in AttemptCost.Common)
        {
            if (AttemptCost.EachEx(_e.Rates, name) is not { } each) continue;
            var tile = new Button { Style = tileStyle, Width = size, Height = size, Padding = new Thickness(4), Margin = new Thickness(2), ToolTip = $"{name}: {_e.Format(each)} each - {tip}" };
            var picture = new Image { Width = size - 12, Height = size - 12, Stretch = Stretch.Uniform };
            tile.Content = WithNumeral(picture, name, 9); // TM7: II on a Greater one, III on a Perfect one
            // The image is this tile's own (a redraw makes new tiles), so a picture arriving late lands only in the tile that asked.
            ShowGameArt(EquipmentBases.ArtFor(name), p => picture.Source = p, none: () => tile.Content = new TextBlock
            {
                Text = name, FontSize = 8, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Muted(), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            tile.Click += (_, _) => click(name);
            tiles.Children.Add(tile);
        }
        return tiles;
    }

    /// <summary>One currency used, as a chip: its picture, "1 ×", its name, its price, − and + and ✕.</summary>
    Border UsedChip(AttemptLine line, Action<int> change)
    {
        var name = line.Name;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var picture = CurrencyPicture(name, 22);
        picture.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(picture);
        var words = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        words.Inlines.Add(new System.Windows.Documents.Run($"{line.Count} × ") { Foreground = CraftRes("OnSurfaceMuted") });
        words.Inlines.Add(new System.Windows.Documents.Run(name) { Foreground = line.EachEx is null ? CraftRes("VerdictWorse") : CraftRes("OnSurface"), FontWeight = FontWeights.Medium });
        row.Children.Add(words);
        var price = Text(line.EachEx is { } each ? _e.Format(each) : "no price", 12, line.EachEx is { } of ? CurrencyBrush(of) : CraftRes("VerdictWorse"), FontWeights.Medium,
            new Thickness(8, 0, 4, 0));
        price.VerticalAlignment = VerticalAlignment.Center;
        price.ToolTip = line.TotalEx is { } lineEx ? $"{line.Count} x {_e.Format(line.EachEx ?? 0)} = {_e.Format(lineEx)}" : "No price on the exchange - left out of the total.";
        row.Children.Add(price);
        Button Step(string content, string tip, int delta)
        {
            var step = new Button
            {
                Content = content, ToolTip = tip, Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0), FontSize = 12,
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
            };
            step.Click += (_, _) => change(delta);
            return step;
        }
        row.Children.Add(Step("−", "One fewer", -1));
        row.Children.Add(Step("+", "One more", +1));
        var remove = CraftRemoveButton("Take it out", () => change(0), 22);
        remove.Margin = new Thickness(2, 0, 0, 0);
        row.Children.Add(remove);
        return new Border { Style = (Style)FindResource("Bubble"), Padding = new Thickness(8, 4, 5, 4), Margin = new Thickness(0, 0, 6, 6), Child = row };
    }

    /// <summary>The strip and the three cases for the base selected in the list.</summary>
    void ShowAttempt()
    {
        if (!_craftingBuilt) return;
        _attemptButtons.Child = null;
        _attemptLines.Children.Clear();
        _attemptTotal.Children.Clear();
        _outcomesPanel.Children.Clear();
        if (BasesGrid.SelectedItem is not BaseRow row)
        {
            TryHost.Visibility = Visibility.Collapsed;
            OutcomesHead.Visibility = Visibility.Visible;
            // The message across the whole outcomes card, in place of the three case columns (a UniformGrid ignores a child's ColumnSpan, so in it the
            // message was squeezed into a third - review U2 finding 4).
            OutcomesHost.Child = Text("Select a base in the list: what every try on it uses, and its best, middle and worst case with their odds, show here.", 13, Muted());
            return;
        }
        TryHost.Visibility = Visibility.Visible;
        OutcomesHead.Visibility = Visibility.Collapsed;
        if (OutcomesHost.Child != _outcomesPanel) OutcomesHost.Child = _outcomesPanel;
        Theme.Motion.Reveal(_outcomesPanel, "crafting outcomes", SearchKey(row.Base)); // UAN6: another base's cases grow and fade in
        var b = row.Base;
        var result = _baseResults.GetValueOrDefault(SearchKey(b));
        var total = AttemptCost.Work(b, result?.Ex, _e.Rates);

        var tiles = CurrencyTiles(38, AddToAttempt, "a click adds one to every try");
        _attemptButtons.Child = tiles.Children.Count > 0 ? tiles : Text("The exchange's prices are not in yet (they load at start, then hourly).", 12, Muted());
        if (total.Lines.Count == 0)
            _attemptLines.Children.Add(Text("Nothing yet: click a currency above, or find an item. Currency only one case uses goes on that case's lines below.", 12, Muted(), margin: new Thickness(2, 4, 0, 10)));
        foreach (var line in total.Lines) _attemptLines.Children.Add(UsedChip(line, delta => ChangeAttemptLine(row, line.Name, delta)));

        ShowTryTotal(row, total, result);
        ShowOutcomes(row, total);
    }

    /// <summary>One try's total on the strip's right: the big figure, the other two currencies, the items and the base with its tick.</summary>
    void ShowTryTotal(BaseRow row, AttemptTotal total, BaseResult? result)
    {
        var b = row.Base;
        // His "you can figure out what the total price is in exalts, chaos, or divines": the big figure in the currency "Prices in" chose (his 12-06
        // 07:21 "for like the whole tool"), the other two beside it (OtherCurrencies); then the base (04).
        var top = new DockPanel();
        var others = Text(string.Join("\n", OtherCurrencies(total.Ex).Split("   ·   ")), 12, Muted());
        others.TextAlignment = TextAlignment.Right;
        others.VerticalAlignment = VerticalAlignment.Bottom;
        others.Margin = new Thickness(12, 0, 0, 2);
        DockPanel.SetDock(others, Dock.Right);
        top.Children.Add(others);
        var items = total.Lines.Sum(l => l.TotalEx ?? 0);
        var figure = Text(_e.Format(total.Ex), 24, CurrencyBrush(total.Ex), FontWeights.SemiBold, new Thickness(0));
        figure.ToolTip = $"The {total.Lines.Count} item{(total.Lines.Count == 1 ? "" : "s")} every try uses: {(total.Lines.Count == 0 ? "-" : _e.Format(items))}" +
                         (total.BaseCounted && result?.Ex is { } baseEx ? $"\nThe base: {_e.Format(baseEx)}" : "") +
                         "\nA case's own currency is added on its card below.";
        top.Children.Add(new StackPanel { Children = { Text(total.BaseCounted ? "ONE TRY, WITH THE BASE" : "ONE TRY", 11, Muted(), FontWeights.Medium, new Thickness(0)), figure } });
        _attemptTotal.Children.Add(top);

        // The base's own price, with its tick (his 12-05 23:27: "let's say that's going for like 2 exalts. Then we add up the price of a null").
        var basePrice = result is null ? (_basesPricing.Contains(SearchKey(b)) ? "pricing ..." : "not priced")
            : result.Ex is { } ex ? _e.Format(ex)
            : "no price";
        var what = ItemWords(b);
        var tick = new CheckBox
        {
            IsChecked = b.CountBasePrice, VerticalAlignment = VerticalAlignment.Center,
            Content = new TextBlock { Text = $"the base ({what})", TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Muted(), FontSize = 12 },
            ToolTip = $"Ticked: the base's own price (the cheapest {what} that fits) counts in the total - what buying one costs." +
                      (result is null ? " Not priced yet - Refresh bases." : result.Ex is null ? $" No price: {result.Detail}" : $" Refreshed {result.AtUtc.ToLocalTime():HH:mm}."),
        };
        tick.Click += (_, _) =>
        {
            var on = tick.IsChecked == true;
            ChangeAttempt(row, x => x.CountBasePrice = on);
        };
        var baseValue = Text(basePrice, 12, result?.Ex is null ? CraftRes("OnSurfaceFaint") : CraftRes("OnSurface"), FontWeights.SemiBold, new Thickness(12, 0, 0, 0));
        baseValue.VerticalAlignment = VerticalAlignment.Center;
        OpensSearch(baseValue, result?.SearchId, result?.Detail ?? "");
        DockPanel.SetDock(baseValue, Dock.Right);
        _attemptTotal.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { baseValue, tick } });
        var left = total.Unpriced.Select(l => l.Name).ToList();
        if (total.BaseMissing) left.Insert(0, "the base");
        if (left.Count > 0) _attemptTotal.Children.Add(Text("Left out (no price): " + string.Join(", ", left), 11, VerdictRed, margin: new Thickness(0, 4, 0, 0)));
    }

    // ------------------------------------------------------------------ the three cases

    /// <summary>The outcomes card's three cases side by side (04: best, middle, worst).</summary>
    readonly UniformGrid _outcomesPanel = new() { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };

    static int CaseOrder(string c) => c switch { "best" => 0, "middle" => 1, "worst" => 2, _ => 3 };

    static string CaseTitle(string c) => c switch { "best" => "Best case", "middle" => "Middle case", "worst" => "Worst case", _ => c };

    /// <summary>A signed amount: "+12 ex", "-0.3 ex" (the sign, then the amount formatted as `format` does).</summary>
    static string Signed(double v, Func<double, string> format) => (v < 0 ? "-" : "+") + format(Math.Abs(v));

    /// <summary>
    /// The outcomes, one card per case (Dillon 12-06 04:33: "It'd be multiple results. Realistically, it'd be like a best case scenario, a middle case, and
    /// a worst case scenario, and then we can put them all at pricing, so I can see sort of what would be a good idea to make and what might not be a good
    /// idea to make."): each line with the currency that makes it and its chance, the chance of the whole item, what it sells for, and the difference after
    /// one try and after as many as it takes.
    /// </summary>
    void ShowOutcomes(BaseRow row, AttemptTotal total)
    {
        var b = row.Base;
        var baseEx = BaseEx(b);
        var p = _outcomesPanel.Children;
        foreach (var c in CraftOutcome.Cases)
        {
            var caseName = c;
            var ofCase = b.Outcomes.Select((o, i) => (Outcome: o, Index: i)).Where(x => x.Outcome.Case == c).ToList();
            var card = new DockPanel();
            // The case's title in its verdict colour (04: "▲ Best case" green, "● Middle case" yellow, "▼ Worst case" red); on the right the chance of a
            // lone outcome, or how many the case has.
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            if (ofCase.Count == 1)
            {
                var chip = ChanceChip(OddsOf(b, ofCase[0].Outcome, baseEx), ofCase[0].Outcome);
                DockPanel.SetDock(chip, Dock.Right);
                head.Children.Add(chip);
            }
            else if (ofCase.Count > 1)
            {
                var count = CraftChip($"{ofCase.Count} set");
                count.ToolTip = $"{ofCase.Count} {c} case outcomes for this base, each priced by its own trade search.";
                DockPanel.SetDock(count, Dock.Right);
                head.Children.Add(count);
            }
            var (mark, brush) = c switch
            {
                "best" => ("▲ ", CraftRes("VerdictBetter")),
                "middle" => ("● ", CraftRes("VerdictEven")),
                _ => ("▼ ", CraftRes("VerdictWorse")),
            };
            var title = Text(mark + CaseTitle(c), 13, brush, FontWeights.SemiBold);
            title.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(title, Dock.Left);
            head.Children.Add(title);
            if (ofCase.Count == 1)
            {
                var item = ItemName(b, ofCase[0].Outcome);
                item.Margin = new Thickness(10, 1, 8, 0);
                head.Children.Add(item);
            }
            DockPanel.SetDock(head, Dock.Top);
            card.Children.Add(head);
            if (ofCase.Count == 0)
            {
                // 04: the empty case is a dashed place - "+ Set the middle case", "starts as a copy of the base" (CLAUDE-CHOICE(outcome-starts-from-base)).
                var set = new Button
                {
                    Style = (Style)FindResource("DashedButton"), Margin = new Thickness(0), Padding = new Thickness(10),
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    ToolTip = $"Say what you would make in the {c} case; it is priced at once (one trade search).",
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = $"+ Set the {c} case", FontSize = 13, Foreground = Muted(), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                            new TextBlock { Text = "starts as a copy of the base", FontSize = 11, Foreground = CraftRes("OnSurfaceFaint"), TextAlignment = TextAlignment.Center,
                                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) },
                        },
                    },
                };
                set.Click += async (_, _) => await EditOutcomeAsync(row, caseName, null, null);
                card.Children.Add(set);
            }
            else
            {
                // Dillon 12-06 16:48: "I'd also like to add multiple best cases if possible. And multiple middle cases for the same item. Just so you can sort
                // of set it." (05:09: "Once you set one, instead of there being a change button, there's also an add button for it all as well.") The case
                // shows every outcome it has, each in its own bubble, and "+ another best case" - always in sight at the card's foot.
                // CLAUDE-CHOICE(outcome-cases-listed): one outcome reads as before (its item, then its sells-for, difference and buttons at the foot); two or
                // more are a scrolling list of bubbles, each headed "Best case 2 of 3" in the case's colour | IMPLIES: a lone outcome has no "1 of 1".
                var another = new Button
                {
                    Style = (Style)FindResource("DashedButton"), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 5, 10, 6),
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    ToolTip = $"Another {c} case outcome for this base, starting as a copy of the base (Copy on an outcome starts from that one); it is priced " +
                              "at once (one trade search).",
                    Content = new TextBlock { Text = $"+ another {c} case", FontSize = 12, Foreground = Muted(), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                };
                another.Click += async (_, _) => await EditOutcomeAsync(row, caseName, null, null);
                if (ofCase.Count == 1)
                {
                    // One outcome: its item and lines at the top; what it sells for, the differences and its buttons at the bottom (04), "+ another" beside them.
                    var (item, foot, buttons) = OutcomeParts(row, total, ofCase[0].Outcome, ofCase[0].Index);
                    buttons.Margin = new Thickness(0, 8, 8, 0);
                    DockPanel.SetDock(buttons, Dock.Left);
                    foot.Children.Add(new DockPanel { Children = { buttons, another } });
                    DockPanel.SetDock(foot, Dock.Bottom);
                    card.Children.Add(foot);
                    card.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = item });
                }
                else
                {
                    DockPanel.SetDock(another, Dock.Bottom);
                    card.Children.Add(another);
                    // Several: each in its bubble, the case's card scrolling. F5 (the lead's m03 picture: "Best case 1 of 3" filled the card and its buttons
                    // were out of sight): each bubble's head row is "Best case k of N" with its chance and its Search / Edit / Copy / ✕ beside it.
                    // CLAUDE-CHOICE(outcome-head-icons): in a bubble the four buttons are small icon buttons (search, pencil, copy, ✕ - each named in its
                    // tooltip) so they fit beside the heading in a third of the card; the heading is "Best 1 of 3" (the card's title says "Best case") |
                    // IMPLIES: a lone outcome keeps the worded buttons at its foot; "Best case 1 of 3" is in the tooltip.
                    var list = new StackPanel();
                    for (var k = 0; k < ofCase.Count; k++)
                    {
                        var (item, foot, buttons) = OutcomeParts(row, total, ofCase[k].Outcome, ofCase[k].Index, compact: true);
                        // "Best 1 of 3": the card's title already says "Best case", and the words must fit beside four buttons in a third of the card.
                        var which = Text($"{CaseTitle(c).Replace(" case", "")} {k + 1} of {ofCase.Count}", 11, brush, FontWeights.SemiBold);
                        which.ToolTip = $"{CaseTitle(c)} {k + 1} of {ofCase.Count}";
                        which.TextWrapping = TextWrapping.NoWrap;
                        which.VerticalAlignment = VerticalAlignment.Center;
                        DockPanel.SetDock(buttons, Dock.Right);
                        var chance = ChanceChip(OddsOf(b, ofCase[k].Outcome, baseEx), ofCase[k].Outcome);
                        DockPanel.SetDock(which, Dock.Left);
                        chance.HorizontalAlignment = HorizontalAlignment.Left;
                        var headRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Children = { buttons, which, chance } };
                        list.Children.Add(new Border
                        {
                            Style = (Style)FindResource("Bubble"), Padding = new Thickness(10, 6, 8, 8), Margin = new Thickness(0, k == 0 ? 0 : 6, 0, 0),
                            Child = new StackPanel { Children = { headRow, item, foot } },
                        });
                    }
                    card.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list, Padding = new Thickness(0, 0, 4, 0) });
                }
            }
            p.Add(new Border { Style = (Style)FindResource("Section"), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(6, 0, 6, 0), Child = card });
        }
    }

    /// <summary>What an outcome is, in faint words: "Ring, rare, item level 82+" (the whole search on hover).</summary>
    TextBlock ItemName(CraftingBase b, CraftOutcome o)
    {
        var search = BaseTracker.OutcomeSearch(b, o);
        var name = Text($"{(search.BaseType.Length > 0 ? search.BaseType : ClassWords(search))}, {search.Rarity}{(search.MinItemLevel > 0 ? $", item level {search.MinItemLevel}+" : "")}",
            11, CraftRes("OnSurfaceFaint"), margin: new Thickness(0, 0, 0, 3));
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.ToolTip = Describe(search);
        return name;
    }

    /// <summary>The case's chance in a chip, how it came about on hover.</summary>
    Border ChanceChip(CaseOdds? odds, CraftOutcome o)
    {
        var (words, colour) = CaseChance(odds);
        var chip = CraftChip(words, colour);
        chip.ToolTip = OddsTip(odds, o);
        ToolTipService.SetShowDuration(chip, 60000);
        return chip;
    }

    Button OutcomeButton(string content, string tip, Action click)
    {
        var button = new Button
        {
            Content = content, ToolTip = tip, Style = (Style)FindResource("CompactButton"), Padding = new Thickness(12, 5, 12, 6), FontSize = 12, Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>An outcome's line for a small place: "T2+", "37+", "T3+ 27+" (hover says TierWords).</summary>
    static string TierShort(AffixSpec a) => string.Join(" ", new[]
    {
        a.UpToTier is { } t && t < 99 ? $"T{t}+" : null, a.Min is { } m ? m.ToString("0.##", CultureInfo.InvariantCulture) + "+" : null,
    }.Where(x => x is not null)) is { Length: > 0 } words ? words : "any";

    /// <summary>What an outcome's line is made by, as a button: the currency's pictures and the chance, or "+ currency" while none is picked.</summary>
    Button MadeBy(CraftOutcome o, int index, LineOdds? odds, Action pick)
    {
        var uses = o.Affixes[index].Uses ?? [];
        if (uses.Count == 0)
        {
            // Until the odds are in it is not known whether the line is the base's own (no currency needed): an empty place, not a button that jumps away.
            if (odds is null && GameMods.Current is not null)
                return new Button { Content = "...", Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = CraftRes("OnSurfaceFaint"), Padding = new Thickness(9, 1, 9, 2), Margin = new Thickness(0), MinHeight = 0, FontSize = 11, IsEnabled = false };
            var add = new Button
            {
                Style = (Style)FindResource("DashedButton"), Content = new TextBlock { Text = "+ currency", FontSize = 11, Foreground = Muted() }, Padding = new Thickness(9, 1, 9, 2),
                Margin = new Thickness(0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Say what currency makes this line: its chance is worked out from poe2db's weights.",
            };
            add.Click += (_, _) => pick();
            return add;
        }
        var parts = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var name in uses)
        {
            var picture = CurrencyPicture(name, 20, 7);
            picture.Margin = new Thickness(0, 0, 4, 0);
            parts.Children.Add(picture);
        }
        var words = odds is null ? "..." : CraftOdds.Percent(odds.Chance);
        parts.Children.Add(Text(words, 12, odds?.Chance is { } c ? c <= 0 ? CraftRes("VerdictWorse") : CraftRes("OnSurface") : CraftRes("OnSurfaceMuted"), FontWeights.SemiBold, new Thickness(2, 0, 0, 0)));
        ((TextBlock)parts.Children[^1]).VerticalAlignment = VerticalAlignment.Center;
        var made = new Button
        {
            Content = parts, Padding = new Thickness(7, 2, 9, 2), Margin = new Thickness(0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Normal,
            ToolTip = MadeByTip(uses, odds) + "\nClick to change the currency.",
        };
        made.Click += (_, _) => pick();
        return made;
    }

    static string MadeByTip(IReadOnlyList<string> uses, LineOdds? odds) =>
        $"Made by {string.Join(" + ", uses)}" +
        (odds is null ? ": being worked out ..." : odds.Chance is { } c ? $": {(c >= 0.9995 ? "certain" : CraftOdds.Percent(c) + " a use")}" : ": its chance is not known") +
        (odds?.Pool is { } p ? $" ({p.Hit:#,0} of {p.All:#,0} by weight)" : "") + (odds is { Why.Length: > 0 } ? $"\n{odds.Why}" : "");

    /// <summary>The outcome's modifiers: each first line's place and how many lines it is (a hybrid's are one), by the odds when they are in.</summary>
    static List<(int Index, int Count, LineOdds? Odds)> ModifiersOf(CraftOutcome o, CaseOdds? odds) =>
        odds is not null && odds.Lines.Sum(l => l.Count) == o.Affixes.Count
            ? odds.Lines.Select(l => (l.Index, l.Count, (LineOdds?)l)).ToList()
            : o.Affixes.Select((_, i) => (i, 1, (LineOdds?)null)).ToList();

    /// <summary>The currency that makes one of an outcome's modifiers written on it (its first line); none: the line has none again.</summary>
    static void SetUses(CraftOutcome o, int index, int count, List<string> uses)
    {
        for (var i = index; i < index + count && i < o.Affixes.Count; i++) o.Affixes[i].Uses = i == index && uses.Count > 0 ? uses : null;
    }

    /// <summary>
    /// One outcome in its case's card: the item and its lines (each with the currency that makes it), then what it sells for, what one try and as many as
    /// it takes cost and leave, and its buttons - Search, Edit, Copy, ✕. `index` is its place in the base's outcomes.
    /// </summary>
    /// <remarks>F5: the buttons come back apart (the caller puts them at the foot, or in a bubble's head row); `compact` - a bubble among several - makes
    /// them icon buttons.</remarks>
    (UIElement Item, StackPanel Foot, FrameworkElement Buttons) OutcomeParts(BaseRow row, AttemptTotal total, CraftOutcome o, int index, bool compact = false)
    {
        var search = BaseTracker.OutcomeSearch(row.Base, o);
        var key = SearchKey(search);
        var r = _baseResults.GetValueOrDefault(key);
        var pricing = _basesPricing.Contains(key);
        var odds = OddsOf(row.Base, o, BaseEx(row.Base));
        var caseName = o.Case;

        var item = new StackPanel();
        if (compact) item.Children.Add(ItemName(row.Base, o)); // a lone outcome's is beside its case's title
        foreach (var (at, count, line) in ModifiersOf(o, odds))
        {
            var a = o.Affixes[at];
            var onBase = line?.Source == LineSource.OnBase;
            var shown = string.Join(" / ", o.Affixes.Skip(at).Take(count).Select(x => CraftShown(x.Text)));
            var lineRow = new DockPanel { Margin = new Thickness(0, 0, 0, 1), MinHeight = 25 };
            FrameworkElement by;
            if (onBase)
                by = Text(a.Generation == AugmentGen ? "socketed" : "on the base", 11, CraftRes("BaseGold"));
            else
                by = MadeBy(o, at, line, () =>
                {
                    if (PickLineCurrency(row.Base, o, at, count) is not { } uses) return;
                    ChangeAttempt(row, x =>
                    {
                        if (index < x.Outcomes.Count && x.Outcomes[index].Case == caseName && x.Outcomes[index].Affixes.Count == o.Affixes.Count) SetUses(x.Outcomes[index], at, count, uses);
                    });
                });
            by.VerticalAlignment = VerticalAlignment.Center;
            by.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(by, Dock.Right);
            lineRow.Children.Add(by);
            var tier = Text(TierShort(a), 11, Muted(), FontWeights.Medium, new Thickness(0, 0, 6, 0));
            tier.MinWidth = 26;
            tier.VerticalAlignment = VerticalAlignment.Center;
            tier.ToolTip = TierWords(a);
            DockPanel.SetDock(tier, Dock.Left);
            lineRow.Children.Add(tier);
            var words = Text(shown, 12, onBase ? CraftRes("BaseGold") : CraftRes("Mod"));
            words.TextWrapping = TextWrapping.NoWrap;
            words.TextTrimming = TextTrimming.CharacterEllipsis;
            words.VerticalAlignment = VerticalAlignment.Center;
            words.ToolTip = $"{shown} ({TierWords(a)})";
            lineRow.Children.Add(words);
            item.Children.Add(lineRow);
        }

        var foot = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var faint = CraftRes("OnSurfaceFaint");
        Grid Two(UIElement left, UIElement? right)
        {
            var two = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            two.Children.Add(left);
            if (right is not null)
            {
                Grid.SetColumn(right, 2);
                two.Children.Add(right);
            }
            return two;
        }
        DockPanel Pair(string label, string value, Brush valueBrush, string tip, string? searchId = null)
        {
            var v = Text(value, 12, valueBrush, FontWeights.SemiBold, new Thickness(6, 0, 0, 0));
            v.TextWrapping = TextWrapping.NoWrap;
            OpensSearch(v, searchId, tip);
            DockPanel.SetDock(v, Dock.Right);
            var l = Text(label, 12, Muted(), margin: new Thickness(0));
            l.TextWrapping = TextWrapping.NoWrap;
            l.TextTrimming = TextTrimming.CharacterEllipsis;
            return new DockPanel { ToolTip = tip, Children = { v, l } };
        }
        DockPanel Leaves(double? cost, string after)
        {
            if (r?.Ex is { } sells && cost is { } c)
                return Pair("difference", Signed(sells - c, v => _e.Format(v)), sells - c > 0 ? CraftRes("VerdictBetter") : sells - c < 0 ? CraftRes("VerdictWorse") : Muted(),
                    $"What it sells for minus {after}: {OtherCurrencies(sells - c, signed: true)}");
            return Pair("difference", "-", faint, r?.Ex is null ? "None until the outcome has a price - press Search." : $"None: {after} is not known.");
        }
        var sellsFor = Pair("sells for",
            pricing ? "pricing ..." : r is null ? "not priced" : r.Ex is { } forEx ? _e.Format(forEx) : $"{r.Listed} listed",
            r?.Ex is { } sold ? CurrencyBrush(sold) : faint,
            pricing ? "Being priced ..." : r is null ? "Not priced yet - press Search." : r.Ex is { } s2 ? $"{_e.Format(s2)} ({r.Detail})" : $"No price ({r.Detail})",
            pricing ? null : r?.SearchId);
        // What only this case uses: its lines' currency that is not on top, and its extras.
        var own = odds is { Own.Count: > 0 }
            ? Pair("its own currency", (odds.OwnEx > 0 ? "+" : "") + _e.Format(odds.OwnEx), CurrencyBrush(odds.OwnEx),
                "Only this case uses: " + string.Join(", ", odds.Own.Select(l => $"{l.Count} × {l.Name}{(l.TotalEx is { } ex ? $" ({_e.Format(ex)})" : " (no price, left out)")}")))
            : null;
        foot.Children.Add(Two(sellsFor, own));
        // His 04:33 "And then you can calculate the difference".
        // CLAUDE-CHOICE(two-differences): "one try" is the old difference (the try that makes it, with the case's own currency), "until it hits" the same
        // against what it costs on average until a try makes it | IMPLIES: the second is the one that says whether a craft pays; it shows only when every
        // line's odds are known.
        var mine = WithOwn(total, odds);
        double? once = mine.AnyPriced ? mine.Ex : null;
        foot.Children.Add(Two(
            Pair("one try", once is { } one ? _e.Format(one) : "not priced", once is { } o1 ? CurrencyBrush(o1) : faint,
                "The one try that makes it: what every try uses, the base when it is ticked, and this case's own currency."),
            Leaves(once, "that one try")));
        foot.Children.Add(Two(
            Pair("until it hits", odds?.ExpectedEx is { } until && once is not null ? _e.Format(until) : "-", odds?.ExpectedEx is { } u && once is not null ? CurrencyBrush(u) : faint,
                odds?.ExpectedEx is not null && odds.Tries is { } tries
                    ? $"On average {(tries < 1.0005 ? "1 try" : $"{(tries >= 10 ? Math.Round(tries).ToString("#,0", CultureInfo.InvariantCulture) : Math.Round(tries, 1).ToString("0.#", CultureInfo.InvariantCulture))} tries")} " +
                      "until one makes it, each with a new base and what every try uses. This case's own currency is paid only on the tries that get that far. Nothing is counted for what the missed tries sell for."
                    : "None until every line has a currency whose odds are known."),
            Leaves(once is null ? null : odds?.ExpectedEx, "all the tries until it hits")));

        // Dillon 12-06 05:09: "how do I actually search for this price though? I don't really see how to search for it, actually do it."
        // Dillon 12-11 01:21 UTC: "also when pressing search on the crafting bases didnt seem to open it in the searches."
        // CLAUDE-CHOICE(outcome-search-opens): Search prices the outcome (one trade search), then opens that search on the Item search page, as the price
        // check's Open search does - kept in Search history as from Crafting bases | IMPLIES: the press moves to the Item search page; an outcome whose
        // pricing failed and has no search yet stays on this page with the reason in the note.
        var searchButton = OutcomeButton(pricing ? "Searching ..." : "Search",
            "Price it now (one trade search; Refresh bases prices it too) and open its search on the Item search page, kept in Search history.",
            async () =>
            {
                var outcomeSearch = BaseTracker.OutcomeSearch(row.Base, o);
                await PriceBaseAsync(outcomeSearch, "outcome", "Search button");
                if (_baseResults.GetValueOrDefault(SearchKey(outcomeSearch)) is { SearchId.Length: > 0 } priced)
                    OpenSearchFromPriceCheck(_e.Settings.League, priced.SearchId, "crafting bases");
            });
        searchButton.IsEnabled = !pricing;
        // 05:09: "I'd love to get a copy button so you can fill out one of them and copy it and then change out some things for it."
        // CLAUDE-CHOICE(copy-on-ok): Copy opens the copy in the editor; it is added to the same case only on OK (Cancel leaves no copy).
        var copy = OutcomeButton("Copy", "A copy of this outcome, opened to change some things; the pill across its top chooses the case it goes in.",
            async () => await EditOutcomeAsync(row, caseName, null, CloneOutcome(o)));
        // The mock-up's "Edit" is the old "Change ...".
        var change = OutcomeButton("Edit", "Change this outcome: its lines, their currency, its base and item level.", async () => await EditOutcomeAsync(row, caseName, index, o));
        var clear = CraftRemoveButton("Take this outcome out.", () => ChangeAttempt(row, x =>
        {
            if (index < x.Outcomes.Count && x.Outcomes[index].Case == caseName) x.Outcomes.RemoveAt(index);
        }), 28);
        clear.Margin = new Thickness(0);
        if (compact)
        {
            // outcome-head-icons: Segoe Fluent's search, edit and copy glyphs; the remove button as it is, smaller.
            foreach (var (button, glyph) in new[] { (searchButton, ""), (change, ""), (copy, "") })
            {
                button.Content = glyph;
                button.Style = (Style)FindResource("IconButton");
                button.Width = button.Height = 22;
                button.FontSize = 10;
                button.Padding = new Thickness(0);
                button.Margin = new Thickness(2, 0, 0, 0);
                button.ToolTip = (button == searchButton ? "Search: " : button == change ? "Edit: " : "Copy: ") + button.ToolTip;
            }
            clear.Width = clear.Height = 22;
            clear.Margin = new Thickness(2, 0, 0, 0);
            return (item, foot, new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { searchButton, change, copy, clear } });
        }
        return (item, foot, new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { searchButton, change, copy, clear } });
    }
}

/// <summary>The crafting page's height in its scroller: the room there is less the page's 8 px under it (MainWindow.xaml, CraftingScroll).</summary>
public sealed class LessEight : System.Windows.Data.IValueConverter
{
    public static readonly LessEight It = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is double v && v > 8 ? v - 8 : double.NaN;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
