using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PoE2PriceTool.GameArt;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Art;

/// <summary>
/// The game's own pictures for the window's art frames (base art, currency on the price pills, granted skills' icons, uniques' art), as frozen
/// BitmapSources usable from any thread. The owner's ask (12-06): what we show pulled from the game's files where possible.
/// A picture comes from memory, else from its cached PNG (data/cache/art, read with Windows' own PNG codec), else it is made from the game's files
/// first (<see cref="GameArtFiles"/>: one worker, the shared gate, the index opened read-only and closed after) - never decoded on the window's thread.
///   <see cref="Cached"/>(path): the picture if it is in memory now, else null (never waits, never reads a file) - for a first paint.
///   <see cref="GetAsync"/>(path): the picture, or null when the game has no such picture.
///   <see cref="ForNameAsync"/> (a base or a currency by name), <see cref="ForSkillAsync"/>, <see cref="ForUniqueAsync"/>, <see cref="ForIconAsync"/>
///   (a trade site icon URL, decoded as a string only - nothing is fetched).
/// Example: frame.Source = GameArtImages.Cached(path) ?? await GameArtImages.GetAsync(path);   (await from the window's thread: the work runs
/// elsewhere and the frozen picture comes back to it.)
/// </summary>
public static class GameArtImages
{
    /// <summary>
    /// CLAUDE-CHOICE(art-memory-cap): pictures kept in memory up to 48 MB of pixels (width x height x 4), the least recently used dropped first |
    /// IMPLIES: about 1,500 item pictures of 78x78 or 200 of 160x320; a dropped picture is read again from its PNG (a few ms, off the window's thread).
    /// </summary>
    public const long MemoryCapBytes = 48L * 1024 * 1024;

    static readonly object Lock = new();
    static readonly Dictionary<string, LinkedListNode<(string Key, BitmapSource Image, long Bytes)>> Memory = new(StringComparer.Ordinal);
    static readonly LinkedList<(string Key, BitmapSource Image, long Bytes)> Order = new();   // the most recently used first
    static readonly Dictionary<string, Task<ImageSource?>> Loading = new(StringComparer.Ordinal);
    static long _bytes;

    /// <summary>The picture of a game art path if it is in memory now, else null. Never waits and reads no file.</summary>
    public static ImageSource? Cached(string? ddsPath)
    {
        var key = GameArtPaths.Normalize(ddsPath);
        if (key is null) return null;
        lock (Lock)
        {
            if (!Memory.TryGetValue(key, out var node)) return null;
            Order.Remove(node);
            Order.AddFirst(node);
            return node.Value.Image;
        }
    }

    /// <summary>The picture of a game art path ("Art/2DItems/Currency/CurrencyModValues.dds"; the case and the "Art/" are not needed), or null when the
    /// game has no such picture (or the game is not found). The work runs off the calling thread; asks for the same picture share one load.</summary>
    public static Task<ImageSource?> GetAsync(string? ddsPath)
    {
        var key = GameArtPaths.Normalize(ddsPath);
        if (key is null) return Task.FromResult<ImageSource?>(null);
        if (Cached(key) is { } hit) return Task.FromResult<ImageSource?>(hit);
        lock (Lock)
        {
            if (Loading.TryGetValue(key, out var waiting)) return waiting;
            var task = Task.Run(() => LoadAsync(key));
            Loading[key] = task;
            return task;
        }
    }

    /// <summary>A base's or a currency's picture by its name ("Ancestral Tiara", "Divine Orb"), through EquipmentBases.ArtFor.</summary>
    public static Task<ImageSource?> ForNameAsync(string? name) => GetAsync(GameArtPaths.ForName(name));

    /// <summary>A skill's icon by its name ("Mana Drain" for "Grants Skill: Level 4 Mana Drain"), through the skill icon map (data/cache/skill-icons.json).</summary>
    public static async Task<ImageSource?> ForSkillAsync(string? skillName) =>
        await GetAsync(await Task.Run(() => GameArtNames.SkillIconAsync(skillName)));

    /// <summary>A unique's art by its name ("Lifesprig"), through the unique art map (data/cache/unique-art.json).</summary>
    public static async Task<ImageSource?> ForUniqueAsync(string? uniqueName) =>
        await GetAsync(await Task.Run(() => GameArtNames.UniqueArtAsync(uniqueName)));

    /// <summary>A listing's picture by its trade site icon URL (TradeItem.Icon): the game art path inside the URL - nothing is fetched.</summary>
    public static Task<ImageSource?> ForIconAsync(string? iconUrl) => GetAsync(GameArtPaths.FromIcon(iconUrl));

    static async Task<ImageSource?> LoadAsync(string key)
    {
        try
        {
            var png = GameArtFiles.Cached(key) ?? await GameArtFiles.PngAsync(key).ConfigureAwait(false);
            if (png is null) return null;
            BitmapSource image;
            try { image = Read(png); }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException)
            {
                Log.Warn($"Game art: {png} not read ({ex.Message.TrimEnd('.')})");
                return null;
            }
            Keep(key, image);
            return image;
        }
        finally
        {
            lock (Lock) Loading.Remove(key);
        }
    }

    /// <summary>A PNG read whole with Windows' own codec (WIC) and frozen, so it is usable on the window's thread; the file is closed at once.</summary>
    static BitmapSource Read(string png)
    {
        using var s = GameTables.OpenShared(png);
        var decoder = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        if (frame.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            frame = converted;
        }
        if (frame.CanFreeze) frame.Freeze();
        return frame;
    }

    static void Keep(string key, BitmapSource image)
    {
        var bytes = (long)image.PixelWidth * image.PixelHeight * 4;
        lock (Lock)
        {
            if (Memory.Remove(key, out var old))
            {
                Order.Remove(old);
                _bytes -= old.Value.Bytes;
            }
            Memory[key] = Order.AddFirst((key, image, bytes));
            _bytes += bytes;
            while (_bytes > MemoryCapBytes && Order.Last is { } last && last != Order.First)
            {
                Order.RemoveLast();
                Memory.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }
        }
    }
}
