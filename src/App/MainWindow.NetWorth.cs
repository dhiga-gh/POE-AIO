using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 96 - the Net worth card on the Stash tabs page. Dillon 12-21 08:35 UTC: "I would love to get like a net worth calculator. The idea would just be
/// that you just Control-C a bunch of stacks of things in game. It'd be currency and things like that, so it wouldn't be like items you have to look up.
/// But then it just adds them together so you can see how much money you have. You could throw it inside the stash tabs if you wanted to add like a semi
/// whatever."
/// CLAUDE'S READING (not his words): "a semi whatever" read as a section of the Stash tabs page - the card under Price brackets.
/// How it works: "Count my copies" on, each Ctrl+C in the game is a stack counted here (CopiedTextAsync sends it to CountCopy) instead of a price check;
/// the stacks of one item are one row; every row is priced at the Currency Exchange rate the title bar uses (Rates.ByName, no trade search), and the
/// total is in the currency "Prices in" chose. The list is kept in data/net-worth.json (Pricing/NetWorth.cs).
/// CLAUDE-CHOICE(net-worth-switch-off-at-start): "Count my copies" is off each time the app opens | IMPLIES: a Ctrl+C is a price check until he turns
/// it on; the counted list itself is kept.
/// CLAUDE-CHOICE(net-worth-stays-behind): a counted copy does not bring the app forward or change its page | IMPLIES: he copies stack after stack in the
/// game with the keyboard staying there, and looks at the card after.
/// </summary>
public partial class MainWindow
{
    NetWorthList? _netWorth;

    /// <summary>The counted stacks, read from data/net-worth.json the first time they are needed; a check run writes nothing.</summary>
    NetWorthList NetWorth
    {
        get
        {
            if (_netWorth is not null) return _netWorth;
            _netWorth = new NetWorthList { SaveChanges = !TestMode };
            _netWorth.Load();
            return _netWorth;
        }
    }

    bool NetWorthCounting => NetWorthCountBox.IsChecked == true;

    /// <summary>What the card says under the switch about the last copy (counted, or why not), until the next one.</summary>
    string? _netWorthNote;

    DispatcherTimer? _netWorthClearWait;

    void NetWorthCount_Click(object sender, RoutedEventArgs e)
    {
        _netWorthNote = null;
        Log.Info(NetWorthCounting ? "Net worth: counting copies - each Ctrl+C is a stack counted, not price checked" : "Net worth: counting off - a Ctrl+C is price checked again");
        ShowNetWorth();
    }

    /// <summary>
    /// The Currency Exchange's name and rate for a copy: the type line first, then the base type (as the price check finds a currency's rate,
    /// ItemPricer.ExchangeRate). With no rate the name is the copy's own.
    /// </summary>
    (string Name, Rate? Rate) NetWorthRate(CopiedItem c)
    {
        var rate = _e.Rates.ByName(c.TypeLine) ?? _e.Rates.ByName(c.BaseType);
        var own = c.TypeLine.Length > 0 ? c.TypeLine : c.BaseType;
        return (rate is { Name.Length: > 0 } ? rate.Name : own, rate);
    }

    /// <summary>A rate by a counted stack's name (the name is the exchange's own when it had a rate at the copy).</summary>
    Rate? NetWorthRateOf(string name) => _e.Rates.ByName(name);

    /// <summary>
    /// One Ctrl+C while counting.
    /// CLAUDE-CHOICE(net-worth-what-counts): a unique, rare or magic item is not counted (the card says so: they are items to look up, his "it wouldn't be
    /// like items you have to look up"); anything else is counted at its stack size, priced if the Currency Exchange trades it, else listed with "no
    /// Currency Exchange price" and left out of the total | IMPLIES: a white base or a Waystone copied while counting is a row with no price; turn the
    /// switch off to price check it.
    /// CLAUDE-CHOICE(net-worth-repeat): the same text again within 2 seconds is one copy, as for a price check (copy-repeat) | IMPLIES: two stacks with the
    /// very same text (two stacks of 20 Exalted Orbs) copied within 2 seconds count once - "Undo last stack" and the row's count show it.
    /// </summary>
    void CountCopy(CopiedItem copied)
    {
        var shown = copied.Name.Length > 0 ? copied.Name : copied.TypeLine.Length > 0 ? copied.TypeLine : copied.BaseType;
        if (copied.Rarity is "Unique" or "Rare" or "Magic")
        {
            _netWorthNote = $"{shown} was not counted: a {copied.Rarity.ToLowerInvariant()} item is priced on Price check (turn \"Count my copies\" off, then Ctrl+C it).";
            Log.Info($"Net worth: {shown} not counted (a {copied.Rarity.ToLowerInvariant()} item)");
            ShowNetWorth();
            return;
        }
        var (name, rate) = NetWorthRate(copied);
        var count = Math.Max(1, copied.StackSize);
        var why = NetWorth.Add(name, count);
        _netWorthNote = why ?? $"Counted {count.ToString("N0", CultureInfo.InvariantCulture)} {name}" +
            (rate is null ? " - no Currency Exchange price, so it is not in the total." : $" ({_e.Format(rate.Ex * count)}).");
        Log.Info($"Net worth: counted {count} {name} ({(rate is null ? "no Currency Exchange price" : _e.Format(rate.Ex * count))}); {NetWorth.Stacks.Count} stacks counted");
        ShowNetWorth();
    }

