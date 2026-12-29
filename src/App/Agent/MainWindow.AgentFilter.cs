using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.App.Filter;
using PoE2PriceTool.Filters;
using static PoE2PriceTool.App.Agent.AgentTools;

namespace PoE2PriceTool.App;

/// <summary>
/// The agent's loot filter tools: which items show. Dillon 12-17 03:07 UTC: "I think the big thing too is being able to interact with you about editing filters as
/// the most part. Like, I'd love to describe to you what I'm doing. ... So like all sword, two-ended swords, like with a required level of 72 or higher, for
/// example, and be able to make the changes that way rather than having to hand make them, I think would help a lot." And 03:09: "can we build out a skill for
/// like editing filters and all of that? Maybe we can package it into the app as like an ability for the agent that's in there, like the Opus one."
/// The skill is a text of its own in the app's folder (skills/loot-filter/SKILL.md), read by the agent with how_to before it edits. The tools work the same
/// FilterEditor as the page, so what the agent does is on the page, undone by its Undo, and in the game only after a save. A bracket's look and the steps
/// (apply, undo, save) are in MainWindow.AgentFilterLook.cs.
/// </summary>
public partial class MainWindow
{
    void AddFilterTools(AgentToolRegistry r)
    {
        r.Add(HowToTool());
        r.Add(FilterStateTool());
        r.Add(FilterItemsTool());
        r.Add(FilterChangeTool());
        r.Add(FilterLookTool());
        r.Add(FilterBracketTool());
        r.Add(FilterSoundsTool());
        r.Add(FilterBordersTool());
        r.Add(FilterStepTool());
    }

    // ---- how_to: the skills that come with the app ----

    static string SkillsFolder => Path.Combine(AppContext.BaseDirectory, "skills");

