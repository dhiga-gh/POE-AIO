using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PoE2PriceTool.App.Art;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>One crafting base in the list: its place in crafting-bases.json, the base, and what the list's columns show (04 / 04b: the name in its
/// rarity's colour, its art's frame, the price chip, one try, and - expanded - each case's difference and when it was priced).</summary>
public sealed record BaseRow(int Index, CraftingBase Base, string Name, string Price, string Listed, string Attempt, string Searched, string Detail, string At,
    string Outcomes)
{
    public Brush NameBrush { get; init; } = Brushes.White;
    public Brush RimBrush { get; init; } = Brushes.Transparent;
    public Brush PriceBrush { get; init; } = Brushes.White;
    public Brush AttemptBrush { get; init; } = Brushes.White;
    /// <summary>The one-try cell's second line: how many of its parts have no price ("2 not priced"), "" when none.</summary>
    public string AttemptNote { get; init; } = "";
    public string AttemptTip { get; init; } = "";
    /// <summary>The trade search its price came from (a click on the price or on LISTED opens it), "" when it has none; and the two cells' tooltip.</summary>
    public string SearchId { get; init; } = "";
    public bool Opens => SearchId.Length > 0;
    public string PriceTip { get; init; } = "";
    /// <summary>The game art paths the row shows (the base's, its price's currency), and where their pictures arrive (Pictures).</summary>
    public string? ArtPath { get; init; }
    public string? PriceIconPath { get; init; }
    /// <summary>The row's pictures, filled when the row comes on screen (MainWindow.BasesGrid_LoadingRow).</summary>
    public BaseRowPictures Pictures { get; init; } = new();
    public string Best { get; init; } = "";
    public string Middle { get; init; } = "";
    public string Worst { get; init; } = "";
    public Brush BestBrush { get; init; } = Brushes.White;
    public Brush MiddleBrush { get; init; } = Brushes.White;
    public Brush WorstBrush { get; init; } = Brushes.White;
}

/// <summary>
/// A list row's pictures, which come after the row is drawn (the game's art is read off the window's thread): the base's art and its price's currency.
/// CLAUDE-CHOICE(row-pictures-outside-equality): every BaseRowPictures equals every other, so a row's value equality (a record's) is what it was before
/// the pictures - the list's selection and its redraws compare rows as they did; a picture arriving changes no row's equality or hash | IMPLIES: two rows
/// are equal when their data is, whatever pictures they have.
/// </summary>
public sealed class BaseRowPictures : INotifyPropertyChanged
{
    ImageSource? _art;
    ImageSource? _priceIcon;

    public ImageSource? Art
    {
        get => _art;
        set
        {
            if (ReferenceEquals(_art, value)) return;
            _art = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Art)));
        }
    }

    public ImageSource? PriceIcon
    {
        get => _priceIcon;
        set
        {
            if (ReferenceEquals(_priceIcon, value)) return;
            _priceIcon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PriceIcon)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override bool Equals(object? obj) => obj is BaseRowPictures;
    public override int GetHashCode() => 0;
}

/// <summary>
/// The Crafting bases page, three columns. The builder (left), Dillon 12-06 03:26: "I wonder for this is if we set items, like we add like little buttons
/// for like weapon, and then you select your weapon type, and then you select like prefix, and then your suffix, and then you can like select in the middle
/// like and or, and then you can set your rarity like magic sort of thing." The list with its prices (middle), 12-05 20:01: "rings with specific mods on
/// them of like certain tiers and above, that we can do like a little refresh button and get like pricing for these"; 20:55: "we could do this with a JSON
/// file" (crafting-bases.json stays the store). The cost of an attempt (right), 12-06 03:26: "like setting up like a pricing calculator, like how much is it
/// going to cost you to do an attempt here sort of thing. So then when you click it, you can like maybe so you can click like, oh, I'm going to have to use
/// a null and a perfect augmentation, so that adds to the price here, and you can figure out what the total price is in exalts, chaos, or divines."
/// 12-06 00:16: "the features are more important then ui" - a UI agent redesigns it later.
/// </summary>
public partial class MainWindow
{
    const string BasesFile = "crafting-bases.json";

    /// <summary>One category button and the item classes (RePoE's names) it shows.</summary>
    sealed record BuilderCategory(string Name, string[] Classes);

    /// <summary>
    /// The builder's categories (his "little buttons for like weapon") and their item classes (his "then you select your weapon type").
    /// CLAUDE-CHOICE(builder-categories): the classes "New item" offers (EquipmentBases: no axes, flails, claws, bucklers or jewels - his 12-05 words), in
    /// four groups: weapons, armour, offhands, jewellery.
    /// </summary>
    static readonly BuilderCategory[] BuilderCategories =
    [
        new("Weapon", ["One Hand Sword", "Two Hand Sword", "One Hand Mace", "Two Hand Mace", "Spear", "Dagger", "Warstaff", "Wand", "Staff", "Bow", "Crossbow",
            "Sceptre", "Talisman", "TrapTool"]),
        new("Armour", ["Helmet", "Body Armour", "Gloves", "Boots"]),
        new("Offhand", ["Shield", "Focus", "Quiver"]),
        new("Jewellery", ["Ring", "Amulet", "Belt"]),
    ];

    static readonly (string Value, string Shown)[] BuilderRarities = [("normal", "Normal"), ("magic", "Magic"), ("rare", "Rare"), ("any", "Any")];

    /// <summary>An item class as the game shows it: RePoE's "Warstaff" is the Quarterstaff, "TrapTool" the Trap.</summary>
    static string CraftClassName(string itemClass) => itemClass switch
    {
        "Warstaff" => "Quarterstaff",
        "TrapTool" => "Trap",
        _ => itemClass,
    };

