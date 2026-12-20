using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// Path of Building 2's unique files: each unique's name, base type, variants and lines (modifier ids, or plain text) - what the game's own files do
/// not hold for a unique (GameDataBuilder fills uniques.json from them, modsFrom "pob2"). Dillon 12-06 (T16): "Yeah, you're completely okay to download
/// them from Path of Building 2's unique files." and 16:48: "We need to see what the modifiers are on these unique items in the compendium here."
/// Where the files come from (Locate): the Path of Building 2 on this PC (FindInstall: its Data/Uniques text, read only); with none, GitHub dev's export
/// files - the copy in data/cache/pob2-uniques, fetched again when over a week old or missing: one listing from GitHub's contents API and each file from
/// raw.githubusercontent.com (PathOfBuildingCommunity/PathOfBuilding-PoE2, branch dev, src/Export/Uniques; MIT licence - its LICENSE.md is saved beside
/// them). GitHub requests only, with the app's plain User-Agent (Http.UserAgent) and nothing of his. A download that fails or reads as 0 uniques never
/// replaces the cached copy; the line it returns says so.
/// </summary>
public static partial class Pob2Uniques
{
    public const string Repo = "PathOfBuildingCommunity/PathOfBuilding-PoE2";
    public const string Branch = "dev";
    public const string ListUrl = "https://api.github.com/repos/" + Repo + "/contents/src/Export/Uniques?ref=" + Branch;
    const string RawBase = "https://raw.githubusercontent.com/" + Repo + "/" + Branch + "/";
    public const string LicenseUrl = RawBase + "LICENSE.md";

    /// <summary>
    /// CLAUDE-CHOICE(pob2-refetch-age): outside the release-day re-read, the files are fetched again when the cached copy is older than 7 days (as RePoE's
    /// mods file, ModTiers) - checked only when uniques.json is built with no Path of Building 2 on this PC (the Compendium's open after a game patch,
    /// the re-read), before the build's gate | IMPLIES: such a build a week after the last fetch makes 31 GitHub requests first (about 120 KB); between
    /// builds nothing is asked; a check build (game-data --check, the start-up check) never fetches.
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    /// <summary>
    /// CLAUDE-CHOICE(pob2-fetch-time-limit): a fetch made for a build (before its gate) has 60 s in all (listing, files and licence); the release-day re-read's has
    /// SourceRefresh.PerSource (30 s) | IMPLIES: offline or a hanging GitHub costs a build at most a minute, then the cached copy (or no lines) stands.
    /// </summary>
    public static readonly TimeSpan FetchLimit = TimeSpan.FromSeconds(60);

    public static string CacheFolder => Paths.Data("cache", "pob2-uniques");

    /// <summary>The cache's own list (files.json): which files a fetch wrote, their sizes and GitHub's sha, and when. Written last, so a copy without it
    /// is read as no copy.</summary>
    public static string ListFile => Path.Combine(CacheFolder, "files.json");

    /// <summary>
    /// The places a Path of Building 2 is looked for (read only - nothing is ever written there): the installer's folder
    /// (%APPDATA%\Path of Building Community (PoE2)), Program Files, and any folder directly in Downloads, the Desktop, Documents or
    /// %LOCALAPPDATA%\Programs that holds "Path of Building-PoE2.exe" (a portable copy, as his in Downloads\PathOfBuildingCommunity-PoE2-Portable).
    /// CLAUDE-CHOICE(pob2-install-places): those places only, one folder deep, no setting naming another folder | IMPLIES: a Path of Building 2 kept
    /// deeper or elsewhere is not found - the download (or its cached copy) is used, and offline with no copy the uniques get no lines. The PoE1 Path of
    /// Building (%APPDATA%\Path of Building Community, "Path of Building.exe") is never read: its uniques are PoE1's.
    /// </summary>
    public static IEnumerable<string> InstallCandidates()
    {
        string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        yield return Path.Combine(Special(Environment.SpecialFolder.ApplicationData), "Path of Building Community (PoE2)");
        foreach (var pf in new[] { Special(Environment.SpecialFolder.ProgramFiles), Special(Environment.SpecialFolder.ProgramFilesX86) })
            if (pf.Length > 0) yield return Path.Combine(pf, "Path of Building Community (PoE2)");
        var roots = new[]
        {
            Path.Combine(Special(Environment.SpecialFolder.UserProfile), "Downloads"), Special(Environment.SpecialFolder.DesktopDirectory),
            Special(Environment.SpecialFolder.MyDocuments), Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        foreach (var root in roots.Where(r => r.Length > 0 && Directory.Exists(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(root, ExeName))) yield return root;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var d in dirs)
                if (File.Exists(Path.Combine(d, ExeName))) yield return d;
        }
    }

