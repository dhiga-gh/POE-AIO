using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App;

/// <summary>
/// The modifier picker's groups from the game's own files (GameMods), and the two kinds of line that are in no affix slot: an augment (a rune, soul core
/// or talisman in a socket, and its bonded line) and a corruption. Dillon 12-06 07:18: "One note as well is like for things like corruptions, there's not
/// really a place for them. ... And then specifically too, augments are important. ... But that's not really a modifier again. Like it almost needs like
/// add augments and add corruptions to it so we can look at those." / "if for the ones I've put in common already, those should be common. The rest of
/// the ones that are like base prefix and base suffix can go in the uncommon. And then the rest of these should be kind of put in the categories for what
/// they are. So like desecrated modifiers, essence, perfect essence, augment." 07:49: "put them in the groupings as like sort of we have them where like
/// threads might put that as like a threads might grouping, all of that we can do so. Like otherworldly prefix, all of that. ... Again, the groupings
/// we've already made, leave those".
/// Until GameMods.Current is ready (or when the game is not found) the picker offers RePoE's catalogue as before, and the two new buttons say why they
/// cannot open yet; GameMods.Ready redraws what shows them (on the window's thread), so nothing needs a restart.
/// </summary>
public partial class MainWindow
{
    /// <summary>The picker's generation for an augment's line (a rune line on the item, "rune." trade ids).</summary>
    const string AugmentGen = "augment";

    /// <summary>The picker's generation for a corruption's line (an enchant line on the item, "enchant." trade ids).</summary>
    const string CorruptedGen = "corrupted";

    /// <summary>The groups an augment's picker offers, and a corruption's (the game's names, as poe2db names them).</summary>
    static readonly string[] AugmentGroups = ["Augment", "Bonded Modifiers"];
    static readonly string[] CorruptionGroups = ["Corrupted", "Orb of Sacrifice"];

    /// <summary>The picker's generation for a cultivated line (a Vaal unique modifier on a unique, an explicit line marked Cultivated; CultivatedMods).
    /// Dillon 12-21 08:35 UTC: "I want to be able to support uniques with cultivated modifiers."</summary>
    const string CultivatedGen = CultivatedMods.Generation;

    /// <summary>True for the kinds of line that fill no affix slot (augment, corruption, cultivated).</summary>
    static bool IsSlotless(string generation) => generation is AugmentGen or CorruptedGen or CultivatedGen;

    /// <summary>The button's words: "augment", "corruption", "cultivated modifier".</summary>
    static string SlotlessWord(string generation) => generation == AugmentGen ? "augment" : generation == CultivatedGen ? "cultivated modifier" : "corruption";

    /// <summary>Set once GameMods has been ready in this window (the first Ready redraws what shows the new buttons; later ones change nothing shown).</summary>
    bool _gameModsSeen;

    /// <summary>Called on the window's thread when the game's groups first come in: the outcome editor, while open, sets its buttons again.</summary>
    event Action? GameModsArrived;

    /// <summary>
    /// GameMods.Ready (a worker thread) brought to the window's thread. CLAUDE-CHOICE(ready-redraws-first-only): only the first Ready redraws - the
    /// builder, an open "New monitor" window, the price check's item (its ticks kept, as a change to its lines keeps them) and an open outcome editor's
    /// buttons; a later Ready (the game's tables read again in the background) changes only what the next picker shows | IMPLIES: a picker already open
    /// keeps the groups it opened with.
    /// </summary>
    void WatchGameMods()
    {
        // Check runs only: the pop-ups pictured once the window is up (picker-check-hooks, MainWindow.AffixPicker.cs; TestMode is set after the constructor).
        Loaded += (_, _) => StartPickerCheckHooks();
        Loaded += (_, _) => StartLineCurrencyCheck(); // round 138, check runs only (MainWindow.LineCurrencyCheck.cs)
        GameMods.Ready += _ => Dispatcher.BeginInvoke(() =>
        {
            if (_gameModsSeen) return;
            _gameModsSeen = true;
            if (_craftingBuilt) DrawBuilder();
            if (_monitorForm is { } open) DrawForm(open);
            if (CheckList.SelectedItem is CheckEntry shown && !shown.Busy)
            {
                CommitTicks(shown);
                ShowCheck(shown);
            }
            GameModsArrived?.Invoke();
        });
    }

