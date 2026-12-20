using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool;
using PoE2PriceTool.Data;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// new-item-check [--no-price]: the price check's New item list (NewItemChoice) as the dialog filters it, against the data folder's RePoE base list,
/// data/game/uniques.json and the trade site's cached item list. Round 14 (Dillon 12-07 06:2x UTC): "when you're trying to look for bases like jewelry,
/// there's no like quick things for jewelry. If I search spears show up here. And then again, it also doesn't support uniques ... So you can't search
/// for like a life sprig in here"; 06:5x UTC (T37): "weapons, offhands, jewelry, armor, other ... weapon, spear, unique".
/// Prints the round 13 search beside today's (the cause), then PASS / FAIL: a jewellery search has no weapons; each kind and quick pick gives only its
/// own classes; the Unique button; the uniques on each base the site lists them on; compound names and apostrophes; his words; the quick picks the site
/// lists nothing of; Lifesprig found; and (unless --no-price, which starts no engine) the made Lifesprig's price check plan is the "same unique" search
/// by its name and base - the query is built and printed, never sent. Round 17: T63's Runeforged button (off and on), and (with the engine) T64's
/// made uniques - every tile offered made with its preview's lines, unticked, Death's Harp's search with none and with one ticked. Exit 1 on any FAIL.
/// </summary>
static class NewItemCheck
{
    public static async Task<int> Run(string[] args)
    {
        var fails = 0;
        void Check(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}");
            if (!ok) fails++;
        }
        static string Classes(IEnumerable<string> classes) =>
            string.Join(", ", classes.GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));
        static string KindName(string itemClass) => NewItemChoice.KindOf(itemClass)?.Name ?? "";

        var bases = EquipmentBases.LoadGame().Concat(NewItemChoice.OtherBases()).ToList(); // as New item reads them (new-item-bases-1.0)
        if (bases.Count == 0)
        {
            Console.WriteLine("FAIL RePoE's base list is not in the data folder's cache (data/cache/repoe-base_items.min.json): nothing to check");
            return 1;
        }
        // new-item-check --weapons [<class>]: each weapon base's own numbers and marks as New item shows them (round 35), then nothing else.
        if (args is ["--weapons", ..])
        {
            var marks = WeaponMarks.Of(bases);
            foreach (var g in bases.Where(b => b.Weapon is not null && (args.Length < 2 || b.ItemClass.Equals(args[1], StringComparison.OrdinalIgnoreCase)))
                         .GroupBy(b => b.ItemClass))
            {
                Console.WriteLine($"{g.Key}: {g.Count()} bases, {g.Count(b => marks[b.Name].HighDamage)} high damage, {g.Count(b => marks[b.Name].LowSpeed)} slow, {g.Count(b => marks[b.Name].HighCrit)} high crit");
                if (args.Length < 2) continue;
                foreach (var b in g.OrderByDescending(b => b.RequiredLevel))
                {
                    var (w, m) = (b.Weapon!, marks[b.Name]);
                    Console.WriteLine(FormattableString.Invariant($"  {b.RequiredLevel,2} {b.Name,-32} {w.Min}-{w.Max} ({string.Join(", ", w.Damage.Select(d => $"{d.Kind} {d.Min}-{d.Max}"))}) crit {w.Crit:0.##}% speed {w.AttacksPerSecond:0.00} reload {w.ReloadMs / 1000.0:0.00} dps {w.Dps:0}")
                                      + (m.HighDamage ? " DAMAGE" : "") + (m.LowSpeed ? " SLOW" : "") + (m.HighCrit ? " CRIT" : "") + (m.MostDps ? " MOST-DPS" : ""));
                }
            }
            Console.WriteLine($"bases with no weapon numbers: {string.Join(", ", bases.Where(b => b.Weapon is null).GroupBy(b => b.ItemClass).Select(g => $"{g.Key} {g.Count()}"))}");
            return 0;
        }
        var file = NewItemChoice.ReadUniques();
        var tradeList = TradeItemList.FromCache();
        var uniques = NewItemChoice.Uniques(file, bases, tradeList);
        var ordered = BaseChoice.Order(bases);
        var all = NewItemChoice.ListOf(ordered, uniques);
        NewItemChoice.Index(all);
        Console.WriteLine($"LIST {ordered.Count} bases ({ordered.Count(b => NewItemChoice.OtherClasses.Contains(b.ItemClass))} of them Other), {uniques.Count} unique tiles of "
                          + $"{uniques.Select(u => u.Name).Distinct().Count()} names (uniques.json {file?.Uniques.Count ?? 0} rows); trade item list "
                          + (tradeList is null ? "not cached" : $"read {tradeList.ReadAt:u}"));
        List<NewItemChoice.Choice> Find(string words, NewItemChoice.Kind? kind = null, NewItemChoice.QuickPick? pick = null, bool uniquesOnly = false,
            bool runeforged = false) =>
            NewItemChoice.Filter(all, words, kind, pick, null, uniquesOnly, runeforged);
        NewItemChoice.Kind KindOf(string name) => NewItemChoice.Kinds.First(k => k.Name == name);

        // The cause: the round 13 search (a typed word anywhere in "name · class · required level") beside today's (NewItemChoice.Matches).
        static string OldLine(EquipmentBases.Base b) =>
            $"{b.Name}   ·   {b.ItemClass}   ·   {(b.RequiredLevel > 0 ? $"required level {b.RequiredLevel}" : "no required level")}";
        static bool Weapon(string itemClass) => KindName(itemClass) == "Weapons";
        List<EquipmentBases.Base>? oldRing = null;
        var offered = ordered.Where(b => !NewItemChoice.OtherClasses.Contains(b.ItemClass)).ToList(); // round 13's list
        foreach (var w in new[] { "ring", "rings", "jewellery", "jewelry", "amulet", "belt" })
        {
            var old = offered.Where(b => OldLine(b).Contains(w, StringComparison.OrdinalIgnoreCase)).ToList();
            if (w == "ring") oldRing = old;
            var now = Find(w);
            Console.WriteLine($"SEARCH \"{w}\": round 13 {old.Count} bases ({Classes(old.Select(b => b.ItemClass))})"
                              + (old.Any(b => Weapon(b.ItemClass)) ? $" - weapons: {string.Join(", ", old.Where(b => Weapon(b.ItemClass)).Select(b => $"{b.Name} ({b.ItemClass})"))}" : ""));
            Console.WriteLine($"    today {now.Count} ({Classes(now.Select(c => c.IsUnique ? c.ItemClass + " unique" : c.ItemClass))})");
            Check(now.All(c => !Weapon(c.ItemClass)), $"\"{w}\" finds no weapon");
            if (w is "rings" or "jewellery" or "jewelry")
                Check(now.Count > 0 && now.All(c => KindName(c.ItemClass) == "Jewellery"), $"\"{w}\" finds jewellery only ({now.Count})");
        }
        Check(oldRing?.Any(b => b.ItemClass == "Spear") == true,
            $"the cause reproduced: round 13's \"ring\" listed a spear ({string.Join(", ", oldRing?.Where(b => b.ItemClass == "Spear").Select(b => b.Name) ?? [])}) - the word inside \"Soaring\"");

        // Kinds (T37: "weapons, offhands, jewelry, armor, other"), each quick pick, the Unique button.
        Check(string.Join(", ", NewItemChoice.Kinds.Select(k => k.Name)) == "Weapons, Off-hands, Jewellery, Armour, Other", "the kinds in his order: "
              + string.Join(", ", NewItemChoice.Kinds.Select(k => k.Name)));
        Check(all.All(c => NewItemChoice.Kinds.Count(k => k.Holds(c.ItemClass)) == 1), "every base and unique is in exactly one kind");
        var uniqueClasses = (file?.Uniques ?? []).Select(u => u.Class).Where(c => c.Length > 0 && c != "Buckler").Distinct().ToList();
        Check(uniqueClasses.All(c => NewItemChoice.KindOf(c) is not null),
            $"every class of uniques.json (bucklers left out) is in a kind: {string.Join(", ", uniqueClasses.Where(c => NewItemChoice.KindOf(c) is null).DefaultIfEmpty("none missing"))}");
        foreach (var kind in NewItemChoice.Kinds)
        {
            // other-uniques-only: Other lists its uniques whatever the button; the rest their bases with the button off.
            var list = Find("", kind);
            var uniqueList = Find("", kind, null, true);
            Check(list.Count > 0 && list.All(c => kind.Holds(c.ItemClass) && c.IsUnique == kind.UniquesOnly) && uniqueList.Count > 0 && uniqueList.All(c => c.IsUnique && kind.Holds(c.ItemClass)),
                $"kind {kind.Name}: Unique off {list.Count} {(kind.UniquesOnly ? "uniques (its bases not offered)" : "bases")} ({Classes(list.Select(c => c.ItemClass))}); Unique on: {uniqueList.Count} uniques only");
            foreach (var pick in kind.Picks)
            {
                var picked = Find("", kind, pick);
                var pickedUniques = Find("", kind, pick, true);
                var listed = NewItemChoice.Listed(pick, all, tradeList);
                // Round 29: 1.0's game files have no base of the plain "Shield" class (1.0 splits shields into Tower Shields, Targes and Crest Shields);
                // RePoE's "Shields" stays for the 0.5 list and is not shown while it has nothing (new-item-pick-empty) - an empty pick that is not shown passes.
                if (picked.Count == 0 && pickedUniques.Count == 0 && !listed)
                {
                    Check(true, $"    {kind.Name} / {pick.Name}: no base or unique in this data - NOT SHOWN (new-item-pick-empty)");
                    continue;
                }
                Check(picked.Count > 0 && picked.All(c => c.ItemClass == pick.ItemClass && c.IsUnique == kind.UniquesOnly) && pickedUniques.All(c => c.ItemClass == pick.ItemClass && c.IsUnique),
                    $"    {kind.Name} / {pick.Name}: Unique off {picked.Count} {(kind.UniquesOnly ? "uniques" : "bases")}, Unique on {pickedUniques.Count} uniques, only {pick.ItemClass}"
                    + (listed ? "" : " - NOT SHOWN: the site's item list holds none of them (new-item-pick-unlisted)"));
            }
        }
        var spears = Find("", KindOf("Weapons"), KindOf("Weapons").Picks.First(p => p.Name == "Spears"), true);
        Check(spears.Count > 0 && spears.All(c => c is { IsUnique: true, ItemClass: "Spear" }), $"his \"weapon, spear, unique\": {spears.Count} unique spears, nothing else");
        var hidden = NewItemChoice.Kinds.SelectMany(k => k.Picks).Where(p => !NewItemChoice.Listed(p, all, tradeList))
            .Where(p => Find("", NewItemChoice.Kinds.First(k => k.Picks.Contains(p)), p).Count > 0).Select(p => p.Name).ToList(); // empty picks: above
        Check(tradeList is null || hidden.Count == 0 || hidden.SequenceEqual(["Traps"]), /* the site lists traps since 1.0 (T131) */ $"F8 quick picks not shown (the site's list has none of them): {string.Join(", ", hidden.DefaultIfEmpty("none"))}");
        Check(Find("", null, null).All(c => !c.IsUnique) && Find("", null, null, true).All(c => c.IsUnique), "nothing typed: the Unique button off lists no unique, on lists only uniques");
        Check(Find("spear", KindOf("Jewellery")).Count == 0, "Jewellery with \"spear\" typed lists nothing");

        // F1 + F2: one tile per (name, base) pair the site's item list holds, plain bases first, then the Runeforged / Runemastered twins.
        if (tradeList is not null)
        {
            var named = uniques.Where(u => tradeList.UniqueBasesOf(u.Name).Count > 0).ToList();
            var notOn = named.Where(u => !tradeList.HasUnique(u.Name, u.BaseName)).ToList();
            var fallback = uniques.Where(u => tradeList.UniqueBasesOf(u.Name).Count == 0).Select(u => u.Name).Distinct().ToList();
            Check(notOn.Count == 0, $"every offered (name, base) pair of a name the site lists is on its list ({named.Count} pairs; {notOn.Count} not: "
                                    + $"{string.Join(", ", notOn.Take(5).Select(u => $"{u.Name} on {u.BaseName}"))}); names the list does not hold, offered on uniques.json's base: "
                                    + $"{fallback.Count}{(fallback.Count > 0 ? " (" + string.Join(", ", fallback.Take(8)) + ")" : "")}");
            var pairs = uniques.Where(u => tradeList.UniqueBasesOf(u.Name).Count > 0)
                .Select(u => (u.Name, u.BaseName)).ToHashSet();
            var missing = uniques.Select(u => u.Name).Distinct().SelectMany(n => tradeList.UniqueBasesOf(n).Select(b => (n, b)))
                .Where(p => NewItemChoice.KindOf(EquipmentBases.ClassFor(p.b) ?? "") is not null && !pairs.Contains(p)).ToList();
            Check(missing.Count == 0, $"every pair the site lists (of a class New item offers) is offered ({missing.Count} not: {string.Join(", ", missing.Take(5).Select(p => $"{p.n} on {p.b}"))})");
            foreach (var name in new[] { "Prism Guardian", "Nebuloch", "Nightfall", "The Surrender", "Hand of Wisdom and Action", "Voll's Protector", "Seeing Stars" })
            {
                var tiles = uniques.Where(u => u.Name == name).Select(u => u.BaseName).ToList();
                var site = tradeList.UniqueBasesOf(name);
                var plainFirst = tiles.SkipWhile(b => !b.StartsWith("Rune", StringComparison.Ordinal)).All(b => b.StartsWith("Rune", StringComparison.Ordinal));
                Check(tiles.Count == site.Count && site.All(tiles.Contains) && plainFirst, $"{name}: tiles on {string.Join(" / ", tiles)} (the site: {string.Join(" / ", site)})");
            }
        }

        // F4: compound names; the "-ring" endings stay out.
        // CLAUDE-CHOICE(new-item-check-crossblade): round 29 - 1.0's bases have no Greatblade (a 0.5 name); Crossblade (Crossblade Spear) is a 1.0 compound "blade" name (Keyblade is a developer base, not_for_sale) |
        // IMPLIES: the check still proves a word inside a compound name is found.
        foreach (var (word, wanted) in new[] { ("hammer", "Greathammer"), ("hammer", "Forgehammer"), ("club", "Greatclub"), ("blade", "Crossblade"), ("crown", "Skycrown Tiara") })
        {
            var found = Find(word).Where(c => c.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            Check(found.Count > 0, $"\"{word}\" finds {wanted} ({found.Count}: {string.Join(", ", found.Take(3).Select(c => c.Name))})");
        }
        var ringNames = Find("ring").Where(c => new[] { "Soaring", "Dualstring", "Devouring", "Roaring", "Lumbering", "Offering" }
            .Any(x => c.Name.Contains(x, StringComparison.OrdinalIgnoreCase))).ToList();
        Check(ringNames.Count == 0, $"\"ring\" finds no Soaring, Dualstring, Devouring, Roaring, Lumbering or Offering name ({string.Join(", ", ringNames.Select(c => c.Name))})");

        // F5: apostrophes; F6: his words.
        foreach (var (words, name) in new[] { ("kaoms heart", "Kaom's Heart"), ("starkonjas head", "Starkonja's Head"), ("kaom's heart", "Kaom's Heart") })
        {
            var found = Find(words);
            Check(found.Any(c => c.Name == name) && found.All(c => c.Name == name), $"\"{words}\" finds {name} ({found.Count} tile{(found.Count == 1 ? "" : "s")})");
        }
        var apostrophe = uniques.Where(u => u.Name.Contains('\'')).Select(u => u.Name).Distinct().ToList();
        var byPlain = apostrophe.Count(n => Find(n.Replace("'", "")).Any(c => c.Name == n));
        Check(byPlain == apostrophe.Count, $"every unique with an apostrophe is found by its name typed without it: {byPlain} of {apostrophe.Count}");
        foreach (var (words, cls) in new[] { ("chest", "Body Armour"), ("chests", "Body Armour"), ("scepter", "Sceptre"), ("scepters", "Sceptre") })
        {
            var found = Find(words);
            Check(found.Count > 0 && found.All(c => c.ItemClass == cls), $"\"{words}\" finds {cls} only ({found.Count})");
        }

        // Lifesprig: found by its name (and his "life sprig") with the Unique button off, a unique on its base; in Weapons / Wands with it on.
        foreach (var words in new[] { "lifesprig", "life sprig", "Lifesprig Attuned" })
        {
            var found = Find(words);
            Check(found.Count == 1 && found[0] is { IsUnique: true, Name: "Lifesprig" },
                $"\"{words}\" finds {string.Join(", ", found.Select(c => $"{c.Name} ({(c.IsUnique ? "unique " : "")}{c.BaseName}, {c.ItemClass}, required level {c.RequiredLevel})"))}");
        }
        var wandsPick = KindOf("Weapons").Picks.First(p => p.ItemClass == "Wand");
        var wands = Find("", KindOf("Weapons"), wandsPick, true);
        Check(wands.Any(c => c is { IsUnique: true, Name: "Lifesprig" }), $"Weapons / Wands / Unique lists Lifesprig ({wands.Count} unique wands)");
        Check(Find("attuned wand").All(c => !c.IsUnique), "\"attuned wand\" (its base) lists the base, not Lifesprig, with Unique off");
        var lifesprig = all.FirstOrDefault(c => c is { IsUnique: true, Name: "Lifesprig" });
        if (lifesprig?.Unique is { } info)
            Console.WriteLine($"LIFESPRIG lines shown: {string.Join(" | ", NewItemChoice.UniqueLines(info).Select(l => (l.Implicit ? "(implicit) " : "") + l.Line))}");
        var jewels = Find("", KindOf("Other"), KindOf("Other").Picks.First(p => p.Name == "Jewels"));
        var jewelUniques = Find("", KindOf("Other"), KindOf("Other").Picks.First(p => p.Name == "Jewels"), true);
        Check(jewels.Count > 0 && jewels.All(c => c.IsUnique) && jewelUniques.Count == jewels.Count,
            $"N1 Other / Jewels lists uniques only, button off or on: {jewels.Count} ({string.Join(", ", jewels.Take(4).Select(c => c.Name))}); no jewel base offered");
        Check(Find("ruby").All(c => c.IsUnique || NewItemChoice.KindOf(c.ItemClass)?.Name != "Other"), "N1 \"ruby\" lists no Other base (the Ruby jewel base is not offered)");

        // N2: the site's Other uniques that uniques.json lacks (relics, tablets), on the site's bases, with no lines.
        var other = KindOf("Other");
        var relics = Find("", other, other.Picks.First(p => p.Name == "Relics"));
        var tablets = Find("", other, other.Picks.First(p => p.Name == "Tablets"));
        var burden = relics.FirstOrDefault(c => c.Name == "The Burden of Leadership");
        Check(burden is { BaseName: "Tapestry Relic" } && burden.Unique is { } bi && NewItemChoice.UniqueLines(bi).Count == 0,
            $"N2 The Burden of Leadership is offered on {burden?.BaseName ?? "nothing"}, with no lines; relics {relics.Count} ({string.Join(", ", relics.Take(3).Select(c => c.Name))})");
        Check(tablets.Count >= 10 && tablets.All(c => c.IsUnique), $"N2 Other / Tablets: {tablets.Count} unique tablets ({string.Join(", ", tablets.Take(3).Select(c => $"{c.Name} on {c.BaseName}"))})");

        // N4: unique names are never split; base names are.
        foreach (var (word, name) in new[] { ("hood", "Brotherhood"), ("trap", "Wondertrap"), ("hand", "Brynhand") })
        {
            var wrong = Find(word).Where(c => c.Name.Contains(name, StringComparison.OrdinalIgnoreCase) && !c.NameWords.Any(w => w.StartsWith(word, StringComparison.Ordinal))).ToList();
            Check(wrong.Count == 0, $"N4 \"{word}\" does not find {name} by a split of its name ({wrong.Count})");
        }
        Check(Find("bow").Any(c => c.ItemClass == "Crossbow") && Find("staff").Any(c => c.ItemClass == "Warstaff"),
            "N4 base names still split: \"bow\" finds Crossbows, \"staff\" Quarterstaves");

        // N5: the word "unique" typed lists the uniques as the button does.
        var typedUnique = Find("unique");
        Check(typedUnique.Count == Find("", null, null, true).Count && typedUnique.All(c => c.IsUnique), $"N5 \"unique\" typed lists the {typedUnique.Count} uniques, as the button does");
        Check(Find("unique", KindOf("Weapons"), KindOf("Weapons").Picks.First(p => p.Name == "Spears")).Count == spears.Count, "N5 Weapons / Spears with \"unique\" typed = with the button on");

        // T63 (Dillon 12-07 15:48 UTC: "a RuneForge button. So it only displays the RuneForge items when you click it"): off, no Runeforged or
        // Runemastered base or unique on one is listed; on, only those; the two lists split the bases and the uniques between them.
        var twinBases = all.Count(c => !c.IsUnique && NewItemChoice.IsRuneforged(c) && NewItemChoice.KindOf(c.ItemClass) is not { UniquesOnly: true });
        var twinUniques = all.Count(c => c.IsUnique && NewItemChoice.IsRuneforged(c));
        var offBases = Find("", null, null);
        var offUniques = Find("", null, null, true);
        var onBases = Find("", null, null, false, true);
        var onUniques = Find("", null, null, true, true);
        Check(offBases.Concat(offUniques).All(c => !NewItemChoice.IsRuneforged(c)) && offBases.Count > 0 && offUniques.Count > 0,
            $"T63 Runeforged off: {offBases.Count} bases, {offUniques.Count} uniques (Unique on), none on a Runeforged or Runemastered base");
        Check(onBases.Count > 0 && onBases.All(c => !c.IsUnique && NewItemChoice.IsRuneforged(c)) && onUniques.Count > 0 && onUniques.All(c => c.IsUnique && NewItemChoice.IsRuneforged(c)),
            $"T63 Runeforged on: {onBases.Count} bases ({onBases.Count(c => c.BaseName.StartsWith("Runeforged ", StringComparison.Ordinal))} Runeforged, "
            + $"{onBases.Count(c => c.BaseName.StartsWith("Runemastered ", StringComparison.Ordinal))} Runemastered: {string.Join(", ", onBases.Take(3).Select(c => c.Name))}); "
            + $"{onUniques.Count} uniques with Unique on ({string.Join(", ", onUniques.Take(3).Select(c => $"{c.Name} on {c.BaseName}"))})");
        var offeredBases = all.Count(c => !c.IsUnique && NewItemChoice.KindOf(c.ItemClass) is not { UniquesOnly: true });
        Check(onBases.Count == twinBases && onUniques.Count == twinUniques && offBases.Count + onBases.Count == offeredBases
              && offUniques.Count + onUniques.Count == uniques.Count,
            $"T63 off and on split the list: bases {offBases.Count} + {onBases.Count} = {offeredBases}, uniques {offUniques.Count} + {onUniques.Count} = {uniques.Count} tiles");
        foreach (var kind in NewItemChoice.Kinds.Where(k => !k.UniquesOnly))
        {
            var on = Find("", kind, null, false, true);
            var off = Find("", kind);
            Check(off.All(c => !NewItemChoice.IsRuneforged(c)) && on.All(c => NewItemChoice.IsRuneforged(c) && kind.Holds(c.ItemClass)),
                $"T63    {kind.Name}: Runeforged off {off.Count} bases, on {on.Count} ({Classes(on.Select(c => c.ItemClass))})");
        }
        var seeing = Find("seeing stars");
        var seeingOn = Find("seeing stars", null, null, false, true);
        Check(seeing.Count > 0 && seeing.All(c => !NewItemChoice.IsRuneforged(c)) && seeingOn.Count > 0 && seeingOn.All(NewItemChoice.IsRuneforged),
            $"T63 \"seeing stars\": off {string.Join(" / ", seeing.Select(c => c.BaseName))}; on {string.Join(" / ", seeingOn.Select(c => c.BaseName))} (one name, the doubles apart)");
        var typedTwin = Find("runeforged");
        var typedMastered = Find("runemastered");
        var forgedOn = onBases.Count(c => c.BaseName.StartsWith("Runeforged ", StringComparison.Ordinal));
        Check(typedTwin.Count == forgedOn && typedTwin.All(c => c.BaseName.StartsWith("Runeforged ", StringComparison.Ordinal))
              && typedMastered.Count == onBases.Count - forgedOn && typedMastered.All(c => c.BaseName.StartsWith("Runemastered ", StringComparison.Ordinal)),
            $"T63 \"runeforged\" typed lists the {typedTwin.Count} Runeforged bases and \"runemastered\" the {typedMastered.Count} Runemastered ones, as the button does with the word");

        // F6 (round 17's fix pass): a unique or base offered on Runeforged / Runemastered bases alone is found by its typed name with the button off.
        var plainNames = all.Where(c => !NewItemChoice.IsRuneforged(c)).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var twinOnlyUniques = uniques.Where(u => NewItemChoice.IsRuneforged(u) && !plainNames.Contains(u.Name)).Select(u => u.Name).Distinct().ToList();
        var twinOnlyBases = all.Where(c => !c.IsUnique && NewItemChoice.IsRuneforged(c) && NewItemChoice.KindOf(c.ItemClass) is not { UniquesOnly: true }
                                           && !plainNames.Contains(NewItemChoice.PlainName(c.BaseName))).ToList();
        var notFound = twinOnlyUniques.Where(n => !Find(n).Any(c => c.IsUnique && c.Name == n))
            .Concat(twinOnlyBases.Where(b => !Find(NewItemChoice.PlainName(b.Name)).Contains(b)).Select(b => b.Name)).ToList();
        Check(notFound.Count == 0, $"F6 on the Runeforged list only, found by their typed name with the button off: {twinOnlyUniques.Count} uniques "
                                   + $"({string.Join(", ", twinOnlyUniques.DefaultIfEmpty("none"))}), {twinOnlyBases.Count} bases "
                                   + $"({string.Join(", ", twinOnlyBases.Take(6).Select(b => b.Name).DefaultIfEmpty("none"))}); not found: {string.Join(", ", notFound.DefaultIfEmpty("none"))}");
        Check(Find("seeing stars").All(c => !NewItemChoice.IsRuneforged(c)), "F6 a unique with a plain tile still shows its plain tiles alone with the button off (\"seeing stars\")");
        // F9: the button only where turning it on lists something.
        var offeredWhere = NewItemChoice.Kinds.SelectMany(k => k.Picks.Select(p => (k, p)))
            .Select(x => (x.k, x.p, On: NewItemChoice.RuneforgedOffered(all, x.k, x.p, false), Lists: Find("", x.k, x.p, false, true).Count + Find("", x.k, x.p, true, true).Count)).ToList();
        Check(offeredWhere.All(x => x.On == (x.Lists > 0)) && !NewItemChoice.RuneforgedOffered(all, KindOf("Other"), null, false),
            $"F9 the Runeforged button is offered exactly where it lists something; not on: {string.Join(", ", offeredWhere.Where(x => !x.On).Select(x => $"{x.k.Name} / {x.p.Name}"))}");

        if (args.Contains("--no-price") || lifesprig is null) return fails == 0 ? 0 : 1;

        // The made Lifesprig priced as that unique: the price check's own plan (ItemPricer.PlannedQuery), with a made item's options (its item level
        // unticked) - built, never sent.
        Log.Line += line => { if (line.Contains(" WARN ")) Console.WriteLine(line); };
        var e = new Engine();
        await e.StartAsync(new Progress<string>(s => Console.WriteLine("  .. " + s)));
        var item = NewItemChoice.UniqueItem(lifesprig, 79);
        var o = new PriceOptions(false, new HashSet<string>(), new HashSet<string>(), null, Totals: new HashSet<string>(), MinItemLevel: null, AnyItemLevel: true);
        var (kind2, query, what) = e.Pricer.PlannedQuery(item, o);
        Console.WriteLine($"ITEM {item.Name} | type line {item.TypeLine} | base {item.BaseType} | {item.Rarity} (frame {item.FrameType}) | art {item.BaseArt}");
        Console.WriteLine($"KIND {kind2}; COMPARED {what}");
        Console.WriteLine(query is null ? "QUERY none" : "QUERY (not sent)\n" + query.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var q = query?["query"];
        Check(kind2 == "unique" && q?["name"]?.GetValue<string>() == "Lifesprig" && q?["type"]?.GetValue<string>() == "Attuned Wand",
            "the made Lifesprig is priced as that unique: the \"same unique\" search by its name and base");
        Check(item.BaseArt == lifesprig.Unique?.Art,"the made Lifesprig's picture is its own art (F7)");

        // Round 38 (Dillon 12-13 02:23 UTC: "this wont search i created a magic search adn tehn switched to normal and now it wont search"): a made
        // Ritual Dagger, item level 79, as his was - the plan without his press, with it (PriceOptions.Pressed), and with the line he added before
        // turning it Normal. Built, never sent.
        var plainDagger = new TradeItem { TypeLine = "Ritual Dagger", BaseType = "Ritual Dagger", Rarity = "Normal", FrameType = 0, ItemLevel = 79 };
        var phys = new ItemMod { Kind = "explicit", Text = "135% increased Physical Damage", StatId = "explicit.stat_1509134228", ByYou = true };
        string Json(System.Text.Json.Nodes.JsonNode? n) => n?.ToJsonString() ?? "";
        var (d0, _, w0) = e.Pricer.PlannedQuery(plainDagger, o);
        var (d1, dq1, w1) = e.Pricer.PlannedQuery(plainDagger, o with { Pressed = true });
        Console.WriteLine($"R38 plain Normal dagger: not pressed {d0} ({w0}); pressed {d1} ({w1})");
        Check(d0 == "skipped" && d1 == "similar" && w1.Contains("normal items only") && !w1.Contains("no line of it asked"),
            "round 38: a made Normal base with no line is not searched until pressed, then searched by its base, normal items only, with no \"no line asked\" words");
        var heldDagger = new TradeItem { TypeLine = "Ritual Dagger", BaseType = "Ritual Dagger", Rarity = "Normal", FrameType = 0, ItemLevel = 79, Mods = [phys] };
        var tickedPhys = o with { Add = new HashSet<string> { phys.StatKey } }; // his added line ticked, as the page ticks a line he adds
        var (d2, dq2, w2) = e.Pricer.PlannedQuery(heldDagger, tickedPhys with { Pressed = true });
        Console.WriteLine($"R38 Normal dagger keeping his added line, pressed: {d2} ({w2})");
        Check(ItemPricer.AsNormal(heldDagger, tickedPhys) && d2 == "similar" && w2.Contains("normal items only") && !Json(dq2).Contains("stat_1509134228"),
            "round 38: a made item turned Normal does not search the line he added (held, as on a rare searched as Normal)");
        var magicDagger = new TradeItem { TypeLine = "Ritual Dagger", BaseType = "Ritual Dagger", Rarity = "Magic", FrameType = 1, ItemLevel = 79, Mods = [phys] };
        var (d3, dq3, w3) = e.Pricer.PlannedQuery(magicDagger, tickedPhys);
        Console.WriteLine($"R38 the same dagger Magic: {d3} ({w3})");
        Check(!ItemPricer.AsNormal(magicDagger, tickedPhys) && d3 == "similar" && Json(dq3).Contains("stat_1509134228"), "round 38: the same dagger as Magic still searches his line");

        // Round 40 (Dillon 12-13 10:29 his time: "it keeps unselecting my mods when i press search why"): a pressed search keeps every ticked line.
        var noneListed = new PriceResult("similar", null, 0, "none listed (1 of yours left out)");
        Check(!ItemPricer.StepsDown(noneListed, 4, 0, pressed: true), "round 40: a pressed search with nothing listed drops no ticked line (pressed-keeps-lines)");
        Check(ItemPricer.StepsDown(noneListed, 4, 0, pressed: false) && ItemPricer.StepsDown(noneListed, 3, 1, pressed: false)
            && !ItemPricer.StepsDown(noneListed, 2, 2, pressed: false), "round 40: the first price on a copy still steps down, at most twice (drop-on-empty)");
        Check(!ItemPricer.StepsDown(noneListed with { Listed = 13 }, 4, 0, pressed: false) && !ItemPricer.StepsDown(noneListed with { Kind = "error" }, 4, 0, pressed: false)
            && !ItemPricer.StepsDown(noneListed, 1, 0, pressed: false), "round 40: no step-down with listings found, on an error, or on the last line");
        Console.WriteLine($"R40 a pressed search with nothing listed adds: {ItemPricer.NoneWithEveryTicked}");

        // Round 41 (Dillon 12-13 his time, the picker's "#% reduced Attribute Requirements" grayed "no trade stat" on a Khanda: "its in as increased
        // attribute requirement in trade" / "id rpefer to not have to fill the postive version"): a reduced line takes the site's increased stat.
        Check(PoE2PriceTool.GameFiles.GameModTexts.AsSite("15% reduced Attribute Requirements") == "-15% increased Attribute Requirements"
            && PoE2PriceTool.GameFiles.GameModTexts.AsSite("Players have 3% less Movement Speed") == "Players have -3% more Movement Speed"
            && PoE2PriceTool.GameFiles.GameModTexts.AsSite("+120 to Accuracy Rating") == "+120 to Accuracy Rating",
            "round 41: a reduced or less line reads as the site's increased or more line, its first number negated; any other line as it is");
        await PoE2PriceTool.GameFiles.GameMods.Start(e.Game, e.Stats);
        if (PoE2PriceTool.GameFiles.GameMods.Current is { } gm)
        {
            var khandaFamilies = gm.GroupsForBase("Khanda").SelectMany(g => g.Families).ToList();
            var attr = khandaFamilies.FirstOrDefault(f => f.Lines.Count == 1 && f.Lines[0].Shown.Contains("reduced Attribute Requirements", StringComparison.Ordinal));
            Console.WriteLine($"R41 Khanda families {khandaFamilies.Count}; reduced Attribute Requirements: " + (attr is null ? "not found"
                : $"{attr.Lines[0].StatId} shown '{attr.Lines[0].Shown}' site '{attr.Lines[0].TradeText}' negated {attr.Lines[0].Negated} note '{attr.Lines[0].Note}' tiers {string.Join(" | ", attr.Tiers.Select(t => $"T{t.Number} {t.Lines[0]}"))}"));
            Check(attr is { Lines: [{ StatId: "explicit.stat_3639275092", Negated: true, Note: "", Searchable: true }] } && attr.Lines[0].TradeText.Contains("increased"),
                "round 41: the Khanda's reduced Attribute Requirements is searchable by the site's increased stat, shown in the game's words");
            var stillGray = khandaFamilies.SelectMany(f => f.Lines).Where(l => !l.Searchable && (l.Shown.Contains(" reduced ") || l.Shown.Contains(" less "))).Select(l => l.Shown).Distinct().ToList();
            Console.WriteLine($"R41 Khanda reduced/less lines still with no trade stat: {stillGray.Count} {string.Join("; ", stillGray)}");
            if (attr is not null)
            {
                // The worst tier at its lowest roll, as the picker adds it (PickedMods): the site's text and number, its tier's range below 0.
                var worst = attr.Tiers.MaxBy(t => t.Number)!;
                var lineText = PoE2PriceTool.GameFiles.GameModTexts.AsSite(ModTiers.AtRoll(worst.Lines[0], true));
                var lo = -new ItemMod { Text = ModTiers.AtRoll(worst.Lines[0], true) }.Value;
                var hi = -new ItemMod { Text = ModTiers.AtRoll(worst.Lines[0], false) }.Value;
                var picked = new ItemMod { Kind = "explicit", Text = lineText, StatId = attr.Lines[0].StatId, ByYou = true, Tiers = [new ModTier(worst.Name, "S" + worst.Number, worst.Number, false, worst.Level, lo, hi)] };
                var khandaItem = new TradeItem { TypeLine = "Khanda", BaseType = "Khanda", Rarity = "Rare", FrameType = 2, ItemLevel = 79, Mods = [picked] };
                var (k41, q41, w41) = e.Pricer.PlannedQuery(khandaItem, o with { Add = new HashSet<string> { picked.StatKey }, Pressed = true });
                var filter = Json(q41);
                Console.WriteLine($"R41 picked '{lineText}' (range {lo} to {hi}): {k41} ({w41})");
                var filterAt = filter.IndexOf("stat_3639275092", StringComparison.Ordinal);
                Console.WriteLine("R41 its filter: " + (filterAt < 0 ? "none" : filter.Substring(filterAt, Math.Min(90, filter.Length - filterAt))));
                Check(lineText.StartsWith("-", StringComparison.Ordinal) && lineText.Contains("increased Attribute Requirements") && k41 == "similar"
                    && filterAt >= 0 && filter.Substring(filterAt, Math.Min(90, filter.Length - filterAt)).Contains("\"max\":-"),
                    "round 41: the picked reduced line is searched as the site's increased stat, at most its number below 0");
            }
        }
        else Check(false, "round 41: the game's modifier groups were read");

        // Round 41, the ring (Dillon 12-13: "if i do actually want that lighting res to be part of the search it can flip once but after that if the user
        // resets it it shoudl not"): a Topaz Ring's lightning line ticked - folded into its total first, searched as itself once he ticks it (ResOwn).
        var lightningLine = new ItemMod { Kind = "explicit", Text = "+35% to Lightning Resistance", StatId = "explicit.stat_1671376347", Tiers = [new ModTier("of the Lightning", "S3", 3, false, 1, 31, 35)] };
        var ringImplicit = new ItemMod { Kind = "implicit", Text = "+30% to Lightning Resistance", StatId = "implicit.stat_1671376347", Tiers = [new ModTier("", "", 0, false, null, 20, 30)] };
        var topaz = new TradeItem { TypeLine = "Topaz Ring", BaseType = "Topaz Ring", Rarity = "Rare", FrameType = 2, ItemLevel = 76, Mods = [ringImplicit, lightningLine] };
        var lightningKey = lightningLine.StatKey;
        var foldedRing = o with { Add = new HashSet<string> { lightningKey }, Pressed = true };
        var (rk1, rq1, _) = e.Pricer.PlannedQuery(topaz, foldedRing);
        var (rk2, rq2, rw2) = e.Pricer.PlannedQuery(topaz, foldedRing with { ResOwn = new HashSet<string> { lightningKey } });
        var (rk3, rq3, rw3) = e.Pricer.PlannedQuery(topaz, foldedRing with { ResOwn = new HashSet<string> { lightningKey }, Totals = new HashSet<string> { "pseudo.pseudo_total_elemental_resistance" } });
        // A total is the site's pseudo filter, in the "and" group with the lines (rounds 45b and 46 sent a "weight" group, which the site refuses: round 53).
        static IEnumerable<System.Text.Json.Nodes.JsonNode?> Groups(System.Text.Json.Nodes.JsonObject? q) =>
            (q?["query"]?["stats"] ?? q?["stats"]) as System.Text.Json.Nodes.JsonArray ?? [];
        static System.Text.Json.Nodes.JsonNode? WeightOf(System.Text.Json.Nodes.JsonObject? q) => Groups(q).FirstOrDefault(g => g?["type"]?.GetValue<string>() == "weight");
        static bool AndLine(System.Text.Json.Nodes.JsonObject? q, string id) => Groups(q).Any(g => g?["type"]?.GetValue<string>() == "and"
            && g["filters"] is System.Text.Json.Nodes.JsonArray f && f.Any(x => x?["id"]?.GetValue<string>() == id));
        bool HasTotal(System.Text.Json.Nodes.JsonObject? q) => WeightOf(q) is not null || Json(q).Contains("pseudo_total_elemental_resistance");
        Console.WriteLine($"R41 ring: folded {rk1} total {HasTotal(rq1)} line {AndLine(rq1, "explicit.stat_1671376347")}; his own line {rk2} ({rw2}); his own line and the total {rk3} ({rw3})");
        Check(HasTotal(rq1) && !AndLine(rq1, "explicit.stat_1671376347"),
            "round 41: a ticked resistance line folds into its total on the first price (fix pass 2, kept)");
        Check(AndLine(rq2, "explicit.stat_1671376347") && !HasTotal(rq2),
            "round 41: a resistance line he ticks after the fold is searched as itself and asks no total (res-line-own)");
        Check(AndLine(rq3, "explicit.stat_1671376347") && HasTotal(rq3),
            "round 41: his own resistance line beside the total he ticked: both searched");
        // Round 46 (Dillon 12-15, his Gloom Finger: "Query is too complex"): the ring's total is the site's pseudo filter in the "and" group - no rune can
        // sit in a ring (the Artificer's Orb: "a Martial Weapon, wand, staff or Armour"), so it counts none - and no weight group.
        Console.WriteLine($"R46 ring total: weight group {WeightOf(rq1) is not null}, pseudo filter in the and group {AndLine(rq1, "pseudo.pseudo_total_elemental_resistance")}");
        Check(WeightOf(rq1) is null && AndLine(rq1, "pseudo.pseudo_total_elemental_resistance"),
            "round 46: a ring's resistance total is the site's own pseudo filter (rings take no runes), no weight group");
        // Round 53 (Dillon 12-15, his Agony Road: "this is broken again"): the trade site refuses every weighted sum from a search that is not signed in
        // (15 of 15 in his check log), so an armour piece's total is the site's own filter too, and the app leaves out the listings that reach it only
        // with their runes (Dillon 12-14: "you are factoring in runes into res totals which i told you not to do").
        var fireLine = new ItemMod { Kind = "explicit", Text = "+29% to Fire Resistance", StatId = "explicit.stat_3372524247", Tiers = [new ModTier("of the Fire", "S4", 4, false, 1, 26, 30)] };
        var coldLine = new ItemMod { Kind = "explicit", Text = "+39% to Cold Resistance", StatId = "explicit.stat_4220027924", Tiers = [new ModTier("of the Cold", "S2", 2, false, 1, 36, 40)] };
        var coldRune = new ItemMod { Kind = "rune", Text = "+18% to Cold Resistance", StatId = "rune.stat_4220027924" };
        var allLine = new ItemMod { Kind = "explicit", Text = "+15% to all Elemental Resistances", StatId = e.Stats.ExplicitId("+#% to all Elemental Resistances") };
        TradeItem Helm(params ItemMod[] mods) => new() { TypeLine = "Paragon Greathelm", BaseType = "Paragon Greathelm", Rarity = "Rare", FrameType = 2, ItemLevel = 80, Armour = 900, Mods = [.. mods] };
        var totalOnly = o with { Totals = new HashSet<string> { "pseudo.pseudo_total_elemental_resistance" }, Pressed = true };
        var (hk, hq, hw) = e.Pricer.PlannedQuery(Helm(fireLine, coldLine), totalOnly);
        Console.WriteLine($"R53 helmet total ({hk}): weight group {WeightOf(hq) is not null}, pseudo filter {AndLine(hq, "pseudo.pseudo_total_elemental_resistance")}; {hw}");
        Check(WeightOf(hq) is null && AndLine(hq, "pseudo.pseudo_total_elemental_resistance") && hw.Contains("runes not counted"),
            "round 53: an armour piece's resistance total is the site's own filter, no weight group, its runes left to the app");
        var total = e.Pricer.Planned(Helm(fireLine, coldLine), totalOnly).Measures.Where(m => m.Pseudo == "pseudo.pseudo_total_elemental_resistance").Select(m => (m, 72.9)).ToList();
        bool Reaches(params ItemMod[] mods) => ItemPricer.ReachesOwn(Helm(mods), total, e.Settings);
        Console.WriteLine($"R53 own totals asked 72.9 ({total.Count} total): 68 + an 18 rune {Reaches(fireLine, coldLine, coldRune)}, 68 + 15 to all {Reaches(fireLine, coldLine, allLine)}, 68 {Reaches(fireLine, coldLine)}");
        Check(total.Count == 1 && !Reaches(fireLine, coldLine, coldRune) && Reaches(fireLine, coldLine, allLine) && !Reaches(fireLine, coldLine),
            "round 53: a listing of 68 that reaches 86 with its cold rune is left out (his Viper Corona); one of 113 on its own lines is kept");

        // Round 54 (Dillon 12-16: "I need a setting for price check that sets whether its instant buyout or in person"): each choice is the search's status
        // option; a settings.json without it asks what it asked before (Status); a word the site does not know is not sent.
        var sellersBefore = e.Settings.Pricing.CheckSellers;
        string? Asked(string? choice) { e.Settings.Pricing.CheckSellers = choice; return ItemPricer.SellersOf(e.Pricer.PlannedQuery(Helm(fireLine, coldLine), totalOnly).Query); }
        var (askedNone, askedBoth, askedBuyout, askedPerson, askedWrong) = (Asked(null), Asked("available"), Asked("securable"), Asked("onlineleague"), Asked("buyout"));
        e.Settings.Pricing.CheckSellers = sellersBefore;
        Console.WriteLine($"R54 sellers asked: not set {askedNone}, both {askedBoth}, instant buyout {askedBuyout}, in person {askedPerson}, a wrong word {askedWrong}");
        Check(askedNone == e.Settings.Pricing.Status && askedBoth == "available" && askedBuyout == "securable" && askedPerson == "onlineleague" && askedWrong == e.Settings.Pricing.Status,
            "round 54: the price check's sellers choice is the search's own sellers option");

        // Round 57 (Dillon 12-16 07:15: "Selected strength, but you've gone ahead and shown me strength and int gloves."; 07:17: "it's showing in-person buyouts,
        // but my settings say it should just be showing instant buyouts."): the attribute picked for "any" base is asked by what the item requires, by the
        // base and by its outcomes alike, and their sellers are the Sellers setting's.
        e.Settings.Pricing.CheckSellers = "securable";
        var strGloves = new PoE2PriceTool.Config.CraftingBase { Name = "check", ItemClass = "Gloves", Attributes = "Str", Rarity = "magic", MinItemLevel = 79 };
        var strCase = new PoE2PriceTool.Config.CraftOutcome { Case = "best", ItemClass = "Gloves", MinItemLevel = 79 };
        (string Sellers, string Needs) BaseAsks(PoE2PriceTool.Config.CraftingBase b)
        {
            var q = e.BaseTracker.BuildQueryAsync(b, CancellationToken.None).GetAwaiter().GetResult()["query"]!;
            return (q["status"]?["option"]?.GetValue<string>() ?? "", q["filters"]?["req_filters"]?["filters"]?.ToJsonString() ?? "none");
        }
        var asksStr = BaseAsks(strGloves);
        var asksCase = BaseAsks(PoE2PriceTool.Bases.BaseTracker.OutcomeSearch(strGloves, strCase));
        strGloves.Attributes = "Dex/Int";
        var asksPair = BaseAsks(strGloves);
        strCase.ItemClass = "Boots";
        var asksOther = BaseAsks(PoE2PriceTool.Bases.BaseTracker.OutcomeSearch(strGloves, strCase));
        strGloves.Attributes = null;
        var asksAny = BaseAsks(strGloves);
        e.Settings.Pricing.CheckSellers = sellersBefore;
        Console.WriteLine($"R57 any Str Gloves asks {asksStr.Sellers}, {asksStr.Needs}; its best case {asksCase.Needs}; Dex/Int {asksPair.Needs}; a case on Boots {asksOther.Needs}; no pick {asksAny.Needs}");
        Check(asksStr == ("securable", """{"str":{"min":1},"dex":{"max":0},"int":{"max":0}}""") && asksCase == asksStr
            && asksPair.Needs == """{"str":{"max":0},"dex":{"min":1},"int":{"min":1}}""" && asksOther.Needs == "none" && asksAny == ("securable", "none"),
            "round 57: the attribute picked and the Sellers setting are in a crafting base's search and its outcomes'");

        // Round 56 (Dillon 12-16: "We need a function for exact or higher on this. There's specific mods that the exact number that I put in there is where
        // all the value is. So if you're doing a range, it's going to be wrong."): a line or a total with Exact on asks its whole number, in every price; the
        // lines beside it keep their 90%. And a total with his own number ("the slider like we give in other things") asks from that number.
        double? Asks(TradeItem item, PriceOptions po, string id, string side = "min")
        {
            foreach (var g in Groups(e.Pricer.PlannedQuery(item, po).Query))
                foreach (var x in g?["filters"] as System.Text.Json.Nodes.JsonArray ?? [])
                    if (x?["id"]?.GetValue<string>() == id) return x["value"]?[side]?.GetValue<double>();
            return null;
        }
        static HashSet<string> Keys(params string[] k) => [.. k];
        const string lifeKey = "stat_3299347043", elemental = "pseudo.pseudo_total_elemental_resistance", lifeTotal = "pseudo.pseudo_total_life";
        var lifeLine = new ItemMod { Kind = "explicit", Text = "+195 to maximum Life", StatId = "explicit." + lifeKey, Tiers = [new ModTier("Vigorous", "P2", 2, true, 60, 190, 199)] };
        var armourLine = new ItemMod { Kind = "explicit", Text = "92% increased Armour", StatId = e.Stats.ExplicitId("#% increased Armour (Local)"), Tiers = [new ModTier("Strong", "P3", 3, true, 60, 80, 100)] };
        var reducedLine = new ItemMod { Kind = "explicit", Text = "-20% increased Attribute Requirements", StatId = "explicit.stat_3639275092", Tiers = [new ModTier("of the Worthy", "S4", 4, false, 1, -20, -18)] };
        var unique = new TradeItem { Name = "Headhunter", TypeLine = "Heavy Belt", BaseType = "Heavy Belt", Rarity = "Unique", FrameType = 3, ItemLevel = 80, Mods = [lifeLine,
            new ItemMod { Kind = "implicit", Text = "25% increased Stun Threshold", StatId = e.Stats.ExplicitId("#% increased Stun Threshold")?.Replace("explicit.", "implicit.") }] };
        var norm = o with { Pressed = true, Normalized = true, Add = Keys(lifeKey) };
        var (u90, uExact, uFloor) = (Asks(unique, norm, "explicit." + lifeKey), Asks(unique, norm with { Exact = Keys(lifeKey) }, "explicit." + lifeKey),
            Asks(unique, norm with { Normalized = false, Exact = Keys(lifeKey) }, "explicit." + lifeKey));
        Console.WriteLine($"R56 a unique's +195 life: normalized {u90}, exact {uExact}, exact in the tier-floor price {uFloor}; {e.Pricer.PlannedQuery(unique, norm with { Exact = Keys(lifeKey) }).What}");
        Check(u90 == 175.5 && uExact == 195 && uFloor == 195, "round 56: Exact on a unique's line asks its whole number or higher (175.5 -> 195)");
        var rare = Helm(lifeLine, armourLine, fireLine, coldLine, reducedLine);
        var rareOn = norm with { Add = Keys(lifeKey, armourLine.StatKey, reducedLine.StatKey) };
        var rareExact = rareOn with { Exact = Keys(lifeKey, reducedLine.StatKey) };
        Console.WriteLine($"R56 a rare helmet: life {Asks(rare, rareOn, "explicit." + lifeKey)} -> {Asks(rare, rareExact, "explicit." + lifeKey)}, armour beside it {Asks(rare, rareOn, armourLine.StatId!)} -> {Asks(rare, rareExact, armourLine.StatId!)}, "
            + $"-20% requirements at most {Asks(rare, rareOn, reducedLine.StatId!, "max")} -> {Asks(rare, rareExact, reducedLine.StatId!, "max")}, life in the tier-floor price {Asks(rare, rareOn with { Normalized = false }, "explicit." + lifeKey)} -> {Asks(rare, rareExact with { Normalized = false }, "explicit." + lifeKey)}");
        Check(Asks(rare, rareOn, "explicit." + lifeKey) == 175.5 && Asks(rare, rareExact, "explicit." + lifeKey) == 195 && Asks(rare, rareExact, armourLine.StatId!) is > 82 and < 83
            && Asks(rare, rareExact, reducedLine.StatId!, "max") == -20 && Asks(rare, rareExact with { Normalized = false }, "explicit." + lifeKey) == 195,
            "round 56: Exact on a rare's lines asks their whole numbers (a line below 0 at most its own), the line beside them stays at 90%");
        var ownFire = rareOn with { ResOwn = Keys(fireLine.StatKey), Exact = Keys(fireLine.StatKey) };
        Check(Asks(rare, ownFire, fireLine.StatId!) == 29, "round 56: Exact on a resistance line searched on its own asks its whole number");
        var resTotal = rareOn with { Totals = Keys(elemental) };
        var his100 = resTotal with { TotalValues = new Dictionary<string, double> { [elemental] = 100 } };
        var key100 = Keys("pseudo_total_elemental_resistance");
        Console.WriteLine($"R56 total elemental resistance of 68: {Asks(rare, resTotal, elemental)}, exact {Asks(rare, resTotal with { Exact = key100 }, elemental)}; set to 100 {Asks(rare, his100, elemental)}, exact {Asks(rare, his100 with { Exact = key100 }, elemental)}; "
            + $"{e.Pricer.PlannedQuery(rare, his100 with { Exact = key100 }).What}");
        Check(Asks(rare, resTotal, elemental) == 61.2 && Asks(rare, resTotal with { Exact = key100 }, elemental) == 68 && Asks(rare, his100, elemental) == 90
            && Asks(rare, his100 with { Exact = key100 }, elemental) == 100 && e.Pricer.Planned(rare, his100).Measures.Any(m => m.Pseudo == elemental && m.Set == 100),
            "round 56: a total asks 90% of its lines' sum or of his own number, and all of it with Exact; the listings are measured against his number");
        var lifeSet = norm with { Add = null, Totals = Keys(lifeTotal), TotalValues = new Dictionary<string, double> { [lifeTotal] = 150 } };
        var lifeOffer = e.Pricer.TotalsOn(rare, lifeSet).FirstOrDefault(x => x.Id == lifeTotal);
        Console.WriteLine($"R56 total life of 195 set to 150: asks {Asks(rare, lifeSet, lifeTotal)}, the life line beside it {Asks(rare, lifeSet, "explicit." + lifeKey)?.ToString() ?? "not asked"}; its row shows {lifeOffer?.Value} (its lines {lifeOffer?.Sum})");
        Check(Asks(rare, lifeSet, lifeTotal) == 135 && Asks(rare, lifeSet, "explicit." + lifeKey) is null && lifeOffer is { Value: 150, Sum: 195 },
            "round 56: a life total he set stands in for the life line");
        var termed = Helm(lifeLine, new ItemMod { Kind = "pseudo", Text = "+80% total to Chaos Resistance", StatId = "pseudo.pseudo_total_chaos_resistance", ByYou = true });
        var chaosExact = norm with { Exact = Keys("pseudo_total_chaos_resistance") };
        Check(Asks(termed, norm, "pseudo.pseudo_total_chaos_resistance") == 72 && Asks(termed, chaosExact, "pseudo.pseudo_total_chaos_resistance") == 80,
            "round 56: Exact on a pseudo line he added asks its whole number (72 -> 80)");
        // A unique's key lines (unique-lines.json) have their own share; Exact asks all of them alike.
        if (e.Uniques.Uniques.SelectMany(u => u.Lines.Select(l => (u.Name, l.Text))).FirstOrDefault(x => e.Stats.ExplicitId(x.Text) is not null) is { Name: { } keyName } keyLine)
        {
            var keyId = e.Stats.ExplicitId(keyLine.Text)!;
            var keyItem = new TradeItem { Name = keyName, TypeLine = keyName, BaseType = "Heavy Belt", Rarity = "Unique", FrameType = 3, ItemLevel = 80,
                Mods = [new ItemMod { Kind = "explicit", Text = keyLine.Text.Replace("#", "50"), StatId = keyId }] };
            var plainKey = norm with { Add = null };
            var keyStat = keyItem.Mods[0].StatKey;
            Console.WriteLine($"R56 {keyName}'s key line \"{keyLine.Text}\" at 50: {Asks(keyItem, plainKey, keyId)}, exact {Asks(keyItem, plainKey with { Exact = Keys(keyStat) }, keyId)}");
            Check(Asks(keyItem, plainKey with { Exact = Keys(keyStat) }, keyId) == 50 && Asks(keyItem, plainKey, keyId) < 50, "round 56: Exact on a unique's key line asks its whole number");
        }

        // T64 (Dillon 12-07 15:48 UTC: "if we know the lines that are going to be on the uniques, can we autofill them in here, just unchecked?"): every
        // unique tile offered, made as Make it makes it - its lines the preview's "ITS LINES" (count and text: each range read at its low end), each
        // with its trade stat and range where it has them, and none ticked once Make it has unticked its key lines (MainWindow.PriceCheckEdit.cs).
        var range = new Regex(@"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)");
        int madeTiles = 0, previewLines = 0, madeLines = 0, countOff = 0, same = 0, siteWords = 0, otherText = 0, withStat = 0, ranged = 0, rangeKept = 0,
            rangeShown = 0, rangeInText = 0, implicits = 0, tickedLeft = 0, keyLines = 0;
        var odd = new List<string>();
        var lost = new List<string>();
        foreach (var tile in uniques.Where(u => u.Unique is not null))
        {
            madeTiles++;
            var preview = NewItemChoice.UniqueLines(tile.Unique!);
            var (mods, _) = NewItemChoice.UniqueMods(tile, e);
            var made = NewItemChoice.UniqueItem(tile, 79, mods);
            previewLines += preview.Count;
            madeLines += mods.Count;
            if (mods.Count != preview.Count)
            {
                countOff++;
                if (odd.Count < 8) odd.Add($"{tile.Name} on {tile.BaseName}: {preview.Count} shown, {mods.Count} made");
                continue;
            }
            for (var i = 0; i < preview.Count; i++)
            {
                var (line, isImplicit) = preview[i];
                var mod = mods[i];
                if (isImplicit != (mod.Kind == "implicit") && odd.Count < 8) odd.Add($"{tile.Name}: \"{line}\" made as {mod.Kind}");
                if (isImplicit) implicits++;
                var want = range.Replace(line, "$1").Trim();
                if (mod.Text == want || mod.Text == line) same++;
                else if ((want.Contains(" reduced ") || want.Contains(" less ")) && (mod.Text.Contains(" increased ") || mod.Text.Contains(" more "))) siteWords++;
                else
                {
                    otherText++;
                    if (odd.Count < 8) odd.Add($"{tile.Name}: \"{line}\" made \"{mod.Text}\"");
                }
                if (mod.StatId != null) withStat++;
                var ranges = range.Matches(line).Count;
                if (ranges > 0) ranged++;
                if (ranges > 0 && mod.Tiers is [{ Min: not null, Max: not null }]) rangeKept++;
                else if (ranges > 0 && mod.StatId is null && mod.Tiers.Count == 0 && mod.Text == line) rangeInText++; // kept as its text alone ("Grants Skill: Level (1-20) ...")
                else if (ranges > 0 && lost.Count < 10) lost.Add($"{tile.Name}: \"{line}\" made \"{mod.Text}\" ({(mod.StatId is null ? "no stat" : "stat")}, {mod.Tiers.Count} tier(s))");
                // The page shows a range after the number on a line of one number (MainWindow.PriceCheck.cs RangedText, range-one-number).
                if (ranges == 1 && mod.Tiers is [{ Min: { } lo, Max: { } hi }] && lo != hi && mod.Values.Count == 1) rangeShown++;
            }
            var defaults = e.Pricer.Planned(made, o).Keys.ToHashSet();
            keyLines += defaults.Count;
            var unticked = o with { Remove = defaults };
            tickedLeft += e.Pricer.Planned(made, unticked).Keys.Count(k => mods.Any(m => m.StatKey == k));
        }
        Console.WriteLine($"T64 {madeTiles} unique tiles made: {previewLines} lines shown in the preview, {madeLines} made; {same} the same text, {siteWords} read as the site words "
                          + $"them (\"reduced\" as a negative \"increased\", as a copy's), {otherText} other; {withStat} with a trade stat; of {ranged} lines with a range, {rangeKept} keep it "
                          + $"(ModTier min-max), {rangeInText} kept as their text with the range in it and {rangeShown} show it after their number (one number, one range); {implicits} implicit lines; {keyLines} key lines Make it unticks"
                          + (odd.Count > 0 ? $"; odd: {string.Join("; ", odd)}" : ""));
        Check(madeTiles > 0 && countOff == 0 && otherText == 0 && madeLines == previewLines,
            $"T64 every unique tile offered ({madeTiles}) is made with the lines its preview shows: {madeLines} of {previewLines}, {countOff} tiles off, {otherText} lines of other text");
        Check(rangeKept + rangeInText == ranged, $"T64 every line with a range keeps it: {rangeKept} as its stat line's range, {rangeInText} in the text kept as it is, of {ranged}" + (lost.Count > 0 ? $"; not: {string.Join("; ", lost)}" : ""));
        Check(tickedLeft == 0, $"T64 once Make it unticks its key lines ({keyLines} in all), no made line is ticked ({tickedLeft} left)");
        // Death's Harp (his picture): its lines, unticked; one ticked is searched as a ticked line is - built, never sent.
        if (uniques.FirstOrDefault(u => u.Name == "Death's Harp") is { Unique: not null } harp)
        {
            var (harpMods, harpUnmatched) = NewItemChoice.UniqueMods(harp, e);
            var harpItem = NewItemChoice.UniqueItem(harp, 79, harpMods);
            Console.WriteLine($"DEATH'S HARP on {harp.BaseName}: preview {string.Join(" | ", NewItemChoice.UniqueLines(harp.Unique!).Select(l => (l.Implicit ? "(implicit) " : "") + l.Line))}");
            Console.WriteLine($"    made {string.Join(" | ", harpMods.Select(m => $"{(m.Kind == "implicit" ? "(implicit) " : "")}{m.Text} [{m.StatId ?? "no stat"}"
                                                                                + (m.Tiers is [{ Min: { } lo, Max: { } hi }] ? $", {lo}-{hi}]" : "]")))}; unmatched {harpUnmatched.Count}");
            var harpDefaults = e.Pricer.Planned(harpItem, o).Keys.ToHashSet();
            var harpUnticked = o with { Remove = harpDefaults };
            var (_, harpQuery, harpWhat) = e.Pricer.PlannedQuery(harpItem, harpUnticked);
            Check(harpQuery?["query"]?["stats"] is null && harpQuery?["query"]?["name"]?.GetValue<string>() == "Death's Harp",
                $"T64 Death's Harp made, its lines unticked: the same-unique search by name and base, no line ({harpWhat})");
            if (harpMods.FirstOrDefault(m => m.Kind == "explicit" && m.StatId != null && m.Text.Contains("Life", StringComparison.Ordinal)) is { } life)
            {
                var tickedOne = harpUnticked with { Add = new HashSet<string> { life.StatKey }, Remove = harpDefaults.Where(k => k != life.StatKey).ToHashSet() };
                var (_, lifeQuery, lifeWhat) = e.Pricer.PlannedQuery(harpItem, tickedOne);
                var ids = lifeQuery?["query"]?["stats"]?[0]?["filters"]?.AsArray().Select(f => f?["id"]?.GetValue<string>()).ToList() ?? [];
                Check(ids.Any(id => id?.EndsWith(life.StatKey, StringComparison.Ordinal) == true),
                    $"T64 Death's Harp with \"{life.Text}\" ticked searches it: {lifeWhat} (filters {string.Join(", ", ids)})");
            }
            else Check(false, "T64 Death's Harp has a Life line with a trade stat to tick");
            // The implicit lines: the page gives an implicit no box unless its search used it (MainWindow.PriceCheck.cs AddLine), and the pricer counts affix
            // lines alone (ItemPricer.Counts) - printed, not judged: both are outside this part's files.
            int implicitAlone = 0, implicitSearched = 0;
            foreach (var tile in uniques.Where(u => u.Unique is not null))
            {
                var (tileMods, _) = NewItemChoice.UniqueMods(tile, e);
                var tileItem = NewItemChoice.UniqueItem(tile, 79, tileMods);
                foreach (var imp in tileMods.Where(m => m.Kind == "implicit" && m.StatId != null && !tileMods.Any(x => x.Kind != "implicit" && x.StatKey == m.StatKey)))
                {
                    implicitAlone++;
                    var withImplicit = o with { Add = new HashSet<string> { imp.StatKey } };
                    if (e.Pricer.Planned(tileItem, withImplicit).Keys.Contains(imp.StatKey)) implicitSearched++;
                }
            }
            // F1 (round 17's fix pass): a "reduced" line read as the site's negative "increased" starts at its largest reduction, so ticked it finds every roll.
            var reducedTile = uniques.Where(u => u.Unique is not null).Select(u => (Tile: u, Made: NewItemChoice.UniqueMods(u, e).Mods))
                .Select(x => (x.Tile, x.Made, Line: x.Made.Select((m, i) => (m, i)).FirstOrDefault(y => y.m.StatId != null && y.m.Value < 0
                    && NewItemChoice.UniqueLines(x.Tile.Unique!)[y.i].Line is var pl && (pl.Contains(" reduced ") || pl.Contains(" less ")) && range.IsMatch(pl))))
                .FirstOrDefault(x => x.Line.m is not null);
            var negatedLines = uniques.Where(u => u.Unique is not null).Sum(u => NewItemChoice.UniqueMods(u, e).Mods.Count(m => m.StatId != null && m.Value < 0 && m.Tiers is [{ Min: > 0 }]));
            if (reducedTile.Line.m is { } reduced)
            {
                var tileItem = NewItemChoice.UniqueItem(reducedTile.Tile, 79, reducedTile.Made);
                var preview = NewItemChoice.UniqueLines(reducedTile.Tile.Unique!)[reducedTile.Line.i].Line;
                var worst = -(reduced.Tiers[0].Max ?? 0);
                var defaultsHere = e.Pricer.Planned(tileItem, o).Keys.ToHashSet();
                foreach (var (label, run) in new[] { ("tier floor", o), ("normalized", o with { Normalized = true }), ("as is", o with { AsIs = true }) })
                {
                    var ticked = run with { Add = new HashSet<string> { reduced.StatKey }, Remove = defaultsHere.Where(k => k != reduced.StatKey).ToHashSet() };
                    var (_, rq, rwhat) = e.Pricer.PlannedQuery(tileItem, ticked);
                    var filter = rq?["query"]?["stats"]?[0]?["filters"]?.AsArray().FirstOrDefault(x => x?["id"]?.GetValue<string>()?.EndsWith(reduced.StatKey, StringComparison.Ordinal) == true);
                    var min = filter?["value"]?["min"]?.GetValue<double>();
                    var line = $"F1 {reducedTile.Tile.Name}'s \"{preview}\" made \"{reduced.Text}\" (range {reduced.Tiers[0].Min}-{reduced.Tiers[0].Max}), ticked, {label} search: {rwhat}; "
                               + $"query {filter?.ToJsonString() ?? "no filter"} - every roll ({worst} to {-(reduced.Tiers[0].Min ?? 0)}) at least {min?.ToString() ?? "?"}";
                    if (label == "normalized") Console.WriteLine($"{line} - OPEN: the normalized floor is ItemPricer's comparison (another coder's), {(min <= worst ? "every roll found" : "the largest reductions missed")}");
                    else Check(min is { } m0 && m0 <= worst, line);
                }
            }
            else Check(false, "F1 a made unique has a ranged \"reduced\" line read as a negative \"increased\"");
            Console.WriteLine($"F1 made lines read negative from a positive range (each now starts at its largest reduction): {negatedLines}");
            // F1's key line: a unique-lines.json line of a negative value widens downward (UniqueLineFilters), checked on the check copy's Candlemaker entry.
            if (uniques.FirstOrDefault(u => u.Name == "Candlemaker") is { Unique: not null } candle
                && NewItemChoice.UniqueMods(candle, e).Mods is var candleMods && candleMods.FirstOrDefault(m => m.StatId != null && m.Value < 0) is { } cold)
            {
                var candleItem = NewItemChoice.UniqueItem(candle, 79, candleMods);
                var (_, kq, kwhat) = e.Pricer.PlannedQuery(candleItem, o);
                var kf = kq?["query"]?["stats"]?[0]?["filters"]?.AsArray().FirstOrDefault(x => x?["id"]?.GetValue<string>()?.EndsWith(cold.StatKey, StringComparison.Ordinal) == true);
                var kmin = kf?["value"]?["min"]?.GetValue<double>();
                Check(kmin is { } km && km <= cold.Value, $"F1 Candlemaker's key line \"{cold.Text}\" ticked back on (unique-lines.json): {kwhat}; query {kf?.ToJsonString() ?? "no filter"} - "
                                                          + $"at least {kmin?.ToString() ?? "?"}, at or below its value {cold.Value} (widened downward)");
                var report = e.Pricer.Report(candleItem, o with { Remove = new HashSet<string> { cold.StatKey } }, new PriceResult("unique", null, 0, "not searched") { Used = [] });
                var reason = report.FirstOrDefault(l => l.StatKey == cold.StatKey)?.Why;
                Check(reason?.StartsWith("not ticked when made", StringComparison.Ordinal) == true, $"F4 a made unique's key line Make it unticked reads \"{reason}\"");
            }
            else Check(false, "F1 Candlemaker is offered with a negative line");
            Console.WriteLine($"T64 OPEN implicit lines with a trade stat no other line of theirs has: {implicitAlone}; ticked, searched: {implicitSearched} (the page shows them with no box)");
        }
        else Check(false, "T64 Death's Harp is offered");
        return fails == 0 ? 0 : 1;
    }
}
