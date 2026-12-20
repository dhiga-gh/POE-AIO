using PoE2PriceTool.Builds;
using PoE2PriceTool.GameFiles;

/// <summary>
/// pob-import &lt;file | link&gt; [--code &lt;out&gt;] [--all] (round 59): a Path of Building (PoE2) build read as the Skill tree page's importer reads it - a .xml, a text
/// file holding a code or a link, or a link (one request to that site). Prints counts per tree, skill set and item set; --all every skill and item too;
/// --code packs a .xml into a code file. The build's account and character names are never read.
/// </summary>
static class PobImportCommand
{
    public static int Run(string[] args)
    {
        if (args.Length == 0) { Console.WriteLine("pob-import <file | link> [--code <out>] [--all]"); return 1; }
        var gems = new GemBook(GameData.Read()?.Skills);
        Console.WriteLine($"POB gems known {gems.Count}");
        try
        {
            var text = File.Exists(args[0]) ? File.ReadAllText(args[0]) : args[0];
            var kind = PobCode.KindOf(text);
            Console.WriteLine($"POB kind {kind}");
            if (kind == PobCode.Kind.Link) { Console.WriteLine($"POB asks {PobCode.RawAddress(text).Host}"); text = PobCode.ReadLinkAsync(text).GetAwaiter().GetResult(); kind = PobCode.Kind.Code; }
            if (kind == PobCode.Kind.Code) text = PobCode.Decode(text);
            var at = Array.IndexOf(args, "--code");
            if (at >= 0 && at + 1 < args.Length)
            {
                var code = PobCode.Encode(text);
                File.WriteAllText(args[at + 1], code);
                Console.WriteLine($"POB code {code.Length} characters, unpacked again the same: {PobCode.Decode(code) == text}");
            }
            var b = PobBuild.Parse(text, gems);
            Console.WriteLine($"POB build {b.Class} / {b.Ascendancy} level {b.Level}");
            foreach (var t in b.Trees)
                Console.WriteLine($"POB tree \"{t.Title}\" {t.Version}{(t.Active ? " (active)" : "")}: {t.Nodes.Count} nodes, sets {string.Join(" / ", Enumerable.Range(1, 3).Select(k => t.Sets.GetValueOrDefault(k.ToString())?.Count ?? 0))}, " +
                                  $"{t.Picks.Count} picks, attributes {t.Str.Count} / {t.Dex.Count} / {t.Int.Count}, {t.Notes.Count} notes; ascendancy {t.AscId ?? t.Asc ?? "-"}; skill set {t.SkillSet}, item set {t.GearSet}");
            foreach (var s in b.SkillSets)
            {
                Console.WriteLine($"POB skills \"{s.Title}\": {s.Skills.Count} skills, {s.Skills.Sum(x => x.Supports.Count)} supports; left out: {(s.Left.Count == 0 ? "nothing" : string.Join("; ", s.Left))}");
                if (args.Contains("--all")) foreach (var k in s.Skills) Console.WriteLine($"   {k.Name} [{k.Id}] {k.Note?.Replace("\n", " | ")} <- {string.Join(", ", k.Supports.Select(x => x.Name + (x.Note is null ? "" : " (" + x.Note + ")")))}");
            }
            foreach (var s in b.GearSets)
            {
                Console.WriteLine($"POB gear \"{s.Title}\": {s.Slots.Count} items");
                if (args.Contains("--all")) foreach (var i in s.Slots) Console.WriteLine($"   {i.Id} {i.X} ({i.Where}): {i.Text.Replace("\n", " | ")}");
            }
            return 0;
        }
        catch (BuildImportException ex) { Console.WriteLine("POB not read: " + ex.Message); return 2; }
    }
}
