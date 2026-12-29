using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using PoE2PriceTool;
using PoE2PriceTool.Data;
using PoE2PriceTool.Overlay;
using PoE2PriceTool.Stash;

/// <summary>
/// well-check [picture.png | picture.gray width height]: the desecration tiers overlay's matching (WellOfSouls; Dillon 12-29 ~05:45 UTC: "I would love to
/// get like a feature as well to do an overlay for what tier desecrations are") on the three options of his picture of the Well of Souls - as written, in
/// upper case (the game's small caps as Windows may read them) and misread - and on made-up lines read off a made-up window (the title, the item's name,
/// a hybrid's two lines close together, the Confirm button and a line under it). With a picture, Windows' text reader finds the title in it and reads the
/// options under it; only the options' lines matched to a modifier are printed, never other text in the picture (chat lines carry other players' names).
/// No trade search, no screen: RePoE's table and the item names as the engine loaded them.
/// </summary>
static class WellOfSoulsCheck
{
    public static int Run(string[] args, Engine e)
    {
        var bad = 0;
        void Expect(bool ok, string what)
        {
            if (!ok) bad++;
            Console.WriteLine($"  {(ok ? "OK  " : "FAIL")} {what}");
        }
        if (e.ModTiers is null || e.Names is null)
        {
            Console.WriteLine("WELL CHECK: RePoE's mod table or the item names are not loaded - nothing checked");
            return 1;
        }
        var m = new WellOfSouls(e);
        IReadOnlyList<string>[] his = [["Adds 18 to 31 Cold damage to Attacks"], ["22% increased Armour", "+21 to maximum Life"], ["+115 to maximum Life"]];
        IReadOnlyList<string>[] upper = his.Select(o => (IReadOnlyList<string>)o.Select(l => l.ToUpperInvariant()).ToList()).ToArray();
        // Misreads Windows makes: a letter for a digit, a stray space in a number, "rn" for "m", a dropped plus sign, spaces between letters.
        IReadOnlyList<string>[] misread = [["ADDS 18 TO 3l COLD DAMAGE TO ATTACKS"], ["22% INCREASED ARRNOUR", "21 TO MAXIMUM LIFE"], ["+1 15 to max imum Life"]];
        // The 12-29 re-count of RePoE's data outside the app (gloves): his three options' tiers. A newer RePoE copy can change them.
        (int Tier, int Of)[] recount = [(2, 9), (4, 6), (3, 9)];

        foreach (var (name, options) in new[] { ("as written", his), ("in upper case", upper), ("misread", misread) })
        {
            Console.WriteLine($"OPTIONS {name}:");
            var all = m.ReadOptions(options);
            for (var i = 0; i < options.Length; i++)
            {
                var o = all.Options[i];
                // The option alone: every class whose modifiers hold it.
                var alone = m.ReadOptions([options[i]]).Options[0];
                var classes = alone.Fits.Select(f => f.ClassName).Distinct().ToList();
                Console.WriteLine($"  option {i + 1}: {string.Join(" / ", options[i])}");
                Console.WriteLine($"    candidate classes ({classes.Count}): {(classes.Count == 0 ? "none" : string.Join(", ", classes))}");
                foreach (var f in alone.Fits)
                    Console.WriteLine($"      {f.ClassName,-16} {f.Family.Kind} {f.Family.Generation} T{f.Tier.Number}/{f.Family.Tiers.Count} {f.Tier.Name} {f.Range}   [{f.Family.Shown}]");
                Console.WriteLine($"    shown with all three: {WellOfSouls.Describe(o)}");
                Expect(alone.Fits.Any(f => f.ItemClass.Equals("Gloves", StringComparison.OrdinalIgnoreCase)), $"option {i + 1} ({name}): gloves is a candidate");
                foreach (var f in o.Fits)
                    Expect(Holds(options[i], f), $"option {i + 1} ({name}): {f.ClassName} T{f.Tier.Number}'s range {f.Range} holds {string.Join(" / ", options[i].Select(Numbers))}");
                if (o.Fits.FirstOrDefault(f => f.ItemClass.Equals("Gloves", StringComparison.OrdinalIgnoreCase)) is { } g)
                    Console.WriteLine($"    NOTE the 12-29 re-count said T{recount[i].Tier}/{recount[i].Of} on gloves: {(g.Tier.Number == recount[i].Tier && g.Family.Tiers.Count == recount[i].Of ? "the same" : $"now T{g.Tier.Number}/{g.Family.Tiers.Count}")}");
            }
            Expect(all.AllInOneClass && all.ClassNames.Any(c => c.Equals(ClassName(e, "Gloves"), StringComparison.OrdinalIgnoreCase)),
                $"all three ({name}): the classes kept are [{string.Join(", ", all.ClassNames)}] - gloves among them; heading \"{WellOfSouls.Caption(all)}\"");
            Expect(all.Options.All(o => o.Fits.Count > 0 && o.Fits.Select(f => f.ItemClass).All(c => all.ClassNames.Contains(ClassName(e, c)))),
                $"all three ({name}): every option shows a tier of the classes kept only");
        }

        // The last copy's class kept when it is a candidate, and dropped when it is not.
        var asGloves = m.ReadOptions(his, "Gloves");
        Expect(asGloves.FromLastCopy && WellOfSouls.Caption(asGloves).StartsWith(ClassName(e, "Gloves"), StringComparison.Ordinal), $"last copy gloves: heading \"{WellOfSouls.Caption(asGloves)}\"");
        var asRing = m.ReadOptions(his, "Ring");
        Expect(!asRing.FromLastCopy, $"last copy a ring (not a candidate for all three): not used - heading \"{WellOfSouls.Caption(asRing)}\"");

        // The title, as Windows may read it, and lines that are not it.
        foreach (var (text, want) in new[] { ("The Well of Souls", true), ("THE WELL OF SOULS", true), ("The We1l of Souls", true), ("THE WELL 0F S0ULS", true),
                     ("Well", false), ("Confirm", false), ("Souls", false), ("The Well of Sorrows", false) })
            Expect(WellOfSouls.IsTitle(text) == want, $"\"{text}\" is the title: {want}");

        // Made-up lines read off a made-up window (dots of a game 1440 high): the title, the item's name, the three options, Confirm, and a modifier line
        // under it that must not be read as an option. The gaps are his 12-29 picture's as Windows read it (lines 18-19 high, the hybrid's two lines 11
        // apart, the options 74-76 apart), the hybrid's gap here 13 at 20 high: the first reading's 0.6 rule split it into two one-line options.
        OcrTextLine L(string t, double y, double x = 1000, double w = 420) => new(t, x, y, w, 20);
        var title = L("THE WELL OF SOULS", 300, 1080, 260);
        var lines = new List<OcrTextLine>
        {
            title, L("Doom Grip", 360, 1150, 120), L("Plated Gauntlets", 384, 1110, 200),
            L("ADDS 18 TO 31 COLD DAMAGE TO ATTACKS", 600), L("22% INCREASED ARMOUR", 696, 1080, 260), L("+21 TO MAXIMUM LIFE", 729, 1090, 240),
            L("+115 TO MAXIMUM LIFE", 825, 1090, 240), L("CONFIRM", 910, 1160, 100), L("+40 to maximum Life", 990, 200, 260),
        };
        var kept = WellOfSouls.OptionLines(lines, title, 2560, 1440);
        var read = m.Read(kept);
        Console.WriteLine($"MADE-UP WINDOW: {kept.Count} lines kept under the title, {read.Options.Count} options: " +
                          string.Join("; ", read.Options.Select(o => $"{string.Join(" / ", o.Lines)} -> {WellOfSouls.Describe(o)} (rows {o.Top:0}-{o.Bottom:0})")));
        Expect(read.Options.Count == 3 && read.Options[1].Lines.Count == 2 && read.Options.All(o => o.Fits.Count > 0),
            "made-up window: three options, the second the hybrid's two lines, each matched; the item's name and the line under Confirm left out");
        Expect(read.Options.Count == 3 && Enumerable.Range(0, 3).All(i => WellOfSouls.Describe(read.Options[i]) == WellOfSouls.Describe(m.ReadOptions(his).Options[i])),
            "made-up window: each option shows what it shows when given whole");

        // A picture: the title found by Windows' reader and the options under it. Only the matched options' lines are printed.
        if (args.Length > 0) bad += Picture(args, m);

        Console.WriteLine($"WELL CHECK: {(bad == 0 ? "all OK" : $"{bad} FAILED")}");
        return bad == 0 ? 0 : 1;
    }

