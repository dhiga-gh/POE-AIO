using System.Text.Json.Nodes;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.Stash;

public sealed class PricedItem
{
    /// <summary>Where it lies and the item; set again when its asking price is read after it (AskingPrices.Take).</summary>
    public required Listing Listing { get; set; }
    public PriceResult? Price
    {
        get => _price;
        set => (_price, PricedAt) = (value, value is null ? null : DateTime.UtcNow);
    }
    PriceResult? _price;
    /// <summary>When it got its price (UTC).</summary>
    public DateTime? PricedAt { get; private set; }
    public bool Notable { get; set; }

    /// <summary>Takes the price of the same item as it was read before, with its time (WaystonePage.Put).</summary>
    internal void Keep(PricedItem before) => (_price, PricedAt, Notable) = (before._price, before.PricedAt, before.Notable);
}

public sealed class StashTab
{
    public required string Name { get; init; }
    public List<PricedItem> Items { get; } = [];

    /// <summary>Which page of the game this is, read with the mouse (WaystonePage.cs, PageLayout): his Waystones (round 60), his tablets or his shop (round 64);
    /// None: a public tab read from the trade site.</summary>
    public PageKind Page { get; init; }
    public bool WaystonePage { get => Page == PageKind.Waystones; init { if (value) Page = PageKind.Waystones; } }
    public bool TabletPage => Page == PageKind.Tablets;
    public bool ShopPage => Page == PageKind.Shop;
    /// <summary>Read with the mouse, whichever page it is.</summary>
    public bool ReadPage => Page != PageKind.None;
    /// <summary>The grid's rows: as many as its columns, 8 on a page of Waystones or tablets.</summary>
    public int Rows => ReadPage ? PageLayout.Of(Page).Rows : Size;

    /// <summary>12 for a normal tab, 24 for a quad tab (any item past column or row 12).</summary>
    public int Size => Items.Any(i => i.Listing.X + i.Listing.Item.W > 12 || i.Listing.Y + i.Listing.Item.H > 12) ? 24 : 12;
    public double TotalEx => Items.Sum(i => i.Price?.Ex ?? 0);
    public int NotableCount => Items.Count(i => i.Notable);
    public int PricedCount => Items.Count(i => i.Price != null);
}

