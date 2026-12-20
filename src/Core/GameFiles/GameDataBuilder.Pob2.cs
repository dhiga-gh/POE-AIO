using System.Text;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.GameFiles;

// The uniques' base types and lines from Path of Building 2's unique files (Pob2Uniques), each modifier id worded by the game's own modifier texts (the
// Modifiers set's rendering, Context.ModAt). Dillon 12-06 16:48: "We need to see what the modifiers are on these unique items in the compendium here."
public static partial class GameDataBuilder
{
    /// <summary>What filling the uniques from Path of Building 2 did: the counts (into the uniques' counts) and the check line's part.</summary>
    sealed record Pob2Result(string Line, Dictionary<string, int> Counts);

    /// <summary>One Path of Building 2 unique made ready for uniques.json: its base, class, variants, implicits and modifier lines.</summary>
    sealed record Pob2Built(Pob2Uniques.Unique Source, string Base, string Class, int? RequiredLevel, List<string> Variants, List<string> Selected,
        List<UniqueMod> Implicits, List<UniqueMod> Mods);

    [GeneratedRegex(@"[^a-z0-9]")] private static partial Regex NotAlnum();

    static string Alnum(string s) => NotAlnum().Replace(s.ToLowerInvariant(), "");

    /// <summary>found: where the files are, located before the build's gate (GameData; a check build never fetches); null - located here without a
    /// fetch.</summary>
    static Pob2Result FillFromPob2(Context c, Result res, UniquesFile file, Pob2Uniques.Found? found)
    {
        var counts = new Dictionary<string, int>();
        found ??= Pob2Uniques.Find(allowFetch: false);
        if (found.At is not { } at) return new Pob2Result($"Path of Building 2's unique files not read - {found.Line}", counts);
        file.Source = new UniquesSource("Path of Building 2's unique files: " + at.From, "UniqueStashLayout");

        // CLAUDE-CHOICE(pob2-base-by-name): a base line is one whose text is a base name in bases.json (the game's BaseItemTypes); a name there twice
        // takes its first row | IMPLIES: a unique on a base the game's files do not list keeps that line as a modifier line (PoB text), and its class is
        // empty.
        var baseByName = new Dictionary<string, BaseInfo>(StringComparer.Ordinal);
        foreach (var b in res.Bases?.Bases ?? []) baseByName.TryAdd(b.Name, b);
        var mods = c.T.Need("Mods");
        var rowOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var r = 0; r < mods.Rows; r++) rowOf.TryAdd(c.ModAt(r).Id, r);
        var skills = new SkillLines(c);
        var grants = skills.ModGrants();
        var inherent = at.Exported ? skills.BaseGrants() : [];

