using PoE2PriceTool.App.Buy;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// The Buy maps page's place in the window (round 98, Dillon 12-21 17:32 UTC: "I want to build a UI specifically for looking to buy waystones and tablets."):
/// its searches (MapBuyer), the price words, and the Item search page's trade site for Open on Item search.
/// </summary>
public partial class MainWindow
{
    void StartBuyPage()
    {
        BuyPanel.Host = new BuyHost
        {
            Buyer = new MapBuyer(_e),
            Format = ex => _e.Format(ex),
            OpenSearch = OpenSearchInBrowser,
            Alike = key => _e.Stats.AlikeForMaps(key),
            Test = TestMode,
        };
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_BUY_CHECK") is { Length: > 0 } script) _ = BuyPanel.CheckAsync(script);
    }
}
