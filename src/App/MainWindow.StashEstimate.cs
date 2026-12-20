using PoE2PriceTool.Net;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App;

/// <summary>
/// What a pricing run of these tabs will cost, worked out once for both places that say it: the page's window before a run (ConfirmStashPricing) and the
/// agent's price_stash_tab, so the two always give the same numbers (the fresh check of the agent's part 2, F3). Dillon 12-06: "I would love for it to
/// estimate the total like trade searches basically that are going to be a result of the action you're doing. Because if we don't do that, I'm worried
/// we're going to like hit the trade search limit. And then we're going to be like locked out of the trade site for like 6 hours."
/// </summary>
public partial class MainWindow
{
    /// <summary>One 6-hour limit the run spends: its policy, its word ("searches", "fetches"), the guard's count of it and what the run needs of it.</summary>
    sealed record StashLimit(string Policy, string Word, RequestGuard.RuleStatus Rule, int Need)
    {
        public int Left => Math.Max(0, Rule.Allowed - Rule.Used);
    }

    /// <summary>The estimate: the counts, the time, the binding limit and the other one, whether the run passes a limit, how many items fit, the verdict
    /// line, the other limit's line and when the oldest counted request leaves the binding window.</summary>
    sealed record StashEstimate(int Items, int Count, int Searches, int Fetches, int Free, string Takes, string PaceNote, List<StashLimit> Limits,
        StashLimit? Binding, StashLimit? Second, bool Over, int Fit, string Verdict, string? SecondLine, string Oldest);

