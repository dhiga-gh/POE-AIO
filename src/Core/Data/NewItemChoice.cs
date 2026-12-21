using System.Text.RegularExpressions;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

/// <summary>
/// What the price check's "New item" lists and how its list is narrowed: the equipment bases (EquipmentBases, in BaseChoice's order) and the uniques
/// (data/game/uniques.json, on the bases the trade site lists them on), by a kind, the kind's quick pick, the Unique button and the search words.
/// Dillon 12-07 06:2x UTC: "the first thing you're going to say is you're going to say, I'm looking for a chess piece. And then the second menu, it says,
/// so maybe we have like 2 lines of that top thing, where the second menu is like asking you what the attributes on it are to help narrow it down. So
/// like you select, like, am I looking for like armor, weapon, offhand, like all of those kind of categories. And then we probably need a setting too, or
/// like some quick menus for like helmet, gloves, boots, body armor, all of that. And then weapon needs to then have the different weapon types. Because
/// when you're trying to look for bases like jewelry, there's no like quick things for jewelry. If I search spears show up here. And then again, it also
/// doesn't support uniques, is part of the problem for it all. So you can't search for like a life sprig in here for it all."
/// Dillon 12-07 06:5x UTC (T37): "I want, like the category that I was thinking, you'd have weapons, offhands, jewelry, armor, other. Other could be
/// things like jewels or something. Basically everything that doesn't fit into those other categories is another. And then below that, like under
/// weapons is like all the different weapon types ... And then under armor is like all the different like armor slots. And then once you select one of
/// those armor slots, you also select like the like strength, int, dex. For jewelry, you'd select like rings, amulet, or belt. And then as well, we also
/// need like a unique option so you can like filter for the uniques. ... So if I wanted to get to like a unique spear, I'd go like weapon, spear, unique."
/// The command line's "new-item-check" (src/Cli/NewItemCheck.cs) checks this list.
/// </summary>
public static partial class NewItemChoice
{
    /// <summary>One quick pick of a kind: its name as the game names the class in a copy ("Helmets", "Quarterstaves"), the singular, RePoE's class, and
    /// other words a search finds it by (his own: "chest", "scepter").</summary>
    public sealed record QuickPick(string Name, string One, string ItemClass, IReadOnlyList<string>? Words = null);

