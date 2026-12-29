using System.Windows;
using System.Windows.Threading;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// Claude's check runs only (round 138): POE2PT_LINE_CURRENCY_CHECK=<catalyst>[|<base type>] opens "What makes this line?" on a made-up rare ring's
/// "+# to maximum Life" line (Vitalic Ring unless named), made by a Perfect Exalted Orb with the Omen of Catalysing Exaltation and that catalyst, and
/// closes it after POE2PT_PICKER_CLOSE seconds (counted from when it opens, once the game's modifiers are read) (10 when not set); with POE2PT_DIALOG_SHOTS it is pictured opening and closing. Nothing is saved, priced
/// or searched: the made-up base is in no list.
/// CLAUDE-CHOICE(line-currency-check-hook): a hook of its own beside the picker hooks | IMPLIES: the player's app never has TestMode, so it never runs.
/// </summary>
public partial class MainWindow
{
    void StartLineCurrencyCheck()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_LINE_CURRENCY_CHECK") is not { Length: > 0 } asked) return;
        var parts = asked.Split('|');
        var catalyst = parts[0];
        var baseType = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : "Vitalic Ring";
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("POE2PT_PICKER_CLOSE"), out var s) && s > 0 ? s : 10;
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(1500);
            // The game's modifiers and poe2db's weights first, or the pop-up has no odds to show.
            for (var i = 0; i < 180 && (GameMods.Current is null || ModWeights.Current is null); i++) await Task.Delay(500);
            await Task.Run(() => CraftOdds.Warm());
            var b = new CraftingBase { Name = "made-up ring (check)", BaseType = baseType, ItemClass = "Ring", Rarity = "rare", MinItemLevel = 82 };
            var o = new CraftOutcome
            {
                Case = "best", Rarity = "rare",
                Affixes = [new AffixSpec { Text = "+# to maximum Life", UpToTier = 1, Generation = "prefix", Uses = ["Perfect Exalted Orb", "Omen of Catalysing Exaltation", catalyst] }],
            };
            b.Outcomes.Add(o);
            var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            close.Tick += (_, _) =>
            {
                close.Stop();
                foreach (var w in OwnedWindows.OfType<Window>().Where(w => w.Title == "What makes this line").ToList()) w.Close();
            };
            close.Start();
            Log.Info($"Line currency check: opened on a made-up {baseType} with {catalyst}.");
            var picked = PickLineCurrency(b, o, 0, 1);
            Log.Info($"Line currency check: closed - {(picked is null ? "nothing picked" : string.Join(" + ", picked))}.");
        }, DispatcherPriority.ApplicationIdle);
    }
}
