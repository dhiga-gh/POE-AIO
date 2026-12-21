using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using PoE2PriceTool.Config;
using PoE2PriceTool.Live;

namespace PoE2PriceTool.App;

/// <summary>
/// The Item search page's left pane (T59): two parts - on top the title, the Search history and this search's setup in their own ScrollViewer; under
/// them the Item searches list with its head and expand button, never scrolled away (list-pinned-under-pane). Dillon 12-07 15:48 UTC: "Some weird
/// compression here on the left side. It like is getting so small you can't really scroll through it. I'm a bit worried that eventually this little
/// expand button is going to go away with it all." FOUND (VERIFIED in MainWindow.xaml before round 17): the list was a DockPanel's last child under the
/// setup docked on top, so it had only what the setup left - nothing in a short window - with its head and expand button squeezed with it.
/// The list part gets its need - all of it, up to LowerLeast (its head and three live cards) - or 60% of a very short pane, and more when the top part
/// leaves room; the top part the rest. SideBySide (the full-page view): the list part a strip SideWidth wide on the left, the page's height, and the
/// top part - the title and the Search history - the rest of the page beside it (T84). Dillon 12-07 18:1x UTC: "it feels like a lot of wasted space if
/// that's fully preserved for the live searches. To be honest, I'd rather it be more focused on your past searches than the live searches, because the
/// live searches already get tabs across the top".
/// CLAUDE-CHOICE(expanded-history-wide): in the full-page view the history takes the big area and the live searches' list a SideWidth (480 px) strip on
/// the left, one card across, its head and expand button where the page's left pane is; before T84 the history was the 480 px side and the list the
/// rest, three across | IMPLIES: the live searches' cards in the full-page view stand one above another in the strip (still with their sellers, as
/// the full-page view drew them); the history's cards fill the rest (LiveHistoryPanel).
/// </summary>
public sealed class LivePanePanel : Panel
{
    public static readonly DependencyProperty LowerLeastProperty = DependencyProperty.Register(nameof(LowerLeast), typeof(double), typeof(LivePanePanel),
        new FrameworkPropertyMetadata(400.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty UpperLeastProperty = DependencyProperty.Register(nameof(UpperLeast), typeof(double), typeof(LivePanePanel),
        new FrameworkPropertyMetadata(160.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty SideBySideProperty = DependencyProperty.Register(nameof(SideBySide), typeof(bool), typeof(LivePanePanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty SideWidthProperty = DependencyProperty.Register(nameof(SideWidth), typeof(double), typeof(LivePanePanel),
        new FrameworkPropertyMetadata(480.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The list part's least height when it has that much to show (list-pinned-under-pane).</summary>
    public double LowerLeast { get => (double)GetValue(LowerLeastProperty); set => SetValue(LowerLeastProperty, value); }
    /// <summary>The top part's least height while the pane is tall enough to leave it.</summary>
    public double UpperLeast { get => (double)GetValue(UpperLeastProperty); set => SetValue(UpperLeastProperty, value); }
    public bool SideBySide { get => (bool)GetValue(SideBySideProperty); set => SetValue(SideBySideProperty, value); }
    public double SideWidth { get => (double)GetValue(SideWidthProperty); set => SetValue(SideWidthProperty, value); }

    const double SideGap = 24;
    double _upper;

    protected override Size MeasureOverride(Size available)
    {
        if (InternalChildren.Count != 2) return new Size(0, 0);
        UIElement top = InternalChildren[0], list = InternalChildren[1];
        double w = available.Width, h = available.Height;
        if (SideBySide && !double.IsInfinity(w))
        {
            list.Measure(new Size(Math.Min(SideWidth, w), h));
            top.Measure(new Size(Math.Max(0, w - SideWidth - SideGap), h));
            return new Size(w, double.IsInfinity(h) ? Math.Max(top.DesiredSize.Height, list.DesiredSize.Height) : h);
        }
        list.Measure(new Size(w, double.PositiveInfinity));
        top.Measure(new Size(w, double.PositiveInfinity));
        if (double.IsInfinity(h)) // nothing bounds the pane: both whole
        {
            _upper = top.DesiredSize.Height;
            return new Size(w, top.DesiredSize.Height + list.DesiredSize.Height);
        }
        var need = Math.Min(LowerLeast, list.DesiredSize.Height);
        var least = Math.Min(need, Math.Max(h - UpperLeast, h * 0.6));
        var lower = Math.Floor(Math.Max(least, h - top.DesiredSize.Height));
        _upper = Math.Max(0, h - lower);
        top.Measure(new Size(w, _upper));
        list.Measure(new Size(w, lower));
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count != 2) return final;
        UIElement top = InternalChildren[0], list = InternalChildren[1];
        if (SideBySide)
        {
            var side = Math.Min(SideWidth, final.Width);
            list.Arrange(new Rect(0, 0, side, final.Height));
            top.Arrange(new Rect(side + SideGap, 0, Math.Max(0, final.Width - side - SideGap), final.Height));
            return final;
        }
        var upper = Math.Min(_upper, final.Height);
        top.Arrange(new Rect(0, 0, final.Width, upper));
        list.Arrange(new Rect(0, upper, final.Width, Math.Max(0, final.Height - upper)));
        return final;
    }
}

/// <summary>
/// The Search history's rows (T84): a day's or an hour's head takes a whole row; the kept searches' cards under it stand side by side, as many across
/// as fit ColumnWidth (one in the page's narrow pane, as before - a plain list).
/// CLAUDE-CHOICE(history-cards-columns): in the full-page view the cards of an hour fill rows of ColumnWidth (380 px) columns, left to right, newest
/// first as the list reads, each card as tall as its own words | IMPLIES: at 1920x1080 three cards stand across; an open hour's cards read along
/// the row, then down.
/// </summary>
public sealed class LiveHistoryPanel : Panel
{
    public double ColumnWidth { get; set; } = 380;
    const double Gap = 12;
    readonly List<Rect> _places = [];
    double _measuredWidth = double.NaN;

    protected override Size MeasureOverride(Size available)
    {
        _measuredWidth = available.Width;
        return Lay(available.Width, true);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Lay(final.Width, final.Width != _measuredWidth);
        for (var i = 0; i < InternalChildren.Count && i < _places.Count; i++) InternalChildren[i].Arrange(_places[i]);
        return final;
    }

    Size Lay(double w, bool measure)
    {
        _places.Clear();
        var finite = !double.IsInfinity(w);
        var columns = finite ? Math.Max(1, (int)Math.Floor((w + Gap) / (ColumnWidth + Gap))) : 1;
        var columnWidth = finite ? (w - Gap * (columns - 1)) / columns : double.PositiveInfinity;
        double y = 0, rowHeight = 0, widest = 0;
        var column = 0;
        void EndRow()
        {
            if (column == 0) return;
            y += rowHeight;
            rowHeight = 0;
            column = 0;
        }
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { _places.Add(new Rect(0, y, 0, 0)); continue; }
            if (columns == 1 || child is FrameworkElement { DataContext: LiveHistoryHead })
            {
                EndRow();
                if (measure) child.Measure(new Size(w, double.PositiveInfinity));
                _places.Add(new Rect(0, y, finite ? w : child.DesiredSize.Width, child.DesiredSize.Height));
                y += child.DesiredSize.Height;
                widest = Math.Max(widest, child.DesiredSize.Width);
                continue;
            }
            if (measure) child.Measure(new Size(columnWidth, double.PositiveInfinity));
            _places.Add(new Rect(column * (columnWidth + Gap), y, columnWidth, child.DesiredSize.Height));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (++column == columns) EndRow();
        }
        EndRow();
        return new Size(finite ? w : widest, y);
    }
}

/// <summary>A day's or an hour's head in the Search history (T61): its name, how many searches, its fold arrow; kept and brought up to date in place.</summary>
public abstract class LiveHistoryHead : INotifyPropertyChanged
{
    public string Key { get; init; } = "";
    string _name = "", _count = "", _chevron = "", _note = "", _tip = "";
    public string Name { get => _name; set => Set(ref _name, value); }
    public string CountText { get => _count; set => Set(ref _count, value); }
    /// <summary>The fold arrow (Segoe Fluent, as the Compendium's sections: ChevronRight folded, ChevronDown open).</summary>
    public string Chevron { get => _chevron; set => Set(ref _chevron, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
    public string Tip { get => _tip; set => Set(ref _tip, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    void Set(ref string field, string value, [CallerMemberName] string name = "")
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class LiveHistoryDay : LiveHistoryHead;

public sealed class LiveHistoryHour : LiveHistoryHead;

/// <summary>The Search history's rows: a day's or an hour's head drawn bare (never picked), a kept search's card as the list's cards are.</summary>
public sealed class LiveHistoryStyles : StyleSelector
{
    public Style? Head { get; set; }
    public Style? Card { get; set; }
    public override Style? SelectStyle(object item, DependencyObject container) => item is LiveHistoryHead ? Head : Card;
}

/// <summary>
/// T61, the Search history at the top of the Item search page's left pane - Dillon 12-07 15:48 UTC: "at the top of this item search pane, like a search
/// history. I'd love to put sections in here too for like the day. And then like subsections for the hour that you ran it. So it's a bit easier to go
/// through. They start collapse sort of thing, and then you expand them. And then add an expand all button. Or expand, like if you expand the day, it
/// expands all the things within that day sort of thing. And we could also add a little search in there."
/// The lead's reading (round 17): the history holds the kept (not live) searches, by when each was kept or last run (KeptSearch.WhenUtc); the live
/// searches stay in the Item searches list; the search box filters by name and lines. T62 (a search opened from it gets a tab of its own) is OpenKept.
/// </summary>
public partial class MainWindow
{
    /// <summary>The history's rows in order: day heads, hour heads and kept cards (only those of open days and hours are in it).</summary>
    readonly ObservableCollection<object> _historyRows = [];
    /// <summary>Each kept search's card, kept while it is in the store so a card (its selection, its buttons) is never rebuilt under a click.</summary>
    readonly Dictionary<KeptSearch, KeptSearchRow> _historyCards = [];
    readonly Dictionary<string, LiveHistoryHead> _historyHeads = [];
    /// <summary>The days and hours he opened ("d:yyyy-MM-dd", "h:yyyy-MM-dd HH"); none at the start (his "They start collapse").</summary>
    readonly HashSet<string> _historyOpen = [];
    /// <summary>While words are typed: the days and hours he folded in this search (history-search-opens-matches).</summary>
    readonly HashSet<string> _historySearchFolded = [];
    string[] _historyWords = [];
    /// <summary>The days shown and the hours in each, newest first (Expand all, a day's click).</summary>
    List<(string Day, List<string> Hours)> _historyKeys = [];

    /// <summary>
    /// Round 97 - Dillon 12-21 UTC (a picture of SEARCH HISTORY 459, Today to Saturday Dec 12): "right now it's like showing you all the days you've done
    /// searches, and so it kind of like obscures everything, so it's hard to see. Can we make it show so it shows only like the 2 most recent days, and
    /// then the rest are kind of like in a collapsible heading?"
    /// CLAUDE-CHOICE(history-older-head): the two newest days that have searches show as before; every older day goes under one "Older" head (its days
    /// count on the right, its searches in its chip), folded at the start; opened, the older days show folded, each opened as before; Expand all and
    /// the history's search open it as they open the days | IMPLIES: with no search for a week, the two newest days shown are a week old; a day with
    /// no search never counts as one of the two.
    /// </summary>
    const int HistoryRecentDays = 2;
    const string HistoryOlderKey = "o:older";
    bool _historyHasOlder;

    static string HistoryDayKey(DateTime localDay) => "d:" + localDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string HistoryHourKey(DateTime localHour) => "h:" + localHour.ToString("yyyy-MM-dd HH", CultureInfo.InvariantCulture);

    /// <summary>
    /// A day or an hour is open: he opened it, or (words typed) it has a match he did not fold.
    /// CLAUDE-CHOICE(history-search-opens-matches): while words are typed in the history's search, every day and hour with a match shows open, and a
    /// click folds or opens it for that search only (as the Compendium's search, compendium-search-opens-matches); emptying the box gives back the folds
    /// he had | IMPLIES: typing never needs a click to see what matched; the folds made during a search are forgotten when the words change.
    /// </summary>
    bool HistoryIsOpen(string key) => _historyWords.Length > 0 ? !_historySearchFolded.Contains(key) : _historyOpen.Contains(key);

    /// <summary>
    /// The Search history kept to the store: the kept searches not live, newest run first, in a band per day and a head per hour, the cards of the open
    /// hours drawn (at most _keptDrawn, kept-list-ceiling); then Load more, the line for an empty history and the Clear bar.
    /// CLAUDE-CHOICE(history-day-names): a day is "Today" or "Yesterday" with its date on the right, an older one its weekday and date ("Friday, Dec 4");
    /// an hour is "08:00 - 09:00" in the PC's own time | IMPLIES: a search run at 23:30 and opened again at 00:10 is under two days.
    /// CLAUDE-CHOICE(history-new-keeps-as-set): a search kept or run while the app is open goes into its hour as the sections stand (folded unless he
    /// opened that hour); only a search opened from the history itself has its day and hour opened, so the card he pressed stays in sight
    /// (history-open-shows-it) | IMPLIES: a new search shows as one more in Today's count, not as an open card, until he opens the hour.
    /// </summary>
    void SyncKeptRows()
    {
        if (!ReferenceEquals(LiveHistoryList.ItemsSource, _historyRows)) LiveHistoryList.ItemsSource = _historyRows;
        if (_kept is not { } store)
        {
            LiveKeptMoreButton.Visibility = Visibility.Collapsed;
            LiveClearBar.Visibility = Visibility.Collapsed;
            LiveHistoryList.Visibility = Visibility.Collapsed;
            LiveHistoryEmpty.Text = "The search history did not start (kept-searches.json) - the log says why.";
            LiveHistoryEmpty.Visibility = Visibility.Visible;
            return;
        }
        var notLive = store.Searches.Where(k => RunOf((k.League, k.SearchId)) is null).ToList();
        _keptNotLive = notLive.Count;
        var matches = _historyWords.Length == 0 ? notLive : notLive.Where(HistoryMatches).ToList();
        var rows = new List<object>();
        var drawn = new List<KeptSearchRow>();
        var keys = new List<(string Day, List<string> Hours)>();
        int cards = 0, waiting = 0;
        var days = matches.OrderByDescending(k => k.WhenUtc).GroupBy(k => k.WhenUtc.ToLocalTime().Date).ToList();
        _historyHasOlder = days.Count > HistoryRecentDays;
        var olderOpen = HistoryIsOpen(HistoryOlderKey);
        for (var i = 0; i < days.Count; i++)
        {
            var day = days[i];
            var dayKey = HistoryDayKey(day.Key);
            var hours = day.GroupBy(k => k.WhenUtc.ToLocalTime().Hour).ToList(); // newest hour first (the day's order)
            keys.Add((dayKey, hours.Select(h => HistoryHourKey(day.Key.AddHours(h.Key))).ToList()));
            // Round 97 (his words at HistoryRecentDays): the days after the newest two under one "Older" head, folded until he opens it.
            if (i == HistoryRecentDays)
            {
                var older = days.Skip(HistoryRecentDays).ToList();
                rows.Add(HistoryHead<LiveHistoryDay>(HistoryOlderKey, "Older", $"{older.Count} days", older.Sum(d => d.Count()), olderOpen,
                    olderOpen ? "A click folds the older days" : "A click shows the older days, each folded"));
            }
            if (i >= HistoryRecentDays && !olderOpen) continue;
            var dayOpen = HistoryIsOpen(dayKey);
            var (dayName, dayNote) = HistoryDayName(day.Key);
            rows.Add(HistoryHead<LiveHistoryDay>(dayKey, dayName, dayNote, day.Count(), dayOpen,
                dayOpen ? "A click folds this day" : "A click opens this day and every hour in it"));
            if (!dayOpen) continue;
            foreach (var hour in hours)
            {
                var start = day.Key.AddHours(hour.Key);
                var hourKey = HistoryHourKey(start);
                var hourOpen = HistoryIsOpen(hourKey);
                rows.Add(HistoryHead<LiveHistoryHour>(hourKey, $"{start:HH}:00 - {start.AddHours(1):HH}:00", "", hour.Count(), hourOpen,
                    hourOpen ? "A click folds this hour" : "A click opens this hour"));
                if (!hourOpen) continue;
                foreach (var kept in hour)
                {
                    if (cards >= _keptDrawn)
                    {
                        waiting++;
                        continue;
                    }
                    var card = HistoryCardOf(kept);
                    rows.Add(card);
                    drawn.Add(card);
                    cards++;
                }
            }
        }
        _historyKeys = keys;
        SyncHistoryRows(rows);
        _keptRows.Clear();
        foreach (var card in drawn) _keptRows.Add(card);
        foreach (var gone in _historyCards.Keys.Where(k => !store.Searches.Contains(k)).ToList()) _historyCards.Remove(gone);
        var shownHeads = rows.OfType<LiveHistoryHead>().Select(h => h.Key).ToHashSet();
        foreach (var gone in _historyHeads.Keys.Where(k => !shownHeads.Contains(k)).ToList()) _historyHeads.Remove(gone);

        LiveKeptMoreButton.Visibility = waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveKeptMoreButton.Content = $"Load more  ·  {Math.Min(KeptPage, waiting)} of {waiting} more in the open hours";
        LiveHistoryLabel.Text = _historyWords.Length > 0 ? $"SEARCH HISTORY  ·  {matches.Count} OF {notLive.Count}"
            : notLive.Count > 0 ? $"SEARCH HISTORY  ·  {notLive.Count}" : "SEARCH HISTORY";
        LiveHistoryEmpty.Text = notLive.Count == 0 ? "Nothing kept yet: each search you make on the right is kept here, by the day and the hour it ran."
            : matches.Count == 0 ? $"No kept search has \"{string.Join(" ", _historyWords)}\" in its name or lines." : "";
        LiveHistoryEmpty.Visibility = LiveHistoryEmpty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveHistoryList.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveHistoryExpandAll.IsEnabled = keys.Count > 0;
        LiveHistoryExpandAll.Content = HistoryAllOpen() ? "Fold all" : "Expand all";
        ShowKeptClearBar(store);
    }

    static (string Name, string Note) HistoryDayName(DateTime day)
    {
        var date = day.ToString(day.Year == DateTime.Today.Year ? "ddd, MMM d" : "ddd, MMM d, yyyy", CultureInfo.InvariantCulture);
        if (day == DateTime.Today) return ("Today", date);
        if (day == DateTime.Today.AddDays(-1)) return ("Yesterday", date);
        return (day.ToString(day.Year == DateTime.Today.Year ? "dddd, MMM d" : "dddd, MMM d, yyyy", CultureInfo.InvariantCulture), "");
    }

    T HistoryHead<T>(string key, string name, string note, int count, bool open, string tip) where T : LiveHistoryHead, new()
    {
        if (!_historyHeads.TryGetValue(key, out var had) || had is not T same) _historyHeads[key] = same = new T { Key = key };
        same.Name = name;
        same.Note = note;
        same.CountText = count.ToString(CultureInfo.InvariantCulture);
        same.Chevron = open ? "" : "";
        same.Tip = tip;
        return same;
    }

    KeptSearchRow HistoryCardOf(KeptSearch kept)
    {
        var fresh = KeptRowOf(kept);
        if (_historyCards.TryGetValue(kept, out var card))
        {
            card.Update(fresh);
            return card;
        }
        return _historyCards[kept] = fresh;
    }

    /// <summary>
    /// A kept search matches the history's search.
    /// CLAUDE-CHOICE(history-search-words): every word typed (any case) must be in the search's name as its card shows it, its item line or one of its
    /// stat lines - all of its lines, not only the first the card shows | IMPLIES: "ring life" finds a ring search with a life line; its price and when it
    /// was kept are not searched.
    /// </summary>
    bool HistoryMatches(KeptSearch kept)
    {
        var s = LiveSummaryOf(kept.SearchId);
        var text = KeptRowOf(kept).Name + "\n" + s.What + "\n" + string.Join("\n", s.Stats);
        return _historyWords.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The history's rows kept to the wanted order in place: a row gone is taken out, a new one put in, the others moved (never rebuilt).</summary>
    void SyncHistoryRows(List<object> want)
    {
        var wanted = new HashSet<object>(want, ReferenceEqualityComparer.Instance);
        for (var i = _historyRows.Count - 1; i >= 0; i--)
            if (!wanted.Contains(_historyRows[i])) _historyRows.RemoveAt(i);
        for (var i = 0; i < want.Count; i++)
        {
            var at = -1;
            for (var k = i; k < _historyRows.Count; k++)
                if (ReferenceEquals(_historyRows[k], want[i])) { at = k; break; }
            if (at < 0) _historyRows.Insert(i, want[i]);
            else if (at != i) _historyRows.Move(at, i);
        }
        while (_historyRows.Count > want.Count) _historyRows.RemoveAt(_historyRows.Count - 1);
    }

    bool HistoryAllOpen() => _historyKeys.Count > 0 && _historyKeys.All(d => HistoryIsOpen(d.Day) && d.Hours.All(HistoryIsOpen))
                             && (!_historyHasOlder || HistoryIsOpen(HistoryOlderKey));

    /// <summary>
    /// A day's or an hour's head clicked: a folded day opens with every hour in it (his "if you expand the day, it expands all the things within that
    /// day"), an open one folds; an hour opens or folds alone. The list never picks a head.
    /// </summary>
    void LiveHistoryHead_Click(object sender, MouseButtonEventArgs args)
    {
        args.Handled = true;
        if (args.ClickCount > 1) return; // a double click is one click
        if ((sender as FrameworkElement)?.DataContext is not LiveHistoryHead head) return;
        var keys = new List<string> { head.Key };
        if (head is LiveHistoryDay && _historyKeys.FirstOrDefault(d => d.Day == head.Key) is { Hours: { } hours }) keys.AddRange(hours);
        var open = HistoryIsOpen(head.Key);
        if (_historyWords.Length > 0)
        {
            if (open) _historySearchFolded.Add(head.Key);
            else _historySearchFolded.ExceptWith(keys);
        }
        else if (open) _historyOpen.Remove(head.Key);
        else _historyOpen.UnionWith(keys);
        SyncKeptRows();
    }

    /// <summary>
    /// Expand all: every day and hour opened.
    /// CLAUDE-CHOICE(history-expand-all-folds-back): once every day and hour is open the button reads "Fold all" and folds them all | IMPLIES: one button
    /// both opens and folds the whole history; with words typed it works on the matches' days and hours.
    /// </summary>
    void LiveHistoryExpandAll_Click(object sender, RoutedEventArgs args)
    {
        var all = _historyKeys.SelectMany(d => d.Hours.Prepend(d.Day)).ToList();
        if (_historyHasOlder) all.Add(HistoryOlderKey); // round 97: Expand all opens the Older head too
        var fold = HistoryAllOpen();
        if (_historyWords.Length > 0)
        {
            if (fold) _historySearchFolded.UnionWith(all);
            else _historySearchFolded.ExceptWith(all);
        }
        else if (fold) _historyOpen.ExceptWith(all);
        else _historyOpen.UnionWith(all);
        SyncKeptRows();
    }

    void LiveHistorySearch_TextChanged(object sender, TextChangedEventArgs args)
    {
        LiveHistorySearchHint.Visibility = LiveHistorySearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _historyWords = LiveHistorySearch.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        _historySearchFolded.Clear();
        SyncKeptRows();
    }

    /// <summary>
    /// A kept search opened from the history (its Open, a right or double click) is filed at this hour (KeptSearchStore.Touch) and its day and hour are
    /// opened, so the card stays in sight at the top, picked.
    /// CLAUDE-CHOICE(history-open-shows-it): the card he opened moves to the hour it ran (the lead's reading: by when each was last run) with that day and
    /// hour opened and the card picked and scrolled into view | IMPLIES: opening a search from last week moves its card to Today; it does not stay
    /// under its old day.
    /// </summary>
    void ShowInHistory(KeptSearch kept)
    {
        var local = kept.WhenUtc.ToLocalTime();
        var keys = new[] { HistoryDayKey(local.Date), HistoryHourKey(local.Date.AddHours(local.Hour)) };
        if (_historyWords.Length > 0) _historySearchFolded.ExceptWith(keys);
        else _historyOpen.UnionWith(keys);
        // After the store's Changed has drawn the history again (ShowLiveList, queued at Normal).
        Dispatcher.BeginInvoke(() =>
        {
            SyncKeptRows();
            if (!_historyCards.TryGetValue(kept, out var card) || !_historyRows.Contains(card)) return;
            LiveHistoryList.SelectedItem = card;
            LiveHistoryList.ScrollIntoView(card);
        }, DispatcherPriority.Background);
    }

    /// <summary>The kept card a click landed on (a head, or anything outside a card: null).</summary>
    KeptSearchRow? HistoryCardAt(object? source) =>
        source is DependencyObject d && ItemsControl.ContainerFromElement(LiveHistoryList, d) is ListBoxItem { DataContext: KeptSearchRow row } ? row : null;

    /// <summary>A double click on a kept card opens it on the right, in a tab of its own (T62) - never one that starts on a card's button (the fresh check's F4).</summary>
    void LiveHistory_DoubleClick(object sender, MouseButtonEventArgs args)
    {
        for (var d = args.OriginalSource as DependencyObject; d is not null && d != LiveHistoryList;
             d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        if (HistoryCardAt(args.OriginalSource) is { } card) OpenKept(card.Kept);
    }

    /// <summary>A right click on a kept card picks it and opens it on the right (as the Item searches list's right click), in a tab of its own (T62).</summary>
    void LiveHistory_RightClick(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(LiveHistoryList, source) is not ListBoxItem { DataContext: KeptSearchRow card } item) return;
        item.IsSelected = true;
        OpenKept(card.Kept);
        args.Handled = true;
    }

    /// <summary>
    /// The tab whose browser shows this search (T62): the trade site's own page or a New search tab - the search its page shows, or, while its page is
    /// still blank, the search it was opened for. Null when none does.
    /// </summary>
    WebView2? TabShowing(string league, string searchId)
    {
        bool Shows(WebView2 view, (string League, string Id)? openedFor)
        {
            var source = view.CoreWebView2?.Source ?? "";
            var shows = source.Length == 0 || source.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ? openedFor : BrowserSearchOf(view);
            return shows is { } s && (_kept?.SameSearch(s.League, s.Id, league, searchId) ?? (s.League == league && s.Id == searchId));
        }
        if (_siteBrowser is { } site && Shows(site, null)) return site;
        // A live search's tab showing it (the fresh check's F6), the same query under another id too.
        foreach (var tab in _tabBrowsers.Values)
            if (!tab.Gone && Shows(tab.View, null)) return tab.View;
        foreach (var draft in _draftBrowsers)
            if (!draft.Gone && Shows(draft.View, draft.OpenedFor)) return draft.View;
        return null;
    }

    /// <summary>
    /// A tab opened from the Search history still shows the search it was opened for (its page blank while it starts, or the same query).
    /// CLAUDE-CHOICE(history-tab-keeps-as-saved): such a tab keeps as a saved search's tab does - unloaded after 60 s unseen, and counted in
    /// KeptBrowserCap (at most 4 unseen, the one left longest ago first) - and unloading it closes its tab, since its search is a click away in the
    /// history; once he searches something else in it, it is a New search tab again (kept until its ✕) | IMPLIES: a history tab left for a minute is
    /// gone from the strip (no moon); opening its card again makes a new one.
    /// </summary>
    bool HistoryTabShowsItsSearch(DraftBrowser draft)
    {
        if (draft.Gone || draft.OpenedFor is not { } opened) return false;
        var source = draft.View.CoreWebView2?.Source ?? "";
        if (source.Length == 0 || source.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return true;
        return BrowserSearchOf(draft.View) is { } s && (_kept?.SameSearch(s.League, s.Id, opened.League, opened.Id) ?? s == opened);
    }

    /// <summary>
    /// The fresh check's F2: the wheel over the history, once its list is at its end in the wheel's direction, scrolls the pane's top part instead (a
    /// ScrollViewer takes the wheel even at its end, so without this the pane never scrolled under the pointer).
    /// </summary>
    void LiveInnerList_PreviewMouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (sender is not DependencyObject list || InnerScroll(list) is not { } inner || args.Delta == 0) return;
        var atEnd = args.Delta < 0 ? inner.VerticalOffset >= inner.ScrollableHeight - 0.5 : inner.VerticalOffset <= 0.5;
        if (!atEnd) return;
        args.Handled = true;
        LivePaneScroll.RaiseEvent(new MouseWheelEventArgs(args.MouseDevice, args.Timestamp, args.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
    }

    static ScrollViewer? InnerScroll(DependencyObject d)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is ScrollViewer sv) return sv;
            if (InnerScroll(child) is { } found) return found;
        }
        return null;
    }

    // ===================================================================================================================================================
    // Claude's check runs (TestMode only)
    // ===================================================================================================================================================

    /// <summary>
    /// CLAUDE-CHOICE(history-check-hook): Claude's check runs only (TestMode) - POE2PT_HISTORY_VIEW, a comma list: "day" opens the newest day, "all"
    /// presses Expand all, "search:words" types the words in the history's search, "small" sets the window to its least height (600), "size:WxH" sets
    /// the window's size, "expanded" presses the list's expand button (the full-page view), "end" scrolls the top part to its end, "select" picks the
    /// first card drawn, "wheel" raises wheel events over the history (F2), "older" opens the Older head (round 97); POE2PT_HISTORY_CHECK=1 logs the check lines of T61 (the kept file read
    /// whole, doubles merged), T62 (Open from the history adds a tab, the one on screen kept), the history tabs' clock and cap, and T65 (one Open search
    /// keeps one entry) - no request: a check run's browsers stay at about:blank and its store never writes | IMPLIES: none in his app.
    /// </summary>
    void ShowHistoryForCheck()
    {
        if (!TestMode) return;
        var view = Environment.GetEnvironmentVariable("POE2PT_HISTORY_VIEW") ?? "";
        var parts = view.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (part == "day" && _historyKeys.FirstOrDefault() is { Day: { } day } newest)
            {
                _historyOpen.Add(day);
                _historyOpen.UnionWith(newest.Hours);
                SyncKeptRows();
            }
            else if (part == "all") LiveHistoryExpandAll_Click(this, new RoutedEventArgs());
            else if (part.StartsWith("search:", StringComparison.Ordinal)) LiveHistorySearch.Text = part["search:".Length..];
            else if (part == "small") Height = MinHeight;
            else if (part.StartsWith("size:", StringComparison.Ordinal) && part[5..].Split('x') is [var pw, var ph]
                     && double.TryParse(pw, CultureInfo.InvariantCulture, out var ww) && double.TryParse(ph, CultureInfo.InvariantCulture, out var hh))
            {
                Width = ww;
                Height = hh;
            }
            else if (part == "expanded" && !_liveExpanded) LiveExpand_Click(this, new RoutedEventArgs());
            else if (part == "older" && _historyHasOlder) // round 97: opens the Older head only, as a click on it does
            {
                _historyOpen.Add(HistoryOlderKey);
                SyncKeptRows();
            }
            else if (part == "select" && _keptRows.Count > 0) LiveHistoryList.SelectedItem = _keptRows[0];
        }
        if (parts.Length > 0)
            Dispatcher.BeginInvoke(() =>
            {
                if (parts.Contains("end")) LivePaneScroll.ScrollToEnd();
                if (parts.Contains("wheel")) WheelCheck();
                Dispatcher.BeginInvoke(() =>
                {
                    Log.Info($"Check run: POE2PT_HISTORY_VIEW={view} - {LayoutLine()}");
                    LogHistoryCardRows(); // T88: each drawn card's stat rows as drawn (MainWindow.StatLines.cs)
                }, DispatcherPriority.ContextIdle);
            }, DispatcherPriority.Loaded);
        if (Environment.GetEnvironmentVariable("POE2PT_HISTORY_CHECK") == "1") _ = HistoryCheckAsync();
    }

    /// <summary>The pane's layout in numbers (F1, F4): the window, the two parts, the expand button's place and how many live cards show whole.</summary>
    string LayoutLine()
    {
        var card = LiveListCard;
        var button = LiveExpandButton.TranslatePoint(new Point(0, 0), card);
        var buttonIn = LiveExpandButton.IsVisible && button.Y >= 0 && button.Y + LiveExpandButton.ActualHeight <= card.ActualHeight;
        int whole = 0, cards = 0;
        foreach (var item in _liveRows)
        {
            if (LiveList.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement box || !box.IsVisible) continue;
            cards++;
            var top = box.TranslatePoint(new Point(0, 0), LiveList).Y;
            if (top >= -0.5 && top + box.ActualHeight <= LiveList.ActualHeight + 0.5) whole++;
        }
        return $"{_historyKeys.Count} days, {_historyKeys.Sum(d => d.Hours.Count)} hours, {_historyRows.OfType<LiveHistoryDay>().Count()} day heads and " +
               $"{_historyRows.OfType<LiveHistoryHour>().Count()} hour heads shown, {_keptRows.Count} cards drawn of {_keptNotLive} kept; the window " +
               $"{ActualWidth:0}x{ActualHeight:0}, the pane {card.ActualWidth:0}x{card.ActualHeight:0} ({(LivePane.SideBySide ? "side by side" : "stacked")}): the top part " +
               $"{LivePaneScroll.ActualWidth:0}x{LivePaneScroll.ViewportHeight:0} showing of {LivePaneScroll.ExtentHeight:0} px (scrolled {LivePaneScroll.VerticalOffset:0}), " +
               $"the list part {LiveListPart.ActualWidth:0}x{LiveListPart.ActualHeight:0}; the expand button at {button.Y:0} px in the pane, " +
               $"{(buttonIn ? "on screen" : "NOT ON SCREEN")}; live cards whole in view {whole} of {cards} (the list {LiveList.ActualHeight:0} px); the history list " +
               $"{LiveHistoryList.ActualHeight:0} px (at most {(double.IsInfinity(LiveHistoryList.MaxHeight) ? "the page" : LiveHistoryList.MaxHeight.ToString("0", CultureInfo.InvariantCulture) + " px")}).";
    }

    /// <summary>F2's check: wheel events raised over the history at its end, at its top and mid-way; the top part's offset before and after each.</summary>
    void WheelCheck()
    {
        if (InnerScroll(LiveHistoryList) is not { } inner)
        {
            Log.Info("HISTORY CHECK F2 wheel: the history has no scroll of its own - not checked.");
            return;
        }
        double Raise(int delta)
        {
            var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            LiveHistoryList.RaiseEvent(e);
            UpdateLayout();
            return LivePaneScroll.VerticalOffset;
        }
        inner.ScrollToEnd();
        LivePaneScroll.ScrollToTop();
        UpdateLayout();
        var downBefore = LivePaneScroll.VerticalOffset;
        var downAfter = Raise(-120);
        inner.ScrollToTop();
        UpdateLayout();
        var upBefore = LivePaneScroll.VerticalOffset;
        var upAfter = Raise(120);
        inner.ScrollToVerticalOffset(inner.ScrollableHeight / 2);
        UpdateLayout();
        var midBefore = LivePaneScroll.VerticalOffset;
        var midAfter = Raise(-120);
        var ok = downAfter > downBefore && upAfter < upBefore && Math.Abs(midAfter - midBefore) < 0.5;
        Log.Info($"HISTORY CHECK F2 wheel (the history {inner.ScrollableHeight:0} px to scroll, the top part {LivePaneScroll.ScrollableHeight:0} px): the history at its end, " +
                 $"wheel down - the top part {downBefore:0} -> {downAfter:0}; at its top, wheel up - {upBefore:0} -> {upAfter:0}; mid-way, wheel down - {midBefore:0} -> " +
                 $"{midAfter:0} (the history's own) - {(ok ? "PASS" : "FAIL")}.");
    }

    async Task HistoryCheckAsync()
    {
        try
        {
            if (_kept is not { } store)
            {
                Log.Info("HISTORY CHECK: the kept searches did not start.");
                return;
            }
            // T61 / F5: the kept file read whole into the history's days and hours, its doubles made one.
            var file = Paths.Config(KeptSearchStore.FileName);
            var raw = new List<(string League, string Id, DateTime Kept, string From)>();
            if (System.IO.File.Exists(file))
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(file));
                if (doc.RootElement.TryGetProperty("searches", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var e in list.EnumerateArray())
                        raw.Add((e.GetProperty("league").GetString() ?? "", e.GetProperty("searchId").GetString() ?? "", e.GetProperty("keptUtc").GetDateTime().ToUniversalTime(),
                                 e.TryGetProperty("from", out var fr) ? fr.GetString() ?? "" : ""));
            }
            var notLive = store.Searches.Where(k => RunOf((k.League, k.SearchId)) is null).ToList();
            var days = notLive.GroupBy(k => k.WhenUtc.ToLocalTime().Date).ToList();
            var hours = days.Sum(d => d.GroupBy(k => k.WhenUtc.ToLocalTime().Hour).Count());
            var filed = days.Sum(d => d.GroupBy(k => k.WhenUtc.ToLocalTime().Hour).Sum(h => h.Count()));
            Log.Info($"HISTORY CHECK T61 load: kept-searches.json holds {raw.Count} entries; {store.Searches.Count} read, {store.MergedOnLoad} doubles made one " +
                     $"({raw.Count} -> {store.Searches.Count}); {notLive.Count} not live, filed in {days.Count} days and {hours} hours ({filed} in the hours; " +
                     $"{string.Join(", ", days.Select(d => $"{d.Key:yyyy-MM-dd}: {d.Count()}"))}) - whole: " +
                     $"{(raw.Count == store.Searches.Count + store.MergedOnLoad && filed == notLive.Count ? "yes" : "NO")}; at the start {_historyRows.Count} rows " +
                     $"({_historyRows.OfType<LiveHistoryDay>().Count()} days, {_historyRows.OfType<LiveHistoryHour>().Count()} hours, {_keptRows.Count} cards - all folded: " +
                     $"{(_historyRows.All(r => r is LiveHistoryDay) ? "yes" : "NO")}).");
            foreach (var k in store.Searches.Where(k => raw.Count(r => r.League == k.League && store.SameSearch(r.League, r.Id, k.League, k.SearchId)) > 1))
                Log.Info($"HISTORY CHECK F5 merged: \"{KeptRowOf(k).Name}\" - one card, kept {k.KeptUtc:HH:mm:ss.f} UTC from \"{k.From}\", last run " +
                         $"{k.WhenUtc:HH:mm:ss.f} UTC, name \"{k.Name}\" (typed: {k.NameTyped}).");

            if (_browserReady is { } ready) await ready;
            if (_siteBrowser is not { } site)
            {
                Log.Info("HISTORY CHECK: the browser did not start - T62 and T65 not checked.");
                return;
            }

            // T62: opening a search from the history adds a tab; the tab on screen stays.
            ShowBrowser(site);
            var ordered = notLive.OrderByDescending(k => k.WhenUtc).ToList();
            var distinct = new List<KeptSearch>();
            foreach (var k in ordered)
                if (!distinct.Any(d => store.SameSearch(d.League, d.SearchId, k.League, k.SearchId))) distinct.Add(k);
            if (distinct.Count < 2) Log.Info("HISTORY CHECK T62: fewer than two different kept searches - not checked.");
            else
            {
                KeptSearch first = distinct[0], second = distinct[1];
                var before = _browser!;
                var beforeName = LiveBrowserTitle.Text;
                var beforeSource = before.CoreWebView2?.Source ?? "";
                int tabs0 = LiveBrowserTabs.Children.Count, drafts0 = _draftBrowsers.Count;
                OpenKept(first);
                await WaitForCheckAsync(() => _draftBrowsers.Count == drafts0 + 1);
                if (_draftBrowsers.LastOrDefault() is { } made) await made.Ready;
                var tabs1 = LiveBrowserTabs.Children.Count;
                var opened = _browser;
                var openedName = LiveBrowserTitle.Text;
                OpenKept(first); // again: the tab that shows it, no other
                await Task.Delay(300);
                var tabs2 = LiveBrowserTabs.Children.Count;
                var sameTab = _browser == opened;
                OpenKept(second);
                await WaitForCheckAsync(() => _draftBrowsers.Count == drafts0 + 2);
                if (_draftBrowsers.LastOrDefault() is { } made2) await made2.Ready;
                var tabs3 = LiveBrowserTabs.Children.Count;
                var secondName = LiveBrowserTitle.Text;
                var firstTab = _draftBrowsers.FirstOrDefault(d => d.View == opened);
                var clockOn = firstTab?.Keep?.IsEnabled == true;
                var stillThere = _browserStack?.Children.Contains(before) == true && before.CoreWebView2 is not null;
                ShowBrowser(before);
                var backSource = before.CoreWebView2?.Source ?? "";
                Log.Info($"HISTORY CHECK T62: the tabs {tabs0} -> {tabs1} after Open of \"{openedName}\" from the history (a new tab on screen: " +
                         $"{(opened != before ? "yes" : "NO")}); Open of it again -> {tabs2} tabs, the same tab shown: {(sameTab ? "yes" : "NO")}; Open of \"{secondName}\" -> {tabs3} tabs; " +
                         $"the tab on screen before (\"{beforeName}\") still there: {(stillThere ? "yes" : "NO")}, its page unchanged: " +
                         $"{(beforeSource == backSource ? "yes" : "NO")} ({backSource}), shown again: {(_browser == before ? "yes" : "NO")} - " +
                         $"{(tabs1 == tabs0 + 1 && tabs2 == tabs1 && tabs3 == tabs1 + 1 && sameTab && stillThere && beforeSource == backSource ? "PASS" : "FAIL")}; " +
                         $"the first history tab, left: its 60 s clock running {(clockOn ? "yes" : "NO")}.");

                // F3: the cap - more history tabs opened than KeptBrowserCap; at most 4 stay unseen.
                if (distinct.Count >= KeptBrowserCap + 3)
                {
                    foreach (var k in distinct.Skip(2).Take(KeptBrowserCap + 1))
                    {
                        var n = _draftBrowsers.Count;
                        OpenKept(k);
                        await WaitForCheckAsync(() => _draftBrowsers.Count != n || TabShowing(k.League, k.SearchId) is not null, 5000);
                        if (_draftBrowsers.LastOrDefault() is { } d) await d.Ready;
                    }
                    var shown = _browser;
                    var unseen = _draftBrowsers.Count(d => d.View != shown && HistoryTabShowsItsSearch(d));
                    Log.Info($"HISTORY CHECK F3 cap: {KeptBrowserCap + 3} searches opened from the history -> {_draftBrowsers.Count(d => d.OpenedFor is not null)} history tabs, " +
                             $"{unseen} unseen (at most {KeptBrowserCap}) - {(unseen <= KeptBrowserCap ? "PASS" : "FAIL")}.");
                    ShowBrowser(site);
                    var left = _draftBrowsers.Count(d => HistoryTabShowsItsSearch(d));
                    await Task.Delay(BrowserKeep + TimeSpan.FromSeconds(3));
                    var after = _draftBrowsers.Count(d => HistoryTabShowsItsSearch(d));
                    Log.Info($"HISTORY CHECK F3 clock: {left} history tabs left unseen -> {after} after {BrowserKeep.TotalSeconds + 3:0} s - " +
                             $"{(left > 0 && after == 0 ? "PASS" : "FAIL")}.");
                }
            }

            // T65: in his file, the doubles (one query kept under two ids); then one Open search from the price check keeps one entry.
            var pairs = new List<(int Older, int Newer)>();
            var byTime = raw.OrderBy(r => r.Kept).ToList();
            for (var i = 0; i < byTime.Count; i++)
                for (var j = i + 1; j < byTime.Count; j++)
                    if (byTime[i].Id != byTime[j].Id && store.SameSearch(byTime[i].League, byTime[i].Id, byTime[j].League, byTime[j].Id)) pairs.Add((i, j));
            Log.Info($"HISTORY CHECK T65 file: {pairs.Count} queries kept twice under two ids: " +
                     string.Join("; ", pairs.Select(p => $"{byTime[p.Older].Kept:HH:mm:ss.f} UTC from \"{byTime[p.Older].From}\" and {byTime[p.Newer].Kept:HH:mm:ss.f} UTC " +
                                                         $"from \"{byTime[p.Newer].From}\" ({(byTime[p.Newer].Kept - byTime[p.Older].Kept).TotalSeconds:0.00} s later)")));
            if (pairs.Count == 0)
            {
                Log.Info("HISTORY CHECK T65: no double in the file to replay - not checked.");
                return;
            }
            var (a, b) = (byTime[pairs[0].Older], byTime[pairs[0].Newer]);
            foreach (var same in store.Searches.Where(k => store.SameSearch(k.League, k.SearchId, a.League, a.Id)).ToList()) store.Forget(same); // a check run's store writes nothing
            var n0 = store.Searches.Count;
            var from = a.From is "page" or "" ? "price check" : a.From;
            OpenSearchFromPriceCheck(a.League, a.Id, from); // the price check's Open search (a check run's browser stays at about:blank)
            KeepSeenAt(site, SearchUrl(a.League, a.Id)); // the address the page loads
            var n1 = store.Searches.Count;
            KeepSeenAt(site, SearchUrl(b.League, b.Id)); // the address the site puts in its place
            var n2 = store.Searches.Count;
            var kept = store.Find(a.League, a.Id);
            Log.Info($"HISTORY CHECK T65: kept before {n0}; after the opened id {n1}; after the site's own id for it {n2} - " +
                     $"{(n2 == n0 + 1 && n1 == n0 + 1 ? "one entry: PASS" : "FAIL")}, kept from \"{kept?.From}\" (Open search said \"{from}\"); the two ids the same: " +
                     $"{(a.Id == b.Id ? "yes" : "no")}, the same query: {(store.SameSearch(a.League, a.Id, b.League, b.Id) ? "yes" : "no")} " +
                     $"(matched by id alone, as before round 17, it kept {(a.Id == b.Id ? 1 : 2)}).");
        }
        catch (Exception ex)
        {
            Log.Error("live search", "the history check run did not finish", ex);
        }
    }

    static async Task<bool> WaitForCheckAsync(Func<bool> done, int ms = 15000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (!done())
        {
            if (DateTime.UtcNow > until) return false;
            await Task.Delay(200);
        }
        return true;
    }
}
