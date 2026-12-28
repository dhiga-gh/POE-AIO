using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoE2PriceTool.Config;

/// <summary>settings.json - the app's own settings, also editable in the window.</summary>
public sealed class Settings
{
    /// <summary>Your PoE account name as the trade site shows it (with its #1234), for reading your public tabs.</summary>
    public string AccountName { get; set; } = "";

    /// <summary>Dillon 12-05 21:23: "we need to be able to make sure we can configure which league we're looking in".</summary>
    public string League { get; set; } = "Forbidden Rites";

    /// <summary>Path of Exile 2's folder, for the item and currency pictures in the game's own files; "" = found by itself (Steam, Epic, the
    /// standalone client - GameInstall). Dillon 12-06 06:29: "we're going to need to probably locate the game files just so that we can load those
    /// images up".</summary>
    public string GameFolder { get; set; } = "";

    /// <summary>An item at or above this is notable. Dillon 12-05 21:23: "you can set sort of like what notable means". 1 divine is only the starting value.</summary>
    public Amount NotableThreshold { get; set; } = new() { Value = 1, Currency = "divine" };

    /// <summary>Only affixes of this tier or better count, on every item (1 = T1 only; 99 = no limit). Dillon 12-05 21:26: "only look at like T1, T2
    /// affixes ... after a certain point in the league, you just don't care about lower tier affixes".</summary>
    public int UpToTier { get; set; } = 99;

    /// <summary>
    /// How lines are judged - the two buttons at the top. Dillon 12-05 22:57: "it'd be like item level and then open. Maybe are the settings a little
    /// two little buttons at the top, and you can cycle between them"; 23:27 (T2): "I think best tier allowed is good". "open": the catalogue's own
    /// tiers (as before); "itemlevel": a line counts when its tier is the best its item's level allows.
    /// CLAUDE-CHOICE(judge-default): "open" until the tier table with item levels is in.
    /// </summary>
    public string Judge { get; set; } = "open";

    /// <summary>The Iron Rune counted in "with Iron Runes" (Dillon 12-05 22:46: "I want to evaluate like if I threw in 2 iron runes"):
    /// lesser, normal, greater or perfect. CLAUDE-CHOICE(iron-rune): normal. No longer read since round 45: the item page's "with" line and the price
    /// counted with Iron Runes both count the Greater Iron Rune (Dillon 12-15 00:31 UTC: "as though it had the greater iron runes in it"); kept so his
    /// settings.json still reads.</summary>
    public string IronRune { get; set; } = "normal";

    /// <summary>Runes in an item are left out of its price: their lines are not matched, and what they add to damage and defences is taken off.
    /// Dillon 12-05: "I want to make sure we're not looking at that when we're pricing items, because that's going to skew it all."</summary>
    public bool IgnoreRunes { get; set; } = true;

    /// <summary>An item with this many sockets or more is worth pricing, and is compared with items with as many. Dillon 12-05: "if an item has 2 sockets, it should be important."</summary>
    public int SocketsImportantAt { get; set; } = 2;

    /// <summary>Weapons are priced by their damage (Dillon 12-05: "weapon damage is always like super important"). CLAUDE-CHOICE(weapon-floor):
    /// 0 = every weapon is searched; raise it to skip weapons below this damage per second.</summary>
    public double WeaponDpsFloor { get; set; }

    /// <summary>
    /// A body armour or shield (notable-affixes.json, "countDefences") is worth pricing when its defences and resistances together are high: how much its
    /// own modifiers raise its defences over its base, in percent, plus its total resistances, is this much or more (ItemPricer.BlockOf). Dillon 12-12
    /// 11:18 UTC, of two body armours the app called "nothing notable": "for defense, like a high total of defenses plus resistances is what makes a
    /// defensive body armor valuable ... these are the two most valuable pieces in here."
    /// CLAUDE-CHOICE(defence-block-floor): 100 (his two score about 194 and 212: +138% armour and 56 resistance; +166% evasion and energy shield and 46) |
    /// IMPLIES: a body armour below it with no line that counts stays "nothing notable" (no trade search); 0 searches every one.
    /// </summary>
    public double DefenceBlockFloor { get; set; } = 100;

    /// <summary>
    /// The currency every price in the tool is shown in: "exalted", "divine" or "chaos" (Engine.Format). Dillon 12-06 07:21: "It'd be great if there was
    /// like buttons maybe in the top left here, like where the little cube is, to cycle between like the divine prices, the chaos prices, and the exalted
    /// prices. If you want to like click those to sort of shuffle, it would shuffle it for like the whole tool, not just for like the top bar, but that
    /// would be the idea." Set by the header's "Prices in" buttons; a settings.json without it reads "exalted".
    /// </summary>
    public string PricesIn { get; set; } = "exalted";

