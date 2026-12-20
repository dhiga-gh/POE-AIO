using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.CastleWar;

/// <summary>
/// The castle war of the 1.0 league, Conquerors of Wraeclast, read from GGG's own public list (Dillon 12-20 00:23 UTC: "I'm looking at these apps online to
/// view the war ... what does the API information on this look like? ... maybe we can make our own"; 00:54: "We start our own"; 00:59: "let's just start on the
/// overlay in the map page. You can throw the map page in the compendium").
/// The list: https://web.poecdn.com/api/endgame-castles/Conquerors%20of%20Wraeclast - public, no sign-in, cached by GGG's CDN for 172 s (VERIFIED 12-20: one
/// request each, 5 reads). Each castle: its index, block_x / block_y (its square on the Atlas: x to the right, y UP on his screen - his checks of T157,
/// picture A), the faction holding it, the account holding it, relative_strength (0 to 1), commanders, the castles linked to it, flags, when it was taken.
/// It is the present state only: no history, no names, no castle types.
/// STRENGTH (12-20 00:57 UTC read, VERIFIED): relative_strength is 1 on most castles (median 0.91) - castle 18 (13,056 commanders), 2 (28) and 9 (91) all
/// read 1 - so it does not measure size; commanders does. HYPOTHESIS: it is how intact a castle is (1 = whole). Both are shown, each for what it is.
/// PRIVACY: an account name is held in memory only (the castle's Owner), never logged and never written to the cache; the cache keeps whether it is his.
/// </summary>
public sealed record Castle(int Index, int X, int Y, string Faction, double Strength, int Commanders, IReadOnlyList<int> Links, string? Owner,
    DateTimeOffset? Captured, IReadOnlyList<string> Flags, bool Yours);

/// <summary>Every castle of one read, with their links both ways (GGG's list has one link written on one side only - VERIFIED 12-20) and routes along them.</summary>
public sealed class CastleMap
{
    readonly Dictionary<int, Castle> _by;
    readonly Dictionary<int, HashSet<int>> _links = [];

    public IReadOnlyList<Castle> Castles { get; }
    /// <summary>GGG's own "last_update" (meta), null when the list did not say.</summary>
    public DateTimeOffset? Updated { get; }
    /// <summary>When the app read it.</summary>
    public DateTimeOffset ReadAt { get; }
    /// <summary>Read from the app's own copy (data/castle-war/castles.json), not from GGG just now.</summary>
    public bool FromCache { get; }

    public CastleMap(IReadOnlyList<Castle> castles, DateTimeOffset? updated, DateTimeOffset readAt, bool fromCache)
    {
        Castles = castles;
        Updated = updated;
        ReadAt = readAt;
        FromCache = fromCache;
        _by = castles.GroupBy(c => c.Index).ToDictionary(g => g.Key, g => g.First());
        foreach (var c in castles)
            foreach (var l in c.Links)
                if (_by.ContainsKey(l) && l != c.Index)
                {
                    (_links.TryGetValue(c.Index, out var a) ? a : _links[c.Index] = []).Add(l);
                    (_links.TryGetValue(l, out var b) ? b : _links[l] = []).Add(c.Index);
                }
    }

    public Castle? this[int index] => _by.GetValueOrDefault(index);

    /// <summary>The castles linked to this one, either way.</summary>
    public IEnumerable<Castle> Neighbours(Castle c) => _links.TryGetValue(c.Index, out var s) ? s.Order().Select(i => _by[i]) : [];

    /// <summary>Squares apart on the Atlas (straight line).</summary>
    public static double Squares(Castle a, Castle b) => Math.Sqrt((double)(b.X - a.X) * (b.X - a.X) + (double)(b.Y - a.Y) * (b.Y - a.Y));

    /// <summary>A castle linked to one of another faction: where the fighting is.</summary>
    public bool FrontLine(Castle c) => Neighbours(c).Any(n => n.Faction != c.Faction);

    /// <summary>The castles he holds (his account's, matched when the list was read).</summary>
    public IEnumerable<Castle> His => Castles.Where(c => c.Yours);

