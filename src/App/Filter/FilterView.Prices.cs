using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The bases' prices and the red dot (round 67b). Dillon 12-17 21:58 UTC: "Just put them on the actual tiles so we can actually price them." / "That puts a
/// little red dot if you're hiding something that has over like 5 chaos in value. Like basically something shoots up in value, so then it basically when
/// you're hiding it, we just want to be aware of that's occurring for it all." 22:22 UTC: "add maybe something like a refresh base button or refresh costs
/// button, which repulls them in. So that way you're not like every time you click this, it then runs all these searches. And so whenever someone's going to go
/// update their loop filter, they can go push the button. And then it will then recalculate everything."
/// What searches and what it asks: FilterBasePrices. Here: the button, the prices on the rows and tiles, and where the dots are.
/// CLAUDE-CHOICE(red-dot-whites): a base's dot is its price over 5 chaos while its white ones show nowhere in maps (no item level) - he picks up white bases
/// "to turn them into magic items" | IMPLIES: whites shown only from 82 have no dot; hiding magic ones alone gives none.
/// CLAUDE-CHOICE(red-dot-loot): an item with no rarity (currency, essences, omens ...) has the dot when the exchange's price is over 5 chaos and it shows
/// nowhere in maps | IMPLIES: those dots need no button; they move with the exchange's hourly prices.
/// Only the button searches, never a run of its own: Dillon 12-17 (T137): "No, only when you press the button. Otherwise, we don't want to use searches on this."
/// Round 70, the Uniques page's own button: Dillon 12-18 03:07 UTC: "Can we also build a function to price check uniques that you've hidden to see if they're
/// worth anything?" What it searches: FilterUniquePrices.
/// CLAUDE-CHOICE(red-dot-uniques): a unique base's dot is a unique on it priced over 5 chaos while the base's uniques show nowhere in maps | IMPLIES: the dot
/// needs the button's prices; the Uniques page's tiles no longer take the white base's dot.
/// </summary>
public partial class FilterView
{
    FilterBasePrices? Prices => _host?.BasePrices;
    FilterUniquePrices? UniquePrices => _host?.UniquePrices;

    /// <summary>The unique bases with the red dot: hidden in maps, with a unique on them priced over 5 chaos.</summary>
    HashSet<string> _uniqueDots = new(StringComparer.Ordinal);
    (FilterSim? Sim, IReadOnlyList<(string Base, string Unique)> List) _hidden = (null, []);

    /// <summary>The items with the red dot, by name: worked out on every redraw of the page and after every base the button prices.</summary>
    HashSet<string> _dotted = new(StringComparer.Ordinal);
    bool _pricesHooked;
    (FilterItems? Items, int Searches, int Bases) _planned;

