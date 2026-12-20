namespace PoE2PriceTool.Stash;

/// <summary>The page found on a picture of the game: its kind, its grid for the read and the page as it looked just before; Grid null when none was found.
/// Said: what was seen, for the log.</summary>
public sealed record PageFound(PageKind Kind, PageGrid? Grid, TabSight? Sight, string Said)
{
    public static readonly PageFound NotLooked = new(PageKind.None, null, null, "not looked");
}

/// <summary>
/// Which of the pages the app reads is open in the game, and where its slots are (round 64): his shop by its title, his Waystones and his tablets by what
/// stands above their grids. Dillon 12-17 06:25 UTC: "I want the Waystone screen grab kind of thing to also work here" (his shop); 06:31: "whatever one I have
/// open is the one I want you to price check". Round 80: else an ordinary stash tab of 12 x 12 (WaystonePage.FindStash), never a quad tab.
/// </summary>
public static class PageFinder
{
    /// <summary>How alike the title must be for a read started in the app. CLAUDE-CHOICE(shop-title-least): less than the button over the game asks (0.6), as he
    /// said with his press that a page is open; "STASH" is alike to 0.16 at most | IMPLIES: an ordinary stash tab is never taken for his shop.</summary>
    const double TitleLeast = 0.35;

    /// <summary>wanted: the page whose button in the game was pressed; null for the app's own button, which takes whichever is open.</summary>
    public static PageFound Find(GrayImage picture, int gameHeight, PageKind? wanted = null)
    {
        if (picture.IsBlack) return PageFound.NotLooked with { Said = "the picture of the game is black" };
        // Round 82: the button over an ordinary tab in the game was pressed: that tab, and nothing else.
        if (wanted is PageKind.Stash) return Ordinary(picture, gameHeight, "");
        var said = "";
        if (wanted is null or PageKind.Shop)
        {
            var l = PageLayout.Shop;
            var sight = WaystoneTabEye.Look(picture, 0, 0, l.InGame, gameHeight, l, l.Play);
            if (sight is not null && sight.Title >= TitleLeast) return new PageFound(PageKind.Shop, sight.GridAt(gameHeight), sight, "his shop: " + sight.Said);
            said = "the shop: " + (sight?.Said ?? $"no grid where it would be, its title {TitleMark.Find(picture, 0, 0, l.InGame, gameHeight, l.Play.X, l.Play.Y).Alike:0.00}");
            if (wanted is PageKind.Shop) return PageFound.NotLooked with { Said = said };
        }
        var look = WaystonePage.Find(picture, gameHeight);
        if (look.Grid is not { } grid)
        {
            var why = said.Length > 0 ? $"{look.Said}; {said}" : look.Said;
            if (wanted is not null) return PageFound.NotLooked with { Said = why };
            // Round 80: an ordinary stash tab, looked for last for the app's own button (round 82: and for the button over an ordinary tab in the game).
            return Ordinary(picture, gameHeight, why + "; ");
        }
        // Both have 12 x 8 slots of one size: the boxes above say which it is; when an item's box lies over those, where the grid stands does.
        var place = TabPlace.Of(grid, gameHeight);
        // The look at what stands above the grid: first from where the game draws that page, then from where the grid was found, with the page's own slot size
        // (the found one is a share of a dot off, and over 12 slots that is a dot or two: the small boxes above are then missed).
        var sights = new[] { PageLayout.Waystones, PageLayout.Tablets }.Select(l =>
        {
            var usual = WaystoneTabEye.Look(picture, 0, 0, l.InGame, gameHeight, l, l.Play);
            return (Layout: l, Sight: usual is { Header: true } ? usual : WaystoneTabEye.Look(picture, 0, 0, place with { Pitch = l.InGame.Pitch }, gameHeight, l) ?? usual);
        }).ToList();
        var found = sights.FirstOrDefault(s => s.Sight is { Header: true });
        if (found.Layout is null) found = sights.MinBy(s => Math.Abs(s.Layout.InGame.Y - place.Y));
        var kind = found.Layout.Kind;
        // Round 87: of a page of Waystones too, as of tablets, the plainly empty slots are passed by (round 60 to 86 tried them all, the dark ones too).
        // CLAUDE-CHOICE(waystone-empty-passed-by): a slot whose middle is darker than 8 is passed by, as on a tablet page, in the shop and on an ordinary tab |
        // IMPLIES: MEASURED on his pictures an empty slot is 3 to 4 and one with a Waystone 39 and up; a slot the closer look did not see (no closer look)
        // is still tried, as before.
        return new PageFound(kind, found.Sight is { } seen ? seen.GridAt(gameHeight) : grid, found.Sight, $"{kind}: {look.Said}; {found.Sight?.Said ?? "no closer look"}");
    }

    /// <summary>An ordinary stash tab of 12 x 12 (round 80), wherever its grid stands; the closer look starts from the grid found, so it looks 2 dots either way.</summary>
    static PageFound Ordinary(GrayImage picture, int gameHeight, string before)
    {
        var stash = WaystonePage.FindStash(picture, gameHeight);
        if (stash.Grid is not { } tab) return PageFound.NotLooked with { Said = $"{before}an ordinary tab: {stash.Said}" };
        var sight = WaystoneTabEye.Look(picture, 0, 0, TabPlace.Of(tab, gameHeight), gameHeight, PageLayout.Stash, (2, 2));
        return new PageFound(PageKind.Stash, sight?.GridAt(gameHeight) ?? tab, sight, $"an ordinary tab: {stash.Said}; {sight?.Said ?? "no closer look"}");
    }
}
