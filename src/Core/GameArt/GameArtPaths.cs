using System.Text;
using System.Text.Json;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.GameArt;

/// <summary>
/// The game's art paths: the one form every part uses (lower case, "art/" first, ".dds" last, forward slashes), the cache file of a path, and the path
/// of a base, a currency or a trade site icon.
/// </summary>
public static class GameArtPaths
{
    /// <summary>
    /// A path in the one form: "Art/2DItems/Armours/Helmets/Basetypes/HelmetInt08.dds", "2DItems/Currency/CurrencyModValues" (the trade site's "f")
    /// and "art\2ditems\...\x.png" all become "art/2ditems/.../x.dds". Null for an empty or unusable path.
    /// </summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim().Replace('\\', '/').TrimStart('/').ToLowerInvariant();
        if (p.Contains("..") || p.Contains(':')) return null;
        if (!p.StartsWith("art/", StringComparison.Ordinal)) p = "art/" + p;
        if (p.EndsWith(".png", StringComparison.Ordinal)) p = p[..^4];
        if (!p.EndsWith(".dds", StringComparison.Ordinal)) p += ".dds";
        return p;
    }

    /// <summary>
    /// The cache's version: a folder of its own under data/cache/art, so PNGs made by an earlier reader are never used.
    /// CLAUDE-CHOICE(art-cache-version): v2 = straight alpha (CHKA A1); the v1 files (data/cache/art/art/...) are left where they are, unread | IMPLIES:
    /// every picture is made again once after this change (about 10 ms each); the old folder (about 3.5 MB per 100 pictures) can be deleted by hand.
    /// </summary>
    public const string CacheVersion = "v2";

    /// <summary>The cached PNG of a game path: data/cache/art/v2/ and the game's path below it, ".dds" made ".png" (e.g.
    /// data/cache/art/v2/art/2ditems/currency/currencymodvalues.png).</summary>
    public static string CacheFile(string normalizedPath) =>
        Paths.Data(["cache", "art", CacheVersion, .. normalizedPath[..^4].Split('/')]) + ".png";

    /// <summary>The cache folder (every version's).</summary>
    public static string CacheDir => Paths.Data("cache", "art");

    /// <summary>A base's or a currency's art by its name ("Ancestral Tiara", "Divine Orb"): RePoE's dds_file through <see cref="EquipmentBases.ArtFor"/>,
    /// in the one form; null when the name is not known.</summary>
    public static string? ForName(string? name) => Normalize(EquipmentBases.ArtFor(name));

    /// <summary>
    /// The art path inside a trade site icon URL, decoded from the string only (nothing fetched): the segment after "/gen/image/" is base64url JSON,
    /// e.g. [25,14,{"f":"2DItems/Currency/CurrencyIdentification","scale":1,"realm":"poe2"}], whose "f" is the art's path without "Art/" and ".dds".
    /// VERIFIED 12-06 on the 771 image URLs of the cached trade-static.json. A URL of the form ".../image/Art/2DItems/....png" gives its path too.
    /// Null when the URL holds no art path.
    /// </summary>
    public static string? FromIcon(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Replace("\\/", "/");
        var at = u.IndexOf("/gen/image/", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            var seg = u[(at + "/gen/image/".Length)..];
            var end = seg.IndexOfAny(['/', '?', '#']);
            if (end >= 0) seg = seg[..end];
            if (DecodeBase64Url(seg) is not { } json) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                return FindF(doc.RootElement) is { } f ? Normalize(f) : null;
            }
            catch (JsonException) { return null; }
        }
        var art = u.IndexOf("/image/Art/", StringComparison.OrdinalIgnoreCase);
        if (art >= 0)
        {
            var p = u[(art + "/image/".Length)..];
            var end = p.IndexOfAny(['?', '#']);
            return Normalize(end >= 0 ? p[..end] : p);
        }
        return null;
    }

    static string? FindF(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                if (e.TryGetProperty("f", out var f) && f.ValueKind == JsonValueKind.String) return f.GetString();
                foreach (var p in e.EnumerateObject()) if (FindF(p.Value) is { } x) return x;
                return null;
            case JsonValueKind.Array:
                foreach (var v in e.EnumerateArray()) if (FindF(v) is { } x) return x;
                return null;
            default: return null;
        }
    }

    static string? DecodeBase64Url(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        b += (b.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(b)); }
        catch (FormatException) { return null; }
    }
}
