using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Builds;

/// <summary>A build that was not read, said in words the page shows as they are.</summary>
public sealed class BuildImportException(string message) : Exception(message);

/// <summary>
/// What was pasted into the build importer (Dillon 12-16 21:02 UTC: "I want to build a build importer to import your build directly into the game"):
/// a Path of Building code (URL-safe base64 of zlib-packed XML), a link to one, its XML, or a .build file's JSON.
/// CLAUDE-CHOICE(import-sources): "your build" comes from where builds are made and shared - Path of Building (PoE2): its code, a link to a site that
/// hosts its codes, a build it saved on this PC - or any .build file | IMPLIES: a page that only shows a build (a guide, poe.ninja's character page)
/// is not read: the Path of Building code copied from it is what is pasted here.
/// </summary>
public static partial class PobCode
{
    public enum Kind { Nothing, Link, Code, Xml, BuildFile }

    /// <summary>The most that is read: a pasted code or a site's answer, and the XML it unpacks to.</summary>
    public const int MaxCode = 6 * 1024 * 1024, MaxXml = 48 * 1024 * 1024;

    public static Kind KindOf(string? text)
    {
        var t = (text ?? "").Trim().TrimStart('﻿');
        if (t.Length == 0) return Kind.Nothing;
        if (t[0] == '<') return Kind.Xml;
        if (t[0] == '{') return Kind.BuildFile;
        return t.Length < 2000 && LinkShape().IsMatch(t) ? Kind.Link : Kind.Code;
    }

