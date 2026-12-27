using System.Text.Json;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Data;

public sealed partial class StatIndex
{
    /// <summary>
    /// The trade site's stat list from the copy in the data folder (data/cache/trade-stats.json, which LoadAsync keeps), without a request - for the
    /// game-data reader when it runs before the engine's start (the command line's game-mods). The same reading as LoadAsync. Null when the file is
    /// not there or cannot be read.
    /// </summary>
    public static StatIndex? FromFile(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var index = new StatIndex();
            foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
                foreach (var entry in group.GetProperty("entries").EnumerateArray())
                {
                    var id = J.Str(entry, "id");
                    var text = SiteText(id, J.Str(entry, "text"));
                    if (id.Length == 0 || text.Length == 0) continue;
                    var norm = Normalize(text);
                    if (!index._idsByText.TryGetValue(norm, out var list)) index._idsByText[norm] = list = [];
                    list.Add(id);
                    index._ids.Add(id);
                    index._textByKey.TryAdd(id[(id.IndexOf('.') + 1)..], text);
                }
            return index;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Warn($"The trade site's stat list not read from {file}: {ex.Message}");
            return null;
        }
    }
}