    void NetWorthUndo_Click(object sender, RoutedEventArgs e)
    {
        var last = NetWorth.UndoLast();
        _netWorthNote = last is null ? null : $"Took off the last stack: {last.Count.ToString("N0", CultureInfo.InvariantCulture)} {last.Name}.";
        if (last is not null) Log.Info($"Net worth: the last stack taken off ({last.Count} {last.Name})");
        ShowNetWorth();
    }

    /// <summary>
    /// CLAUDE-CHOICE(net-worth-clear-twice): "Clear" asks once on the button itself ("Clear all 12 stacks?") for 4 seconds, and only a second press clears |
    /// IMPLIES: one stray click never loses a count; there is no undo of a Clear.
    /// </summary>
    void NetWorthClear_Click(object sender, RoutedEventArgs e)
    {
        if (NetWorth.Stacks.Count == 0) return;
        if (_netWorthClearWait is null)
        {
            NetWorthClearButton.Content = $"Clear all {NetWorth.Stacks.Count} stack{(NetWorth.Stacks.Count == 1 ? "" : "s")}?";
            _netWorthClearWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _netWorthClearWait.Tick += (_, _) => EndClearWait();
            _netWorthClearWait.Start();
            return;
        }
        EndClearWait();
        var n = NetWorth.Stacks.Count;
        NetWorth.Clear();
        _netWorthNote = $"Cleared: {n} stack{(n == 1 ? "" : "s")} taken off.";
        Log.Info($"Net worth: cleared ({n} stacks)");
        ShowNetWorth();
    }

    void EndClearWait()
    {
        _netWorthClearWait?.Stop();
        _netWorthClearWait = null;
        NetWorthClearButton.Content = "Clear";
    }

    /// <summary>
    /// The card drawn again: the rows, the total, the words. Called when a stack is counted or taken off, and with the title bar (ShowHeader), so a new
    /// hour's rates and a change of "Prices in" reach it.
    /// CLAUDE-CHOICE(net-worth-order): the rows dearest first by their worth now; rows with no price last, in the order counted | IMPLIES: what holds the
    /// most of his money is at the top.
    /// </summary>
    void ShowNetWorth()
    {
        var list = NetWorth;
        var rows = list.Rows.Select(r => (Row: r, Rate: NetWorthRateOf(r.Name))).ToList();
        var priced = rows.Where(t => t.Rate is not null).OrderByDescending(t => t.Rate!.Ex * t.Row.Count).ToList();
        var unpriced = rows.Where(t => t.Rate is null).ToList();
        var total = priced.Sum(t => t.Rate!.Ex * t.Row.Count);

        NetWorthRows.Children.Clear();
        foreach (var (row, rate) in priced.Concat(unpriced)) NetWorthRows.Children.Add(NetWorthRowView(row, rate));

        NetWorthTotal.Text = priced.Count == 0 ? "-" : _e.Format(total);
        NetWorthTotal.Foreground = priced.Count == 0 ? (Brush)FindResource("OnSurfaceMuted") : PriceBrush(total);
        NetWorthTotalIcon.Source = priced.Count == 0 ? null : StashCurrencyIcon(total);
        NetWorthTotalIcon.Visibility = NetWorthTotalIcon.Source is null ? Visibility.Collapsed : Visibility.Visible;

        var stacks = list.Stacks.Count;
        NetWorthSub.Text = list.LoadError is not null ? $"{NetWorthList.FileName} could not be read"
            : stacks == 0 ? "nothing counted yet"
            : $"{stacks} stack{(stacks == 1 ? "" : "s")} of {rows.Count} item{(rows.Count == 1 ? "" : "s")}" +
              (unpriced.Count > 0 ? $" · {unpriced.Count} with no price" : "") +
              (_e.Rates.AsOfUtc == default ? "" : $" · prices as of {_e.Rates.AsOfUtc.ToLocalTime():HH:mm}");
        NetWorthCountSub.Text = NetWorthCounting
            ? "On: each Ctrl+C in the game adds that stack here. Nothing is price checked or searched until you turn this off."
            : "Off: a Ctrl+C is price checked as usual. Turn it on, then Ctrl+C each stack in the game.";
        var note = list.LoadError is not null
            ? $"{NetWorthList.FileName} could not be read ({list.LoadError}), so nothing is counted or saved over it. Correct the file or move it away, then start the app again."
            : _netWorthNote;
        NetWorthNote.Text = note ?? "";
        NetWorthNote.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
        NetWorthUndoButton.IsEnabled = list.LoadError is null && stacks > 0;
        NetWorthClearButton.IsEnabled = list.LoadError is null && stacks > 0;
        // net-worth-card-place: while nothing is counted the card is its title and the switch only.
        NetWorthScroll.Visibility = NetWorthButtons.Visibility = stacks > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (TestMode) Log.Info($"NET WORTH: {_e.Format(total)} from {stacks} stacks ({string.Join(", ", priced.Concat(unpriced).Select(t => $"{t.Row.Name} x{t.Row.Count}{(t.Rate is null ? " no price" : $" {_e.Format(t.Rate.Ex * t.Row.Count)}")}"))})");
    }

