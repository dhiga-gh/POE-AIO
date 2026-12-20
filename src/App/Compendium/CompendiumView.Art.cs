using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.GameArt;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The game's own pictures in the Compendium's frames (GameArtImages, read off the window's thread; nothing from the web): a unique's art on its card and
/// in the detail's big frame (design 14c), a skill's icon on its row and in the detail (design 14d). The Modifiers sub-tab's classes have no picture
/// (design 14 shows none). Each frame is an Image over the frame's stand-in; the stand-in shows until the picture comes, and stays quietly when the game
/// is not found or has no picture.
/// ASKED ONLY FOR WHAT IS ON SCREEN: the Image asks when it is visible and shows a row (Loaded / IsVisibleChanged / DataContextChanged) - the
/// lists are virtualized, so only the cards and rows on screen have an Image; a collapsed sub-tab's Images are not visible and ask nothing.
/// VERIFIED 12-06 (a check run's log): a card made inside an already visible list raised no IsVisibleChanged - its Loaded is what asks for it.
/// LATE PICTURES: the Image keeps the row it asked for (Tag); a picture that comes back is set only if the Image still shows that same row (a recycled
/// card, another class or kind, a new search or a sub-tab switch meanwhile leave it alone).
/// </summary>
public partial class CompendiumView
{
    // CLAUDE-CHOICE(compendium-art-on-the-image): the picture is set on the frame's Image (guarded by its row), never kept on the row | IMPLIES: the
    // pictures in memory stay under GameArtImages' own cap (48 MB) however far the 449 uniques and 1,075 gems are scrolled; a card scrolled back into view
    // gets its picture from that memory at once (Cached), or reads its PNG again (a few ms) once the cap dropped it.
    // CLAUDE-CHOICE(compendium-art-misses-remembered): a unique or skill the game has no picture for is remembered for this load of the data (cleared when
    // the data is loaded again, ShowIndex) | IMPLIES: scrolling past it again asks nothing; a picture added by a game patch shows after the next Accept or
    // the app's next start.
    readonly HashSet<string> _artMissing = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A skill's icon path by the name asked (null: none), so a row scrolled back shows its icon from memory at once.</summary>
    readonly Dictionary<string, string?> _skillIcons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The data was loaded again (an Accept): what was not found is asked for again.</summary>
    void ForgetArtMisses()
    {
        _artMissing.Clear();
        _skillIcons.Clear();
    }

    // ---- uniques ----

    /// <summary>A unique's frame (a card's or the detail's) came on screen, became visible or shows another unique.</summary>
    void UniqueArt_Changed(object sender, DependencyPropertyChangedEventArgs e) => UniqueArt(sender);
    void UniqueArt_Loaded(object sender, RoutedEventArgs e) => UniqueArt(sender);
    void UniqueArt(object sender)
    {
        if (sender is Image image) ShowArt(image, image.DataContext as UniqueRow, UniqueCached, UniqueLoadAsync, UniqueKey);
    }

    // CLAUDE-CHOICE(compendium-unique-art-path): a unique's own art path (uniques.json's Art, one per row) first, its name's art (ForUniqueAsync, the
    // unique collection's map) only when that has none | IMPLIES: the five Grip of Kulemak rows (and other alternate arts) each show their own picture.
    static string UniqueKey(UniqueRow row) => row.Info.Art.Length > 0 ? row.Info.Art : "unique:" + row.Name;
    static ImageSource? UniqueCached(UniqueRow row) => row.Info.Art.Length > 0 ? GameArtImages.Cached(row.Info.Art) : null;

    static async Task<ImageSource?> UniqueLoadAsync(UniqueRow row)
    {
        if (row.Info.Art.Length > 0 && await GameArtImages.GetAsync(row.Info.Art) is { } own) return own;
        return await GameArtImages.ForUniqueAsync(row.Name);
    }

    // ---- skills ----

    /// <summary>A gem's icon frame (a row's or the detail's) came on screen, became visible or shows another gem.</summary>
    void GemArt_Changed(object sender, DependencyPropertyChangedEventArgs e) => GemArt(sender);
    void GemArt_Loaded(object sender, RoutedEventArgs e) => GemArt(sender);
    void GemArt(object sender)
    {
        if (sender is Image image) ShowArt(image, image.DataContext as GemRow, GemCached, GemLoadAsync, SkillName);
    }

    // CLAUDE-CHOICE(compendium-skill-icon-name): a gem's icon is its skill's icon by the skill's shown name (skills.json's Skill.Name, else the gem's
    // name), through the game's skill icon map (ActiveSkills) | IMPLIES: a gem whose skill's name differs from the map's shows the stand-in.
    // T117 (Dillon 12-10 18:43 UTC: "a lot of the images on the suppoort gems are not loaded"): a support gem's icon is its own (SupportGems.Icon,
    // GameArtNames.SupportKey), else a skill's icon of the same name as before; the colour ring and letter only when neither is there.
    static string SkillName(GemRow gem) => gem.Gem.Kind == "support" ? GameArtNames.SupportKey + gem.Name
        : gem.Gem.Skill is { Name.Length: > 0 } skill ? skill.Name : gem.Name;

    ImageSource? GemCached(GemRow gem) => _skillIcons.TryGetValue(SkillName(gem), out var path) ? GameArtImages.Cached(path) : null;

    async Task<ImageSource?> GemLoadAsync(GemRow gem)
    {
        var name = SkillName(gem);
        if (!_skillIcons.TryGetValue(name, out var path))
        {
            path = await Task.Run(() => GameArtNames.SkillIconAsync(name)); // the map is read (or built) off the window's thread
            if (path is null && gem.Gem.Kind == "support") path = await Task.Run(() => GameArtNames.SkillIconAsync(gem.Name));
            _skillIcons[name] = path;
        }
        return await GameArtImages.GetAsync(path);
    }

    // ---- the one way a frame gets its picture ----

    /// <summary>
    /// Puts a row's picture into its frame's Image: at once when it is in memory, else asked for (only while the Image is visible) and set when it
    /// comes - only if the Image still shows the row that asked. The Image's Tag is the row it shows; a new row clears the old picture first, so a
    /// recycled card never shows the previous unique's art while its own is read.
    /// </summary>
    async void ShowArt<TRow>(Image image, TRow? row, Func<TRow, ImageSource?> cached, Func<TRow, Task<ImageSource?>> load, Func<TRow, string> key)
        where TRow : class
    {
        if (!ReferenceEquals(image.Tag, row))
        {
            image.Tag = row;
            image.Source = row is null ? null : cached(row);
        }
        if (row is null || image.Source is not null || !image.IsVisible) return;
        var k = key(row);
        if (_artMissing.Contains(k)) return;
        ImageSource? picture;
        try
        {
            picture = await load(row); // resumes on the window's thread
        }
        catch (Exception ex)
        {
            Log.Warn($"Compendium: the picture of {k} was not read ({ex.Message.TrimEnd('.')})");
            return;
        }
        if (picture is null) _artMissing.Add(k);
        if (picture is null || !ReferenceEquals(image.Tag, row) || !ReferenceEquals(image.DataContext, row)) return; // late: the frame shows another row now
        image.Source = picture;
    }
}
