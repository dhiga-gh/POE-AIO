using PoE2PriceTool.Clipboard;
using PoE2PriceTool.Data;

namespace PoE2PriceTool.Crafting;

/// <summary>
/// One modifier the chaos roller looks for: its words, its side ("prefix", "suffix" or "" for either), the trade stats of its lines (one, or a hybrid's
/// two or more - the same across explicit, fractured and desecrated lines) and the worst tier that counts (2 = "T2 or better").
/// </summary>
public sealed record ChaosWanted(string Label, string Generation, IReadOnlyList<string> StatKeys, int WorstTier)
{
    /// <summary>Each of the family's tiers as the dialog numbers them, with its lines' roll ranges "(a-b)" and its fixed numbers, each in order.</summary>
    public IReadOnlyList<(int Number, IReadOnlyList<(double Min, double Max)> Ranges, IReadOnlyList<double> Fixed)> TierNumbers { get; init; } = [];

    /// <summary>A modifier family as the affix picker's catalogue gives it (ModTiers / the game's files), at "T{worstTier} or better"; label: the words
    /// shown for it (its lines' words when null).</summary>
    public static ChaosWanted Of(ModFamily family, int worstTier, string? label = null) =>
        new(label ?? family.Shown, family.Generation, family.Lines.Select(l => l.Searchable ? l.StatKey : "").ToList(), worstTier)
        {
            TierNumbers = [.. family.Tiers.Select(t => NumbersOf(t.Number, t.Lines))],
        };

    /// <summary>"+# to maximum Life T2+" ("T1" alone for the best tier).</summary>
    public string Describe => $"{Label} T{WorstTier}{(WorstTier > 1 ? "+" : "")}";

    /// <summary>
    /// The family's tier (the dialog's number) whose numbers are the copied modifier's - its roll ranges from the advanced copy, or its fixed numbers
    /// when the copy shows none - or null when no tier of it has them (another family's modifier of the same trade stat, or no numbers known).
    /// Round 145, Dillon 12-30: "It says that this is T2, but this is T1 from my understanding" - his Kolr's Hunt gloves: the game's copy wrote
    /// 31(28-34)% increased Critical Hit Chance "(Tier: 2)", the top tier of the Kolr's Hunt group.
    /// </summary>
    public int? TierOf(CopiedMod m)
    {
        if (TierNumbers.Count == 0) return null;
        // The copy's roll ranges when it shows any (a ranged tier is told by its ranges); else its numbers against a tier with no range ("+2 to Level ...").
        var ranges = m.Lines.SelectMany(l => l.Ranges).ToList();
        var values = m.Lines.SelectMany(l => l.Values).ToList();
        foreach (var (number, tierRanges, tierFixed) in TierNumbers)
        {
            if (ranges.Count > 0)
            {
                if (tierRanges.Count == ranges.Count && tierRanges.Zip(ranges).All(p => Same(p.First.Min, p.Second.Min) && Same(p.First.Max, p.Second.Max)))
                    return number;
            }
            else if (tierRanges.Count == 0 && tierFixed.Count > 0 && tierFixed.Count == values.Count && tierFixed.Zip(values).All(p => Same(p.First, p.Second)))
                return number;
        }
        return null;
        static bool Same(double a, double b) => Math.Abs(a - b) < 0.001;
    }

