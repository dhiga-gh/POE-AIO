using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.App;

/// <summary>
/// What the stay-open picker adds to (round 13, Dillon 12-06 16:48), and the sliders that adjust a line once it is on.
/// TM1, the price check: "If I was to click any of these like selected mods, then I could go ahead and like move them on the bars. Like right now it's
/// like set to 48 and 80, for example. But like if I wanted to select higher, like I could click it and then I get a little slider to increase it." /
/// "We wouldn't need this whole like enter your value sort of thing."
/// TM6, the crafting page's base editor: "So same thing we did with the price checking scenario. Like we basically made it so you could keep adding
/// modifiers. It should also be the same here in this crafting basis section. We can sort of just keep adding modifiers for it. Like right now, it's
/// kicking me out every time I do it. And then again, clicking to go ahead and adjust the slider sort of thing would be ideal. And then to like shuffle
/// between them as well."
/// TM9, the outcome editor: "Again, same with this screen. Would love to just continue to add the modifiers sort of thing rather than get kicked out."
/// One picker serves all three (ShowAffixPicker): a PickTarget says what its left pane shows, what each side's switch reads, which modifiers are on
/// already, and what + Add does.
/// </summary>
public partial class MainWindow
{
    /// <summary>The stay-open picker's item: the price check's (CheckTarget), a crafting base being built (FormTarget) or an outcome (OutcomeTarget).</summary>
    sealed class PickTarget
    {
        /// <summary>The left pane's label: "THE ITEM SO FAR", "THE BASE SO FAR", "THE OUTCOME SO FAR".</summary>
        public required string PaneWord;
        /// <summary>A modifier row's mark when it is on already: "✓ on the item", "✓ on the base", "✓ on the outcome".</summary>
        public required string OnWord;
        /// <summary>The words the item is called by in the picker's notes: "the item", "the base", "the outcome".</summary>
        public required string Noun;
        /// <summary>Which modifiers of a side are on already (each row's "✓", and the line a pick of it replaces).</summary>
        public required Func<string, PickerOnItem> Marks;
        /// <summary>Why the switch cannot show a side, or null.</summary>
        public required Func<string, string?> SideWhy;
        /// <summary>The count beside a side's name in the switch ("2 of 3"), "" for none.</summary>
        public required Func<string, string> SideCount;
        /// <summary>The left pane drawn (again).</summary>
        public required Action<PickPane> DrawPane;
        /// <summary>A pick put on the item at once; its words (what was added, or why not) and the pane key of the line added.</summary>
        public required Func<PickWhat, PickDone> Add;
        /// <summary>Why nothing can be added right now (the price check's item being priced), or null.</summary>
        public Func<string?> Busy = () => null;
        /// <summary>True when a modifier of this side that is on already is put in again beside it, not replaced: the price check's augments while a
        /// socket is open (round 115b, AddAnotherRune). Its buttons then say "+ Add".</summary>
        public Func<string, bool> AddsAgain = _ => false;
    }

    /// <summary>A pick: a modifier at a tier (Tier null with Family = "any tier", the crafting page's), or a pseudo modifier at least Least.</summary>
    /// <remarks>Replacing: the line of the same modifier that is on already, which the pick takes the place of (ShowAffixPicker's Add).</remarks>
    sealed record PickWhat(ModFamily? Family, FamilyTier? Tier, PseudoStat? Pseudo, double? Least, bool OwnGroup, ItemMod? Replacing = null);

    /// <summary>What an add did: Added, its words for the picker's note, and the left pane's key of the (first) line added.</summary>
    sealed record PickDone(bool Added, string Words, object? Key = null);

    /// <summary>The left pane as a target draws it: its panel, the side being picked, and what a click there does.</summary>
    sealed class PickPane
    {
        public required StackPanel Panel;
        public string Generation = "";
        /// <summary>The switch moved to a side (an open place clicked).</summary>
        public required Action<string> SwitchTo;
        /// <summary>The picker's note: words, and true for a problem.</summary>
        public required Action<string, bool> Say;
        /// <summary>After a line went on or came off: the rows' marks, the pane and the switch drawn again.</summary>
        public required Action Changed;
        /// <summary>The pane alone drawn again (a line's adjuster opened, closed or moved).</summary>
        public required Action Redraw;
        /// <summary>The line whose adjuster is open (a price check line's place in the item's lines; a crafting line's AffixSpec), or null.</summary>
        public object? OpenKey;
    }

    // ---------------------------------------------------------------- the price check's item (TM1)

    /// <summary>The price check's item as the stay-open picker's target (what ShowAffixPicker's "onItem" was).</summary>
    PickTarget CheckTarget(CheckEntry entry) => new()
    {
        PaneWord = "THE ITEM SO FAR", OnWord = "✓ on the item", Noun = "the item",
        Marks = gen => OnItemLines(entry, gen),
        SideWhy = gen => CheckSideWhy(entry, gen),
        SideCount = gen =>
        {
            var item = entry.Item;
            var (maxP, maxS) = SlotsOf(item.Rarity);
            var (p, s, _) = FilledSlots(item);
            // CLAUDE-CHOICE(switch-counts): Prefixes and Suffixes "n of the rarity's slots"; Augments the filled sockets (AugmentsOn), "of" the sockets
            // when the item says how many it has; Corruption and Pseudo no count (as 10e) | IMPLIES: a made item reads "Augments 0 of" the sockets
            // Artificer's Orbs can give its class (round 115b, augment-room-orb-sockets): "0 of 2" on a body armour.
            return gen switch
            {
                "prefix" => $"{p} of {maxP}", "suffix" => $"{s} of {maxS}", AugmentGen => AugmentsOn(item).Count,
                CultivatedGen => item.Mods.Count(m => m.Cultivated) is var c and > 0 ? $"{c}" : "", _ => "",
            };
        },
        DrawPane = p => DrawCheckPane(entry, p),
        Add = w => AddToCheck(entry, w),
        Busy = () => entry.Busy ? "The item is being priced: add it once its search is done." : null,
        AddsAgain = gen => gen == AugmentGen && RuneRoom(entry.Item) > 0,
    };

    /// <summary>The price check item's open rune sockets (AugmentsOn: the sockets it has or Artificer's Orbs can give it, less the runes in them).</summary>
    static int RuneRoom(TradeItem item) => AugmentsOn(item) is var a ? a.Sockets - a.Filled : 0;

    /// <summary>Why the switch cannot show a side for the price check's item, or null (as the item's page offers its buttons: an item with affix slots
    /// has all five; one without - a unique - only its pseudo modifiers; an augment or a corruption needs the game's groups).</summary>
    string? CheckSideWhy(CheckEntry entry, string gen)
    {
        if (gen == "pseudo") return null;
        var item = entry.Item;
        if (gen == CultivatedGen)
            return item.Rarity == "Unique" ? SlotlessWhy(gen, [item.BaseType], null, item.BaseType) : "Only a unique can have cultivated modifiers (a Vaal Cultivation Orb's).";
        var (maxP, maxS) = SlotsOf(item.Rarity);
        var (p, s, _) = FilledSlots(item);
        // T58 (Dillon 12-07 16:0x UTC: "very much so uniques can be corrupted and augmented"): a unique's page offers "+ Add corruption" and "+ Add augments"
        // (MainWindow.PriceCheckEdit.cs), so its augments and corruptions open here; its prefixes and suffixes still do not.
        if (maxP + maxS == 0 && p + s == 0 && !(item.Rarity == "Unique" && IsSlotless(gen)))
            return $"A {item.Rarity.ToLowerInvariant()} item has no affix slots, so its page offers no {PickPlural(gen)} to add.";
        return IsSlotless(gen) ? SlotlessWhy(gen, [item.BaseType], null, item.BaseType) : null;
    }

    /// <summary>
    /// A pick put on the price check's item: a tier's lines at its lowest roll (Dillon 12-06 09:46: "a quick add button"), a hybrid's lines together, or
    /// a pseudo modifier at the slider's number. The bottom bar that took typed numbers is gone (TM1: "We wouldn't need this whole like enter your value
    /// sort of thing"): a line is raised afterwards with its slider on the left.
    /// </summary>
    PickDone AddToCheck(CheckEntry entry, PickWhat w)
    {
        if (w.Pseudo is { } p)
        {
            var number = (w.Least ?? 0).ToString("0.##", CultureInfo.InvariantCulture);
            var hash = p.Text.IndexOf('#');
            var text = hash < 0 ? p.Text : p.Text[..hash] + number + p.Text[(hash + 1)..];
            var total = new ItemMod { Kind = "pseudo", Text = text, StatId = p.Id, ByYou = true };
            if (w.Replacing is { } least && entry.Item.Mods.Contains(least))
            {
                ReplaceLines(entry, [(least, total)], "a pseudo modifier, at least this");
                return new(true, $"Replaced on the item: {text} (was {least.Text})", entry.Item.Mods.IndexOf(total));
            }
            AddPickedLines(entry, [total], "added by you: a pseudo modifier, at least this");
            return new(true, $"Added to the item: {text}", entry.Item.Mods.IndexOf(total));
        }
        if (w.Family is not { } family || w.Tier is not { } tier) return new(false, "");
        var slotless = IsSlotless(family.Generation);
        if (w.Replacing is { } again && entry.Item.Mods.Contains(again) && family.Generation == AugmentGen && RuneRoom(entry.Item) > 0)
            return AddAnotherRune(entry, family, tier, again);
        if (w.Replacing is { } on && entry.Item.Mods.Contains(on)) return ReplaceOnCheck(entry, family, tier, on);
        if (!slotless)
        {
            // CLAUDE-CHOICE(picker-full-side): a prefix or a suffix is not added to a side whose slots are all filled - the page offers no "+ add" on a
            // full side either; he takes one off with its ✕ first | IMPLIES: an item already over its slots (over-slots) gets no more on that side.
            var (filledP, filledS, _) = FilledSlots(entry.Item);
            var (maxP, maxS) = SlotsOf(entry.Item.Rarity);
            var (filled, max) = family.Generation == "prefix" ? (filledP, maxP) : (filledS, maxS);
            if (filled >= max)
                // Only a line he added has the ✕ (pane-x-added-only): with none of those on this side, the words name what he can do instead.
                return new(false, $"Every {family.Generation} slot of this {entry.Item.Rarity.ToLowerInvariant()} item is filled ({filled} of {max}): "
                    + (AddedOnSide(entry.Item, family.Generation) ? "take one off with its ✕ on the left first, or pick one it has to replace it."
                        : "they are the item's own, so pick one it has (✓ on the item) to replace it."));
        }
        var mods = PickedMods(family, tier);
        AddPickedLines(entry, mods, tier.Number > 0 ? $"added by you: T{tier.Number}" : family.Kind == ModKinds.Cultivated ? "added by you: cultivated" : "added by you");
        return new(true, $"Added to the item: {string.Join(" / ", mods.Select(m => m.Text))} - click it on the left to move it on a slider", entry.Item.Mods.IndexOf(mods[0]));
    }

    /// <summary>A modifier's tier as the lines it puts on the price check's item: each at its lowest roll, "added by you".</summary>
    static List<ItemMod> PickedMods(ModFamily family, FamilyTier tier)
    {
        // An augment's line is a rune line on the item, a corruption's an enchant line, each in no slot (no P or S on its tier).
        var sideLetter = IsSlotless(family.Generation) ? "" : family.Generation == "prefix" ? "P" : "S";
        var kind = family.Kind switch { ModKinds.Desecrated => "desecrated", ModKinds.Augment => "rune", ModKinds.Corrupted => "enchant", _ => "explicit" };
        return family.Lines.Select((l, i) => new ItemMod
        {
            // reduced-as-site-increased: a "reduced" line goes on as the site counts it ("-15% increased Attribute Requirements"), as a copied one does.
            Kind = kind, Text = l.Negated ? PoE2PriceTool.GameFiles.GameModTexts.AsSite(ModTiers.AtRoll(tier.Lines[i], true)) : ModTiers.AtRoll(tier.Lines[i], true), StatId = l.StatId,
            Tiers = [LineTier(tier, i, sideLetter, l.Negated)], ByYou = true, Cultivated = family.Kind == ModKinds.Cultivated,
        }).ToList();
    }

