using PoE2PriceTool;
using PoE2PriceTool.Crafting;
using PoE2PriceTool.Data;

/// <summary>
/// chaos-roll-check (round 136): the chaos roller's judging and its loop (Core ChaosRoll) on made-up rings copied in the game's advanced copy (Ctrl+Alt+C,
/// each modifier's header with its tier). Dillon 12-29 06:27 UTC: "I would love to build a feature to chaos slam bases while I have regular chaos orbs
/// that stops on a specific mod." The wanted modifiers are the Sapphire Ring's from the catalogue the dialog lists (ModTiers.FamiliesFor), found here by
/// their trade stats (written here on their own, as data/cache/trade-stats.json has them). The loop runs on a made-up game: a list of the item's copies,
/// one more each orb - no mouse, no key, no clipboard, no trade request (the engine's start is every engine command's). Exit 1 on any FAIL.
/// </summary>
static class ChaosRollCheck
{
    const string Base = "Sapphire Ring", LifeKey = "stat_3299347043", FireKey = "stat_3372524247";

    public static int Run(Engine e)
    {
        var bad = 0;
        void Say(string what, bool ok, string got)
        {
            Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {what}: {got}");
            if (!ok) bad++;
        }
        if (e.ModTiers is null || e.Names is null)
        {
            Console.WriteLine("FAIL RePoE's mod tiers or the item names are not loaded (data/cache/repoe-mods.min.json): nothing to check");
            return 1;
        }
        IReadOnlyList<ModFamily> families = e.Names.Tags(Base) is { } tags ? e.ModTiers.FamiliesFor(tags, Base) : [];
        ModFamily? Family(string gen, string key) => families.FirstOrDefault(f => f.Generation == gen && f.Lines.Count == 1 && f.Lines[0].Searchable && f.Lines[0].StatKey == key);
        var lifeFamily = Family("prefix", LifeKey);
        var fireFamily = Family("suffix", FireKey);
        Say("the ring's life prefix is in the catalogue", lifeFamily is not null, lifeFamily is null ? "not found" : $"\"{lifeFamily.Shown}\", {lifeFamily.Tiers.Count} tiers");
        Say("the ring's fire resistance suffix is in the catalogue", fireFamily is not null, fireFamily is null ? "not found" : $"\"{fireFamily.Shown}\", {fireFamily.Tiers.Count} tiers");
        if (lifeFamily is null || fireFamily is null) return 1;
        ChaosWanted Life(int t) => ChaosWanted.Of(lifeFamily, t);
        ChaosWanted Fire(int t) => ChaosWanted.Of(fireFamily, t);

        // ---- the judging ----
        Console.WriteLine("-- the judging (ChaosTarget.Match)");
        var lifeT2 = new ChaosTarget([Life(2)], All: false);
        Say("the target's words", lifeT2.Describe == $"{lifeFamily.Shown} T2+", lifeT2.Describe);
        foreach (var (tier, hit) in new[] { (3, false), (2, true), (1, true) })
        {
            var m = lifeT2.Match(Ring(LifeLine(tier), Filler(1)), e);
            Say($"life T2 wanted, the ring has life T{tier}: {(hit ? "a hit" : "no hit")}", m.Read && m.Hit == hit && m.Found.Count == 1 && m.Found[0].Tier == tier,
                $"read {m.Read}, hit {m.Hit}, {m.Lines}{(m.Problem.Length > 0 ? " - " + m.Problem : "")}");
        }
        var none = lifeT2.Match(Ring(Filler(1)), e);
        Say("life T2 wanted, the ring has no life: no hit, nothing found", none.Read && !none.Hit && none.Found.Count == 0, none.Lines);
        var plain = lifeT2.Match(PlainRing(), e);
        Say("a plain copy (no tiers) is not judged", !plain.Read, plain.Problem);
        var wrongSide = new ChaosTarget([new ChaosWanted("life as a suffix", "suffix", [LifeKey], 2)], All: false).Match(Ring(LifeLine(1)), e);
        Say("life wanted as a suffix, the ring has it as a prefix: no hit", wrongSide.Read && !wrongSide.Hit, wrongSide.Lines);

        var any = new ChaosTarget([Life(2), Fire(2)], All: false);
        var all = any with { All = true };
        Say("the words of two", any.Describe.EndsWith(" - any one", StringComparison.Ordinal) && all.Describe.EndsWith(" - all of them", StringComparison.Ordinal),
            $"{any.Describe} | {all.Describe}");
        var oneOfTwo = Ring(LifeLine(2), FireLine(3));
        var bothOfTwo = Ring(LifeLine(2), FireLine(1));
        var a1 = any.Match(oneOfTwo, e);
        var l1 = all.Match(oneOfTwo, e);
        var l2 = all.Match(bothOfTwo, e);
        var a0 = any.Match(Ring(LifeLine(4), FireLine(3)), e);
        Say("life T2 + fire T3, any one of life T2 / fire T2: a hit", a1.Hit, a1.Lines);
        Say("life T2 + fire T3, all of life T2 / fire T2: no hit", l1.Read && !l1.Hit, l1.Lines);
        Say("life T2 + fire T1, all of them: a hit", l2.Hit, l2.Lines);
        Say("life T4 + fire T3, any one: no hit", a0.Read && !a0.Hit, a0.Lines);

        var orb = ChaosOrbStack.Read("Item Class: Stackable Currency\nRarity: Currency\nChaos Orb\n--------\nStack Size: 1,234/5000\n--------\n" +
                                     "Removes a random modifier and augments a Rare item with a new random modifier\n--------\nRight click this item then left click a rare item to apply it.");
        var exalt = ChaosOrbStack.Read("Item Class: Stackable Currency\nRarity: Currency\nExalted Orb\n--------\nStack Size: 12/5000\n--------\n" +
                                       "Augments a Rare item with a new random modifier");
        Say("a stack of Chaos Orbs is read with its size", orb is { Name: "Chaos Orb", Stack: 1234 }, orb is { } o ? $"{o.Name}, {o.Stack}" : "not read");
        Say("an Exalted Orb is not a Chaos Orb", exalt is null, exalt is { } x ? $"{x.Name}, {x.Stack}" : "not a Chaos Orb");

        // ---- the loop on a made-up game ----
        Console.WriteLine("-- the loop (ChaosRollLoop) on a made-up game");
        var fast = new ChaosTimings(0, 0, 2);
        ChaosRollEnd Loop(string name, ChaosTarget target, int limit, string[] states, FakeHands hands, int? stack = null, string? expect = Base)
        {
            var loop = new ChaosRollLoop(target, limit, t => target.Match(t, e), fast);
            var rolls = new List<string>();
            loop.Rolled += s => rolls.Add($"{s.Orbs}:{(s.Match.Hit ? "hit" : "-")}");
            var end = loop.Run(hands, expect, stack);
            Console.WriteLine($"   {name}: {end.Why}, {end.Orbs} orb(s), {hands.Orbs} orb click(s), {hands.Copies} copies - \"{end.Words}\" - rolls {string.Join(" ", rolls)}");
            return end;
        }
        // Each state: the item after that many orbs (state 0 the start); the made-up game shows the last one once the list ends.
        string[] toHit = [Ring(LifeLine(5), Filler(1)), Ring(LifeLine(4), Filler(2)), Ring(LifeLine(3), Filler(3)), Ring(LifeLine(2), Filler(4)), Ring(Filler(5))];
        var h = new FakeHands(toHit);
        var hitEnd = Loop("a hit on the 3rd orb", lifeT2, 50, toHit, h);
        Say("stops at the hit on the right roll", hitEnd.Why == ChaosStop.Hit && hitEnd.Orbs == 3 && h.Orbs == 3 && hitEnd.Words.StartsWith("HIT: ", StringComparison.Ordinal),
            $"{hitEnd.Why} after {hitEnd.Orbs}, {h.Orbs} clicks, \"{hitEnd.Words}\"");

        string[] stuck = [Ring(LifeLine(5), Filler(1)), Ring(LifeLine(4), Filler(2)), Ring(LifeLine(4), Filler(2))];
        h = new FakeHands(stuck);
        var stuckEnd = Loop("the item stops changing after the 1st orb", lifeT2, 50, stuck, h);
        // The start's copy, the 1st orb's, then the 2nd orb's three (its own and 2 more): 5.
        Say("stops on \"did not change\" after the retries", stuckEnd.Why == ChaosStop.Unchanged && stuckEnd.Orbs == 1 && h.Orbs == 2 && h.Copies == 5,
            $"{stuckEnd.Why}, {stuckEnd.Orbs} orb(s) changed it, {h.Orbs} clicks, {h.Copies} copies");

        string[] never = [.. Enumerable.Range(1, 12).Select(i => Ring(LifeLine(5), Filler(i)))];
        h = new FakeHands(never);
        var limitEnd = Loop("a limit of 4", lifeT2, 4, never, h);
        Say("stops at the orb limit", limitEnd.Why == ChaosStop.Limit && limitEnd.Orbs == 4 && h.Orbs == 4, $"{limitEnd.Why} after {limitEnd.Orbs}, {h.Orbs} clicks");

        h = new FakeHands(never, stackSize: 3);
        var stackEnd = Loop("a stack of 3", lifeT2, 50, never, h, stack: 3);
        Say("stops when the stack is used, before a click with no orb", stackEnd.Why == ChaosStop.OutOfOrbs && stackEnd.Orbs == 3 && h.Orbs == 3,
            $"{stackEnd.Why} after {stackEnd.Orbs}, {h.Orbs} clicks");

        h = new FakeHands(never, stopAfterOrbs: 2);
        var stopEnd = Loop("his stop during the 2nd orb", lifeT2, 50, never, h);
        // The start's copy and the 1st orb's; none after the 2nd orb, no 3rd orb.
        Say("stops at once on his stop", stopEnd.Why == ChaosStop.Stopped && h.Orbs == 2 && h.Copies == 2 && h.CopiesAfterStop == 0 && h.OrbsAfterStop == 0,
            $"{stopEnd.Why}, {h.Orbs} clicks, {h.Copies} copies, {h.CopiesAfterStop + h.OrbsAfterStop} inputs after the stop");

        h = new FakeHands(toHit, deadClick: 2);
        var retakeEnd = Loop("the 2nd orb's click does nothing (the orb left the cursor)", lifeT2, 50, toHit, h);
        // Clicks 1 (a change), 2 (none: 3 copies, then a fresh orb), 3 and 4 (changes, the 4th the hit): 3 orbs counted, 4 clicks, 1 fresh orb.
        Say("a click that changed nothing takes a fresh orb once and goes on, the orb not counted",
            retakeEnd.Why == ChaosStop.Hit && retakeEnd.Orbs == 3 && h.Orbs == 4 && h.Retakes == 1,
            $"{retakeEnd.Why} after {retakeEnd.Orbs}, {h.Orbs} clicks, {h.Retakes} fresh orb(s)");

        string[] already = [Ring(LifeLine(1), Filler(1))];
        h = new FakeHands(already);
        var alreadyEnd = Loop("the item has it at the start", lifeT2, 50, already, h);
        Say("an item that already has it uses no orb", alreadyEnd.Why == ChaosStop.HadItAlready && h.Orbs == 0, $"{alreadyEnd.Why}, {h.Orbs} clicks");

        h = new FakeHands(toHit);
        var otherEnd = Loop("another base under the mouse", lifeT2, 50, toHit, h, expect: "Ruby Ring");
        Say("another base than the price-checked one uses no orb", otherEnd.Why == ChaosStop.OtherItem && h.Orbs == 0, $"{otherEnd.Why}, \"{otherEnd.Words}\"");

        string[] moved = [Ring(LifeLine(5), Filler(1)), Ring(LifeLine(4), Filler(2)).Replace(Base, "Ruby Ring")];
        h = new FakeHands(moved);
        var movedEnd = Loop("the item under the mouse changes to another base", lifeT2, 50, moved, h);
        Say("a copy of another base stops the run", movedEnd.Why == ChaosStop.OtherItem && h.Orbs == 1, $"{movedEnd.Why}, \"{movedEnd.Words}\"");

        // ---- round 148: by hand - he clicks, the app holds Shift and lets go of it on a hit (ChaosHandLoop) ----
        Console.WriteLine("-- by hand (ChaosHandLoop) on a made-up game: he clicks, the app holds Shift");
        var handFast = new ChaosTimings(0, 0, 1);
        ChaosRollEnd Hand(string name, ChaosTarget target, int limit, FakeHandHands hands, string? expect = Base, ChaosHandLoop? made = null)
        {
            var loop = made ?? new ChaosHandLoop(target, limit, t => target.Match(t, e), handFast);
            var end = loop.Run(hands, expect);
            Console.WriteLine($"   {name}: {end.Why}, {end.Orbs} orb(s), {loop.SkippedClicks} not counted, {hands.Copies} copies - \"{end.Words}\" - {string.Join(" ", hands.Events)}");
            Say($"{name}: Shift is not left held", !hands.ShiftHeld && hands.ShiftUps == hands.ShiftDowns, $"Shift down {hands.ShiftDowns}, let go {hands.ShiftUps}");
            return end;
        }
        var hh = new FakeHandHands(toHit, "ccc");
        var handHit = Hand("a hit on his 3rd click", lifeT2, 50, hh);
        // Shift let go right after the click that hit, before any read: his next click is never let through with Shift held.
        var lastClick = hh.Events.LastIndexOf("click+shift");
        Say("his hit: Shift let go at once after the click that hit, no click let through after it",
            handHit.Why == ChaosStop.Hit && handHit.Orbs == 3 && lastClick >= 0 && lastClick + 1 < hh.Events.Count && hh.Events[lastClick + 1] == "shift-up"
            && hh.Events.Count(x => x == "read") == 2 && handHit.Words.StartsWith("HIT: ", StringComparison.Ordinal) && handHit.Words.EndsWith(" - Shift let go", StringComparison.Ordinal),
            $"{handHit.Why} after {handHit.Orbs}, \"{handHit.Words}\"");
        Say("his clicks were made with Shift held, Shift put down once", hh.ShiftDowns == 1 && hh.Events.Count(x => x == "click") == 0, string.Join(" ", hh.Events));

        hh = new FakeHandHands(toHit, "cdcc");
        var skipLoop = new ChaosHandLoop(lifeT2, 50, t => lifeT2.Match(t, e), handFast);
        var skipped = new List<string>();
        skipLoop.Skipped += skipped.Add;
        var handSkip = Hand("his 2nd click changed nothing", lifeT2, 50, hh, made: skipLoop);
        // Copies: the start's 1, the 1st click's 1, the 2nd's 2 (its own and 1 more), the 3rd's and the 4th's 1 each: 6.
        Say("a click that changed nothing is not counted, the run goes on with Shift held",
            handSkip.Why == ChaosStop.Hit && handSkip.Orbs == 3 && skipLoop.SkippedClicks == 1 && hh.Copies == 6 && hh.ShiftDowns == 1 && skipped.Count == 1,
            $"{handSkip.Why} after {handSkip.Orbs}, {skipLoop.SkippedClicks} not counted ({string.Join("; ", skipped)}), {hh.Copies} copies");

        hh = new FakeHandHands(toHit, "coc");
        var handOther = Hand("the copy after his 2nd click is another base", lifeT2, 50, hh);
        Say("a copy of something else is not counted, the run goes on", handOther.Why == ChaosStop.Hit && handOther.Orbs == 2,
            $"{handOther.Why} after {handOther.Orbs}, \"{handOther.Words}\"");

        hh = new FakeHandHands(never, new string('c', 10));
        var handLimit = Hand("a limit of 4", lifeT2, 4, hh);
        Say("at the limit Shift is let go and no more clicks are waited for", handLimit.Why == ChaosStop.Limit && handLimit.Orbs == 4 && hh.Clicks == 4
            && hh.Events[^1] == "shift-up" && handLimit.Words.EndsWith(" - Shift let go", StringComparison.Ordinal), $"{handLimit.Why} after {handLimit.Orbs}, {hh.Clicks} clicks, \"{handLimit.Words}\"");

        hh = new FakeHandHands(never, "cs");
        var handStop = Hand("his stop (a key) after his 1st click", lifeT2, 50, hh);
        Say("his stop ends it, Shift let go", handStop.Why == ChaosStop.Stopped && handStop.Orbs == 1 && handStop.Words == "Stopped by you - Shift let go",
            $"{handStop.Why} after {handStop.Orbs}, \"{handStop.Words}\"");

        hh = new FakeHandHands(never, "c");
        var handIdle = Hand("no click after his 1st", lifeT2, 50, hh);
        Say("no click in time ends it, Shift let go", handIdle.Why == ChaosStop.Problem && handIdle.Words == "Stopped: no click for 2 minutes - Shift let go",
            $"{handIdle.Why}, \"{handIdle.Words}\"");

        hh = new FakeHandHands(already, "ccc");
        var handAlready = Hand("the item has it at the start", lifeT2, 50, hh);
        Say("an item that already has it: Shift never held, no click waited for", handAlready.Why == ChaosStop.HadItAlready && hh.ShiftDowns == 0 && hh.Clicks == 0
            && !handAlready.Words.Contains("Shift", StringComparison.Ordinal), $"{handAlready.Why}, \"{handAlready.Words}\"");

        hh = new FakeHandHands(toHit, "ccc");
        var handBase = Hand("another base under the mouse at the start", lifeT2, 50, hh, expect: "Ruby Ring");
        Say("another base than the price-checked one: Shift never held", handBase.Why == ChaosStop.OtherItem && hh.ShiftDowns == 0, $"{handBase.Why}, \"{handBase.Words}\"");

        // ---- round 145: the dialog's tiers by the copy's ranges, on the game's own groups (Sirenscale Gloves, its Kolr's Hunt group) ----
        Console.WriteLine("-- the dialog's tiers by the copy's ranges: Sirenscale Gloves with Kolr's Hunt (the game's groups)");
        for (var i = 0; i < 600 && PoE2PriceTool.GameFiles.GameMods.Current is null; i++) Thread.Sleep(100);
        if (PoE2PriceTool.GameFiles.GameMods.Current is not { } gm) Say("the game's modifier groups are read", false, "not read: the Kolr's Hunt cases not checked");
        else
        {
            var groups = gm.GroupsForClass("Gloves");
            ModFamily? Crit(string group) => groups.FirstOrDefault(g => g.Name == group)?.Families.FirstOrDefault(f => f.Lines.Count == 1 && f.Shown == "#% increased Critical Hit Chance");
            var baseCrit = Crit("Base Suffix");
            var kolrCrit = Crit("Kolr's Hunt Suffix");
            Say("the gloves' crit chance in Base Suffix and in Kolr's Hunt Suffix", baseCrit is not null && kolrCrit is not null,
                $"base {baseCrit?.Tiers.FirstOrDefault()?.Text ?? "none"}, Kolr's Hunt {kolrCrit?.Tiers.FirstOrDefault()?.Text ?? "none"}");
            if (baseCrit is not null && kolrCrit is not null)
            {
                var both = new ChaosTarget([ChaosWanted.Of(baseCrit, 1), ChaosWanted.Of(kolrCrit, 1, "crit (Kolr's Hunt)")], All: false);
                var kolrT2 = new ChaosTarget([ChaosWanted.Of(kolrCrit, 2, "crit (Kolr's Hunt)")], All: false);
                // His copies' lines and the game's tier numbers (his log 12:12-12:16): one ladder over both groups.
                string Paw(string line, int gameTier) => "Item Class: Gloves\nRarity: Rare\nMade Grip\nSirenscale Gloves\n--------\nItem Level: 81\n--------\n" +
                    $"{{ Suffix Modifier \"of Made\" (Tier: {gameTier}) \u2014 Critical }}\n{line}\n";
                void Judge(string what, ChaosTarget t, string line, int gameTier, bool hit, string tierText)
                {
                    var m = t.Match(Paw(line, gameTier), e);
                    var got = m.Lines;
                    Say(what, m.Read && m.Hit == hit && got.Contains(tierText, StringComparison.Ordinal), $"{(m.Hit ? "hit" : "no hit")}: {got}");
                }
                Judge("his 31(28-34)% (the game's Tier 2) is Kolr's Hunt T1: a hit", both, "31(28-34)% increased Critical Hit Chance", 2, true, "(T1)");
                Judge("29(28-34)% (the game's Tier 2): a hit", both, "29(28-34)% increased Critical Hit Chance", 2, true, "(T1)");
                Judge("31(30-34)% (the game's Tier 1) is the base's T1: a hit", both, "31(30-34)% increased Critical Hit Chance", 1, true, "(T1)");
                Judge("25(22-27)% (the game's Tier 4) is Kolr's Hunt T2: no hit at T1", both, "25(22-27)% increased Critical Hit Chance", 4, false, "(T2)");
                Judge("25(22-27)% is a hit for Kolr's Hunt T2 or better", kolrT2, "25(22-27)% increased Critical Hit Chance", 4, true, "(T2)");
                Judge("19(15-19)% (the game's Tier 7) is the base's T4: no hit", both, "19(15-19)% increased Critical Hit Chance", 7, false, "(T4)");
                Judge("a range no tier has falls back to the game's tier", both, "33(33-37)% increased Critical Hit Chance", 1, true, "(the game's T1)");
            }
        }

        Console.WriteLine(bad == 0 ? "all OK" : $"{bad} FAILED");
        return bad == 0 ? 0 : 1;
    }

