using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using PoE2PriceTool.Config;
using PoE2PriceTool.Data;
using PoE2PriceTool.GameFiles;
using PoE2PriceTool.Poe2Db;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// The agent's tools that change the app's own data, not a screen: json_update, crawler_run, data_refresh and job_status. Dillon 12-06 17:50: "I'd love
/// for it as well to be able to rescrape, like rerun crawler against PoE2DB. Go ahead and update JSONs, like check like path of building, or like update
/// new data from path of building sort of thing."
/// </summary>
public static partial class AgentTools
{
    // ---- json_update ----

    /// <summary>A config file json_update may change: its top-level list, the field naming an entry (null: the entry is the name itself, a string), the
    /// entry's type and a check that the whole file still reads.</summary>
    sealed record EditableFile(string File, string List, string? Key, Type? EntryType, Action<byte[]> Reads);

    static T ReadAs<T>(byte[] bytes) => JsonSerializer.Deserialize<T>(bytes, ConfigStore.Options) ?? throw new InvalidDataException("the file reads as nothing");

    /// <summary>
    /// CLAUDE-CHOICE(json-update-files): the files json_update may change are the four he edits by hand that hold lists of entries - crafting-bases.json
    /// (bases, by name), notable-affixes.json (items, by name), unique-lines.json (uniques, by name) and header.json (the first set's items, by the item's
    /// name) | IMPLIES: settings.json goes through settings_set only; stars.json, monitors.json and live-searches.json are changed by their pages' tools;
    /// nothing in data/ (the game's data, the caches) and nothing of Path of Building 2 is ever written.
    /// </summary>
    static readonly EditableFile[] Editable =
    [
        new("crafting-bases.json", "bases", "name", typeof(CraftingBase), b => ReadAs<CraftingBases>(b)),
        new("notable-affixes.json", "items", "name", typeof(NotableItem), b => ReadAs<NotableAffixes>(b)),
        new("unique-lines.json", "uniques", "name", typeof(UniqueSpec), b => ReadAs<UniqueLines>(b)),
        new(HeaderConfig.File, "items", null, null, b => ReadAs<HeaderConfig>(b)),
    ];