    /// <summary>Every skill in the app's folder: its name, what its first lines say it is for, and its text.</summary>
    static List<(string Name, string About, string Text)> Skills()
    {
        var list = new List<(string, string, string)>();
        if (!Directory.Exists(SkillsFolder)) return list;
        foreach (var file in Directory.EnumerateFiles(SkillsFolder, "SKILL.md", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var text = File.ReadAllText(file).Replace("\r", "");
            var head = Regex.Match(text, @"\A---\n(.*?)\n---\n", RegexOptions.Singleline);
            string Line(string name) => Regex.Match(head.Groups[1].Value, $"^{name}:(.*)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            list.Add((Line("name") is { Length: > 0 } n ? n : Path.GetFileName(Path.GetDirectoryName(file)!), Line("description"), text[head.Length..].Trim()));
        }
        return list;
    }

    static AgentTool HowToTool()
    {
        var skills = Skills();
        return new AgentTool("how_to",
            "Reads one of the app's guides on how to do a kind of work well. Read it once per conversation, before that work: " +
            string.Join("; ", skills.Select(s => $"{s.Name} ({s.About})")) + ".",
            Schema(("topic", skills.Count == 0 ? "string" : "enum:" + string.Join('|', skills.Select(s => s.Name)), "The guide")),
            (args, _) =>
            {
                var topic = Str(args, "topic") ?? "";
                var found = Skills().FirstOrDefault(s => s.Name.Equals(topic, StringComparison.OrdinalIgnoreCase));
                return Task.FromResult(found.Text ?? throw new AgentToolException($"There is no guide \"{topic}\" (guides: {string.Join(", ", skills.Select(s => s.Name))})."));
            });
    }

    // ---- what they share ----

    /// <summary>The filter, opened when the page has not been looked at yet; `show` brings the page up, as a click on its tab does.</summary>
    async Task<FilterEditor> OpenFilterAsync(bool show)
    {
        if (show) AgentShowPage(FilterPage);
        await FilterPanel.OpenAsync();
        if (TheFilter is { Start: not null, Sim: not null, Items: not null } ed) return ed;
        throw new AgentToolException(TheFilter.Problem ?? "No loot filter is open.");
    }

    /// <summary>A tool on the window's thread; what the filter refuses is the tool's answer, not a failure of it.</summary>
    Task<string> OnFilter(Func<Task<string>> work, CancellationToken ct) => OnUi(async () =>
    {
        try { return await work(); }
        catch (FilterException ex) { throw new AgentToolException(ex.Message); }
    }, ct);

    double? FilterPrice(FilterItem i) => _e.Rates.ByName(i.Name)?.Ex;

    static double? Num(JsonObject args, string name) => args[name] is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d : v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null : null;

    /// <summary>The arguments that say which items.</summary>
    static readonly (string Name, string Type, string Description)[] WhichItems =
    [
        ("what", "string", "Item classes or kinds in words, several by commas: \"two-handed swords\", \"boots, gloves\", \"weapons\", \"currency\", \"essences\", \"omens\", \"uniques\""),
        ("name", "string", "Words in the item's name (\"annulment\", \"liquid\")"),
        ("names", "string[]", "Items by name (\"Divine Orb\", \"Khanda\"; a unique's name means its base)"),
        ("level_from", "integer", "Gear: the base's required level at least"),
        ("level_to", "integer", "Gear: the base's required level at most"),
        ("defence", "string", "Armour pieces with exactly these defences: \"armour\", \"evasion\", \"energy shield\", or two joined by \"+\""),
        ("price_from", "number", "Worth at least this by today's prices (loot, not gear)"),
        ("price_to", "number", "Worth at most this by today's prices (loot, not gear)"),
        ("price_in", "enum:exalted|chaos|divine", "The currency of price_from and price_to (exalted when left out)"),
    ];

    FilterFound FindFor(FilterEditor ed, JsonObject args, out FilterQuery query)
    {
        var unit = Str(args, "price_in") ?? "exalted";
        double? Ex(string name) => Num(args, name) is not { } v ? null : unit == "exalted" ? v : _e.ExPer(unit) is { } per && double.IsFinite(per) ? v * per
            : throw new AgentToolException($"The price of one {unit} is not known yet; give the price in exalted.");
        query = new FilterQuery
        {
            What = Str(args, "what"), Name = Str(args, "name"), Names = StrList(args, "names"), LevelFrom = Int(args, "level_from"), LevelTo = Int(args, "level_to"),
            Defence = Str(args, "defence"), PriceFrom = Ex("price_from"), PriceTo = Ex("price_to"),
        };
        if (query.Empty) throw new AgentToolException("Say which items: what, name, names, level_from, level_to, defence or a price.");
        var found = FilterFinder.Find(ed.Items!, query, FilterPrice);
        if (found.NotKnown.Count > 0)
            throw new AgentToolException($"Not known: {string.Join(", ", found.NotKnown.Select(n => $"\"{n}\""))}. \"what\" takes a class or kind (two-handed swords, boots, rings, " +
                                         "currency, omens, runes, waystones ...), \"names\" an item's name, \"name\" words in it.");
        // What can never fall is no answer to "which items", and no setting.
        return found with { Items = found.Items.Where(i => i.Drops).ToList() };
    }

    /// <summary>The rarities asked for, as the filter's words; none given: null.</summary>
    static List<string>? RaritiesOf(JsonObject args)
    {
        var said = StrList(args, "rarity").Select(r => r.Trim().ToLowerInvariant() switch
        {
            "normal" or "white" => "Normal", "magic" or "blue" => "Magic", "rare" or "yellow" => "Rare", "unique" => "Unique",
            var x => throw new AgentToolException($"rarity is normal, magic, rare or unique, not \"{x}\"."),
        }).Distinct().ToList();
        return said.Count == 0 ? null : said;
    }

    /// <summary>The items he named are uniques ("uniques", "Headhunter"): the setting is for the unique of that base.</summary>
    static bool MeansUniques(FilterItems items, FilterQuery q) => q.What?.Contains("unique", StringComparison.OrdinalIgnoreCase) == true
        || q.Names.Count > 0 && q.Names.All(n => !items.ByName.ContainsKey(n) && items.Uniques.Any(u => u.Value.Contains(n, StringComparer.OrdinalIgnoreCase)));

    /// <summary>The settings of an item that the rarities asked for are: gear has one per rarity; a tablet or relic one for its white, magic and rare ones and one for
    /// its unique; every other loot one.</summary>
    static IReadOnlyList<string?> SetFor(FilterItem item, IReadOnlyCollection<string>? only)
    {
        if (item.ByRarity) return item.RaritiesShown.Where(r => only == null || only.Contains(r)).ToArray();
        if (only?.Contains("Unique") != true || !item.Rarities.Contains('U')) return [null];
        return only.Count == 1 ? ["Unique"] : [null, "Unique"];
    }

    static string White(string? rarity) => rarity == "Normal" ? "white" : rarity?.ToLowerInvariant() ?? "shows";

    /// <summary>
    /// How a drop shows: where it lies with every bracket on (`placed`), and whether he hid that bracket. In words: "Good", "Great, up to area level 64",
    /// "Good, hidden with its bracket", or for the gear in the table "tier 5 and up", "not shown".
    /// </summary>
    static (FilterWhen When, bool Hidden, string Words) ShowsAs(IReadOnlyCollection<BracketOff> off, FilterSim placed, FilterItem item, string? rarity, FilterPlace place)
    {
        var w = FilterWhen.Of(placed, item, rarity, place);
        if (!w.Shows) return (w, false, w.Words);
        var hidden = BracketOff.Hides(off, item, rarity, place, w.Look);
        if (item.ByRarity && !item.ByBracket && rarity != "Unique") return (w, hidden, w.Words);
        var shelf = FilterShelves.Of(w.Look);
        return (w, hidden, (shelf == FilterShelf.New ? "the game's plain label (no rule of his filter names it)" : shelf.ToString()) + (w.Words == "always" ? "" : ", " + w.Words) + (hidden ? ", hidden with its bracket" : ""));
    }

    /// <summary>The drop shows as asked for now: "shown", "hidden", "new" or the bracket it lies in (hidden or not); null asks nothing.</summary>
    static bool ShowsSo((FilterWhen When, bool Hidden, string Words) s, string? showing) => showing switch
    {
        null => true, "shown" => s.When.Shows && !s.Hidden, "hidden" => !s.When.Shows || s.Hidden,
        _ => s.When.Shows && FilterShelves.Of(s.When.Look).ToString().Equals(showing, StringComparison.OrdinalIgnoreCase),
    };

    const string ShowingWords = "enum:shown|hidden|new|mirror|mythic|grand|jackpot|great|good|fine|small|quiet";

    static FilterPlace[] PlacesOf(JsonObject args) => Str(args, "place") switch
    {
        null or "maps" => [FilterPlace.Maps], "campaign" => [FilterPlace.Campaign], "both" => [FilterPlace.Maps, FilterPlace.Campaign],
        var x => throw new AgentToolException($"place is maps, campaign or both, not \"{x}\"."),
    };

    /// <summary>The finished filter's check in a line.</summary>
    static string CheckWords(FilterCheckResult? c) => c switch
    {
        null => "still checking",
        { Right: true } => $"built right: {c.Items} items dropped through it show as set",
        { Faults.Count: > 0 } => "NOT built right, the game would refuse it: " + string.Join("; ", c.Faults.Take(3)),
        _ => $"NOT built right, {c.MissCount} drops do not show as set: " + string.Join("; ", c.Misses.Take(3)) + (c.Failed.Count > 0 ? $". Only {string.Join(", ", c.Failed.Select(w => w.Item).Distinct())}: put back, the rest can be saved" : ""),
    };

    // ---- filter_state ----

    AgentTool FilterStateTool() => new("filter_state",
        "The loot filter he is editing: its name, the file it is made from, his other filters and the files a new one can be made from, what he set himself, the brackets he hid, " +
        "whether it is built right and saved, which filter the game uses, a change waiting for his yes, and what the Loot filter page shows.",
        Schema(),
        (_, ct) => OnFilter(async () =>
        {
            var ed = await OpenFilterAsync(show: false);
            var settings = ed.Plan.Wishes.GroupBy(w => (ed.Items!.ByName.GetValueOrDefault(w.Item)?.Class, w.Rarity, w.Place, w.Shelf, w.FromLevel, w.FromTier, w.Below, w.BelowFrom)).Select(g =>
            {
                var w = g.First();
                return (w.Rarity == null ? "" : White(w.Rarity) + " ") + $"{g.Key.Class} {(w.Place == FilterPlace.Maps ? "in maps" : "in the campaign")}: {(w.Shelf == FilterShelf.AsIs ? "shown" : w.Shelf)}"
                    + (w.FromLevel is { } l ? $" from item level {l}" : "") + (w.FromTier is { } t ? $" from tier {t}" : "")
                    // A base split in two by item level on the brackets view (FilterSplit): the lower half's bracket too.
                    + (w.IsSplit ? $", below item level {w.FromLevel} {FilterSplit.Words(w.Below!.Value)}" + (w.BelowFrom is { } f ? $" from item level {f}" : "") : "")
                    + $" ({g.Count()}: {string.Join(", ", g.Take(6).Select(x => x.Item))}{(g.Count() > 6 ? " ..." : "")})";
            }).ToList();
            var looks = ed.Plan.Styles.Select(s => $"{s.Shelf}, {FilterItem.KindName(s.Kind)}{(s.Rarity is null or "Unique" ? "" : ", " + White(s.Rarity))}: {FilterShelves.Words(ed.LookOf(s.Kind, s.Rarity, s.Shelf))}").ToArray();
            return Json(new
            {
                name = ed.Name, made_from = FilterEditor.Stem(ed.Source!.Name), strictness = ed.Start!.Header("TYPE"), version = ed.Start.Header("VERSION"),
                his_other_filters = ed.Mine().Where(m => !m.Open).Select(m => $"{m.Name} (from {m.From}, {m.Settings} settings{(m.InGame ? ", in the game" : m.SavedAt == null ? ", never saved" : "")})").ToArray(),
                files_for_a_new_one = ed.Sources().Select(s => FilterEditor.Stem(s.Name)).ToArray(),
                names_put_right = ed.Fixes.Count == 0 ? null : ed.Fixes.Select(f => f.Now == null ? $"{f.Was} taken out" : $"{f.Was} is now {f.Now}").ToArray(),
                set_by_him = settings.Take(40).ToArray(), more_settings = settings.Count > 40 ? settings.Count - 40 : (int?)null, brackets_changed = looks,
                hidden_brackets = ed.Plan.Off.GroupBy(o => (o.Kind, o.Class, o.Shelf, o.Place)).Select(g => $"{g.Key.Shelf} of {(g.Key.Class ?? FilterItem.KindName(g.Key.Kind)).ToLowerInvariant()}"
                    + (g.Key.Class == null || g.Count() == 3 ? "" : " (" + string.Join(", ", g.Select(o => White(o.Rarity))) + ")") + (g.Key.Place == FilterPlace.Maps ? " in maps" : " in the campaign")).ToArray(),
                last_changes = ed.Plan.Steps.TakeLast(5).Reverse().Select(s => s.Words).ToArray(),
                check = CheckWords(ed.Check), a_save_writes = ed.SaveName, last_saved = ed.Plan.SavedAt?.ToString("d MMM HH:mm", CultureInfo.InvariantCulture), changes_not_saved = ed.Unsaved,
                the_game_uses = ed.GameUsesName(), game_uses_this_one = ed.GameUsesOurs,
                waiting_for_his_yes = ed.Proposal?.Words, new_items_neversink_places = ed.FromUpstream().Count is > 0 and var n ? n : (int?)null,
                on_screen = ReferenceEquals(Pages.SelectedItem, FilterPage) ? FilterPanel.OnScreen() : AgentPageName(),
            });
        }, ct));

    // ---- filter_items ----

    AgentTool FilterItemsTool() => new("filter_items",
        "Finds items in his loot filter and says where each shows on the ground: the bracket of loot, uniques, wands, sceptres and staves, or for other gear from which tier or item level each rarity shows, " +
        "and why. Changes nothing.",
        Schema([.. WhichItems,
            ("rarity", "string[]", "Gear: only these (normal, magic, rare, unique); all when left out"),
            ("place", "enum:maps|campaign", "Where (maps when left out)"),
            ("showing", ShowingWords, "Only items that show so now (\"hidden\": not at all; \"new\": no rule of his filter names it)"),
            ("show_page", "boolean", "Also show them on the Loot filter page")]),
        (args, ct) => OnFilter(() => FilterItemsAsync(args, ct), ct));

    async Task<string> FilterItemsAsync(JsonObject args, CancellationToken ct)
    {
        var show = Bool(args, "show_page") == true;
        var ed = await OpenFilterAsync(show);
        var found = FindFor(ed, args, out var q);
        var place = PlacesOf(args)[0];
        var only = RaritiesOf(args) ?? (MeansUniques(ed.Items!, q) ? ["Unique"] : null);
        var (showing, shown, off) = (Str(args, "showing"), ed.Shown!, ed.Plan.Off.ToList());
        // The finished filter's answer for each, beside the window's thread: "every armour" is some thousand drops.
        var rows = await Task.Run(() =>
        {
            var placed = new FilterSim(shown);
            return found.Items.Select(i => (Item: i, Shows: SetFor(i, only)
                    .Select(r => (Rarity: r, As: ShowsAs(off, placed, i, r, place))).Where(x => ShowsSo(x.As, showing)).ToList()))
                .Where(x => x.Shows.Count > 0).ToList();
        }, ct);
        var classes = rows.Select(r => r.Item.Class).Distinct().Count();
        // CLAUDE-CHOICE(filter-items-40): the first 40 are listed, the rest counted | IMPLIES: a question about "all armour" is answered from the counts.
        var items = rows.Take(40).Select(x =>
        {
            var row = new JsonObject { ["name"] = x.Item.Name };
            if (x.Item.ByRarity) row["level"] = x.Item.DropLevel;
            if (x.Item.Grants.Length > 0) row["grants"] = x.Item.Grants;
            if (classes > 1) row["class"] = x.Item.Class;
            if (!x.Item.ByRarity && FilterPrice(x.Item) is { } ex) row["price"] = _e.Format(ex);
            foreach (var (rarity, shows) in x.Shows) row[White(rarity)] = shows.Words;
            if (x.Shows.Any(s => s.Rarity == "Unique") && ed.Items!.Uniques.GetValueOrDefault(x.Item.Name) is { Length: > 0 } u) row["uniques_on_it"] = string.Join(", ", u);
            if (rows.Count <= 4) row["why"] = string.Join(" ", x.Shows.Select(s => (s.Rarity == null ? "" : White(s.Rarity) + ": ") + FilterPanel.Why(x.Item, s.Rarity, place)));
            return row;
        }).ToArray();
        var counts = rows.SelectMany(x => x.Shows.Select(s => (s.Rarity == null ? "" : White(s.Rarity) + ": ") + s.As.Words))
            .GroupBy(x => x).OrderByDescending(g => g.Count()).Take(20).ToDictionary(g => g.Key, g => g.Count());
        if (show && rows.Count > 0) await ShowFound(rows.Select(r => r.Item).ToList(), q, only, place);
        return Json(new
        {
            found = rows.Count, place = place == FilterPlace.Maps ? "maps" : "campaign", items, not_listed = rows.Count > 40 ? rows.Count - 40 : (int?)null, how_many = rows.Count > 6 ? counts : null,
            without_a_price = found.NoPrice.Count > 0 ? $"{found.NoPrice.Count}: {string.Join(", ", found.NoPrice.Take(12))}" : null, unsaved_changes = ed.Unsaved,
        });
    }

    /// <summary>The page turned to what was found: one item picked, or the class and level of several.</summary>
    Task<string> ShowFound(IReadOnlyList<FilterItem> items, FilterQuery q, IReadOnlyCollection<string>? only, FilterPlace place)
    {
        var uniques = only is { Count: 1 } && only.First() == "Unique";
        var kind = uniques ? FilterKind.Uniques : items.GroupBy(i => i.Kind).MaxBy(g => g.Count())!.Key;
        var most = !uniques && items.First(i => i.Kind == kind).ByRarity ? items.Where(i => i.Kind == kind).GroupBy(i => i.Class).MaxBy(g => g.Count())!.ToList() : null;
        return FilterPanel.ShowForAgentAsync(kind, place, items.Count == 1 ? items[0].Name : null, most?[0].Class, most == null ? null : q.LevelFrom ?? Math.Min(65, most.Min(i => i.DropLevel)));
    }

    // ---- filter_change ----

    /// <summary>
    /// CLAUDE-CHOICE(filter-agent-asks): a change to one item is made at once; one to several is drawn on the page, before and after, and waits for his yes |
    /// IMPLIES: "hide the transmutes" is one step, "hide all white swords" two: he sees which swords first.
    /// CLAUDE-CHOICE(filter-agent-no-uniques): a change that names no rarity is for white, magic and rare; the unique of a base is changed only when he says
    /// unique or names it | IMPLIES: "hide all heavy belts" never hides a Headhunter.
    /// </summary>
    AgentTool FilterChangeTool()
    {
        var one = Schema([.. WhichItems,
            ("rarity", "string[]", "Gear, tablets and relics: normal, magic, rare, unique. Left out: normal, magic and rare, never unique"),
            ("place", "enum:maps|campaign|both", "Where it counts (maps when left out)"),
            ("showing", ShowingWords, "Only those that show so now: \"fine\" for what lies in Fine, \"shown\" to leave what is hidden hidden"),
            ("set", "enum:shown|hidden|mirror|mythic|grand|jackpot|great|good|fine|small|quiet|put_back", "Loot, uniques, wands, sceptres and staves: a bracket or hidden. Other gear: shown (with the look it has), hidden, or a " +
                "bracket to make it stand out. Mirror, mythic and grand are the louder brackets above jackpot, for loot and uniques only. put_back: as the filter it is made from has it"),
            ("from_tier", "integer", "Magic and rare gear in maps: shown from this unidentified tier (1 to 5), hidden below"),
            ("from_item_level", "integer", "White gear and flasks in maps: shown from this item level, hidden below"),
            ("below", "enum:hidden|as_is", "Below that tier or level: hidden (when left out), or left as it is")]);
        one["required"] = new JsonArray("set");
        var schema = Schema(("words", "string", "The whole change in a few plain words, for the page's title (\"Two-handed swords from level 72: rare from tier 5, white from item level 79\")"));
        ((JsonObject)schema["properties"]!)["changes"] = new JsonObject
        {
            ["type"] = "array", ["items"] = one,
            ["description"] = "Each change: which items, then what they are set to. Where two name the same item, the later one counts.",
        };
        schema["required"] = new JsonArray("words", "changes");
        return new AgentTool("filter_change",
            "Changes which items show in his loot filter. Several changes go in one call. One item is changed at once; more are drawn on the Loot filter page, before " +
            "and after, and wait for his yes (filter_step apply). Read how_to loot-filter first.",
            schema,
            (args, ct) => OnFilter(() => FilterChangeAsync(args), ct));
    }

    async Task<string> FilterChangeAsync(JsonObject args)
    {
        var words = Str(args, "words") ?? throw new AgentToolException("words says the change in a few words.");
        if (args["changes"] is not JsonArray { Count: > 0 } asked) throw new AgentToolException("changes is a list: which items, and what they are set to.");
        var ed = await OpenFilterAsync(show: true);
        var notes = new List<string>();
        var changes = new Dictionary<(string, string?, FilterPlace), FilterChange>();
        (IReadOnlyList<FilterItem> Items, FilterQuery Query, List<string>? Only)? last = null;
        foreach (var node in asked)
        {
            if (node is not JsonObject c) throw new AgentToolException("Each change is an object: which items, and set.");
            var found = FindFor(ed, c, out var q);
            if (found.NoPrice.Count > 0) notes.Add($"left out, no price known: {string.Join(", ", found.NoPrice.Take(15))}{(found.NoPrice.Count > 15 ? $" and {found.NoPrice.Count - 15} more" : "")}");
            if (found.Items.Count == 0) throw new AgentToolException($"No item fits {Bits(c)}. Nothing was changed.");
            var only = RaritiesOf(c) ?? (MeansUniques(ed.Items!, q) ? ["Unique"] : null);
            var showing = Str(c, "showing");
            foreach (var change in ChangesOf(ed, c, found.Items, only))
                if (showing == null || ShowsSo(ShowsAs(ed.Plan.Off, ed.Placed!, ed.Items!.ByName[change.Item], change.Rarity, change.Place), showing)) changes[change.Key] = change;
            last = (found.Items, q, only);
        }
        // What is set so already is no change.
        var real = changes.Values.Where(c => !Equals(ed.WishOf(c.Item, c.Rarity, c.Place), c.To)).ToList();
        if (real.Count == 0) return Json(new { changed = 0, note = "It is set so already; nothing to change." });

        // Both sides with every bracket on, as a proposal is made; a bracket he hid is said in words.
        var (before, n) = (ed.Placed!, real.Select(c => c.Item).Distinct().Count());
        await ShowFound(last!.Value.Items, last.Value.Query, last.Value.Only, real.All(c => c.Place == FilterPlace.Campaign) ? FilterPlace.Campaign : FilterPlace.Maps);
        FilterSim after;
        if (n == 1)
        {
            await ed.ApplyAsync(words, real);
            await ed.WaitAsync();
            after = ed.Placed!;
        }
        else after = (await ed.ProposeAsync(words, real)).After;
        // CLAUDE-CHOICE(filter-change-examples): 12 lines of before and after in the answer | IMPLIES: the agent says what changes without listing it all; the
        // page draws the first 60 items.
        var lines = real.Select(c =>
        {
            var item = ed.Items!.ByName[c.Item];
            return (Change: c, Was: ShowsAs(ed.Plan.Off, before, item, c.Rarity, c.Place).Words, Now: ShowsAs(ed.Plan.Off, after, item, c.Rarity, c.Place).Words);
        }).ToList();
        var differ = lines.Where(l => l.Was != l.Now).ToList();
        if (lines.Count > differ.Count) notes.Add($"{lines.Count - differ.Count} of the {lines.Count} settings show as they did before");
        var examples = differ.Take(12).Select(l => $"{(l.Change.Rarity == null ? "" : White(l.Change.Rarity) + " ")}{l.Change.Item}{(l.Change.Place == FilterPlace.Campaign ? " (campaign)" : "")}: {l.Was} -> {l.Now}").ToArray();
        var said = notes.Count > 0 ? notes.Distinct().ToArray() : null;
        return n == 1
            ? Json(new { changed = words, items = 1, before_and_after = examples, check = CheckWords(ed.Check), saved = false, notes = said, next = "Not in the game until he saves. Undo takes it back." })
            : Json(new
            {
                proposed = words, items = n, settings = real.Count, before_and_after = examples, not_listed = differ.Count > 12 ? differ.Count - 12 : (int?)null, notes = said,
                next = "Nothing is changed yet: the page shows it with Apply and Not now. Say in a sentence what it does and how many items, and ask. On his yes: filter_step apply.",
            });
    }

    /// <summary>The words of a change that found nothing, for the refusal.</summary>
    static string Bits(JsonObject c) => string.Join(", ", WhichItems.Where(w => c[w.Name] != null).Select(w => $"{w.Name} {c[w.Name]!.ToJsonString().Trim('"')}"));

    static IEnumerable<FilterChange> ChangesOf(FilterEditor ed, JsonObject c, IReadOnlyList<FilterItem> items, List<string>? only)
    {
        var set = Str(c, "set")?.ToLowerInvariant() ?? throw new AgentToolException("set is shown, hidden, a bracket (mirror, mythic, grand, jackpot, great, good, fine, small, quiet) or put_back.");
        var back = set == "put_back";
        var shelf = set is "shown" or "put_back" ? FilterShelf.AsIs
            : Enum.TryParse<FilterShelf>(set, true, out var s) && FilterShelves.All.Contains(s) ? s
            : throw new AgentToolException($"set is shown, hidden, mirror, mythic, grand, jackpot, great, good, fine, small, quiet or put_back, not \"{set}\".");
        // Round 139: the louder brackets are for loot and uniques (his "We don't do it for the gear ones").
        if (FilterShelves.IsLouder(shelf) && items.FirstOrDefault(i => i.Kind is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Flasks or FilterKind.Jewels) is { } gearItem
            && (only ?? ["Normal", "Magic", "Rare"]).Any(r => r != "Unique"))
            throw new AgentToolException($"{gearItem.Name} is gear: {set} is for loot and uniques only (rarity unique for a unique).");
        var (tier, level, hideBelow) = (Int(c, "from_tier"), Int(c, "from_item_level"), Str(c, "below") != "as_is");
        if (tier is < 1 or > 5) throw new AgentToolException("from_tier is 1 to 5.");
        if (level is < 1 or > 100) throw new AgentToolException("from_item_level is 1 to 100.");
        if (shelf == FilterShelf.Hidden && (tier ?? level) != null)
            throw new AgentToolException("Hidden takes no tier or item level: set shown with from_tier or from_item_level, and what is below is hidden.");
        var places = PlacesOf(c);
        if ((tier ?? level) != null && !places.Contains(FilterPlace.Maps))
            throw new AgentToolException("Tiers and item levels are set for maps. In the campaign a base is shown or hidden; level_from and level_to say which bases.");
        // A tier alone speaks of what falls with one.
        var rarities = only ?? (tier != null && level == null ? ["Magic", "Rare"] : ["Normal", "Magic", "Rare"]);
        if (tier != null && rarities.All(r => r is "Normal" or "Unique"))
            throw new AgentToolException("Only magic and rare gear falls with a tier; white gear is set from_item_level, a unique is shown or hidden.");
        if (!back && shelf == FilterShelf.AsIs && items.FirstOrDefault(i => !i.ByRarity) is { } loot)
            throw new AgentToolException($"{loot.Name} lies in a bracket: set one of mirror, mythic, grand, jackpot, great, good, fine, small, quiet, or hidden.");
        foreach (var item in items)
            foreach (var rarity in SetFor(item, rarities))
                foreach (var place in places)
                {
                    if (back)
                    {
                        if (ed.WishOf(item.Name, rarity, place) != null) yield return new FilterChange(item.Name, rarity, place, null);
                        continue;
                    }
                    var wish = new FilterWish(item.Name, rarity, place, shelf);
                    if (place == FilterPlace.Maps && rarity is "Normal" or "Magic" or "Rare")
                    {
                        // Magic and rare take the tier where one is given, everything else the item level.
                        if (tier != null && item.HasTiers && rarity != "Normal") wish = wish with { FromTier = tier, HideBelow = hideBelow };
                        else if (level != null) wish = wish with { FromLevel = level, HideBelow = hideBelow };
                    }
                    yield return new FilterChange(item.Name, rarity, place, wish);
                }
    }
}
