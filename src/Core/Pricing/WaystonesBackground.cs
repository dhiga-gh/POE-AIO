using System.Text.Json.Nodes;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Pricing;

/// <summary>
/// The Waystone table filled in the background (round 76). Dillon 12-18 08:23 UTC: "I don't want to just like pull the table on search, because then it's
/// like it already takes forever to run this search, and uses up all of our bandwidth." / "I want to accurately price the waystones, but I also don't want it
/// to use up all of our API searches on waystones." His go, 08:31 UTC: "Okay, let's go ahead and do that. I like your suggestion here."
/// While the app is open (never in a check run), one search at a time: first the cells the Waystones of his pages fall in, then the table's other cells
/// (WaystonePricer.Table: the combinations Waystones are seen in, the most listings first); a cell is searched again when its search is RefreshAfter old.
/// A page priced then reads the table and searches only what it lacks.
/// CLAUDE-CHOICE(waystone-background-half): the table's requests leave half of every search and fetch limit free (RequestGuard.InBackground) | IMPLIES: a
/// price check's own requests never wait behind it; tier 15's table (about 110 to 150 searches, two fetches each) fills in about an hour.
/// Round 77, the refresh: Dillon 12-18 15:16 UTC (T148 B): "Yeah, why don't we redo the search every 12 hours, but can we just redo like a subset of it,
/// like a section of it on a more regular basis so you don't just nuke the searches? It's just like a rolling update over 12 hours." So every cell is searched
/// again about every 12 hours (RefreshAfter), one at a time and evenly spaced: every 12 hours divided by the table's count of cells (about 3 minutes for 240),
/// the oldest cell is searched again.
/// CLAUDE-CHOICE(waystone-background-first): a cell never searched, and a cell the Waystones of his pages fall in once it is 12 hours old, are searched at
/// once (within half of every limit), not at the rolling pace | IMPLIES: the first fill, and the cells new listings turn up, take what half the limits give,
/// as in round 76; after the app was closed a long time the other cells catch up at the rolling pace, over 12 hours.
/// CLAUDE-CHOICE(waystone-background-tiers): the tiers filled are those of his pages and of the searches remembered, tier 15 when there are none.
/// CLAUDE-CHOICE(waystone-background-start): it starts a minute after the app, waits 5 minutes after an error, and looks again each minute when no search is
/// due (round 77; 5 minutes in round 76).
/// </summary>
public sealed partial class WaystonePricer
{
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(12);
    public const double BackgroundReserve = 0.5;

    /// <summary>What the background table is doing, in words (for the log and the window).</summary>
    public string BackgroundSaid { get; private set; } = "not started";

    /// <summary>The searches the background table makes, in order: the cells of his pages' Waystones (with their tier's plain search and his steps alone),
    /// then every tier's table.</summary>
    public IReadOnlyList<WaystoneGroup> BackgroundOrder(IReadOnlyList<WaystoneStats> pages)
    {
        Load();
        List<int> remembered;
        lock (_lock) remembered = _searches.Values.Where(s => s.League == e.Settings.League).Select(s => s.Group.Tier).Distinct().ToList();
        var tiers = pages.Select(s => s.Tier).Concat(remembered).Distinct().Order().ToList();
        if (tiers.Count == 0) tiers = [15];
        return GroupsFor(pages).Concat(tiers.SelectMany(Table)).Distinct().ToList();
    }

    /// <summary>Whether the background has a cell's search (with its listings' numbers).</summary>
    DateTime? SearchedAt(WaystoneGroup g) => Known(g) is { Seen: not null } k ? k.AtUtc : null;

    /// <summary>The next search the background makes, or null: a cell never searched; else a cell of his pages 12 hours old (RefreshAfter); else, once the
    /// rolling pace allows (rollAt), the oldest cell (round 77).</summary>
    public WaystoneGroup? BackgroundNext(IReadOnlyList<WaystoneStats> pages, DateTime now, DateTime rollAt, out TimeSpan pace, out bool rolled)
    {
        rolled = false;
        var order = BackgroundOrder(pages);
        pace = RefreshAfter / Math.Max(1, order.Count);
        var mine = GroupsFor(pages).ToHashSet();
        foreach (var g in order)
            if (SearchedAt(g) is not { } at || mine.Contains(g) && now - at >= RefreshAfter) return g;
        if (now < rollAt) return null;
        if (order.Count == 0) return null;
        var oldest = order.MinBy(g => SearchedAt(g)!.Value);
        rolled = now - SearchedAt(oldest)!.Value >= pace;
        return rolled ? oldest : null;
    }

