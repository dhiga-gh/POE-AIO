using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.Poe2Db;

/// <summary>
/// The launch-day check (Dillon 12-06 17:33, D-81: "the big one for me is like the modifiers and the bases. We want to make sure that we have those
/// right. So when items drop, we're pulling the right things."): poe2db's saved class pages against data/game (modifiers.json, bases.json, from the
/// game's own files) - what poe2db has that we lack, what we have that it lacks, and names / values that differ. No request: the pages as saved.
/// Modifiers: each page's Base list (the prefixes and suffixes, "normal"). A tier is matched as the weights are (Poe2DbPages.Matcher); one that is not
/// is tried again on generation, level and families alone - found that way it is a difference (its name or text), not a lack. Ours on a page: the
/// game's affixes of the page's domain that roll on at least one of the page's bases (the first spawn tag a base has decides, as in the game).
/// Bases: by name per item class (the class's attribute pages together): level (poe2db's level requirement against our drop level), attributes and
/// implicit lines.
/// Set aside, each in one counted line rather than a line per item: poe2db's radius-jewel wording ("Notable Passive Skills in Radius also grant ...",
/// which the game's lines do not carry), poe2db's "Grants Skill: ..." and hidden-stat implicit lines (our implicit lines carry neither), and bases only
/// for uniques or not for players ("[DNT]").
/// CLAUDE-CHOICE(compare-bases-by-name): bases are matched by name within an item class, and a base whose game id holds "Unique" counts as only for
/// uniques (its tiers and the base itself grouped in one line) | IMPLIES: two bases of one name in a class are compared as the best-agreeing pair; a
/// unique-only base without "Unique" in its id shows as an ordinary one.
/// </summary>
public static class Poe2DbCompare
{
    public sealed record Diff(string Kind, string Where, string What);

    public sealed class Result
    {
        public int Pages, PoeTiers, Matched, MatchedLoose, PoeLacksOurs, OursLacking, TierDiffs;
        public int PoeBases, OurBases, BasesMatched, BasesOursLacking, BasesPoeLacking, BaseDiffs;
        public int RadiusWording, UniqueOnlyTiers, GrantsSkillLines, HiddenStatLines, BasesSetAside;
        public List<string> DomainFromTiers = [], PagesSkipped = [];
        public List<Diff> Diffs = [];
        public List<string> CountLines() =>
        [
            $"pages: {Pages} class pages (saved in data/cache/poe2db)",
            $"modifiers (the Base list, prefixes and suffixes): poe2db {PoeTiers:N0} tiers; {Matched:N0} matched to ours, {MatchedLoose:N0} matched only on " +
            $"generation, level and families; poe2db has / we lack {OursLacking:N0}; we have / poe2db lacks {PoeLacksOurs:N0}; names or text differ {TierDiffs:N0}",
            $"bases: poe2db {PoeBases:N0}, ours (the same classes) {OurBases:N0}; matched {BasesMatched:N0}; poe2db has / we lack {BasesOursLacking:N0}; " +
            $"we have / poe2db lacks {BasesPoeLacking:N0} (and {BasesSetAside:N0} only for uniques or [DNT], grouped); level, attributes or implicits differ {BaseDiffs:N0}",
            $"set aside: {RadiusWording:N0} tiers in poe2db's radius-jewel wording (\"... Passive Skills in Radius also grant\", otherwise the same); " +
            $"{UniqueOnlyTiers:N0} of our tiers that roll on a page only through a unique-only base (grouped per page); {GrantsSkillLines:N0} \"Grants Skill\" " +
            $"and {HiddenStatLines:N0} hidden-stat implicit lines of poe2db's",
            DomainFromTiers.Count == 0 ? "every page names its mod domain" : $"no mod domain on the page, taken from its matched tiers: {string.Join(", ", DomainFromTiers)}",
            PagesSkipped.Count == 0 ? "no page left out of \"we have / poe2db lacks\"" : $"left out of \"we have / poe2db lacks\": {string.Join("; ", PagesSkipped)}",
        ];
    }

    public const string PoeHas = "poe2db has, we lack", OursHas = "we have, poe2db lacks", Differs = "differs";

