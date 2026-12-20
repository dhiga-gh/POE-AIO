using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PoE2PriceTool.Config;
using PoE2PriceTool.Net;

// The folder is Monitor; the namespace is Monitoring, so it never hides System.Threading.Monitor in the files that use it.
namespace PoE2PriceTool.Monitoring;

/// <summary>
/// One saved price monitor (config/monitors.json): its name, league, the trade site's search id, how often it runs and whether it is on.
/// CLAUDE-CHOICE(monitors-json): the monitors live in config/monitors.json, loaded and saved as live-searches.json is; any whole number of minutes of 1
/// or more is read (for tests), the page offers 30 and 60 (his "every 30 minutes or every 60 minutes").
/// </summary>
public sealed class MonitorSpec
{
    public string Name { get; set; } = "";
    public string League { get; set; } = "";
    public string SearchId { get; set; } = "";
    /// <summary>Dillon 12-06 02:32: "maybe we make it configurable, it's every 30 minutes or every 60 minutes".</summary>
    public int IntervalMinutes { get; set; } = 30;
    /// <summary>Running; a monitor he stops stays stopped after a restart.</summary>
    public bool On { get; set; } = true;
    /// <summary>
    /// T80 - Dillon 12-07 17:57 UTC: "we're going to need to filter out older listings, older than like 14 days. I mean that for people who haven't been
    /// online for 14 days ... maybe make it a configurable thing for the monitor. So the default is 14 days, but I mean, honestly, even 7 days could be the
    /// default. If they haven't been online in 7 days, then probably they're not going to be online." / 17:58: "This is for like the in-person ones, that
    /// including the offline people." A run leaves out an in-person listing of an offline seller listed more than this many days ago
    /// (MonitorService.LeftOutOffline). The site gives no "last online": the listing's own indexed time stands in for it (T's reading).
    /// CLAUDE-CHOICE(monitor-offline-days-7): 7 by default, his "even 7 days could be the default"; a monitors.json written before T80 has none and reads
    /// 7 | IMPLIES: his 7 monitors leave such listings out from their next run; the New monitor window sets it per monitor (7, 14 or 30).
    /// </summary>
    public int OfflineDays { get; set; } = DefaultOfflineDays;
    public const int DefaultOfflineDays = 7;
}

public sealed class MonitorConfig
{
    public List<MonitorSpec> Monitors { get; set; } = [];
}

/// <summary>
/// One listing as a run recorded it: its id, its lines (the signature two copies of one item share), its price as listed and in exalts, the seller,
/// when the site indexed it and when the monitor first saw it.
/// </summary>
public sealed class MonitorListing
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The item's head line (base, name, item level, rarity, corrupted, quality, rune sockets), then every mod line as "kind: text", sorted.</summary>
    public List<string> Lines { get; set; } = [];
    public double? Amount { get; set; }
    public string Currency { get; set; } = "";
    /// <summary>The price in exalted orbs at that run's rates (Engine.ToExalted); null when the currency had no rate.</summary>
    public double? Ex { get; set; }
    public string Account { get; set; } = "";
    public DateTime? Indexed { get; set; }
    /// <summary>The run that first saw it (carried over while it is matched from run to run, by id or by lines).</summary>
    public DateTime FirstSeen { get; set; }

    // The item's full display for the Price monitor screen (design/BUILT_U_round1.md section 4, "Needs Core"), filled from the fetch answer as the price
    // check reads it (TradeItem). Extra to the record: never part of Lines, the Signature or any comparison. Each is left out of the data file while it
    // is empty (OmitWhenEmpty), and a record written before these existed reads them empty.

    /// <summary>The skills the item grants ("Level 19 Spellslinger", TradeItem.GrantedSkills).</summary>
    [OmitWhenEmpty] public List<string> GrantedSkills { get; set; } = [];

    /// <summary>
    /// Each mod line's side, one entry per MainLines line in the same order (Sides[i] belongs to MainLines' i-th line, that is Lines[i + 1]): "P" a
    /// prefix, "S" a suffix, "PS" a line made of both, "" none (implicit, rune, enchant, a unique's line, or the site gave no tier). Empty when no line
    /// has a side or the record was written before 12-06 - read it through SideAt.
    /// CLAUDE-CHOICE(side-by-index): a list aligned with MainLines by position, not a map keyed by the line's text | IMPLIES: two lines with the same
    /// text keep their own sides; the screen walks MainLines with its index (SideAt(i), or MainLinesWithSides).
    /// CLAUDE-CHOICE(side-letters): "P" / "S" (the letters of the site's tier names "P1" / "S4"), "PS" when a line's tiers are of both sides | IMPLIES: a
    /// hybrid line of one prefix and one suffix shows both; a tier named with another letter gives no side.
    /// </summary>
    [OmitWhenEmpty] public List<string> Sides { get; set; } = [];

    /// <summary>The base's art in the game files (TradeItem.BaseArt, a .dds path, "" when the base is not known) - recorded, never read here.</summary>
    [OmitWhenEmpty] public string BaseArt { get; set; } = "";
    /// <summary>The trade site's picture of the item (TradeItem.Icon, its URL) - recorded, never downloaded here.</summary>
    [OmitWhenEmpty] public string Icon { get; set; } = "";

    /// <summary>What the item requires to wear; 0 = none.</summary>
    [OmitWhenEmpty] public int RequiredLevel { get; set; }
    [OmitWhenEmpty] public int RequiredStr { get; set; }
    [OmitWhenEmpty] public int RequiredDex { get; set; }
    [OmitWhenEmpty] public int RequiredInt { get; set; }

    /// <summary>One entry per socket, with the rune or soul core in it (TradeItem.Socketed).</summary>
    [OmitWhenEmpty] public List<MonitorSocket> Socketed { get; set; } = [];

    /// <summary>
    /// T80: the seller was online (or away) when the run read it (Listing.SellerOnline), and the listing is in person (not instant buyout); null in
    /// records written before T80 - such a listing is never left out (LeftOutOffline). Never part of Lines, the Signature or any comparison.
    /// CLAUDE-CHOICE(monitor-listing-online-fields): two fields more per listing (about 40 bytes) | IMPLIES: old files read as before; a listing's
    /// online state is known from the run that read it.
    /// </summary>
    public bool? SellerOnline { get; set; }
    /// <inheritdoc cref="SellerOnline"/>
    public bool? InPerson { get; set; }

    [JsonIgnore] public string Signature => string.Join("\n", Lines);
    [JsonIgnore] public string PriceText => Amount is { } a ? $"{MonitorService.Num(a)} {Currency}" : "no price";

    /// <summary>The side of MainLines' i-th line ("P", "S", "PS"), "" when it has none or was not recorded.</summary>
    public string SideAt(int i) => i >= 0 && i < Sides.Count ? Sides[i] : "";

    /// <summary>MainLines, each with its side (SideAt).</summary>
    [JsonIgnore] public IEnumerable<(string Line, string Side)> MainLinesWithSides => MainLines.Select((l, i) => (l, SideAt(i)));

    /// <summary>The mod lines as the page and the command line show them: an explicit line as written, any other with its kind after it.</summary>
    [JsonIgnore]
    public IEnumerable<string> MainLines => Lines.Skip(1).Select(l =>
    {
        var at = l.IndexOf(": ", StringComparison.Ordinal);
        if (at < 0) return l;
        var kind = l[..at];
        var text = l[(at + 2)..];
        return kind == "explicit" ? text : $"{text} ({kind})";
    });
}

/// <summary>
/// One socket of a recorded listing and what sits in it (TradeItem.Socketed): Socket 0, 1, 2 ...; Type the site's socket type ("rune"); Name the rune
/// or soul core in it, "" when empty; Lines what it gives this item, when known.
/// CLAUDE-CHOICE(monitor-socket-lines): a socket keeps its rune's lines too, not only its name | IMPLIES: about 40 to 110 bytes more per filled socket (one to three lines); the
/// screen can show what each rune gives without the item's own rune lines.
/// </summary>
public sealed class MonitorSocket
{
    public int Socket { get; set; }
    [OmitWhenEmpty] public string Type { get; set; } = "";
    [OmitWhenEmpty] public string Name { get; set; } = "";
    [OmitWhenEmpty] public List<string> Lines { get; set; } = [];
}

/// <summary>A field the data file leaves out while it is empty (an empty list or text, 0), so a listing grows only by what it holds (MonitorService.Json).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OmitWhenEmptyAttribute : Attribute
{
    /// <summary>The JSON contract modifier that does it.</summary>
    internal static void Apply(System.Text.Json.Serialization.Metadata.JsonTypeInfo info)
    {
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return;
        foreach (var p in info.Properties)
            if (p.AttributeProvider?.IsDefined(typeof(OmitWhenEmptyAttribute), false) == true)
                p.ShouldSerialize = static (_, v) => v switch
                {
                    null => false,
                    string s => s.Length > 0,
                    int i => i != 0,
                    System.Collections.ICollection c => c.Count > 0,
                    _ => true,
                };
    }
}

/// <summary>What one run's comparison with the run before it counted, kept in that run's line of the data file (the summary since it started adds them up).</summary>
public sealed class MonitorCounts
{
    public DateTime PreviousTime { get; set; }
    public int New { get; set; }
    public int Stayed { get; set; }
    public int Dropped { get; set; }
    public int Raised { get; set; }
    public int Gone { get; set; }
    /// <summary>Listings of the run before not seen in this full run but too close to its dearest price to call gone (see edge-zone).</summary>
    public int NotSeen { get; set; }
    /// <summary>Listings taken down by their seller: all of one seller's listings of the run before, 3 or more, missing at once (seller-left); not gone.</summary>
    public int TakenDown { get; set; }
    /// <summary>Listings matched (same lines, same seller) with the run before, or with an earlier sighting (Back).</summary>
    public int Matched { get; set; }
    /// <summary>Of those, how many kept their listing id - his "we can test it too" (12-06).</summary>
    public int KeptId { get; set; }
    /// <summary>Listings not in the run before that came back within the back window, matched with their last sighting.</summary>
    public int Back { get; set; }
    /// <summary>
    /// Listings first seen in the monitor's first run that asked sellers "any" (T79), counted apart from New: the run's baseline, not market movement
    /// (monitor-any-first-run-baseline). Left out of the data file while 0, so a record written before reads 0.
    /// </summary>
    [OmitWhenEmpty] public int Baseline { get; set; }
    /// <summary>T80: listings of the run before now left out (in person, seller offline, listed over the monitor's days ago) - never gone, never
    /// sold; each as the run before saw it. Left out of the data file while empty.</summary>
    [OmitWhenEmpty] public List<MonitorListing> LeftOutListings { get; set; } = [];
    /// <summary>The listings counted gone, each as the run before last saw it (its last price, in exalts too, and when it was first seen).</summary>
    public List<MonitorListing> GoneListings { get; set; } = [];
    /// <summary>Came back after an earlier run counted them gone - false sales: each as that earlier sighting saw it (the summary takes it out again).</summary>
    public List<MonitorListing> BackAfterGone { get; set; } = [];
}

/// <summary>
/// One run: one JSON line in data/monitor/&lt;monitor&gt;.jsonl.
/// CLAUDE-CHOICE(run-record): each line holds the time, the total the site lists, the ids it returned, every fetched listing (id, lines, price, exalts,
/// seller, indexed time, first seen) and what the comparison with the run before counted.
/// </summary>
public sealed class MonitorRecord
{
    public DateTime Time { get; set; }
    public string Monitor { get; set; } = "";
    public string League { get; set; } = "";
    public string SearchId { get; set; } = "";
    public int Total { get; set; }
    public int Returned { get; set; }
    /// <summary>How many of the listings this run fetched. Null in records written before 12-06; in records written from then until T52 (12-07) the
    /// rest were known from earlier runs and not read again (his T15 (b)); from T52 every returned listing is read (Held says how many could not be).</summary>
    public int? Fetched { get; set; }
    /// <summary>
    /// How many of the listings this run could not read (a fetch failed partway, or the site left one out) and took as the monitor last read them (T52,
    /// 12-07). Null in records written before T52 - so their text still reads "N fetched (K already known)".
    /// CLAUDE-CHOICE(record-held-count): a new field in each new run's line (about 10 bytes), the only way an old record's "already known" listings and a
    /// new record's unread ones are told apart | IMPLIES: old monitor files read as before; a new line is a few bytes longer.
    /// </summary>
    public int? Held { get; set; }
    /// <summary>
    /// How many returned ids this run left out because its fetching ended early (a fetch failed partway, or no room was left for the rest -
    /// fetch-failed-midway, room-recheck-after-search) and it did not hold them: never asked for, so their listings are not in the record. Null when
    /// none (and in every record written before). Compare counts no listing of the run before gone in such a run (fetching-ended-not-seen).
    /// </summary>
    public int? Unread { get; set; }
    public List<MonitorListing> Listings { get; set; } = [];
    /// <summary>
    /// The sellers this run's search asked for, the site's status option: "any" since T79 (12-07; MonitorService.AnySellers) - every monitor's run
    /// asks it, whatever its search id says. Null in records written before (they asked what the search id has).
    /// CLAUDE-CHOICE(record-sellers): a new field in each new run's line (about 16 bytes), so the first "any" run of a monitor is known from its data
    /// file alone, at every read (monitor-any-first-run-baseline) | IMPLIES: old monitor files read as before; no marker anywhere else (monitors.json
    /// untouched).
    /// </summary>
    public string? Sellers { get; set; }
    /// <summary>
    /// T80: the ids of the returned listings this run left out (MonitorService.LeftOutOffline) - not in Listings, so in no figure; a listing of the run
    /// before among them is "left out", never gone (Compare). Left out of the data file while empty.
    /// </summary>
    [OmitWhenEmpty] public List<string> LeftOut { get; set; } = [];
    public MonitorCounts? Compared { get; set; }
    /// <summary>The run's one set of rates (one-set-of-rates): exalts per unit of each currency its listings, the run before's and the remembered
    /// sightings' are priced in, so a comparison worked again after a restart uses the same rates. Null in records written before 12-06 round 8.</summary>
    public Dictionary<string, double>? Rates { get; set; }
}

/// <summary>
/// One listing's fate between two runs. Kind: new, stayed, dropped, raised, gone, not seen, taken down. SameId: a matched listing kept its listing id. Back: not in
/// the run before, matched with its last sighting (Before, seen at BackFrom) within the back window. AfterGone: a Back listing an earlier run had
/// counted gone.
/// </summary>
public sealed record MonitorChange(string Kind, MonitorListing? Now, MonitorListing? Before, bool SameId, bool Back = false, bool AfterGone = false,
    DateTime? BackFrom = null);

/// <summary>
/// One listing counted gone, for the page's sold cards: the listing as the run before last saw it (its last price, its exalts when it left), the run
/// that found it gone (GoneAt), the run that last saw it (LastSeenAt) and what "gone" can mean for that run (GoneMeaning).
/// Dillon 12-07 01:34 UTC: "monitors, like they clear out the latest sold. And I just wanted to check with you on like keeping them there basically as
/// long as it's running sort of thing. Or at least until we like fill up the screen. So there's always like ones you can see."
/// </summary>
public sealed record MonitorSold(MonitorListing Listing, DateTime GoneAt, DateTime LastSeenAt, string Meaning);

/// <summary>
/// One set of exalt rates for comparing and showing prices - Dillon 12-06 06:50: "I don't really care if like their relative value changed. So example
/// here is like chaos changed in value. So therefore the wands show like they're worth more now ... It's just that the value of chaos changed".
/// CLAUDE-CHOICE(one-set-of-rates): the rates are the given run's own: the rates written in its record (MonitorRecord.Rates), so a comparison worked
/// again after a restart comes out as it did. A record written before those were stored reads them off its listings (Ex / Amount), and a currency none
/// of them is priced in takes the engine's current rate (rateNow), else it has none.
/// </summary>
public sealed class MonitorRates
{
    readonly Dictionary<string, double> _perUnit = new(StringComparer.OrdinalIgnoreCase);
    readonly Func<string, double, double?>? _rateNow;

    public MonitorRates(MonitorRecord run, Func<string, double, double?>? rateNow = null)
    {
        if (run.Rates is { } stored)
        {
            foreach (var (currency, rate) in stored) _perUnit.TryAdd(currency, rate);
            return; // stored rates: never the engine's rate of today
        }
        _rateNow = rateNow;
        foreach (var (currency, rate) in FromListings(run.Listings)) _perUnit.TryAdd(currency, rate);
    }

    /// <summary>Each currency's exalts per unit as these listings were priced (Ex / Amount), the first listing of each currency.</summary>
    internal static IEnumerable<(string Currency, double Rate)> FromListings(IEnumerable<MonitorListing> listings)
    {
        foreach (var l in listings)
            if (l.Amount is { } a && a > 0 && l.Ex is { } ex && l.Currency.Length > 0) yield return (l.Currency, ex / a);
    }

    /// <summary>The listing's price in exalts at this one set of rates; null with no price or no rate for its currency.</summary>
    public double? Ex(MonitorListing l)
    {
        if (l.Amount is not { } a) return null;
        return _perUnit.TryGetValue(l.Currency, out var rate) ? a * rate : _rateNow?.Invoke(l.Currency, a);
    }
}