    /// <summary>
    /// The shortest way from one castle to another along the links, the squares between them added up (Dijkstra), both ends included; null when no
    /// links join them.
    /// CLAUDE-CHOICE(castle-route-by-links): "where I'm supposed to be going" (12-20) is taken as the way along GGG's links, the shortest in squares |
    /// IMPLIES: a castle linked to his is one step whatever its size; what the game lets him attack from where he stands is not known to the app.
    /// </summary>
    public IReadOnlyList<Castle>? Route(int from, int to)
    {
        if (!_by.ContainsKey(from) || !_by.ContainsKey(to)) return null;
        var dist = new Dictionary<int, double> { [from] = 0 };
        var back = new Dictionary<int, int>();
        var queue = new PriorityQueue<int, double>();
        queue.Enqueue(from, 0);
        while (queue.TryDequeue(out var at, out var d))
        {
            if (at == to) break;
            if (d > dist[at] + 1e-9) continue;
            foreach (var n in Neighbours(_by[at]))
            {
                var nd = d + Squares(_by[at], n);
                if (dist.TryGetValue(n.Index, out var old) && old <= nd + 1e-9) continue;
                dist[n.Index] = nd;
                back[n.Index] = at;
                queue.Enqueue(n.Index, nd);
            }
        }
        if (!dist.ContainsKey(to)) return null;
        var path = new List<Castle> { _by[to] };
        for (var i = to; i != from; i = back[i]) path.Add(_by[back[i]]);
        path.Reverse();
        return path;
    }

    /// <summary>"3 right, 2 down" from a to b, in squares (his screen's way up: GGG's y grows up).</summary>
    public static string Direction(Castle from, Castle to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        if (dx == 0 && dy == 0) return "the same square";
        var parts = new List<string>();
        if (dx != 0) parts.Add($"{Math.Abs(dx)} {(dx > 0 ? "right" : "left")}");
        if (dy != 0) parts.Add($"{Math.Abs(dy)} {(dy > 0 ? "up" : "down")}");
        return string.Join(", ", parts);
    }
}

/// <summary>Reads GGG's list (or the app's own copy of it) into a <see cref="CastleMap"/>.</summary>
public static class CastleWarList
{
    /// <summary>The event the list is of. CLAUDE-CHOICE(castle-war-event-name): the 1.0 league's, written here | IMPLIES: a later war under another name
    /// needs this changed.</summary>
    public const string Event = "Conquerors of Wraeclast";
    public static string Url => "https://web.poecdn.com/api/endgame-castles/" + Uri.EscapeDataString(Event);
    public static string CacheFile => Paths.Data("castle-war", "castles.json");

    /// <summary>
    /// How long a read is kept before the next is made. CLAUDE-CHOICE(castle-war-reread-3-min): 3 minutes - GGG's CDN keeps its copy 172 s, so a sooner read
    /// gets the same list | IMPLIES: a castle taken shows in the app within about 6 minutes; the page reads again each 5 minutes while it is open.
    /// </summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(3);

    static readonly Lazy<HttpClient> Client = new(() =>
    {
        // Its own client: no cookies (nothing of his goes to GGG's CDN), the app's plain User-Agent.
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(Net.Http.UserAgent);
        return c;
    });