/// <summary>
/// Your public tabs, found on the trade site by your account name. Dillon 12-05 20:37: "ok great lets use that then for the public page."
/// One search lists at most 100 items, so a bigger set is split by category, then sub-category, then rarity.
/// Every item is catalogued; the ones worth the threshold or more are notable (his 20:55: "it just catalogs it and it's like, hey,
/// these things are worth something").
/// </summary>
public sealed class PublicTabReader(Engine e)
{
    /// <summary>Reads every item in the account's public tabs (no prices yet).</summary>
    public async Task<List<StashTab>> ReadAsync(string account, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(account)) throw new InvalidOperationException("No account name - set it in Settings (as the trade site shows it, with its #1234).");
        var listings = new List<Listing>();
        await CollectAsync(BaseQuery(account), "your public tabs", listings, progress, ct);
        var tabs = listings
            .DistinctBy(l => l.Id)
            .GroupBy(l => l.StashName)
            .Select(g =>
            {
                var tab = new StashTab { Name = g.Key.Length > 0 ? g.Key : "(no tab name)" };
                tab.Items.AddRange(g.OrderBy(l => l.Y).ThenBy(l => l.X).Select(l => new PricedItem { Listing = l }));
                return tab;
            })
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        progress?.Report($"Read {listings.Count} items in {tabs.Count} public tabs.");
        return tabs;
    }

    /// <summary>The items PriceAsync will price, in its order: the free ones (exchange rate, nothing notable) first, then those that need a
    /// trade search. unpricedOnly leaves out the items that already have a price.</summary>
    public List<PricedItem> PriceOrder(IReadOnlyList<StashTab> tabs, bool unpricedOnly = false) =>
        tabs.SelectMany(t => t.Items)
            .Where(i => !unpricedOnly || i.Price is null)
            .OrderByDescending(i => e.Pricer.IsFree(i.Listing.Item))
            .ToList();

    /// <summary>
    /// Prices the tabs' items in PriceOrder's order (every item, or with unpricedOnly the ones without a price yet). Each item is reported
    /// when it is done, priced or not.
    /// An item whose pricing fails is logged (Log.Error "stash"), left without a price and skipped.
    /// CLAUDE-CHOICE(price-errors-continue): one item's error does not stop the other 90; three failures in a row stop the run (the site or
    /// the connection is down, not the item), with the last error thrown.
    /// how (round 64): prices an item another way, null for the ones it leaves to this (his shop's items are priced as the Price check page does).
    /// </summary>
    public async Task PriceAsync(IReadOnlyList<StashTab> tabs, IProgress<PricedItem>? progress = null, CancellationToken ct = default, bool unpricedOnly = false,
        Func<PricedItem, Task<PriceResult>?>? how = null)
    {
        var threshold = e.ThresholdEx;
        e.Pricer.BeginRefresh(); // fresh prices every refresh (Dillon 12-05 21:26)
        var items = PriceOrder(tabs, unpricedOnly);
        var failedInARow = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                e.LearnTiers(item.Listing.Item);
                item.Price = await (how?.Invoke(item) ?? e.Pricer.PriceAsync(item.Listing.Item, ct, item.Listing.Id));
                item.Notable = item.Price.Ex is { } ex && ex >= threshold;
                failedInARow = 0;
            }
            catch (Exception err) when (!ct.IsCancellationRequested) // a timeout's TaskCanceledException is an error; a Stop is not
            {
                item.Price = null;
                item.Notable = false;
                Log.Error("stash", $"Pricing {item.Listing.Item.DisplayName} ({item.Listing.StashName}, column {item.Listing.X + 1}, row {item.Listing.Y + 1}) failed: {err.Message}", err,
                    new { item.Listing.Id, item.Listing.StashName, item.Listing.Item.BaseType, item.Listing.Item.Rarity });
                if (++failedInARow >= 3) throw;
            }
            progress?.Report(item);
        }
    }

    static JsonObject BaseQuery(string account) => new()
    {
        ["query"] = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = "any" },
            ["filters"] = new JsonObject
            {
                ["trade_filters"] = new JsonObject
                {
                    ["filters"] = new JsonObject
                    {
                        ["account"] = new JsonObject { ["input"] = account.Trim() },
                        ["sale_type"] = new JsonObject { ["option"] = "any" },
                    },
                },
            },
        },
        ["sort"] = new JsonObject { ["price"] = "asc" },
    };

    async Task CollectAsync(JsonObject query, string label, List<Listing> into, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report($"Searching {label} ...");
        var search = await e.Trade.SearchAsync(e.Settings.League, query, ct);
        if (search.Total <= search.Ids.Count)
        {
            if (search.Ids.Count > 0)
            {
                progress?.Report($"Reading {label}: {search.Ids.Count} items ...");
                into.AddRange(await e.Trade.FetchAsync(search, search.Ids, ct));
            }
            return;
        }

        var splits = Splits(query);
        if (splits.Count == 0)
        {
            Log.Warn($"{label}: {search.Total} items, more than one search lists ({search.Ids.Count}); {search.Total - search.Ids.Count} not read.");
            into.AddRange(await e.Trade.FetchAsync(search, search.Ids, ct));
            return;
        }
        foreach (var (narrowed, name) in splits) await CollectAsync(narrowed, $"{label} / {name}", into, progress, ct);
    }

    /// <summary>The query split one level finer: top categories, then a category's sub-categories, then rarities.</summary>
    List<(JsonObject Query, string Name)> Splits(JsonObject query)
    {
        var typeFilters = TypeFilters(query);
        var category = typeFilters["category"]?["option"]?.GetValue<string>();
        IEnumerable<(string Id, string Text)> options;
        string field;
        if (category == null)
        {
            field = "category";
            options = e.CategoryOptions.Where(o => !o.Id.Contains('.'));
        }
        else if (e.CategoryOptions.Any(o => o.Id.StartsWith(category + ".")) && typeFilters["rarity"] == null && !category.Contains('.'))
        {
            field = "category";
            options = e.CategoryOptions.Where(o => o.Id.StartsWith(category + "."));
        }
        else if (typeFilters["rarity"] == null)
        {
            field = "rarity";
            options = [("normal", "Normal"), ("magic", "Magic"), ("rare", "Rare"), ("unique", "Unique")];
        }
        else return [];

        return options.Select(o =>
        {
            var q = (JsonObject)query.DeepClone();
            TypeFilters(q)[field] = new JsonObject { ["option"] = o.Id };
            return (q, o.Text);
        }).ToList();
    }

    static JsonObject TypeFilters(JsonObject query)
    {
        var filters = (JsonObject)query["query"]!["filters"]!;
        if (filters["type_filters"] is not JsonObject tf) filters["type_filters"] = tf = new JsonObject();
        if (tf["filters"] is not JsonObject f) tf["filters"] = f = new JsonObject();
        return f;
    }
}