    /// <summary>The numbers of a tier's lines as the catalogue writes them ("(28-34)% increased ...", "+2 to Level of ...", "Adds (3-5) to (7-9) ..."):
    /// each "(a-b)" a range (low to high, as the copy parser keeps them), each other number a fixed one, each in order.</summary>
    static (int, IReadOnlyList<(double Min, double Max)>, IReadOnlyList<double>) NumbersOf(int number, IReadOnlyList<string> lines)
    {
        var ranges = new List<(double, double)>();
        var fixedOnes = new List<double>();
        static double N(string t) => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var line in lines)
            foreach (System.Text.RegularExpressions.Match x in NumberPattern.Matches(line))
            {
                if (x.Groups[1].Success)
                {
                    var (a, b) = (N(x.Groups[1].Value), N(x.Groups[2].Value));
                    ranges.Add((Math.Min(a, b), Math.Max(a, b)));
                }
                else fixedOnes.Add(N(x.Groups[3].Value));
            }
        return (number, ranges, fixedOnes);
    }

    static readonly System.Text.RegularExpressions.Regex NumberPattern = new(@"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)|(\d+(?:\.\d+)?)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}

/// <summary>One wanted modifier found on the item: its lines as copied, its tier (the dialog's, by the copy's roll ranges; the game's own number when
/// ByGame), and whether that tier is good enough.</summary>
public sealed record ChaosFound(ChaosWanted Wanted, string Lines, int Tier, bool Enough, bool ByGame = false)
{
    /// <summary>"+118 to maximum Life (T2)"; "... (the game's T2)" when no tier of the dialog's had the copy's ranges.</summary>
    public string Text => ByGame ? $"{Lines} (the game's T{Tier})" : $"{Lines} (T{Tier})";
}

/// <summary>
/// The item's copied text judged against a target. Read: the text was an item copied with its tiers (the game's advanced copy, Ctrl+Alt+C); Problem says
/// why not. Found: every wanted modifier the item has, at any tier (Enough marks those at the tier asked or better); Hit: the target is met.
/// </summary>
public sealed record ChaosMatch(bool Read, bool Hit, IReadOnlyList<ChaosFound> Found, string BaseType, string Rarity, string Problem)
{
    public static ChaosMatch NotRead(string problem) => new(false, false, [], "", "", problem);

    /// <summary>The good enough lines ("+118 to maximum Life (T2)"), else "no match" - with the wanted ones below their tier after it.</summary>
    public string Lines
    {
        get
        {
            var enough = Found.Where(f => f.Enough).Select(f => f.Text).ToList();
            var low = Found.Where(f => !f.Enough).Select(f => $"{f.Text}, not T{f.Wanted.WorstTier}").ToList();
            var said = enough.Count > 0 ? string.Join("; ", enough) : "no match";
            return low.Count > 0 ? $"{said} ({string.Join("; ", low)})" : said;
        }
    }
}

/// <summary>
/// What the chaos roller stops on. Dillon 12-29 06:27 UTC: "I would love to build a feature to chaos slam bases while I have regular chaos orbs that
/// stops on a specific mod." - the modifiers he wants, each at a lowest tier, and whether any one of them is enough or all of them must be there.
/// </summary>
public sealed record ChaosTarget(IReadOnlyList<ChaosWanted> Wanted, bool All)
{
    /// <summary>"+# to maximum Life T2+ - any one".</summary>
    public string Describe => string.Join(", ", Wanted.Select(w => w.Describe)) + (Wanted.Count > 1 ? All ? " - all of them" : " - any one" : "");

    /// <summary>The copied text read as the price check reads it (CopiedItemParser, then CopiedItemReader.ToTradeItem for each line's trade stat) and judged.</summary>
    public ChaosMatch Match(string? text, Engine e)
    {
        if (CopiedItemParser.Parse(text) is not { } copied) return ChaosMatch.NotRead("the copy was not an item");
        if (e.Names is null || e.Stats is null) return ChaosMatch.NotRead("the app's data (item names, trade stats) is not loaded yet");
        var read = CopiedItemReader.ToTradeItem(copied, e);
        // Each copied line's trade stat, by the line itself (Parts: the copied lines behind each of the trade item's lines).
        var keyOf = new Dictionary<CopiedLine, string>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < read.Parts.Count && i < read.Item.Mods.Count; i++)
            foreach (var p in read.Parts[i])
                keyOf[p.Line] = read.Item.Mods[i].StatKey;
        return Match(copied, m => m.Lines.Select(l => keyOf.GetValueOrDefault(l, "")).ToList());
    }

    /// <summary>
    /// The judging itself, with each modifier's lines' trade stats given (keysOf; "" for a line no trade stat matched) - the check feeds it its own.
    /// CLAUDE-CHOICE(roller-match-by-stats): a wanted modifier is on the item when one of its prefixes or suffixes (explicit, fractured, desecrated or
    /// crafted) has exactly the wanted lines' trade stats, on the wanted side, and the game's own "(Tier: N)" is N or better | IMPLIES: a hybrid that
    /// carries the stat does not count for the one-line modifier (it has its own tier ladder), nor the reverse; a fractured line already there counts,
    /// so a target the item already meets stops before the first orb; a plain Ctrl+C (no tiers) is never judged.
    /// </summary>
    public ChaosMatch Match(CopiedItem copied, Func<CopiedMod, IReadOnlyList<string>> keysOf)
    {
        if (!copied.IsAdvanced) return ChaosMatch.NotRead("the copy has no tiers - it was not the game's advanced copy (Ctrl+Alt+C)");
        var found = new List<ChaosFound>();
        bool Fits(ChaosWanted w, CopiedMod m)
        {
            var want = w.StatKeys.Order(StringComparer.Ordinal).ToList();
            if (want.Count == 0 || want.Any(k => k.Length == 0)) return false;
            if (m.Generation is not ("prefix" or "suffix") || m.GameTier is not > 0 || m.Kind is not ("explicit" or "fractured" or "desecrated" or "crafted")) return false;
            if (w.Generation.Length > 0 && m.Generation != w.Generation) return false;
            return keysOf(m).Order(StringComparer.Ordinal).SequenceEqual(want, StringComparer.Ordinal);
        }
        foreach (var w in Wanted)
        {
            ChaosFound? best = null;
            foreach (var m in copied.Mods)
            {
                if (!Fits(w, m)) continue;
                // CLAUDE-CHOICE(roller-tier-by-range): the tier judged is the dialog's - the wanted family's tier whose roll ranges the copy shows; the
                // game's "(Tier: N)" only when no wanted family of that trade stat has the copy's ranges | IMPLIES: on an item with an augment's group
                // (Kolr's Hunt) the game numbers the base's and the group's tiers of one stat as one ladder (his Cataclysm Paw: 31(28-34)% crit chance
                // "(Tier: 2)", 25(22-27)% "(Tier: 4)", 19(15-19)% "(Tier: 7)"), while the dialog numbers each group's own - so T1 in the dialog is what
                // stops it; a roll whose ranges are another wanted family's counts only for that one. SUPERSEDES the game's tier alone (rounds 136-144).
                var mine = w.TierOf(m);
                if (mine is null && Wanted.Any(o => !ReferenceEquals(o, w) && Fits(o, m) && o.TierOf(m) is not null)) continue; // another wanted family's tier
                var tier = mine ?? m.GameTier!.Value;
                if (best is null || tier < best.Tier)
                    best = new ChaosFound(w, string.Join(" / ", m.Lines.Select(l => l.Text)), tier, tier <= w.WorstTier, mine is null);
            }
            if (best is not null) found.Add(best);
        }
        var enough = found.Count(f => f.Enough);
        var hit = Wanted.Count > 0 && (All ? enough == Wanted.Count : enough > 0);
        return new ChaosMatch(true, hit, found, copied.BaseType, copied.Rarity, "");
    }
}

