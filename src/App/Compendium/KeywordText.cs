using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// A keyword's definition with the other keywords it names as links - Dillon 12-11 16:01 UTC: "Inside of this one keyword, so blood soaked, there's
/// another keyword, blood stance. Can we make it so that if you first off, the other keywords are underlined, then if you click them, it takes you to
/// the other keyword?" The TextBlock's text is built from KeywordRow.Parts (the game's own markup, CompendiumIndex.KeywordBook.PartsOf): plain words as
/// runs, a keyword as an underlined link that opens it on the Keywords sub-tab (CompendiumView.GoToKeyword).
/// CLAUDE-CHOICE(compendium-keyword-link-look): a link is underlined in the theme's AccentIndigo, as a unique card's link is; its tooltip names the keyword
/// it goes to | IMPLIES: the definition's other words keep the card's muted colour.
/// </summary>
public static class KeywordText
{
    public static readonly DependencyProperty PartsProperty = DependencyProperty.RegisterAttached(
        "Parts", typeof(IReadOnlyList<KeywordPart>), typeof(KeywordText), new PropertyMetadata(null, PartsChanged));

    public static IReadOnlyList<KeywordPart>? GetParts(DependencyObject o) => (IReadOnlyList<KeywordPart>?)o.GetValue(PartsProperty);
    public static void SetParts(DependencyObject o, IReadOnlyList<KeywordPart>? value) => o.SetValue(PartsProperty, value);

    static void PartsChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBlock block) return;
        block.Inlines.Clear();
        if (e.NewValue is not IReadOnlyList<KeywordPart> parts) return;
        foreach (var part in parts)
        {
            if (part.Link is null)
            {
                block.Inlines.Add(new Run(part.Text));
                continue;
            }
            var link = new Hyperlink(new Run(part.Text)) { Tag = part.Link, ToolTip = part.Tip, TextDecorations = TextDecorations.Underline };
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentIndigo");
            link.Click += Link_Click;
            block.Inlines.Add(link);
        }
    }

    static void Link_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Hyperlink { Tag: KeywordRow row } link) return;
        DependencyObject? at = link.Parent;
        while (at is not null and not Visual) at = LogicalTreeHelper.GetParent(at);
        for (var v = at; v is not null; v = VisualTreeHelper.GetParent(v))
        {
            if (v is not CompendiumView view) continue;
            view.GoToKeyword(row);
            e.Handled = true;
            return;
        }
    }
}