    /// <summary>
    /// Performance mode: the window's background holds still (Dillon 12-06 16:48: "I'd love to get it to be moving, but then also a background option
    /// that just like stops the animation for performance reasons, like performance mode would be great, just in case it does cause lag"). Off by
    /// default; a settings.json without it reads off.
    /// </summary>
    public bool PerformanceMode { get; set; }

    /// <summary>
    /// "Stay active when not clicked" (T67). Dillon 12-07 16:1x UTC: "My PC is pretty good so I dont really care if POE AIO stays active even when I dont
    /// click on it. but we should make it a setting that does this". On, Windows is told not to slow the app while another window (the game) is the active
    /// one (power throttling of the process's execution speed turned off) and nothing in the app pauses while it is not the active window; off, Windows
    /// decides and the aurora holds still while another window is the active one. Performance mode still stops the animations either way. A settings.json
    /// without it reads on.
    /// CLAUDE-CHOICE(stay-active-default-on): on by default, from his "I dont really care if POE AIO stays active" | IMPLIES: beside the game the app keeps
    /// its full speed and its moving background (its share of a core and of the GPU, measured in round 17's report) unless he turns it off.
    /// </summary>
    public bool StayActive { get; set; } = true;

    /// <summary>
    /// Round 130: the tracked uniques (TrackedUniques.All) switched off in Settings - their hourly search stops and the title bar leaves them out. Dillon
    /// 12-28: "I want you to add settings for which uniques we're tracking. So like Headhunter, Mageblood, and then I also wanted to add one for an
    /// uncorrupted temporalis. But then let's make it so you can toggle them in the settings."
    /// CLAUDE-CHOICE(tracked-uniques-off-list): settings.json keeps the names turned off, not those on | IMPLIES: a settings.json without it tracks all
    /// three (Temporalis starts on), and a unique added to the list later starts on.
    /// </summary>
    public List<string> TrackedUniquesOff { get; set; } = [];

    /// <summary>
    /// Read the Compendium, the campaign guide and every picture the pages show once, at the app's start, instead of when a page first asks (Dillon
    /// 12-06 16:48: "maybe like a setting as well to get it to like load all this data immediately. And if it causes a bunch of lag, then like, and a
    /// bunch of RAM usage out of this app, then we can do what we've done here, which is like the dynamic loading").
    /// CLAUDE-CHOICE(load-all-default-on): on by default | IMPLIES: the first start makes every picture (about 1,500, a minute, about 1.1 GB at the
    /// peak - measured 12-06) and later starts only those not cached yet: cached pictures are kept across game updates (art-cache-kept-across-patches),
    /// so after an update only new pictures are made, while data/game is built again at that start (about 10-20 s, 1.2-1.3 GB); campaign mode's guide is
    /// read at start only with campaign mode on; off = each page reads what it shows when it is first opened, as before.
    /// </summary>
    public bool LoadAllAtStart { get; set; } = true;

    /// <summary>
    /// "Show bonded modifiers" (T83): the "Bonded: " lines a socketed rune or soul core gives (they apply only with the bond) are drawn on the price
    /// check, the listing cards and the monitor's cards. Dillon 12-07 18:1x UTC: "I actually don't care about the bonded augments. Like if you don't want
    /// to display those, it actually just clutters the screen. Maybe we could put a cog setting which displays bonded modifiers." / "So if we wanted to
    /// put a setting in there for it so we can hide that, that'd be great." Off by default (bonded lines hidden); a settings.json without it reads off.
    /// Display only: what a search uses is not changed (MainWindow.Bonded.cs).
    /// </summary>
    public bool ShowBondedModifiers { get; set; }

    /// <summary>
    /// "Auto travel also whispers": a live search tab whose Auto travel is on also sends the trade site's Direct Whisper by itself for the first new in
    /// person find (LiveSearchService.HandleFindsAsync). Dillon 12-07 (D-93, T24): "Maybe Coop make it like a setting that auto teleport is also auto
    /// whispers. Otherwise, you have to directly whisper them. I put in the settings though, not next to it." Off by default; a settings.json without it
    /// reads off.
    /// </summary>
    public bool AutoWhisper { get; set; }