    // ---- made-up copies (the game's advanced copy: each modifier's header, its tier, its line with its range) ----

    /// <summary>The ring's life prefix at a tier (made-up names and ranges; only the stat, the side and the tier are judged).</summary>
    static string LifeLine(int tier) => $"{{ Prefix Modifier \"Lifeful{tier}\" (Tier: {tier}) \u2014 Life }}\n+{130 - 15 * tier}({125 - 15 * tier}-{139 - 15 * tier}) to maximum Life";

    static string FireLine(int tier) => $"{{ Suffix Modifier \"of Fire{tier}\" (Tier: {tier}) \u2014 Elemental, Fire, Resistance }}\n+{46 - 5 * tier}({45 - 5 * tier}-{49 - 5 * tier})% to Fire Resistance";

    /// <summary>A suffix that is neither wanted line: lightning resistance, its value telling one roll from the next.</summary>
    static string Filler(int n) => $"{{ Suffix Modifier \"of Sparks\" (Tier: 6) \u2014 Elemental, Lightning, Resistance }}\n+{10 + n % 6}(10-15)% to Lightning Resistance";

    static string Ring(params string[] mods) =>
        "Item Class: Rings\nRarity: Rare\nGale Coil\n" + Base + "\n--------\nRequirements:\nLevel: 40\n--------\nItem Level: 82\n--------\n" +
        "{ Implicit Modifier \u2014 Elemental, Cold, Resistance }\n+18(15-20)% to Cold Resistance (implicit)\n--------\n" + string.Join("\n", mods) + "\n";

