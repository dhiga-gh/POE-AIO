using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace PoE2PriceTool.App.Campaign;

/// <summary>
/// The guide's pictures, fetched from their URLs on cdn.mobalytics.gg when the panel shows them, and kept in memory only (CLAUDE-CHOICE(guide-in-memory):
/// WPF's own picture loading from a URL writes a temporary file, so the bytes are fetched here and decoded from memory).
/// CLAUDE-CHOICE(pictures-only-mobalytics): only https URLs on mobalytics.gg (and its subdomains) are fetched | IMPLIES: a picture address in the page's
/// data that points anywhere else is not loaded ("not from the guide's site").
/// CLAUDE-CHOICE(picture-decode-size): a picture is decoded to fit 1000 x 600 pixels at most | IMPLIES: sharp in the 412 x 250 frame up to a 2x screen
/// scale (4K at 1080p's layout), about 2.4 MB each in memory.
/// CLAUDE-CHOICE(picture-cache-24): the 24 pictures shown last stay in memory; older ones are fetched again when shown | IMPLIES: at most about 60 MB.
/// THREADS: <see cref="GetAsync"/> may be called from any thread; the bitmaps are frozen, usable on any thread.
/// </summary>
public static class GuidePictures
{
    const int Keep = 24, MaxWidth = 1000, MaxHeight = 600;

    static readonly HttpClient Http = MakeClient();
    static readonly object Gate = new();
    static readonly Dictionary<string, Task<BitmapSource>> Cache = new(StringComparer.Ordinal);
    static readonly LinkedList<string> Order = new();

    static HttpClient MakeClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        }) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PoE2PriceTool/1.0 (campaign mode)");
        client.DefaultRequestHeaders.Accept.ParseAdd("image/avif,image/webp,image/png,image/*;q=0.8");
        return client;
    }

    /// <summary>The picture, fetched once and kept (up to <see cref="Keep"/>); a failed fetch is not kept, so showing it again tries again.</summary>
    public static Task<BitmapSource> GetAsync(string url)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(url, out var known) && !known.IsFaulted && !known.IsCanceled)
            {
                Order.Remove(url);
                Order.AddFirst(url);
                return known;
            }
            var task = FetchAsync(url);
            Cache[url] = task;
            Order.Remove(url);
            Order.AddFirst(url);
            while (Order.Count > Keep)
            {
                Cache.Remove(Order.Last!.Value);
                Order.RemoveLast();
            }
            return task;
        }
    }

    static async Task<BitmapSource> FetchAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !(uri.Host.Equals("mobalytics.gg", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".mobalytics.gg", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("not from the guide's site");
        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseContentRead).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        return await Task.Run(() => Decode(bytes)).ConfigureAwait(false);
    }

    static BitmapSource Decode(byte[] bytes)
    {
        int width, height;
        using (var probe = new MemoryStream(bytes, writable: false))
        {
            var frame = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            width = frame.PixelWidth;
            height = frame.PixelHeight;
        }
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes, writable: false);
        if (width > MaxWidth || height > MaxHeight)
        {
            // One side is given; the other follows the picture's own shape.
            if ((double)width / MaxWidth >= (double)height / MaxHeight) image.DecodePixelWidth = MaxWidth;
            else image.DecodePixelHeight = MaxHeight;
        }
        image.EndInit();
        image.Freeze();
        return image;
    }
}
