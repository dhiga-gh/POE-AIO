using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.App.SkillTree;

/// <summary>
/// T106, GGG's .build files (Dillon 12-10 06:1x: "ideally it's putting it in the right place for you too, so that you don't have to do anything to
/// load it. It just like places it in where GGG wants it. And then it'd be great too if you could like load your .build files in here."). The game's
/// place is Documents\My Games\Path of Exile 2\BuildPlanner\ (VERIFIED on his PC); a file is JSON, "a single Build object" (GGG's
/// pathofexile.com/developer/docs/game, Build Planner): "name", "author", "ascendancy", "passives", "skills" at the TOP of the file.
/// T115 (Dillon 12-10 16:11 UTC, the game's "'name' field must exist, and be of non-zero length"): files were written inside a {"Build": ...}
/// wrapper copied from his Twisters file, which the game refuses; the page now writes GGG's layout (tree-logic.js toBuild) and still reads both.
/// Written with two-space indents, \n line ends, no closing newline and no escaping of &lt; &gt; (his Twisters file's spacing; JSON spacing
/// is not read by the game).
/// The page maps the nodes (tree-logic.js fromBuild / toBuild); this side only lists, reads and writes files.
/// Claude's check runs (TestMode) never touch his BuildPlanner: they use POE2PT_TREE_BUILDS, or data\BuildPlanner-check in the check's data folder.
/// </summary>
public static class TreeBuildFiles
{
    public const string Extension = ".build";

    /// <summary>A .build larger than this is not read (his example is 11.6 KB).</summary>
    public const long MaxBytes = 4 * 1024 * 1024;

    static readonly JsonSerializerOptions Written = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // GGG writes "<green>{ T4 }" as it is
    };

    /// <summary>The folder the game reads builds from, or the check runs' own.</summary>
    public static string Folder(bool testMode)
    {
        if (testMode)
            return Environment.GetEnvironmentVariable("POE2PT_TREE_BUILDS") is { Length: > 0 } check ? check : Paths.Data("BuildPlanner-check");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2", "BuildPlanner");
    }

    /// <summary>The .build files in the folder, newest first: file name (no folder) and when it was written. Empty when the folder is missing.</summary>
    public static List<(string File, DateTime Written)> List(string folder)
    {
        var list = new List<(string, DateTime)>();
        try
        {
            if (!Directory.Exists(folder)) return list;
            foreach (var path in Directory.EnumerateFiles(folder, "*" + Extension))
                list.Add((Path.GetFileName(path), File.GetLastWriteTime(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Skill tree: the build folder was not read ({ex.Message}).");
        }
        list.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        return list;
    }

    /// <summary>A file in the folder by its name only (no other folder can be named through it); null when the name is not a .build name.</summary>
    public static string? InFolder(string folder, string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        var name = Path.GetFileName(file.Trim());
        if (name.Length == 0 || name != file.Trim() || !name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return null;
        return Path.Combine(folder, name);
    }

    /// <summary>A file read as JSON. Throws IOException, UnauthorizedAccessException or JsonException (the caller says it in his words).</summary>
    public static JsonNode Read(string path) => Parse(ReadText(path));

    /// <summary>
    /// A file's text, checked to be JSON. The page is given the text, not a parsed value: a message between the app and its browser carries an
    /// object's fields in name order (Chromium's own JSON), and a .build saved again keeps the fields in the file's own order (VERIFIED: the first
    /// check run's round trip came back alphabetical).
    /// </summary>
    public static string ReadText(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes) throw new IOException($"{info.Name} is {info.Length / 1024} KB - not a build file");
        var text = File.ReadAllText(path);
        Parse(text);
        return text;
    }

    public static JsonNode Parse(string text) =>
        JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
        ?? throw new JsonException("the file is empty");

    /// <summary>
    /// The file name for a build name: GGG's own (his "Twisters Spirit Walker League Start" is Twisters_Spirit_Walker_League_Start.build) - spaces as
    /// underscores, characters a file name cannot hold left out. Null when nothing is left.
    /// CLAUDE-CHOICE(build-file-name): the file is the name with spaces made underscores, as his example | IMPLIES: "My Build" and "My_Build" are
    /// one file (the overwrite question asks first); a name of only / \ : * ? " &lt; &gt; | is refused.
    /// </summary>
    public static string? FileNameFor(string? buildName)
    {
        if (string.IsNullOrWhiteSpace(buildName)) return null;
        var bad = Path.GetInvalidFileNameChars();
        var chars = buildName.Trim().Select(c => c == ' ' ? '_' : c).Where(c => !bad.Contains(c)).ToArray();
        var name = new string(chars).Trim('.', '_');
        if (name.Length == 0) return null;
        if (name.Length > 120) name = name[..120];
        return name + Extension;
    }

    /// <summary>
    /// Written through a temporary file, in GGG's layout. CLAUDE-CHOICE(build-temp-outside): the temporary file is in the app's own temp folder,
    /// not beside the file - the game watches its BuildPlanner folder and reads what changes there (its strings: "Failed to rename file") |
    /// IMPLIES: when the two folders are on different drives the move is a copy and delete, so the game could see a part-written file then.
    /// </summary>
    public static void Write(string path, JsonNode build)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temps = Paths.Data("temp");
        Directory.CreateDirectory(temps);
        var temp = Path.Combine(temps, Path.GetFileName(path) + "." + Environment.ProcessId + ".tmp");
        File.WriteAllText(temp, build.ToJsonString(Written));
        File.Move(temp, path, overwrite: true);
    }
}