    static readonly JsonSerializerOptions EntryOptions = new(ConfigStore.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// json_update. CLAUDE-CHOICE(json-update-entries-only): one entry at a time is added, changed or taken out, and every other byte of the file stays as
    /// he wrote it (Config.JsonEntryEdit): a change sets only the values of the fields given, in place, and a field whose value holds his notes (a //
    /// comment) is refused; a removal cuts only the entry and its one comma, the notes beside it staying where they are, and an entry with notes inside
    /// it is refused; the file as it was is copied to data/backups first; the new file is read back as the app reads it before it replaces the old
    /// (written beside it under a name of its own, then moved over it); one edit at a time, as the pipe can answer several calls at once; an entry's
    /// field the app does not know is refused, and so is a change of the entry's name | IMPLIES: a mistake in the agent's entry never leaves a broken or
    /// half-written file, his quoted words in notable-affixes.json are never lost, and the last copy before each change is in data/backups (one file
    /// per change, never pruned - a CLAUDE choice to look at when the folder grows).
    /// </summary>
    static AgentTool JsonUpdate(AgentToolContext c) => new("json_update",
        "Adds, changes or takes out ONE entry of a config file he edits by hand, keeping the rest of the file - and his notes in it - as it is (a backup " +
        "is made first): crafting-bases.json (crafting bases / projects, by name), notable-affixes.json (what makes an item notable, by name), " +
        "unique-lines.json (a unique's price lines, by name), header.json (the currency prices across the top, by item name). For 'update', give only the " +
        "fields to change; a field that holds his notes, or an entry with notes inside it, is refused (he changes those by hand). Entry fields are the " +
        "file's own (camelCase, as in the file).",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["file"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Editable.Select(f => (JsonNode)f.File)]) },
                ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("add", "update", "remove") },
                ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The entry's name (header.json: the item's name)" },
                ["entry"] = new JsonObject { ["type"] = "object", ["description"] = "add: the whole entry; update: the fields to change" },
            },
            ["required"] = new JsonArray("file", "action", "name"),
            ["additionalProperties"] = false,
        },
        async (args, ct) =>
        {
            var answer = await EditEntryAsync(Str(args, "file") ?? "", Str(args, "action") ?? "", Str(args, "name") ?? throw new AgentToolException("name names the entry."),
                args["entry"] as JsonObject, c.TestMode, ct);
            if (!c.TestMode && c.ConfigChanged is { } changed)
            {
                var file = Editable.First(f => f.File.Equals(Str(args, "file"), StringComparison.OrdinalIgnoreCase)).File;
                await await c.Ui.InvokeAsync(() => changed(file), DispatcherPriority.Normal, ct);
            }
            return answer;
        });

    /// <summary>One edit at a time: the pipe answers several calls at once, and two edits of one file read at once would lose one (the fresh check, F4).</summary>
    static readonly SemaphoreSlim EditGate = new(1, 1);

    /// <summary>
    /// One entry of an editable file added, changed or taken out (json_update's rules above); json_update and crafting_project both write through it. A
    /// check run (testMode) writes the result to data/agent-check/&lt;file&gt;.would.json only. The caller tells the window (ConfigChanged).
    /// </summary>
    internal static async Task<string> EditEntryAsync(string fileName, string actionGiven, string name, JsonObject? given, bool testMode, CancellationToken ct)
    {
        var file = Editable.FirstOrDefault(f => f.File.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                   ?? throw new AgentToolException($"file is one of: {string.Join(", ", Editable.Select(f => f.File))}.");
        var action = actionGiven.ToLowerInvariant();
        var path = Paths.Config(file.File);
        await EditGate.WaitAsync(ct);
        try
        {
            if (!File.Exists(path)) throw new AgentToolException($"{file.File} is not in the config folder.");
            var before = await File.ReadAllBytesAsync(path, ct);
            var bom = before.Length >= 3 && before[0] == 0xEF && before[1] == 0xBB && before[2] == 0xBF ? 3 : 0;
            List<JsonEntryEdit.Entry> entries;
            try { entries = JsonEntryEdit.Find(before, bom, file.List).Entries; }
            catch (InvalidDataException ex) { throw new AgentToolException($"{file.File} was not changed: {ex.Message}."); }
            bool Is(JsonElement e) => file.Key is null
                ? e.ValueKind == JsonValueKind.String && string.Equals(e.GetString(), name, StringComparison.OrdinalIgnoreCase)
                : e.ValueKind == JsonValueKind.Object && e.EnumerateObject().Any(p => p.Name.Equals(file.Key, StringComparison.OrdinalIgnoreCase)
                    && p.Value.ValueKind == JsonValueKind.String && string.Equals(p.Value.GetString(), name, StringComparison.OrdinalIgnoreCase));
            var existing = entries.FirstOrDefault(e => Is(e.Value));

            byte[] after;
            string done;
            object? written;
            try
            {
                switch (action)
                {
                    case "add":
                        if (existing is not null) throw new AgentToolException($"\"{name}\" is already in {file.File}: use update.");
                        var newJson = EntryJson(file, name, given ?? []);
                        after = JsonEntryEdit.Apply(before, file.List, Is, newJson, out done);
                        written = newJson;
                        break;
                    case "update":
                        if (existing is null) throw new AgentToolException($"\"{name}\" is not in {file.File}: use add.");
                        if (file.Key is null) throw new AgentToolException($"{file.File}'s entries are names only: use add and remove.");
                        var fields = UpdateFields(file, name, given ?? throw new AgentToolException("update needs entry: the fields to change."));
                        after = JsonEntryEdit.Update(before, file.List, Is, fields, out done);
                        written = fields.ToDictionary(f => f.Name, f => f.Json);
                        break;
                    case "remove":
                        if (existing is null) throw new AgentToolException($"\"{name}\" is not in {file.File}.");
                        after = JsonEntryEdit.Apply(before, file.List, Is, null, out done);
                        written = null;
                        break;
                    default: throw new AgentToolException("action is add, update or remove.");
                }
                file.Reads(after); // read back as the app reads it
                var now = JsonEntryEdit.Find(after, bom, file.List).Entries;
                var want = entries.Count + (action == "add" ? 1 : action == "remove" ? -1 : 0);
                if (now.Count != want) throw new InvalidDataException($"the list would hold {now.Count} entries, not {want}");
                // The entry as the file now holds it reads as one of the file's entries (its comments skipped, as the app skips them).
                if (action != "remove" && file.EntryType is { } type && now.FirstOrDefault(e => Is(e.Value)) is { } entry)
                    _ = entry.Value.Deserialize(type, ConfigStore.Options) ?? throw new InvalidDataException("the entry reads as nothing");
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or NotSupportedException)
            {
                throw new AgentToolException($"{file.File} was not changed: {ex.Message.TrimEnd('.')}.");
            }

            if (testMode)
            {
                var would = Paths.Data("agent-check", file.File + ".would.json");
                Paths.EnsureParent(would);
                await File.WriteAllBytesAsync(would, after, ct);
                return Json(new { file = file.File, name, wouldBe = done, written, note = $"a check run: {file.File} was not written (the result is in {would})" });
            }
            var backup = Paths.Data("backups", $"{Path.GetFileNameWithoutExtension(file.File)}.{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
            Paths.EnsureParent(backup);
            await File.WriteAllBytesAsync(backup, before, ct);
            var tmp = $"{path}.agent-{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tmp, after, ct);
                File.Move(tmp, path, overwrite: true);
            }
            catch
            {
                // A write or move that failed leaves no temp file beside his (the file itself is as it was).
                try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
            Log.Info($"Agent: {file.File} - \"{name}\" {done} (the file as it was: {backup}).");
            return Json(new { file = file.File, name, done, backup, written });
        }
        finally { EditGate.Release(); }
    }

    /// <summary>The fields the app knows for a file's entries (camelCase, as the files write them).</summary>
    static HashSet<string> KnownFields(EditableFile file) =>
        file.EntryType!.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is not { Condition: System.Text.Json.Serialization.JsonIgnoreCondition.Always })
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A new entry as it will be written: the given fields, its name field set, every field one the app knows, and it reads as the entry type.</summary>
    static string EntryJson(EditableFile file, string name, JsonObject given)
    {
        if (file.Key is null) return JsonSerializer.Serialize(name, EntryOptions);
        var known = KnownFields(file);
        var unknown = given.Select(p => p.Key).Where(k => !known.Contains(k)).ToList();
        if (unknown.Count > 0) throw new AgentToolException($"{file.File} has no field {string.Join(", ", unknown)}; its fields: {string.Join(", ", known)}.");
        var entry = new JsonObject();
        foreach (var (key, value) in given) entry[key] = value?.DeepClone();
        var keyAt = entry.Select(p => p.Key).FirstOrDefault(k => k.Equals(file.Key, StringComparison.OrdinalIgnoreCase)) ?? file.Key;
        entry[keyAt] = name;
        try { _ = JsonSerializer.Deserialize(entry.ToJsonString(), file.EntryType!, ConfigStore.Options) ?? throw new JsonException("it reads as nothing"); }
        catch (JsonException ex) { throw new AgentToolException($"the entry does not read as one of {file.File}'s: {ex.Message}"); }
        return entry.ToJsonString(EntryOptions);
    }

    static readonly JsonSerializerOptions OneLine = new(EntryOptions) { WriteIndented = false };

    /// <summary>
    /// A field's new value as it is written: a list of plain values (texts, numbers) on one line as he writes them - [ "Dagger", "Bow" ] - anything
    /// else indented as the app writes it.
    /// </summary>
    static string ValueJson(JsonNode? value) => value switch
    {
        null => "null",
        JsonArray { Count: 0 } => "[]",
        JsonArray list when list.All(x => x is JsonValue) => "[ " + string.Join(", ", list.Select(x => x!.ToJsonString(OneLine))) + " ]",
        _ => value.ToJsonString(EntryOptions),
    };

    /// <summary>An update's fields, each with its new value's JSON (written in place by JsonEntryEdit.Update): every field one the app knows, the name
    /// never changed (take out and add instead).</summary>
    static List<(string Name, string Json)> UpdateFields(EditableFile file, string name, JsonObject given)
    {
        var known = KnownFields(file);
        var unknown = given.Select(p => p.Key).Where(k => !known.Contains(k)).ToList();
        if (unknown.Count > 0) throw new AgentToolException($"{file.File} has no field {string.Join(", ", unknown)}; its fields: {string.Join(", ", known)}.");
        if (given.Count == 0) throw new AgentToolException("update needs entry: the fields to change.");
        var fields = new List<(string, string)>();
        foreach (var (key, value) in given)
        {
            if (key.Equals(file.Key, StringComparison.OrdinalIgnoreCase))
            {
                if (value is JsonValue v && v.TryGetValue<string>(out var newName) && newName.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                throw new AgentToolException("The entry's name is not changed by update: take it out and add it under the new name.");
            }
            fields.Add((JsonNamingPolicy.CamelCase.ConvertName(key), ValueJson(value)));
        }
        if (fields.Count == 0) throw new AgentToolException("update needs entry: the fields to change.");
        return fields;
    }

    // ---- the slow jobs: crawler_run, data_refresh, job_status ----

    /// <summary>One slow job the agent started: what, when, and how it ended.</summary>
    sealed class BackgroundJob
    {
        public required int Id { get; init; }
        public required string Kind { get; init; }
        public required string What { get; init; }
        public DateTime Started { get; } = DateTime.Now;
        public DateTime? Ended { get; set; }
        public string Outcome { get; set; } = "running";
    }

    static readonly List<BackgroundJob> Jobs = [];
    static int _nextJob;

    /// <summary>
    /// CLAUDE-CHOICE(slow-jobs-answer-at-once): a job that takes minutes (the crawler, a data refresh) answers "started" at once and runs on in the
    /// background; job_status and app_log say how it went; one job of each kind at a time | IMPLIES: the relay's 60 s limit never cuts one off; asking
    /// again while it runs says it is already running instead of starting a second.
    /// </summary>
    static string StartJob(string kind, string what, Func<Task<string>> work)
    {
        BackgroundJob job;
        lock (Jobs)
        {
            if (Jobs.FirstOrDefault(j => j.Kind == kind && j.Ended is null) is { } running)
                return Json(new { started = false, job = running.Id, note = $"{running.What} is already running (started {running.Started:HH:mm}); job_status says when it ends" });
            job = new BackgroundJob { Id = ++_nextJob, Kind = kind, What = what };
            Jobs.Add(job);
        }
        Log.Info($"Agent: {what} started (job {job.Id}).");
        _ = Task.Run(async () =>
        {
            try { job.Outcome = await work(); }
            catch (Exception ex)
            {
                job.Outcome = "failed: " + ex.Message;
                Log.Error("agent", $"{what} failed", ex);
            }
            job.Ended = DateTime.Now;
            Log.Info($"Agent: {what} ended (job {job.Id}): {job.Outcome}");
        });
        return Json(new { started = true, job = job.Id, what, note = "it runs in the background; job_status (or app_log) says how it went" });
    }

    /// <summary>A tool call past the deadline (AgentToolRegistry.Deadline) kept as a job: its answer is the job's outcome when it ends.</summary>
    internal static string AdoptJob(string tool, Task<(string Text, bool Error)> running)
    {
        BackgroundJob job;
        lock (Jobs)
        {
            job = new BackgroundJob { Id = ++_nextJob, Kind = "call " + tool, What = $"the {tool} call" };
            Jobs.Add(job);
        }
        Log.Info($"Agent: {tool} still working after {AgentToolRegistry.Deadline.TotalSeconds:0} s - kept as job {job.Id}.");
        _ = running.ContinueWith(t =>
        {
            var (text, error) = t.Result;
            job.Outcome = (error ? "error: " : "") + (text.Length > 1500 ? text[..1500] + "..." : text);
            job.Ended = DateTime.Now;
            Log.Info($"Agent: job {job.Id} ({tool}) ended.");
        }, TaskScheduler.Default);
        return Json(new
        {
            stillWorking = true, job = job.Id,
            note = $"{tool} is still working after {AgentToolRegistry.Deadline.TotalSeconds:0} s and runs on: job_status gives its answer when it ends - do not call it again",
        });
    }

    static AgentTool JobStatus() => new("job_status",
        "The slow jobs the agent started (the poe2db crawler, data refreshes): what, when, running or how it ended.",
        Schema(),
        (_, _) =>
        {
            lock (Jobs)
                return Task.FromResult(Json(new
                {
                    jobs = Jobs.Select(j => new
                    {
                        job = j.Id, j.What, started = j.Started.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                        ended = j.Ended?.ToString("HH:mm:ss", CultureInfo.InvariantCulture), outcome = j.Outcome,
                    }).ToList(),
                    note = Jobs.Count == 0 ? "no job started in this app run" : null,
                }));
        });

    /// <summary>
    /// crawler_run: the app's own poe2db crawler (Poe2DbSite through ModWeights.RefreshAsync - its 3 s pace, its 120-request cap, robots.txt, its
    /// remembered stops and its stop at any bot check, all as they are), then the weights built again.
    /// CLAUDE-CHOICE(crawler-run-default-age): every page is read again by default (Dillon 12-06 17:50: "I'd love for it as well to be able to
    /// rescrape, like rerun crawler against PoE2DB"), at the crawler's own pace, cap and stops; only_stale reads only pages last read over 7 days ago
    /// (the crawler's own RefreshAge) | IMPLIES: "rerun the crawler" reads poe2db again (up to the 120-page cap, 3 s apart), within
    /// crawler-full-read-6-hours.
    /// CLAUDE-CHOICE(crawler-full-read-6-hours): a full poe2db read at most once every 6 hours, whichever of the agent's tools asks (crawler_run's
    /// every page, data_refresh online_sources' pages over 1 hour old) - the time of the last one is kept in data/agent-crawler-full-read.txt; within the
    /// 6 hours either reads only pages over 7 days old and the answer says when the next full read is allowed. His D-81 words (12-06 17:33 UTC): "I do
    /// want to be a good guest on their site. Like, let's not spam them." | IMPLIES: asking for the crawler or the online re-read again and again sends
    /// poe2db at most one full read in 6 hours, whatever is asked (the app's own weekly read and the CLI's game-data run keep their own ages).
    /// </summary>
    static AgentTool CrawlerRun(AgentToolContext c) => new("crawler_run",
        "Runs the app's poe2db.tw crawler again (one page every 3 s, at most 120 pages, stopping at any refusal or bot check) and rebuilds the modifier " +
        "weights from it. Takes minutes: answers 'started' at once; job_status says how it ended. Reads every page again, at most once every 6 hours " +
        "(within that, only pages over 7 days old, and the answer says when the next full read is allowed); only_stale=true reads only pages over 7 days old.",
        Schema(("only_stale", "boolean", "Read only pages last read over 7 days ago")),
        (args, _) =>
        {
            var (age, all, held) = Bool(args, "only_stale") == true ? (Poe2DbSite.RefreshAge, false, (string?)null) : Poe2DbRead(TimeSpan.Zero);
            if (c.TestMode)
                return Task.FromResult(Json(new
                {
                    wouldStart = $"the poe2db crawler ({(all ? "every page" : "pages last read over 7 days ago")}, 3 s apart, at most {Poe2DbSite.CapPerRun})",
                    fullRead = held,
                    pagesSaved = Poe2DbSite.ClassPages().Count,
                    note = "a check run: nothing was sent",
                }));
            var started = StartJob("crawler", $"the poe2db crawler ({(all ? "every page" : "pages over 7 days old")})", async () =>
            {
                // Kept when the full read starts (not when one is asked while another runs), so a stopped full read still counts.
                if (all) await RecordFullCrawlAsync();
                return (await ModWeights.RefreshAsync(age)).Line;
            });
            return Task.FromResult(held is null ? started : Json(new { started = JsonNode.Parse(started), fullRead = held }));
        });

    static readonly TimeSpan FullCrawlEvery = TimeSpan.FromHours(6);

    /// <summary>A job's "started" answer with the line saying the full poe2db read was held back, when it was.</summary>
    static string WithHeld(string started, string? held) => held is null ? started : Json(new { started = JsonNode.Parse(started), poe2db = held });
    static string FullCrawlFile => Paths.Data("agent-crawler-full-read.txt");

    /// <summary>
    /// The poe2db read an agent tool may start (crawler-full-read-6-hours): the full read it asks for - pages older than `fullAge` - when none was done in
    /// the last 6 hours, else pages over 7 days old, with the line that says so (Held).
    /// </summary>
    static (TimeSpan Age, bool Full, string? Held) Poe2DbRead(TimeSpan fullAge)
    {
        var last = LastFullCrawl();
        if (last is not { } at || DateTime.Now >= at + FullCrawlEvery) return (fullAge, true, null);
        return (Poe2DbSite.RefreshAge, false,
            $"a full poe2db read was done at {at:HH:mm}; the next is allowed at {at + FullCrawlEvery:HH:mm} (one in 6 hours, whichever tool asks), so this one reads only poe2db pages over 7 days old");
    }

    /// <summary>A full poe2db read starts now: kept for crawler-full-read-6-hours.</summary>
    static Task RecordFullCrawlAsync() => File.WriteAllTextAsync(FullCrawlFile, DateTime.Now.ToString("o", CultureInfo.InvariantCulture));

    /// <summary>When an agent tool last started a full poe2db read (crawler-full-read-6-hours), or null.</summary>
    static DateTime? LastFullCrawl()
    {
        try
        {
            return File.Exists(FullCrawlFile) && DateTime.TryParse(File.ReadAllText(FullCrawlFile).Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var at) ? at.ToLocalTime() : null;
        }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// data_refresh. CLAUDE-CHOICE(data-refresh-kinds): "game_data" builds data/game again from the game's own files with Path of Building 2's unique
    /// lines (his Path of Building 2 read only, else its files from GitHub as the build already fetches them) - the Compendium's data; "online_sources"
    /// is the release-day re-read (SourceRefresh.AllAsync: RePoE's two files, Path of Building 2's unique files, the trade site's two lists through the
    /// request guard, then poe2db's pages at the crawler's pace) | IMPLIES: "update new data from Path of Building" is game_data - when it is built, an
    /// open Compendium page builds its index again from it, as its Accept does (GameDataChanged), so the new lines show without a restart; a page not
    /// opened yet reads it when first shown - or online_sources (the cached copies; the app reads them at its next start); neither writes into Path of
    /// Building 2.
    /// </summary>
    static AgentTool DataRefresh(AgentToolContext c) => new("data_refresh",
        "Refreshes the app's data. game_data: rebuilds the Compendium's data from the game's own files and Path of Building 2's unique lines (about a " +
        "minute). online_sources: the release-day re-read - RePoE's files, Path of Building 2's unique files, the trade site's lists and poe2db (minutes). " +
        "Answers 'started' at once; job_status says how it ended.",
        Schema(("what", "enum:game_data|online_sources", "Which data to refresh")),
        async (args, _) =>
        {
            var what = Str(args, "what")?.ToLowerInvariant() ?? throw new AgentToolException("what is game_data or online_sources.");
            var folder = await c.Ui.InvokeAsync(() => c.Engine.Settings.GameFolder);
            var (poe2dbAge, poe2dbFull, poe2dbHeld) = Poe2DbRead(Poe2DbSite.ReleaseDayAge);
            if (c.TestMode)
                return Json(new
                {
                    wouldStart = what == "game_data" ? "data/game built again from the game's files and Path of Building 2's unique lines"
                        : $"the release-day re-read: RePoE's files, Path of Building 2's unique files, the trade site's lists, poe2db ({(poe2dbFull ? "pages over 1 hour old" : "pages over 7 days old")})",
                    poe2db = what == "online_sources" ? poe2dbHeld : null,
                    gameFound = GameInstall.Find(folder) is not null,
                    pathOfBuilding2Found = Pob2Uniques.FindInstall() is not null,
                    note = "a check run: nothing was sent and nothing built",
                });
            return what switch
            {
                "game_data" => StartJob("game_data", "the game data rebuild (game files and Path of Building 2's unique lines)", async () =>
                {
                    var set = await GameData.LoadAsync(GameInstall.Find(folder), rebuild: true);
                    if (set is not null && c.GameDataChanged is { } shown) await await c.Ui.InvokeAsync(() => shown(set));
                    return set?.Manifest is { } m ? "data/game built: " + GameData.CountsLine(m) : "not built (the game was not found and data/game has no files)";
                }),
                "online_sources" => WithHeld(StartJob("online_sources", "the release-day re-read of the online sources", async () =>
                {
                    if (poe2dbFull) await RecordFullCrawlAsync();
                    return string.Join("; ", (await SourceRefresh.AllAsync(c.Engine.Guard, c.Engine.Trade, poe2dbAge: poe2dbAge)).Select(o => o.Line));
                }), poe2dbHeld),
                _ => throw new AgentToolException("what is game_data or online_sources."),
            };
        });
}