/// <summary>A run compared with the one before it.</summary>
public sealed class MonitorComparison
{
    /// <summary>NotSeen: "not seen (at the edge of the 100 cheapest)" - not counted gone (edge-zone). TakenDown: "taken down by their seller" - not
    /// counted gone (seller-left).</summary>
    public const string New = "new", Stayed = "stayed", Dropped = "dropped", Raised = "raised", Gone = "gone", NotSeen = "not seen", TakenDown = "taken down";
    /// <summary>A listing first seen in the monitor's first run that asked sellers "any" (T79): its baseline, never "new" (monitor-any-first-run-baseline).</summary>
    public const string Baseline = "baseline";
    /// <summary>T80: a listing of the run before this run left out (in person, seller offline, listed over the monitor's days ago): never gone or sold.</summary>
    public const string LeftOut = "left out";

    public required MonitorRecord Previous { get; init; }
    public required MonitorRecord Current { get; init; }
    /// <summary>The one set of rates both runs' prices are compared and shown at: the current run's (one-set-of-rates).</summary>
    public required MonitorRates Rates { get; init; }
    public List<MonitorChange> Changes { get; } = [];

    public IEnumerable<MonitorChange> Of(string kind) => Changes.Where(c => c.Kind == kind);
    public int Count(string kind) => Changes.Count(c => c.Kind == kind);
    /// <summary>Listings matched with one of the run before.</summary>
    public int Matched => Changes.Count(c => c.Now != null && c.Before != null);
    /// <summary>Of the matched, how many kept their listing id.</summary>
    public int KeptId => Changes.Count(c => c.Now != null && c.Before != null && c.SameId);

    public MonitorCounts ToCounts() => new()
    {
        PreviousTime = Previous.Time,
        New = Count(New), Stayed = Count(Stayed), Dropped = Count(Dropped), Raised = Count(Raised), Gone = Count(Gone), NotSeen = Count(NotSeen), TakenDown = Count(TakenDown),
        Matched = Matched, KeptId = KeptId, Back = BackCount, Baseline = Count(Baseline),
        LeftOutListings = Of(LeftOut).Select(c => c.Before!).ToList(),
        GoneListings = Of(Gone).Select(c => c.Before!).ToList(),
        BackAfterGone = Changes.Where(c => c.AfterGone).Select(c => c.Before!).ToList(),
    };

    /// <summary>Listings that came back (not in the run before, matched with an earlier sighting).</summary>
    public int BackCount => Changes.Count(c => c.Back);
    /// <summary>Of those, how many an earlier run had counted gone.</summary>
    public int BackAfterGoneCount => Changes.Count(c => c.AfterGone);
}

/// <summary>
/// What a monitor remembers between runs, built from its whole data file at load and brought up to date after each run: each key's (lines + seller)
/// last sighting, and the keys counted gone and not come back yet.
/// CLAUDE-CHOICE(back-window): a sighting is kept 6 hours after its run; a listing not in the run before whose key was seen within those 6 hours is
/// matched with that sighting (Back), as the trade site's order among equal prices changes from run to run (VERIFIED 12-06: 5 of 26 counted gone came
/// back in the next run, same lines, same seller).
/// </summary>
public sealed class MonitorMemory
{
    public static readonly TimeSpan BackWindow = TimeSpan.FromHours(6);

    /// <summary>
    /// T78 (12-07), his "These weren't sold yet. It's telling me they were sold.": a listing that left is "gone" until it has stayed away the back window
    /// (the page's rule, "sold = left and stayed away 6 h+"), then "sold" - counted from when it LEFT, the first run that missed it (GoneAt), to the
    /// latest run. Its sighting is kept until GoneAt + 6 h (Fold), so a run before then that finds it again makes it Back, never a sale.
    /// CLAUDE-CHOICE(sold-by-latest-run), changed in the fix pass (F1): "stayed away" runs from the first run that missed it to the latest run, not
    /// from the run that last saw it and not the clock: it is sold only when a run at least 6 h after that first miss still has not seen it | IMPLIES:
    /// a monitor stopped for a day calls a listing missing from its first run back "gone", and "sold" only at a run 6 h or more after that one (on a
    /// 60-minute interval, the 7th run back); a stopped monitor's gone listings stay gone until it runs again.
    /// </summary>
    public static bool StayedAway(DateTime goneAt, DateTime latestRun) => latestRun - goneAt >= BackWindow;

    /// <summary>Key -> the listing as its last run saw it, and that run's time.</summary>
    public Dictionary<string, (MonitorListing Listing, DateTime Time)> LastSeen { get; } = [];
    /// <summary>Keys counted gone that have not come back.</summary>
    public HashSet<string> GoneKeys { get; } = [];
    /// <summary>F1: each gone key's GoneAt (the first run that missed it); its sighting is kept until GoneAt + the back window.</summary>
    public Dictionary<string, DateTime> GoneAt { get; } = [];

    /// <summary>F1: a sighting a run at this time can still match as Back: seen within the back window, or gone less than the back window ago.</summary>
    public bool CanComeBack(string key, DateTime seen, DateTime time) =>
        time - seen <= BackWindow || GoneAt.TryGetValue(key, out var gone) && time - gone < BackWindow;
    /// <summary>
    /// Every listing counted gone and not come back, at any age, with the time of the run that last saw it - kept only until the monitor's first run
    /// that asked sellers "any" (T79), whose comparison reads it (MonitorService.Compare), then emptied for good.
    /// CLAUDE-CHOICE(monitor-any-baseline-takes-back-sales): in that first "any" run, a listing whose lines and seller were counted gone by an earlier
    /// run - at any age, past the 6 hours too - is that listing back (a false sale, as gone-then-back), not a baseline listing | IMPLIES: his two
    /// in-person listings the online-only search lost (the wand at 16:18 UTC, the ring at 16:24 UTC, 12-07) are taken out of the sales when the first
    /// "any" run finds them, however long after; a monitor made since T79 never fills it.
    /// </summary>
    public Dictionary<string, (MonitorListing Listing, DateTime LastSeen)> GoneEver { get; } = [];
    /// <summary>
    /// T80: listings a run left out after an earlier run had them (MonitorCounts.LeftOutListings), by key, while the runs keep leaving them out (their
    /// ids in the run's LeftOut); one that comes in again is matched with it (Compare) - kept apart, never gone.
    /// </summary>
    public Dictionary<string, MonitorListing> LeftOut { get; } = [];

    /// <summary>One run folded in: its listings' sightings, its gone keys added, its back-after-gone keys taken out, and sightings past the window dropped.</summary>
    public void Fold(MonitorRecord r)
    {
        // The cheapest of a seller's identical copies is the one kept (folded last).
        foreach (var l in r.Listings.OrderByDescending(MonitorService.PriceKey)) LastSeen[MonitorService.Key(l)] = (l, r.Time);
        if (r.Compared is { } c)
        {
            foreach (var g in c.GoneListings)
            {
                GoneKeys.Add(MonitorService.Key(g));
                GoneAt[MonitorService.Key(g)] = r.Time;
                GoneEver[MonitorService.Key(g)] = (g, c.PreviousTime);
            }
            foreach (var b in c.BackAfterGone)
            {
                GoneKeys.Remove(MonitorService.Key(b));
                GoneAt.Remove(MonitorService.Key(b));
                GoneEver.Remove(MonitorService.Key(b));
            }
        }
        if (r.Compared is { } lc) foreach (var o in lc.LeftOutListings) LeftOut[MonitorService.Key(o)] = o;
        // One still left out stays; one in again (in this run's listings) or no longer returned is let go.
        var still = r.LeftOut.ToHashSet(StringComparer.Ordinal);
        foreach (var k in LeftOut.Where(kv => !still.Contains(kv.Value.Id)).Select(kv => kv.Key).ToList()) LeftOut.Remove(k);
        // Read only by the first "any" run's comparison, which comes before this fold: from then on it is not needed.
        if (r.Sellers == MonitorService.AnySellers) GoneEver.Clear();
        // F1: a gone listing's sighting is kept until its GoneAt + the back window, so a gap in the runs never turns it sold at once.
        foreach (var old in LastSeen.Where(kv => !CanComeBack(kv.Key, kv.Value.Time, r.Time)).Select(kv => kv.Key).ToList()) LastSeen.Remove(old);
        // A gone key with no sighting left in the window can no longer come back as Back.
        GoneKeys.RemoveWhere(k => !LastSeen.ContainsKey(k));
        foreach (var k in GoneAt.Keys.Where(k => !GoneKeys.Contains(k)).ToList()) GoneAt.Remove(k);
    }
}

/// <summary>
/// Everything a monitor's data file says since it started: the runs, the listings gone and their last prices in exalts (Dillon 12-06 02:32: "Then we
/// could like keep track of what items are actually selling for"), and how listings were matched.
/// </summary>
public sealed class MonitorSummary
{
    public DateTime? Since { get; private set; }
    /// <summary>The latest run added: the time "stayed away" is measured to (MonitorMemory.StayedAway, sold-by-latest-run).</summary>
    public DateTime? Latest { get; private set; }
    public int Runs { get; private set; }
    public int Matched { get; private set; }
    public int KeptId { get; private set; }
    /// <summary>Listings counted gone that came back within the back window: false sales, taken out of the listings left.</summary>
    public int FalseSales { get; private set; }

    /// <summary>
    /// One listing counted gone and not come back: its key (lines and seller), the run that last saw it, its last price as listed, its exalts at that
    /// run's rates and that run's one set of rates (exalts per unit, by currency) - so it can be put in another currency at the rates of the run that
    /// last saw it, never today's.
    /// </summary>
    public sealed record Left(string Key, DateTime GoneAt, DateTime LastSeenAt, double? Amount, string Currency, double? Ex, IReadOnlyDictionary<string, double>? Rates)
    {
        /// <summary>Its price in a currency: its own amount when it is in it (never converted), else its exalts over that currency's rate at the run
        /// that last saw it; null with no rate.</summary>
        public double? In(string currency)
        {
            if (string.Equals(Currency, currency, StringComparison.OrdinalIgnoreCase)) return Amount;
            if (Ex is not { } ex || Rates is null || !Rates.TryGetValue(currency, out var rate) || rate <= 0) return null;
            return ex / rate;
        }
    }

    readonly List<Left> _left = [];
    /// <summary>The rates of the run added last: a gone listing of the next run was last seen by it.</summary>
    IReadOnlyDictionary<string, double>? _lastRates;

    /// <summary>Every listing counted gone and not come back (gone or sold); the command line's count.</summary>
    public int Gone => _left.Count;
    /// <summary>Of those, the ones that stayed away the back window: sold (T78).</summary>
    public int Sold => _left.Count(IsSold);
    /// <summary>Of those, the ones gone less than the back window: gone, not counted as sold yet (T78).</summary>
    public int Waiting => _left.Count - Sold;
    public bool IsSold(Left l) => Latest is { } t && MonitorMemory.StayedAway(l.GoneAt, t);
    /// <summary>The listings sold (stayed away), in the order they went.</summary>
    public IEnumerable<Left> SoldListings => _left.Where(IsSold);
    /// <summary>The exalts of every listing gone and not come back, at the rates of the run that last saw it (the command line's figures).</summary>
    public List<double> GoneEx => _left.Where(l => l.Ex is not null).Select(l => l.Ex!.Value).ToList();

    /// <summary>
    /// CLAUDE-CHOICE(gone-then-back): a listing counted gone that comes back (Back) within the window was never sold: it is taken out of the listings
    /// left - since T78 the newest one of the same lines and seller (it was one matching exalt value), as the sold cards and the history take it out.
    /// </summary>
    public void Add(MonitorRecord r)
    {
        Since ??= r.Time;
        Runs++;
        var before = _lastRates;
        _lastRates = RatesOf(r);
        Latest = r.Time;
        if (r.Compared is not { } c) return;
        var rates = before ?? _lastRates;
        foreach (var g in c.GoneListings) _left.Add(new Left(MonitorService.Key(g), r.Time, c.PreviousTime, g.Amount, g.Currency, g.Ex, rates));
        Matched += c.Matched;
        KeptId += c.KeptId;
        foreach (var b in c.BackAfterGone)
        {
            FalseSales++;
            var key = MonitorService.Key(b);
            var at = _left.FindLastIndex(l => l.Key == key);
            if (at >= 0) _left.RemoveAt(at);
        }
    }

    /// <summary>A run's one set of rates: the ones written in its record, else its listings' own (one-set-of-rates).</summary>
    static IReadOnlyDictionary<string, double> RatesOf(MonitorRecord r)
    {
        var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (r.Rates is { } stored) foreach (var (currency, rate) in stored) rates.TryAdd(currency, rate);
        else foreach (var (currency, rate) in MonitorRates.FromListings(r.Listings)) rates.TryAdd(currency, rate);
        return rates;
    }

    /// <summary>A copy to add the next run to, so the copy the window reads is never changed under it (a run works off the window's thread).</summary>
    public MonitorSummary Copy()
    {
        var c = new MonitorSummary { Since = Since, Latest = Latest, Runs = Runs, Matched = Matched, KeptId = KeptId, FalseSales = FalseSales, _lastRates = _lastRates };
        c._left.AddRange(_left);
        return c;
    }

    /// <summary>The command line's figures: the exalts of every listing gone and not come back.</summary>
    public double? Mean => GoneEx is { Count: > 0 } g ? g.Average() : null;
    public double? Lowest => GoneEx is { Count: > 0 } g ? g.Min() : null;
    public double? Highest => GoneEx is { Count: > 0 } g ? g.Max() : null;
    public double? Median => GoneEx is { Count: > 0 } g ? MedianOf(g) : null;

