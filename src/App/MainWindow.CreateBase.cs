using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PoE2PriceTool.Config;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// "Create base" on the price check (round 46). Dillon 12-15 07:20 UTC (00:20 his time): "I'd love to get a create base button as well created. So like
/// that's on this screen here. So you can do crafting calculations, just takes it, basically sets this up as the base for what you're starting with. So
/// you can do crafting calculations."
/// </summary>
public partial class MainWindow
{
    /// <summary>The head's "Create base" chip, sized as "Accurate search" and the Greater Iron Runes button beside it.</summary>
    /// <summary>
    /// Round 49 - Dillon 12-15: "I don't see a send to crafting bases." The button was in the item's head, under Accurate search, which scrolls out of
    /// view on a long item; it is now in the price's button row under the price (ShowCheckPrice), beside Create live search, which stays in view.
    /// CLAUDE-CHOICE(send-to-bases-words): it reads "⚒ Send to crafting bases", his words for it | IMPLIES: the same button as round 46's Create base.
    /// </summary>
    bool CanCreateBase(CheckEntry entry) =>
        entry.Item.BaseType.Length > 0 && (_e.Names?.ItemClass(entry.Item.BaseType) ?? _e.ClassOf(entry.Item) ?? entry.Copied?.ItemClass) is { Length: > 0 };

    Button CreateBaseButton(CheckEntry entry)
    {
        var button = new Button
        {
            Content = "⚒ Send to crafting bases", Height = 32, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 6), FontSize = 13,
            IsEnabled = !entry.Busy,
            ToolTip = "Adds this item to Crafting bases as the base you start from - its base, rarity, item level, sockets and the lines ticked here - and " +
                      "opens it there, where its outcomes, their currency and their odds are worked out. It is priced there at once (1 trade search).",
        };
        button.Click += async (_, _) => await CreateBaseFromCheckAsync(entry, button);
        return button;
    }

    /// <summary>
    /// The price-checked item as a crafting base: its base type and class, rarity, item level, sockets, and the lines the price check compares now.
    /// CLAUDE-CHOICE(create-base-lines): the base's lines are the ones ticked on the price check (ItemPricer.ComparedLines - the catalogue's gold lines and
    /// his own ticks), each at its tier "or better" (a line with no tier at its least roll as the price check asks it), counted through the same trade-site
    /// total the catalogue counts it in; its prefix or suffix side from the item's own tiers | IMPLIES: a line he unticked is not in the base, the
    /// totals he ticked (total Elemental Resistance and the like) are not either - both can be added in the builder, which "Update" saves.
    /// CLAUDE-CHOICE(create-base-item-level): the base asks at least this item's level and sockets (the item he starts from) | IMPLIES: its price is of
    /// items at least as high a level; the builder's boxes change that.
    /// CLAUDE-CHOICE(create-base-name): "&lt;item name&gt; (&lt;base&gt;)" for a rare or unique, the base alone otherwise, with " 2", " 3" ... when the list has the
    /// name already (FreeBaseName) | IMPLIES: pressing it twice adds two bases.
    /// CLAUDE-CHOICE(create-base-adds): one press adds it to crafting-bases.json, opens the Crafting bases page on it (the builder, its currency and
    /// outcomes showing it) and prices it at once, as "Add as new" does | IMPLIES: each press spends one trade search; "Remove" takes it away again.
    /// </summary>
    async Task CreateBaseFromCheckAsync(CheckEntry entry, Button button)
    {
        var item = entry.Item;
        var cls = _e.Names?.ItemClass(item.BaseType) ?? _e.ClassOf(item) ?? entry.Copied?.ItemClass ?? "";
        if (cls.Length == 0)
        {
            button.ToolTip = $"Not added: the app does not know what kind of item \"{item.BaseType}\" is yet.";
            Log.Info($"Price check, Create base: not added, no item class for {item.BaseType}: {entry.Title}");
            return;
        }
        var affixes = new List<AffixSpec>();
        foreach (var m in _e.Pricer.ComparedLines(item, OptionsOf(entry)))
        {
            var key = m.StatId[(m.StatId.IndexOf('.') + 1)..];
            var own = item.Mods.FirstOrDefault(x => x.StatId == m.StatId) ?? item.Mods.FirstOrDefault(x => x.StatKey.Length > 0 && x.StatKey == key);
            var generation = m.StatId.StartsWith("rune.", StringComparison.Ordinal) ? AugmentGen
                : m.StatId.StartsWith("enchant.", StringComparison.Ordinal) ? CorruptedGen
                : own?.Tiers.FirstOrDefault() is { } t ? (t.IsPrefix ? "prefix" : "suffix") : "";
            var tiered = m.Tier < NotableMatcher.NoTier;
            affixes.Add(new AffixSpec
            {
                Text = m.Text, StatId = m.StatId, UpToTier = tiered ? m.Tier : null, Min = tiered ? null : m.Floor, Pseudo = m.Pseudo, Times = m.Times,
                Generation = generation,
            });
        }
        var rarity = item.Rarity.ToLowerInvariant() is var r && r is "normal" or "magic" or "rare" ? r : "any";
        var wanted = item.Rarity is "Rare" or "Unique" && item.Name.Length > 0 && item.Name != item.BaseType ? $"{item.Name} ({item.BaseType})" : item.BaseType;
        var nb = new CraftingBase
        {
            Name = FreeBaseName(wanted, _e.Bases.Bases), BaseType = item.BaseType, ItemClass = cls, Rarity = rarity, MinItemLevel = Math.Clamp(item.ItemLevel, 0, 100),
            MinSockets = Math.Clamp(item.OpenSockets, 0, 6), Affixes = affixes, Join = "and",
        };
        var hint = new TextBlock();
        var select = -1;
        if (!SaveBases(list =>
            {
                nb.Name = FreeBaseName(nb.Name, list); // the file read again first (his own edits) may hold the name
                list.Add(nb);
                select = list.Count - 1;
                return null;
            }, hint))
        {
            button.ToolTip = "Not added: " + hint.Text;
            Log.Info($"Price check, Create base: not added ({hint.Text}): {entry.Title}");
            return;
        }
        Log.Info($"Price check, Create base: added \"{nb.Name}\" ({Describe(nb)}) from {entry.Title}");
        // The Crafting bases page, then the new base picked in its list once the page is laid out (it is built the first time it shows).
        if (Pages.Items.OfType<TabItem>().FirstOrDefault(tab => tab.Header as string == "Crafting bases") is { } crafting) Pages.SelectedItem = crafting;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        EnsureCraftingPage();
        RedrawBaseRows();
        BasesGrid.SelectedIndex = -1;
        BasesGrid.SelectedIndex = select; // its SelectionChanged loads it into the builder and shows its currency and outcomes
        _bForm.Hint.Text = $"Created from the price check: \"{nb.Name}\"; pricing it now.";
        // The list scrolled to it after each redraw: pricing draws the list again as it starts and ends (RedrawBaseRows fills it anew), which put it
        // back at its top in the first pictures of 46b, the new base below the fold.
        var pricing = PriceBaseAsync(nb, why: "created from the price check");
        ShowPicked();
        await pricing;
        ShowPicked();

        void ShowPicked()
        {
            if (BasesGrid.SelectedItem is not { } row) return;
            BasesGrid.ScrollIntoView(row);
            _ = Dispatcher.BeginInvoke(() => { if (BasesGrid.SelectedItem == row) BasesGrid.ScrollIntoView(row); }, DispatcherPriority.Background);
        }
    }
}
