using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.App.SkillTree;

/// <summary>
/// T93: GGG's tree comes from GitHub as soon as it is published. GGG puts one release per league on github.com/grindinggear/poe2-skilltree-export
/// (tags 0.4.0, 0.5.0, 0.5.1, 0.5.2 as of 12-10; 1.0's "shortly after the release"). The app asks GitHub for the latest release (the tags when there is
/// none) at its start, every 10 minutes while the Skill tree sub-tab is open and on its "Check now"; a tag newer than the newest tree kept is
/// downloaded as GitHub's zip of that tag, unpacked in data\skilltree\.incoming, checked (data.json reads and has nodes) and only then moved into
/// data\skilltree\&lt;tag&gt;. A failure at any step leaves the trees kept as they were. Requests carry only the app's plain User-Agent
/// ("PoE2PriceTool/0.1") - no account, no cookie, nothing of his. GitHub allows 60 such requests an hour; this makes at most about 8.
/// Claude's check runs never ask GitHub unless POE2PT_TREE_GITHUB is set: "github" for the real site, or a base address (a local fake GitHub).
/// </summary>
public static partial class TreeStore
{
    public const string Repo = "grindinggear/poe2-skilltree-export";

    static string _apiBase = "https://api.github.com";
    static string _zipBase = "https://codeload.github.com";
    static bool _enabled;
    static bool _configured;
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly Regex SafeTag = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$", RegexOptions.CultureInvariant);

    static readonly HttpClient Client = MakeClient();

