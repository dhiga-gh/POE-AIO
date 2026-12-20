using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;
using PathShape = System.Windows.Shapes.Path;

namespace PoE2PriceTool.App;

/// <summary>
/// New item's weapon bases: the numbers and the three icons on their tiles and in the picked base's panel.
/// Dillon 12-12 21:48 UTC, with a picture of the crossbows: "This needs to show the implicit damage range of the crossbow as well. Maybe you can add like
/// a little icon for which one is the best and the ones that are the highest crit." / "like if we can give it like a bit of a range of like high base
/// damage, low attack speed, high crit, like those 3 icons."
/// CLAUDE'S READING (not his words): "implicit damage range" is the base's own damage (Infernal Crossbow 29-164), the number the game prints on a plain
/// one; "which one is the best" is the base with the most damage per second of its class (his 12-12 11:01 "for weapons, DPS is like everything").
/// </summary>
public partial class MainWindow
{
    // CLAUDE-CHOICE(weapon-mark-icons): a sword for high base damage (the app's red), an hourglass for low attack speed (its teal), a crosshair for high
    // crit (its yellow), drawn as small shapes as the icon font has no sword or hourglass that reads at this size | IMPLIES: the same three everywhere
    // New item shows them: the tiles, the picked base's panel, the key above the tiles.
    static readonly Geometry SwordShape = Shape("F1 M21,3 L21,6.5 L11.2,16.3 L7.7,12.8 L17.5,3 Z M5.2,12.6 L6.9,10.9 L13.1,17.1 L11.4,18.8 Z M7.3,15.1 L8.9,16.7 L5.2,20.4 L3.6,18.8 Z");
    static readonly Geometry HourglassShape = Shape("F1 M5,2 H19 V4.6 H17.6 C17.6,8.6 15.4,10.4 13.6,12 C15.4,13.6 17.6,15.4 17.6,19.4 H19 V22 H5 V19.4 H6.4 C6.4,15.4 8.6,13.6 10.4,12 C8.6,10.4 6.4,8.6 6.4,4.6 H5 Z");
    static readonly Geometry CrosshairShape = Shape("F1 M12,4 A8,8 0 1 1 11.99,4 Z M12,6.4 A5.6,5.6 0 1 0 12.01,6.4 Z M10.8,1 H13.2 V8 H10.8 Z M10.8,16 H13.2 V23 H10.8 Z M1,10.8 H8 V13.2 H1 Z M16,10.8 H23 V13.2 H16 Z");