    /// <summary>Runs until ct ends: the table's cells searched one after another (BackgroundNext). pages: his pages' Waystones now.</summary>
    public async Task RunBackgroundAsync(Func<IReadOnlyList<WaystoneStats>> pages, CancellationToken ct)
    {
        try
        {
            BackgroundSaid = "starts in a minute";
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
            string? lastProblem = null;
            var rollAt = DateTime.MinValue;
            while (!ct.IsCancellationRequested)
            {
                var now = DateTime.UtcNow;
                var next = BackgroundNext(pages(), now, rollAt, out var pace, out var rolled);
                if (next is not { } cell)
                {
                    BackgroundSaid = $"every cell searched; the oldest again in {(rollAt > now ? rollAt - now : pace).TotalMinutes:0} min";
                    await Task.Delay(TimeSpan.FromMinutes(1), ct); // his pages are looked at again each minute
                    continue;
                }
                BackgroundSaid = $"searching tier {cell.Tier} and up, {cell.Words}{(rolled ? " (the rolling refresh)" : "")}";
                try
                {
                    await RequestGuard.InBackground(BackgroundReserve, () => SearchAsync(cell, ct, fresh: true, reuse: true));
                    lastProblem = null;
                    if (rolled) rollAt = DateTime.UtcNow + pace;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    if (ex.Message != lastProblem) Log.Warn($"The Waystone table's background search stopped for 5 minutes ({cell.Words}): {ex.Message.TrimEnd('.')}.");
                    lastProblem = ex.Message;
                    BackgroundSaid = "waiting 5 minutes after an error";
                    await Task.Delay(TimeSpan.FromMinutes(5), ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Round 77: a fault outside one search (the order, his pages) is said in the log, not lost with the task.
            Log.Warn($"The Waystone table's background stopped: {ex.Message.TrimEnd('.')}.");
        }
        BackgroundSaid = "stopped";
    }
}

/// <summary>
/// The tracer (round 76). Dillon 12-18 08:31 UTC: "most of these waystones get corrupted. ... these numbers could change. But ultimately speaking, they're still
/// usually within this range. So in the case that they're out of the range, it sounds like we'll just do an individual search for them. And then maybe as long
/// as we put like a tracer on, we can keep track of the data."
/// CLAUDE'S READING (not his words): the tracer is a line for every Waystone priced - its numbers, whether it is corrupted, how it was priced (the table, its
/// own search, "at least") and, when it had its own search, what the table alone said - so how often the table misses, and what corruption does, can be
/// counted from the data (data/waystone-trace.jsonl; the Cli's waystones-trace counts it).
/// </summary>
public static class WaystoneTrace
{
    static readonly object Gate = new();
    static readonly System.Text.Json.JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string FileName => Paths.Data("waystone-trace.jsonl");

    /// <summary>One Waystone's line. tableOnly: the table's price alone (WaystonePricer.Settled tableOnly).</summary>
    public static void Write(Engine e, TradeItem? item, WaystoneStats s, WaystonePrice price, WaystonePrice? tableOnly)
    {
        try
        {
            var own = price.Search is { } search && search.Group == WaystonePricer.Wanted(s);
            var line = new JsonObject
            {
                ["at"] = DateTime.UtcNow.ToString("O"), ["league"] = e.Settings.League, ["tier"] = s.Tier, ["monsterRarity"] = s.MonsterRarity,
                ["effectiveness"] = s.Effectiveness, ["itemRarity"] = s.ItemRarity, ["packSize"] = s.PackSize, ["corrupted"] = item?.Corrupted,
                ["how"] = own ? "own search" : price.AtLeast ? "at least" : "table", ["ex"] = price.Ex, ["listed"] = price.FromSearch.Listed,
                ["cell"] = WaystonePricer.Foot(s).Words, ["tableEx"] = tableOnly?.Ex, ["tableAtLeast"] = tableOnly?.AtLeast, ["asGood"] = price.Asks?.Count,
                ["packCounted"] = WaystonePricer.PackSizeCounted,
            };
            lock (Gate) File.AppendAllText(Paths.EnsureParent(FileName), line.ToJsonString(Readable) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The Waystone tracer's line was not written ({ex.Message.TrimEnd('.')}).");
        }
    }
}