    /// <summary>
    /// "Alchemy in offers": the Make offer box's currencies include the Orb of Alchemy. Dillon 12-07 (D-96): "Yeah, the offer will always be like either
    /// exalts, divines, chaos, or alchemy. But alchemy is pretty rare. Honestly, I'd love to have a setting that just turns off alchemy. Just because
    /// it's gonna, you're not gonna need it like after the first 2 days." On by default (a settings.json without it reads on); off hides alchemy from
    /// the offer's currency box only.
    /// </summary>
    public bool AlchemyInOffers { get; set; } = true;

    /// <summary>
    /// Round 99: the Waystone table's background build (WaystonePricer.RunBackgroundAsync, round 76) and the tablet table's (TabletPricer.RunBackgroundAsync,
    /// round 80) each run only while its switch is on. Dillon 12-21 18:54 UTC: "can we add in the settings like a place to toggle the auto tablet, like table
    /// build and the waystone table build?" On by default, as they ran before (a settings.json without them reads on); a switch turned off stops its build
    /// at once and on starts it again (a minute after), with Save.
    /// </summary>
    public bool WaystoneTableInBackground { get; set; } = true;
    /// <summary>The tablet table's background build: see WaystoneTableInBackground.</summary>
    public bool TabletTableInBackground { get; set; } = true;

    /// <summary>
    /// Round 99: the header's price tiles folded into one thin line. Dillon 12-21 18:54 UTC: "Something else I'd love to put in this top section actually too
    /// is like a minimize button for the trades here and the prices if you want to just, if like we can collapse it into like a really skinny line. Might be
    /// a bit easier." Off by default; saved as soon as the fold button is pressed, so the app opens as he left it.
    /// </summary>
    public bool HeaderFolded { get; set; }

    /// <summary>
    /// Round 109: the Item search page's Search history and Item searches list each a bar that opens and folds. Dillon 12-23 05:47 UTC: "This item search
    /// is a bit of a mess. It needs to be cleaned up. There's too much scrolling involved with it. Like, I think we just need collapsible sections. Like,
    /// you're not always going to interact with the search history. Like, make it a single bar at the top. And then this item searches here at the bottom
    /// needs to be a bar too, because it's just too hard to move through what is set up here."
    /// CLAUDE-CHOICE(item-search-folds-start-folded): both start folded and are saved as soon as one is opened or folded, so the page opens as he left it |
    /// IMPLIES: the first time the page shows the history's bar, the setup (New search, This search) and the list's bar, nothing scrolled.
    /// </summary>
    public bool ItemSearchHistoryOpen { get; set; }
    /// <summary>The Item searches list open under its bar (round 109, ItemSearchHistoryOpen).</summary>
    public bool ItemSearchesOpen { get; set; }

    public PricingSettings Pricing { get; set; } = new();

    /// <summary>The agent: its hot mic key, mic, Whisper model and the claude command (AgentSettings.cs).</summary>
    public AgentSettings Agent { get; set; } = new();
}

public sealed class Amount
{
    public double Value { get; set; }
    /// <summary>"exalted" or "divine".</summary>
    public string Currency { get; set; } = "exalted";
}

public sealed class PricingSettings
{
    /// <summary>Which sellers count for the title bar belts' prices, and for everything else while CheckSellers is not set: "available" (the site's
    /// default: Instant Buyout and In Person), "online", "any".</summary>
    public string Status { get; set; } = "available";

    /// <summary>
    /// Which sellers a price check looks at: "available" (both), "securable" (instant buyout) or "onlineleague" (in person) - the site's own words. Dillon
    /// 12-16 01:40 UTC: "I need a setting for price check that sets whether its instant buyout or in person". Set by the switch on the price check page and
    /// in Settings (MainWindow.CheckSellers.cs); a settings.json without it reads Status, as every check did before. The crafting bases' and their
    /// outcomes' searches follow it since 12-16 07:17 UTC: "it's showing in-person buyouts, but my settings say it should just be showing instant buyouts."
    /// </summary>
    public string? CheckSellers { get; set; }

    /// <summary>The sellers a price check and a crafting base's search ask for: his choice, else Status.</summary>
    [JsonIgnore] public string SellersForChecks => CheckSellers is "available" or "securable" or "onlineleague" or "online" or "any" ? CheckSellers : Status;
    /// <summary>CLAUDE-CHOICE(skip-cheapest): the cheapest listing is often bait, so it is skipped when there are four or more.</summary>
    public int SkipCheapest { get; set; } = 1;
    /// <summary>CLAUDE-CHOICE(sample-size): the price is the median of the next five cheapest.</summary>
    public int SampleSize { get; set; } = 5;
    /// <summary>CLAUDE-CHOICE(similar-percent): items compared with yours need at least this share of its damage, defences and unique lines - and,
    /// in the "normalized" price, of every compared line (Dillon 12-06 02:18: "lowering the values by 10% sort of thing").</summary>
    public int SimilarPercent { get; set; } = 90;

