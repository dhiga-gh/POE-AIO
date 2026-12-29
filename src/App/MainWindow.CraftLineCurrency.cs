using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// "What makes this line": the pop-up that puts a currency on an outcome's line. Dillon 12-15 17:45 UTC: "when on this screen here, we get to attach
/// currency to each of the roles. So an example here could be, I have a ring with cold damage to attacks, and then I'm going to use a greater essence of
/// opulence to guarantee tier 1 rarity as a suffix. When you do that, I want to click it." It opens from a line on a case's card and from the outcome
/// editor; what it lists and the chances are CraftOdds.MakersOf's.
/// </summary>
public partial class MainWindow
{
    const string Annulment = "Orb of Annulment";

    static GameClass? ClassOfOutcome(CraftingBase b, CraftOutcome o)
    {
        if (GameMods.Current is not { } mods) return null;
        var name = o.BaseType.Length > 0 ? o.BaseType : o.ItemClass.Length == 0 || o.ItemClass.Equals(b.ItemClass, StringComparison.OrdinalIgnoreCase) ? b.BaseType : "";
        if (name.Length > 0 && mods.Base(name)?.Class is { } named) return named;
        var cls = o.ItemClass.Length > 0 ? o.ItemClass : b.ItemClass;
        return cls.Length > 0 ? mods.Class(cls) : null;
    }

    /// <summary>The currency picked for an outcome's line (index: its first line, count: how many lines the modifier is), in the order it is used, with its
    /// omens; an empty list takes the line's currency off; null when he cancelled.</summary>
    List<string>? PickLineCurrency(CraftingBase b, CraftOutcome o, int index, int count, Window? over = null)
    {
        if (index >= o.Affixes.Count) return null;
        var line = o.Affixes[index];
        var itemClass = ClassOfOutcome(b, o);
        var baseEx = BaseEx(b);
        CraftCurrency Of(string name) => CraftCurrencies.Of(name, itemClass);

        // What is on the line now: an Annulment first, the currency that makes it, and the omens of both.
        var had = line.Uses ?? [];
        string? maker = had.LastOrDefault(n => Of(n).Adds) ?? had.LastOrDefault(n => Of(n).Does != CraftDoes.Omen && !n.Equals(Annulment, StringComparison.OrdinalIgnoreCase));
        var annul = had.Any(n => n.Equals(Annulment, StringComparison.OrdinalIgnoreCase));
        var omens = had.Where(n => Of(n).Does == CraftDoes.Omen).ToList();
        // Round 138: the catalyst whose quality the Omen of Catalysing Exaltation reads; it goes with that omen only.
        var catalyst = had.FirstOrDefault(n => CraftCurrencies.CatalystOf(n) is not null);
        bool Catalysing(string omen) => Of(omen).Omen == OmenDoes.Catalyse;
        bool OnAnnul(string omen) => Of(omen).For?.Contains(CraftDoes.Remove) == true;
        List<string> Uses() =>
        [
            .. annul ? [Annulment, .. omens.Where(OnAnnul)] : Array.Empty<string>(),
            .. maker is null ? Array.Empty<string>() : [maker, .. omens.Where(x => !OnAnnul(x))],
            .. maker is not null && catalyst is not null && omens.Any(Catalysing) ? [catalyst] : Array.Empty<string>(),
        ];
        var qualityBase = o.BaseType.Length > 0 ? o.BaseType : o.ItemClass.Length == 0 || o.ItemClass.Equals(b.ItemClass, StringComparison.OrdinalIgnoreCase) ? b.BaseType : "";

        var area = SystemParameters.WorkArea;
        var win = Dialog("What makes this line", Math.Min(980, area.Width - 40), Math.Min(800, area.Height - 40));
        if (over is not null) win.Owner = over;
        var root = new DockPanel { Margin = new Thickness(24) };
        win.Content = root;
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var close = new Button { Content = "", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Close: nothing changes" };
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var shown = string.Join(" / ", o.Affixes.Skip(index).Take(count).Select(x => CraftShown(x.Text)));
        var lineWords = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        lineWords.Inlines.Add(new System.Windows.Documents.Run(shown) { Foreground = CraftRes("Mod"), FontWeight = FontWeights.Medium });
        lineWords.Inlines.Add(new System.Windows.Documents.Run($"   {TierWords(line)}") { Foreground = Muted() });
        head.Children.Add(new StackPanel { Children = { new TextBlock { Text = "What makes this line?", Style = (Style)FindResource("Headline") }, lineWords } });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // The foot: what goes with the currency (omens, an Annulment first), what it comes to, the buttons.
        var with = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var resultPictures = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var resultChance = Text("", 20, TextColour(), FontWeights.SemiBold, new Thickness(0));
        var resultWords = Text("", 12, Muted(), margin: new Thickness(0, 2, 0, 0));
        var use = new Button { Content = "Use it", Style = (Style)FindResource("PrimaryButton"), MinHeight = 42, Width = 130, Margin = new Thickness(0) };
        var cancel = new Button { Content = "Cancel", MinHeight = 42, Width = 110, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
        cancel.Click += (_, _) => win.Close();
        var none = new Button
        {
            Content = "No currency", MinHeight = 42, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 10, 0), ToolTip = "Takes the currency off this line.",
            Visibility = had.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        List<string>? result = null;
        none.Click += (_, _) =>
        {
            result = [];
            win.Close();
        };
        void UseIt()
        {
            if (maker is null) return;
            result = Uses();
            win.Close();
        }
        use.Click += (_, _) => UseIt();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Children = { none, cancel, use } };
        DockPanel.SetDock(buttons, Dock.Right);
        var resultText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { resultChance, resultWords } };
        DockPanel.SetDock(resultPictures, Dock.Left);
        var foot = new StackPanel
        {
            Children =
            {
                with,
                new Border { Style = (Style)FindResource("Section"), Padding = new Thickness(18, 12, 14, 12), Margin = new Thickness(0, 10, 0, 0), MinHeight = 76, Child = new DockPanel { Children = { buttons, resultPictures, resultText } } },
                Text(ModWeights.Credit, 10, CraftRes("OnSurfaceFaint"), margin: new Thickness(2, 8, 0, 0)),
            },
        };
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        // The search over everything the exchange prices: a bone, an omen, anything the lists do not show.
        var searchBox = new TextBox { MinHeight = 38, ToolTip = "Words in the item's name (every word must be in it)." };
        var placeholder = new TextBlock
        {
            Text = "or find anything else the exchange prices (bones, omens ...) - its odds may not be known", Foreground = CraftRes("OnSurfaceFaint"), FontSize = 12, Margin = new Thickness(14, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var search = new Grid { Margin = new Thickness(0, 0, 0, 10), Children = { searchBox, placeholder } };
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);
        var body = new StackPanel();
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body, Padding = new Thickness(0, 0, 6, 0) });

