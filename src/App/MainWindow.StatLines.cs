using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PoE2PriceTool.App;

/// <summary>
/// One searched stat line of a search's card, as the game writes it (T88): the words before the value, the value in place of "#" (its % and its "+"
/// kept), the mark that says how the value is bound ("or more", "at most"), and the words after it. Dillon 12-07 19:11 UTC: "Can we make each thing its
/// own line? I know it's going to make them taller" / "we're like dropping % signs" / "can we make the color of the actual value different than the
/// modifier?"
/// </summary>
public sealed record LiveStatRow(string Lead, string Value, string Mark, bool MarkFirst, string Tail)
{
    /// <summary>The row in plain words, as it reads on the card ("+71.1 or more to maximum Life").</summary>
    public string Plain => Lead + (MarkFirst && Mark.Length > 0 ? Mark + " " : "") + Value + (!MarkFirst && Mark.Length > 0 ? " " + Mark : "") + Tail;
}

/// <summary>A card's stat rows, equal when every row is (so a card brought up to date in place redraws its rows only when they changed).</summary>
public sealed class LiveStatRows(IReadOnlyList<LiveStatRow> rows) : IEquatable<LiveStatRows>
{
    public static readonly LiveStatRows Empty = new([]);
    public IReadOnlyList<LiveStatRow> Rows { get; } = rows;
    public bool Equals(LiveStatRows? other) => other is not null && Rows.SequenceEqual(other.Rows);
    public override bool Equals(object? obj) => Equals(obj as LiveStatRows);
    public override int GetHashCode() => Rows.Count == 0 ? 0 : HashCode.Combine(Rows.Count, Rows[0]);
}

/// <summary>
/// A card's stat rows drawn one under another (T88): the words in the Mod brush, the value in OnSurface, the mark in OnSurfaceMuted (Theme\Tokens.xaml,
/// by resource reference).
/// CLAUDE-CHOICE(history-card-value-colour): the value (with its "+" and "%") is drawn in OnSurface, the words stay in Mod - the colours the Item search
/// page's own search tab already gives a stat line ("the stat in its colour, its number in the text colour", LiveSearch.cs) | IMPLIES: on the cards the
/// numbers read near-white against the light-blue words.
/// </summary>
public sealed class LiveStatLines : StackPanel
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(nameof(Rows), typeof(LiveStatRows), typeof(LiveStatLines),
        new FrameworkPropertyMetadata(LiveStatRows.Empty, (d, _) => ((LiveStatLines)d).Draw()));

    public LiveStatRows Rows { get => (LiveStatRows)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }

    void Draw()
    {
        Children.Clear();
        foreach (var row in (Rows ?? LiveStatRows.Empty).Rows)
        {
            var line = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, Children.Count == 0 ? 0 : 2, 0, 0) };
            void Add(string text, string brush, double? size = null)
            {
                if (text.Length == 0) return;
                var run = new Run(text) { Tag = brush };
                if (size is { } s) run.FontSize = s;
                run.SetResourceReference(TextElement.ForegroundProperty, brush);
                line.Inlines.Add(run);
            }
            // CLAUDE-CHOICE(history-card-mark): the bound's mark is the app's own words for it (SearchText: "217 or more", "at most 82"), a size smaller
            // in OnSurfaceMuted - "or more" after the value, "at most" before it; a range is the game's own "(60-74)" with no mark | IMPLIES: a line reads
            // "+71.1 or more to maximum Life" / "4.5% or more increased maximum Mana"; the old "71.1+" is gone.
            Add(row.Lead, "Mod");
            if (row.MarkFirst) Add(row.Mark + " ", "OnSurfaceMuted", 11);
            Add(row.Value, "OnSurface");
            if (!row.MarkFirst && row.Mark.Length > 0) Add(" " + row.Mark, "OnSurfaceMuted", 11);
            Add(row.Tail, "Mod");
            Children.Add(line);
        }
    }

    /// <summary>The rows as drawn, for Claude's check lines: each run's words with its brush ("+71.1"[OnSurface]).</summary>
    public IEnumerable<string> DrawnRows() =>
        Children.OfType<TextBlock>().Select(t => string.Concat(t.Inlines.OfType<Run>().Select(r => $"\"{r.Text}\"[{r.Tag}]")));
}