    static double MedianOf(List<double> values)
    {
        var s = values.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    /// <summary>The sold figures (T78): Count sold in all; Currency the one they are shown in; Mean and Median in it; Lowest and Highest the two
    /// listings themselves (shown in their own currency); NoRate how many were left out of the figures for want of a rate into Currency.</summary>
    public sealed record SoldFigures(int Count, string Currency, double Mean, double Median, Left Lowest, Left Highest, int NoRate);

    /// <summary>
    /// What the sold listings sold for - his 06:50 "average sale price" - in the listings' own currency (T78, 12-07: his 600 div listing read 606 div,
    /// its exalts put back into divines at a later rate). Null before anything sold.
    /// CLAUDE-CHOICE(sold-figures-currency): the figures are in the currency most of the sold listings are priced in (a tie: the one whose name comes
    /// first, as the trend's main currency); a listing in it counts at its own amount, never converted; a listing in another currency counts at its
    /// exalts over that currency's rate at the run that last saw it - the rate of the moment it left, the same run's for both currencies - and one
    /// with no such rate is left out (NoRate, said beside the figures) | IMPLIES: 600 div sold reads 600 div; with 400 ex sold beside it at a run whose
    /// divine was 400 ex, the 400 ex counts as 1 div; a rate moving later never changes a figure.
    /// CLAUDE-CHOICE(sold-lowest-highest-own-price): the lowest and highest are the listings themselves, in their own currency and amount ("400 ex"),
    /// picked by the same values | IMPLIES: those two tiles can read in a different currency than the average and median.
    /// </summary>
    public SoldFigures? Figures()
    {
        var sold = SoldListings.Where(l => l.Amount is not null && l.Currency.Length > 0).ToList();
        if (sold.Count == 0) return null;
        var currency = sold.GroupBy(l => l.Currency, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
        var valued = sold.Select(l => (Left: l, Value: l.In(currency))).Where(x => x.Value is not null).Select(x => (x.Left, Value: x.Value!.Value)).ToList();
        if (valued.Count == 0) return null;
        var values = valued.Select(x => x.Value).ToList();
        return new SoldFigures(Sold, currency, values.Average(), MedianOf(values), valued.MinBy(x => x.Value).Left, valued.MaxBy(x => x.Value).Left, sold.Count - valued.Count);
    }
}

/// <summary>A price monitor as the window shows it: its saved spec, its last runs and what they found.</summary>
public sealed class MonitorRun
{
    public required MonitorSpec Spec { get; init; }
    /// <summary>The last recorded run (from the data file, or this session).</summary>
    public MonitorRecord? Latest { get; internal set; }
    /// <summary>The last run compared with the one before it; null until there are two.</summary>
    public MonitorComparison? LatestComparison { get; internal set; }
    public MonitorSummary Summary { get; internal set; } = new();
    /// <summary>The last attempt this session, whether it worked or failed.</summary>
    public DateTime? LastAttemptUtc { get; internal set; }
    public string? LastError { get; internal set; }
    public DateTime? LastErrorUtc { get; internal set; }
    public bool Busy { get; internal set; }
    /// <summary>What a run is doing while Busy ("searching the trade site ...", "reading the listings: 30 of 100 ..."); null between runs.</summary>
    public string? Activity { get; internal set; }
    /// <summary>While a run fetches: the listings fetched so far and how many it fetches (the window's bar fills by them); 0 of 0 otherwise.</summary>
    public int FetchDone { get; internal set; }
    public int FetchOf { get; internal set; }
    /// <summary>
    /// Set while the monitor waits for room in the monitors' share of the trade site's limits (MonitorService.RoomFor): when it runs, and the limit that
    /// holds it. Its run has not started (not Busy, nothing searched); null once it runs, and when the monitor is stopped.
    /// </summary>
    public RequestGuard.Room? RoomWait { get; internal set; }
    /// <summary>The timer holds the run gate only to read the record (Run now waits for it rather than saying a run is going).</summary>
    internal volatile bool Reading;
    public bool HistoryLoaded { get; internal set; }

    /// <summary>The latest run, its comparison and the summary, read together: a run publishes all three at once off the window's thread.</summary>
    public (MonitorRecord? Latest, MonitorComparison? Comparison, MonitorSummary Summary) State
    {
        get { lock (StateLock) return (Latest, LatestComparison, Summary); }
    }

    /// <summary>
    /// The latest listings counted gone and not come back, newest first, at most MonitorService.SoldKept: rebuilt from the end of the data file when its
    /// history is read (MonitorService.ReadRecentSold), then each run's gone listings put in front (MonitorService.WithRun). Kept from run to run, so a
    /// run where nothing went leaves the earlier ones showing (his 12-07 01:34 UTC words on MonitorSold).
    /// </summary>
    public IReadOnlyList<MonitorSold> RecentSold
    {
        get { lock (StateLock) return _recentSold; }
    }

    IReadOnlyList<MonitorSold> _recentSold = [];

    internal void Publish(MonitorRecord? latest, MonitorComparison? comparison, MonitorSummary summary, IReadOnlyList<MonitorSold> recentSold)
    {
        lock (StateLock)
        {
            Latest = latest;
            LatestComparison = comparison;
            Summary = summary;
            _recentSold = recentSold;
        }
    }

    readonly Lock StateLock = new();
    /// <summary>Started (its timer runs while the app is open); false once stopped.</summary>
    public bool Running => Cts != null;
    public TimeSpan Interval => TimeSpan.FromMinutes(Math.Max(1, Spec.IntervalMinutes));
    public DateTime? LastRunUtc => Latest?.Time;

    /// <summary>
    /// When it runs next: its interval after the last attempt (a failed one is tried again at the next interval), or after the last recorded run; now
    /// when it has never run; when room frees while it waits for room (RoomWait). Null while stopped.
    /// CLAUDE-CHOICE(first-run-at-once): a monitor with no recorded run runs as soon as it starts; one with a recorded run waits its interval since then.
    /// </summary>
    public DateTime? NextRunUtc => !Running ? null
        : RoomWait is { } room ? room.AtUtc
        : (LastAttemptUtc ?? LastRunUtc) is { } last ? last + Interval : DateTime.UtcNow;

    /// <summary>The sightings and gone keys as they stand after the latest run (MonitorMemory).</summary>
    internal MonitorMemory Memory = new();

    /// <summary>Every listing's history since the monitor first saw it, its runs' price levels and its sales (MonitorHistory): built from the data
    /// file when its record is read, then brought up to date by each run. Locked inside, so the window reads it while a run goes.</summary>
    public MonitorHistory History { get; internal set; } = new();
    internal CancellationTokenSource? Cts;
    internal TaskCompletionSource WakeSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly SemaphoreSlim Gate = new(1, 1);
}

/// <summary>
/// The price monitor - Dillon 12-06 02:32: "I would love to do like a screening search on something. And what it would do is it would like run the
/// search, and then it would catalog the items that are there, and then it would run the search again ... it's every 30 minutes or every 60 minutes.
/// And then it takes note of which ones left and which ones stayed. And if like prices dropped on some of them." Each run decodes the search id to its
/// query, searches it sorted by price (the 100 cheapest), fetches every listing it returned (T52) and compares them with the run before "affix by affix" ("when you
/// relist an item, it gets like a new ID, I think. So we'd have to like compare it like affix by affix sort of thing") and by seller (see Compare).
/// Every request goes through the engine's TradeClient, so the request guard keeps the site's limits.
/// </summary>
public sealed partial class MonitorService(Engine e)
{
    const string ConfigFile = "monitors.json";

    /// <summary>The most ids one search returns (VERIFIED 12-06: the 100 cheapest with a price sort).</summary>
    public const int MaxIds = 100;

    /// <summary>The share of every search and fetch limit a monitor's run leaves free for price checks and live searches (RequestGuard, monitor-reserve).</summary>
    public const double Reserve = 0.4;

    readonly List<MonitorRun> _runs = [];

    public event Action<MonitorRun>? Changed;
    /// <summary>A run's Activity changed (only that): raised off the window's thread, as Changed is.</summary>
    public event Action<MonitorRun>? Progressed;
    public IReadOnlyList<MonitorRun> Runs => _runs;

    /// <summary>False for the command line's check, so it never touches his saved monitors.</summary>
    public bool SaveChanges { get; init; } = true;

    /// <summary>
    /// Claude's check runs only: stand-ins for the trade site's search and fetch, so a check runs RunOnceAsync's whole path with made-up answers and no
    /// request (MainWindow's POE2PT_MONITOR_REREAD_CHECK, TestMode). Null everywhere else: the player's app always asks the site (e.Trade).
    /// CLAUDE-CHOICE(monitor-fetch-stand-in): two init-only hooks on the service, set only by the check's own MonitorService | IMPLIES: the running app's
    /// monitors never have them (they are made in StartMonitors without them); a check reads a run's every step but the two requests.
    /// </summary>
    public Func<string, JsonObject, CancellationToken, Task<SearchResult>>? CheckSearch { get; init; }
    /// <inheritdoc cref="CheckSearch"/>
    public Func<SearchResult, IReadOnlyList<string>, CancellationToken, Task<List<Listing>>>? CheckFetch { get; init; }

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Only the fields marked OmitWhenEmpty change: every other field is written as before.
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver { Modifiers = { OmitWhenEmptyAttribute.Apply } },
    };

    /// <summary>
    /// Why monitors.json was not read (a mistake in it), or null - as LiveSearchService.LoadError (CLAUDE-CHOICE(live-file-mistake-kept), the same for
    /// the monitors): no monitor is loaded, the rest of the app starts, and the file is never written over until it reads again.
    /// </summary>
    public string? LoadError { get; private set; }

    public void Load()
    {
        _runs.Clear();
        LoadError = null;
        List<MonitorSpec> specs;
        try { specs = ConfigStore.Load<MonitorConfig>(ConfigFile).Monitors ?? []; }
        catch (InvalidDataException ex)
        {
            LoadError = ex.Message; // ConfigStore.Load logged the mistake
            return;
        }
        foreach (var s in specs)
        {
            // CLAUDE-CHOICE(interval-floor): an interval under 1 minute in monitors.json is read as 1 (and logged), so a mistake never runs it non-stop.
            if (s.IntervalMinutes < 1)
            {
                Log.Warn($"monitors.json: \"{s.Name}\" runs every {s.IntervalMinutes} minutes; read as 1.");
                s.IntervalMinutes = 1;
            }
            // CLAUDE-CHOICE(offline-days-floor): days under 1 in monitors.json are read as 7 (and logged), as the interval's floor is.
            if (s.OfflineDays < 1)
            {
                Log.Warn($"monitors.json: \"{s.Name}\" leaves out offline sellers' listings after {s.OfflineDays} days; read as {MonitorSpec.DefaultOfflineDays}.");
                s.OfflineDays = MonitorSpec.DefaultOfflineDays;
            }
            _runs.Add(new MonitorRun { Spec = s });
        }
    }

    void Save()
    {
        if (!SaveChanges) return;
        if (LoadError != null)
        {
            Log.Warn($"{ConfigFile} not saved: it has a mistake ({LoadError}) - correct it and restart the app; until then a monitor made now is not kept.");
            return;
        }
        ConfigStore.Save(ConfigFile, new MonitorConfig { Monitors = _runs.Select(r => r.Spec).ToList() });
    }

    // A trade link, as the Live search reads one: ".../trade2/search/poe2/{league}/{id}"; or a bare id (the league in Settings).
    [GeneratedRegex(@"trade2/search/poe2/([^/?#]+)/([A-Za-z0-9_-]+)")] private static partial Regex Link();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{5,}$")] private static partial Regex BareId();
    [GeneratedRegex(@"-+")] private static partial Regex Dashes();

    /// <summary>The league and search id of a trade link or a bare id; null when it is neither.</summary>
    public (string League, string Id)? ParseSearch(string linkOrId)
    {
        if (Link().Match(linkOrId) is { Success: true } m) return (Uri.UnescapeDataString(m.Groups[1].Value), m.Groups[2].Value);
        var bare = linkOrId.Trim();
        return BareId().IsMatch(bare) ? (e.Settings.League, bare) : null;
    }

    /// <summary>
    /// The search's query, read from its id. VERIFIED 12-06 (the lead): a PoE2 trade search id ("H4sIAAAA...") is the query, gzip-compressed and
    /// base64url-encoded - '-' for '+', '_' for '/' - with no "sort" in it. An id that is not one (the site's older short ids) cannot be read.
    /// </summary>
    public static JsonObject DecodeQuery(string searchId)
    {
        var id = searchId.Trim();
        var why = $"the search id \"{(id.Length > 24 ? id[..24] + "..." : id)}\" cannot be read (the app reads the site's long ids, \"H4sI...\"; open the search on the site and copy its link again)";
        var b64 = id.Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        byte[] packed;
        try { packed = Convert.FromBase64String(b64); }
        catch (FormatException) { throw new FormatException(why); }
        if (packed.Length < 2 || packed[0] != 0x1f || packed[1] != 0x8b) throw new FormatException(why);
        string text;
        try
        {
            using var input = new MemoryStream(packed);
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(gz, Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (InvalidDataException) { throw new FormatException(why); }
        JsonNode? node;
        try { node = JsonNode.Parse(text); }
        catch (JsonException) { throw new FormatException(why); }
        if (node is not JsonObject obj) throw new FormatException(why);
        // Read as written when the id holds {"query": {...}} rather than the query itself.
        if (obj["query"] is JsonObject inner)
        {
            obj.Remove("query");
            return inner;
        }
        return obj;
    }

    /// <summary>What a search's id says it looks for: "Ring, rare, 3 stat filters" ...
    /// CLAUDE-CHOICE(default-name): the name, type or category, the rarity and how many stat filters; with none of them "search " and the last 8
    /// characters of its id (every long id starts with the same "H4sIAAAA...", so its first characters tell nothing apart).</summary>
    public string DefaultName(string searchId)
    {
        JsonObject q;
        try { q = DecodeQuery(searchId); }
        catch (FormatException) { return "search " + IdTail(searchId); }
        var parts = NameParts(q, itemLevel: false);
        return parts.Count > 0 ? string.Join(", ", parts) : "search " + IdTail(searchId);
    }

    /// <summary>
    /// A monitor's settings in short, for its row in the list - Dillon 12-06 06:50: "they need to show what the settings are as well, like what you
    /// actually set on the actual price monitors for us to be able to tell what exactly it is."
    /// CLAUDE-CHOICE(monitor-row-settings): the name / base / category, the rarity, the item level, how many stat filters and the sellers; the whole list of
    /// filters with their values is in the monitor's detail (SearchText).
    /// </summary>
    public string ShortSettings(string searchId)
    {
        JsonObject q;
        try { q = DecodeQuery(searchId); }
        catch (FormatException) { return "the search id cannot be read"; }
        var parts = NameParts(q, itemLevel: true);
        if (parts.Count == 0) parts.Add("any item");
        // T79: every monitor's run asks sellers "any", whatever the search id has (QueryOf).
        parts.Add("sellers: " + AnySellersText);
        return string.Join(", ", parts);
    }

    /// <summary>
    /// The sellers every monitor's search asks for, the site's status option "any" (instant buyout and in person, online or offline) - T79, Dillon 12-07
    /// 17:3x UTC: "I would honestly allow offline people too" / "for monitors ... if it ever set to in person or online, it just gets set to in person,
    /// online, or offline." A search that asks online sellers only loses an in-person listing while its seller is offline, and the monitor counted it
    /// gone (T78: his wand and ring, 12-07).
    /// </summary>
    public const string AnySellers = "any";

    /// <summary>The monitor's sellers in short, for its row and the "Searches for" box.</summary>
    public const string AnySellersText = "any - in person or instant buyout, online or offline";

    /// <summary>
    /// The query a monitor's run sends: its search id's query (DecodeQuery) with the sellers set to "any" (AskAnySellers).
    /// CLAUDE-CHOICE(monitor-any-at-send): the sellers are set where each run builds its query, not in monitors.json or the search id | IMPLIES: his 7
    /// monitors ask "any" from their next run with no edit of his config; the search id he added (and its "Open search" on the site) keeps the sellers
    /// it had; one search and the same fetches a run, as before.
    /// </summary>
    public static JsonObject QueryOf(string searchId)
    {
        var q = DecodeQuery(searchId);
        AskAnySellers(q);
        return q;
    }

    /// <summary>Sets a query's sellers to "any": the query itself, or the "query" inside a request body ({"query": {...}, "sort": ...}).</summary>
    public static void AskAnySellers(JsonObject query)
    {
        var q = query["query"] as JsonObject ?? query;
        q["status"] = new JsonObject { ["option"] = AnySellers };
    }

    /// <summary>
    /// T80: a listing a run leaves out - in person, its seller offline, and listed more than days ago (its indexed time; the site gives no "last online").
    /// Instant buyout listings and online sellers' listings are always kept; so is one whose online state or kind was not recorded (before T80).
    /// </summary>
    public static bool LeftOutOffline(MonitorListing l, DateTime time, int days) =>
        l.InPerson == true && l.SellerOnline == false && l.Indexed is { } at && time - at > TimeSpan.FromDays(Math.Max(1, days));

    /// <summary>
    /// T80: an in-person listing. CLAUDE-CHOICE(monitor-in-person-by-whisper), made stricter in the fix pass (F3): in person only when it has no
    /// hideout token, no gold fee (an instant buyout listing carries one, listing.fee) and the site's whisper (its text or its token); a monitor's
    /// fetch is signed out, so no listing it reads has a hideout token | IMPLIES: a listing with a fee, or with no whisper, is kept as instant buyout;
    /// whether a signed-out fetch carries the fee or a whisper is NOT verified (HYPOTHESIS) - no trade request was made to check it - so if it carries
    /// neither, nothing is ever left out.
    /// </summary>
    public static bool IsInPerson(Listing l) => l.HideoutToken.Length == 0 && l.Fee is not > 0 && (l.Whisper.Length > 0 || l.WhisperToken.Length > 0);

    /// <summary>The "Searches for" box's line for the monitor's left-out listings (T80).</summary>
    public static string LeftOutText(int days) => $"Leaves out: in person, seller offline, listed over {days} days ago";

    /// <summary>The monitor's first run that asked sellers "any" (T79): the run before asked otherwise (written before T79), this one "any".</summary>
    public static bool IsAnyBaseline(MonitorRecord before, MonitorRecord now) => now.Sellers == AnySellers && before.Sellers != AnySellers;

    List<string> NameParts(JsonObject q, bool itemLevel)
    {
        static JsonNode? At(JsonNode? n, params string[] keys)
        {
            foreach (var k in keys) n = n is JsonObject o ? o[k] : null;
            return n;
        }
        static string Str(JsonNode? n) =>
            n is JsonValue v && v.TryGetValue<string>(out var s) ? s
            : n is JsonObject o && o["option"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : "";
        var parts = new List<string>();
        var named = Str(q["name"]);
        var type = Str(q["type"]);
        var category = Str(At(q, "filters", "type_filters", "filters", "category", "option"));
        var categoryText = e.CategoryOptions.FirstOrDefault(o => o.Id == category).Text;
        var what = named.Length > 0 ? named : type.Length > 0 ? type : !string.IsNullOrEmpty(categoryText) ? categoryText : category;
        if (what.Length > 0) parts.Add(what);
        var rarity = Str(At(q, "filters", "type_filters", "filters", "rarity", "option"));
        if (rarity.Length > 0 && rarity != "any") parts.Add(rarity);
        if (itemLevel && At(q, "filters", "type_filters", "filters", "ilvl") is JsonObject ilvl)
        {
            static string? N(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? Num(d) : null;
            var (min, max) = (N(ilvl["min"]), N(ilvl["max"]));
            if (min != null || max != null)
                parts.Add(min != null && max != null ? $"item level {min} to {max}" : min != null ? $"item level {min}+" : $"item level at most {max}");
        }
        var stats = 0;
        if (q["stats"] is JsonArray groups)
            foreach (var g in groups)
                if (At(g, "filters") is JsonArray filters)
                    stats += filters.Count(f => !(At(f, "disabled") is JsonValue d && d.TryGetValue<bool>(out var off) && off));
        if (stats > 0) parts.Add($"{stats} stat filter{(stats == 1 ? "" : "s")}");
        return parts;
    }

    static string IdTail(string id) => id.Length > 8 ? id[^8..] : id;

    /// <summary>
    /// The monitor's data file: data/monitor/&lt;name&gt;-&lt;8 hex&gt;.jsonl.
    /// CLAUDE-CHOICE(monitor-file-name): its name made safe (letters and digits, at most 32) and 8 characters of a hash of its league and search id, so two
    /// monitors of one name never share a file and the command line, using the saved monitor's name, writes the same file as the app.
    /// </summary>
    public static string FileFor(MonitorSpec s)
    {
        var safe = new string(s.Name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
        safe = Dashes().Replace(safe, "-").Trim('-');
        if (safe.Length > 32) safe = safe[..32].TrimEnd('-');
        if (safe.Length == 0) safe = "search";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.League + "|" + s.SearchId)))[..8].ToLowerInvariant();
        return Paths.Data("monitor", $"{safe}-{hash}.jsonl");
    }

    /// <summary>
    /// A new monitor from a trade link or a search id; null (and why) when it is neither or its id cannot be read. A search already monitored is
    /// returned as it is.
    /// CLAUDE-CHOICE(add-existing-restarts): adding a search already in the list starts it again if it was stopped, rather than adding it twice.
    /// start false (the app's check runs, TestMode): added and saved, but its timer is never started - neither a new one's nor a stopped one's.
    /// </summary>
    public MonitorRun? Add(string linkOrId, string name, int minutes, out string why, bool start = true, int offlineDays = MonitorSpec.DefaultOfflineDays)
    {
        if (ParseSearch(linkOrId) is not { } s)
        {
            why = "That is not a trade search link (it looks like .../trade2/search/poe2/<league>/<id>) or a search id.";
            return null;
        }
        try { DecodeQuery(s.Id); }
        catch (FormatException ex)
        {
            why = "Not added: " + ex.Message + ".";
            return null;
        }
        why = "";
        if (_runs.FirstOrDefault(r => r.Spec.SearchId == s.Id && r.Spec.League == s.League) is { } had)
        {
            if (start) Start(had);
            return had;
        }
        var run = new MonitorRun
        {
            Spec = new MonitorSpec { Name = name.Length > 0 ? name : DefaultName(s.Id), League = s.League, SearchId = s.Id, IntervalMinutes = Math.Max(1, minutes),
                OfflineDays = Math.Max(1, offlineDays) },
        };
        _runs.Add(run);
        Save();
        Log.Info($"Price monitor added: {run.Spec.Name}, every {run.Spec.IntervalMinutes} minutes ({run.Spec.League}, {run.Spec.SearchId})");
        if (start) Start(run);
        return run;
    }

    /// <summary>For the command line: the saved monitor of this search's spec when there is one (so it writes the same data file), else a new spec with
    /// the default name. Nothing is saved and nothing starts.</summary>
    public MonitorRun? ForCommandLine(string linkOrId, out string why)
    {
        if (ParseSearch(linkOrId) is not { } s)
        {
            why = "not a trade search link or a search id";
            return null;
        }
        try { DecodeQuery(s.Id); }
        catch (FormatException ex)
        {
            why = ex.Message;
            return null;
        }
        why = "";
        var saved = _runs.FirstOrDefault(r => r.Spec.SearchId == s.Id && r.Spec.League == s.League)?.Spec;
        return new MonitorRun
        {
            Spec = new MonitorSpec { Name = saved?.Name ?? DefaultName(s.Id), League = s.League, SearchId = s.Id, IntervalMinutes = saved?.IntervalMinutes ?? 30, On = false },
        };
    }

    /// <summary>
    /// Takes a monitor away and stops it.
    /// CLAUDE-CHOICE(remove-keeps-data): its data file stays in data/monitor (rules card 11x, no blanket wipes); adding the same search again with the same
    /// name carries on in it.
    /// </summary>
    public void Remove(MonitorRun run)
    {
        Halt(run);
        _runs.Remove(run);
        Save();
        Log.Info($"Price monitor removed: {run.Spec.Name} (its data file stays: {FileFor(run.Spec)})");
        Changed?.Invoke(run);
    }

    public void Start(MonitorRun run)
    {
        if (run.Cts != null) return;
        run.Spec.On = true;
        Save();
        run.RoomWait = null; // a wait left from a Run now while it was off is not its timer's: it starts by its interval
        run.Cts = new CancellationTokenSource();
        // Dillon 12-06 06:50: "once you create a new like monitor ... the monitor doesn't let you click for a couple seconds". The timer and its runs go
        // on the thread pool, so no part of a run (its record read, the guard's waits and file writes, the parsing, the comparison) is on the window's
        // thread; the window takes Changed and Progressed through its Dispatcher.
        var token = run.Cts.Token;
        _ = Task.Run(() => LoopAsync(run, token));
        Changed?.Invoke(run);
    }

    /// <summary>
    /// T80 (fix pass F6), his "maybe make it a configurable thing for the monitor": a monitor's offline days changed on its side of the page, saved in
    /// monitors.json at once (the next run leaves out by them); its runs go on as they were.
    /// </summary>
    public void SetOfflineDays(MonitorRun run, int days)
    {
        if (days < 1 || run.Spec.OfflineDays == days) return;
        run.Spec.OfflineDays = days;
        Save();
        Log.Info($"Price monitor {run.Spec.Name}: leaves out offline sellers' in-person listings older than {days} days now");
        Changed?.Invoke(run);
    }

    public void Stop(MonitorRun run)
    {
        run.Spec.On = false;
        Save();
        Halt(run);
        Changed?.Invoke(run);
    }

    static void Halt(MonitorRun run)
    {
        run.Cts?.Cancel();
        run.Cts = null;
        run.RoomWait = null;
    }

    /// <summary>
    /// CLAUDE-CHOICE(when-they-run): monitors run only while the app is open; one that is on starts again with the app, and its first run comes when its
    /// interval has passed since its last recorded run.
    /// </summary>
    public void StartSaved()
    {
        foreach (var r in _runs.Where(r => r.Spec.On)) Start(r);
    }

    /// <summary>The window closing: every timer stops; each monitor's on or off stays as saved, so it starts again with the app.</summary>
    public void StopAll()
    {
        foreach (var r in _runs) Halt(r);
    }

    /// <summary>
    /// The monitor's last two recorded runs (the latest changes) and the summary of every run, read from its data file once (off the window's thread).
    /// CLAUDE-CHOICE(latest-recomputed): after a restart, the latest changes are worked again from the last two recorded runs (the comparison uses only
    /// what the file holds, so it comes out as it did): the records are folded into the memory in order, the run before the latest is compared with the
    /// latest using the memory as it stood before the latest, and then the latest is folded in.
    /// </summary>
    public async Task LoadHistoryAsync(MonitorRun run, CancellationToken ct = default)
    {
        if (run.HistoryLoaded) return;
        var path = FileFor(run.Spec);
        var keep = SoldKept;
        var ((latest, comparison, summary, memory, history, bad), sold) = await Task.Run(() => (ReadHistory(path, RateNow), RecentSoldOrNone(run, path, keep)), ct);
        if (run.HistoryLoaded) return;
        if (bad > 0) Log.Warn($"Price monitor {run.Spec.Name}: {bad} lines of {path} could not be read and were skipped.");
        run.Memory = memory;
        run.History = history;
        run.Publish(latest, comparison, summary, sold);
        run.HistoryLoaded = true;
    }

    /// <summary>
    /// How many of the latest sold listings a monitor keeps for the page (MonitorRun.RecentSold) - the page sets it to the cards it shows.
    /// </summary>
    public int SoldKept { get; init; } = 24;

    /// <summary>
    /// The sold cards' read, never failing the history's: a file deleted or cut between ReadHistory's open and this one (or any other failure) gives no
    /// cards and one warning; the history and the runs go on, and the cards fill again from the next sale.
    /// </summary>
    static IReadOnlyList<MonitorSold> RecentSoldOrNone(MonitorRun run, string path, int keep)
    {
        try { return ReadRecentSold(path, keep); }
        catch (Exception ex)
        {
            Log.Warn($"Price monitor {run.Spec.Name}: its latest sold listings were not read from {path} ({ex.GetType().Name}: {ex.Message}); the cards start empty.");
            return [];
        }
    }

    /// <summary>
    /// Claude's check of the sold cards (the page calls it in check runs only, POE2PT_MONITOR_SOLD_CHECK): the file's records folded through WithRun from
    /// none, in the file's order, as a running monitor builds its cards run by run - once with no cap and once capped at keep - against ReadRecentSold's
    /// read from the end. The uncapped fold's first keep must be the read's cards, in the same order; the capped fold must be the read's first cards
    /// (it can hold fewer: a sale that came back after an older one dropped off the cap is not refilled - monitor-sold-cards-kept). One line, for the log.
    /// </summary>
    public static string CheckRecentSold(string path, int keep)
    {
        if (!File.Exists(path)) return $"no file at {path}";
        var read = ReadRecentSold(path, keep);
        IReadOnlyList<MonitorSold> capped = [], all = [];
        int runs = 0, gone = 0, backs = 0;
        bool crlf;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var head = new byte[Math.Min(stream.Length, 1 << 20)];
            stream.ReadExactly(head);
            crlf = head.AsSpan().IndexOf("\r\n"u8) >= 0;
            stream.Position = 0;
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0) continue;
                MonitorRecordHead? h;
                try { h = JsonSerializer.Deserialize<MonitorRecordHead>(line, Json); }
                catch (JsonException) { continue; }
                if (h is null) continue;
                runs++;
                gone += h.Compared?.GoneListings.Count ?? 0;
                backs += h.Compared?.BackAfterGone.Count ?? 0;
                var r = new MonitorRecord { Time = h.Time, Total = h.Total, Returned = h.Returned, Compared = h.Compared };
                capped = WithRun(capped, r, keep);
                all = WithRun(all, r, int.MaxValue);
            }
        }
        static string Id(MonitorSold s) => $"{s.GoneAt:O}|{s.LastSeenAt:O}|{s.Meaning}|{s.Listing.Id}|{Key(s.Listing)}";
        var exact = all.Take(keep).Select(Id).SequenceEqual(read.Select(Id));
        var prefix = capped.Select(Id).SequenceEqual(read.Take(capped.Count).Select(Id));
        return $"{runs} runs ({(crlf ? "CRLF" : "LF")} lines), {gone} gone, {backs} came back after counted gone; read from the end: {read.Count} cards (keep {keep}); " +
               $"folded from none without a cap: {all.Count}, its first {Math.Min(keep, all.Count)} {(exact ? "SAME" : "DIFFERENT")} as the read (cards and order); " +
               $"folded with the cap: {capped.Count}, {(prefix ? "SAME" : "DIFFERENT")} as the read's first {capped.Count}" +
               $"{(read.Count > 0 ? $"; newest gone by {read[0].GoneAt:O}, oldest shown {read[^1].GoneAt:O}" : "")}";
    }

