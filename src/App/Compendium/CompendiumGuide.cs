using PoE2PriceTool.App.Campaign;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// THE CAMPAIGN HOOK: the campaign guide (Mobalytics' act pages, read by <see cref="GuideLoader"/>) shared between campaign mode and the Compendium's
/// Campaign sub-tab, so the four pages are read once per run of the app, whichever asks first.
///   <see cref="Offer"/>(guide) - campaign mode hands over the guide it has read; the Compendium shows it at once (its <see cref="Ready"/> event).
///   <see cref="GetAsync"/>() - the guide: the one offered, else read now through campaign mode's one read, CampaignMode.GuideTask (once; a second call
///   gets the same task).
///   <see cref="Current"/> - the guide when it is there, else null.
/// CLAUDE-CHOICE(compendium-guide-read): opening the Campaign sub-tab reads the guide when campaign mode has not (one hidden browser, about 20 s, as
/// campaign mode's own read) | IMPLIES: the zones' layout pictures and notes show without switching campaign mode on; check runs (TestMode) never read
/// it, so a check reaches no site.
/// THREADS: call from the window's thread (GuideLoader needs one); <see cref="Ready"/> is raised there.
/// </summary>
public static class CompendiumGuide
{
    static Task<Guide>? _reading;

    /// <summary>Every reading of the guide that ends (CampaignMode.GuideRead: the load at start's, campaign mode's, a later one of the acts still
    /// missing) reaches the Campaign tab, so it never keeps an older guide with fewer acts (Offer keeps a guide with acts over one without).</summary>
    static CompendiumGuide() => CampaignMode.GuideRead += Offer;

    public static Guide? Current { get; private set; }

    /// <summary>Raised when a guide arrives (offered or read).</summary>
    public static event Action<Guide>? Ready;

    /// <summary>Campaign mode's guide, once it has read the pages. A guide with acts replaces one without.</summary>
    public static void Offer(Guide guide)
    {
        if (guide.Acts.Count == 0 && Current is { Acts.Count: > 0 }) return;
        Current = guide;
        Ready?.Invoke(guide);
    }

    /// <summary>The guide: the one offered or read before, else read now (never throws but for cancellation - GuideLoader lists failed pages).</summary>
    public static Task<Guide> GetAsync()
    {
        if (Current is { Acts.Count: > 0 } known) return Task.FromResult(known);
        return _reading ?? Keep(ReadAsync());
    }

    /// <summary>The app's load at start (MainWindow.Preload.cs) reads the guide through campaign mode's one read (CampaignMode.GuideTask); a Compendium
    /// open meanwhile waits for that read instead of starting a second browser. Its guide is offered here when it comes.</summary>
    public static void Join(Task<Guide> reading)
    {
        if (Current is { Acts.Count: > 0 } || _reading is { IsCompleted: false }) return;
        Keep(JoinAsync(reading));
    }

    /// <summary>
    /// Keeps a read as the one in progress - unless it has already finished without acts (F4 of the round's check: a read that ended before it was
    /// kept ran its "try again" before being kept, and stayed for good), so the next open reads again.
    /// </summary>
    static Task<Guide> Keep(Task<Guide> reading)
    {
        _reading = reading;
        if (reading.IsCompleted && Current is not { Acts.Count: > 0 }) _reading = null;
        return reading;
    }

    static async Task<Guide> JoinAsync(Task<Guide> reading)
    {
        try
        {
            var guide = await reading;
            if (Current is not { Acts.Count: > 0 }) Offer(guide);
            return Current ?? guide;
        }
        finally
        {
            if (Current is not { Acts.Count: > 0 }) _reading = null;
        }
    }

    /// <summary>
    /// CLAUDE-CHOICE(compendium-guide-one-read): the Campaign tab's read goes through campaign mode's one read (CampaignMode.GuideTask), not a browser of
    /// its own | IMPLIES: the guide is read once per app run whichever asks first - the load at start, campaign mode or this tab (his app read it twice on
    /// 12-06: the Campaign tab at 17:03, campaign mode's switch-on at 17:34); a read that failed for some acts reads only those again at the next ask; the
    /// tab's state line no longer counts the acts as they are read (it says "reading the guide's four act pages (about 20 s) ..." until the read ends).
    /// </summary>
    static async Task<Guide> ReadAsync()
    {
        try
        {
            var guide = await CampaignMode.GuideTask();
            if (Current is not { Acts.Count: > 0 }) Offer(guide);
            return Current ?? guide;
        }
        finally
        {
            // A read that found no act may be tried again on the next open.
            if (Current is not { Acts.Count: > 0 }) _reading = null;
        }
    }
}
