using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Poe2Db;

/// <summary>
/// poe2db's saved pages read locally (no request here): the index's class links, a class page's modifier tiers (the inline "new ModsView({...})"
/// JSON: per tier its affix name, level, generation type, families, text, spawn tags, weight "DropChance", and for some lists the game's id "Code")
/// and its bases (the page's "Item" tab: per base its name, level and attribute requirements and implicit lines).
/// </summary>
public static partial class Poe2DbPages
{
    /// <summary>One modifier tier on a class page. List: the ModsView list it is in ("normal" = the Base list of prefixes and suffixes, "desecrated",
    /// "corrupted", "essence" ...). Code: the game's modifier id when poe2db gives it (essences and a few others), else "". Weight: DropChance, null when
    /// it is 0 or missing.
    /// CLAUDE-CHOICE(poe2db-weight-0-is-none): a DropChance of 0 or none (the flask and charm pages, the essence lists, the jewels' "liquid" lists) is
    /// no weight, not 0 | IMPLIES: whether a mod rolls at all comes from the game's own spawn data; poe2db's weights only rank the mods that do.
    /// CLAUDE-CHOICE(poe2db-weight-lists): every ModsView list but the socketed runes (socketable / bonded) gives weights - the Base list's estimates,
    /// and the corrupted, desecrated, breach ... lists' 1 (not estimated) | IMPLIES: a desecrated or corrupted tier shows "not estimated", never blank.</summary>
    public sealed record ModEntry(string List, string Code, string Name, int Level, string GenId, string[] Families, int? Weight, string Text, string[] Spawn);

    /// <summary>One base on a class page: its name, its page name (href), its level requirement (1 when none is shown), its attribute requirements and
    /// implicit lines (plain).</summary>
    public sealed record BaseEntry(string Name, string Href, int Level, int Str, int Dex, int Int, List<string> Implicits);

    /// <summary>A class page read: its name ("Body_Armours_str"), the game's item class (ModsView's ItemClassesCode: "Body Armour"), the armour
    /// attribute type poe2db splits it by ("str_dex"; "" when it does not), the one base the page is about when it is a base's page
    /// (ModsView's BaseItemName: "Ruby", "Vase Relic"; "" for a whole class), the mod domain id, its tiers and the bases it lists.</summary>
    public sealed record ClassPage(string Page, string ItemClass, string Attr, string BaseName, string DomainId, List<ModEntry> Mods, List<BaseEntry> Bases);

    /// <summary>The lists that are not modifiers (runes and soul cores socketed, "socketable" / "bonded").</summary>
    static readonly HashSet<string> NotMods = ["socketable", "bonded"];

    public static bool HasModsView(string html) => html.Contains("new ModsView(", StringComparison.Ordinal);

    /// <summary>The index's links to class pages' Modifiers Calc ("/us/Bows#ModifiersCalc", "Abyss_Tablet#ModifiersCalc"), page names in order, once each.</summary>
    public static List<string> ClassPageLinks(string html) =>
        ClassLink().Matches(html).Select(m => m.Groups[1].Value).Distinct().ToList();

    [GeneratedRegex(@"href=""(?:/us/)?([A-Za-z0-9_\-]+)#ModifiersCalc""")]
    private static partial Regex ClassLink();

