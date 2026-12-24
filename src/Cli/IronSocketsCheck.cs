using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// iron-sockets-check (round 115): the sockets the Greater Iron Rune price fills (RuneAdjust.IronRuneSockets) on made-up items, and the page's socket
/// limit (RuneAdjust.SocketLimit, moved from the price check page) as it was. Dillon 12-24 17:05 UTC: "Right now, I have to put in artificer orbs in an item
/// in order for it to search with potentially runes going in it. Like, we know how many augmentation slots each item has. Can we make it so that that's
/// there and I don't have to put in artificers to figure it out?" No engine, no file, no request.
/// </summary>
static class IronSocketsCheck
{
    public static int Run()
    {
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static TradeItem Made(string cls, int sockets, double? pdps = null, double? armour = null, bool corrupted = false, bool set = false, bool mirrored = false) => new()
        {
            ItemClass = cls, BaseType = "Made Up Base", TypeLine = "Made Up Base", Rarity = "Rare", Sockets = sockets, Pdps = pdps, Dps = pdps, Armour = armour,
            SiteFigures = true, Corrupted = corrupted, SocketsSet = set, Mirrored = mirrored,
        };
        void Iron(string what, TradeItem item, int sockets, string figure, double expected)
        {
            var n = RuneAdjust.AsSite(item, true, true);
            var got = figure == "pdps" ? n.Pdps : n.Armour;
            Check($"{what}: {RuneAdjust.IronRuneSockets(item)} sockets for runes ({sockets}), {figure} with Greater Iron Runes {got:0.#} ({expected:0.#}) - \"{RuneAdjust.IronSocketWords(item)}\"",
                RuneAdjust.IronRuneSockets(item) == sockets && got is { } g && Math.Abs(g - expected) < 0.05);
        }
        var classOfBase = RuneAdjust.ClassOfBase;
        try
        {
            RuneAdjust.ClassOfBase = null;
            Iron("body armour with no sockets", Made("Body Armours", 0, armour: 1000), 2, "ar", 1360);
            Iron("two hand sword with 1 socket", Made("Two Hand Swords", 1, pdps: 300), 2, "pdps", 408);
            Iron("one hand sword with no sockets", Made("One Hand Swords", 0, pdps: 200), 1, "pdps", 236);
            Iron("shield with no sockets", Made("Shields", 0, armour: 500), 1, "ar", 590);
            Iron("quarterstaff with 3 sockets (more than Artificer's Orbs give: kept)", Made("Quarterstaves", 3, pdps: 250), 3, "pdps", 385);
            Iron("corrupted body armour with no sockets (nothing can be added)", Made("Body Armours", 0, armour: 1000, corrupted: true), 0, "ar", 1000);
            Iron("mirrored body armour with 1 socket", Made("Body Armours", 1, armour: 1000, mirrored: true), 1, "ar", 1180);
            Iron("body armour he set to 1 socket on the page (his count)", Made("Body Armours", 1, armour: 1000, set: true), 1, "ar", 1180);
            Check("corrupted body armour with no sockets: no Greater Iron Rune button (IronRunesChange false)", !RuneAdjust.IronRunesChange(Made("Body Armours", 0, armour: 1000, corrupted: true)));
            Check("body armour with no sockets: the button shows (IronRunesChange true)", RuneAdjust.IronRunesChange(Made("Body Armours", 0, armour: 1000)));
            Check("ring: no sockets for runes", RuneAdjust.IronRuneSockets(Made("Rings", 0)) == 0);
            Check("a listing with no class known (no ClassOfBase): its own sockets, 0", RuneAdjust.IronRuneSockets(Made("", 0, armour: 900)) == 0);
            RuneAdjust.ClassOfBase = b => b == "Made Up Base" ? "Body Armour" : null;
            Iron("a listing with no class of its own, its base's class Body Armour (ClassOfBase)", Made("", 0, armour: 900), 2, "ar", 1224);
            RuneAdjust.ClassOfBase = null;
            // The page's socket limit as round 96 set it (socket-limits), moved unchanged.
            foreach (var (cls, has, expected) in new[] { ("Two Hand Swords", 0, 3), ("One Hand Swords", 0, 2), ("Body Armours", 4, 4), ("Rings", 0, 0), ("Rings", 1, 1), ("", 0, 0), ("Boots", 0, 2) })
            {
                var item = Made(cls, has, pdps: cls.Contains("Sword") ? 100 : null, armour: cls.Contains("Sword") ? null : 100);
                Check($"socket limit on the page: {(cls.Length == 0 ? "no class" : cls)} with {has} -> {RuneAdjust.SocketLimit(item)} ({expected})", RuneAdjust.SocketLimit(item) == expected);
            }
        }
        finally { RuneAdjust.ClassOfBase = classOfBase; }
        Console.WriteLine(bad == 0 ? "iron-sockets-check: all OK" : $"iron-sockets-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
