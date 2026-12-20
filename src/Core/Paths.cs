using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoE2PriceTool;

/// <summary>
/// Where the app keeps its files. The config folder holds the JSON files Dillon edits (settings, header, notable affixes, crafting bases):
/// the repo's config folder when the app runs from the repo, else %APPDATA%\PoE2PriceTool\config (or POE2PT_CONFIG if set).
/// The data folder holds the caches, the request guard's counts, price history, learned tiers and the logs: the repo's data folder beside config when the
/// app runs from the repo, else %LOCALAPPDATA%\PoE2PriceTool (or POE2PT_DATA if set). VERIFIED 12-06: Windows gives a copy of the app started from inside
/// the Claude app (Claude's checks) a private %LOCALAPPDATA% of its own, so two copies kept two logs and two request counts. CLAUDE-CHOICE(data-folder):
/// the repo's data folder (not committed) is one place for every copy. The browser's sign-in stays in %LOCALAPPDATA% (<see cref="BrowserDir"/>); Claude's check runs use a profile of their own in the data
/// folder (webview2-check), as a copy started from Claude's side can read his profile (VERIFIED 12-06: it showed him signed in).
/// </summary>
public static class Paths
{
    public static string ConfigDir { get; } = FindConfigDir();
    public static string DataDir { get; } = FindDataDir();

    /// <summary>The app's browser profile (his trade site sign-in): per Windows user, and per container, never in the shared data folder.</summary>
    public static string BrowserDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoE2PriceTool", "webview2");

    public static string Data(params string[] parts) => Path.Combine([DataDir, .. parts]);
    public static string Config(string name) => Path.Combine(ConfigDir, name);

    public static string EnsureParent(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return file;
    }

    static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>The repo folder (the one holding config/settings.json) when the app runs from inside it, else null.</summary>
    static string? RepoDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "config", "settings.json"))) return dir.FullName;
        return null;
    }

    static string FindConfigDir()
    {
        var env = Environment.GetEnvironmentVariable("POE2PT_CONFIG");
        if (!string.IsNullOrWhiteSpace(env)) return Ensure(env);
        if (RepoDir() is { } repo) return Path.Combine(repo, "config");
        return Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PoE2PriceTool", "config"));
    }

    static string FindDataDir()
    {
        var env = Environment.GetEnvironmentVariable("POE2PT_DATA");
        if (!string.IsNullOrWhiteSpace(env)) return Ensure(env);
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoE2PriceTool");
        if (RepoDir() is not { } repo) return Ensure(old);
        var dir = Path.Combine(repo, "data");
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
            // Once: what the app kept in %LOCALAPPDATA% comes along (caches, counts, learned tiers, history), so nothing is downloaded or learned again.
            try { CopyAll(old, dir); } catch (Exception) { }
        }
        return dir;
    }

    static void CopyAll(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        foreach (var file in Directory.GetFiles(from))
            try { File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false); } catch (IOException) { }
        foreach (var sub in Directory.GetDirectories(from))
        {
            if (Path.GetFileName(sub).Equals("webview2", StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(to, Path.GetFileName(sub));
            Directory.CreateDirectory(target);
            CopyAll(sub, target);
        }
    }
}

/// <summary>
/// The app's logs, all in the data folder: log.txt (a line for everything the app reports, shown in the window's status line and the command line),
/// errors.jsonl (every error with where it happened, what led to it and the exception) and the records other parts write (checks.jsonl, a record per
/// price check). Dillon 12-06 01:27: "Can the log system more just so that you can track the errors that happen so that we can resolve them easier".
/// </summary>
public static class Log
{
    static readonly object Gate = new();
    public static event Action<string>? Line;

    static readonly JsonSerializerOptions RecordOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    /// <summary>CLAUDE-CHOICE(log-size): a log file past 5 MB moves to "<name>.1" (the one before it is dropped), so the logs never grow without end.</summary>
    const long MaxBytes = 5_000_000;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);

    /// <summary>
    /// A line for log.txt only, as Info is written, but it does not raise <see cref="Line"/> - so a long line (the game data's full counts) never
    /// becomes the window's status text or the command line's output.
    /// CLAUDE-CHOICE(log-detail-level): written with the level DETAIL | IMPLIES: these lines are found in log.txt by "DETAIL", apart from INFO.
    /// </summary>
    public static void Detail(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} DETAIL {message}";
        lock (Gate) Append(Paths.Data("log.txt"), line);
    }

    /// <summary>An error: a line in log.txt, and a record in errors.jsonl with where, what, the exception in full and what led to it (context).</summary>
    public static void Error(string where, string message, Exception? ex = null, object? context = null)
    {
        Write("ERROR", $"{where}: {message}" + (ex is null ? "" : $" ({ex.GetType().Name}: {ex.Message})"));
        Record("errors.jsonl", new { time = DateTime.Now, where, message, error = ex?.GetType().FullName, detail = ex?.Message, stack = ex?.ToString(), context });
    }

    /// <summary>One JSON line appended to a file in the data folder (errors.jsonl, checks.jsonl). Never throws.</summary>
    public static void Record(string file, object record)
    {
        string json;
        try { json = JsonSerializer.Serialize(record, record.GetType(), RecordOptions); }
        catch (Exception ex) { json = JsonSerializer.Serialize(new { time = DateTime.Now, file, notRecorded = ex.Message }); }
        lock (Gate) Append(Paths.Data(file), json);
    }

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}";
        lock (Gate) Append(Paths.Data("log.txt"), line);
        Line?.Invoke(line);
    }

    /// <summary>Appends a line; another copy of the app or the command line may write the same file, so it opens shared and tries three times.</summary>
    static void Append(string path, string line)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes) File.Move(path, path + ".1", overwrite: true);
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var writer = new StreamWriter(stream);
                writer.WriteLine(line);
                return;
            }
            catch (IOException) { Thread.Sleep(25); }
            catch (UnauthorizedAccessException) { return; }
        }
    }
}