    /// <summary>
    /// The listings a run counted gone (its record's Compared.GoneListings, in the run's own order: cheapest first), each with the run's time, the run
    /// before's time and what "gone" means for the run.
    /// </summary>
    static IEnumerable<MonitorSold> SoldIn(MonitorRecord r) =>
        r.Compared is { } c ? c.GoneListings.Select(l => new MonitorSold(l, r.Time, c.PreviousTime, GoneMeaning(r))) : [];

    /// <summary>
    /// The sold listings after one more run: its gone listings in front, and for each listing it found back after an earlier run counted it gone (a
    /// false sale, the summary's gone-then-back) the newest card of that listing (lines and seller) taken out; at most keep.
    /// </summary>
    internal static IReadOnlyList<MonitorSold> WithRun(IReadOnlyList<MonitorSold> had, MonitorRecord r, int keep)
    {
        if (r.Compared is not { } c) return had;
        var older = had.ToList();
        foreach (var back in c.BackAfterGone)
        {
            var key = Key(back);
            var at = older.FindIndex(s => Key(s.Listing) == key);
            if (at >= 0) older.RemoveAt(at);
        }
        return SoldIn(r).Concat(older).Take(Math.Max(0, keep)).ToList();
    }

    /// <summary>What the sold cards read of a run's line: its time, how many the site listed and returned (GoneMeaning), and its counts; the listings,
    /// the bulk of the line, are passed over by the reader without being built.</summary>
    sealed class MonitorRecordHead
    {
        public DateTime Time { get; set; }
        public int Total { get; set; }
        public int Returned { get; set; }
        public MonitorCounts? Compared { get; set; }
    }

    /// <summary>
    /// The latest sold listings, newest first, read from the end of the data file - his 12-07 01:34 UTC "keeping them there basically as long as it's
    /// running" across a restart. The runs are read newest first and the read stops once keep are found (or the file's start), so a long history costs
    /// no more than the runs that fill the cards. A listing a later run found back after it was counted gone is no sale (as the summary counts it,
    /// gone-then-back): each back cancels the newest earlier gone of the same lines and seller.
    /// </summary>
    internal static IReadOnlyList<MonitorSold> ReadRecentSold(string path, int keep)
    {
        var sold = new List<MonitorSold>();
        if (keep <= 0 || !File.Exists(path)) return sold;
        var backs = new Dictionary<string, int>();
        foreach (var line in LinesFromEnd(path))
        {
            if (line.Length == 0) continue;
            MonitorRecordHead? head;
            try { head = JsonSerializer.Deserialize<MonitorRecordHead>(line, Json); }
            catch (JsonException) { continue; } // ReadHistory counts and logs the lines it cannot read
            if (head?.Compared is not { } c) continue;
            var r = new MonitorRecord { Time = head.Time, Total = head.Total, Returned = head.Returned, Compared = c };
            foreach (var s in SoldIn(r))
            {
                var key = Key(s.Listing);
                if (backs.TryGetValue(key, out var n) && n > 0)
                {
                    backs[key] = n - 1;
                    continue;
                }
                sold.Add(s);
                if (sold.Count >= keep) return sold;
            }
            // This run's backs answer gones of the runs before it, read next.
            foreach (var b in c.BackAfterGone) backs[Key(b)] = backs.GetValueOrDefault(Key(b)) + 1;
        }
        return sold;
    }

    /// <summary>
    /// A file's lines from the last to the first (UTF-8, "\n" or "\r\n"), read in blocks from its end - only as far back as the caller reads. The file is
    /// opened as ReadHistory opens it (a run may append meanwhile: what was there when it opened is read).
    /// </summary>
    static IEnumerable<string> LinesFromEnd(string path)
    {
        const int block = 256 * 1024;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var pos = stream.Length;
        var carry = Array.Empty<byte>(); // the start of the line read last, whose beginning lies in the blocks still to read
        var buffer = new byte[block];
        while (pos > 0)
        {
            var size = (int)Math.Min(block, pos);
            pos -= size;
            stream.Position = pos;
            stream.ReadExactly(buffer, 0, size);
            var data = new byte[size + carry.Length];
            Buffer.BlockCopy(buffer, 0, data, 0, size);
            Buffer.BlockCopy(carry, 0, data, size, carry.Length);
            var end = data.Length;
            for (var i = data.Length - 1; i >= 0; i--)
            {
                if (data[i] != (byte)'\n') continue;
                yield return Line(data, i + 1, end);
                end = i;
            }
            carry = data[..end];
        }
        if (carry.Length > 0) yield return Line(carry, 0, carry.Length);

        static string Line(byte[] data, int start, int end)
        {
            if (end > start && data[end - 1] == (byte)'\r') end--;
            // The file's byte order mark, if it has one, on its first line.
            if (start == 0 && end - start >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) start = 3;
            return Encoding.UTF8.GetString(data, start, end - start);
        }
    }

    /// <summary>An amount of a currency in exalts at the engine's current rates (MonitorRates' fallback); null with no rate.</summary>
    double? RateNow(string currency, double amount) => e.ToExalted(new Price(amount, currency, ""));

    /// <summary>The one set of rates a run's prices are shown at (one-set-of-rates).</summary>
    public MonitorRates RatesOf(MonitorRecord run) => new(run, RateNow);

    /// <summary>
    /// The data file read once: the latest run and its comparison, the summary, the memory and - with tracks (the app's read; false only for the
    /// check's timing of the read as it was before, CheckHistoryFile) - every listing's history (MonitorHistory: each run compared with the run before,
    /// with the memory as it stood after that run, as the run itself compared them; monitor-history-from-runs).
    /// </summary>
    static (MonitorRecord? Latest, MonitorComparison? Comparison, MonitorSummary Summary, MonitorMemory Memory, MonitorHistory History, int Bad) ReadHistory(
        string path, Func<string, double, double?>? rateNow, bool tracks = true)
    {
        if (!File.Exists(path)) return (null, null, new MonitorSummary(), new MonitorMemory(), new MonitorHistory(), 0);
        return ReadHistoryLines(FileLines(path), rateNow, tracks);
    }

