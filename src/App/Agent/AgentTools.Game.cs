using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using PoE2PriceTool.App.Compendium;
using PoE2PriceTool.Campaign;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Agent;

/// <summary>The tools that read the game's data (data/game, the Compendium's) and the game's log: compendium_search and campaign_state.</summary>
public static partial class AgentTools
{
    // ---- compendium_search ----

    static readonly SemaphoreSlim IndexGate = new(1, 1);
    static (object Key, CompendiumIndex Index)? _index;
    /// <summary>A class's families, and whether the picker's catalogue (GameMods.Current) was read when they were made: made before it, they are made again
    /// once it is (the Compendium's sections come from it - CompendiumIndex.CatalogueSections).</summary>
    static readonly Dictionary<string, (bool Catalogue, List<FamilyRow> Rows)> FamiliesByClass = new(StringComparer.Ordinal);

    /// <summary>The areas of the game data set the agent's index was made from (Whisper's prompt takes the zone names), or null before its first search.</summary>
    internal static AreasFile? LoadedAreas => _index?.Index.Set.Areas;

    /// <summary>
    /// The Compendium's own index (CompendiumIndex.Build) of the game data set the app holds (GameData.Current), else of data/game's files - made once and
    /// kept while that set is the one.
    /// CLAUDE-CHOICE(agent-own-index): the agent keeps an index of its own, made on its first search, rather than the Compendium page's | IMPLIES: the
    /// first compendium_search after a start takes the index's build (about a second, measured in the check) and the memory of a second index while both are
    /// made; the page's index is untouched.
    /// </summary>
    static async Task<CompendiumIndex> IndexAsync(CancellationToken ct)
    {
        await IndexGate.WaitAsync(ct);
        try
        {
            // The key: the set the app holds, else data/game's manifest's write time.
            var set = GameData.Current;
            object key = set is not null ? set : File.Exists(GameData.ManifestFile) ? File.GetLastWriteTimeUtc(GameData.ManifestFile) : DateTime.MinValue;
            if (_index is { } kept && kept.Key.Equals(key)) return kept.Index;
            set ??= await Task.Run(GameData.Read, ct);
            if (set is null) throw new AgentToolException("The game's data is not in data/game yet (the Compendium reads it from the game's files at the app's start).");
            var index = await Task.Run(() => CompendiumIndex.Build(set), ct);
            _index = (key, index);
            lock (FamiliesByClass) FamiliesByClass.Clear();
            return index;
        }
        finally { IndexGate.Release(); }
    }

    static AgentTool CompendiumSearch() => new("compendium_search",
        "Searches the Compendium (the game's own data): modifiers by text and item class (each family with its tiers, rolls and item levels), uniques by " +
        "name, skill gems by name, tag, weapon type and uncut gem level, and zones (campaign areas, towns, maps) by name and act. Every word given must match.",
        Schema(("kind", "enum:modifiers|uniques|skills|zones|any", "What to search (any: a few of each)"),
            ("text", "string", "Words to find (a mod's text or name, a unique's or gem's name, a zone's name)"),
            ("item_class", "string", "Modifiers: the item class they roll on (\"Spear\", \"Ring\", \"Body Armour\")"),
            ("weapon_type", "string", "Skills: a weapon type the gem is for (\"bow\", \"spear\", \"mace\")"),
            ("uncut_level", "integer", "Skills: the level of an uncut gem - the gems it can be cut into"),
            ("act", "integer", "Zones: the act"),
            ("limit", "integer", "How many results (1-25; 8 when not given)")),
        async (args, ct) =>
        {
            var kind = Str(args, "kind")?.ToLowerInvariant() ?? "any";
            var words = CompendiumIndex.Words(Str(args, "text") ?? "");
            var limit = Math.Clamp(Int(args, "limit") ?? 8, 1, 25);
            var index = await IndexAsync(ct);
            return await Task.Run(() =>
            {
                var any = kind == "any";
                var each = any ? Math.Max(2, limit / 2) : limit;
                return Json(new
                {
                    modifiers = kind is "modifiers" || any && words.Length > 0 ? Modifiers(index, words, Str(args, "item_class"), each) : null,
                    uniques = kind is "uniques" || any && words.Length > 0 ? Uniques(index, words, each) : null,
                    skills = kind is "skills" || any && words.Length > 0 ? Skills(index, words, Str(args, "weapon_type"), Int(args, "uncut_level"), each) : null,
                    zones = kind is "zones" || any && words.Length > 0 ? Zones(index, words, Int(args, "act"), each) : null,
                    note = any && words.Length == 0 ? "give text to search everything" : null,
                });
            }, ct);
        });