    /// <summary>
    /// How far a listing's line or figure can be from the item's and still be "as good" in the listings column (Dillon 12-06 02:18: "as good within the
    /// 10% sort of thing, or like 5% maybe"); further above is "better", further below "worse".
    /// CLAUDE-CHOICE(as-good-band): 5, his "or like 5% maybe" - with every line searched at 90% of his roll (the normalized price), a 10% band could
    /// never mark a line worse.
    /// </summary>
    public double AsGoodPercent { get; set; } = 5;

    /// <summary>
    /// Which prices a price check runs: "asIs" (each line at the item's own roll), "normalized" (each line at similarPercent of its roll) and "floor"
    /// (each line at its tier's lowest roll). Dillon 12-05 22:46: "Ideally, it shows you like the price as is, the price normalized, the price within
    /// at the lowest version of that like tier bracket"; 12-06 02:18: "Ideally, we're not doing multiple searches though, because we're already kind of
    /// constrained by the searches." His T8, 12-06 02:28: "Let's go with one search, T8. I mean, I guess the question is like, can we make this a setting
    /// to offer like A and B? And they can just select in the settings?" - A, the normalized search alone, is the default; the Settings page offers A
    /// and B (normalized and floor). "asIs" can still be listed here by hand. A price not run can be added on one item from its page (his 02:30).
    /// </summary>
    public List<string> CheckPrices { get; set; } = ["normalized"];

    /// <summary>
    /// The price check's "This base only" box starts ticked while he has not touched it on that item. Dillon 12-06 03:26: "in the settings, we have to
    /// make it so that you can make it this base only on the actual price check, the default." Off: the catalogue decides, as before. The price check
    /// only (its page, and a stash item's right click, which prices the item as the page does) - the stash tabs' "Price check" run keeps to the catalogue.
    /// </summary>
    public bool ThisBaseOnly { get; set; } = true;

    /// <summary>
    /// The item level the price check's "New item" starts with. Dillon 12-06 05:09: "The item level as well, can we make the default 79 instead of 82?
    /// Actually, I'm not even sure about that. Can you make that a setting, what item level default is? Because we'll want to change it sort of as you
    /// go." 79, his number, is the starting value; a settings.json without it reads 79.
    /// </summary>
    public int NewItemLevel { get; set; } = 79;

    /// <summary>
    /// A copied item's lines of one stat show and are searched as one line, their numbers added (CopiedItemReader.MergeLines). Dillon 12-06 06:50: "I'm
    /// noticing that like the spell damage isn't merged. I'd love to get that to be like a setting, like merge identical lines to be in here. And then that
    /// way, like when I look at this setting here for this wand, for example, I see this as like 96% spell damage. That way the filtering works better,
    /// rather than a 54% line and a 42% line." Read when an item is copied: the items already in the list keep their lines.
    /// CLAUDE-CHOICE(merge-default-on): on by default (a settings.json without it reads on) - his 96% is how he wants to see and filter the wand.
    /// </summary>
    public bool MergeIdenticalLines { get; set; } = true;

    /// <summary>
    /// Which starred lines a new price check ticks (Stars, config/stars.json): "favourite" - the gold stars (the catalogue's lines and his gold stars) -
    /// or "accurate" - the gold and the silver stars. Dillon 12-06 10:00: "put in the settings a like always use accurate search, always use favorite
    /// search, whatever you want to call it, for like to the gold star search." "favourite" to start, so nothing changes until he picks; a settings.json
    /// without it reads "favourite". Set by the Settings page's "Price check default" row.
    /// </summary>
    public string CheckDefault { get; set; } = Favourite;

    public const string Favourite = "favourite", Accurate = "accurate";

