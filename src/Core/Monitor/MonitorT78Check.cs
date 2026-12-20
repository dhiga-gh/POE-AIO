using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.Monitoring;

/// <summary>
/// Claude's checks of T78 (a listing that left is "gone" until it stayed away 6 h, then "sold"; sold prices in the listing's own currency) and T79
/// (every monitor asks sellers "any"; its first "any" run is a baseline). Called by the page in check runs only (TestMode: POE2PT_MONITOR_T78_CHECK,
/// POE2PT_MONITOR_T78_FILES); never in the player's app. Made-up sellers only; no request to the trade site (the search and fetch are stand-ins).
/// </summary>
public sealed partial class MonitorService
{
    /// <summary>
    /// The gone / sold fixture, through the app's own reader (ReadHistoryLines) and its sold cards' read (ReadRecentSold): four runs at 0, 1, 3 and 7 h.
    /// A (600 div), C (400 ex) and D (500 div) are listed at 0 h only; B (200 div) at 0 h, not at 1 h, back at 3 h; F (100 div) at every run. The divine
    /// is 387.41 ex at 0 h and 1 h, 383.41 ex after (his two rates of 12-07). Each line SAME or DIFFERENT.
    /// </summary>
    public static List<string> CheckGoneSold()
    {
        var lines = new List<string>();
        int same = 0, different = 0;
        void Say(string what, bool ok, string app, string expected)
        {
            if (ok) same++;
            else different++;
            lines.Add($"{what}: app {app}  |  expected {expected}  ->  {(ok ? "SAME" : "DIFFERENT")}");
        }
        var t0 = new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);
        MonitorListing L(string who, double amount, string currency, double divine, DateTime firstSeen) => new()
        {
            Id = "t78-" + who, Name = "Check Ring " + who, Lines = [$"Sapphire Ring | Check Ring {who} | item level 80 | Rare | not corrupted | quality 0 | 0 rune sockets",
                $"explicit: +{20 + who[0] - 'A'}% to Cold Resistance"],
            Amount = amount, Currency = currency, Ex = currency == "divine" ? amount * divine : amount, Account = $"CheckSeller{who}#9000", FirstSeen = firstSeen,
        };
        var plan = new (double Hours, string[] Who, double Divine)[] { (0, ["A", "B", "C", "D", "F"], 387.41), (1, ["F"], 387.41), (3, ["B", "F"], 383.41), (7, ["B", "F"], 383.41) };
        var prices = new Dictionary<string, (double, string)> { ["A"] = (600, "divine"), ["B"] = (200, "divine"), ["C"] = (400, "exalted"), ["D"] = (500, "divine"), ["F"] = (100, "divine") };
        // The runs as RunOnceAsync records them: compared with the run before using the memory, then folded.
        var memory = new MonitorMemory();
        MonitorRecord? previous = null;
        var fileLines = new List<string>();
        foreach (var (hours, who, divine) in plan)
        {
            var time = t0.AddHours(hours);
            var r = new MonitorRecord
            {
                Time = time, Monitor = "T78 check", League = "Standard", SearchId = "t78-check",
                Listings = who.Select(w => L(w, prices[w].Item1, prices[w].Item2, divine, time)).ToList(),
                Rates = new Dictionary<string, double> { ["divine"] = divine, ["exalted"] = 1 },
            };
            r.Total = r.Returned = r.Listings.Count;
            var c = previous is { } before ? Compare(before, r, memory) : null;
            r.Compared = c?.ToCounts();
            memory.Fold(r);
            fileLines.Add(JsonSerializer.Serialize(r, Json));
            previous = r;
        }
        var path = Path.Combine(Path.GetTempPath(), $"poe2pt-t78-check-{Environment.ProcessId}.jsonl");
        try
        {
            string State(int runs, out MonitorSummary s, out IReadOnlyList<MonitorSold> cards, out MonitorTrend? trend)
            {
                var read = ReadHistoryLines(fileLines.Take(runs), null);
                s = read.Summary;
                File.WriteAllLines(path, fileLines.Take(runs));
                cards = ReadRecentSold(path, 24);
                trend = read.History.Trend();
                var latest = read.Latest!.Time;
                string Pill(MonitorSold x) => $"{x.Listing.Name[^1]} {(MonitorMemory.StayedAway(x.GoneAt, latest) ? "sold" : "gone")} {Num(x.Listing.Amount ?? 0)} {x.Listing.Currency}";
                return $"sold {s.Sold}, gone {s.Waiting}, came back {s.FalseSales}; cards [{string.Join(", ", cards.OrderBy(x => x.Listing.Name).Select(Pill))}]; trend sold {trend?.Sold}";
            }
            var at1 = State(2, out var s1, out _, out _);
            Say("gone 1 h (after the 1 h run)", s1 is { Sold: 0, Waiting: 4 } && s1.Figures() is null && at1.Contains("[A gone 600 divine, B gone 200 divine, C gone 400 exalted, D gone 500 divine]") && at1.EndsWith("trend sold 0"),
                at1, "sold 0, gone 4 (A, B, C, D), cards all \"gone\", no figures, trend sold 0");
            var at3 = State(3, out var s3, out _, out _);
            Say("gone 3 h, B back after 2 h away (after the 3 h run)", s3 is { Sold: 0, Waiting: 3, FalseSales: 1 } && at3.Contains("[A gone 600 divine, C gone 400 exalted, D gone 500 divine]"),
                at3, "sold 0, gone 3, came back 1; B no card (back: never counted)");
            var at7 = State(4, out var s7, out var cards7, out var trend7);
            Say("gone 7 h (after the 7 h run)", s7 is { Sold: 3, Waiting: 0, FalseSales: 1 } && at7.Contains("[A sold 600 divine, C sold 400 exalted, D sold 500 divine]") && trend7?.Sold == 2,
                at7, "sold 3 (A, C, D), gone 0, came back 1; cards A, C, D \"sold\"; trend sold 2 (in divine)");
            var f = s7.Figures();
            var cardA = cards7.FirstOrDefault(x => x.Listing.Name.EndsWith('A'));
            Say("A's card price", cardA?.Listing.PriceText == "600 divine", cardA?.Listing.PriceText ?? "no card", "600 divine (its own price; the page writes it \"600 div\")");
            // Two currencies: C's 400 ex at the divine of the run that last saw it (387.41) - the same run's rate for both currencies.
            var mean = (600 + 500 + 400 / 387.41) / 3;
            var figures = f is null ? "none" : $"{f.Count} sold in {f.Currency}: average {f.Mean:0.###}, median {f.Median:0.###}, lowest {f.Lowest.PriceTextOf()}, highest {f.Highest.PriceTextOf()}, no rate {f.NoRate}";
            Say("the sold figures", f is not null && f.Currency == "divine" && Math.Abs(f.Mean - mean) < 1e-9 && f.Median == 500 && f.Lowest.PriceTextOf() == "400 exalted"
                    && f.Highest.PriceTextOf() == "600 divine" && f.NoRate == 0,
                figures, $"3 sold in divine: average {mean:0.###} (600, 500 and 400 ex / 387.41), median 500, lowest 400 exalted, highest 600 divine, no rate 0");
            var a = s7.SoldListings.First(l => l.Amount == 600);
            Say("A's figure, never through today's rate", f?.Highest.In("divine") == 600, $"{f?.Highest.In("divine")} divine; as it read before T78: {a.Ex / 383.41:0.0} div (its exalts at 387.41 over the latest 383.41)",
                "600 divine (before T78: 606.3)");
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
        // F1 (fix pass): a monitor stopped for 8 hours - A listed at 0 h, missing from the first run back at 8 h, then a run every hour. A is gone at
        // 8 h and stays gone until the run 6 h after it first was missed (14 h).
        {
            var mem = new MonitorMemory();
            MonitorRecord? prev = null;
            var fl = new List<string>();
            foreach (var h in new double[] { 0, 8, 9, 10, 11, 12, 13, 14 })
            {
                var time = t0.AddHours(h);
                var r = new MonitorRecord
                {
                    Time = time, Monitor = "T78 gap check", League = "Standard", SearchId = "t78-gap",
                    Listings = (h == 0 ? new[] { "A", "F" } : ["F"]).Select(w => L(w, prices[w].Item1, prices[w].Item2, 387.41, t0)).ToList(),
                    Rates = new Dictionary<string, double> { ["divine"] = 387.41, ["exalted"] = 1 },
                };
                r.Total = r.Returned = r.Listings.Count;
                var c = prev is { } before ? Compare(before, r, mem) : null;
                r.Compared = c?.ToCounts();
                mem.Fold(r);
                fl.Add(JsonSerializer.Serialize(r, Json));
                prev = r;
            }
            string At(int runs)
            {
                var s = ReadHistoryLines(fl.Take(runs), null).Summary;
                return $"{s.Sold} sold, {s.Waiting} gone";
            }
            var states = new[] { 2, 7, 8 }.Select(At).ToList();
            Say("a monitor stopped 8 h, A missing from the first run back", states[0] == "0 sold, 1 gone", $"after the 8 h run: {states[0]}", "0 sold, 1 gone");
            Say("then a run every hour", states[1] == "0 sold, 1 gone" && states[2] == "1 sold, 0 gone", $"after the 13 h run: {states[1]}; after the 14 h run: {states[2]}",
                "13 h: 0 sold, 1 gone; 14 h (6 h after the first miss): 1 sold, 0 gone");
            // Back within 6 h of the first miss, after the gap: a sighting 8 h old still matches.
            var mem2 = new MonitorMemory();
            var ra = new MonitorRecord { Time = t0, Listings = [L("A", 600, "divine", 387.41, t0), L("F", 100, "divine", 387.41, t0)] };
            var rb = new MonitorRecord { Time = t0.AddHours(8), Listings = [L("F", 100, "divine", 387.41, t0)] };
            var rc = new MonitorRecord { Time = t0.AddHours(10), Listings = [L("A", 600, "divine", 387.41, t0), L("F", 100, "divine", 387.41, t0)] };
            ra.Total = ra.Returned = 2; rb.Total = rb.Returned = 1; rc.Total = rc.Returned = 2;
            mem2.Fold(ra);
            rb.Compared = Compare(ra, rb, mem2).ToCounts();
            mem2.Fold(rb);
            var cc = Compare(rb, rc, mem2);
            Say("A back 2 h after the first miss (10 h after it was last seen)", cc.BackAfterGoneCount == 1 && cc.Count(MonitorComparison.New) == 0,
                $"{cc.BackAfterGoneCount} back after counted gone, {cc.Count(MonitorComparison.New)} new", "1 back after counted gone (not a sale), 0 new");
        }
        lines.Add($"done: {same} SAME, {different} DIFFERENT");
        return lines;
    }