        var parsed = new List<Pob2Uniques.Unique>();
        var skipped = new List<string>();
        foreach (var f in at.Files)
        {
            // One file that cannot be read, or reads oddly, is left out and named; the rest are read.
            try { parsed.AddRange(Pob2Uniques.ParseFile(Path.GetFileName(f), File.ReadAllText(f), at.Exported, baseByName.ContainsKey)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { skipped.Add($"{Path.GetFileName(f)} ({ex.GetType().Name}: {ex.Message.TrimEnd('.')})"); }
        }

        int fromGame = 0, asText = 0, hiddenOnly = 0, baseImplicits = 0, grantLines = 0, baseSkillLines = 0, charmLines = 0;
        var baseNotFound = new SortedSet<string>(StringComparer.Ordinal);
        var missingIds = new SortedSet<string>(StringComparer.Ordinal);
        var unknownThrowaway = new Dictionary<string, int>(StringComparer.Ordinal);

        UniqueMod Make(Pob2Uniques.Line l, Pob2Uniques.Unique u)
        {
            var names = VariantNames(u, l.Variants, l.Versions);
            if (l.Id is { } id && rowOf.TryGetValue(id, out var row))
            {
                var m = c.ModAt(row);
                var lines = m.Text.Lines;
                // Path of Building's "[min,max]" per stat: an older version's numbers, worded by the same description.
                if (l.Ranges.Length > 0 && c.Texts(DescriptionFile(m.Domain)) is { } texts)
                {
                    var mins = m.Stats.Select((s, i) => i < l.Ranges.Length ? l.Ranges[i].Min : s.Min).ToArray();
                    var maxs = m.Stats.Select((s, i) => i < l.Ranges.Length ? l.Ranges[i].Max : s.Max).ToArray();
                    lines = texts.Render(m.Stats.Select(s => s.Id).ToArray(), mins, maxs, c.Lookup, unknownThrowaway).Lines;
                }
                fromGame++;
                return new UniqueMod { Id = id, Level = mods.I32(row, "Level"), Lines = [.. lines], Variants = names, From = "game" };
            }
            // CLAUDE-CHOICE(pob2-unknown-id-text): a modifier id the game's files lack is kept as the id itself (the only text the export file gives for it),
            // From "pob2", its id in Id | IMPLIES: the Compendium shows such a line as e.g. "UniqueSomething1" until the game's files (or PoB) catch up;
            // the check line names every such id.
            if (l.Id is { } missing) missingIds.Add(missing);
            asText++;
            return new UniqueMod { Id = l.Id ?? "", Lines = [l.Text], Variants = names, From = "pob2" };
        }

        var built = new List<Pob2Built>();
        foreach (var u in parsed)
        {
            // CLAUDE-CHOICE(pob2-variants-all-kept): every variant (and version) is kept - the unique's Variants lists their names, each line names the
            // ones it belongs to (none: all), and SelectedVariants is what Path of Building shows first ("Selected Variant" lines, else the last variant,
            // and the last version) | IMPLIES: the Uniques page shows the selected variant's lines by default and can offer the older ones (Pre 0.x).
            var variantNames = u.VariantNames.Concat(u.VersionNames).ToList();
            var shownVariant = u.Selected.Count > 0 ? u.Selected[0] : u.VariantNames.Count;
            var selectedNumbers = u.Selected.Count > 0 ? u.Selected : u.VariantNames.Count > 0 ? new List<int> { u.VariantNames.Count } : new List<int>();
            var selected = selectedNumbers.Select(n => n - 1 < u.VariantNames.Count && n >= 1 ? u.VariantNames[n - 1] : $"variant {n}").ToList();
            if (u.VersionNames.Count > 0) selected.Add(u.VersionNames[^1]);
            // CLAUDE-CHOICE(pob2-base-shown-variant): a unique that names a base per variant gets the selected variant's base (Hand of Wisdom and Action:
            // Spiral Wraps), and that base's implicits | IMPLIES: the older variants' base names are not in uniques.json (Path of Building's lines are).
            var baseName = u.Bases.FirstOrDefault(b => b.Variants.Length == 0 || b.Variants.Contains(shownVariant)).Name ?? u.Bases.FirstOrDefault().Name ?? "";
            var baseInfo = baseByName.GetValueOrDefault(baseName);
            var implicits = new List<UniqueMod>();
            var lines = new List<UniqueMod>();
            if (!at.Exported)
            {
                // The Data text form: Path of Building's own wording, implicits already in its "Implicits: N" lines.
                foreach (var l in u.Lines) (l.Implicit ? implicits : lines).Add(Make(l, u));
                built.Add(new Pob2Built(u, baseName, baseInfo?.Class ?? "", u.RequiresLevel, variantNames, selected, implicits, lines));
                continue;
            }
            // The export form, as Path of Building 2's own export (src/Export/Scripts/uModsToText.lua) puts it together: implicits are the base's granted
            // skill first, then the modifiers' granted skills, then the base's implicits (unless "Base Implicits: false"; a variant line of the same
            // modifier, among the unique's own implicits or its other lines, takes its place), then the unique's own "Implicits: N" lines; the modifier
            // lines follow.
            // CLAUDE-CHOICE(pob2-file-order): the modifier lines keep the file's order (Path of Building sorts them by the game's stat order) | IMPLIES:
            // a unique's lines can read in a different order than in the game's tooltip.
            var baseGranted = new List<UniqueMod>();
            var granted = new List<UniqueMod>();
            var baseImps = new List<(string Id, List<UniqueMod> Mods)>();
            if (u.BaseImplicits && baseInfo != null)
            {
                // The base's own lines that are not a modifier: its skill (ItemInherentSkills: shields' Raise Shield, a wand's Bone Blast) and a belt's
                // charm slots (below).
                foreach (var line in inherent.GetValueOrDefault(baseInfo.Id) ?? [])
                {
                    baseSkillLines++;
                    baseGranted.Add(new UniqueMod { Lines = [line], From = "game" });
                }
                // A belt's charm slots: the game's files give them only to the bases whose implicits hold a CharmSlots modifier (Stalking, Invoking,
                // Sinew, Forking Belt: BeltImplicitCharmSlots1 - read below with the other implicits); Path of Building gives every belt "Has (1-3) Charm
                // Slot" from its own base data, which the export files do not carry.
                // CLAUDE-CHOICE(pob2-base-lines-missing): on the download path the base lines the game's files do not word (spears' Spear Throw, belts'
                // charm slots) stay counted and named (the coordinator's ruling on review finding F1, 12-06) | IMPLIES: on a PC without Path of Building 2,
                // those 31 uniques show no such line until poe2db's saved base pages fill them.
                if (baseInfo.Class == "Belt")
                {
                    if (baseInfo.Implicits.Any(i => i.Contains("CharmSlots", StringComparison.Ordinal))) charmLines++;
                    else baseNotFound.Add($"{u.Name} ({baseInfo.Name}: charm slots)");
                }
                foreach (var id in baseInfo.Implicits)
                    if (rowOf.TryGetValue(id, out var row))
                    {
                        baseImplicits++;
                        var lines0 = c.ModAt(row).Text.Lines;
                        if (lines0.Count == 0)
                        {
                            // Shown by Path of Building in its own words (a spear's "Grants Skill: Spear Throw": local_display_grants_spear_throw_skill), not
                            // by the game's descriptions: kept, empty, and named.
                            hiddenOnly++;
                            baseNotFound.Add($"{u.Name} ({baseInfo.Name}: implicit {id} shows nothing)");
                        }
                        baseImps.Add((id, [new UniqueMod { Id = id, Level = mods.I32(row, "Level"), Lines = [.. lines0], From = "game" }]));
                    }
                    else baseNotFound.Add($"{u.Name} ({baseInfo.Name}: implicit {id})");
            }
            var replaced = new HashSet<string>(StringComparer.Ordinal);
            var own = new List<UniqueMod>();
            foreach (var l in u.Lines)
            {
                var m = Make(l, u);
                if (l.Id is { } gid && rowOf.TryGetValue(gid, out var grow) && grants.TryGetValue(grow, out var grant))
                {
                    grantLines++;
                    granted.Add(new UniqueMod { Id = gid, Level = m.Level, Lines = [grant], Variants = m.Variants, From = "game" });
                    if (m.Lines.Count == 0) continue;   // a modifier that only grants the skill: its line is the grant
                }
                if (m.From == "game" && m.Lines.Count == 0) hiddenOnly++;
                // A variant line of a base implicit's own modifier takes that implicit's place, whether it is one of the unique's "Implicits: N" lines or
                // one of its other lines (Sculpted Suffering, Rearguard).
                if ((l.Variants.Length > 0 || l.Versions.Length > 0) && l.Id is { } vid && baseImps.FindIndex(b => b.Id == vid) is var bi and >= 0)
                {
                    if (replaced.Add(vid)) baseImps[bi].Mods.Clear();
                    baseImps[bi].Mods.Add(m);
                    continue;
                }
                if (l.Implicit)
                {
                    if (m.Lines.Count == 1 && m.Lines[0].StartsWith("Grants Skill", StringComparison.Ordinal)) granted.Add(m);
                    else own.Add(m);
                    continue;
                }
                lines.Add(m);
            }
            implicits.AddRange(baseGranted);
            implicits.AddRange(granted);
            foreach (var b in baseImps) implicits.AddRange(b.Mods);
            implicits.AddRange(own);
            // CLAUDE-CHOICE(pob2-required-level-left-empty): the export form has no level line and Path of Building works it out from the base's level and
            // the modifiers' (0.8 x the highest modifier level); the base's level is not in bases.json, so RequiredLevel stays empty | IMPLIES: the
            // Uniques page shows no required level until that rule is decided (a question in the report).
            built.Add(new Pob2Built(u, baseName, baseInfo?.Class ?? "", u.RequiresLevel, variantNames, selected, implicits, lines));
        }

        // Matched to the game's uniques by name; when a name is there more than once in both, by the base's name in the game row's art or key
        // (GrandSpectrum_Ruby.dds), else in order.
        // CLAUDE-CHOICE(pob2-match-repeats): a game name on several rows with one Path of Building entry gives every row that entry (Guiding Palm x3),
        // its selected variant the one the row's art names (GuidingPalmFire.dds: "Fire"); several entries are told apart by the base name in the row's
        // art file name, else taken in file order | IMPLIES: a repeated name whose art names neither its base nor a variant gets the entries in the
        // order both list them, and Path of Building's selected variant.
        var byName = built.GroupBy(b => b.Source.Name).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var lacking = new SortedSet<string>(StringComparer.Ordinal);
        var rowsByName = file.Uniques.GroupBy(u => u.Name).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        int matched = 0, byArt = 0, variantByArt = 0;
        foreach (var (name, rows) in rowsByName)
        {
            if (!byName.TryGetValue(name, out var cands))
            {
                if (name.Length > 0) lacking.Add(name);
                continue;
            }
            used.Add(name);
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var art = Alnum(row.Art + " " + row.Key);
                var pick = cands[0];
                if (cands.Count > 1)
                {
                    var hit = cands.FirstOrDefault(cd => cd.Base.Length > 0 && art.Contains(Alnum(cd.Base), StringComparison.Ordinal));
                    if (hit != null) byArt++;
                    pick = hit ?? (cands.Count == rows.Count ? cands[i] : cands[0]);
                }
                var selected = pick.Selected;
                if (rows.Count > 1 && pick.Source.VariantNames.Count > 0)
                {
                    // The last variant whose name the art holds ("Fire" before "Fire (Pre 0.2.1 )" never matches: its letters are not all in the art).
                    var named = pick.Source.VariantNames.LastOrDefault(v => Alnum(v) is { Length: > 0 } a && art.Contains(a, StringComparison.Ordinal));
                    if (named != null)
                    {
                        variantByArt++;
                        selected = [named];
                        if (pick.Source.VersionNames.Count > 0) selected.Add(pick.Source.VersionNames[^1]);
                    }
                }
                row.Base = pick.Base;
                row.Class = pick.Class;
                row.RequiredLevel = pick.RequiredLevel;
                row.Variants = pick.Variants;
                row.SelectedVariants = selected;
                row.Implicits = pick.Implicits;
                row.Mods = pick.Mods;
                row.ModsFrom = "pob2";
                row.Note = $"base type and modifiers: Path of Building 2's {pick.Source.File}, not the game files";
                matched++;
            }
        }
        foreach (var row in file.Uniques)
            if (row.ModsFrom.Length == 0) row.Note = "base type and modifiers: not in the game files, and not in Path of Building 2's unique files";
        var extra = byName.Keys.Where(n => !used.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();

        counts["pob2Files"] = at.Files.Count - skipped.Count;
        counts["pob2FilesSkipped"] = skipped.Count;
        counts["pob2Uniques"] = parsed.Count;
        counts["pob2LinesFromGame"] = fromGame;
        counts["pob2LinesAsText"] = asText;
        counts["pob2IdsNotInGame"] = missingIds.Count;
        counts["pob2HiddenOnly"] = hiddenOnly;
        counts["pob2BaseImplicits"] = baseImplicits;
        counts["pob2BaseSkillLines"] = baseSkillLines;
        counts["pob2CharmSlotLines"] = charmLines;
        counts["pob2BaseLinesNotFound"] = baseNotFound.Count;
        counts["pob2GrantLines"] = grantLines;
        counts["withMods"] = matched;
        var sb = new StringBuilder();
        sb.Append($"{matched} with lines from Path of Building 2 ({rowsByName.Count - lacking.Count} names; {byArt} rows of a repeated name told apart by their art, ");
        sb.Append($"{variantByArt} given the variant their art names), {file.Uniques.Count - matched} without - names its files lack ({lacking.Count}): ");
        sb.Append(lacking.Count > 0 ? string.Join(" / ", lacking) : "none");
        sb.Append($"; its {parsed.Count} uniques' lines: {fromGame} worded from the game's modifiers, {asText} kept as Path of Building's text");
        if (missingIds.Count > 0) sb.Append($" ({missingIds.Count} modifier ids not in the game's files: {string.Join(", ", missingIds)})");
        sb.Append($"; {hiddenOnly} modifier lines show nothing (hidden stats only, base implicits counted)");
        if (at.Exported)
        {
            sb.Append($"; base lines: {baseImplicits} implicits, {baseSkillLines} granted skills (ItemInherentSkills), {charmLines} belts' charm slots (their base's own implicit), ");
            sb.Append($"{baseNotFound.Count} not found{(baseNotFound.Count > 0 ? ": " + string.Join(", ", baseNotFound.Take(30)) + (baseNotFound.Count > 30 ? " ..." : "") : "")}");
            sb.Append($"; {grantLines} granted-skill lines from modifiers");
        }
        sb.Append($"; entries not in the game ({extra.Count}): {(extra.Count > 0 ? string.Join(" / ", extra) : "none")}");
        sb.Append($"; read from {at.From}: {at.Files.Count - skipped.Count} files ({string.Join(", ", at.Files.Select(Path.GetFileNameWithoutExtension))})");
        if (skipped.Count > 0) sb.Append($"; FILES NOT READ ({skipped.Count}): {string.Join("; ", skipped)}");
        if (at.FetchLine.Length > 0) sb.Append("; " + at.FetchLine);
        return new Pob2Result(sb.ToString(), counts);
    }

    /// <summary>A line's variant and version numbers as the unique's names for them ("Pre 0.5.0", "Current").</summary>
    static List<string> VariantNames(Pob2Uniques.Unique u, int[] variants, int[] versions) =>
        variants.Select(n => n >= 1 && n <= u.VariantNames.Count ? u.VariantNames[n - 1] : $"variant {n}")
            .Concat(versions.Select(n => n >= 1 && n <= u.VersionNames.Count ? u.VersionNames[n - 1] : $"version {n}")).ToList();

    /// <summary>
    /// A granted skill's line as Path of Building 2 words it: "Grants Skill: Level (1-20) Bone Blast" (the skill's name from ActiveSkills, its levels
    /// from ItemExperiencePerLevel), without the level for a support or a one-level skill ("Grants Skill: Raise Shield"). Every table optional: a
    /// table that is not there or does not fit gives no lines.
    /// </summary>
    sealed class SkillLines(Context c)
    {
        readonly DatTable? _gems = c.T.Opt("SkillGems"), _effects = c.T.Opt("GemEffects"), _granted = c.T.Opt("GrantedEffects"), _active = c.T.Opt("ActiveSkills");
        Dictionary<int, int>? _levels;

        public string? Line(int gem)
        {
            if (_gems is null || _effects is null || _granted is null || _active is null || gem < 0 || gem >= _gems.Rows) return null;
            if (_levels is null)
            {
                _levels = [];
                if (c.T.Opt("ItemExperiencePerLevel") is { } exp)
                    for (var r = 0; r < exp.Rows; r++)
                        if (exp.Ref(r, "ItemExperienceType") is { } ty) _levels[ty] = _levels.GetValueOrDefault(ty) + 1;
            }
            var ge = _gems.Refs(gem, "GemEffects");
            if (ge.Length == 0 || ge[0] >= _effects.Rows || _effects.Ref(ge[0], "GrantedEffect") is not { } gr || gr >= _granted.Rows) return null;
            if (_granted.Ref(gr, "ActiveSkill") is not { } a || a >= _active.Rows || _active.Str(a, "DisplayedName") is not { Length: > 0 } name) return null;
            var max = _granted.Bool(gr, "IsSupport") ? 1 : _gems.Ref(gem, "ItemExperienceType") is { } t && _levels.TryGetValue(t, out var n) && n > 0 ? n : 1;
            return "Grants Skill: " + (max == 1 ? "" : $"Level (1-{max}) ") + name;
        }

        /// <summary>The modifiers that grant a skill (ModGrantedSkills: Mods row -> line).</summary>
        public Dictionary<int, string> ModGrants()
        {
            var lines = new Dictionary<int, string>();
            if (c.T.Opt("ModGrantedSkills") is not { } mgs) return lines;
            for (var r = 0; r < mgs.Rows; r++)
                if (mgs.Ref(r, "Mod") is { } mod && mgs.Ref(r, "Skill") is { } g && Line(g) is { } line) lines.TryAdd(mod, line);
            return lines;
        }

        /// <summary>The skills a base grants by itself (ItemInherentSkills: BaseItemTypes.Id -> lines).</summary>
        public Dictionary<string, List<string>> BaseGrants()
        {
            var lines = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (c.T.Opt("ItemInherentSkills") is not { } iis || c.T.Opt("BaseItemTypes") is not { } bit) return lines;
            for (var r = 0; r < iis.Rows; r++)
            {
                if (iis.Ref(r, "BaseItemType") is not { } b || b >= bit.Rows) continue;
                var list = iis.Refs(r, "SkillsGranted").Select(Line).OfType<string>().ToList();
                if (list.Count > 0) (lines.TryGetValue(bit.Str(b, "Id"), out var l) ? l : lines[bit.Str(b, "Id")] = []).AddRange(list);
            }
            return lines;
        }
    }
}
