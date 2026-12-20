using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.App.SkillTree;

/// <summary>
/// The passive trees GGG publishes (github.com/grindinggear/poe2-skilltree-export), kept in data\skilltree\&lt;tag&gt;\ (data.json and assets\, as in
/// the repository) with an installed.json saying when it came. The Skill tree sub-tab draws the newest one kept. Dillon 12-10 02:54: "I'm trying to
/// figure out how we can get that JSON inside the app as soon as we get it." The download (T93) is TreeStore.Download.cs.
/// </summary>
public static partial class TreeStore
{
    /// <summary>A tree kept: its tag ("0.5.2"), its folder and when it was downloaded (null for one put there by hand).</summary>
    public sealed record Installed(string Tag, string Folder, DateTime? DownloadedAt);

    public static string Root => Paths.Data("skilltree");

    /// <summary>The newest tree kept (by its tag, read as a version), or null when there is none. Folders starting with "." are work folders.</summary>
    public static Installed? Newest() => All().FirstOrDefault();

    /// <summary>Every tree kept, newest first.</summary>
    public static List<Installed> All()
    {
        var list = new List<Installed>();
        if (!Directory.Exists(Root)) return list;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.') || !File.Exists(Path.Combine(dir, "data.json"))) continue;
            list.Add(new Installed(name, dir, ReadDownloadedAt(dir)));
        }
        list.Sort((a, b) => CompareTags(b.Tag, a.Tag));
        return list;
    }

    static DateTime? ReadDownloadedAt(string dir)
    {
        try
        {
            var file = Path.Combine(dir, "installed.json");
            if (!File.Exists(file)) return null;
            var node = JsonNode.Parse(File.ReadAllText(file));
            return node?["downloadedAt"]?.GetValue<DateTime>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Two tags compared as versions: their numbers in order ("0.10.0" after "0.9.1"), then as text.
    /// CLAUDE-CHOICE(tree-tag-order): a tag's numbers decide which is newer, "v" or words around them ignored, a tag with fewer parts being older when
    /// the rest is equal ("1.0" before "1.0.1") | IMPLIES: GGG's tags so far (0.4.0, 0.5.0, 0.5.1, 0.5.2) order as released; a tag with no number
    /// sorts before every numbered one.
    /// </summary>
    public static int CompareTags(string a, string b)
    {
        var na = Numbers(a);
        var nb = Numbers(b);
        for (var i = 0; i < Math.Max(na.Count, nb.Count); i++)
        {
            if (i >= na.Count) return -1;
            if (i >= nb.Count) return 1;
            var c = na[i].CompareTo(nb[i]);
            if (c != 0) return c;
        }
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static List<long> Numbers(string tag)
    {
        var list = new List<long>();
        foreach (var part in System.Text.RegularExpressions.Regex.Matches(tag, @"\d+"))
            if (long.TryParse(part.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n)) list.Add(n);
        return list;
    }

    /// <summary>"Tree 0.5.2 from GGG, downloaded 12-10 03:12" (the brief's words), or "No tree yet".</summary>
    public static string Label(Installed? tree) => tree is null
        ? "No tree yet"
        : $"Tree {tree.Tag} from GGG" + (tree.DownloadedAt is { } at ? $", downloaded {at.ToLocalTime():MM-dd HH:mm}" : "");
}