public partial class MainWindow
{
    /// <summary>
    /// A searched stat line as the game writes it (T88): "#% increased maximum Mana" with 4.5 or more -> "4.5% or more increased maximum Mana"; "# to
    /// maximum Life" with 71.1 or more -> "+71.1 or more to maximum Life". Prefix is the line's "not " and its kind ("Implicit: ").
    /// CLAUDE-CHOICE(history-card-lines): each searched line is its own row with the value in place of its one "#" (a "%" after the "#" goes with the
    /// value; a line that starts "# to" / "#% to" gets the game's "+"); a line with no value bound keeps its "#"; a line with no "#" or with two (the
    /// site's "Adds # to # Fire Damage" is bound on the two numbers' average) keeps its words and has the value after them | IMPLIES: "Adds # to # Fire
    /// Damage 15 or more" still reads with its "#"s - the one number cannot be put in two places.
    /// </summary>
    static LiveStatRow LiveStatRowOf(string prefix, string template, double? min, double? max)
    {
        var (value, mark, markFirst) = (min, max) switch
        {
            ({ } lo, { } hi) when lo == hi => (LiveN(lo), "", false),
            ({ } lo, { } hi) => ($"({LiveN(lo)}-{LiveN(hi)})", "", false),
            ({ } lo, null) => (LiveN(lo), "or more", false),
            (null, { } hi) => (LiveN(hi), "at most", true),
            _ => ("", "", false),
        };
        if (value.Length == 0) return new LiveStatRow(prefix + template, "", "", false, "");
        var at = template.IndexOf('#');
        if (at < 0 || template.IndexOf('#', at + 1) >= 0) return new LiveStatRow(prefix + template + " ", value, mark, markFirst, "");
        var lead = template[..at];
        var tail = template[(at + 1)..];
        if (tail.StartsWith('%'))
        {
            value += "%";
            tail = tail[1..];
        }
        if (lead.Length == 0 && tail.StartsWith(" to ", StringComparison.Ordinal) && !value.StartsWith('-')) value = "+" + value;
        return new LiveStatRow(prefix + lead, value, mark, markFirst, tail);
    }

    /// <summary>
    /// Claude's check lines (TestMode only, with POE2PT_HISTORY_VIEW): each drawn history card's stat rows as drawn - its words and brushes, read from
    /// the card on screen - and the rows the card was given.
    /// </summary>
    void LogHistoryCardRows()
    {
        if (!TestMode) return;
        foreach (var card in _keptRows)
        {
            var drawn = LiveHistoryList.ItemContainerGenerator.ContainerFromItem(card) is DependencyObject box && FindStatLines(box) is { } lines
                ? lines.DrawnRows().ToList() : null;
            var sb = new StringBuilder($"HISTORY CHECK T88 card \"{card.Name}\": {card.StatRows.Rows.Count} rows given, ");
            if (drawn is null) sb.Append("NOT DRAWN (no container or no rows panel)");
            else
            {
                sb.Append($"{drawn.Count} drawn - {(drawn.Count == card.StatRows.Rows.Count ? "PASS" : "FAIL")}");
                for (var i = 0; i < drawn.Count; i++) sb.Append($" | row {i + 1}: {drawn[i]}");
            }
            Log.Info(sb.ToString());
        }
    }

    static LiveStatLines? FindStatLines(DependencyObject d)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is LiveStatLines found) return found;
            if (FindStatLines(child) is { } deeper) return deeper;
        }
        return null;
    }
}
