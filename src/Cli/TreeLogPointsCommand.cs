using System.Diagnostics;
using PoE2PriceTool.Campaign;

/// <summary>
/// tree-log-points: the Skill tree's count of quest points from the game's log (T109, Core's GameLogPoints) without the window - a check of the count
/// on sample logs. Reads only the files given; prints the counts, the class and level, never the character's name.
///   tree-log-points &lt;log&gt; [--expect passive,weaponSet]   the whole count (backwards from the end); exit 1 when --expect differs
///   tree-log-points &lt;log&gt; --append &lt;more&gt; [--expect p,w]  the count of &lt;log&gt;, then a copy of it in the temp folder with &lt;more&gt; added: the update
///                                                     (only the new lines read) beside a whole count of the copy - they must agree
/// </summary>
static class TreeLogPointsCommand
{
    public static int Run(string[] args)
    {
        var file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        if (file is null || !File.Exists(file))
        {
            Console.WriteLine("tree-log-points <log> [--append <more>] [--expect passive,weaponSet]");
            return 1;
        }
        string? Arg(string name) => Array.IndexOf(args, name) is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var watch = Stopwatch.StartNew();
        var result = GameLogPoints.Scan(file);
        Console.WriteLine($"whole count: {Text(result)} in {watch.ElapsedMilliseconds} ms ({result.BytesRead / 1048576.0:0.0} MB of {new FileInfo(file).Length / 1048576.0:0.0} MB read)");
        var ok = true;
        if (Arg("--append") is { } more)
        {
            var copy = Path.Combine(Path.GetTempPath(), $"tree-log-points-{Environment.ProcessId}.txt");
            try
            {
                File.Copy(file, copy, overwrite: true);
                var before = GameLogPoints.Scan(copy);
                File.AppendAllText(copy, File.ReadAllText(more));
                watch.Restart();
                var updated = GameLogPoints.Update(copy, before);
                var updateMs = watch.ElapsedMilliseconds;
                var whole = GameLogPoints.Scan(copy);
                var same = updated.PassivePoints == whole.PassivePoints && updated.WeaponSetPoints == whole.WeaponSetPoints && updated.Level == whole.Level
                           && updated.CharacterClass == whole.CharacterClass && updated.ReadTo == whole.ReadTo;
                Console.WriteLine($"after the append, updated: {Text(updated)} in {updateMs} ms ({updated.BytesRead} bytes read)");
                Console.WriteLine($"after the append, whole:   {Text(whole)}");
                Console.WriteLine($"update agrees with the whole count: {same}");
                ok &= same;
                result = updated;
            }
            finally { File.Delete(copy); }
        }
        if (Arg("--expect") is { } expect)
        {
            var parts = expect.Split(',');
            var want = (P: int.Parse(parts[0]), W: int.Parse(parts[1]));
            var got = (P: result.PassivePoints, W: result.WeaponSetPoints);
            Console.WriteLine($"expected passive {want.P}, weapon set {want.W}: {(want == got ? "PASS" : $"FAIL (got {got.P}, {got.W})")}");
            ok &= want == got;
        }
        return ok ? 0 : 1;
    }

    static string Text(GameLogPoints r) =>
        r.Known
            ? $"passive {r.PassivePoints} ({r.PassiveLines} lines), weapon set {r.WeaponSetPoints} ({r.WeaponSetLines} lines), class {r.CharacterClass}, level {r.Level}"
            : "no level-up line - no character";
}