        List<CraftOdds.Maker>? makers = null;
        List<string>? catalysts = null;
        var onTop = b.Attempt.Where(a => a.Count > 0).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool Same(string x, string? y) => x.Equals(y, StringComparison.OrdinalIgnoreCase);

        void Choose(string name)
        {
            if (CraftCurrencies.CatalystOf(name) is not null)
            {
                // A catalyst is the Omen of Catalysing Exaltation's: picking one puts the omen on too, when its currency is picked.
                catalyst = Same(name, catalyst) ? null : name;
                if (catalyst is not null && !omens.Any(Catalysing) && CraftCurrencies.OmensFor(maker is null ? CraftDoes.Unknown : Of(maker).Does, itemClass?.Id).FirstOrDefault(n => Catalysing(n)) is { } omen)
                    omens.Add(omen);
            }
            else if (Of(name).Does == CraftDoes.Omen) Toggle(name);
            else if (Same(name, Annulment)) annul = !annul;
            else
            {
                maker = name;
                // Omens for another currency would do nothing here.
                var does = Of(name).Does;
                omens.RemoveAll(x => !OnAnnul(x) && Of(x).For is { Length: > 0 } on && !on.Contains(does));
                if (!omens.Any(Catalysing)) catalyst = null;
            }
            Draw();
        }
        void Toggle(string omen)
        {
            if (omens.RemoveAll(x => Same(x, omen)) > 0)
            {
                if (Catalysing(omen)) catalyst = null;
                return;
            }
            var mine = Of(omen);
            // CLAUDE-CHOICE(catalyse-first-catalyst): the omen put on picks the first catalyst whose type is on the line (Flesh for Life) | IMPLIES: a line
            // of two types (Adds Fire damage to Attacks: Xoph's or Reaver) starts on the first; a click on the other changes it.
            if (Catalysing(omen) && catalyst is null) catalyst = catalysts?.FirstOrDefault();
            // CLAUDE-CHOICE(omens-one-side): the prefix and the suffix omen of one currency take each other's place | IMPLIES: he cannot ask for both at once.
            static bool IsSide(OmenDoes d) => d is OmenDoes.Prefixes or OmenDoes.Suffixes or OmenDoes.MostPrefixes or OmenDoes.MostSuffixes;
            if (IsSide(mine.Omen)) omens.RemoveAll(x => IsSide(Of(x).Omen) && OnAnnul(x) == OnAnnul(omen));
            omens.Add(omen);
            if (OnAnnul(omen)) annul = true;
        }