    /// <summary>One row: the item, how many in how many stacks and the price of one; at the right its worth and ✕.</summary>
    FrameworkElement NetWorthRowView(NetWorthRow row, Rate? rate)
    {
        Brush Res(string key) => (Brush)FindResource(key);
        double Size(string key) => (double)FindResource(key);
        var count = row.Count.ToString("N0", CultureInfo.InvariantCulture);
        var bubble = new Border { Style = (Style)FindResource("Bubble") };
        var dock = new DockPanel();

        var remove = new Button
        {
            Content = "✕", ToolTip = $"Take every {row.Name} counted off ({row.Stacks} stack{(row.Stacks == 1 ? "" : "s")})",
            Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(6, 0, 0, 0), FontSize = 12, MinHeight = 0, Height = 22,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center,
        };
        remove.Click += (_, _) =>
        {
            var n = NetWorth.Remove(row.Name);
            _netWorthNote = n == 0 ? null : $"Took off {row.Name} ({n} stack{(n == 1 ? "" : "s")}).";
            if (n > 0) Log.Info($"Net worth: {row.Name} taken off ({n} stacks)");
            ShowNetWorth();
        };
        DockPanel.SetDock(remove, Dock.Right);
        dock.Children.Add(remove);

        var worth = rate is null ? (double?)null : rate.Ex * row.Count;
        var price = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        if (worth is { } w && StashCurrencyIcon(w) is { } icon)
            price.Children.Add(new Image { Source = icon, Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        price.Children.Add(new TextBlock
        {
            Text = worth is null ? "no price" : _e.Format(worth), FontSize = Size("BodyMd"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = worth is { } v ? PriceBrush(v) : Res("OnSurfaceFaint"),
        });
        DockPanel.SetDock(price, Dock.Right);
        dock.Children.Add(price);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock
        {
            Text = row.Name, FontSize = Size("BodyMd"), FontWeight = FontWeights.SemiBold, Foreground = Res("OnSurface"), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        words.Children.Add(new TextBlock
        {
            Text = $"{count}{(row.Stacks > 1 ? $" in {row.Stacks} stacks" : "")} · {(rate is null ? "no Currency Exchange price" : $"{_e.Format(rate.Ex)} each")}",
            FontSize = Size("LabelSm"), Foreground = Res("OnSurfaceMuted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
        });
        dock.Children.Add(words);
        bubble.Child = dock;
        return bubble;
    }

    // ---------- check runs only ----------
    // CLAUDE-CHOICE(net-worth-check-hook): POE2PT_NET_WORTH=<file> (a check run, TestMode, only) turns "Count my copies" on and counts each copied text
    // in the file - the copies split by lines of "=====" - as a Ctrl+C would, then shows the Stash tabs page | IMPLIES: the player's app never runs it;
    // nothing is written (a check run's list is never saved).
    void NetWorthCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_NET_WORTH") is not { Length: > 0 } file) return;
        try
        {
            NetWorthCountBox.IsChecked = true;
            var texts = File.ReadAllText(file).Replace("\r\n", "\n").Split("\n=====\n", StringSplitOptions.RemoveEmptyEntries);
            foreach (var text in texts)
                if (CopiedItemParser.LooksLikeItem(text) && CopiedItemParser.Parse(text) is { } copied) CountCopy(copied);
            Pages.SelectedItem = StashPage;
        }
        catch (Exception ex)
        {
            Log.Error("net worth", "the check copies were not counted", ex);
        }
    }
}
