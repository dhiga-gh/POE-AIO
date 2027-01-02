using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PoE2PriceTool;
using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Live;
using PoE2PriceTool.Net;
using PoE2PriceTool.Pricing;

/// <summary>
/// query &lt;file&gt; [box=number ...] [--not] [--tick key] [--untick key] [--total pseudo id] [--untotal pseudo id] [--base|--anybase] [--rarity normal|magic|rare|any] [--ilvl number|own|off] [--pressed] [--asis|--normalized]: the trade query the price check page's "Search again"
/// would send first for an item copied in the game, saved to a file - with the "At least" boxes given as the site's filter names (dps, pdps, edps, ar,
/// ev, es; ItemPricer.FigureFilters), e.g. "ev=500"; --not turns on the "not" group of the other gold lines (T56); --tick / --untick a line's tick key
/// (a stat key, or a corruption's / augment's own id, "enchant.stat_..."), as the page's boxes do; --total ticks one of the page's pseudo rows ("pseudo.pseudo_total_elemental_resistance"), --untotal unticks one (T81 F3); --base / --anybase set the page's "This base only" box; --rarity sets its Normal / Magic / Rare switch; --ilvl its item level box (left out: as it starts). Prints the search's kind, what it says it compares,
/// each line's box (ticked or not) with its tick key, the "not" group, its JSON and what the Price monitor's "Searches for" and Item search would show for
/// it (SearchText, the site's lists the app keeps). Builds the query only: no trade search is sent.
/// query --fixture &lt;file&gt;: each check of a price check fixture (POE2PT_CHECK_FIXTURE's file: copiedText, measures, listings) graded as the listings
/// column grades it (ListingGrades.Grade) - each listing's group, its counts, its gold-star lines beside the item's (T54) and its silver-star count (T55).
/// Reads the file only: no trade search is sent. Each check's two prices (TwoPrices) come after its listings. A check's "tick": [tick keys] ticks its
/// lines as the page's boxes do (round 153).
/// query --log &lt;checks.jsonl&gt;: each logged check's listings as it graded them, priced again by TwoPrices beside the price it logged. Reads the file only.
/// query ... --stash-run: as a stash tabs' "Price check" run prices it, not one item asked about (PriceOptions.OneItem off).
/// query ... --sockets &lt;n&gt;: the item with n sockets set on the page, as its − / + and "+ Add socket" set them (the App's SetSockets: Sockets n,
/// TradeItem.SocketsSet on) - round 108.
/// query ... --shop: as the read of his shop prices a gear item (round 115, the App's ShopRunOptions): every line at its own roll, every figure and total
/// at 100% of it (PriceOptions.Percent). query ... --iron: with Greater Iron Runes (PriceOptions.IronRunes, the page's "Price with Greater Iron Runes").
/// query ... --or key1,key2[,key3...]: an OR group of those lines (round 154, PriceOptions.Or; tick keys as --tick takes them), ticked - searched as one count
/// group, any one of them; --or-off key1,key2 the same group with its box unticked (it sends nothing). Each is repeatable, one group each. A fixture check's
/// "or": [[tick keys], ...] are its ticked groups, "orOff": [[tick keys], ...] its unticked ones.
/// </summary>
static class QueryCommand
{
    public static int Run(string[] args, Engine e)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("query <file with a copied item text> [dps|pdps|edps|ar|ev|es=number ...] [--not] [--tick key] [--untick key] [--total pseudo id] [--untotal pseudo id] [--base|--anybase] [--rarity normal|magic|rare|any] [--asis|--normalized]"
                              + " | query --fixture <price check fixture json>");
            return 1;
        }
        if (args[0] == "--fixture") return args.Length > 1 ? Grade(args[1], e) : 1;
        if (args[0] == "--log") return args.Length > 1 ? Logged(args[1], e) : 1;
        if (!File.Exists(args[0])) { Console.WriteLine($"no file {args[0]}"); return 1; }
        if (CopiedItemParser.Parse(File.ReadAllText(args[0])) is not { } copied) { Console.WriteLine("not read as an item: no query"); return 1; }
        var item = CopiedItemReader.ToTradeItem(copied, e, e.Settings.Pricing.MergeIdenticalLines).Item;
        var boxes = new Dictionary<string, double?>(StringComparer.Ordinal);
        var add = new HashSet<string>(StringComparer.Ordinal);
        var remove = new HashSet<string>(StringComparer.Ordinal);
        var totals = new HashSet<string>(StringComparer.Ordinal);
        var totalsOff = new HashSet<string>(StringComparer.Ordinal);
        bool not = false, asIs = false, normalized = false, pressed = false, send = false, oneItem = true, iron = false;
        int? percent = null;
        bool? matchBase = null;
        string? rarity = null;
        bool? levelTicked = null;
        int? levelTyped = null;
        int? socketsSet = null;
        var or = new List<OrGroup>();
        var rest = args.Skip(1).ToList();
        for (var i = 0; i < rest.Count; i++)
        {
            var arg = rest[i];
            if (arg == "--not") { not = true; continue; }
            if (arg == "--asis") { asIs = true; continue; }
            if (arg == "--shop") { asIs = true; percent = 100; continue; } // round 115: as the read of his shop prices it
            if (arg == "--iron") { iron = true; continue; }
            if (arg == "--pressed") { pressed = true; continue; }
            if (arg == "--send") { send = true; continue; }
            if (arg == "--normalized") { normalized = true; continue; }
            if (arg == "--total" && i + 1 < rest.Count) { totals.Add(rest[++i]); continue; }
            if (arg == "--untotal" && i + 1 < rest.Count) { totalsOff.Add(rest[++i]); continue; }
            if (arg is "--base" or "--anybase") { matchBase = arg == "--base"; continue; }
            if (arg == "--rarity" && i + 1 < rest.Count && rest[i + 1] is "normal" or "magic" or "rare" or "any") { rarity = rest[++i]; continue; }
            if (arg == "--ilvl" && i + 1 < rest.Count)
            {
                var asked = rest[++i];
                if (asked is not ("own" or "off") && !int.TryParse(asked, out _)) { Console.WriteLine($"not an item level: {asked}"); return 1; }
                levelTicked = asked != "off";
                levelTyped = int.TryParse(asked, out var lv) ? lv : null;
                continue;
            }
            if (arg == "--stash-run") { oneItem = false; continue; } // as a stash tabs' run prices it (PriceOptions.OneItem off)
            if (arg == "--sockets" && i + 1 < rest.Count)
            {
                if (!int.TryParse(rest[++i], out var socketCount) || socketCount < 0) { Console.WriteLine($"not a socket count: {rest[i]}"); return 1; }
                socketsSet = socketCount;
                continue;
            }
            if (arg is "--tick" or "--untick" && i + 1 < rest.Count) { (arg == "--tick" ? add : remove).Add(rest[++i]); continue; }
            // Round 154: an OR group, as the page's "Make an OR group" and "Add to the OR group" make it (its box ticked, or --or-off unticked).
            // CLAUDE-CHOICE(or-off-switch): the unticked group is its own switch, --or-off (and a fixture's "orOff"), beside the brief's --or | IMPLIES: the
            // check of an unticked group that sends nothing needs no other syntax; --or alone is as the brief names it.
            if (arg is "--or" or "--or-off" && i + 1 < rest.Count)
            {
                var orKeys = rest[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
                if (orKeys.Count == 0) { Console.WriteLine($"no tick keys for {arg}"); return 1; }
                or.Add(new OrGroup(orKeys, arg == "--or"));
                continue;
            }
            var at = arg.IndexOf('=');
            var key = at > 0 ? arg[..at] : arg;
            if (ItemPricer.FigureFilters.All(f => f.Key != key)) { Console.WriteLine($"not a box: {arg} (dps, pdps, edps, ar, ev, es)"); return 1; }
            var value = at > 0 ? arg[(at + 1)..] : "";
            if (value.Length == 0) boxes[key] = null;
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0) boxes[key] = v;
            else { Console.WriteLine($"not a number of 0 or more: {arg}"); return 1; }
        }
        if (socketsSet is { } setTo)
        {
            // As the App's SetSockets copies the item (CopyItem: Sockets n, SocketsSet on); the Cli has no copy of its own, so the two init fields are set here.
            var socketsWere = item.Sockets;
            typeof(TradeItem).GetProperty(nameof(TradeItem.Sockets))!.SetValue(item, setTo);
            typeof(TradeItem).GetProperty(nameof(TradeItem.SocketsSet))!.SetValue(item, true);
            Console.WriteLine($"SOCKETS SET ON THE PAGE {socketsWere} -> {setTo}");
        }
        Console.WriteLine($"ITEM {item.DisplayName} | base {item.BaseType} | {item.Rarity} | corrupted {item.Corrupted} | dps {item.Dps:0.#} pdps {item.Pdps:0.#} edps {item.Edps:0.#} | ar {item.Armour} ev {item.Evasion} es {item.EnergyShield} | sockets {item.Sockets}, {item.BoundSockets} socket-bound, {item.OpenSockets} free");
        var ironNow = RuneAdjust.AsSite(item, true, true);
        Console.WriteLine($"WITH GREATER IRON RUNES ({RuneAdjust.IronRuneSockets(item)}: {RuneAdjust.IronSocketWords(item)}) pdps {ironNow.Pdps:0.#} | ar {ironNow.Armour:0.#} ev {ironNow.Evasion:0.#} es {ironNow.EnergyShield:0.#} | changes a figure: {RuneAdjust.IronRunesChange(item)}");
        Console.WriteLine("BOXES " + (boxes.Count == 0 ? "none" : string.Join(", ", boxes.Select(b => $"{b.Key}={(b.Value is { } n ? n.ToString(CultureInfo.InvariantCulture) : "empty")}"))));
        Console.WriteLine($"OPTIONS not other gold lines {(not ? "on" : "off")} | ticked {(add.Count == 0 ? "-" : string.Join(", ", add))} | unticked {(remove.Count == 0 ? "-" : string.Join(", ", remove))} | pseudo rows ticked {(totals.Count == 0 ? "-" : string.Join(", ", totals))}{(totalsOff.Count == 0 ? "" : $" | pseudo rows unticked {string.Join(", ", totalsOff)}")} | this base only {(matchBase is { } mb ? mb ? "ticked" : "unticked" : "as the catalogue says")} | rarity {rarity ?? "the item's own"} | price {(percent is { } pc ? $"the shop read: every number at {pc}%" : asIs ? "as is" : normalized ? "normalized" : "tier floor")}{(iron ? " | with Greater Iron Runes" : "")}");
        var o = PriceOptions.Default with
        {
            Figures = boxes.Count > 0 ? boxes : null, NotOtherGold = not, Add = add.Count > 0 ? add : null, Remove = remove.Count > 0 ? remove : null,
            AsIs = asIs, Normalized = normalized, Totals = totals.Count > 0 ? totals : null, TotalsOff = totalsOff.Count > 0 ? totalsOff : null, MatchBase = matchBase,
            Rarity = rarity, Pressed = pressed, OneItem = oneItem, Percent = percent, IronRunes = iron, Or = or.Count > 0 ? or : null,
        };
        foreach (var g in or) Console.WriteLine($"OR-GROUP {(g.Ticked ? "[x]" : "[ ]")} {string.Join(" | ", g.Keys)}");
        o = e.Pricer.WithLevel(item, o, levelTicked, levelTyped);
        Console.WriteLine($"ITEM LEVEL the item's {item.ItemLevel} | box {(levelTicked is { } lt ? lt ? "ticked" : "unticked" : "as it starts")} | asked {(o.MinItemLevel is { } ask ? ask + "+" : "none")}");
        var site = RuneAdjust.AsSite(item, e.Settings.IgnoreRunes);
        Console.WriteLine($"AS THE SITE COUNTS IT pdps {site.Pdps:0.#} edps {site.Edps:0.#} | ar {site.Armour:0.#} ev {site.Evasion:0.#} es {site.EnergyShield:0.#} | quality {item.Quality}%"
                          + (e.Pricer.BlockOf(item) is { } block ? $" | defences {block.Raised:0.#}% over the base + {block.Resistances:0.#}% resistances = {block.Score:0.#} (counts from {e.Settings.DefenceBlockFloor:0.#})" : ""));
        var (kind, query, what) = e.Pricer.PlannedQuery(item, o);
        var planned = e.Pricer.Planned(item, o);
        Console.WriteLine($"KIND {kind}");
        Console.WriteLine($"COMPARED {what}");
        // T82: each pseudo row the price check page shows (ItemPricer.TotalsOn), at the sum it reads and the lines that make it; its box as the page ticks
        // it (F1): a resistance row when the search asks it, another when he ticked it.
        var askedIds = planned.Measures.Select(m => m.Pseudo).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
        foreach (var t in e.Pricer.TotalsOn(item, o))
            Console.WriteLine($"PSEUDO-ROW {((t.Resistance ? askedIds.Contains(t.Id) : totals.Contains(t.Id)) ? "[x]" : "[ ]")} {t.Text.Replace("#", t.Sum.ToString("0.#", CultureInfo.InvariantCulture))}"
                              + $" | {t.Lines} line(s), {t.FromImplicit.ToString("0.#", CultureInfo.InvariantCulture)} from the implicit | {t.Id} | its lines' keys {string.Join(",", t.Keys)}{(t.Resistance ? " | a resistance total (T81)" : "")}");
        // Each line as the page draws its box: a box when it is an affix, a pseudo line, a corruption's or augment's (T58), a granted skill's (round 153,
        // NotableMatcher.IsOwnKindLine) or searched; ticked when searched.
        var keys = planned.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var mod in item.Mods)
        {
            var tick = NotableMatcher.TickKey(mod);
            var affix = mod.Kind is "explicit" or "fractured" or "desecrated" or "crafted";
            var hasBox = mod.StatId != null && (affix || mod.Kind == "pseudo" || NotableMatcher.IsOwnKindLine(mod) || (item.Rarity == "Unique" && mod.Kind == "implicit")
                                                || keys.Contains(tick));
            Console.WriteLine($"LINE {(hasBox ? keys.Contains(tick) ? "[x]" : "[ ]" : "   ")} {mod.Kind,-9} {mod.Text}  (key {(tick.Length > 0 ? tick : "-")})"
                              + (o.OrGroupOf(tick) is { } inOr ? $" | in OR group {or.IndexOf(inOr) + 1} ({(inOr.Ticked ? "ticked" : "unticked")})" : ""));
        }
        foreach (var m in planned.Measures)
        {
            Console.WriteLine($"MEASURE {m.Name} | keys {string.Join(",", m.Keys.Keys)} | figure {(m.Figure.Length > 0 ? m.Figure : "-")} | kind {(m.Kind.Length > 0 ? m.Kind : "-")}");
            foreach (var x in m.AnyOf ?? []) // round 154: an OR group's lines, each measured alone
                Console.WriteLine($"  MEASURE-OR {x.Name} | keys {string.Join(",", x.Keys.Keys)}{(x.Set is { } set ? $" | your number: the floor {set.ToString("0.#", CultureInfo.InvariantCulture)}" : "")}");
        }
        if (planned.Not is { } group)
        {
            Console.WriteLine($"NOT {group.Lines.Count} line(s), cap {ItemPricer.NotGroupCap}");
            foreach (var l in group.Lines)
                Console.WriteLine($"NOT-LINE {l.StatId} | {l.Text} | from T{l.Tier} | {(l.Max is { } most ? $"max {most.ToString("0.##", CultureInfo.InvariantCulture)}" : $"min {l.Min?.ToString("0.##", CultureInfo.InvariantCulture)}")}");
            foreach (var u in group.Unknown) Console.WriteLine($"NOT-UNKNOWN {u}");
            foreach (var c in group.Capped) Console.WriteLine($"NOT-CAPPED {c}");
        }
        Console.WriteLine(query is null ? "QUERY none (no trade search)" : "QUERY (not sent)\n" + query.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        // What the Price monitor's "Searches for" (and Item search's left pane) shows for this query - a search id is its query (SearchText).
        if (query?["query"] is JsonObject q)
            foreach (var line in SearchText.Lines(q, SearchText.Labels()))
                Console.WriteLine($"SEARCHES-FOR {(line.Heading ? "# " : "  ")}{line.Text}");
        // --send: the one real price check of this query (1 trade search and its listings), to see that the trade site takes it. No seller is printed.
        if (send && query is not null)
        {
            var r = e.Pricer.PriceAsync(item, default, null, o).GetAwaiter().GetResult();
            Console.WriteLine($"SENT {r.Kind} | accurate {e.Format(r.Ex)} | undercut {e.Format(r.Undercut)} {r.UndercutOf} | listed {r.Listed} | {r.Detail}");
            var groups = ListingGrades.Grade(r, item, e, o).ToDictionary(g => g.Listing.Id);
            foreach (var l in r.Listings)
                Console.WriteLine($"SENT-LISTING {(groups.TryGetValue(l.Id, out var g) ? $"{g.Group} {g.DpsChange:+0.#;-0.#;0}% | {e.Format(g.Ex)}" : "not graded")} | {l.Item.BaseType} | {string.Join(" | ", r.Measures.Select(m => $"{m.Name} {ListingGrades.Value(m, l.Item, e.Settings)?.ToString("0.#", CultureInfo.InvariantCulture) ?? "-"}"))}"
                                  + $" | runes {(l.Item.RuneLines.Any() ? string.Join("; ", l.Item.RuneLines.Select(x => x.Text)) : "none")}");
        }
        return 0;
    }

    /// <summary>query --log: the logged price checks priced again from their graded listings (TwoPrices.From). Prints no seller: the log holds none.</summary>
    static int Logged(string file, Engine e)
    {
        if (!File.Exists(file)) { Console.WriteLine($"no file {file}"); return 1; }
        foreach (var text in File.ReadLines(file))
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); } catch (JsonException) { continue; }
            using (doc)
            {
                var c = doc.RootElement;
                if (!c.TryGetProperty("listings", out var ls) || ls.ValueKind != JsonValueKind.Array || ls.GetArrayLength() == 0) continue;
                var graded = new List<ListingGrades.Graded>();
                var about = ListingGrades.About(e.Settings);
                foreach (var l in ls.EnumerateArray())
                {
                    var asked = J.Str(l, "price").Split(' ', 2);
                    var price = asked.Length == 2 && double.TryParse(asked[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) ? new Price(amount, asked[1], "") : null;
                    // The middle group's words changed in round 50; a group that is neither of the others is it.
                    var group = J.Str(l, "group") is ListingGrades.Worse or ListingGrades.Better ? J.Str(l, "group") : about;
                    graded.Add(new ListingGrades.Graded(new Listing { Price = price, Item = new TradeItem() }, J.Num(l, "ex"), [], 0, 0, 0, group));
                }
                var shown = c.GetProperty("result") is var r && r.TryGetProperty("normalized", out var n) && n.ValueKind == JsonValueKind.Object ? n
                    : r.TryGetProperty("floor", out var f) && f.ValueKind == JsonValueKind.Object ? f : r.GetProperty("asIs");
                var was = new PriceResult(J.Str(shown, "kind"), J.Num(shown, "ex"), J.Int(shown, "listed"), J.Str(shown, "detail"));
                var two = TwoPrices.From(was, graded, e);
                var words = two.Detail.IndexOf(" - compared", StringComparison.Ordinal) is var at and > 0 ? two.Detail[..at] : two.Detail;
                Console.WriteLine($"LOGGED {J.Str(c, "time")[..16]} | {J.Str(c.GetProperty("item"), "baseType")} | "
                                  + string.Join(" ", graded.OrderBy(g => g.Ex ?? 1e18).Select(g => $"{(g.Group == ListingGrades.Worse ? "worse" : g.Group == ListingGrades.Better ? "BETTER" : "good")}:{(g.Ex is { } ex ? e.Format(ex) : "?")}"))
                                  + $" | was {e.Format(was.Ex)} | accurate {e.Format(two.Ex)} | undercut {e.Format(two.Undercut)} ({two.UndercutOf}) | {words}");
            }
        }
        return 0;
    }

    /// <summary>query --fixture: each fixture check's listings graded (ListingGrades.Grade), with its measures as the fixture gives them.</summary>
    static int Grade(string file, Engine e)
    {
        if (!File.Exists(file)) { Console.WriteLine($"no file {file}"); return 1; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        foreach (var c in doc.RootElement.GetProperty("checks").EnumerateArray())
        {
            if (CopiedItemParser.Parse(c.GetProperty("copiedText").GetString() ?? "") is not { } copied) { Console.WriteLine("CHECK not read as an item"); continue; }
            var item = CopiedItemReader.ToTradeItem(copied, e, e.Settings.Pricing.MergeIdenticalLines).Item;
            var listings = new List<Listing>();
            if (c.TryGetProperty("listings", out var ls))
                foreach (var r in ls.EnumerateArray())
                    if (Listing.Parse(r) is { } listing)
                    {
                        NotableMatcher.AddSkillLines(listing.Item, e.Stats); // round 153: its granted skills as lines, as the price check's listings get them
                        listings.Add(listing);
                    }
            var measures = new List<Measure>();
            if (c.TryGetProperty("measures", out var ms))
                foreach (var m in ms.EnumerateArray())
                    measures.Add(new Measure(J.Str(m, "name"),
                        m.TryGetProperty("keys", out var k) ? k.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetDouble()) : new Dictionary<string, double>(),
                        J.Str(m, "figure"), Pseudo: J.Str(m, "pseudo"), Kind: J.Str(m, "kind")));
            var (cls, stars) = e.Pricer.StarsOn(item, PriceOptions.Default);
            Console.WriteLine($"CHECK {item.DisplayName} | class {cls ?? "-"} | gold {stars.Count(s => s.Value == "gold")} silver {stars.Count(s => s.Value == "silver")} | "
                              + string.Join("; ", stars.Select(s => $"{e.Stats.TextForKey(s.Key)}={s.Value}")));
            // Round 74: a check's "exact": [tick keys] are the lines he pressed Exact on (gold-tier-miss).
            var exact = c.TryGetProperty("exact", out var ex) ? ex.EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet(StringComparer.Ordinal) : null;
            // Round 153: a check's "tick": [tick keys] are the lines he ticked on its page ("skill.cast_on_minion_death"), as the query's --tick.
            var ticks = c.TryGetProperty("tick", out var tk) ? tk.EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet(StringComparer.Ordinal) : null;
            // Round 154: a check's "or": [[tick keys], ...] are its OR groups, ticked; "orOff": [[tick keys], ...] unticked ones - as the query's --or / --or-off.
            var orGroups = new List<OrGroup>();
            foreach (var (name, on) in new[] { ("or", true), ("orOff", false) })
                if (c.TryGetProperty(name, out var og) && og.ValueKind == JsonValueKind.Array)
                    foreach (var g in og.EnumerateArray())
                        orGroups.Add(new OrGroup(g.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList(), on));
            var asked = PriceOptions.Default with { OneItem = true, Normalized = true, Exact = exact, Add = ticks, Or = orGroups.Count > 0 ? orGroups : null };
            // Round 89: a check's "figureBoxes": {"pdps": 606, "dps": 667} are the At least boxes as his page holds them (null = emptied); with no
            // "measures" the measures are the pricer's own (Planned, nothing sent), so the boxes' numbers and bases are graded as his page grades them.
            if (c.TryGetProperty("figureBoxes", out var fb) && fb.ValueKind == JsonValueKind.Object)
                asked = asked with { Figures = fb.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ValueKind == JsonValueKind.Number ? x.Value.GetDouble() : (double?)null, StringComparer.Ordinal) };
            if (measures.Count == 0) measures = e.Pricer.Planned(item, asked).Measures.ToList();
            Console.WriteLine($"MEASURES {string.Join(" | ", measures.Select(m => $"{m.Name}{(m.Figure.Length > 0 ? $" [{m.Figure}{(m.Set is { } set ? $" box {set:0.#}" : "")}{(m.Basis.Length > 0 ? " " + m.Basis : "")}]" : "")}"))}");
            var result = new PriceResult("similar", null, listings.Count, "fixture") { Listings = listings, Measures = measures };
            var two = TwoPrices.Put(result, item, e, asked);
            Console.WriteLine($"TWO-PRICES accurate {e.Format(two.Ex)} | undercut {e.Format(two.Undercut)} ({two.UndercutOf}) | as good {two.AsGood} | {two.Detail}");
            foreach (var g in ListingGrades.Grade(result, item, e, asked))
            {
                Console.WriteLine($"LISTING {g.Listing.Id} | {g.Group} | {g.BetterCount} better · {g.AsGoodCount} as good · {g.WorseCount} worse | gold {g.GoldTheirs} (yours {g.GoldYours})"
                                  + $"{(g.BetterByGold ? " BETTER-BY-GOLD" : "")}{(g.DpsChange is { } change ? $" | DPS {change:+0.#;-0.#;0}%" : "")} | extra gold: {(g.ExtraGold.Count == 0 ? "-" : string.Join("; ", g.ExtraGold))}"
                                  + (g.BelowYourTier.Count > 0 ? " | BELOW YOUR TIER: " + string.Join("; ", g.BelowYourTier) : ""));
                foreach (var r in g.Rows)
                    Console.WriteLine($"  ROW {r.Measure.Name} | theirs {r.Theirs?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"} | yours {r.Yours?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"} | {r.Verdict}{(r.ByTier ? $" | by tier: T{r.TierTheirs} vs your T{r.TierYours}" : "")}"
                                      + (r.Via is { } via ? $" | judged on: {via.Name}" : "")); // round 154: an OR group's row, on the best of its lines
            }
        }
        return 0;
    }
}