    /// <summary>
    /// One read of GGG's list; his castles are found by his account name (Settings), matched here and never written anywhere. The read is kept as the
    /// app's copy. fixture: a file read in place of the web, for Claude's check runs only (the app passes it only in its TestMode) - no request is made.
    /// Throws HttpRequestException / TaskCanceledException / JsonException / InvalidDataException when the list cannot be read.
    /// </summary>
    public static async Task<CastleMap> ReadAsync(string? accountName, string? fixture, CancellationToken ct)
    {
        string text;
        if (fixture is { Length: > 0 }) text = await File.ReadAllTextAsync(fixture, ct);
        else
        {
            using var res = await Client.Value.GetAsync(Url, ct);
            res.EnsureSuccessStatusCode();
            text = await res.Content.ReadAsStringAsync(ct);
        }
        var map = Parse(text, accountName, DateTimeOffset.UtcNow, fromCache: false);
        try { SaveCopy(map); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Castle war: the copy was not kept ({ex.Message})."); }
        Log.Info($"Castle war: {map.Castles.Count} castles read{(fixture is { Length: > 0 } ? " from the check's file" : "")}, GGG's update {map.Updated?.ToString("u", CultureInfo.InvariantCulture) ?? "not given"}; his: {map.His.Count()}.");
        return map;
    }

    /// <summary>The app's copy of the last read, or null when there is none or it cannot be read.</summary>
    public static CastleMap? LoadCopy()
    {
        try { return File.Exists(CacheFile) ? Parse(File.ReadAllText(CacheFile), null, null, fromCache: true) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Log.Warn($"Castle war: the kept copy was not read ({ex.Message}).");
            return null;
        }
    }

    /// <summary>
    /// GGG's list (or the app's copy: "read" and "yours" in it, no account names). accountName: his, to mark his castles; readAt: null for the copy's own.
    /// CLAUDE-CHOICE(castle-yours-by-account): a castle is his when its account is his account name (case aside), or, when Settings' name has no #1234,
    /// the account's name before its # | IMPLIES: with no account name in Settings no castle is marked his; he picks his castle on the page instead.
    /// </summary>
    public static CastleMap Parse(string json, string? accountName, DateTimeOffset? readAt, bool fromCache)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("not a JSON object");
        var data = root["data"] as JsonArray ?? throw new InvalidDataException("no \"data\" list");
        var me = (accountName ?? "").Trim();
        var castles = new List<Castle>();
        foreach (var node in data)
        {
            if (node is not JsonObject o || Int(o["index"]) is not { } index) continue;
            var owner = Str(o["account"]);
            var yours = fromCache ? o["yours"]?.GetValueKind() == JsonValueKind.True
                : me.Length > 0 && owner is { Length: > 0 } && (string.Equals(owner, me, StringComparison.OrdinalIgnoreCase)
                    || !me.Contains('#') && string.Equals(owner.Split('#')[0], me, StringComparison.OrdinalIgnoreCase));
            var links = (o["adjacent_castle_indices"] as JsonArray)?.Select(Int).OfType<int>().ToList() ?? [];
            var flags = o["flags"] is JsonObject f ? f.Where(kv => kv.Value is not null && kv.Value.GetValueKind() is not (JsonValueKind.False or JsonValueKind.Null)).Select(kv => kv.Key).ToList() : [];
            castles.Add(new Castle(index, Int(o["block_x"]) ?? 0, Int(o["block_y"]) ?? 0, Str(o["faction"]) ?? "Unclaimed",
                Dbl(o["relative_strength"]) ?? 0, Int(o["commanders"]) ?? 0, links, fromCache ? null : owner, Time(o["captured"]), flags, yours));
        }
        var updated = Time(root["meta"]?["last_update"]);
        var read = readAt ?? Time(root["read"]) ?? DateTimeOffset.UtcNow;
        return new CastleMap(castles.OrderBy(c => c.Index).ToList(), updated, read, fromCache);
    }

    /// <summary>The copy: GGG's shape with each account replaced by "yours" (true / false), and when it was read.</summary>
    static void SaveCopy(CastleMap map)
    {
        var data = new JsonArray();
        foreach (var c in map.Castles)
        {
            var flags = new JsonObject();
            foreach (var f in c.Flags) flags[f] = true;
            data.Add(new JsonObject
            {
                ["index"] = c.Index, ["block_x"] = c.X, ["block_y"] = c.Y, ["faction"] = c.Faction, ["relative_strength"] = c.Strength,
                ["commanders"] = c.Commanders, ["adjacent_castle_indices"] = new JsonArray(c.Links.Select(l => (JsonNode)l).ToArray()),
                ["captured"] = c.Captured?.ToString("o", CultureInfo.InvariantCulture), ["flags"] = flags, ["yours"] = c.Yours,
            });
        }
        var root = new JsonObject
        {
            ["read"] = map.ReadAt.ToString("o", CultureInfo.InvariantCulture),
            ["meta"] = new JsonObject { ["last_update"] = map.Updated?.ToString("o", CultureInfo.InvariantCulture) },
            ["data"] = data,
        };
        var path = Paths.EnsureParent(CacheFile);
        File.WriteAllText(path + ".tmp", root.ToJsonString());
        File.Move(path + ".tmp", path, overwrite: true);
    }

    static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? (int)Math.Round(d) : n is JsonValue s && s.TryGetValue<string>(out var t) && int.TryParse(t, CultureInfo.InvariantCulture, out var i) ? i : null;
    static double? Dbl(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static DateTimeOffset? Time(JsonNode? n) => Str(n) is { Length: > 0 } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
}
