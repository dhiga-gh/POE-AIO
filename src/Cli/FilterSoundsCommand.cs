using PoE2PriceTool;
using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-sounds (round 63): the game's own tables read for the sounds a loot filter can name, so a filter is never written with a word the game would refuse.
/// Reads only.
/// </summary>
static class FilterSoundsCommand
{
    public static int Run(string[] args)
    {
        if (args.Length > 2 && args[0] == "forgame") return ForGame(args[1], args[2]);
        if (GameInstall.Find("") is not { } game || GameTables.SchemaFile() is not { } schema) { Console.WriteLine("the game's files were not found"); return 1; }
        using var t = GameTables.Open(game, schema);
        var sounds = t.Table("SoundEffects");
        Console.WriteLine($"SoundEffects: {sounds.Rows} rows, width {sounds.Width} (schema {sounds.SchemaWidth})");
        for (var i = 0; i < sounds.Rows; i++)
        {
            var (id, file) = (sounds.Str(i, "Id"), sounds.Str(i, "SoundFile"));
            if (id.StartsWith("Sh", StringComparison.Ordinal) || (id + file).Contains("filter", StringComparison.OrdinalIgnoreCase) || (id + file).Contains("alert", StringComparison.OrdinalIgnoreCase) || (id + file).Contains("SH22", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"  {id} = {file}");
        }
        var missing = FilterStyles.Voices.Where(v => !Enumerable.Range(0, sounds.Rows).Any(i => sounds.Str(i, "Id") == v.Word)).Select(v => v.Word).ToList();
        Console.WriteLine(missing.Count == 0 ? $"ok   all {FilterStyles.Voices.Count} voices the app offers are in the game's table" : $"FAIL not in the game's table: {string.Join(", ", missing)}");
        return missing.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// filter-sounds forgame &lt;filter&gt; &lt;a folder copy&gt; (round 70c): the text a save gives the game, with the folder as it is. Every CustomAlertSound left in it
    /// names a file in the folder or with the app; each one left out is a comment, and the rest of the file is as made. Reads only.
    /// </summary>
    static int ForGame(string filter, string folder)
    {
        var made = FilterFile.Load(filter);
        var named = FilterSounds.In(made).ToList();
        var (text, left) = FilterSounds.ForGame(made, folder);
        var back = FilterFile.Parse(made.Name, text);
        var bad = FilterSounds.In(back).Where(f => FilterSounds.PathOf(folder, f) == null).ToList();
        var changed = made.Lines.Zip(back.Lines).Count(p => p.First != p.Second);
        Console.WriteLine($"sounds it names: {(named.Count == 0 ? "none" : string.Join(", ", named.Select(f => $"{f} ({(FilterSounds.PathOf(folder, f) is { } p ? (Path.GetDirectoryName(p) == Path.GetFullPath(folder).TrimEnd('\\') ? "in the folder" : "with the app") : "MISSING")})")))}");
        Console.WriteLine($"left out: {(left.Count == 0 ? "none" : string.Join(", ", left))}; lines changed: {changed}; rules {made.Rules.Count} -> {back.Rules.Count}");
        var ok = bad.Count == 0 && back.Lines.Count == made.Lines.Count && back.Rules.Count == made.Rules.Count && (left.Count > 0) == (changed > 0) && (left.Count > 0 || text == made.Text);
        Console.WriteLine(ok ? "ok   the game is given no sound file it cannot find, and nothing else changed" : $"FAIL {(bad.Count > 0 ? "still names a missing file: " + string.Join(", ", bad) : "the text changed beyond the sound lines")}");
        return ok ? 0 : 1;
    }
}