    static string ClassName(Engine e, string cls) => e.Names?.GameClassName(cls) ?? cls;

    static string Numbers(string line) => string.Join(", ", WellOfSouls.Parse(line).Values[^1].Select(v => v.ToString("0.##", CultureInfo.InvariantCulture)));

    /// <summary>The fit's tier, read again here from its lines' text: every number of the option inside its line's range (either way of reading it).</summary>
    static bool Holds(IReadOnlyList<string> option, WellFit f)
    {
        for (var i = 0; i < option.Count; i++)
        {
            var line = f.Tier.Lines[f.Order[i]];
            var lo = Regex.Matches(ModTiers.AtRoll(line, true), @"-?\d+(?:\.\d+)?").Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToList();
            var hi = Regex.Matches(ModTiers.AtRoll(line, false), @"-?\d+(?:\.\d+)?").Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToList();
            if (!WellOfSouls.Parse(option[i]).Values.Any(v => v.Count == lo.Count && lo.Count == hi.Count &&
                    v.Select((x, k) => x >= Math.Min(lo[k], hi[k]) - 0.01 && x <= Math.Max(lo[k], hi[k]) + 0.01).All(ok => ok))) return false;
        }
        return true;
    }

    static int Picture(string[] args, WellOfSouls m)
    {
        var file = args[0];
        GrayImage? picture;
        var why = "";
        if (!File.Exists(file)) { Console.WriteLine($"PICTURE: no file {Path.GetFileName(file)}"); return 1; }
        if (args.Length >= 3 && int.TryParse(args[1], out var w) && int.TryParse(args[2], out var h)) picture = new GrayImage(File.ReadAllBytes(file), w, h);
        else picture = Png(file, out why);
        if (picture is null || picture.Pixels.Length < picture.Width * picture.Height)
        {
            Console.WriteLine($"PICTURE {Path.GetFileName(file)}: not read ({(why.Length > 0 ? why : "fewer bytes than width x height")})");
            return 1;
        }
        using var ocr = WindowsOcrLines.TryCreate(out var noReader);
        if (ocr is null) { Console.WriteLine($"PICTURE: Windows' text reader not made ({noReader})"); return 1; }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var look = m.LookAt(picture, p => ocr.ReadLines(p, TimeSpan.FromSeconds(3)));
        var ms = clock.Elapsed.TotalMilliseconds;
        if (look.Failed) { Console.WriteLine($"PICTURE {Path.GetFileName(file)} ({picture.Width}x{picture.Height}): a read failed or took over 3 s ({ms:0} ms)"); return 1; }
        // Never the text of the lines that are not options: only their count.
        Console.WriteLine($"PICTURE {Path.GetFileName(file)} ({picture.Width}x{picture.Height}) in {ms:0} ms: the title {(look.Seen ? $"seen at {look.Title!.X:0},{look.Title.Y:0} ({look.Title.W:0}x{look.Title.H:0})" : "not seen")}; " +
                          $"{look.OptionLines.Count} lines under it in the band, {look.Read.Options.Count} matched to a modifier; heading \"{WellOfSouls.Caption(look.Read)}\"");
        foreach (var o in look.Read.Options)
            Console.WriteLine($"  read: {string.Join(" / ", o.Lines)}   (rows {o.Top:0}-{o.Bottom:0}, right end {o.Right:0}) -> {WellOfSouls.Describe(o)}");
        return look.Seen && look.Read.Options.Count > 0 ? 0 : 1;
    }

