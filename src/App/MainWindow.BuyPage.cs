using PoE2PriceTool.App.Buy;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The Buy maps page's place in the window (round 98, Dillon 12-21 17:32 UTC: "I want to build a UI specifically for looking to buy waystones and tablets."):
/// its searches (MapBuyer), the price words, and the Item search page's trade site for Open on Item search.
/// Round 99 (his 12-21 18:54 UTC: "Can you put in buttons to buy or travel to Hideout, essentially, to buy them?"): a listing's Travel to hideout and
/// Whisper go through the live search connection as a price check listing's do (LiveSearchService.ListingActionAsync: a signed fetch of the listing, then
/// the site's Travel to Hideout or Direct Whisper) - only on his click, never in a check run (the page's buttons are off there).
/// </summary>
public partial class MainWindow
{
    void StartBuyPage()
    {
        BuyPanel.Host = new BuyHost
        {
            // Round 150: the Waystone searches go with his trade site sign-in, read from the app's browser as the live searches read it (never in a check run)
            Buyer = new MapBuyer(_e)
            {
                Signed = TestMode ? null : () => _live is null ? Task.FromResult<PoE2PriceTool.Net.SignedSend?>(null) : _live.SignedAsync(),
            },
            Format = ex => _e.Format(ex),
            OpenSearch = OpenSearchInBrowser,
            Alike = key => _e.Stats.AlikeForMaps(key),
            Act = async (listing, searchId, travel) => _live is null ? ("not sent: the trade site connection has not started", null)
                : await _live.ListingActionAsync(searchId, listing, travel),
            GoLive = (name, league, searchId) => StartLiveFromSearch(name, league, searchId), // round 103: Open in live search
            Test = TestMode,
        };
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_BUY_CHECK") is { Length: > 0 } script) _ = BuyPanel.CheckAsync(script);
    }
}