    /// <summary>A data file's lines, opened as a run may append meanwhile (what was there when it opened is read).</summary>
    static IEnumerable<string> FileLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line) yield return line;
    }

    /// <summary>ReadHistory over given lines (the file's, or the first of them for CheckLiveFold).</summary>
    static (MonitorRecord? Latest, MonitorComparison? Comparison, MonitorSummary Summary, MonitorMemory Memory, MonitorHistory History, int Bad) ReadHistoryLines(
        IEnumerable<string> lines, Func<string, double, double?>? rateNow, bool tracks = true)
    {
        MonitorRecord? previous = null, latest = null;
        MonitorComparison? comparison = null;
        var summary = new MonitorSummary();
        var memory = new MonitorMemory();
        var history = new MonitorHistory();
        var bad = 0;
        {
            foreach (var line in lines)
            {
                if (line.Length == 0) continue;
                MonitorRecord? r;
                try { r = JsonSerializer.Deserialize<MonitorRecord>(line, Json); }
                catch (JsonException) { bad++; continue; }
                if (r is null) continue;
                // The latest is held back from the memory until it has been compared.
                if (latest != null) memory.Fold(latest);
                previous = latest;
                latest = r;
                summary.Add(r);
                if (!tracks) continue;
                comparison = previous != null ? Compare(previous, r, memory, rateNow) : null;
                history.Apply(r, comparison);
            }
        }
        if (!tracks) comparison = previous != null && latest != null ? Compare(previous, latest, memory, rateNow) : null;
        if (latest != null) memory.Fold(latest);
        return (latest, comparison, summary, memory, history, bad);
    }

    /// <summary>
    /// Claude's check of the running monitor's path (the page calls it in check runs only, POE2PT_MONITOR_LIVE_CHECK): the file's runs but the last read
    /// as the app reads them, then the last run added as RunOnceAsync adds a run - its listings taken as the run's fetch answers (T52: every returned
    /// listing is read) and built by the run's own RunListings (one whose id the monitor holds, the last run's or a sighting within the back window,
    /// keeps that copy's first-seen time; any other is first seen at the run's time), its counts left out, compared with the latest run using the
    /// memory, the memory folded, the history applied - against the history read from the whole file:
    /// every track (first seen, every step, last seen, last id, last price, gone), the trend and the comparison's counts, each SAME or DIFFERENT. Lines
    /// for the log; a track's line names its seller (the check runs on the fixture's made-up sellers).
    /// </summary>
    public static List<string> CheckLiveFold(string path, Func<string, double, double?>? rateNow) =>
        CheckLiveFold(FileLines(path).Where(l => l.Length > 0).ToList(), rateNow);

    /// <summary>CheckLiveFold over given runs' lines (a file's, or its first few - CheckRereadAsync's run 2).</summary>
    static List<string> CheckLiveFold(List<string> lines, Func<string, double, double?>? rateNow)
    {
        if (lines.Count < 2) return [$"{lines.Count} runs in the file: two are needed"];
        var whole = ReadHistoryLines(lines, rateNow);
        var part = ReadHistoryLines(lines.Take(lines.Count - 1), rateNow);
        var record = JsonSerializer.Deserialize<MonitorRecord>(lines[^1], Json)!;
        record.Compared = null;
        // RunOnceAsync's steps, in its order: what the monitor holds, the run's listings from its fetch answers (here the record's own listings, every
        // one read - T52), compared, folded, applied.
        var known = KnownListings(part.Latest, part.Memory, record.Time);
        var answers = record.Listings.Where(l => l.Id.Length > 0).GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
        record.Listings = RunListings(record.Listings.Select(l => l.Id).ToList(), answers, known, record.Time, k => k, out _, out _);
        var comparison = part.Latest is { } before ? Compare(before, record, part.Memory, rateNow) : null;
        record.Compared = comparison?.ToCounts();
        part.Memory.Fold(record);
        part.History.Apply(record, comparison);

        var outLines = new List<string>();
        static string Step(MonitorStep s) => $"{s.Time:O} {s.Amount} {s.Currency} {s.Ex} {s.Id} {s.SameId} {s.Kind}";
        static string Whole(MonitorTrack t) => $"{t.FirstSeen:O} | {string.Join(" ; ", t.Steps.Select(Step))} | {t.LastSeen:O} {t.LastId} {t.LastAmount} {t.LastCurrency} {t.GoneAt:O}";
        var live = part.History.Tracks().GroupBy(t => t.Identity).ToDictionary(g => g.Key, g => g.Select(Whole).Order(StringComparer.Ordinal).ToList());
        var read = whole.History.Tracks().GroupBy(t => t.Identity).ToDictionary(g => g.Key, g => g.Select(Whole).Order(StringComparer.Ordinal).ToList());
        int same = 0, different = 0;
        foreach (var id in live.Keys.Union(read.Keys).Order(StringComparer.Ordinal))
        {
            var a = live.GetValueOrDefault(id) ?? [];
            var b = read.GetValueOrDefault(id) ?? [];
            var ok = a.SequenceEqual(b);
            if (ok) same++;
            else different++;
            var seller = id[(id.LastIndexOf("\n@", StringComparison.Ordinal) + 2)..id.LastIndexOf("\n#", StringComparison.Ordinal)];
            outLines.Add($"track of {seller}: {a.Count} live / {b.Count} read, {(a.Count > 0 ? a[0].Split(" | ")[1].Split(" ; ").Length : 0)} prices - {(ok ? "SAME" : "DIFFERENT")}" +
                         (ok ? "" : $"  live [{string.Join(" || ", a)}]  read [{string.Join(" || ", b)}]"));
        }
        var (tl, tr) = (part.History.Trend(), whole.History.Trend());
        var trendOk = tl == tr;
        outLines.Add($"trend: live {tl}  |  read {tr}  ->  {(trendOk ? "SAME" : "DIFFERENT")}");
        string Counts(MonitorComparison? c) => c is null ? "none" : $"{c.Count(MonitorComparison.Gone)} gone, {c.Count(MonitorComparison.Dropped)} dropped, " +
            $"{c.Count(MonitorComparison.Raised)} raised, {c.Count(MonitorComparison.New)} new, {c.Count(MonitorComparison.Stayed)} stayed, kept id {c.KeptId} of {c.Matched}";
        var countsOk = Counts(comparison) == Counts(whole.Comparison);
        outLines.Add($"the last run's comparison: live {Counts(comparison)}  |  read {Counts(whole.Comparison)}  ->  {(countsOk ? "SAME" : "DIFFERENT")}");
        outLines.Add($"done: {lines.Count - 1} runs read, run {lines.Count} added as a run adds it; tracks {same} SAME, {different} DIFFERENT; trend {(trendOk ? "SAME" : "DIFFERENT")}; " +
                     $"counts {(countsOk ? "SAME" : "DIFFERENT")}");
        return outLines;
    }

    /// <summary>
    /// Claude's check of T52 (the page calls it in check runs only, POE2PT_MONITOR_REREAD_CHECK): a made-up monitor of 12 listings (made-up sellers,
    /// divine prices) run five times through RunOnceAsync's whole path, the trade site's search and fetch answered by stand-ins (CheckSearch /
    /// CheckFetch) - no request. Run 1 reads all 12. Run 2: listing 01 repriced 600 -> 500 and listing 02 350 -> 650, both keeping their ids - read,
    /// "dropped" / "raised" with the same id, 01's first-seen time kept and its history one track of two prices. Run 3: the site leaves listing 03 out
    /// and the second fetch fails - those three taken as last read (Held 3), the run recorded. Run 3b: listing 12 relisted under a new id in the part
    /// the fetching never reads (the second fetch fails again) - not seen, no gone, no sale. Run 4: the first fetch fails - no record. Then the
    /// file's live-path check (CheckLiveFold) and the counts line's old and new texts. Each line SAME or DIFFERENT; the data file is written in the
    /// check's data folder under a name of its own (nothing deleted). Repriced: listing 01's track, for the page's pill word.
    /// </summary>
    public static async Task<(List<string> Lines, MonitorTrack? Repriced, int Same, int Different)> CheckRereadAsync(Engine e, Func<string, double, double?>? rateNow)
    {
        var lines = new List<string>();
        int same = 0, different = 0;
        // Its monitor file goes to Paths.Data: only in a check run's own data folder, never his.
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 })
            return (["not run: POE2PT_DATA is not set, and the check writes a monitor file in the data folder (set it to a copy)"], null, 0, 0);
        void Say(string what, bool ok, string app, string expected)
        {
            if (ok) same++;
            else different++;
            lines.Add($"{what}: app {app}  |  expected {expected}  ->  {(ok ? "SAME" : "DIFFERENT")}");
        }
        var ids = Enumerable.Range(1, 12).Select(i => $"t52-check-{i:00}").ToList();
        var prices = ids.Select((id, i) => (id, Price: 300.0 + 50 * i)).ToDictionary(x => x.id, x => x.Price);
        prices[ids[0]] = 600;
        var searchIds = ids.ToList();
        var leftOut = new HashSet<string>();
        var failFrom = int.MaxValue;
        var call = 0;
        var asked = new List<int>();
        Listing Answer(string id)
        {
            var i = int.Parse(id[^2..], CultureInfo.InvariantCulture);
            var json = new JsonObject
            {
                ["id"] = id,
                ["listing"] = new JsonObject
                {
                    ["indexed"] = "2026-12-07T15:31:00Z",
                    ["account"] = new JsonObject { ["name"] = $"CheckSeller{i:00}#90{i:00}" },
                    ["price"] = new JsonObject { ["type"] = "~price", ["amount"] = prices[id], ["currency"] = "divine" },
                },
                ["item"] = new JsonObject
                {
                    ["baseType"] = "Dueling Wand", ["typeLine"] = "Dueling Wand", ["name"] = $"Check Bane {i}", ["ilvl"] = 80, ["frameType"] = 2,
                    ["explicitMods"] = new JsonArray($"+{20 + i}% to Cold Resistance", $"Adds {i} to {i + 9} Cold Damage to Attacks"),
                },
            };
            return Listing.Parse(JsonDocument.Parse(json.ToJsonString()).RootElement)!;
        }
        var service = new MonitorService(e)
        {
            SaveChanges = false,
            CheckSearch = (_, _, _) => Task.FromResult(new SearchResult("t52-check", searchIds.Count, [.. searchIds])),
            CheckFetch = (_, chunk, _) =>
            {
                lock (asked) asked.Add(chunk.Count);
                if (call++ >= failFrom) throw new TradeException("trade fetch: HTTP 503 (the check's stand-in)");
                return Task.FromResult(chunk.Where(id => !leftOut.Contains(id)).Select(Answer).ToList());
            },
        };
        var activities = new List<string>();
        service.Progressed += r =>
        {
            if (r.Activity is { } a) lock (activities) activities.Add(a);
        };
        var query = """{"query":{"status":{"option":"online"},"type":"Dueling Wand","stats":[{"type":"and","filters":[]}]}}""";
        string searchId;
        using (var packed = new MemoryStream())
        {
            using (var gz = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(Encoding.UTF8.GetBytes(query));
            searchId = Convert.ToBase64String(packed.ToArray()).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }
        var run = new MonitorRun
        {
            Spec = new MonitorSpec { Name = $"T52 reread check {DateTime.UtcNow:yyyyMMdd-HHmmss}", League = "Standard", SearchId = searchId, IntervalMinutes = 30, On = false },
        };
        var path = FileFor(run.Spec);
        lines.Add($"the check's monitor file: {Path.GetFileName(path)} (the check's data folder)");
        static string Ids(IEnumerable<MonitorListing> ls, Func<MonitorListing, string> f) => string.Join(",", ls.Select(f));
        string FirstSeenAll(MonitorRecord r, DateTime t) => r.Listings.All(l => l.FirstSeen == t) ? "all at run 1" : "not all at run 1";
        MonitorListing? Of(MonitorRecord r, int i) => r.Listings.FirstOrDefault(l => l.Id == ids[i]);

        // Run 1: all 12 read.
        var r1 = await service.RunOnceAsync(run);
        if (r1 is null)
        {
            Say("run 1", false, run.RoomWait is { } w ? $"no run: waiting for room until {w.AtUtc:O}" : $"no run: {run.LastError}", "a record");
            return (lines, null, same, different);
        }
        Say("run 1 read", r1.Fetched == 12 && r1.Held == 0 && r1.Listings.Count == 12, $"{r1.Fetched} fetched, held {r1.Held}, {r1.Listings.Count} listings", "12 fetched, held 0, 12 listings");
        Say("run 1 fetches", string.Join(",", asked) == "10,2", string.Join(",", asked), "10,2 (two fetches of 10 and 2 ids)");
        List<string> acts;
        lock (activities) acts = [.. activities];
        var readLines = acts.Where(a => a.StartsWith("reading the listings: ", StringComparison.Ordinal)).ToList();
        Say("run 1 progress lines", readLines.Count == 2 && readLines[0].StartsWith("reading the listings: 0 of 12", StringComparison.Ordinal)
                && readLines[1].StartsWith("reading the listings: 10 of 12", StringComparison.Ordinal) && !acts.Any(a => a.Contains("already known", StringComparison.Ordinal)),
            string.Join(" / ", readLines), "\"reading the listings: 0 of 12 ...\" / \"reading the listings: 10 of 12 ...\", no \"already known\"");
        Say("room asked after run 1", RoomFetches(r1) == 2, $"{RoomFetches(r1)} fetches", "2 fetches (12 returned, 10 to a fetch, rounded up)");

        // Run 2: two listings repriced on their own ids.
        asked.Clear();
        prices[ids[0]] = 500;
        prices[ids[1]] = 650;
        var r2 = await service.RunOnceAsync(run);
        if (r2 is null)
        {
            Say("run 2", false, $"no run: {run.LastError}", "a record");
            return (lines, null, same, different);
        }
        var c2 = run.State.Comparison;
        var a2 = Of(r2, 0);
        Say("run 2 read", r2.Fetched == 12 && r2.Held == 0 && string.Join(",", asked) == "10,2", $"{r2.Fetched} fetched, held {r2.Held}, fetches {string.Join(",", asked)}", "12 fetched, held 0, fetches 10,2");
        Say("run 2 listing 01's price", a2?.Amount == 500 && a2.Id == ids[0], $"{a2?.PriceText} (id {a2?.Id})", $"500 divine (id {ids[0]})");
        Say("run 2 listing 01's first seen", a2?.FirstSeen == r1.Time, $"{a2?.FirstSeen:O}", $"{r1.Time:O} (run 1)");
        Say("run 2 first seen of the rest", r2.Listings.All(l => l.FirstSeen == r1.Time), FirstSeenAll(r2, r1.Time), "all at run 1");
        var ch1 = c2?.Changes.FirstOrDefault(x => x.Now?.Id == ids[0]);
        var ch2 = c2?.Changes.FirstOrDefault(x => x.Now?.Id == ids[1]);
        Say("run 2 listing 01's change", ch1 is { Kind: MonitorComparison.Dropped, SameId: true, Back: false }, $"{ch1?.Kind}, same id {ch1?.SameId}", "dropped, same id True");
        Say("run 2 listing 02's change", ch2 is { Kind: MonitorComparison.Raised, SameId: true }, $"{ch2?.Kind}, same id {ch2?.SameId}", "raised, same id True");
        Say("run 2 counts", c2 is not null && c2.Count(MonitorComparison.Stayed) == 10 && c2.Count(MonitorComparison.New) == 0 && c2.Count(MonitorComparison.Gone) == 0 && c2.KeptId == 12,
            c2 is null ? "none" : $"{c2.Count(MonitorComparison.Dropped)} dropped, {c2.Count(MonitorComparison.Raised)} raised, {c2.Count(MonitorComparison.Stayed)} stayed, {c2.Count(MonitorComparison.New)} new, {c2.Count(MonitorComparison.Gone)} gone, kept id {c2.KeptId} of {c2.Matched}",
            "1 dropped, 1 raised, 10 stayed, 0 new, 0 gone, kept id 12 of 12");
        var track = a2 is null ? null : run.History.Find(a2);
        Say("run 2 listing 01's history", track is not null && track.FirstSeen == r1.Time && track.Steps.Count == 2 && track.Steps[0].Amount == 600
                && track.Steps[1] is { Kind: MonitorComparison.Dropped, SameId: true, Amount: 500 } && track.LastId == ids[0],
            track is null ? "no track" : $"first seen {track.FirstSeen:O}, {string.Join(" -> ", track.Steps.Select(s => $"{s.Amount} {s.Kind}{(s.IsChange ? $" same id {s.SameId}" : "")}"))}, last id {track.LastId}",
            $"first seen {r1.Time:O}, 600 first -> 500 dropped same id True, last id {ids[0]}");
        Say("run 2 tracks", run.History.Counts().Tracks == 12, $"{run.History.Counts().Tracks} tracks", "12 tracks (no new track for a repriced listing)");

        // Run 3: the site leaves listing 03 out and the second fetch fails; listing 11 repriced on the site, never read.
        asked.Clear();
        leftOut.Add(ids[2]);
        prices[ids[10]] = 100;
        call = 0;
        failFrom = 1;
        var r3 = await service.RunOnceAsync(run);
        if (r3 is null)
        {
            Say("run 3", false, $"no run: {run.LastError}", "a record");
            return (lines, track, same, different);
        }
        var held3 = Ids(new[] { Of(r3, 2), Of(r3, 10), Of(r3, 11) }.OfType<MonitorListing>(), l => $"{l.Id[^2..]} {MonitorService.Num(l.Amount ?? 0)}");
        Say("run 3 read", r3.Fetched == 9 && r3.Held == 3 && r3.Listings.Count == 12, $"{r3.Fetched} fetched, held {r3.Held}, {r3.Listings.Count} listings", "9 fetched, held 3, 12 listings");
        Say("run 3 held listings as last read", held3 == $"03 {MonitorService.Num(prices[ids[2]])},11 {MonitorService.Num(Of(r2, 10)?.Amount ?? -1)},12 {MonitorService.Num(Of(r2, 11)?.Amount ?? -1)}"
                && r3.Listings.All(l => l.FirstSeen == r1.Time), $"{held3}; first seen {FirstSeenAll(r3, r1.Time)}",
            $"03 {MonitorService.Num(prices[ids[2]])},11 {MonitorService.Num(Of(r2, 10)?.Amount ?? -1)},12 {MonitorService.Num(Of(r2, 11)?.Amount ?? -1)} (run 2's prices); first seen all at run 1");
        var c3 = run.State.Comparison;
        Say("run 3 counts", c3 is not null && c3.Count(MonitorComparison.Stayed) == 12 && c3.Count(MonitorComparison.Gone) == 0,
            c3 is null ? "none" : $"{c3.Count(MonitorComparison.Stayed)} stayed, {c3.Count(MonitorComparison.Gone)} gone", "12 stayed, 0 gone");
        var counts3 = CountsLine(r3, c3);
        Say("run 3 counts line", counts3.Contains("12 returned, 9 fetched, 3 taken as last read (not read this run);", StringComparison.Ordinal) && !counts3.Contains("already known", StringComparison.Ordinal),
            counts3[..Math.Min(counts3.Length, 110)], "\"... 12 returned, 9 fetched, 3 taken as last read (not read this run); ...\", no \"already known\"");

        // Run 3b: listing 12 relisted under a new id, in the part the fetching never reads (the second fetch fails): not seen - no gone, no sale.
        asked.Clear();
        leftOut.Clear();
        call = 0;
        failFrom = 1;
        var relisted = "t52-check-r12";
        prices[relisted] = prices[ids[11]];
        searchIds = [.. ids.Take(11), relisted];
        var r3b = await service.RunOnceAsync(run);
        if (r3b is null)
        {
            Say("run 3b", false, $"no run: {run.LastError}", "a record");
            return (lines, track, same, different);
        }
        Say("run 3b read", r3b.Fetched == 10 && r3b.Held == 1 && r3b.Unread == 1 && r3b.Listings.Count == 11,
            $"{r3b.Fetched} fetched, held {r3b.Held}, unread {r3b.Unread?.ToString(CultureInfo.InvariantCulture) ?? "none"}, {r3b.Listings.Count} listings",
            "10 fetched, held 1 (listing 11), unread 1 (the relisted id), 11 listings");
        var c3b = run.State.Comparison;
        Say("run 3b counts", c3b is not null && c3b.Count(MonitorComparison.Gone) == 0 && c3b.Count(MonitorComparison.TakenDown) == 0 && c3b.Count(MonitorComparison.NotSeen) == 1
                && c3b.Count(MonitorComparison.New) == 0 && run.State.Summary.Gone == 0 && run.RecentSold.Count == 0,
            c3b is null ? "none" : $"{c3b.Count(MonitorComparison.Gone)} gone, {c3b.Count(MonitorComparison.TakenDown)} taken down, {c3b.Count(MonitorComparison.NotSeen)} not seen, " +
                                   $"{c3b.Count(MonitorComparison.New)} new; gone since it started {run.State.Summary.Gone}, sold cards {run.RecentSold.Count}",
            "0 gone, 0 taken down, 1 not seen, 0 new; gone since it started 0, sold cards 0");
        var track12 = Of(r3, 11) is { } l12 ? run.History.Find(l12) : null;
        var soldIn = run.History.Trend()?.Sold;
        Say("run 3b listing 12's history", track12 is { GoneAt: null } && soldIn == 0,
            track12 is null ? "no track" : $"gone at {(track12.GoneAt is { } g ? g.ToString("O", CultureInfo.InvariantCulture) : "none")}, sales in the trend {soldIn}",
            "gone at none, sales in the trend 0");
        var counts3b = CountsLine(r3b, c3b);
        Say("run 3b counts line", counts3b.Contains("10 fetched, 1 taken as last read (not read this run), 1 not read (the fetching ended);", StringComparison.Ordinal)
                && !counts3b.Contains("sold meanwhile", StringComparison.Ordinal),
            counts3b[..Math.Min(counts3b.Length, 150)], "\"... 10 fetched, 1 taken as last read (not read this run), 1 not read (the fetching ended); ...\", no \"sold meanwhile\"");

        // Run 4: the first fetch fails - the run fails and writes nothing.
        call = 0;
        failFrom = 0;
        var linesBefore = File.ReadLines(path).Count(l => l.Length > 0);
        var r4 = await service.RunOnceAsync(run);
        var linesAfter = File.ReadLines(path).Count(l => l.Length > 0);
        Say("run 4 (first fetch fails)", r4 is null && run.LastError is { Length: > 0 } && linesAfter == linesBefore,
            $"{(r4 is null ? "no record" : "a record")}, error \"{run.LastError}\", file {linesBefore} -> {linesAfter} runs", $"no record, an error, file {linesBefore} -> {linesBefore} runs");

        // The file's runs through the live-path check, and the counts line of records written before T52.
        var runLines = FileLines(path).Where(l => l.Length > 0).ToList();
        foreach (var (upTo, what) in new[] { (2, "run 2 (the repriced listings)"), (3, "run 3 (three taken as last read)"), (4, "run 3b (the fetching ended, a relisted id unread)") })
        {
            var done = CheckLiveFold(runLines.Take(upTo).ToList(), rateNow).LastOrDefault() ?? "";
            Say($"live-path check, {what} added as a run adds it", done.Contains(", 0 DIFFERENT; trend SAME; counts SAME", StringComparison.Ordinal), done,
                "tracks N SAME, 0 DIFFERENT; trend SAME; counts SAME");
        }
        var t15 = new MonitorRecord { Total = 12, Returned = 12, Fetched = 3, Listings = [.. r3.Listings] };
        var older = new MonitorRecord { Total = 12, Returned = 12, Listings = [.. r3.Listings] };
        Say("a T15 (b) record's text", FetchedText(t15) == "3 fetched (9 already known)", FetchedText(t15), "3 fetched (9 already known)");
        Say("an older record's text", FetchedText(older) == "12 fetched", FetchedText(older), "12 fetched");
        Say("run 2's text", FetchedText(r2) == "12 fetched", FetchedText(r2), "12 fetched");
        return (lines, track, same, different);
    }

    /// <summary>
    /// Claude's check of a monitor's data file as the app reads it (the page calls it in check runs only, POE2PT_MONITOR_HISTORY_FILES): the runs read,
    /// the lines it could not read, the listings tracked, how many have a history (a price change), the longest history, the header's trend - counts
    /// only, no seller - and the read timed twice as it was before (no histories) and twice with the histories. One line, for the log.
    /// </summary>
    public static string CheckHistoryFile(string path, Func<string, double, double?>? rateNow)
    {
        if (!File.Exists(path)) return $"no file at {path}";
        // A first read, not timed, brings the file into the disk cache, so the four timed reads start alike.
        var read = ReadHistory(path, rateNow, tracks: true);
        var times = new List<(bool Tracks, double Ms)>();
        foreach (var tracks in new[] { false, true, false, true })
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            ReadHistory(path, rateNow, tracks);
            times.Add((tracks, clock.Elapsed.TotalMilliseconds));
        }
        var (all, withChanges, longest, changes) = read.History.Counts();
        var trend = read.History.Trend();
        static string Pct(double? p) => p is { } v ? v.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" : "-";
        var trendText = trend is null ? "no trend (nothing priced)"
            : $"trend in {trend.Currency} ({trend.CountNow} listed now): {Pct(trend.SinceStart)} since it started, {Pct(trend.PerRead)} per read, " +
              $"{Pct(trend.PerHour)} an hour, sold {Pct(trend.SoldChange)} ({trend.Sold} sold in it); of {trend.ListedTracked} listed now, " +
              $"{trend.ListedLower} below and {trend.ListedHigher} above their first price";
        static string Ms(IEnumerable<double> ms) => string.Join(" / ", ms.Select(m => m.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms"));
        return $"{read.Summary.Runs} runs read, {read.Bad} lines not read; {all} listings tracked, {withChanges} with a history (a price change), the longest " +
               $"{longest} change{(longest == 1 ? "" : "s")} ({changes} changes in all); {trendText}; read as before (no histories): " +
               $"{Ms(times.Where(t => !t.Tracks).Select(t => t.Ms))}, with the histories: {Ms(times.Where(t => t.Tracks).Select(t => t.Ms))}";
    }

    async Task LoopAsync(MonitorRun run, CancellationToken ct)
    {
        try
        {
            // Read under the run gate, so a Run now's run never finds its record half read (or has it put back by a slower read). Reading tells Run now
            // to wait for it rather than say a run is going.
            await run.Gate.WaitAsync(ct);
            run.Reading = true;
            try { await LoadHistoryAsync(run, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // The timer stays alive: each run reads the record again first, and fails (LastError) until it can be read.
                run.LastError = $"its record could not be read: {ex.Message}";
                run.LastErrorUtc = DateTime.UtcNow;
                Log.Error("price monitor", $"{run.Spec.Name}: its data file was not read", ex, Context(run));
            }
            finally
            {
                run.Reading = false;
                run.Gate.Release();
            }
            Changed?.Invoke(run);
            while (!ct.IsCancellationRequested)
            {
                var wait = (run.NextRunUtc ?? DateTime.UtcNow) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.WhenAny(Task.Delay(wait, ct), run.WakeSource.Task);
                    if (ct.IsCancellationRequested) break;
                    if (DateTime.UtcNow < (run.NextRunUtc ?? DateTime.UtcNow)) continue; // woken by Run now: the next run moved
                }
                await RunOnceAsync(run, ct, scheduled: true);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Error("price monitor", $"{run.Spec.Name}: its timer stopped", ex, Context(run));
        }
    }

    /// <summary>
    /// His "Run now": one run at once; the timer then counts its interval from it. Null when a run of this monitor is already going, or it failed
    /// (LastError says why).
    /// CLAUDE-CHOICE(run-now-busy): Run now while a run of the same monitor is going does nothing (no second search for the same thing).
    /// </summary>
    public async Task<MonitorRecord?> RunNowAsync(MonitorRun run)
    {
        var record = await RunOnceAsync(run, CancellationToken.None, scheduled: false);
        Interlocked.Exchange(ref run.WakeSource, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        return record;
    }

    static object Context(MonitorRun run) => new { monitor = run.Spec.Name, league = run.Spec.League, searchId = run.Spec.SearchId };

    /// <summary>
    /// One run: the search's query sorted by price, every returned id fetched (up to 100, 10 to a request - TradeClient.FetchAsync; T52), the listings
    /// compared with the last recorded run, and one line added to the data file. The record, or null when it failed (Log.Error, and LastError) or was
    /// not due.
    /// CLAUDE-CHOICE(failed-run-not-recorded): a failed run writes nothing to the data file, so the next run is compared with the last one that worked;
    /// it goes to Log.Error with the monitor's name and search id and is tried again at the next interval.
    /// </summary>
    public async Task<MonitorRecord?> RunOnceAsync(MonitorRun run, CancellationToken ct = default, bool scheduled = false)
    {
        if (scheduled) await run.Gate.WaitAsync(ct);
        else if (!await run.Gate.WaitAsync(0, ct))
        {
            // Run now while the timer only reads the record: wait for the read; while a run is going: none.
            if (!run.Reading) return null;
            var attempt = run.LastAttemptUtc;
            await run.Gate.WaitAsync(ct);
            if (run.LastAttemptUtc != attempt)
            {
                run.Gate.Release(); // a scheduled run went first while this waited
                return null;
            }
        }
        try
        {
            if (scheduled && run.NextRunUtc is { } due && DateTime.UtcNow < due) return null; // Run now went while this waited
            // Room first: a run searches only when its requests fit in the monitors' share of the site's limits, so it never searches and then waits.
            // Until then it is not a run (not Busy, no attempt counted): RoomWait says until when, and the timer runs it then.
            var room = RoomFor(run);
            if (room.AtUtc > DateTime.UtcNow.AddSeconds(RoomSlackSec))
            {
                var waiting = run.RoomWait;
                run.RoomWait = room;
                if (waiting is null || Math.Abs((waiting.AtUtc - room.AtUtc).TotalMinutes) >= 1)
                    Log.Info($"Price monitor {run.Spec.Name}: waiting for room until {room.AtUtc.ToLocalTime():HH:mm} - {RoomWhy(room)}.");
                return null;
            }
            run.RoomWait = null;
            run.Busy = true;
            // The attempt is counted before the record is read, so a record that cannot be read is tried again at the next interval, not at once.
            var time = DateTime.UtcNow;
            run.LastAttemptUtc = time;
            Doing(run, "reading its record ...", changed: true);
            await LoadHistoryAsync(run, ct);
            // VERIFIED 12-06 (the lead): the decoded query is sent as {"query": ..., "sort": {"price": "asc"}}; the site returns the 100 cheapest ids.
            // T79: with the sellers set to "any" (QueryOf, monitor-any-at-send).
            var body = new JsonObject { ["query"] = QueryOf(run.Spec.SearchId), ["sort"] = new JsonObject { ["price"] = "asc" } };
            // A monitor's requests leave part of every search and fetch limit free for price checks and live search pings (RequestGuard, monitor-reserve).
            var (search, ids, listings) = await RequestGuard.InBackground(Reserve, async () =>
            {
                Doing(run, "searching the trade site ...");
                var found = CheckSearch is { } standIn ? await standIn(run.Spec.League, body, ct) : await e.Trade.SearchAsync(run.Spec.League, body, ct);
                var taken = found.Ids.Take(MaxIds).ToList();
                // Every returned listing is fetched, every run (T52, 12-07). His three tests (ITEMS.md, 12-07 15:48 UTC: "There's a bug in our price
                // monitor") showed the trade site keeps a listing's id through a price change, and through taking it out of a public tab and putting it
                // back, so a run that read only ids it did not hold (his T15 pick (b), 12-06) never saw his 600 -> 500. The listings it holds (the last
                // run's and the sightings within the back window) give a re-read listing its first-seen time, and stand in for one it cannot read.
                var known = KnownListings(run.State.Latest, run.Memory, time);
                // Fetched ten at a time as FetchAsync does (the site's most per request), one chunk per call, so the line can say how far it is.
                var fetched = new List<Listing>();
                var asked = 0;
                run.FetchOf = taken.Count;
                foreach (var chunk in taken.Chunk(10))
                {
                    run.FetchDone = fetched.Count;
                    // The site's short limits (12 fetches in 4 s, 16 in 12 s) hold a run's fetches a few seconds; the line says so when one waits.
                    var held = e.Guard.RoomAt(Policies.Fetch, 1, Reserve);
                    // CLAUDE-CHOICE(room-recheck-after-search): the room asked before the search is the last run's count (room-need-from-last-run); before
                    // each fetch the monitors' share is asked again, and a fetch that would wait longer than RoomSlackSec is not sent: the fetching ends
                    // there as fetch-failed-midway's does (what was read kept, held listings as last read, unheld ones left out and no listing of the run
                    // before counted gone - fetching-ended-not-seen), with a WARN; with no fetch sent yet the run fails (not recorded, tried again at
                    // the next interval) | IMPLIES: a run never waits minutes or hours inside the guard holding its monitor (a search that returns 100
                    // after a run of 4 reads what fits now); its unread listings are read at the next run.
                    if (held.AtUtc > DateTime.UtcNow.AddSeconds(RoomSlackSec))
                    {
                        var why = $"no room for the next fetch until {held.AtUtc.ToLocalTime():HH:mm:ss} - {RoomWhy(held)}";
                        if (asked == 0) throw new TradeException($"the trade search answered, but {why}");
                        Log.Warn($"Price monitor {run.Spec.Name}: the fetching ended after {fetched.Count} of {taken.Count} listings were read ({why}); " +
                                 "the rest it holds are taken as last read, the others are read at the next run.");
                        break;
                    }
                    var line = $"reading the listings: {fetched.Count} of {taken.Count}";
                    Doing(run, held.AtUtc > DateTime.UtcNow.AddSeconds(2)
                        ? $"{line} - the trade site's limit holds the next until {held.AtUtc.ToLocalTime():HH:mm:ss}"
                        : $"{line} ...");
                    try
                    {
                        fetched.AddRange(CheckFetch is { } fetchStandIn ? await fetchStandIn(found, chunk, ct) : await e.Trade.FetchAsync(found, chunk, ct));
                    }
                    // CLAUDE-CHOICE(fetch-failed-midway): a fetch that fails after one or more fetches of the run worked ends the run's fetching: the
                    // listings it read are kept, the rest it holds are taken as it last read them (Held), one it never held is left out (Unread) and no
                    // listing of the run before is counted gone (fetching-ended-not-seen); a failure of the run's first fetch fails the run as before
                    // (failed-run-not-recorded). A timeout counts as a failed fetch; only the monitor's own stop (ct) is not one | IMPLIES: a failure on
                    // the 7th of 10 fetches still records the run, the last 30 listings as last read (their price changes seen at the next run), and no
                    // further fetch is sent after an error.
                    catch (Exception ex) when (asked > 0 && !(ex is OperationCanceledException && ct.IsCancellationRequested))
                    {
                        Log.Warn($"Price monitor {run.Spec.Name}: a fetch failed after {fetched.Count} of {taken.Count} listings were read ({ex.Message}); " +
                                 "the rest are taken as the monitor last read them.");
                        break;
                    }
                    asked += chunk.Length;
                }
                run.FetchDone = fetched.Count;
                return (found, taken, (Fetched: fetched, Known: known, Asked: asked));
            });
            Doing(run, "comparing with the run before ...");
            var fresh = listings.Fetched.Where(l => l.Id.Length > 0).GroupBy(l => l.Id).ToDictionary(g => g.Key, g => ToRecord(g.First(), time));
            // In the search's order (cheapest first): a fetched listing as it is now, one it could not read as it was last read, priced at this run's rates.
            var built = RunListings(ids, fresh, listings.Known, time, Reused, out var readCount, out var heldCount);
            // T80: in-person listings of offline sellers listed over the monitor's days ago are left out - the listings already fetched, no request more.
            var leftOut = built.Where(l => LeftOutOffline(l, time, run.Spec.OfflineDays)).ToList();
            if (leftOut.Count > 0) built = built.Except(leftOut).ToList();
            // The ids its fetching never asked for (it ended early) that it does not hold: left out of the record (Unread).
            var unread = ids.Skip(listings.Asked).Count(id => !listings.Known.ContainsKey(id));
            var record = new MonitorRecord
            {
                Time = time, Monitor = run.Spec.Name, League = run.Spec.League, SearchId = run.Spec.SearchId,
                Total = search.Total, Returned = ids.Count, Fetched = readCount, Held = heldCount, Unread = unread > 0 ? unread : null, Listings = built,
                Sellers = AnySellers, LeftOut = leftOut.Select(l => l.Id).ToList(),
            };
            var (latest, _, summary) = run.State;
            record.Rates = RatesToStore(record, latest, run.Memory);
            var comparison = latest is { } before ? Compare(before, record, run.Memory, RateNow) : null;
            record.Compared = comparison?.ToCounts();
            Doing(run, "writing its record ...");
            await AppendAsync(FileFor(run.Spec), JsonSerializer.Serialize(record, Json));
            run.Memory.Fold(record);
            run.History.Apply(record, comparison);
            var next = summary.Copy();
            next.Add(record);
            run.Publish(record, comparison, next, WithRun(run.RecentSold, record, SoldKept));
            run.LastError = null;
            run.LastErrorUtc = null;
            Log.Info($"Price monitor {run.Spec.Name}: {CountsLine(record, comparison)}");
            return record;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            run.LastError = ex.Message;
            run.LastErrorUtc = DateTime.UtcNow;
            Log.Error("price monitor", $"{run.Spec.Name}: the run failed: {ex.Message}", ex, Context(run));
            return null;
        }
        finally
        {
            run.Busy = false;
            run.Activity = null;
            run.FetchDone = run.FetchOf = 0;
            run.Gate.Release();
            Changed?.Invoke(run);
        }
    }

    /// <summary>A wait this short or shorter is left to the request guard inside the run: the site's 4- and 12-second limits pace a run by seconds, and a
    /// price check's burst can hold their windows that long. CLAUDE-CHOICE(room-slack): 15 s.</summary>
    const int RoomSlackSec = 15;

    /// <summary>
    /// When a run's requests fit in the monitors' share (Reserve) of the site's limits: one search, and its fetches - every returned listing is read
    /// (T52), so as many as the run will fetch (RoomFetches).
    /// CLAUDE-CHOICE(room-before-search): a monitor waits for room before it searches, not between its search and its fetches | IMPLIES: a run that
    /// starts finishes in seconds, and its listings are all from one moment; while the share is used, the monitor shows when it runs instead of a bar.
    /// CLAUDE-CHOICE(room-short-waits), T52: when the share has no room for all of a run's fetches, the run waits until it has (as room-before-search
    /// already did); it never starts with fewer fetches and the rest taken as last read | IMPLIES: every run that starts reads every listing, so a price
    /// change is seen at the run that comes; a monitor whose runs need more than the share runs later than its interval (its row says when) - one
    /// every minute with 100 listings (10 fetches a run) runs twice in every 5 minutes (the 29 of 49 fetches in 5 minutes) until the 599 of 999 in 6
    /// hours are used, about 2.5 hours, then not again until the earliest leave the 6 hours, about 3.5 hours later (simulated with the guard's rules,
    /// 12-07: 107 runs in 8 hours).
    /// </summary>
    public RequestGuard.Room RoomFor(MonitorRun run)
    {
        var fetches = RoomFetches(run.State.Latest);
        var search = e.Guard.RoomAt(Policies.Search, 1, Reserve);
        var fetch = e.Guard.RoomAt(Policies.Fetch, fetches, Reserve);
        return search.AtUtc >= fetch.AtUtc ? search : fetch;
    }

    /// <summary>
    /// The fetches a run asks room for (RoomFor): the last run's returned ids, ten to a fetch, rounded up - every listing is read (T52); MaxIds / 10
    /// before its first run.
    /// CLAUDE-CHOICE(room-need-from-last-run), replacing room-need-after-first (2 fetches, which rested on T15 (b)): the count is the last run's, as the
    /// search has not told this run's yet; at least 1 | IMPLIES: a run whose search returns more than the last one's fetches the rest paced by the
    /// guard (its line says until when); a monitor whose last run returned 0 asks room for 1.
    /// </summary>
    internal static int RoomFetches(MonitorRecord? latest) =>
        latest is null ? MaxIds / 10 : Math.Max(1, (Math.Min(latest.Returned, MaxIds) + 9) / 10);

    /// <summary>Why a monitor waits, in a sentence's middle: "price monitors may use 599 of the trade site's 999 fetches in 6 hours ..." (RoomFor).</summary>
    public static string RoomWhy(RequestGuard.Room room)
    {
        if (room.HeldBy is not { } l) return "the request guard holds it";
        var what = l.Policy == Policies.Search ? "searches" : "fetches";
        if (l.Lockout) return $"the trade site has locked its {what} for a while";
        // The share counts every request in the window - the app's own (price checks, live searches, crafting bases, monitors) and those the site reports
        // from elsewhere on the connection (the trade site open in a browser) - as the guard does.
        var need = l.Need == 1 ? $"1 {(l.Policy == Policies.Search ? "search" : "fetch")} fits" : $"{l.Need} {what} fit";
        return $"a monitor runs only while its {need} under {l.Share} of the trade site's {l.Allowed} {what} in " +
            $"{PeriodText(l.PeriodSec)}, so the rest stays free for your price checks and live searches; {l.Used} are used now, counting everything on " +
            "your connection that uses the trade site";
    }

    static string PeriodText(int sec) =>
        sec % 3600 == 0 ? (sec == 3600 ? "an hour" : $"{sec / 3600} hours")
        : sec % 60 == 0 ? (sec == 60 ? "a minute" : $"{sec / 60} minutes")
        : $"{sec} seconds";

    /// <summary>
    /// The run's one set of rates, written in its record (one-set-of-rates): its own listings' (Ex / Amount), then, for each other currency the run before
    /// or a remembered sighting (Back) is priced in, the engine's rate at this run's time - every currency the comparison can meet.
    /// </summary>
    Dictionary<string, double> RatesToStore(MonitorRecord record, MonitorRecord? before, MonitorMemory memory)
    {
        var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (currency, rate) in MonitorRates.FromListings(record.Listings)) rates.TryAdd(currency, rate);
        var others = (before?.Listings ?? []).Concat(memory.LastSeen.Values.Select(v => v.Listing)).Select(l => l.Currency);
        foreach (var currency in others)
            if (currency.Length > 0 && !rates.ContainsKey(currency) && RateNow(currency, 1) is { } rate) rates[currency] = rate;
        return rates;
    }

    /// <summary>What a run is doing now, for the window's loading line: Progressed (or Changed, at a run's start, so its row and detail are redrawn).</summary>
    void Doing(MonitorRun run, string what, bool changed = false)
    {
        run.Activity = what;
        if (changed) Changed?.Invoke(run);
        else Progressed?.Invoke(run);
    }

    /// <summary>One data file line written; another copy (the command line) may write the same file, so it opens shared.</summary>
    static async Task AppendAsync(string path, string line)
    {
        Paths.EnsureParent(path);
        await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        await using var writer = new StreamWriter(stream);
        await writer.WriteLineAsync(line);
    }

    /// <summary>
    /// The listings this monitor already holds, by listing id: the last run's, then the sightings it remembers (MonitorMemory, the back window). Every
    /// returned listing is read again each run (T52, 12-07 - his three tests changed his T15 pick (b), under which these were not fetched again); a held
    /// copy gives a re-read listing its first-seen time, so its history goes on as one track, and stands in for a listing the run could not read.
    /// CLAUDE-CHOICE(known-from-memory): a listing seen within the back window but not in the last run (one that dipped past the 100 cheapest) is held
    /// too | IMPLIES: when it comes back it keeps its first-seen time, and when it cannot be read it is taken as last read; under T15 (b) it was not
    /// fetched again, so a price change on it was not seen - since T52 it is read like every other listing.
    /// </summary>
    static Dictionary<string, MonitorListing> KnownListings(MonitorRecord? latest, MonitorMemory memory, DateTime time)
    {
        var known = new Dictionary<string, MonitorListing>(StringComparer.Ordinal);
        foreach (var l in latest?.Listings ?? []) if (l.Id.Length > 0) known.TryAdd(l.Id, l);
        // Only sightings within the back window of this run: one older (after a restart or a long gap) is not held - it is a new track when read.
        foreach (var (l, seen) in memory.LastSeen.Values)
            if (l.Id.Length > 0 && time - seen <= MonitorMemory.BackWindow) known.TryAdd(l.Id, l);
        return known;
    }

    /// <summary>
    /// A run's listings, in the search's order (ids, cheapest first): each listing it read (read, by id) with the first-seen time of the copy the monitor
    /// holds of that id, else the run's time; each id it could not read but holds, that copy as it was last read (reuse); an id neither read nor held is
    /// left out. read counts the first, held the second (the record's Fetched and Held). RunOnceAsync and CheckLiveFold both build a run this way.
    /// </summary>
    internal static List<MonitorListing> RunListings(IReadOnlyList<string> ids, IReadOnlyDictionary<string, MonitorListing> read,
        IReadOnlyDictionary<string, MonitorListing> known, DateTime time, Func<MonitorListing, MonitorListing> reuse, out int readCount, out int heldCount)
    {
        var list = new List<MonitorListing>(ids.Count);
        readCount = heldCount = 0;
        foreach (var id in ids)
        {
            if (read.TryGetValue(id, out var l))
            {
                l.FirstSeen = known.TryGetValue(id, out var had) ? had.FirstSeen : time;
                list.Add(l);
                readCount++;
            }
            else if (known.TryGetValue(id, out var k))
            {
                list.Add(reuse(k));
                heldCount++;
            }
        }
        return list;
    }

    /// <summary>A held listing the run could not read, in this run's record: a whole copy of it as it was last read (every field, also ones added
    /// later), its exalts worked again at this run's rates (one-set-of-rates).</summary>
    MonitorListing Reused(MonitorListing k)
    {
        var copy = JsonSerializer.Deserialize<MonitorListing>(JsonSerializer.Serialize(k, Json), Json)!;
        if (k.Amount is { } a && k.Currency.Length > 0) copy.Ex = RateNow(k.Currency, a);
        return copy;
    }

    MonitorListing ToRecord(Listing l, DateTime time) => new()
    {
        Id = l.Id,
        Name = l.Item.DisplayName,
        Lines = LinesOf(l.Item),
        Amount = l.Price?.Amount,
        Currency = l.Price?.Currency ?? "",
        Ex = l.Price is { } p ? e.ToExalted(p) : null,
        Account = l.Account,
        Indexed = l.IndexedUtc,
        SellerOnline = l.SellerOnline,
        InPerson = IsInPerson(l),
        FirstSeen = time,
        GrantedSkills = [.. l.Item.GrantedSkills],
        Sides = SidesOf(l.Item),
        BaseArt = l.Item.BaseArt,
        Icon = l.Item.Icon,
        RequiredLevel = l.Item.RequiredLevel,
        RequiredStr = l.Item.RequiredStr,
        RequiredDex = l.Item.RequiredDex,
        RequiredInt = l.Item.RequiredInt,
        Socketed = l.Item.Socketed.Select(s => new MonitorSocket { Socket = s.Socket, Type = s.Type, Name = s.Name, Lines = [.. s.Lines] }).ToList(),
    };

    /// <summary>
    /// Each mod line's side (MonitorListing.Sides) from the fetch answer's extended mods (ItemMod.Tiers: IsPrefix, a tier named "S..." a suffix), in the
    /// order LinesOf writes the mod lines (the same "kind: text" sorted by ordinal text, a stable sort, so lines of the same text keep the site's order
    /// as Lines does). Empty when no line has a side.
    /// CLAUDE-CHOICE(sides-safety): when the lines worked here do not come out exactly as LinesOf's, the listing records no sides at all | IMPLIES: a
    /// side is never put on the wrong line; such a listing shows its lines without sides (none in the 33 saved fetch answers).
    /// </summary>
    static List<string> SidesOf(TradeItem it)
    {
        var lines = LinesOf(it);
        var sorted = it.Mods.Select(m => (Line: $"{m.Kind}: {m.Text}", Side: SideOf(m))).OrderBy(x => x.Line, StringComparer.Ordinal).ToList();
        if (sorted.Count != lines.Count - 1 || sorted.Where((x, i) => x.Line != lines[i + 1]).Any()) return [];
        return sorted.All(x => x.Side.Length == 0) ? [] : sorted.Select(x => x.Side).ToList();

        static string SideOf(ItemMod m)
        {
            var prefix = m.Tiers.Any(t => t.IsPrefix);
            var suffix = m.Tiers.Any(t => t.Tier.StartsWith('S'));
            return prefix && suffix ? "PS" : prefix ? "P" : suffix ? "S" : "";
        }
    }

    /// <summary>
    /// The item's lines, so two copies of one item compare equal: a head line (base type, name, item level, rarity, corrupted, quality, rune sockets),
    /// then every mod line's text with its numbers.
    /// CLAUDE-CHOICE(signature-order): each mod line is written "kind: text" (an explicit and a fractured line of the same text differ) and the mod
    /// lines are sorted by ordinal text, so the order the site lists them in never matters.
    /// </summary>
    public static List<string> LinesOf(TradeItem it)
    {
        var head = string.Join(" | ",
            it.BaseType.Length > 0 ? it.BaseType : it.TypeLine,
            it.Name,
            $"item level {it.ItemLevel}",
            it.Rarity,
            it.Corrupted ? "corrupted" : "not corrupted",
            $"quality {it.Quality}",
            $"{it.Sockets} rune sockets");
        var lines = new List<string> { head };
        lines.AddRange(it.Mods.Select(m => $"{m.Kind}: {m.Text}").Order(StringComparer.Ordinal));
        return lines;
    }

    /// <summary>
    /// A run compared with the one before: each listing new, stayed, price dropped or price raised; each listing of the run before with no match gone
    /// or not seen (at the edge of the 100 cheapest). Uses only what the two records and the memory hold.
    /// The match, Dillon 12-06 (two messages): "Honestly, I'm going to assume that the ID changes when you relist it. I'm almost certain of this. I mean,
    /// we can test it too, but like, let's just assume we have to compare affixes and affix values, because realistically, like, it's too hard
    /// otherwise." / "We can probably also compare usernames." So listings are matched one to one by their lines (the affixes with their values, and
    /// the item's head line) AND the seller's account; the listing id decides only between one seller's identical items (match-duplicates). Each
    /// matched pair records whether its id was the same - the count "kept its id: N of M matched" is his "we can test it too".
    /// CLAUDE-CHOICE(match-duplicates), widened for T52: when one seller lists two or more of the same lines, a listing that kept its id is paired with
    /// its own copy first, and the rest are matched in price order, cheapest to cheapest | IMPLIES: since T52 reads every listing, one of two identical
    /// items repriced on its own id shows its own change (not a swap of the two prices); a relisted one (new id) is paired by price as before.
    /// memory: the sightings and gone keys as they stood after the run before (null: no Back step). rateNow: the engine's current rate, for a currency
    /// none of this run's listings is priced in (MonitorRates).
    /// </summary>
    public static MonitorComparison Compare(MonitorRecord before, MonitorRecord now, MonitorMemory? memory = null, Func<string, double, double?>? rateNow = null)
    {
        var c = new MonitorComparison { Previous = before, Current = now, Rates = new MonitorRates(now, rateNow) };
        var rates = c.Rates;
        var used = new HashSet<MonitorListing>(ReferenceEqualityComparer.Instance);
        // OrderBy is stable: listings of the same price keep the site's order.
        var waiting = before.Listings.OrderBy(x => PriceKeyAt(x, rates)).GroupBy(Key).ToDictionary(g => g.Key, g => g.ToList());
        var pairs = new List<(MonitorListing Now, MonitorListing Before)>();
        var news = new List<MonitorListing>();
        var ordered = now.Listings.OrderBy(x => PriceKeyAt(x, rates)).ToList();
        // match-duplicates: within one key, a listing that kept its id is paired with its own copy of the run before first.
        var byId = new Dictionary<MonitorListing, MonitorListing>(ReferenceEqualityComparer.Instance);
        foreach (var l in ordered)
        {
            if (l.Id.Length == 0 || !waiting.TryGetValue(Key(l), out var same)) continue;
            var at = same.FindIndex(b => b.Id == l.Id);
            if (at < 0) continue;
            byId[l] = same[at];
            same.RemoveAt(at);
        }
        foreach (var l in ordered)
        {
            if (byId.TryGetValue(l, out var b)) { }
            else if (waiting.TryGetValue(Key(l), out var same) && same.Count > 0)
            {
                b = same[0];
                same.RemoveAt(0);
            }
            else
            {
                news.Add(l);
                continue;
            }
            used.Add(b);
            pairs.Add((l, b));
        }

        foreach (var (l, b) in pairs)
        {
            l.FirstSeen = b.FirstSeen;
            c.Changes.Add(new MonitorChange(PriceKind(l, b, rates), l, b, SameId: l.Id.Length > 0 && l.Id == b.Id));
        }

        // Back (back-window): a listing not matched whose key is not in the run before at all, seen within the window, is matched with that last
        // sighting - it keeps its first-seen time and is stayed, dropped or raised against it. Its key once counted gone makes it a false sale.
        var backKeys = new HashSet<string>();
        // T79: the monitor's first run that asks sellers "any" finds the offline sellers' listings the runs before could not: its listings not met
        // before are its baseline, not new (monitor-any-first-run-baseline), and one counted gone before, at any age, is back (monitor-any-baseline-takes-back-sales).
        // CLAUDE-CHOICE(monitor-any-first-run-baseline): that run's unmatched listings are "baseline" (MonitorCounts.Baseline), never "new"; the trend
        // starts again from it (MonitorHistory.Trend: "since it started" and "per read" count only runs that asked the same sellers); its gone,
        // dropped and raised count as in any run; from the next run on everything counts as before | IMPLIES: the switch shows no burst of new
        // listings and no jump in the listed prices; the header's "since it started" is from the first "any" run (old runs stay in the file, read as
        // before); a listing that really was new in that one run is counted baseline too.
        var baseline = IsAnyBaseline(before, now);
        var goneBack = new HashSet<string>();
        foreach (var l in news)
        {
            var key = Key(l);
            // T80: one a run before left out, in again (its seller online again, or listed again): the same listing, stayed - not new, not a relisting.
            // CLAUDE-CHOICE(monitor-left-out-back): matched with the listing as it was when left out, "stayed" whatever its price now, its first-seen
            // time kept | IMPLIES: no new count, no relisted card, no "came back"; a price changed meanwhile shows at the next change. One first seen
            // already left out (never in a run's listings) counts as new when it first comes in.
            if (memory != null && !waiting.ContainsKey(key) && memory.LeftOut.TryGetValue(key, out var was))
            {
                l.FirstSeen = was.FirstSeen;
                c.Changes.Add(new MonitorChange(MonitorComparison.Stayed, l, was, SameId: l.Id.Length > 0 && l.Id == was.Id));
                continue;
            }
            if (memory != null && !waiting.ContainsKey(key) && backKeys.Add(key)
                && memory.LastSeen.TryGetValue(key, out var seen) && memory.CanComeBack(key, seen.Time, now.Time))
            {
                l.FirstSeen = seen.Listing.FirstSeen;
                c.Changes.Add(new MonitorChange(PriceKind(l, seen.Listing, rates), l, seen.Listing, SameId: l.Id.Length > 0 && l.Id == seen.Listing.Id,
                    Back: true, AfterGone: memory.GoneKeys.Contains(key), BackFrom: seen.Time));
            }
            else if (baseline && memory != null && !waiting.ContainsKey(key) && memory.GoneEver.TryGetValue(key, out var left) && goneBack.Add(key))
            {
                l.FirstSeen = left.Listing.FirstSeen;
                c.Changes.Add(new MonitorChange(PriceKind(l, left.Listing, rates), l, left.Listing, SameId: l.Id.Length > 0 && l.Id == left.Listing.Id,
                    Back: true, AfterGone: true, BackFrom: left.LastSeen));
            }
            else c.Changes.Add(new MonitorChange(baseline ? MonitorComparison.Baseline : MonitorComparison.New, l, null, false));
        }

        // CLAUDE-CHOICE(edge-zone): a run is full when it returned 100 of more than 100 listed. In a full run a listing of the run before with no match
        // counts as gone only when it would certainly still be among the 100 if it were still listed (CertainlyInReach); otherwise it is "not seen (at
        // the edge of the 100 cheapest)" and not counted - the site's order among equal prices changes from run to run (VERIFIED 12-06: 26 counted gone
        // at the dearest price, 5 back the next run). A run that is not full counts every listing with no match as gone. A gone listing was "sold,
        // taken down, or repriced above the 100 cheapest" in a full run and "sold or taken down" in one that is not (GoneMeaning; the site does not say
        // which); its last price is what it was listed at when it left.
        // CLAUDE-CHOICE(seller-left): after the edge rule, a listing that would count as gone is "taken down by their seller" instead when its seller had
        // 3 or more listings in the run before and every one of them is missing from this run - one seller's whole stock leaving at once is a tab
        // taken down or repriced, not that many sales (VERIFIED 12-06: all 28 of one seller's listings, each 1 aug and seen under a minute, left at
        // once). They stay out of Gone and the summary, and in the memory's sightings, so a return within 6 hours is Back and not a false sale.
        var full = IsFull(now);
        var sellersLeft = before.Listings.GroupBy(x => x.Account)
            .Where(g => g.Key.Length > 0 && g.Count() >= SellerLeftMin && g.All(x => !used.Contains(x)))
            .Select(g => g.Key).ToHashSet();
        // CLAUDE-CHOICE(fetching-ended-not-seen): in a run whose fetching ended early with ids left unread (Unread), every listing of the run before
        // with no match is "not seen", never gone, taken down or sold - it may be one of the unread ids, or relisted under one | IMPLIES: such a run
        // counts no sale; a listing really gone then is counted at the next run that reads everything (it is still in the memory's sightings).
        var cut = now.Unread is > 0;
        var leftOutIds = now.LeftOut.ToHashSet(StringComparer.Ordinal);
        foreach (var b in before.Listings.Where(x => !used.Contains(x)))
        {
            // T80: left out by this run (its seller offline, listed over the monitor's days ago): kept apart, never gone or sold.
            // CLAUDE-CHOICE(monitor-left-out-apart): a listing of the run before that this run left out is "left out" (MonitorCounts.LeftOutListings),
            // counted on its own line, never gone, taken down or sold | IMPLIES: a seller who goes offline for good takes his old listings out of the
            // market figures without a sale.
            if (b.Id.Length > 0 && leftOutIds.Contains(b.Id))
            {
                c.Changes.Add(new MonitorChange(MonitorComparison.LeftOut, null, b, false));
                continue;
            }
            var kind = cut ? MonitorComparison.NotSeen : !full || CertainlyInReach(b, now, rates) ? MonitorComparison.Gone : MonitorComparison.NotSeen;
            if (kind == MonitorComparison.Gone && sellersLeft.Contains(b.Account)) kind = MonitorComparison.TakenDown;
            c.Changes.Add(new MonitorChange(kind, null, b, false));
        }
        return c;
    }

    /// <summary>The fewest listings of one seller in the run before that, all missing at once, count as taken down by their seller (seller-left).</summary>
    public const int SellerLeftMin = 3;

    /// <summary>A full run: it returned 100 of more than 100 listed, so listings at its edge can fall out of it (edge-zone).</summary>
    public static bool IsFull(MonitorRecord r) => r.Returned >= MaxIds && r.Total > r.Returned;

    /// <summary>What "gone" can mean for this run - the site does not say which.</summary>
    public static string GoneMeaning(MonitorRecord now) =>
        IsFull(now) ? "sold, taken down, or repriced above the 100 cheapest - the site does not say which" : "sold or taken down";

    /// <summary>
    /// One line per seller who took down every listing (seller-left): "seller X took down 28 (1 aug each)", or with the price range when the prices
    /// differ.
    /// </summary>
    public static IEnumerable<string> TakenDownLines(MonitorComparison c, Func<double?, string> format) =>
        c.Of(MonitorComparison.TakenDown).Select(x => x.Before!).GroupBy(l => l.Account).Select(g =>
        {
            var sorted = g.OrderBy(PriceKey).ToList();
            var (low, high) = (sorted[0], sorted[^1]);
            var prices = sorted.Select(l => l.PriceText).Distinct().Count() == 1
                ? $"{low.PriceText} each, {format(low.Ex)}"
                : $"{low.PriceText} to {high.PriceText}, {format(low.Ex)} to {format(high.Ex)}";
            return $"seller {g.Key} took down {sorted.Count} ({prices}) - all of theirs in the run before";
        });

    /// <summary>The margin under the cheapest of a full run's last listings that a missing listing's exalts must clear to count as gone (edge-zone).</summary>
    public const double EdgeShare = 0.9;

    /// <summary>How many of a full run's last listings, in the site's own order, make its edge.</summary>
    const int EdgeListings = 10;

    /// <summary>The match key: the listing's lines and its seller's account (his "compare affixes and affix values" and "compare usernames").</summary>
    internal static string Key(MonitorListing l) => l.Signature + "\n@" + l.Account;

    /// <summary>A listing's place in price order (for duplicates, which share a seller and so nearly always a currency): its exalts, else its amount;
    /// a listing with no price last. Within one run its own exalts; across two runs (rates given) at the comparison's one set of rates.</summary>
    internal static double PriceKey(MonitorListing l) => l.Amount is not { } amount ? double.PositiveInfinity : l.Ex ?? amount;

    internal static double PriceKeyAt(MonitorListing l, MonitorRates rates) => l.Amount is not { } amount ? double.PositiveInfinity : rates.Ex(l) ?? amount;

    static string PriceKind(MonitorListing now, MonitorListing before, MonitorRates rates)
    {
        var order = ComparePrice(now, before, rates);
        return order < 0 ? MonitorComparison.Dropped : order > 0 ? MonitorComparison.Raised : MonitorComparison.Stayed;
    }

    /// <summary>
    /// Whether a listing missing from a full run would certainly still be among the 100 cheapest if it were still listed. First by the site's own
    /// order: this run returned a listing in the same currency at a higher amount, so the missing one, cheaper, would rank before it. Else by exalts:
    /// below 90% of the cheapest of this run's last 10 listings in the site's order. The edge is read from the site's order, not from the dearest by
    /// the app's exchange rates: the site converts currencies its own way (VERIFIED 12-06: it ranked 1 transmute above 1 aug, the app's rates the
    /// other way round, so the dearest by the app's rates sat above the site's edge and 35 listings at the edge were counted gone, 16 of them back
    /// the next run). A run's listings are kept in the site's order (the fetch keeps the order of the ids).
    /// CLAUDE-CHOICE(reach-without-rate): a listing with no price, or with no exalt value and no listing of its currency at a higher amount in this
    /// run, counts as not seen. The missing listing and the edge are both in exalts at the comparison's one set of rates (one-set-of-rates), so a
    /// currency's rate moving between the runs never moves a listing across the edge.
    /// </summary>
    static bool CertainlyInReach(MonitorListing b, MonitorRecord now, MonitorRates rates)
    {
        if (b.Amount is not { } amount) return false;
        if (now.Listings.Any(l => l.Amount is { } a && a > amount && string.Equals(l.Currency, b.Currency, StringComparison.OrdinalIgnoreCase))) return true;
        var edge = now.Listings.Skip(Math.Max(0, now.Listings.Count - EdgeListings)).Select(rates.Ex).Where(x => x is not null).Select(x => x!.Value)
            .DefaultIfEmpty(double.NaN).Min();
        return rates.Ex(b) is { } ex && !double.IsNaN(edge) && ex < EdgeShare * edge;
    }

    /// <summary>
    /// Below 0: the listing got cheaper; above 0: dearer.
    /// CLAUDE-CHOICE(price-compare): the same currency compares the amounts; a changed currency compares both prices at ONE set of rates (rates: the
    /// current run's, one-set-of-rates) - never each at its own run's rates, which made a currency's rate moving look like a reprice (Dillon 12-06 06:50:
    /// "It's just that the value of chaos changed"). With no exalt value for one of them, it counts as the same price. A listing with no price counts as
    /// dearer than any price.
    /// CLAUDE-CHOICE(currency-switch-same): after a change of currency, prices within 2% of each other at that one set of rates count as the same (his
    /// "if they're basically the same, then we shouldn't really change it"): 1 divine relisted as its worth in exalts is not a reprice.
    /// CLAUDE'S READING(basically-the-same): his "if they're basically the same, then we shouldn't really change it" (12-06 06:50) read as the same 2%
    /// for a listing in the same currency too: 100 -> 101 ex is not relisted higher, 1 -> 2 aug is.
    /// </summary>
    static int ComparePrice(MonitorListing now, MonitorListing before, MonitorRates rates)
    {
        if (now.Amount is not { } a || before.Amount is not { } b) return (now.Amount is null).CompareTo(before.Amount is null);
        if (string.Equals(now.Currency, before.Currency, StringComparison.OrdinalIgnoreCase)) return Same(a, b) ? 0 : a.CompareTo(b);
        if (rates.Ex(now) is not { } x || rates.Ex(before) is not { } y) return 0;
        return Same(x, y) ? 0 : x.CompareTo(y);
    }

    static bool Same(double x, double y) => Math.Abs(x - y) <= SameShare * Math.Max(Math.Abs(x), Math.Abs(y));

    /// <summary>The share two prices may differ by and still count as the same (currency-switch-same, basically-the-same).</summary>
    public const double SameShare = 0.02;

    // ---------- text, for the command line, the log and the page ----------

    public static string Num(double v) => v.ToString(v >= 100 ? "0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);

    /// <summary>"2 h 30 min", "45 min", "1 d 3 h".</summary>
    public static string Span(TimeSpan t)
    {
        if (t.TotalMinutes < 1) return "under a minute";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} min";
        if (t.TotalDays < 1) return t.Minutes == 0 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalHours} h {t.Minutes} min";
        return $"{(int)t.TotalDays} d {t.Hours} h";
    }

    /// <summary>How long a gone listing was seen: from the run that first saw it to the last run that did.</summary>
    public static string SeenFor(MonitorListing gone, DateTime lastSeenUtc) =>
        lastSeenUtc <= gone.FirstSeen ? $"seen once ({gone.FirstSeen.ToLocalTime():HH:mm})"
            : $"seen for {Span(lastSeenUtc - gone.FirstSeen)} ({gone.FirstSeen.ToLocalTime():HH:mm} to {lastSeenUtc.ToLocalTime():HH:mm})";

    /// <summary>A run's counts on one line.</summary>
    public static string CountsLine(MonitorRecord r, MonitorComparison? c)
    {
        // A listing sold between the search and its fetch comes back empty and is left out: "not read" counts those.
        // Those its fetching never asked for when it ended early (Unread) are "the fetching ended", the rest the site left out.
        var ended = r.Unread ?? 0;
        var notRead = r.Returned - r.Listings.Count - ended;
        var listed = $"{r.Total} listed, {r.Returned} returned, {FetchedText(r)}" + (notRead > 0 ? $", {notRead} not read (sold meanwhile)" : "") +
                     (ended > 0 ? $", {ended} not read (the fetching ended)" : "");
        if (c is null) return $"{listed}; first run, nothing to compare with yet";
        return $"{listed}; {c.Count(MonitorComparison.Gone)} gone, {c.Count(MonitorComparison.Dropped)} dropped, {c.Count(MonitorComparison.Raised)} raised, " +
               $"{c.Count(MonitorComparison.New)} new, " +
               (c.Count(MonitorComparison.Baseline) > 0 ? $"{c.Count(MonitorComparison.Baseline)} first seen when the sellers became any (not new), " : "") +
               (c.Count(MonitorComparison.LeftOut) > 0 ? $"{c.Count(MonitorComparison.LeftOut)} left out (seller offline, listed long ago: not gone), " : "") +
               $"{c.Count(MonitorComparison.Stayed)} stayed, {c.BackCount} came back" +
               (c.BackAfterGoneCount > 0 ? $" ({c.BackAfterGoneCount} counted gone before: not sales after all)" : "") +
               $", {c.Count(MonitorComparison.NotSeen)} not seen (at the edge of the 100 cheapest), " +
               $"{c.Count(MonitorComparison.TakenDown)} taken down by their seller (all of one seller's, 3 or more); {KeptIdText(c.KeptId, c.Matched)}";
    }

    /// <summary>
    /// How many listings a run read: since T52 (Held written) "N fetched", with ", K taken as last read (not read this run)" when it could not read some;
    /// a record of T15 (b) (Fetched, no Held) as it always read, "N fetched (K already known)"; an older one "N fetched".
    /// </summary>
    public static string FetchedText(MonitorRecord r) =>
        r.Held is { } h ? $"{r.Fetched ?? 0} fetched" + (h > 0 ? $", {h} taken as last read (not read this run)" : "")
        : r.Fetched is { } f ? $"{f} fetched ({r.Listings.Count - f} already known)"
        : $"{r.Listings.Count} fetched";

    /// <summary>"kept its id: N of M matched" - his "we can test it too" (12-06), whether a listing keeps its id from run to run.</summary>
    public static string KeptIdText(int kept, int matched) => $"kept its id: {kept} of {matched} matched";

    /// <summary>One change on one line: "GONE ...", "BACK ...", "DROPPED ...", "RAISED ...", "NEW ...", "NOT SEEN ...". A listing that left (gone, taken
    /// down, not seen) shows its exalts at the rates of the run that last saw it (left-at-its-rates); a matched pair's two prices are both at the
    /// comparison's one set of rates (one-set-of-rates), never each at its own run's.</summary>
    public static string ChangeLine(MonitorChange ch, MonitorComparison c, Func<double?, string> format)
    {
        static string Lines(MonitorListing l) => string.Join(" / ", l.MainLines);
        static string How(MonitorChange ch) => ch.SameId ? "same id" : "new id";
        switch (ch.Kind)
        {
            case MonitorComparison.Gone:
            {
                var b = ch.Before!;
                return $"GONE     {b.Name}  last {b.PriceText} ({format(b.Ex)})  {SeenFor(b, c.Previous.Time)}  seller {b.Account}  |  {Lines(b)}";
            }
            case MonitorComparison.Dropped or MonitorComparison.Raised or MonitorComparison.Stayed when ch.Back:
            {
                var (n, b) = (ch.Now!, ch.Before!);
                return $"BACK     {n.Name}  {b.PriceText} -> {n.PriceText} ({format(c.Rates.Ex(b))} -> {format(c.Rates.Ex(n))}, {ch.Kind})  not in the run before, last seen " +
                       $"{ch.BackFrom?.ToLocalTime():HH:mm}{(ch.AfterGone ? ", counted gone then: not a sale" : "")}  {How(ch)}  seller {n.Account}";
            }
            case MonitorComparison.Dropped or MonitorComparison.Raised or MonitorComparison.Stayed:
            {
                var (n, b) = (ch.Now!, ch.Before!);
                return $"{ch.Kind.ToUpperInvariant(),-8} {n.Name}  {b.PriceText} -> {n.PriceText} ({format(c.Rates.Ex(b))} -> {format(c.Rates.Ex(n))})  {How(ch)}  seller {n.Account}";
            }
            case MonitorComparison.New or MonitorComparison.Baseline:
            {
                var n = ch.Now!;
                return $"{(ch.Kind == MonitorComparison.New ? "NEW     " : "BASELINE")} {n.Name}  {n.PriceText} ({format(c.Rates.Ex(n))})  seller {n.Account}  |  {Lines(n)}";
            }
            case MonitorComparison.LeftOut:
            {
                var b = ch.Before!;
                return $"LEFT OUT {b.Name}  last {b.PriceText} ({format(b.Ex)})  seller offline, listed {b.Indexed:yyyy-MM-dd}  seller {b.Account}";
            }
            case MonitorComparison.TakenDown:
            {
                var b = ch.Before!;
                return $"TAKEN DOWN {b.Name}  last {b.PriceText} ({format(b.Ex)})  seller {b.Account}";
            }
            default:
            {
                var b = ch.Before!;
                return $"NOT SEEN {b.Name}  last {b.PriceText} ({format(b.Ex)})  seller {b.Account}";
            }
        }
    }
}
