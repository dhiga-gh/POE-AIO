using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using PoE2PriceTool.App.Agent;
using PoE2PriceTool.App.Filter;
using PoE2PriceTool.Filters;
using static PoE2PriceTool.App.Agent.AgentTools;

namespace PoE2PriceTool.App;

/// <summary>
/// The agent's loot filter tools: how a bracket looks and sounds (Dillon 12-17 03:42 UTC: "being able to configure the sound that happens for the brackets too is
/// important, as well as how they look is very important"), and the steps of a change - apply, undo, save.
/// </summary>
public partial class MainWindow
{
    static readonly (string Word, FilterKind Kind)[] FilterKinds =
    [
        ("currency", FilterKind.Currency), ("essences", FilterKind.Essences), ("catalysts", FilterKind.Catalysts), ("omens", FilterKind.Omens), ("runes", FilterKind.Runes),
        ("uncut_gems", FilterKind.UncutGems), ("lineage_gems", FilterKind.LineageGems), ("waystones", FilterKind.Waystones), ("keys", FilterKind.Keys), ("weapons", FilterKind.Weapons),
        ("armour", FilterKind.Armour), ("jewellery", FilterKind.Jewellery), ("flasks", FilterKind.Flasks), ("jewels", FilterKind.Jewels), ("uniques", FilterKind.Uniques),
    ];

    AgentTool FilterLookTool() => new("filter_look",
        "How a bracket of his loot filter looks and sounds: read it, or change it (made at once, undone by filter_step undo). It is for the whole bracket of one kind of " +
        "loot; one item is moved to another bracket with filter_change instead. Give only what changes; with none of them it answers the look as it is.",
        Schema(("kind", "enum:" + string.Join('|', FilterKinds.Select(k => k.Word)), "The kind of loot"),
            ("bracket", "enum:mirror|mythic|grand|jackpot|great|good|fine|small|quiet", "The bracket (mirror, mythic and grand: the louder ones above jackpot, loot and uniques only)"),
            ("rarity", "enum:normal|magic|rare", "Gear only: the rarity (normal when left out)"),
            ("every_kind", "boolean", "The same change for this bracket of every kind of loot (not gear, not uniques)"),
            ("sound", "string", "The game's sound \"1\" to \"16\", one of the game's ten voices by what it says (\"voice Divine Orb\"), one of FilterBlade's sounds by its voice and name (\"Maven, Divine\", " +
                "\"FilterBlade, Very valuable\"), the name of a sound file in his filter folder, or \"none\". filter_sounds lists them"),
            ("loudness", "integer", "The sound's loudness in percent, 0 to 100"),
            ("size", "integer", "The label's size, 18 to 45 (the game's own is 32)"),
            ("text", "string", "The text's colour: \"#RRGGBB\" or a colour's name"),
            ("border", "string", "The border's colour"),
            ("background", "string", "The background's colour"),
            ("beam", "enum:none|" + string.Join('|', FilterStyles.Colours.Select(c => c.ToLowerInvariant())), "The light beam on the drop"),
            ("beam_only_as_it_falls", "boolean", "The beam flashes once instead of standing"),
            ("icon", "string", "The icon on the map: \"none\", or its size (large, medium, small), colour and shape (circle, diamond, hexagon, square, star, triangle, cross, moon, " +
                "raindrop, kite, pentagon, house), what is left out stays"),
            ("reset", "boolean", "Back to the filter's own look first")),
        (args, ct) => OnFilter(() => FilterLookAsync(args), ct));