    static string PlainRing() =>
        "Item Class: Rings\nRarity: Rare\nGale Coil\n" + Base + "\n--------\nItem Level: 82\n--------\n+18% to Cold Resistance (implicit)\n--------\n+115 to maximum Life\n";

    /// <summary>
    /// The made-up game: Copy gives the item as it is after the orbs used so far (the list's last once it ends); stackSize: an orb click beyond it changes
    /// nothing; stopAfterOrbs: his stop comes during that orb's click (StopAsked from then on); deadClick: that orb click changes nothing (round 143: the orb
    /// left the cursor while Shift was held) until a fresh orb is taken (TakeOrbAgain, true once). Counts every orb click and copy, and any after the stop.
    /// </summary>
    sealed class FakeHands(string[] states, int stackSize = int.MaxValue, int stopAfterOrbs = int.MaxValue, int deadClick = 0) : IRollerHands
    {
        int _changes;
        bool _dead;
        public int Orbs, Copies, OrbsAfterStop, CopiesAfterStop, Retakes;
        public bool StopAsked { get; private set; }

        public bool UseOrb(out string? problem)
        {
            problem = null;
            if (StopAsked) OrbsAfterStop++;
            Orbs++;
            if (Orbs == deadClick) _dead = true;
            if (Orbs <= stackSize && !_dead) _changes++;
            if (Orbs >= stopAfterOrbs) StopAsked = true;
            return true;
        }