    StashEstimate MakeStashEstimate(IReadOnlyList<StashTab> tabs, StashPlan plan)
    {
        var limits = StashSearchLimits();
        var paceLine = limits.PaceLine;
        var searches = plan.Searches;
        // Up to one fetch per searched item: a search that finds anything fetches its first listings in one request (ItemPricer's Take(10)); a step-down
        // search that finds none fetches nothing, and the item's last search fetches once.
        // Round 64: an item of his shop is priced as the Price check page prices it, which reads up to 30 listings (plan.MoreFetches).
        var fetches = searches + plan.MoreFetches;
        var burst = plan.Pages || searches == plan.GroupSearches;
        var items = plan.Order.Count;
        var count = tabs.Sum(t => t.Items.Count);
        var now = DateTime.UtcNow;

        // The two 6-hour limits the run spends, searches and fetches (the review of 03, finding 1: his fetches stood at 628 of 999 when his searches
        // stood at 134 of 599, so a 400-search run would have stalled on fetches for hours while this window said "safe").
        // CLAUDE-CHOICE(binding-limit): the bar, the verdict and "frees at" are the limit with less room left (searches when the two are even); the other
        // limit is a line under the bar. | IMPLIES: the bar can be the fetch limit (999), while the counts above still count searches.
        var lim = new List<StashLimit>();
        if (limits.SixHour is { } six) lim.Add(new StashLimit(Policies.Search, "searches", six, searches));
        if (limits.FetchSixHour is { } fsix) lim.Add(new StashLimit(Policies.Fetch, "fetches", fsix, fetches));
        var binding = lim.Count == 0 ? null : lim.MinBy(l => l.Left - l.Need);
        var second = binding is { } b0 ? lim.FirstOrDefault(l => l.Policy != b0.Policy) : null;

        // How long: one search's time (the last run's measured pace, else the slower pace rule's share) times the searches; when a 6-hour limit holds
        // them, no sooner than the guard says they all fit (RequestGuard.RoomAt), for searches and fetches both.
        // CLAUDE-CHOICE(estimate-pace): the time is the searches times the last run's seconds per searched item (its last 10, as the progress line
        // measures them, without cache hits and with guard waits capped - pace-samples) when a run measured one within 2x of the pace rules' share either
        // way, else the share (5 minutes / 29 = about 10 s a search); a run past a 6-hour limit takes at least until the guard frees room for all of it,
        // and one larger than a limit's whole 6 hours reads "6 h or more". It says "about" and is an estimate. | IMPLIES: the first estimate after a
        // start is the limit's pace, the ones after a run the measured pace (the step-downs and other requests sharing the limits included).
        var share = limits.Share;
        double? measured = _stashPace is { } m && (share <= 0 || (m >= share / 2 && m <= share * 2)) ? m : null;
        // Round 60: a Waystone price list is a short burst of searches, so its time is when the limits let the last one out, not the pace of hours.
        var seconds = searches > 0 && burst ? WaystoneSeconds(searches, fetches) : searches * (measured ?? share);
        var tooMany = lim.Any(l => l.Need > l.Rule.Allowed);
        if (searches > 0 && !tooMany)
            foreach (var l in lim)
                seconds = Math.Max(seconds, (_e.Guard.RoomAt(l.Policy, l.Need, 0).AtUtc - now).TotalSeconds);
        var takes = searches == 0 ? "a moment" : tooMany ? "6 h or more" : StashDuration(seconds);
        var paceNote = searches == 0 ? "nothing to search: priced at once"
            : burst ? paceLine
            : measured is { } mp ? $"at the last run's pace ({mp:0} s a search), {paceLine}"
            : paceLine;
        // When the oldest request counted in the binding 6-hour window leaves it (RoomAt for one more than is left: the first that must leave).
        var oldest = "";
        if (binding is { } bo && bo.Rule.Used > 0 && bo.Left + 1 <= bo.Rule.Allowed
            && _e.Guard.RoomAt(bo.Policy, bo.Left + 1, 0) is { HeldBy: { Lockout: false } held } room && held.PeriodSec == bo.Rule.PeriodSec)
            oldest = $"the oldest of the {bo.Rule.Used:#,0} {bo.Word} frees at {room.AtUtc.ToLocalTime():HH:mm}";

        // The verdict: over a limit or safe, and how many items fit (the free items come first in the run's order, PriceOrder, then one search - and up to
        // one fetch - each: as many fit as the scarcer limit has left).
        var over = lim.Any(l => l.Need > l.Left);
        var roomLeft = lim.Count == 0 ? searches : lim.Min(l => l.Left);
        var fit = plan.Free.Count + roomLeft;
        var verdict = binding is not { } bind
            ? "The trade site's search limits are not known yet; the request guard keeps every search under them as they come in."
            : over && burst
                ? $"Passes the {(bind.Policy == Policies.Fetch ? "fetch" : "search")} limit: {bind.Rule.Used + bind.Need:#,0} of {bind.Rule.Allowed:#,0}. {bind.Left:#,0} {bind.Word} are left now; the run waits for the rest."
            : over
                ? $"Passes the {(bind.Policy == Policies.Fetch ? "fetch" : "search")} limit: {bind.Rule.Used + bind.Need:#,0} of {bind.Rule.Allowed:#,0}. {bind.Left:#,0} {bind.Word} are left, so {Math.Min(fit, items):#,0} of the {items:#,0} items fit now ({plan.Free.Count:#,0} without a search, {Math.Min(roomLeft, searches):#,0} with one)."
                : $"Safe: {bind.Rule.Used + bind.Need:#,0} of {bind.Rule.Allowed:#,0} {(bind.Policy == Policies.Fetch ? "fetches " : "")}after this, {bind.Left - bind.Need:#,0} left";
        var secondLine = second is not { } s2 ? null
            : s2.Policy == Policies.Fetch
                ? $"Fetches: {s2.Rule.Used:#,0} of {s2.Rule.Allowed:#,0} used in {Period(s2.Rule.PeriodSec)}, shared with the price monitors and Item search; this run fetches up to {s2.Need:#,0}, {s2.Left:#,0} left."
                : $"Searches: {s2.Rule.Used:#,0} of {s2.Rule.Allowed:#,0} used in {Period(s2.Rule.PeriodSec)}; this run adds {s2.Need:#,0}, {s2.Left:#,0} left.";
        return new StashEstimate(items, count, searches, fetches, plan.Free.Count, takes, paceNote, lim, binding, second, over, Math.Min(fit, items), verdict,
            secondLine, oldest);
    }
}