    async Task<string> FilterLookAsync(JsonObject args)
    {
        var kind = FilterKinds.FirstOrDefault(k => k.Word == Str(args, "kind")) is { Word: not null } k ? k.Kind
            : throw new AgentToolException("kind is the kind of loot: " + string.Join(", ", FilterKinds.Select(x => x.Word)) + ".");
        if (!Enum.TryParse<FilterShelf>(Str(args, "bracket"), true, out var shelf) || shelf >= FilterShelf.Hidden) throw new AgentToolException("bracket is mirror, mythic, grand, jackpot, great, good, fine, small or quiet.");
        var gear = kind is FilterKind.Weapons or FilterKind.Armour or FilterKind.Jewellery or FilterKind.Flasks or FilterKind.Jewels;
        var rarity = kind == FilterKind.Uniques ? "Unique" : gear ? RaritiesOf(args)?.FirstOrDefault() ?? "Normal" : null;
        var every = Bool(args, "every_kind") == true;
        if (every && rarity != null) throw new AgentToolException("every_kind is for loot, not for gear or uniques.");
        var ed = await OpenFilterAsync(show: true);

        var reset = Bool(args, "reset") == true;
        var look = reset ? FilterShelves.LookOf(ed.Start!, kind, rarity, shelf) : ed.LookOf(kind, rarity, shelf);
        var (set, words) = await LinesOf(args, look, ed.Folder);
        var changed = set.Count > 0 || reset;
        if (changed)
        {
            var looks = (every ? FilterView.LootKinds : [kind]).Select(x =>
            {
                var all = new Dictionary<string, string?>(reset ? [] : ed.StyleOf(x, rarity, shelf)?.Set ?? [], StringComparer.Ordinal);
                foreach (var (w, v) in set) all[w] = v;
                return new FilterStyle(x, rarity, shelf, all);
            }).ToList();
            if (reset) words.Insert(0, "the filter's own look");
            await ed.ApplyAsync($"{(every ? "All loot" : FilterItem.KindName(kind) + (gear ? ", " + White(rarity) : ""))}, {shelf}: {string.Join(", ", words)}", [], looks);
            await ed.WaitAsync();
            look = ed.LookOf(kind, rarity, shelf);
        }
        FilterPanel.ShowLookForAgent(kind, rarity, shelf);
        var (number, file, volume) = FilterStyles.ReadSound(look.Sound);
        var files = AlertSounds.Files(ed.Folder);
        return Json(new
        {
            changed = changed ? string.Join(", ", words) : null,
            look = new
            {
                sound = file != null ? FilterSounds.NameOf(file) : number is { } n ? FilterStyles.SoundName(n) : "none", loudness = look.Sound == null ? null : $"{volume / 3}%", size = look.Font ?? 32,
                text = Hex(look.Text), border = Hex(look.Border), background = Hex(look.Back), beam = look.Effect is null or "None" ? "none" : look.Effect.Replace(" Temp", " (only as it falls)"),
                icon = DropMarks.ReadIcon(look.Icon) is { } i ? $"{(i.Size == 0 ? "large" : i.Size == 1 ? "medium" : "small")} {i.Colour} {DropMarks.ShapeName(i.Shape)}" : "none",
            },
            border_in_maps = gear && ed.Borders.On ? "not this one: in maps the border says the item level (filter_borders)" : null,
            hidden_whole = ed.Plan.Off.Any(o => o.Kind == kind && o.Rarity == rarity && o.Shelf == shelf && o.Class == null) ? "he hid this bracket (filter_bracket shows it again)" : null,
            check = changed ? CheckWords(ed.Check) : null, saved = changed ? false : (bool?)null, his_sound_files = files.Count > 0 ? files.Take(20).ToArray() : null,
        });
    }

