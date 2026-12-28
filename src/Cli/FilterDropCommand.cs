using PoE2PriceTool.Filters;
using PoE2PriceTool.GameFiles;

/// <summary>
/// filter-drop &lt;filter&gt; &lt;base&gt; &lt;rarity, - for none&gt; [quality] [sockets] [stack] (round 71b, the stack round 122, after "I still see the superior dark longsword after it's restarting and then pressing
/// save filter", Dillon 12-18): one base dropped through a filter at area levels 65, 79 and 83 and item levels 65 to 84, with the rule that decides each
/// drop and its look. Reads only; writes nothing.
/// </summary>
static class FilterDropCommand
{
    public static int Run(string[] args)
    {
        if (args.Length < 3) { Console.WriteLine("filter-drop <filter> <base> <rarity, - for none> [quality] [sockets] [stack]"); return 1; }
        var data = GameData.Read();
        if (data is null) { Console.WriteLine("no data/game"); return 1; }
        var renames = FilterNames.Update(data.Bases);
        var items = new FilterItems(data.Bases, data.Uniques, renames, null, null);
        var file = FilterFile.Load(args[0]);
        var item = items.All.FirstOrDefault(i => i.Name == args[1]);
        if (item is null) { Console.WriteLine($"no base named {args[1]}"); return 1; }
        var (quality, sockets) = (args.Length > 3 ? int.Parse(args[3]) : 0, args.Length > 4 ? int.Parse(args[4]) : 0);
        // Round 122 ("Why does my loop filter hide multiple simulacrum splinters that drop at once", Dillon 12-28): a stack of the item, and "-" for what has no rarity.
        var stack = args.Length > 5 ? int.Parse(args[5]) : 1;
        string? rarity = args[2] == "-" ? null : args[2];
        var sim = new FilterSim(file);
        Console.WriteLine($"{item.Name} ({item.Class}, drop level {item.DropLevel}) {args[2]}, quality {quality}, sockets {sockets}, stack {stack}");
        foreach (var area in new[] { 65, 79, 83 })
            foreach (var level in new[] { 65, 70, 75, 78, 79, 80, 81, 82, 83, 84 })
            {
                var l = sim.Show(new FilterDrop(item, rarity) { AreaLevel = area, ItemLevel = level, Quality = quality, Sockets = sockets, Stack = stack });
                var r = l.By;
                Console.WriteLine($"area {area} ilvl {level}: {(l.Shown ? "SHOWN" : "hidden")} by {(r == null ? "no rule" : $"line {r.FirstLine + 1} {r.Tag}")}"
                    + (l.Shown ? $" | size {l.Font} text {l.Text} border {l.Border} back {l.Back}" : ""));
            }
        return 0;
    }
}
