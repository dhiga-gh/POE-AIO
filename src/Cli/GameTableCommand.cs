using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PoE2PriceTool;
using PoE2PriceTool.GameFiles;

/// <summary>
/// game-table: one of the game's tables as the schema reads it, row by row, for finding where a fact lives (the skills' sources, weapon types and
/// stat sets were found this way, 12-06) - or one of the game's files copied out as text. Read-only, through GameTables like every reader here; no
/// request. Usage:
///   game-table &lt;Table&gt; [filter] [--max n]   rows whose cells match the filter (a regex, case-insensitive), or "#12" / "#12-20" for rows by number
///   game-table --file &lt;game path&gt; &lt;out file&gt;  a game file (a .csd's UTF-16 text decoded) written to out file
/// CLAUDE-CHOICE(game-table-dump): a plain dump tool kept in the command line (not the app) | IMPLIES: a patch's moved column can be looked at
/// without writing code; it prints row numbers of other tables as numbers, never their names.
/// </summary>
static class GameTableCommand
{
    public static int Run(string[] args)
    {
        var game = GameInstall.Find(null);
        if (game is null) { Console.WriteLine("game: not found"); return 1; }
        var schema = GameTables.SchemaFile();
        if (schema is null) { Console.WriteLine(GameTables.SchemaChoice); return 1; }
        using var gate = GameFileBuilds.Enter("game-table");
        using var t = GameTables.Open(game, schema);
        if (args.Length >= 3 && args[0] == "--file")
        {
            var raw = t.ReadFile(args[1]);
            if (raw is null) { Console.WriteLine($"{args[1]}: not in the game's index"); return 1; }
            var text = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? Encoding.Unicode.GetString(raw, 2, raw.Length - 2) : Encoding.UTF8.GetString(raw);
            File.WriteAllText(args[2], text);
            Console.WriteLine($"{args[1]}: {raw.Length:N0} bytes -> {args[2]}");
            return 0;
        }
        if (args.Length == 0) { Console.WriteLine("game-table <Table> [filter] [--max n] | game-table --file <game path> <out file>"); return 1; }
        var tb = t.Table(args[0]);
        var max = Array.IndexOf(args, "--max") is var mi && mi >= 0 && mi + 1 < args.Length ? int.Parse(args[mi + 1], CultureInfo.InvariantCulture) : 50;
        var filter = args.Length > 1 && args[1] != "--max" ? args[1] : null;
        Console.WriteLine($"{tb.Name}: {tb.Rows} rows, {tb.Width} bytes a row ({tb.SchemaWidth} in the schema)");
        var cols = tb.Columns.ToList();
        int lo = 0, hi = tb.Rows - 1;
        Regex? rx = null;
        if (filter is { Length: > 1 } && filter[0] == '#')
        {
            var p = filter[1..].Split('-');
            lo = int.Parse(p[0], CultureInfo.InvariantCulture);
            hi = p.Length > 1 ? int.Parse(p[1], CultureInfo.InvariantCulture) : lo;
        }
        else if (filter != null) rx = new Regex(filter, RegexOptions.IgnoreCase);
        var shown = 0;
        for (var r = Math.Max(0, lo); r <= Math.Min(hi, tb.Rows - 1) && shown < max; r++)
        {
            var cells = cols.Select(c => $"{c.Name}={Cell(tb, r, c)}").ToList();
            var line = string.Join("; ", cells);
            if (rx != null && !rx.IsMatch(line)) continue;
            Console.WriteLine($"#{r}: {line}");
            shown++;
        }
        return 0;
    }

    static string Cell(DatTable tb, int r, (string Name, string Type, bool Array, bool Interval) c)
    {
        try
        {
            if (c.Array)
                return c.Type switch
                {
                    "foreignrow" or "row" => "[" + string.Join(",", tb.Refs(r, c.Name)) + "]",
                    "i32" or "u32" or "enumrow" => "[" + string.Join(",", tb.I32s(r, c.Name)) + "]",
                    "f32" => "[" + string.Join(",", tb.F32s(r, c.Name).Select(x => x.ToString(CultureInfo.InvariantCulture))) + "]",
                    "string" => "[" + string.Join(",", tb.Strs(r, c.Name).Select(x => '"' + x + '"')) + "]",
                    _ => "[?]",
                };
            return c.Type switch
            {
                "string" => '"' + tb.Str(r, c.Name) + '"',
                "bool" => tb.Bool(r, c.Name) ? "1" : "0",
                "foreignrow" or "row" => tb.Ref(r, c.Name)?.ToString(CultureInfo.InvariantCulture) ?? "-",
                "enumrow" => tb.Enum(r, c.Name)?.ToString(CultureInfo.InvariantCulture) ?? "-",
                "f32" => tb.F32(r, c.Name).ToString(CultureInfo.InvariantCulture),
                "i32" or "u32" when c.Interval => tb.Interval(r, c.Name).ToString(),
                "i32" or "u32" => tb.I32(r, c.Name).ToString(CultureInfo.InvariantCulture),
                _ => "?",
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException) { return "!"; }
    }
}