    /// <summary>
    /// A PNG file as brightness (8 bits a channel, not interlaced: grey, grey and alpha, RGB, RGBA or a palette - what Windows' screenshots and the game's
    /// are), read with the runtime's zlib; null and why when it is another kind. The Cli is not a Windows-only program, so WPF's decoder is not used.
    /// </summary>
    static GrayImage? Png(string file, out string why)
    {
        why = "";
        var bytes = File.ReadAllBytes(file);
        byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(signature)) { why = "not a PNG file"; return null; }
        int width = 0, height = 0, depth = 0, colour = 0, interlace = 0, pos = 8;
        byte[] palette = [];
        using var packed = new MemoryStream();
        static int Be(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];
        while (pos + 8 <= bytes.Length)
        {
            var length = Be(bytes, pos);
            var type = System.Text.Encoding.ASCII.GetString(bytes, pos + 4, 4);
            var data = pos + 8;
            if (length < 0 || data + length > bytes.Length) { why = "a cut-off PNG file"; return null; }
            if (type == "IHDR") (width, height, depth, colour, interlace) = (Be(bytes, data), Be(bytes, data + 4), bytes[data + 8], bytes[data + 9], bytes[data + 12]);
            else if (type == "PLTE") palette = bytes.AsSpan(data, length).ToArray();
            else if (type == "IDAT") packed.Write(bytes, data, length);
            else if (type == "IEND") break;
            pos = data + length + 4;
        }
        var channels = colour switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (width <= 0 || height <= 0 || depth != 8 || interlace != 0 || channels == 0) { why = $"a PNG of a kind not read here (depth {depth}, colour type {colour}, interlace {interlace})"; return null; }
        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        packed.Position = 0;
        using (var z = new ZLibStream(packed, CompressionMode.Decompress))
        {
            var got = 0;
            while (got < raw.Length && z.Read(raw, got, raw.Length - got) is var n and > 0) got += n;
            if (got < raw.Length) { why = "a PNG with fewer rows than it says"; return null; }
        }
        var rows = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var src = y * (stride + 1) + 1;
            var at = y * stride;
            for (var x = 0; x < stride; x++)
            {
                int a = x >= channels ? rows[at + x - channels] : 0, b = y > 0 ? rows[at - stride + x] : 0, c = x >= channels && y > 0 ? rows[at - stride + x - channels] : 0;
                var v = raw[src + x];
                rows[at + x] = (byte)(filter switch
                {
                    1 => v + a,
                    2 => v + b,
                    3 => v + (a + b) / 2,
                    4 => v + Paeth(a, b, c),
                    _ => v,
                });
            }
        }
        var gray = new byte[width * height];
        for (var i = 0; i < width * height; i++)
        {
            var p = i * channels;
            gray[i] = colour switch
            {
                0 or 4 => rows[p],
                3 => rows[p] * 3 + 2 < palette.Length ? Luma(palette[rows[p] * 3], palette[rows[p] * 3 + 1], palette[rows[p] * 3 + 2]) : (byte)0,
                _ => Luma(rows[p], rows[p + 1], rows[p + 2]),
            };
        }
        return new GrayImage(gray, width, height);
    }

    static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static byte Luma(byte r, byte g, byte b) => (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000);
}
