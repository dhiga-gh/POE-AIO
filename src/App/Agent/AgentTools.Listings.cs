using System.Globalization;
using System.Text.Json.Nodes;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Net;
using RollPlace = PoE2PriceTool.Overlay.RollPlace;
using TierChecker = PoE2PriceTool.Overlay.TierCheck;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// The agent's view of items and listings, for his question (Dillon 12-07 01:35 UTC): "Does he have the ability to look at the data that's being pulled?
/// And the reason I wonder that is because I want to know if like I can ask him like which item do you recommend, sort of thing, like price to
/// improvement ratio. If I did like a gear search."
/// CLAUDE'S READING (the lead's, not his words): the agent itself judges "improvement" from his question's words and his current item; the app gives it
/// the data - each listing's lines and price (search_listings; recent_checks with listings: true), and his item's lines (price_check with price: false).
/// One shape for an item everywhere (ItemJson): a listing's, a check's and his copied item's lines read alike, so the agent compares like with like.
/// </summary>
public static partial class AgentTools
{
    /// <summary>
    /// What the tools tell the agent about answering his kind of question (the brief's item 4), put in each tool's description that gives listings.
    /// </summary>
    internal const string CompareHowTo =
        "To answer \"which one gives the most for the price\": read his item first (price_check with price: false for the item under his mouse, or a " +
        "check of his own), compare each listing with it on the lines his question names (each line's number beside his; a line he has not got counts " +
        "from 0), say how much each listing improves on his item, divide by its price (price.exalts), and say which gives the most per exalt - naming " +
        "the numbers (his value, the listing's, the price).";

    /// <summary>An item's lines as the agent reads them (ItemJson's "lines"): text, kind, prefix or suffix, tier, the tier's roll range and its name.</summary>
    // Round 153: a granted skill's line (kind "skill", NotableMatcher.SkillLines) is left out - ItemJson gives the item's skills as grantedSkills.
    internal static List<object> LinesOf(TradeItem it) => it.Mods.Where(m => m.Text.Length > 0 && m.Kind is not ("pseudo" or "skill")).Select(m =>
    {
        var prefixes = m.Tiers.Count(t => t.IsPrefix && t.Tier.Length > 0);
        var suffixes = m.Tiers.Count(t => !t.IsPrefix && t.Tier.StartsWith('S'));
        return (object)new
        {
            text = m.Text,
            // explicit, implicit, rune, desecrated, fractured, crafted, enchant ... (the site's or the copy's own word for the line).
            kind = m.Kind,
            affix = prefixes > 0 && suffixes > 0 ? "prefix and suffix" : prefixes > 0 ? "prefix" : suffixes > 0 ? "suffix" : null,
            tier = m.BestTier,
            tiers = m.Tiers.Count > 1 ? string.Join(" + ", m.Tiers.Select(t => t.Tier)) : null,
            tierRange = m.Tiers is [{ Min: { } lo, Max: { } hi }] ? $"{Num(lo)}-{Num(hi)}" : null,
            modName = m.Tiers.FirstOrDefault(t => t.Name.Length > 0)?.Name,
            addedByHim = m.ByYou ? true : (bool?)null,
        };
    }).ToList();

    /// <summary>An item's damage and defences, as shown (null when it has none).</summary>
    internal static object? FiguresOf(TradeItem it)
    {
        var armour = it.ArmourShown ?? it.Armour;
        var evasion = it.EvasionShown ?? it.Evasion;
        var es = it.EnergyShieldShown ?? it.EnergyShield;
        if (!it.IsWeapon && armour is not > 0 && evasion is not > 0 && es is not > 0) return null;
        return new
        {
            dps = it.Dps is > 0 ? Round(it.Dps.Value) : (double?)null,
            physicalDps = it.Pdps is > 0 ? Round(it.Pdps.Value) : (double?)null,
            elementalDps = it.Edps is > 0 ? Round(it.Edps.Value) : (double?)null,
            attacksPerSecond = it.AttacksPerSecond > 0 ? it.AttacksPerSecond : (double?)null,
            armour = armour is > 0 ? armour : null,
            evasion = evasion is > 0 ? evasion : null,
            energyShield = es is > 0 ? es : null,
        };
    }

    /// <summary>The whole item as the agent reads it: name, base, item level, rarity, quality, its marks, sockets, figures and lines.</summary>
    internal static object ItemJson(TradeItem it) => new
    {
        name = it.Name.Length > 0 ? it.Name : null,
        baseType = it.BaseType.Length > 0 ? it.BaseType : it.TypeLine,
        itemLevel = it.ItemLevel,
        rarity = it.Rarity,
        quality = it.Quality,
        corrupted = it.Corrupted ? true : (bool?)null,
        mirrored = it.Mirrored ? true : (bool?)null,
        fractured = it.Fractured || it.HasFracturedLine ? true : (bool?)null,
        unidentified = it.Unidentified ? true : (bool?)null,
        sockets = it.Sockets > 0 ? it.Sockets : (int?)null,
        socketed = it.Socketed.Any(s => s.Name.Length > 0) ? it.Socketed.Where(s => s.Name.Length > 0).Select(s => s.Name).ToList() : null,
        grantedSkills = it.GrantedSkills.Count > 0 ? it.GrantedSkills : null,
        figures = FiguresOf(it),
        lines = LinesOf(it),
    };

