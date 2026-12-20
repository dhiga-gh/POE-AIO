using System.IO;
using System.Text;
using System.Text.Json;

namespace PoE2PriceTool.App.Campaign;

/// <summary>One of the guide's pictures of a zone: a layout (the zone's map, one per seed or variant) or a clue (a screenshot of a layout clue).</summary>
public sealed record GuidePicture(string Url, string Kind)
{
    public const string Layout = "Layout", Clue = "Clue";
}

/// <summary>One of the guide's note sections for a zone, titled as the guide titles it ("Points of Interest", "Suggested Route", "Layout Clues" ...);
/// each line is a paragraph or a list item ("• ..." or "1. ...") in the guide's words.</summary>
public sealed record GuideSection(string Title, IReadOnlyList<string> Lines)
{
    public string Text => string.Join("\n", Lines);
}

/// <summary>A zone of the guide, in the guide's order within its act.</summary>
public sealed record GuideZone(int Act, int Number, string Name, IReadOnlyList<string> Aliases, string? Confidence,
    IReadOnlyList<GuidePicture> Pictures, IReadOnlyList<GuideSection> Sections);

/// <summary>One act's page of the guide.</summary>
public sealed record GuideAct(int Act, string Url, string Title, string Author, string UpdatedAt, IReadOnlyList<GuideZone> Zones);

/// <summary>
/// The campaign guide in memory: the four acts' zones in the guide's order (Dillon 12-06 09:30: "They're all Mobilytics pages ... having these images
/// appear when you're in those zones ... along there's a bunch of notes for them as well"). Built by <see cref="GuideLoader"/>; read by campaign mode.
/// CLAUDE-CHOICE(guide-in-memory): nothing of the guide's is written to disk - the pages are read in a private browser session and the pictures are
/// fetched into memory when shown | IMPLIES: each run of the app reads the four pages again the first time campaign mode is switched on.
/// </summary>
public sealed class Guide
{
    public static readonly Guide Empty = new([], new Dictionary<int, string>());

    public IReadOnlyList<GuideAct> Acts { get; }
    /// <summary>Acts whose page could not be read, with why.</summary>
    public IReadOnlyDictionary<int, string> Failures { get; }
    /// <summary>Every zone, act by act, in the guide's order.</summary>
    public IReadOnlyList<GuideZone> Zones { get; }

    public Guide(IReadOnlyList<GuideAct> acts, IReadOnlyDictionary<int, string> failures)
    {
        Acts = acts.OrderBy(a => a.Act).ToList();
        Failures = failures;
        Zones = Acts.SelectMany(a => a.Zones).ToList();
    }

    public GuideAct? ActOf(GuideZone zone) => Acts.FirstOrDefault(a => a.Act == zone.Act);

    /// <summary>The zone after this one in the guide's order (the next act's first after an act's last), or null.</summary>
    public GuideZone? Next(GuideZone zone)
    {
        var i = IndexOf(zone);
        return i >= 0 && i + 1 < Zones.Count ? Zones[i + 1] : null;
    }

    int IndexOf(GuideZone zone)
    {
        for (var i = 0; i < Zones.Count; i++) if (ReferenceEquals(Zones[i], zone)) return i;
        return -1;
    }

    /// <summary>
    /// The guide's zones that a name from the game's log is (the brief: "matched to the log's names ignoring case and punctuation"): first the zones
    /// whose own name matches, else those one of whose aliases matches; in the guide's order.
    /// CLAUDE-CHOICE(leading-the): a leading "The" is ignored too ("Ogham Manor" is the guide's "The Ogham Manor: First Floor"'s first part) | IMPLIES:
    /// "The Grelwood" and "Grelwood" are the same zone.
    /// </summary>
    public IReadOnlyList<GuideZone> Matches(string logName)
    {
        var key = Key(logName);
        if (key.Length == 0) return [];
        var byName = Zones.Where(z => Key(z.Name) == key).ToList();
        return byName.Count > 0 ? byName : Zones.Where(z => z.Aliases.Any(a => Key(a) == key)).ToList();
    }

    /// <summary>A name with case, punctuation, spaces and a leading "the" dropped: "The Traitor's Passage" -> "traitorspassage".</summary>
    public static string Key(string name)
    {
        var s = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormKD))
            if (char.IsLetterOrDigit(c)) s.Append(char.ToLowerInvariant(c));
        var key = s.ToString();
        return key.StartsWith("the", StringComparison.Ordinal) && key.Length > 3 && name.TrimStart().StartsWith("the ", StringComparison.OrdinalIgnoreCase)
            ? key[3..]
            : key;
    }
}