    /// <summary>True when a new price check also ticks the silver stars.</summary>
    [JsonIgnore] public bool AccurateByDefault => string.Equals(CheckDefault?.Trim(), Accurate, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// header.json - the items priced at the top of the window. Dillon 12-05 20:01 and 20:55 ("I only care about preserved collarbones").
/// Since 12-06, several named sets of them, one showing at a time. Dillon 12-06 07:19: "I'd love to like make this top bar configurable for the different
/// currencies, and you can select them from a list."; 07:41: "It would be great if there was like across the top there, if we added a little section
/// around just cycling between like different sets of the top currency. So like little arrows beside hidden rights, like a left and a right one, then it
/// would just shuffle to the next set. So if you want more than the displayed 8, you could have more."
/// CLAUDE-CHOICE(header-sets-format): the file's "items" stays the first set's list, as it was (so the tiles he had are set 1 and nothing he set up
/// changes, and a file without the new fields reads as it did); "name" is the first set's name, "moreSets" the sets after it ({ "name", "items" }
/// each), "showing" the set shown (0 = the first).
/// </summary>
public sealed class HeaderConfig
{
    public const string File = "header.json";

    /// <summary>The first set's items, in order (the file's own list since 12-05).</summary>
    public List<string> Items { get; set; } = [];
    /// <summary>The first set's name; "" shows as "Set 1".</summary>
    public string Name { get; set; } = "";
    /// <summary>The sets after the first, in order.</summary>
    public List<HeaderSet> MoreSets { get; set; } = [];
    /// <summary>The set the header shows: 0 the first, 1 the first of MoreSets ...</summary>
    public int Showing { get; set; }

    /// <summary>Every set in order, the first (Name, Items) first; the first set's Items is this file's Items list itself.</summary>
    [JsonIgnore] public IReadOnlyList<HeaderSet> Sets => [new HeaderSet { Name = Name, Items = Items }, .. MoreSets];
    /// <summary>Showing, kept to a set that exists.</summary>
    [JsonIgnore] public int ShowingIndex => Math.Clamp(Showing, 0, MoreSets.Count);
    /// <summary>The set the header shows.</summary>
    [JsonIgnore] public HeaderSet Current => Sets[ShowingIndex];

    /// <summary>A set's name as shown. CLAUDE-CHOICE(set-default-name): a set with no name shows as "Set 2" (its place), until he names it.</summary>
    public static string NameOf(HeaderSet set, int index) => set.Name.Trim().Length > 0 ? set.Name.Trim() : $"Set {index + 1}";

    /// <summary>A header.json holding these sets (at least one), the one at `showing` shown.</summary>
    public static HeaderConfig Of(IReadOnlyList<HeaderSet> sets, int showing)
    {
        if (sets.Count == 0) sets = [new HeaderSet()];
        return new HeaderConfig
        {
            Items = [.. sets[0].Items], Name = sets[0].Name.Trim(),
            MoreSets = [.. sets.Skip(1).Select(s => new HeaderSet { Name = s.Name.Trim(), Items = [.. s.Items] })],
            Showing = Math.Clamp(showing, 0, sets.Count - 1),
        };
    }

    // CLAUDE-CHOICE(header-save-readable): names are written as they are ("Hinekora's Lock", not "Hinekora\u0027s Lock"), as he edits the file by hand.
    static readonly JsonSerializerOptions WriteOptions = new(ConfigStore.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Writes every set and the one showing into header.json (WriteFields: the rest of the file is kept).
    /// The app rewrites the values of "items", "name", "moreSets" and "showing" whole: a // comment inside the "items" or "moreSets" array is not
    /// kept (comments outside them are).</summary>
    public void Save() => WriteFields([
        ("items", JsonSerializer.Serialize(Items, WriteOptions)),
        ("name", JsonSerializer.Serialize(Name, WriteOptions)),
        ("moreSets", JsonSerializer.Serialize(MoreSets, WriteOptions)),
        ("showing", ShowingIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)),
    ]);

    /// <summary>Writes only which set shows (the header's arrows), the rest of header.json as it is.</summary>
    public void SaveShowing() => WriteFields([("showing", ShowingIndex.ToString(System.Globalization.CultureInfo.InvariantCulture))]);

    /// <summary>
    /// Writes these top-level fields into header.json, keeping everything else in the file as it was - its comments, any other field, its line ends:
    /// a field already there has only its value's text replaced; a field not there is added after the last one. A file that is not a JSON object is
    /// not written (InvalidDataException), so a mistake he made by hand is not overwritten; a missing file is written whole.
    /// </summary>
    void WriteFields(IReadOnlyList<(string Name, string Json)> fields)
    {
        var path = Paths.Config(File);
        if (!System.IO.File.Exists(path))
        {
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(this, WriteOptions));
            return;
        }
        var bytes = System.IO.File.ReadAllBytes(path);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        // Where each top-level field's name and value are (byte offsets in the file), where the last value ends and where the object opens.
        var found = new Dictionary<string, (int NameAt, int From, int To)>(StringComparer.OrdinalIgnoreCase);
        int open = -1, lastEnd = -1;
        try
        {
            var reader = new Utf8JsonReader(bytes.AsSpan(bom), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new InvalidDataException($"{File} is not a JSON object, so the prices across the top were not saved.");
            open = bom + (int)reader.TokenStartIndex;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) continue;
                var name = reader.GetString() ?? "";
                var nameAt = bom + (int)reader.TokenStartIndex;
                reader.Read();
                var from = bom + (int)reader.TokenStartIndex;
                if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject) reader.Skip();
                var to = bom + (int)reader.BytesConsumed;
                found.TryAdd(name, (nameAt, from, to));
                lastEnd = to;
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{File} has a mistake, so the prices across the top were not saved: {ex.Message}", ex);
        }

        var newline = Array.IndexOf(bytes, (byte)'\r') >= 0 ? "\r\n" : "\n";
        string IndentAt(int at)
        {
            var lineStart = Array.LastIndexOf(bytes, (byte)'\n', at) + 1;
            var indent = System.Text.Encoding.UTF8.GetString(bytes, lineStart, at - lineStart);
            return indent.All(c => c is ' ' or '\t') ? indent : "  ";
        }
        string Indented(string json, string indent) => string.Join(newline + indent, json.Replace("\r\n", "\n").Split('\n'));

        // CLAUDE-CHOICE(header-new-field-indent): a field added takes the indent of the file's first field (two spaces in an empty object).
        var fieldIndent = found.Count > 0 ? IndentAt(found.Values.Min(f => f.NameAt)) : "  ";
        var edits = new List<(int From, int To, string Text)>();
        var added = new System.Text.StringBuilder();
        foreach (var (name, json) in fields)
        {
            if (found.TryGetValue(name, out var f)) edits.Add((f.From, f.To, Indented(json, IndentAt(f.NameAt))));
            else added.Append((found.Count > 0 || added.Length > 0 ? "," : "") + newline + fieldIndent + JsonSerializer.Serialize(name) + ": " + Indented(json, fieldIndent));
        }
        if (added.Length > 0)
        {
            var at = lastEnd >= 0 ? lastEnd : open + 1;
            edits.Add((at, at, added.ToString() + (found.Count == 0 ? newline : "")));
        }
        var result = bytes.ToList();
        foreach (var (from, to, text) in edits.OrderByDescending(e => e.From))
        {
            result.RemoveRange(from, to - from);
            result.InsertRange(from, System.Text.Encoding.UTF8.GetBytes(text));
        }
        System.IO.File.WriteAllBytes(path, [.. result]);
    }
}