    /// <summary>
    /// A listing's price: as listed ("5 divine", the site's "~price" / "~b/o"), in exalted orbs through the exchange's rate (the number to divide by),
    /// and as the app shows it in the currency "Prices in" chose.
    /// </summary>
    internal static object? PriceJson(Price? p, Engine e)
    {
        if (p is null) return null;
        var ex = e.ToExalted(p);
        return new
        {
            listed = $"{Num(p.Amount)} {p.Currency}",
            type = p.Type.Length > 0 ? p.Type : null,
            exalts = ex is { } x ? Round(x) : (double?)null,
            shown = ex is { } s ? e.Format(s) : null,
            note = ex is null ? "the exchange has no rate for its currency" : null,
        };
    }

    /// <summary>
    /// The seller's kind. CLAUDE-CHOICE(listing-seller-kind): "instant buyout" when the listing has the site's Travel to Hideout token (as the Live search's
    /// card tells "in person only" from a Travel button) or the search asks for instant buyout only; "in person" only when the search asks for
    /// in-person sellers only; else "not said" - never guessed from a whisper alone (the fresh check's M1: the app's fetch, TradeClient.FetchAsync,
    /// sends no cookie, and only the Live search's signed-in fetch is known to carry the token) | IMPLIES: on a search for both kinds (item_search and
    /// the price checks search "available") most listings read "not said"; a search set to one kind reads that kind for every listing.
    /// </summary>
    internal static string SellerKind(Listing l, string? sellersOption) =>
        l.HideoutToken.Length > 0 || sellersOption == "securable" ? "instant buyout"
        : sellersOption is "onlineleague" or "online" ? "in person"
        : "not said";

    /// <summary>When the site indexed the listing: its local time and how long ago ("3 h ago").</summary>
    internal static object? ListedJson(DateTime? indexedUtc)
    {
        if (indexedUtc is not { } at) return null;
        var ago = DateTime.UtcNow - at;
        var text = ago.TotalMinutes < 1 ? "just now"
            : ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes} min ago"
            : ago.TotalDays < 2 ? $"{(int)ago.TotalHours} h ago"
            : $"{(int)ago.TotalDays} days ago";
        return new { at = at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), ago = text };
    }

    /// <summary>
    /// One listing as the agent reads it. CLAUDE-CHOICE(listing-no-seller-name): the seller's account and character are not sent (only the kind of
    /// sale) | IMPLIES: the agent can say which listing to buy but not who sells it; the Item search page or the link shows the seller.
    /// </summary>
    internal static object ListingJson(Listing l, Engine e, string? sellersOption) => new
    {
        item = ItemJson(l.Item),
        price = PriceJson(l.Price, e),
        seller = SellerKind(l, sellersOption),
        listed = ListedJson(l.IndexedUtc),
    };

    /// <summary>The sellers a search asks for, from its id (its query's status option: "available", "securable", "onlineleague" ...); null when not set
    /// or the id cannot be read.</summary>
    internal static string? SellersOption(JsonObject query) =>
        query["status"] is JsonObject status && status["option"] is JsonValue v && v.TryGetValue<string>(out var option) ? option : null;

    /// <summary>
    /// His copied item, read without pricing: the overlay's own tier check (TierCheck - no trade search) for each modifier's tier, prefix or suffix,
    /// the best tier this base can have at its item level and where the roll sits; the price check's reading (CopiedItemReader) for its figures and
    /// stat lines.
    /// </summary>
    internal static object CopiedItemJson(CopiedItem copied, Engine e)
    {
        if (e.Stats is null || e.Names is null) throw new AgentToolException("The app's data is still loading: ask again in a moment.");
        // Settings' "Merge identical lines" (Dillon 12-06 06:50), as the page reads a copy, so his lines read the same here and in recent_checks; the
        // tier check's modifiers stay one per copied modifier (each its own tier).
        var read = CopiedItemReader.ToTradeItem(copied, e, e.Settings.Pricing.MergeIdenticalLines).Item;
        var tiers = TierChecker.Check(copied, e);
        return new
        {
            name = copied.Name.Length > 0 ? copied.Name : null,
            baseType = tiers.BaseType.Length > 0 ? tiers.BaseType : copied.TypeLine,
            itemClass = tiers.ItemClass,
            itemLevel = tiers.ItemLevel,
            rarity = copied.Rarity,
            quality = copied.Quality,
            corrupted = copied.Corrupted ? true : (bool?)null,
            mirrored = copied.Mirrored ? true : (bool?)null,
            fractured = copied.Fractured || copied.HasFracturedLine ? true : (bool?)null,
            unidentified = copied.Unidentified ? true : (bool?)null,
            sockets = copied.RuneSockets > 0 ? copied.RuneSockets : (int?)null,
            figures = FiguresOf(read),
            advancedCopy = tiers.Advanced,
            modifiers = tiers.Mods.Select(m => new
            {
                text = string.Join(" / ", m.Lines.Select(x => x.Text)),
                kind = m.Kind,
                affix = m.Generation.Length > 0 ? m.Generation : null,
                modName = m.Name.Length > 0 ? m.Name : null,
                tier = m.Tier,
                tierCount = m.TierCount > 0 ? m.TierCount : (int?)null,
                bestTierAtThisItemLevel = m.BestTier,
                tierRange = m.Lines.Any(x => x.TierRange is { Length: > 0 } and not "-") ? string.Join(" / ", m.Lines.Select(x => x.TierRange)) : null,
                roll = m.Roll == RollPlace.None ? null : m.Roll.ToString().ToLowerInvariant(),
                note = m.Reason.Length > 0 ? m.Reason : null,
            }).ToList(),
            // The lines as the trade site names them (what listings are compared on): the same shape as a listing's lines.
            lines = LinesOf(read),
            note = tiers.Note.Length > 0 ? tiers.Note : null,
        };
    }

    static string Num(double v) => v.ToString(Math.Abs(v) >= 100 ? "0" : Math.Abs(v) >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
}