/// <summary>
/// Turns what the guide page's script hands back (<see cref="GuideLoader.ExtractScript"/>: the page's rich-text widgets in the page's order, each a list
/// of blocks - headings, paragraphs with a "bold" flag, lists and the pictures in them) into an act's zones, notes and pictures.
/// THE PAGES' SHAPE (read 12-06 in the built-in browser, all four acts): window.__PRELOADED_STATE__.poe2State.apollo.graphqlV2.queries[i].state.data[0]
/// .game.documents.userGeneratedDocumentBySlug.data holds the guide: data.name, author.name, updatedAt, and content - a flat list of blocks by id, a
/// tree through data.childrenIds from "root". The text is in NgfDocumentCmWidgetRichTextV2 blocks: data.title and data.contentV2 (a Lexical editor tree:
/// heading / paragraph / list / listitem / text with a bold format bit / image with src on cdn.mobalytics.gg).
/// The acts are written three ways: act 1 one widget per zone (title = zone, a title-banner picture in a heading, sections as h4 headings); acts 2 and 3
/// one widget per zone (sections as bold paragraphs, a "Confidence:" line; act 2's "Mastodon Badlands and The Bone Pits" holds two zones under h3
/// headings); act 4 one widget "Guide" with every zone under an h3 heading and its sections as h4 headings. Every page also has widgets that are not
/// zones (Overview, Seeds and Generation, Orientation and Legend, Summary / Closing).
/// </summary>
public static class GuideParser
{
    sealed class Block
    {
        public string K = "";
        public string Tag = "";
        public string Text = "";
        public bool Bold;
        public bool Ordered;
        public List<string> Items = [];
        public List<string> Imgs = [];
    }

    sealed class Segment(string name, bool fromHeading)
    {
        public string Name = name;
        public readonly bool FromHeading = fromHeading;
        public readonly List<Block> Blocks = [];
    }

