using System.Windows;
using System.Windows.Controls;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 101, Switch base. Dillon 12-21 21:12 UTC (a picture of the price check on a Topaz Ring): "There needs to be a way to switch bases as well. Like
/// at the top section here, if you want to put a switch base button."
/// The price check's head has "Switch base" beside "This base only": it opens New item's window on the item's own type (rings for a ring), its base
/// ringed; another base picked and "Switch to it" pressed, the item is that base - its modifiers kept, its implicit the new base's, its name, picture
/// and damage the new base's - and, as after any change on the page, "Search again" prices it.
/// CLAUDE-CHOICE(switch-base-kept): every modifier line is kept as it is, with its tier, even one the new base could not roll (a Strength helmet's
/// armour line on an Intelligence helmet) | IMPLIES: he takes such a line off with its ✕; the page does not judge which lines the base allows.
/// CLAUDE-CHOICE(switch-base-figures): a weapon's damage is worked out again for the new base (its physical hit from the base's, its added damage and
/// its own increase kept; its attacks per second by the bases' speeds); armour's defences are dropped - the game files the app reads give no base
/// armour, evasion or energy shield - so they are neither shown nor searched until the item is copied on that base | IMPLIES: a switched armour piece
/// is priced by its lines alone; the page says so.
/// </summary>
public partial class MainWindow
{
    /// <summary>What a switched base changes on the item's copy (CopyItem): its base, type line and picture, its required level, a weapon's numbers
    /// worked out again (null: none), and NoFigures - the base's own defences or damage dropped, as they could not be worked out.</summary>
    sealed record SwitchedBase(string BaseType, string TypeLine, string BaseArt, int RequiredLevel, (double? Dps, double? Pdps, double? Edps, double Aps)? Weapon,
        bool NoFigures);

    /// <summary>True for an item whose base can be switched: a normal, magic or rare item of a class New item offers bases of.</summary>
    bool CanSwitchBase(CheckEntry entry, string? itemClass) =>
        itemClass is { Length: > 0 } && entry.Item.Rarity is "Normal" or "Magic" or "Rare" && EquipmentBases.IsGear(itemClass) && entry.Item.BaseType.Length > 0;

