using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PoE2PriceTool.Monitoring;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Live;

/// <summary>
/// One line of what a search asks for. Part: "item" (its name or base), "sellers", "filter" (a filter group's line), "stats" (a stat group's line).
/// Heading: a group's title, its lines follow it. Off: the site has the line (or its group) switched off, so it is not searched.
/// </summary>
public sealed record SearchLine(string Text, string Part, bool Heading = false, bool Off = false);

/// <summary>
/// What a trade search asks for, read from its id, in the trade site's own words - Dillon 12-06 05:09: "when you're looking at live search, it'd be great
/// if on this left panel, maybe it showed you exactly what you're searching for. It just showed the stats of what you're searching for with all the
/// things that you've checked, sort of thing. That way you can see."
/// A search id is its query (MonitorService.DecodeQuery, VERIFIED 12-06); the filters' labels and option texts come from the site's filter list
/// (data/cache/trade-filters.json) and each stat's text from its stat list (data/cache/trade-stats.json), the copies the app keeps of both.
/// </summary>
public sealed class SearchText
{
    readonly Dictionary<string, string> _groupTitles = [];
    readonly Dictionary<string, string> _filterTexts = [];
    readonly Dictionary<string, Dictionary<string, string>> _optionTexts = [];
    readonly Dictionary<string, (string Text, string Kind)> _stats = [];

    static SearchText? _loaded;
    static DateTime _failedAt = DateTime.MinValue;
    static readonly Lock LoadLock = new();

    /// <summary>
    /// The site's filter list and stat list, read once from the app's copies of them; null while either is not there yet (the app writes them when it
    /// starts - a search's lines are then shown with the site's ids, and read again later). After a failed read it waits a minute before reading again.
    /// </summary>
    public static SearchText? Labels()
    {
        lock (LoadLock)
        {
            if (_loaded is not null) return _loaded;
            if (DateTime.UtcNow - _failedAt < TimeSpan.FromMinutes(1)) return null;
            var filters = Paths.Data("cache", "trade-filters.json");
            var stats = Paths.Data("cache", "trade-stats.json");
            if (!File.Exists(filters) || !File.Exists(stats)) return null;
            try
            {
                var labels = new SearchText();
                using (var doc = JsonDocument.Parse(File.ReadAllText(filters))) labels.ReadFilters(doc.RootElement);
                using (var doc = JsonDocument.Parse(File.ReadAllText(stats))) labels.ReadStats(doc.RootElement);
                return _loaded = labels;
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                _failedAt = DateTime.UtcNow;
                Log.Warn($"The trade site's filter and stat lists could not be read for a search's lines ({ex.Message}); its ids are shown instead.");
                return null;
            }
        }
    }

    void ReadFilters(JsonElement root)
    {
        foreach (var group in root.GetProperty("result").EnumerateArray())
        {
            var g = J.Str(group, "id");
            if (g.Length == 0) continue;
            var title = J.Str(group, "title");
            if (title.Length > 0) _groupTitles[g] = title;
            if (!group.TryGetProperty("filters", out var list) || list.ValueKind != JsonValueKind.Array) continue;
            foreach (var f in list.EnumerateArray())
            {
                var id = J.Str(f, "id");
                if (id.Length == 0) continue;
                var text = J.Str(f, "text");
                if (text.Length > 0) _filterTexts[g + "." + id] = text;
                if (f.TryGetProperty("option", out var opt) && opt.ValueKind == JsonValueKind.Object &&
                    opt.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array)
                {
                    var texts = new Dictionary<string, string>();
                    foreach (var o in options.EnumerateArray())
                        if (o.TryGetProperty("id", out var oid)) texts[Key(oid)] = J.Str(o, "text");
                    _optionTexts[g + "." + id] = texts;
                }
            }
        }
    }

    void ReadStats(JsonElement root)
    {
        foreach (var group in root.GetProperty("result").EnumerateArray())
        {
            var kind = J.Str(group, "label");
            if (!group.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) continue;
            foreach (var e in entries.EnumerateArray())
            {
                var id = J.Str(e, "id");
                var text = J.Str(e, "text");
                if (id.Length > 0 && text.Length > 0) _stats.TryAdd(id, (text, kind));
            }
        }
    }

    /// <summary>A stat's text and its kind ("Explicit", "Pseudo", "Augment" ...) by its id ("explicit.stat_3299347043"), or null when the list has none.</summary>
    public (string Text, string Kind)? Stat(string id) => _stats.TryGetValue(id, out var s) ? s : null;

