using System.Globalization;
using PoE2PriceTool;
using PoE2PriceTool.Data;

/// <summary>
/// learned [--check]: data/learned-from-copies.json listed - every base, unique, modifier, class and currency a copy taught the app (Dillon 12-06 09:48:
/// "the result of what it does is it adds that item to the JSON"), with where each stands (in use, or superseded by which layer and when), then the
/// learned check line. --check first looks every entry up in the game's files (data/game), RePoE and the trade site's lists as the data folder holds
/// them (Engine.LearnedCheckFromDiskAsync - no request; the release-day re-read, game-data, asks for them first) and lists what a higher layer now has,
/// the entries this check would mark flagged "(would mark)" - nothing is written (LearnedItems.Preview; the re-read and the app's start write the marks).
/// A file that is there but does not read is said so and nothing else is done. Starts no engine's start and makes no request.
/// </summary>
static class LearnedCommand
{
    public static async Task<int> Run(string[] args)
    {
        Log.Line += line => { if (line.Contains(" WARN ") || line.Contains(" ERROR ")) Console.WriteLine(line); };
        var check = args.Contains("--check");
        Console.WriteLine($"file: {LearnedItems.FilePath}{(File.Exists(LearnedItems.FilePath) ? "" : " (not there: nothing learned yet)")}");
        var learned = LearnedItems.Load();
        // F3 (the P3 check): a file that is there but does not read is said so - never listed or checked as if empty.
        if (learned.ReadError is { } why)
        {
            Console.WriteLine(LearnedItems.UnreadLine(why));
            return 1;
        }
        var before = Marks(learned.Snapshot);
        List(learned.Snapshot);
        if (!check)
        {
            Console.WriteLine(LearnedItems.CheckLine(learned.Snapshot));
            return 0;
        }
        // CLAUDE-CHOICE(learned-check-dry) (LearnedItems.Preview): the marks are shown, nothing is written.
        var e = new Engine();
        var (line, marked) = await e.LearnedCheckFromDiskAsync(write: false);
        var after = Marks(marked);
        var now = after.Where(kv => kv.Value != null).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToList();
        Console.WriteLine($"superseded ({now.Count}; by the game's files, RePoE, the trade site's lists or the Currency Exchange as the data folder holds them; " +
                          "\"(would mark)\": this check would mark it - nothing is written, the next re-read or app start writes it):");
        foreach (var (key, by) in now)
            Console.WriteLine($"  {key} - {by}{(before.GetValueOrDefault(key) is null ? " (would mark)" : "")}");
        if (now.Count == 0) Console.WriteLine("  none");
        Console.WriteLine(line);
        return 0;
    }

    /// <summary>Each entry's "supersededBy" (null while in use), keyed "base Voltaic Spear", "modifier #% increased X (explicit, Wand)" ...</summary>
    static Dictionary<string, string?> Marks(LearnedFile f)
    {
        var marks = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in f.Bases) marks[$"base {k}"] = v.SupersededBy;
        foreach (var (k, v) in f.Uniques) marks[$"unique {k}"] = v.SupersededBy;
        foreach (var (k, v) in f.Classes) marks[$"class {k}"] = v.SupersededBy;
        foreach (var (k, v) in f.Currencies) marks[$"currency {k}"] = v.SupersededBy;
        foreach (var m in f.Modifiers) marks[$"modifier {ModKey(m)}"] = m.SupersededBy;
        return marks;
    }

    static string ModKey(LearnedModifier m) => $"{m.Pattern} ({m.Kind}, {(m.ItemClasses.FirstOrDefault() is { Length: > 0 } c ? c : "no class")})";

    static string When(DateTime utc) => utc == default ? "-" : utc.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

    static string State(LearnedEntry x) => x.SupersededBy is { } by ? $"superseded by {by}" : "in use";

    static void List(LearnedFile f)
    {
        static string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        Console.WriteLine($"format {f.Format}: {N(f.Bases.Count, "base", "bases")}, {N(f.Uniques.Count, "unique", "uniques")}, {N(f.Modifiers.Count, "modifier", "modifiers")}, " +
                          $"{N(f.Classes.Count, "class", "classes")}, {N(f.Currencies.Count, "currency", "currencies")}");
        foreach (var (name, b) in f.Bases.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  base     {name} | class {(b.ItemClass.Length > 0 ? b.ItemClass : "-")} (from {(b.ClassFrom.Length > 0 ? b.ClassFrom : "-")}; the copy's \"{b.CopyClass}\") | " +
                              $"{string.Join("/", b.Rarities)} | trade site {(b.OnTradeSite ? "lists it" : "does not list it")} | seen {b.Seen}, first {When(b.FirstSeen)}, last {When(b.LastSeen)} | {State(b)}");
        foreach (var (name, u) in f.Uniques.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  unique   {name} | base {(u.Base.Length > 0 ? u.Base : "-")} | class {(u.ItemClass.Length > 0 ? u.ItemClass : "-")} | {u.Lines.Count} lines | " +
                              $"trade site {(u.OnTradeSite ? "lists it" : "does not list it")} | seen {u.Seen}, first {When(u.FirstSeen)} | {State(u)}");
        foreach (var m in f.Modifiers.OrderBy(ModKey, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  modifier {ModKey(m)} | {(m.Generation.Length > 0 ? m.Generation : "side -")}{(m.ModName.Length > 0 ? $" \"{m.ModName}\"" : "")} | " +
                              $"tiers {(m.Tiers.Count > 0 ? string.Join(", ", m.Tiers.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => "T" + t.Key)) : "-")} | " +
                              $"trade id {m.TradeId ?? "-"} | seen {m.Seen}, first {When(m.FirstSeen)} | {State(m)}");
        foreach (var (name, k) in f.Classes.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  class    {name} | category {k.Category ?? "-"} | bases {(k.Bases.Count > 0 ? string.Join(", ", k.Bases) : "-")} | seen {k.Seen}, first {When(k.FirstSeen)} | {State(k)}");
        foreach (var (name, c) in f.Currencies.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  currency {name} | the copy's \"{c.CopyClass}\" | exchange {(c.OnExchange ? "trades it" : "does not trade it")} | " +
                              $"trade site {(c.OnTradeSite ? "lists it" : "does not list it")} | seen {c.Seen}, first {When(c.FirstSeen)} | {State(c)}");
    }
}