    static object Modifiers(CompendiumIndex index, string[] words, string? itemClass, int limit)
    {
        var cls = index.ModClasses[0]; // "Every modifier"
        if (itemClass is not null)
        {
            var c = itemClass.Trim();
            var single = c.EndsWith('s') ? c[..^1] : c;
            cls = index.ModClasses.Skip(1).FirstOrDefault(m => m.Name.Equals(c, StringComparison.OrdinalIgnoreCase) || m.Id.Equals(c, StringComparison.OrdinalIgnoreCase))
                  ?? index.ModClasses.Skip(1).FirstOrDefault(m => m.Name.Equals(single, StringComparison.OrdinalIgnoreCase) || m.Name.TrimEnd('s').Equals(single, StringComparison.OrdinalIgnoreCase))
                  ?? throw new AgentToolException($"No item class \"{itemClass}\". Classes: {string.Join(", ", index.ModClasses.Skip(1).Select(m => m.Name))}.");
        }
        List<FamilyRow> families;
        var catalogue = GameMods.Current is not null;
        lock (FamiliesByClass)
        {
            if (!FamiliesByClass.TryGetValue(cls.Name, out var made) || !made.Catalogue && catalogue)
                FamiliesByClass[cls.Name] = made = (catalogue, index.Families(cls, index.Set.Modifiers?.Mods ?? [], StarBook.Empty));
            families = made.Rows;
        }
        // One answer per family: the Compendium lists a family once in each section that holds it (FamilyRow.Section - his groupings inside "Base
        // modifiers" can hold the same family twice); the answer names its sections.
        var found = families.Where(f => CompendiumIndex.Matches(f.Search, words))
            .GroupBy(f => (f.Type, f.DomainText, f.KindText, f.Text)).ToList();
        return new
        {
            itemClass = cls.IsEvery ? "every modifier (any class, any domain)" : cls.Name,
            found = found.Count,
            families = found.Take(limit).Select(g => (f: g.First(), sections: g.Select(x => x.Section).Where(s => s.Length > 0).Distinct().ToList())).Select(p =>
            {
                var f = p.f;
                return new
                {
                text = f.Text,
                sections = p.sections.Count > 0 ? string.Join(", ", p.sections) : null,
                kind = f.KindText,
                domain = f.DomainText.Length > 0 ? f.DomainText : null,
                tiers = f.TierLine,
                tags = f.Tags.Count > 0 ? string.Join(", ", f.Tags) : null,
                // CLAUDE-CHOICE(agent-mod-tiers-shown): the best three tiers in full (name, item level, rolls, the class's weight); the count says the rest |
                // IMPLIES: a family of 10 tiers answers with its top three; asking with fewer words narrows, not more tiers.
                top = f.Tiers.Take(3).Select(t => $"{t.Tier} {t.Name}, {t.Needs}{(t.WeightText.Length > 0 ? ", " + t.WeightText : "")}: {t.Rolls.Replace('\n', ';')}").ToList(),
                };
            }).ToList(),
        };
    }

    static object Uniques(CompendiumIndex index, string[] words, int limit)
    {
        var all = index.AllUniques;
        var joined = string.Join(' ', words);
        var found = all.Where(u => CompendiumIndex.Matches(u.Search, words))
            .OrderByDescending(u => u.Name.Equals(joined, StringComparison.OrdinalIgnoreCase)).ThenByDescending(u => u.Name.ToLowerInvariant().Contains(joined)).ToList();
        var heard = Closest(found, all, joined, u => u.Name);
        return new
        {
            found = found.Count,
            heardAs = heard,
            uniques = found.Take(limit).Select(u => new
            {
                name = u.Name,
                collection = u.Info.StashName,
                baseType = u.Info.Base.Length > 0 ? u.Info.Base : null,
                drops = u.Info.Drops ? "still drops" : "no longer drops (a hint from the game's collection)",
                flavour = u.Info.Flavour.Length > 0 ? u.Info.Flavour : null,
                mods = u.Info.Mods.Count > 0 ? u.Info.Mods.SelectMany(m => m.Lines).ToList() : null,
                note = u.Note.Length > 0 ? u.Note : null,
                // Dillon 12-06 22:39 UTC on Grip of Kulemak: "maybe just have a link to it because it's not even going to display on the card. It's like 100."
                link = u.Info.Link is { } l ? new { text = l.Text, url = l.Url } : null,
            }).ToList(),
        };
    }