    /// <summary>A saved class page read, or null when it is not saved or holds no ModsView.</summary>
    public static ClassPage? Read(string page)
    {
        if (Poe2DbSite.ReadPage(page) is not { } html) return null;
        try { return Parse(page, html); }
        catch (Exception ex) when (ex is JsonException or FormatException or OverflowException or InvalidOperationException)
        {
            Log.Warn($"poe2db: the saved page {page} not read ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }

    public static ClassPage? Parse(string page, string html)
    {
        if (ModsViewJson(html) is not { } json) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var opt = root.TryGetProperty("opt", out var o) ? o : default;
        var itemClass = J.Str(opt, "ItemClassesCode");
        var domain = opt.ValueKind == JsonValueKind.Object && opt.TryGetProperty("ModDomainsID", out var d) ? Plain(d) : "";
        // CLAUDE-CHOICE(poe2db-attr-from-page-name): the attribute type is the page name's tail after the class ("Body_Armours_str_dex" ->
        // "str_dex"; ModsView's own "attr" holds only poe2db's numbers, 38-44) | IMPLIES: an armour page poe2db names otherwise reads as unsplit.
        var attr = AttrTail().Match(page) is { Success: true } t ? t.Groups[1].Value : "";
        var mods = new List<ModEntry>();
        foreach (var list in root.EnumerateObject())
        {
            if (list.Value.ValueKind != JsonValueKind.Array || NotMods.Contains(list.Name)) continue;
            foreach (var m in list.Value.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object) continue;
                var families = m.TryGetProperty("ModFamilyList", out var f) && f.ValueKind == JsonValueKind.Array
                    ? f.EnumerateArray().Select(Plain).ToArray() : [];
                var spawn = m.TryGetProperty("spawn_no", out var sp) && sp.ValueKind == JsonValueKind.Array ? sp.EnumerateArray().Select(Plain).ToArray() : [];
                mods.Add(new ModEntry(list.Name, J.Str(m, "Code"), Text(J.Str(m, "Name")), (int)(J.Num(m, "Level") ?? 0),
                    m.TryGetProperty("ModGenerationTypeID", out var g) ? Plain(g) : "", families, J.Num(m, "DropChance") is double dc && dc >= 1 ? (int)Math.Min(dc, int.MaxValue) : null, Text(J.Str(m, "str")), spawn));
            }
        }
        return new ClassPage(page, itemClass, attr, J.Str(opt, "BaseItemName"), domain, mods, Bases(html));
    }

    [GeneratedRegex("_((?:str|dex|int)(?:_(?:str|dex|int))*)$")]
    private static partial Regex AttrTail();

    static string Plain(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString() ?? "",
        JsonValueKind.Number => e.GetRawText(),
        _ => "",
    };

    /// <summary>The JSON object inside "new ModsView(...)": the braces counted, strings skipped.</summary>
    public static string? ModsViewJson(string html)
    {
        var i = html.IndexOf("new ModsView(", StringComparison.Ordinal);
        if (i < 0) return null;
        i += "new ModsView(".Length;
        if (i >= html.Length || html[i] != '{') return null;
        int depth = 0;
        bool inString = false, escaped = false;
        for (var j = i; j < html.Length; j++)
        {
            var c = html[j];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return html[i..(j + 1)];
        }
        return null;
    }

    /// <summary>A poe2db text as plain words: line breaks kept as "\n", tags dropped, entities decoded, the long dash as "-", spaces single.</summary>
    public static string Text(string html)
    {
        var s = LineBreak().Replace(html, "\n");
        s = Tag().Replace(s, "");
        s = WebUtility.HtmlDecode(s).Replace('—', '-').Replace('–', '-').Replace(' ', ' ');
        return string.Join("\n", s.Split('\n').Select(l => Spaces().Replace(l, " ").Trim()).Where(l => l.Length > 0));
    }

    [GeneratedRegex("<br\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();
    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();
    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();

    /// <summary>The page's bases: the cards of its "Item" tab (the tab-pane whose header reads "... Item /N").</summary>
    public static List<BaseEntry> Bases(string html)
    {
        var list = new List<BaseEntry>();
        var header = ItemHeader().Match(html);
        if (!header.Success) return list;
        var start = html.LastIndexOf("class=\"tab-pane", header.Index, StringComparison.Ordinal);
        var end = html.IndexOf("class=\"tab-pane", header.Index, StringComparison.Ordinal);
        var pane = html[(start < 0 ? header.Index : start)..(end < 0 ? html.Length : end)];
        var cards = pane.Split("<div class=\"col\">");
        foreach (var card in cards.Skip(1))
        {
            var link = BaseLink().Matches(card).FirstOrDefault(m => Text(m.Groups[2].Value).Length > 0);
            if (link is null) continue;
            var name = Text(link.Groups[2].Value);
            var req = RequiresBlock().Match(card) is { Success: true } rb ? Text(rb.Groups[1].Value) : "";
            int Req(string what) => Regex.Match(req, (what == "Level" ? "Level (\\d+)" : $"(\\d+) {what}")) is { Success: true } x
                && int.TryParse(x.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
            var level = Req("Level");
            var implicits = ImplicitMod().Matches(card).Select(m => Text(m.Groups[1].Value)).Where(l => l.Length > 0).ToList();
            list.Add(new BaseEntry(name, link.Groups[1].Value, level == 0 ? 1 : level, Req("Str"), Req("Dex"), Req("Int"), implicits));
        }
        return list;
    }

    [GeneratedRegex("<h5 class=\"card-header\">[^<]*Item /\\d+")]
    private static partial Regex ItemHeader();
    [GeneratedRegex("<a class=\"whiteitem[^\"]*\"[^>]*href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline)]
    private static partial Regex BaseLink();
    [GeneratedRegex("<div class=\"requirements\">(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex RequiresBlock();
    [GeneratedRegex("<div class=\"implicitMod\">(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex ImplicitMod();

    /// <summary>
    /// poe2db's tiers matched to the game's modifier ids (data/game/modifiers.json). A tier with a Code is its id; the others are matched on their
    /// generation type, level, affix name and families, then (when that leaves more than one) their text and spawn tags.
    /// CLAUDE-CHOICE(poe2db-match-key): generation + level + affix name + families, ties broken by the text and then the spawn tag list | IMPLIES: a tier
    /// poe2db words or names differently is not matched (the compare lists it) rather than matched to a neighbour.
    /// </summary>
    public sealed class Matcher
    {
        readonly Dictionary<string, ModInfo> _byId;
        readonly Dictionary<string, List<ModInfo>> _byKey = [];
        readonly Dictionary<string, List<ModInfo>> _byLoose = [];
        readonly Dictionary<string, string> _genIds;

        public Matcher(ModifiersFile mods)
        {
            _byId = mods.Mods.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
            _genIds = mods.GenerationTypes.ToDictionary(kv => kv.Value, kv => kv.Key);
            foreach (var m in mods.Mods)
            {
                var gen = _genIds.GetValueOrDefault(m.Generation, m.Generation);
                Add(_byKey, Key(gen, m.Level, m.Name, m.Families), m);
                Add(_byLoose, Loose(gen, m.Level, m.Families), m);
            }
        }

        static void Add(Dictionary<string, List<ModInfo>> map, string key, ModInfo m)
        {
            if (!map.TryGetValue(key, out var l)) map[key] = l = [];
            l.Add(m);
        }

        static string Key(string gen, int level, string name, IEnumerable<string> families) => $"{gen}|{level}|{name}|{Loose("", 0, families)}";
        static string Loose(string gen, int level, IEnumerable<string> families) => $"{gen}|{level}|{string.Join(",", families.Order(StringComparer.Ordinal))}";

        public ModInfo? ById(string id) => _byId.GetValueOrDefault(id);

        /// <summary>The game's modifier for a tier, or null (Ambiguous true when several fit equally).</summary>
        public ModInfo? Match(ModEntry e, out bool ambiguous)
        {
            ambiguous = false;
            if (e.Code.Length > 0) return _byId.GetValueOrDefault(e.Code);
            // The corrupted list gives the game's id as its "Name" ("CorruptionAdditionalAmmo1"); an affix name is never an id.
            if (_byId.TryGetValue(e.Name, out var named)) return named;
            return Pick(_byKey.GetValueOrDefault(Key(e.GenId, e.Level, e.Name, e.Families)), e, out ambiguous);
        }

        /// <summary>A looser match for the compare (generation, level and families only; the text and spawn tags break ties): a tier poe2db names
        /// differently.</summary>
        public ModInfo? MatchLoose(ModEntry e, out bool ambiguous) => Pick(_byLoose.GetValueOrDefault(Loose(e.GenId, e.Level, e.Families)), e, out ambiguous);

        static ModInfo? Pick(List<ModInfo>? found, ModEntry e, out bool ambiguous)
        {
            ambiguous = false;
            if (found is null || found.Count == 0) return null;
            if (found.Count == 1) return found[0];
            var byText = found.Where(m => SameText(m, e)).ToList();
            if (byText.Count == 1) return byText[0];
            var pool = byText.Count > 0 ? byText : found;
            var bySpawn = pool.Where(m => m.Spawn.Select(s => s.Tag).SequenceEqual(e.Spawn)).ToList();
            if (bySpawn.Count == 1) return bySpawn[0];
            ambiguous = true;
            return null;
        }

        /// <summary>The same lines, in any order (poe2db orders a hybrid tier's lines by its stats, the game by its description: "+(10-20) to
        /// Accuracy Rating / 5% increased Light Radius" against "5% increased Light Radius / +(10-20) to Accuracy Rating").</summary>
        /// The radius jewels' prefix poe2db writes and the game's lines do not ("Notable Passive Skills in Radius also grant ...") is set aside.
        public static bool SameText(ModInfo m, ModEntry e) =>
            Text(string.Join("<br>", m.Lines)).Split('\n').Order(StringComparer.Ordinal)
                .SequenceEqual(e.Text.Split('\n').Select(WithoutRadius).Order(StringComparer.Ordinal));

        public static bool HasRadiusWording(ModEntry e) => RadiusPrefix().IsMatch(e.Text);
        static string WithoutRadius(string line) => RadiusPrefix().Replace(line, "");
    }

    [GeneratedRegex("^(?:Small|Notable) Passive Skills in Radius also grant ", RegexOptions.Multiline)]
    private static partial Regex RadiusPrefix();
}
