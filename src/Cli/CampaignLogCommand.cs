using System.Globalization;
using PoE2PriceTool;
using PoE2PriceTool.Campaign;

/// <summary>
/// campaign-log: campaign mode's log reader without the window (no engine, no request to any site; the log read-only).
///   campaign-log &lt;file&gt;                      the file read from its start to its end: each change of zone or level, then the final state
///   campaign-log &lt;file&gt; --follow [seconds]   then the live reader on the same file for that long (30 s): what it recovers from the end, and every
///                                            line written after (a check of the tail: append lines meanwhile)
///   campaign-log --where [--game &lt;dir&gt;]     only the path of the game's log (found with GameInstall); nothing in it is read
/// </summary>
static class CampaignLogCommand
{
    public static int Run(string[] args)
    {
        Log.Line += Console.WriteLine;
        if (args.Contains("--where"))
        {
            var gameAt = Array.IndexOf(args, "--game") is var gi && gi >= 0 && gi + 1 < args.Length ? args[gi + 1] : null;
            var game = gameAt != null ? GameInstall.At(gameAt, "--game") : GameInstall.Find(null);
            Console.WriteLine($"game: {game?.ToString() ?? "not found"}");
            Console.WriteLine($"log: {(game is null ? "-" : GameLog.LogFileIn(game.Folder) ?? @"none (no logs\Client.txt or logs\LatestClient.txt)")}");
            return game is null ? 1 : 0;
        }
        var file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        if (file is null || !File.Exists(file))
        {
            Console.WriteLine("campaign-log <file> [--follow [seconds]] | campaign-log --where [--game <dir>]");
            return 1;
        }

        // The whole file, start to end, through the same parser the live reader uses.
        var parser = new GameLogParser();
        var lineNo = 0;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
        {
            while (reader.ReadLine() is { } line)
            {
                lineNo++;
                var change = parser.Feed(line);
                if (change != GameLogChange.None) Console.WriteLine($"line {lineNo,5}  {change,-13} {Describe(change, parser.State)}");
            }
        }
        Console.WriteLine($"{lineNo} lines read");
        Console.WriteLine($"FINAL area:  {parser.State.AreaText}");
        Console.WriteLine($"FINAL level: {parser.State.LevelText}");

        var followAt = Array.IndexOf(args, "--follow");
        if (followAt < 0) return 0;
        var seconds = followAt + 1 < args.Length && double.TryParse(args[followAt + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 30;
        Console.WriteLine($"FOLLOW {file} for {seconds.ToString(CultureInfo.InvariantCulture)} s (events from the reader's own thread):");
        using var live = new GameLog(file);
        live.AreaEntered += st => Console.WriteLine($"  {DateTime.Now:HH:mm:ss.fff} AreaEntered   {st.AreaText}");
        live.AreaNamed += st => Console.WriteLine($"  {DateTime.Now:HH:mm:ss.fff} AreaNamed     {st.AreaText}");
        live.LevelChanged += st => Console.WriteLine($"  {DateTime.Now:HH:mm:ss.fff} LevelChanged  {st.LevelText}");
        live.Start();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        live.Stop();
        Console.WriteLine($"FOLLOW FINAL area:  {live.State.AreaText}");
        Console.WriteLine($"FOLLOW FINAL level: {live.State.LevelText}");
        return 0;
    }

    static string Describe(GameLogChange change, CampaignState st) =>
        change == GameLogChange.LevelChanged ? st.LevelText : st.AreaText;
}