/// <summary>A copied currency stack (Ctrl+C or Ctrl+Alt+C over it): whether it is a Chaos Orb, and how many the stack holds.</summary>
public static class ChaosOrbStack
{
    /// <summary>
    /// CLAUDE-CHOICE(roller-orb-names): the stack he points at counts as Chaos Orbs when its name is "Chaos Orb", "Greater Chaos Orb" or "Perfect Chaos
    /// Orb" | IMPLIES: any other currency (an Exalted Orb, an Orb of Annulment ...) under his first Space stops the roller before any click.
    /// </summary>
    public static readonly IReadOnlyList<string> Names = ["Chaos Orb", "Greater Chaos Orb", "Perfect Chaos Orb"];

    /// <summary>The orb's name when the text is a stack of Chaos Orbs, and its stack size; null when it is not.</summary>
    public static (string Name, int Stack)? Read(string? text)
    {
        if (CopiedItemParser.Parse(text) is not { } c || !c.Rarity.Equals("Currency", StringComparison.OrdinalIgnoreCase)) return null;
        var name = new[] { c.BaseType, c.TypeLine, c.Name }.FirstOrDefault(n => Names.Contains(n, StringComparer.Ordinal));
        return name is null ? null : (name, Math.Max(1, c.StackSize));
    }
}

/// <summary>
/// The game side of the roller, as the loop needs it: one orb on the item, the item's copied text, a wait, and his stop. The window app's is the real
/// mouse and keys (App/Overlay/ChaosRollerHands.cs); the check's is a list of made-up texts (Cli ChaosRollCheck).
/// </summary>
public interface IRollerHands
{
    /// <summary>He stopped it (his mouse or a key), or the app did: no more input from here.</summary>
    bool StopAsked { get; }