    /// <summary>One kind (the first row's choice): its name, its quick picks (one per item class), the other words a search finds it by, and whether
    /// it lists its uniques alone (other-uniques-only).</summary>
    public sealed record Kind(string Name, IReadOnlyList<QuickPick> Picks, IReadOnlyList<string> Words, bool UniquesOnly = false)
    {
        public bool Holds(string itemClass) => Picks.Any(p => p.ItemClass.Equals(itemClass, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The kinds, in his T37 order: "weapons, offhands, jewelry, armor, other".
    /// CLAUDE-CHOICE(new-item-kind-names): Weapons, Off-hands, Jewellery, Armour, Other - his words in the app's spelling; a search finds "weapon",
    /// "offhand", "jewelry", "armor" too | IMPLIES: the crafting page's builder says Weapon, Offhand (its own names stay).
    /// CLAUDE-CHOICE(new-item-kinds-other): Other holds jewels, life and mana flasks, charms (RePoE's UtilityFlask) and relics - the classes of the
    /// base list and the uniques that fit none of the four ("Other could be things like jewels ... Basically everything that doesn't fit into those other
    /// categories is another"); bucklers stay out (his 12-05 22:20 "I kind of just want to leave them out"); axes, flails and claws do not exist. This
    /// replaces round 14's new-item-kinds-four, which left jewels out by his 12-05 words; and tablets (RePoE's TowerAugmentation), whose uniques the
    /// site lists (N2: "everything that doesn't fit") | IMPLIES: a jewel, flask, charm, relic or tablet unique can be made and priced.
    /// CLAUDE-CHOICE(other-uniques-only): Other lists its uniques alone, as if the Unique button were always on there - its bases are not offered (the
    /// lead's call on N1: the affix picker takes only the "item" and "desecrated" groups and a made base gets a rare's 3+3 slots, so a made jewel or
    /// flask could not get its own modifiers) | IMPLIES: a rare jewel is priced by copying it in the game, not from New item.
    /// CLAUDE-CHOICE(new-item-pick-names): a quick pick is named as the game names the class in a copy ("Item Class: Quarterstaves"), in the order his
    /// words give for armour ("helmet, gloves, boots, body armor") and the crafting page's for the rest | IMPLIES: RePoE's "Warstaff" shows as
    /// Quarterstaves, "TrapTool" as Traps, "UtilityFlask" as Charms.
    /// CLAUDE-CHOICE(new-item-his-words): Body Armours is found by "chest", "chests" and "body" too, Sceptres by "scepter", "scepters" (his 12-07 "chess
    /// piece", the spelling he types) | IMPLIES: "chest" lists body armours only.
    /// </summary>
    public static readonly IReadOnlyList<Kind> Kinds =
    [
        new("Weapons", [new("One Hand Swords", "One Hand Sword", "One Hand Sword"), new("Two Hand Swords", "Two Hand Sword", "Two Hand Sword"),
            new("One Hand Maces", "One Hand Mace", "One Hand Mace"), new("Two Hand Maces", "Two Hand Mace", "Two Hand Mace"), new("Spears", "Spear", "Spear"),
            new("Daggers", "Dagger", "Dagger"), new("Quarterstaves", "Quarterstaff", "Warstaff"), new("Wands", "Wand", "Wand"), new("Staves", "Staff", "Staff"),
            new("Bows", "Bow", "Bow"), new("Crossbows", "Crossbow", "Crossbow"), new("Sceptres", "Sceptre", "Sceptre", ["scepter", "scepters"]),
            new("Talismans", "Talisman", "Talisman"), new("Traps", "Trap", "TrapTool")], ["weapon"]),
        // CLAUDE-CHOICE(new-item-shields-1.0): 1.0's game files split shields into three classes; Off-hands offers each as the game names it (Tower
        // Shields, Targes, Crest Shields), "shield" finding all three; RePoE's one "Shields" stays for its 0.5 list and is not shown while no base of
        // its class is listed (Listed) | IMPLIES: a shield is picked by its kind first, as the game's own copy names its class.
        new("Off-hands", [new("Shields", "Shield", "Shield"), new("Tower Shields", "Tower Shield", "TowerShield", ["shield", "shields"]),
            new("Targes", "Targe", "Targe", ["shield", "shields"]), new("Crest Shields", "Crest Shield", "CrestShield", ["shield", "shields"]),
            new("Foci", "Focus", "Focus"), new("Quivers", "Quiver", "Quiver")], ["offhand", "offhands"]),
        new("Jewellery", [new("Rings", "Ring", "Ring"), new("Amulets", "Amulet", "Amulet"), new("Belts", "Belt", "Belt")], ["jewelry"]),
        new("Armour", [new("Helmets", "Helmet", "Helmet"), new("Gloves", "Gloves", "Gloves"), new("Boots", "Boots", "Boots"),
            new("Body Armours", "Body Armour", "Body Armour", ["chest", "chests", "body"])], ["armor", "armors", "armours"]),
        new("Other", [new("Jewels", "Jewel", "Jewel"), new("Life Flasks", "Life Flask", "LifeFlask", ["flask", "flasks"]),
            new("Mana Flasks", "Mana Flask", "ManaFlask", ["flask", "flasks"]), new("Charms", "Charm", "UtilityFlask"), new("Relics", "Relic", "Relic"),
            new("Tablets", "Tablet", "TowerAugmentation")], ["others"], UniquesOnly: true),
    ];

    /// <summary>The classes of the Other kind, which EquipmentBases' own list does not offer (EquipmentBases.LoadClasses reads them).</summary>
    public static IReadOnlySet<string> OtherClasses { get; } =
        Kinds.First(k => k.Name == "Other").Picks.Select(p => p.ItemClass).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The bases of the Other kind's classes (jewels, flasks, charms, relics), read from the same RePoE copy; empty without it.</summary>
    public static IReadOnlyList<EquipmentBases.Base> OtherBases() => EquipmentBases.LoadGame(OtherClasses); // new-item-bases-1.0: the game files' first

    /// <summary>The kind an item class is in, or null.</summary>
    public static Kind? KindOf(string itemClass) => Kinds.FirstOrDefault(k => k.Holds(itemClass));

    /// <summary>The quick pick of an item class, or null.</summary>
    public static QuickPick? PickOf(string itemClass) =>
        Kinds.SelectMany(k => k.Picks).FirstOrDefault(p => p.ItemClass.Equals(itemClass, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// One thing New item can make: a base (Unique null; Name and BaseName the base's), or a unique on one base (its name, that base, and the
    /// uniques.json row for it). RequiredLevel: the unique's own when uniques.json gives one, else its base's; 0 for none. A class, so two choices are
    /// the same only when they are one (the dialog keys its tiles by them).
    /// </summary>
    public sealed class Choice(string name, string baseName, string itemClass, int requiredLevel, EquipmentBases.Base? @base, UniqueInfo? unique)
    {
        public string Name { get; } = name;
        public string BaseName { get; } = baseName;
        public string ItemClass { get; } = itemClass;
        public int RequiredLevel { get; } = requiredLevel;
        public EquipmentBases.Base? Base { get; } = @base;
        public UniqueInfo? Unique { get; } = unique;
        public bool IsUnique => Unique is not null;

        /// <summary>Round 97: "Any Two Hand Sword" (AnyOf) - made on BaseName, its modifiers that base's, and searched as any base of its class.</summary>
        public bool AnyBase { get; init; }

        /// <summary>The picture in the game's files: a unique's own art (uniques.json), else its base's.</summary>
        public string? Art => Unique is { Art.Length: > 0 } u ? u.Art : EquipmentBases.ArtFor(BaseName);

        IReadOnlyDictionary<string, string[]>? _parts;
        string[]? _words, _nameWords;

        /// <summary>The later parts of compound words (Compounds), set by Index; the word lists are made again with them.</summary>
        internal IReadOnlyDictionary<string, string[]>? Parts
        {
            get => _parts;
            set
            {
                _parts = value;
                _words = _nameWords = null;
            }
        }

        /// <summary>Its name's words (NameWordsOf): what "names" a unique in a search.</summary>
        public IReadOnlyList<string> NameWords => _nameWords ??= NameWordsOf(Name, IsUnique ? null : _parts).ToArray(); // N4: a unique's name never split

        /// <summary>The words a search finds it by, lower case: its name's (NameWords), its base's (a unique's), its class as RePoE and the game name it,
        /// its quick pick's and kind's words, "unique" for a unique, and "required level 79" / "no required level" (as the list's line read before).</summary>
        public IReadOnlyList<string> Words => _words ??= MakeWords();

        string[] MakeWords()
        {
            var parts = new List<string> { ItemClass, RequiredLevel > 0 ? $"required level {RequiredLevel}" : "no required level" };
            if (IsUnique) parts.Add("unique uniques");
            if (PickOf(ItemClass) is { } pick) parts.AddRange([pick.Name, pick.One, .. pick.Words ?? []]);
            if (KindOf(ItemClass) is { } kind) parts.AddRange([kind.Name, .. kind.Words]);
            var words = NameWords.Concat(parts.SelectMany(SplitWords));
            if (IsUnique) words = words.Concat(NameWordsOf(BaseName, _parts));
            return words.Distinct().ToArray();
        }
    }

    /// <summary>Text split into its words, lower case: at every character that is not a letter or digit ("Kalandra's" -> "kalandra", "s").</summary>
    public static IEnumerable<string> SplitWords(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (inWord && start < 0) start = i;
            else if (!inWord && start >= 0)
            {
                yield return text[start..i].ToLowerInvariant();
                start = -1;
            }
        }
    }

    /// <summary>
    /// A name's words: split at every character that is not a letter or digit, then once more with its apostrophes dropped, then each word's later
    /// compound parts (parts: Compounds).
    /// CLAUDE-CHOICE(new-item-search-apostrophe): "Kaom's Heart" is found by "kaom", "s", and "kaoms" (the name's words with the apostrophe dropped) |
    /// IMPLIES: "kaoms heart" and "starkonjas head" find their uniques, as "kaom's heart" does.
    /// </summary>
    public static IEnumerable<string> NameWordsOf(string name, IReadOnlyDictionary<string, string[]>? parts = null)
    {
        var words = SplitWords(name).Concat(SplitWords(name.Replace("'", "").Replace("’", ""))).Distinct().ToList();
        return parts is null ? words : words.Concat(words.SelectMany(w => parts.TryGetValue(w, out var p) ? p : [])).Distinct();
    }

    /// <summary>
    /// The later parts of the compound words in these names, by word: "greathammer" -> "hammer", "skycrown" -> "crown", taken from the data.
    /// CLAUDE-CHOICE(new-item-search-compounds): only base names are split, never a unique's name (N4); a word of a base name is also found by a later
    /// part of it when that part is the last word of some base's name (its noun: hammer, club, blade, crown, staff, bow ...) or another base-name word of
    /// 4 letters or more, and the part before it has 3 letters or more and is a base-name word itself or begins 2 such words (Great-, Forge-, Sky-,
    /// Short-); a word ending in "ing" is never split | IMPLIES: "hammer" finds the Greathammers and Forgehammers, "club" the Greatclubs, "blade" the
    /// Greatblades, "crown" Skycrown Tiara; "staff" also finds the Quarterstaves and "bow" the Crossbows and Shortbows (base names, kept); "hood",
    /// "trap" and "hand" do not find Brotherhood, Wondertrap or Brynhand; "ring" finds no Soaring, Dualstring, Devouring, Roaring, Lumbering or
    /// Offering base (each ends in "ing").
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> Compounds(IEnumerable<string> names, IEnumerable<string> baseNames)
    {
        var vocab = names.SelectMany(n => NameWordsOf(n)).ToHashSet(StringComparer.Ordinal);
        var nouns = baseNames.Select(n => SplitWords(n).LastOrDefault()).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var found = new List<(string Word, string Head, string Part)>();
        foreach (var w in vocab)
        {
            if (w.EndsWith("ing", StringComparison.Ordinal)) continue;
            for (var i = 3; i <= w.Length - 3; i++)
            {
                var part = w[i..];
                if (nouns.Contains(part) || (part.Length >= 4 && vocab.Contains(part))) found.Add((w, w[..i], part));
            }
        }
        var heads = found.GroupBy(f => f.Head).ToDictionary(g => g.Key, g => g.Select(f => f.Word).Distinct().Count(), StringComparer.Ordinal);
        return found.Where(f => nouns.Contains(f.Part) || vocab.Contains(f.Head) || heads[f.Head] >= 2)
            .GroupBy(f => f.Word).ToDictionary(g => g.Key, g => g.Select(f => f.Part).Distinct().ToArray(), StringComparer.Ordinal);
    }

    /// <summary>The list's compound parts (Compounds) worked out once and given to every choice - before the first search.</summary>
    public static void Index(IReadOnlyList<Choice> all)
    {
        var baseNames = all.Where(c => !c.IsUnique).Select(c => c.BaseName).ToList(); // N4: base names only
        var parts = Compounds(baseNames, baseNames);
        foreach (var c in all) c.Parts = parts;
    }

    /// <summary>
    /// True when every typed word starts a word of the choice.
    /// THE CAUSE OF "If I search spears show up here" (VERIFIED 12-07 by new-item-check against the data folder's RePoE copy): the list's search
    /// matched a typed word anywhere inside the line "name · class · required level", so "ring" also found "Soaring Spear" (and Ringmail armours, bows,
    /// sceptres, talismans ...: 48 bases, 22 of them not rings), and "jewellery" / "jewelry" / "rings" found nothing at all, as no line held them.
    /// CLAUDE-CHOICE(new-item-search-word-starts): a typed word must start one of the choice's words (its name's and their compound parts, its class's as
    /// RePoE and the game name it, its kind's, "unique") | IMPLIES: "ring" no longer finds Soaring Spear, but still finds the Ringmail armours (their
    /// name starts with it) - the Jewellery kind and its Rings pick list rings alone.
    /// CLAUDE-CHOICE(new-item-search-joined): the typed words joined with no space count too when they start a word, so his "life sprig" finds
    /// Lifesprig | IMPLIES: "soul core" finds a "Soulcore ..." name as well.
    /// </summary>
    public static bool Matches(Choice c, IReadOnlyList<string> typed) => Matches(c.Words, typed);

    static bool Matches(IReadOnlyList<string> words, IReadOnlyList<string> typed) =>
        typed.All(t => words.Any(w => w.StartsWith(t, StringComparison.Ordinal)))
        || (typed.Count > 1 && string.Concat(typed) is var joined && words.Any(w => w.StartsWith(joined, StringComparison.Ordinal)));

    /// <summary>True when the search names this unique: one typed word (or the words joined) starts a word of its name.</summary>
    public static bool Names(Choice c, IReadOnlyList<string> typed) =>
        typed.Any(t => c.NameWords.Any(w => w.StartsWith(t, StringComparison.Ordinal)))
        || (typed.Count > 1 && string.Concat(typed) is var joined && c.NameWords.Any(w => w.StartsWith(joined, StringComparison.Ordinal)));

    /// <summary>
    /// The choices shown, in the order given: those of the kind (null: every kind), of the quick pick (null: every class of the kind), that the attributes
    /// test keeps (null: every one), and that match the search words; with uniquesOnly the uniques alone, else the bases and the uniques the search
    /// names.
    /// CLAUDE-CHOICE(new-item-unique-button): the Unique button on shows only the uniques of what is picked (his "weapon, spear, unique"); off, the
    /// bases, and a unique only when the typed words name it (a word of its name, or "life sprig") | IMPLIES: "lifesprig" finds Lifesprig with the button
    /// off; "attuned wand" finds the base alone; with nothing typed and the button off no unique is listed. The word "unique" (or "uniques") typed
    /// lists the uniques as the button does (N5); a kind that lists its uniques alone (Other: other-uniques-only) lists them whatever the button.
    /// T63 (Dillon 12-07 15:48 UTC: "I would love to get like a RuneForge button. So it only displays the RuneForge items when you click it, like right
    /// next to the unique one, there's a RuneForge. So that way we don't have to see so many doubles in here."): runeforged off, no Runeforged base or
    /// unique on one is listed; on, only those (as Unique lists only uniques).
    /// CLAUDE-CHOICE(new-item-runeforged-twins): the button's "Runeforged" holds the Runemastered bases too (IsRuneforged: both twins of a plain base,
    /// the "doubles" of new-item-unique-each-base) | IMPLIES: Prism Guardian's Runemastered tile shows only with the button on.
    /// CLAUDE-CHOICE(new-item-runeforged-typed): the word "runeforged" or "runemastered" typed lists them as the button does (as "unique" typed does, N5)
    /// | IMPLIES: "runeforged mace" finds the Runeforged maces with the button off; "rune" alone finds no Runeforged base while it is off.
    /// CLAUDE-CHOICE(new-item-runeforged-only-twins): with the button off, a unique or base that is offered on a Runeforged or Runemastered base alone
    /// (no plain tile of its name: a unique the site lists on twins only, a Runeforged base with no plain base of its name) is listed when the typed
    /// words name it, as before T63 (round 17's fix pass F6) | IMPLIES: typing such a unique's name finds it whatever the button; with nothing typed it
    /// stays hidden; a typed word that names such a base ("mace") lists it beside the plain maces.
    /// </summary>
    public static List<Choice> Filter(IEnumerable<Choice> all, string search, Kind? kind, QuickPick? pick, Func<Choice, bool>? attributes = null,
        bool uniquesOnly = false, bool runeforged = false)
    {
        var typed = SplitWords(search).ToList();
        var onlyUniques = uniquesOnly || kind is { UniquesOnly: true } || typed.Any(t => t is "unique" or "uniques");
        var onlyRuneforged = runeforged || typed.Any(t => t is "runeforged" or "runemastered");
        var list = all as IReadOnlyCollection<Choice> ?? all.ToList();
        // F6: the names that have a plain (not Runeforged / Runemastered) tile - a unique's name, a base's name without its twin word.
        HashSet<string>? plain = null;
        bool TwinAlone(Choice c) => !(plain ??= list.Where(x => !IsRuneforged(x)).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase))
            .Contains(c.IsUnique ? c.Name : PlainName(c.BaseName));
        bool TwinShown(Choice c) => IsRuneforged(c) == onlyRuneforged
                                    || (!onlyRuneforged && typed.Count > 0 && Names(c, typed) && TwinAlone(c));
        return list.Where(c => (kind is null || kind.Holds(c.ItemClass))
                              && (pick is null || pick.ItemClass.Equals(c.ItemClass, StringComparison.OrdinalIgnoreCase))
                              && (c.IsUnique ? onlyUniques || (typed.Count > 0 && Names(c, typed)) : !onlyUniques && KindOf(c.ItemClass) is not { UniquesOnly: true })
                              && TwinShown(c)
                              && (attributes is null || attributes(c))
                              && Matches(c, typed)).ToList();
    }

    /// <summary>A choice on a Runeforged or Runemastered base (a base of that name, or a unique on one) - what New item's Runeforged button lists (T63).</summary>
    public static bool IsRuneforged(Choice c) => Twin(c.BaseName);

    /// <summary>A base's name without its "Runeforged " / "Runemastered " word.</summary>
    public static string PlainName(string baseName) =>
        Twin(baseName) ? baseName[(baseName.IndexOf(' ') + 1)..] : baseName;

    /// <summary>
    /// T63's button where it lists something (round 17's fix pass F9): true when a choice of the kind and quick pick (null: any), a unique when
    /// uniquesOnly, is on a Runeforged or Runemastered base - so the button is not offered where turning it on lists nothing (Other, Rings ...).
    /// </summary>
    public static bool RuneforgedOffered(IEnumerable<Choice> all, Kind? kind, QuickPick? pick, bool uniquesOnly) =>
        kind is not { UniquesOnly: true } && all.Any(c => IsRuneforged(c) && (!uniquesOnly || c.IsUnique) && (kind is null || kind.Holds(c.ItemClass))
                                                          && (pick is null || pick.ItemClass.Equals(c.ItemClass, StringComparison.OrdinalIgnoreCase))
                                                          && KindOf(c.ItemClass) is not { UniquesOnly: true });

    /// <summary>
    /// False when the trade site's item list (as the app holds it) has none of the pick's bases or uniques - so there is nothing to price.
    /// CLAUDE-CHOICE(new-item-pick-unlisted): such a quick pick is not shown; with no item list cached every pick shows | IMPLIES: today Traps (13
    /// bases, none on the site's list) is not offered; it comes back by itself once the site lists a trap.
    /// </summary>
    /// CLAUDE-CHOICE(new-item-pick-empty): a quick pick with no base or unique at all is not shown either, item list or not (RePoE's "Shields" once
    /// the game files' three shield classes are read) | IMPLIES: no pick lists nothing.
    public static bool Listed(QuickPick pick, IEnumerable<Choice> all, TradeItemList? list) =>
        all.Any(c => c.ItemClass.Equals(pick.ItemClass, StringComparison.OrdinalIgnoreCase)
                                     && (list is null || (c.IsUnique ? list.HasUnique(c.Name, c.BaseName)
                                         : KindOf(c.ItemClass) is not { UniquesOnly: true } && list.HasType(c.BaseName)))); // Other: its uniques alone count

    /// <summary>A base as a choice.</summary>
    public static Choice Of(EquipmentBases.Base b) => new(b.Name, b.Name, b.ItemClass, b.RequiredLevel, b, null);

    /// <summary>
    /// Round 97 (Dillon 12-21 UTC, a picture of New item with Two Hand Swords picked: "can we add like a placeholder one for like any two-handed
    /// sword? So it's not just this base."): "Any Two Hand Sword", made on a model base of the class and searched as any base of it (This base only off).
    /// CLAUDE-CHOICE(new-item-any-model): the model is the class's base of the highest required level among those the dialog would list (of the
    /// attributes picked, Runeforged and Runemastered left out), as the F9 agent's item_class does (agent-new-item-class-base) | IMPLIES: the affix
    /// picker offers that base's modifiers (for armour, its attributes'); its search asks the class, never the model's name.
    /// </summary>
    public static Choice AnyOf(QuickPick pick, Choice model) =>
        new($"Any {pick.One}", model.BaseName, model.ItemClass, 0, model.Base, null) { AnyBase = true };

    /// <summary>
    /// The list: the bases in BaseChoice's order (favourites first ...), then the uniques A-Z.
    /// CLAUDE-CHOICE(new-item-uniques-after-bases): the uniques come after every base of the list, A-Z by name, with no star (the favourites are bases) |
    /// IMPLIES: with the Unique button off they show only when named; with it on they are the list.
    /// </summary>
    public static List<Choice> ListOf(IReadOnlyList<EquipmentBases.Base> orderedBases, IReadOnlyList<Choice> uniques, Func<EquipmentBases.Base, Choice>? of = null) =>
        [.. orderedBases.Select(b => of is null ? Of(b) : of(b)), .. uniques];

    /// <summary>uniques.json as the game-data reader holds it (GameData.Current, once the Compendium or the start's check loaded it), else as on disk;
    /// null when there is none.</summary>
    public static UniquesFile? ReadUniques() =>
        GameData.Current?.Uniques is { Uniques.Count: > 0 } loaded ? loaded : GameData.ReadFile<UniquesFile>(GameData.FileOf("uniques"));

    static bool Twin(string baseName) =>
        baseName.StartsWith("Runeforged ", StringComparison.OrdinalIgnoreCase) || baseName.StartsWith("Runemastered ", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The uniques New item offers, A-Z by name: one for each base the trade site's item list holds it on, each of a class a kind holds.
    /// CLAUDE-CHOICE(new-item-unique-each-base): a unique is offered once per base the site's item list (data/cache/trade-items.json, as the app holds
    /// it) lists it on - its plain bases first, in the list's order, then its Runeforged / Runemastered twins - each with uniques.json's lines and art
    /// (the row on that base, else its first row); with no item list, or a name the list does not hold yet, on uniques.json's own bases (a name with
    /// none is not offered); uniques that no longer drop are offered too (they are still traded). This replaces new-item-unique-rows (one tile, on the
    /// first row's or first listed base) | IMPLIES: Prism Guardian is offered on Intricate Crest Shield and its Runemastered twin (not uniques.json's
    /// Sectarian Crest Shield), Seeing Stars on Marching Mace, Plated Mace and Runeforged Marching Mace; each tile's "same unique" search asks its own
    /// base, as the site lists the pairs apart.
    /// </summary>
    public static IReadOnlyList<Choice> Uniques(UniquesFile? file, IReadOnlyList<EquipmentBases.Base> bases, TradeItemList? list)
    {
        if (file?.Uniques is not { Count: > 0 } rows) return [];
        var baseByName = new Dictionary<string, EquipmentBases.Base>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bases) baseByName.TryAdd(b.Name, b);
        var choices = new List<Choice>();
        foreach (var group in rows.Where(u => u?.Name?.Trim() is { Length: > 0 } n && !GameModRolls.IsPlaceholderName(n))
                     .GroupBy(u => u.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var name = group.Key;
            var own = group.Select(u => u.Base?.Trim() ?? "").Where(b => b.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var listed = list?.UniqueBasesOf(name) ?? [];
            var onBases = (listed.Count > 0 ? listed : own).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var baseName in onBases.Where(b => !Twin(b)).Concat(onBases.Where(Twin)))
            {
                var row = group.FirstOrDefault(u => string.Equals(u.Base?.Trim(), baseName, StringComparison.OrdinalIgnoreCase)) ?? group.First();
                baseByName.TryGetValue(baseName, out var b);
                var cls = b?.ItemClass ?? EquipmentBases.ClassFor(baseName) ?? (row.Class is { Length: > 0 } c ? c : "");
                if (KindOf(cls) is null) continue;
                choices.Add(new Choice(name, baseName, cls, row.RequiredLevel is int r && r > 0 ? r : b?.RequiredLevel ?? 0, b, row));
            }
        }
        // N2: the site's uniques of the kinds that list uniques alone (Other: relics, tablets ...) that uniques.json lacks, on the site's bases.
        // CLAUDE-CHOICE(new-item-site-only-uniques): such a unique (The Burden of Leadership on Tapestry Relic, the tablets) is offered by its name and
        // base alone - no lines, its base's art - and the site's "INCOMPLETE" placeholders are not | IMPLIES: it is priced as that unique like any other;
        // the dialog says uniques.json gives no lines for it. Only Other's classes: a weapon or armour unique uniques.json lacks is not added.
        if (list is not null)
        {
            var known = choices.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in list.UniqueNames.Where(n => !known.Contains(n) && !GameModRolls.IsPlaceholderName(n) && n != "INCOMPLETE"))
            {
                var onBases = list.UniqueBasesOf(name);
                foreach (var baseName in onBases.Where(b => !Twin(b)).Concat(onBases.Where(Twin)))
                {
                    baseByName.TryGetValue(baseName, out var b);
                    var cls = b?.ItemClass ?? EquipmentBases.ClassFor(baseName) ?? "";
                    if (KindOf(cls) is not { UniquesOnly: true }) continue;
                    choices.Add(new Choice(name, baseName, cls, b?.RequiredLevel ?? 0, b,
                        new UniqueInfo { Name = name, Base = baseName, Class = cls, Note = "on the trade site's item list; not in uniques.json" }));
                }
            }
        }
        // A-Z by name; a name's bases keep their order (OrderBy is stable).
        return choices.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// A unique's lines as uniques.json gives them (implicits first, then its modifiers), with their ranges: every line of a unique with no variants,
    /// else the lines of its selected variants (SelectedVariants, Path of Building's) and those of every variant.
    /// </summary>
    public static IReadOnlyList<(string Line, bool Implicit)> UniqueLines(UniqueInfo u)
    {
        var selected = u.SelectedVariants ?? [];
        bool Shown(UniqueMod m) => selected.Count == 0 || m.Variants is not { Count: > 0 } v || v.Any(selected.Contains);
        return (u.Implicits ?? []).Where(m => m is not null && Shown(m)).SelectMany(m => m.Lines ?? []).Select(l => (l, true))
            .Concat((u.Mods ?? []).Where(m => m is not null && Shown(m)).SelectMany(m => m.Lines ?? []).Select(l => (l, false)))
            .Where(x => x.l.Trim().Length > 0).ToList();
    }

    /// <summary>
    /// The item a picked unique makes: as a copied unique reads (its name, its base as type line and base type, rarity Unique, the trade site's unique
    /// frame), with its lines (mods: UniqueMods; none given, none), so the price check's own unique path prices it - the "same unique" search, by its
    /// name and base. Its picture is the unique's own art (uniques.json), else its base's (F7).
    /// T64 (Dillon 12-07 15:48 UTC: "if we know the lines that are going to be on the uniques, can we autofill them in here, just unchecked?" / "as soon
    /// as I press make it, I both can't add prefixes and suffixes, as well as we should just autofill it out if we know what they are."): this replaces
    /// new-item-unique-no-lines (the made unique carried none of its lines); its lines are left unticked by the page (MainWindow.PriceCheckEdit.cs, Make
    /// it), so its first search is still the unique by name and base, any rolls.
    /// </summary>
    public static TradeItem UniqueItem(Choice c, int itemLevel, List<ItemMod>? mods = null) => new()
    {
        Name = c.Name, TypeLine = c.BaseName, BaseType = c.BaseName, Rarity = "Unique", FrameType = 3, ItemLevel = itemLevel,
        BaseArt = c.Unique is { Art.Length: > 0 } u ? u.Art : EquipmentBases.ArtFor(c.BaseName) ?? "", Mods = mods ?? [],
    };

    /// <summary>
    /// A unique's lines (UniqueLines: the ones New item's preview shows under "ITS LINES", in its order) as the made item's lines: each read as the
    /// game's advanced copy writes a rolled line - its value, then its range - by the copy's own reader (CopiedItemParser, CopiedItemReader: the trade
    /// stat, a weapon's local stat, "reduced" read as the site's "increased"), an implicit as an implicit; so each line has its trade stat and its range
    /// (ModTier Min / Max, which the page shows after the number) as a copied unique's lines have. Unmatched: the lines no trade stat matched (kept, shown
    /// with no box, as a copy's are). A line the copy's reader takes no stat line from ("Grants Skill: ...", a line in brackets) is kept as its text alone.
    /// CLAUDE-CHOICE(new-item-unique-line-value): each ranged number starts at the end of its range that finds every roll when the line is ticked - the
    /// low end ("+(50-70)%" reads "+50(50-70)%"), but the high end of a line the reader turns negative ("(10-20)% reduced X", searched as the site's
    /// "-#% increased X", reads "20(10-20)% reduced", so -20: the largest reduction); a line with no range keeps its number (round 17's fix pass F1:
    /// the low end of a reduced line searched -10, which finds only the 10% roll) | IMPLIES: a line ticked as it is searches "at least" the unique's
    /// worst trade value, so every roll is found; ✎ sets his own roll.
    /// </summary>
    public static (List<ItemMod> Mods, List<string> Unmatched) UniqueMods(Choice c, Engine e)
    {
        if (c.Unique is not { } u || UniqueLines(u) is not { Count: > 0 } lines) return ([], []);
        if (e.Stats is null || e.Names is null)
            return (lines.Select(l => Made(new ItemMod { Kind = l.Implicit ? "implicit" : "explicit", Text = l.Line })).ToList(), []);
        // One line at a time, so a line in brackets (read as reminder text) never swallows the lines after it.
        static List<CopiedMod> Parse(string line, bool isImplicit, bool high) =>
            CopiedItemParser.ModsFromLines([AsCopied(line, high) + (isImplicit ? " (implicit)" : "")]);
        var parsed = lines.Select(l => Parse(l.Line, l.Implicit, false)).ToList();
        CopiedItemReader.Result Read() => CopiedItemReader.ToTradeItem(new CopiedItem
        {
            ItemClass = PickOf(c.ItemClass)?.Name ?? c.ItemClass, Rarity = "Unique", Name = c.Name, TypeLine = c.BaseName, BaseType = c.BaseName,
            Mods = parsed.Where(p => p.Count == 1).Select(p => p[0]).ToList(),
        }, e);
        var read = Read();
        // A line the reader negated (its first value read below zero from a number written at or above zero): read again from the high end.
        var negated = false;
        for (int i = 0, k = 0; i < lines.Count; i++)
        {
            if (parsed[i].Count != 1 || k >= read.Item.Mods.Count) continue;
            var mod = read.Item.Mods[k++];
            if (mod.Values is [< 0, ..] && parsed[i][0].Lines is [{ Values: [>= 0, ..], Ranges.Count: > 0 }])
            {
                parsed[i] = Parse(lines[i].Line, lines[i].Implicit, true);
                negated = true;
            }
        }
        if (negated) read = Read();
        var mods = new List<ItemMod>();
        for (int i = 0, k = 0; i < lines.Count; i++)
            mods.Add(Made(parsed[i].Count == 1 && k < read.Item.Mods.Count ? read.Item.Mods[k++]
                : new ItemMod { Kind = lines[i].Implicit ? "implicit" : "explicit", Text = lines[i].Line }));
        return (mods, read.Unmatched);
    }

    /// <summary>
    /// Round 101, Switch base (Dillon 12-21 21:12 UTC: "There needs to be a way to switch bases as well. Like at the top section here, if you want to put a
    /// switch base button."): a base's implicit lines (the game files' "+(20-30)% to Fire Resistance") as an item of that base would carry them, each read
    /// by the copy's own reader as UniqueMods reads a unique's, so each has its trade stat and its range.
    /// CLAUDE-CHOICE(switch-base-implicit-roll): each number is put at the same place in its range as the item's old implicit stood in its own (29 of
    /// 20-30 becomes 29 of 20-30), rounded to a whole number where the range is whole; at its low end when the old implicit's place is not known (no
    /// implicit, or no range) | IMPLIES: a Topaz Ring with a high lightning roll becomes a Ruby Ring with a high fire roll, not an average one.
    /// </summary>
    public static List<ItemMod> BaseImplicitMods(string itemClass, string baseName, string rarity, IReadOnlyList<string> lines, double? fraction, Engine e)
    {
        var wanted = lines.Where(l => l.Trim().Length > 0).ToList();
        if (wanted.Count == 0) return [];
        if (e.Stats is null || e.Names is null) return wanted.Select(l => new ItemMod { Kind = "implicit", Text = AsCopiedAt(l, fraction ?? 0) }).ToList();
        var parsed = wanted.Select(l => CopiedItemParser.ModsFromLines([AsCopiedAt(l, fraction ?? 0) + " (implicit)"])).ToList();
        var read = CopiedItemReader.ToTradeItem(new CopiedItem
        {
            ItemClass = PickOf(itemClass)?.Name ?? itemClass, Rarity = rarity, TypeLine = baseName, BaseType = baseName,
            Mods = parsed.Where(p => p.Count == 1).Select(p => p[0]).ToList(),
        }, e);
        var mods = new List<ItemMod>();
        for (int i = 0, k = 0; i < wanted.Count; i++)
            mods.Add(parsed[i].Count == 1 && k < read.Item.Mods.Count ? read.Item.Mods[k++] : new ItemMod { Kind = "implicit", Text = wanted[i] });
        return mods;
    }

    /// <summary>A line with ranges as the advanced copy writes it, each number at `fraction` (0 its low end, 1 its high end) of its range: "+(20-30)%" at
    /// 0.9 -> "+29(20-30)%"; whole where both ends are whole, else to one decimal.</summary>
    public static string AsCopiedAt(string line, double fraction) => UniqueRange().Replace(line, m =>
    {
        var low = double.Parse(m.Groups["low"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var high = double.Parse(m.Groups["high"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var at = low + Math.Clamp(fraction, 0, 1) * (high - low);
        var whole = !m.Groups["low"].Value.Contains('.') && !m.Groups["high"].Value.Contains('.');
        var number = whole ? Math.Round(at, MidpointRounding.AwayFromZero).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : Math.Round(at, 1, MidpointRounding.AwayFromZero).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return number + m.Value;
    });

    /// <summary>The lines UniqueMods made (F4, round 17's fix pass): the pricer's reasons say such a line left out of the search was "not ticked when
    /// made" rather than "unticked by you".</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ItemMod, object> MadeLines = new();

    static ItemMod Made(ItemMod mod)
    {
        MadeLines.AddOrUpdate(mod, true);
        return mod;
    }

    /// <summary>True for a line of a unique made in New item (UniqueMods), as it was made.</summary>
    public static bool IsMadeLine(ItemMod mod) => MadeLines.TryGetValue(mod, out _);

    /// <summary>A uniques.json line as the advanced copy writes a rolled one: each "(a-b)" range after its low end, "+(50-70)%" -> "+50(50-70)%"
    /// (high: after its larger end, "20(10-20)").</summary>
    public static string AsCopied(string line, bool high = false) => UniqueRange().Replace(line, m =>
    {
        string low = m.Groups["low"].Value, other = m.Groups["high"].Value;
        var larger = double.Parse(other, System.Globalization.CultureInfo.InvariantCulture) > double.Parse(low, System.Globalization.CultureInfo.InvariantCulture) ? other : low;
        return (high ? larger : low) + m.Value;
    });

    [GeneratedRegex(@"\((?<low>-?\d+(?:\.\d+)?)-(?<high>-?\d+(?:\.\d+)?)\)")]
    private static partial Regex UniqueRange();
}