    public static Result Run(ModifiersFile mods, BasesFile bases)
    {
        var r = new Result();
        var matcher = new Poe2DbPages.Matcher(mods);
        var pages = Poe2DbSite.ClassPages().Select(Poe2DbPages.Read).OfType<Poe2DbPages.ClassPage>().ToList();
        r.Pages = pages.Count;
        var basesByClass = bases.Bases.GroupBy(b => b.Class, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var page in pages)
        {
            var domain = mods.Domains.GetValueOrDefault(page.DomainId, "");
            if (domain.Length == 0)
            {
                // Flask and charm pages carry no ModDomainsID: the domain most of their matched tiers have.
                domain = page.Mods.Where(e => e.List == "normal").Select(e => matcher.Match(e, out _)?.Domain).OfType<string>()
                             .GroupBy(d => d).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
                if (domain.Length > 0) r.DomainFromTiers.Add($"{page.Page} ({domain})");
                else r.PagesSkipped.Add($"{page.Page} (no mod domain on the page and no matched tier)");
            }
            var ourClassBases = basesByClass.GetValueOrDefault(page.ItemClass) ?? [];
            var pageBaseNames = page.Bases.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
            // An armour attribute page's own bases: poe2db's attribute pages each list the whole class's bases, so ours are taken by their
            // attribute type (ModWeights.AttrOf) where the page is split.
            var onPage = ourClassBases.Where(b => pageBaseNames.Contains(b.Name) && (page.Attr.Length == 0 || ModWeights.AttrOf(b.Tags) == page.Attr)).ToList();
            if (onPage.Count == 0) onPage = ourClassBases.Where(b => page.Attr.Length == 0 || ModWeights.AttrOf(b.Tags) == page.Attr).ToList();
            // A base's own page (Ruby, Vase Relic, Abyss Tablet) lists its neighbours too: only that base counts.
            if (page.BaseName.Length > 0 && ourClassBases.Where(b => b.Name == page.BaseName).ToList() is { Count: > 0 } own) onPage = own;
            var uniqueOnly = onPage.Where(UniqueOnly).ToList();
            onPage = onPage.Where(b => !UniqueOnly(b)).ToList();
            var viaUnique = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in page.Mods.Where(e => e.List == "normal"))
            {
                r.PoeTiers++;
                var where = $"{page.Page}: {e.Name} (level {e.Level})";
                if (matcher.Match(e, out _) is { } m)
                {
                    r.Matched++;
                    seen.Add(m.Id);
                    if (Poe2DbPages.Matcher.HasRadiusWording(e)) r.RadiusWording++;
                    if (!Poe2DbPages.Matcher.SameText(m, e))
                    {
                        r.TierDiffs++;
                        r.Diffs.Add(new Diff(Differs, where + $" = {m.Id}", $"text: poe2db \"{Flat(e.Text)}\", ours \"{string.Join(" / ", m.Lines)}\""));
                    }
                    continue;
                }
                if (matcher.MatchLoose(e, out _) is { } lm)
                {
                    r.MatchedLoose++;
                    seen.Add(lm.Id);
                    r.TierDiffs++;
                    var parts = new List<string>();
                    if (lm.Name != e.Name) parts.Add($"name: poe2db \"{e.Name}\", ours \"{lm.Name}\"");
                    if (!Poe2DbPages.Matcher.SameText(lm, e)) parts.Add($"text: poe2db \"{Flat(e.Text)}\", ours \"{string.Join(" / ", lm.Lines)}\"");
                    if (!lm.Spawn.Select(s => s.Tag).SequenceEqual(e.Spawn)) parts.Add($"spawn tags: poe2db {string.Join(",", e.Spawn)}, ours {string.Join(",", lm.Spawn.Select(s => s.Tag))}");
                    r.Diffs.Add(new Diff(Differs, where + $" = {lm.Id}", parts.Count > 0 ? string.Join("; ", parts) : "families matched only"));
                    continue;
                }
                r.OursLacking++;
                r.Diffs.Add(new Diff(PoeHas, where, $"{GenName(mods, e.GenId)} {Flat(e.Text)} [{string.Join(",", e.Families)}]"));
            }
            foreach (var m in mods.Mods)
            {
                if (domain.Length == 0 || m.Domain != domain || m.Generation is not ("prefix" or "suffix") || m.EssenceOnly || !m.Rolls || seen.Contains(m.Id)) continue;
                if (!onPage.Any(b => RollsOn(m, b)))
                {
                    if (uniqueOnly.Any(b => RollsOn(m, b))) { viaUnique.Add(m.Id); r.UniqueOnlyTiers++; }
                    continue;
                }
                r.PoeLacksOurs++;
                r.Diffs.Add(new Diff(OursHas, $"{page.Page}: {m.Id} {m.Name} (level {m.Level})", string.Join(" / ", m.Lines)));
            }
            if (viaUnique.Count > 0)
                r.Diffs.Add(new Diff(OursHas, $"{page.Page}: {viaUnique.Count} tiers through unique-only bases only (grouped)",
                    $"{string.Join(", ", uniqueOnly.Select(b => b.Name).Distinct())}: {string.Join(", ", viaUnique.Take(12))}{(viaUnique.Count > 12 ? " ..." : "")}"));
        }