    /// <summary>An option's id as the filter list writes it: a string as itself, true / false / null as those words.</summary>
    static string Key(JsonElement id) => id.ValueKind == JsonValueKind.String ? id.GetString() ?? "" : id.GetRawText();

    static string Key(JsonNode? id) =>
        id is null ? "null" : id is JsonValue v && v.TryGetValue<string>(out var s) ? s : id.ToJsonString();

    /// <summary>
    /// What the search asks for, line by line; Labelled is false when the site's lists were not there to name the lines (they show ids, and the caller
    /// asks again later). An id the app cannot read (the site's older short ids) gives one line saying so.
    /// </summary>
    public static (IReadOnlyList<SearchLine> Lines, bool Labelled) Describe(string searchId)
    {
        JsonObject query;
        try { query = MonitorService.DecodeQuery(searchId); }
        catch (FormatException)
        {
            return (new List<SearchLine> { new SearchLine("The search id cannot be read (the site's older short ids), so what it searches for cannot be shown here; " +
                "Open in browser shows it on the trade site.", "item") }, true);
        }
        var labels = Labels();
        return (Lines(query, labels), labels is not null);
    }

    /// <summary>The lines of a query (see Describe); labels null = the site's ids as they are.</summary>
    public static List<SearchLine> Lines(JsonObject query, SearchText? labels)
    {
        var lines = new List<SearchLine>();

        // The item: its name (a unique's), its base, and the words typed in the site's search box.
        var name = Option(query["name"]);
        var type = Option(query["type"]);
        var term = Option(query["term"]);
        if (name.Length > 0) lines.Add(new SearchLine("Name: " + name, "item"));
        if (type.Length > 0) lines.Add(new SearchLine("Base: " + type, "item"));
        if (term.Length > 0) lines.Add(new SearchLine("Search words: " + term, "item"));

        var status = query["status"] is JsonObject st ? Option(st["option"]) : "";
        lines.Add(new SearchLine("Sellers: " + LiveSearchService.SellersLabel(status), "sellers"));

        // The filter groups (type, equipment, requirements, endgame, miscellaneous, trade), in the order the search has them.
        if (query["filters"] is JsonObject groups)
            foreach (var (groupId, groupNode) in groups)
            {
                if (groupNode is not JsonObject group || group["filters"] is not JsonObject filters || filters.Count == 0) continue;
                var groupOff = IsOff(group);
                var title = labels?._groupTitles.GetValueOrDefault(groupId) ?? groupId;
                // CLAUDE-CHOICE(search-lines-off): a group or line the site has switched off is still listed, marked "(off)" and greyed, so he sees
                // everything the search holds and which parts it does not search by.
                lines.Add(new SearchLine(title + (groupOff ? " (off)" : ""), "filter", Heading: true, Off: groupOff));
                foreach (var (filterId, value) in filters)
                {
                    var key = groupId + "." + filterId;
                    var label = labels?._filterTexts.GetValueOrDefault(key) ?? filterId;
                    var options = labels?._optionTexts.GetValueOrDefault(key);
                    var off = groupOff || IsOff(value);
                    lines.Add(new SearchLine($"{label}: {FilterValue(value, options)}" + (off && !groupOff ? " (off)" : ""), "filter", Off: off));
                }
            }

        // The stat groups: "and" (every line), "count" (at least so many of them), "not" (none of them), "weight" (their weighted sum) ...
        if (query["stats"] is JsonArray statGroups)
            foreach (var groupNode in statGroups)
            {
                if (groupNode is not JsonObject group || group["filters"] is not JsonArray filters || filters.Count == 0) continue;
                var groupOff = IsOff(group);
                var kind = Option(group["type"]);
                var range = Range(group["value"] as JsonObject);
                // CLAUDE-CHOICE(stat-group-titles): the site's group types in words - "All of these", "At least N of these" (count, its min and max),
                // "None of these", "Weighted sum" (weight, its total's range), "If present" (if); another type shows as the site names it.
                var title = kind switch
                {
                    "and" or "" => "Stats: all of these",
                    "count" => "Stats: " + CountWords(group["value"] as JsonObject),
                    "not" => "Stats: none of these",
                    "if" => "Stats: if present",
                    "weight" or "weight2" => "Stats: weighted sum" + (range.Length > 0 ? " " + range : ""),
                    _ => "Stats: " + kind + (range.Length > 0 ? " " + range : ""),
                };
                lines.Add(new SearchLine(title + (groupOff ? " (off)" : ""), "stats", Heading: true, Off: groupOff));
                foreach (var f in filters)
                {
                    if (f is not JsonObject filter) continue;
                    var id = Option(filter["id"]);
                    var known = labels?.Stat(id);
                    // CLAUDE-CHOICE(stat-kind-shown): a stat that is not an explicit one says its kind first ("Pseudo: +#% total to Cold Resistance",
                    // "Fractured: ...") - the same text can be an explicit, a fractured or a rune line, and the search asks for that one kind only.
                    var text = known is { } k ? (k.Kind is "" or "Explicit" ? k.Text : $"{k.Kind}: {k.Text}") : id;
                    var value = filter["value"] as JsonObject;
                    var parts = new List<string>();
                    var r = Range(value);
                    if (r.Length > 0) parts.Add(r);
                    if (value?["weight"] is JsonValue w && Num(w) is { } weight) parts.Add("weight " + N(weight));
                    if (value?["option"] is { } opt) parts.Add(Key(opt));
                    var off = groupOff || IsOff(filter);
                    lines.Add(new SearchLine(text + (parts.Count > 0 ? "  " + string.Join(", ", parts) : "") + (off && !groupOff ? " (off)" : ""), "stats", Off: off));
                }
            }

        return lines;
    }