    /// <summary>One orb picked up and put on the item. False when it was not done: problem says why (null when it was his stop).</summary>
    bool UseOrb(out string? problem);

    /// <summary>The item's copied text (the game's advanced copy). Null with a problem when it could not be asked (the game left the front ...); null with
    /// no problem when no copy came.</summary>
    string? Copy(out string? problem);

    void Wait(int ms);

    /// <summary>An orb left the item unchanged: true when the hands take a fresh orb from the stack for it (round 143: the orb may have left the cursor
    /// while Shift was held); the loop then clicks again without counting the orb. False: the run ends as unchanged.</summary>
    bool TakeOrbAgain() => false;
}

/// <summary>Why a run ended.</summary>
public enum ChaosStop { Hit, HadItAlready, Unchanged, NoCopy, Limit, OutOfOrbs, Stopped, NotRead, OtherItem, Problem }

/// <summary>One copy judged: how many orbs had changed the item by then (0 = the item as it was at the start) and what the copy held.</summary>
public sealed record ChaosRollStep(int Orbs, ChaosMatch Match);

/// <summary>How a run ended: why, the orbs that changed the item, the last copy judged, and the words for the panel and the log.</summary>
public sealed record ChaosRollEnd(ChaosStop Why, int Orbs, ChaosMatch? Last, string Words);

/// <summary>
/// The waits the loop makes.
/// CLAUDE-CHOICE(roller-waits): 250 ms after the orb's click before the copy; when the copy is the same as before, 2 more copies 300 ms apart | IMPLIES:
/// a game frame or two to put the new modifier on the item; an item that still reads the same after about 1 s stops the run as "did not change".
/// </summary>
public sealed record ChaosTimings(int AfterOrbMs = 250, int RetryMs = 300, int Retries = 2);

/// <summary>
/// The chaos roller's loop, on any thread, its game side behind IRollerHands. Dillon 12-29 ~16:10 UTC: "Ideally, the app is doing the pressing on the
/// chaos orbs." The item is copied first (its start); then each orb: used, a wait, a copy - the same text as before is copied again (Retries more), still
/// the same stops the run; a hit stops it; the limit stops it; his stop stops it at once (before the next input). Each copy judged is raised (Rolled).
/// </summary>
public sealed class ChaosRollLoop(ChaosTarget target, int limit, Func<string, ChaosMatch> match, ChaosTimings? timings = null)
{
    readonly ChaosTimings _t = timings ?? new();

    /// <summary>Each copy judged, the start's first (on the loop's thread).</summary>
    public event Action<ChaosRollStep>? Rolled;

    public ChaosTarget Target => target;
    public int Limit => limit;

    /// <summary>
    /// The run. expectBase: the base the item must be (the price check's item; null for any). stack: how many orbs the stack he pointed at holds (null:
    /// not known) - the run stops before an orb it does not have.
    /// CLAUDE-CHOICE(roller-stop-before-empty): with the stack known, the run stops when it has used as many orbs as the stack held, before the next click |
    /// IMPLIES: the item is never clicked with an empty cursor (a left click with no orb would pick the item up); a stack he tops up meanwhile is not seen.
    /// CLAUDE-CHOICE(roller-same-base): every copy must be a rare of the base it started as; another base or rarity stops the run | IMPLIES: an item moved
    /// under the mouse, or another one put there, is never rolled on.
    /// </summary>
    public ChaosRollEnd Run(IRollerHands hands, string? expectBase = null, int? stack = null)
    {
        if (hands.StopAsked) return End(ChaosStop.Stopped, 0, null);
        var text = hands.Copy(out var problem);
        if (text is null)
            return hands.StopAsked ? End(ChaosStop.Stopped, 0, null)
                : problem is not null ? End(ChaosStop.Problem, 0, null, problem)
                : End(ChaosStop.NoCopy, 0, null, "no copy came from the game - is the mouse over the item?");
        var start = match(text);
        if (!start.Read) return End(ChaosStop.NotRead, 0, start, start.Problem);
        if (!start.Rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase))
            return End(ChaosStop.OtherItem, 0, start, $"the item under the mouse is {(start.Rarity.Length > 0 ? start.Rarity.ToLowerInvariant() : "not rare")}, not rare");
        if (expectBase is { Length: > 0 } && !start.BaseType.Equals(expectBase, StringComparison.Ordinal))
            return End(ChaosStop.OtherItem, 0, start, $"the item under the mouse is a {start.BaseType}, not the {expectBase} you price-checked");
        Rolled?.Invoke(new ChaosRollStep(0, start));
        if (start.Hit) return End(ChaosStop.HadItAlready, 0, start);

