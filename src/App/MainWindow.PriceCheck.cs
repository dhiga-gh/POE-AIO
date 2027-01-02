using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

namespace PoE2PriceTool.App;

/// <summary>Round 135: the line an "any one flat damage" line took the place of (CheckEntry.FlatSwaps): the line, its Parts entry (null for an item
/// with none), and whether its tick key was ticked, unticked and Exact when it was swapped.</summary>
public sealed record FlatSwap(ItemMod Line, List<CopiedItemReader.LinePart>? Part, bool Added, bool Removed, bool Exact);

/// <summary>An item priced on the price check page: one row of its running list (Dillon 12-05 22:57: "the clipboard has like more of a running list").</summary>
public sealed class CheckEntry : INotifyPropertyChanged
{
    /// <summary>The copied item; null for an item clicked in a stash tab (Dillon 12-06 01:18: "I'd love if you clicked an item inside of your stash tab.
    /// It opens it up for price checking as well").</summary>
    public CopiedItem? Copied { get; init; }
    /// <summary>The item as priced: its lines, with any he added or changed on the page. Settable: an item clicked in a stash tab is copied before his
    /// first change (CLAUDE-CHOICE(edit-copy)), so the stash tab's own item never shows his what-if lines.</summary>
    public required TradeItem Item { get; set; }
    /// <summary>True when Item is this entry's own (copied in the game, made with "New item", or copied from the stash item at his first change).</summary>
    public bool OwnItem { get; set; }
    /// <summary>Made with "New item" (Dillon 12-06 03:27: "doing like new item on price check").</summary>
    public bool Made { get; init; }
    /// <summary>Made from an "Any ..." tile (round 97): any base of its class, so it has no base damage of its own (FillMadeFigures leaves it, as New
    /// item's preview shows an "Any" tile no weapon numbers) until he switches it to a base.</summary>
    public bool MadeAny { get; set; }
    /// <summary>True when the item became corrupted because he added a corruption (it was not before): taking his last corruption off makes it
    /// uncorrupted again.</summary>
    public bool CorruptedByYou { get; set; }
    /// <summary>Lines he changed the value of, each with its text before (Dillon 12-06 03:26: "players should be able to set them"), for the record.</summary>
    public Dictionary<ItemMod, string> ChangedFrom { get; } = [];
    /// <summary>Round 119: the item as it was before his first change to it (its lines then, the numbers its copy showed), kept so a copied weapon's
    /// damage is worked out again from them after each change (FillCopiedFigures); after Switch base, the item on its new base.</summary>
    public TradeItem? LinesFrom { get; set; }
    /// <summary>Round 119: a copied weapon's damage per second shown is worked out from his changed lines, not the copy's (FillCopiedFigures).</summary>
    public bool DamageWorkedOut { get; set; }
    /// <summary>He added, removed or changed a line since the last price: the prices shown are of the item before, and the ticks show what "Search
    /// again" will search.</summary>
    public bool Dirty { get; set; }
    public List<string> Unmatched { get; set; } = [];
    /// <summary>What the copy had that the app's lists do not know (CopiedItemReader.Result.New - release day, Dillon 12-06 09:48), and what was written
    /// to learned-from-copies.json for it; a plain copy's unknown sections not read as its mods. Settable: the copy is read again when the trade site's
    /// lists come back (R7).</summary>
    public List<CopiedItemReader.NewThing> New { get; set; } = [];
    public List<string> Learned { get; set; } = [];
    public List<string> OtherText { get; set; } = [];
    /// <summary>True while the trade site's lists are being read for this copy (R7): it shows at once, priced once they are back or given up.</summary>
    public bool ReadingLists { get; set; }
    /// <summary>The base is one no list knows yet: the rows and the page say "(new base)".</summary>
    public bool NewBase => New.Any(n => n.Kind == "base");
    /// <summary>A copied item's copied lines behind each of its first lines (CopiedItemReader.Result.Parts), in Item.Mods' order: two or more for a line
    /// merged by Settings' "Merge identical lines" (Dillon 12-06 06:50: "merge identical lines").</summary>
    public List<List<CopiedItemReader.LinePart>> Parts { get; set; } = [];
    /// <summary>The copied mod behind each of the item's first lines (a merged line's first part's), in Item.Mods' order; empty for a stash or made item.</summary>
    public List<CopiedMod> CopiedMods => Parts.Count > 0 || TakenOff.Count > 0 ? Parts.Select(p => p[0].Mod).ToList() : Copied?.Mods.SelectMany(m => m.Lines.Select(_ => m)).ToList() ?? [];
    /// <summary>The item's own lines he took off with their ✕ (RemoveOwnLine), as they read: Parts lost each one's place with it, so CopiedMods keeps
    /// to Parts even when none is left.</summary>
    public List<string> TakenOff { get; } = [];
    /// <summary>Round 135: his "any one flat damage" lines that took the place of one of the item's flat damage lines (MainWindow.SwapFlatAny), each with
    /// the line it replaced, that line's Parts entry and its tick, untick and Exact marks - so ✕ on the swapped line puts that line back in its place.</summary>
    public Dictionary<ItemMod, FlatSwap> FlatSwaps { get; } = [];
    /// <summary>Round 140: the tier of the last flat damage line of the base's family he took off with ✕ (RemoveOwnLine), or null - the "+ Any one flat
    /// damage" buttons then offer the line at that tier, "in its place" (MainWindow.FlatButtonTier).</summary>
    public int? FlatTakenOffTier { get; set; }
    /// <summary>The copied lines behind the item's line at index i when it is a merged line (two or more), else null.</summary>
    public List<CopiedItemReader.LinePart>? MergedAt(int i) => i < Parts.Count && Parts[i].Count > 1 ? Parts[i] : null;
    public DateTime At { get; } = DateTime.Now;
    /// <summary>The three prices (his 22:46: "the price as is, the price normalized, the price within at the lowest version of that like tier bracket");
    /// each null when settings.json's checkPrices does not list it, or when the first price run was not a "similar" one.</summary>
    public PriceResult? AsIs { get; set; }
    public PriceResult? Normalized { get; set; }
    public PriceResult? Floor { get; set; }
    /// <summary>The first price run (tier floor, then normalized, then as is - the order the check runs them): its kind, base and lines drive the page.
    /// A currency, unique, skipped or failed item has only this one. A price added on the page that failed never hides one that worked.</summary>
    public PriceResult? Primary => new[] { Floor, Normalized, AsIs }.FirstOrDefault(r => r is { Kind: not "error" }) ?? Floor ?? Normalized ?? AsIs;
    /// <summary>Prices he added on this item's page, beyond settings.json's checkPrices ("floor", "normalized"), so "Search again" runs them too.
    /// Dillon 12-06 02:30: "can we also put it on the item to do an additional search?"</summary>
    public HashSet<string> ExtraPrices { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Lines he ticked in or out, by stat key (his 22:46: "add additional modifiers to it to see if that makes a difference").</summary>
    public HashSet<string> Added { get; } = [];
    public HashSet<string> Removed { get; } = [];
    /// <summary>His "This base only" box (Dillon 12-06 01:24: "if you want to search for specifically this base, or if you want to search for any
    /// base"): null until he changes it, and the search keeps to the base as the catalogue says.</summary>
    public bool? MatchBase { get; set; }
    /// <summary>His pick on the page's rarity switch: "normal", "magic", "rare" or "any"; null until he picks, and the search keeps to the item's own rarity
    /// (PriceOptions.Rarity). Dillon 12-12 11:01 UTC: "a little slider kind of thing of like normal magic rare for it".</summary>
    public string? SearchRarity { get; set; }
    /// <summary>Round 101, Switch base: the base the item was on before he first switched it (null when not switched, or switched back to it).</summary>
    public string? SwitchedFrom { get; set; }
    /// <summary>"defences" or "damage" once a switch dropped them, as the new base's numbers could not give them (switch-base-figures); else null.</summary>
    public string? FiguresDropped { get; set; }
    /// <summary>The trade site's totals he ticked on this item's page, by pseudo id: each searched in place of the lines it adds up (Dillon 12-06 05:12:
    /// "search for total elemental resistance rather than to search for the resistances individually").</summary>
    public HashSet<string> Totals { get; } = new(StringComparer.Ordinal);
    /// <summary>T81 fix pass F3: the resistance totals he unticked on this item's page, by pseudo id - not searched, nor their lines one by one.</summary>
    public HashSet<string> TotalsOff { get; } = new(StringComparer.Ordinal);
    /// <summary>The resistance lines he ticked on this item's page to search on their own, beside their totals (PriceOptions.ResOwn, res-line-own).</summary>
    public HashSet<string> ResOwn { get; } = new(StringComparer.Ordinal);
    /// <summary>The lines and totals he pressed "Exact" on, by tick key (round 56, PriceOptions.Exact, MainWindow.ExactLines.cs).</summary>
    public HashSet<string> Exact { get; } = new(StringComparer.Ordinal);
    /// <summary>Round 154: his OR groups on this item's page, each its lines by tick key and its own box (PriceOptions.Or, MainWindow.ExactLines.cs).
    /// Dillon 01-02 (round 154): "And then my thought is that like it does nested. So then it basically like maybe the line becomes OR, and then it puts
    /// the current one as like a sort of indented one to it."</summary>
    public List<OrLines> OrGroups { get; } = [];
    /// <summary>His own numbers for the totals the page offers, by pseudo id (round 56, the totals' slider, PriceOptions.TotalValues).</summary>
    public Dictionary<string, double> TotalValues { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// A made item's item level box (Dillon 12-06 05:09: "Can you add a checkbox to the left of it to see if it even, like, maybe it's grayed out, and then
    /// if you check the checkbox, it even checks item level? ... Because sometimes you don't care"): true, its searches ask "item level at least" its
    /// level; false, its item level plays no part. Null for a copied or stash item, which has no such box (its searches have no item level filter, and
    /// its lines are judged at its own level, as before).
    /// </summary>
    public bool? ItemLevelTicked { get; set; }
    /// <summary>
    /// A copied or stash item's item level box (Dillon 12-12: "I can't set eye level on the items that I search"): true, its searches ask "item level at
    /// least" LevelAtLeast; false, none; null until he changes it, as it starts (ItemPricer.StartsWithLevel: on for gear searched as a normal item). The
    /// item's own level is never changed by it (its tiers are judged by that, as before). Null for a made item, whose box is ItemLevelTicked.
    /// </summary>
    public bool? LevelTicked { get; set; }
    /// <summary>The number he typed in that box; null, the item's own level.</summary>
    public int? LevelAtLeast { get; set; }
    /// <summary>
    /// The item's total boxes he changed on its page, by the trade site's filter name ("dps", "es" - ItemPricer.FigureFilters): a number, searched "at
    /// least" it as typed; null, a box he emptied, which asks nothing. A box he has not changed searches as before. Dillon 12-06: "I'm searching for like
    /// $700 DPS weapon sort of thing" / "I want to show me a helmet with crit chance and above 400 energy shield".
    /// </summary>
    public Dictionary<string, double?> FigureBoxes { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// True when this item's searches tick its silver-starred lines too (config/stars.json), false for its gold ones alone. Dillon 12-06 10:00: "a silver
    /// star, which is like, I'll call it like accurate search ... put in the settings a like always use accurate search, always use favorite search".
    /// Null until its first price, which sets it from Settings' "Price check default"; "Accurate search" on its page sets it true.
    /// CLAUDE-CHOICE(default-fixed-at-first-price): the setting is read when the item is first priced and the item keeps it | IMPLIES: changing the setting
    /// changes new checks only, never the ticks of an item already in the list.
    /// </summary>
    public bool? Accurate { get; set; }
    /// <summary>
    /// T56 (Dillon 12-07 15:48 UTC: "just to have a button to like to our search append a like not all of the gold star stats other than the ones that you've
    /// already selected"): true when this item's searches get the "not" group of the other gold lines for its class (ItemPricer.NotGroupFor).
    /// CLAUDE-CHOICE(not-toggle-per-item): the toggle is the item's own, off on every new check, as "Accurate search" is the item's own | IMPLIES: it is
    /// turned on for each item he wants it on; it is not saved, as the recent checks themselves are not kept past a restart.
    /// </summary>
    public bool NotOtherGold { get; set; }
    /// <summary>
    /// True when this item is priced as if each rune socket held a Greater Iron Rune (PriceOptions.IronRunes; Dillon 12-15 00:31 UTC: "Can you add a button
    /// to price check with full iron runes as well?" / "It just calculates it as though it had the greater iron runes in it in it.").
    /// CLAUDE-CHOICE(iron-runes-per-item): the item's own, off on every new check, as "Accurate search" is the item's own | IMPLIES: each item he wants it on
    /// is pressed once; its later searches keep it until he presses "Price without runes".
    /// </summary>
    public bool IronRunes { get; set; }
    /// <summary>How each copied line's tier was found (the game's, its range, its value, or not found), for the record of the check.</summary>
    public Dictionary<ItemMod, string> TierFrom { get; } = [];
    public bool TiersResolved { get; set; }
    public bool Busy { get; set; }
    /// <summary>
    /// True once he has pressed "Search again" (or "Accurate search", a one-more-price button, or asked the agent to price it) on this item: from then on
    /// it is searched even with nothing notable on it, by its base at the rarity and item level its page shows (PriceOptions.Pressed), and every line
    /// ticked on its page is searched, none left out when nothing is listed (pressed-keeps-lines; Dillon 12-13: "it keeps unselecting my mods when i
    /// press search why"). Dillon 12-12: "this
    /// wont search i created a magic search adn tehn switched to normal and now it wont search".
    /// </summary>
    public bool SearchPressed { get; set; }

    /// <summary>"copied" (Ctrl+C in the game), "stash" (clicked in a stash tab) or "new" (made with "New item").</summary>
    public string Source => Made ? "new" : Copied is null ? "stash" : "copied";
    /// <summary>
    /// The choices its next price is made with: his ticks and his base box. While he has not touched the base box, it is ticked when Settings' "This
    /// base only" is on (Dillon 12-06 03:26: "in the settings, we have to make it so that you can make it this base only on the actual price check, the
    /// default"); off, the catalogue decides as before.
    /// CLAUDE-CHOICE(base-only-default): the setting is read at each price, so changing it in Settings changes the next price of every item whose box he
    /// has not touched; a box he set keeps what he set.
    /// </summary>
    public PriceOptions OptionsWith(bool thisBaseOnly) => new(false, Added, Removed, MatchBase ?? (thisBaseOnly ? true : (bool?)null),
        Totals: Totals, MinItemLevel: ItemLevelTicked == true ? Item.ItemLevel : null, AnyItemLevel: ItemLevelTicked == false,
        Figures: FigureBoxes.Count > 0 ? new Dictionary<string, double?>(FigureBoxes, StringComparer.Ordinal) : null, Accurate: Accurate == true,
        NotOtherGold: NotOtherGold, TotalsOff: TotalsOff, Rarity: SearchRarity, Pressed: SearchPressed,
        ResOwn: ResOwn.Count > 0 ? new HashSet<string>(ResOwn, StringComparer.Ordinal) : null, IronRunes: IronRunes,
        Exact: Exact.Count > 0 ? new HashSet<string>(Exact, StringComparer.Ordinal) : null,
        TotalValues: TotalValues.Count > 0 ? new Dictionary<string, double>(TotalValues, StringComparer.Ordinal) : null, OneItem: true,
        Or: OrGroups.Count > 0 ? OrGroups.Select(g => new OrGroup([.. g.Keys], g.Ticked)).ToList() : null);

    /// <summary>What the page's undercut figure fades by when a new price comes (Theme.Motion.NumberChanged); the accurate price's is the entry itself.</summary>
    public object UndercutKey { get; } = new();

    public string Title => Item.Name.Length > 0 ? Item.Name : Item.TypeLine;
    /// <summary>"item level 79", or "any item level" for a made item whose item level he left unticked; "" for a unique made in New item (T31 / F7:
    /// its item level is not known and plays no part in its search).</summary>
    public string LevelText => MadeUnique ? "" : ItemLevelTicked == false ? "any item level" : $"item level {Item.ItemLevel}";
    /// <summary>A unique made in New item: priced as that unique, with no figures, item level or rolls of its own.</summary>
    public bool MadeUnique => Made && Item.Rarity == "Unique";
    public string Sub => $"{BaseText(Item.BaseType != Title)}{(LevelText.Length > 0 ? LevelText + "  ·  " : "")}{At:HH:mm:ss}{(Made ? "  ·  made here" : Copied is null ? "  ·  stash" : "")}";
    /// <summary>The base before the row's and the page's second line ("Voltaic Spear (new base)  ·  "), "" when not shown. R8 (the T1b review): a magic
    /// copy whose base was not found shows "base not recognised", never an empty name.</summary>
    public string BaseText(bool shown) =>
        !shown ? "" : Item.BaseType.Length == 0 ? "base not recognised  ·  " : Item.BaseType + (NewBase ? " (new base)" : "") + "  ·  ";
    public string Prices { get; private set; } = "pricing ...";

    // ---- The recent checks list's row in the approved look (design/mockups/01l: the item's picture in its rarity's ring, its name in that colour,
    // "Ancestral Tiara · ilvl 81 · 22:38", the price on a chip with the currency's orb) ----

    /// <summary>The item's rarity, for the row's colours (the page's CheckRarityText and CheckRaritySquare styles).</summary>
    public string Rarity => Item.Rarity;
    /// <summary>The name's first letter, in the row's square until the item's picture comes (and when the game's files have none).</summary>
    public string Letter => MonitorRow.LetterOf(Title);
    ImageSource? _picture;
    /// <summary>The item's picture from the game's files, null until it comes (MainWindow.CheckRow_Loaded asks for it).</summary>
    public ImageSource? Picture
    {
        get => _picture;
        set
        {
            _picture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
        }
    }
    /// <summary>
    /// The row's second line: its base (its rarity when the name is the base), the item level and the time - "Ancestral Tiara · ilvl 81 · 22:38".
    /// CLAUDE-CHOICE(row-sub-marks): a made item adds "· made here" and a stash item "· stash", as the row said before | IMPLIES: those rows are a
    /// word longer than 01l's.
    /// </summary>
    public string RowSub =>
        $"{(Item.BaseType.Length == 0 ? "base not recognised" : Item.BaseType != Title ? Item.BaseType + (NewBase ? " (new base)" : "") : Item.Rarity)}"
        + $"{(MadeUnique ? "" : ItemLevelTicked == false ? " · any ilvl" : $" · ilvl {Item.ItemLevel}")} · {At:HH:mm}{(Made ? " · made here" : Copied is null ? " · stash" : "")}";
    /// <summary>The row chip's text: the shown price's number ("2"), or a word when it has none ("pricing", "nothing notable", "error").</summary>
    public string ChipText { get; private set; } = "pricing";
    /// <summary>The shown price's currency word ("ex", "div", "chaos" - the page's orb and colour), "" when the chip holds a word.</summary>
    public string ChipWord { get; private set; } = "";
    /// <summary>
    /// The price the page shows large and the row's chip shows: of a "similar" check, the normalized one, else the tier floor's, else the "as is"
    /// one (the order the listings column takes them - ListingSource); else the first price run (a currency, unique, skipped or failed item).
    /// CLAUDE-CHOICE(shown-price-order): normalized first, as 01l shows it ("NORMALIZED · EACH LINE AT 90% OF YOURS") | IMPLIES: with as is and
    /// normalized both run, the chip and the large price are the normalized one; the others show smaller under it.
    /// </summary>
    public PriceResult? Shown => Primary is { Kind: "similar" }
        ? new[] { Normalized, Floor, AsIs }.FirstOrDefault(r => r is { Kind: "similar" }) ?? Primary
        : Primary;

    public void Show(Func<double?, string> format)
    {
        var first = Primary;
        // Each "similar" price that ran, in the page's order; shown side by side when they differ, as one price when they agree.
        var ran = new[] { (Name: "as is", Result: AsIs), (Name: "normalized", Result: Normalized), (Name: "tier floor", Result: Floor) }
            .Where(x => x.Result is { Kind: "similar" }).ToList();
        Prices = Busy ? "pricing ..."
            : first is null ? "-"
            : first.Kind is "skipped" ? (Made && !SearchPressed ? "not searched yet" : "nothing notable") // a made item never pressed, as its page says (round 38)
            : first.Kind is "error" ? "error: " + first.Detail
            : ran.Count > 1 && ran.Select(x => x.Result!.Ex).Distinct().Count() > 1 ? string.Join("  ·  ", ran.Select(x => $"{x.Name} {format(x.Result!.Ex)}"))
            : format(first.Ex);
        if (Dirty && !Busy) Prices += "  ·  changed: search again";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Prices)));
        // The row's chip: the shown price's number and its currency's word ("2" / "ex", split off Format's "2 ex"), else a word.
        // CLAUDE-CHOICE(chip-changed-marked): a changed item's chip reads "2 · changed" (the price as it was, then the word; "changed: search again" in
        // the row's tooltip), so a typed change shows in the row at once (review P-F3) | IMPLIES: a changed row's chip is a word longer.
        var shown = Shown;
        var text = Busy ? "pricing" : shown is { Kind: not ("error" or "skipped"), Ex: not null } ? format(shown.Ex) : "";
        var space = text.LastIndexOf(' ');
        (ChipText, ChipWord) = Busy ? ("pricing", "")
            : space > 0 ? (text[..space], text[(space + 1)..])
            : shown is null ? ("-", "")
            : shown.Kind is "skipped" ? (Made && !SearchPressed ? "not searched yet" : "nothing notable", "")
            : shown.Kind is "error" ? ("error", "")
            : (text.Length > 0 ? text : "-", "");
        if (Dirty && !Busy) ChipText += " · changed";
        foreach (var name in new[] { nameof(ChipText), nameof(ChipWord), nameof(Rarity), nameof(RowSub), nameof(Title), nameof(Letter) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        // A made item's rarity and item level change on its page, so its row's second line is read again too.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Sub)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>The price check: every item copied in the game is read, priced and added to the running list. Dillon 12-05 23:27: "Okay, let's go Control-C."</summary>
public partial class MainWindow
{
    readonly ObservableCollection<CheckEntry> _checks = [];
    string? _lastClip;
    DateTime _lastClipAt;

    [DllImport("user32.dll", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    const int WmClipboardUpdate = 0x031D;

    /// <summary>
    /// Weapon classes that cast rather than attack: no damage per second is shown for them (Dillon 12-06 01:15: "Wands is a bit different because they
    /// don't have like inherent DPS for them"). CLAUDE-CHOICE(spell-weapons): wands, staves and sceptres.
    /// </summary>
    static readonly HashSet<string> SpellWeaponClasses = new(StringComparer.OrdinalIgnoreCase) { "Wand", "Staff", "Sceptre" };

    protected override void OnSourceInitialized(EventArgs args)
    {
        base.OnSourceInitialized(args);
        CheckList.ItemsSource = _checks;
        // The listings column lays its cards out in as many columns as fit (CLAUDE-CHOICE(listings-grid)); a new width redraws it when that changes.
        CheckListings.SizeChanged += (_, a) =>
        {
            if (a.WidthChanged && ListingColumns(a.PreviousSize.Width) != ListingColumns(a.NewSize.Width) && CheckList.SelectedItem is CheckEntry shown)
                ShowCheckListings(shown);
        };
        // 01l's count beside "Recent checks" ("7 items").
        _checks.CollectionChanged += (_, _) => CheckCountText.Text = _checks.Count == 1 ? "1 item" : $"{_checks.Count} items";
        CheckPageScroll.SizeChanged += (_, _) => LayCheckPage();
        CheckSellersCheck(); // check runs only, with POE2PT_SELLERS_CLICK set (MainWindow.CheckSellers.cs)
        ExactLinesCheck(); // check runs only, with POE2PT_EXACT_CLICK set (MainWindow.ExactLines.cs)
        LoadCheckFixture(); // check runs only, with POE2PT_CHECK_FIXTURE set (CLAUDE-CHOICE(check-fixture), below)
        ComeForwardCheck(); // check runs only, with POE2PT_FRONT_CHECK set (MainWindow.ComeForward.cs)
        StartWaystoneOverlay(); // the button on the game's Waystones tab (Overlay/MainWindow.WaystoneOverlay.cs): its Settings box, and the watch unless TestMode
        StartCastleOverlay(); // the castle arrows over the Atlas (Overlay/MainWindow.CastleOverlay.cs): on when the Castle war page left them on; never in TestMode
        StartLogbookOverlay(); // round 118, the Logbook rumours over the Atlas (Overlay/MainWindow.LogbookOverlay.cs): its Settings box; in TestMode only its check
        StartAltOverlay(); // the Alt overlay (Overlay/MainWindow.AltOverlay.cs): its Settings box, and the overlay itself unless TestMode
        StartAgent(); // the agent (Agent/MainWindow.Agent.cs): its tool pipe, and the hot mic key unless TestMode
        StartChaosRoller(); // round 136, the chaos roller (MainWindow.ChaosRoller.cs): stopped when the app closes; in TestMode only its pictures (POE2PT_ROLLER_SHOT)
        if (TestMode) return; // a check run (--snapshot, --shot, --offscreen): no listening, so his own copy alone prices his Ctrl+C
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WndProc);
        // Windows tells the window whenever the clipboard changes; nothing is sent to the game.
        if (AddClipboardFormatListener(handle)) Closed += (_, _) => RemoveClipboardFormatListener(handle);
        else Log.Warn("The clipboard cannot be watched (Windows refused); copied items will not be priced.");
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate) Dispatcher.BeginInvoke(OnClipboardChanged);
        return IntPtr.Zero;
    }

    async void OnClipboardChanged()
    {
        if (PageReadCopied()) return; // a read of his Waystone page (MainWindow.WaystonePage.cs): the page is priced, not each copy
        if (AltOverlayCopied()) return; // the Alt overlay's own Ctrl+Alt+C (Overlay/AltOverlayMode.cs) is never priced: no trade search for it
        string? text = null;
        for (var attempt = 0; attempt < 3 && text is null; attempt++)
        {
            try
            {
                if (!global::System.Windows.Clipboard.ContainsText()) return;
                text = global::System.Windows.Clipboard.GetText();
            }
            catch (COMException) { await Task.Delay(40); } // another program holds the clipboard for a moment
            catch { return; }
        }
        if (text != null) await CopiedTextAsync(text);
    }

    /// <summary>
    /// One copied text. Dillon 12-05 23:27: "Like I don't want to see an error because I copy and pasted some random other text sort of thing. I don't
    /// care that it reads it, but I do care that it tries to look it up. Like it should not look up things that aren't." - text that is not a PoE2
    /// item is dropped here without a word and without a search.
    /// </summary>
    async Task CopiedTextAsync(string text)
    {
        if (!CopiedItemParser.LooksLikeItem(text)) return;
        // CLAUDE-CHOICE(copy-repeat): the same text again within 2 seconds is one copy (Windows can report a copy twice).
        if (text == _lastClip && DateTime.UtcNow - _lastClipAt < TimeSpan.FromSeconds(2)) return;
        _lastClip = text;
        _lastClipAt = DateTime.UtcNow;
        if (_e.Stats is null || _e.Names is null) return; // still starting
        if (CopiedItemParser.Parse(text) is not { } copied) return;
        // Round 96: while the Net worth card counts (Stash tabs page), a copy is a stack counted there - no price check, no search (MainWindow.NetWorth.cs).
        if (NetWorthCounting)
        {
            CountCopy(copied);
            return;
        }

        // Settings' "Merge identical lines" (Dillon 12-06 06:50), read at the copy: the item keeps the lines it was read with.
        var read = CopiedItemReader.ToTradeItem(copied, _e, _e.Settings.Pricing.MergeIdenticalLines);
        // Release day (Dillon 12-06 09:48: "if we're trying to price check an item ... with a base type you don't recognize ... I still want everything to
        // function"): something no list knows asks the trade site's lists again (Engine.RefreshTradeListsAsync - one request each, at most every 15
        // minutes) and the copy is read again with them; what is still new is written to learned-from-copies.json, before the price.
        // CLAUDE-CHOICE(no-learning-in-checks): a check run (TestMode) neither asks the site's lists again nor writes learned-from-copies.json | IMPLIES:
        // Claude's check runs leave his data folder's learned file and the site's request count as they were.
        var entry = new CheckEntry
        {
            Copied = copied, Item = read.Item, Unmatched = read.Unmatched, Parts = read.Parts, OwnItem = true, New = read.New,
            OtherText = read.OtherText,
        };
        RestoreTotals(entry); // res-total-follows-stars: his ticks on its totals, from an earlier copy of the same item
        _checks.Insert(0, entry);
        // CLAUDE-CHOICE(show-on-copy): a copied item opens the price check page with it shown.
        Pages.SelectedItem = PriceCheckPage;
        CheckList.SelectedItem = entry;
        ComeForward(); // Dillon 12-14: "Can you make it so that when I price check it comes to the front" (MainWindow.ComeForward.cs)
        // R7 (the T1b review): the copy shows at once - it waited for the refresh before, minutes on a struggling launch-day site - and is priced once,
        // when the lists are back or given up; a throw in this block is logged and the copy is still priced.
        if (read.New.Count > 0 && !TestMode)
        {
            entry.ReadingLists = entry.Busy = true;
            entry.Show(_e.Format);
            if (CheckList.SelectedItem == entry) ShowCheck(entry);
            try
            {
                // CLAUDE-CHOICE(list-refresh-timeout): each of the refresh's two requests is given up after 15 s (the guard's wait included) | IMPLIES: a
                // new item is priced at most about 30 s after the copy, with the lists the app already had when the site is slow.
                if (await _e.RefreshTradeListsAsync(string.Join("; ", read.New.Take(3).Select(n => $"{n.Kind} {n.Text}")), default, TimeSpan.FromSeconds(15)))
                {
                    read = CopiedItemReader.ToTradeItem(copied, _e, _e.Settings.Pricing.MergeIdenticalLines);
                    entry.Item = read.Item;
                    entry.Unmatched = read.Unmatched;
                    entry.Parts = read.Parts;
                    entry.New = read.New;
                    entry.OtherText = read.OtherText;
                }
                entry.Learned = _e.LearnFromCopy(copied, read);
            }
            catch (Exception ex)
            {
                Log.Error("price check", $"Reading the trade site's lists or recording what the copy taught failed ({ex.Message}); the copy is priced with the lists as they were.",
                    ex, ItemContext(entry));
            }
            finally
            {
                entry.ReadingLists = entry.Busy = false;
            }
        }
        await PriceEntryAsync(entry);
        Log.Info($"Price check: {entry.Title} (item level {entry.Item.ItemLevel}): {entry.Prices}");
    }

    /// <summary>
    /// An item clicked in a stash tab, priced like a copied one: a new entry at the top of the running list, selected, with the Price check page shown.
    /// Dillon 12-06 01:18: "I'd love if you clicked an item inside of your stash tab. It opens it up for price checking as well". The trade site names
    /// its lines' tiers, so nothing is resolved; its own listing is left out of its comparison by his account name (Settings).
    /// </summary>
    public async Task CheckTradeItemAsync(TradeItem item)
    {
        if (_e.Stats is null || _e.Names is null) return; // still starting
        var entry = new CheckEntry { Item = item };
        RestoreTotals(entry); // res-total-follows-stars: his ticks on its totals, from an earlier check of the same item
        _checks.Insert(0, entry);
        Pages.SelectedItem = PriceCheckPage;
        CheckList.SelectedItem = entry;
        await PriceEntryAsync(entry);
        Log.Info($"Price check (stash): {entry.Title} (item level {entry.Item.ItemLevel}): {entry.Prices}");
    }

    /// <summary>The prices settings.json's checkPrices lists, in the order a check runs them: tier floor, normalized, as is.
    /// CLAUDE-CHOICE(price-run-order): the tier floor first, as before, then normalized, then as is - the first one run says the item's kind (a
    /// currency, unique or skipped item is the same kind in all three), and the page shows them in its own order whatever the run order.
    /// CLAUDE-CHOICE(check-prices-empty): a list naming none of the three (empty, or only unknown names) runs the tier floor alone, as the first
    /// build did, so a check always has a price.</summary>
    static List<string> PricesToRun(IEnumerable<string>? listed)
    {
        var names = (listed ?? []).Select(x => x.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var run = new[] { "floor", "normalized", "asIs" }.Where(names.Contains).ToList();
        return run.Count > 0 ? run : ["floor"];
    }

    static PriceOptions OptionsFor(PriceOptions o, string price) => price switch
    {
        "asIs" => o with { AsIs = true, Normalized = false },
        "normalized" => o with { AsIs = false, Normalized = true },
        _ => o with { AsIs = false, Normalized = false },
    };

    /// <summary>The choices an item's next price is made with: its ticks, its base box, and Settings' "This base only" while the box is untouched.</summary>
    PriceOptions OptionsOf(CheckEntry entry)
    {
        var o = entry.OptionsWith(_e.Settings.Pricing.ThisBaseOnly);
        // A made item's own item level box asks nothing by itself: it is searched when he presses (SearchPressed), as before round 37.
        return entry.Made ? o : _e.Pricer.WithLevel(entry.Item, o, entry.LevelTicked, entry.LevelAtLeast);
    }

    static void SetPrice(CheckEntry entry, string price, PriceResult? result)
    {
        switch (price)
        {
            case "asIs": entry.AsIs = result; break;
            case "normalized": entry.Normalized = result; break;
            default: entry.Floor = result; break;
        }
    }

    async Task PriceEntryAsync(CheckEntry entry)
    {
        // A new check ticks the gold lines ("favourite search"), or gold and silver when Settings says accurate (CLAUDE-CHOICE(default-fixed-at-first-price)).
        entry.Accurate ??= _e.Settings.Pricing.AccurateByDefault;
        entry.Busy = true;
        entry.Show(_e.Format);
        if (CheckList.SelectedItem == entry) ShowCheck(entry);
        var prices = PricesToRun((_e.Settings.Pricing.CheckPrices ?? []).Concat(entry.ExtraPrices));
        try
        {
            // Fresh prices on every check (Dillon 12-05 21:26: "it just needs to reset each time").
            _e.Pricer.BeginRefresh();
            // Every copy: Ctrl+Alt+C lines by the game's tier or their range, plain Ctrl+C lines by their value (12-06: a plain copy got no tiers at all).
            if (entry.Copied is not null && !entry.TiersResolved)
            {
                await CopiedItemReader.ResolveTiersAsync(entry.Item, _e, CancellationToken.None, entry.TierFrom);
                entry.TiersResolved = true;
            }
            var o = OptionsOf(entry);
            entry.AsIs = entry.Normalized = entry.Floor = null;
            // Only the prices checkPrices lists; the others only when the first is a "similar" one (a skipped, currency or unique item has just one).
            PriceResult? first = null;
            foreach (var price in prices)
            {
                if (first is not null && first.Kind != "similar") break;
                var result = await _e.Pricer.PriceAsync(entry.Item, default, null, OptionsFor(o, price));
                SetPrice(entry, price, result);
                first ??= result;
            }
        }
        catch (Exception ex)
        {
            entry.AsIs = entry.Normalized = entry.Floor = null;
            SetPrice(entry, prices[0], new PriceResult("error", null, 0, ex.Message));
            Log.Error("price check", ex.Message, ex, ItemContext(entry));
        }
        entry.Busy = false;
        entry.Dirty = false; // priced as it now is, his added and changed lines with it
        entry.Show(_e.Format);
        RecordCheck(entry);
        if (CheckList.SelectedItem == entry) ShowCheck(entry);
    }

    /// <summary>
    /// One more price for one item, from its page (Dillon 12-06 02:30: "can we also put it on the item to do an additional search?"): one search, its
    /// card added beside the others, and kept for this item's "Search again". The prices already shown stay; a failed one shows its error on its card.
    /// </summary>
    async Task AddPriceAsync(CheckEntry entry, string price)
    {
        if (entry.Busy) return;
        entry.SearchPressed = true;
        entry.ExtraPrices.Add(price);
        // CLAUDE-CHOICE(extra-price-after-change): an item he changed since its price is priced again whole (every price, the added one with them),
        // so its prices never mix the item before and after his change.
        if (entry.Dirty)
        {
            await PriceEntryAsync(entry);
            return;
        }
        entry.Busy = true;
        entry.Show(_e.Format);
        if (CheckList.SelectedItem == entry) ShowCheck(entry);
        try
        {
            SetPrice(entry, price, await _e.Pricer.PriceAsync(entry.Item, default, null, OptionsFor(OptionsOf(entry), price)));
        }
        catch (Exception ex)
        {
            SetPrice(entry, price, new PriceResult("error", null, 0, ex.Message));
            Log.Error("price check, added price", ex.Message, ex, ItemContext(entry));
        }
        entry.Busy = false;
        entry.Show(_e.Format);
        RecordCheck(entry);
        if (CheckList.SelectedItem == entry) ShowCheck(entry);
        Log.Info($"Price check, {price} added: {entry.Title} (item level {entry.Item.ItemLevel}): {entry.Prices}");
    }

    /// <summary>The item, as an error's context in errors.jsonl.</summary>
    object ItemContext(CheckEntry entry) => new
    {
        name = entry.Item.Name,
        baseType = entry.Item.BaseType,
        itemLevel = entry.Item.ItemLevel,
        rarity = entry.Item.Rarity,
        source = entry.Source,
        copiedText = entry.Copied?.RawText,
    };

    /// <summary>
    /// A record of every price check in checks.jsonl, for finding what went wrong (Dillon 12-06 01:26-01:27: "It'd be great if like you haven't built out
    /// a log system to build out a log system as well." / "Can the log system more just so that you can track the errors that happen so that we can
    /// resolve them easier"): the item, every line (its game and app tier, used or left out and why), every search sent and the result.
    /// CLAUDE-CHOICE(record-copied-text): the copied text goes in the record too - the 12-06 wand Woe Bane could not be read again afterwards, as its
    /// text was not kept anywhere.
    /// </summary>
    void RecordCheck(CheckEntry entry)
    {
        try
        {
            var item = entry.Item;
            var report = _e.Pricer.Report(item, OptionsOf(entry), entry.Floor, entry.AsIs, entry.Normalized);
            var copiedMods = entry.CopiedMods;
            object? Result(PriceResult? r) => r is null ? null : new
            {
                kind = r.Kind, ex = r.Ex, undercut = r.Undercut, undercutOf = r.UndercutOf.Length > 0 ? r.UndercutOf : null, asGood = r.AsGood, listed = r.Listed, detail = r.Detail, used = r.Used, leftOut = r.LeftOut, thisBaseOnly = r.MatchBase,
                listings = r.Listings.Count,
            };
            IEnumerable<object> Searches(string price, PriceResult? r) => r is null ? [] : r.Searches.Select(s => (object)new
            {
                price, query = s.Query, id = s.Id, link = s.Link, totalListed = s.Total, fetched = s.Fetched, cached = s.Cached, error = s.Error,
            });
            Log.Record("checks.jsonl", new
            {
                time = DateTimeOffset.Now,
                item = new
                {
                    name = item.Name, baseType = item.BaseType, itemClass = _e.ClassOf(item) ?? entry.Copied?.ItemClass ?? "",
                    itemLevel = item.ItemLevel, rarity = item.Rarity, source = entry.Source, advancedCopy = entry.Copied?.IsAdvanced,
                    judge = _e.Settings.Judge, searchRarity = entry.SearchRarity, thisBaseOnlyBox = entry.MatchBase, thisBaseOnlySetting = _e.Settings.Pricing.ThisBaseOnly,
                    sellers = _e.Settings.Pricing.SellersForChecks,
                    ticked = entry.Added, unticked = entry.Removed,
                    // The totals he ticked (his 12-06 05:12 boxes) and a made item's item level box (his 05:09 checkbox; null for a copied or stash item).
                    totals = entry.Totals, totalsOff = entry.TotalsOff, itemLevelTicked = entry.ItemLevelTicked,
                    // Round 56: the lines and totals asked at their whole number ("Exact"), and his own numbers for totals.
                    exact = entry.Exact, totalValues = entry.TotalValues,
                    // Round 154: his OR groups, each its lines' tick keys and whether its box was ticked (an unticked group sent nothing).
                    orGroups = entry.OrGroups.Select(g => new { keys = g.Keys, ticked = g.Ticked }).ToList(),
                    // A copied or stash item's item level box (12-12): null until he changes it; the level its searches asked, null for none.
                    levelTicked = entry.LevelTicked, levelAtLeast = OptionsOf(entry).MinItemLevel,
                    // The total boxes he changed (his 12-06 DPS / energy shield boxes): filter name -> his number, null for a box he emptied.
                    figureBoxes = entry.FigureBoxes,
                    // True: its silver-starred lines were ticked too (accurate search); false: its gold ones alone (favourite search).
                    accurate = entry.Accurate,
                    // T56: its searches had the "not" group of the other gold lines.
                    notOtherGold = entry.NotOtherGold,
                    // Round 45: priced as if each rune socket held a Greater Iron Rune.
                    ironRunes = entry.IronRunes,
                    checkPrices = _e.Settings.Pricing.CheckPrices,
                },
                lines = report.Select((r, i) => new
                {
                    // appTier is the tier the line was judged by (ItemPricer.Report); gameTier is that part's, for a merged line.
                    text = r.Text, kind = r.Kind, gameTier = JudgedGameTier(entry, i, r.Tier, copiedMods), appTier = r.Tier,
                    tierFrom = i < item.Mods.Count ? entry.TierFrom.GetValueOrDefault(item.Mods[i]) : null,
                    used = r.Used, why = r.Why, only = r.Only.Length > 0 ? r.Only : null,
                    // The lines he added or changed on the page (Dillon 12-06 03:26: "players should be able to set them").
                    addedByYou = i < item.Mods.Count && item.Mods[i].ByYou ? true : (bool?)null,
                    changedFrom = i < item.Mods.Count ? entry.ChangedFrom.GetValueOrDefault(item.Mods[i]) : null,
                    // A line merged from two or more copied lines ("Merge identical lines", his 12-06 06:50): each part's text and the game's tier.
                    mergedFrom = entry.MergedAt(i)?.Select(p => new { text = p.Text, gameTier = p.Mod.GameTier, mod = p.Mod.ModName }),
                }),
                unmatched = entry.Unmatched,
                // Release day: what the copy had that no list knows, and the copy's text not read as its mods.
                newThings = entry.New.Count > 0 ? entry.New.Select(n => new { kind = n.Kind, text = n.Text, detail = n.Detail }) : null,
                learned = entry.Learned.Count > 0 ? entry.Learned : null,
                otherText = entry.OtherText.Count > 0 ? entry.OtherText : null,
                searches = Searches("tier floor", entry.Floor).Concat(Searches("normalized", entry.Normalized)).Concat(Searches("as is", entry.AsIs)),
                result = new { floor = Result(entry.Floor), normalized = Result(entry.Normalized), asIs = Result(entry.AsIs) },
                // CLAUDE-CHOICE(record-listings): the listings column as graded - each listing's price, group and every measure beside the item's with its
                // verdict - so a grouping can be checked afterwards (12-06: all ten of Woe Bane's were "better" and only the window showed why).
                listings = ListingSource(entry) is { Listings.Count: > 0 } shown
                    ? ListingGrades.Grade(shown, item, _e, OptionsOf(entry)).Select(g => (object)new
                    {
                        price = g.Listing.Price is { } p ? $"{p.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {p.Currency}" : null,
                        ex = g.Ex, group = g.Group, better = g.BetterCount, asGood = g.AsGoodCount, worse = g.WorseCount,
                        // T54: its gold-star lines beside the item's, the ones the item has no gold line of, and whether they alone put it in Better.
                        goldTheirs = g.GoldTheirs, goldYours = g.GoldYours, extraGold = g.ExtraGold, betterByGold = g.BetterByGold,
                        // Round 74: the gold-star and Exact lines it is below his tier on (gold-tier-miss).
                        belowYourTier = g.BelowYourTier.Count > 0 ? g.BelowYourTier : null,
                        // Its damage per second against the item's, in percent, when that puts it in its group (weapon-dps-decides).
                        dpsChange = g.DpsChange is { } change ? Math.Round(change, 1) : (double?)null,
                        rows = g.Rows.Select(r => new { measure = r.Measure.Name, theirs = r.Theirs, yours = r.Yours, verdict = r.Verdict, tierTheirs = r.TierTheirs, tierYours = r.TierYours }),
                    }).ToList()
                    : null,
                copiedText = entry.Copied?.RawText,
            });
        }
        catch (Exception ex)
        {
            Log.Error("price check record", ex.Message, ex, ItemContext(entry));
        }
    }

    void CheckList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (CheckList.SelectedItem is CheckEntry entry) ShowCheck(entry);
        else ClearCheckPage();
    }

    void ClearChecks_Click(object sender, RoutedEventArgs args)
    {
        _checks.Clear();
        ClearCheckPage();
    }

    /// <summary>The page's width below which the three cards do not fit side by side: their least widths and the two gaps (MainWindow.xaml).</summary>
    const double CheckWideMin = 300 + 24 + 420 + 24 + 420;

    /// <summary>
    /// The page laid out for its width (review P-F10: below about 1240 the listings card was cut off on the right, with no scrollbar - a window snapped
    /// to half of a 1920 screen).
    /// CLAUDE-CHOICE(check-narrow-stack): narrower than the three cards' least widths, the recent checks and the item stay side by side at the page's
    /// height and the listings card goes under them, as tall again, the page scrolling down to it | IMPLIES: on a half-screen window he scrolls (or wheels
    /// outside the cards' own lists) to see the listings; wide, the page is as before.
    /// </summary>
    void LayCheckPage()
    {
        var width = CheckPageScroll.ActualWidth;
        var height = CheckPageScroll.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var narrow = width < CheckWideMin;
        var cols = CheckPageGrid.ColumnDefinitions;
        var rows = CheckPageGrid.RowDefinitions;
        cols[3].Width = new GridLength(narrow ? 0 : 24);
        cols[4].MinWidth = narrow ? 0 : 420;
        cols[4].Width = narrow ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
        rows[0].Height = narrow ? new GridLength(height) : new GridLength(1, GridUnitType.Star);
        rows[1].Height = new GridLength(narrow ? height + 24 : 0);
        Grid.SetRow(CheckListingsCard, narrow ? 1 : 0);
        Grid.SetColumn(CheckListingsCard, narrow ? 0 : 4);
        Grid.SetColumnSpan(CheckListingsCard, narrow ? 3 : 1);
        CheckListingsCard.Margin = new Thickness(0, narrow ? 24 : 0, 0, 0);
        CheckPageGrid.Height = narrow ? height * 2 + 24 : double.NaN;
        CheckPageScroll.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (!narrow) CheckPageScroll.ScrollToTop();
    }

    /// <summary>The item card, its price block and the listings card emptied (no check chosen).</summary>
    void ClearCheckPage()
    {
        CheckDetail.Children.Clear();
        CheckPriceArea.Children.Clear();
        CheckListings.Children.Clear();
        CheckListingsCount.Text = "";
        CheckMeasuredText.Text = "";
    }

    void JudgeItemLevel_Click(object sender, RoutedEventArgs args) => SetJudge("itemlevel");
    void JudgeOpen_Click(object sender, RoutedEventArgs args) => SetJudge("open");

    void SetJudge(string mode)
    {
        if (_e.Settings.Judge == mode) return;
        _e.Settings.Judge = mode;
        _e.SaveSettings();
        ShowJudge();
        // N2 (CHK3): an item being priced, or waiting for the trade site's lists (R7), is not priced a second time - it is priced with the new judging
        // when its own pricing runs.
        if (CheckList.SelectedItem is CheckEntry { Busy: false, ReadingLists: false } entry) _ = PriceEntryAsync(entry);
    }

    /// <summary>The chosen button stands out in gold.</summary>
    void ShowJudge()
    {
        var itemLevel = _e.Settings.Judge == "itemlevel";
        foreach (var (button, on) in new[] { (JudgeItemLevelButton, itemLevel), (JudgeOpenButton, !itemLevel) })
        {
            button.BorderBrush = on ? Gold : (Brush)FindResource("Line");
            button.Foreground = on ? Gold : (Brush)FindResource("Muted");
            button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    /// <summary>
    /// res-total-follows-stars (fix pass 2): his hand ticks and unticks on an item's totals (CheckEntry.Totals / TotalsOff), by the item, so a re-copy of
    /// the same item keeps them (a re-run keeps them on the entry already).
    /// CLAUDE-CHOICE(hand-total-kept-by-item): kept while the app runs (not saved), by the item's rarity, name, base, item level and lines (kind and text,
    /// so its rolls), and set again on the next copy or stash check of that item | IMPLIES: a restart forgets them; another copy with exactly the same
    /// rolls takes them too; an item he changed on its page is another item until copied again.
    /// </summary>
    readonly Dictionary<string, (string[] On, string[] Off, Dictionary<string, double> Values, string[] Exact)> _handTotals = new(StringComparer.Ordinal);

    static string HandTotalsKey(TradeItem i) =>
        $"{i.Rarity}|{i.Name}|{i.BaseType}|{i.ItemLevel}|{string.Join("\n", i.Mods.Where(m => m.Kind != "pseudo").Select(m => m.Kind + ":" + m.Text))}";

    void RememberTotals(CheckEntry entry)
    {
        var key = HandTotalsKey(entry.Item);
        // Round 56: a total's own number and its "Exact" go with its tick.
        string[] exact = [.. entry.Exact.Where(k => k.StartsWith("pseudo_", StringComparison.Ordinal))];
        if (entry.Totals.Count == 0 && entry.TotalsOff.Count == 0 && entry.TotalValues.Count == 0 && exact.Length == 0) _handTotals.Remove(key);
        else _handTotals[key] = ([.. entry.Totals], [.. entry.TotalsOff], new Dictionary<string, double>(entry.TotalValues), exact);
    }

    void RestoreTotals(CheckEntry entry)
    {
        if (!_handTotals.TryGetValue(HandTotalsKey(entry.Item), out var kept)) return;
        entry.Totals.UnionWith(kept.On);
        entry.TotalsOff.UnionWith(kept.Off);
        foreach (var (id, value) in kept.Values) entry.TotalValues[id] = value;
        entry.Exact.UnionWith(kept.Exact);
    }

    /// <summary>
    /// The selected item in the approved look (design/mockups/01l, with 01m's add buttons): its picture, name and base with the search options beside
    /// them (This base only, one more price), its figures and its implicit / augments / anointment / corruption / granted skill cells, every line by side
    /// with a box - ticked exactly when its search used it (while it prices, or after he changed the item: when it will) - its tier, ✎ to change its
    /// value; then the price and its buttons at the card's foot, and the listings card.
    /// </summary>
    void ShowCheck(CheckEntry entry)
    {
        var d = CheckDetail.Children;
        // T166 (his pick A, 12-21 21:36 UTC): the lines as drawn now, so the draw below can slide in and light the new and changed ones and fold the
        // ones gone (Theme.Motion.RowsAfter at the end).
        var drawn = Theme.Motion.RowsBefore(CheckDetail, entry);
        d.Clear();
        PruneOrGroups(entry); // round 154: a group's lines no longer on the item leave it, before the search is planned from it
        _shownTicks = null;
        _ticksTouched = false;
        var item = entry.Item;
        var itemClass = _e.ClassOf(item);
        // CLAUDE-CHOICE(check-class-word): the class as the app names it ("Helmet", 01l's word), the copy's own ("Helmets") only when the app has none |
        // IMPLIES: a copied item's class line reads singular, as the stash and made items' do.
        var classText = itemClass ?? entry.Copied?.ItemClass ?? "";
        // CLAUDE-CHOICE(check-class-word-spaced): 1.0's class ids carry no space ("TowerShield", "CrestShield", "AssassinCoin"), so the shown word gets one
        // before each inner capital ("Tower Shield") | IMPLIES: "Body Armour" and "Targe" read as before; only the head's text changes, never the id.
        classText = System.Text.RegularExpressions.Regex.Replace(classText, "(?<=[a-z])(?=[A-Z])", " ");

        // The first price run says the item's kind, base and lines; any of the three can be missing (settings.json's checkPrices). An item he changed
        // since is shown as its next search will have it.
        var primary = entry.Primary;
        var priced = !entry.Busy && !entry.Dirty && primary is { Kind: not "error" };
        var options = OptionsOf(entry);
        var planned = _e.Pricer.Planned(item, options);
        // CLAUDE-CHOICE(page-shows-the-press): an item with nothing notable on it shows the search "Search again" will send - its base at the rarity, item level
        // and base box drawn - not an empty page (Dillon 12-12: "this wont search ... now it wont search") | IMPLIES: the rarity switch is lit, "This base
        // only" shows and a normal piece of gear's item level box is ticked before the first search; the price still says "Nothing notable" until he presses.
        var pressShown = false;
        if (planned.Kind == "skipped" && !entry.Busy && _e.Pricer.Planned(item, options with { Pressed = true }) is { Kind: "similar" } onPress)
            (options, planned, pressShown) = (options with { Pressed = true }, onPress, true);
        var kind = priced && primary != null && !pressShown ? primary.Kind : planned.Kind;
        var searched = priced && !pressShown; // the ticks and totals of a search that ran, else of the next one
        // His stars, one button before each modifier line's box (config/stars.json; Dillon 12-06 10:00: "I wonder if we could do like a star system next
        // to the modifiers"), on an item compared by its lines - a unique (compared by unique-lines.json) and a currency item have none.
        // CLAUDE-CHOICE(no-stars-on-uniques): no star buttons on a unique's or a currency item's page, as no star changes their search | IMPLIES: a unique's
        // lines are starred on a rare of the same class, or in the affix picker.
        var showStars = kind is "similar" or "skipped";
        string? starClass = null;
        IReadOnlyDictionary<string, string> stars = new Dictionary<string, string>();
        if (showStars) (starClass, stars) = _e.Pricer.StarsOn(item, options);

        // 01l's head: the picture, the name, the base and "Helmet · Rare · copied 22:37"; beside them "This base only", one more price, and the note.
        d.Add(CheckItemHead(entry, classText, kind, searched, primary, planned, itemClass, showStars, out var headOptions));

        if (entry.Copied is { IsAdvanced: false } && WaystoneStats.TierOf(item) is null) // round 60: a Waystone is not priced by its lines' tiers
            d.Add(Note("Copied with Ctrl+C, so the game gave no tiers: each line's tier was looked up by its value. Ctrl+Alt+C gives the game's own tiers and tells a hybrid line apart from a pure one."));
        // R7: while the trade site's lists are being read for this copy, it says so; it is priced once they are back (or given up).
        if (entry.ReadingLists)
            d.Add(Note("Something in this copy is new to the app: the trade site's lists are being read again (up to about 30 s); it is priced once they are back."));
        // Release day: one note for everything new to the app - each thing, what was looked at and what had it - in place of the unmatched lines' note.
        if (entry.New.Count > 0)
            d.Add(Note("New to the app: " + string.Join("; ", entry.New.Select(n => $"{n.Kind} \"{n.Text}\" ({n.Detail})"))
                       + (entry.Learned.Count > 0 ? $" - recorded in {System.IO.Path.GetFileName(PoE2PriceTool.Data.LearnedItems.FilePath)}." : ".")));
        else if (entry.Unmatched.Count > 0)
            d.Add(Note("Not found among the trade site's stats, so left out: " + string.Join("; ", entry.Unmatched)));
        if (entry.OtherText.Count > 0)
            d.Add(Note("Other text in the copy, not read as its lines: " + string.Join("; ", entry.OtherText)));
        if (entry.Dirty && !entry.Busy)
            d.Add(Note("You changed this item after its price: the prices and listings below are of the item before. The ticks show what \"Search again\" will search."));
        // Round 101: a switched base says what it was, and what of the old base could not come along (switch-base-figures).
        if (entry.SwitchedFrom is { } switchedFrom)
            d.Add(Note((switchedFrom.Equals(item.BaseType, StringComparison.OrdinalIgnoreCase) ? $"Switched back to {switchedFrom}: its modifiers kept, its implicit the base's"
                           : $"Switched from {switchedFrom}: its modifiers kept, its implicit the new base's")
                       + (entry.FiguresDropped is { } dropped ? $". Its {dropped} were dropped at the switch (a base's own numbers are not in the game data the app reads), so they are not shown or searched - its lines are. Copy it again in the game to bring them back."
                           : item.Pdps is not null || item.Edps is not null ? $"; its damage worked out for {item.BaseType}." : ".")));
        // A made item's rarity and item level stay changeable on its page (Dillon 12-06 05:09: "it'd be great if like what you select there also becomes
        // selectable settings when you have the page up for it. So like here I selected rare, but it'd be great if I could also configure it to be rare.").
        if (entry.Made) AddMadeItemControls(d, entry);

        // Every line, with a box: ticked exactly when the search used it (Dillon 12-06 01:18: "you need to check the boxes that you included with them ...
        // you do want to check the boxes that are actually being used here"); while it prices, or after he changed the item, the lines it will search.
        // CLAUDE-CHOICE(ticks-two-searches): with more than one price (as is, normalized, tier floor) a line any search used is ticked, and the line
        // says which searches when only some did.
        var ticked = searched
            ? new[] { entry.Floor, entry.Normalized, entry.AsIs }.Where(r => r is not null).SelectMany(r => r!.Used).ToHashSet()
            : planned.Keys.ToHashSet();
        // What the search would use with none of his line ticks - his totals and item level box kept, as they decide which lines a total searches.
        var defaults = _e.Pricer.Planned(item, options with { Add = null, Remove = null }).Keys.ToHashSet();
        var report = priced ? _e.Pricer.Report(item, options, entry.Floor, entry.AsIs, entry.Normalized) : null;
        var scope = itemClass != null ? _e.TierScope(itemClass) : null;
        var copiedMods = entry.CopiedMods;
        var starButtons = new List<(string Key, Button Button)>();
        var boxes = new List<(string Key, CheckBox Box)>();
        void Same(string key, bool on)
        {
            _ticksTouched = true;
            foreach (var (k, b) in boxes)
                if (k == key && b.IsChecked != on) b.IsChecked = on; // two lines of one stat are one line in the search
        }
        // The ticks as they stand become the next search's lines: a line ticked that the catalogue would not search is added, one unticked that it
        // would is left out. "Search again" does this; so does a change to the item's lines, when he has moved a box (so a change never loses his ticks).
        // CLAUDE-CHOICE(normal-holds-ticks): while the rarity switch says Normal, the modifiers' boxes are off and greyed (a normal item has none), and what he
        // had ticked or unticked is kept | IMPLIES: back on Magic or Rare, his ticks are as he left them.
        var asNormal = ItemPricer.AsNormal(item, options);
        var held = new HashSet<string>();
        void Commit()
        {
            var wanted = boxes.Where(x => x.Box.IsChecked == true).Select(x => x.Key).ToHashSet();
            entry.Added.RemoveWhere(key => !held.Contains(key));
            entry.Removed.RemoveWhere(key => !held.Contains(key));
            foreach (var key in boxes.Select(x => x.Key).Distinct())
            {
                if (held.Contains(key)) continue;
                if (wanted.Contains(key) && !defaults.Contains(key)) entry.Added.Add(key);
                if (!wanted.Contains(key) && defaults.Contains(key)) entry.Removed.Add(key);
            }
        }
        _shownTicks = (entry, new Action(Commit));
        // T81 fix pass F3: a resistance total and its lines are one choice on screen. A resistance line's box or a total's box changes the totals he
        // ticked (entry.Totals) or unticked (entry.TotalsOff); then the page is drawn again from the search it now makes, so every box shows that search.
        // res-total-follows-stars (fix pass 2): the search part of a resistance total is used by the total's own key, so a resistance line's box shows
        // unticked while its total is searched in its place (the line says so); since 12-13 (res-line-own) ticking a line searches it on its own beside the
        // total, and only the total's box moves the total.
        // CLAUDE-CHOICE(res-tick-redraws): a resistance tick marks the item changed ("changed: search again") and redraws the page at once, as a line he
        // changes with its pencil does | IMPLIES: the ticks always show the next search; the price shown stays the one before until "Search again".
        var resOffers = kind is "similar" or "skipped" ? _e.Pricer.TotalsOn(item, options).Where(x => x.Resistance).ToList() : [];
        var resPending = false;
        void SetResistance(IEnumerable<ItemPricer.TotalOffer> rows, bool on)
        {
            var list = rows.ToList();
            if (list.Count == 0 || resPending) return;
            resPending = true; // one change per click: the same-stat boxes Same moves with it fire too
            Dispatcher.BeginInvoke(() =>
            {
                Commit();
                foreach (var row in list)
                {
                    if (on)
                    {
                        entry.TotalsOff.Remove(row.Id);
                        entry.Totals.Add(row.Id);
                        foreach (var key in row.Keys) entry.Removed.Remove(key);
                    }
                    else
                    {
                        entry.Totals.Remove(row.Id);
                        entry.TotalsOff.Add(row.Id);
                    }
                }
                Log.Info($"Price check, pseudo total {(on ? "ticked" : "unticked")}: {entry.Title}: {string.Join(", ", list.Select(r => r.Text))}");
                RememberTotals(entry);
                MarkChanged(entry);
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
        // res-line-own: a resistance line's box makes it a search line of its own (ticked), or folds it back into its total (unticked).
        void SetOwnLine(string key, bool on)
        {
            if (resPending) return;
            resPending = true;
            Dispatcher.BeginInvoke(() =>
            {
                Commit();
                // Unticked, the line is neither his nor left out: the first price's fold into its total comes back.
                entry.Removed.Remove(key);
                if (on) entry.ResOwn.Add(key);
                else { entry.ResOwn.Remove(key); entry.Added.Remove(key); }
                Log.Info($"Price check, resistance line {(on ? "searched on its own" : "folded back into its total")}: {entry.Title}");
                MarkChanged(entry);
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
        // The totals the shown search asked (its measures' pseudo ids): the searches that ran, or the next one while it prices or after a change.
        var askedTotals = (searched ? new[] { entry.Floor, entry.Normalized, entry.AsIs }.Where(r => r is not null).SelectMany(r => r!.Measures) : planned.Measures)
            .Select(m => m.Pseudo).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
        // "Accurate search" (Dillon 12-06 10:00: "have a little button that's like accurate search", MainWindow.Stars.cs) with the head's search options.
        // CLAUDE-CHOICE(accurate-in-head): a chip under "This base only" (01l has no place for it; beside "Search again" the foot's buttons took two
        // rows) | IMPLIES: it sits with the other options that search at once ("+ Lowest-roll price").
        if (showStars)
        {
            var accurate = AccurateSearchButton(entry, stars, Commit);
            accurate.Height = 28;
            accurate.MinHeight = 0;
            accurate.Padding = new Thickness(12, 0, 12, 0);
            accurate.Margin = new Thickness(0, 0, 0, 6);
            accurate.FontSize = 11;
            accurate.FontWeight = FontWeights.SemiBold;
            accurate.HorizontalAlignment = HorizontalAlignment.Right;
            accurate.Content = "★ Accurate search";
            headOptions.Children.Insert(Math.Max(0, headOptions.Children.Count - 1), accurate);
        }
        // Round 45 (Dillon 12-15 00:31 UTC: "Can you add a button to price check with full iron runes as well?"), under "Accurate search", on an item
        // with rune sockets and a figure the runes raise (RuneAdjust.IronRunesChange); pressed again, it prices it without runes, as before.
        if (showStars && RuneAdjust.IronRunesChange(item))
        {
            var iron = IronRunesButton(entry, Commit);
            iron.Height = 28;
            iron.MinHeight = 0;
            iron.Padding = new Thickness(12, 0, 12, 0);
            iron.Margin = new Thickness(0, 0, 0, 6);
            iron.FontSize = 11;
            iron.FontWeight = FontWeights.SemiBold;
            iron.HorizontalAlignment = HorizontalAlignment.Right;
            headOptions.Children.Insert(Math.Max(0, headOptions.Children.Count - 1), iron);
        }
        // Round 46's "Create base" was here; since round 49 it is "Send to crafting bases" in the price's button row (ShowCheckPrice), which stays in view.
        // One line: [star] [box] its text in the modifier colour with a short note after it, its tier chip, ✎ and ✕ - a row of a section box (01l), or
        // a smaller one in the item box's cells (compact: an implicit, augment, anointment or corruption line).
        // Round 154: a line in an OR group is drawn in its group, and the group in the place of its first line (the line it was made from); the group's
        // other lines are not drawn again where they would be.
        var drawnGroups = new HashSet<OrLines>();
        void AddLine(int i, UIElementCollection into, bool compact)
        {
            var mod = item.Mods[i];
            if (mod.StatId is null || OrGroupOf(entry, NotableMatcher.TickKey(mod)) is not { } group)
            {
                AddLineRow(i, into, compact, null);
                return;
            }
            if (NotableMatcher.TickKey(mod) == group.Keys[0] && drawnGroups.Add(group)) AddOrGroup(group, into);
        }
        // Round 154: an OR group in its line's place. Dillon 01-02 (round 154): "So then it basically like maybe the line becomes OR, and then it puts the
        // current one as like a sort of indented one to it. Maybe we change the color on it as well. And then you can keep adding more ORs for it."
        // Its head: its own box, "OR - any one of these" and ✕ (break it up); its lines indented, each with ✎, its menu and ✕; "+ Or another line" at
        // its foot. The outer border is the section's row (FinishRows draws its divider), the inner one the group's rail.
        // CLAUDE-CHOICE(or-group-colour): the theme's AccentViolet for the rail down the group's left (3 px) and its head's words, on the Glass fill; its
        // "+ Or another line" in AccentIndigo | IMPLIES: no new colour in Tokens.xaml; violet is also the Cultivated chip's colour.
        // CLAUDE-CHOICE(or-head-words): "OR - any one of these", then "n lines · a listing needs at least one, each at its own number" in the faint note |
        // IMPLIES: the head names the count group's rule in words.
        void AddOrGroup(OrLines group, UIElementCollection into)
        {
            var members = Enumerable.Range(0, item.Mods.Count)
                .Where(k => item.Mods[k].StatId != null && group.Keys.Contains(NotableMatcher.TickKey(item.Mods[k])))
                .OrderBy(k => group.Keys.IndexOf(NotableMatcher.TickKey(item.Mods[k]))).ToList();
            var violet = CheckBrush("AccentViolet");
            var panel = new StackPanel();
            var head = new DockPanel();
            var groupBox = new CheckBox
            {
                IsChecked = group.Ticked, IsEnabled = !entry.Busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                ToolTip = "Ticked: \"Search again\" asks for a listing with any one of these lines. Unticked: the group is left out of the search.",
            };
            groupBox.Checked += (_, _) => SetOrTicked(entry, group, true);
            groupBox.Unchecked += (_, _) => SetOrTicked(entry, group, false);
            DockPanel.SetDock(groupBox, Dock.Left);
            head.Children.Add(groupBox);
            var breakUp = SmallLineButton(entry, "✕", "Break the OR group up: its lines go back to being plain lines where they were, ticked as the group is.");
            breakUp.Click += (_, _) => BreakOrGroup(entry, group);
            DockPanel.SetDock(breakUp, Dock.Right);
            head.Children.Add(breakUp);
            var words = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5 };
            words.Inlines.Add(new System.Windows.Documents.Run("OR - any one of these") { Foreground = violet, FontWeight = FontWeights.SemiBold });
            words.Inlines.Add(new System.Windows.Documents.Run($"  {members.Count} {(members.Count == 1 ? "line" : "lines")} · a listing needs at least one, each at its own number")
                { FontSize = 11, Foreground = CheckBrush("OnSurfaceFaint") });
            head.Children.Add(words);
            panel.Children.Add(head);
            // CLAUDE-CHOICE(or-unticked-dims): an unticked group's lines are dimmed as an unticked line is (60%) | IMPLIES: the head stays at full strength.
            var lines = new StackPanel { Margin = new Thickness(OrIndent, 2, 0, 0), Opacity = group.Ticked ? 1 : 0.6 };
            foreach (var k in members) AddLineRow(k, lines.Children, false, group);
            panel.Children.Add(lines);
            var more = new Button
            {
                Content = new TextBlock { Text = "+ Or another line", FontSize = 12.5, Foreground = CheckBrush("AccentIndigo") }, Height = 26, MinHeight = 0,
                Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(OrIndent, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !entry.Busy,
                ToolTip = "Pick another line (a prefix or a suffix) to go in this OR group: it goes on the item as a line added by you, in the group.",
            };
            more.Click += (_, _) => OpenOrPicker(entry, group);
            panel.Children.Add(more);
            var rail = new Border
            {
                Child = panel, BorderBrush = violet, BorderThickness = new Thickness(3, 0, 0, 0), Background = CheckBrush("Glass"),
                CornerRadius = new CornerRadius(0, 6, 6, 0), Padding = new Thickness(10, 6, 6, 6),
            };
            var holder = new Border { Child = rail, Padding = new Thickness(10, 4, 10, 4), Tag = "check-line" };
            Theme.Motion.SetRowKey(holder, "or|" + group.Keys[0]);
            Theme.Motion.SetRowLook(holder, string.Join("|", group.Keys) + "|" + group.Ticked);
            into.Add(holder);
        }
        // One line: [star] [box] its text in the modifier colour with a short note after it, its tier chip, its menu, ✎ and ✕ (AddLine's words above);
        // in an OR group (group), no star and no box - the group's box ticks it - and its menu's OR choice takes it out.
        // CLAUDE-CHOICE(or-line-no-box): a line in a group has neither its own box nor its star | IMPLIES: the group's box decides; he takes a line out (its
        // menu) to tick it alone, and its silver or gold star shows again once it is out.
        void AddLineRow(int i, UIElementCollection into, bool compact, OrLines? group)
        {
            var mod = item.Mods[i];
            if (group is null && BondedHidden(mod, ticked)) return; // T83: a bonded line hidden unless Settings shows them (MainWindow.Bonded.cs)
            var copiedMod = i < copiedMods.Count ? copiedMods[i] : null;
            var line = report != null && i < report.Count ? report[i] : null;
            var affix = mod.Kind is "explicit" or "fractured" or "desecrated" or "crafted";
            // An affix line of two or more mods (a merged copied line, or a listing's line the site merged) shows each mod's tier: "T2 + T4"; a merged
            // line that is not an affix (runes, implicits) shows none.
            var tier = !affix ? (mod.Tiers.Count == 1 && mod.Tiers[0].Number > 0 ? $"T{mod.Tiers[0].Number}" : "")
                : mod.Tiers.Count > 1 ? string.Join(" + ", mod.Tiers.Select(t => t.Number > 0 ? $"T{t.Number}" : "tier ?"))
                : mod.Tiers.Count > 0 && mod.Tiers[0].Number > 0 ? $"T{mod.Tiers[0].Number}" : "tier ?";
            var waystone = WaystoneStats.TierOf(item) is not null; // round 60: no tier is asked of a Waystone's lines, so none is said to be missing
            if (waystone && tier == "tier ?") tier = "";
            // A line he changed is no longer the copied one, so the game's tier is not shown on it (the record keeps it).
            var merged = entry.ChangedFrom.ContainsKey(mod) ? null : entry.MergedAt(i);
            var game = merged != null
                ? merged.All(p => p.Mod.GameTier is null) ? "" : "game's " + string.Join(" + ", merged.Select(p => p.Mod.GameTier is { } pg ? $"Tier {pg}" : "no tier"))
                : copiedMod?.GameTier is { } g && !entry.ChangedFrom.ContainsKey(mod) ? $"game's Tier {g}" : "";
            // A merged line says it is two lines added, and which part is a hybrid's (Dillon 12-06 06:50: "I see this as like 96% spell damage").
            var parts = merged != null ? $"{merged.Count} lines added: {MergedParts(item, mod, merged)}" : "";
            // A made item with its item level unticked is judged as if any tier could roll (CLAUDE-CHOICE(unticked-level-judging), ItemPricer.Match).
            var anyLevel = entry.ItemLevelTicked == false;
            var best = !waystone && _e.Settings.Judge == "itemlevel" && scope != null && affix && mod.StatId != null
                ? _e.BestAllowed(item.BaseType, mod.StatKey, anyLevel ? 100 : item.ItemLevel) is { } b
                    ? anyLevel ? $"best at any item level: T{b}" : $"best at item level {item.ItemLevel}: T{b}"
                    : "best at this item level not known"
                : "";
            // Prefix or suffix: the advanced copy's word, else the tier's P or S (a trade listing's, or a line he added).
            var side = copiedMod?.Generation is { Length: > 0 } gen ? gen : SideOf(mod) switch { "P" => "prefix", "S" => "suffix", _ => "" };
            var yours = mod.ByYou ? "added by you" : entry.ChangedFrom.TryGetValue(mod, out var was) ? $"changed by you (was \"{was}\")" : "";
            // CLAUDE-CHOICE(why-on-page): an affix line the search left out says why (as the record does); a line only some of the searches used says which.
            var why = line is null || !affix ? "" : !line.Used ? line.Why : line.Only;
            var info = string.Join("  ·  ", new[] { tier, side, game, parts, mod.Kind is "explicit" ? "" : mod.Kind, yours, best, why }.Where(x => x.Length > 0));
            // CLAUDE-CHOICE(line-note-short): 01l's faint note after the line ("needs T2 or better") holds why it was left out or which searches used it,
            // "added by you" / "changed by you", a merged line's parts and, judging by item level, the best tier it allows; the side, the game's tier and
            // the rest of the line's facts are in its tooltip (the hover) | IMPLIES: the game's tier shows on hover only (the chip shows the app's tier).
            // "T3 (needs T2 or better)" reads "needs T2 or better" beside the T3 chip.
            var whyShort = System.Text.RegularExpressions.Regex.Match(why, @"^T\d+ \((.+)\)$") is { Success: true } wm ? wm.Groups[1].Value : why;
            var note = string.Join(" · ", new[] { whyShort, yours, parts, best }.Where(x => x.Length > 0));
            var row = new DockPanel();
            var holder = new Border
            {
                Child = row, Padding = compact ? new Thickness(0, 1, 0, 1) : group is not null ? new Thickness(0, 3, 0, 3) : new Thickness(14, 4, 10, 4), Tag = "check-line",
            };
            // T166: the line's key across draws (its tick key; a line with no stat by its words without numbers) and what it says (a changed value or
            // "changed by you" lights it).
            Theme.Motion.SetRowKey(holder, $"line|{mod.Kind}|" + (mod.StatId != null ? NotableMatcher.TickKey(mod) : System.Text.RegularExpressions.Regex.Replace(mod.Text, @"\d+(\.\d+)?", "#")));
            Theme.Motion.SetRowLook(holder, mod.Text + "|" + yours);
            // The line's star before its box (MainWindow.Stars.cs); a line that cannot have one keeps the star's room, so the boxes stay in a column.
            if (showStars && group is null)
            {
                if (LineStar(entry, starClass, stars, mod, starButtons) is { } star) row.Children.Add(star);
                else if (!compact) row.Children.Add(new Border { Width = StarWidth });
            }
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = compact ? 12 : 13.5, ToolTip = info.Length > 0 ? info : null };
            // 6b: a copied line of two numbers ("Adds 20 to 35 ...") shows each number's own range, from the copy (its one copied line, unchanged).
            var copiedRanges = !entry.ChangedFrom.ContainsKey(mod) && i < entry.Parts.Count && entry.Parts[i].Count == 1 ? entry.Parts[i][0].Line.Ranges : null;
            text.Inlines.Add(new System.Windows.Documents.Run(RangedText(mod, copiedRanges)) { Foreground = mod.Kind == "pseudo" ? TextColour() : CheckBrush("Mod") });
            if (note.Length > 0) text.Inlines.Add(new System.Windows.Documents.Run("  " + note) { FontSize = 11, Foreground = CheckBrush("OnSurfaceFaint") });
            // A search term he added (a total) keeps its box whether or not it is ticked, as an affix line does, so he can tick it back.
            // His augment's or corruption's line has a box of its own key (NotableMatcher.TickKey: its own id), apart from an explicit line of its stat.
            CheckBox? box = null;
            // T58 (Dillon 12-07 16:0x UTC: "i was testing with the vile robe which is corrupted and then it showed me items that do not have that corruption"):
            // the item's own corruption and augment lines get a box too (NotableMatcher.IsOwnKindLine), ticked when its search holds them; round 153, its
            // granted skill's line too (drawn in the Granted skill cell, unticked until he ticks it).
            // 6a / 6c: a unique's implicit lines too (NotableMatcher.UniqueImplicit, CLAUDE-CHOICE(unique-implicit-box)) - unticked unless its search uses it,
            // and a key line he unticked keeps its box, so Commit keeps it out of the next "Search again".
            if (group is null && mod.StatId != null && (affix || mod.Kind == "pseudo" || NotableMatcher.IsOwnKindLine(mod) || (item.Rarity == "Unique" && mod.Kind == "implicit")
                                       || ticked.Contains(NotableMatcher.TickKey(mod))))
            {
                var key = NotableMatcher.TickKey(mod);
                box = new CheckBox
                {
                    IsChecked = ticked.Contains(key), IsEnabled = !entry.Busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                };
                if (asNormal && !ticked.Contains(key) && mod.Kind != "pseudo" && !NotableMatcher.IsOwnKindLine(mod))
                {
                    held.Add(key);
                    box.IsEnabled = false;
                    box.ToolTip = "The search is set to normal items, which have no modifiers. Set the rarity switch to Magic, Rare or Any to search by this line.";
                    ToolTipService.SetShowOnDisabled(box, true);
                }
                box.Checked += (_, _) => Same(key, true);
                box.Unchecked += (_, _) => Same(key, false);
                // F3, changed 12-13 (res-line-own): a resistance line's box (not its augment's or corruption's own line) searches the line itself.
                // res-line-own (12-13): the line itself, no longer its totals - the total's own box moves the total.
                if (!NotableMatcher.IsOwnKindLine(mod) && resOffers.Any(r => r.Keys.Contains(key)))
                {
                    box.Checked += (_, _) => SetOwnLine(key, true);
                    box.Unchecked += (_, _) => SetOwnLine(key, false);
                }
                boxes.Add((key, box));
                DockPanel.SetDock(box, Dock.Left);
                row.Children.Add(box);
            }
            else if (!compact && group is null) row.Children.Add(new Border { Width = 26 });
            // His change to a line (Dillon 12-06 03:26: "players should be able to set them"): ✎ on any line with a number, ✕ on a line he added.
            foreach (var button in LineButtons(entry, mod, holder))
            {
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            // Round 56 (Dillon 12-16: "maybe on the right, we can put like a little exact button by the pencil"), on a line the search can ask a number of.
            // Round 154 (Dillon 01-02: "So like exact and OR are like under a separate menu that we can save some space."): the line's menu holds Exact
            // and the OR choices (LineMenuButton, MainWindow.ExactLines.cs), on every line with a box and on each line of an OR group; the word "Exact"
            // shows beside the tier chip while it is on (exact-mark).
            // CLAUDE-CHOICE(menu-on-boxed-lines): a line with a box but no number (a granted skill's, a rune's with no roll) gets the menu too, its Exact
            // off | IMPLIES: such a line can go in an OR group; before, it had no Exact chip at all.
            // A line in a group has no box of its own: a box that is always ticked stands in for it, so Exact reads and works as on a ticked line.
            var menuBox = box ?? (group is not null ? new CheckBox { IsChecked = true } : null);
            if (menuBox != null)
            {
                var exactKey = NotableMatcher.TickKey(mod);
                var resistance = group is null && !NotableMatcher.IsOwnKindLine(mod) && resOffers.Any(r => r.Keys.Contains(exactKey));
                void ExactChanged(bool tickedNow)
                {
                    if (tickedNow && resistance) return; // its box's own change (SetOwnLine) keeps the ticks and draws the page again
                    Commit(); // the ticks as they stand, as "Search again" takes them
                    MarkChanged(entry);
                }
                double? exactNumber = mod.Value is not null ? ExactNumber(item, mod) : null;
                var orWhy = OrWhy(mod);
                var menu = LineMenuButton(entry, exactKey, exactNumber, menuBox, ExactChanged, group, orWhy);
                DockPanel.SetDock(menu, Dock.Right);
                row.Children.Add(menu);
                var exactMark = ExactMark(entry, exactKey, menuBox);
                DockPanel.SetDock(exactMark, Dock.Right);
                row.Children.Add(exactMark);
                if (TestMode && _orMenuLaid == exactKey) LayMenuOpen(holder, LineMenuContent(entry, exactKey, exactNumber, menuBox, ExactChanged, group, orWhy));
            }
            // The tier on its chip (01l: "T3"); a crafted line with no tier says "Crafted" in the crafted colour; a unique's lines have no tiers, so no chip.
            // A cultivated line (the Vaal Cultivation Orb's, Dillon 12-21 08:35 UTC) says so on its chip, in place of a tier.
            // CLAUDE-CHOICE(cultivated-chip-violet): "Cultivated" in the theme's violet accent | IMPLIES: no new colour is added to Tokens.xaml.
            var chipText = mod.Cultivated ? "Cultivated" : tier.Length > 0 && tier != "tier ?" ? tier : mod.Kind == "crafted" ? "Crafted" : item.Rarity == "Unique" ? "" : tier;
            if (chipText.Length > 0)
            {
                var chip = CheckChip(chipText, mod.Cultivated ? CheckBrush("AccentViolet") : mod.Kind == "crafted" && chipText == "Crafted" ? CheckBrush("AccentTeal") : TextColour(), 11);
                chip.Margin = new Thickness(8, 0, 4, 0);
                chip.ToolTip = info.Length > 0 ? info : null;
                DockPanel.SetDock(chip, Dock.Right);
                row.Children.Add(chip);
            }
            // A fractured or crafted line's mark after its text (the legend's icons).
            if (mod.Kind is "fractured" or "crafted")
                text.Inlines.Add(new System.Windows.Documents.Run(" " + (mod.Kind == "fractured" ? "" : ""))
                {
                    FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11, Foreground = CheckBrush(mod.Kind == "fractured" ? "VerdictEven" : "AccentTeal"),
                });
            row.Children.Add(text);
            // 01l dims a line its search leaves out (the unticked prefix at 60%).
            if (box != null)
            {
                void Dim() => text.Opacity = box.IsChecked == true ? 1 : 0.6;
                box.Checked += (_, _) => Dim();
                box.Unchecked += (_, _) => Dim();
                Dim();
            }
            into.Add(holder);
        }

        // The item's figures and its cells (implicit, augments, anointment, corruption, granted skill - each line with its box), then its lines by side
        // (Dillon 12-06 03:26: "it should always kind of show all the affix slots, whether they have something in them or not"; 05:09: "Can we set a
        // divider between the prefixes and the suffixes?"), then the pseudo modifiers and his search terms.
        var cellsShown = AddItemFigures(d, entry, kind, planned, itemClass, copiedMods, AddLine);
        AddLineGroups(d, entry, copiedMods, AddLine, cellsShown);
        // T81: a resistance total's box is ticked when the shown search asked it; it moves its lines with it (SetResistance), as one choice.
        AddTotals(d, entry, kind, options, AddLine, showStars, askedTotals, (row, on) => SetResistance([row], on));
        // Round 154: a group whose first line no section drew (a bonded line hidden, a line in no section) is drawn here, so it is never lost from view.
        foreach (var g in entry.OrGroups.Where(g => !drawnGroups.Contains(g)).ToList())
        {
            drawnGroups.Add(g);
            var rows = new StackPanel();
            AddOrGroup(g, rows.Children);
            d.Add(rows);
        }
        AddNotLines(d, entry, planned);

        ShowCheckListings(entry);
        OrStepsHook(entry); // check runs only, with POE2PT_OR_STEPS set (MainWindow.ExactLines.cs)
        // T166: the same check drawn again - its new lines slide in and light, its changed ones light, its dropped ones fold away (line-new-motion,
        // line-lit, line-gone-fold in Theme/Motion.cs); another check - its item, price and listings slide in from its side, as a switch does (UAN12).
        // CLAUDE-CHOICE(check-switch-slide): picking another check in the list (or a new copy landing) slides the item card's content, its price and
        // its listings in by the check's place in the list, the same 10 px and 180 ms as a tab | IMPLIES: the same check drawn again (a price
        // arriving, a tick) moves nothing; a check opened while the page is hidden does not slide.
        Theme.Motion.RowsAfter(CheckDetail, drawn, entry);
        var place = CheckList.Items.IndexOf(entry);
        Theme.Motion.Switched(CheckDetail, "check detail", entry, place);
        Theme.Motion.Switched(CheckPriceArea, "check price", entry, place);
        Theme.Motion.Switched(CheckListings, "check listings", entry, place);
    }

    /// <summary>
    /// T56: the "not" group's lines under the item's lines while its toggle is on (the lead's brief: "the line list ... show the not-lines"): each gold line
    /// barred, from which roll and tier, then the gold lines left out of it (tiers not known on this base, or past the cap) - as "Search again" will send it.
    /// </summary>
    void AddNotLines(UIElementCollection d, CheckEntry entry, PlannedSearch planned)
    {
        if (!entry.NotOtherGold || planned.Not is not { } not) return;
        var rows = CheckSection(d, $"Not - none of these ({not.Lines.Count} other gold line{(not.Lines.Count == 1 ? "" : "s")})", "From");
        foreach (var l in not.Lines)
        {
            var row = new DockPanel();
            var from = l.Max is { } most ? $"≤ {CheckNumber(most)}" : $"≥ {CheckNumber(l.Min)}";
            var chip = CheckChip($"T{l.Tier}+", CheckBrush("VerdictWorse"), 11);
            chip.Margin = new Thickness(8, 0, 4, 0);
            chip.ToolTip = $"Barred from tier {l.Tier} up ({from}): a listing with this line at a lower tier is still found.";
            DockPanel.SetDock(chip, Dock.Right);
            row.Children.Add(chip);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5, ToolTip = chip.ToolTip };
            text.Inlines.Add(new System.Windows.Documents.Run("not  ") { FontSize = 11, Foreground = CheckBrush("VerdictWorse") });
            text.Inlines.Add(new System.Windows.Documents.Run(l.Text) { Foreground = CheckBrush("Mod") });
            text.Inlines.Add(new System.Windows.Documents.Run("  " + from) { FontSize = 11, Foreground = CheckBrush("OnSurfaceFaint") });
            row.Children.Add(text);
            rows.Children.Add(new Border { Padding = new Thickness(14, 4, 10, 4), Child = row });
        }
        if (not.Lines.Count == 0)
            rows.Children.Add(new Border { Padding = new Thickness(14, 6, 14, 6), Child = Text("No other gold line for this class: the search gets no \"not\" group.", 12, CheckBrush("OnSurfaceFaint")) });
        foreach (var (lines, why) in new[]
                 {
                     (not.Unknown, "Left out - not known on this base (its tiers not known, or it does not roll them): "),
                     (not.Capped, $"Left out - past the {ItemPricer.NotGroupCap} lines the group holds: "),
                 })
            if (lines.Count > 0)
                rows.Children.Add(new Border { Padding = new Thickness(14, 6, 14, 6), Child = Text(why + string.Join("; ", lines), 11, CheckBrush("OnSurfaceFaint")) });
        FinishRows(rows);
    }

    /// <summary>
    /// 01l's head: the item's picture in its rarity's ring, its name and base in the rarity's colour, "Helmet · Rare · copied 22:37"; on the right the
    /// search options - "This base only" and one more price - and the note "ticked = searched · ✎ edits a value".
    /// </summary>
    Border CheckItemHead(CheckEntry entry, string classText, string kind, bool priced, PriceResult? primary, PlannedSearch planned, string? itemClass, bool lines,
        out StackPanel options)
    {
        var item = entry.Item;
        var head = new DockPanel();
        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        options = right;
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        // This base only, or any base of its class (Dillon 12-06 01:24: "There needs to be a box on the price checking as well, indicating which, if you
        // want to search for specifically this base, or if you want to search for any base"). It starts as the search did - while he has not touched it,
        // ticked when Settings' "This base only" is on (12-06 03:26: "make it this base only on the actual price check, the default"); "Search again" uses it.
        if (kind == "similar")
        {
            var on = (priced ? primary?.MatchBase : null) ?? planned.MatchBase ?? false;
            var anyBase = itemClass != null && _e.CategoryFor(itemClass) != null;
            var baseBox = new CheckBox
            {
                Content = "This base only", IsChecked = on, IsEnabled = anyBase && !entry.Busy, Foreground = TextColour(), FontSize = 11, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = anyBase
                    ? $"Ticked: compared with this base only ({item.BaseType}). Unticked: with any base of its class. \"Search again\" uses it. Settings' \"This base only\" sets how it starts."
                    : "The trade site has no category for this item's class, so only this base can be searched.",
            };
            ToolTipService.SetShowOnDisabled(baseBox, true);
            baseBox.Checked += (_, _) => entry.MatchBase = true;
            baseBox.Unchecked += (_, _) => entry.MatchBase = false;
            var basePill = new Border
            {
                Background = CheckBrush("SurfaceRaised"), BorderBrush = CheckBrush("OutlineStrong"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999), Height = 28, Padding = new Thickness(10, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 0, 6), Child = baseBox,
            };
            // Round 101 (Dillon 12-21 21:12 UTC: "Like at the top section here, if you want to put a switch base button."): beside "This base only".
            if (CanSwitchBase(entry, itemClass))
                right.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { SwitchBaseButton(entry), basePill } });
            else right.Children.Add(basePill);
        }
        else if (CanSwitchBase(entry, itemClass))
        {
            var alone = SwitchBaseButton(entry);
            alone.Margin = new Thickness(0, 0, 0, 6);
            right.Children.Add(alone);
        }
        if (kind is "similar" or "skipped" && !entry.Made) right.Children.Add(RaritySwitch(entry, kind));
        // One more price on this item only (Dillon 12-06 02:30: "Maybe rather than the settings page, well, maybe leave it there too, but can we also
        // put it on the item to do an additional search?").
        // CLAUDE-CHOICE(item-extra-search): a button for each of the normalized and tier-floor prices this check did not run - 01l's "+ Lowest-roll price
        // (1 search)" and "+ Normalized price (1 search)"; a price added this way is run again by "Search again" on this item, and on no other.
        if (!entry.Busy && primary is { Kind: "similar" })
            foreach (var (price, label, tip) in new[]
                     {
                         ("normalized", "+ Normalized price (1 search)", $"Also price it normalized (each line at {_e.Settings.Pricing.SimilarPercent}% of yours) - one more search."),
                         ("floor", "+ Lowest-roll price (1 search)", "Also price it at its tiers' lowest rolls - one more search."),
                     })
            {
                if ((price == "floor" ? entry.Floor : entry.Normalized) is not null) continue;
                var more = new Button
                {
                    Content = label, ToolTip = tip, Height = 28, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 6),
                    FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right,
                };
                more.Click += async (_, _) => await AddPriceAsync(entry, price);
                right.Children.Add(more);
            }
        if (lines)
            right.Children.Add(new TextBlock
            {
                Text = "ticked = searched · a click on a line or ✎ edits its value", FontSize = 10.5, Foreground = CheckBrush("OnSurfaceFaint"), HorizontalAlignment = HorizontalAlignment.Right,
            });

        var square = CheckItemSquare(item, 56, []);
        square.Margin = new Thickness(0, 0, 14, 0);
        square.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(square, Dock.Left);
        head.Children.Add(square);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var rarity = CheckRarity(item.Rarity);
        names.Children.Add(new TextBlock { Text = entry.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = rarity, TextWrapping = TextWrapping.Wrap });
        var baseShown = entry.BaseText(item.BaseType != entry.Title);
        if (baseShown.Length > 0)
            names.Children.Add(new TextBlock
            {
                Text = baseShown.TrimEnd(' ', '·'), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Foreground = item.Rarity == "Rare" ? CheckBrush("CheckRareSoft") : rarity,
            });
        // "Helmet · Rare · copied 22:37" - where the item came from and when.
        var from = entry.Made ? "made here" : entry.Copied is null ? "from a stash tab" : "copied";
        names.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", new[] { classText, item.Rarity, $"{from} {entry.At:HH:mm}" }.Where(x => x.Length > 0)), FontSize = 11,
            Foreground = Muted(), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
        head.Children.Add(names);
        return new Border
        {
            BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 8), Margin = new Thickness(0, 0, 0, 8),
            Child = head,
        };
    }

    /// <summary>
    /// The rarity the search keeps to, under "This base only": Any, Normal, Magic, Rare in one pill (the New item window's rarity pill, smaller). Dillon 12-12
    /// 11:01 UTC: "it is currently comparing rare item against magic items. There's no way to change what rarity you're locking this to. So what I want to get
    /// added for the price check is like, I don't know, like a little slider kind of thing of like normal magic rare for it, because otherwise it's not
    /// going to work."
    /// CLAUDE-CHOICE(rarity-any-kept): "Any" beside his three, as every search was before | IMPLIES: he can still compare with magic and rare together.
    /// CLAUDE-CHOICE(rarity-switch-search-again): a pick marks the item changed and "Search again" uses it, as "This base only" and the ticks do - no search
    /// is sent by the switch itself. It starts on the item's own rarity (own-rarity-default); on an item with nothing notable, which was not searched,
    /// nothing is lit until he picks (rarity-pick-searches).
    /// CLAUDE-CHOICE(made-item-own-buttons): an item made in New item has no switch - its own Rarity buttons set the item's rarity, and the search keeps to it.
    /// </summary>
    Border RaritySwitch(CheckEntry entry, string kind)
    {
        var item = entry.Item;
        var lit = kind == "skipped" && entry.SearchRarity is null ? "" : ItemPricer.SearchedRarity(item, OptionsOf(entry));
        var parts = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, pick, filter, tip) in new[]
                 {
                     ("Any", "any", "nonunique", "Compared with normal, magic and rare items alike."),
                     ("Normal", "normal", "normal", "Compared with normal items only: this base without modifiers."),
                     ("Magic", "magic", "magic", "Compared with magic items only. A magic item has at most one prefix and one suffix, so untick the lines past that on a rare one."),
                     ("Rare", "rare", "rare", "Compared with rare items only."),
                 })
        {
            var on = lit == filter;
            var button = new Button
            {
                Content = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Height = 22, MinHeight = 0, MinWidth = 0, Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0), IsEnabled = !entry.Busy, ToolTip = tip + " \"Search again\" uses it.",
                Style = (Style)FindResource(on ? "PrimaryButton" : (object)typeof(Button)),
                Background = on ? CheckBrush("Primary") : Brushes.Transparent, BorderBrush = on ? CheckBrush("Primary") : Brushes.Transparent,
                Foreground = on ? CheckBrush("OnPrimary") : Muted(),
            };
            button.Click += (_, _) => SetSearchRarity(entry, pick, already: on);
            parts.Children.Add(button);
        }
        return new Border
        {
            Background = CheckBrush("Glass"), BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Height = 28, Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 6), Child = parts,
        };
    }

    /// <summary>His pick on the rarity switch: kept with the item, for its next search (his ticks as they stand are kept first).</summary>
    void SetSearchRarity(CheckEntry entry, string rarity, bool already)
    {
        if (entry.Busy || already) return;
        CommitTicks(entry);
        entry.SearchRarity = rarity;
        Log.Info($"Price check, rarity searched: {entry.Title} -> {rarity}");
        MarkChanged(entry);
    }

    /// <summary>The least of the item card left above the price block, in a window too low for both.</summary>
    const double CheckItemLeast = 220;

    /// <summary>
    /// The item card as high as its place, or - where the price block leaves less than CheckItemLeast of the item - higher, and the card scrolls whole.
    /// The two prices (round 58) made the block two lines taller, which left nothing of the item in a 1280x900 window; at Dillon's 1920x1032 nothing changes.
    /// </summary>
    void FitCheckCard(object sender, SizeChangedEventArgs e)
    {
        if (CheckCardBody is null || CheckPriceArea is null || CheckCard.ActualHeight <= 0) return; // the page is still being read
        CheckCardBody.Height = Math.Max(CheckCard.ActualHeight, CheckPriceArea.ActualHeight > 0 ? CheckPriceArea.ActualHeight + CheckItemLeast : 0);
    }

    /// <summary>
    /// The price block at the item card's foot (01l): which price it is ("NORMALIZED · EACH LINE AT 90% OF YOURS"), the price large with its currency's
    /// orb chip and its divine worth - of a search, the two prices side by side, Undercut and Accurate price, each with what it is from (round 58,
    /// TwoPrices) - the "compared:" line, the other prices that ran, then the buttons:
    /// Search again with the ticked lines, Accurate search, Open search, Monitor and Go live. Drawn with the listings (ShowCheckListings), so "Prices in"
    /// (MainWindow.Header.cs, RedrawCheckFigures) rewrites it too - it holds nothing he types.
    /// </summary>
    void ShowCheckPrice(CheckEntry entry)
    {
        var p = CheckPriceArea.Children;
        p.Clear();
        var block = new StackPanel();
        p.Add(new Border
        {
            BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0), Margin = new Thickness(0, 10, 0, 0),
            Child = block,
        });
        TextBlock Label(string s) => new()
        {
            Text = s.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = Muted(), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var shown = entry.Shown;
        // Review P-F3: a change he made since the price - a typed "at least" box or a made item's level included, which do not redraw the page - is
        // said here at once (the handlers redraw this foot), above the price it makes out of date.
        // CLAUDE-CHOICE(changed-line-yellow): the line is in the as-good yellow (VerdictEven), a warning rather than an error | IMPLIES: it reads as
        // "out of date", not "failed"; it goes when the item is priced again.
        if (entry.Dirty && !entry.Busy && shown != null)
            block.Children.Add(Text("Changed since this price - \"Search again\" prices the item as it is now.", 12, CheckBrush("VerdictEven"), FontWeights.Medium,
                new Thickness(0, 0, 0, 6)));
        // Round 54 (check-sellers-saves-at-once): a price made with other sellers than the switch says now.
        if (!entry.Busy && shown is not null && OtherSellers(shown) is { } had)
            block.Children.Add(Text($"This price is from {had} sellers - \"Search again\" uses the ones picked in Settings.", 12, CheckBrush("VerdictEven"), FontWeights.Medium,
                new Thickness(0, 0, 0, 6)));
        if (entry.Busy)
        {
            block.Children.Add(Label("Pricing ..."));
            block.Children.Add(Text("Searching the trade site.", 13, Muted()));
            block.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 3, Margin = new Thickness(0, 8, 0, 0) }); // UAN10: the thin waiting bar (DESIGN.md), the theme's breathing bar
        }
        else if (shown is null)
        {
            block.Children.Add(Label("Not priced yet"));
            block.Children.Add(Text("\"Search again\" prices it with the ticked lines.", 13, Muted()));
        }
        else
        {
            // A price that is a word ("Nothing notable", "Error") is not said twice: its label is "Price".
            block.Children.Add(Label(shown.Kind is "skipped" or "error" ? "Price" : PriceLabel(shown, entry)));
            // A made item that was never searched, or an item with nothing notable: what "Search again" will look for (page-shows-the-press).
            var notYet = shown.Kind == "skipped" && !entry.SearchPressed && entry.Made;
            var onPress = shown.Kind == "skipped" && !entry.Busy && OptionsOf(entry) is var now && _e.Pricer.Planned(entry.Item, now) is { Kind: "skipped" }
                && _e.Pricer.PlannedQuery(entry.Item, now with { Pressed = true }) is { Kind: "similar" } next ? next.What : null;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var (median, listed, compared) = TwoPrices.Split(shown.Detail);
            var figures = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (shown.Ex is { } ex && median.Length > 0)
            {
                // Round 58, the two prices (Dillon 12-16 15:26 UTC: "Like maybe we even just need to list like two things here of like an undercut, a accurate
                // price, and then if you just did those two, that'd be good."), in his order, each with what it is from under it.
                // CLAUDE-CHOICE(two-prices-look): both figures the same size and side by side, in place of the one large price with its median's words at the
                // right | IMPLIES: the recent checks' row, the stash icons and the crafting pages show one number - the accurate price.
                var both = new UniformGrid { Columns = 2 };
                StackPanel Price(string name, double? price, string from, string more, object key)
                {
                    var c = new StackPanel { Margin = new Thickness(0, 4, 12, 0) };
                    c.Children.Add(new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = Muted() });
                    var line = new WrapPanel();
                    PriceFigure(line, price, key);
                    c.Children.Add(line);
                    var t = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextColour() };
                    t.Inlines.Add(new System.Windows.Documents.Run(from));
                    if (more.Length > 0) t.Inlines.Add(new System.Windows.Documents.Run(" " + more) { Foreground = Muted() });
                    c.Children.Add(t);
                    return c;
                }
                var of = shown.UndercutOf;
                both.Children.Add(Price("Undercut", shown.Undercut, of.Length > 0 ? char.ToUpperInvariant(of[0]) + of[1..] : "", "", entry.UndercutKey));
                both.Children.Add(Price("Accurate price", ex, median, listed, entry));
                figures = null;
                row.Children.Add(both);
            }
            else if (shown.Ex is { } only && shown.Kind is not ("error" or "skipped")) PriceFigure(figures, only, entry);
            else
                figures.Children.Add(new TextBlock
                {
                    Text = notYet ? "Not searched yet" : shown.Kind switch { "skipped" => "Nothing notable", "error" => "Error", _ => _e.Format(shown.Ex) }, FontSize = 22, FontWeight = FontWeights.SemiBold,
                    Foreground = shown.Kind == "error" ? CheckBrush("VerdictWorse") : TextColour(),
                });
            if (figures is not null) row.Children.Add(figures);
            block.Children.Add(row);
            // Round 96 - Dillon 12-21 08:35 UTC: "I think this thing's too big, and we need to compress it because you can't really see the item ... Like
            // this whole compared, what we compared, I don't know that needs to be there. I do like the undercut and the accurate price."
            // CLAUDE-CHOICE(compared-on-hover): the "compared: ..." words leave the page and become the prices' tooltip | IMPLIES: what the search
            // compared is one hover away on the two prices; the record (checks.jsonl) keeps it as before.
            if (compared.Length > 0 && !notYet) row.ToolTip = compared;
            if (onPress is { Length: > 0 }) block.Children.Add(Text($"\"Search again\" looks for: {onPress}", 11, Muted(), margin: new Thickness(0, 4, 0, 0)));
            // The other prices that ran (as is, tier floor ...), one line each with their own buttons (each price is its own search).
            // CLAUDE-CHOICE(other-prices-small): 01l shows one price; a check with two or three shows the others as a line each under it, with their
            // own Open search, Monitor and Go live | IMPLIES: the large price is the normalized one when it ran (shown-price-order).
            if (shown.Kind == "similar")
                foreach (var (result, title, name) in new[]
                         {
                             (entry.AsIs, "As is", "as is"),
                             (entry.Normalized, $"Normalized (each line at {_e.Settings.Pricing.SimilarPercent}% of yours)", "normalized"),
                             (entry.Floor, "At its tiers' lowest rolls", "tier floor"),
                         })
                {
                    if (result is null || ReferenceEquals(result, shown)) continue;
                    var other = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                    // CLAUDE-CHOICE(other-price-more): each other price keeps its Open search, its Save, Monitor and Create live search behind its own small
                    // "⋯", as the shown price's are (round 96) | IMPLIES: an as-is or tier-floor line is one button and a "⋯" wide.
                    var each = PriceButtons(result, title, name, small: true);
                    if (each.Count > 0)
                    {
                        buttons.Children.Add(each[0]);
                        var (r, t2, n2) = (result, title, name);
                        buttons.Children.Add(MoreButton(() => [.. PriceButtons(r, t2, n2, small: false).Skip(1)], "More: Save search, Monitor and Create live search for this price", small: true, lit: false));
                    }
                    DockPanel.SetDock(buttons, Dock.Right);
                    other.Children.Add(buttons);
                    var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, ToolTip = result.Detail };
                    // A failed price says which one it was and why, on the page (review P-F2; the old card was titled and showed the error): "AT ITS TIERS'
                    // LOWEST ROLLS  failed: <reason>".
                    var failed = result.Kind == "error";
                    t.Inlines.Add(new System.Windows.Documents.Run((failed ? title : PriceLabel(result, entry)).ToUpperInvariant() + "  ") { FontSize = 10.5, Foreground = Muted() });
                    t.Inlines.Add(new System.Windows.Documents.Run(failed ? "failed" : _e.Format(result.Ex)) { FontWeight = FontWeights.SemiBold, Foreground = failed ? CheckBrush("VerdictWorse") : TextColour() });
                    var (otherMedian, otherListed, _) = TwoPrices.Split(result.Detail);
                    if (!failed && result.Undercut is { } under) t.Inlines.Add(new System.Windows.Documents.Run($"  ·  undercut {_e.Format(under)}") { Foreground = TextColour() });
                    if (failed) t.Inlines.Add(new System.Windows.Documents.Run(": " + result.Detail) { Foreground = Muted() });
                    else if (otherMedian.Length > 0) t.Inlines.Add(new System.Windows.Documents.Run($"  {otherMedian} {otherListed}") { Foreground = Muted() });
                    other.Children.Add(t);
                    block.Children.Add(other);
                }
        }

        // Search again with the ticked lines (the page's one white button), then the shown price's Open search, Monitor and Go live ("Accurate search"
        // is with the head's options - CLAUDE-CHOICE(accurate-in-head)).
        var commit = _shownTicks is { } shownTicks && shownTicks.Entry == entry ? shownTicks.Commit : () => { };
        var again = new Button
        {
            Content = "Search again with the ticked lines", Style = (Style)FindResource("PrimaryButton"), Height = 32, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 6), IsEnabled = !entry.Busy,
        };
        again.Click += async (_, _) =>
        {
            commit();
            entry.SearchPressed = true;
            await PriceEntryAsync(entry);
        };
        var bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children = { again } };
        // Round 96 - Dillon 12-21 08:35 UTC: "The buttons we can probably consolidate into like maybe just having search again, open search, and then put
        // all the other ones inside of like a 3 dots kind of button. So that way it's compressed."
        // CLAUDE-CHOICE(more-holds-the-rest): "Search again" and "Open search" stay on the page; "⋯" holds Not other gold lines (T56's toggle), Save
        // search, Monitor, Create live search and Send to crafting bases (round 49), in that order; the "⋯" is teal while Not other gold lines is on |
        // IMPLIES: each of those is two clicks where it was one; the toggle's state still shows on the page (the teal "⋯" and the not-lines under the item).
        var similar = _e.Pricer.Planned(entry.Item, OptionsOf(entry)).Kind == "similar";
        var priced = !entry.Busy && shown != null;
        if (priced && PriceButtons(shown!, PriceTitle(shown!, entry), PriceName(shown!, entry), small: false) is [var openSearch, ..]) bar.Children.Add(openSearch);
        var restNames = new List<string>();
        if (similar) restNames.Add(entry.NotOtherGold ? "Not other gold lines (on)" : "Not other gold lines");
        if (priced && shown!.SearchId is { Length: > 0 }) restNames.AddRange(["Save search", "Monitor", "Create live search"]);
        if (CanCreateBase(entry)) restNames.Add("Send to crafting bases");
        if (CanChaosRoll(entry)) restNames.Add("Chaos spam this item");
        if (restNames.Count > 0)
            bar.Children.Add(MoreButton(() =>
            {
                var rest = new List<FrameworkElement>();
                // T56: the toggle (the lead's brief: "a toggle on the price check's buttons"), on an item compared with similar ones.
                if (similar) rest.Add(NotOtherGoldToggle(entry));
                if (!entry.Busy && entry.Shown is { } now) rest.AddRange(PriceButtons(now, PriceTitle(now, entry), PriceName(now, entry), small: false).Skip(1));
                // Round 49: Send to crafting bases (MainWindow.CreateBase.cs) - every item of a kind the trade site knows, priced or not.
                if (CanCreateBase(entry)) rest.Add(CreateBaseButton(entry));
                // Round 136 - Dillon 12-29 06:44 UTC: "under after the 3 dots, there's like the option to chaos spam item, and then the dialog comes up"
                // (MainWindow.ChaosRoller.cs): last in the list, on a rare piece of equipment copied from the game.
                if (CanChaosRoll(entry)) rest.Add(ChaosRollButton(entry));
                return rest;
            }, "More: " + string.Join(", ", restNames), small: false, lit: entry.NotOtherGold));
        block.Children.Add(bar);
    }

    /// <summary>
    /// Round 96's "⋯" (more-holds-the-rest): pressed, the buttons make() gives open under it in the app's raised surface, one a row, the full width;
    /// a press on any of them closes it. Their own clicks are as they were on the page.
    /// </summary>
    Button MoreButton(Func<List<FrameworkElement>> make, string tip, bool small, bool lit)
    {
        var more = new Button
        {
            Content = new TextBlock { Text = "\uE712", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = small ? 11 : 14, VerticalAlignment = VerticalAlignment.Center },
            ToolTip = tip, Height = small ? 26 : 32, Width = small ? 30 : 38, MinHeight = 0, MinWidth = 0, Padding = new Thickness(0),
            Margin = new Thickness(small ? 6 : 0, 0, small ? 0 : 8, small ? 0 : 6),
        };
        if (lit) more.Foreground = CheckBrush("AccentTeal");
        more.Click += (_, _) =>
        {
            var list = new StackPanel { Margin = new Thickness(8), MinWidth = 220 };
            foreach (var e in make())
            {
                e.HorizontalAlignment = HorizontalAlignment.Stretch;
                e.Margin = new Thickness(0, 0, 0, 6);
                if (e is Control c) c.HorizontalContentAlignment = HorizontalAlignment.Left;
                list.Children.Add(e);
            }
            if (list.Children.Count == 0) return;
            ((FrameworkElement)list.Children[^1]).Margin = new Thickness(0);
            var popup = new Popup
            {
                PlacementTarget = more, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true,
                Child = new Border
                {
                    Background = CheckBrush("SurfaceRaised"), BorderBrush = CheckBrush("OutlineStrong"), BorderThickness = new Thickness(1),
                    CornerRadius = (CornerRadius)FindResource("RadiusLg"), Child = list,
                },
            };
            list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => popup.IsOpen = false));
            Theme.Motion.SetPopupFade(popup, true); // T166: fades in and out on the shared timings, as the other small pop-ups (popup-fade-shared)
            popup.IsOpen = true;
        };
        return more;
    }

    /// <summary>
    /// T56's toggle (Dillon 12-07 15:48 UTC: "it'd be great if we could have like a filter out gold star stat, like additional gold star stats, like as a
    /// button"): on, the item's next search gets the "not" group of the other gold lines for its class (ItemPricer.NotGroupFor), and Open search, Monitor
    /// and Create live search - which take that search - carry it; the not-lines show under the item's lines.
    /// CLAUDE-CHOICE(not-toggle-marks-changed): a click searches nothing - it changes the item as a tick does ("changed: search again"), and "Search again"
    /// sends the search with the group | IMPLIES: until then the price, the listings and the three buttons are of the search before.
    /// </summary>
    Border NotOtherGoldToggle(CheckEntry entry)
    {
        var box = new CheckBox
        {
            Content = "Not other gold lines", IsChecked = entry.NotOtherGold, IsEnabled = !entry.Busy, Foreground = TextColour(), FontSize = 12, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Ticked: \"Search again\" adds a \"not\" group - every gold-star line for this class that the search does not already have, each barred from "
                      + "its lowest gold tier up (its lower tiers are still found). Open search, Monitor and Create live search then carry it.",
        };
        void Set(bool on)
        {
            if (entry.Busy || entry.NotOtherGold == on) return;
            CommitTicks(entry);
            entry.NotOtherGold = on;
            Log.Info($"Price check, not other gold lines {(on ? "on" : "off")}: {entry.Title}");
            MarkChanged(entry);
        }
        box.Checked += (_, _) => Set(true);
        box.Unchecked += (_, _) => Set(false);
        return new Border
        {
            Background = CheckBrush("SurfaceRaised"), BorderBrush = CheckBrush("OutlineStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Height = 32, Padding = new Thickness(10, 0, 12, 0), Margin = new Thickness(0, 0, 8, 6), Child = box,
        };
    }

    /// <summary>
    /// Round 45's button (Dillon 12-15 00:31 UTC: "Can you add a button to price check with full iron runes as well?" / "It just calculates it as though it
    /// had the greater iron runes in it in it."): prices the item at once as if each of its rune sockets held a Greater Iron Rune - his item and every
    /// listing alike, at 20% quality (RuneAdjust.WithIronRunes, AsSite); pressed again it prices it without runes, as every check starts.
    /// CLAUDE-CHOICE(iron-runes-searches-at-once): a press searches straight away, as "Accurate search" does, and counts as a pressed search (every ticked
    /// line searched, none dropped) | IMPLIES: one more trade-site search per press.
    /// </summary>
    Button IronRunesButton(CheckEntry entry, Action commit)
    {
        var bound = entry.Item.BoundSockets;
        // Round 115: the sockets are the ones Artificer's Orbs can give its class when it has fewer (RuneAdjust.IronRuneSockets, iron-runes-orb-sockets) -
        // Dillon 12-24 17:05 UTC: "we know how many augmentation slots each item has. Can we make it so that that's there and I don't have to put in
        // artificers to figure it out?"
        var button = new Button
        {
            Content = entry.IronRunes ? "Price without runes" : "Price with Greater Iron Runes",
            IsEnabled = !entry.Busy,
            ToolTip = entry.IronRunes
                ? $"Priced now as if {RuneAdjust.IronSocketWords(entry.Item)} held a Greater Iron Rune. Press to price it without runes again, as every check starts."
                : $"Prices it as if {RuneAdjust.IronSocketWords(entry.Item)} held a Greater Iron Rune ({RuneAdjust.GreaterIronRune:0}% increased "
                  + "physical damage or defences each), at 20% quality - every listing counted the same way, with the sockets it has or as many as Artificer's Orbs "
                  + "give its class. One search." + (bound > 0 ? $" {SocketBoundWords(bound)}" : ""),
        };
        button.Click += async (_, _) =>
        {
            if (entry.Busy) return;
            commit();
            entry.IronRunes = !entry.IronRunes;
            entry.SearchPressed = true;
            Log.Info($"Price check, {(entry.IronRunes ? "with Greater Iron Runes" : "without runes")}: {entry.Title}");
            await PriceEntryAsync(entry);
        };
        return button;
    }

    /// <summary>A price's words above its figure: "Normalized · each line at 90% of yours", "As is", "At its tiers' lowest rolls", "Same unique" ...</summary>
    string PriceLabel(PriceResult r, CheckEntry entry) =>
        ReferenceEquals(r, entry.Normalized) && r.Kind == "similar" ? $"Normalized · each line at {_e.Settings.Pricing.SimilarPercent}% of yours{(r.Detail.Contains(ItemPricer.ExactWords, StringComparison.Ordinal) ? ", exact ones in full" : "")}{IronWords(entry, " · ")}"
        : ReferenceEquals(r, entry.AsIs) && r.Kind == "similar" ? $"As is{IronWords(entry, " · ")}"
        : ReferenceEquals(r, entry.Floor) && r.Kind == "similar" ? $"At its tiers' lowest rolls{IronWords(entry, " · ")}"
        : r.Kind switch { "skipped" => "Nothing notable", "error" => "Error", "currency" => "Currency Exchange", "unique" => "Same unique", "waystone" => "Waystones like it", "tablet" => "Tablets like it", "not-full" => "Not full", _ => r.Kind };

    /// <summary>Round 45: "with Greater Iron Runes" after a price's name when the item is priced so (CheckEntry.IronRunes), else "".</summary>
    static string IronWords(CheckEntry entry, string before) => entry.IronRunes ? before + "with Greater Iron Runes" : "";

    /// <summary>A price's title as the old price cards had it - the Price monitor names a monitor after it (MonitorPriceName).</summary>
    string PriceTitle(PriceResult r, CheckEntry entry) =>
        ReferenceEquals(r, entry.Normalized) && r.Kind == "similar" ? $"Normalized (each line at {_e.Settings.Pricing.SimilarPercent}% of yours){IronWords(entry, ", ")}"
        : ReferenceEquals(r, entry.Floor) && r.Kind == "similar" ? $"At its tiers' lowest rolls{IronWords(entry, ", ")}"
        : ReferenceEquals(r, entry.AsIs) && r.Kind == "similar" ? $"As is{IronWords(entry, ", ")}"
        : r.Kind switch { "skipped" => "Nothing notable", "error" => "Error", "currency" => "Currency Exchange", "unique" => "Same unique", "waystone" => "Waystones like it", "tablet" => "Tablets like it", "not-full" => "Not full", _ => r.Kind };

    /// <summary>A price's short name for its live search ("as is", "normalized", "tier floor", "same unique").</summary>
    static string PriceName(PriceResult r, CheckEntry entry) =>
        ReferenceEquals(r, entry.Normalized) && r.Kind == "similar" ? "normalized"
        : ReferenceEquals(r, entry.Floor) && r.Kind == "similar" ? "tier floor"
        : ReferenceEquals(r, entry.AsIs) && r.Kind == "similar" ? "as is"
        : r.Kind == "unique" ? "same unique" : r.Kind;

    /// <summary>One price written large: its number, its currency's orb, and its worth in the other currency ("~18.9K ex"); "none" when there is none.
    /// key: what a new number fades in by (UAN7).</summary>
    void PriceFigure(WrapPanel into, double? price, object key)
    {
        // "Prices in" redraws the whole foot (RedrawCheckFigures -> ShowCheckListings -> ShowCheckPrice), so the figure needs no tag of its price.
        var figure = new TextBlock
        {
            Text = price is null ? "none" : _e.Format(price), FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = price is null ? CheckBrush("OnSurfaceFaint") : TextColour(),
            VerticalAlignment = VerticalAlignment.Center,
        };
        into.Children.Add(figure);
        if (price is not { } ex) return;
        Theme.Motion.NumberChanged(figure, key); // UAN7: a new price for this check fades in over the old one
        var unit = _e.FormatUnit(ex);
        var orbName = unit switch { "divine" => "Divine Orb", "chaos" => "Chaos Orb", _ => "Exalted Orb" };
        var chip = CheckCurrencyChip(orbName, orbName, CurrencyBrush(unit), 11, FontWeights.Medium);
        chip.Margin = new Thickness(10, 0, 8, 0);
        chip.VerticalAlignment = VerticalAlignment.Center;
        into.Children.Add(chip);
        // CLAUDE-CHOICE(other-currency-worth): 01l's "~0.005 div" - the price in divines, or in exalts when "Prices in" is divine | IMPLIES: in chaos the
        // line is the divine worth too.
        if ((unit == "divine" ? _e.FormatIn(ex, "exalted") : _e.FormatIn(ex, "divine")) is { } other)
            into.Children.Add(new TextBlock { Text = "~" + other, FontSize = 13, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center });
    }

    /// <summary>
    /// A price's buttons: "Open search", which opens that search in the app's browser (Dillon 12-06 01:18: "it'd be great if like in the price check,
    /// there was a button for open and search sort of thing. Like really, I want this to function as like a search, and then you can click live on it
    /// rather than having to paste in a live link"), "Monitor" and "Go live" - none for a price no trade search gave.
    /// </summary>
    List<Button> PriceButtons(PriceResult result, string title, string priceName, bool small)
    {
        if (result is not { SearchId.Length: > 0 } searched) return [];
        Button Make(object content, string tip) => new()
        {
            Content = content, ToolTip = tip, Height = small ? 26 : 32, MinHeight = 0, Padding = new Thickness(small ? 10 : 12, 0, small ? 10 : 12, 0),
            Margin = new Thickness(small ? 6 : 0, 0, small ? 0 : 8, small ? 0 : 6), FontSize = small ? 11 : 13,
        };
        var open = Make(new TextBlock { Text = "Open search ↗" },
            "Opens this price's trade search in the app's browser (the Item search page), where Create live search makes it live.");
        // T30 (F7): a search the price check opens is kept in Item searches as from the price check (or New item).
        var from = (CheckList.SelectedItem as CheckEntry)?.Made == true ? "new item" : "price check";
        open.Click += (_, _) => OpenSearchFromPriceCheck(searched.League, searched.SearchId, from);
        // The price monitor on this price's search (Dillon 12-06 02:32: "I would love to do like a screening search on something"), named after the
        // item (the entry shown, as ShowCheck draws only the selected one) and which price it is.
        var item = (CheckList.SelectedItem as CheckEntry)?.Title ?? "";
        // Save search (T30) - Dillon 12-07 06:2x UTC: "So maybe what we do is like on this search, there's a save button, and then it saves it to your
        // searches." It keeps this price's search in Item searches (not live; no request), a New item's price's too (its price block is this one).
        // CLAUDE-CHOICE(save-search-name): kept as "<item> - <which price>", the name Create live search gives it (go-live-name) - the app's name, so its
        // kept card shows no ✎ (only a name he typed has it) - and the button reads "Saved ✓" while the search is in Item searches (worked out again when
        // the list changes: a Clear or its ✕ turns it back to Save) | IMPLIES: pressing it again keeps nothing twice.
        var saveName = $"{item} - {(priceName.Length > 0 ? priceName : title)}";
        var saveLabel = new TextBlock();
        var save = Make(saveLabel, "");
        TrackSaveButton(save, saveLabel, searched.League, searched.SearchId, small);
        save.Click += (_, _) =>
        {
            var note = SaveSearchToItemSearches(searched.League, searched.SearchId, saveName, from);
            if (note.StartsWith("Saved", StringComparison.Ordinal)) TrackSaveButton(save, saveLabel, searched.League, searched.SearchId, small);
            else saveLabel.Text = "Not saved";
            save.ToolTip = note;
        };
        var monitor = Make("Monitor", "Adds this price's search to the Price monitor: run again every 30 or 60 minutes, noting which listings go and which drop in price.");
        monitor.Click += (_, _) => MonitorFromPriceCheck(searched.League, searched.SearchId, item, title);
        // This price's search made live on the Live search page (Dillon 12-06 03:27: "doing like new item on price check and then just giving you the
        // button to open it as like a live search might also work. That we don't have to have two different menus that do the live search.").
        // CLAUDE-CHOICE(go-live-name): the live search is named "<item> - <which price>" with the price's short name (as is, normalized, tier floor,
        // same unique).
        var live = Make(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = CheckBrush("Live"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) },
                // CLAUDE-CHOICE(go-live-renamed-everywhere): Dillon 12-06 16:48 "I don't like that says go live. I'd rather it say create live
                // search" names the words, not a page | IMPLIES: the label is the same wherever it shows (the price check's button too).
                new TextBlock { Text = "Create live search", VerticalAlignment = VerticalAlignment.Center },
            },
        }, "Puts this price's search in Item searches on the Item search page and starts it live.");
        var liveName = $"{item} - {(priceName.Length > 0 ? priceName : title)}";
        live.Click += (_, _) => StartLiveFromSearch(liveName, searched.League, searched.SearchId);
        return [open, save, monitor, live];
    }

    /// <summary>
    /// The listings card: the listings a price already fetched (no request of its own - the site allows 50 fetches in 5 minutes), in his three groups
    /// (Dillon 12-06 01:22: "worse than yours, around as good as yours within like 10%, and then better than yours"; 02:18: "the app should compare
    /// your item to the items searched"), each the whole item as Item search's finds (01l). The item card's price block is drawn with it
    /// (ShowCheckPrice), so "Prices in" redraws both.
    /// CLAUDE-CHOICE(listings-source): the normalized search's listings when it found some - each line at 90% of his roll, so its listings can show
    /// worse, as good and better than his; else the tier floor's (or the unique's), else the "as is" search's. The "as is" search only finds items at
    /// least as good as his on every line, so none of its listings can be worse (seen 12-06: all ten of the test wand's were "better"), and the tier
    /// floor's can be as narrow (12-06, Woe Bane: its floors were 96% of his rolls).
    /// </summary>
    void ShowCheckListings(CheckEntry entry)
    {
        ShowCheckPrice(entry);
        var p = CheckListings.Children;
        p.Clear();
        _listingHeads.Clear(); // TM2's group headings, drawn again below (listing-group-sticky)
        HookListingHeads();
        CheckListingsCount.Text = "";
        CheckListingsCount.ToolTip = null;
        CheckMeasuredText.Text = "";
        CheckMeasuredText.ToolTip = null;
        if (entry.Busy)
        {
            p.Add(Text("Pricing ...", 13, CheckBrush("OnSurfaceFaint"), margin: new Thickness(8, 0, 0, 0)));
            return;
        }
        var source = ListingSource(entry);
        if (source is null || source.Listings.Count == 0)
        {
            p.Add(Text(source is { Kind: "similar" or "unique" } ? "None of its listings were fetched." : "No listings: this price made no trade search.", 13,
                CheckBrush("OnSurfaceFaint"), margin: new Thickness(8, 0, 0, 0)));
            return;
        }
        var which = source.Kind == "unique" ? "same unique"
            : ReferenceEquals(source, entry.Normalized) ? "normalized"
            : ReferenceEquals(source, entry.AsIs) ? "as is"
            : "at its tiers' lowest rolls";
        var graded = ListingGrades.Grade(source, entry.Item, _e, OptionsOf(entry)); // F10: his lines' stars as his page shows them
        // T55: the silver-star count is one of the measures when the stars can be read (the item's class is known).
        var names = source.Measures.Select(m => m.Name.Replace("+#% ", "").Replace("#", "").Trim()).ToList();
        if (graded.Any(g => g.Rows.Any(r => r.Measure.Name == ListingGrades.SilverMeasureName))) names.Add(ListingGrades.SilverMeasureName);
        // A weapon's listings are grouped by their total damage per second (ListingGrades.Grade, weapon-dps-decides): it is named first, and the groups say so.
        var byDps = graded.Any(g => g.DpsChange is not null);
        if (byDps)
        {
            names.Remove(ListingGrades.TotalDpsName);
            names.Insert(0, ListingGrades.TotalDpsName + " (it decides the group)");
        }
        var measured = names.Count > 0 ? string.Join(", ", names) : "nothing (no line or figure to compare)";
        // 01l's "10 of 10,000" and "Measured on: ..."; the whole sentence in their tooltips.
        CheckListingsCount.Text = $"{source.Listings.Count} of {source.Listed.ToString("N0", CultureInfo.InvariantCulture)}";
        CheckListingsCount.ToolTip = $"The {source.Listings.Count} cheapest listings the \"{which}\" price fetched, of {source.Listed} listed.";
        CheckMeasuredText.Text = "Measured on: " + measured;
        CheckMeasuredText.ToolTip = "Measured against yours on: " + measured;
        var columns = ListingColumns(CheckListings.ActualWidth);
        var about = ListingGrades.About(_e.Settings);
        // CLAUDE-CHOICE(group-notes): the notes at each group's right say how the group is made (ListingGrades: more measures better than worse, or
        // fewer) - 01l's "lower roll totals" / "higher roll totals" read as a total's comparison, which the grouping is not | IMPLIES: "within 5%" stays
        // on the middle group, the band each measure is judged by.
        // Round 50 (tier-verdict, worse-needs-most): "same tier" on the middle group when a line was judged by its tier, "within 5%" when a figure, a total
        // or a line without a tier was judged by its number; "most measures worse" on the bottom one.
        // Round 96 - Dillon 12-21 08:35 UTC: "Quite often, the better than yours has a cheaper item, and I just want to flag that there's a better than
        // yours that's the cheapest, because that kind of indicates that there's other ones overpriced, or at least that one, there's one available
        // that's better than yours and it's going to be cheap. So like when the better than yours has the lowest price, we should indicate that somehow".
        // CLAUDE-CHOICE(cheapest-better-flag): when a "Better than yours" listing has the lowest price of the listings shown (a tie counts), a band in the
        // better colour heads the listings naming its price, and that card is ringed in the better colour with "cheapest of all" under its price |
        // IMPLIES: nothing shows when the cheapest is worse or about as good; the price check's own prices are not changed by it.
        var lowest = graded.Where(x => x.Ex is > 0).Select(x => x.Ex!.Value).DefaultIfEmpty(0).Min();
        var cheapBetter = lowest > 0 ? graded.Where(x => x.Group == ListingGrades.Better && x.Ex is { } x0 && x0 <= lowest * 1.000001).ToList() : [];
        if (cheapBetter.Count > 0)
        {
            var band = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = TextColour() };
            band.Inlines.Add(new System.Windows.Documents.Run("↑ The cheapest listing is better than yours: ") { FontWeight = FontWeights.SemiBold, Foreground = CheckBrush("VerdictBetter") });
            band.Inlines.Add(new System.Windows.Documents.Run($"{_e.Format(lowest)}{(cheapBetter.Count > 1 ? $" ({cheapBetter.Count} of them)" : "")}. The listings that cost more may be overpriced - or it is a good buy.")
                { Foreground = Muted() });
            var green = CheckBrush("VerdictBetter") is SolidColorBrush gb ? gb.Color : Colors.Green;
            p.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x26, green.R, green.G, green.B)), BorderBrush = CheckBrush("VerdictBetter"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 12), Child = band, Tag = "cheapest-better",
            });
        }
        var pct = _e.Settings.Pricing.AsGoodPercent.ToString(CultureInfo.InvariantCulture);
        var byTier = graded.Any(x => x.Rows.Any(r => r.ByTier));
        var byNumber = graded.Any(x => x.Rows.Any(r => !r.ByTier && r.Theirs is not null && r.Verdict.Length > 0 && r.Measure.Name != ListingGrades.SilverMeasureName));
        var aboutAside = byDps ? $"damage per second within {pct}%" : byTier && byNumber ? $"same tier, or within {pct}%" : byTier ? "same tier" : $"within {pct}%";
        foreach (var (group, sign, brush, words, aside) in new[]
                 {
                     // Round 74 (gold-tier-miss): a gold-star or Exact line below his tier puts a listing here too.
                     (ListingGrades.Worse, "↓", "VerdictWorse", "Worse than yours", byDps ? "less damage per second, or a gold line below your tier" : "most measures worse, or a gold line below your tier"),
                     (about, "=", "VerdictEven", "About as good", aboutAside),
                     (ListingGrades.Better, "↑", "VerdictBetter", "Better than yours", byDps ? "more damage per second" : "more measures better, or more gold-star lines"),
                 })
        {
            var inGroup = graded.Where(x => x.Group == group).ToList();
            var head = ListingGroupHead(sign, words, inGroup.Count, aside, CheckBrush(brush), first: p.Count == 0 || (p.Count == 1 && cheapBetter.Count > 0));
            p.Add(head);
            UIElement body;
            if (inGroup.Count == 0) body = Text("none", 13, CheckBrush("OnSurfaceFaint"), margin: new Thickness(8, 0, 0, 0));
            else
            {
                var grid = new UniformGrid { Columns = Math.Min(columns, inGroup.Count) > 1 ? columns : 1 };
                foreach (var listing in inGroup) grid.Children.Add(CheckListingCard(listing, entry.Item, entry.IronRunes, source.SearchId, cheapBetter.Contains(listing)));
                Theme.Motion.RiseNew("check listings", grid.Children.OfType<UIElement>().ToList(), inGroup.Select(x => (object?)x.Listing.Id)); // UAN5: listings not shown before rise in
                body = grid;
            }
            p.Add(body);
            ShowListingGroupFolded(head, body, _foldedListingGroups.Contains(words)); // listing-group-fold-kept
        }
        // Drawn again at a scroll already down: the headings are stacked once laid out (listing-group-sticky).
        if (CheckListings.Parent is ScrollViewer viewer)
            _ = Dispatcher.BeginInvoke(() => PinListingHeads(viewer), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The listings' group headings now drawn, in their order (listing-group-sticky).</summary>
    readonly List<FrameworkElement> _listingHeads = [];
    bool _listingHeadsHooked;

    /// <summary>
    /// A group's heading in the listings column (TM2, Dillon 12-06 16:48: "these sections that let's say like worse than yours and about as good, they just
    /// need to be a bit bigger because when you're scrolling through, it's kind of hard to see where that is. You can lose it a bit.").
    /// CLAUDE-CHOICE(listing-group-band): a band across the whole column - the opaque Surface token (not the card's glass) under a wash of the group's verdict colour, a verdict
    /// coloured bar at its left, the arrow and the group's name at 16 px (was 11 px capitals), the count in a pill beside it, the note on the right at
    /// 12 px; the verdict colours as they were (VerdictWorse / VerdictEven / VerdictBetter) | IMPLIES: each heading is about 46 px tall (was about 15).
    /// </summary>
    Border ListingGroupHead(string sign, string words, int count, string aside, Brush verdict, bool first)
    {
        var colour = verdict is SolidColorBrush solid ? solid.Color : Colors.Gray;
        Brush Wash(byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, colour.R, colour.G, colour.B));
        var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = verdict, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(bar, Dock.Left);
        var note = new TextBlock { Text = aside, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = Muted(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(note, Dock.Right);
        var pill = new Border
        {
            Background = Wash(0x33), BorderBrush = Wash(0x80), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 1, 9, 2),
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = verdict },
            ToolTip = $"{count} of the listings shown",
        };
        // The fold arrow (listing-group-folded-look): Segoe Fluent's ChevronDown open, ChevronRight folded, as the Compendium's section bands.
        var chevron = new TextBlock
        {
            Text = ListingChevron(folded: false), FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, Foreground = verdict, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 10, 0),
        };
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                chevron,
                new TextBlock { Text = sign, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = verdict, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) },
                new TextBlock { Text = words, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = verdict, VerticalAlignment = VerticalAlignment.Center },
                pill,
            },
        };
        // An opaque band: the Surface token (#15161B, solid - not the card's see-through glass) under the wash, so the cards scrolling under a pinned
        // heading do not show through it (the lead's picture shots_M\m02_listings_scrolled\main.png: it reads well).
        // Behind it, the stack's backing (UL15-1, CLAUDE-CHOICE(listing-stack-backing) at PinListingHeads): hidden while the heading is in its place.
        var backing = new Border { Background = CheckBrush("Surface"), Visibility = Visibility.Collapsed, Cursor = System.Windows.Input.Cursors.Arrow };
        var head = new Border
        {
            Background = CheckBrush("Surface"), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, first ? 0 : 20, 0, 10),
            Child = new Grid
            {
                Children =
                {
                    backing,
                    new Border
                    {
                        Background = Wash(0x1F), BorderBrush = Wash(0x59), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                        Padding = new Thickness(10, 9, 14, 9), Child = new DockPanel { LastChildFill = true, Children = { bar, note, title } },
                    },
                },
            },
            RenderTransform = new TranslateTransform(),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = new ListingHeadInfo(words, chevron) { Backing = backing },
        };
        head.MouseLeftButtonUp += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, backing)) ListingHead_Click(head); // a click on the backing between two bars does nothing
            e.Handled = true;
        };
        Panel.SetZIndex(head, 1);
        _listingHeads.Add(head);
        return head;
    }

    /// <summary>
    /// The stacked headings (Dillon 12-07 07:1x UTC: "Something I'd want as well is for the actual like section headers to stack at the bottom. ... let's
    /// say we're looking at the worse than yours section, but you see about as good and better than yours, and if you click it, it like jumps to that
    /// section. ... And then same thing, if I jump down and now like worse than yours is above, it should stay at the top."): as the listings scroll, the
    /// headings of the groups above the view stay stacked at the column's top, in their order, and those of the groups below it stay stacked at its
    /// bottom; each is moved by a render transform (no layout change, nothing else on the page touched).
    /// CLAUDE-CHOICE(listing-group-sticky): every heading above the view stays at the top, the one above the group in view last (before 12-07 only the
    /// group in view was named, pushed up by the next) | IMPLIES: the column always shows all three headings - up to about 3 x 46 px of it at the top and
    /// bottom together; the cards scroll under them.
    /// CLAUDE-CHOICE(listing-heads-stack-gap): stacked headings sit 4 px apart (their own margins of 20 / 10 px are left out while stacked) | IMPLIES:
    /// since UL15-1 (12-07) the 4 px between two stacked headings is the stack's backing, not the cards (listing-stack-backing).
    /// </summary>
    void HookListingHeads()
    {
        if (_listingHeadsHooked || CheckListings.Parent is not ScrollViewer viewer) return;
        _listingHeadsHooked = true;
        viewer.ScrollChanged += (_, _) => PinListingHeads(viewer);
    }

    const double ListingHeadGap = 4;

    void PinListingHeads(ScrollViewer viewer)
    {
        var offset = viewer.VerticalOffset;
        var view = viewer.ViewportHeight;
        var heads = _listingHeads.Where(h => h.RenderTransform is TranslateTransform && VisualTreeHelper.GetParent(h) == CheckListings).ToList();
        for (var i = 0; i < heads.Count; i++)
        {
            var head = heads[i];
            var move = (TranslateTransform)head.RenderTransform;
            var top = VisualTreeHelper.GetOffset(head).Y;
            var above = heads.Take(i).Sum(h => h.ActualHeight + ListingHeadGap);
            var below = heads.Skip(i + 1).Sum(h => h.ActualHeight + ListingHeadGap);
            // Never above its place under the headings stacked over it; never below the room left for those stacked under it.
            var y = Math.Min(Math.Max(top, offset + above), offset + view - below - head.ActualHeight);
            move.Y = y - top;
        }
        BackListingStacks(heads);
        // The log after the layout, so the backing just shown is drawn and hit where it is (Claude's check runs only).
        if (TestMode) _ = Dispatcher.BeginInvoke(() => LogListingHeads(viewer), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A heading's side: 1 stacked at the top, -1 stacked at the bottom, 0 in its own place.</summary>
    static int ListingHeadSide(FrameworkElement head) =>
        head.RenderTransform is TranslateTransform { Y: var moved } && Math.Abs(moved) > 0.5 ? Math.Sign(moved) : 0;

    /// <summary>A heading's top as drawn, in the listings column (its place plus its move).</summary>
    static double ListingHeadTop(FrameworkElement head) =>
        VisualTreeHelper.GetOffset(head).Y + (head.RenderTransform is TranslateTransform move ? move.Y : 0);

    /// <summary>
    /// UL15-1 (the UI lead, 12-07, on p0_fixture15e.png: "the card behind shows through that gap ... and the card's edge shows below the last bar"; its
    /// fix: "one solid backing in the panel's colour behind the whole stack, covering the gaps between and below the bars ... so the list passes under
    /// all of it"): each stack, at the top and at the bottom, gets one backing behind all of its headings.
    /// CLAUDE-CHOICE(listing-stack-backing): the backing is a square-cornered block of the Surface token (#15161B, the headings' own opaque base; the
    /// card's glass is see-through, so no solid colour is exactly it) drawn by the stack's first heading, from its top to the last stacked heading's
    /// bottom - it fills the 4 px gaps and the headings' round corners; the headings after it draw over it; a click on it (between two bars) does
    /// nothing | IMPLIES: a stack reads as one solid block whose top and bottom edges are straight; nothing of the cards shows inside it; a heading in
    /// its own place has no backing (its round corners show the cards beside it, as before).
    /// </summary>
    static void BackListingStacks(List<FrameworkElement> heads)
    {
        foreach (var head in heads)
            if (head.Tag is ListingHeadInfo { Backing: { } backing }) backing.Visibility = Visibility.Collapsed;
        foreach (var side in new[] { 1, -1 })
        {
            var stack = heads.Where(h => ListingHeadSide(h) == side).ToList();
            if (stack.Count == 0 || stack[0].Tag is not ListingHeadInfo { Backing: { } first }) continue;
            var below = ListingHeadTop(stack[^1]) + stack[^1].ActualHeight - (ListingHeadTop(stack[0]) + stack[0].ActualHeight);
            first.Margin = new Thickness(0, 0, 0, -Math.Max(0, below)); // a negative margin: it reaches past its own heading, under the next ones
            first.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Claude's check runs only: each stack's span, and how many points in its gaps and round corners land on the stack (its headings or its
    /// backing), not on a card - "k of k" is the fix seen working.</summary>
    string ListingStacksCover(List<FrameworkElement> heads)
    {
        var parts = new List<string>();
        var width = CheckListings.ActualWidth;
        foreach (var (side, name) in new[] { (1, "top"), (-1, "bottom") })
        {
            var stack = heads.Where(h => ListingHeadSide(h) == side).ToList();
            if (stack.Count == 0) continue;
            var points = new List<Point>();
            for (var i = 0; i < stack.Count; i++)
            {
                var top = ListingHeadTop(stack[i]);
                var bottom = top + stack[i].ActualHeight;
                points.Add(new Point(1.5, top + 1.5)); // its round corners
                points.Add(new Point(width - 1.5, top + 1.5));
                points.Add(new Point(1.5, bottom - 1.5));
                points.Add(new Point(width - 1.5, bottom - 1.5));
                if (i + 1 < stack.Count) points.Add(new Point(width / 2, (bottom + ListingHeadTop(stack[i + 1])) / 2)); // the gap under it
            }
            bool OnStack(Point p)
            {
                for (var d = CheckListings.InputHitTest(p) as DependencyObject; d != null && d != CheckListings; d = VisualTreeHelper.GetParent(d))
                    if (d is FrameworkElement f && stack.Contains(f)) return true;
                return false;
            }
            var covered = points.Count(OnStack);
            parts.Add($"{name} stack of {stack.Count} at y {ListingHeadTop(stack[0]):0}-{ListingHeadTop(stack[^1]) + stack[^1].ActualHeight:0}: " +
                      $"{covered} of {points.Count} gap and corner points on it{(covered == points.Count ? "" : " - CARD SHOWS THROUGH")}");
        }
        return parts.Count == 0 ? "no stack" : string.Join("; ", parts);
    }

    /// <summary>A heading's group: its words, its fold arrow and the group's cards (or its "none").</summary>
    sealed class ListingHeadInfo(string words, TextBlock chevron)
    {
        public string Words { get; } = words;
        public TextBlock Chevron { get; } = chevron;
        /// <summary>Its stack's backing, shown while it is the first heading of a stack (UL15-1, listing-stack-backing).</summary>
        public Border? Backing { get; init; }
        public UIElement? Body { get; set; }
        public bool Folded { get; set; }
    }

    static string ListingChevron(bool folded) => ((char)(folded ? 0xE76C : 0xE70D)).ToString(); // Segoe Fluent ChevronRight / ChevronDown

    /// <summary>
    /// The groups he folded, by their words ("Worse than yours"), Dillon 12-07 07:1x UTC: "when you click these worse than yours, about as good, and better
    /// than yours, it should collapse the sections".
    /// CLAUDE-CHOICE(listing-group-fold-kept): a fold is kept for every item he checks while the app runs (not saved; a new start opens all three) |
    /// IMPLIES: a group he never reads stays folded as he moves through his checks.
    /// </summary>
    readonly HashSet<string> _foldedListingGroups = new(StringComparer.Ordinal);
    bool _listingFoldsSeeded;

    /// <summary>
    /// A group drawn folded or open: its cards (or "none") hidden or shown, its arrow.
    /// CLAUDE-CHOICE(listing-group-folded-look): a folded group keeps its whole heading - its count in the pill, its note - with the arrow turned right;
    /// its cards (or its "none") are hidden | IMPLIES: a folded group still says how many listings it holds.
    /// </summary>
    void ShowListingGroupFolded(FrameworkElement head, UIElement body, bool folded)
    {
        if (TestMode && !_listingFoldsSeeded)
        {
            // CLAUDE-CHOICE(listing-check-fold): POE2PT_LISTINGS_FOLD=<group>[;<group>...] ("Worse", "About", "Better" - a group's words' start), Claude's check
            // runs only (TestMode), folds those groups as a click does | IMPLIES: nothing in his app.
            _listingFoldsSeeded = true;
            if (Environment.GetEnvironmentVariable("POE2PT_LISTINGS_FOLD") is { Length: > 0 } ask)
                foreach (var part in ask.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    foreach (var words in new[] { ListingGrades.Worse, "About as good", ListingGrades.Better })
                        if (words.StartsWith(part, StringComparison.OrdinalIgnoreCase)) _foldedListingGroups.Add(words);
            if (head.Tag is ListingHeadInfo first) folded = _foldedListingGroups.Contains(first.Words);
        }
        if (head.Tag is not ListingHeadInfo info) return;
        info.Body = body;
        info.Folded = folded;
        info.Chevron.Text = ListingChevron(folded);
        body.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// A click on a group's heading.
    /// CLAUDE-CHOICE(listing-head-clicks): a heading in its own place in the list folds or opens its group; a heading stacked at the top or the bottom jumps
    /// to its group - the list scrolled so the heading sits in its own place just under the headings stacked above it - and opens it first when it is
    /// folded | IMPLIES: one click on a stacked heading jumps, a second (now in its place) folds; the group in view's own heading, stacked at the top
    /// once its cards scroll under it, jumps back to the group's first cards.
    /// </summary>
    void ListingHead_Click(FrameworkElement head)
    {
        if (head.Tag is not ListingHeadInfo info || info.Body is null || CheckListings.Parent is not ScrollViewer viewer) return;
        var stacked = head.RenderTransform is TranslateTransform { Y: var moved } && Math.Abs(moved) > 0.5;
        if (!stacked)
        {
            ToggleListingGroup(head, info, !info.Folded);
            return;
        }
        if (info.Folded) ToggleListingGroup(head, info, false);
        CheckListings.UpdateLayout();
        viewer.ScrollToVerticalOffset(ListingJumpOffset(head));
    }

    void ToggleListingGroup(FrameworkElement head, ListingHeadInfo info, bool folded)
    {
        if (folded) _foldedListingGroups.Add(info.Words);
        else _foldedListingGroups.Remove(info.Words);
        void Pin()
        {
            if (CheckListings.Parent is ScrollViewer viewer)
                _ = Dispatcher.BeginInvoke(() => PinListingHeads(viewer), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        // T166 (his pick A: "every fold and editor closes as smoothly as it opens"): his click folds a group's cards away (Theme.Motion.ExpandOut) and
        // opens them by growing (ExpandIn); a group drawn folded or open (a new check, a redraw) is as before, at once.
        if (folded && info.Body is FrameworkElement { IsVisible: true } closing)
        {
            ShowListingGroupFolded(head, closing, false);
            info.Folded = true;
            info.Chevron.Text = ListingChevron(true);
            Theme.Motion.ExpandOut(closing, () =>
            {
                if (info.Folded && ReferenceEquals(info.Body, closing)) closing.Visibility = Visibility.Collapsed;
                Pin();
            });
            return;
        }
        ShowListingGroupFolded(head, info.Body!, folded);
        if (!folded && info.Body is FrameworkElement opening) Theme.Motion.ExpandIn(opening);
        Pin();
    }

    /// <summary>Where a jump to a heading's group scrolls: the heading in its own place, under the headings stacked above it.</summary>
    double ListingJumpOffset(FrameworkElement head)
    {
        var heads = _listingHeads.Where(h => VisualTreeHelper.GetParent(h) == CheckListings).ToList();
        var above = heads.TakeWhile(h => h != head).Sum(h => h.ActualHeight + ListingHeadGap);
        return Math.Max(0, VisualTreeHelper.GetOffset(head).Y - above);
    }

    string _listingHeadsLogged = "";

    /// <summary>Claude's check runs only: each heading's place and what a click on it does, logged when that changes.</summary>
    void LogListingHeads(ScrollViewer viewer)
    {
        var heads = _listingHeads.Where(h => h.RenderTransform is TranslateTransform && VisualTreeHelper.GetParent(h) == CheckListings).ToList();
        var line = string.Join("; ", heads.Select(h =>
        {
            var info = (ListingHeadInfo)h.Tag;
            var moved = ((TranslateTransform)h.RenderTransform).Y;
            var place = Math.Abs(moved) <= 0.5 ? "in its place" : moved > 0 ? "stacked at the top" : "stacked at the bottom";
            var click = Math.Abs(moved) <= 0.5 ? (info.Folded ? "a click opens it" : "a click folds it")
                : $"a click {(info.Folded ? "opens it and " : "")}jumps to it (scroll {ListingJumpOffset(h):0})";
            return $"{info.Words}{(info.Folded ? " (folded)" : "")} {place} - {click}";
        })) + " | STACK BACKING: " + ListingStacksCover(heads);
        if (line == _listingHeadsLogged) return;
        _listingHeadsLogged = line;
        Log.Info($"Listing heads at scroll {viewer.VerticalOffset:0} of {viewer.ExtentHeight:0} (view {viewer.ViewportHeight:0}): {line}");
    }

    /// <summary>
    /// How many listing cards sit side by side in the listings column. CLAUDE-CHOICE(listings-grid): one per 640 pixels of the column's width (at least
    /// one) - 01l's one card a row at 1920 wide, two on a wider window (Dillon 12-06 03:26: "the listings are sort of more important than the actual
    /// item. Plus we have a ton of dead space").
    /// </summary>
    static int ListingColumns(double width) => Math.Max(1, (int)(width / 640));

    /// <summary>The price whose listings the column shows (CLAUDE-CHOICE(listings-source), above): normalized, else tier floor, else as is.</summary>
    static PriceResult? ListingSource(CheckEntry entry) =>
        entry.Normalized is { Kind: not "error", Listings.Count: > 0 } normalized ? normalized
        : entry.Floor is { Kind: not "error", Listings.Count: > 0 } floor ? floor
        : entry.AsIs ?? entry.Primary;

    /// <summary>What his last Travel to hideout or Whisper press on a price check listing said, by listing id (round 49): a redraw shows it again.</summary>
    readonly Dictionary<string, string> _listingActed = new(StringComparer.Ordinal);

    /// <summary>
    /// His Travel to hideout or Whisper press on a price check listing (round 49): both of its buttons off while it goes, the line under the counts says
    /// what is happening and then what happened (LiveSearchService.ListingActionAsync); a whisper the site could not send is put on the clipboard.
    /// </summary>
    async void ListingAct(Listing l, string searchId, bool travel, Button pressed, Button other, TextBlock line)
    {
        if (_live is null)
        {
            ShowListingAct(line, "not sent: the trade site connection has not started");
            return;
        }
        pressed.IsEnabled = other.IsEnabled = false;
        ShowListingAct(line, travel ? "sending Travel to Hideout ..." : "sending Direct Whisper ...");
        string text;
        try
        {
            var (said, copy) = await _live.ListingActionAsync(searchId, l, travel);
            text = said;
            if (copy is not null)
            {
                try { global::System.Windows.Clipboard.SetText(copy); }
                catch (Exception ex) { text = $"whisper not copied: the clipboard was busy ({ex.Message.TrimEnd('.')}) - press Whisper again"; }
            }
        }
        catch (Exception ex)
        {
            text = "not sent: " + ex.Message;
            Log.Warn($"Price check listing {l.Item.DisplayName}: {(travel ? "Travel" : "Whisper")} failed - {ex.Message}");
        }
        finally { pressed.IsEnabled = other.IsEnabled = true; }
        text = $"{text} (your click, {DateTime.Now:HH:mm:ss})";
        _listingActed[l.Id] = text;
        ShowListingAct(line, text);
    }

    /// <summary>The line under a listing's counts after a press: green when it went (travelling, whispered, copied), red when refused or gone, else muted.</summary>
    void ShowListingAct(TextBlock line, string text)
    {
        line.Text = text;
        line.Visibility = Visibility.Visible;
        line.Foreground = text.StartsWith("travelling", StringComparison.Ordinal) || text.StartsWith("whispered", StringComparison.Ordinal)
                          || text.StartsWith("whisper copied", StringComparison.Ordinal) ? VerdictBrush(ListingGrades.BetterVerdict)
            : text.StartsWith("sending", StringComparison.Ordinal) || text.StartsWith("no ", StringComparison.Ordinal) ? Muted()
            : VerdictBrush(ListingGrades.WorseVerdict);
    }

    /// <summary>
    /// One listing as 01l draws it - the whole item, as Item search's finds: its picture with its marks, its name in its rarity's colour with the base
    /// in grey, its Crafted / Fractured / Corrupted chips, "1 better · 0 as good · 1 worse · seller · listed 18 h ago", its price on a chip with the
    /// currency's orb; its figures (each measured one beside yours), quality, item level, sockets and requirements; its prefixes and suffixes with their
    /// tiers; each measured line beside yours with its verdict (his 02:18: "if they're worse than yours, it should flag them. If it's as good as yours,
    /// it should flag them"; 03:26: "an icon and colored text").
    /// </summary>
    Border CheckListingCard(ListingGrades.Graded g, TradeItem yours, bool ironRunes = false, string searchId = "", bool cheapestBetter = false)
    {
        var l = g.Listing;
        var it = l.Item;
        var muted = Muted();
        var faint = CheckBrush("OnSurfaceFaint");
        var outline = CheckBrush("Outline");
        var states = new List<(string Glyph, string Brush, string Label)>();
        if (it.Corrupted) states.Add(("", "VerdictWorse", "Corrupted"));
        if (it.Fractured || it.HasFracturedLine) states.Add(("", "VerdictEven", "Fractured"));
        if (it.HasCraftedLine) states.Add(("", "AccentTeal", "Crafted"));
        var card = new StackPanel();

        // The head: the square, the name, the counts; the price on the right.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var priceBox = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
        if (l.Price is { } pr)
        {
            var chip = CheckCurrencyChip(MonCurrencyNames.GetValueOrDefault(pr.Currency) ?? "", pr.Amount.ToString("0.##", CultureInfo.InvariantCulture),
                CurrencyBrush(pr.Currency), 11, FontWeights.SemiBold);
            chip.Height = 28;
            chip.ToolTip = $"{pr.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {pr.Currency}" + (g.Ex is { } e0 ? $" ({_e.Format(e0)})" : "");
            chip.HorizontalAlignment = HorizontalAlignment.Right;
            priceBox.Children.Add(chip);
            // CLAUDE-CHOICE(listing-worth-note): a price in another currency than "Prices in" shows its worth under the chip (01l's Vaal Orb "5.69 ex").
            if (g.Ex is { } ex && !SameUnit(pr.Currency, _e.FormatUnit(ex)))
                priceBox.Children.Add(new TextBlock { Text = _e.Format(ex), FontSize = 10, Foreground = faint, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) });
        }
        else priceBox.Children.Add(new TextBlock { Text = "no price", FontSize = 11, Foreground = faint });
        // cheapest-better-flag (round 96): this one is better than his and the cheapest shown.
        if (cheapestBetter)
            priceBox.Children.Add(new TextBlock { Text = "cheapest of all", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = CheckBrush("VerdictBetter"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 0, 0) });
        // Round 49 (Dillon 12-15: "can we put buttons on the listings here for travel to hideout and direct whisper?"): Travel to hideout and Whisper
        // under the price, on every listing of a price that made a trade search (ListingAct).
        // CLAUDE-CHOICE(listing-act-both-buttons): both buttons on every listing - which one a listing takes is only known once it is fetched signed in
        // (the price search is anonymous) - and the press that does not fit says which does | IMPLIES: an in person listing's Travel says "press Whisper".
        var actLine = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
        if (searchId.Length > 0 && l.Id.Length > 0)
        {
            Button Act(string label, string tip) => new()
            {
                Content = label, ToolTip = tip, Height = 24, MinHeight = 0, Width = 124, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 6, 0, 0), FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var travelButton = Act("Travel to hideout", "The trade site's Travel to Hideout for this listing (an instant buyout one): it is fetched again signed in as you, " +
                "then the site moves your character to the seller's hideout. You must be signed in on the Item search page and in the game.");
            var whisperButton = Act("Whisper", "The trade site's Direct Whisper for this listing (an in person one): it is fetched again signed in as you, then the site " +
                "sends the seller the listing's whisper from your character. A seller who is offline gets no Direct Whisper: the whisper is copied for you to paste.");
            travelButton.Click += (_, _) => ListingAct(l, searchId, travel: true, travelButton, whisperButton, actLine);
            whisperButton.Click += (_, _) => ListingAct(l, searchId, travel: false, whisperButton, travelButton, actLine);
            priceBox.Children.Add(travelButton);
            priceBox.Children.Add(whisperButton);
            if (_listingActed.TryGetValue(l.Id, out var said)) ShowListingAct(actLine, said); // what the last press said, kept across a redraw
        }
        DockPanel.SetDock(priceBox, Dock.Right);
        head.Children.Add(priceBox);
        var square = CheckItemSquare(it, 56, states);
        square.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(square, Dock.Left);
        head.Children.Add(square);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new WrapPanel();
        var nameText = new TextBlock { FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), TextWrapping = TextWrapping.Wrap };
        var shownName = it.Name.Length > 0 ? it.Name : it.TypeLine.Length > 0 ? it.TypeLine : it.BaseType;
        nameText.Inlines.Add(new System.Windows.Documents.Run(shownName) { FontWeight = FontWeights.SemiBold, Foreground = CheckRarity(it.Rarity) });
        // The base in grey after the name in its rarity's colour, as Item search's finds draw it.
        if (it.BaseType.Length > 0 && it.BaseType != shownName) nameText.Inlines.Add(new System.Windows.Documents.Run("  " + it.BaseType) { FontSize = 13, Foreground = muted });
        title.Children.Add(nameText);
        foreach (var (glyph, brush, label) in states)
        {
            var fore = CheckBrush(brush);
            title.Children.Add(new Border
            {
                Background = CheckBrush("CheckBadgeBack"), BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 1, 8, 1), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, Foreground = fore, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) },
                        new TextBlock { Text = label, FontSize = 10, Foreground = fore, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            });
        }
        names.Children.Add(title);
        // The counts, each in its verdict's colour (Dillon 12-06 03:26, below), then the seller and when it was listed.
        var counts = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        // A weapon's damage per second against yours comes first: it alone put the listing in its group (weapon-dps-decides).
        if (g.DpsChange is { } change && g.Rows.FirstOrDefault(r => r.Measure.Figure == "dps") is { } dpsRow)
        {
            var percent = Math.Round(change, MidpointRounding.AwayFromZero);
            counts.Inlines.Add(new System.Windows.Documents.Run(percent == 0 ? "same DPS" : $"{Math.Abs(percent).ToString("N0", CultureInfo.InvariantCulture)}% {(percent > 0 ? "more" : "less")} DPS")
            {
                Foreground = VerdictBrush(dpsRow.Verdict), FontWeight = FontWeights.SemiBold,
                ToolTip = $"{CheckNumber(dpsRow.Theirs)} damage per second, physical and elemental together, against your {CheckNumber(dpsRow.Yours)}. This alone decides which group it is in.",
            });
            counts.Inlines.Add(new System.Windows.Documents.Run(" · ") { Foreground = muted });
        }
        counts.Inlines.Add(new System.Windows.Documents.Run($"{g.BetterCount} better") { Foreground = g.BetterCount > 0 ? VerdictBrush(ListingGrades.BetterVerdict) : muted });
        counts.Inlines.Add(new System.Windows.Documents.Run(" · ") { Foreground = muted });
        counts.Inlines.Add(new System.Windows.Documents.Run($"{g.AsGoodCount} as good") { Foreground = muted });
        counts.Inlines.Add(new System.Windows.Documents.Run(" · ") { Foreground = muted });
        counts.Inlines.Add(new System.Windows.Documents.Run($"{g.WorseCount} worse") { Foreground = g.WorseCount > 0 ? VerdictBrush(ListingGrades.WorseVerdict) : muted });
        counts.Inlines.Add(new System.Windows.Documents.Run($" · {(l.Account.Length > 0 ? l.Account : "seller not shown")} · {CheckAgo(l.IndexedUtc)}") { Foreground = faint });
        names.Children.Add(counts);
        names.Children.Add(actLine);
        // Round 74 (gold-tier-miss, Dillon 12-18 06:49 UTC: "if it's a gold star thing, it needs to be of that tier"): the gold-star and Exact lines it is
        // below his tier on, which put it in Worse than yours.
        if (g.BelowYourTier.Count > 0)
            names.Children.Add(new TextBlock
            {
                FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Foreground = VerdictBrush(ListingGrades.WorseVerdict),
                Text = "▼ Below your tier: " + string.Join("; ", g.BelowYourTier),
                ToolTip = "A gold-star line of yours, or a line you pressed Exact on, that this listing has at a lower tier than yours (a resistance total: under "
                          + "the least of your lines' tiers). Below your tier on any of them puts it in Worse than yours, whatever its other lines.",
            });
        // T54: a listing with more gold-star lines than his item names the gold lines he has none of (ListingGrades.Grade put it in Better than yours).
        if (g.GoldTheirs > g.GoldYours && g.GoldYours >= 0)
        {
            var gold = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            gold.Inlines.Add(new System.Windows.Documents.Run("★ ") { Foreground = StarGold });
            var more = g.GoldTheirs - g.GoldYours;
            gold.Inlines.Add(new System.Windows.Documents.Run($"{more} more gold-star line{(more == 1 ? "" : "s")} than yours ({g.GoldTheirs}, yours {g.GoldYours})")
            {
                Foreground = VerdictBrush(ListingGrades.BetterVerdict), FontWeight = FontWeights.SemiBold,
            });
            if (g.ExtraGold.Count > 0) gold.Inlines.Add(new System.Windows.Documents.Run(": " + string.Join("; ", g.ExtraGold)) { Foreground = CheckBrush("Mod") });
            gold.ToolTip = (g.BetterByGold ? "In Better than yours for its gold-star lines alone: its measures would have put it elsewhere. " : "")
                           + "A line is gold as yours are: its stars.json star for the class, else gold when the catalogue gives it at its tier.";
            names.Children.Add(gold);
        }
        head.Children.Add(names);
        card.Children.Add(head);

        // The body: its figures on the left (230 wide, as 01l), its lines on the right.
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // Two columns, each row as tall as its own cells (01l's box).
        var figures = new FigureGrid { Margin = new Thickness(12, 8, 12, 2) };
        StackPanel Cell(string label, string value, Brush brush, string sub = "")
        {
            var c = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            c.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.Medium, Foreground = muted });
            c.Children.Add(new TextBlock { Text = value, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = brush, Margin = new Thickness(0, 2, 0, 0) });
            // Round 45: the sub wraps ("yours 1650 at 20%, Iron Runes" is wider than a cell).
            if (sub.Length > 0) c.Children.Add(new TextBlock { Text = sub, FontSize = 10, Foreground = faint, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap });
            return c;
        }
        // Each figure measured beside yours, in its verdict's colour; the listing's other damage and defences plain.
        var waystone = WaystoneStats.TierOf(it) is not null; // round 60: its three numbers, no quality or sockets, its lines in one list without tiers
        var figureRows = g.Rows.Where(r => r.Measure.Figure.Length > 0).ToList();
        foreach (var r in figureRows)
        {
            // His copied item's figure is compared at 20% quality, as the trade site counts every listing's (RuneAdjust.AsSite); the cell says so on hover.
            var atSite = !waystone && r.Measure.Figure != "edps" && RuneAdjust.RaisedToSite(yours);
            // Round 45: with Greater Iron Runes, both numbers are counted so (theirs by its own sockets), and the cell says it.
            var iron = !waystone && ironRunes && r.Measure.Figure != "edps" && r.Measure.Basis.Length == 0;
            // Round 89: a figure counted on his box's basis (Measure.Basis) says so - "your box 667, runes counted" - and a row that follows his box too.
            var basisWords = r.Measure.Basis switch { "site" => ", runes counted", "bare" => ", without runes", "iron" => ", Iron Runes", _ => "" };
            var mineWords = r.Measure.Set is not null ? $"your box {CheckNumber(r.Yours)}" : $"yours {CheckNumber(r.Yours)}{(atSite ? " at 20%" : "")}";
            var cell = Cell(FigureLabel(r.Measure.Figure).Replace("Monster Effectiveness", "Effectiveness"), waystone ? $"+{r.Theirs ?? 0:0}%" : CheckNumber(r.Theirs), r.Verdict.Length > 0 ? VerdictBrush(r.Verdict) : TextColour(),
                r.Yours is not null ? $"{mineWords}{basisWords}{(iron ? ", Iron Runes" : "")}" : "");
            var tips = new List<string>();
            if (r.Measure.Set is not null) tips.Add("Your At least box's number: every listing is measured against it.");
            if (r.Measure.Basis.Length > 0)
                tips.Add(r.Measure.Basis switch
                {
                    "site" => "Both counted with their runes, at 20% quality - as the trade site shows each listing, and as the number you picked.",
                    "bare" => "Both counted without their runes, at 20% quality - as the number you picked.",
                    _ => $"Both counted with a Greater Iron Rune ({RuneAdjust.GreaterIronRune:0}%) in each rune socket, at 20% quality - as the number you picked.",
                });
            else if (atSite) tips.Add($"Yours counted at 20% quality, as the trade site counts every listing (your copy is at {yours.Quality}%).");
            if (iron) tips.Add($"Both counted with a Greater Iron Rune ({RuneAdjust.GreaterIronRune:0}%) in each rune socket it has or Artificer's Orbs can give it: yours {RuneAdjust.IronRuneSockets(yours)}, theirs {RuneAdjust.IronRuneSockets(g.Listing.Item)}.");
            if (tips.Count > 0) cell.ToolTip = string.Join("\n", tips);
            figures.Children.Add(cell);
        }
        var measuredFigures = figureRows.Select(r => r.Measure.Figure).ToHashSet();
        foreach (var (figure, value) in new[] { ("dps", it.IsWeapon ? it.Dps : null), ("es", it.EnergyShield), ("ar", it.Armour), ("ev", it.Evasion) })
            if (value is > 0 && !measuredFigures.Contains(figure))
                figures.Children.Add(Cell(FigureLabel(figure), CheckNumber(value), TextColour()));
        if (!waystone) figures.Children.Add(Cell("Quality", $"{it.Quality}%", it.Quality > 0 ? TextColour() : faint));
        figures.Children.Add(Cell("Item level", it.ItemLevel > 0 ? it.ItemLevel.ToString(CultureInfo.InvariantCulture) : "-", TextColour()));
        if (!waystone) figures.Children.Add(CheckSocketsCell(it));
        var needs = Requirements(it);
        var requires = new DockPanel { Margin = new Thickness(12, 6, 12, 6) };
        var needsText = new TextBlock { Text = needs.Length > 0 ? needs : "none", FontSize = 11, FontWeight = FontWeights.Medium, Foreground = needs.Length > 0 ? TextColour() : faint };
        DockPanel.SetDock(needsText, Dock.Right);
        requires.Children.Add(needsText);
        requires.Children.Add(new TextBlock { Text = "Requires", FontSize = 11, FontWeight = FontWeights.Medium, Foreground = muted });
        var left = new Border
        {
            BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), VerticalAlignment = VerticalAlignment.Top,
            Child = waystone ? figures : new StackPanel
            {
                Children = { figures, new Border { BorderBrush = outline, BorderThickness = new Thickness(0, 1, 0, 0), Child = requires } },
            },
        };
        body.Children.Add(left);

        var lines = new StackPanel();
        Grid.SetColumn(lines, 2);
        var affixes = it.Mods.Where(IsAffixLine).ToList();
        var (maxPrefixes, maxSuffixes) = SlotsOf(it.Rarity);
        var (prefixes, suffixes, _) = FilledSlots(it);
        void Group(string heading, IEnumerable<ItemMod> mods, bool tiers)
        {
            var list = mods.ToList();
            var top = new DockPanel { Margin = new Thickness(4, lines.Children.Count == 0 ? 0 : 8, 4, 3) };
            if (tiers)
            {
                var t = new TextBlock { Text = "TIER", FontSize = 10, FontWeight = FontWeights.Medium, Foreground = muted };
                DockPanel.SetDock(t, Dock.Right);
                top.Children.Add(t);
            }
            top.Children.Add(new TextBlock { Text = heading.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.Medium, Foreground = muted });
            lines.Children.Add(top);
            var rows = new StackPanel();
            if (list.Count == 0) rows.Children.Add(new Border { Padding = new Thickness(12, 5, 12, 5), Child = new TextBlock { Text = "none", FontSize = 12.5, Foreground = faint } });
            foreach (var mod in list)
            {
                var row = new DockPanel();
                var tier = waystone ? "" : mod.Tiers.Count > 1 ? string.Join(" + ", mod.Tiers.Select(t => t.Number > 0 ? $"T{t.Number}" : "?"))
                    : mod.Tiers.Count == 1 && mod.Tiers[0].Number > 0 ? $"T{mod.Tiers[0].Number}" : "";
                var chipText = mod.Cultivated ? "Cultivated" : tier.Length > 0 ? tier : mod.Kind == "crafted" ? "Crafted" : "";
                if (chipText.Length > 0)
                {
                    var chip = CheckChip(chipText, mod.Cultivated ? CheckBrush("AccentViolet") : chipText == "Crafted" ? CheckBrush("AccentTeal") : TextColour(), 10);
                    chip.Background = Brushes.Transparent;
                    chip.Margin = new Thickness(8, 0, 0, 0);
                    DockPanel.SetDock(chip, Dock.Right);
                    row.Children.Add(chip);
                }
                var text = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                text.Inlines.Add(new System.Windows.Documents.Run(mod.Text + (mod.Kind is "explicit" or "fractured" or "crafted" or "desecrated" ? "" : $"  ({mod.Kind})")) { Foreground = CheckBrush("Mod") });
                if (mod.Kind is "fractured" or "crafted")
                    text.Inlines.Add(new System.Windows.Documents.Run(" " + (mod.Kind == "fractured" ? "" : ""))
                    {
                        FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11, Foreground = CheckBrush(mod.Kind == "fractured" ? "VerdictEven" : "AccentTeal"),
                    });
                row.Children.Add(text);
                rows.Children.Add(new Border { Padding = new Thickness(12, 5, 10, 5), Child = row });
            }
            FinishRows(rows);
            lines.Children.Add(new Border { BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"), Child = rows });
        }
        // A rare's or magic item's lines by side (the trade site names each tier "P2" or "S3"); a line with no side, and a unique's lines, in one group.
        if (!waystone && maxPrefixes + maxSuffixes > 0 && affixes.Any(m => SideOf(m).Length > 0))
        {
            Group($"Prefixes {prefixes} of {maxPrefixes}", affixes.Where(m => SideOf(m) == "P"), true);
            Group($"Suffixes {suffixes} of {maxSuffixes}", affixes.Where(m => SideOf(m) == "S"), true);
            if (affixes.Where(m => SideOf(m).Length == 0).ToList() is { Count: > 0 } unsided) Group($"Modifiers {unsided.Count}", unsided, true);
        }
        else Group($"{(it.Rarity == "Unique" ? "Unique modifiers" : "Modifiers")} {affixes.Count}", affixes, !waystone && affixes.Any(m => m.Tiers.Count > 0));
        // CLAUDE-CHOICE(listing-other-lines): the listing's implicit, augment and enchant lines in a last small group, so no line of it is left out (01l's
        // cards show none) | IMPLIES: a card with an implicit or a rune is a group taller.
        // CLAUDE-CHOICE(listing-card-skill-line): round 153, a listing's granted skill line (NotableMatcher.AddSkillLines) is in this group too, the group then
        // named "Implicit, augments, enchants and skills" | IMPLIES: each card shows the listing's skill and its level, ticked or not (the card showed
        // no granted skill before).
        if (it.Mods.Where(m => !IsAffixLine(m) && m.Kind != "pseudo" && !BondedHidden(m.Text)).ToList() is { Count: > 0 } others)
            Group(others.Any(m => m.Kind == "skill") ? "Implicit, augments, enchants and skills" : "Implicit, augments and enchants", others, false);
        // Each measured line beside yours (01l: "▼ +71% total Elemental Resistance  yours 78"): an icon and coloured text (Dillon 12-06 03:26: "So like
        // red would be like a lower tier than yours. Green would be a higher tier than yours. And then gray could just be like same tier sort of thing.").
        // Since round 50 a modifier line's colour is its tier's, as those words say (Dillon 12-15 18:30 UTC: "your calculation for as good is based on
        // numbers, and it needs to be based on tiers"), with both tiers on the row: "150% increased Physical Damage (T3)  yours 155 (T2)". A figure, a total
        // or a line without a tier keeps the band (no-tier-by-number).
        var band = _e.Settings.Pricing.AsGoodPercent.ToString(CultureInfo.InvariantCulture);
        foreach (var r in g.Rows.Where(r => r.Measure.Figure.Length == 0))
        {
            var brush = r.Verdict.Length > 0 ? VerdictBrush(r.Verdict) : TextColour();
            var row = new DockPanel();
            var yoursText = new TextBlock
            {
                Text = $"yours {CheckNumber(r.Yours)}{(r.ByTier ? $" (T{r.TierYours})" : "")}", FontSize = 12.5, Foreground = faint, Margin = new Thickness(8, 0, 0, 0),
            };
            DockPanel.SetDock(yoursText, Dock.Right);
            row.Children.Add(yoursText);
            var sign = new TextBlock { Text = VerdictIcon(r.Verdict).Trim(), FontSize = 10, Foreground = brush, Width = 16, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(sign, Dock.Left);
            row.Children.Add(sign);
            row.Children.Add(new TextBlock
            {
                // Round 154: an OR group's row says it is the group's and which of its lines the listing was judged on (ListingGrades.Row.Via).
                // CLAUDE-CHOICE(or-card-row): "OR · " then that line as the other rows read; a listing with none of them "OR · none of: <lines>" |
                // IMPLIES: the card reads one row for the whole group, its verdict the best of its lines'.
                Text = (r.Measure.AnyOf is { } anyOf ? r.Via is { } via && r.Theirs is not null ? "OR · " + MeasuredText(via, r.Theirs)
                           : "OR · none of: " + string.Join(" / ", anyOf.Select(a => a.Name)) : MeasuredText(r.Measure, r.Theirs))
                       + (r.ByTier ? $" (T{r.TierTheirs})" : ""), FontSize = 12.5, Foreground = brush, TextWrapping = TextWrapping.Wrap,
            });
            lines.Children.Add(new Border
            {
                Background = CheckBrush("Glass"), BorderBrush = outline, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"),
                Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 8, 0, 0), Child = row,
                ToolTip = r.Verdict.Length == 0 ? "Not judged: your item has none of it."
                    : r.ByTier ? $"Judged by tier: T{r.TierTheirs} against your T{r.TierYours}. A higher tier is better, the same tier as good whatever the roll, a lower tier worse."
                    : r.Measure.Name == ListingGrades.SilverMeasureName ? "Judged by the count: more is better, fewer worse, the same as good."
                    : r.Theirs is null ? "Worse: the listing does not have it."
                    : $"Judged by the number (no tier to compare): within {band}% of yours is as good.",
            });
        }
        body.Children.Add(lines);
        card.Children.Add(body);
        return new Border
        {
            Background = CheckBrush("SurfaceRaisedSoft"), BorderBrush = cheapestBetter ? CheckBrush("VerdictBetter") : outline, BorderThickness = new Thickness(cheapestBetter ? 2 : 1),
            CornerRadius = (CornerRadius)FindResource("RadiusLg"), Padding = new Thickness(cheapestBetter ? 15 : 16), Margin = new Thickness(0, 0, 8, 12), Child = card, // a gap on the right too, as cards can sit side by side (listings-grid)
        };
    }

    /// <summary>A measured line with their number in it: "+#% total Elemental Resistance" -> "+71% total Elemental Resistance"; one with no # gets it after;
    /// a listing without the line says "none" ("total Elemental Resistance: none").</summary>
    static string MeasuredText(Measure m, double? theirs) =>
        theirs is null ? $"{m.Name.Replace("+#% ", "").Replace("#", "").Trim()}: none"
        : m.Name.Contains('#') ? m.Name.Replace("#", CheckNumber(theirs)) : $"{m.Name} {CheckNumber(theirs)}";

    /// <summary>
    /// A line with its tier's roll range after its number, as 01l draws a copied line (review P-F8): "+74(70–84) to maximum Energy Shield". The range
    /// is the line's tier's (ModTier.Min / Max: the copy's own range, else RePoE's for its tier).
    /// CLAUDE-CHOICE(range-one-number): a line of one number with one tier gets its tier's range; a line of two numbers gets one range per number when
    /// the copy gave them (6b, group D's checker: "Adds 20(19–23) to 35(31–37) Chaos Damage to Attacks" - a copied line's CopiedLine.Ranges, its one copied
    /// line unchanged; a range of one value is not shown); a line of two mods (a merged or hybrid-summed line) none | IMPLIES: a made unique's two-number
    /// lines (their ModTier holds only the numbers' average range) and a line he changed show without a range; their tiers' ranges are in the hover.
    /// </summary>
    static string RangedText(ItemMod mod, IReadOnlyList<(double Min, double Max)>? ranges = null)
    {
        if (ranges is { Count: > 1 } each && EditNumber.Matches(mod.Text) is { } all && all.Count == each.Count)
        {
            static string R(double v) => Math.Abs(v).ToString("0.##", CultureInfo.InvariantCulture);
            var text = mod.Text;
            for (var k = all.Count - 1; k >= 0; k--)
            {
                var (low, high) = each[k];
                if (low == high) continue;
                var at = all[k].Index + all[k].Length;
                text = $"{text[..at]}({R(Math.Min(Math.Abs(low), Math.Abs(high)))}–{R(Math.Max(Math.Abs(low), Math.Abs(high)))}){text[at..]}";
            }
            return text;
        }
        if (mod.Tiers is not [{ Min: { } lo, Max: { } hi }] || lo == hi) return mod.Text;
        var numbers = EditNumber.Matches(mod.Text);
        if (numbers.Count != 1) return mod.Text;
        var end = numbers[0].Index + numbers[0].Length;
        static string N(double v) => Math.Abs(v).ToString("0.##", CultureInfo.InvariantCulture);
        return $"{mod.Text[..end]}({N(Math.Min(Math.Abs(lo), Math.Abs(hi)))}–{N(Math.Max(Math.Abs(lo), Math.Abs(hi)))}){mod.Text[end..]}";
    }

    /// <summary>A figure's words on a card: "DPS", "Energy Shield" ...</summary>
    static string FigureLabel(string figure) => figure switch
    {
        "dps" => "DPS", "pdps" => "Physical DPS", "edps" => "Elemental DPS", "ar" => "Armour", "ev" => "Evasion", "es" => "Energy Shield",
        _ => WaystoneStats.Figures.FirstOrDefault(f => f.Figure == figure).Name ?? figure,
    };

    /// <summary>What an item requires: "Level 75, 128 Int"; "" when nothing.</summary>
    static string Requirements(TradeItem it)
    {
        var needs = new List<string>();
        if (it.RequiredLevel > 0) needs.Add($"Level {it.RequiredLevel}");
        if (it.RequiredStr > 0) needs.Add($"{it.RequiredStr} Str");
        if (it.RequiredDex > 0) needs.Add($"{it.RequiredDex} Dex");
        if (it.RequiredInt > 0) needs.Add($"{it.RequiredInt} Int");
        return string.Join(", ", needs);
    }

    /// <summary>A card's Sockets cell: the count, a ring per socket (teal when a rune or soul core sits in it, its name on hover), the names under them.</summary>
    StackPanel CheckSocketsCell(TradeItem it)
    {
        var c = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
        var label = new TextBlock { FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Muted() };
        label.Inlines.Add(new System.Windows.Documents.Run("Sockets "));
        label.Inlines.Add(new System.Windows.Documents.Run(it.Sockets.ToString(CultureInfo.InvariantCulture)) { Foreground = TextColour() });
        c.Children.Add(label);
        if (it.Sockets == 0)
        {
            c.Children.Add(new TextBlock { Text = "none", FontSize = 11, Foreground = CheckBrush("OnSurfaceFaint"), Margin = new Thickness(0, 5, 0, 0) });
            return c;
        }
        var rings = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
        var filled = new List<string>();
        for (var k = 0; k < it.Sockets; k++)
        {
            var inIt = k < it.Socketed.Count ? it.Socketed[k].Name : "";
            if (inIt.Length > 0) filled.Add(inIt);
            rings.Children.Add(new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 4, 0), BorderThickness = new Thickness(1),
                Background = inIt.Length > 0 ? CheckBrush("CheckRuneFill") : Brushes.Transparent,
                BorderBrush = inIt.Length > 0 ? CheckBrush("CheckRuneRim") : CheckBrush("OutlineStrong"), ToolTip = inIt.Length > 0 ? inIt : "empty",
            });
        }
        c.Children.Add(rings);
        if (it.BoundSockets is > 0 and var bound) c.ToolTip = SocketBoundWords(bound);
        if (filled.Count > 0) c.Children.Add(new TextBlock { Text = string.Join(", ", filled), FontSize = 10, Foreground = CheckBrush("OnSurfaceFaint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        return c;
    }

    /// <summary>"1 of its sockets holds a socket-bound augment, which cannot be replaced: no rune goes there." (round 58, TradeItem.BoundSockets)</summary>
    static string SocketBoundWords(int bound) =>
        $"{bound} of its sockets hold{(bound == 1 ? "s a socket-bound augment" : " socket-bound augments")}, which cannot be replaced: no rune goes there.";

    /// <summary>True when a trade currency id ("exalted", "divine", "chaos") is the currency Format writes in.</summary>
    static bool SameUnit(string currency, string unit) => currency.Equals(unit, StringComparison.OrdinalIgnoreCase);

    // ---- The page's small pieces of the look ----

    /// <summary>A brush or style from the page's resources (its own see-through colours, then the shared tokens).</summary>
    Brush CheckBrush(string key) => (Brush)PriceCheckPage.FindResource(key);

    /// <summary>A rarity's colour (the design's RarityNormal / Magic / Rare / Unique); anything else the text colour.</summary>
    Brush CheckRarity(string rarity) => rarity switch
    {
        "Normal" => CheckBrush("RarityNormal"),
        "Magic" => CheckBrush("RarityMagic"),
        "Rare" => CheckBrush("RarityRare"),
        "Unique" => CheckBrush("RarityUnique"),
        _ => TextColour(),
    };

    /// <summary>A currency's colour on a price (the design's CurrencyExalted / Divine / Chaos; a Vaal Orb red, as 01l); anything else the text colour.</summary>
    Brush CurrencyBrush(string currency) => currency.ToLowerInvariant() switch
    {
        "exalted" or "ex" => CheckBrush("CurrencyExalted"),
        "divine" or "div" => CheckBrush("CurrencyDivine"),
        "chaos" => CheckBrush("CurrencyChaos"),
        "vaal" => CheckBrush("VerdictWorse"),
        _ => TextColour(),
    };

    /// <summary>A small rounded chip (a tier, "Total"): surface-raised under an outline.</summary>
    Border CheckChip(string text, Brush fore, double size) => new()
    {
        Background = CheckBrush("CheckChipFill"), BorderBrush = CheckBrush("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
        Padding = new Thickness(8, 1, 8, 1), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = size, Foreground = fore, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>A price chip: the currency's orb (when the game's picture comes) and a text in the currency's colour.</summary>
    Border CheckCurrencyChip(string currencyName, string text, Brush fore, double size, FontWeight weight)
    {
        var orb = CheckOrb(currencyName, 16);
        return new Border
        {
            Background = CheckBrush("CheckChipFill"), BorderBrush = CheckBrush("OutlineStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Height = 24, Padding = new Thickness(8, 0, 10, 0),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { orb, new TextBlock { Text = text, FontSize = size, FontWeight = weight, Foreground = fore, VerticalAlignment = VerticalAlignment.Center } },
            },
        };
    }

    /// <summary>
    /// An item's square: its picture from the game's files in its rarity's ring (the name's first letter until it comes), its marks (corrupted,
    /// fractured, crafted) on small badges at its top right, as the Price monitor's cards.
    /// </summary>
    FrameworkElement CheckItemSquare(TradeItem item, double size, List<(string Glyph, string Brush, string Label)> states)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        var frame = new Border
        {
            CornerRadius = (CornerRadius)FindResource("RadiusMd"), Background = CheckBrush("CheckSquareFill"), BorderBrush = CheckRarity(item.Rarity),
            BorderThickness = new Thickness(2),
            Child = new TextBlock
            {
                Text = MonitorRow.LetterOf(item.Name.Length > 0 ? item.Name : item.BaseType), FontSize = 18, FontWeight = FontWeights.SemiBold,
                Foreground = CheckRarity(item.Rarity), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        g.Children.Add(frame);
        CheckItemArt(item, picture =>
        {
            var image = new Image { Source = picture, Stretch = Stretch.Uniform, Margin = new Thickness(3) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            frame.Child = image;
        });
        if (states.Count > 0)
        {
            var badges = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -8, -8, 0),
            };
            foreach (var (glyph, brush, label) in states)
                badges.Children.Add(new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = CheckBrush("Canvas"), BorderBrush = CheckBrush("OutlineStrong"),
                    BorderThickness = new Thickness(1), Margin = new Thickness(2, 0, 0, 0), ToolTip = label,
                    Child = new TextBlock
                    {
                        Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, Foreground = CheckBrush(brush),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                });
            g.Children.Add(badges);
        }
        return g;
    }

    // ---- The game's pictures on this page (GameArtImages: read from the game's files, nothing fetched) ----

    /// <summary>Pictures that came for this page by what was asked (null: asked, none), and the places waiting for one still being read.</summary>
    readonly Dictionary<string, ImageSource?> _checkArt = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> _checkArtOrder = new();
    /// <summary>The most pictures (and "none" answers) the page keeps, the oldest let go first (review P-F9), as the Price monitor's 400.</summary>
    const int CheckArtKept = 400;

    /// <summary>A picture (or null: none) kept for its key; past CheckArtKept the oldest is let go, and asked for again if it is needed again.</summary>
    void CheckArtKeep(string key, ImageSource? picture)
    {
        if (!_checkArt.ContainsKey(key)) _checkArtOrder.Enqueue(key);
        _checkArt[key] = picture;
        while (_checkArtOrder.Count > CheckArtKept) _checkArt.Remove(_checkArtOrder.Dequeue());
    }
    readonly Dictionary<string, List<Action<ImageSource>>> _checkArtWaiting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A picture put in place: at once when this page or the reader holds it, else read (off the window's thread) and put in place when it comes.
    /// Until then, and when there is none, the place keeps its stand-in. Asks for the same key share one read.
    /// CLAUDE-CHOICE(check-art-kept): the last 400 pictures read for this page are kept (CheckArtKeep), and an ask that came back with none is not asked
    /// again while it is among them | IMPLIES: a picture added to the game's files while the app runs shows after a restart.
    /// </summary>
    void CheckArt(string key, Func<ImageSource?> cached, Func<Task<ImageSource?>> load, Action<ImageSource> put)
    {
        if (_checkArt.TryGetValue(key, out var have))
        {
            if (have != null) put(have);
            return;
        }
        if (cached() is { } now)
        {
            CheckArtKeep(key, now);
            put(now);
            return;
        }
        if (_checkArtWaiting.TryGetValue(key, out var waiting))
        {
            waiting.Add(put);
            return;
        }
        _checkArtWaiting[key] = [put];
        _ = Load();

        async Task Load()
        {
            ImageSource? picture = null;
            try { picture = await load(); } // awaited on the window's thread: the reader works elsewhere and the frozen picture comes back here
            catch (Exception ex) { Log.Warn($"Price check: a picture from the game's files was not read ({key}: {ex.Message.TrimEnd('.')})"); }
            CheckArtKeep(key, picture);
            if (_checkArtWaiting.Remove(key, out var list) && picture != null)
                foreach (var p in list) p(picture);
        }
    }

    /// <summary>
    /// An item's picture: a listing's icon (the exact art, uniques included), else its base art, else a unique's art by its name, else its base's art
    /// (EquipmentBases.ArtFor, else by the base's name) - as the Price monitor's MonItemArt.
    /// </summary>
    void CheckItemArt(TradeItem item, Action<ImageSource> put)
    {
        var baseArt = item.BaseArt.Length > 0 ? item.BaseArt : PoE2PriceTool.Data.EquipmentBases.ArtFor(item.BaseType);
        // Keyed on what the picture is read from (review P-F9): a rare's random name is not in the key, only a unique's name (its art is by name).
        CheckArt($"item:{item.Icon}|{baseArt}|{(item.Rarity == "Unique" ? item.Name : "")}|{item.BaseType}",
            () => PoE2PriceTool.App.Art.GameArtImages.Cached(PoE2PriceTool.GameArt.GameArtPaths.FromIcon(item.Icon))
                  ?? (item.Rarity != "Unique" ? PoE2PriceTool.App.Art.GameArtImages.Cached(baseArt) : null),
            async () =>
            {
                if (item.Icon.Length > 0 && await PoE2PriceTool.App.Art.GameArtImages.ForIconAsync(item.Icon) is { } fromIcon) return fromIcon;
                if (item.Rarity == "Unique" && item.Name.Length > 0 && await PoE2PriceTool.App.Art.GameArtImages.ForUniqueAsync(item.Name) is { } unique) return unique;
                if (baseArt is { Length: > 0 } && await PoE2PriceTool.App.Art.GameArtImages.GetAsync(baseArt) is { } fromBase) return fromBase;
                return item.BaseType.Length > 0 ? await PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(item.BaseType) : null;
            },
            put);
    }

    /// <summary>A currency's orb for a price chip, hidden until its picture comes (and when there is none), so a chip without one has no gap.</summary>
    Image CheckOrb(string currencyName, double size)
    {
        var icon = new Image { Width = size, Height = size, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        if (currencyName.Length > 0)
            CheckArt("currency:" + currencyName, () => PoE2PriceTool.App.Art.GameArtImages.Cached(PoE2PriceTool.GameArt.GameArtPaths.ForName(currencyName)),
                () => PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(currencyName),
                picture =>
                {
                    icon.Source = picture;
                    icon.Visibility = Visibility.Visible;
                });
        return icon;
    }

    bool _checkRowOrbsAsked;

    /// <summary>
    /// A recent check's row came on screen: its item's picture is asked for, and - once - the three orbs the rows' chips show (put in the page's
    /// resources, CheckOrbExalted / Divine / Chaos, which the rows' CheckChipOrb style reads).
    /// </summary>
    void CheckRow_Loaded(object sender, RoutedEventArgs args)
    {
        if (!_checkRowOrbsAsked)
        {
            _checkRowOrbsAsked = true;
            foreach (var (key, name) in new[] { ("CheckOrbExalted", "Exalted Orb"), ("CheckOrbDivine", "Divine Orb"), ("CheckOrbChaos", "Chaos Orb") })
                CheckArt("currency:" + name, () => PoE2PriceTool.App.Art.GameArtImages.Cached(PoE2PriceTool.GameArt.GameArtPaths.ForName(name)),
                    () => PoE2PriceTool.App.Art.GameArtImages.ForNameAsync(name), picture => PriceCheckPage.Resources[key] = picture);
        }
        if (sender is FrameworkElement { DataContext: CheckEntry entry } && entry.Picture is null)
            CheckItemArt(entry.Item, picture => entry.Picture = picture);
    }

    /// <summary>The game's tier of the copied line at index i - for a merged line, of the part whose tier the line was judged by (else its first part).</summary>
    static int? JudgedGameTier(CheckEntry entry, int i, int? judged, List<CopiedMod> copiedMods)
    {
        if (entry.MergedAt(i) is { } parts && i < entry.Item.Mods.Count && entry.Item.Mods[i].Tiers is { } tiers && tiers.Count == parts.Count)
        {
            var k = tiers.FindIndex(t => t.Number == judged);
            return parts[k >= 0 ? k : 0].Mod.GameTier;
        }
        return i < copiedMods.Count ? copiedMods[i].GameTier : null;
    }

    /// <summary>
    /// A merged line's parts for its info line: "54% (T2) + 42% (T4, a hybrid's)". A part is a hybrid's when its mod's name and tier are also on another
    /// of the item's lines (the pricer's hybrid check), so the page shows the marks the pricer judges the line by.
    /// </summary>
    static string MergedParts(TradeItem item, ItemMod mod, List<CopiedItemReader.LinePart> parts) => string.Join(" + ", parts.Select((p, k) =>
    {
        var shown = CopiedItemReader.MergeNote([p]);
        if (k >= mod.Tiers.Count || mod.Tiers.Count != parts.Count) return shown;
        var t = mod.Tiers[k];
        var hybrid = t.Name.Length > 0 && item.Mods.Any(o => o != mod && o.Tiers.Any(u => u.Name == t.Name && u.Tier == t.Tier));
        var marks = new[] { t.Number > 0 ? $"T{t.Number}" : "", hybrid ? "a hybrid's" : "" }.Where(x => x.Length > 0).ToList();
        return marks.Count > 0 ? $"{shown} ({string.Join(", ", marks)})" : shown;
    }));

    static string CheckNumber(double? value) => value is { } v ? v.ToString("0.#", CultureInfo.InvariantCulture) : "-";

    static string CheckAgo(DateTime? utc)
    {
        if (utc is not { } t) return "listed: not known";
        var span = DateTime.UtcNow - t;
        return span.TotalMinutes < 60 ? $"listed {Math.Max(0, (int)span.TotalMinutes)} min ago"
            : span.TotalHours < 48 ? $"listed {(int)span.TotalHours} h ago"
            : $"listed {(int)span.TotalDays} days ago";
    }

    Brush Muted() => (Brush)FindResource("Muted");
    Brush TextColour() => (Brush)FindResource("Text");

    static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null, Thickness? margin = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        Margin = margin ?? new Thickness(0, 1, 0, 1),
    };

    /// <summary>A note on the item card, in the design's faint bubble.</summary>
    Border Note(string text) => new()
    {
        Style = (Style)FindResource("Bubble"),
        Margin = new Thickness(0, 0, 0, 8),
        Child = Text(text, 12, Muted()),
    };

    // ---- A check run's picture of this page (TestMode only) ----

    /// <summary>
    /// CLAUDE-CHOICE(check-fixture): a check run (TestMode) with POE2PT_CHECK_FIXTURE set to a JSON file fills the recent checks from it, so a picture
    /// shows the page with several checks, a priced item and its listings without a trade search: { "checks": [ { "copiedText", "kind", "ex", "listed",
    /// "detail", "used": [stat keys], "totals": [pseudo ids], "totalsOff": [pseudo ids] (T81 F3), "notOtherGold": true (T56), "searchRarity": his pick on the rarity switch (12-12; the item then shows as changed), "levelTicked" / "levelAtLeast": his item level box (12-12), "measures": [ { "name", "keys": { stat key: weight }, "figure", "pseudo",
    /// "kind" (T58: "enchant" / "rune") } ],
    /// "listings": [ the trade site's fetch results ] } ], "scrollItem", "scrollListings", "scrollPage" }, oldest first - each read as a copy (its tiers as a copy's are), given that "normalized"
    /// price, and added to the top of the list; the last is shown. Nothing is priced, searched or recorded (no tier lookup either - it can search; checks.jsonl is not written). | IMPLIES:
    /// his game never reads the variable (TestMode is only a check run's).
    /// </summary>
    void LoadCheckFixture()
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_CHECK_FIXTURE") is not { Length: > 0 } file) return;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var fixtureWaits = 0;
        timer.Tick += async (_, _) =>
        {
            if (_e.Stats is null || _e.Names is null) return; // still starting
            if (_e.ExPer("divine") is null && ++fixtureWaits < 30) return; // the exchange's prices, so the worth lines show (up to 30 s more)
            timer.Stop();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(file));
                foreach (var c in doc.RootElement.GetProperty("checks").EnumerateArray())
                {
                    if (CopiedItemParser.Parse(c.GetProperty("copiedText").GetString() ?? "") is not { } copied) continue;
                    var read = CopiedItemReader.ToTradeItem(copied, _e, _e.Settings.Pricing.MergeIdenticalLines);
                    var entry = new CheckEntry
                    {
                        Copied = copied, Item = read.Item, Unmatched = read.Unmatched, Parts = read.Parts, OwnItem = true, New = read.New, OtherText = read.OtherText,
                    };
                    // No tier lookup (review P-F1): CopiedItemReader.ResolveTiersAsync can make a learning search on the trade site, and a check run sends
                    // nothing. The copies are Ctrl+Alt+C ones, so their lines keep the game's own "(Tier: N)" as read; a line with only a range stays "tier ?".
                    entry.TiersResolved = true;
                    entry.Accurate = false;
                    // T56: "notOtherGold": true shows the item with its "not" group on (its lines under the item's, the toggle ticked).
                    entry.NotOtherGold = c.TryGetProperty("notOtherGold", out var notOther) && notOther.ValueKind == System.Text.Json.JsonValueKind.True;
                    // Round 45: "ironRunes": true shows the item priced with Greater Iron Runes (the button pressed).
                    entry.IronRunes = c.TryGetProperty("ironRunes", out var ironOn) && ironOn.ValueKind == System.Text.Json.JsonValueKind.True;
                    if (J.Str(c, "searchRarity") is { Length: > 0 } pick) (entry.SearchRarity, entry.Dirty) = (pick, true);
                    if (c.TryGetProperty("levelTicked", out var levelOn)) entry.LevelTicked = levelOn.GetBoolean();
                    if (c.TryGetProperty("levelAtLeast", out var levelTo)) entry.LevelAtLeast = levelTo.GetInt32();
                    // Round 46: "figureBoxes": {"ar": 1650} puts a number in an "At least" box, as a click on one of its numbers does.
                    if (c.TryGetProperty("figureBoxes", out var boxesFx) && boxesFx.ValueKind == System.Text.Json.JsonValueKind.Object)
                        foreach (var b in boxesFx.EnumerateObject()) (entry.FigureBoxes[b.Name], entry.Dirty) = (b.Value.GetDouble(), true);
                    if (c.TryGetProperty("totals", out var totals)) foreach (var t in totals.EnumerateArray()) entry.Totals.Add(t.GetString() ?? "");
                    // Round 56: "exact": [tick keys] and "totalValues": {pseudo id: number}, as his Exact presses and a total's slider leave them.
                    if (c.TryGetProperty("exact", out var exactFx)) foreach (var t in exactFx.EnumerateArray()) entry.Exact.Add(t.GetString() ?? "");
                    if (c.TryGetProperty("totalValues", out var valuesFx)) foreach (var t in valuesFx.EnumerateObject()) entry.TotalValues[t.Name] = t.Value.GetDouble();
                    // Round 154: "or": [[tick keys], ...] ticked OR groups and "orOff": [[tick keys], ...] unticked ones, as the Cli's query reads them.
                    foreach (var (name, on) in new[] { ("or", true), ("orOff", false) })
                        if (c.TryGetProperty(name, out var orFx))
                            foreach (var g in orFx.EnumerateArray())
                            {
                                var group = new OrLines { Ticked = on };
                                foreach (var orKey in g.EnumerateArray()) if (orKey.GetString() is { Length: > 0 } key && !group.Keys.Contains(key)) group.Keys.Add(key);
                                if (group.Keys.Count > 0) entry.OrGroups.Add(group);
                            }
                    // Round 56: "pseudoLines": {"pseudo.pseudo_total_life": "+180 total maximum Life"}, as "+ Add pseudo lines" puts them on the item (AddToCheck).
                    if (c.TryGetProperty("pseudoLines", out var pseudoFx))
                        foreach (var t in pseudoFx.EnumerateObject())
                        {
                            var line = new ItemMod { Kind = "pseudo", Text = t.Value.GetString() ?? "", StatId = t.Name, ByYou = true };
                            entry.Item.Mods.Add(line);
                            entry.Added.Add(NotableMatcher.TickKey(line));
                            entry.Dirty = true;
                        }
                    if (c.TryGetProperty("totalsOff", out var totalsOff)) foreach (var t in totalsOff.EnumerateArray()) entry.TotalsOff.Add(t.GetString() ?? "");
                    var listings = new List<Listing>();
                    if (c.TryGetProperty("listings", out var ls))
                        foreach (var r in ls.EnumerateArray())
                            if (Listing.Parse(r) is { } listing)
                            {
                                NotableMatcher.AddSkillLines(listing.Item, _e.Stats); // round 153: its granted skills as lines, as a search's listings get them
                                listings.Add(listing);
                            }
                    var measures = new List<Measure>();
                    if (c.TryGetProperty("measures", out var ms))
                        foreach (var m in ms.EnumerateArray())
                            measures.Add(new Measure(J.Str(m, "name"),
                                m.TryGetProperty("keys", out var keys) ? keys.EnumerateObject().ToDictionary(k => k.Name, k => k.Value.GetDouble()) : new Dictionary<string, double>(),
                                J.Str(m, "figure"), Pseudo: J.Str(m, "pseudo"), Kind: J.Str(m, "kind")));
                    var fixtureKind = J.Str(c, "kind") is { Length: > 0 } k ? k : "similar";
                    entry.Normalized = new PriceResult(fixtureKind, J.Num(c, "ex"), J.Int(c, "listed"), J.Str(c, "detail"))
                    {
                        Used = c.TryGetProperty("used", out var used) ? used.EnumerateArray().Select(u => u.GetString() ?? "").ToList() : [],
                        MatchBase = true, League = _e.Settings.League, SearchId = "check-run-fixture", Listings = listings, Measures = measures,
                        // Round 54: "searchSellers": the status option its search had ("available"), so the sellers line can be pictured.
                        Searches = J.Str(c, "searchSellers") is { Length: > 0 } had
                            ? [new SearchLog(_e.Settings.League, "check-run-fixture", new System.Text.Json.Nodes.JsonObject
                                { ["query"] = new System.Text.Json.Nodes.JsonObject { ["status"] = new System.Text.Json.Nodes.JsonObject { ["option"] = had } } }, 0, 0)] : [],
                    };
                    // Round 58: "twoPrices": true works the two prices out from the fixture's listings, as a search does (TwoPrices.Put).
                    if (c.TryGetProperty("twoPrices", out var twoOn) && twoOn.ValueKind == System.Text.Json.JsonValueKind.True)
                        entry.Normalized = TwoPrices.Put(entry.Normalized, entry.Item, _e, OptionsOf(entry) with { Normalized = true });
                    _checks.Insert(0, entry);
                    entry.Show(_e.Format);
                    // Round 45's check: what the search asks without runes and with Greater Iron Runes (worked out only; nothing is sent).
                    if (RuneAdjust.IronRunesChange(entry.Item))
                    {
                        var plain = _e.Pricer.PlannedQuery(entry.Item, OptionsOf(entry) with { IronRunes = false });
                        var iron = _e.Pricer.PlannedQuery(entry.Item, OptionsOf(entry) with { IronRunes = true });
                        Log.Info($"IRON RUNES CHECK: {entry.Title}, {entry.Item.Sockets} socket(s), {entry.Item.BoundSockets} socket-bound, {RuneAdjust.IronRuneSockets(entry.Item)} for runes, quality {entry.Item.Quality}%: without runes asks \"{plain.What}\"; "
                                 + $"with Greater Iron Runes asks \"{iron.What}\"");
                    }
                }
                if (_checks.Count > 0) CheckList.SelectedItem = _checks[0];
                // "scrollItem" / "scrollListings": the item card and the listings scrolled down that far, to picture what is below the fold.
                if (J.Num(doc.RootElement, "scrollPage") is { } pageDown)
                    _ = Dispatcher.BeginInvoke(() => CheckPageScroll.ScrollToVerticalOffset(pageDown), System.Windows.Threading.DispatcherPriority.Background);
                foreach (var (name, panel) in new[] { ("scrollItem", (FrameworkElement)CheckDetail), ("scrollListings", CheckListings) })
                    if (J.Num(doc.RootElement, name) is { } down && panel.Parent is ScrollViewer viewer)
                        _ = Dispatcher.BeginInvoke(() => viewer.ScrollToVerticalOffset(down), System.Windows.Threading.DispatcherPriority.Background);
                // Round 46: "createBase": <seconds> presses Create base on the first check that long after it shows (the check run's own copy of
                // crafting-bases.json; its pricing fails at the check run's dead proxy, no trade search).
                if (J.Num(doc.RootElement, "createBase") is { } createAfter && _checks.Count > 0)
                {
                    var first = _checks[0];
                    _ = Task.Delay(TimeSpan.FromSeconds(createAfter)).ContinueWith(_ => Dispatcher.InvokeAsync(() => CreateBaseFromCheckAsync(first, new Button())));
                }
                Log.Info($"Check run: the price check fixture {file}: {_checks.Count} checks.");
            }
            catch (Exception ex)
            {
                Log.Warn($"Check run: the price check fixture {file} was not read: {ex.Message}");
            }
        };
        timer.Start();
    }
}

/// <summary>A listing card's figures box (01l): its cells two to a row, each row as tall as its own tallest cell (a UniformGrid makes every row the
/// tallest's, which left the box half empty).</summary>
sealed class FigureGrid : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        var half = double.IsInfinity(available.Width) ? double.PositiveInfinity : available.Width / 2;
        double height = 0, row = 0, widest = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(half, double.PositiveInfinity));
            row = Math.Max(row, child.DesiredSize.Height);
            widest = Math.Max(widest, child.DesiredSize.Width);
            if (i % 2 == 1 || i == InternalChildren.Count - 1)
            {
                height += row;
                row = 0;
            }
        }
        return new Size(double.IsInfinity(half) ? widest * 2 : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var half = final.Width / 2;
        double y = 0;
        for (var i = 0; i < InternalChildren.Count; i += 2)
        {
            var left = InternalChildren[i];
            var right = i + 1 < InternalChildren.Count ? InternalChildren[i + 1] : null;
            var row = Math.Max(left.DesiredSize.Height, right?.DesiredSize.Height ?? 0);
            left.Arrange(new Rect(0, y, half, row));
            right?.Arrange(new Rect(half, y, half, row));
            y += row;
        }
        return final;
    }
}