    [GeneratedRegex(@"^(https?://)?([a-z0-9-]+\.)+[a-z]{2,}(/\S*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinkShape();

    /// <summary>The sites that host codes, and where each gives the code alone - Path of Building's own list (Modules/BuildSiteTools.lua, MIT; its PoE2 side).</summary>
    static readonly (string Host, string Page, string Raw)[] Sites =
    [
        ("maxroll.gg", "^/poe2/pob/([A-Za-z0-9_-]+)", "https://maxroll.gg/poe2/api/pob/{0}"),
        ("pob.codes", "^/b/([A-Za-z0-9_-]+)", "https://api.pob.codes/{0}/raw"),
        ("pobb.in", "^/((?:u/[^/]+/)?[A-Za-z0-9_-]+)$", "https://pobb.in/pob/{0}"),
        ("poe.ninja", "^/(?:poe2/)?pob/([A-Za-z0-9_-]+)", "https://poe.ninja/poe2/pob/raw/{0}"),
        ("poe2db.tw", "^/(?:[a-z]{2}/)?pob/([A-Za-z0-9_-]+)", "https://poe2db.tw/pob/{0}/raw"),
        ("pastebin.com", "^/(?:raw/)?([A-Za-z0-9]+)$", "https://pastebin.com/raw/{0}"),
        ("pastebinp.com", "^/(?:raw/)?([A-Za-z0-9]+)$", "https://pastebinp.com/raw/{0}"),
        ("pobarchives.com", "^/build/([A-Za-z0-9_-]+)", "https://pobarchives.com/build/{0}/raw"), // not on that list: found 12-16, it hosts 1.0 builds
        ("rentry.co", "^/(?:paste/)?([A-Za-z0-9_-]+)", "https://rentry.co/paste/{0}/raw"),
    ];

    /// <summary>The sites' names, for the page.</summary>
    public static string SiteNames => string.Join(", ", Sites.Select(s => s.Host));

    /// <summary>The address that answers with a link's code alone. Throws in words when the site is not one that hosts codes.</summary>
    public static Uri RawAddress(string link)
    {
        var t = link.Trim();
        if (!t.Contains("://", StringComparison.Ordinal)) t = "https://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)) throw new BuildImportException("That is not a link.");
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        foreach (var (name, page, raw) in Sites)
        {
            if (!host.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            var m = Regex.Match(uri.AbsolutePath.TrimEnd('/'), page, RegexOptions.CultureInvariant);
            if (m.Success) return new Uri(string.Format(CultureInfo.InvariantCulture, raw, m.Groups[1].Value));
            throw new BuildImportException($"That {name} page is not a Path of Building link. Copy the Path of Building code on that page and paste it here.");
        }
        throw new BuildImportException($"{host} does not host Path of Building codes. Copy the Path of Building code on that page and paste it here (links work from {SiteNames}).");
    }

    static bool IsSite(Uri u) => u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort
        && Sites.Any(s => u.Host.Equals(s.Host, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + s.Host, StringComparison.OrdinalIgnoreCase));

    static readonly Lazy<HttpClient> Client = new(() =>
    {
        // Its own client: no cookies, the app's plain User-Agent, and no redirect followed by itself (one to another site is refused below).
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(Net.Http.UserAgent);
        return client;
    });

    /// <summary>A link's code, read from its site (only after he asked for it).</summary>
    public static async Task<string> ReadLinkAsync(string link, CancellationToken ct = default)
    {
        var at = RawAddress(link);
        try
        {
            for (var hop = 0; hop < 4; hop++)
            {
                using var answer = await Client.Value.GetAsync(at, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if ((int)answer.StatusCode is >= 300 and < 400 && answer.Headers.Location is { } to)
                {
                    var next = to.IsAbsoluteUri ? to : new Uri(at, to);
                    if (!IsSite(next)) throw new BuildImportException($"{at.Host} sent the app on to another site ({next.Host}), which it does not follow.");
                    at = next;
                    continue;
                }
                if (answer.StatusCode == HttpStatusCode.NotFound) throw new BuildImportException($"{at.Host} has no build at that link.");
                if (!answer.IsSuccessStatusCode) throw new BuildImportException($"{at.Host} answered {(int)answer.StatusCode}. Copy the Path of Building code on the page and paste it here.");
                using var stream = await answer.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var text = Encoding.UTF8.GetString(ReadUpTo(stream, MaxCode, "The site's answer")).Trim();
                if (KindOf(text) is not Kind.Code || text.Contains(' ')) throw new BuildImportException($"{at.Host} answered with a page, not a code. Copy the Path of Building code on the page and paste it here.");
                return text;
            }
            throw new BuildImportException($"{at.Host} kept sending the app on.");
        }
        catch (HttpRequestException ex) { throw new BuildImportException($"{at.Host} could not be reached ({ex.Message})."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new BuildImportException($"{at.Host} did not answer in 30 seconds."); }
    }

    /// <summary>A code unpacked to its XML.</summary>
    public static string Decode(string code)
    {
        var sb = new StringBuilder(code.Length + 4);
        foreach (var c in code)
        {
            if (char.IsWhiteSpace(c) || c == '=') continue;
            sb.Append(c switch { '-' => '+', '_' => '/', _ => c });
        }
        if (sb.Length > MaxCode) throw new BuildImportException("That is too long to be a Path of Building code.");
        while (sb.Length % 4 != 0) sb.Append('=');
        byte[] packed;
        try { packed = Convert.FromBase64String(sb.ToString()); }
        catch (FormatException) { throw new BuildImportException("That is not a Path of Building code, a link or a .build file. If it was cut off, copy it again."); }
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress);
            return Encoding.UTF8.GetString(ReadUpTo(zlib, MaxXml, "The build"));
        }
        catch (InvalidDataException) { throw new BuildImportException("That is not a Path of Building code, or part of it is missing. Copy it again."); }
    }

    /// <summary>The XML packed as Path of Building packs it (the checks' made-up builds).</summary>
    public static string Encode(string xml)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(Encoding.UTF8.GetBytes(xml));
        return Convert.ToBase64String(packed.ToArray()).Replace('+', '-').Replace('/', '_');
    }

    static byte[] ReadUpTo(Stream from, int most, string what)
    {
        using var all = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
            {
                all.Write(buffer, 0, n);
                if (all.Length > most) throw new BuildImportException($"{what} is over {most / (1024 * 1024)} MB, which no build is.");
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
        return all.ToArray();
    }
}