        public string? Copy(out string? problem)
        {
            problem = null;
            if (StopAsked) CopiesAfterStop++;
            Copies++;
            return states[Math.Min(_changes, states.Length - 1)];
        }

        public void Wait(int ms) { }

        public bool TakeOrbAgain()
        {
            if (!_dead) return false;
            _dead = false;
            Retakes++;
            return true;
        }
    }

    /// <summary>
    /// The made-up game by hand (round 148): his clicks as letters - 'c' a click that changed the item (the next state), 'd' a click that changed nothing
    /// (no orb on the cursor), 'o' a click after which the copy is another base, 's' his stop (a key) instead of a click; past the letters no click comes
    /// (the 2 minutes). Events: the order of Shift down, his clicks (with Shift held or not), each click read, Shift let go, his stop.
    /// </summary>
    sealed class FakeHandHands(string[] states, string clicks) : IHandRollerHands
    {
        int _changes, _at;
        bool _other, _shift;
        public readonly List<string> Events = [];
        public int Copies, Clicks, ShiftDowns, ShiftUps;
        public bool StopAsked { get; private set; }
        public bool ShiftHeld => _shift;

        public string? Copy(out string? problem)
        {
            problem = null;
            Copies++;
            var now = states[Math.Min(_changes, states.Length - 1)];
            return _other ? now.Replace(Base, "Ruby Ring") : now;
        }

        public void Wait(int ms) { }

        public bool HoldShift(out string? problem)
        {
            problem = null;
            _shift = true;
            ShiftDowns++;
            Events.Add("shift-down");
            return true;
        }

        public bool WaitForClick(out string? why)
        {
            why = null;
            if (_at >= clicks.Length)
            {
                why = "no click for 2 minutes";
                return false;
            }
            var c = clicks[_at++];
            _other = false;
            if (c == 's')
            {
                StopAsked = true;
                Events.Add("stop");
                return false;
            }
            if (c is 'c' or 'o') _changes++;
            _other = c == 'o';
            Clicks++;
            Events.Add(_shift ? "click+shift" : "click");
            return true;
        }

        public void ClickRead() => Events.Add("read");

        public void LetGoOfShift()
        {
            if (!_shift) return;
            _shift = false;
            ShiftUps++;
            Events.Add("shift-up");
        }
    }
}