    static Geometry Shape(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    /// <summary>One mark: its shape, its colour's key, its name and why this base has it.</summary>
    sealed record WeaponMark(Geometry Shape, string Brush, string Name, string Why);

    static readonly WeaponMark[] WeaponMarkKey =
    [
        new(SwordShape, "VerdictWorse", "High base damage", "Hits at least 10% harder than the usual base of its class within 10 levels of it."),
        new(HourglassShape, "AccentTeal", "Low attack speed", "At least 5% slower than the usual base of its class."),
        new(CrosshairShape, "VerdictEven", "High crit", "Its critical hit chance is at least 10% above the usual base of its class (7% where 5% is usual)."),
    ];

    static string ClassPlural(string itemClass) => NewItemChoice.PickOf(itemClass)?.Name.ToLowerInvariant() ?? "bases of its class";

    static string Num(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);

    static List<WeaponMark> MarksOf(string itemClass, WeaponInfo w, WeaponMarks.Marks m)
    {
        var of = ClassPlural(itemClass);
        var list = new List<WeaponMark>();
        if (m.HighDamage) list.Add(WeaponMarkKey[0] with { Why = $"Hits {Num((m.DamageOver - 1) * 100, "0")}% harder than other {of} near its level" });
        if (m.LowSpeed) list.Add(WeaponMarkKey[1] with { Why = $"{Num(w.AttacksPerSecond, "0.00")} a second, {of} usually {Num(m.UsualSpeed, "0.00")}" });
        if (m.HighCrit) list.Add(WeaponMarkKey[2] with { Why = $"{Num(w.Crit, "0.##")}%, {of} usually {Num(m.UsualCrit, "0.##")}%" });
        return list;
    }

    /// <summary>A mark as a small round glass badge with its shape; its tooltip its name and why.</summary>
    Border MarkBadge(WeaponMark mark, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(999), Background = (Brush)FindResource("Glass"), BorderBrush = (Brush)FindResource("Outline"),
        BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, ToolTip = $"{mark.Name}: {mark.Why}",
        Child = new PathShape { Data = mark.Shape, Fill = (Brush)FindResource(mark.Brush), Stretch = Stretch.Uniform, Margin = new Thickness(size * 0.2) },
    };

    /// <summary>"29-164 · 145 DPS" for a weapon base's tile; the DPS in gold on the base with the most of its class (new-item-tile-dps).
    /// CLAUDE-CHOICE(new-item-tile-dps): the damage range is all its types together, and its damage per second beside it, as the trade site counts it
    /// (average hit times attacks a second; a crossbow's reload not counted) | IMPLIES: "which one is the best" is read off the tiles; the split by
    /// type is in the picked base's panel and the tooltip.</summary>
    TextBlock TileDamage(WeaponInfo w, WeaponMarks.Marks? m)
    {
        var text = new TextBlock { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
        text.Inlines.Add(new Run($"{w.Min}-{w.Max}") { FontWeight = FontWeights.Medium });
        text.Inlines.Add(new Run(" · ") { Foreground = Muted() });
        var dps = new Run($"{Num(w.Dps, "0")} DPS") { Foreground = m is { MostDps: true } ? (Brush)FindResource("BaseGold") : Muted() };
        if (m is { MostDps: true }) dps.FontWeight = FontWeights.SemiBold;
        text.Inlines.Add(dps);
        return text;
    }

    /// <summary>A weapon base's numbers in words, for a tile's tooltip.</summary>
    static string WeaponWords(WeaponInfo w) =>
        $"{string.Join(", ", w.Damage.Select(d => $"{d.Kind} {d.Min}-{d.Max}"))} · {Num(w.Dps, "0")} damage per second · {Num(w.Crit, "0.##")}% crit · {Num(w.AttacksPerSecond, "0.00")} attacks per second"
        + (w.ReloadMs > 0 ? $" · {Num(w.ReloadMs / 1000.0, "0.00")} s reload" : "");

    /// <summary>The picked base's numbers: each damage type's range, crit, attack speed, reload and damage per second, then its marks with why.</summary>
    StackPanel WeaponPanel(string itemClass, WeaponInfo w, WeaponMarks.Marks? m)
    {
        var rows = new StackPanel();
        void Row(string label, string value, string brush = "OnSurface", string? tip = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1), ToolTip = tip };
            var number = new TextBlock { Text = value, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = (Brush)FindResource(brush) };
            DockPanel.SetDock(number, Dock.Right);
            row.Children.Add(number);
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Muted() });
            rows.Children.Add(row);
        }
        foreach (var d in w.Damage)
            Row($"{d.Kind} damage", $"{d.Min}-{d.Max}", d.Kind switch { "Fire" => "VerdictWorse", "Cold" => "Mod", "Lightning" => "VerdictEven", "Chaos" => "AccentViolet", _ => "OnSurface" });
        Row("Critical hit chance", $"{Num(w.Crit, "0.##")}%");
        Row("Attacks per second", Num(w.AttacksPerSecond, "0.00"));
        if (w.ReloadMs > 0) Row("Reload time", $"{Num(w.ReloadMs / 1000.0, "0.00")} s");
        Row("Damage per second", Num(w.Dps, "0"), m is { MostDps: true } ? "BaseGold" : "OnSurface", "The average hit times the attacks per second, as the trade site counts it; a crossbow's reload is not counted.");
        if (m is { MostDps: true })
            rows.Children.Add(new TextBlock { Text = $"The most of all {ClassPlural(itemClass)}", FontSize = 11, Foreground = (Brush)FindResource("BaseGold"), TextWrapping = TextWrapping.Wrap });
        foreach (var mark in m is null ? [] : MarksOf(itemClass, w, m))
        {
            var badge = MarkBadge(mark, 20);
            badge.Margin = new Thickness(0, 0, 8, 0);
            var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0), ToolTip = $"{mark.Name}: {mark.Why}" };
            DockPanel.SetDock(badge, Dock.Left);
            line.Children.Add(badge);
            line.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = mark.Name, FontSize = 12, FontWeight = FontWeights.Medium },
                    new TextBlock { Text = mark.Why, FontSize = 11, Foreground = Muted(), TextWrapping = TextWrapping.Wrap },
                },
            });
            rows.Children.Add(line);
        }
        return rows;
    }

    /// <summary>The key to the icons, above the tiles while a weapon base is listed.</summary>
    WrapPanel WeaponMarkLegend()
    {
        var row = new WrapPanel { Margin = new Thickness(2, 0, 0, 8) };
        foreach (var mark in WeaponMarkKey)
        {
            var badge = MarkBadge(mark, 18);
            badge.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0), Background = Brushes.Transparent, ToolTip = mark.Why,
                Children = { badge, new TextBlock { Text = mark.Name, FontSize = 11, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center } },
            });
        }
        row.Children.Add(new TextBlock { Text = "Gold DPS", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("BaseGold"), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = " the most damage per second of its type", FontSize = 11, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }
}