    /// <summary>Why the augment and corruption buttons cannot open the picker yet, or null when the game's groups are ready.</summary>
    string? GameDataWhy() =>
        GameMods.Current is not null ? null
        : _e.Game is null ? "The game's files were not found (Settings' game folder), so its augments and corruptions are not known."
        : "The game's data is not read yet (it is read in the background at start) - try again in a moment.";

    /// <summary>
    /// Why "+ add an augment" / "+ add a corruption" cannot open for these bases: the game's groups not read yet, or none of that kind for the item (a ring
    /// has no sockets, so no augment); null when the picker has something to offer.
    /// </summary>
    string? SlotlessWhy(string generation, IReadOnlyList<string> bases, string? itemClass, string what)
    {
        // The cultivated modifiers come from data/game/modifiers.json, on any unique (CultivatedMods: cultivated-all-offered).
        if (generation == CultivatedGen)
            return CultivatedMods.Families().Count > 0 ? null : "The game's modifiers (data/game/modifiers.json) are not read yet, so the cultivated modifiers are not known - try again in a moment.";
        if (GameDataWhy() is { } notYet) return notYet;
        if (GameFamilies(bases, itemClass) is not { } families) return $"The game's files do not cover \"{what}\", so its {PickPlural(generation)} are not known.";
        return families.Any(f => f.Generation == generation) ? null : $"The game's files list no {PickPlural(generation)} for \"{what}\".";
    }

    /// <summary>A family from the base groups ("Base Prefix", "Base Suffix", or RePoE's catalogue, which has only those and desecrated).</summary>
    static bool IsBaseGroup(ModFamily f) => f.Group.Length == 0 || f.Group.StartsWith("Base ", StringComparison.Ordinal);

    /// <summary>
    /// The families the game's files give the item, every group put together: for one base its own groups (GroupsForBase), for several bases ("any base
    /// of a class") the class's groups when itemClass names one (GroupsForClass: every kind of base together), else each base's groups put together.
    /// Null when the game's groups are not ready, or the game's files have none for these bases (a class outside his scope) - then the picker offers
    /// RePoE's catalogue as before.
    /// CLAUDE-CHOICE(class-groups-for-any): "Any (class)" asks GameMods for the class's groups, as the command line's "game-mods Rings" prints them |
    /// IMPLIES: bases tagged demigods (unique-only) are left out of the class's families, as GroupsForClass leaves them.
    /// CLAUDE-CHOICE(attribute-groups): when the bases given are all of one attribute (the builder's Str, Dex/Int ...), only what those bases roll | IMPLIES:
    /// the picker on "any Str Gloves" offers no Evasion or Energy Shield modifier.
    /// </summary>
    static IReadOnlyList<ModFamily>? GameFamilies(IReadOnlyList<string> bases, string? itemClass)
    {
        if (GameMods.Current is not { } c) return null;
        var ofOne = bases.Count > 1 && itemClass is { Length: > 0 } && AttributeClasses.Contains(itemClass)
                    && BaseChoice.AttributesOf(bases[0]) is var first && first != BaseAttributes.None && bases.All(x => BaseChoice.AttributesOf(x) == first);
        IEnumerable<IReadOnlyList<GameModGroup>> perBase = !ofOne && bases.Count != 1 && itemClass is { Length: > 0 } && c.Class(itemClass) is not null
            ? [c.GroupsForClass(itemClass)]
            : bases.Select(c.GroupsForBase);
        var lists = perBase.Where(g => g.Count > 0).Select(g => (IReadOnlyList<ModFamily>)g.SelectMany(x => x.Families).ToList()).ToList();
        if (lists.Count == 0) return null;
        // Each family's key holds its group's name, so one family of two groups stays two.
        return ModTiers.Union(lists);
    }
}
