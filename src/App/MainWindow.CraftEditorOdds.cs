using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// The outcome editor's currency and odds (round 51). Dillon 12-15 17:45 UTC: "when you're creating the best case example here, I want you to say what
/// currency you're using to get this modifier" / "individually in like the actual results, you can add more currency in there." The left column says what
/// every try uses, what this case uses besides, and the case's odds; each line's bubble gets a second row: the currency that makes it, and its chance.
/// Round 57: the odds' steps are a list he can put in his own order. Dillon 12-16 07:21 UTC: "If you want, I can order which one we'll use this into, so
/// that way you know, like, you can remove those modifiers from the pool and get calculated odds."
/// </summary>
public partial class MainWindow
{
    sealed class OutcomeCurrency
    {
        readonly MainWindow _w;
        readonly CraftingBase _base;
        readonly CraftOutcome _work;
        readonly Window _win;
        readonly double? _baseEx;
        readonly StackPanel _extra = new();
        readonly StackPanel _odds = new();
        /// <summary>The odds last drawn: their steps stay in sight while the next ones are worked out.</summary>
        CaseOdds? _drawn;
        /// <summary>Each line's second row, filled in place: a slider being dragged in the line's own adjuster is not built again when the odds arrive.</summary>
        readonly Dictionary<AffixSpec, Border> _rows = new(ReferenceEqualityComparer.Instance);

        /// <summary>The editor drawn again after a line's currency changed (its Redraw, which calls Show).</summary>
        public Action? Changed;

        public FrameworkElement Panel { get; }