/// <summary>One named set of the prices across the top (header.json): its name and its items in order.</summary>
public sealed class HeaderSet
{
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = [];
}

/// <summary>notable-affixes.json - by item, which affixes make an item worth pricing. Dillon 12-05: "this should be fueled by like a JSON where
/// like I can add more affixes. The base is important too" / "I'll tell you by item what are important."</summary>
public sealed class NotableAffixes
{
    public List<NotableItem> Items { get; set; } = [];
}

public sealed class NotableItem
{
    /// <summary>A name for the entry, for reading the file ("Attack weapons").</summary>
    public string Name { get; set; } = "";
    /// <summary>The item class ("Ring", "Body Armour", "Two Hand Mace" ...). This and ItemClasses both empty = every class.</summary>
    public string ItemClass { get; set; } = "";
    /// <summary>Several item classes in one entry ("Bow", "Crossbow" ...).</summary>
    public List<string> ItemClasses { get; set; } = [];
    /// <summary>Base types the entry covers ("Sapphire Ring" ...). Empty = every base of the class.</summary>
    public List<string> Bases { get; set; } = [];
    /// <summary>True = compare with the same base type only; false = any base of the same class.</summary>
    public bool MatchBase { get; set; }
    /// <summary>Only affixes of this tier or better count on this item (an affix can set its own). Null = the global setting.</summary>
    public int? UpToTier { get; set; }
    /// <summary>False = the item's armour, evasion and energy shield are left out of the comparison. Dillon 12-05, gloves: "it's less important
    /// to have high armor on the gloves".</summary>
    public bool CompareDefences { get; set; } = true;
    /// <summary>True = the item's defences and resistances together make it worth a search on their own, whatever tiers its lines are (Settings.DefenceBlockFloor;
    /// ItemPricer.BlockOf). Dillon 12-12: "a high total of defenses plus resistances is what makes a defensive body armor valuable".</summary>
    public bool CountDefences { get; set; }
    /// <summary>At least one of these must be on the item, or nothing in this entry counts. Dillon 12-05, wands: "if it doesn't have this mod,
    /// it's not worth anything".</summary>
    public List<AffixSpec> RequireOneOf { get; set; } = [];
    /// <summary>All of these must be on the item, or nothing in this entry counts. Dillon 12-05, foci: "you have the 2 of those together".</summary>
    public List<AffixSpec> RequireAll { get; set; } = [];
    public List<AffixSpec> Affixes { get; set; } = [];
}