        var orbs = 0;
        var last = text;
        var lastMatch = start;
        while (true)
        {
            if (orbs >= limit) return End(ChaosStop.Limit, orbs, lastMatch);
            if (stack is { } s && orbs >= s) return End(ChaosStop.OutOfOrbs, orbs, lastMatch);
            if (hands.StopAsked) return End(ChaosStop.Stopped, orbs, lastMatch);
            if (!hands.UseOrb(out problem))
                return hands.StopAsked || problem is null ? End(ChaosStop.Stopped, orbs, lastMatch) : End(ChaosStop.Problem, orbs, lastMatch, problem);
            if (hands.StopAsked) return End(ChaosStop.Stopped, orbs, lastMatch, "the last orb's roll was not read");
            hands.Wait(_t.AfterOrbMs);
            string? now;
            var again = false;
            for (var tries = 0; ; tries++)
            {
                if (hands.StopAsked) return End(ChaosStop.Stopped, orbs, lastMatch, "the last orb's roll was not read");
                now = hands.Copy(out problem);
                if (now is null && problem is not null)
                    return hands.StopAsked ? End(ChaosStop.Stopped, orbs, lastMatch, "the last orb's roll was not read") : End(ChaosStop.Problem, orbs, lastMatch, problem);
                if (now is not null && now != last) break;
                if (tries >= _t.Retries)
                {
                    // Round 143: an orb clicked with Shift held that left the item as it was - the hands may take a fresh orb from the stack (once a run).
                    if (now is not null && !hands.StopAsked && hands.TakeOrbAgain())
                    {
                        again = true;
                        break;
                    }
                    return now is null ? End(ChaosStop.NoCopy, orbs, lastMatch, "no copy came from the game after the orb - did the item move?")
                        : End(ChaosStop.Unchanged, orbs, lastMatch);
                }
                hands.Wait(_t.RetryMs);
            }
            if (again) continue; // the orb not counted: the item did not change
            orbs++;
            var m = match(now);
            if (!m.Read) return End(ChaosStop.NotRead, orbs, m, m.Problem);
            if (!m.BaseType.Equals(start.BaseType, StringComparison.Ordinal) || !m.Rarity.Equals(start.Rarity, StringComparison.OrdinalIgnoreCase))
                return End(ChaosStop.OtherItem, orbs, m, $"the item under the mouse changed to a {m.Rarity.ToLowerInvariant()} {m.BaseType}");
            (last, lastMatch) = (now, m);
            Rolled?.Invoke(new ChaosRollStep(orbs, m));
            if (m.Hit) return End(ChaosStop.Hit, orbs, m);
        }
    }

    ChaosRollEnd End(ChaosStop why, int orbs, ChaosMatch? last, string? detail = null)
    {
        var words = why switch
        {
            ChaosStop.Hit => $"HIT: {string.Join("; ", last!.Found.Where(f => f.Enough).Select(f => f.Text))}",
            ChaosStop.HadItAlready => $"The item has it already: {string.Join("; ", last!.Found.Where(f => f.Enough).Select(f => f.Text))} - no orb used",
            ChaosStop.Unchanged => "The item did not change: out of Chaos Orbs, or the orb or the item moved",
            ChaosStop.Limit => $"Stopped after {limit} orb{(limit == 1 ? "" : "s")}, the limit - no hit",
            ChaosStop.OutOfOrbs => $"The stack's {orbs} orb{(orbs == 1 ? "" : "s")} used - no hit",
            ChaosStop.Stopped => "Stopped by you",
            _ => "Stopped",
        };
        if (detail is { Length: > 0 }) words += why is ChaosStop.Stopped or ChaosStop.Problem or ChaosStop.NotRead or ChaosStop.OtherItem or ChaosStop.NoCopy ? $": {detail}" : $" ({detail})";
        return new ChaosRollEnd(why, orbs, last, words);
    }
}