    /// <summary>A filter's value in words: its option's text, its range ("217 or more", "75 to 82", "at most 82"), both (a price: "1 to 5 Divine Orb"),
    /// or the text typed in it (a seller's account).</summary>
    static string FilterValue(JsonNode? value, Dictionary<string, string>? options)
    {
        if (value is not JsonObject v) return value is null ? "" : Key(value);
        var range = Range(v);
        var hasOption = v.ContainsKey("option");
        string? option = hasOption ? OptionText(Key(v["option"]), options) : null;
        // A range with no option takes the filter's starting option when it has one (a price with none is the site's "Exalted Orb Equivalent").
        if (!hasOption && range.Length > 0 && options is not null && options.TryGetValue("null", out var first)) option = first;
        if (v["input"] is JsonValue input && input.TryGetValue<string>(out var typed)) return typed;
        if (range.Length > 0 && !string.IsNullOrEmpty(option)) return $"{range} {option}";
        if (range.Length > 0) return range;
        if (!string.IsNullOrEmpty(option)) return option;
        return v.ToJsonString();
    }

    static string OptionText(string key, Dictionary<string, string>? options) =>
        options is not null && options.TryGetValue(key, out var text) && text.Length > 0 ? text : key;

    /// <summary>"35.1 or more", "at most 82", "75 to 82"; "" with neither.</summary>
    static string Range(JsonObject? value)
    {
        var min = value?["min"] is JsonValue a ? Num(a) : null;
        var max = value?["max"] is JsonValue b ? Num(b) : null;
        return (min, max) switch
        {
            ({ } lo, { } hi) => $"{N(lo)} to {N(hi)}",
            ({ } lo, null) => $"{N(lo)} or more",
            (null, { } hi) => $"at most {N(hi)}",
            _ => "",
        };
    }

    static string CountWords(JsonObject? value)
    {
        var min = value?["min"] is JsonValue a ? Num(a) : null;
        var max = value?["max"] is JsonValue b ? Num(b) : null;
        return (min, max) switch
        {
            ({ } lo, { } hi) => $"{N(lo)} to {N(hi)} of these",
            ({ } lo, null) => $"at least {N(lo)} of these",
            (null, { } hi) => $"at most {N(hi)} of these",
            _ => "any of these (count)",
        };
    }

    static bool IsOff(JsonNode? node) =>
        node is JsonObject o && o["disabled"] is JsonValue d && d.TryGetValue<bool>(out var off) && off;

    /// <summary>A string, or an object's "option" string ({"option": "Attuned Wand", "discriminator": ...}); "" for anything else.</summary>
    static string Option(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s
        : node is JsonObject o && o["option"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : "";

    static double? Num(JsonValue v)
    {
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The lines as one text (a heading's lines indented under it), for a tooltip.</summary>
    public static string AsText(IEnumerable<SearchLine> lines) =>
        string.Join("\n", lines.Select(l => l.Heading || l.Part is "item" or "sellers" ? l.Text : "   " + l.Text));
}