public sealed class AffixSpec
{
    /// <summary>The stat as the trade site writes it, with # for numbers: "# to maximum Life".</summary>
    public string Text { get; set; } = "";
    /// <summary>Only this tier or better counts (1 = T1 only). Null = the item's setting, then the global one.</summary>
    public int? UpToTier { get; set; }
    /// <summary>The line must be at least this much. Dillon 12-05, gloves: "+2 to melee skills".</summary>
    public double? Min { get; set; }
    /// <summary>Only the pure mod counts, not a hybrid that gives another line too. Dillon 12-05: "not the hybrid roll that also has accuracy".</summary>
    public bool PureOnly { get; set; }
    /// <summary>Compared as part of one of the trade site's totals ("pseudo.pseudo_total_elemental_resistance") rather than line by line;
    /// Times = how much one point of the line adds to that total (all elemental resistances: 3).</summary>
    public string? Pseudo { get; set; }
    public double Times { get; set; } = 1;
    /// <summary>"prefix" or "suffix" when known, "" when not said. Written by the Crafting bases page's builder (Dillon 12-06 03:26: "you select like
    /// prefix, and then your suffix"), so a saved base loads back into its prefix and suffix; a prefix or suffix is not searched by it.
    /// "pseudo": one of the trade site's totals. "augment" / "corrupted": a line from an augment in a socket (a rune, soul core or talisman) or from a
    /// corruption - Dillon 12-06 07:18: "it almost needs like add augments and add corruptions to it so we can look at those" - searched by its own
    /// kind's trade id (StatId: "rune." or "enchant."), and a corrupted line makes the search ask for corrupted items (BaseTracker).</summary>
    public string Generation { get; set; } = "";
    /// <summary>
    /// The trade site's id the line is searched by when its text alone cannot say which kind it is: an augment's "rune." id or a corruption's "enchant." id
    /// (the modifier picker writes it from the game's files). Null for every other line, which is searched by its text as before.
    /// CLAUDE-CHOICE(statid-not-written-null): left out of crafting-bases.json when null, so the file's other lines are written as before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? StatId { get; set; }
    /// <summary>
    /// On an outcome's line: the currency that makes it, in the order it is used ("Orb of Annulment", "Perfect Orb of Augmentation"; an omen beside the
    /// currency it changes). Dillon 12-15 17:45: "when on this screen here, we get to attach currency to each of the roles ... I have a ring with cold
    /// damage to attacks, and then I'm going to use a greater essence of opulence to guarantee tier 1 rarity as a suffix." Null: none picked (a line the
    /// base already has needs none). It is never part of what the trade site is asked.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Uses { get; set; }
}

/// <summary>unique-lines.json - for named uniques, the lines that set their price. Dillon 12-05: "on specific uniques, there's lines that are very
/// important to their cost, and so we can hard configure those as well."</summary>
public sealed class UniqueLines
{
    public List<UniqueSpec> Uniques { get; set; } = [];
}

public sealed class UniqueSpec
{
    public string Name { get; set; } = "";
    public List<UniqueLine> Lines { get; set; } = [];
}

public sealed class UniqueLine
{
    public string Text { get; set; } = "";
    /// <summary>Compared items need at least this share of your item's roll on the line. Null = settings' similarPercent.</summary>
    public int? Percent { get; set; }
}

/// <summary>crafting-bases.json - the bases the tracker prices. Dillon 12-05 20:55: "we could do this with a JSON file".</summary>
public sealed class CraftingBases
{
    public List<CraftingBase> Bases { get; set; } = [];
}

public sealed class CraftingBase
{
    public string Name { get; set; } = "";
    /// <summary>A base type ("Sapphire Ring"); empty = any base of ItemClass.</summary>
    public string BaseType { get; set; } = "";
    public string ItemClass { get; set; } = "";
    /// <summary>
    /// With no base type: the attributes the base must be of ("Str", "Dex/Int" - the builder's buttons), null = any. Dillon 12-16 07:15 UTC: "Selected
    /// strength, but you've gone ahead and shown me strength and int gloves. Like, this was my search that I looked up here, so you need to fix this." -
    /// the pick only shortened the list of bases before, and was not kept. An outcome on no base of its own, of the same class, is of them too.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Attributes { get; set; }
    /// <summary>"normal", "magic", "rare" or "any".</summary>
    public string Rarity { get; set; } = "any";
    public int MinItemLevel { get; set; }
    /// <summary>Sockets the base must have at least (0 = any).</summary>
    public int MinSockets { get; set; }
    public List<AffixSpec> Affixes { get; set; } = [];