    /// <summary>
    /// CLAUDE-CHOICE(agent-skill-weapon-by-text): a weapon type matches a gem that has it as a tag ("bow") or names it in its description ("spear") - the
    /// game data's gems carry no weapon list of their own | IMPLIES: "spear" finds the gems whose description says spear; a gem for spears that never says
    /// so is missed.
    /// CLAUDE-CHOICE(agent-uncut-level): an uncut gem of level N cuts into the gems made from uncut gems (craftable) whose level requirement (minLevel, the
    /// game's MinLevelReq) is N or lower | IMPLIES: if the game's rule is another (an exact tier), part 2 changes this one line - flagged in the report.
    /// </summary>
    static object Skills(CompendiumIndex index, string[] words, string? weaponType, int? uncutLevel, int limit)
    {
        var weapon = weaponType?.Trim().ToLowerInvariant();
        var shown = (index.Set.Skills?.GemTags ?? []).ToDictionary(t => t.Id, t => t.Name, StringComparer.Ordinal);
        var joined = string.Join(' ', words);
        var found = index.Gems.Where(g => CompendiumIndex.Matches(g.Search, words))
            .Where(g => weapon is null || g.Gem.Tags.Contains(weapon) || g.Search.Contains(weapon, StringComparison.Ordinal))
            .Where(g => uncutLevel is not { } n || g.Gem.Craftable && g.Gem.MinLevel <= n)
            .OrderByDescending(g => g.Name.Equals(joined, StringComparison.OrdinalIgnoreCase)).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // T87: a gem's name misheard (no weapon type or uncut level asked: those are not names).
        var heard = weapon is null && uncutLevel is null ? Closest(found, index.Gems, joined, g => g.Name) : null;
        return new
        {
            found = found.Count,
            heardAs = heard,
            gems = found.Take(limit).Select(g => new
            {
                name = g.Name,
                kind = g.Sub,
                tags = string.Join(", ", g.Gem.Tags.Select(t => shown.GetValueOrDefault(t) ?? "").Where(t => t.Length > 0)),
                minLevel = g.Gem.MinLevel > 0 ? g.Gem.MinLevel : (int?)null,
                cutFromUncut = g.Gem.Craftable,
                description = g.Description.Length > 240 ? g.Description[..240] + "..." : g.Description,
            }).ToList(),
        };
    }

    /// <summary>
    /// T87 (agent-names-closest, NameMatch): when nothing holds the words, the name clearly meant is put in <paramref name="found"/> and said; otherwise
    /// the closest names are listed for the model to ask him. Null when something was found or the words are near nothing.
    /// </summary>
    static string? Closest<T>(List<T> found, IReadOnlyList<T> all, string said, Func<T, string> name) where T : class
    {
        if (found.Count > 0 || said.Trim().Length == 0) return null;
        if (NameMatch.Best(all, said, name) is { } best)
        {
            found.Add(best);
            return $"nothing is named \"{said}\": taken as {name(best)}, the closest by spelling and sound (say it to him as {name(best)})";
        }
        var near = NameMatch.Closest(all, said, name);
        return near.Count > 0 ? $"nothing is named \"{said}\"; the closest by spelling and sound: {string.Join(", ", near)} - ask him which he meant" : null;
    }