    void HookPrices()
    {
        if (_pricesHooked || Prices is not { } p) return;
        _pricesHooked = true;
        if (UniquePrices is { } u) u.Changed += () => Dispatcher.BeginInvoke(UniquesPriced);
        p.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            if (!_opened || Editor.Sim == null) return;
            _dotted = Dots();
            ShowPricesBar();
            ShowLeftDots();
            ShowClassDots();
            foreach (var row in _gear) PriceRow(row);
            foreach (var t in _rows.SelectMany(r => r.Tiles)) { if (t is BaseTile b) PriceTile(b); else if (_kind != FilterKind.Uniques) t.Dot = _dotted.Contains(t.Item.Name); }
        });
    }

    /// <summary>A hidden unique priced, or the button's pricing started or ended: the bar, the dots, and the Uniques page when it is on screen.</summary>
    void UniquesPriced()
    {
        if (!_opened || Editor.Sim == null) return;
        _uniqueDots = UniqueDots();
        ShowPricesBar();
        ShowLeftDots();
        // A priced base moves up its bracket (they are ordered by price). Not while a tile is dragged: the next redraw catches up.
        if (_kind != FilterKind.Uniques || _dragged != null) return;
        ShowShelves();
        if (_look == null && _picked.Count == 1) ShowSide();
    }

    /// <summary>The uniques the button searches: those on bases whose unique drops show nowhere in maps, worked out once for each state of the filter.</summary>
    IReadOnlyList<(string Base, string Unique)> HiddenUniques()
    {
        if (Editor.Sim is not { } sim || Editor.Items is not { } items) return [];
        if (!ReferenceEquals(_hidden.Sim, sim)) _hidden = (sim, FilterUniquePrices.Hidden(sim, items));
        return _hidden.List;
    }

    /// <summary>The unique bases hidden in maps with a unique on them priced over 5 chaos.</summary>
    HashSet<string> UniqueDots()
    {
        var dots = new HashSet<string>(StringComparer.Ordinal);
        if (UniquePrices is not { } up || Editor.Sim is not { } sim || Editor.Items is not { } items || Chaos is not { } chaos) return dots;
        var line = FilterBasePrices.DotChaos * chaos;
        foreach (var i in items.Of(FilterKind.Uniques))
            if (up.Top(items.Uniques.GetValueOrDefault(i.Name) ?? []) is { } top && top > line && !FilterWhen.Of(sim, i, "Unique", FilterPlace.Maps).Shows) dots.Add(i.Name);
        return dots;
    }

    /// <summary>A unique's price in words: "269 div", "none listed", "not searched (...)".</summary>
    string UniqueWords(UniquePrice p) => p.Ex is { } ex ? _host!.Format(ex) : p.Error.Length > 0 ? $"not searched ({p.Error})" : p.Listed > 0 ? $"{p.Listed} listed, none priced in a known currency" : "none listed";

    /// <summary>A unique's price in full, for a tooltip.</summary>
    string UniqueTip(string unique, UniquePrice p) =>
        $"{unique}, not corrupted: " + (p.Ex is { } ex ? $"{_host!.Format(ex)}, the median of {p.Used} of the cheapest of {p.Listed} listed" : UniqueWords(p)) +
        $"\nsearched {AtWords(p.AtUtc)}, {SellersWords}";

    /// <summary>A unique base's tile on the Uniques page: its best unique's price (the tile's order and its price), each unique's in the tooltip, and the dot.</summary>
    void PriceUniqueTile(LootTile t, string[] on)
    {
        var prices = on.Select(u => (Name: u, Price: UniquePrices?.PriceOf(u))).ToList();
        t.Ex = prices.Max(p => p.Price?.Ex) ?? 0;
        t.Price = t.Ex > 0 ? _host!.FormatShort(t.Ex) : "";
        t.Dot = _uniqueDots.Contains(t.Item.Name);
        t.Tip = t.Name + (prices.All(p => p.Price == null)
            ? $"\n{on.Length} unique{(on.Length == 1 ? "" : "s")}: {string.Join(", ", on)}"
            : "\n" + string.Join("\n", prices.Select(p => $"{p.Name}: {(p.Price is { } x ? UniqueWords(x) : "not priced yet")}")) +
              $"\nsearched {AtWords(prices.Where(p => p.Price != null).Max(p => p.Price!.AtUtc))}, not corrupted, {SellersWords}");
        if (t.Dot) t.Tip += "\nHidden in maps, and a unique on it is worth over 5 chaos.";
    }

    /// <summary>A chaos orb in exalts; null while the exchange has no price for it.</summary>
    double? Chaos => _host!.Price("Chaos Orb") is > 0 and var c ? c : null;

    /// <summary>The items hidden in maps and worth over 5 chaos: a base by its price from the button, anything without a rarity by the exchange's.</summary>
    HashSet<string> Dots()
    {
        var dots = new HashSet<string>(StringComparer.Ordinal);
        if (Editor.Sim is not { } sim || Editor.Items is not { } items || Chaos is not { } chaos) return dots;
        var line = FilterBasePrices.DotChaos * chaos;
        foreach (var i in items.All)
        {
            if (!i.Drops) continue;
            if (FilterBasePrices.Priced(i.Class))
            {
                if (Prices?.Top(i.Name) is { } top && top > line && i.RaritiesShown.Contains("Normal") && !FilterWhen.Of(sim, i, "Normal", FilterPlace.Maps).Shows) dots.Add(i.Name);
            }
            else if (LootKinds.Contains(i.Kind) && _host!.Price(i.Name) is { } ex && ex > line && !FilterWhen.Of(sim, i, null, FilterPlace.Maps).Shows) dots.Add(i.Name);
        }
        return dots;
    }

    /// <summary>The dot on the left list: a kind with a dotted item.</summary>
    void ShowLeftDots()
    {
        if (Editor.Items is not { } items) return;
        var kinds = _dotted.Select(n => items.ByName.GetValueOrDefault(n)?.Kind).ToHashSet();
        if (_uniqueDots.Count > 0) kinds.Add(FilterKind.Uniques);
        foreach (var k in _kinds.Where(k => k.Kind != null)) k.DotShown = kinds.Contains(k.Kind) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The dot on a class's pill: a class with a dotted base.</summary>
    void ShowClassDots()
    {
        if (Editor.Items is not { } items) return;
        var classes = _dotted.Select(n => items.ByName.GetValueOrDefault(n)).Where(i => i?.Kind == _kind).Select(i => i!.Class).ToHashSet(StringComparer.Ordinal);
        foreach (RadioButton b in Classes.Children)
            if (b.Content is StackPanel { Children: [_, Ellipse dot] }) dot.Visibility = classes.Contains((string)b.Tag) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A class's pill: its name, and a red dot kept hidden until a base of it has one.</summary>
    static object PillContent(string name) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Children =
        {
            // An empty style: the app's own TextBlock style would paint it light, white on the picked pill's white (Dillon 12-17: "the wording, because it's white on
            // white when you have it selected, is off"); with none it takes the pill's colour, as the plain name did.
            new TextBlock { Text = name, Style = new Style(typeof(TextBlock)) },
            new Ellipse
            {
                Width = 6, Height = 6, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
                Fill = (Brush)Application.Current.FindResource("VerdictWorse"), ToolTip = "A base here is hidden in maps and worth over 5 chaos",
            },
        },
    };

    // ---- a base's prices on its row or tile ----

    /// <summary>Its prices short: one alone ("151 chaos"), several each with its word ("proj 12 chaos · phys 30 chaos"; a wand's all-spells price has none:
    /// "15 chaos · fire 8 chaos").</summary>
    string Short(IReadOnlyList<BasePrice> prices) => string.Join(" · ", prices.Select(p =>
    {
        var word = prices.Count == 1 || p.Key == "spell" ? "" : p.Key switch { "projectile" => "proj ", "flat" => "phys ", _ => p.Key + " " };
        // CLAUDE-CHOICE(base-price-with-word): the price with its currency's word ("151 chaos", "885 ex"), in his "Prices in" currency | IMPLIES: on a tile the
        // price goes first and the granted skill after it, so the skill is what gets cut short (the tooltip has it whole: "grants ...").
        return word + (p.Ex is { } ex ? _host!.Format(ex) : p.Error.Length > 0 ? "?" : "none");
    }));

    /// <summary>Its prices in full, for the tooltip.</summary>
    string Long(IReadOnlyList<BasePrice> prices, bool dot)
    {
        var lines = prices.Select(p => $"Magic with {p.Words}: " + (p.Ex is { } ex ? $"{_host!.Format(ex)}, the median of {p.Used} of the cheapest of {p.Listed} listed"
            : p.Error.Length > 0 ? $"not searched ({p.Error})" : "none listed")).ToList();
        if (prices.Count > 0) lines.Add($"searched {AtWords(prices.Max(p => p.AtUtc))}, {SellersWords}");
        if (dot) lines.Add("Hidden in maps: its white ones never show there, and it is worth over 5 chaos.");
        return string.Join("\n", lines);
    }

    string SellersWords => "instant buyout or in person, as the Sellers setting says";

    void PriceRow(GearRow row)
    {
        var prices = Prices?.PricesOf(row.Name) ?? [];
        row.Dot = _dotted.Contains(row.Name);
        row.Price = prices.Count == 0 ? "" : " · " + Short(prices);
        row.PriceTip = prices.Count == 0 ? FilterBasePrices.Priced(row.Item.Class) ? "No price yet: Refresh base prices searches it." : "" : Long(prices, row.Dot);
    }

    void PriceTile(BaseTile t)
    {
        var prices = Prices?.PricesOf(t.Item.Name) ?? [];
        t.Dot = _dotted.Contains(t.Item.Name);
        // The price first (Dillon 12-17 21:58 UTC: "Just put them on the actual tiles so we can actually price them."), the skill after it.
        t.Line = prices.Count == 0 ? "" : $"{Short(prices)} · {t.Skill}";
        // A redraw after a new price: the last prices' lines are taken off the tooltip first.
        var cut = t.Tip.IndexOf("\nMagic with ", StringComparison.Ordinal);
        var tip = cut >= 0 ? t.Tip[..cut] : t.Tip;
        t.Tip = prices.Count > 0 ? tip + "\n" + Long(prices, t.Dot) : tip;
    }

    // ---- the button ----

    /// <summary>"today 3:40 pm", "yesterday 9:05 am", "Dec 15, 3:40 pm".</summary>
    static string AtWords(DateTime utc)
    {
        var at = utc.ToLocalTime();
        var time = at.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
        return at.Date == DateTime.Today ? $"today {time}" : at.Date == DateTime.Today.AddDays(-1) ? $"yesterday {time}" : $"{at.ToString("MMM d", CultureInfo.InvariantCulture)}, {time}";
    }

    /// <summary>How many bases and searches one press makes, worked out once for the items read.</summary>
    (int Searches, int Bases) Planned()
    {
        if (Editor.Items is not { } items || GameMods.Current is not { } mods) return (0, 0);
        if (!ReferenceEquals(_planned.Items, items))
        {
            var asks = items.All.Where(FilterBasePrices.Wanted).Select(i => FilterBasePrices.AsksFor(mods, i).Count).Where(n => n > 0).ToList();
            _planned = (items, asks.Sum(), asks.Count);
        }
        return (_planned.Searches, _planned.Bases);
    }

    /// <summary>About how many minutes searches take, leaving 40% of the site's limit free (30 searches in 5 minutes), to 5 minutes.</summary>
    static double Minutes(int searches) => Math.Max(5, Math.Round(searches / (30 * (1 - PoE2PriceTool.Monitoring.MonitorService.Reserve)) * 5 / 5.0) * 5);

    void ShowPricesBar()
    {
        if (_kind == FilterKind.Uniques) { ShowUniquePricesBar(); return; }
        PricesButton.IsEnabled = true;
        var shown = Prices != null && _kind is FilterKind.Weapons or FilterKind.Armour;
        PricesBar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;
        var p = Prices!;
        var (searches, bases) = Planned();
        if (p.Running)
        {
            PricesWhen.Text = $"Pricing bases: {p.Done} of {p.Searches} searches";
            PricesButton.Content = "Stop";
            PricesButton.ToolTip = "Stops the pricing; the prices found so far stay. Pressed again, it carries on where it stopped.";
            return;
        }
        var minutes = Math.Round(searches / (30 * (1 - PoE2PriceTool.Monitoring.MonitorService.Reserve)) * 5 / 5.0) * 5;
        if (p.Unfinished is { } left)
        {
            // The press that did not run through is kept; the button carries it on.
            var rest = Math.Max(0, searches - left.Searches);
            PricesWhen.Text = $"Base pricing stopped at {left.Bases} of {bases} bases (started {AtWords(left.StartedUtc)})";
            PricesButton.Content = $"Resume base prices ({Math.Max(0, bases - left.Bases)} left)";
            PricesButton.ToolTip = $"Carries on where the pricing stopped: the {Math.Max(0, bases - left.Bases)} bases not priced yet, {rest} searches, about " +
                                   $"{Math.Max(5, Math.Round(rest / (30 * (1 - PoE2PriceTool.Monitoring.MonitorService.Reserve)) * 5 / 5.0) * 5):0} minutes. The {left.Bases} " +
                                   "bases already priced keep their prices. Every price is saved as soon as it is found, so a stop or a closed app loses nothing.";
            return;
        }
        PricesWhen.Text = p.FromUtc is { } from ? $"Base prices from {AtWords(from)}" : "No base prices yet";
        PricesButton.Content = "Refresh base prices";
        PricesButton.ToolTip = $"Searches the trade site again for {bases} bases: every weapon and armour base from level 65, and every wand, sceptre, staff and quiver - what a " +
                               $"magic one with its roll sells for ({SellersWords}). {searches} searches, about {minutes:0} minutes: it leaves 40% of the site's limit free for your own " +
                               "price checks, and you can stop it. Only this button searches; opening the page never does.";
    }

    /// <summary>The Uniques page's bar: the button that prices the uniques hidden in maps.</summary>
    void ShowUniquePricesBar()
    {
        PricesBar.Visibility = UniquePrices != null ? Visibility.Visible : Visibility.Collapsed;
        if (UniquePrices is not { } u) return;
        PricesButton.IsEnabled = true;
        if (u.Running)
        {
            PricesWhen.Text = $"Pricing hidden uniques: {u.Done} of {u.Searches}";
            PricesButton.Content = "Stop";
            PricesButton.ToolTip = "Stops the pricing; the prices found so far stay. Pressed again, it carries on where it stopped.";
            return;
        }
        var hidden = HiddenUniques();
        var bases = hidden.Select(h => h.Base).Distinct(StringComparer.Ordinal).Count();
        if (u.Unfinished is { } left && hidden.Count > 0)
        {
            // The press that did not run through is kept; the button carries it on.
            var rest = hidden.Count(h => u.PriceOf(h.Unique) is not { Error: "" } p || p.AtUtc < left.StartedUtc);
            PricesWhen.Text = $"Unique pricing stopped at {hidden.Count - rest} of {hidden.Count} hidden uniques (started {AtWords(left.StartedUtc)})";
            PricesButton.Content = $"Resume unique prices ({rest} left)";
            PricesButton.ToolTip = $"Carries on where the pricing stopped: the {rest} hidden uniques not priced yet, {rest} searches, about {Minutes(rest):0} minutes. The " +
                                   $"{hidden.Count - rest} already priced keep their prices. Every price is saved as soon as it is found, so a stop or a closed app loses nothing.";
            return;
        }
        PricesWhen.Text = u.FromUtc is { } from ? $"Hidden uniques priced {AtWords(from)}" : "No unique prices yet";
        PricesButton.Content = $"Price hidden uniques ({hidden.Count})";
        PricesButton.IsEnabled = hidden.Count > 0;
        PricesButton.ToolTip = hidden.Count == 0 ? "Every unique shows in maps: none is hidden, so none is priced."
            : $"Searches the trade site for the {hidden.Count} uniques you hide in maps (on {bases} bases): what one sells for, not corrupted - the median of the " +
              $"cheapest listed ({SellersWords}). {hidden.Count} searches, about {Minutes(hidden.Count):0} minutes: it leaves 40% of the site's limit free for your " +
              "own price checks, and you can stop it. A base with a unique over 5 chaos gets the red dot. Only this button searches; opening the page never does.";
    }

    void Prices_Click(object sender, RoutedEventArgs e)
    {
        if (_kind == FilterKind.Uniques)
        {
            if (UniquePrices is not { } u) return;
            if (u.Running) { u.Stop(); return; }
            var hidden = HiddenUniques();
            // A check run never searches the trade site.
            if (_host!.Test) { Log.Info($"FILTER page: {PricesButton.Content} pressed (a check run searches nothing); it would search {hidden.Count} uniques on {hidden.Select(h => h.Base).Distinct().Count()} bases, first {string.Join(", ", hidden.Take(8).Select(h => h.Unique))}"); return; }
            _ = u.RefreshAsync(hidden.Select(h => h.Unique).ToList());
            ShowPricesBar();
            return;
        }
        if (Prices is not { } p || Editor.Items is not { } items) return;
        if (p.Running) { p.Stop(); return; }
        // A check run never searches the trade site.
        if (_host!.Test) { Log.Info($"FILTER page: {PricesButton.Content} pressed (a check run searches nothing)"); return; }
        _ = p.RefreshAsync(items.All);
        ShowPricesBar();
    }
}
