using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PoE2PriceTool.Config;
using PoE2PriceTool.Monitoring;

namespace PoE2PriceTool.Live;

/// <summary>
/// One kept search in the Item searches list (config/kept-searches.json): a trade search he made or saved, kept to come back to - not live.
/// Dillon 12-07 06:2x UTC: "To be honest with you, I think everything should get saved in this sort of like bottom item searches section to be referenced
/// later, because you may come back to it until they clear it out." / "So maybe what we do is like on this search, there's a save button, and then it
/// saves it to your searches."
/// </summary>
public sealed class KeptSearch
{
    /// <summary>Its name; "" = named after what it searches (the window words it from the id).</summary>
    public string Name { get; set; } = "";
    /// <summary>
    /// The name is one he typed (the pencil); false for a name the app gave it (the price check's Save: "item - which price").
    /// CLAUDE-CHOICE(save-search-name): the card's ✎ marks only a name he typed | IMPLIES: a Save's "item - normalized" shows no ✎; a file without the
    /// key reads false.
    /// </summary>
    public bool NameTyped { get; set; }
    public string League { get; set; } = "";
    public string SearchId { get; set; } = "";
    /// <summary>When it was kept (UTC).</summary>
    public DateTime KeptUtc { get; set; }
    /// <summary>
    /// When it was last run (UTC): opened again from the Search history, or shown again by a browser on the page (each load runs the site's search).
    /// Null in a file written before round 17 (T61) and for a search not run since it was kept: the history then files it by KeptUtc.
    /// </summary>
    public DateTime? RunUtc { get; set; }
    /// <summary>When the Search history files it (T61, the lead's reading: "by when each was kept or last run"): the later of the two.</summary>
    [JsonIgnore]
    public DateTime WhenUtc => RunUtc is { } run && run > KeptUtc ? run : KeptUtc;
    /// <summary>Where it was kept from: "page" (a search made on the Item search page), "price check", "new item".</summary>
    public string From { get; set; } = "";
    /// <summary>
    /// The search's trade site link, written into the file beside the id (read back from League and SearchId, never from the file).
    /// CLAUDE-CHOICE(kept-link-derived): the link is made from the league and the id, as every saved search's is | IMPLIES: an edited "link" in the file
    /// changes nothing; the id is what counts.
    /// </summary>
    public string Link => KeptSearchStore.LinkOf(League, SearchId);
}

public sealed class KeptSearchList
{
    public List<KeptSearch> Searches { get; set; } = [];
}

/// <summary>
/// The kept searches (config/kept-searches.json), newest first. Live searches stay in live-searches.json, as before; nothing here starts, stops or
/// removes one, and no request is ever made (the link is enough).
/// CLAUDE-CHOICE(kept-own-file): kept searches have a file of their own rather than a new key in live-searches.json | IMPLIES: live-searches.json is
/// written exactly as before; a mistake in one file never stops the other; an old config (no kept-searches.json) loads with none kept, and the file is
/// first written when a search is kept.
/// CLAUDE-CHOICE(kept-no-cap): no limit on how many are kept - his "until they clear it out" | IMPLIES: the file grows with each search he makes (the
/// site's long ids are 0.3-2 KB each) until he presses Clear or takes one out with its ✕.
/// </summary>
public sealed class KeptSearchStore
{
    public const string FileName = "kept-searches.json";
    readonly string _path;
    readonly List<KeptSearch> _kept = [];

    /// <summary>The store on config/kept-searches.json, or on another file (the command line's check, a temporary folder).</summary>
    public KeptSearchStore(string? path = null) => _path = path ?? Paths.Config(FileName);

    /// <summary>Newest first.</summary>
    public IReadOnlyList<KeptSearch> Searches => _kept;

    /// <summary>False for Claude's check runs: nothing is written.</summary>
    public bool SaveChanges { get; init; } = true;

    /// <summary>
    /// Why kept-searches.json was not read (a mistake in it), or null. As live-searches.json (live-file-mistake-kept): with a mistake nothing is loaded
    /// and the file is never written over until it reads again.
    /// </summary>
    public string? LoadError { get; private set; }

    public event Action? Changed;

    public static string LinkOf(string league, string searchId) =>
        $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{searchId}";