/// <summary>
/// The game side of the roller by hand (round 148): he picks the orb up and clicks the item himself; the app holds Shift, reads the item after each of
/// his clicks and lets Shift go on a hit. The window app's is the real keys and his mouse (App/Overlay/ChaosRollerHands.cs); the check's is a list of
/// made-up texts (Cli ChaosRollCheck).
/// </summary>
public interface IHandRollerHands
{
    /// <summary>He stopped it (a key), or the app did: no more input from here.</summary>
    bool StopAsked { get; }

    /// <summary>The item's copied text (the game's advanced copy, under the pointer). Null with a problem when it could not be asked (the game left the
    /// front ...); null with no problem when no copy came.</summary>
    string? Copy(out string? problem);

    void Wait(int ms);

    /// <summary>Shift put down and held; his clicks are watched from here. False when it was not done: problem says why (null when it was his stop).</summary>
    bool HoldShift(out string? problem);

    /// <summary>Waits for his next click on the item (it reaches the game; his next clicks are held back until <see cref="ClickRead"/>). False when he
    /// stopped it (why null), or the run should end (why: no click in time, the game left the front).</summary>
    bool WaitForClick(out string? why);

    /// <summary>The last click is read: his next click reaches the game again.</summary>
    void ClickRead();

    /// <summary>Shift let go, if the app holds it.</summary>
    void LetGoOfShift();
}

/// <summary>
/// The chaos roller by hand (round 148). Dillon 12-31 23:50 UTC: "Could you build out a feature in for chaos spamming where I want to do it manually, but
/// what you do is that you control a shift button. So when I actually hit the mod, you basically unselect shift so that I can't click it anymore."
/// The item is copied first (its start, as the app's own roller does); then Shift is held, and after each of his clicks the item is copied (the same
/// text as before is copied again, Retries more) and judged: a hit lets Shift go at once, before anything else, and his clicks stay held back (the
/// hands' hit wait); the limit lets it go too. A click that left the item as it was, or a copy of something else, is not counted and the run goes on.
/// Shift is let go at every end. Each copy judged is raised (Rolled), each click not counted too (Skipped).
/// </summary>
public sealed class ChaosHandLoop(ChaosTarget target, int limit, Func<string, ChaosMatch> match, ChaosTimings? timings = null)
{
    /// <summary>
    /// CLAUDE-CHOICE(hand-waits): 250 ms after his click before the copy; when it is the same as before, one more copy 250 ms later | IMPLIES: about 0.4 s
    /// a click while the app reads the item (his clicks in that time are held back); a click that changed nothing costs about 0.6 s and is not counted.
    /// </summary>
    public static readonly ChaosTimings HandTimings = new(AfterOrbMs: 250, RetryMs: 250, Retries: 1);

    readonly ChaosTimings _t = timings ?? HandTimings;

    public ChaosTarget Target => target;
    public int Limit => limit;

    /// <summary>Each copy judged, the start's first (on the loop's thread).</summary>
    public event Action<ChaosRollStep>? Rolled;

    /// <summary>A click not counted, and why (the item did not change, no copy came, the copy was another item).</summary>
    public event Action<string>? Skipped;

    /// <summary>His clicks not counted this run.</summary>
    public int SkippedClicks { get; private set; }