    /// <summary>"and": every affix must be on the item; "or": at least one of them (the trade site's "count" group, at least 1). Dillon 12-06 03:26:
    /// "and then you can like select in the middle like and or". A file without it reads "and".</summary>
    public string Join { get; set; } = "and";

    /// <summary>The base's own price (its last refresh) counts in the cost of an attempt. Dillon 12-05 23:27: "So like we have to think about the input
    /// cost of it ... And then let's say that's going for like 2 exalts. Then we add up the price of a null."
    /// CLAUDE-CHOICE(attempt-base-counted): on by default.</summary>
    public bool CountBasePrice { get; set; } = true;

    /// <summary>What one attempt uses, each priced from the Currency Exchange. Dillon 12-06 03:26: "you can click like, oh, I'm going to have to use a
    /// null and a perfect augmentation, so that adds to the price here".</summary>
    public List<AttemptItem> Attempt { get; set; } = [];

    /// <summary>One item an attempt uses: its name as the exchange names it ("Orb of Annulment") and how many.</summary>
    public sealed class AttemptItem
    {
        public string Name { get; set; } = "";
        public int Count { get; set; } = 1;
    }

    /// <summary>What crafting on this base could make, by case (best, middle, worst), any number per case, in case order. Dillon 12-06 04:33:
    /// "Realistically, it'd be like a best case scenario, a middle case, and a worst case scenario"; 05:09: "A way to add in another best case sort of
    /// thing, middle case and worst case." A file without it reads as no outcomes.</summary>
    public List<CraftOutcome> Outcomes { get; set; } = [];
}

/// <summary>
/// One outcome of crafting on a base: the item he wants to make, described the way a base is, and priced by its own trade search. Dillon 12-06 04:33:
/// "Basically, I can say what I want to make, and we can see how much that costs or how much that sells for. And then you can calculate the difference".
/// Every affix line must be on the item ("and"). Still open with him (T11): what "and I can put in like my expected" means - one number per case would
/// go here as a field of its own.
/// </summary>
public sealed class CraftOutcome
{
    /// <summary>The three cases, best first.</summary>
    public static readonly IReadOnlyList<string> Cases = ["best", "middle", "worst"];

    /// <summary>"best", "middle" or "worst".</summary>
    public string Case { get; set; } = "";
    /// <summary>One base, or "" for any base of ItemClass.</summary>
    public string BaseType { get; set; } = "";
    /// <summary>The item class; "" = the crafting base's own.</summary>
    public string ItemClass { get; set; } = "";
    /// <summary>"normal", "magic", "rare" or "any". CLAUDE-CHOICE(outcome-rare): Rare unless he picks another (the lead's brief).</summary>
    public string Rarity { get; set; } = "rare";
    public int MinItemLevel { get; set; }
    public List<AffixSpec> Affixes { get; set; } = [];
    /// <summary>
    /// Currency only this case uses that makes none of its lines (a Divine Orb at the end ...), on top of what every try uses (CraftingBase.Attempt) and
    /// of what its lines name (AffixSpec.Uses). Dillon 12-15 17:45: "you select your currency on top that you're going to use, and then as like a general
    /// across all three, like the best case, middle case, and worst case, and then individually in like the actual results, you can add more currency in
    /// there." Null: none.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<CraftingBase.AttemptItem>? Extra { get; set; }
    /// <summary>
    /// The order he put the steps in (CraftOdds.StepOdds.Key), null: the app's own. Dillon 12-16 07:21 UTC: "If you want, I can order which one we'll use
    /// this into, so that way you know, like, you can remove those modifiers from the pool and get calculated odds." A step the list does not name
    /// goes where its currency fits.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Order { get; set; }
}

/// <summary>Reads and writes the config folder's JSON files. Comments (//) and trailing commas are allowed in them.</summary>
public static class ConfigStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static T Load<T>(string file) where T : new()
    {
        var path = Paths.Config(file);
        if (!File.Exists(path))
        {
            Save(file, new T());
            return new T();
        }
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T(); }
        catch (JsonException ex)
        {
            Log.Warn($"{file} has a mistake and was not read: {ex.Message}");
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    public static void Save<T>(string file, T value) => File.WriteAllText(Paths.Config(file), JsonSerializer.Serialize(value, Options));
}