    static HttpClient MakeClient()
    {
        // Its own client: no cookie jar (GitHub's cookies are never kept), the app's plain User-Agent, room for a slow 15 MB download.
        var handler = new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(Net.Http.UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>Something changed: a look began or ended, a tree came, a step failed. Raised on a background thread.</summary>
    public static event Action? Changed;

    /// <summary>What the download is doing now ("Looking on GitHub for a newer tree", "Downloading 1.0.0 - 4.1 MB"), or null.</summary>
    public static string? Activity { get; private set; }
    /// <summary>The last look's problem ("the download of 1.0.0 failed: ..."), or null when it went well.</summary>
    public static string? Problem { get; private set; }
    /// <summary>When GitHub was last asked, and what it said the newest tag is.</summary>
    public static DateTime? LastLook { get; private set; }
    public static string? LatestOnGitHub { get; private set; }
    public static bool Busy => Activity is not null;
    /// <summary>False in a check run without POE2PT_TREE_GITHUB: the tree is never looked for.</summary>
    public static bool Enabled => _enabled;

    /// <summary>Once, at the app's start: where GitHub is (a check run's override) and the first look.</summary>
    public static void StartAtAppStart(bool testMode)
    {
        if (_configured) return;
        _configured = true;
        _enabled = !testMode;
        if (testMode && Environment.GetEnvironmentVariable("POE2PT_TREE_GITHUB") is { Length: > 0 } where)
        {
            _enabled = true;
            if (!where.Equals("github", StringComparison.OrdinalIgnoreCase))
            {
                _apiBase = where.TrimEnd('/');
                _zipBase = where.TrimEnd('/');
            }
            Log.Info($"Check run: the skill tree is looked for at {_apiBase} (POE2PT_TREE_GITHUB).");
        }
        if (_enabled) _ = CheckAsync("the app's start");
    }

    /// <summary>
    /// One look: GitHub's newest tag against the newest tree kept; a newer one downloaded, checked and put in place. One look at a time (a second
    /// while one runs does nothing). Never throws.
    /// </summary>
    public static async Task CheckAsync(string why)
    {
        if (!_enabled || !await Gate.WaitAsync(0)) return;
        string? tag = null;
        string? work = null;
        var kept = Newest();
        try
        {
            Set("Looking on GitHub for a newer tree");
            tag = await LatestTagAsync();
            LastLook = DateTime.Now;
            LatestOnGitHub = tag;
            if (kept is not null && CompareTags(tag, kept.Tag) <= 0)
            {
                Problem = null;
                Log.Info($"Skill tree: GitHub's newest tree is {tag}, the one kept is {kept.Tag} - nothing downloaded ({why}).");
                return;
            }
            if (!SafeTag.IsMatch(tag)) throw new InvalidDataException($"GitHub's tag \"{tag}\" is not a name the app keeps a folder by");

            // Downloaded into a work folder of its own, unpacked there, checked, and only then moved into place.
            var incoming = Path.Combine(Root, ".incoming");
            Directory.CreateDirectory(incoming);
            work = Path.Combine(incoming, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, "tree.zip");
            var url = $"{_zipBase}/{Repo}/zip/refs/tags/{Uri.EscapeDataString(tag)}";
            await DownloadAsync(url, zip, tag);

            Set($"Checking the tree {tag}");
            var unpacked = Path.Combine(work, "unpacked");
            try { ZipFile.ExtractToDirectory(zip, unpacked); } // refuses entries that would land outside the folder
            catch (InvalidDataException bad) { throw new InvalidDataException($"the zip GitHub sent does not open ({bad.Message.TrimEnd('.')})", bad); }
            var folder = FindTreeFolder(unpacked) ?? throw new InvalidDataException("the zip has no data.json");
            var nodes = CountNodes(Path.Combine(folder, "data.json"));
            if (nodes <= 0) throw new InvalidDataException("its data.json has no nodes");
            if (!Directory.Exists(Path.Combine(folder, "assets"))) Log.Warn($"Skill tree: the tree {tag} has no assets folder - it is drawn without its pictures.");
            File.WriteAllText(Path.Combine(folder, "installed.json"),
                new JsonObject { ["tag"] = tag, ["downloadedAt"] = DateTime.UtcNow, ["source"] = url, ["nodes"] = nodes }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var target = Path.Combine(Root, tag);
            if (Directory.Exists(target))
            {
                // A folder of that name with no readable tree (Newest skipped it): set aside, never deleted.
                var aside = Path.Combine(Root, $".set-aside-{tag}-{DateTime.Now:yyyyMMdd-HHmmss}");
                Directory.Move(target, aside);
                Log.Warn($"Skill tree: data\\skilltree\\{tag} held no readable tree - moved to {Path.GetFileName(aside)}.");
            }
            Directory.Move(folder, target);
            Problem = null;
            // CLAUDE-CHOICE(tree-keep-old): the older trees stay in data\skilltree (about 12 MB each) | IMPLIES: nothing is deleted; the newest is drawn,
            // and an older one can be put back by moving the newer folder out.
            Log.Info($"Skill tree: the tree {tag} downloaded from GitHub and put in place ({nodes:N0} nodes; {why})" +
                     (kept is null ? "." : $" - it replaces {kept.Tag} on the Skill tree, which stays in data\\skilltree."));
        }
        catch (Exception ex)
        {
            var reason = Why(ex);
            Problem = (tag is null ? "the look on GitHub failed: " : $"the download of {tag} failed: ") + reason
                      + (kept is null ? "" : $" - the tree {kept.Tag} stays");
            Log.Warn("Skill tree: " + Problem + $" ({why}).");
        }
        finally
        {
            if (work is not null) try { Directory.Delete(work, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Activity = null;
            Gate.Release();
            Changed?.Invoke();
        }
    }

    static void Set(string activity)
    {
        Activity = activity;
        Changed?.Invoke();
    }

    /// <summary>The latest release's tag; with no release (404), the newest of the tags.</summary>
    static async Task<string> LatestTagAsync()
    {
        using (var response = await Client.GetAsync($"{_apiBase}/repos/{Repo}/releases/latest"))
        {
            if (response.IsSuccessStatusCode)
            {
                var node = JsonNode.Parse(await response.Content.ReadAsStringAsync());
                if ((string?)node?["tag_name"] is { Length: > 0 } tag) return tag;
            }
            else if (response.StatusCode != HttpStatusCode.NotFound) throw new HttpRequestException(Refused(response), null, response.StatusCode);
        }
        using var tags = await Client.GetAsync($"{_apiBase}/repos/{Repo}/tags");
        if (!tags.IsSuccessStatusCode) throw new HttpRequestException(Refused(tags), null, tags.StatusCode);
        var list = JsonNode.Parse(await tags.Content.ReadAsStringAsync()) as JsonArray ?? [];
        var names = list.Select(t => (string?)t?["name"]).OfType<string>().Where(n => n.Length > 0).ToList();
        if (names.Count == 0) throw new InvalidDataException("GitHub lists no release and no tag");
        names.Sort((a, b) => CompareTags(b, a));
        return names[0];
    }

    static string Refused(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429
            ? "GitHub's limit of 60 looks an hour is reached - it tries again in 10 minutes"
            : $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}";

    static async Task DownloadAsync(string url, string file, string tag)
    {
        Set($"Downloading the tree {tag}");
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(Refused(response), null, response.StatusCode);
        await using var from = await response.Content.ReadAsStreamAsync();
        await using var to = File.Create(file);
        var buffer = new byte[81920];
        long total = 0, shown = 0;
        int read;
        while ((read = await from.ReadAsync(buffer)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, read));
            total += read;
            if (total - shown >= 1_000_000) { shown = total; Set($"Downloading the tree {tag} - {total / 1_000_000.0:0.0} MB"); }
        }
    }

    /// <summary>The unpacked folder holding data.json: GitHub's zip has one top folder (poe2-skilltree-export-&lt;tag&gt;), or none.</summary>
    static string? FindTreeFolder(string unpacked)
    {
        if (File.Exists(Path.Combine(unpacked, "data.json"))) return unpacked;
        foreach (var dir in Directory.EnumerateDirectories(unpacked))
            if (File.Exists(Path.Combine(dir, "data.json"))) return dir;
        return null;
    }

    /// <summary>How many nodes data.json holds (it must parse as JSON and have a "nodes" object).</summary>
    static int CountNodes(string file)
    {
        using var stream = File.OpenRead(file);
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Object ? nodes.EnumerateObject().Count() : 0;
    }

    static string Why(Exception ex) => (ex switch
    {
        HttpRequestException { StatusCode: not null } h => h.Message,
        HttpRequestException h => "GitHub could not be reached (" + (h.InnerException?.Message ?? h.Message) + ")",
        TaskCanceledException => "GitHub did not answer in time",
        InvalidDataException d => d.Message,
        JsonException j => "it is not readable JSON (" + j.Message + ")",
        _ => ex.Message,
    }).TrimEnd('.');
}