    /// <summary>
    /// T79's check, through RunOnceAsync's whole path with the trade site's search and fetch answered by stand-ins (no request): a monitor whose search
    /// asks "available" (instant buyout and in person, online only) with three runs written before T79 (no Sellers) - W (600 div) listed 8 h ago and
    /// gone 7.5 h ago, P1-P5 at every run; then its first run now (sellers "any") finds P1-P5, five offline Q1-Q5 and W again; then a run that adds Q6.
    /// And a new monitor's first run. The query sent, the counts, the sales and the trend - each line SAME or DIFFERENT. Its data files go to the check's
    /// data folder (POE2PT_DATA), under names of their own.
    /// </summary>
    public static async Task<List<string>> CheckAnySellersAsync(Engine e)
    {
        var lines = new List<string>();
        int same = 0, different = 0;
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 })
            return ["not run: POE2PT_DATA is not set, and the check writes monitor files in the data folder (set it to a copy)"];
        void Say(string what, bool ok, string app, string expected)
        {
            if (ok) same++;
            else different++;
            lines.Add($"{what}: app {app}  |  expected {expected}  ->  {(ok ? "SAME" : "DIFFERENT")}");
        }
        Listing Answer(string id)
        {
            var n = id.Sum(ch => ch) % 50;
            var json = new JsonObject
            {
                ["id"] = id,
                ["listing"] = new JsonObject
                {
                    ["indexed"] = "2026-12-07T10:00:00Z",
                    ["account"] = new JsonObject { ["name"] = $"CheckSeller{id}#9{n:000}" },
                    ["price"] = new JsonObject { ["type"] = "~price", ["amount"] = id == "w" ? 600 : 100 + n, ["currency"] = "divine" },
                },
                ["item"] = new JsonObject
                {
                    ["baseType"] = "Dueling Wand", ["typeLine"] = "Dueling Wand", ["name"] = $"Check Bane {id}", ["ilvl"] = 80, ["frameType"] = 2,
                    ["explicitMods"] = new JsonArray($"+{20 + n}% to Cold Resistance"),
                },
            };
            return Listing.Parse(JsonDocument.Parse(json.ToJsonString()).RootElement)!;
        }
        var sent = new List<string>();
        var answerIds = new List<string>();
        var service = new MonitorService(e)
        {
            SaveChanges = false,
            CheckSearch = (_, body, _) =>
            {
                lock (sent) sent.Add(body["query"]?["status"]?["option"]?.GetValue<string>() ?? "none");
                return Task.FromResult(new SearchResult("t79-check", answerIds.Count, [.. answerIds]));
            },
            CheckFetch = (_, chunk, _) => Task.FromResult(chunk.Select(Answer).ToList()),
        };
        static string IdOf(string query)
        {
            using var packed = new MemoryStream();
            using (var gz = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(Encoding.UTF8.GetBytes(query));
            return Convert.ToBase64String(packed.ToArray()).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }
        var searchId = IdOf("""{"query":{"status":{"option":"available"},"type":"Dueling Wand","stats":[{"type":"and","filters":[]}]}}""");
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var spec = new MonitorSpec { Name = $"T79 any check {stamp}", League = "Standard", SearchId = searchId, On = false };
        var path = FileFor(spec);
        lines.Add($"the check's monitor file: {Path.GetFileName(path)} (the check's data folder); the search id asks \"{DecodeQuery(searchId)["status"]?["option"]}\"");
        Say("the query a run sends (old monitor's search)", QueryOf(searchId)["status"]?["option"]?.GetValue<string>() == AnySellers,
            QueryOf(searchId)["status"]?.ToJsonString() ?? "none", "{\"option\":\"any\"}");
        var built = JsonNode.Parse("""{"query":{"status":{"option":"available"},"type":"Dueling Wand"},"sort":{"price":"asc"}}""")!.AsObject();
        AskAnySellers(built);
        Say("the New monitor window's query", built["query"]?["status"]?["option"]?.GetValue<string>() == AnySellers && built["status"] is null,
            built.ToJsonString(), "its \"query\" asks {\"option\":\"any\"}");

        // Three runs written before T79 (no Sellers), as the runs of then recorded them.
        var now = DateTime.UtcNow;
        var memory = new MonitorMemory();
        MonitorRecord? previous = null;
        var old = new (double HoursAgo, string[] Ids)[] { (8, ["w", "p1", "p2", "p3", "p4", "p5"]), (7.5, ["p1", "p2", "p3", "p4", "p5"]), (1, ["p1", "p2", "p3", "p4", "p5"]) };
        var fileLines = new List<string>();
        var firstSeen = now.AddHours(-old[0].HoursAgo);
        foreach (var (ago, ids) in old)
        {
            var time = now.AddHours(-ago);
            var r = new MonitorRecord { Time = time, Monitor = spec.Name, League = spec.League, SearchId = searchId, Listings = ids.Select(id => service.ToRecord(Answer(id), firstSeen)).ToList() };
            r.Total = r.Returned = r.Listings.Count;
            r.Fetched = r.Listings.Count;
            r.Held = 0;
            var c = previous is { } before ? Compare(before, r, memory) : null;
            r.Compared = c?.ToCounts();
            memory.Fold(r);
            fileLines.Add(JsonSerializer.Serialize(r, Json));
            previous = r;
        }
        Paths.EnsureParent(path);
        await File.WriteAllLinesAsync(path, fileLines);
        var run = new MonitorRun { Spec = spec };
        await service.LoadHistoryAsync(run);
        var oldState = run.State;
        Say("before the switch", oldState.Summary is { Sold: 1, Waiting: 0 } && oldState.Latest?.Sellers is null,
            $"sold {oldState.Summary.Sold}, gone {oldState.Summary.Waiting}, sellers {oldState.Latest?.Sellers ?? "none"}", "sold 1 (W, gone 7.5 h ago), gone 0, sellers none");

        // The first "any" run: the 5 online, 5 offline and W.
        answerIds.AddRange(["p1", "p2", "p3", "p4", "p5", "q1", "q2", "q3", "q4", "q5", "w"]);
        var r1 = await service.RunOnceAsync(run);
        var c1 = run.State.Comparison;
        Say("the first any run's query", r1 is not null && sent.LastOrDefault() == AnySellers && r1.Sellers == AnySellers,
            $"sent {sent.LastOrDefault() ?? "nothing"}, record sellers {r1?.Sellers ?? "none"}{(r1 is null ? $", no run: {run.LastError}" : "")}", "sent any, record sellers any");
        Say("the first any run's counts", c1 is not null && c1.Count(MonitorComparison.New) == 0 && c1.Count(MonitorComparison.Baseline) == 5 && c1.Count(MonitorComparison.Stayed) == 6
                && c1.BackAfterGoneCount == 1 && c1.Count(MonitorComparison.Gone) == 0,
            c1 is null ? "none" : $"{c1.Count(MonitorComparison.New)} new, {c1.Count(MonitorComparison.Baseline)} baseline, {c1.Count(MonitorComparison.Stayed)} stayed (of them back {c1.BackCount}, counted gone before {c1.BackAfterGoneCount}), {c1.Count(MonitorComparison.Gone)} gone",
            "0 new, 5 baseline, 6 stayed (of them back 1 - W, counted gone before 1), 0 gone");
        Say("the first any run's sales", run.State.Summary is { Sold: 0, Waiting: 0, FalseSales: 1 } && run.RecentSold.Count == 0,
            $"sold {run.State.Summary.Sold}, gone {run.State.Summary.Waiting}, came back {run.State.Summary.FalseSales}, sold cards {run.RecentSold.Count}", "sold 0 (W back: not a sale), gone 0, came back 1, sold cards 0");
        var t1 = run.History.Trend();
        Say("the first any run's trend", t1 is not null && t1.SinceStart is null && t1.PerRead is null && t1.StartTime == r1?.Time,
            t1 is null ? "none" : $"since it started {t1.SinceStart?.ToString("0.0", CultureInfo.InvariantCulture) ?? "-"}, per read {t1.PerRead?.ToString("0.0", CultureInfo.InvariantCulture) ?? "-"}, start {(t1.StartTime == r1?.Time ? "this run" : t1.StartTime.ToString("O"))}",
            "since it started -, per read -, start this run (no move)");
        var line1 = r1 is null ? "none" : CountsLine(r1, c1);
        var from1 = Math.Max(0, line1.IndexOf("; ", StringComparison.Ordinal));
        Say("the first any run's counts line", line1.Contains("0 new, 5 first seen when the sellers became any (not new),", StringComparison.Ordinal),
            line1[from1..Math.Min(line1.Length, from1 + 110)], "\"... 0 new, 5 first seen when the sellers became any (not new), ...\"");

        // The run after: Q6 is new.
        answerIds.Add("q6");
        var r2 = await service.RunOnceAsync(run);
        var c2 = run.State.Comparison;
        Say("the run after", r2 is not null && c2 is not null && c2.Count(MonitorComparison.New) == 1 && c2.Count(MonitorComparison.Baseline) == 0 && c2.Count(MonitorComparison.Stayed) == 11,
            c2 is null ? $"none ({run.LastError})" : $"{c2.Count(MonitorComparison.New)} new, {c2.Count(MonitorComparison.Baseline)} baseline, {c2.Count(MonitorComparison.Stayed)} stayed",
            "1 new (Q6), 0 baseline, 11 stayed");
        var t2 = run.History.Trend();
        Say("the run after's trend", t2 is not null && t2.PerRead is not null && t2.StartTime == r1?.Time,
            t2 is null ? "none" : $"per read {t2.PerRead?.ToString("0.0", CultureInfo.InvariantCulture) ?? "-"}, start {(t2.StartTime == r1?.Time ? "the first any run" : t2.StartTime.ToString("O"))}",
            "per read a figure (both runs any), start the first any run");

        // A new monitor: its first run asks any, and has nothing to compare with.
        var freshId = IdOf("""{"query":{"status":{"option":"online"},"type":"Dueling Wand","stats":[{"type":"and","filters":[]}]}}""");
        var fresh = new MonitorRun { Spec = new MonitorSpec { Name = $"T79 new check {stamp}", League = "Standard", SearchId = freshId, On = false } };
        var rf = await service.RunOnceAsync(fresh);
        Say("a new monitor's first run", rf is not null && sent.LastOrDefault() == AnySellers && rf.Sellers == AnySellers && fresh.State.Comparison is null,
            $"sent {sent.LastOrDefault()}, record sellers {rf?.Sellers ?? "none"}, comparison {(fresh.State.Comparison is null ? "none" : "one")}", "sent any, record sellers any, comparison none");
        Say("the searches sent", sent.Count == 3 && sent.All(x => x == AnySellers), string.Join(",", sent), "any,any,any (one search a run, as before)");
        Say("the row's sellers", service.ShortSettings(searchId).EndsWith("sellers: " + AnySellersText, StringComparison.Ordinal), service.ShortSettings(searchId), $"\"..., sellers: {AnySellersText}\"");
        lines.Add($"done: {same} SAME, {different} DIFFERENT");
        return lines;
    }