    /// <summary>A stat's trade text for showing: " (Local)" taken off (the stored text keeps it, as the search needs it).</summary>
    static string CraftShown(string tradeText) => tradeText.Replace(" (Local)", "", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A rare's most prefixes, and suffixes, in the builder. Dillon 12-06 06:50: "I don't actually see when I'm inside of the crafting bases ways to select
    /// more modifiers. They should also have the different settings in it."
    /// </summary>
    const int BuilderMaxPerSide = 3;

    /// <summary>What a builder holds: the item, its lines, the join, the rarity, and (the page's) which base of the list it was loaded from.</summary>
    sealed class BuilderState
    {
        public string Category = "Weapon";
        public string ItemClass = "";
        /// <summary>"" = any base of the class.</summary>
        public string BaseType = "";
        /// <summary>The armour attributes the base box shows (TM5: Str, Dex/Int ...), or null for every base of the class.</summary>
        public BaseAttributes? Attributes;
        /// <summary>The prefix lines and the suffix lines, up to BuilderMaxPerSide each; a hybrid is one line (its other lines in HybridRest).</summary>
        public List<AffixSpec> Prefixes = [];
        public List<AffixSpec> Suffixes = [];
        /// <summary>A hybrid's other lines, by its first line (the one in Prefixes or Suffixes): shown with it, and taken off or chosen again with it.</summary>
        public Dictionary<AffixSpec, List<AffixSpec>> HybridRest = [];
        /// <summary>The pseudo modifiers (the trade site's totals, Generation "pseudo"): their own kind of line, in no slot. Dillon 12-06: "instead of
        /// calling it totals, can you call it pseudo modifiers? Just because that's the language I'm used to."</summary>
        public List<AffixSpec> Pseudos = [];
        /// <summary>Augments' lines (Generation "augment") and corruptions' (Generation "corrupted"), each its own list in no slot. Dillon 12-06 07:18: "it
        /// almost needs like add augments and add corruptions to it so we can look at those".</summary>
        public List<AffixSpec> Augments = [];
        public List<AffixSpec> Corruptions = [];
        /// <summary>Affixes of a base loaded from the file that have no line here (past three a side, or a line whose side is not known): kept as they
        /// are when it is saved.</summary>
        public List<AffixSpec> Others = [];
        /// <summary>The loaded base's lines in the file's order: FormLines writes those still here in this order, so a base saved unchanged keeps its
        /// search (SearchKey follows the order) and costs no search.</summary>
        public List<AffixSpec> Loaded = [];
        public string Join = "and";
        public string Rarity = "any";
        /// <summary>He typed a name: the choices no longer fill it.</summary>
        public bool NameTyped;
        /// <summary>The list's base loaded into the builder (its place, and its name when loaded), or null for a new one.</summary>
        public int? EditingIndex;
        public string EditingName = "";
    }

    /// <summary>
    /// A builder's controls and what they hold. The page's builder is one; the Price monitor's "New monitor" window has another (Dillon 12-06 06:50:
    /// "ideally this is the same thing as the build a crafting base kind of thing") - both laid out by LayOutForm and drawn by DrawForm.
    /// </summary>
    sealed class BuilderForm
    {
        public BuilderState S = new();
        /// <summary>The four category buttons, side by side in equal widths (04).</summary>
        public readonly UniformGrid Categories = new() { Columns = 4, Margin = new Thickness(-3, 0, -3, 0) };
        public readonly WrapPanel Classes = new() { Margin = new Thickness(0, 6, 0, 0) };
        public readonly ComboBox BaseBox = new() { MinHeight = 40 };
        /// <summary>TM5: the armour attributes' choice over the base box (All, Str, Dex, Int and the pairs the class has), in its pill; hidden for a
        /// class whose bases are not split by attributes.</summary>
        public readonly WrapPanel AttributeRow = new() { VerticalAlignment = VerticalAlignment.Center };
        public readonly Border AttributePill = new() { Visibility = Visibility.Collapsed };
        /// <summary>A star was clicked in the open base box: the box is filled again (in the new order) when it closes.</summary>
        public bool StarsChanged;
        /// <summary>The chosen base's picture beside the base box (04), and the art path it shows (DrawForm asks for it when the base changes).</summary>
        public readonly Image BaseArt = new() { Stretch = Stretch.Uniform };
        public string? BaseArtPath;
        /// <summary>The headings over the prefixes and the suffixes: "PREFIX 1 OF 1", the count following the rarity's slots (DrawForm).</summary>
        public readonly TextBlock PrefixHead = new();
        public readonly TextBlock SuffixHead = new();
        public readonly StackPanel PrefixLines = new();
        public readonly Button AddPrefix = new() { Content = "+ add a prefix" };
        public readonly WrapPanel JoinRow = new() { VerticalAlignment = VerticalAlignment.Center };
        public readonly StackPanel SuffixLines = new();
        public readonly Button AddSuffix = new() { Content = "+ add a suffix" };
        public readonly TextBlock SlotsNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
        public readonly StackPanel PseudoLines = new();
        public readonly Button AddPseudo = new() { Content = "+ add a pseudo modifier" };
        public readonly StackPanel AugmentLines = new();
        public readonly Button AddAugment = new() { Content = "+ add an augment" };
        public readonly StackPanel CorruptionLines = new();
        public readonly Button AddCorruption = new() { Content = "+ add a corruption" };
        public readonly StackPanel Others = new();
        public readonly WrapPanel Rarities = new() { VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBox LevelBox = new() { MinWidth = 60, VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBox SocketsBox = new() { MinWidth = 60, VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBox NameBox = new() { TextWrapping = TextWrapping.Wrap };
        /// <summary>Where a reason goes (the picker's, a problem with the choices).</summary>
        public readonly TextBlock Hint = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        /// <summary>The window the picker opens over (null = the main window).</summary>
        public Window? Owner;
        /// <summary>True while the code fills a box, so its change events do nothing.</summary>
        public bool Filling;
        /// <summary>Called after every DrawForm: the page's own parts (its editing line and its buttons).</summary>
        public Action? Drawn;
    }

    /// <summary>The page's builder.</summary>
    readonly BuilderForm _bForm = new();
    readonly ObservableCollection<BaseRow> _baseRows = new();
    /// <summary>Each base's last price, by its search (SearchKey) - so a renamed base keeps its price and a changed search is priced again.</summary>
    readonly Dictionary<string, BaseResult> _baseResults = [];
    /// <summary>The searches being priced one by one right now (shown "pricing ..." in the list).</summary>
    readonly HashSet<string> _basesPricing = [];
    IReadOnlyList<EquipmentBases.Base>? _builderBases;
    bool _builderBasesLoading;
    bool _craftingBuilt;
    bool _baseRowsRedrawing;
    DateTime _basesFileStamp;

    // The page's own builder parts (the rest are _bForm's).
    /// <summary>"editing 3rd in the list" in its indigo chip (04), its long sentence in the tooltip.</summary>
    readonly TextBlock _bEditing = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _bEditingChip = new() { CornerRadius = new CornerRadius(999), BorderThickness = new Thickness(1), Padding = new Thickness(10, 2, 10, 3), VerticalAlignment = VerticalAlignment.Center };
    // The mock-up's four buttons (04), in his order (Dillon 12-06 16:48: "can we make it the save button say update? Can it be update? And can the add
    // as new be the first button as well?"): Add as new, Update, Clear, Remove - none of them white (the page's one white button is Refresh bases).
    // CLAUDE-CHOICE(builder-new-is-clear): "New" reads "Clear" - his "I don't really know the difference between new and add as new": it empties the
    // builder and saves nothing, so it is named for that | IMPLIES: the only button that writes a new base is "Add as new".
    readonly Button _bAdd = new() { Content = "Add as new" };
    readonly Button _bSave = new() { Content = "Update" };
    readonly Button _bRemove = new() { Content = "Remove" };
    readonly Button _bNew = new() { Content = "Clear" };
    /// <summary>The four buttons' row: its column count follows how many show (Update and Remove only while a base is being edited).</summary>
    readonly UniformGrid _bButtons = new() { Columns = 4, Margin = new Thickness(-3, 12, -3, 0) };

    // ---------- the page ----------

    /// <summary>The page shown: built the first time; the file read again if it changed (his own edits); the list drawn - which also brings the list back
    /// after a new league cleared it (Settings' Save).</summary>
    void CraftingPage_Loaded(object sender, RoutedEventArgs args)
    {
        EnsureCraftingPage();
        ReloadBasesIfChanged();
        RedrawBaseRows();
        if (BasesNote.Text.Length == 0) BasesNote.Text = "Refresh bases: " + SearchCountNote();
        if (_builderBases is null) _ = LoadBuilderBasesAsync();
        ApplyBasesExpand(); // the list onto its place (its slot's size is known by now; SizeChanged keeps it there)
        if (TestMode) _ = CraftCheckHooksAsync();
    }

    // CLAUDE-CHOICE(craft-check-hooks): Claude's check runs only (TestMode), so the page's states that need a click can be pictured, each with its
    // environment variable:
    //   POE2PT_CRAFT_SELECT=<n>         picks the list's nth base (the builder, its cost and its outcomes show it);
    //   POE2PT_CRAFT_EXPAND=1           expands the list to the whole page (04b);
    //   POE2PT_CRAFT_OUTCOME=<case>     opens the outcome editor (11) on the picked base's "best" / "middle" / "worst" case (its first outcome, or a new
    //                                   one), for POE2PT_DIALOG_SHOTS to picture; it closes by itself after 6 s and nothing is saved or priced;
    //                                   "<case>:copy" opens it as Copy does (the case pill across its top).
    //   POE2PT_CRAFT_OUTCOME_ADJUST=<n> (with CRAFT_OUTCOME, round 13 F9) the outcome editor opens with its n-th line's slider open under it (as a
    //                                   click on the line opens it); nothing is set.
    //   POE2PT_CRAFT_LINE=<case>:<line> (with CRAFT_SELECT, round 51) opens "What makes this line" on that line of the picked base's first outcome of the case,
    //                                   for POE2PT_DIALOG_SHOTS; it closes by itself after 8 s and its answer is dropped (nothing is saved).
    //   POE2PT_CRAFT_PICK_ITEM=1        opens the pop-up that adds a currency to one case only, the same way.
    //   POE2PT_CRAFT_CLICKS=<a>|<b>|... (round 51) presses buttons one after another by the words on them, 1.6 s apart: in the pop-up open on top, else on
    //                                   the Outcomes card ("+ currency|Greater Exalted Orb|Use it"); "<words>#2" is the second such button. What it
    //                                   changes is saved as a click saves it, in the check run's own config folder.
    //   POE2PT_FLOOR_COMPARE=<file>     (round 15 F1 / F2) writes the slider box's numbers against the search's tier floors (FloorCompareAsync).
    //   POE2PT_CRAFT_ADJUST=<n>         (with CRAFT_SELECT, T39) the base builder's n-th line (its prefixes, suffixes, augments, corruptions, then
    //                                   pseudo modifiers) has its slider open under it, as a click on the line opens it; nothing is set.
    // | IMPLIES: the player's app never has TestMode, so it never runs these; a base picked here loads into the builder as a click would (no request).
    bool _craftHooksRan;

    async Task CraftCheckHooksAsync()
    {
        if (!TestMode || _craftHooksRan) return;
        _craftHooksRan = true;
        await Task.Delay(1500);
        UpdateLayout();
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_SELECT") is { Length: > 0 } sel
            && int.TryParse(sel.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && _baseRows.Count > 0)
            BasesGrid.SelectedIndex = Math.Clamp(n, 1, _baseRows.Count) - 1;
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_EXPAND") == "1") PlayBasesExpand(true);
        // CLAUDE-CHOICE(craft-priced-hook): POE2PT_CRAFT_PRICED=<exalted> gives every base and outcome of the list a made-up price with a made-up search id
        // (in memory only: no trade search, nothing saved), so a priced list can be pictured; POE2PT_CRAFT_PRICE_CLICK=price|listed|base|sells then presses
        // and lets go of the mouse on that price of the picked base, as a click does, and logs the search it would open | IMPLIES: check runs only (TestMode).
        if (double.TryParse(Environment.GetEnvironmentVariable("POE2PT_CRAFT_PRICED"), NumberStyles.Float, CultureInfo.InvariantCulture, out var madeUp))
        {
            var count = 0;
            foreach (var b in _e.Bases.Bases)
                foreach (var one in b.Outcomes.Select(o => BaseTracker.OutcomeSearch(b, o)).Prepend(b))
                    _baseResults[SearchKey(one)] = new BaseResult(one, madeUp + count, 7 + count, "a made-up price (check run)", DateTime.UtcNow) { SearchId = $"made-up-search-{++count}" };
            RedrawBaseRows();
            // The app's start first (it lays the page out again as its names and modifiers come in), at most a minute.
            for (var wait = 0; wait < 120 && (_e.Names is null || GameMods.Current is null); wait++) await Task.Delay(500);
            await Task.Delay(4000);
            RedrawBaseRows();
            await Task.Delay(500);
            UpdateLayout();
            if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_PRICE_CLICK") is { Length: > 0 } clickOn)
            {
                var target = PriceToClick(clickOn.Trim());
                for (var wait = 0; wait < 25 && target is null; wait++) // the page is laid out some seconds after it is picked
                {
                    await Task.Delay(1000);
                    target = PriceToClick(clickOn.Trim());
                }
                Log.Info($"Check run: the crafting page's {clickOn.Trim()} price clicked: {(target is null ? "not found" : target is TextBlock words ? words.Text : "its chip")}.");
                if (target != null)
                    foreach (var routed in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent })
                        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed });
                await Task.Delay(300);
                Log.Info($"Check run: after the click the page is {(Pages.SelectedItem == LivePage ? "Item search" : "Crafting bases still")}; the search kept next: {_keptNextFrom?.Item2 ?? "none"}, from {_keptNextFrom?.Item3 ?? "-"}.");
            }
        }
        if (Environment.GetEnvironmentVariable("POE2PT_FLOOR_COMPARE") is { Length: > 0 } floorFile) await FloorCompareAsync(floorFile.Trim());
        if (int.TryParse(Environment.GetEnvironmentVariable("POE2PT_CRAFT_ADJUST"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var adjustAt) && adjustAt > 0)
        {
            // The modifiers' lists first (a line's slider needs its tiers), at most a minute.
            for (var wait = 0; wait < 120 && _e.ModTiers is null && GameMods.Current is null; wait++) await Task.Delay(500);
            var bs = _bForm.S;
            var all = bs.Prefixes.Concat(bs.Suffixes).Concat(bs.Augments).Concat(bs.Corruptions).Concat(bs.Pseudos).ToList();
            Log.Info($"Check run: the base builder's line {adjustAt} of {all.Count} has its slider opened.");
            if (adjustAt <= all.Count)
            {
                _formAdjusting.AddOrUpdate(_bForm, all[adjustAt - 1]);
                DrawForm(_bForm);
            }
        }
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_OUTCOME") is { Length: > 0 } which && BasesGrid.SelectedItem is BaseRow row)
        {
            for (var wait = 0; wait < 60 && _e.Rates.All.Count == 0; wait++) await Task.Delay(500); // the exchange's prices first, as he would open it
            var caseName = which.Trim().ToLowerInvariant();
            // "<case>:copy" opens it as Copy does, with the case pill across its top (copy-case-selector's check picture).
            var asCopy = caseName.EndsWith(":copy", StringComparison.Ordinal);
            if (asCopy) caseName = caseName[..^5];
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
            };
            closer.Start();
            var start = row.Base.Outcomes.FirstOrDefault(o => o.Case == caseName);
            Log.Info($"Check run: the outcome editor opens on {row.Base.Name}'s {caseName} case.");
            _ = OpenOutcomeEditor(row.Base, asCopy && start is not null ? CloneOutcome(start) : start, caseName, copy: asCopy); // dropped: nothing is saved or priced
        }
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_CLICKS") is { Length: > 0 } clicks && Environment.GetEnvironmentVariable("POE2PT_CONFIG") is { Length: > 0 })
        {
            for (var wait = 0; wait < 120 && (GameMods.Current is null || _e.Rates.All.Count == 0); wait++) await Task.Delay(500);
            static string WordsOf(DependencyObject of) => of is TextBlock t ? (t.Text.Length > 0 ? t.Text : string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text))) : of is ContentPresenter { Content: string s } ? s
                : string.Concat(Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => WordsOf(VisualTreeHelper.GetChild(of, i))));
            static IEnumerable<Button> ButtonsIn(DependencyObject of)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
                {
                    var child = VisualTreeHelper.GetChild(of, i);
                    if (child is Button { IsVisible: true } found) yield return found;
                    else foreach (var below in ButtonsIn(child)) yield return below;
                }
            }
            foreach (var step in clicks.Split('|'))
            {
                await Task.Delay(1600);
                var (say, nth) = step.Split('#') is [var w0, var n0] && int.TryParse(n0, out var n1) ? (w0, n1) : (step, 1);
                DependencyObject on = OwnedWindows.OfType<Window>().SelectMany(w => w.OwnedWindows.OfType<Window>().Prepend(w)).LastOrDefault(w => w.IsVisible) ?? (DependencyObject)OutcomesCard;
                var press = ButtonsIn(on).Where(x => WordsOf(x).Contains(say, StringComparison.OrdinalIgnoreCase) || x.ToolTip is string tip && tip.StartsWith(say, StringComparison.OrdinalIgnoreCase)).Skip(nth - 1).FirstOrDefault();
                Log.Info($"Check run: pressed \"{say}\" {(on is Window top ? $"in {top.Title}" : "on the Outcomes card")}: {(press is null ? "no such button" : press.IsEnabled ? (WordsOf(press) is { Length: > 0 } on1 ? on1 : press.ToolTip?.ToString()?.Split((char)10)[0]) : "it is off")}.");
                // Posted, not awaited: a press that opens a pop-up comes back only when that is closed.
                if (press is { IsEnabled: true }) _ = Dispatcher.BeginInvoke(() => press.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            }
            await Task.Delay(1600);
            Log.Info($"Check run: {OwnedWindows.OfType<Window>().Count(w => w.IsVisible)} pop-ups open after the presses; the note says: {_attemptHint.Text}");
        }
        if (BasesGrid.SelectedItem is BaseRow onRow && (Environment.GetEnvironmentVariable("POE2PT_CRAFT_LINE"), Environment.GetEnvironmentVariable("POE2PT_CRAFT_PICK_ITEM")) is var (lineOf, pickItem)
            && (lineOf is { Length: > 0 } || pickItem == "1"))
        {
            for (var wait = 0; wait < 120 && (GameMods.Current is null || _e.Rates.All.Count == 0); wait++) await Task.Delay(500);
            await Task.Delay(1500); // the cases' odds, which say how many lines a modifier is
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
            };
            closer.Start();
            if (pickItem == "1") _ = PickExchangeItem("A currency only this case uses", "check run");
            else
            {
                var of = lineOf!.Split(':');
                var outcome = onRow.Base.Outcomes.FirstOrDefault(o => o.Case == of[0].Trim().ToLowerInvariant());
                var at = of.Length > 1 && int.TryParse(of[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lineNo) ? lineNo - 1 : 0;
                Log.Info($"Check run: the currency picker opens on line {at + 1} of {onRow.Base.Name}'s {of[0]} case{(outcome is null ? " (not set)" : "")}.");
                if (outcome is not null && at < outcome.Affixes.Count)
                {
                    var now = OddsOf(onRow.Base, outcome, BaseEx(onRow.Base));
                    _ = PickLineCurrency(onRow.Base, outcome, at, ModifiersOf(outcome, now).FirstOrDefault(m => m.Index == at) is { Count: > 0 } m ? m.Count : 1); // dropped
                }
            }
        }
        // CLAUDE-CHOICE(craft-update-class-hook): POE2PT_CRAFT_UPDATE_CLASS=<item class>[|<base type>] opens the Update guard's pop-up (TM8) for the picked
        // base as if the builder had been changed to that item, for POE2PT_DIALOG_SHOTS to picture; it closes by itself after 6 s and its answer is dropped
        // (nothing is saved, added or priced) | IMPLIES: check runs only (TestMode).
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_UPDATE_CLASS") is { Length: > 0 } to && BasesGrid.SelectedItem is BaseRow picked)
        {
            var parts = to.Split('|');
            var now = new CraftingBase
            {
                Name = picked.Base.Name, ItemClass = parts[0].Trim(), BaseType = parts.Length > 1 ? parts[1].Trim() : "", Rarity = picked.Base.Rarity,
                Affixes = picked.Base.Affixes,
            };
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
            };
            closer.Start();
            Log.Info($"Check run: the Update guard opens on {picked.Base.Name} -> {ItemWords(now)}.");
            _ = AskUpdateToOtherItem(picked.Base, now, FreeBaseName(now.Name, _e.Bases.Bases)); // its name kept, so the free-name words show (F1)
        }
        // CLAUDE-CHOICE(craft-remove-hook): POE2PT_CRAFT_REMOVE=1 opens Remove's question (AskRemoveBase) for the picked base, for POE2PT_DIALOG_SHOTS;
        // it closes by itself after 6 s and its answer is dropped (nothing is removed) | IMPLIES: check runs only (TestMode).
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_REMOVE") == "1" && BasesGrid.SelectedItem is BaseRow toRemove)
        {
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                foreach (var w in OwnedWindows.OfType<Window>().ToList()) w.Close();
            };
            closer.Start();
            Log.Info($"Check run: Remove's question opens on {toRemove.Base.Name}.");
            _ = AskRemoveBase(toRemove.Base.Name);
        }
        // CLAUDE-CHOICE(craft-bases-hook): POE2PT_CRAFT_BASES=<item class>[|<attributes, e.g. Dex/Int>] sets the builder to that class (and attributes'
        // choice) and shows the base box's list in a check window (a drop-down's list is a pop-up the window picture cannot see, and opening it in a check
        // run could show it on his screen) - the same rows the list draws, in its order - for POE2PT_DIALOG_SHOTS; it closes after 6 s, nothing saved |
        // IMPLIES: check runs only (TestMode); the picture is of the list's rows, not of the drop-down's own frame.
        if (Environment.GetEnvironmentVariable("POE2PT_CRAFT_BASES") is { Length: > 0 } craftBases)
        {
            for (var wait = 0; _builderBases is null && wait < 60; wait++) await Task.Delay(500);
            var parts = craftBases.Split('|');
            var cls = parts[0].Trim();
            var s = _bForm.S;
            s.Category = BuilderCategories.FirstOrDefault(c => c.Classes.Contains(cls, StringComparer.OrdinalIgnoreCase))?.Name ?? s.Category;
            s.ItemClass = cls;
            s.BaseType = "";
            s.Attributes = parts.Length > 1
                ? AttributeOrder.FirstOrDefault(a => BaseChoice.AttributeWords(a).Equals(parts[1].Trim(), StringComparison.OrdinalIgnoreCase)) is var chosenAttr and not BaseAttributes.None ? chosenAttr : null
                : null;
            DrawBuilder();
            var rows = new StackPanel();
            foreach (var item in _bForm.BaseBox.Items.OfType<ComboBoxItem>())
                rows.Children.Add(new Border
                {
                    Padding = new Thickness(10, 6, 10, 6), CornerRadius = (CornerRadius)FindResource("RadiusSm"),
                    Background = ReferenceEquals(item, _bForm.BaseBox.SelectedItem) ? CraftRes("PickedFill") : Brushes.Transparent,
                    Child = item.Content is BaseOption o ? o.View : new TextBlock { Text = item.Content?.ToString() ?? "" },
                });
            var win = Dialog($"Check - the base box's list, {CraftClassName(cls)}{(s.Attributes is { } at ? ", " + BaseChoice.AttributeWords(at) : "")}", 520,
                Math.Min(900, 40 + 34 * rows.Children.Count));
            win.Content = new Border
            {
                Background = CraftRes("Surface"), BorderBrush = CraftRes("OutlineStrong"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("RadiusMd"),
                Padding = new Thickness(4), Margin = new Thickness(8), Child = rows,
            };
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            closer.Tick += (_, _) =>
            {
                closer.Stop();
                win.Close();
            };
            closer.Start();
            Log.Info($"Check run: the base box's list for {cls} ({_bForm.BaseBox.Items.Count} rows).");
            win.ShowDialog();
        }
    }

    void EnsureCraftingPage()
    {
        if (_craftingBuilt) return;
        _craftingBuilt = true;
        // The outcomes: their own card under the list (04); the list's outcomes column is in the page's XAML (shown expanded, 04b). ShowAttempt puts the
        // three cases (_outcomesPanel) or, with no base selected, its message into OutcomesHost.
        BuildBuilder();
        BuildTryStrip();
        BasesGrid.ItemsSource = _baseRows;
        BasesGrid.LoadingRow += BasesGrid_LoadingRow;
        CraftingRoot.SizeChanged += (_, _) => ApplyBasesExpand();
        // The costs follow the exchange's prices (hourly): ShowHeader sets the header's tiles after every rates refresh, so a change of the header's
        // tiles redraws the list's attempt column and the Outcomes card.
        // CLAUDE-CHOICE(attempt-rates-hook): watching the header's ItemsSource from here, as ShowHeader is outside this page's code.
        DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(ItemsControl))?.AddValueChanged(HeaderItems, (_, _) =>
        {
            RedrawBaseRows();
            FillAttemptSearch();
        });
        // CLAUDE-CHOICE(reload-on-return): back in the window (from editing crafting-bases.json in Notepad, say), the file is read again if it changed,
        // while this page is the one shown.
        Activated += (_, _) =>
        {
            if (BasesGrid.IsVisible && ReloadBasesIfChanged()) RedrawBaseRows();
        };
        // The odds need the game's modifiers: the cases are drawn again when those are read.
        GameModsArrived += () => RedrawBaseRows();
        ShowAttempt();
    }

    DateTime BasesFileStamp()
    {
        var path = Paths.Config(BasesFile);
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
    }

    /// <summary>The JSON files read again when crafting-bases.json changed since this page last read or wrote it; true when they were.</summary>
    bool ReloadBasesIfChanged()
    {
        var stamp = BasesFileStamp();
        if (stamp == _basesFileStamp) return false;
        _basesFileStamp = stamp;
        try
        {
            _e.ReloadConfig();
            return true;
        }
        catch (InvalidDataException ex)
        {
            BasesNote.Text = ex.Message;
            return false;
        }
    }

    // ---------- the list ----------

    async void BasesRefresh_Click(object sender, RoutedEventArgs args) => await RefreshBasesAsync();

    /// <summary>Every base priced again, one search each (BaseTracker.RefreshAsync), each row updated as its price comes in.</summary>
    async Task RefreshBasesAsync()
    {
        EnsureCraftingPage();
        BasesRefreshButton.IsEnabled = false;
        try
        {
            _e.ReloadConfig();
            _basesFileStamp = BasesFileStamp();
            RedrawBaseRows();
            if (_e.Stats is null)
            {
                BasesNote.Text = "Still starting - try again in a moment.";
                return;
            }
            BasesNote.Text = "Refreshing: " + SearchCountNote();
            var refreshed = _e.Bases.Bases.ToHashSet();
            await _e.BaseTracker.RefreshAsync(new Progress<BaseResult>(r =>
            {
                _baseResults[SearchKey(r.Base)] = r;
                // RefreshAsync reports the bases it was given as they are, and each outcome as the base OutcomeSearch made for it.
                LogPrice(r, refreshed.Contains(r.Base) ? "base" : "outcome", "Refresh");
                RedrawBaseRows();
            }));
            BasesNote.Text = $"Refreshed at {DateTime.Now:HH:mm}: " + SearchCountNote();
        }
        catch (Exception ex)
        {
            BasesNote.Text = ex.Message;
            Log.Error("crafting bases", "Refreshing the crafting bases failed: " + ex.Message, ex, new { bases = _e.Bases.Bases.Count, league = _e.Settings.League });
        }
        finally
        {
            BasesRefreshButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// How many trade searches "Refresh bases" makes: one per base and one per outcome (Dillon 12-06 04:33: "and then we can put them all at pricing").
    /// The site allows about 30 searches in 5 minutes; the request guard keeps to it, so past that a Refresh only takes longer.
    /// </summary>
    string SearchCountNote()
    {
        var bases = _e.Bases.Bases.Count;
        var outcomes = _e.Bases.Bases.Sum(b => b.Outcomes.Count);
        var searches = BaseTracker.SearchCount(_e.Bases);
        return $"{bases} bases and {outcomes} outcomes - {searches} trade searches (a few more while a tier's lowest roll is learned). The site allows " +
               $"about 30 searches in 5 minutes{(searches > 25 ? $"; past that the app waits its turn, so this Refresh takes about {Math.Ceiling(searches / 30.0) * 5:0} minutes" : "")}.";
    }

    /// <summary>
    /// A base's search as a key: the league, the sellers and every field the search is built from. A price stays with its search - a base renamed or
    /// given another attempt keeps it, a base whose search changed has none until it is priced again.
    /// </summary>
    string SearchKey(CraftingBase b) =>
        string.Join("|", _e.Settings.League, _e.Settings.Pricing.SellersForChecks, b.BaseType, b.ItemClass + (b.BaseType.Length == 0 && b.Attributes is { } of ? " " + of : ""),
            b.Rarity, b.MinItemLevel, b.MinSockets,
            b.Affixes.Count > 1 && BaseTracker.IsOr(b) ? "or" : "and",
            // A line's least (Min) is searched too (a pseudo modifier's "at least", a hybrid's floor), so it is part of the key.
            // An augment's or a corruption's line adds its kind, so it is not the same search as the affix of its text (other lines' keys are as before).
            string.Join(";", b.Affixes.Select(a => $"{a.Text}~{a.UpToTier}~{a.Min?.ToString(CultureInfo.InvariantCulture)}" + (IsSlotless(a.Generation) ? "~" + a.Generation : ""))));

    /// <summary>The list drawn again from crafting-bases.json as read, each base with its last price and its attempt's total; the selection kept (or
    /// moved to `select`), without loading it into the builder again.</summary>
    void RedrawBaseRows(int? select = null)
    {
        if (!_craftingBuilt) return;
        var keep = select ?? BasesGrid.SelectedIndex;
        _baseRowsRedrawing = true;
        try
        {
            _baseRows.Clear();
            var bases = _e.Bases.Bases;
            for (var i = 0; i < bases.Count; i++) _baseRows.Add(RowFor(i, bases[i]));
            if (BasesGrid.ItemsSource != _baseRows) BasesGrid.ItemsSource = _baseRows;
            // T166 (his pick A: "the lists that appear at once rise in like the others"): a base added rises in; the bases drawn again stay still.
            Theme.Motion.RiseNew(BasesGrid, "crafting bases", x => x is BaseRow r ? SearchKey(r.Base) : null);
            BasesGrid.SelectedIndex = keep >= 0 && keep < _baseRows.Count ? keep : -1;
        }
        finally
        {
            _baseRowsRedrawing = false;
        }
        // The list is about two rows high: a redraw starts it at its top again, so the base picked is brought back into sight.
        if (BasesGrid.SelectedItem is { } shown) BasesGrid.ScrollIntoView(shown);
        BasesRefreshButton.ToolTip = "Prices every base and every outcome again: " + SearchCountNote();
        BasesCountText.Text = $"{_baseRows.Count} in the list";
        // CLAUDE-CHOICE(priced-stamp): the header's "priced 22:40" (04) is the newest price among the list's bases | IMPLIES: a base priced alone
        // (Add, Save, an outcome's Search) moves it; nothing priced reads "not priced yet".
        var newest = _baseRows.Select(row => _baseResults.GetValueOrDefault(SearchKey(row.Base))?.AtUtc).Max();
        BasesPricedText.Text = newest is { } at ? $"priced {at.ToLocalTime():HH:mm}" : "not priced yet";
        ShowAttempt();
        NeedOdds(_e.Bases.Bases.SelectMany(b => b.Outcomes.Select(o => (b, o))), () => RedrawBaseRows());
    }

    BaseRow RowFor(int index, CraftingBase b)
    {
        var key = SearchKey(b);
        var r = _baseResults.GetValueOrDefault(key);
        var pricing = _basesPricing.Contains(key);
        var (attempt, attemptNote) = AttemptCell(b, r);
        var total = AttemptCost.Work(b, r?.Ex, _e.Rates);
        var cases = CraftOutcome.Cases.Select(c => OutcomeCase(b, total, c)).ToList();
        var rarity = RarityBrush(b.Rarity);
        var artPath = BaseArtPath(b.BaseType, b.ItemClass.Length > 0 ? b.ItemClass : _e.Names?.ItemClass(b.BaseType) ?? "");
        var priceIconPath = r?.Ex is { } priced && !pricing ? CurrencyArtPath(priced) : null;
        var row = new BaseRow(index, b, b.Name,
            pricing ? "pricing ..." : r is null ? "-" : _e.Format(r.Ex),
            r?.Listed.ToString(CultureInfo.InvariantCulture) ?? "",
            attempt,
            Describe(b),
            r?.Detail ?? (pricing ? "" : "not priced yet: Refresh bases"),
            r?.AtUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
            b.Outcomes.Count == 0 ? "-" : string.Join(" / ", cases))
        {
            ArtPath = artPath,
            PriceIconPath = priceIconPath,
            NameBrush = rarity ?? CraftRes("OnSurface"),
            RimBrush = rarity ?? CraftRes("OutlineStrong"),
            PriceBrush = r?.Ex is { } ex ? CurrencyBrush(ex) : CraftRes("OnSurfaceFaint"),
            AttemptBrush = attempt == "-" ? CraftRes("OnSurfaceFaint") : CraftRes("OnSurface"),
            AttemptNote = attemptNote,
            AttemptTip = attemptNote.Length > 0 ? $"{attempt} - {attemptNote}: left out of the total" : "",
            SearchId = pricing ? "" : r?.SearchId ?? "",
            PriceTip = (r?.Detail ?? "") + (!pricing && r?.SearchId is { Length: > 0 } ? $"\n{OpensSearchTip}" : ""),
            Best = CaseWords(cases[0]), BestBrush = CaseBrush(cases[0]),
            Middle = CaseWords(cases[1]), MiddleBrush = CaseBrush(cases[1]),
            Worst = CaseWords(cases[2]), WorstBrush = CaseBrush(cases[2]),
        };
        // A picture already in memory is drawn at once (a redraw keeps the pictures); the rest come when the row is on screen (BasesGrid_LoadingRow).
        row.Pictures.Art = GameArtImages.Cached(artPath);
        row.Pictures.PriceIcon = GameArtImages.Cached(priceIconPath);
        return row;
    }

    // ---------- a price opens its search ----------

    const string OpensSearchTip = "Click: open this search on the Item search page.";

    /// <summary>
    /// A crafting price's own trade search opened on the Item search page, kept in Search history as from Crafting bases. Dillon 12-12 11:01 UTC: "when
    /// you're going ahead and searching for bases, you need to be able to pull that up inside of the search ... when it says it costs 46 exalts, we need
    /// to go ahead and be able to click it so you can pull it up."
    /// CLAUDE-CHOICE(price-opens-search): the prices that open theirs are the list's PRICE and LISTED, the base's price on the strip over the cases and an
    /// outcome's "sells for"; it is the very search that gave the price, opened without a new pricing | IMPLIES: the page shows today's listings, which can
    /// differ from the price's a while ago; a base with no price yet has nothing to open until Refresh bases prices it.
    /// </summary>
    void OpenBaseSearch(string searchId)
    {
        if (searchId.Length > 0) OpenSearchFromPriceCheck(_e.Settings.League, searchId, "crafting bases");
    }

    /// <summary>Check runs: the price named on the picked base - its row's chip ("price") or LISTED number ("listed"), the base's price on the
    /// strip over the cases ("base") or its first outcome's "sells for" ("sells"); the innermost element with words, as the pointer would be over.</summary>
    UIElement? PriceToClick(string which)
    {
        if (!TestMode || BasesGrid.SelectedItem is not BaseRow row) return null;
        var sold = row.Base.Outcomes.Count > 0 ? _baseResults.GetValueOrDefault(SearchKey(BaseTracker.OutcomeSearch(row.Base, row.Base.Outcomes[0]))) : null;
        var words = which == "listed" ? row.Listed : which == "sells" ? _e.Format(sold?.Ex) : row.Price;
        var inList = which is "price" or "listed";
        TextBlock? found = null;
        void Find(DependencyObject under)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under) && found is null; i++)
            {
                var child = VisualTreeHelper.GetChild(under, i);
                if (child is TextBlock { IsVisible: true } t && t.Text.Trim() == words.Trim() && ReferenceEquals(t.DataContext, row) == inList) found = t;
                else if (inList || !ReferenceEquals(child, BasesGrid)) Find(child);
            }
        }
        Find(inList ? BasesGrid : this);
        return found;
    }

    /// <summary>The list's price chip or LISTED number clicked.</summary>
    void BasePrice_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BaseRow { Opens: true } row) OpenBaseSearch(row.SearchId);
    }

    /// <summary>A price's words made to open its search: the hand, an underline under the pointer, the tooltip's last line.</summary>
    void OpensSearch(TextBlock price, string? searchId, string tip = "")
    {
        if (searchId is not { Length: > 0 } id) return;
        price.Cursor = Cursors.Hand;
        price.ToolTip = tip.Length > 0 ? tip + "\n" + OpensSearchTip : OpensSearchTip;
        price.MouseEnter += (_, _) => price.TextDecorations = TextDecorations.Underline;
        price.MouseLeave += (_, _) => price.TextDecorations = null;
        price.MouseLeftButtonUp += (_, _) => OpenBaseSearch(id);
    }

    // ---------- the game's pictures (GameArtImages: read off the window's thread, from data/cache/art or the game's files) ----------

    /// <summary>
    /// A base's art path: the base's own, or for "Any (class)" the class's first base in RePoE's list (by the level it drops from).
    /// CLAUDE-CHOICE(any-class-art): a base of "any Spear" shows the class's first base's picture (the mock-up's "Magic Spear ... any Spear" row has a
    /// spear's) | IMPLIES: an "any" base looks like that one base; null (an empty frame) while the base list has not loaded, or for a class it has none of.
    /// </summary>
    string? BaseArtPath(string baseType, string itemClass)
    {
        var name = baseType.Length > 0 ? baseType : (_builderBases ?? []).FirstOrDefault(x => x.ItemClass == itemClass)?.Name;
        return name is null ? null : EquipmentBases.ArtFor(name);
    }

    /// <summary>The picture of the currency a price is shown in (Format's unit: exalted, divine or chaos) - its orb's art path.</summary>
    string? CurrencyArtPath(double ex) => EquipmentBases.ArtFor(_e.FormatUnit(ex) switch
    {
        "divine" => "Divine Orb",
        "chaos" => "Chaos Orb",
        _ => "Exalted Orb",
    });

    /// <summary>
    /// A game picture put into its place when it comes: at once when it is in memory, else asked for (off the window's thread) and set back on the
    /// window's thread - only if `stillSame` says the place still shows what asked (the list redraws; a box changes its base). `none` runs when the
    /// game has no such picture. The place stays as it is (an empty frame) until then. The owner's rule for the reader: ask only for what is on screen.
    /// </summary>
    async void ShowGameArt(string? path, Action<ImageSource> put, Func<bool>? stillSame = null, Action? none = null)
    {
        if (path is null)
        {
            none?.Invoke();
            return;
        }
        if (GameArtImages.Cached(path) is { } hit)
        {
            put(hit);
            return;
        }
        ImageSource? picture;
        try
        {
            picture = await GameArtImages.GetAsync(path); // resumes on the window's thread
        }
        catch (Exception ex)
        {
            Log.Warn($"Crafting bases: the picture {path} was not read ({ex.Message.TrimEnd('.')})");
            return;
        }
        if (stillSame?.Invoke() == false) return;
        if (picture is null) none?.Invoke();
        else put(picture);
    }

    /// <summary>
    /// A currency's grade as a Roman numeral, by its name: "II" for a Greater one, "III" for a Perfect one. Dillon 12-06 16:48: "These need like Roman
    /// numerals, specifically the currencies of greater version in like the bottom left. So like there's 3 transmutation orbs here, but the greater ones
    /// need like two on Roman numerals on them, so you can tell it's a greater, and then a 3 with Roman numerals to tell you it's a perfect."
    /// CLAUDE-CHOICE(numeral-plain-lesser-none): a plain currency and a Lesser one show no numeral - his words name only greater (II) and perfect (III) |
    /// IMPLIES: a Lesser one and a plain one both have no numeral (Lesser Essence of Seeking and Essence of Seeking both exist; their pictures differ, so
    /// they still tell apart); "Omen of Greater Exaltation" has none, as its name does not start with the grade.
    /// </summary>
    static string? CurrencyNumeral(string name) =>
        name.StartsWith("Perfect ", StringComparison.OrdinalIgnoreCase) ? "III"
        : name.StartsWith("Greater ", StringComparison.OrdinalIgnoreCase) ? "II"
        : null;

    /// <summary>
    /// A currency's picture with its grade's numeral (CurrencyNumeral) in its bottom-left corner, or the picture alone when it has none.
    /// CLAUDE-CHOICE(numeral-plate): the numeral in the base-gold colour, bold, on a small dark plate with a thin rim (the canvas at 85%), overlapping the
    /// picture's corner - readable on bright and dark art alike; in a serif face (Georgia, Windows' own), as the app's sans-serif draws "III" as three bars
    /// | IMPLIES: it hides a corner of the art, about a fifth of its width; the one serif text in the app.
    /// </summary>
    FrameworkElement WithNumeral(Image picture, string name, double fontSize = 11)
    {
        if (CurrencyNumeral(name) is not { } numeral) return picture;
        var plate = new Border
        {
            Background = CraftTint("Canvas", 0xD9), BorderBrush = CraftTint("BaseGold", 0x80), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0, 3, 1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-3, 0, 0, -3),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = numeral, FontSize = fontSize, FontWeight = FontWeights.Bold, Foreground = CraftRes("BaseGold"),
                FontFamily = new FontFamily("Georgia"), LineHeight = fontSize + 1, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            },
        };
        return new Grid { Children = { picture, plate } };
    }

    /// <summary>A row of the list comes on screen (the grid makes rows only for what it shows): its base's art and its price's currency are asked for.</summary>
    void BasesGrid_LoadingRow(object? sender, DataGridRowEventArgs args)
    {
        if (args.Row.Item is not BaseRow row) return;
        bool Shown() => _baseRows.Any(x => ReferenceEquals(x, row)); // the same row, not an equal one from a redraw
        if (row.Pictures.Art is null) ShowGameArt(row.ArtPath, p => row.Pictures.Art = p, Shown);
        if (row.Pictures.PriceIcon is null) ShowGameArt(row.PriceIconPath, p => row.Pictures.PriceIcon = p, Shown);
    }

    /// <summary>
    /// The list's outcomes column: each case's difference (what it sells for minus the one try that makes it), best / middle / worst.
    /// CLAUDE-CHOICE(outcomes-column): "+1.2d / +10 / -12" in the stash tab's short form (d = divines, else exalts); "-" a case not set, "..." being
    /// priced, "?" no difference yet (no price, or nothing in the attempt priced).
    /// </summary>
    // CLAUDE-CHOICE(outcomes-column-several): a case with several outcomes shows the highest difference among them, then how many there are -
    // "+40 (3)"; "..." while any of them is being priced; "?" when none has a difference yet.
    string OutcomeCase(CraftingBase b, AttemptTotal total, string c)
    {
        var ofCase = b.Outcomes.Where(o => o.Case == c).ToList();
        if (ofCase.Count == 0) return "-";
        var keys = ofCase.Select(o => SearchKey(BaseTracker.OutcomeSearch(b, o))).ToList();
        if (keys.Any(_basesPricing.Contains)) return "...";
        var baseEx = BaseEx(b);
        var best = ofCase.Zip(keys, (o, k) => AttemptCost.Difference(_baseResults.GetValueOrDefault(k)?.Ex, WithOwn(total, OddsOf(b, o, baseEx)), _e.Rates)?.Ex).Max();
        var count = ofCase.Count > 1 ? $" ({ofCase.Count})" : "";
        return best is { } d ? (d < 0 ? "-" : "+") + Short(Math.Abs(d)) + count : "?" + count;
    }

    /// <summary>A case's cell in the expanded list in the mock-up's words (04b): "not set", "no price", "pricing", or the difference.</summary>
    static string CaseWords(string cell) => cell switch
    {
        "-" => "not set",
        "..." => "pricing",
        _ when cell.StartsWith('?') => "no price" + cell[1..],
        _ => cell,
    };

    /// <summary>A case's cell's colour: above 0 green, below red, else faint (04b).</summary>
    Brush CaseBrush(string cell) => cell.StartsWith('+') ? CraftRes("VerdictBetter") : cell.StartsWith('-') && cell.Length > 1 ? CraftRes("VerdictWorse") : CraftRes("OnSurfaceFaint");

    /// <summary>The list's attempt column: the attempt's total, and how many of its parts have no price (left out of it) - the second, its own line
    /// under the figure (04's cell holds the figure only).</summary>
    (string Figure, string Note) AttemptCell(CraftingBase b, BaseResult? r)
    {
        var total = AttemptCost.Work(b, r?.Ex, _e.Rates);
        if (total.IsEmpty) return ("-", "");
        var missing = total.Unpriced.Count() + (total.BaseMissing ? 1 : 0);
        var priced = total.Lines.Count(l => l.EachEx is not null) + (total.BaseCounted && !total.BaseMissing ? 1 : 0);
        return (priced > 0 ? _e.Format(total.Ex) : "-", missing > 0 ? $"{missing} not priced" : "");
    }

    // ---------- the page's look (the shared tokens, design/mockups/04 and 11) ----------

    /// <summary>A brush of the app's shared look (src/App/Theme/Tokens.xaml) by its key.</summary>
    Brush CraftRes(string key) => (Brush)FindResource(key);

    /// <summary>
    /// A token's colour at another opacity - the mock-up's Tailwind "/15", "/40" on a token colour (the class pills' indigo, the base lines' gold).
    /// CLAUDE-CHOICE(craft-tints): made from the token's own colour in code, as Tokens.xaml has no such variants and Theme files are not this page's |
    /// IMPLIES: a change to the token's colour reaches these tints too.
    /// </summary>
    SolidColorBrush CraftTint(string key, byte alpha)
    {
        var c = FindResource(key) is SolidColorBrush s ? s.Color : Colors.White;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>A rarity's colour (the game's: RarityNormal / Magic / Rare), or null for "any".</summary>
    Brush? RarityBrush(string rarity) => rarity.ToLowerInvariant() switch
    {
        "normal" => CraftRes("RarityNormal"),
        "magic" => CraftRes("RarityMagic"),
        "rare" => CraftRes("RarityRare"),
        _ => null,
    };

    /// <summary>
    /// A price's colour by the currency "Prices in" shows it in (the mock-up's 28.2 div in the divine colour).
    /// CLAUDE-CHOICE(price-currency-colour): divines blue, chaos tan, exalts the exalted gold, by the unit FormatUnit gives the amount | IMPLIES: the
    /// same price changes colour when "Prices in" changes.
    /// </summary>
    Brush CurrencyBrush(double ex) => _e.FormatUnit(ex) switch
    {
        "divine" => CraftRes("CurrencyDivine"),
        "chaos" => CraftRes("CurrencyChaos"),
        _ => CraftRes("CurrencyExalted"),
    };

    /// <summary>A section's heading in the design's small capitals: "ITEM", "BASE" (pass the words in capitals).</summary>
    TextBlock CraftLabel(string text, double top = 14) => new()
    {
        Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(2, top, 0, 6), TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A small round ✕ (the design's remove button on a line).</summary>
    Button CraftRemoveButton(string tip, Action click, double size = 26)
    {
        var b = new Button
        {
            Content = "", Style = (Style)FindResource("IconButton"), Width = size, Height = size, FontSize = 9, Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = tip, Foreground = CraftRes("OnSurfaceMuted"),
        };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A small rounded label (the shared Chip): a tier, a price. `iconPath`: a game picture before the words (a price's currency, as 04 draws
    /// it), shown when it comes.</summary>
    Border CraftChip(string text, Brush? foreground = null, Brush? background = null, Brush? border = null, string? iconPath = null)
    {
        var words = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = foreground ?? CraftRes("OnSurface"), VerticalAlignment = VerticalAlignment.Center };
        UIElement child = words;
        if (iconPath != null)
        {
            var icon = new Image { Width = 14, Height = 14, Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
            // The image is this chip's own: a redraw makes a new chip, so a picture arriving for an old one lands where nothing is shown.
            ShowGameArt(iconPath, p =>
            {
                icon.Source = p;
                icon.Visibility = Visibility.Visible;
            });
            child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, words } };
        }
        var chip = new Border
        {
            Style = (Style)FindResource("Chip"), Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
            Child = child,
        };
        if (background != null) chip.Background = background;
        if (border != null) chip.BorderBrush = border;
        return chip;
    }

    /// <summary>A line's least as the design's chip says it: "T2 or better", "at least 40", both, or "any tier" (the old AffixLabel's settings, now
    /// the tier chip beside the line's text).
    /// CLAUDE-CHOICE(line-shows-least): a line's own least (AffixSpec.Min, what the search asks) is shown beside its tier, so a pseudo modifier no longer reads
    /// "any tier".</summary>
    static string TierWords(AffixSpec a)
    {
        var least = a.Min is { } m ? "at least " + m.ToString("0.##", CultureInfo.InvariantCulture) : null;
        return a.UpToTier is { } t && t < 99 ? $"T{t} or better{(least is null ? "" : ", " + least)}" : least ?? "any tier";
    }

    /// <summary>"1st", "2nd", "3rd", "11th".</summary>
    static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    // ---------- the list's expand (his 12-06: "I'd love to see like an expand option in the crafting bases section") ----------

    /// <summary>How far the list has grown to the whole page: 0 at its place, 1 the whole page (04c). PlayBasesExpand animates it.</summary>
    public static readonly DependencyProperty BasesExpandProperty = DependencyProperty.Register(nameof(BasesExpand), typeof(double), typeof(MainWindow),
        new PropertyMetadata(0.0, (d, _) => ((MainWindow)d).ApplyBasesExpand()));

    double BasesExpand
    {
        get => (double)GetValue(BasesExpandProperty);
        set => SetValue(BasesExpandProperty, value);
    }

    /// <summary>The list's state as the button and a pick last asked (the animation may still be on its way).</summary>
    bool _basesExpanded;

    void BasesExpand_Click(object sender, RoutedEventArgs args) => PlayBasesExpand(!_basesExpanded);

    void BasesSlot_SizeChanged(object sender, SizeChangedEventArgs args) => ApplyBasesExpand();

    /// <summary>
    /// The list grown to the whole page, or back to its place (his 12-06: "There'll need to be an animation of it like taking the full screen" / "it
    /// expands back up and the other one like kind of like takes the empty space at teh same time"; frames 04c, "Looks great. Move on to the next screen.").
    /// From wherever it is, so a pick mid-way turns it round.
    /// CLAUDE-CHOICE(expand-motion, design/stitch/DESIGN.md): 320 ms, ease-in-out (CubicEase EaseInOut); the wide columns come in at the half way.
    /// CLAUDE-CHOICE(expand-route): one double on the window (BasesExpand, 0 to 1) animated by a DoubleAnimation, mapped each frame onto the list's
    /// margins (from its place, BasesSlot, to the whole page), the other cards' opacity and the outcomes' slide (ApplyBasesExpand). The list is drawn over
    /// the page in its own layer, so the builder and the outcomes stay where they are and fade under it, as the frames show - nothing is
    /// re-laid out but the list, and no GridLength is animated | IMPLIES: the list's place in the middle column is an empty slot it is kept on (at rest)
    /// by its margins; anything added to the middle column's top half must go in the list's card, not the slot.
    /// </summary>
    void PlayBasesExpand(bool expand)
    {
        _basesExpanded = expand;
        BasesExpandButton.Content = expand ? "" : "";
        BasesExpandButton.ToolTip = expand ? "Back to the page (picking a base does the same)" : "Expand the list to the whole page";
        // The cards come back before they fade in; they are hidden only once the list covers them.
        foreach (var card in new UIElement[] { BuilderCard, OutcomesCard }) card.Visibility = Visibility.Visible;
        var to = expand ? 1.0 : 0.0;
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        if (Theme.Motion.Limited) animation.Duration = TimeSpan.Zero; // UAN11: Performance mode - the list takes its place at once (CLAUDE-CHOICE(expand-limited): the approved expand counts as a look | IMPLIES: with Performance mode on, Expand and picking a base swap the list and the cards in one frame, the other cards' fade and the outcomes' slide skipped; off, the 320 ms expand is as approved)
        animation.Completed += (_, _) =>
        {
            if (_basesExpanded != expand) return; // turned round on the way
            // The value held at its end (the animation's), then the cards the list covers taken out of the clicks and the keyboard.
            BeginAnimation(BasesExpandProperty, null);
            BasesExpand = to;
            if (expand)
                foreach (var card in new UIElement[] { BuilderCard, OutcomesCard }) card.Visibility = Visibility.Hidden;
            else if (BasesGrid.SelectedItem is { } picked) BasesGrid.ScrollIntoView(picked);
        };
        BeginAnimation(BasesExpandProperty, animation);
    }

    /// <summary>One frame of the expand (BasesExpand, eased): the list's margins between its place and the whole page; the builder and the
    /// outcomes fading (the outcomes sliding 24 down, as 04c's frames); the wide columns in from the half way; the list's backing solid while it crosses
    /// the other cards.</summary>
    void ApplyBasesExpand()
    {
        if (!_craftingBuilt) return;
        var e = Math.Clamp(BasesExpand, 0, 1);
        var home = new Thickness(0);
        try
        {
            if (BasesSlot.ActualWidth > 0 && CraftingRoot.ActualWidth > 0)
            {
                var at = BasesSlot.TranslatePoint(new Point(0, 0), CraftingRoot);
                home = new Thickness(at.X, at.Y, Math.Max(0, CraftingRoot.ActualWidth - at.X - BasesSlot.ActualWidth),
                    Math.Max(0, CraftingRoot.ActualHeight - at.Y - BasesSlot.ActualHeight));
            }
        }
        catch (InvalidOperationException)
        {
            // not in one visual tree yet (the page not shown): drawn again on its first SizeChanged
        }
        BasesLayer.Margin = new Thickness(home.Left * (1 - e), home.Top * (1 - e), home.Right * (1 - e), home.Bottom * (1 - e));
        BuilderCard.Opacity = OutcomesCard.Opacity = 1 - e;
        OutcomesShift.Y = 24 * e;
        // CLAUDE-CHOICE(expand-backing): the list's card is glass, so a solid surface fades in under it while it crosses the other cards (strongest half
        // way, 4e(1-e)) | IMPLIES: at rest and expanded the list is the same glass as every card; mid-way it hides the cards under it.
        BasesBacking.Opacity = 4 * e * (1 - e);
        // CLAUDE-CHOICE(outcomes-column-at-rest): with the old right-hand panel gone (T133) the list is wide at rest, so its best / middle / worst column
        // shows there too when it has the room | IMPLIES: under about 1000 wide it shows only while the list is expanded, as before.
        var cases = e >= 0.5 || BasesSlot.ActualWidth >= 1000 ? Visibility.Visible : Visibility.Collapsed;
        if (BasesOutcomesColumn.Visibility != cases) BasesOutcomesColumn.Visibility = cases;
        var wide = e >= 0.5 ? Visibility.Visible : Visibility.Collapsed;
        if (BasesPricedColumn.Visibility != wide) BasesPricedColumn.Visibility = wide;
    }

    /// <summary>A class in words with the attributes picked for it: "Gloves", "Str Gloves", "Dex/Int Helmet".</summary>
    static string ClassWords(string itemClass, string? attributes) => BaseChoice.ParseAttributes(attributes) is { } a ? $"{BaseChoice.AttributeWords(a)} {CraftClassName(itemClass)}" : CraftClassName(itemClass);

    static string ClassWords(CraftingBase b) => ClassWords(b.ItemClass, b.Attributes);

    static string ClassWords(BuilderState s) => s.Attributes is { } a ? $"{BaseChoice.AttributeWords(a)} {CraftClassName(s.ItemClass)}" : CraftClassName(s.ItemClass);

    /// <summary>What the list's "Searched for" says: the base or class, the rarity, the item level, the affixes joined by "and" or "or", the sockets.</summary>
    static string Describe(CraftingBase b) =>
        $"{(b.BaseType.Length > 0 ? b.BaseType : ClassWords(b))}, {b.Rarity}{(b.MinItemLevel > 0 ? $", item level {b.MinItemLevel}+" : "")}{(b.Affixes.Count > 0 ? ": " : "")}" +
        string.Join(BaseTracker.IsOr(b) ? " or " : " and ",
            b.Affixes.Select(a => a.UpToTier is { } t && t < 99 ? $"{CraftShown(a.Text)} (tier {t} or better)" : CraftShown(a.Text))) +
        (b.MinSockets > 0 ? $", {b.MinSockets}+ sockets" : "");

    void BasesGrid_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_baseRowsRedrawing) return;
        if (BasesGrid.SelectedItem is BaseRow row) LoadIntoBuilder(row);
        ShowAttempt();
        // His 12-06: picking a base in the expanded list plays the expand backwards ("it expands back up and the other one like kind of like takes the
        // empty space at teh same time").
        if (_basesExpanded && BasesGrid.SelectedItem is BaseRow) PlayBasesExpand(false);
    }

    /// <summary>"Edit the files": its small list of the two files (CLAUDE-CHOICE(edit-files-menu) in the page's XAML).</summary>
    void BasesFiles_Click(object sender, RoutedEventArgs args) => BasesFilesPopup.IsOpen = true; // a click outside closes it (StaysOpen False)

    void EditBases_Click(object sender, RoutedEventArgs args)
    {
        BasesFilesPopup.IsOpen = false;
        Open(Paths.Config(BasesFile));
    }

    /// <summary>notable-affixes.json from the "Edit the files" list (the window's own EditNotable_Click opens it).</summary>
    void BasesFilesNotable_Click(object sender, RoutedEventArgs args)
    {
        BasesFilesPopup.IsOpen = false;
        EditNotable_Click(sender, args);
    }

    /// <summary>
    /// One base priced by itself (BaseTracker.PriceOneAsync): a base just added, or one whose search changed. Dillon 12-05 20:01: "get like pricing for
    /// these".
    /// </summary>
    async Task PriceBaseAsync(CraftingBase b, string kind = "base", string why = "set or changed")
    {
        if (_e.Stats is null)
        {
            BasesNote.Text = "Still starting: press Refresh bases in a moment to price it.";
            return;
        }
        var key = SearchKey(b);
        if (!_basesPricing.Add(key)) return; // already being priced
        RedrawBaseRows();
        try
        {
            var r = await _e.BaseTracker.PriceOneAsync(b);
            _baseResults[key] = r;
            LogPrice(r, kind, why);
            BasesNote.Text = $"{b.Name}: {_e.Format(r.Ex)} ({r.Detail}) at {DateTime.Now:HH:mm}";
        }
        catch (Exception ex)
        {
            BasesNote.Text = $"Pricing {b.Name} failed: {ex.Message}";
            Log.Error("crafting bases", $"Pricing the crafting base {b.Name} failed: " + ex.Message, ex, new { b.Name, b.ItemClass, b.BaseType, league = _e.Settings.League });
        }
        finally
        {
            _basesPricing.Remove(key);
            RedrawBaseRows();
        }
    }

    /// <summary>
    /// Each base and outcome price in log.txt, one line: what was priced (base or outcome), what started it, its price and how many were listed, or why it
    /// has none (the trade search's error, or none listed). PriceOneAsync keeps no record of its own.
    /// </summary>
    void LogPrice(BaseResult r, string kind, string why) =>
        Log.Info($"Crafting {kind} priced ({why}): \"{r.Base.Name}\" - " +
                 (r.Ex is { } ex ? $"{_e.Format(ex)}, {r.Listed} listed ({r.Detail})" : $"no price: {r.Detail}") + $" - searched for {Describe(r.Base)}" + (r.SearchId is { } id ? $" (search {id})" : ""));

    // ---------- writing crafting-bases.json ----------

    /// <summary>
    /// CLAUDE-CHOICE(save-readable-text): the file is written with ConfigStore's options, but with "+", "'" and the like written as they are (the
    /// serializer's default writes "+" as +), as he edits the file by hand too.
    /// </summary>
    static readonly JsonSerializerOptions BasesWriteOptions = new(ConfigStore.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// A change to the list written to crafting-bases.json. If the file changed since this page last read it (his own edits), it is read first, so they
    /// are not lost; `change` gets the list as it stands and returns a reason when it cannot be made. Then the file is read again (Engine.ReloadConfig).
    /// </summary>
    bool SaveBases(Func<List<CraftingBase>, string?> change, TextBlock hint)
    {
        var path = Paths.Config(BasesFile);
        try
        {
            if (BasesFileStamp() != _basesFileStamp)
            {
                _e.ReloadConfig();
                _basesFileStamp = BasesFileStamp();
            }
            var list = _e.Bases.Bases.ToList();
            if (change(list) is { } problem)
            {
                hint.Text = problem;
                return false;
            }
            _e.Bases.Bases = list;
            WriteBasesFile(path, _e.Bases);
            _basesFileStamp = BasesFileStamp();
            _e.ReloadConfig();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            hint.Text = $"{BasesFile} was not written: {ex.Message}";
            Log.Error("crafting bases", $"Writing {BasesFile} failed: " + ex.Message, ex);
            return false;
        }
    }

    /// <summary>
    /// The file written as he keeps it: its leading // lines (the notes on its fields) kept, then the JSON, with the file's own line ending (CRLF or LF)
    /// and its byte order mark if it had one. ConfigStore.Save would drop the // lines.
    /// CLAUDE-CHOICE(save-trim): an affix's fields at their defaults (null, pureOnly false, times 1, generation "") are left out, so an affix stays a
    /// short entry; comments below the top and fields the app does not know are not kept (the file is written from what the app read).
    /// </summary>
    static void WriteBasesFile(string path, CraftingBases bases)
    {
        var bytes = File.Exists(path) ? File.ReadAllBytes(path) : [];
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var old = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var newline = old.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var head = old.Split('\n').Select(l => l.TrimEnd('\r')).TakeWhile(l => l.TrimStart().StartsWith("//", StringComparison.Ordinal)).ToList();
        var node = JsonSerializer.SerializeToNode(bases, BasesWriteOptions) ?? new JsonObject();
        TrimAffixDefaults(node);
        var json = node.ToJsonString(BasesWriteOptions).Replace("\r\n", "\n").Replace("\n", newline);
        var text = string.Concat(head.Select(l => l + newline)) + json + newline;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(bom));
        File.Move(tmp, path, overwrite: true);
    }

    static void TrimAffixDefaults(JsonNode root)
    {
        if (root["bases"] is not JsonArray bases) return;
        foreach (var b in bases.OfType<JsonObject>())
        {
            TrimAffixes(b["affixes"]);
            // An outcome's lines the same way (its own fields are all written).
            if (b["outcomes"] is JsonArray outcomes)
                foreach (var o in outcomes.OfType<JsonObject>()) TrimAffixes(o["affixes"]);
        }

        static void TrimAffixes(JsonNode? node)
        {
            if (node is not JsonArray affixes) return;
            foreach (var a in affixes.OfType<JsonObject>())
                foreach (var key in a.Select(p => p.Key).ToList())
                {
                    var v = a[key]?.ToJsonString();
                    if (v is null or "null" || key == "pureOnly" && v == "false" || key == "times" && v == "1" || key == "generation" && v == "\"\"")
                        a.Remove(key);
                }
        }
    }

    /// <summary>The base at `index` if it still has its name there, else the first base with that name, else -1 (the file changed under it).</summary>
    static int FindBase(List<CraftingBase> list, int index, string name) =>
        index >= 0 && index < list.Count && list[index].Name == name ? index : list.FindIndex(b => b.Name == name);

    // ---------- the builder ----------

    /// <summary>The page's builder laid out once (LayOutForm, then its own buttons); DrawBuilder fills the parts that change.</summary>
    void BuildBuilder()
    {
        // 04: the title and the "editing" chip on top, the four buttons at the bottom, the choices between them scrolling (BaseBuilderHost is a DockPanel).
        var host = BaseBuilderHost;
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _bEditingChip.Child = _bEditing;
        _bEditingChip.Background = CraftTint("AccentIndigo", 0x26);
        _bEditingChip.BorderBrush = CraftTint("AccentIndigo", 0x66);
        _bEditing.Foreground = CraftRes("AccentIndigo");
        DockPanel.SetDock(_bEditingChip, Dock.Right);
        head.Children.Add(_bEditingChip);
        // CLAUDE-CHOICE(builder-intro-tooltip): the page's old intro sentence is the title's tooltip, as the mock-up has none | IMPLIES: it is read by
        // hovering the title.
        head.Children.Add(new TextBlock
        {
            Text = "Build a crafting base", Style = (Style)FindResource("TitleSmText"), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"Choose the item, up to {BuilderMaxPerSide} prefixes and {BuilderMaxPerSide} suffixes (each at a tier or better), \"and\" or \"or\" " +
                      "between them, and the rarity. \"Add as new\" saves it in crafting-bases.json and prices it at once. Select a base in the list to " +
                      "change it here.",
        });
        DockPanel.SetDock(head, Dock.Top);
        host.Children.Add(head);

        var buttons = _bButtons;
        foreach (var b in new[] { _bAdd, _bSave, _bNew, _bRemove })
        {
            b.Margin = new Thickness(3, 0, 3, 0);
            b.MinHeight = 38;
            b.Padding = new Thickness(6, 0, 6, 0);
            ToolTipService.SetShowOnDisabled(b, true);
            buttons.Children.Add(b);
        }
        _bRemove.Foreground = CraftRes("VerdictWorse");
        var foot = new StackPanel { Children = { buttons, _bForm.Hint } };
        DockPanel.SetDock(foot, Dock.Bottom);
        host.Children.Add(foot);

        var form = new StackPanel();
        host.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = form,
            Padding = new Thickness(0, 0, 4, 0),
        });
        LayOutForm(_bForm, form.Children);

        _bForm.Hint.Foreground = Muted();
        // The tooltips that name the base being edited are set in DrawBuilderButtons.
        _bAdd.ToolTip = "Adds this base to crafting-bases.json as a base of its own and prices it at once (one trade search).";
        _bRemove.ToolTip = "Takes the base selected in the list out of crafting-bases.json.";
        _bForm.Drawn = DrawBuilderButtons;
        _bAdd.Click += async (_, _) => await BuilderAddAsync();
        _bSave.Click += async (_, _) => await BuilderSaveAsync();
        _bRemove.Click += (_, _) => BuilderRemove();
        _bNew.Click += (_, _) => BuilderNew();
        DrawBuilder();
    }

    /// <summary>
    /// A builder's parts laid out in `d`, in order: the item, the base, the prefixes, "and" / "or", the suffixes, the lines kept from the file, the
    /// rarity, the minimums and the name; their events wired to the form. The page's builder and the "New monitor" window both use it.
    /// </summary>
    void LayOutForm(BuilderForm f, UIElementCollection d)
    {
        // The approved builder (04): the item's buttons, the base, the rarity beside the two least numbers, the prefixes, "and" / "or" between two
        // lines, the suffixes, the pseudo modifiers (and the augments and corruption, which the mock-up leaves out but the builder has), the name.
        // CLAUDE-CHOICE(builder-order): the rarity and the least item level and sockets moved up under the base, as the mock-up has them | IMPLIES: the
        // "New monitor" window (the same form) shows them there too.
        d.Add(CraftLabel("ITEM", 6));
        d.Add(f.Categories);
        d.Add(f.Classes);
        d.Add(CraftLabel("BASE"));
        // TM5 (Dillon 12-06 16:48: "for armor ... it'd probably be helpful if you could select like the base, like int dex, strength sort of thing"):
        // the attributes' choice over the box, in the segmented pill the rarity has; DrawForm fills it and shows it for armour.
        f.AttributePill.Background = CraftRes("Glass");
        f.AttributePill.BorderBrush = CraftRes("Outline");
        f.AttributePill.BorderThickness = new Thickness(1);
        f.AttributePill.CornerRadius = new CornerRadius(18);
        f.AttributePill.Padding = new Thickness(3);
        f.AttributePill.HorizontalAlignment = HorizontalAlignment.Left;
        f.AttributePill.Margin = new Thickness(0, 0, 0, 8);
        f.AttributePill.Child = f.AttributeRow;
        d.Add(f.AttributePill);
        // The chosen base's picture before the box (04 draws it inside the box's pill, at its left).
        // CLAUDE-CHOICE(builder-base-art-beside): a 28 x 40 frame beside the box, not inside it - the shared drop-down's text place is fixed at its left
        // (Controls.xaml, a Theme file), so a picture inside would sit on the base's name | IMPLIES: the box is 36 narrower; the frame is empty until the
        // picture comes, and for no class chosen.
        var artFrame = new Border
        {
            Width = 28, Height = 40, Margin = new Thickness(0, 0, 8, 0), CornerRadius = (CornerRadius)FindResource("RadiusSm"), Background = CraftRes("Field"),
            BorderBrush = CraftRes("Outline"), BorderThickness = new Thickness(1), Child = f.BaseArt, VerticalAlignment = VerticalAlignment.Center,
        };
        f.BaseArt.Margin = new Thickness(2);
        DockPanel.SetDock(artFrame, Dock.Left);
        d.Add(new DockPanel { Children = { artFrame, f.BaseBox } });

        var mins = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        mins.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mins.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mins.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        UIElement Cell(string label, UIElement control, int column)
        {
            var cell = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0) };
            cell.Children.Add(CraftLabel(label));
            cell.Children.Add(control);
            Grid.SetColumn(cell, column);
            return cell;
        }
        // The rarity: the design's segmented pill (the picked one white).
        mins.Children.Add(Cell("RARITY", new Border
        {
            Background = CraftRes("Glass"), BorderBrush = CraftRes("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Child = f.Rarities,
        }, 0));
        // The lead's 12-06 note: a box under about 80 px wide takes the shared NumberBox (the pill's 8 px sides), at least 60 wide.
        f.LevelBox.Style = FindResource("NumberBox") as Style ?? f.LevelBox.Style;
        f.SocketsBox.Style = FindResource("NumberBox") as Style ?? f.SocketsBox.Style;
        mins.Children.Add(Cell("ITEM LEVEL ≥", f.LevelBox, 1));
        mins.Children.Add(Cell("SOCKETS ≥", f.SocketsBox, 2));
        d.Add(mins);

        DockPanel SideHead(TextBlock count)
        {
            count.Style = (Style)FindResource("SectionLabel");
            count.Margin = new Thickness(0);
            var right = new TextBlock { Text = "TIER", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(right, Dock.Right);
            return new DockPanel { Margin = new Thickness(2, 14, 2, 6), Children = { right, count } };
        }
        d.Add(SideHead(f.PrefixHead));
        d.Add(f.PrefixLines);
        d.Add(f.AddPrefix);
        // His "select in the middle like and or": a line, the two choices in their pill, a line.
        var join = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        join.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        join.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        join.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var pill = new Border
        {
            Background = CraftRes("Glass"), BorderBrush = CraftRes("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(3), Margin = new Thickness(10, 0, 10, 0), Child = f.JoinRow,
        };
        Grid.SetColumn(pill, 1);
        var leftRule = new Border { Height = 1, Background = CraftRes("Outline"), VerticalAlignment = VerticalAlignment.Center };
        var rightRule = new Border { Height = 1, Background = CraftRes("Outline"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(rightRule, 2);
        join.Children.Add(leftRule);
        join.Children.Add(pill);
        join.Children.Add(rightRule);
        d.Add(join);
        d.Add(SideHead(f.SuffixHead));
        d.Add(f.SuffixLines);
        d.Add(f.AddSuffix);
        d.Add(f.SlotsNote);
        d.Add(CraftLabel("PSEUDO MODIFIERS"));
        d.Add(f.PseudoLines);
        d.Add(f.AddPseudo);
        d.Add(CraftLabel("AUGMENTS - IN ITS SOCKETS, NO SLOT"));
        d.Add(f.AugmentLines);
        d.Add(f.AddAugment);
        d.Add(CraftLabel("CORRUPTION - THE ITEM IS CORRUPTED, NO SLOT"));
        d.Add(f.CorruptionLines);
        d.Add(f.AddCorruption);
        d.Add(f.Others);
        var name = CraftLabel("NAME");
        name.Inlines.Add(new System.Windows.Documents.Run("   filled from your choices until you type one") { Foreground = CraftRes("OnSurfaceFaint") });
        d.Add(name);
        d.Add(f.NameBox);

        // The "+ add" places: the design's dashed buttons, full width, their words at the left (04's "+ add a pseudo modifier").
        foreach (var add in new[] { f.AddPrefix, f.AddSuffix, f.AddPseudo, f.AddAugment, f.AddCorruption })
        {
            add.Style = (Style)FindResource("DashedButton");
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.HorizontalContentAlignment = HorizontalAlignment.Left;
            add.Padding = new Thickness(14, 8, 14, 8);
            add.Margin = new Thickness(0, 2, 0, 0);
        }
        f.Categories.Margin = new Thickness(-3, 0, -3, 0);

        f.SlotsNote.Foreground = VerdictRed;
        f.LevelBox.ToolTip = "Only items of this item level or higher (0 = any).";
        f.SocketsBox.ToolTip = "Only items with this many sockets or more (0 = any).";
        f.Filling = true;
        f.LevelBox.Text = "0";
        f.SocketsBox.Text = "0";
        f.Filling = false;
        ToolTipService.SetShowOnDisabled(f.AddPrefix, true);
        ToolTipService.SetShowOnDisabled(f.AddSuffix, true);
        ToolTipService.SetShowOnDisabled(f.AddPseudo, true);
        ToolTipService.SetShowOnDisabled(f.AddAugment, true);
        ToolTipService.SetShowOnDisabled(f.AddCorruption, true);
        f.NameBox.TextChanged += (_, _) =>
        {
            if (!f.Filling) f.S.NameTyped = f.NameBox.Text.Trim().Length > 0;
        };
        f.BaseBox.SelectionChanged += (_, _) =>
        {
            if (f.Filling || f.BaseBox.SelectedItem is not ComboBoxItem { Tag: string baseType }) return;
            if (baseType == f.S.BaseType) return;
            f.S.BaseType = baseType;
            DrawForm(f, fillBaseBox: false); // the box is not refilled inside its own selection change
        };
        // TM4: a star clicked in the open list moves its base in the order only when the list closes.
        // CLAUDE-CHOICE(base-box-star-reorders-on-close): the open list keeps its order while he stars bases; it is filled again in the new order when it
        // closes | IMPLIES: the list does not jump under the mouse; a base just starred is at the top the next time the list opens.
        f.BaseBox.DropDownClosed += (_, _) =>
        {
            if (!f.StarsChanged) return;
            f.StarsChanged = false;
            FillBaseBox(f);
        };
        // F3, the keyboard: Space in the open list stars or unstars the highlighted base (its row is drawn again; nothing is picked, the list stays open).
        f.BaseBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || !f.BaseBox.IsDropDownOpen) return;
            if (f.BaseBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.IsHighlighted) is not { Content: BaseOption option, Tag: string name } item
                || name.Length == 0) return;
            e.Handled = true;
            if (ToggleFavourite(name) is { } error)
            {
                item.ToolTip = "NOT SAVED: " + error;
                return;
            }
            f.StarsChanged = true;
            item.Content = null;
            item.Content = option; // the row's view built again, with its star as now saved
        };
        f.AddPrefix.Click += (_, _) => AddFormLine(f, "prefix");
        f.AddSuffix.Click += (_, _) => AddFormLine(f, "suffix");
        f.AddPseudo.Click += (_, _) => AddFormLine(f, "pseudo");
        f.AddAugment.Click += (_, _) => AddFormLine(f, AugmentGen);
        f.AddCorruption.Click += (_, _) => AddFormLine(f, CorruptedGen);
    }

    /// <summary>How a choice button is drawn (04 / 11): a category tile, a class pill, or one part of a segmented pill (rarity, and / or).</summary>
    enum ChoiceLook { Category, Class, Segment }

    /// <summary>
    /// A button among choices, in the approved look: a category tile (the chosen one white), a class pill (the chosen one indigo), or a part of a
    /// segmented pill (the chosen one white, the others its muted words).
    /// </summary>
    Button ChoiceButton(string text, bool on, Action click, string? tip = null, ChoiceLook look = ChoiceLook.Class)
    {
        var b = new Button { Content = text, ToolTip = tip };
        switch (look)
        {
            case ChoiceLook.Category:
                if (on) b.Style = (Style)FindResource("PrimaryButton");
                else
                {
                    b.Background = CraftRes("SurfaceRaised");
                    b.BorderBrush = CraftRes("Outline");
                }
                b.Margin = new Thickness(3, 0, 3, 0);
                b.Padding = new Thickness(4, 0, 4, 0);
                b.MinHeight = 38;
                break;
            case ChoiceLook.Class:
                b.Margin = new Thickness(0, 0, 5, 5);
                b.Padding = new Thickness(11, 4, 11, 5);
                b.FontSize = 12;
                b.FontWeight = FontWeights.Normal;
                if (on)
                {
                    b.Background = CraftTint("AccentIndigo", 0x33);
                    b.BorderBrush = CraftTint("AccentIndigo", 0x99);
                    b.Foreground = CraftRes("OnSurface");
                }
                else b.Foreground = CraftRes("OnSurfaceMuted");
                break;
            default:
                if (on) b.Style = (Style)FindResource("PrimaryButton");
                else
                {
                    b.Background = Brushes.Transparent;
                    b.BorderBrush = Brushes.Transparent;
                    b.Foreground = CraftRes("OnSurfaceMuted");
                }
                b.Margin = new Thickness(0);
                b.Padding = new Thickness(11, 4, 11, 5);
                b.FontSize = 12;
                break;
        }
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>The page's builder drawn from its state.</summary>
    void DrawBuilder(bool fillBaseBox = true) => DrawForm(_bForm, fillBaseBox);

    /// <summary>The page's own parts, after each DrawForm: which base of the list is being edited, and which buttons work.</summary>
    void DrawBuilderButtons()
    {
        var s = _bForm.S;
        _bEditing.Text = s.EditingIndex is { } at ? $"editing {Ordinal(at + 1)} in the list" : "";
        _bEditingChip.ToolTip = s.EditingIndex is null ? null
            : $"Editing \"{s.EditingName}\" from the list: Update writes these choices over it, Add as new keeps it and adds another, Remove takes it out, " +
              "Clear stops editing it.";
        _bEditingChip.Visibility = s.EditingIndex is null ? Visibility.Collapsed : Visibility.Visible;
        // CLAUDE-CHOICE(update-only-while-editing): Update and Remove show only while a base from the list is being edited (hidden, not grayed, with
        // nothing selected), so the row reads "Add as new, Clear" when there is nothing to update - his "Maybe if I'm actually editing something, can we
        // make it the save button say update?" | IMPLIES: the row has two buttons, each twice as wide, until a base is picked in the list.
        var editing = s.EditingIndex is not null;
        _bSave.Visibility = _bRemove.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _bButtons.Columns = editing ? 4 : 2;
        _bSave.IsEnabled = editing;
        _bRemove.IsEnabled = editing;
        _bAdd.IsEnabled = s.ItemClass.Length > 0;
        _bSave.ToolTip = editing
            ? $"Writes these choices over \"{s.EditingName}\" ({Ordinal(s.EditingIndex!.Value + 1)} in the list); its try and its outcomes stay with it. " +
              "Priced again at once when its search changed. To keep it and make another, use Add as new."
            : null;
        _bNew.ToolTip = editing
            ? $"Stops editing \"{s.EditingName}\" (it stays in the list as it is) and empties the builder - nothing is saved."
            : "Empties the builder - nothing is saved.";
    }

    /// <summary>A builder's changing parts drawn from its state: the category and class buttons, the base box, the prefix and suffix lines, the join,
    /// the lines kept from the file, the rarity and the name (while he has not typed one); then its owner's own parts (Drawn).</summary>
    void DrawForm(BuilderForm f, bool fillBaseBox = true)
    {
        var s = f.S;
        f.Categories.Children.Clear();
        foreach (var c in BuilderCategories)
            f.Categories.Children.Add(ChoiceButton(c.Name, c.Name == s.Category, () => BuilderCategoryChosen(f, c.Name), look: ChoiceLook.Category));

        f.Classes.Children.Clear();
        var category = BuilderCategories.FirstOrDefault(c => c.Name == s.Category) ?? BuilderCategories[0];
        foreach (var cls in category.Classes)
            f.Classes.Children.Add(ChoiceButton(CraftClassName(cls), cls == s.ItemClass, () => BuilderClassChosen(f, cls)));

        DrawAttributeChoice(f);
        if (fillBaseBox) FillBaseBox(f);
        // The chosen base's picture, asked for only when the base (or the class, for "Any") changed.
        var artPath = s.ItemClass.Length == 0 ? null : BaseArtPath(s.BaseType, s.ItemClass);
        if (artPath != f.BaseArtPath)
        {
            f.BaseArtPath = artPath;
            f.BaseArt.Source = null;
            ShowGameArt(artPath, p => f.BaseArt.Source = p, () => f.BaseArtPath == artPath);
        }
        DrawLines(f, "prefix");
        f.JoinRow.Children.Clear();
        // His "select in the middle like and or".
        f.JoinRow.Children.Add(ChoiceButton("and", s.Join != "or", () => BuilderJoinChosen(f, "and"), "The item must have every line.", ChoiceLook.Segment));
        f.JoinRow.Children.Add(ChoiceButton("or", s.Join == "or", () => BuilderJoinChosen(f, "or"),
            "The item must have at least one of them (the trade site's Count group, at least 1).", ChoiceLook.Segment));
        DrawLines(f, "suffix");
        DrawLines(f, "pseudo");
        DrawLines(f, AugmentGen);
        DrawLines(f, CorruptedGen);

        // CLAUDE-CHOICE(builder-over-slots): lines past the rarity's slots stay (another rarity takes none off, as New item's over-slots); with "and" a red
        // note says no such item can be found. A pseudo modifier is in no slot (its own list).
        var (prefixSlots, suffixSlots) = s.Rarity switch { "magic" => (1, 1), "normal" => (0, 0), _ => (BuilderMaxPerSide, BuilderMaxPerSide) };
        var over = s.Join != "or" && (s.Prefixes.Count > prefixSlots || s.Suffixes.Count > suffixSlots);
        f.SlotsNote.Text = !over ? ""
            : s.Rarity == "normal" ? "A normal item has no prefixes or suffixes, so no item has these lines: choose another rarity, or take them off."
            : "A magic item has one prefix and one suffix at most, so no magic item has all these lines: choose another rarity, \"or\", or take some off.";
        f.SlotsNote.Visibility = over ? Visibility.Visible : Visibility.Collapsed;
        // 04's "PREFIX 1 OF 1": the lines a side has, of the slots the rarity gives it.
        f.PrefixHead.Text = $"PREFIX {s.Prefixes.Count} OF {prefixSlots}";
        f.SuffixHead.Text = $"SUFFIX {s.Suffixes.Count} OF {suffixSlots}";

        f.Others.Children.Clear();
        if (s.Others.Count > 0)
        {
            f.Others.Children.Add(CraftLabel($"ALSO SEARCHED - FROM THE FILE, PAST {BuilderMaxPerSide} A SIDE OR ITS SIDE NOT KNOWN"));
            foreach (var other in s.Others.ToList())
            {
                var row = new DockPanel();
                var drop = CraftRemoveButton("Take this affix out of the base.", () =>
                {
                    s.Others.Remove(other);
                    DrawForm(f);
                });
                DockPanel.SetDock(drop, Dock.Right);
                row.Children.Add(drop);
                var tier = CraftChip(TierWords(other));
                DockPanel.SetDock(tier, Dock.Right);
                row.Children.Add(tier);
                row.Children.Add(new TextBlock { Text = CraftShown(other.Text), Foreground = CraftRes("Mod"), FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                f.Others.Children.Add(new Border { Style = (Style)FindResource("Bubble"), Child = row });
            }
        }

        f.Rarities.Children.Clear();
        // His "and then you can set your rarity like magic".
        foreach (var (value, shown) in BuilderRarities)
            f.Rarities.Children.Add(ChoiceButton(shown, value == s.Rarity, () =>
            {
                s.Rarity = value;
                DrawForm(f);
            }, look: ChoiceLook.Segment));

        if (!s.NameTyped)
        {
            f.Filling = true;
            f.NameBox.Text = AutoName(s);
            f.Filling = false;
        }
        f.Drawn?.Invoke();
    }

    /// <summary>
    /// One side's lines (Dillon 12-06 06:50: "ways to select more modifiers. They should also have the different settings in it"): each line with its
    /// settings (TierWords: its tier floor, or the least it must be) and a hybrid's other lines with it; a click on a line opens its slider (TM6,
    /// SpecAdjuster); ✕ takes it off, its hybrid's other lines with it. "+ add a prefix" / "+ add a suffix" opens the shared stay-open picker
    /// (OpenFormPicker), up to BuilderMaxPerSide a side. "pseudo": the pseudo modifiers, their own list in no slot.
    /// </summary>
    void DrawLines(BuilderForm f, string generation)
    {
        var s = f.S;
        var lines = LinesOf(s, generation);
        var host = generation switch
        {
            "prefix" => f.PrefixLines, "suffix" => f.SuffixLines, AugmentGen => f.AugmentLines, CorruptedGen => f.CorruptionLines, _ => f.PseudoLines,
        };
        var add = generation switch { "prefix" => f.AddPrefix, "suffix" => f.AddSuffix, AugmentGen => f.AddAugment, CorruptedGen => f.AddCorruption, _ => f.AddPseudo };
        var word = LineWord(generation);
        // A pseudo modifier needs no item (the site's totals are the same for every item); an augment or a corruption comes from the game's files.
        var why = generation == "pseudo" ? null
            : s.ItemClass.Length == 0 ? "Choose the item first."
            : IsSlotless(generation) ? SlotlessWhy(generation, BuilderBaseNames(s.ItemClass, s.BaseType), s.BaseType.Length > 0 ? null : s.ItemClass,
                s.BaseType.Length > 0 ? s.BaseType : CraftClassName(s.ItemClass))
            : _e.ModTiers is null && GameMods.Current is null ? "RePoE's mod list is not loaded yet, so the affixes are not known - try again in a moment."
            : null;
        host.Children.Clear();
        // CLAUDE-CHOICE(builder-empty-side): a side with no line shows only its dashed "+ add" (the mock-up's pseudo modifiers), not "No prefix yet." |
        // IMPLIES: an empty side reads as its add button.
        foreach (var line in lines.ToList())
        {
            // Each line in its faint bubble (his 12-06: "a faint bubbling around them"): the line in the modifier colour (a click chooses another in its
            // place), its tier chip, its ✕ (04).
            var row = new DockPanel();
            var clear = CraftRemoveButton($"Take this {word} off.", () =>
            {
                DropHybridRest(s, line);
                lines.Remove(line);
                if (_formAdjusting.TryGetValue(f, out var adjusting) && ReferenceEquals(adjusting, line)) _formAdjusting.Remove(f);
                DrawForm(f);
            });
            DockPanel.SetDock(clear, Dock.Right);
            row.Children.Add(clear);
            var tier = CraftChip(TierWords(line));
            DockPanel.SetDock(tier, Dock.Right);
            row.Children.Add(tier);
            // A hybrid's other lines under it ("with it"), as the picker adds them together.
            var shown = CraftShown(line.Text) + (s.HybridRest.TryGetValue(line, out var rest)
                ? string.Concat(rest.Select(r => "\n    with it: " + CraftShown(r.Text) + (r.Min is { } m ? $" (at least {m.ToString("0.##", CultureInfo.InvariantCulture)})" : "")))
                : "");
            // TM6 (Dillon 12-06 16:48: "clicking to go ahead and adjust the slider sort of thing would be ideal"): a click opens the line's slider under it
            // (its tier, or a pseudo modifier's least), a second click closes it.
            // CLAUDE-CHOICE(line-click-adjusts): a click on a builder line opens its slider in place of choosing another modifier for it
            // (ReplaceFormLine, gone - no other way reached it); another modifier is ✕ then + add | IMPLIES: a line is never swapped in one step.
            var adjusting = _formAdjusting.TryGetValue(f, out var openLine) && ReferenceEquals(openLine, line);
            var pick = new Button
            {
                Content = new TextBlock { Text = shown, TextWrapping = TextWrapping.Wrap, Foreground = CraftRes("Mod"), FontSize = 13 },
                HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, FontWeight = FontWeights.Normal,
                IsEnabled = why is null,
                ToolTip = why ?? (adjusting ? "Click to close its slider." : SpecAdjustTip(generation)),
            };
            ToolTipService.SetShowOnDisabled(pick, true);
            pick.Click += (_, _) =>
            {
                if (adjusting) _formAdjusting.Remove(f);
                else _formAdjusting.AddOrUpdate(f, line);
                DrawForm(f);
            };
            row.Children.Add(pick);
            var bubble = new Border { Style = (Style)FindResource("Bubble"), Padding = new Thickness(12, 5, 8, 5), Child = row };
            host.Children.Add(bubble);
            if (!adjusting || why != null) continue;
            bubble.BorderBrush = CraftRes("AccentIndigo");
            bubble.Margin = new Thickness(0);
            bubble.CornerRadius = new CornerRadius(8, 8, 0, 0);
            host.Children.Add(SpecAdjuster(line, rest ?? [], generation, BuilderBaseNames(s.ItemClass, s.BaseType, s.Attributes), s.BaseType.Length > 0 ? null : s.ItemClass,
                () => DrawForm(f)));
        }
        var room = lines.Count < MaxLines(generation);
        add.IsEnabled = why is null && room;
        add.ToolTip = why ?? (generation == "pseudo" ? "Choose a pseudo modifier (a total the trade site adds up from the item's lines) and the least it must be."
            : generation == AugmentGen ? "Choose an augment the item can take (from the game's files: Augment and Bonded Modifiers) and its tier; it is searched as the augment line."
            : generation == CorruptedGen ? "Choose a corruption the item can have (from the game's files: Corrupted and Orb of Sacrifice) and its tier; the search then asks for corrupted items."
            : room ? $"Choose a {word} and the tier it must be at least (the modifier window, with its categories and hybrids)."
            : $"A rare has at most {BuilderMaxPerSide} {word}es: take one off (✕) to add another.");
    }

    /// <summary>A builder's list for a side: its prefixes, its suffixes, or ("pseudo") its pseudo modifiers.</summary>
    static List<AffixSpec> LinesOf(BuilderState s, string generation) => generation switch
    {
        "prefix" => s.Prefixes,
        "suffix" => s.Suffixes,
        AugmentGen => s.Augments,
        CorruptedGen => s.Corruptions,
        _ => s.Pseudos,
    };

    /// <summary>How many lines a list holds at most: BuilderMaxPerSide a side; pseudo modifiers, augments and corruptions are in no slot.
    /// CLAUDE-CHOICE(builder-slotless-no-limit): no most for augments or corruptions (the builder does not know the item's sockets) | IMPLIES: a base can
    /// ask for more augments than any item has sockets, and then finds nothing.</summary>
    static int MaxLines(string generation) => generation is "prefix" or "suffix" ? BuilderMaxPerSide : int.MaxValue;

    /// <summary>A line's kind in words. Dillon 12-06: "instead of calling it totals, can you call it pseudo modifiers?"</summary>
    static string LineWord(string generation) => generation switch
    {
        "pseudo" => "pseudo modifier", AugmentGen => "augment", CorruptedGen => "corruption", _ => generation,
    };

    /// <summary>"+ add a prefix" / "+ add a suffix" / "+ add a pseudo modifier" / augment / corruption: the shared stay-open picker on this base (TM6,
    /// Dillon 12-06 16:48: "We can sort of just keep adding modifiers for it. Like right now, it's kicking me out every time I do it."): each + Add puts
    /// its line at the end of its list at once (a pseudo modifier chosen through a side goes to the pseudo modifiers), a hybrid's other lines with it,
    /// and the builder redraws behind the picker, which stays open (OpenFormPicker, MainWindow.PickerTarget.cs).</summary>
    void AddFormLine(BuilderForm f, string generation)
    {
        var s = f.S;
        if (LinesOf(s, generation).Count >= MaxLines(generation)) return;
        f.Hint.Text = "";
        OpenFormPicker(f, generation);
    }

    /// <summary>A line taken off or chosen again: its hybrid's other lines go with it.</summary>
    static void DropHybridRest(BuilderState s, AffixSpec line) => s.HybridRest.Remove(line);

    /// <summary>
    /// Every line of a builder in the order it is saved (the base's Affixes list, as crafting-bases.json has always held it): the loaded base's lines
    /// still here in the file's order, then each new line - the prefixes' (a hybrid's other lines after it), the suffixes', the pseudo modifiers', the
    /// lines kept from the file. A base loaded and saved unchanged keeps its order, so its search (SearchKey) and its price stay.
    /// </summary>
    static List<AffixSpec> FormLines(BuilderState s)
    {
        List<AffixSpec> now = [.. s.Prefixes.Concat(s.Suffixes).Concat(s.Augments).Concat(s.Corruptions)
                .SelectMany(a => s.HybridRest.TryGetValue(a, out var rest) ? rest.Prepend(a) : new[] { a }),
            .. s.Pseudos, .. s.Others];
        var here = new HashSet<AffixSpec>(now, ReferenceEqualityComparer.Instance);
        var loaded = s.Loaded.Where(here.Contains).ToList();
        var fromFile = new HashSet<AffixSpec>(loaded, ReferenceEqualityComparer.Instance);
        return [.. loaded, .. now.Where(a => !fromFile.Contains(a))];
    }

    /// <summary>A base's level in the base lists: "required level 78", or "no required level" (RePoE's requirements.level).
    /// CLAUDE-CHOICE(required-level-everywhere): the crafting page's base lists say it as New item's list does - Dillon 12-06 05:09, of New item: "When
    /// note doesn't say drops from level 79, it should say that required level blank".</summary>
    static string RequiredWords(int level) => level > 0 ? $"required level {level}" : "no required level";

    /// <summary>
    /// A category chosen. CLAUDE-CHOICE(builder-category-clears): another category clears the item class, the base and the prefix and suffix lines (they
    /// were chosen for the old class); the same category again changes nothing.
    /// </summary>
    void BuilderCategoryChosen(BuilderForm f, string category)
    {
        var s = f.S;
        if (category == s.Category) return;
        s.Category = category;
        s.ItemClass = "";
        s.BaseType = "";
        s.Attributes = null; // TM5: another class shows all its bases
        ClearSides(s);
        DrawForm(f);
    }

    /// <summary>
    /// An item class chosen (his "then you select your weapon type"). CLAUDE-CHOICE(builder-class-clears): another class sets the base back to "Any" and
    /// clears the prefix and suffix lines (another class rolls other affixes); affixes kept from the file stay.
    /// </summary>
    void BuilderClassChosen(BuilderForm f, string itemClass)
    {
        var s = f.S;
        if (itemClass == s.ItemClass) return;
        s.ItemClass = itemClass;
        s.BaseType = "";
        s.Attributes = null; // TM5: another class shows all its bases
        ClearSides(s);
        DrawForm(f);
    }

    static void ClearSides(BuilderState s)
    {
        s.Prefixes.Clear();
        s.Suffixes.Clear();
        // Augments and corruptions are the class's too (CLAUDE-CHOICE(builder-class-clears)).
        s.Augments.Clear();
        s.Corruptions.Clear();
        s.HybridRest.Clear();
    }

    void BuilderJoinChosen(BuilderForm f, string join)
    {
        f.S.Join = join;
        DrawForm(f);
    }

    /// <summary>
    /// The base box: "Any (class)" first, then each base of the class by the level it drops from.
    /// CLAUDE-CHOICE(builder-any-default): "Any (class)" is chosen until he picks a base.
    /// </summary>
    void FillBaseBox(BuilderForm f)
    {
        var box = f.BaseBox;
        var s = f.S;
        f.Filling = true;
        try
        {
            box.Items.Clear();
            var cls = s.ItemClass;
            box.IsEnabled = cls.Length > 0;
            if (cls.Length == 0)
            {
                box.Items.Add(new ComboBoxItem { Content = "Choose the item first", Tag = "" });
                box.SelectedIndex = 0;
                return;
            }
            // With an attribute chosen, "Any" is any base of that attribute: the pick is part of the search (Dillon 12-16 07:15 UTC: "Selected strength, but
            // you've gone ahead and shown me strength and int gloves."; before round 57 it only shortened this list).
            box.Items.Add(new ComboBoxItem { Content = $"Any {ClassWords(s)}", Tag = "" });
            // TM4: favourites first, then jewellery A-Z and the rest by required level, highest first ("[DNT" bases never offered) - BaseChoice.Order;
            // TM5: an armour class's bases by the attributes chosen, each naming its own ("Freebooter Cap - Dex/Int").
            var named = AttributesSplit(cls);
            var names = BaseChoice.Order((_builderBases ?? []).Where(b => b.ItemClass == cls))
                .Where(b => s.Attributes is not { } want || BaseChoice.AttributesOf(b.Name) == want).ToList();
            foreach (var b in names)
            {
                var words = named ? BaseChoice.AttributeWords(BaseChoice.AttributesOf(b.Name)) : "";
                var shown = $"{b.Name}{(words.Length > 0 ? " - " + words : "")}   ({RequiredWords(b.RequiredLevel)})";
                var option = new BaseOption(shown, () => BaseOptionView(f, b.Name, shown));
                var item = new ComboBoxItem { Content = option, ContentTemplate = BaseOptionTemplate, Tag = b.Name };
                TextSearch.SetText(item, b.Name);
                box.Items.Add(item);
            }
            if (s.BaseType.Length > 0 && names.All(b => b.Name != s.BaseType))
                box.Items.Add(new ComboBoxItem { Content = s.BaseType, Tag = s.BaseType });
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.BaseType) ?? box.Items[0];
        }
        finally
        {
            f.Filling = false;
        }
    }

    // ---------- TM4 / TM5: the base lists' favourites and armour attributes ----------

    /// <summary>
    /// The classes whose base lists get the attributes' choice and name each base's attributes. Dillon 12-06 16:48: "One note as well for armor is that
    /// it'd probably be helpful if you could select like the base, like int dex, strength sort of thing. ... Like is a freebooter cap index or is it which?"
    /// CLAUDE-CHOICE(attributes-armour-classes): the four armour classes and the Shield (its bases split by str_shield / str_dex_shield / str_int_shield
    /// as armour's are) | IMPLIES: weapons, foci, quivers and jewellery have no choice and no attribute words.
    /// </summary>
    static readonly HashSet<string> AttributeClasses = new(StringComparer.OrdinalIgnoreCase) { "Helmet", "Body Armour", "Gloves", "Boots", "Shield", "TowerShield", "Targe", "CrestShield" };   // CLAUDE-CHOICE(shield-classes-1.0)

    /// <summary>True when a class's bases are named and chosen by their attributes: an armour class (AttributeClasses) whose bases have more than one.</summary>
    bool AttributesSplit(string itemClass) =>
        AttributeClasses.Contains(itemClass)
        && (_builderBases ?? []).Where(b => b.ItemClass == itemClass).Select(b => BaseChoice.AttributesOf(b.Name)).Distinct().Count() > 1;

    /// <summary>The attribute groups in the choice's order: the single ones, then the pairs, then all three.</summary>
    static readonly BaseAttributes[] AttributeOrder =
    [
        BaseAttributes.Str, BaseAttributes.Dex, BaseAttributes.Int,
        BaseAttributes.Str | BaseAttributes.Dex, BaseAttributes.Str | BaseAttributes.Int, BaseAttributes.Dex | BaseAttributes.Int,
        BaseAttributes.Str | BaseAttributes.Dex | BaseAttributes.Int,
    ];

    /// <summary>
    /// The attributes' choice over a builder's base box: All, then each group the class's bases have.
    /// CLAUDE-CHOICE(attributes-exact): a choice shows the bases of exactly those attributes - "Dex" the pure Dexterity bases, "Dex/Int" the hybrids;
    /// a base with none (the game gives some none) only under All | IMPLIES: a Dex/Int helmet is not listed under Dex.
    /// </summary>
    void DrawAttributeChoice(BuilderForm f)
    {
        var s = f.S;
        f.AttributeRow.Children.Clear();
        if (s.ItemClass.Length == 0 || !AttributesSplit(s.ItemClass))
        {
            f.AttributePill.Visibility = Visibility.Collapsed;
            return;
        }
        f.AttributePill.Visibility = Visibility.Visible;
        var present = (_builderBases ?? []).Where(b => b.ItemClass == s.ItemClass).Select(b => BaseChoice.AttributesOf(b.Name)).ToHashSet();
        f.AttributeRow.Children.Add(ChoiceButton("All", s.Attributes is null, () => BuilderAttributesChosen(f, null),
            $"Every {CraftClassName(s.ItemClass)} base", ChoiceLook.Segment));
        foreach (var a in AttributeOrder.Where(present.Contains))
        {
            var words = BaseChoice.AttributeWords(a);
            f.AttributeRow.Children.Add(ChoiceButton(words, s.Attributes == a, () => BuilderAttributesChosen(f, a),
                $"Only {words} {CraftClassName(s.ItemClass)}: the list of bases and the search", ChoiceLook.Segment));
        }
    }

    void BuilderAttributesChosen(BuilderForm f, BaseAttributes? a)
    {
        if (f.S.Attributes == a) return;
        f.S.Attributes = a;
        // CLAUDE-CHOICE(attributes-drop-other-base): a base picked before that is not of the attribute gives way to "Any (attribute) (class)" | IMPLIES: the
        // pick never searches a base of another attribute; "All" leaves the base picked.
        if (a is { } want && f.S.BaseType.Length > 0 && BaseChoice.AttributesOf(f.S.BaseType) != want) f.S.BaseType = "";
        DrawForm(f);
    }

    /// <summary>A base in the base box: its words (the closed box and the keyboard read them) and its view (a star and the words).</summary>
    public sealed class BaseOption(string shown, Func<UIElement> build)
    {
        public UIElement View => build();
        public override string ToString() => shown;
    }

    /// <summary>The base box's items' template: the option's View, built for each place it shows (the open list, the closed box).
    /// CLAUDE-CHOICE(base-box-view-template): a template that shows a fresh view each time, as New item's rows do, so the closed box can show the picked
    /// base too | IMPLIES: the closed box shows the base's star (not clickable there); its star is clicked in the open list.</summary>
    static readonly DataTemplate BaseOptionTemplate = MakeBaseOptionTemplate();

    static DataTemplate MakeBaseOptionTemplate()
    {
        var view = new FrameworkElementFactory(typeof(ContentPresenter));
        view.SetBinding(ContentPresenter.ContentProperty, new System.Windows.Data.Binding(nameof(BaseOption.View)));
        var template = new DataTemplate { VisualTree = view };
        template.Seal();
        return template;
    }

    UIElement BaseOptionView(BuilderForm f, string baseName, string shown)
    {
        var star = BaseStarButton(baseName, () => f.StarsChanged = true, inOpenList: true);
        DockPanel.SetDock(star, Dock.Left);
        return new DockPanel { Children = { star, new TextBlock { Text = shown, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } };
    }

    /// <summary>
    /// A base's favourite star (TM4, Dillon 12-06 16:48: "if we get favorites to this too, so they appear at the top, but otherwise appears in alphabetical
    /// order"): gold when starred, an outline when not; a click stars or unstars it in base-favourites.json at once and calls `changed`. A save that
    /// fails leaves the star as it was and says why on it, as the modifier stars do (ShowStarError).
    /// CLAUDE-CHOICE(base-star-gold): the modifier stars' gold (StarGold) and outline, one size smaller (20) | IMPLIES: a starred base reads like a
    /// gold-starred modifier.
    /// </summary>
    /// <remarks>
    /// F3 - in the open base drop-down (inOpenList) the star is safe by code: it takes the press itself. A ComboBoxItem picks its base and closes the
    /// list on its own mouse-up (ComboBoxItem.OnMouseLeftButtonUp -> the box's NotifyComboBoxItemMouseUp); the star marks the press and the release
    /// Handled while they tunnel to it (PreviewMouseLeftButtonDown / Up), so neither reaches the item's handlers (they do not run for a Handled event), and
    /// it toggles the favourite on the release itself (Click is not used there). The keyboard: Space in the open list toggles the highlighted base
    /// (the box's PreviewKeyDown, LayOutForm). It is not focusable there, so the arrows keep moving through the list.
    /// </remarks>
    Button BaseStarButton(string baseName, Action? changed = null, bool inOpenList = false)
    {
        var button = new Button
        {
            Width = 20, Height = 20, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
            Focusable = !inOpenList,
        };
        void ShowFavourite()
        {
            var on = BaseChoice.IsFavourite(baseName);
            button.Content = new TextBlock
            {
                Text = on ? "★" : "☆", FontSize = 14, Margin = new Thickness(0, -2, 0, 0), Foreground = on ? StarGold : Muted(),
            };
            button.ToolTip = on
                ? $"{baseName} is a favourite: listed first in every base list. A click takes it out of the favourites."
                : $"A click makes {baseName} a favourite: listed first in every base list (saved in {BaseChoice.FileName}).";
            System.Windows.Automation.AutomationProperties.SetName(button, $"Favourite {(on ? "on" : "off")}: {baseName}");
            if (BaseChoice.LoadError is { } readError)
                ShowStarError(button, $"{BaseChoice.FileName} did not read ({readError}): a click changes nothing until the file is corrected.");
        }
        ShowFavourite();
        void Toggle()
        {
            if (ToggleFavourite(baseName) is { } error)
            {
                ShowStarError(button, error);
                return;
            }
            ShowFavourite();
            changed?.Invoke();
        }
        if (!inOpenList)
        {
            button.Click += (_, _) => Toggle();
            return button;
        }
        var pressed = false;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pressed = true;
            e.Handled = true;
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!pressed) return;
            pressed = false;
            Toggle();
        };
        button.MouseLeave += (_, _) => pressed = false;
        return button;
    }

    /// <summary>A base's favourite turned over and saved (base-favourites.json); the reason, logged, when it was not saved, else null.</summary>
    static string? ToggleFavourite(string baseName)
    {
        var on = !BaseChoice.IsFavourite(baseName);
        try
        {
            BaseChoice.SetFavourite(baseName, on);
            Log.Info($"Base favourite: {baseName} -> {(on ? "starred" : "unstarred")} ({BaseChoice.FileName})");
            return null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Error("base favourite", $"{BaseChoice.FileName} was not written, so {baseName} did not change: {ex.Message}", ex);
            return ex.Message;
        }
    }

    /// <summary>RePoE's equipment bases (the copy the app keeps in its data folder), for the class's bases and the affixes they roll; the page's builder
    /// and an open "New monitor" window drawn again when they come in.</summary>
    async Task LoadBuilderBasesAsync()
    {
        if (_builderBasesLoading) return;
        _builderBasesLoading = true;
        try
        {
            var list = await EquipmentBases.LoadAsync();
            if (list.Count == 0) return; // not downloaded yet: tried again when the page is shown next
            _builderBases = list;
            if (_craftingBuilt) DrawBuilder();
            // The list again, so an "any (class)" base gets its class's first base's picture (CLAUDE-CHOICE(any-class-art)).
            if (_craftingBuilt && !Editing(BasesGrid)) RedrawBaseRows();
            if (_monitorForm is { } open) DrawForm(open);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            Log.Error("crafting bases, base list", ex.Message, ex);
        }
        finally
        {
            _builderBasesLoading = false;
        }
    }

    /// <summary>
    /// The affixes a class (or one base of it) can roll on one side, from RePoE's mods (ModTiers, as the price check's affix picker reads them), each with
    /// its trade text (the exact text stored in the file, " (Local)" and all). For "Any (class)" it is every base of the class together: an affix any of
    /// them rolls, with the tiers of the base that has the most of them.
    /// CLAUDE-CHOICE(builder-affix-union): for "Any", the union over the class's bases, the longest tier list kept (the lead's brief).
    /// Only affixes whose text the trade site's stat list finds (StatIndex.ExplicitId, which BaseTracker searches by) are offered.
    /// </summary>
    List<(ModTiers.Affix Affix, string Text)> ClassAffixes(string itemClass, string baseType, string generation, out string? why)
    {
        why = null;
        if (_e.ModTiers is not { } table || _e.Stats is null || _e.Names is null)
        {
            why = "RePoE's mod list is not loaded yet - try again in a moment.";
            return [];
        }
        var names = baseType.Length > 0 ? [baseType] : (_builderBases ?? []).Where(b => b.ItemClass == itemClass).Select(b => b.Name).ToList();
        if (names.Count == 0)
        {
            why = "RePoE's base list is not in the data folder yet (the app downloads it at start) - try again in a moment.";
            return [];
        }
        var byStat = new Dictionary<string, ModTiers.Affix>();
        foreach (var name in names)
        {
            if (_e.Names.Tags(name) is not { } tags) continue;
            foreach (var a in table.AffixesFor(tags, name, generation))
                if (a.Tiers.Count > 0 && (!byStat.TryGetValue(a.StatKey, out var had) || a.Tiers.Count > had.Tiers.Count))
                    byStat[a.StatKey] = a;
        }
        var list = new List<(ModTiers.Affix, string)>();
        foreach (var a in byStat.Values)
            if (_e.Stats.TextForKey(a.StatKey) is { Length: > 0 } text && _e.Stats.ExplicitId(text) is not null)
                list.Add((a, text));
        if (list.Count == 0) why = $"RePoE lists no {generation} for {(baseType.Length > 0 ? baseType : CraftClassName(itemClass))} that the trade site can search.";
        return list.OrderBy(x => CraftShown(x.Item2), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The hybrid modifiers a class (or one base of it) rolls, as the picker offers them (the game's groups once read, else RePoE's): each one's
    /// side and its lines' keys (PickKey), in order.</summary>
    List<(string Generation, List<string> Keys)> BuilderHybrids(string itemClass, string baseType)
    {
        static IEnumerable<(string, List<string>)> Of(IEnumerable<ModFamily> families) =>
            families.Where(x => x.IsHybrid).Select(x => (x.Generation, x.Lines.Select(l => PickKey(l.TradeText)).ToList()));
        var names = baseType.Length > 0 ? [baseType] : (_builderBases ?? []).Where(b => b.ItemClass == itemClass).Select(b => b.Name).ToList();
        var known = new List<(string Generation, List<string> Keys)>();
        if (_e.ModTiers is { } table)
        {
            var perBase = names.Select(n => _e.Names?.Tags(n) is { } tags ? table.FamiliesFor(tags, n) : null).OfType<IReadOnlyList<ModFamily>>().ToList();
            if (perBase.Count > 0) known.AddRange(Of(ModTiers.Union(perBase)));
        }
        // The game's own groups too (an Essence's or a Desecrated hybrid the picker offers), so a hybrid picked from them is one modifier here as well.
        if (names.Count > 0 && GameFamilies(names, baseType.Length > 0 ? null : itemClass) is { } game) known.AddRange(Of(game));
        return known;
    }

    /// <summary>A flat list of crafting lines (a saved base's, an outcome's) as its modifiers: the lines of a hybrid the picker added together are one
    /// (consecutive, the same tier, each with its own least roll), with the side that hybrid rolls on ("" for a line on its own).</summary>
    static List<(List<AffixSpec> Lines, string HybridSide)> GroupModifiers(List<AffixSpec> affixes, List<(string Generation, List<string> Keys)> hybrids)
    {
        var found = new List<(List<AffixSpec>, string)>();
        for (var i = 0; i < affixes.Count;)
        {
            var a = affixes[i];
            var take = 1;
            var hybridSide = "";
            if (a.Generation is not ("pseudo" or AugmentGen or CorruptedGen))
                foreach (var (gen, keys) in hybrids)
                {
                    var start = i;
                    if (keys.Count > take && start + keys.Count <= affixes.Count && (a.Generation is not ("prefix" or "suffix") || a.Generation == gen)
                        && Enumerable.Range(0, keys.Count).All(k => PickKey(affixes[start + k].Text) == keys[k] && affixes[start + k].UpToTier == a.UpToTier
                                                                   && affixes[start + k].Generation == a.Generation
                                                                   && affixes[start + k].Min is not null && affixes[start + k].UpToTier is not null))
                        (take, hybridSide) = (keys.Count, gen);
                }
            found.Add((affixes.GetRange(i, take), hybridSide));
            i += take;
        }
        return found;
    }

    /// <summary>The base the builder names, or ("Any") every base of the class in RePoE's base list.</summary>
    IReadOnlyList<string> BuilderBaseNames(string itemClass, string baseType, BaseAttributes? attributes = null) =>
        baseType.Length > 0 ? [baseType]
        : (_builderBases ?? []).Where(b => b.ItemClass == itemClass && (attributes is null || BaseChoice.AttributesOf(b.Name) == attributes)).Select(b => b.Name).ToList();

    /// <summary>The bases an outcome's item can be: its own base, else every base of its class, of the crafting base's attributes when it has them.</summary>
    IReadOnlyList<string> OutcomeBaseNames(CraftingBase b, CraftOutcome o) =>
        BuilderBaseNames(o.ItemClass, o.BaseType, BaseChoice.ParseAttributes(BaseTracker.OutcomeAttributes(b, o)));

    /// <summary>The name a builder gives the base from its choices: "Magic Ring: # to maximum Life (T2 or better) and ...".</summary>
    static string AutoName(BuilderState s)
    {
        if (s.ItemClass.Length == 0) return "";
        var what = s.BaseType.Length > 0 ? s.BaseType : ClassWords(s);
        var rarity = s.Rarity == "any" ? "" : char.ToUpperInvariant(s.Rarity[0]) + s.Rarity[1..] + " ";
        var parts = FormLines(s).Select(a => CraftShown(a.Text) + (a.UpToTier is { } t && t < 99 ? $" (T{t} or better)" : "")).ToList();
        return $"{rarity}{what}{(parts.Count > 0 ? ": " + string.Join($" {s.Join} ", parts) : "")}";
    }

    static bool TryWhole(string text, int max, out int value)
    {
        var t = text.Trim();
        return int.TryParse(t.Length == 0 ? "0" : t, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0 && value <= max;
    }

    /// <summary>The page's builder as a crafting base, or null with the reason.</summary>
    CraftingBase? BuilderToBase(out string problem) => FormToBase(_bForm, out problem);

    /// <summary>A builder's choices as a crafting base (its attempt empty, its base price counted), or null with the reason. The page saves it; the
    /// "New monitor" window searches it.</summary>
    CraftingBase? FormToBase(BuilderForm f, out string problem)
    {
        problem = "";
        var s = f.S;
        if (s.ItemClass.Length == 0)
        {
            problem = "Choose the item first: a category, then its type.";
            return null;
        }
        if (!TryWhole(f.LevelBox.Text, 100, out var level))
        {
            problem = "Item level at least: a whole number from 0 to 100 (0 = any).";
            return null;
        }
        if (!TryWhole(f.SocketsBox.Text, 6, out var sockets))
        {
            problem = "Sockets at least: a whole number from 0 to 6 (0 = any).";
            return null;
        }
        // The trade site has no category for some classes (traps): "Any" of them cannot be searched (BaseTracker says the same when it builds the search).
        if (s.BaseType.Length == 0 && _e.CategoryOptions.Count > 0 && _e.CategoryFor(s.ItemClass) is null)
        {
            problem = $"The trade site has no category for {CraftClassName(s.ItemClass)}: choose one base of it in the Base box.";
            return null;
        }
        var name = f.NameBox.Text.Trim();
        if (name.Length == 0) name = AutoName(s);
        return new CraftingBase
        {
            Name = name, BaseType = s.BaseType, ItemClass = s.ItemClass, Rarity = s.Rarity, MinItemLevel = level, MinSockets = sockets,
            Attributes = s.BaseType.Length == 0 && s.Attributes is { } of ? BaseChoice.AttributeWords(of) : null, // a base picked by name says its own
            Affixes = FormLines(s), Join = s.Join,
        };
    }

    /// <summary>
    /// "Add as new": the base added to crafting-bases.json, selected in the list (the builder now on it), and priced at once by itself.
    /// CLAUDE-CHOICE(base-names-unique): two bases cannot share a name - a selected base is found again by its name after the file is read again.
    /// </summary>
    async Task BuilderAddAsync(string? name = null)
    {
        var hint = _bForm.Hint;
        if (BuilderToBase(out var problem) is not { } nb)
        {
            hint.Text = problem;
            return;
        }
        // The Update guard's "Add as new" passes the free name it offered (F1, free-name-for-add).
        if (name is not null && name != nb.Name)
        {
            nb.Name = name;
            _bForm.Filling = true;
            _bForm.NameBox.Text = name;
            _bForm.Filling = false;
            _bForm.S.NameTyped = true;
        }
        var select = -1;
        if (!SaveBases(list =>
            {
                if (list.Any(b => b.Name.Equals(nb.Name, StringComparison.OrdinalIgnoreCase))) return $"A base named \"{nb.Name}\" is already in the list: give this one another name.";
                list.Add(nb);
                select = list.Count - 1;
                return null;
            }, hint)) return;
        Log.Info($"Crafting bases: added \"{nb.Name}\" ({Describe(nb)})");
        _bForm.S.EditingIndex = select;
        _bForm.S.EditingName = nb.Name;
        DrawBuilder();
        RedrawBaseRows(select);
        hint.Text = $"Added \"{nb.Name}\" to {BasesFile}; pricing it now.";
        await PriceBaseAsync(nb);
    }

    /// <summary>
    /// "Save": the selected base replaced by the builder's (its attempt and its base-price tick kept); priced again at once when its search changed.
    /// CLAUDE-CHOICE(reprice-when-search-changed): a change of name only (or of nothing the search uses) keeps its price - no search spent.
    /// </summary>
    async Task BuilderSaveAsync()
    {
        var hint = _bForm.Hint;
        if (_bForm.S.EditingIndex is not { } index)
        {
            hint.Text = "Select a base in the list first; \"Add as new\" adds this one as a new base.";
            return;
        }
        if (BuilderToBase(out var problem) is not { } nb)
        {
            hint.Text = problem;
            return;
        }
        var oldName = _bForm.S.EditingName;
        // The guard (TM8): an Update that makes a base with outcomes into another item asks first, so its outcomes never quietly follow another item.
        var before = _e.Bases.Bases.ToList();
        var was = FindBase(before, index, oldName) is var wasAt and >= 0 ? before[wasAt] : null;
        if (was is not null && was.Outcomes.Count > 0 && OtherItem(was, nb))
        {
            // F1: the name "Add as new" will use is worked out before it is offered - the builder's own, or a free one when another base has it.
            var addName = FreeBaseName(nb.Name, before);
            switch (AskUpdateToOtherItem(was, nb, addName))
            {
                case UpdateChoice.AddAsNew:
                    await BuilderAddAsync(addName);
                    return;
                case UpdateChoice.Cancel:
                    hint.Text = $"Nothing changed: \"{oldName}\" is as it was.";
                    return;
            }
        }
        var select = -1;
        if (!SaveBases(list =>
            {
                var at = FindBase(list, index, oldName);
                if (at < 0) return $"\"{oldName}\" is no longer in {BasesFile} (the file changed): select it in the list again, or add this as a new base.";
                if (list.Where((b, i) => i != at).Any(b => b.Name.Equals(nb.Name, StringComparison.OrdinalIgnoreCase)))
                    return $"Another base is named \"{nb.Name}\": give this one another name.";
                nb.CountBasePrice = list[at].CountBasePrice;
                nb.Attempt = list[at].Attempt;
                nb.Outcomes = list[at].Outcomes;
                list[at] = nb;
                select = at;
                return null;
            }, hint)) return;
        Log.Info($"Crafting bases: \"{oldName}\" changed to \"{nb.Name}\" ({Describe(nb)})");
        _bForm.S.EditingIndex = select;
        _bForm.S.EditingName = nb.Name;
        DrawBuilder();
        RedrawBaseRows(select);
        if (_baseResults.ContainsKey(SearchKey(nb)))
        {
            hint.Text = $"Updated \"{nb.Name}\". Its search did not change, so its price stays.";
            return;
        }
        hint.Text = $"Updated \"{nb.Name}\"; its search changed, pricing it now.";
        await PriceBaseAsync(nb);
    }

    enum UpdateChoice { Update, AddAsNew, Cancel }

    /// <summary>
    /// The name a new base can take: `name` when no base in `list` has it, else "name 2", "name 3" ... - the first no base has.
    /// CLAUDE-CHOICE(free-name-for-add): the Update guard's "Add as new" never fails on a taken name (a name he typed kept across the class change, or
    /// the base being edited's own) - it offers and uses the first free "name N", and its button and words say so | IMPLIES: two bases can look alike in
    /// the list but for the " 2"; he can rename it in the builder and Update.
    /// </summary>
    static string FreeBaseName(string name, IReadOnlyList<CraftingBase> list)
    {
        bool Taken(string n) => list.Any(b => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        for (var k = 2; ; k++)
            if (!Taken($"{name} {k}")) return $"{name} {k}";
    }

    /// <summary>The item a base is: its base type, else "any (class)".</summary>
    static string ItemWords(CraftingBase b) => b.BaseType.Length > 0 ? b.BaseType : $"any {ClassWords(b)}";

    /// <summary>True when the builder's base is another item than the one in the list: another item class, or another base type.</summary>
    bool OtherItem(CraftingBase was, CraftingBase now)
    {
        var wasClass = was.ItemClass.Length > 0 ? was.ItemClass : _e.Names?.ItemClass(was.BaseType) ?? "";
        return !string.Equals(wasClass, now.ItemClass, StringComparison.OrdinalIgnoreCase)
               || !string.Equals(was.BaseType, now.BaseType, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The guard's pop-up: a base with outcomes is about to be updated to another item. Dillon 12-06 16:48: "I made a new crafting base, but the outcomes
    /// were already still set to a different thing I had open. It looks like they've like attached themselves to my newest crafting one base and not like
    /// to the one that I set them on." (VERIFIED: the Amethyst Ring base was saved over as the Aegis Quarterstaff, its outcomes kept.)
    /// CLAUDE-CHOICE(guard-update-other-item) - the lead's: an Update that changes the item (its class or its base type) of a base that has outcomes asks
    /// first - "Add as new" (the base and its outcomes left as they are; the first button, the safe one), "Update and keep its outcomes", or Cancel |
    /// IMPLIES: an Update that keeps the item, or of a base with no outcomes, asks nothing; kept outcomes still search for the item they were made for
    /// (each outcome names its own base), which the pop-up says.
    /// </summary>
    UpdateChoice AskUpdateToOtherItem(CraftingBase was, CraftingBase now, string? addName = null)
    {
        addName ??= now.Name;
        var renamed = addName != now.Name;
        var n = was.Outcomes.Count;
        var outcomes = $"{n} outcome{(n == 1 ? "" : "s")}";
        // The window's own title row (the app's chrome) takes room too: 760 x 420 shows the words and the three choices whole.
        var win = Dialog("Update a base to another item", 760, 420);
        // A long name is shown by its end, so the " 2" that makes it free is in sight ("...(T1 or better) 2"); the whole name is in the tooltip.
        string NameEnd(string name) => name.Length <= 44 ? name : "…" + name[^42..];
        var choice = UpdateChoice.Cancel;
        var root = new DockPanel { Margin = new Thickness(24) };
        win.Content = root;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        Button Choice(object content, string tip, UpdateChoice c, bool primary = false)
        {
            var button = new Button { Content = content, ToolTip = tip, MinHeight = 40, Padding = new Thickness(18, 4, 18, 4), Margin = new Thickness(10, 0, 0, 0) };
            if (primary) button.Style = (Style)FindResource("PrimaryButton");
            button.Click += (_, _) =>
            {
                choice = c;
                win.Close();
            };
            buttons.Children.Add(button);
            return button;
        }
        Choice("Cancel", "Nothing changes.", UpdateChoice.Cancel).IsCancel = true;
        Choice($"Update and keep its {outcomes}", $"\"{was.Name}\" becomes {ItemWords(now)}; its {outcomes} stay on it, still searching for what they were made for.",
            UpdateChoice.Update);
        // F1: when the builder's name is taken, the choice says the name it will use.
        object addContent = $"Add {ItemWords(now)} as new";
        if (renamed)
        {
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = $"Add {ItemWords(now)} as new", HorizontalAlignment = HorizontalAlignment.Center });
            words.Children.Add(new TextBlock
            {
                Text = $"named \"{NameEnd(addName)}\"", FontSize = 11, FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            addContent = words;
        }
        Choice(addContent, $"\"{was.Name}\" and its {outcomes} stay as they are; {ItemWords(now)} is added as a base of its own, named \"{addName}\"" +
                           (renamed ? $" (\"{now.Name}\" is taken)." : "."),
            UpdateChoice.AddAsNew, primary: true).IsDefault = true;
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = $"{ItemWords(was)} becomes {ItemWords(now)}?", Style = (Style)FindResource("Headline"), TextWrapping = TextWrapping.Wrap });
        var made = string.Join(", ", was.Outcomes.GroupBy(o => o.Case).OrderBy(g => CaseOrder(g.Key))
            .Select(g => $"{g.Count()} {g.Key}"));
        body.Children.Add(Text($"\"{was.Name}\" has {outcomes} set for it ({made}), made for {ItemWords(was)}. Updating it to {ItemWords(now)} keeps them on it, " +
                               $"and they still search for {ItemWords(was)}.", 13, Muted(), margin: new Thickness(0, 10, 0, 0)));
        body.Children.Add(Text($"To build {ItemWords(now)} and leave this base as it is, add it as a new base" +
                               (renamed ? $" - named \"{NameEnd(addName)}\", as its name is taken." : "."), 13, Muted(), margin: new Thickness(0, 8, 0, 0)));
        root.Children.Add(new Border { Style = (Style)FindResource("Section"), Child = body });
        win.ShowDialog();
        Log.Info($"Crafting bases: updating \"{was.Name}\" ({ItemWords(was)}, {outcomes}) to {ItemWords(now)} - {choice}");
        return choice;
    }

    /// <summary>
    /// "Remove": the selected base taken out of crafting-bases.json (one base; nothing else in the file changes).
    /// CLAUDE-CHOICE(remove-asks): it asks first, as the file is his.
    /// </summary>
    void BuilderRemove()
    {
        if (_bForm.S.EditingIndex is not { } index) return;
        var name = _bForm.S.EditingName;
        if (!AskRemoveBase(name)) return;
        if (!SaveBases(list =>
            {
                var at = FindBase(list, index, name);
                if (at < 0) return $"\"{name}\" is no longer in {BasesFile} (the file changed).";
                list.RemoveAt(at);
                return null;
            }, _bForm.Hint)) return;
        Log.Info($"Crafting bases: removed \"{name}\"");
        BuilderNew();
        _bForm.Hint.Text = $"Removed \"{name}\" from {BasesFile}.";
    }

    /// <summary>
    /// "Remove"'s question in the app's own pop-up (Dialog(): its colours, not Windows' white title bar - check W F8), the same words as the MessageBox
    /// it replaces: "Take "(name)" out of crafting-bases.json?", with Cancel and Remove. True when he chose Remove.
    /// CLAUDE-CHOICE(remove-dialog-buttons): Cancel first and the default (Escape and Enter both keep the base); Remove in the remove red | IMPLIES: a
    /// base is taken out only by a click on Remove.
    /// </summary>
    bool AskRemoveBase(string name)
    {
        var win = Dialog("Remove a crafting base", 560, 250);
        var removed = false;
        var root = new DockPanel { Margin = new Thickness(24) };
        win.Content = root;
        var cancel = new Button { Content = "Cancel", MinHeight = 40, Padding = new Thickness(22, 0, 22, 0), IsCancel = true, IsDefault = true };
        cancel.Click += (_, _) => win.Close();
        var remove = new Button
        {
            Content = "Remove", MinHeight = 40, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(10, 0, 0, 0), Foreground = CraftRes("VerdictWorse"),
            ToolTip = $"Takes \"{name}\" (its try and its outcomes with it) out of {BasesFile}.",
        };
        remove.Click += (_, _) =>
        {
            removed = true;
            win.Close();
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { cancel, remove },
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new Border
        {
            Style = (Style)FindResource("Section"),
            Child = new TextBlock { Text = $"Take \"{name}\" out of {BasesFile}?", FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = CraftRes("OnSurface") },
        });
        win.ShowDialog();
        return removed;
    }

    /// <summary>"New": the builder cleared (its category kept), and nothing selected in the list.</summary>
    void BuilderNew()
    {
        _bForm.S = new BuilderState { Category = _bForm.S.Category };
        _bForm.Filling = true;
        _bForm.LevelBox.Text = "0";
        _bForm.SocketsBox.Text = "0";
        _bForm.NameBox.Text = "";
        _bForm.Filling = false;
        _bForm.Hint.Text = "";
        DrawBuilder();
        RedrawBaseRows(-1);
    }

    /// <summary>
    /// A base selected in the list, loaded into the builder: its item, base, rarity, minimums and name, and its affixes in the prefix and suffix lines, as
    /// many as it has up to BuilderMaxPerSide a side - by the side the builder wrote ("generation"), else by which side the class rolls the stat on; any
    /// other affix is kept, shown under them ("Also searched").
    /// CLAUDE-CHOICE(loaded-name-kept): a loaded base keeps its own name; the choices fill the name again only if it was the name they would give.
    /// CLAUDE-CHOICE(loaded-hybrid-grouped): lines one after another that are one hybrid's lines in its order, at one tier and side, each with its own
    /// least (Min - the picker writes it on a hybrid's lines, never on a one-line modifier's), load as one line with its other lines "with it", so a
    /// hybrid takes one slot again. A pseudo modifier (Generation "pseudo") loads into the pseudo modifiers. The file's order is kept (Loaded).
    /// </summary>
    void LoadIntoBuilder(BaseRow row)
    {
        var b = row.Base;
        var cls = b.ItemClass.Length > 0 ? b.ItemClass : _e.Names?.ItemClass(b.BaseType) ?? "";
        var s = new BuilderState
        {
            ItemClass = cls,
            BaseType = b.BaseType,
            Attributes = b.BaseType.Length == 0 ? BaseChoice.ParseAttributes(b.Attributes) : null,
            Category = BuilderCategories.FirstOrDefault(c => c.Classes.Contains(cls, StringComparer.OrdinalIgnoreCase))?.Name ?? _bForm.S.Category,
            Rarity = BuilderRarities.Any(r => r.Value == b.Rarity.ToLowerInvariant()) ? b.Rarity.ToLowerInvariant() : "any",
            Join = BaseTracker.IsOr(b) ? "or" : "and",
            EditingIndex = row.Index,
            EditingName = b.Name,
            Loaded = [.. b.Affixes],
        };
        HashSet<string>? Keys(string generation) =>
            cls.Length == 0 ? null : ClassAffixes(cls, b.BaseType, generation, out _).Select(x => StatIndex.Normalize(x.Text)).ToHashSet();
        var prefixes = Keys("prefix");
        var suffixes = Keys("suffix");
        var hybrids = cls.Length == 0 ? new List<(string Generation, List<string> Keys)>() : BuilderHybrids(cls, b.BaseType);
        foreach (var (group, hybridSide) in GroupModifiers(b.Affixes, hybrids))
        {
            var a = group[0];
            if (a.Generation is "pseudo" or AugmentGen or CorruptedGen)
            {
                LinesOf(s, a.Generation).Add(a);
                continue;
            }
            var side = a.Generation is "prefix" or "suffix" ? a.Generation
                : hybridSide.Length > 0 ? hybridSide
                : prefixes?.Contains(StatIndex.Normalize(a.Text)) == true ? "prefix"
                : suffixes?.Contains(StatIndex.Normalize(a.Text)) == true ? "suffix"
                : "";
            var lines = side == "prefix" ? s.Prefixes : side == "suffix" ? s.Suffixes : null;
            if (lines is { Count: < BuilderMaxPerSide })
            {
                lines.Add(a);
                if (group.Count > 1) s.HybridRest[a] = group.Skip(1).ToList();
            }
            else s.Others.AddRange(group);
        }
        _bForm.S = s;
        _bForm.Filling = true;
        _bForm.LevelBox.Text = b.MinItemLevel.ToString(CultureInfo.InvariantCulture);
        _bForm.SocketsBox.Text = b.MinSockets.ToString(CultureInfo.InvariantCulture);
        _bForm.Filling = false;
        s.NameTyped = b.Name != AutoName(s);
        if (s.NameTyped)
        {
            _bForm.Filling = true;
            _bForm.NameBox.Text = b.Name;
            _bForm.Filling = false;
        }
        _bForm.Hint.Text = "";
        DrawBuilder();
    }

    // ---------- an outcome changed (the Outcomes card itself is MainWindow.CraftOutcomes.cs) ----------

    /// <summary>
    /// The outcome editor, then the outcome saved with the base in crafting-bases.json, and priced at once by itself when its search is new (Dillon 12-06
    /// 04:33: "Basically, I can say what I want to make, and we can see how much that costs or how much that sells for"). Set / Add: index and start null
    /// (a new outcome, from the base). Copy: start is the copy, index null. Change: the outcome and its place.
    /// CLAUDE-CHOICE(change-lost-place): if the file changed so the outcome is no longer at its place, the changed one is added rather than lost.
    /// </summary>
    async Task EditOutcomeAsync(BaseRow row, string caseName, int? index, CraftOutcome? start)
    {
        if (OpenOutcomeEditor(row.Base, start, caseName, copy: index is null && start is not null) is not { } edited) return;
        caseName = edited.Case; // a copy goes to the case its pill chose (copy-case-selector); Edit and a new one keep theirs
        // "Save as another <case>" in the editor (TM9): added beside the one opened, which stays as it was.
        var asAnother = index is not null && _outcomeSavedAsAnother;
        if (asAnother) index = null;
        var saved = ChangeAttempt(row, x =>
        {
            if (index is { } i && i < x.Outcomes.Count && x.Outcomes[i].Case == caseName) x.Outcomes[i] = edited;
            else x.Outcomes.Add(edited);
            x.Outcomes = [.. x.Outcomes.OrderBy(y => CaseOrder(y.Case))]; // stable: a new one goes last in its case
        });
        if (saved is null) return;
        var search = BaseTracker.OutcomeSearch(saved, edited);
        var what = asAnother ? "added as another" : index is null ? (start is null ? "added" : "copied") : "changed";
        Log.Info($"Crafting bases: {saved.Name}, {caseName} case {what} ({Describe(search)})");
        if (_baseResults.ContainsKey(SearchKey(search)))
        {
            _attemptHint.Text = $"{CaseTitle(caseName)} {what}; its search is one already priced, so that price stands (Search prices it again).";
            return;
        }
        _attemptHint.Text = $"{CaseTitle(caseName)} {what}; pricing it now.";
        await PriceBaseAsync(search, "outcome", what);
    }

    /// <summary>The outcome editor last closed by "Save as another (case)" (set as it closes; OpenOutcomeEditor clears it as it opens).</summary>
    bool _outcomeSavedAsAnother;

    static AffixSpec CloneAffix(AffixSpec a) => new()
    {
        Text = a.Text, UpToTier = a.UpToTier, Min = a.Min, PureOnly = a.PureOnly, Pseudo = a.Pseudo, Times = a.Times, Generation = a.Generation, StatId = a.StatId,
        Uses = a.Uses is { Count: > 0 } uses ? [.. uses] : null,
    };

    static CraftOutcome CloneOutcome(CraftOutcome o) => new()
    {
        Case = o.Case, BaseType = o.BaseType, ItemClass = o.ItemClass, Rarity = o.Rarity, MinItemLevel = o.MinItemLevel, Affixes = o.Affixes.Select(CloneAffix).ToList(),
        Extra = o.Extra is { Count: > 0 } ? CloneItems(o.Extra) : null, Order = o.Order is { Count: > 0 } ? [.. o.Order] : null,
    };

    /// <summary>The same stat (by its trade text, as the stat list compares texts).</summary>
    static bool SameStat(AffixSpec a, AffixSpec b) => StatIndex.Normalize(a.Text) == StatIndex.Normalize(b.Text);

    /// <summary>
    /// The outcome editor: rarity buttons, the base box, the minimum item level, the lines (each with ✕; "+ add a prefix" / "+ add a suffix" open the
    /// builder's affix window), Save and Cancel. Every line must be on the item ("and"). Null when cancelled.
    /// CLAUDE-CHOICE(outcome-starts-from-base): a new outcome starts as the crafting base is - its class, its base ("any" when it has none), its minimum
    /// item level and a copy of its affix lines - and rare; he changes what crafting would change.
    /// </summary>
    CraftOutcome? OpenOutcomeEditor(CraftingBase b, CraftOutcome? current, string caseName, bool copy = false)
    {
        var cls = current is { ItemClass.Length: > 0 } ? current.ItemClass : b.ItemClass.Length > 0 ? b.ItemClass : _e.Names?.ItemClass(b.BaseType) ?? "";
        var work = new CraftOutcome
        {
            Case = caseName,
            ItemClass = cls,
            BaseType = current?.BaseType ?? b.BaseType,
            Rarity = current?.Rarity ?? "rare",
            MinItemLevel = current?.MinItemLevel ?? b.MinItemLevel,
            Affixes = (current?.Affixes ?? b.Affixes).Select(CloneAffix).ToList(),
            Extra = CloneItems(current?.Extra),
            Order = current?.Order is { Count: > 0 } order ? [.. order] : null,
        };
        // The attribute picked on the crafting base is the outcome's too, while it names no base of its own (BaseTracker.OutcomeAttributes).
        var attributes = b.BaseType.Length == 0 && cls.Equals(b.ItemClass, StringComparison.OrdinalIgnoreCase) ? BaseChoice.ParseAttributes(b.Attributes) : null;
        var anyWords = ClassWords(cls, attributes is null ? null : b.Attributes);

        // The approved editor (design/mockups/11_crafting_outcome.png): its title and what it does with a close button; the item on the left (its art,
        // its base, rarity and item level, the note on the gold lines); the prefixes and the suffixes in two columns of bubbled lines; Cancel and Save.
        // CLAUDE-CHOICE(outcome-editor-size): the mock-up's 1480 wide, 1000 high (720 before round 51, 900 before the odds' steps), smaller when
        // the screen's work area is | IMPLIES: on a small screen the columns narrow and the lines wrap.
        var area = SystemParameters.WorkArea;
        var win = Dialog($"{CaseTitle(caseName)}{(copy ? " (a copy)" : "")} - what you would make from \"{b.Name}\"",
            Math.Min(1480, area.Width - 40), Math.Min(1000, area.Height - 40));
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        win.Content = root;

        // The title ("Best-case outcome"), what it does, the close button (11).
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var close = new Button { Content = "", Style = (Style)FindResource("IconButton"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Close: nothing is saved" };
        close.Click += (_, _) => win.Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        // Dillon 12-06 05:09: "we already know 1 to 2 of the mods of what it's going to be, just because you've already selected it in sort of the crafting
        // bases that you're trying to make. So just a note, can we make it so that it has those automatically filled out so you don't have to fill them out?"
        var headline = new TextBlock
        {
            Text = $"{char.ToUpperInvariant(caseName[0])}{caseName[1..]}-case outcome{(copy ? " (a copy)" : "")}", Style = (Style)FindResource("Headline"),
            TextWrapping = TextWrapping.Wrap, ToolTip = $"What you would make from \"{b.Name}\"",
        };
        var says = Text($"The item you would make in the {caseName} case. It is priced by a trade search of its own, with every line below on the item.", 13, Muted(),
            margin: new Thickness(0, 2, 0, 0));
        var headText = new StackPanel { Children = { headline, says } };
        head.Children.Add(headText);
        // Dillon 12-11 01:21 UTC: "then when selecting copy it needs to ask which of the different cases you want to place this in. maybe its a selector
        // across the top."
        // CLAUDE-CHOICE(copy-case-selector): a Copy opens with the three cases as one pill under the title (the rarity pill's look), on the case it was
        // copied from; the copy is saved into the case chosen there. Edit and a new outcome keep their case (no pill) | IMPLIES: Cancel still leaves no
        // copy (copy-on-ok), and a copy put in another case goes last in that case.
        if (copy)
        {
            var cases = new UniformGrid { Columns = CraftOutcome.Cases.Count };
            void DrawCases()
            {
                cases.Children.Clear();
                foreach (var c in CraftOutcome.Cases)
                {
                    var part = ChoiceButton(CaseTitle(c), c == work.Case, () =>
                    {
                        work.Case = c;
                        headline.Text = $"{char.ToUpperInvariant(c[0])}{c[1..]}-case outcome (a copy)";
                        says.Text = $"The item you would make in the {c} case. It is priced by a trade search of its own, with every line below on the item.";
                        win.Title = $"{CaseTitle(c)} (a copy) - what you would make from \"{b.Name}\"";
                        DrawCases();
                    }, $"Put the copy in the {c} case.", look: ChoiceLook.Segment);
                    part.FontSize = 13;
                    part.Padding = new Thickness(4, 7, 4, 7);
                    cases.Children.Add(part);
                }
            }
            DrawCases();
            var pick = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            pick.Children.Add(Text("Place the copy in", 13, Muted(), FontWeights.Medium, new Thickness(0, 0, 12, 0)));
            ((FrameworkElement)pick.Children[0]).VerticalAlignment = VerticalAlignment.Center;
            pick.Children.Add(new Border
            {
                Background = CraftRes("Glass"), BorderBrush = CraftRes("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
                Padding = new Thickness(3), Child = cases, Width = 420, HorizontalAlignment = HorizontalAlignment.Left,
            });
            headText.Children.Add(pick);
        }
        root.Children.Add(head);

        // The three columns: the item (360 wide), the prefixes, the suffixes.
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(columns, 1);
        root.Children.Add(columns);
        Border Column(int at, UIElement child)
        {
            var section = new Border { Style = (Style)FindResource("Section"), Margin = new Thickness(at == 0 ? 0 : 16, 0, 0, 0), Child = child };
            Grid.SetColumn(section, at);
            columns.Children.Add(section);
            return section;
        }

        // The footer: what a tier means, the reason when Save cannot save, Cancel and the one white button.
        var hint = new TextBlock { Foreground = VerdictRed, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Save", Style = (Style)FindResource("PrimaryButton"), MinHeight = 44, Width = 144, Margin = new Thickness(0) };
        var cancel = new Button { Content = "Cancel", MinHeight = 44, Width = 144, Margin = new Thickness(0, 0, 12, 0), IsCancel = true };
        cancel.Click += (_, _) => win.Close();
        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(ok, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        foot.Children.Add(ok);
        // TM9: editing an outcome that is set, "Save as another best case" keeps it and adds the changed one beside it (Dillon 12-06 16:48: "I'd also like
        // to add multiple best cases if possible"; 05:09: "fill out one of them and copy it and then change out some things for it").
        // CLAUDE-CHOICE(save-as-another): shown only when the editor opened on a set outcome (Edit), not on a new one or a copy; it saves as Save does
        // (the same checks, Save's own click), then EditOutcomeAsync adds it rather than writing over the one opened | IMPLIES: the outcome opened stays as
        // it was.
        var asAnother = false;
        _outcomeSavedAsAnother = false;
        if (current is not null && !copy)
        {
            var another = new Button
            {
                Content = $"Save as another {caseName} case", MinHeight = 44, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(0, 0, 12, 0),
                ToolTip = $"Keeps the {caseName} case outcome you opened as it was and adds this one beside it.",
            };
            another.Click += (_, _) =>
            {
                asAnother = true;
                ok.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); // Save's checks; it closes the window when they pass
                if (win.IsVisible) asAnother = false;
            };
            win.Closed += (_, _) => _outcomeSavedAsAnother = asAnother;
            DockPanel.SetDock(another, Dock.Right);
            foot.Children.Add(another);
        }
        foot.Children.Add(cancel);
        foot.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { hint, Text("A line's tier is the least it must be: T1 is the best.", 11, Muted()) },
        });
        Grid.SetRow(foot, 2);
        root.Children.Add(foot);

        // LEFT: the item - its art, its base, the base's class and required level; the rarity; the item level; the note on the gold lines (11).
        var item = new DockPanel();
        Column(0, item);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        // The chosen base's art from the game's files (an "any" base: its class's first base, CLAUDE-CHOICE(any-class-art)); empty until it comes.
        var art = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(6) };
        string? artShown = null;
        void ShowArt()
        {
            var path = cls.Length == 0 ? null : BaseArtPath(work.BaseType, cls);
            if (path == artShown) return; // the same picture, shown or on its way
            artShown = path;
            art.Source = null;
            ShowGameArt(path, p => art.Source = p, () => artShown == path); // only if the base was not changed again meanwhile
        }
        top.Children.Add(new Border
        {
            Width = 88, Height = 150, CornerRadius = (CornerRadius)FindResource("RadiusMd"), Background = CraftRes("Field"), BorderBrush = CraftRes("Outline"),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 16, 0), Child = art,
        });
        var baseSide = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        top.Children.Add(baseSide);
        DockPanel.SetDock(top, Dock.Top);
        item.Children.Add(top);
        baseSide.Children.Add(CraftLabel("BASE", 0));
        var baseBox = new ComboBox { IsEnabled = cls.Length > 0, MinHeight = 40, FontSize = 14 };
        var baseWords = Text("", 13, Muted(), margin: new Thickness(2, 6, 0, 0));
        void ShowBaseWords()
        {
            var chosen = (_builderBases ?? []).FirstOrDefault(x => x.Name == work.BaseType);
            baseWords.Text = cls.Length == 0 ? "" : chosen is null ? $"any {anyWords}" : $"{CraftClassName(cls)} · {RequiredWords(chosen.RequiredLevel)}";
            ShowArt();
        }
        // The augment and corruption buttons follow the base chosen (set below, once they exist).
        Action? refreshSlotless = null;
        if (cls.Length == 0) baseBox.Items.Add(new ComboBoxItem { Content = "The crafting base names no item class", Tag = "" });
        else
        {
            baseBox.Items.Add(new ComboBoxItem { Content = $"Any {anyWords}", Tag = "" });
            // F2 (TM4, his "It kind of goes for everything"): the same order as the builder's box - favourites first, jewellery A-Z, the rest by
            // required level, highest first (BaseChoice.Order); a favourite marked ★, an armour base its attributes (TM5).
            // CLAUDE-CHOICE(outcome-base-box-plain-star): the outcome editor's box shows a favourite as "★" before its name, with no star to click - the
            // favourites are set in the builder's box and New item | IMPLIES: a base is starred or unstarred only where the bases are picked to build.
            var names = BaseChoice.Order((_builderBases ?? []).Where(x => x.ItemClass == cls && (attributes is null || BaseChoice.AttributesOf(x.Name) == attributes))).ToList();
            var named = AttributesSplit(cls);
            foreach (var x in names)
            {
                var attrs = named ? BaseChoice.AttributeWords(BaseChoice.AttributesOf(x.Name)) : "";
                baseBox.Items.Add(new ComboBoxItem
                {
                    Content = $"{(BaseChoice.IsFavourite(x.Name) ? "★ " : "")}{x.Name}{(attrs.Length > 0 ? " - " + attrs : "")}   ({RequiredWords(x.RequiredLevel)})",
                    Tag = x.Name,
                });
            }
            if (work.BaseType.Length > 0 && names.All(x => x.Name != work.BaseType)) baseBox.Items.Add(new ComboBoxItem { Content = work.BaseType, Tag = work.BaseType });
        }
        baseBox.SelectedItem = baseBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == work.BaseType) ?? baseBox.Items[0];
        // The sides of the lines that do not say theirs (an older file's), by the base chosen (set below).
        Action? redrawLines = null;
        baseBox.SelectionChanged += (_, _) =>
        {
            if (baseBox.SelectedItem is ComboBoxItem { Tag: string baseType }) work.BaseType = baseType;
            ShowBaseWords();
            refreshSlotless?.Invoke();
            redrawLines?.Invoke();
        };
        baseSide.Children.Add(baseBox);
        baseSide.Children.Add(baseWords);
        ShowBaseWords();

        var settings = new StackPanel();
        DockPanel.SetDock(settings, Dock.Top);
        item.Children.Add(settings);
        settings.Children.Add(Text("Rarity", 11, Muted(), FontWeights.Medium, new Thickness(2, 0, 0, 6)));
        // The rarity: four equal parts of one pill, the chosen one white (11).
        var rarities = new UniformGrid { Columns = 4 };
        settings.Children.Add(new Border
        {
            Background = CraftRes("Glass"), BorderBrush = CraftRes("Outline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(3), Child = rarities,
        });
        settings.Children.Add(Text("Item level at least", 11, Muted(), FontWeights.Medium, new Thickness(2, 16, 0, 6)));
        // The lead's 12-06 note: a box under about 80 px wide takes the shared NumberBox, at least 60 wide.
        var level = new TextBox
        {
            Text = work.MinItemLevel.ToString(CultureInfo.InvariantCulture), Width = 80, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Left,
            Style = (Style)FindResource("NumberBox"),
        };
        var levelNote = Text("0 = any item level", 11, CraftRes("OnSurfaceFaint"), margin: new Thickness(12, 0, 0, 0));
        levelNote.VerticalAlignment = VerticalAlignment.Center;
        settings.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { level, levelNote } });

        // The note at the bottom of the item's column (11): every line is on the item; gold is the base's own.
        var gold = CraftRes("BaseGold");
        var noteBox = new DockPanel
        {
            Margin = new Thickness(2, 10, 0, 0), ToolTip = "Every line here is on the item. Add only what crafting would add.",
            Children =
            {
                new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = gold, Margin = new Thickness(0, 3, 8, 0), VerticalAlignment = VerticalAlignment.Top },
                Text(b.Affixes.Count > 0 ? "Gold: the crafting base's own lines, filled in already" : "The crafting base has no lines of its own to fill in", 12, Muted()),
            },
        };
        DockPanel.SetDock(noteBox, Dock.Bottom);
        item.Children.Add(noteBox);
        // Round 51: what the tries use and the case's odds, between the settings and the note (MainWindow.CraftEditorOdds.cs). Its line rows are the second
        // row of each line's bubble (Redraw, below).
        var currency = new OutcomeCurrency(this, b, work, win);
        item.Children.Add(currency.Panel);
        level.TextChanged += (_, _) =>
        {
            if (!TryWhole(level.Text, 100, out var typed) || typed == work.MinItemLevel) return;
            work.MinItemLevel = typed;
            currency.Show();
        };

        // MIDDLE and RIGHT: the prefixes and the suffixes, each line in a bubble; the lines in no slot (augments, corruption, pseudo modifiers, and lines
        // whose side is not known) under the suffixes.
        // CLAUDE-CHOICE(outcome-other-lines): the mock-up has two columns; the lines in no slot get their own group under the suffixes, with the
        // "+ Add an augment" / "+ Add a corruption" places the editor had | IMPLIES: an outcome with many suffixes and augments scrolls that column.
        (StackPanel Lines, TextBlock Count, StackPanel Body) SideColumn(int at, string title)
        {
            var count = new TextBlock { Style = (Style)FindResource("SmallText"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(count, Dock.Right);
            var titleRow = new DockPanel { Margin = new Thickness(2, 0, 2, 10), Children = { count, new TextBlock { Text = title, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0) } } };
            DockPanel.SetDock(titleRow, Dock.Top);
            var body = new StackPanel();
            var linesPanel = new StackPanel();
            body.Children.Add(linesPanel);
            Column(at, new DockPanel
            {
                Children = { titleRow, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body } },
            });
            return (linesPanel, count, body);
        }
        var (prefixLines, prefixCount, prefixBody) = SideColumn(1, "PREFIXES");
        var (suffixLines, suffixCount, suffixBody) = SideColumn(2, "SUFFIXES");
        Button AddPlace(string text)
        {
            var add = new Button
            {
                Content = text, Style = (Style)FindResource("DashedButton"), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40,
                Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 6, 0, 0), FontSize = 13,
            };
            ToolTipService.SetShowOnDisabled(add, true);
            return add;
        }
        var addPrefix = AddPlace("+ Add a prefix");
        var addSuffix = AddPlace("+ Add a suffix");
        addPrefix.IsEnabled = addSuffix.IsEnabled = cls.Length > 0;
        prefixBody.Children.Add(addPrefix);
        suffixBody.Children.Add(addSuffix);
        // Dillon 12-06 07:18: "add augments and add corruptions to it so we can look at those" - from the game's files, so they wait for them.
        var otherHead = CraftLabel("AUGMENTS, CORRUPTION AND LINES IN NO SLOT", 18);
        var otherLines = new StackPanel();
        var addAugment = AddPlace("+ Add an augment");
        var addCorruption = AddPlace("+ Add a corruption");
        var slotless = new UniformGrid { Columns = 2, Margin = new Thickness(-3, 0, -3, 0) };
        addAugment.Margin = addCorruption.Margin = new Thickness(3, 6, 3, 0);
        slotless.Children.Add(addAugment);
        slotless.Children.Add(addCorruption);
        suffixBody.Children.Add(otherHead);
        suffixBody.Children.Add(otherLines);
        suffixBody.Children.Add(slotless);
        void SetSlotlessButtons()
        {
            string? Why(string generation) => cls.Length == 0 ? "The crafting base names no item class."
                : SlotlessWhy(generation, BuilderBaseNames(work.ItemClass, work.BaseType), work.BaseType.Length > 0 ? null : work.ItemClass,
                    work.BaseType.Length > 0 ? work.BaseType : CraftClassName(work.ItemClass));
            var augmentWhy = Why(AugmentGen);
            var corruptionWhy = Why(CorruptedGen);
            addAugment.IsEnabled = augmentWhy is null;
            addCorruption.IsEnabled = corruptionWhy is null;
            addAugment.ToolTip = augmentWhy ?? "Choose an augment the item can take (from the game's files) and its tier; it is searched as the augment line.";
            addCorruption.ToolTip = corruptionWhy ?? "Choose a corruption the item can have (from the game's files) and its tier; the search then asks for corrupted items.";
        }
        SetSlotlessButtons();
        refreshSlotless = SetSlotlessButtons;
        Action arrived = SetSlotlessButtons;
        GameModsArrived += arrived;
        win.Closed += (_, _) => GameModsArrived -= arrived;

        // The base's own lines' gold (BaseGold): its text, its bubble at 10% under a 40% ring, its "from the base" chip at 15% (11).
        var goldFill = CraftTint("BaseGold", 0x1A);
        var goldRing = CraftTint("BaseGold", 0x66);
        var goldChip = CraftTint("BaseGold", 0x26);
        // The line whose slider is open under it (the round 13 check's F9: the outcome editor's own lines open their slider on a click, as the base
        // builder's do - TM6 / TM9, SpecAdjuster), or null. A check run may open the n-th line's (POE2PT_CRAFT_OUTCOME_ADJUST, craft-check-hooks).
        AffixSpec? adjusting = TestMode && int.TryParse(Environment.GetEnvironmentVariable("POE2PT_CRAFT_OUTCOME_ADJUST"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var adjustAt)
            && adjustAt >= 1 && adjustAt <= work.Affixes.Count ? work.Affixes[adjustAt - 1] : null;
        void Redraw()
        {
            rarities.Children.Clear();
            foreach (var (value, shown) in BuilderRarities)
            {
                var part = ChoiceButton(shown, value == work.Rarity, () =>
                {
                    work.Rarity = value;
                    Redraw();
                }, look: ChoiceLook.Segment);
                part.FontSize = 13;
                part.Padding = new Thickness(4, 7, 4, 7);
                rarities.Children.Add(part);
            }
            prefixLines.Children.Clear();
            suffixLines.Children.Clear();
            otherLines.Children.Clear();
            currency.ClearRows();
            // CLAUDE-CHOICE(base-lines-marked): a line is the base's when it is the first of its stat and tier on the outcome for each of the base's lines -
            // so a hybrid's line of the same stat, added after, is not marked.
            var baseLeft = b.Affixes.ToList();
            var fromBaseLines = new HashSet<AffixSpec>(ReferenceEqualityComparer.Instance);
            foreach (var a in work.Affixes)
                if (baseLeft.FirstOrDefault(x => SameStat(x, a) && x.UpToTier == a.UpToTier) is { } match)
                {
                    baseLeft.Remove(match);
                    fromBaseLines.Add(a);
                }
            // A line's side: the one it says; a line that says none (written before the builder wrote sides) by the side the item rolls its stat on, as
            // LoadIntoBuilder places it.
            HashSet<string>? Keys(string generation) =>
                work.ItemClass.Length == 0 ? null : ClassAffixes(work.ItemClass, work.BaseType, generation, out _).Select(x => StatIndex.Normalize(x.Text)).ToHashSet();
            HashSet<string>? prefixKeys = null, suffixKeys = null;
            string SideOf(AffixSpec a)
            {
                if (a.Generation is "prefix" or "suffix" or "pseudo" or AugmentGen or CorruptedGen) return a.Generation;
                prefixKeys ??= Keys("prefix") ?? [];
                if (prefixKeys.Contains(StatIndex.Normalize(a.Text))) return "prefix";
                suffixKeys ??= Keys("suffix") ?? [];
                return suffixKeys.Contains(StatIndex.Normalize(a.Text)) ? "suffix" : "";
            }
            var counts = new Dictionary<string, int>();
            foreach (var a in work.Affixes.ToList())
            {
                var side = SideOf(a);
                counts[side] = counts.GetValueOrDefault(side) + 1;
                // Each line in its faint bubble (his 12-06: "a faint bubbling around them"); the base's in gold with "from the base" (11).
                var fromBase = fromBaseLines.Contains(a);
                var row = new DockPanel();
                var drop = CraftRemoveButton("Take this line out.", () =>
                {
                    work.Affixes.Remove(a);
                    if (ReferenceEquals(adjusting, a)) adjusting = null;
                    Redraw();
                }, 28);
                DockPanel.SetDock(drop, Dock.Right);
                row.Children.Add(drop);
                var tier = CraftChip(TierWords(a), CraftRes("OnSurface"), CraftRes("Glass"), Brushes.Transparent);
                DockPanel.SetDock(tier, Dock.Right);
                row.Children.Add(tier);
                if (fromBase)
                {
                    var mark = CraftChip("from the base", gold, goldChip, Brushes.Transparent);
                    DockPanel.SetDock(mark, Dock.Right);
                    row.Children.Add(mark);
                }
                var kind = side switch { "pseudo" => "Pseudo: ", AugmentGen => "Augment: ", CorruptedGen => "Corruption: ", _ => "" };
                var words = Text(kind + CraftShown(a.Text), 13, fromBase ? gold : CraftRes("OnSurface"), FontWeights.Medium);
                words.VerticalAlignment = VerticalAlignment.Center;
                // The line's words a button: a click opens its slider under it (its tier floor, or a pseudo modifier's least), a second click closes it
                // (line-click-adjusts, as the base builder's lines).
                var lineGen = side.Length > 0 ? side : "suffix";
                var open = ReferenceEquals(adjusting, a);
                var pick = new Button
                {
                    Content = words, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 0, 0, 0), Padding = new Thickness(6, 0, 6, 0),
                    Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, FontWeight = FontWeights.Normal,
                    ToolTip = open ? "Click to close its slider." : SpecAdjustTip(lineGen),
                };
                pick.Click += (_, _) =>
                {
                    adjusting = open ? null : a;
                    Redraw();
                };
                row.Children.Add(pick);
                var bubble = new Border { Style = (Style)FindResource("Bubble"), Padding = new Thickness(12, 7, 8, 7), Margin = new Thickness(0, 0, 0, 6), Child = new StackPanel { Children = { row, currency.Row(a) } } };
                if (fromBase)
                {
                    bubble.Background = goldFill;
                    bubble.BorderBrush = goldRing;
                }
                var column = side == "prefix" ? prefixLines : side == "suffix" ? suffixLines : otherLines;
                column.Children.Add(bubble);
                if (!open) continue;
                bubble.BorderBrush = CraftRes("AccentIndigo");
                bubble.Margin = new Thickness(0);
                bubble.CornerRadius = new CornerRadius(8, 8, 0, 0);
                var adjuster = SpecAdjuster(a, [], lineGen, OutcomeBaseNames(b, work), work.BaseType.Length > 0 ? null : work.ItemClass, Redraw);
                column.Children.Add(adjuster);
            }
            string Lines(int n) => $"{n} line{(n == 1 ? "" : "s")}";
            prefixCount.Text = Lines(counts.GetValueOrDefault("prefix"));
            suffixCount.Text = Lines(counts.GetValueOrDefault("suffix"));
            currency.Show();
        }
        redrawLines = Redraw;
        currency.Changed = Redraw;
        void AddLine(string generation)
        {
            hint.Text = "";
            // TM9 (Dillon 12-06 16:48: "Would love to just continue to add the modifiers sort of thing rather than get kicked out"): the stay-open picker
            // over this editor - each + Add goes on the outcome at once and Redraw draws it here; a one-line modifier whose stat the outcome has is marked
            // and refused (his log.txt, 21:58:29), a hybrid still offered (CLAUDE-CHOICE(picker-had-hybrid)). MainWindow.PickerTarget.cs.
            OpenOutcomePicker(b, work, generation, hint, win, Redraw);
        }
        addPrefix.Click += (_, _) => AddLine("prefix");
        addSuffix.Click += (_, _) => AddLine("suffix");
        addAugment.Click += (_, _) => AddLine(AugmentGen);
        addCorruption.Click += (_, _) => AddLine(CorruptedGen);

        CraftOutcome? result = null;
        ok.Click += (_, _) =>
        {
            if (!TryWhole(level.Text, 100, out var lvl))
            {
                hint.Text = "Item level at least: a whole number from 0 to 100 (0 = any).";
                return;
            }
            if (work.BaseType.Length == 0 && _e.CategoryOptions.Count > 0 && _e.CategoryFor(work.ItemClass) is null)
            {
                hint.Text = $"The trade site has no category for {CraftClassName(work.ItemClass)}: choose one base of it.";
                return;
            }
            work.MinItemLevel = lvl;
            if (work.Extra is { Count: 0 }) work.Extra = null;
            result = work;
            win.Close();
        };
        Redraw();
        win.ShowDialog();
        return result;
    }

    /// <summary>One more of an item in the selected base's attempt (a line of its own the first time).</summary>
    void AddToAttempt(string name)
    {
        if (BasesGrid.SelectedItem is not BaseRow row)
        {
            _attemptHint.Text = "Select a base in the list first.";
            return;
        }
        ChangeAttemptLine(row, name, +1);
    }

    /// <summary>A line of the attempt changed: delta +1 or -1 (a line at 0 goes), 0 takes the line out.</summary>
    void ChangeAttemptLine(BaseRow row, string name, int delta) => ChangeAttempt(row, b =>
    {
        var line = b.Attempt.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (line is null)
        {
            if (delta > 0) b.Attempt.Add(new CraftingBase.AttemptItem { Name = name, Count = delta });
            return;
        }
        line.Count = delta == 0 ? 0 : line.Count + delta;
        if (line.Count <= 0) b.Attempt.Remove(line);
    });

    /// <summary>
    /// A change to the selected base's attempt, saved in crafting-bases.json at once (his attempt kept with the base), then the list and this column drawn
    /// again. CLAUDE-CHOICE(attempt-saves-each-click): every click is written straight away - nothing to forget to save.
    /// </summary>
    /// <returns>The base as saved (as read back from the file), or null when nothing was saved. Outcomes are saved the same way.</returns>
    CraftingBase? ChangeAttempt(BaseRow row, Action<CraftingBase> change)
    {
        var select = -1;
        _attemptHint.Text = "";
        if (!SaveBases(list =>
            {
                var at = FindBase(list, row.Index, row.Base.Name);
                if (at < 0) return $"\"{row.Base.Name}\" is no longer in {BasesFile} (the file changed): select it in the list again.";
                change(list[at]);
                select = at;
                return null;
            }, _attemptHint)) return null;
        if (_bForm.S.EditingIndex is not null && _bForm.S.EditingName == row.Base.Name) _bForm.S.EditingIndex = select;
        RedrawBaseRows(select);
        return select >= 0 && select < _e.Bases.Bases.Count ? _e.Bases.Bases[select] : null;
    }
}