    static object Zones(CompendiumIndex index, string[] words, int? act, int limit)
    {
        var areas = index.Set.Areas?.Areas ?? [];
        var named = areas.Where(a => a.Name.Length > 0 && !a.Hideout).OrderByDescending(a => a.Campaign).ToList();
        var found = named
            .Where(a => act is not { } n || a.Act == n)
            .Where(a => CompendiumIndex.Matches($"{a.Name}\n{a.Id}".ToLowerInvariant(), words))
            .ToList();
        // A misheard zone is looked for in every act (the act said may not be the zone's).
        // CLAUDE-CHOICE(agent-names-closest-zones): the closest-name pass weighs the campaign's zones and towns only - never a test area, a map or the
        // "Boss Rush" areas of the game files | IMPLIES: "the boss" or "Desert" is not turned into an area he cannot visit in the campaign; a
        // misheard map name is said not found (maps are found by their exact words as before).
        var heard = Closest(found, named.Where(a => a.Campaign).ToList(), string.Join(' ', words), a => a.Name);
        return new
        {
            found = found.Count,
            heardAs = heard,
            zones = found.Take(limit).Select(a => new
            {
                name = a.Name,
                code = a.Id,
                act = a.Act > 0 ? a.Act : (int?)null,
                areaLevel = a.Level,
                kind = a.Town ? "town" : a.Map ? "map" : a.Campaign ? "campaign zone" : "area",
                waypoint = a.Waypoint,
            }).ToList(),
        };
    }

    // ---- campaign_state ----

    /// <summary>
    /// T87 (agent-whisper-hints-current-act): the code of the zone he is in, from the game's log's last 2 MB (the parser campaign_state uses), or null
    /// (no game, no log, no zone in it). Off the window's thread; never throws.
    /// </summary>
    internal static string? CurrentAreaCode(string? gameFolder)
    {
        try
        {
            if (GameInstall.Find(gameFolder) is not { } game || GameLog.LogFileIn(game.Folder) is not { } file) return null;
            var parser = new GameLogParser();
            foreach (var line in TailLines(file, int.MaxValue, 2_000_000)) parser.Feed(line);
            return parser.State.AreaCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>
    /// campaign_state: what the game's log says (Core's GameLogParser over the log's last 8 MB, as campaign mode recovers it at its start) and the next
    /// zone. CLAUDE-CHOICE(agent-next-zone): the next zone is the next campaign zone in areas.json's order (the Compendium's Campaign order: towns and
    /// hideouts left out), not campaign mode's web guide | IMPLIES: works with campaign mode off and without the guide's pages; an act's side areas count as
    /// zones in the game files' order.
    /// </summary>
    static AgentTool CampaignStateTool(AgentToolContext c) => new("campaign_state",
        "His campaign progress from the game's own log: the zone he is in (name, code, area level, act), his character's name, class and level, and the next " +
        "campaign zone.",
        Schema(),
        async (_, ct) =>
        {
            var folderSetting = await c.Ui.InvokeAsync(() => c.Engine.Settings.GameFolder);
            return await Task.Run(async () =>
            {
                var game = GameInstall.Find(folderSetting) ?? throw new AgentToolException("The game's folder was not found (set it in Settings), so its log cannot be read.");
                var file = GameLog.LogFileIn(game.Folder) ?? throw new AgentToolException($"The game's log is not in {game.Folder}\\logs yet.");
                var parser = new GameLogParser();
                foreach (var line in TailLines(file, int.MaxValue, GameLog.RecoverBytes)) parser.Feed(line);
                var s = parser.State;
                var zones = (await IndexAsync(ct)).Acts.SelectMany(a => a.Zones).Select(z => z.Area).ToList();
                var at = s.AreaCode is null ? -1 : zones.FindIndex(z => z.Id == s.AreaCode);
                var area = at >= 0 ? zones[at] : null;
                var next = at >= 0 && at + 1 < zones.Count ? zones[at + 1] : null;
                return Json(new
                {
                    zone = s.AreaName ?? area?.Name,
                    code = s.AreaCode,
                    areaLevel = s.AreaLevel,
                    act = area?.Act,
                    town = s.AreaCode is null ? (bool?)null : s.IsTown,
                    entered = s.AreaAt?.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                    character = s.CharacterName,
                    @class = s.CharacterClass,
                    level = s.Level,
                    nextZone = next is null ? null : new { name = next.Name, code = next.Id, act = next.Act, areaLevel = next.Level },
                    note = s.AreaCode is null ? "the log's last 8 MB name no zone yet" : at < 0 ? "not a campaign zone (a town, hideout or map), so there is no next zone" : null,
                });
            }, ct);
        });
}
