namespace PoE2PriceTool.GameFiles;

/// <summary>
/// Uniques whose card links to a page instead of listing what it cannot show (UniqueInfo.Link, set when data/game/uniques.json is built).
/// Dillon 12-06 22:39 UTC: "Yeah, grip of Coolomech is kind of interesting. There's a whole tab on PUE2DB that's dedicated to all the different grip of
/// Coolomech mods that are possible. To be honest, you can just say like, maybe just have a link to it because it's not even going to display on the card.
/// It's like 100."
/// Dillon 12-06 22:47 UTC: "Okay, to be clear, every single one of those uniques you just listed there, Grip of Kulamac, Megalomaniac, From Nothing, Prism
/// of Belief, Against the Darkness, Heart of the Well, Flesh Crucible, and Lore Weave, can all just get a link because there's too many mods."
/// CLAUDE'S READING (not his words): "Coolomech" / "Kulamac" = Kulemak, "Lore Weave" = Loreweave, "PUE2DB" = poe2db.tw - the eight uniques the game-data
/// rebuild of 12-06 found with no lines in Path of Building 2's files. Each page read once on 12-06; a link opens the page at its modifiers tab and the
/// count is that tab's when read: Grip of Kulemak 92, Against the Darkness 25, Heart of the Well 73, Flesh Crucible 6, Loreweave 95.
/// CLAUDE-CHOICE(unique-link-page-top): Megalomaniac, From Nothing and Prism of Belief have no modifiers tab on poe2db (their tabs read 12-06: the unique,
/// "The Market /33" on From Nothing, "Trade Search /246" on Prism of Belief), so their links open the page at its top | IMPLIES: he scrolls to their
/// lists there; if poe2db adds a modifiers tab, the link still opens the page.
/// </summary>
public static class UniqueLinks
{
    const string Text = "All its possible modifiers, on poe2db";

    static readonly Dictionary<string, UniqueLink> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Grip of Kulemak"] = new(Text, "https://poe2db.tw/us/Grip_of_Kulemak#GripofKulemakModifiers"),
        ["Megalomaniac"] = new(Text, "https://poe2db.tw/us/Megalomaniac"),
        ["From Nothing"] = new(Text, "https://poe2db.tw/us/From_Nothing"),
        ["Prism of Belief"] = new(Text, "https://poe2db.tw/us/Prism_of_Belief"),
        ["Against the Darkness"] = new(Text, "https://poe2db.tw/us/Against_the_Darkness#AgainsttheDarknessModifiers"),
        ["Heart of the Well"] = new(Text, "https://poe2db.tw/us/Heart_of_the_Well#HeartoftheWellModifiers"),
        ["Flesh Crucible"] = new(Text, "https://poe2db.tw/us/Flesh_Crucible#FleshCrucibleModifiers"),
        ["Loreweave"] = new(Text, "https://poe2db.tw/us/Loreweave#LoreweaveModifiers"),
    };

    /// <summary>The unique's link, or null.</summary>
    public static UniqueLink? For(string name) => ByName.TryGetValue(name, out var link) ? link : null;
}
