using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace PoE2PriceTool.App.Compendium;

/// <summary>The "+N" chip at the end of a card's chips: how many chips did not fit, and every chip's words for its tooltip.</summary>
public sealed class MoreChip : INotifyPropertyChanged
{
    int _count;
    public string Family => "";
    public string Tip { get; init; } = "";
    public int Count
    {
        get => _count;
        set
        {
            if (_count == value) return;
            _count = value;
            PropertyChanged?.Invoke(this, new(nameof(Count)));
            PropertyChanged?.Invoke(this, new(nameof(Text)));
        }
    }
    public string Text => "+" + _count;
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// A card's chips in whole rows only (the lead's fix to c3, 12-06: "on cards with three rows of chips a sliver of the third row shows under the two-row
/// limit ... Make the chip area show whole rows only (a "+N" chip for the rest, whole list on hover)").
/// CLAUDE-CHOICE(compendium-chips-whole-rows): the chips wrap as before into at most MaxRows rows (2 on a card); when they need more, the chips that fit
/// before a "+N" chip at the end of the last row are shown and the rest are left out, "+N" saying how many, every chip's words in its tooltip; the
/// detail still shows every chip | IMPLIES: a card never shows part of a row; which chips show is the tags' order (a lord first).
/// The last child is the "+N" chip when its item is a MoreChip; it is shown only when chips are left out.
/// </summary>
public sealed class ChipRowsPanel : Panel
{
    public static readonly DependencyProperty MaxRowsProperty =
        DependencyProperty.Register(nameof(MaxRows), typeof(int), typeof(ChipRowsPanel), new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public int MaxRows
    {
        get => (int)GetValue(MaxRowsProperty);
        set => SetValue(MaxRowsProperty, value);
    }

    public ChipRowsPanel() => ClipToBounds = true;

    readonly List<Rect> _slots = [];
    int _shown;
    bool _moreShown;

    UIElement? More => InternalChildren.Count > 0 && InternalChildren[^1] is FrameworkElement { DataContext: MoreChip } last ? last : null;

    /// <summary>Lays the first <paramref name="count"/> chips (and the "+N" chip when asked) into rows of this width; false when they need more rows.</summary>
    bool Fits(IReadOnlyList<UIElement> chips, int count, UIElement? more, double width, List<Rect>? slots, out double height)
    {
        double x = 0, y = 0, row = 0;
        var rows = 1;
        height = 0;
        IEnumerable<UIElement> order = more is null ? chips.Take(count) : chips.Take(count).Append(more);
        foreach (var c in order)
        {
            var size = c.DesiredSize;
            if (x > 0 && x + size.Width > width)
            {
                if (++rows > MaxRows) return false;
                y += row;
                x = 0;
                row = 0;
            }
            slots?.Add(new Rect(new Point(x, y), size));
            x += size.Width;
            row = Math.Max(row, size.Height);
        }
        height = y + row;
        return true;
    }

    protected override Size MeasureOverride(Size available)
    {
        var more = More;
        var chips = InternalChildren.Cast<UIElement>().Where(c => c != more).ToList();
        foreach (UIElement c in InternalChildren) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = double.IsInfinity(available.Width) ? chips.Sum(c => c.DesiredSize.Width) + 1 : available.Width;
        _slots.Clear();
        double height;
        if (Fits(chips, chips.Count, null, width, _slots, out height))
        {
            _shown = chips.Count;
            _moreShown = false;
        }
        else
        {
            var k = chips.Count - 1;
            while (k > 0 && !Fits(chips, k, more, width, null, out _)) k--;
            _slots.Clear();
            Fits(chips, k, more, width, _slots, out height);
            _shown = k;
            _moreShown = more is not null;
            if (more is FrameworkElement { DataContext: MoreChip chip }) chip.Count = chips.Count - k;
        }
        return new Size(double.IsInfinity(available.Width) ? width : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var more = More;
        var chips = InternalChildren.Cast<UIElement>().Where(c => c != more).ToList();
        var away = new Point(final.Width + 10_000, 0);
        for (var i = 0; i < chips.Count; i++)
            chips[i].Arrange(i < _shown && i < _slots.Count ? _slots[i] : new Rect(away, chips[i].DesiredSize));
        more?.Arrange(_moreShown && _slots.Count > _shown ? _slots[_shown] : new Rect(away, more.DesiredSize));
        return final;
    }
}