    /// <summary>
    /// A modifier picked while the price check's item has it already (on: the line of it that the picker marked): its line, or a hybrid's lines together,
    /// become the tier picked, in their place - Dillon 12-12 11:01 UTC: "this should kind of be anywhere you're selecting a modifier, you're replacing it".
    /// CLAUDE-CHOICE(own-line-replaced): the item's own line is replaced as one he added is - it keeps its kind (a fractured line stays fractured) and
    /// reads "changed by you (was ...)" on the page | IMPLIES: a copied item's line can be set from the list as well as on its slider; its old value is
    /// in the words and on the page.
    /// CLAUDE-CHOICE(merged-line-part-replaced): a line that adds up several modifiers ("Merge identical lines") has only the part of the modifier picked
    /// moved to the new tier: its number changes by the new tier's lowest roll less that part's own number (else that part's lowest roll, when the copy does
    /// not say); a merged line with two numbers ("Adds # to #") or a part with no known range is not changed, and the note says to move it on its slider.
    /// </summary>
    PickDone ReplaceOnCheck(CheckEntry entry, ModFamily family, FamilyTier tier, ItemMod on)
    {
        var names = family.Tiers.Select(t => t.Name).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slotless = IsSlotless(family.Generation);
        var items = entry.Item.Mods;
        // round 100: never a line the page knows is of the other side (a prefix and a suffix of one stat, as Item Rarity on an amulet, are two lines)
        var side = family.Generation == "prefix" ? "P" : family.Generation == "suffix" ? "S" : "";
        bool Mine(ItemMod m, ModLine l) => slotless ? l.StatId.Length > 0 && m.StatId == l.StatId
            : m.StatId != null && m.StatKey == l.StatKey && IsAffixLine(m) && m.ByYou == on.ByYou && (side.Length == 0 || SideOf(m) is not { Length: > 0 } s || s == side)
              && (ReferenceEquals(m, on) || m.Tiers.Any(t => names.Contains(t.Name)) || m.Tiers.All(t => t.Name.Length == 0) || !on.Tiers.Any(t => names.Contains(t.Name)));
        var picked = PickedMods(family, tier);
        var swaps = new List<(ItemMod Old, ItemMod New)>();
        for (var i = 0; i < family.Lines.Count; i++)
        {
            var line = family.Lines[i];
            // The marked line itself first, then the one of the modifier's name, then any of its stat.
            var old = items.Where(m => Mine(m, line) && swaps.All(s => !ReferenceEquals(s.Old, m)))
                .OrderBy(m => ReferenceEquals(m, on) ? 0 : m.Tiers.Any(t => names.Contains(t.Name)) ? 1 : 2).FirstOrDefault();
            if (old is null) continue;
            if (old.Tiers.Count > 1)
            {
                if (MergedPartSwap(entry, old, names, picked[i].Tiers[0]) is not { } merged)
                    return new(false, $"\"{old.Text}\" adds up several modifiers, and which part of it is this one is not known: click it on the left to move it on its slider.");
                swaps.Add((old, merged));
            }
            else swaps.Add((old, new ItemMod { Kind = old.Kind, Text = picked[i].Text, StatId = old.StatId ?? picked[i].StatId, Tiers = picked[i].Tiers, ByYou = old.ByYou, Cultivated = old.Cultivated || picked[i].Cultivated }));
        }
        if (swaps.Count < family.Lines.Count)
            return new(false, $"Only part of this modifier is on the item (\"{on.Text}\"): {(on.ByYou ? "take that line off with its ✕ on the left, then add it again" : "click it on the left to move it on its slider")}.");
        var was = string.Join(" / ", swaps.Select(s => s.Old.Text));
        ReplaceLines(entry, swaps, $"T{tier.Number} picked from the list");
        return new(true, $"Replaced on the item: {string.Join(" / ", swaps.Select(s => s.New.Text))} (was {was}) - click it on the left to move it on a slider",
            entry.Item.Mods.IndexOf(swaps[0].New));
    }

    /// <summary>
    /// A rune put in again while the price check's item has a socket open (round 115b): its line on the item adds up both, as the game's copy shows two
    /// equal runes as one line ("36% increased ..." for two 18%), its tiers one a rune, so the search asks the total and AugmentsOn counts both sockets.
    /// Dillon 12-25 his time: "i cantbadd two iron runes cause it says replace" / "on price check".
    /// This CHANGES, for augments with a socket open only, his 12-12 11:01 UTC rule "anywhere you're selecting a modifier, you're replacing it": a rune
    /// picked while it is on already and every socket is filled still replaces it (ReplaceOnCheck).
    /// CLAUDE-CHOICE(rune-again-adds-up): a second rune of a kind already on the item adds to its line, never a second line of the same stat (the search
    /// reads one line a stat, NotableMatcher.HandAdded) | IMPLIES: two Greater Iron Runes read as one line at twice the number, "T? + T?" style tiers on
    /// the page; a Lesser and a Greater of the same stat add up the same way; to take one out he moves the line on its slider or takes it off (✕).
    /// </summary>
    PickDone AddAnotherRune(CheckEntry entry, ModFamily family, FamilyTier tier, ItemMod on)
    {
        var picked = PickedMods(family, tier);
        var swaps = new List<(ItemMod Old, ItemMod New)>();
        for (var i = 0; i < family.Lines.Count; i++)
        {
            var line = family.Lines[i];
            var old = entry.Item.Mods.Where(m => m.Kind == "rune" && line.StatId.Length > 0 && m.StatId == line.StatId && swaps.All(s => !ReferenceEquals(s.Old, m)))
                .OrderBy(m => ReferenceEquals(m, on) ? 0 : 1).FirstOrDefault();
            var had = old?.Values ?? [];
            var add = picked[i].Values;
            if (old is null || had.Count == 0 || had.Count != add.Count)
                return new(false, $"\"{on.Text}\" and this rune's line do not add up as numbers: take it off (✕) on the left, or move it on its slider.");
            var text = old.Text;
            for (var k = had.Count - 1; k >= 0; k--) text = WithNumber(text, k, had[k] + add[k]);
            // Its tiers, one a rune: a line with none (a copy that names no rune) keeps one unnamed for what it held, so AugmentsOn counts both.
            var tiers = (old.Tiers.Count > 0 ? old.Tiers : [new ModTier("", "", 0, false, null, null, null)]).Append(picked[i].Tiers[0]).ToList();
            swaps.Add((old, new ItemMod { Kind = old.Kind, Text = text, StatId = old.StatId, Tiers = tiers, ByYou = old.ByYou, Cultivated = old.Cultivated }));
        }
        var was = string.Join(" / ", swaps.Select(s => s.Old.Text));
        var name = tier.Name.Length > 0 ? tier.Name : "this rune";
        ReplaceLines(entry, swaps, $"another {name} in an open socket");
        return new(true, $"Added to the item: another {name} - {string.Join(" / ", swaps.Select(s => s.New.Text))} (was {was}); {RuneRoom(entry.Item) switch { 0 => "every socket is filled now", 1 => "1 socket still open", var n => $"{n} sockets still open" }}",
            entry.Item.Mods.IndexOf(swaps[0].New));
    }

    /// <summary>A merged line with one part moved to another tier (merged-line-part-replaced), or null when that part, its range or its number is not known.</summary>
    static ItemMod? MergedPartSwap(CheckEntry entry, ItemMod old, HashSet<string> names, ModTier tier)
    {
        var k = old.Tiers.FindIndex(t => names.Contains(t.Name));
        if (k < 0 || tier.Min is not { } low || old.Values is not [var value]) return null;
        var parts = entry.ChangedFrom.ContainsKey(old) ? null : entry.MergedAt(entry.Item.Mods.IndexOf(old));
        var had = parts is not null && parts.Count == old.Tiers.Count ? NumberOf(parts[k].Text) : null;
        if ((had ?? old.Tiers[k].Min) is not { } part) return null;
        var tiers = old.Tiers.ToList();
        tiers[k] = tier;
        return new ItemMod { Kind = old.Kind, Text = WithNumber(old.Text, 0, value - part + low), StatId = old.StatId, Tiers = tiers, ByYou = old.ByYou, Cultivated = old.Cultivated };
    }

    /// <summary>The price check's left pane (10e): the item's picture, name, rarity and level; its prefixes, suffixes, augments, corruption and pseudo
    /// modifiers, each line in its bubble - a click opens its sliders under it (TM1) - and the open places.</summary>
    void DrawCheckPane(CheckEntry entry, PickPane p)
    {
        var pane = p.Panel;
        pane.Children.Clear();
        var item = entry.Item;
        var rarityInk = RarityInk(item.Rarity);
        var copied = entry.CopiedMods;
        List<int> prefixes = [], suffixes = [], runes = [], enchants = [], pseudos = [], cultivated = [];
        for (var i = 0; i < item.Mods.Count; i++)
        {
            var mod = item.Mods[i];
            if (mod.Kind == "pseudo") pseudos.Add(i);
            else if (mod.Cultivated) cultivated.Add(i);
            else if (IsAffixLine(mod))
            {
                var lineSide = LineSide(mod, i < copied.Count ? copied[i] : null);
                if (lineSide == "P") prefixes.Add(i);
                else if (lineSide == "S") suffixes.Add(i);
            }
            else if (mod.Kind == "rune") runes.Add(i);
            else if (mod.Kind == "enchant") enchants.Add(i);
        }
        // CLAUDE-CHOICE(item-pane-lines): the pane shows the lines a side of the picker adds to - prefixes, suffixes, augments (rune lines), corruption
        // (enchant lines) and pseudo modifiers; implicits and an affix line that says neither side stay on the item's page only | IMPLIES: a plain
        // Ctrl+C item's affix lines (no side known) are not in the pane, and its line count leaves them out.
        var count = prefixes.Count + suffixes.Count + runes.Count + enchants.Count + pseudos.Count + cultivated.Count;
        // CLAUDE-CHOICE(searched-together-made): "searched together" only on a made item, whose every added line is ticked for "Search again"; a copied
        // item's lines are some ticked and some not, so it reads "n lines" | IMPLIES: the words never claim a search the page would not make.
        PaneTop(pane, item.BaseArt is { Length: > 0 } own ? own : EquipmentBases.ArtFor(item.BaseType), rarityInk, "THE ITEM SO FAR", entry.Title, rarityInk,
            $"{item.Rarity} · {entry.LevelText}", $"{count} line{(count == 1 ? "" : "s")}{(entry.Made ? " · searched together" : "")}");

        var (maxP, maxS) = SlotsOf(item.Rarity);
        var (pf, sf, _) = FilledSlots(item);
        var augments = AugmentsOn(item);
        // An open place: "2 open - picking now"; a full side being picked from says so (an add there is refused, picker-full-side).
        string? Open(string gen, int left, string what, bool slots = false, string upTo = "")
        {
            var current = gen == p.Generation;
            return left > 0 ? $"{upTo}{left} {what}{(current ? " - picking now" : "")}" : !current ? null
                : !slots ? "picking now" : AddedOnSide(item, gen) ? "full - take one off (✕), or pick one it has to replace it" : "full - pick one it has to replace it";
        }
        void Lines(List<int> at)
        {
            foreach (var i in at)
            {
                var mod = item.Mods[i];
                var tier = mod.Kind == "pseudo" ? "pseudo" : mod.Cultivated ? "cultivated"
                    : IsAffixLine(mod) ? mod.Tiers.Count > 1 ? string.Join(" + ", mod.Tiers.Select(t => t.Number > 0 ? $"T{t.Number}" : "tier ?"))
                        : mod.Tiers.Count > 0 && mod.Tiers[0].Number > 0 ? $"T{mod.Tiers[0].Number}" : "tier ?"
                    : mod.Tiers.Count == 1 && mod.Tiers[0].Number > 0 ? $"T{mod.Tiers[0].Number}" : "";
                // The ✕ takes the line off the item, as the item's page's ✕ does (TakeOffLine): a line he added, and since 12-21 the item's own affix
                // lines too (own-line-x, Dillon 12-21 08:35 UTC: "remove one that's on there and add a different one instead"). The earlier
                // CLAUDE-CHOICE(pane-x-added-only) gave only his own lines one; it is replaced by own-line-x.
                Action? remove = CanTakeOff(item, mod) && !entry.Busy ? () =>
                {
                    TakeOffLine(entry, mod);
                    p.OpenKey = null;
                    p.Changed();
                    p.Say($"Taken off the item: {mod.Text}", false);
                } : null;
                var index = i;
                PaneLine(p, index, mod.Text, tier, remove, mod.ByYou ? "Remove this line you added." : "Take this line off the item, to put a different one in its place.", mod.Values.Count > 0,
                    "Click to move its numbers on a slider: \"Search again\" then asks at least them.", () => CheckAdjuster(entry, index, p));
            }
        }
        PaneSection(p, "PREFIXES", "prefix", $"{pf} of {maxP}", () => Lines(prefixes), Open("prefix", maxP - pf, "open", true), null, CheckSideWhy(entry, "prefix") is null);
        PaneSection(p, "SUFFIXES", "suffix", $"{sf} of {maxS}", () => Lines(suffixes), Open("suffix", maxS - sf, "open", true), null, CheckSideWhy(entry, "suffix") is null);
        var openSockets = augments.Sockets - augments.Filled;
        PaneSection(p, "AUGMENTS", AugmentGen, augments.Sockets > 0 ? augments.Count : "", () => Lines(runes),
            Open(AugmentGen, openSockets, openSockets == 1 ? "socket open" : "sockets open", upTo: augments.Known ? "" : "up to "), null, CheckSideWhy(entry, AugmentGen) is null);
        PaneSection(p, "CORRUPTION", CorruptedGen, "", () => Lines(enchants), Open(CorruptedGen, 0, ""), item.Corrupted ? "corrupted" : "not corrupted",
            CheckSideWhy(entry, CorruptedGen) is null);
        // A unique's cultivated lines (Dillon 12-21 08:35 UTC: "we have to be able to support it in this menu"), on a unique only.
        if (item.Rarity == "Unique" || cultivated.Count > 0)
            PaneSection(p, "CULTIVATED", CultivatedGen, cultivated.Count > 0 ? $"{cultivated.Count}" : "", () => Lines(cultivated), Open(CultivatedGen, 0, ""), null, CheckSideWhy(entry, CultivatedGen) is null);
        PaneSection(p, "PSEUDO", "pseudo", "", () => Lines(pseudos), Open("pseudo", 0, ""), null, true);
    }

