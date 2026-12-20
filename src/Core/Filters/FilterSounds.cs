namespace PoE2PriceTool.Filters;

/// <summary>A sound file a filter can name: the name it has in the filter folder, and what it is called on the page.</summary>
public sealed record FilterSoundFile(string File, string Name, string Voice);

/// <summary>
/// The sound files FilterBlade offers. Dillon 12-17 06:53 UTC: "There's a bunch of default sounds too that it should be in filter Blake. Can we take those so
/// that we have them?" Its own nine lie beside the app (from NeverSink's public files, MIT); the other voices it lists (Maven, the streamers) are fetched from
/// its site one at a time, the first time he plays or picks one, and kept in data/filters/sounds.
/// CLAUDE-CHOICE(filter-voices-on-click) | IMPLIES: the app holds the list of about 270, never the recordings themselves until he asks for one; a friend's copy
/// of the app comes without them.
/// </summary>
public static class FilterSounds
{
    /// <summary>The set that comes with the app.</summary>
    public const string Own = "FilterBlade";
    const string Site = "https://www.filterblade.xyz/assets/communitySounds/";

    /// <summary>The voices in FilterBlade's order, its own first, each with its files.</summary>
    public static IReadOnlyList<(string Voice, IReadOnlyList<FilterSoundFile> Files)> Voices { get; } = Read();
    static readonly Dictionary<string, FilterSoundFile> ByFile = Voices.SelectMany(v => v.Files).ToDictionary(f => f.File, StringComparer.OrdinalIgnoreCase);

    static List<(string, IReadOnlyList<FilterSoundFile>)> Read()
    {
        var list = new List<(string, IReadOnlyList<FilterSoundFile>)>();
        foreach (var line in FilterItems.Embedded("neversink.sounds.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l[0] != '#'))
        {
            var p = line.TrimEnd('\r').Split('|');
            // FilterBlade names a voice's files after it in the filter folder: "Maven_moan1.ogg".
            list.Add((p[0], p.Skip(1).Select(x => x.Split('=')).Select(x => new FilterSoundFile(p[0] == Own ? x[0] : $"{p[0]}_{x[0]}", x[1], p[0])).ToList()));
        }
        return list;
    }

    public static FilterSoundFile? Of(string file) => ByFile.GetValueOrDefault(file);

    /// <summary>A sound file in words: "FilterBlade, 6 - Very valuable"; one of his own by its name.</summary>
    public static string NameOf(string file) => Of(file) is { } f ? $"{f.Voice}, {f.Name}" : Path.GetFileNameWithoutExtension(file);

    static string Shipped(string file) => Path.Combine(AppContext.BaseDirectory, "sounds", "filter", file);
    static string Kept(string file) => Paths.Data("filters", "sounds", file);

    /// <summary>Where a sound lies now: his filter folder, which is where the game reads it; else beside the app; else fetched before. Null: nowhere yet.</summary>
    public static string? PathOf(string folder, string file)
    {
        if (Path.Combine(folder, file) is var his && File.Exists(his)) return his;
        if (Of(file) is not { } known) return null;
        return known.Voice == Own ? File.Exists(Shipped(known.File)) ? Shipped(known.File) : null : File.Exists(Kept(known.File)) ? Kept(known.File) : null;
    }

    /// <summary>The sound's file, fetched from FilterBlade's site when it lies nowhere yet; null when it is no sound of FilterBlade's.</summary>
    public static async Task<string?> GetAsync(string folder, string file, CancellationToken ct = default)
    {
        if (PathOf(folder, file) is { } here) return here;
        if (Of(file) is not { } f || f.Voice == Own) return null;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoE2PriceTool/0.1");
        var bytes = await http.GetByteArrayAsync(Site + Uri.EscapeDataString(f.Voice) + "/" + Uri.EscapeDataString(f.File[(f.Voice.Length + 1)..]), ct).ConfigureAwait(false);
        // A page that says "not found" is no recording: an .ogg starts with OggS, an .mp3 with ID3 or a frame's eleven set bits.
        var sound = bytes.Length > 1000 && (bytes.AsSpan().StartsWith("OggS"u8) || bytes.AsSpan().StartsWith("ID3"u8) || bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0);
        if (!sound) throw new InvalidDataException($"what FilterBlade's site gave for {f.Voice}, {f.Name} is no sound ({bytes.Length} bytes)");
        var path = Paths.EnsureParent(Kept(f.File));
        await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
        Log.Info($"Loot filter: the sound \"{f.Voice}, {f.Name}\" fetched from FilterBlade ({bytes.Length / 1024} KB)");
        return path;
    }

    /// <summary>The sound files a filter names.</summary>
    public static IEnumerable<string> In(FilterFile filter) => filter.Rules.Where(r => r.On)
        .Select(r => FilterStyles.ReadSound(r.Actions.GetValueOrDefault("CustomAlertSound") ?? r.Actions.GetValueOrDefault("CustomAlertSoundOptional")).File).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The filter's text as the game is given it: a CustomAlertSound whose file is neither in the filter folder nor with the app is left out as a comment, as the
    /// game refuses the whole filter when one sound file it names cannot be found. Dillon 12-18 03:33 UTC: "Currently having an issue with the loop filter 2 where
    /// I can't load it because of the sound file, the custom sound file." (the game: Line 4567: Invalid sound filepath "oh-baby-a-triple.mp3"; FilterBlade's
    /// Final Campaign 1.0 names that file, which lay only inside a zip in his filter folder).
    /// CLAUDE-CHOICE(missing-sound-left-out) | IMPLIES: that label shows as set and plays no custom sound until the file is in the filter folder; the next save
    /// then writes the line again. The filter page and its check keep the sound as set.
    /// </summary>
    public static (string Text, IReadOnlyList<string> Left) ForGame(FilterFile made, string folder)
    {
        var left = In(made).Where(f => PathOf(folder, f) == null).ToList();
        if (left.Count == 0) return (made.Text, left);
        var gone = new HashSet<string>(left, StringComparer.OrdinalIgnoreCase);
        var lines = made.Lines.ToArray();
        for (var n = 0; n < lines.Length; n++)
        {
            // A line behind a "#" is a comment already; "CustomAlertSoundOptional" never stops the game loading a filter.
            var t = lines[n].TrimStart();
            if (!t.StartsWith("CustomAlertSound", StringComparison.Ordinal) || t.Length <= 16 || !char.IsWhiteSpace(t[16])) continue;
            if (FilterStyles.ReadSound(t[16..].Trim()).File is { } f && gone.Contains(f))
                lines[n] = lines[n][..(lines[n].Length - t.Length)] + "# " + t + " # POE AIO: left out, the sound file is not in the filter folder";
        }
        return (string.Join(made.NewLine, lines), left);
    }

    /// <summary>
    /// Puts the sounds a filter names into the filter folder, where the game looks for them: those that are not there and that the app has. A file that is there
    /// is never written over. Gives what was put there, and what the folder still lacks.
    /// </summary>
    public static (IReadOnlyList<string> Put, IReadOnlyList<string> Missing) Bring(FilterFile filter, string folder)
    {
        var (put, missing) = (new List<string>(), new List<string>());
        foreach (var file in In(filter))
        {
            var to = Path.Combine(folder, file);
            if (File.Exists(to)) continue;
            if (PathOf(folder, file) is not { } from) { missing.Add(file); continue; }
            File.Copy(from, to, overwrite: false);
            put.Add(file);
        }
        return (put, missing);
    }
}
