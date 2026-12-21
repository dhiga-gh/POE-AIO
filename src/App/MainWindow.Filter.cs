using System.IO;
using System.Windows.Controls;
using PoE2PriceTool.App.Filter;
using PoE2PriceTool.App.Game;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// The Loot filter page's place in the window (Dillon 12-17 03:03 UTC: "I'd love us to build our own into the system"): the filter he works on, shared by the
/// page and the agent's tools (Agent/MainWindow.AgentFilter.cs), and what the page needs of the window - prices, the agent, the game's folder for its sounds.
/// </summary>
public partial class MainWindow
{
    FilterEditor? _filter;
    /// <summary>The Loot filter page's base prices (round 67b), kept while the app runs so a refresh goes on when he leaves the page.</summary>
    FilterBasePrices? _basePrices;
    /// <summary>The Uniques page's hidden uniques' prices (round 70), kept as the base prices are.</summary>
    FilterUniquePrices? _uniquePrices;

    /// <summary>The folder the game reads its filters from; a check run works in the folder POE2PT_FILTERS names and never in his.</summary>
    string FilterFolder => !TestMode ? Path.GetDirectoryName(GameDisplay.ConfigFile)!
        : Environment.GetEnvironmentVariable("POE2PT_FILTERS") is { Length: > 0 } f ? f : Paths.Data("no-filters");

    FilterEditor TheFilter => _filter ??= new FilterEditor(FilterFolder, () => GameData.Current);

    void StartFilterPage()
    {
        var host = new FilterHost
        {
            Editor = TheFilter,
            Price = name => _e.Rates.ByName(name)?.Ex,
            Format = ex => _e.Format(ex),
            FormatShort = ex => _e.FormatShort(ex),
            AskAsync = (words, onScreen) => _agent is { } a ? a.AskTypedAsync(words, onScreen) : Task.FromResult("The agent has not started."),
            TalkKey = () => _e.Settings.Agent.HotMicKey,
            GameFolder = () => _e.Game?.Folder,
            Test = TestMode,
            BasePrices = _basePrices ??= new FilterBasePrices(_e),
            UniquePrices = _uniquePrices ??= new FilterUniquePrices(_e),
        };
        Closed += (_, _) => { _basePrices?.AppCloses(); _uniquePrices?.AppCloses(); };
        // The game's bases (their levels, classes and defences) come with the Compendium's data: the page opens once they are read.
        host.Ready = async () => { if (GameData.Current == null) await GameData.LoadAsync(_e.Game); };
        FilterPanel.Host = host;
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_FILTER_PAGE") is { Length: > 0 } script) _ = FilterPanel.CheckAsync(script);
    }

    /// <summary>
    /// The page a number on the command line names. The numbers are older than the Loot filter tab and stay as they were: 5 the Compendium, 6 Settings;
    /// 7 is the Loot filter, 8 Buy maps (round 98). Since Buy maps sits after Item search, 3 and 4 are named too.
    /// </summary>
    void ShowPageNumber(int page)
    {
        if (page switch { 3 => LivePage, 4 => MonitorPage, 5 => CompendiumPage, 6 => SettingsPage, 7 => FilterPage, 8 => BuyPage, _ => (TabItem?)null } is { } tab)
            Pages.SelectedItem = tab;
        else Pages.SelectedIndex = page;
    }
}
