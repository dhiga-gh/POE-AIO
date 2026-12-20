using PoE2PriceTool;
using PoE2PriceTool.GameFiles;

/// <summary>
/// pob2-uniques [--local] [name ...]: Path of Building 2's unique files as the uniques build finds and reads them (Pob2Uniques) - where they are, how
/// many uniques and lines, and the named uniques' parsed lines (base, variants, implicit / id / text per line), found as the build finds them (his
/// Path of Building 2 first; POE2PT_POB2_SOURCE=download for the cached download). --local: only the Path of Building 2 on this PC (FindInstall, read
/// only). --it &lt;Metadata path&gt;: a base's .it file and those it extends, from the game's files. Makes no request (Locate without a fetch).
/// Base names come from data/game/bases.json.
/// </summary>
static class Pob2UniquesCommand
{
    public static int Run(string[] args)
    {
        // --it <Metadata path>: a base's .it file and the files it extends, as the game holds them (read only) - where a base's own lines live.
        if (Array.IndexOf(args, "--it") is var ii and >= 0 && ii + 1 < args.Length)
        {
            var game = GameInstall.Find(null);
            var schema = GameTables.SchemaFile();
            if (game is null || schema is null) { Console.WriteLine("no game or schema"); return 1; }
            using var t = GameTables.Open(game, schema);
            for (string? path = args[ii + 1]; !string.IsNullOrEmpty(path);)
            {
                var raw = t.ReadFile(path + ".it");
                if (raw is null) { Console.WriteLine($"{path}.it: not in the game"); break; }
                var text = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? System.Text.Encoding.Unicode.GetString(raw, 2, raw.Length - 2) : System.Text.Encoding.UTF8.GetString(raw);
                Console.WriteLine($"==== {path}.it");
                Console.WriteLine(text);
                path = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("extends ", StringComparison.Ordinal))?[8..].Trim().Trim('"');
                if (path == "nothing") break;
            }
            return 0;
        }
        var local = args.Contains("--local");
        var names = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var at = local ? Pob2Uniques.FindInstall() : Pob2Uniques.Locate(allowFetch: false, out var why);
        if (at is null)
        {
            Console.WriteLine(local ? "no Path of Building 2 found on this PC (places: " + string.Join("; ", Pob2Uniques.InstallCandidates().Take(4)) + " ...)" : "not found");
            return 1;
        }
        Console.WriteLine($"from {at.From}: {at.Files.Count} files, {(at.Exported ? "export form (modifier ids)" : "Data text form")}");
        var bases = GameData.Read()?.Bases?.Bases.Select(b => b.Name).ToHashSet(StringComparer.Ordinal) ?? [];
        var all = new List<Pob2Uniques.Unique>();
        foreach (var f in at.Files)
        {
            // A file that fails is skipped and named, as the build does.
            try { all.AddRange(Pob2Uniques.ParseFile(Path.GetFileName(f), File.ReadAllText(f), at.Exported, bases.Contains)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Console.WriteLine($"FILE NOT READ: {Path.GetFileName(f)} ({ex.GetType().Name}: {ex.Message.TrimEnd('.')})"); }
        }
        Console.WriteLine($"{all.Count} uniques ({all.Select(u => u.Name).Distinct().Count()} names), {all.Sum(u => u.Lines.Count)} lines " +
                          $"({all.Sum(u => u.Lines.Count(l => l.Id != null))} modifier ids, {all.Sum(u => u.Lines.Count(l => l.Id == null))} text), " +
                          $"{all.Count(u => u.Bases.Count == 0)} without a base line, {all.Count(u => u.VariantNames.Count + u.VersionNames.Count > 0)} with variants");
        foreach (var u in all.Where(u => names.Contains(u.Name)))
        {
            Console.WriteLine($"\n== {u.Name} ({u.File}) - bases: {string.Join(", ", u.Bases.Select(b => b.Name + (b.Variants.Length > 0 ? $" {{{string.Join(",", b.Variants)}}}" : "")))}; " +
                              $"variants: {string.Join(" | ", u.VariantNames.Concat(u.VersionNames))}; requires level {u.RequiresLevel?.ToString() ?? "-"}; base implicits {u.BaseImplicits}");
            foreach (var l in u.Lines)
                Console.WriteLine($"   {(l.Implicit ? "implicit " : "")}{(l.Variants.Length + l.Versions.Length > 0 ? $"{{{string.Join(",", l.Variants.Concat(l.Versions))}}} " : "")}" +
                                  $"{(l.Id != null ? "id " : "text ")}{l.Text}");
        }
        return 0;
    }
}
