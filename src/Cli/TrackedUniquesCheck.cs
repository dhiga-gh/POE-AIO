using System.Globalization;
using PoE2PriceTool;
using PoE2PriceTool.Pricing;

/// <summary>
/// uniques-check: the title bar's Headhunter and Mageblood prices (TrackedUniques, round 52) without a trade request: the two searches as they would be
/// sent, two prices put in one hour and read back from the files, finished days folded, and the change and pace of made-up prices against what they must
/// be. It writes price-history files, so it runs only on a copy of the data folder (POE2PT_DATA set).
/// </summary>
static class TrackedUniquesCheck
{
    public static int Run(Engine e)
    {
        if (Environment.GetEnvironmentVariable("POE2PT_DATA") is not { Length: > 0 }) { Console.WriteLine("POE2PT_DATA is not set: this check writes files, so it runs on a copy of the data folder only."); return 1; }
        var bad = 0;
        void Say(string what, bool ok, string got) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {got}"); if (!ok) bad++; }
        static string N(double? v) => v?.ToString("0.####", CultureInfo.InvariantCulture) ?? "none";

        foreach (var name in TrackedUniques.All)
        {
            var q = e.TrackedUniques.QueryFor(name).ToJsonString();
            Say($"{name}'s search", q.Contains($"\"name\":\"{name}\"") && q.Contains("\"corrupted\":{\"option\":\"false\"}") && q.Contains("\"price\":\"asc\""), q);
        }
        // Round 130 (his 12-28 "let's make it so you can toggle them in the settings"): Temporalis is on two bases, so its search names the unique alone;
        // the uniques switched off in Settings are left out of the searches and the title bar (On). Settings are changed in memory only and put back.
        var temporalis = e.TrackedUniques.QueryFor("Temporalis").ToJsonString();
        Say("Temporalis on its two bases, searched by name", (e.TradeItems?.UniqueBasesOf("Temporalis").Count ?? 0) != 1 ? !temporalis.Contains("\"type\"") : temporalis.Contains("\"type\""),
            $"bases {string.Join(" / ", e.TradeItems?.UniqueBasesOf("Temporalis") ?? [])}");
        var wasOff = e.Settings.TrackedUniquesOff;
        e.Settings.TrackedUniquesOff = [];
        var allOn = string.Join(", ", e.TrackedUniques.On);
        e.Settings.TrackedUniquesOff = ["mageblood"];
        var oneOff = string.Join(", ", e.TrackedUniques.On);
        e.Settings.TrackedUniquesOff = [.. TrackedUniques.All];
        var noneOn = e.TrackedUniques.On.Count;
        e.Settings.TrackedUniquesOff = wasOff;
        Say("the switches", allOn == "Headhunter, Mageblood, Temporalis" && oneOff == "Headhunter, Temporalis" && noneOn == 0, $"all on: {allOn}; Mageblood off: {oneOff}; all off: {noneOn} on");

        const string League = "uniques-check";
        var hour = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.UtcNow.Day, DateTime.UtcNow.Hour, 0, 0, DateTimeKind.Utc);
        var h = PriceHistory.Load(League, "uniques-");
        string a = TrackedUniques.IdOf("Headhunter"), b = TrackedUniques.IdOf("Mageblood");
        // three finished days and today, an hour at a time, the two names one after the other as their searches come in
        for (var i = 80; i >= 0; i--)
        {
            h.Merge(hour.AddHours(-i), new Dictionary<string, double> { [a] = 60000 + (80 - i) * 10, [CurrencyRates.DivineId] = 200 });
            h.Merge(hour.AddHours(-i), new Dictionary<string, double> { [b] = 50000, [a] = 1, [CurrencyRates.DivineId] = 999 }); // the hour's own are kept
        }
        var back = PriceHistory.Load(League, "uniques-");
        var hh = back.Hourly(a);
        Say("hours read back", hh.Count == 81 && back.Hourly(b).Count == 81, $"{hh.Count} and {back.Hourly(b).Count} of 81");
        Say("an hour's first price is kept", hh[^1].Ex == 60800 && hh[^1].DivineEx == 200, $"{N(hh[^1].Ex)} ex, a divine {N(hh[^1].DivineEx)} ex");
        Say("the hour is known", back.HasHour(hour, a) && !back.HasHour(hour.AddHours(1), a) && !back.HasHour(hour, "unique:Nimis"), "has it, not the next, not another name");
        Say("finished days folded", back.Daily(a).Count >= 4 && back.Daily(a)[^1].Partial, $"{back.Daily(a).Count} days, the last still filling");
        Say("another file than the currencies'", PriceHistory.Load(League).Hourly(a).Count == 0, "none of it in hours.jsonl");

        var points = hh.Select(p => (p.Local, p.Ex / p.DivineEx)).ToList();
        var day = TrackedUniques.StepOver(points, TimeSpan.FromHours(24));
        Say("24 hours' change", day is { Over.TotalHours: 24 } && Math.Abs(day.Share - (304 / 302.8 - 1)) < 1e-9, $"{N(day?.Was)} to {N(day?.Now)} over {N(day?.Over.TotalHours)} h");
        var pace = TrackedUniques.PaceOf(points);
        Say("the pace", pace is not null && Math.Abs(pace.PerDay - 1.2) < 1e-6, $"{N(pace?.PerDay)} div a day (made up at 1.2)");
        Say("one odd hour does not set it", TrackedUniques.PaceOf([.. points.Take(80), (points[80].Local, 400)]) is { } odd && odd.PerDay is > 1.2 and < 12, N(TrackedUniques.PaceOf([.. points.Take(80), (points[80].Local, 400)])?.PerDay) + " with the last hour at 400");
        Say("too few to say", TrackedUniques.PaceOf(points.Take(3).ToList()) is null && TrackedUniques.StepOver(points.Take(1).ToList(), TimeSpan.FromHours(24), orOldest: true) is null, "no pace from 3 prices, no change from 1");
        Say("the oldest stands in for a day", TrackedUniques.StepOver(points.Take(4).ToList(), TimeSpan.FromHours(24), orOldest: true) is { Over.TotalHours: 3 } && TrackedUniques.StepOver(points.Take(4).ToList(), TimeSpan.FromHours(24)) is null, "over 3 hours, and none when not asked for");
        Console.WriteLine(bad == 0 ? "all pass" : $"{bad} FAILED");
        return bad == 0 ? 0 : 1;
    }
}