    public void Load()
    {
        _kept.Clear();
        LoadError = null;
        if (!File.Exists(_path)) return; // an old config: nothing kept yet (the file is not made until a search is kept)
        try
        {
            var list = JsonSerializer.Deserialize<KeptSearchList>(File.ReadAllText(_path), ConfigStore.Options);
            var seen = new HashSet<(string, string)>();
            foreach (var s in list?.Searches ?? [])
            {
                // CLAUDE-CHOICE(kept-bad-lines-dropped): a hand-edited entry with no league or id, or a second entry for the same league and id, is left out
                // when read, and the next save writes the file without it (the re-check's N6, left as is) | IMPLIES: a line he breaks by hand is gone from the
                // file after the next keep, rename, ✕ or Clear; a whole file that cannot be read is never written over (LoadError).
                if (s is null || string.IsNullOrEmpty(s.SearchId) || string.IsNullOrEmpty(s.League) || !seen.Add((s.League, s.SearchId))) continue;
                // A hand-edited "name": null (or "from": null) reads as none (the fresh check's F6: a null name broke the whole list).
                s.Name ??= "";
                s.From ??= "";
                if (s.Name.Length == 0) s.NameTyped = false;
                _kept.Add(s);
            }
            MergeDoubles();
        }
        // The fresh check's F3: a file that cannot be read at all (locked, no access) is a mistake as a JSON mistake is - nothing loaded, nothing written
        // over it while it stands, said in the list's bar - never an error that stops the page.
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _kept.Clear();
            LoadError = ex.Message;
            Log.Warn($"{FileName} was not read: {ex.Message}");
        }
    }

    /// <summary>How many entries the last Load folded into another (one query kept under two ids before round 17, T65).</summary>
    public int MergedOnLoad { get; private set; }

    /// <summary>
    /// T65's doubles kept before round 17 (one query under two ids: the price check's and the site's own) made one at load - Dillon 12-07 15:5x UTC: "it
    /// duplicates it on the history side, so you get 2 of them. So that should probably also be fixed."
    /// CLAUDE-CHOICE(kept-doubles-merged-on-load): replaces kept-old-doubles-stay - entries of one league and one query (kept-same-query-is-one) become one:
    /// the entry kept first stays, with its id, its place in the list and its "from", the latest run of them all (a later keep counts as a run), and a
    /// name he typed over the app's name over none; the others are left out and the file is written without them at the store's next save (a keep, a
    /// run, a rename, an x or Clear) | IMPLIES: his two "Death's Harp" and two "Topaz Ring" of 12-07 show as one card each at the next start; until
    /// the next save the file still holds both (a file that cannot be read is never written, as before).
    /// </summary>
    void MergeDoubles()
    {
        MergedOnLoad = 0;
        var first = new Dictionary<(string League, string Key), KeptSearch>();
        foreach (var k in _kept.OrderBy(k => k.KeptUtc).ToList())
        {
            var key = (k.League, SearchKey(k.SearchId));
            if (!first.TryGetValue(key, out var stays))
            {
                first[key] = k;
                continue;
            }
            var run = k.WhenUtc > stays.WhenUtc ? k.WhenUtc : stays.WhenUtc;
            if (run > stays.KeptUtc) stays.RunUtc = run;
            var typed = stays.NameTyped && stays.Name.Length > 0;
            if (!typed && (k.NameTyped && k.Name.Length > 0 || stays.Name.Length == 0 && k.Name.Length > 0))
            {
                stays.Name = k.Name;
                stays.NameTyped = k.NameTyped && k.Name.Length > 0;
            }
            _kept.Remove(k);
            MergedOnLoad++;
        }
        if (MergedOnLoad > 0) Log.Info($"{FileName}: {MergedOnLoad} kept {(MergedOnLoad == 1 ? "search was a double" : "searches were doubles")} of another (one query under two ids) - made one; written at the next save");
    }

    /// <summary>
    /// The kept search for that league and search - the same id, or another id the trade site gave the very same query (T65, below). Null when none.
    /// </summary>
    public KeptSearch? Find(string league, string searchId)
    {
        if (_kept.FirstOrDefault(k => k.SearchId == searchId && k.League == league) is { } exact) return exact;
        var key = SearchKey(searchId);
        return key.StartsWith("q:", StringComparison.Ordinal) ? _kept.FirstOrDefault(k => k.League == league && SearchKey(k.SearchId) == key) : null;
    }

    /// <summary>Two searches are one (T65): the same league, and the same id or the same query read from their ids.</summary>
    public bool SameSearch(string league, string searchId, string otherLeague, string otherId) =>
        league == otherLeague && (searchId == otherId || SearchKey(searchId) is var key && key.StartsWith("q:", StringComparison.Ordinal) && key == SearchKey(otherId));

    /// <summary>
    /// What a search id searches, as one string: "q:" and its query written in one order (a long id, "H4sI...", is its query), else "id:" and the id.
    /// T65 - Dillon 12-07 15:5x UTC: "whenever you press from the price check screen, open and search, it duplicates it on the history side, so you get 2
    /// of them." FOUND (VERIFIED 12-07 in his kept-searches.json, read only): the price check's Open search kept its id (15:53:39.80 "new item", 15:54:26.6
    /// "price check"), and 0.35 s and 6.5 s later the page kept a second id ("page") - the trade site, loading the search, puts its own id for the same
    /// query in the address: the same filters with its keys in another order ("stats" before "filters") or an empty stat group added
    /// ({"type":"and","filters":[]}). The store matched ids only, so each Open search kept the search twice.
    /// CLAUDE-CHOICE(kept-same-query-is-one): a search is the same when its query is the same once its keys are put in one order and empty groups,
    /// objects and lists (an "and" or "not" group with no filters, {} and []) are left out - none of them narrows a search | IMPLIES: two ids for one
    /// query are one kept search (the first one kept, its name and "from" stay); a search changed in any filter or value is another search.
    /// </summary>
    string SearchKey(string searchId)
    {
        if (_keys.TryGetValue(searchId, out var key)) return key;
        key = "id:" + searchId;
        if (searchId.StartsWith("H4sI", StringComparison.Ordinal))
            try { key = "q:" + (Canonical(MonitorService.DecodeQuery(searchId))?.ToJsonString() ?? "{}"); }
            catch (FormatException) { } // not a query the app can read: the id alone says which search it is
        if (_keys.Count > 4000) _keys.Clear(); // a long session's ids: worked out again when asked
        return _keys[searchId] = key;
    }

    readonly Dictionary<string, string> _keys = [];

    /// <summary>A query in one order with its empty parts left out (kept-same-query-is-one); null for a part that is empty.</summary>
    static JsonNode? Canonical(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
            {
                var one = new JsonObject();
                foreach (var (name, value) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                    if (Canonical(value) is { } kept) one[name] = kept;
                // An empty stat group ({"type":"and"} once its empty "filters" is gone) narrows nothing.
                if (one.Count == 1 && one["type"] is JsonValue type && type.TryGetValue<string>(out var t) && t is "and" or "not") return null;
                return one.Count == 0 ? null : one;
            }
            case JsonArray list:
            {
                var one = new JsonArray();
                foreach (var item in list)
                    if (Canonical(item) is { } kept) one.Add(kept);
                return one.Count == 0 ? null : one;
            }
            case null:
                return null;
            default:
                return node.DeepClone();
        }
    }

    /// <summary>
    /// A search kept (put first), or the one already kept for that league and search (T65: the same query under another id is the same search) - given a
    /// name of his when it had none, and its run time set to now. Null for an empty id or league.
    /// CLAUDE-CHOICE(kept-seen-again-runs): replaces kept-seen-again-stays (a search seen again stayed where it was) - a search seen or saved again is
    /// run again: the store's order (newest first by when each was first kept) stays, and the Search history files it at its new run time (T61, the
    /// lead's reading "by when each was kept or last run") | IMPLIES: going back to a kept search in the browser moves it in the history to the hour it
    /// was run; the file is written at each sighting (a few hundred bytes more per search: "runUtc").
    /// </summary>
    public KeptSearch? Keep(string league, string searchId, string name, string from, bool typed = false)
    {
        if (league.Length == 0 || searchId.Length == 0) return null;
        if (Find(league, searchId) is { } had)
        {
            if (name.Length > 0 && had.Name.Length == 0)
            {
                had.Name = name;
                had.NameTyped = typed;
            }
            had.RunUtc = DateTime.UtcNow;
            Save();
            Changed?.Invoke();
            return had;
        }
        var kept = new KeptSearch { Name = name, NameTyped = typed && name.Length > 0, League = league, SearchId = searchId, KeptUtc = DateTime.UtcNow, From = from };
        _kept.Insert(0, kept);
        Save();
        Log.Info($"Item searches: a search kept ({from}{(name.Length > 0 ? ", \"" + name + "\"" : "")}, {league})");
        Changed?.Invoke();
        return kept;
    }

    /// <summary>A kept search run again now (opened from the Search history, T61): the history files it at this hour.</summary>
    public void Touch(KeptSearch kept)
    {
        if (!_kept.Contains(kept)) return;
        kept.RunUtc = DateTime.UtcNow;
        Save();
        Changed?.Invoke();
    }

    /// <summary>His name for a kept search, typed with the pencil ("" = named after what it searches again).</summary>
    public void Rename(KeptSearch kept, string name)
    {
        if (!_kept.Contains(kept) || (kept.Name == name && kept.NameTyped == name.Length > 0)) return;
        kept.Name = name;
        kept.NameTyped = name.Length > 0;
        Save();
        Changed?.Invoke();
    }

    /// <summary>One kept search taken out (its ✕, or its live search removed).</summary>
    public bool Forget(KeptSearch kept)
    {
        if (!_kept.Remove(kept)) return false;
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Every kept search taken out (his Clear); live searches are not in this store and are never touched. How many went.</summary>
    public int Clear()
    {
        var n = _kept.Count;
        if (n == 0) return 0;
        _kept.Clear();
        Save();
        Log.Info($"Item searches: {n} kept searches cleared");
        Changed?.Invoke();
        return n;
    }

    void Save()
    {
        if (!SaveChanges) return;
        if (LoadError != null)
        {
            Log.Warn($"{FileName} not saved: it has a mistake ({LoadError}) - correct it and restart the app; until then a search kept now is not kept after a restart.");
            return;
        }
        // Written to a file beside it, then moved over it, so a write cut short never leaves the kept searches half written.
        var tmp = _path + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(new KeptSearchList { Searches = [.. _kept] }, ConfigStore.Options));
            File.Move(tmp, _path, overwrite: true);
        }
        // A file locked for a moment (a backup, an editor): the kept searches stay in the list, said in the log; the next change writes them all.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{FileName} not written this time ({ex.Message}); the next change writes it again.");
        }
    }
}