    /// <summary>
    /// The run. expectBase: the base the item must be (the price check's item; null for any).
    /// CLAUDE-CHOICE(hand-limit-counts-changes): "Stop after N orbs" counts his clicks that changed the item; at N Shift is let go | IMPLIES: a click that
    /// changed nothing (no orb on the cursor, a click beside the item) is not counted.
    /// </summary>
    public ChaosRollEnd Run(IHandRollerHands hands, string? expectBase = null)
    {
        try
        {
            if (hands.StopAsked) return End(ChaosStop.Stopped, 0, null);
            var text = hands.Copy(out var problem);
            if (text is null)
                return hands.StopAsked ? End(ChaosStop.Stopped, 0, null)
                    : problem is not null ? End(ChaosStop.Problem, 0, null, problem)
                    : End(ChaosStop.NoCopy, 0, null, "no copy came from the game - is the mouse over the item?");
            var start = match(text);
            if (!start.Read) return End(ChaosStop.NotRead, 0, start, start.Problem);
            if (!start.Rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase))
                return End(ChaosStop.OtherItem, 0, start, $"the item under the mouse is {(start.Rarity.Length > 0 ? start.Rarity.ToLowerInvariant() : "not rare")}, not rare");
            if (expectBase is { Length: > 0 } && !start.BaseType.Equals(expectBase, StringComparison.Ordinal))
                return End(ChaosStop.OtherItem, 0, start, $"the item under the mouse is a {start.BaseType}, not the {expectBase} you price-checked");
            Rolled?.Invoke(new ChaosRollStep(0, start));
            if (start.Hit) return End(ChaosStop.HadItAlready, 0, start);
            if (!hands.HoldShift(out problem))
                return hands.StopAsked || problem is null ? End(ChaosStop.Stopped, 0, start) : End(ChaosStop.Problem, 0, start, problem);
            _held = true;

            var orbs = 0;
            var last = text;
            var lastMatch = start;
            while (true)
            {
                if (orbs >= limit)
                {
                    hands.LetGoOfShift();
                    return End(ChaosStop.Limit, orbs, lastMatch);
                }
                if (hands.StopAsked) return End(ChaosStop.Stopped, orbs, lastMatch);
                if (!hands.WaitForClick(out var why))
                    return hands.StopAsked || why is null ? End(ChaosStop.Stopped, orbs, lastMatch) : End(ChaosStop.Problem, orbs, lastMatch, why);
                hands.Wait(_t.AfterOrbMs);
                string? now = null;
                for (var tries = 0; ; tries++)
                {
                    if (hands.StopAsked) return End(ChaosStop.Stopped, orbs, lastMatch, "the last click's roll was not read");
                    now = hands.Copy(out problem);
                    if (now is null && problem is not null)
                        return hands.StopAsked ? End(ChaosStop.Stopped, orbs, lastMatch, "the last click's roll was not read") : End(ChaosStop.Problem, orbs, lastMatch, problem);
                    if ((now is not null && now != last) || tries >= _t.Retries) break;
                    hands.Wait(_t.RetryMs);
                }
                if (now is null || now == last)
                {
                    Skip(now is null ? "no copy came after the click" : "the item did not change (no orb on the cursor, or the click was beside the item)");
                    hands.ClickRead();
                    continue;
                }
                var m = match(now);
                if (!m.Read || !m.BaseType.Equals(start.BaseType, StringComparison.Ordinal) || !m.Rarity.Equals(start.Rarity, StringComparison.OrdinalIgnoreCase))
                {
                    // CLAUDE-CHOICE(hand-other-copy-skipped): a copy that is not the item (not read, another base or rarity) is not counted and the run goes
                    // on, Shift held | IMPLIES: the app's roller stops on it (it clicks for him); by hand the click was his own, and his next click is read.
                    Skip(!m.Read ? $"the copy was not read ({m.Problem})" : $"the copy under the pointer was a {m.Rarity.ToLowerInvariant()} {m.BaseType}, not the item");
                    hands.ClickRead();
                    continue;
                }
                orbs++;
                (last, lastMatch) = (now, m);
                if (m.Hit)
                {
                    // Shift let go first - before the step is shown and before his clicks are let through again (they are not: the hit wait holds them).
                    hands.LetGoOfShift();
                    Rolled?.Invoke(new ChaosRollStep(orbs, m));
                    return End(ChaosStop.Hit, orbs, m);
                }
                Rolled?.Invoke(new ChaosRollStep(orbs, m));
                hands.ClickRead();
            }
        }
        finally { hands.LetGoOfShift(); }
    }

    // Shift was put down this run: the end's words say it was let go.
    bool _held;

    void Skip(string why)
    {
        SkippedClicks++;
        Skipped?.Invoke(why);
    }

    ChaosRollEnd End(ChaosStop why, int orbs, ChaosMatch? last, string? detail = null)
    {
        var words = why switch
        {
            ChaosStop.Hit => $"HIT: {string.Join("; ", last!.Found.Where(f => f.Enough).Select(f => f.Text))}",
            ChaosStop.HadItAlready => $"The item has it already: {string.Join("; ", last!.Found.Where(f => f.Enough).Select(f => f.Text))}",
            ChaosStop.Limit => $"{limit} orb{(limit == 1 ? "" : "s")} changed it, the limit - no hit",
            ChaosStop.Stopped => "Stopped by you",
            _ => "Stopped",
        };
        if (detail is { Length: > 0 }) words += $": {detail}";
        if (_held) words += " - Shift let go";
        return new ChaosRollEnd(why, orbs, last, words);
    }
}