    const string ExeName = "Path of Building-PoE2.exe";

    /// <summary>A Path of Building 2 found on this PC (<see cref="InstallCandidates"/>): its unique files' folder - Export/Uniques when it carries them
    /// (a source checkout), else Data/Uniques (an install or portable copy: Path of Building's own text) - with its version and its files' newest date;
    /// the newest such folder when there are several. Null when none.</summary>
    public static Located? FindInstall()
    {
        Located? best = null;
        var bestDate = DateTime.MinValue;
        foreach (var root in InstallCandidates().Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var (sub, exported) in new[] { ("Export/Uniques", true), ("src/Export/Uniques", true), ("Data/Uniques", false), ("src/Data/Uniques", false) })
            {
                var dir = Path.Combine(root, sub);
                if (LuaFiles(dir) is not { Count: > 0 } files) continue;
                var newest = files.Max(File.GetLastWriteTime);
                if (newest > bestDate)
                {
                    bestDate = newest;
                    var version = Version(root);
                    best = new Located(dir, exported, $"the Path of Building 2 on this PC ({dir}{(version.Length > 0 ? ", version " + version : "")}, " +
                        $"{(exported ? "its export files" : "its Data text - lines kept as Path of Building's wording")}, files of " +
                        $"{newest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})", files, "");
                }
                break;
            }
        return best;
    }

    [GeneratedRegex(@"<Version\b[^>]*\bnumber=""([^""]+)""")] private static partial Regex ManifestVersion();