    /// <summary>True when that side ("prefix" / "suffix") holds a line with a ✕ (own-line-x).</summary>
    static bool AddedOnSide(TradeItem item, string side) =>
        item.Mods.Any(m => CanTakeOff(item, m) && m.Tiers.Any(t => t.IsPrefix == (side == "prefix")));

    /// <summary>
    /// A price check line's value editors (TM1, and USL3): one per number of the line - a hybrid's lines all together, one per number of each - each the
    /// box and the tier ladder (ValueEditor). Moving one changes the line's value as ✎ on the item's page does (ApplyLineEdit: "Search again" then asks
    /// at least it, a value in another tier's range moves the line into that tier, and the page's foot says "Changed since this price", review P-F3).
    /// CLAUDE-CHOICE(slider-commits-on-release): the line on the item changes when the handle is let go (or moved by a key, or the box's Enter), not at
    /// every step of a drag - the number follows the drag | IMPLIES: the item's page is drawn again once a move, not fifty times.
    /// </summary>
    FrameworkElement CheckAdjuster(CheckEntry entry, int at, PickPane p)
    {
        var item = entry.Item;
        var body = new StackPanel();
        if (at < 0 || at >= item.Mods.Count) return AdjusterCard(body);
        var mod = item.Mods[at];
        var group = new List<int> { at };
        var hybrid = IsAffixLine(mod) && IsHybridLine(item, mod);
        if (hybrid)
            group = Enumerable.Range(0, item.Mods.Count)
                .Where(i => i == at || item.Mods[i].Tiers.Any(u => u.Name.Length > 0 && mod.Tiers.Any(t => t.Name == u.Name && t.Tier == u.Tier))).ToList();
        IReadOnlyList<string> bases = [item.BaseType];
        foreach (var j in group)
        {
            var line = item.Mods[j];
            var matches = EditNumber.Matches(line.Text);
            // A hybrid's lines each named over their editors; one line's words are its bubble's, just above (his "not that much space").
            if (group.Count > 1)
                body.Children.Add(new TextBlock { Text = line.Text, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = TextColour(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            if (LineLadders(line, bases, JudgedItemLevel(entry), !RetiersByValue(item, line)) is not { } ladders)
            {
                // CLAUDE-CHOICE(no-range-no-slider): a line whose tier's range is not known (a line no tier holds, a merged line of several mods, a copied
                // line the game's files and RePoE do not place) has no ladder; the note sends him to ✎ | IMPLIES: no ladder guesses a range.
                body.Children.Add(Text("Its tier's range is not known, so it has no ladder: ✎ on the item's page changes its value.", 11, Muted(), margin: new Thickness(0, 0, 0, 6)));
                continue;
            }
            for (var k = 0; k < ladders.Count; k++)
            {
                var lineAt = j;
                var ladder = ladders[k];
                var editor = new ValueEditor(ladder.Tiers, ladder.Decimals, ladder.Value) { IsEnabled = !entry.Busy };
                body.Children.Add(PickSlider($"check:{lineAt}:{k}", ladder.Words, editor, v =>
                {
                    var now = entry.Item.Mods;
                    if (entry.Busy || lineAt >= now.Count) return;
                    var current = now[lineAt];
                    var text = ladder.Write(current.Text, v);
                    if (text == current.Text) return;
                    ApplyLineEdit(entry, current, text);
                    p.Redraw();
                }));
            }
        }
        if (entry.Busy) body.Children.Add(Text("The item is being priced: its lines can be moved once its search is done.", 11, Muted()));
        return AdjusterCard(body);
    }

    /// <summary>The words that name one of a two-number line's numbers: the words just before it ("Adds", "to"), else "At least".
    /// CLAUDE-CHOICE(slider-number-words): the line's own words before the number name its editor (a two-number line's "Adds" and "to"); a one-number
    /// line's editor has no words (the line above says them) | IMPLIES: no invented names for a line's numbers.</summary>
    static string NumberWord(string text, MatchCollection matches, int k)
    {
        var from = k == 0 ? 0 : matches[k - 1].Index + matches[k - 1].Length;
        var before = text[from..matches[k].Index].Trim(' ', '+', '(', ')');
        return before.Any(char.IsLetter) ? before : "At least";
    }

    /// <summary>The line with its k-th number set to v (in the line's own way of writing numbers).</summary>
    static string WithNumber(string text, int k, double v)
    {
        var matches = EditNumber.Matches(text);
        if (k >= matches.Count) return text;
        var m = matches[k];
        return text[..m.Index] + v.ToString("0.##", CultureInfo.InvariantCulture) + text[(m.Index + m.Length)..];
    }

    /// <summary>One ladder of a line: its tiers, its decimals, the value it starts at, its words (a two-number line's "Adds" / "to", else null) and how
    /// a value is written into the line's text.</summary>
    sealed record LineLadder(List<LadderTier> Tiers, int Decimals, double Value, string? Words, Func<string, double, string> Write);

    /// <summary>
    /// A line's ladders (USL3): its modifier's tiers, worst on the left and best on the right (Dillon 12-06: "it goes T8 to T1"), each with the range it
    /// rolls, those above the item level (`itemLevel`, null = any) marked - dashed, but the handle reaches them; the tiers from the game's files (else RePoE's), the line's modifier found by
    /// its mod name, else by its tier number and stat. `ownTierOnly`: the line's own tier alone (a hybrid's line keeps its tier, ApplyLineEdit). A line
    /// with no tier text: its tier's Min/Max; a pseudo modifier PseudoTier. Null when no range is known or the numbers do not line up. Callers pass
    /// `ownTierOnly` = !RetiersByValue, so the tiers offered are the tiers a move can give the line (retier-like-ladder).
    /// A two-number line ("Adds 55 to 83 Cold Damage") has ONE ladder of its average - Dillon 12-06: "what it should show on the actual tile is like the
    /// average damage of it all ... it should go lower on the left, higher on the right" - each tier from its lowest rolls' average to its highest's (T2
    /// of his cold line: 69 to 87.5); the trade site filters such a line by the average of its numbers (ItemMod.Value, NumberOf), so the handle's number is
    /// what "Search again" asks.
    /// CLAUDE-CHOICE(average-split): a new average is written as both numbers at the same place in their own ranges of the tier that holds it (rounded
    /// to the line's decimals, so the line's average can differ from the handle by half a point); an average no tier holds scales both numbers alike |
    /// IMPLIES: "Adds 55 to 83" moved to 80 reads "Adds 64 to 96", never "Adds 55 to 105".
    /// CLAUDE-CHOICE(average-every-two-number-line): every line with two numbers gets the one ladder of their average, not only "Adds # to #" lines -
    /// the trade site filters any two-number line by its average (ItemMod.Value), so the handle is the number "Search again" asks; in PoE2's affixes the
    /// two-number lines are the "Adds # to #" ones | IMPLIES: a two-number line of another wording (if one appears) also moves on its average, never on
    /// its first number.
    /// CLAUDE-CHOICE(augment-ladder-no-level): an augment's tiers are never marked above the item level (augment-no-item-level) | IMPLIES: a rune's
    /// ladder reaches its best tier on any item.
    /// </summary>
    List<LineLadder>? LineLadders(ItemMod mod, IReadOnlyList<string> bases, int? itemLevel, bool ownTierOnly = false)
    {
        var matches = EditNumber.Matches(mod.Text);
        if (matches.Count == 0) return null;
        var values = matches.Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        var lineDec = matches.Max(m => Decimals(m.Value));
        string Rounded(double v, int dec) => Math.Round(v, dec).ToString("0.##", CultureInfo.InvariantCulture);
        // Both numbers scaled alike to a new average (an average no tier holds).
        string Scaled(string text, double average)
        {
            var now = EditNumber.Matches(text).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
            var was = now.Average();
            if (Math.Abs(was) < 1e-9) return text;
            for (var k = now.Length - 1; k >= 0; k--) text = WithNumber(text, k, double.Parse(Rounded(now[k] * average / was, lineDec), CultureInfo.InvariantCulture));
            return text;
        }
        if (mod.Kind == "pseudo")
            return values.Length == 1 ? [new LineLadder([PseudoTier(values[0])], lineDec, values[0], null, (text, v) => WithNumber(text, 0, v))] : null;
        if (TierFamilyFor(mod, bases) is var (family, li, own))
        {
            // Each tier's lowest and highest roll of every number, worst tier first.
            var rows = new List<(FamilyTier Tier, double[] Lo, double[] Hi)>();
            var dec = lineDec;
            foreach (var t in ownTierOnly ? new List<FamilyTier> { own } : family.Tiers.OrderByDescending(x => x.Number).ToList())
            {
                if (li >= t.Lines.Count) continue;
                var low = EditNumber.Matches(ModTiers.AtRoll(t.Lines[li], true));
                var high = EditNumber.Matches(ModTiers.AtRoll(t.Lines[li], false));
                if (low.Count != values.Length || high.Count != values.Length) continue;
                var lo = low.Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
                var hi = high.Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
                // reduced-as-site-increased: the item's line holds the site's number (below 0), so the ladder runs below 0 too (-15 to -35).
                if (family.Lines[li].Negated) (lo, hi) = (lo.Select(x => -x).ToArray(), hi.Select(x => -x).ToArray());
                for (var k = 0; k < lo.Length; k++) (lo[k], hi[k]) = (Math.Min(lo[k], hi[k]), Math.Max(lo[k], hi[k]));
                dec = Math.Max(dec, Math.Max(low.Max(m => Decimals(m.Value)), high.Max(m => Decimals(m.Value))));
                rows.Add((t, lo, hi));
            }
            if (rows.Count == 0) return null;
            bool Allowed(FamilyTier t) => mod.Kind == "rune" || itemLevel is not { } lvl || t.Level <= lvl;
            // What a dashed tier says when the mouse rests on it (ladder-above-level-reachable).
            string? Note(FamilyTier t) => Allowed(t) ? null : $"T{t.Number} needs item level {t.Level}; this item is {itemLevel}. You can still search for it.";
            if (values.Length == 2)
            {
                var ladder = rows.Select(r => new LadderTier($"T{r.Tier.Number}", r.Lo.Average(), r.Hi.Average(), Allowed(r.Tier), Note(r.Tier))).ToList();
                return [new LineLadder(ladder, Math.Max(dec, 1), values.Average(), null, (text, v) =>
                {
                    var i = ladder.FindIndex(x => v >= x.Lo - 0.01 && v <= x.Hi + 0.01);
                    if (i < 0) return Scaled(text, v);
                    var r = rows[i];
                    var span = ladder[i].Hi - ladder[i].Lo;
                    var frac = Math.Abs(span) < 1e-9 ? 0 : Math.Clamp((v - ladder[i].Lo) / span, 0, 1);
                    for (var k = 1; k >= 0; k--) text = WithNumber(text, k, double.Parse(Rounded(r.Lo[k] + frac * (r.Hi[k] - r.Lo[k]), dec), CultureInfo.InvariantCulture));
                    return text;
                })];
            }
            return Enumerable.Range(0, values.Length).Select(k => new LineLadder(
                rows.Select(r => new LadderTier($"T{r.Tier.Number}", r.Lo[k], r.Hi[k], Allowed(r.Tier), Note(r.Tier))).ToList(), dec, values[k],
                values.Length > 1 ? NumberWord(mod.Text, matches, k) : null, (text, v) => WithNumber(text, k, v))).ToList();
        }
        // T77 (Dillon 12-07 17:2x UTC: "can we get a slider rather than just numbers? Because I don't actually know what the range is ... there's a slider here
        // that can sort of shuffle it through the range it gives for the different things it can drop as. For the things that have sliders. Some things
        // don't have sliders. On uniques."): a unique's line names no tier (number 0) but its copy - or New item's made unique (UniqueMods) - gives its range.
        // CLAUDE-CHOICE(unique-range-slider): a line with a range and no tier number gets one segment across that range, labelled "range"; a line with no
        // range (a fixed one) gets none, its plain box as before | IMPLIES: a two-number unique line slides both numbers together by their average (as a
        // two-number line with a known tier does); a crafted "S0" line with a range gets the same slider.
        if (mod.Tiers is [{ Number: >= 0, Min: { } min, Max: { } max } t0] && min != max && values.Length <= 2)
        {
            // No tier text: the tier's own range (a two-number line's Min / Max are its averages, LineTier).
            var dec = Math.Max(lineDec, Math.Max(Decimals(min), Decimals(max)));
            return [new LineLadder([new LadderTier(t0.Number > 0 ? $"T{t0.Number}" : "range", Math.Min(min, max), Math.Max(min, max))], values.Length == 2 ? Math.Max(dec, 1) : dec, values.Average(), null,
                values.Length == 2 ? Scaled : (text, v) => WithNumber(text, 0, v))];
        }
        // Dillon 12-11 01:21 UTC, of "Adds 2 to 412 Lightning Damage" edited in two boxes: "this should be a bar i think".
        // CLAUDE-CHOICE(two-number-bar-no-range): a two-number line whose range is not known gets one bar of its average too, from 0 to twice the
        // average (whole tens), both numbers scaled alike as it moves | IMPLIES: "Adds 10 to 30" (average 20) slides 0 to 40; a typed number past the
        // bar's end is still taken by its box.
        if (values.Length == 2 && values.Average() is var average and > 0)
            return [new LineLadder([new LadderTier("", 0, Math.Ceiling(average * 2 / 10) * 10)], Math.Max(lineDec, 1), average, null, Scaled)];
        return null;
    }

    static int Decimals(string number) => number.IndexOf('.') is var dot and >= 0 ? number.Length - dot - 1 : 0;
    static int Decimals(double number) => Decimals(number.ToString("0.##", CultureInfo.InvariantCulture));

    /// <summary>
    /// A pseudo modifier's ladder: one segment.
    /// CLAUDE-CHOICE(pseudo-slider-range): 0 (or `lowest`: a crafting line's 1, craft-pseudo-least-one) to 300, or to twice its number (in tens) when that is higher - the trade site's totals carry no range of
    /// their own and the picker does not know which lines a total adds up; 300 holds three resistances' total or a rare's life total | IMPLIES: a
    /// small total (attack speed) moves in whole numbers on a long bar; the arrow keys and the box step it by one.
    /// </summary>
    static LadderTier PseudoTier(double? value, double lowest = 0) => new("", lowest, Math.Max(300, Math.Ceiling((value ?? 0) * 2 / 10) * 10));

    /// <summary>The modifier family a price check line was rolled from, the line's place in it and its tier: by the line's mod name (a name is one tier),
    /// else - a line that names no mod - a one-line family's tier of its number on its side, by its stat. Null when not found.</summary>
    (ModFamily Family, int Line, FamilyTier Tier)? TierFamilyFor(ItemMod mod, IReadOnlyList<string> bases)
    {
        if (mod.Tiers.Count != 1 || mod.StatId is null) return null; // a merged line of several mods: no one range (MergedLineEdit)
        if (!IsAffixLine(mod) && mod.Kind is not ("rune" or "enchant")) return null; // an implicit or any other line rolls from no affix family
        var t0 = mod.Tiers[0];
        string[] gens = mod.Kind == "rune" ? [AugmentGen] : mod.Kind == "enchant" ? [CorruptedGen]
            : SideOf(mod) switch { "P" => ["prefix"], "S" => ["suffix"], _ => ["prefix", "suffix"] };
        var families = PickFamilies(bases, null).Where(f => gens.Contains(f.Generation)).ToList();
        foreach (var f in families)
        {
            var li = IndexOfStat(f, mod.StatKey);
            if (li < 0 || t0.Name.Length == 0) continue;
            if (f.Tiers.FirstOrDefault(t => t.Name.Equals(t0.Name, StringComparison.OrdinalIgnoreCase)) is { } named && li < named.Lines.Count) return (f, li, named);
        }
        if (t0.Number <= 0) return null;
        foreach (var f in families.Where(f => f.Lines.Count == 1).OrderBy(f => f.Kind == ModKinds.Regular ? 0 : 1))
            if (IndexOfStat(f, mod.StatKey) == 0 && f.Tiers.FirstOrDefault(t => t.Number == t0.Number) is { Lines.Count: > 0 } byNumber) return (f, 0, byNumber);
        return null;
    }

    static int IndexOfStat(ModFamily f, string statKey)
    {
        for (var i = 0; i < f.Lines.Count; i++)
            if (f.Lines[i].StatId.Length > 0 && f.Lines[i].StatKey == statKey) return i;
        return -1;
    }

    /// <summary>Every modifier family the bases roll: the game's groups once read (GameFamilies), else RePoE's catalogue (as GatherSide offers them).</summary>
    IReadOnlyList<ModFamily> PickFamilies(IReadOnlyList<string> bases, string? itemClass)
    {
        if (GameFamilies(bases, itemClass) is { } game) return game;
        if (_e.ModTiers is not { } table || _e.Names is null) return [];
        var perBase = bases.Select(b => _e.Names.Tags(b) is { } tags ? table.FamiliesFor(tags, b) : null).OfType<IReadOnlyList<ModFamily>>().ToList();
        return perBase.Count == 0 ? [] : ModTiers.Union(perBase);
    }

    // ---------------------------------------------------------------- the crafting page (TM6, TM9)

    /// <summary>
    /// The crafting page's "+ add a prefix / suffix / pseudo modifier / augment / corruption" (and the "New monitor" window's, which shares BuilderForm):
    /// the stay-open picker on the base being edited - each + Add puts the line on it at once and the builder behind redraws; the switch shows the
    /// other sides (his "shuffle between them").
    /// </summary>
    void OpenFormPicker(BuilderForm f, string generation)
    {
        var s = f.S;
        var what = s.BaseType.Length > 0 ? s.BaseType : $"any {ClassWords(s)}";
        ShowAffixPicker(AffixPickMode.Tier, what, BuilderBaseNames(s.ItemClass, s.BaseType, s.Attributes), generation, 0, _ => false, _ => false, f.Owner, out var why,
            FormTarget(f), s.BaseType.Length > 0 ? null : s.ItemClass);
        if (why != null) f.Hint.Text = why;
    }

    /// <summary>The outcome editor's "+ Add a prefix / suffix / augment / corruption" (TM9): the stay-open picker over the outcome editor (its Owner), each
    /// + Add put on the outcome at once and the editor drawn again (`redraw`); the editor keeps its own state, and stays open.</summary>
    void OpenOutcomePicker(CraftingBase b, CraftOutcome work, string generation, TextBlock hint, Window owner, Action redraw)
    {
        var what = work.BaseType.Length > 0 ? work.BaseType : $"any {ClassWords(BaseTracker.OutcomeSearch(b, work))}";
        ShowAffixPicker(AffixPickMode.Tier, what, OutcomeBaseNames(b, work), generation, 0, _ => false, _ => false, owner, out var why,
            OutcomeTarget(b, work, redraw), work.BaseType.Length > 0 ? null : work.ItemClass);
        if (why != null) hint.Text = why;
    }

    /// <summary>
    /// Which modifiers of a side a crafting item has already, for the stay-open picker's "✓" and the line a pick of one replaces. modifiers: the item's
    /// modifiers, each with its lines (one; a hybrid's two or more).
    /// CLAUDE-CHOICE(craft-picker-marks): in the stay-open crafting picker a modifier the item has is shown marked "✓ on the base" (or outcome), as the
    /// price check's picker shows it - where the one-pick picker left it out | IMPLIES: the list does not shrink as he adds.
    /// CLAUDE-CHOICE(mark-the-one-picked): several modifiers can have the same words (the normal lightning resistance, an essence's); only the one the line
    /// was picked from has the "✓" (Dillon 12-16: "I selected the essence modifier, not the normal modifier"). The others' button says "Replace", as a
    /// pick of one takes the line's place | IMPLIES: a line saved without its currency is taken for the normal modifier after a restart (SpecFamily).
    /// </summary>
    PickerOnItem SpecMarks(Func<IEnumerable<List<AffixSpec>>> modifiers, string generation, Func<(IReadOnlyList<string> Bases, string? Class)> of)
    {
        // Each line's own modifier, read once for these marks.
        var own = new Dictionary<AffixSpec, ModFamily?>(ReferenceEqualityComparer.Instance);
        ModFamily? OwnOf(List<AffixSpec> m)
        {
            if (own.TryGetValue(m[0], out var found)) return found;
            if (!_specFamilies.TryGetValue(m[0], out found))
            {
                var (bases, cls) = of();
                found = SpecFamily(m[0], m.Skip(1).ToList(), generation, bases, cls);
            }
            return own[m[0]] = found;
        }
        static bool Same(ModFamily a, ModFamily b) => a.Kind == b.Kind && a.Group == b.Group && a.Generation == b.Generation && a.Tiers.Count == b.Tiers.Count
            && a.Tiers.Select(t => (t.Name, t.Text)).SequenceEqual(b.Tiers.Select(t => (t.Name, t.Text)));
        ItemMod? As(List<AffixSpec>? a) => a is null ? null : new ItemMod { Kind = "explicit", Text = string.Join(" / ", a.Select(x => CraftShown(x.Text))), ByYou = true };
        return new PickerOnItem(
            f => As(modifiers().FirstOrDefault(m => SameModifier(m, f.Lines.Select(l => l.TradeText).ToList(), generation))),
            p => As(modifiers().FirstOrDefault(m => SameModifier(m, [p.Text], "pseudo"))))
        {
            FromIt = f => modifiers().FirstOrDefault(m => SameModifier(m, f.Lines.Select(l => l.TradeText).ToList(), generation)) is not { } on
                || OwnOf(on) is not { } made || Same(made, f),
        };
    }

    /// <summary>True when a crafting item's modifier (its lines) is the one a pick gives: as many lines, each the same stat in the same order, and of the
    /// same kind - a pseudo modifier only with a pseudo modifier, an augment or a corruption only with its own, a prefix never with a suffix.
    /// CLAUDE-CHOICE(hybrid-is-its-own-modifier): a hybrid is the same modifier only as that hybrid, and a one-line modifier only as that one line |
    /// IMPLIES: "# to maximum Life" picked while a hybrid with life is on is added beside it, as the game allows both; the same hybrid picked again
    /// replaces the hybrid.</summary>
    static bool SameModifier(List<AffixSpec> lines, List<string> texts, string generation)
    {
        static string KindOf(AffixSpec a) => a.Pseudo != null ? "pseudo" : a.Generation;
        if (lines.Count != texts.Count || lines.Count == 0) return false;
        var kind = KindOf(lines[0]);
        // A line that says no side (an older file's) is a prefix or a suffix.
        if (kind.Length == 0 ? generation == "pseudo" || IsSlotless(generation) : kind != generation) return false;
        return lines.Select(a => PickKey(a.Text)).SequenceEqual(texts.Select(PickKey));
    }

    /// <summary>A pick's lines put where the old modifier's were in a flat list of lines (a loaded base's, an outcome's): at its first line's place; false when
    /// the list does not hold it.</summary>
    static bool SwapIn(List<AffixSpec> list, List<AffixSpec> old, List<AffixSpec> specs)
    {
        var at = list.FindIndex(a => ReferenceEquals(a, old[0]));
        if (at < 0) return false;
        list.RemoveAll(a => old.Any(o => ReferenceEquals(o, a)));
        list.InsertRange(Math.Min(at, list.Count), specs);
        return true;
    }

    /// <summary>The words a replacing says: "Replaced on the base: # to maximum Life (T1 or better, was T2 or better)".</summary>
    static string ReplacedWords(string noun, List<AffixSpec> old, List<AffixSpec> specs) =>
        $"Replaced on {noun}: {string.Join(" / ", specs.Select(a => CraftShown(a.Text)))} ({TierWords(specs[0])}, was {TierWords(old[0])}) - click it on the left to move its "
        + $"{(specs[0].Generation == "pseudo" ? "number" : "tier")} on a slider";

    /// <summary>Why the switch cannot show a side for a crafting item, or null: an augment or a corruption needs the game's groups for its base.</summary>
    string? CraftSideWhy(string generation, string itemClass, string baseType) =>
        !IsSlotless(generation) ? null
        : itemClass.Length == 0 ? "The crafting base names no item class."
        : SlotlessWhy(generation, BuilderBaseNames(itemClass, baseType), baseType.Length > 0 ? null : itemClass, baseType.Length > 0 ? baseType : CraftClassName(itemClass));

    /// <summary>
    /// A pick as the crafting page's search lines (what the one-pick picker returned): a modifier's lines "T{n} or better" (a hybrid's at the same tier),
    /// or a pseudo modifier "at least" its number.
    /// CLAUDE-CHOICE(hybrid-tier-floor): a hybrid's or a desecrated modifier's line also carries its own least roll (Min: the tier at its lowest roll, in
    /// the trade site's number for the line), which BaseTracker searches by - the tier table the app learns from listings is kept by stat and holds the
    /// one-line modifier's tiers. The same for a family of the game's other groups (Thrud's Might, Essence ...): its tiers are its group's own |
    /// IMPLIES: such a line is searched "at least" its own tier's lowest roll as well as by its tier, so a listing whose line rolled lower than that (a
    /// worse tier of the one-line modifier with the same stat) is not counted; a regular one-line modifier's line has no Min and is searched by its tier
    /// alone.
    /// CLAUDE-CHOICE(total-spec-marked): a total's AffixSpec also names its pseudo id (Pseudo) and Generation "pseudo", so BaseTracker searches it as the
    /// total even where its text is also an explicit stat | IMPLIES: Generation holds a third value; the outcome editor shows it as "Pseudo".
    /// </summary>
    static List<AffixSpec> PickSpecs(PickWhat w)
    {
        if (w.Pseudo is { } p) return [new AffixSpec { Text = p.Text, Min = w.Least, Pseudo = p.Id, Generation = "pseudo" }];
        if (w.Family is not { } family) return [];
        var n = w.Tier?.Number ?? 0;
        var slotless = IsSlotless(family.Generation);
        var ownTier = n > 0 && OwnTierRule(family, w.OwnGroup) ? w.Tier : null;
        return family.Lines.Select((l, i) => new AffixSpec
        {
            Text = l.TradeText, UpToTier = n > 0 ? n : null, Generation = family.Generation, StatId = slotless ? l.StatId : null,
            Min = ownTier is { } tierOwn && i < tierOwn.Lines.Count ? new ItemMod { Text = ModTiers.AtRoll(tierOwn.Lines[i], true) }.Value : null,
        }).ToList();
    }

    /// <summary>
    /// The essence (or Alloy) a pick of an essence's modifier is made by: the tier's own - the game names each tier of those modifiers by its essence - or
    /// null for any other modifier. Dillon 12-16 07:19 UTC: "I selected the essence modifier, not the normal modifier, but you didn't automatically fill
    /// in the currency in this either. Even though you know which one I selected for it. The only way to get this one is that."
    /// CLAUDE-CHOICE(essence-any-tier): "any tier" names an essence only when the modifier has one; with several he picks | IMPLIES: an "any tier" essence
    /// line keeps "+ currency".
    /// </summary>
    static string? EssenceOf(ModFamily family, FamilyTier? tier) =>
        family.Kind == ModKinds.Essence && (tier ?? (family.Tiers.Count == 1 ? family.Tiers[0] : null)) is { } t && CraftCurrencies.IsEssence(t.Name) ? t.Name : null;

    /// <summary>The modifier a pick's lines came from kept with them, so their slider is drawn from it and not from another with the same words (an
    /// essence's beside the normal one).</summary>
    void RememberFamily(List<AffixSpec> specs, ModFamily? family)
    {
        if (family is not { Tiers.Count: > 0 }) return;
        foreach (var spec in specs) _specFamilies.AddOrUpdate(spec, family);
    }

    /// <summary>True when a family's lines carry their own least roll beside their tier (CLAUDE-CHOICE(hybrid-tier-floor)).</summary>
    static bool OwnTierRule(ModFamily family, bool ownGroup) => family.IsHybrid || family.Kind != ModKinds.Regular || ownGroup;

    /// <summary>The words an add says: "Added to the base: # to maximum Life (T2 or better)".</summary>
    static string AddedWords(string noun, List<AffixSpec> specs) =>
        $"Added to {noun}: {string.Join(" / ", specs.Select(a => CraftShown(a.Text)))} ({TierWords(specs[0])}) - click it on the left to move its {(specs[0].Generation == "pseudo" ? "number" : "tier")} on a slider";

    /// <summary>The base being edited (the page's builder, or the "New monitor" window's) as the stay-open picker's target.</summary>
    PickTarget FormTarget(BuilderForm f)
    {
        var s = f.S;
        return new PickTarget
        {
            PaneWord = "THE BASE SO FAR", OnWord = "✓ on the base", Noun = "the base",
            Marks = gen => SpecMarks(() => FormModifiers(s), gen, () => (BuilderBaseNames(s.ItemClass, s.BaseType, s.Attributes), s.BaseType.Length > 0 ? null : s.ItemClass)),
            SideWhy = gen => CraftSideWhy(gen, s.ItemClass, s.BaseType),
            SideCount = gen => gen is "prefix" or "suffix" ? $"{LinesOf(s, gen).Count} of {BuilderMaxPerSide}" : gen == AugmentGen ? $"{s.Augments.Count}" : "",
            DrawPane = p => DrawFormPane(f, p),
            Add = w =>
            {
                var specs = PickSpecs(w);
                if (specs.Count == 0) return new(false, "");
                RememberFamily(specs, w.Family);
                // A pseudo modifier chosen from a side goes to the pseudo modifiers.
                var into = specs[0].Generation is "pseudo" or AugmentGen or CorruptedGen or "prefix" or "suffix" ? specs[0].Generation : "suffix";
                var lines = LinesOf(s, into);
                // The modifier is on already: the pick takes its place, in the list and in the order the base is saved in (Dillon 12-12 11:01 UTC: "when
                // you select the same modifier you'd previously selected before, what ends up happening is that it swaps over to the new one").
                var texts = specs.Select(x => x.Text).ToList();
                if (FormModifiers(s).FirstOrDefault(m => SameModifier(m, texts, into) && (lines.Contains(m[0]) || s.Others.Contains(m[0]))) is { } had)
                {
                    if (specs.Count == 1) specs[0].PureOnly = had[0].PureOnly; // his "not the hybrid roll" on the line stays
                    var place = lines.IndexOf(had[0]);
                    if (place >= 0) lines[place] = specs[0];
                    else if (lines.Count < MaxLines(into))
                    {
                        // A line kept from the file that no list showed (Others): it goes on its side, where he sees it.
                        s.Others.RemoveAll(a => had.Any(o => ReferenceEquals(o, a)));
                        lines.Add(specs[0]);
                    }
                    else
                    {
                        // Its side is full (a base from the file with more than three): it stays where it was, at the new tier.
                        SwapIn(s.Others, had, specs);
                    }
                    SwapIn(s.Loaded, had, specs);
                    DropHybridRest(s, had[0]);
                    if (specs.Count > 1 && lines.Contains(specs[0])) s.HybridRest[specs[0]] = specs.Skip(1).ToList();
                    DrawForm(f);
                    return new(true, ReplacedWords("the base", had, specs), specs[0]);
                }
                if (lines.Count >= MaxLines(into))
                    return new(false, $"A rare has at most {BuilderMaxPerSide} {into}es: take one off with its ✕ on the left to add another.");
                lines.Add(specs[0]);
                if (specs.Count > 1) s.HybridRest[specs[0]] = specs.Skip(1).ToList();
                DrawForm(f);
                return new(true, AddedWords("the base", specs), specs[0]);
            },
        };
    }

    /// <summary>A builder's modifiers, each with its lines (a hybrid's other lines with it): the prefixes, suffixes, augments, corruptions and pseudo
    /// modifiers, then the lines kept from the file that no list shows, one by one.</summary>
    static IEnumerable<List<AffixSpec>> FormModifiers(BuilderState s) =>
        s.Prefixes.Concat(s.Suffixes).Concat(s.Augments).Concat(s.Corruptions).Concat(s.Pseudos)
            .Select(a => s.HybridRest.TryGetValue(a, out var rest) ? (List<AffixSpec>)[a, .. rest] : [a])
            .Concat(s.Others.Select(a => (List<AffixSpec>)[a]));

    /// <summary>The base so far in the picker's left pane: its picture, its base and rarity; its prefixes, suffixes, augments, corruption and pseudo
    /// modifiers as the builder shows them (TierWords), each with its ✕ and, clicked, its slider (TM6).</summary>
    void DrawFormPane(BuilderForm f, PickPane p)
    {
        var s = f.S;
        var pane = p.Panel;
        pane.Children.Clear();
        var count = FormLines(s).Count - s.Others.Count;
        PaneTop(pane, s.ItemClass.Length == 0 ? null : BaseArtPath(s.BaseType, s.ItemClass), PickerRes("Outline"), "THE BASE SO FAR",
            s.BaseType.Length > 0 ? s.BaseType : $"Any {ClassWords(s)}", RarityBrush(s.Rarity) ?? TextColour(),
            $"{(s.Rarity == "any" ? "Any rarity" : char.ToUpperInvariant(s.Rarity[0]) + s.Rarity[1..])} · {CraftClassName(s.ItemClass)}",
            $"{count} line{(count == 1 ? "" : "s")} · \"{s.Join}\"");
        IReadOnlyList<string> Bases() => BuilderBaseNames(s.ItemClass, s.BaseType, s.Attributes);
        string? Cls() => s.BaseType.Length > 0 ? null : s.ItemClass;
        foreach (var (name, gen) in PaneSides)
        {
            var lines = LinesOf(s, gen);
            var slots = gen is "prefix" or "suffix";
            var left = slots ? BuilderMaxPerSide - lines.Count : 1;
            var current = gen == p.Generation;
            var open = slots ? (left > 0 ? $"{left} open{(current ? " - picking now" : "")}" : current ? "full - take one off (✕), or pick one it has to replace it" : null)
                : current ? "picking now" : $"+ {PickNoun(gen)}";
            PaneSection(p, name, gen, slots ? $"{lines.Count} of {BuilderMaxPerSide}" : "", () =>
            {
                foreach (var line in lines.ToList())
                {
                    var rest = s.HybridRest.TryGetValue(line, out var r) ? r : [];
                    PaneLine(p, line, SpecShown(line, rest), TierWords(line), () =>
                    {
                        DropHybridRest(s, line);
                        lines.Remove(line);
                        DrawForm(f);
                        p.OpenKey = null;
                        p.Changed();
                        p.Say($"Taken off the base: {CraftShown(line.Text)}", false);
                    }, $"Take this {LineWord(gen)} off.", true, SpecAdjustTip(gen), () => SpecAdjuster(line, rest, gen, Bases(), Cls(), () =>
                    {
                        DrawForm(f);
                        p.Redraw();
                    }));
                }
            }, open, null, CraftSideWhy(gen, s.ItemClass, s.BaseType) is null);
        }
    }

    /// <summary>The left pane's sections, in the switch's order.</summary>
    static readonly (string Name, string Gen)[] PaneSides = [("PREFIXES", "prefix"), ("SUFFIXES", "suffix"), ("AUGMENTS", AugmentGen), ("CORRUPTION", CorruptedGen), ("PSEUDO", "pseudo")];

    /// <summary>A crafting line's words with a hybrid's other lines under it ("with it"), as the builder shows them.</summary>
    static string SpecShown(AffixSpec line, List<AffixSpec> rest) =>
        CraftShown(line.Text) + string.Concat(rest.Select(r => "\n    with it: " + CraftShown(r.Text) + (r.Min is { } m ? $" (at least {m.ToString("0.##", CultureInfo.InvariantCulture)})" : "")));

    static string SpecAdjustTip(string generation) => generation == "pseudo"
        ? "Click to move the least it must be on a slider."
        : "Click to move the tier it must be at least on a slider (T1 is the best).";

    /// <summary>An outcome being edited as the stay-open picker's target (TM9).</summary>
    PickTarget OutcomeTarget(CraftingBase b, CraftOutcome work, Action redraw)
    {
        // The hybrids this class or base rolls, read once as the picker opens (its class and base do not change while it is open): they say which lines of
        // the outcome's flat list are one modifier.
        List<(string Generation, List<string> Keys)>? known = null;
        IEnumerable<List<AffixSpec>> Modifiers() =>
            GroupModifiers(work.Affixes, known ??= work.ItemClass.Length == 0 ? [] : BuilderHybrids(work.ItemClass, work.BaseType)).Select(x => x.Lines);
        return new()
        {
            PaneWord = "THE OUTCOME SO FAR", OnWord = "✓ on the outcome", Noun = "the outcome",
            Marks = gen => SpecMarks(Modifiers, gen, () => (OutcomeBaseNames(b, work), work.BaseType.Length > 0 ? null : work.ItemClass)),
            SideWhy = gen => CraftSideWhy(gen, work.ItemClass, work.BaseType),
            SideCount = gen => gen is "prefix" or "suffix" or AugmentGen ? $"{work.Affixes.Count(a => OutcomeSide(work, a) == gen)}" : "",
            DrawPane = p => DrawOutcomePane(b, work, redraw, p),
            Add = w =>
            {
                var specs = PickSpecs(w);
                if (specs.Count == 0) return new(false, "");
                RememberFamily(specs, w.Family);
                // Only its own essence makes an essence's modifier, so the pick says the currency too.
                if (w.Family is { } picked && EssenceOf(picked, w.Tier) is { } essence) specs[0].Uses = [essence];
                // CLAUDE-CHOICE(outcome-no-side-limit): the outcome takes as many prefixes and suffixes as he adds, as its editor always did (it had no most) |
                // IMPLIES: only the base editor refuses a fourth prefix.
                // The modifier is on already: the pick takes its place (as on the base, FormTarget).
                var texts = specs.Select(x => x.Text).ToList();
                if (Modifiers().FirstOrDefault(m => SameModifier(m, texts, specs[0].Generation)) is { } had && SwapIn(work.Affixes, had, specs))
                {
                    if (specs.Count == 1) specs[0].PureOnly = had[0].PureOnly; // as on the base
                    // The same modifier at another tier is made by the same currency; but an essence makes only its own, so a normal modifier picked over an
                    // essence's starts with no currency.
                    specs[0].Uses ??= had[0].Uses is { } made && !made.Any(CraftCurrencies.IsEssence) ? made : null;
                    redraw();
                    return new(true, ReplacedWords("the outcome", had, specs), specs[0]);
                }
                work.Affixes.AddRange(specs);
                redraw();
                return new(true, AddedWords("the outcome", specs), specs[0]);
            },
        };
    }

    /// <summary>An outcome line's side: the one it says; a line that says none (an older file's) by the side the item rolls its stat on, as the outcome
    /// editor places it; "" when not known.</summary>
    string OutcomeSide(CraftOutcome work, AffixSpec a)
    {
        if (a.Generation is "prefix" or "suffix" or "pseudo" or AugmentGen or CorruptedGen) return a.Generation;
        if (a.Pseudo != null) return "pseudo";
        if (work.ItemClass.Length == 0) return "";
        var key = StatIndex.Normalize(a.Text);
        foreach (var side in new[] { "prefix", "suffix" })
            if (ClassAffixes(work.ItemClass, work.BaseType, side, out _).Any(x => StatIndex.Normalize(x.Text) == key)) return side;
        return "";
    }

    /// <summary>The outcome so far in the picker's left pane, as DrawFormPane draws a base; a line whose side is not known under "OTHER LINES".</summary>
    void DrawOutcomePane(CraftingBase b, CraftOutcome work, Action redraw, PickPane p)
    {
        var pane = p.Panel;
        pane.Children.Clear();
        var cls = work.ItemClass;
        PaneTop(pane, cls.Length == 0 ? null : BaseArtPath(work.BaseType, cls), PickerRes("Outline"), "THE OUTCOME SO FAR",
            work.BaseType.Length > 0 ? work.BaseType : $"Any {ClassWords(BaseTracker.OutcomeSearch(b, work))}", RarityBrush(work.Rarity) ?? TextColour(),
            $"{(work.Rarity is { Length: > 1 } r ? char.ToUpperInvariant(r[0]) + r[1..] : "Any rarity")} · {CaseTitle(work.Case)}",
            $"{work.Affixes.Count} line{(work.Affixes.Count == 1 ? "" : "s")} · every line on the item");
        // Each line's side, by the line itself (ReferenceEqualityComparer: two lines of the same words are two lines).
        var sides = new Dictionary<AffixSpec, string>(ReferenceEqualityComparer.Instance);
        foreach (var each in work.Affixes) sides.Add(each, OutcomeSide(work, each));
        IReadOnlyList<string> Bases() => OutcomeBaseNames(b, work);
        string? Cls() => work.BaseType.Length > 0 ? null : work.ItemClass;
        void Lines(string gen)
        {
            foreach (var line in work.Affixes.Where(a => sides[a] == gen).ToList())
            {
                var lineGen = gen.Length > 0 ? gen : "suffix";
                PaneLine(p, line, CraftShown(line.Text), TierWords(line), () =>
                {
                    work.Affixes.Remove(line);
                    redraw();
                    p.OpenKey = null;
                    p.Changed();
                    p.Say($"Taken off the outcome: {CraftShown(line.Text)}", false);
                }, "Take this line out.", true, SpecAdjustTip(lineGen), () => SpecAdjuster(line, [], lineGen, Bases(), Cls(), () =>
                {
                    redraw();
                    p.Redraw();
                }));
            }
        }
        foreach (var (name, gen) in PaneSides)
        {
            var n = work.Affixes.Count(a => sides[a] == gen);
            var current = gen == p.Generation;
            PaneSection(p, name, gen, gen is "prefix" or "suffix" ? $"{n}" : "", () => Lines(gen), current ? "picking now" : $"+ {PickNoun(gen)}", null,
                CraftSideWhy(gen, work.ItemClass, work.BaseType) is null);
        }
        if (work.Affixes.Any(a => sides[a].Length == 0))
            PaneSection(p, "OTHER LINES", "", "", () => Lines(""), null, null, false);
    }

    /// <summary>The line a builder's page has its slider open under (TM6's "clicking to go ahead and adjust the slider"), by builder - held weakly
    /// (the round 13 check's F5), so a closed "New monitor" window's builder is let go with its window.</summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<BuilderForm, AffixSpec> _formAdjusting = new();

    /// <summary>The modifier family a crafting line's slider was drawn from, by line (held weakly, as long as the line is). The round 13 check's F4: a
    /// hybrid's or an own-group line moved to "any tier" loses its own least roll (Min), the only thing SpecFamily told it from the one-line modifier
    /// by; this keeps its family through "any" and back.
    /// CLAUDE-CHOICE(spec-family-remembered): the family is remembered while the app runs | IMPLIES: an outcome or base saved with such a line at "any
    /// tier" and opened after a restart has its slider drawn from the one-line modifier with its stat (a regular one first), as before the fix.</summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<AffixSpec, ModFamily> _specFamilies = new();

    /// <summary>
    /// A crafting line's slider (TM6, TM9): a prefix, suffix, augment or corruption its tier floor - "any tier" at the left, then the lowest tier up to
    /// "T1 or better" at the right - its tier's roll and item level beside it; a pseudo modifier the least it must be (PseudoRange). A hybrid's other
    /// lines (`rest`) move with it. `changed` draws again what shows the line.
    /// CLAUDE-CHOICE(tier-slider-any): the slider's left end is "any tier", as the picker's "Any tier" row offers it | IMPLIES: a line can be moved back
    /// to asking no tier.
    /// CLAUDE-CHOICE(outcome-hybrid-lines-alone): an outcome's lines keep no link between a hybrid's lines (the outcome holds its lines in one list), so a
    /// slider there moves its own line only; the base editor's hybrid moves together (its HybridRest) | IMPLIES: on an outcome he moves each line of a
    /// hybrid himself.
    /// </summary>
    FrameworkElement SpecAdjuster(AffixSpec line, List<AffixSpec> rest, string generation, IReadOnlyList<string> bases, string? itemClass, Action changed)
    {
        var body = new StackPanel();
        var id = $"spec:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(line)}";
        if (line.Generation == "pseudo" || line.Pseudo != null || generation == "pseudo")
        {
            // CLAUDE-CHOICE(craft-pseudo-least-one): a crafting line's total moves from 1, the least + Add accepts (it refuses 0, the round 13 check's
            // F9); a 0 typed in its box is taken as 1 | IMPLIES: a total on the base or an outcome always asks at least 1.
            body.Children.Add(PickSlider(id, "At least", new ValueEditor([PseudoTier(line.Min, 1)], 0, Math.Max(1, line.Min ?? 1)), v =>
            {
                v = Math.Max(1, v);
                if (line.Min is { } was && Math.Abs(was - v) < 1e-9) return;
                line.Min = v;
                changed();
            }));
            return AdjusterCard(body);
        }
        var family = _specFamilies.TryGetValue(line, out var known) ? known : SpecFamily(line, rest, generation, bases, itemClass);
        if (family is { Tiers.Count: > 0 })
            foreach (var spec in rest.Prepend(line)) _specFamilies.AddOrUpdate(spec, family);
        if (family is not { Tiers.Count: > 0 })
        {
            body.Children.Add(Text("The tiers of this modifier are not known for this base (neither the game's files nor RePoE list it), so it has no slider.", 11, Muted()));
            return AdjusterCard(body);
        }
        var n = family.Tiers.Max(t => t.Number);
        int TierAt(double position) => (int)Math.Round(position) is var k && k <= 0 ? 0 : n + 1 - k;
        var at = line.UpToTier is { } up && up < 99 ? n + 1 - Math.Clamp(up, 1, n) : 0;
        var about = new TextBlock { FontSize = 11, Foreground = Muted(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        void About(int tier)
        {
            about.Text = tier == 0 ? "Any tier: the search asks no least roll for it."
                : family.Tiers.FirstOrDefault(t => t.Number == tier) is { } t
                    ? $"T{tier} or better: T{tier} rolls {CraftShown(t.Text)} · needs item level {t.Level}{(t.Name.Length > 0 ? $" · \"{t.Name}\"" : "")}"
                    : $"T{tier}";
        }
        About(TierAt(at));
        var ownGroup = GameFamilies(bases, itemClass) != null && !IsBaseGroup(family);
        // T39 (Dillon 12-07: "the number that's on the left here is representing the tier when it really should be representing the value, kind of like
        // it is with the other one"; of the bar: "it moves it a whole tier, which is okay"): the box reads the value the tier floor asks - the tier's
        // lowest roll of this line (a two-number line's the average, as the trade site filters it) - and the bar still moves a whole tier.
        // CLAUDE-CHOICE(tier-box-value): the box's number is the number the line's search asks at that tier (SliderNumbers): a line that carries its own
        // least roll, the tier's lowest roll from the slider's own tiers (the game's files, else RePoE's), as it is written into Min; any other line, the
        // floor of the same tier in RePoE's one-line ladder that Engine.TierFloorAsync searches (its lowest roll, a range below 0 its roll nearest 0) -
        // the round 15 check's F1 found the two sources apart on one base (Energy Blade: 49 tiers of 6 modifiers), so the box reads the search's own
        // ladder; a line with no such ladder (the search then asks the tier table learned from listings, which can search) the slider's own tier. "any"
        // for any tier; a tier with no number "T2" | IMPLIES: on Energy Blade the box can read a lower number than the words under the slider ("T1 rolls
        // ..." from the game's files); where RePoE has no ladder the box can differ from the learned table's floor.
        var lineAt = Enumerable.Range(0, family.Lines.Count).FirstOrDefault(i => PickKey(family.Lines[i].TradeText) == PickKey(line.Text), -1);
        if (lineAt < 0) lineAt = 0;
        var numbers = SliderNumbers(family, lineAt, OwnTierRule(family, ownGroup), line, bases, itemClass);
        double? FloorOf(int tier) => numbers(tier)?.Floor;
        (double Lo, double Hi)? RangeOf(int tier) => numbers(tier) is { } r ? (r.Lo, r.Hi) : null;
        string TierBox(double position) => TierAt(position) is var shownTier && shownTier > 0
            ? FloorOf(shownTier) is { } floor ? floor.ToString("0.##", CultureInfo.InvariantCulture) : $"T{shownTier}"
            : "any";
        // CLAUDE-CHOICE(tier-box-typed-value): a number typed in the box moves the bar to the tier whose range holds it (the worse when two do, as
        // ModTiers.TierForValue counts it); a number between two tiers' ranges or past the best tier to the best tier it reaches; one below every tier to
        // the lowest tier. "T2" or "T2+" (the handle's own words) typed is tier 2; "any", "0" or nothing any tier, as "0" was before. Once set, the box shows
        // that tier's own floor | IMPLIES: the line stays a tier floor - typing 45 where T3 rolls 40-49 sets "T3 or better" and the box then reads 40, never
        // "at least 45"; a line whose tiers roll 0 cannot be typed to by 0 (it reads as any tier).
        double? TierRead(string typed)
        {
            var w = typed.Trim();
            if (w.Length == 0 || w.Equals("any", StringComparison.OrdinalIgnoreCase)) return 0;
            if (w.StartsWith('T') || w.StartsWith('t'))
                return int.TryParse(w[1..].TrimEnd('+').Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var typedTier) && typedTier >= 0
                    ? typedTier == 0 ? 0 : n + 1 - Math.Min(typedTier, n) : null;
            if (!double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
            if (v == 0) return 0;
            var tiers = Enumerable.Range(1, n).Where(k => FloorOf(k) is not null).ToList();
            if (tiers.Count == 0) return null;
            if (tiers.Where(k => RangeOf(k) is { } r && v >= r.Lo - 0.01 && v <= r.Hi + 0.01).DefaultIfEmpty(0).Max() is var held and > 0) return n + 1 - held;
            // Which way the family's numbers run: the best tier's floor above the worst's (most lines), or below it (a line that gets better lower).
            var rising = FloorOf(tiers.Min())!.Value >= FloorOf(tiers.Max())!.Value;
            var reached = tiers.Where(k => rising ? v >= FloorOf(k)!.Value - 0.01 : v <= FloorOf(k)!.Value + 0.01).DefaultIfEmpty(0).Min();
            return n + 1 - (reached > 0 ? reached : tiers.Max());
        }
        // The ladder (USL3): "any" then the worst tier up to T1, one segment each; the handle says "T2+" (his "it just said the number").
        // CLAUDE-CHOICE(tier-ladder-names): a tier floor's handle reads "T2+" ("T2 or better"), its box the tier's floor value (tier-box-value) | IMPLIES:
        // the "+" is the only sign on the ladder that it is a floor; the words under it say "T2 or better" in full.
        List<LadderTier> rungs = [new("any", 0, 0), .. Enumerable.Range(1, n).Select(k => new LadderTier($"T{n + 1 - k}", k, k))];
        var editor = new ValueEditor(rungs, 0, at, tierMode: true, format: TierBox, parse: TierRead,
            thumb: position => TierAt(position) is var pillTier && pillTier > 0 ? $"T{pillTier}+" : "any");
        editor.Changing += position => About(TierAt(position));
        body.Children.Add(PickSlider(id, null, editor, v =>
        {
            var tier = TierAt(v);
            int? upTo = tier > 0 ? tier : null;
            if (line.UpToTier == upTo || (upTo is null && line.UpToTier is null or >= 99)) return;
            var own = OwnTierRule(family, ownGroup) ? family.Tiers.FirstOrDefault(t => t.Number == tier) : null;
            // An essence's line moved to another tier is made by that tier's essence (at "any tier" it keeps the one it had).
            if (line.Uses is { } uses && family.Kind == ModKinds.Essence && uses.FirstOrDefault(u => family.Tiers.Any(t => t.Name == u)) is { } before
                && family.Tiers.FirstOrDefault(t => t.Number == tier) is { } moved && EssenceOf(family, moved) is { } after)
                line.Uses = [.. uses.Select(u => u == before ? after : u)];
            // Each line at the new tier; a line that carries its own least roll (hybrid-tier-floor) gets the new tier's.
            var used = new HashSet<int>();
            foreach (var spec in rest.Prepend(line))
            {
                spec.UpToTier = upTo;
                if (!OwnTierRule(family, ownGroup)) continue;
                var li = Enumerable.Range(0, family.Lines.Count).FirstOrDefault(i => !used.Contains(i) && PickKey(family.Lines[i].TradeText) == PickKey(spec.Text), -1);
                if (li >= 0) used.Add(li);
                spec.Min = own is { } t && li >= 0 && li < t.Lines.Count ? new ItemMod { Text = ModTiers.AtRoll(t.Lines[li], true) }.Value : null;
            }
            changed();
        }));
        body.Children.Add(about);
        return AdjusterCard(body);
    }

    /// <summary>
    /// A crafting line's slider numbers by tier (T39, the round 15 check's F1): its range and the floor its search asks. A line that carries its own least
    /// roll (`ownRoll`) reads the family's tier (SliderFloor); any other line the same tier of the RePoE one-line ladder its search asks
    /// (SearchLadder - Engine.TierFloorAsync's, with its floor-past-ladder: a tier past the ladder's last reads the last), else the family's tier.
    /// </summary>
    Func<int, (double Lo, double Hi, double Floor)?> SliderNumbers(ModFamily family, int lineAt, bool ownRoll, AffixSpec line, IReadOnlyList<string> bases,
        string? itemClass)
    {
        if (!ownRoll && SearchLadder(line.Text, line.Generation, bases, itemClass) is { Count: > 0 } ladder)
            return tier => (ladder.FirstOrDefault(x => x.Number == tier) ?? (tier > ladder.Count ? ladder[^1] : null)) is { } lt && Engine.SiteRange(lt) is { } r
                ? (r.Lo, r.Hi, r.Hi < 0 ? r.Hi : r.Lo) : null;
        return tier => family.Tiers.FirstOrDefault(t => t.Number == tier) is { } ft && lineAt < ft.Lines.Count && SliderFloor(ft, lineAt, ownRoll) is { } floor
                       && new ItemMod { Text = ModTiers.AtRoll(ft.Lines[lineAt], true) }.Value is { } a && new ItemMod { Text = ModTiers.AtRoll(ft.Lines[lineAt], false) }.Value is { } b
            ? (Math.Min(a, b), Math.Max(a, b), floor) : null;
    }

    /// <summary>
    /// The RePoE one-line ladder a crafting line's "tier N or better" search reads (BaseTracker -> Engine.TierFloorAsync -> OneLineLaddersAsync), read
    /// here without waiting: the line's trade stat as BaseTracker finds it (its explicit id, else a desecrated one), then each side's longest ladder over
    /// the base when it is one RePoE knows, else over the class's bases (the builder's list - the same file Engine reads), then the side as
    /// TierFloorAsync picks it (the line's own, else the longer, the prefix one on a tie). Null when there is none.
    /// </summary>
    IReadOnlyList<ModTiers.Tier>? SearchLadder(string text, string? generation, IReadOnlyList<string> bases, string? itemClass)
    {
        if (_e.ModTiers is not { } table || _e.Names is not { } names || _e.Stats is not { } stats) return null;
        var cls = itemClass is { Length: > 0 } c ? c : bases.Count > 0 ? names.ItemClass(bases[0]) ?? "" : "";
        // Round 117: a weapon's line searches its "(Local)" twin, as BaseTracker does (StatIndex local-same-words).
        // Round 120: a wand's, staff's or focus's "more Spell Damage" its own class's stat (StatIndex class-same-words).
        var id = (PoE2PriceTool.Clipboard.CopiedItemReader.IsWeaponClass(cls) ? stats.LocalExplicitId(text) : null)
                 ?? stats.ExplicitId(text, cls)
                 ?? StatIndex.ForItem(stats.IdsFor(StatIndex.Normalize(text)), cls)?.FirstOrDefault(x => x.StartsWith("desecrated.", StringComparison.Ordinal));
        if (id is null) return null;
        var statKey = id[(id.IndexOf('.') + 1)..];
        IEnumerable<string> over = bases.Count == 1 && itemClass is null && names.Tags(bases[0]) != null ? bases
            : cls.Length > 0 ? (_builderBases ?? []).Where(b => b.ItemClass.Equals(cls, StringComparison.OrdinalIgnoreCase)).Select(b => b.Name) : [];
        var ladders = new Dictionary<string, IReadOnlyList<ModTiers.Tier>>();
        foreach (var name in over)
        {
            if (names.Tags(name) is not { } tags) continue;
            foreach (var side in new[] { "prefix", "suffix" })
                if (table.AffixesFor(tags, name, side).FirstOrDefault(a => a.StatKey == statKey) is { Tiers.Count: > 0 } affix
                    && (!ladders.TryGetValue(side, out var had) || affix.Tiers.Count > had.Count))
                    ladders[side] = affix.Tiers;
        }
        return ladders.GetValueOrDefault(generation ?? "")
               ?? (ladders.GetValueOrDefault("prefix") is { } pre && (ladders.GetValueOrDefault("suffix") is not { } suf || pre.Count >= suf.Count)
                   ? pre : ladders.GetValueOrDefault("suffix"));
    }

    /// <summary>
    /// The number a crafting line's slider box shows for a tier (T39): the number its search asks of the line at that tier, read from the tier's line
    /// (`lineAt`) - for a line that carries its own least roll (`ownRoll`: OwnTierRule - a hybrid's, desecrated, augment, corruption or own-group line) its
    /// lowest roll exactly as the slider writes it into Min (ModTiers.AtRoll(.., true), the round 15 check's F2: for a range below 0 the more negative
    /// end, which is what BaseTracker sends); for any other line the tier floor as Engine.BoundOf asks it (the lowest roll, or for a range below 0 the
    /// end nearest 0) - SliderNumbers reads that only where RePoE has no one-line ladder for the line. Null when the tier has no such line or its line no
    /// number. (The round 15 check's F2 data: no tier line of the crafting classes' families has a range below 0 today - FloorCompareAsync.)
    /// </summary>
    static double? SliderFloor(FamilyTier t, int lineAt, bool ownRoll)
    {
        if (lineAt >= t.Lines.Count) return null;
        if (new ItemMod { Text = ModTiers.AtRoll(t.Lines[lineAt], true) }.Value is not { } a || new ItemMod { Text = ModTiers.AtRoll(t.Lines[lineAt], false) }.Value is not { } b)
            return null;
        if (ownRoll) return a;
        return Math.Max(a, b) < 0 ? Math.Max(a, b) : Math.Min(a, b);
    }

    /// <summary>
    /// Check runs only (TestMode, POE2PT_FLOOR_COMPARE=<file>, the round 15 check's F1 and F2): for every crafting class (its "any" and each of its
    /// bases), every one-line regular modifier's tiers - the number its slider box shows (SliderNumbers) against the floor its search asks (RePoE's one-line
    /// ladder, as Engine.TierFloorAsync reads it - OneLineLaddersAsync only, never TierFloorAsync, whose fallback can search); and every family's tier
    /// line with a range below 0 ("(-"), by whether it carries its own least roll. Written to the file and its totals logged; nothing is searched.
    /// </summary>
    async Task FloorCompareAsync(string file)
    {
        if (!TestMode) return;
        for (var wait = 0; wait < 240 && (PoE2PriceTool.GameFiles.GameMods.Current is null || _e.ModTiers is null || _e.Names is null || _e.Stats is null || _builderBases is null); wait++)
            await Task.Delay(500);
        var out_ = new System.Text.StringBuilder();
        int places = 0, families = 0, compared = 0, mismatched = 0, noId = 0, noLadder = 0, negOwn = 0, negOther = 0;
        var mismatchFamilies = new HashSet<string>();
        var examples = new List<string>();
        var negSeen = new HashSet<string>();
        async Task Compare(IReadOnlyList<string> bases, string cls, string baseType)
        {
            places++;
            var itemClass = baseType.Length > 0 ? null : cls;
            var game = GameFamilies(bases, itemClass) != null;
            foreach (var f in PickFamilies(bases, itemClass).Where(f => f.Tiers.Count > 0 && f.Generation is "prefix" or "suffix" or AugmentGen or CorruptedGen))
            {
                var own = OwnTierRule(f, game && !IsBaseGroup(f));
                foreach (var t in f.Tiers)
                    for (var i = 0; i < t.Lines.Count; i++)
                        if (t.Lines[i].Contains("(-", StringComparison.Ordinal) && negSeen.Add($"{f.Key}|{t.Number}|{i}"))
                        {
                            if (own) negOwn++;
                            else negOther++;
                            out_.AppendLine($"BELOW 0 ({(own ? "own least roll" : "tier floor")}): {cls} {f.Generation} {f.Kind} \"{f.Key}\" T{t.Number}: {t.Lines[i]} - box {SliderFloor(t, i, own)?.ToString("0.##", CultureInfo.InvariantCulture) ?? "none"}");
                        }
                if (own || f.Lines.Count != 1) continue;
                families++;
                var text = f.Lines[0].TradeText;
                var id = _e.Stats!.ExplicitId(text, cls) ?? _e.Stats.IdsFor(StatIndex.Normalize(text))?.FirstOrDefault(x => x.StartsWith("desecrated.", StringComparison.Ordinal));
                if (id is null)
                {
                    noId++;
                    continue;
                }
                var ladders = await _e.OneLineLaddersAsync(cls, baseType, id[(id.IndexOf('.') + 1)..]);
                // As Engine.TierFloorAsync picks its ladder (floor-side-unknown).
                var ladder = ladders.GetValueOrDefault(f.Generation)
                             ?? (ladders.GetValueOrDefault("prefix") is { } pre && (ladders.GetValueOrDefault("suffix") is not { } suf || pre.Count >= suf.Count)
                                 ? pre : ladders.GetValueOrDefault("suffix"));
                if (ladder is not { Count: > 0 })
                {
                    noLadder++;
                    continue;
                }
                foreach (var t in f.Tiers)
                {
                    compared++;
                    var box = SliderNumbers(f, 0, false, new AffixSpec { Text = text, Generation = f.Generation }, bases, itemClass)(t.Number)?.Floor;
                    var lt = ladder.FirstOrDefault(x => x.Number == t.Number) ?? (t.Number > ladder.Count ? ladder[^1] : null);
                    double? asked = lt is not null && Engine.SiteRange(lt) is { } r ? (r.Hi < 0 ? r.Hi : r.Lo) : null;
                    if (box is { } bv && asked is { } av && Math.Abs(bv - av) < 0.005) continue;
                    mismatched++;
                    mismatchFamilies.Add($"{cls}|{f.Generation}|{f.Key}");
                    var line = $"MISMATCH: {cls}{(baseType.Length > 0 ? " / " + baseType : " (any)")} {f.Generation} \"{text}\" T{t.Number}: box {box?.ToString("0.##", CultureInfo.InvariantCulture) ?? "none"} ({t.Lines[0]}), search {asked?.ToString("0.##", CultureInfo.InvariantCulture) ?? "none"} ({lt?.Text ?? "no tier"})";
                    out_.AppendLine(line);
                    if (examples.Count < 12) examples.Add(line);
                }
            }
        }
        foreach (var cls in BuilderCategories.SelectMany(c => c.Classes))
        {
            var classBases = BuilderBaseNames(cls, "");
            if (classBases.Count == 0) continue;
            await Compare(classBases, cls, "");
            foreach (var b in classBases) await Compare([b], cls, b);
        }
        var head = $"FLOOR COMPARE: {places} places (each class's any and each base), {families} one-line regular families looked at ({noId} with no trade stat, " +
                   $"{noLadder} with no RePoE ladder), {compared} tiers compared, {mismatched} mismatched in {mismatchFamilies.Count} class-side-families; " +
                   $"tier lines below 0: {negOwn} carrying their own least roll, {negOther} tier floors";
        out_.Insert(0, head + Environment.NewLine);
        await System.IO.File.WriteAllTextAsync(file, out_.ToString());
        Log.Info("Check run: " + head);
        foreach (var e in examples) Log.Info("Check run: " + e);
    }

    /// <summary>
    /// The family a crafting line was picked from: the one whose lines are exactly this line and its hybrid's others; else, for one line, a family that
    /// has its stat - the one whose tier gives the line's own least roll when it carries one (an outcome's hybrid line), else a one-line regular one first.
    /// </summary>
    ModFamily? SpecFamily(AffixSpec line, List<AffixSpec> rest, string generation, IReadOnlyList<string> bases, string? itemClass)
    {
        var gen = line.Generation is "prefix" or "suffix" or AugmentGen or CorruptedGen ? line.Generation : generation;
        var keys = rest.Prepend(line).Select(a => PickKey(a.Text)).ToList();
        var same = PickFamilies(bases, itemClass).Where(f => f.Generation == gen && f.Tiers.Count > 0).ToList();
        // The one whose tier gives the line's own least roll, when it carries one.
        ModFamily? ByLeast(List<ModFamily> of)
        {
            if (line.Min is not { } least || line.UpToTier is not { } tier) return null;
            foreach (var f in of)
            {
                var li = Enumerable.Range(0, f.Lines.Count).First(i => PickKey(f.Lines[i].TradeText) == keys[0]);
                if (f.Tiers.FirstOrDefault(t => t.Number == tier) is { } ft && li < ft.Lines.Count
                    && new ItemMod { Text = ModTiers.AtRoll(ft.Lines[li], true) }.Value is { } v && Math.Abs(v - least) < 0.01) return f;
            }
            return null;
        }
        // Several modifiers can have these very words (an essence's, a Desecrated one, the normal one): the one whose essence the line names, then by its
        // least roll, then the first (the normal one).
        var exact = same.Where(f => f.Lines.Count == keys.Count && f.Lines.Select(l => PickKey(l.TradeText)).SequenceEqual(keys)).ToList();
        if (exact.Count > 0)
            return exact.FirstOrDefault(f => f.Kind == ModKinds.Essence && line.Uses is { } made && f.Tiers.Any(t => made.Contains(t.Name))) ?? ByLeast(exact) ?? exact[0];
        var withStat = same.Where(f => f.Lines.Any(l => PickKey(l.TradeText) == keys[0])).ToList();
        if (ByLeast(withStat) is { } byLeast) return byLeast;
        return withStat.OrderBy(f => f.Lines.Count).ThenBy(f => f.Kind == ModKinds.Regular ? 0 : 1).FirstOrDefault();
    }

    // ---------------------------------------------------------------- the pane's parts

    /// <summary>The left pane's top (10e): the picture in its frame, the label, the name in its colour, two lines about it.</summary>
    void PaneTop(StackPanel pane, string? artPath, Brush frameInk, string label, string title, Brush titleInk, string sub, string sub2)
    {
        var art = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(4) };
        if (artPath != null) ShowGameArt(artPath, pic => art.Source = pic);
        var top = new DockPanel { Margin = new Thickness(4, 4, 4, 14) };
        var frame = new Border
        {
            Width = 56, Height = 150, CornerRadius = (CornerRadius)FindResource("RadiusSm"), Background = PickerRes("Field"), BorderBrush = frameInk,
            BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 12, 0), Child = art,
        };
        DockPanel.SetDock(frame, Dock.Left);
        top.Children.Add(frame);
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        about.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 2) });
        about.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = titleInk, TextWrapping = TextWrapping.Wrap });
        about.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = Muted(), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        about.Children.Add(new TextBlock { Text = sub2, FontSize = 11, Foreground = Muted(), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        top.Children.Add(about);
        pane.Children.Add(top);
    }

    /// <summary>One section of the left pane: its name (white while its side is picked), its count, its lines (`lines` adds them), the words when it has
    /// none, and its dashed open place - a click shows that side in the picker.
    /// CLAUDE-CHOICE(open-place-switches): a click on a dashed open place shows its side, as the switch does | IMPLIES: two ways to change side.</summary>
    void PaneSection(PickPane p, string name, string gen, string count, Action lines, string? open, string? none, bool openEnabled)
    {
        var current = gen == p.Generation;
        var sectionHead = new DockPanel { Margin = new Thickness(4, 6, 4, 6) };
        var n = new TextBlock { Text = count, FontSize = 11, Foreground = PickerRes("OnSurfaceFaint") };
        DockPanel.SetDock(n, Dock.Right);
        sectionHead.Children.Add(n);
        sectionHead.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0), Foreground = current ? TextColour() : Muted() });
        p.Panel.Children.Add(sectionHead);
        var before = p.Panel.Children.Count;
        lines();
        if (none != null && p.Panel.Children.Count == before)
            p.Panel.Children.Add(new TextBlock { Text = none, FontSize = 11, Foreground = PickerRes("OnSurfaceFaint"), Margin = new Thickness(12, 0, 0, 6) });
        if (open is null || gen.Length == 0) return;
        var place = new Button
        {
            Style = (Style)FindResource("DashedButton"), Content = open, FontSize = 11, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 5), Foreground = current ? PickerRes("AccentIndigo") : PickerRes("OnSurfaceFaint"),
            IsEnabled = openEnabled, ToolTip = current ? null : $"Show the {PickPlural(gen)} in the picker",
        };
        place.Click += (_, _) => p.SwitchTo(gen);
        p.Panel.Children.Add(place);
    }

    /// <summary>
    /// One line of the left pane in its bubble: its words, its tier chip, its ✕ (`remove`, null for none); a click on it opens its adjuster under it (TM1,
    /// TM6) and a second click closes it. The open line's bubble is ringed in indigo.
    /// CLAUDE-CHOICE(one-adjuster-open): one line's adjuster is open at a time; a click on another line moves it there | IMPLIES: the pane never grows a
    /// slider under every line.
    /// </summary>
    void PaneLine(PickPane p, object key, string text, string chip, Action? remove, string removeTip, bool canAdjust, string adjustTip, Func<FrameworkElement> adjuster)
    {
        var open = canAdjust && Equals(p.OpenKey, key);
        var row = new DockPanel();
        if (remove != null)
        {
            var x = new Button
            {
                Content = "\uE711", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 9, Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, ToolTip = removeTip,
            };
            x.Click += (_, _) => remove();
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
        }
        if (chip.Length > 0)
        {
            var c = PickChip(chip, open ? PickerRes("Primary") : PickerRes("Glass"), open ? PickerRes("OnPrimary") : Muted());
            DockPanel.SetDock(c, Dock.Right);
            row.Children.Add(c);
        }
        var words = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = TextColour(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (canAdjust)
        {
            var click = new Button
            {
                Content = words, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), Margin = new Thickness(0), MinHeight = 0,
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0), FontWeight = FontWeights.Medium,
                ToolTip = open ? "Click to close its slider." : adjustTip, Cursor = System.Windows.Input.Cursors.Hand,
            };
            click.Template = BareButton();
            click.Click += (_, _) =>
            {
                p.OpenKey = open ? null : key;
                if (!open) Theme.Motion.Arm("picker line detail"); // UAN6: the detail he opens grows in (the pane is drawn again on every change)
                p.Redraw();
            };
            row.Children.Add(click);
        }
        else row.Children.Add(words);
        var bubble = new Border { Style = (Style)FindResource("Bubble"), Padding = new Thickness(12, 7, 6, 7), Child = row };
        if (open)
        {
            bubble.BorderBrush = PickerRes("AccentIndigo");
            bubble.Margin = new Thickness(0);
            bubble.CornerRadius = new CornerRadius(8, 8, 0, 0);
        }
        p.Panel.Children.Add(bubble);
        if (!open) return;
        var card = adjuster();
        card.Loaded += (_, _) => card.BringIntoView();
        Theme.Motion.ExpandIn(card, "picker line detail", intoView: true); // UAN6: the space grows and the sliders fade in (only when he opened it: Arm above); shown whole at the end, as the pane's own BringIntoView does (F6, R5)
        p.Panel.Children.Add(card);
    }

    /// <summary>A button drawn as its content alone (a line's words, clickable).</summary>
    static ControlTemplate BareButton()
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        var back = new FrameworkElementFactory(typeof(Border));
        back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        back.AppendChild(presenter);
        return new ControlTemplate(typeof(Button)) { VisualTree = back };
    }

    /// <summary>The adjuster under its line: a card joined to the line's bubble, a shade darker, its sliders inside.</summary>
    Border AdjusterCard(UIElement body) => new()
    {
        Background = PickerRes("Field"), BorderBrush = PickerRes("AccentIndigo"), BorderThickness = new Thickness(1, 0, 1, 1),
        CornerRadius = new CornerRadius(0, 0, 8, 8), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 0, 5), Child = body,
    };

    /// <summary>The value editor whose focus comes back after the pane is drawn again (a key or Enter moved it), by its id and part ("box" / "bar").</summary>
    string? _sliderFocus;

    /// <summary>
    /// One value row of an adjuster: (a two-number line's) its words above, then the app's one value editor (ValueEditor: the box he types in, the tier
    /// ladder to its right, USL3), across the row's width under the line (his "not that much space"). `commit` takes the value once it is settled
    /// (slider-commits-on-release); the editor's own Changing follows every move.
    /// </summary>
    FrameworkElement PickSlider(string id, string? label, ValueEditor editor, Action<double> commit)
    {
        System.Windows.Automation.AutomationProperties.SetName(editor.Ladder, label ?? "Value");
        System.Windows.Automation.AutomationProperties.SetName(editor.Box, label ?? "Value");
        editor.Committed += v =>
        {
            _sliderFocus = editor.Ladder.IsKeyboardFocusWithin ? id + ":bar" : editor.Box.IsKeyboardFocusWithin ? id + ":box" : null;
            commit(v);
        };
        if (_sliderFocus is { } focus && focus.StartsWith(id + ":", StringComparison.Ordinal))
        {
            _sliderFocus = null;
            UIElement part = focus.EndsWith(":box", StringComparison.Ordinal) ? editor.Box : editor.Ladder;
            editor.Loaded += (_, _) => part.Focus();
        }
        var stack = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
        if (label != null) stack.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Muted(), Margin = new Thickness(0, 0, 0, 3) });
        stack.Children.Add(editor);
        return stack;
    }
}