        // Bases, per item class: the class's pages together (an armour class's attribute pages each list their own bases).
        foreach (var cls in pages.GroupBy(p => p.ItemClass, StringComparer.OrdinalIgnoreCase))
        {
            var theirs = cls.SelectMany(p => p.Bases).GroupBy(b => b.Name, StringComparer.Ordinal).Select(g => g.First()).ToList();
            var ours = (basesByClass.GetValueOrDefault(cls.Key) ?? []).GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            r.PoeBases += theirs.Count;
            r.OurBases += ours.Count;
            var theirNames = theirs.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var t in theirs)
            {
                if (!ours.TryGetValue(t.Name, out var same))
                {
                    r.BasesOursLacking++;
                    r.Diffs.Add(new Diff(PoeHas, $"{cls.Key}: base {t.Name}", $"level {t.Level}, {t.Str}/{t.Dex}/{t.Int} str/dex/int, implicits: {Implicits(t.Implicits)}"));
                    continue;
                }
                r.BasesMatched++;
                // A name the game uses twice (a quest or unused copy): the one that agrees best is compared.
                var o = same.OrderBy(b => BaseDiffs(t, b, null).Count).First();
                if (BaseDiffs(t, o, r) is { Count: > 0 } d)
                {
                    r.BaseDiffs++;
                    r.Diffs.Add(new Diff(Differs, $"{cls.Key}: base {t.Name} = {o.Id}", string.Join("; ", d)));
                }
            }
            var setAside = new List<string>();
            foreach (var (name, list) in ours)
            {
                if (theirNames.Contains(name)) continue;
                if (list.All(UniqueOnly) || name.StartsWith("[DNT]", StringComparison.Ordinal)) { setAside.Add(name); r.BasesSetAside++; continue; }
                r.BasesPoeLacking++;
                r.Diffs.Add(new Diff(OursHas, $"{cls.Key}: base {name}", $"{list[0].Id}, drop level {list[0].DropLevel}"));
            }
            if (setAside.Count > 0)
                r.Diffs.Add(new Diff(OursHas, $"{cls.Key}: {setAside.Count} bases only for uniques or [DNT] (grouped)", string.Join(", ", setAside)));
        }
        return r;
    }

    /// <summary>The game's rule: the first spawn tag the base has decides; the mod rolls when that weight is above 0.</summary>
    static bool RollsOn(ModInfo m, BaseInfo b)
    {
        foreach (var s in m.Spawn)
            if (b.Tags.Contains(s.Tag)) return s.Weight > 0;
        return false;
    }

    static List<string> BaseDiffs(Poe2DbPages.BaseEntry t, BaseInfo o, Result? counts)
    {
        var d = new List<string>();
        // CLAUDE-CHOICE(base-level-compare): poe2db's level requirement (1 when it shows none) is compared with our drop level | IMPLIES: a base whose
        // drop level and level requirement truly differ in the game shows here as a difference to look at.
        if (t.Level != Math.Max(1, o.DropLevel)) d.Add($"level: poe2db {t.Level}, ours {o.DropLevel}");
        if ((t.Str, t.Dex, t.Int) != (o.Requirements.Str, o.Requirements.Dex, o.Requirements.Int))
            d.Add($"attributes: poe2db {t.Str}/{t.Dex}/{t.Int}, ours {o.Requirements.Str}/{o.Requirements.Dex}/{o.Requirements.Int}");
        var ours = o.ImplicitLines.SelectMany(l => Poe2DbPages.Text(l).Split('\n')).ToList();
        var theirs = new List<string>();
        foreach (var l in t.Implicits.SelectMany(l => l.Split('\n')))
        {
            if (l.StartsWith("Grants Skill:", StringComparison.Ordinal)) { if (counts != null) counts.GrantsSkillLines++; continue; }
            if (HiddenStat.IsMatch(l)) { if (counts != null) counts.HiddenStatLines++; continue; }
            theirs.Add(l);
        }
        if (!ours.SequenceEqual(theirs)) d.Add($"implicits: poe2db {Implicits(theirs)}, ours {Implicits(ours)}");
        return d;
    }

    /// <summary>A base only for uniques: its game id holds "Unique" (Metadata/.../FourShieldStrDexUnique1VerisiumUnique3).</summary>
    static bool UniqueOnly(BaseInfo b) => b.Id.Contains("Unique", StringComparison.Ordinal);

    /// <summary>poe2db's hidden-stat line: a raw stat id and its value ("local weapon implicit hidden added maximum chaos damage [19]").</summary>
    static readonly System.Text.RegularExpressions.Regex HiddenStat = new(@"^[a-z][a-z0-9_ %+-]*\[[^\]]*\]$");

    static string Implicits(List<string> lines) => lines.Count == 0 ? "none" : string.Join(" / ", lines.Select(Flat));
    static string Flat(string s) => s.Replace("\n", " / ");
    static string GenName(ModifiersFile mods, string genId) => mods.GenerationTypes.GetValueOrDefault(genId, genId);
}