    /// <summary>The head's "Switch base" button.</summary>
    Button SwitchBaseButton(CheckEntry entry)
    {
        var button = new Button
        {
            Content = "Switch base", Height = 28, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 6), FontSize = 11,
            FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsEnabled = !entry.Busy,
            ToolTip = $"Make this item another base of its type: its modifiers stay, its implicit becomes the new base's. Then \"Search again\" prices it.",
        };
        button.Click += async (_, _) => await PickBaseAsync(entry);
        return button;
    }

    /// <summary>The base picked in Switch base, put on the item (CLAUDE-CHOICE(switch-base-kept), (switch-base-figures)); the page marks it changed.</summary>
    void SwitchBase(CheckEntry entry, EquipmentBases.Base to)
    {
        if (entry.Busy || entry.Item.BaseType.Equals(to.Name, StringComparison.OrdinalIgnoreCase)) return;
        CommitTicks(entry);
        EnsureOwnItem(entry);
        var item = entry.Item;
        var from = item.BaseType;
        var was = (_newItemBases ?? []).FirstOrDefault(b => b.Name.Equals(from, StringComparison.OrdinalIgnoreCase));
        var itemClass = _e.ClassOf(item) ?? to.ItemClass;

        // The implicits: the old ones' place in their ranges (switch-base-implicit-roll), the new base's lines read as a copy's.
        var oldImplicits = item.Mods.Where(m => m.Kind == "implicit").ToList();
        var fraction = oldImplicits.Select(RollPlace).FirstOrDefault(f => f is not null);
        var newImplicits = NewItemChoice.BaseImplicitMods(itemClass, to.Name, item.Rarity, to.Implicits, fraction, _e);

        var weapon = WeaponAfterSwitch(item, was?.Weapon, to.Weapon);
        var hasFigures = item.Armour is not null || item.Evasion is not null || item.EnergyShield is not null || item.Pdps is not null || item.Edps is not null || item.Dps is not null;
        var typeLine = item.TypeLine.Contains(from, StringComparison.Ordinal) ? item.TypeLine.Replace(from, to.Name, StringComparison.Ordinal) : to.Name;
        // The required level: the new base's, or the old one where the item's modifiers asked more than its base did.
        var required = Math.Max(to.RequiredLevel, was is not null && item.RequiredLevel <= was.RequiredLevel ? 0 : item.RequiredLevel);
        var switched = new SwitchedBase(to.Name, typeLine, EquipmentBases.ArtFor(to.Name) ?? "", required, weapon, NoFigures: weapon is null && hasFigures);
        entry.Item = item = CopyItem(item, switched: switched);
        entry.MadeAny = false; // round 115b: a base picked, its damage is worked out from it (FillMadeFigures)

        // Each old implicit's place given to the new base's line at its index (Parts stay in step with the lines, as ReplaceLines keeps them); an old one
        // past the new base's count is taken off, a new one past the old count goes at the end (as a picked line does).
        var changes = new List<string>();
        for (var k = 0; k < Math.Max(oldImplicits.Count, newImplicits.Count); k++)
        {
            var old = k < oldImplicits.Count ? oldImplicits[k] : null;
            var now = k < newImplicits.Count ? newImplicits[k] : null;
            var at = old is null ? -1 : item.Mods.IndexOf(old);
            if (old is not null && at < 0) continue;
            if (now is null)
            {
                item.Mods.RemoveAt(at);
                if (at < entry.Parts.Count) entry.Parts.RemoveAt(at);
                entry.TakenOff.Add(old!.Text);
                changes.Add($"\"{old.Text}\" taken off");
            }
            else if (old is null)
            {
                item.Mods.Add(now);
                changes.Add($"\"{now.Text}\" added");
            }
            else
            {
                item.Mods[at] = now;
                entry.ChangedFrom[now] = entry.ChangedFrom.Remove(old, out var before) ? before : old.Text;
                changes.Add($"\"{old.Text}\" -> \"{now.Text}\"");
            }
            if (now is not null) entry.TierFrom[now] = $"the implicit of {to.Name} (switched from {from})";
            if (old is not null) entry.TierFrom.Remove(old);
            // His ticks follow the line: the new implicit ticked, unticked or Exact as he had the old one.
            if (old?.StatId is not null)
            {
                var oldKey = NotableMatcher.TickKey(old);
                var newKey = now?.StatId is not null ? NotableMatcher.TickKey(now) : null;
                foreach (var set in new[] { entry.Added, entry.Removed, entry.Exact })
                    if (set.Contains(oldKey))
                    {
                        if (newKey is not null) set.Add(newKey);
                        if (!item.Mods.Any(m => m.StatId != null && NotableMatcher.TickKey(m) == oldKey)) set.Remove(oldKey);
                    }
            }
        }
        // The first base it was on, for the page's note (kept when he switches back: dropped defences do not come back with it).
        entry.SwitchedFrom ??= from;
        if (switched.NoFigures) entry.FiguresDropped = was?.Weapon is not null || to.Weapon is not null ? "damage" : "defences";
        entry.Picture = null;
        CheckItemArt(item, p => entry.Picture = p);
        Log.Info($"Price check, base switched: {entry.Title}: {from} -> {to.Name}; implicits: {(changes.Count == 0 ? "none" : string.Join("; ", changes))}; "
                 + (weapon is { } w ? $"damage worked out again: {w.Pdps?.ToString("0.#") ?? "-"} physical, {w.Edps?.ToString("0.#") ?? "-"} elemental, {w.Aps:0.##} attacks a second"
                     : switched.NoFigures ? "its defences or damage dropped (the new base's are not known)" : "no defences or damage"));
        // Round 119: his later line changes are worked out from the item on its new base (FillCopiedFigures), not from the copy on the old one.
        entry.LinesFrom = CopyItem(item);
        entry.DamageWorkedOut = false;
        MarkChanged(entry);
    }

    /// <summary>Where a line's number stands in its range, 0 (its low end) to 1 (its high end); null when it has no range.</summary>
    static double? RollPlace(ItemMod mod) =>
        mod.Tiers is [{ Min: { } lo, Max: { } hi }] && hi != lo && mod.Values is [var v, ..] ? Math.Clamp((Math.Abs(v) - Math.Min(lo, hi)) / Math.Abs(hi - lo), 0, 1) : null;

    /// <summary>
    /// A weapon's damage on another base (switch-base-figures): its physical hit is (base + added) x its own multiplier, so the multiplier is worked back
    /// from its old base and kept with the new one; elemental and chaos damage, added by lines, keep their hit; every part is times the new attacks per
    /// second, its own speed increase kept. Null when either base's numbers are not known or the item has no attacks per second.
    /// </summary>
    static (double? Dps, double? Pdps, double? Edps, double Aps)? WeaponAfterSwitch(TradeItem item, WeaponInfo? was, WeaponInfo? to)
    {
        if (was is null || to is null || item.AttacksPerSecond <= 0 || was.AttacksPerSecond <= 0 || to.AttacksPerSecond <= 0) return null;
        var aps = item.AttacksPerSecond * to.AttacksPerSecond / was.AttacksPerSecond;
        static double Average(WeaponInfo w, Func<string, bool> kind) => w.Damage.Where(d => kind(d.Kind)).Sum(d => (d.Min + d.Max) / 2.0);
        static bool Physical(string k) => k.Equals("Physical", StringComparison.OrdinalIgnoreCase);
        static bool Elemental(string k) => k is "Fire" or "Cold" or "Lightning";
        var added = item.Mods.Where(m => m.Kind is "explicit" or "fractured" or "desecrated" or "crafted" or "rune"
                                         && m.Text.StartsWith("Adds ", StringComparison.Ordinal) && m.Text.EndsWith(" Physical Damage", StringComparison.Ordinal))
            .Sum(m => m.Value ?? 0);
        double? pdps = null;
        if (item.Pdps is { } p && p > 0 && Average(was, Physical) + added > 0)
            pdps = (Average(to, Physical) + added) * (p / item.AttacksPerSecond / (Average(was, Physical) + added)) * aps;
        else if (Average(to, Physical) > 0)
            pdps = Average(to, Physical) * aps; // the old base had no physical damage of its own (none seen in 1.0's files): the new base's alone
        double? edps = item.Edps is { } e ? Math.Max(0, e / item.AttacksPerSecond - Average(was, Elemental) + Average(to, Elemental)) * aps
            : Average(to, Elemental) > 0 ? Average(to, Elemental) * aps : null;
        var chaos = item.Dps is { } all ? Math.Max(0, all - (item.Pdps ?? 0) - (item.Edps ?? 0)) / item.AttacksPerSecond * aps : 0;
        double? dps = item.Dps is not null || pdps is not null || edps is not null ? (pdps ?? 0) + (edps ?? 0) + chaos : null;
        return (dps, pdps, edps, aps);
    }
}
