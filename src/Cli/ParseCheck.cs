using System.Globalization;
using System.Text.Json;
using PoE2PriceTool.Clipboard;

/// <summary>
/// parse-check [file]: every copied item in data/checks.jsonl (its "copiedText"; each different text once) read by CopiedItemParser, and the fields the
/// price check's full item display reads printed per item (Dillon 12-06 06:52: "I'd rather just have the full item display. ... it should display
/// like all the stats, all the information, because you want to compare it all."). Starts no engine and makes no request; reads the file and RePoE's
/// cached base list (for the art path), writes nothing.
/// </summary>
static class ParseCheck
{
    public static int Run(string file)
    {
        if (!File.Exists(file)) { Console.WriteLine($"no file {file}"); return 1; }
        var texts = new List<(string Text, int Seen)>();
        int lines = 0, withText = 0, unreadable = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (line.Trim().Length == 0) continue;
            lines++;
            string? text;
            try
            {
                using var doc = JsonDocument.Parse(line);
                text = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("copiedText", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString() : null;
            }
            catch (JsonException) { unreadable++; continue; }
            if (string.IsNullOrEmpty(text)) continue;
            withText++;
            var at = texts.FindIndex(x => x.Text == text);
            if (at >= 0) texts[at] = (text, texts[at].Seen + 1);
            else texts.Add((text, 1));
        }
        Console.WriteLine($"{file}: {lines} lines, {withText} with a copiedText, {texts.Count} different items{(unreadable > 0 ? $", {unreadable} lines not JSON" : "")}");

        int parsed = 0, notItems = 0;
        for (var k = 0; k < texts.Count; k++)
        {
            var (text, seen) = texts[k];
            Console.WriteLine();
            if (CopiedItemParser.Parse(text) is not { } c)
            {
                notItems++;
                Console.WriteLine($"#{k + 1} NOT READ AS AN ITEM (seen {seen}x): {text.Split('\n')[0].Trim()}");
                continue;
            }
            parsed++;
            Console.WriteLine($"#{k + 1} {(c.Name.Length > 0 ? c.Name + ", " : "")}{c.TypeLine}  (seen {seen}x)");
            Console.WriteLine($"    class {c.ItemClass} | {c.Rarity} | base \"{c.BaseType}\" | item level {c.ItemLevel} | {(c.IsAdvanced ? "advanced copy" : "plain copy")}");
            Console.WriteLine($"    flags: corrupted {c.Corrupted} | fractured {c.Fractured} | mirrored {c.Mirrored} | unidentified {c.Unidentified}"
                              + $" | crafted line {c.HasCraftedLine} | fractured line {c.HasFracturedLine} | desecrated line {c.HasDesecratedLine}");
            Console.WriteLine($"    quality {c.Quality}% | defences: {Defence("armour", c.Armour, c.ArmourAugmented)}, {Defence("evasion", c.Evasion, c.EvasionAugmented)}, "
                              + $"{Defence("energy shield", c.EnergyShield, c.EnergyShieldAugmented)}");
            Console.WriteLine($"    requires: level {c.RequiredLevel}, str {c.RequiredStr}, dex {c.RequiredDex}, int {c.RequiredInt}");
            Console.WriteLine($"    sockets {c.RuneSockets}: " + (c.Socketed.Count == 0 ? "none"
                : string.Join(" | ", c.Socketed.Select(s => $"[{s.Socket}] {(s.Name.Length > 0 ? s.Name : "(not named in the copy)")}"))));
            Console.WriteLine("    rune lines: " + Several(c.RuneLines.Select(l => l.Text)));
            Console.WriteLine("    anointment: " + Several(c.Anointments.Select(l => l.Text)) + " | enchants: " + Several(c.EnchantLines.Select(l => l.Text)));
            Console.WriteLine("    implicits: " + Several(c.ImplicitLines.Select(l => l.Text)));
            Console.WriteLine("    granted skills: " + Several(c.GrantedSkills));
            Console.WriteLine($"    base art: {(c.BaseArt.Length > 0 ? c.BaseArt : "(none found)")}");
            Console.WriteLine($"    lines ({c.Mods.Sum(m => m.Lines.Count)}):");
            foreach (var m in c.Mods)
                foreach (var l in m.Lines)
                {
                    var marks = string.Join(",", new[] { m.IsFractured ? "FRACTURED" : "", m.IsCrafted ? "CRAFTED" : "", m.IsDesecrated ? "DESECRATED" : "", m.Cultivated ? "CULTIVATED" : "" }.Where(x => x.Length > 0));
                    var tier = m.GameTier is { } t ? $"T{t.ToString(CultureInfo.InvariantCulture)}" : "";
                    Console.WriteLine($"      {m.Kind,-10} {m.Generation,-6} {tier,-4} {l.Text}{(marks.Length > 0 ? "   <" + marks + ">" : "")}");
                }
        }
        Console.WriteLine();
        Console.WriteLine($"PARSE CHECK: {texts.Count} different copied items - {parsed} read, {notItems} not read as an item");
        return notItems > 0 ? 1 : 0;
    }

    static string Defence(string name, double? value, bool augmented) =>
        value is { } v ? $"{name} {v.ToString(CultureInfo.InvariantCulture)}{(augmented ? " (augmented)" : "")}" : $"{name} -";

    static string Several(IEnumerable<string> items)
    {
        var all = items.ToList();
        return all.Count == 0 ? "none" : string.Join(" | ", all);
    }
}