    /// <summary>The act's zones from the script's JSON; throws InvalidDataException when the page held no guide (the script's "error").</summary>
    public static GuideAct Parse(int act, string url, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var error)) throw new InvalidDataException(error.GetString() ?? "the page held no guide");
        var zones = new List<GuideZone>();
        foreach (var widget in root.GetProperty("widgets").EnumerateArray())
        {
            var title = Str(widget, "title");
            var blocks = widget.GetProperty("blocks").EnumerateArray().Select(ReadBlock).ToList();
            foreach (var zone in ZonesOf(title, blocks)) zones.Add(Build(act, zones.Count + 1, zone));
        }
        return new GuideAct(act, url, Str(root, "name"), Str(root, "author"), Str(root, "updatedAt"), zones);
    }

    static Block ReadBlock(JsonElement e)
    {
        var b = new Block { K = Str(e, "k"), Tag = Str(e, "tag"), Text = Str(e, "text").Trim() };
        if (e.TryGetProperty("bold", out var bold) && bold.ValueKind == JsonValueKind.True) b.Bold = true;
        if (e.TryGetProperty("ordered", out var ordered) && ordered.ValueKind == JsonValueKind.True) b.Ordered = true;
        if (e.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            b.Items = items.EnumerateArray().Select(i => (i.GetString() ?? "").Trim()).Where(i => i.Length > 0).ToList();
        if (e.TryGetProperty("imgs", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
            b.Imgs = imgs.EnumerateArray().Select(i => i.GetString() ?? "").Where(i => i.Length > 0).ToList();
        return b;
    }

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static bool IsConfidence(string text) => text.StartsWith("Confidence", StringComparison.OrdinalIgnoreCase) && text.Contains(':');

    /// <summary>A heading that names a zone of its own: h1 to h3 with text, not the "Confidence:" line.</summary>
    static bool Splits(Block b) => b.K == "h" && b.Tag is "h1" or "h2" or "h3" && b.Text.Length > 0 && !IsConfidence(b.Text);

    /// <summary>
    /// CLAUDE-CHOICE(no-legend): the guide's legend picture ("Layout-Legend", in the Orientation widget) is not a zone's picture | IMPLIES: the
    /// Orientation widget is not a zone, and the legend is not shown in the panel.
    /// </summary>
    static bool IsZonePicture(string url) => !url.Contains("legend", StringComparison.OrdinalIgnoreCase);

    static bool HasPictures(Segment s) => s.Blocks.Any(b => b.K != "h" && b.Imgs.Any(IsZonePicture));

    static bool HasText(Segment s) => s.Blocks.Any(b => b.Text.Length > 0 || b.Items.Count > 0);

    /// <summary>
    /// The zones in one widget.
    /// CLAUDE-CHOICE(zone-has-picture): a part of the guide is a zone when it has a picture of its own (not the legend); a widget is cut into zones at its
    /// h1-h3 headings when at least one of those parts has a picture, and then every such part with text is a zone (act 4's Abandoned Prison has notes
    /// but no picture) | IMPLIES: the Overview, Seeds and Generation, Orientation and Summary widgets are not zones; "zone n of m" and "Next" count only
    /// zones; a zone the guide writes without a picture inside a one-zone widget would be missed (none on the four pages, 12-06).
    /// </summary>
    static IEnumerable<Segment> ZonesOf(string title, List<Block> blocks)
    {
        var segments = new List<Segment> { new(title, false) };
        foreach (var b in blocks)
        {
            if (Splits(b)) segments.Add(new Segment(b.Text, true));
            else segments[^1].Blocks.Add(b);
        }
        var cut = segments.Any(s => s.FromHeading && HasPictures(s));
        if (!cut)
        {
            // One zone (or none): the headings were sections, put back where they were.
            var whole = new Segment(title, false);
            foreach (var s in segments)
            {
                if (s.FromHeading) whole.Blocks.Add(new Block { K = "h", Tag = "h4", Text = s.Name });
                whole.Blocks.AddRange(s.Blocks);
            }
            if (HasPictures(whole)) yield return whole;
            yield break;
        }
        foreach (var s in segments)
            if (HasPictures(s) || (s.FromHeading && HasText(s))) yield return s;
    }

    /// <summary>
    /// A zone's notes and pictures from its blocks: a heading with text, or a short paragraph all in bold, starts a section titled with it (a trailing
    /// colon dropped); the "Confidence: X" line becomes the zone's confidence; paragraphs and list items are the lines; pictures in headings (the title
    /// banners) are left out.
    /// CLAUDE-CHOICE(intro-section-name): what the guide writes before its first section title is the section "Layout" (it describes the zone's
    /// layout) | IMPLIES: that title is ours, not the guide's; every other section title is the guide's own.
    /// CLAUDE-CHOICE(bold-title-length): a paragraph counts as a section title when it is all bold and at most 60 characters | IMPLIES: a bold sentence
    /// longer than that stays a line of notes.
    /// CLAUDE-CHOICE(clue-pictures): a picture is a clue when its section's title says "clue" or "tell", or its file name says "clue"; every other one
    /// is a layout | IMPLIES: the panel's chip reads "Clue i of n" for those and "Layout i of n" for the rest.
    /// </summary>
    static GuideZone Build(int act, int number, Segment s)
    {
        string? confidence = null;
        var sections = new List<(string Title, List<string> Lines)> { ("Layout", []) };
        var pictures = new List<GuidePicture>();
        foreach (var b in s.Blocks)
        {
            var current = sections[^1];
            if (b.K == "h" || (b.K == "p" && b.Bold && b.Text.Length is > 0 and <= 60))
            {
                if (b.Text.Length == 0) continue; // a title banner
                if (IsConfidence(b.Text))
                {
                    confidence = b.Text[(b.Text.IndexOf(':') + 1)..].Trim();
                    continue;
                }
                sections.Add((b.Text.TrimEnd(':', ' '), []));
                continue;
            }
            if (b.K == "p" && IsConfidence(b.Text) && b.Text.Length <= 60)
            {
                confidence = b.Text[(b.Text.IndexOf(':') + 1)..].Trim();
                continue;
            }
            foreach (var url in b.Imgs.Where(IsZonePicture))
            {
                var clue = current.Title.Contains("clue", StringComparison.OrdinalIgnoreCase)
                           || current.Title.Contains("tell", StringComparison.OrdinalIgnoreCase)
                           || FileName(url).Contains("clue", StringComparison.OrdinalIgnoreCase);
                if (pictures.All(p => p.Url != url)) pictures.Add(new GuidePicture(url, clue ? GuidePicture.Clue : GuidePicture.Layout));
            }
            if (b.K == "list")
            {
                var n = 0;
                foreach (var item in b.Items)
                {
                    // A nested item comes as "- text" (the script's mark): kept under its parent, indented.
                    if (item.StartsWith("- ", StringComparison.Ordinal)) current.Lines.Add("    – " + item[2..]);
                    else current.Lines.Add(b.Ordered ? $"{++n}. {item}" : "• " + item);
                }
            }
            else if (b.Text.Length > 0) current.Lines.Add(b.Text);
        }
        var built = sections.Where(x => x.Lines.Count > 0).Select(x => new GuideSection(x.Title, x.Lines)).ToList();
        return new GuideZone(act, number, s.Name, Aliases(s.Name), confidence, pictures, built);
    }

    static string FileName(string url)
    {
        var path = url.Split('?')[0];
        var slash = path.LastIndexOf('/');
        return slash >= 0 ? path[(slash + 1)..] : path;
    }

    /// <summary>
    /// Other names a zone goes by in the game's log.
    /// CLAUDE-CHOICE(combined-titles): a title of two zones ("The Dreadnought &amp; Dreadnought Vanguard", "... and ...") answers to each part, and a
    /// title with a colon ("The Ogham Manor: First Floor") to the part before it | IMPLIES: when the log names a zone the guide splits into floors, the
    /// floors are told apart by the area's code (CampaignMode: each new code of the same name takes the next floor in the guide's order).
    /// </summary>
    static IReadOnlyList<string> Aliases(string name)
    {
        var aliases = new List<string>();
        var colon = name.IndexOf(':');
        if (colon > 0) aliases.Add(name[..colon].Trim());
        foreach (var part in name.Split([" & ", " and "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (part != name) aliases.Add(part);
        return aliases.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