/// <summary>
    /// T80's check, through RunOnceAsync with stand-ins (no request): listings o8 (in person, seller offline, listed 8 days ago), o6 (in person, offline,
    /// 6 days), n30 (in person, online, 30 days), b30 (instant buyout, offline, 30 days) and k (in person, online, 20 days). A monitor of 7 days: run 1;
    /// run 2, k's seller offline; run 3, k's seller online again. A monitor of 14 days: one run. Each line SAME or DIFFERENT.
    /// </summary>
    public static async Task<List<string>> CheckOfflineAsync(Engine e)
    {
        var lines = new List<string>();
        int same = 0, different = 0;
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 })
            return ["not run: POE2PT_DATA is not set, and the check writes monitor files in the data folder (set it to a copy)"];
        void Say(string what, bool ok, string app, string expected)
        {
            if (ok) same++;
            else different++;
            lines.Add($"{what}: app {app}  |  expected {expected}  ->  {(ok ? "SAME" : "DIFFERENT")}");
        }
        var online = new Dictionary<string, bool> { ["o8"] = false, ["o6"] = false, ["n30"] = true, ["b30"] = false, ["k"] = true };
        var days = new Dictionary<string, double> { ["o8"] = 8, ["o6"] = 6, ["n30"] = 30, ["b30"] = 30, ["k"] = 20 };
        var now = DateTime.UtcNow;
        Listing Answer(string id)
        {
            var n = id.Sum(ch => ch) % 50;
            var listing = new JsonObject
            {
                ["indexed"] = now.AddDays(-days[id]).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["account"] = online[id] ? new JsonObject { ["name"] = $"CheckSeller{id}#8{n:000}", ["online"] = new JsonObject() } : new JsonObject { ["name"] = $"CheckSeller{id}#8{n:000}" },
                ["price"] = new JsonObject { ["type"] = "~price", ["amount"] = 100 + n, ["currency"] = "divine" },
            };
            // An instant buyout listing has a hideout token and no whisper; an in-person one has the site's whisper text.
            if (id.StartsWith('b')) listing["hideout_token"] = "check-token";
            else listing["whisper"] = $"@CheckChar{id} Hi, I would like to buy your Check Bane {id}";
            var json = new JsonObject
            {
                ["id"] = id, ["listing"] = listing,
                ["item"] = new JsonObject
                {
                    ["baseType"] = "Dueling Wand", ["typeLine"] = "Dueling Wand", ["name"] = $"Check Bane {id}", ["ilvl"] = 80, ["frameType"] = 2,
                    ["explicitMods"] = new JsonArray($"+{20 + n}% to Cold Resistance"),
                },
            };
            return Listing.Parse(JsonDocument.Parse(json.ToJsonString()).RootElement)!;
        }
        // F3 (fix pass): in person = no hideout token, no fee, and a whisper.
        static Listing Kind(bool fee, bool whisper)
        {
            var listing = new JsonObject { ["account"] = new JsonObject { ["name"] = "CheckSellerF3#8000" }, ["price"] = new JsonObject { ["amount"] = 1, ["currency"] = "divine" } };
            if (fee) listing["fee"] = 120;
            if (whisper) listing["whisper"] = "@CheckCharF3 Hi, I would like to buy your Check Ring";
            var json = new JsonObject { ["id"] = "f3", ["listing"] = listing, ["item"] = new JsonObject { ["baseType"] = "Sapphire Ring", ["typeLine"] = "Sapphire Ring", ["frameType"] = 2 } };
            return Listing.Parse(JsonDocument.Parse(json.ToJsonString()).RootElement)!;
        }
        var kinds = $"fee + whisper: {(IsInPerson(Kind(true, true)) ? "in person" : "kept (instant buyout)")}; no fee + whisper: {(IsInPerson(Kind(false, true)) ? "in person" : "kept (instant buyout)")}; " +
                    $"neither: {(IsInPerson(Kind(false, false)) ? "in person" : "kept (instant buyout)")}";
        Say("in person or instant buyout", kinds == "fee + whisper: kept (instant buyout); no fee + whisper: in person; neither: kept (instant buyout)", kinds,
            "fee + whisper: kept (instant buyout); no fee + whisper: in person; neither: kept (instant buyout)");
        var ids = new List<string> { "o8", "o6", "n30", "b30", "k" };
        var service = new MonitorService(e)
        {
            SaveChanges = false,
            CheckSearch = (_, _, _) => Task.FromResult(new SearchResult("t80-check", ids.Count, [.. ids])),
            CheckFetch = (_, chunk, _) => Task.FromResult(chunk.Select(Answer).ToList()),
        };
        static string IdOf(string query)
        {
            using var packed = new MemoryStream();
            using (var gz = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(Encoding.UTF8.GetBytes(query));
            return Convert.ToBase64String(packed.ToArray()).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var seven = new MonitorRun { Spec = new MonitorSpec { Name = $"T80 seven check {stamp}", League = "Standard", On = false,
            SearchId = IdOf("""{"query":{"status":{"option":"available"},"type":"Dueling Wand","stats":[{"type":"and","filters":[]}]}}""") } };
        Say("a monitor's days when not set", seven.Spec.OfflineDays == 7 && JsonSerializer.Deserialize<MonitorConfig>("""{"monitors":[{"name":"old","searchId":"x"}]}""", Json)!.Monitors[0].OfflineDays == 7,
            $"{seven.Spec.OfflineDays}; an old monitors.json entry {JsonSerializer.Deserialize<MonitorConfig>("""{"monitors":[{"name":"old","searchId":"x"}]}""", Json)!.Monitors[0].OfflineDays}", "7; 7");
        string Ids(MonitorRecord? r) => r is null ? "no run" : $"kept [{string.Join(",", r.Listings.Select(l => l.Id))}], left out [{string.Join(",", r.LeftOut)}]";

        var r1 = await service.RunOnceAsync(seven);
        Say("7 days, run 1", r1 is not null && string.Join(",", r1.Listings.Select(l => l.Id)) == "o6,n30,b30,k" && string.Join(",", r1.LeftOut) == "o8",
            Ids(r1) + (r1 is null ? $" ({seven.LastError})" : ""), "kept [o6,n30,b30,k] (6 days offline in person; online 30 days; instant buyout offline 30 days; online 20 days), left out [o8] (in person, offline, 8 days)");
        Say("run 1's recorded kinds", r1 is not null && r1.Listings.First(l => l.Id == "b30") is { InPerson: false, SellerOnline: false } && r1.Listings.First(l => l.Id == "n30") is { InPerson: true, SellerOnline: true },
            r1 is null ? "no run" : string.Join(", ", r1.Listings.Select(l => $"{l.Id} in person {l.InPerson} online {l.SellerOnline}")), "b30 in person False online False; n30 in person True online True");

        online["k"] = false;
        var r2 = await service.RunOnceAsync(seven);
        var c2 = seven.State.Comparison;
        Say("run 2, k's seller offline (listed 20 days ago)", r2 is not null && c2 is not null && string.Join(",", r2.LeftOut.Order()) == "k,o8" && c2.Count(MonitorComparison.LeftOut) == 1
                && c2.Count(MonitorComparison.Gone) == 0 && seven.State.Summary.Gone == 0 && seven.RecentSold.Count == 0,
            c2 is null ? Ids(r2) : $"{Ids(r2)}; {c2.Count(MonitorComparison.LeftOut)} left out, {c2.Count(MonitorComparison.Gone)} gone; gone or sold since it started {seven.State.Summary.Gone}, sold cards {seven.RecentSold.Count}",
            "left out [k,o8]; 1 left out (k), 0 gone; gone or sold since it started 0, sold cards 0");
        var line2 = r2 is null ? "" : CountsLine(r2, c2);
        Say("run 2's counts line", line2.Contains("1 left out (seller offline, listed long ago: not gone)", StringComparison.Ordinal), line2[Math.Max(0, line2.IndexOf("; ", StringComparison.Ordinal))..Math.Min(line2.Length, Math.Max(0, line2.IndexOf("; ", StringComparison.Ordinal)) + 120)],
            "\"... 1 left out (seller offline, listed long ago: not gone), ...\"");

        online["k"] = true;
        var r3 = await service.RunOnceAsync(seven);
        var c3 = seven.State.Comparison;
        var kNow = r3?.Listings.FirstOrDefault(l => l.Id == "k");
        Say("run 3, k's seller online again", c3 is not null && c3.Count(MonitorComparison.New) == 0 && c3.Count(MonitorComparison.Stayed) == 4 && c3.BackCount == 0
                && kNow?.FirstSeen == r1?.Time && seven.History.Counts().Tracks == 4,
            c3 is null ? Ids(r3) : $"{Ids(r3)}; {c3.Count(MonitorComparison.New)} new, {c3.Count(MonitorComparison.Stayed)} stayed, {c3.BackCount} came back; k first seen {(kNow?.FirstSeen == r1?.Time ? "at run 1" : kNow?.FirstSeen.ToString("O"))}; tracks {seven.History.Counts().Tracks}",
            "kept [o6,n30,b30,k], left out [o8]; 0 new, 4 stayed, 0 came back; k first seen at run 1; tracks 4 (o8 never tracked)");
        // The data file read again as the app reads it: the same counts.
        var lines3 = CheckLiveFold(FileFor(seven.Spec), null);
        Say("the live-path check of its file", lines3.LastOrDefault()?.Contains(", 0 DIFFERENT; trend SAME; counts SAME", StringComparison.Ordinal) == true, lines3.LastOrDefault() ?? "none", "tracks N SAME, 0 DIFFERENT; trend SAME; counts SAME");

        var fourteen = new MonitorRun { Spec = new MonitorSpec { Name = $"T80 fourteen check {stamp}", League = "Standard", On = false, OfflineDays = 14, SearchId = seven.Spec.SearchId } };
        var r4 = await service.RunOnceAsync(fourteen);
        Say("14 days, run 1", r4 is not null && string.Join(",", r4.Listings.Select(l => l.Id)) == "o8,o6,n30,b30,k" && r4.LeftOut.Count == 0,
            Ids(r4), "kept [o8,o6,n30,b30,k] (o8's 8 days under 14), left out []");
        lines.Add($"done: {same} SAME, {different} DIFFERENT");
        return lines;
    }

    /// <summary>
    /// One of his monitor files as the app reads it (T78), counts only - no seller, no item name: the runs, the latest run's listings, the listings left
    /// and not come back, of them gone (less than 6 h before the latest run) and sold, those that came back, the sold cards by pill, and the sold figures'
    /// currency and count.
    /// </summary>
    public static string CheckFileGoneSold(string path, Func<string, double, double?>? rateNow)
    {
        if (!File.Exists(path)) return $"no file at {path}";
        var read = ReadHistory(path, rateNow);
        // T80: the runs' listings with an online state (written since T80), and of them those the 7-day filter would leave out at their run.
        int known = 0, wouldOut = 0, all = 0;
        foreach (var line in FileLines(path).Where(l => l.Length > 0))
        {
            var r = JsonSerializer.Deserialize<MonitorRecord>(line, Json);
            if (r is null) continue;
            foreach (var l in r.Listings) { all++; if (l.SellerOnline is not null) known++; if (LeftOutOffline(l, r.Time, MonitorSpec.DefaultOfflineDays)) wouldOut++; }
            wouldOut += r.LeftOut.Count;
        }
        var s = read.Summary;
        var latest = read.Latest?.Time;
        var cards = ReadRecentSold(path, 24);
        int goneCards = cards.Count(c => latest is not { } t || !MonitorMemory.StayedAway(c.GoneAt, t)), soldCards = cards.Count - goneCards;
        var f = s.Figures();
        var lastLeft = latest is { } lt ? cards.Where(c => !MonitorMemory.StayedAway(c.GoneAt, lt)).Select(c => $"{Num(c.Listing.Amount ?? 0)} {c.Listing.Currency} last seen {(lt - c.LastSeenAt).TotalHours:0.0} h before the latest run").ToList() : [];
        return $"offline filter: {known} of {all} listings read with an online state, {wouldOut} left out; " + $"{s.Runs} runs; latest run {read.Latest?.Listings.Count ?? 0} listings ({read.Latest?.Total ?? 0} listed); left and not back {s.Gone}: gone {s.Waiting}, sold {s.Sold}; came back {s.FalseSales}; " +
               $"cards {goneCards} gone, {soldCards} sold; figures {(f is null ? "none" : $"{f.Count} sold, in {f.Currency}, median {Num(f.Median)}")}" +
               (lastLeft.Count > 0 ? $"; left within the last 6 h, read as gone: {string.Join("; ", lastLeft)}" : "");
    }
}

/// <summary>The check's short price text of a listing left.</summary>
static class MonitorLeftText
{
    public static string PriceTextOf(this MonitorSummary.Left l) => l.Amount is { } a ? $"{MonitorService.Num(a)} {l.Currency}" : "no price";
}