    /// <summary>What was asked for as the filter's own lines, and in words for the page's list of changes.</summary>
    async Task<(Dictionary<string, string?> Set, List<string> Words)> LinesOf(JsonObject args, FilterLook look, string folder)
    {
        var (set, words) = (new Dictionary<string, string?>(StringComparer.Ordinal), new List<string>());
        void Set(string word, string? value, string said) { set[word] = value; words.Add(said); }

        var (number, file, volume) = FilterStyles.ReadSound(look.Sound);
        var percent = Int(args, "loudness") is { } p ? Math.Clamp(p, 0, 100) : (int?)null;
        if (Str(args, "sound")?.Trim() is { Length: > 0 } sound)
        {
            (number, file) = SoundOf(sound, folder);
            if (file != null) await BringSound(file, folder);
            words.Add(file != null ? $"sound {FilterSounds.NameOf(file)}" : number is { } x ? FilterStyles.SoundName(x) : "no sound");
        }
        else if (percent != null && number == null && file == null) throw new AgentToolException("This bracket has no sound; give a sound with the loudness.");
        if (percent is { } loud && (number != null || file != null)) words.Add($"loudness {loud}%");
        if (words.Count > 0) foreach (var (w, v) in FilterStyles.Sound(number, file, percent * 3 ?? volume)) set[w] = v;

        if (Int(args, "size") is { } size) Set("SetFontSize", $"{Math.Clamp(size, 18, 45)}", $"size {Math.Clamp(size, 18, 45)}");
        foreach (var (arg, word) in new[] { ("text", "SetTextColor"), ("border", "SetBorderColor"), ("background", "SetBackgroundColor") })
            if (Str(args, arg) is { } colour) Set(word, ColourLine(colour), $"{arg} {colour}");

        var beam = DropMarks.ReadBeam(look.Effect);
        var flash = Bool(args, "beam_only_as_it_falls");
        if (Str(args, "beam") is { } b)
        {
            var c = FilterStyles.Colours.FirstOrDefault(x => x.Equals(b, StringComparison.OrdinalIgnoreCase));
            if (c == null && b != "none") throw new AgentToolException("A beam is " + string.Join(", ", FilterStyles.Colours).ToLowerInvariant() + " or none.");
            Set("PlayEffect", c == null ? "None" : c + (flash ?? beam?.Flash ?? false ? " Temp" : ""), c == null ? "no beam" : $"{b} beam");
        }
        else if (flash is { } f)
            Set("PlayEffect", (beam ?? throw new AgentToolException("This bracket has no beam; give its colour.")).Colour + (f ? " Temp" : ""), f ? "beam only as it falls" : "standing beam");

        if (Str(args, "icon")?.Trim() is { Length: > 0 } icon)
        {
            if (icon.Equals("none", StringComparison.OrdinalIgnoreCase)) { Set("MinimapIcon", "-1", "no map icon"); return (set, words); }
            var (at, colour, shape) = DropMarks.ReadIcon(look.Icon) ?? (1, "Yellow", "Circle");
            foreach (var part in icon.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
                if (part.ToLowerInvariant() is "large" or "big" or "medium" or "small") at = part.ToLowerInvariant() switch { "small" => 2, "medium" => 1, _ => 0 };
                else if (FilterStyles.Colours.FirstOrDefault(x => x.Equals(part, StringComparison.OrdinalIgnoreCase)) is { } c) colour = c;
                else if (FilterStyles.Shapes.FirstOrDefault(x => x.Equals(part, StringComparison.OrdinalIgnoreCase) || part.Equals("house", StringComparison.OrdinalIgnoreCase) && x.EndsWith("House", StringComparison.Ordinal)) is { } s) shape = s;
                else throw new AgentToolException($"\"{part}\" is no icon size, colour or shape. Colours: {string.Join(", ", FilterStyles.Colours)}. Shapes: {string.Join(", ", FilterStyles.Shapes)}.");
            Set("MinimapIcon", $"{at} {colour} {shape}", $"{colour.ToLowerInvariant()} {DropMarks.ShapeName(shape).ToLowerInvariant()} on the map");
        }
        return (set, words);
    }

    static (int? Number, string? File) SoundOf(string said, string folder)
    {
        if (said.ToLowerInvariant() is "none" or "no" or "off" or "0") return (null, null);
        if (int.TryParse(said.StartsWith("sound ", StringComparison.OrdinalIgnoreCase) ? said[6..] : said, out var n))
            return n is >= 1 and <= FilterStyles.Sounds ? (n, null) : throw new AgentToolException($"The game's sounds are 1 to {FilterStyles.Sounds}; its voices go by what they say (\"voice Divine Orb\").");
        var files = AlertSounds.Files(folder);
        if (files.FirstOrDefault(f => f.Equals(said, StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(f).Equals(said, StringComparison.OrdinalIgnoreCase)) is { } own) return (null, own);
        // The game's voices: "voice Divine Orb", "voice "Divine Orb"".
        if (said.Contains("voice", StringComparison.OrdinalIgnoreCase) && FilterStyles.Voices.FirstOrDefault(v => said.TrimEnd('"').EndsWith(v.Says, StringComparison.OrdinalIgnoreCase)) is { } voice) return (voice.Number, null);
        // FilterBlade's: the voice, then the sound's name or words in it.
        if (said.IndexOf(',') is > 0 and var at && FilterSounds.Voices.FirstOrDefault(v => v.Voice.Equals(said[..at].Trim(), StringComparison.OrdinalIgnoreCase)) is { Files: { } all } by)
        {
            var name = said[(at + 1)..].Trim();
            var fit = all.Where(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (fit.Count == 0) fit = all.Where(f => f.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
            return fit.Count == 1 ? (null, fit[0].File) : throw new AgentToolException($"{by.Voice} has {(fit.Count == 0 ? "no sound" : $"{fit.Count} sounds")} named \"{name}\". There are: {string.Join(", ", (fit.Count > 0 ? fit : all).Take(40).Select(f => f.Name))}.");
        }
        throw new AgentToolException($"No sound \"{said}\". The game's are 1 to {FilterStyles.Sounds} and the voices saying {string.Join(", ", FilterStyles.Voices.Select(v => v.Says))}; FilterBlade's are \"voice, name\" (filter_sounds lists them); "
            + (files.Count == 0 ? "his filter folder has no sound file." : $"his own files: {string.Join(", ", files.Take(20))}."));
    }

    /// <summary>A streamer's or Maven's sound, fetched from FilterBlade's site the first time, as a click on it on the page does.</summary>
    async Task BringSound(string file, string folder)
    {
        if (TestMode || FilterSounds.PathOf(folder, file) != null) return;
        try { await FilterSounds.GetAsync(folder, file); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
        {
            throw new AgentToolException($"The sound {FilterSounds.NameOf(file)} could not be fetched from FilterBlade ({ex.Message}). Nothing was changed.");
        }
    }

    AgentTool FilterSoundsTool() => new("filter_sounds",
        "The sounds a bracket of his loot filter can play: the game's own, FilterBlade's and the voices it offers, and the files in his filter folder. Plays and changes nothing.",
        Schema(("voice", "string", "Only this voice's sounds, all of them by name (\"Maven\"); left out: every voice and how many sounds it has")),
        (args, ct) => OnFilter(async () =>
        {
            var ed = await OpenFilterAsync(show: false);
            if (Str(args, "voice") is { Length: > 0 } one)
            {
                var v = FilterSounds.Voices.FirstOrDefault(x => x.Voice.Equals(one, StringComparison.OrdinalIgnoreCase));
                if (v.Files == null) throw new AgentToolException($"No voice \"{one}\". There are: {string.Join(", ", FilterSounds.Voices.Select(x => x.Voice))}.");
                return Json(new { voice = v.Voice, sounds = v.Files.Select(f => f.Name).ToArray() });
            }
            return Json(new
            {
                the_games_sounds = $"1 to {FilterStyles.Sounds}", the_games_voices = FilterStyles.Voices.Select(v => v.Says).ToArray(),
                filterblade_voices = FilterSounds.Voices.Select(v => $"{v.Voice} ({v.Files.Count})").ToArray(), his_own_files = AlertSounds.Files(ed.Folder).Where(f => FilterSounds.Of(f) == null).ToArray(),
            });
        }, ct));

    // ---- filter_bracket ----

    static readonly (string Word, string Class)[] BracketClasses = [("wands", "Wands"), ("sceptres", "Sceptres"), ("staves", "Staves")];
    static readonly FilterKind[] BracketKinds = [.. FilterView.LootKinds, FilterKind.Uniques];

    /// <summary>
    /// Dillon 12-17 06:53 UTC: "we need to be able to hide entire brackets." Made at once, as a click on the bracket's eye is; the answer names the dearest of
    /// what it hides, so he hears of it when something he would want goes with it.
    /// </summary>
    AgentTool FilterBracketTool() => new("filter_bracket",
        "Hides a whole bracket of his loot filter with everything in it, or shows it again as it was (the eye beside a bracket on the page; made at once, undone by filter_step undo). For " +
        "loot, uniques, wands, sceptres and staves; other gear is set with filter_change.",
        Schema(("kind", "enum:" + string.Join('|', FilterKinds.Where(k => BracketKinds.Contains(k.Kind)).Select(k => k.Word).Concat(BracketClasses.Select(c => c.Word))), "The kind of loot, or wands, sceptres or staves"),
            ("bracket", "enum:mirror|mythic|grand|jackpot|great|good|fine|small|quiet", "The bracket"), ("hidden", "boolean", "true: hide it; false: show it again"),
            ("rarity", "string[]", "Wands, sceptres and staves: only normal, magic or rare ones (all three when left out)"),
            ("place", "enum:maps|campaign|both", "Where (maps when left out)")),
        (args, ct) => OnFilter(() => FilterBracketAsync(args), ct));

    async Task<string> FilterBracketAsync(JsonObject args)
    {
        var word = Str(args, "kind");
        var cls = BracketClasses.FirstOrDefault(c => c.Word == word).Class;
        var kind = cls != null ? FilterKind.Weapons : FilterKinds.FirstOrDefault(k => k.Word == word && BracketKinds.Contains(k.Kind)) is { Word: not null } k ? k.Kind
            : throw new AgentToolException("kind is a kind of loot, uniques, wands, sceptres or staves.");
        if (!Enum.TryParse<FilterShelf>(Str(args, "bracket"), true, out var shelf) || shelf >= FilterShelf.Hidden) throw new AgentToolException("bracket is mirror, mythic, grand, jackpot, great, good, fine, small or quiet.");
        var hide = Bool(args, "hidden") ?? throw new AgentToolException("hidden is true (hide the bracket) or false (show it again).");
        IReadOnlyList<string?> rarities = kind == FilterKind.Uniques ? ["Unique"] : cls == null ? new string?[] { null } : RaritiesOf(args)?.Where(r => r != "Unique").ToList() is { Count: > 0 } some ? some : ["Normal", "Magic", "Rare"];
        var ed = await OpenFilterAsync(show: true);
        var places = PlacesOf(args);
        var mine = rarities.SelectMany(r => places.Select(p => new BracketOff(kind, cls, r, shelf, p))).ToHashSet();
        var name = $"{cls ?? FilterItem.KindName(kind)}{(cls != null && rarities.Count < 3 ? ", " + string.Join(" and ", rarities.Select(White)) : "")}: {shelf}";
        await FilterPanel.ShowForAgentAsync(kind, places[0], null, cls);
        if (mine.All(o => ed.Plan.Off.Contains(o) == hide)) return Json(new { changed = 0, note = $"{name} is {(hide ? "hidden" : "shown")} already." });
        // What lies in it: what he loses sight of, or gets back.
        var inIt = ed.Items!.Of(kind).Where(i => i.Drops && (cls == null || i.Class == cls)).Where(i => rarities.Where(r => cls == null || i.RaritiesInBrackets.Contains(r!)).Any(r => places.Any(p => ShowsAs([], ed.Placed!, i, r, p).When is { Shows: true } w && FilterShelves.Of(w.Look) == shelf)))
            .Select(i => (i.Name, Ex: kind == FilterKind.Uniques ? null : FilterPrice(i))).OrderByDescending(i => i.Ex ?? 0).ToList();
        await ed.ApplyAsync($"{name} {(hide ? "hidden" : "shown again")} {(places.Length == 2 ? "everywhere" : places[0] == FilterPlace.Maps ? "in maps" : "in the campaign")}", [],
            off: hide ? [.. ed.Plan.Off.Union(mine)] : ed.Plan.Off.Where(o => !mine.Contains(o)).ToList());
        await ed.WaitAsync();
        return Json(new
        {
            changed = $"{name} {(hide ? "hidden" : "shown again")}", items_in_it = inIt.Count, dearest_first = inIt.Take(12).Select(i => i.Ex is { } ex ? $"{i.Name} ({_e.Format(ex)})" : i.Name).ToArray(),
            check = CheckWords(ed.Check), saved = false, next = "Not in the game until he saves. Undo takes it back.",
        });
    }

    static string? Hex(string? colour) => FilterStyles.ReadColour(colour) is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" + (c.A < 255 ? $" ({c.A * 100 / 255}% solid)" : "") : null;

    /// <summary>"#FF8800", "255 136 0", "orange": as the filter writes a colour.</summary>
    static string ColourLine(string said)
    {
        if (FilterStyles.ReadColour(said.Replace(",", " ")) is { } c) return FilterStyles.Colour(c.R, c.G, c.B, c.A);
        try { if (ColorConverter.ConvertFromString(said.Replace(" ", "")) is Color p) return FilterStyles.Colour(p.R, p.G, p.B, p.A); }
        catch (FormatException) { }
        throw new AgentToolException($"\"{said}\" is not a colour: give it as #RRGGBB.");
    }

    // ---- filter_borders ----

    AgentTool FilterBordersTool() => new("filter_borders",
        "The borders by item level: in maps, the border of white, magic and rare gear has one colour for item level 82 and up, one for 81, one for 79 and 80, and one for " +
        "everything lower. Read them, change a colour, or switch them off and on (made at once, undone by filter_step undo).",
        Schema(("item_level", "enum:82|81|79|lower", "Whose colour to change"), ("colour", "string", "Its new colour: \"#RRGGBB\" or a colour's name"), ("on", "boolean", "Switch the borders by item level on or off")),
        (args, ct) => OnFilter(async () =>
        {
            var ed = await OpenFilterAsync(show: true);
            var to = ed.Borders;
            var words = new List<string>();
            if (Str(args, "colour") is { } colour)
            {
                var level = Str(args, "item_level") ?? throw new AgentToolException("Say whose colour: item_level 82, 81, 79 or lower.");
                to = to.With(level == "lower" ? null : int.TryParse(level, out var l) && l is 82 or 81 or 79 ? l : throw new AgentToolException("item_level is 82, 81, 79 or lower."), ColourLine(colour));
                words.Add($"the border of {(level == "lower" ? "lower item levels" : $"item level {level}")} {colour}");
            }
            if (Bool(args, "on") is { } on && on != to.On) { to = to with { On = on }; words.Add(on ? "borders by item level" : "the filter's own borders"); }
            if (words.Count > 0)
            {
                await ed.ApplyAsync(string.Join(", ", words), [], null, to);
                await ed.WaitAsync();
            }
            return Json(new
            {
                changed = words.Count > 0 ? string.Join(", ", words) : null, on = ed.Borders.On, item_level_82_and_up = Hex(ed.Borders.At82), item_level_81 = Hex(ed.Borders.At81), item_level_79_and_80 = Hex(ed.Borders.At79),
                lower = Hex(ed.Borders.Below), check = words.Count > 0 ? CheckWords(ed.Check) : null, saved = words.Count > 0 ? false : (bool?)null,
            });
        }, ct));

    // ---- filter_step ----

    AgentTool FilterStepTool() => new("filter_step",
        "One step with his loot filter: apply (make the change that waits for his yes), not_now (drop it), undo (take the last change back), save (put the filter in the " +
        "game's folder - only when he asks), place_new (the items no rule of his filter names yet, placed as NeverSink's newest filter does), open (edit another filter of his), new (make a new " +
        "filter), rename (give the one he is editing another name).",
        Schema(("step", "enum:apply|not_now|undo|save|place_new|open|new|rename", "The step"), ("name", "string", "open: which filter of his, or a file (filter_state lists them); new and rename: the name"),
            ("made_from", "string", "new: the file it starts from, without his changes; left out: a copy of the one he is editing, with them")),
        (args, ct) => OnFilter(() => FilterStepAsync(Str(args, "step") ?? "", Str(args, "name"), Str(args, "made_from")), ct));

    async Task<string> FilterStepAsync(string step, string? name, string? from = null)
    {
        var ed = await OpenFilterAsync(show: true);
        switch (step)
        {
            case "apply":
                var p = ed.Proposal ?? throw new AgentToolException("No change is waiting for his yes.");
                await ed.ApplyProposalAsync();
                await ed.WaitAsync();
                return Json(new { applied = p.Words, items = p.Items.Count, check = CheckWords(ed.Check), saved = false, next = "Not in the game until he saves." });
            case "not_now":
                var dropped = ed.Proposal?.Words ?? throw new AgentToolException("No change is waiting.");
                ed.DropProposal();
                return Json(new { dropped });
            case "undo":
                // A change that only waits is the last thing he saw: undo drops it and takes nothing else back.
                if (ed.Proposal is { } waiting)
                {
                    ed.DropProposal();
                    return Json(new { dropped = waiting.Words, note = "It was not applied yet; nothing else was undone." });
                }
                var undone = await ed.UndoAsync() ?? throw new AgentToolException("There is nothing to undo.");
                await ed.WaitAsync();
                return Json(new { undone, check = CheckWords(ed.Check) });
            case "save":
                var saved = await ed.SaveAsync();
                return Json(new
                {
                    saved_as = FilterEditor.Stem(saved.Name), left_as_it_was = FilterEditor.Stem(ed.Source!.Name), sound_files_put_beside_it = saved.Sounds.Count > 0 ? saved.Sounds : null,
                    sounds_the_game_will_not_find = saved.Missing.Count > 0 ? saved.Missing : null,
                    in_the_game = ed.GameUsesOurs ? "The game uses this filter: Options, then UI, and load the item filter again."
                        : $"Options, then UI, scroll down to the item filter and pick \"{FilterEditor.Stem(saved.Name)}\".",
                });
            case "place_new":
                var changes = ed.FromUpstream();
                if (changes.Count == 0)
                    return Json(new { placed = 0, note = ed.Upstream == null ? "NeverSink's newest filter was not read (this filter is not one of his, or GitHub did not answer)." : "Every item has its place already." });
                var n = changes.Select(c => c.Item).Distinct().Count();
                await ed.ApplyAsync($"{n} new items placed as NeverSink does", changes);
                await ed.WaitAsync();
                return Json(new { placed = n, items = changes.Take(20).Select(c => $"{c.Item}: {c.To?.Shelf}").ToArray(), check = CheckWords(ed.Check), saved = false });
            case "open":
                if (name == null) throw new AgentToolException("open needs the filter's name.");
                var all = ed.Mine().Select(m => m.Name).Concat(ed.Sources().Select(s => FilterEditor.Stem(s.Name))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var which = all.FirstOrDefault(n => n.Equals(FilterEditor.Stem(name), StringComparison.OrdinalIgnoreCase))
                            ?? (all.Where(n => n.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList() is [var only] ? only : null)
                            ?? throw new AgentToolException($"{(all.Any(n => n.Contains(name, StringComparison.OrdinalIgnoreCase)) ? "Several filters have" : "No filter has")} \"{name}\" in the name. There are: {string.Join(", ", all)}.");
                await FilterPanel.SwitchAsync(() => ed.OpenAsync(which));
                return Json(new { editing = ed.Name, made_from = FilterEditor.Stem(ed.Source!.Name), settings_of_his = ed.Plan.Count, the_game_uses_it = ed.GameUsesOurs, note = "Each filter keeps its own settings." });
            case "new":
                if (name == null) throw new AgentToolException("new needs a name; ask him for one.");
                var file = from == null ? null : ed.Sources().FirstOrDefault(s => FilterEditor.Stem(s.Name).Equals(FilterEditor.Stem(from), StringComparison.OrdinalIgnoreCase))?.Name
                    ?? (ed.Sources().Where(s => s.Name.Contains(from, StringComparison.OrdinalIgnoreCase)).ToList() is [var one] ? one.Name : null)
                    ?? throw new AgentToolException($"No file \"{from}\" to make it from. There are: {string.Join(", ", ed.Sources().Select(s => FilterEditor.Stem(s.Name)))}.");
                await FilterPanel.SwitchAsync(() => ed.NewAsync(name, file));
                return Json(new { editing = ed.Name, made_from = FilterEditor.Stem(ed.Source!.Name), settings_taken_along = ed.Plan.Count, saved = false, next = "The page edits the new one now. It is in the game's list after a save." });
            case "rename":
                if (name == null) throw new AgentToolException("rename needs the new name.");
                var old = ed.Name;
                var note = await ed.RenameAsync(name);
                return Json(new { was = old, now = ed.Name, note = note.Length > 0 ? note : null });
            default: throw new AgentToolException("step is apply, not_now, undo, save, place_new, open, new or rename.");
        }
    }
}
