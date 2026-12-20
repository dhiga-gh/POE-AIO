using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PoE2PriceTool.Config;
using PoE2PriceTool.Live;
using PoE2PriceTool.Monitoring;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// T83, the bonded lines hidden unless Settings' "Show bonded modifiers" is on - Dillon 12-07 18:1x UTC: "I actually don't care about the bonded
/// augments. Like if you don't want to display those, it actually just clutters the screen. Maybe we could put a cog setting which displays bonded
/// modifiers. Like it applies to so little, to be honest, and they're never used, and it just kind of makes it harder to look at things. So if we
/// wanted to put a setting in there for it so we can hide that, that'd be great." A bonded line is one that starts "Bonded:" (the site's bondedMods,
/// TradeItem.SocketLines; its runeMods; a copied or stash item's rune lines). Every page that draws one asks here (one call per page): the price check's
/// item lines (AddLine) and its listing cards, the live search's listing cards, the hover card and the monitor's cards.
/// CLAUDE-CHOICE(bonded-display-only): hiding is display only - what a search uses, the records (checks.jsonl, the monitor's files) and the hover
/// tooltips' raw text are unchanged | IMPLIES: a bonded line still counts wherever it counted before; only the screen loses it.
/// CLAUDE-CHOICE(bonded-next-draw): Save draws the price check shown again at once; the live search's finds and the monitor's cards already on screen
/// change at their next draw (a new find, the monitor's next refresh or a page opened again) | IMPLIES: a card drawn before the switch keeps its lines
/// until then.
/// </summary>
public partial class MainWindow
{
    /// <summary>True when the line is a bonded one and Settings hides them (ShowBondedModifiers off, the default).</summary>
    bool BondedHidden(string text) => !_e.Settings.ShowBondedModifiers && text.TrimStart().StartsWith("Bonded:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The price check's item line: hidden as above, except one its search uses or one he added.
    /// CLAUDE-CHOICE(bonded-kept-when-searched): a bonded line he added himself (the augment picker's "Bonded Modifiers") or one ticked in the item's
    /// search still shows, with its box | IMPLIES: a line that changes the search is never hidden from him; the switch hides only lines that do nothing.
    /// </summary>
    bool BondedHidden(ItemMod mod, ICollection<string> ticked) =>
        BondedHidden(mod.Text) && !mod.ByYou && !(mod.StatId != null && ticked.Contains(NotableMatcher.TickKey(mod)));

    /// <summary>The lines left to draw (a socket's lines, a list of rune lines).</summary>
    List<string> ShownLines(IEnumerable<string> lines) => lines.Where(l => !BondedHidden(l)).ToList();

    /// <summary>A monitor card's socket with its bonded lines left out when they are hidden (the record itself is not changed).</summary>
    MonitorSocket Unbonded(MonitorSocket s) => new() { Socket = s.Socket, Type = s.Type, Name = s.Name, Lines = ShownLines(s.Lines) };

    // ===================================================================================================================================================
    // Claude's check runs (TestMode only)
    // ===================================================================================================================================================

    bool _bondedChecked;

    /// <summary>
    /// CLAUDE-CHOICE(bonded-check-hook): Claude's check runs only (TestMode) with POE2PT_BONDED_CHECK=1 - once, at the start's FillSettings: a live search
    /// listing card (MakeLiveCard) and a monitor card (MonitorCard) built from a made-up listing with two bonded lines, the switch off and on, and the
    /// count of "Bonded:" lines each draws; then settings.json's reading - a file without the field reads off, on and off written and read back. Nothing
    /// is shown, sent or saved (the settings are only written to text) | IMPLIES: none in his app.
    /// </summary>
    void StartBondedCheck()
    {
        if (!TestMode || _bondedChecked || Environment.GetEnvironmentVariable("POE2PT_BONDED_CHECK") != "1") return;
        _bondedChecked = true;
        Dispatcher.BeginInvoke(() =>
        {
            var was = _e.Settings.ShowBondedModifiers;
            try
            {
                const string json = """
                    {"id":"bonded-check","listing":{"indexed":"2026-12-07T18:00:00Z","account":{"name":"check"},"price":{"type":"~price","amount":1,"currency":"exalted"}},
                     "item":{"frameType":2,"rarity":"Rare","name":"Check","typeLine":"Vile Robe","baseType":"Vile Robe","ilvl":80,
                      "explicitMods":["+100 to maximum Energy Shield"],
                      "runeMods":["36% increased Armour, Evasion and Energy Shield","Bonded: +40 to maximum Life"],
                      "sockets":[{"group":0,"type":"rune"},{"group":0,"type":"rune"}],
                      "socketedItems":[{"socket":0,"typeLine":"Greater Iron Rune","explicitMods":["Armour: 18% increased Armour, Evasion and Energy Shield"],"bondedMods":["Bonded:","Armour: +20 to maximum Life"]},
                                       {"socket":1,"typeLine":"Greater Iron Rune","explicitMods":["Armour: 18% increased Armour, Evasion and Energy Shield"],"bondedMods":["Bonded:","Armour: +20 to maximum Life"]}]}}
                    """;
                using var doc = JsonDocument.Parse(json);
                var listing = Listing.Parse(doc.RootElement) ?? throw new InvalidOperationException("the made-up listing was not read");
                var hit = new LiveHit(new LiveRun { Spec = new LiveSearchSpec { Name = "bonded check" } }, listing, DateTime.Now, "");
                var record = new MonitorListing
                {
                    Id = "bonded-check", Name = "Check",
                    Lines = ["Vile Robe | Check | item level 80 | Rare | | quality 20 | 2 rune sockets", "explicit: +100 to maximum Energy Shield",
                             "rune: 36% increased Armour, Evasion and Energy Shield", "rune: Bonded: +40 to maximum Life"],
                    Socketed = [new MonitorSocket { Socket = 0, Type = "rune", Name = "Greater Iron Rune", Lines = ["18% increased Armour, Evasion and Energy Shield", "Bonded: +20 to maximum Life"] },
                                new MonitorSocket { Socket = 1, Type = "rune", Name = "Greater Iron Rune", Lines = ["18% increased Armour, Evasion and Energy Shield", "Bonded: +20 to maximum Life"] }],
                };
                var old = new MonitorListing { Id = "bonded-check-old", Name = "Check", Lines = record.Lines };
                var socketLines = listing.Item.Socketed.Sum(s => s.Lines.Count(l => l.StartsWith("Bonded:", StringComparison.Ordinal)));
                var parts = new List<string>();
                var pass = true;
                foreach (var on in new[] { false, true })
                {
                    _e.Settings.ShowBondedModifiers = on;
                    var live = BondedCount(MakeLiveCard(hit).Content);
                    var monitor = BondedCount(MonitorCard(record, "new", "new", "", "", "1 ex", Brushes.White, "", ""));
                    var monitorOld = BondedCount(MonitorCard(old, "new", "new", "", "", "1 ex", Brushes.White, "", ""));
                    parts.Add($"switch {(on ? "on" : "off")}: the live listing card draws {live} bonded line(s), the monitor card {monitor} (its sockets), an older " +
                              $"monitor record {monitorOld} (its rune lines)");
                    pass &= on ? live > 0 && monitor > 0 && monitorOld > 0 : live == 0 && monitor == 0 && monitorOld == 0;
                }
                Log.Info($"BONDED CHECK cards (the made-up listing's sockets carry {socketLines} bonded lines): {string.Join("; ", parts)} - {(pass ? "PASS" : "FAIL")}.");
                // settings.json: a file without the field (an older one) reads off; on and off written and read back.
                var older = JsonSerializer.Deserialize<PoE2PriceTool.Config.Settings>("""{ "league": "Standard", "performanceMode": false }""", ConfigStore.Options)!;
                bool Round(bool v) => JsonSerializer.Deserialize<PoE2PriceTool.Config.Settings>(JsonSerializer.Serialize(new PoE2PriceTool.Config.Settings { ShowBondedModifiers = v }, ConfigStore.Options), ConfigStore.Options)!.ShowBondedModifiers;
                var (rOn, rOff) = (Round(true), Round(false));
                var written = JsonSerializer.Serialize(new PoE2PriceTool.Config.Settings { ShowBondedModifiers = true }, ConfigStore.Options).Contains("\"showBondedModifiers\": true", StringComparison.Ordinal);
                var savesOk = !older.ShowBondedModifiers && rOn && !rOff && written;
                Log.Info($"BONDED CHECK saves: an older settings.json reads {(older.ShowBondedModifiers ? "on" : "off")}; on written ({(written ? "\"showBondedModifiers\": true" : "NOT WRITTEN")}) " +
                         $"reads back {(rOn ? "on" : "off")}; off reads back {(rOff ? "on" : "off")} - {(savesOk ? "PASS" : "FAIL")}.");
            }
            catch (Exception ex) { Log.Info($"BONDED CHECK failed to run: {ex.Message}"); }
            finally { _e.Settings.ShowBondedModifiers = was; }
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>How many "Bonded:" lines a card's text holds (each TextBlock's text and runs, split at ", " and "; " as the cards join them).</summary>
    static int BondedCount(object root)
    {
        var count = 0;
        void Walk(object o)
        {
            if (o is TextBlock t)
                count += t.Inlines.Count > 0
                    ? t.Inlines.OfType<Run>().Sum(r => Count(r.Text))
                    : Count(t.Text);
            if (o is DependencyObject d)
                foreach (var child in LogicalTreeHelper.GetChildren(d)) Walk(child);
        }
        static int Count(string text) => text.Split([", ", "; "], StringSplitOptions.None).Count(p => p.TrimStart().StartsWith("Bonded:", StringComparison.Ordinal));
        Walk(root);
        return count;
    }
}