    static string Version(string root)
    {
        try
        {
            var m = Path.Combine(root, "manifest.xml");
            return File.Exists(m) && ManifestVersion().Match(File.ReadAllText(m)) is { Success: true } v ? v.Groups[1].Value : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Where the files were found: the folder, whether they are the export form (modifier ids) or Data's text, a line naming the source and its
    /// date, the files read, and what a fetch did (empty when none was tried).</summary>
    public sealed record Located(string Folder, bool Exported, string From, List<string> Files, string FetchLine);

    /// <summary>A fetch's outcome: written or not, why not, and what it asked and got.</summary>
    public sealed record Fetched(bool Ok, string Why, int Uniques, int Files, long Bytes, int Requests)
    {
        public string Line => Ok
            ? $"fetched {Files} files ({Uniques} uniques, {Bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes) in {Requests} GitHub requests" + (Why.Length > 0 ? $"; {Why}" : "")
            : $"not fetched ({Why.TrimEnd('.')}; {Requests} GitHub requests)";
    }

    /// <summary>Where the files are (null when nowhere) and the line that says where, or why not - what the build's check line shows.</summary>
    public sealed record Found(Located? At, string Line);

    /// <summary>
    /// <see cref="Locate"/> as one value.
    /// </summary>
    public static Found Find(bool allowFetch)
    {
        var at = Locate(allowFetch, out var line);
        return new Found(at, line);
    }

    /// <summary>
    /// CLAUDE-CHOICE(pob2-source-switch): a source the command line forces ("download": the Path of Building 2 on this PC skipped, so the download path
    /// can be checked while his install is there; "install": never the cache or a fetch). Set only by the command line (from its POE2PT_POB2_SOURCE);
    /// the Core never reads the variable | IMPLIES: the window app always takes his Path of Building 2 first, whatever the environment holds.
    /// </summary>
    public static string SourceOverride { get; set; } = "";

    /// <summary>
    /// The files to read. CLAUDE-CHOICE(pob2-source-order): his Path of Building 2 first - Dillon T16 12-06: "I have it installed already ... It should
    /// be a local file, so you shouldn't even need to download it, to be honest" and "So you should just be able to pull it from there" - read from where
    /// it is (<see cref="FindInstall"/>, read only); only when none is found, GitHub dev's export files: the cached copy while it is under
    /// <see cref="MaxAge"/>, else fetched again now (allowFetch; synchronously, under <see cref="FetchLimit"/> - the caller does it before the build's
    /// gate), and when that fails the cached copy however old | IMPLIES: with his portable Path of Building 2 (0.23.1, Data/Uniques text of 2026-09-16)
    /// the lines are Path of Building's wording as of that date - the check line names the source and its files' date, so an old install shows; updating
    /// his Path of Building updates the Compendium at the next build; the download and its cache are used on a PC without one.
    /// Null when nothing is there: line says why. Never throws.
    /// </summary>
    public static Located? Locate(bool allowFetch, out string line)
    {
        line = "";
        var source = SourceOverride ?? "";
        try
        {
            if (!source.Equals("download", StringComparison.OrdinalIgnoreCase) && FindInstall() is { } local) return local;
            if (source.Equals("install", StringComparison.OrdinalIgnoreCase))
            {
                line = "no Path of Building 2 found on this PC (the source forced to install: the download not used)";
                return null;
            }
            var cached = Cached();
            var stale = cached is null || cached.FetchedUtc < DateTime.UtcNow - MaxAge;
            var fetchLine = "";
            if (stale && allowFetch)
            {
                using var cts = new CancellationTokenSource(FetchLimit);
                var f = Task.Run(() => FetchAsync(null, cts.Token)).GetAwaiter().GetResult();
                fetchLine = (cached is null ? "no cached copy - " : $"the cached copy over {MaxAge.TotalDays:0} days old - ") + f.Line +
                            (f.Ok ? "" : cached is null ? "" : $"; the cached copy fetched {cached.FetchedUtc.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)} kept");
                if (f.Ok) cached = Cached();
            }
            if (cached is null)
            {
                line = (source.Length > 0 ? $"the Path of Building 2 on this PC not looked for (the source forced to {source}); " : "no Path of Building 2 found on this PC; ") + (fetchLine.Length > 0 ? fetchLine : "no cached copy in data/cache/pob2-uniques and no fetch asked (a check build never fetches)");
                return null;
            }
            return new Located(CacheFolder, true, $"GitHub {Repo} ({Branch}, src/Export/Uniques), the copy fetched " +
                $"{cached.FetchedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} in data/cache/pob2-uniques" +
                (source.Length > 0 ? $" (the source forced to {source})" : ""), cached.Files, fetchLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
        {
            line = $"Path of Building 2's unique files not read ({ex.GetType().Name}: {ex.Message.TrimEnd('.')})";
            return null;
        }
    }

    /// <summary>The sha GitHub's contents listing gives a file: SHA-1 of "blob &lt;length&gt;\0" and the bytes.</summary>
    static string GitBlobSha(byte[] body)
    {
        var head = Encoding.ASCII.GetBytes($"blob {body.Length}\0");
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData([.. head, .. body]));
    }

    static List<string>? LuaFiles(string dir) =>
        Directory.Exists(dir) ? Directory.GetFiles(dir, "*.lua", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : null;

    /// <summary>The cached files files.json names (those that are there), or null when there is no list or none of its files.</summary>
    /// <summary>The cache as files.json gives it: its files that are there, when they were fetched (its fetchedUtc - not the file's date, so a copied
    /// folder is as old as its fetch), and their shas joined (the copy's identity).</summary>
    sealed record CacheList(List<string> Files, DateTime FetchedUtc, string Shas);

    static CacheList? Cached()
    {
        if (!File.Exists(ListFile)) return null;
        using var s = GameTables.OpenShared(ListFile);
        using var doc = JsonDocument.Parse(s);
        var files = new List<string>();
        var shas = new List<string>();
        if (doc.RootElement.TryGetProperty("files", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray())
                if (J.Str(e, "name") is { Length: > 0 } n && SafeName().IsMatch(n) && Path.Combine(CacheFolder, n) is var p && File.Exists(p))
                {
                    files.Add(p);
                    shas.Add(n + ":" + J.Str(e, "sha"));
                }
        // A list without a readable fetchedUtc reads as fetched long ago (fetched again when a fetch is allowed).
        var fetched = doc.RootElement.TryGetProperty("fetchedUtc", out var fu) && fu.ValueKind == JsonValueKind.String && fu.TryGetDateTime(out var d)
            ? d.ToUniversalTime() : DateTime.MinValue;
        return files.Count > 0 ? new CacheList(files, fetched, string.Join(",", shas)) : null;
    }

    /// <summary>
    /// What the uniques build would read now, as one short text for the game data's key (GameData.Key): the Path of Building 2 on this PC (its folder,
    /// version and newest file's date), else the cached download (its files' shas), else "none". No fetch, nothing written. An update of his Path of
    /// Building 2 (Dillon T16: "I have Path of Building installed. If you want, I can just update it.") or a new download changes it, so the next start
    /// builds uniques.json again - and only then.
    /// </summary>
    public static string Identity()
    {
        try
        {
            var source = SourceOverride ?? "";
            if (!source.Equals("download", StringComparison.OrdinalIgnoreCase) && FindInstall() is { } local)
                return $"install {local.Folder} {Version(Path.GetDirectoryName(Path.GetDirectoryName(local.Folder)) ?? "")} " +
                       local.Files.Max(File.GetLastWriteTimeUtc).Ticks;
            if (source.Equals("install", StringComparison.OrdinalIgnoreCase)) return "none";
            return Cached() is { } c
                ? "download " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(c.Shas)))[..16]
                : "none";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return "unreadable"; }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+\.lua$")] private static partial Regex SafeName();

    /// <summary>
    /// Fetches the files again: the folder's listing (GitHub's contents API, one request), each .lua file it names (raw.githubusercontent.com, one
    /// request each, the URL made from the file's name - never one the answer gives) and the repo's LICENSE.md, all into a folder of this process's own;
    /// read by <see cref="ParseFile"/>, and moved over data/cache/pob2-uniques only when they hold more than 0 uniques. guard: the request guard's web
    /// policy (the release-day re-read), or null for the plain client (a build). Never throws but for the caller's own cancel.
    /// CLAUDE-CHOICE(pob2-fetch-client): a build's fetch goes through the shared client without the request guard (the guard is the engine's; GitHub is
    /// not GGG) one request after another; the re-read's goes through the guard's "web" policy as RePoE's | IMPLIES: a build's 31 requests are not in
    /// guard.json; they are sequential, about 1 a request-time.
    /// </summary>
    public static async Task<Fetched> FetchAsync(RequestGuard? guard, CancellationToken ct)
    {
        var requests = 0;
        long bytes = 0;
        var tmp = $"{CacheFolder}.{Environment.ProcessId}.tmp";
        async Task<(HttpStatusCode Status, byte[] Body)> Get(string url, bool api)
        {
            HttpRequestMessage Make()
            {
                var m = new HttpRequestMessage(HttpMethod.Get, url);
                if (api) m.Headers.Accept.ParseAdd("application/vnd.github+json");
                return m;
            }
            requests++;
            using var resp = guard != null ? await guard.SendAsync(Policies.Web, Make, ct) : await Http.Client.SendAsync(Make(), ct);
            var body = resp.IsSuccessStatusCode ? await resp.Content.ReadAsByteArrayAsync(ct) : [];
            return (resp.StatusCode, body);
        }
        try
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);   // this process's own folder, left by an earlier fetch of this process
            Directory.CreateDirectory(tmp);
            var (status, listing) = await Get(ListUrl, api: true);
            if (status != HttpStatusCode.OK) return new Fetched(false, $"the listing answered HTTP {(int)status}", 0, 0, 0, requests);
            var entries = new List<(string Name, string Sha, long Size)>();
            using (var doc = JsonDocument.Parse(listing))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return new Fetched(false, "the listing is not a list of files", 0, 0, 0, requests);
                foreach (var e in doc.RootElement.EnumerateArray())
                    if (J.Str(e, "type") == "file" && J.Str(e, "name") is { } n && SafeName().IsMatch(n))
                        entries.Add((n, J.Str(e, "sha"), e.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var l) ? l : 0));
            }
            if (entries.Count == 0) return new Fetched(false, "the listing names no .lua file", 0, 0, 0, requests);
            var uniques = 0;
            // CLAUDE-CHOICE(pob2-fetch-per-file): each file is checked against the listing - an answer that is not 200, empty, of another size than the
            // listing's, of another git sha than the listing's, or that does not read is not written; the cached copy of that file (if any) is kept and
            // named in the line | IMPLIES: a half answer never replaces a good file; a file missing from both stays out of files.json until a later fetch.
            var good = new List<(string Name, string Sha, long Size)>();
            var keptOld = new List<string>();
            foreach (var entry in entries)
            {
                var (st, body) = await Get(RawBase + "src/Export/Uniques/" + entry.Name, api: false);
                string? bad = st != HttpStatusCode.OK ? $"HTTP {(int)st}" : body.Length == 0 ? "empty"
                    : entry.Size > 0 && body.Length != entry.Size ? $"{body.Length} bytes, the listing says {entry.Size}"
                    : entry.Sha.Length == 40 && !GitBlobSha(body).Equals(entry.Sha, StringComparison.OrdinalIgnoreCase) ? "its sha is not the listing's" : null;
                var count = 0;
                if (bad is null)
                    try { count = ParseFile(entry.Name, Encoding.UTF8.GetString(body), exported: true, isBase: null).Count; }
                    catch (Exception ex) when (ex is not OperationCanceledException) { bad = $"not read ({ex.GetType().Name})"; }
                if (bad != null)
                {
                    if (File.Exists(Path.Combine(CacheFolder, entry.Name)))
                    {
                        keptOld.Add($"{entry.Name} ({bad}; the cached copy kept)");
                        good.Add(entry);
                    }
                    else keptOld.Add($"{entry.Name} ({bad}; no cached copy)");
                    continue;
                }
                await File.WriteAllBytesAsync(Path.Combine(tmp, entry.Name), body, ct);
                bytes += body.Length;
                uniques += count;
                good.Add(entry);
            }
            if (uniques <= 0) return new Fetched(false, $"the {entries.Count} files read as 0 uniques" + (keptOld.Count > 0 ? ": " + string.Join(", ", keptOld) : ""), 0, entries.Count, bytes, requests);
            // The licence's notice is kept with the files (MIT). CLAUDE-CHOICE(pob2-licence-best-effort): a LICENSE.md that cannot be fetched does not
            // stop the files being kept; the README names the licence and where its text is | IMPLIES: a copy can stand without the licence file for a
            // fetch or two (the README line says so).
            var (ls, licence) = await Get(LicenseUrl, api: false);
            var haveLicence = ls == HttpStatusCode.OK && licence.Length > 0;
            if (haveLicence) await File.WriteAllBytesAsync(Path.Combine(tmp, "LICENSE.md"), licence, ct);
            await File.WriteAllTextAsync(Path.Combine(tmp, "README.txt"),
                $"Path of Building 2's unique files (src/Export/Uniques of https://github.com/{Repo}, branch {Branch}), kept whole as fetched by the PoE2 price " +
                "tool for its Compendium's Uniques page.\r\nThey are Path of Building Community's, under the MIT licence: " +
                (haveLicence ? "its notice is in LICENSE.md beside them." : $"its notice is at {LicenseUrl} (not fetched this time).") +
                "\r\nThe item data in them is (c) Grinding Gear Games.\r\n", ct);

            // Moved over the copy one file at a time; the list last. Files the new listing no longer names are removed one by one (named in the line).
            Directory.CreateDirectory(CacheFolder);
            foreach (var f in Directory.GetFiles(tmp)) File.Move(f, Path.Combine(CacheFolder, Path.GetFileName(f)), true);
            var keep = entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dropped = new List<string>();
            foreach (var old in Directory.GetFiles(CacheFolder, "*.lua"))
                if (!keep.Contains(Path.GetFileName(old)))
                {
                    File.Delete(old);
                    dropped.Add(Path.GetFileName(old));
                }
            var list = new
            {
                source = ListUrl,
                fetchedUtc = DateTime.UtcNow,
                licence = haveLicence ? "MIT - LICENSE.md" : "MIT - " + LicenseUrl,
                files = good.Select(e => new { name = e.Name, size = e.Size, sha = e.Sha }).ToList(),
            };
            var listTmp = ListFile + $".{Environment.ProcessId}.tmp";
            await File.WriteAllTextAsync(listTmp, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }), ct);
            File.Move(listTmp, ListFile, true);
            var notes = new List<string>();
            if (keptOld.Count > 0) notes.Add("not taken: " + string.Join(", ", keptOld));
            if (dropped.Count > 0) notes.Add("removed, no longer listed: " + string.Join(", ", dropped));
            return new Fetched(true, string.Join("; ", notes), uniques, entries.Count - keptOld.Count, bytes, requests);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException
                                       || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new Fetched(false, ex is OperationCanceledException ? "no answer in time" : $"{ex.GetType().Name}: {ex.Message}", 0, 0, bytes, requests);
        }
        catch (OperationCanceledException)
        {
            if (guard != null) throw;   // the re-read's own limit or cancel (SourceRefresh.Guarded says which)
            return new Fetched(false, $"no answer within {FetchLimit.TotalSeconds:0} s", 0, 0, bytes, requests);
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
            catch (Exception dx) when (dx is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---- reading ----------------------------------------------------------------------------------------------------------------------------------

    /// <summary>One line of a unique: its text with the {...} tags taken off, the variant / version numbers it is limited to (empty: every one),
    /// whether it is one of the "Implicits: N" lines, and - in the export form - the modifier id and its [min,max] overrides by stat.</summary>
    public sealed record Line(string Text, int[] Variants, int[] Versions, bool Implicit, string? Id, (int Min, int Max)[] Ranges);

    public sealed class Unique
    {
        public string File { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>The base lines (a unique may name a base per variant: "{variant:1}Furtive Wraps").</summary>
        public List<(string Name, int[] Variants)> Bases { get; } = [];
        public List<string> VariantNames { get; } = [];
        public List<string> VersionNames { get; } = [];
        /// <summary>"Selected Variant", "Selected Alt Variant", "... Two", "... Three": 1-based numbers.</summary>
        public List<int> Selected { get; } = [];
        public bool BaseImplicits { get; set; } = true;
        /// <summary>"Requires Level N" / "LevelReq: N" (the Data text form; the export form leaves it out).</summary>
        public int? RequiresLevel { get; set; }
        public string League { get; set; } = "";
        public List<Line> Lines { get; } = [];
    }

    /// <summary>The header lines ("Key: value") Path of Building reads as the item's own, not as a modifier line.</summary>
    static readonly HashSet<string> Headers = new(StringComparer.Ordinal)
    {
        "Variant", "Version", "Selected Variant", "Selected Alt Variant", "Selected Alt Variant Two", "Selected Alt Variant Three", "Has Alt Variant",
        "Has Alt Variant Two", "Has Alt Variant Three", "Allow Duplicate Variants", "League", "Source", "Upgrade", "Implicits", "Base Implicits",
        "LevelReq", "Requires Level", "Limited to", "Radius", "Sockets", "Crafted", "Item Level", "Quality", "Rune", "Unique ID",
    };

    [GeneratedRegex(@"^([A-Za-z ]+): (.+)$")] private static partial Regex Spec();
    [GeneratedRegex(@"\{([a-zA-Z]+)(?::([^}]*))?\}")] private static partial Regex Tag();
    [GeneratedRegex(@"^([A-Za-z0-9_]+)((?:\[-?\d+,-?\d+\])*)$")] private static partial Regex IdLine();
    [GeneratedRegex(@"\[(-?\d+),(-?\d+)\]")] private static partial Regex Range();
    [GeneratedRegex(@"^Requires:? Level (\d+)")] private static partial Regex RequiresLine();

    /// <summary>
    /// One file's uniques: each "[[ ... ]]" block's first line is the name; header lines are the item's own; a line that is a base name (isBase) is a
    /// base; every other line is a modifier line - in the export form a modifier id ("UniqueDexterity4", with "[min,max]" per stat when Path of
    /// Building gives an older version's numbers) or plain text, in the Data form always text. isBase null: the first line after the name that is not a
    /// header is the base (the fetch's count). Lines starting "--" are comments.
    /// </summary>
    public static List<Unique> ParseFile(string fileName, string text, bool exported, Func<string, bool>? isBase)
    {
        var list = new List<Unique>();
        Unique? cur = null;
        var implicitLeft = 0;
        foreach (var raw in text.Split('\n'))
        {
            var t = raw.Trim();
            if (t.StartsWith("--", StringComparison.Ordinal)) continue;
            if (t.Contains("[[", StringComparison.Ordinal))
            {
                if (cur is { Name.Length: > 0 }) list.Add(cur);
                cur = new Unique { File = fileName };
                implicitLeft = 0;
                continue;
            }
            if (t.StartsWith("]]", StringComparison.Ordinal))
            {
                if (cur is { Name.Length: > 0 }) list.Add(cur);
                cur = null;
                continue;
            }
            if (cur is null || t.Length == 0) continue;
            if (cur.Name.Length == 0)
            {
                cur.Name = t;
                continue;
            }
            int[] variants = [], versions = [];
            foreach (Match m in Tag().Matches(t))
            {
                if (m.Groups[1].Value.Equals("variant", StringComparison.OrdinalIgnoreCase)) variants = Numbers(m.Groups[2].Value);
                else if (m.Groups[1].Value.Equals("version", StringComparison.OrdinalIgnoreCase)) versions = Numbers(m.Groups[2].Value);
            }
            var body = Tag().Replace(t, "").Trim();
            if (body.Length == 0) continue;
            if (implicitLeft > 0)
            {
                implicitLeft--;
                cur.Lines.Add(MakeLine(body, variants, versions, true, exported));
                continue;
            }
            if (RequiresLine().Match(body) is { Success: true } rq)
            {
                cur.RequiresLevel = int.TryParse(rq.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rl) ? rl : null;
                continue;
            }
            if (Spec().Match(body) is { Success: true } sp && Headers.Contains(sp.Groups[1].Value))
            {
                var val = sp.Groups[2].Value.Trim();
                switch (sp.Groups[1].Value)
                {
                    case "Variant": cur.VariantNames.Add(val); break;
                    case "Version": cur.VersionNames.Add(val); break;
                    case "Implicits": implicitLeft = int.TryParse(val, out var n) ? n : 0; break;
                    case "Base Implicits": cur.BaseImplicits = !val.Equals("false", StringComparison.OrdinalIgnoreCase); break;
                    case "LevelReq": cur.RequiresLevel = int.TryParse(val, out var lr) ? lr : null; break;
                    case "League": cur.League = val; break;
                    // Shown on the item, so kept as lines (Path of Building's text): "Limited to: 1", "Radius: Large", Tabula Rasa's "Sockets: J J J J J J".
                    case "Limited to" or "Radius" or "Sockets": cur.Lines.Add(new Line(body, variants, versions, false, null, [])); break;
                    case "Selected Variant" or "Selected Alt Variant" or "Selected Alt Variant Two" or "Selected Alt Variant Three":
                        if (int.TryParse(val, out var sv)) cur.Selected.Add(sv);
                        break;
                }
                continue;
            }
            var looksLikeId = exported && IdShaped(body);
            if (!looksLikeId && (isBase?.Invoke(body) ?? cur.Bases.Count == 0 && cur.Lines.Count == 0))
            {
                cur.Bases.Add((body, variants.Length > 0 ? variants : versions));
                continue;
            }
            cur.Lines.Add(MakeLine(body, variants, versions, false, exported));
        }
        if (cur is { Name.Length: > 0 }) list.Add(cur);
        return list;
    }

    /// <summary>
    /// A modifier id as the export form writes it: one word of letters, digits and "_" (with its "[min,max]" overrides) that has a digit, a "_" or a
    /// second capital ("UniqueCanBeInstilled", "RingImplicitFireColdResistance") - so "Corrupted", "Mirrored" or "Historic" stay text.
    /// CLAUDE-CHOICE(pob2-id-shape): that test, not the game's list, decides id or text | IMPLIES: an id the game's files lack is named in the check
    /// line as one; a one-word text line with two capitals would be taken for an id (kept as its text all the same, but named as a missing id).
    /// </summary>
    static bool IdShaped(string body) =>
        IdLine().Match(body) is { Success: true } m && m.Groups[1].Value is var id && (id.Any(ch => ch is '_' || char.IsDigit(ch)) || id.Skip(1).Any(char.IsUpper));

    static int[] Numbers(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).ToArray();

    static Line MakeLine(string body, int[] variants, int[] versions, bool isImplicit, bool exported)
    {
        if (exported && IdShaped(body) && IdLine().Match(body) is { Success: true } m)
        {
            var ranges = new List<(int, int)>();
            foreach (Match r in Range().Matches(m.Groups[2].Value))
            {
                // A number too big for an int: the line is kept as its text, not read as a modifier.
                if (!int.TryParse(r.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lo) ||
                    !int.TryParse(r.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hi)) return new Line(body, variants, versions, isImplicit, null, []);
                ranges.Add((lo, hi));
            }
            return new Line(body, variants, versions, isImplicit, m.Groups[1].Value, [.. ranges]);
        }
        return new Line(body, variants, versions, isImplicit, null, []);
    }
}
