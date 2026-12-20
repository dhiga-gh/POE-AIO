using System.Windows.Controls;
using PoE2PriceTool.Config;

namespace PoE2PriceTool.App;

/// <summary>
/// The price check's star code, for the Compendium's modifier cards (T89, Dillon 12-07 20:00 UTC: "Inside of the compendium, you should be able to star
/// modifiers."; his go: "yeah thats fine lets do it because i still need to star modifiers"). The card's star is the price check's own button (StarButton,
/// StyleStar: its glyph, sizes, colours and words), saved through the same SaveStar to stars.json - so a star set in either place shows in both. These
/// only pass through to MainWindow.Stars.cs, whose methods stay as they are.
/// CLAUDE-CHOICE(compendium-star-same-button): the card's star is drawn by StyleStar itself - its gold and silver the price check's own brushes (silver
/// has no brush in Theme\Tokens.xaml), no star the theme's "Muted" by resource | IMPLIES: a change to the price check's star look changes the cards' too;
/// no colour is added.
/// </summary>
public partial class MainWindow
{
    /// <summary>A star button as on a price check line (MainWindow.Stars.cs StarButton).</summary>
    internal Button SharedStarButton(string star, string itemClass, string lineText, Action<Button> click) => StarButton(star, itemClass, lineText, click);

    /// <summary>A star button drawn again as its star (MainWindow.Stars.cs StyleStar).</summary>
    internal void SharedStyleStar(Button button, string star, string itemClass, string lineText) => StyleStar(button, star, itemClass, lineText);

    /// <summary>Saves a star in stars.json as a price check line's click does (MainWindow.Stars.cs SaveStar); the reason when it was not saved, else null.</summary>
    internal static string? SharedSaveStar(string itemClass, string lineText, string star, string plain) => SaveStar(itemClass, lineText, star, plain);

    /// <summary>A star button showing why its click changed nothing (MainWindow.Stars.cs ShowStarError).</summary>
    internal static void SharedStarError(Button button, string error) => ShowStarError(button, error);

    /// <summary>
    /// A line's star with no stars.json entry of its own when no item is shown: the affix picker's rule (MainWindow.Stars.cs PickerStar) - gold when
    /// notable-affixes.json names the line for the class (a hybrid never), else none.
    /// CLAUDE-CHOICE(compendium-star-catalogue-gold): a Compendium card with no entry shows what the affix picker shows for the same line, gold when the
    /// catalogue names it for the class whatever its tier limit (picker-catalogue-gold) | IMPLIES: a card can show gold on a line a price check leaves
    /// unticked on an item below the catalogue's tier limit; a click writes no entry when it comes back to this star (Stars.Set's plain).
    /// </summary>
    internal string PickerPlainStar(string itemClass, string tradeText) =>
        !tradeText.Contains(" / ", StringComparison.Ordinal) && Stars.CatalogueNames(_e.Notable, itemClass, tradeText) ? Stars.Gold : Stars.None;
}
