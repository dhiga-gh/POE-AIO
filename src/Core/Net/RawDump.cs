using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.Net;

/// <summary>
/// Saves the trade site's raw fetch answers to a folder, ONLY when the environment variable POE2PT_RAW_DUMP names one - never by default. For a
/// check run: the item fields the price check's full item display reads from a listing (fractured, mirrored, requirements, sockets and what sits in
/// them, granted skills, the augmented mark on defences - Dillon 12-06 06:52: "I'd rather just have the full item display") are checked against real
/// answers with them. Each answer is one file, "(what)-(time)-(n).json", as the site sent it but with every token field taken out (below).
/// CLAUDE-CHOICE(raw-dump-switch): an environment variable, as the app's other check switches are (POE2PT_DIALOG_SHOTS); a failed write is logged once
/// per run and never stops the fetch.
/// CLAUDE-CHOICE(raw-dump-no-tokens): before saving, any field whose name holds "token" (listing.hideout_token, a signed-in live answer's) is removed
/// at any depth; an answer that is not JSON is not saved at all, since its tokens could not be taken out | IMPLIES: the files never hold a token,
/// and a non-JSON answer (a browser check page) is not kept.
/// </summary>
public static class RawDump
{
    static int _count;
    static int _warned;

    /// <summary>The folder named by POE2PT_RAW_DUMP, or null when it is not set.</summary>
    public static string? Folder => Environment.GetEnvironmentVariable("POE2PT_RAW_DUMP") is { Length: > 0 } dir ? dir : null;

    /// <summary>Writes the answer, its token fields taken out, when the switch is on; does nothing otherwise.</summary>
    public static void Save(string what, string text)
    {
        if (Folder is not { } dir) return;
        try
        {
            if (JsonNode.Parse(text) is not { } root) return;
            StripTokens(root);
            Directory.CreateDirectory(dir);
            var n = Interlocked.Increment(ref _count);
            File.WriteAllText(Path.Combine(dir, $"{what}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{n}.json"), root.ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException)
        {
            if (Interlocked.Exchange(ref _warned, 1) == 0) Log.Warn($"Raw fetch answer not saved to {dir} (POE2PT_RAW_DUMP): {ex.Message}");
        }
    }

    /// <summary>Removes every property whose name holds "token" (any case), at any depth.</summary>
    static void StripTokens(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).Where(k => k.Contains("token", StringComparison.OrdinalIgnoreCase)).ToList()) o.Remove(key);
                foreach (var kv in o) StripTokens(kv.Value);
                break;
            case JsonArray a:
                foreach (var item in a) StripTokens(item);
                break;
        }
    }
}