        Button Row(string name, double? chance, bool known, string why)
        {
            var can = known && chance is > 0 && why.Length == 0;
            var row = new DockPanel();
            var picture = CurrencyPicture(name, 28, 9);
            picture.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(picture, Dock.Left);
            row.Children.Add(picture);
            var right = Text(can ? CraftOdds.Percent(chance) : known && chance is not null ? "cannot" : "not known", can ? 14 : 12,
                can ? chance >= 0.9995 ? CraftRes("VerdictBetter") : TextColour() : CraftRes("OnSurfaceFaint"), FontWeights.SemiBold, new Thickness(10, 0, 0, 0));
            right.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var each = AttemptCost.EachEx(_e.Rates, name);
            var below = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            below.Inlines.Add(new System.Windows.Documents.Run(each is { } ex ? _e.Format(ex) : "no price") { Foreground = each is { } e1 ? CurrencyBrush(e1) : CraftRes("OnSurfaceFaint") });
            if (!can && why.Length > 0) below.Inlines.Add(new System.Windows.Documents.Run("  -  " + why) { Foreground = CraftRes("OnSurfaceFaint") });
            row.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = can ? TextColour() : Muted() }, below },
            });
            var picked = Same(name, maker) || Same(name, Annulment) && annul || omens.Any(x => Same(x, name));
            var button = new Button
            {
                Style = (Style)TryHost.FindResource("CraftTile"), Padding = new Thickness(12, 7, 14, 7), Margin = new Thickness(3), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = row, ToolTip = why.Length > 0 ? $"{name}: {why}" : null, MinHeight = 50,
            };
            // CraftTile centres what it holds (a currency tile); a row fills its width.
            button.Loaded += (_, _) => row.Width = Math.Max(0, button.ActualWidth - 28);
            button.SizeChanged += (_, _) => row.Width = Math.Max(0, button.ActualWidth - 28);
            if (picked)
            {
                button.Background = CraftTint("AccentIndigo", 0x33);
                button.BorderBrush = CraftTint("AccentIndigo", 0xCC);
            }
            button.Click += (_, _) => Choose(name);
            button.MouseDoubleClick += (_, _) =>
            {
                if (Same(name, maker)) UseIt();
            };
            return button;
        }

        void Group(string title, string says, IEnumerable<Button> rows)
        {
            var list = new UniformGrid { Columns = 2, Margin = new Thickness(-3, 0, -3, 0), VerticalAlignment = VerticalAlignment.Top };
            foreach (var row in rows) list.Children.Add(row);
            if (list.Children.Count == 0) return;
            var label = CraftLabel(title, body.Children.Count == 0 ? 0 : 12);
            label.ToolTip = says;
            body.Children.Add(label);
            body.Children.Add(list);
        }

        Button RowOf(CraftOdds.Maker m) => Row(m.Name, m.Chance, m.Chance is not null, m.Why);

        void DrawBody()
        {
            body.Children.Clear();
            if (searchBox.Text.Trim().Length > 0)
            {
                var found = ExchangeItems(searchBox.Text, 40);
                if (found.Count == 0) body.Children.Add(Text("No item the exchange prices has these words in its name.", 12, Muted()));
                Group("FOUND", "Items the exchange prices with these words in their names.", found.Select(r => FoundRow(r.Name)));
                return;
            }
            if (makers is null)
            {
                body.Children.Add(Text("Working out the chances ...", 13, Muted()));
                return;
            }
            if (makers.Count == 0)
            {
                var why = OddsOf(b, o, baseEx)?.Notes.FirstOrDefault() ?? "The app has no modifier data for this item.";
                body.Children.Add(Text($"{why} Its odds are not known; a currency can still be picked, for the cost.", 13, Muted(), margin: new Thickness(0, 0, 0, 4)));
                Group("EVERY TRY USES", "The currencies on top of Outcomes.", onTop.Where(n => Of(n).Does != CraftDoes.Omen).Select(n => Row(n, null, false, "")));
                Group("CURRENCIES", "The crafting currencies that add a modifier.", CraftCurrencies.Makers.Where(n => !onTop.Any(t => Same(t, n))).Select(n => Row(n, null, false, "")));
                return;
            }
            bool Can(CraftOdds.Maker m) => m.Why.Length == 0 && m.Chance is > 0;
            var rest = makers.Where(m => !onTop.Any(n => Same(n, m.Name))).ToList();
            Group("EVERY TRY USES", "The currencies on top of Outcomes: no extra cost for this case.", onTop.Where(n => Of(n).Does is not (CraftDoes.Omen or CraftDoes.NoModifier)).Select(FoundRow));
            Group("MAKES IT FOR CERTAIN", "An essence or alloy whose own modifier is this line.", rest.Where(m => Can(m) && m.Chance >= 0.9995).Select(RowOf));
            Group("CAN MAKE IT", "One use's chance, with the lines made before it on the item.", rest.Where(m => Can(m) && m.Chance < 0.9995).Select(RowOf));
            Group("CANNOT MAKE IT AS THE ITEM STANDS", "Why not is under each one's name.", rest.Where(m => !Can(m)).Select(RowOf));
        }

        // A currency by its name: its chance when the list has it, else what is known about it.
        Button FoundRow(string name)
        {
            if (makers?.FirstOrDefault(m => Same(m.Name, name)) is { } m) return RowOf(m);
            var c = Of(name);
            if (c.Does == CraftDoes.Omen) return Row(name, null, false, CraftCurrencies.OmenWords(name) is { Length: > 0 } w ? w : c.Why);
            if (Same(name, Annulment)) return Row(name, null, false, "takes a modifier off before the currency that makes the line");
            if (CraftCurrencies.CatalystOf(name) is { } kind)
                return Row(name, null, false, $"its quality makes {kind.Words} modifiers more likely with the Omen of Catalysing Exaltation: a click picks it");
            return c.Does is CraftDoes.NoModifier or CraftDoes.Fracture ? Row(name, 0, true, "it adds no modifier") : Row(name, null, false, c.Adds ? "it has no modifier for this line" : c.Why);
        }

        void DrawWith()
        {
            with.Children.Clear();
            var does = maker is null ? CraftDoes.Unknown : Of(maker).Does;
            var offered = new List<(string Name, string Words)>();
            if (does is CraftDoes.AddToMagic or CraftDoes.MagicToRare or CraftDoes.AddToRare or CraftDoes.Essence || annul)
                offered.Add((Annulment, "first, to make room"));
            if (annul) offered.AddRange(CraftCurrencies.OmensFor(CraftDoes.Remove).Select(n => (n, CraftCurrencies.OmenWords(n))));
            if (maker is not null) offered.AddRange(CraftCurrencies.OmensFor(does, itemClass?.Id).Select(n => (n, CraftCurrencies.OmenWords(n))));
            foreach (var x in omens.Where(x => !offered.Any(y => Same(y.Name, x)))) offered.Add((x, CraftCurrencies.OmenWords(x)));
            if (offered.Count == 0) return;
            with.Children.Add(new TextBlock { Text = "WITH IT", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(2, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            foreach (var (name, says) in offered)
            {
                var on = Same(name, Annulment) ? annul : omens.Any(x => Same(x, name));
                var each = AttemptCost.EachEx(_e.Rates, name);
                var picture = CurrencyPicture(name, 18);
                picture.Margin = new Thickness(0, 0, 6, 0);
                var words = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                words.Inlines.Add(new System.Windows.Documents.Run(name.Replace("Omen of ", "", StringComparison.Ordinal)) { Foreground = on ? TextColour() : Muted() });
                if (says.Length > 0) words.Inlines.Add(new System.Windows.Documents.Run("  " + says) { Foreground = CraftRes("OnSurfaceFaint") });
                var pill = new Button
                {
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { picture, words } }, Padding = new Thickness(9, 3, 11, 3), Margin = new Thickness(0, 0, 6, 6),
                    FontWeight = FontWeights.Normal, ToolTip = $"{name}{(says.Length > 0 ? ": " + says : "")}{(each is { } ex ? $", {_e.Format(ex)} each" : ", no price on the exchange")}. A click {(on ? "takes it off" : "adds it")}.",
                };
                if (on)
                {
                    pill.Background = CraftTint("AccentIndigo", 0x33);
                    pill.BorderBrush = CraftTint("AccentIndigo", 0x99);
                }
                pill.Click += (_, _) => Choose(name);
                with.Children.Add(pill);
            }
            // Round 138: with the Omen of Catalysing Exaltation on, the catalysts whose type is on this line, one to pick.
            if (maker is null || !omens.Any(Catalysing)) return;
            var quality = CraftCurrencies.MaxQuality(qualityBase);
            var times = CraftCurrencies.CatalyseWeight(quality).ToString("0.#", CultureInfo.InvariantCulture);
            var offer = (catalysts ?? []).ToList();
            if (catalyst is not null && !offer.Any(x => Same(x, catalyst))) offer.Add(catalyst);
            if (offer.Count == 0)
            {
                with.Children.Add(Text(catalysts is null ? "Finding the catalysts for this line ..." : "No catalyst's type is on this line's modifiers (find one above to count it anyway).", 12,
                    CraftRes("OnSurfaceFaint"), margin: new Thickness(2, 5, 0, 6)));
                return;
            }
            foreach (var name in offer)
            {
                var kind = CraftCurrencies.CatalystOf(name)!.Value;
                var on = Same(name, catalyst);
                var each = AttemptCost.EachEx(_e.Rates, name);
                var picture = CurrencyPicture(name, 18);
                picture.Margin = new Thickness(0, 0, 6, 0);
                var words = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                words.Inlines.Add(new System.Windows.Documents.Run(name) { Foreground = on ? TextColour() : Muted() });
                words.Inlines.Add(new System.Windows.Documents.Run($"  {kind.Words} {times}x at {quality}%") { Foreground = CraftRes("OnSurfaceFaint") });
                var pill = new Button
                {
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { picture, words } }, Padding = new Thickness(9, 3, 11, 3), Margin = new Thickness(0, 0, 6, 6),
                    FontWeight = FontWeights.Normal,
                    ToolTip = $"{name}: its {quality}% quality makes {kind.Words} modifiers {times}x as likely on the modifier the Exalted Orb adds (poe2wiki: 5x at 20% quality, 7.5x at 40%; poe2db gives no number)" +
                              $"{(each is { } ex ? $". {_e.Format(ex)} each, counted once a use" : ". No price on the exchange")}. A click {(on ? "takes it off" : "picks it")}.",
                };
                if (on)
                {
                    pill.Background = CraftTint("AccentIndigo", 0x33);
                    pill.BorderBrush = CraftTint("AccentIndigo", 0x99);
                }
                pill.Click += (_, _) => Choose(name);
                with.Children.Add(pill);
            }
        }

        var asked = 0;
        async void DrawResult()
        {
            var uses = Uses();
            resultPictures.Children.Clear();
            foreach (var name in uses)
            {
                var picture = CurrencyPicture(name, 34, 10);
                picture.Margin = new Thickness(0, 0, 6, 0);
                resultPictures.Children.Add(picture);
            }
            resultPictures.Margin = new Thickness(0, 0, uses.Count > 0 ? 10 : 0, 0);
            use.IsEnabled = maker is not null;
            var my = ++asked;
            if (maker is null)
            {
                resultChance.Text = "Pick a currency";
                resultChance.Foreground = Muted();
                resultWords.Text = annul ? "An Orb of Annulment adds no modifier: pick the currency that makes the line too." : "Its chance to make this line shows here.";
                return;
            }
            var spent = uses.Select(n => AttemptCost.EachEx(_e.Rates, n)).ToList();
            var price = $"{_e.Format(spent.Sum(x => x ?? 0))} a use{(spent.Any(x => x is null) ? " (some of it has no price)" : "")}" +
                        (uses.Where(n => onTop.Any(t => Same(t, n))).ToList() is { Count: > 0 } paid ? $", {(paid.Count == uses.Count ? "which every try uses already" : $"{string.Join(" and ", paid)} from what every try uses")}" : "");
            resultChance.Text = "...";
            resultWords.Text = price;
            var probe = CloneOutcome(o);
            SetUses(probe, index, count, uses);
            var copy = CloneForOdds(b);
            var rates = _e.Rates;
            LineOdds? odds = null;
            try
            {
                odds = (await Task.Run(() =>
                {
                    CraftOdds.Warm();
                    return CraftOdds.Work(copy, probe, baseEx, rates);
                })).Lines.FirstOrDefault(l => l.Index == index);
            }
            catch (Exception ex)
            {
                Log.Warn($"Crafting bases: a line's odds were not worked out ({ex.GetType().Name}: {ex.Message.TrimEnd('.')}).");
            }
            if (my != asked) return;
            resultChance.Text = odds?.Chance is { } c ? c >= 0.9995 ? "Certain" : c <= 0 ? "It cannot make this line" : $"{CraftOdds.Percent(c)} a use · {CraftOdds.OneIn(1 / c)}" : "Its odds are not known";
            resultChance.Foreground = odds?.Chance is { } c2 ? c2 >= 0.9995 ? CraftRes("VerdictBetter") : c2 <= 0 ? CraftRes("VerdictWorse") : TextColour() : Muted();
            resultWords.Text = price + (odds?.Pool is { } p ? $" · {p.Hit:#,0} of {p.All:#,0} by weight" : "") + (odds is { Why.Length: > 0 } ? $" · {odds.Why}" : "");
        }

        void Draw()
        {
            DrawBody();
            DrawWith();
            DrawResult();
        }

        searchBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            DrawBody();
        };
        searchBox.KeyDown += (_, a) =>
        {
            if (a.Key != Key.Enter || ExchangeItems(searchBox.Text, 1) is not [var first]) return;
            Choose(first.Name);
            a.Handled = true;
        };

        async void FindMakers()
        {
            var copy = CloneForOdds(b);
            var probe = CloneOutcome(o);
            var rates = _e.Rates;
            try
            {
                (makers, catalysts) = await Task.Run(() =>
                {
                    CraftOdds.Warm();
                    return (CraftOdds.MakersOf(copy, probe, index, rates), CraftOdds.CatalystsFor(copy, probe, index));
                });
            }
            catch (Exception ex)
            {
                makers = [];
                catalysts = [];
                Log.Warn($"Crafting bases: the currencies for a line were not worked out ({ex.GetType().Name}: {ex.Message.TrimEnd('.')}).");
            }
            // Round 138: the omen put on before the catalysts were known picks the first one now.
            if (catalyst is null && omens.Any(Catalysing) && catalysts is [var first, ..]) { catalyst = first; DrawResult(); }
            DrawBody();
            DrawWith();
        }

        Draw();
        FindMakers();
        win.ShowDialog();
        if (result is not null)
            Log.Info($"Crafting bases: {b.Name}, {o.Case} case: {shown} made by {(result.Count == 0 ? "nothing picked" : string.Join(" + ", result))}");
        return result;
    }

    /// <summary>One item the exchange prices, by the currency tiles or words in its name (a case's own extra currency); null when he cancelled.</summary>
    string? PickExchangeItem(string title, string says, Window? over = null)
    {
        var area = SystemParameters.WorkArea;
        var win = Dialog(title, Math.Min(560, area.Width - 40), Math.Min(520, area.Height - 40));
        if (over is not null) win.Owner = over;
        var root = new DockPanel { Margin = new Thickness(24) };
        win.Content = root;
        string? result = null;
        void Take(string name)
        {
            result = name;
            win.Close();
        }
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var close = new Button { Content = "", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Close: nothing changes", IsCancel = true };
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new StackPanel { Children = { new TextBlock { Text = title, Style = (Style)FindResource("Headline") }, Text(says, 12, Muted()) } });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var tiles = CurrencyTiles(44, Take, "a click adds one");
        tiles.Margin = new Thickness(-2, 0, 0, 10);
        DockPanel.SetDock(tiles, Dock.Top);
        root.Children.Add(tiles);
        var box = new TextBox { MinHeight = 38 };
        var placeholder = new TextBlock
        {
            Text = "or find any item the exchange prices (omens, bones, essences ...)", Foreground = CraftRes("OnSurfaceFaint"), FontSize = 12, Margin = new Thickness(14, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var search = new Grid { Margin = new Thickness(0, 0, 0, 8), Children = { box, placeholder } };
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);
        var list = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        root.Children.Add(list);
        box.TextChanged += (_, _) =>
        {
            placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Items.Clear();
            foreach (var r in ExchangeItems(box.Text, 60))
            {
                var row = new ListBoxItem { Content = ExchangeItemWords(r), Tag = r.Name, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand };
                row.PreviewMouseLeftButtonUp += (_, _) => Take(r.Name);
                list.Items.Add(row);
            }
        };
        box.KeyDown += (_, a) =>
        {
            if (a.Key == Key.Enter && ExchangeItems(box.Text, 1) is [var first]) Take(first.Name);
        };
        win.Loaded += (_, _) => box.Focus();
        win.ShowDialog();
        return result;
    }
}