        public OutcomeCurrency(MainWindow w, CraftingBase b, CraftOutcome work, Window win)
        {
            (_w, _base, _work, _win, _baseEx) = (w, b, work, win, w.BaseEx(b));
            var all = new StackPanel();
            all.Children.Add(w.CraftLabel("EVERY TRY USES", 14));
            var total = AttemptCost.Work(b, _baseEx, w._e.Rates);
            var every = new WrapPanel();
            foreach (var line in total.Lines)
            {
                var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 4), Background = Brushes.Transparent };
                chip.Children.Add(w.CurrencyPicture(line.Name, 26));
                if (line.Count > 1)
                {
                    chip.Children.Add(MainWindow.Text($"×{line.Count}", 12, w.Muted(), margin: new Thickness(3, 0, 0, 0)));
                    ((TextBlock)chip.Children[^1]).VerticalAlignment = VerticalAlignment.Center;
                }
                chip.ToolTip = $"{line.Count} × {line.Name}{(line.TotalEx is { } ex ? $": {w._e.Format(ex)}" : ": no price")}. Changed on top of the Outcomes card: it is the same in all three cases.";
                every.Children.Add(chip);
            }
            all.Children.Add(total.Lines.Count > 0 ? every : MainWindow.Text("Nothing: it is picked on top of the Outcomes card.", 12, w.Muted()));
            all.Children.Add(w.CraftLabel("THIS CASE ALSO USES", 10));
            all.Children.Add(_extra);
            all.Children.Add(w.CraftLabel("THE ODDS", 12));
            all.Children.Add(_odds);
            Panel = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = all, Padding = new Thickness(0, 0, 4, 0) };
        }

        public void ClearRows() => _rows.Clear();

        /// <summary>A line's second row, empty until Show fills it.</summary>
        public FrameworkElement Row(AffixSpec line) => _rows[line] = new Border { Margin = new Thickness(0, 4, 0, 1), MinHeight = 25 };

        /// <summary>Everything that follows the outcome as it is now; what is not worked out yet is asked for and drawn when it arrives.</summary>
        public void Show()
        {
            var odds = _w.OddsOf(_base, _work, _baseEx);
            ShowExtra();
            ShowOdds(odds);
            ShowRows(odds);
            if (odds is null) _w.NeedOdds([(_base, _work)], () =>
            {
                if (_win.IsVisible) Show();
            });
        }

        void ShowExtra()
        {
            _extra.Children.Clear();
            foreach (var item in _work.Extra ?? [])
            {
                var line = new AttemptLine(item.Name, item.Count, AttemptCost.EachEx(_w._e.Rates, item.Name));
                _extra.Children.Add(_w.UsedChip(line, delta =>
                {
                    item.Count = delta == 0 ? 0 : item.Count + delta;
                    if (item.Count <= 0) _work.Extra?.Remove(item);
                    Show();
                }));
                ((FrameworkElement)_extra.Children[^1]).HorizontalAlignment = HorizontalAlignment.Left;
            }
            var add = new Button
            {
                Style = (Style)_w.FindResource("DashedButton"), Content = new TextBlock { Text = "+ Add a currency", FontSize = 12, Foreground = _w.Muted() }, Padding = new Thickness(12, 4, 12, 5),
                MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "A currency only this case uses that makes none of its lines: a Regal Orb to make it Rare, a Divine Orb at the end ... One that adds a modifier is a step in the odds below; any other counts in the cost only. The currency that makes a line goes on the line.",
            };
            add.Click += (_, _) =>
            {
                if (_w.PickExchangeItem("A currency only this case uses", "It counts in this case's cost, and is a step in its odds when it adds a modifier. The currency that makes a line goes on the line itself.", _win) is not { } name) return;
                var extra = _work.Extra ??= [];
                if (extra.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } there) there.Count++;
                else extra.Add(new CraftingBase.AttemptItem { Name = name, Count = 1 });
                Show();
            };
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0), Children = { add } };
            add.Margin = new Thickness(0, 0, 10, 0);
            var says = MainWindow.Text("what makes a line goes on the line itself", 11, _w.CraftRes("OnSurfaceFaint"), margin: new Thickness(0));
            says.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(says);
            _extra.Children.Add(row);
        }

        void ShowOdds(CaseOdds? odds)
        {
            _odds.Children.Clear();
            var (words, colour) = _w.CaseChance(odds);
            var big = MainWindow.Text(words, 18, colour, FontWeights.SemiBold, new Thickness(2, 0, 0, 4));
            big.ToolTip = OddsTip(odds, _work);
            ToolTipService.SetShowDuration(big, 60000);
            _odds.Children.Add(big);
            void Say(string label, string value, Brush brush, string tip)
            {
                var v = MainWindow.Text(value, 12, brush, FontWeights.SemiBold, new Thickness(8, 0, 0, 0));
                DockPanel.SetDock(v, Dock.Right);
                _odds.Children.Add(new DockPanel { Margin = new Thickness(2, 1, 0, 1), ToolTip = tip, Background = Brushes.Transparent, Children = { v, MainWindow.Text(label, 12, _w.Muted(), margin: new Thickness(0)) } });
            }
            var total = WithOwn(AttemptCost.Work(_base, _baseEx, _w._e.Rates), odds);
            var faint = _w.CraftRes("OnSurfaceFaint");
            Say("the one try that makes it", total.AnyPriced ? _w._e.Format(total.Ex) : "not priced", total.AnyPriced ? _w.CurrencyBrush(total.Ex) : faint,
                "What every try uses, the base when it is ticked, and this case's own currency.");
            Say("until it hits, on average", total.AnyPriced && odds?.ExpectedEx is { } until ? _w._e.Format(until) : "-", total.AnyPriced && odds?.ExpectedEx is { } u ? _w.CurrencyBrush(u) : faint,
                "All the tries until one makes it, each with a new base; this case's own currency only on the tries that get that far.");
            if (odds is not null) _drawn = odds;
            if (_drawn is { Steps.Count: > 0 } steps && steps.Lines.Sum(l => l.Count) == _work.Affixes.Count) ShowSteps(steps, odds is not null);
            // What the numbers rest on, on the column itself: the first thing that is missing or assumed.
            if (odds is { Notes.Count: > 0 })
            {
                var notes = MainWindow.Text(string.Join("\n", odds.Notes), 11, faint, margin: new Thickness(2, 6, 0, 0));
                notes.TextWrapping = TextWrapping.Wrap;
                _odds.Children.Add(notes);
            }
            var credit = MainWindow.Text(ModWeights.Credit, 10, faint, margin: new Thickness(2, 6, 0, 0));
            credit.TextWrapping = TextWrapping.Wrap;
            _odds.Children.Add(credit);
        }

        /// <summary>
        /// The steps in the order they are counted, each taking the modifiers made before it out of the pool; a step of his moves up or down.
        /// CLAUDE-CHOICE(steps-up-down): an up and a down button on each step (no dragging); one the app added has none, as it goes where it is needed, and
        /// "App's order" puts all of them back | IMPLIES: an order in which a currency cannot be used shows as "cannot", with the reason.
        /// </summary>
        void ShowSteps(CaseOdds odds, bool ready)
        {
            var faint = _w.CraftRes("OnSurfaceFaint");
            var head = new DockPanel { Margin = new Thickness(2, 10, 0, 4) };
            var title = MainWindow.Text("Step by step: what is made leaves the pool", 11, _w.Muted(), FontWeights.Medium, new Thickness(0));
            title.VerticalAlignment = VerticalAlignment.Center;
            if (_work.Order is { Count: > 0 })
            {
                var back = new Button
                {
                    Style = (Style)_w.FindResource("CompactButton"), Content = "App's order", FontSize = 11, Padding = new Thickness(8, 1, 8, 2), MinHeight = 0, Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "Put the steps back in the order the app counts them in: Magic first, then Rare.", IsEnabled = ready,
                };
                back.Click += (_, _) =>
                {
                    _work.Order = null;
                    Show();
                };
                DockPanel.SetDock(back, Dock.Right);
                head.Children.Add(back);
            }
            head.Children.Add(title);
            _odds.Children.Add(head);
            var mine = Enumerable.Range(0, odds.Steps.Count).Where(i => odds.Steps[i].Key.Length > 0).ToList();
            for (var i = 0; i < odds.Steps.Count; i++)
            {
                var step = odds.Steps[i];
                var row = new DockPanel { Margin = new Thickness(0) };
                var number = MainWindow.Text($"{i + 1}", 11, faint, FontWeights.SemiBold, new Thickness(0, 0, 8, 0));
                number.MinWidth = 10;
                number.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(number);
                foreach (var name in step.Uses)
                {
                    var picture = _w.CurrencyPicture(name, 22, 7);
                    picture.Margin = new Thickness(0, 0, 4, 0);
                    row.Children.Add(picture);
                }
                if (step.Times > 1)
                {
                    var times = MainWindow.Text($"×{step.Times}", 11, _w.Muted(), margin: new Thickness(0, 0, 4, 0));
                    times.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(times);
                }
                var at = mine.IndexOf(i);
                if (at >= 0 && mine.Count > 1)
                {
                    Button Move(string glyph, int by, string tip)
                    {
                        var can = at + by >= 0 && at + by < mine.Count;
                        var button = new Button
                        {
                            Content = glyph, FontFamily = (FontFamily)_w.FindResource("IconFont"), FontSize = 9, Width = 22, Height = 22, MinHeight = 0, Padding = new Thickness(0),
                            Margin = new Thickness(0), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = can ? _w.CraftRes("OnSurface") : faint,
                            IsEnabled = can && ready, Opacity = can ? 1 : 0.35, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center,
                        };
                        button.Click += (_, _) =>
                        {
                            var order = mine.Select(k => odds.Steps[k].Key).ToList();
                            (order[at], order[at + by]) = (order[at + by], order[at]);
                            _work.Order = order;
                            Show();
                        };
                        DockPanel.SetDock(button, Dock.Right);
                        return button;
                    }
                    row.Children.Add(Move("\uE70D", 1, "Use it later"));
                    row.Children.Add(Move("\uE70E", -1, "Use it earlier"));
                }
                var chance = step.Lines.Count > 0 ? step.Chance is >= 0.9995 ? "certain" : step.Chance is <= 0 ? "cannot" : CraftOdds.Percent(step.Chance) : "";
                if (chance.Length > 0)
                {
                    var c = MainWindow.Text(chance, 12, step.Chance is <= 0 ? _w.CraftRes("VerdictWorse") : step.Chance is null ? _w.Muted() : _w.CraftRes("OnSurface"), FontWeights.SemiBold, new Thickness(8, 0, 6, 0));
                    c.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(c, Dock.Right);
                    row.Children.Add(c);
                }
                var words = StepWords(odds, _work, step);
                var says = MainWindow.Text(words, 12, step.Lines.Count > 0 ? _w.CraftRes("OnSurface") : _w.Muted(), margin: new Thickness(2, 0, 0, 0));
                says.VerticalAlignment = VerticalAlignment.Center;
                says.TextWrapping = TextWrapping.Wrap;
                row.Children.Add(says);
                _odds.Children.Add(new Border
                {
                    Style = (Style)_w.FindResource("Bubble"), Padding = new Thickness(10, 4, 4, 4), Margin = new Thickness(0, 0, 0, 4), Child = row, Opacity = ready ? 1 : 0.7,
                    ToolTip = $"{string.Join(" + ", step.Uses)}{(step.Times > 1 ? $", up to {step.Times} times" : "")}: {words}" +
                              (step.Lines.Count > 0 && step.Chance is { } p ? $"\n{(p <= 0 ? "It cannot make it at this step." : p >= 0.9995 ? "Certain." : $"{CraftOdds.Percent(p)} at this step: {CraftOdds.OneIn(1 / p)}.")}" : "") +
                              (ByLuck(odds, step) ? $"\nThe currency itself: {CraftOdds.Percent(odds.Lines[step.Lines[0]].Chance)}. The rest: an earlier random modifier is that line already." : ""),
                });
            }
            if (odds.Steps.Any(s => ByLuck(odds, s)))
            {
                var luck = MainWindow.Text("A step can read higher than its line: an earlier random modifier can be that line already.", 11, faint, margin: new Thickness(2, 2, 0, 0));
                luck.TextWrapping = TextWrapping.Wrap;
                _odds.Children.Add(luck);
            }
        }

        /// <summary>A step's chance above its line's own: an earlier random modifier can be that line already (the case's chance counts it).</summary>
        static bool ByLuck(CaseOdds odds, StepOdds step) =>
            step is { Lines.Count: 1, Times: 1, Chance: { } at } && odds.Lines[step.Lines[0]].Chance is { } line && at > line * 1.02;

        void ShowRows(CaseOdds? odds)
        {
            var part = new HashSet<int>();
            foreach (var (at, count, line) in ModifiersOf(_work, odds))
            {
                if (_rows.GetValueOrDefault(_work.Affixes[at]) is not { } row) continue;
                for (var i = at + 1; i < at + count; i++) part.Add(i);
                if (line?.Source == LineSource.OnBase)
                {
                    row.Child = null;
                    row.MinHeight = 0;
                    row.Margin = new Thickness(0);
                    continue;
                }
                var by = _w.MadeBy(_work, at, line, () =>
                {
                    if (_w.PickLineCurrency(_base, _work, at, count, _win) is not { } uses) return;
                    SetUses(_work, at, count, uses);
                    Changed?.Invoke();
                });
                var words = new StackPanel { Orientation = Orientation.Horizontal };
                var made = _work.Affixes[at].Uses is { Count: > 0 } uses1;
                if (made) words.Children.Add(Faint("made by"));
                words.Children.Add(by);
                var says = !made ? odds is null ? "" : "what makes this line? its odds show here" : line is null ? "" : line.Why.Length > 0 ? line.Why : line.Chance is > 0 and < 0.9995 and { } c ? CraftOdds.OneIn(1 / c) : "";
                if (says.Length > 0) words.Children.Add(Faint(says));
                row.Child = words;
            }
            // A hybrid's other lines: one modifier, so its currency is on the first of them.
            foreach (var i in part)
                if (_rows.GetValueOrDefault(_work.Affixes[i]) is { } row) row.Child = Faint("the same modifier as the line above");

            TextBlock Faint(string text)
            {
                var t = MainWindow.Text(text, 11, _w.CraftRes("OnSurfaceFaint"), margin: new Thickness(0, 0, 8, 0));
                t.VerticalAlignment = VerticalAlignment.Center;
                t.TextWrapping = TextWrapping.NoWrap;
                if (t.Text != "made by") t.Margin = new Thickness(8, 0, 0, 0);
                return t;
            }
        }
    }
}
